#if UNITY_EDITOR
using System;
using System.Collections;
using System.IO;
using System.Text;
using UnityEditor;
using UnityEngine;
using Scorched.Backend;
using Scorched.UI;

namespace Scorched.EditorTools
{
    [InitializeOnLoad]
    public static class ScorchedProgressionPlayModeQA
    {
        private const string PrefRunQA = "SCORCHED_RUN_PROGRESSION_QA";
        private const string ArtifactDir = "C:/Users/JM/.gemini/antigravity/brain/a36b9384-20ca-483a-b0fc-07b4e8403a64";

        static ScorchedProgressionPlayModeQA()
        {
            EditorApplication.playModeStateChanged += OnPlayModeChanged;
        }

        public static void StartPlayModeVerification()
        {
            SessionState.SetBool(PrefRunQA, true);
            if (!EditorApplication.isPlaying)
            {
                EditorApplication.isPlaying = true;
            }
        }

        private static void OnPlayModeChanged(PlayModeStateChange state)
        {
            if (state == PlayModeStateChange.EnteredPlayMode && SessionState.GetBool(PrefRunQA, false))
            {
                SessionState.SetBool(PrefRunQA, false);
                var runnerGo = new GameObject("ScorchedProgressionQARunner");
                UnityEngine.Object.DontDestroyOnLoad(runnerGo);
                runnerGo.AddComponent<ProgressionQARunnerBehaviour>();
            }
        }

        public class ProgressionQARunnerBehaviour : MonoBehaviour
        {
            private IEnumerator Start()
            {
                var sb = new StringBuilder();
                sb.AppendLine("=== SCORCHED FIREBASE PROGRESSION & MONETIZATION QA ===");
                yield return new WaitForSeconds(1.2f);

                ScorchedFirebaseManager.EnsureInstance();
                var fb = ScorchedFirebaseManager.Instance;
                var progUi = ScorchedProgressionUIManager.Instance;
                sb.AppendLine($"FirebaseManager Active: {fb != null}");
                sb.AppendLine($"ProgressionUIManager Active: {progUi != null}");
                sb.AppendLine($"Config ProjectId: {fb.FirebaseProjectId}");
                sb.AppendLine($"Config DatabaseUrl: {fb.FirebaseDatabaseUrl}");

                // 1. Sign in with Google Operative profile
                fb.SignInWithGoogleAccount("commander.jm@gmail.com", "Commander JM");
                yield return new WaitForSeconds(0.6f);

                // Award extraction & kill progression so user is Level 3, Tier 2, Stalker II
                fb.RecordExtractionDeliveryProgression(3, 3, 2, 30, 120f);
                fb.RecordCombatKillProgression();
                fb.RecordExtractionDeliveryProgression(2, 2, 1, 20, 80f);
                yield return new WaitForSeconds(0.5f);

                // Capture Main Menu with Top Operative Cloud Header Bar
                progUi?.CloseAllModals();
                yield return new WaitForSeconds(0.3f);
                yield return CaptureCameraOrScreen(Path.Combine(ArtifactDir, "qa_progression_main_menu.png"));
                sb.AppendLine("Captured qa_progression_main_menu.png");

                // 2. Open Solar Credits Store Modal & purchase 2,800 SC pack
                progUi?.OpenStoreModal();
                yield return new WaitForSeconds(0.3f);
                fb.PurchaseSolarCreditsPack(2800, "2,800 SC (+400 BONUS)");
                yield return new WaitForSeconds(0.4f);
                yield return CaptureCameraOrScreen(Path.Combine(ArtifactDir, "qa_progression_store_modal.png"));
                sb.AppendLine($"After Store Purchase Balance: {fb.CurrentProfile.solarCredits} SC");

                // 3. Open 50-Tier Dual-Track Battle Pass Modal, Unlock Blackcell Premium Pass (1,000 SC), Claim Tier 1
                progUi?.OpenBattlePassModal();
                yield return new WaitForSeconds(0.3f);
                bool unlocked = fb.TryPurchasePremiumPass(out string unlockMsg);
                sb.AppendLine($"Unlocked Premium Battle Pass (1000 SC): {unlocked} ({unlockMsg}), Remaining SC: {fb.CurrentProfile.solarCredits}");
                fb.TryClaimTierReward(1, false, out _);
                fb.TryClaimTierReward(1, true, out _);
                progUi?.RefreshAllUI();
                yield return new WaitForSeconds(0.4f);
                yield return CaptureCameraOrScreen(Path.Combine(ArtifactDir, "qa_progression_battlepass_modal.png"));
                sb.AppendLine("Captured qa_progression_battlepass_modal.png");

                // 4. Open Google Auth Modal screenshot
                progUi?.OpenGoogleAuthModal();
                yield return new WaitForSeconds(0.4f);
                yield return CaptureCameraOrScreen(Path.Combine(ArtifactDir, "qa_progression_google_auth_modal.png"));
                sb.AppendLine("Captured qa_progression_google_auth_modal.png");

                progUi?.CloseAllModals();
                yield return new WaitForSeconds(0.3f);

                sb.AppendLine($"Final Profile Summary: {fb.CurrentProfile.displayName} ({fb.CurrentProfile.googleEmail}) | Lvl {fb.CurrentProfile.level} | {fb.CurrentProfile.rankTitle} ({fb.CurrentProfile.rankPoints} RP) | BP Tier {fb.CurrentProfile.battlePassTier}/50 (Premium={fb.CurrentProfile.hasPremiumPass}) | SC={fb.CurrentProfile.solarCredits}");
                File.WriteAllText(Path.Combine(ArtifactDir, "qa_progression_report.txt"), sb.ToString());
                Debug.Log(sb.ToString());

                EditorApplication.isPlaying = false;
            }

            private IEnumerator CaptureCameraOrScreen(string outputPath)
            {
                yield return new WaitForEndOfFrame();
                int w = Screen.width > 0 ? Screen.width : 1920;
                int h = Screen.height > 0 ? Screen.height : 1080;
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
