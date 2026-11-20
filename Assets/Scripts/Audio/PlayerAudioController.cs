using Unity.Netcode;
using UnityEngine;
using Scorched.Combat;
using Scorched.Inventory;
using Scorched.Player;
using Scorched.Survival;
using Scorched.Weapons;

namespace Scorched.Audio
{
    /// <summary>
    /// Networked 3D player locomotion, stance, weapon/item switching, reload, combat hit,
    /// DBNO heartbeat loop, and death audio controller for SCORCHED.
    /// </summary>
    [DisallowMultipleComponent]
    public class PlayerAudioController : NetworkBehaviour
    {
        private const float WalkStepInterval = 0.417f;      // Matches Jog.fbx 0.833s / 2
        private const float RunStepInterval = 0.317f;       // Matches Running.fbx 0.633s / 2
        private const float CrouchRunStepInterval = 0.383f; // Matches Crouched Run.fbx 0.767s / 2
        private const float MinAnimStepCooldown = 0.16f;
        private const float DefaultMax3DDistance = 32.0f;
        private const float WeaponFireMax3DDistance = 68.0f;
        private const float CrouchStealthMaxDistance = 10.0f;

        private static readonly int AnimStateJog = Animator.StringToHash("Jog");
        private static readonly int AnimStateRunning = Animator.StringToHash("Running");
        private static readonly int AnimStateCrouchedRun = Animator.StringToHash("Crouched Run");
        private static readonly RaycastHit[] s_SurfaceHits = new RaycastHit[8];

        [Header("Audio Sources")]
        [SerializeField] private AudioSource _footstepAndCombat3DSource;
        [SerializeField] private AudioSource _weaponFire3DSource;
        [SerializeField] private AudioSource _criticalHeartbeatSource;
        [SerializeField] private AudioSource _breathIdleSource;
        [SerializeField] private AudioSource _breathRunSource;

        [Header("Serialized Fallback Clips - Solar Drought (Dry Ground, Concrete & Metal)")]
        [SerializeField] private AudioClip[] _droughtWalkSteps = new AudioClip[4];
        [SerializeField] private AudioClip[] _droughtRunSteps = new AudioClip[4];
        [SerializeField] private AudioClip[] _droughtCrouchRunSteps = new AudioClip[4];
        [SerializeField] private AudioClip[] _droughtEnemySteps = new AudioClip[4];
        [SerializeField] private AudioClip[] _droughtConcreteWalkSteps = new AudioClip[4];
        [SerializeField] private AudioClip[] _droughtConcreteRunSteps = new AudioClip[4];
        [SerializeField] private AudioClip[] _droughtConcreteCrouchRunSteps = new AudioClip[4];
        [SerializeField] private AudioClip[] _droughtMetalWalkSteps = new AudioClip[4];
        [SerializeField] private AudioClip[] _droughtMetalRunSteps = new AudioClip[4];
        [SerializeField] private AudioClip[] _droughtMetalCrouchRunSteps = new AudioClip[4];

        [Header("Serialized Fallback Clips - Monsoon Deluge (Wet Ground, Concrete & Metal)")]
        [SerializeField] private AudioClip[] _monsoonMudWalkSteps = new AudioClip[4];
        [SerializeField] private AudioClip[] _monsoonMudRunSteps = new AudioClip[4];
        [SerializeField] private AudioClip[] _monsoonMudCrouchRunSteps = new AudioClip[4];
        [SerializeField] private AudioClip[] _monsoonMudEnemySteps = new AudioClip[4];
        [SerializeField] private AudioClip[] _monsoonConcreteWalkSteps = new AudioClip[4];
        [SerializeField] private AudioClip[] _monsoonConcreteRunSteps = new AudioClip[4];
        [SerializeField] private AudioClip[] _monsoonConcreteCrouchRunSteps = new AudioClip[4];
        [SerializeField] private AudioClip[] _monsoonMetalWalkSteps = new AudioClip[4];
        [SerializeField] private AudioClip[] _monsoonMetalRunSteps = new AudioClip[4];
        [SerializeField] private AudioClip[] _monsoonMetalCrouchRunSteps = new AudioClip[4];

        [Header("Serialized Fallback Clips - Monsoon Floodwater (Auto-Wired)")]
        [SerializeField] private AudioClip[] _floodWadeWalkSteps = new AudioClip[4];
        [SerializeField] private AudioClip[] _floodChurnRunSteps = new AudioClip[4];
        [SerializeField] private AudioClip[] _floodSloshCrouchSteps = new AudioClip[4];
        [SerializeField] private AudioClip[] _floodSplashEnemySteps = new AudioClip[4];

        [Header("Serialized Fallback Clips - Stance, Jump & Combat (Auto-Wired)")]
        [SerializeField] private AudioClip _stanceStandToCrouch;
        [SerializeField] private AudioClip _jumpLaunch;
        [SerializeField] private AudioClip _jumpLandDry;
        [SerializeField] private AudioClip _jumpLandWetSplash;
        [SerializeField] private AudioClip _breathIdleLoop;
        [SerializeField] private AudioClip _breathRunLoop;
        [SerializeField] private AudioClip[] _ak47FireShots = new AudioClip[4];
        [SerializeField] private AudioClip _ak47Reload;
        [SerializeField] private AudioClip _bulletHitSelf;
        [SerializeField] private AudioClip _bulletHitEnemy;
        [SerializeField] private AudioClip _beingStabbed;
        [SerializeField] private AudioClip _criticalDownEnter;
        [SerializeField] private AudioClip _criticalDownHeartbeatLoop;
        [SerializeField] private AudioClip _playerDeath;
        [SerializeField] private AudioClip[] _playerDeaths = new AudioClip[4];

        private PlayerMovement _playerMovement;
        private CharacterController _characterController;
        private Animator _animator;
        private PlayerHealthController _healthController;
        private PlayerHotbarController _hotbar;
        private NetworkWeaponController _weaponController;
        private PlayerMeleeController _meleeController;

        private bool _wasGrounded = true;
        private bool _wasCrouching = false;
        private float _airborneDuration = 0f;
        private float _stepTimer = 0f;
        private int _lastAnimStateHash = 0;
        private float _lastAnimPhase = 0f;
        private float _lastAnimStepTime = -10f;
        private int _lastClipIndex = -1;
        private float _lastCrouchSfxTime = -10f;
        private Vector3 _prevWorldPos;
        private float _smoothedRemoteHorizSpeed = 0f;
        private float _lastRemoteRpcStepTime = -10f;
        private float _sprintRecoveryTimer = 0f;

        private bool _equipStateInitialized = false;
        private ScorchedAudioItemCategory _lastEquippedAudioCategory = ScorchedAudioItemCategory.Knife;
        private PlayerLifeState _lastObservedLifeState = PlayerLifeState.Alive;

        private void Awake()
        {
            CacheComponents();
            EnsureAudioSources();
        }

        private void CacheComponents()
        {
            if (_playerMovement == null) _playerMovement = GetComponent<PlayerMovement>();
            if (_characterController == null) _characterController = GetComponent<CharacterController>();
            if (_animator == null) _animator = GetComponentInChildren<Animator>();
            if (_healthController == null) _healthController = GetComponent<PlayerHealthController>();
            if (_hotbar == null) _hotbar = GetComponent<PlayerHotbarController>();
            if (_weaponController == null) _weaponController = GetComponent<NetworkWeaponController>();
            if (_meleeController == null) _meleeController = GetComponent<PlayerMeleeController>();
        }

        public void EnsureAudioSources()
        {
            if (_footstepAndCombat3DSource == null)
            {
                var existing = transform.Find("FootstepAndCombat3DSource");
                GameObject go = existing != null ? existing.gameObject : new GameObject("FootstepAndCombat3DSource");
                if (existing == null)
                {
                    go.transform.SetParent(transform, false);
                    go.transform.localPosition = new Vector3(0f, 0.2f, 0f);
                }

                _footstepAndCombat3DSource = go.GetComponent<AudioSource>();
                if (_footstepAndCombat3DSource == null)
                {
                    _footstepAndCombat3DSource = go.AddComponent<AudioSource>();
                }
            }

            _footstepAndCombat3DSource.playOnAwake = false;
            _footstepAndCombat3DSource.loop = false;
            _footstepAndCombat3DSource.dopplerLevel = 0.0f;
            _footstepAndCombat3DSource.rolloffMode = AudioRolloffMode.Linear;
            _footstepAndCombat3DSource.minDistance = 2.5f;
            _footstepAndCombat3DSource.maxDistance = DefaultMax3DDistance;

            if (_weaponFire3DSource == null)
            {
                var existing = transform.Find("WeaponFire3DSource");
                GameObject go = existing != null ? existing.gameObject : new GameObject("WeaponFire3DSource");
                if (existing == null)
                {
                    go.transform.SetParent(transform, false);
                    go.transform.localPosition = new Vector3(0f, 1.35f, 0.45f);
                }

                _weaponFire3DSource = go.GetComponent<AudioSource>();
                if (_weaponFire3DSource == null) _weaponFire3DSource = go.AddComponent<AudioSource>();
            }
            _weaponFire3DSource.playOnAwake = false;
            _weaponFire3DSource.loop = false;
            _weaponFire3DSource.dopplerLevel = 0.0f;
            _weaponFire3DSource.rolloffMode = AudioRolloffMode.Linear;
            _weaponFire3DSource.minDistance = 4.0f;
            _weaponFire3DSource.maxDistance = WeaponFireMax3DDistance;
            ApplySpatialBlendForOwnership();

            if (_criticalHeartbeatSource == null)
            {
                var existing = transform.Find("CriticalHeartbeatSource");
                GameObject go = existing != null ? existing.gameObject : new GameObject("CriticalHeartbeatSource");
                if (existing == null)
                {
                    go.transform.SetParent(transform, false);
                    go.transform.localPosition = Vector3.zero;
                }

                _criticalHeartbeatSource = go.GetComponent<AudioSource>();
                if (_criticalHeartbeatSource == null)
                {
                    _criticalHeartbeatSource = go.AddComponent<AudioSource>();
                }
            }

            _criticalHeartbeatSource.playOnAwake = false;
            _criticalHeartbeatSource.loop = true;
            _criticalHeartbeatSource.spatialBlend = 0.0f;
            _criticalHeartbeatSource.volume = 0.88f;
            var hbClip = ResolveSingleClip(_criticalDownHeartbeatLoop, ScorchedAudioManager.Instance?.CriticalDownHeartbeatLoopClip, "sfx_critical_down_heartbeat_loop");
            if (hbClip != null) _criticalHeartbeatSource.clip = hbClip;

            _breathIdleSource = EnsureChild2DLoopSource(_breathIdleSource, "BreathIdleLoopSource", ResolveSingleClip(_breathIdleLoop, ScorchedAudioManager.Instance?.BreathIdleLoopClip, "sfx_breath_idle_loop"));
            _breathRunSource = EnsureChild2DLoopSource(_breathRunSource, "BreathRunLoopSource", ResolveSingleClip(_breathRunLoop, ScorchedAudioManager.Instance?.BreathRunLoopClip, "sfx_breath_run_loop"));
        }

        private AudioSource EnsureChild2DLoopSource(AudioSource current, string childName, AudioClip clip)
        {
            if (current == null)
            {
                var existing = transform.Find(childName);
                GameObject go = existing != null ? existing.gameObject : new GameObject(childName);
                if (existing == null)
                {
                    go.transform.SetParent(transform, false);
                    go.transform.localPosition = Vector3.zero;
                }

                current = go.GetComponent<AudioSource>();
                if (current == null) current = go.AddComponent<AudioSource>();
            }

            current.playOnAwake = false;
            current.loop = true;
            current.spatialBlend = 0.0f;
            if (!Application.isPlaying) current.volume = 0f;
            if (clip != null) current.clip = clip;
            return current;
        }

        private void ApplySpatialBlendForOwnership()
        {
            bool isLocalOwner = !IsSpawned || IsOwner;
            if (_footstepAndCombat3DSource != null)
            {
                _footstepAndCombat3DSource.spatialBlend = isLocalOwner ? 0.15f : 1.0f;
            }
            if (_weaponFire3DSource != null)
            {
                _weaponFire3DSource.spatialBlend = isLocalOwner ? 0.18f : 1.0f;
            }
        }

        public override void OnNetworkSpawn()
        {
            base.OnNetworkSpawn();
            CacheComponents();
            EnsureAudioSources();
            ApplySpatialBlendForOwnership();

            _prevWorldPos = transform.position;
            _wasGrounded = _playerMovement == null || _playerMovement.IsGrounded;
            _wasCrouching = _playerMovement != null && _playerMovement.IsCrouching;
            _lastObservedLifeState = _healthController != null ? _healthController.LifeState : PlayerLifeState.Alive;

            if (_healthController != null)
            {
                _healthController.OnLifeStateChanged += HandleLifeStateChanged;
            }

            if (_hotbar != null)
            {
                _hotbar.OnHotbarUpdated += HandleEquipmentStatePotentiallyChanged;
            }

            RefreshInitialEquipCategory();
        }

        public override void OnNetworkDespawn()
        {
            if (_healthController != null)
            {
                _healthController.OnLifeStateChanged -= HandleLifeStateChanged;
            }

            if (_hotbar != null)
            {
                _hotbar.OnHotbarUpdated -= HandleEquipmentStatePotentiallyChanged;
            }

            StopHeartbeatLoop();
            StopBreathingLoops();
            base.OnNetworkDespawn();
        }

        private void Start()
        {
            ScorchedAudioManager.EnsureInstance();
            CacheComponents();
            EnsureAudioSources();
            _prevWorldPos = transform.position;

            if (!IsSpawned)
            {
                _wasGrounded = _playerMovement == null || _playerMovement.IsGrounded;
                _wasCrouching = _playerMovement != null && _playerMovement.IsCrouching;
                _lastObservedLifeState = _healthController != null ? _healthController.LifeState : PlayerLifeState.Alive;

                if (_healthController != null)
                {
                    _healthController.OnLifeStateChanged += HandleLifeStateChanged;
                }
                if (_hotbar != null)
                {
                    _hotbar.OnHotbarUpdated += HandleEquipmentStatePotentiallyChanged;
                }
                RefreshInitialEquipCategory();
            }
        }

        public override void OnDestroy()
        {
            if (_healthController != null)
            {
                _healthController.OnLifeStateChanged -= HandleLifeStateChanged;
            }
            if (_hotbar != null)
            {
                _hotbar.OnHotbarUpdated -= HandleEquipmentStatePotentiallyChanged;
            }
            StopHeartbeatLoop();
            StopBreathingLoops();
            base.OnDestroy();
        }

        private static bool IsGameplayAudioSuppressed()
        {
            if (string.Equals(UnityEngine.SceneManagement.SceneManager.GetActiveScene().name, "MainMenu", System.StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }

            if (Scorched.UI.MainMenuUIManager.IsMainMenuOpen)
            {
                return true;
            }

            var matchMgr = Scorched.Combat.NetworkMatchManager.Instance;
            return matchMgr != null && matchMgr.IsPreMatchFrozen;
        }

        private static float GetEffectiveSfxVolumeScale()
        {
            var mgr = ScorchedAudioManager.Instance;
            return mgr != null
                ? mgr.SfxVolumeScale
                : Scorched.Settings.ScorchedSettingsManager.SfxVolume * ScorchedAudioManager.DefaultSfxMixTrim;
        }

        private void Update()
        {
            float dt = Time.deltaTime;
            if (dt <= 0.0001f) return;

            bool isLocalOwner = !IsSpawned || IsOwner;
            ApplySpatialBlendForOwnership();

            if (IsGameplayAudioSuppressed())
            {
                StopBreathingLoops();
                StopHeartbeatLoop();
                _stepTimer = 0f;
                _airborneDuration = 0f;
                _sprintRecoveryTimer = 0f;
                _prevWorldPos = transform.position;
                return;
            }

            float sfxScale = GetEffectiveSfxVolumeScale();
            if (_footstepAndCombat3DSource != null) _footstepAndCombat3DSource.volume = sfxScale;
            if (_weaponFire3DSource != null) _weaponFire3DSource.volume = sfxScale;
            if (_criticalHeartbeatSource != null) _criticalHeartbeatSource.volume = 0.72f * sfxScale;

            if (isLocalOwner)
            {
                UpdateEquipmentSwitchTracking();
            }

            if (_healthController != null && _healthController.LifeState != PlayerLifeState.Downed &&
                _criticalHeartbeatSource != null && _criticalHeartbeatSource.isPlaying)
            {
                StopHeartbeatLoop();
            }

            UpdateMovementAndStanceAudio(dt, isLocalOwner);
            _prevWorldPos = transform.position;
        }

        #region Movement, Stance & 3D Footsteps
        private void UpdateMovementAndStanceAudio(float dt, bool isLocalOwner)
        {
            if (_healthController != null && !_healthController.IsAlive)
            {
                _stepTimer = 0f;
                _airborneDuration = 0f;
                _wasGrounded = true;
                _sprintRecoveryTimer = 0f;
                StopBreathingLoops();
                return;
            }

            bool isCrouching = _playerMovement != null && _playerMovement.IsCrouching;
            bool isSprinting = _playerMovement != null && _playerMovement.IsSprinting;

            bool isGrounded;
            float horizSpeed;
            float vertVel;

            if (isLocalOwner && _characterController != null)
            {
                isGrounded = _playerMovement != null ? _playerMovement.IsGrounded : _characterController.isGrounded;
                Vector3 ccVel = _characterController.velocity;
                vertVel = ccVel.y;
                horizSpeed = new Vector2(ccVel.x, ccVel.z).magnitude;
                if (horizSpeed < 0.05f && _playerMovement != null)
                {
                    Vector3 wv = _playerMovement.WorldVelocity;
                    horizSpeed = new Vector2(wv.x, wv.z).magnitude;
                }
            }
            else
            {
                isGrounded = _playerMovement == null || !_playerMovement.IsAirborne;
                Vector3 delta = transform.position - _prevWorldPos;
                float rawHoriz = new Vector2(delta.x, delta.z).magnitude / dt;
                _smoothedRemoteHorizSpeed = Mathf.Lerp(_smoothedRemoteHorizSpeed, rawHoriz, Mathf.Clamp01(dt * 14f));
                horizSpeed = _smoothedRemoteHorizSpeed;
                vertVel = delta.y / dt;
            }

            UpdateBreathingAudio(dt, isLocalOwner, isGrounded, isSprinting, horizSpeed);

            // 1. Standing <-> Crouch transition (local tactile feedback only; stealth crouching bypasses peer audio alerts)
            if (isCrouching != _wasCrouching)
            {
                _wasCrouching = isCrouching;
                if (isLocalOwner)
                {
                    PlayStanceCrouchLocal();
                }
            }

            // 2. Jump Launch & Landing (owner detects exact ground transitions + unreliable RPC)
            if (isLocalOwner)
            {
                if (_wasGrounded && !isGrounded && (vertVel > 1.5f || (_playerMovement != null && _playerMovement.IsAirborne)))
                {
                    PlayJumpLaunchLocal();
                    if (IsSpawned)
                    {
                        BroadcastJumpLaunchServerRpc();
                    }
                }

                if (!isGrounded)
                {
                    _airborneDuration += dt;
                }
                else
                {
                    if (!_wasGrounded && _airborneDuration > 0.15f)
                    {
                        FootstepSurface landSurface = GetCurrentFootstepSurface(out _);
                    PlayJumpLandLocal(landSurface);
                    if (!IsSpawned || IsServer)
                    {
                        Scorched.AI.PveZombieNoiseBus.EmitNoise(transform.position, 20.0f);
                    }
                    if (IsSpawned)
                    {
                        BroadcastJumpLandServerRpc((byte)landSurface);
                    }
                    }
                    _airborneDuration = 0f;
                }
            }
            _wasGrounded = isGrounded;

            // 3. Animation phase-locked footsteps synced to Jog (0.31/0.81), Running (0.37/0.83), and Crouched Run (0.39/0.95)
            // For networked non-owner avatars receiving owner RPC footsteps, avoid double-playing locally.
            if (!isLocalOwner && (Time.unscaledTime - _lastRemoteRpcStepTime) < 1.0f)
            {
                return;
            }

            if (!isGrounded || horizSpeed < 0.55f)
            {
                _stepTimer = Mathf.Min(_stepTimer, 0.18f);
                _lastAnimStateHash = 0;
                _lastAnimPhase = 0f;
                return;
            }

            // Crouching while moving on the ground plays quiet stealth crouch-run locally while staying silent to other players
            if (isCrouching && !isLocalOwner)
            {
                return;
            }

            bool triggeredStep = TryConsumeAnimationFootstep(out bool animUsesSprint);
            bool effectiveSprint = isSprinting || (!isCrouching && animUsesSprint);

            if (!triggeredStep)
            {
                float targetInterval = isCrouching
                    ? CrouchRunStepInterval
                    : (effectiveSprint ? RunStepInterval : WalkStepInterval);

                // Only use fallback cadence timer when Animator isn't driving a tracked locomotion clip yet
                if (!IsPlayingTrackedLocomotionClip())
                {
                    _stepTimer += dt;
                    if (_stepTimer >= targetInterval)
                    {
                        _stepTimer -= targetInterval;
                        triggeredStep = true;
                    }
                }
            }
            else
            {
                _stepTimer = 0f;
            }

            if (triggeredStep)
            {
                FootstepSurface surface = GetCurrentFootstepSurface(out float submergeDepth);
                float pitch = ComputeFootstepPitch(surface, submergeDepth);
                PlayFootstepAudio(isLocalOwner, surface, isCrouching, effectiveSprint, pitch);

                if (!IsSpawned || IsServer)
                {
                    float noiseRadius = isCrouching ? 4.5f : (effectiveSprint ? 26.0f : 14.0f);
                    Scorched.AI.PveZombieNoiseBus.EmitNoise(transform.position, noiseRadius);
                }

                // Never broadcast crouch steps over network so stealth crouching keeps player undetected
                if (isLocalOwner && IsSpawned && !isCrouching)
                {
                    BroadcastFootstepServerRpc((byte)surface, false, effectiveSprint, pitch);
                }
            }
        }

        private bool IsPlayingTrackedLocomotionClip()
        {
            if (_animator == null) return false;
            int hash = _animator.GetCurrentAnimatorStateInfo(0).shortNameHash;
            return hash == AnimStateJog || hash == AnimStateRunning || hash == AnimStateCrouchedRun;
        }

        private bool TryConsumeAnimationFootstep(out bool animIsSprint)
        {
            animIsSprint = false;
            if (_animator == null) return false;

            var st = _animator.GetCurrentAnimatorStateInfo(0);
            int hash = st.shortNameHash;

            float plantA, plantB;
            if (hash == AnimStateJog)
            {
                plantA = 0.31f;
                plantB = 0.81f;
            }
            else if (hash == AnimStateRunning)
            {
                plantA = 0.37f;
                plantB = 0.83f;
                animIsSprint = true;
            }
            else if (hash == AnimStateCrouchedRun)
            {
                plantA = 0.39f;
                plantB = 0.95f;
            }
            else
            {
                _lastAnimStateHash = 0;
                return false;
            }

            float curPhase = st.normalizedTime - Mathf.Floor(st.normalizedTime);
            if (_lastAnimStateHash != hash)
            {
                _lastAnimStateHash = hash;
                _lastAnimPhase = curPhase;
                return false;
            }

            bool crossed = HasPhaseCrossed(_lastAnimPhase, curPhase, plantA) ||
                           HasPhaseCrossed(_lastAnimPhase, curPhase, plantB);
            _lastAnimPhase = curPhase;

            if (!crossed) return false;
            if (Time.unscaledTime - _lastAnimStepTime < MinAnimStepCooldown) return false;

            _lastAnimStepTime = Time.unscaledTime;
            return true;
        }

        private static bool HasPhaseCrossed(float prev, float cur, float target)
        {
            if (cur >= prev)
            {
                return prev < target && cur >= target;
            }
            return target >= prev || target <= cur;
        }

        public FootstepSurface GetCurrentFootstepSurface(out float submergeDepth)
        {
            submergeDepth = 0f;
            var hazard = HeatwaveHazardManager.Instance;
            bool isMonsoon = hazard != null && hazard.IsMonsoonMode;

            if (isMonsoon)
            {
                float floodY = hazard.CurrentFloodWaterY;
                float hazardDepth = floodY > -100f ? Mathf.Max(0f, floodY - transform.position.y) : 0f;
                float moveDepth = _playerMovement != null ? _playerMovement.CurrentWaterSubmersionDepth : 0f;
                submergeDepth = Mathf.Max(hazardDepth, moveDepth);

                if (submergeDepth >= 0.08f)
                {
                    return FootstepSurface.FloodSubmergedWade;
                }
            }

            SurfaceMaterialKind kind = DetectGroundMaterialKind();
            return (isMonsoon, kind) switch
            {
                (true, SurfaceMaterialKind.Metal) => FootstepSurface.MonsoonWetMetal,
                (true, SurfaceMaterialKind.Concrete) => FootstepSurface.MonsoonWetConcrete,
                (true, _) => FootstepSurface.MonsoonWetMud,
                (false, SurfaceMaterialKind.Metal) => FootstepSurface.DroughtDryMetal,
                (false, SurfaceMaterialKind.Concrete) => FootstepSurface.DroughtDryConcrete,
                _ => FootstepSurface.DroughtDryCrunch
            };
        }

        private enum SurfaceMaterialKind : byte { Ground = 0, Concrete = 1, Metal = 2 }

        private SurfaceMaterialKind DetectGroundMaterialKind()
        {
            Vector3 origin = transform.position + Vector3.up * 0.45f;
            int hitCount = Physics.RaycastNonAlloc(origin, Vector3.down, s_SurfaceHits, 1.45f, ~0, QueryTriggerInteraction.Ignore);
            float nearestDist = float.MaxValue;
            Collider hitCol = null;

            for (int i = 0; i < hitCount; i++)
            {
                var col = s_SurfaceHits[i].collider;
                if (col == null || col.transform.IsChildOf(transform)) continue;
                if (s_SurfaceHits[i].distance < nearestDist)
                {
                    nearestDist = s_SurfaceHits[i].distance;
                    hitCol = col;
                }
            }

            if (hitCol == null || hitCol is TerrainCollider)
            {
                return SurfaceMaterialKind.Ground;
            }

            string physMat = hitCol.sharedMaterial != null ? hitCol.sharedMaterial.name : string.Empty;
            string objName = hitCol.gameObject.name;
            string matName = string.Empty;
            var rend = hitCol.GetComponent<Renderer>();
            if (rend == null) rend = hitCol.GetComponentInParent<Renderer>();
            if (rend != null && rend.sharedMaterial != null) matName = rend.sharedMaterial.name;

            if (ContainsAnyKeyword(physMat, objName, matName,
                "metal", "steel", "iron", "beam", "girder", "catwalk", "stair", "grate", "ladder",
                "pipe", "corrugated", "container", "hangar", "sheet", "drum", "tank", "beacon", "scaffold", "duct"))
            {
                return SurfaceMaterialKind.Metal;
            }

            if (ContainsAnyKeyword(physMat, objName, matName,
                "concrete", "stone", "brick", "asphalt", "pavement", "runway", "tarmac", "road",
                "stopway", "threshold", "aimpoint", "floor", "slab", "sidewalk", "plaster",
                "factory", "foundation", "ramp", "block", "terrazzo", "tile", "mezzanine", "curb", "pillar"))
            {
                return SurfaceMaterialKind.Concrete;
            }

            return SurfaceMaterialKind.Ground;
        }

        private static bool ContainsAnyKeyword(string a, string b, string c, params string[] keywords)
        {
            for (int i = 0; i < keywords.Length; i++)
            {
                string k = keywords[i];
                if (!string.IsNullOrEmpty(a) && a.IndexOf(k, System.StringComparison.OrdinalIgnoreCase) >= 0) return true;
                if (!string.IsNullOrEmpty(b) && b.IndexOf(k, System.StringComparison.OrdinalIgnoreCase) >= 0) return true;
                if (!string.IsNullOrEmpty(c) && c.IndexOf(k, System.StringComparison.OrdinalIgnoreCase) >= 0) return true;
            }
            return false;
        }

        private static float ComputeFootstepPitch(FootstepSurface surface, float submergeDepth)
        {
            if (surface == FootstepSurface.FloodSubmergedWade)
            {
                // Scale slightly downward as floodwater rises from ankle (0.08m) to waist (~0.90m).
                float t = Mathf.Clamp01((submergeDepth - 0.08f) / 0.82f);
                return Mathf.Lerp(0.96f, 0.88f, t) + Random.Range(-0.02f, 0.02f);
            }

            return Random.Range(0.95f, 1.05f);
        }

        private void PlayFootstepAudio(bool isLocalOwner, FootstepSurface surface, bool isCrouching, bool isSprinting, float pitch)
        {
            // Never play crouch movement for remote listeners (stealth bypass)
            if (isCrouching && !isLocalOwner) return;
            if (_footstepAndCombat3DSource == null) EnsureAudioSources();
            if (_footstepAndCombat3DSource == null) return;

            var mgr = ScorchedAudioManager.Instance;
            AudioClip clip;
            float volume;
            float maxDist = DefaultMax3DDistance;

            if (isCrouching)
            {
                maxDist = CrouchStealthMaxDistance;
                volume = surface == FootstepSurface.FloodSubmergedWade ? 0.52f : 0.46f;
                clip = surface switch
                {
                    FootstepSurface.FloodSubmergedWade => PickRandomClip(_floodSloshCrouchSteps, mgr?.FloodSloshCrouchSteps, "sfx_crouch_flood_slosh"),
                    FootstepSurface.MonsoonWetMud => PickRandomClip(_monsoonMudCrouchRunSteps, mgr?.MonsoonMudCrouchRunSteps, "sfx_crouch_run_monsoon_mud"),
                    FootstepSurface.MonsoonWetConcrete => PickRandomClip(_monsoonConcreteCrouchRunSteps, mgr?.MonsoonConcreteCrouchRunSteps, "sfx_crouch_run_monsoon_concrete"),
                    FootstepSurface.MonsoonWetMetal => PickRandomClip(_monsoonMetalCrouchRunSteps, mgr?.MonsoonMetalCrouchRunSteps, "sfx_crouch_run_monsoon_metal"),
                    FootstepSurface.DroughtDryConcrete => PickRandomClip(_droughtConcreteCrouchRunSteps, mgr?.DroughtConcreteCrouchRunSteps, "sfx_crouch_run_drought_concrete"),
                    FootstepSurface.DroughtDryMetal => PickRandomClip(_droughtMetalCrouchRunSteps, mgr?.DroughtMetalCrouchRunSteps, "sfx_crouch_run_drought_metal"),
                    _ => PickRandomClip(_droughtCrouchRunSteps, mgr?.DroughtCrouchRunSteps, "sfx_crouch_run_drought_dry")
                };
            }
            else if (!isLocalOwner)
            {
                maxDist = DefaultMax3DDistance;
                volume = isSprinting ? 1.0f : 0.90f;
                clip = surface switch
                {
                    FootstepSurface.FloodSubmergedWade => PickRandomClip(_floodSplashEnemySteps, mgr?.FloodSplashEnemySteps, "sfx_enemy_step_flood_splash"),
                    FootstepSurface.MonsoonWetMud => PickRandomClip(_monsoonMudEnemySteps, mgr?.MonsoonMudEnemySteps, "sfx_enemy_step_monsoon_mud"),
                    FootstepSurface.MonsoonWetConcrete => PickRandomClip(isSprinting ? _monsoonConcreteRunSteps : _monsoonConcreteWalkSteps, isSprinting ? mgr?.MonsoonConcreteRunSteps : mgr?.MonsoonConcreteWalkSteps, isSprinting ? "sfx_run_monsoon_concrete" : "sfx_walk_monsoon_concrete"),
                    FootstepSurface.MonsoonWetMetal => PickRandomClip(isSprinting ? _monsoonMetalRunSteps : _monsoonMetalWalkSteps, isSprinting ? mgr?.MonsoonMetalRunSteps : mgr?.MonsoonMetalWalkSteps, isSprinting ? "sfx_run_monsoon_metal" : "sfx_walk_monsoon_metal"),
                    FootstepSurface.DroughtDryConcrete => PickRandomClip(isSprinting ? _droughtConcreteRunSteps : _droughtConcreteWalkSteps, isSprinting ? mgr?.DroughtConcreteRunSteps : mgr?.DroughtConcreteWalkSteps, isSprinting ? "sfx_run_drought_concrete" : "sfx_walk_drought_concrete"),
                    FootstepSurface.DroughtDryMetal => PickRandomClip(isSprinting ? _droughtMetalRunSteps : _droughtMetalWalkSteps, isSprinting ? mgr?.DroughtMetalRunSteps : mgr?.DroughtMetalWalkSteps, isSprinting ? "sfx_run_drought_metal" : "sfx_walk_drought_metal"),
                    _ => PickRandomClip(_droughtEnemySteps, mgr?.DroughtEnemySteps, "sfx_enemy_step_drought_dry")
                };
            }
            else if (isSprinting)
            {
                volume = 0.86f;
                clip = surface switch
                {
                    FootstepSurface.FloodSubmergedWade => PickRandomClip(_floodChurnRunSteps, mgr?.FloodChurnRunSteps, "sfx_run_flood_churn"),
                    FootstepSurface.MonsoonWetMud => PickRandomClip(_monsoonMudRunSteps, mgr?.MonsoonMudRunSteps, "sfx_run_monsoon_mud"),
                    FootstepSurface.MonsoonWetConcrete => PickRandomClip(_monsoonConcreteRunSteps, mgr?.MonsoonConcreteRunSteps, "sfx_run_monsoon_concrete"),
                    FootstepSurface.MonsoonWetMetal => PickRandomClip(_monsoonMetalRunSteps, mgr?.MonsoonMetalRunSteps, "sfx_run_monsoon_metal"),
                    FootstepSurface.DroughtDryConcrete => PickRandomClip(_droughtConcreteRunSteps, mgr?.DroughtConcreteRunSteps, "sfx_run_drought_concrete"),
                    FootstepSurface.DroughtDryMetal => PickRandomClip(_droughtMetalRunSteps, mgr?.DroughtMetalRunSteps, "sfx_run_drought_metal"),
                    _ => PickRandomClip(_droughtRunSteps, mgr?.DroughtRunSteps, "sfx_run_drought_dry")
                };
            }
            else
            {
                volume = 0.74f;
                clip = surface switch
                {
                    FootstepSurface.FloodSubmergedWade => PickRandomClip(_floodWadeWalkSteps, mgr?.FloodWadeWalkSteps, "sfx_walk_flood_wade"),
                    FootstepSurface.MonsoonWetMud => PickRandomClip(_monsoonMudWalkSteps, mgr?.MonsoonMudWalkSteps, "sfx_walk_monsoon_mud"),
                    FootstepSurface.MonsoonWetConcrete => PickRandomClip(_monsoonConcreteWalkSteps, mgr?.MonsoonConcreteWalkSteps, "sfx_walk_monsoon_concrete"),
                    FootstepSurface.MonsoonWetMetal => PickRandomClip(_monsoonMetalWalkSteps, mgr?.MonsoonMetalWalkSteps, "sfx_walk_monsoon_metal"),
                    FootstepSurface.DroughtDryConcrete => PickRandomClip(_droughtConcreteWalkSteps, mgr?.DroughtConcreteWalkSteps, "sfx_walk_drought_concrete"),
                    FootstepSurface.DroughtDryMetal => PickRandomClip(_droughtMetalWalkSteps, mgr?.DroughtMetalWalkSteps, "sfx_walk_drought_metal"),
                    _ => PickRandomClip(_droughtWalkSteps, mgr?.DroughtWalkSteps, "sfx_walk_drought_dry")
                };
            }

            if (clip == null) return;

            _footstepAndCombat3DSource.maxDistance = maxDist;
            _footstepAndCombat3DSource.pitch = Mathf.Clamp(pitch, 0.75f, 1.25f);
            _footstepAndCombat3DSource.PlayOneShot(clip, volume);
        }

        private void UpdateBreathingAudio(float dt, bool isLocalOwner, bool isGrounded, bool isSprinting, float horizSpeed)
        {
            if (!isLocalOwner || UnityEngine.SceneManagement.SceneManager.GetActiveScene().name == "MainMenu")
            {
                StopBreathingLoops();
                return;
            }

            if (_breathIdleSource == null || _breathRunSource == null) EnsureAudioSources();
            var mgr = ScorchedAudioManager.Instance;
            if (_breathIdleSource != null && _breathIdleSource.clip == null)
            {
                _breathIdleSource.clip = ResolveSingleClip(_breathIdleLoop, mgr?.BreathIdleLoopClip, "sfx_breath_idle_loop");
            }
            if (_breathRunSource != null && _breathRunSource.clip == null)
            {
                _breathRunSource.clip = ResolveSingleClip(_breathRunLoop, mgr?.BreathRunLoopClip, "sfx_breath_run_loop");
            }

            bool isActivelyRunning = isSprinting && isGrounded && horizSpeed > 1.8f;
            if (isActivelyRunning)
            {
                _sprintRecoveryTimer = 2.4f;
            }
            else if (_sprintRecoveryTimer > 0f)
            {
                _sprintRecoveryTimer = Mathf.Max(0f, _sprintRecoveryTimer - dt);
            }

            float targetRunVol = 0f;
            float targetIdleVol = 0f;
            if (isActivelyRunning || _sprintRecoveryTimer > 0.25f)
            {
                targetRunVol = isActivelyRunning ? 0.44f : Mathf.Lerp(0.14f, 0.42f, _sprintRecoveryTimer / 2.4f);
            }
            else
            {
                targetIdleVol = horizSpeed < 0.35f ? 0.28f : 0.16f;
            }

            FadeLoopSource(_breathIdleSource, targetIdleVol, dt, 1.5f);
            FadeLoopSource(_breathRunSource, targetRunVol, dt, 1.8f);
        }

        private static void FadeLoopSource(AudioSource src, float targetVol, float dt, float rate)
        {
            if (src == null) return;
            targetVol *= GetEffectiveSfxVolumeScale();
            src.volume = Mathf.MoveTowards(src.volume, targetVol, dt * rate);
            if (targetVol > 0.005f && src.clip != null && !src.isPlaying)
            {
                src.Play();
            }
            else if (targetVol <= 0.005f && src.volume <= 0.005f && src.isPlaying)
            {
                src.Stop();
            }
        }

        private void StopBreathingLoops()
        {
            if (_breathIdleSource != null)
            {
                _breathIdleSource.volume = 0f;
                if (_breathIdleSource.isPlaying) _breathIdleSource.Stop();
            }
            if (_breathRunSource != null)
            {
                _breathRunSource.volume = 0f;
                if (_breathRunSource.isPlaying) _breathRunSource.Stop();
            }
        }

        private void PlayStanceCrouchLocal()
        {
            if (Time.unscaledTime - _lastCrouchSfxTime < 0.16f) return;
            _lastCrouchSfxTime = Time.unscaledTime;

            var clip = ResolveSingleClip(_stanceStandToCrouch, ScorchedAudioManager.Instance?.StanceStandToCrouchClip, "sfx_stance_stand_to_crouch");
            if (clip == null || _footstepAndCombat3DSource == null) return;

            _footstepAndCombat3DSource.maxDistance = 18.0f;
            _footstepAndCombat3DSource.pitch = Random.Range(0.96f, 1.04f);
            _footstepAndCombat3DSource.PlayOneShot(clip, 0.72f);
        }

        private void PlayJumpLaunchLocal()
        {
            var clip = ResolveSingleClip(_jumpLaunch, ScorchedAudioManager.Instance?.JumpLaunchClip, "sfx_jump_launch");
            if (clip == null || _footstepAndCombat3DSource == null) return;

            _footstepAndCombat3DSource.maxDistance = DefaultMax3DDistance;
            _footstepAndCombat3DSource.pitch = Random.Range(0.96f, 1.04f);
            _footstepAndCombat3DSource.PlayOneShot(clip, 0.82f);
        }

        private void PlayJumpLandLocal(FootstepSurface surface)
        {
            bool useWet = surface == FootstepSurface.MonsoonWetMud ||
                          surface == FootstepSurface.FloodSubmergedWade ||
                          surface == FootstepSurface.MonsoonWetConcrete ||
                          surface == FootstepSurface.MonsoonWetMetal;
            var clip = useWet
                ? ResolveSingleClip(_jumpLandWetSplash, ScorchedAudioManager.Instance?.JumpLandWetSplashClip, "sfx_jump_land_wet_splash")
                : ResolveSingleClip(_jumpLandDry, ScorchedAudioManager.Instance?.JumpLandDryClip, "sfx_jump_land_dry");
            if (clip == null || _footstepAndCombat3DSource == null) return;

            _footstepAndCombat3DSource.maxDistance = DefaultMax3DDistance;
            _footstepAndCombat3DSource.pitch = Random.Range(0.95f, 1.05f);
            _footstepAndCombat3DSource.PlayOneShot(clip, 0.90f);
        }

        [Rpc(SendTo.Server, Delivery = RpcDelivery.Unreliable)]
        private void BroadcastFootstepServerRpc(byte surfaceByte, bool isCrouching, bool isSprinting, float pitch)
        {
            if (!isCrouching)
            {
                Scorched.AI.PveZombieNoiseBus.EmitNoise(transform.position, isSprinting ? 26.0f : 14.0f);
            }
            PlayRemoteFootstepClientRpc(surfaceByte, isCrouching, isSprinting, pitch);
        }

        [Rpc(SendTo.NotOwner, Delivery = RpcDelivery.Unreliable)]
        private void PlayRemoteFootstepClientRpc(byte surfaceByte, bool isCrouching, bool isSprinting, float pitch)
        {
            if (isCrouching) return;
            _lastRemoteRpcStepTime = Time.unscaledTime;
            PlayFootstepAudio(false, (FootstepSurface)surfaceByte, false, isSprinting, pitch);
        }

        [Rpc(SendTo.Server, Delivery = RpcDelivery.Unreliable)]
        private void BroadcastStanceCrouchServerRpc() => PlayStanceCrouchClientRpc();

        [Rpc(SendTo.NotOwner, Delivery = RpcDelivery.Unreliable)]
        private void PlayStanceCrouchClientRpc() => PlayStanceCrouchLocal();

        [Rpc(SendTo.Server, Delivery = RpcDelivery.Unreliable)]
        private void BroadcastJumpLaunchServerRpc() => PlayJumpLaunchClientRpc();

        [Rpc(SendTo.NotOwner, Delivery = RpcDelivery.Unreliable)]
        private void PlayJumpLaunchClientRpc() => PlayJumpLaunchLocal();

        [Rpc(SendTo.Server, Delivery = RpcDelivery.Unreliable)]
        private void BroadcastJumpLandServerRpc(byte surfaceByte) => PlayJumpLandClientRpc(surfaceByte);

        [Rpc(SendTo.NotOwner, Delivery = RpcDelivery.Unreliable)]
        private void PlayJumpLandClientRpc(byte surfaceByte) => PlayJumpLandLocal((FootstepSurface)surfaceByte);
        #endregion

        #region Hotbar & Weapon Switch Tracking
        private void RefreshInitialEquipCategory()
        {
            _lastEquippedAudioCategory = EvaluateCurrentEquipCategory();
            _equipStateInitialized = true;
        }

        public void HandleEquipmentStatePotentiallyChanged()
        {
            UpdateEquipmentSwitchTracking();
        }

        private void UpdateEquipmentSwitchTracking()
        {
            if (IsSpawned && !IsOwner) return;
            if (_healthController != null && !_healthController.IsAlive) return;

            ScorchedAudioItemCategory current = EvaluateCurrentEquipCategory();
            if (!_equipStateInitialized)
            {
                _lastEquippedAudioCategory = current;
                _equipStateInitialized = true;
                return;
            }

            if (current != _lastEquippedAudioCategory)
            {
                _lastEquippedAudioCategory = current;
                ScorchedAudioManager.Instance?.PlayItemSwitchSFX(current);
            }
        }

        private ScorchedAudioItemCategory EvaluateCurrentEquipCategory()
        {
            if (_hotbar != null)
            {
                switch (_hotbar.ActiveSlot)
                {
                    case HotbarSlotType.Water: return ScorchedAudioItemCategory.Water;
                    case HotbarSlotType.Food: return ScorchedAudioItemCategory.Food;
                    case HotbarSlotType.Bandage: return ScorchedAudioItemCategory.Bandage;
                }
            }

            bool gunDrawn = _weaponController != null && _weaponController.IsWeaponDrawn;
            return gunDrawn ? ScorchedAudioItemCategory.Gun : ScorchedAudioItemCategory.Knife;
        }
        #endregion

        #region Combat, Reloading, Damage, DBNO & Death Hooks
        public void BroadcastReloadAudio()
        {
            PlayReloadLocal();
            if (IsSpawned)
            {
                if (IsServer)
                {
                    PlayReloadClientRpc();
                }
                else
                {
                    RequestReloadAudioServerRpc();
                }
            }
        }

        private void PlayReloadLocal()
        {
            var clip = ResolveSingleClip(_ak47Reload, ScorchedAudioManager.Instance?.Ak47ReloadClip, "sfx_ak47_reload");
            if (clip == null || _footstepAndCombat3DSource == null) return;

            _footstepAndCombat3DSource.maxDistance = DefaultMax3DDistance;
            _footstepAndCombat3DSource.pitch = 1.0f;
            _footstepAndCombat3DSource.PlayOneShot(clip, 0.88f);
        }

        [Rpc(SendTo.Server)]
        private void RequestReloadAudioServerRpc()
        {
            PlayReloadClientRpc();
        }

        [Rpc(SendTo.Everyone)]
        private void PlayReloadClientRpc()
        {
            if (IsOwner) return; // Owner already played instantaneously
            PlayReloadLocal();
        }

        public void NotifyBulletHitAuthoritative(ulong attackerClientId, Vector3 hitPoint)
        {
            if (IsSpawned)
            {
                PlayBulletHitClientRpc(attackerClientId, hitPoint);
            }
            else
            {
                ApplyBulletHitAudioLocal(attackerClientId, hitPoint);
            }
        }

        [Rpc(SendTo.Everyone)]
        private void PlayBulletHitClientRpc(ulong attackerClientId, Vector3 hitPoint)
        {
            ApplyBulletHitAudioLocal(attackerClientId, hitPoint);
        }

        private void ApplyBulletHitAudioLocal(ulong attackerClientId, Vector3 hitPoint)
        {
            var mgr = ScorchedAudioManager.Instance;
            bool isLocalVictim = !IsSpawned || IsOwner;

            if (isLocalVictim)
            {
                var selfClip = ResolveSingleClip(_bulletHitSelf, mgr?.BulletHitSelfClip, "sfx_bullet_hit_self");
                if (selfClip != null && _footstepAndCombat3DSource != null)
                {
                    float prevBlend = _footstepAndCombat3DSource.spatialBlend;
                    _footstepAndCombat3DSource.spatialBlend = 0.0f;
                    _footstepAndCombat3DSource.pitch = Random.Range(0.96f, 1.04f);
                    _footstepAndCombat3DSource.PlayOneShot(selfClip, 0.95f);
                    _footstepAndCombat3DSource.spatialBlend = prevBlend;
                }
            }
            else
            {
                var enemyClip = ResolveSingleClip(_bulletHitEnemy, mgr?.BulletHitEnemyClip, "sfx_bullet_hit_enemy");
                if (enemyClip != null)
                {
                    if (mgr != null)
                    {
                        mgr.PlayClipAtPoint3D(enemyClip, hitPoint, 0.92f, 2.5f, DefaultMax3DDistance, Random.Range(0.95f, 1.05f));
                        if (NetworkManager.Singleton != null && NetworkManager.Singleton.LocalClientId == attackerClientId)
                        {
                            mgr.PlayBulletHitConfirmLocal();
                        }
                    }
                    else if (_footstepAndCombat3DSource != null)
                    {
                        _footstepAndCombat3DSource.pitch = Random.Range(0.95f, 1.05f);
                        _footstepAndCombat3DSource.PlayOneShot(enemyClip, 0.92f);
                    }
                }
            }
        }

        public void NotifyStabHitAuthoritative(ulong attackerClientId, Vector3 hitPoint)
        {
            if (IsSpawned)
            {
                PlayStabHitClientRpc(attackerClientId, hitPoint);
            }
            else
            {
                ApplyStabHitAudioLocal(hitPoint);
            }
        }

        [Rpc(SendTo.Everyone)]
        private void PlayStabHitClientRpc(ulong attackerClientId, Vector3 hitPoint)
        {
            ApplyStabHitAudioLocal(hitPoint);
        }

        private void ApplyStabHitAudioLocal(Vector3 hitPoint)
        {
            var mgr = ScorchedAudioManager.Instance;
            var clip = ResolveSingleClip(_beingStabbed, mgr?.BeingStabbedClip, "sfx_being_stabbed");
            if (clip == null) return;

            bool isLocalVictim = !IsSpawned || IsOwner;
            if (isLocalVictim && _footstepAndCombat3DSource != null)
            {
                _footstepAndCombat3DSource.pitch = Random.Range(0.95f, 1.05f);
                _footstepAndCombat3DSource.PlayOneShot(clip, 0.95f);
            }
            else if (mgr != null)
            {
                mgr.PlayClipAtPoint3D(clip, hitPoint, 0.95f, 2.5f, 26f, Random.Range(0.95f, 1.05f));
            }
            else if (_footstepAndCombat3DSource != null)
            {
                _footstepAndCombat3DSource.PlayOneShot(clip, 0.95f);
            }
        }

        public void PlayWeaponFireAudio(Vector3 muzzlePos, bool isLocalShooter)
        {
            if (_weaponFire3DSource == null) EnsureAudioSources();
            if (_weaponFire3DSource == null) return;

            var clip = PickRandomClip(_ak47FireShots, ScorchedAudioManager.Instance?.Ak47FireShots, "sfx_ak47_fire");
            if (clip == null) return;

            _weaponFire3DSource.spatialBlend = isLocalShooter ? 0.18f : 1.0f;
            _weaponFire3DSource.maxDistance = WeaponFireMax3DDistance;
            _weaponFire3DSource.pitch = Random.Range(0.97f, 1.03f);
            _weaponFire3DSource.PlayOneShot(clip, isLocalShooter ? 0.85f : 0.95f);
        }

        private void HandleLifeStateChanged(PlayerLifeState previous, PlayerLifeState current)
        {
            if (previous == current && current == _lastObservedLifeState) return;
            _lastObservedLifeState = current;

            if (IsGameplayAudioSuppressed())
            {
                StopBreathingLoops();
                StopHeartbeatLoop();
                return;
            }

            bool isLocalOwner = !IsSpawned || IsOwner;
            var mgr = ScorchedAudioManager.Instance;

            if (current == PlayerLifeState.Downed)
            {
                StopBreathingLoops();
                var downClip = ResolveSingleClip(_criticalDownEnter, mgr?.CriticalDownEnterClip, "sfx_critical_down_enter");
                if (downClip != null && _footstepAndCombat3DSource != null)
                {
                    _footstepAndCombat3DSource.maxDistance = DefaultMax3DDistance;
                    _footstepAndCombat3DSource.pitch = 1.0f;
                    _footstepAndCombat3DSource.PlayOneShot(downClip, 0.95f);
                }

                if (isLocalOwner)
                {
                    StartHeartbeatLoop();
                }
            }
            else
            {
                StopHeartbeatLoop();

                if (previous == PlayerLifeState.Downed && current == PlayerLifeState.Alive)
                {
                    if (isLocalOwner)
                    {
                        mgr?.PlaySelfReviveCompleteSFX();
                    }
                    else
                    {
                        var revClip = mgr?.GetClip("sfx_self_revive_complete");
                        if (revClip != null && _footstepAndCombat3DSource != null)
                        {
                            _footstepAndCombat3DSource.maxDistance = DefaultMax3DDistance;
                            _footstepAndCombat3DSource.pitch = 1.0f;
                            _footstepAndCombat3DSource.PlayOneShot(revClip, 0.80f);
                        }
                    }
                }
                else if (current == PlayerLifeState.Dead && previous != PlayerLifeState.Dead)
                {
                    StopBreathingLoops();
                    var deathClip = PickRandomClip(_playerDeaths, mgr?.PlayerDeaths, "sfx_player_death")
                        ?? ResolveSingleClip(_playerDeath, mgr?.PlayerDeathClip, "sfx_player_death");
                    if (deathClip != null && _footstepAndCombat3DSource != null)
                    {
                        _footstepAndCombat3DSource.maxDistance = DefaultMax3DDistance;
                        _footstepAndCombat3DSource.pitch = Random.Range(0.96f, 1.04f);
                        _footstepAndCombat3DSource.PlayOneShot(deathClip, 0.95f);
                    }
                }
            }
        }

        private void StartHeartbeatLoop()
        {
            EnsureAudioSources();
            if (_criticalHeartbeatSource == null) return;
            if (_criticalHeartbeatSource.clip == null)
            {
                _criticalHeartbeatSource.clip = ResolveSingleClip(
                    _criticalDownHeartbeatLoop,
                    ScorchedAudioManager.Instance?.CriticalDownHeartbeatLoopClip,
                    "sfx_critical_down_heartbeat_loop");
            }
            if (_criticalHeartbeatSource.clip != null && !_criticalHeartbeatSource.isPlaying)
            {
                _criticalHeartbeatSource.Play();
            }
        }

        private void StopHeartbeatLoop()
        {
            if (_criticalHeartbeatSource != null && _criticalHeartbeatSource.isPlaying)
            {
                _criticalHeartbeatSource.Stop();
            }
        }
        #endregion

        #region Clip Resolution Helpers
        private AudioClip PickRandomClip(AudioClip[] localArr, AudioClip[] mgrArr, string keyPrefix)
        {
            int idx = Random.Range(0, 4);
            if (idx == _lastClipIndex) idx = (idx + Random.Range(1, 4)) % 4;
            _lastClipIndex = idx;

            AudioClip c = GetFromArray(localArr, idx) ?? GetFromArray(mgrArr, idx);
            if (c != null) return c;

            for (int i = 0; i < 4; i++)
            {
                c = GetFromArray(localArr, i) ?? GetFromArray(mgrArr, i);
                if (c != null) return c;
            }

            return ScorchedAudioManager.Instance?.GetClip($"{keyPrefix}_0{idx + 1}");
        }

        private static AudioClip GetFromArray(AudioClip[] arr, int idx)
        {
            if (arr == null || idx < 0 || idx >= arr.Length) return null;
            return arr[idx];
        }

        private static AudioClip ResolveSingleClip(AudioClip local, AudioClip mgrClip, string key)
        {
            if (local != null) return local;
            if (mgrClip != null) return mgrClip;
            return ScorchedAudioManager.Instance?.GetClip(key);
        }
        #endregion
    }
}
