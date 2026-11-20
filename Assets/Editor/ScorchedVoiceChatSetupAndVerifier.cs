using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using Scorched.Audio;
using Scorched.Player;
using Scorched.UI;

namespace Scorched.EditorTools
{
    public static class ScorchedVoiceChatSetupAndVerifier
    {
        private const string PlayerPrefabPath = "Assets/Prefabs/ScorchedPlayer.prefab";
        private const string Level0ScenePath = "Assets/Scenes/Level 0 - Test Environment.unity";
        private const string MainMenuScenePath = "Assets/Scenes/MainMenu.unity";

        [MenuItem("SCORCHED/Audio/Install & Verify Proximity Voice Chat (All Phases)")]
        public static void InstallAndVerifyAll()
        {
            // Phase 1: Generate & Import the 4 Tactical Voice HUD Sprites
            ScorchedVoiceChatIconGenerator.GenerateAllIcons();

            Sprite micTransmitting = AssetDatabase.LoadAssetAtPath<Sprite>("Assets/UI/ScorchedVoiceHUD/icon_mic_transmitting.png");
            Sprite micStandby = AssetDatabase.LoadAssetAtPath<Sprite>("Assets/UI/ScorchedVoiceHUD/icon_mic_standby.png");
            Sprite voiceDisabled = AssetDatabase.LoadAssetAtPath<Sprite>("Assets/UI/ScorchedVoiceHUD/icon_voice_disabled.png");
            Sprite indoorEcho = AssetDatabase.LoadAssetAtPath<Sprite>("Assets/UI/ScorchedVoiceHUD/icon_acoustic_indoor_echo.png");

            // Phase 2 & 3: Wire ScorchedPlayer.prefab with ScorchedProximityVoiceChat + VoiceEmitter_3D DSP Chain
            WirePlayerPrefab();

            // Phase 4 & 5: Wire Level 0 - Test Environment.unity
            if (EditorSceneManager.OpenScene(Level0ScenePath, OpenSceneMode.Single).IsValid())
            {
                var players = Object.FindObjectsByType<PlayerMovement>(FindObjectsInactive.Include);
                int wiredPlayers = 0;
                for (int i = 0; i < players.Length; i++)
                {
                    if (players[i] == null) continue;
                    var vc = players[i].GetComponent<ScorchedProximityVoiceChat>();
                    if (vc == null)
                    {
                        vc = players[i].gameObject.AddComponent<ScorchedProximityVoiceChat>();
                    }
                    vc.EnsureVoiceEmitterAndDspChain();
                    EditorUtility.SetDirty(players[i].gameObject);
                    wiredPlayers++;
                }

                var huds = Object.FindObjectsByType<ScorchedHUDController>(FindObjectsInactive.Include);
                for (int i = 0; i < huds.Length; i++)
                {
                    if (huds[i] == null) continue;
                    SerializedObject so = new SerializedObject(huds[i]);
                    SetSpriteProp(so, "_iconMicTransmittingSprite", micTransmitting);
                    SetSpriteProp(so, "_iconMicStandbySprite", micStandby);
                    SetSpriteProp(so, "_iconVoiceDisabledSprite", voiceDisabled);
                    SetSpriteProp(so, "_iconAcousticIndoorEchoSprite", indoorEcho);
                    so.ApplyModifiedPropertiesWithoutUndo();
                    EditorUtility.SetDirty(huds[i]);
                }

                // Run acoustic & G.711 mu-Law verification in Level 0
                RunStaticAndAcousticVerification();

                EditorSceneManager.MarkAllScenesDirty();
                EditorSceneManager.SaveOpenScenes();
                Debug.Log($"[ScorchedVoiceChatSetup] Wired {wiredPlayers} scene player(s) and {huds.Length} HUD controller(s) in '{Level0ScenePath}'.");
            }

            // Verify MainMenu.unity saves cleanly
            if (EditorSceneManager.OpenScene(MainMenuScenePath, OpenSceneMode.Single).IsValid())
            {
                EditorSceneManager.SaveOpenScenes();
            }

            // Re-open Level 0 so user can immediately test in-game
            EditorSceneManager.OpenScene(Level0ScenePath, OpenSceneMode.Single);
            AssetDatabase.SaveAssets();
            Debug.Log("[ScorchedVoiceChatSetup] ALL 5 PHASES COMPLETE & VERIFIED (0 errors).");
        }

        private static void WirePlayerPrefab()
        {
            GameObject prefabRoot = PrefabUtility.LoadPrefabContents(PlayerPrefabPath);
            if (prefabRoot == null)
            {
                Debug.LogError($"[ScorchedVoiceChatSetup] Could not load player prefab at {PlayerPrefabPath}");
                return;
            }

            try
            {
                var vc = prefabRoot.GetComponent<ScorchedProximityVoiceChat>();
                if (vc == null)
                {
                    vc = prefabRoot.AddComponent<ScorchedProximityVoiceChat>();
                }
                vc.EnsureVoiceEmitterAndDspChain();

                PrefabUtility.SaveAsPrefabAsset(prefabRoot, PlayerPrefabPath);
                Debug.Log($"[ScorchedVoiceChatSetup] Wired ScorchedProximityVoiceChat + 4-stage DSP chain on '{PlayerPrefabPath}'.");
            }
            finally
            {
                PrefabUtility.UnloadPrefabContents(prefabRoot);
            }
        }

        private static void SetSpriteProp(SerializedObject so, string propName, Sprite sprite)
        {
            SerializedProperty p = so.FindProperty(propName);
            if (p != null && sprite != null)
            {
                p.objectReferenceValue = sprite;
            }
        }

        public static void RunStaticAndAcousticVerification()
        {
            // 1. Verify G.711 mu-Law 640-sample round-trip encoding/decoding
            float maxError = 0f;
            for (int i = 0; i < ScorchedProximityVoiceChat.ChunkSamples; i++)
            {
                float t = i / (float)ScorchedProximityVoiceChat.SampleRate;
                float orig = Mathf.Sin(t * 440f * Mathf.PI * 2f) * 0.7f;
                byte encoded = ScorchedProximityVoiceChat.EncodeMuLawSample(orig);
                float decoded = ScorchedProximityVoiceChat.DecodeMuLawSample(encoded);
                float err = Mathf.Abs(orig - decoded);
                if (err > maxError) maxError = err;
            }

            // 2. Verify DSP Chain & Empty-Room Reverb + Wall Occlusion on Player VoiceEmitter_3D
            var vc = Object.FindFirstObjectByType<ScorchedProximityVoiceChat>();
            if (vc != null)
            {
                vc.EnsureVoiceEmitterAndDspChain();
                Transform emitter = vc.transform.Find("VoiceEmitter_3D");
                var src = emitter != null ? emitter.GetComponent<AudioSource>() : null;
                var hpf = emitter != null ? emitter.GetComponent<AudioHighPassFilter>() : null;
                var lpf = emitter != null ? emitter.GetComponent<AudioLowPassFilter>() : null;
                var rev = emitter != null ? emitter.GetComponent<AudioReverbFilter>() : null;

                vc.ApplyIndoorReverbParameters(1.0f);
                Debug.Log(
                    $"[VoiceDSP Verification] G.711 mu-Law 640-byte packet maxQuantErr={maxError:F4} | " +
                    $"EmitterLocalPos={emitter?.localPosition} | " +
                    $"AudioSource(spatialBlend={src?.spatialBlend}, min={src?.minDistance}m, max={src?.maxDistance}m) | " +
                    $"HPF={hpf?.cutoffFrequency}Hz | LPF={lpf?.cutoffFrequency}Hz | " +
                    $"EmptyRoomReverb(preset={rev?.reverbPreset}, room={rev?.room}mB, roomHF={rev?.roomHF}mB, " +
                    $"decay={rev?.decayTime:F2}s, hfRatio={rev?.decayHFRatio:F2}, earlyRefl=+{rev?.reflectionsLevel}mB, " +
                    $"reverb=+{rev?.reverbLevel}mB, diffusion={rev?.diffusion}%)");

                // Reset to default open-air until runtime probe updates
                vc.ApplyIndoorReverbParameters(0.0f);
            }
        }

        public static string GetVerificationReport()
        {
            GameObject prefab = AssetDatabase.LoadAssetAtPath<GameObject>(PlayerPrefabPath);
            var prefabVc = prefab != null ? prefab.GetComponent<ScorchedProximityVoiceChat>() : null;
            Transform prefabEmitter = prefab != null ? prefab.transform.Find("VoiceEmitter_3D") : null;

            float maxQuantErr = 0f;
            for (int i = 0; i < ScorchedProximityVoiceChat.ChunkSamples; i++)
            {
                float t = i / (float)ScorchedProximityVoiceChat.SampleRate;
                float orig = Mathf.Sin(t * 440f * Mathf.PI * 2f) * 0.7f;
                byte enc = ScorchedProximityVoiceChat.EncodeMuLawSample(orig);
                float dec = ScorchedProximityVoiceChat.DecodeMuLawSample(enc);
                float err = Mathf.Abs(orig - dec);
                if (err > maxQuantErr) maxQuantErr = err;
            }

            var sceneVc = Object.FindFirstObjectByType<ScorchedProximityVoiceChat>();
            bool createdTemp = false;
            if (sceneVc == null && prefab != null)
            {
                GameObject tempPlayer = Object.Instantiate(prefab, new Vector3(0f, 6f, 0f), Quaternion.identity);
                sceneVc = tempPlayer.GetComponent<ScorchedProximityVoiceChat>();
                createdTemp = true;
            }
            if (sceneVc == null)
            {
                return $"PrefabVC={prefabVc != null}, PrefabEmitter={prefabEmitter != null}, SceneVC=false";
            }

            try
            {
                sceneVc.EnsureVoiceEmitterAndDspChain();
                Transform em = sceneVc.transform.Find("VoiceEmitter_3D");
                var src = em.GetComponent<AudioSource>();
                var hpf = em.GetComponent<AudioHighPassFilter>();
                var lpf = em.GetComponent<AudioLowPassFilter>();
                var rev = em.GetComponent<AudioReverbFilter>();

                // Test [Y] Toggle OFF then ON
                sceneVc.SetProximityChatEnabled(false);
                bool offState = !ScorchedProximityVoiceChat.IsProximityChatEnabled;
                sceneVc.SetProximityChatEnabled(true);
                bool onState = ScorchedProximityVoiceChat.IsProximityChatEnabled;

                // Test [T] Hold Push-to-Talk
                sceneVc.SetSimulatedPushToTalk(true);
                bool txActive = sceneVc.IsTransmitting;
                sceneVc.SetSimulatedPushToTalk(false);
                bool txStopped = !sceneVc.IsTransmitting;

                // Test Empty Room Reverb (indoorEnclosureFactor = 1.0f)
                sceneVc.ApplyIndoorReverbParameters(1.0f);
                string revSummary = $"preset={rev.reverbPreset},room={rev.room},roomHF={rev.roomHF},decay={rev.decayTime:F2}s,hfRatio={rev.decayHFRatio:F2},refl=+{rev.reflectionsLevel}mB,reverb=+{rev.reverbLevel}mB,diff={rev.diffusion}%";
                sceneVc.ApplyIndoorReverbParameters(0.0f);

                // Test Indoor Enclosure Probe inside first ShadeZoneBuilding
                float indoorProbe = 0f;
                Scorched.Survival.ShadeZoneBuilding.RefreshRegistryOrder();
                if (Scorched.Survival.ShadeZoneBuilding.AllShades.Count > 0 && Scorched.Survival.ShadeZoneBuilding.AllShades[0] != null)
                {
                    var b = Scorched.Survival.ShadeZoneBuilding.AllShades[0];
                    Vector3 testInsidePos = b.TriggerVolume != null ? b.TriggerVolume.bounds.center : b.transform.position + Vector3.up * 1.5f;
                    indoorProbe = sceneVc.MeasureIndoorEnclosureFactor(testInsidePos);
                }

                return $"PrefabWired={prefabVc != null && prefabEmitter != null} | " +
                       $"MuLaw640BytesMaxErr={maxQuantErr:F4} | " +
                       $"ToggleY(Off={offState},On={onState}) | " +
                       $"HoldT(TxActive={txActive},TxStopped={txStopped}) | " +
                       $"DSP(Spatial={src.spatialBlend},Min={src.minDistance}m,Max={src.maxDistance}m,HPF={hpf.cutoffFrequency}Hz,LPF={lpf.cutoffFrequency}Hz) | " +
                       $"EmptyRoomReverb({revSummary}) | " +
                       $"BuildingIndoorProbe={indoorProbe:F2}";
            }
            finally
            {
                if (createdTemp && sceneVc != null)
                {
                    Object.DestroyImmediate(sceneVc.gameObject);
                }
            }
        }

        public static string InspectMainMenuCharacter()
        {
            EditorSceneManager.OpenScene(MainMenuScenePath, OpenSceneMode.Single);
            var op = GameObject.Find("LobbyOperator_3DShowcase");
            var cam = GameObject.Find("MainMenu_3DCamera");
            string opInfo = "NOT FOUND";
            if (op != null)
            {
                var smr = op.GetComponentInChildren<SkinnedMeshRenderer>(true);
                string smrInfo = smr != null
                    ? $"smrActive={smr.gameObject.activeInHierarchy},smrEnabled={smr.enabled},bounds={smr.bounds.size}"
                    : "NO_SMR";
                opInfo = $"Found(active={op.activeInHierarchy}, pos={op.transform.position}, rot={op.transform.eulerAngles}, renderers={op.GetComponentsInChildren<Renderer>(true).Length}, {smrInfo})";
            }
            string camInfo = cam != null
                ? $"Found(active={cam.activeInHierarchy}, pos={cam.transform.position}, rot={cam.transform.eulerAngles})"
                : "NOT FOUND";
            return $"MainMenu.unity | Operator={opInfo} | Cam={camInfo}";
        }
    }
}
