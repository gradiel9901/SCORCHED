using System;
using System.Collections;
using System.Collections.Generic;
using Unity.Netcode;
using Unity.Netcode.Components;
using UnityEngine;
using UnityEngine.InputSystem;
using Scorched.Combat;
using Scorched.Inventory;
using Scorched.Weapons;

namespace Scorched.Player
{
    /// <summary>
    /// Three-stage Battle Royale player lifecycle state.
    /// </summary>
    public enum PlayerLifeState : byte
    {
        Alive = 0,
        Downed = 1,
        Dead = 2
    }

    /// <summary>
    /// Server-authoritative player health, DBNO (Down But Not Out), Self/Teammate Revive,
    /// Dead-state lock, and delayed in-place Respawn controller.
    /// </summary>
    [DisallowMultipleComponent]
    public class PlayerHealthController : NetworkBehaviour, IDamageable
    {
        private static readonly List<PlayerHealthController> s_activeInstances = new List<PlayerHealthController>();

        [Header("Alive & Downed Vitals")]
        [SerializeField] private float _maxHealth = 100f;
        [SerializeField] private float _maxDownedHealth = 100f;
        [SerializeField] private float _downedBleedRate = 3.5f;
        [SerializeField] private float _downedGraceDuration = 1.25f;
        [Range(0.1f, 1.0f)]
        [SerializeField] private float _downedDamageMultiplier = 0.55f;
        [SerializeField] private float _downedSpeedMultiplier = 0.25f;

        [Header("Revive & Respawn Timing")]
        [SerializeField] private float _reviveDuration = 5.0f;
        [SerializeField] private float _reviveHealth = 50.0f;
        [SerializeField] private float _reviveRange = 2.5f;
        [SerializeField] private float _respawnDelay = 10.0f;
        [SerializeField] private float _respawnDelayIncrement = 10.0f;
        [SerializeField] private GameObject _deathBagPrefab;

        #region Network State
        public readonly NetworkVariable<PlayerLifeState> CurrentState = new NetworkVariable<PlayerLifeState>(
            PlayerLifeState.Alive,
            NetworkVariableReadPermission.Everyone,
            NetworkVariableWritePermission.Server);

        public readonly NetworkVariable<float> Health = new NetworkVariable<float>(
            100f,
            NetworkVariableReadPermission.Everyone,
            NetworkVariableWritePermission.Server);

        public readonly NetworkVariable<float> DownedHealth = new NetworkVariable<float>(
            100f,
            NetworkVariableReadPermission.Everyone,
            NetworkVariableWritePermission.Server);

        public readonly NetworkVariable<float> ReviveProgress = new NetworkVariable<float>(
            0f,
            NetworkVariableReadPermission.Everyone,
            NetworkVariableWritePermission.Server);

        public readonly NetworkVariable<bool> IsDownedMoving = new NetworkVariable<bool>(
            false,
            NetworkVariableReadPermission.Everyone,
            NetworkVariableWritePermission.Owner);

        public readonly NetworkVariable<int> DeathCount = new NetworkVariable<int>(
            0,
            NetworkVariableReadPermission.Everyone,
            NetworkVariableWritePermission.Server);

        public readonly NetworkVariable<float> RespawnTimeRemaining = new NetworkVariable<float>(
            0f,
            NetworkVariableReadPermission.Everyone,
            NetworkVariableWritePermission.Server);

        public readonly NetworkVariable<bool> NetworkIsGrabbedByZombie = new NetworkVariable<bool>(
            false,
            NetworkVariableReadPermission.Everyone,
            NetworkVariableWritePermission.Server);

        public readonly NetworkVariable<float> NetworkGrabBreakProgress = new NetworkVariable<float>(
            0f,
            NetworkVariableReadPermission.Everyone,
            NetworkVariableWritePermission.Server);

        public readonly NetworkVariable<ulong> NetworkGrabbingZombieNetId = new NetworkVariable<ulong>(
            ulong.MaxValue,
            NetworkVariableReadPermission.Everyone,
            NetworkVariableWritePermission.Server);
        #endregion

        #region Standalone / Offline Fallback & Server Runtime State
        private bool _localIsGrabbedByZombie = false;
        private float _localGrabBreakProgress = 0f;
        private float _grabImmunityUntil = -10f;
        private ulong _grabbingZombieNetworkId = ulong.MaxValue;
        private int _localGrabbingInstanceId = 0;
        private PlayerLifeState _localState = PlayerLifeState.Alive;
        private float _localHealth = 100f;
        private float _localDownedHealth = 100f;
        private float _localReviveProgress = 0f;
        private bool _localIsDownedMoving = false;
        private int _localDeathCount = 0;
        private float _localRespawnTimeRemaining = 0f;

        private float _downedGraceTimer = 0f;
        private float _reviveTimer = 0f;
        private bool _isRespawning = false;
        private Coroutine _respawnCoroutine;

        // Per-shot / per-frame duplicate hit protection
        private int _lastProcessedShotId = int.MinValue;
        private ulong _lastProcessedShotAttacker = ulong.MaxValue;
        private int _lastProcessedFrame = -1;
        private ulong _lastProcessedFrameAttacker = ulong.MaxValue;

        // Input tracking (Owner -> Server)
        private bool _clientHoldingSelfRevive = false;
        private bool _serverHoldingSelfRevive = false;
        private ulong _clientTeammateReviveTargetId = ulong.MaxValue;
        private ulong _serverTeammateReviveTargetId = ulong.MaxValue;
        #endregion

        private BodyPartHitbox[] _hitboxes;
        private PlayerMovement _playerMovement;
        private FPSPerspectiveController _perspectiveController;
        private NetworkWeaponController _weaponController;
        private PlayerFlashlightController _flashlightController;
        private CharacterController _characterController;
        private NetworkTransform _networkTransform;
        private Scorched.Audio.PlayerAudioController _audioController;
        private bool _hudSubscribed = false;

        public event Action<PlayerLifeState, PlayerLifeState> OnLifeStateChanged;

        #region Public Properties
        public PlayerLifeState LifeState => IsSpawned ? CurrentState.Value : _localState;
        public float CurrentHealthValue => IsSpawned ? Health.Value : _localHealth;
        public float CurrentDownedHealthValue => IsSpawned ? DownedHealth.Value : _localDownedHealth;
        public float CurrentReviveProgress => IsSpawned ? ReviveProgress.Value : _localReviveProgress;
        public bool DownedMoving => IsSpawned ? IsDownedMoving.Value : _localIsDownedMoving;
        public int CurrentDeathCount => IsSpawned ? DeathCount.Value : _localDeathCount;
        public float CurrentRespawnTimeRemaining => IsSpawned ? RespawnTimeRemaining.Value : _localRespawnTimeRemaining;
        public float BaseRespawnDelay => _respawnDelay;
        public float RespawnDelayIncrement => _respawnDelayIncrement;
        public float MaxHealth => _maxHealth;
        public float MaxDownedHealth => _maxDownedHealth;
        public float DownedSpeedMultiplier => _downedSpeedMultiplier;
        public float DownedGraceRemaining => _downedGraceTimer;
        public bool IsAlive => LifeState == PlayerLifeState.Alive;
        public bool IsDowned => LifeState == PlayerLifeState.Downed;
        public bool IsDead => LifeState == PlayerLifeState.Dead;
        public bool CanMove => LifeState != PlayerLifeState.Dead && !IsGrabbedByZombie;
        public bool CanPerformCombatActions => LifeState == PlayerLifeState.Alive && !IsGrabbedByZombie;
        public bool IsRespawning => _isRespawning;
        public bool IsGrabbedByZombie => IsSpawned ? NetworkIsGrabbedByZombie.Value : _localIsGrabbedByZombie;
        public float GrabBreakProgress01 => IsSpawned ? NetworkGrabBreakProgress.Value : _localGrabBreakProgress;
        public ulong ActiveGrabbingZombieNetId => IsSpawned ? NetworkGrabbingZombieNetId.Value : _grabbingZombieNetworkId;
        public float GrabImmunityRemaining => Mathf.Max(0f, _grabImmunityUntil - Time.time);
        public int ActiveGrabbingZombieInstanceId => _localGrabbingInstanceId;
        public static IReadOnlyList<PlayerHealthController> ActiveInstances => s_activeInstances;

        public event Action<ulong, int> OnZombieGrabBroken;
        #endregion

        private void Awake()
        {
            _localHealth = _maxHealth;
            _localDownedHealth = _maxDownedHealth;
            _localState = PlayerLifeState.Alive;

            _playerMovement = GetComponent<PlayerMovement>();
            _perspectiveController = GetComponent<FPSPerspectiveController>();
            _weaponController = GetComponent<NetworkWeaponController>();
            _flashlightController = GetComponent<PlayerFlashlightController>();
            _characterController = GetComponent<CharacterController>();
            _networkTransform = GetComponent<NetworkTransform>();
            _audioController = GetComponent<Scorched.Audio.PlayerAudioController>();

            RefreshHitboxes();
        }

        private void OnEnable()
        {
            if (!s_activeInstances.Contains(this))
            {
                s_activeInstances.Add(this);
            }
        }

        private void OnDisable()
        {
            s_activeInstances.Remove(this);
            if (_respawnCoroutine != null)
            {
                StopCoroutine(_respawnCoroutine);
                _respawnCoroutine = null;
                _isRespawning = false;
            }
        }

        public void RefreshHitboxes()
        {
            _hitboxes = GetComponentsInChildren<BodyPartHitbox>(true);
        }

        public override void OnNetworkSpawn()
        {
            base.OnNetworkSpawn();
            RefreshHitboxes();

            CurrentState.OnValueChanged += HandleStateChanged;
            Health.OnValueChanged += HandleHealthValueChanged;
            DownedHealth.OnValueChanged += HandleDownedHealthChanged;
            ReviveProgress.OnValueChanged += HandleReviveProgressChanged;
            DeathCount.OnValueChanged += HandleDeathCountChanged;
            RespawnTimeRemaining.OnValueChanged += HandleRespawnTimeChanged;

            if (IsServer)
            {
                _localHealth = _maxHealth;
                _localDownedHealth = _maxDownedHealth;
                _localReviveProgress = 0f;
                _localState = PlayerLifeState.Alive;
                _localDeathCount = 0;
                _localRespawnTimeRemaining = 0f;
                _downedGraceTimer = 0f;
                _reviveTimer = 0f;
                _isRespawning = false;
                _serverHoldingSelfRevive = false;
                _serverTeammateReviveTargetId = ulong.MaxValue;

                Health.Value = _maxHealth;
                DownedHealth.Value = _maxDownedHealth;
                ReviveProgress.Value = 0f;
                CurrentState.Value = PlayerLifeState.Alive;
                DeathCount.Value = 0;
                RespawnTimeRemaining.Value = 0f;
            }

            ApplyLifeStateEffects(LifeState);
            PushHudUpdate();
        }

        public override void OnNetworkDespawn()
        {
            CurrentState.OnValueChanged -= HandleStateChanged;
            Health.OnValueChanged -= HandleHealthValueChanged;
            DownedHealth.OnValueChanged -= HandleDownedHealthChanged;
            ReviveProgress.OnValueChanged -= HandleReviveProgressChanged;
            DeathCount.OnValueChanged -= HandleDeathCountChanged;
            RespawnTimeRemaining.OnValueChanged -= HandleRespawnTimeChanged;

            if (_respawnCoroutine != null)
            {
                StopCoroutine(_respawnCoroutine);
                _respawnCoroutine = null;
                _isRespawning = false;
            }

            base.OnNetworkDespawn();
        }

        private static bool IsPreMatchOrLobbyFrozen()
        {
            if (string.Equals(UnityEngine.SceneManagement.SceneManager.GetActiveScene().name, "MainMenu", StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }

            if (Scorched.UI.MainMenuUIManager.IsMainMenuOpen)
            {
                return true;
            }

            var matchMgr = NetworkMatchManager.Instance;
            if (matchMgr != null && matchMgr.IsPreMatchFrozen)
            {
                return true;
            }

            if (Scorched.Survival.ScorchedMatchModifierManager.IsRevealFreezeActive ||
                Scorched.Inventory.ScorchedInputGates.IsModifierRevealFrozen)
            {
                return true;
            }

            return false;
        }

        private void Update()
        {
            bool frozen = IsPreMatchOrLobbyFrozen();
            bool isLocalOwner = !IsSpawned || IsOwner;
            if (isLocalOwner)
            {
                if (!_hudSubscribed && (Scorched.UI.ScorchedHUDController.Instance != null || Scorched.UI.L4DHUDManager.Instance != null))
                {
                    _hudSubscribed = true;
                    PushHudUpdate();
                }

                if (!frozen)
                {
                    HandleLocalReviveInput();
                }
            }

            if ((IsServer || !IsSpawned) && !frozen)
            {
                UpdateServerLifecycle(Time.deltaTime);
            }
        }

        public void SetDownedMovingState(bool isMoving)
        {
            if (IsSpawned)
            {
                if (IsOwner && IsDownedMoving.Value != isMoving)
                {
                    IsDownedMoving.Value = isMoving;
                }
            }
            else
            {
                _localIsDownedMoving = isMoving;
            }
        }

        /// <summary>
        /// Allows Owner input or automated tests to drive Self-Revive cleanly.
        /// </summary>
        public void SetSelfReviveHeld(bool held)
        {
            bool startedOrContinuing = held && IsDowned;
            if (!IsSpawned)
            {
                _clientHoldingSelfRevive = held;
                _serverHoldingSelfRevive = held;
                if (startedOrContinuing)
                {
                    Scorched.Audio.ScorchedAudioManager.Instance?.PlaySelfReviveInjectSFX();
                }
                return;
            }

            if (!IsOwner)
            {
                return;
            }

            if (startedOrContinuing)
            {
                Scorched.Audio.ScorchedAudioManager.Instance?.PlaySelfReviveInjectSFX();
            }

            if (_clientHoldingSelfRevive != held)
            {
                _clientHoldingSelfRevive = held;
                SetSelfReviveHeldServerRpc(held);
            }
        }

        private void HandleLocalReviveInput()
        {
            if (Scorched.UI.MainMenuUIManager.IsMenuOpen)
            {
                SetSelfReviveHeld(false);
                UpdateTeammateReviveTarget(ulong.MaxValue);
                return;
            }

            Keyboard kb = Keyboard.current;
            if (IsGrabbedByZombie)
            {
                SetSelfReviveHeld(false);
                UpdateTeammateReviveTarget(ulong.MaxValue);
                if (kb != null && kb.fKey != null && kb.fKey.wasPressedThisFrame)
                {
                    if (IsSpawned) SubmitGrabBreakFreeTapServerRpc();
                    else ProcessGrabBreakFreeTapAuthoritative();
                }
                return;
            }

            bool fHeld = kb != null && kb.fKey != null && kb.fKey.isPressed;
            bool eHeld = kb != null && Scorched.Settings.ScorchedSettingsManager.IsActionPressed(kb, Scorched.Settings.ScorchedKeyAction.Interact);

            if (IsDowned)
            {
                SetSelfReviveHeld(fHeld || eHeld);
                UpdateTeammateReviveTarget(ulong.MaxValue);
            }
            else if (IsAlive && eHeld)
            {
                SetSelfReviveHeld(false);
                PlayerHealthController target = FindRevivableTeammateInRange();
                UpdateTeammateReviveTarget(target != null ? target.OwnerClientId : ulong.MaxValue);
            }
            else
            {
                SetSelfReviveHeld(false);
                UpdateTeammateReviveTarget(ulong.MaxValue);
            }
        }

        private void UpdateTeammateReviveTarget(ulong targetClientId)
        {
            if (_clientTeammateReviveTargetId == targetClientId)
            {
                return;
            }

            _clientTeammateReviveTargetId = targetClientId;
            if (IsSpawned)
            {
                SetTeammateReviveTargetServerRpc(targetClientId);
            }
            else
            {
                _serverTeammateReviveTargetId = targetClientId;
            }
        }

        private PlayerHealthController FindRevivableTeammateInRange()
        {
            PlayerHealthController best = null;
            float bestDistSqr = _reviveRange * _reviveRange;

            for (int i = 0; i < s_activeInstances.Count; i++)
            {
                PlayerHealthController candidate = s_activeInstances[i];
                if (candidate == null || candidate == this || !candidate.IsDowned)
                {
                    continue;
                }

                if (!CanReviveTarget(candidate))
                {
                    continue;
                }

                float d2 = (candidate.transform.position - transform.position).sqrMagnitude;
                if (d2 <= bestDistSqr)
                {
                    bestDistSqr = d2;
                    best = candidate;
                }
            }

            return best;
        }

        private bool CanReviveTarget(PlayerHealthController target)
        {
            if (target == null || target == this || !target.IsDowned)
            {
                return false;
            }

            if (NetworkMatchManager.Instance == null)
            {
                return false;
            }

            GameMode mode = NetworkMatchManager.Instance.CurrentGameMode;
            if (mode == GameMode.PvE)
            {
                return true;
            }

            return mode == GameMode.TeamMatch &&
                   NetworkMatchManager.Instance.GetPlayerTeam(OwnerClientId) == NetworkMatchManager.Instance.GetPlayerTeam(target.OwnerClientId);
        }

        [Rpc(SendTo.Server)]
        private void SetSelfReviveHeldServerRpc(bool held)
        {
            _serverHoldingSelfRevive = held;
        }

        [Rpc(SendTo.Server)]
        private void SetTeammateReviveTargetServerRpc(ulong targetClientId)
        {
            _serverTeammateReviveTargetId = targetClientId;
        }

        [Rpc(SendTo.Server)]
        private void SubmitGrabBreakFreeTapServerRpc()
        {
            ProcessGrabBreakFreeTapAuthoritative();
        }

        public bool TryBeginZombieGrabAuthoritative(ulong zombieNetId, int zombieInstanceId)
        {
            if (IsSpawned && !IsServer) return false;
            if (!IsAlive || IsGrabbedByZombie || GrabImmunityRemaining > 0f) return false;

            _grabbingZombieNetworkId = zombieNetId;
            _localGrabbingInstanceId = zombieInstanceId;
            SetGrabbedStateAuthoritative(true, 0f);
            return true;
        }

        public void EndZombieGrabAuthoritative(bool grantImmunity)
        {
            if (IsSpawned && !IsServer) return;
            bool wasGrabbed = IsGrabbedByZombie;
            ulong prevNetId = _grabbingZombieNetworkId;
            int prevInstId = _localGrabbingInstanceId;
            _grabbingZombieNetworkId = ulong.MaxValue;
            _localGrabbingInstanceId = 0;

            SetGrabbedStateAuthoritative(false, 0f);
            if (grantImmunity)
            {
                _grabImmunityUntil = Time.time + 5.0f;
            }
            if (wasGrabbed)
            {
                OnZombieGrabBroken?.Invoke(prevNetId, prevInstId);
            }
        }

        public void ProcessGrabBreakFreeTapAuthoritative()
        {
            if (IsSpawned && !IsServer) return;
            if (!IsGrabbedByZombie) return;

            float next = Mathf.Clamp01(GrabBreakProgress01 + 0.22f);
            SetGrabbedStateAuthoritative(true, next);
            if (next >= 1.0f)
            {
                EndZombieGrabAuthoritative(grantImmunity: true);
            }
        }

        public void ApplyZombieDamageServer(float damage, ulong attackerZombieNetId = 0UL, int attackerZombieInstanceId = -1)
        {
            if (IsSpawned && !IsServer) return;
            if (IsPreMatchOrLobbyFrozen()) return;
            if (damage <= 0f || LifeState == PlayerLifeState.Dead) return;
            if (LifeState == PlayerLifeState.Downed && _downedGraceTimer > 0f) return;

            if (IsGrabbedByZombie)
            {
                bool matchesNetId = _grabbingZombieNetworkId != ulong.MaxValue
                    && attackerZombieNetId != 0UL
                    && attackerZombieNetId == _grabbingZombieNetworkId;
                bool matchesInstId = _localGrabbingInstanceId > 0
                    && attackerZombieInstanceId == _localGrabbingInstanceId;
                if (!matchesNetId && !matchesInstId)
                {
                    return;
                }
            }

            ApplyValidatedDamageInternal(damage);
        }

        private void SetGrabbedStateAuthoritative(bool grabbed, float progress)
        {
            _localIsGrabbedByZombie = grabbed;
            _localGrabBreakProgress = progress;
            if (IsSpawned && IsServer)
            {
                NetworkIsGrabbedByZombie.Value = grabbed;
                NetworkGrabBreakProgress.Value = progress;
                NetworkGrabbingZombieNetId.Value = grabbed ? _grabbingZombieNetworkId : ulong.MaxValue;
            }
        }

        /// <summary>
        /// Resolves the Transform of the exact zombie currently grabbing this player (works on Host, Client, and Offline).
        /// </summary>
        public Transform FindActiveGrabbingZombieTransform()
        {
            if (!IsGrabbedByZombie) return null;

            ulong targetNetId = ActiveGrabbingZombieNetId;
            if (targetNetId != ulong.MaxValue && targetNetId != 0UL &&
                NetworkManager.Singleton != null &&
                NetworkManager.Singleton.SpawnManager != null &&
                NetworkManager.Singleton.SpawnManager.SpawnedObjects.TryGetValue(targetNetId, out NetworkObject zNetObj) &&
                zNetObj != null)
            {
                return zNetObj.transform;
            }

            // Fallback: closest living zombie in GrabbingPlayer state right in front of this player
            Transform best = null;
            float bestSq = 9.0f;
            var zombies = Scorched.AI.PveZombieController.ActiveZombies;
            for (int i = 0; i < zombies.Count; i++)
            {
                var z = zombies[i];
                if (z == null || z.IsDead) continue;
                float sq = (z.transform.position - transform.position).sqrMagnitude;
                if (z.CurrentState == Scorched.AI.ZombieBehaviorState.GrabbingPlayer && sq < bestSq)
                {
                    bestSq = sq;
                    best = z.transform;
                }
            }
            return best;
        }

        private void UpdateServerLifecycle(float dt)
        {
            if (dt <= 0f)
            {
                return;
            }

            if (IsGrabbedByZombie)
            {
                if (!IsAlive)
                {
                    EndZombieGrabAuthoritative(grantImmunity: false);
                }
                else
                {
                    float decayed = Mathf.Max(0f, GrabBreakProgress01 - 0.08f * dt);
                    SetGrabbedStateAuthoritative(true, decayed);
                }
            }

            if (LifeState != PlayerLifeState.Downed)
            {
                return;
            }

            if (_downedGraceTimer > 0f)
            {
                _downedGraceTimer = Mathf.Max(0f, _downedGraceTimer - dt);
            }

            bool isBeingRevived = _serverHoldingSelfRevive || IsReceivingTeammateReviveOnServer();
            if (isBeingRevived)
            {
                _reviveTimer += dt;
                float progress = Mathf.Clamp01(_reviveTimer / Mathf.Max(0.1f, _reviveDuration));
                SetReviveProgressAuthoritative(progress);

                if (_reviveTimer >= _reviveDuration)
                {
                    TransitionToRevivedAuthoritative();
                }
            }
            else
            {
                if (_reviveTimer > 0f)
                {
                    _reviveTimer = 0f;
                    SetReviveProgressAuthoritative(0f);
                }

                float nextDownedHealth = Mathf.Max(0f, CurrentDownedHealthValue - _downedBleedRate * dt);
                SetDownedHealthAuthoritative(nextDownedHealth);
                if (nextDownedHealth <= 0f)
                {
                    TransitionToDeadAuthoritative();
                }
            }
        }

        private bool IsReceivingTeammateReviveOnServer()
        {
            float maxDistSqr = (_reviveRange + 0.5f) * (_reviveRange + 0.5f);
            for (int i = 0; i < s_activeInstances.Count; i++)
            {
                PlayerHealthController helper = s_activeInstances[i];
                if (helper == null || helper == this || !helper.IsAlive)
                {
                    continue;
                }

                if (helper._serverTeammateReviveTargetId != OwnerClientId)
                {
                    continue;
                }

                if (!helper.CanReviveTarget(this))
                {
                    continue;
                }

                if ((helper.transform.position - transform.position).sqrMagnitude <= maxDistSqr)
                {
                    return true;
                }
            }

            return false;
        }

        public void ApplyCombatHit(float healthDamage, float hydrationDamage, ulong attackerClientId, Vector3 hitPoint)
        {
            ApplyBodyPartHit(healthDamage, hydrationDamage, attackerClientId, hitPoint, BodyPartType.UpperTorso, 1.0f, -1);
        }

        public void ApplyBodyPartHit(
            float baseDamage,
            float hydrationDamage,
            ulong attackerClientId,
            Vector3 hitPoint,
            BodyPartType bodyPart,
            float zoneMultiplier,
            int shotId)
        {
            if (IsSpawned && !IsServer)
            {
                return;
            }

            if (IsPreMatchOrLobbyFrozen())
            {
                return;
            }

            if (baseDamage <= 0f)
            {
                return;
            }

            if (NetworkMatchManager.Instance != null && !NetworkMatchManager.Instance.CanDamage(attackerClientId, OwnerClientId))
            {
                return;
            }

            // Hard server lock: dead players never absorb additional hits or re-trigger death/respawn
            if (LifeState == PlayerLifeState.Dead)
            {
                return;
            }

            // Grace timer immediately after being knocked into DBNO prevents burst/auto overkill
            if (LifeState == PlayerLifeState.Downed && _downedGraceTimer > 0f)
            {
                return;
            }

            // Strict 1-hit-per-shot-per-player deduplication
            if (shotId >= 0)
            {
                if (_lastProcessedShotId == shotId && _lastProcessedShotAttacker == attackerClientId)
                {
                    return;
                }
                _lastProcessedShotId = shotId;
                _lastProcessedShotAttacker = attackerClientId;
            }
            else if (_lastProcessedFrame == Time.frameCount && _lastProcessedFrameAttacker == attackerClientId)
            {
                // Non-shotId callers cannot stack multiple limb colliders on the exact same frame from one attacker
                return;
            }

            _lastProcessedFrame = Time.frameCount;
            _lastProcessedFrameAttacker = attackerClientId;

            float lifeStateScale = LifeState == PlayerLifeState.Downed
                ? Mathf.Clamp(_downedDamageMultiplier, 0.1f, 1.0f)
                : 1.0f;
            float scaledDamage = Mathf.Max(0f, baseDamage * Mathf.Max(0f, zoneMultiplier) * lifeStateScale);
            if (scaledDamage <= 0f)
            {
                return;
            }

            Debug.Log($"[Combat] Player {OwnerClientId} hit in {bodyPart} ({zoneMultiplier:F2}x * {lifeStateScale:F2}x) for {scaledDamage:F1} dmg (raw {baseDamage:F1}) by Client {attackerClientId} at {hitPoint} [State={LifeState}]");
            ApplyValidatedDamageInternal(scaledDamage);
            _audioController?.NotifyBulletHitAuthoritative(attackerClientId, hitPoint);
        }

        /// <summary>
        /// Applies exact, unscaled damage (used by melee combat so firearm limb/downed multipliers
        /// do not alter exact 5 / 10 / 15 melee values). Can knock Alive -> Downed and execute Downed -> Dead.
        /// </summary>
        public void TakeExactDamage(float exactDamage, ulong attackerId)
        {
            if (IsSpawned && !IsServer) return;
            if (IsPreMatchOrLobbyFrozen()) return;
            if (exactDamage <= 0f) return;

            if (NetworkMatchManager.Instance != null && !NetworkMatchManager.Instance.CanDamage(attackerId, OwnerClientId))
            {
                return;
            }

            if (LifeState == PlayerLifeState.Dead) return;
            if (LifeState == PlayerLifeState.Downed && _downedGraceTimer > 0f) return;

            if (_lastProcessedFrame == Time.frameCount && _lastProcessedFrameAttacker == attackerId)
            {
                return;
            }
            _lastProcessedFrame = Time.frameCount;
            _lastProcessedFrameAttacker = attackerId;

            Debug.Log($"[Melee] Player {OwnerClientId} took exact {exactDamage:F1} dmg from Client {attackerId} [State={LifeState}]");
            ApplyValidatedDamageInternal(exactDamage);
            _audioController?.NotifyStabHitAuthoritative(attackerId, transform.position + Vector3.up * 1.15f);
        }

        private void ApplyValidatedDamageInternal(float damage)
        {
            if (LifeState == PlayerLifeState.Alive)
            {
                float newHp = Mathf.Max(0f, CurrentHealthValue - damage);
                SetHealthAuthoritative(newHp);

                if (newHp <= 0f)
                {
                    TransitionToDownedAuthoritative();
                }
            }
            else if (LifeState == PlayerLifeState.Downed)
            {
                float newDownHp = Mathf.Max(0f, CurrentDownedHealthValue - damage);
                SetDownedHealthAuthoritative(newDownHp);

                if (newDownHp <= 0f)
                {
                    TransitionToDeadAuthoritative();
                }
            }

            if (!IsSpawned)
            {
                PushHudUpdate();
            }
        }

        /// <summary>
        /// Applies continuous environmental / heatstroke damage without PvP attacker restrictions.
        /// Transitions cleanly through Alive -> Downed -> Dead on the authoritative server (or local offline).
        /// </summary>
        public void ApplyEnvironmentalDamage(float damage)
        {
            if (IsSpawned && !IsServer) return;
            if (IsPreMatchOrLobbyFrozen()) return;
            if (damage <= 0f || LifeState == PlayerLifeState.Dead) return;

            if (LifeState == PlayerLifeState.Alive)
            {
                float newHp = Mathf.Max(0f, CurrentHealthValue - damage);
                SetHealthAuthoritative(newHp);
                if (newHp <= 0f)
                {
                    TransitionToDownedAuthoritative();
                }
            }
            else if (LifeState == PlayerLifeState.Downed)
            {
                if (_downedGraceTimer > 0f) return;
                float newDownHp = Mathf.Max(0f, CurrentDownedHealthValue - damage);
                SetDownedHealthAuthoritative(newDownHp);
                if (newDownHp <= 0f)
                {
                    TransitionToDeadAuthoritative();
                }
            }

            if (!IsSpawned)
            {
                PushHudUpdate();
            }
        }

        /// <summary>
        /// Resets every spawned survivor back to pristine match-start vitals (Alive, 100 HP, 0 HeatExposure, 100% Hydration, 100% Stamina).
        /// Called authoritatively when synchronized match launch begins so any pre-match damage never leaks into Safe Window.
        /// </summary>
        public static void ResetAllPlayersForNewMatchAuthoritative()
        {
            for (int i = 0; i < s_activeInstances.Count; i++)
            {
                if (s_activeInstances[i] != null)
                {
                    s_activeInstances[i].ResetVitalsForNewMatchAuthoritative();
                }
            }
        }

        public void ResetVitalsForNewMatchAuthoritative()
        {
            if (IsSpawned && !IsServer)
            {
                return;
            }

            if (_respawnCoroutine != null)
            {
                StopCoroutine(_respawnCoroutine);
                _respawnCoroutine = null;
            }

            PlayerLifeState previous = LifeState;
            _isRespawning = false;
            _downedGraceTimer = 0f;
            _reviveTimer = 0f;
            _serverHoldingSelfRevive = false;
            _clientHoldingSelfRevive = false;
            _serverTeammateReviveTargetId = ulong.MaxValue;
            _clientTeammateReviveTargetId = ulong.MaxValue;
            _lastProcessedShotId = int.MinValue;
            _lastProcessedShotAttacker = ulong.MaxValue;
            _lastProcessedFrame = -1;
            _lastProcessedFrameAttacker = ulong.MaxValue;

            SetDeathCountAuthoritative(0);
            SetRespawnTimeRemainingAuthoritative(0f);
            SetHealthAuthoritative(_maxHealth);
            SetDownedHealthAuthoritative(_maxDownedHealth);
            SetReviveProgressAuthoritative(0f);
            SetStateAuthoritative(PlayerLifeState.Alive);

            GetComponent<Scorched.Survival.PlayerThermalController>()?.ResetThermalVitals();
            if (_playerMovement != null)
            {
                _playerMovement.RestoreStaminaAuthoritative(_playerMovement.MaxStamina);
            }

            // Authoritatively assign & teleport every player to a clean, ground-snapped tactical spawn point in the loaded combat scene
            Vector3 spawnPos = transform.position;
            Quaternion spawnRot = transform.rotation;
            int team = -1;
            GameMode mode = GameMode.FreeForAll;
            if (NetworkMatchManager.Instance != null)
            {
                team = NetworkMatchManager.Instance.GetPlayerTeam(OwnerClientId);
                mode = NetworkMatchManager.Instance.CurrentGameMode;
            }
            if (TacticalSpawnManager.Instance != null)
            {
                TacticalSpawnManager.Instance.GetSpawn(OwnerClientId, team, mode, out spawnPos, out spawnRot);
            }

            if (IsSpawned)
            {
                NotifyStateTransitionClientRpc(PlayerLifeState.Alive);
                RespawnTeleportOwnerRpc(spawnPos, spawnRot);
            }
            else
            {
                ApplyRespawnLocal(spawnPos, spawnRot);
                ApplyLifeStateEffects(PlayerLifeState.Alive);
                if (previous != PlayerLifeState.Alive)
                {
                    OnLifeStateChanged?.Invoke(previous, PlayerLifeState.Alive);
                }
                PushHudUpdate();
            }
        }

        public void RestoreHealthAuthoritative(float amount)
        {
            if (IsSpawned && !IsServer) return;
            if (amount <= 0f || LifeState != PlayerLifeState.Alive) return;

            float newHp = Mathf.Min(_maxHealth, CurrentHealthValue + amount);
            SetHealthAuthoritative(newHp);
            if (!IsSpawned)
            {
                PushHudUpdate();
            }
        }

        private void TransitionToDownedAuthoritative()
        {
            if (LifeState != PlayerLifeState.Alive)
            {
                return;
            }

            PlayerLifeState previous = LifeState;
            _downedGraceTimer = _downedGraceDuration;
            _reviveTimer = 0f;
            _serverHoldingSelfRevive = false;
            _serverTeammateReviveTargetId = ulong.MaxValue;

            SetHealthAuthoritative(0f);
            SetDownedHealthAuthoritative(_maxDownedHealth);
            SetReviveProgressAuthoritative(0f);
            SetStateAuthoritative(PlayerLifeState.Downed);

            if (IsSpawned)
            {
                NotifyStateTransitionClientRpc(PlayerLifeState.Downed);
            }
            else
            {
                NotifyTransitionLocal(previous, PlayerLifeState.Downed);
            }

            Debug.Log($"[Lifecycle] Player {OwnerClientId} entered DOWNED state (DownedHP={_maxDownedHealth:F0}, Grace={_downedGraceDuration:F2}s).");
        }

        private void TransitionToRevivedAuthoritative()
        {
            if (LifeState != PlayerLifeState.Downed)
            {
                return;
            }

            PlayerLifeState previous = LifeState;
            _reviveTimer = 0f;
            _downedGraceTimer = 0f;
            _serverHoldingSelfRevive = false;
            _clientHoldingSelfRevive = false;

            SetHealthAuthoritative(_reviveHealth);
            SetDownedHealthAuthoritative(_maxDownedHealth);
            SetReviveProgressAuthoritative(0f);
            SetStateAuthoritative(PlayerLifeState.Alive);

            GetComponent<Scorched.Survival.PlayerThermalController>()?.HandleRevivedAuthoritative();

            if (IsSpawned)
            {
                NotifyStateTransitionClientRpc(PlayerLifeState.Alive);
            }
            else
            {
                NotifyTransitionLocal(previous, PlayerLifeState.Alive);
            }

            Debug.Log($"[Lifecycle] Player {OwnerClientId} REVIVED with {_reviveHealth:F0} HP.");
        }

        /// <summary>
        /// Computes escalating respawn delay: 1st death = 10s, 2nd = 20s, 3rd = 30s, etc.
        /// </summary>
        public float CalculateRespawnDelayForDeathNumber(int deathNumber)
        {
            int idx = Mathf.Max(1, deathNumber) - 1;
            return Mathf.Max(0f, _respawnDelay) + idx * Mathf.Max(0f, _respawnDelayIncrement);
        }

        private void TransitionToDeadAuthoritative()
        {
            if (LifeState == PlayerLifeState.Dead || _isRespawning)
            {
                return;
            }

            PlayerLifeState previous = LifeState;
            _reviveTimer = 0f;
            _downedGraceTimer = 0f;
            _serverHoldingSelfRevive = false;
            _clientHoldingSelfRevive = false;
            _serverTeammateReviveTargetId = ulong.MaxValue;

            bool isEndless = Scorched.Survival.HeatwaveHazardManager.Instance != null
                             && Scorched.Survival.HeatwaveHazardManager.Instance.IsEndlessHazardActive;

            _localDeathCount++;
            float activeRespawnDelay = isEndless ? 0f : CalculateRespawnDelayForDeathNumber(_localDeathCount);
            SetDeathCountAuthoritative(_localDeathCount);
            SetRespawnTimeRemainingAuthoritative(activeRespawnDelay);

            SpawnDeathBagAuthoritative();

            SetHealthAuthoritative(0f);
            SetDownedHealthAuthoritative(0f);
            SetReviveProgressAuthoritative(0f);
            SetStateAuthoritative(PlayerLifeState.Dead);

            if (IsSpawned)
            {
                NotifyStateTransitionClientRpc(PlayerLifeState.Dead);
                if (_lastProcessedFrameAttacker != ulong.MaxValue && _lastProcessedFrameAttacker != OwnerClientId)
                {
                    NotifyCombatKillProgressionClientRpc(_lastProcessedFrameAttacker);
                    _lastProcessedFrameAttacker = ulong.MaxValue;
                }
            }
            else
            {
                NotifyTransitionLocal(previous, PlayerLifeState.Dead);
            }

            if (_respawnCoroutine != null)
            {
                StopCoroutine(_respawnCoroutine);
                _respawnCoroutine = null;
            }
            _isRespawning = false;

            if (isEndless)
            {
                Debug.Log($"[Lifecycle] Player {OwnerClientId} entered PERMANENT DEAD state during Endless Event (Death #{_localDeathCount}).");
                Scorched.Combat.FactionManager.Instance?.EvaluateEndlessAllPlayersDeadAuthoritative();
            }
            else if (Scorched.Survival.HeatwaveHazardManager.IsPveNoFloodMode)
            {
                Scorched.Combat.FactionManager.Instance?.EvaluatePveAllPlayersDeadAuthoritative();
                if (Scorched.Combat.FactionManager.Instance == null || !Scorched.Combat.FactionManager.Instance.IsMatchEnded)
                {
                    Debug.Log($"[Lifecycle] Player {OwnerClientId} died in PVE (other survivors remain). Respawning in {activeRespawnDelay:F1}s...");
                    _respawnCoroutine = StartCoroutine(RespawnSequenceCoroutine(activeRespawnDelay));
                }
            }
            else
            {
                Debug.Log($"[Lifecycle] Player {OwnerClientId} entered DEAD state (Death #{_localDeathCount}). Respawning in {activeRespawnDelay:F1}s...");
                _respawnCoroutine = StartCoroutine(RespawnSequenceCoroutine(activeRespawnDelay));
            }
        }

        private void SpawnDeathBagAuthoritative()
        {
            if (IsSpawned && !IsServer) return;

            var inv = GetComponent<PlayerInventoryController>();
            var weapon = GetComponent<NetworkWeaponController>();

            List<(ItemId id, int count)> backpackItems = inv != null
                ? inv.ExtractScavengedItemsAndClearOnDeathAuthoritative()
                : new List<(ItemId id, int count)>();

            // Preserve the player's crafted AK-47 permanently across death/respawn (never strip or drop Weapon_AK47)
            if (weapon != null)
            {
                weapon.PrepareWeaponForDeathPreservingOwnershipAuthoritative();
            }

            int totalAmmo = 0;
            var nonAmmoItems = new List<(ItemId id, int count)>(backpackItems.Count);
            for (int i = 0; i < backpackItems.Count; i++)
            {
                if (backpackItems[i].id == ItemId.Weapon_AK47)
                {
                    continue;
                }
                if (backpackItems[i].id == ItemId.Ammo_762)
                {
                    totalAmmo += Mathf.Max(0, backpackItems[i].count);
                }
                else
                {
                    nonAmmoItems.Add(backpackItems[i]);
                }
            }

            var deathLoot = new List<(ItemId id, int count)>(nonAmmoItems.Count + 4);
            while (totalAmmo > 0)
            {
                int chunk = Mathf.Min(120, totalAmmo);
                deathLoot.Add((ItemId.Ammo_762, chunk));
                totalAmmo -= chunk;
            }
            for (int i = 0; i < nonAmmoItems.Count; i++)
            {
                deathLoot.Add(nonAmmoItems[i]);
            }

            if (deathLoot.Count == 0)
            {
                return;
            }

            GameObject prefab = ResolveDeathBagPrefab();
            if (prefab == null)
            {
                Debug.LogWarning("[Lifecycle] Cannot spawn Death Bag: _deathBagPrefab is not assigned.");
                return;
            }

            Vector3 spawnPos = ComputeDeathBagGroundPosition(transform.position);
            Quaternion spawnRot = Quaternion.Euler(0f, transform.eulerAngles.y, 0f);
            GameObject bagGo = Instantiate(prefab, spawnPos, spawnRot);
            bagGo.name = $"DeathBag_Player{OwnerClientId}";

            var interactable = bagGo.GetComponent<LootContainerInteractable>() ?? bagGo.AddComponent<LootContainerInteractable>();
            interactable.ConfigureType(LootContainerType.DeathBag);

            var netObj = bagGo.GetComponent<NetworkObject>();
            if (netObj != null && NetworkManager.Singleton != null && NetworkManager.Singleton.IsServer && !netObj.IsSpawned)
            {
                netObj.Spawn(true);
            }

            interactable.SetCustomLootAuthoritative(deathLoot);
        }

        private GameObject ResolveDeathBagPrefab()
        {
            if (_deathBagPrefab != null) return _deathBagPrefab;
            _deathBagPrefab = Resources.Load<GameObject>("Prefabs/Container/Death Bag");
#if UNITY_EDITOR
            if (_deathBagPrefab == null)
            {
                _deathBagPrefab = UnityEditor.AssetDatabase.LoadAssetAtPath<GameObject>("Assets/Prefabs/Container/Death Bag.prefab");
            }
#endif
            return _deathBagPrefab;
        }

        private Vector3 ComputeDeathBagGroundPosition(Vector3 playerPos)
        {
            Vector3 probeOrigin = playerPos + Vector3.up * 1.25f;
            var hits = Physics.RaycastAll(probeOrigin, Vector3.down, 8.0f, ~0, QueryTriggerInteraction.Ignore);
            float closestDist = float.MaxValue;
            Vector3 closestPoint = playerPos;
            bool foundHit = false;

            for (int i = 0; i < hits.Length; i++)
            {
                var h = hits[i];
                if (h.collider == null || h.transform.IsChildOf(transform)) continue;
                if (h.distance < closestDist)
                {
                    closestDist = h.distance;
                    closestPoint = h.point;
                    foundHit = true;
                }
            }

            if (foundHit) return closestPoint;

            var terrain = Terrain.activeTerrain;
            if (terrain != null)
            {
                float ty = terrain.SampleHeight(playerPos) + terrain.transform.position.y;
                return new Vector3(playerPos.x, ty, playerPos.z);
            }

            return playerPos;
        }

        private IEnumerator RespawnSequenceCoroutine(float delaySeconds)
        {
            _isRespawning = true;
            float remaining = Mathf.Max(0f, delaySeconds);
            int lastBroadcastSec = Mathf.CeilToInt(remaining);
            SetRespawnTimeRemainingAuthoritative(remaining);

            while (remaining > 0f)
            {
                yield return null;
                if (Scorched.Combat.FactionManager.Instance != null && Scorched.Combat.FactionManager.Instance.IsMatchEnded)
                {
                    SetRespawnTimeRemainingAuthoritative(0f);
                    _isRespawning = false;
                    _respawnCoroutine = null;
                    yield break;
                }
                remaining = Mathf.Max(0f, remaining - Time.deltaTime);
                _localRespawnTimeRemaining = remaining;

                int sec = Mathf.CeilToInt(remaining);
                if (sec != lastBroadcastSec)
                {
                    lastBroadcastSec = sec;
                    SetRespawnTimeRemainingAuthoritative(remaining);
                }
            }

            SetRespawnTimeRemainingAuthoritative(0f);

            Vector3 spawnPos = transform.position;
            Quaternion spawnRot = transform.rotation;

            int team = -1;
            GameMode mode = GameMode.FreeForAll;
            if (NetworkMatchManager.Instance != null)
            {
                team = NetworkMatchManager.Instance.GetPlayerTeam(OwnerClientId);
                mode = NetworkMatchManager.Instance.CurrentGameMode;
            }

            if (TacticalSpawnManager.Instance != null)
            {
                TacticalSpawnManager.Instance.GetSpawn(OwnerClientId, team, mode, out spawnPos, out spawnRot);
            }

            PlayerLifeState previous = LifeState;
            _reviveTimer = 0f;
            _downedGraceTimer = 0f;
            _serverHoldingSelfRevive = false;
            _clientHoldingSelfRevive = false;
            _serverTeammateReviveTargetId = ulong.MaxValue;

            SetHealthAuthoritative(_maxHealth);
            SetDownedHealthAuthoritative(_maxDownedHealth);
            SetReviveProgressAuthoritative(0f);
            SetStateAuthoritative(PlayerLifeState.Alive);

            if (IsSpawned)
            {
                NotifyStateTransitionClientRpc(PlayerLifeState.Alive);
                RespawnTeleportOwnerRpc(spawnPos, spawnRot);
            }
            else
            {
                NotifyTransitionLocal(previous, PlayerLifeState.Alive);
                ApplyRespawnLocal(spawnPos, spawnRot);
            }

            _isRespawning = false;
            _respawnCoroutine = null;
        }

        [Rpc(SendTo.Everyone)]
        private void NotifyStateTransitionClientRpc(PlayerLifeState newState)
        {
            ApplyLifeStateEffects(newState);
            PushHudUpdate();
        }

        [Rpc(SendTo.Everyone)]
        private void NotifyCombatKillProgressionClientRpc(ulong killerClientId)
        {
            if (NetworkManager.Singleton != null && NetworkManager.Singleton.LocalClientId == killerClientId)
            {
                Scorched.Backend.ScorchedFirebaseManager.Instance?.RecordCombatKillProgression();
            }
        }

        [Rpc(SendTo.Owner)]
        private void RespawnTeleportOwnerRpc(Vector3 spawnPos, Quaternion spawnRot)
        {
            ApplyRespawnLocal(spawnPos, spawnRot);
        }

        private void ApplyRespawnLocal(Vector3 spawnPos, Quaternion spawnRot)
        {
            if (_characterController != null)
            {
                _characterController.enabled = false;
            }

            transform.position = spawnPos;
            transform.rotation = spawnRot;

            if (_networkTransform != null && IsSpawned)
            {
                _networkTransform.Teleport(spawnPos, spawnRot, transform.localScale);
            }

            if (_characterController != null)
            {
                _characterController.enabled = true;
            }

            _localHealth = _maxHealth;
            _localDownedHealth = _maxDownedHealth;
            _localReviveProgress = 0f;
            _localIsDownedMoving = false;
            _clientHoldingSelfRevive = false;
            _clientTeammateReviveTargetId = ulong.MaxValue;

            if (IsSpawned && IsOwner)
            {
                IsDownedMoving.Value = false;
            }

            _playerMovement?.OnHealthControllerRespawned();
            _weaponController?.ResetWeaponAfterRespawn();
            _perspectiveController?.HandleLifeStateChanged(PlayerLifeState.Alive);
            _flashlightController?.ResetFlashlightAfterRespawn();

            ApplyLifeStateEffects(PlayerLifeState.Alive);
            PushHudUpdate();

            Debug.Log($"[Lifecycle] Player {OwnerClientId} respawned in-place at {spawnPos} with {_maxHealth:F0} HP.");
        }

        private void RecordLocalLifecycleCareerTelemetry(PlayerLifeState previous, PlayerLifeState current)
        {
            if (IsSpawned && !IsOwner) return;
            var fb = Scorched.Backend.ScorchedFirebaseManager.Instance;
            if (fb == null) return;

            if (previous != PlayerLifeState.Dead && current == PlayerLifeState.Dead)
            {
                var haz = Scorched.Survival.HeatwaveHazardManager.Instance;
                int wave = haz != null ? haz.CurrentWaveNumber : 1;
                string mode = haz != null && haz.IsMonsoonMode ? "MONSOON DELUGE" : "SOLAR DROUGHT";
                fb.RecordPlayerDeathProgression(wave, mode);
            }
            else if (previous == PlayerLifeState.Downed && current == PlayerLifeState.Alive)
            {
                fb.RecordPlayerRevivedProgression();
            }
        }

        private void NotifyTransitionLocal(PlayerLifeState previous, PlayerLifeState current)
        {
            ApplyLifeStateEffects(current);
            RecordLocalLifecycleCareerTelemetry(previous, current);
            OnLifeStateChanged?.Invoke(previous, current);
            PushHudUpdate();
        }

        private void HandleStateChanged(PlayerLifeState previous, PlayerLifeState current)
        {
            ApplyLifeStateEffects(current);
            RecordLocalLifecycleCareerTelemetry(previous, current);
            OnLifeStateChanged?.Invoke(previous, current);
            PushHudUpdate();
        }

        private void HandleHealthValueChanged(float previous, float current)
        {
            _localHealth = current;
            PushHudUpdate();
        }

        private void HandleDownedHealthChanged(float previous, float current)
        {
            _localDownedHealth = current;
            PushHudUpdate();
        }

        private void HandleReviveProgressChanged(float previous, float current)
        {
            _localReviveProgress = current;
            PushHudUpdate();
        }

        private void HandleDeathCountChanged(int previous, int current)
        {
            _localDeathCount = current;
            PushHudUpdate();
        }

        private void HandleRespawnTimeChanged(float previous, float current)
        {
            _localRespawnTimeRemaining = current;
            PushHudUpdate();
        }

        private void ApplyLifeStateEffects(PlayerLifeState state)
        {
            bool hitboxActive = state != PlayerLifeState.Dead;
            if (_hitboxes == null || _hitboxes.Length == 0)
            {
                RefreshHitboxes();
            }

            if (_hitboxes != null)
            {
                for (int i = 0; i < _hitboxes.Length; i++)
                {
                    if (_hitboxes[i] != null)
                    {
                        _hitboxes[i].SetHitboxActive(hitboxActive);
                    }
                }
            }

            // Force immediate animation transition and movement/perspective locks on ALL clients
            _playerMovement?.NotifyLifeStateChanged(state);
            _perspectiveController?.HandleLifeStateChanged(state);
            _flashlightController?.HandleLifeStateChanged(state);
        }

        private void PushHudUpdate()
        {
            bool isLocalOwner = !IsSpawned || IsOwner;
            if (!isLocalOwner)
            {
                return;
            }

            Scorched.UI.ScorchedHUDController.Instance?.UpdateLifeState(
                LifeState,
                CurrentHealthValue,
                _maxHealth,
                CurrentDownedHealthValue,
                _maxDownedHealth,
                CurrentReviveProgress);

            Scorched.UI.L4DHUDManager hud = Scorched.UI.L4DHUDManager.Instance;
            if (hud != null)
            {
                hud.UpdateLifeState(
                    LifeState,
                    CurrentHealthValue,
                    _maxHealth,
                    CurrentDownedHealthValue,
                    _maxDownedHealth,
                    CurrentReviveProgress);
            }
        }

        private void SetStateAuthoritative(PlayerLifeState state)
        {
            _localState = state;
            if (IsSpawned && IsServer)
            {
                CurrentState.Value = state;
            }
        }

        private void SetHealthAuthoritative(float value)
        {
            _localHealth = value;
            if (IsSpawned && IsServer)
            {
                Health.Value = value;
            }
        }

        private void SetDownedHealthAuthoritative(float value)
        {
            _localDownedHealth = value;
            if (IsSpawned && IsServer)
            {
                DownedHealth.Value = value;
            }
        }

        private void SetReviveProgressAuthoritative(float value)
        {
            _localReviveProgress = value;
            if (IsSpawned && IsServer)
            {
                ReviveProgress.Value = value;
            }
        }

        private void SetDeathCountAuthoritative(int count)
        {
            _localDeathCount = count;
            if (IsSpawned && IsServer)
            {
                DeathCount.Value = count;
            }
        }

        private void SetRespawnTimeRemainingAuthoritative(float seconds)
        {
            _localRespawnTimeRemaining = seconds;
            if (IsSpawned && IsServer)
            {
                RespawnTimeRemaining.Value = seconds;
            }
        }
    }
}

