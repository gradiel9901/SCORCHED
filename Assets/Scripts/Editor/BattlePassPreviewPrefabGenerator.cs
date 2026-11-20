using UnityEditor;
using UnityEngine;
using System.IO;

namespace Scorched.Editor
{
    /// <summary>
    /// Generates a lightweight, Standalone-safe 3D character preview prefab in Resources/Cosmetics/
    /// for the Battle Pass cosmetic viewer, stripping gameplay/network/physics components.
    /// </summary>
    public static class BattlePassPreviewPrefabGenerator
    {
        private const string SourceBanditPrefabPath =
            "Assets/Prefabs/Asset Store/Player/Abandoned World/MilitaryMercenaryBandit/Prefabs/MilitaryMercenaryBandit_1.prefab";
        private const string PlayerControllerPath = "Assets/Animations/Player/01_Player.controller";
        private const string OutputPrefabPath = "Assets/Resources/Cosmetics/BattlePassCharacterPreview.prefab";

        [MenuItem("Tools/SCORCHED/Cosmetics/Generate BattlePass Character Preview Prefab")]
        public static void GeneratePreviewPrefabMenu()
        {
            bool ok = EnsurePreviewPrefab();
            Debug.Log($"[BattlePassPreviewPrefabGenerator] EnsurePreviewPrefab={ok}");
        }

        public static bool EnsurePreviewPrefab()
        {
            GameObject sourcePrefab = AssetDatabase.LoadAssetAtPath<GameObject>(SourceBanditPrefabPath);
            if (sourcePrefab == null)
            {
                Debug.LogError($"[BattlePassPreviewPrefabGenerator] Missing source prefab at {SourceBanditPrefabPath}");
                return false;
            }

            string outDir = Path.GetDirectoryName(OutputPrefabPath);
            if (!string.IsNullOrEmpty(outDir) && !Directory.Exists(outDir))
            {
                Directory.CreateDirectory(outDir);
            }

            GameObject instance = Object.Instantiate(sourcePrefab);
            instance.name = "BattlePassCharacterPreview";
            instance.transform.position = Vector3.zero;
            instance.transform.rotation = Quaternion.identity;
            instance.transform.localScale = Vector3.one;

            // Strip any non-visual gameplay/physics/audio/network components so preview is 100% isolated.
            var components = instance.GetComponentsInChildren<Component>(true);
            for (int i = components.Length - 1; i >= 0; i--)
            {
                Component c = components[i];
                if (c == null) continue;
                if (c is Transform || c is Animator || c is Renderer || c is MeshFilter) continue;
                Object.DestroyImmediate(c);
            }

            Animator anim = instance.GetComponentInChildren<Animator>(true);
            if (anim != null)
            {
                RuntimeAnimatorController ctrl = AssetDatabase.LoadAssetAtPath<RuntimeAnimatorController>(PlayerControllerPath);
                if (ctrl != null)
                {
                    anim.runtimeAnimatorController = ctrl;
                }
                anim.applyRootMotion = false;
                anim.cullingMode = AnimatorCullingMode.AlwaysAnimate;
            }

            PrefabUtility.SaveAsPrefabAsset(instance, OutputPrefabPath, out bool success);
            Object.DestroyImmediate(instance);
            AssetDatabase.SaveAssets();
            AssetDatabase.Refresh();
            return success;
        }
    }
}
