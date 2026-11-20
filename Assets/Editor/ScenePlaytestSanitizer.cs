#if UNITY_EDITOR
using System.Collections.Generic;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace Scorched.Editor
{
    public static class ScenePlaytestSanitizer
    {
        [MenuItem("Tools/SCORCHED/QA/Sanitize Scene for Playtesting")]
        public static void SanitizeScene()
        {
            if (EditorApplication.isPlaying)
            {
                Debug.LogWarning("[SceneSanitizer] Exit Play Mode first.");
                return;
            }

            Scene scene = EditorSceneManager.GetActiveScene();
            if (!scene.IsValid() || scene.path != "Assets/Scenes/Level 0 - Test Environment.unity")
            {
                scene = EditorSceneManager.OpenScene("Assets/Scenes/Level 0 - Test Environment.unity", OpenSceneMode.Single);
            }

            int removedRunners = 0;
            int missingScriptsRemoved = 0;

            var allObjects = Object.FindObjectsByType<GameObject>(FindObjectsInactive.Include);
            var toDestroy = new List<GameObject>();
            for (int i = 0; i < allObjects.Length; i++)
            {
                GameObject go = allObjects[i];
                if (go == null) continue;

                if (go.name.StartsWith("QARunner_") || go.name == "QA_TempCamera" || go.name == "TestInteriorLootCrate")
                {
                    toDestroy.Add(go);
                    continue;
                }

                int missingCount = GameObjectUtility.GetMonoBehavioursWithMissingScriptCount(go);
                if (missingCount > 0)
                {
                    int removed = GameObjectUtility.RemoveMonoBehavioursWithMissingScript(go);
                    missingScriptsRemoved += removed;
                    Debug.Log($"[SceneSanitizer] Removed {removed} missing script(s) from '{go.name}'.");
                    EditorUtility.SetDirty(go);
                }
            }

            foreach (var go in toDestroy)
            {
                if (go != null)
                {
                    Debug.Log($"[SceneSanitizer] Destroyed leftover QA object '{go.name}'.");
                    Object.DestroyImmediate(go);
                    removedRunners++;
                }
            }

            // Clear any armed QA session flags so manual Play never runs automated QA
            SessionState.SetBool("Scorched_RunExtractionQA", false);
            SessionState.SetBool("Scorched_RunShelterAndAshQA", false);

            // Also fix duplicate LODGroup renderer ownership on P_en_Background_01_05 if present
            int lodFixes = FixDuplicateLodGroupRenderers();

            // Sync FactionManager pad opening cadence in scene (30s Safe Window first pad -> 60s one-by-one)
            var fm = Object.FindAnyObjectByType<Scorched.Combat.FactionManager>(FindObjectsInactive.Include);
            if (fm != null)
            {
                var so = new SerializedObject(fm);
                var concurrentProp = so.FindProperty("_targetConcurrentOpenPads");
                var initialProp = so.FindProperty("_initialPadOpenDelay");
                var intervalProp = so.FindProperty("_padOpenInterval");
                if (concurrentProp != null) concurrentProp.intValue = 5;
                if (initialProp != null) initialProp.floatValue = 30.0f;
                if (intervalProp != null) intervalProp.floatValue = 60.0f;
                so.ApplyModifiedPropertiesWithoutUndo();
                EditorUtility.SetDirty(fm);
            }

            EditorSceneManager.MarkSceneDirty(scene);
            EditorSceneManager.SaveOpenScenes();
            Debug.Log($"[SceneSanitizer] Clean! RemovedQARunners={removedRunners}, MissingScriptsRemoved={missingScriptsRemoved}, DuplicateLODFixed={lodFixes}");
        }

        private static int FixDuplicateLodGroupRenderers()
        {
            int fixes = 0;
            var ownerMap = new Dictionary<Renderer, LODGroup>();
            var lodGroups = Object.FindObjectsByType<LODGroup>(FindObjectsInactive.Include);

            foreach (var group in lodGroups)
            {
                if (group == null) continue;
                LOD[] lods = group.GetLODs();
                bool groupModified = false;

                for (int l = 0; l < lods.Length; l++)
                {
                    var valid = new List<Renderer>();
                    var renderers = lods[l].renderers;
                    if (renderers == null) continue;

                    for (int r = 0; r < renderers.Length; r++)
                    {
                        Renderer rend = renderers[r];
                        if (rend == null)
                        {
                            groupModified = true;
                            continue;
                        }

                        // Only keep renderers that actually belong to this LODGroup's own hierarchy
                        if (!rend.transform.IsChildOf(group.transform))
                        {
                            groupModified = true;
                            fixes++;
                            continue;
                        }

                        if (ownerMap.TryGetValue(rend, out var existing) && existing != group)
                        {
                            // Keep whichever LODGroup is the closest ancestor of the renderer
                            if (group.transform.IsChildOf(existing.transform))
                            {
                                RemoveRendererFromGroup(existing, rend);
                                ownerMap[rend] = group;
                                valid.Add(rend);
                            }
                            else
                            {
                                groupModified = true;
                                fixes++;
                                continue;
                            }
                        }
                        else
                        {
                            ownerMap[rend] = group;
                            valid.Add(rend);
                        }
                    }

                    if (groupModified)
                    {
                        lods[l].renderers = valid.ToArray();
                    }
                }

                if (groupModified)
                {
                    group.SetLODs(lods);
                    EditorUtility.SetDirty(group);
                }
            }

            return fixes;
        }

        private static void RemoveRendererFromGroup(LODGroup group, Renderer target)
        {
            LOD[] lods = group.GetLODs();
            bool changed = false;
            for (int l = 0; l < lods.Length; l++)
            {
                var list = new List<Renderer>(lods[l].renderers ?? System.Array.Empty<Renderer>());
                if (list.RemoveAll(r => r == target || r == null) > 0)
                {
                    lods[l].renderers = list.ToArray();
                    changed = true;
                }
            }
            if (changed)
            {
                group.SetLODs(lods);
                EditorUtility.SetDirty(group);
            }
        }
    }
}
#endif
