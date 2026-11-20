using System;
using System.Collections.Generic;
using Unity.Collections;
using Unity.Netcode;
using UnityEngine;
using Scorched.Survival;

namespace Scorched.Inventory
{
    public enum LootContainerType : byte
    {
        InsideChest = 0,
        OutsideChest = 1,
        DropSupplyBox = 2,
        DeathBag = 3
    }

    public enum LootDistrictType : byte
    {
        Administrative = 0,
        WaterManufacturing = 1,
        FoodManufacturing = 2,
        Storage = 3,
        SupplyDrop = 4
    }

    [Serializable]
    public struct ContainerLootEntry
    {
        public string EntryGuid;
        public ItemId Id;
        public int Count;
    }

    /// <summary>
    /// Networked scavengeable loot container (`Inside_Chest`, `outside_Chest`, `Drop Supply Box`).
    /// Press E within 3.5m to open the container loot window (server-rolled loot replicated to clients).
    /// Supports right-clicking individual items to take them, Loot All, and sky-drop descent.
    /// </summary>
    [DisallowMultipleComponent]
    public class LootContainerInteractable : NetworkBehaviour
    {
        [Header("Container Configuration")]
        [SerializeField] private LootContainerType _containerType = LootContainerType.InsideChest;
        [SerializeField] private LootDistrictType _districtType = LootDistrictType.Storage;
        [SerializeField] private float _scavengeHoldDuration = 0f;
        [SerializeField] private bool _matchLootEnabled = true;

        [Header("Multi-Material Loot Highlight Overlay")]
        [SerializeField] private Material _highlightOverlayMaterial;

        [Header("Sky Drop Descent (DropSupplyBox Only)")]
        [SerializeField] private bool _startsDescending = false;
        [SerializeField] private float _descentSpeed = 8.0f;
        [SerializeField] private float _targetGroundY = 0f;
        public float TargetGroundY => _targetGroundY;

        public const float CONTAINER_COOLDOWN_SECONDS = 30.0f;

        public readonly NetworkVariable<bool> NetworkIsOpened = new NetworkVariable<bool>(
            false,
            NetworkVariableReadPermission.Everyone,
            NetworkVariableWritePermission.Server);

        public readonly NetworkVariable<bool> IsOnCooldown = new NetworkVariable<bool>(
            false,
            NetworkVariableReadPermission.Everyone,
            NetworkVariableWritePermission.Server);

        public readonly NetworkVariable<float> CooldownSecondsRemaining = new NetworkVariable<float>(
            0f,
            NetworkVariableReadPermission.Everyone,
            NetworkVariableWritePermission.Server);

        public readonly NetworkVariable<bool> NetworkHasLanded = new NetworkVariable<bool>(
            true,
            NetworkVariableReadPermission.Everyone,
            NetworkVariableWritePermission.Server);

        public readonly NetworkVariable<bool> NetworkLootRolled = new NetworkVariable<bool>(
            false,
            NetworkVariableReadPermission.Everyone,
            NetworkVariableWritePermission.Server);

        public readonly NetworkVariable<bool> NetworkMatchLootEnabled = new NetworkVariable<bool>(
            true,
            NetworkVariableReadPermission.Everyone,
            NetworkVariableWritePermission.Server);

        public readonly NetworkVariable<FixedString4096Bytes> NetworkLootState = new NetworkVariable<FixedString4096Bytes>(
            new FixedString4096Bytes(),
            NetworkVariableReadPermission.Everyone,
            NetworkVariableWritePermission.Server);

        private readonly List<ContainerLootEntry> _lootItems = new List<ContainerLootEntry>(8);

        private bool _localOpened = false;
        private bool _localLootRolled = false;
        private bool _hasItemsTaken = false;
        private float _lastItemTakenUnscaledTime = -1f;
        private bool _isGeneratingOrSyncingLoot = false;
        private float _syncPendingUntil = -1f;
        private bool _localOnCooldown = false;
        private float _localCooldownRemaining = 0f;
        private float _nextRestockTime = -1f;
        private int _lastBroadcastCooldownCeil = -1;
        private int _rollGeneration = 0;
        private bool _descendingActive = false;
        private ParticleSystem _smokePlume;
        private GameObject _beaconColumn;
        private Collider[] _colliders;
        private readonly Dictionary<Material, Color> _originalBaseColors = new Dictionary<Material, Color>();
        private readonly Dictionary<MeshRenderer, Material[]> _originalRendererMaterials = new Dictionary<MeshRenderer, Material[]>();
        private static Material s_fallbackHighlightMat;
        public static readonly List<LootContainerInteractable> ActiveContainers = new List<LootContainerInteractable>(64);

        public LootContainerType ContainerType => _containerType;
        public LootDistrictType DistrictType => _districtType;
        public float ScavengeHoldDuration => _scavengeHoldDuration;
        public bool IsOpened => IsSpawned ? NetworkIsOpened.Value : _localOpened;
        public bool IsEligibleForCooldownRestock => _containerType == LootContainerType.InsideChest || _containerType == LootContainerType.OutsideChest;
        public bool OnCooldown => IsSpawned ? IsOnCooldown.Value : _localOnCooldown;
        public float RemainingCooldownSeconds => IsSpawned ? CooldownSecondsRemaining.Value : _localCooldownRemaining;
        public bool HasLanded => IsSpawned ? NetworkHasLanded.Value : !_descendingActive;
        public bool HasRolledLoot => IsSpawned ? (NetworkLootRolled.Value || _localLootRolled) : _localLootRolled;
        public bool HasBeenLooted => IsOpened || _hasItemsTaken;
        public bool HasTakenAnyItem => _hasItemsTaken;
        public float LastItemTakenTime => _lastItemTakenUnscaledTime;
        public bool IsMatchLootEnabled => IsSpawned ? NetworkMatchLootEnabled.Value : _matchLootEnabled;
        public bool IsGeneratingOrSyncingLoot => _isGeneratingOrSyncingLoot && Time.unscaledTime < _syncPendingUntil;
        public bool CanScavenge => IsMatchLootEnabled && !IsOpened && !OnCooldown && HasLanded;
        public IReadOnlyList<ContainerLootEntry> LootItems => _lootItems;

        public event Action OnLootChanged;

        /// <summary>
        /// Server/offline authoritative toggle for PVE hangar randomized subsets.
        /// Inactive containers behave purely as static environment props without highlight overlays.
        /// </summary>
        public void SetMatchLootEnabledAuthoritative(bool enabled)
        {
            if (IsSpawned && !IsServer) return;
            _matchLootEnabled = enabled;
            if (IsSpawned && IsServer)
            {
                NetworkMatchLootEnabled.Value = enabled;
            }
            ApplyVisualState();
        }

        public void ConfigureType(LootContainerType containerType)
        {
            _containerType = containerType;
            if (_containerType == LootContainerType.DropSupplyBox)
            {
                _districtType = LootDistrictType.SupplyDrop;
            }
        }

        public void SetDistrictType(LootDistrictType district)
        {
            _districtType = district;
        }

        public void SetHighlightOverlayMaterial(Material mat)
        {
            _highlightOverlayMaterial = mat;
        }

        public void BeginSkyDropAuthoritative(float groundY, float dropHeightAboveGround = 70f, float descentSpeed = 8f)
        {
            _containerType = LootContainerType.DropSupplyBox;
            _descentSpeed = Mathf.Max(1f, descentSpeed);
            _targetGroundY = groundY + ComputeBottomPivotOffset();
            _startsDescending = true;
            _descendingActive = true;

            Vector3 pos = transform.position;
            pos.y = _targetGroundY + Mathf.Max(5f, dropHeightAboveGround);
            transform.position = pos;

            if (IsSpawned && IsServer)
            {
                NetworkHasLanded.Value = false;
                NetworkIsOpened.Value = false;
            }

            EnsureSupplyDropVisuals();
        }

        private float ComputeBottomPivotOffset()
        {
            if (_colliders == null) _colliders = GetComponentsInChildren<Collider>();
            if (_colliders == null || _colliders.Length == 0) return 0.7f;

            Bounds combined = new Bounds(transform.position, Vector3.zero);
            bool any = false;
            for (int i = 0; i < _colliders.Length; i++)
            {
                if (_colliders[i] == null || _colliders[i].isTrigger) continue;
                if (!any) { combined = _colliders[i].bounds; any = true; }
                else combined.Encapsulate(_colliders[i].bounds);
            }
            if (!any) return 0.7f;
            float pivotMinusBottom = transform.position.y - combined.min.y;
            return Mathf.Max(0f, pivotMinusBottom);
        }

        private void OnEnable()
        {
            if (!ActiveContainers.Contains(this))
            {
                ActiveContainers.Add(this);
            }
        }

        private void OnDisable()
        {
            ActiveContainers.Remove(this);
        }

        private void Awake()
        {
            _colliders = GetComponentsInChildren<Collider>();
            if (_containerType == LootContainerType.DropSupplyBox && _startsDescending)
            {
                _descendingActive = true;
            }
        }

        public override void OnNetworkSpawn()
        {
            base.OnNetworkSpawn();

            if (IsServer)
            {
                if (_startsDescending)
                {
                    NetworkHasLanded.Value = false;
                    _descendingActive = true;
                }
                else
                {
                    NetworkHasLanded.Value = true;
                    _descendingActive = false;
                }

                if (_localLootRolled)
                {
                    NetworkLootRolled.Value = true;
                    NetworkIsOpened.Value = _localOpened;
                    SyncLootStateAuthoritative();
                }

                NetworkMatchLootEnabled.Value = _matchLootEnabled;
            }

            NetworkIsOpened.OnValueChanged += HandleOpenedStateChanged;
            IsOnCooldown.OnValueChanged += HandleOpenedStateChanged;
            NetworkMatchLootEnabled.OnValueChanged += HandleOpenedStateChanged;
            NetworkHasLanded.OnValueChanged += HandleLandedStateChanged;
            NetworkLootRolled.OnValueChanged += HandleLootRolledChanged;
            NetworkLootState.OnValueChanged += HandleLootStateChanged;

            if (!IsServer && NetworkLootRolled.Value)
            {
                ApplySerializedLootState(NetworkLootState.Value.ToString());
            }

            ApplyVisualState();
            if (_containerType == LootContainerType.DropSupplyBox)
            {
                EnsureSupplyDropVisuals();
            }
        }

        public override void OnNetworkDespawn()
        {
            NetworkIsOpened.OnValueChanged -= HandleOpenedStateChanged;
            IsOnCooldown.OnValueChanged -= HandleOpenedStateChanged;
            NetworkMatchLootEnabled.OnValueChanged -= HandleOpenedStateChanged;
            NetworkHasLanded.OnValueChanged -= HandleLandedStateChanged;
            NetworkLootRolled.OnValueChanged -= HandleLootRolledChanged;
            NetworkLootState.OnValueChanged -= HandleLootStateChanged;
            base.OnNetworkDespawn();
        }

        private void Start()
        {
            if (!IsSpawned && _containerType == LootContainerType.DropSupplyBox && _startsDescending)
            {
                _descendingActive = true;
                EnsureSupplyDropVisuals();
            }
            ApplyVisualState();
        }

        private void Update()
        {
            if (_containerType == LootContainerType.DropSupplyBox && _descendingActive)
            {
                if (!IsSpawned || IsServer)
                {
                    Vector3 p = transform.position;
                    p.y = Mathf.MoveTowards(p.y, _targetGroundY, _descentSpeed * Time.deltaTime);
                    transform.position = p;

                    if (p.y <= _targetGroundY + 0.01f)
                    {
                        p.y = _targetGroundY;
                        transform.position = p;
                        _descendingActive = false;
                        if (IsSpawned && IsServer)
                        {
                            NetworkHasLanded.Value = true;
                        }
                        OnLandedEffect();
                    }
                }
            }

            if (IsEligibleForCooldownRestock && _localOnCooldown && (!IsSpawned || IsServer))
            {
                float remaining = Mathf.Max(0f, _nextRestockTime - Time.time);
                _localCooldownRemaining = remaining;
                int ceil = Mathf.CeilToInt(remaining);
                if (ceil != _lastBroadcastCooldownCeil)
                {
                    _lastBroadcastCooldownCeil = ceil;
                    if (IsSpawned && IsServer)
                    {
                        CooldownSecondsRemaining.Value = remaining;
                    }
                }

                if (remaining <= 0f)
                {
                    TryRefillIfLootedAuthoritative();
                }
            }
        }

        private void HandleOpenedStateChanged(bool previous, bool current)
        {
            ApplyVisualState();
        }

        private void HandleLandedStateChanged(bool previous, bool current)
        {
            if (!previous && current)
            {
                _descendingActive = false;
                OnLandedEffect();
            }
        }

        private static readonly int BaseColorShaderId = Shader.PropertyToID("_BaseColor");
        private static readonly int ColorShaderId = Shader.PropertyToID("_Color");
        private static MaterialPropertyBlock s_beaconPropBlock;

        private void OnLandedEffect()
        {
            if (_beaconColumn != null)
            {
                var r = _beaconColumn.GetComponent<Renderer>();
                Material sharedMat = r != null ? r.sharedMaterial : null;
                if (r != null && sharedMat != null)
                {
                    s_beaconPropBlock ??= new MaterialPropertyBlock();
                    r.GetPropertyBlock(s_beaconPropBlock);
                    Color c = sharedMat.HasProperty(BaseColorShaderId)
                        ? sharedMat.GetColor(BaseColorShaderId)
                        : (sharedMat.HasProperty(ColorShaderId) ? sharedMat.GetColor(ColorShaderId) : Color.white);
                    c.a = 0.14f;
                    s_beaconPropBlock.SetColor(BaseColorShaderId, c);
                    s_beaconPropBlock.SetColor(ColorShaderId, c);
                    r.SetPropertyBlock(s_beaconPropBlock);
                }
            }
        }

        private Material ResolveHighlightOverlayMaterial()
        {
            if (_highlightOverlayMaterial != null) return _highlightOverlayMaterial;
            if (s_fallbackHighlightMat == null)
            {
                s_fallbackHighlightMat = Resources.Load<Material>("M_LootHighlightOverlay");
#if UNITY_EDITOR
                if (s_fallbackHighlightMat == null)
                {
                    s_fallbackHighlightMat = UnityEditor.AssetDatabase.LoadAssetAtPath<Material>("Assets/Materials/M_LootHighlightOverlay.mat");
                }
#endif
            }
            return s_fallbackHighlightMat;
        }

        private void ApplyVisualState()
        {
            if (IsOpened)
            {
                if (_smokePlume != null) _smokePlume.Stop(true, ParticleSystemStopBehavior.StopEmitting);
                if (_beaconColumn != null) _beaconColumn.SetActive(false);
            }

            Material overlayMat = ResolveHighlightOverlayMaterial();
            bool matchEnabled = IsMatchLootEnabled;
            bool showHighlight = matchEnabled && !IsOpened && !OnCooldown && _containerType != LootContainerType.DeathBag && overlayMat != null;

            var meshRenderers = GetComponentsInChildren<MeshRenderer>(true);
            for (int i = 0; i < meshRenderers.Length; i++)
            {
                var mr = meshRenderers[i];
                if (mr == null) continue;
                if (_beaconColumn != null && (mr.gameObject == _beaconColumn || mr.transform.IsChildOf(_beaconColumn.transform))) continue;

                if (!_originalRendererMaterials.TryGetValue(mr, out Material[] origMats))
                {
                    var current = mr.sharedMaterials;
                    var cleanList = new List<Material>(current.Length);
                    for (int m = 0; m < current.Length; m++)
                    {
                        var mat = current[m];
                        if (mat == null) continue;
                        if (mat == overlayMat || mat.name.Contains("LootHighlightOverlay")) continue;
                        cleanList.Add(mat);
                    }
                    origMats = cleanList.ToArray();
                    _originalRendererMaterials[mr] = origMats;
                }

                if (showHighlight)
                {
                    var layered = new Material[origMats.Length + 1];
                    for (int m = 0; m < origMats.Length; m++) layered[m] = origMats[m];
                    layered[origMats.Length] = overlayMat;
                    mr.sharedMaterials = layered;
                }
                else
                {
                    mr.sharedMaterials = origMats;
                }

                // Subtle dim tint on opened/looted base materials without mutating shared material assets
                if (!matchEnabled && !IsOpened)
                {
                    mr.SetPropertyBlock(null, 0);
                }
                else if (origMats.Length > 0 && origMats[0] != null && origMats[0].HasProperty("_BaseColor"))
                {
                    var mpb = new MaterialPropertyBlock();
                    mr.GetPropertyBlock(mpb, 0);
                    Color baseCol = origMats[0].GetColor("_BaseColor");
                    mpb.SetColor("_BaseColor", IsOpened ? baseCol * 0.55f : baseCol);
                    mr.SetPropertyBlock(mpb, 0);
                }
            }
        }

        private void HandleLootRolledChanged(bool previous, bool current)
        {
            if (current && !IsServer)
            {
                _localLootRolled = true;
                string packed = NetworkLootState.Value.ToString();
                if (!string.IsNullOrEmpty(packed))
                {
                    ApplySerializedLootState(packed);
                    _isGeneratingOrSyncingLoot = false;
                }
            }
            OnLootChanged?.Invoke();
        }

        private void HandleLootStateChanged(FixedString4096Bytes previous, FixedString4096Bytes current)
        {
            if (IsServer) return;
            string packed = current.ToString();
            if (string.IsNullOrEmpty(packed) && !IsOpened && !_hasItemsTaken && _isGeneratingOrSyncingLoot && _lootItems.Count > 0)
            {
                return;
            }
            ApplySerializedLootState(packed);
            if (!string.IsNullOrEmpty(packed) || IsOpened || _hasItemsTaken)
            {
                _isGeneratingOrSyncingLoot = false;
            }
            OnLootChanged?.Invoke();
        }

        [Rpc(SendTo.NotServer)]
        private void ReceiveContainerLootClientRpc(string packedLoot, bool hasRolled, bool hasTaken, bool isOpened)
        {
            if (IsServer) return;
            ApplyClientRpcLootSnapshot(packedLoot, hasRolled, hasTaken, isOpened);
        }

        private void ApplyClientRpcLootSnapshot(string packedLoot, bool hasRolled, bool hasTaken, bool isOpened)
        {
            _localLootRolled = hasRolled;
            _hasItemsTaken = _hasItemsTaken || hasTaken;
            if (hasTaken)
            {
                _lastItemTakenUnscaledTime = Time.unscaledTime;
            }
            if (isOpened)
            {
                _localOpened = true;
            }

            if (!string.IsNullOrEmpty(packedLoot) || hasTaken || isOpened)
            {
                ApplySerializedLootState(packedLoot ?? string.Empty);
                _isGeneratingOrSyncingLoot = false;
            }
            OnLootChanged?.Invoke();
        }

        public string GetContainerTitle()
        {
            return _containerType switch
            {
                LootContainerType.DropSupplyBox => "SUPPLY CRATE",
                LootContainerType.OutsideChest => "TRASH CONTAINER",
                LootContainerType.DeathBag => "DEATH BAG",
                _ => "SUPPLY BOX"
            };
        }

        public string GetPromptLabel()
        {
            if (IsOpened || OnCooldown)
            {
                if (OnCooldown && IsEligibleForCooldownRestock)
                {
                    int secs = Mathf.Max(1, Mathf.CeilToInt(RemainingCooldownSeconds));
                    return $"EMPTY // RESTOCKS IN {secs}s";
                }
                return "LOOTED (EMPTY)";
            }
            if (!HasLanded) return "SUPPLY DROP DESCENDING...";
            string title = _containerType switch
            {
                LootContainerType.DropSupplyBox => "Supply Crate",
                LootContainerType.OutsideChest => "Trash Container",
                LootContainerType.DeathBag => "Death Bag",
                _ => "Supply Box"
            };
            return $"[E] Open {title}";
        }

        private bool _recordedCareerLoot = false;

        public void RequestOpen(PlayerInventoryController playerInventory)
        {
            if (!CanScavenge || playerInventory == null) return;

            if (!_recordedCareerLoot && (!playerInventory.IsSpawned || playerInventory.IsOwner))
            {
                _recordedCareerLoot = true;
                Scorched.Backend.ScorchedFirebaseManager.Instance?.RecordContainerLootedProgression();
            }

            if (IsSpawned && !IsServer && !HasRolledLoot)
            {
                _isGeneratingOrSyncingLoot = true;
                _syncPendingUntil = Time.unscaledTime + 2.0f;
            }

            if (!IsSpawned)
            {
                TryExecuteOpenFromPlayerRpc(playerInventory);
                return;
            }

            if (playerInventory.IsSpawned)
            {
                playerInventory.RequestOpenContainer(this);
                return;
            }

            if (NetworkObject != null)
            {
                ScavengeContainerServerRpc(playerInventory.OwnerClientId);
            }
        }

        public void RequestScavenge(PlayerInventoryController playerInventory)
        {
            RequestOpen(playerInventory);
        }

        [Rpc(SendTo.Server, InvokePermission = RpcInvokePermission.Everyone)]
        private void ScavengeContainerServerRpc(ulong requesterClientId)
        {
            if (!CanScavenge) return;

            PlayerInventoryController inv = null;
            if (NetworkManager.Singleton != null &&
                NetworkManager.Singleton.ConnectedClients.TryGetValue(requesterClientId, out var client) &&
                client.PlayerObject != null)
            {
                inv = client.PlayerObject.GetComponent<PlayerInventoryController>();
            }
            if (inv == null) return;

            TryExecuteOpenFromPlayerRpc(inv);
        }

        internal void TryExecuteOpenFromPlayerRpc(PlayerInventoryController inv)
        {
            if (!CanScavenge || inv == null) return;
            if (!IsWithinReach(inv.transform.position, 4.75f)) return;

            EnsureLootRolledAuthoritative(inv);
            if (_lootItems.Count == 0)
            {
                MarkContainerEmptyAuthoritative();
            }
        }

        internal void TryExecuteTakeItemFromPlayerRpc(PlayerInventoryController inv, string entryGuid)
        {
            if (!IsMatchLootEnabled || !HasLanded || inv == null || string.IsNullOrEmpty(entryGuid)) return;
            if (!IsWithinReach(inv.transform.position, 4.75f)) return;

            EnsureLootRolledAuthoritative(inv);

            int foundIdx = -1;
            for (int i = 0; i < _lootItems.Count; i++)
            {
                if (_lootItems[i].EntryGuid == entryGuid)
                {
                    foundIdx = i;
                    break;
                }
            }
            if (foundIdx < 0) return;

            var entry = _lootItems[foundIdx];
            if (!inv.TryAddItemAuthoritative(entry.Id, entry.Count))
            {
                return;
            }

            _hasItemsTaken = true;
            _lastItemTakenUnscaledTime = Time.unscaledTime;
            _lootItems.RemoveAt(foundIdx);
            SyncLootStateAuthoritative();

            var def = ScorchedItemCatalog.Instance != null ? ScorchedItemCatalog.Instance.GetDefinition(entry.Id) : null;
            string itemName = def != null ? def.DisplayName.ToUpperInvariant() : entry.Id.ToString().ToUpperInvariant();
            inv.RaiseNotice(entry.Count > 1 ? $"LOOTED: {itemName} x{entry.Count}" : $"LOOTED: {itemName}");

            if (_lootItems.Count == 0)
            {
                MarkContainerEmptyAuthoritative();
            }
        }

        internal void TryExecuteLootAllFromPlayerRpc(PlayerInventoryController inv)
        {
            if (!HasLanded || inv == null) return;
            if (!IsWithinReach(inv.transform.position, 4.75f)) return;

            EnsureLootRolledAuthoritative(inv);
            if (_lootItems.Count == 0)
            {
                MarkContainerEmptyAuthoritative();
                return;
            }

            int taken = 0;
            // Two passes: take non-weapon items first so looted 7.62mm ammo loads right into an equipped AK-47
            for (int pass = 0; pass < 2; pass++)
            {
                bool takeWeaponsPass = (pass == 1);
                for (int i = 0; i < _lootItems.Count;)
                {
                    var entry = _lootItems[i];
                    bool isWeapon = entry.Id == ItemId.Weapon_AK47;
                    if (isWeapon != takeWeaponsPass)
                    {
                        i++;
                        continue;
                    }

                    if (inv.TryAddItemAuthoritative(entry.Id, entry.Count))
                    {
                        _lootItems.RemoveAt(i);
                        taken++;
                    }
                    else
                    {
                        i++;
                    }
                }
            }

            SyncLootStateAuthoritative();

            if (taken > 0)
            {
                _hasItemsTaken = true;
                _lastItemTakenUnscaledTime = Time.unscaledTime;
                inv.RaiseNotice(_lootItems.Count == 0
                    ? $"LOOTED {taken} ITEM{(taken > 1 ? "S" : "")}"
                    : $"LOOTED {taken} ITEM{(taken > 1 ? "S" : "")} (BACKPACK FULL)");
            }

            if (_lootItems.Count == 0)
            {
                MarkContainerEmptyAuthoritative();
            }
        }

        public bool IsWithinReach(Vector3 playerWorldPos, float maxSurfaceDistance = 4.5f)
        {
            if (_colliders == null || _colliders.Length == 0)
            {
                _colliders = GetComponentsInChildren<Collider>(true);
            }

            Vector3 chestWorldPos = playerWorldPos + Vector3.up * 1.15f;
            float minDist = float.MaxValue;
            if (_colliders != null)
            {
                for (int i = 0; i < _colliders.Length; i++)
                {
                    var col = _colliders[i];
                    if (col == null || !col.enabled || col.isTrigger) continue;
                    if (col is MeshCollider mc && mc.sharedMesh == null) continue;

                    Vector3 closestFeet = col.ClosestPoint(playerWorldPos);
                    float dFeet = Vector3.Distance(closestFeet, playerWorldPos);
                    Vector3 closestChest = col.ClosestPoint(chestWorldPos);
                    float dChest = Vector3.Distance(closestChest, chestWorldPos);
                    float d = Mathf.Min(dFeet, dChest);
                    if (d < minDist) minDist = d;
                }
            }

            if (minDist < float.MaxValue)
            {
                return minDist <= maxSurfaceDistance;
            }

            return Vector3.Distance(playerWorldPos, transform.position) <= maxSurfaceDistance + 2.5f;
        }

        private void EnsureLootRolledAuthoritative(PlayerInventoryController openingPlayer = null)
        {
            if (HasRolledLoot)
            {
                SanitizeLootForPlayerAuthoritative(openingPlayer);
                return;
            }
            if (_containerType == LootContainerType.DeathBag)
            {
                _localLootRolled = true;
                if (IsSpawned && IsServer)
                {
                    NetworkLootRolled.Value = true;
                }
                SyncLootStateAuthoritative();
                return;
            }
            RollNewLootAuthoritative(openingPlayer);
        }

        private void SanitizeLootForPlayerAuthoritative(PlayerInventoryController openingPlayer)
        {
            if (openingPlayer == null || !openingPlayer.HasCraftedAK47 || _containerType == LootContainerType.DeathBag)
            {
                return;
            }

            int completedWaves = HeatwaveHazardManager.Instance != null
                ? HeatwaveHazardManager.Instance.CompletedHazardWaveCount
                : 0;

            bool changed = false;
            for (int i = 0; i < _lootItems.Count; i++)
            {
                if (ScorchedItemCatalog.IsAK47Part(_lootItems[i].Id))
                {
                    ItemId replacementId = completedWaves >= 1
                        ? RollPostHazardAttachmentItem(completedWaves)
                        : ItemId.Ammo_762;
                    int replacementCount = completedWaves >= 1 ? 1 : UnityEngine.Random.Range(15, 31);
                    _lootItems[i] = new ContainerLootEntry
                    {
                        EntryGuid = _lootItems[i].EntryGuid,
                        Id = replacementId,
                        Count = replacementCount
                    };
                    changed = true;
                }
            }

            if (changed)
            {
                SyncLootStateAuthoritative();
            }
        }

        /// <summary>
        /// Populates a container (such as a spawned Death Bag) with an explicit list of items
        /// instead of rolling the random loot table.
        /// </summary>
        public void SetCustomLootAuthoritative(List<(ItemId id, int count)> items)
        {
            if (IsSpawned && !IsServer) return;

            _rollGeneration++;
            _hasItemsTaken = false;
            _localOpened = false;
            _lootItems.Clear();

            if (items != null)
            {
                for (int i = 0; i < items.Count; i++)
                {
                    if (items[i].id == ItemId.None || items[i].count <= 0) continue;
                    _lootItems.Add(new ContainerLootEntry
                    {
                        EntryGuid = $"{_rollGeneration}_{i}_{((ushort)items[i].id)}_{UnityEngine.Random.Range(1000, 9999)}",
                        Id = items[i].id,
                        Count = items[i].count
                    });
                }
            }

            _localLootRolled = true;
            SyncLootStateAuthoritative();
            if (IsSpawned && IsServer)
            {
                NetworkIsOpened.Value = false;
                NetworkLootRolled.Value = true;
            }

            if (_lootItems.Count == 0)
            {
                MarkContainerEmptyAuthoritative();
            }
            else
            {
                ApplyVisualState();
            }
        }

        /// <summary>
        /// Refills this container with fresh random loot only if it has been looted.
        /// Containers that were not looted are left untouched.
        /// </summary>
        public bool TryRefillIfLootedAuthoritative()
        {
            if (IsSpawned && !IsServer) return false;
            if (!IsMatchLootEnabled || !HasLanded || !HasBeenLooted) return false;

            _hasItemsTaken = false;
            _localOpened = false;
            _localOnCooldown = false;
            _localCooldownRemaining = 0f;
            _nextRestockTime = -1f;
            _lastBroadcastCooldownCeil = -1;
            if (IsSpawned && IsServer)
            {
                NetworkIsOpened.Value = false;
                IsOnCooldown.Value = false;
                CooldownSecondsRemaining.Value = 0f;
            }

            RollNewLootAuthoritative();
            ApplyVisualState();
            return true;
        }

        /// <summary>
        /// Immediately starts or advances the per-container 30s cooldown for automated testing.
        /// </summary>
        public void ForceFinishCooldownForTestAuthoritative()
        {
            if (IsSpawned && !IsServer) return;
            if (!IsEligibleForCooldownRestock || !HasBeenLooted) return;
            _nextRestockTime = Time.time;
            _localCooldownRemaining = 0f;
            TryRefillIfLootedAuthoritative();
        }

        private void RollNewLootAuthoritative(PlayerInventoryController openingPlayer = null)
        {
            _rollGeneration++;
            _lootItems.Clear();
            List<(ItemId id, int count)> rolled = RollLootTable(_containerType, _districtType, openingPlayer);
            for (int i = 0; i < rolled.Count; i++)
            {
                _lootItems.Add(new ContainerLootEntry
                {
                    EntryGuid = $"{_rollGeneration}_{i}_{((ushort)rolled[i].id)}_{UnityEngine.Random.Range(1000, 9999)}",
                    Id = rolled[i].id,
                    Count = Mathf.Max(1, rolled[i].count)
                });
            }

            _localLootRolled = true;
            SyncLootStateAuthoritative();
            if (IsSpawned && IsServer)
            {
                NetworkLootRolled.Value = true;
            }
        }

        private void MarkContainerEmptyAuthoritative()
        {
            _localOpened = true;
            if (IsEligibleForCooldownRestock)
            {
                _localOnCooldown = true;
                _localCooldownRemaining = CONTAINER_COOLDOWN_SECONDS;
                _nextRestockTime = Time.time + CONTAINER_COOLDOWN_SECONDS;
                _lastBroadcastCooldownCeil = Mathf.CeilToInt(CONTAINER_COOLDOWN_SECONDS);
            }
            if (IsSpawned && IsServer)
            {
                NetworkIsOpened.Value = true;
                if (IsEligibleForCooldownRestock)
                {
                    IsOnCooldown.Value = true;
                    CooldownSecondsRemaining.Value = CONTAINER_COOLDOWN_SECONDS;
                }
            }
            ApplyVisualState();
        }

        private void SyncLootStateAuthoritative()
        {
            _isGeneratingOrSyncingLoot = false;
            if (IsSpawned && IsServer)
            {
                string packed = SerializeLootState(_lootItems);
                if (packed.Length > 4000) packed = packed.Substring(0, 4000);
                NetworkLootState.Value = new FixedString4096Bytes(packed);
                ReceiveContainerLootClientRpc(packed, _localLootRolled, _hasItemsTaken, _localOpened);
            }
            OnLootChanged?.Invoke();
        }

        private static string SerializeLootState(List<ContainerLootEntry> items)
        {
            if (items == null || items.Count == 0) return string.Empty;
            var sb = new System.Text.StringBuilder(128);
            for (int i = 0; i < items.Count; i++)
            {
                if (i > 0) sb.Append(';');
                sb.Append(items[i].EntryGuid);
                sb.Append(':');
                sb.Append((ushort)items[i].Id);
                sb.Append(':');
                sb.Append(items[i].Count);
            }
            return sb.ToString();
        }

        private void ApplySerializedLootState(string packed)
        {
            _lootItems.Clear();
            if (string.IsNullOrEmpty(packed)) return;

            string[] tokens = packed.Split(';');
            for (int i = 0; i < tokens.Length; i++)
            {
                string t = tokens[i];
                if (string.IsNullOrEmpty(t)) continue;
                string[] parts = t.Split(':');
                if (parts.Length < 3) continue;
                if (ushort.TryParse(parts[1], out ushort rawId) && int.TryParse(parts[2], out int cnt))
                {
                    _lootItems.Add(new ContainerLootEntry
                    {
                        EntryGuid = parts[0],
                        Id = (ItemId)rawId,
                        Count = Mathf.Max(1, cnt)
                    });
                }
            }
        }

        private static List<(ItemId id, int count)> RollLootTable(
            LootContainerType type,
            LootDistrictType district,
            PlayerInventoryController openingPlayer)
        {
            var results = new List<(ItemId, int)>(6);
            bool hasCraftedAK = openingPlayer != null && openingPlayer.HasCraftedAK47;
            int completedWaves = HeatwaveHazardManager.Instance != null
                ? HeatwaveHazardManager.Instance.CompletedHazardWaveCount
                : 0;

            if (type == LootContainerType.DropSupplyBox || district == LootDistrictType.SupplyDrop)
            {
                // High-value mixed survival supplies (phase-locked grade) + Gun Part OR post-craft Ammo/Attachments
                int consumableCount = UnityEngine.Random.Range(2, 4);
                for (int i = 0; i < consumableCount; i++)
                {
                    ItemGrade grade = ContainerSpawnManager.RollCurrentPhaseGrade();
                    results.Add((PickRandomConsumable(grade), 1));
                }

                if (hasCraftedAK)
                {
                    // Never drop Gun Parts after AK-47 is crafted.
                    if (completedWaves >= 1)
                    {
                        results.Add((RollPostHazardAttachmentItem(completedWaves), 1));
                        results.Add((ItemId.Ammo_762, UnityEngine.Random.Range(15, 31)));
                    }
                    else
                    {
                        results.Add((ItemId.Ammo_762, UnityEngine.Random.Range(20, 36)));
                        results.Add((ItemId.Ammo_762, UnityEngine.Random.Range(15, 31)));
                    }
                }
                else
                {
                    results.Add((PickSmartAK47Part(openingPlayer), 1));
                    if (completedWaves >= 1)
                    {
                        results.Add((RollPostHazardAttachmentItem(completedWaves), 1));
                    }
                    results.Add((ItemId.Ammo_762, UnityEngine.Random.Range(15, 31)));
                }
                return results;
            }

            // THE WHEEL OF FORTUNE modifier: District loot categories are scrambled across the map
            if (Scorched.Survival.ScorchedMatchModifierManager.IsModifierActive(Scorched.Survival.MatchModifierId.TheWheelOfFortune))
            {
                district = Scorched.Survival.ScorchedMatchModifierManager.GetScrambledDistrict(district);
            }

            switch (district)
            {
                case LootDistrictType.Administrative:
                {
                    bool isPve = MonsoonDelugeController.IsPveNoFloodActive ||
                        (Scorched.Networking.ScorchedMatchSettings.Instance != null &&
                         Scorched.Networking.ScorchedMatchSettings.Instance.SelectedGameMode == Scorched.Combat.GameMode.PvE) ||
                        string.Equals(UnityEngine.SceneManagement.SceneManager.GetActiveScene().name,
                                      Scorched.Networking.ScorchedMatchSettings.PveCombatSceneName,
                                      StringComparison.OrdinalIgnoreCase);
                    if (hasCraftedAK)
                    {
                        // Never drop Gun Parts after AK-47 is crafted.
                        if (isPve || completedWaves >= 1)
                        {
                            results.Add((RollPostHazardAttachmentItem(Mathf.Max(1, completedWaves)), 1));
                            results.Add((ItemId.Ammo_762, UnityEngine.Random.Range(14, 28)));
                        }
                        else
                        {
                            results.Add((ItemId.Ammo_762, UnityEngine.Random.Range(18, 32)));
                            results.Add((ItemId.Ammo_762, UnityEngine.Random.Range(12, 26)));
                        }
                    }
                    else
                    {
                        // Gun Parts + Ammo (+ Attachments; PVE Weaponry Hangar rolls attachments right from Wave 0 as well)
                        results.Add((PickSmartAK47Part(openingPlayer), 1));
                        if (completedWaves >= 1 || (isPve && UnityEngine.Random.value < 0.65f))
                        {
                            results.Add((RollPostHazardAttachmentItem(Mathf.Max(1, completedWaves)), 1));
                        }
                        results.Add((ItemId.Ammo_762, UnityEngine.Random.Range(12, 26)));
                    }
                    break;
                }
                case LootDistrictType.WaterManufacturing:
                {
                    // Water ONLY (1 to 2x phase-locked grade)
                    int count = UnityEngine.Random.Range(1, 3);
                    for (int i = 0; i < count; i++)
                    {
                        ItemGrade grade = ContainerSpawnManager.RollCurrentPhaseGrade();
                        results.Add((GetWaterByGrade(grade), 1));
                    }
                    break;
                }
                case LootDistrictType.FoodManufacturing:
                {
                    // Food ONLY (1 to 2x phase-locked grade)
                    int count = UnityEngine.Random.Range(1, 3);
                    for (int i = 0; i < count; i++)
                    {
                        ItemGrade grade = ContainerSpawnManager.RollCurrentPhaseGrade();
                        results.Add((GetFoodByGrade(grade), 1));
                    }
                    break;
                }
                case LootDistrictType.Storage:
                default:
                {
                    // Bandages ONLY (1 to 2x phase-locked grade)
                    int count = UnityEngine.Random.Range(1, 3);
                    for (int i = 0; i < count; i++)
                    {
                        ItemGrade grade = ContainerSpawnManager.RollCurrentPhaseGrade();
                        results.Add((GetBandageByGrade(grade), 1));
                    }
                    break;
                }
            }

            return results;
        }

        /// <summary>
        /// Rolls attachment tier scaled by CompletedHazardWaves:
        /// Wave 1: 75% Poor, 25% Good, 0% Great
        /// Wave 2: 35% Poor, 50% Good, 15% Great
        /// Wave 3+: 10% Poor, 40% Good, 50% Great
        /// </summary>
        public static ItemGrade RollPostHazardAttachmentTier(int completedWaves)
        {
            float roll = UnityEngine.Random.value;
            ItemGrade tier;
            if (completedWaves <= 1)
            {
                tier = roll < 0.75f ? ItemGrade.Poor : ItemGrade.Good;
            }
            else if (completedWaves == 2)
            {
                if (roll < 0.35f) tier = ItemGrade.Poor;
                else tier = roll < 0.85f ? ItemGrade.Good : ItemGrade.Great;
            }
            else
            {
                if (roll < 0.10f) tier = ItemGrade.Poor;
                else tier = roll < 0.50f ? ItemGrade.Good : ItemGrade.Great;
            }

            // THE HERMIT modifier: Tier III (Great) loots are disabled
            if (tier == ItemGrade.Great &&
                Scorched.Survival.ScorchedMatchModifierManager.IsModifierActive(Scorched.Survival.MatchModifierId.TheHermit))
            {
                return ItemGrade.Good;
            }

            return tier;
        }

        public static ItemId RollPostHazardAttachmentItem(int completedWaves)
        {
            ItemGrade tier = RollPostHazardAttachmentTier(completedWaves);
            ItemCategory slot = UnityEngine.Random.Range(0, 3) switch
            {
                0 => ItemCategory.Scope,
                1 => ItemCategory.Stabilizer,
                _ => ItemCategory.Magazine
            };
            return ScorchedItemCatalog.GetAttachmentItemId(slot, tier);
        }

        private static ItemId GetWaterByGrade(ItemGrade grade) => grade switch
        {
            ItemGrade.Great => ItemId.Water_Great,
            ItemGrade.Good => ItemId.Water_Good,
            _ => ItemId.Water_Poor
        };

        private static ItemId GetFoodByGrade(ItemGrade grade) => grade switch
        {
            ItemGrade.Great => ItemId.Food_Great,
            ItemGrade.Good => ItemId.Food_Good,
            _ => ItemId.Food_Poor
        };

        private static ItemId GetBandageByGrade(ItemGrade grade) => grade switch
        {
            ItemGrade.Great => ItemId.Bandage_Great,
            ItemGrade.Good => ItemId.Bandage_Good,
            _ => ItemId.Bandage_Poor
        };

        private static ItemId PickRandomConsumable(ItemGrade grade)
        {
            return UnityEngine.Random.Range(0, 3) switch
            {
                0 => GetWaterByGrade(grade),
                1 => GetBandageByGrade(grade),
                _ => GetFoodByGrade(grade)
            };
        }

        private static readonly ItemId[] AllAK47Parts = new[]
        {
            ItemId.AK47_Receiver,
            ItemId.AK47_Barrel,
            ItemId.AK47_Stock,
            ItemId.AK47_Bolt
        };

        private static ItemId PickSmartAK47Part(PlayerInventoryController openingPlayer)
        {
            if (openingPlayer != null && openingPlayer.Grid != null)
            {
                var missing = new List<ItemId>(4);
                for (int i = 0; i < AllAK47Parts.Length; i++)
                {
                    if (openingPlayer.Grid.CountTotalAmount(AllAK47Parts[i]) <= 0)
                    {
                        missing.Add(AllAK47Parts[i]);
                    }
                }

                if (missing.Count > 0)
                {
                    return missing[UnityEngine.Random.Range(0, missing.Count)];
                }
            }

            return AllAK47Parts[UnityEngine.Random.Range(0, AllAK47Parts.Length)];
        }

        private void SpawnOverflowPickup(ItemId id, int count, int index)
        {
            float angle = (index * 72f + UnityEngine.Random.Range(-15f, 15f)) * Mathf.Deg2Rad;
            Vector3 offset = new Vector3(Mathf.Cos(angle), 0f, Mathf.Sin(angle)) * 0.95f;
            Vector3 pos = transform.position + offset + Vector3.up * 0.5f;
            if (Physics.Raycast(pos + Vector3.up * 1.5f, Vector3.down, out RaycastHit hit, 5f, ~0, QueryTriggerInteraction.Ignore))
            {
                pos = hit.point + Vector3.up * 0.1f;
            }
            PlayerInventoryController.SpawnWorldPickupAuthoritative(id, count, pos, Quaternion.Euler(0f, UnityEngine.Random.Range(0f, 360f), 0f));
        }

        #region Incineration into Ashes
        public bool IsIncinerated { get; private set; }

        public void IncinerateIntoAshesAuthoritative()
        {
            if (IsIncinerated) return;
            IsIncinerated = true;
            _hasItemsTaken = true;
            _localOpened = true;
            _lootItems.Clear();

            if (IsSpawned && IsServer)
            {
                NetworkIsOpened.Value = true;
                IncinerateIntoAshesClientRpc();
            }
            else
            {
                StartCoroutine(IncinerateAshesRoutine());
            }
        }

        [Rpc(SendTo.Everyone)]
        private void IncinerateIntoAshesClientRpc()
        {
            StartCoroutine(IncinerateAshesRoutine());
        }

        private System.Collections.IEnumerator IncinerateAshesRoutine()
        {
            IsIncinerated = true;
            _lootItems.Clear();

            // 1. Disable colliders so it cannot be looted anymore
            if (_colliders != null)
            {
                for (int i = 0; i < _colliders.Length; i++)
                {
                    if (_colliders[i] != null) _colliders[i].enabled = false;
                }
            }

            // 2. Hide drop beacon and smoke if active
            if (_smokePlume != null) _smokePlume.Stop(true, ParticleSystemStopBehavior.StopEmitting);
            if (_beaconColumn != null) _beaconColumn.SetActive(false);

            // 3. Spawn ash burst VFX
            SpawnContainerAshBurst();

            // 4. Dissolve container mesh into ash over 2 seconds
            Shader ashShader = Shader.Find("Scorched/VFX/AshDisintegration");
            Texture2D noiseTex = Resources.Load<Texture2D>("VFX/T_VFX_AshDissolveNoise");
#if UNITY_EDITOR
            if (noiseTex == null)
            {
                noiseTex = UnityEditor.AssetDatabase.LoadAssetAtPath<Texture2D>("Assets/Textures/VFX/T_VFX_AshDissolveNoise.png");
            }
#endif
            var renderers = GetComponentsInChildren<Renderer>(true);
            MaterialPropertyBlock propBlock = new MaterialPropertyBlock();

            if (ashShader != null)
            {
                for (int i = 0; i < renderers.Length; i++)
                {
                    if (renderers[i] == null || renderers[i] is ParticleSystemRenderer) continue;
                    var mats = renderers[i].materials;
                    for (int m = 0; m < mats.Length; m++)
                    {
                        if (mats[m] != null)
                        {
                            Texture baseTex = mats[m].HasProperty("_BaseMap")
                                ? mats[m].GetTexture("_BaseMap")
                                : (mats[m].HasProperty("_MainTex") ? mats[m].GetTexture("_MainTex") : null);
                            Color baseCol = mats[m].HasProperty("_BaseColor")
                                ? mats[m].GetColor("_BaseColor")
                                : (mats[m].HasProperty("_Color") ? mats[m].GetColor("_Color") : Color.white);
                            mats[m].shader = ashShader;
                            if (baseTex != null)
                            {
                                if (mats[m].HasProperty("_BaseMap")) mats[m].SetTexture("_BaseMap", baseTex);
                                else if (mats[m].HasProperty("_MainTex")) mats[m].SetTexture("_MainTex", baseTex);
                            }
                            if (mats[m].HasProperty("_BaseColor")) mats[m].SetColor("_BaseColor", baseCol);
                            if (noiseTex != null) mats[m].SetTexture("_DissolveNoise", noiseTex);
                            mats[m].SetColor("_EmberColor", new Color(4.0f, 1.4f, 0.2f, 1.0f));
                            mats[m].SetFloat("_EmberWidth", 0.08f);
                            mats[m].SetColor("_AshColor", new Color(0.08f, 0.07f, 0.06f, 1.0f));
                            mats[m].SetFloat("_AshWidth", 0.18f);
                            mats[m].SetFloat("_HeightMin", transform.position.y);
                            mats[m].SetFloat("_HeightMax", transform.position.y + 2.0f);
                        }
                    }
                    renderers[i].materials = mats;
                }
            }

            float elapsed = 0f;
            float duration = 2.0f;
            while (elapsed < duration)
            {
                elapsed += Time.deltaTime;
                float dissolve = Mathf.Clamp01(elapsed / duration);
                for (int i = 0; i < renderers.Length; i++)
                {
                    if (renderers[i] == null || renderers[i] is ParticleSystemRenderer) continue;
                    renderers[i].GetPropertyBlock(propBlock);
                    propBlock.SetFloat("_DissolveAmount", dissolve);
                    renderers[i].SetPropertyBlock(propBlock);
                }
                yield return null;
            }

            // 5. Hide container completely
            for (int i = 0; i < renderers.Length; i++)
            {
                if (renderers[i] != null && !(renderers[i] is ParticleSystemRenderer))
                {
                    renderers[i].enabled = false;
                }
            }
        }

        private void SpawnContainerAshBurst()
        {
            var burstGo = new GameObject("ContainerAshBurst");
            burstGo.transform.position = transform.position + Vector3.up * 0.5f;
            burstGo.transform.rotation = Quaternion.Euler(-90f, 0f, 0f);

            var ps = burstGo.AddComponent<ParticleSystem>();
            ps.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);

            var main = ps.main;
            main.playOnAwake = false;
            main.duration = 1.5f;
            main.loop = false;
            main.startLifetime = new ParticleSystem.MinMaxCurve(1.5f, 2.5f);
            main.startSpeed = new ParticleSystem.MinMaxCurve(1.5f, 3.5f);
            main.startSize = new ParticleSystem.MinMaxCurve(0.6f, 1.4f);
            main.startColor = new ParticleSystem.MinMaxGradient(new Color(0.12f, 0.10f, 0.09f, 0.85f), new Color(0.95f, 0.40f, 0.08f, 0.65f));
            main.simulationSpace = ParticleSystemSimulationSpace.World;
            main.maxParticles = 48;

            var emission = ps.emission;
            emission.rateOverTime = 0f;
            emission.SetBursts(new[] { new ParticleSystem.Burst(0f, 32) });

            var shape = ps.shape;
            shape.shapeType = ParticleSystemShapeType.Sphere;
            shape.radius = 0.5f;

            var colLife = ps.colorOverLifetime;
            colLife.enabled = true;
            var grad = new Gradient();
            grad.SetKeys(
                new[] { new GradientColorKey(new Color(0.95f, 0.45f, 0.1f), 0f), new GradientColorKey(new Color(0.15f, 0.14f, 0.12f), 0.3f), new GradientColorKey(Color.black, 1f) },
                new[] { new GradientAlphaKey(0.9f, 0f), new GradientAlphaKey(0.7f, 0.2f), new GradientAlphaKey(0f, 1f) }
            );
            colLife.color = new ParticleSystem.MinMaxGradient(grad);

            var rend = burstGo.GetComponent<ParticleSystemRenderer>();
            if (rend != null)
            {
                LoadSupplyVfxMaterials();
                rend.renderMode = ParticleSystemRenderMode.Billboard;
                if (s_supplySmokeMat != null) rend.sharedMaterial = s_supplySmokeMat;
            }

            ps.Play();
            Destroy(burstGo, 3.5f);
        }
        #endregion

        #region Custom Supply Drop Visuals & Signal Beacon
        private static Material s_supplySmokeMat;
        private static Material s_supplyEmbersMat;
        private static Material s_supplyBeaconMat;

        private static void LoadSupplyVfxMaterials()
        {
            if (s_supplySmokeMat == null)
            {
                s_supplySmokeMat = Resources.Load<Material>("VFX/M_SupplyDropSmoke");
                s_supplyEmbersMat = Resources.Load<Material>("VFX/M_SupplyDropEmbers");
                s_supplyBeaconMat = Resources.Load<Material>("VFX/M_SupplyBeacon");
#if UNITY_EDITOR
                if (s_supplySmokeMat == null) s_supplySmokeMat = UnityEditor.AssetDatabase.LoadAssetAtPath<Material>("Assets/Materials/VFX/M_SupplyDropSmoke.mat");
                if (s_supplyEmbersMat == null) s_supplyEmbersMat = UnityEditor.AssetDatabase.LoadAssetAtPath<Material>("Assets/Materials/VFX/M_SupplyDropEmbers.mat");
                if (s_supplyBeaconMat == null) s_supplyBeaconMat = UnityEditor.AssetDatabase.LoadAssetAtPath<Material>("Assets/Materials/VFX/M_SupplyBeacon.mat");
#endif
                Shader emberShader = Shader.Find("Scorched/VFX/CustomEmberParticle");
                if (emberShader != null)
                {
                    if (s_supplyEmbersMat == null)
                    {
                        s_supplyEmbersMat = new Material(emberShader);
                        s_supplyEmbersMat.SetColor("_Color", new Color(1.0f, 0.56f, 0.16f, 1.0f));
                        s_supplyEmbersMat.SetFloat("_CoreIntensity", 3.2f);
                        s_supplyEmbersMat.SetFloat("_FalloffPower", 2.8f);
                        s_supplyEmbersMat.SetFloat("_FlareStrength", 0.25f);
                    }
                    else if (s_supplyEmbersMat.shader == null || s_supplyEmbersMat.shader.name != emberShader.name)
                    {
                        s_supplyEmbersMat.shader = emberShader;
                        s_supplyEmbersMat.SetColor("_Color", new Color(1.0f, 0.56f, 0.16f, 1.0f));
                        s_supplyEmbersMat.SetFloat("_CoreIntensity", 3.2f);
                        s_supplyEmbersMat.SetFloat("_FalloffPower", 2.8f);
                        s_supplyEmbersMat.SetFloat("_FlareStrength", 0.25f);
                    }
                }

                Shader smokeShader = Shader.Find("Scorched/VFX/CustomSmokeParticle");
                if (smokeShader != null)
                {
                    if (s_supplySmokeMat == null)
                    {
                        s_supplySmokeMat = new Material(smokeShader);
                        s_supplySmokeMat.SetColor("_Color", new Color(1.0f, 1.0f, 1.0f, 0.85f));
                        s_supplySmokeMat.SetFloat("_Softness", 1.65f);
                        s_supplySmokeMat.SetFloat("_NoiseScale", 3.6f);
                        s_supplySmokeMat.SetFloat("_NoiseStrength", 0.42f);
                    }
                    else if (s_supplySmokeMat.shader == null || s_supplySmokeMat.shader.name != smokeShader.name)
                    {
                        s_supplySmokeMat.shader = smokeShader;
                        s_supplySmokeMat.SetColor("_Color", new Color(1.0f, 1.0f, 1.0f, 0.85f));
                        s_supplySmokeMat.SetFloat("_Softness", 1.65f);
                        s_supplySmokeMat.SetFloat("_NoiseScale", 3.6f);
                        s_supplySmokeMat.SetFloat("_NoiseStrength", 0.42f);
                    }
                }
            }
        }

        private void EnsureSupplyDropVisuals()
        {
            LoadSupplyVfxMaterials();

            if (_smokePlume == null)
            {
                var smokeGo = new GameObject("SupplyDropSmoke");
                smokeGo.transform.SetParent(transform, false);
                smokeGo.transform.localPosition = new Vector3(0f, 0.85f, 0f);

                _smokePlume = smokeGo.AddComponent<ParticleSystem>();
                var main = _smokePlume.main;
                main.loop = true;
                main.startLifetime = new ParticleSystem.MinMaxCurve(2.8f, 4.2f);
                main.startSpeed = new ParticleSystem.MinMaxCurve(1.8f, 3.5f);
                main.startSize = new ParticleSystem.MinMaxCurve(0.75f, 1.8f);
                main.startRotation = new ParticleSystem.MinMaxCurve(-180f * Mathf.Deg2Rad, 180f * Mathf.Deg2Rad);
                main.maxParticles = 80;
                main.simulationSpace = ParticleSystemSimulationSpace.World;

                var emission = _smokePlume.emission;
                emission.rateOverTime = 18f;

                var shape = _smokePlume.shape;
                shape.shapeType = ParticleSystemShapeType.Cone;
                shape.angle = 12f;
                shape.radius = 0.25f;

                var colLife = _smokePlume.colorOverLifetime;
                colLife.enabled = true;
                var grad = new Gradient();
                grad.SetKeys(
                    new[] { 
                        new GradientColorKey(new Color(1.0f, 0.88f, 0.52f), 0.0f),  // Incandescent yellow core
                        new GradientColorKey(new Color(1.0f, 0.42f, 0.06f), 0.18f), // Hot solar orange flare
                        new GradientColorKey(new Color(0.24f, 0.21f, 0.20f), 0.55f), // Dark billowing smoke
                        new GradientColorKey(new Color(0.12f, 0.11f, 0.10f), 1.0f)   // Dusky ash tail
                    },
                    new[] { 
                        new GradientAlphaKey(0.0f, 0.0f), 
                        new GradientAlphaKey(0.78f, 0.15f), 
                        new GradientAlphaKey(0.45f, 0.65f), 
                        new GradientAlphaKey(0.0f, 1.0f) 
                    }
                );
                colLife.color = new ParticleSystem.MinMaxGradient(grad);

                var sizeLife = _smokePlume.sizeOverLifetime;
                sizeLife.enabled = true;
                sizeLife.size = new ParticleSystem.MinMaxCurve(1.0f, AnimationCurve.EaseInOut(0f, 0.5f, 1f, 2.2f));

                var rotLife = _smokePlume.rotationOverLifetime;
                rotLife.enabled = true;
                rotLife.z = new ParticleSystem.MinMaxCurve(-0.8f, 0.8f);

                var psr = smokeGo.GetComponent<ParticleSystemRenderer>();
                if (psr != null && s_supplySmokeMat != null)
                {
                    psr.sharedMaterial = s_supplySmokeMat;
                }

                // Add child glowing embers / sparks emitter
                var embersGo = new GameObject("SupplyDropEmbers");
                embersGo.transform.SetParent(smokeGo.transform, false);
                embersGo.transform.localPosition = Vector3.zero;

                var psEmbers = embersGo.AddComponent<ParticleSystem>();
                var eMain = psEmbers.main;
                eMain.loop = true;
                eMain.startLifetime = new ParticleSystem.MinMaxCurve(1.6f, 2.9f);
                eMain.startSpeed = new ParticleSystem.MinMaxCurve(2.2f, 4.8f);
                eMain.startSize = new ParticleSystem.MinMaxCurve(0.06f, 0.16f);
                eMain.gravityModifier = -0.08f;
                eMain.maxParticles = 64;
                eMain.simulationSpace = ParticleSystemSimulationSpace.World;

                var eEmission = psEmbers.emission;
                eEmission.rateOverTime = 24f;

                var eShape = psEmbers.shape;
                eShape.shapeType = ParticleSystemShapeType.Cone;
                eShape.angle = 18f;
                eShape.radius = 0.25f;

                var eNoise = psEmbers.noise;
                eNoise.enabled = true;
                eNoise.strength = 0.85f;
                eNoise.frequency = 1.4f;
                eNoise.scrollSpeed = 0.65f;
                eNoise.quality = ParticleSystemNoiseQuality.Medium;

                var eSizeLife = psEmbers.sizeOverLifetime;
                eSizeLife.enabled = true;
                eSizeLife.size = new ParticleSystem.MinMaxCurve(1.0f, AnimationCurve.EaseInOut(0f, 1.0f, 1f, 0.0f));

                var eColLife = psEmbers.colorOverLifetime;
                eColLife.enabled = true;
                var eGrad = new Gradient();
                eGrad.SetKeys(
                    new[] { new GradientColorKey(new Color(1f, 0.9f, 0.5f), 0f), new GradientColorKey(new Color(1f, 0.45f, 0.08f), 0.6f), new GradientColorKey(new Color(0.9f, 0.15f, 0.05f), 1f) },
                    new[] { new GradientAlphaKey(0f, 0f), new GradientAlphaKey(1f, 0.12f), new GradientAlphaKey(0.85f, 0.65f), new GradientAlphaKey(0f, 1f) }
                );
                eColLife.color = new ParticleSystem.MinMaxGradient(eGrad);

                var eRend = embersGo.GetComponent<ParticleSystemRenderer>();
                if (eRend != null)
                {
                    eRend.renderMode = ParticleSystemRenderMode.Billboard;
                    if (s_supplyEmbersMat != null) eRend.sharedMaterial = s_supplyEmbersMat;
                }
            }

            if (_beaconColumn == null)
            {
                _beaconColumn = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
                _beaconColumn.name = "SupplyDropBeacon";
                _beaconColumn.transform.SetParent(transform, false);
                _beaconColumn.transform.localPosition = new Vector3(0f, 22f, 0f);
                _beaconColumn.transform.localScale = new Vector3(0.55f, 22f, 0.55f);
                var col = _beaconColumn.GetComponent<Collider>();
                if (col != null) Destroy(col);

                var r = _beaconColumn.GetComponent<Renderer>();
                if (r != null)
                {
                    if (s_supplyBeaconMat != null)
                    {
                        r.sharedMaterial = s_supplyBeaconMat;
                    }
                    r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                }
            }
        }
        #endregion
    }
}
