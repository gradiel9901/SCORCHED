#if UNITY_EDITOR
using System;
using System.Collections;
using System.IO;
using System.Text;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Networking;
using UnityEngine.UI;
using Scorched.Backend;
using Scorched.UI;

namespace Scorched.EditorTools
{
    [InitializeOnLoad]
    public static class ScorchedAuthFlowVerifier
    {
        private const string PrefRunAuthVerify = "SCORCHED_RUN_AUTH_FLOW_VERIFY";
        private const string ResultFilePath = "C:/Users/JM/.gemini/antigravity/brain/a36b9384-20ca-483a-b0fc-07b4e8403a64/scratch/auth_flow_verify_result.txt";

        static ScorchedAuthFlowVerifier()
        {
            EditorApplication.playModeStateChanged += OnPlayModeChanged;
        }

        public static void RunStaticChecksAndSaveScenes()
        {
            var sb = new StringBuilder();
            bool allPass = true;

            string key1 = ScorchedFirebaseManager.GetDeterministicGoogleKey("John.Doe@Gmail.com");
            string key2 = ScorchedFirebaseManager.GetDeterministicGoogleKey("  john.doe@gmail.com ");
            bool keyOk = key1 == "google_john_doe_at_gmail_com" && key1 == key2;
            sb.AppendLine($"[TEST 1] Deterministic Key: {(keyOk ? "PASS" : "FAIL")} ({key1} / {key2})");
            if (!keyOk) allPass = false;

            string origScene = EditorSceneManager.GetActiveScene().path;

            EditorSceneManager.OpenScene("Assets/Scenes/Level 0 - Test Environment.unity", OpenSceneMode.Single);
            bool levelSaved = EditorSceneManager.SaveOpenScenes();
            sb.AppendLine($"[SCENE] Level 0 Saved: {levelSaved}");
            if (!levelSaved) allPass = false;

            EditorSceneManager.OpenScene("Assets/Scenes/MainMenu.unity", OpenSceneMode.Single);
            bool menuSaved = EditorSceneManager.SaveOpenScenes();
            sb.AppendLine($"[SCENE] MainMenu Saved & Left Open: {menuSaved} (Active={EditorSceneManager.GetActiveScene().path})");
            if (!menuSaved) allPass = false;

            Directory.CreateDirectory(Path.GetDirectoryName(ResultFilePath));
            File.WriteAllText(ResultFilePath, sb.ToString());
            Debug.Log(sb.ToString());
            if (!allPass)
            {
                throw new Exception("ScorchedAuthFlowVerifier static checks failed:\n" + sb);
            }
        }

        public static void StartPlayModeAuthVerification()
        {
            if (EditorSceneManager.GetActiveScene().path != "Assets/Scenes/MainMenu.unity")
            {
                EditorSceneManager.OpenScene("Assets/Scenes/MainMenu.unity", OpenSceneMode.Single);
            }

            SessionState.SetBool(PrefRunAuthVerify, true);
            if (!EditorApplication.isPlaying)
            {
                EditorApplication.isPlaying = true;
            }
        }

        private static void OnPlayModeChanged(PlayModeStateChange state)
        {
            if (state == PlayModeStateChange.EnteredPlayMode && SessionState.GetBool(PrefRunAuthVerify, false))
            {
                SessionState.SetBool(PrefRunAuthVerify, false);
                var runnerGo = new GameObject("ScorchedAuthFlowVerifierRunner");
                UnityEngine.Object.DontDestroyOnLoad(runnerGo);
                runnerGo.AddComponent<AuthFlowVerifierRunner>();
            }
        }

        private class AuthFlowVerifierRunner : MonoBehaviour
        {
            private IEnumerator Start()
            {
                var sb = new StringBuilder();
                bool allPass = true;
                sb.AppendLine("=== SCORCHED AUTH FLOW PLAYMODE VERIFICATION ===");

                yield return new WaitForSecondsRealtime(1.0f);

                ScorchedFirebaseManager.EnsureInstance();
                var fb = ScorchedFirebaseManager.Instance;
                var ui = ScorchedProgressionUIManager.Instance;

                if (fb == null || ui == null)
                {
                    sb.AppendLine("[FATAL] Missing ScorchedFirebaseManager or ScorchedProgressionUIManager.");
                    Finish(sb, false);
                    yield break;
                }

                // Snapshot original PlayerPrefs
                bool hadProfile = PlayerPrefs.HasKey("SCORCHED_CLOUD_PROFILE_V1");
                string origProfile = PlayerPrefs.GetString("SCORCHED_CLOUD_PROFILE_V1", "");
                bool hadExplicitOut = PlayerPrefs.HasKey("SCORCHED_EXPLICIT_SIGNOUT_V1");
                int origExplicitOut = PlayerPrefs.GetInt("SCORCHED_EXPLICIT_SIGNOUT_V1", 0);

                // 1. Deterministic Google key
                string k1 = ScorchedFirebaseManager.GetDeterministicGoogleKey("John.Doe@Gmail.com");
                string k2 = ScorchedFirebaseManager.GetDeterministicGoogleKey("john.doe@gmail.com");
                bool t1 = k1 == "google_john_doe_at_gmail_com" && k1 == k2;
                sb.AppendLine($"[TEST 1] Deterministic Key: {(t1 ? "PASS" : "FAIL")} -> {k1}");
                allPass &= t1;

                // 2. Signed-out state -> Startup Auth Gate opens first, Callsign modal does NOT
                fb.SignOut();
                ui.RefreshAllUI();
                ui.OpenStartupAuthGateModal();
                yield return null;

                var gateGo = GameObject.Find("Modal_StartupAuthGate");
                var callsignGo = GameObject.Find("Modal_CallsignSetup");
                bool gateVisible = gateGo != null && gateGo.activeInHierarchy;
                bool callsignVisibleAtGate = callsignGo != null && callsignGo.activeInHierarchy;
                bool t2 = !fb.HasChosenStartupAuthMode && gateVisible && !callsignVisibleAtGate;
                sb.AppendLine($"[TEST 2] Startup Auth Gate First: {(t2 ? "PASS" : "FAIL")} (HasChosen={fb.HasChosenStartupAuthMode}, GateVisible={gateVisible}, CallsignVisible={callsignVisibleAtGate})");
                allPass &= t2;

                // 3. Named Guest -> Merge into brand-new Google email keeps Guest Callsign & sets NeedsCustomCallsign=false
                fb.ContinueAsGuest();
                bool setOk = fb.SetCustomCallsign("DESERT_VIPER", out string callsignErr);
                yield return null;

                string testEmail = $"qa.auth.{DateTimeOffset.UtcNow.ToUnixTimeMilliseconds()}@scorched-test.local";
                string expectedUid = ScorchedFirebaseManager.GetDeterministicGoogleKey(testEmail);
                bool authFinished = false;
                bool lastNeedsCallsign = true;

                Action<bool> handler = needs =>
                {
                    authFinished = true;
                    lastNeedsCallsign = needs;
                };
                fb.OnGoogleAuthFinished += handler;
                fb.SignInWithGoogleAccount(testEmail, null, null, false);

                float timeout = 12f;
                while (!authFinished && timeout > 0f)
                {
                    timeout -= Time.unscaledDeltaTime;
                    yield return null;
                }
                yield return new WaitForSecondsRealtime(0.4f);

                callsignGo = GameObject.Find("Modal_CallsignSetup");
                bool callsignAfterMerge = callsignGo != null && callsignGo.activeInHierarchy;
                bool t3 = setOk
                    && authFinished
                    && fb.IsGoogleSignedIn
                    && !fb.IsGuestSession
                    && fb.CurrentProfile != null
                    && fb.CurrentProfile.uid == expectedUid
                    && fb.CurrentProfile.displayName == "DESERT_VIPER"
                    && !fb.NeedsCustomCallsign
                    && !lastNeedsCallsign
                    && !callsignAfterMerge;
                sb.AppendLine($"[TEST 3] Guest-to-Google Merge Keeps Name: {(t3 ? "PASS" : "FAIL")} (setOk={setOk}, err={callsignErr}, finished={authFinished}, uid={fb.CurrentProfile?.uid}, name={fb.CurrentProfile?.displayName}, needsCallsign={fb.NeedsCustomCallsign}, eventNeeds={lastNeedsCallsign}, callsignModalOpen={callsignAfterMerge})");
                allPass &= t3;

                // Wait briefly so cloud push completes before cross-device login test
                yield return new WaitForSecondsRealtime(1.5f);

                // 4. Sign out and sign straight back into that Google email (existing cloud account with saved name)
                fb.SignOut();
                ui.RefreshAllUI();
                yield return null;

                authFinished = false;
                lastNeedsCallsign = true;
                fb.SignInWithGoogleAccount(testEmail, null, null, false);

                timeout = 12f;
                while (!authFinished && fb.IsAwaitingCloudAuthResponse && timeout > 0f)
                {
                    timeout -= Time.unscaledDeltaTime;
                    yield return null;
                }
                yield return new WaitForSecondsRealtime(0.4f);
                fb.OnGoogleAuthFinished -= handler;

                callsignGo = GameObject.Find("Modal_CallsignSetup");
                bool callsignAfterExisting = callsignGo != null && callsignGo.activeInHierarchy;
                bool t4 = authFinished
                    && fb.IsGoogleSignedIn
                    && fb.CurrentProfile != null
                    && fb.CurrentProfile.uid == expectedUid
                    && fb.CurrentProfile.displayName == "DESERT_VIPER"
                    && !fb.NeedsCustomCallsign
                    && !lastNeedsCallsign
                    && !callsignAfterExisting;
                sb.AppendLine($"[TEST 4] Existing Google Account Skips Callsign Modal: {(t4 ? "PASS" : "FAIL")} (finished={authFinished}, uid={fb.CurrentProfile?.uid}, name={fb.CurrentProfile?.displayName}, needsCallsign={fb.NeedsCustomCallsign}, eventNeeds={lastNeedsCallsign}, callsignModalOpen={callsignAfterExisting})");
                allPass &= t4;

                // Cleanup ephemeral Firebase test node
                string dbUrl = fb.FirebaseDatabaseUrl.TrimEnd('/');
                using (var delUser = UnityWebRequest.Delete($"{dbUrl}/users/{expectedUid}.json"))
                {
                    delUser.timeout = 8;
                    yield return delUser.SendWebRequest();
                }
                using (var delLb = UnityWebRequest.Delete($"{dbUrl}/leaderboard/{expectedUid}.json"))
                {
                    delLb.timeout = 8;
                    yield return delLb.SendWebRequest();
                }

                // Restore original PlayerPrefs
                if (hadProfile) PlayerPrefs.SetString("SCORCHED_CLOUD_PROFILE_V1", origProfile);
                else PlayerPrefs.DeleteKey("SCORCHED_CLOUD_PROFILE_V1");

                if (hadExplicitOut) PlayerPrefs.SetInt("SCORCHED_EXPLICIT_SIGNOUT_V1", origExplicitOut);
                else PlayerPrefs.DeleteKey("SCORCHED_EXPLICIT_SIGNOUT_V1");
                PlayerPrefs.Save();

                Finish(sb, allPass);
            }

            private void Finish(StringBuilder sb, bool allPass)
            {
                sb.AppendLine($"=== RESULT: {(allPass ? "ALL PASSED" : "FAILED")} ===");
                Directory.CreateDirectory(Path.GetDirectoryName(ResultFilePath));
                File.WriteAllText(ResultFilePath, sb.ToString());
                Debug.Log(sb.ToString());
                EditorApplication.isPlaying = false;
            }
        }
    }
}
#endif
