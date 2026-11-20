#if UNITY_EDITOR
using System.Linq;
using System.Text;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

namespace Scorched.EditorTools
{
    public static class ScorchedLobbyInspector
    {
        public static string InspectPlayerPrefab()
        {
            var go = AssetDatabase.LoadAssetAtPath<GameObject>("Assets/Prefabs/ScorchedNetworkManager_Shared.prefab");
            var nm = go.GetComponent<Unity.Netcode.NetworkManager>();
            var pp = nm.NetworkConfig.PlayerPrefab;
            var sb = new StringBuilder();
            sb.AppendLine(AssetDatabase.GetAssetPath(pp));
            foreach (var r in pp.GetComponentsInChildren<Renderer>(true))
            {
                sb.AppendLine($"{r.GetType().Name} '{r.name}' active={r.gameObject.activeInHierarchy} layer={LayerMask.LayerToName(r.gameObject.layer)} shadowsOnly={r.shadowCastingMode} path={AnimationUtility.CalculateTransformPath(r.transform, pp.transform)} mats={string.Join(",", r.sharedMaterials.Where(m => m).Select(m => m.name + "[" + m.shader.name + "]"))}");
            }
            foreach (var a in pp.GetComponentsInChildren<Animator>(true))
            {
                sb.AppendLine($"ANIM '{a.name}' ctrl={(a.runtimeAnimatorController ? AssetDatabase.GetAssetPath(a.runtimeAnimatorController) : "none")} avatar={(a.avatar ? a.avatar.name + " human=" + a.avatar.isHuman : "none")} path={AnimationUtility.CalculateTransformPath(a.transform, pp.transform)}");
            }
            return sb.ToString();
        }

        public static string InspectMainMenuScene()
        {
            var sb = new StringBuilder();
            var scene = EditorSceneManager.GetActiveScene();
            sb.AppendLine(scene.path);
            foreach (var root in scene.GetRootGameObjects())
            {
                sb.AppendLine($"ROOT {root.name} children={root.transform.childCount}");
                foreach (Transform c in root.transform) sb.AppendLine($"   - {c.name} pos={c.position}");
            }
            foreach (var ps in Object.FindObjectsByType<ParticleSystemRenderer>(FindObjectsInactive.Include))
            {
                var m = ps.sharedMaterial;
                sb.AppendLine($"PSR {ps.name} mat={(m ? m.name + "[" + m.shader.name + "] supported=" + m.shader.isSupported : "NULL")}");
            }
            return sb.ToString();
        }

        public static string FindAssets(string filter)
        {
            var sb = new StringBuilder();
            foreach (var g in AssetDatabase.FindAssets(filter).Take(60))
            {
                sb.AppendLine(AssetDatabase.GUIDToAssetPath(g));
            }
            return sb.ToString();
        }
    }
}
#endif
