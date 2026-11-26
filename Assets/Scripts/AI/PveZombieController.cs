using System.Collections.Generic;
using Unity.Netcode;
using UnityEngine;
using UnityEngine.AI;
using Scorched.Combat;
using Scorched.Player;
using Scorched.Survival;

namespace Scorched.AI
{
    public enum ZombieBehaviorState : byte
    {
        Idle = 0,
        WalkToHangar = 1,
        AttackHangar = 2,
        ScreamAlert = 3,
        ChaseRun = 4,
        GrabbingPlayer = 5,
        Staggered = 6,
        Dead = 7,
        Climbing = 8,
        Vaulting = 9,
        CrawlUnderTable = 10,
        DragPlayerOut = 11
    }

    /// <summary>
    /// Smart, relentless PVE Zombie AI with direct Animator state transitions:
    /// - Walks to nearest intact hangar to destroy it when unalerted.
    /// - Spots players in LOS or hears footsteps/gunfire -> plays 'Zombie Scream' -> relentless 'Fast Run'.
    /// - Dynamically Vaults ('Zombie Vault') low/waist barriers and Climbs ('Zombie Climb') tall walls/crates/platforms to chase players anywhere.
    /// - Executes World War Z / L4D2 style attacks on the run via UpperBody Animator Layer (zero stop-before-swing).
    /// - Smart Grab ('Zombie Grab') triggering player [F] Break-Free QTE with 5s post-break immunity.
    /// - Full NavMesh obstacle avoidance + elevated off-mesh pursuit.
    /// </summary>
    [DisallowMultipleComponent]
    public class PveZombieController : NetworkBehaviour
    {
        public static readonly List<PveZombieController> ActiveZombies = new List<PveZombieController>(64);

        // Direct Animator state names matching Assets/Animations/Zombies/Zombie.controller
        private const string AnimStateIdle = "Zombie Idle";
        private const string AnimStateWalk = "Walking";
        private const string AnimStateFastRun = "Fast Run";
        private const string AnimStateScream = "Zombie Scream";
        private const string AnimStateAttack = "Zombie Attack";
        private const string AnimStateGrab = "Zombie Grab";
        private const string AnimStateDeath = "Zombie Death";
        private const string AnimStateClimb = "Zombie Climb";
        private const string AnimStateVault = "Zombie Vault";
        private const string AnimStateCrawlAllFours = "Zombie CrawlAllFours";
        private const string AnimStateDragOut = "Zombie DragOut";
        private const string AnimStateUpperEmpty = "Empty";

        private const float AnimNaturalWalkSpeed = 0.337f; // Measured foot-stance velocity of Walking.fbx at 1.0x
        private const float AnimNaturalRunSpeed = 5.437f;  // Measured foot-stance velocity of Fast Run.fbx at 1.0x

        [Header("Stats & Combat Tuning")]
        [SerializeField] private float _maxHealth = 100f;
        [SerializeField] private float _walkSpeed = 0.78f;
        [SerializeField] private float _fastRunSpeed = 5.45f;
        [SerializeField] private float _sightRange = 28.0f;
        [SerializeField] private float _closeAwarenessRange = 9.0f;
        [SerializeField] private float _attackReach = 2.15f;
        [SerializeField] private float _grabReach = 1.60f;
        [SerializeField] private float _playerStrikeDamage = 7.0f;
        [SerializeField] private float _hangarStrikeDamage = 12.0f;
        [SerializeField] private float _grabTickDamage = 2.5f;
        [SerializeField] private float _attackCooldown = 1.15f;
        [SerializeField] private float _screamDuration = 0.65f;
        [SerializeField] private float _screamAttractRadius = 28.0f;

        [Header("Audio Clips (Auto-Loaded / Bound by PveZombieWiringTool)")]
        [SerializeField] private AudioClip _screamClip;
        [SerializeField] private AudioClip _groanClip;
        [SerializeField] private AudioClip _attackClip;
        [SerializeField] private AudioClip _deathClip;
        [SerializeField] private AudioClip[] _groanClips;
        [SerializeField] private AudioClip[] _screamClips;
        [SerializeField] private AudioClip[] _chaseClips;
        [SerializeField] private AudioClip[] _attackClips;
        [SerializeField] private AudioClip[] _grabClips;
        [SerializeField] private AudioClip[] _climbClips;
        [SerializeField] private AudioClip[] _vaultClips;
        [SerializeField] private AudioClip[] _painClips;
        [SerializeField] private AudioClip[] _deathClips;
        [SerializeField] private AudioClip[] _walkStepClips;
        [SerializeField] private AudioClip[] _runStepClips;
        [SerializeField] private AudioClip[] _hangarBashClips;

        public readonly NetworkVariable<byte> NetworkBehaviorState = new NetworkVariable<byte>(
            (byte)ZombieBehaviorState.Idle,
            NetworkVariableReadPermission.Everyone,
            NetworkVariableWritePermission.Server);

        public readonly NetworkVariable<float> NetworkHealth = new NetworkVariable<float>(
            100f,
            NetworkVariableReadPermission.Everyone,
            NetworkVariableWritePermission.Server);

        public readonly NetworkVariable<int> NetworkUpperBodySwingSeq = new NetworkVariable<int>(
            0,
            NetworkVariableReadPermission.Everyone,
            NetworkVariableWritePermission.Server);

        private static int s_nextZombieRuntimeId = 1;
        private int _zombieRuntimeId;

        private Animator _animator;
        private NavMeshAgent _agent;
        private AudioSource _voiceAudioSource;
        private AudioSource _foleyAudioSource;
        private Collider[] _colliders;

        private ZombieBehaviorState _localState = ZombieBehaviorState.Idle;
        private float _localHealth = 100f;
        private int _localSwingSeq = 0;
        private int _lastAppliedSwingSeq = 0;

        private ZombieBehaviorState _lastAnimatedBaseState = (ZombieBehaviorState)255;
        private float _upperBodyLayerWeight = 0f;
        private float _upperBodyActiveRemaining = 0f;

        // Authoritative AI runtime
        private ShadeZoneBuilding _targetHangar;
        private Vector3 _hangarAttackPoint;
        private PlayerHealthController _chaseTarget;
        private PlayerHealthController _grabbedTarget;
        private float _stateTimer = 0f;
        private float _attackCooldownTimer = 0f;
        private float _pendingStrikeTimer = -1f;
        private bool _pendingStrikeIsHangar = false;
        private float _grabTickTimer = 0f;
        private float _grabRetryCooldown = 0f;
        private float _senseTimer = 0f;
        private float _repathTimer = 0f;
        private float _ambientGroanTimer = 0f;
        private float _chaseSnarlTimer = 0f;
        private float _footstepTimer = 0f;
        private float _painSfxCooldown = 0f;
        private float _stuckTimer = 0f;
        private Vector3 _lastCheckPos;
        private Vector3 _prevAnimWorldPos;
        private float _smoothedHorizSpeed = 0f;
        private bool _hasDoneAlertScream = false;

        // Climb & Vault traversal runtime
        private ZombieBehaviorState _resumeStateAfterTraversal = ZombieBehaviorState.ChaseRun;
        private float _traversalElapsed = 0f;
        private float _traversalCooldown = 0f;
        private float _traversalDuration = 0.84f;
        private Vector3 _traversalStartPos;
        private Vector3 _traversalEndPos;
        private float _vaultPeakY = 0f;
        private Vector3 _climbLedgePos;
        private Quaternion _traversalFacingRot;
        private float _traversalProbeTimer = 0f;
        private float _verticalVelocity = 0f;

        // PVE Table-Hide Detection Grace Window & All-Fours Under-Table Drag-Out
        private const float DetectionGraceDuration = 2.25f;
        private PlayerHealthController _detectingTarget;
        private float _detectionGraceTimer = 0f;
        private PveHideableTable _dragTableTarget;
        private PlayerHealthController _dragVictim;
        private float _dragElapsed = 0f;
        private Vector3 _dragZombieStartPos;
        private Vector3 _dragZombieEndPos;

        public bool IsAlive => CurrentState != ZombieBehaviorState.Dead;

        private static AudioClip s_fallbackScreamClip;
        private static AudioClip s_fallbackAttackClip;
        private static AudioClip s_fallbackGroanClip;
        private static AudioClip s_fallbackDeathClip;

        public bool IsDead => CurrentState == ZombieBehaviorState.Dead;
        public ZombieBehaviorState CurrentState => IsSpawned ? (ZombieBehaviorState)NetworkBehaviorState.Value : _localState;
        public float CurrentHealth => IsSpawned ? NetworkHealth.Value : _localHealth;
        private bool IsAuthoritative => !IsSpawned || IsServer;

        private void Awake()
        {
            _zombieRuntimeId = s_nextZombieRuntimeId++;
            _animator = GetComponentInChildren<Animator>(true);
            if (_animator != null)
            {
                _animator.applyRootMotion = false;
            }

            _agent = GetComponent<NavMeshAgent>();
            _colliders = GetComponentsInChildren<Collider>(true);
            _localHealth = _maxHealth;
            _lastCheckPos = transform.position;
            _prevAnimWorldPos = transform.position;
            _ambientGroanTimer = Random.Range(2.5f, 7.0f);

            EnsureAudioSource();
            EnsureAudioClips();
            AssignColliderLayers();
        }

        private void AssignColliderLayers()
        {
            if (_colliders == null) return;
            for (int i = 0; i < _colliders.Length; i++)
            {
                if (_colliders[i] == null) continue;
                var hb = _colliders[i].GetComponent<PveZombieHitbox>();
                if (hb != null)
                {
                    _colliders[i].isTrigger = false;
                }
            }
        }

        private void OnEnable()
        {
            if (!ActiveZombies.Contains(this)) ActiveZombies.Add(this);
            PveZombieNoiseBus.OnNoiseEmitted += HandleNoiseStimulus;
        }

        private void OnDisable()
        {
            ActiveZombies.Remove(this);
            PveZombieNoiseBus.OnNoiseEmitted -= HandleNoiseStimulus;
        }

        public override void OnNetworkSpawn()
        {
            base.OnNetworkSpawn();
            if (IsServer)
            {
                NetworkHealth.Value = _maxHealth;
                NetworkBehaviorState.Value = (byte)ZombieBehaviorState.WalkToHangar;
                InitializeServerAI();
            }

            NetworkBehaviorState.OnValueChanged += HandleSyncedStateChanged;
            NetworkUpperBodySwingSeq.OnValueChanged += HandleSyncedSwingChanged;

            ApplyBaseAnimationForState(CurrentState, immediate: true);
        }

        public override void OnNetworkDespawn()
        {
            NetworkBehaviorState.OnValueChanged -= HandleSyncedStateChanged;
            NetworkUpperBodySwingSeq.OnValueChanged -= HandleSyncedSwingChanged;
            if (IsServer && _grabbedTarget != null)
            {
                _grabbedTarget.EndZombieGrabAuthoritative(grantImmunity: true);
                _grabbedTarget = null;
            }
            base.OnNetworkDespawn();
        }

        private void Start()
        {
            if (!IsSpawned)
            {
                _localHealth = _maxHealth;
                SetStateAuthoritative(ZombieBehaviorState.WalkToHangar);
                InitializeServerAI();
                ApplyBaseAnimationForState(CurrentState, immediate: true);
            }
        }

        private void InitializeServerAI()
        {
            if (_agent != null && _agent.enabled)
            {
                if (!_agent.isOnNavMesh && NavMesh.SamplePosition(transform.position, out NavMeshHit navHit, 10f, NavMesh.AllAreas))
                {
                    _agent.Warp(navHit.position);
                }
                _agent.obstacleAvoidanceType = ObstacleAvoidanceType.HighQualityObstacleAvoidance;
                _agent.autoBraking = false;
                _agent.stoppingDistance = 0f;
                _agent.angularSpeed = 720f;
                _agent.acceleration = 28f;
                bool deathSprintActive = Scorched.Survival.ScorchedMatchModifierManager.IsModifierActive(Scorched.Survival.MatchModifierId.Death);
                _agent.speed = deathSprintActive ? _fastRunSpeed : _walkSpeed;
            }

            SelectNearestIntactHangar();
        }

        private void HandleSyncedStateChanged(byte prev, byte next)
        {
            ApplyBaseAnimationForState((ZombieBehaviorState)next, immediate: false);
        }

        private void HandleSyncedSwingChanged(int prev, int next)
        {
            if (next != _lastAppliedSwingSeq)
            {
                _lastAppliedSwingSeq = next;
                PlayUpperBodyAttackClip();
            }
        }

        private void Update()
        {
            if ((Scorched.Combat.FactionManager.Instance != null && Scorched.Combat.FactionManager.Instance.IsMatchEnded) ||
                Scorched.Survival.ScorchedMatchModifierManager.IsRevealFreezeActive)
            {
                if (_agent != null && _agent.isOnNavMesh) _agent.isStopped = true;
                return;
            }

            float dt = Mathf.Min(Time.deltaTime, 0.1f);
            if (dt <= 0f) return;

            if (IsAuthoritative)
            {
                TickAuthoritativeAI(dt);
            }

            TickAnimationBlending(dt);
        }

        private void TickAuthoritativeAI(float dt)
        {
            if (CurrentState == ZombieBehaviorState.Dead) return;

            _attackCooldownTimer = Mathf.Max(0f, _attackCooldownTimer - dt);
            _grabRetryCooldown = Mathf.Max(0f, _grabRetryCooldown - dt);
            _traversalCooldown = Mathf.Max(0f, _traversalCooldown - dt);
            _painSfxCooldown = Mathf.Max(0f, _painSfxCooldown - dt);

            if (_pendingStrikeTimer > 0f)
            {
                _pendingStrikeTimer -= dt;
                if (_pendingStrikeTimer <= 0f)
                {
                    _pendingStrikeTimer = -1f;
                    ExecutePendingStrikeImpact();
                }
            }

            _ambientGroanTimer -= dt;
            if (_ambientGroanTimer <= 0f && CurrentState == ZombieBehaviorState.WalkToHangar)
            {
                _ambientGroanTimer = Random.Range(3.6f, 8.0f);
                PlayVoiceVariant(_groanClips, _groanClip, 0.50f, 0.88f, 1.08f);
            }

            switch (CurrentState)
            {
                case ZombieBehaviorState.WalkToHangar:
                    TickWalkToHangar(dt);
                    break;
                case ZombieBehaviorState.AttackHangar:
                    TickAttackHangar(dt);
                    break;
                case ZombieBehaviorState.ScreamAlert:
                    TickScreamAlert(dt);
                    break;
                case ZombieBehaviorState.ChaseRun:
                    TickChaseRun(dt);
                    break;
                case ZombieBehaviorState.GrabbingPlayer:
                    TickGrabbingPlayer(dt);
                    break;
                case ZombieBehaviorState.Climbing:
                    TickClimbing(dt);
                    break;
                case ZombieBehaviorState.Vaulting:
                    TickVaulting(dt);
                    break;
                case ZombieBehaviorState.CrawlUnderTable:
                    TickCrawlUnderTable(dt);
                    break;
                case ZombieBehaviorState.DragPlayerOut:
                    TickDragPlayerOut(dt);
                    break;
                case ZombieBehaviorState.Staggered:
                    _stateTimer -= dt;
                    if (_stateTimer <= 0f)
                    {
                        ResumeAfterStagger();
                    }
                    break;
            }
        }

        private void TickWalkToHangar(float dt)
        {
            bool frozenNomadsActive = Scorched.Survival.ScorchedMatchModifierManager.IsModifierActive(Scorched.Survival.MatchModifierId.FrozenNomads);
            bool deathSprintActive = Scorched.Survival.ScorchedMatchModifierManager.IsModifierActive(Scorched.Survival.MatchModifierId.Death);

            // Handle active Detection Grace Window: gives the player a short window to hide under a table before endless chase locks on!
            if (_detectingTarget != null)
            {
                if (!_detectingTarget.IsAlive)
                {
                    _detectingTarget = null;
                    _detectionGraceTimer = 0f;
                }
                else
                {
                    var hideCtrl = _detectingTarget.GetComponent<PveTableHideController>();
                    if (hideCtrl != null && hideCtrl.IsHidingUnderTable)
                    {
                        // Player managed to hide under a table before visual lock completed! Prowl near the table instead of chasing.
                        _detectingTarget = null;
                        _detectionGraceTimer = 0f;
                    }
                    else
                    {
                        _detectionGraceTimer -= dt;
                        RotateToward(_detectingTarget.transform.position, dt, 9f);
                        hideCtrl?.NotifyZombieDetectingPlayer(Mathf.Max(0f, _detectionGraceTimer));
                        if (_detectionGraceTimer <= 0f)
                        {
                            PlayerHealthController locked = _detectingTarget;
                            _detectingTarget = null;
                            AlertAndChasePlayer(locked);
                            return;
                        }
                    }
                }
            }

            // Continuously scan for nearby or visible living players (or ALL living players if FROZEN NOMADS is active!)
            _senseTimer -= dt;
            if (_senseTimer <= 0f)
            {
                _senseTimer = 0.15f;
                PlayerHealthController spotted = frozenNomadsActive ? FindNearestLivingPlayer() : FindVisibleOrClosePlayer();
                if (spotted != null)
                {
                    if (frozenNomadsActive)
                    {
                        AlertAndChasePlayer(spotted);
                        return;
                    }
                    if (_detectingTarget != spotted)
                    {
                        _detectingTarget = spotted;
                        _detectionGraceTimer = DetectionGraceDuration;
                        PlayVoiceVariant(_groanClips, _groanClip, 0.78f, 0.85f, 1.0f);
                    }
                }
            }

            if (_targetHangar == null || _targetHangar.IsDestroyed)
            {
                SelectNearestIntactHangar();
                if (_targetHangar == null)
                {
                    // No hangars left? Hunt nearest player ruthlessly!
                    PlayerHealthController anyPlayer = FindNearestLivingPlayer();
                    if (anyPlayer != null)
                    {
                        AlertAndChasePlayer(anyPlayer);
                    }
                    return;
                }
            }

            // DEATH modifier: zombies sprint permanently and never walk
            float hangarAdvanceSpeed = deathSprintActive ? _fastRunSpeed : _walkSpeed;
            MoveToward(_hangarAttackPoint, hangarAdvanceSpeed, dt);

            if (TryInitiateObstacleTraversal(dt, _hangarAttackPoint, allowClimb: false, allowVault: true, ZombieBehaviorState.WalkToHangar))
            {
                return;
            }

            float dist = Vector3.Distance(FlatPos(transform.position), FlatPos(_hangarAttackPoint));
            if (dist <= 2.45f)
            {
                StopMoving();
                SetStateAuthoritative(ZombieBehaviorState.AttackHangar);
                _attackCooldownTimer = 0.15f;
            }
        }

        private void TickAttackHangar(float dt)
        {
            bool frozenNomadsActive = Scorched.Survival.ScorchedMatchModifierManager.IsModifierActive(Scorched.Survival.MatchModifierId.FrozenNomads);
            _senseTimer -= dt;
            if (_senseTimer <= 0f)
            {
                _senseTimer = 0.15f;
                PlayerHealthController spotted = frozenNomadsActive ? FindNearestLivingPlayer() : FindVisibleOrClosePlayer();
                if (spotted != null)
                {
                    AlertAndChasePlayer(spotted);
                    return;
                }
            }

            if (_targetHangar == null || _targetHangar.IsDestroyed)
            {
                SetStateAuthoritative(ZombieBehaviorState.WalkToHangar);
                return;
            }

            RotateToward(_hangarAttackPoint, dt, 10f);
            float dist = Vector3.Distance(FlatPos(transform.position), FlatPos(_hangarAttackPoint));
            if (dist > 3.1f)
            {
                SetStateAuthoritative(ZombieBehaviorState.WalkToHangar);
                return;
            }

            if (_attackCooldownTimer <= 0f)
            {
                _attackCooldownTimer = 1.25f;
                _pendingStrikeTimer = 0.38f;
                _pendingStrikeIsHangar = true;
                TriggerUpperBodySwing();
            }
        }

        private void TickScreamAlert(float dt)
        {
            if (_chaseTarget != null)
            {
                RotateToward(_chaseTarget.transform.position, dt, 14f);
            }
            _stateTimer -= dt;
            if (_stateTimer <= 0f)
            {
                SetStateAuthoritative(ZombieBehaviorState.ChaseRun);
            }
        }

        private void TickChaseRun(float dt)
        {
            if (_chaseTarget == null || !_chaseTarget.IsAlive)
            {
                _chaseTarget = FindNearestLivingPlayer();
                if (_chaseTarget == null)
                {
                    SetStateAuthoritative(ZombieBehaviorState.WalkToHangar);
                    return;
                }
            }

            Vector3 targetPos = _chaseTarget.transform.position;
            if (TryInitiateObstacleTraversal(dt, targetPos, allowClimb: true, allowVault: true, ZombieBehaviorState.ChaseRun))
            {
                return;
            }

            // Relentlessly sprint forward WITHOUT stopping even while swinging (WWZ / L4D2 style)!
            float targetSpeed = _pendingStrikeTimer > 0f ? _fastRunSpeed * 1.06f : _fastRunSpeed;
            MoveToward(targetPos, targetSpeed, dt);

            Vector3 flatSelf = FlatPos(transform.position);
            Vector3 flatTarget = FlatPos(targetPos);
            float dist = Vector3.Distance(flatSelf, flatTarget);

            // Priority Grab check (only if player is NOT grabbed & >= 5s since previous break free!)
            if (dist <= _grabReach &&
                _grabRetryCooldown <= 0f &&
                !_chaseTarget.IsGrabbedByZombie &&
                _chaseTarget.GrabImmunityRemaining <= 0f &&
                Random.value < 0.42f)
            {
                if (_chaseTarget.TryBeginZombieGrabAuthoritative(IsSpawned ? NetworkObjectId : 0UL, _zombieRuntimeId))
                {
                    _grabbedTarget = _chaseTarget;
                    _chaseTarget.OnZombieGrabBroken -= HandleTargetGrabBroken;
                    _chaseTarget.OnZombieGrabBroken += HandleTargetGrabBroken;
                    _grabTickTimer = 0.45f;
                    _pendingStrikeTimer = -1f;
                    StopMoving();
                    SetStateAuthoritative(ZombieBehaviorState.GrabbingPlayer);
                    return;
                }
            }

            // Running Claw Attack (no stopping! Never attack a survivor currently grabbed by another zombie)
            if (!_chaseTarget.IsGrabbedByZombie && dist <= _attackReach && _attackCooldownTimer <= 0f && _pendingStrikeTimer <= 0f)
            {
                _attackCooldownTimer = _attackCooldown;
                _pendingStrikeTimer = 0.30f;
                _pendingStrikeIsHangar = false;
                TriggerUpperBodySwing();
                PlayVoiceVariant(_attackClips, _attackClip, 0.86f, 0.92f, 1.08f);
            }
        }

        private void TickGrabbingPlayer(float dt)
        {
            if (_grabbedTarget == null || !_grabbedTarget.IsAlive || !_grabbedTarget.IsGrabbedByZombie)
            {
                ReleaseGrabCleanly(staggerSelf: false);
                return;
            }

            // Pin zombie squarely right in front of the victim facing them
            Vector3 playerPos = _grabbedTarget.transform.position;
            Vector3 dirToSelf = FlatPos(transform.position) - FlatPos(playerPos);
            if (dirToSelf.sqrMagnitude < 0.01f) dirToSelf = -_grabbedTarget.transform.forward;
            dirToSelf.Normalize();
            Vector3 desiredPos = playerPos + dirToSelf * 0.95f;
            desiredPos.y = transform.position.y;
            if (_agent != null && _agent.enabled && _agent.isOnNavMesh)
            {
                _agent.isStopped = true;
                _agent.Warp(desiredPos);
            }
            else
            {
                transform.position = desiredPos;
            }
            RotateToward(playerPos, dt, 18f);

            _grabTickTimer -= dt;
            if (_grabTickTimer <= 0f)
            {
                _grabTickTimer = 0.65f;
                _grabbedTarget.ApplyZombieDamageServer(_grabTickDamage, IsSpawned ? NetworkObjectId : 0UL, _zombieRuntimeId);
                PlayVoiceVariant(_grabClips, _attackClip, 0.72f, 0.88f, 1.06f);
            }
        }

        private void HandleTargetGrabBroken(ulong zombieNetId, int instanceId)
        {
            if (!IsAuthoritative) return;
            if (IsSpawned && zombieNetId != NetworkObjectId && instanceId != _zombieRuntimeId) return;
            if (!IsSpawned && instanceId != _zombieRuntimeId) return;

            ReleaseGrabCleanly(staggerSelf: true);
        }

        private void ReleaseGrabCleanly(bool staggerSelf)
        {
            if (_grabbedTarget != null)
            {
                _grabbedTarget.OnZombieGrabBroken -= HandleTargetGrabBroken;
                _grabbedTarget = null;
            }
            _grabRetryCooldown = 2.5f;

            if (CurrentState == ZombieBehaviorState.Dead) return;

            if (staggerSelf)
            {
                _stateTimer = 1.1f;
                StopMoving();
                SetStateAuthoritative(ZombieBehaviorState.Staggered);
            }
            else
            {
                SetStateAuthoritative(ZombieBehaviorState.ChaseRun);
            }
        }

        private void ResumeAfterStagger()
        {
            if (_chaseTarget != null && _chaseTarget.IsAlive)
            {
                SetStateAuthoritative(ZombieBehaviorState.ChaseRun);
            }
            else
            {
                SetStateAuthoritative(ZombieBehaviorState.WalkToHangar);
            }
        }

        private void ExecutePendingStrikeImpact()
        {
            if (CurrentState == ZombieBehaviorState.Dead || CurrentState == ZombieBehaviorState.GrabbingPlayer) return;

            if (_pendingStrikeIsHangar)
            {
                if (_targetHangar != null && !_targetHangar.IsDestroyed &&
                    Vector3.Distance(FlatPos(transform.position), FlatPos(_hangarAttackPoint)) <= 3.3f)
                {
                    _targetHangar.ApplyZombieDamageServer(_hangarStrikeDamage);
                    PlayVoiceVariant(_attackClips, _attackClip, 0.72f, 0.90f, 1.05f);
                    PlayFoleyVariant(_hangarBashClips, null, 0.78f, 0.90f, 1.08f);
                }
                return;
            }

            if (_chaseTarget != null && _chaseTarget.IsAlive)
            {
                float dist = Vector3.Distance(FlatPos(transform.position), FlatPos(_chaseTarget.transform.position));
                if (dist <= _attackReach + 0.45f)
                {
                    _chaseTarget.ApplyZombieDamageServer(_playerStrikeDamage, IsSpawned ? NetworkObjectId : 0UL, _zombieRuntimeId);
                }
            }
        }

        private void HandleNoiseStimulus(Vector3 noisePos, float hearingRadius)
        {
            if (!IsAuthoritative || CurrentState == ZombieBehaviorState.Dead) return;
            if (CurrentState == ZombieBehaviorState.ChaseRun ||
                CurrentState == ZombieBehaviorState.GrabbingPlayer ||
                CurrentState == ZombieBehaviorState.ScreamAlert ||
                CurrentState == ZombieBehaviorState.Climbing ||
                CurrentState == ZombieBehaviorState.Vaulting)
            {
                return;
            }

            float maxDist = hearingRadius * 1.15f;
            if ((transform.position - noisePos).sqrMagnitude > maxDist * maxDist) return;

            PlayerHealthController sourcePlayer = FindClosestLivingPlayerToPoint(noisePos, 6.0f);
            if (sourcePlayer != null)
            {
                AlertAndChasePlayer(sourcePlayer);
            }
        }

        public void AlertAndChasePlayer(PlayerHealthController player)
        {
            if (!IsAuthoritative || player == null || !player.IsAlive || CurrentState == ZombieBehaviorState.Dead) return;
            if (CurrentState == ZombieBehaviorState.Climbing || CurrentState == ZombieBehaviorState.Vaulting)
            {
                _chaseTarget = player;
                _resumeStateAfterTraversal = ZombieBehaviorState.ChaseRun;
                _hasDoneAlertScream = true;
                return;
            }
            if (_chaseTarget == player && (CurrentState == ZombieBehaviorState.ChaseRun || CurrentState == ZombieBehaviorState.ScreamAlert)) return;

            _chaseTarget = player;
            if (!_hasDoneAlertScream)
            {
                _hasDoneAlertScream = true;
                _stateTimer = _screamDuration;
                StopMoving();
                SetStateAuthoritative(ZombieBehaviorState.ScreamAlert);
                PlayVoiceVariant(_screamClips, _screamClip, 0.98f, 0.94f, 1.06f);
                if (IsSpawned) PlayScreamAudioClientRpc();
                AttractNearbyZombiesFromScream(player);
            }
            else
            {
                SetStateAuthoritative(ZombieBehaviorState.ChaseRun);
            }
        }

        private void AttractNearbyZombiesFromScream(PlayerHealthController targetPlayer)
        {
            if (targetPlayer == null || !targetPlayer.IsAlive || _screamAttractRadius <= 0.1f) return;

            float maxDistSq = _screamAttractRadius * _screamAttractRadius;
            Vector3 origin = transform.position;
            for (int i = 0; i < ActiveZombies.Count; i++)
            {
                PveZombieController other = ActiveZombies[i];
                if (other == null || other == this || other.IsDead) continue;
                if ((other.transform.position - origin).sqrMagnitude > maxDistSq) continue;

                other.ReceiveBuddyScreamAlert(targetPlayer);
            }
        }

        public void ReceiveBuddyScreamAlert(PlayerHealthController player)
        {
            if (!IsAuthoritative || player == null || !player.IsAlive || CurrentState == ZombieBehaviorState.Dead) return;
            if (CurrentState == ZombieBehaviorState.ChaseRun ||
                CurrentState == ZombieBehaviorState.GrabbingPlayer ||
                CurrentState == ZombieBehaviorState.ScreamAlert ||
                CurrentState == ZombieBehaviorState.Climbing ||
                CurrentState == ZombieBehaviorState.Vaulting)
            {
                return;
            }

            _chaseTarget = player;
            _hasDoneAlertScream = true;
            SetStateAuthoritative(ZombieBehaviorState.ChaseRun);
            PlayVoiceVariant(_chaseClips, _groanClip, 0.72f, 0.90f, 1.12f);
        }

        [Rpc(SendTo.NotServer, Delivery = RpcDelivery.Unreliable)]
        private void PlayScreamAudioClientRpc()
        {
            PlayVoiceVariant(_screamClips, _screamClip, 0.98f, 0.94f, 1.06f);
        }

        private void MoveToward(Vector3 worldDestination, float targetSpeed, float dt)
        {
            if (_agent != null && _agent.enabled && _agent.isOnNavMesh)
            {
                _agent.isStopped = false;
                _agent.speed = targetSpeed;

                _repathTimer -= dt;
                if (_repathTimer <= 0f || !_agent.hasPath)
                {
                    _repathTimer = 0.14f;
                    Vector3 navDest = worldDestination;
                    if (NavMesh.SamplePosition(worldDestination, out NavMeshHit hit, 5.5f, NavMesh.AllAreas))
                    {
                        navDest = hit.position;
                    }
                    _agent.SetDestination(navDest);
                }

                // Local obstacle-avoidance whisker recovery if jammed on an edge
                if (_agent.velocity.sqrMagnitude < 0.08f)
                {
                    _stuckTimer += dt;
                    if (_stuckTimer > 0.75f)
                    {
                        _stuckTimer = 0f;
                        Vector3 side = Vector3.Cross(Vector3.up, (worldDestination - transform.position).normalized);
                        Vector3 nudge = transform.position + (side * (Random.value < 0.5f ? 1.5f : -1.5f));
                        if (NavMesh.SamplePosition(nudge, out NavMeshHit altHit, 3.0f, NavMesh.AllAreas))
                        {
                            _agent.SetDestination(altHit.position);
                        }
                    }
                }
                else
                {
                    _stuckTimer = 0f;
                }
                return;
            }

            // Fallback obstacle-avoidance steering when off-mesh (e.g. chasing atop crates/platforms)
            if (_agent != null && !_agent.enabled &&
                NavMesh.SamplePosition(transform.position, out NavMeshHit backToNav, 0.55f, NavMesh.AllAreas) &&
                Mathf.Abs(backToNav.position.y - transform.position.y) < 0.45f)
            {
                _agent.enabled = true;
                _agent.Warp(backToNav.position);
                _verticalVelocity = 0f;
                return;
            }

            Vector3 toTarget = FlatPos(worldDestination) - FlatPos(transform.position);
            if (toTarget.sqrMagnitude < 0.01f) return;
            Vector3 desiredDir = toTarget.normalized;

            Vector3 eye = transform.position + Vector3.up * 0.9f;
            if (Physics.SphereCast(eye, 0.35f, desiredDir, out RaycastHit obs, 1.6f, ~0, QueryTriggerInteraction.Ignore))
            {
                if (obs.collider != null && obs.collider.transform.root != transform.root)
                {
                    Vector3 right = Vector3.Cross(Vector3.up, desiredDir);
                    bool rightClear = !Physics.Raycast(eye, (desiredDir + right).normalized, 2.0f, ~0, QueryTriggerInteraction.Ignore);
                    desiredDir = (desiredDir + (rightClear ? right : -right) * 1.1f).normalized;
                }
            }

            RotateToward(transform.position + desiredDir * 2f, dt, 10f);
            Vector3 next = transform.position + desiredDir * (targetSpeed * dt);
            if (TryFindGroundBelow(next + Vector3.up * 1.6f, 2.5f, out float groundY))
            {
                float dropDelta = transform.position.y - groundY;
                if (dropDelta > 0.35f)
                {
                    _verticalVelocity -= 18f * dt;
                    next.y = Mathf.Max(groundY, transform.position.y + _verticalVelocity * dt);
                    if (next.y <= groundY + 0.02f) _verticalVelocity = 0f;
                }
                else
                {
                    next.y = groundY;
                    _verticalVelocity = 0f;
                }
            }
            else
            {
                _verticalVelocity -= 18f * dt;
                next.y = transform.position.y + _verticalVelocity * dt;
            }
            transform.position = next;
        }

        private bool TryInitiateObstacleTraversal(float dt, Vector3 worldDest, bool allowClimb, bool allowVault, ZombieBehaviorState resumeState)
        {
            if (_traversalCooldown > 0f) return false;
            _traversalProbeTimer -= dt;
            if (_traversalProbeTimer > 0f) return false;
            _traversalProbeTimer = 0.10f;

            Vector3 origin = transform.position;
            Vector3 toDest = FlatPos(worldDest - origin);
            if (toDest.sqrMagnitude < 0.09f) return false;
            Vector3 forwardDir = toDest.normalized;

            bool targetElevated = allowClimb && (worldDest.y - origin.y) > 1.15f;
            bool navImpeded = _agent != null && _agent.enabled && _agent.isOnNavMesh &&
                              (_agent.pathStatus == NavMeshPathStatus.PathPartial || _agent.velocity.sqrMagnitude < 0.15f);

            // 1. Check waist-high obstacle -> Vault ("Zombie Vault")
            if (allowVault && FindForwardObstacle(origin + Vector3.up * 0.52f, forwardDir, 1.35f, out RaycastHit waistHit))
            {
                if (!ShouldIgnoreObstacleCollider(waistHit.collider, resumeState))
                {
                    Vector3 faceDir = FlatPos(-waistHit.normal);
                    if (faceDir.sqrMagnitude < 0.05f) faceDir = forwardDir;
                    faceDir.Normalize();

                    if (TryFindSurfacePoint(waistHit.point + faceDir * 0.35f + Vector3.up * 2.1f, 3.0f, out RaycastHit topHit))
                    {
                        float deltaY = topHit.point.y - origin.y;
                        if (deltaY >= 0.38f && deltaY <= 1.38f)
                        {
                            Vector3 beyondProbe = topHit.point + faceDir * 0.95f + Vector3.up * 1.1f;
                            Vector3 endPos = topHit.point + faceDir * 0.35f;
                            if (TryFindSurfacePoint(beyondProbe, 3.8f, out RaycastHit landHit))
                            {
                                endPos = landHit.point;
                            }
                            float peakY = Mathf.Max(origin.y, topHit.point.y) + 0.18f;
                            _resumeStateAfterTraversal = resumeState;
                            BeginVault(endPos, peakY, faceDir, 0.84f);
                            return true;
                        }
                    }
                }
            }

            // 2. Check chest/overhead wall, fence, crate stack or elevated platform -> Climb ("Zombie Climb")
            if (allowClimb && (targetElevated || navImpeded || (worldDest - origin).magnitude < 18f))
            {
                if (FindForwardObstacle(origin + Vector3.up * 1.12f, forwardDir, 1.50f, out RaycastHit wallHit))
                {
                    if (!ShouldIgnoreObstacleCollider(wallHit.collider, resumeState))
                    {
                        Vector3 faceDir = FlatPos(-wallHit.normal);
                        if (faceDir.sqrMagnitude < 0.05f) faceDir = forwardDir;
                        faceDir.Normalize();

                        if (TryFindSurfacePoint(wallHit.point + faceDir * 0.55f + Vector3.up * 4.2f, 5.4f, out RaycastHit topHit) &&
                            topHit.normal.y >= 0.60f)
                        {
                            float deltaY = topHit.point.y - origin.y;
                            if (deltaY > 1.38f && deltaY <= 4.35f)
                            {
                                _resumeStateAfterTraversal = resumeState;
                                BeginClimb(wallHit.point, topHit.point, faceDir);
                                return true;
                            }
                        }
                    }
                }
            }

            return false;
        }

        private bool ShouldIgnoreObstacleCollider(Collider col, ZombieBehaviorState resumeState)
        {
            if (col == null || col.isTrigger || col is TerrainCollider) return true;
            if (col.transform.root == transform.root) return true;
            if (col.GetComponentInParent<PlayerHealthController>() != null) return true;
            if (resumeState == ZombieBehaviorState.WalkToHangar && col.GetComponentInParent<ShadeZoneBuilding>() != null) return true;
            return false;
        }

        private bool FindForwardObstacle(Vector3 origin, Vector3 dir, float maxDist, out RaycastHit bestHit)
        {
            bestHit = default;
            RaycastHit[] hits = Physics.SphereCastAll(origin, 0.22f, dir, maxDist, ~0, QueryTriggerInteraction.Ignore);
            float bestDist = float.MaxValue;
            bool found = false;
            for (int i = 0; i < hits.Length; i++)
            {
                RaycastHit h = hits[i];
                if (h.collider == null || h.collider.isTrigger) continue;
                if (h.collider.transform.root == transform.root) continue;
                if (h.collider.GetComponentInParent<PlayerHealthController>() != null) continue;
                if (h.distance < bestDist)
                {
                    bestDist = h.distance;
                    bestHit = h;
                    found = true;
                }
            }
            return found;
        }

        private bool TryFindSurfacePoint(Vector3 probeTop, float maxDist, out RaycastHit bestHit)
        {
            bestHit = default;
            RaycastHit[] hits = Physics.RaycastAll(probeTop, Vector3.down, maxDist, ~0, QueryTriggerInteraction.Ignore);
            float bestY = float.MinValue;
            bool found = false;
            for (int i = 0; i < hits.Length; i++)
            {
                RaycastHit h = hits[i];
                if (h.collider == null || h.collider.isTrigger) continue;
                if (h.collider.transform.root == transform.root) continue;
                if (h.collider.GetComponentInParent<PlayerHealthController>() != null) continue;
                if (h.point.y > bestY)
                {
                    bestY = h.point.y;
                    bestHit = h;
                    found = true;
                }
            }
            return found;
        }

        private bool TryFindGroundBelow(Vector3 probeTop, float maxExtraBelow, out float groundY)
        {
            groundY = transform.position.y;
            float maxDist = (probeTop.y - transform.position.y) + maxExtraBelow;
            if (TryFindSurfacePoint(probeTop, maxDist, out RaycastHit hit))
            {
                groundY = hit.point.y;
                return true;
            }
            return false;
        }

        private void BeginClimb(Vector3 wallHitPoint, Vector3 topLedgePoint, Vector3 faceDir)
        {
            if (_agent != null && _agent.enabled) _agent.enabled = false;
            _pendingStrikeTimer = -1f;

            Vector3 latch = new Vector3(wallHitPoint.x, transform.position.y, wallHitPoint.z) - faceDir * 0.42f;
            float climbStopY = Mathf.Max(latch.y + 0.35f, topLedgePoint.y - 0.62f);

            _traversalStartPos = latch;
            _traversalEndPos = new Vector3(latch.x, climbStopY, latch.z);
            _climbLedgePos = topLedgePoint;
            _traversalFacingRot = Quaternion.LookRotation(faceDir, Vector3.up);
            _traversalElapsed = 0f;
            _traversalDuration = Mathf.Max(0.35f, (climbStopY - latch.y) / 2.25f);

            transform.position = _traversalStartPos;
            transform.rotation = _traversalFacingRot;
            SetStateAuthoritative(ZombieBehaviorState.Climbing);
            PlayVoiceVariant(_climbClips, _groanClip, 0.78f, 0.94f, 1.10f);
        }

        private void BeginVault(Vector3 endPos, float peakY, Vector3 faceDir, float duration)
        {
            if (_agent != null && _agent.enabled) _agent.enabled = false;
            _pendingStrikeTimer = -1f;

            _traversalStartPos = transform.position;
            _traversalEndPos = endPos;
            _vaultPeakY = peakY;
            _traversalFacingRot = Quaternion.LookRotation(faceDir, Vector3.up);
            _traversalElapsed = 0f;
            _traversalDuration = Mathf.Max(0.35f, duration);

            SetStateAuthoritative(ZombieBehaviorState.Vaulting);
            PlayVoiceVariant(_vaultClips, _attackClip, 0.78f, 0.95f, 1.12f);
        }

        private void TickClimbing(float dt)
        {
            _traversalElapsed += dt;
            float u = Mathf.Clamp01(_traversalElapsed / Mathf.Max(0.15f, _traversalDuration));
            transform.position = Vector3.Lerp(_traversalStartPos, _traversalEndPos, u);
            transform.rotation = Quaternion.Slerp(transform.rotation, _traversalFacingRot, Mathf.Clamp01(dt * 18f));

            if (u >= 1.0f)
            {
                Vector3 faceDir = _traversalFacingRot * Vector3.forward;
                BeginVault(_climbLedgePos, _climbLedgePos.y + 0.14f, faceDir, 0.52f);
            }
        }

        private void TickVaulting(float dt)
        {
            _traversalElapsed += dt;
            float u = Mathf.Clamp01(_traversalElapsed / Mathf.Max(0.20f, _traversalDuration));

            Vector3 horiz = Vector3.Lerp(_traversalStartPos, _traversalEndPos, u);
            const float apexU = 0.42f;
            float y;
            if (u <= apexU)
            {
                float k = u / apexU;
                float ease = 1f - (1f - k) * (1f - k);
                y = Mathf.Lerp(_traversalStartPos.y, _vaultPeakY, ease);
            }
            else
            {
                float k = (u - apexU) / (1f - apexU);
                float ease = k * k;
                y = Mathf.Lerp(_vaultPeakY, _traversalEndPos.y, ease);
            }

            transform.position = new Vector3(horiz.x, y, horiz.z);
            transform.rotation = Quaternion.Slerp(transform.rotation, _traversalFacingRot, Mathf.Clamp01(dt * 16f));

            if (u >= 1.0f)
            {
                FinishTraversal();
            }
        }

        private void FinishTraversal()
        {
            transform.position = _traversalEndPos;
            _traversalCooldown = 0.45f;
            _verticalVelocity = 0f;

            if (_agent != null)
            {
                if (NavMesh.SamplePosition(_traversalEndPos, out NavMeshHit navHit, 0.85f, NavMesh.AllAreas) &&
                    Mathf.Abs(navHit.position.y - _traversalEndPos.y) < 0.65f)
                {
                    _agent.enabled = true;
                    _agent.Warp(navHit.position);
                }
                else
                {
                    // Standing atop an un-baked elevated prop/platform -> keep off-mesh pursuit active!
                    _agent.enabled = false;
                }
            }

            SetStateAuthoritative(_resumeStateAfterTraversal);
        }

        /// <summary>
        /// Triggered when a hiding player fails the breath-control skill check 3x (loud panicked breathing):
        /// Zombie drops onto all fours, scrambles underneath the table, drags the player out, and alerts all nearby zombies!
        /// </summary>
        public void TriggerAllFoursUnderTableDragAuthoritative(PlayerHealthController victim, PveHideableTable table)
        {
            if (victim == null || !victim.IsAlive || CurrentState == ZombieBehaviorState.Dead) return;
            if (IsSpawned && !IsServer)
            {
                TriggerAllFoursUnderTableDragServerRpc(victim.OwnerClientId);
                return;
            }
            BeginCrawlUnderTableInternal(victim, table);
        }

        [Rpc(SendTo.Server, InvokePermission = RpcInvokePermission.Everyone)]
        private void TriggerAllFoursUnderTableDragServerRpc(ulong victimClientId)
        {
            PlayerHealthController victim = FindPlayerByClientId(victimClientId);
            if (victim == null || !victim.IsAlive || CurrentState == ZombieBehaviorState.Dead) return;
            PveHideableTable table = PveHideableTable.FindTableOccupiedBy(victim)
                ?? PveHideableTable.FindNearestAvailableTable(victim.transform.position, 3.5f, victim);
            BeginCrawlUnderTableInternal(victim, table);
        }

        private void BeginCrawlUnderTableInternal(PlayerHealthController victim, PveHideableTable table)
        {
            _detectingTarget = null;
            _detectionGraceTimer = 0f;
            _chaseTarget = victim;
            _dragVictim = victim;
            _dragTableTarget = table;
            _hasDoneAlertScream = true;

            if (_agent != null && _agent.enabled)
            {
                if (_agent.isOnNavMesh) _agent.isStopped = true;
                _agent.enabled = false;
            }

            PlayVoiceVariant(_screamClips, _screamClip, 0.96f, 0.90f, 1.06f);
            SetStateAuthoritative(ZombieBehaviorState.CrawlUnderTable);
        }

        private void TickCrawlUnderTable(float dt)
        {
            if (_dragVictim == null || !_dragVictim.IsAlive)
            {
                FinishUnderTableSequenceAndChase(null);
                return;
            }

            Vector3 targetPos = _dragTableTarget != null ? _dragTableTarget.WorldHidePosition : _dragVictim.transform.position;
            targetPos.y = transform.position.y;
            Vector3 toTarget = targetPos - transform.position;
            float dist = toTarget.magnitude;

            if (dist > 0.85f)
            {
                Vector3 dir = toTarget / Mathf.Max(0.001f, dist);
                RotateToward(targetPos, dt, 18f);
                transform.position += dir * (6.25f * dt);
                return;
            }

            // Reached the hiding player underneath the table -> Begin Drag-Out & alert all nearby zombies!
            _dragElapsed = 0f;
            _dragZombieStartPos = transform.position;
            Vector3 pullDir = _dragTableTarget != null ? _dragTableTarget.WorldExitForward : -transform.forward;
            pullDir.y = 0f;
            if (pullDir.sqrMagnitude < 0.01f) pullDir = Vector3.forward;
            pullDir.Normalize();
            _dragZombieEndPos = (_dragTableTarget != null ? _dragTableTarget.WorldDragOutPosition : transform.position + pullDir * 2.2f) + pullDir * 0.85f;
            _dragZombieEndPos.y = transform.position.y;

            // Force-drag the victim out from under the table on host & owner client
            var hideCtrl = _dragVictim.GetComponent<PveTableHideController>();
            hideCtrl?.BeginForcedDragOut(_dragTableTarget, 1.15f);
            if (IsSpawned)
            {
                NotifyVictimDragOutClientRpc(_dragVictim.OwnerClientId, 1.15f);
            }

            // Alert ALL nearby zombies within 48m to chase this victim endlessly!
            AlertAllNearbyZombiesToVictim(_dragVictim, 48.0f);

            PlayVoiceVariant(_screamClips, _screamClip, 1.0f, 0.88f, 1.04f);
            SetStateAuthoritative(ZombieBehaviorState.DragPlayerOut);
        }

        [Rpc(SendTo.Everyone)]
        private void NotifyVictimDragOutClientRpc(ulong victimClientId, float duration)
        {
            var victim = FindPlayerByClientId(victimClientId);
            if (victim == null) return;
            var hideCtrl = victim.GetComponent<PveTableHideController>();
            if (hideCtrl != null && !hideCtrl.IsBeingDraggedOut)
            {
                hideCtrl.BeginForcedDragOut(hideCtrl.ActiveTable, duration);
            }
        }

        private void TickDragPlayerOut(float dt)
        {
            _dragElapsed += dt;
            float u = Mathf.Clamp01(_dragElapsed / 1.15f);
            float ease = Mathf.SmoothStep(0f, 1f, u);
            transform.position = Vector3.Lerp(_dragZombieStartPos, _dragZombieEndPos, ease);
            if (_dragVictim != null)
            {
                RotateToward(_dragVictim.transform.position, dt, 16f);
            }

            if (u >= 1f)
            {
                PlayerHealthController v = _dragVictim;
                FinishUnderTableSequenceAndChase(v);
            }
        }

        private void FinishUnderTableSequenceAndChase(PlayerHealthController victim)
        {
            _dragVictim = null;
            _dragTableTarget = null;
            if (_agent != null && !_agent.enabled)
            {
                _agent.enabled = true;
                if (NavMesh.SamplePosition(transform.position, out NavMeshHit hit, 3.5f, NavMesh.AllAreas))
                {
                    _agent.Warp(hit.position);
                }
            }
            if (victim != null && victim.IsAlive)
            {
                _chaseTarget = victim;
                SetStateAuthoritative(ZombieBehaviorState.ChaseRun);
            }
            else
            {
                SetStateAuthoritative(ZombieBehaviorState.WalkToHangar);
            }
        }

        private void AlertAllNearbyZombiesToVictim(PlayerHealthController victim, float radius)
        {
            if (victim == null || !victim.IsAlive) return;
            float rSq = radius * radius;
            for (int i = 0; i < ActiveZombies.Count; i++)
            {
                var z = ActiveZombies[i];
                if (z == null || z == this || !z.IsAlive) continue;
                if ((z.transform.position - victim.transform.position).sqrMagnitude <= rSq)
                {
                    z.AlertAndChasePlayer(victim);
                }
            }
        }

        private void StopMoving()
        {
            if (_agent != null && _agent.enabled && _agent.isOnNavMesh)
            {
                _agent.isStopped = true;
                _agent.velocity = Vector3.zero;
            }
        }

        private void RotateToward(Vector3 worldTarget, float dt, float turnSpeed)
        {
            Vector3 dir = FlatPos(worldTarget) - FlatPos(transform.position);
            if (dir.sqrMagnitude < 0.0001f) return;
            Quaternion targetRot = Quaternion.LookRotation(dir.normalized, Vector3.up);
            transform.rotation = Quaternion.Slerp(transform.rotation, targetRot, Mathf.Clamp01(dt * turnSpeed));
        }

        private void SelectNearestIntactHangar()
        {
            _targetHangar = null;
            float bestSq = float.MaxValue;
            var shades = ShadeZoneBuilding.AllShades;
            for (int i = 0; i < shades.Count; i++)
            {
                ShadeZoneBuilding s = shades[i];
                if (s == null || s.IsDestroyed) continue;

                Vector3 attackPt = ComputeHangarPerimeterPoint(s);
                float sq = (attackPt - transform.position).sqrMagnitude;
                if (sq < bestSq)
                {
                    bestSq = sq;
                    _targetHangar = s;
                    _hangarAttackPoint = attackPt;
                }
            }
        }

        private Vector3 ComputeHangarPerimeterPoint(ShadeZoneBuilding hangar)
        {
            BoxCollider trig = hangar.GetComponentInChildren<BoxCollider>(true);
            Vector3 rawPt = trig != null ? trig.ClosestPoint(transform.position) : hangar.transform.position;
            rawPt.y = transform.position.y;
            if (NavMesh.SamplePosition(rawPt, out NavMeshHit hit, 5.0f, NavMesh.AllAreas))
            {
                return hit.position;
            }
            return rawPt;
        }

        private PlayerHealthController FindVisibleOrClosePlayer()
        {
            PlayerHealthController best = null;
            float bestDistSq = float.MaxValue;
            Vector3 eye = transform.position + Vector3.up * 1.55f;
            var players = PlayerHealthController.ActiveInstances;

            for (int i = 0; i < players.Count; i++)
            {
                PlayerHealthController p = players[i];
                if (p == null || !p.IsAlive) continue;

                // Hidden players underneath a PveHideableTable cannot be spotted by normal LOS (must fail breath minigame 3x)
                var hideCtrl = p.GetComponent<PveTableHideController>();
                if (hideCtrl != null && hideCtrl.IsHidingUnderTable) continue;

                Vector3 pEye = p.transform.position + Vector3.up * 1.45f;
                Vector3 toP = pEye - eye;
                float distSq = toP.sqrMagnitude;
                if (distSq > _sightRange * _sightRange) continue;

                bool inCloseRadius = distSq <= _closeAwarenessRange * _closeAwarenessRange;
                if (!inCloseRadius)
                {
                    float dot = Vector3.Dot(transform.forward, FlatPos(toP).normalized);
                    if (dot < 0.20f) continue; // ~156 deg forward sight cone
                }

                if (Physics.Linecast(eye, pEye, out RaycastHit hit, ~0, QueryTriggerInteraction.Ignore))
                {
                    if (hit.collider != null &&
                        hit.collider.transform.root != transform.root &&
                        hit.collider.transform.root != p.transform.root)
                    {
                        continue;
                    }
                }

                if (distSq < bestDistSq)
                {
                    bestDistSq = distSq;
                    best = p;
                }
            }
            return best;
        }

        private PlayerHealthController FindNearestLivingPlayer()
        {
            return FindClosestLivingPlayerToPoint(transform.position, float.MaxValue);
        }

        private static PlayerHealthController FindClosestLivingPlayerToPoint(Vector3 point, float maxRadius)
        {
            PlayerHealthController best = null;
            float bestSq = maxRadius >= float.MaxValue * 0.5f ? float.MaxValue : maxRadius * maxRadius;
            var players = PlayerHealthController.ActiveInstances;
            for (int i = 0; i < players.Count; i++)
            {
                PlayerHealthController p = players[i];
                if (p == null || !p.IsAlive) continue;

                // Hidden players underneath a PveHideableTable cannot be spotted by normal LOS (must fail breath minigame 3x)
                var hideCtrl = p.GetComponent<PveTableHideController>();
                if (hideCtrl != null && hideCtrl.IsHidingUnderTable) continue;
                float sq = (p.transform.position - point).sqrMagnitude;
                if (sq < bestSq)
                {
                    bestSq = sq;
                    best = p;
                }
            }
            return best;
        }

        public void ApplyDamageAuthoritative(float amount, bool isHeadshot, ulong attackerClientId, Vector3 hitPoint)
        {
            if (!IsAuthoritative || CurrentState == ZombieBehaviorState.Dead || amount <= 0f) return;

            float nextHp = Mathf.Max(0f, CurrentHealth - amount);
            _localHealth = nextHp;
            if (IsSpawned && IsServer) NetworkHealth.Value = nextHp;

            // Getting shot immediately aggros onto the shooter if not grabbing!
            if (nextHp > 0f)
            {
                if (_painSfxCooldown <= 0f)
                {
                    _painSfxCooldown = 0.28f;
                    PlayVoiceVariant(_painClips, _attackClip, isHeadshot ? 0.88f : 0.72f, 0.92f, 1.08f);
                    if (IsSpawned) PlayPainAudioClientRpc(isHeadshot);
                }

                var shooter = FindPlayerByClientId(attackerClientId);
                if (shooter != null && _grabbedTarget == null)
                {
                    AlertAndChasePlayer(shooter);
                }
                return;
            }

            DieAuthoritative();
        }

        [Rpc(SendTo.NotServer, Delivery = RpcDelivery.Unreliable)]
        private void PlayPainAudioClientRpc(bool isHeadshot)
        {
            PlayVoiceVariant(_painClips, _attackClip, isHeadshot ? 0.88f : 0.72f, 0.92f, 1.08f);
        }

        private static PlayerHealthController FindPlayerByClientId(ulong clientId)
        {
            var players = PlayerHealthController.ActiveInstances;
            for (int i = 0; i < players.Count; i++)
            {
                if (players[i] != null && players[i].IsAlive && (!players[i].IsSpawned || players[i].OwnerClientId == clientId))
                {
                    return players[i];
                }
            }
            return null;
        }

        private void DieAuthoritative()
        {
            if (CurrentState == ZombieBehaviorState.Dead) return;

            if (_grabbedTarget != null)
            {
                _grabbedTarget.OnZombieGrabBroken -= HandleTargetGrabBroken;
                _grabbedTarget.EndZombieGrabAuthoritative(grantImmunity: true);
                _grabbedTarget = null;
            }

            _pendingStrikeTimer = -1f;
            SetStateAuthoritative(ZombieBehaviorState.Dead);
            StopMoving();
            if (_agent != null) _agent.enabled = false;

            if (_colliders != null)
            {
                for (int i = 0; i < _colliders.Length; i++)
                {
                    if (_colliders[i] != null) _colliders[i].enabled = false;
                }
            }

            PlayVoiceVariant(_deathClips, _deathClip, 0.95f, 0.92f, 1.06f);
            if (IsSpawned) PlayDeathAudioClientRpc();

            PveZombieDirector.Instance?.NotifyZombieKilledServer();
            StartCoroutine(DespawnAfterDeathRoutine());
        }

        [Rpc(SendTo.NotServer, Delivery = RpcDelivery.Unreliable)]
        private void PlayDeathAudioClientRpc()
        {
            PlayVoiceVariant(_deathClips, _deathClip, 0.95f, 0.92f, 1.06f);
        }

        private System.Collections.IEnumerator DespawnAfterDeathRoutine()
        {
            yield return new WaitForSeconds(3.5f);
            if (IsSpawned && NetworkObject != null && NetworkObject.IsSpawned)
            {
                NetworkObject.Despawn(true);
            }
            else if (this != null && gameObject != null)
            {
                Destroy(gameObject);
            }
        }

        private void SetStateAuthoritative(ZombieBehaviorState state)
        {
            _localState = state;
            if (IsSpawned && IsServer) NetworkBehaviorState.Value = (byte)state;
            ApplyBaseAnimationForState(state, immediate: false);
        }

        private void TriggerUpperBodySwing()
        {
            _localSwingSeq++;
            if (IsSpawned && IsServer) NetworkUpperBodySwingSeq.Value = _localSwingSeq;
            PlayUpperBodyAttackClip();
        }

        private void ApplyBaseAnimationForState(ZombieBehaviorState state, bool immediate)
        {
            if (_animator == null || _lastAnimatedBaseState == state) return;
            _lastAnimatedBaseState = state;

            bool deathSprintActive = Scorched.Survival.ScorchedMatchModifierManager.IsModifierActive(Scorched.Survival.MatchModifierId.Death);
            string stateName = state switch
            {
                ZombieBehaviorState.WalkToHangar => deathSprintActive ? AnimStateFastRun : AnimStateWalk,
                ZombieBehaviorState.AttackHangar => AnimStateAttack,
                ZombieBehaviorState.ScreamAlert => AnimStateScream,
                ZombieBehaviorState.ChaseRun => AnimStateFastRun,
                ZombieBehaviorState.GrabbingPlayer => AnimStateGrab,
                ZombieBehaviorState.Climbing => AnimStateClimb,
                ZombieBehaviorState.Vaulting => AnimStateVault,
                ZombieBehaviorState.CrawlUnderTable => AnimStateCrawlAllFours,
                ZombieBehaviorState.DragPlayerOut => AnimStateDragOut,
                ZombieBehaviorState.Dead => AnimStateDeath,
                _ => AnimStateIdle
            };

            if (state == ZombieBehaviorState.Dead ||
                state == ZombieBehaviorState.GrabbingPlayer ||
                state == ZombieBehaviorState.Climbing ||
                state == ZombieBehaviorState.Vaulting ||
                state == ZombieBehaviorState.Idle)
            {
                _upperBodyActiveRemaining = 0f;
                _upperBodyLayerWeight = 0f;
                if (_animator.layerCount > 1) _animator.SetLayerWeight(1, 0f);
            }

            float fade = immediate ? 0f : 0.12f;
            _animator.CrossFadeInFixedTime(stateName, fade, 0, 0f);

            // Trigger state-entry vocal cues cleanly on clients & host (excluding initial spawn idle/walk)
            if (!immediate && !IsAuthoritative)
            {
                if (state == ZombieBehaviorState.Climbing)
                    PlayVoiceVariant(_climbClips, _groanClip, 0.78f, 0.94f, 1.10f);
                else if (state == ZombieBehaviorState.Vaulting)
                    PlayVoiceVariant(_vaultClips, _attackClip, 0.78f, 0.95f, 1.12f);
                else if (state == ZombieBehaviorState.GrabbingPlayer)
                    PlayVoiceVariant(_grabClips, _attackClip, 0.85f, 0.90f, 1.08f);
            }
            else if (!immediate && state == ZombieBehaviorState.GrabbingPlayer)
            {
                PlayVoiceVariant(_grabClips, _attackClip, 0.85f, 0.90f, 1.08f);
            }
        }

        private void PlayUpperBodyAttackClip()
        {
            if (_animator == null) return;
            if (_animator.layerCount > 1)
            {
                // Layer 1 UpperBody runs Zombie Attack simultaneously while Layer 0 Fast Run keeps legs sprinting (WWZ / L4D2 feel!)
                _upperBodyActiveRemaining = 0.85f;
                _animator.CrossFadeInFixedTime(AnimStateAttack, 0.08f, 1, 0.14f);
            }
            else if (CurrentState == ZombieBehaviorState.AttackHangar || CurrentState == ZombieBehaviorState.ChaseRun)
            {
                _animator.CrossFadeInFixedTime(AnimStateAttack, 0.08f, 0, 0.14f);
            }
            if (!IsAuthoritative)
            {
                PlayVoiceVariant(_attackClips, _attackClip, 0.82f, 0.92f, 1.08f);
            }
        }

        private void TickAnimationBlending(float dt)
        {
            if (_animator == null) return;

            // Measure horizontal ground speed to lock animation playback speed to exact foot-stance velocity (zero ground sliding!)
            Vector3 currPos = transform.position;
            Vector3 rawDelta = FlatPos(currPos) - FlatPos(_prevAnimWorldPos);
            _prevAnimWorldPos = currPos;
            float instSpeed = (IsAuthoritative && _agent != null && _agent.enabled && _agent.isOnNavMesh)
                ? FlatPos(_agent.velocity).magnitude
                : (rawDelta.magnitude / Mathf.Max(0.001f, dt));
            _smoothedHorizSpeed = Mathf.Lerp(_smoothedHorizSpeed, instSpeed, Mathf.Clamp01(dt * 12f));

            ZombieBehaviorState state = CurrentState;
            bool deathSprintActive = Scorched.Survival.ScorchedMatchModifierManager.IsModifierActive(Scorched.Survival.MatchModifierId.Death);
            if (state == ZombieBehaviorState.WalkToHangar && !deathSprintActive)
            {
                float targetAnimSpeed = _smoothedHorizSpeed > 0.05f
                    ? Mathf.Clamp(_smoothedHorizSpeed / AnimNaturalWalkSpeed, 0.35f, 2.75f)
                    : 1.0f;
                _animator.speed = targetAnimSpeed;
            }
            else if (state == ZombieBehaviorState.ChaseRun || (state == ZombieBehaviorState.WalkToHangar && deathSprintActive))
            {
                float targetAnimSpeed = _smoothedHorizSpeed > 0.10f
                    ? Mathf.Clamp(_smoothedHorizSpeed / AnimNaturalRunSpeed, 0.55f, 1.35f)
                    : 1.0f;
                _animator.speed = targetAnimSpeed;
            }
            else if (state == ZombieBehaviorState.Climbing)
            {
                _animator.speed = 1.25f;
            }
            else if (state == ZombieBehaviorState.Vaulting)
            {
                _animator.speed = 1.0f;
            }
            else
            {
                _animator.speed = 1.0f;
            }

            TickAnimationAudioCadence(state, dt);

            if (_animator.layerCount <= 1) return;

            if (_upperBodyActiveRemaining > 0f && state != ZombieBehaviorState.Dead && state != ZombieBehaviorState.GrabbingPlayer)
            {
                _upperBodyActiveRemaining -= dt;
                _upperBodyLayerWeight = Mathf.MoveTowards(_upperBodyLayerWeight, 1.0f, dt * 12f);
            }
            else
            {
                _upperBodyLayerWeight = Mathf.MoveTowards(_upperBodyLayerWeight, 0.0f, dt * 8f);
                if (_upperBodyLayerWeight <= 0.01f && _upperBodyLayerWeight > 0f)
                {
                    _animator.CrossFadeInFixedTime(AnimStateUpperEmpty, 0.05f, 1, 0f);
                }
            }
            _animator.SetLayerWeight(1, _upperBodyLayerWeight);
        }

        private void TickAnimationAudioCadence(ZombieBehaviorState state, float dt)
        {
            if (state == ZombieBehaviorState.Dead || state == ZombieBehaviorState.GrabbingPlayer) return;

            bool deathSprintActive = Scorched.Survival.ScorchedMatchModifierManager.IsModifierActive(Scorched.Survival.MatchModifierId.Death);
            if (state == ZombieBehaviorState.WalkToHangar && !deathSprintActive && _smoothedHorizSpeed > 0.15f)
            {
                _footstepTimer -= dt;
                if (_footstepTimer <= 0f)
                {
                    // Two footsteps per scaled Walking cycle (4.033s / 2 / animSpeed)
                    _footstepTimer = Mathf.Clamp(2.016f / Mathf.Max(0.4f, _animator.speed), 0.35f, 1.4f);
                    PlayFoleyVariant(_walkStepClips, null, 0.24f, 0.90f, 1.10f);
                }
            }
            else if (state == ZombieBehaviorState.ChaseRun || (state == ZombieBehaviorState.WalkToHangar && deathSprintActive))
            {
                if (_smoothedHorizSpeed > 0.6f)
                {
                    _footstepTimer -= dt;
                    if (_footstepTimer <= 0f)
                    {
                        // Two rapid footfalls per Fast Run cycle (0.533s / 2 / animSpeed)
                        _footstepTimer = Mathf.Clamp(0.266f / Mathf.Max(0.6f, _animator.speed), 0.18f, 0.45f);
                        PlayFoleyVariant(_runStepClips, null, 0.36f, 0.92f, 1.12f);
                    }
                }

                _chaseSnarlTimer -= dt;
                if (_chaseSnarlTimer <= 0f)
                {
                    _chaseSnarlTimer = Random.Range(1.7f, 3.8f);
                    PlayVoiceVariant(_chaseClips, _groanClip, 0.72f, 0.92f, 1.12f);
                }
            }
            else if (state == ZombieBehaviorState.Climbing)
            {
                _footstepTimer -= dt;
                if (_footstepTimer <= 0f)
                {
                    _footstepTimer = 0.38f;
                    PlayFoleyVariant(_walkStepClips, null, 0.32f, 1.05f, 1.25f);
                }
            }
        }

        private void EnsureAudioSource()
        {
            if (_voiceAudioSource == null)
            {
                _voiceAudioSource = GetComponent<AudioSource>();
                if (_voiceAudioSource == null) _voiceAudioSource = gameObject.AddComponent<AudioSource>();
            }
            _voiceAudioSource.playOnAwake = false;
            _voiceAudioSource.spatialBlend = 1.0f;
            _voiceAudioSource.minDistance = 3.5f;
            _voiceAudioSource.maxDistance = 48.0f;
            _voiceAudioSource.rolloffMode = AudioRolloffMode.Linear;

            if (_foleyAudioSource == null)
            {
                var sources = GetComponents<AudioSource>();
                if (sources.Length > 1) _foleyAudioSource = sources[1];
                else _foleyAudioSource = gameObject.AddComponent<AudioSource>();
            }
            _foleyAudioSource.playOnAwake = false;
            _foleyAudioSource.spatialBlend = 1.0f;
            _foleyAudioSource.minDistance = 2.0f;
            _foleyAudioSource.maxDistance = 28.0f;
            _foleyAudioSource.rolloffMode = AudioRolloffMode.Linear;
        }

        private void EnsureAudioClips()
        {
            if (_screamClip == null)
            {
                if (s_fallbackScreamClip == null) s_fallbackScreamClip = BuildSynthZombieClip("ZombieScreamSynth", 0.72f, 440f, 780f, true);
                _screamClip = s_fallbackScreamClip;
            }
            if (_attackClip == null)
            {
                if (s_fallbackAttackClip == null) s_fallbackAttackClip = BuildSynthZombieClip("ZombieAttackSynth", 0.34f, 190f, 340f, true);
                _attackClip = s_fallbackAttackClip;
            }
            if (_groanClip == null)
            {
                if (s_fallbackGroanClip == null) s_fallbackGroanClip = BuildSynthZombieClip("ZombieGroanSynth", 0.65f, 95f, 145f, false);
                _groanClip = s_fallbackGroanClip;
            }
            if (_deathClip == null)
            {
                if (s_fallbackDeathClip == null) s_fallbackDeathClip = BuildSynthZombieClip("ZombieDeathSynth", 0.80f, 180f, 70f, false);
                _deathClip = s_fallbackDeathClip;
            }
        }

        private void PlayVoiceVariant(AudioClip[] pool, AudioClip fallback, float volume, float minPitch, float maxPitch)
        {
            AudioClip chosen = (pool != null && pool.Length > 0) ? pool[Random.Range(0, pool.Length)] : fallback;
            if (chosen == null) chosen = fallback;
            PlayVoiceOneShot(chosen, volume, Random.Range(minPitch, maxPitch));
        }

        private void PlayFoleyVariant(AudioClip[] pool, AudioClip fallback, float volume, float minPitch, float maxPitch)
        {
            AudioClip chosen = (pool != null && pool.Length > 0) ? pool[Random.Range(0, pool.Length)] : fallback;
            if (chosen == null || _foleyAudioSource == null) return;
            _foleyAudioSource.pitch = Random.Range(minPitch, maxPitch);
            _foleyAudioSource.PlayOneShot(chosen, volume);
        }

        private void PlayVoiceOneShot(AudioClip clip, float volume, float pitch)
        {
            if (_voiceAudioSource == null || clip == null) return;
            _voiceAudioSource.pitch = pitch;
            _voiceAudioSource.PlayOneShot(clip, volume);
        }

        private static AudioClip BuildSynthZombieClip(string clipName, float duration, float fStart, float fEnd, bool harshScreech)
        {
            const int sampleRate = 22050;
            int count = Mathf.Max(256, Mathf.RoundToInt(duration * sampleRate));
            float[] data = new float[count];
            float phase = 0f;
            uint rng = (uint)(clipName.GetHashCode() ^ 0x5A1B);

            for (int i = 0; i < count; i++)
            {
                float t = (float)i / count;
                float env = Mathf.Sin(t * Mathf.PI) * Mathf.Clamp01((1f - t) * 2.2f);
                float freq = Mathf.Lerp(fStart, fEnd, t) + Mathf.Sin(t * 42f) * (harshScreech ? 48f : 14f);
                phase += (2f * Mathf.PI * freq) / sampleRate;

                rng ^= rng << 13;
                rng ^= rng >> 17;
                rng ^= rng << 5;
                float noise = ((rng & 0xFFFF) / 32768f - 1f);

                float vocal = (float)System.Math.Tanh(Mathf.Sin(phase) * 2.6f + Mathf.Sin(phase * 1.98f) * 1.1f);
                data[i] = Mathf.Clamp((vocal * 0.55f + noise * (harshScreech ? 0.35f : 0.18f)) * env * 0.55f, -0.95f, 0.95f);
            }

            AudioClip clip = AudioClip.Create(clipName, count, 1, sampleRate, false);
            clip.SetData(data, 0);
            return clip;
        }

        private static Vector3 FlatPos(Vector3 v) => new Vector3(v.x, 0f, v.z);
    }
}
