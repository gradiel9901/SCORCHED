#if UNITY_EDITOR
using System.Collections;
using System.Collections.Generic;
using System.IO;
using Unity.Netcode;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using Scorched.Combat;
using Scorched.Inventory;
using Scorched.UI;

namespace Scorched.Editor
{
    [InitializeOnLoad]
    public static class PlayModeExtractionQA
    {
        private const string ArtifactDir = "C:/Users/JM/.gemini/antigravity/brain/a36b9384-20ca-483a-b0fc-07b4e8403a64";
        private const string SessionFlag = "Scorched_RunExtractionQA";

        static PlayModeExtractionQA()
        {
            EditorApplication.playModeStateChanged += OnPlayModeChanged;
        }

        private static void OnPlayModeChanged(PlayModeStateChange state)
        {
            if (state != PlayModeStateChange.EnteredPlayMode) return;
            if (!SessionState.GetBool(SessionFlag, false)) return;

            SessionState.SetBool(SessionFlag, false);
            var go = new GameObject("QARunner_Extraction");
            go.hideFlags = HideFlags.DontSave;
            go.AddComponent<ExtractionQARunner>();
        }

        [MenuItem("Tools/SCORCHED/QA/Verify Extraction System (PlayMode + Screenshots)")]
        public static void RunVerification()
        {
            if (EditorApplication.isPlaying)
            {
                EditorApplication.isPlaying = false;
                return;
            }

            EditorSceneManager.OpenScene("Assets/Scenes/Level 0 - Test Environment.unity", OpenSceneMode.Single);
            SessionState.SetBool(SessionFlag, true);
            EditorApplication.isPlaying = true;
        }

        private class ExtractionQARunner : MonoBehaviour
        {
            private Camera _qaCam;

            private void Start()
            {
                StartCoroutine(ExecuteSuite());
            }

            private IEnumerator ExecuteSuite()
            {
                Debug.Log("[ExtractionQA] === STARTING EXTRACTION OVERHAUL VERIFICATION ===");
                yield return new WaitForSeconds(0.5f);

                var nm = NetworkManager.Singleton;
                if (nm != null && !nm.IsListening)
                {
                    nm.StartHost();
                    Debug.Log("[ExtractionQA] Started NGO Host session.");
                }

                yield return new WaitForSeconds(0.5f);

                // 1. Verify all 5 pads start CLOSED with Beam OFF, and verify 30s Safe Window -> 60s one-by-one opening cadence
                var pads = new List<ExtractionPadInteractable>(ExtractionPadInteractable.AllPads);
                int closedAtStart = 0;
                for (int i = 0; i < pads.Count; i++)
                {
                    if (pads[i].State == ExtractionPadState.Closed) closedAtStart++;
                }
                Debug.Log($"[ExtractionQA] Start State Check: TotalPads={pads.Count}, ClosedAtStart={closedAtStart} (expected 5)");

                var fmDirector = FactionManager.Instance;
                var hazardMgr = Scorched.Survival.HeatwaveHazardManager.Instance;
                if (fmDirector != null)
                {
                    fmDirector.ResetAllPadsToClosedAuthoritative();
                    fmDirector.TickPadDirectorAuthoritative(29.0f);
                    int openAt29 = CountOpenPads(pads);
                    fmDirector.TickPadDirectorAuthoritative(1.2f);
                    int openAt30 = CountOpenPads(pads);
                    string safePhaseName = hazardMgr != null ? hazardMgr.CurrentMatchPhase.ToString() : "Unknown";

                    fmDirector.TickPadDirectorAuthoritative(60.0f);
                    int openAfter1Min = CountOpenPads(pads);
                    fmDirector.TickPadDirectorAuthoritative(60.0f);
                    int openAfter2Min = CountOpenPads(pads);
                    fmDirector.TickPadDirectorAuthoritative(60.0f);
                    int openAfter3Min = CountOpenPads(pads);
                    fmDirector.TickPadDirectorAuthoritative(60.0f);
                    int openAfter4Min = CountOpenPads(pads);

                    Debug.Log($"[ExtractionQA] Schedule Check (Phase={safePhaseName}, Initial={fmDirector.InitialPadOpenDelay}s, Interval={fmDirector.PadOpenInterval}s): " +
                              $"t=29s:{openAt29}(0) -> t=30s:{openAt30}(1) -> +1m:{openAfter1Min}(2) -> +2m:{openAfter2Min}(3) -> +3m:{openAfter3Min}(4) -> +4m:{openAfter4Min}(5)");

                    fmDirector.ResetAllPadsToClosedAuthoritative();
                    yield return null;
                }

                // Force open Center Pad + 1 Corner Pad for visual & delivery verification
                var centerPad = pads.Find(p => p.PadId.Contains("CENTER")) ?? (pads.Count > 0 ? pads[0] : null);
                var slopePad = pads.Find(p => p.PadId.Contains("SE")) ?? pads[pads.Count - 1];
                centerPad?.SetStateAuthoritative(ExtractionPadState.Open);
                slopePad?.SetStateAuthoritative(ExtractionPadState.Open);
                yield return new WaitForSeconds(0.35f);

                var beaconRay = centerPad.transform.Find("BeaconRay_Root");
                Debug.Log($"[ExtractionQA] Open State Check: CenterPadState={centerPad.State}, BeaconActive={(beaconRay != null && beaconRay.gameObject.activeSelf)}");

                // 2. Capture downhill closeup of slope-anchored SE pad + wide atmospheric skyline shot showing 2500m InfiniteSkyBeacon
                var camGo = new GameObject("QA_TempCamera");
                _qaCam = camGo.AddComponent<Camera>();
                _qaCam.fieldOfView = 55f;
                _qaCam.farClipPlane = 4000f;
                _qaCam.depth = 99;

                // Downhill side inspection shot of slope-anchored SE pad
                Vector3 downhillCamPos = slopePad.transform.position + new Vector3(-4.2f, 1.4f, 4.2f);
                _qaCam.transform.position = downhillCamPos;
                _qaCam.transform.LookAt(slopePad.transform.position + Vector3.up * 0.45f);
                yield return new WaitForEndOfFrame();
                CaptureCameraTexture(Path.Combine(ArtifactDir, "extraction_slope_anchor_closeup.png"), 1440, 810);

                // Wide angled skyline shot along the open N-S street corridor proving Endless Minecraft Beacon pierces sky clouds continuously
                _qaCam.fieldOfView = 70f;
                Vector3 streetCamPos = centerPad.transform.position + new Vector3(0.5f, 3.8f, -26f);
                // Ensure camera doesn't sit inside any collider by stepping forward if blocked toward pad
                Vector3 camTarget = centerPad.transform.position + Vector3.up * 26f;
                Vector3 toCam = streetCamPos - (centerPad.transform.position + Vector3.up * 3.8f);
                if (Physics.Raycast(centerPad.transform.position + Vector3.up * 3.8f, toCam.normalized, out RaycastHit camHit, toCam.magnitude))
                {
                    streetCamPos = camHit.point - toCam.normalized * 1.5f;
                }
                _qaCam.transform.position = streetCamPos;
                _qaCam.transform.LookAt(camTarget);
                yield return new WaitForEndOfFrame();
                CaptureCameraTexture(Path.Combine(ArtifactDir, "extraction_infinite_sky_beacon.png"), 1440, 810);

                _qaCam.enabled = false;

                // 3. Test Non-Delivery Close Rule + Actual Delivery -> 60s Cooldown Transition
                var inv = PlayerInventoryController.LocalInstance;
                var fm = FactionManager.Instance;
                var extUi = ExtractionUIController.Instance;
                var invUi = ScorchedInventoryUI.Instance;

                if (inv != null && centerPad != null && extUi != null && invUi != null && fm != null)
                {
                    var cc = inv.GetComponent<CharacterController>();
                    if (cc != null) cc.enabled = false;
                    inv.transform.position = centerPad.transform.position + Vector3.up * 0.45f;
                    if (cc != null) cc.enabled = true;
                    yield return null;

                    // Open & Close UI WITHOUT delivering -> must remain Open and trigger 0 cooldown!
                    PlayerScavengeInteractor.OpenActiveExtractionTerminal(centerPad);
                    yield return null;
                    PlayerScavengeInteractor.CloseActiveExtractionTerminal();
                    yield return null;
                    Debug.Log($"[ExtractionQA] No-Delivery Close Check: StateAfterClose={centerPad.State} (exp Open), Cooldown={centerPad.CooldownRemaining:0.0} (exp 0.0)");

                    // Now add items, open terminal, queue & actually DELIVER
                    inv.TryAddItemAuthoritative(ItemId.Food_Poor, 1);
                    inv.TryAddItemAuthoritative(ItemId.Water_Good, 1);
                    inv.TryAddItemAuthoritative(ItemId.Bandage_Great, 1);
                    inv.TryAddItemAuthoritative(ItemId.Ammo_762, 30);
                    yield return null;

                    PlayerScavengeInteractor.OpenActiveExtractionTerminal(centerPad);
                    yield return null;

                    extUi.TryQueueItem(inv.Grid.FindFirstOfId(ItemId.Food_Poor));
                    extUi.TryQueueItem(inv.Grid.FindFirstOfId(ItemId.Water_Good));
                    extUi.TryQueueItem(inv.Grid.FindFirstOfId(ItemId.Bandage_Great));
                    extUi.TryQueueItem(inv.Grid.FindFirstOfId(ItemId.Ammo_762));
                    yield return new WaitForEndOfFrame();

                    extUi.DeliverQueuedResources();
                    yield return new WaitForSeconds(0.35f);

                    bool beaconAfterDeliver = beaconRay != null && beaconRay.gameObject.activeSelf;
                    var prog = fm.GetFactionProgress(FactionManager.FactionCoalitionId);
                    Debug.Log($"[ExtractionQA] Post-Delivery Check: State={centerPad.State} (exp Cooldown), Cooldown={centerPad.CooldownRemaining:0.0}s, " +
                              $"BeaconActive={beaconAfterDeliver} (exp False), Prompt='{centerPad.GetPromptLabel()}', TotalScore={prog.TotalScore:0.0} (exp 22.5)");

                    PlayerScavengeInteractor.CloseActiveExtractionTerminal();
                    yield return null;

                    // Screenshot player HUD showing live 60s Cooldown prompt on pad
                    ScreenCapture.CaptureScreenshot(Path.Combine(ArtifactDir, "extraction_cooldown_prompt.png"));
                    yield return new WaitForSeconds(0.25f);
                }

                FinishQA();
            }

            private void CaptureCameraTexture(string outputPath, int w, int h)
            {
                var rt = new RenderTexture(w, h, 24);
                _qaCam.targetTexture = rt;
                var prev = RenderTexture.active;
                RenderTexture.active = rt;
                _qaCam.Render();
                var tex = new Texture2D(w, h, TextureFormat.RGBA32, false);
                tex.ReadPixels(new Rect(0, 0, w, h), 0, 0);
                tex.Apply();
                File.WriteAllBytes(outputPath, tex.EncodeToPNG());
                _qaCam.targetTexture = null;
                RenderTexture.active = prev;
                Object.Destroy(rt);
                Object.Destroy(tex);
                Debug.Log($"[ExtractionQA] Saved screenshot: {outputPath}");
            }

            private static int CountOpenPads(List<ExtractionPadInteractable> pads)
            {
                int count = 0;
                for (int i = 0; i < pads.Count; i++)
                {
                    if (pads[i] != null && pads[i].State == ExtractionPadState.Open) count++;
                }
                return count;
            }

            private void FinishQA()
            {
                Debug.Log("[ExtractionQA] === EXTRACTION OVERHAUL VERIFICATION COMPLETE ===");
                var nm = NetworkManager.Singleton;
                if (nm != null && nm.IsListening) nm.Shutdown();
                Destroy(gameObject);
                EditorApplication.isPlaying = false;
            }
        }
    }
}
#endif
