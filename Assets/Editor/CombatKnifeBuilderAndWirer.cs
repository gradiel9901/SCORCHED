using System;
using System.Collections.Generic;
using System.IO;
using Scorched.Combat;
using Scorched.Player;
using Scorched.UI;
using UnityEditor;
using UnityEditor.Animations;
using UnityEditor.SceneManagement;
using UnityEngine;

namespace Scorched.EditorTools
{
    public static class CombatKnifeBuilderAndWirer
    {
        private const string SourceKnifePrefabPath = "Assets/Prefabs/Knife/Knife.prefab";
        private const string SourceIconJpg = @"C:\Users\JM\.gemini\antigravity\brain\a36b9384-20ca-483a-b0fc-07b4e8403a64\icon_combat_knife_1794590769872.jpg";
        private const string HudIconPng = "Assets/UI/ScorchedHUD/icon_combat_knife.png";
        private const string ResourcesIconPng = "Assets/Resources/UI/icon_combat_knife.png";

        private const string KnifePrefabPath = "Assets/Prefabs/Weapons/CombatKnife_Viewmodel.prefab";
        private const string KnifeResourcesPrefabPath = "Assets/Resources/Weapons/CombatKnife_Viewmodel.prefab";
        private const string ControllerPath = "Assets/Animations/Player/01_Player.controller";

        private static readonly string[] PlayerPrefabPaths =
        {
            "Assets/Prefabs/ScorchedPlayer.prefab",
            "Assets/Prefabs/Player.prefab"
        };

        // Normalized scale (~1.12m raw Knife.prefab -> ~0.308m realistic survival knife)
        private const float NormalizedKnifeScale = 0.275f;
        // Center of grip_Lowpoly inside raw Knife.prefab root space
        private static readonly Vector3 RawGripCenter = new Vector3(-0.24f, 1.05f, -0.045f);
        // Center of closed palm inside Bandit hand.r bone space (+Y fingers, -Z palm, +X thumb/index)
        private static readonly Vector3 HandRightPalmCenter = new Vector3(0.008f, 0.068f, -0.026f);

        private static readonly (string name, Vector3 euler)[] WorldRightHandFingerCurl =
        {
            ("c_thumb1.r", new Vector3(28f, 75f, -45f)),
            ("c_thumb2.r", new Vector3(-28f, 0f, 0f)),
            ("c_thumb3.r", new Vector3(-32f, 0f, 0f)),
            ("c_index1.r", new Vector3(-62f, 4f, -6f)),
            ("c_index2.r", new Vector3(-68f, 0f, 0f)),
            ("c_index3.r", new Vector3(-65f, 0f, 0f)),
            ("c_middle1.r", new Vector3(-66f, 6f, -10f)),
            ("c_middle2.r", new Vector3(-70f, 0f, 0f)),
            ("c_middle3.r", new Vector3(-65f, 0f, 0f)),
            ("c_ring1.r", new Vector3(-65f, 4f, -12f)),
            ("c_ring2.r", new Vector3(-68f, 0f, 0f)),
            ("c_ring3.r", new Vector3(-62f, 0f, 0f)),
            ("c_pinky1.r", new Vector3(-68f, -6f, 8f)),
            ("c_pinky2.r", new Vector3(-65f, 0f, 0f)),
            ("c_pinky3.r", new Vector3(-60f, 0f, 0f))
        };

        [MenuItem("SCORCHED/Build & Wire Combat Knife System")]
        public static void BuildAndWireAll()
        {
            EnsureFolders();

            Sprite knifeSprite = BuildTransparentKnifeIcon();
            GameObject knifePrefab = BuildNormalizedKnifePrefabFromAsset();
            WirePlayerPrefabs(knifePrefab);
            WireSceneObjects(knifeSprite, knifePrefab);

            AssetDatabase.SaveAssets();
            AssetDatabase.Refresh();
            Debug.Log("[CombatKnifeBuilder] Built and wired Assets/Prefabs/Knife/Knife.prefab (~0.31m normalized, colliders removed) into RightHand KnifeGripSocket & FPS_ViewmodelRig.");
        }

        [MenuItem("SCORCHED/Verify Combat Knife System")]
        public static void VerifyCombatKnifeSystem()
        {
            var sb = new System.Text.StringBuilder();
            bool ok = true;

            void Assert(bool cond, string msg)
            {
                if (!cond) ok = false;
                sb.AppendLine($"[{(cond ? "PASS" : "FAIL")}] {msg}");
            }

            var hudSprite = AssetDatabase.LoadAssetAtPath<Sprite>(HudIconPng);
            var resSprite = Resources.Load<Sprite>("UI/icon_combat_knife");
            Assert(hudSprite != null, $"HUD Sprite loaded: {HudIconPng}");
            Assert(resSprite != null, "Resources Sprite loaded: UI/icon_combat_knife");

            var knifePrefab = AssetDatabase.LoadAssetAtPath<GameObject>(KnifePrefabPath);
            var resKnifePrefab = Resources.Load<GameObject>("Weapons/CombatKnife_Viewmodel");
            int vmColliders = knifePrefab != null ? knifePrefab.GetComponentsInChildren<Collider>(true).Length : -1;
            Assert(knifePrefab != null && knifePrefab.transform.Find("KnifeGripTarget") != null && knifePrefab.transform.Find("BladeHitPoint") != null && vmColliders == 0,
                $"CombatKnife_Viewmodel.prefab ready from Knife.prefab (colliders={vmColliders})");
            Assert(resKnifePrefab != null, "Resources prefab loaded: Weapons/CombatKnife_Viewmodel");

            var ctrl = AssetDatabase.LoadAssetAtPath<AnimatorController>(ControllerPath);
            var sm = ctrl != null && ctrl.layers.Length > 0 ? ctrl.layers[0].stateMachine : null;
            bool stabbingValid = false;
            float stabbingLen = 0f;
            if (sm != null)
            {
                foreach (var s in sm.states)
                {
                    if (s.state != null && s.state.name == "Stabbing" && s.state.motion is AnimationClip clip)
                    {
                        stabbingValid = true;
                        stabbingLen = clip.length;
                        break;
                    }
                }
            }
            Assert(stabbingValid, $"AnimatorController Base Layer state 'Stabbing' has valid clip (len={stabbingLen:F3}s)");

            foreach (string p in PlayerPrefabPaths)
            {
                var go = AssetDatabase.LoadAssetAtPath<GameObject>(p);
                bool hasMelee = go != null && go.GetComponent<PlayerMeleeController>() != null;
                Transform handR = go != null ? FindDeepChild(go.transform, "hand.r") : null;
                Transform gripSocket = handR != null ? handR.Find("KnifeGripSocket") : null;
                int socketColliders = gripSocket != null ? gripSocket.GetComponentsInChildren<Collider>(true).Length : -1;
                Transform vmKnife = go != null ? FindDeepChild(go.transform, "Viewmodel_CombatKnife") : null;
                Transform headBone = go != null ? FindDeepChild(go.transform, "head.x") : null;
                Transform vmRig = go != null ? FindDeepChild(go.transform, "FPS_ViewmodelRig") : null;
                var banditSmr = go != null ? go.GetComponentInChildren<SkinnedMeshRenderer>(true) : null;
                bool headScaleOne = headBone != null && Vector3.Distance(headBone.localScale, Vector3.one) < 0.001f;
                bool bodyVisible = banditSmr != null && banditSmr.shadowCastingMode == UnityEngine.Rendering.ShadowCastingMode.On;
                bool rigOff = vmRig != null && !vmRig.gameObject.activeSelf;
                Assert(hasMelee && gripSocket != null && socketColliders == 0 && vmKnife != null && headScaleOne && bodyVisible && rigOff,
                    $"{p}: Melee={hasMelee}, Socket={gripSocket != null} (col={socketColliders}), HeadScale1={headScaleOne}, BodyVisible={bodyVisible}, VMRigOff={rigOff}");
            }

            // Functional exact stab damage test (Head = 10, Body = 5) + Alive -> Downed
            var playerPrefab = AssetDatabase.LoadAssetAtPath<GameObject>("Assets/Prefabs/ScorchedPlayer.prefab");
            if (playerPrefab != null)
            {
                var testGo = UnityEngine.Object.Instantiate(playerPrefab);
                testGo.name = "__VerifyMeleeDamagePlayer";
                var hc = testGo.GetComponent<PlayerHealthController>();
                if (hc != null)
                {
                    float startHp = hc.CurrentHealthValue;
                    float bodyDmg = PlayerMeleeController.GetExactStabDamage(false);
                    float headDmg = PlayerMeleeController.GetExactStabDamage(true);
                    hc.TakeExactDamage(bodyDmg, 9991);
                    float afterBody = hc.CurrentHealthValue;
                    hc.TakeExactDamage(headDmg, 9992);
                    float afterHead = hc.CurrentHealthValue;
                    Assert(Mathf.Approximately(bodyDmg, 5f) && Mathf.Approximately(headDmg, 10f) &&
                           Mathf.Approximately(startHp - afterBody, 5f) && Mathf.Approximately(afterBody - afterHead, 10f),
                        $"Exact stab damage matrix verified: Body={bodyDmg} ({startHp}->{afterBody}), Head={headDmg} ({afterBody}->{afterHead})");

                    hc.TakeExactDamage(100f, 9993);
                    Assert(hc.LifeState == PlayerLifeState.Downed, $"Lethal stab knocks Alive -> Downed (state={hc.LifeState})");
                }
                UnityEngine.Object.DestroyImmediate(testGo);
            }

            string report = $"[CombatKnifeVerify] Overall={(ok ? "PASS" : "FAIL")}\n{sb}";
            File.WriteAllText(@"C:\Users\JM\.gemini\antigravity\brain\a36b9384-20ca-483a-b0fc-07b4e8403a64\scratch\combat_knife_verify.txt", report);
            Debug.Log(report);
        }

        [MenuItem("SCORCHED/Capture Knife Visual Verification Shots")]
        public static void CaptureVerificationScreenshots()
        {
            var scene = EditorSceneManager.GetActiveScene();
            if (!scene.IsValid() || scene.path != "Assets/Scenes/Level 0 - Test Environment.unity")
            {
                scene = EditorSceneManager.OpenScene("Assets/Scenes/Level 0 - Test Environment.unity", OpenSceneMode.Single);
            }

            var playerPrefab = AssetDatabase.LoadAssetAtPath<GameObject>("Assets/Prefabs/ScorchedPlayer.prefab");
            if (playerPrefab == null)
            {
                Debug.LogError("[CombatKnifeVerify] ScorchedPlayer.prefab not found!");
                return;
            }

            // Place temporary player on flat courtyard street
            Vector3 spawnPos = new Vector3(12f, 1.0f, -8f);
            if (Physics.Raycast(new Vector3(12f, 120f, -8f), Vector3.down, out RaycastHit groundHit, 200f))
            {
                spawnPos = groundHit.point;
            }
            var tempPlayer = (GameObject)PrefabUtility.InstantiatePrefab(playerPrefab);
            tempPlayer.name = "__KnifeVisualCheckPlayer";
            tempPlayer.transform.position = spawnPos;
            tempPlayer.transform.rotation = Quaternion.identity;

            var fps = tempPlayer.GetComponent<FPSPerspectiveController>();
            var pm = tempPlayer.GetComponent<PlayerMovement>();
            var melee = tempPlayer.GetComponent<PlayerMeleeController>();
            var anim = tempPlayer.GetComponent<Animator>();
            var ctrl = anim != null ? anim.runtimeAnimatorController as AnimatorController : null;
            AnimationClip idleClip = null;
            AnimationClip stabClip = null;
            if (ctrl != null && ctrl.layers.Length > 0)
            {
                foreach (var st in ctrl.layers[0].stateMachine.states)
                {
                    if (st.state == null) continue;
                    if (st.state.name == "Idle") idleClip = st.state.motion as AnimationClip;
                    else if (st.state.name == "Stabbing") stabClip = st.state.motion as AnimationClip;
                }
            }

            if (fps != null)
            {
                fps.ApplyCurrentMode();
            }

            string artDir = @"C:\Users\JM\.gemini\antigravity\brain\a36b9384-20ca-483a-b0fc-07b4e8403a64";
            Camera cam = tempPlayer.GetComponentInChildren<Camera>(true);

            void RefreshSkinnedMeshes()
            {
                foreach (var s in tempPlayer.GetComponentsInChildren<SkinnedMeshRenderer>(true))
                {
                    s.updateWhenOffscreen = true;
                    s.forceMatrixRecalculationPerRender = true;
                    s.enabled = false;
                    s.enabled = true;
                }
            }

            if (cam != null)
            {
                // 1. Intact Idle/Guard pose (real skeleton + KnifeGripSocket + additive shoulder lift)
                if (idleClip != null) idleClip.SampleAnimation(tempPlayer, 0f);
                if (pm != null) pm.UpdateCameraPositionAndRotation();
                if (fps != null) fps.PostLateUpdateIK();
                RefreshSkinnedMeshes();
                RenderCameraToPng(cam, Path.Combine(artDir, "knife_fps_guard_1080p.png"), 1920, 1080);

                // 2. Real "Stabbing" animation peak (nt=0.15 = ~0.355s, 0 deg shoulder override, 100% pure Animator clip!)
                if (melee != null && fps != null)
                {
                    var fIsStabbing = typeof(PlayerMeleeController).GetField("_isStabbing", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance);
                    var fStabElapsed = typeof(PlayerMeleeController).GetField("_stabElapsed", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance);
                    fIsStabbing?.SetValue(melee, true);
                    fStabElapsed?.SetValue(melee, 0.355f);
                    if (stabClip != null) stabClip.SampleAnimation(tempPlayer, 0.15f * stabClip.length);
                    if (pm != null) pm.UpdateCameraPositionAndRotation();
                    fps.PostLateUpdateIK();
                    RefreshSkinnedMeshes();

                    Transform headBone = FindDeepChild(tempPlayer.transform, "head.x");
                    Transform neckBone = FindDeepChild(tempPlayer.transform, "neck.x");
                    Transform armR = FindDeepChild(tempPlayer.transform, "arm_stretch.r");
                    Transform foreR = FindDeepChild(tempPlayer.transform, "forearm_stretch.r");
                    Transform handRCheck = FindDeepChild(tempPlayer.transform, "hand.r");
                    Transform vmRigCheck = FindDeepChild(tempPlayer.transform, "FPS_ViewmodelRig");
                    string diagLine = $"[RealStabDiag] vmRigActive={(vmRigCheck != null && vmRigCheck.gameObject.activeSelf)} headScale={(headBone != null ? headBone.localScale.ToString() : "null")} neckScale={(neckBone != null ? neckBone.localScale.ToString() : "null")} handRLocalPos={(handRCheck != null ? handRCheck.localPosition.ToString("F3") : "null")} shoulderToHand={(armR && handRCheck ? Vector3.Distance(armR.position, handRCheck.position) : -1f):F3} upper={(armR && foreR ? Vector3.Distance(armR.position, foreR.position) : -1f):F3} lower={(foreR && handRCheck ? Vector3.Distance(foreR.position, handRCheck.position) : -1f):F3}";
                    File.WriteAllText(@"C:\Users\JM\.gemini\antigravity\brain\a36b9384-20ca-483a-b0fc-07b4e8403a64\scratch\stab_ik_diag.txt", diagLine);
                    Debug.Log(diagLine);

                    RenderCameraToPng(cam, Path.Combine(artDir, "knife_fps_stab_lunge_1080p.png"), 1920, 1080);

                    // 3. Full-body Scene Side View during Stabbing (head scale 1 for complete silhouette + shadow match)
                    if (headBone != null) headBone.localScale = Vector3.one;
                    RefreshSkinnedMeshes();
                    var sideGo = new GameObject("__SceneSkeletonSideCam");
                    var sideCam = sideGo.AddComponent<Camera>();
                    sideCam.fieldOfView = 45f;
                    sideCam.transform.position = tempPlayer.transform.position + new Vector3(2.2f, 1.4f, 1.4f);
                    sideCam.transform.LookAt(tempPlayer.transform.position + new Vector3(0f, 1.0f, 0.2f));
                    RenderCameraToPng(sideCam, Path.Combine(artDir, "knife_scene_skeleton_side.png"), 1920, 1080);
                    UnityEngine.Object.DestroyImmediate(sideGo);

                    fIsStabbing?.SetValue(melee, false);
                }
            }

            // 4. 3rd-person World Knife inside hand.r close-up
            Transform handR = FindDeepChild(tempPlayer.transform, "hand.r");
            Transform socket = handR != null ? handR.Find("KnifeGripSocket") : null;
            if (socket != null)
            {
                if (idleClip != null) idleClip.SampleAnimation(tempPlayer, 0f);
                if (fps != null) fps.PostLateUpdateIK();
                Transform headBone = FindDeepChild(tempPlayer.transform, "head.x");
                if (headBone != null) headBone.localScale = Vector3.one;
                socket.gameObject.SetActive(true);
                RefreshSkinnedMeshes();
                var wCamGo = new GameObject("__WorldKnifeCam");
                var wCam = wCamGo.AddComponent<Camera>();
                wCam.nearClipPlane = 0.01f;
                wCam.fieldOfView = 40f;
                wCam.transform.position = socket.position + tempPlayer.transform.TransformDirection(new Vector3(0.32f, 0.18f, 0.28f));
                wCam.transform.LookAt(socket.position);
                RenderCameraToPng(wCam, Path.Combine(artDir, "knife_world_hand_closeup.png"), 1024, 768);
                UnityEngine.Object.DestroyImmediate(wCamGo);
            }

            UnityEngine.Object.DestroyImmediate(tempPlayer);
            Debug.Log("[CombatKnifeVerify] Captured knife_fps_guard_1080p.png, knife_fps_stab_lunge_1080p.png, knife_scene_skeleton_side.png, and knife_world_hand_closeup.png.");
        }

        private static void RenderCameraToPng(Camera cam, string filePath, int width, int height)
        {
            var rt = new RenderTexture(width, height, 24, RenderTextureFormat.ARGB32);
            var prevTarget = cam.targetTexture;
            bool prevEnabled = cam.enabled;
            cam.enabled = true;
            cam.targetTexture = rt;
            cam.Render();
            RenderTexture.active = rt;
            var tex = new Texture2D(width, height, TextureFormat.RGB24, false);
            tex.ReadPixels(new Rect(0, 0, width, height), 0, 0);
            tex.Apply();
            File.WriteAllBytes(filePath, tex.EncodeToPNG());
            RenderTexture.active = null;
            cam.targetTexture = prevTarget;
            cam.enabled = prevEnabled;
            UnityEngine.Object.DestroyImmediate(tex);
            rt.Release();
            UnityEngine.Object.DestroyImmediate(rt);
        }

        private static void EnsureFolders()
        {
            string[] dirs =
            {
                "Assets/UI/ScorchedHUD",
                "Assets/Resources/UI",
                "Assets/Resources/Weapons",
                "Assets/Prefabs/Weapons"
            };
            foreach (string d in dirs)
            {
                if (!Directory.Exists(d)) Directory.CreateDirectory(d);
            }
        }

        private static Sprite BuildTransparentKnifeIcon()
        {
            if (!File.Exists(SourceIconJpg))
            {
                return AssetDatabase.LoadAssetAtPath<Sprite>(HudIconPng);
            }

            byte[] jpgBytes = File.ReadAllBytes(SourceIconJpg);
            Texture2D src = new Texture2D(2, 2, TextureFormat.RGBA32, false);
            src.LoadImage(jpgBytes);

            int w = src.width;
            int h = src.height;
            Color32[] pixels = src.GetPixels32();

            Color bg = ((Color)pixels[0] + (Color)pixels[w - 1] + (Color)pixels[(h - 1) * w] + (Color)pixels[h * w - 1]) * 0.25f;
            bool[] visited = new bool[w * h];
            Queue<int> queue = new Queue<int>();

            void EnqueueIfBg(int idx)
            {
                if (visited[idx]) return;
                Color c = pixels[idx];
                float dist = Vector3.Distance(new Vector3(c.r, c.g, c.b), new Vector3(bg.r, bg.g, bg.b));
                if (dist < 0.20f)
                {
                    visited[idx] = true;
                    queue.Enqueue(idx);
                }
            }

            for (int x = 0; x < w; x++) { EnqueueIfBg(x); EnqueueIfBg((h - 1) * w + x); }
            for (int y = 0; y < h; y++) { EnqueueIfBg(y * w); EnqueueIfBg(y * w + (w - 1)); }

            while (queue.Count > 0)
            {
                int idx = queue.Dequeue();
                Color32 p = pixels[idx];
                p.a = 0;
                pixels[idx] = p;

                int x = idx % w;
                int y = idx / w;
                if (x > 0) EnqueueIfBg(idx - 1);
                if (x < w - 1) EnqueueIfBg(idx + 1);
                if (y > 0) EnqueueIfBg(idx - w);
                if (y < h - 1) EnqueueIfBg(idx + w);
            }

            Texture2D dst = new Texture2D(w, h, TextureFormat.RGBA32, false);
            dst.SetPixels32(pixels);
            dst.Apply();
            byte[] pngBytes = dst.EncodeToPNG();
            UnityEngine.Object.DestroyImmediate(src);
            UnityEngine.Object.DestroyImmediate(dst);

            File.WriteAllBytes(HudIconPng, pngBytes);
            File.WriteAllBytes(ResourcesIconPng, pngBytes);
            AssetDatabase.ImportAsset(HudIconPng, ImportAssetOptions.ForceUpdate);
            AssetDatabase.ImportAsset(ResourcesIconPng, ImportAssetOptions.ForceUpdate);

            ConfigureSpriteImporter(HudIconPng);
            ConfigureSpriteImporter(ResourcesIconPng);
            return AssetDatabase.LoadAssetAtPath<Sprite>(HudIconPng);
        }

        private static void ConfigureSpriteImporter(string path)
        {
            var importer = AssetImporter.GetAtPath(path) as TextureImporter;
            if (importer == null) return;
            importer.textureType = TextureImporterType.Sprite;
            importer.spriteImportMode = SpriteImportMode.Single;
            importer.alphaIsTransparency = true;
            importer.mipmapEnabled = false;
            importer.SaveAndReimport();
        }

        private static GameObject BuildNormalizedKnifePrefabFromAsset()
        {
            GameObject sourceKnife = AssetDatabase.LoadAssetAtPath<GameObject>(SourceKnifePrefabPath);
            if (sourceKnife == null)
            {
                Debug.LogError($"[CombatKnifeBuilder] Source knife prefab not found at {SourceKnifePrefabPath}");
                return null;
            }

            // Root container has handle center at (0,0,0), blade pointing along +Z, spine along +Y
            var root = new GameObject("CombatKnife_Viewmodel");

            var pivot = new GameObject("KnifePivot");
            pivot.transform.SetParent(root.transform, false);
            pivot.transform.localPosition = Vector3.zero;
            pivot.transform.localRotation = Quaternion.Euler(0f, -90f, 0f); // maps raw +X blade -> parent +Z forward

            var meshClone = UnityEngine.Object.Instantiate(sourceKnife, pivot.transform);
            meshClone.name = "Knife_Asset";
            meshClone.transform.localScale = Vector3.one * NormalizedKnifeScale;
            meshClone.transform.localRotation = Quaternion.identity;
            meshClone.transform.localPosition = -RawGripCenter * NormalizedKnifeScale;

            // Remove all MeshColliders / Colliders so held knife never collides with CharacterController
            foreach (var col in meshClone.GetComponentsInChildren<Collider>(true))
            {
                UnityEngine.Object.DestroyImmediate(col);
            }
            foreach (var mr in meshClone.GetComponentsInChildren<MeshRenderer>(true))
            {
                mr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            }

            // Calibrated Right-Hand IK target: places Bandit palm center directly onto handle center (0,0,0)
            // Bandit hand.r axes: +Y = fingers, +Z = knuckles (-Z = palm), +X = thumb/index edge
            Vector3 handKnucklesFwd = new Vector3(0.94f, 0.25f, 0.22f).normalized;
            Vector3 handFingersUp = new Vector3(0.0f, -0.94f, 0.34f).normalized;
            Vector3 orthoRight = Vector3.Cross(handFingersUp, handKnucklesFwd).normalized;
            handFingersUp = Vector3.Cross(handKnucklesFwd, orthoRight).normalized;
            Quaternion gripRot = Quaternion.LookRotation(handKnucklesFwd, handFingersUp);

            var grip = new GameObject("KnifeGripTarget");
            grip.transform.SetParent(root.transform, false);
            grip.transform.localRotation = gripRot;
            grip.transform.localPosition = -(gripRot * HandRightPalmCenter);

            var hitPoint = new GameObject("BladeHitPoint");
            hitPoint.transform.SetParent(root.transform, false);
            hitPoint.transform.localPosition = new Vector3(0f, 0f, 0.223f);
            hitPoint.transform.localRotation = Quaternion.identity;

            GameObject saved = PrefabUtility.SaveAsPrefabAsset(root, KnifePrefabPath);
            PrefabUtility.SaveAsPrefabAsset(root, KnifeResourcesPrefabPath);
            UnityEngine.Object.DestroyImmediate(root);
            return saved;
        }

        private static void AttachWorldKnifeInHand(Transform handR, GameObject normalizedKnifePrefab)
        {
            if (handR == null || normalizedKnifePrefab == null) return;

            Transform oldWorld = handR.Find("CombatKnife_World");
            if (oldWorld != null) UnityEngine.Object.DestroyImmediate(oldWorld.gameObject);

            Transform existingSocket = handR.Find("KnifeGripSocket");
            if (existingSocket != null) UnityEngine.Object.DestroyImmediate(existingSocket.gameObject);

            // Mount KnifeGripSocket in the closed palm center, blade pointing forward/upward out thumb-index (+X/+Y) side of fist
            var socketGo = new GameObject("KnifeGripSocket");
            socketGo.transform.SetParent(handR, false);
            socketGo.transform.localPosition = HandRightPalmCenter;
            socketGo.transform.localRotation = Quaternion.LookRotation(
                new Vector3(0.95f, 0.30f, 0.0f).normalized,
                new Vector3(-0.30f, 0.95f, 0.0f).normalized);

            var inst = UnityEngine.Object.Instantiate(normalizedKnifePrefab, socketGo.transform);
            inst.name = "Knife_HeldInstance";
            inst.transform.localPosition = Vector3.zero;
            inst.transform.localRotation = Quaternion.identity;
            inst.transform.localScale = Vector3.one;

            // Remove KnifeGripTarget helper from world knife & enable shadow casting
            var gTarget = inst.transform.Find("KnifeGripTarget");
            if (gTarget != null) UnityEngine.Object.DestroyImmediate(gTarget.gameObject);

            foreach (var col in inst.GetComponentsInChildren<Collider>(true))
            {
                UnityEngine.Object.DestroyImmediate(col);
            }
            foreach (var mr in inst.GetComponentsInChildren<MeshRenderer>(true))
            {
                mr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.On;
            }

            // Curl Right Hand fingers (-55 to -75 deg) snugly around the knife handle
            foreach (var f in WorldRightHandFingerCurl)
            {
                Transform fb = FindDeepChild(handR, f.name);
                if (fb != null) fb.localRotation = Quaternion.Euler(f.euler);
            }

            socketGo.SetActive(true);
        }

        private static void ResetSkeletonHierarchyToRestBindPose(Transform targetRoot, GameObject fbxSource)
        {
            if (targetRoot == null || fbxSource == null) return;
            var sourceMap = new Dictionary<string, Transform>(System.StringComparer.OrdinalIgnoreCase);
            foreach (var tr in fbxSource.GetComponentsInChildren<Transform>(true))
            {
                if (!sourceMap.ContainsKey(tr.name)) sourceMap[tr.name] = tr;
            }

            foreach (var tr in targetRoot.GetComponentsInChildren<Transform>(true))
            {
                tr.localScale = Vector3.one;
                if (sourceMap.TryGetValue(tr.name, out Transform src) && tr.name != "root.x" && !tr.name.StartsWith("Knife"))
                {
                    // Restore exact bind-pose localPosition and localRotation on every skeleton bone
                    tr.localPosition = src.localPosition;
                    tr.localRotation = src.localRotation;
                }
            }
        }

        private static void WirePlayerPrefabs(GameObject knifePrefab)
        {
            var banditFbx = AssetDatabase.LoadAssetAtPath<GameObject>("Assets/Abandoned World/MilitaryMercenaryBandit/Meshes/MilitaryMercenaryBandit.fbx");
            Mesh defaultBodyMesh = null;
            if (banditFbx != null)
            {
                var fbxSmr = banditFbx.GetComponentInChildren<SkinnedMeshRenderer>(true);
                if (fbxSmr != null) defaultBodyMesh = fbxSmr.sharedMesh;
            }

            foreach (string path in PlayerPrefabPaths)
            {
                if (!File.Exists(path)) continue;
                GameObject root = PrefabUtility.LoadPrefabContents(path);
                if (root == null) continue;

                // 0. Reset ALL skeleton hierarchies under root (body, Bandit_Viewmodel, Viewmodel_BanditArms) back to clean bind/rest pose (scale=1)
                foreach (var tr in root.GetComponentsInChildren<Transform>(true))
                {
                    if (tr.name == "root.x")
                    {
                        ResetSkeletonHierarchyToRestBindPose(tr, banditFbx);
                    }
                    else if (tr.name == "Bandit_Viewmodel")
                    {
                        tr.gameObject.SetActive(false);
                    }
                }

                if (root.GetComponent<PlayerMeleeController>() == null)
                {
                    root.AddComponent<PlayerMeleeController>();
                }

                // 1. Mount 3rd-person KnifeGripSocket into RightHand bone (hand.r)
                Transform rightHand = FindDeepChild(root.transform, "hand.r");
                AttachWorldKnifeInHand(rightHand, knifePrefab);

                // 2. Clean FPS_ViewmodelRig & disable it at rest (Knife mode uses real intact character + Animator)
                Transform vmRig = FindDeepChild(root.transform, "FPS_ViewmodelRig");
                Transform vmKnife = null;
                if (vmRig != null)
                {
                    vmRig.localPosition = Vector3.zero;
                    vmRig.localRotation = Quaternion.identity;
                    Transform vmArms = vmRig.Find("Viewmodel_BanditArms");
                    if (vmArms != null)
                    {
                        ResetSkeletonHierarchyToRestBindPose(vmArms, banditFbx);
                    }
                    if (knifePrefab != null)
                    {
                        Transform existingVmKnife = vmRig.Find("Viewmodel_CombatKnife");
                        if (existingVmKnife != null) UnityEngine.Object.DestroyImmediate(existingVmKnife.gameObject);

                        var clone = UnityEngine.Object.Instantiate(knifePrefab, vmRig);
                        clone.name = "Viewmodel_CombatKnife";
                        clone.transform.localPosition = new Vector3(0.20f, -0.22f, 0.42f);
                        clone.transform.localRotation = Quaternion.Euler(15f, -20f, -10f);
                        clone.transform.localScale = Vector3.one;
                        clone.SetActive(false);
                        vmKnife = clone.transform;
                    }
                    vmRig.gameObject.SetActive(false);
                }

                foreach (var smr in root.GetComponentsInChildren<SkinnedMeshRenderer>(true))
                {
                    if (vmRig != null && smr.transform.IsChildOf(vmRig)) continue;
                    smr.enabled = true;
                    smr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.On;
                    if (defaultBodyMesh != null && !smr.name.Contains("Arms")) smr.sharedMesh = defaultBodyMesh;
                }

                var fps = root.GetComponent<FPSPerspectiveController>();
                if (fps != null)
                {
                    var so = new SerializedObject(fps);
                    Transform socket = rightHand != null ? rightHand.Find("KnifeGripSocket") : null;
                    if (socket != null) so.FindProperty("_worldKnife").objectReferenceValue = socket;
                    if (vmKnife != null) so.FindProperty("_viewmodelKnife").objectReferenceValue = vmKnife;
                    if (defaultBodyMesh != null) so.FindProperty("_defaultBodyMesh").objectReferenceValue = defaultBodyMesh;
                    so.ApplyModifiedPropertiesWithoutUndo();
                }

                PrefabUtility.SaveAsPrefabAsset(root, path);
                PrefabUtility.UnloadPrefabContents(root);
            }
        }

        private static void WireSceneObjects(Sprite knifeSprite, GameObject knifePrefab)
        {
            var scene = EditorSceneManager.GetActiveScene();
            if (!scene.IsValid() || scene.path != "Assets/Scenes/Level 0 - Test Environment.unity")
            {
                scene = EditorSceneManager.OpenScene("Assets/Scenes/Level 0 - Test Environment.unity", OpenSceneMode.Single);
            }

            var hud = UnityEngine.Object.FindAnyObjectByType<ScorchedHUDController>(FindObjectsInactive.Include);
            if (hud != null && knifeSprite != null)
            {
                var so = new SerializedObject(hud);
                so.FindProperty("_iconCombatKnifeSprite").objectReferenceValue = knifeSprite;
                so.ApplyModifiedPropertiesWithoutUndo();
                EditorUtility.SetDirty(hud);
            }

            // Wire any existing player instance in the scene
            var scenePlayers = UnityEngine.Object.FindObjectsByType<PlayerMovement>(FindObjectsInactive.Include);
            foreach (var pm in scenePlayers)
            {
                if (pm.GetComponent<PlayerMeleeController>() == null)
                {
                    pm.gameObject.AddComponent<PlayerMeleeController>();
                }
                Transform rightHand = FindDeepChild(pm.transform, "hand.r");
                AttachWorldKnifeInHand(rightHand, knifePrefab);

                var fps = pm.GetComponent<FPSPerspectiveController>();
                if (fps != null)
                {
                    fps.EnsureViewmodelRig();
                    EditorUtility.SetDirty(fps);
                }
            }

            EditorSceneManager.SaveScene(scene);
        }

        private static Transform FindDeepChild(Transform parent, string targetName)
        {
            if (parent == null) return null;
            if (parent.name == targetName) return parent;
            for (int i = 0; i < parent.childCount; i++)
            {
                var found = FindDeepChild(parent.GetChild(i), targetName);
                if (found != null) return found;
            }
            return null;
        }
    }
}
