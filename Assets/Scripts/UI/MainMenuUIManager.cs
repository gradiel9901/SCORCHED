using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.UI;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.UI;
using Unity.Netcode;
using Scorched.Backend;
using Scorched.Networking;
using Scorched.Player;

namespace Scorched.UI
{
    /// <summary>
    /// Comprehensive tactical Main Menu and In-Game Pause UI Manager for "Scorched".
    /// Features:
    /// - Tactical military aesthetics matching the SCORCHED HUD.
    /// - Screens: Main Menu, Create Room, Lobby (LAN/Local Room Browser), Settings, and In-Game Pause.
    /// - Integration with LANRoomDiscovery for real-time room advertising and joining.
    /// - Direct IP Connect fallback for manual LAN/WAN joins.
    /// - Persistent settings for Master Audio, Mouse Sensitivity, and FOV.
    /// - Automatic cursor locking and input routing.
    /// </summary>
    [DisallowMultipleComponent]
    public class MainMenuUIManager : MonoBehaviour
    {
        public static MainMenuUIManager Instance { get; private set; }

        public static bool IsMenuOpen => Instance != null && (Instance._isMainMenuOpen || Instance._isPauseMenuOpen || Instance._isRoomWaitingOpen || Instance._isLoadingScreenOpen);
        public static bool IsMainMenuOpen => Instance != null && (Instance._isMainMenuOpen || Instance._isRoomWaitingOpen || Instance._isLoadingScreenOpen);
        public static bool IsLoadingScreenOpen => Instance != null && Instance._isLoadingScreenOpen;

        #region Theme Colors
        private static readonly Color ColorBgDark = new Color(0.04f, 0.06f, 0.04f, 0.94f);
        private static readonly Color ColorPanelDark = new Color(0.07f, 0.09f, 0.07f, 0.92f);
        private static readonly Color ColorBorderGreen = new Color(0.24f, 0.44f, 0.24f, 0.85f);
        private static readonly Color ColorAccentAmber = new Color(0.96f, 0.65f, 0.14f, 1.0f);
        private static readonly Color ColorActiveGreen = new Color(0.23f, 0.92f, 0.23f, 1.0f);
        private static readonly Color ColorTextWhite = new Color(0.92f, 0.95f, 0.92f, 1.0f);
        private static readonly Color ColorTextMuted = new Color(0.65f, 0.72f, 0.65f, 0.9f);
        private static readonly Color ColorButtonNormal = new Color(0.10f, 0.14f, 0.10f, 0.95f);
        private static readonly Color ColorButtonHover = new Color(0.16f, 0.24f, 0.16f, 1.0f);
        private static readonly Color ColorButtonPressed = new Color(0.12f, 0.35f, 0.12f, 1.0f);
        private static readonly Color ColorInputBg = new Color(0.03f, 0.04f, 0.03f, 0.95f);
        #endregion

        #region UI State & Roots
        private Canvas _rootCanvas;
        private Camera _menuBackdropCamera;
        private GameObject _overlayRoot;
        private GameObject _mainMenuPanel;
        private GameObject _createRoomPanel;
        private GameObject _lobbyPanel;
        private GameObject _roomWaitingPanel;
        private GameObject _loadingScreenPanel;
        private GameObject _settingsPanel;
        private GameObject _pauseMenuPanel;

        private bool _isMainMenuOpen = true;
        private bool _isPauseMenuOpen = false;
        private bool _isRoomWaitingOpen = false;
        private bool _isLoadingScreenOpen = false;
        private bool _isConnectingAsClient = false;
        private bool _isConnectionTransitionBusy = false;
        private float _connectionTransitionStartedRealtime = -1f;
        private Button _createLanBtn;
        private Button _createOnlineBtn;
        private Button _lobbyRelayJoinBtn;
        private Button _lobbyDirectJoinBtn;
        private Coroutine _connectCoroutine;

        // Create Room controls
        private RectTransform _createRoomPanelRect;
        private InputField _roomNameInput;
        private int _selectedMaxPlayers = 8;
        private GameObject _maxPlayersSectionGo;
        private RectTransform _climateSectionRect;
        private RectTransform _createRoomStatusRect;
        private RectTransform _actionsRowRect;
        private Text _maxPlayersLabel;
        private readonly List<(int count, Button button)> _maxPlayerButtons = new List<(int, Button)>();
        private Scorched.Combat.GameMode _selectedGameMode = Scorched.Combat.GameMode.FreeForAll;
        private Button _btnModeFFA;
        private Button _btnModeRanked;
        private Button _btnModePvE;
        private Button _btnModeTeam;
        private Text _gameModeInfoText;
        private Scorched.Survival.WeatherAnomalyMode _selectedWeatherMode = Scorched.Survival.WeatherAnomalyMode.SolarDrought;
        private Scorched.Survival.WeatherAnomalyMode _nonPveWeatherMode = Scorched.Survival.WeatherAnomalyMode.SolarDrought;
        private Button _btnWeatherSolar;
        private Button _btnWeatherMonsoon;
        private Button _btnWeatherRandom;
        private Text _weatherModeInfoText;
        private Text _createRoomStatusText;

        // Lobby controls
        private Transform _roomListContent;
        private Text _lobbyStatusText;
        private InputField _relayJoinCodeInput;
        private InputField _directIpInput;
        private InputField _directPortInput;
        private Text _lobbyAdaptersInfoText;
        private readonly List<GameObject> _roomRowObjects = new List<GameObject>();

        // Settings controls
        private ScorchedSettingsUIBuilder _settingsController;

        // Pause Menu controls
        private Text _pauseMatchInfoText;
        private Button _pauseCopyConnectionBtn;

        // Pre-Match Waiting Room controls
        private Text _roomHeaderTitleText;
        private Text _roomMetaInfoText;
        private Text _roomEndpointValueText;
        private Button _roomCopyEndpointBtn;
        private Transform _roomRosterContent;
        private readonly List<GameObject> _roomSlotRows = new List<GameObject>();
        private Text _roomStatusBannerText;
        private Button _roomReadyToggleBtn;
        private Text _roomReadyToggleBtnText;
        private Button _roomStartMatchBtn;
        private Text _roomStartMatchBtnText;

        // Synchronized Loading Screen controls
        private Image _loadingBgImage;
        private RectTransform _loadingProgressFillRt;
        private Image _loadingProgressFillImg;
        private Text _loadingStatusText;
        private Text _loadingRosterSyncText;
        private Text _loadingTipText;
        private float _loadingVisualProgress = 0f;
        private int _loadingTipIndex = 0;
        private float _nextLoadingTipTime = 0f;
        private Sprite _loadingBgSprite;

        private static readonly string[] LoadingTips = new[]
        {
            "PROTOCOL // ALL SURVIVORS SPAWN SIMULTANEOUSLY ONCE EVERY NODE CONFIRMS DEPLOYMENT READINESS.",
            "HEATWAVE // SEEK BRICK OR CONCRETE SHADE BEFORE SOLAR SURGES MELT YOUR SHELTER INTEGRITY.",
            "EXTRACTION // FIRST PAD OPENS 30s INTO THE SAFE WINDOW — DELIVER SCAVENGED SUPPLIES TO WIN.",
            "ARSENAL // CRAFTED AK-47 RIFLES STAY BOUND TO YOUR OPERATIVE AFTER RESPAWN."
        };

        private Font _tacticalFont;
        #endregion

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void AutoInitialize()
        {
            if (Instance == null && FindAnyObjectByType<MainMenuUIManager>() == null)
            {
                var menuGo = new GameObject("MainMenuUIManager");
                menuGo.AddComponent<MainMenuUIManager>();
            }
        }

        #region Unity Lifecycle
        private void Awake()
        {
            if (Instance != null && Instance != this)
            {
                UnityEngine.SceneManagement.SceneManager.sceneLoaded -= HandleSceneLoaded;
                Destroy(gameObject);
                return;
            }
            Instance = this;
            if (transform.parent != null)
            {
                transform.SetParent(null);
            }
            DontDestroyOnLoad(gameObject);

            _tacticalFont = GetDefaultFont();
            EnsureEventSystem();
            EnsureLANDiscovery();
            ScorchedRoomDirectory.EnsureInstance();
            ScorchedNetworkConnectionManager.EnsureInstance();
            ScorchedMatchSettings.EnsureInstance();
            BuildTacticalUI();
            LoadAndApplySavedSettings();
            UnityEngine.SceneManagement.SceneManager.sceneLoaded -= HandleSceneLoaded;
            UnityEngine.SceneManagement.SceneManager.sceneLoaded += HandleSceneLoaded;
        }

        private void OnEnable()
        {
            if (Instance == this)
            {
                UnityEngine.SceneManagement.SceneManager.sceneLoaded -= HandleSceneLoaded;
                UnityEngine.SceneManagement.SceneManager.sceneLoaded += HandleSceneLoaded;
            }
        }

        private void OnDisable()
        {
            UnityEngine.SceneManagement.SceneManager.sceneLoaded -= HandleSceneLoaded;
        }

        private void HandleSceneLoaded(UnityEngine.SceneManagement.Scene scene, UnityEngine.SceneManagement.LoadSceneMode mode)
        {
            if (this == null || gameObject == null) return;
            BindSceneManagers();
            if (scene.name != "MainMenu")
            {
                var matchMgr = Scorched.Combat.NetworkMatchManager.Instance;
                if (matchMgr != null && matchMgr.IsWaitingInRoom)
                {
                    ShowRoomWaiting();
                }
                else if (matchMgr != null && matchMgr.IsSynchronizedLoading)
                {
                    ShowLoadingScreen();
                }
                else
                {
                    CloseOrHideAllMainMenuOverlays();
                }
                return;
            }

            bool netActive = NetworkManager.Singleton != null &&
                             NetworkManager.Singleton.IsListening &&
                             !NetworkManager.Singleton.ShutdownInProgress &&
                             !IsIntentionalDisconnectActive;
            var mm = Scorched.Combat.NetworkMatchManager.Instance;
            if (netActive && mm != null && mm.IsWaitingInRoom)
            {
                ShowRoomWaiting();
            }
            else if (netActive && mm != null && mm.IsSynchronizedLoading)
            {
                ShowLoadingScreen();
            }
            else
            {
                ShowMainMenu();
                ScorchedProgressionUIManager.Instance?.RefreshAllUI();
            }
            SyncMenuBackdropCamera();
        }

        private void BindSceneManagers()
        {
            if (NetworkManager.Singleton != null)
            {
                NetworkManager.Singleton.OnClientConnectedCallback -= HandleClientConnected;
                NetworkManager.Singleton.OnClientConnectedCallback += HandleClientConnected;
                NetworkManager.Singleton.OnClientDisconnectCallback -= HandleClientDisconnected;
                NetworkManager.Singleton.OnClientDisconnectCallback += HandleClientDisconnected;
                NetworkManager.Singleton.OnServerStopped -= HandleServerStopped;
                NetworkManager.Singleton.OnServerStopped += HandleServerStopped;
            }

            if (Scorched.Combat.NetworkMatchManager.Instance != null)
            {
                Scorched.Combat.NetworkMatchManager.Instance.OnPreMatchPhaseChanged -= HandlePreMatchPhaseChanged;
                Scorched.Combat.NetworkMatchManager.Instance.OnPreMatchPhaseChanged += HandlePreMatchPhaseChanged;
                Scorched.Combat.NetworkMatchManager.Instance.OnRoomStateChanged -= HandleRoomStateChanged;
                Scorched.Combat.NetworkMatchManager.Instance.OnRoomStateChanged += HandleRoomStateChanged;
                Scorched.Combat.NetworkMatchManager.Instance.OnMatchLaunched -= HandleMatchLaunched;
                Scorched.Combat.NetworkMatchManager.Instance.OnMatchLaunched += HandleMatchLaunched;
            }
        }

        private void Start()
        {
            if (ScorchedNetworkConnectionManager.Instance != null)
            {
                ScorchedNetworkConnectionManager.Instance.OnStatusUpdated -= HandleNetworkConnectionStatus;
                ScorchedNetworkConnectionManager.Instance.OnStatusUpdated += HandleNetworkConnectionStatus;
            }

            // Subscribe to LAN + Cloud room directory updates
            if (LANRoomDiscovery.Instance != null)
            {
                LANRoomDiscovery.Instance.OnRoomListChanged -= HandleRoomListUpdated;
                LANRoomDiscovery.Instance.OnRoomListChanged += HandleRoomListUpdated;
            }
            if (ScorchedRoomDirectory.Instance != null)
            {
                ScorchedRoomDirectory.Instance.OnCombinedRoomsChanged -= HandleCombinedRoomListUpdated;
                ScorchedRoomDirectory.Instance.OnCombinedRoomsChanged += HandleCombinedRoomListUpdated;
            }

            BindSceneManagers();

            // Route to current synchronized network screen if already listening
            if (NetworkManager.Singleton != null && NetworkManager.Singleton.IsListening)
            {
                var matchMgr = Scorched.Combat.NetworkMatchManager.Instance;
                if (matchMgr != null && matchMgr.IsWaitingInRoom)
                {
                    ShowRoomWaiting();
                }
                else if (matchMgr != null && matchMgr.IsSynchronizedLoading)
                {
                    ShowLoadingScreen();
                }
                else
                {
                    HideAllMenus();
                }
            }
            else
            {
                ShowMainMenu();
            }

            SyncMenuBackdropCamera();
        }

        private void Update()
        {
            if (SceneManager.GetActiveScene().name == "MainMenu")
            {
                bool netActive = NetworkManager.Singleton != null &&
                                 NetworkManager.Singleton.IsListening &&
                                 !NetworkManager.Singleton.ShutdownInProgress &&
                                 !IsIntentionalDisconnectActive;
                if (!netActive)
                {
                    if (_isPauseMenuOpen || _isRoomWaitingOpen || _isLoadingScreenOpen || !_isMainMenuOpen || (_overlayRoot != null && !_overlayRoot.activeSelf))
                    {
                        ShowMainMenu();
                    }
                }
                else
                {
                    // Recovery guard: never hide all UI / drop to gameplay HUD while still in MainMenu scene
                    if ((!_isMainMenuOpen && !_isRoomWaitingOpen && !_isLoadingScreenOpen) || (_overlayRoot != null && !_overlayRoot.activeSelf))
                    {
                        var mm = Scorched.Combat.NetworkMatchManager.Instance;
                        if (mm != null && mm.IsSynchronizedLoading)
                        {
                            ShowLoadingScreen();
                        }
                        else if (mm != null && mm.IsWaitingInRoom)
                        {
                            ShowRoomWaiting();
                        }
                        else
                        {
                            ShowRoomWaiting();
                        }
                    }
                }

                // Connection transition watchdog: prevent rapid-click/relay/transport stalls from wedging UI
                if ((_isConnectionTransitionBusy || _isConnectingAsClient) &&
                    _connectionTransitionStartedRealtime > 0f &&
                    Time.realtimeSinceStartup - _connectionTransitionStartedRealtime > 18f &&
                    !_isRoomWaitingOpen && !_isLoadingScreenOpen)
                {
                    Debug.LogWarning("[MainMenu] Connection attempt timed out in MainMenu — running automatic network UI reset.");
                    ForceResetNetworkAndReturnToMenu("Connection timed out and reset cleanly. You can join or host again.");
                }
            }

            HandleKeyboardShortcuts();
            EnforceCursorState();
            SyncMenuBackdropCamera();
            if (_isLoadingScreenOpen)
            {
                UpdateLoadingScreenVisuals();
            }
        }

        private void OnDestroy()
        {
            UnityEngine.SceneManagement.SceneManager.sceneLoaded -= HandleSceneLoaded;

            if (ScorchedNetworkConnectionManager.Instance != null)
            {
                ScorchedNetworkConnectionManager.Instance.OnStatusUpdated -= HandleNetworkConnectionStatus;
            }

            if (LANRoomDiscovery.Instance != null)
            {
                LANRoomDiscovery.Instance.OnRoomListChanged -= HandleRoomListUpdated;
            }
            if (ScorchedRoomDirectory.Instance != null)
            {
                ScorchedRoomDirectory.Instance.OnCombinedRoomsChanged -= HandleCombinedRoomListUpdated;
            }

            if (NetworkManager.Singleton != null)
            {
                NetworkManager.Singleton.OnClientConnectedCallback -= HandleClientConnected;
                NetworkManager.Singleton.OnClientDisconnectCallback -= HandleClientDisconnected;
                NetworkManager.Singleton.OnServerStopped -= HandleServerStopped;
            }

            if (Scorched.Combat.NetworkMatchManager.Instance != null)
            {
                Scorched.Combat.NetworkMatchManager.Instance.OnPreMatchPhaseChanged -= HandlePreMatchPhaseChanged;
                Scorched.Combat.NetworkMatchManager.Instance.OnRoomStateChanged -= HandleRoomStateChanged;
                Scorched.Combat.NetworkMatchManager.Instance.OnMatchLaunched -= HandleMatchLaunched;
            }

            if (Instance == this)
            {
                Instance = null;
            }
        }
        #endregion

        #region Input & Cursor Routing
        private void HandleKeyboardShortcuts()
        {
            var keyboard = Keyboard.current ?? InputSystem.GetDevice<Keyboard>();
            if (keyboard == null) return;

            // Emergency backup recovery hotkey in case UI/network state gets stuck
            if (keyboard.f10Key.wasPressedThisFrame && SceneManager.GetActiveScene().name == "MainMenu")
            {
                ForceResetNetworkAndReturnToMenu("Network & Menu UI reset cleanly (F10 Backup Recovery).");
                return;
            }

            if (keyboard.escapeKey.wasPressedThisFrame)
            {
                if (Scorched.Inventory.ScorchedInputGates.IsInventoryOpen ||
                    Scorched.Inventory.ScorchedInputGates.LastUiClosedFrame == Time.frameCount)
                {
                    return;
                }

                bool isNetworkActive = NetworkManager.Singleton != null && NetworkManager.Singleton.IsListening;

                if (_isLoadingScreenOpen || _isRoomWaitingOpen || Scorched.Inventory.ScorchedInputGates.IsMatchEnded)
                {
                    return;
                }

                if (_isPauseMenuOpen)
                {
                    ResumeGame();
                }
                else if (isNetworkActive && !_isMainMenuOpen)
                {
                    ShowPauseMenu();
                }
                else if (_isMainMenuOpen)
                {
                    if (_settingsPanel != null && _settingsPanel.activeSelf && _settingsController != null && _settingsController.IsListeningForKey)
                    {
                        return;
                    }
                    // If in a sub-dialog, return to main panel
                    if (_createRoomPanel.activeSelf || _lobbyPanel.activeSelf || _settingsPanel.activeSelf)
                    {
                        ShowPanel(_mainMenuPanel);
                        if (LANRoomDiscovery.Instance != null)
                        {
                            LANRoomDiscovery.Instance.StopListening();
                        }
                        ScorchedRoomDirectory.Instance?.StopPollingRooms();
                    }
                }
            }
        }

        private void EnforceCursorState()
        {
            if (IsMenuOpen)
            {
                if (Cursor.lockState != CursorLockMode.None)
                {
                    Cursor.lockState = CursorLockMode.None;
                    Cursor.visible = true;
                }
            }
        }
        #endregion

        #region Screen Navigation & Visibility
        private void RestoreOverlayRootInteractive()
        {
            if (_rootCanvas != null && !_rootCanvas.enabled)
            {
                _rootCanvas.enabled = true;
            }
            if (_overlayRoot != null)
            {
                if (!_overlayRoot.activeSelf)
                {
                    _overlayRoot.SetActive(true);
                }
                var cg = _overlayRoot.GetComponent<CanvasGroup>();
                if (cg != null)
                {
                    cg.alpha = 1f;
                    cg.interactable = true;
                    cg.blocksRaycasts = true;
                }
            }
            Cursor.lockState = CursorLockMode.None;
            Cursor.visible = true;
        }

        public void ShowMainMenu()
        {
            _isMainMenuOpen = true;
            _isPauseMenuOpen = false;
            _isRoomWaitingOpen = false;
            _isLoadingScreenOpen = false;

            RestoreOverlayRootInteractive();
            ShowPanel(_mainMenuPanel);

            if (LANRoomDiscovery.Instance != null)
            {
                LANRoomDiscovery.Instance.StopListening();
            }
            ScorchedRoomDirectory.Instance?.StopPollingRooms();
            SyncMenuBackdropCamera();
        }

        public void ShowRoomWaiting()
        {
            _isMainMenuOpen = false;
            _isPauseMenuOpen = false;
            _isRoomWaitingOpen = true;
            _isLoadingScreenOpen = false;

            RestoreOverlayRootInteractive();
            ShowPanel(_roomWaitingPanel);

            if (LANRoomDiscovery.Instance != null)
            {
                LANRoomDiscovery.Instance.StopListening();
            }
            ScorchedRoomDirectory.Instance?.StopPollingRooms();

            RefreshRoomWaitingUI();
            SyncMenuBackdropCamera();
        }

        public void ShowLoadingScreen()
        {
            _isMainMenuOpen = false;
            _isPauseMenuOpen = false;
            _isRoomWaitingOpen = false;
            _isLoadingScreenOpen = true;
            _loadingVisualProgress = 0.08f;
            _loadingTipIndex = UnityEngine.Random.Range(0, LoadingTips.Length);
            _nextLoadingTipTime = Time.realtimeSinceStartup + 4.0f;

            if (_loadingBgSprite == null)
            {
                _loadingBgSprite = Resources.Load<Sprite>("UI/loading_screen_scorched");
                if (_loadingBgImage != null && _loadingBgSprite != null)
                {
                    _loadingBgImage.sprite = _loadingBgSprite;
                    _loadingBgImage.color = Color.white;
                }
            }

            RestoreOverlayRootInteractive();
            ShowPanel(_loadingScreenPanel);

            UpdateLoadingScreenVisuals();
            SyncMenuBackdropCamera();
        }

        public void OpenCreateRoom()
        {
            _isMainMenuOpen = true;
            RestoreOverlayRootInteractive();
            ShowPanel(_createRoomPanel);
            RefreshAdapterReadouts();
            if (_createRoomStatusText != null) _createRoomStatusText.text = string.Empty;
        }

        public void OpenLobby()
        {
            _isMainMenuOpen = true;
            RestoreOverlayRootInteractive();
            ShowPanel(_lobbyPanel);
            RefreshAdapterReadouts();
            if (LANRoomDiscovery.Instance != null)
            {
                LANRoomDiscovery.Instance.StartListening();
            }
            if (_lobbyStatusText != null)
            {
                _lobbyStatusText.text = "Scanning Global Cloud Relay Directory + Local LAN (UDP 47777)...";
            }
            ScorchedRoomDirectory.EnsureInstance().StartPollingRooms();
        }

        private void RefreshAdapterReadouts()
        {
            ushort port = 7777;
            string portStr = _directPortInput != null ? _directPortInput.text : PlayerPrefs.GetString("Scorched_LastPort", "7777");
            ushort.TryParse(portStr, out port);
            if (port == 0) port = 7777;

            string summary = ScorchedNetworkConnectionManager.FormatLocalAdapterSummary(port);
            if (_lobbyAdaptersInfoText != null)
            {
                _lobbyAdaptersInfoText.text = $"LOCAL ADAPTERS: {summary}";
            }
        }

        private void HandleNetworkConnectionStatus(string statusMsg)
        {
            if (_createRoomStatusText != null && _createRoomPanel != null && _createRoomPanel.activeSelf)
            {
                _createRoomStatusText.text = statusMsg;
            }
            if (_lobbyStatusText != null && _lobbyPanel != null && _lobbyPanel.activeSelf)
            {
                _lobbyStatusText.text = statusMsg;
            }
        }

        public Scorched.Survival.WeatherAnomalyMode CurrentWeatherMode => _selectedWeatherMode;
        public Scorched.Combat.GameMode SelectedGameMode => _selectedGameMode;
        public int SelectedMaxPlayers => _selectedMaxPlayers;

        public void CycleWeatherProtocolFromLobby()
        {
            if (_selectedGameMode == Scorched.Combat.GameMode.PvE)
            {
                SelectWeatherMode(Scorched.Survival.WeatherAnomalyMode.MonsoonDeluge);
                return;
            }
            var fb = ScorchedFirebaseManager.Instance;
            if (fb != null && !fb.IsMonsoonDelugeUnlocked())
            {
                SelectWeatherMode(Scorched.Survival.WeatherAnomalyMode.SolarDrought);
                fb.NotifyLockedModeToast(fb.GetMonsoonLockRequirementText());
                ScorchedProgressionUIManager.Instance?.RefreshLobbyHubData();
                return;
            }
            Scorched.Survival.WeatherAnomalyMode next = _selectedWeatherMode switch
            {
                Scorched.Survival.WeatherAnomalyMode.SolarDrought => Scorched.Survival.WeatherAnomalyMode.MonsoonDeluge,
                Scorched.Survival.WeatherAnomalyMode.MonsoonDeluge => Scorched.Survival.WeatherAnomalyMode.Random,
                _ => Scorched.Survival.WeatherAnomalyMode.SolarDrought
            };
            SelectWeatherMode(next);
            ScorchedProgressionUIManager.Instance?.RefreshLobbyHubData();
        }

        public void SelectQuickPresetFromLobby(Scorched.Combat.GameMode mode, int maxPlayers, bool openCreateRoom)
        {
            var fb = ScorchedFirebaseManager.Instance;
            if (mode == Scorched.Combat.GameMode.PvE && fb != null && !fb.IsPveModeUnlocked())
            {
                string lockMsg = fb.GetPveLockRequirementText();
                fb.NotifyLockedModeToast(lockMsg);
                if (_createRoomStatusText != null) _createRoomStatusText.text = $"<color=#FF7755>{lockMsg}</color>";
                return;
            }

            var prevMode = _selectedGameMode;
            _selectedGameMode = mode;
            _selectedMaxPlayers = mode == Scorched.Combat.GameMode.PvE ? 8 : Mathf.Clamp(maxPlayers, 2, 8);
            if (mode == Scorched.Combat.GameMode.PvE)
            {
                _selectedWeatherMode = Scorched.Survival.WeatherAnomalyMode.MonsoonDeluge;
            }
            else if (prevMode == Scorched.Combat.GameMode.PvE)
            {
                _selectedWeatherMode = _nonPveWeatherMode;
            }

            if (_selectedGameMode != Scorched.Combat.GameMode.PvE && fb != null && !fb.IsMonsoonDelugeUnlocked())
            {
                _selectedWeatherMode = Scorched.Survival.WeatherAnomalyMode.SolarDrought;
                _nonPveWeatherMode = Scorched.Survival.WeatherAnomalyMode.SolarDrought;
            }

            UpdateGameModeDisplay();
            UpdateWeatherModeDisplay();
            ScorchedProgressionUIManager.Instance?.RefreshLobbyHubData();
            if (openCreateRoom)
            {
                OpenCreateRoom();
            }
        }

        public void ReturnToMainMenuBackdropIfSubPanelOpen()
        {
            if ((_createRoomPanel != null && _createRoomPanel.activeSelf) ||
                (_lobbyPanel != null && _lobbyPanel.activeSelf) ||
                (_settingsPanel != null && _settingsPanel.activeSelf))
            {
                ShowPanel(_mainMenuPanel);
            }
        }

        public void OpenSettings()
        {
            RestoreOverlayRootInteractive();
            ScorchedProgressionUIManager.Instance?.CloseAllModals();
            RefreshSettingsAccountUI();
            ShowPanel(_settingsPanel);
        }

        private void RefreshSettingsAccountUI()
        {
            _settingsController?.RefreshAccountDisplay();
        }

        public void ShowPauseMenu()
        {
            _isPauseMenuOpen = true;
            _isMainMenuOpen = false;
            _isRoomWaitingOpen = false;
            _isLoadingScreenOpen = false;

            RestoreOverlayRootInteractive();
            ShowPanel(_pauseMenuPanel);

            UpdatePauseMenuTelemetry();
        }

        public void ResumeGame()
        {
            bool inMainMenuScene = SceneManager.GetActiveScene().name == "MainMenu";
            bool netListening = NetworkManager.Singleton != null &&
                                NetworkManager.Singleton.IsListening &&
                                !NetworkManager.Singleton.ShutdownInProgress &&
                                !IsIntentionalDisconnectActive;
            if (inMainMenuScene || !netListening)
            {
                ShowMainMenu();
                return;
            }
            if (_isPauseMenuOpen || (_settingsPanel != null && _settingsPanel.activeSelf))
            {
                Scorched.Audio.ScorchedAudioManager.Instance?.PlayUIClose();
            }
            HideAllMenus();
        }

        public void CloseOrHideAllMainMenuOverlays()
        {
            if (SceneManager.GetActiveScene().name == "MainMenu")
            {
                var matchMgr = Scorched.Combat.NetworkMatchManager.Instance;
                bool netListening = NetworkManager.Singleton != null &&
                                    NetworkManager.Singleton.IsListening &&
                                    !NetworkManager.Singleton.ShutdownInProgress &&
                                    !IsIntentionalDisconnectActive;
                if (!netListening)
                {
                    ShowMainMenu();
                    return;
                }
                if (matchMgr != null && matchMgr.IsWaitingInRoom)
                {
                    ShowRoomWaiting();
                    return;
                }
                if (matchMgr != null && matchMgr.IsSynchronizedLoading)
                {
                    ShowLoadingScreen();
                    return;
                }
            }

            HideAllMenus();
            if (_overlayRoot != null)
            {
                var cg = _overlayRoot.GetComponent<CanvasGroup>();
                if (cg != null)
                {
                    cg.blocksRaycasts = false;
                    cg.interactable = false;
                }
                _overlayRoot.SetActive(false);
            }
            if (_menuBackdropCamera != null)
            {
                _menuBackdropCamera.enabled = false;
                if (_menuBackdropCamera.gameObject != null)
                {
                    _menuBackdropCamera.gameObject.SetActive(false);
                }
            }
        }

        public void HideAllMenus()
        {
            if (SceneManager.GetActiveScene().name == "MainMenu")
            {
                var matchMgr = Scorched.Combat.NetworkMatchManager.Instance;
                bool netListening = NetworkManager.Singleton != null &&
                                    NetworkManager.Singleton.IsListening &&
                                    !NetworkManager.Singleton.ShutdownInProgress &&
                                    !IsIntentionalDisconnectActive;
                if (!netListening)
                {
                    ShowMainMenu();
                    return;
                }
                if (matchMgr != null && matchMgr.IsWaitingInRoom)
                {
                    ShowRoomWaiting();
                    return;
                }
                if (matchMgr != null && matchMgr.IsSynchronizedLoading)
                {
                    ShowLoadingScreen();
                    return;
                }
            }

            _isMainMenuOpen = false;
            _isPauseMenuOpen = false;
            _isRoomWaitingOpen = false;
            _isLoadingScreenOpen = false;
            Scorched.Inventory.ScorchedInputGates.ResetGameplayInventoryGates();

            if (_overlayRoot != null) _overlayRoot.SetActive(false);
            if (_mainMenuPanel != null) _mainMenuPanel.SetActive(false);
            if (_createRoomPanel != null) _createRoomPanel.SetActive(false);
            if (_lobbyPanel != null) _lobbyPanel.SetActive(false);
            if (_roomWaitingPanel != null) _roomWaitingPanel.SetActive(false);
            if (_loadingScreenPanel != null) _loadingScreenPanel.SetActive(false);
            if (_settingsPanel != null) _settingsPanel.SetActive(false);
            if (_pauseMenuPanel != null) _pauseMenuPanel.SetActive(false);

            Cursor.lockState = CursorLockMode.Locked;
            Cursor.visible = false;
            ScorchedProgressionUIManager.Instance?.SetHeaderVisible(false);
            if (SceneManager.GetActiveScene().name == "MainMenu")
            {
                SyncMenuBackdropCamera();
            }
        }

        public void TogglePauseMenu()
        {
            if (_isPauseMenuOpen)
            {
                ResumeGame();
            }
            else
            {
                ShowPauseMenu();
            }
        }

        private void ShowPanel(GameObject panelToShow)
        {
            bool wasSubPanelOpen = (_createRoomPanel != null && _createRoomPanel.activeSelf) ||
                                   (_lobbyPanel != null && _lobbyPanel.activeSelf) ||
                                   (_settingsPanel != null && _settingsPanel.activeSelf) ||
                                   (_pauseMenuPanel != null && _pauseMenuPanel.activeSelf);

            bool openingSubPanel = panelToShow != null &&
                                   (panelToShow == _createRoomPanel || panelToShow == _lobbyPanel ||
                                    panelToShow == _settingsPanel || panelToShow == _pauseMenuPanel) &&
                                   !panelToShow.activeSelf;

            if (panelToShow != _mainMenuPanel)
            {
                ScorchedProgressionUIManager.Instance?.CloseAllModals();
            }

            if (_mainMenuPanel != null) _mainMenuPanel.SetActive(_mainMenuPanel == panelToShow);
            if (_createRoomPanel != null) _createRoomPanel.SetActive(_createRoomPanel == panelToShow);
            if (_lobbyPanel != null) _lobbyPanel.SetActive(_lobbyPanel == panelToShow);
            if (_roomWaitingPanel != null) _roomWaitingPanel.SetActive(_roomWaitingPanel == panelToShow);
            if (_loadingScreenPanel != null) _loadingScreenPanel.SetActive(_loadingScreenPanel == panelToShow);
            if (_settingsPanel != null) _settingsPanel.SetActive(_settingsPanel == panelToShow);
            if (_pauseMenuPanel != null) _pauseMenuPanel.SetActive(_pauseMenuPanel == panelToShow);

            if (openingSubPanel)
            {
                Scorched.Audio.ScorchedAudioManager.Instance?.PlayUIOpen();
            }
            else if (wasSubPanelOpen && (panelToShow == _mainMenuPanel || panelToShow == null))
            {
                Scorched.Audio.ScorchedAudioManager.Instance?.PlayUIClose();
            }

            bool showTopCommandBar = panelToShow == _mainMenuPanel || panelToShow == _createRoomPanel || panelToShow == _lobbyPanel || panelToShow == _settingsPanel;
            ScorchedProgressionUIManager.Instance?.SetHeaderVisible(showTopCommandBar);
            ScorchedProgressionUIManager.Instance?.SetLobbyHubAllowed(panelToShow == _mainMenuPanel);
        }
        #endregion

        #region Match Actions: Host, Join, Disconnect, Quit
        private bool TryBeginConnectionTransition(string sourceAction, Text statusLabel = null)
        {
            if (_isConnectionTransitionBusy || _isConnectingAsClient ||
                (ScorchedNetworkConnectionManager.Instance != null && ScorchedNetworkConnectionManager.Instance.IsBusy))
            {
                if (statusLabel != null)
                {
                    statusLabel.text = "<color=#F5A623>Connection already in progress — please wait or click RESET NET.</color>";
                }
                Debug.LogWarning($"[MainMenu] Ignored rapid duplicate click on {sourceAction} while connection transition is active.");
                return false;
            }

            if (IsIntentionalDisconnectActive)
            {
                if (statusLabel != null)
                {
                    statusLabel.text = "<color=#F5A623>Resetting previous session... try again in a moment.</color>";
                }
                return false;
            }

            _isConnectionTransitionBusy = true;
            _connectionTransitionStartedRealtime = Time.realtimeSinceStartup;
            SetConnectionActionButtonsInteractable(false);
            return true;
        }

        private void EndConnectionTransition()
        {
            _isConnectionTransitionBusy = false;
            _connectionTransitionStartedRealtime = -1f;
            SetConnectionActionButtonsInteractable(true);
        }

        private void SetConnectionActionButtonsInteractable(bool interactable)
        {
            if (_createLanBtn != null) _createLanBtn.interactable = interactable;
            if (_createOnlineBtn != null) _createOnlineBtn.interactable = interactable;
            if (_lobbyRelayJoinBtn != null) _lobbyRelayJoinBtn.interactable = interactable;
            if (_lobbyDirectJoinBtn != null) _lobbyDirectJoinBtn.interactable = interactable;
        }

        public void ForceResetNetworkAndReturnToMenu(string statusBanner = null)
        {
            Debug.Log("[MainMenu] Running ForceResetNetworkAndReturnToMenu backup recovery...");

            if (_connectCoroutine != null)
            {
                StopCoroutine(_connectCoroutine);
                _connectCoroutine = null;
            }

            _isConnectingAsClient = false;
            _isConnectionTransitionBusy = false;
            _connectionTransitionStartedRealtime = -1f;

            // Destroy any leaked local player objects or gameplay HUD that shouldn't exist in MainMenu
            if (SceneManager.GetActiveScene().name == "MainMenu")
            {
                var huds = FindObjectsByType<ScorchedHUDController>(FindObjectsInactive.Include);
                for (int i = 0; i < huds.Length; i++)
                {
                    if (huds[i] != null) Destroy(huds[i].gameObject);
                }
                var l4dHuds = FindObjectsByType<L4DHUDManager>(FindObjectsInactive.Include);
                for (int i = 0; i < l4dHuds.Length; i++)
                {
                    if (l4dHuds[i] != null) Destroy(l4dHuds[i].gameObject);
                }
            }

            if (LANRoomDiscovery.Instance != null)
            {
                LANRoomDiscovery.Instance.StopAdvertising();
                LANRoomDiscovery.Instance.StopListening();
            }
            ScorchedRoomDirectory.Instance?.StopPublishingRoom();
            ScorchedRoomDirectory.Instance?.StopPollingRooms();

            ScorchedNetworkConnectionManager.Instance?.ClearSessionMetadata();
            Scorched.Combat.NetworkMatchManager.Instance?.ResetPreMatchStateOnDisconnect();

            Scorched.Inventory.ScorchedInputGates.ResetGameplayInventoryGates();
            Scorched.Inventory.ScorchedInputGates.IsMatchEnded = false;

            var netManager = NetworkManager.Singleton;
            if (netManager != null && netManager.IsListening)
            {
                var connHandler = netManager.GetComponent<NetworkConnectionHandler>();
                if (connHandler != null)
                {
                    connHandler.TerminateSession();
                }
                else
                {
                    netManager.Shutdown();
                }
            }

            SetConnectionActionButtonsInteractable(true);
            ShowMainMenu();
            ScorchedProgressionUIManager.Instance?.RefreshAllUI();

            if (!string.IsNullOrEmpty(statusBanner))
            {
                if (_lobbyStatusText != null) _lobbyStatusText.text = $"<color=#3AEB3A>{statusBanner}</color>";
                if (_createRoomStatusText != null) _createRoomStatusText.text = $"<color=#3AEB3A>{statusBanner}</color>";
            }
        }

        private bool ValidateCurrentModeAndWeatherUnlocked(Text statusText)
        {
            var fb = ScorchedFirebaseManager.Instance;
            if (fb == null) return true;

            if (_selectedGameMode == Scorched.Combat.GameMode.PvE && !fb.IsPveModeUnlocked())
            {
                string msg = fb.GetPveLockRequirementText();
                fb.NotifyLockedModeToast(msg);
                if (statusText != null) statusText.text = $"<color=#FF5555>{msg}</color>";
                return false;
            }
            if (_selectedGameMode != Scorched.Combat.GameMode.PvE &&
                _selectedWeatherMode != Scorched.Survival.WeatherAnomalyMode.SolarDrought &&
                !fb.IsMonsoonDelugeUnlocked())
            {
                string msg = fb.GetMonsoonLockRequirementText();
                fb.NotifyLockedModeToast(msg);
                if (statusText != null) statusText.text = $"<color=#FF5555>{msg}</color>";
                _selectedWeatherMode = Scorched.Survival.WeatherAnomalyMode.SolarDrought;
                UpdateWeatherModeDisplay();
                return false;
            }
            return true;
        }

        public void ExecuteHostRoom()
        {
            if (!ValidateCurrentModeAndWeatherUnlocked(_createRoomStatusText)) return;
            if (!TryBeginConnectionTransition("ExecuteHostRoom", _createRoomStatusText)) return;
            try
            {
            Scorched.Audio.ScorchedAudioManager.Instance?.PlayRoomCreationSFX();
            string roomName = _roomNameInput != null ? _roomNameInput.text : "Scorched Match";
            if (string.IsNullOrWhiteSpace(roomName)) roomName = "Scorched Match #1";

            string portStr = PlayerPrefs.GetString("Scorched_LastPort", "7777");
            if (!ushort.TryParse(portStr, out ushort port) || port == 0) port = 7777;

            int maxPlayers = _selectedGameMode == Scorched.Combat.GameMode.PvE
                ? 8
                : ((_selectedGameMode == Scorched.Combat.GameMode.FreeForAll ||
                    _selectedGameMode == Scorched.Combat.GameMode.RankedFreeForAll) ? 8 : _selectedMaxPlayers);

            PlayerPrefs.SetString("Scorched_LastRoomName", roomName);
            PlayerPrefs.SetString("Scorched_LastPort", port.ToString());
            PlayerPrefs.Save();

            var matchSettings = ScorchedMatchSettings.EnsureInstance();
            matchSettings.ConfigureForHostLAN(roomName, _selectedGameMode, maxPlayers, _selectedWeatherMode, port);

            // 1. Configure transport port & listen address across all adapters (Wi-Fi / Ethernet 0.0.0.0)
            var netManager = NetworkManager.Singleton;
            if (netManager != null)
            {
                var connMgr = ScorchedNetworkConnectionManager.EnsureInstance();
                connMgr.ConfigureLanHostTransport(netManager, port, maxPlayers);

                string lanIp = ScorchedNetworkConnectionManager.GetPrimaryLanIp();

                // 2. Configure game mode and arm Pre-Match Tactical Staging Room BEFORE Host starts
                if (Scorched.Combat.NetworkMatchManager.Instance != null)
                {
                    Scorched.Combat.NetworkMatchManager.Instance.SetGameMode(_selectedGameMode);
                    Scorched.Combat.NetworkMatchManager.Instance.ArmPreMatchLobbyForNextHost(
                        roomName,
                        maxPlayers,
                        _selectedGameMode,
                        $"LAN IP: {lanIp}:{port}",
                        _selectedWeatherMode);
                }

                // 3. Start advertising room on LAN (UDP 47777)
                if (LANRoomDiscovery.Instance != null)
                {
                    LANRoomDiscovery.Instance.StartAdvertising(roomName, port, maxPlayers, _selectedGameMode, 1);
                }

                // 4. Start Host and open Tactical Staging Room so players can join & Ready Up before deployment!
                Debug.Log($"[MainMenu] Hosting LAN/Direct room '{roomName}' [{_selectedGameMode}] bound to 0.0.0.0:{port} (Max: {maxPlayers})...");
                if (netManager.StartHost())
                {
                    ScorchedRoomDirectory.EnsureInstance().StartPublishingRoom(
                        roomName,
                        _selectedGameMode,
                        _selectedWeatherMode,
                        maxPlayers,
                        false,
                        string.Empty,
                        $"{lanIp}:{port}",
                        1);

                    ShowRoomWaiting();
                }
                else
                {
                    Scorched.Combat.NetworkMatchManager.Instance?.ResetPreMatchStateOnDisconnect();
                    Debug.LogError($"[MainMenu] Failed to start Host on port {port}. Is another instance already using UDP port {port}?");
                    if (_createRoomStatusText != null)
                    {
                        _createRoomStatusText.text = $"<color=#FF5555>Failed to bind UDP port {port}. Port already in use.</color>";
                    }
                    if (LANRoomDiscovery.Instance != null)
                    {
                        LANRoomDiscovery.Instance.StopAdvertising();
                    }
                }
            }
            else
            {
                Debug.LogError("[MainMenu] NetworkManager.Singleton is null! Cannot start host.");
            }
            }
            finally
            {
                EndConnectionTransition();
            }
        }

        public async void ExecuteHostOnlineRelay()
        {
            if (!ValidateCurrentModeAndWeatherUnlocked(_createRoomStatusText)) return;
            if (!TryBeginConnectionTransition("ExecuteHostOnlineRelay", _createRoomStatusText)) return;
            try
            {
            Scorched.Audio.ScorchedAudioManager.Instance?.PlayRoomCreationSFX();
            var netManager = NetworkManager.Singleton;
            if (netManager == null)
            {
                if (_createRoomStatusText != null) _createRoomStatusText.text = "<color=#FF5555>NetworkManager missing in active scene.</color>";
                return;
            }

            string roomName = _roomNameInput != null ? _roomNameInput.text : "Scorched Match";
            if (string.IsNullOrWhiteSpace(roomName)) roomName = "Scorched Match #1";
            int maxPlayers = _selectedGameMode == Scorched.Combat.GameMode.PvE ? 8 : _selectedMaxPlayers;

            PlayerPrefs.SetString("Scorched_LastRoomName", roomName);
            PlayerPrefs.Save();

            var matchSettings = ScorchedMatchSettings.EnsureInstance();
            matchSettings.ConfigureForHostRelay(roomName, _selectedGameMode, maxPlayers, _selectedWeatherMode);

            if (LANRoomDiscovery.Instance != null)
            {
                LANRoomDiscovery.Instance.StopAdvertising();
                LANRoomDiscovery.Instance.StopListening();
            }
            ScorchedRoomDirectory.Instance?.StopPublishingRoom();
            ScorchedRoomDirectory.Instance?.StopPollingRooms();

            if (_createRoomStatusText != null)
            {
                _createRoomStatusText.text = "<color=#F5A623>Allocating Unity Relay session...</color>";
            }

            if (Scorched.Combat.NetworkMatchManager.Instance != null)
            {
                Scorched.Combat.NetworkMatchManager.Instance.SetGameMode(_selectedGameMode);
                Scorched.Combat.NetworkMatchManager.Instance.ArmPreMatchLobbyForNextHost(
                    roomName,
                    maxPlayers,
                    _selectedGameMode,
                    "ALLOCATING RELAY...",
                    _selectedWeatherMode);
            }

            var connMgr = ScorchedNetworkConnectionManager.EnsureInstance();
            string joinCode = await connMgr.HostOnlineRelayAsync(netManager, maxPlayers, _selectedGameMode);
            if (!string.IsNullOrEmpty(joinCode))
            {
                GUIUtility.systemCopyBuffer = joinCode;
                Scorched.Combat.NetworkMatchManager.Instance?.SetRoomEndpointInfo($"RELAY CODE: {joinCode}");
                if (_createRoomStatusText != null)
                {
                    _createRoomStatusText.text = "<color=#F5A623>Publishing room directory to Cloud & LAN...</color>";
                }

                string lanFallback = $"{ScorchedNetworkConnectionManager.GetPrimaryLanIp()}:7777";
                if (LANRoomDiscovery.Instance != null)
                {
                    LANRoomDiscovery.Instance.StartAdvertising(roomName, 7777, maxPlayers, _selectedGameMode, 1);
                }

                await ScorchedRoomDirectory.EnsureInstance().StartPublishingRoomAsync(
                    roomName,
                    _selectedGameMode,
                    _selectedWeatherMode,
                    maxPlayers,
                    true,
                    joinCode,
                    lanFallback,
                    1);

                ShowRoomWaiting();
            }
            else
            {
                Scorched.Combat.NetworkMatchManager.Instance?.ResetPreMatchStateOnDisconnect();
                if (_createRoomStatusText != null)
                {
                    string err = !string.IsNullOrWhiteSpace(connMgr.LastErrorMessage)
                        ? connMgr.LastErrorMessage
                        : "Online Relay unavailable. Try Host LAN / Direct IP.";
                    _createRoomStatusText.text = $"<color=#FF5555>{err}</color>";
                }
            }
            }
            finally
            {
                EndConnectionTransition();
            }
        }

        public void ExecuteJoinRelayCode()
        {
            string code = _relayJoinCodeInput != null ? _relayJoinCodeInput.text.Trim().ToUpperInvariant() : string.Empty;
            ExecuteJoinRelayCodeDirect(code);
        }

        public void JoinOnlineRelayByCode(string rawCode)
        {
            ExecuteJoinRelayCodeDirect(rawCode);
        }

        private static string SanitizeRelayCode(string rawCode)
        {
            if (string.IsNullOrWhiteSpace(rawCode)) return string.Empty;
            string s = System.Text.RegularExpressions.Regex.Replace(rawCode, "<.*?>", string.Empty);
            s = s.Replace("[RELAY]", string.Empty).Replace("RELAY CODE:", string.Empty).Trim().ToUpperInvariant();
            if (s.Length > 6)
            {
                var tokens = s.Split(new[] { ' ', '|', ':' }, StringSplitOptions.RemoveEmptyEntries);
                for (int i = tokens.Length - 1; i >= 0; i--)
                {
                    if (tokens[i].Length >= 6 && tokens[i].Length <= 8)
                    {
                        return tokens[i];
                    }
                }
            }
            return s;
        }

        public async void ExecuteJoinRelayCodeDirect(string rawCode)
        {
            if (!TryBeginConnectionTransition("ExecuteJoinRelayCodeDirect", _lobbyStatusText)) return;
            try
            {
            var netManager = NetworkManager.Singleton;
            if (netManager == null)
            {
                if (_lobbyStatusText != null) _lobbyStatusText.text = "<color=#FF5555>NetworkManager missing in active scene.</color>";
                return;
            }

            string code = SanitizeRelayCode(rawCode);
            if (_relayJoinCodeInput != null && !string.IsNullOrEmpty(code))
            {
                _relayJoinCodeInput.text = code;
            }

            if (code.Length < 4)
            {
                if (_lobbyStatusText != null) _lobbyStatusText.text = "<color=#FF5555>Enter a valid 6-character Relay Join Code.</color>";
                return;
            }

            PlayerPrefs.SetString("Scorched_LastRelayCode", code);
            PlayerPrefs.Save();

            var matchSettings = ScorchedMatchSettings.EnsureInstance();
            matchSettings.ConfigureForJoinRelay(code);

            if (LANRoomDiscovery.Instance != null)
            {
                LANRoomDiscovery.Instance.StopListening();
            }
            ScorchedRoomDirectory.Instance?.StopPollingRooms();

            _isConnectingAsClient = true;
            if (_lobbyStatusText != null)
            {
                _lobbyStatusText.text = $"Connecting to Online Relay <color=#F5A623>{code}</color>...";
            }

            var connMgr = ScorchedNetworkConnectionManager.EnsureInstance();
            bool ok = await connMgr.JoinOnlineRelayAsync(netManager, code);
            if (!ok)
            {
                if (_connectCoroutine != null)
                {
                    StopCoroutine(_connectCoroutine);
                    _connectCoroutine = null;
                }
                _isConnectingAsClient = false;
                EndConnectionTransition();
                if (_lobbyStatusText != null)
                {
                    _lobbyStatusText.text = $"<color=#FF5555>{connMgr.LastErrorMessage}</color>";
                }
                if (LANRoomDiscovery.Instance != null)
                {
                    LANRoomDiscovery.Instance.StartListening();
                }
                ScorchedRoomDirectory.Instance?.StartPollingRooms();
            }
            }
            finally
            {
                if (!_isConnectingAsClient)
                {
                    EndConnectionTransition();
                }
            }
        }

        public void ExecuteJoinPublishedRoom(PublishedRoomEntry room)
        {
            if (room == null) return;

            var fb = ScorchedFirebaseManager.Instance;
            if (fb != null)
            {
                string eng = (room.engagementMode ?? string.Empty).ToUpperInvariant();
                string wth = (room.weatherProtocol ?? string.Empty).ToUpperInvariant();
                bool roomIsPve = eng.Contains("PVE") || wth.Contains("PVE");
                bool roomIsMonsoon = !roomIsPve && (wth.Contains("MONSOON") || wth.Contains("RANDOM"));

                if (roomIsPve && !fb.IsPveModeUnlocked())
                {
                    string msg = fb.GetPveLockRequirementText();
                    fb.NotifyLockedModeToast(msg);
                    if (_lobbyStatusText != null) _lobbyStatusText.text = $"<color=#FF5555>{msg}</color>";
                    return;
                }
                if (roomIsMonsoon && !fb.IsMonsoonDelugeUnlocked())
                {
                    string msg = fb.GetMonsoonLockRequirementText();
                    fb.NotifyLockedModeToast(msg);
                    if (_lobbyStatusText != null) _lobbyStatusText.text = $"<color=#FF5555>{msg}</color>";
                    return;
                }
            }

            string cleanRelayCode = SanitizeRelayCode(room.relayJoinCode);
            if (room.isOnlineRelay && !string.IsNullOrWhiteSpace(cleanRelayCode))
            {
                if (_relayJoinCodeInput != null)
                {
                    _relayJoinCodeInput.text = cleanRelayCode;
                }
                Debug.Log($"[MainMenu] 1-Click Joining Online Relay room '{room.roomName}' (Code: {cleanRelayCode})...");
                JoinOnlineRelayByCode(cleanRelayCode);
                return;
            }

            string ep = string.IsNullOrWhiteSpace(room.lanEndpoint) ? "127.0.0.1:7777" : System.Text.RegularExpressions.Regex.Replace(room.lanEndpoint, "<.*?>", string.Empty).Replace("[LAN]", string.Empty).Trim();
            string ip = "127.0.0.1";
            ushort port = 7777;
            int colon = ep.LastIndexOf(':');
            if (colon > 0)
            {
                ip = ep.Substring(0, colon).Trim();
                ushort.TryParse(ep.Substring(colon + 1).Trim(), out port);
                if (port == 0) port = 7777;
            }
            else
            {
                ip = ep;
            }

            if (_directIpInput != null) _directIpInput.text = ip;
            if (_directPortInput != null) _directPortInput.text = port.ToString();

            Debug.Log($"[MainMenu] Joining LAN room '{room.roomName}' at {ip}:{port}...");
            ConnectToEndpoint(ip, port);
        }

        public void ExecuteJoinRoom(DiscoveredRoom room)
        {
            Debug.Log($"[MainMenu] Joining room '{room.RoomName}' at {room.EndpointString}...");
            if (_directIpInput != null) _directIpInput.text = room.HostIp;
            if (_directPortInput != null) _directPortInput.text = room.Port.ToString();
            ConnectToEndpoint(room.HostIp, room.Port);
        }

        public void ExecuteDirectConnect()
        {
            string ip = _directIpInput != null ? _directIpInput.text : "127.0.0.1";
            if (string.IsNullOrWhiteSpace(ip)) ip = "127.0.0.1";

            string portStr = _directPortInput != null ? _directPortInput.text : "7777";
            if (!ushort.TryParse(portStr, out ushort port)) port = 7777;

            PlayerPrefs.SetString("Scorched_LastDirectIp", ip);
            PlayerPrefs.SetString("Scorched_LastPort", port.ToString());
            PlayerPrefs.Save();

            Debug.Log($"[MainMenu] Direct connecting to {ip}:{port}...");
            ConnectToEndpoint(ip, port);
        }

        private void ConnectToEndpoint(string ip, ushort port)
        {
            if (!TryBeginConnectionTransition("ConnectToEndpoint", _lobbyStatusText)) return;

            if (_directIpInput != null) _directIpInput.text = ip;
            if (_directPortInput != null) _directPortInput.text = port.ToString();

            var matchSettings = ScorchedMatchSettings.EnsureInstance();
            matchSettings.ConfigureForJoinLAN(ip, port);

            var netManager = NetworkManager.Singleton;
            if (netManager == null)
            {
                Debug.LogError("[MainMenu] NetworkManager.Singleton is null! Cannot connect.");
                if (_lobbyStatusText != null)
                {
                    _lobbyStatusText.text = "<color=#FF5555>NetworkManager missing in active scene.</color>";
                }
                EndConnectionTransition();
                return;
            }

            if (_connectCoroutine != null)
            {
                StopCoroutine(_connectCoroutine);
            }
            _connectCoroutine = StartCoroutine(ConnectClientCoroutine(netManager, ip, port));
        }

        public void ExecutePendingCombatConnectionAfterSceneLoad(ScorchedCrossSceneConnectionMode mode)
        {
            var settings = ScorchedMatchSettings.Instance;
            var netManager = NetworkManager.Singleton;
            if (netManager != null && netManager.IsListening)
            {
                // Already started in MainMenu before NGO SceneManager loaded Level 0!
                CloseOrHideAllMainMenuOverlays();
                return;
            }

            switch (mode)
            {
                case ScorchedCrossSceneConnectionMode.HostLAN:
                    ExecuteHostRoom();
                    break;
                case ScorchedCrossSceneConnectionMode.HostRelay:
                    ExecuteHostOnlineRelay();
                    break;
                case ScorchedCrossSceneConnectionMode.JoinLAN:
                    if (settings != null)
                    {
                        ConnectToEndpoint(settings.TargetIpAddress, settings.TargetPort);
                    }
                    break;
                case ScorchedCrossSceneConnectionMode.JoinRelay:
                    ExecuteJoinRelayCode();
                    break;
            }
        }

        private System.Collections.IEnumerator ConnectClientCoroutine(NetworkManager netManager, string ip, ushort port)
        {
            if (netManager.IsListening)
            {
                netManager.Shutdown();
            }

            while (netManager != null && (netManager.ShutdownInProgress || netManager.IsListening))
            {
                yield return null;
            }

            if (netManager == null)
            {
                yield break;
            }

            if (LANRoomDiscovery.Instance != null)
            {
                LANRoomDiscovery.Instance.StopListening();
            }

            ScorchedNetworkConnectionManager.EnsureInstance().ConfigureLanClientTransport(netManager, ip, port);

            _isConnectingAsClient = true;
            if (_lobbyStatusText != null)
            {
                _lobbyStatusText.text = $"Connecting to <color=#F5A623>{ip}:{port}</color>...";
            }

            bool started = netManager.StartClient();
            if (!started)
            {
                if (_connectCoroutine != null)
                {
                    StopCoroutine(_connectCoroutine);
                    _connectCoroutine = null;
                }
                _isConnectingAsClient = false;
                EndConnectionTransition();
                EndConnectionTransition();
                Debug.LogError($"[MainMenu] StartClient() failed for {ip}:{port}.");
                if (_lobbyStatusText != null)
                {
                    _lobbyStatusText.text = $"<color=#FF5555>Could not connect to {ip}:{port}. Check host IP/port.</color>";
                }
                if (LANRoomDiscovery.Instance != null)
                {
                    LANRoomDiscovery.Instance.StartListening();
                }
            }

            _connectCoroutine = null;
        }

        private bool _isQuittingApplication = false;
        private bool _isDisconnectingIntentionally = false;
        private float _intentionalDisconnectUntilRealtime = -1f;

        private bool IsIntentionalDisconnectActive =>
            _isDisconnectingIntentionally || (Time.realtimeSinceStartup < _intentionalDisconnectUntilRealtime);

        private void OnApplicationQuit()
        {
            _isQuittingApplication = true;
        }

        public void DisconnectSession()
        {
            if (_isQuittingApplication || !Application.isPlaying || IsIntentionalDisconnectActive) return;
            _isDisconnectingIntentionally = true;
            _intentionalDisconnectUntilRealtime = Time.realtimeSinceStartup + 1.5f;
            try
            {
                Debug.Log("[MainMenu] Disconnecting network session...");
                if (_connectCoroutine != null)
                {
                    StopCoroutine(_connectCoroutine);
                    _connectCoroutine = null;
                }
                _isConnectingAsClient = false;
                EndConnectionTransition();

                if (LANRoomDiscovery.Instance != null)
                {
                    LANRoomDiscovery.Instance.StopAdvertising();
                    LANRoomDiscovery.Instance.StopListening();
                }
                ScorchedRoomDirectory.Instance?.StopPublishingRoom();
                ScorchedRoomDirectory.Instance?.StopPollingRooms();

                ScorchedNetworkConnectionManager.Instance?.ClearSessionMetadata();
                Scorched.Combat.NetworkMatchManager.Instance?.ResetPreMatchStateOnDisconnect();
                Scorched.Inventory.ScorchedInputGates.IsMatchEnded = false;
                Scorched.Inventory.ScorchedInputGates.IsBackpackOpen = false;
                Scorched.Inventory.ScorchedInputGates.IsContainerOpen = false;
                Scorched.Inventory.ScorchedInputGates.IsExtractionOpen = false;

                var netManager = NetworkManager.Singleton;
                if (netManager != null)
                {
                    var connHandler = netManager.GetComponent<NetworkConnectionHandler>();
                    if (connHandler != null)
                    {
                        connHandler.TerminateSession();
                    }
                    else if (netManager.IsListening)
                    {
                        netManager.Shutdown();
                    }
                }

                ShowMainMenu();
                ScorchedProgressionUIManager.Instance?.RefreshAllUI();

                if (SceneManager.GetActiveScene().name != "MainMenu")
                {
                    SceneManager.LoadScene("MainMenu", LoadSceneMode.Single);
                }
            }
            finally
            {
                _isDisconnectingIntentionally = false;
            }
        }

        public void ExecuteQuit()
        {
            _isQuittingApplication = true;
            Debug.Log("[MainMenu] Exiting SCORCHED...");
            var netManager = NetworkManager.Singleton;
            if (netManager != null && netManager.IsListening)
            {
                netManager.Shutdown();
            }
            Cursor.lockState = CursorLockMode.None;
            Cursor.visible = true;
#if UNITY_EDITOR
            UnityEditor.EditorApplication.isPlaying = false;
#else
            Application.Quit();
#endif
        }
        #endregion

        #region Network Lifecycle Callbacks
        private void HandleClientConnected(ulong clientId)
        {
            var netManager = NetworkManager.Singleton;
            if (netManager != null && clientId == netManager.LocalClientId)
            {
                if (_connectCoroutine != null)
                {
                    StopCoroutine(_connectCoroutine);
                    _connectCoroutine = null;
                }
                _isConnectingAsClient = false;
                EndConnectionTransition();
                Debug.Log("[MainMenu] Local client successfully connected.");

                var matchMgr = Scorched.Combat.NetworkMatchManager.Instance;
                bool inMainMenuScene = string.Equals(SceneManager.GetActiveScene().name, "MainMenu", StringComparison.OrdinalIgnoreCase);
                if (matchMgr != null && matchMgr.IsSynchronizedLoading)
                {
                    ShowLoadingScreen();
                }
                else if (matchMgr != null && matchMgr.IsWaitingInRoom)
                {
                    ShowRoomWaiting();
                }
                else if (inMainMenuScene)
                {
                    // Guard against rapid-join / pre-RoomSync frame: never hide Main Menu overlays in MainMenu scene
                    ShowRoomWaiting();
                }
                else
                {
                    CloseOrHideAllMainMenuOverlays();
                }
            }

            if (netManager != null && netManager.IsServer)
            {
                int count = netManager.ConnectedClientsIds.Count;
                LANRoomDiscovery.Instance?.UpdatePlayerCount(count);
                bool inCombat = Scorched.Combat.NetworkMatchManager.Instance != null &&
                                Scorched.Combat.NetworkMatchManager.Instance.CurrentPreMatchPhase == Scorched.Combat.PreMatchPhase.MatchActive;
                ScorchedRoomDirectory.Instance?.UpdatePublishedRoomState(count, inCombat);
            }
        }

        private void HandlePreMatchPhaseChanged(Scorched.Combat.PreMatchPhase phase)
        {
            var netManager = NetworkManager.Singleton;
            if (netManager == null || !netManager.IsListening || IsIntentionalDisconnectActive) return;

            switch (phase)
            {
                case Scorched.Combat.PreMatchPhase.WaitingInRoom:
                    ShowRoomWaiting();
                    break;
                case Scorched.Combat.PreMatchPhase.SynchronizedLoading:
                    ShowLoadingScreen();
                    break;
                case Scorched.Combat.PreMatchPhase.MatchActive:
                    CloseOrHideAllMainMenuOverlays();
                    break;
                case Scorched.Combat.PreMatchPhase.None:
                    if (!_isPauseMenuOpen && !_isMainMenuOpen && SceneManager.GetActiveScene().name != "MainMenu")
                    {
                        CloseOrHideAllMainMenuOverlays();
                    }
                    break;
            }
        }

        private void HandleRoomStateChanged()
        {
            if (_isRoomWaitingOpen)
            {
                RefreshRoomWaitingUI();
            }
            if (_isLoadingScreenOpen)
            {
                UpdateLoadingScreenVisuals();
            }
        }

        private void HandleMatchLaunched()
        {
            Scorched.Inventory.ScorchedInputGates.ResetAll();
            CloseOrHideAllMainMenuOverlays();
            if (NetworkManager.Singleton != null && NetworkManager.Singleton.IsServer)
            {
                ScorchedRoomDirectory.Instance?.UpdatePublishedRoomState(NetworkManager.Singleton.ConnectedClientsIds.Count, true);
            }
            ScorchedHUDController.Instance?.ShowAlertBanner("MATCH LIVE — SAFE WINDOW ACTIVE (60s)", 5.5f);
        }

        private void HandleClientDisconnected(ulong clientId)
        {
            if (_isQuittingApplication || !Application.isPlaying || IsIntentionalDisconnectActive) return;
            var netManager = NetworkManager.Singleton;
            if (netManager != null && clientId == netManager.LocalClientId)
            {
                string reason = netManager.DisconnectReason;
                bool failedWhileConnecting = _isConnectingAsClient;
                if (_connectCoroutine != null)
                {
                    StopCoroutine(_connectCoroutine);
                    _connectCoroutine = null;
                }
                _isConnectingAsClient = false;
                EndConnectionTransition();

                bool isNormalShutdownReason = !string.IsNullOrWhiteSpace(reason) &&
                    (reason.IndexOf("TransportShutdown", StringComparison.OrdinalIgnoreCase) >= 0 ||
                     reason.IndexOf("NetworkConnectionManager was shutdown", StringComparison.OrdinalIgnoreCase) >= 0);

                if (isNormalShutdownReason)
                {
                    Debug.Log($"[MainMenu] Local client disconnected (normal shutdown). Reason: {reason}");
                }
                else
                {
                    Debug.LogWarning($"[MainMenu] Local client disconnected. Reason: {(string.IsNullOrWhiteSpace(reason) ? "Timed out or closed" : reason)}");
                }
                DisconnectSession();

                if ((failedWhileConnecting || (!string.IsNullOrWhiteSpace(reason) && !isNormalShutdownReason)) &&
                    SceneManager.GetActiveScene().name == "MainMenu")
                {
                    OpenLobby();
                    if (_lobbyStatusText != null)
                    {
                        string displayReason = string.IsNullOrWhiteSpace(reason)
                            ? "Connection timed out or host unreachable."
                            : reason;
                        _lobbyStatusText.text = $"<color=#FF5555>Connection failed: {displayReason}</color>";
                    }
                }
            }

            if (netManager != null && netManager.IsServer)
            {
                int count = netManager.ConnectedClientsIds.Count;
                LANRoomDiscovery.Instance?.UpdatePlayerCount(count);
                bool inCombat = Scorched.Combat.NetworkMatchManager.Instance != null &&
                                Scorched.Combat.NetworkMatchManager.Instance.CurrentPreMatchPhase == Scorched.Combat.PreMatchPhase.MatchActive;
                ScorchedRoomDirectory.Instance?.UpdatePublishedRoomState(count, inCombat);
            }
        }

        private void HandleServerStopped(bool wasHost)
        {
            if (_isQuittingApplication || !Application.isPlaying || IsIntentionalDisconnectActive) return;
            Debug.Log($"[MainMenu] Server stopped (WasHost: {wasHost}). Returning to Main Menu.");
            DisconnectSession();
        }

        private void UpdatePauseMenuTelemetry()
        {
            if (_pauseMatchInfoText == null) return;

            var netManager = NetworkManager.Singleton;
            var connMgr = ScorchedNetworkConnectionManager.Instance;
            if (netManager != null && netManager.IsListening)
            {
                string role = netManager.IsHost ? "Host" : (netManager.IsServer ? "Dedicated Server" : "Client");
                int players = netManager.ConnectedClientsIds.Count;
                string endpointLine;
                if (connMgr != null && connMgr.ActiveMode == ScorchedConnectionMode.OnlineRelay && !string.IsNullOrEmpty(connMgr.ActiveJoinCode))
                {
                    endpointLine = $"ONLINE RELAY CODE: <color=#F5A623><b>{connMgr.ActiveJoinCode}</b></color>";
                }
                else
                {
                    ushort port = connMgr != null ? connMgr.ActivePort : (ushort)7777;
                    endpointLine = $"LAN / DIRECT: <color=#3BEB3B>{ScorchedNetworkConnectionManager.GetPrimaryLanIp()}:{port}</color>";
                }
                _pauseMatchInfoText.text = $"ROLE: <b>{role}</b>  |  PLAYERS: <b>{players}/8</b>  |  STATUS: <b>CONNECTED</b>\n{endpointLine}";
            }
            else
            {
                _pauseMatchInfoText.text = "STATUS: <b>OFFLINE</b>";
            }
        }

        private void CopyCurrentConnectionInfo()
        {
            var connMgr = ScorchedNetworkConnectionManager.Instance;
            string payload;
            if (connMgr != null && connMgr.ActiveMode == ScorchedConnectionMode.OnlineRelay && !string.IsNullOrEmpty(connMgr.ActiveJoinCode))
            {
                payload = connMgr.ActiveJoinCode;
            }
            else
            {
                ushort port = connMgr != null ? connMgr.ActivePort : (ushort)7777;
                payload = $"{ScorchedNetworkConnectionManager.GetPrimaryLanIp()}:{port}";
            }

            GUIUtility.systemCopyBuffer = payload;
            if (_pauseCopyConnectionBtn != null)
            {
                var txt = _pauseCopyConnectionBtn.GetComponentInChildren<Text>();
                if (txt != null) txt.text = $"COPIED: {payload}";
            }
        }
        #endregion

        #region Lobby Dynamic Room List
        private void HandleRoomListUpdated(IReadOnlyList<DiscoveredRoom> rooms)
        {
            if (ScorchedRoomDirectory.Instance != null)
            {
                ScorchedRoomDirectory.Instance.RebuildCombinedRoomList();
                return;
            }
        }

        private void HandleCombinedRoomListUpdated(IReadOnlyList<PublishedRoomEntry> rooms)
        {
            if (_roomListContent == null) return;

            // Clear old rows
            foreach (var row in _roomRowObjects)
            {
                if (row != null) Destroy(row);
            }
            _roomRowObjects.Clear();

            int count = rooms != null ? rooms.Count : 0;
            int relayCount = 0;
            int lanCount = 0;
            if (rooms != null)
            {
                for (int i = 0; i < rooms.Count; i++)
                {
                    if (rooms[i] != null && rooms[i].isOnlineRelay) relayCount++;
                    else lanCount++;
                }
            }

            if (_lobbyStatusText != null && !_isConnectingAsClient)
            {
                _lobbyStatusText.text = count == 0
                    ? "Scanning Global Firebase Cloud Relay Directory + Local LAN (UDP 47777)..."
                    : $"Active Operations: <color=#F5A623><b>{relayCount} ONLINE RELAY</b></color>  |  <color=#3AEB3A><b>{lanCount} LOCAL LAN</b></color> — Click [JOIN] for 1-click deploy.";
            }

            if (count == 0)
            {
                var emptyLabel = CreateUIObject("EmptyNotice", _roomListContent);
                var rt = emptyLabel.GetComponent<RectTransform>();
                rt.sizeDelta = new Vector2(720f, 60f);
                var txt = emptyLabel.AddComponent<Text>();
                txt.font = _tacticalFont;
                txt.fontSize = 13;
                txt.fontStyle = FontStyle.Italic;
                txt.alignment = TextAnchor.MiddleCenter;
                txt.color = ColorTextMuted;
                txt.text = "NO ACTIVE ONLINE RELAY OR LAN OPERATIONS FOUND\nClick [CREATE ROOM] to host an Online Relay or LAN session, or enter a Relay Code / IP below.";
                _roomRowObjects.Add(emptyLabel);
                return;
            }

            // Populate unified room table (Online Relay + Local LAN)
            for (int i = 0; i < count; i++)
            {
                var room = rooms[i];
                if (room == null) continue;
                var rowGo = CreateUnifiedRoomRow(room);
                _roomRowObjects.Add(rowGo);
            }
        }

        private GameObject CreateUnifiedRoomRow(PublishedRoomEntry room)
        {
            string rowKey = room.isOnlineRelay ? room.relayJoinCode : room.lanEndpoint;
            var row = CreateUIObject($"RoomRow_{rowKey}", _roomListContent);
            var rt = row.GetComponent<RectTransform>();
            rt.sizeDelta = new Vector2(750f, 44f);

            var bg = row.AddComponent<Image>();
            bg.sprite = ProceduralUISprites.GetRoundedBoxSprite();
            bg.type = Image.Type.Sliced;
            bg.color = room.isOnlineRelay
                ? new Color(0.18f, 0.14f, 0.08f, 0.90f)
                : new Color(0.12f, 0.17f, 0.12f, 0.85f);

            var outline = row.AddComponent<Outline>();
            outline.effectColor = room.isOnlineRelay ? ColorAccentAmber : ColorBorderGreen;
            outline.effectDistance = new Vector2(1, -1);

            // Horizontal layout
            var hlg = row.AddComponent<HorizontalLayoutGroup>();
            hlg.padding = new RectOffset(16, 12, 6, 6);
            hlg.spacing = 12;
            hlg.childControlWidth = false;
            hlg.childControlHeight = true;
            hlg.childForceExpandWidth = false;
            hlg.childForceExpandHeight = true;

            // Room Name + Host Callsign
            var nameGo = CreateUIObject("Col_Name", row.transform);
            var nameRt = nameGo.GetComponent<RectTransform>();
            nameRt.sizeDelta = new Vector2(210f, 32f);
            var nameTxt = nameGo.AddComponent<Text>();
            nameTxt.font = _tacticalFont;
            nameTxt.fontSize = 12;
            nameTxt.fontStyle = FontStyle.Bold;
            nameTxt.alignment = TextAnchor.MiddleLeft;
            nameTxt.color = ColorTextWhite;
            nameTxt.supportRichText = true;
            string hostTag = !string.IsNullOrWhiteSpace(room.hostCallsign) ? $" <size=10><color=#A5B2A5>({room.hostCallsign})</color></size>" : "";
            nameTxt.text = $"{room.roomName}{hostTag}";

            // Mode & Weather Badge
            var modeGo = CreateUIObject("Col_Mode", row.transform);
            var modeRt = modeGo.GetComponent<RectTransform>();
            modeRt.sizeDelta = new Vector2(75f, 32f);
            var modeTxt = modeGo.AddComponent<Text>();
            modeTxt.font = _tacticalFont;
            modeTxt.fontSize = 10;
            modeTxt.fontStyle = FontStyle.Bold;
            modeTxt.alignment = TextAnchor.MiddleCenter;
            modeTxt.supportRichText = true;
            bool isTeam = !string.IsNullOrEmpty(room.engagementMode) && room.engagementMode.IndexOf("TEAM", StringComparison.OrdinalIgnoreCase) >= 0;
            bool isPve = !string.IsNullOrEmpty(room.engagementMode) && room.engagementMode.IndexOf("PVE", StringComparison.OrdinalIgnoreCase) >= 0;
            string weatherShort = isPve
                ? "PVE STORM"
                : (!string.IsNullOrEmpty(room.weatherProtocol) && room.weatherProtocol.IndexOf("MONSOON", StringComparison.OrdinalIgnoreCase) >= 0
                    ? "DELUGE"
                    : "DROUGHT");
            if (isPve)
            {
                modeTxt.color = new Color(0.32f, 0.90f, 0.72f);
                modeTxt.text = $"[PVE CO-OP]\n<size=9>{weatherShort}</size>";
            }
            else if (isTeam)
            {
                modeTxt.color = new Color(0.22f, 0.83f, 0.96f);
                modeTxt.text = $"[TEAM]\n<size=9>{weatherShort}</size>";
            }
            else
            {
                modeTxt.color = ColorAccentAmber;
                modeTxt.text = $"[FFA]\n<size=9>{weatherShort}</size>";
            }

            // Players
            var plyGo = CreateUIObject("Col_Players", row.transform);
            var plyRt = plyGo.GetComponent<RectTransform>();
            plyRt.sizeDelta = new Vector2(75f, 32f);
            var plyTxt = plyGo.AddComponent<Text>();
            plyTxt.font = _tacticalFont;
            plyTxt.fontSize = 12;
            plyTxt.alignment = TextAnchor.MiddleCenter;
            plyTxt.color = room.IsFull ? new Color(0.9f, 0.3f, 0.3f) : ColorActiveGreen;
            plyTxt.text = $"{room.currentPlayers} / {room.maxPlayers}";

            // Endpoint (Online Relay Code vs Local LAN IP:Port)
            var epGo = CreateUIObject("Col_Endpoint", row.transform);
            var epRt = epGo.GetComponent<RectTransform>();
            epRt.sizeDelta = new Vector2(150f, 32f);
            var epTxt = epGo.AddComponent<Text>();
            epTxt.font = _tacticalFont;
            epTxt.fontSize = 11;
            epTxt.alignment = TextAnchor.MiddleLeft;
            epTxt.supportRichText = true;
            if (room.isOnlineRelay && !string.IsNullOrEmpty(room.relayJoinCode))
            {
                epTxt.color = ColorAccentAmber;
                epTxt.text = $"<b>[RELAY]</b> {room.relayJoinCode}";
            }
            else
            {
                epTxt.color = ColorTextMuted;
                epTxt.text = $"<b>[LAN]</b> {room.lanEndpoint}";
            }

            // Status
            var statGo = CreateUIObject("Col_Status", row.transform);
            var statRt = statGo.GetComponent<RectTransform>();
            statRt.sizeDelta = new Vector2(75f, 32f);
            var statTxt = statGo.AddComponent<Text>();
            statTxt.font = _tacticalFont;
            statTxt.fontSize = 11;
            statTxt.fontStyle = FontStyle.Bold;
            statTxt.alignment = TextAnchor.MiddleCenter;
            if (room.IsFull)
            {
                statTxt.color = new Color(0.9f, 0.2f, 0.2f);
                statTxt.text = "[FULL]";
            }
            else if (room.isMatchInProgress)
            {
                statTxt.color = ColorAccentAmber;
                statTxt.text = "[COMBAT]";
            }
            else
            {
                statTxt.color = ColorActiveGreen;
                statTxt.text = "[OPEN]";
            }

            // 1-Click Join Action (Supports both Online Relay & Local LAN on both Row Click and [JOIN] Button!)
            string rawRelayCode = SanitizeRelayCode(room.relayJoinCode);
            string rawEp = string.IsNullOrWhiteSpace(room.lanEndpoint)
                ? "127.0.0.1:7777"
                : System.Text.RegularExpressions.Regex.Replace(room.lanEndpoint, "<.*?>", string.Empty).Replace("[LAN]", string.Empty).Trim();
            string rawLanIp = "127.0.0.1";
            ushort rawLanPort = 7777;
            int epColon = rawEp.LastIndexOf(':');
            if (epColon > 0)
            {
                rawLanIp = rawEp.Substring(0, epColon).Trim();
                if (!ushort.TryParse(rawEp.Substring(epColon + 1).Trim(), out rawLanPort) || rawLanPort == 0)
                {
                    rawLanPort = 7777;
                }
            }
            else if (!string.IsNullOrWhiteSpace(rawEp))
            {
                rawLanIp = rawEp;
            }

            bool isOnlineRelayRoom = room.isOnlineRelay && !string.IsNullOrWhiteSpace(rawRelayCode);
            System.Action joinRowAction = () =>
            {
                if (isOnlineRelayRoom)
                {
                    if (_relayJoinCodeInput != null) _relayJoinCodeInput.text = rawRelayCode;
                    JoinOnlineRelayByCode(rawRelayCode);
                }
                else
                {
                    if (_directIpInput != null) _directIpInput.text = rawLanIp;
                    if (_directPortInput != null) _directPortInput.text = rawLanPort.ToString();
                    ConnectToEndpoint(rawLanIp, rawLanPort);
                }
            };

            var rowBtn = row.AddComponent<Button>();
            rowBtn.targetGraphic = bg;
            rowBtn.onClick.AddListener(() => joinRowAction());

            var joinBtn = CreateStyledButton("Btn_Join", row.transform, "JOIN", new Vector2(75f, 32f), () =>
            {
                joinRowAction();
            }, room.isOnlineRelay ? ColorAccentAmber : ColorActiveGreen, new Color(0.05f, 0.15f, 0.05f));

            if (room.IsFull || room.isMatchInProgress)
            {
                rowBtn.interactable = false;
                joinBtn.interactable = false;
            }

            return row;
        }
        #endregion

        #region Settings Management
        private void LoadAndApplySavedSettings()
        {
            Scorched.Settings.ScorchedSettingsManager.EnsureInitialized();
            var cur = Scorched.Settings.ScorchedSettingsManager.Current;
            ApplyPlayerSettings(cur.mouseSensitivity, cur.fieldOfView);
        }

        private void ApplyPlayerSettings(float sensitivity, float fov)
        {
            var players = FindObjectsByType<PlayerMovement>();
            foreach (var p in players)
            {
                p.ApplySettings(sensitivity, fov);
            }
        }
        #endregion

        #region Procedural UI Building
        private void EnsureEventSystem()
        {
            var es = FindAnyObjectByType<EventSystem>();
            if (es == null)
            {
                var esGo = new GameObject("EventSystem");
                es = esGo.AddComponent<EventSystem>();
                esGo.AddComponent<InputSystemUIInputModule>();
                DontDestroyOnLoad(esGo);
            }
            else
            {
                var standalone = es.GetComponent<StandaloneInputModule>();
                if (standalone != null)
                {
                    Destroy(standalone);
                }
                if (es.GetComponent<InputSystemUIInputModule>() == null)
                {
                    es.gameObject.AddComponent<InputSystemUIInputModule>();
                }
            }
        }

        private void EnsureLANDiscovery()
        {
            if (LANRoomDiscovery.Instance == null && FindAnyObjectByType<LANRoomDiscovery>() == null)
            {
                var discGo = new GameObject("LANRoomDiscovery");
                discGo.AddComponent<LANRoomDiscovery>();
            }
        }

        private void BuildTacticalUI()
        {
            // 1. Root Canvas
            var canvasGo = new GameObject("ScorchedMainMenu_Canvas");
            DontDestroyOnLoad(canvasGo);
            _rootCanvas = canvasGo.AddComponent<Canvas>();
            _rootCanvas.renderMode = RenderMode.ScreenSpaceOverlay;
            _rootCanvas.sortingOrder = 90; // High sorting order for clean overlay

            var scaler = canvasGo.AddComponent<CanvasScaler>();
            scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            scaler.referenceResolution = new Vector2(1920, 1080);
            scaler.screenMatchMode = CanvasScaler.ScreenMatchMode.MatchWidthOrHeight;
            scaler.matchWidthOrHeight = 0.5f;

            canvasGo.AddComponent<GraphicRaycaster>();

            // Fullscreen backdrop overlay (transparent passthrough so the 3D Industrial Compound & 3D Operator render clearly)
            _overlayRoot = CreateUIObject("OverlayRoot", canvasGo.transform);
            var overlayRt = _overlayRoot.GetComponent<RectTransform>();
            overlayRt.anchorMin = Vector2.zero;
            overlayRt.anchorMax = Vector2.one;
            overlayRt.sizeDelta = Vector2.zero;

            var bgImg = _overlayRoot.AddComponent<Image>();
            bgImg.sprite = ProceduralUISprites.GetSolidWhiteSprite();
            bgImg.color = Color.clear;
            bgImg.raycastTarget = false;

            // 2. Build individual screens
            BuildMainMenuScreen(_overlayRoot.transform);
            BuildCreateRoomScreen(_overlayRoot.transform);
            BuildLobbyScreen(_overlayRoot.transform);
            BuildRoomWaitingScreen(_overlayRoot.transform);
            BuildLoadingScreen(_overlayRoot.transform);
            BuildSettingsScreen(_overlayRoot.transform);
            BuildPauseMenuScreen(_overlayRoot.transform);

            var progMgr = _overlayRoot.GetComponent<ScorchedProgressionUIManager>();
            if (progMgr == null) progMgr = _overlayRoot.AddComponent<ScorchedProgressionUIManager>();
            progMgr.Initialize(_overlayRoot.transform, _tacticalFont);

            ScorchedProgressionUIManager.EnforceSafeMasksAndTextInHierarchy(_overlayRoot.transform);
        }

        private void BuildMainMenuScreen(Transform parent)
        {
            // Passive state marker only: primary navigation uses the 5-Zone Warzone Lobby Hub inside ScorchedProgressionUIManager.
            _mainMenuPanel = CreateUIObject("Screen_MainMenu", parent);
            var rt = _mainMenuPanel.GetComponent<RectTransform>();
            rt.anchorMin = Vector2.zero;
            rt.anchorMax = Vector2.one;
            rt.sizeDelta = Vector2.zero;
        }

        private void BuildCreateRoomScreen(Transform parent)
        {
            _createRoomPanel = CreateUIObject("Screen_CreateRoom", parent);
            var rt = _createRoomPanel.GetComponent<RectTransform>();
            _createRoomPanelRect = rt;
            rt.anchorMin = new Vector2(0.5f, 0.5f);
            rt.anchorMax = new Vector2(0.5f, 0.5f);
            rt.pivot = new Vector2(0.5f, 0.5f);
            rt.anchoredPosition = new Vector2(0f, -22f);
            rt.sizeDelta = new Vector2(560f, 470f);

            var bg = _createRoomPanel.AddComponent<Image>();
            ScorchedProgressionUIManager.ApplySkinnedSprite(bg, "ui_panel_glass_charcoal", Color.white);
            _createRoomPanel.AddComponent<RectMask2D>();

            // Header
            CreateModalHeader("CreateRoomHeader", _createRoomPanel.transform, "// CREATE TACTICAL ROOM", 460f);

            // Form Fields
            float curY = -70f;

            // 1. Room Name
            CreateLabel("Lbl_RoomName", _createRoomPanel.transform, "OPERATION / ROOM NAME:", new Vector2(0f, curY), 440f);
            curY -= 24f;
            _roomNameInput = CreateInputField("Inp_RoomName", _createRoomPanel.transform, PlayerPrefs.GetString("Scorched_LastRoomName", "Scorched Match #1"), new Vector2(0f, curY), 440f, 36f);

            // 2. Engagement Game Mode (Default: Free For All vs Team Match)
            curY -= 46f;
            CreateLabel("Lbl_GameMode", _createRoomPanel.transform, "OPERATIONAL ENGAGEMENT MODE:", new Vector2(0f, curY), 440f);
            curY -= 24f;

            var modeSelGo = CreateUIObject("GameModeSel", _createRoomPanel.transform);
            var modeSelRt = modeSelGo.GetComponent<RectTransform>();
            modeSelRt.anchorMin = new Vector2(0.5f, 1f);
            modeSelRt.anchorMax = new Vector2(0.5f, 1f);
            modeSelRt.pivot = new Vector2(0.5f, 1f);
            modeSelRt.anchoredPosition = new Vector2(0f, curY);
            modeSelRt.sizeDelta = new Vector2(440f, 36f);

            var modeHlg = modeSelGo.AddComponent<HorizontalLayoutGroup>();
            modeHlg.spacing = 8;
            modeHlg.childControlWidth = true;
            modeHlg.childControlHeight = true;
            modeHlg.childForceExpandWidth = true;

            _btnModeFFA = CreateStyledButton("Btn_Mode_FFA", modeSelGo.transform, "FFA", new Vector2(104f, 36f), () =>
            {
                SetSelectedGameMode(Scorched.Combat.GameMode.FreeForAll);
            }, ColorActiveGreen, new Color(0.04f, 0.16f, 0.04f));

            _btnModeRanked = CreateStyledButton("Btn_Mode_RankedFFA", modeSelGo.transform, "RANKED FFA", new Vector2(104f, 36f), () =>
            {
                SetSelectedGameMode(Scorched.Combat.GameMode.RankedFreeForAll);
            }, ColorAccentAmber, ColorButtonNormal);

            _btnModePvE = CreateStyledButton("Btn_Mode_PvE", modeSelGo.transform, "PVE", new Vector2(104f, 36f), () =>
            {
                SetSelectedGameMode(Scorched.Combat.GameMode.PvE);
            }, new Color(0.32f, 0.90f, 0.72f), ColorButtonNormal);

            _btnModeTeam = CreateStyledButton("Btn_Mode_Team", modeSelGo.transform, "TEAM 4v4", new Vector2(104f, 36f), () =>
            {
                SetSelectedGameMode(Scorched.Combat.GameMode.TeamMatch);
            }, new Color(0.25f, 0.85f, 0.98f), ColorButtonNormal);

            curY -= 40f;
            var modeInfoGo = CreateUIObject("ModeInfo", _createRoomPanel.transform);
            var modeInfoRt = modeInfoGo.GetComponent<RectTransform>();
            modeInfoRt.anchorMin = new Vector2(0.5f, 1f);
            modeInfoRt.anchorMax = new Vector2(0.5f, 1f);
            modeInfoRt.pivot = new Vector2(0.5f, 1f);
            modeInfoRt.anchoredPosition = new Vector2(0f, curY);
            modeInfoRt.sizeDelta = new Vector2(460f, 26f);

            _gameModeInfoText = modeInfoGo.AddComponent<Text>();
            _gameModeInfoText.font = _tacticalFont;
            _gameModeInfoText.fontSize = 11;
            _gameModeInfoText.alignment = TextAnchor.MiddleCenter;
            _gameModeInfoText.color = ColorActiveGreen;
            _gameModeInfoText.supportRichText = true;

            // 3. Max Combatants section (visible ONLY for Team Match: 2v2 / 3v3 / 4v4)
            _maxPlayersSectionGo = CreateUIObject("MaxPlayersSection", _createRoomPanel.transform);
            var maxSecRt = _maxPlayersSectionGo.GetComponent<RectTransform>();
            maxSecRt.anchorMin = new Vector2(0.5f, 1f);
            maxSecRt.anchorMax = new Vector2(0.5f, 1f);
            maxSecRt.pivot = new Vector2(0.5f, 1f);
            maxSecRt.anchoredPosition = new Vector2(0f, -238f);
            maxSecRt.sizeDelta = new Vector2(480f, 92f);

            CreateLabel("Lbl_MaxPlayers", _maxPlayersSectionGo.transform, "MAX COMBATANTS:", new Vector2(0f, 0f), 440f);

            var plySelGo = CreateUIObject("MaxPlayerSel", _maxPlayersSectionGo.transform);
            var plySelRt = plySelGo.GetComponent<RectTransform>();
            plySelRt.anchorMin = new Vector2(0.5f, 1f);
            plySelRt.anchorMax = new Vector2(0.5f, 1f);
            plySelRt.pivot = new Vector2(0.5f, 1f);
            plySelRt.anchoredPosition = new Vector2(0f, -24f);
            plySelRt.sizeDelta = new Vector2(440f, 34f);
            var hlg = plySelGo.AddComponent<HorizontalLayoutGroup>();
            hlg.spacing = 10;
            hlg.childControlWidth = true;
            hlg.childControlHeight = true;
            hlg.childForceExpandWidth = true;

            _maxPlayerButtons.Clear();
            int[] teamSizes = new int[] { 4, 6, 8 };
            foreach (int count in teamSizes)
            {
                int c = count;
                int half = c / 2;
                var btn = CreateStyledButton($"Btn_Count_{c}", plySelGo.transform, $"{half}v{half} ({c} Players)", new Vector2(138f, 34f), () =>
                {
                    _selectedMaxPlayers = c;
                    UpdateMaxPlayersDisplay();
                });
                _maxPlayerButtons.Add((c, btn));
            }

            var maxInfoGo = CreateUIObject("MaxInfo", _maxPlayersSectionGo.transform);
            var maxInfoRt = maxInfoGo.GetComponent<RectTransform>();
            maxInfoRt.anchorMin = new Vector2(0.5f, 1f);
            maxInfoRt.anchorMax = new Vector2(0.5f, 1f);
            maxInfoRt.pivot = new Vector2(0.5f, 1f);
            maxInfoRt.anchoredPosition = new Vector2(0f, -64f);
            maxInfoRt.sizeDelta = new Vector2(460f, 20f);
            _maxPlayersLabel = maxInfoGo.AddComponent<Text>();
            _maxPlayersLabel.font = _tacticalFont;
            _maxPlayersLabel.fontSize = 12;
            _maxPlayersLabel.alignment = TextAnchor.MiddleCenter;
            _maxPlayersLabel.color = ColorActiveGreen;
            _maxPlayersLabel.supportRichText = true;

            // 4. Climate Anomaly Protocol (Solar Drought / Monsoon Deluge / Random Anomaly)
            var climateGo = CreateUIObject("ClimateSection", _createRoomPanel.transform);
            _climateSectionRect = climateGo.GetComponent<RectTransform>();
            _climateSectionRect.anchorMin = new Vector2(0.5f, 1f);
            _climateSectionRect.anchorMax = new Vector2(0.5f, 1f);
            _climateSectionRect.pivot = new Vector2(0.5f, 1f);
            _climateSectionRect.anchoredPosition = new Vector2(0f, -240f);
            _climateSectionRect.sizeDelta = new Vector2(510f, 92f);

            CreateLabel("Lbl_ClimateMode", climateGo.transform, "CLIMATE ANOMALY PROTOCOL:", new Vector2(0f, 0f), 500f);

            _btnWeatherSolar = CreateStyledButton("Btn_WeatherSolar", climateGo.transform, "SOLAR DROUGHT", new Vector2(158f, 34f),
                () => SelectWeatherMode(Scorched.Survival.WeatherAnomalyMode.SolarDrought), ColorAccentAmber, ColorButtonNormal);
            var solarRt = _btnWeatherSolar.GetComponent<RectTransform>();
            solarRt.anchorMin = new Vector2(0.5f, 1f);
            solarRt.anchorMax = new Vector2(0.5f, 1f);
            solarRt.pivot = new Vector2(0.5f, 1f);
            solarRt.anchoredPosition = new Vector2(-166f, -24f);

            _btnWeatherMonsoon = CreateStyledButton("Btn_WeatherMonsoon", climateGo.transform, "MONSOON DELUGE", new Vector2(158f, 34f),
                () => SelectWeatherMode(Scorched.Survival.WeatherAnomalyMode.MonsoonDeluge), new Color(0.25f, 0.85f, 1.0f), ColorButtonNormal);
            var monsoonRt = _btnWeatherMonsoon.GetComponent<RectTransform>();
            monsoonRt.anchorMin = new Vector2(0.5f, 1f);
            monsoonRt.anchorMax = new Vector2(0.5f, 1f);
            monsoonRt.pivot = new Vector2(0.5f, 1f);
            monsoonRt.anchoredPosition = new Vector2(0f, -24f);

            _btnWeatherRandom = CreateStyledButton("Btn_WeatherRandom", climateGo.transform, "RANDOM ANOMALY", new Vector2(158f, 34f),
                () => SelectWeatherMode(Scorched.Survival.WeatherAnomalyMode.Random), ColorActiveGreen, ColorButtonNormal);
            var randomRt = _btnWeatherRandom.GetComponent<RectTransform>();
            randomRt.anchorMin = new Vector2(0.5f, 1f);
            randomRt.anchorMax = new Vector2(0.5f, 1f);
            randomRt.pivot = new Vector2(0.5f, 1f);
            randomRt.anchoredPosition = new Vector2(166f, -24f);

            var weatherInfoGo = CreateUIObject("Lbl_WeatherInfo", climateGo.transform);
            var weatherInfoRt = weatherInfoGo.GetComponent<RectTransform>();
            weatherInfoRt.anchorMin = new Vector2(0.5f, 1f);
            weatherInfoRt.anchorMax = new Vector2(0.5f, 1f);
            weatherInfoRt.pivot = new Vector2(0.5f, 1f);
            weatherInfoRt.anchoredPosition = new Vector2(0f, -66f);
            weatherInfoRt.sizeDelta = new Vector2(510f, 20f);
            _weatherModeInfoText = weatherInfoGo.AddComponent<Text>();
            _weatherModeInfoText.font = _tacticalFont;
            _weatherModeInfoText.fontSize = 12;
            _weatherModeInfoText.alignment = TextAnchor.MiddleCenter;
            _weatherModeInfoText.supportRichText = true;
            UpdateWeatherModeDisplay();

            // Async Relay Status Readout
            var crStatGo = CreateUIObject("CreateRoomStatus", _createRoomPanel.transform);
            _createRoomStatusRect = crStatGo.GetComponent<RectTransform>();
            _createRoomStatusRect.anchorMin = new Vector2(0.5f, 1f);
            _createRoomStatusRect.anchorMax = new Vector2(0.5f, 1f);
            _createRoomStatusRect.pivot = new Vector2(0.5f, 1f);
            _createRoomStatusRect.anchoredPosition = new Vector2(0f, -346f);
            _createRoomStatusRect.sizeDelta = new Vector2(490f, 22f);
            _createRoomStatusText = crStatGo.AddComponent<Text>();
            _createRoomStatusText.font = _tacticalFont;
            _createRoomStatusText.fontSize = 11;
            _createRoomStatusText.alignment = TextAnchor.MiddleCenter;
            _createRoomStatusText.color = ColorAccentAmber;
            _createRoomStatusText.supportRichText = true;

            // 5. Actions: Back, LAN, Online
            var actionsGo = CreateUIObject("CreateRoomActions", _createRoomPanel.transform);
            _actionsRowRect = actionsGo.GetComponent<RectTransform>();
            _actionsRowRect.anchorMin = new Vector2(0.5f, 1f);
            _actionsRowRect.anchorMax = new Vector2(0.5f, 1f);
            _actionsRowRect.pivot = new Vector2(0.5f, 1f);
            _actionsRowRect.anchoredPosition = new Vector2(0f, -380f);
            _actionsRowRect.sizeDelta = new Vector2(490f, 44f);

            var backBtnRt = CreateStyledButton("Btn_Back", actionsGo.transform, "BACK", new Vector2(120f, 44f), () => ShowPanel(_mainMenuPanel))
                .GetComponent<RectTransform>();
            backBtnRt.anchorMin = new Vector2(0.5f, 1f);
            backBtnRt.anchorMax = new Vector2(0.5f, 1f);
            backBtnRt.pivot = new Vector2(0.5f, 1f);
            backBtnRt.anchoredPosition = new Vector2(-162f, 0f);

            _createLanBtn = CreateStyledButton("Btn_HostDeploy", actionsGo.transform, "LAN", new Vector2(158f, 44f), ExecuteHostRoom, ColorActiveGreen, new Color(0.04f, 0.14f, 0.04f));
            var lanBtnRt = _createLanBtn.GetComponent<RectTransform>();
            lanBtnRt.anchorMin = new Vector2(0.5f, 1f);
            lanBtnRt.anchorMax = new Vector2(0.5f, 1f);
            lanBtnRt.pivot = new Vector2(0.5f, 1f);
            lanBtnRt.anchoredPosition = new Vector2(-8f, 0f);

            _createOnlineBtn = CreateStyledButton("Btn_HostOnlineRelay", actionsGo.transform, "ONLINE", new Vector2(158f, 44f), ExecuteHostOnlineRelay, ColorAccentAmber, new Color(0.18f, 0.12f, 0.03f));
            var onlineBtnRt = _createOnlineBtn.GetComponent<RectTransform>();
            onlineBtnRt.anchorMin = new Vector2(0.5f, 1f);
            onlineBtnRt.anchorMax = new Vector2(0.5f, 1f);
            onlineBtnRt.pivot = new Vector2(0.5f, 1f);
            onlineBtnRt.anchoredPosition = new Vector2(162f, 0f);

            SetSelectedGameMode(Scorched.Combat.GameMode.FreeForAll);
            _createRoomPanel.SetActive(false);
        }

        private void SetSelectedGameMode(Scorched.Combat.GameMode mode)
        {
            var fb = ScorchedFirebaseManager.Instance;
            if (mode == Scorched.Combat.GameMode.PvE && fb != null && !fb.IsPveModeUnlocked())
            {
                string lockMsg = fb.GetPveLockRequirementText();
                fb.NotifyLockedModeToast(lockMsg);
                if (_createRoomStatusText != null) _createRoomStatusText.text = $"<color=#FF7755>{lockMsg}</color>";
                mode = Scorched.Combat.GameMode.FreeForAll;
            }

            var prevMode = _selectedGameMode;
            _selectedGameMode = mode;
            if (mode == Scorched.Combat.GameMode.FreeForAll || mode == Scorched.Combat.GameMode.RankedFreeForAll)
            {
                _selectedMaxPlayers = 8;
            }
            else if (mode == Scorched.Combat.GameMode.PvE)
            {
                _selectedMaxPlayers = 8;
                _selectedWeatherMode = Scorched.Survival.WeatherAnomalyMode.MonsoonDeluge;
            }
            else if (_selectedMaxPlayers != 4 && _selectedMaxPlayers != 6 && _selectedMaxPlayers != 8)
            {
                _selectedMaxPlayers = 8;
            }

            if (mode != Scorched.Combat.GameMode.PvE && prevMode == Scorched.Combat.GameMode.PvE)
            {
                _selectedWeatherMode = _nonPveWeatherMode;
            }

            if (_selectedGameMode != Scorched.Combat.GameMode.PvE && fb != null && !fb.IsMonsoonDelugeUnlocked())
            {
                _selectedWeatherMode = Scorched.Survival.WeatherAnomalyMode.SolarDrought;
                _nonPveWeatherMode = Scorched.Survival.WeatherAnomalyMode.SolarDrought;
            }

            UpdateGameModeDisplay();
            UpdateWeatherModeDisplay();
        }

        private void UpdateCreateRoomLayout()
        {
            bool isTeamMatch = _selectedGameMode == Scorched.Combat.GameMode.TeamMatch;
            if (_maxPlayersSectionGo != null)
            {
                _maxPlayersSectionGo.SetActive(isTeamMatch);
            }

            float climateY = isTeamMatch ? -342f : -242f;
            float statusY = isTeamMatch ? -446f : -346f;
            float actionsY = isTeamMatch ? -478f : -378f;
            float panelHeight = isTeamMatch ? 556f : 456f;

            if (_climateSectionRect != null) _climateSectionRect.anchoredPosition = new Vector2(0f, climateY);
            if (_createRoomStatusRect != null) _createRoomStatusRect.anchoredPosition = new Vector2(0f, statusY);
            if (_actionsRowRect != null) _actionsRowRect.anchoredPosition = new Vector2(0f, actionsY);
            if (_createRoomPanelRect != null) _createRoomPanelRect.sizeDelta = new Vector2(560f, panelHeight);
        }

        private static void UpdateModeButtonSkin(Button btn, bool active)
        {
            if (btn == null) return;
            var img = btn.GetComponent<Image>();
            if (img == null) return;
            ScorchedProgressionUIManager.ApplySkinnedSprite(img,
                active ? "ui_btn_clean_amber_cta" : "ui_btn_clean_tactical",
                active ? Color.white : new Color(0.75f, 0.78f, 0.82f, 0.92f));
        }

        private void UpdateGameModeDisplay()
        {
            var fb = ScorchedFirebaseManager.Instance;
            bool pveUnlocked = fb == null || fb.IsPveModeUnlocked();
            int droughtDone = fb != null ? Mathf.Min(fb.DroughtMatchesCompleted, ScorchedFirebaseManager.RequiredDroughtMatchesForMonsoon) : ScorchedFirebaseManager.RequiredDroughtMatchesForMonsoon;
            int monsoonDone = fb != null ? Mathf.Min(fb.MonsoonMatchesCompleted, ScorchedFirebaseManager.RequiredMonsoonMatchesForPve) : ScorchedFirebaseManager.RequiredMonsoonMatchesForPve;

            if (_btnModePvE != null)
            {
                var pveLbl = _btnModePvE.GetComponentInChildren<Text>();
                if (pveLbl != null) pveLbl.text = pveUnlocked ? "PVE" : "PVE [LOCKED]";
            }

            UpdateModeButtonSkin(_btnModeFFA, _selectedGameMode == Scorched.Combat.GameMode.FreeForAll);
            UpdateModeButtonSkin(_btnModeRanked, _selectedGameMode == Scorched.Combat.GameMode.RankedFreeForAll);
            UpdateModeButtonSkin(_btnModePvE, _selectedGameMode == Scorched.Combat.GameMode.PvE);
            UpdateModeButtonSkin(_btnModeTeam, _selectedGameMode == Scorched.Combat.GameMode.TeamMatch);

            if (_btnModePvE != null)
            {
                string pveBadge = (fb != null && !fb.IsMonsoonDelugeUnlocked())
                    ? $"LOCKED {droughtDone}/5"
                    : $"LOCKED {monsoonDone}/1";
                ScorchedProgressionUIManager.ApplyButtonLockOverlay(_btnModePvE, !pveUnlocked, pveBadge, new Color(0.32f, 0.90f, 0.72f));
            }

            if (_gameModeInfoText != null)
            {
                string pveLockSuffix = "";
                if (!pveUnlocked && _selectedGameMode != Scorched.Combat.GameMode.PvE)
                {
                    pveLockSuffix = (fb != null && !fb.IsMonsoonDelugeUnlocked())
                        ? $"  <color=#FF6B55>• PVE LOCKED ({droughtDone}/5 Drought + 1 Monsoon)</color>"
                        : $"  <color=#FF6B55>• PVE LOCKED ({monsoonDone}/1 Monsoon Deluge)</color>";
                }

                switch (_selectedGameMode)
                {
                    case Scorched.Combat.GameMode.RankedFreeForAll:
                        _gameModeInfoText.color = ColorAccentAmber;
                        _gameModeInfoText.text = (!pveUnlocked ? "<b>[RANKED FFA]</b> Competitive PvP" : "<b>[RANKED FFA]</b> Competitive Free-For-All • Ranked progression & live PvP.") + pveLockSuffix;
                        break;
                    case Scorched.Combat.GameMode.PvE:
                        _gameModeInfoText.color = new Color(0.32f, 0.90f, 0.72f);
                        _gameModeInfoText.text = "<b>[PVE CO-OP // PVE MAP]</b> Survive Rainy Night Storm & Hypothermia • Friendly Fire OFF.";
                        break;
                    case Scorched.Combat.GameMode.TeamMatch:
                        _gameModeInfoText.color = new Color(0.25f, 0.85f, 0.98f);
                        _gameModeInfoText.text = (!pveUnlocked ? "<b>[TEAM MATCH]</b> Alpha vs Bravo (Equal teams)" : "<b>[TEAM MATCH]</b> Alpha vs Bravo • Combat starts only when teams are EQUAL.") + pveLockSuffix;
                        break;
                    default:
                        _gameModeInfoText.color = ColorActiveGreen;
                        _gameModeInfoText.text = (!pveUnlocked ? "<b>[FREE FOR ALL]</b> Solo instant combat" : "<b>[FREE FOR ALL]</b> Solo deployment • Instant active combat upon deployment.") + pveLockSuffix;
                        break;
                }
            }

            UpdateCreateRoomLayout();
            UpdateMaxPlayersDisplay();
            ScorchedProgressionUIManager.Instance?.RefreshLobbyHubData();
        }

        private void SelectWeatherMode(Scorched.Survival.WeatherAnomalyMode mode)
        {
            var fb = ScorchedFirebaseManager.Instance;
            if (_selectedGameMode == Scorched.Combat.GameMode.PvE)
            {
                _selectedWeatherMode = Scorched.Survival.WeatherAnomalyMode.MonsoonDeluge;
            }
            else if (mode != Scorched.Survival.WeatherAnomalyMode.SolarDrought && fb != null && !fb.IsMonsoonDelugeUnlocked())
            {
                _selectedWeatherMode = Scorched.Survival.WeatherAnomalyMode.SolarDrought;
                _nonPveWeatherMode = Scorched.Survival.WeatherAnomalyMode.SolarDrought;
                string lockMsg = fb.GetMonsoonLockRequirementText();
                fb.NotifyLockedModeToast(lockMsg);
                if (_createRoomStatusText != null) _createRoomStatusText.text = $"<color=#FF7755>{lockMsg}</color>";
            }
            else
            {
                _selectedWeatherMode = mode;
                _nonPveWeatherMode = mode;
            }
            UpdateWeatherModeDisplay();
            ScorchedProgressionUIManager.Instance?.RefreshLobbyHubData();
        }

        private void UpdateWeatherModeDisplay()
        {
            var fb = ScorchedFirebaseManager.Instance;
            bool monsoonUnlocked = fb == null || fb.IsMonsoonDelugeUnlocked();
            int droughtDone = fb != null ? Mathf.Min(fb.DroughtMatchesCompleted, ScorchedFirebaseManager.RequiredDroughtMatchesForMonsoon) : ScorchedFirebaseManager.RequiredDroughtMatchesForMonsoon;

            bool isPve = _selectedGameMode == Scorched.Combat.GameMode.PvE;
            if (isPve)
            {
                _selectedWeatherMode = Scorched.Survival.WeatherAnomalyMode.MonsoonDeluge;
            }
            else if (!monsoonUnlocked && _selectedWeatherMode != Scorched.Survival.WeatherAnomalyMode.SolarDrought)
            {
                _selectedWeatherMode = Scorched.Survival.WeatherAnomalyMode.SolarDrought;
                _nonPveWeatherMode = Scorched.Survival.WeatherAnomalyMode.SolarDrought;
            }

            if (_btnWeatherSolar != null)
            {
                _btnWeatherSolar.gameObject.SetActive(!isPve);
                var img = _btnWeatherSolar.GetComponent<Image>();
                if (img != null)
                {
                    bool active = !isPve && _selectedWeatherMode == Scorched.Survival.WeatherAnomalyMode.SolarDrought;
                    ScorchedProgressionUIManager.ApplySkinnedSprite(img, active ? "ui_btn_clean_amber_cta" : "ui_btn_clean_tactical",
                        active ? Color.white : new Color(0.75f, 0.78f, 0.82f, 0.92f));
                }
            }

            if (_btnWeatherMonsoon != null)
            {
                _btnWeatherMonsoon.gameObject.SetActive(true);
                _btnWeatherMonsoon.interactable = !isPve;
                var rt = _btnWeatherMonsoon.GetComponent<RectTransform>();
                if (rt != null)
                {
                    rt.sizeDelta = new Vector2(isPve ? 290f : 158f, 34f);
                }
                var label = _btnWeatherMonsoon.GetComponentInChildren<Text>();
                if (label != null)
                {
                    label.text = isPve
                        ? "RAINY & STORMY NIGHT"
                        : (monsoonUnlocked ? "MONSOON DELUGE" : $"MONSOON ({droughtDone}/{ScorchedFirebaseManager.RequiredDroughtMatchesForMonsoon})");
                }
                var img = _btnWeatherMonsoon.GetComponent<Image>();
                if (img != null)
                {
                    bool active = isPve || _selectedWeatherMode == Scorched.Survival.WeatherAnomalyMode.MonsoonDeluge;
                    ScorchedProgressionUIManager.ApplySkinnedSprite(img, active ? "ui_btn_clean_amber_cta" : "ui_btn_clean_tactical",
                        active ? new Color(0.76f, 0.98f, 1.0f, 1f) : (monsoonUnlocked ? new Color(0.75f, 0.78f, 0.82f, 0.92f) : new Color(0.45f, 0.42f, 0.44f, 0.88f)));
                }
                ScorchedProgressionUIManager.ApplyButtonLockOverlay(
                    _btnWeatherMonsoon,
                    !isPve && !monsoonUnlocked,
                    $"LOCKED {droughtDone}/{ScorchedFirebaseManager.RequiredDroughtMatchesForMonsoon}",
                    new Color(0.25f, 0.85f, 1.0f));
            }

            if (_btnWeatherRandom != null)
            {
                _btnWeatherRandom.gameObject.SetActive(!isPve);
                var rLabel = _btnWeatherRandom.GetComponentInChildren<Text>();
                if (rLabel != null)
                {
                    rLabel.text = monsoonUnlocked ? "RANDOM ANOMALY" : $"RANDOM ({droughtDone}/{ScorchedFirebaseManager.RequiredDroughtMatchesForMonsoon})";
                }
                var img = _btnWeatherRandom.GetComponent<Image>();
                if (img != null)
                {
                    bool active = !isPve && _selectedWeatherMode == Scorched.Survival.WeatherAnomalyMode.Random;
                    ScorchedProgressionUIManager.ApplySkinnedSprite(img, active ? "ui_btn_clean_amber_cta" : "ui_btn_clean_tactical",
                        active ? new Color(0.84f, 1.0f, 0.88f, 1f) : (monsoonUnlocked ? new Color(0.75f, 0.78f, 0.82f, 0.92f) : new Color(0.45f, 0.42f, 0.44f, 0.88f)));
                }
                ScorchedProgressionUIManager.ApplyButtonLockOverlay(
                    _btnWeatherRandom,
                    !isPve && !monsoonUnlocked,
                    $"LOCKED {droughtDone}/{ScorchedFirebaseManager.RequiredDroughtMatchesForMonsoon}",
                    ColorActiveGreen);
            }

            if (_weatherModeInfoText != null)
            {
                if (isPve)
                {
                    _weatherModeInfoText.color = new Color(0.25f, 0.85f, 1.0f);
                    _weatherModeInfoText.text = "<b>[RAINY & STORMY NIGHT]</b> Fixed PVE Map climate • Volumetric storm fog, lightning & hypothermia (No Flood).";
                }
                else
                {
                    string monsoonLockSuffix = !monsoonUnlocked
                        ? $"  <color=#FF6B55>• LOCKED ({droughtDone}/5 Drought)</color>"
                        : "";
                    switch (_selectedWeatherMode)
                    {
                        case Scorched.Survival.WeatherAnomalyMode.MonsoonDeluge:
                            _weatherModeInfoText.color = new Color(0.25f, 0.85f, 1.0f);
                            _weatherModeInfoText.text = "<b>[MONSOON DELUGE]</b> Night typhoon rain • Event storm fog & thunder • Rising floodwaters.";
                            break;
                        case Scorched.Survival.WeatherAnomalyMode.Random:
                            _weatherModeInfoText.color = ColorActiveGreen;
                            _weatherModeInfoText.text = "<b>[RANDOM ANOMALY]</b> 50/50 Server roll between Solar Drought & Monsoon Deluge at deploy.";
                            break;
                        default:
                            _weatherModeInfoText.color = ColorAccentAmber;
                            _weatherModeInfoText.text = (!monsoonUnlocked
                                ? "<b>[SOLAR DROUGHT]</b> Heatwaves & dehydration"
                                : "<b>[SOLAR DROUGHT]</b> Blistering desert heatwaves • Extreme hydration drain & shade burnout.") + monsoonLockSuffix;
                            break;
                    }
                }
            }
        }

        private void UpdateMaxPlayersDisplay()
        {
            for (int i = 0; i < _maxPlayerButtons.Count; i++)
            {
                var entry = _maxPlayerButtons[i];
                if (entry.button == null) continue;
                var img = entry.button.GetComponent<Image>();
                if (img == null) continue;
                bool active = entry.count == _selectedMaxPlayers;
                ScorchedProgressionUIManager.ApplySkinnedSprite(img,
                    active ? "ui_btn_clean_amber_cta" : "ui_btn_clean_tactical",
                    active ? Color.white : new Color(0.75f, 0.78f, 0.82f, 0.92f));
            }

            if (_maxPlayersLabel != null)
            {
                if (_selectedGameMode == Scorched.Combat.GameMode.FreeForAll)
                {
                    _maxPlayersLabel.text = $"Selected: <b>{_selectedMaxPlayers} Players</b> (Free For All Battle)";
                }
                else if (_selectedGameMode == Scorched.Combat.GameMode.RankedFreeForAll)
                {
                    _maxPlayersLabel.text = $"Selected: <b>{_selectedMaxPlayers} Players</b> (Ranked FFA Competition)";
                }
                else if (_selectedGameMode == Scorched.Combat.GameMode.PvE)
                {
                    _maxPlayersLabel.text = "Selected: <b>1–8 Survivors</b> (Co-op Squad PvE)";
                }
                else
                {
                    int half = _selectedMaxPlayers / 2;
                    _maxPlayersLabel.text = $"Selected: <b>{half}v{half}</b> ({_selectedMaxPlayers} Players • Team Alpha vs Team Bravo)";
                }
            }
        }

        private void BuildLobbyScreen(Transform parent)
        {
            _lobbyPanel = CreateUIObject("Screen_Lobby", parent);
            var rt = _lobbyPanel.GetComponent<RectTransform>();
            rt.anchorMin = new Vector2(0.5f, 0.5f);
            rt.anchorMax = new Vector2(0.5f, 0.5f);
            rt.pivot = new Vector2(0.5f, 0.5f);
            rt.anchoredPosition = new Vector2(0f, -22f);
            rt.sizeDelta = new Vector2(850f, 700f);

            var bg = _lobbyPanel.AddComponent<Image>();
            ScorchedProgressionUIManager.ApplySkinnedSprite(bg, "ui_panel_glass_charcoal", Color.white);
            _lobbyPanel.AddComponent<RectMask2D>();

            // Header
            CreateModalHeader("LobbyHeader", _lobbyPanel.transform, "// TACTICAL OPERATIONS BROWSER (ONLINE RELAY & LAN)", 780f);

            // Status bar (Top-anchored above TableHeader so it never overlaps the Relay Join Code bar below!)
            var statGo = CreateUIObject("LobbyStatus", _lobbyPanel.transform);
            var statRt = statGo.GetComponent<RectTransform>();
            statRt.anchorMin = new Vector2(0.5f, 1f);
            statRt.anchorMax = new Vector2(0.5f, 1f);
            statRt.pivot = new Vector2(0.5f, 1f);
            statRt.anchoredPosition = new Vector2(0f, -68f);
            statRt.sizeDelta = new Vector2(760f, 24f);
            _lobbyStatusText = statGo.AddComponent<Text>();
            _lobbyStatusText.font = _tacticalFont;
            _lobbyStatusText.fontSize = 12;
            _lobbyStatusText.alignment = TextAnchor.MiddleLeft;
            _lobbyStatusText.color = ColorTextMuted;
            _lobbyStatusText.supportRichText = true;
            _lobbyStatusText.text = "Scanning Global Firebase Cloud Relay Directory + Local LAN (UDP 47777)...";

            // Table Header Bar
            var tblHdrGo = CreateUIObject("TableHeader", _lobbyPanel.transform);
            var tblHdrRt = tblHdrGo.GetComponent<RectTransform>();
            tblHdrRt.anchorMin = new Vector2(0.5f, 1f);
            tblHdrRt.anchorMax = new Vector2(0.5f, 1f);
            tblHdrRt.pivot = new Vector2(0.5f, 1f);
            tblHdrRt.anchoredPosition = new Vector2(0f, -96f);
            tblHdrRt.sizeDelta = new Vector2(760f, 28f);

            var tblHdrBg = tblHdrGo.AddComponent<Image>();
            tblHdrBg.sprite = ProceduralUISprites.GetSolidWhiteSprite();
            tblHdrBg.color = new Color(0.14f, 0.19f, 0.14f, 0.9f);

            var tblHdrHlg = tblHdrGo.AddComponent<HorizontalLayoutGroup>();
            tblHdrHlg.padding = new RectOffset(16, 12, 4, 4);
            tblHdrHlg.spacing = 12;
            tblHdrHlg.childControlWidth = false;
            tblHdrHlg.childControlHeight = true;

            CreateHeaderColumn(tblHdrGo.transform, "OPERATION NAME", 210f);
            CreateHeaderColumn(tblHdrGo.transform, "MODE", 75f);
            CreateHeaderColumn(tblHdrGo.transform, "PLAYERS", 75f);
            CreateHeaderColumn(tblHdrGo.transform, "HOST ENDPOINT", 150f);
            CreateHeaderColumn(tblHdrGo.transform, "STATUS", 75f);
            CreateHeaderColumn(tblHdrGo.transform, "ACTION", 75f);

            // Scroll View for Room List
            var scrollGo = CreateUIObject("RoomScrollView", _lobbyPanel.transform);
            var scrollRt = scrollGo.GetComponent<RectTransform>();
            scrollRt.anchorMin = new Vector2(0.5f, 1f);
            scrollRt.anchorMax = new Vector2(0.5f, 1f);
            scrollRt.pivot = new Vector2(0.5f, 1f);
            scrollRt.anchoredPosition = new Vector2(0f, -128f);
            scrollRt.sizeDelta = new Vector2(760f, 195f);

            var scrollBg = scrollGo.AddComponent<Image>();
            scrollBg.sprite = ProceduralUISprites.GetSolidWhiteSprite();
            scrollBg.color = new Color(0.02f, 0.03f, 0.02f, 0.8f);

            var scrollRect = scrollGo.AddComponent<ScrollRect>();
            scrollRect.horizontal = false;
            scrollRect.vertical = true;
            scrollRect.movementType = ScrollRect.MovementType.Clamped;

            // Viewport
            var viewGo = CreateUIObject("Viewport", scrollGo.transform);
            var viewRt = viewGo.GetComponent<RectTransform>();
            viewRt.anchorMin = Vector2.zero;
            viewRt.anchorMax = Vector2.one;
            viewRt.sizeDelta = Vector2.zero;
            viewGo.AddComponent<RectMask2D>();
            scrollRect.viewport = viewRt;

            // Content Container
            var contentGo = CreateUIObject("Content", viewGo.transform);
            _roomListContent = contentGo.transform;
            var contentRt = contentGo.GetComponent<RectTransform>();
            contentRt.anchorMin = new Vector2(0f, 1f);
            contentRt.anchorMax = new Vector2(1f, 1f);
            contentRt.pivot = new Vector2(0.5f, 1f);
            contentRt.sizeDelta = new Vector2(0f, 0f);

            var contentVlg = contentGo.AddComponent<VerticalLayoutGroup>();
            contentVlg.padding = new RectOffset(6, 6, 6, 6);
            contentVlg.spacing = 6;
            contentVlg.childControlWidth = true;
            contentVlg.childControlHeight = false;
            contentVlg.childForceExpandWidth = true;

            var csf = contentGo.AddComponent<ContentSizeFitter>();
            csf.verticalFit = ContentSizeFitter.FitMode.PreferredSize;
            scrollRect.content = contentRt;

            // Online Relay Join Code + Direct IP Connect Sections
            float curY = -336f;
            CreateHorizontalLine("DividerRelay", _lobbyPanel.transform, new Vector2(0f, curY), 760f, ColorBorderGreen);

            curY -= 22f;
            CreateLabel("Lbl_RelayJoin", _lobbyPanel.transform, "ONLINE RELAY JOIN CODE (DIFFERENT NETWORKS / LOCATIONS):", new Vector2(-130f, curY), 500f);

            curY -= 26f;
            var relayBarGo = CreateUIObject("RelayJoinBar", _lobbyPanel.transform);
            var relayBarRt = relayBarGo.GetComponent<RectTransform>();
            relayBarRt.anchorMin = new Vector2(0.5f, 1f);
            relayBarRt.anchorMax = new Vector2(0.5f, 1f);
            relayBarRt.pivot = new Vector2(0.5f, 1f);
            relayBarRt.anchoredPosition = new Vector2(0f, curY);
            relayBarRt.sizeDelta = new Vector2(760f, 38f);

            var relayHlg = relayBarGo.AddComponent<HorizontalLayoutGroup>();
            relayHlg.spacing = 10;
            relayHlg.childControlWidth = false;
            relayHlg.childControlHeight = true;

            _relayJoinCodeInput = CreateInputField("Inp_RelayCode", relayBarGo.transform, PlayerPrefs.GetString("Scorched_LastRelayCode", string.Empty), Vector2.zero, 260f, 38f);
            _lobbyRelayJoinBtn = CreateStyledButton("Btn_RelayJoin", relayBarGo.transform, "JOIN WITH CODE", new Vector2(180f, 38f), ExecuteJoinRelayCode, ColorAccentAmber, new Color(0.18f, 0.12f, 0.03f));

            curY -= 50f;
            CreateLabel("Lbl_DirectConnect", _lobbyPanel.transform, "DIRECT IP CONNECT (WI-FI / ETHERNET / LAN):", new Vector2(-150f, curY), 460f);

            curY -= 26f;
            var directBarGo = CreateUIObject("DirectConnectBar", _lobbyPanel.transform);
            var directBarRt = directBarGo.GetComponent<RectTransform>();
            directBarRt.anchorMin = new Vector2(0.5f, 1f);
            directBarRt.anchorMax = new Vector2(0.5f, 1f);
            directBarRt.pivot = new Vector2(0.5f, 1f);
            directBarRt.anchoredPosition = new Vector2(0f, curY);
            directBarRt.sizeDelta = new Vector2(760f, 38f);

            var directHlg = directBarGo.AddComponent<HorizontalLayoutGroup>();
            directHlg.spacing = 10;
            directHlg.childControlWidth = false;
            directHlg.childControlHeight = true;

            // Direct IP Input
            _directIpInput = CreateInputField("Inp_DirectIp", directBarGo.transform, PlayerPrefs.GetString("Scorched_LastDirectIp", "127.0.0.1"), Vector2.zero, 280f, 38f);
            // Direct Port Input
            _directPortInput = CreateInputField("Inp_DirectPort", directBarGo.transform, PlayerPrefs.GetString("Scorched_LastPort", "7777"), Vector2.zero, 120f, 38f);

            // Connect button
            _lobbyDirectJoinBtn = CreateStyledButton("Btn_DirectJoin", directBarGo.transform, "CONNECT IP", new Vector2(140f, 38f), ExecuteDirectConnect, ColorActiveGreen, new Color(0.04f, 0.14f, 0.04f));

            curY -= 44f;
            var lAdaptGo = CreateUIObject("LobbyAdaptersInfo", _lobbyPanel.transform);
            var lAdaptRt = lAdaptGo.GetComponent<RectTransform>();
            lAdaptRt.anchorMin = new Vector2(0.5f, 1f);
            lAdaptRt.anchorMax = new Vector2(0.5f, 1f);
            lAdaptRt.pivot = new Vector2(0.5f, 1f);
            lAdaptRt.anchoredPosition = new Vector2(0f, curY);
            lAdaptRt.sizeDelta = new Vector2(760f, 20f);
            _lobbyAdaptersInfoText = lAdaptGo.AddComponent<Text>();
            _lobbyAdaptersInfoText.font = _tacticalFont;
            _lobbyAdaptersInfoText.fontSize = 11;
            _lobbyAdaptersInfoText.alignment = TextAnchor.MiddleLeft;
            _lobbyAdaptersInfoText.color = ColorTextMuted;

            // Refresh, Reset Net & Back bottom bar
            curY -= 38f;
            CreateStyledButton("Btn_Refresh", _lobbyPanel.transform, "REFRESH LIST", new Vector2(160f, 44f), () =>
            {
                if (LANRoomDiscovery.Instance != null)
                {
                    LANRoomDiscovery.Instance.RefreshRooms();
                }
                ScorchedRoomDirectory.EnsureInstance().RefreshCloudRoomsNow();
            }).GetComponent<RectTransform>().anchoredPosition = new Vector2(210f, curY);

            CreateStyledButton("Btn_ResetNetUI", _lobbyPanel.transform, "RESET NET UI", new Vector2(150f, 44f), () =>
            {
                ForceResetNetworkAndReturnToMenu("Network state reset cleanly. Ready to join or host.");
            }, ColorAccentAmber, new Color(0.18f, 0.12f, 0.03f)).GetComponent<RectTransform>().anchoredPosition = new Vector2(0f, curY);

            CreateStyledButton("Btn_LobbyBack", _lobbyPanel.transform, "BACK TO MENU", new Vector2(160f, 44f), () =>
            {
                if (LANRoomDiscovery.Instance != null)
                {
                    LANRoomDiscovery.Instance.StopListening();
                }
                ScorchedRoomDirectory.Instance?.StopPollingRooms();
                ShowPanel(_mainMenuPanel);
            }).GetComponent<RectTransform>().anchoredPosition = new Vector2(-210f, curY);

            _lobbyPanel.SetActive(false);
        }

        private void CreateHeaderColumn(Transform parent, string title, float width)
        {
            var colGo = CreateUIObject($"ColHeader_{title}", parent);
            var rt = colGo.GetComponent<RectTransform>();
            rt.sizeDelta = new Vector2(width, 24f);
            var txt = colGo.AddComponent<Text>();
            txt.font = _tacticalFont;
            txt.fontSize = 11;
            txt.fontStyle = FontStyle.Bold;
            txt.alignment = TextAnchor.MiddleLeft;
            txt.color = ColorAccentAmber;
            txt.text = title;
        }

        private void BuildSettingsScreen(Transform parent)
        {
            _settingsPanel = ScorchedSettingsUIBuilder.CreateSettingsPanel(
                parent,
                _tacticalFont,
                onCloseRequested: () =>
                {
                    if (_isPauseMenuOpen)
                    {
                        ShowPanel(_pauseMenuPanel);
                    }
                    else
                    {
                        ShowPanel(_mainMenuPanel);
                    }
                },
                onLogoutOrAccountRequested: () =>
                {
                    var fb = Scorched.Backend.ScorchedFirebaseManager.Instance;
                    bool wasGoogleSignedIn = fb != null && fb.IsGoogleSignedIn;
                    if (wasGoogleSignedIn)
                    {
                        fb.SignOut();
                        ScorchedProgressionUIManager.Instance?.RefreshAllUI();
                        RefreshSettingsAccountUI();
                        if (!_isPauseMenuOpen)
                        {
                            ShowPanel(_mainMenuPanel);
                            ScorchedProgressionUIManager.Instance?.OpenStartupAuthGateModal();
                        }
                        return;
                    }

                    RefreshSettingsAccountUI();
                    if (!_isPauseMenuOpen)
                    {
                        ShowPanel(_mainMenuPanel);
                        ScorchedProgressionUIManager.Instance?.OpenGoogleAuthModal(false);
                    }
                },
                out _settingsController);

            RefreshSettingsAccountUI();
            _settingsPanel.SetActive(false);
        }

        private void BuildPauseMenuScreen(Transform parent)
        {
            _pauseMenuPanel = CreateUIObject("Screen_PauseMenu", parent);
            var rt = _pauseMenuPanel.GetComponent<RectTransform>();
            rt.anchorMin = new Vector2(0.5f, 0.5f);
            rt.anchorMax = new Vector2(0.5f, 0.5f);
            rt.pivot = new Vector2(0.5f, 0.5f);
            rt.sizeDelta = new Vector2(540f, 485f);

            var bg = _pauseMenuPanel.AddComponent<Image>();
            ScorchedProgressionUIManager.ApplySkinnedSprite(bg, "ui_panel_glass_charcoal", Color.white);
            _pauseMenuPanel.AddComponent<RectMask2D>();

            // Header
            CreateModalHeader("PauseHeader", _pauseMenuPanel.transform, "// MATCH PAUSED");

            // Telemetry / Status (2 lines: role/players + Relay Code or Host LAN IP)
            var infoGo = CreateUIObject("MatchInfo", _pauseMenuPanel.transform);
            var infoRt = infoGo.GetComponent<RectTransform>();
            infoRt.anchorMin = new Vector2(0.5f, 1f);
            infoRt.anchorMax = new Vector2(0.5f, 1f);
            infoRt.pivot = new Vector2(0.5f, 1f);
            infoRt.anchoredPosition = new Vector2(0f, -66f);
            infoRt.sizeDelta = new Vector2(460f, 42f);
            _pauseMatchInfoText = infoGo.AddComponent<Text>();
            _pauseMatchInfoText.font = _tacticalFont;
            _pauseMatchInfoText.fontSize = 12;
            _pauseMatchInfoText.alignment = TextAnchor.MiddleCenter;
            _pauseMatchInfoText.color = ColorTextMuted;
            _pauseMatchInfoText.supportRichText = true;
            _pauseMatchInfoText.text = "STATUS: ACTIVE COMBAT";

            CreateHorizontalLine("PauseDivider", _pauseMenuPanel.transform, new Vector2(0f, -114f), 420f, ColorBorderGreen);

            // Buttons
            float startY = -132f;
            float btnHeight = 44f;
            float spacing = 12f;

            _pauseCopyConnectionBtn = CreateStyledButton("Btn_CopyConn", _pauseMenuPanel.transform, "COPY JOIN CODE / LAN IP", new Vector2(340f, btnHeight), CopyCurrentConnectionInfo, ColorAccentAmber, new Color(0.16f, 0.11f, 0.03f));
            _pauseCopyConnectionBtn.GetComponent<RectTransform>().anchoredPosition = new Vector2(0f, startY);

            CreateStyledButton("Btn_Resume", _pauseMenuPanel.transform, "RESUME MATCH", new Vector2(340f, btnHeight), ResumeGame)
                .GetComponent<RectTransform>().anchoredPosition = new Vector2(0f, startY - (btnHeight + spacing));

            CreateStyledButton("Btn_PauseSettings", _pauseMenuPanel.transform, "SETTINGS", new Vector2(340f, btnHeight), OpenSettings)
                .GetComponent<RectTransform>().anchoredPosition = new Vector2(0f, startY - (btnHeight + spacing) * 2);

            CreateStyledButton("Btn_Disconnect", _pauseMenuPanel.transform, "DISCONNECT TO MENU", new Vector2(340f, btnHeight), DisconnectSession, new Color(0.9f, 0.3f, 0.3f))
                .GetComponent<RectTransform>().anchoredPosition = new Vector2(0f, startY - (btnHeight + spacing) * 3);

            _pauseMenuPanel.SetActive(false);
        }

        private void BuildRoomWaitingScreen(Transform parent)
        {
            _roomWaitingPanel = CreateUIObject("Screen_RoomWaiting", parent);
            var rt = _roomWaitingPanel.GetComponent<RectTransform>();
            rt.anchorMin = new Vector2(0.5f, 0.5f);
            rt.anchorMax = new Vector2(0.5f, 0.5f);
            rt.pivot = new Vector2(0.5f, 0.5f);
            rt.sizeDelta = new Vector2(800f, 640f);

            var bg = _roomWaitingPanel.AddComponent<Image>();
            ScorchedProgressionUIManager.ApplySkinnedSprite(bg, "ui_panel_glass_charcoal", Color.white);
            _roomWaitingPanel.AddComponent<RectMask2D>();

            // Header
            var hdrGo = CreateUIObject("RoomHeader", _roomWaitingPanel.transform);
            var hdrRt = hdrGo.GetComponent<RectTransform>();
            hdrRt.anchorMin = new Vector2(0.5f, 1f);
            hdrRt.anchorMax = new Vector2(0.5f, 1f);
            hdrRt.pivot = new Vector2(0.5f, 1f);
            hdrRt.anchoredPosition = new Vector2(0f, -18f);
            hdrRt.sizeDelta = new Vector2(700f, 36f);
            _roomHeaderTitleText = hdrGo.AddComponent<Text>();
            _roomHeaderTitleText.font = _tacticalFont;
            _roomHeaderTitleText.fontSize = 20;
            _roomHeaderTitleText.fontStyle = FontStyle.Bold;
            _roomHeaderTitleText.alignment = TextAnchor.MiddleCenter;
            _roomHeaderTitleText.color = ColorAccentAmber;
            _roomHeaderTitleText.text = "// TACTICAL STAGING ROOM";

            CreateHorizontalLine("RoomHeaderLine", _roomWaitingPanel.transform, new Vector2(0f, -58f), 710f, ColorBorderGreen);

            // Metadata bar (Mode + Capacity)
            var metaGo = CreateUIObject("RoomMetaInfo", _roomWaitingPanel.transform);
            var metaRt = metaGo.GetComponent<RectTransform>();
            metaRt.anchorMin = new Vector2(0.5f, 1f);
            metaRt.anchorMax = new Vector2(0.5f, 1f);
            metaRt.pivot = new Vector2(0.5f, 1f);
            metaRt.anchoredPosition = new Vector2(0f, -68f);
            metaRt.sizeDelta = new Vector2(700f, 24f);
            _roomMetaInfoText = metaGo.AddComponent<Text>();
            _roomMetaInfoText.font = _tacticalFont;
            _roomMetaInfoText.fontSize = 12;
            _roomMetaInfoText.fontStyle = FontStyle.Bold;
            _roomMetaInfoText.alignment = TextAnchor.MiddleCenter;
            _roomMetaInfoText.supportRichText = true;
            _roomMetaInfoText.color = ColorTextMuted;
            _roomMetaInfoText.text = "MODE: FREE FOR ALL  |  SURVIVORS: 1 / 8";

            // Connection info / Relay code strip with Copy button
            var epBox = CreateUIObject("EndpointStrip", _roomWaitingPanel.transform);
            var epBoxRt = epBox.GetComponent<RectTransform>();
            epBoxRt.anchorMin = new Vector2(0.5f, 1f);
            epBoxRt.anchorMax = new Vector2(0.5f, 1f);
            epBoxRt.pivot = new Vector2(0.5f, 1f);
            epBoxRt.anchoredPosition = new Vector2(0f, -98f);
            epBoxRt.sizeDelta = new Vector2(700f, 40f);
            var epBg = epBox.AddComponent<Image>();
            epBg.sprite = ProceduralUISprites.GetRoundedBoxSprite();
            epBg.type = Image.Type.Sliced;
            epBg.color = ColorInputBg;
            var epOutline = epBox.AddComponent<Outline>();
            epOutline.effectColor = new Color(ColorAccentAmber.r, ColorAccentAmber.g, ColorAccentAmber.b, 0.55f);
            epOutline.effectDistance = new Vector2(1f, -1f);

            var epTxtGo = CreateUIObject("EndpointText", epBox.transform);
            var epTxtRt = epTxtGo.GetComponent<RectTransform>();
            epTxtRt.anchorMin = new Vector2(0f, 0f);
            epTxtRt.anchorMax = new Vector2(1f, 1f);
            epTxtRt.offsetMin = new Vector2(16f, 4f);
            epTxtRt.offsetMax = new Vector2(-130f, -4f);
            _roomEndpointValueText = epTxtGo.AddComponent<Text>();
            _roomEndpointValueText.font = _tacticalFont;
            _roomEndpointValueText.fontSize = 13;
            _roomEndpointValueText.fontStyle = FontStyle.Bold;
            _roomEndpointValueText.alignment = TextAnchor.MiddleLeft;
            _roomEndpointValueText.color = ColorAccentAmber;
            _roomEndpointValueText.text = "ENDPOINT: SYNCHRONIZING...";

            _roomCopyEndpointBtn = CreateStyledButton("Btn_CopyEndpoint", epBox.transform, "COPY CODE / IP", new Vector2(114f, 30f), CopyRoomEndpointInfo, ColorTextWhite, new Color(0.16f, 0.12f, 0.04f));
            var copyRt = _roomCopyEndpointBtn.GetComponent<RectTransform>();
            copyRt.anchorMin = new Vector2(1f, 0.5f);
            copyRt.anchorMax = new Vector2(1f, 0.5f);
            copyRt.pivot = new Vector2(1f, 0.5f);
            copyRt.anchoredPosition = new Vector2(-6f, 0f);

            // Roster table header
            var colHdrGo = CreateUIObject("RosterHeader", _roomWaitingPanel.transform);
            var colHdrRt = colHdrGo.GetComponent<RectTransform>();
            colHdrRt.anchorMin = new Vector2(0.5f, 1f);
            colHdrRt.anchorMax = new Vector2(0.5f, 1f);
            colHdrRt.pivot = new Vector2(0.5f, 1f);
            colHdrRt.anchoredPosition = new Vector2(0f, -150f);
            colHdrRt.sizeDelta = new Vector2(700f, 22f);
            var colHdrTxt = colHdrGo.AddComponent<Text>();
            colHdrTxt.font = _tacticalFont;
            colHdrTxt.fontSize = 11;
            colHdrTxt.fontStyle = FontStyle.Bold;
            colHdrTxt.alignment = TextAnchor.MiddleLeft;
            colHdrTxt.color = ColorTextMuted;
            colHdrTxt.text = "   SURVIVOR                                      ROLE                ALIGNMENT              STATUS";

            // Roster list container
            var rosterFrame = CreateUIObject("RosterFrame", _roomWaitingPanel.transform);
            var rfRt = rosterFrame.GetComponent<RectTransform>();
            rfRt.anchorMin = new Vector2(0.5f, 1f);
            rfRt.anchorMax = new Vector2(0.5f, 1f);
            rfRt.pivot = new Vector2(0.5f, 1f);
            rfRt.anchoredPosition = new Vector2(0f, -176f);
            rfRt.sizeDelta = new Vector2(700f, 304f);
            var rfBg = rosterFrame.AddComponent<Image>();
            rfBg.sprite = ProceduralUISprites.GetRoundedBoxSprite();
            rfBg.type = Image.Type.Sliced;
            rfBg.color = new Color(0.03f, 0.05f, 0.03f, 0.92f);
            var rfOutline = rosterFrame.AddComponent<Outline>();
            rfOutline.effectColor = ColorBorderGreen;
            rfOutline.effectDistance = new Vector2(1f, -1f);

            var contentGo = CreateUIObject("RosterContent", rosterFrame.transform);
            var contentRt = contentGo.GetComponent<RectTransform>();
            contentRt.anchorMin = Vector2.zero;
            contentRt.anchorMax = Vector2.one;
            contentRt.offsetMin = new Vector2(10f, 10f);
            contentRt.offsetMax = new Vector2(-10f, -10f);
            var vlg = contentGo.AddComponent<VerticalLayoutGroup>();
            vlg.spacing = 6;
            vlg.childControlWidth = true;
            vlg.childControlHeight = false;
            vlg.childForceExpandWidth = true;
            vlg.childForceExpandHeight = false;
            _roomRosterContent = contentGo.transform;

            // Status banner
            var statusGo = CreateUIObject("RoomStatusBanner", _roomWaitingPanel.transform);
            var statusRt = statusGo.GetComponent<RectTransform>();
            statusRt.anchorMin = new Vector2(0.5f, 1f);
            statusRt.anchorMax = new Vector2(0.5f, 1f);
            statusRt.pivot = new Vector2(0.5f, 1f);
            statusRt.anchoredPosition = new Vector2(0f, -492f);
            statusRt.sizeDelta = new Vector2(700f, 28f);
            _roomStatusBannerText = statusGo.AddComponent<Text>();
            _roomStatusBannerText.font = _tacticalFont;
            _roomStatusBannerText.fontSize = 13;
            _roomStatusBannerText.fontStyle = FontStyle.Bold;
            _roomStatusBannerText.alignment = TextAnchor.MiddleCenter;
            _roomStatusBannerText.supportRichText = true;
            _roomStatusBannerText.color = ColorAccentAmber;
            _roomStatusBannerText.text = "WAITING FOR ALL SURVIVORS TO READY UP...";

            // Bottom action buttons
            var actRow = CreateUIObject("RoomActionRow", _roomWaitingPanel.transform);
            var actRt = actRow.GetComponent<RectTransform>();
            actRt.anchorMin = new Vector2(0.5f, 1f);
            actRt.anchorMax = new Vector2(0.5f, 1f);
            actRt.pivot = new Vector2(0.5f, 1f);
            actRt.anchoredPosition = new Vector2(0f, -534f);
            actRt.sizeDelta = new Vector2(700f, 48f);
            var actHlg = actRow.AddComponent<HorizontalLayoutGroup>();
            actHlg.spacing = 14;
            actHlg.childControlWidth = true;
            actHlg.childControlHeight = true;
            actHlg.childForceExpandWidth = true;

            CreateStyledButton("Btn_LeaveRoom", actRow.transform, "LEAVE ROOM", new Vector2(180f, 48f), DisconnectSession, new Color(0.95f, 0.35f, 0.35f));

            _roomReadyToggleBtn = CreateStyledButton("Btn_ReadyToggle", actRow.transform, "READY UP", new Vector2(240f, 48f), () =>
            {
                Scorched.Combat.NetworkMatchManager.Instance?.ToggleLocalReady();
            }, ColorActiveGreen, new Color(0.06f, 0.16f, 0.06f));
            _roomReadyToggleBtnText = _roomReadyToggleBtn.GetComponentInChildren<Text>();

            _roomStartMatchBtn = CreateStyledButton("Btn_StartMatch", actRow.transform, "START MATCH", new Vector2(250f, 48f), () =>
            {
                Scorched.Audio.ScorchedAudioManager.Instance?.PlayRoomCreationSFX();
                Scorched.Combat.NetworkMatchManager.Instance?.RequestStartMatchAsHost();
            }, ColorAccentAmber, new Color(0.18f, 0.12f, 0.03f));
            _roomStartMatchBtnText = _roomStartMatchBtn.GetComponentInChildren<Text>();

            _roomWaitingPanel.SetActive(false);
        }

        private void BuildLoadingScreen(Transform parent)
        {
            _loadingScreenPanel = CreateUIObject("Screen_Loading", parent);
            var rt = _loadingScreenPanel.GetComponent<RectTransform>();
            rt.anchorMin = Vector2.zero;
            rt.anchorMax = Vector2.one;
            rt.sizeDelta = Vector2.zero;

            // Fullscreen dark solid backing + Nano Banana loading artwork
            var fallbackBg = _loadingScreenPanel.AddComponent<Image>();
            fallbackBg.sprite = ProceduralUISprites.GetSolidWhiteSprite();
            fallbackBg.color = new Color(0.03f, 0.04f, 0.03f, 1.0f);

            var artGo = CreateUIObject("LoadingArtImage", _loadingScreenPanel.transform);
            var artRt = artGo.GetComponent<RectTransform>();
            artRt.anchorMin = Vector2.zero;
            artRt.anchorMax = Vector2.one;
            artRt.sizeDelta = Vector2.zero;
            _loadingBgImage = artGo.AddComponent<Image>();
            _loadingBgSprite = Resources.Load<Sprite>("UI/loading_screen_scorched");
            if (_loadingBgSprite != null)
            {
                _loadingBgImage.sprite = _loadingBgSprite;
                _loadingBgImage.color = Color.white;
            }
            else
            {
                _loadingBgImage.sprite = ProceduralUISprites.GetSolidWhiteSprite();
                _loadingBgImage.color = new Color(0.05f, 0.06f, 0.04f, 1.0f);
            }
            _loadingBgImage.preserveAspect = false;

            // Subtle dark bottom HUD scrim so tactical typography & bar remain crisp over any frame edge
            var bottomScrim = CreateUIObject("BottomScrim", _loadingScreenPanel.transform);
            var bsRt = bottomScrim.GetComponent<RectTransform>();
            bsRt.anchorMin = new Vector2(0f, 0f);
            bsRt.anchorMax = new Vector2(1f, 0.30f);
            bsRt.sizeDelta = Vector2.zero;
            var bsImg = bottomScrim.AddComponent<Image>();
            bsImg.sprite = ProceduralUISprites.GetSolidWhiteSprite();
            bsImg.color = new Color(0.03f, 0.04f, 0.03f, 0.88f);

            // Top-left tactical operation strip
            var topStrip = CreateUIObject("TopHeaderStrip", _loadingScreenPanel.transform);
            var tsRt = topStrip.GetComponent<RectTransform>();
            tsRt.anchorMin = new Vector2(0f, 1f);
            tsRt.anchorMax = new Vector2(1f, 1f);
            tsRt.pivot = new Vector2(0.5f, 1f);
            tsRt.anchoredPosition = Vector2.zero;
            tsRt.sizeDelta = new Vector2(0f, 84f);
            var tsImg = topStrip.AddComponent<Image>();
            tsImg.sprite = ProceduralUISprites.GetSolidWhiteSprite();
            tsImg.color = new Color(0.03f, 0.04f, 0.03f, 0.78f);

            var titleGo = CreateUIObject("LoadingTitle", topStrip.transform);
            var titleRt = titleGo.GetComponent<RectTransform>();
            titleRt.anchorMin = new Vector2(0f, 0.5f);
            titleRt.anchorMax = new Vector2(0.75f, 1f);
            titleRt.offsetMin = new Vector2(48f, 0f);
            titleRt.offsetMax = new Vector2(0f, -8f);
            var titleTxt = titleGo.AddComponent<Text>();
            titleTxt.font = _tacticalFont;
            titleTxt.fontSize = 28;
            titleTxt.fontStyle = FontStyle.Bold;
            titleTxt.alignment = TextAnchor.LowerLeft;
            titleTxt.color = ColorAccentAmber;
            titleTxt.text = "SCORCHED // DEPLOYMENT BARRIER";

            var subGo = CreateUIObject("LoadingSubtitle", topStrip.transform);
            var subRt = subGo.GetComponent<RectTransform>();
            subRt.anchorMin = new Vector2(0f, 0f);
            subRt.anchorMax = new Vector2(0.75f, 0.5f);
            subRt.offsetMin = new Vector2(48f, 8f);
            subRt.offsetMax = Vector2.zero;
            var subTxt = subGo.AddComponent<Text>();
            subTxt.font = _tacticalFont;
            subTxt.fontSize = 12;
            subTxt.fontStyle = FontStyle.Bold;
            subTxt.alignment = TextAnchor.UpperLeft;
            subTxt.color = ColorTextMuted;
            subTxt.text = "SYNCHRONIZING ALL OPERATIVES — MATCH COMMENCES SIMULTANEOUSLY AT 100% READY";

            // Center-bottom tactical progress card
            var hudBox = CreateUIObject("LoadingFooterHUD", bottomScrim.transform);
            var hbRt = hudBox.GetComponent<RectTransform>();
            hbRt.anchorMin = new Vector2(0.5f, 0.5f);
            hbRt.anchorMax = new Vector2(0.5f, 0.5f);
            hbRt.pivot = new Vector2(0.5f, 0.5f);
            hbRt.sizeDelta = new Vector2(960f, 156f);

            var statusGo = CreateUIObject("LoadingStatusText", hudBox.transform);
            var stRt = statusGo.GetComponent<RectTransform>();
            stRt.anchorMin = new Vector2(0f, 1f);
            stRt.anchorMax = new Vector2(0.65f, 1f);
            stRt.pivot = new Vector2(0f, 1f);
            stRt.anchoredPosition = new Vector2(0f, -10f);
            stRt.sizeDelta = new Vector2(0f, 28f);
            _loadingStatusText = statusGo.AddComponent<Text>();
            _loadingStatusText.font = _tacticalFont;
            _loadingStatusText.fontSize = 16;
            _loadingStatusText.fontStyle = FontStyle.Bold;
            _loadingStatusText.alignment = TextAnchor.MiddleLeft;
            _loadingStatusText.color = ColorTextWhite;
            _loadingStatusText.text = "DEPLOYING TO SECTOR 04 // INITIALIZING LOCAL SYSTEMS...";

            var syncGo = CreateUIObject("LoadingRosterSync", hudBox.transform);
            var syRt = syncGo.GetComponent<RectTransform>();
            syRt.anchorMin = new Vector2(0.60f, 1f);
            syRt.anchorMax = new Vector2(1f, 1f);
            syRt.pivot = new Vector2(1f, 1f);
            syRt.anchoredPosition = new Vector2(0f, -10f);
            syRt.sizeDelta = new Vector2(0f, 28f);
            _loadingRosterSyncText = syncGo.AddComponent<Text>();
            _loadingRosterSyncText.font = _tacticalFont;
            _loadingRosterSyncText.fontSize = 15;
            _loadingRosterSyncText.fontStyle = FontStyle.Bold;
            _loadingRosterSyncText.alignment = TextAnchor.MiddleRight;
            _loadingRosterSyncText.color = ColorAccentAmber;
            _loadingRosterSyncText.text = "SURVIVORS SYNCED: 0 / 1";

            // Progress bar track
            var trackGo = CreateUIObject("LoadingBarTrack", hudBox.transform);
            var trRt = trackGo.GetComponent<RectTransform>();
            trRt.anchorMin = new Vector2(0f, 1f);
            trRt.anchorMax = new Vector2(1f, 1f);
            trRt.pivot = new Vector2(0.5f, 1f);
            trRt.anchoredPosition = new Vector2(0f, -48f);
            trRt.sizeDelta = new Vector2(0f, 16f);
            var trImg = trackGo.AddComponent<Image>();
            trImg.sprite = ProceduralUISprites.GetSolidWhiteSprite();
            trImg.color = new Color(0.08f, 0.11f, 0.08f, 1f);
            var trOutline = trackGo.AddComponent<Outline>();
            trOutline.effectColor = ColorBorderGreen;
            trOutline.effectDistance = new Vector2(1f, -1f);

            var fillGo = CreateUIObject("LoadingBarFill", trackGo.transform);
            _loadingProgressFillRt = fillGo.GetComponent<RectTransform>();
            _loadingProgressFillRt.anchorMin = new Vector2(0f, 0f);
            _loadingProgressFillRt.anchorMax = new Vector2(0.1f, 1f);
            _loadingProgressFillRt.offsetMin = new Vector2(2f, 2f);
            _loadingProgressFillRt.offsetMax = new Vector2(-2f, -2f);
            _loadingProgressFillImg = fillGo.AddComponent<Image>();
            _loadingProgressFillImg.sprite = ProceduralUISprites.GetSolidWhiteSprite();
            _loadingProgressFillImg.color = ColorAccentAmber;

            // Tip text
            var tipGo = CreateUIObject("LoadingTip", hudBox.transform);
            var tipRt = tipGo.GetComponent<RectTransform>();
            tipRt.anchorMin = new Vector2(0f, 1f);
            tipRt.anchorMax = new Vector2(1f, 1f);
            tipRt.pivot = new Vector2(0.5f, 1f);
            tipRt.anchoredPosition = new Vector2(0f, -84f);
            tipRt.sizeDelta = new Vector2(0f, 44f);
            _loadingTipText = tipGo.AddComponent<Text>();
            _loadingTipText.font = _tacticalFont;
            _loadingTipText.fontSize = 13;
            _loadingTipText.alignment = TextAnchor.UpperLeft;
            _loadingTipText.color = ColorTextMuted;
            _loadingTipText.text = LoadingTips[0];

            _loadingScreenPanel.SetActive(false);
        }

        private void RefreshRoomWaitingUI()
        {
            if (_roomWaitingPanel == null) return;

            var matchMgr = Scorched.Combat.NetworkMatchManager.Instance;
            var netMgr = NetworkManager.Singleton;
            bool isHost = netMgr != null && netMgr.IsServer;

            if (matchMgr == null)
            {
                return;
            }

            if (_roomHeaderTitleText != null)
            {
                _roomHeaderTitleText.text = $"// STAGING ROOM: {matchMgr.RoomName.ToUpperInvariant()}";
            }

            if (_roomMetaInfoText != null)
            {
                string modeTag = matchMgr.CurrentGameMode switch
                {
                    Scorched.Combat.GameMode.TeamMatch => "<color=#38D4F5>[TEAM MATCH 4v4]</color>",
                    Scorched.Combat.GameMode.RankedFreeForAll => "<color=#F5A623>[RANKED FFA]</color>",
                    Scorched.Combat.GameMode.PvE => "<color=#52E6B8>[PVE CO-OP • PVE MAP]</color>",
                    _ => "<color=#F5A623>[FREE FOR ALL]</color>"
                };
                string weatherTag = matchMgr.IsPvEMode
                    ? "<color=#00D2FF>[RAINY & STORMY NIGHT]</color>"
                    : matchMgr.RoomWeatherMode switch
                    {
                        Scorched.Survival.WeatherAnomalyMode.MonsoonDeluge => "<color=#00D2FF>[MONSOON DELUGE]</color>",
                        Scorched.Survival.WeatherAnomalyMode.Random => "<color=#66FF66>[RANDOM CLIMATE]</color>",
                        _ => "<color=#FFB040>[SOLAR DROUGHT]</color>"
                    };
                _roomMetaInfoText.text = $"{modeTag}   {weatherTag}   |   SURVIVORS: {matchMgr.TotalRoomPlayersCount} / {matchMgr.RoomMaxPlayers}   |   READY: {matchMgr.ReadyPlayersCount} / {matchMgr.TotalRoomPlayersCount}";
            }

            if (_roomEndpointValueText != null)
            {
                string ep = matchMgr.RoomEndpointInfo;
                if (string.IsNullOrWhiteSpace(ep))
                {
                    var connMgr = ScorchedNetworkConnectionManager.Instance;
                    if (connMgr != null && connMgr.ActiveMode == ScorchedConnectionMode.OnlineRelay && !string.IsNullOrEmpty(connMgr.ActiveJoinCode))
                    {
                        ep = $"RELAY CODE: {connMgr.ActiveJoinCode}";
                    }
                    else
                    {
                        ep = $"LAN ENDPOINT: {ScorchedNetworkConnectionManager.GetPrimaryLanIp()}:7777";
                    }
                }
                _roomEndpointValueText.text = ep;
            }

            // Rebuild player slot rows cleanly
            for (int i = 0; i < _roomSlotRows.Count; i++)
            {
                if (_roomSlotRows[i] != null) Destroy(_roomSlotRows[i]);
            }
            _roomSlotRows.Clear();

            var slots = matchMgr.RoomSlots;
            if (slots != null && _roomRosterContent != null)
            {
                if (slots.Count == 0)
                {
                    var syncRow = CreateUIObject("SyncingRow", _roomRosterContent);
                    syncRow.GetComponent<RectTransform>().sizeDelta = new Vector2(680f, 34f);
                    var st = syncRow.AddComponent<Text>();
                    st.font = _tacticalFont;
                    st.fontSize = 13;
                    st.alignment = TextAnchor.MiddleCenter;
                    st.color = ColorAccentAmber;
                    st.text = "SYNCHRONIZING ROOM ROSTER WITH HOST...";
                    _roomSlotRows.Add(syncRow);
                }
                else
                {
                    for (int i = 0; i < slots.Count; i++)
                    {
                        _roomSlotRows.Add(CreateRoomSlotRow(slots[i], matchMgr.CurrentGameMode));
                    }
                }
            }

            // Update Ready toggle button
            bool localReady = matchMgr.LocalPlayerIsReady;
            if (_roomReadyToggleBtn != null && _roomReadyToggleBtnText != null)
            {
                _roomReadyToggleBtnText.text = localReady ? "READY [CLICK TO CANCEL]" : "READY UP";
                _roomReadyToggleBtnText.color = localReady ? ColorAccentAmber : ColorActiveGreen;
                var img = _roomReadyToggleBtn.GetComponent<Image>();
                if (img != null)
                {
                    img.color = localReady ? new Color(0.18f, 0.14f, 0.04f, 0.96f) : new Color(0.05f, 0.18f, 0.05f, 0.96f);
                }
            }

            // Host Start Match button
            bool allReady = matchMgr.AllPlayersReady;
            bool pveCountOk = matchMgr.IsPveRoomCountValid;
            bool canStartMatch = isHost && allReady && pveCountOk;
            if (_roomStartMatchBtn != null)
            {
                _roomStartMatchBtn.gameObject.SetActive(isHost);
                _roomStartMatchBtn.interactable = canStartMatch;
                if (_roomStartMatchBtnText != null)
                {
                    if (!pveCountOk)
                    {
                        _roomStartMatchBtnText.text = $"NEED 1–8 PLAYERS ({matchMgr.TotalRoomPlayersCount}/8)";
                        _roomStartMatchBtnText.color = ColorAccentAmber;
                    }
                    else
                    {
                        _roomStartMatchBtnText.text = allReady
                            ? "START MATCH [DEPLOY ALL]"
                            : $"WAITING READY ({matchMgr.ReadyPlayersCount}/{matchMgr.TotalRoomPlayersCount})";
                        _roomStartMatchBtnText.color = allReady ? ColorActiveGreen : ColorTextMuted;
                    }
                }
                var img = _roomStartMatchBtn.GetComponent<Image>();
                if (img != null)
                {
                    img.color = canStartMatch ? new Color(0.06f, 0.22f, 0.06f, 0.98f) : new Color(0.09f, 0.11f, 0.09f, 0.7f);
                }
            }

            if (_roomStatusBannerText != null)
            {
                if (matchMgr.TotalRoomPlayersCount == 0)
                {
                    _roomStatusBannerText.text = "<color=#F5A623>SYNCHRONIZING STAGING ROOM STATE...</color>";
                }
                else if (!pveCountOk)
                {
                    _roomStatusBannerText.text = $"<color=#F5A623>PVE SUPPORTS 1 TO 8 SURVIVORS — CURRENT: {matchMgr.TotalRoomPlayersCount}/8.</color>";
                }
                else if (allReady)
                {
                    _roomStatusBannerText.text = isHost
                        ? "<color=#3AEB3A>ALL SURVIVORS READY — CLICK [START MATCH] FOR SYNCHRONIZED DEPLOYMENT!</color>"
                        : "<color=#3AEB3A>ALL SURVIVORS READY — STANDING BY FOR HOST TO START MATCH...</color>";
                }
                else
                {
                    int remaining = matchMgr.TotalRoomPlayersCount - matchMgr.ReadyPlayersCount;
                    _roomStatusBannerText.text = $"<color=#F5A623>WAITING FOR {remaining} SURVIVOR(S) TO PRESS [READY UP]...</color>";
                }
            }
        }

        private GameObject CreateRoomSlotRow(Scorched.Combat.RoomPlayerSlot slot, Scorched.Combat.GameMode mode)
        {
            var row = CreateUIObject($"Slot_{slot.ClientId}", _roomRosterContent);
            row.GetComponent<RectTransform>().sizeDelta = new Vector2(680f, 34f);

            var bg = row.AddComponent<Image>();
            bg.sprite = ProceduralUISprites.GetRoundedBoxSprite();
            bg.type = Image.Type.Sliced;
            bg.color = slot.IsReady
                ? new Color(0.07f, 0.16f, 0.07f, 0.90f)
                : new Color(0.11f, 0.13f, 0.11f, 0.85f);

            var outline = row.AddComponent<Outline>();
            outline.effectColor = slot.IsReady ? ColorActiveGreen : ColorBorderGreen;
            outline.effectDistance = new Vector2(1f, -1f);

            var hlg = row.AddComponent<HorizontalLayoutGroup>();
            hlg.padding = new RectOffset(14, 14, 4, 4);
            hlg.spacing = 10;
            hlg.childControlWidth = false;
            hlg.childControlHeight = true;
            hlg.childForceExpandWidth = false;
            hlg.childForceExpandHeight = true;

            ulong localCid = NetworkManager.Singleton != null ? NetworkManager.Singleton.LocalClientId : ulong.MaxValue;
            string nameSuffix = slot.ClientId == localCid ? " (YOU)" : string.Empty;
            CreateRoomSlotCol(row.transform, "Col_Name", $"{slot.DisplayName}{nameSuffix}", 240f, TextAnchor.MiddleLeft, ColorTextWhite);
            CreateRoomSlotCol(row.transform, "Col_Role", slot.IsHost ? "[HOST]" : "[JOINED]", 105f, TextAnchor.MiddleCenter, slot.IsHost ? ColorAccentAmber : ColorTextMuted);

            string teamText;
            Color teamColor;
            if (mode == Scorched.Combat.GameMode.PvE)
            {
                teamText = "[PVE CO-OP]";
                teamColor = new Color(0.32f, 0.90f, 0.72f);
            }
            else if (mode == Scorched.Combat.GameMode.TeamMatch)
            {
                teamText = slot.Team == 0 ? "[ALPHA]" : "[BRAVO]";
                teamColor = slot.Team == 0 ? new Color(0.22f, 0.83f, 0.96f) : new Color(0.96f, 0.45f, 0.25f);
            }
            else if (mode == Scorched.Combat.GameMode.RankedFreeForAll)
            {
                teamText = "[RANKED FFA]";
                teamColor = ColorAccentAmber;
            }
            else
            {
                teamText = "[FFA]";
                teamColor = ColorAccentAmber;
            }
            CreateRoomSlotCol(row.transform, "Col_Team", teamText, 120f, TextAnchor.MiddleCenter, teamColor);
            CreateRoomSlotCol(row.transform, "Col_Status", slot.IsReady ? "[ READY ]" : "[ WAITING ]", 160f, TextAnchor.MiddleRight, slot.IsReady ? ColorActiveGreen : ColorAccentAmber);

            return row;
        }

        private void CreateRoomSlotCol(Transform parent, string colName, string label, float width, TextAnchor align, Color color)
        {
            var go = CreateUIObject(colName, parent);
            go.GetComponent<RectTransform>().sizeDelta = new Vector2(width, 26f);
            var txt = go.AddComponent<Text>();
            txt.font = _tacticalFont;
            txt.fontSize = 12;
            txt.fontStyle = FontStyle.Bold;
            txt.alignment = align;
            txt.color = color;
            txt.text = label;
        }

        private void CopyRoomEndpointInfo()
        {
            var matchMgr = Scorched.Combat.NetworkMatchManager.Instance;
            if (matchMgr == null) return;

            string raw = matchMgr.RoomEndpointInfo ?? string.Empty;
            string toCopy = raw;
            if (raw.StartsWith("RELAY CODE: ", StringComparison.OrdinalIgnoreCase))
            {
                toCopy = raw.Substring("RELAY CODE: ".Length).Trim();
            }
            else if (raw.StartsWith("LAN IP: ", StringComparison.OrdinalIgnoreCase))
            {
                toCopy = raw.Substring("LAN IP: ".Length).Trim();
            }

            if (!string.IsNullOrEmpty(toCopy))
            {
                GUIUtility.systemCopyBuffer = toCopy;
                if (_roomStatusBannerText != null)
                {
                    _roomStatusBannerText.text = $"<color=#3AEB3A>COPIED TO CLIPBOARD: {toCopy}</color>";
                }
            }
        }

        private void UpdateLoadingScreenVisuals()
        {
            var matchMgr = Scorched.Combat.NetworkMatchManager.Instance;
            int total = matchMgr != null ? Mathf.Max(1, matchMgr.TotalRoomPlayersCount) : 1;
            int loaded = matchMgr != null ? matchMgr.LoadedPlayersCount : 0;
            bool localLoaded = matchMgr != null && matchMgr.LocalPlayerIsLoaded;

            float targetFraction = Mathf.Clamp01((float)loaded / total);
            float floorFraction = localLoaded ? 0.55f : 0.25f;
            float desired = Mathf.Max(floorFraction, targetFraction);
            _loadingVisualProgress = Mathf.MoveTowards(_loadingVisualProgress, desired, Time.unscaledDeltaTime * 0.9f);

            if (_loadingProgressFillRt != null)
            {
                _loadingProgressFillRt.anchorMax = new Vector2(Mathf.Clamp(_loadingVisualProgress, 0.05f, 1f), 1f);
            }

            if (_loadingProgressFillImg != null)
            {
                _loadingProgressFillImg.color = (loaded >= total) ? ColorActiveGreen : ColorAccentAmber;
            }

            if (_loadingRosterSyncText != null)
            {
                _loadingRosterSyncText.text = $"SURVIVORS SYNCED: {loaded} / {total}";
                _loadingRosterSyncText.color = (loaded >= total) ? ColorActiveGreen : ColorAccentAmber;
            }

            if (_loadingStatusText != null)
            {
                if (loaded >= total)
                {
                    _loadingStatusText.text = "ALL OPERATIVES SYNCHRONIZED — LAUNCHING MATCH!";
                }
                else if (localLoaded)
                {
                    _loadingStatusText.text = $"LOCAL SYSTEMS READY — WAITING FOR OTHER SURVIVORS ({loaded}/{total})...";
                }
                else
                {
                    _loadingStatusText.text = "DEPLOYING TO SECTOR 04 // LOADING OPERATIVE ASSETS...";
                }
            }

            if (_loadingTipText != null && Time.realtimeSinceStartup >= _nextLoadingTipTime)
            {
                _nextLoadingTipTime = Time.realtimeSinceStartup + 4.5f;
                _loadingTipIndex = (_loadingTipIndex + 1) % LoadingTips.Length;
                _loadingTipText.text = LoadingTips[_loadingTipIndex];
            }
        }

        private void SyncMenuBackdropCamera()
        {
            if (this == null || gameObject == null) return;
            var activeScene = UnityEngine.SceneManagement.SceneManager.GetActiveScene();
            if (activeScene.IsValid() && activeScene.name != "MainMenu")
            {
                if (_menuBackdropCamera != null && _menuBackdropCamera.enabled)
                {
                    _menuBackdropCamera.enabled = false;
                }
                return;
            }

            bool menuNeedsBackdrop = IsMenuOpen;
            if (!menuNeedsBackdrop)
            {
                if (_menuBackdropCamera != null && _menuBackdropCamera.enabled)
                {
                    _menuBackdropCamera.enabled = false;
                }
                return;
            }

            bool otherCameraRendering = false;
            var cams = Camera.allCameras;
            for (int i = 0; i < cams.Length; i++)
            {
                var c = cams[i];
                if (c == null || c == _menuBackdropCamera) continue;

                // Dedicated 3D Operator & Industrial Compound showcase camera in MainMenu.unity must remain untouched.
                if (c.name == "MainMenu_3DCamera")
                {
                    if (!c.enabled) c.enabled = true;
                    otherCameraRendering = true;
                    break;
                }

                if (c.enabled && c.gameObject.activeInHierarchy)
                {
                    otherCameraRendering = true;
                    break;
                }
            }

            if (otherCameraRendering)
            {
                if (_menuBackdropCamera != null && _menuBackdropCamera.enabled)
                {
                    _menuBackdropCamera.enabled = false;
                }
                return;
            }

            if (_menuBackdropCamera == null)
            {
                var camGo = new GameObject("MainMenuBackdropCamera");
                camGo.transform.SetParent(transform, false);
                _menuBackdropCamera = camGo.AddComponent<Camera>();
                _menuBackdropCamera.clearFlags = CameraClearFlags.Skybox;
                _menuBackdropCamera.backgroundColor = new Color(0.14f, 0.09f, 0.05f, 1f);
                _menuBackdropCamera.cullingMask = ~0;
                _menuBackdropCamera.fieldOfView = 62f;
                _menuBackdropCamera.depth = -100f;
                camGo.transform.position = new Vector3(14f, 22f, -38f);
                camGo.transform.rotation = Quaternion.Euler(11f, -18f, 0f);
            }

            if (!_menuBackdropCamera.enabled)
            {
                _menuBackdropCamera.enabled = true;
            }

            float t = Time.unscaledTime * 0.14f;
            _menuBackdropCamera.transform.position = new Vector3(14f + Mathf.Sin(t) * 6f, 22f + Mathf.Cos(t * 0.7f) * 1.2f, -38f + Mathf.Cos(t) * 4f);
            _menuBackdropCamera.transform.rotation = Quaternion.Euler(10.5f, -18f + Mathf.Sin(t * 0.5f) * 6f, 0f);
        }
        #endregion

        #region UI Component Helpers
        private static GameObject CreateUIObject(string name, Transform parent)
        {
            var go = new GameObject(name, typeof(RectTransform));
            go.transform.SetParent(parent, false);
            return go;
        }

        private static Font GetDefaultFont()
        {
            var font = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
            if (font == null)
            {
                font = Resources.GetBuiltinResource<Font>("Arial.ttf");
            }
            return font;
        }

        private void CreateModalHeader(string name, Transform parent, string title, float width = 500f)
        {
            var hdrGo = CreateUIObject(name, parent);
            var rt = hdrGo.GetComponent<RectTransform>();
            rt.anchorMin = new Vector2(0.5f, 1f);
            rt.anchorMax = new Vector2(0.5f, 1f);
            rt.pivot = new Vector2(0.5f, 1f);
            rt.anchoredPosition = new Vector2(0f, -20f);
            rt.sizeDelta = new Vector2(width, 36f);

            var txt = hdrGo.AddComponent<Text>();
            txt.font = _tacticalFont;
            txt.fontSize = 20;
            txt.fontStyle = FontStyle.Bold;
            txt.alignment = TextAnchor.MiddleCenter;
            txt.color = ColorAccentAmber;
            txt.text = title;
            txt.horizontalOverflow = HorizontalWrapMode.Overflow;

            CreateHorizontalLine($"{name}_Line", parent, new Vector2(0f, -58f), width + 20f, ColorBorderGreen);
        }

        private void CreateHorizontalLine(string name, Transform parent, Vector2 pos, float width, Color color)
        {
            var lineGo = CreateUIObject(name, parent);
            var rt = lineGo.GetComponent<RectTransform>();
            rt.anchorMin = new Vector2(0.5f, 1f);
            rt.anchorMax = new Vector2(0.5f, 1f);
            rt.pivot = new Vector2(0.5f, 0.5f);
            rt.anchoredPosition = pos;
            rt.sizeDelta = new Vector2(width, 1.5f);

            var img = lineGo.AddComponent<Image>();
            img.sprite = ProceduralUISprites.GetSolidWhiteSprite();
            img.color = color;
        }

        private void CreateLabel(string name, Transform parent, string text, Vector2 pos, float width)
        {
            var lblGo = CreateUIObject(name, parent);
            var rt = lblGo.GetComponent<RectTransform>();
            rt.anchorMin = new Vector2(0.5f, 1f);
            rt.anchorMax = new Vector2(0.5f, 1f);
            rt.pivot = new Vector2(0.5f, 1f);
            rt.anchoredPosition = pos;
            rt.sizeDelta = new Vector2(width, 22f);

            var txt = lblGo.AddComponent<Text>();
            txt.font = _tacticalFont;
            txt.fontSize = 12;
            txt.fontStyle = FontStyle.Bold;
            txt.alignment = TextAnchor.MiddleLeft;
            txt.color = ColorTextMuted;
            txt.text = text;
        }

        private Text CreateValueLabel(string name, Transform parent, string text, Vector2 pos)
        {
            var lblGo = CreateUIObject(name, parent);
            var rt = lblGo.GetComponent<RectTransform>();
            rt.anchorMin = new Vector2(0.5f, 1f);
            rt.anchorMax = new Vector2(0.5f, 1f);
            rt.pivot = new Vector2(0.5f, 1f);
            rt.anchoredPosition = pos;
            rt.sizeDelta = new Vector2(100f, 22f);

            var txt = lblGo.AddComponent<Text>();
            txt.font = _tacticalFont;
            txt.fontSize = 12;
            txt.fontStyle = FontStyle.Bold;
            txt.alignment = TextAnchor.MiddleRight;
            txt.color = ColorActiveGreen;
            txt.text = text;
            return txt;
        }

        private Button CreateStyledButton(string name, Transform parent, string text, Vector2 size, Action onClick, Color? textColor = null, Color? bgColor = null)
        {
            var btnGo = CreateUIObject(name, parent);
            var rt = btnGo.GetComponent<RectTransform>();
            rt.anchorMin = new Vector2(0.5f, 1f);
            rt.anchorMax = new Vector2(0.5f, 1f);
            rt.pivot = new Vector2(0.5f, 1f);
            rt.sizeDelta = size;

            Color tc = textColor ?? ColorTextWhite;
            string skinName = "ui_btn_clean_tactical";
            Color imgTint = Color.white;
            if (tc.r > 0.80f && tc.g < 0.45f)
            {
                skinName = "ui_btn_clean_tactical";
                imgTint = new Color(1.0f, 0.72f, 0.72f, 1f);
            }
            else if (tc.r > 0.80f && tc.g > 0.50f && tc.b < 0.45f)
            {
                skinName = "ui_btn_clean_amber_cta";
                tc = Color.white;
            }
            else if (tc.g > 0.75f && tc.r < 0.50f)
            {
                skinName = "ui_btn_clean_tactical";
                imgTint = new Color(0.84f, 1.0f, 0.88f, 1f);
            }

            var img = btnGo.AddComponent<Image>();
            ScorchedProgressionUIManager.ApplySkinnedSprite(img, skinName, imgTint);

            var btn = btnGo.AddComponent<Button>();
            var colors = btn.colors;
            colors.normalColor = Color.white;
            colors.highlightedColor = new Color(1.08f, 1.04f, 0.96f, 1.0f);
            colors.pressedColor = new Color(0.80f, 0.80f, 0.80f, 1.0f);
            colors.disabledColor = new Color(0.45f, 0.45f, 0.45f, 0.65f);
            btn.colors = colors;

            if (onClick != null)
            {
                btn.onClick.AddListener(() => onClick());
            }

            var txtGo = CreateUIObject("Text", btnGo.transform);
            var txtRt = txtGo.GetComponent<RectTransform>();
            txtRt.anchorMin = Vector2.zero;
            txtRt.anchorMax = Vector2.one;
            txtRt.offsetMin = new Vector2(10f, 4f);
            txtRt.offsetMax = new Vector2(-10f, -4f);

            var txt = txtGo.AddComponent<Text>();
            txt.font = _tacticalFont;
            txt.fontSize = 13;
            txt.fontStyle = FontStyle.Bold;
            txt.alignment = TextAnchor.MiddleCenter;
            txt.color = tc;
            txt.text = text;
            txt.raycastTarget = false;
            ScorchedProgressionUIManager.ApplySafeTextAndMask(btnGo, txt, 10f, 4f, 8, 14, false);

            return btn;
        }

        private InputField CreateInputField(string name, Transform parent, string defaultText, Vector2 pos, float width, float height)
        {
            var inputGo = CreateUIObject(name, parent);
            var rt = inputGo.GetComponent<RectTransform>();
            if (pos != Vector2.zero)
            {
                rt.anchorMin = new Vector2(0.5f, 1f);
                rt.anchorMax = new Vector2(0.5f, 1f);
                rt.pivot = new Vector2(0.5f, 1f);
                rt.anchoredPosition = pos;
            }
            rt.sizeDelta = new Vector2(width, height);

            var img = inputGo.AddComponent<Image>();
            img.sprite = ProceduralUISprites.GetRoundedBoxSprite();
            img.type = Image.Type.Sliced;
            img.color = ColorInputBg;

            var outline = inputGo.AddComponent<Outline>();
            outline.effectColor = ColorBorderGreen;
            outline.effectDistance = new Vector2(1f, -1f);

            // Text component
            var txtGo = CreateUIObject("Text", inputGo.transform);
            var txtRt = txtGo.GetComponent<RectTransform>();
            txtRt.anchorMin = Vector2.zero;
            txtRt.anchorMax = Vector2.one;
            txtRt.offsetMin = new Vector2(10f, 2f);
            txtRt.offsetMax = new Vector2(-10f, -2f);

            var txt = txtGo.AddComponent<Text>();
            txt.font = _tacticalFont;
            txt.fontSize = 13;
            txt.alignment = TextAnchor.MiddleLeft;
            txt.color = ColorTextWhite;

            // Placeholder component
            var phGo = CreateUIObject("Placeholder", inputGo.transform);
            var phRt = phGo.GetComponent<RectTransform>();
            phRt.anchorMin = Vector2.zero;
            phRt.anchorMax = Vector2.one;
            phRt.offsetMin = new Vector2(10f, 2f);
            phRt.offsetMax = new Vector2(-10f, -2f);

            var phTxt = phGo.AddComponent<Text>();
            phTxt.font = _tacticalFont;
            phTxt.fontSize = 13;
            phTxt.fontStyle = FontStyle.Italic;
            phTxt.alignment = TextAnchor.MiddleLeft;
            phTxt.color = new Color(0.4f, 0.5f, 0.4f, 0.7f);
            phTxt.text = "Enter text...";

            var inputField = inputGo.AddComponent<InputField>();
            inputField.textComponent = txt;
            inputField.placeholder = phTxt;
            inputField.text = defaultText;

            return inputField;
        }

        private Slider CreateSlider(string name, Transform parent, Vector2 pos, float width, float min, float max, Action<float> onValueChanged)
        {
            var sliderGo = CreateUIObject(name, parent);
            var rt = sliderGo.GetComponent<RectTransform>();
            rt.anchorMin = new Vector2(0.5f, 1f);
            rt.anchorMax = new Vector2(0.5f, 1f);
            rt.pivot = new Vector2(0.5f, 1f);
            rt.anchoredPosition = pos;
            rt.sizeDelta = new Vector2(width, 22f);

            // Background track
            var bgGo = CreateUIObject("Background", sliderGo.transform);
            var bgRt = bgGo.GetComponent<RectTransform>();
            bgRt.anchorMin = new Vector2(0f, 0.35f);
            bgRt.anchorMax = new Vector2(1f, 0.65f);
            bgRt.sizeDelta = Vector2.zero;
            var bgImg = bgGo.AddComponent<Image>();
            bgImg.sprite = ProceduralUISprites.GetSolidWhiteSprite();
            bgImg.color = new Color(0.12f, 0.16f, 0.12f, 1.0f);

            // Fill area
            var fillArea = CreateUIObject("Fill Area", sliderGo.transform);
            var faRt = fillArea.GetComponent<RectTransform>();
            faRt.anchorMin = new Vector2(0f, 0.35f);
            faRt.anchorMax = new Vector2(1f, 0.65f);
            faRt.offsetMin = new Vector2(5f, 0f);
            faRt.offsetMax = new Vector2(-5f, 0f);

            var fillGo = CreateUIObject("Fill", fillArea.transform);
            var fillRt = fillGo.GetComponent<RectTransform>();
            fillRt.sizeDelta = Vector2.zero;
            var fillImg = fillGo.AddComponent<Image>();
            fillImg.sprite = ProceduralUISprites.GetSolidWhiteSprite();
            fillImg.color = ColorActiveGreen;

            // Handle area
            var handleArea = CreateUIObject("Handle Slide Area", sliderGo.transform);
            var haRt = handleArea.GetComponent<RectTransform>();
            haRt.anchorMin = Vector2.zero;
            haRt.anchorMax = Vector2.one;
            haRt.offsetMin = new Vector2(10f, 0f);
            haRt.offsetMax = new Vector2(-10f, 0f);

            var handleGo = CreateUIObject("Handle", handleArea.transform);
            var handleRt = handleGo.GetComponent<RectTransform>();
            handleRt.sizeDelta = new Vector2(16f, 22f);
            var handleImg = handleGo.AddComponent<Image>();
            handleImg.sprite = ProceduralUISprites.GetRoundedBoxSprite();
            handleImg.type = Image.Type.Sliced;
            handleImg.color = ColorAccentAmber;

            var slider = sliderGo.AddComponent<Slider>();
            slider.fillRect = fillRt;
            slider.handleRect = handleRt;
            slider.targetGraphic = handleImg;
            slider.direction = Slider.Direction.LeftToRight;
            slider.minValue = min;
            slider.maxValue = max;

            if (onValueChanged != null)
            {
                slider.onValueChanged.AddListener(v => onValueChanged(v));
            }

            return slider;
        }
        #endregion
    }
}
