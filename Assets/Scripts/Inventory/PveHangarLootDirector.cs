using System;
using System.Collections.Generic;
using Unity.Netcode;
using UnityEngine;

namespace Scorched.Inventory
{
    /// <summary>
    /// Server-authoritative match director for PVE Hangar randomized loot subsets.
    /// Ensures each hangar (Weaponry, Medicine, Food, Water) activates only a balanced,
    /// freshly randomized subset of its interior props per match while leaving remaining props
    /// as non-highlighted decoration geometry.
    /// </summary>
    [DisallowMultipleComponent]
    public class PveHangarLootDirector : NetworkBehaviour
    {
        public static PveHangarLootDirector Instance { get; private set; }

        [Serializable]
        public class HangarBayPool
        {
            public string BayName;
            [Min(0)] public int MinActiveInBay = 3;
            [Min(1)] public int MaxActiveInBay = 5;
            public List<LootContainerInteractable> Candidates = new List<LootContainerInteractable>();
        }

        [Serializable]
        public class HangarLootGroup
        {
            public string GroupName;
            public LootDistrictType DistrictType = LootDistrictType.Storage;
            [Min(1)] public int MinActiveInGroup = 4;
            [Min(1)] public int MaxActiveInGroup = 6;
            [Min(0.5f)] public float PreferredMinSpacing = 3.5f;
            public List<HangarBayPool> Bays = new List<HangarBayPool>();
        }

        [SerializeField] private List<HangarLootGroup> _hangarGroups = new List<HangarLootGroup>();

        private bool _hasRolledInitialSubset;
        private System.Random _rng;

        public IReadOnlyList<HangarLootGroup> HangarGroups => _hangarGroups;

        private void Awake()
        {
            if (Instance != null && Instance != this)
            {
                Destroy(this);
                return;
            }
            Instance = this;
        }

        public override void OnDestroy()
        {
            if (Instance == this) Instance = null;
            base.OnDestroy();
        }

        public override void OnNetworkSpawn()
        {
            base.OnNetworkSpawn();
            if (IsServer)
            {
                RollActiveContainersAuthoritative();
            }
        }

        private void Start()
        {
            if (!IsSpawned && !_hasRolledInitialSubset)
            {
                RollActiveContainersAuthoritative();
            }
        }

        public void SetHangarGroups(List<HangarLootGroup> groups)
        {
            _hangarGroups = groups ?? new List<HangarLootGroup>();
        }

        /// <summary>
        /// Server/offline authoritative roll: disables all candidates in every hangar group,
        /// then selects a fresh spatially well-spread random subset inside each bay/hangar.
        /// </summary>
        public void RollActiveContainersAuthoritative(int? optionalSeed = null)
        {
            if (IsSpawned && !IsServer) return;
            if (_hangarGroups == null || _hangarGroups.Count == 0) return;

            int seed = optionalSeed ?? (System.Environment.TickCount ^ Guid.NewGuid().GetHashCode());
            _rng = new System.Random(seed);
            _hasRolledInitialSubset = true;

            var selectedGlobal = new HashSet<LootContainerInteractable>();

            for (int g = 0; g < _hangarGroups.Count; g++)
            {
                HangarLootGroup group = _hangarGroups[g];
                if (group == null || group.Bays == null || group.Bays.Count == 0) continue;

                // Ensure every candidate starts disabled & stamped with the hangar's strict district table.
                int totalCandidates = 0;
                for (int b = 0; b < group.Bays.Count; b++)
                {
                    HangarBayPool bay = group.Bays[b];
                    if (bay == null || bay.Candidates == null) continue;
                    for (int c = 0; c < bay.Candidates.Count; c++)
                    {
                        LootContainerInteractable container = bay.Candidates[c];
                        if (container == null) continue;
                        container.SetDistrictType(group.DistrictType);
                        container.SetMatchLootEnabledAuthoritative(false);
                        totalCandidates++;
                    }
                }

                if (totalCandidates == 0) continue;

                var groupSelected = new List<LootContainerInteractable>(group.Bays.Count * 5);

                // Select strictly [MinActiveInBay .. MaxActiveInBay] (3..5) randomized containers per individual hangar bay.
                for (int b = 0; b < group.Bays.Count; b++)
                {
                    HangarBayPool bay = group.Bays[b];
                    if (bay == null || bay.Candidates == null || bay.Candidates.Count == 0) continue;

                    var shuffled = BuildShuffledValidList(bay.Candidates);
                    int minForBay = Mathf.Clamp(bay.MinActiveInBay, 0, shuffled.Count);
                    int maxForBay = Mathf.Clamp(Mathf.Max(minForBay, bay.MaxActiveInBay), minForBay, shuffled.Count);
                    int desiredBayCount = _rng.Next(minForBay, maxForBay + 1);

                    // THE TOWER modifier: Hangars have increased integrity, but fewer lootable crates inside them (1..2 per bay)
                    if (Scorched.Survival.ScorchedMatchModifierManager.IsModifierActive(Scorched.Survival.MatchModifierId.TheTower))
                    {
                        desiredBayCount = Mathf.Clamp(Mathf.CeilToInt(desiredBayCount * 0.45f), 1, Mathf.Min(2, shuffled.Count));
                    }

                    var baySelected = new List<LootContainerInteractable>(desiredBayCount);

                    // Pass 1: Spatially well-spaced picks inside this hangar bay
                    for (int i = 0; i < shuffled.Count && baySelected.Count < desiredBayCount; i++)
                    {
                        LootContainerInteractable cand = shuffled[i];
                        if (selectedGlobal.Contains(cand)) continue;
                        if (!IsSpacedFromSelection(cand, baySelected, group.PreferredMinSpacing)) continue;
                        baySelected.Add(cand);
                        selectedGlobal.Add(cand);
                    }

                    // Pass 2: Relaxed spacing fallback inside this bay to hit desiredBayCount cleanly
                    for (int i = 0; i < shuffled.Count && baySelected.Count < desiredBayCount; i++)
                    {
                        LootContainerInteractable cand = shuffled[i];
                        if (selectedGlobal.Contains(cand)) continue;
                        if (!IsSpacedFromSelection(cand, baySelected, group.PreferredMinSpacing * 0.55f)) continue;
                        baySelected.Add(cand);
                        selectedGlobal.Add(cand);
                    }

                    // Pass 3: Guaranteed count fallback inside this bay
                    for (int i = 0; i < shuffled.Count && baySelected.Count < desiredBayCount; i++)
                    {
                        LootContainerInteractable cand = shuffled[i];
                        if (selectedGlobal.Contains(cand)) continue;
                        baySelected.Add(cand);
                        selectedGlobal.Add(cand);
                    }

                    groupSelected.AddRange(baySelected);
                }

                for (int i = 0; i < groupSelected.Count; i++)
                {
                    groupSelected[i].SetMatchLootEnabledAuthoritative(true);
                }
            }
        }

        private List<LootContainerInteractable> BuildShuffledValidList(List<LootContainerInteractable> source)
        {
            var list = new List<LootContainerInteractable>(source.Count);
            for (int i = 0; i < source.Count; i++)
            {
                if (source[i] != null) list.Add(source[i]);
            }
            ShuffleList(list);
            return list;
        }

        private void ShuffleList<T>(List<T> list)
        {
            for (int i = list.Count - 1; i > 0; i--)
            {
                int j = _rng.Next(0, i + 1);
                (list[i], list[j]) = (list[j], list[i]);
            }
        }

        private static bool IsSpacedFromSelection(LootContainerInteractable candidate, List<LootContainerInteractable> existing, float minSpacing)
        {
            if (candidate == null || minSpacing <= 0.01f) return true;
            float minSq = minSpacing * minSpacing;
            Vector3 p = candidate.transform.position;
            for (int i = 0; i < existing.Count; i++)
            {
                LootContainerInteractable other = existing[i];
                if (other == null) continue;
                Vector3 d = other.transform.position - p;
                d.y = 0f;
                if (d.sqrMagnitude < minSq) return false;
            }
            return true;
        }
    }
}
