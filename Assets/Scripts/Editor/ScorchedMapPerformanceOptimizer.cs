using System;
using System.Collections.Generic;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;
using UnityEngine.SceneManagement;
using BKPureNature;
using Scorched.Survival;

namespace Scorched.EditorTools
{
    /// <summary>
    /// Applies comprehensive large-map rendering, LOD, shadow-pruning, GPU-instancing,
    /// terrain-billboard, missing-script cleanup, and Static Occlusion Culling optimizations
    /// to PVE Map without breaking visuals or scene hierarchy.
    /// </summary>
    public static class ScorchedMapPerformanceOptimizer
    {
        private const string PveMapPath = "Assets/Scenes/PVE Map.unity";

        [MenuItem("Tools/SCORCHED/Optimize PVE Map Performance")]
        public static void OptimizePveMapMenu()
        {
            string summary = OptimizePveMap();
            Debug.Log("[ScorchedMapPerformanceOptimizer] " + summary);
        }

        public static string OptimizePveMap()
        {
            Scene scene = EditorSceneManager.OpenScene(PveMapPath, OpenSceneMode.Single);

            int missingScriptsRemoved = 0;
            int batchStaticClearedFromLods = 0;
            int materialsInstanced = 0;
            int shadowsDisabled = 0;
            int occluderStrippedSmall = 0;
            int lodGroupsTuned = 0;

            // 1. Clean missing scripts (e.g., stale HDRP Decal scripts on Decals group)
            foreach (GameObject root in scene.GetRootGameObjects())
            {
                var stack = new Stack<Transform>();
                stack.Push(root.transform);
                while (stack.Count > 0)
                {
                    Transform t = stack.Pop();
                    missingScriptsRemoved += GameObjectUtility.RemoveMonoBehavioursWithMissingScript(t.gameObject);
                    for (int i = 0; i < t.childCount; i++)
                    {
                        stack.Push(t.GetChild(i));
                    }
                }
            }

            // 2. Optimize all MeshRenderers, Materials, Static Flags, and Shadow Casters
            var allLods = UnityEngine.Object.FindObjectsByType<LODGroup>(FindObjectsInactive.Include);
            var lodChildRenderers = new HashSet<MeshRenderer>();

            for (int i = 0; i < allLods.Length; i++)
            {
                LODGroup lg = allLods[i];
                if (lg == null) continue;

                MeshRenderer[] childRends = lg.GetComponentsInChildren<MeshRenderer>(true);
                float maxExtent = 0f;
                for (int r = 0; r < childRends.Length; r++)
                {
                    MeshRenderer mr = childRends[r];
                    if (mr == null) continue;
                    lodChildRenderers.Add(mr);
                    float mag = mr.bounds.size.magnitude;
                    if (mag > maxExtent) maxExtent = mag;

                    // Critical: removing BatchingStatic from LODGroup children lets GPU Instancing,
                    // SRP Batcher, and LOD0/1/2/Culled culling work properly instead of merging 13.3M tris!
                    StaticEditorFlags flags = GameObjectUtility.GetStaticEditorFlags(mr.gameObject);
                    if ((flags & StaticEditorFlags.BatchingStatic) != 0)
                    {
                        flags &= ~StaticEditorFlags.BatchingStatic;
                        batchStaticClearedFromLods++;
                    }

                    // Only large macro structures (buildings/cliffs >= 4.5m) should act as Umbra Occluders
                    if (mag < 4.5f && (flags & StaticEditorFlags.OccluderStatic) != 0)
                    {
                        flags &= ~StaticEditorFlags.OccluderStatic;
                        occluderStrippedSmall++;
                    }
                    flags |= StaticEditorFlags.OccludeeStatic;
                    GameObjectUtility.SetStaticEditorFlags(mr.gameObject, flags);
                }

                // Tighten LOD transitions smoothly for large-scale terrain sightlines
                LOD[] lods = lg.GetLODs();
                if (lods != null && lods.Length >= 2)
                {
                    bool modified = false;
                    float targetCull;
                    if (maxExtent < 4.0f) targetCull = 0.032f;
                    else if (maxExtent < 12.0f) targetCull = 0.020f;
                    else if (maxExtent < 24.0f) targetCull = 0.013f;
                    else targetCull = 0.008f;

                    int last = lods.Length - 1;
                    if (lods[last].screenRelativeTransitionHeight < targetCull)
                    {
                        lods[last].screenRelativeTransitionHeight = targetCull;
                        modified = true;
                    }

                    if (lods.Length >= 3)
                    {
                        float minLod0 = maxExtent < 10.0f ? 0.36f : 0.42f;
                        float minLod1 = maxExtent < 10.0f ? 0.14f : 0.17f;
                        if (lods[0].screenRelativeTransitionHeight < minLod0)
                        {
                            lods[0].screenRelativeTransitionHeight = minLod0;
                            modified = true;
                        }
                        if (lods[1].screenRelativeTransitionHeight < minLod1)
                        {
                            lods[1].screenRelativeTransitionHeight = minLod1;
                            modified = true;
                        }
                        // Guarantee strictly descending LOD heights
                        for (int k = 1; k < lods.Length; k++)
                        {
                            if (lods[k].screenRelativeTransitionHeight >= lods[k - 1].screenRelativeTransitionHeight)
                            {
                                lods[k].screenRelativeTransitionHeight = lods[k - 1].screenRelativeTransitionHeight * 0.5f;
                                modified = true;
                            }
                        }
                    }

                    if (modified)
                    {
                        lg.SetLODs(lods);
                        lodGroupsTuned++;
                    }
                }
                if (lg.fadeMode != LODFadeMode.None || lg.animateCrossFading)
                {
                    lg.fadeMode = LODFadeMode.None;
                    lg.animateCrossFading = false;
                }
            }

            var allRenderers = UnityEngine.Object.FindObjectsByType<MeshRenderer>(FindObjectsInactive.Include);
            for (int i = 0; i < allRenderers.Length; i++)
            {
                MeshRenderer mr = allRenderers[i];
                if (mr == null) continue;

                Material[] mats = mr.sharedMaterials;
                bool isGlassOrRunway = false;
                if (mats != null)
                {
                    for (int m = 0; m < mats.Length; m++)
                    {
                        Material mat = mats[m];
                        if (mat == null) continue;
                        if (!mat.enableInstancing)
                        {
                            mat.enableInstancing = true;
                            EditorUtility.SetDirty(mat);
                            materialsInstanced++;
                        }
                        if (mat.shader != null &&
                            (mat.shader.name.Contains("Glass", StringComparison.OrdinalIgnoreCase) ||
                             mat.shader.name.Contains("Runway", StringComparison.OrdinalIgnoreCase)))
                        {
                            isGlassOrRunway = true;
                        }
                    }
                }

                // Prune unnecessary shadow casters: distant LOD2/LOD3 meshes, glass/runway decals, tiny props (<2.4m)
                bool isDistantLod = mr.name.Contains("_LOD2", StringComparison.OrdinalIgnoreCase) ||
                                    mr.name.Contains("_LOD3", StringComparison.OrdinalIgnoreCase);
                bool isSmallProp = mr.bounds.size.magnitude < 2.4f;
                if ((isDistantLod || isGlassOrRunway || isSmallProp) && mr.shadowCastingMode != ShadowCastingMode.Off)
                {
                    mr.shadowCastingMode = ShadowCastingMode.Off;
                    shadowsDisabled++;
                }

                // Disable unused Light Probes / Reflection Probes overhead on minor meshes if not needed cleanly
                if (isSmallProp || isDistantLod)
                {
                    mr.reflectionProbeUsage = ReflectionProbeUsage.Off;
                }
            }

            // 3. Optimize Terrain & 28k+ Trees
            Terrain[] terrains = UnityEngine.Object.FindObjectsByType<Terrain>(FindObjectsInactive.Include);
            for (int i = 0; i < terrains.Length; i++)
            {
                Terrain ter = terrains[i];
                if (ter == null) continue;

                ter.drawInstanced = true;
                ter.heightmapPixelError = 10f;
                ter.basemapDistance = 600f;
                ter.treeDistance = 580f;
                ter.treeBillboardDistance = 80f;
                ter.treeCrossFadeLength = 15f;
                ter.treeMaximumFullLODCount = 24;
                ter.detailObjectDistance = 0f;
                ter.shadowCastingMode = ShadowCastingMode.On;
                if (ter.terrainData != null)
                {
                    var instances = ter.terrainData.treeInstances;
                    bool changedTint = false;
                    for (int k = 0; k < instances.Length; k++)
                    {
                        Color32 targetTint = instances[k].prototypeIndex == 1
                            ? new Color32(40, 44, 52, 255)
                            : new Color32(72, 76, 72, 255);
                        instances[k].color = targetTint;
                        instances[k].lightmapColor = targetTint;
                        changedTint = true;
                    }
                    if (changedTint)
                    {
                        ter.terrainData.treeInstances = instances;
                    }
                    ter.terrainData.RefreshPrototypes();
                    EditorUtility.SetDirty(ter.terrainData);
                }
                ter.Flush();
                EditorUtility.SetDirty(ter);
            }

            // Ensure an OcclusionArea spans the playable map so Umbra computes PVS cells cleanly
            var occAreaGo = GameObject.Find("_OcclusionArea_PVE");
            if (occAreaGo == null)
            {
                occAreaGo = new GameObject("_OcclusionArea_PVE");
            }
            var occArea = occAreaGo.GetComponent<OcclusionArea>();
            if (occArea == null)
            {
                occArea = occAreaGo.AddComponent<OcclusionArea>();
            }
            if (terrains.Length > 0 && terrains[0] != null && terrains[0].terrainData != null)
            {
                Bounds tb = terrains[0].terrainData.bounds;
                occAreaGo.transform.position = terrains[0].transform.position + tb.center;
                occArea.center = Vector3.zero;
                occArea.size = new Vector3(Mathf.Min(tb.size.x, 1200f), 140f, Mathf.Min(tb.size.z, 900f));
            }
            else
            {
                occAreaGo.transform.position = Vector3.zero;
                occArea.center = Vector3.zero;
                occArea.size = new Vector3(1000f, 120f, 800f);
            }
            EditorUtility.SetDirty(occAreaGo);

            // 4. Optimize Cameras & attach Runtime Large-Map Optimizer
            Camera[] cams = UnityEngine.Object.FindObjectsByType<Camera>(FindObjectsInactive.Include);
            for (int i = 0; i < cams.Length; i++)
            {
                Camera cam = cams[i];
                if (cam == null) continue;
                cam.useOcclusionCulling = true;
                if (cam.farClipPlane > 580f)
                {
                    cam.farClipPlane = 580f;
                }
                if (cam.GetComponent<ScorchedLargeMapRuntimeOptimizer>() == null)
                {
                    cam.gameObject.AddComponent<ScorchedLargeMapRuntimeOptimizer>();
                }
                EditorUtility.SetDirty(cam);
            }

            // Ensure scene-wide optimizer object even if player spawns their own camera dynamically
            if (UnityEngine.Object.FindAnyObjectByType<ScorchedLargeMapRuntimeOptimizer>() == null)
            {
                var optGo = new GameObject("_PVEMapPerformanceOptimizer");
                optGo.AddComponent<ScorchedLargeMapRuntimeOptimizer>();
            }

            // 5. Disable unused baked GI runtime overhead & bake Static Occlusion Culling
            Lightmapping.bakedGI = false;
            Lightmapping.realtimeGI = false;

            StaticOcclusionCulling.smallestOccluder = 5.0f;
            StaticOcclusionCulling.smallestHole = 0.35f;
            StaticOcclusionCulling.backfaceThreshold = 100.0f;
            StaticOcclusionCulling.Compute();

            EditorSceneManager.MarkSceneDirty(scene);
            EditorSceneManager.SaveScene(scene);

            return $"Optimized '{scene.name}': MissingScriptsRemoved={missingScriptsRemoved}, LodBatchStaticCleared={batchStaticClearedFromLods}, SmallOccludersStripped={occluderStrippedSmall}, LODGroupsTuned={lodGroupsTuned}, ShadowsPruned={shadowsDisabled}, MatsInstanced={materialsInstanced}, UmbraOcclusionData={StaticOcclusionCulling.umbraDataSize}B";
        }

        [MenuItem("Tools/SCORCHED/Apply Night Thunderstorm to PVE Map")]
        public static void ApplyPveNightStormMenu()
        {
            string res = ApplyPveNightStormAtmosphere();
            Debug.Log("[ScorchedMapPerformanceOptimizer] " + res);
        }

        public static string ApplyPveNightStormAtmosphere()
        {
            const string SkyTexPath = "Assets/Textures/MonsoonDeluge/tex_pve_night_thunderstorm_sky.png";
            const string SkyMatPath = "Assets/Materials/Monsoon/M_PVENightStormSkybox.mat";

            AssetDatabase.ImportAsset(SkyTexPath, ImportAssetOptions.ForceUpdate);
            var texImporter = AssetImporter.GetAtPath(SkyTexPath) as TextureImporter;
            if (texImporter != null)
            {
                texImporter.textureType = TextureImporterType.Default;
                texImporter.sRGBTexture = true;
                texImporter.mipmapEnabled = false;
                texImporter.wrapModeU = TextureWrapMode.Repeat;
                texImporter.wrapModeV = TextureWrapMode.Clamp;
                texImporter.maxTextureSize = 2048;
                texImporter.SaveAndReimport();
            }

            Texture2D panoSkyTex = AssetDatabase.LoadAssetAtPath<Texture2D>(SkyTexPath);
            Texture2D cloudDetailTex = AssetDatabase.LoadAssetAtPath<Texture2D>("Assets/Textures/MonsoonDeluge/tex_night_storm_clouds_albedo.png");
            Shader panoShader = Shader.Find("Scorched/Sky/ScorchedPanoramicStormNightSkybox");

            Material skyMat = AssetDatabase.LoadAssetAtPath<Material>(SkyMatPath);
            if (skyMat == null && panoShader != null)
            {
                skyMat = new Material(panoShader);
                AssetDatabase.CreateAsset(skyMat, SkyMatPath);
            }
            if (skyMat != null)
            {
                if (panoShader != null && skyMat.shader != panoShader) skyMat.shader = panoShader;
                if (panoSkyTex != null) skyMat.SetTexture("_MainTex", panoSkyTex);
                if (cloudDetailTex != null) skyMat.SetTexture("_CloudDetailTex", cloudDetailTex);
                skyMat.SetColor("_Tint", new Color(0.82f, 0.88f, 0.98f, 1f));
                skyMat.SetFloat("_Exposure", 1.05f);
                EditorUtility.SetDirty(skyMat);
                AssetDatabase.SaveAssets();
            }
            else
            {
                skyMat = AssetDatabase.LoadAssetAtPath<Material>("Assets/Materials/Monsoon/M_StormNightSkybox.mat");
            }

            Scene scene = EditorSceneManager.OpenScene(PveMapPath, OpenSceneMode.Single);

            MonsoonResourceManifest manifest = AssetDatabase.LoadAssetAtPath<MonsoonResourceManifest>("Assets/Resources/MonsoonResourceManifest.asset");
            AudioClip rainLoopClip = AssetDatabase.LoadAssetAtPath<AudioClip>("Assets/Audio/SFX/Ambient/amb_monsoon_deluge_loop.wav");

            if (skyMat != null)
            {
                RenderSettings.skybox = skyMat;
            }

            RenderSettings.fog = true;
            RenderSettings.fogMode = FogMode.ExponentialSquared;
            RenderSettings.fogColor = new Color(0.024f, 0.038f, 0.064f, 1f);
            RenderSettings.fogDensity = 0.0028f;
            RenderSettings.ambientMode = AmbientMode.Trilight;
            RenderSettings.ambientSkyColor = new Color(0.045f, 0.070f, 0.115f, 1f);
            RenderSettings.ambientEquatorColor = new Color(0.032f, 0.050f, 0.082f, 1f);
            RenderSettings.ambientGroundColor = new Color(0.015f, 0.022f, 0.034f, 1f);
            RenderSettings.reflectionIntensity = 0.35f;

            Light sun = RenderSettings.sun != null ? RenderSettings.sun : UnityEngine.Object.FindAnyObjectByType<Light>();
            if (sun != null)
            {
                sun.type = LightType.Directional;
                sun.transform.rotation = Quaternion.Euler(36f, -135f, 0f);
                sun.color = new Color(0.36f, 0.50f, 0.76f, 1f);
                sun.intensity = 0.22f;
                RenderSettings.sun = sun;
                EditorUtility.SetDirty(sun);
            }

            GameObject stormGo = GameObject.Find("_PVENightStormController");
            if (stormGo == null)
            {
                stormGo = new GameObject("_PVENightStormController");
            }
            var storm = stormGo.GetComponent<ScorchedNightStormController>();
            if (storm == null)
            {
                storm = stormGo.AddComponent<ScorchedNightStormController>();
            }

            string atmoMatPath = AssetDatabase.GUIDToAssetPath("3e24588035f634a4ca7eeb37d8d91333");
            Material droughtAtmoMat = !string.IsNullOrEmpty(atmoMatPath) ? AssetDatabase.LoadAssetAtPath<Material>(atmoMatPath) : null;

            var so = new SerializedObject(storm);
            if (skyMat != null) so.FindProperty("_stormSkyboxTemplate").objectReferenceValue = skyMat;
            if (manifest != null) so.FindProperty("_manifest").objectReferenceValue = manifest;
            if (rainLoopClip != null) so.FindProperty("_heavyRainLoopClip").objectReferenceValue = rainLoopClip;
            if (droughtAtmoMat != null) so.FindProperty("_droughtAtmospherePassMat").objectReferenceValue = droughtAtmoMat;
            PureVolumetricFog volFog = EnsurePureVolumetricFogInActiveScene(sun);
            if (volFog != null) so.FindProperty("_volumetricFog").objectReferenceValue = volFog;
            so.FindProperty("_moonlightColor").colorValue = new Color(0.36f, 0.50f, 0.76f, 1f);
            so.FindProperty("_moonlightIntensity").floatValue = 0.22f;
            so.FindProperty("_lightningLightPeak").floatValue = 1.95f;
            so.FindProperty("_stormFogColor").colorValue = new Color(0.024f, 0.038f, 0.064f, 1f);
            so.FindProperty("_stormFogDensity").floatValue = 0.0014f;
            so.FindProperty("_rainEmissionRate").floatValue = 1200f;
            so.FindProperty("_outerRainEmissionRate").floatValue = 500f;
            so.FindProperty("_splashEmissionRate").floatValue = 320f;
            so.FindProperty("_windMistEmissionRate").floatValue = 0f;
            so.ApplyModifiedPropertiesWithoutUndo();
            EditorUtility.SetDirty(stormGo);

            EnsurePureVolumetricFogRendererFeature("Assets/Settings/PC_Renderer.asset");
            EnsurePureVolumetricFogRendererFeature("Assets/Settings/Mobile_Renderer.asset");
            AssetDatabase.SaveAssets();

            EditorSceneManager.MarkSceneDirty(scene);
            EditorSceneManager.SaveScene(scene);

            return $"Applied Night Thunderstorm + Hard Rain + Pure Volumetric Fog to '{scene.name}' (Skybox={skyMat?.name}, Shader={skyMat?.shader?.name}, RainClip={rainLoopClip?.name}, VolFog={(volFog != null)})";
        }

        [MenuItem("Tools/SCORCHED/Apply PVE Night Pure Volumetric Fog")]
        public static void ApplyPveVolumetricFogMenu()
        {
            string summary = ApplyPveVolumetricFog();
            Debug.Log("[ScorchedMapPerformanceOptimizer] " + summary);
        }

        public static string ApplyPveVolumetricFog()
        {
            Scene scene = EditorSceneManager.OpenScene(PveMapPath, OpenSceneMode.Single);
            Light sun = RenderSettings.sun != null ? RenderSettings.sun : UnityEngine.Object.FindAnyObjectByType<Light>();
            PureVolumetricFog volFog = EnsurePureVolumetricFogInActiveScene(sun);

            EnsurePureVolumetricFogRendererFeature("Assets/Settings/PC_Renderer.asset");
            EnsurePureVolumetricFogRendererFeature("Assets/Settings/Mobile_Renderer.asset");

            var storm = UnityEngine.Object.FindAnyObjectByType<ScorchedNightStormController>();
            if (storm != null)
            {
                var stormSo = new SerializedObject(storm);
                if (volFog != null) stormSo.FindProperty("_volumetricFog").objectReferenceValue = volFog;
                stormSo.FindProperty("_stormFogDensity").floatValue = 0.0014f;
                stormSo.ApplyModifiedPropertiesWithoutUndo();
                EditorUtility.SetDirty(storm);
            }

            RenderSettings.fogDensity = 0.0014f;
            AssetDatabase.SaveAssets();
            EditorSceneManager.MarkSceneDirty(scene);
            EditorSceneManager.SaveScene(scene);

            return $"Applied Pure Volumetric Fog to '{scene.name}' (HalfResFeature=True, VolFog={(volFog != null)})";
        }

        private static PureVolumetricFog EnsurePureVolumetricFogInActiveScene(Light directionalSun)
        {
            GameObject fogGo = GameObject.Find("_PVEPureVolumetricFog");
            if (fogGo == null)
            {
                fogGo = new GameObject("_PVEPureVolumetricFog");
            }
            var fog = fogGo.GetComponent<PureVolumetricFog>();
            if (fog == null)
            {
                fog = fogGo.AddComponent<PureVolumetricFog>();
            }

            Terrain activeTerrain = Terrain.activeTerrain;
            var so = new SerializedObject(fog);
            var terrainsProp = so.FindProperty("terrains");
            terrainsProp.ClearArray();
            if (activeTerrain != null)
            {
                terrainsProp.InsertArrayElementAtIndex(0);
                terrainsProp.GetArrayElementAtIndex(0).objectReferenceValue = activeTerrain;
                so.FindProperty("findActiveTerrainsAutomatically").boolValue = false;
            }
            else
            {
                so.FindProperty("findActiveTerrainsAutomatically").boolValue = true;
            }

            // Bounds & terrain hugging
            so.FindProperty("horizontalPadding").floatValue = 40f;
            so.FindProperty("bottomPadding").floatValue = 20f;
            so.FindProperty("topPadding").floatValue = 120f;
            so.FindProperty("terrainEdgeFade").floatValue = 20f;
            so.FindProperty("terrainFollow").floatValue = 0.9f;
            so.FindProperty("rebuildWhenTerrainChanges").boolValue = true;

            // Dense night-rain low horror mist: crisp close combat inside 9m, heavy brooding fog farther out
            so.FindProperty("density").floatValue = 0.0115f;
            so.FindProperty("groundFogHeight").floatValue = 18f;
            so.FindProperty("topSoftness").floatValue = 8f;
            so.FindProperty("nearFadeDistance").floatValue = 9f;
            so.FindProperty("maximumFogDistance").floatValue = 280f;
            so.FindProperty("farFadeStart").floatValue = 0.55f;

            // Wind-sheared drifting storm rain mist
            so.FindProperty("noiseTextureResolution").intValue = 64;
            so.FindProperty("largeNoiseScale").floatValue = 140f;
            so.FindProperty("detailNoiseScale").floatValue = 36f;
            so.FindProperty("noiseAmount").floatValue = 0.55f;
            so.FindProperty("noiseFloor").floatValue = 0.22f;
            so.FindProperty("noiseContrast").floatValue = 1.45f;
            so.FindProperty("noiseStrength").floatValue = 1.35f;
            so.FindProperty("noiseCoverage").floatValue = 0.58f;
            so.FindProperty("noiseHeightDistortion").floatValue = 3.5f;
            so.FindProperty("verticalNoiseShear").floatValue = 0.008f;
            so.FindProperty("windDirection").vector2Value = new Vector2(0.32f, 0.95f);
            so.FindProperty("windSpeed").floatValue = 9.5f;

            // Night storm color + restrained lightning scatter so strikes never white-out
            so.FindProperty("followSceneFogColor").boolValue = false;
            so.FindProperty("fogColor").colorValue = new Color(0.24f, 0.32f, 0.44f, 1f);
            so.FindProperty("followSceneAmbientColor").boolValue = true;
            so.FindProperty("ambientStrength").floatValue = 1.25f;
            so.FindProperty("ambientShadowStrength").floatValue = 0.65f;
            so.FindProperty("sunStrength").floatValue = 0.38f;
            so.FindProperty("sunScattering").floatValue = 0.07f;
            so.FindProperty("anisotropy").floatValue = 0.35f;
            so.FindProperty("directionalLight").objectReferenceValue = directionalSun;

            // Fast, smooth raymarching tuned for Half-res URP feature
            so.FindProperty("useSceneDepth").boolValue = true;
            so.FindProperty("depthBias").floatValue = 0f;
            so.FindProperty("maximumRaySteps").intValue = 20;
            so.FindProperty("minimumRaySteps").intValue = 6;
            so.FindProperty("targetStepLength").floatValue = 22f;
            so.FindProperty("rayJitterStrength").floatValue = 1f;
            so.FindProperty("noiseMipBias").floatValue = 0.5f;
            so.FindProperty("noiseFilterScale").floatValue = 0.7f;
            so.FindProperty("rayStepSmoothing").floatValue = 1f;

            // Real-time volumetric shadows for moonlight & lightning shafts
            so.FindProperty("enableVolumetricShadows").boolValue = true;
            so.FindProperty("terrainCastsFogShadows").boolValue = true;
            so.FindProperty("useUnityRealtimeShadows").boolValue = true;
            so.FindProperty("shadowStrength").floatValue = 0.70f;
            so.FindProperty("shadowDistance").floatValue = 240f;
            so.FindProperty("terrainShadowBias").floatValue = 0f;
            so.FindProperty("fogSelfShadowStrength").floatValue = 1.25f;

            so.ApplyModifiedPropertiesWithoutUndo();
            fog.Refresh();
            EditorUtility.SetDirty(fogGo);
            return fog;
        }

        private static void EnsurePureVolumetricFogRendererFeature(string rendererAssetPath)
        {
            var rd = AssetDatabase.LoadAssetAtPath<ScriptableRendererData>(rendererAssetPath);
            if (rd == null) return;

            PureVolumetricFogRendererFeature feature = null;
            for (int i = 0; i < rd.rendererFeatures.Count; i++)
            {
                if (rd.rendererFeatures[i] is PureVolumetricFogRendererFeature existing)
                {
                    feature = existing;
                    break;
                }
            }

            if (feature == null)
            {
                feature = ScriptableObject.CreateInstance<PureVolumetricFogRendererFeature>();
                feature.name = "PureVolumetricFogRendererFeature";
                AssetDatabase.AddObjectToAsset(feature, rd);

                var rdSo = new SerializedObject(rd);
                var featuresProp = rdSo.FindProperty("m_RendererFeatures");
                int idx = featuresProp.arraySize;
                featuresProp.InsertArrayElementAtIndex(idx);
                featuresProp.GetArrayElementAtIndex(idx).objectReferenceValue = feature;
                rdSo.ApplyModifiedPropertiesWithoutUndo();
            }

            feature.SetActive(true);
            var fSo = new SerializedObject(feature);
            fSo.FindProperty("resolution").intValue = (int)PureVolumetricFogRendererFeature.FogResolution.Half;
            fSo.FindProperty("depthTolerance").floatValue = 0.12f;
            fSo.ApplyModifiedPropertiesWithoutUndo();

            EditorUtility.SetDirty(feature);
            EditorUtility.SetDirty(rd);
        }

        [MenuItem("Tools/SCORCHED/Wire PVE Map Build Settings & Gameplay Managers")]
        public static void WirePveMapForGameplayMenu()
        {
            string summary = WirePveMapForGameplay();
            Debug.Log("[ScorchedMapPerformanceOptimizer] " + summary);
        }

        public static string WirePveMapForGameplay()
        {
            // 1. Ensure PVE Map.unity is registered in EditorBuildSettings.scenes
            var scenesList = new List<EditorBuildSettingsScene>(EditorBuildSettings.scenes);
            bool foundPve = false;
            for (int i = 0; i < scenesList.Count; i++)
            {
                if (string.Equals(scenesList[i].path, PveMapPath, StringComparison.OrdinalIgnoreCase))
                {
                    if (!scenesList[i].enabled)
                    {
                        scenesList[i] = new EditorBuildSettingsScene(PveMapPath, true);
                    }
                    foundPve = true;
                    break;
                }
            }
            if (!foundPve)
            {
                scenesList.Add(new EditorBuildSettingsScene(PveMapPath, true));
            }
            EditorBuildSettings.scenes = scenesList.ToArray();

            // 2. Open PVE Map and temporarily open Level 0 additive to clone core scene managers cleanly with all serialized refs intact
            string[] managerNames =
            {
                "HeatwaveHazardManager",
                "[SCORCHED_Managers]",
                "Scorched_HUD",
                "BulletVisualPoolManager",
                "BallisticsSimulationManager",
                "_ScorchedCollisionManager"
            };

            Scene pveScene = EditorSceneManager.OpenScene(PveMapPath, OpenSceneMode.Single);
            const string Level0Path = "Assets/Scenes/Level 0 - Test Environment.unity";
            Scene l0Scene = EditorSceneManager.OpenScene(Level0Path, OpenSceneMode.Additive);

            int copied = 0;
            try
            {
                var l0Roots = l0Scene.GetRootGameObjects();
                for (int i = 0; i < managerNames.Length; i++)
                {
                    string targetName = managerNames[i];
                    GameObject existing = null;
                    foreach (var r in pveScene.GetRootGameObjects())
                    {
                        if (r != null && r.name == targetName) { existing = r; break; }
                    }
                    if (existing != null) continue;

                    GameObject src = null;
                    for (int k = 0; k < l0Roots.Length; k++)
                    {
                        if (l0Roots[k] != null && l0Roots[k].name == targetName)
                        {
                            src = l0Roots[k];
                            break;
                        }
                    }
                    if (src == null) continue;

                    GameObject clone = UnityEngine.Object.Instantiate(src);
                    clone.name = targetName;
                    SceneManager.MoveGameObjectToScene(clone, pveScene);
                    copied++;
                }
            }
            finally
            {
                EditorSceneManager.CloseScene(l0Scene, true);
            }

            // Re-bind PVE Map DirectionalLight to HeatwaveHazardManager._sunLight cleanly
            SceneManager.SetActiveScene(pveScene);
            Light pveSun = RenderSettings.sun != null ? RenderSettings.sun : UnityEngine.Object.FindAnyObjectByType<Light>();
            var hazard = UnityEngine.Object.FindAnyObjectByType<HeatwaveHazardManager>();
            if (hazard != null && pveSun != null)
            {
                var hSo = new SerializedObject(hazard);
                hSo.FindProperty("_sunLight").objectReferenceValue = pveSun;
                hSo.ApplyModifiedPropertiesWithoutUndo();
                EditorUtility.SetDirty(hazard);
            }

            AssetDatabase.SaveAssets();
            EditorSceneManager.MarkSceneDirty(pveScene);
            EditorSceneManager.SaveScene(pveScene);

            return $"Wired PVE Map for Gameplay (BuildScenes={EditorBuildSettings.scenes.Length}, ClonedManagers={copied})";
        }
    }
}
