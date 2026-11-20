#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using UnityEditor;
using UnityEditor.Animations;
using UnityEngine;

namespace Scorched.EditorTools
{
    /// <summary>
    /// Generates custom Mixamo-rig-accurate AnimationClips for zombie obstacle traversal:
    /// - Assets/Animations/Zombies/Zombie Climb.anim (1.00s looping feral wall climb)
    /// - Assets/Animations/Zombies/Zombie Vault.anim (0.84s explosive speed-vault)
    /// And registers Base Layer states "Zombie Climb" and "Zombie Vault" on Zombie.controller
    /// for direct state playback (animator.CrossFadeInFixedTime).
    /// </summary>
    public static class ZombieClimbVaultAnimGenerator
    {
        private const string ZombiePrefabPath = "Assets/Prefabs/Zombie/Zombie.prefab";
        private const string ZombieControllerPath = "Assets/Animations/Zombies/Zombie.controller";
        private const string ZombieGrabFbxPath = "Assets/Animations/Zombies/Zombie Grab.fbx";
        private const string ClimbClipPath = "Assets/Animations/Zombies/Zombie Climb.anim";
        private const string VaultClipPath = "Assets/Animations/Zombies/Zombie Vault.anim";

        public const string ClimbStateName = "Zombie Climb";
        public const string VaultStateName = "Zombie Vault";

        private const float SampleRate = 60f;
        private const float ClimbDuration = 1.00f;
        private const float VaultDuration = 0.84f;

        // Exact anatomical local hinge normals (Cross(upperDir, lowerDir)) measured directly from Fast Run.fbx
        private static readonly Vector3 LeftLegRootHinge = new Vector3(-1.000f, 0.000f, -0.009f).normalized;
        private static readonly Vector3 LeftLegMidHinge = new Vector3(-0.991f, 0.000f, -0.134f).normalized;
        private static readonly Vector3 RightLegRootHinge = new Vector3(-1.000f, 0.000f, 0.010f).normalized;
        private static readonly Vector3 RightLegMidHinge = new Vector3(-0.992f, 0.000f, 0.129f).normalized;

        private static readonly Vector3 LeftArmRootHinge = new Vector3(0.158f, 0.000f, -0.987f).normalized;
        private static readonly Vector3 LeftArmMidHinge = new Vector3(0.164f, 0.000f, -0.986f).normalized;
        private static readonly Vector3 RightArmRootHinge = new Vector3(0.156f, 0.000f, 0.988f).normalized;
        private static readonly Vector3 RightArmMidHinge = new Vector3(0.163f, 0.000f, 0.987f).normalized;

        private sealed class ZombieRig
        {
            public Transform Root;
            public Transform Hips;
            public Transform Spine;
            public Transform Spine1;
            public Transform Spine2;
            public Transform Neck;
            public Transform Head;

            public Transform LeftShoulder;
            public Transform LeftArm;
            public Transform LeftForeArm;
            public Transform LeftHand;

            public Transform RightShoulder;
            public Transform RightArm;
            public Transform RightForeArm;
            public Transform RightHand;

            public Transform LeftUpLeg;
            public Transform LeftLeg;
            public Transform LeftFoot;
            public Transform LeftToeBase;

            public Transform RightUpLeg;
            public Transform RightLeg;
            public Transform RightFoot;
            public Transform RightToeBase;

            public float UpperLegLen;
            public float LowerLegLen;
            public float UpperArmLen;
            public float LowerArmLen;

            public readonly List<Transform> AnimBones = new List<Transform>();
            public readonly Dictionary<Transform, Quaternion> BaseLocalRots = new Dictionary<Transform, Quaternion>();
            public readonly List<Transform> LeftFingerProx = new List<Transform>();
            public readonly List<Transform> LeftFingerDist = new List<Transform>();
            public readonly List<Transform> RightFingerProx = new List<Transform>();
            public readonly List<Transform> RightFingerDist = new List<Transform>();

            public Vector3 LeftClavicleDefaultInSpine2;
            public Vector3 RightClavicleDefaultInSpine2;
        }

        [MenuItem("Tools/SCORCHED/Generate & Wire Zombie Climb + Vault Animations")]
        public static void GenerateAndWireMenu()
        {
            Debug.Log(GenerateAndWire());
        }

        public static string GenerateAndWire()
        {
            GameObject prefab = AssetDatabase.LoadAssetAtPath<GameObject>(ZombiePrefabPath);
            if (prefab == null) return $"ERR: Missing prefab '{ZombiePrefabPath}'.";

            GameObject inst = UnityEngine.Object.Instantiate(prefab, Vector3.zero, Quaternion.identity);
            try
            {
                AnimationClip grabBase = LoadFirstClip(ZombieGrabFbxPath);
                if (grabBase != null)
                {
                    grabBase.SampleAnimation(inst, grabBase.length * 0.5f);
                }

                ZombieRig rig = BindRig(inst.transform);
                AnimationClip climbClip = BakeClimbClip(rig, grabBase, inst);
                AnimationClip vaultClip = BakeVaultClip(rig, grabBase, inst);

                string wireMsg = RegisterControllerStates(climbClip, vaultClip);
                AssetDatabase.SaveAssets();
                AssetDatabase.Refresh();
                return $"Generated '{ClimbClipPath}' ({climbClip.length:F2}s, loop={climbClip.isLooping}) & '{VaultClipPath}' ({vaultClip.length:F2}s, loop={vaultClip.isLooping}). {wireMsg}";
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(inst);
            }
        }

        private static AnimationClip LoadFirstClip(string fbxPath)
        {
            foreach (UnityEngine.Object obj in AssetDatabase.LoadAllAssetsAtPath(fbxPath))
            {
                if (obj is AnimationClip ac && !ac.name.StartsWith("__preview__", StringComparison.Ordinal))
                {
                    return ac;
                }
            }
            return null;
        }

        private static ZombieRig BindRig(Transform root)
        {
            var rig = new ZombieRig
            {
                Root = root,
                Hips = root.Find("mixamorig5:Hips"),
                Spine = root.Find("mixamorig5:Hips/mixamorig5:Spine"),
                Spine1 = root.Find("mixamorig5:Hips/mixamorig5:Spine/mixamorig5:Spine1"),
                Spine2 = root.Find("mixamorig5:Hips/mixamorig5:Spine/mixamorig5:Spine1/mixamorig5:Spine2"),
                Neck = root.Find("mixamorig5:Hips/mixamorig5:Spine/mixamorig5:Spine1/mixamorig5:Spine2/mixamorig5:Neck"),
                Head = root.Find("mixamorig5:Hips/mixamorig5:Spine/mixamorig5:Spine1/mixamorig5:Spine2/mixamorig5:Neck/mixamorig5:Head"),

                LeftShoulder = root.Find("mixamorig5:Hips/mixamorig5:Spine/mixamorig5:Spine1/mixamorig5:Spine2/mixamorig5:LeftShoulder"),
                LeftArm = root.Find("mixamorig5:Hips/mixamorig5:Spine/mixamorig5:Spine1/mixamorig5:Spine2/mixamorig5:LeftShoulder/mixamorig5:LeftArm"),
                LeftForeArm = root.Find("mixamorig5:Hips/mixamorig5:Spine/mixamorig5:Spine1/mixamorig5:Spine2/mixamorig5:LeftShoulder/mixamorig5:LeftArm/mixamorig5:LeftForeArm"),
                LeftHand = root.Find("mixamorig5:Hips/mixamorig5:Spine/mixamorig5:Spine1/mixamorig5:Spine2/mixamorig5:LeftShoulder/mixamorig5:LeftArm/mixamorig5:LeftForeArm/mixamorig5:LeftHand"),

                RightShoulder = root.Find("mixamorig5:Hips/mixamorig5:Spine/mixamorig5:Spine1/mixamorig5:Spine2/mixamorig5:RightShoulder"),
                RightArm = root.Find("mixamorig5:Hips/mixamorig5:Spine/mixamorig5:Spine1/mixamorig5:Spine2/mixamorig5:RightShoulder/mixamorig5:RightArm"),
                RightForeArm = root.Find("mixamorig5:Hips/mixamorig5:Spine/mixamorig5:Spine1/mixamorig5:Spine2/mixamorig5:RightShoulder/mixamorig5:RightArm/mixamorig5:RightForeArm"),
                RightHand = root.Find("mixamorig5:Hips/mixamorig5:Spine/mixamorig5:Spine1/mixamorig5:Spine2/mixamorig5:RightShoulder/mixamorig5:RightArm/mixamorig5:RightForeArm/mixamorig5:RightHand"),

                LeftUpLeg = root.Find("mixamorig5:Hips/mixamorig5:LeftUpLeg"),
                LeftLeg = root.Find("mixamorig5:Hips/mixamorig5:LeftUpLeg/mixamorig5:LeftLeg"),
                LeftFoot = root.Find("mixamorig5:Hips/mixamorig5:LeftUpLeg/mixamorig5:LeftLeg/mixamorig5:LeftFoot"),
                LeftToeBase = root.Find("mixamorig5:Hips/mixamorig5:LeftUpLeg/mixamorig5:LeftLeg/mixamorig5:LeftFoot/mixamorig5:LeftToeBase"),

                RightUpLeg = root.Find("mixamorig5:Hips/mixamorig5:RightUpLeg"),
                RightLeg = root.Find("mixamorig5:Hips/mixamorig5:RightUpLeg/mixamorig5:RightLeg"),
                RightFoot = root.Find("mixamorig5:Hips/mixamorig5:RightUpLeg/mixamorig5:RightLeg/mixamorig5:RightFoot"),
                RightToeBase = root.Find("mixamorig5:Hips/mixamorig5:RightUpLeg/mixamorig5:RightLeg/mixamorig5:RightFoot/mixamorig5:RightToeBase")
            };

            rig.UpperLegLen = Vector3.Distance(rig.LeftUpLeg.position, rig.LeftLeg.position);
            rig.LowerLegLen = Vector3.Distance(rig.LeftLeg.position, rig.LeftFoot.position);
            rig.UpperArmLen = Vector3.Distance(rig.LeftArm.position, rig.LeftForeArm.position);
            rig.LowerArmLen = Vector3.Distance(rig.LeftForeArm.position, rig.LeftHand.position);

            rig.LeftClavicleDefaultInSpine2 = rig.Spine2.InverseTransformDirection((rig.LeftArm.position - rig.LeftShoulder.position).normalized);
            rig.RightClavicleDefaultInSpine2 = rig.Spine2.InverseTransformDirection((rig.RightArm.position - rig.RightShoulder.position).normalized);

            foreach (Transform t in root.GetComponentsInChildren<Transform>(true))
            {
                if (t.name.StartsWith("mixamorig5:", StringComparison.Ordinal))
                {
                    rig.AnimBones.Add(t);
                    rig.BaseLocalRots[t] = t.localRotation;

                    if (t.name.Contains("LeftHand") && !t.name.EndsWith("Hand", StringComparison.Ordinal) && !t.name.EndsWith("4", StringComparison.Ordinal))
                    {
                        if (t.name.EndsWith("1", StringComparison.Ordinal) && !t.name.Contains("Thumb"))
                            rig.LeftFingerProx.Add(t);
                        else if (t.name.EndsWith("2", StringComparison.Ordinal) || t.name.EndsWith("3", StringComparison.Ordinal))
                            rig.LeftFingerDist.Add(t);
                    }
                    else if (t.name.Contains("RightHand") && !t.name.EndsWith("Hand", StringComparison.Ordinal) && !t.name.EndsWith("4", StringComparison.Ordinal))
                    {
                        if (t.name.EndsWith("1", StringComparison.Ordinal) && !t.name.Contains("Thumb"))
                            rig.RightFingerProx.Add(t);
                        else if (t.name.EndsWith("2", StringComparison.Ordinal) || t.name.EndsWith("3", StringComparison.Ordinal))
                            rig.RightFingerDist.Add(t);
                    }
                }
            }

            return rig;
        }

        private static AnimationClip BakeClimbClip(ZombieRig rig, AnimationClip grabBase, GameObject inst)
        {
            int steps = Mathf.RoundToInt(ClimbDuration * SampleRate);
            var curveMap = new Dictionary<string, AnimationCurve>();

            for (int i = 0; i <= steps; i++)
            {
                float t = (float)i / steps * ClimbDuration;
                if (grabBase != null) grabBase.SampleAnimation(inst, grabBase.length * 0.5f);

                float phase = ((float)i / steps) * (Mathf.PI * 2f);
                // Seamless looping alternating scramble:
                // t=0.00 / 1.00: Left arm reaches high, Right arm pulls chest-low; Right knee drives high, Left leg pushes low
                // t=0.50:        Right arm reaches high, Left arm pulls chest-low; Left knee drives high, Right leg pushes low
                float lArmReach = Mathf.Cos(phase);         // +1 at t=0, -1 at t=0.5
                float rArmReach = -Mathf.Cos(phase);        // -1 at t=0, +1 at t=0.5
                float lOutSwing = Mathf.Max(0f, -Mathf.Sin(phase)); // reaches slightly out from wall while swinging up
                float rOutSwing = Mathf.Max(0f, Mathf.Sin(phase));

                float rLegDrive = Mathf.Cos(phase);         // contralateral knee drive matches left arm reach
                float lLegDrive = -Mathf.Cos(phase);
                float rFootLift = Mathf.Max(0f, -Mathf.Sin(phase));
                float lFootLift = Mathf.Max(0f, Mathf.Sin(phase));

                float surgeY = 0.89f + 0.055f * Mathf.Cos(2f * phase);
                float hipSwayX = -0.045f * Mathf.Cos(phase);
                float torsoYaw = -11f * Mathf.Cos(phase);
                float hipsPitch = 14f + 4f * Mathf.Sin(2f * phase);

                rig.Hips.position = new Vector3(hipSwayX, surgeY, -0.02f);
                PoseSpineAndHead(rig,
                    hipsPitch, torsoYaw * 0.35f, -4f * Mathf.Cos(phase),
                    upperPitch: 12f, upperYaw: torsoYaw * 0.65f,
                    headPitch: -26f, headYaw: torsoYaw * -0.45f);

                Vector3 lHandTarget = new Vector3(
                    -0.24f,
                    Mathf.Lerp(1.30f, 1.94f, lArmReach * 0.5f + 0.5f),
                    0.44f - 0.14f * lOutSwing);
                Vector3 rHandTarget = new Vector3(
                    0.24f,
                    Mathf.Lerp(1.30f, 1.94f, rArmReach * 0.5f + 0.5f),
                    0.44f - 0.14f * rOutSwing);

                PoseClavicleToward(rig.LeftShoulder, rig.Spine2, rig.Spine2.TransformDirection(rig.LeftClavicleDefaultInSpine2), (lHandTarget - rig.Spine2.position).normalized, 0.42f);
                PoseClavicleToward(rig.RightShoulder, rig.Spine2, rig.Spine2.TransformDirection(rig.RightClavicleDefaultInSpine2), (rHandTarget - rig.Spine2.position).normalized, 0.42f);

                Vector3 lElbowPole = new Vector3(-0.68f, lHandTarget.y - 0.28f, -0.35f);
                Vector3 rElbowPole = new Vector3(0.68f, rHandTarget.y - 0.28f, -0.35f);
                SolveMixamoLimb(rig.LeftArm, rig.LeftForeArm, rig.LeftHand, lHandTarget, lElbowPole, rig.UpperArmLen, rig.LowerArmLen, LeftArmRootHinge, LeftArmMidHinge);
                SolveMixamoLimb(rig.RightArm, rig.RightForeArm, rig.RightHand, rHandTarget, rElbowPole, rig.UpperArmLen, rig.LowerArmLen, RightArmRootHinge, RightArmMidHinge);

                // Palms grab into wall (+Z); fingers point up wall (+Y tilted slightly inward)
                AlignBasis(rig.LeftHand, Vector3.up, Vector3.forward, new Vector3(0.10f, 0.96f, 0.24f), new Vector3(0.08f, -0.24f, 0.97f));
                AlignBasis(rig.RightHand, Vector3.up, Vector3.forward, new Vector3(-0.10f, 0.96f, 0.24f), new Vector3(-0.08f, -0.24f, 0.97f));
                CurlFingers(rig, 34f, 34f);

                // Contralateral leg climbing rungs on wall
                Vector3 lFootTarget = new Vector3(
                    -0.17f,
                    Mathf.Lerp(0.18f, 0.80f, lLegDrive * 0.5f + 0.5f),
                    0.26f - 0.12f * lFootLift);
                Vector3 rFootTarget = new Vector3(
                    0.17f,
                    Mathf.Lerp(0.18f, 0.80f, rLegDrive * 0.5f + 0.5f),
                    0.26f - 0.12f * rFootLift);

                Vector3 lKneePole = new Vector3(-0.34f, lFootTarget.y + 0.25f, 0.78f);
                Vector3 rKneePole = new Vector3(0.34f, rFootTarget.y + 0.25f, 0.78f);
                SolveMixamoLimb(rig.LeftUpLeg, rig.LeftLeg, rig.LeftFoot, lFootTarget, lKneePole, rig.UpperLegLen, rig.LowerLegLen, LeftLegRootHinge, LeftLegMidHinge);
                SolveMixamoLimb(rig.RightUpLeg, rig.RightLeg, rig.RightFoot, rFootTarget, rKneePole, rig.UpperLegLen, rig.LowerLegLen, RightLegRootHinge, RightLegMidHinge);

                AlignBasis(rig.LeftFoot, Vector3.up, Vector3.forward, new Vector3(-0.08f, 0.58f, 0.81f), new Vector3(0f, 0.81f, -0.58f));
                AlignBasis(rig.RightFoot, Vector3.up, Vector3.forward, new Vector3(0.08f, 0.58f, 0.81f), new Vector3(0f, 0.81f, -0.58f));

                RecordAllRigBones(rig, t, curveMap);
            }

            return WriteClipCleanly(ClimbClipPath, curveMap, loopTime: true);
        }

        private struct VaultPose
        {
            public float Time;
            public Vector3 HipsPos;
            public float HipsPitch, HipsYaw, HipsRoll;
            public float UpperPitch, UpperYaw;
            public float HeadPitch, HeadYaw;
            public Vector3 LHand, RHand;
            public Vector3 LElbowPole, RElbowPole;
            public Vector3 LHandDir, LHandPalm;
            public Vector3 RHandDir, RHandPalm;
            public Vector3 LFoot, RFoot;
            public Vector3 LKneePole, RKneePole;
            public Vector3 LFootDir, LFootInstep;
            public Vector3 RFootDir, RFootInstep;
            public float LCurl, RCurl;

            public static VaultPose Lerp(in VaultPose a, in VaultPose b, float u)
            {
                return new VaultPose
                {
                    Time = Mathf.Lerp(a.Time, b.Time, u),
                    HipsPos = Vector3.Lerp(a.HipsPos, b.HipsPos, u),
                    HipsPitch = Mathf.Lerp(a.HipsPitch, b.HipsPitch, u),
                    HipsYaw = Mathf.Lerp(a.HipsYaw, b.HipsYaw, u),
                    HipsRoll = Mathf.Lerp(a.HipsRoll, b.HipsRoll, u),
                    UpperPitch = Mathf.Lerp(a.UpperPitch, b.UpperPitch, u),
                    UpperYaw = Mathf.Lerp(a.UpperYaw, b.UpperYaw, u),
                    HeadPitch = Mathf.Lerp(a.HeadPitch, b.HeadPitch, u),
                    HeadYaw = Mathf.Lerp(a.HeadYaw, b.HeadYaw, u),
                    LHand = Vector3.Lerp(a.LHand, b.LHand, u),
                    RHand = Vector3.Lerp(a.RHand, b.RHand, u),
                    LElbowPole = Vector3.Lerp(a.LElbowPole, b.LElbowPole, u),
                    RElbowPole = Vector3.Lerp(a.RElbowPole, b.RElbowPole, u),
                    LHandDir = Vector3.Slerp(a.LHandDir.normalized, b.LHandDir.normalized, u),
                    LHandPalm = Vector3.Slerp(a.LHandPalm.normalized, b.LHandPalm.normalized, u),
                    RHandDir = Vector3.Slerp(a.RHandDir.normalized, b.RHandDir.normalized, u),
                    RHandPalm = Vector3.Slerp(a.RHandPalm.normalized, b.RHandPalm.normalized, u),
                    LFoot = Vector3.Lerp(a.LFoot, b.LFoot, u),
                    RFoot = Vector3.Lerp(a.RFoot, b.RFoot, u),
                    LKneePole = Vector3.Lerp(a.LKneePole, b.LKneePole, u),
                    RKneePole = Vector3.Lerp(a.RKneePole, b.RKneePole, u),
                    LFootDir = Vector3.Slerp(a.LFootDir.normalized, b.LFootDir.normalized, u),
                    LFootInstep = Vector3.Slerp(a.LFootInstep.normalized, b.LFootInstep.normalized, u),
                    RFootDir = Vector3.Slerp(a.RFootDir.normalized, b.RFootDir.normalized, u),
                    RFootInstep = Vector3.Slerp(a.RFootInstep.normalized, b.RFootInstep.normalized, u),
                    LCurl = Mathf.Lerp(a.LCurl, b.LCurl, u),
                    RCurl = Mathf.Lerp(a.RCurl, b.RCurl, u)
                };
            }
        }

        private static AnimationClip BakeVaultClip(ZombieRig rig, AnimationClip grabBase, GameObject inst)
        {
            VaultPose[] keys =
            {
                // 0.00s: Explosive takeoff approach — arms lunging forward toward barrier top
                new VaultPose
                {
                    Time = 0.00f,
                    HipsPos = new Vector3(0.00f, 0.84f, -0.04f),
                    HipsPitch = 28f, HipsYaw = 4f, HipsRoll = 0f,
                    UpperPitch = 14f, UpperYaw = 0f,
                    HeadPitch = -22f, HeadYaw = 0f,
                    LHand = new Vector3(-0.24f, 1.02f, 0.44f),
                    RHand = new Vector3(0.24f, 1.02f, 0.46f),
                    LElbowPole = new Vector3(-0.55f, 1.05f, -0.15f),
                    RElbowPole = new Vector3(0.55f, 1.05f, -0.15f),
                    LHandDir = new Vector3(0f, 0.15f, 1f), LHandPalm = Vector3.down,
                    RHandDir = new Vector3(0f, 0.15f, 1f), RHandPalm = Vector3.down,
                    LFoot = new Vector3(-0.14f, 0.16f, -0.34f),
                    RFoot = new Vector3(0.14f, 0.36f, 0.24f),
                    LKneePole = new Vector3(-0.22f, 0.48f, 0.35f),
                    RKneePole = new Vector3(0.22f, 0.66f, 0.72f),
                    LFootDir = new Vector3(0f, -0.35f, 0.94f), LFootInstep = new Vector3(0f, 0.94f, 0.35f),
                    RFootDir = new Vector3(0f, -0.25f, 0.97f), RFootInstep = new Vector3(0f, 0.97f, 0.25f),
                    LCurl = 18f, RCurl = 18f
                },
                // 0.20s: Barrier plant & tuck — both palms slam barrier top, knees tuck sharply up
                new VaultPose
                {
                    Time = 0.20f,
                    HipsPos = new Vector3(-0.04f, 1.05f, 0.02f),
                    HipsPitch = 40f, HipsYaw = -8f, HipsRoll = -10f,
                    UpperPitch = 12f, UpperYaw = -6f,
                    HeadPitch = -32f, HeadYaw = 10f,
                    LHand = new Vector3(-0.22f, 0.88f, 0.38f),
                    RHand = new Vector3(0.23f, 0.88f, 0.36f),
                    LElbowPole = new Vector3(-0.52f, 1.18f, -0.12f),
                    RElbowPole = new Vector3(0.52f, 1.18f, -0.12f),
                    LHandDir = new Vector3(0f, -0.1f, 1f), LHandPalm = Vector3.down,
                    RHandDir = new Vector3(0f, -0.1f, 1f), RHandPalm = Vector3.down,
                    LFoot = new Vector3(-0.24f, 0.56f, 0.04f),
                    RFoot = new Vector3(0.06f, 0.52f, -0.02f),
                    LKneePole = new Vector3(-0.40f, 0.95f, 0.72f),
                    RKneePole = new Vector3(-0.04f, 0.92f, 0.70f),
                    LFootDir = new Vector3(-0.1f, -0.55f, 0.83f), LFootInstep = new Vector3(0f, 0.83f, 0.55f),
                    RFootDir = new Vector3(0.05f, -0.55f, 0.83f), RFootInstep = new Vector3(0f, 0.83f, 0.55f),
                    LCurl = 24f, RCurl = 24f
                },
                // 0.42s: Apex speed-vault clearance — knees whipped clear above barrier, left arm whips ahead to hunt!
                new VaultPose
                {
                    Time = 0.42f,
                    HipsPos = new Vector3(-0.08f, 1.14f, 0.05f),
                    HipsPitch = 36f, HipsYaw = -16f, HipsRoll = -16f,
                    UpperPitch = 10f, UpperYaw = 10f,
                    HeadPitch = -28f, HeadYaw = 6f,
                    LHand = new Vector3(-0.28f, 1.24f, 0.52f),
                    RHand = new Vector3(0.24f, 0.86f, 0.14f),
                    LElbowPole = new Vector3(-0.62f, 1.12f, -0.08f),
                    RElbowPole = new Vector3(0.58f, 1.22f, -0.24f),
                    LHandDir = new Vector3(0f, 0.25f, 0.97f), LHandPalm = new Vector3(0.3f, -0.9f, 0.2f),
                    RHandDir = new Vector3(0.1f, -0.25f, 0.96f), RHandPalm = Vector3.down,
                    LFoot = new Vector3(-0.32f, 0.64f, 0.24f),
                    RFoot = new Vector3(-0.10f, 0.58f, 0.16f),
                    LKneePole = new Vector3(-0.56f, 1.06f, 0.84f),
                    RKneePole = new Vector3(-0.28f, 1.02f, 0.82f),
                    LFootDir = new Vector3(-0.2f, -0.45f, 0.87f), LFootInstep = new Vector3(0f, 0.87f, 0.45f),
                    RFootDir = new Vector3(-0.1f, -0.45f, 0.88f), RFootInstep = new Vector3(0f, 0.88f, 0.45f),
                    LCurl = 34f, RCurl = 20f
                },
                // 0.64s: Aggressive landing drop — right foot strikes ground ahead, arms clawing forward
                new VaultPose
                {
                    Time = 0.64f,
                    HipsPos = new Vector3(0.00f, 0.82f, 0.02f),
                    HipsPitch = 24f, HipsYaw = 6f, HipsRoll = 0f,
                    UpperPitch = 14f, UpperYaw = -4f,
                    HeadPitch = -20f, HeadYaw = 0f,
                    LHand = new Vector3(-0.28f, 1.06f, 0.42f),
                    RHand = new Vector3(0.28f, 0.94f, 0.18f),
                    LElbowPole = new Vector3(-0.62f, 0.95f, -0.18f),
                    RElbowPole = new Vector3(0.62f, 0.90f, -0.25f),
                    LHandDir = new Vector3(0f, 0.1f, 1f), LHandPalm = Vector3.left,
                    RHandDir = new Vector3(0f, 0.1f, 1f), RHandPalm = Vector3.right,
                    LFoot = new Vector3(-0.16f, 0.34f, -0.24f),
                    RFoot = new Vector3(0.14f, 0.09f, 0.28f),
                    LKneePole = new Vector3(-0.24f, 0.52f, 0.48f),
                    RKneePole = new Vector3(0.20f, 0.48f, 0.72f),
                    LFootDir = new Vector3(0f, -0.35f, 0.94f), LFootInstep = new Vector3(0f, 0.94f, 0.35f),
                    RFootDir = new Vector3(0f, -0.05f, 1f), RFootInstep = Vector3.up,
                    LCurl = 32f, RCurl = 32f
                },
                // 0.84s: Forward sprint recovery — ready to seamlessly crossfade into Fast Run
                new VaultPose
                {
                    Time = 0.84f,
                    HipsPos = new Vector3(0.00f, 0.90f, 0.00f),
                    HipsPitch = 18f, HipsYaw = -6f, HipsRoll = 0f,
                    UpperPitch = 12f, UpperYaw = 8f,
                    HeadPitch = -16f, HeadYaw = 0f,
                    LHand = new Vector3(-0.26f, 1.06f, 0.30f),
                    RHand = new Vector3(0.26f, 1.02f, -0.16f),
                    LElbowPole = new Vector3(-0.56f, 0.92f, -0.22f),
                    RElbowPole = new Vector3(0.56f, 0.90f, -0.45f),
                    LHandDir = new Vector3(0f, 0.2f, 0.98f), LHandPalm = new Vector3(0.7f, -0.6f, 0.2f),
                    RHandDir = new Vector3(0f, -0.2f, 0.98f), RHandPalm = new Vector3(-0.7f, -0.6f, 0.2f),
                    LFoot = new Vector3(-0.14f, 0.10f, 0.16f),
                    RFoot = new Vector3(0.14f, 0.24f, -0.22f),
                    LKneePole = new Vector3(-0.18f, 0.50f, 0.58f),
                    RKneePole = new Vector3(0.18f, 0.48f, 0.42f),
                    LFootDir = Vector3.forward, LFootInstep = Vector3.up,
                    RFootDir = new Vector3(0f, -0.25f, 0.97f), RFootInstep = new Vector3(0f, 0.97f, 0.25f),
                    LCurl = 28f, RCurl = 28f
                }
            };

            int steps = Mathf.RoundToInt(VaultDuration * SampleRate);
            var curveMap = new Dictionary<string, AnimationCurve>();

            for (int i = 0; i <= steps; i++)
            {
                float t = (float)i / steps * VaultDuration;
                if (grabBase != null) grabBase.SampleAnimation(inst, grabBase.length * 0.5f);

                VaultPose p = EvaluateVaultPose(keys, t);

                rig.Hips.position = p.HipsPos;
                PoseSpineAndHead(rig, p.HipsPitch, p.HipsYaw, p.HipsRoll, p.UpperPitch, p.UpperYaw, p.HeadPitch, p.HeadYaw);

                PoseClavicleToward(rig.LeftShoulder, rig.Spine2, rig.Spine2.TransformDirection(rig.LeftClavicleDefaultInSpine2), (p.LHand - rig.Spine2.position).normalized, 0.38f);
                PoseClavicleToward(rig.RightShoulder, rig.Spine2, rig.Spine2.TransformDirection(rig.RightClavicleDefaultInSpine2), (p.RHand - rig.Spine2.position).normalized, 0.38f);

                SolveMixamoLimb(rig.LeftArm, rig.LeftForeArm, rig.LeftHand, p.LHand, p.LElbowPole, rig.UpperArmLen, rig.LowerArmLen, LeftArmRootHinge, LeftArmMidHinge);
                SolveMixamoLimb(rig.RightArm, rig.RightForeArm, rig.RightHand, p.RHand, p.RElbowPole, rig.UpperArmLen, rig.LowerArmLen, RightArmRootHinge, RightArmMidHinge);

                AlignBasis(rig.LeftHand, Vector3.up, Vector3.forward, p.LHandDir, p.LHandPalm);
                AlignBasis(rig.RightHand, Vector3.up, Vector3.forward, p.RHandDir, p.RHandPalm);
                CurlFingers(rig, p.LCurl, p.RCurl);

                SolveMixamoLimb(rig.LeftUpLeg, rig.LeftLeg, rig.LeftFoot, p.LFoot, p.LKneePole, rig.UpperLegLen, rig.LowerLegLen, LeftLegRootHinge, LeftLegMidHinge);
                SolveMixamoLimb(rig.RightUpLeg, rig.RightLeg, rig.RightFoot, p.RFoot, p.RKneePole, rig.UpperLegLen, rig.LowerLegLen, RightLegRootHinge, RightLegMidHinge);

                AlignBasis(rig.LeftFoot, Vector3.up, Vector3.forward, p.LFootDir, p.LFootInstep);
                AlignBasis(rig.RightFoot, Vector3.up, Vector3.forward, p.RFootDir, p.RFootInstep);

                RecordAllRigBones(rig, t, curveMap);
            }

            return WriteClipCleanly(VaultClipPath, curveMap, loopTime: false);
        }

        private static VaultPose EvaluateVaultPose(VaultPose[] keys, float t)
        {
            if (t <= keys[0].Time) return keys[0];
            if (t >= keys[keys.Length - 1].Time) return keys[keys.Length - 1];

            for (int i = 0; i < keys.Length - 1; i++)
            {
                if (t >= keys[i].Time && t <= keys[i + 1].Time)
                {
                    float raw = (t - keys[i].Time) / Mathf.Max(0.0001f, keys[i + 1].Time - keys[i].Time);
                    float smooth = raw * raw * (3f - 2f * raw);
                    return VaultPose.Lerp(keys[i], keys[i + 1], smooth);
                }
            }
            return keys[keys.Length - 1];
        }

        private static void PoseSpineAndHead(
            ZombieRig rig,
            float hipsPitch, float hipsYaw, float hipsRoll,
            float upperPitch, float upperYaw,
            float headPitch, float headYaw)
        {
            Quaternion hRot = Quaternion.Euler(hipsPitch, hipsYaw, hipsRoll);
            AlignBasis(rig.Hips, Vector3.up, Vector3.forward, hRot * Vector3.up, hRot * Vector3.forward);

            Quaternion sRot = Quaternion.Euler(hipsPitch + upperPitch * 0.30f, hipsYaw + upperYaw * 0.30f, hipsRoll * 0.6f);
            AlignBasis(rig.Spine, Vector3.up, Vector3.forward, sRot * Vector3.up, sRot * Vector3.forward);

            Quaternion s1Rot = Quaternion.Euler(hipsPitch + upperPitch * 0.65f, hipsYaw + upperYaw * 0.65f, hipsRoll * 0.3f);
            AlignBasis(rig.Spine1, Vector3.up, Vector3.forward, s1Rot * Vector3.up, s1Rot * Vector3.forward);

            Quaternion s2Rot = Quaternion.Euler(hipsPitch + upperPitch, hipsYaw + upperYaw, 0f);
            AlignBasis(rig.Spine2, Vector3.up, Vector3.forward, s2Rot * Vector3.up, s2Rot * Vector3.forward);

            Quaternion nRot = Quaternion.Euler(hipsPitch + upperPitch * 0.7f + headPitch * 0.45f, hipsYaw + upperYaw * 0.6f + headYaw * 0.4f, 0f);
            AlignBasis(rig.Neck, Vector3.up, Vector3.forward, nRot * Vector3.up, nRot * Vector3.forward);

            Quaternion hdRot = Quaternion.Euler(headPitch + hipsPitch * 0.2f, headYaw, 0f);
            AlignBasis(rig.Head, Vector3.up, Vector3.forward, hdRot * Vector3.up, hdRot * Vector3.forward);
        }

        private static void PoseClavicleToward(Transform clavicle, Transform spine2, Vector3 currentDefaultWorld, Vector3 handDirWorld, float blendWeight)
        {
            Transform childArm = clavicle.GetChild(0);
            Vector3 desiredDir = Vector3.Slerp(currentDefaultWorld.normalized, handDirWorld.normalized, blendWeight).normalized;
            Vector3 currentDir = (childArm.position - clavicle.position).normalized;
            if (currentDir.sqrMagnitude > 1e-5f && desiredDir.sqrMagnitude > 1e-5f)
            {
                clavicle.rotation = Quaternion.FromToRotation(currentDir, desiredDir) * clavicle.rotation;
            }
        }

        private static void SolveMixamoLimb(
            Transform root,
            Transform mid,
            Transform tip,
            Vector3 targetPos,
            Vector3 polePos,
            float upperLen,
            float lowerLen,
            Vector3 rootLocalHinge,
            Vector3 midLocalHinge)
        {
            Vector3 rPos = root.position;
            Vector3 toTarget = targetPos - rPos;
            float dist = Mathf.Clamp(toTarget.magnitude, 0.08f, (upperLen + lowerLen) * 0.985f);
            Vector3 dir = toTarget.sqrMagnitude > 1e-6f ? toTarget.normalized : Vector3.down;

            Vector3 outward = Vector3.ProjectOnPlane(polePos - rPos, dir);
            if (outward.sqrMagnitude < 1e-5f)
            {
                outward = Vector3.Cross(dir, Vector3.right);
                if (outward.sqrMagnitude < 1e-5f) outward = Vector3.Cross(dir, Vector3.forward);
            }
            outward.Normalize();

            float cosA = Mathf.Clamp((upperLen * upperLen + dist * dist - lowerLen * lowerLen) / (2f * upperLen * dist), -1f, 1f);
            float sinA = Mathf.Sqrt(Mathf.Max(0f, 1f - cosA * cosA));
            Vector3 upperDir = (dir * cosA + outward * sinA).normalized;

            Vector3 clampedTarget = rPos + dir * dist;
            Vector3 midPos = rPos + upperDir * upperLen;
            Vector3 lowerDir = (clampedTarget - midPos).normalized;

            Vector3 hingeWorld = Vector3.Cross(outward, upperDir).normalized;

            AlignBasis(root, Vector3.up, rootLocalHinge, upperDir, hingeWorld);
            AlignBasis(mid, Vector3.up, midLocalHinge, lowerDir, hingeWorld);
        }

        private static void CurlFingers(ZombieRig rig, float leftDeg, float rightDeg)
        {
            Quaternion lProx = Quaternion.Euler(leftDeg, 0f, 0f);
            Quaternion lDist = Quaternion.Euler(leftDeg * 0.85f, 0f, 0f);
            for (int i = 0; i < rig.LeftFingerProx.Count; i++)
                rig.LeftFingerProx[i].localRotation = rig.BaseLocalRots[rig.LeftFingerProx[i]] * lProx;
            for (int i = 0; i < rig.LeftFingerDist.Count; i++)
                rig.LeftFingerDist[i].localRotation = rig.BaseLocalRots[rig.LeftFingerDist[i]] * lDist;

            Quaternion rProx = Quaternion.Euler(rightDeg, 0f, 0f);
            Quaternion rDist = Quaternion.Euler(rightDeg * 0.85f, 0f, 0f);
            for (int i = 0; i < rig.RightFingerProx.Count; i++)
                rig.RightFingerProx[i].localRotation = rig.BaseLocalRots[rig.RightFingerProx[i]] * rProx;
            for (int i = 0; i < rig.RightFingerDist.Count; i++)
                rig.RightFingerDist[i].localRotation = rig.BaseLocalRots[rig.RightFingerDist[i]] * rDist;
        }

        private static void AlignBasis(Transform bone, Vector3 localPrimary, Vector3 localSecondary, Vector3 worldPrimary, Vector3 worldSecondary)
        {
            Vector3 lp = localPrimary.normalized;
            Vector3 ls = Vector3.ProjectOnPlane(localSecondary, lp).normalized;
            Vector3 lt = Vector3.Cross(lp, ls).normalized;

            Vector3 wp = worldPrimary.normalized;
            Vector3 ws = Vector3.ProjectOnPlane(worldSecondary, wp);
            if (ws.sqrMagnitude < 1e-5f)
            {
                ws = Vector3.Cross(wp, Vector3.right).sqrMagnitude > 1e-4f
                    ? Vector3.Cross(wp, Vector3.right)
                    : Vector3.Cross(wp, Vector3.forward);
            }
            ws.Normalize();
            Vector3 wt = Vector3.Cross(wp, ws).normalized;

            Quaternion localFrame = Quaternion.LookRotation(lt, lp);
            Quaternion worldFrame = Quaternion.LookRotation(wt, wp);
            bone.rotation = worldFrame * Quaternion.Inverse(localFrame);
        }

        private static void RecordAllRigBones(ZombieRig rig, float time, Dictionary<string, AnimationCurve> curveMap)
        {
            // Hips carries root pelvis vertical/lateral displacement; child bones animate pure rotations cleanly
            AIRiggingAndAnimationToolkit.RecordBoneKeyframe(rig.Root, rig.Hips, time, curveMap);

            for (int i = 0; i < rig.AnimBones.Count; i++)
            {
                Transform b = rig.AnimBones[i];
                if (b == rig.Hips) continue;
                string path = AnimationUtility.CalculateTransformPath(b, rig.Root);
                AddRotKey(curveMap, path, "m_LocalRotation.x", time, b.localRotation.x);
                AddRotKey(curveMap, path, "m_LocalRotation.y", time, b.localRotation.y);
                AddRotKey(curveMap, path, "m_LocalRotation.z", time, b.localRotation.z);
                AddRotKey(curveMap, path, "m_LocalRotation.w", time, b.localRotation.w);
            }
        }

        private static void AddRotKey(Dictionary<string, AnimationCurve> map, string path, string prop, float time, float val)
        {
            string key = $"{path}|{prop}";
            if (!map.TryGetValue(key, out AnimationCurve curve))
            {
                curve = new AnimationCurve();
                map[key] = curve;
            }
            curve.AddKey(new Keyframe(time, val));
        }

        private static AnimationClip WriteClipCleanly(string assetPath, Dictionary<string, AnimationCurve> curveMap, bool loopTime)
        {
            if (AssetDatabase.LoadAssetAtPath<AnimationClip>(assetPath) != null)
            {
                AssetDatabase.DeleteAsset(assetPath);
            }
            return AIRiggingAndAnimationToolkit.BakeCurvesToClip(assetPath, curveMap, loopTime: loopTime);
        }

        private static string RegisterControllerStates(AnimationClip climbClip, AnimationClip vaultClip)
        {
            AnimatorController ctrl = AssetDatabase.LoadAssetAtPath<AnimatorController>(ZombieControllerPath);
            if (ctrl == null) return $"ERR: Controller not found at '{ZombieControllerPath}'.";

            AnimatorStateMachine baseSm = ctrl.layers[0].stateMachine;
            UpsertState(baseSm, ClimbStateName, climbClip, 1.0f, new Vector3(520f, 120f, 0f));
            UpsertState(baseSm, VaultStateName, vaultClip, 1.0f, new Vector3(520f, 190f, 0f));

            EditorUtility.SetDirty(ctrl);
            return $"Registered Base Layer states '{ClimbStateName}' & '{VaultStateName}' on Zombie.controller.";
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
            if (existing == null)
            {
                existing = sm.AddState(stateName, pos);
            }
            existing.motion = clip;
            existing.speed = speed;
        }
    }
}
#endif
