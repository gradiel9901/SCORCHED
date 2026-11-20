using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;

namespace Scorched.EditorTools
{
    public static class ScorchedCustomParticleBuilder
    {
        [MenuItem("SCORCHED/VFX/Upgrade Supply Drop Custom Particle Materials")]
        public static string UpgradeSupplyDropMaterials()
        {
            Shader emberShader = Shader.Find("Scorched/VFX/CustomEmberParticle");
            if (emberShader == null)
                emberShader = AssetDatabase.LoadAssetAtPath<Shader>("Assets/Shaders/ScorchedCustomEmberParticle.shader");

            Shader smokeShader = Shader.Find("Scorched/VFX/CustomSmokeParticle");
            if (smokeShader == null)
                smokeShader = AssetDatabase.LoadAssetAtPath<Shader>("Assets/Shaders/ScorchedCustomSmokeParticle.shader");

            if (emberShader == null || smokeShader == null)
                return "MISSING_SHADERS";

            string[] emberPaths =
            {
                "Assets/Resources/VFX/M_SupplyDropEmbers.mat",
                "Assets/Materials/VFX/M_SupplyDropEmbers.mat"
            };
            foreach (string path in emberPaths)
            {
                var mat = AssetDatabase.LoadAssetAtPath<Material>(path);
                if (mat == null)
                {
                    mat = new Material(emberShader);
                    AssetDatabase.CreateAsset(mat, path);
                }
                else
                {
                    mat.shader = emberShader;
                }
                mat.SetColor("_Color", new Color(1.0f, 0.56f, 0.16f, 1.0f));
                mat.SetFloat("_CoreIntensity", 3.2f);
                mat.SetFloat("_FalloffPower", 2.8f);
                mat.SetFloat("_FlareStrength", 0.25f);
                EditorUtility.SetDirty(mat);
            }

            string[] smokePaths =
            {
                "Assets/Resources/VFX/M_SupplyDropSmoke.mat",
                "Assets/Materials/VFX/M_SupplyDropSmoke.mat"
            };
            foreach (string path in smokePaths)
            {
                var mat = AssetDatabase.LoadAssetAtPath<Material>(path);
                if (mat == null)
                {
                    mat = new Material(smokeShader);
                    AssetDatabase.CreateAsset(mat, path);
                }
                else
                {
                    mat.shader = smokeShader;
                }
                mat.SetColor("_Color", new Color(1.0f, 1.0f, 1.0f, 0.85f));
                mat.SetFloat("_Softness", 1.65f);
                mat.SetFloat("_NoiseScale", 3.6f);
                mat.SetFloat("_NoiseStrength", 0.42f);
                EditorUtility.SetDirty(mat);
            }

            EnsureShaderAlwaysIncluded(emberShader);
            EnsureShaderAlwaysIncluded(smokeShader);

            SetupEnemyHighlightOverlay();

            AssetDatabase.SaveAssets();
            AssetDatabase.Refresh();
            return "UPGRADED_SUPPLY_DROP_CUSTOM_PARTICLES";
        }

        [MenuItem("SCORCHED/VFX/Setup Valorant Enemy Red Overlay")]
        public static string SetupEnemyHighlightOverlay()
        {
            Shader overlayShader = Shader.Find("Scorched/VFX/EnemyHighlightOverlay");
            if (overlayShader == null)
                overlayShader = AssetDatabase.LoadAssetAtPath<Shader>("Assets/Shaders/ScorchedEnemyOverlay.shader");

            if (overlayShader == null)
                return "MISSING_ENEMY_OVERLAY_SHADER";

            string matPath = "Assets/Resources/VFX/M_EnemyHighlightOverlay.mat";
            var mat = AssetDatabase.LoadAssetAtPath<Material>(matPath);
            if (mat == null)
            {
                mat = new Material(overlayShader);
                AssetDatabase.CreateAsset(mat, matPath);
            }
            else
            {
                mat.shader = overlayShader;
            }
            mat.SetColor("_OverlayColor", new Color(1.6f, 0.14f, 0.12f, 1.0f));
            mat.SetFloat("_FresnelPower", 2.1f);
            mat.SetFloat("_RimIntensity", 1.85f);
            mat.SetFloat("_FillAlpha", 0.16f);
            mat.SetFloat("_PulseSpeed", 2.4f);
            mat.SetFloat("_NormalExpand", 0.003f);
            EditorUtility.SetDirty(mat);

            EnsureShaderAlwaysIncluded(overlayShader);

            string playerPrefabPath = "Assets/Prefabs/ScorchedPlayer.prefab";
            var prefabRoot = PrefabUtility.LoadPrefabContents(playerPrefabPath);
            if (prefabRoot != null)
            {
                if (prefabRoot.GetComponent<Scorched.Player.PlayerEnemyOverlayController>() == null)
                {
                    prefabRoot.AddComponent<Scorched.Player.PlayerEnemyOverlayController>();
                    PrefabUtility.SaveAsPrefabAsset(prefabRoot, playerPrefabPath);
                }
                PrefabUtility.UnloadPrefabContents(prefabRoot);
            }

            AssetDatabase.SaveAssets();
            return "ENEMY_OVERLAY_READY";
        }

        private static void EnsureShaderAlwaysIncluded(Shader shader)
        {
            if (shader == null) return;
            var graphicsAsset = AssetDatabase.LoadAssetAtPath<GraphicsSettings>("ProjectSettings/GraphicsSettings.asset");
            if (graphicsAsset == null) return;

            var so = new SerializedObject(graphicsAsset);
            var prop = so.FindProperty("m_AlwaysIncludedShaders");
            if (prop == null) return;

            for (int i = 0; i < prop.arraySize; i++)
            {
                if (prop.GetArrayElementAtIndex(i).objectReferenceValue == shader)
                    return;
            }

            int idx = prop.arraySize;
            prop.InsertArrayElementAtIndex(idx);
            prop.GetArrayElementAtIndex(idx).objectReferenceValue = shader;
            so.ApplyModifiedProperties();
        }
    }
}
