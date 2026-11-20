using UnityEngine;
using UnityEngine.UI;
using Unity.Netcode;
using Scorched.Backend;
using Scorched.Combat;
using Scorched.Player;
using Scorched.Survival;

namespace Scorched.UI
{
    /// <summary>
    /// World-space billboard overhead callsign nameplate for PVE Co-Op survivors.
    /// Automatically visible above all allied players in PVE mode, and strictly hidden
    /// in FFA/competitive modes or on the local player.
    /// </summary>
    [DisallowMultipleComponent]
    public class PlayerOverheadNameplate : MonoBehaviour
    {
        private PlayerHealthController _health;
        private PlayerMovement _movement;
        private PlayerCloudIdentitySync _identitySync;
        private Transform _headAnchor;

        private GameObject _canvasGo;
        private Canvas _worldCanvas;
        private Image _bgImage;
        private Text _nameText;
        private Outline _bgOutline;
        private string _lastDisplayText;
        private PlayerLifeState _lastState = (PlayerLifeState)255;

        private void Awake()
        {
            _health = GetComponent<PlayerHealthController>();
            _movement = GetComponent<PlayerMovement>();
            _identitySync = GetComponent<PlayerCloudIdentitySync>();
            BuildNameplateUI();
        }

        private void BuildNameplateUI()
        {
            if (_canvasGo != null) return;

            _canvasGo = new GameObject("PVE_OverheadNameplate");
            _canvasGo.transform.SetParent(transform, false);
            _canvasGo.transform.localPosition = new Vector3(0f, 2.15f, 0f);
            _canvasGo.transform.localScale = Vector3.one * 0.006f;

            _worldCanvas = _canvasGo.AddComponent<Canvas>();
            _worldCanvas.renderMode = RenderMode.WorldSpace;
            _worldCanvas.sortingOrder = 25;

            var rt = _canvasGo.GetComponent<RectTransform>();
            rt.sizeDelta = new Vector2(380f, 54f);

            var bgGo = new GameObject("PillBg", typeof(RectTransform), typeof(Image), typeof(Outline));
            bgGo.transform.SetParent(_canvasGo.transform, false);
            var bgRt = bgGo.GetComponent<RectTransform>();
            bgRt.anchorMin = Vector2.zero;
            bgRt.anchorMax = Vector2.one;
            bgRt.offsetMin = Vector2.zero;
            bgRt.offsetMax = Vector2.zero;

            _bgImage = bgGo.GetComponent<Image>();
            _bgImage.color = new Color(0.03f, 0.06f, 0.08f, 0.78f);
            _bgImage.raycastTarget = false;

            _bgOutline = bgGo.GetComponent<Outline>();
            _bgOutline.effectColor = new Color(0.24f, 0.88f, 0.68f, 0.85f);
            _bgOutline.effectDistance = new Vector2(1.5f, -1.5f);

            var txtGo = new GameObject("CallsignText", typeof(RectTransform), typeof(Text), typeof(Shadow));
            txtGo.transform.SetParent(bgGo.transform, false);
            var txtRt = txtGo.GetComponent<RectTransform>();
            txtRt.anchorMin = Vector2.zero;
            txtRt.anchorMax = Vector2.one;
            txtRt.offsetMin = new Vector2(10f, 4f);
            txtRt.offsetMax = new Vector2(-10f, -4f);

            _nameText = txtGo.GetComponent<Text>();
            _nameText.font = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
            _nameText.fontSize = 28;
            _nameText.fontStyle = FontStyle.Bold;
            _nameText.alignment = TextAnchor.MiddleCenter;
            _nameText.horizontalOverflow = HorizontalWrapMode.Overflow;
            _nameText.verticalOverflow = VerticalWrapMode.Overflow;
            _nameText.color = Color.white;
            _nameText.raycastTarget = false;

            var shadow = txtGo.GetComponent<Shadow>();
            shadow.effectColor = new Color(0f, 0f, 0f, 0.95f);
            shadow.effectDistance = new Vector2(2f, -2f);

            _canvasGo.SetActive(false);
        }

        private void LateUpdate()
        {
            if (_canvasGo == null) return;

            bool shouldShow = ShouldDisplayNameplate();
            if (!shouldShow)
            {
                if (_canvasGo.activeSelf) _canvasGo.SetActive(false);
                return;
            }

            Camera cam = Camera.main;
            if (cam == null)
            {
                if (_canvasGo.activeSelf) _canvasGo.SetActive(false);
                return;
            }

            float dist = Vector3.Distance(cam.transform.position, transform.position);
            if (dist > 95f)
            {
                if (_canvasGo.activeSelf) _canvasGo.SetActive(false);
                return;
            }

            if (!_canvasGo.activeSelf) _canvasGo.SetActive(true);

            // Track head bone / crouch height cleanly
            if (_headAnchor == null)
            {
                var anim = GetComponent<Animator>() ?? GetComponentInChildren<Animator>();
                if (anim != null && anim.isHuman)
                {
                    _headAnchor = anim.GetBoneTransform(HumanBodyBones.Head);
                }
            }

            Vector3 targetPos;
            if (_headAnchor != null)
            {
                targetPos = _headAnchor.position + Vector3.up * 0.42f;
            }
            else
            {
                float heightOffset = (_health != null && !_health.IsAlive) || (_movement != null && _movement.IsCrouching) ? 1.35f : 2.15f;
                targetPos = transform.position + Vector3.up * heightOffset;
            }

            _canvasGo.transform.position = targetPos;
            _canvasGo.transform.rotation = Quaternion.LookRotation(_canvasGo.transform.position - cam.transform.position, Vector3.up);

            // Keep readable across 3m..95m without growing giant at long range
            float scaleFactor = Mathf.Clamp(0.0045f + dist * 0.00018f, 0.0045f, 0.014f);
            _canvasGo.transform.localScale = Vector3.one * scaleFactor;

            RefreshNameAndColor();
        }

        private bool ShouldDisplayNameplate()
        {
            if (!Application.isPlaying || MainMenuUIManager.IsMenuOpen) return false;

            if (_health == null) _health = GetComponent<PlayerHealthController>();
            if (_movement == null) _movement = GetComponent<PlayerMovement>();

            // Never display floating over our own head
            if (_movement != null)
            {
                if (!_movement.IsSpawned || _movement.IsOwner) return false;
            }
            else if (_health != null)
            {
                if (!_health.IsSpawned || _health.IsOwner) return false;
            }

            var matchMgr = NetworkMatchManager.Instance;
            bool isPve = (matchMgr != null && matchMgr.IsPvEMode) || HeatwaveHazardManager.IsPveNoFloodMode;
            return isPve;
        }

        private void RefreshNameAndColor()
        {
            string callsign = ResolveCallsign();
            PlayerLifeState state = _health != null ? _health.LifeState : PlayerLifeState.Alive;

            string formatted = state switch
            {
                PlayerLifeState.Downed => $"[DOWN] {callsign}",
                PlayerLifeState.Dead => $"[DEAD] {callsign}",
                _ => callsign
            };

            if (formatted != _lastDisplayText)
            {
                _lastDisplayText = formatted;
                _nameText.text = formatted;
            }

            if (state != _lastState)
            {
                _lastState = state;
                switch (state)
                {
                    case PlayerLifeState.Downed:
                        _nameText.color = new Color(1.0f, 0.72f, 0.22f, 1f);
                        if (_bgOutline != null) _bgOutline.effectColor = new Color(1.0f, 0.62f, 0.15f, 0.95f);
                        break;
                    case PlayerLifeState.Dead:
                        _nameText.color = new Color(0.68f, 0.70f, 0.74f, 0.85f);
                        if (_bgOutline != null) _bgOutline.effectColor = new Color(0.55f, 0.58f, 0.62f, 0.65f);
                        break;
                    default:
                        _nameText.color = new Color(0.92f, 1.0f, 0.96f, 1f);
                        if (_bgOutline != null) _bgOutline.effectColor = new Color(0.24f, 0.92f, 0.68f, 0.90f);
                        break;
                }
            }
        }

        private string ResolveCallsign()
        {
            if (_identitySync == null) _identitySync = GetComponent<PlayerCloudIdentitySync>();
            if (_identitySync != null)
            {
                string synced = _identitySync.SyncedDisplayName.Value.ToString();
                if (!string.IsNullOrWhiteSpace(synced))
                {
                    return synced.Trim().ToUpperInvariant();
                }
            }

            ulong ownerId = _health != null ? _health.OwnerClientId : (_movement != null ? _movement.OwnerClientId : 0UL);
            var mm = NetworkMatchManager.Instance;
            if (mm != null && mm.RoomSlots != null)
            {
                for (int i = 0; i < mm.RoomSlots.Count; i++)
                {
                    if (mm.RoomSlots[i].ClientId == ownerId && !string.IsNullOrWhiteSpace(mm.RoomSlots[i].DisplayName))
                    {
                        return mm.RoomSlots[i].DisplayName.Trim().ToUpperInvariant();
                    }
                }
            }

            return $"SURVIVOR {ownerId + 1}";
        }
    }
}
