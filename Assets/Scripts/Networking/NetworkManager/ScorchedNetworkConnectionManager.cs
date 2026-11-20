using System;
using System.Collections.Generic;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Threading.Tasks;
using Unity.Netcode;
using Unity.Netcode.Transports.UTP;
using Unity.Networking.Transport.Relay;
using Unity.Services.Authentication;
using Unity.Services.Core;
using Unity.Services.Relay;
using Unity.Services.Relay.Models;
using UnityEngine;

namespace Scorched.Networking
{
    /// <summary>
    /// Represents an active local network interface IPv4 endpoint (Wi-Fi, Ethernet, etc.).
    /// </summary>
    public readonly struct LocalAdapterEndpoint
    {
        public readonly string AdapterName;
        public readonly string InterfaceKind;
        public readonly string IpAddress;
        public readonly bool IsPrivateLan;

        public LocalAdapterEndpoint(string adapterName, string interfaceKind, string ipAddress, bool isPrivateLan)
        {
            AdapterName = adapterName;
            InterfaceKind = interfaceKind;
            IpAddress = ipAddress;
            IsPrivateLan = isPrivateLan;
        }

        public string FormatDisplay(ushort port) => $"{InterfaceKind}: {IpAddress}:{port}";
    }

    public enum ScorchedConnectionMode
    {
        None = 0,
        LanDirect = 1,
        OnlineRelay = 2
    }

    /// <summary>
    /// Dual-mode multiplayer connection coordinator supporting:
    /// - Mode A: Unity Gaming Services Relay (cross-location NAT traversal via 6-char Join Code).
    /// - Mode B: Cross-subnet / multi-adapter Direct IP & LAN (binds 0.0.0.0 and surfaces all Wi-Fi / Ethernet IPv4s).
    /// </summary>
    [DisallowMultipleComponent]
    public class ScorchedNetworkConnectionManager : MonoBehaviour
    {
        private const string RelayProtocol = "dtls";
        private const int MaxRelayConnections = 7; // 8 total players = 1 host + up to 7 clients

        public static ScorchedNetworkConnectionManager Instance { get; private set; }

        public ScorchedConnectionMode ActiveMode { get; private set; } = ScorchedConnectionMode.None;
        public string ActiveJoinCode { get; private set; } = string.Empty;
        public ushort ActivePort { get; private set; } = UnityTransportOptimizer.DefaultServerPort;
        public string LastErrorMessage { get; private set; } = string.Empty;
        public bool IsBusy { get; private set; }

        public event Action<string> OnStatusUpdated;
        public event Action OnSessionMetadataChanged;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void AutoInitialize()
        {
            EnsureInstance();
        }

        public static ScorchedNetworkConnectionManager EnsureInstance()
        {
            if (Instance != null) return Instance;
            var existing = FindAnyObjectByType<ScorchedNetworkConnectionManager>();
            if (existing != null)
            {
                Instance = existing;
                return Instance;
            }

            var go = new GameObject("ScorchedNetworkConnectionManager");
            DontDestroyOnLoad(go);
            Instance = go.AddComponent<ScorchedNetworkConnectionManager>();
            return Instance;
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
        }

        private void OnDestroy()
        {
            if (Instance == this) Instance = null;
        }

        /// <summary>
        /// Enumerates all UP non-loopback IPv4 addresses across Wi-Fi, Ethernet, and virtual LAN adapters.
        /// Prioritizes Wi-Fi / Ethernet and RFC1918 LAN subnets so hosts sharing an IP see real LAN addresses first.
        /// </summary>
        public static List<LocalAdapterEndpoint> GetLocalIPv4Adapters()
        {
            var results = new List<LocalAdapterEndpoint>(4);
            try
            {
                NetworkInterface[] interfaces = NetworkInterface.GetAllNetworkInterfaces();
                for (int i = 0; i < interfaces.Length; i++)
                {
                    NetworkInterface ni = interfaces[i];
                    if (ni == null || ni.OperationalStatus != OperationalStatus.Up) continue;
                    if (ni.NetworkInterfaceType == NetworkInterfaceType.Loopback ||
                        ni.NetworkInterfaceType == NetworkInterfaceType.Tunnel)
                    {
                        continue;
                    }

                    IPInterfaceProperties props = ni.GetIPProperties();
                    if (props == null || props.UnicastAddresses == null) continue;

                    string kind = ClassifyInterfaceKind(ni);
                    for (int u = 0; u < props.UnicastAddresses.Count; u++)
                    {
                        UnicastIPAddressInformation addrInfo = props.UnicastAddresses[u];
                        if (addrInfo?.Address == null || addrInfo.Address.AddressFamily != AddressFamily.InterNetwork)
                        {
                            continue;
                        }

                        string ip = addrInfo.Address.ToString();
                        if (ip.StartsWith("127.", StringComparison.Ordinal) ||
                            ip.StartsWith("169.254.", StringComparison.Ordinal))
                        {
                            continue;
                        }

                        bool isPrivate = IsPrivateLanIPv4(addrInfo.Address.GetAddressBytes());
                        results.Add(new LocalAdapterEndpoint(ni.Name, kind, ip, isPrivate));
                    }
                }
            }
            catch (Exception ex)
            {
                Debug.LogWarning($"[ScorchedNet] Could not enumerate local network adapters: {ex.Message}");
            }

            results.Sort((a, b) =>
            {
                int privCmp = b.IsPrivateLan.CompareTo(a.IsPrivateLan);
                if (privCmp != 0) return privCmp;
                return GetAdapterPriority(a.InterfaceKind).CompareTo(GetAdapterPriority(b.InterfaceKind));
            });

            return results;
        }

        public static string FormatLocalAdapterSummary(ushort port = UnityTransportOptimizer.DefaultServerPort)
        {
            var adapters = GetLocalIPv4Adapters();
            if (adapters.Count == 0)
            {
                return $"Localhost Only: 127.0.0.1:{port} (no active Wi-Fi/Ethernet IPv4 found)";
            }

            var parts = new List<string>(Mathf.Min(3, adapters.Count));
            int limit = Mathf.Min(3, adapters.Count);
            for (int i = 0; i < limit; i++)
            {
                parts.Add(adapters[i].FormatDisplay(port));
            }
            return string.Join("  |  ", parts);
        }

        public static string GetPrimaryLanIp()
        {
            var adapters = GetLocalIPv4Adapters();
            return adapters.Count > 0 ? adapters[0].IpAddress : "127.0.0.1";
        }

        /// <summary>
        /// Initializes Unity Gaming Services and signs in anonymously so Relay allocations work in standalone builds.
        /// </summary>
        public async Task<bool> EnsureUnityServicesReadyAsync()
        {
            try
            {
                if (UnityServices.State != ServicesInitializationState.Initialized)
                {
                    ReportStatus("Initializing Unity Gaming Services...");
                    var options = new InitializationOptions();
                    string uniqueProfile = "scorched_" + Guid.NewGuid().ToString("N").Substring(0, 12);
                    options.SetProfile(uniqueProfile);
                    await UnityServices.InitializeAsync(options);
                }

                if (!AuthenticationService.Instance.IsSignedIn)
                {
                    ReportStatus("Authenticating player session...");
                    await AuthenticationService.Instance.SignInAnonymouslyAsync();
                }

                return AuthenticationService.Instance.IsSignedIn;
            }
            catch (Exception ex)
            {
                LastErrorMessage = $"Relay sign-in failed ({ex.Message}). Check internet or use Direct IP / LAN.";
                ReportStatus(LastErrorMessage);
                Debug.LogWarning($"[ScorchedNet] Unity Services init/auth failed: {ex}");
                return false;
            }
        }

        /// <summary>
        /// Configures UnityTransport for LAN / Direct IP hosting bound to 0.0.0.0 across Wi-Fi & Ethernet.
        /// </summary>
        public bool ConfigureLanHostTransport(NetworkManager netManager, ushort port, int maxPlayers)
        {
            if (netManager == null) return false;

            ApplyOptimizedBuffers(netManager, configureDirectSocketFlags: true);

            var optimizer = netManager.GetComponent<UnityTransportOptimizer>();
            if (optimizer != null)
            {
                optimizer.SetConnectionData("127.0.0.1", port, UnityTransportOptimizer.DefaultListenAddress);
            }
            else if (netManager.TryGetComponent(out UnityTransport utp))
            {
                utp.SetConnectionData("127.0.0.1", port, UnityTransportOptimizer.DefaultListenAddress);
            }

            ApplyMatchSettings(netManager, maxPlayers);

            ActiveMode = ScorchedConnectionMode.LanDirect;
            ActiveJoinCode = string.Empty;
            ActivePort = port;
            LastErrorMessage = string.Empty;
            OnSessionMetadataChanged?.Invoke();
            return true;
        }

        /// <summary>
        /// Configures UnityTransport for Direct IP / LAN client connection to any reachable host IP.
        /// </summary>
        public bool ConfigureLanClientTransport(NetworkManager netManager, string ip, ushort port)
        {
            if (netManager == null) return false;

            ApplyOptimizedBuffers(netManager, configureDirectSocketFlags: true);

            string cleanIp = string.IsNullOrWhiteSpace(ip) ? UnityTransportOptimizer.DefaultServerIp : ip.Trim();
            var optimizer = netManager.GetComponent<UnityTransportOptimizer>();
            if (optimizer != null)
            {
                optimizer.SetConnectionData(cleanIp, port, UnityTransportOptimizer.DefaultListenAddress);
            }
            else if (netManager.TryGetComponent(out UnityTransport utp))
            {
                utp.SetConnectionData(cleanIp, port, UnityTransportOptimizer.DefaultListenAddress);
            }

            ActiveMode = ScorchedConnectionMode.LanDirect;
            ActiveJoinCode = string.Empty;
            ActivePort = port;
            LastErrorMessage = string.Empty;
            OnSessionMetadataChanged?.Invoke();
            return true;
        }

        /// <summary>
        /// Creates a Unity Relay allocation for up to 8 total players (host + up to 7 clients)
        /// and starts NGO Host using DTLS Relay transport so any two locations/networks can connect.
        /// </summary>
        public async Task<string> HostOnlineRelayAsync(
            NetworkManager netManager,
            int maxPlayers = 8,
            Scorched.Combat.GameMode mode = Scorched.Combat.GameMode.FreeForAll)
        {
            if (IsBusy)
            {
                LastErrorMessage = "Connection operation already in progress.";
                return null;
            }
            if (netManager == null)
            {
                LastErrorMessage = "NetworkManager missing in active scene.";
                return null;
            }

            IsBusy = true;
            LastErrorMessage = string.Empty;
            try
            {
                await ShutdownExistingSessionAsync(netManager);

                if (!await EnsureUnityServicesReadyAsync())
                {
                    return null;
                }

                int peerSlots = Mathf.Clamp(maxPlayers - 1, 1, MaxRelayConnections);
                ReportStatus("Allocating cloud Relay server...");
                Allocation allocation = await RelayService.Instance.CreateAllocationAsync(peerSlots);
                string joinCode = await RelayService.Instance.GetJoinCodeAsync(allocation.AllocationId);

                if (!netManager.TryGetComponent(out UnityTransport utp))
                {
                    LastErrorMessage = "UnityTransport component missing on NetworkManager.";
                    ReportStatus(LastErrorMessage);
                    return null;
                }

                // Apply high-capacity 8-player queues BEFORE binding Relay DTLS data
                ApplyOptimizedBuffers(netManager, configureDirectSocketFlags: false);

                RelayServerData relayServerData = AllocationUtils.ToRelayServerData(allocation, RelayProtocol);
                utp.SetRelayServerData(relayServerData);

                ApplyMatchSettings(netManager, maxPlayers, mode);

                ActiveMode = ScorchedConnectionMode.OnlineRelay;
                ActiveJoinCode = joinCode;

                var matchSettings = ScorchedMatchSettings.Instance;
                string roomName = matchSettings != null && !string.IsNullOrWhiteSpace(matchSettings.RoomName)
                    ? matchSettings.RoomName
                    : "Scorched Match #1";
                var weather = matchSettings != null
                    ? matchSettings.SelectedWeatherMode
                    : Scorched.Survival.WeatherAnomalyMode.SolarDrought;

                Scorched.Combat.NetworkMatchManager.Instance?.ArmPreMatchLobbyForNextHost(
                    roomName,
                    maxPlayers,
                    mode,
                    $"RELAY CODE: {joinCode}",
                    weather);

                if (!netManager.StartHost())
                {
                    ActiveMode = ScorchedConnectionMode.None;
                    ActiveJoinCode = string.Empty;
                    Scorched.Combat.NetworkMatchManager.Instance?.ResetPreMatchStateOnDisconnect();
                    LastErrorMessage = "UnityTransport failed to start Relay Host.";
                    ReportStatus(LastErrorMessage);
                    return null;
                }

                LastErrorMessage = string.Empty;
                ReportStatus($"Online Relay Host active! Join Code: {joinCode}");
                OnSessionMetadataChanged?.Invoke();
                Debug.Log($"[ScorchedNet] Online Relay Host started (MaxPlayers={maxPlayers}, Code={joinCode}).");
                return joinCode;
            }
            catch (Exception ex)
            {
                LastErrorMessage = $"Online Relay host failed: {ex.Message}";
                ReportStatus(LastErrorMessage);
                Debug.LogError($"[ScorchedNet] HostOnlineRelayAsync failed: {ex}");
                return null;
            }
            finally
            {
                IsBusy = false;
            }
        }

        /// <summary>
        /// Joins a Unity Relay session by 6-character Join Code across internet / Wi-Fi / Ethernet.
        /// </summary>
        public async Task<bool> JoinOnlineRelayAsync(NetworkManager netManager, string rawJoinCode)
        {
            if (IsBusy)
            {
                LastErrorMessage = "Connection operation already in progress.";
                return false;
            }
            if (netManager == null)
            {
                LastErrorMessage = "NetworkManager missing in active scene.";
                return false;
            }

            string cleanCode = string.IsNullOrWhiteSpace(rawJoinCode)
                ? string.Empty
                : rawJoinCode.Trim().ToUpperInvariant();
            if (cleanCode.Length < 4)
            {
                LastErrorMessage = "Enter a valid Relay Join Code.";
                ReportStatus(LastErrorMessage);
                return false;
            }

            IsBusy = true;
            LastErrorMessage = string.Empty;
            try
            {
                await ShutdownExistingSessionAsync(netManager);

                if (!await EnsureUnityServicesReadyAsync())
                {
                    return false;
                }

                ReportStatus($"Resolving Relay room {cleanCode}...");
                JoinAllocation joinAlloc = await RelayService.Instance.JoinAllocationAsync(cleanCode);

                if (!netManager.TryGetComponent(out UnityTransport utp))
                {
                    LastErrorMessage = "UnityTransport component missing on NetworkManager.";
                    ReportStatus(LastErrorMessage);
                    return false;
                }

                ApplyOptimizedBuffers(netManager, configureDirectSocketFlags: false);

                RelayServerData relayServerData = AllocationUtils.ToRelayServerData(joinAlloc, RelayProtocol);
                utp.SetRelayServerData(relayServerData);

                if (!netManager.StartClient())
                {
                    LastErrorMessage = $"StartClient() failed for Relay code {cleanCode}.";
                    ReportStatus(LastErrorMessage);
                    return false;
                }

                ActiveMode = ScorchedConnectionMode.OnlineRelay;
                ActiveJoinCode = cleanCode;
                LastErrorMessage = string.Empty;
                ReportStatus($"Connecting via Relay ({cleanCode})...");
                OnSessionMetadataChanged?.Invoke();
                Debug.Log($"[ScorchedNet] Connecting to Relay allocation '{cleanCode}'.");
                return true;
            }
            catch (Exception ex)
            {
                LastErrorMessage = $"Relay join failed ({ex.Message}). Check code or host availability.";
                ReportStatus(LastErrorMessage);
                Debug.LogError($"[ScorchedNet] JoinOnlineRelayAsync failed: {ex}");
                return false;
            }
            finally
            {
                IsBusy = false;
            }
        }

        public void ClearSessionMetadata()
        {
            if (ActiveMode == ScorchedConnectionMode.None && string.IsNullOrEmpty(ActiveJoinCode))
            {
                return;
            }

            ActiveMode = ScorchedConnectionMode.None;
            ActiveJoinCode = string.Empty;
            OnSessionMetadataChanged?.Invoke();
        }

        private static async Task ShutdownExistingSessionAsync(NetworkManager netManager)
        {
            if (netManager != null && netManager.IsListening)
            {
                netManager.Shutdown();
            }

            int safetyFrames = 0;
            while (netManager != null && (netManager.ShutdownInProgress || netManager.IsListening) && safetyFrames < 180)
            {
                safetyFrames++;
                await Task.Yield();
            }
        }

        private static void ApplyOptimizedBuffers(NetworkManager netManager, bool configureDirectSocketFlags)
        {
            if (netManager == null) return;

            var optimizer = netManager.GetComponent<UnityTransportOptimizer>();
            if (optimizer != null)
            {
                optimizer.ApplyOptimizationParameters(configureDirectSocketFlags);
                return;
            }

            if (netManager.TryGetComponent(out UnityTransport utp))
            {
                utp.MaxSendQueueSize = 1048576;
                utp.MaxPacketQueueSize = 1024;
                utp.MaxPayloadSize = 65535;
                utp.MaxConnectAttempts = 10;
                utp.ConnectTimeoutMS = 5000;
                utp.DisconnectTimeoutMS = 15000;
                utp.HeartbeatTimeoutMS = 500;
            }
        }

        private static void ApplyMatchSettings(
            NetworkManager netManager,
            int maxPlayers,
            Scorched.Combat.GameMode? mode = null)
        {
            var connHandler = netManager.GetComponent<NetworkConnectionHandler>();
            if (connHandler != null)
            {
                connHandler.SetMaxPlayers(maxPlayers);
            }

            if (mode.HasValue && Scorched.Combat.NetworkMatchManager.Instance != null)
            {
                Scorched.Combat.NetworkMatchManager.Instance.SetGameMode(mode.Value);
            }
        }

        private void ReportStatus(string msg)
        {
            OnStatusUpdated?.Invoke(msg);
        }

        private static string ClassifyInterfaceKind(NetworkInterface ni)
        {
            string lower = $"{ni.Name} {ni.Description}".ToLowerInvariant();
            if (ni.NetworkInterfaceType == NetworkInterfaceType.Wireless80211 ||
                lower.Contains("wi-fi") || lower.Contains("wifi") || lower.Contains("wireless") || lower.Contains("wlan"))
            {
                return "Wi-Fi";
            }
            if (ni.NetworkInterfaceType == NetworkInterfaceType.Ethernet ||
                ni.NetworkInterfaceType == NetworkInterfaceType.GigabitEthernet ||
                lower.Contains("ethernet") || lower.Contains("realtek") || lower.Contains("intel"))
            {
                return "Ethernet";
            }
            return string.IsNullOrWhiteSpace(ni.Name) ? ni.NetworkInterfaceType.ToString() : ni.Name;
        }

        private static int GetAdapterPriority(string kind)
        {
            if (kind == "Wi-Fi") return 0;
            if (kind == "Ethernet") return 1;
            return 2;
        }

        private static bool IsPrivateLanIPv4(byte[] bytes)
        {
            if (bytes == null || bytes.Length != 4) return false;
            if (bytes[0] == 10) return true;
            if (bytes[0] == 192 && bytes[1] == 168) return true;
            if (bytes[0] == 172 && bytes[1] >= 16 && bytes[1] <= 31) return true;
            return false;
        }
    }
}

