using System;
using System.Collections;
using System.Collections.Generic;
using System.Text;
using System.Threading.Tasks;
using Unity.Netcode;
using UnityEngine;
using UnityEngine.Networking;
using Scorched.Combat;
using Scorched.Networking;
using Scorched.Survival;

namespace Scorched.Backend
{
    /// <summary>
    /// Serializable schema for rooms published to Firebase Realtime Database at:
    /// {DatabaseUrl}/activeRooms/{roomId}.json
    /// Enables worldwide 1-click joining for Online Relay rooms alongside Local LAN rooms.
    /// </summary>
    [Serializable]
    public class PublishedRoomEntry
    {
        public string roomId;
        public string roomName;          // e.g. "Scorched Match #1"
        public string hostCallsign;      // Host's custom display name
        public string engagementMode;    // "FFA" or "4v4 TEAM"
        public string weatherProtocol;   // "SOLAR DROUGHT", "MONSOON DELUGE", etc.
        public int currentPlayers;       // Updated live as players join/leave
        public int maxPlayers;           // 2, 4, 6, or 8
        public bool isOnlineRelay;       // TRUE = Online Relay, FALSE = Local LAN
        public string relayJoinCode;     // The 6-character Unity Relay Join Code!
        public string lanEndpoint;       // IP:Port for LAN fallback
        public bool isMatchInProgress;   // True once deployment countdown completes
        public long lastHeartbeatUtc;    // Unix timestamp in seconds

        public bool IsFull => currentPlayers >= maxPlayers;
    }

    /// <summary>
    /// Live Cloud Room Registry & Heartbeat Manager for SCORCHED.
    /// - Publishes active Online Relay (and LAN) rooms to Firebase Realtime Database (/activeRooms/{roomId}.json).
    /// - Maintains an 8-second host heartbeat and auto-deletes the room entry on disconnect/quit.
    /// - Polls /activeRooms.json every 3.5 seconds while the Tactical Operations Browser is open,
    ///   filters stale rooms (>35s without heartbeat), and merges them with local UDP 47777 LAN discovery.
    /// </summary>
    [DisallowMultipleComponent]
    public class ScorchedRoomDirectory : MonoBehaviour
    {
        public static ScorchedRoomDirectory Instance { get; private set; }

        private const float HostHeartbeatIntervalSeconds = 3.0f;
        private const float BrowserPollIntervalSeconds = 2.5f;
        private const long StaleRoomTimeoutSeconds = 25L;
        private const string FallbackDatabaseUrl = "https://scorched-survival-online-2026-default-rtdb.firebaseio.com";

        private PublishedRoomEntry _activePublishedRoom;
        private bool _isPublishing;
        private Coroutine _heartbeatCoroutine;

        private bool _isPollingBrowser;
        private Coroutine _pollCoroutine;
        private bool _pollRequestInFlight;

        private readonly List<PublishedRoomEntry> _cloudRooms = new List<PublishedRoomEntry>();
        private readonly List<DiscoveredRoom> _cachedLanRooms = new List<DiscoveredRoom>();
        private readonly List<PublishedRoomEntry> _combinedRooms = new List<PublishedRoomEntry>();

        public IReadOnlyList<PublishedRoomEntry> CombinedRooms => _combinedRooms;
        public bool IsPolling => _isPollingBrowser;
        public bool IsPublishing => _isPublishing;
        public PublishedRoomEntry ActivePublishedRoom => _activePublishedRoom;

        public event Action<IReadOnlyList<PublishedRoomEntry>> OnCombinedRoomsChanged;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
        public static ScorchedRoomDirectory EnsureInstance()
        {
            if (Instance != null) return Instance;
            var existing = FindAnyObjectByType<ScorchedRoomDirectory>();
            if (existing != null)
            {
                Instance = existing;
                return Instance;
            }

            var go = new GameObject("ScorchedRoomDirectory");
            Instance = go.AddComponent<ScorchedRoomDirectory>();
            if (Application.isPlaying)
            {
                DontDestroyOnLoad(go);
            }
            return Instance;
        }

        private void Awake()
        {
            if (Instance != null && Instance != this)
            {
                if (Application.isPlaying) Destroy(gameObject);
                else DestroyImmediate(gameObject);
                return;
            }
            Instance = this;
            if (Application.isPlaying)
            {
                DontDestroyOnLoad(gameObject);
            }
        }

        private void Start()
        {
            if (LANRoomDiscovery.Instance != null)
            {
                LANRoomDiscovery.Instance.OnRoomListChanged -= HandleLanRoomsUpdated;
                LANRoomDiscovery.Instance.OnRoomListChanged += HandleLanRoomsUpdated;
            }
        }

        private void OnDestroy()
        {
            if (LANRoomDiscovery.Instance != null)
            {
                LANRoomDiscovery.Instance.OnRoomListChanged -= HandleLanRoomsUpdated;
            }
            if (Instance == this) Instance = null;
        }

        private void OnApplicationQuit()
        {
            if (_isPublishing && _activePublishedRoom != null && !string.IsNullOrEmpty(_activePublishedRoom.roomId))
            {
                // Fire synchronous/immediate cleanup attempt on quit
                string url = $"{GetDatabaseBaseUrl()}/activeRooms/{_activePublishedRoom.roomId}.json";
                var req = UnityWebRequest.Delete(url);
                req.SendWebRequest();
            }
        }

        private static string GetDatabaseBaseUrl()
        {
            var fb = ScorchedFirebaseManager.Instance;
            if (fb != null && !string.IsNullOrWhiteSpace(fb.FirebaseDatabaseUrl))
            {
                return fb.FirebaseDatabaseUrl.TrimEnd('/');
            }
            return FallbackDatabaseUrl;
        }

        private static string ResolveHostCallsign()
        {
            var fb = ScorchedFirebaseManager.Instance;
            if (fb != null && fb.CurrentProfile != null && !string.IsNullOrWhiteSpace(fb.CurrentProfile.displayName))
            {
                return ScorchedFirebaseManager.SanitizeCallsign(fb.CurrentProfile.displayName);
            }
            return "OPERATIVE";
        }

        #region Host Room Publishing & Heartbeat
        public PublishedRoomEntry BuildPublishedEntry(
            string roomName,
            GameMode gameMode,
            WeatherAnomalyMode weatherMode,
            int maxPlayers,
            bool isOnlineRelay,
            string relayJoinCode,
            string lanEndpoint,
            int currentPlayers = 1)
        {
            string cleanRoomName = string.IsNullOrWhiteSpace(roomName) ? "Scorched Match #1" : roomName.Trim();
            string cleanJoinCode = string.IsNullOrWhiteSpace(relayJoinCode) ? "" : relayJoinCode.Trim().ToUpperInvariant();
            string cleanLan = string.IsNullOrWhiteSpace(lanEndpoint) ? "127.0.0.1:7777" : lanEndpoint.Trim();

            string uniqueKeySource = isOnlineRelay && !string.IsNullOrEmpty(cleanJoinCode)
                ? $"relay_{cleanJoinCode}"
                : $"lan_{SystemInfo.deviceUniqueIdentifier}_{cleanLan}";
            string roomId = SanitizeKey(uniqueKeySource);

            return new PublishedRoomEntry
            {
                roomId = roomId,
                roomName = cleanRoomName,
                hostCallsign = ResolveHostCallsign(),
                engagementMode = FormatEngagementMode(gameMode),
                weatherProtocol = gameMode == GameMode.PvE ? "STORMY NIGHT (PVE MAP)" : FormatWeatherProtocol(weatherMode),
                currentPlayers = Mathf.Clamp(currentPlayers, 1, Mathf.Max(2, maxPlayers)),
                maxPlayers = Mathf.Clamp(maxPlayers, 2, 8),
                isOnlineRelay = isOnlineRelay,
                relayJoinCode = cleanJoinCode,
                lanEndpoint = cleanLan,
                isMatchInProgress = false,
                lastHeartbeatUtc = DateTimeOffset.UtcNow.ToUnixTimeSeconds()
            };
        }

        public async Task<bool> StartPublishingRoomAsync(
            string roomName,
            GameMode gameMode,
            WeatherAnomalyMode weatherMode,
            int maxPlayers,
            bool isOnlineRelay,
            string relayJoinCode,
            string lanEndpoint,
            int currentPlayers = 1)
        {
            StopPublishingRoom();

            _activePublishedRoom = BuildPublishedEntry(
                roomName,
                gameMode,
                weatherMode,
                maxPlayers,
                isOnlineRelay,
                relayJoinCode,
                lanEndpoint,
                currentPlayers);

            bool ok = await PutRoomEntryWithRetriesAsync(_activePublishedRoom, 3);
            _isPublishing = true;
            _heartbeatCoroutine = StartCoroutine(HostHeartbeatLoopCoroutine());
            Debug.Log($"[ScorchedRoomDirectory] Published room '{_activePublishedRoom.roomName}' (ID={_activePublishedRoom.roomId}, Relay={isOnlineRelay}, Code={_activePublishedRoom.relayJoinCode}, LAN={_activePublishedRoom.lanEndpoint}, HttpOk={ok}) to Firebase.");
            return ok;
        }

        public void StartPublishingRoom(
            string roomName,
            GameMode gameMode,
            WeatherAnomalyMode weatherMode,
            int maxPlayers,
            bool isOnlineRelay,
            string relayJoinCode,
            string lanEndpoint,
            int currentPlayers = 1)
        {
            StopPublishingRoom();

            _activePublishedRoom = BuildPublishedEntry(
                roomName,
                gameMode,
                weatherMode,
                maxPlayers,
                isOnlineRelay,
                relayJoinCode,
                lanEndpoint,
                currentPlayers);

            _isPublishing = true;
            _heartbeatCoroutine = StartCoroutine(HostHeartbeatLoopCoroutine());
            Debug.Log($"[ScorchedRoomDirectory] Publishing room '{_activePublishedRoom.roomName}' (ID={_activePublishedRoom.roomId}, Relay={isOnlineRelay}, Code={_activePublishedRoom.relayJoinCode}, LAN={_activePublishedRoom.lanEndpoint}) to Firebase.");
        }

        public void UpdatePublishedRoomState(int currentPlayers, bool isMatchInProgress)
        {
            if (!_isPublishing || _activePublishedRoom == null) return;
            _activePublishedRoom.currentPlayers = Mathf.Clamp(currentPlayers, 1, _activePublishedRoom.maxPlayers);
            _activePublishedRoom.isMatchInProgress = isMatchInProgress;
            _activePublishedRoom.hostCallsign = ResolveHostCallsign();
            _activePublishedRoom.lastHeartbeatUtc = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
            LANRoomDiscovery.Instance?.UpdatePlayerCount(_activePublishedRoom.currentPlayers);
            LANRoomDiscovery.Instance?.UpdateMatchInProgress(isMatchInProgress);
            StartCoroutine(PutRoomEntryCoroutine(_activePublishedRoom));
        }

        public void StopPublishingRoom()
        {
            if (_heartbeatCoroutine != null)
            {
                StopCoroutine(_heartbeatCoroutine);
                _heartbeatCoroutine = null;
            }

            if (_isPublishing && _activePublishedRoom != null && !string.IsNullOrEmpty(_activePublishedRoom.roomId))
            {
                string idToRemove = _activePublishedRoom.roomId;
                _isPublishing = false;
                _activePublishedRoom = null;
                StartCoroutine(DeleteRoomEntryCoroutine(idToRemove));
            }
            else
            {
                _isPublishing = false;
                _activePublishedRoom = null;
            }
        }

        private IEnumerator HostHeartbeatLoopCoroutine()
        {
            while (_isPublishing && _activePublishedRoom != null)
            {
                var nm = NetworkManager.Singleton;
                if (nm != null && nm.IsListening && nm.IsServer)
                {
                    _activePublishedRoom.currentPlayers = Mathf.Clamp(nm.ConnectedClientsIds.Count, 1, _activePublishedRoom.maxPlayers);
                    LANRoomDiscovery.Instance?.UpdatePlayerCount(_activePublishedRoom.currentPlayers);
                }

                var matchMgr = NetworkMatchManager.Instance;
                if (matchMgr != null)
                {
                    bool inProg = matchMgr.CurrentPreMatchPhase == PreMatchPhase.MatchActive;
                    _activePublishedRoom.isMatchInProgress = inProg;
                    LANRoomDiscovery.Instance?.UpdateMatchInProgress(inProg);
                }

                _activePublishedRoom.hostCallsign = ResolveHostCallsign();
                _activePublishedRoom.lastHeartbeatUtc = DateTimeOffset.UtcNow.ToUnixTimeSeconds();

                yield return PutRoomEntryCoroutine(_activePublishedRoom);
                yield return new WaitForSecondsRealtime(HostHeartbeatIntervalSeconds);
            }
        }

        private async Task<bool> PutRoomEntryWithRetriesAsync(PublishedRoomEntry entry, int maxAttempts)
        {
            if (entry == null || string.IsNullOrEmpty(entry.roomId)) return false;

            string url = $"{GetDatabaseBaseUrl()}/activeRooms/{entry.roomId}.json";
            string json = JsonUtility.ToJson(entry);
            byte[] body = Encoding.UTF8.GetBytes(json);

            for (int attempt = 1; attempt <= Mathf.Max(1, maxAttempts); attempt++)
            {
                entry.lastHeartbeatUtc = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
                json = JsonUtility.ToJson(entry);
                body = Encoding.UTF8.GetBytes(json);

                using (var req = new UnityWebRequest(url, "PUT"))
                {
                    req.uploadHandler = new UploadHandlerRaw(body);
                    req.downloadHandler = new DownloadHandlerBuffer();
                    req.SetRequestHeader("Content-Type", "application/json");
                    req.timeout = 6;

                    var op = req.SendWebRequest();
                    while (!op.isDone)
                    {
                        await Task.Yield();
                    }

                    if (req.result == UnityWebRequest.Result.Success && req.responseCode >= 200 && req.responseCode < 300)
                    {
                        return true;
                    }

                    Debug.LogWarning($"[ScorchedRoomDirectory] Firebase PUT attempt {attempt}/{maxAttempts} returned HTTP {req.responseCode}: {req.error}");
                }

                if (attempt < maxAttempts)
                {
                    await Task.Delay(350);
                }
            }

            return false;
        }

        private IEnumerator PutRoomEntryCoroutine(PublishedRoomEntry entry)
        {
            if (entry == null || string.IsNullOrEmpty(entry.roomId)) yield break;

            string url = $"{GetDatabaseBaseUrl()}/activeRooms/{entry.roomId}.json";
            for (int attempt = 1; attempt <= 3; attempt++)
            {
                entry.lastHeartbeatUtc = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
                string json = JsonUtility.ToJson(entry);
                byte[] body = Encoding.UTF8.GetBytes(json);

                using (var req = new UnityWebRequest(url, "PUT"))
                {
                    req.uploadHandler = new UploadHandlerRaw(body);
                    req.downloadHandler = new DownloadHandlerBuffer();
                    req.SetRequestHeader("Content-Type", "application/json");
                    req.timeout = 6;
                    yield return req.SendWebRequest();

                    if (req.result == UnityWebRequest.Result.Success && req.responseCode >= 200 && req.responseCode < 300)
                    {
                        yield break;
                    }
                }

                if (attempt < 3)
                {
                    yield return new WaitForSecondsRealtime(0.35f);
                }
            }
        }

        private IEnumerator DeleteRoomEntryCoroutine(string roomId)
        {
            if (string.IsNullOrEmpty(roomId)) yield break;

            string url = $"{GetDatabaseBaseUrl()}/activeRooms/{roomId}.json";
            using (var req = UnityWebRequest.Delete(url))
            {
                req.timeout = 5;
                yield return req.SendWebRequest();
            }
        }
        #endregion

        #region Cloud Room Browser Polling & LAN Merge
        public void StartPollingRooms()
        {
            if (LANRoomDiscovery.Instance != null)
            {
                LANRoomDiscovery.Instance.OnRoomListChanged -= HandleLanRoomsUpdated;
                LANRoomDiscovery.Instance.OnRoomListChanged += HandleLanRoomsUpdated;
            }

            if (_isPollingBrowser)
            {
                RefreshCloudRoomsNow();
                return;
            }

            _isPollingBrowser = true;
            if (_pollCoroutine != null) StopCoroutine(_pollCoroutine);
            _pollCoroutine = StartCoroutine(BrowserPollLoopCoroutine());
        }

        public void StopPollingRooms()
        {
            _isPollingBrowser = false;
            if (_pollCoroutine != null)
            {
                StopCoroutine(_pollCoroutine);
                _pollCoroutine = null;
            }
        }

        public void RefreshCloudRoomsNow()
        {
            if (!_pollRequestInFlight)
            {
                StartCoroutine(FetchCloudRoomsOnceCoroutine());
            }
            else
            {
                RebuildCombinedRoomList();
            }
        }

        private IEnumerator BrowserPollLoopCoroutine()
        {
            while (_isPollingBrowser)
            {
                yield return FetchCloudRoomsOnceCoroutine();
                yield return new WaitForSecondsRealtime(BrowserPollIntervalSeconds);
            }
        }

        private IEnumerator FetchCloudRoomsOnceCoroutine()
        {
            if (_pollRequestInFlight) yield break;
            _pollRequestInFlight = true;

            string url = $"{GetDatabaseBaseUrl()}/activeRooms.json";
            using (var req = UnityWebRequest.Get(url))
            {
                req.timeout = 6;
                yield return req.SendWebRequest();

                _cloudRooms.Clear();
                long nowUtc = DateTimeOffset.UtcNow.ToUnixTimeSeconds();

                if (req.result == UnityWebRequest.Result.Success && req.downloadHandler != null)
                {
                    string rawJson = req.downloadHandler.text;
                    if (!string.IsNullOrWhiteSpace(rawJson) && rawJson.Trim() != "null")
                    {
                        var parsed = ParseActiveRoomsDictionaryJson(rawJson);
                        for (int i = 0; i < parsed.Count; i++)
                        {
                            var room = parsed[i];
                            if (room == null || string.IsNullOrEmpty(room.roomName)) continue;

                            long age = nowUtc - room.lastHeartbeatUtc;
                            if (room.lastHeartbeatUtc > 0 && age <= StaleRoomTimeoutSeconds)
                            {
                                _cloudRooms.Add(room);
                            }
                            else if (room.lastHeartbeatUtc > 0 && age > StaleRoomTimeoutSeconds + 15L && !string.IsNullOrEmpty(room.roomId))
                            {
                                // Opportunistically prune abandoned room node in background
                                StartCoroutine(DeleteRoomEntryCoroutine(room.roomId));
                            }
                        }
                    }
                }
            }

            _pollRequestInFlight = false;
            RebuildCombinedRoomList();
        }

        private void HandleLanRoomsUpdated(IReadOnlyList<DiscoveredRoom> lanRooms)
        {
            _cachedLanRooms.Clear();
            if (lanRooms != null)
            {
                for (int i = 0; i < lanRooms.Count; i++)
                {
                    _cachedLanRooms.Add(lanRooms[i]);
                }
            }
            RebuildCombinedRoomList();
        }

        public void RebuildCombinedRoomList()
        {
            _combinedRooms.Clear();
            var seenEndpoints = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            // 1. Add all active Cloud Rooms (Online Relay rooms first, then Cloud-registered LAN rooms)
            for (int i = 0; i < _cloudRooms.Count; i++)
            {
                var cRoom = _cloudRooms[i];
                if (cRoom == null) continue;

                string dedupKey = cRoom.isOnlineRelay && !string.IsNullOrEmpty(cRoom.relayJoinCode)
                    ? $"RELAY:{cRoom.relayJoinCode}"
                    : $"LAN:{cRoom.lanEndpoint}";

                if (seenEndpoints.Add(dedupKey))
                {
                    _combinedRooms.Add(cRoom);
                }
            }

            // 2. Merge Local UDP 47777 LAN Broadcast Rooms (if not already present from Cloud)
            for (int i = 0; i < _cachedLanRooms.Count; i++)
            {
                var lRoom = _cachedLanRooms[i];
                string lanEp = lRoom.EndpointString;
                string dedupKey = $"LAN:{lanEp}";
                if (!seenEndpoints.Add(dedupKey)) continue;

                _combinedRooms.Add(new PublishedRoomEntry
                {
                    roomId = $"udp_lan_{SanitizeKey(lanEp)}",
                    roomName = lRoom.RoomName,
                    hostCallsign = "LAN HOST",
                    engagementMode = FormatEngagementMode(lRoom.Mode),
                    weatherProtocol = lRoom.Mode == GameMode.PvE ? "STORMY NIGHT (PVE MAP)" : "TACTICAL",
                    currentPlayers = lRoom.CurrentPlayers,
                    maxPlayers = lRoom.MaxPlayers,
                    isOnlineRelay = false,
                    relayJoinCode = "",
                    lanEndpoint = lanEp,
                    isMatchInProgress = lRoom.IsMatchInProgress,
                    lastHeartbeatUtc = DateTimeOffset.UtcNow.ToUnixTimeSeconds()
                });
            }

            // Sort: Open Online Relay rooms first, then Open LAN rooms, then Full/In-Progress
            _combinedRooms.Sort((a, b) =>
            {
                bool aOpen = !a.IsFull && !a.isMatchInProgress;
                bool bOpen = !b.IsFull && !b.isMatchInProgress;
                if (aOpen != bOpen) return aOpen ? -1 : 1;
                if (a.isOnlineRelay != b.isOnlineRelay) return a.isOnlineRelay ? -1 : 1;
                return b.lastHeartbeatUtc.CompareTo(a.lastHeartbeatUtc);
            });

            OnCombinedRoomsChanged?.Invoke(_combinedRooms);
        }

        /// <summary>
        /// Parses a top-level Firebase JSON dictionary {"roomId1": {...}, "roomId2": {...}}
        /// into a list of PublishedRoomEntry objects without third-party JSON dependencies.
        /// </summary>
        public static List<PublishedRoomEntry> ParseActiveRoomsDictionaryJson(string dictJson)
        {
            var results = new List<PublishedRoomEntry>();
            if (string.IsNullOrWhiteSpace(dictJson)) return results;

            int len = dictJson.Length;
            int idx = 0;

            // Advance past root '{'
            while (idx < len && dictJson[idx] != '{') idx++;
            idx++;

            while (idx < len)
            {
                // Find next child object '{'
                int objStart = -1;
                bool inStr = false;
                for (; idx < len; idx++)
                {
                    char c = dictJson[idx];
                    if (c == '"' && (idx == 0 || dictJson[idx - 1] != '\\')) inStr = !inStr;
                    else if (!inStr && c == '{')
                    {
                        objStart = idx;
                        break;
                    }
                }

                if (objStart < 0) break;

                // Find matching '}' for this child object
                int depth = 0;
                inStr = false;
                int objEnd = -1;
                for (int j = objStart; j < len; j++)
                {
                    char c = dictJson[j];
                    if (c == '"' && (j == 0 || dictJson[j - 1] != '\\')) inStr = !inStr;
                    else if (!inStr)
                    {
                        if (c == '{') depth++;
                        else if (c == '}')
                        {
                            depth--;
                            if (depth == 0)
                            {
                                objEnd = j;
                                break;
                            }
                        }
                    }
                }

                if (objEnd > objStart)
                {
                    string singleObjJson = dictJson.Substring(objStart, objEnd - objStart + 1);
                    try
                    {
                        var entry = JsonUtility.FromJson<PublishedRoomEntry>(singleObjJson);
                        if (entry != null && !string.IsNullOrEmpty(entry.roomName))
                        {
                            results.Add(entry);
                        }
                    }
                    catch
                    {
                        // Ignore malformed child node
                    }
                    idx = objEnd + 1;
                }
                else
                {
                    break;
                }
            }

            return results;
        }

        private static string FormatEngagementMode(GameMode mode) => mode switch
        {
            GameMode.RankedFreeForAll => "RANKED FFA",
            GameMode.PvE => "PVE CO-OP",
            GameMode.TeamMatch => "4v4 TEAM",
            _ => "FFA"
        };

        private static string FormatWeatherProtocol(WeatherAnomalyMode mode) => mode switch
        {
            WeatherAnomalyMode.MonsoonDeluge => "MONSOON DELUGE",
            WeatherAnomalyMode.Random => "RANDOM ANOMALY",
            _ => "SOLAR DROUGHT"
        };

        private static string SanitizeKey(string raw)
        {
            if (string.IsNullOrWhiteSpace(raw)) return "room_" + Guid.NewGuid().ToString("N").Substring(0, 8);
            var sb = new StringBuilder(raw.Length);
            for (int i = 0; i < raw.Length; i++)
            {
                char c = raw[i];
                if (char.IsLetterOrDigit(c) || c == '_' || c == '-') sb.Append(c);
                else if (c == '.' || c == ':') sb.Append('_');
            }
            return sb.Length > 0 ? sb.ToString() : "room_default";
        }
        #endregion
    }
}
