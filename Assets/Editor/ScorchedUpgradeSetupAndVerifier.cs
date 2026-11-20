using System;
using System.Collections.Generic;
using System.Text;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.SceneManagement;
using Scorched.Combat;
using Scorched.Inventory;
using Scorched.Player;
using Scorched.Survival;
using Scorched.Weapons;

namespace Scorched.EditorTools
{
    /// <summary>
    /// Automates Phase 1-7 asset generation, texture/material configuration, GraphicsSettings shader
    /// registration, ScorchedItemCatalog population, 2nd-floor scene inspection, and full automated verification.
    /// </summary>
    public static class ScorchedUpgradeSetupAndVerifier
    {
        private const string AttachmentResourcesDir = "Assets/Resources/Attachments";
        private const string CatalogAssetPath = "Assets/Resources/ScorchedItemCatalog.asset";
        private const string AttachmentShaderPath = "Assets/Shaders/ScorchedWeaponAttachment.shader";
        private const string Level0ScenePath = "Assets/Scenes/Level 0 - Test Environment.unity";
        private const string MainMenuScenePath = "Assets/Scenes/MainMenu.unity";

        [MenuItem("SCORCHED/Upgrades/Run Full Setup & Verification")]
        public static void RunSetupAndVerification()
        {
            SetupAllAttachmentAssetsAndScene();
            VerifyAllSevenSystems();
        }

        [MenuItem("SCORCHED/Upgrades/1. Build Attachment Assets & Configure Scene")]
        public static void SetupAllAttachmentAssetsAndScene()
        {
            EnsureFolder("Assets/Resources");
            EnsureFolder(AttachmentResourcesDir);

            ConfigureTextureImporters();
            RegisterAlwaysIncludedShader(AttachmentShaderPath);
            BuildAllAttachmentMeshes();
            BuildAllAttachmentMaterials();
            PopulateItemCatalogWithAttachments();
            VerifyAndFixSecondFloorLightingInLevel0();

            AssetDatabase.SaveAssets();
            AssetDatabase.Refresh();
            Debug.Log("[ScorchedUpgradeSetup] All attachment meshes, materials, icons, shaders, catalog entries, and Level 0 2nd-floor renderers configured cleanly.");
        }

        [MenuItem("SCORCHED/Upgrades/2. Run 7-Part Automated Verification")]
        public static void VerifyAllSevenSystems()
        {
            var sb = new StringBuilder();
            bool allPassed = true;

            void Check(string label, bool ok, string detail)
            {
                if (!ok) allPassed = false;
                sb.AppendLine($"[{(ok ? "PASS" : "FAIL")}] {label}: {detail}");
            }

            // 1. Shaders + Flashlight 0ms setup
            Shader archShader = Shader.Find("Scorched/IndustrialArchitecture");
            Shader attachShader = Shader.Find("Scorched/WeaponAttachment");
            bool hasCluster = archShader != null && System.IO.File.ReadAllText("Assets/Shaders/ScorchedIndustrialArchitecture.shader").Contains("_CLUSTER_LIGHT_LOOP");
            bool hasAttachCluster = attachShader != null && System.IO.File.ReadAllText(AttachmentShaderPath).Contains("_CLUSTER_LIGHT_LOOP");
            bool inGraphicsSettings = IsShaderInAlwaysIncluded("Scorched/WeaponAttachment");
            Check("Part 1a - Forward+ Cluster Keywords", hasCluster && hasAttachCluster && inGraphicsSettings,
                $"IndustrialArchCluster={hasCluster}, AttachCluster={hasAttachCluster}, AlwaysIncluded={inGraphicsSettings}");

            // Check Flashlight rig keeps Light.enabled = true at all times
            string flashCode = System.IO.File.ReadAllText("Assets/Scripts/Player/PlayerFlashlightController.cs");
            bool noLightDisable = !flashCode.Contains("_primarySpotLight.enabled = active") &&
                                  !flashCode.Contains("_primarySpotLight.enabled = on") &&
                                  flashCode.Contains("WarmupFlashlightShadersRoutine") &&
                                  flashCode.Contains("renderingLayerMask = -1");
            Check("Part 1b - Flashlight Zero-Freeze Setup", noLightDisable,
                $"AlwaysEnabledLights + Warmup + FullRenderingLayerMask = {noLightDisable}");

            // 2. Per-container 30s cooldown (global tick disabled)
            string restockCode = System.IO.File.ReadAllText("Assets/Scripts/Inventory/ContainerRestockManager.cs");
            bool globalDisabled = !restockCode.Contains("CheckAndRestockNowAuthoritative();");
            Check("Part 2 - Independent 30s Container Cooldown",
                globalDisabled && Math.Abs(LootContainerInteractable.CONTAINER_COOLDOWN_SECONDS - 30.0f) < 0.01f,
                $"GlobalTickDisabled={globalDisabled}, Cooldown={LootContainerInteractable.CONTAINER_COOLDOWN_SECONDS}s");

            // 3. Post-Craft Gun Parts Lockout & Post-Hazard Attachment Scaling
            var testGo = new GameObject("__TempUpgradeVerifyPlayer");
            try
            {
                var inv = testGo.AddComponent<PlayerInventoryController>();
                var wpn = testGo.AddComponent<NetworkWeaponController>();
                var mov = testGo.AddComponent<PlayerMovement>();
                var fps = testGo.AddComponent<FPSPerspectiveController>();

                // Grant ammo and simulate crafted AK-47
                inv.TryAddItemAuthoritative(ItemId.Ammo_762, 60);
                wpn.EquipCraftedAK47Authoritative(60);
                // Force reflection/method sync for HasCraftedAK47
                Check("Part 3a - HasCraftedAK47 Tracked", inv.HasCraftedAK47, $"HasCraftedAK47={inv.HasCraftedAK47}");

                // Verify Hazard Tier Roll Distributions across Event 1, 2, 3
                int w1Poor = 0, w1Good = 0, w1Great = 0;
                int w3Poor = 0, w3Good = 0, w3Great = 0;
                const int N = 600;
                for (int i = 0; i < N; i++)
                {
                    var t1 = LootContainerInteractable.RollPostHazardAttachmentTier(1);
                    if (t1 == ItemGrade.Poor) w1Poor++; else if (t1 == ItemGrade.Good) w1Good++; else if (t1 == ItemGrade.Great) w1Great++;

                    var t3 = LootContainerInteractable.RollPostHazardAttachmentTier(3);
                    if (t3 == ItemGrade.Poor) w3Poor++; else if (t3 == ItemGrade.Good) w3Good++; else if (t3 == ItemGrade.Great) w3Great++;
                }
                bool rollOk = w1Great == 0 && w1Poor > w1Good && w3Great > w3Good && w3Poor < w3Great;
                Check("Part 3b - Hazard Wave Attachment Distribution", rollOk,
                    $"W1(600): P={w1Poor},G={w1Good},Gr={w1Great} | W3(600): P={w3Poor},G={w3Good},Gr={w3Great}");

                // 4. Exact Stat Matrix + Base Shaky AK-47
                bool baseStatsOk = wpn.EffectiveMagCapacity == 30 &&
                                   Mathf.Approximately(wpn.TargetAdsFOV, 52f) &&
                                   Mathf.Approximately(wpn.RecoilAndShakeMultiplier, 1.0f);

                wpn.SetEquippedAttachmentAuthoritative(ItemCategory.Scope, ItemGrade.Poor);
                bool scopePoorOk = Mathf.Approximately(wpn.TargetAdsFOV, 50f);
                wpn.SetEquippedAttachmentAuthoritative(ItemCategory.Scope, ItemGrade.Good);
                bool scopeGoodOk = Mathf.Approximately(wpn.TargetAdsFOV, 30f);
                wpn.SetEquippedAttachmentAuthoritative(ItemCategory.Scope, ItemGrade.Great);
                bool scopeGreatOk = Mathf.Approximately(wpn.TargetAdsFOV, 15f);

                wpn.SetEquippedAttachmentAuthoritative(ItemCategory.Stabilizer, ItemGrade.Poor);
                bool stabPoorOk = Mathf.Approximately(wpn.RecoilAndShakeMultiplier, 0.90f);
                wpn.SetEquippedAttachmentAuthoritative(ItemCategory.Stabilizer, ItemGrade.Good);
                bool stabGoodOk = Mathf.Approximately(wpn.RecoilAndShakeMultiplier, 0.80f);
                wpn.SetEquippedAttachmentAuthoritative(ItemCategory.Stabilizer, ItemGrade.Great);
                bool stabGreatOk = Mathf.Approximately(wpn.RecoilAndShakeMultiplier, 0.50f);

                wpn.SetEquippedAttachmentAuthoritative(ItemCategory.Magazine, ItemGrade.Poor);
                bool magPoorOk = wpn.EffectiveMagCapacity == 40;
                wpn.SetEquippedAttachmentAuthoritative(ItemCategory.Magazine, ItemGrade.Good);
                bool magGoodOk = wpn.EffectiveMagCapacity == 50;
                wpn.SetEquippedAttachmentAuthoritative(ItemCategory.Magazine, ItemGrade.Great);
                bool magGreatOk = wpn.EffectiveMagCapacity == 80;

                Check("Part 4 - Exact Attachment Stat Matrix",
                    baseStatsOk && scopePoorOk && scopeGoodOk && scopeGreatOk &&
                    stabPoorOk && stabGoodOk && stabGreatOk &&
                    magPoorOk && magGoodOk && magGreatOk,
                    $"BaseOk={baseStatsOk}, Scopes={scopePoorOk}/{scopeGoodOk}/{scopeGreatOk}, Stab={stabPoorOk}/{stabGoodOk}/{stabGreatOk}, Mag={magPoorOk}/{magGoodOk}/{magGreatOk}");

                // 5. Catalog, Icons & 3D Attachment Assets
                var cat = ScorchedItemCatalog.Instance;
                bool catalogOk = cat != null;
                if (catalogOk)
                {
                    ItemId[] ids =
                    {
                        ItemId.Scope_Poor, ItemId.Scope_Good, ItemId.Scope_Great,
                        ItemId.Stabilizer_Poor, ItemId.Stabilizer_Good, ItemId.Stabilizer_Great,
                        ItemId.Magazine_Poor, ItemId.Magazine_Good, ItemId.Magazine_Great
                    };
                    foreach (var id in ids)
                    {
                        var def = cat.GetDefinition(id);
                        if (def == null || def.Icon == null) { catalogOk = false; break; }
                    }
                }
                bool synthOk = ScorchedItemCatalog.CanSynthesizeUpgrade(ItemId.Scope_Poor, out var sg) && sg == ItemId.Scope_Good &&
                               ScorchedItemCatalog.CanSynthesizeUpgrade(ItemId.Scope_Good, out var sgr) && sgr == ItemId.Scope_Great &&
                               ScorchedItemCatalog.CanSynthesizeUpgrade(ItemId.Magazine_Good, out var mgr) && mgr == ItemId.Magazine_Great;
                Check("Part 5 - Catalog Icons, Meshes & 3->1 Synthesis", catalogOk && synthOk,
                    $"CatalogAllIcons={catalogOk}, AttachmentSynth={synthOk}");

                // 6. Auto-Equip Higher Tier + Push Old Lower Tier to 30-Slot Inventory
                wpn.SetEquippedAttachmentAuthoritative(ItemCategory.Scope, ItemGrade.None);
                inv.Grid.Clear();
                inv.TryAddItemAuthoritative(ItemId.Scope_Poor, 1);
                bool autoEmptyOk = wpn.ScopeGrade == ItemGrade.Poor && inv.Grid.CountTotalAmount(ItemId.Scope_Poor) == 0;
                inv.TryAddItemAuthoritative(ItemId.Scope_Great, 1);
                bool autoSwapOk = wpn.ScopeGrade == ItemGrade.Great && inv.Grid.CountTotalAmount(ItemId.Scope_Poor) == 1;
                inv.TryAddItemAuthoritative(ItemId.Scope_Good, 1);
                bool storeLowerOk = wpn.ScopeGrade == ItemGrade.Great && inv.Grid.CountTotalAmount(ItemId.Scope_Good) == 1;
                Check("Part 6 - Auto-Equip & Clutter Push-To-Inventory", autoEmptyOk && autoSwapOk && storeLowerOk,
                    $"EmptyAutoEquip={autoEmptyOk}, UpgradePushOld={autoSwapOk}, KeepBetter={storeLowerOk}");

                // 7. Hard-Block Gun Parts & Attachments at Extraction Pads
                bool blockParts = !FactionManager.IsDeliverableExtractionResource(ItemId.AK47_Receiver) &&
                                  !FactionManager.TryEvaluateResourceValue(ItemId.AK47_Barrel, 1, out _, out _);
                bool blockAttach = !FactionManager.IsDeliverableExtractionResource(ItemId.Scope_Great) &&
                                   !FactionManager.IsDeliverableExtractionResource(ItemId.Stabilizer_Good) &&
                                   !FactionManager.IsDeliverableExtractionResource(ItemId.Magazine_Great) &&
                                   !FactionManager.TryEvaluateResourceValue(ItemId.Scope_Great, 1, out _, out _);
                bool allowSurvival = FactionManager.IsDeliverableExtractionResource(ItemId.Food_Great) &&
                                     FactionManager.IsDeliverableExtractionResource(ItemId.Water_Good) &&
                                     FactionManager.IsDeliverableExtractionResource(ItemId.Bandage_Poor) &&
                                     FactionManager.IsDeliverableExtractionResource(ItemId.Ammo_762);
                Check("Part 7 - Extraction Hard-Block Whitelist", blockParts && blockAttach && allowSurvival,
                    $"BlockParts={blockParts}, BlockAttach={blockAttach}, AllowSurvival={allowSurvival}");
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(testGo);
            }

            Debug.Log($"=== SCORCHED 7-PART UPGRADE VERIFICATION ({(allPassed ? "ALL PASS" : "FAILURES PRESENT")}) ===\n{sb}");
            if (!allPassed)
            {
                Debug.LogError("[ScorchedUpgradeSetup] One or more verification checks failed. See log above.");
            }
        }

        [MenuItem("SCORCHED/Upgrades/3. Live Runtime Scene Test")]
        public static void RunLivePlayModeRuntimeTest()
        {
            if (!Application.isPlaying)
            {
                Debug.LogError("[ScorchedLiveTest] Must be run in Play Mode inside Level 0 - Test Environment.");
                return;
            }

            var sb = new StringBuilder();
            bool allOk = true;
            void AssertLive(string name, bool cond, string detail)
            {
                if (!cond) allOk = false;
                sb.AppendLine($"[{(cond ? "PASS" : "FAIL")}] {name}: {detail}");
            }

            // Spawn a temporary live player or reuse existing scene PlayerFlashlightController / Inventory / Weapon
            var spawnedPlayer = UnityEngine.Object.FindAnyObjectByType<PlayerInventoryController>();
            bool createdTempPlayer = false;
            GameObject tempPlayer = null;
            if (spawnedPlayer == null)
            {
                tempPlayer = new GameObject("__TempLiveVerifyPlayer");
                var camGo = new GameObject("PlayerCamera_Auto");
                camGo.transform.SetParent(tempPlayer.transform, false);
                camGo.AddComponent<Camera>();
                T GetOrAdd<T>(GameObject go) where T : Component => go.GetComponent<T>() ?? go.AddComponent<T>();
                spawnedPlayer = GetOrAdd<PlayerInventoryController>(tempPlayer);
                GetOrAdd<PlayerMovement>(tempPlayer);
                GetOrAdd<NetworkWeaponController>(tempPlayer);
                GetOrAdd<PlayerWeaponHandler>(tempPlayer);
                GetOrAdd<FPSPerspectiveController>(tempPlayer);
                GetOrAdd<PlayerFlashlightController>(tempPlayer);
                createdTempPlayer = true;
            }

            var flash = spawnedPlayer.GetComponent<PlayerFlashlightController>();
            var wpn = spawnedPlayer.GetComponent<NetworkWeaponController>();
            var fps = spawnedPlayer.GetComponent<FPSPerspectiveController>();

            // 1. Live Flashlight Light properties & 0ms toggle
            if (flash != null)
            {
                var sw = System.Diagnostics.Stopwatch.StartNew();
                flash.SetFlashlightOn(true);
                sw.Stop();
                var lights = flash.GetComponentsInChildren<Light>(true);
                bool allLightsConfigured = lights.Length >= 3;
                foreach (var l in lights)
                {
                    if (!l.enabled || l.cullingMask != ~0 || l.renderingLayerMask != -1)
                    {
                        allLightsConfigured = false;
                    }
                }
                flash.SetFlashlightOn(false);
                bool stayEnabledOff = lights.Length >= 3;
                foreach (var l in lights)
                {
                    if (!l.enabled) stayEnabledOff = false;
                }
                AssertLive("Live 1 - Flashlight Lights & Toggle Time",
                    allLightsConfigured && stayEnabledOff && sw.Elapsed.TotalMilliseconds < 15.0,
                    $"Lights={lights.Length}, AlwaysEnabledOff={stayEnabledOff}, ToggleMs={sw.Elapsed.TotalMilliseconds:F3}ms");
            }

            // 2. Live Per-Container 30s Cooldown & Post-Craft Lockout across Admin InsideChest, OutsideChest (Trashcan) & DropSupplyBox
            var adminInsideGo = new GameObject("__TempAdminInside");
            var adminTrashGo = new GameObject("__TempAdminTrash");
            var dropSupplyGo = new GameObject("__TempDropSupply");
            Vector3 nearPlayer = spawnedPlayer.transform.position;
            adminInsideGo.transform.position = nearPlayer;
            adminTrashGo.transform.position = nearPlayer;
            dropSupplyGo.transform.position = nearPlayer;
            try
            {
                var adminInside = adminInsideGo.AddComponent<LootContainerInteractable>();
                adminInside.ConfigureType(LootContainerType.InsideChest);
                adminInside.SetDistrictType(LootDistrictType.Administrative);

                var adminTrash = adminTrashGo.AddComponent<LootContainerInteractable>();
                adminTrash.ConfigureType(LootContainerType.OutsideChest);
                adminTrash.SetDistrictType(LootDistrictType.Administrative);

                var dropSupply = dropSupplyGo.AddComponent<LootContainerInteractable>();
                dropSupply.ConfigureType(LootContainerType.DropSupplyBox);

                // Before AK-47 craft: Admin container rolls a Gun Part
                adminInside.RequestOpen(spawnedPlayer);
                bool preCraftHasPart = false;
                foreach (var it in adminInside.LootItems)
                {
                    if (ScorchedItemCatalog.IsAK47Part(it.Id)) preCraftHasPart = true;
                }

                // Finish looting adminInside -> starts cooldown ONLY on adminInside
                spawnedPlayer.RequestLootAllContainer(adminInside);
                bool insideOnCd = adminInside.OnCooldown && adminInside.GetPromptLabel().StartsWith("EMPTY // RESTOCKS IN");
                bool trashUnaffected = !adminTrash.OnCooldown && !adminTrash.IsOpened;

                // Craft/Equip AK-47
                spawnedPlayer.TryAddItemAuthoritative(ItemId.Ammo_762, 50);
                wpn.EquipCraftedAK47Authoritative(50);

                // Set Hazard Waves = 0 -> Post-craft loot on Trashcan & DropSupply must have ZERO Gun Parts (Ammo instead!)
                if (HeatwaveHazardManager.Instance != null)
                {
                    HeatwaveHazardManager.Instance.SetCompletedHazardWavesAuthoritative(0);
                }
                adminTrash.RequestOpen(spawnedPlayer);
                dropSupply.RequestOpen(spawnedPlayer);
                bool zeroPartsPreWave = true;
                foreach (var it in adminTrash.LootItems) if (ScorchedItemCatalog.IsAK47Part(it.Id)) zeroPartsPreWave = false;
                foreach (var it in dropSupply.LootItems) if (ScorchedItemCatalog.IsAK47Part(it.Id)) zeroPartsPreWave = false;

                // Set Hazard Waves = 1 -> Cooldown restock ONLY adminInside and yield Attachment (Zero Gun Parts!)
                if (HeatwaveHazardManager.Instance != null)
                {
                    HeatwaveHazardManager.Instance.SetCompletedHazardWavesAuthoritative(1);
                }
                adminInside.ForceFinishCooldownForTestAuthoritative();
                adminInside.RequestOpen(spawnedPlayer);
                bool postWaveHasAttachZeroParts = false;
                bool anyPartOnRestock = false;
                foreach (var it in adminInside.LootItems)
                {
                    if (ScorchedItemCatalog.IsAK47Part(it.Id)) anyPartOnRestock = true;
                    if (ScorchedItemCatalog.IsAttachment(it.Id)) postWaveHasAttachZeroParts = true;
                }

                // DropSupplyBox stays permanently empty (no cooldown restock)
                spawnedPlayer.RequestLootAllContainer(dropSupply);
                bool supplyNoRestockCd = !dropSupply.OnCooldown;

                AssertLive("Live 2&3 - Cooldown Isolation + Post-Craft Gun Part Lockout",
                    preCraftHasPart && insideOnCd && trashUnaffected && zeroPartsPreWave && postWaveHasAttachZeroParts && !anyPartOnRestock && supplyNoRestockCd,
                    $"PrePart={preCraftHasPart}, InsideCD={insideOnCd}, TrashFree={trashUnaffected}, ZeroPartsW0={zeroPartsPreWave}, AttachW1={postWaveHasAttachZeroParts && !anyPartOnRestock}, SupplySingleUse={supplyNoRestockCd}");

                // 3. Live 3D Viewmodel Attachment Sockets + Stat Matrix
                spawnedPlayer.TryAddItemAuthoritative(ItemId.Scope_Great, 1);
                spawnedPlayer.TryAddItemAuthoritative(ItemId.Stabilizer_Great, 1);
                spawnedPlayer.TryAddItemAuthoritative(ItemId.Magazine_Great, 1);
                fps.EnsureViewmodelRig();
                Transform vmRifle = spawnedPlayer.transform.Find("PlayerCamera_Auto")?.Find("FPS_ViewmodelRig")?.Find("Viewmodel_AK47");
                if (vmRifle == null)
                {
                    foreach (Transform t in spawnedPlayer.GetComponentsInChildren<Transform>(true))
                    {
                        if (t.name == "Viewmodel_AK47") { vmRifle = t; break; }
                    }
                }
                bool socketsMounted = vmRifle != null &&
                                      vmRifle.Find(ScorchedAttachmentMountUtility.ScopeSocketName + "/Visual")?.gameObject.activeSelf == true &&
                                      vmRifle.Find(ScorchedAttachmentMountUtility.ScopeSocketName + "/OpticLens")?.gameObject.activeSelf == true &&
                                      vmRifle.Find(ScorchedAttachmentMountUtility.StabilizerSocketName + "/Visual")?.gameObject.activeSelf == true &&
                                      vmRifle.Find(ScorchedAttachmentMountUtility.MagazineSocketName + "/Visual")?.gameObject.activeSelf == true;
                AssertLive("Live 5&6 - 3D Sockets & Auto-Equip Stats",
                    socketsMounted && wpn.EffectiveMagCapacity == 80 && Mathf.Approximately(wpn.TargetAdsFOV, 15f) && Mathf.Approximately(wpn.RecoilAndShakeMultiplier, 0.50f),
                    $"SocketsMounted={socketsMounted}, MagCap={wpn.EffectiveMagCapacity}, AdsFOV={wpn.TargetAdsFOV}, StabMult={wpn.RecoilAndShakeMultiplier}");

                // 4. Live Extraction Pad Hard-Block Test
                var padGo = new GameObject("__TempPad");
                try
                {
                    var pad = padGo.AddComponent<ExtractionPadInteractable>();
                    pad.SetStateAuthoritative(ExtractionPadState.Open);
                    spawnedPlayer.Grid.Clear();
                    spawnedPlayer.TryAddItemAuthoritative(ItemId.Scope_Poor, 1); // Wait: AK is equipped so auto-equip vs Lower tier -> let's queue Scope_Good (while Great is equipped!)
                    spawnedPlayer.TryAddItemAuthoritative(ItemId.Scope_Good, 1);
                    spawnedPlayer.TryAddItemAuthoritative(ItemId.AK47_Receiver, 1);
                    var badGuids = new List<string>();
                    foreach (var it in spawnedPlayer.Grid.Items) badGuids.Add(it.InstanceGuid);
                    pad.DeliverResourcesAuthoritative(spawnedPlayer, string.Join(",", badGuids));
                    bool blockedOnPad = pad.State == ExtractionPadState.Open && spawnedPlayer.Grid.CountTotalAmount(ItemId.Scope_Good) == 1 && spawnedPlayer.Grid.CountTotalAmount(ItemId.AK47_Receiver) == 1;
                    AssertLive("Live 7 - Extraction Pad Rejects Parts & Attachments", blockedOnPad, $"PadStillOpen={pad.State == ExtractionPadState.Open}, ItemsPreserved={blockedOnPad}");
                }
                finally
                {
                    UnityEngine.Object.DestroyImmediate(padGo);
                }
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(adminInsideGo);
                UnityEngine.Object.DestroyImmediate(adminTrashGo);
                UnityEngine.Object.DestroyImmediate(dropSupplyGo);
                if (createdTempPlayer && tempPlayer != null) UnityEngine.Object.DestroyImmediate(tempPlayer);
            }

            Debug.Log($"=== SCORCHED LIVE PLAYMODE TEST ({(allOk ? "ALL PASS" : "FAILURES PRESENT")}) ===\n{sb}");
            if (!allOk) Debug.LogError("[ScorchedLiveTest] Live runtime check failed!");
        }

        private static void EnsureFolder(string path)
        {
            if (AssetDatabase.IsValidFolder(path)) return;
            string[] parts = path.Split('/');
            string cur = parts[0];
            for (int i = 1; i < parts.Length; i++)
            {
                string next = cur + "/" + parts[i];
                if (!AssetDatabase.IsValidFolder(next))
                {
                    AssetDatabase.CreateFolder(cur, parts[i]);
                }
                cur = next;
            }
        }

        private static void ConfigureTextureImporters()
        {
            string[] icons = AssetDatabase.FindAssets("t:Texture2D", new[] { "Assets/UI/ScorchedAttachments" });
            foreach (string guid in icons)
            {
                string p = AssetDatabase.GUIDToAssetPath(guid);
                var imp = AssetImporter.GetAtPath(p) as TextureImporter;
                if (imp == null) continue;
                imp.textureType = TextureImporterType.Sprite;
                imp.spriteImportMode = SpriteImportMode.Single;
                imp.alphaIsTransparency = true;
                imp.mipmapEnabled = false;
                imp.filterMode = FilterMode.Bilinear;
                imp.maxTextureSize = 512;
                imp.SaveAndReimport();
            }

            string[] texs = AssetDatabase.FindAssets("t:Texture2D", new[] { "Assets/Textures/Attachments" });
            foreach (string guid in texs)
            {
                string p = AssetDatabase.GUIDToAssetPath(guid);
                var imp = AssetImporter.GetAtPath(p) as TextureImporter;
                if (imp == null) continue;
                bool isNormal = p.IndexOf("Normal", StringComparison.OrdinalIgnoreCase) >= 0;
                imp.textureType = isNormal ? TextureImporterType.NormalMap : TextureImporterType.Default;
                imp.sRGBTexture = !isNormal;
                imp.wrapMode = TextureWrapMode.Repeat;
                imp.maxTextureSize = 2048;
                imp.SaveAndReimport();
            }
        }

        private static void RegisterAlwaysIncludedShader(string shaderPath)
        {
            Shader s = AssetDatabase.LoadAssetAtPath<Shader>(shaderPath);
            if (s == null) return;

            var gsAssets = AssetDatabase.LoadAllAssetsAtPath("ProjectSettings/GraphicsSettings.asset");
            if (gsAssets == null || gsAssets.Length == 0) return;

            var so = new SerializedObject(gsAssets[0]);
            var prop = so.FindProperty("m_AlwaysIncludedShaders");
            if (prop == null) return;

            for (int i = 0; i < prop.arraySize; i++)
            {
                if (prop.GetArrayElementAtIndex(i).objectReferenceValue == s)
                {
                    return;
                }
            }

            int idx = prop.arraySize;
            prop.InsertArrayElementAtIndex(idx);
            prop.GetArrayElementAtIndex(idx).objectReferenceValue = s;
            so.ApplyModifiedProperties();
            AssetDatabase.SaveAssets();
        }

        private static bool IsShaderInAlwaysIncluded(string shaderName)
        {
            var gsAssets = AssetDatabase.LoadAllAssetsAtPath("ProjectSettings/GraphicsSettings.asset");
            if (gsAssets == null || gsAssets.Length == 0) return false;
            var so = new SerializedObject(gsAssets[0]);
            var prop = so.FindProperty("m_AlwaysIncludedShaders");
            if (prop == null) return false;
            for (int i = 0; i < prop.arraySize; i++)
            {
                var sh = prop.GetArrayElementAtIndex(i).objectReferenceValue as Shader;
                if (sh != null && sh.name == shaderName) return true;
            }
            return false;
        }

        private static void VerifyAndFixSecondFloorLightingInLevel0()
        {
            Scene prevScene = SceneManager.GetActiveScene();
            bool loadedLevel0 = false;
            Scene lvl0 = prevScene;
            if (!string.Equals(prevScene.path, Level0ScenePath, StringComparison.OrdinalIgnoreCase))
            {
                lvl0 = EditorSceneManager.OpenScene(Level0ScenePath, OpenSceneMode.Single);
                loadedLevel0 = true;
            }

            int fixedCount = 0;
            foreach (GameObject root in lvl0.GetRootGameObjects())
            {
                foreach (MeshRenderer mr in root.GetComponentsInChildren<MeshRenderer>(true))
                {
                    string n = mr.gameObject.name;
                    bool is2ndFloor = n.Contains("Mezzanine") || n.Contains("Stair") || n.Contains("Grating") ||
                                      n.Contains("SecondFloor") || (mr.sharedMaterial != null && mr.sharedMaterial.name.Contains("Mezzanine"));
                    if (!is2ndFloor) continue;

                    if (mr.gameObject.layer != 0)
                    {
                        mr.gameObject.layer = 0;
                        fixedCount++;
                    }
                    if (mr.renderingLayerMask == 0 || mr.renderingLayerMask != 1u)
                    {
                        mr.renderingLayerMask = 1u;
                        fixedCount++;
                    }
                }
            }

            if (fixedCount > 0)
            {
                EditorSceneManager.MarkSceneDirty(lvl0);
                EditorSceneManager.SaveScene(lvl0);
            }
            Debug.Log($"[ScorchedUpgradeSetup] Level 0 2nd-floor renderer check complete (adjusted={fixedCount}).");

            if (loadedLevel0 && !string.IsNullOrEmpty(prevScene.path))
            {
                EditorSceneManager.OpenScene(prevScene.path, OpenSceneMode.Single);
            }
        }

        private static void BuildAllAttachmentMeshes()
        {
            SaveMesh(BuildScopePoorMesh(), "Mesh_Scope_Poor");
            SaveMesh(BuildScopeGoodMesh(), "Mesh_Scope_Good");
            SaveMesh(BuildScopeGreatMesh(), "Mesh_Scope_Great");
            SaveMesh(BuildDiscMesh(18), "Mesh_Scope_LensDisc");

            SaveMesh(BuildStabilizerPoorMesh(), "Mesh_Stabilizer_Poor");
            SaveMesh(BuildStabilizerGoodMesh(), "Mesh_Stabilizer_Good");
            SaveMesh(BuildStabilizerGreatMesh(), "Mesh_Stabilizer_Great");

            SaveMesh(BuildMagazinePoorMesh(), "Mesh_Magazine_Poor");
            SaveMesh(BuildMagazineGoodMesh(), "Mesh_Magazine_Good");
            SaveMesh(BuildMagazineGreatMesh(), "Mesh_Magazine_Great");
        }

        private static void SaveMesh(Mesh mesh, string assetName)
        {
            string path = $"{AttachmentResourcesDir}/{assetName}.asset";
            Mesh existing = AssetDatabase.LoadAssetAtPath<Mesh>(path);
            if (existing != null)
            {
                EditorUtility.CopySerialized(mesh, existing);
                UnityEngine.Object.DestroyImmediate(mesh);
                EditorUtility.SetDirty(existing);
            }
            else
            {
                AssetDatabase.CreateAsset(mesh, path);
            }
        }

        private static void BuildAllAttachmentMaterials()
        {
            Shader sh = Shader.Find("Scorched/WeaponAttachment") ?? Shader.Find("Universal Render Pipeline/Lit");
            Texture2D scopeAlb = AssetDatabase.LoadAssetAtPath<Texture2D>("Assets/Textures/Attachments/T_Scope_PBR_Albedo.png");
            Texture2D scopeNrm = AssetDatabase.LoadAssetAtPath<Texture2D>("Assets/Textures/Attachments/T_Scope_PBR_Normal.png");
            Texture2D stabAlb = AssetDatabase.LoadAssetAtPath<Texture2D>("Assets/Textures/Attachments/T_Stabilizer_PBR_Albedo.png");
            Texture2D magAlb = AssetDatabase.LoadAssetAtPath<Texture2D>("Assets/Textures/Attachments/T_Magazine_PBR_Albedo.png");

            CreateOrUpdateAttachmentMat("M_Attachment_Scope_Poor", sh, scopeAlb, scopeNrm, new Color(0.32f, 0.34f, 0.36f, 1f), 0.78f, 0.56f, Color.black, new Color(0.55f, 0.58f, 0.62f, 1f), 0.10f);
            CreateOrUpdateAttachmentMat("M_Attachment_Scope_Good", sh, scopeAlb, scopeNrm, new Color(0.28f, 0.34f, 0.30f, 1f), 0.84f, 0.66f, Color.black, new Color(0.25f, 0.78f, 0.45f, 1f), 0.18f);
            CreateOrUpdateAttachmentMat("M_Attachment_Scope_Great", sh, scopeAlb, scopeNrm, new Color(0.36f, 0.28f, 0.20f, 1f), 0.90f, 0.74f, Color.black, new Color(0.96f, 0.68f, 0.22f, 1f), 0.22f);

            CreateOrUpdateAttachmentMat("M_Attachment_Stabilizer_Poor", sh, stabAlb, scopeNrm, new Color(0.26f, 0.27f, 0.28f, 1f), 0.88f, 0.50f, Color.black, new Color(0.45f, 0.48f, 0.52f, 1f), 0.08f);
            CreateOrUpdateAttachmentMat("M_Attachment_Stabilizer_Good", sh, stabAlb, scopeNrm, new Color(0.24f, 0.29f, 0.26f, 1f), 0.90f, 0.65f, Color.black, new Color(0.22f, 0.78f, 0.46f, 1f), 0.16f);
            CreateOrUpdateAttachmentMat("M_Attachment_Stabilizer_Great", sh, stabAlb, scopeNrm, new Color(0.32f, 0.29f, 0.24f, 1f), 0.92f, 0.76f, Color.black, new Color(0.95f, 0.72f, 0.26f, 1f), 0.24f);

            CreateOrUpdateAttachmentMat("M_Attachment_Magazine_Poor", sh, magAlb, scopeNrm, new Color(0.24f, 0.25f, 0.26f, 1f), 0.82f, 0.52f, Color.black, new Color(0.45f, 0.48f, 0.52f, 1f), 0.08f);
            CreateOrUpdateAttachmentMat("M_Attachment_Magazine_Good", sh, magAlb, scopeNrm, new Color(0.22f, 0.28f, 0.23f, 1f), 0.48f, 0.58f, Color.black, new Color(0.25f, 0.80f, 0.46f, 1f), 0.18f);
            CreateOrUpdateAttachmentMat("M_Attachment_Magazine_Great", sh, magAlb, scopeNrm, new Color(0.28f, 0.24f, 0.19f, 1f), 0.90f, 0.72f, Color.black, new Color(0.98f, 0.70f, 0.22f, 1f), 0.22f);

            CreateOrUpdateAttachmentMat("M_Attachment_Reticle_Red", sh, null, null, new Color(0.12f, 0.02f, 0.02f, 1f), 0.1f, 0.95f, new Color(2.8f, 0.22f, 0.18f, 1f), Color.red, 0.4f);
            CreateOrUpdateAttachmentMat("M_Attachment_Reticle_Emerald", sh, null, null, new Color(0.02f, 0.14f, 0.08f, 1f), 0.1f, 0.96f, new Color(0.20f, 2.6f, 1.15f, 1f), Color.green, 0.4f);
            CreateOrUpdateAttachmentMat("M_Attachment_Reticle_Gold", sh, null, null, new Color(0.14f, 0.10f, 0.02f, 1f), 0.1f, 0.98f, new Color(3.2f, 1.85f, 0.28f, 1f), Color.yellow, 0.4f);
        }

        private static void CreateOrUpdateAttachmentMat(
            string matName, Shader shader, Texture2D albedo, Texture2D normal,
            Color baseColor, float metallic, float smoothness, Color emission, Color accent, float accentStrength)
        {
            string path = $"{AttachmentResourcesDir}/{matName}.mat";
            Material mat = AssetDatabase.LoadAssetAtPath<Material>(path);
            if (mat == null)
            {
                mat = new Material(shader);
                AssetDatabase.CreateAsset(mat, path);
            }
            else
            {
                mat.shader = shader;
            }

            if (albedo != null) mat.SetTexture("_BaseMap", albedo);
            if (normal != null) mat.SetTexture("_BumpMap", normal);
            mat.SetColor("_BaseColor", baseColor);
            mat.SetFloat("_BumpScale", 1.1f);
            mat.SetFloat("_Metallic", metallic);
            mat.SetFloat("_Smoothness", smoothness);
            mat.SetColor("_EmissionColor", emission);
            mat.SetColor("_TierAccent", accent);
            mat.SetFloat("_TierAccentStrength", accentStrength);
            EditorUtility.SetDirty(mat);
        }

        private static void PopulateItemCatalogWithAttachments()
        {
            ScorchedItemCatalog catalog = AssetDatabase.LoadAssetAtPath<ScorchedItemCatalog>(CatalogAssetPath);
            if (catalog == null)
            {
                Debug.LogError($"[ScorchedUpgradeSetup] Could not load {CatalogAssetPath}");
                return;
            }

            UpsertCatalogItem(catalog, ItemId.Scope_Poor, "Poor 1x Reflex Sight", "1X SCOPE", ItemCategory.Scope, ItemGrade.Poor, ItemId.Scope_Good, "Assets/UI/ScorchedAttachments/icon_scope_poor_1x.png");
            UpsertCatalogItem(catalog, ItemId.Scope_Good, "Good 2x Prism Optic", "2X SCOPE", ItemCategory.Scope, ItemGrade.Good, ItemId.Scope_Great, "Assets/UI/ScorchedAttachments/icon_scope_good_2x.png");
            UpsertCatalogItem(catalog, ItemId.Scope_Great, "Great 4x Marksman LPVO", "4X SCOPE", ItemCategory.Scope, ItemGrade.Great, ItemId.None, "Assets/UI/ScorchedAttachments/icon_scope_great_4x.png");

            UpsertCatalogItem(catalog, ItemId.Stabilizer_Poor, "Poor Slant Stabilizer (-10%)", "STAB -10%", ItemCategory.Stabilizer, ItemGrade.Poor, ItemId.Stabilizer_Good, "Assets/UI/ScorchedAttachments/icon_stabilizer_poor_10.png");
            UpsertCatalogItem(catalog, ItemId.Stabilizer_Good, "Good Tactical Stabilizer (-20%)", "STAB -20%", ItemCategory.Stabilizer, ItemGrade.Good, ItemId.Stabilizer_Great, "Assets/UI/ScorchedAttachments/icon_stabilizer_good_20.png");
            UpsertCatalogItem(catalog, ItemId.Stabilizer_Great, "Great Titanium Stabilizer (-50%)", "STAB -50%", ItemCategory.Stabilizer, ItemGrade.Great, ItemId.None, "Assets/UI/ScorchedAttachments/icon_stabilizer_great_50.png");

            UpsertCatalogItem(catalog, ItemId.Magazine_Poor, "Poor 40-Rd Magazine (+10)", "MAG +10", ItemCategory.Magazine, ItemGrade.Poor, ItemId.Magazine_Good, "Assets/UI/ScorchedAttachments/icon_mag_poor_plus10.png");
            UpsertCatalogItem(catalog, ItemId.Magazine_Good, "Good 50-Rd Quad Magazine (+20)", "MAG +20", ItemCategory.Magazine, ItemGrade.Good, ItemId.Magazine_Great, "Assets/UI/ScorchedAttachments/icon_mag_good_plus20.png");
            UpsertCatalogItem(catalog, ItemId.Magazine_Great, "Great 80-Rd Drum Magazine (+50)", "MAG +50", ItemCategory.Magazine, ItemGrade.Great, ItemId.None, "Assets/UI/ScorchedAttachments/icon_mag_great_plus50.png");

            catalog.RebuildLookup();
            EditorUtility.SetDirty(catalog);
        }

        private static void UpsertCatalogItem(
            ScorchedItemCatalog catalog,
            ItemId id,
            string displayName,
            string shortTag,
            ItemCategory category,
            ItemGrade grade,
            ItemId upgradesTo,
            string iconPath)
        {
            ItemDefinition existing = null;
            for (int i = 0; i < catalog.Items.Count; i++)
            {
                if (catalog.Items[i] != null && catalog.Items[i].Id == id)
                {
                    existing = catalog.Items[i];
                    break;
                }
            }

            if (existing == null)
            {
                existing = new ItemDefinition { Id = id };
                catalog.Items.Add(existing);
            }

            existing.DisplayName = displayName;
            existing.ShortTag = shortTag;
            existing.Category = category;
            existing.Grade = grade;
            existing.GridWidth = 1;
            existing.GridHeight = 1;
            existing.IsStackable = false;
            existing.MaxStack = 1;
            existing.RestoreAmount = 0f;
            existing.UpgradesToId = upgradesTo;
            existing.Icon = AssetDatabase.LoadAssetAtPath<Sprite>(iconPath);
        }

        #region Procedural Hard-Surface 3D Attachment Mesh Builders
        private class MeshAccum
        {
            private readonly List<Vector3> _verts = new List<Vector3>();
            private readonly List<Vector3> _norms = new List<Vector3>();
            private readonly List<Vector2> _uvs = new List<Vector2>();
            private readonly List<int> _tris = new List<int>();

            public void AddBox(Vector3 center, Vector3 size, Vector3 euler = default)
            {
                Quaternion rot = Quaternion.Euler(euler);
                Vector3 hs = size * 0.5f;
                Vector3[][] faceCorners =
                {
                    new[] { new Vector3(-hs.x, -hs.y,  hs.z), new Vector3( hs.x, -hs.y,  hs.z), new Vector3( hs.x,  hs.y,  hs.z), new Vector3(-hs.x,  hs.y,  hs.z) }, // +Z
                    new[] { new Vector3( hs.x, -hs.y, -hs.z), new Vector3(-hs.x, -hs.y, -hs.z), new Vector3(-hs.x,  hs.y, -hs.z), new Vector3( hs.x,  hs.y, -hs.z) }, // -Z
                    new[] { new Vector3( hs.x, -hs.y,  hs.z), new Vector3( hs.x, -hs.y, -hs.z), new Vector3( hs.x,  hs.y, -hs.z), new Vector3( hs.x,  hs.y,  hs.z) }, // +X
                    new[] { new Vector3(-hs.x, -hs.y, -hs.z), new Vector3(-hs.x, -hs.y,  hs.z), new Vector3(-hs.x,  hs.y,  hs.z), new Vector3(-hs.x,  hs.y, -hs.z) }, // -X
                    new[] { new Vector3(-hs.x,  hs.y,  hs.z), new Vector3( hs.x,  hs.y,  hs.z), new Vector3( hs.x,  hs.y, -hs.z), new Vector3(-hs.x,  hs.y, -hs.z) }, // +Y
                    new[] { new Vector3(-hs.x, -hs.y, -hs.z), new Vector3( hs.x, -hs.y, -hs.z), new Vector3( hs.x, -hs.y,  hs.z), new Vector3(-hs.x, -hs.y,  hs.z) }, // -Y
                };
                Vector3[] normals = { Vector3.forward, Vector3.back, Vector3.right, Vector3.left, Vector3.up, Vector3.down };
                for (int f = 0; f < 6; f++)
                {
                    int vBase = _verts.Count;
                    Vector3 wn = rot * normals[f];
                    for (int k = 0; k < 4; k++)
                    {
                        _verts.Add(center + rot * faceCorners[f][k]);
                        _norms.Add(wn);
                    }
                    _uvs.Add(new Vector2(0, 0)); _uvs.Add(new Vector2(1, 0));
                    _uvs.Add(new Vector2(1, 1)); _uvs.Add(new Vector2(0, 1));
                    _tris.Add(vBase + 0); _tris.Add(vBase + 1); _tris.Add(vBase + 2);
                    _tris.Add(vBase + 0); _tris.Add(vBase + 2); _tris.Add(vBase + 3);
                }
            }

            public void AddCylinder(Vector3 center, Vector3 axis, float r1, float r2, float length, int segs = 16)
            {
                Quaternion align = Quaternion.FromToRotation(Vector3.forward, axis.normalized);
                float h = length * 0.5f;
                int ringStart = _verts.Count;
                for (int i = 0; i <= segs; i++)
                {
                    float u = (float)i / segs;
                    float a = u * Mathf.PI * 2f;
                    float cs = Mathf.Cos(a), sn = Mathf.Sin(a);
                    Vector3 radial = align * new Vector3(cs, sn, 0f);
                    Vector3 pA = center + align * new Vector3(cs * r1, sn * r1, -h);
                    Vector3 pB = center + align * new Vector3(cs * r2, sn * r2, h);
                    _verts.Add(pA); _norms.Add(radial); _uvs.Add(new Vector2(u, 0f));
                    _verts.Add(pB); _norms.Add(radial); _uvs.Add(new Vector2(u, 1f));
                }
                for (int i = 0; i < segs; i++)
                {
                    int b = ringStart + i * 2;
                    _tris.Add(b); _tris.Add(b + 1); _tris.Add(b + 3);
                    _tris.Add(b); _tris.Add(b + 3); _tris.Add(b + 2);
                }
                AddCap(center - align * (Vector3.forward * h), -(align * Vector3.forward), align, r1, segs, false);
                AddCap(center + align * (Vector3.forward * h), align * Vector3.forward, align, r2, segs, true);
            }

            private void AddCap(Vector3 c, Vector3 n, Quaternion align, float r, int segs, bool flip)
            {
                int vc = _verts.Count;
                _verts.Add(c); _norms.Add(n); _uvs.Add(new Vector2(0.5f, 0.5f));
                for (int i = 0; i <= segs; i++)
                {
                    float a = (float)i / segs * Mathf.PI * 2f;
                    Vector3 dir = new Vector3(Mathf.Cos(a), Mathf.Sin(a), 0f);
                    _verts.Add(c + align * (dir * r));
                    _norms.Add(n);
                    _uvs.Add(new Vector2(Mathf.Cos(a) * 0.5f + 0.5f, Mathf.Sin(a) * 0.5f + 0.5f));
                }
                for (int i = 1; i <= segs; i++)
                {
                    if (flip) { _tris.Add(vc); _tris.Add(vc + i); _tris.Add(vc + i + 1); }
                    else { _tris.Add(vc); _tris.Add(vc + i + 1); _tris.Add(vc + i); }
                }
            }

            public Mesh Build(string name)
            {
                var m = new Mesh { name = name };
                m.SetVertices(_verts);
                m.SetNormals(_norms);
                m.SetUVs(0, _uvs);
                m.SetTriangles(_tris, 0);
                m.RecalculateTangents();
                m.RecalculateBounds();
                return m;
            }
        }

        private static Mesh BuildScopePoorMesh()
        {
            var m = new MeshAccum();
            m.AddBox(new Vector3(0f, 0.005f, 0f), new Vector3(0.026f, 0.011f, 0.055f)); // Rail mount
            m.AddBox(new Vector3(0f, 0.013f, -0.002f), new Vector3(0.030f, 0.008f, 0.044f)); // Deck
            m.AddBox(new Vector3(-0.013f, 0.026f, 0f), new Vector3(0.0045f, 0.024f, 0.038f)); // Left hood wall
            m.AddBox(new Vector3(0.013f, 0.026f, 0f), new Vector3(0.0045f, 0.024f, 0.038f));  // Right hood wall
            m.AddBox(new Vector3(0f, 0.039f, 0f), new Vector3(0.030f, 0.0045f, 0.038f));     // Top hood roof
            m.AddCylinder(new Vector3(0.016f, 0.022f, -0.006f), Vector3.right, 0.005f, 0.005f, 0.007f, 12); // Windage knob
            return m.Build("Mesh_Scope_Poor");
        }

        private static Mesh BuildScopeGoodMesh()
        {
            var m = new MeshAccum();
            m.AddBox(new Vector3(0f, 0.006f, 0f), new Vector3(0.028f, 0.012f, 0.088f)); // Picatinny base
            m.AddBox(new Vector3(-0.012f, 0.015f, -0.025f), new Vector3(0.008f, 0.010f, 0.018f)); // Clamp nut 1
            m.AddBox(new Vector3(-0.012f, 0.015f, 0.025f), new Vector3(0.008f, 0.010f, 0.018f));  // Clamp nut 2
            m.AddCylinder(new Vector3(0f, 0.026f, 0f), Vector3.forward, 0.0165f, 0.0195f, 0.115f, 18); // Prism body
            m.AddCylinder(new Vector3(0f, 0.026f, 0.062f), Vector3.forward, 0.020f, 0.022f, 0.026f, 18); // Objective bell
            m.AddCylinder(new Vector3(0f, 0.047f, 0.01f), Vector3.forward, 0.0045f, 0.0045f, 0.065f, 10); // Top fiber tube
            m.AddCylinder(new Vector3(0.019f, 0.026f, 0f), Vector3.right, 0.006f, 0.006f, 0.010f, 12); // Side turret
            return m.Build("Mesh_Scope_Good");
        }

        private static Mesh BuildScopeGreatMesh()
        {
            var m = new MeshAccum();
            m.AddBox(new Vector3(0f, 0.006f, 0f), new Vector3(0.026f, 0.012f, 0.125f)); // Cantilever rail
            m.AddBox(new Vector3(0f, 0.018f, -0.042f), new Vector3(0.026f, 0.018f, 0.022f)); // Rear ring stem
            m.AddBox(new Vector3(0f, 0.018f, 0.036f), new Vector3(0.026f, 0.018f, 0.022f));  // Front ring stem
            m.AddCylinder(new Vector3(0f, 0.028f, -0.042f), Vector3.forward, 0.020f, 0.020f, 0.024f, 18); // Rear clamp ring
            m.AddCylinder(new Vector3(0f, 0.028f, 0.036f), Vector3.forward, 0.020f, 0.020f, 0.024f, 18);  // Front clamp ring
            m.AddCylinder(new Vector3(0f, 0.028f, 0f), Vector3.forward, 0.0155f, 0.0155f, 0.165f, 18);   // Main 30mm tube
            m.AddCylinder(new Vector3(0f, 0.028f, -0.088f), Vector3.forward, 0.021f, 0.016f, 0.045f, 18); // Ocular bell
            m.AddCylinder(new Vector3(0f, 0.028f, 0.098f), Vector3.forward, 0.016f, 0.0235f, 0.056f, 18); // Objective sunshade bell
            m.AddCylinder(new Vector3(0f, 0.048f, -0.002f), Vector3.up, 0.009f, 0.009f, 0.016f, 14);      // Elevation turret
            m.AddCylinder(new Vector3(0.020f, 0.028f, -0.002f), Vector3.right, 0.0085f, 0.0085f, 0.016f, 14); // Windage turret
            return m.Build("Mesh_Scope_Great");
        }

        private static Mesh BuildDiscMesh(int segs)
        {
            var m = new MeshAccum();
            m.AddCylinder(Vector3.zero, Vector3.forward, 1f, 1f, 0.08f, segs);
            return m.Build("Mesh_Scope_LensDisc");
        }

        private static Mesh BuildStabilizerPoorMesh()
        {
            var m = new MeshAccum();
            m.AddCylinder(new Vector3(0f, 0f, 0.018f), Vector3.forward, 0.012f, 0.0115f, 0.044f, 16); // Slant steel collar
            m.AddCylinder(new Vector3(0f, 0f, 0.042f), Vector3.forward, 0.0125f, 0.010f, 0.018f, 16); // Slant tip
            return m.Build("Mesh_Stabilizer_Poor");
        }

        private static Mesh BuildStabilizerGoodMesh()
        {
            var m = new MeshAccum();
            m.AddCylinder(new Vector3(0f, 0f, 0.012f), Vector3.forward, 0.0135f, 0.0135f, 0.024f, 16); // Thread base
            m.AddBox(new Vector3(0f, 0f, 0.048f), new Vector3(0.026f, 0.023f, 0.058f));               // CNC baffle block
            m.AddBox(new Vector3(0f, 0f, 0.036f), new Vector3(0.029f, 0.014f, 0.010f));               // Chamber 1 flange
            m.AddBox(new Vector3(0f, 0f, 0.060f), new Vector3(0.029f, 0.014f, 0.010f));               // Chamber 2 flange
            return m.Build("Mesh_Stabilizer_Good");
        }

        private static Mesh BuildStabilizerGreatMesh()
        {
            var m = new MeshAccum();
            m.AddCylinder(new Vector3(0f, 0f, 0.014f), Vector3.forward, 0.018f, 0.018f, 0.028f, 18); // QD locking collar
            m.AddCylinder(new Vector3(0f, 0f, 0.095f), Vector3.forward, 0.0205f, 0.0205f, 0.145f, 20); // Suppressor body
            m.AddCylinder(new Vector3(0f, 0f, 0.055f), Vector3.forward, 0.0218f, 0.0218f, 0.012f, 20); // Baffle ring 1
            m.AddCylinder(new Vector3(0f, 0f, 0.135f), Vector3.forward, 0.0218f, 0.0218f, 0.012f, 20); // Baffle ring 2
            m.AddCylinder(new Vector3(0f, 0f, 0.172f), Vector3.forward, 0.0195f, 0.0155f, 0.016f, 18); // Fluted crown cap
            return m.Build("Mesh_Stabilizer_Great");
        }

        private static Mesh BuildMagazinePoorMesh()
        {
            var m = new MeshAccum();
            m.AddBox(new Vector3(0f, -0.045f, 0.008f), new Vector3(0.026f, 0.095f, 0.058f), new Vector3(8f, 0f, 0f));
            m.AddBox(new Vector3(0f, -0.125f, 0.032f), new Vector3(0.025f, 0.092f, 0.056f), new Vector3(22f, 0f, 0f));
            m.AddBox(new Vector3(0f, -0.168f, 0.048f), new Vector3(0.030f, 0.010f, 0.062f), new Vector3(22f, 0f, 0f)); // Floorplate
            return m.Build("Mesh_Magazine_Poor");
        }

        private static Mesh BuildMagazineGoodMesh()
        {
            var m = new MeshAccum();
            m.AddBox(new Vector3(0f, -0.055f, 0.010f), new Vector3(0.036f, 0.115f, 0.064f), new Vector3(9f, 0f, 0f)); // Quad-stack upper
            m.AddBox(new Vector3(0f, -0.145f, 0.038f), new Vector3(0.038f, 0.105f, 0.066f), new Vector3(19f, 0f, 0f)); // Quad-stack lower
            m.AddBox(new Vector3(0f, -0.194f, 0.054f), new Vector3(0.042f, 0.014f, 0.072f), new Vector3(19f, 0f, 0f)); // Reinforced basepad
            return m.Build("Mesh_Magazine_Good");
        }

        private static Mesh BuildMagazineGreatMesh()
        {
            var m = new MeshAccum();
            m.AddBox(new Vector3(0f, -0.035f, 0.004f), new Vector3(0.028f, 0.085f, 0.056f), new Vector3(8f, 0f, 0f)); // Feed tower
            m.AddCylinder(new Vector3(-0.048f, -0.115f, 0.020f), Vector3.forward, 0.048f, 0.048f, 0.062f, 22);       // Left drum
            m.AddCylinder(new Vector3(0.048f, -0.115f, 0.020f), Vector3.forward, 0.048f, 0.048f, 0.062f, 22);        // Right drum
            m.AddCylinder(new Vector3(0f, -0.115f, 0.054f), Vector3.forward, 0.016f, 0.014f, 0.016f, 14);            // Tension winder knob
            return m.Build("Mesh_Magazine_Great");
        }
        #endregion
    }
}
