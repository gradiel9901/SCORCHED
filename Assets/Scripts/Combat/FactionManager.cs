using System;
using System.Collections.Generic;
using Unity.Collections;
using Unity.Netcode;
using UnityEngine;
using Scorched.Inventory;

namespace Scorched.Combat
{
    public enum FactionResourceCategory : byte
    {
        Food = 0,
        Water = 1,
        Bandage = 2,
        Ammo = 3
    }

    public enum MatchEndReason : byte
    {
        None = 0,
        FactionQuotaReached = 1,
        EndlessAllPlayersDead = 2,
        PveAllHangarsDestroyed = 3,
        PveAllPlayersDead = 4
    }

    [Serializable]
    public struct FactionResourceProgress : INetworkSerializable, IEquatable<FactionResourceProgress>
    {
        public float FoodScore;
        public float WaterScore;
        public float BandageScore;
        public float AmmoScore;

        public float TotalScore => FoodScore + WaterScore + BandageScore + AmmoScore;

        public void AddScore(FactionResourceCategory category, float delta)
        {
            switch (category)
            {
                case FactionResourceCategory.Food: FoodScore += delta; break;
                case FactionResourceCategory.Water: WaterScore += delta; break;
                case FactionResourceCategory.Bandage: BandageScore += delta; break;
                case FactionResourceCategory.Ammo: AmmoScore += delta; break;
            }
        }

        public float GetScore(FactionResourceCategory category) => category switch
        {
            FactionResourceCategory.Food => FoodScore,
            FactionResourceCategory.Water => WaterScore,
            FactionResourceCategory.Bandage => BandageScore,
            FactionResourceCategory.Ammo => AmmoScore,
            _ => 0f
        };

        public void NetworkSerialize<T>(BufferSerializer<T> serializer) where T : IReaderWriter
        {
            serializer.SerializeValue(ref FoodScore);
            serializer.SerializeValue(ref WaterScore);
            serializer.SerializeValue(ref BandageScore);
            serializer.SerializeValue(ref AmmoScore);
        }

        public bool Equals(FactionResourceProgress other)
        {
            return Mathf.Approximately(FoodScore, other.FoodScore)
                && Mathf.Approximately(WaterScore, other.WaterScore)
                && Mathf.Approximately(BandageScore, other.BandageScore)
                && Mathf.Approximately(AmmoScore, other.AmmoScore);
        }
    }

    [Serializable]
    public struct PlayerExtractionEntry : INetworkSerializable, IEquatable<PlayerExtractionEntry>
    {
        public ulong ClientId;
        public byte FactionId;
        public FixedString32Bytes PlayerName;
        public float FoodScore;
        public float WaterScore;
        public float BandageScore;
        public float AmmoScore;
        public int DeliveredItemsCount;

        public float TotalScore => FoodScore + WaterScore + BandageScore + AmmoScore;

        public void NetworkSerialize<T>(BufferSerializer<T> serializer) where T : IReaderWriter
        {
            serializer.SerializeValue(ref ClientId);
            serializer.SerializeValue(ref FactionId);
            serializer.SerializeValue(ref PlayerName);
            serializer.SerializeValue(ref FoodScore);
            serializer.SerializeValue(ref WaterScore);
            serializer.SerializeValue(ref BandageScore);
            serializer.SerializeValue(ref AmmoScore);
            serializer.SerializeValue(ref DeliveredItemsCount);
        }

        public bool Equals(PlayerExtractionEntry other)
        {
            return ClientId == other.ClientId
                && FactionId == other.FactionId
                && PlayerName.Equals(other.PlayerName)
                && Mathf.Approximately(FoodScore, other.FoodScore)
                && Mathf.Approximately(WaterScore, other.WaterScore)
                && Mathf.Approximately(BandageScore, other.BandageScore)
                && Mathf.Approximately(AmmoScore, other.AmmoScore)
                && DeliveredItemsCount == other.DeliveredItemsCount;
        }
    }

    /// <summary>
    /// Server-authoritative Faction Extraction Ledger synced across all clients.
    /// Aggregates delivered Food, Water, Bandage, and 7.62 Ammo across all 5 Extraction Pads,
    /// scores item tiers precisely (Poor=1.0, Good=3.5, Great=12.0, Ammo=0.2/round), and triggers
    /// the Faction Victory sequence upon reaching the match quota.
    /// </summary>
    [DisallowMultipleComponent]
    public class FactionManager : NetworkBehaviour
    {
        public static FactionManager Instance { get; private set; }

        public const byte FactionCoalitionId = 0;
        public const byte FactionSyndicateId = 1;
        public const byte NoWinningFaction = 255;
        public const ulong NoWinningClient = ulong.MaxValue;

        [Header("Extraction Match Quota")]
        [SerializeField] private float _factionVictoryQuota = 1000f;
        [SerializeField] private float _categoryVisualTarget = 250f;

        [Header("Dynamic Extraction Pad Lifecycle")]
        [SerializeField] private int _targetConcurrentOpenPads = 5;
        [SerializeField] private float _initialPadOpenDelay = 30.0f;
        [SerializeField] private float _padOpenInterval = 60.0f;

        private float _padDirectorTimer = 30.0f;
        private readonly List<ExtractionPadInteractable> _closedPadScratch = new List<ExtractionPadInteractable>();

        public float InitialPadOpenDelay => _initialPadOpenDelay;
        public float PadOpenInterval => _padOpenInterval;
        public float PadDirectorTimerRemaining => _padDirectorTimer;

        private readonly NetworkVariable<FactionResourceProgress> _coalitionProgress =
            new NetworkVariable<FactionResourceProgress>(default, NetworkVariableReadPermission.Everyone, NetworkVariableWritePermission.Server);

        private readonly NetworkVariable<FactionResourceProgress> _syndicateProgress =
            new NetworkVariable<FactionResourceProgress>(default, NetworkVariableReadPermission.Everyone, NetworkVariableWritePermission.Server);

        private readonly NetworkVariable<byte> _winningFactionId =
            new NetworkVariable<byte>(NoWinningFaction, NetworkVariableReadPermission.Everyone, NetworkVariableWritePermission.Server);

        private readonly NetworkVariable<bool> _matchEnded =
            new NetworkVariable<bool>(false, NetworkVariableReadPermission.Everyone, NetworkVariableWritePermission.Server);

        private readonly NetworkVariable<byte> _matchEndReason =
            new NetworkVariable<byte>((byte)MatchEndReason.None, NetworkVariableReadPermission.Everyone, NetworkVariableWritePermission.Server);

        private readonly NetworkVariable<ulong> _winnerClientId =
            new NetworkVariable<ulong>(NoWinningClient, NetworkVariableReadPermission.Everyone, NetworkVariableWritePermission.Server);

        private readonly NetworkVariable<float> _winnerDeliveryScore =
            new NetworkVariable<float>(0f, NetworkVariableReadPermission.Everyone, NetworkVariableWritePermission.Server);

        private readonly NetworkVariable<int> _winnerDeliveryItemCount =
            new NetworkVariable<int>(0, NetworkVariableReadPermission.Everyone, NetworkVariableWritePermission.Server);

        private readonly NetworkVariable<FixedString128Bytes> _winnerNamesSummary =
            new NetworkVariable<FixedString128Bytes>(default, NetworkVariableReadPermission.Everyone, NetworkVariableWritePermission.Server);

        private NetworkList<PlayerExtractionEntry> _playerEntries;

        // Offline/standalone fallback ledger so UI & tests still operate if NGO isn't spawned
        private FactionResourceProgress _offlineCoalitionProgress;
        private FactionResourceProgress _offlineSyndicateProgress;
        private readonly List<PlayerExtractionEntry> _offlineEntries = new List<PlayerExtractionEntry>();
        private byte _offlineWinningFaction = NoWinningFaction;
        private bool _offlineMatchEnded;
        private MatchEndReason _offlineMatchEndReason = MatchEndReason.None;
        private ulong _offlineWinnerClientId = NoWinningClient;
        private float _offlineWinnerDeliveryScore;
        private int _offlineWinnerDeliveryItemCount;
        private FixedString128Bytes _offlineWinnerNamesSummary;
        private bool _localEndlessOutcomeProcessed;
        private bool _localMatchProgressionAwarded;
        private readonly List<PlayerExtractionEntry> _rankedScratch = new List<PlayerExtractionEntry>();

        public float VictoryQuota => Mathf.Max(1f, _factionVictoryQuota);
        public float CategoryVisualTarget => Mathf.Max(1f, _categoryVisualTarget);
        public byte WinningFactionId => IsSpawned ? _winningFactionId.Value : _offlineWinningFaction;
        public bool HasWinner => WinningFactionId != NoWinningFaction;
        public bool IsMatchEnded => IsSpawned ? _matchEnded.Value : _offlineMatchEnded;
        public MatchEndReason CurrentMatchEndReason => IsSpawned ? (MatchEndReason)_matchEndReason.Value : _offlineMatchEndReason;
        public ulong WinningClientId => IsSpawned ? _winnerClientId.Value : _offlineWinnerClientId;
        public float WinningDeliveryScore => IsSpawned ? _winnerDeliveryScore.Value : _offlineWinnerDeliveryScore;
        public int WinningDeliveryItemCount => IsSpawned ? _winnerDeliveryItemCount.Value : _offlineWinnerDeliveryItemCount;
        public string WinnerNamesSummary => (IsSpawned ? _winnerNamesSummary.Value : _offlineWinnerNamesSummary).ToString();

        public event Action OnFactionProgressUpdated;
        public event Action<byte, string, float> OnFactionVictoryTriggered;
        public event Action OnMatchEnded;

        private void Awake()
        {
            if (Instance != null && Instance != this)
            {
                Destroy(this);
                return;
            }
            Instance = this;
            _playerEntries = new NetworkList<PlayerExtractionEntry>();
            _padDirectorTimer = _initialPadOpenDelay;
        }

        public override void OnDestroy()
        {
            if (Instance == this) Instance = null;
            base.OnDestroy();
        }

        public override void OnNetworkSpawn()
        {
            base.OnNetworkSpawn();
            _localEndlessOutcomeProcessed = false;
            ScorchedInputGates.IsMatchEnded = _matchEnded.Value;
            _coalitionProgress.OnValueChanged += HandleProgressVarChanged;
            _syndicateProgress.OnValueChanged += HandleProgressVarChanged;
            _winningFactionId.OnValueChanged += HandleWinnerChanged;
            _matchEnded.OnValueChanged += HandleMatchEndedChanged;
            if (_playerEntries != null)
            {
                _playerEntries.OnListChanged += HandlePlayerListChanged;
            }

            if (IsServer)
            {
                _padDirectorTimer = _initialPadOpenDelay;
                var nm = NetworkManager.Singleton;
                if (nm != null)
                {
                    nm.OnClientConnectedCallback += HandleClientConnected;
                    nm.OnClientDisconnectCallback += HandleClientDisconnected;
                    foreach (var clientId in nm.ConnectedClientsIds)
                    {
                        EnsurePlayerEntryOnServer(clientId);
                    }
                }
            }

            OnFactionProgressUpdated?.Invoke();
        }

        public override void OnNetworkDespawn()
        {
            _coalitionProgress.OnValueChanged -= HandleProgressVarChanged;
            _syndicateProgress.OnValueChanged -= HandleProgressVarChanged;
            _winningFactionId.OnValueChanged -= HandleWinnerChanged;
            _matchEnded.OnValueChanged -= HandleMatchEndedChanged;
            if (_playerEntries != null)
            {
                _playerEntries.OnListChanged -= HandlePlayerListChanged;
            }

            if (IsServer && NetworkManager.Singleton != null)
            {
                NetworkManager.Singleton.OnClientConnectedCallback -= HandleClientConnected;
                NetworkManager.Singleton.OnClientDisconnectCallback -= HandleClientDisconnected;
            }
            ScorchedInputGates.IsMatchEnded = false;
            _localEndlessOutcomeProcessed = false;
            base.OnNetworkDespawn();
        }

        private void HandleProgressVarChanged(FactionResourceProgress prev, FactionResourceProgress next)
        {
            OnFactionProgressUpdated?.Invoke();
        }

        private void HandleWinnerChanged(byte prev, byte next)
        {
            if (next != NoWinningFaction)
            {
                string fName = GetFactionDisplayName(next);
                float total = GetFactionProgress(next).TotalScore;
                OnFactionVictoryTriggered?.Invoke(next, fName, total);
            }
            OnFactionProgressUpdated?.Invoke();
        }

        private void HandleMatchEndedChanged(bool prev, bool next)
        {
            ScorchedInputGates.IsMatchEnded = next;
            if (!next)
            {
                _localEndlessOutcomeProcessed = false;
                OnFactionProgressUpdated?.Invoke();
                return;
            }

            bool isMonsoon = Scorched.Survival.HeatwaveHazardManager.Instance != null && Scorched.Survival.HeatwaveHazardManager.Instance.IsMonsoonMode;
            HandleLocalMatchEndedVisuals(
                _winnerClientId.Value,
                _winnerDeliveryScore.Value,
                _winnerDeliveryItemCount.Value,
                _winnerNamesSummary.Value.ToString(),
                isMonsoon);
            OnFactionProgressUpdated?.Invoke();
        }

        private void HandlePlayerListChanged(NetworkListEvent<PlayerExtractionEntry> changeEvent)
        {
            OnFactionProgressUpdated?.Invoke();
        }

        private void HandleClientConnected(ulong clientId)
        {
            if (IsServer) EnsurePlayerEntryOnServer(clientId);
        }

        private void HandleClientDisconnected(ulong clientId)
        {
            if (!IsServer) return;
            if (_playerEntries != null)
            {
                for (int i = _playerEntries.Count - 1; i >= 0; i--)
                {
                    if (_playerEntries[i].ClientId == clientId)
                    {
                        _playerEntries.RemoveAt(i);
                    }
                }
            }

            // If the disconnecting client was the last Alive/Downed survivor during an Endless event,
            // check whether all remaining players are now Dead and end the match immediately.
            EvaluateEndlessAllPlayersDeadAuthoritative(ignoringClientId: clientId);
            EvaluatePveAllPlayersDeadAuthoritative(ignoringClientId: clientId);
        }

        public static string GetFactionDisplayName(byte factionId)
        {
            return factionId == FactionSyndicateId
                ? "WASTELAND SYNDICATE"
                : "ADMINISTRATIVE COALITION";
        }

        public byte GetPlayerFactionId(ulong clientId)
        {
            var mm = NetworkMatchManager.Instance;
            if (mm != null && mm.IsTeamMatch)
            {
                int team = mm.GetPlayerTeam(clientId);
                return team == 1 ? FactionSyndicateId : FactionCoalitionId;
            }
            // In default Coalition / FFA mode, players align with Administrative Coalition progression ledger
            return FactionCoalitionId;
        }

        public FactionResourceProgress GetFactionProgress(byte factionId)
        {
            if (!IsSpawned)
            {
                return factionId == FactionSyndicateId ? _offlineSyndicateProgress : _offlineCoalitionProgress;
            }
            return factionId == FactionSyndicateId ? _syndicateProgress.Value : _coalitionProgress.Value;
        }

        public void CopyPlayerEntries(List<PlayerExtractionEntry> results)
        {
            results.Clear();
            if (!IsSpawned || _playerEntries == null)
            {
                results.AddRange(_offlineEntries);
                return;
            }

            for (int i = 0; i < _playerEntries.Count; i++)
            {
                results.Add(_playerEntries[i]);
            }
        }

        /// <summary>
        /// Populates <paramref name="results"/> sorted descending by TotalScore, then DeliveredItemsCount, then ClientId ascending.
        /// </summary>
        public void GetRankedPlayerEntries(List<PlayerExtractionEntry> results)
        {
            CopyPlayerEntries(results);
            results.Sort(CompareEntriesByExtractionRank);
        }

        public static int CompareEntriesByExtractionRank(PlayerExtractionEntry a, PlayerExtractionEntry b)
        {
            float diff = b.TotalScore - a.TotalScore;
            if (Mathf.Abs(diff) >= 0.001f)
            {
                return diff > 0f ? 1 : -1;
            }

            int itemCmp = b.DeliveredItemsCount.CompareTo(a.DeliveredItemsCount);
            if (itemCmp != 0) return itemCmp;

            return a.ClientId.CompareTo(b.ClientId);
        }

        public static bool HasPositiveDelivery(in PlayerExtractionEntry entry)
        {
            return entry.TotalScore > 0.001f || entry.DeliveredItemsCount > 0;
        }

        public static bool IsExactDeliveryTie(in PlayerExtractionEntry a, in PlayerExtractionEntry b)
        {
            return Mathf.Abs(a.TotalScore - b.TotalScore) < 0.001f &&
                   a.DeliveredItemsCount == b.DeliveredItemsCount;
        }

        public bool IsWinningDeliveryClient(ulong clientId, List<PlayerExtractionEntry> rankedEntries)
        {
            if (rankedEntries == null || rankedEntries.Count == 0) return false;
            var top = rankedEntries[0];
            if (!HasPositiveDelivery(top)) return false;

            for (int i = 0; i < rankedEntries.Count; i++)
            {
                if (!IsExactDeliveryTie(rankedEntries[i], top)) break;
                if (rankedEntries[i].ClientId == clientId) return true;
            }
            return false;
        }

        public static string ResolveEntryDisplayName(in PlayerExtractionEntry entry)
        {
            if (Scorched.Backend.ScorchedFirebaseManager.Instance != null &&
                Scorched.Backend.ScorchedFirebaseManager.Instance.TryGetConnectedPlayerSummary(entry.ClientId, out var cloudSum) &&
                !string.IsNullOrWhiteSpace(cloudSum.displayName))
            {
                return cloudSum.displayName.Trim();
            }

            string stored = entry.PlayerName.ToString();
            if (!string.IsNullOrWhiteSpace(stored))
            {
                return stored.Trim();
            }

            return $"SURVIVOR {entry.ClientId + 1}";
        }

        /// <summary>
        /// Authoritative extraction whitelist: ONLY Food, Water, Bandages, and 7.62mm Ammo
        /// may ever be delivered to Faction Extraction Pads. Gun Parts, Weapons, and Attachments
        /// (Scopes, Stabilizers, Magazines) are permanently blocked.
        /// </summary>
        public static bool IsDeliverableExtractionResource(ItemCategory category)
        {
            return category == ItemCategory.Food ||
                   category == ItemCategory.Water ||
                   category == ItemCategory.Bandage ||
                   category == ItemCategory.Ammo;
        }

        public static bool IsDeliverableExtractionResource(ItemId itemId)
        {
            if (itemId == ItemId.None) return false;
            if (ScorchedItemCatalog.IsAK47Part(itemId) || ScorchedItemCatalog.IsAttachment(itemId) || itemId == ItemId.Weapon_AK47)
            {
                return false;
            }
            var def = ScorchedItemCatalog.Instance != null ? ScorchedItemCatalog.Instance.GetDefinition(itemId) : null;
            ItemCategory itemCategory = def != null ? def.Category : InferCategoryFromId(itemId);
            return IsDeliverableExtractionResource(itemCategory);
        }

        /// <summary>
        /// Evaluates whether an item can be deposited into an Extraction Pad and computes its exact score delta.
        /// Poor = +1.0, Good = +3.5, Great = +12.0, Ammo_762 = +0.2 * roundCount.
        /// </summary>
        public static bool TryEvaluateResourceValue(ItemId itemId, int stackCount, out FactionResourceCategory category, out float points)
        {
            category = FactionResourceCategory.Food;
            points = 0f;
            if (itemId == ItemId.None || stackCount <= 0) return false;
            if (!IsDeliverableExtractionResource(itemId)) return false;

            if (itemId == ItemId.Ammo_762)
            {
                category = FactionResourceCategory.Ammo;
                points = stackCount * 0.2f;
                return true;
            }

            var def = ScorchedItemCatalog.Instance != null ? ScorchedItemCatalog.Instance.GetDefinition(itemId) : null;
            ItemCategory itemCategory = def != null ? def.Category : InferCategoryFromId(itemId);
            ItemGrade grade = def != null ? def.Grade : InferGradeFromId(itemId);
            if (!IsDeliverableExtractionResource(itemCategory)) return false;

            switch (itemCategory)
            {
                case ItemCategory.Food: category = FactionResourceCategory.Food; break;
                case ItemCategory.Water: category = FactionResourceCategory.Water; break;
                case ItemCategory.Bandage: category = FactionResourceCategory.Bandage; break;
                default: return false;
            }

            float perUnit = grade switch
            {
                ItemGrade.Great => 12.0f,
                ItemGrade.Good => 3.5f,
                _ => 1.0f
            };
            points = perUnit * stackCount;
            return true;
        }

        private static ItemCategory InferCategoryFromId(ItemId id) => id switch
        {
            ItemId.Food_Poor or ItemId.Food_Good or ItemId.Food_Great => ItemCategory.Food,
            ItemId.Water_Poor or ItemId.Water_Good or ItemId.Water_Great => ItemCategory.Water,
            ItemId.Bandage_Poor or ItemId.Bandage_Good or ItemId.Bandage_Great => ItemCategory.Bandage,
            ItemId.Ammo_762 => ItemCategory.Ammo,
            ItemId.Weapon_AK47 => ItemCategory.Weapon,
            ItemId.Scope_Poor or ItemId.Scope_Good or ItemId.Scope_Great => ItemCategory.Scope,
            ItemId.Stabilizer_Poor or ItemId.Stabilizer_Good or ItemId.Stabilizer_Great => ItemCategory.Stabilizer,
            ItemId.Magazine_Poor or ItemId.Magazine_Good or ItemId.Magazine_Great => ItemCategory.Magazine,
            _ => ItemCategory.GunPart
        };

        private static ItemGrade InferGradeFromId(ItemId id) => id switch
        {
            ItemId.Food_Good or ItemId.Water_Good or ItemId.Bandage_Good => ItemGrade.Good,
            ItemId.Food_Great or ItemId.Water_Great or ItemId.Bandage_Great => ItemGrade.Great,
            _ => ItemGrade.Poor
        };

        /// <summary>
        /// Server-authoritative deposit commit called by ExtractionPadInteractable after removing items from PlayerInventoryController.
        /// </summary>
        public void RecordDeliveredBatchAuthoritative(ulong clientId, List<(ItemId id, int count)> deliveredItems)
        {
            if (IsSpawned && !IsServer) return;
            if (IsMatchEnded) return;
            if (deliveredItems == null || deliveredItems.Count == 0) return;

            byte factionId = GetPlayerFactionId(clientId);
            float addFood = 0f, addWater = 0f, addBandage = 0f, addAmmo = 0f;
            int foodUnits = 0, waterUnits = 0, bandageUnits = 0, ammoUnits = 0;
            int totalUnits = 0;

            for (int i = 0; i < deliveredItems.Count; i++)
            {
                var entry = deliveredItems[i];
                if (!TryEvaluateResourceValue(entry.id, entry.count, out var cat, out float pts)) continue;
                int cnt = Mathf.Max(1, entry.count);
                totalUnits += cnt;
                switch (cat)
                {
                    case FactionResourceCategory.Food:
                        addFood += pts;
                        foodUnits += cnt;
                        break;
                    case FactionResourceCategory.Water:
                        addWater += pts;
                        waterUnits += cnt;
                        break;
                    case FactionResourceCategory.Bandage:
                        addBandage += pts;
                        bandageUnits += cnt;
                        break;
                    case FactionResourceCategory.Ammo:
                        addAmmo += pts;
                        ammoUnits += cnt;
                        break;
                }
            }

            float addedTotal = addFood + addWater + addBandage + addAmmo;
            if (addedTotal <= 0f) return;

            if (!IsSpawned)
            {
                ref FactionResourceProgress target = ref (factionId == FactionSyndicateId
                    ? ref _offlineSyndicateProgress
                    : ref _offlineCoalitionProgress);
                target.AddScore(FactionResourceCategory.Food, addFood);
                target.AddScore(FactionResourceCategory.Water, addWater);
                target.AddScore(FactionResourceCategory.Bandage, addBandage);
                target.AddScore(FactionResourceCategory.Ammo, addAmmo);
                UpdateOfflinePlayerEntry(clientId, factionId, addFood, addWater, addBandage, addAmmo, totalUnits);

                Scorched.Backend.ScorchedFirebaseManager.Instance?.RecordExtractionDeliveryProgression(
                    foodUnits, waterUnits, bandageUnits, ammoUnits, addedTotal);

                if (_offlineWinningFaction == NoWinningFaction && target.TotalScore >= VictoryQuota)
                {
                    _offlineWinningFaction = factionId;
                    _offlineMatchEndReason = MatchEndReason.FactionQuotaReached;
                    string fName = GetFactionDisplayName(factionId);
                    OnFactionVictoryTriggered?.Invoke(factionId, fName, target.TotalScore);
                    Scorched.UI.ScorchedHUDController.Instance?.ShowAlertBanner($"[ FACTION VICTORY: {fName} SECURED ]", 8.0f);
                    var haz = Scorched.Survival.HeatwaveHazardManager.Instance;
                    int wave = haz != null ? haz.CurrentWaveNumber : 1;
                    string mode = haz != null && haz.IsMonsoonMode ? "MONSOON DELUGE" : "SOLAR DROUGHT";
                    AwardLocalMatchCompletionProgression(won: true, isPveDefeat: false, modeOverride: mode, waveOverride: wave, deliveredScoreOverride: Mathf.RoundToInt(target.TotalScore));
                    if (Scorched.Survival.HeatwaveHazardManager.IsPveNoFloodMode)
                    {
                        _offlineWinnerClientId = clientId;
                        _offlineWinnerDeliveryScore = target.TotalScore;
                        _offlineWinnerDeliveryItemCount = totalUnits;
                        _offlineWinnerNamesSummary = new FixedString128Bytes(fName);
                        _offlineMatchEnded = true;
                        HandleLocalMatchEndedVisuals(clientId, target.TotalScore, totalUnits, fName, true);
                    }
                }
                OnFactionProgressUpdated?.Invoke();
                return;
            }

            if (factionId == FactionSyndicateId)
            {
                var p = _syndicateProgress.Value;
                p.AddScore(FactionResourceCategory.Food, addFood);
                p.AddScore(FactionResourceCategory.Water, addWater);
                p.AddScore(FactionResourceCategory.Bandage, addBandage);
                p.AddScore(FactionResourceCategory.Ammo, addAmmo);
                _syndicateProgress.Value = p;
                UpdateServerPlayerEntry(clientId, factionId, addFood, addWater, addBandage, addAmmo, totalUnits);
                NotifyPlayerExtractionProgressionClientRpc(clientId, foodUnits, waterUnits, bandageUnits, ammoUnits, addedTotal);
                EvaluateVictoryOnServer(factionId, p.TotalScore);
            }
            else
            {
                var p = _coalitionProgress.Value;
                p.AddScore(FactionResourceCategory.Food, addFood);
                p.AddScore(FactionResourceCategory.Water, addWater);
                p.AddScore(FactionResourceCategory.Bandage, addBandage);
                p.AddScore(FactionResourceCategory.Ammo, addAmmo);
                _coalitionProgress.Value = p;
                UpdateServerPlayerEntry(clientId, factionId, addFood, addWater, addBandage, addAmmo, totalUnits);
                NotifyPlayerExtractionProgressionClientRpc(clientId, foodUnits, waterUnits, bandageUnits, ammoUnits, addedTotal);
                EvaluateVictoryOnServer(factionId, p.TotalScore);
            }
        }

        private string ResolveAuthoritativeCallsign(ulong clientId)
        {
            if (Scorched.Backend.ScorchedFirebaseManager.Instance != null &&
                Scorched.Backend.ScorchedFirebaseManager.Instance.TryGetConnectedPlayerSummary(clientId, out var cloudSum) &&
                !string.IsNullOrWhiteSpace(cloudSum.displayName))
            {
                string trimmed = cloudSum.displayName.Trim();
                return trimmed.Length > 24 ? trimmed.Substring(0, 24) : trimmed;
            }

            return $"SURVIVOR {clientId + 1}";
        }

        private void EnsurePlayerEntryOnServer(ulong clientId)
        {
            if (_playerEntries == null) return;
            for (int i = 0; i < _playerEntries.Count; i++)
            {
                if (_playerEntries[i].ClientId == clientId) return;
            }

            _playerEntries.Add(new PlayerExtractionEntry
            {
                ClientId = clientId,
                FactionId = GetPlayerFactionId(clientId),
                PlayerName = new FixedString32Bytes(ResolveAuthoritativeCallsign(clientId)),
                FoodScore = 0f,
                WaterScore = 0f,
                BandageScore = 0f,
                AmmoScore = 0f,
                DeliveredItemsCount = 0
            });
        }

        private void EnsureOfflinePlayerEntry(ulong clientId)
        {
            for (int i = 0; i < _offlineEntries.Count; i++)
            {
                if (_offlineEntries[i].ClientId == clientId) return;
            }

            _offlineEntries.Add(new PlayerExtractionEntry
            {
                ClientId = clientId,
                FactionId = GetPlayerFactionId(clientId),
                PlayerName = new FixedString32Bytes(ResolveAuthoritativeCallsign(clientId)),
                FoodScore = 0f,
                WaterScore = 0f,
                BandageScore = 0f,
                AmmoScore = 0f,
                DeliveredItemsCount = 0
            });
        }

        private void UpdateServerPlayerEntry(ulong clientId, byte factionId, float f, float w, float b, float a, int count)
        {
            if (_playerEntries == null) return;
            EnsurePlayerEntryOnServer(clientId);
            for (int i = 0; i < _playerEntries.Count; i++)
            {
                if (_playerEntries[i].ClientId != clientId) continue;
                var updated = _playerEntries[i];
                updated.FactionId = factionId;
                updated.FoodScore += f;
                updated.WaterScore += w;
                updated.BandageScore += b;
                updated.AmmoScore += a;
                updated.DeliveredItemsCount += count;
                _playerEntries[i] = updated;
                return;
            }
        }

        private void UpdateOfflinePlayerEntry(ulong clientId, byte factionId, float f, float w, float b, float a, int count)
        {
            for (int i = 0; i < _offlineEntries.Count; i++)
            {
                if (_offlineEntries[i].ClientId != clientId) continue;
                var updated = _offlineEntries[i];
                updated.FactionId = factionId;
                updated.FoodScore += f;
                updated.WaterScore += w;
                updated.BandageScore += b;
                updated.AmmoScore += a;
                updated.DeliveredItemsCount += count;
                _offlineEntries[i] = updated;
                return;
            }

            _offlineEntries.Add(new PlayerExtractionEntry
            {
                ClientId = clientId,
                FactionId = factionId,
                PlayerName = new FixedString32Bytes($"SURVIVOR {clientId + 1}"),
                FoodScore = f,
                WaterScore = w,
                BandageScore = b,
                AmmoScore = a,
                DeliveredItemsCount = count
            });
        }

        private void EvaluateVictoryOnServer(byte factionId, float totalScore)
        {
            if (_winningFactionId.Value != NoWinningFaction || totalScore < VictoryQuota) return;
            _matchEndReason.Value = (byte)MatchEndReason.FactionQuotaReached;
            _winningFactionId.Value = factionId;
            if (Scorched.Survival.HeatwaveHazardManager.IsPveNoFloodMode)
            {
                _matchEnded.Value = true;
            }
            string fName = GetFactionDisplayName(factionId);
            BroadcastVictoryBannerClientRpc(factionId, fName, totalScore);
            BroadcastPveOutcomeMatchEndIfNeededServer(MatchEndReason.FactionQuotaReached, fName, totalScore);
        }

        private void BroadcastPveOutcomeMatchEndIfNeededServer(MatchEndReason reason, string fName, float totalScore)
        {
            if (!Scorched.Survival.HeatwaveHazardManager.IsPveNoFloodMode) return;
            GetRankedPlayerEntries(_rankedScratch);
            ulong topId = _rankedScratch.Count > 0 ? _rankedScratch[0].ClientId : NoWinningClient;
            int topItems = _rankedScratch.Count > 0 ? _rankedScratch[0].DeliveredItemsCount : 0;
            _winnerClientId.Value = topId;
            _winnerDeliveryScore.Value = totalScore;
            _winnerDeliveryItemCount.Value = topItems;
            _winnerNamesSummary.Value = new FixedString128Bytes(fName);
            BroadcastEndlessMatchEndClientRpc(topId, totalScore, topItems, fName, true);
        }

        /// <summary>
        /// Checks PVE Defeat Condition 1: All Hangar shelters destroyed by zombies.
        /// </summary>
        public void EvaluatePveAllHangarsDestroyedAuthoritative()
        {
            if (IsSpawned && !IsServer) return;
            if (IsMatchEnded || HasWinner) return;
            if (!Scorched.Survival.HeatwaveHazardManager.IsPveNoFloodMode) return;

            var shades = Scorched.Survival.ShadeZoneBuilding.AllShades;
            if (shades == null || shades.Count == 0) return;

            for (int i = 0; i < shades.Count; i++)
            {
                if (shades[i] != null && !shades[i].IsDestroyed)
                {
                    return;
                }
            }

            TriggerPveDefeatAuthoritative(MatchEndReason.PveAllHangarsDestroyed, "ALL HANGARS DESTROYED BY ZOMBIES");
        }

        /// <summary>
        /// Checks PVE Defeat Condition 2: All active PVE survivors killed.
        /// </summary>
        public void EvaluatePveAllPlayersDeadAuthoritative(ulong? ignoringClientId = null)
        {
            if (IsSpawned && !IsServer) return;
            if (IsMatchEnded || HasWinner) return;
            if (!Scorched.Survival.HeatwaveHazardManager.IsPveNoFloodMode) return;

            var activePlayers = Scorched.Player.PlayerHealthController.ActiveInstances;
            int tracked = 0;
            for (int i = 0; i < activePlayers.Count; i++)
            {
                var p = activePlayers[i];
                if (p == null) continue;
                if (IsSpawned && !p.IsSpawned) continue;
                if (ignoringClientId.HasValue && p.OwnerClientId == ignoringClientId.Value) continue;

                if (IsSpawned) EnsurePlayerEntryOnServer(p.OwnerClientId);
                else EnsureOfflinePlayerEntry(p.OwnerClientId);

                tracked++;
                if (p.LifeState != Scorched.Player.PlayerLifeState.Dead)
                {
                    return;
                }
            }

            if (tracked == 0) return;
            TriggerPveDefeatAuthoritative(MatchEndReason.PveAllPlayersDead, "ALL SURVIVORS KILLED BY ZOMBIES");
        }

        private void TriggerPveDefeatAuthoritative(MatchEndReason reason, string summary)
        {
            GetRankedPlayerEntries(_rankedScratch);
            ulong topId = _rankedScratch.Count > 0 ? _rankedScratch[0].ClientId : NoWinningClient;
            float topScore = _rankedScratch.Count > 0 ? _rankedScratch[0].TotalScore : 0f;
            int topItems = _rankedScratch.Count > 0 ? _rankedScratch[0].DeliveredItemsCount : 0;

            if (!IsSpawned)
            {
                _offlineMatchEndReason = reason;
                _offlineWinnerClientId = topId;
                _offlineWinnerDeliveryScore = topScore;
                _offlineWinnerDeliveryItemCount = topItems;
                _offlineWinnerNamesSummary = new FixedString128Bytes(summary);
                _offlineMatchEnded = true;
                HandleLocalMatchEndedVisuals(topId, topScore, topItems, summary, true);
                OnFactionProgressUpdated?.Invoke();
                return;
            }

            _matchEndReason.Value = (byte)reason;
            _winnerClientId.Value = topId;
            _winnerDeliveryScore.Value = topScore;
            _winnerDeliveryItemCount.Value = topItems;
            _winnerNamesSummary.Value = new FixedString128Bytes(summary);
            _matchEnded.Value = true;
            BroadcastEndlessMatchEndClientRpc(topId, topScore, topItems, summary, true);
        }

        /// <summary>
        /// Server/offline authoritative check for Endless Hazard Wipe Victory:
        /// In BOTH Solar Drought Endless Heatwave and Monsoon Deluge Endless Flood,
        /// if ALL active players have entered <see cref="PlayerLifeState.Dead"/> (not Downed),
        /// the match ends immediately and the player(s) with the highest Extraction Pad deliveries win.
        /// </summary>
        public void EvaluateEndlessAllPlayersDeadAuthoritative(ulong? ignoringClientId = null)
        {
            if (IsSpawned && !IsServer) return;
            if (IsMatchEnded || HasWinner) return;

            bool waitingInMainMenu = NetworkManager.Singleton != null
                                     && !NetworkManager.Singleton.IsListening
                                     && Scorched.UI.MainMenuUIManager.IsMenuOpen;
            bool frozenInPreMatchLobby = NetworkMatchManager.Instance != null
                                         && NetworkMatchManager.Instance.IsPreMatchFrozen;
            bool frozenInModifierReveal = Scorched.Survival.ScorchedMatchModifierManager.IsRevealFreezeActive;
            if (waitingInMainMenu || frozenInPreMatchLobby || frozenInModifierReveal) return;

            var hazard = Scorched.Survival.HeatwaveHazardManager.Instance;
            if (hazard == null || !hazard.IsEndlessHazardActive) return;

            var activePlayers = Scorched.Player.PlayerHealthController.ActiveInstances;
            int trackedPlayers = 0;
            for (int i = 0; i < activePlayers.Count; i++)
            {
                var p = activePlayers[i];
                if (p == null) continue;
                if (IsSpawned && !p.IsSpawned) continue;
                if (ignoringClientId.HasValue && p.OwnerClientId == ignoringClientId.Value) continue;

                if (IsSpawned) EnsurePlayerEntryOnServer(p.OwnerClientId);
                else EnsureOfflinePlayerEntry(p.OwnerClientId);

                trackedPlayers++;
                if (p.LifeState != Scorched.Player.PlayerLifeState.Dead)
                {
                    // Alive OR Downed players keep the Endless match alive (only Death wipes).
                    return;
                }
            }

            if (trackedPlayers == 0) return;

            GetRankedPlayerEntries(_rankedScratch);

            ulong winnerId = NoWinningClient;
            float winnerScore = 0f;
            int winnerItems = 0;
            string winnerSummary = "NO WINNER (0 DELIVERIES)";

            if (_rankedScratch.Count > 0 && HasPositiveDelivery(_rankedScratch[0]))
            {
                var top = _rankedScratch[0];
                winnerId = top.ClientId;
                winnerScore = top.TotalScore;
                winnerItems = top.DeliveredItemsCount;

                var winnerNames = new List<string>(4);
                for (int i = 0; i < _rankedScratch.Count; i++)
                {
                    if (!IsExactDeliveryTie(_rankedScratch[i], top)) break;
                    winnerNames.Add(ResolveEntryDisplayName(_rankedScratch[i]));
                }
                winnerSummary = string.Join(" & ", winnerNames);
                if (winnerSummary.Length > 120) winnerSummary = winnerSummary.Substring(0, 120);
            }

            var summaryFixed = new FixedString128Bytes(winnerSummary);
            bool isMonsoon = hazard.IsMonsoonMode;

            if (!IsSpawned)
            {
                _offlineMatchEndReason = MatchEndReason.EndlessAllPlayersDead;
                _offlineWinnerClientId = winnerId;
                _offlineWinnerDeliveryScore = winnerScore;
                _offlineWinnerDeliveryItemCount = winnerItems;
                _offlineWinnerNamesSummary = summaryFixed;
                _offlineMatchEnded = true;
                HandleLocalMatchEndedVisuals(winnerId, winnerScore, winnerItems, winnerSummary, isMonsoon);
                OnFactionProgressUpdated?.Invoke();
                return;
            }

            _matchEndReason.Value = (byte)MatchEndReason.EndlessAllPlayersDead;
            _winnerClientId.Value = winnerId;
            _winnerDeliveryScore.Value = winnerScore;
            _winnerDeliveryItemCount.Value = winnerItems;
            _winnerNamesSummary.Value = summaryFixed;
            _matchEnded.Value = true;
            BroadcastEndlessMatchEndClientRpc(winnerId, winnerScore, winnerItems, winnerSummary, isMonsoon);
        }

        [Rpc(SendTo.ClientsAndHost)]
        private void BroadcastEndlessMatchEndClientRpc(ulong primaryWinnerClientId, float topScore, int topItems, string winnerSummary, bool isMonsoon)
        {
            HandleLocalMatchEndedVisuals(primaryWinnerClientId, topScore, topItems, winnerSummary, isMonsoon);
        }

        private void HandleLocalMatchEndedVisuals(ulong primaryWinnerClientId, float topScore, int topItems, string winnerSummary, bool isMonsoon)
        {
            if (_localEndlessOutcomeProcessed) return;
            _localEndlessOutcomeProcessed = true;

            ScorchedInputGates.IsMatchEnded = true;

            // Close any open loot/inventory/extraction panels cleanly
            if (NetworkManager.Singleton?.LocalClient?.PlayerObject != null)
            {
                var scavenge = NetworkManager.Singleton.LocalClient.PlayerObject.GetComponent<PlayerScavengeInteractor>();
                scavenge?.CloseAllPanelsForMatchEnd();
            }
            ScorchedInputGates.IsBackpackOpen = false;
            ScorchedInputGates.IsContainerOpen = false;
            ScorchedInputGates.IsExtractionOpen = false;

            Cursor.lockState = CursorLockMode.None;
            Cursor.visible = true;

            bool localWon = false;
            int localDelivered = Mathf.Max(0, topItems);
            GetRankedPlayerEntries(_rankedScratch);
            ulong localCid = NetworkManager.Singleton != null ? NetworkManager.Singleton.LocalClientId : 0UL;
            if (primaryWinnerClientId != NoWinningClient && (topScore > 0.001f || topItems > 0))
            {
                localWon = IsWinningDeliveryClient(localCid, _rankedScratch);
                for (int i = 0; i < _rankedScratch.Count; i++)
                {
                    if (_rankedScratch[i].ClientId == localCid)
                    {
                        localDelivered = _rankedScratch[i].DeliveredItemsCount;
                        break;
                    }
                }
            }

            var hazEnd = Scorched.Survival.HeatwaveHazardManager.Instance;
            int waveEnd = hazEnd != null ? hazEnd.CurrentWaveNumber : 5;
            bool isPveMatch = Scorched.Survival.HeatwaveHazardManager.IsPveNoFloodMode ||
                              (NetworkMatchManager.Instance != null && NetworkMatchManager.Instance.IsPvEMode);
            string modeEnd = isPveMatch ? "PVE CO-OP" : (isMonsoon ? "MONSOON DELUGE" : "SOLAR DROUGHT");
            bool isPveDefeat = CurrentMatchEndReason == MatchEndReason.PveAllHangarsDestroyed ||
                               CurrentMatchEndReason == MatchEndReason.PveAllPlayersDead;
            if (isPveDefeat) localWon = false;
            AwardLocalMatchCompletionProgression(localWon, isPveDefeat, modeEnd, waveEnd, localDelivered);

            string hazardMode = isMonsoon ? "ENDLESS DELUGE" : "ENDLESS HEATWAVE";
            Debug.Log($"[FactionManager] MATCH ENDED ({hazardMode} — All Players Dead). Winner: {winnerSummary} ({topScore:0.0} PTS, {topItems} items)");
            OnMatchEnded?.Invoke();
            OnFactionProgressUpdated?.Invoke();
        }

        [Rpc(SendTo.ClientsAndHost)]
        private void NotifyPlayerExtractionProgressionClientRpc(ulong targetClientId, int foodUnits, int waterUnits, int bandageUnits, int ammoUnits, float addedTotal)
        {
            if (NetworkManager.Singleton != null && NetworkManager.Singleton.LocalClientId == targetClientId)
            {
                Scorched.Backend.ScorchedFirebaseManager.Instance?.RecordExtractionDeliveryProgression(
                    foodUnits, waterUnits, bandageUnits, ammoUnits, addedTotal);
            }
        }

        public void ReportPlayerDisplayName(ulong clientId, string displayName)
        {
            if (string.IsNullOrWhiteSpace(displayName)) return;
            string trimmed = displayName.Trim();
            if (trimmed.Length > 24) trimmed = trimmed.Substring(0, 24);

            if (!IsSpawned)
            {
                for (int i = 0; i < _offlineEntries.Count; i++)
                {
                    if (_offlineEntries[i].ClientId != clientId) continue;
                    var entry = _offlineEntries[i];
                    entry.PlayerName = new FixedString32Bytes(trimmed);
                    _offlineEntries[i] = entry;
                }
                OnFactionProgressUpdated?.Invoke();
                return;
            }

            ReportPlayerDisplayNameServerRpc(clientId, new FixedString32Bytes(trimmed));
        }

        [Rpc(SendTo.Server, InvokePermission = RpcInvokePermission.Everyone)]
        private void ReportPlayerDisplayNameServerRpc(ulong clientId, FixedString32Bytes displayName)
        {
            if (_playerEntries == null) return;
            EnsurePlayerEntryOnServer(clientId);
            for (int i = 0; i < _playerEntries.Count; i++)
            {
                if (_playerEntries[i].ClientId != clientId) continue;
                var updated = _playerEntries[i];
                updated.PlayerName = displayName;
                _playerEntries[i] = updated;
                return;
            }
        }

        [Rpc(SendTo.ClientsAndHost)]
        private void BroadcastVictoryBannerClientRpc(byte factionId, string factionName, float totalScore)
        {
            OnFactionVictoryTriggered?.Invoke(factionId, factionName, totalScore);
            Scorched.UI.ScorchedHUDController.Instance?.ShowAlertBanner($"[ FACTION VICTORY: {factionName} SECURED ]", 8.0f);
            bool localWon = NetworkManager.Singleton != null && GetPlayerFactionId(NetworkManager.Singleton.LocalClientId) == factionId;
            var haz = Scorched.Survival.HeatwaveHazardManager.Instance;
            int wave = haz != null ? haz.CurrentWaveNumber : 1;
            bool isPveVictory = Scorched.Survival.HeatwaveHazardManager.IsPveNoFloodMode ||
                                (NetworkMatchManager.Instance != null && NetworkMatchManager.Instance.IsPvEMode);
            string mode = isPveVictory ? "PVE CO-OP" : (haz != null && haz.IsMonsoonMode ? "MONSOON DELUGE" : "SOLAR DROUGHT");
            AwardLocalMatchCompletionProgression(localWon, isPveDefeat: false, modeOverride: mode, waveOverride: wave, deliveredScoreOverride: Mathf.RoundToInt(totalScore));
            Debug.Log($"[FactionManager] FACTION VICTORY TRIGGERED: {factionName} ({totalScore:0.0}/{VictoryQuota:0})");
        }

        private void AwardLocalMatchCompletionProgression(
            bool won,
            bool isPveDefeat,
            string modeOverride = null,
            int waveOverride = 1,
            int deliveredScoreOverride = 0)
        {
            if (_localMatchProgressionAwarded) return;
            _localMatchProgressionAwarded = true;

            var fb = Scorched.Backend.ScorchedFirebaseManager.Instance;
            if (fb == null) return;

            GetRankedPlayerEntries(_rankedScratch);
            ulong localCid = NetworkManager.Singleton != null ? NetworkManager.Singleton.LocalClientId : 0UL;
            int totalPlayers = Mathf.Max(1, _rankedScratch.Count);
            int rankIndex = 0;

            bool found = false;
            for (int i = 0; i < _rankedScratch.Count; i++)
            {
                if (_rankedScratch[i].ClientId == localCid)
                {
                    rankIndex = i;
                    found = true;
                    break;
                }
            }
            if (!found) rankIndex = Mathf.Max(0, totalPlayers - 1);

            int placement;
            if (Scorched.Survival.HeatwaveHazardManager.IsPveNoFloodMode)
            {
                // PVE Victory awards 1st place (+100 XP) to finishing squadmates; Defeat scales 2nd..8th by contribution.
                placement = isPveDefeat ? Mathf.Clamp(rankIndex + 2, 2, 8) : 1;
            }
            else if (NetworkMatchManager.Instance != null && NetworkMatchManager.Instance.IsTeamMatch)
            {
                // Team Match: winners place above losers while preserving individual extraction score order within each team.
                byte winningFaction = WinningFactionId;
                if (winningFaction != NoWinningFaction)
                {
                    int localWithinFaction = 0;
                    int winningFactionCount = 0;
                    byte localFaction = GetPlayerFactionId(localCid);
                    for (int i = 0; i < _rankedScratch.Count; i++)
                    {
                        if (_rankedScratch[i].FactionId == winningFaction) winningFactionCount++;
                        if (_rankedScratch[i].FactionId == localFaction && i < rankIndex) localWithinFaction++;
                    }
                    placement = won
                        ? Mathf.Clamp(1 + localWithinFaction, 1, 8)
                        : Mathf.Clamp(1 + winningFactionCount + localWithinFaction, 2, 8);
                }
                else
                {
                    placement = Mathf.Clamp(rankIndex + 1, 1, 8);
                }
            }
            else
            {
                placement = Mathf.Clamp(rankIndex + 1, 1, 8);
            }

            fb.RecordMatchCompletionProgression(placement, totalPlayers, won, modeOverride, waveOverride, deliveredScoreOverride);
        }

        public void ResetLedgerAuthoritative()
        {
            _localEndlessOutcomeProcessed = false;
            _localMatchProgressionAwarded = false;
            ScorchedInputGates.IsMatchEnded = false;

            if (!IsSpawned)
            {
                _offlineCoalitionProgress = default;
                _offlineSyndicateProgress = default;
                _offlineEntries.Clear();
                _offlineWinningFaction = NoWinningFaction;
                _offlineMatchEnded = false;
                _offlineMatchEndReason = MatchEndReason.None;
                _offlineWinnerClientId = NoWinningClient;
                _offlineWinnerDeliveryScore = 0f;
                _offlineWinnerDeliveryItemCount = 0;
                _offlineWinnerNamesSummary = default;
                OnFactionProgressUpdated?.Invoke();
                return;
            }

            if (!IsServer) return;
            _coalitionProgress.Value = default;
            _syndicateProgress.Value = default;
            _winningFactionId.Value = NoWinningFaction;
            _matchEnded.Value = false;
            _matchEndReason.Value = (byte)MatchEndReason.None;
            _winnerClientId.Value = NoWinningClient;
            _winnerDeliveryScore.Value = 0f;
            _winnerDeliveryItemCount.Value = 0;
            _winnerNamesSummary.Value = default;
            if (_playerEntries != null)
            {
                for (int i = 0; i < _playerEntries.Count; i++)
                {
                    var e = _playerEntries[i];
                    e.FoodScore = 0f;
                    e.WaterScore = 0f;
                    e.BandageScore = 0f;
                    e.AmmoScore = 0f;
                    e.DeliveredItemsCount = 0;
                    _playerEntries[i] = e;
                }
            }
            ResetAllPadsToClosedAuthoritative();
        }

        private void Update()
        {
            if (IsSpawned && !IsServer) return;
            if (HasWinner || IsMatchEnded) return;

            bool waitingInMainMenu = NetworkManager.Singleton != null
                                     && !NetworkManager.Singleton.IsListening
                                     && Scorched.UI.MainMenuUIManager.IsMenuOpen;
            bool frozenInPreMatchLobby = NetworkMatchManager.Instance != null
                                         && NetworkMatchManager.Instance.IsPreMatchFrozen;
            bool frozenInModifierReveal = Scorched.Survival.ScorchedMatchModifierManager.IsRevealFreezeActive;
            if (waitingInMainMenu || frozenInPreMatchLobby || frozenInModifierReveal) return;

            TickPadDirectorAuthoritative(Time.deltaTime);
        }

        /// <summary>
        /// Advances the server-authoritative pad-opening schedule:
        /// 1st pad opens after 30s during the Safe Window, then remaining pads open one-by-one every 60s.
        /// </summary>
        public void TickPadDirectorAuthoritative(float deltaSeconds)
        {
            if (IsSpawned && !IsServer) return;
            if (HasWinner || IsMatchEnded) return;

            var pads = ExtractionPadInteractable.AllPads;
            if (pads == null || pads.Count == 0) return;

            int openCount = 0;
            _closedPadScratch.Clear();
            for (int i = 0; i < pads.Count; i++)
            {
                var p = pads[i];
                if (p == null) continue;
                if (p.State == ExtractionPadState.Open) openCount++;
                else if (p.State == ExtractionPadState.Closed) _closedPadScratch.Add(p);
            }

            int desiredOpen = _targetConcurrentOpenPads <= 0
                ? pads.Count
                : Mathf.Clamp(_targetConcurrentOpenPads, 1, pads.Count);

            if (openCount >= desiredOpen || _closedPadScratch.Count == 0)
            {
                _padDirectorTimer = _padOpenInterval;
                return;
            }

            _padDirectorTimer -= Mathf.Max(0f, deltaSeconds);
            if (_padDirectorTimer <= 0f)
            {
                TryOpenRandomClosedPadAuthoritative(announceBanner: true);
                _padDirectorTimer = _padOpenInterval;
            }
        }

        public ExtractionPadInteractable TryOpenRandomClosedPadAuthoritative(bool announceBanner = true)
        {
            if (IsSpawned && !IsServer) return null;

            _closedPadScratch.Clear();
            var pads = ExtractionPadInteractable.AllPads;
            for (int i = 0; i < pads.Count; i++)
            {
                var p = pads[i];
                if (p != null && p.State == ExtractionPadState.Closed)
                {
                    _closedPadScratch.Add(p);
                }
            }

            if (_closedPadScratch.Count == 0) return null;

            int pick = UnityEngine.Random.Range(0, _closedPadScratch.Count);
            var chosen = _closedPadScratch[pick];
            chosen.SetStateAuthoritative(ExtractionPadState.Open);

            if (announceBanner)
            {
                string msg = $"EXTRACTION PAD ONLINE: {chosen.PadId.ToUpperInvariant()}";
                if (IsSpawned) BroadcastPadAlertClientRpc(msg);
                else Scorched.UI.ScorchedHUDController.Instance?.ShowAlertBanner(msg, 3.5f);
            }
            return chosen;
        }

        public void ResetAllPadsToClosedAuthoritative()
        {
            if (IsSpawned && !IsServer) return;
            var pads = ExtractionPadInteractable.AllPads;
            for (int i = 0; i < pads.Count; i++)
            {
                if (pads[i] != null) pads[i].SetStateAuthoritative(ExtractionPadState.Closed);
            }
            _padDirectorTimer = _initialPadOpenDelay;
        }

        [Rpc(SendTo.ClientsAndHost)]
        private void BroadcastPadAlertClientRpc(string message)
        {
            Scorched.UI.ScorchedHUDController.Instance?.ShowAlertBanner(message, 3.5f);
        }
    }
}

