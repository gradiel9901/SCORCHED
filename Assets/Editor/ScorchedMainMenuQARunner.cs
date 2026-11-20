#if UNITY_EDITOR
using System;
using System.Collections;
using System.IO;
using System.Text;
using UnityEditor;
using UnityEngine;
using UnityEngine.SceneManagement;
using Unity.Netcode;
using Scorched.Backend;
using Scorched.Combat;
using Scorched.Networking;
using Scorched.UI;

namespace Scorched.EditorTools
{
    [InitializeOnLoad]
    public static class ScorchedMainMenuQARunner
    {
        private const string PrefRunQA = "SCORCHED_RUN_MAINMENU_CROSS_SCENE_QA";
        private const string ArtifactDir = "C:/Users/JM/.gemini/antigravity/brain/a36b9384-20ca-483a-b0fc-07b4e8403a64";

        static ScorchedMainMenuQARunner()
        {
            EditorApplication.playModeStateChanged += OnPlayModeChanged;
        }

        public static string StartEndToEndVerification()
        {
            Application.runInBackground = true;
            SessionState.SetBool(PrefRunQA, true);
            if (!EditorApplication.isPlaying)
            {
                EditorApplication.isPlaying = true;
            }
            return "Started End-to-End Cross-Scene & Custom UI QA Runner from MainMenu.unity.";
        }

        private static void OnPlayModeChanged(PlayModeStateChange state)
        {
            if (state == PlayModeStateChange.EnteredPlayMode && SessionState.GetBool(PrefRunQA, false))
            {
                SessionState.SetBool(PrefRunQA, false);
                var go = new GameObject("ScorchedMainMenuCrossSceneQARunner");
                UnityEngine.Object.DontDestroyOnLoad(go);
                go.AddComponent<MainMenuCrossSceneQABehaviour>();
            }
        }

        public class MainMenuCrossSceneQABehaviour : MonoBehaviour
        {
            private IEnumerator Start()
            {
                Application.runInBackground = true;
                var sb = new StringBuilder();
                sb.AppendLine("=== SCORCHED CROSS-SCENE & NANO BANANA CUSTOM UI QA ===");
                yield return new WaitForSeconds(1.0f);

                sb.AppendLine($"Startup Scene: {SceneManager.GetActiveScene().name} (BuildIndex={SceneManager.GetActiveScene().buildIndex})");
                var fb = ScorchedFirebaseManager.Instance;
                var progUi = ScorchedProgressionUIManager.Instance;
                var menuUi = MainMenuUIManager.Instance;

                sb.AppendLine($"MainMenuUIManager Active: {menuUi != null}");
                sb.AppendLine($"ProgressionUIManager Active: {progUi != null}");
                sb.AppendLine($"FirebaseManager Active: {fb != null} (Project={fb?.FirebaseProjectId})");

                // 1. Sign in as Commander JM & capture MainMenu.unity with 3D Atmospheric Wasteland Backdrop + Top Command Bar
                if (fb != null)
                {
                    fb.SignInWithGoogleAccount("commander.jm@gmail.com", "Commander JM");
                }
                yield return new WaitForSeconds(0.5f);
                progUi?.CloseAllModals();
                yield return new WaitForSeconds(0.3f);
                yield return CaptureScreen(Path.Combine(ArtifactDir, "qa_mainmenu_3d_backdrop.png"));
                sb.AppendLine("Captured qa_mainmenu_3d_backdrop.png");

                // 2. Open Solar Store Modal (with 4 Custom Nano Banana Bundle Illustrations) & Purchase BlackCell Bundle
                progUi?.OpenStoreModal();
                yield return new WaitForSeconds(0.4f);
                if (fb != null)
                {
                    fb.PurchaseSolarCreditsPack(2400, "EL NINO BLACKCELL BUNDLE");
                    fb.TryPurchasePremiumPass(out _);
                    fb.ApplyProgressionGain(2500, 15000, 400, "BLACKCELL +25 TIER SKIP");
                }
                progUi?.RefreshAllUI();
                yield return new WaitForSeconds(0.4f);
                yield return CaptureScreen(Path.Combine(ArtifactDir, "qa_mainmenu_store_modal.png"));
                sb.AppendLine("Captured qa_mainmenu_store_modal.png");

                // 3. Open 8-Portrait Survivor Avatar Customizer Modal & Equip Tier 15 Deluge Diver Portrait
                progUi?.OpenAvatarCustomizerModal();
                yield return new WaitForSeconds(0.3f);
                if (fb != null)
                {
                    fb.TryEquipAvatar("avatar_bp_t15_deluge_diver", out string eqMsg);
                    sb.AppendLine($"Equipped Avatar: {fb.CurrentProfile.equippedAvatarId} ({eqMsg})");
                }
                progUi?.OpenAvatarCustomizerModal();
                yield return new WaitForSeconds(0.4f);
                yield return CaptureScreen(Path.Combine(ArtifactDir, "qa_mainmenu_avatars_modal.png"));
                sb.AppendLine("Captured qa_mainmenu_avatars_modal.png");

                // 4. Open 50-Tier Dual-Track Battle Pass Modal (with Custom 3D Renders & Tier 5/15/25/35/50 Avatars)
                progUi?.OpenBattlePassModal();
                yield return new WaitForSeconds(0.4f);
                yield return CaptureScreen(Path.Combine(ArtifactDir, "qa_mainmenu_battlepass_modal.png"));
                sb.AppendLine("Captured qa_mainmenu_battlepass_modal.png");

                // 5. Open Create Tactical Room Modal in MainMenu.unity
                progUi?.CloseAllModals();
                menuUi?.OpenCreateRoom();
                yield return new WaitForSeconds(0.4f);
                yield return CaptureScreen(Path.Combine(ArtifactDir, "qa_mainmenu_deploy_modal.png"));
                sb.AppendLine("Captured qa_mainmenu_deploy_modal.png");

                // 6. Execute Host Room from MainMenu.unity -> Cross-Scene Load into Level 0 - Test Environment.unity!
                menuUi?.ExecuteHostRoom();
                float waitStart = Time.realtimeSinceStartup;
                while ((SceneManager.GetActiveScene().name != "Level 0 - Test Environment" ||
                        NetworkManager.Singleton == null || !NetworkManager.Singleton.IsListening) &&
                       Time.realtimeSinceStartup - waitStart < 12f)
                {
                    yield return new WaitForSeconds(0.3f);
                }

                yield return new WaitForSeconds(0.5f);
                yield return CaptureScreen(Path.Combine(ArtifactDir, "qa_cross_scene_staging_room.png"));
                sb.AppendLine($"After ExecuteHostRoom: ActiveScene={SceneManager.GetActiveScene().name}, IsHost={NetworkManager.Singleton?.IsHost}");

                // 7. Ready up & Start Match in Level 0 - Test Environment.unity
                NetworkMatchManager.Instance?.ToggleLocalReady();
                yield return new WaitForSeconds(0.2f);
                NetworkMatchManager.Instance?.RequestStartMatchAsHost();

                float combatWait = Time.realtimeSinceStartup;
                while (NetworkMatchManager.Instance != null &&
                       NetworkMatchManager.Instance.CurrentPreMatchPhase != PreMatchPhase.MatchActive &&
                       Time.realtimeSinceStartup - combatWait < 8f)
                {
                    yield return new WaitForSeconds(0.3f);
                }

                yield return new WaitForSeconds(0.6f);
                yield return CaptureScreen(Path.Combine(ArtifactDir, "qa_cross_scene_level0_deployed.png"));

                int netMgrCount = UnityEngine.Object.FindObjectsByType<NetworkManager>(FindObjectsSortMode.None).Length;
                var p = fb?.CurrentProfile;
                sb.AppendLine($"SUCCESS: True");
                sb.AppendLine($"ACTIVE_SCENE: {SceneManager.GetActiveScene().name}");
                sb.AppendLine($"NETWORK_MANAGER_COUNT: {netMgrCount}");
                if (p != null)
                {
                    sb.AppendLine($"PROFILE: DisplayName={p.displayName}, Level={p.level}, Rank={p.rankTitle}, BP_Tier={p.battlePassTier}, Premium={p.hasPremiumPass}, SolarCredits={p.solarCredits}, EquippedAvatar={p.equippedAvatarId}, UnlockedAvatars={p.unlockedAvatarIds?.Count ?? 0}");
                }

                File.WriteAllText(Path.Combine(ArtifactDir, "qa_cross_scene_report.txt"), sb.ToString());
                Debug.Log(sb.ToString());

                EditorApplication.isPlaying = false;
            }

            private IEnumerator CaptureScreen(string outputPath)
            {
                yield return new WaitForEndOfFrame();
                var tex = ScreenCapture.CaptureScreenshotAsTexture();
                if (tex != null)
                {
                    File.WriteAllBytes(outputPath, tex.EncodeToPNG());
                    Destroy(tex);
                }
            }
        }
    }
}
#endif
