using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;

namespace Scorched.Survival
{
    /// <summary>
    /// Master runtime visual, GPU water, lightning, strict event-gated fog, and ambient sound controller
    /// for Monsoon Deluge mode.
    /// Guarantees:
    /// - 0ms CPU water physics (64x64 GPU Gerstner wave plane with NO Collider).
    /// - Zero planar reflection cameras.
    /// - Zero voxel/cube particles (uses smooth Nano Banana / analytical textures).
    /// - Heavy storm fog & thunder/lightning turn ON STRICTLY during active Flooding Events & Endless Flooding,
    ///   and fade cleanly OFF back to clear-visibility night rain during countdowns.
    /// </summary>
    [DisallowMultipleComponent]
    public class MonsoonDelugeController : MonoBehaviour
    {
        public static MonsoonDelugeController Instance { get; private set; }

        [Header("Town Elevation & Flood Surface Calibration")]
        [SerializeField] private float _baseStreetY = 5.15f;
        [SerializeField] private Vector2 _planeCenterXZ = new Vector2(0f, 0f);
        [SerializeField] private float _planeSizeMeters = 320f;
        [SerializeField] private int _gridSubdivisions = 140;

        [Header("Lighting & Event-Gated Volumetric Storm Fog")]
        [SerializeField] private Color _monsoonSunColor = new Color(0.47f, 0.60f, 0.78f, 1f);
        [SerializeField] private float _monsoonSunIntensity = 0.65f;
        [SerializeField] private Color _stormFogColor = new Color(0.047f, 0.082f, 0.118f, 1f); // #0C151E
        [SerializeField] private float _countdownFogDensity = 0.0004f;
        [SerializeField] private float _floodEventFogDensity = 0.022f;

        // Cached Shader IDs
        private static readonly int IdRainIntensity = Shader.PropertyToID("_RainIntensity");
        private static readonly int IdCloudWindPhase = Shader.PropertyToID("_CloudWindPhase");
        private static readonly int IdLightningFlashIntensity = Shader.PropertyToID("_LightningFlashIntensity");
        private static readonly int IdLightningWorldDir = Shader.PropertyToID("_LightningWorldDir");
        private static readonly int IdWindDirection = Shader.PropertyToID("_WindDirection");

        // Runtime State
        private MonsoonResourceManifest _manifest;
        private GameObject _floodPlaneObj;
        private MeshRenderer _floodPlaneRenderer;
        private Material _floodMatInstance;
        private Material _skyMatInstance;
        private Light _directionalLight;

        // Particle Systems (Camera-following)
        private Transform _vfxFollowRig;
        private ParticleSystem _rainStreaksPS;
        private ParticleSystem _rainSplashesPS;
        private ParticleSystem _windMistPS;
        private ParticleSystem _eventFogSheetPS;

        // Lightning Sprite & State
        private GameObject _lightningBillboardObj;
        private Material _lightningBillboardMat;
        private float _lightningTimer = 2.8f;
        private float _lightningFlashEnergy = 0f;
        private Vector3 _lightningWorldDir = new Vector3(0.4f, 0.6f, 0.7f);
        private float _skyCloudPhase = 0f;

        // Flood Progression
        private float _currentFloodY = 2.5f;
        private float _targetFloodY = 2.5f;
        private float _endlessRiseOffset = 0f;
        private float _highestUnlockedBaseOffset = 0f;
        private float _currentFogDensity = 0.0004f;
        private bool _wasMonsoonActiveLastFrame = false;

        // Ambient Audio
        private AudioSource _rainLoopSource;
        private AudioSource _thunderOneShotSource;
        private AudioClip _rainClip;
        private AudioClip _thunderClip;

        public static bool IsPveNoFloodActive =>
            HeatwaveHazardManager.IsPveNoFloodMode || ScorchedNightStormController.Instance != null;

        // Global Fast Accessors for PlayerMovement & PlayerThermalController
        public static float CurrentFloodWaterY => !IsPveNoFloodActive && Instance != null && Instance.IsFloodWaterVisible
            ? Instance._currentFloodY
            : -9999f;

        public static bool IsMonsoonActive =>
            HeatwaveHazardManager.Instance != null && HeatwaveHazardManager.Instance.IsMonsoonMode;

        public static bool IsFloodingEventActive =>
            !IsPveNoFloodActive &&
            IsMonsoonActive &&
            HeatwaveHazardManager.Instance != null &&
            HeatwaveHazardManager.Instance.IsHeatwaveSurgeActive;

        public static bool IsRainingNow
        {
            get
            {
                if (IsPveNoFloodActive)
                {
                    if (HeatwaveHazardManager.Instance != null && HeatwaveHazardManager.Instance.IsGraceWindowActive)
                        return true; // Rain falls softly even during GraceWindow visually, while PlayerThermalController keeps grace safe.
                    return ScorchedNightStormController.Instance != null && ScorchedNightStormController.Instance.IsRainingActive;
                }
                if (!IsMonsoonActive || HeatwaveHazardManager.Instance == null) return false;
                var phase = HeatwaveHazardManager.Instance.CurrentMatchPhase;
                return phase == MatchPhase.HeatwaveCountdown || phase == MatchPhase.HeatwaveActive;
            }
        }

        public bool IsFloodWaterVisible => !IsPveNoFloodActive && IsMonsoonActive && _floodPlaneObj != null && _floodPlaneObj.activeSelf;

        public static float GetLocalSubmersionDepth(float playerFeetY)
        {
            if (!IsMonsoonActive || Instance == null || !Instance.IsFloodWaterVisible) return 0f;
            return Mathf.Max(0f, Instance._currentFloodY - playerFeetY);
        }

        public static float GetLocalWadingSpeedMultiplier(float playerFeetY)
        {
            float depth = GetLocalSubmersionDepth(playerFeetY);
            if (depth > 1.25f) return 0.28f;  // Chest/Neck deep (28% speed)
            if (depth >= 0.80f) return 0.44f; // Waist deep (44% speed)
            if (depth >= 0.35f) return 0.62f; // Knee deep (62% speed)
            if (depth >= 0.08f) return 0.82f; // Ankle deep (82% speed)
            return 1.0f;                      // Dry / < 0.08m (100% speed)
        }

        public static float GetPlannedFloodSurfaceYForWave(int wave, bool permanentEndless)
        {
            float baseStreetY = Instance != null ? Instance._baseStreetY : ShadeZoneBuilding.LowestFoundationMinY;
            float plannedOffset = permanentEndless
                ? Mathf.Max(Instance != null ? Instance._highestUnlockedBaseOffset : 1.85f, 1.85f)
                : wave switch
                {
                    <= 1 => 0.25f,
                    2 => 0.65f,
                    3 => 1.05f,
                    4 => 1.45f,
                    _ => 1.85f
                };
            return Mathf.Max(CurrentFloodWaterY, baseStreetY + plannedOffset);
        }

        public static bool IsHeadOrChestSubmerged(float playerFeetY)
        {
            return GetLocalSubmersionDepth(playerFeetY) >= 1.65f;
        }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void EnsureExistsAfterSceneLoad()
        {
            if (Instance == null && FindAnyObjectByType<MonsoonDelugeController>() == null)
            {
                var go = new GameObject("MonsoonDelugeController");
                go.AddComponent<MonsoonDelugeController>();
            }
        }

        private void Awake()
        {
            if (Instance != null && Instance != this)
            {
                Destroy(gameObject);
                return;
            }
            Instance = this;
            DontDestroyOnLoad(gameObject);

            _manifest = MonsoonResourceManifest.Load();
            CalibrateBaseStreetY();
            _currentFloodY = _baseStreetY - 2.4f;
            _targetFloodY = _currentFloodY;
        }

        private void OnEnable()
        {
            UnityEngine.SceneManagement.SceneManager.sceneLoaded += HandleSceneLoaded;
        }

        private void OnDisable()
        {
            UnityEngine.SceneManagement.SceneManager.sceneLoaded -= HandleSceneLoaded;
        }

        private void HandleSceneLoaded(UnityEngine.SceneManagement.Scene scene, UnityEngine.SceneManagement.LoadSceneMode mode)
        {
            CalibrateBaseStreetY();
            _highestUnlockedBaseOffset = 0f;
            _endlessRiseOffset = 0f;
            _currentFloodY = _baseStreetY - 2.4f;
            _targetFloodY = _currentFloodY;
            EnsureSubsystemsBuilt();
            ApplyMonsoonState(0.016f, immediate: true);
        }

        private void Start()
        {
            CalibrateBaseStreetY();
            EnsureSubsystemsBuilt();
            ApplyMonsoonState(Time.deltaTime > 0f ? Time.deltaTime : 0.016f, immediate: true);
        }

        private void CalibrateBaseStreetY()
        {
            ShadeZoneBuilding.RefreshRegistryOrder();
            var ter = Terrain.activeTerrain;
            if (ter != null && ter.terrainData != null)
            {
                var heights = new System.Collections.Generic.List<float>(49);
                for (int x = -45; x <= 45; x += 15)
                {
                    for (int z = -45; z <= 45; z += 15)
                    {
                        float h = ter.transform.position.y + ter.SampleHeight(new Vector3(x, 0f, z));
                        if (h > 1.0f && h < 50.0f)
                        {
                            heights.Add(h);
                        }
                    }
                }
                if (heights.Count > 0)
                {
                    heights.Sort();
                    // Use the 25th-percentile town street elevation so lower avenues flood ankle-deep
                    // in Wave 1 and surge waist-to-chest deep across town by Wave 3-5.
                    float streetLowPercentile = heights[Mathf.Clamp(heights.Count / 4, 0, heights.Count - 1)];
                    float foundationHint = ShadeZoneBuilding.AllShades.Count > 0
                        ? ShadeZoneBuilding.LowestFoundationMinY
                        : streetLowPercentile;
                    float calibrated = Mathf.Max(foundationHint + 1.4f, streetLowPercentile - 0.15f);
                    _baseStreetY = Mathf.Clamp(calibrated, 5.6f, 8.5f);
                    return;
                }
            }

            if (ShadeZoneBuilding.AllShades.Count > 0)
            {
                _baseStreetY = Mathf.Clamp(ShadeZoneBuilding.LowestFoundationMinY + 1.6f, 5.5f, 9.0f);
            }
        }

        private void EnsureSubsystemsBuilt()
        {
            if (_manifest == null) _manifest = MonsoonResourceManifest.Load();
            EnsureDirectionalLight();
            EnsureUrpDepthAndOpaqueEnabled();

            if (_floodPlaneObj == null)
            {
                BuildSubdividedFloodWaterPlane();
            }

            if (_skyMatInstance == null && _manifest != null && _manifest.stormNightSkyboxMat != null)
            {
                _skyMatInstance = new Material(_manifest.stormNightSkyboxMat);
                _skyMatInstance.name = "M_StormNightSkybox_Runtime";
            }

            if (_vfxFollowRig == null)
            {
                BuildCameraFollowVfxRig();
            }

            if (_rainLoopSource == null)
            {
                BuildProceduralAudioSources();
            }
        }

        private void EnsureUrpDepthAndOpaqueEnabled()
        {
            var urpAsset = GraphicsSettings.currentRenderPipeline as UniversalRenderPipelineAsset;
            if (urpAsset != null)
            {
                if (!urpAsset.supportsCameraDepthTexture) urpAsset.supportsCameraDepthTexture = true;
                if (!urpAsset.supportsCameraOpaqueTexture) urpAsset.supportsCameraOpaqueTexture = true;
            }
        }

        private void EnsureDirectionalLight()
        {
            if (_directionalLight != null && _directionalLight.isActiveAndEnabled) return;
            if (RenderSettings.sun != null && RenderSettings.sun.isActiveAndEnabled)
            {
                _directionalLight = RenderSettings.sun;
                return;
            }
            var lights = FindObjectsByType<Light>();
            for (int i = 0; i < lights.Length; i++)
            {
                if (lights[i] != null && lights[i].type == LightType.Directional && lights[i].isActiveAndEnabled)
                {
                    _directionalLight = lights[i];
                    return;
                }
            }
        }

        private void BuildSubdividedFloodWaterPlane()
        {
            _floodPlaneObj = new GameObject("_RisingFloodWater_Plane");
            _floodPlaneObj.transform.SetParent(transform, false);
            _floodPlaneObj.transform.position = new Vector3(_planeCenterXZ.x, _baseStreetY - 2.4f, _planeCenterXZ.y);

            var mf = _floodPlaneObj.AddComponent<MeshFilter>();
            _floodPlaneRenderer = _floodPlaneObj.AddComponent<MeshRenderer>();
            _floodPlaneRenderer.shadowCastingMode = ShadowCastingMode.Off;
            _floodPlaneRenderer.receiveShadows = false;

            // Subdivided 64x64 vertex grid (ZERO Collider, 100% GPU Gerstner displacement)
            mf.sharedMesh = GenerateGridMesh(_gridSubdivisions, _planeSizeMeters);

            if (_manifest != null && _manifest.hyperRealisticFloodMat != null)
            {
                _floodMatInstance = new Material(_manifest.hyperRealisticFloodMat);
                _floodMatInstance.name = "M_HyperRealisticFlood_Runtime";
                _floodPlaneRenderer.sharedMaterial = _floodMatInstance;
            }
            else
            {
                Shader sh = Shader.Find("Scorched/Environment/ScorchedHyperRealisticFlood");
                if (sh != null)
                {
                    _floodMatInstance = new Material(sh);
                    _floodPlaneRenderer.sharedMaterial = _floodMatInstance;
                }
            }

            _floodPlaneObj.SetActive(false);
        }

        private static Mesh GenerateGridMesh(int gridCount, float sizeMeters)
        {
            int vertsPerSide = gridCount + 1;
            int vertCount = vertsPerSide * vertsPerSide;
            var verts = new Vector3[vertCount];
            var uvs = new Vector2[vertCount];
            var normals = new Vector3[vertCount];
            var indices = new int[gridCount * gridCount * 6];

            float half = sizeMeters * 0.5f;
            float step = sizeMeters / gridCount;
            float inv = 1f / gridCount;

            for (int z = 0; z <= gridCount; z++)
            {
                for (int x = 0; x <= gridCount; x++)
                {
                    int idx = z * vertsPerSide + x;
                    verts[idx] = new Vector3(-half + x * step, 0f, -half + z * step);
                    uvs[idx] = new Vector2(x * inv, z * inv);
                    normals[idx] = Vector3.up;
                }
            }

            int t = 0;
            for (int z = 0; z < gridCount; z++)
            {
                for (int x = 0; x < gridCount; x++)
                {
                    int i0 = z * vertsPerSide + x;
                    int i1 = i0 + 1;
                    int i2 = i0 + vertsPerSide;
                    int i3 = i2 + 1;

                    indices[t++] = i0;
                    indices[t++] = i2;
                    indices[t++] = i1;
                    indices[t++] = i1;
                    indices[t++] = i2;
                    indices[t++] = i3;
                }
            }

            var mesh = new Mesh { name = "FloodPlaneGrid64x64" };
            if (vertCount > 65000) mesh.indexFormat = IndexFormat.UInt32;
            mesh.vertices = verts;
            mesh.uv = uvs;
            mesh.normals = normals;
            mesh.triangles = indices;
            mesh.RecalculateBounds();
            return mesh;
        }

        private void BuildCameraFollowVfxRig()
        {
            var rigGo = new GameObject("Monsoon_VFX_FollowRig");
            rigGo.transform.SetParent(transform, false);
            _vfxFollowRig = rigGo.transform;

            Shader particleShader = Shader.Find("Universal Render Pipeline/Particles/Unlit");
            if (particleShader == null) particleShader = Shader.Find("Particles/Standard Unlit");

            // 1. Rain Streaks (Stretched billboards, slanted wind angle)
            _rainStreaksPS = CreateParticleChild(
                "PS_RainStreaks",
                _manifest != null ? _manifest.rainStreakTex : null,
                particleShader,
                additive: true,
                RenderModeStretch: true);
            {
                var main = _rainStreaksPS.main;
                main.loop = true;
                main.startLifetime = new ParticleSystem.MinMaxCurve(0.55f, 0.85f);
                main.startSpeed = new ParticleSystem.MinMaxCurve(26f, 34f);
                main.startSize = new ParticleSystem.MinMaxCurve(0.06f, 0.11f);
                main.startColor = new Color(0.76f, 0.88f, 1.0f, 0.62f);
                main.maxParticles = 600;
                main.simulationSpace = ParticleSystemSimulationSpace.World;

                var shape = _rainStreaksPS.shape;
                shape.shapeType = ParticleSystemShapeType.Box;
                shape.position = new Vector3(0f, 14f, 0f);
                shape.scale = new Vector3(22f, 2f, 22f);

                _rainStreaksPS.transform.localRotation = Quaternion.Euler(90f, 0f, 14f);
                var renderer = _rainStreaksPS.GetComponent<ParticleSystemRenderer>();
                renderer.lengthScale = 6.5f;
                renderer.velocityScale = 0.09f;

                var em = _rainStreaksPS.emission;
                em.rateOverTime = 0f;
            }

            // 2. Rain Ground & Flood Splashes (Horizontal expanding splash rings, zero cubes)
            _rainSplashesPS = CreateParticleChild(
                "PS_RainGroundSplashes",
                _manifest != null ? _manifest.rainSplashTex : null,
                particleShader,
                additive: true,
                RenderModeStretch: false);
            {
                var main = _rainSplashesPS.main;
                main.loop = true;
                main.startLifetime = new ParticleSystem.MinMaxCurve(0.18f, 0.30f);
                main.startSpeed = new ParticleSystem.MinMaxCurve(0.6f, 1.4f);
                main.startSize = new ParticleSystem.MinMaxCurve(0.14f, 0.28f);
                main.startColor = new Color(0.82f, 0.92f, 1.0f, 0.42f);
                main.maxParticles = 180;
                main.simulationSpace = ParticleSystemSimulationSpace.World;

                var shape = _rainSplashesPS.shape;
                shape.shapeType = ParticleSystemShapeType.Box;
                shape.position = new Vector3(0f, 0.08f, 0f);
                shape.scale = new Vector3(22f, 0.1f, 22f);

                var renderer = _rainSplashesPS.GetComponent<ParticleSystemRenderer>();
                renderer.renderMode = ParticleSystemRenderMode.Billboard;

                var sizeOverLife = _rainSplashesPS.sizeOverLifetime;
                sizeOverLife.enabled = true;
                sizeOverLife.size = new ParticleSystem.MinMaxCurve(1f, new AnimationCurve(
                    new Keyframe(0f, 0.2f),
                    new Keyframe(1f, 1.25f)));

                var em = _rainSplashesPS.emission;
                em.rateOverTime = 0f;
            }

            // 3. Wind Gale Mist Streaks (Soft sweeping horizontal wisps)
            _windMistPS = CreateParticleChild(
                "PS_WindGaleMist",
                _manifest != null ? _manifest.windMistTex : null,
                particleShader,
                additive: true,
                RenderModeStretch: true);
            {
                var main = _windMistPS.main;
                main.loop = true;
                main.startLifetime = new ParticleSystem.MinMaxCurve(1.4f, 2.4f);
                main.startSpeed = new ParticleSystem.MinMaxCurve(11f, 17f);
                main.startSize = new ParticleSystem.MinMaxCurve(2.2f, 4.0f);
                main.startColor = new Color(0.60f, 0.72f, 0.85f, 0.14f);
                main.maxParticles = 140;
                main.simulationSpace = ParticleSystemSimulationSpace.World;

                var shape = _windMistPS.shape;
                shape.shapeType = ParticleSystemShapeType.Box;
                shape.position = new Vector3(-16f, 3.2f, -6f);
                shape.scale = new Vector3(4f, 6f, 28f);

                _windMistPS.transform.localRotation = Quaternion.Euler(0f, 62f, 0f);
                var renderer = _windMistPS.GetComponent<ParticleSystemRenderer>();
                renderer.lengthScale = 3.2f;

                var em = _windMistPS.emission;
                em.rateOverTime = 0f;
            }

            // 4. Event-Only Volumetric Storm Fog Sheets (Strictly gated to Flooding Events + Endless!)
            _eventFogSheetPS = CreateParticleChild(
                "PS_FloodEventVolumetricFog",
                _manifest != null ? _manifest.eventFogSheetTex : null,
                particleShader,
                additive: false,
                RenderModeStretch: false);
            {
                var main = _eventFogSheetPS.main;
                main.loop = true;
                main.startLifetime = new ParticleSystem.MinMaxCurve(3.5f, 5.5f);
                main.startSpeed = new ParticleSystem.MinMaxCurve(1.8f, 3.6f);
                main.startSize = new ParticleSystem.MinMaxCurve(8.5f, 15.0f);
                main.startColor = new Color(0.11f, 0.17f, 0.24f, 0.34f);
                main.maxParticles = 160;
                main.simulationSpace = ParticleSystemSimulationSpace.World;

                var shape = _eventFogSheetPS.shape;
                shape.shapeType = ParticleSystemShapeType.Box;
                shape.position = new Vector3(0f, 2.5f, 0f);
                shape.scale = new Vector3(38f, 4.0f, 38f);

                var colOverLife = _eventFogSheetPS.colorOverLifetime;
                colOverLife.enabled = true;
                var grad = new Gradient();
                grad.SetKeys(
                    new[] { new GradientColorKey(new Color(0.12f, 0.19f, 0.26f), 0f), new GradientColorKey(new Color(0.12f, 0.19f, 0.26f), 1f) },
                    new[] { new GradientAlphaKey(0f, 0f), new GradientAlphaKey(0.45f, 0.25f), new GradientAlphaKey(0.42f, 0.72f), new GradientAlphaKey(0f, 1f) });
                colOverLife.color = new ParticleSystem.MinMaxGradient(grad);

                var em = _eventFogSheetPS.emission;
                em.rateOverTime = 0f;
            }

            // 5. Sky Forked Lightning Billboard (Shown ONLY for 0.18s during active storm strikes)
            _lightningBillboardObj = GameObject.CreatePrimitive(PrimitiveType.Quad);
            _lightningBillboardObj.name = "Monsoon_LightningBolt_Billboard";
            _lightningBillboardObj.transform.SetParent(transform, false);
            var quadCol = _lightningBillboardObj.GetComponent<Collider>();
            if (quadCol != null) Destroy(quadCol);

            var lRend = _lightningBillboardObj.GetComponent<MeshRenderer>();
            lRend.shadowCastingMode = ShadowCastingMode.Off;
            lRend.receiveShadows = false;
            if (particleShader != null)
            {
                _lightningBillboardMat = new Material(particleShader);
                ConfigureParticleMaterial(_lightningBillboardMat, _manifest != null ? _manifest.lightningBoltTex : null, additive: true);
                _lightningBillboardMat.SetColor("_BaseColor", new Color(0.85f, 0.94f, 1.0f, 1f));
                lRend.sharedMaterial = _lightningBillboardMat;
            }
            _lightningBillboardObj.transform.localScale = new Vector3(48f, 96f, 1f);
            _lightningBillboardObj.SetActive(false);
        }

        private ParticleSystem CreateParticleChild(string name, Texture2D tex, Shader shader, bool additive, bool RenderModeStretch)
        {
            var go = new GameObject(name);
            go.transform.SetParent(_vfxFollowRig, false);
            var ps = go.AddComponent<ParticleSystem>();
            var col = ps.collision;
            col.enabled = false;
            var renderer = go.GetComponent<ParticleSystemRenderer>();
            renderer.renderMode = RenderModeStretch ? ParticleSystemRenderMode.Stretch : ParticleSystemRenderMode.Billboard;
            renderer.shadowCastingMode = ShadowCastingMode.Off;
            renderer.receiveShadows = false;
            renderer.enableGPUInstancing = true;

            if (shader != null)
            {
                var mat = new Material(shader);
                ConfigureParticleMaterial(mat, tex, additive);
                renderer.sharedMaterial = mat;
            }

            ps.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
            return ps;
        }

        private static void ConfigureParticleMaterial(Material mat, Texture2D tex, bool additive)
        {
            if (tex != null) mat.SetTexture("_BaseMap", tex);
            mat.SetFloat("_Surface", 1f); // Transparent
            mat.SetFloat("_Blend", additive ? 2f : 0f); // 2 = Additive, 0 = Alpha
            mat.EnableKeyword("_SURFACE_TYPE_TRANSPARENT");
            if (additive) mat.EnableKeyword("_ALPHAPREMULTIPLY_ON");
            mat.renderQueue = 3000;
            mat.SetInt("_ZWrite", 0);
            mat.SetInt("_SrcBlend", (int)(additive ? BlendMode.SrcAlpha : BlendMode.SrcAlpha));
            mat.SetInt("_DstBlend", (int)(additive ? BlendMode.One : BlendMode.OneMinusSrcAlpha));
        }

        private void BuildProceduralAudioSources()
        {
            _rainLoopSource = gameObject.AddComponent<AudioSource>();
            _rainLoopSource.loop = true;
            _rainLoopSource.playOnAwake = false;
            _rainLoopSource.spatialBlend = 0f;
            _rainLoopSource.volume = 0f;
            _rainClip = SynthesizeSeamlessRainClip();
            _rainLoopSource.clip = _rainClip;

            _thunderOneShotSource = gameObject.AddComponent<AudioSource>();
            _thunderOneShotSource.loop = false;
            _thunderOneShotSource.playOnAwake = false;
            _thunderOneShotSource.spatialBlend = 0f;
            _thunderOneShotSource.volume = 0.85f;
            _thunderClip = SynthesizeThunderclapClip();
        }

        private static AudioClip SynthesizeSeamlessRainClip()
        {
            const int sampleRate = 22050;
            const int samples = sampleRate * 3;
            float[] data = new float[samples];
            var rng = new System.Random(1984);
            float lp = 0f;
            float hp = 0f;
            for (int i = 0; i < samples; i++)
            {
                float white = (float)(rng.NextDouble() * 2.0 - 1.0);
                lp = lp * 0.84f + white * 0.16f;
                float crisp = white * 0.35f + lp * 0.65f;
                hp = hp * 0.96f + crisp * 0.04f;
                data[i] = Mathf.Clamp((crisp - hp * 0.35f) * 0.42f, -0.8f, 0.8f);
            }

            // Crossfade loop ends cleanly
            int fade = sampleRate / 10;
            for (int i = 0; i < fade; i++)
            {
                float t = (float)i / fade;
                int endIdx = samples - fade + i;
                data[i] = Mathf.Lerp(data[endIdx], data[i], t);
            }

            var clip = AudioClip.Create("Scorched_RainLoop", samples, 1, sampleRate, false);
            clip.SetData(data, 0);
            return clip;
        }

        private static AudioClip SynthesizeThunderclapClip()
        {
            const int sampleRate = 22050;
            int samples = (int)(sampleRate * 3.4f);
            float[] data = new float[samples];
            var rng = new System.Random(7731);
            float lp = 0f;
            float sub = 0f;

            for (int i = 0; i < samples; i++)
            {
                float t = (float)i / sampleRate;
                float white = (float)(rng.NextDouble() * 2.0 - 1.0);
                lp = lp * 0.965f + white * 0.035f;
                sub = sub * 0.992f + Mathf.Sin(t * 145f + lp * 4f) * 0.008f;

                float crack = Mathf.Exp(-t * 16f) * (white * 0.85f);
                float boom = Mathf.Exp(-t * 1.45f) * (lp * 2.8f + sub * 1.8f);
                float tail = Mathf.Sin(t * 28f) * 0.18f * Mathf.Exp(-t * 0.9f) * lp;
                data[i] = Mathf.Clamp((crack + boom + tail) * 0.95f, -0.98f, 0.98f);
            }

            var clip = AudioClip.Create("Scorched_Thunderclap", samples, 1, sampleRate, false);
            clip.SetData(data, 0);
            return clip;
        }

        private void Update()
        {
            EnsureSubsystemsBuilt();
            float dt = Application.isPlaying ? Time.deltaTime : 0.016f;
            ApplyMonsoonState(dt, immediate: false);
        }

        public void ForceImmediateStateSync(float simulatedDt = 0.016f)
        {
            EnsureSubsystemsBuilt();
            ApplyMonsoonState(simulatedDt, immediate: true);
        }

        private void ApplyMonsoonState(float dt, bool immediate)
        {
            if (IsPveNoFloodActive)
            {
                ShutdownFloodAndParticlesOnly();
                _wasMonsoonActiveLastFrame = false;
                return;
            }

            bool monsoon = IsMonsoonActive;
            if (!monsoon)
            {
                if (_wasMonsoonActiveLastFrame)
                {
                    ShutdownMonsoonVisuals();
                    _wasMonsoonActiveLastFrame = false;
                }
                return;
            }

            _wasMonsoonActiveLastFrame = true;
            var mgr = HeatwaveHazardManager.Instance;
            MatchPhase phase = mgr != null ? mgr.CurrentMatchPhase : MatchPhase.GraceWindow;
            int wave = mgr != null ? mgr.CurrentWaveNumber : 0;
            bool permanentEndless = mgr != null && mgr.IsPermanentHeatwave;

            bool isSafeWindow = phase == MatchPhase.GraceWindow;
            bool isCountdown = phase == MatchPhase.HeatwaveCountdown;
            bool isFloodEvent = phase == MatchPhase.HeatwaveActive || permanentEndless;

            // 1. Night Skybox Always ON during Monsoon mode
            if (_skyMatInstance != null && RenderSettings.skybox != _skyMatInstance)
            {
                RenderSettings.skybox = _skyMatInstance;
            }

            // Animate typhoon clouds
            float cloudSpeed = isSafeWindow ? 0.006f : (isFloodEvent ? 0.032f : 0.018f);
            _skyCloudPhase += dt * cloudSpeed;

            // 2. Follow local camera cleanly
            Camera cam = Camera.main;
            if (cam != null && _vfxFollowRig != null)
            {
                Vector3 camPos = cam.transform.position;
                _vfxFollowRig.position = new Vector3(camPos.x, Mathf.Max(_baseStreetY, camPos.y - 1.5f), camPos.z);
                if (_rainSplashesPS != null)
                {
                    float surfaceY = Mathf.Max(_baseStreetY + 0.05f, _currentFloodY + 0.04f);
                    _rainSplashesPS.transform.position = new Vector3(camPos.x, surfaceY, camPos.z);
                }
            }

            // 3. Rain & Wind Particles (OFF in SafeWindow, ON in Countdown & Flooding Event, capped for crisp 60+ FPS)
            float rainEmRate = isSafeWindow ? 0f : (isFloodEvent ? 750f : 420f);
            float splashEmRate = isSafeWindow ? 0f : (isFloodEvent ? 320f : 180f);
            float mistEmRate = isSafeWindow ? 0f : (isFloodEvent ? 32f : 14f);
            SetParticleEmission(_rainStreaksPS, rainEmRate);
            SetParticleEmission(_rainSplashesPS, splashEmRate);
            SetParticleEmission(_windMistPS, mistEmRate);

            // 4. STRICT EVENT GATING: Fog & Thunder/Lightning ONLY during active Flooding Events & Endless Flooding!
            float targetFogDensity = isFloodEvent ? _floodEventFogDensity : _countdownFogDensity;
            _currentFogDensity = immediate
                ? targetFogDensity
                : Mathf.MoveTowards(_currentFogDensity, targetFogDensity, dt * (isFloodEvent ? 0.012f : 0.016f));

            bool cameraUnderwater = _currentFloodY > (_baseStreetY - 0.15f)
                && Camera.main != null
                && Camera.main.transform.position.y < (_currentFloodY + 0.06f);
            bool fogShouldRender = _currentFogDensity > 0.0006f || cameraUnderwater;
            if (RenderSettings.fog != fogShouldRender)
            {
                RenderSettings.fog = fogShouldRender;
            }
            if (fogShouldRender)
            {
                RenderSettings.fogMode = FogMode.ExponentialSquared;
                RenderSettings.fogColor = cameraUnderwater ? new Color(0.08f, 0.13f, 0.14f, 1f) : _stormFogColor;
                RenderSettings.fogDensity = cameraUnderwater ? 0.14f : _currentFogDensity;
            }

            // Volumetric Ground Fog Sheets STRICTLY gated to active Flooding Event / Endless Flooding!
            // Event volumetric fog billboards disabled cleanly (RenderSettings volumetric exponential storm fog
            // handles atmospheric haze without generating floating flat rectangular planes across the flood).
            SetParticleEmission(_eventFogSheetPS, 0f);
            if (_eventFogSheetPS != null && _eventFogSheetPS.gameObject.activeSelf)
            {
                _eventFogSheetPS.Clear(true);
                _eventFogSheetPS.gameObject.SetActive(false);
            }

            // 5. Thunder & Lightning Strikes STRICTLY gated to active Flooding Event / Endless Flooding!
            if (isFloodEvent)
            {
                _lightningTimer -= dt;
                if (_lightningTimer <= 0f)
                {
                    TriggerLightningStrike();
                    _lightningTimer = UnityEngine.Random.Range(2.5f, 5.0f);
                }
            }
            else
            {
                _lightningTimer = Mathf.Min(_lightningTimer, 1.2f);
                _lightningFlashEnergy = Mathf.MoveTowards(_lightningFlashEnergy, 0f, dt * 10f);
                if (_lightningBillboardObj != null && _lightningBillboardObj.activeSelf)
                {
                    _lightningBillboardObj.SetActive(false);
                }
            }

            if (_lightningFlashEnergy > 0.001f)
            {
                _lightningFlashEnergy = Mathf.Max(0f, _lightningFlashEnergy - dt * 11f);
                if (_lightningBillboardObj != null && _lightningBillboardObj.activeSelf)
                {
                    if (_lightningFlashEnergy < 0.08f)
                    {
                        _lightningBillboardObj.SetActive(false);
                    }
                    else if (_lightningBillboardMat != null)
                    {
                        _lightningBillboardMat.SetColor("_BaseColor", new Color(0.86f, 0.94f, 1.0f, Mathf.Clamp01(_lightningFlashEnergy * 0.65f)));
                    }
                }
            }

            // 6. Directional Moonlight + Lightning Spike (4.5f intensity during 0.15s flash!)
            EnsureDirectionalLight();
            if (_directionalLight != null)
            {
                float flashBoost = Mathf.Clamp01(_lightningFlashEnergy / 2.2f);
                _directionalLight.intensity = Mathf.Lerp(_monsoonSunIntensity, 4.5f, flashBoost);
                _directionalLight.color = Color.Lerp(_monsoonSunColor, new Color(0.82f, 0.92f, 1.0f), flashBoost);
            }

            // Push Lightning & Wind Uniforms to Skybox and Water Shaders
            if (_skyMatInstance != null)
            {
                _skyMatInstance.SetFloat(IdCloudWindPhase, _skyCloudPhase);
                _skyMatInstance.SetFloat(IdLightningFlashIntensity, _lightningFlashEnergy);
                _skyMatInstance.SetVector(IdLightningWorldDir, _lightningWorldDir);
            }

            // 7. Progressive Floodwater Level Calculation (freeze elevation once match ends)
            bool matchEnded = Scorched.Combat.FactionManager.Instance != null
                              && Scorched.Combat.FactionManager.Instance.IsMatchEnded;
            if (!matchEnded)
            {
                UpdateFloodwaterElevation(dt, immediate, isSafeWindow, isCountdown, isFloodEvent, wave, permanentEndless);
            }

            // 8. Rain Audio Loop (yields cleanly to high-fidelity ScorchedAudioManager stereo loop when active)
            if (_rainLoopSource != null)
            {
                var audioMgr = Scorched.Audio.ScorchedAudioManager.Instance;
                bool masterMonsoonPlaying = audioMgr != null && audioMgr.IsPlayingMonsoonAmbient;
                float ambientScale = audioMgr != null
                    ? audioMgr.AmbientMixMultiplier
                    : Scorched.Settings.ScorchedSettingsManager.AmbientVolume * Scorched.Audio.ScorchedAudioManager.DefaultAmbientMixTrim;
                float targetVol = masterMonsoonPlaying || isSafeWindow ? 0f : (isFloodEvent ? 0.42f : 0.22f) * ambientScale;
                _rainLoopSource.volume = Mathf.MoveTowards(_rainLoopSource.volume, targetVol, dt * 0.8f);
                if (targetVol > 0.01f && !_rainLoopSource.isPlaying && _rainClip != null)
                {
                    _rainLoopSource.Play();
                }
                else if (targetVol <= 0.01f && _rainLoopSource.volume <= 0.01f && _rainLoopSource.isPlaying)
                {
                    _rainLoopSource.Stop();
                }
            }
        }

        private void UpdateFloodwaterElevation(
            float dt,
            bool immediate,
            bool isSafeWindow,
            bool isCountdown,
            bool isFloodEvent,
            int wave,
            bool permanentEndless)
        {
            if (isSafeWindow)
            {
                _highestUnlockedBaseOffset = 0f;
                _endlessRiseOffset = 0f;
                _targetFloodY = _baseStreetY - 2.4f;
            }
            else if (permanentEndless)
            {
                _highestUnlockedBaseOffset = Mathf.Max(_highestUnlockedBaseOffset, 1.85f);
                _endlessRiseOffset += 0.18f * dt;
                _targetFloodY = _baseStreetY + _highestUnlockedBaseOffset + _endlessRiseOffset;
            }
            else if (isFloodEvent)
            {
                float waveTargetOffset = wave switch
                {
                    <= 1 => 0.25f, // Ankle deep (+0.25m above lowest building foundation)
                    2 => 0.65f,    // Knee deep
                    3 => 1.05f,    // Waist deep
                    4 => 1.45f,    // Chest deep
                    _ => 1.85f     // Neck deep
                };
                _highestUnlockedBaseOffset = Mathf.Max(_highestUnlockedBaseOffset, waveTargetOffset);
                _targetFloodY = _baseStreetY + waveTargetOffset;
            }
            else if (isCountdown)
            {
                // Between events: water recedes smoothly to a shallow residual street puddle from prior surge
                float residualOffset = _highestUnlockedBaseOffset > 0.01f
                    ? Mathf.Max(0.08f, _highestUnlockedBaseOffset * 0.35f)
                    : -2.4f;
                _targetFloodY = _baseStreetY + residualOffset;
            }

            float lerpRate = permanentEndless ? 4.0f : (isFloodEvent ? 1.35f : 0.45f);
            _currentFloodY = immediate ? _targetFloodY : Mathf.MoveTowards(_currentFloodY, _targetFloodY, dt * lerpRate);

            bool showWater = _currentFloodY > (_baseStreetY - 0.15f);
            if (_floodPlaneObj != null)
            {
                if (_floodPlaneObj.activeSelf != showWater)
                {
                    _floodPlaneObj.SetActive(showWater);
                }
                if (_floodPlaneRenderer != null && _floodPlaneRenderer.enabled != showWater)
                {
                    _floodPlaneRenderer.enabled = showWater;
                }
                if (showWater)
                {
                    _floodPlaneObj.transform.position = new Vector3(_planeCenterXZ.x, _currentFloodY, _planeCenterXZ.y);
                }
            }

            if (_floodMatInstance != null && showWater)
            {
                float rainAmt = isSafeWindow ? 0f : (isFloodEvent ? 1.0f : 0.65f);
                _floodMatInstance.SetFloat(IdRainIntensity, rainAmt);
                _floodMatInstance.SetFloat(IdLightningFlashIntensity, _lightningFlashEnergy);
                _floodMatInstance.SetVector(IdLightningWorldDir, _lightningWorldDir);
            }
        }

        public void TriggerLightningStrike()
        {
            _lightningFlashEnergy = 2.4f;
            float angle = UnityEngine.Random.Range(0f, Mathf.PI * 2f);
            _lightningWorldDir = new Vector3(Mathf.Cos(angle), 0.55f, Mathf.Sin(angle)).normalized;

            Camera cam = Camera.main;
            if (_lightningBillboardObj != null && cam != null)
            {
                Vector3 boltPos = cam.transform.position + new Vector3(_lightningWorldDir.x, 0.25f, _lightningWorldDir.z) * 140f;
                boltPos.y = _baseStreetY + 42f;
                _lightningBillboardObj.transform.position = boltPos;
                _lightningBillboardObj.transform.LookAt(new Vector3(cam.transform.position.x, boltPos.y, cam.transform.position.z));
                _lightningBillboardObj.SetActive(true);
            }

            if (_thunderOneShotSource != null && _thunderClip != null)
            {
                var audioMgr = Scorched.Audio.ScorchedAudioManager.Instance;
                float sfxScale = audioMgr != null
                    ? audioMgr.SfxVolumeScale
                    : Scorched.Settings.ScorchedSettingsManager.SfxVolume * Scorched.Audio.ScorchedAudioManager.DefaultSfxMixTrim;
                _thunderOneShotSource.pitch = UnityEngine.Random.Range(0.86f, 1.12f);
                _thunderOneShotSource.PlayOneShot(_thunderClip, 0.82f * sfxScale);
            }
        }

        private static void SetParticleEmission(ParticleSystem ps, float rate)
        {
            if (ps == null) return;
            var em = ps.emission;
            em.rateOverTime = rate;
            if (rate > 0.01f && !ps.isPlaying)
            {
                ps.Play();
            }
            else if (rate <= 0.01f && ps.isPlaying)
            {
                ps.Stop(true, ParticleSystemStopBehavior.StopEmitting);
            }
        }

        private void ShutdownFloodAndParticlesOnly()
        {
            SetParticleEmission(_rainStreaksPS, 0f);
            SetParticleEmission(_rainSplashesPS, 0f);
            SetParticleEmission(_windMistPS, 0f);
            SetParticleEmission(_eventFogSheetPS, 0f);
            if (_floodPlaneObj != null) _floodPlaneObj.SetActive(false);
            if (_lightningBillboardObj != null) _lightningBillboardObj.SetActive(false);
            if (_rainLoopSource != null && _rainLoopSource.isPlaying) _rainLoopSource.Stop();
            _lightningFlashEnergy = 0f;
            _currentFloodY = _baseStreetY - 2.4f;
            _highestUnlockedBaseOffset = 0f;
            _endlessRiseOffset = 0f;
        }

        private void ShutdownMonsoonVisuals()
        {
            ShutdownFloodAndParticlesOnly();
            RenderSettings.fog = false;
        }
    }
}
