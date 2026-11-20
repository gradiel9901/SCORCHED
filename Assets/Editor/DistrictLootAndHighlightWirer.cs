#if UNITY_EDITOR
using System.Collections.Generic;
using System.IO;
using System.Text;
using Scorched.Inventory;
using Scorched.Survival;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.SceneManagement;

namespace Scorched.EditorTools
{
    public static class DistrictLootAndHighlightWirer
    {
        private const string ShaderName = "Scorched/LootHighlightOverlay";
        private const string MatPath = "Assets/Materials/M_LootHighlightOverlay.mat";
        private const string ResourcesMatPath = "Assets/Resources/M_LootHighlightOverlay.mat";
        private const string TargetScenePath = "Assets/Scenes/Level 0 - Test Environment.unity";
        private const string ScreenshotDir = "C:/Users/JM/.gemini/antigravity/brain/a36b9384-20ca-483a-b0fc-07b4e8403a64";

        private static readonly string[] ContainerPrefabPaths =
        {
            "Assets/Prefabs/Container/Inside_Chest.prefab",
            "Assets/Prefabs/Container/outside_Chest.prefab",
            "Assets/Prefabs/Container/Drop Supply Box.prefab"
        };

        [MenuItem("Tools/SCORCHED/Loot/Setup Highlight Material & Assign Container Districts")]
        public static void SetupAndWireScene()
        {
            var activeScene = SceneManager.GetActiveScene();
            if (activeScene.path != TargetScenePath)
            {
                EditorSceneManager.OpenScene(TargetScenePath, OpenSceneMode.Single);
                activeScene = SceneManager.GetActiveScene();
            }

            Material overlayMat = EnsureOverlayMaterialAndAlwaysIncludedShader();

            // Wire prefabs
            for (int i = 0; i < ContainerPrefabPaths.Length; i++)
            {
                string pPath = ContainerPrefabPaths[i];
                var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(pPath);
                if (prefab == null) continue;
                using (var scope = new PrefabUtility.EditPrefabContentsScope(pPath))
                {
                    var interactable = scope.prefabContentsRoot.GetComponent<LootContainerInteractable>();
                    if (interactable != null)
                    {
                        interactable.SetHighlightOverlayMaterial(overlayMat);
                        EditorUtility.SetDirty(interactable);
                    }
                }
            }

            // Assign districts in scene & wire highlight material
            int assigned = ContainerSpawnManager.AssignContainerDistricts();
            var containers = Object.FindObjectsByType<LootContainerInteractable>();

            var counts = new Dictionary<LootDistrictType, (int inside, int outside)>();
            foreach (LootDistrictType d in System.Enum.GetValues(typeof(LootDistrictType)))
                counts[d] = (0, 0);

            for (int i = 0; i < containers.Length; i++)
            {
                var c = containers[i];
                if (c == null) continue;
                c.SetHighlightOverlayMaterial(overlayMat);
                EditorUtility.SetDirty(c);

                var tuple = counts[c.DistrictType];
                if (c.ContainerType == LootContainerType.InsideChest) tuple.inside++;
                else if (c.ContainerType == LootContainerType.OutsideChest) tuple.outside++;
                counts[c.DistrictType] = tuple;
            }

            EditorSceneManager.MarkSceneDirty(activeScene);
            EditorSceneManager.SaveScene(activeScene);
            AssetDatabase.SaveAssets();

            var sb = new StringBuilder();
            sb.AppendLine($"[DistrictLootWirer] Assigned {assigned} containers across districts:");
            foreach (var kv in counts)
            {
                sb.AppendLine($"  {kv.Key}: Inside={kv.Value.inside}, Outside={kv.Value.outside}");
            }
            Debug.Log(sb.ToString());
        }

        private static Material EnsureOverlayMaterialAndAlwaysIncludedShader()
        {
            Shader shader = Shader.Find(ShaderName);
            if (shader == null)
            {
                Debug.LogError($"[DistrictLootWirer] Could not find shader '{ShaderName}'!");
                return null;
            }

            // Register in Always Included Shaders
            var graphicsSettings = AssetDatabase.LoadAssetAtPath<GraphicsSettings>("ProjectSettings/GraphicsSettings.asset");
            if (graphicsSettings != null)
            {
                var so = new SerializedObject(graphicsSettings);
                var prop = so.FindProperty("m_AlwaysIncludedShaders");
                if (prop != null && prop.isArray)
                {
                    bool already = false;
                    for (int i = 0; i < prop.arraySize; i++)
                    {
                        if (prop.GetArrayElementAtIndex(i).objectReferenceValue == shader)
                        {
                            already = true;
                            break;
                        }
                    }
                    if (!already)
                    {
                        int idx = prop.arraySize;
                        prop.InsertArrayElementAtIndex(idx);
                        prop.GetArrayElementAtIndex(idx).objectReferenceValue = shader;
                        so.ApplyModifiedProperties();
                    }
                }
            }

            EnsureDir("Assets/Materials");
            EnsureDir("Assets/Resources");

            Material mat = AssetDatabase.LoadAssetAtPath<Material>(MatPath);
            if (mat == null)
            {
                mat = new Material(shader);
                ConfigureOverlayMatDefaults(mat);
                AssetDatabase.CreateAsset(mat, MatPath);
            }
            else
            {
                mat.shader = shader;
                ConfigureOverlayMatDefaults(mat);
                EditorUtility.SetDirty(mat);
            }

            Material resMat = AssetDatabase.LoadAssetAtPath<Material>(ResourcesMatPath);
            if (resMat == null)
            {
                resMat = new Material(mat);
                AssetDatabase.CreateAsset(resMat, ResourcesMatPath);
            }
            else
            {
                EditorUtility.CopySerialized(mat, resMat);
                EditorUtility.SetDirty(resMat);
            }

            AssetDatabase.SaveAssets();
            return mat;
        }

        private static void ConfigureOverlayMatDefaults(Material mat)
        {
            mat.SetColor("_HighlightColor", new Color(1.0f, 0.72f, 0.18f, 1.0f));
            mat.SetFloat("_FresnelPower", 1.85f);
            mat.SetFloat("_FresnelIntensity", 1.75f);
            mat.SetFloat("_FillOpacity", 0.09f);
            mat.SetFloat("_PulseSpeed", 2.6f);
            mat.SetFloat("_ExtrudeAmount", 0.0035f);
        }

        private static void EnsureDir(string assetDir)
        {
            if (!AssetDatabase.IsValidFolder(assetDir))
            {
                string parent = Path.GetDirectoryName(assetDir).Replace('\\', '/');
                string name = Path.GetFileName(assetDir);
                AssetDatabase.CreateFolder(parent, name);
            }
        }

        [MenuItem("Tools/SCORCHED/QA/Verify District Loot, Phase Lock & Highlight Layer")]
        public static void VerifyAll()
        {
            SetupAndWireScene();

            var sb = new StringBuilder();
            sb.AppendLine("=== QA VERIFICATION: DISTRICT LOOT, PHASE LOCK & HIGHLIGHT LAYER ===");

            // 1. Verify Phase-Locked Grade Distribution
            int earlyPoor = 0;
            for (int i = 0; i < 100; i++) if (ContainerSpawnManager.RollPhaseLockedGrade(30f) == ItemGrade.Poor) earlyPoor++;

            int midPoor = 0, midGood = 0, midGreat = 0;
            for (int i = 0; i < 200; i++)
            {
                var g = ContainerSpawnManager.RollPhaseLockedGrade(180f);
                if (g == ItemGrade.Poor) midPoor++;
                else if (g == ItemGrade.Good) midGood++;
                else midGreat++;
            }

            int latePoor = 0, lateGood = 0, lateGreat = 0;
            for (int i = 0; i < 200; i++)
            {
                var g = ContainerSpawnManager.RollPhaseLockedGrade(320f);
                if (g == ItemGrade.Poor) latePoor++;
                else if (g == ItemGrade.Good) lateGood++;
                else lateGreat++;
            }

            sb.AppendLine($"[1] Phase-Lock Early (30s, n=100): Poor={earlyPoor}% (Expected 100%)");
            sb.AppendLine($"[1] Phase-Lock Mid (180s, n=200): Poor={midPoor}, Good={midGood}, Great={midGreat} (Expected ~100/100/0)");
            sb.AppendLine($"[1] Phase-Lock Late (320s, n=200): Poor={latePoor}, Good={lateGood}, Great={lateGreat} (Expected ~20/80/100)");

            // 2. Verify Multi-Material Highlight Layer on Scene Containers
            var containers = Object.FindObjectsByType<LootContainerInteractable>();
            int highlightApplied = 0;
            int highlightRemovedOnOpen = 0;
            LootContainerInteractable sampleChest = null;

            for (int i = 0; i < containers.Length; i++)
            {
                var c = containers[i];
                if (c == null || c.ContainerType == LootContainerType.DeathBag) continue;

                // Force Start/ApplyVisualState check via reflection or SendMessage
                c.SendMessage("ApplyVisualState", SendMessageOptions.DontRequireReceiver);

                var mr = c.GetComponentInChildren<MeshRenderer>();
                if (mr != null && mr.sharedMaterials.Length >= 2)
                {
                    var lastMat = mr.sharedMaterials[mr.sharedMaterials.Length - 1];
                    if (lastMat != null && lastMat.name.Contains("LootHighlightOverlay"))
                    {
                        highlightApplied++;
                        if (sampleChest == null && c.ContainerType == LootContainerType.OutsideChest)
                            sampleChest = c;
                    }
                }
            }

            if (sampleChest != null)
            {
                // Capture unopened screenshot
                CaptureChestShot(sampleChest, "loot_highlight_unopened.png");

                // Simulate opening/emptying
                sampleChest.SendMessage("MarkContainerEmptyAuthoritative", SendMessageOptions.DontRequireReceiver);
                var mr = sampleChest.GetComponentInChildren<MeshRenderer>();
                bool stillHasOverlay = false;
                if (mr != null)
                {
                    foreach (var m in mr.sharedMaterials)
                        if (m != null && m.name.Contains("LootHighlightOverlay")) stillHasOverlay = true;
                }
                if (!stillHasOverlay) highlightRemovedOnOpen = 1;

                CaptureChestShot(sampleChest, "loot_highlight_opened.png");

                // Restore unopened state
                var field = typeof(LootContainerInteractable).GetField("_localOpened", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance);
                field?.SetValue(sampleChest, false);
                sampleChest.SendMessage("ApplyVisualState", SendMessageOptions.DontRequireReceiver);
            }

            sb.AppendLine($"[2] Multi-Material Highlight Applied (Unopened): {highlightApplied}/{containers.Length}");
            sb.AppendLine($"[2] Multi-Material Highlight Removed (Opened): {(highlightRemovedOnOpen == 1 ? "PASS" : "FAIL")}");

            // 3. Verify Smart Anti-Duplicate Gun Part Protection in Administrative District
            var dummyPlayerGo = new GameObject("QA_DummyPlayer");
            var dummyInv = dummyPlayerGo.AddComponent<Scorched.Inventory.PlayerInventoryController>();
            var uniqueParts = new HashSet<ItemId>();

            var adminChests = new List<LootContainerInteractable>();
            foreach (var c in containers)
                if (c.DistrictType == LootDistrictType.Administrative) adminChests.Add(c);

            for (int i = 0; i < Mathf.Min(4, adminChests.Count); i++)
            {
                var c = adminChests[i];
                var rollMethod = typeof(LootContainerInteractable).GetMethod("RollLootTable", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static);
                var rolled = (List<(ItemId id, int count)>)rollMethod.Invoke(null, new object[] { c.ContainerType, c.DistrictType, dummyInv });
                foreach (var item in rolled)
                {
                    if (item.id == ItemId.AK47_Receiver || item.id == ItemId.AK47_Barrel || item.id == ItemId.AK47_Stock || item.id == ItemId.AK47_Bolt)
                    {
                        uniqueParts.Add(item.id);
                        dummyInv.Grid.TryAddItem(item.id, item.count);
                    }
                }
            }
            Object.DestroyImmediate(dummyPlayerGo);

            sb.AppendLine($"[3] Admin District 4-Chest Anti-Duplicate Gun Parts: {uniqueParts.Count}/4 unique parts guaranteed ({(uniqueParts.Count == 4 ? "PASS" : "FAIL")})");

            // 4. Verify Strict District Loot Tables (Water, Food, Storage)
            bool waterOnly = VerifyDistrictCategory(containers, LootDistrictType.WaterManufacturing, ItemCategory.Water);
            bool foodOnly = VerifyDistrictCategory(containers, LootDistrictType.FoodManufacturing, ItemCategory.Food);
            bool bandageOnly = VerifyDistrictCategory(containers, LootDistrictType.Storage, ItemCategory.Bandage);
            sb.AppendLine($"[4] Water District Strictly Water: {(waterOnly ? "PASS" : "FAIL")}");
            sb.AppendLine($"[4] Food District Strictly Food: {(foodOnly ? "PASS" : "FAIL")}");
            sb.AppendLine($"[4] Storage District Strictly Bandage: {(bandageOnly ? "PASS" : "FAIL")}");

            Debug.Log(sb.ToString());
        }

        private static bool VerifyDistrictCategory(LootContainerInteractable[] containers, LootDistrictType targetDistrict, ItemCategory expectedCategory)
        {
            LootContainerInteractable target = null;
            foreach (var c in containers)
                if (c != null && c.DistrictType == targetDistrict) { target = c; break; }
            if (target == null) return false;

            var rollMethod = typeof(LootContainerInteractable).GetMethod("RollLootTable", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static);
            for (int trial = 0; trial < 20; trial++)
            {
                var rolled = (List<(ItemId id, int count)>)rollMethod.Invoke(null, new object[] { target.ContainerType, target.DistrictType, null });
                if (rolled.Count == 0) return false;
                foreach (var entry in rolled)
                {
                    bool matches = expectedCategory switch
                    {
                        ItemCategory.Water => entry.id == ItemId.Water_Poor || entry.id == ItemId.Water_Good || entry.id == ItemId.Water_Great,
                        ItemCategory.Food => entry.id == ItemId.Food_Poor || entry.id == ItemId.Food_Good || entry.id == ItemId.Food_Great,
                        ItemCategory.Bandage => entry.id == ItemId.Bandage_Poor || entry.id == ItemId.Bandage_Good || entry.id == ItemId.Bandage_Great,
                        _ => false
                    };
                    if (!matches) return false;
                }
            }
            return true;
        }

        private static void CaptureChestShot(LootContainerInteractable chest, string fileName)
        {
            var camGo = new GameObject("QA_Chest_Cam");
            var cam = camGo.AddComponent<Camera>();
            cam.clearFlags = CameraClearFlags.Skybox;
            cam.fieldOfView = 55f;
            var urp = camGo.AddComponent<UnityEngine.Rendering.Universal.UniversalAdditionalCameraData>();
            urp.renderPostProcessing = true;

            Vector3 targetPos = chest.transform.position + Vector3.up * 0.5f;
            cam.transform.position = targetPos + new Vector3(1.8f, 1.3f, -2.0f);
            cam.transform.LookAt(targetPos);

            RenderTexture rt = new RenderTexture(1280, 720, 24, RenderTextureFormat.ARGB32);
            cam.targetTexture = rt;
            cam.Render();
            cam.targetTexture = null;

            RenderTexture.active = rt;
            Texture2D tex = new Texture2D(1280, 720, TextureFormat.RGB24, false);
            tex.ReadPixels(new Rect(0, 0, 1280, 720), 0, 0);
            tex.Apply();
            RenderTexture.active = null;
            Object.DestroyImmediate(rt);

            File.WriteAllBytes(Path.Combine(ScreenshotDir, fileName), tex.EncodeToPNG());
            Object.DestroyImmediate(tex);
            Object.DestroyImmediate(camGo);
        }
    }
}
#endif

