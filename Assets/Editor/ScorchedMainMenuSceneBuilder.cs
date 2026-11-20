#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.IO;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;
using Unity.Netcode;
using Scorched.Backend;
using Scorched.Combat;
using Scorched.Networking;
using Scorched.Survival;
using Scorched.UI;

namespace Scorched.EditorTools
{
    public static class ScorchedMainMenuSceneBuilder
    {
        private const string MainMenuScenePath = "Assets/Scenes/MainMenu.unity";
        private const string CombatScenePath = "Assets/Scenes/Level 0 - Test Environment.unity";
        private const string BackupScenePath = "Assets/Scenes/Level 0 - Test Environment_SAFE_BACKUP.unity";
        private const string NetManagerPrefabPath = "Assets/Prefabs/ScorchedNetworkManager_Shared.prefab";

        [MenuItem("Scorched/Build MainMenu.unity & Verify Cross-Scene Architecture")]
        public static string BuildMainMenuSceneAndVerifyLevel0()
        {
            if (!File.Exists("Assets/Resources/ScorchedCustomHUD/ui_panel_obsidian_frame.png") ||
                !File.Exists("Assets/Resources/ScorchedAvatars/avatar_bp_t50_elnino_sovereign.png"))
            {
                ScorchedCustomHUDAssetBuilder.BuildAllCustomHUDAndAvatars();
            }
            ScorchedWarzoneUIAssetBuilder.BuildAllWarzoneUIAssets();
            return RebuildScenesOnly();
        }

        public static string RebuildScenesOnly()
        {
            // 0. Ensure Backup Exists
            if (!File.Exists(BackupScenePath) && File.Exists(CombatScenePath))
            {
                File.Copy(CombatScenePath, BackupScenePath, true);
                AssetDatabase.ImportAsset(BackupScenePath);
            }

            // 2. Open Level 0 - Test Environment.unity & Perform Non-Destructive Setup + Extract NetworkManager Prefab
            var level0Scene = EditorSceneManager.OpenScene(CombatScenePath, OpenSceneMode.Single);
            if (!level0Scene.IsValid())
            {
                throw new Exception($"Could not open '{CombatScenePath}'!");
            }

            var netMgr = UnityEngine.Object.FindFirstObjectByType<NetworkManager>();
            if (netMgr == null)
            {
                throw new Exception("CRITICAL: NetworkManager not found in Level 0 - Test Environment.unity!");
            }

            if (netMgr.GetComponent<ScorchedNetworkManagerGuard>() == null)
            {
                netMgr.gameObject.AddComponent<ScorchedNetworkManagerGuard>();
            }
            if (netMgr.GetComponent<ScorchedNetworkConnectionManager>() == null)
            {
                netMgr.gameObject.AddComponent<ScorchedNetworkConnectionManager>();
            }

            // Save exact NetworkManager configuration as a shared prefab so MainMenu.unity has identical NetworkPrefabsList & Transport
            if (!Directory.Exists("Assets/Prefabs"))
            {
                Directory.CreateDirectory("Assets/Prefabs");
            }
            PrefabUtility.SaveAsPrefabAsset(netMgr.gameObject, NetManagerPrefabPath);

            // Ensure MainMenuUIManager in Level 0 does not share its GameObject with other singletons
            var mainMenuInLevel0 = UnityEngine.Object.FindAnyObjectByType<MainMenuUIManager>();
            if (mainMenuInLevel0 != null)
            {
                var dupMs = mainMenuInLevel0.GetComponent<ScorchedMatchSettings>();
                if (dupMs != null) UnityEngine.Object.DestroyImmediate(dupMs);
                var dupFb = mainMenuInLevel0.GetComponent<ScorchedFirebaseManager>();
                if (dupFb != null) UnityEngine.Object.DestroyImmediate(dupFb);
            }
            if (UnityEngine.Object.FindAnyObjectByType<ScorchedMatchSettings>() == null)
            {
                var msGo = new GameObject("ScorchedMatchSettings");
                msGo.AddComponent<ScorchedMatchSettings>();
            }
            if (UnityEngine.Object.FindAnyObjectByType<ScorchedFirebaseManager>() == null)
            {
                var fbGo = new GameObject("ScorchedFirebaseManager");
                fbGo.AddComponent<ScorchedFirebaseManager>();
            }

            // Collect a few industrial meshes & materials from Level 0 to use as 3D silhouettes in MainMenu.unity
            List<Mesh> industrialMeshes = new List<Mesh>();
            List<Material[]> industrialMaterials = new List<Material[]>();
            var adminDist = GameObject.Find("_Administrative_District");
            if (adminDist != null)
            {
                var filters = adminDist.GetComponentsInChildren<MeshFilter>(false);
                foreach (var mf in filters)
                {
                    if (mf == null || mf.sharedMesh == null) continue;
                    var mr = mf.GetComponent<MeshRenderer>();
                    if (mr == null || mr.sharedMaterials == null || mr.sharedMaterials.Length == 0) continue;
                    if (mf.sharedMesh.vertexCount > 120 && mf.sharedMesh.bounds.size.y > 4f)
                    {
                        industrialMeshes.Add(mf.sharedMesh);
                        industrialMaterials.Add(mr.sharedMaterials);
                        if (industrialMeshes.Count >= 5) break;
                    }
                }
            }

            // Verify Level 0 Core Gameplay Systems Integrity (Phase 5 Audit)
            int extractionPadCount = 0;
            int lootContainerCount = 0;
            foreach (var mb in UnityEngine.Object.FindObjectsByType<MonoBehaviour>(FindObjectsSortMode.None))
            {
                if (mb == null) continue;
                string tn = mb.GetType().Name;
                if (tn.Contains("Extraction")) extractionPadCount++;
                else if (tn.Contains("LootContainer") || tn.Contains("Lootable")) lootContainerCount++;
            }
            bool hasMatchMgr = UnityEngine.Object.FindFirstObjectByType<NetworkMatchManager>() != null;
            bool hasHazardMgr = UnityEngine.Object.FindFirstObjectByType<HeatwaveHazardManager>() != null;
            bool hasHudCtrl = UnityEngine.Object.FindFirstObjectByType<ScorchedHUDController>() != null;
            bool hasTerrain = Terrain.activeTerrain != null;

            Material menuEmbersMat = AssetDatabase.LoadAssetAtPath<Material>("Assets/Materials/VFX/M_ScorchedMenuEmbers.mat");
            int fixedLevel0Particles = FixBrokenParticleMaterialsInLoadedScene(menuEmbersMat);
            if (fixedLevel0Particles > 0)
            {
                Debug.Log($"[ScorchedMainMenuSceneBuilder] Repaired {fixedLevel0Particles} broken ParticleSystemRenderer material(s) in Level 0.");
            }

            EditorSceneManager.MarkSceneDirty(level0Scene);
            EditorSceneManager.SaveScene(level0Scene);

            // 3. Create Assets/Scenes/MainMenu.unity with 3D Industrial Compound Stage & Center 3D Survivor Operator
            var menuScene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);

            // 3a. Skybox, Atmosphere & Fog
            Material skyMat = AssetDatabase.LoadAssetAtPath<Material>("Assets/Materials/M_ScorchedVolumetricSkybox.mat");
            if (skyMat != null)
            {
                RenderSettings.skybox = skyMat;
            }
            RenderSettings.ambientMode = AmbientMode.Trilight;
            RenderSettings.ambientSkyColor = new Color(0.42f, 0.28f, 0.18f, 1f);
            RenderSettings.ambientEquatorColor = new Color(0.24f, 0.16f, 0.12f, 1f);
            RenderSettings.ambientGroundColor = new Color(0.08f, 0.06f, 0.05f, 1f);
            RenderSettings.fog = true;
            RenderSettings.fogMode = FogMode.ExponentialSquared;
            RenderSettings.fogColor = new Color(0.16f, 0.10f, 0.07f, 1f);
            RenderSettings.fogDensity = 0.0082f;

            // 3-Point Key / Fill / Molten Rim Lighting Rig
            GameObject lightingRoot = new GameObject("IndustrialStage_Lighting");

            GameObject sunGo = new GameObject("MainMenu_KeySunLight");
            sunGo.transform.SetParent(lightingRoot.transform, false);
            Light sunLight = sunGo.AddComponent<Light>();
            sunLight.type = LightType.Directional;
            sunLight.color = new Color(1.00f, 0.78f, 0.44f, 1f);
            sunLight.intensity = 2.25f;
            sunLight.shadows = LightShadows.Soft;
            sunGo.transform.rotation = Quaternion.Euler(24f, 148f, 0f);

            GameObject fillGo = new GameObject("MainMenu_SteelFillLight");
            fillGo.transform.SetParent(lightingRoot.transform, false);
            fillGo.transform.position = new Vector3(-2.6f, 2.2f, 1.1f);
            Light fillLight = fillGo.AddComponent<Light>();
            fillLight.type = LightType.Point;
            fillLight.color = new Color(0.46f, 0.68f, 0.96f, 1f);
            fillLight.intensity = 4.2f;
            fillLight.range = 14f;

            GameObject rimGo = new GameObject("MainMenu_MoltenRimSpot");
            rimGo.transform.SetParent(lightingRoot.transform, false);
            rimGo.transform.position = new Vector3(1.5f, 2.65f, 4.35f);
            rimGo.transform.LookAt(new Vector3(0f, 1.15f, 2.65f));
            Light rimLight = rimGo.AddComponent<Light>();
            rimLight.type = LightType.Spot;
            rimLight.color = new Color(1.00f, 0.50f, 0.14f, 1f);
            rimLight.intensity = 15f;
            rimLight.range = 12f;
            rimLight.spotAngle = 62f;

            // 3b. MainMenu_3DCamera (Framed directly on Center 3D Operator & Industrial Compound Backdrop)
            GameObject camGo = new GameObject("MainMenu_3DCamera");
            camGo.tag = "MainCamera";
            Camera cam = camGo.AddComponent<Camera>();
            cam.clearFlags = CameraClearFlags.Skybox;
            cam.backgroundColor = new Color(0.12f, 0.08f, 0.05f, 1f);
            cam.cullingMask = ~0;
            cam.fieldOfView = 42f;
            cam.nearClipPlane = 0.25f;
            cam.farClipPlane = 1200f;
            camGo.transform.position = new Vector3(0f, 1.30f, 0f);
            camGo.transform.rotation = Quaternion.Euler(4f, 0f, 0f);
            camGo.AddComponent<AudioListener>();
            var urpCamData = camGo.GetComponent<UniversalAdditionalCameraData>();
            if (urpCamData == null) urpCamData = camGo.AddComponent<UniversalAdditionalCameraData>();
            urpCamData.renderPostProcessing = true;

            // 3c. IndustrialCompound_3DStage (Pavestone Ground, Extraction Pad, Crates, Soviet Industrial Buildings)
            GameObject stageRoot = new GameObject("IndustrialCompound_3DStage");
            Material fallbackSlabMat = AssetDatabase.LoadAssetAtPath<Material>("Assets/Materials/M_IndustrialConcreteSlab.mat");
            if (fallbackSlabMat == null)
            {
                fallbackSlabMat = AssetDatabase.LoadAssetAtPath<Material>("Assets/Materials/M_ScorchedConcreteFloor.mat");
            }

            GameObject safetyFloor = GameObject.CreatePrimitive(PrimitiveType.Plane);
            safetyFloor.name = "CompoundSafetyGround";
            safetyFloor.transform.SetParent(stageRoot.transform, false);
            safetyFloor.transform.position = new Vector3(0f, -0.04f, 35f);
            safetyFloor.transform.localScale = new Vector3(45f, 1f, 45f);
            if (fallbackSlabMat != null)
            {
                safetyFloor.GetComponent<MeshRenderer>().sharedMaterial = fallbackSlabMat;
            }
            else
            {
                var floorMr = safetyFloor.GetComponent<MeshRenderer>();
                Shader lit = Shader.Find("Universal Render Pipeline/Lit");
                if (lit != null)
                {
                    Material darkMat = new Material(lit);
                    darkMat.color = new Color(0.11f, 0.10f, 0.09f, 1f);
                    floorMr.sharedMaterial = darkMat;
                }
            }

            // Tile authentic ScansFactory Concrete/Pavestone ground blocks under the Operator and compound
            string concreteTilePath = "Assets/Prefabs/Asset Store/Environment/ScansFactory/AbandonedFactory_BuiltIn/Prefabs/Props/P_en_GroundConcrete_01_01.prefab";
            string pavestoneTilePath = "Assets/Prefabs/Asset Store/Environment/ScansFactory/AbandonedFactory_BuiltIn/Prefabs/Props/P_en_GroundPavestone_01_01.prefab";
            for (int gx = -2; gx <= 2; gx++)
            {
                for (int gz = 0; gz <= 4; gz++)
                {
                    string tilePath = (gx + gz) % 2 == 0 ? pavestoneTilePath : concreteTilePath;
                    SpawnStagePrefab(tilePath, stageRoot.transform, $"StageGround_{gx}_{gz}",
                        new Vector3(gx * 4.5f, 0f, 1.5f + gz * 4.5f), Quaternion.identity, Vector3.one);
                }
            }

            // Extraction Pad & Tactical Supply Crates in mid-ground
            SpawnStagePrefab("Assets/Prefabs/Environment/ExtractionPad/ExtractionPad.prefab", stageRoot.transform,
                "StageExtractionPad", new Vector3(1.85f, 0.02f, 7.6f), Quaternion.Euler(0f, -24f, 0f), Vector3.one * 0.92f);
            SpawnStagePrefab("Assets/Prefabs/Container/Drop Supply Box.prefab", stageRoot.transform,
                "StageDropSupplyBox", new Vector3(-2.65f, 0.02f, 6.8f), Quaternion.Euler(0f, 28f, 0f), Vector3.one);
            SpawnStagePrefab("Assets/Prefabs/Container/outside_Chest.prefab", stageRoot.transform,
                "StageOutsideChest", new Vector3(-3.8f, 0.02f, 8.2f), Quaternion.Euler(0f, 52f, 0f), Vector3.one * 0.24f);
            SpawnStagePrefab("Assets/Prefabs/Asset Store/Environment/ScansFactory/AbandonedFactory_BuiltIn/Prefabs/Props/P_en_GasCylinder_01_01.prefab",
                stageRoot.transform, "StageGasCylinder", new Vector3(2.45f, 0.02f, 5.2f), Quaternion.Euler(0f, -18f, 0f), Vector3.one);
            SpawnStagePrefab("Assets/Prefabs/Asset Store/Environment/ScansFactory/AbandonedFactory_BuiltIn/Prefabs/Props/P_en_WoodSpool_01_01.prefab",
                stageRoot.transform, "StageWoodSpool", new Vector3(3.15f, 0.02f, 4.4f), Quaternion.Euler(0f, 35f, 0f), Vector3.one);

            // Abandoned Soviet Factory Structures framing left/right/horizon
            SpawnStagePrefab("Assets/Prefabs/Asset Store/Environment/ScansFactory/AbandonedFactory_BuiltIn/Prefabs/Factory/Factory_01_01.prefab",
                stageRoot.transform, "CompoundFactory_Left", new Vector3(-13.5f, 0f, 19f), Quaternion.Euler(0f, 22f, 0f), Vector3.one * 1.15f);
            SpawnStagePrefab("Assets/Prefabs/Asset Store/Environment/ScansFactory/AbandonedFactory_BuiltIn/Prefabs/Factory/Factory_02_01.prefab",
                stageRoot.transform, "CompoundFactory_Right", new Vector3(14.5f, 0f, 21f), Quaternion.Euler(0f, -26f, 0f), Vector3.one * 1.15f);
            SpawnStagePrefab("Assets/Prefabs/Asset Store/Environment/ScansFactory/AbandonedFactory_BuiltIn/Prefabs/Backgrounds/P_en_Background_01_01.prefab",
                stageRoot.transform, "CompoundHorizonBackdrop", new Vector3(0f, 0f, 46f), Quaternion.Euler(0f, 180f, 0f), Vector3.one * 1.35f);

            // Backup silhouettes from Level 0 if ScansFactory factory prefabs weren't loaded
            Vector3[] extraBldgPos =
            {
                new Vector3(-26f, 0f, 38f),
                new Vector3(28f, 0f, 42f),
                new Vector3(0f, 0f, 74f)
            };
            for (int i = 0; i < extraBldgPos.Length && i < industrialMeshes.Count; i++)
            {
                if (industrialMeshes[i] == null) continue;
                GameObject silGo = new GameObject($"HorizonIndustrial_{i + 1}");
                silGo.transform.SetParent(stageRoot.transform, false);
                silGo.AddComponent<MeshFilter>().sharedMesh = industrialMeshes[i];
                silGo.AddComponent<MeshRenderer>().sharedMaterials = industrialMaterials[i];
                silGo.transform.position = extraBldgPos[i];
                silGo.transform.rotation = Quaternion.Euler(0f, (i - 1) * 18f, 0f);
                silGo.transform.localScale = Vector3.one * 1.25f;
            }

            // Warm compound accent point lights
            Vector3[] compoundGlows =
            {
                new Vector3(-7.5f, 3.2f, 11f),
                new Vector3(8.0f, 3.5f, 12f),
                new Vector3(1.85f, 2.2f, 7.6f)
            };
            for (int i = 0; i < compoundGlows.Length; i++)
            {
                GameObject ptGo = new GameObject($"CompoundWarmLight_{i + 1}");
                ptGo.transform.SetParent(lightingRoot.transform, false);
                ptGo.transform.position = compoundGlows[i];
                Light pt = ptGo.AddComponent<Light>();
                pt.type = LightType.Point;
                pt.color = new Color(1.0f, 0.48f, 0.14f, 1f);
                pt.intensity = 10f;
                pt.range = 24f;
            }

            // Distant Extraction Sky Beacon
            Material beaconMat = AssetDatabase.LoadAssetAtPath<Material>("Assets/Materials/VFX/M_InfiniteSkyBeacon.mat");
            if (beaconMat == null) beaconMat = AssetDatabase.LoadAssetAtPath<Material>("Assets/Materials/M_ExtractionSkyBeacon.mat");
            if (beaconMat != null)
            {
                GameObject beaconGo = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
                beaconGo.name = "DistantExtractionSkyBeacon";
                beaconGo.transform.SetParent(stageRoot.transform, false);
                beaconGo.transform.position = new Vector3(14f, 80f, 52f);
                beaconGo.transform.localScale = new Vector3(1.8f, 100f, 1.8f);
                UnityEngine.Object.DestroyImmediate(beaconGo.GetComponent<Collider>());
                beaconGo.GetComponent<MeshRenderer>().sharedMaterial = beaconMat;
            }

            // 3d. Center 3D Survivor Operator Showcase (instantiated from ScorchedPlayer.prefab)
            BuildLobbyOperatorShowcase(stageRoot.transform);

            // 3e. MainMenuAtmosphere_VFX (100% Procedural Shader Scorched/MenuParticle — Zero Pink Particles)
            GameObject vfxRoot = new GameObject("MainMenuAtmosphere_VFX");
            vfxRoot.transform.position = new Vector3(0f, 1.2f, 4.8f);

            Material dustMat = AssetDatabase.LoadAssetAtPath<Material>("Assets/Materials/VFX/M_ScorchedMenuDust.mat");

            CreateMenuParticleEmitter("MenuEmbers_VFX", vfxRoot.transform, menuEmbersMat,
                count: 140, rate: 22f, sizeMin: 0.03f, sizeMax: 0.085f,
                lifeMin: 4.5f, lifeMax: 8.5f, speedMin: 0.55f, speedMax: 1.55f,
                boxScale: new Vector3(11f, 3.6f, 8f),
                colA: new Color(1.0f, 0.56f, 0.14f, 0.85f),
                colB: new Color(1.0f, 0.80f, 0.30f, 0.65f),
                velYMin: 0.35f, velYMax: 1.05f);

            CreateMenuParticleEmitter("MenuAshDust_VFX", vfxRoot.transform, dustMat != null ? dustMat : menuEmbersMat,
                count: 90, rate: 14f, sizeMin: 0.05f, sizeMax: 0.16f,
                lifeMin: 6.0f, lifeMax: 10.5f, speedMin: 0.25f, speedMax: 0.75f,
                boxScale: new Vector3(13f, 4.2f, 9f),
                colA: new Color(0.88f, 0.74f, 0.56f, 0.30f),
                colB: new Color(1.00f, 0.68f, 0.34f, 0.20f),
                velYMin: 0.08f, velYMax: 0.32f);

            // 3f. Instantiate Shared NetworkManager Prefab (with ScorchedNetworkManagerGuard)
            GameObject netMgrPrefab = AssetDatabase.LoadAssetAtPath<GameObject>(NetManagerPrefabPath);
            if (netMgrPrefab != null)
            {
                GameObject netMgrInstance = (GameObject)PrefabUtility.InstantiatePrefab(netMgrPrefab);
                netMgrInstance.name = "NetworkManager";
                if (netMgrInstance.GetComponent<ScorchedNetworkManagerGuard>() == null)
                {
                    netMgrInstance.AddComponent<ScorchedNetworkManagerGuard>();
                }
            }

            // 3g. Create Dedicated Singleton GameObjects in MainMenu.unity
            new GameObject("ScorchedMatchSettings").AddComponent<ScorchedMatchSettings>();
            new GameObject("ScorchedFirebaseManager").AddComponent<ScorchedFirebaseManager>();
            new GameObject("LANRoomDiscovery").AddComponent<LANRoomDiscovery>();
            new GameObject("MainMenuUIManager").AddComponent<MainMenuUIManager>();

            // Save MainMenu.unity
            EditorSceneManager.SaveScene(menuScene, MainMenuScenePath);

            // 4. Configure EditorBuildSettings.scenes (0 = MainMenu.unity, 1 = Level 0 - Test Environment.unity)
            EditorBuildSettings.scenes = new EditorBuildSettingsScene[]
            {
                new EditorBuildSettingsScene(MainMenuScenePath, true),
                new EditorBuildSettingsScene(CombatScenePath, true)
            };

            // 5. Verify Always Included Shaders in GraphicsSettings.asset
            EnsureCustomShadersIncluded();

            AssetDatabase.SaveAssets();
            return $"[ScorchedMainMenuSceneBuilder] Built '{MainMenuScenePath}' (Index 0) & Verified '{CombatScenePath}' (Index 1). " +
                   $"Level 0 Audit: MatchMgr={hasMatchMgr}, HazardMgr={hasHazardMgr}, HUD={hasHudCtrl}, Terrain={hasTerrain}, " +
                   $"ExtractionPads={extractionPadCount}, LootContainers={lootContainerCount}, FixedL0Particles={fixedLevel0Particles}.";
        }

        private static GameObject SpawnStagePrefab(string assetPath, Transform parent, string name, Vector3 pos, Quaternion rot, Vector3 scale)
        {
            GameObject prefab = AssetDatabase.LoadAssetAtPath<GameObject>(assetPath);
            if (prefab == null) return null;

            GameObject inst = (GameObject)PrefabUtility.InstantiatePrefab(prefab);
            inst.name = name;
            inst.transform.SetParent(parent, false);
            inst.transform.position = pos;
            inst.transform.rotation = rot;
            inst.transform.localScale = scale;

            // Keep decorative compound stage completely passive (no runtime gameplay scripts / audio / physics interference)
            foreach (var audio in inst.GetComponentsInChildren<AudioSource>(true))
            {
                audio.enabled = false;
            }
            foreach (var col in inst.GetComponentsInChildren<Collider>(true))
            {
                col.enabled = false;
            }
            return inst;
        }

        private static void BuildLobbyOperatorShowcase(Transform stageParent)
        {
            GameObject playerPrefab = AssetDatabase.LoadAssetAtPath<GameObject>("Assets/Prefabs/ScorchedPlayer.prefab");
            if (playerPrefab == null)
            {
                Debug.LogWarning("[ScorchedMainMenuSceneBuilder] Assets/Prefabs/ScorchedPlayer.prefab not found!");
                return;
            }

            GameObject tempGo = (GameObject)PrefabUtility.InstantiatePrefab(playerPrefab);
            PrefabUtility.UnpackPrefabInstance(tempGo, PrefabUnpackMode.Completely, InteractionMode.AutomatedAction);

            // Remove FPS viewmodel camera rig before cloning visual hierarchy
            foreach (var cam in tempGo.GetComponentsInChildren<Camera>(true))
            {
                UnityEngine.Object.DestroyImmediate(cam.gameObject);
            }
            foreach (var al in tempGo.GetComponentsInChildren<AudioListener>(true))
            {
                UnityEngine.Object.DestroyImmediate(al);
            }

            Transform[] tempTransforms = tempGo.GetComponentsInChildren<Transform>(true);
            for (int i = 0; i < tempTransforms.Length; i++)
            {
                if (tempTransforms[i] != null && tempTransforms[i].name == "FPS_ViewmodelRig")
                {
                    UnityEngine.Object.DestroyImmediate(tempTransforms[i].gameObject);
                }
            }

            // Move pure visual children onto a brand-new root GO so root RequireComponent cycles
            // (PlayerMovement <-> PlayerWeaponHandler, NetworkObject, CharacterController) are completely eliminated.
            GameObject opGo = new GameObject("LobbyOperator_3DShowcase");
            opGo.transform.SetParent(stageParent, false);
            opGo.transform.position = new Vector3(0f, 0.02f, 2.65f);
            opGo.transform.rotation = Quaternion.Euler(0f, 174f, 0f);
            opGo.transform.localScale = Vector3.one;

            Animator srcAnim = tempGo.GetComponent<Animator>();
            Animator anim = opGo.AddComponent<Animator>();
            if (srcAnim != null)
            {
                anim.avatar = srcAnim.avatar;
            }
            anim.applyRootMotion = false;
            anim.enabled = false;

            while (tempGo.transform.childCount > 0)
            {
                tempGo.transform.GetChild(0).SetParent(opGo.transform, false);
            }
            UnityEngine.Object.DestroyImmediate(tempGo);

            // Clean any stray scripts/physics/audio from visual children
            for (int pass = 0; pass < 4; pass++)
            {
                var scripts = opGo.GetComponentsInChildren<MonoBehaviour>(true);
                bool removedAny = false;
                for (int i = scripts.Length - 1; i >= 0; i--)
                {
                    if (scripts[i] == null || scripts[i] is ScorchedLobbyOperatorController) continue;
                    try
                    {
                        UnityEngine.Object.DestroyImmediate(scripts[i]);
                        removedAny = true;
                    }
                    catch
                    {
                    }
                }
                if (!removedAny) break;
            }

            foreach (var cc in opGo.GetComponentsInChildren<CharacterController>(true)) UnityEngine.Object.DestroyImmediate(cc);
            foreach (var rb in opGo.GetComponentsInChildren<Rigidbody>(true)) UnityEngine.Object.DestroyImmediate(rb);
            foreach (var col in opGo.GetComponentsInChildren<Collider>(true)) UnityEngine.Object.DestroyImmediate(col);
            foreach (var src in opGo.GetComponentsInChildren<AudioSource>(true)) UnityEngine.Object.DestroyImmediate(src);
            foreach (var lgt in opGo.GetComponentsInChildren<Light>(true)) UnityEngine.Object.DestroyImmediate(lgt);

            Transform[] allTransforms = opGo.GetComponentsInChildren<Transform>(true);

            // Explicitly unhide neck and head bones (ScorchedPlayer prefab scales them to 0 for 1st-person)
            foreach (var tr in allTransforms)
            {
                if (tr != null && (tr.name == "neck.x" || tr.name == "head.x"))
                {
                    tr.localScale = Vector3.one;
                }
            }

            // Ensure third-person bandit body & AK-47 rifle socket are active
            Transform rifleRoot = null;
            allTransforms = opGo.GetComponentsInChildren<Transform>(true);
            for (int i = 0; i < allTransforms.Length; i++)
            {
                var tr = allTransforms[i];
                if (tr == null) continue;
                if (tr.name == "bandit" || tr.name == "Hair" || tr.name == "Eyelashes" ||
                    tr.name == "WeaponSocket" || tr.name == "Rifle" || tr.name == "AK47_Magazine")
                {
                    tr.gameObject.SetActive(true);
                    if (tr.name == "Rifle") rifleRoot = tr;
                }
                else if (tr.name.IndexOf("Knife", StringComparison.OrdinalIgnoreCase) >= 0)
                {
                    tr.gameObject.SetActive(false);
                }
            }

            foreach (var r in opGo.GetComponentsInChildren<Renderer>(true))
            {
                if (r != null) r.enabled = true;
            }

            AnimationClip idleClip = AssetDatabase.LoadAssetAtPath<AnimationClip>("Assets/Animations/Player/Idle.fbx");
            var ctrl = opGo.AddComponent<ScorchedLobbyOperatorController>();
            ctrl.Configure(anim, idleClip, opGo.transform, rifleRoot);
        }

        private static void CreateMenuParticleEmitter(string name, Transform parent, Material mat,
            int count, float rate, float sizeMin, float sizeMax, float lifeMin, float lifeMax,
            float speedMin, float speedMax, Vector3 boxScale, Color colA, Color colB, float velYMin, float velYMax)
        {
            GameObject go = new GameObject(name);
            go.transform.SetParent(parent, false);
            ParticleSystem ps = go.AddComponent<ParticleSystem>();

            var main = ps.main;
            main.loop = true;
            main.playOnAwake = true;
            main.startLifetime = new ParticleSystem.MinMaxCurve(lifeMin, lifeMax);
            main.startSpeed = new ParticleSystem.MinMaxCurve(speedMin, speedMax);
            main.startSize = new ParticleSystem.MinMaxCurve(sizeMin, sizeMax);
            main.startColor = new ParticleSystem.MinMaxGradient(colA, colB);
            main.maxParticles = count;
            main.simulationSpace = ParticleSystemSimulationSpace.World;

            var emission = ps.emission;
            emission.rateOverTime = rate;

            var shape = ps.shape;
            shape.shapeType = ParticleSystemShapeType.Box;
            shape.scale = boxScale;

            var vel = ps.velocityOverLifetime;
            vel.enabled = true;
            vel.x = new ParticleSystem.MinMaxCurve(0.25f, 0.85f);
            vel.y = new ParticleSystem.MinMaxCurve(velYMin, velYMax);
            vel.z = new ParticleSystem.MinMaxCurve(-0.25f, 0.35f);

            var psr = go.GetComponent<ParticleSystemRenderer>();
            psr.renderMode = ParticleSystemRenderMode.Billboard;
            if (mat != null)
            {
                psr.sharedMaterial = mat;
            }

            ps.Simulate(2.5f, true, true);
        }

        private static int FixBrokenParticleMaterialsInLoadedScene(Material fallbackMat)
        {
            if (fallbackMat == null) return 0;
            int fixedCount = 0;
            var renderers = UnityEngine.Object.FindObjectsByType<ParticleSystemRenderer>(FindObjectsInactive.Include, FindObjectsSortMode.None);
            for (int i = 0; i < renderers.Length; i++)
            {
                var r = renderers[i];
                if (r == null) continue;
                bool broken = r.sharedMaterial == null ||
                              r.sharedMaterial.shader == null ||
                              !r.sharedMaterial.shader.isSupported ||
                              r.sharedMaterial.shader.name == "Hidden/InternalErrorShader";
                if (broken)
                {
                    r.sharedMaterial = fallbackMat;
                    EditorUtility.SetDirty(r);
                    fixedCount++;
                }
            }
            return fixedCount;
        }

        public static string CaptureAllWarzoneLobbyQAScreenshots()
        {
            if (EditorSceneManager.GetActiveScene().path != MainMenuScenePath)
            {
                EditorSceneManager.OpenScene(MainMenuScenePath, OpenSceneMode.Single);
            }

            EditorPrefs.SetInt("Scorched_WarzoneQA_Stage", 1);
            EditorApplication.isPlaying = true;
            return "STARTED_WARZONE_QA_CAPTURE";
        }

        private static void EnsureCustomShadersIncluded()
        {
            string[] shaderNames = new string[]
            {
                "Scorched/HyperRealisticFlood",
                "Scorched/VolumetricClouds",
                "Scorched/VolumetricSkybox",
                "Scorched/RainStreaks",
                "Scorched/WindDust",
                "Scorched/WaterWakeDecal",
                "Scorched/IndustrialTriplanarPBR",
                "Scorched/MenuParticle"
            };

            var graphicsSettingsObj = AssetDatabase.LoadAllAssetsAtPath("ProjectSettings/GraphicsSettings.asset");
            if (graphicsSettingsObj == null || graphicsSettingsObj.Length == 0) return;

            SerializedObject so = new SerializedObject(graphicsSettingsObj[0]);
            SerializedProperty prop = so.FindProperty("m_AlwaysIncludedShaders");
            if (prop == null) return;

            bool modified = false;
            foreach (string sName in shaderNames)
            {
                Shader s = Shader.Find(sName);
                if (s == null) continue;

                bool exists = false;
                for (int i = 0; i < prop.arraySize; i++)
                {
                    if (prop.GetArrayElementAtIndex(i).objectReferenceValue == s)
                    {
                        exists = true;
                        break;
                    }
                }

                if (!exists)
                {
                    int idx = prop.arraySize;
                    prop.InsertArrayElementAtIndex(idx);
                    prop.GetArrayElementAtIndex(idx).objectReferenceValue = s;
                    modified = true;
                }
            }

            if (modified)
            {
                so.ApplyModifiedProperties();
                AssetDatabase.SaveAssets();
            }
        }
    }

    [InitializeOnLoad]
    internal static class ScorchedWarzoneQARunner
    {
        private const string ArtifactDir = @"C:\Users\JM\.gemini\antigravity\brain\a36b9384-20ca-483a-b0fc-07b4e8403a64";
        private static int _waitFrames;

        static ScorchedWarzoneQARunner()
        {
            EditorApplication.update += Tick;
        }

        private static void Tick()
        {
            int stage = EditorPrefs.GetInt("Scorched_WarzoneQA_Stage", 0);
            if (stage <= 0) return;

            if (!EditorApplication.isPlaying)
            {
                // Waiting for Play Mode transition to finish starting up
                return;
            }

            if (_waitFrames > 0)
            {
                _waitFrames--;
                return;
            }

            var menu = MainMenuUIManager.Instance;
            var prog = ScorchedProgressionUIManager.Instance;
            var cam = GameObject.Find("MainMenu_3DCamera")?.GetComponent<Camera>();
            var canvas = GameObject.Find("ScorchedMainMenu_Canvas")?.GetComponent<Canvas>();

            if (menu == null || prog == null || cam == null || canvas == null)
            {
                return;
            }

            if (stage == 1)
            {
                _waitFrames = 12;
                EditorPrefs.SetInt("Scorched_WarzoneQA_Stage", 2);
                return;
            }

            if (stage == 2)
            {
                CaptureFrame(cam, canvas, Path.Combine(ArtifactDir, "qa_warzone_lobby_hub.png"));
                prog.OpenBattlePassModal();
                _waitFrames = 4;
                EditorPrefs.SetInt("Scorched_WarzoneQA_Stage", 3);
                return;
            }

            if (stage == 3)
            {
                CaptureFrame(cam, canvas, Path.Combine(ArtifactDir, "qa_warzone_battlepass.png"));
                prog.OpenStoreModal();
                _waitFrames = 4;
                EditorPrefs.SetInt("Scorched_WarzoneQA_Stage", 4);
                return;
            }

            if (stage == 4)
            {
                CaptureFrame(cam, canvas, Path.Combine(ArtifactDir, "qa_warzone_store.png"));
                prog.OpenAvatarCustomizerModal();
                _waitFrames = 4;
                EditorPrefs.SetInt("Scorched_WarzoneQA_Stage", 5);
                return;
            }

            if (stage == 5)
            {
                CaptureFrame(cam, canvas, Path.Combine(ArtifactDir, "qa_warzone_operators.png"));
                prog.CloseAllModals();
                menu.OpenCreateRoom();
                _waitFrames = 4;
                EditorPrefs.SetInt("Scorched_WarzoneQA_Stage", 6);
                return;
            }

            if (stage == 6)
            {
                CaptureFrame(cam, canvas, Path.Combine(ArtifactDir, "qa_warzone_create_room.png"));
                menu.ShowMainMenu();
                EditorPrefs.DeleteKey("Scorched_WarzoneQA_Stage");
                EditorApplication.isPlaying = false;
                Debug.Log("[ScorchedWarzoneQARunner] Captured all 5 1920x1080 Warzone Lobby screenshots cleanly.");
            }
        }

        private static void CaptureFrame(Camera cam, Canvas canvas, string fullPath)
        {
            RenderMode prevMode = canvas.renderMode;
            Camera prevCam = canvas.worldCamera;
            float prevPlane = canvas.planeDistance;
            RenderTexture prevCamRt = cam.targetTexture;
            RenderTexture prevActive = RenderTexture.active;

            RenderTexture rt = new RenderTexture(1920, 1080, 24, RenderTextureFormat.Default, RenderTextureReadWrite.sRGB);
            rt.Create();

            try
            {
                canvas.renderMode = RenderMode.ScreenSpaceCamera;
                canvas.worldCamera = cam;
                canvas.planeDistance = 0.45f;
                Canvas.ForceUpdateCanvases();

                cam.targetTexture = rt;
                cam.Render();

                RenderTexture.active = rt;
                var tex = new Texture2D(1920, 1080, TextureFormat.RGBA32, false);
                tex.ReadPixels(new Rect(0, 0, 1920, 1080), 0, 0);
                tex.Apply();
                byte[] png = tex.EncodeToPNG();
                File.WriteAllBytes(fullPath, png);
                UnityEngine.Object.DestroyImmediate(tex);
            }
            finally
            {
                cam.targetTexture = prevCamRt;
                RenderTexture.active = prevActive;
                canvas.renderMode = prevMode;
                canvas.worldCamera = prevCam;
                canvas.planeDistance = prevPlane;
                Canvas.ForceUpdateCanvases();
                rt.Release();
                UnityEngine.Object.DestroyImmediate(rt);
            }
        }
    }
}
#endif
