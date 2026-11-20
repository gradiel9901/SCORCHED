using System;
using System.Collections.Generic;
using Unity.Collections;
using Unity.Netcode;
using UnityEngine;
using UnityEngine.SceneManagement;
using Scorched.Inventory;
using Scorched.Networking;
using Scorched.Player;
using Scorched.Survival;

namespace Scorched.Combat
{
    /// <summary>
    /// Match engagement game modes supported in SCORCHED.
    /// Default mode is Free For All (FFA).
    /// Host can optionally select Team Match (4v4 Alpha vs Bravo).
    /// </summary>
    public enum GameMode : byte
    {
        FreeForAll = 0,
        TeamMatch = 1,
        RankedFreeForAll = 2,
        PvE = 3
    }

    /// <summary>
    /// Current combat progression state.
    /// </summary>
    public enum MatchState : byte
    {
        WaitingForPlayers = 0,
        WaitingForEqualTeams = 1,
        CombatActive = 2
    }

    /// <summary>
    /// Synchronized pre-match lobby and loading-barrier phase.
    /// Guarantees the Host never enters gameplay before joined players ready up and finish loading.
    /// </summary>
    public enum PreMatchPhase : byte
    {
        None = 0,
        WaitingInRoom = 1,
        SynchronizedLoading = 2,
        MatchActive = 3
    }

    [Serializable]
    public struct RoomPlayerSlot
    {
        public ulong ClientId;
        public string DisplayName;
        public int Team;
        public bool IsHost;
        public bool IsReady;
        public bool IsLoaded;
    }

    /// <summary>
    /// Authoritative server-side match, pre-match waiting room, and synchronized loading barrier controller.
    /// Manages match rules, team assignments, room ready states, synchronized match load ACKs,
    /// and friendly-fire filtering via NGO CustomMessaging (works over LAN, Direct IP, and Unity Relay).
    /// </summary>
    [DisallowMultipleComponent]
    public class NetworkMatchManager : MonoBehaviour
    {
        public const string MatchSyncMessageName = "Scorched_MatchSync";
        public const string RoomSyncMessageName = "Scorched_RoomSync";
        public const string RoomReadyReqMessageName = "Scorched_RoomReadyReq";
        public const string RoomLoadAckMessageName = "Scorched_RoomLoadAck";
        public const string MatchLaunchMessageName = "Scorched_MatchLaunch";
        public const string ClientIdentityMessageName = "Scorched_ClientIdentity";

        private const float MinSynchronizedLoadSeconds = 1.25f;

        public static NetworkMatchManager Instance { get; private set; }

        [Header("Match Settings")]
        [SerializeField] private GameMode _defaultGameMode = GameMode.FreeForAll;

        // Current runtime match state
        [SerializeField] private GameMode _currentGameMode = GameMode.FreeForAll;
        [SerializeField] private MatchState _currentMatchState = MatchState.CombatActive;
        [SerializeField] private PreMatchPhase _currentPreMatchPhase = PreMatchPhase.None;
        [SerializeField] private int _teamAlphaCount = 0;
        [SerializeField] private int _teamBravoCount = 0;
        [SerializeField] private bool _isCombatActive = true;
        [SerializeField] private int _localPlayerTeam = -1; // -1 = FFA, 0 = Alpha, 1 = Bravo

        // Server-authoritative player tracking: ClientId -> Team (0 = Alpha, 1 = Bravo, -1 = FFA)
        private readonly Dictionary<ulong, int> _playerTeams = new Dictionary<ulong, int>();

        // Synchronized pre-match room roster
        private readonly List<RoomPlayerSlot> _roomSlots = new List<RoomPlayerSlot>(8);
        private string _roomName = "Scorched Match #1";
        private int _roomMaxPlayers = 8;
        private string _roomEndpointInfo = string.Empty;
        private WeatherAnomalyMode _roomWeatherMode = WeatherAnomalyMode.SolarDrought;

        // Armed by UI before calling StartHost / HostOnlineRelayAsync
        private bool _armedPreMatchLobbyForHost = false;
        private string _armedRoomName = "Scorched Match #1";
        private int _armedMaxPlayers = 8;
        private GameMode _armedGameMode = GameMode.FreeForAll;
        private string _armedEndpointInfo = string.Empty;
        private WeatherAnomalyMode _armedWeatherMode = WeatherAnomalyMode.SolarDrought;

        private float _loadingEnteredRealtime = 0f;
        private bool _localLoadAckSent = false;
        private bool _handlersRegistered = false;

        public event Action<GameMode, MatchState> OnMatchStateChanged;
        public event Action<PreMatchPhase> OnPreMatchPhaseChanged;
        public event Action OnRoomStateChanged;
        public event Action OnMatchLaunched;

        public GameMode CurrentGameMode => _currentGameMode;
        public MatchState CurrentMatchState => _currentMatchState;
        public PreMatchPhase CurrentPreMatchPhase => _currentPreMatchPhase;
        public int TeamAlphaCount => _teamAlphaCount;
        public int TeamBravoCount => _teamBravoCount;
        public bool IsCombatActive => _isCombatActive && !IsPreMatchFrozen;
        public int LocalPlayerTeam => _localPlayerTeam;

        public bool IsFreeForAll => _currentGameMode == GameMode.FreeForAll || _currentGameMode == GameMode.RankedFreeForAll;
        public bool IsRankedMatch => _currentGameMode == GameMode.RankedFreeForAll;
        public bool IsPvEMode => _currentGameMode == GameMode.PvE;
        public bool IsTeamMatch => _currentGameMode == GameMode.TeamMatch;

        public bool IsPreMatchFrozen =>
            _currentPreMatchPhase == PreMatchPhase.WaitingInRoom ||
            _currentPreMatchPhase == PreMatchPhase.SynchronizedLoading;

        public bool IsWaitingInRoom => _currentPreMatchPhase == PreMatchPhase.WaitingInRoom;
        public bool IsSynchronizedLoading => _currentPreMatchPhase == PreMatchPhase.SynchronizedLoading;

        public string RoomName => _roomName;
        public int RoomMaxPlayers => _roomMaxPlayers;
        public string RoomEndpointInfo => _roomEndpointInfo;
        public WeatherAnomalyMode RoomWeatherMode => _roomWeatherMode;
        public IReadOnlyList<RoomPlayerSlot> RoomSlots => _roomSlots;

        public int TotalRoomPlayersCount => _roomSlots.Count;

        public int ReadyPlayersCount
        {
            get
            {
                int count = 0;
                for (int i = 0; i < _roomSlots.Count; i++)
                {
                    if (_roomSlots[i].IsReady) count++;
                }
                return count;
            }
        }

        public int LoadedPlayersCount
        {
            get
            {
                int count = 0;
                for (int i = 0; i < _roomSlots.Count; i++)
                {
                    if (_roomSlots[i].IsLoaded) count++;
                }
                return count;
            }
        }

        public bool AllPlayersReady =>
            _roomSlots.Count >= 1 && ReadyPlayersCount == _roomSlots.Count;

        public bool IsPveRoomCountValid =>
            _currentGameMode != GameMode.PvE || (_roomSlots.Count >= 1 && _roomSlots.Count <= 8);

        public bool LocalPlayerIsReady
        {
            get
            {
                ulong localId = NetworkManager.Singleton != null ? NetworkManager.Singleton.LocalClientId : 0;
                for (int i = 0; i < _roomSlots.Count; i++)
                {
                    if (_roomSlots[i].ClientId == localId) return _roomSlots[i].IsReady;
                }
                return false;
            }
        }

        public bool LocalPlayerIsLoaded
        {
            get
            {
                ulong localId = NetworkManager.Singleton != null ? NetworkManager.Singleton.LocalClientId : 0;
                for (int i = 0; i < _roomSlots.Count; i++)
                {
                    if (_roomSlots[i].ClientId == localId) return _roomSlots[i].IsLoaded;
                }
                return false;
            }
        }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
        private static void AutoInitialize()
        {
            if (Instance == null && FindAnyObjectByType<NetworkMatchManager>() == null)
            {
                var go = new GameObject("NetworkMatchManager");
                go.AddComponent<NetworkMatchManager>();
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
            DontDestroyOnLoad(gameObject);

            _currentGameMode = _defaultGameMode;
            _isCombatActive = true;
            _currentMatchState = MatchState.CombatActive;
            _currentPreMatchPhase = PreMatchPhase.None;
        }

        private void Start()
        {
            RegisterNetworkCallbacks();
        }

        private void Update()
        {
            if (!_handlersRegistered && NetworkManager.Singleton != null && NetworkManager.Singleton.CustomMessagingManager != null)
            {
                RegisterCustomMessageHandlers();
            }

            if (_currentPreMatchPhase != PreMatchPhase.SynchronizedLoading)
            {
                return;
            }

            var net = NetworkManager.Singleton;
            if (net == null || !net.IsListening)
            {
                return;
            }

            // Local load-readiness report once scene & local spawned player are initialized
            if (!_localLoadAckSent && Time.realtimeSinceStartup - _loadingEnteredRealtime >= 0.45f)
            {
                if (IsLocalPlayerReadyToLaunch(net))
                {
                    _localLoadAckSent = true;
                    if (net.IsServer)
                    {
                        MarkSlotLoadedAuthoritative(net.LocalClientId);
                    }
                    else
                    {
                        SendLoadAckToServer();
                    }
                }
            }

            // Server checks whether all connected players finished loading + minimum barrier settle elapsed
            if (net.IsServer && Time.realtimeSinceStartup - _loadingEnteredRealtime >= MinSynchronizedLoadSeconds)
            {
                EvaluateSynchronizedLoadBarrierAuthoritative();
            }
        }

        private void OnDestroy()
        {
            UnregisterNetworkCallbacks();
            if (Instance == this)
            {
                Instance = null;
            }
        }

        #region NGO Callbacks & CustomMessaging Setup
        private void RegisterNetworkCallbacks()
        {
            var net = NetworkManager.Singleton;
            if (net != null)
            {
                net.OnServerStarted += HandleServerStarted;
                net.OnServerStopped += HandleServerStopped;
                net.OnClientConnectedCallback += HandleClientConnected;
                net.OnClientDisconnectCallback += HandleClientDisconnected;
            }
        }

        private void UnregisterNetworkCallbacks()
        {
            var net = NetworkManager.Singleton;
            if (net != null)
            {
                net.OnServerStarted -= HandleServerStarted;
                net.OnServerStopped -= HandleServerStopped;
                net.OnClientConnectedCallback -= HandleClientConnected;
                net.OnClientDisconnectCallback -= HandleClientDisconnected;

                if (net.CustomMessagingManager != null && _handlersRegistered)
                {
                    net.CustomMessagingManager.UnregisterNamedMessageHandler(MatchSyncMessageName);
                    net.CustomMessagingManager.UnregisterNamedMessageHandler(RoomSyncMessageName);
                    net.CustomMessagingManager.UnregisterNamedMessageHandler(RoomReadyReqMessageName);
                    net.CustomMessagingManager.UnregisterNamedMessageHandler(RoomLoadAckMessageName);
                    net.CustomMessagingManager.UnregisterNamedMessageHandler(MatchLaunchMessageName);
                    net.CustomMessagingManager.UnregisterNamedMessageHandler(ClientIdentityMessageName);
                }
            }
            _handlersRegistered = false;
        }

        private void HandleServerStarted()
        {
            _playerTeams.Clear();
            _roomSlots.Clear();
            _handlersRegistered = false;
            RegisterCustomMessageHandlers();

            if (_armedPreMatchLobbyForHost)
            {
                _armedPreMatchLobbyForHost = false;
                _roomName = _armedRoomName;
                _roomMaxPlayers = Mathf.Clamp(_armedMaxPlayers, 2, 8);
                _currentGameMode = _armedGameMode;
                _defaultGameMode = _armedGameMode;
                _roomEndpointInfo = _armedEndpointInfo;
                _roomWeatherMode = _armedWeatherMode;
                HeatwaveHazardManager.SetRequestedWeatherMode(_roomWeatherMode);
                SetPreMatchPhaseLocal(PreMatchPhase.WaitingInRoom);

                var connHandler = NetworkManager.Singleton != null
                    ? NetworkManager.Singleton.GetComponent<NetworkConnectionHandler>()
                    : null;
                if (connHandler != null)
                {
                    connHandler.IsMatchInProgress = false;
                }
                LANRoomDiscovery.Instance?.UpdateMatchInProgress(false);
            }
            else
            {
                SetPreMatchPhaseLocal(PreMatchPhase.None);
            }

            // Register host player (ClientId 0)
            RegisterPlayer(NetworkManager.Singleton.LocalClientId);
            EvaluateMatchState();
            BroadcastMatchSync();
            BroadcastRoomSync();
        }

        public void ResetPreMatchStateOnDisconnect()
        {
            _armedPreMatchLobbyForHost = false;
            _roomSlots.Clear();
            _localLoadAckSent = false;
            SetPreMatchPhaseLocal(PreMatchPhase.None);
            OnRoomStateChanged?.Invoke();
        }

        private void HandleServerStopped(bool wasHost)
        {
            _playerTeams.Clear();
            _roomSlots.Clear();
            _teamAlphaCount = 0;
            _teamBravoCount = 0;
            _currentGameMode = _defaultGameMode;
            _currentMatchState = MatchState.CombatActive;
            _isCombatActive = true;
            _localPlayerTeam = -1;
            _localLoadAckSent = false;
            _handlersRegistered = false;

            if (!_armedPreMatchLobbyForHost)
            {
                SetPreMatchPhaseLocal(PreMatchPhase.None);
            }
            OnMatchStateChanged?.Invoke(_currentGameMode, _currentMatchState);
            OnRoomStateChanged?.Invoke();
        }

        private void HandleClientConnected(ulong clientId)
        {
            RegisterCustomMessageHandlers();

            var net = NetworkManager.Singleton;
            if (net == null) return;

            if (net.IsServer)
            {
                if (_currentPreMatchPhase != PreMatchPhase.None && !HasRoomSlot(clientId))
                {
                    AddOrUpdateRoomSlot(clientId, GetPlayerTeam(clientId));
                }

                // Sync latest match + room state to all connected peers
                SendMatchSyncToClient(clientId);
                BroadcastRoomSync();
            }
            else if (clientId == net.LocalClientId)
            {
                SendLocalClientIdentityToServer();
            }
        }

        private void HandleClientDisconnected(ulong clientId)
        {
            var net = NetworkManager.Singleton;
            if (net != null && clientId == net.LocalClientId && !net.IsServer)
            {
                _roomSlots.Clear();
                _localLoadAckSent = false;
                _handlersRegistered = false;
                SetPreMatchPhaseLocal(PreMatchPhase.None);
                OnRoomStateChanged?.Invoke();
                return;
            }

            if (net != null && net.IsServer)
            {
                RemoveRoomSlot(clientId);
                UnregisterPlayer(clientId);
                BroadcastRoomSync();

                if (_currentPreMatchPhase == PreMatchPhase.SynchronizedLoading &&
                    Time.realtimeSinceStartup - _loadingEnteredRealtime >= MinSynchronizedLoadSeconds)
                {
                    EvaluateSynchronizedLoadBarrierAuthoritative();
                }
            }
        }

        private void RegisterCustomMessageHandlers()
        {
            var net = NetworkManager.Singleton;
            if (net != null && net.CustomMessagingManager != null && !_handlersRegistered)
            {
                net.CustomMessagingManager.RegisterNamedMessageHandler(MatchSyncMessageName, OnMatchSyncReceived);
                net.CustomMessagingManager.RegisterNamedMessageHandler(RoomSyncMessageName, OnRoomSyncReceived);
                net.CustomMessagingManager.RegisterNamedMessageHandler(RoomReadyReqMessageName, OnRoomReadyReqReceived);
                net.CustomMessagingManager.RegisterNamedMessageHandler(RoomLoadAckMessageName, OnRoomLoadAckReceived);
                net.CustomMessagingManager.RegisterNamedMessageHandler(MatchLaunchMessageName, OnMatchLaunchReceived);
                net.CustomMessagingManager.RegisterNamedMessageHandler(ClientIdentityMessageName, OnClientIdentityReceived);
                _handlersRegistered = true;
            }
        }
        #endregion

        #region Pre-Match Waiting Room & Synchronized Load API
        /// <summary>
        /// Configures the next hosted session (LAN or Unity Relay) to enter the fair
        /// Pre-Match Waiting Room instead of dropping the Host into early active gameplay.
        /// </summary>
        public void ArmPreMatchLobbyForNextHost(
            string roomName,
            int maxPlayers,
            GameMode mode,
            string endpointInfo,
            WeatherAnomalyMode weatherMode = WeatherAnomalyMode.SolarDrought)
        {
            if (mode == GameMode.PvE)
            {
                weatherMode = WeatherAnomalyMode.MonsoonDeluge;
                maxPlayers = 8;
            }
            _armedPreMatchLobbyForHost = true;
            _armedRoomName = string.IsNullOrWhiteSpace(roomName) ? "Scorched Match #1" : roomName.Trim();
            _armedMaxPlayers = mode == GameMode.PvE ? 8 : Mathf.Clamp(maxPlayers, 2, 8);
            _armedGameMode = mode;
            _armedEndpointInfo = endpointInfo ?? string.Empty;
            _armedWeatherMode = weatherMode;

            _roomName = _armedRoomName;
            _roomMaxPlayers = _armedMaxPlayers;
            _currentGameMode = _armedGameMode;
            _defaultGameMode = _armedGameMode;
            _roomEndpointInfo = _armedEndpointInfo;
            _roomWeatherMode = _armedWeatherMode;
            HeatwaveHazardManager.SetRequestedWeatherMode(weatherMode);
            SetPreMatchPhaseLocal(PreMatchPhase.WaitingInRoom);
        }

        public void SetRoomEndpointInfo(string endpointInfo)
        {
            _roomEndpointInfo = endpointInfo ?? string.Empty;
            var net = NetworkManager.Singleton;
            if (net != null && net.IsServer)
            {
                BroadcastRoomSync();
            }
            OnRoomStateChanged?.Invoke();
        }

        public void ToggleLocalReady()
        {
            SetLocalReady(!LocalPlayerIsReady);
        }

        public void SetLocalReady(bool ready)
        {
            if (_currentPreMatchPhase != PreMatchPhase.WaitingInRoom) return;

            var net = NetworkManager.Singleton;
            if (net == null || !net.IsListening) return;

            if (net.IsServer)
            {
                SetSlotReadyAuthoritative(net.LocalClientId, ready);
            }
            else if (net.CustomMessagingManager != null)
            {
                using (var writer = new FastBufferWriter(FastBufferWriter.GetWriteSize<bool>(), Allocator.Temp))
                {
                    writer.WriteValueSafe(ready);
                    net.CustomMessagingManager.SendNamedMessage(RoomReadyReqMessageName, NetworkManager.ServerClientId, writer);
                }
            }
        }

        /// <summary>
        /// Host-only trigger when every connected survivor is Ready.
        /// Locks room entry, transitions all clients simultaneously to the Loading Screen,
        /// and waits for 100% load completion ACKs before starting the game clock.
        /// </summary>
        public bool RequestStartMatchAsHost()
        {
            var net = NetworkManager.Singleton;
            if (net == null || !net.IsServer) return false;
            if (_currentPreMatchPhase != PreMatchPhase.WaitingInRoom) return false;
            if (!AllPlayersReady) return false;
            if (_currentGameMode == GameMode.PvE && !IsPveRoomCountValid)
            {
                Debug.LogWarning($"[MatchManager] PVE Co-op launch blocked: requires 1–8 survivors, currently {_roomSlots.Count}.");
                return false;
            }

            var connHandler = net.GetComponent<NetworkConnectionHandler>();
            if (connHandler != null)
            {
                connHandler.IsMatchInProgress = true;
            }
            LANRoomDiscovery.Instance?.UpdateMatchInProgress(true);
            Scorched.Backend.ScorchedRoomDirectory.Instance?.UpdatePublishedRoomState(net.ConnectedClientsIds.Count, true);

            for (int i = 0; i < _roomSlots.Count; i++)
            {
                var slot = _roomSlots[i];
                slot.IsLoaded = false;
                _roomSlots[i] = slot;
            }

            _localLoadAckSent = false;
            _loadingEnteredRealtime = Time.realtimeSinceStartup;
            SetPreMatchPhaseLocal(PreMatchPhase.SynchronizedLoading);
            BroadcastRoomSync();

            string targetScene = ScorchedMatchSettings.GetCombatSceneNameForMode(_currentGameMode);
            if (!string.Equals(SceneManager.GetActiveScene().name, targetScene, StringComparison.OrdinalIgnoreCase))
            {
                if (net.SceneManager != null)
                {
                    net.SceneManager.LoadScene(targetScene, LoadSceneMode.Single);
                }
                else
                {
                    SceneManager.LoadScene(targetScene, LoadSceneMode.Single);
                }
            }

            Debug.Log($"[MatchManager] Host initiated synchronized match launch for {_roomSlots.Count} survivor(s). Waiting for all clients to finish loading...");
            return true;
        }

        private void SetSlotReadyAuthoritative(ulong clientId, bool ready)
        {
            if (_currentPreMatchPhase != PreMatchPhase.WaitingInRoom) return;

            bool changed = false;
            for (int i = 0; i < _roomSlots.Count; i++)
            {
                if (_roomSlots[i].ClientId == clientId)
                {
                    if (_roomSlots[i].IsReady != ready)
                    {
                        var slot = _roomSlots[i];
                        slot.IsReady = ready;
                        _roomSlots[i] = slot;
                        changed = true;
                    }
                    break;
                }
            }

            if (changed)
            {
                BroadcastRoomSync();
            }
        }

        private void MarkSlotLoadedAuthoritative(ulong clientId)
        {
            if (_currentPreMatchPhase != PreMatchPhase.SynchronizedLoading) return;

            bool changed = false;
            for (int i = 0; i < _roomSlots.Count; i++)
            {
                if (_roomSlots[i].ClientId == clientId)
                {
                    if (!_roomSlots[i].IsLoaded)
                    {
                        var slot = _roomSlots[i];
                        slot.IsLoaded = true;
                        _roomSlots[i] = slot;
                        changed = true;
                    }
                    break;
                }
            }

            if (changed)
            {
                BroadcastRoomSync();
            }

            if (Time.realtimeSinceStartup - _loadingEnteredRealtime >= MinSynchronizedLoadSeconds)
            {
                EvaluateSynchronizedLoadBarrierAuthoritative();
            }
        }

        private void EvaluateSynchronizedLoadBarrierAuthoritative()
        {
            var net = NetworkManager.Singleton;
            if (net == null || !net.IsServer) return;
            if (_currentPreMatchPhase != PreMatchPhase.SynchronizedLoading) return;

            var connected = net.ConnectedClientsIds;
            if (connected == null || connected.Count == 0) return;

            for (int c = 0; c < connected.Count; c++)
            {
                ulong cid = connected[c];
                bool slotLoaded = false;
                for (int i = 0; i < _roomSlots.Count; i++)
                {
                    if (_roomSlots[i].ClientId == cid && _roomSlots[i].IsLoaded)
                    {
                        slotLoaded = true;
                        break;
                    }
                }
                if (!slotLoaded)
                {
                    return; // Still waiting for at least one client to finish loading
                }
            }

            ExecuteSynchronizedMatchLaunchAuthoritative();
        }

        private void ExecuteSynchronizedMatchLaunchAuthoritative()
        {
            var net = NetworkManager.Singleton;
            if (net == null || !net.IsServer) return;

            // Reset tactical spawns against the newly loaded combat scene geometry before positioning all players
            TacticalSpawnManager.Instance?.ResetSpawns();

            // Reset survival, player vitals, extraction & supply drop clocks so second 0 starts equally for ALL players
            HeatwaveHazardManager.SetRequestedWeatherMode(_roomWeatherMode);
            HeatwaveHazardManager.Instance?.ResetMatchStateAuthoritative();
            PlayerHealthController.ResetAllPlayersForNewMatchAuthoritative();
            FactionManager.Instance?.ResetLedgerAuthoritative();
            ContainerSpawnManager.Instance?.ResetSupplyDropTimerAuthoritative();

            SnapLocalPlayerToAssignedSpawn();

            SetPreMatchPhaseLocal(PreMatchPhase.MatchActive);
            EvaluateMatchState();
            Scorched.Survival.ScorchedMatchModifierManager.EnsureInstance()
                ?.RollAndBroadcastMatchModifierAuthoritative(_currentGameMode == GameMode.PvE);
            BroadcastMatchSync();
            BroadcastRoomSync();
            BroadcastMatchLaunch();

            OnMatchLaunched?.Invoke();
            Debug.Log($"[MatchManager] All {_roomSlots.Count} survivor(s) loaded! Synchronized match start triggered.");
        }

        private static bool IsLocalPlayerReadyToLaunch(NetworkManager net)
        {
            if (net == null || !net.IsListening) return false;
            var scene = SceneManager.GetActiveScene();
            if (!scene.IsValid() || !scene.isLoaded || scene.name == "MainMenu") return false;

            if (net.LocalClient != null && net.LocalClient.PlayerObject != null)
            {
                return true;
            }

            var movements = FindObjectsByType<PlayerMovement>();
            for (int i = 0; i < movements.Length; i++)
            {
                var m = movements[i];
                if (m != null && (!m.IsSpawned || m.IsOwner))
                {
                    return true;
                }
            }
            return false;
        }

        private void SnapLocalPlayerToAssignedSpawn()
        {
            var net = NetworkManager.Singleton;
            ulong localClientId = net != null ? net.LocalClientId : 0;
            if (TacticalSpawnManager.Instance == null ||
                !TacticalSpawnManager.Instance.TryGetAssignedSpawn(localClientId, out Vector3 spawnPos, out Quaternion spawnRot))
            {
                return;
            }

            var movements = FindObjectsByType<PlayerMovement>();
            for (int i = 0; i < movements.Length; i++)
            {
                var m = movements[i];
                if (m == null) continue;
                if (m.IsSpawned && !m.IsOwner) continue;

                var cc = m.GetComponent<CharacterController>();
                if (cc != null) cc.enabled = false;
                m.transform.SetPositionAndRotation(spawnPos, spawnRot);
                if (cc != null) cc.enabled = true;
            }
        }

        private void SetPreMatchPhaseLocal(PreMatchPhase phase)
        {
            if (_currentPreMatchPhase == phase) return;
            _currentPreMatchPhase = phase;
            if (phase == PreMatchPhase.SynchronizedLoading)
            {
                _loadingEnteredRealtime = Time.realtimeSinceStartup;
                _localLoadAckSent = false;
            }
            OnPreMatchPhaseChanged?.Invoke(phase);
        }

        private bool HasRoomSlot(ulong clientId)
        {
            for (int i = 0; i < _roomSlots.Count; i++)
            {
                if (_roomSlots[i].ClientId == clientId) return true;
            }
            return false;
        }

        private void AddOrUpdateRoomSlot(ulong clientId, int team)
        {
            bool isHost = clientId == NetworkManager.ServerClientId;
            string customCallsign = null;
            var net = NetworkManager.Singleton;
            if (net != null && clientId == net.LocalClientId)
            {
                var fb = Scorched.Backend.ScorchedFirebaseManager.Instance;
                if (fb != null && fb.CurrentProfile != null && !string.IsNullOrWhiteSpace(fb.CurrentProfile.displayName))
                {
                    customCallsign = fb.CurrentProfile.displayName.Trim();
                }
            }
            string callsign = !string.IsNullOrWhiteSpace(customCallsign)
                ? (isHost ? $"{customCallsign} [HOST]" : customCallsign)
                : (isHost ? "SURVIVOR 1 [HOST]" : $"SURVIVOR {clientId + 1}");

            for (int i = 0; i < _roomSlots.Count; i++)
            {
                if (_roomSlots[i].ClientId == clientId)
                {
                    var existing = _roomSlots[i];
                    existing.Team = team;
                    existing.IsHost = isHost;
                    if (!string.IsNullOrWhiteSpace(customCallsign))
                    {
                        existing.DisplayName = callsign;
                    }
                    else if (string.IsNullOrEmpty(existing.DisplayName))
                    {
                        existing.DisplayName = callsign;
                    }
                    _roomSlots[i] = existing;
                    return;
                }
            }

            _roomSlots.Add(new RoomPlayerSlot
            {
                ClientId = clientId,
                DisplayName = callsign,
                Team = team,
                IsHost = isHost,
                IsReady = false,
                IsLoaded = false
            });
        }

        public void SetSlotIdentityAuthoritative(ulong clientId, string displayName)
        {
            var net = NetworkManager.Singleton;
            if (net == null || !net.IsServer) return;
            if (string.IsNullOrWhiteSpace(displayName)) return;

            bool isHost = clientId == NetworkManager.ServerClientId;
            string clean = Scorched.Backend.ScorchedFirebaseManager.SanitizeCallsign(displayName);
            if (string.IsNullOrWhiteSpace(clean)) return;

            string formatted = isHost ? $"{clean} [HOST]" : clean;
            bool changed = false;

            for (int i = 0; i < _roomSlots.Count; i++)
            {
                if (_roomSlots[i].ClientId == clientId)
                {
                    var slot = _roomSlots[i];
                    if (!string.Equals(slot.DisplayName, formatted, StringComparison.Ordinal))
                    {
                        slot.DisplayName = formatted;
                        _roomSlots[i] = slot;
                        changed = true;
                    }
                    break;
                }
            }

            if (changed)
            {
                BroadcastRoomSync();
            }
        }

        public void SendLocalClientIdentityToServer()
        {
            var net = NetworkManager.Singleton;
            if (net == null || !net.IsListening || net.IsServer || net.CustomMessagingManager == null) return;

            string preferred = Scorched.Backend.PlayerCloudIdentitySync.ResolveLocalPreferredCallsign();
            if (string.IsNullOrWhiteSpace(preferred)) return;

            using (var writer = new FastBufferWriter(256, Allocator.Temp))
            {
                writer.WriteValueSafe(preferred);
                net.CustomMessagingManager.SendNamedMessage(ClientIdentityMessageName, NetworkManager.ServerClientId, writer);
            }
        }

        private void RemoveRoomSlot(ulong clientId)
        {
            for (int i = _roomSlots.Count - 1; i >= 0; i--)
            {
                if (_roomSlots[i].ClientId == clientId)
                {
                    _roomSlots.RemoveAt(i);
                }
            }
        }
        #endregion

        #region Incoming CustomMessage Handlers
        private void OnMatchSyncReceived(ulong senderClientId, FastBufferReader reader)
        {
            reader.ReadValueSafe(out byte modeByte);
            reader.ReadValueSafe(out byte stateByte);
            reader.ReadValueSafe(out int alphaCount);
            reader.ReadValueSafe(out int bravoCount);
            reader.ReadValueSafe(out bool combatActive);
            reader.ReadValueSafe(out int assignedTeam);

            _currentGameMode = (GameMode)modeByte;
            _currentMatchState = (MatchState)stateByte;
            _teamAlphaCount = alphaCount;
            _teamBravoCount = bravoCount;
            _isCombatActive = combatActive;
            _localPlayerTeam = assignedTeam;

            OnMatchStateChanged?.Invoke(_currentGameMode, _currentMatchState);
        }

        private void OnRoomSyncReceived(ulong senderClientId, FastBufferReader reader)
        {
            reader.ReadValueSafe(out byte phaseByte);
            reader.ReadValueSafe(out string roomName);
            reader.ReadValueSafe(out int maxPlayers);
            reader.ReadValueSafe(out byte modeByte);
            reader.ReadValueSafe(out byte weatherByte);
            reader.ReadValueSafe(out string endpointInfo);
            reader.ReadValueSafe(out int slotCount);

            _roomName = roomName;
            _roomMaxPlayers = maxPlayers;
            _currentGameMode = (GameMode)modeByte;
            _roomWeatherMode = (WeatherAnomalyMode)weatherByte;
            _roomEndpointInfo = endpointInfo;

            _roomSlots.Clear();
            int safeCount = Mathf.Clamp(slotCount, 0, 16);
            for (int i = 0; i < safeCount; i++)
            {
                reader.ReadValueSafe(out ulong cid);
                reader.ReadValueSafe(out string dname);
                reader.ReadValueSafe(out int team);
                reader.ReadValueSafe(out bool isHost);
                reader.ReadValueSafe(out bool isReady);
                reader.ReadValueSafe(out bool isLoaded);

                _roomSlots.Add(new RoomPlayerSlot
                {
                    ClientId = cid,
                    DisplayName = dname,
                    Team = team,
                    IsHost = isHost,
                    IsReady = isReady,
                    IsLoaded = isLoaded
                });
            }

            SetPreMatchPhaseLocal((PreMatchPhase)phaseByte);
            OnRoomStateChanged?.Invoke();

            var net = NetworkManager.Singleton;
            if (net != null && !net.IsServer)
            {
                ulong localCid = net.LocalClientId;
                string preferred = Scorched.Backend.PlayerCloudIdentitySync.ResolveLocalPreferredCallsign();
                if (!string.IsNullOrWhiteSpace(preferred))
                {
                    for (int i = 0; i < _roomSlots.Count; i++)
                    {
                        if (_roomSlots[i].ClientId == localCid &&
                            (_roomSlots[i].DisplayName == null || _roomSlots[i].DisplayName.StartsWith("SURVIVOR ", StringComparison.OrdinalIgnoreCase)))
                        {
                            SendLocalClientIdentityToServer();
                            break;
                        }
                    }
                }
            }
        }

        private void OnClientIdentityReceived(ulong senderClientId, FastBufferReader reader)
        {
            var net = NetworkManager.Singleton;
            if (net == null || !net.IsServer) return;

            reader.ReadValueSafe(out string clientCallsign);
            if (!string.IsNullOrWhiteSpace(clientCallsign))
            {
                SetSlotIdentityAuthoritative(senderClientId, clientCallsign);
            }
        }

        private void OnRoomReadyReqReceived(ulong senderClientId, FastBufferReader reader)
        {
            var net = NetworkManager.Singleton;
            if (net == null || !net.IsServer) return;

            reader.ReadValueSafe(out bool ready);
            SetSlotReadyAuthoritative(senderClientId, ready);
        }

        private void OnRoomLoadAckReceived(ulong senderClientId, FastBufferReader reader)
        {
            var net = NetworkManager.Singleton;
            if (net == null || !net.IsServer) return;

            MarkSlotLoadedAuthoritative(senderClientId);
        }

        private void OnMatchLaunchReceived(ulong senderClientId, FastBufferReader reader)
        {
            reader.ReadValueSafe(out byte launchFlag);
            if (reader.TryBeginRead(FastBufferWriter.GetWriteSize<byte>() + FastBufferWriter.GetWriteSize<int>() + FastBufferWriter.GetWriteSize<ushort>()))
            {
                reader.ReadValueSafe(out byte modByte);
                reader.ReadValueSafe(out int modSeed);
                reader.ReadValueSafe(out ushort modGen);
                Scorched.Survival.ScorchedMatchModifierManager.EnsureInstance()
                    ?.ReceiveEmbeddedLaunchModifierFromServer((Scorched.Survival.MatchModifierId)modByte, modSeed, modGen);
            }

            SetPreMatchPhaseLocal(PreMatchPhase.MatchActive);
            SnapLocalPlayerToAssignedSpawn();
            OnRoomStateChanged?.Invoke();
            OnMatchLaunched?.Invoke();
        }
        #endregion

        #region Server Rule Enforcement & Team Balancing
        /// <summary>
        /// Configures the game mode when the host creates the room.
        /// </summary>
        public void SetGameMode(GameMode mode)
        {
            _currentGameMode = mode;
            _defaultGameMode = mode;

            var net = NetworkManager.Singleton;
            if (net != null && net.IsServer)
            {
                EvaluateMatchState();
                BroadcastMatchSync();
                BroadcastRoomSync();
            }
            else
            {
                _isCombatActive = (mode != GameMode.TeamMatch);
                _currentMatchState = _isCombatActive ? MatchState.CombatActive : MatchState.WaitingForEqualTeams;
                OnMatchStateChanged?.Invoke(_currentGameMode, _currentMatchState);
            }

            Debug.Log($"[MatchManager] Configured Game Mode: {mode}");
        }

        /// <summary>
        /// Registers a connecting client and assigns them to a team or FFA roster.
        /// In Team Match: auto-balances between Alpha (0) and Bravo (1).
        /// In PvE: all survivors share allied team 0.
        /// In Free For All / Ranked FFA: assigns team -1.
        /// </summary>
        public int RegisterPlayer(ulong clientId)
        {
            int assignedTeam;
            if (IsFreeForAll)
            {
                assignedTeam = -1;
            }
            else if (_currentGameMode == GameMode.PvE)
            {
                assignedTeam = 0;
            }
            else
            {
                int alpha = CountTeamMembers(0);
                int bravo = CountTeamMembers(1);
                assignedTeam = (alpha <= bravo) ? 0 : 1;
            }

            _playerTeams[clientId] = assignedTeam;

            var net = NetworkManager.Singleton;
            if (net != null && clientId == net.LocalClientId)
            {
                _localPlayerTeam = assignedTeam;
            }

            if (_currentPreMatchPhase != PreMatchPhase.None)
            {
                AddOrUpdateRoomSlot(clientId, assignedTeam);
            }

            RecalculateTeamCounts();
            EvaluateMatchState();
            BroadcastMatchSync();
            BroadcastRoomSync();

            Debug.Log($"[MatchManager] Client {clientId} registered in {_currentGameMode}. Assigned Team: {(assignedTeam == 0 ? "Alpha" : assignedTeam == 1 ? "Bravo" : "FFA")}. Counts: Alpha={_teamAlphaCount}, Bravo={_teamBravoCount}.");
            return assignedTeam;
        }

        /// <summary>
        /// Unregisters a disconnecting client and updates match balance.
        /// </summary>
        public void UnregisterPlayer(ulong clientId)
        {
            if (_playerTeams.Remove(clientId))
            {
                RemoveRoomSlot(clientId);
                RecalculateTeamCounts();
                EvaluateMatchState();
                BroadcastMatchSync();
                BroadcastRoomSync();
                Debug.Log($"[MatchManager] Client {clientId} unregistered. Remaining Counts: Alpha={_teamAlphaCount}, Bravo={_teamBravoCount}.");
            }
        }

        /// <summary>
        /// Retrieves the assigned team index for a given client (0 = Alpha, 1 = Bravo, -1 = FFA).
        /// </summary>
        public int GetPlayerTeam(ulong clientId)
        {
            if (_playerTeams.TryGetValue(clientId, out int team))
            {
                return team;
            }
            return IsFreeForAll ? -1 : 0;
        }

        /// <summary>
        /// Evaluates team counts and determines whether combat is unlocked or locked.
        /// </summary>
        public void EvaluateMatchState()
        {
            var net = NetworkManager.Singleton;
            bool isServer = net != null && net.IsServer;

            int totalPlayers = _playerTeams.Count;
            if (!isServer && totalPlayers == 0)
            {
                totalPlayers = 1;
            }

            if (IsPreMatchFrozen)
            {
                _currentMatchState = MatchState.WaitingForPlayers;
                _isCombatActive = false;
                OnMatchStateChanged?.Invoke(_currentGameMode, _currentMatchState);
                return;
            }

            if (IsFreeForAll || _currentGameMode == GameMode.PvE)
            {
                _currentMatchState = totalPlayers > 0 ? MatchState.CombatActive : MatchState.WaitingForPlayers;
                _isCombatActive = totalPlayers > 0;
            }
            else
            {
                int alpha = _teamAlphaCount;
                int bravo = _teamBravoCount;

                if (alpha == 0 && bravo == 0)
                {
                    _currentMatchState = MatchState.WaitingForPlayers;
                    _isCombatActive = false;
                }
                else if (alpha == bravo && alpha > 0)
                {
                    _currentMatchState = MatchState.CombatActive;
                    _isCombatActive = true;
                }
                else
                {
                    _currentMatchState = MatchState.WaitingForEqualTeams;
                    _isCombatActive = false;
                }
            }

            Debug.Log($"[MatchManager] Match state evaluated: Mode={_currentGameMode}, State={_currentMatchState}, PreMatch={_currentPreMatchPhase}, CombatActive={_isCombatActive} (Alpha: {_teamAlphaCount}, Bravo: {_teamBravoCount}).");
            OnMatchStateChanged?.Invoke(_currentGameMode, _currentMatchState);
        }

        private void RecalculateTeamCounts()
        {
            int alpha = 0;
            int bravo = 0;
            foreach (var kvp in _playerTeams)
            {
                if (kvp.Value == 0) alpha++;
                else if (kvp.Value == 1) bravo++;
            }
            _teamAlphaCount = alpha;
            _teamBravoCount = bravo;
        }

        private int CountTeamMembers(int team)
        {
            int count = 0;
            foreach (var kvp in _playerTeams)
            {
                if (kvp.Value == team) count++;
            }
            return count;
        }

        /// <summary>
        /// Validates whether damage can be dealt between attacker and target.
        /// Blocks combat during Waiting Room / Loading / team unbalance, and enforces friendly fire immunity in Team Match.
        /// </summary>
        public bool CanDamage(ulong attackerClientId, ulong targetClientId)
        {
            if (IsPreMatchFrozen || !_isCombatActive)
            {
                return false;
            }
            if (FactionManager.Instance != null && FactionManager.Instance.IsMatchEnded)
            {
                return false;
            }

            if (_currentGameMode == GameMode.PvE)
            {
                return false;
            }

            if (IsFreeForAll)
            {
                return true;
            }

            int attackerTeam = GetPlayerTeam(attackerClientId);
            int targetTeam = GetPlayerTeam(targetClientId);
            return attackerTeam != targetTeam;
        }
        #endregion

        #region Synchronization Broadcasting
        public void BroadcastMatchSync()
        {
            var net = NetworkManager.Singleton;
            if (net == null || !net.IsServer || net.CustomMessagingManager == null)
            {
                return;
            }

            foreach (var clientId in net.ConnectedClientsIds)
            {
                SendMatchSyncToClient(clientId);
            }
        }

        public void BroadcastRoomSync()
        {
            var net = NetworkManager.Singleton;
            if (net == null || !net.IsServer || net.CustomMessagingManager == null)
            {
                OnRoomStateChanged?.Invoke();
                return;
            }

            foreach (var clientId in net.ConnectedClientsIds)
            {
                SendRoomSyncToClient(clientId);
            }
            OnRoomStateChanged?.Invoke();
        }

        private void SendMatchSyncToClient(ulong clientId)
        {
            var net = NetworkManager.Singleton;
            if (net == null || !net.IsServer || net.CustomMessagingManager == null)
            {
                return;
            }

            if (!net.ConnectedClients.ContainsKey(clientId))
            {
                return;
            }

            int clientTeam = GetPlayerTeam(clientId);

            using (var writer = new FastBufferWriter(FastBufferWriter.GetWriteSize<byte>() * 2 + FastBufferWriter.GetWriteSize<int>() * 3 + FastBufferWriter.GetWriteSize<bool>(), Allocator.Temp))
            {
                writer.WriteValueSafe((byte)_currentGameMode);
                writer.WriteValueSafe((byte)_currentMatchState);
                writer.WriteValueSafe(_teamAlphaCount);
                writer.WriteValueSafe(_teamBravoCount);
                writer.WriteValueSafe(_isCombatActive && !IsPreMatchFrozen);
                writer.WriteValueSafe(clientTeam);

                net.CustomMessagingManager.SendNamedMessage(MatchSyncMessageName, clientId, writer);
            }
        }

        private void SendRoomSyncToClient(ulong clientId)
        {
            var net = NetworkManager.Singleton;
            if (net == null || !net.IsServer || net.CustomMessagingManager == null)
            {
                return;
            }

            if (!net.ConnectedClients.ContainsKey(clientId))
            {
                return;
            }

            using (var writer = new FastBufferWriter(1024, Allocator.Temp, 4096))
            {
                writer.WriteValueSafe((byte)_currentPreMatchPhase);
                writer.WriteValueSafe(_roomName ?? string.Empty);
                writer.WriteValueSafe(_roomMaxPlayers);
                writer.WriteValueSafe((byte)_currentGameMode);
                writer.WriteValueSafe((byte)_roomWeatherMode);
                writer.WriteValueSafe(_roomEndpointInfo ?? string.Empty);

                int count = _roomSlots.Count;
                writer.WriteValueSafe(count);
                for (int i = 0; i < count; i++)
                {
                    var slot = _roomSlots[i];
                    writer.WriteValueSafe(slot.ClientId);
                    writer.WriteValueSafe(slot.DisplayName ?? $"SURVIVOR {slot.ClientId + 1}");
                    writer.WriteValueSafe(slot.Team);
                    writer.WriteValueSafe(slot.IsHost);
                    writer.WriteValueSafe(slot.IsReady);
                    writer.WriteValueSafe(slot.IsLoaded);
                }

                net.CustomMessagingManager.SendNamedMessage(RoomSyncMessageName, clientId, writer);
            }
        }

        private void SendLoadAckToServer()
        {
            var net = NetworkManager.Singleton;
            if (net == null || !net.IsListening || net.CustomMessagingManager == null)
            {
                return;
            }

            using (var writer = new FastBufferWriter(FastBufferWriter.GetWriteSize<byte>(), Allocator.Temp))
            {
                writer.WriteValueSafe((byte)1);
                net.CustomMessagingManager.SendNamedMessage(RoomLoadAckMessageName, NetworkManager.ServerClientId, writer);
            }
        }

        private void BroadcastMatchLaunch()
        {
            var net = NetworkManager.Singleton;
            if (net == null || !net.IsServer || net.CustomMessagingManager == null)
            {
                return;
            }

            var modMgr = Scorched.Survival.ScorchedMatchModifierManager.Instance;
            byte modByte = modMgr != null ? (byte)modMgr.ActiveModifier : (byte)0;
            int modSeed = modMgr != null ? modMgr.DistrictScrambleSeed : 1;
            ushort modGen = modMgr != null ? modMgr.RollGenerationId : (ushort)0;

            foreach (var clientId in net.ConnectedClientsIds)
            {
                using (var writer = new FastBufferWriter(32, Allocator.Temp))
                {
                    writer.WriteValueSafe((byte)1);
                    writer.WriteValueSafe(modByte);
                    writer.WriteValueSafe(modSeed);
                    writer.WriteValueSafe(modGen);
                    net.CustomMessagingManager.SendNamedMessage(MatchLaunchMessageName, clientId, writer, NetworkDelivery.ReliableSequenced);
                }
            }
        }
        #endregion
    }
}
