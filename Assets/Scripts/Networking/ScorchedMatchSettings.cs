using System;
using System.Collections;
using Unity.Netcode;
using UnityEngine;
using UnityEngine.SceneManagement;
using Scorched.Combat;
using Scorched.Player;
using Scorched.Survival;
using Scorched.UI;

namespace Scorched.Networking
{
    public enum ScorchedCrossSceneConnectionMode
    {
        None = 0,
        HostLAN = 1,
        HostRelay = 2,
        JoinLAN = 3,
        JoinRelay = 4
    }

    /// <summary>
    /// Persistent Cross-Scene Multiplayer Bootstrapper (DontDestroyOnLoad).
    /// Stores Room Configuration, Weather Mode, and Connection Mode from MainMenu.unity (Build Index 0),
    /// loads Level 0 - Test Environment.unity (Build Index 1), executes the Host/Client start once the combat
    /// scene and its NetworkMatchManager/HeatwaveHazardManager/Terrain are loaded, and runs the post-load
    /// OnCombatSceneReady grounding and HUD re-binding pass.
    /// </summary>
    [DisallowMultipleComponent]
    public class ScorchedMatchSettings : MonoBehaviour
    {
        public static ScorchedMatchSettings Instance { get; private set; }

        public const string MainMenuSceneName = "MainMenu";
        public const string CombatSceneName = "Level 0 - Test Environment";
        public const string PveCombatSceneName = "PVE Map";

        public static string GetCombatSceneNameForMode(GameMode mode)
            => mode == GameMode.PvE ? PveCombatSceneName : CombatSceneName;

        public static bool IsCombatSceneName(string sceneName)
            => string.Equals(sceneName, CombatSceneName, StringComparison.OrdinalIgnoreCase)
            || string.Equals(sceneName, PveCombatSceneName, StringComparison.OrdinalIgnoreCase);

        public string TargetCombatSceneName => GetCombatSceneNameForMode(SelectedGameMode);

        [Header("Configured Room & Match Parameters")]
        public string RoomName = "Scorched Match #1";
        public bool IsTeamMatch = false;
        public GameMode SelectedGameMode = GameMode.FreeForAll;
        public int MaxPlayers = 8;
        public WeatherAnomalyMode SelectedWeatherMode = WeatherAnomalyMode.SolarDrought;

        [Header("Connection Parameters")]
        public ScorchedCrossSceneConnectionMode ConnectionMode = ScorchedCrossSceneConnectionMode.None;
        public string TargetIpAddress = "127.0.0.1";
        public ushort TargetPort = 7777;
        public string RelayJoinCode = "";
        public bool HasPendingCombatTransition = false;

        public static ScorchedMatchSettings EnsureInstance()
        {
            if (Instance != null) return Instance;
            Instance = FindAnyObjectByType<ScorchedMatchSettings>();
            if (Instance != null) return Instance;

            var go = new GameObject("ScorchedMatchSettings");
            Instance = go.AddComponent<ScorchedMatchSettings>();
            return Instance;
        }

        private void Awake()
        {
            if (Instance != null && Instance != this)
            {
                if (GetComponents<MonoBehaviour>().Length > 1)
                {
                    Destroy(this);
                }
                else
                {
                    Destroy(gameObject);
                }
                return;
            }
            Instance = this;
            DontDestroyOnLoad(gameObject);
            SceneManager.sceneLoaded -= OnSceneLoaded;
            SceneManager.sceneLoaded += OnSceneLoaded;
        }

        private void OnDestroy()
        {
            SceneManager.sceneLoaded -= OnSceneLoaded;
            if (Instance == this) Instance = null;
        }

        public void ConfigureForHostLAN(string roomName, GameMode mode, int maxPlayers, WeatherAnomalyMode weather, ushort port)
        {
            if (mode == GameMode.PvE) weather = WeatherAnomalyMode.MonsoonDeluge;
            RoomName = string.IsNullOrWhiteSpace(roomName) ? "Scorched Match #1" : roomName.Trim();
            SelectedGameMode = mode;
            IsTeamMatch = mode == GameMode.TeamMatch;
            MaxPlayers = Mathf.Clamp(maxPlayers, 2, 8);
            SelectedWeatherMode = weather;
            TargetPort = port;
            ConnectionMode = ScorchedCrossSceneConnectionMode.HostLAN;
            HeatwaveHazardManager.SetRequestedWeatherMode(weather);
        }

        public void ConfigureForHostRelay(string roomName, GameMode mode, int maxPlayers, WeatherAnomalyMode weather)
        {
            if (mode == GameMode.PvE) weather = WeatherAnomalyMode.MonsoonDeluge;
            RoomName = string.IsNullOrWhiteSpace(roomName) ? "Scorched Match #1" : roomName.Trim();
            SelectedGameMode = mode;
            IsTeamMatch = mode == GameMode.TeamMatch;
            MaxPlayers = Mathf.Clamp(maxPlayers, 2, 8);
            SelectedWeatherMode = weather;
            ConnectionMode = ScorchedCrossSceneConnectionMode.HostRelay;
            HeatwaveHazardManager.SetRequestedWeatherMode(weather);
        }

        public void ConfigureForJoinLAN(string ip, ushort port)
        {
            TargetIpAddress = string.IsNullOrWhiteSpace(ip) ? "127.0.0.1" : ip.Trim();
            TargetPort = port;
            ConnectionMode = ScorchedCrossSceneConnectionMode.JoinLAN;
        }

        public void ConfigureForJoinRelay(string relayCode)
        {
            RelayJoinCode = string.IsNullOrWhiteSpace(relayCode) ? "" : relayCode.Trim().ToUpperInvariant();
            ConnectionMode = ScorchedCrossSceneConnectionMode.JoinRelay;
        }

        /// <summary>
        /// Returns true if we are currently in MainMenu.unity and started an asynchronous scene load to Level 0.
        /// Returns false if we are already in Level 0 so the caller can proceed immediately.
        /// </summary>
        public bool EnsureCombatSceneLoadedBeforeConnect()
        {
            string targetScene = TargetCombatSceneName;
            Scene active = SceneManager.GetActiveScene();
            if (string.Equals(active.name, targetScene, StringComparison.OrdinalIgnoreCase))
            {
                HasPendingCombatTransition = false;
                return false;
            }

            HasPendingCombatTransition = true;
            Debug.Log($"[ScorchedMatchSettings] Transitioning from '{active.name}' -> '{targetScene}' for mode={ConnectionMode} (GameMode={SelectedGameMode}, Weather={SelectedWeatherMode}, MaxPlayers={MaxPlayers})...");
            SceneManager.LoadScene(targetScene, LoadSceneMode.Single);
            return true;
        }

        private void OnSceneLoaded(Scene scene, LoadSceneMode mode)
        {
            if (IsCombatSceneName(scene.name))
            {
                if (string.Equals(scene.name, PveCombatSceneName, StringComparison.OrdinalIgnoreCase))
                {
                    SelectedWeatherMode = WeatherAnomalyMode.MonsoonDeluge;
                }
                StartCoroutine(OnCombatSceneReadyCoroutine());
            }
        }

        private IEnumerator OnCombatSceneReadyCoroutine()
        {
            // Wait 1 frame for all Awake()/Start() on Level 0 managers (NetworkMatchManager, HeatwaveHazardManager, TacticalSpawnManager, HUD)
            yield return null;

            HeatwaveHazardManager.SetRequestedWeatherMode(SelectedWeatherMode);

            if (HasPendingCombatTransition && ConnectionMode != ScorchedCrossSceneConnectionMode.None)
            {
                HasPendingCombatTransition = false;
                var modeToRun = ConnectionMode;
                ConnectionMode = ScorchedCrossSceneConnectionMode.None;

                if (MainMenuUIManager.Instance != null)
                {
                    MainMenuUIManager.Instance.ExecutePendingCombatConnectionAfterSceneLoad(modeToRun);
                }
            }

            // Wait briefly for PlayerObject spawning and execute Mandatory Post-Load Grounding & Re-Binding Pass
            yield return new WaitForSeconds(0.25f);
            ExecutePostLoadGroundingAndRebindingPass();
        }

        /// <summary>
        /// Mandatory Post-Load Grounding & Re-Binding Pass (OnCombatSceneReady):
        /// Ensures any spawned PlayerObjects are grounded on solid terrain at TacticalSpawnManager points
        /// and re-binds HUD & Weather systems.
        /// </summary>
        public void ExecutePostLoadGroundingAndRebindingPass()
        {
            HeatwaveHazardManager.SetRequestedWeatherMode(SelectedWeatherMode);

            var matchMgr = NetworkMatchManager.Instance;
            if (matchMgr != null && matchMgr.IsWaitingInRoom)
            {
                MainMenuUIManager.Instance?.ShowRoomWaiting();
            }
            else if (matchMgr != null && matchMgr.IsSynchronizedLoading)
            {
                MainMenuUIManager.Instance?.ShowLoadingScreen();
            }
            else
            {
                MainMenuUIManager.Instance?.CloseOrHideAllMainMenuOverlays();
            }

            if (matchMgr != null && !matchMgr.IsPreMatchFrozen)
            {
                matchMgr.SetGameMode(SelectedGameMode);
            }

            var players = FindObjectsByType<PlayerHealthController>(FindObjectsInactive.Exclude);
            for (int i = 0; i < players.Length; i++)
            {
                var p = players[i];
                if (p == null) continue;

                // Ensure player is placed at TacticalSpawnManager spawn point if spawned in MainMenu / Level 0 coords, on a roof, or below terrain
                Vector3 pos = p.transform.position;
                bool isPveScene = string.Equals(SceneManager.GetActiveScene().name, PveCombatSceneName, StringComparison.OrdinalIgnoreCase);
                bool needsSnap = (isPveScene ? (pos.y < -20f || pos.y > -8f) : pos.y < -5f)
                    || (Mathf.Abs(pos.x) < 2f && Mathf.Abs(pos.z) < 2f)
                    || (isPveScene && pos.x > -40f && pos.z < 50f);
                if (Terrain.activeTerrain != null)
                {
                    float groundY = Terrain.activeTerrain.SampleHeight(pos) + Terrain.activeTerrain.transform.position.y;
                    if (pos.y < groundY - 0.5f)
                    {
                        needsSnap = true;
                    }
                }

                if (needsSnap)
                {
                    var cc = p.GetComponent<CharacterController>();
                    if (cc != null) cc.enabled = false;

                    if (TacticalSpawnManager.Instance != null)
                    {
                        int team = NetworkMatchManager.Instance != null
                            ? NetworkMatchManager.Instance.GetPlayerTeam(p.OwnerClientId)
                            : -1;
                        TacticalSpawnManager.Instance.GetSpawn(p.OwnerClientId, team, SelectedGameMode, out Vector3 spawnPos, out Quaternion spawnRot);
                        p.transform.SetPositionAndRotation(spawnPos, spawnRot);
                    }
                    else if (Terrain.activeTerrain != null)
                    {
                        float gy = Terrain.activeTerrain.SampleHeight(pos) + Terrain.activeTerrain.transform.position.y + 0.15f;
                        p.transform.position = new Vector3(pos.x, gy, pos.z);
                    }

                    if (cc != null) cc.enabled = true;
                }
            }

            var localPlayerObj = NetworkManager.Singleton != null && NetworkManager.Singleton.LocalClient != null
                ? NetworkManager.Singleton.LocalClient.PlayerObject
                : null;

            // Disable static scene preview camera/AudioListener once the local player rig is active (e.g., PVE Map)
            if (localPlayerObj != null)
            {
                var scenePreviewCam = GameObject.Find("Camera");
                if (scenePreviewCam != null && scenePreviewCam.GetComponentInParent<PlayerMovement>() == null)
                {
                    var camComp = scenePreviewCam.GetComponent<Camera>();
                    if (camComp != null) camComp.enabled = false;
                    var listener = scenePreviewCam.GetComponent<AudioListener>();
                    if (listener != null) listener.enabled = false;
                }
            }

            if (ScorchedHUDController.Instance != null)
            {
                ScorchedHUDController.Instance.gameObject.SetActive(true);
                if (localPlayerObj != null) ScorchedHUDController.Instance.BindToLocalPlayer(localPlayerObj);
            }
            if (localPlayerObj != null)
            {
                ScorchedInventoryUI.Instance?.BindToLocalPlayer(localPlayerObj);
                ExtractionUIController.Instance?.BindToLocalPlayer(localPlayerObj);
                ScorchedCraftingUI.Instance?.BindToLocalPlayer(localPlayerObj);
                ScoreboardUI.Instance?.BindToLocalPlayer(localPlayerObj);
            }
        }
    }
}
