using System;
using Unity.Netcode;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.SceneManagement;
using UnityEngine.UI;
using Scorched.AI;
using Scorched.Inventory;
using Scorched.Survival;
using Scorched.UI;

namespace Scorched.Player
{
    /// <summary>
    /// PVE Table-Hiding & Dead by Daylight-style Breath-Control Skill Check Controller.
    /// - Allows players in PVE to press [E] near a PveHideableTable to slip underneath and break zombie LOS.
    /// - While hiding and any zombie is within proximity (15m), plays nervous male breathing SFX and spawns
    ///   periodic circular DBD-style skill checks where players must time pressing [E] inside the success arc.
    /// - Failing 3 skill checks causes loud panicked breathing that alerts the nearest zombie to drop on all fours,
    ///   sprint under the table, drag the player out, and alert all nearby zombies.
    /// </summary>
    [DisallowMultipleComponent]
    public class PveTableHideController : MonoBehaviour
    {
        private const float ZombieProximityRadius = 15.0f;
        private const float SkillCheckCooldownMin = 1.9f;
        private const float SkillCheckCooldownMax = 3.0f;
        private const float PointerSweepSpeedDegPerSec = 235f;
        private const float SuccessArcWidthDeg = 46f;
        private const int MaxBreathFailsBeforeExposed = 3;

        private PlayerMovement _movement;
        private PlayerHealthController _health;
        private CharacterController _cc;

        private PveHideableTable _activeTable;
        private PveHideableTable _nearbyTable;
        private bool _isHiding;
        private bool _isBeingDraggedOut;
        private Vector3 _dragStartPos;
        private Vector3 _dragEndPos;
        private float _dragElapsed;
        private float _dragDuration = 1.15f;

        // DBD Breath-Control Skill Check State
        private bool _isZombieNearWhileHiding;
        private bool _skillCheckActive;
        private float _nextSkillCheckTimer = 1.4f;
        private float _pointerAngleDeg;      // 0..360 clockwise
        private float _zoneStartDeg;         // 90..265
        private float _zoneEndDeg;
        private int _breathFailCount;
        private float _feedbackFlashTimer;
        private string _feedbackFlashText = "";
        private Color _feedbackFlashColor = Color.white;
        private float _zombieSpottingWarningTimer;

        // Audio
        private AudioSource _breathLoopSource;
        private AudioSource _sfxSource;
        private AudioClip _nervousBreathingClip;
        private AudioClip _loudGaspClip;
        private AudioClip _cueClip;
        private AudioClip _successClip;
        private AudioClip _failClip;

        // UI Elements (native charcoal styling + crisp circular DBD ring)
        private Canvas _canvas;
        private GameObject _promptRoot;
        private Text _promptText;
        private GameObject _warningRoot;
        private Text _warningText;

        private GameObject _minigameRoot;
        private Image _ringSuccessArcImage;
        private RectTransform _pointerPivotRect;
        private Text _minigameStatusText;
        private Image[] _failPipImages;

        private static Sprite s_ringSprite;
        private static Sprite s_circleSprite;

        public bool IsHidingUnderTable => _isHiding;
        public bool IsBeingDraggedOut => _isBeingDraggedOut;
        public PveHideableTable ActiveTable => _activeTable;
        public int BreathFailCount => _breathFailCount;
        public bool IsLocalOwner => _movement == null || !_movement.IsSpawned || _movement.IsOwner;

        private void Awake()
        {
            _movement = GetComponent<PlayerMovement>();
            _health = GetComponent<PlayerHealthController>();
            _cc = GetComponent<CharacterController>();
        }

        private void Start()
        {
            if (IsLocalOwner)
            {
                EnsureAudio();
                EnsureUI();
            }
        }

        private void OnDestroy()
        {
            if (_activeTable != null)
            {
                _activeTable.ReleaseOccupant(_health);
                _activeTable = null;
            }
            if (_canvas != null)
            {
                Destroy(_canvas.gameObject);
            }
        }

        /// <summary>
        /// Called by PveZombieController when a zombie is within the grace window of spotting this player.
        /// </summary>
        public void NotifyZombieDetectingPlayer(float graceSecondsRemaining)
        {
            if (!IsLocalOwner || _isHiding || _isBeingDraggedOut) return;
            _zombieSpottingWarningTimer = Mathf.Max(_zombieSpottingWarningTimer, 0.35f);
            if (_warningText != null)
            {
                _warningText.text = $"! ZOMBIE DETECTING YOU — HIDE UNDER A TABLE ({graceSecondsRemaining:0.0}s) !";
            }
        }

        /// <summary>
        /// Called when a zombie reaches the player underneath the table and drags them out into the open.
        /// </summary>
        public void BeginForcedDragOut(PveHideableTable table, float durationSeconds)
        {
            if (_isBeingDraggedOut) return;

            PveHideableTable t = table != null ? table : _activeTable;
            _isHiding = false;
            _skillCheckActive = false;
            _isBeingDraggedOut = true;
            _dragStartPos = transform.position;
            _dragEndPos = t != null ? t.WorldDragOutPosition : (transform.position + transform.forward * 2.2f);
            _dragElapsed = 0f;
            _dragDuration = Mathf.Max(0.6f, durationSeconds);

            if (t != null)
            {
                t.ReleaseOccupant(_health);
            }
            _activeTable = null;
            StopBreathingAudio();
            if (_minigameRoot != null) _minigameRoot.SetActive(false);
        }

        private void Update()
        {
            if (_isBeingDraggedOut)
            {
                TickForcedDragOut(Time.deltaTime);
                return;
            }

            if (!IsLocalOwner) return;

            bool isPve = HeatwaveHazardManager.IsPveNoFloodMode ||
                         string.Equals(SceneManager.GetActiveScene().name, Scorched.Networking.ScorchedMatchSettings.PveCombatSceneName, StringComparison.OrdinalIgnoreCase);
            if (!isPve || (_health != null && !_health.IsAlive) || MainMenuUIManager.IsMenuOpen || ScorchedInputGates.IsGameplayBlocked)
            {
                if (_isHiding) ExitTableHide();
                HideAllUI();
                StopBreathingAudio();
                return;
            }

            EnsureAudio();
            EnsureUI();

            // Update zombie spotting grace warning banner
            if (_zombieSpottingWarningTimer > 0f)
            {
                _zombieSpottingWarningTimer -= Time.deltaTime;
                if (_warningRoot != null && !_warningRoot.activeSelf) _warningRoot.SetActive(true);
            }
            else if (_warningRoot != null && _warningRoot.activeSelf)
            {
                _warningRoot.SetActive(false);
            }

            var kb = Keyboard.current;
            bool ePressed = kb != null && kb.eKey.wasPressedThisFrame;

            if (!_isHiding)
            {
                _nearbyTable = PveHideableTable.FindNearestAvailableTable(transform.position, 2.65f, _health);
                bool showPrompt = _nearbyTable != null;
                if (_promptRoot != null && _promptRoot.activeSelf != showPrompt)
                {
                    _promptRoot.SetActive(showPrompt);
                }
                if (showPrompt && _promptText != null)
                {
                    _promptText.text = "[E] HIDE UNDER TABLE";
                }
                if (_minigameRoot != null && _minigameRoot.activeSelf) _minigameRoot.SetActive(false);
                StopBreathingAudio();

                if (showPrompt && ePressed)
                {
                    EnterTableHide(_nearbyTable);
                }
            }
            else
            {
                TickWhileHiding(ePressed);
            }
        }

        private void EnterTableHide(PveHideableTable table)
        {
            if (table == null || !table.TryClaimOccupant(_health)) return;

            _activeTable = table;
            _isHiding = true;
            _breathFailCount = 0;
            _skillCheckActive = false;
            _nextSkillCheckTimer = 1.25f;
            _feedbackFlashTimer = 0f;

            // Snap smoothly underneath the table in a crouched position facing out
            Vector3 hidePos = table.WorldHidePosition;
            if (_cc != null) _cc.enabled = false;
            transform.position = hidePos;
            transform.rotation = Quaternion.LookRotation(table.WorldExitForward, Vector3.up);
            if (_cc != null) _cc.enabled = true;

            if (_warningRoot != null) _warningRoot.SetActive(false);
            _zombieSpottingWarningTimer = 0f;
            RefreshFailPips();
        }

        public void ExitTableHide()
        {
            if (!_isHiding) return;
            PveHideableTable prev = _activeTable;
            _isHiding = false;
            _skillCheckActive = false;
            _breathFailCount = 0;

            if (prev != null)
            {
                Vector3 exitPos = prev.WorldDragOutPosition;
                if (_cc != null) _cc.enabled = false;
                transform.position = exitPos;
                if (_cc != null) _cc.enabled = true;
                prev.ReleaseOccupant(_health);
            }
            _activeTable = null;
            StopBreathingAudio();
            if (_minigameRoot != null) _minigameRoot.SetActive(false);
            if (_promptRoot != null) _promptRoot.SetActive(false);
        }

        private void TickWhileHiding(bool ePressed)
        {
            // Keep player anchored cleanly beneath the table
            if (_activeTable != null)
            {
                Vector3 hidePos = _activeTable.WorldHidePosition;
                if ((transform.position - hidePos).sqrMagnitude > 0.04f)
                {
                    if (_cc != null) _cc.enabled = false;
                    transform.position = hidePos;
                    if (_cc != null) _cc.enabled = true;
                }
            }

            PveZombieController nearestZombie = FindNearestLivingZombie(out float nearestDist);
            _isZombieNearWhileHiding = nearestZombie != null && nearestDist <= ZombieProximityRadius;

            // Show [E] EXIT prompt only when no active skill check is demanding [E]
            if (_promptRoot != null)
            {
                bool showExit = !_skillCheckActive;
                if (_promptRoot.activeSelf != showExit) _promptRoot.SetActive(showExit);
                if (showExit && _promptText != null)
                {
                    _promptText.text = _isZombieNearWhileHiding
                        ? "ZOMBIE NEARBY — STAY QUIET! ([E] WHEN RING APPEARS)"
                        : "[E] EXIT FROM UNDER TABLE";
                }
            }

            if (!_isZombieNearWhileHiding)
            {
                _skillCheckActive = false;
                if (_minigameRoot != null && _minigameRoot.activeSelf) _minigameRoot.SetActive(false);
                StopBreathingAudio();
                if (ePressed)
                {
                    ExitTableHide();
                }
                return;
            }

            // Zombie is in proximity: play nervous man breathing loop escalating with fail count!
            UpdateNervousBreathingAudio(nearestDist);

            if (_minigameRoot != null && !_minigameRoot.activeSelf)
            {
                _minigameRoot.SetActive(true);
            }

            if (_feedbackFlashTimer > 0f)
            {
                _feedbackFlashTimer -= Time.unscaledDeltaTime;
            }

            if (!_skillCheckActive)
            {
                if (_minigameStatusText != null)
                {
                    if (_feedbackFlashTimer > 0f)
                    {
                        _minigameStatusText.text = _feedbackFlashText;
                        _minigameStatusText.color = _feedbackFlashColor;
                    }
                    else
                    {
                        _minigameStatusText.text = $"CONTROL BREATHING  •  FAILS: {_breathFailCount}/{MaxBreathFailsBeforeExposed}";
                        _minigameStatusText.color = new Color(0.88f, 0.92f, 0.96f, 1f);
                    }
                }
                if (_ringSuccessArcImage != null) _ringSuccessArcImage.enabled = false;
                if (_pointerPivotRect != null) _pointerPivotRect.gameObject.SetActive(false);

                _nextSkillCheckTimer -= Time.deltaTime;
                if (_nextSkillCheckTimer <= 0f)
                {
                    StartNewSkillCheck();
                }
                return;
            }

            // Active DBD Skill Check: sweep needle clockwise 0..360
            _pointerAngleDeg += PointerSweepSpeedDegPerSec * Time.deltaTime;
            if (_pointerPivotRect != null)
            {
                _pointerPivotRect.localRotation = Quaternion.Euler(0f, 0f, -_pointerAngleDeg);
            }
            if (_minigameStatusText != null)
            {
                _minigameStatusText.text = $"PRESS [E] IN ZONE!  •  FAILS: {_breathFailCount}/{MaxBreathFailsBeforeExposed}";
                _minigameStatusText.color = new Color(1.0f, 0.80f, 0.25f, 1f);
            }

            if (ePressed)
            {
                bool hitSuccessZone = _pointerAngleDeg >= _zoneStartDeg && _pointerAngleDeg <= _zoneEndDeg;
                ResolveSkillCheck(hitSuccessZone, nearestZombie);
            }
            else if (_pointerAngleDeg > _zoneEndDeg + 14f || _pointerAngleDeg >= 360f)
            {
                // Missed the window completely
                ResolveSkillCheck(false, nearestZombie);
            }
        }

        private void StartNewSkillCheck()
        {
            _skillCheckActive = true;
            _pointerAngleDeg = 0f;
            _zoneStartDeg = UnityEngine.Random.Range(105f, 255f);
            _zoneEndDeg = _zoneStartDeg + SuccessArcWidthDeg;

            if (_ringSuccessArcImage != null)
            {
                _ringSuccessArcImage.enabled = true;
                _ringSuccessArcImage.fillAmount = SuccessArcWidthDeg / 360f;
                _ringSuccessArcImage.rectTransform.localRotation = Quaternion.Euler(0f, 0f, -_zoneStartDeg);
            }
            if (_pointerPivotRect != null)
            {
                _pointerPivotRect.gameObject.SetActive(true);
                _pointerPivotRect.localRotation = Quaternion.identity;
            }
            PlayOneShot(_cueClip, 0.72f);
        }

        private void ResolveSkillCheck(bool success, PveZombieController nearestZombie)
        {
            _skillCheckActive = false;
            _nextSkillCheckTimer = UnityEngine.Random.Range(SkillCheckCooldownMin, SkillCheckCooldownMax);

            if (success)
            {
                PlayOneShot(_successClip, 0.65f);
                _feedbackFlashText = "BREATH CONTROLLED";
                _feedbackFlashColor = new Color(0.28f, 0.92f, 0.68f, 1f);
                _feedbackFlashTimer = 1.0f;
                return;
            }

            _breathFailCount++;
            RefreshFailPips();
            PlayOneShot(_failClip, 0.78f);
            PlayOneShot(_loudGaspClip, _breathFailCount >= MaxBreathFailsBeforeExposed ? 1.0f : 0.62f);

            if (_breathFailCount >= MaxBreathFailsBeforeExposed)
            {
                _feedbackFlashText = "LOUD BREATHING! YOU'VE BEEN HEARD!";
                _feedbackFlashColor = new Color(1.0f, 0.25f, 0.22f, 1f);
                _feedbackFlashTimer = 1.5f;

                // Trigger nearest zombie to drop on all fours, run under the table, drag player out & alert nearby horde!
                if (nearestZombie != null)
                {
                    nearestZombie.TriggerAllFoursUnderTableDragAuthoritative(_health, _activeTable);
                }
                else
                {
                    ExitTableHide();
                }
            }
            else
            {
                _feedbackFlashText = $"GASPED LOUDLY! ({_breathFailCount}/{MaxBreathFailsBeforeExposed} FAILS)";
                _feedbackFlashColor = new Color(1.0f, 0.35f, 0.25f, 1f);
                _feedbackFlashTimer = 1.15f;
            }
        }

        private void TickForcedDragOut(float dt)
        {
            _dragElapsed += dt;
            float u = Mathf.Clamp01(_dragElapsed / _dragDuration);
            float ease = Mathf.SmoothStep(0f, 1f, u);
            Vector3 nextPos = Vector3.Lerp(_dragStartPos, _dragEndPos, ease);

            if (_cc != null) _cc.enabled = false;
            transform.position = nextPos;
            if (_cc != null) _cc.enabled = true;

            if (u >= 1f)
            {
                _isBeingDraggedOut = false;
            }
        }

        private PveZombieController FindNearestLivingZombie(out float minDist)
        {
            PveZombieController best = null;
            minDist = float.MaxValue;
            var list = PveZombieController.ActiveZombies;
            for (int i = 0; i < list.Count; i++)
            {
                var z = list[i];
                if (z == null || !z.IsAlive) continue;
                float d = Vector3.Distance(transform.position, z.transform.position);
                if (d < minDist)
                {
                    minDist = d;
                    best = z;
                }
            }
            return best;
        }

        private void UpdateNervousBreathingAudio(float zombieDist)
        {
            if (_breathLoopSource == null || _nervousBreathingClip == null) return;
            float proximity01 = 1f - Mathf.Clamp01(zombieDist / ZombieProximityRadius);
            float failBoost = _breathFailCount * 0.18f;
            _breathLoopSource.volume = Mathf.Clamp01(0.38f + proximity01 * 0.32f + failBoost);
            _breathLoopSource.pitch = 0.96f + _breathFailCount * 0.09f + proximity01 * 0.06f;
            if (!_breathLoopSource.isPlaying)
            {
                _breathLoopSource.clip = _nervousBreathingClip;
                _breathLoopSource.Play();
            }
        }

        private void StopBreathingAudio()
        {
            if (_breathLoopSource != null && _breathLoopSource.isPlaying)
            {
                _breathLoopSource.Stop();
            }
        }

        private void PlayOneShot(AudioClip clip, float vol)
        {
            if (_sfxSource != null && clip != null)
            {
                _sfxSource.PlayOneShot(clip, vol);
            }
        }

        private void EnsureAudio()
        {
            if (_nervousBreathingClip == null) _nervousBreathingClip = Resources.Load<AudioClip>("Audio/VO/sfx_nervous_man_breathing");
            if (_loudGaspClip == null) _loudGaspClip = Resources.Load<AudioClip>("Audio/VO/sfx_nervous_man_gasp_loud");
            if (_cueClip == null) _cueClip = Resources.Load<AudioClip>("Audio/VO/sfx_skillcheck_cue");
            if (_successClip == null) _successClip = Resources.Load<AudioClip>("Audio/VO/sfx_skillcheck_success");
            if (_failClip == null) _failClip = Resources.Load<AudioClip>("Audio/VO/sfx_skillcheck_fail");

            if (_breathLoopSource == null)
            {
                var go = new GameObject("NervousBreathAudio");
                go.transform.SetParent(transform, false);
                _breathLoopSource = go.AddComponent<AudioSource>();
                _breathLoopSource.loop = true;
                _breathLoopSource.spatialBlend = 0f;
                _breathLoopSource.playOnAwake = false;
            }
            if (_sfxSource == null)
            {
                var go = new GameObject("SkillCheckSfxAudio");
                go.transform.SetParent(transform, false);
                _sfxSource = go.AddComponent<AudioSource>();
                _sfxSource.loop = false;
                _sfxSource.spatialBlend = 0f;
                _sfxSource.playOnAwake = false;
            }
        }

        private void HideAllUI()
        {
            if (_promptRoot != null && _promptRoot.activeSelf) _promptRoot.SetActive(false);
            if (_warningRoot != null && _warningRoot.activeSelf) _warningRoot.SetActive(false);
            if (_minigameRoot != null && _minigameRoot.activeSelf) _minigameRoot.SetActive(false);
        }

        private void RefreshFailPips()
        {
            if (_failPipImages == null) return;
            for (int i = 0; i < _failPipImages.Length; i++)
            {
                if (_failPipImages[i] != null)
                {
                    _failPipImages[i].color = i < _breathFailCount
                        ? new Color(0.96f, 0.22f, 0.20f, 1f)
                        : new Color(0.22f, 0.26f, 0.32f, 0.9f);
                }
            }
        }

        private void EnsureUI()
        {
            if (_canvas != null) return;
            EnsureProceduralRingSprites();
            Font font = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");

            var canvasGo = new GameObject("PveTableHideCanvas");
            _canvas = canvasGo.AddComponent<Canvas>();
            _canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            _canvas.sortingOrder = 140;
            var scaler = canvasGo.AddComponent<CanvasScaler>();
            scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            scaler.referenceResolution = new Vector2(1920f, 1080f);
            scaler.matchWidthOrHeight = 0.5f;

            // 1. Interaction Prompt Pill (Bottom Center)
            _promptRoot = new GameObject("TableHidePrompt", typeof(RectTransform), typeof(Image));
            _promptRoot.transform.SetParent(canvasGo.transform, false);
            var prRt = _promptRoot.GetComponent<RectTransform>();
            prRt.anchorMin = new Vector2(0.5f, 0.24f);
            prRt.anchorMax = new Vector2(0.5f, 0.24f);
            prRt.sizeDelta = new Vector2(360f, 36f);
            var prImg = _promptRoot.GetComponent<Image>();
            ScorchedProgressionUIManager.ApplySkinnedSprite(prImg, "ui_panel_glass_charcoal", new Color(0.95f, 0.96f, 0.98f, 0.92f));
            prImg.raycastTarget = false;
            _promptText = CreateText(_promptRoot.transform, "PromptLbl", font, 13, FontStyle.Bold, Color.white);
            Stretch(_promptText.rectTransform);
            _promptRoot.SetActive(false);

            // 2. Zombie Detecting Grace Warning Banner
            _warningRoot = new GameObject("ZombieDetectWarning", typeof(RectTransform), typeof(Image));
            _warningRoot.transform.SetParent(canvasGo.transform, false);
            var wRt = _warningRoot.GetComponent<RectTransform>();
            wRt.anchorMin = new Vector2(0.5f, 0.78f);
            wRt.anchorMax = new Vector2(0.5f, 0.78f);
            wRt.sizeDelta = new Vector2(540f, 36f);
            var wImg = _warningRoot.GetComponent<Image>();
            ScorchedProgressionUIManager.ApplySkinnedSprite(wImg, "ui_panel_glass_charcoal", new Color(0.85f, 0.24f, 0.20f, 0.94f));
            wImg.raycastTarget = false;
            _warningText = CreateText(_warningRoot.transform, "WarnLbl", font, 14, FontStyle.Bold, new Color(1f, 0.92f, 0.72f, 1f));
            Stretch(_warningText.rectTransform);
            _warningRoot.SetActive(false);

            // 3. Dead by Daylight Circular Breath-Control Skill Check Widget (Center)
            _minigameRoot = new GameObject("BreathSkillCheckRoot", typeof(RectTransform));
            _minigameRoot.transform.SetParent(canvasGo.transform, false);
            var mRt = _minigameRoot.GetComponent<RectTransform>();
            mRt.anchorMin = new Vector2(0.5f, 0.52f);
            mRt.anchorMax = new Vector2(0.5f, 0.52f);
            mRt.sizeDelta = new Vector2(260f, 260f);

            // Base Ring Track
            var trackGo = new GameObject("RingTrack", typeof(RectTransform), typeof(Image));
            trackGo.transform.SetParent(_minigameRoot.transform, false);
            var tRt = trackGo.GetComponent<RectTransform>();
            tRt.sizeDelta = new Vector2(180f, 180f);
            var tImg = trackGo.GetComponent<Image>();
            tImg.sprite = s_ringSprite;
            tImg.color = new Color(0.08f, 0.10f, 0.14f, 0.88f);
            tImg.raycastTarget = false;

            // Highlighted Success Zone Arc (Radial 360 Filled)
            var zoneGo = new GameObject("SuccessZoneArc", typeof(RectTransform), typeof(Image));
            zoneGo.transform.SetParent(_minigameRoot.transform, false);
            var zRt = zoneGo.GetComponent<RectTransform>();
            zRt.sizeDelta = new Vector2(180f, 180f);
            _ringSuccessArcImage = zoneGo.GetComponent<Image>();
            _ringSuccessArcImage.sprite = s_ringSprite;
            _ringSuccessArcImage.type = Image.Type.Filled;
            _ringSuccessArcImage.fillMethod = Image.FillMethod.Radial360;
            _ringSuccessArcImage.fillOrigin = (int)Image.Origin360.Top;
            _ringSuccessArcImage.fillClockwise = true;
            _ringSuccessArcImage.fillAmount = SuccessArcWidthDeg / 360f;
            _ringSuccessArcImage.color = new Color(1.0f, 0.82f, 0.22f, 0.98f);
            _ringSuccessArcImage.raycastTarget = false;

            // Rotating Pointer Needle
            var pivotGo = new GameObject("PointerPivot", typeof(RectTransform));
            pivotGo.transform.SetParent(_minigameRoot.transform, false);
            _pointerPivotRect = pivotGo.GetComponent<RectTransform>();
            _pointerPivotRect.sizeDelta = new Vector2(180f, 180f);

            var needleGo = new GameObject("Needle", typeof(RectTransform), typeof(Image));
            needleGo.transform.SetParent(_pointerPivotRect, false);
            var nRt = needleGo.GetComponent<RectTransform>();
            nRt.anchorMin = new Vector2(0.5f, 0.5f);
            nRt.anchorMax = new Vector2(0.5f, 0.5f);
            nRt.anchoredPosition = new Vector2(0f, 82f);
            nRt.sizeDelta = new Vector2(5f, 30f);
            var nImg = needleGo.GetComponent<Image>();
            nImg.color = Color.white;
            nImg.raycastTarget = false;

            // Center [E] Key Badge
            var keyGo = new GameObject("CenterKeyBadge", typeof(RectTransform), typeof(Image));
            keyGo.transform.SetParent(_minigameRoot.transform, false);
            var kRt = keyGo.GetComponent<RectTransform>();
            kRt.sizeDelta = new Vector2(46f, 46f);
            var kImg = keyGo.GetComponent<Image>();
            ScorchedProgressionUIManager.ApplySkinnedSprite(kImg, "ui_panel_glass_charcoal", Color.white);
            kImg.raycastTarget = false;
            var kTxt = CreateText(keyGo.transform, "KeyE", font, 20, FontStyle.Bold, Color.white);
            kTxt.text = "E";
            Stretch(kTxt.rectTransform);

            // Status Text & 3 Fail Pips below ring
            _minigameStatusText = CreateText(_minigameRoot.transform, "MinigameStatus", font, 13, FontStyle.Bold, Color.white);
            var sRt = _minigameStatusText.rectTransform;
            sRt.anchorMin = new Vector2(0.5f, 0f);
            sRt.anchorMax = new Vector2(0.5f, 0f);
            sRt.anchoredPosition = new Vector2(0f, -8f);
            sRt.sizeDelta = new Vector2(380f, 24f);

            _failPipImages = new Image[MaxBreathFailsBeforeExposed];
            for (int i = 0; i < MaxBreathFailsBeforeExposed; i++)
            {
                var pipGo = new GameObject($"FailPip_{i}", typeof(RectTransform), typeof(Image));
                pipGo.transform.SetParent(_minigameRoot.transform, false);
                var pRt = pipGo.GetComponent<RectTransform>();
                pRt.anchorMin = new Vector2(0.5f, 0f);
                pRt.anchorMax = new Vector2(0.5f, 0f);
                pRt.anchoredPosition = new Vector2((i - 1) * 26f, -34f);
                pRt.sizeDelta = new Vector2(16f, 16f);
                var pImg = pipGo.GetComponent<Image>();
                pImg.sprite = s_circleSprite;
                pImg.color = new Color(0.22f, 0.26f, 0.32f, 0.9f);
                pImg.raycastTarget = false;
                _failPipImages[i] = pImg;
            }

            _minigameRoot.SetActive(false);
        }

        private static void EnsureProceduralRingSprites()
        {
            if (s_ringSprite != null && s_circleSprite != null) return;
            const int sz = 128;
            Texture2D ringTex = new Texture2D(sz, sz, TextureFormat.RGBA32, false);
            Texture2D circTex = new Texture2D(32, 32, TextureFormat.RGBA32, false);
            Color[] rp = new Color[sz * sz];
            float c = sz * 0.5f;
            for (int y = 0; y < sz; y++)
            {
                for (int x = 0; x < sz; x++)
                {
                    float d = Vector2.Distance(new Vector2(x, y), new Vector2(c, c));
                    float alpha = (d >= 48f && d <= 60f) ? 1f : 0f;
                    rp[y * sz + x] = new Color(1f, 1f, 1f, alpha);
                }
            }
            ringTex.SetPixels(rp);
            ringTex.Apply(false, false);
            s_ringSprite = Sprite.Create(ringTex, new Rect(0, 0, sz, sz), new Vector2(0.5f, 0.5f), 100f);

            Color[] cp = new Color[32 * 32];
            for (int y = 0; y < 32; y++)
            {
                for (int x = 0; x < 32; x++)
                {
                    float d = Vector2.Distance(new Vector2(x, y), new Vector2(15.5f, 15.5f));
                    cp[y * 32 + x] = new Color(1f, 1f, 1f, d <= 13.5f ? 1f : 0f);
                }
            }
            circTex.SetPixels(cp);
            circTex.Apply(false, false);
            s_circleSprite = Sprite.Create(circTex, new Rect(0, 0, 32, 32), new Vector2(0.5f, 0.5f), 100f);
        }

        private static Text CreateText(Transform parent, string name, Font font, int size, FontStyle style, Color col)
        {
            var go = new GameObject(name, typeof(RectTransform), typeof(Text));
            go.transform.SetParent(parent, false);
            var t = go.GetComponent<Text>();
            t.font = font;
            t.fontSize = size;
            t.fontStyle = style;
            t.alignment = TextAnchor.MiddleCenter;
            t.color = col;
            t.raycastTarget = false;
            return t;
        }

        private static void Stretch(RectTransform rt)
        {
            rt.anchorMin = Vector2.zero;
            rt.anchorMax = Vector2.one;
            rt.offsetMin = Vector2.zero;
            rt.offsetMax = Vector2.zero;
        }
    }
}
