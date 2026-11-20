using System.Collections.Generic;
using System.IO;
using System.Text;
using Unity.Netcode;
using Unity.Netcode.Components;
using UnityEditor;
using UnityEditor.Animations;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.AI;
using UnityEngine.Rendering;
using UnityEngine.SceneManagement;
using BKPureNature;
using Scorched.AI;
using Scorched.Survival;

namespace Scorched.EditorTools
{
    public static class PveZombieWiringTool
    {
        private const string ZombiePrefabPath = "Assets/Prefabs/Zombie/Zombie.prefab";
        private const string ZombieControllerPath = "Assets/Animations/Zombies/Zombie.controller";
        private const string ZombieUpperMaskPath = "Assets/Animations/Zombies/ZombieUpperBodyMask.mask";
        private const string ZombieAttackFbxPath = "Assets/Animations/Zombies/Zombie Attack.fbx";
        private const string DefaultNetworkPrefabsPath = "Assets/DefaultNetworkPrefabs.asset";
        private const string PveNavMeshAssetPath = "Assets/Data/PVE_NavMesh.asset";

        [MenuItem("Tools/SCORCHED/Wire PVE Zombies, NavMesh & Spawners")]
        public static void WireAllMenu()
        {
            Debug.Log(WireAllInActivePveScene());
        }

        public static string WireAllInActivePveScene()
        {
            var sb = new StringBuilder();
            sb.AppendLine(ConfigureZombieControllerAndUpperMask());
            sb.AppendLine(ConfigureZombiePrefabAndRegisterNgo());

            Scene scene = SceneManager.GetActiveScene();
            if (!string.Equals(scene.name, "PVE Map", System.StringComparison.OrdinalIgnoreCase))
            {
                return sb.ToString() + $"WARN: Active scene is '{scene.name}', skipping PVE Map NavMesh & spawner placement.";
            }

            sb.AppendLine(BakeAndBindPveNavMesh());
            sb.AppendLine(WireFiveSpawnersAndDirector());

            EditorSceneManager.MarkSceneDirty(scene);
            EditorSceneManager.SaveScene(scene);
            AssetDatabase.SaveAssets();
            sb.AppendLine($"Saved scene '{scene.path}'.");
            return sb.ToString();
        }

        private static string ConfigureZombieControllerAndUpperMask()
        {
            GameObject prefab = AssetDatabase.LoadAssetAtPath<GameObject>(ZombiePrefabPath);
            AnimatorController ctrl = AssetDatabase.LoadAssetAtPath<AnimatorController>(ZombieControllerPath);
            if (prefab == null || ctrl == null)
            {
                return "ERR: Missing Zombie.prefab or Zombie.controller.";
            }

            // 1. Build/update Transform-based UpperBody AvatarMask (mixamorig5:Spine and upper hierarchy enabled; hips/legs off)
            AvatarMask mask = AssetDatabase.LoadAssetAtPath<AvatarMask>(ZombieUpperMaskPath);
            if (mask == null)
            {
                mask = new AvatarMask();
                AssetDatabase.CreateAsset(mask, ZombieUpperMaskPath);
            }

            var allTransforms = prefab.GetComponentsInChildren<Transform>(true);
            mask.transformCount = allTransforms.Length;
            for (int i = 0; i < allTransforms.Length; i++)
            {
                Transform t = allTransforms[i];
                string path = AnimationUtility.CalculateTransformPath(t, prefab.transform);
                bool isUpperBody = path.Contains("mixamorig5:Spine");
                mask.SetTransformPath(i, path);
                mask.SetTransformActive(i, isUpperBody);
            }
            EditorUtility.SetDirty(mask);

            // 2. Ensure UpperBody Override Layer (index 1) exists on Zombie.controller
            AnimationClip attackClip = null;
            foreach (Object sub in AssetDatabase.LoadAllAssetsAtPath(ZombieAttackFbxPath))
            {
                if (sub is AnimationClip ac && !ac.name.StartsWith("__preview__"))
                {
                    attackClip = ac;
                    break;
                }
            }

            int upperIdx = -1;
            AnimatorControllerLayer[] layers = ctrl.layers;
            for (int i = 0; i < layers.Length; i++)
            {
                if (layers[i].name == "UpperBody")
                {
                    upperIdx = i;
                    break;
                }
            }

            if (upperIdx < 0)
            {
                ctrl.AddLayer("UpperBody");
                layers = ctrl.layers;
                upperIdx = layers.Length - 1;
            }

            AnimatorControllerLayer upper = layers[upperIdx];
            upper.blendingMode = AnimatorLayerBlendingMode.Override;
            upper.defaultWeight = 0f;
            upper.avatarMask = mask;
            AnimatorStateMachine sm = upper.stateMachine;

            AnimatorState emptyState = null;
            AnimatorState attackState = null;
            foreach (ChildAnimatorState st in sm.states)
            {
                if (st.state.name == "Empty") emptyState = st.state;
                else if (st.state.name == "Zombie Attack") attackState = st.state;
            }

            if (emptyState == null)
            {
                emptyState = sm.AddState("Empty");
                sm.defaultState = emptyState;
            }
            if (attackState == null)
            {
                attackState = sm.AddState("Zombie Attack");
            }
            if (attackClip != null)
            {
                attackState.motion = attackClip;
                attackState.speed = 1.25f;
            }

            layers[upperIdx] = upper;
            ctrl.layers = layers;
            EditorUtility.SetDirty(ctrl);
            AssetDatabase.SaveAssets();
            return $"Configured ZombieUpperBodyMask ({allTransforms.Length} bones) and UpperBody layer on Zombie.controller.";
        }

        private static string ConfigureZombiePrefabAndRegisterNgo()
        {
            AnimatorController ctrl = AssetDatabase.LoadAssetAtPath<AnimatorController>(ZombieControllerPath);
            GameObject root = PrefabUtility.LoadPrefabContents(ZombiePrefabPath);
            if (root == null) return "ERR: Could not load Zombie.prefab contents.";

            Animator animator = root.GetComponent<Animator>();
            if (animator == null) animator = root.AddComponent<Animator>();
            animator.runtimeAnimatorController = ctrl;
            animator.applyRootMotion = false;
            animator.cullingMode = AnimatorCullingMode.AlwaysAnimate;

            NetworkObject netObj = root.GetComponent<NetworkObject>();
            if (netObj == null) netObj = root.AddComponent<NetworkObject>();
            NetworkTransform netTransform = root.GetComponent<NetworkTransform>();
            if (netTransform == null) netTransform = root.AddComponent<NetworkTransform>();
            netTransform.SyncPositionX = true;
            netTransform.SyncPositionY = true;
            netTransform.SyncPositionZ = true;
            netTransform.SyncRotAngleY = true;
            netTransform.SyncRotAngleX = false;
            netTransform.SyncRotAngleZ = false;
            netTransform.SyncScaleX = false;
            netTransform.SyncScaleY = false;
            netTransform.SyncScaleZ = false;
            netTransform.Interpolate = true;

            NavMeshAgent agent = root.GetComponent<NavMeshAgent>();
            if (agent == null) agent = root.AddComponent<NavMeshAgent>();
            agent.radius = 0.42f;
            agent.height = 1.85f;
            agent.baseOffset = 0f;
            agent.speed = 0.78f;
            agent.angularSpeed = 720f;
            agent.acceleration = 28f;
            agent.stoppingDistance = 0f;
            agent.autoBraking = false;
            agent.obstacleAvoidanceType = ObstacleAvoidanceType.HighQualityObstacleAvoidance;

            AudioSource[] existingSources = root.GetComponents<AudioSource>();
            AudioSource voiceSrc = existingSources.Length > 0 ? existingSources[0] : root.AddComponent<AudioSource>();
            voiceSrc.playOnAwake = false;
            voiceSrc.spatialBlend = 1.0f;
            AudioSource foleySrc = existingSources.Length > 1 ? existingSources[1] : root.AddComponent<AudioSource>();
            foleySrc.playOnAwake = false;
            foleySrc.spatialBlend = 1.0f;

            PveZombieController controller = root.GetComponent<PveZombieController>();
            if (controller == null) controller = root.AddComponent<PveZombieController>();
            var soCtrl = new SerializedObject(controller);
            soCtrl.FindProperty("_maxHealth").floatValue = 100f;
            soCtrl.FindProperty("_walkSpeed").floatValue = 0.78f;
            soCtrl.FindProperty("_fastRunSpeed").floatValue = 5.45f;
            soCtrl.FindProperty("_playerStrikeDamage").floatValue = 7.0f;
            soCtrl.FindProperty("_grabTickDamage").floatValue = 2.5f;
            soCtrl.FindProperty("_attackCooldown").floatValue = 1.15f;
            BindZombieSfxArrays(soCtrl);
            soCtrl.ApplyModifiedPropertiesWithoutUndo();

            // Clean any stray root collider so anatomical hitboxes receive bullets cleanly without being shielded
            foreach (Collider oldRootCol in root.GetComponents<Collider>())
            {
                Object.DestroyImmediate(oldRootCol);
            }

            int limbCount = MountFullBodyZombieHitboxes(root, controller);

            PrefabUtility.SaveAsPrefabAsset(root, ZombiePrefabPath);
            PrefabUtility.UnloadPrefabContents(root);

            // Register Zombie.prefab into DefaultNetworkPrefabs asset
            GameObject savedPrefab = AssetDatabase.LoadAssetAtPath<GameObject>(ZombiePrefabPath);
            NetworkPrefabsList npList = AssetDatabase.LoadAssetAtPath<NetworkPrefabsList>(DefaultNetworkPrefabsPath);
            bool registered = false;
            if (npList != null && savedPrefab != null)
            {
                if (!npList.Contains(savedPrefab))
                {
                    npList.Add(new NetworkPrefab { Prefab = savedPrefab });
                    EditorUtility.SetDirty(npList);
                    AssetDatabase.SaveAssets();
                    registered = true;
                }
            }

            return $"Configured Zombie.prefab (hitboxes={limbCount}, culling=AlwaysAnimate, sfxWired=True, ngoAddedNow={registered}).";
        }

        private static int MountFullBodyZombieHitboxes(GameObject root, PveZombieController controller)
        {
            int mounted = 0;

            Transform headTf = FindChildRecursive(root.transform, "mixamorig5:Head");
            if (headTf != null)
            {
                SphereCollider sc = headTf.GetComponent<SphereCollider>();
                if (sc == null) sc = headTf.gameObject.AddComponent<SphereCollider>();
                sc.isTrigger = false;
                sc.radius = 0.21f;
                sc.center = new Vector3(0f, 0.08f, 0.02f);

                PveZombieHitbox hb = headTf.GetComponent<PveZombieHitbox>();
                if (hb == null) hb = headTf.gameObject.AddComponent<PveZombieHitbox>();
                hb.Configure(controller, ZombieHitZone.Head, 2.2f);
                mounted++;
            }

            (string bone, float radius, float height, Vector3 center, ZombieHitZone zone, float mult)[] specs =
            {
                ("mixamorig5:Spine1",       0.28f, 0.62f, new Vector3(0f, 0.06f, 0f), ZombieHitZone.Body, 1.20f),
                ("mixamorig5:Hips",         0.25f, 0.36f, new Vector3(0f, 0.03f, 0f), ZombieHitZone.Body, 1.00f),
                ("mixamorig5:LeftUpLeg",    0.13f, 0.44f, new Vector3(0f, 0.21f, 0f), ZombieHitZone.Limb, 0.85f),
                ("mixamorig5:RightUpLeg",   0.13f, 0.44f, new Vector3(0f, 0.21f, 0f), ZombieHitZone.Limb, 0.85f),
                ("mixamorig5:LeftLeg",      0.11f, 0.44f, new Vector3(0f, 0.22f, 0f), ZombieHitZone.Limb, 0.85f),
                ("mixamorig5:RightLeg",     0.11f, 0.44f, new Vector3(0f, 0.22f, 0f), ZombieHitZone.Limb, 0.85f),
                ("mixamorig5:LeftArm",      0.10f, 0.28f, new Vector3(0f, 0.13f, 0f), ZombieHitZone.Limb, 0.80f),
                ("mixamorig5:RightArm",     0.10f, 0.28f, new Vector3(0f, 0.13f, 0f), ZombieHitZone.Limb, 0.80f),
                ("mixamorig5:LeftForeArm",  0.09f, 0.26f, new Vector3(0f, 0.12f, 0f), ZombieHitZone.Limb, 0.80f),
                ("mixamorig5:RightForeArm", 0.09f, 0.26f, new Vector3(0f, 0.12f, 0f), ZombieHitZone.Limb, 0.80f)
            };

            for (int i = 0; i < specs.Length; i++)
            {
                Transform t = FindChildRecursive(root.transform, specs[i].bone);
                if (t == null) continue;

                CapsuleCollider cc = t.GetComponent<CapsuleCollider>();
                if (cc == null) cc = t.gameObject.AddComponent<CapsuleCollider>();
                cc.isTrigger = false;
                cc.direction = 1; // +Y axis along Mixamo bone
                cc.radius = specs[i].radius;
                cc.height = specs[i].height;
                cc.center = specs[i].center;

                PveZombieHitbox hb = t.GetComponent<PveZombieHitbox>();
                if (hb == null) hb = t.gameObject.AddComponent<PveZombieHitbox>();
                hb.Configure(controller, specs[i].zone, specs[i].mult);
                mounted++;
            }

            return mounted;
        }

        private static void BindZombieSfxArrays(SerializedObject soCtrl)
        {
            const string dir = "Assets/Audio/SFX/Zombies/";
            AudioClip[] LoadPool(params string[] files)
            {
                var list = new List<AudioClip>(files.Length);
                for (int i = 0; i < files.Length; i++)
                {
                    AudioClip c = AssetDatabase.LoadAssetAtPath<AudioClip>(dir + files[i]);
                    if (c != null) list.Add(c);
                }
                return list.ToArray();
            }

            void SetArray(string propName, AudioClip[] clips)
            {
                var prop = soCtrl.FindProperty(propName);
                if (prop == null) return;
                prop.arraySize = clips.Length;
                for (int i = 0; i < clips.Length; i++)
                {
                    prop.GetArrayElementAtIndex(i).objectReferenceValue = clips[i];
                }
            }

            var groans = LoadPool("sfx_zombie_groan_01.wav", "sfx_zombie_groan_02.wav", "sfx_zombie_groan_03.wav", "sfx_zombie_groan_04.wav");
            var screams = LoadPool("sfx_zombie_scream_01.wav", "sfx_zombie_scream_02.wav", "sfx_zombie_scream_03.wav");
            var chases = LoadPool("sfx_zombie_chase_01.wav", "sfx_zombie_chase_02.wav", "sfx_zombie_chase_03.wav");
            var attacks = LoadPool("sfx_zombie_attack_01.wav", "sfx_zombie_attack_02.wav", "sfx_zombie_attack_03.wav");
            var grabs = LoadPool("sfx_zombie_grab_01.wav", "sfx_zombie_grab_02.wav");
            var climbs = LoadPool("sfx_zombie_climb_01.wav", "sfx_zombie_climb_02.wav");
            var vaults = LoadPool("sfx_zombie_vault_01.wav", "sfx_zombie_vault_02.wav");
            var pains = LoadPool("sfx_zombie_pain_01.wav", "sfx_zombie_pain_02.wav");
            var deaths = LoadPool("sfx_zombie_death_01.wav", "sfx_zombie_death_02.wav", "sfx_zombie_death_03.wav");
            var walkSteps = LoadPool("sfx_zombie_step_walk_01.wav", "sfx_zombie_step_walk_02.wav");
            var runSteps = LoadPool("sfx_zombie_step_run_01.wav", "sfx_zombie_step_run_02.wav");
            var bashes = LoadPool("sfx_zombie_hangar_bash_01.wav", "sfx_zombie_hangar_bash_02.wav");

            if (groans.Length > 0) soCtrl.FindProperty("_groanClip").objectReferenceValue = groans[0];
            if (screams.Length > 0) soCtrl.FindProperty("_screamClip").objectReferenceValue = screams[0];
            if (attacks.Length > 0) soCtrl.FindProperty("_attackClip").objectReferenceValue = attacks[0];
            if (deaths.Length > 0) soCtrl.FindProperty("_deathClip").objectReferenceValue = deaths[0];

            SetArray("_groanClips", groans);
            SetArray("_screamClips", screams);
            SetArray("_chaseClips", chases);
            SetArray("_attackClips", attacks);
            SetArray("_grabClips", grabs);
            SetArray("_climbClips", climbs);
            SetArray("_vaultClips", vaults);
            SetArray("_painClips", pains);
            SetArray("_deathClips", deaths);
            SetArray("_walkStepClips", walkSteps);
            SetArray("_runStepClips", runSteps);
            SetArray("_hangarBashClips", bashes);
        }

        [MenuItem("Tools/SCORCHED/Configure Zombie Hitboxes, SFX & PVE Rain Wetness")]
        public static void ConfigureHitboxesSfxAndWetnessMenu()
        {
            AssetDatabase.Refresh(ImportAssetOptions.ForceUpdate);
            string pre = ConfigureZombiePrefabAndRegisterNgo();
            if (SceneManager.GetActiveScene().path != "Assets/Scenes/PVE Map.unity")
            {
                EditorSceneManager.OpenScene("Assets/Scenes/PVE Map.unity", OpenSceneMode.Single);
            }

            var storm = Object.FindAnyObjectByType<ScorchedNightStormController>();
            if (storm != null)
            {
                storm.ApplyRainWetness();
                EditorUtility.SetDirty(storm);
            }

            // Persist wet surface properties on PVE-exclusive MilitaryAirport & Extraction materials + TerrainLayers + storm ReflectionProbe
            GameObject probeObj = GameObject.Find("_PVEStormReflectionProbe");
            if (probeObj == null)
            {
                probeObj = new GameObject("_PVEStormReflectionProbe");
                if (storm != null) probeObj.transform.SetParent(storm.transform, false);
                probeObj.transform.position = new Vector3(-90f, 18f, -45f);
            }
            ReflectionProbe probe = probeObj.GetComponent<ReflectionProbe>();
            if (probe == null) probe = probeObj.AddComponent<ReflectionProbe>();
            probe.mode = ReflectionProbeMode.Realtime;
            probe.refreshMode = ReflectionProbeRefreshMode.ViaScripting;
            probe.timeSlicingMode = ReflectionProbeTimeSlicingMode.IndividualFaces;
            probe.resolution = 128;
            probe.size = new Vector3(760f, 180f, 540f);
            probe.clearFlags = ReflectionProbeClearFlags.Skybox;
            probe.intensity = 1.40f;
            EditorUtility.SetDirty(probeObj);

            // Also ensure Terrain layers save wet rain sheen cleanly for Edit + Play View
            int wetMatCount = 0;
            var seen = new HashSet<Material>();
            foreach (var r in Object.FindObjectsByType<Renderer>(FindObjectsInactive.Include))
            {
                if (r == null) continue;
                foreach (var m in r.sharedMaterials)
                {
                    if (m == null || !seen.Add(m)) continue;
                    string path = AssetDatabase.GetAssetPath(m);
                    if (string.IsNullOrEmpty(path) || !path.Contains("MilitaryAirport")) continue;
                    EditorUtility.SetDirty(m);
                    wetMatCount++;
                }
            }
            foreach (var t in Terrain.activeTerrains)
            {
                if (t == null || t.terrainData == null) continue;
                foreach (var tl in t.terrainData.terrainLayers)
                {
                    if (tl != null) EditorUtility.SetDirty(tl);
                }
            }

            EditorSceneManager.MarkSceneDirty(SceneManager.GetActiveScene());
            EditorSceneManager.SaveOpenScenes();
            AssetDatabase.SaveAssets();
            Debug.Log($"[PveZombieWiringTool] {pre} | Persisted {wetMatCount} wet PVE materials & storm ReflectionProbe.");
        }

        private static string BakeAndBindPveNavMesh()
        {
            string dir = Path.GetDirectoryName(PveNavMeshAssetPath);
            if (!string.IsNullOrEmpty(dir) && !Directory.Exists(dir))
            {
                Directory.CreateDirectory(dir);
            }

            Bounds bakeBounds = new Bounds(new Vector3(-90f, 0f, -80f), new Vector3(760f, 90f, 520f));
            var sources = new List<NavMeshBuildSource>();
            var markups = new List<NavMeshBuildMarkup>();

            // Collect physics colliders cleanly across airport buildings, hangars, crates, helideck & terrain
            NavMeshBuilder.CollectSources(
                bakeBounds,
                ~0,
                NavMeshCollectGeometry.PhysicsColliders,
                0,
                markups,
                sources);

            NavMeshBuildSettings settings = NavMesh.GetSettingsByID(0);
            settings.agentRadius = 0.45f;
            settings.agentHeight = 1.85f;
            settings.agentSlope = 45f;
            settings.agentClimb = 0.45f;

            NavMeshData built = NavMeshBuilder.BuildNavMeshData(settings, sources, bakeBounds, Vector3.zero, Quaternion.identity);
            if (built == null)
            {
                return "ERR: NavMeshBuilder.BuildNavMeshData returned null.";
            }

            NavMeshData existing = AssetDatabase.LoadAssetAtPath<NavMeshData>(PveNavMeshAssetPath);
            if (existing != null)
            {
                EditorUtility.CopySerialized(built, existing);
                Object.DestroyImmediate(built);
                EditorUtility.SetDirty(existing);
                built = existing;
            }
            else
            {
                AssetDatabase.CreateAsset(built, PveNavMeshAssetPath);
            }
            AssetDatabase.SaveAssets();

            GameObject managers = GameObject.Find("[SCORCHED_Managers]");
            if (managers != null)
            {
                PveNavMeshBinder binder = managers.GetComponent<PveNavMeshBinder>();
                if (binder == null) binder = managers.AddComponent<PveNavMeshBinder>();
                binder.NavMeshDataAsset = built;
                binder.UnregisterNavMesh();
                binder.RegisterNavMesh();
                EditorUtility.SetDirty(binder);
            }

            return $"Baked PVE NavMesh ({sources.Count} collider sources) -> '{PveNavMeshAssetPath}'.";
        }

        private static string WireFiveSpawnersAndDirector()
        {
            GameObject zombiePrefab = AssetDatabase.LoadAssetAtPath<GameObject>(ZombiePrefabPath);
            GameObject parent = GameObject.Find("_PVEZombieSpawners");
            if (parent == null)
            {
                parent = new GameObject("_PVEZombieSpawners");
            }

            // Remove old spawners cleanly for idempotent runs
            for (int i = parent.transform.childCount - 1; i >= 0; i--)
            {
                Object.DestroyImmediate(parent.transform.GetChild(i).gameObject);
            }

            // 5 Red-Mark Perimeter Spawner Positions matching Image 1
            (string name, Vector3 pos, Vector3 lookAt)[] marks =
            {
                ("ZombieSpawner_1_EntranceGate",   new Vector3(-110.00f, -13.15f,  82.00f), new Vector3(-110f, -13f,   0f)),
                ("ZombieSpawner_2_HelideckCurve",  new Vector3(-288.00f, -13.50f,  75.00f), new Vector3(-218f, -13f,  25f)),
                ("ZombieSpawner_3_EastRunway",     new Vector3( 212.00f, -13.10f, -125.80f), new Vector3(114f,  -13f, -67f)),
                ("ZombieSpawner_4_WestRunway",     new Vector3(-390.00f, -13.09f, -125.80f), new Vector3(-218f, -13f, -77f)),
                ("ZombieSpawner_5_FuelSiloCurve",  new Vector3( -12.00f, -13.18f,  65.00f), new Vector3( -98f, -13f, -75f))
            };

            var spawnTransforms = new List<Transform>(marks.Length);
            var sb = new StringBuilder();
            for (int i = 0; i < marks.Length; i++)
            {
                Vector3 pos = marks[i].pos;
                if (NavMesh.SamplePosition(pos, out NavMeshHit hit, 12.0f, NavMesh.AllAreas))
                {
                    pos = hit.position;
                }

                var go = new GameObject(marks[i].name);
                go.transform.SetParent(parent.transform, false);
                go.transform.position = pos;

                Vector3 lookDir = marks[i].lookAt - pos;
                lookDir.y = 0f;
                if (lookDir.sqrMagnitude > 0.01f)
                {
                    go.transform.rotation = Quaternion.LookRotation(lookDir.normalized, Vector3.up);
                }

                spawnTransforms.Add(go.transform);
                sb.AppendLine($"  {marks[i].name} @ {pos}");
            }

            GameObject managers = GameObject.Find("[SCORCHED_Managers]");
            if (managers != null)
            {
                PveZombieDirector director = managers.GetComponent<PveZombieDirector>();
                if (director == null) director = managers.AddComponent<PveZombieDirector>();
                director.Configure(zombiePrefab, spawnTransforms);
                EditorUtility.SetDirty(director);
            }

            EditorUtility.SetDirty(parent);
            return $"Wired {spawnTransforms.Count} Zombie Spawners & PveZombieDirector:\n{sb}";
        }

        [MenuItem("Tools/SCORCHED/Apply PVE Horror Polish (Eyes, Fog, 60s Prep)")]
        public static void ApplyPveHorrorPolishMenu()
        {
            Debug.Log(ApplyPveHorrorPolish());
        }

        public static string ApplyPveHorrorPolish()
        {
            const int size = 1024;
            var tex = new Texture2D(size, size, TextureFormat.RGBA32, false);
            var pixels = new Color[size * size];
            for (int i = 0; i < pixels.Length; i++) pixels[i] = new Color(0f, 0f, 0f, 1f);

            // Right eye (open eyeball UV = 0.2091, 0.4097) + Left eye (scarred eyelid slit UV = 0.2727, 0.6824)
            const float rU = 0.2091f, rV = 0.4097f;
            const float lU = 0.2727f, lV = 0.6824f;

            for (int y = 0; y < size; y++)
            {
                float v = (y + 0.5f) / size;
                for (int x = 0; x < size; x++)
                {
                    float u = (x + 0.5f) / size;

                    float drU = (u - rU) / 0.0155f;
                    float drV = (v - rV) / 0.0145f;
                    float dr2 = drU * drU + drV * drV;
                    float glowR = dr2 < 1.0f ? Mathf.Pow(1.0f - Mathf.Sqrt(dr2), 1.45f) : 0f;

                    float dlU = (u - lU) / 0.0068f;
                    float dlV = (v - lV) / 0.0036f;
                    float dl2 = dlU * dlU + dlV * dlV;
                    float glowL = dl2 < 1.0f ? Mathf.Pow(1.0f - Mathf.Sqrt(dl2), 1.35f) * 0.95f : 0f;

                    float intensity = Mathf.Clamp01(Mathf.Max(glowR, glowL));
                    if (intensity > 0.002f)
                    {
                        Color c = Color.Lerp(new Color(0.85f, 0.72f, 0.04f, 1f), new Color(1.0f, 0.96f, 0.38f, 1f), intensity * intensity);
                        pixels[y * size + x] = c * intensity;
                        pixels[y * size + x].a = 1f;
                    }
                }
            }

            tex.SetPixels(pixels);
            tex.Apply();

            const string emissionRelPath = "Assets/Models/Zombies/Ch10_1001_Emission.png";
            File.WriteAllBytes(Path.GetFullPath(emissionRelPath), tex.EncodeToPNG());
            Object.DestroyImmediate(tex);

            AssetDatabase.ImportAsset(emissionRelPath, ImportAssetOptions.ForceUpdate);
            var ti = AssetImporter.GetAtPath(emissionRelPath) as TextureImporter;
            if (ti != null)
            {
                ti.sRGBTexture = true;
                ti.alphaSource = TextureImporterAlphaSource.None;
                ti.wrapMode = TextureWrapMode.Clamp;
                ti.mipmapEnabled = true;
                ti.maxTextureSize = 1024;
                ti.SaveAndReimport();
            }

            const string matPath = "Assets/Models/Zombies/Zombie 1 top.mat";
            var topMat = AssetDatabase.LoadAssetAtPath<Material>(matPath);
            var emTex = AssetDatabase.LoadAssetAtPath<Texture2D>(emissionRelPath);
            if (topMat != null && emTex != null)
            {
                topMat.SetTexture("_EmissionMap", emTex);
                topMat.SetColor("_EmissionColor", new Color(2.45f, 2.15f, 0.22f, 1f));
                topMat.EnableKeyword("_EMISSION");
                topMat.globalIlluminationFlags = MaterialGlobalIlluminationFlags.RealtimeEmissive;
                EditorUtility.SetDirty(topMat);
            }

            // Update Zombie.prefab lessened swarm damage & calibrated walk/run speeds cleanly
            GameObject prefabRoot = PrefabUtility.LoadPrefabContents(ZombiePrefabPath);
            if (prefabRoot != null)
            {
                var pAgent = prefabRoot.GetComponent<NavMeshAgent>();
                if (pAgent != null) pAgent.speed = 0.78f;
                var pCtrl = prefabRoot.GetComponent<PveZombieController>();
                if (pCtrl != null)
                {
                    var soCtrl = new SerializedObject(pCtrl);
                    soCtrl.FindProperty("_walkSpeed").floatValue = 0.78f;
                    soCtrl.FindProperty("_fastRunSpeed").floatValue = 5.45f;
                    soCtrl.FindProperty("_playerStrikeDamage").floatValue = 7.0f;
                    soCtrl.FindProperty("_grabTickDamage").floatValue = 2.5f;
                    soCtrl.FindProperty("_attackCooldown").floatValue = 1.15f;
                    soCtrl.ApplyModifiedPropertiesWithoutUndo();
                }
                PrefabUtility.SaveAsPrefabAsset(prefabRoot, ZombiePrefabPath);
                PrefabUtility.UnloadPrefabContents(prefabRoot);
            }

            if (SceneManager.GetActiveScene().path != "Assets/Scenes/PVE Map.unity")
            {
                EditorSceneManager.OpenScene("Assets/Scenes/PVE Map.unity", OpenSceneMode.Single);
            }

            var haz = Object.FindAnyObjectByType<HeatwaveHazardManager>(FindObjectsInactive.Include);
            if (haz != null)
            {
                var soHaz = new SerializedObject(haz);
                soHaz.FindProperty("_pveInitialPrepDuration").floatValue = 60.0f;
                soHaz.FindProperty("_pveSubsequentPrepDuration").floatValue = 60.0f;
                soHaz.FindProperty("_pveDefenseDuration").floatValue = 120.0f;
                soHaz.ApplyModifiedPropertiesWithoutUndo();
                EditorUtility.SetDirty(haz);
            }

            var vf = Object.FindAnyObjectByType<PureVolumetricFog>(FindObjectsInactive.Include);
            if (vf != null)
            {
                var soVf = new SerializedObject(vf);
                soVf.FindProperty("density").floatValue = 0.0115f;
                soVf.FindProperty("groundFogHeight").floatValue = 18.0f;
                soVf.FindProperty("topSoftness").floatValue = 8.0f;
                soVf.FindProperty("nearFadeDistance").floatValue = 9.0f;
                soVf.FindProperty("maximumFogDistance").floatValue = 280.0f;
                soVf.FindProperty("noiseCoverage").floatValue = 0.58f;
                soVf.ApplyModifiedPropertiesWithoutUndo();
                vf.Refresh();
                EditorUtility.SetDirty(vf);
            }

            var nsc = Object.FindAnyObjectByType<ScorchedNightStormController>(FindObjectsInactive.Include);
            if (nsc != null)
            {
                var soNsc = new SerializedObject(nsc);
                soNsc.FindProperty("_stormFogDensity").floatValue = 0.0052f;
                soNsc.ApplyModifiedPropertiesWithoutUndo();
                EditorUtility.SetDirty(nsc);
            }

            AssetDatabase.SaveAssets();
            EditorSceneManager.SaveScene(SceneManager.GetActiveScene());
            return "Applied glowing zombie eyes, denser storm fog, and 60s PVE prep.";
        }

        [MenuItem("Tools/SCORCHED/Verify PVE Horror Polish")]
        public static void VerifyPveHorrorPolishMenu()
        {
            var sb = new StringBuilder();
            bool ok = true;

            // 1. Capture Zombie face close-up in dark lighting to verify pair of glowing eyes visually
            var zPrefab = AssetDatabase.LoadAssetAtPath<GameObject>(ZombiePrefabPath);
            if (zPrefab != null)
            {
                var inst = Object.Instantiate(zPrefab, new Vector3(0f, 500f, 0f), Quaternion.identity);
                foreach (var s in inst.GetComponentsInChildren<SkinnedMeshRenderer>(true))
                {
                    s.updateWhenOffscreen = true;
                }
                Transform headBone = null;
                foreach (var t in inst.GetComponentsInChildren<Transform>(true))
                    if (t.name.Contains("Head") && !t.name.Contains("End")) { headBone = t; break; }

                if (headBone != null)
                {
                    var camGo = new GameObject("_TempEyeCam");
                    var cam = camGo.AddComponent<Camera>();
                    cam.backgroundColor = new Color(0.015f, 0.02f, 0.03f, 1f);
                    cam.clearFlags = CameraClearFlags.SolidColor;
                    cam.fieldOfView = 35f;
                    cam.nearClipPlane = 0.05f;
                    cam.farClipPlane = 20f;
                    cam.allowHDR = true;
                    Vector3 faceTarget = headBone.TransformPoint(new Vector3(0f, 0.10f, 0.10f));
                    camGo.transform.position = headBone.TransformPoint(new Vector3(0f, 0.08f, 0.55f));
                    camGo.transform.LookAt(faceTarget, headBone.up);

                    var lightGo = new GameObject("_TempFaceLight");
                    var l = lightGo.AddComponent<Light>();
                    l.type = LightType.Directional;
                    l.intensity = 0.45f;
                    lightGo.transform.rotation = Quaternion.LookRotation((faceTarget - camGo.transform.position).normalized);

                    var rt = new RenderTexture(512, 512, 24);
                    cam.targetTexture = rt;
                    cam.Render();
                    RenderTexture.active = rt;
                    var tex = new Texture2D(512, 512, TextureFormat.RGB24, false);
                    tex.ReadPixels(new Rect(0, 0, 512, 512), 0, 0);
                    tex.Apply();
                    File.WriteAllBytes(@"C:\Users\JM\.gemini\antigravity\brain\a36b9384-20ca-483a-b0fc-07b4e8403a64\scratch\zombie_face_after.png", tex.EncodeToPNG());
                    RenderTexture.active = null;
                    cam.targetTexture = null;
                    Object.DestroyImmediate(rt);
                    Object.DestroyImmediate(tex);
                    Object.DestroyImmediate(lightGo);
                    Object.DestroyImmediate(camGo);
                }
                Object.DestroyImmediate(inst);
            }

            // 2. Check Emission material
            var topMat = AssetDatabase.LoadAssetAtPath<Material>("Assets/Models/Zombies/Zombie 1 top.mat");
            bool emOk = topMat != null && topMat.IsKeywordEnabled("_EMISSION") && topMat.GetTexture("_EmissionMap") != null;
            sb.AppendLine($"ZombieEyeMaterial: emissionEnabled={topMat?.IsKeywordEnabled("_EMISSION")}, map={(topMat?.GetTexture("_EmissionMap")?.name ?? "null")}, ok={emOk}");
            if (!emOk) ok = false;

            // 3. Check PVE 60s Prep + Fog
            var haz = Object.FindAnyObjectByType<HeatwaveHazardManager>(FindObjectsInactive.Include);
            var vf = Object.FindAnyObjectByType<PureVolumetricFog>(FindObjectsInactive.Include);
            var nsc = Object.FindAnyObjectByType<ScorchedNightStormController>(FindObjectsInactive.Include);
            float prepSec = haz != null ? new SerializedObject(haz).FindProperty("_pveInitialPrepDuration").floatValue : -1f;
            float vfDens = vf != null ? new SerializedObject(vf).FindProperty("density").floatValue : -1f;
            float vfNear = vf != null ? new SerializedObject(vf).FindProperty("nearFadeDistance").floatValue : -1f;
            float expFog = nsc != null ? new SerializedObject(nsc).FindProperty("_stormFogDensity").floatValue : -1f;
            bool sceneOk = Mathf.Abs(prepSec - 60f) < 0.1f && vfDens >= 0.01f && expFog >= 0.004f;
            sb.AppendLine($"PVE_SceneConfig: initPrep={prepSec:F0}s, volFogDensity={vfDens:F4}, volNearFade={vfNear:F1}, stormExpFog={expFog:F4}, ok={sceneOk}");
            if (!sceneOk) ok = false;

            // 4. Verify EVERY PveMapSpawns slot lands inside an intact hangar ShadeZoneBuilding with roof cover and zero obstruction
            ShadeZoneBuilding.RefreshRegistryOrder();
            var rosterField = typeof(Scorched.Player.TacticalSpawnManager).GetField("PveMapSpawns", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static);
            var roster = rosterField?.GetValue(null) as Scorched.Player.SpawnPointData[];
            int spTotal = roster != null ? roster.Length : 0;
            int spInsideHangar = 0;
            if (roster != null)
            {
                for (int i = 0; i < roster.Length; i++)
                {
                    Vector3 snapped = Scorched.Player.TacticalSpawnManager.SnapToFloor(roster[i].Position);
                    Vector3 probe = snapped + Vector3.up * 0.9f;
                    bool inAnyHangar = false;
                    foreach (var shade in ShadeZoneBuilding.AllShades)
                    {
                        if (shade != null && !shade.IsDestroyed && shade.ContainsWorldPoint(probe) && shade.VerifyOverheadCover(probe))
                        {
                            inAnyHangar = true;
                            break;
                        }
                    }
                    bool clear = !Physics.CheckCapsule(snapped + Vector3.up * 0.65f, snapped + Vector3.up * 1.75f, 0.38f, ~((1 << 2) | (1 << 3)), QueryTriggerInteraction.Ignore);
                    if (inAnyHangar && clear) spInsideHangar++;
                    else sb.AppendLine($"  SPAWN FAIL [{i}] {roster[i].Position} -> snapped={snapped}, inHangar={inAnyHangar}, clear={clear}");
                }
            }
            bool spawnsOk = spTotal >= 4 && spInsideHangar == spTotal;
            sb.AppendLine($"HangarSpawns: insideAndClear={spInsideHangar}/{spTotal}, ok={spawnsOk}");
            if (!spawnsOk) ok = false;

            sb.AppendLine(ok ? "PVE_HORROR_EDITMODE_PASS" : "PVE_HORROR_EDITMODE_FAIL");
            Debug.Log(sb.ToString());
        }

        [MenuItem("Tools/SCORCHED/QA/Step1 Host PVE")]
        public static void QaStep1HostPve()
        {
            var menu = Object.FindAnyObjectByType<Scorched.UI.MainMenuUIManager>();
            if (menu == null) { Debug.LogError("QA_STEP1: menu null"); return; }
            var flags = System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance;
            var pveBtn = typeof(Scorched.UI.MainMenuUIManager).GetField("_btnModePvE", flags)?.GetValue(menu) as UnityEngine.UI.Button;
            pveBtn?.onClick.Invoke();
            foreach (var btn in Resources.FindObjectsOfTypeAll<UnityEngine.UI.Button>())
            {
                if (btn != null && btn.name == "Btn_HostDeploy")
                {
                    btn.onClick.Invoke();
                    Debug.Log("QA_STEP1: CLICKED_PVE_AND_HOST_LAN");
                    return;
                }
            }
            Debug.LogError("QA_STEP1: Btn_HostDeploy not found");
        }

        [MenuItem("Tools/SCORCHED/QA/Step2 Launch PVE")]
        public static void QaStep2LaunchPve()
        {
            var matchMgr = Scorched.Combat.NetworkMatchManager.Instance;
            matchMgr?.SetLocalReady(true);
            var menu = Object.FindAnyObjectByType<Scorched.UI.MainMenuUIManager>();
            if (menu == null) { Debug.LogError("QA_STEP2: menu null"); return; }
            var flags = System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance;
            var startBtn = typeof(Scorched.UI.MainMenuUIManager).GetField("_roomStartMatchBtn", flags)?.GetValue(menu) as UnityEngine.UI.Button;
            if (startBtn == null) { Debug.LogError("QA_STEP2: _roomStartMatchBtn null"); return; }
            startBtn.interactable = true;
            startBtn.onClick.Invoke();
            Debug.Log("QA_STEP2: READY_AND_LAUNCHED");
        }

        [MenuItem("Tools/SCORCHED/QA/Step3 Verify PVE Horror Runtime")]
        public static void QaStep3VerifyPveHorrorRuntime()
        {
            var sb = new StringBuilder();
            bool ok = true;

            var nm = NetworkManager.Singleton;
            var playerObj = nm?.LocalClient?.PlayerObject;
            var haz = HeatwaveHazardManager.Instance;
            var zDir = PveZombieDirector.Instance;
            var vf = Object.FindAnyObjectByType<PureVolumetricFog>(FindObjectsInactive.Include);

            if (playerObj == null || haz == null || zDir == null)
            {
                Debug.LogError($"QA_STEP3_NOT_READY: player={playerObj != null}, haz={haz != null}, zDir={zDir != null}");
                return;
            }

            var thermal = playerObj.GetComponent<PlayerThermalController>();
            var health = playerObj.GetComponent<Scorched.Player.PlayerHealthController>();
            var cc = playerObj.GetComponent<CharacterController>();

            // 1. Verify initial 1-minute Prep (60s)
            float rem = haz.TimeUntilNextPhase;
            bool prepOk = haz.CurrentMatchPhase == MatchPhase.GraceWindow && rem > 35f && rem <= 60.5f;
            sb.AppendLine($"PrepTimer: phase={haz.CurrentMatchPhase}, rem={rem:F1}s, ok={prepOk}");
            if (!prepOk) ok = false;

            // 2. Verify player naturally spawned INSIDE an intact hangar!
            thermal.CheckShadeStatus();
            Vector3 pPos = playerObj.transform.position;
            bool spawnInHangar = thermal.IsInShade && thermal.CurrentShadeZone != null && !thermal.CurrentShadeZone.IsDestroyed;
            Vector3 testSnap = Scorched.Player.TacticalSpawnManager.SnapToFloor(new Vector3(-224.20f, -12.93f, -172.22f));
            string rayColInfo = Physics.Raycast(new Vector3(pPos.x, -8.9f, pPos.z), Vector3.down, out var rh1, 25f, ~0, QueryTriggerInteraction.Ignore)
                ? $"{rh1.collider.name}@{rh1.point:F2}(trig={rh1.collider.isTrigger})"
                : "NONE";
            string skyColInfo = Physics.Raycast(new Vector3(pPos.x, 50f, pPos.z), Vector3.down, out var rh2, 100f, ~0, QueryTriggerInteraction.Ignore)
                ? $"{rh2.collider.name}@{rh2.point:F2}"
                : "NONE";
            sb.AppendLine($"PlayerSpawn: pos={pPos:F2}, snapTest={testSnap:F2}, rayDown={rayColInfo}, skyDown={skyColInfo}, shaderComp={UnityEditor.ShaderUtil.anythingCompiling}, inShade={thermal.IsInShade}, hangar='{(thermal.CurrentShadeZone != null ? thermal.CurrentShadeZone.BuildingDisplayName : "NONE")}', ok={spawnInHangar}");
            if (!spawnInHangar) ok = false;

            // 3. Verify denser fog runtime
            bool fogOk = vf != null && vf.isActiveAndEnabled && RenderSettings.fog && RenderSettings.fogDensity >= 0.003f;
            sb.AppendLine($"DenseFogRuntime: volActive={(vf != null && vf.isActiveAndEnabled)}, renderFogDensity={RenderSettings.fogDensity:F4}, ok={fogOk}");
            if (!fogOk) ok = false;

            // 4. Move player out into open dark storm fog & spawn zombies to verify Scream Propagation + setup visual eye-glow shot
            Vector3 roadPos = new Vector3(-110f, -13.15f, -20f);
            if (NavMesh.SamplePosition(roadPos, out NavMeshHit navRoad, 8f, NavMesh.AllAreas)) roadPos = navRoad.position;
            if (cc != null) cc.enabled = false;
            playerObj.transform.position = roadPos;
            playerObj.transform.rotation = Quaternion.Euler(0f, 0f, 0f);
            if (cc != null) cc.enabled = true;
            Physics.SyncTransforms();

            Vector3 fwd = playerObj.transform.forward;
            Vector3 spotterPos = roadPos + fwd * 20.0f;
            Vector3 buddy1Pos = spotterPos + Vector3.right * 14.0f;
            Vector3 buddy2Pos = spotterPos - Vector3.right * 18.0f;
            Vector3 farPos = spotterPos + fwd * 75.0f;

            if (NavMesh.SamplePosition(spotterPos, out var h0, 6f, NavMesh.AllAreas)) spotterPos = h0.position;
            if (NavMesh.SamplePosition(buddy1Pos, out var h1, 6f, NavMesh.AllAreas)) buddy1Pos = h1.position;
            if (NavMesh.SamplePosition(buddy2Pos, out var h2, 6f, NavMesh.AllAreas)) buddy2Pos = h2.position;
            if (NavMesh.SamplePosition(farPos, out var h3, 8f, NavMesh.AllAreas)) farPos = h3.position;

            var zSpotter = zDir.SpawnSingleZombieServer(spotterPos, Quaternion.LookRotation(-fwd));
            var zBuddy1 = zDir.SpawnSingleZombieServer(buddy1Pos, Quaternion.identity);
            var zBuddy2 = zDir.SpawnSingleZombieServer(buddy2Pos, Quaternion.identity);
            var zFar = zDir.SpawnSingleZombieServer(farPos, Quaternion.identity);

            zSpotter.AlertAndChasePlayer(health);
            bool screamOk = zSpotter.CurrentState == ZombieBehaviorState.ScreamAlert &&
                            zBuddy1.CurrentState == ZombieBehaviorState.ChaseRun &&
                            zBuddy2.CurrentState == ZombieBehaviorState.ChaseRun &&
                            zFar.CurrentState == ZombieBehaviorState.WalkToHangar;
            sb.AppendLine($"ScreamPropagation: spotter={zSpotter.CurrentState}, buddy1(14m)={zBuddy1.CurrentState}, buddy2(18m)={zBuddy2.CurrentState}, far(75m)={zFar.CurrentState}, ok={screamOk}");
            if (!screamOk) ok = false;

            sb.AppendLine(ok ? "PVE_HORROR_RUNTIME_PASS" : "PVE_HORROR_RUNTIME_FAIL");
            Debug.Log(sb.ToString());
        }

        [MenuItem("Tools/SCORCHED/QA/Step4A Verify Shelter Recovery, Voice & Minimap")]
        public static void QaStep4AVerifyShelterVoiceMinimap()
        {
            var sb = new StringBuilder();
            bool ok = true;

            var nm = NetworkManager.Singleton;
            var playerObj = nm?.LocalClient?.PlayerObject;
            var haz = HeatwaveHazardManager.Instance;
            var zDir = PveZombieDirector.Instance;
            var mapUi = Scorched.UI.ScorchedTacticalMapUI.Instance;

            if (playerObj == null || haz == null || zDir == null || mapUi == null)
            {
                Debug.LogError($"QA_STEP4A_NOT_READY: player={playerObj != null}, haz={haz != null}, zDir={zDir != null}, mapUi={mapUi != null}");
                return;
            }

            var thermal = playerObj.GetComponent<PlayerThermalController>();
            var voice = playerObj.GetComponent<Scorched.Audio.ScorchedProximityVoiceChat>();
            var cc = playerObj.GetComponent<CharacterController>();
            var simTick = typeof(PlayerThermalController).GetMethod("SimulateThermalTick", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance);

            // 1. Test Shelter restores hyperthermia/hypothermia meter from 100% back down to 0% EVEN during HeatwaveActive zombie wave
            haz.SetPhaseAuthoritative(MatchPhase.HeatwaveActive, 1, 120f);
            Vector3 roadPos = new Vector3(-110f, -13.1f, -20f);
            if (NavMesh.SamplePosition(roadPos, out var navR, 8f, NavMesh.AllAreas)) roadPos = navR.position;
            if (cc != null) cc.enabled = false;
            playerObj.transform.position = roadPos;
            if (cc != null) cc.enabled = true;
            Physics.SyncTransforms();
            thermal.CheckShadeStatus();

            for (int i = 0; i < 16; i++) simTick.Invoke(thermal, new object[] { 0.5f }); // 8s outside -> hits 100%
            float expoOutside = thermal.HeatExposure;

            // Step into Hangar #7 (or #0) and verify shelter drains exposure back to 0% during zombie wave
            var hangar = ShadeZoneBuilding.AllShades[0];
            Vector3 insideHangar = new Vector3(hangar.TriggerVolume.bounds.center.x, hangar.TriggerVolume.bounds.min.y + 0.2f, hangar.TriggerVolume.bounds.center.z);
            if (cc != null) cc.enabled = false;
            playerObj.transform.position = insideHangar;
            if (cc != null) cc.enabled = true;
            Physics.SyncTransforms();
            thermal.CheckShadeStatus();
            bool inShelter = thermal.IsInShade;

            for (int i = 0; i < 16; i++) simTick.Invoke(thermal, new object[] { 0.5f }); // 8s inside shelter -> -15/s drains 100% -> 0%
            float expoRestored = thermal.HeatExposure;
            bool shelterRestoreOk = expoOutside >= 99.5f && inShelter && expoRestored <= 0.1f;
            sb.AppendLine($"ShelterRestore: outside={expoOutside:F1}%, inShade={inShelter}, afterInside={expoRestored:F1}%, ok={shelterRestoreOk}");
            if (!shelterRestoreOk) ok = false;

            // 2. Test Zombies hear Proximity Voice Chat (spawn unalerted zombie 16m behind player out of sight cone & close radius)
            if (cc != null) cc.enabled = false;
            playerObj.transform.position = roadPos;
            playerObj.transform.rotation = Quaternion.Euler(0f, 0f, 0f);
            if (cc != null) cc.enabled = true;
            Physics.SyncTransforms();

            Vector3 behindPos = roadPos - playerObj.transform.forward * 16.0f;
            if (NavMesh.SamplePosition(behindPos, out var hBehind, 6f, NavMesh.AllAreas)) behindPos = hBehind.position;
            // Facing away from player so zombie cannot spot player via forward cone and is >9m close awareness
            var zListener = zDir.SpawnSingleZombieServer(behindPos, Quaternion.Euler(0f, 180f, 0f));
            var preVoiceState = zListener.CurrentState;

            if (voice != null)
            {
                voice.SetProximityChatEnabled(true);
                var noiseTimeField = typeof(Scorched.Audio.ScorchedProximityVoiceChat).GetField("_lastZombieVoiceNoiseTime", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance);
                if (noiseTimeField != null) noiseTimeField.SetValue(voice, -10f);

                // Build an authentic encoded G.711 mu-Law speech packet and send it through SubmitVoicePacketServerRpc!
                byte[] voicePkt = new byte[Scorched.Audio.ScorchedProximityVoiceChat.ChunkSamples];
                for (int k = 0; k < voicePkt.Length; k++)
                    voicePkt[k] = Scorched.Audio.ScorchedProximityVoiceChat.EncodeMuLawSample(0.45f * Mathf.Sin(k * 0.12f));
                var rpcMethod = typeof(Scorched.Audio.ScorchedProximityVoiceChat).GetMethod("SubmitVoicePacketServerRpc", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance);
                rpcMethod?.Invoke(voice, new object[] { voicePkt });
            }

            var postVoiceState = zListener.CurrentState;
            bool voiceHeardOk = preVoiceState == ZombieBehaviorState.WalkToHangar &&
                                (postVoiceState == ZombieBehaviorState.ScreamAlert || postVoiceState == ZombieBehaviorState.ChaseRun);
            sb.AppendLine($"VoiceHeardByZombies: pre={preVoiceState}, post={postVoiceState}, ok={voiceHeardOk}");
            if (!voiceHeardOk) ok = false;

            // 3. Verify Minimap live marker tracking
            mapUi.SetExpanded(false);
            mapUi.SendMessage("RefreshMapMarkers");
            bool minimapOk = !mapUi.IsMapExpanded && mapUi.RenderedHangarCount == 11 && mapUi.RenderedPlayerCount >= 1 && mapUi.RenderedZombieCount >= 1;
            sb.AppendLine($"MinimapLive: hangars={mapUi.RenderedHangarCount}, players={mapUi.RenderedPlayerCount}, zombies={mapUi.RenderedZombieCount}, ok={minimapOk}");
            if (!minimapOk) ok = false;

            sb.AppendLine(ok ? "QA_STEP4A_PASS" : "QA_STEP4A_FAIL");
            Debug.Log(sb.ToString());
        }

        [MenuItem("Tools/SCORCHED/QA/Step4B Open Full Tactical Map")]
        public static void QaStep4BOpenFullMap()
        {
            var mapUi = Scorched.UI.ScorchedTacticalMapUI.Instance;
            if (mapUi == null) { Debug.LogError("QA_STEP4B: mapUi null"); return; }
            mapUi.SetExpanded(true);
            bool ok = mapUi.IsMapExpanded && mapUi.RenderedHangarCount == 11 && mapUi.RenderedPlayerCount >= 1 && mapUi.RenderedZombieCount >= 1;
            Debug.Log($"FullTacticalMap: expanded={mapUi.IsMapExpanded}, hangars={mapUi.RenderedHangarCount}, players={mapUi.RenderedPlayerCount}, zombies={mapUi.RenderedZombieCount}, {(ok ? "QA_STEP4B_PASS" : "QA_STEP4B_FAIL")}");
        }

        [MenuItem("Tools/SCORCHED/Bake PVE Google Satellite Map")]
        public static void BakePveSatelliteMapMenu()
        {
            Debug.Log(BakePveSatelliteMap());
        }

        public static string BakePveSatelliteMap()
        {
            if (SceneManager.GetActiveScene().path != "Assets/Scenes/PVE Map.unity")
            {
                EditorSceneManager.OpenScene("Assets/Scenes/PVE Map.unity", OpenSceneMode.Single);
            }

            ShadeZoneBuilding.RefreshRegistryOrder();
            var pads = Object.FindObjectsByType<Scorched.Inventory.ExtractionPadInteractable>(FindObjectsInactive.Include);

            // Compute square aerial coverage centered on airfield facilities (hangars + runway + helideck)
            float minX = -320f, maxX = 245f, minZ = -235f, maxZ = 215f;
            foreach (var s in ShadeZoneBuilding.AllShades)
            {
                if (s == null) continue;
                Vector3 p = s.transform.position;
                minX = Mathf.Min(minX, p.x - 85f);
                maxX = Mathf.Max(maxX, p.x + 85f);
                minZ = Mathf.Min(minZ, p.z - 85f);
                maxZ = Mathf.Max(maxZ, p.z + 85f);
            }
            foreach (var pad in pads)
            {
                if (pad == null) continue;
                Vector3 p = pad.transform.position;
                minX = Mathf.Min(minX, p.x - 75f);
                maxX = Mathf.Max(maxX, p.x + 75f);
                minZ = Mathf.Min(minZ, p.z - 75f);
                maxZ = Mathf.Max(maxZ, p.z + 75f);
            }

            float centerX = (minX + maxX) * 0.5f;
            float centerZ = (minZ + maxZ) * 0.5f;
            float halfExtent = Mathf.Max(maxX - minX, maxZ - minZ) * 0.5f;

            // Save & temporarily override fog and lighting for clean crisp Google Maps Satellite capture
            bool savedFog = RenderSettings.fog;
            var savedAmbientMode = RenderSettings.ambientMode;
            Color savedSky = RenderSettings.ambientSkyColor;
            Color savedEq = RenderSettings.ambientEquatorColor;
            Color savedGr = RenderSettings.ambientGroundColor;

            var vf = Object.FindAnyObjectByType<PureVolumetricFog>(FindObjectsInactive.Include);
            bool savedVfActive = vf != null && vf.gameObject.activeSelf;
            if (vf != null) vf.gameObject.SetActive(false);

            var nsc = Object.FindAnyObjectByType<ScorchedNightStormController>(FindObjectsInactive.Include);
            bool savedNscActive = nsc != null && nsc.gameObject.activeSelf;
            if (nsc != null) nsc.gameObject.SetActive(false);

            var dirLight = RenderSettings.sun != null ? RenderSettings.sun : Object.FindAnyObjectByType<Light>();
            bool savedLightActive = dirLight != null && dirLight.enabled;
            float savedInt = dirLight != null ? dirLight.intensity : 1f;
            Color savedCol = dirLight != null ? dirLight.color : Color.white;
            Quaternion savedRot = dirLight != null ? dirLight.transform.rotation : Quaternion.identity;

            RenderSettings.fog = false;
            RenderSettings.ambientMode = UnityEngine.Rendering.AmbientMode.Trilight;
            RenderSettings.ambientSkyColor = new Color(0.56f, 0.62f, 0.68f, 1f);
            RenderSettings.ambientEquatorColor = new Color(0.42f, 0.46f, 0.48f, 1f);
            RenderSettings.ambientGroundColor = new Color(0.28f, 0.30f, 0.28f, 1f);

            var satSunGo = new GameObject("_TempSatSun");
            var satSun = satSunGo.AddComponent<Light>();
            satSun.type = LightType.Directional;
            satSun.intensity = 1.95f;
            satSun.color = new Color(1.0f, 0.97f, 0.90f, 1f);
            satSun.shadows = LightShadows.Soft;
            satSunGo.transform.rotation = Quaternion.Euler(66f, -35f, 0f);
            if (dirLight != null) dirLight.enabled = false;

            const int res = 2048;
            var camGo = new GameObject("_TempSatCam");
            var cam = camGo.AddComponent<Camera>();
            cam.orthographic = true;
            cam.orthographicSize = halfExtent;
            cam.nearClipPlane = 1.0f;
            cam.farClipPlane = 450f;
            cam.clearFlags = CameraClearFlags.SolidColor;
            cam.backgroundColor = new Color(0.14f, 0.18f, 0.11f, 1f);
            camGo.transform.position = new Vector3(centerX, 200f, centerZ);
            camGo.transform.rotation = Quaternion.Euler(90f, 0f, 0f); // North = +Z (top of texture), East = +X (right)

            var rt = new RenderTexture(res, res, 24, RenderTextureFormat.ARGB32);
            cam.targetTexture = rt;
            cam.Render();
            RenderTexture.active = rt;
            var tex = new Texture2D(res, res, TextureFormat.RGB24, false);
            tex.ReadPixels(new Rect(0, 0, res, res), 0, 0);
            tex.Apply();

            RenderTexture.active = null;
            cam.targetTexture = null;
            Object.DestroyImmediate(rt);
            Object.DestroyImmediate(camGo);
            Object.DestroyImmediate(satSunGo);

            // Restore lighting, fog, and scene state cleanly
            if (dirLight != null)
            {
                dirLight.enabled = savedLightActive;
                dirLight.intensity = savedInt;
                dirLight.color = savedCol;
                dirLight.transform.rotation = savedRot;
            }
            RenderSettings.fog = savedFog;
            RenderSettings.ambientMode = savedAmbientMode;
            RenderSettings.ambientSkyColor = savedSky;
            RenderSettings.ambientEquatorColor = savedEq;
            RenderSettings.ambientGroundColor = savedGr;
            if (vf != null) vf.gameObject.SetActive(savedVfActive);
            if (nsc != null) nsc.gameObject.SetActive(savedNscActive);

            const string dirRel = "Assets/Resources/Maps";
            if (!Directory.Exists(dirRel)) Directory.CreateDirectory(dirRel);
            const string satPngRel = dirRel + "/PVE_SatelliteMap.png";
            const string boundsRel = dirRel + "/PVE_SatelliteBounds.txt";

            File.WriteAllBytes(Path.GetFullPath(satPngRel), tex.EncodeToPNG());
            Object.DestroyImmediate(tex);

            string boundsData = string.Format(
                System.Globalization.CultureInfo.InvariantCulture,
                "{0:F3},{1:F3},{2:F3}", centerX, centerZ, halfExtent);
            File.WriteAllText(Path.GetFullPath(boundsRel), boundsData);

            AssetDatabase.ImportAsset(satPngRel, ImportAssetOptions.ForceUpdate);
            AssetDatabase.ImportAsset(boundsRel, ImportAssetOptions.ForceUpdate);
            var satImporter = AssetImporter.GetAtPath(satPngRel) as TextureImporter;
            if (satImporter != null)
            {
                satImporter.sRGBTexture = true;
                satImporter.mipmapEnabled = true;
                satImporter.wrapMode = TextureWrapMode.Clamp;
                satImporter.anisoLevel = 4;
                satImporter.maxTextureSize = 2048;
                satImporter.SaveAndReimport();
            }
            AssetDatabase.SaveAssets();
            EditorSceneManager.SaveScene(SceneManager.GetActiveScene());
            return $"Baked Google Satellite Map ({res}x{res}) center=({centerX:F1}, {centerZ:F1}) half={halfExtent:F1} -> '{satPngRel}'.";
        }

        [MenuItem("Tools/SCORCHED/QA/Step5 Verify Final Updates")]
        public static void QaStep5VerifyFinalUpdates()
        {
            var sb = new StringBuilder();
            bool ok = true;

            var nm = NetworkManager.Singleton;
            var playerObj = nm?.LocalClient?.PlayerObject;
            var zDir = PveZombieDirector.Instance;
            var mapUi = Scorched.UI.ScorchedTacticalMapUI.Instance;
            var nmm = Scorched.Combat.NetworkMatchManager.Instance;

            if (playerObj == null || zDir == null || mapUi == null || nmm == null)
            {
                Debug.LogError($"QA_STEP5_NOT_READY: p={playerObj != null} zDir={zDir != null} map={mapUi != null} nmm={nmm != null}");
                return;
            }

            var health = playerObj.GetComponent<Scorched.Player.PlayerHealthController>();
            var cc = playerObj.GetComponent<CharacterController>();

            // 1. Check Solo, Duo, Trio, Squad PVE validity (1, 2, 3, 4 players all allowed!)
            var slotsField = typeof(Scorched.Combat.NetworkMatchManager).GetField("_roomSlots", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance);
            var modeField = typeof(Scorched.Combat.NetworkMatchManager).GetField("_currentGameMode", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance);
            var savedMode = (Scorched.Combat.GameMode)modeField.GetValue(nmm);
            var slots = slotsField.GetValue(nmm) as System.Collections.IList;
            int origCount = slots.Count;
            modeField.SetValue(nmm, Scorched.Combat.GameMode.PvE);
            bool[] validByCount = new bool[9];
            var slotType = slotsField.FieldType.GetGenericArguments()[0];
            while (slots.Count < 8) slots.Add(System.Activator.CreateInstance(slotType));
            validByCount[8] = nmm.IsPveRoomCountValid;
            while (slots.Count > 4) slots.RemoveAt(slots.Count - 1);
            validByCount[4] = nmm.IsPveRoomCountValid;
            while (slots.Count > 3) slots.RemoveAt(slots.Count - 1);
            validByCount[3] = nmm.IsPveRoomCountValid;
            while (slots.Count > 2) slots.RemoveAt(slots.Count - 1);
            validByCount[2] = nmm.IsPveRoomCountValid;
            while (slots.Count > 1) slots.RemoveAt(slots.Count - 1);
            validByCount[1] = nmm.IsPveRoomCountValid;
            while (slots.Count > origCount) slots.RemoveAt(slots.Count - 1);
            while (slots.Count < origCount) slots.Add(System.Activator.CreateInstance(slotType));
            modeField.SetValue(nmm, savedMode);
            bool squadCountsOk = validByCount[1] && validByCount[2] && validByCount[3] && validByCount[4] && validByCount[8];
            sb.AppendLine($"PvePlayerCounts: solo={validByCount[1]}, duo={validByCount[2]}, trio={validByCount[3]}, squad={validByCount[4]}, 8p={validByCount[8]}, ok={squadCountsOk}");
            if (!squadCountsOk) ok = false;

            // 2. Check lessened swarm damage + Grabbed Immunity from OTHER zombies!
            health.ResetVitalsForNewMatchAuthoritative();
            var zGrabber = zDir.SpawnSingleZombieServer(playerObj.transform.position + Vector3.forward * 2f, Quaternion.identity);
            var zOther = zDir.SpawnSingleZombieServer(playerObj.transform.position - Vector3.forward * 2f, Quaternion.identity);

            // Check normal ungrabbed strike damage (should be 7.0, NOT 18)
            var execStrike = typeof(PveZombieController).GetMethod("ExecutePendingStrikeImpact", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance);
            var pendingIsHangar = typeof(PveZombieController).GetField("_pendingStrikeIsHangar", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance);
            var chaseTargetField = typeof(PveZombieController).GetField("_chaseTarget", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance);
            pendingIsHangar.SetValue(zOther, false);
            chaseTargetField.SetValue(zOther, health);
            float hpBeforeStrike = health.CurrentHealthValue;
            execStrike.Invoke(zOther, null);
            float singleHitDmg = hpBeforeStrike - health.CurrentHealthValue;

            // Now zGrabber grabs player -> zOther MUST deal 0 dmg, while zGrabber tick deals 2.5 dmg!
            var grabIdField = typeof(PveZombieController).GetField("_zombieRuntimeId", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance);
            int grabberInstId = (int)grabIdField.GetValue(zGrabber);
            ulong grabberNetId = zGrabber.IsSpawned ? zGrabber.NetworkObjectId : 0UL;
            bool grabbed = health.TryBeginZombieGrabAuthoritative(grabberNetId, grabberInstId);

            float hpAtGrabStart = health.CurrentHealthValue;
            execStrike.Invoke(zOther, null); // Other zombie attempts strike while grabbed -> MUST be blocked!
            float hpAfterOther = health.CurrentHealthValue;

            health.ApplyZombieDamageServer(2.5f, grabberNetId, grabberInstId); // Grabbing zombie damage -> MUST apply!
            float hpAfterGrabber = health.CurrentHealthValue;
            health.EndZombieGrabAuthoritative(grantImmunity: false);

            bool grabProtOk = grabbed && Mathf.Approximately(singleHitDmg, 7.0f) &&
                              Mathf.Approximately(hpAfterOther, hpAtGrabStart) &&
                              Mathf.Approximately(hpAtGrabStart - hpAfterGrabber, 2.5f);
            sb.AppendLine($"SwarmAndGrabProt: singleHit={singleHitDmg:F1}, grabbed={grabbed}, otherDmgWhileGrabbed={(hpAtGrabStart - hpAfterOther):F1}, grabberDmg={(hpAfterOther - hpAfterGrabber):F1}, ok={grabProtOk}");
            if (!grabProtOk) ok = false;

            // 3. Check Glowing Yellow Eye material
            var topMat = AssetDatabase.LoadAssetAtPath<Material>("Assets/Models/Zombies/Zombie 1 top.mat");
            Color emCol = topMat != null ? topMat.GetColor("_EmissionColor") : Color.black;
            bool yellowOk = topMat != null && topMat.IsKeywordEnabled("_EMISSION") && emCol.r > 2.0f && emCol.g > 1.8f && emCol.b < 0.5f;
            sb.AppendLine($"YellowEyes: color={emCol:F2}, ok={yellowOk}");
            if (!yellowOk) ok = false;

            // 4. Check Satellite Map Loaded & Live Tracking
            mapUi.LoadSatelliteAssets();
            mapUi.SetExpanded(true);
            bool satOk = mapUi.HasSatelliteTexture && mapUi.IsMapExpanded && mapUi.RenderedHangarCount == 11 && mapUi.RenderedZombieCount >= 2;
            sb.AppendLine($"SatelliteMap: hasTex={mapUi.HasSatelliteTexture}, hangars={mapUi.RenderedHangarCount}, players={mapUi.RenderedPlayerCount}, zombies={mapUi.RenderedZombieCount}, ok={satOk}");
            if (!satOk) ok = false;

            // 5. Spawn a real NavMesh walker on the runway to measure real-time Walk & ChaseRun animation sync over real frames
            Vector3 runwayPos = new Vector3(-110f, -13.1f, -15f);
            if (NavMesh.SamplePosition(runwayPos, out var rwHit, 8f, NavMesh.AllAreas)) runwayPos = rwHit.position;
            if (cc != null) cc.enabled = false;
            playerObj.transform.position = runwayPos + Vector3.back * 45f; // far enough so walker stays in WalkToHangar!
            if (cc != null) cc.enabled = true;
            var zRealWalker = zDir.SpawnSingleZombieServer(runwayPos, Quaternion.identity);
            s_qaRealWalker = zRealWalker;
            s_qaPlayerHealth = health;

            sb.AppendLine(ok ? "QA_STEP5A_PASS" : "QA_STEP5A_FAIL");
            Debug.Log(sb.ToString());
        }

        private static PveZombieController s_qaRealWalker;
        private static Scorched.Player.PlayerHealthController s_qaPlayerHealth;

        [MenuItem("Tools/SCORCHED/QA/Step5B Verify Real Walk Sync")]
        public static void QaStep5BVerifyRealWalkSync()
        {
            if (s_qaRealWalker == null) { Debug.LogError("QA_STEP5B: s_qaRealWalker null"); return; }
            var anim = s_qaRealWalker.GetComponentInChildren<Animator>(true);
            var agent = s_qaRealWalker.GetComponent<NavMeshAgent>();
            float vel = agent != null ? new Vector3(agent.velocity.x, 0f, agent.velocity.z).magnitude : 0f;
            float animSpd = anim != null ? anim.speed : 0f;
            float stride = animSpd > 0.01f ? vel / animSpd : 0f;
            bool ok = s_qaRealWalker.CurrentState == ZombieBehaviorState.WalkToHangar &&
                      vel >= 0.65f && vel <= 0.90f &&
                      Mathf.Abs(stride - 0.337f) < 0.05f;
            Debug.Log($"RealWalkSync: state={s_qaRealWalker.CurrentState}, vel={vel:F3} m/s, animSpd={animSpd:F2}x, footStride={stride:F3} m/s, {(ok ? "QA_STEP5B_PASS" : "QA_STEP5B_FAIL")}");
            if (s_qaPlayerHealth != null) s_qaRealWalker.AlertAndChasePlayer(s_qaPlayerHealth);
        }

        [MenuItem("Tools/SCORCHED/QA/Step5C Verify Real Run Sync")]
        public static void QaStep5CVerifyRealRunSync()
        {
            if (s_qaRealWalker == null) { Debug.LogError("QA_STEP5C: s_qaRealWalker null"); return; }
            var anim = s_qaRealWalker.GetComponentInChildren<Animator>(true);
            var agent = s_qaRealWalker.GetComponent<NavMeshAgent>();
            float vel = agent != null ? new Vector3(agent.velocity.x, 0f, agent.velocity.z).magnitude : 0f;
            float animSpd = anim != null ? anim.speed : 0f;
            float stride = animSpd > 0.01f ? vel / animSpd : 0f;
            bool ok = s_qaRealWalker.CurrentState == ZombieBehaviorState.ChaseRun &&
                      vel >= 4.5f && vel <= 6.0f &&
                      Mathf.Abs(stride - 5.437f) < 0.35f;
            Debug.Log($"RealRunSync: state={s_qaRealWalker.CurrentState}, vel={vel:F3} m/s, animSpd={animSpd:F2}x, footStride={stride:F3} m/s, {(ok ? "QA_STEP5C_PASS" : "QA_STEP5C_FAIL")}");
        }

        [MenuItem("Tools/SCORCHED/QA/Analyze Zombie Walking & Run Animations")]
        public static void AnalyzeZombieAnimationsMenu()
        {
            var sb = new StringBuilder();
            var ac = AssetDatabase.LoadAssetAtPath<AnimatorController>(ZombieControllerPath);
            if (ac != null)
            {
                var sm = ac.layers[0].stateMachine;
                foreach (var st in sm.states)
                {
                    var clip = st.state.motion as AnimationClip;
                    sb.AppendLine($"ControllerState '{st.state.name}': speed={st.state.speed:F2}, clip={(clip != null ? clip.name : "null")}, len={(clip != null ? clip.length : 0):F3}s, loop={(clip != null && clip.isLooping)}, avgSpd={(clip != null ? clip.averageSpeed.ToString("F3") : "-")}, appSpd={(clip != null ? clip.apparentSpeed : 0):F3}, rootCurves={(clip != null && clip.hasRootCurves)}, motionCurves={(clip != null && clip.hasMotionCurves)}");
                }
            }

            string[] fbxPaths = { "Assets/Animations/Zombies/Walking.fbx", "Assets/Animations/Zombies/Fast Run.fbx" };
            var zPrefab = AssetDatabase.LoadAssetAtPath<GameObject>(ZombiePrefabPath);
            foreach (var fbxPath in fbxPaths)
            {
                var importer = AssetImporter.GetAtPath(fbxPath) as ModelImporter;
                if (importer != null)
                {
                    var clipDefs = importer.clipAnimations.Length > 0 ? importer.clipAnimations : importer.defaultClipAnimations;
                    foreach (var cd in clipDefs)
                    {
                        sb.AppendLine($"FBX '{Path.GetFileName(fbxPath)}' def '{cd.name}': loop={cd.loopTime}, lockRootPosXZ={cd.lockRootPositionXZ}, lockRootY={cd.lockRootHeightY}, cycleOffset={cd.cycleOffset:F2}, firstF={cd.firstFrame:F1}, lastF={cd.lastFrame:F1}");
                    }
                }

                AnimationClip clip = null;
                foreach (var obj in AssetDatabase.LoadAllAssetsAtPath(fbxPath))
                {
                    if (obj is AnimationClip c && !c.name.StartsWith("__preview__")) { clip = c; break; }
                }
                if (clip != null && zPrefab != null)
                {
                    var inst = Object.Instantiate(zPrefab, Vector3.zero, Quaternion.identity);
                    Transform leftFoot = FindChildRecursive(inst.transform, "mixamorig5:LeftFoot");
                    Transform rightFoot = FindChildRecursive(inst.transform, "mixamorig5:RightFoot");
                    Transform hips = FindChildRecursive(inst.transform, "mixamorig5:Hips");

                    const int N = 40;
                    float dt = clip.length / N;
                    var lStanceSpeeds = new List<float>();
                    var rStanceSpeeds = new List<float>();
                    float prevLY = 0, prevLZ = 0, prevRY = 0, prevRZ = 0;
                    float minFootY = float.MaxValue;
                    for (int i = 0; i <= N; i++)
                    {
                        clip.SampleAnimation(inst, i * dt);
                        if (leftFoot != null) minFootY = Mathf.Min(minFootY, leftFoot.position.y);
                        if (rightFoot != null) minFootY = Mathf.Min(minFootY, rightFoot.position.y);
                    }
                    float maxHipsZ = float.MinValue, minHipsZ = float.MaxValue;
                    for (int i = 0; i <= N; i++)
                    {
                        clip.SampleAnimation(inst, i * dt);
                        float lz = leftFoot != null ? leftFoot.position.z : 0f;
                        float ly = leftFoot != null ? leftFoot.position.y : 0f;
                        float rz = rightFoot != null ? rightFoot.position.z : 0f;
                        float ry = rightFoot != null ? rightFoot.position.y : 0f;
                        if (hips != null)
                        {
                            maxHipsZ = Mathf.Max(maxHipsZ, hips.position.z);
                            minHipsZ = Mathf.Min(minHipsZ, hips.position.z);
                        }
                        if (i > 0)
                        {
                            // While foot is near lowest floor stance, foot moves backward relative to root at -forwardSpeed
                            if (ly <= minFootY + 0.04f && prevLY <= minFootY + 0.04f)
                            {
                                float vz = (prevLZ - lz) / dt;
                                if (vz > 0.05f) lStanceSpeeds.Add(vz);
                            }
                            if (ry <= minFootY + 0.04f && prevRY <= minFootY + 0.04f)
                            {
                                float vz = (prevRZ - rz) / dt;
                                if (vz > 0.05f) rStanceSpeeds.Add(vz);
                            }
                        }
                        prevLY = ly; prevLZ = lz; prevRY = ry; prevRZ = rz;
                    }
                    float avgL = 0f; foreach (float v in lStanceSpeeds) avgL += v; if (lStanceSpeeds.Count > 0) avgL /= lStanceSpeeds.Count;
                    float avgR = 0f; foreach (float v in rStanceSpeeds) avgR += v; if (rStanceSpeeds.Count > 0) avgR /= rStanceSpeeds.Count;
                    float combined = (lStanceSpeeds.Count + rStanceSpeeds.Count) > 0
                        ? ((avgL * lStanceSpeeds.Count + avgR * rStanceSpeeds.Count) / (lStanceSpeeds.Count + rStanceSpeeds.Count))
                        : 0f;
                    sb.AppendLine($"FootAnalysis '{clip.name}': dur={clip.length:F3}s, minFootY={minFootY:F3}, hipsZDrift={(maxHipsZ - minHipsZ):F3}m, leftStanceSamples={lStanceSpeeds.Count} (avgSpd={avgL:F3} m/s), rightStanceSamples={rStanceSpeeds.Count} (avgSpd={avgR:F3} m/s), NATURAL_SPEED={combined:F3} m/s");
                    Object.DestroyImmediate(inst);
                }
            }
            Debug.Log(sb.ToString());
        }

        private static Transform FindChildRecursive(Transform root, string targetName)
        {
            if (root == null) return null;
            if (root.name == targetName) return root;
            for (int i = 0; i < root.childCount; i++)
            {
                Transform found = FindChildRecursive(root.GetChild(i), targetName);
                if (found != null) return found;
            }
            return null;
        }
    }
}
