using System.Collections.Generic;
using Unity.Netcode;
using UnityEngine;
using UnityEngine.InputSystem;
using Scorched.Inventory;
using Scorched.Player;
using Scorched.UI;
using Scorched.Weapons;

namespace Scorched.Combat
{
    /// <summary>
    /// Server-validated Survival Combat Knife melee controller.
    /// - Players spawn with the Combat Knife active by default until they craft/draw the AK-47.
    /// - Supports [V] / [1] weapon toggle once AK-47 is crafted.
    /// - Pure Light Attack (LMB / Mouse0): 5.0 Stamina, plays "Stabbing" via CrossFadeInFixedTime("Stabbing", 0.08f, 0, 0f).
    /// - Exact damage matrix: BodyPartType.Head = 10.0 dmg, All Other Body Parts = 5.0 dmg.
    /// </summary>
    [DisallowMultipleComponent]
    public class PlayerMeleeController : NetworkBehaviour
    {
        private const string StabbingStateName = "Stabbing";

        [Header("Stab Attack Settings")]
        [SerializeField] private float _stabStaminaCost = 5.0f;
        [SerializeField] private float _stabImpactTime = 0.28f;
        [SerializeField] private float _stabViewmodelDuration = 0.48f;
        [SerializeField] private float _stabFallbackDuration = 2.40f;

        [Header("Hit Sweep")]
        [SerializeField] private float _sweepRadius = 0.28f;
        [SerializeField] private float _sweepRange = 2.2f;

        private PlayerMovement _playerMovement;
        private PlayerHealthController _healthController;
        private NetworkWeaponController _weaponController;
        private PlayerHotbarController _hotbar;
        private FPSPerspectiveController _perspectiveController;
        private Animator _animator;

        private bool _manualKnifeSelected = false;
        private readonly NetworkVariable<bool> _netManualKnifeSelected = new NetworkVariable<bool>(
            false,
            NetworkVariableReadPermission.Everyone,
            NetworkVariableWritePermission.Owner);
        private bool _isStabbing = false;
        private bool _enteredStabAnimatorState = false;
        private bool _impactTriggered = false;
        private float _stabElapsed = 0f;

        public bool IsManualKnifeSelected => (IsSpawned && !IsOwner) ? _netManualKnifeSelected.Value : _manualKnifeSelected;
        public bool IsStabbing => _isStabbing;
        public bool IsSwinging => _isStabbing;
        public float StabElapsed => _stabElapsed;
        public float StabViewmodelDuration => _stabViewmodelDuration;
        public float StabProgress01 => _stabViewmodelDuration > 0.001f ? Mathf.Clamp01(_stabElapsed / _stabViewmodelDuration) : 0f;

        public bool IsKnifeActive
        {
            get
            {
                if (_healthController != null && !_healthController.IsAlive) return false;
                if (_hotbar != null && (!IsSpawned || IsOwner) && !_hotbar.IsWeaponSlotSelected) return false;
                if (_weaponController == null || !_weaponController.IsWeaponEquipped) return true;
                return IsManualKnifeSelected;
            }
        }

        public override void OnNetworkSpawn()
        {
            base.OnNetworkSpawn();
            _netManualKnifeSelected.OnValueChanged += HandleRemoteManualKnifeChanged;
            if (!IsOwner)
            {
                _manualKnifeSelected = _netManualKnifeSelected.Value;
                _perspectiveController?.RefreshWeaponEquippedState(_weaponController != null && _weaponController.IsWeaponDrawn);
            }
            else
            {
                _netManualKnifeSelected.Value = _manualKnifeSelected;
            }
        }

        public override void OnNetworkDespawn()
        {
            _netManualKnifeSelected.OnValueChanged -= HandleRemoteManualKnifeChanged;
            base.OnNetworkDespawn();
        }

        private void HandleRemoteManualKnifeChanged(bool prev, bool current)
        {
            if (IsOwner) return;
            _manualKnifeSelected = current;
            if (!current)
            {
                CancelActiveStab();
            }
            _perspectiveController?.RefreshWeaponEquippedState(_weaponController != null && _weaponController.IsWeaponDrawn);
        }

        private void Awake()
        {
            CacheComponents();
        }

        private void CacheComponents()
        {
            if (_playerMovement == null) _playerMovement = GetComponent<PlayerMovement>();
            if (_healthController == null) _healthController = GetComponent<PlayerHealthController>();
            if (_weaponController == null) _weaponController = GetComponent<NetworkWeaponController>();
            if (_hotbar == null) _hotbar = GetComponent<PlayerHotbarController>();
            if (_perspectiveController == null) _perspectiveController = GetComponent<FPSPerspectiveController>();
            if (_animator == null) _animator = GetComponentInChildren<Animator>();
        }

        public void SetManualKnifeSelected(bool selected)
        {
            if (_manualKnifeSelected == selected) return;
            _manualKnifeSelected = selected;
            if (IsSpawned && IsOwner && _netManualKnifeSelected.Value != selected)
            {
                _netManualKnifeSelected.Value = selected;
            }
            if (!selected)
            {
                CancelActiveStab();
            }
            _perspectiveController?.RefreshWeaponEquippedState(_weaponController != null && _weaponController.IsWeaponDrawn);
            _weaponController?.PushAmmoToHUD();
        }

        public void ToggleManualKnife()
        {
            if (_weaponController == null || !_weaponController.IsWeaponEquipped) return;
            SetManualKnifeSelected(!_manualKnifeSelected);
        }

        private void Update()
        {
            CacheComponents();
            float dt = Time.deltaTime;

            if (_isStabbing)
            {
                _stabElapsed += dt;

                // Perform hit detection at peak extension (~0.18s into the stab)
                if (!_impactTriggered && _stabElapsed >= _stabImpactTime)
                {
                    _impactTriggered = true;
                    if (!IsSpawned || IsOwner)
                    {
                        PerformMeleeHitCheck();
                    }
                }

                // Clear IsStabbing cleanly once "Stabbing" completes (normalizedTime >= 0.95f)
                if (HasStabFinished())
                {
                    if (!_impactTriggered && (!IsSpawned || IsOwner) && (_healthController == null || _healthController.IsAlive))
                    {
                        _impactTriggered = true;
                        PerformMeleeHitCheck();
                    }
                    CompleteStab();
                }
            }

            if (IsSpawned && !IsOwner) return;
            HandleOwnerInput();
        }

        private bool HasStabFinished()
        {
            if (_animator != null && _animator.isActiveAndEnabled && _animator.runtimeAnimatorController != null)
            {
                AnimatorStateInfo cur = _animator.GetCurrentAnimatorStateInfo(0);
                AnimatorStateInfo next = _animator.GetNextAnimatorStateInfo(0);
                bool inTrans = _animator.IsInTransition(0);

                if (cur.IsName(StabbingStateName))
                {
                    _enteredStabAnimatorState = true;
                    if (!inTrans && cur.normalizedTime >= 0.95f)
                    {
                        return true;
                    }
                    return false;
                }

                if (inTrans && next.IsName(StabbingStateName))
                {
                    return false;
                }

                // If we already entered Stabbing and transitioned out naturally
                if (_enteredStabAnimatorState)
                {
                    return true;
                }
            }

            return _stabElapsed >= _stabFallbackDuration;
        }

        private void CompleteStab()
        {
            _isStabbing = false;
            _enteredStabAnimatorState = false;
            _stabElapsed = 0f;
            if (_playerMovement != null)
            {
                _playerMovement.IsMeleeSwinging = false;
                _playerMovement.ClearAnimationHashCache();
            }
        }

        private void CancelActiveStab()
        {
            CompleteStab();
        }

        private void HandleOwnerInput()
        {
            if (_healthController != null && !_healthController.IsAlive) return;
            if (Scorched.UI.MainMenuUIManager.IsMenuOpen) return;
            if (ScorchedInputGates.IsGameplayBlocked) return;

            var kb = Keyboard.current;
            var mouse = Mouse.current;

            // Toggle between AK-47 and Combat Knife once AK-47 is crafted (rebindable via ScorchedSettingsManager)
            if (kb != null && Scorched.Settings.ScorchedSettingsManager.WasActionPressedThisFrame(kb, Scorched.Settings.ScorchedKeyAction.Melee) && _weaponController != null && _weaponController.IsWeaponEquipped)
            {
                if (_hotbar != null && !_hotbar.IsWeaponSlotSelected)
                {
                    _hotbar.SelectSlot(HotbarSlotType.Weapon);
                }
                else
                {
                    ToggleManualKnife();
                }
                return;
            }

            if (!IsKnifeActive || mouse == null) return;

            // Match combat lockout check
            if (NetworkMatchManager.Instance != null && !NetworkMatchManager.Instance.IsCombatActive) return;

            if (mouse.leftButton.wasPressedThisFrame)
            {
                TryStartStab();
            }
        }

        public bool TryStartStab()
        {
            if (_isStabbing) return false;
            if (!IsKnifeActive) return false;

            if (_playerMovement != null && !_playerMovement.TryConsumeStamina(_stabStaminaCost))
            {
                return false;
            }

            ApplyStabLocal();
            if (IsSpawned)
            {
                BroadcastStabServerRpc();
            }
            return true;
        }

        private void ApplyStabLocal()
        {
            _isStabbing = true;
            _enteredStabAnimatorState = false;
            _impactTriggered = false;
            _stabElapsed = 0f;

            if (_playerMovement != null)
            {
                _playerMovement.IsMeleeSwinging = true;
            }

            if (_animator != null)
            {
                if (_animator.layerCount > 1)
                {
                    _animator.SetLayerWeight(1, 0f);
                }
                _animator.CrossFadeInFixedTime(StabbingStateName, 0.08f, 0, 0f);
            }
        }

        [Rpc(SendTo.Server)]
        private void BroadcastStabServerRpc()
        {
            BroadcastStabClientRpc();
        }

        [Rpc(SendTo.Everyone)]
        private void BroadcastStabClientRpc()
        {
            if (IsOwner) return;
            ApplyStabLocal();
        }

        private struct MeleeTargetMatch
        {
            public bool IsHeadshot;
            public float BestAimScore;
        }

        private void PerformMeleeHitCheck()
        {
            Transform originTf = (_playerMovement != null && _playerMovement.CameraTransform != null)
                ? _playerMovement.CameraTransform
                : (Camera.main != null ? Camera.main.transform : transform);
            Vector3 origin = originTf.position;
            Vector3 forward = originTf.forward;

            float radius = Mathf.Max(_sweepRadius, 0.32f);
            float range = Mathf.Max(_sweepRange, 2.25f);

            // IMPORTANT: All anatomical BodyPartHitbox colliders are Triggers (isTrigger = true), and remote players
            // have CharacterController disabled! Must use QueryTriggerInteraction.Collide + OverlapSphere point-blank fallback.
            Collider[] pointBlankCols = Physics.OverlapSphere(origin + forward * 0.45f, radius + 0.12f, ~0, QueryTriggerInteraction.Collide);
            RaycastHit[] sweepHits = Physics.SphereCastAll(origin, radius, forward, range, ~0, QueryTriggerInteraction.Collide);

            // At most 1 hit per enemy player or non-player damageable (e.g. PVE Zombie) per stab
            var hitPlayers = new Dictionary<PlayerHealthController, MeleeTargetMatch>();
            var hitDamageables = new Dictionary<Transform, (IDamageable dmg, bool isHeadshot, Vector3 hitPoint, float bestAim)>();

            if (pointBlankCols != null)
            {
                for (int i = 0; i < pointBlankCols.Length; i++)
                {
                    EvaluateMeleeCandidateCollider(pointBlankCols[i], origin, forward, hitPlayers, hitDamageables);
                }
            }

            if (sweepHits != null)
            {
                for (int i = 0; i < sweepHits.Length; i++)
                {
                    EvaluateMeleeCandidateCollider(sweepHits[i].collider, origin, forward, hitPlayers, hitDamageables);
                }
            }

            foreach (var kv in hitPlayers)
            {
                PlayerHealthController target = kv.Key;
                bool isHeadshot = kv.Value.IsHeadshot;

                ScorchedHUDController.Instance?.ShowMeleeHitMarker(isHeadshot);

                if (IsSpawned)
                {
                    if (target.NetworkObject != null)
                    {
                        ApplyMeleeDamageServerRpc(target.NetworkObject, isHeadshot);
                    }
                }
                else
                {
                    float dmg = GetExactStabDamage(isHeadshot);
                    target.TakeExactDamage(dmg, OwnerClientId);
                }
            }

            foreach (var kv in hitDamageables)
            {
                bool isHeadshot = kv.Value.isHeadshot;
                ScorchedHUDController.Instance?.ShowMeleeHitMarker(isHeadshot);

                if (IsSpawned)
                {
                    var netObj = kv.Key.GetComponent<NetworkObject>();
                    if (netObj == null) netObj = kv.Key.GetComponentInParent<NetworkObject>();
                    if (netObj != null)
                    {
                        ApplyNonPlayerMeleeDamageServerRpc(netObj, isHeadshot, kv.Value.hitPoint);
                    }
                }
                else
                {
                    kv.Value.dmg.ApplyCombatHit(isHeadshot ? 65.0f : 40.0f, 0f, OwnerClientId, kv.Value.hitPoint);
                }
            }
        }

        private void EvaluateMeleeCandidateCollider(
            Collider col,
            Vector3 rayOrigin,
            Vector3 rayForward,
            Dictionary<PlayerHealthController, MeleeTargetMatch> hitPlayers,
            Dictionary<Transform, (IDamageable dmg, bool isHeadshot, Vector3 hitPoint, float bestAim)> hitDamageables)
        {
            if (col == null) return;
            if (col.transform.root == transform.root) return;

            var hitbox = col.GetComponent<BodyPartHitbox>() ?? col.GetComponentInParent<BodyPartHitbox>();
            var targetHealth = hitbox != null && hitbox.OwnerHealthController != null
                ? hitbox.OwnerHealthController
                : col.GetComponentInParent<PlayerHealthController>();

            if (targetHealth == null)
            {
                var nonPlayerDmg = col.GetComponent<IDamageable>() ?? col.GetComponentInParent<IDamageable>();
                if (nonPlayerDmg == null) return;

                Transform rootT = col.transform.root;
                Vector3 hitPt = col.bounds.center;
                Vector3 d = hitPt - rayOrigin;
                float along = Mathf.Max(0f, Vector3.Dot(d, rayForward));
                float aim = Vector3.Distance(hitPt, rayOrigin + rayForward * along);
                bool head = col.name.IndexOf("Head", System.StringComparison.OrdinalIgnoreCase) >= 0;

                if (!hitDamageables.TryGetValue(rootT, out var prev) || aim < prev.bestAim)
                {
                    hitDamageables[rootT] = (nonPlayerDmg, head, hitPt, aim);
                }
                return;
            }

            if (targetHealth == _healthController) return;
            if (targetHealth.IsDead) return;

            // Block stabbing through solid geometry (ignoring triggers like ShadeZoneBuilding and either player's root)
            Vector3 targetPoint = col.bounds.center;
            Vector3 delta = targetPoint - rayOrigin;
            float dist = delta.magnitude;
            if (dist > 0.05f && Physics.Raycast(rayOrigin, delta / dist, out RaycastHit blockHit, dist, ~0, QueryTriggerInteraction.Ignore))
            {
                if (blockHit.collider != null &&
                    blockHit.collider.transform.root != transform.root &&
                    blockHit.collider.transform.root != targetHealth.transform.root)
                {
                    return;
                }
            }

            // Perpendicular distance from collider center to crosshair ray determines closest aimed body part
            float alongRay = Mathf.Max(0f, Vector3.Dot(delta, rayForward));
            Vector3 closestOnRay = rayOrigin + rayForward * alongRay;
            float aimScore = Vector3.Distance(targetPoint, closestOnRay);

            bool isHead = hitbox != null && hitbox.BodyPart == BodyPartType.Head;
            if (hitPlayers.TryGetValue(targetHealth, out MeleeTargetMatch existing))
            {
                if (aimScore < existing.BestAimScore)
                {
                    hitPlayers[targetHealth] = new MeleeTargetMatch
                    {
                        IsHeadshot = isHead,
                        BestAimScore = aimScore
                    };
                }
            }
            else
            {
                hitPlayers.Add(targetHealth, new MeleeTargetMatch
                {
                    IsHeadshot = isHead,
                    BestAimScore = aimScore
                });
            }
        }

        public static float GetExactStabDamage(bool isHeadshot)
        {
            return isHeadshot ? 10.0f : 5.0f;
        }

        [Rpc(SendTo.Server)]
        private void ApplyMeleeDamageServerRpc(NetworkObjectReference targetRef, bool isHeadshot)
        {
            if (!targetRef.TryGet(out NetworkObject targetNetObj)) return;
            var targetHealth = targetNetObj.GetComponent<PlayerHealthController>();
            if (targetHealth == null || targetHealth == _healthController) return;

            float dist = Vector3.Distance(transform.position, targetHealth.transform.position);
            if (dist > 5.0f) return;

            float exactDmg = GetExactStabDamage(isHeadshot);
            targetHealth.TakeExactDamage(exactDmg, OwnerClientId);
        }

        [Rpc(SendTo.Server)]
        private void ApplyNonPlayerMeleeDamageServerRpc(NetworkObjectReference targetRef, bool isHeadshot, Vector3 hitPoint)
        {
            if (!targetRef.TryGet(out NetworkObject targetNetObj)) return;
            if (Vector3.Distance(transform.position, targetNetObj.transform.position) > 5.5f) return;

            var dmgTarget = targetNetObj.GetComponentInChildren<IDamageable>(true);
            if (dmgTarget != null)
            {
                dmgTarget.ApplyCombatHit(isHeadshot ? 65.0f : 40.0f, 0f, OwnerClientId, hitPoint);
            }
        }
    }
}
