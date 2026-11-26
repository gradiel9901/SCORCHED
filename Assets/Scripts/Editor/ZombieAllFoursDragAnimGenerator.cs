#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using UnityEditor;
using UnityEditor.Animations;
using UnityEngine;
using Scorched.Survival;

namespace Scorched.EditorTools
{
    /// <summary>
    /// Generates Mixamo-rig-accurate AnimationClips for the PVE Under-Table All-Fours Crawl & Drag-Out sequence:
    /// - Assets/Animations/Zombies/Zombie CrawlAllFours.anim (0.56s looping feral quadruped sprint)
    /// - Assets/Animations/Zombies/Zombie DragOut.anim (1.15s low feral lunge + backward pull dragging player out)
    /// Also builds Assets/Resources/Prefabs/PVE/HideableTable.prefab and registers both states in Zombie.controller.
    /// </summary>
    public static class ZombieAllFoursDragAnimGenerator
    {
        private const string ZombiePrefabPath = "Assets/Prefabs/Zombie/Zombie.prefab";
        private const string ZombieControllerPath = "Assets/Animations/Zombies/Zombie.controller";
        private const string ZombieGrabFbxPath = "Assets/Animations/Zombies/Zombie Grab.fbx";
        private const string CrawlClipPath = "Assets/Animations/Zombies/Zombie CrawlAllFours.anim";
        private const string DragOutClipPath = "Assets/Animations/Zombies/Zombie DragOut.anim";
        private const string TablePrefabDir = "Assets/Resources/Prefabs/PVE";
        private const string TablePrefabPath = "Assets/Resources/Prefabs/PVE/HideableTable.prefab";

        public const string CrawlStateName = "Zombie CrawlAllFours";
        public const string DragOutStateName = "Zombie DragOut";

        private const float SampleRate = 60f;
        private const float CrawlDuration = 0.56f;
        private const float DragOutDuration = 1.15f;

        [MenuItem("Tools/SCORCHED/Generate Zombie All-Fours + Drag-Out Anims & Hideable Table Prefab")]
        public static void GenerateAllMenu()
        {
            Debug.Log(GenerateAll());
        }

        public static string GenerateAll()
        {
            string tableMsg = BuildHideableTablePrefab();
            string animMsg = GenerateAndWireAnimations();
            AssetDatabase.SaveAssets();
            AssetDatabase.Refresh();
            return $"{tableMsg} | {animMsg}";
        }

        public static string BuildHideableTablePrefab()
        {
            if (!AssetDatabase.IsValidFolder("Assets/Resources/Prefabs"))
            {
                AssetDatabase.CreateFolder("Assets/Resources", "Prefabs");
            }
            if (!AssetDatabase.IsValidFolder(TablePrefabDir))
            {
                AssetDatabase.CreateFolder("Assets/Resources/Prefabs", "PVE");
            }

            GameObject temp = PveHideableTable.CreateHideableTableObject("HideableTable", Vector3.zero, Quaternion.identity);
            try
            {
                // Persist shared materials as sub-assets or asset files so prefab never loses materials in standalone builds
                string matDir = "Assets/Materials/PVE";
                if (!AssetDatabase.IsValidFolder(matDir))
                {
                    AssetDatabase.CreateFolder("Assets/Materials", "PVE");
                }
                var savedMats = new Dictionary<string, Material>();
                foreach (var mr in temp.GetComponentsInChildren<MeshRenderer>(true))
                {
                    if (mr.sharedMaterial == null) continue;
                    string matName = mr.sharedMaterial.name;
                    if (!savedMats.TryGetValue(matName, out Material persisted))
                    {
                        string matPath = $"{matDir}/{matName}.mat";
                        persisted = AssetDatabase.LoadAssetAtPath<Material>(matPath);
                        if (persisted == null)
                        {
                            persisted = new Material(mr.sharedMaterial);
                            AssetDatabase.CreateAsset(persisted, matPath);
                        }
                        savedMats[matName] = persisted;
                    }
                    mr.sharedMaterial = persisted;
                }

                PrefabUtility.SaveAsPrefabAsset(temp, TablePrefabPath);
                return $"Built '{TablePrefabPath}'";
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(temp);
            }
        }

        public static string GenerateAndWireAnimations()
        {
            GameObject prefab = AssetDatabase.LoadAssetAtPath<GameObject>(ZombiePrefabPath);
            if (prefab == null) return $"ERR: Missing prefab '{ZombiePrefabPath}'.";

            GameObject inst = UnityEngine.Object.Instantiate(prefab, Vector3.zero, Quaternion.identity);
            try
            {
                AnimationClip grabBase = LoadFirstClip(ZombieGrabFbxPath);
                if (grabBase != null) grabBase.SampleAnimation(inst, grabBase.length * 0.5f);

                Transform hips = inst.transform.Find("mixamorig5:Hips");
                Transform spine = inst.transform.Find("mixamorig5:Hips/mixamorig5:Spine");
                Transform spine1 = inst.transform.Find("mixamorig5:Hips/mixamorig5:Spine/mixamorig5:Spine1");
                Transform spine2 = inst.transform.Find("mixamorig5:Hips/mixamorig5:Spine/mixamorig5:Spine1/mixamorig5:Spine2");
                Transform neck = inst.transform.Find("mixamorig5:Hips/mixamorig5:Spine/mixamorig5:Spine1/mixamorig5:Spine2/mixamorig5:Neck");
                Transform head = inst.transform.Find("mixamorig5:Hips/mixamorig5:Spine/mixamorig5:Spine1/mixamorig5:Spine2/mixamorig5:Neck/mixamorig5:Head");

                Transform lArm = inst.transform.Find("mixamorig5:Hips/mixamorig5:Spine/mixamorig5:Spine1/mixamorig5:Spine2/mixamorig5:LeftShoulder/mixamorig5:LeftArm");
                Transform lFore = lArm?.Find("mixamorig5:LeftForeArm");
                Transform rArm = inst.transform.Find("mixamorig5:Hips/mixamorig5:Spine/mixamorig5:Spine1/mixamorig5:Spine2/mixamorig5:RightShoulder/mixamorig5:RightArm");
                Transform rFore = rArm?.Find("mixamorig5:RightForeArm");

                Transform lUpLeg = inst.transform.Find("mixamorig5:Hips/mixamorig5:LeftUpLeg");
                Transform lLeg = lUpLeg?.Find("mixamorig5:LeftLeg");
                Transform rUpLeg = inst.transform.Find("mixamorig5:Hips/mixamorig5:RightUpLeg");
                Transform rLeg = rUpLeg?.Find("mixamorig5:RightLeg");

                if (hips == null || spine == null || lArm == null || rArm == null || lUpLeg == null || rUpLeg == null)
                {
                    return "ERR: Zombie Mixamo rig bones not found.";
                }

                var allBones = new List<Transform>();
                var baseRots = new Dictionary<Transform, Quaternion>();
                foreach (Transform tr in inst.GetComponentsInChildren<Transform>(true))
                {
                    if (tr.name.StartsWith("mixamorig5:", StringComparison.Ordinal))
                    {
                        allBones.Add(tr);
                        baseRots[tr] = tr.localRotation;
                    }
                }
                Vector3 baseHipsLocalPos = hips.localPosition;

                // 1. Bake Zombie CrawlAllFours.anim (0.56s looping feral quadruped sprint under tables)
                var crawlCurves = new Dictionary<string, AnimationCurve>();
                int crawlSteps = Mathf.RoundToInt(CrawlDuration * SampleRate);
                for (int i = 0; i <= crawlSteps; i++)
                {
                    float t = (float)i / crawlSteps * CrawlDuration;
                    float ph = ((float)i / crawlSteps) * Mathf.PI * 2f;
                    ResetPose(allBones, baseRots, hips, baseHipsLocalPos);

                    // Drop hips low to the floor (~0.42m high so zombie easily fits under 1.0m tabletop) & pitch torso horizontal
                    float bob = Mathf.Sin(ph * 2f) * 0.045f;
                    float sway = Mathf.Sin(ph) * 0.06f;
                    hips.localPosition = new Vector3(baseHipsLocalPos.x + sway, 0.43f + bob, baseHipsLocalPos.z);
                    hips.localRotation = baseRots[hips] * Quaternion.Euler(74f + Mathf.Cos(ph * 2f) * 4f, Mathf.Sin(ph) * 8f, 0f);

                    if (spine != null) spine.localRotation = baseRots[spine] * Quaternion.Euler(6f, -Mathf.Sin(ph) * 10f, 0f);
                    if (spine1 != null) spine1.localRotation = baseRots[spine1] * Quaternion.Euler(4f, -Mathf.Sin(ph) * 8f, 0f);
                    if (spine2 != null) spine2.localRotation = baseRots[spine2] * Quaternion.Euler(-8f, Mathf.Sin(ph) * 6f, 0f);

                    // Crane head upward so zombie stares forward menacingly under the table
                    if (neck != null) neck.localRotation = baseRots[neck] * Quaternion.Euler(-38f, 0f, 0f);
                    if (head != null) head.localRotation = baseRots[head] * Quaternion.Euler(-26f + Mathf.Sin(ph * 2f) * 4f, Mathf.Sin(ph) * 8f, 0f);

                    // Rapid alternating quadruped arm scamper (reaching forward & clawing floor)
                    float lArmSwing = Mathf.Cos(ph);
                    float rArmSwing = -Mathf.Cos(ph);
                    lArm.localRotation = baseRots[lArm] * Quaternion.Euler(-78f + lArmSwing * 38f, 10f, -14f);
                    if (lFore != null) lFore.localRotation = baseRots[lFore] * Quaternion.Euler(0f, 0f, -24f - Mathf.Max(0f, -lArmSwing) * 28f);

                    rArm.localRotation = baseRots[rArm] * Quaternion.Euler(-78f + rArmSwing * 38f, -10f, 14f);
                    if (rFore != null) rFore.localRotation = baseRots[rFore] * Quaternion.Euler(0f, 0f, 24f + Mathf.Max(0f, -rArmSwing) * 28f);

                    // Quadruped hind legs driving hard underneath
                    float lLegDrive = -Mathf.Cos(ph);
                    float rLegDrive = Mathf.Cos(ph);
                    lUpLeg.localRotation = baseRots[lUpLeg] * Quaternion.Euler(-58f + lLegDrive * 36f, 0f, -8f);
                    if (lLeg != null) lLeg.localRotation = baseRots[lLeg] * Quaternion.Euler(82f - lLegDrive * 24f, 0f, 0f);

                    rUpLeg.localRotation = baseRots[rUpLeg] * Quaternion.Euler(-58f + rLegDrive * 36f, 0f, 8f);
                    if (rLeg != null) rLeg.localRotation = baseRots[rLeg] * Quaternion.Euler(82f - rLegDrive * 24f, 0f, 0f);

                    RecordAllBones(inst.transform, hips, allBones, t, crawlCurves);
                }
                AnimationClip crawlClip = WriteClipCleanly(CrawlClipPath, crawlCurves, loopTime: true);

                // 2. Bake Zombie DragOut.anim (1.15s: low lunge grab -> violent two-handed backward heave pulling victim out)
                var dragCurves = new Dictionary<string, AnimationCurve>();
                int dragSteps = Mathf.RoundToInt(DragOutDuration * SampleRate);
                for (int i = 0; i <= dragSteps; i++)
                {
                    float u = (float)i / dragSteps;
                    float t = u * DragOutDuration;
                    ResetPose(allBones, baseRots, hips, baseHipsLocalPos);

                    // 0..0.30: lunge low & latch onto ankles/legs; 0.30..1.0: violent heave backward on low haunches
                    float pullPhase = Mathf.SmoothStep(0f, 1f, Mathf.Clamp01((u - 0.28f) / 0.62f));
                    float heaveShake = Mathf.Sin(u * Mathf.PI * 10f) * (1f - Mathf.Abs(u - 0.6f)) * 4f;

                    float hipY = Mathf.Lerp(0.45f, 0.62f, pullPhase);
                    float hipPitch = Mathf.Lerp(70f, 32f, pullPhase);
                    hips.localPosition = new Vector3(baseHipsLocalPos.x, hipY, baseHipsLocalPos.z);
                    hips.localRotation = baseRots[hips] * Quaternion.Euler(hipPitch, heaveShake, 0f);

                    if (spine != null) spine.localRotation = baseRots[spine] * Quaternion.Euler(Mathf.Lerp(10f, -14f, pullPhase), 0f, 0f);
                    if (spine2 != null) spine2.localRotation = baseRots[spine2] * Quaternion.Euler(Mathf.Lerp(-6f, -16f, pullPhase), heaveShake * 1.2f, 0f);
                    if (neck != null) neck.localRotation = baseRots[neck] * Quaternion.Euler(Mathf.Lerp(-34f, -12f, pullPhase), 0f, 0f);
                    if (head != null) head.localRotation = baseRots[head] * Quaternion.Euler(Mathf.Lerp(-22f, -18f, pullPhase), heaveShake * 1.5f, 0f);

                    // Both arms shoot forward to grab, then yank forcefully toward chest
                    float armReach = Mathf.Lerp(-92f, -44f, pullPhase);
                    float elbowCurl = Mathf.Lerp(14f, 68f, pullPhase);
                    lArm.localRotation = baseRots[lArm] * Quaternion.Euler(armReach, 18f, -10f);
                    if (lFore != null) lFore.localRotation = baseRots[lFore] * Quaternion.Euler(0f, 0f, -elbowCurl);
                    rArm.localRotation = baseRots[rArm] * Quaternion.Euler(armReach, -18f, 10f);
                    if (rFore != null) rFore.localRotation = baseRots[rFore] * Quaternion.Euler(0f, 0f, elbowCurl);

                    // Wide braced predator stance pulling backward
                    float legBrace = Mathf.Lerp(-55f, -34f, pullPhase);
                    lUpLeg.localRotation = baseRots[lUpLeg] * Quaternion.Euler(legBrace, 0f, -14f);
                    if (lLeg != null) lLeg.localRotation = baseRots[lLeg] * Quaternion.Euler(Mathf.Lerp(82f, 54f, pullPhase), 0f, 0f);
                    rUpLeg.localRotation = baseRots[rUpLeg] * Quaternion.Euler(legBrace, 0f, 14f);
                    if (rLeg != null) rLeg.localRotation = baseRots[rLeg] * Quaternion.Euler(Mathf.Lerp(82f, 54f, pullPhase), 0f, 0f);

                    RecordAllBones(inst.transform, hips, allBones, t, dragCurves);
                }
                AnimationClip dragClip = WriteClipCleanly(DragOutClipPath, dragCurves, loopTime: false);

                string wireMsg = RegisterControllerStates(crawlClip, dragClip);
                return $"Generated '{CrawlClipPath}' & '{DragOutClipPath}'. {wireMsg}";
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(inst);
            }
        }

        private static void ResetPose(List<Transform> bones, Dictionary<Transform, Quaternion> baseRots, Transform hips, Vector3 baseHipsPos)
        {
            hips.localPosition = baseHipsPos;
            for (int i = 0; i < bones.Count; i++)
            {
                bones[i].localRotation = baseRots[bones[i]];
            }
        }

        private static AnimationClip LoadFirstClip(string fbxPath)
        {
            foreach (UnityEngine.Object obj in AssetDatabase.LoadAllAssetsAtPath(fbxPath))
            {
                if (obj is AnimationClip ac && !ac.name.StartsWith("__preview__", StringComparison.Ordinal)) return ac;
            }
            return null;
        }

        private static void RecordAllBones(Transform root, Transform hips, List<Transform> bones, float time, Dictionary<string, AnimationCurve> map)
        {
            AIRiggingAndAnimationToolkit.RecordBoneKeyframe(root, hips, time, map);
            for (int i = 0; i < bones.Count; i++)
            {
                Transform b = bones[i];
                if (b == hips) continue;
                string path = AnimationUtility.CalculateTransformPath(b, root);
                AddKey(map, path, "m_LocalRotation.x", time, b.localRotation.x);
                AddKey(map, path, "m_LocalRotation.y", time, b.localRotation.y);
                AddKey(map, path, "m_LocalRotation.z", time, b.localRotation.z);
                AddKey(map, path, "m_LocalRotation.w", time, b.localRotation.w);
            }
        }

        private static void AddKey(Dictionary<string, AnimationCurve> map, string path, string prop, float time, float val)
        {
            string key = $"{path}|{prop}";
            if (!map.TryGetValue(key, out AnimationCurve curve))
            {
                curve = new AnimationCurve();
                map[key] = curve;
            }
            curve.AddKey(new Keyframe(time, val));
        }

        private static AnimationClip WriteClipCleanly(string path, Dictionary<string, AnimationCurve> map, bool loopTime)
        {
            if (AssetDatabase.LoadAssetAtPath<AnimationClip>(path) != null)
            {
                AssetDatabase.DeleteAsset(path);
            }
            return AIRiggingAndAnimationToolkit.BakeCurvesToClip(path, map, loopTime: loopTime);
        }

        private static string RegisterControllerStates(AnimationClip crawlClip, AnimationClip dragClip)
        {
            AnimatorController ctrl = AssetDatabase.LoadAssetAtPath<AnimatorController>(ZombieControllerPath);
            if (ctrl == null) return $"ERR: Controller not found at '{ZombieControllerPath}'.";

            AnimatorStateMachine baseSm = ctrl.layers[0].stateMachine;
            UpsertState(baseSm, CrawlStateName, crawlClip, 1.0f, new Vector3(520f, 260f, 0f));
            UpsertState(baseSm, DragOutStateName, dragClip, 1.0f, new Vector3(520f, 330f, 0f));
            EditorUtility.SetDirty(ctrl);
            return $"Registered Base Layer states '{CrawlStateName}' & '{DragOutStateName}' on Zombie.controller.";
        }

        private static void UpsertState(AnimatorStateMachine sm, string stateName, AnimationClip clip, float speed, Vector3 pos)
        {
            AnimatorState existing = null;
            foreach (ChildAnimatorState ch in sm.states)
            {
                if (string.Equals(ch.state.name, stateName, StringComparison.Ordinal))
                {
                    existing = ch.state;
                    break;
                }
            }
            if (existing == null) existing = sm.AddState(stateName, pos);
            existing.motion = clip;
            existing.speed = speed;
        }
    }
}
#endif
