using System;
using System.Collections.Generic;
using Unity.Collections;
using Unity.Netcode;
using UnityEngine;
using Scorched.Player;
using Scorched.Survival;
using Scorched.Weapons;

namespace Scorched.Inventory
{
    /// <summary>
    /// Server-authoritative player inventory controller owning the 6x5 (30-slot) Cabal spatial grid.
    /// Syncs layout + stack counts to the owning client and drives crafting, 3-to-1 grade synthesis,
    /// consumable usage, ground dropping, and weapon reserve-ammo synchronization.
    /// </summary>
    [DisallowMultipleComponent]
    public class PlayerInventoryController : NetworkBehaviour
    {
        public static PlayerInventoryController LocalInstance { get; private set; }

        [Header("Debug / Fallback Pickup Spawn")]
        [SerializeField] private float _dropForwardDistance = 1.25f;

        private readonly NetworkVariable<FixedString4096Bytes> _networkGridState = new NetworkVariable<FixedString4096Bytes>(
            new FixedString4096Bytes(),
            NetworkVariableReadPermission.Owner,
            NetworkVariableWritePermission.Server);

        public readonly NetworkVariable<bool> NetworkHasCraftedAK47 = new NetworkVariable<bool>(
            false,
            NetworkVariableReadPermission.Everyone,
            NetworkVariableWritePermission.Server);

        private readonly CabalInventoryGrid _grid = new CabalInventoryGrid();

        private PlayerHealthController _healthController;
        private PlayerThermalController _thermalController;
        private PlayerMovement _playerMovement;
        private NetworkWeaponController _weaponController;
        private bool _suppressAmmoSync = false;
        private bool _localHasCraftedAK47 = false;

        private NetworkWeaponController ResolveWeaponController()
        {
            if (_weaponController == null) _weaponController = GetComponent<NetworkWeaponController>();
            return _weaponController;
        }

        public CabalInventoryGrid Grid => _grid;
        public bool HasCraftedAK47
        {
            get
            {
                var wpn = ResolveWeaponController();
                return (IsSpawned ? NetworkHasCraftedAK47.Value : _localHasCraftedAK47) ||
                       (wpn != null && wpn.IsWeaponEquipped) ||
                       _grid.CountTotalAmount(ItemId.Weapon_AK47) > 0;
            }
        }

        public event Action OnInventoryChanged;
        public event Action<string> OnInventoryNotice;

        private void Awake()
        {
            CacheComponents();
        }

        private void CacheComponents()
        {
            _healthController = GetComponent<PlayerHealthController>();
            _thermalController = GetComponent<PlayerThermalController>();
            _playerMovement = GetComponent<PlayerMovement>();
            _weaponController = GetComponent<NetworkWeaponController>();
        }

        public override void OnNetworkSpawn()
        {
            base.OnNetworkSpawn();
            CacheComponents();

            if (IsOwner)
            {
                LocalInstance = this;
                _networkGridState.OnValueChanged += HandleGridStateChanged;
                ApplyNetworkGridString(_networkGridState.Value.ToString());
                Scorched.UI.ScorchedHUDController.Instance?.BindToLocalPlayer(NetworkObject);
                Scorched.UI.ScorchedInventoryUI.Instance?.BindToLocalPlayer(NetworkObject);
                Scorched.UI.ExtractionUIController.Instance?.BindToLocalPlayer(NetworkObject);
                Scorched.UI.ScorchedCraftingUI.Instance?.BindToLocalPlayer(NetworkObject);
                Scorched.UI.ScoreboardUI.Instance?.BindToLocalPlayer(NetworkObject);
            }

            if (IsServer)
            {
                SyncGridToNetworkVar();
            }
        }

        public override void OnNetworkDespawn()
        {
            if (IsOwner)
            {
                _networkGridState.OnValueChanged -= HandleGridStateChanged;
                if (LocalInstance == this)
                {
                    LocalInstance = null;
                }
            }
            base.OnNetworkDespawn();
        }

        private void Start()
        {
            // Never allow an unspawned scene/duplicate instance to hijack LocalInstance while Netcode is active
            if (!IsSpawned &&
                (NetworkManager.Singleton == null || !NetworkManager.Singleton.IsListening) &&
                LocalInstance == null)
            {
                LocalInstance = this;
            }
        }

        private void HandleGridStateChanged(FixedString4096Bytes previous, FixedString4096Bytes current)
        {
            if (IsServer) return;
            ApplyNetworkGridString(current.ToString());
        }

        private void ApplyNetworkGridString(string data)
        {
            _grid.DeserializeCompact(data);
            OnInventoryChanged?.Invoke();
        }

        private void SyncGridToNetworkVar()
        {
            if (!IsSpawned || IsServer)
            {
                if (!_suppressAmmoSync && _weaponController != null)
                {
                    int ammoTotal = _grid.CountTotalAmount(ItemId.Ammo_762);
                    _weaponController.SetReserveAmmoAuthoritative(ammoTotal);
                }

                if (IsSpawned && IsServer)
                {
                    string serialized = _grid.SerializeCompact();
                    if (serialized.Length > 4000)
                    {
                        Debug.LogWarning("[PlayerInventoryController] Grid serialization truncated near 4KB limit.");
                        serialized = serialized.Substring(0, 4000);
                    }
                    _networkGridState.Value = new FixedString4096Bytes(serialized);
                }
            }

            OnInventoryChanged?.Invoke();
        }

        public void RemoveInstancesAuthoritative(IReadOnlyList<InventoryItemInstance> instances)
        {
            if (IsSpawned && !IsServer) return;
            if (instances == null || instances.Count == 0) return;

            for (int i = 0; i < instances.Count; i++)
            {
                if (instances[i] != null)
                {
                    _grid.RemoveInstance(instances[i]);
                }
            }
            SyncGridToNetworkVar();
        }

        public void RaiseNotice(string message)
        {
            if (string.IsNullOrEmpty(message)) return;
            if (!IsSpawned || IsOwner)
            {
                OnInventoryNotice?.Invoke(message);
                Scorched.UI.ScorchedHUDController.Instance?.ShowAlertBanner(message, 2.6f);
            }
            else if (IsServer)
            {
                NotifyOwnerClientRpc(message);
            }
        }

        [Rpc(SendTo.Owner)]
        private void NotifyOwnerClientRpc(string message)
        {
            OnInventoryNotice?.Invoke(message);
            Scorched.UI.ScorchedHUDController.Instance?.ShowAlertBanner(message, 2.6f);
        }

        #region Add / Consume / Query
        public bool TryAddItemLocal(ItemId id, int count = 1)
        {
            return TryAddItemAuthoritative(id, count);
        }

        public bool TryAddItemAuthoritative(ItemId id, int count = 1)
        {
            if (IsSpawned && !IsServer) return false;
            if (id == ItemId.None || count <= 0) return false;

            int remaining = count;
            if (id == ItemId.Weapon_AK47 && remaining > 0 && TryEquipAK47Authoritative())
            {
                remaining--;
                if (remaining <= 0)
                {
                    NotifyItemPickupAudio();
                    return true;
                }
            }

            var wpnCtrl = ResolveWeaponController();
            if (ScorchedItemCatalog.TryGetAttachmentSlotAndTier(id, out ItemCategory attachSlot, out ItemGrade attachTier)
                && wpnCtrl != null
                && wpnCtrl.IsWeaponEquipped)
            {
                while (remaining > 0)
                {
                    ItemGrade currentTier = wpnCtrl.GetEquippedTier(attachSlot);
                    if (currentTier == ItemGrade.None)
                    {
                        wpnCtrl.SetEquippedAttachmentAuthoritative(attachSlot, attachTier);
                        remaining--;
                        RaiseNotice($"EQUIPPED [{FormatAttachmentDisplayLabel(id)}]");
                    }
                    else if (attachTier > currentTier)
                    {
                        ItemId oldId = ScorchedItemCatalog.GetAttachmentItemId(attachSlot, currentTier);
                        if (oldId != ItemId.None && _grid.TryAddItem(oldId, 1))
                        {
                            wpnCtrl.SetEquippedAttachmentAuthoritative(attachSlot, attachTier);
                            remaining--;
                            SyncGridToNetworkVar();
                            RaiseNotice($"⬆ EQUIPPED [{FormatAttachmentDisplayLabel(id)}] // OLD [{FormatAttachmentDisplayLabel(oldId)}] MOVED TO INVENTORY");
                        }
                        else
                        {
                            break;
                        }
                    }
                    else
                    {
                        break;
                    }
                }

                if (remaining <= 0)
                {
                    NotifyItemPickupAudio();
                    return true;
                }
            }

            if (!_grid.TryAddItem(id, remaining))
            {
                RaiseNotice("INVENTORY FULL - REORGANIZE SLOTS!");
                if (remaining < count) NotifyItemPickupAudio();
                return remaining < count;
            }

            SyncGridToNetworkVar();
            NotifyItemPickupAudio();
            return true;
        }

        /// <summary>
        /// Extracts ONLY scavenged consumables (Food, Water, Bandages), loose AK-47 gun parts, and
        /// loose 7.62mm ammo from the 30-slot grid on death so they drop into the Death Bag.
        /// Crafted firearms (Weapon_AK47) are never dropped or stripped.
        /// </summary>
        public List<(ItemId id, int count)> ExtractScavengedItemsAndClearOnDeathAuthoritative()
        {
            var extracted = new List<(ItemId id, int count)>(_grid.Items.Count);
            if (IsSpawned && !IsServer) return extracted;

            var toRemove = new List<InventoryItemInstance>(_grid.Items.Count);
            for (int i = 0; i < _grid.Items.Count; i++)
            {
                var inst = _grid.Items[i];
                if (inst == null || !IsDropEligibleOnDeath(inst.Id) || inst.StackCount <= 0) continue;
                extracted.Add((inst.Id, inst.StackCount));
                toRemove.Add(inst);
            }

            if (toRemove.Count > 0)
            {
                _suppressAmmoSync = true;
                for (int i = 0; i < toRemove.Count; i++)
                {
                    _grid.RemoveInstance(toRemove[i]);
                }
                SyncGridToNetworkVar();
                _suppressAmmoSync = false;
            }
            return extracted;
        }

        private static string FormatAttachmentDisplayLabel(ItemId id)
        {
            var def = ScorchedItemCatalog.Instance != null ? ScorchedItemCatalog.Instance.GetDefinition(id) : null;
            if (def != null && !string.IsNullOrEmpty(def.DisplayName))
            {
                return def.DisplayName.ToUpperInvariant();
            }
            return id.ToString().Replace('_', ' ').ToUpperInvariant();
        }

        private static bool IsDropEligibleOnDeath(ItemId id)
        {
            if (id == ItemId.None || id == ItemId.Weapon_AK47) return false;
            return id == ItemId.Food_Poor || id == ItemId.Food_Good || id == ItemId.Food_Great ||
                   id == ItemId.Water_Poor || id == ItemId.Water_Good || id == ItemId.Water_Great ||
                   id == ItemId.Bandage_Poor || id == ItemId.Bandage_Good || id == ItemId.Bandage_Great ||
                   id == ItemId.AK47_Receiver || id == ItemId.AK47_Stock || id == ItemId.AK47_Barrel || id == ItemId.AK47_Bolt ||
                   id == ItemId.Ammo_762 ||
                   ScorchedItemCatalog.IsAttachment(id);
        }

        /// <summary>
        /// Snapshots every item currently in the player's backpack (including reserve ammo)
        /// and clears the grid cleanly on death so loot drops exclusively in their Death Bag.
        /// </summary>
        public List<(ItemId id, int count)> ExtractAllItemsAndClearOnDeathAuthoritative()
        {
            var extracted = new List<(ItemId id, int count)>(_grid.Items.Count);
            if (IsSpawned && !IsServer) return extracted;

            for (int i = 0; i < _grid.Items.Count; i++)
            {
                var inst = _grid.Items[i];
                if (inst == null || inst.Id == ItemId.None || inst.StackCount <= 0) continue;
                extracted.Add((inst.Id, inst.StackCount));
            }

            _suppressAmmoSync = true;
            _grid.Clear();
            SyncGridToNetworkVar();
            _suppressAmmoSync = false;
            return extracted;
        }

        public void ConsumeAmmoForReloadAuthoritative(int amount)
        {
            if (IsSpawned && !IsServer) return;
            if (amount <= 0) return;

            _suppressAmmoSync = true;
            int available = _grid.CountTotalAmount(ItemId.Ammo_762);
            int take = Mathf.Min(available, amount);
            if (take > 0)
            {
                _grid.ConsumeAmount(ItemId.Ammo_762, take);
                SyncGridToNetworkVar();
            }
            _suppressAmmoSync = false;
        }

        [Rpc(SendTo.Server, InvokePermission = RpcInvokePermission.Everyone)]
        public void RequestCollectWorldPickupServerRpc(ulong pickupNetworkObjectId)
        {
            if (NetworkManager.Singleton == null || !NetworkManager.Singleton.SpawnManager.SpawnedObjects.TryGetValue(pickupNetworkObjectId, out NetworkObject obj))
            {
                return;
            }

            var pickup = obj.GetComponent<WorldItemPickup>();
            if (pickup == null || pickup.IsCollected) return;

            if (Vector3.Distance(transform.position, pickup.transform.position) > 5.0f) return;

            if (!pickup.TryConsumeOnServer(this))
            {
                RaiseNotice("INVENTORY FULL - REORGANIZE SLOTS!");
            }
        }
        #endregion

        #region Grid Move / Use / Drop
        public void RequestMoveItem(string guid, int targetX, int targetY)
        {
            if (string.IsNullOrEmpty(guid)) return;
            if (!IsSpawned || IsServer)
            {
                MoveItemAuthoritative(guid, targetX, targetY);
            }
            else
            {
                if (_grid.TryMoveItem(guid, targetX, targetY))
                {
                    OnInventoryChanged?.Invoke();
                }
                MoveItemServerRpc(guid, targetX, targetY);
            }
        }

        [Rpc(SendTo.Server, InvokePermission = RpcInvokePermission.Everyone)]
        private void MoveItemServerRpc(string guid, int targetX, int targetY)
        {
            MoveItemAuthoritative(guid, targetX, targetY);
        }

        private void MoveItemAuthoritative(string guid, int targetX, int targetY)
        {
            if (_grid.TryMoveItem(guid, targetX, targetY))
            {
                SyncGridToNetworkVar();
            }
        }

        public bool StageRemoveForExtractionDeposit(InventoryItemInstance inst)
        {
            if (inst == null) return false;
            var found = _grid.FindByGuid(inst.InstanceGuid) ?? inst;
            _grid.RemoveInstance(found);
            if (!IsSpawned || IsServer)
            {
                SyncGridToNetworkVar();
            }
            else
            {
                OnInventoryChanged?.Invoke();
                StageRemoveForExtractionServerRpc(inst.InstanceGuid);
            }
            return true;
        }

        [Rpc(SendTo.Server, InvokePermission = RpcInvokePermission.Everyone)]
        private void StageRemoveForExtractionServerRpc(string guid)
        {
            var inst = _grid.FindByGuid(guid);
            if (inst != null)
            {
                _grid.RemoveInstance(inst);
                SyncGridToNetworkVar();
            }
        }

        public bool RestoreFromExtractionDeposit(InventoryItemInstance inst)
        {
            if (inst == null || inst.Id == ItemId.None || inst.StackCount <= 0) return false;
            bool ok = _grid.TryRestoreInstance(inst);
            if (!IsSpawned || IsServer)
            {
                SyncGridToNetworkVar();
            }
            else
            {
                OnInventoryChanged?.Invoke();
                RestoreFromExtractionServerRpc(inst.InstanceGuid, (ushort)inst.Id, inst.StackCount, inst.GridX, inst.GridY);
            }
            return ok;
        }

        [Rpc(SendTo.Server, InvokePermission = RpcInvokePermission.Everyone)]
        private void RestoreFromExtractionServerRpc(string guid, ushort rawId, int count, int gx, int gy)
        {
            var inst = new InventoryItemInstance
            {
                InstanceGuid = string.IsNullOrEmpty(guid) ? Guid.NewGuid().ToString("N").Substring(0, 10) : guid,
                Id = (ItemId)rawId,
                StackCount = Mathf.Max(1, count),
                GridX = gx,
                GridY = gy
            };
            if (_grid.TryRestoreInstance(inst))
            {
                SyncGridToNetworkVar();
            }
        }

        public void RequestUseItem(string guid)
        {
            if (string.IsNullOrEmpty(guid)) return;
            if (!IsSpawned || IsServer)
            {
                UseItemAuthoritative(guid);
            }
            else
            {
                var inst = _grid.FindByGuid(guid);
                var def = inst != null && ScorchedItemCatalog.Instance != null
                    ? ScorchedItemCatalog.Instance.GetDefinition(inst.Id)
                    : null;

                if (inst != null && def != null && def.IsConsumable)
                {
                    // Immediately consume 1x on the local Client and fire ServerRpc to update vitals
                    inst.StackCount -= 1;
                    if (inst.StackCount <= 0)
                    {
                        _grid.RemoveInstance(inst);
                    }
                    OnInventoryChanged?.Invoke();

                    if (def.Category == ItemCategory.Water)
                    {
                        Scorched.Audio.ScorchedAudioManager.Instance?.PlayDrinkSFX();
                    }
                    else if (def.Category == ItemCategory.Food)
                    {
                        Scorched.Audio.ScorchedAudioManager.Instance?.PlayEatSFX();
                    }
                    else if (def.Category == ItemCategory.Bandage)
                    {
                        Scorched.Audio.ScorchedAudioManager.Instance?.PlayBandageSFX();
                    }

                    ConsumeItemServerRpc((byte)def.Category, (byte)def.Grade, guid);
                }
                else
                {
                    UseItemServerRpc(guid);
                }
            }
        }

        [Rpc(SendTo.Server, InvokePermission = RpcInvokePermission.Everyone)]
        public void ConsumeItemServerRpc(byte itemCategory, byte itemGrade, string guid = "")
        {
            if (_healthController != null && !_healthController.IsAlive) return;

            InventoryItemInstance inst = !string.IsNullOrEmpty(guid) ? _grid.FindByGuid(guid) : null;
            if (inst == null)
            {
                ItemCategory targetCat = (ItemCategory)itemCategory;
                ItemGrade targetGrade = (ItemGrade)itemGrade;
                for (int i = 0; i < _grid.Items.Count; i++)
                {
                    var candidate = _grid.Items[i];
                    if (candidate == null) continue;
                    var cDef = ScorchedItemCatalog.Instance != null ? ScorchedItemCatalog.Instance.GetDefinition(candidate.Id) : null;
                    if (cDef != null && cDef.Category == targetCat && cDef.Grade == targetGrade)
                    {
                        inst = candidate;
                        break;
                    }
                }
            }

            if (inst != null)
            {
                UseItemAuthoritative(inst.InstanceGuid);
                return;
            }

            // Fallback direct vital restore if already staged/consumed
            ItemId resolvedId = ResolveConsumableItemId((ItemCategory)itemCategory, (ItemGrade)itemGrade);
            var fallbackDef = ScorchedItemCatalog.Instance != null ? ScorchedItemCatalog.Instance.GetDefinition(resolvedId) : null;
            float restore = fallbackDef != null && fallbackDef.RestoreAmount > 0f ? fallbackDef.RestoreAmount : 35f;
            switch ((ItemCategory)itemCategory)
            {
                case ItemCategory.Water:
                    _thermalController?.RestoreHydrationAuthoritative(restore);
                    break;
                case ItemCategory.Bandage:
                    _healthController?.RestoreHealthAuthoritative(restore);
                    break;
                case ItemCategory.Food:
                    _playerMovement?.RestoreStaminaAuthoritative(restore);
                    break;
            }
        }

        private static ItemId ResolveConsumableItemId(ItemCategory category, ItemGrade grade)
        {
            return (category, grade) switch
            {
                (ItemCategory.Water, ItemGrade.Great) => ItemId.Water_Great,
                (ItemCategory.Water, ItemGrade.Good) => ItemId.Water_Good,
                (ItemCategory.Water, _) => ItemId.Water_Poor,
                (ItemCategory.Bandage, ItemGrade.Great) => ItemId.Bandage_Great,
                (ItemCategory.Bandage, ItemGrade.Good) => ItemId.Bandage_Good,
                (ItemCategory.Bandage, _) => ItemId.Bandage_Poor,
                (ItemCategory.Food, ItemGrade.Great) => ItemId.Food_Great,
                (ItemCategory.Food, ItemGrade.Good) => ItemId.Food_Good,
                (ItemCategory.Food, _) => ItemId.Food_Poor,
                _ => ItemId.None
            };
        }

        [Rpc(SendTo.Server, InvokePermission = RpcInvokePermission.Everyone)]
        private void UseItemServerRpc(string guid)
        {
            UseItemAuthoritative(guid);
        }

        private void UseItemAuthoritative(string guid)
        {
            var inst = _grid.FindByGuid(guid);
            if (inst == null) return;

            if (_healthController != null && !_healthController.IsAlive) return;

            if (inst.Id == ItemId.Weapon_AK47)
            {
                if (TryEquipAK47Authoritative())
                {
                    _grid.RemoveInstance(inst);
                    SyncGridToNetworkVar();
                    RaiseNotice("AK-47 TACTICAL EQUIPPED!");
                }
                else
                {
                    RaiseNotice("AK-47 ALREADY EQUIPPED!");
                }
                return;
            }

            if (ScorchedItemCatalog.TryGetAttachmentSlotAndTier(inst.Id, out ItemCategory attachSlot, out ItemGrade newTier))
            {
                var wpnCtrl = ResolveWeaponController();
                if (wpnCtrl == null || !wpnCtrl.IsWeaponEquipped)
                {
                    RaiseNotice("CRAFT AN AK-47 FIRST TO MOUNT ATTACHMENTS!");
                    return;
                }

                ItemGrade oldTier = wpnCtrl.GetEquippedTier(attachSlot);
                if (oldTier == newTier)
                {
                    RaiseNotice($"[{FormatAttachmentDisplayLabel(inst.Id)}] ALREADY EQUIPPED");
                    return;
                }

                ItemId newId = inst.Id;
                inst.StackCount -= 1;
                if (inst.StackCount <= 0)
                {
                    _grid.RemoveInstance(inst);
                }

                if (oldTier != ItemGrade.None)
                {
                    ItemId oldId = ScorchedItemCatalog.GetAttachmentItemId(attachSlot, oldTier);
                    if (oldId != ItemId.None)
                    {
                        _grid.TryAddItem(oldId, 1);
                    }
                    RaiseNotice($"⬆ EQUIPPED [{FormatAttachmentDisplayLabel(newId)}] // OLD [{FormatAttachmentDisplayLabel(oldId)}] MOVED TO INVENTORY");
                }
                else
                {
                    RaiseNotice($"EQUIPPED [{FormatAttachmentDisplayLabel(newId)}]");
                }

                wpnCtrl.SetEquippedAttachmentAuthoritative(attachSlot, newTier);
                SyncGridToNetworkVar();
                return;
            }

            var def = ScorchedItemCatalog.Instance != null ? ScorchedItemCatalog.Instance.GetDefinition(inst.Id) : null;
            if (def == null || !def.IsConsumable) return;

            switch (def.Category)
            {
                case ItemCategory.Water:
                    _thermalController?.RestoreHydrationAuthoritative(def.RestoreAmount);
                    NotifyConsumableAudio(ItemCategory.Water);
                    break;
                case ItemCategory.Bandage:
                    _healthController?.RestoreHealthAuthoritative(def.RestoreAmount);
                    NotifyConsumableAudio(ItemCategory.Bandage);
                    break;
                case ItemCategory.Food:
                    _playerMovement?.RestoreStaminaAuthoritative(def.RestoreAmount);
                    NotifyConsumableAudio(ItemCategory.Food);
                    break;
                default:
                    return;
            }

            inst.StackCount -= 1;
            if (inst.StackCount <= 0)
            {
                _grid.RemoveInstance(inst);
            }
            SyncGridToNetworkVar();
        }

        public void RequestDropItem(string guid)
        {
            if (string.IsNullOrEmpty(guid)) return;
            if (!IsSpawned || IsServer)
            {
                DropItemAuthoritative(guid);
            }
            else
            {
                DropItemServerRpc(guid);
            }
        }

        [Rpc(SendTo.Server, InvokePermission = RpcInvokePermission.Everyone)]
        private void DropItemServerRpc(string guid)
        {
            DropItemAuthoritative(guid);
        }

        private void DropItemAuthoritative(string guid)
        {
            var inst = _grid.FindByGuid(guid);
            if (inst == null) return;

            ItemId dropId = inst.Id;
            int dropCount = inst.StackCount;
            _grid.RemoveInstance(inst);
            SyncGridToNetworkVar();

            Vector3 forward = _playerMovement != null && _playerMovement.CameraTransform != null
                ? Vector3.ProjectOnPlane(_playerMovement.CameraTransform.forward, Vector3.up).normalized
                : transform.forward;
            if (forward.sqrMagnitude < 0.01f) forward = transform.forward;

            Vector3 spawnPos = transform.position + forward * _dropForwardDistance + Vector3.up * 0.65f;
            if (Physics.Raycast(spawnPos + Vector3.up * 1.5f, Vector3.down, out RaycastHit hit, 6f, ~0, QueryTriggerInteraction.Ignore))
            {
                spawnPos = hit.point + Vector3.up * 0.12f;
            }
            else if (Terrain.activeTerrain != null)
            {
                float ty = Terrain.activeTerrain.SampleHeight(spawnPos) + Terrain.activeTerrain.transform.position.y;
                spawnPos.y = ty + 0.15f;
            }

            SpawnWorldPickupAuthoritative(dropId, dropCount, spawnPos, Quaternion.Euler(0f, UnityEngine.Random.Range(0f, 360f), 0f));
        }

        public static WorldItemPickup SpawnWorldPickupAuthoritative(ItemId id, int count, Vector3 pos, Quaternion rot)
        {
            var def = ScorchedItemCatalog.Instance != null ? ScorchedItemCatalog.Instance.GetDefinition(id) : null;
            GameObject prefab = def != null ? def.WorldPickupPrefab : null;

            GameObject go;
            if (prefab != null)
            {
                go = Instantiate(prefab, pos, rot);
            }
            else
            {
                go = GameObject.CreatePrimitive(PrimitiveType.Cube);
                go.name = $"Pickup_{id}";
                go.transform.SetPositionAndRotation(pos, rot);
                go.transform.localScale = Vector3.one * 0.35f;
                go.AddComponent<WorldItemPickup>();
            }

            var pickup = go.GetComponent<WorldItemPickup>() ?? go.AddComponent<WorldItemPickup>();
            pickup.InitializeItem(id, count);

            var netObj = go.GetComponent<NetworkObject>();
            if (netObj != null && NetworkManager.Singleton != null && NetworkManager.Singleton.IsServer && !netObj.IsSpawned)
            {
                netObj.Spawn(true);
            }

            return pickup;
        }
        #endregion

        #region Crafting & Grade Synthesis
        public bool HasAllAK47Parts(out bool hasStock, out bool hasReceiver, out bool hasBarrel, out bool hasBolt, out int ammoCount)
        {
            hasStock = _grid.CountTotalAmount(ItemId.AK47_Stock) >= 1;
            hasReceiver = _grid.CountTotalAmount(ItemId.AK47_Receiver) >= 1;
            hasBarrel = _grid.CountTotalAmount(ItemId.AK47_Barrel) >= 1;
            hasBolt = _grid.CountTotalAmount(ItemId.AK47_Bolt) >= 1;
            ammoCount = _grid.CountTotalAmount(ItemId.Ammo_762);
            return hasStock && hasReceiver && hasBarrel && hasBolt && ammoCount >= 5;
        }

        public void RequestCraftAK47()
        {
            if (!IsSpawned || IsServer)
            {
                CraftAK47Authoritative();
            }
            else
            {
                CraftAK47ServerRpc();
            }
        }

        [Rpc(SendTo.Server, InvokePermission = RpcInvokePermission.Everyone)]
        private void CraftAK47ServerRpc()
        {
            CraftAK47Authoritative();
        }

        private void CraftAK47Authoritative()
        {
            if (_weaponController != null && _weaponController.IsWeaponEquipped)
            {
                RaiseNotice("AK-47 ALREADY ASSEMBLED!");
                return;
            }

            if (!HasAllAK47Parts(out _, out _, out _, out _, out int ammoTotal))
            {
                RaiseNotice("MISSING AK-47 PARTS OR < 5 AMMO!");
                return;
            }

            _grid.ConsumeAmount(ItemId.AK47_Stock, 1);
            _grid.ConsumeAmount(ItemId.AK47_Receiver, 1);
            _grid.ConsumeAmount(ItemId.AK47_Barrel, 1);
            _grid.ConsumeAmount(ItemId.AK47_Bolt, 1);

            TryEquipAK47Authoritative();
            NotifyCraftingSucceededAudio();
            RaiseNotice("AK-47 TACTICAL ASSEMBLED!");
        }

        private bool TryEquipAK47Authoritative()
        {
            var wpnCtrl = ResolveWeaponController();
            if (wpnCtrl == null || wpnCtrl.IsWeaponEquipped) return false;

            _localHasCraftedAK47 = true;
            if (IsSpawned && IsServer)
            {
                NetworkHasCraftedAK47.Value = true;
            }

            int ammoTotal = _grid.CountTotalAmount(ItemId.Ammo_762);
            int magLoad = Mathf.Min(wpnCtrl.EffectiveMagCapacity, ammoTotal);
            if (magLoad > 0)
            {
                _grid.ConsumeAmount(ItemId.Ammo_762, magLoad);
            }

            int remainingReserve = _grid.CountTotalAmount(ItemId.Ammo_762);
            _suppressAmmoSync = true;
            wpnCtrl.EquipCraftedAK47Authoritative(magLoad + remainingReserve);
            SyncGridToNetworkVar();
            _suppressAmmoSync = false;
            return true;
        }

        public bool CanSynthesize(ItemId inputId, out ItemId upgradedId)
        {
            // THE HERMIT modifier: Tier III loots and synthesis are disabled
            if (Scorched.Survival.ScorchedMatchModifierManager.IsModifierActive(Scorched.Survival.MatchModifierId.TheHermit))
            {
                upgradedId = ItemId.None;
                return false;
            }
            if (!ScorchedItemCatalog.CanSynthesizeUpgrade(inputId, out upgradedId))
            {
                return false;
            }
            return _grid.CountTotalAmount(inputId) >= 3;
        }

        public void RequestSynthesizeUpgrade(ItemId inputId)
        {
            if (inputId == ItemId.None) return;
            if (!IsSpawned || IsServer)
            {
                SynthesizeUpgradeAuthoritative(inputId);
            }
            else
            {
                SynthesizeUpgradeServerRpc((ushort)inputId);
            }
        }

        [Rpc(SendTo.Server, InvokePermission = RpcInvokePermission.Everyone)]
        private void SynthesizeUpgradeServerRpc(ushort rawId)
        {
            SynthesizeUpgradeAuthoritative((ItemId)rawId);
        }

        private void SynthesizeUpgradeAuthoritative(ItemId inputId)
        {
            if (Scorched.Survival.ScorchedMatchModifierManager.IsModifierActive(Scorched.Survival.MatchModifierId.TheHermit))
            {
                RaiseNotice("THE HERMIT ACTIVE // SYNTHESIS IS DISABLED THIS MATCH!");
                return;
            }
            if (!CanSynthesize(inputId, out ItemId upgradedId))
            {
                RaiseNotice("NEED 3 IDENTICAL ITEMS TO UPGRADE!");
                return;
            }

            // Snapshot compact state in case upgraded 1x2 / 2x2 doesn't fit cleanly
            string rollbackSnapshot = _grid.SerializeCompact();
            _grid.ConsumeAmount(inputId, 3);

            if (!_grid.TryAddItem(upgradedId, 1))
            {
                _grid.DeserializeCompact(rollbackSnapshot);
                SyncGridToNetworkVar();
                RaiseNotice("NOT ENOUGH SPACE FOR UPGRADED ITEM!");
                return;
            }

            SyncGridToNetworkVar();
            NotifyCraftingSucceededAudio();
            var upgradedDef = ScorchedItemCatalog.Instance != null ? ScorchedItemCatalog.Instance.GetDefinition(upgradedId) : null;
            string label = upgradedDef != null ? upgradedDef.DisplayName.ToUpperInvariant() : upgradedId.ToString().ToUpperInvariant();
            RaiseNotice($"UPGRADED: {label}");
        }

        private void NotifyCraftingSucceededAudio()
        {
            HasCraftedItemThisMatch = true;
            if (IsSpawned)
            {
                NotifyCraftingAudioOwnerRpc();
            }
            else
            {
                Scorched.Audio.ScorchedAudioManager.Instance?.PlayCraftingSFX();
            }
        }

        [Rpc(SendTo.Owner)]
        private void NotifyCraftingAudioOwnerRpc()
        {
            HasCraftedItemThisMatch = true;
            Scorched.Audio.ScorchedAudioManager.Instance?.PlayCraftingSFX();
        }

        public bool HasCraftedItemThisMatch { get; private set; }

        public void ResetMatchOnboardingTelemetry()
        {
            HasCraftedItemThisMatch = false;
        }

        /// <summary>
        /// True when the player's inventory currently holds any craftable/synthesizable resource or any of the 4 Gun Parts.
        /// </summary>
        public bool HasCollectedCraftableOrGunPart()
        {
            if (_grid == null || _grid.Items == null || _grid.Items.Count == 0) return false;
            var items = _grid.Items;
            for (int i = 0; i < items.Count; i++)
            {
                ItemId id = items[i].Id;
                if (id == ItemId.AK47_Stock ||
                    id == ItemId.AK47_Receiver ||
                    id == ItemId.AK47_Barrel ||
                    id == ItemId.AK47_Bolt)
                {
                    return true;
                }
                if (ScorchedItemCatalog.CanSynthesizeUpgrade(id, out _))
                {
                    return true;
                }
            }
            return false;
        }

        private void NotifyConsumableAudio(ItemCategory category)
        {
            if (IsSpawned)
            {
                NotifyConsumableAudioOwnerRpc((byte)category);
            }
            else
            {
                PlayLocalConsumableAudio(category);
            }
        }

        [Rpc(SendTo.Owner)]
        private void NotifyConsumableAudioOwnerRpc(byte categoryByte)
        {
            PlayLocalConsumableAudio((ItemCategory)categoryByte);
        }

        private static void PlayLocalConsumableAudio(ItemCategory category)
        {
            switch (category)
            {
                case ItemCategory.Water:
                    Scorched.Audio.ScorchedAudioManager.Instance?.PlayDrinkSFX();
                    break;
                case ItemCategory.Food:
                    Scorched.Audio.ScorchedAudioManager.Instance?.PlayEatSFX();
                    break;
                case ItemCategory.Bandage:
                    Scorched.Audio.ScorchedAudioManager.Instance?.PlayBandageSFX();
                    break;
            }
        }

        private void NotifyItemPickupAudio()
        {
            if (IsSpawned)
            {
                NotifyItemPickupAudioOwnerRpc();
            }
            else
            {
                Scorched.Audio.ScorchedAudioManager.Instance?.PlayItemPickupSFX();
            }
        }

        [Rpc(SendTo.Owner)]
        private void NotifyItemPickupAudioOwnerRpc()
        {
            Scorched.Audio.ScorchedAudioManager.Instance?.PlayItemPickupSFX();
        }

        public void RequestOpenContainer(LootContainerInteractable container)
        {
            if (container == null) return;
            if (!IsSpawned || IsServer)
            {
                container.TryExecuteOpenFromPlayerRpc(this);
                return;
            }

            if (container.NetworkObject != null && container.IsSpawned)
            {
                RequestOpenContainerServerRpc(container.NetworkObject);
            }
        }

        [Rpc(SendTo.Server, InvokePermission = RpcInvokePermission.Everyone)]
        private void RequestOpenContainerServerRpc(NetworkObjectReference containerRef)
        {
            if (containerRef.TryGet(out NetworkObject netObj) && netObj != null)
            {
                netObj.GetComponent<LootContainerInteractable>()?.TryExecuteOpenFromPlayerRpc(this);
            }
        }

        public void RequestTakeContainerItem(LootContainerInteractable container, string entryGuid)
        {
            if (container == null || string.IsNullOrEmpty(entryGuid)) return;
            if (!IsSpawned || IsServer)
            {
                container.TryExecuteTakeItemFromPlayerRpc(this, entryGuid);
                return;
            }

            if (container.NetworkObject != null && container.IsSpawned)
            {
                RequestTakeContainerItemServerRpc(container.NetworkObject, entryGuid);
            }
        }

        [Rpc(SendTo.Server, InvokePermission = RpcInvokePermission.Everyone)]
        private void RequestTakeContainerItemServerRpc(NetworkObjectReference containerRef, string entryGuid)
        {
            if (containerRef.TryGet(out NetworkObject netObj) && netObj != null)
            {
                netObj.GetComponent<LootContainerInteractable>()?.TryExecuteTakeItemFromPlayerRpc(this, entryGuid);
            }
        }

        public void RequestLootAllContainer(LootContainerInteractable container)
        {
            if (container == null) return;
            if (!IsSpawned || IsServer)
            {
                container.TryExecuteLootAllFromPlayerRpc(this);
                return;
            }

            if (container.NetworkObject != null && container.IsSpawned)
            {
                RequestLootAllContainerServerRpc(container.NetworkObject);
            }
        }

        [Rpc(SendTo.Server, InvokePermission = RpcInvokePermission.Everyone)]
        private void RequestLootAllContainerServerRpc(NetworkObjectReference containerRef)
        {
            if (containerRef.TryGet(out NetworkObject netObj) && netObj != null)
            {
                netObj.GetComponent<LootContainerInteractable>()?.TryExecuteLootAllFromPlayerRpc(this);
            }
        }
        #endregion
    }
}
