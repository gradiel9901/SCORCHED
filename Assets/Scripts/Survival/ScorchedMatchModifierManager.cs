using System;
using System.Collections.Generic;
using Unity.Collections;
using Unity.Netcode;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.UI;
using Scorched.Combat;
using Scorched.Inventory;
using Scorched.Player;

namespace Scorched.Survival
{
    /// <summary>
    /// Permanent match-wide Tarot Card Game Modifiers rolled once per game and synchronized across all players.
    /// </summary>
    public enum MatchModifierId : byte
    {
        None = 0,

        // PVP / Free For All (Solar Drought & Monsoon Deluge)
        TheWheelOfFortune = 1, // District loot categories are scrambled across the map.
        TheChariot = 2,        // Supply drops arrive only in late game after the 2nd event
        TheHermit = 3,         // Tier III loots and synthesis are disabled

        // PVE (Hold the Line)
        Death = 4,             // zombies sprint permanently and never walk
        TheTower = 5,          // Hangars have increased integrity, but fewer lootable crates inside them.
        FrozenNomads = 6       // Players gain increased Hypothermia resistance but zombies target players first.
    }

    /// <summary>
    /// Barrier synchronization phases for the Tarot Card Modifier reveal sequence.
    /// Guarantees all connected players display the exact same modifier on screen before the
    /// 5-second countdown completes and unfreezes player movement & prep timers simultaneously.
    /// </summary>
    public enum ModifierSyncPhase : byte
    {
        None = 0,
        WaitingForAllDisplays = 1,
        SynchronizedHoldCountdown = 2,
        RevealCompleteUnfrozen = 3
    }

    public struct MatchModifierMetadata
    {
        public MatchModifierId Id;
        public bool IsPve;
        public string Title;
        public string ArcanaLabel;
        public string Description;
        public string ResourcePath;
        public Color AccentColor;
    }

    /// <summary>
    /// Coordinates the random match-wide Tarot Card event modifier, barrier-locked network synchronization,
    /// deterministic district loot scrambling, the 3D Tarot Card spin + 5-second reveal animation,
    /// and the synchronized player movement & prep-timer freeze during the reveal.
    /// </summary>
    [DisallowMultipleComponent]
    public class ScorchedMatchModifierManager : MonoBehaviour
    {
        public static ScorchedMatchModifierManager Instance { get; private set; }

        public const string ModifierSyncMessageName = "Scorched_ModifierSync";
        public const string ModifierDisplayAckMessageName = "Scorched_ModifierDisplayAck";

        public const float SpinDurationSeconds = 1.25f;
        public const float HoldDurationSeconds = 5.0f;
        public const float FadeOutDurationSeconds = 0.45f;
        private const float MaxBarrierWaitTimeoutSeconds = 6.0f;
        private const float SyncBroadcastIntervalSeconds = 0.18f;
        private const float PostRevealHeartbeatIntervalSeconds = 1.0f;

        private static readonly MatchModifierId[] PvpPool =
        {
            MatchModifierId.TheWheelOfFortune,
            MatchModifierId.TheChariot,
            MatchModifierId.TheHermit
        };

        private static readonly MatchModifierId[] PvePool =
        {
            MatchModifierId.Death,
            MatchModifierId.TheTower,
            MatchModifierId.FrozenNomads
        };

        // All 9 strict derangements of 4 elements (0,1,2,3) where no district maps to itself
        private static readonly int[][] DistrictDerangements =
        {
            new[] { 1, 0, 3, 2 },
            new[] { 1, 2, 3, 0 },
            new[] { 1, 3, 0, 2 },
            new[] { 2, 0, 3, 1 },
            new[] { 2, 3, 0, 1 },
            new[] { 2, 3, 1, 0 },
            new[] { 3, 0, 1, 2 },
            new[] { 3, 2, 0, 1 },
            new[] { 3, 2, 1, 0 }
        };

        private MatchModifierId _activeModifier = MatchModifierId.None;
        private int _districtScrambleSeed = 1;
        private ushort _rollGenerationId = 0;
        private ModifierSyncPhase _syncPhase = ModifierSyncPhase.None;

        private bool _isRevealSequenceRunning;
        private float _revealElapsedSeconds;
        private float _holdRemainingSeconds = HoldDurationSeconds;
        private float _fadeOutElapsedSeconds;
        private float _barrierWaitElapsedSeconds;
        private float _syncBroadcastTimer;
        private float _clientAckResendTimer;
        private bool _hasRolledForCurrentScene;
        private bool _customMessagingRegistered;
        private NetworkManager _registeredNetworkManager;

        // Server barrier tracking: set of ClientIds that have confirmed the modifier is displayed on their screen
        private readonly HashSet<ulong> _serverDisplayedAckClients = new HashSet<ulong>();
        private int _syncedAckedPlayerCount = 1;
        private int _syncedRequiredPlayerCount = 1;

        // UI Elements
        private Canvas _canvas;
        private CanvasGroup _revealOverlayGroup;
        private GameObject _revealOverlayRoot;
        private RectTransform _cardPivotRect;
        private Image _cardGlowImage;
        private Image _cardFrameImage;
        private Image _cardFaceImage;
        private Text _modeTagText;
        private Text _countdownText;
        private Image _countdownFillBar;

        // Companion Tarot Card Panel (visible beside Expanded Map [M] or Scoreboard [TAB])
        private GameObject _sideCardPanelRoot;
        private RectTransform _sideCardPanelRect;
        private Image _sideCardFrameImage;
        private Image _sideCardFaceImage;
        private Text _sideCardHeaderText;

        // Cached sprites
        private readonly Dictionary<MatchModifierId, Sprite> _cardSprites = new Dictionary<MatchModifierId, Sprite>();
        private Sprite _cardBackSprite;

        public MatchModifierId ActiveModifier => _activeModifier;
        public int DistrictScrambleSeed => _districtScrambleSeed;
        public ushort RollGenerationId => _rollGenerationId;
        public ModifierSyncPhase CurrentSyncPhase => _syncPhase;

        /// <summary>
        /// True while the Tarot card is waiting for all screens to display, spinning, or holding for 5 seconds on screen.
        /// While true, all player movements, combat inputs, thermal debuffs, and prep-time timers are frozen.
        /// </summary>
        public static bool IsRevealFreezeActive =>
            Instance != null &&
            Instance._isRevealSequenceRunning &&
            (Instance._syncPhase == ModifierSyncPhase.WaitingForAllDisplays ||
             Instance._syncPhase == ModifierSyncPhase.SynchronizedHoldCountdown);

        public float RevealHoldRemainingSeconds =>
            IsRevealFreezeActive ? Mathf.Clamp(_holdRemainingSeconds, 0f, HoldDurationSeconds) : 0f;

        public event Action<MatchModifierId> OnModifierChanged;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
        private static void AutoBootstrap()
        {
            EnsureInstance();
        }

        public static ScorchedMatchModifierManager EnsureInstance()
        {
            if (Instance != null) return Instance;
            var existing = FindFirstObjectByType<ScorchedMatchModifierManager>();
            if (existing != null)
            {
                Instance = existing;
                return existing;
            }

            var go = new GameObject("ScorchedMatchModifierManager");
            if (Application.isPlaying)
            {
                DontDestroyOnLoad(go);
            }
            Instance = go.AddComponent<ScorchedMatchModifierManager>();
            return Instance;
        }

        public static bool IsModifierActive(MatchModifierId id)
        {
            return Instance != null && Instance._activeModifier == id;
        }

        /// <summary>
        /// Authoritatively determines whether the current match is PVE (Hold the Line) vs PVP/FFA (Solar Drought / Monsoon Deluge).
        /// </summary>
        public static bool ResolveIsPveMatchAuthoritative()
        {
            if (NetworkMatchManager.Instance != null && NetworkMatchManager.Instance.CurrentPreMatchPhase != PreMatchPhase.None)
            {
                return NetworkMatchManager.Instance.CurrentGameMode == GameMode.PvE;
            }
            if (NetworkMatchManager.Instance != null && NetworkMatchManager.Instance.IsPvEMode)
            {
                return true;
            }
            if (HeatwaveHazardManager.IsPveNoFloodMode)
            {
                return true;
            }
            if (Scorched.Networking.ScorchedMatchSettings.Instance != null &&
                Scorched.Networking.ScorchedMatchSettings.Instance.SelectedGameMode == GameMode.PvE)
            {
                return true;
            }
            string activeScene = SceneManager.GetActiveScene().name;
            return string.Equals(activeScene, Scorched.Networking.ScorchedMatchSettings.PveCombatSceneName, StringComparison.OrdinalIgnoreCase);
        }

        public static bool IsPveModifier(MatchModifierId id)
        {
            return id == MatchModifierId.Death ||
                   id == MatchModifierId.TheTower ||
                   id == MatchModifierId.FrozenNomads;
        }

        public static bool IsPvpModifier(MatchModifierId id)
        {
            return id == MatchModifierId.TheWheelOfFortune ||
                   id == MatchModifierId.TheChariot ||
                   id == MatchModifierId.TheHermit;
        }

        /// <summary>
        /// Guarantees that Free For All / PVP (Solar Drought & Monsoon Deluge) NEVER uses a PVE modifier,
        /// and PVE (Hold the Line) NEVER uses a PVP modifier.
        /// </summary>
        public static MatchModifierId ValidateModifierForMode(MatchModifierId candidate, bool isPveMode, int seed)
        {
            if (candidate == MatchModifierId.None) return MatchModifierId.None;
            if (isPveMode)
            {
                if (IsPveModifier(candidate)) return candidate;
                return PvePool[Mathf.Abs(seed) % PvePool.Length];
            }
            else
            {
                if (IsPvpModifier(candidate)) return candidate;
                return PvpPool[Mathf.Abs(seed) % PvpPool.Length];
            }
        }

        /// <summary>
        /// When THE WHEEL OF FORTUNE is active, scrambles each district's loot category deterministically
        /// across the entire map using a derangement (no district keeps its original category).
        /// </summary>
        public static LootDistrictType GetScrambledDistrict(LootDistrictType original)
        {
            if (!IsModifierActive(MatchModifierId.TheWheelOfFortune))
            {
                return original;
            }

            int idx = Mathf.Clamp((int)original, 0, 3);
            int seed = Instance != null ? Mathf.Abs(Instance._districtScrambleSeed) : 1;
            int[] perm = DistrictDerangements[seed % DistrictDerangements.Length];
            return (LootDistrictType)perm[idx];
        }

        public static MatchModifierMetadata GetMetadata(MatchModifierId id)
        {
            switch (id)
            {
                case MatchModifierId.TheWheelOfFortune:
                    return new MatchModifierMetadata
                    {
                        Id = id,
                        IsPve = false,
                        Title = "THE WHEEL OF FORTUNE",
                        ArcanaLabel = "ARCANA X • PVP MATCH MODIFIER",
                        Description = "District loot categories are scrambled across the map.",
                        ResourcePath = "Modifiers/The Wheel of Fortune",
                        AccentColor = new Color(0.95f, 0.72f, 0.22f, 1f)
                    };
                case MatchModifierId.TheChariot:
                    return new MatchModifierMetadata
                    {
                        Id = id,
                        IsPve = false,
                        Title = "THE CHARIOT",
                        ArcanaLabel = "ARCANA VII • PVP MATCH MODIFIER",
                        Description = "Supply drops arrive only in late game after the 2nd event.",
                        ResourcePath = "Modifiers/The Chariot",
                        AccentColor = new Color(0.96f, 0.56f, 0.18f, 1f)
                    };
                case MatchModifierId.TheHermit:
                    return new MatchModifierMetadata
                    {
                        Id = id,
                        IsPve = false,
                        Title = "THE HERMIT",
                        ArcanaLabel = "ARCANA IX • PVP MATCH MODIFIER",
                        Description = "Tier III loots and synthesis are disabled.",
                        ResourcePath = "Modifiers/The Hermit",
                        AccentColor = new Color(0.85f, 0.68f, 0.32f, 1f)
                    };
                case MatchModifierId.Death:
                    return new MatchModifierMetadata
                    {
                        Id = id,
                        IsPve = true,
                        Title = "DEATH",
                        ArcanaLabel = "ARCANA XIII • PVE HOLD THE LINE MODIFIER",
                        Description = "Zombies sprint permanently and never walk.",
                        ResourcePath = "Modifiers/Death",
                        AccentColor = new Color(0.92f, 0.24f, 0.22f, 1f)
                    };
                case MatchModifierId.TheTower:
                    return new MatchModifierMetadata
                    {
                        Id = id,
                        IsPve = true,
                        Title = "THE TOWER",
                        ArcanaLabel = "ARCANA XVI • PVE HOLD THE LINE MODIFIER",
                        Description = "Hangars have increased integrity, but fewer lootable crates inside them.",
                        ResourcePath = "Modifiers/The Tower",
                        AccentColor = new Color(0.95f, 0.52f, 0.20f, 1f)
                    };
                case MatchModifierId.FrozenNomads:
                    return new MatchModifierMetadata
                    {
                        Id = id,
                        IsPve = true,
                        Title = "FROZEN NOMADS",
                        ArcanaLabel = "ARCANA XVIII • PVE HOLD THE LINE MODIFIER",
                        Description = "Players gain increased Hypothermia resistance but zombies target players first.",
                        ResourcePath = "Modifiers/Frozen Nomads",
                        AccentColor = new Color(0.32f, 0.78f, 0.98f, 1f)
                    };
                default:
                    return new MatchModifierMetadata
                    {
                        Id = MatchModifierId.None,
                        IsPve = false,
                        Title = "NONE",
                        ArcanaLabel = "STANDARD PROTOCOL",
                        Description = "No active match modifier.",
                        ResourcePath = string.Empty,
                        AccentColor = Color.white
                    };
            }
        }

        private void Awake()
        {
            if (Instance != null && Instance != this)
            {
                Destroy(gameObject);
                return;
            }
            Instance = this;
            if (Application.isPlaying)
            {
                DontDestroyOnLoad(gameObject);
            }

            BuildProceduralCardBackSprite();
            PreloadModifierSprites();
            EnsureUI();
            SceneManager.sceneLoaded += HandleSceneLoaded;
        }

        private void OnDestroy()
        {
            if (Instance == this)
            {
                SceneManager.sceneLoaded -= HandleSceneLoaded;
                ScorchedInputGates.IsModifierRevealFrozen = false;
                Instance = null;
            }
        }

        private void HandleSceneLoaded(Scene scene, LoadSceneMode mode)
        {
            EnsureUI();

            if (scene.name == "MainMenu")
            {
                ClearModifierState();
                return;
            }

            _hasRolledForCurrentScene = false;
        }

        public void ClearModifierState()
        {
            _activeModifier = MatchModifierId.None;
            _syncPhase = ModifierSyncPhase.None;
            _isRevealSequenceRunning = false;
            _revealElapsedSeconds = 0f;
            _holdRemainingSeconds = 0f;
            _fadeOutElapsedSeconds = 0f;
            _barrierWaitElapsedSeconds = 0f;
            _hasRolledForCurrentScene = false;
            _serverDisplayedAckClients.Clear();
            ScorchedInputGates.IsModifierRevealFrozen = false;
            if (_revealOverlayRoot != null) _revealOverlayRoot.SetActive(false);
            if (_sideCardPanelRoot != null) _sideCardPanelRoot.SetActive(false);
        }

        /// <summary>
        /// Server/Host authoritative entry point called when a match launches.
        /// Rolls a random modifier strictly from the PVP pool (Drought/Monsoon) or PVE pool (Hold the Line),
        /// enters the display-ACK barrier so all clients display the modifier simultaneously, and broadcasts to all players.
        /// </summary>
        public void RollAndBroadcastMatchModifierAuthoritative(bool isPveMode)
        {
            var nm = NetworkManager.Singleton;
            if (nm != null && nm.IsListening && !nm.IsServer)
            {
                return; // Clients never roll modifiers locally
            }

            MatchModifierId[] pool = isPveMode ? PvePool : PvpPool;
            int randomIndex = UnityEngine.Random.Range(0, pool.Length);
            MatchModifierId chosen = ValidateModifierForMode(pool[randomIndex], isPveMode, randomIndex);
            int scrambleSeed = UnityEngine.Random.Range(1, 100000);

            _rollGenerationId = (ushort)(_rollGenerationId >= 65000 ? 1 : _rollGenerationId + 1);
            ApplyModifierAuthoritative(chosen, scrambleSeed, _rollGenerationId, playRevealAnimation: true);
        }

        /// <summary>
        /// Allows deterministic testing or server-forced selection of a specific Tarot modifier.
        /// </summary>
        public void ForceSetModifierAuthoritative(MatchModifierId modifierId, bool playRevealAnimation = true, int? explicitSeed = null)
        {
            int seed = explicitSeed ?? UnityEngine.Random.Range(1, 100000);
            _rollGenerationId = (ushort)(_rollGenerationId >= 65000 ? 1 : _rollGenerationId + 1);
            ApplyModifierAuthoritative(modifierId, seed, _rollGenerationId, playRevealAnimation);
        }

        /// <summary>
        /// Called on clients when receiving the embedded modifier payload inside NetworkMatchManager's MatchLaunch packet.
        /// Ensures 0-frame delay and 100% identical modifier across all players at match launch.
        /// </summary>
        public void ReceiveEmbeddedLaunchModifierFromServer(MatchModifierId modifierId, int scrambleSeed, ushort generationId)
        {
            var nm = NetworkManager.Singleton;
            if (nm != null && nm.IsServer) return;
            if (modifierId == MatchModifierId.None) return;

            // Only restart reveal if this is a new generation or we haven't started displaying it yet
            bool isNewGen = generationId != _rollGenerationId || _activeModifier != modifierId;
            if (isNewGen)
            {
                ApplyLocalModifierState(
                    modifierId,
                    scrambleSeed,
                    generationId,
                    ModifierSyncPhase.WaitingForAllDisplays,
                    HoldDurationSeconds,
                    playRevealAnimation: true);
            }
            SendLocalDisplayAckToServer();
        }

        public void SetRevealElapsedForPreview(float elapsedSeconds)
        {
            _isRevealSequenceRunning = true;
            _syncPhase = ModifierSyncPhase.SynchronizedHoldCountdown;
            _revealElapsedSeconds = elapsedSeconds;
            if (elapsedSeconds >= SpinDurationSeconds)
            {
                _holdRemainingSeconds = Mathf.Clamp(HoldDurationSeconds - (elapsedSeconds - SpinDurationSeconds), 0f, HoldDurationSeconds);
            }
            else
            {
                _holdRemainingSeconds = HoldDurationSeconds;
            }
            UpdateRevealAnimationFrame();
        }

        private void ApplyModifierAuthoritative(MatchModifierId modifierId, int scrambleSeed, ushort generationId, bool playRevealAnimation)
        {
            _hasRolledForCurrentScene = true;
            _serverDisplayedAckClients.Clear();

            var nm = NetworkManager.Singleton;
            bool isMultiplayerServer = nm != null && nm.IsListening && nm.IsServer && nm.ConnectedClientsIds.Count > 1;
            ModifierSyncPhase initialPhase = !playRevealAnimation
                ? ModifierSyncPhase.RevealCompleteUnfrozen
                : (isMultiplayerServer ? ModifierSyncPhase.WaitingForAllDisplays : ModifierSyncPhase.SynchronizedHoldCountdown);

            ApplyLocalModifierState(modifierId, scrambleSeed, generationId, initialPhase, HoldDurationSeconds, playRevealAnimation);

            bool isServerOrOffline = nm == null || !nm.IsListening || nm.IsServer;
            if (isServerOrOffline)
            {
                if (nm != null && nm.IsListening)
                {
                    _serverDisplayedAckClients.Add(nm.LocalClientId);
                }
                UpdateServerAckCounts();

                if (modifierId == MatchModifierId.TheTower && PveHangarLootDirector.Instance != null)
                {
                    PveHangarLootDirector.Instance.RollActiveContainersAuthoritative(scrambleSeed);
                }

                BroadcastModifierStateToClients();
            }
        }

        private void ApplyLocalModifierState(
            MatchModifierId modifierId,
            int scrambleSeed,
            ushort generationId,
            ModifierSyncPhase phase,
            float holdRemaining,
            bool playRevealAnimation)
        {
            bool modifierOrGenChanged = _activeModifier != modifierId || _rollGenerationId != generationId;
            _activeModifier = modifierId;
            _districtScrambleSeed = scrambleSeed;
            _rollGenerationId = generationId;
            _syncPhase = phase;
            _holdRemainingSeconds = Mathf.Clamp(holdRemaining, 0f, HoldDurationSeconds);

            EnsureUI();
            RefreshModifierVisualContent(modifierId);

            if (modifierId == MatchModifierId.None)
            {
                _isRevealSequenceRunning = false;
                _syncPhase = ModifierSyncPhase.None;
                ScorchedInputGates.IsModifierRevealFrozen = false;
                if (_revealOverlayRoot != null) _revealOverlayRoot.SetActive(false);
                if (_sideCardPanelRoot != null) _sideCardPanelRoot.SetActive(false);
                if (modifierOrGenChanged) OnModifierChanged?.Invoke(modifierId);
                return;
            }

            if (playRevealAnimation && phase != ModifierSyncPhase.RevealCompleteUnfrozen)
            {
                if (!_isRevealSequenceRunning || modifierOrGenChanged)
                {
                    _revealElapsedSeconds = 0f;
                    _fadeOutElapsedSeconds = 0f;
                    _barrierWaitElapsedSeconds = 0f;
                }
                _isRevealSequenceRunning = true;
                ScorchedInputGates.IsModifierRevealFrozen = true;
                if (_revealOverlayRoot != null) _revealOverlayRoot.SetActive(true);
                if (_revealOverlayGroup != null) _revealOverlayGroup.alpha = 1f;
                if (_sideCardPanelRoot != null) _sideCardPanelRoot.SetActive(false);
                UpdateRevealAnimationFrame();
            }
            else
            {
                CompleteAndUnfreezeLocalReveal(immediateHideOverlay: !playRevealAnimation);
            }

            if (modifierOrGenChanged)
            {
                MatchModifierMetadata meta = GetMetadata(modifierId);
                Debug.Log($"[ScorchedMatchModifierManager] Active Match Modifier (Gen #{generationId}): {meta.Title} — {meta.Description} [Phase={phase}]");
                OnModifierChanged?.Invoke(modifierId);
            }
        }

        private void CompleteAndUnfreezeLocalReveal(bool immediateHideOverlay)
        {
            _syncPhase = ModifierSyncPhase.RevealCompleteUnfrozen;
            _holdRemainingSeconds = 0f;
            ScorchedInputGates.IsModifierRevealFrozen = false;
            ScorchedInputGates.ResetGameplayInventoryGates();

            if (immediateHideOverlay)
            {
                _isRevealSequenceRunning = false;
                if (_revealOverlayRoot != null) _revealOverlayRoot.SetActive(false);
            }

            UpdateSideCardCompanionVisibility();
            EnsureLocalPlayerUnstuckAndReady();
        }

        /// <summary>
        /// Guarantees that when the 5-second Tarot Modifier Reveal unfreezes, the local player
        /// is never stuck in an input gate, disabled CharacterController, or floor overlap.
        /// </summary>
        private static void EnsureLocalPlayerUnstuckAndReady()
        {
            ScorchedInputGates.IsModifierRevealFrozen = false;
            ScorchedInputGates.IsBackpackOpen = false;
            ScorchedInputGates.IsContainerOpen = false;
            ScorchedInputGates.IsExtractionOpen = false;

            var movements = FindObjectsByType<PlayerMovement>();
            for (int i = 0; i < movements.Length; i++)
            {
                PlayerMovement pm = movements[i];
                if (pm == null) continue;
                if (pm.IsSpawned && !pm.IsOwner) continue;

                var cc = pm.GetComponent<CharacterController>();
                if (cc != null && !cc.enabled)
                {
                    cc.enabled = true;
                }
            }
        }

        private void UpdateServerAckCounts()
        {
            var nm = NetworkManager.Singleton;
            if (nm == null || !nm.IsListening || !nm.IsServer)
            {
                _syncedAckedPlayerCount = 1;
                _syncedRequiredPlayerCount = 1;
                return;
            }

            var connected = nm.ConnectedClientsIds;
            int required = connected != null ? Mathf.Max(1, connected.Count) : 1;
            int acked = 0;
            if (connected != null)
            {
                for (int i = 0; i < connected.Count; i++)
                {
                    if (_serverDisplayedAckClients.Contains(connected[i]))
                    {
                        acked++;
                    }
                }
            }
            _syncedAckedPlayerCount = Mathf.Clamp(acked, 0, required);
            _syncedRequiredPlayerCount = required;
        }

        private bool HaveAllConnectedClientsAckedDisplay()
        {
            var nm = NetworkManager.Singleton;
            if (nm == null || !nm.IsListening || !nm.IsServer)
            {
                return true;
            }

            var connected = nm.ConnectedClientsIds;
            if (connected == null || connected.Count == 0)
            {
                return true;
            }

            for (int i = 0; i < connected.Count; i++)
            {
                if (!_serverDisplayedAckClients.Contains(connected[i]))
                {
                    return false;
                }
            }
            return true;
        }

        private void BroadcastModifierStateToClients()
        {
            var nm = NetworkManager.Singleton;
            if (nm == null || !nm.IsListening || !nm.IsServer || nm.CustomMessagingManager == null)
            {
                return;
            }
            if (_activeModifier == MatchModifierId.None) return;

            UpdateServerAckCounts();

            using var writer = new FastBufferWriter(32, Allocator.Temp);
            writer.WriteValueSafe(_rollGenerationId);
            writer.WriteValueSafe((byte)_activeModifier);
            writer.WriteValueSafe(_districtScrambleSeed);
            writer.WriteValueSafe((byte)_syncPhase);
            writer.WriteValueSafe(_holdRemainingSeconds);
            writer.WriteValueSafe((byte)Mathf.Clamp(_syncedAckedPlayerCount, 0, 255));
            writer.WriteValueSafe((byte)Mathf.Clamp(_syncedRequiredPlayerCount, 1, 255));
            nm.CustomMessagingManager.SendNamedMessageToAll(ModifierSyncMessageName, writer, NetworkDelivery.ReliableSequenced);
        }

        private void SendModifierToSingleClient(ulong clientId)
        {
            var nm = NetworkManager.Singleton;
            if (nm == null || !nm.IsListening || !nm.IsServer || nm.CustomMessagingManager == null)
            {
                return;
            }
            if (_activeModifier == MatchModifierId.None) return;

            UpdateServerAckCounts();

            using var writer = new FastBufferWriter(32, Allocator.Temp);
            writer.WriteValueSafe(_rollGenerationId);
            writer.WriteValueSafe((byte)_activeModifier);
            writer.WriteValueSafe(_districtScrambleSeed);
            writer.WriteValueSafe((byte)_syncPhase);
            writer.WriteValueSafe(_holdRemainingSeconds);
            writer.WriteValueSafe((byte)Mathf.Clamp(_syncedAckedPlayerCount, 0, 255));
            writer.WriteValueSafe((byte)Mathf.Clamp(_syncedRequiredPlayerCount, 1, 255));
            nm.CustomMessagingManager.SendNamedMessage(ModifierSyncMessageName, clientId, writer, NetworkDelivery.ReliableSequenced);
        }

        private void SendLocalDisplayAckToServer()
        {
            var nm = NetworkManager.Singleton;
            if (nm == null || !nm.IsListening || nm.CustomMessagingManager == null) return;
            if (_activeModifier == MatchModifierId.None) return;
            if (_revealOverlayRoot == null || !_revealOverlayRoot.activeSelf) return;

            if (nm.IsServer)
            {
                _serverDisplayedAckClients.Add(nm.LocalClientId);
                return;
            }

            using var writer = new FastBufferWriter(8, Allocator.Temp);
            writer.WriteValueSafe(_rollGenerationId);
            writer.WriteValueSafe((byte)_activeModifier);
            nm.CustomMessagingManager.SendNamedMessage(ModifierDisplayAckMessageName, NetworkManager.ServerClientId, writer, NetworkDelivery.ReliableSequenced);
        }

        private void EnsureCustomMessagingRegistered()
        {
            var nm = NetworkManager.Singleton;
            if (nm == null || !nm.IsListening || nm.CustomMessagingManager == null)
            {
                _customMessagingRegistered = false;
                _registeredNetworkManager = null;
                return;
            }

            if (_customMessagingRegistered && _registeredNetworkManager == nm)
            {
                return;
            }

            nm.CustomMessagingManager.UnregisterNamedMessageHandler(ModifierSyncMessageName);
            nm.CustomMessagingManager.RegisterNamedMessageHandler(ModifierSyncMessageName, OnModifierSyncMessageReceived);
            nm.CustomMessagingManager.UnregisterNamedMessageHandler(ModifierDisplayAckMessageName);
            nm.CustomMessagingManager.RegisterNamedMessageHandler(ModifierDisplayAckMessageName, OnModifierDisplayAckReceived);
            nm.OnClientConnectedCallback -= HandleClientConnected;
            nm.OnClientConnectedCallback += HandleClientConnected;
            nm.OnClientDisconnectCallback -= HandleClientDisconnected;
            nm.OnClientDisconnectCallback += HandleClientDisconnected;

            _customMessagingRegistered = true;
            _registeredNetworkManager = nm;
        }

        private void HandleClientConnected(ulong clientId)
        {
            var nm = NetworkManager.Singleton;
            if (nm != null && nm.IsServer && clientId != nm.LocalClientId && _activeModifier != MatchModifierId.None)
            {
                SendModifierToSingleClient(clientId);
            }
        }

        private void HandleClientDisconnected(ulong clientId)
        {
            var nm = NetworkManager.Singleton;
            if (nm != null && nm.IsServer)
            {
                _serverDisplayedAckClients.Remove(clientId);
                UpdateServerAckCounts();
            }
        }

        private void OnModifierDisplayAckReceived(ulong senderClientId, FastBufferReader reader)
        {
            var nm = NetworkManager.Singleton;
            if (nm == null || !nm.IsServer) return;

            reader.ReadValueSafe(out ushort ackGenId);
            reader.ReadValueSafe(out byte ackModByte);

            if (ackGenId == _rollGenerationId && (MatchModifierId)ackModByte == _activeModifier)
            {
                if (_serverDisplayedAckClients.Add(senderClientId))
                {
                    UpdateServerAckCounts();
                    if (_syncPhase == ModifierSyncPhase.WaitingForAllDisplays && HaveAllConnectedClientsAckedDisplay())
                    {
                        _syncPhase = ModifierSyncPhase.SynchronizedHoldCountdown;
                        _holdRemainingSeconds = HoldDurationSeconds;
                        BroadcastModifierStateToClients();
                    }
                }
            }
            else if (_activeModifier != MatchModifierId.None)
            {
                // Client had an older generation or wrong modifier; immediately push authoritative modifier to them
                SendModifierToSingleClient(senderClientId);
            }
        }

        private void OnModifierSyncMessageReceived(ulong senderClientId, FastBufferReader reader)
        {
            var nm = NetworkManager.Singleton;
            if (nm != null && nm.IsServer) return;

            reader.ReadValueSafe(out ushort genId);
            reader.ReadValueSafe(out byte rawId);
            reader.ReadValueSafe(out int seed);
            reader.ReadValueSafe(out byte phaseByte);
            reader.ReadValueSafe(out float serverHoldRemaining);
            reader.ReadValueSafe(out byte ackedCount);
            reader.ReadValueSafe(out byte requiredCount);

            MatchModifierId modId = (MatchModifierId)rawId;
            ModifierSyncPhase phase = (ModifierSyncPhase)phaseByte;
            _syncedAckedPlayerCount = ackedCount;
            _syncedRequiredPlayerCount = Mathf.Max(1, (int)requiredCount);

            bool isNewModifierOrGen = genId != _rollGenerationId || modId != _activeModifier;
            if (isNewModifierOrGen)
            {
                ApplyLocalModifierState(
                    modId,
                    seed,
                    genId,
                    phase,
                    serverHoldRemaining,
                    playRevealAnimation: phase != ModifierSyncPhase.RevealCompleteUnfrozen);
            }
            else
            {
                _districtScrambleSeed = seed;
                _syncPhase = phase;
                // Keep client countdown tightly synced to authoritative server remaining time
                _holdRemainingSeconds = Mathf.Clamp(serverHoldRemaining, 0f, HoldDurationSeconds);

                if (phase == ModifierSyncPhase.RevealCompleteUnfrozen)
                {
                    CompleteAndUnfreezeLocalReveal(immediateHideOverlay: false);
                }
            }

            if (_syncPhase == ModifierSyncPhase.WaitingForAllDisplays)
            {
                SendLocalDisplayAckToServer();
            }
        }

        private void Update()
        {
            EnsureCustomMessagingRegistered();
            CheckAutoRollInDirectCombatScene();

            float dt = Time.unscaledDeltaTime > 0.1f ? 0.016f : Time.unscaledDeltaTime;
            var nm = NetworkManager.Singleton;
            bool isServerOrOffline = nm == null || !nm.IsListening || nm.IsServer;

            if (_activeModifier != MatchModifierId.None)
            {
                if (isServerOrOffline)
                {
                    TickServerAuthoritativeBarrierAndCountdown(dt, nm);
                }
                else
                {
                    TickClientSynchronizedBarrierAndCountdown(dt);
                }
            }

            if (_isRevealSequenceRunning)
            {
                _revealElapsedSeconds += dt;
                UpdateRevealAnimationFrame();
            }

            UpdateSideCardCompanionVisibility();
        }

        /// <summary>
        /// Displays the Tarot Card asset strictly beside the Expanded Tactical Map (when player presses [M])
        /// or beside the Scoreboard (when player presses [TAB]), never overlapping the top-left minimap.
        /// </summary>
        private void UpdateSideCardCompanionVisibility()
        {
            if (_sideCardPanelRoot == null || _sideCardPanelRect == null) return;

            string activeScene = SceneManager.GetActiveScene().name;
            bool inCombatScene = !string.IsNullOrEmpty(activeScene) && activeScene != "MainMenu" && !Scorched.UI.MainMenuUIManager.IsMenuOpen;
            bool mapExpanded = Scorched.UI.ScorchedTacticalMapUI.Instance != null && Scorched.UI.ScorchedTacticalMapUI.Instance.IsMapExpanded;
            bool scoreboardOpen = Scorched.UI.ScoreboardUI.Instance != null && Scorched.UI.ScoreboardUI.Instance.IsVisible;

            bool shouldShow = inCombatScene &&
                              _activeModifier != MatchModifierId.None &&
                              !_isRevealSequenceRunning &&
                              !IsRevealFreezeActive &&
                              (mapExpanded || scoreboardOpen);

            if (_sideCardPanelRoot.activeSelf != shouldShow)
            {
                _sideCardPanelRoot.SetActive(shouldShow);
            }

            if (!shouldShow) return;

            // Scoreboard is 760x540 centered (right edge +380); Expanded Map is 582x606 centered (right edge +291)
            Vector2 targetPos = scoreboardOpen
                ? new Vector2(540f, 0f)
                : new Vector2(452f, 0f);
            if (_sideCardPanelRect.anchoredPosition != targetPos)
            {
                _sideCardPanelRect.anchoredPosition = targetPos;
            }
        }

        private void TickServerAuthoritativeBarrierAndCountdown(float dt, NetworkManager nm)
        {
            if (nm != null && nm.IsListening && _revealOverlayRoot != null && _revealOverlayRoot.activeSelf)
            {
                _serverDisplayedAckClients.Add(nm.LocalClientId);
            }

            if (_syncPhase == ModifierSyncPhase.WaitingForAllDisplays)
            {
                _barrierWaitElapsedSeconds += dt;
                UpdateServerAckCounts();

                // Wait until card finishes its 1.25s spin AND every connected player has confirmed display on their screen
                bool spinDone = _revealElapsedSeconds >= SpinDurationSeconds;
                bool allDisplayed = HaveAllConnectedClientsAckedDisplay() || _barrierWaitElapsedSeconds >= MaxBarrierWaitTimeoutSeconds;
                if (spinDone && allDisplayed)
                {
                    _syncPhase = ModifierSyncPhase.SynchronizedHoldCountdown;
                    _holdRemainingSeconds = HoldDurationSeconds;
                    BroadcastModifierStateToClients();
                }
            }
            else if (_syncPhase == ModifierSyncPhase.SynchronizedHoldCountdown)
            {
                // Only start ticking down the 5.0 seconds once the spin (1.25s) has completed
                if (_revealElapsedSeconds >= SpinDurationSeconds)
                {
                    _holdRemainingSeconds = Mathf.Max(0f, _holdRemainingSeconds - dt);
                    if (_holdRemainingSeconds <= 0f)
                    {
                        CompleteAndUnfreezeLocalReveal(immediateHideOverlay: false);
                        BroadcastModifierStateToClients();
                    }
                }
            }

            // Periodic authoritative sync broadcast so delayed clients or dropped packets always converge immediately
            if (nm != null && nm.IsListening && nm.IsServer)
            {
                _syncBroadcastTimer += dt;
                float interval = _syncPhase == ModifierSyncPhase.RevealCompleteUnfrozen
                    ? PostRevealHeartbeatIntervalSeconds
                    : SyncBroadcastIntervalSeconds;
                if (_syncBroadcastTimer >= interval)
                {
                    _syncBroadcastTimer = 0f;
                    BroadcastModifierStateToClients();
                }
            }
        }

        private void TickClientSynchronizedBarrierAndCountdown(float dt)
        {
            if (_syncPhase == ModifierSyncPhase.WaitingForAllDisplays)
            {
                _barrierWaitElapsedSeconds += dt;
                _clientAckResendTimer += dt;
                if (_clientAckResendTimer >= 0.20f)
                {
                    _clientAckResendTimer = 0f;
                    SendLocalDisplayAckToServer();
                }

                // Hard fail-safe: if network packets from server were lost for > MaxBarrierWaitTimeoutSeconds, transition to countdown
                if (_barrierWaitElapsedSeconds >= MaxBarrierWaitTimeoutSeconds + 1.5f)
                {
                    _syncPhase = ModifierSyncPhase.SynchronizedHoldCountdown;
                }
            }
            else if (_syncPhase == ModifierSyncPhase.SynchronizedHoldCountdown)
            {
                if (_revealElapsedSeconds >= SpinDurationSeconds)
                {
                    _holdRemainingSeconds = Mathf.Max(0f, _holdRemainingSeconds - dt);
                    if (_holdRemainingSeconds <= 0f)
                    {
                        CompleteAndUnfreezeLocalReveal(immediateHideOverlay: false);
                    }
                }
            }
        }

        private void CheckAutoRollInDirectCombatScene()
        {
            if (_hasRolledForCurrentScene) return;

            string activeScene = SceneManager.GetActiveScene().name;
            if (string.IsNullOrEmpty(activeScene) || activeScene == "MainMenu") return;

            // Wait until MainMenu overlay is closed and PreMatch room is no longer frozen
            if (Scorched.UI.MainMenuUIManager.IsMenuOpen) return;

            var nm = NetworkManager.Singleton;
            bool isServerOrOffline = nm == null || !nm.IsListening || nm.IsServer;
            if (!isServerOrOffline) return;

            if (NetworkMatchManager.Instance != null)
            {
                if (NetworkMatchManager.Instance.IsPreMatchFrozen)
                {
                    return; // Wait for ExecuteSynchronizedMatchLaunchAuthoritative when all players finish loading
                }
            }

            bool isPve = ResolveIsPveMatchAuthoritative();
            RollAndBroadcastMatchModifierAuthoritative(isPve);
        }

        private void UpdateRevealAnimationFrame()
        {
            bool shouldFreeze = _syncPhase == ModifierSyncPhase.WaitingForAllDisplays ||
                                _syncPhase == ModifierSyncPhase.SynchronizedHoldCountdown;
            ScorchedInputGates.IsModifierRevealFrozen = shouldFreeze;

            Sprite frontSprite = GetCardSprite(_activeModifier);

            // Phase 1: 3D Tarot Card Spin (0 .. SpinDurationSeconds)
            if (_revealElapsedSeconds < SpinDurationSeconds && _syncPhase != ModifierSyncPhase.RevealCompleteUnfrozen)
            {
                float t = Mathf.Clamp01(_revealElapsedSeconds / SpinDurationSeconds);
                // Cubic ease-out across 2.5 full turns (900 degrees -> 0 degrees)
                float easeOut = 1f - Mathf.Pow(1f - t, 3f);
                float angleDeg = (1f - easeOut) * 900f;
                float angleRad = angleDeg * Mathf.Deg2Rad;
                float cosAngle = Mathf.Cos(angleRad);

                bool showingFront = cosAngle >= 0f;
                float horizScale = Mathf.Max(0.03f, Mathf.Abs(cosAngle));
                float scalePop = Mathf.Lerp(0.76f, 1.0f, easeOut);

                if (_cardPivotRect != null)
                {
                    _cardPivotRect.localScale = new Vector3(horizScale * scalePop, scalePop, 1f);
                }
                if (_cardFaceImage != null)
                {
                    _cardFaceImage.sprite = showingFront && frontSprite != null ? frontSprite : _cardBackSprite;
                }
                if (_countdownText != null)
                {
                    if (_syncedRequiredPlayerCount > 1 && _syncPhase == ModifierSyncPhase.WaitingForAllDisplays)
                    {
                        _countdownText.text = $"SYNCHRONIZING PLAYERS ({_syncedAckedPlayerCount}/{_syncedRequiredPlayerCount} DISPLAYED) • MOVEMENT & PREP TIMER FROZEN";
                    }
                    else
                    {
                        _countdownText.text = "DRAWING MATCH TAROT MODIFIER... // OPERATIVES & PREP TIMER FROZEN";
                    }
                }
                if (_countdownFillBar != null)
                {
                    _countdownFillBar.fillAmount = 1f;
                }
                return;
            }

            // Phase 1B: Waiting at full face-up reveal if any delayed player hasn't displayed the modifier yet
            if (_syncPhase == ModifierSyncPhase.WaitingForAllDisplays)
            {
                if (_cardPivotRect != null)
                {
                    _cardPivotRect.localScale = Vector3.one;
                }
                if (_cardFaceImage != null && frontSprite != null)
                {
                    _cardFaceImage.sprite = frontSprite;
                }
                if (_countdownText != null)
                {
                    _countdownText.text = $"WAITING FOR ALL PLAYERS TO DISPLAY MODIFIER ({_syncedAckedPlayerCount}/{_syncedRequiredPlayerCount}) • PREP TIMER FROZEN";
                }
                if (_countdownFillBar != null)
                {
                    _countdownFillBar.fillAmount = 1f;
                }
                return;
            }

            // Phase 2: Synchronized 5-Second Full Card Hold on Screen
            if (_syncPhase == ModifierSyncPhase.SynchronizedHoldCountdown)
            {
                float holdElapsed = HoldDurationSeconds - _holdRemainingSeconds;
                float popWave = 1f + 0.015f * Mathf.Sin(holdElapsed * 3.2f);

                if (_cardPivotRect != null)
                {
                    _cardPivotRect.localScale = new Vector3(popWave, popWave, 1f);
                }
                if (_cardFaceImage != null && frontSprite != null)
                {
                    _cardFaceImage.sprite = frontSprite;
                }
                if (_countdownText != null)
                {
                    _countdownText.text = $"MOVEMENT & PREP TIMER FROZEN • MATCH STARTS IN {_holdRemainingSeconds:0.0}s";
                }
                if (_countdownFillBar != null)
                {
                    _countdownFillBar.fillAmount = Mathf.Clamp01(_holdRemainingSeconds / HoldDurationSeconds);
                }
                return;
            }

            // Phase 3: Smooth Fade-Out once RevealCompleteUnfrozen is active
            _fadeOutElapsedSeconds += Time.unscaledDeltaTime > 0.1f ? 0.016f : Time.unscaledDeltaTime;
            float fadeT = Mathf.Clamp01(_fadeOutElapsedSeconds / FadeOutDurationSeconds);
            if (_revealOverlayGroup != null)
            {
                _revealOverlayGroup.alpha = 1f - fadeT;
            }
            if (fadeT >= 1f)
            {
                _isRevealSequenceRunning = false;
                if (_revealOverlayRoot != null) _revealOverlayRoot.SetActive(false);
            }
        }

        private void RefreshModifierVisualContent(MatchModifierId id)
        {
            MatchModifierMetadata meta = GetMetadata(id);
            Sprite frontSprite = GetCardSprite(id);

            if (_modeTagText != null)
            {
                _modeTagText.text = $"// {meta.ArcanaLabel}";
                _modeTagText.color = meta.AccentColor;
            }
            if (_cardGlowImage != null)
            {
                _cardGlowImage.color = new Color(meta.AccentColor.r, meta.AccentColor.g, meta.AccentColor.b, 0.32f);
            }
            if (_cardFrameImage != null)
            {
                _cardFrameImage.color = meta.AccentColor;
            }
            if (_countdownFillBar != null)
            {
                _countdownFillBar.color = meta.AccentColor;
            }

            if (_sideCardFrameImage != null)
            {
                _sideCardFrameImage.color = meta.AccentColor;
            }
            if (_sideCardHeaderText != null)
            {
                _sideCardHeaderText.color = meta.AccentColor;
            }
            if (_sideCardFaceImage != null)
            {
                _sideCardFaceImage.sprite = frontSprite != null ? frontSprite : _cardBackSprite;
            }
        }

        private void PreloadModifierSprites()
        {
            foreach (MatchModifierId id in Enum.GetValues(typeof(MatchModifierId)))
            {
                if (id == MatchModifierId.None) continue;
                GetCardSprite(id);
            }
        }

        public Sprite GetCardSprite(MatchModifierId id)
        {
            if (id == MatchModifierId.None) return _cardBackSprite;
            if (_cardSprites.TryGetValue(id, out Sprite cached) && cached != null)
            {
                return cached;
            }

            MatchModifierMetadata meta = GetMetadata(id);
            if (string.IsNullOrEmpty(meta.ResourcePath)) return _cardBackSprite;

            Sprite sp = Resources.Load<Sprite>(meta.ResourcePath);
            if (sp == null)
            {
                Texture2D tex = Resources.Load<Texture2D>(meta.ResourcePath);
                if (tex != null)
                {
                    sp = Sprite.Create(
                        tex,
                        new Rect(0f, 0f, tex.width, tex.height),
                        new Vector2(0.5f, 0.5f),
                        100f);
                }
            }

            if (sp != null)
            {
                _cardSprites[id] = sp;
                return sp;
            }

            return _cardBackSprite;
        }

        private void BuildProceduralCardBackSprite()
        {
            const int w = 256;
            const int h = 448;
            Texture2D tex = new Texture2D(w, h, TextureFormat.RGBA32, false)
            {
                name = "TarotCardBack_Procedural",
                wrapMode = TextureWrapMode.Clamp,
                filterMode = FilterMode.Bilinear
            };

            Color bgDark = new Color(0.06f, 0.05f, 0.08f, 1f);
            Color gold = new Color(0.86f, 0.68f, 0.28f, 1f);
            Color goldDim = new Color(0.45f, 0.34f, 0.16f, 1f);

            Color[] pixels = new Color[w * h];
            Vector2 center = new Vector2(w * 0.5f, h * 0.5f);

            for (int y = 0; y < h; y++)
            {
                for (int x = 0; x < w; x++)
                {
                    Color c = bgDark;
                    bool outerBorder = x < 10 || x >= w - 10 || y < 10 || y >= h - 10;
                    bool innerBorder = (x >= 18 && x <= 21 && y >= 18 && y <= h - 18) ||
                                       (x >= w - 22 && x <= w - 19 && y >= 18 && y <= h - 18) ||
                                       (y >= 18 && y <= 21 && x >= 18 && x <= w - 18) ||
                                       (y >= h - 22 && y <= h - 19 && x >= 18 && x <= w - 18);

                    float dx = (x - center.x);
                    float dy = (y - center.y);
                    float dist = Mathf.Sqrt(dx * dx + dy * dy);
                    float angle = Mathf.Atan2(dy, dx);
                    bool sunburst = Mathf.Abs(dist - 72f) < 3.5f ||
                                    Mathf.Abs(dist - 44f) < 2.5f ||
                                    (dist < 72f && dist > 18f && Mathf.Abs(Mathf.Sin(angle * 8f)) > 0.96f);

                    if (outerBorder || innerBorder || sunburst)
                    {
                        c = gold;
                    }
                    else if (((x + y) % 16 == 0 || (x - y + 512) % 16 == 0) && x > 22 && x < w - 22 && y > 22 && y < h - 22)
                    {
                        c = goldDim;
                    }

                    pixels[y * w + x] = c;
                }
            }

            tex.SetPixels(pixels);
            tex.Apply(false, false);
            _cardBackSprite = Sprite.Create(tex, new Rect(0, 0, w, h), new Vector2(0.5f, 0.5f), 100f);
        }

        private void EnsureUI()
        {
            if (_canvas != null) return;

            Font font = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");

            var canvasGo = new GameObject("ScorchedMatchModifierCanvas");
            canvasGo.transform.SetParent(transform, false);
            _canvas = canvasGo.AddComponent<Canvas>();
            _canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            _canvas.sortingOrder = 195;

            var scaler = canvasGo.AddComponent<CanvasScaler>();
            scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            scaler.referenceResolution = new Vector2(1920f, 1080f);
            scaler.matchWidthOrHeight = 0.5f;

            canvasGo.AddComponent<GraphicRaycaster>();

            // 1. Full-Screen Tarot Reveal Overlay
            _revealOverlayRoot = new GameObject("TarotRevealOverlay");
            _revealOverlayRoot.transform.SetParent(canvasGo.transform, false);
            var overlayRt = _revealOverlayRoot.AddComponent<RectTransform>();
            overlayRt.anchorMin = Vector2.zero;
            overlayRt.anchorMax = Vector2.one;
            overlayRt.offsetMin = Vector2.zero;
            overlayRt.offsetMax = Vector2.zero;

            _revealOverlayGroup = _revealOverlayRoot.AddComponent<CanvasGroup>();
            _revealOverlayGroup.blocksRaycasts = false;
            _revealOverlayGroup.interactable = false;

            var backdropImg = _revealOverlayRoot.AddComponent<Image>();
            backdropImg.color = new Color(0.02f, 0.03f, 0.05f, 0.84f);
            backdropImg.raycastTarget = false;

            // Top Banner Header
            _modeTagText = CreateText(_revealOverlayRoot.transform, "ModeTagText", font, 22, FontStyle.Bold, TextAnchor.MiddleCenter,
                new Color(0.95f, 0.72f, 0.22f, 1f));
            SetAnchoredRect(_modeTagText.rectTransform, new Vector2(0.5f, 0.91f), new Vector2(960f, 36f));

            var subHeader = CreateText(_revealOverlayRoot.transform, "SubHeaderText", font, 15, FontStyle.Bold, TextAnchor.MiddleCenter,
                new Color(0.78f, 0.82f, 0.88f, 0.92f));
            subHeader.text = "PERMANENT MATCH-WIDE MODIFIER • AFFECTS ALL PLAYERS FOR THE ENTIRE GAME";
            SetAnchoredRect(subHeader.rectTransform, new Vector2(0.5f, 0.875f), new Vector2(960f, 28f));

            // Center Spinning Tarot Card Pivot
            var cardPivotGo = new GameObject("TarotCardPivot");
            cardPivotGo.transform.SetParent(_revealOverlayRoot.transform, false);
            _cardPivotRect = cardPivotGo.AddComponent<RectTransform>();
            SetAnchoredRect(_cardPivotRect, new Vector2(0.5f, 0.54f), new Vector2(340f, 585f));

            // Outer Glow
            var glowGo = new GameObject("CardGlow");
            glowGo.transform.SetParent(_cardPivotRect, false);
            var glowRt = glowGo.AddComponent<RectTransform>();
            glowRt.anchorMin = Vector2.zero;
            glowRt.anchorMax = Vector2.one;
            glowRt.offsetMin = new Vector2(-18f, -18f);
            glowRt.offsetMax = new Vector2(18f, 18f);
            _cardGlowImage = glowGo.AddComponent<Image>();
            _cardGlowImage.color = new Color(0.95f, 0.72f, 0.22f, 0.28f);
            _cardGlowImage.raycastTarget = false;

            // Gold Card Frame
            var frameGo = new GameObject("CardFrame");
            frameGo.transform.SetParent(_cardPivotRect, false);
            var frameRt = frameGo.AddComponent<RectTransform>();
            frameRt.anchorMin = Vector2.zero;
            frameRt.anchorMax = Vector2.one;
            frameRt.offsetMin = new Vector2(-4f, -4f);
            frameRt.offsetMax = new Vector2(4f, 4f);
            _cardFrameImage = frameGo.AddComponent<Image>();
            _cardFrameImage.color = new Color(0.92f, 0.72f, 0.26f, 1f);
            _cardFrameImage.raycastTarget = false;

            // Card Artwork Face
            var faceGo = new GameObject("CardFaceImage");
            faceGo.transform.SetParent(_cardPivotRect, false);
            var faceRt = faceGo.AddComponent<RectTransform>();
            faceRt.anchorMin = Vector2.zero;
            faceRt.anchorMax = Vector2.one;
            faceRt.offsetMin = Vector2.zero;
            faceRt.offsetMax = Vector2.zero;
            _cardFaceImage = faceGo.AddComponent<Image>();
            _cardFaceImage.preserveAspect = false;
            _cardFaceImage.raycastTarget = false;

            // Bottom Compact Countdown Plaque (no redundant title/description since the Tarot card asset displays both)
            var plaqueGo = new GameObject("ModifierCountdownPlaque");
            plaqueGo.transform.SetParent(_revealOverlayRoot.transform, false);
            var plaqueRt = plaqueGo.AddComponent<RectTransform>();
            SetAnchoredRect(plaqueRt, new Vector2(0.5f, 0.14f), new Vector2(680f, 56f));
            var plaqueBg = plaqueGo.AddComponent<Image>();
            Scorched.UI.ScorchedProgressionUIManager.ApplySkinnedSprite(plaqueBg, "ui_panel_glass_charcoal", new Color(0.95f, 0.96f, 0.98f, 0.95f));
            plaqueBg.raycastTarget = false;

            // Countdown Progress Track
            var barBgGo = new GameObject("CountdownTrackBg");
            barBgGo.transform.SetParent(plaqueGo.transform, false);
            var barBgRt = barBgGo.AddComponent<RectTransform>();
            SetAnchoredRect(barBgRt, new Vector2(0.5f, 0.68f), new Vector2(630f, 8f));
            var barBgImg = barBgGo.AddComponent<Image>();
            barBgImg.color = new Color(0.14f, 0.17f, 0.22f, 1f);
            barBgImg.raycastTarget = false;

            var barFillGo = new GameObject("CountdownTrackFill");
            barFillGo.transform.SetParent(barBgGo.transform, false);
            var barFillRt = barFillGo.AddComponent<RectTransform>();
            barFillRt.anchorMin = Vector2.zero;
            barFillRt.anchorMax = Vector2.one;
            barFillRt.offsetMin = Vector2.zero;
            barFillRt.offsetMax = Vector2.zero;
            _countdownFillBar = barFillGo.AddComponent<Image>();
            _countdownFillBar.type = Image.Type.Filled;
            _countdownFillBar.fillMethod = Image.FillMethod.Horizontal;
            _countdownFillBar.fillOrigin = (int)Image.OriginHorizontal.Left;
            _countdownFillBar.fillAmount = 1f;
            _countdownFillBar.color = new Color(0.95f, 0.72f, 0.22f, 1f);
            _countdownFillBar.raycastTarget = false;

            _countdownText = CreateText(plaqueGo.transform, "CountdownStatusText", font, 14, FontStyle.Bold, TextAnchor.MiddleCenter,
                new Color(0.84f, 0.90f, 0.96f, 0.96f));
            SetAnchoredRect(_countdownText.rectTransform, new Vector2(0.5f, 0.30f), new Vector2(640f, 22f));

            // 2. Companion Tarot Card Display (shown beside Expanded Map [M] or Scoreboard [TAB], never over top-left minimap)
            _sideCardPanelRoot = new GameObject("CompanionTarotCardPanel");
            _sideCardPanelRoot.transform.SetParent(canvasGo.transform, false);
            _sideCardPanelRect = _sideCardPanelRoot.AddComponent<RectTransform>();
            _sideCardPanelRect.anchorMin = new Vector2(0.5f, 0.5f);
            _sideCardPanelRect.anchorMax = new Vector2(0.5f, 0.5f);
            _sideCardPanelRect.pivot = new Vector2(0.5f, 0.5f);
            _sideCardPanelRect.anchoredPosition = new Vector2(452f, 0f);
            _sideCardPanelRect.sizeDelta = new Vector2(276f, 498f);

            var sideBg = _sideCardPanelRoot.AddComponent<Image>();
            Scorched.UI.ScorchedProgressionUIManager.ApplySkinnedSprite(sideBg, "ui_panel_glass_charcoal", new Color(0.95f, 0.96f, 0.98f, 0.96f));
            sideBg.raycastTarget = false;

            _sideCardHeaderText = CreateText(_sideCardPanelRoot.transform, "SideCardHeader", font, 12, FontStyle.Bold, TextAnchor.MiddleCenter,
                new Color(0.95f, 0.72f, 0.22f, 1f));
            _sideCardHeaderText.text = "// ACTIVE MATCH MODIFIER";
            var hdrRt = _sideCardHeaderText.rectTransform;
            hdrRt.anchorMin = new Vector2(0f, 1f);
            hdrRt.anchorMax = new Vector2(1f, 1f);
            hdrRt.pivot = new Vector2(0.5f, 1f);
            hdrRt.anchoredPosition = new Vector2(0f, -6f);
            hdrRt.sizeDelta = new Vector2(-12f, 22f);

            var sideFrameGo = new GameObject("SideCardGoldFrame");
            sideFrameGo.transform.SetParent(_sideCardPanelRoot.transform, false);
            var sideFrameRt = sideFrameGo.AddComponent<RectTransform>();
            sideFrameRt.anchorMin = new Vector2(0.5f, 0.5f);
            sideFrameRt.anchorMax = new Vector2(0.5f, 0.5f);
            sideFrameRt.pivot = new Vector2(0.5f, 0.5f);
            sideFrameRt.anchoredPosition = new Vector2(0f, -10f);
            sideFrameRt.sizeDelta = new Vector2(256f, 450f);
            _sideCardFrameImage = sideFrameGo.AddComponent<Image>();
            _sideCardFrameImage.color = new Color(0.92f, 0.72f, 0.26f, 1f);
            _sideCardFrameImage.raycastTarget = false;

            var sideFaceGo = new GameObject("SideCardFaceImage");
            sideFaceGo.transform.SetParent(sideFrameRt, false);
            var sideFaceRt = sideFaceGo.AddComponent<RectTransform>();
            sideFaceRt.anchorMin = Vector2.zero;
            sideFaceRt.anchorMax = Vector2.one;
            sideFaceRt.offsetMin = new Vector2(3f, 3f);
            sideFaceRt.offsetMax = new Vector2(-3f, -3f);
            _sideCardFaceImage = sideFaceGo.AddComponent<Image>();
            _sideCardFaceImage.preserveAspect = false;
            _sideCardFaceImage.raycastTarget = false;

            _revealOverlayRoot.SetActive(false);
            _sideCardPanelRoot.SetActive(false);
        }

        private static Text CreateText(Transform parent, string name, Font font, int fontSize, FontStyle style, TextAnchor alignment, Color color)
        {
            var go = new GameObject(name);
            go.transform.SetParent(parent, false);
            var txt = go.AddComponent<Text>();
            txt.font = font;
            txt.fontSize = fontSize;
            txt.fontStyle = style;
            txt.alignment = alignment;
            txt.color = color;
            txt.horizontalOverflow = HorizontalWrapMode.Wrap;
            txt.verticalOverflow = VerticalWrapMode.Overflow;
            txt.raycastTarget = false;
            return txt;
        }

        private static void SetAnchoredRect(RectTransform rt, Vector2 anchorPos, Vector2 size)
        {
            rt.anchorMin = anchorPos;
            rt.anchorMax = anchorPos;
            rt.pivot = new Vector2(0.5f, 0.5f);
            rt.anchoredPosition = Vector2.zero;
            rt.sizeDelta = size;
        }
    }
}
