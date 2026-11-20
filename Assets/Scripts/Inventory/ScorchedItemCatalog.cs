using System.Collections.Generic;
using UnityEngine;

namespace Scorched.Inventory
{
    /// <summary>
    /// Central item catalog loaded from Resources/ScorchedItemCatalog.asset.
    /// Shared across server, clients, containers, crafting, and the Cabal 6x5 inventory grid.
    /// </summary>
    [CreateAssetMenu(fileName = "ScorchedItemCatalog", menuName = "SCORCHED/Item Catalog")]
    public class ScorchedItemCatalog : ScriptableObject
    {
        private static ScorchedItemCatalog _instance;
        public static ScorchedItemCatalog Instance
        {
            get
            {
                if (_instance == null)
                {
                    _instance = Resources.Load<ScorchedItemCatalog>("ScorchedItemCatalog");
                }
                return _instance;
            }
        }

        [Header("UI Sprites")]
        public Sprite RadialProgressRingSprite;
        public Sprite CabalSlotCellSprite;

        [Header("Item Definitions")]
        public List<ItemDefinition> Items = new List<ItemDefinition>();

        private Dictionary<ItemId, ItemDefinition> _lookup;

        private void OnEnable()
        {
            RebuildLookup();
        }

        public void RebuildLookup()
        {
            _lookup = new Dictionary<ItemId, ItemDefinition>(Items.Count);
            for (int i = 0; i < Items.Count; i++)
            {
                if (Items[i] != null && Items[i].Id != ItemId.None)
                {
                    _lookup[Items[i].Id] = Items[i];
                }
            }
        }

        public ItemDefinition GetDefinition(ItemId id)
        {
            if (_lookup == null || _lookup.Count != Items.Count)
            {
                RebuildLookup();
            }
            return _lookup != null && _lookup.TryGetValue(id, out var def) ? def : null;
        }

        public static bool IsAK47Part(ItemId id)
        {
            return id == ItemId.AK47_Receiver ||
                   id == ItemId.AK47_Barrel ||
                   id == ItemId.AK47_Stock ||
                   id == ItemId.AK47_Bolt;
        }

        public static bool IsAttachment(ItemId id)
        {
            return TryGetAttachmentSlotAndTier(id, out _, out _);
        }

        public static bool TryGetAttachmentSlotAndTier(ItemId id, out ItemCategory slot, out ItemGrade tier)
        {
            switch (id)
            {
                case ItemId.Scope_Poor: slot = ItemCategory.Scope; tier = ItemGrade.Poor; return true;
                case ItemId.Scope_Good: slot = ItemCategory.Scope; tier = ItemGrade.Good; return true;
                case ItemId.Scope_Great: slot = ItemCategory.Scope; tier = ItemGrade.Great; return true;
                case ItemId.Stabilizer_Poor: slot = ItemCategory.Stabilizer; tier = ItemGrade.Poor; return true;
                case ItemId.Stabilizer_Good: slot = ItemCategory.Stabilizer; tier = ItemGrade.Good; return true;
                case ItemId.Stabilizer_Great: slot = ItemCategory.Stabilizer; tier = ItemGrade.Great; return true;
                case ItemId.Magazine_Poor: slot = ItemCategory.Magazine; tier = ItemGrade.Poor; return true;
                case ItemId.Magazine_Good: slot = ItemCategory.Magazine; tier = ItemGrade.Good; return true;
                case ItemId.Magazine_Great: slot = ItemCategory.Magazine; tier = ItemGrade.Great; return true;
                default:
                    slot = ItemCategory.Water;
                    tier = ItemGrade.None;
                    return false;
            }
        }

        public static ItemId GetAttachmentItemId(ItemCategory slot, ItemGrade tier)
        {
            return (slot, tier) switch
            {
                (ItemCategory.Scope, ItemGrade.Poor) => ItemId.Scope_Poor,
                (ItemCategory.Scope, ItemGrade.Good) => ItemId.Scope_Good,
                (ItemCategory.Scope, ItemGrade.Great) => ItemId.Scope_Great,
                (ItemCategory.Stabilizer, ItemGrade.Poor) => ItemId.Stabilizer_Poor,
                (ItemCategory.Stabilizer, ItemGrade.Good) => ItemId.Stabilizer_Good,
                (ItemCategory.Stabilizer, ItemGrade.Great) => ItemId.Stabilizer_Great,
                (ItemCategory.Magazine, ItemGrade.Poor) => ItemId.Magazine_Poor,
                (ItemCategory.Magazine, ItemGrade.Good) => ItemId.Magazine_Good,
                (ItemCategory.Magazine, ItemGrade.Great) => ItemId.Magazine_Great,
                _ => ItemId.None
            };
        }

        public static bool CanSynthesizeUpgrade(ItemId inputId, out ItemId resultId)
        {
            var inst = Instance;
            if (inst != null)
            {
                var def = inst.GetDefinition(inputId);
                if (def != null && def.UpgradesToId != ItemId.None)
                {
                    resultId = def.UpgradesToId;
                    return true;
                }
            }

            resultId = inputId switch
            {
                ItemId.Water_Poor => ItemId.Water_Good,
                ItemId.Water_Good => ItemId.Water_Great,
                ItemId.Food_Poor => ItemId.Food_Good,
                ItemId.Food_Good => ItemId.Food_Great,
                ItemId.Bandage_Poor => ItemId.Bandage_Good,
                ItemId.Bandage_Good => ItemId.Bandage_Great,
                ItemId.Scope_Poor => ItemId.Scope_Good,
                ItemId.Scope_Good => ItemId.Scope_Great,
                ItemId.Stabilizer_Poor => ItemId.Stabilizer_Good,
                ItemId.Stabilizer_Good => ItemId.Stabilizer_Great,
                ItemId.Magazine_Poor => ItemId.Magazine_Good,
                ItemId.Magazine_Good => ItemId.Magazine_Great,
                _ => ItemId.None
            };
            return resultId != ItemId.None;
        }
    }
}

