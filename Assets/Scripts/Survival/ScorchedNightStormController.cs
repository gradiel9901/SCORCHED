using UnityEngine;
using UnityEngine.Rendering;
using BKPureNature;
using Scorched.Audio;
using Scorched.Settings;

namespace Scorched.Survival
{
    /// <summary>
    /// Standalone, GPU-instanced night thunderstorm and heavy downpour controller for PVE Map.
    /// Drives animated storm clouds, realistic multi-pulse lightning flashes with skybox scatter,
    /// directional moonlight spikes, forked sky bolts, terrain-grounded splashes, and rolling thunder SFX
    /// while preserving high frame rates across large open-world terrain.
    /// </summary>
    [DisallowMultipleComponent]
    public class ScorchedNightStormController : MonoBehaviour
    {
        public static ScorchedNightStormController Instance { get; private set; }

        [Header("Assets (Auto-Bound via Editor Setup or MonsoonResourceManifest)")]
        [SerializeField] private Material _stormSkyboxTemplate;
        [SerializeField] private MonsoonResourceManifest _manifest;
        [SerializeField] private AudioClip _heavyRainLoopClip;
        [SerializeField] private Material _droughtAtmospherePassMat;
        [SerializeField] private PureVolumetricFog _volumetricFog;

        [Header("Night Storm Lighting & Fog")]
        [SerializeField] private Color _moonlightColor = new Color(0.36f, 0.50f, 0.76f, 1f);
        [SerializeField] private float _moonlightIntensity = 0.22f;
        [SerializeField] private Color _lightningLightColor = new Color(0.76f, 0.88f, 1.0f, 1f);
        [SerializeField] private float _lightningLightPeak = 1.95f;
        [SerializeField] private Color _stormFogColor = new Color(0.024f, 0.038f, 0.064f, 1f);
        [SerializeField] private float _stormFogDensity = 0.0052f;

        [Header("Storm Cadence & Heavy Rain Rates")]
        [SerializeField] private float _minLightningInterval = 2.6f;
        [SerializeField] private float _maxLightningInterval = 6.0f;
        [SerializeField] private float _rainEmissionRate = 1200f;
        [SerializeField] private float _outerRainEmissionRate = 500f;
        [SerializeField] private float _splashEmissionRate = 320f;
        [SerializeField] private float _windMistEmissionRate = 0f;

        private static readonly int IdCloudWindPhase = Shader.PropertyToID("_CloudWindPhase");
        private static readonly int IdLightningFlashIntensity = Shader.PropertyToID("_LightningFlashIntensity");
        private static readonly int IdLightningWorldDir = Shader.PropertyToID("_LightningWorldDir");
        private static readonly int IdBaseColor = Shader.PropertyToID("_BaseColor");
        private static readonly int IdGodRayIntensity = Shader.PropertyToID("_GodRayIntensity");
        private static readonly int IdAtmoFogDensity = Shader.PropertyToID("_FogDensity");
        private static readonly int IdFogMaxOpacity = Shader.PropertyToID("_FogMaxOpacity");
        private static readonly int IdHeatwaveSurge = Shader.PropertyToID("_HeatwaveSurge");
        private static readonly int IdSuppressDroughtPass = Shader.PropertyToID("_ScorchedSuppressDroughtPass");

        private static readonly int IdRoughnessIntensity = Shader.PropertyToID("_RoughnessIntensity");
        private static readonly int IdBaseMapTint = Shader.PropertyToID("_BaseMapTint");
        private static readonly int IdAsphaltBaseTint = Shader.PropertyToID("_AsphaltBaseTint");
        private static readonly int IdNormalStrength = Shader.PropertyToID("_NormalStrength");
        private static readonly int IdRoughness = Shader.PropertyToID("_Roughness");
        private static readonly int IdSmoothness = Shader.PropertyToID("_Smoothness");
        private static readonly int IdGlossiness = Shader.PropertyToID("_Glossiness");
        private static readonly int IdSpecularHighlights = Shader.PropertyToID("_SpecularHighlights");
        private static readonly int IdEnvironmentReflections = Shader.PropertyToID("_EnvironmentReflections");

        private sealed class MatBackup
        {
            public Material Mat;
            public bool HasRoughInt; public float RoughInt;
            public bool HasRough; public float Rough;
            public bool HasSmooth; public float Smooth;
            public bool HasGloss; public float Gloss;
            public bool HasNormStr; public float NormStr;
            public bool HasBaseTint; public Color BaseTint;
            public bool HasAsphaltTint; public Color AsphaltTint;
            public bool HasBaseCol; public Color BaseCol;
        }

        private sealed class TerrainLayerBackup
        {
            public TerrainLayer Layer;
            public float Smoothness;
            public Color Specular;
            public float Metallic;
        }

        private float _savedGodRay, _savedAtmoFogDens, _savedFogMaxOp, _savedHeatSurge;
        private bool _savedAtmoFloats;

        private readonly System.Collections.Generic.List<MatBackup> _wetMatBackups = new System.Collections.Generic.List<MatBackup>();
        private readonly System.Collections.Generic.List<TerrainLayerBackup> _wetTerrainBackups = new System.Collections.Generic.List<TerrainLayerBackup>();
        private bool _wetnessApplied;
        private ReflectionProbe _wetReflectionProbe;
        private float _nextProbeRefreshTime;

        private Material _skyMatInstance;
        private Light _directionalLight;
        private Transform _vfxFollowRig;
        private ParticleSystem _rainNearPS;
        private ParticleSystem _rainFarPS;
        private ParticleSystem _rainSplashPS;
        private ParticleSystem _windMistPS;

        private GameObject _lightningBoltObj;
        private Material _lightningBoltMat;

        private AudioSource _rainLoopSource;
        private AudioSource _thunderSource;
        private AudioClip _thunderClip;

        private float _cloudPhase = 0f;
        private float _nextLightningCountdown = 1.6f;
        private float _strikeElapsed = -1f;
        private float _flashEnvelope = 0f;
        private float _pendingThunderDelay = -1f;
        private Vector3 _lightningDir = new Vector3(0.45f, 0.45f, 0.70f);

        public float CurrentFlashEnvelope => _flashEnvelope;
        public bool IsRainingActive => _rainNearPS != null && _rainNearPS.isPlaying;

        private void Awake()
        {
            if (Instance != null && Instance != this)
            {
                Destroy(gameObject);
                return;
            }
            Instance = this;

            if (_manifest == null) _manifest = MonsoonResourceManifest.Load();
            if (_stormSkyboxTemplate == null && _manifest != null) _stormSkyboxTemplate = _manifest.stormNightSkyboxMat;
        }

        private void OnEnable()
        {
            Instance = this;
            SuppressDroughtPostPass(true);
            EnsureSubsystems();
            ApplyNightAtmosphereImmediate();
            ApplyRainWetness();
        }

        private void OnDisable()
        {
            RestoreRainWetness();
            SuppressDroughtPostPass(false);
            if (Instance == this) Instance = null;
        }

        private void SuppressDroughtPostPass(bool suppress)
        {
            Shader.SetGlobalFloat(IdSuppressDroughtPass, suppress ? 1f : 0f);
            if (_droughtAtmospherePassMat == null)
            {
                var mats = Resources.FindObjectsOfTypeAll<Material>();
                for (int i = 0; i < mats.Length; i++)
                {
                    if (mats[i] != null && mats[i].shader != null &&
                        mats[i].shader.name == "Scorched/PostProcessing/ScorchedVolumetricAtmosphere")
                    {
                        _droughtAtmospherePassMat = mats[i];
                        break;
                    }
                }
            }
            if (_droughtAtmospherePassMat == null) return;

            if (suppress)
            {
                if (!_savedAtmoFloats)
                {
                    _savedGodRay = _droughtAtmospherePassMat.GetFloat(IdGodRayIntensity);
                    _savedAtmoFogDens = _droughtAtmospherePassMat.GetFloat(IdAtmoFogDensity);
                    _savedFogMaxOp = _droughtAtmospherePassMat.GetFloat(IdFogMaxOpacity);
                    _savedHeatSurge = _droughtAtmospherePassMat.GetFloat(IdHeatwaveSurge);
                    _savedAtmoFloats = true;
                }
                _droughtAtmospherePassMat.SetFloat(IdGodRayIntensity, 0f);
                _droughtAtmospherePassMat.SetFloat(IdAtmoFogDensity, 0f);
                _droughtAtmospherePassMat.SetFloat(IdFogMaxOpacity, 0f);
                _droughtAtmospherePassMat.SetFloat(IdHeatwaveSurge, 0f);
            }
            else if (_savedAtmoFloats)
            {
                _droughtAtmospherePassMat.SetFloat(IdGodRayIntensity, _savedGodRay);
                _droughtAtmospherePassMat.SetFloat(IdAtmoFogDensity, _savedAtmoFogDens);
                _droughtAtmospherePassMat.SetFloat(IdFogMaxOpacity, _savedFogMaxOp);
                _droughtAtmospherePassMat.SetFloat(IdHeatwaveSurge, _savedHeatSurge);
                _savedAtmoFloats = false;
            }
        }

        private void OnDestroy()
        {
            RestoreRainWetness();
            if (_skyMatInstance != null) Destroy(_skyMatInstance);
            if (_lightningBoltMat != null) Destroy(_lightningBoltMat);
            if (Instance == this) Instance = null;
        }

        private void EnsureSubsystems()
        {
            if (_manifest == null) _manifest = MonsoonResourceManifest.Load();
            if (_stormSkyboxTemplate == null && _manifest != null) _stormSkyboxTemplate = _manifest.stormNightSkyboxMat;

            if (_skyMatInstance == null && _stormSkyboxTemplate != null)
            {
                _skyMatInstance = new Material(_stormSkyboxTemplate) { name = "M_PVENightStormSkybox_Runtime" };
            }

            if (_directionalLight == null)
            {
                _directionalLight = RenderSettings.sun != null
                    ? RenderSettings.sun
                    : FindAnyObjectByType<Light>();
            }

            if (_volumetricFog == null)
            {
                _volumetricFog = FindAnyObjectByType<PureVolumetricFog>();
            }

            if (_vfxFollowRig == null) BuildHeavyRainRig();
            if (_rainLoopSource == null || _thunderSource == null) BuildStormAudio();
            EnsureStormReflectionProbe();
        }

        private void ApplyNightAtmosphereImmediate()
        {
            if (_skyMatInstance != null) RenderSettings.skybox = _skyMatInstance;
            RenderSettings.fog = true;
            RenderSettings.fogMode = FogMode.ExponentialSquared;
            RenderSettings.fogColor = _stormFogColor;
            RenderSettings.fogDensity = _stormFogDensity;

            RenderSettings.ambientMode = AmbientMode.Trilight;
            RenderSettings.ambientSkyColor = new Color(0.045f, 0.070f, 0.115f, 1f);
            RenderSettings.ambientEquatorColor = new Color(0.032f, 0.050f, 0.082f, 1f);
            RenderSettings.ambientGroundColor = new Color(0.015f, 0.022f, 0.034f, 1f);
            RenderSettings.reflectionIntensity = 1.15f;

            PushCurrentLightingAndSkyboxUniforms();
            if (_wetReflectionProbe != null && Time.unscaledTime >= _nextProbeRefreshTime)
            {
                _nextProbeRefreshTime = Time.unscaledTime + 2.0f;
                _wetReflectionProbe.RenderProbe();
            }
        }

        private void Update()
        {
            float dt = Time.deltaTime;
            if (dt <= 0f) return;

            EnsureSubsystems();

            if (_skyMatInstance != null && RenderSettings.skybox != _skyMatInstance)
            {
                RenderSettings.skybox = _skyMatInstance;
            }

            _cloudPhase += dt * 0.055f;

            Camera cam = Camera.main != null ? Camera.main : FindAnyObjectByType<Camera>();
            if (cam != null && _vfxFollowRig != null)
            {
                Vector3 cPos = cam.transform.position;
                _vfxFollowRig.position = cPos;

                if (_rainSplashPS != null)
                {
                    float groundY = cPos.y - 2.0f;
                    Terrain ter = Terrain.activeTerrain;
                    if (ter != null && ter.terrainData != null)
                    {
                        groundY = ter.transform.position.y + ter.SampleHeight(cPos);
                    }
                    _rainSplashPS.transform.position = new Vector3(cPos.x, groundY + 0.08f, cPos.z);
                }
            }

            UpdateLightningCycle(dt, cam);
            UpdateStormAudio(dt);
            PushCurrentLightingAndSkyboxUniforms();
            if (_wetReflectionProbe != null && Time.unscaledTime >= _nextProbeRefreshTime)
            {
                _nextProbeRefreshTime = Time.unscaledTime + 2.0f;
                _wetReflectionProbe.RenderProbe();
            }
        }

        private void PushCurrentLightingAndSkyboxUniforms()
        {
            if (_skyMatInstance != null)
            {
                _skyMatInstance.SetFloat(IdCloudWindPhase, _cloudPhase);
                _skyMatInstance.SetFloat(IdLightningFlashIntensity, _flashEnvelope * 1.15f);
                _skyMatInstance.SetVector(IdLightningWorldDir, _lightningDir);
            }

            if (_directionalLight != null)
            {
                float flashT = Mathf.Clamp01(_flashEnvelope);
                _directionalLight.type = LightType.Directional;
                _directionalLight.intensity = Mathf.Lerp(_moonlightIntensity, _lightningLightPeak, flashT);
                _directionalLight.color = Color.Lerp(_moonlightColor, _lightningLightColor, flashT);
                RenderSettings.reflectionIntensity = Mathf.Lerp(1.15f, 1.95f, flashT);
                if (_wetReflectionProbe != null)
                {
                    _wetReflectionProbe.intensity = Mathf.Lerp(1.35f, 2.25f, flashT);
                }
            }

            if (!RenderSettings.fog) RenderSettings.fog = true;
            RenderSettings.fogMode = FogMode.ExponentialSquared;
            // Blend denser exponential horizon fog with low-lying volumetric storm mist.
            float targetExpFog = (_volumetricFog != null && _volumetricFog.isActiveAndEnabled)
                ? Mathf.Min(_stormFogDensity, 0.0042f)
                : _stormFogDensity;
            RenderSettings.fogDensity = targetExpFog;
            RenderSettings.fogColor = Color.Lerp(_stormFogColor, new Color(0.11f, 0.16f, 0.25f, 1f), Mathf.Clamp01(_flashEnvelope * 0.65f));
        }

        private void UpdateLightningCycle(float dt, Camera cam)
        {
            _nextLightningCountdown -= dt;
            if (_nextLightningCountdown <= 0f)
            {
                TriggerLightningStrike(cam);
                _nextLightningCountdown = Random.Range(_minLightningInterval, _maxLightningInterval);
            }

            if (_pendingThunderDelay > 0f)
            {
                _pendingThunderDelay -= dt;
                if (_pendingThunderDelay <= 0f)
                {
                    _pendingThunderDelay = -1f;
                    PlayThunderOneShot();
                }
            }

            if (_strikeElapsed >= 0f)
            {
                _strikeElapsed += dt;
                _flashEnvelope = EvaluateMultiPulseLightningEnvelope(_strikeElapsed);

                if (_lightningBoltObj != null)
                {
                    bool showBolt = _strikeElapsed < 0.25f && _flashEnvelope > 0.12f;
                    if (_lightningBoltObj.activeSelf != showBolt) _lightningBoltObj.SetActive(showBolt);
                    if (showBolt && _lightningBoltMat != null)
                    {
                        _lightningBoltMat.SetColor(IdBaseColor, new Color(0.88f, 0.96f, 1f, Mathf.Clamp01(_flashEnvelope * 1.2f)));
                    }
                }

                if (_strikeElapsed > 0.65f)
                {
                    _strikeElapsed = -1f;
                    _flashEnvelope = 0f;
                    if (_lightningBoltObj != null && _lightningBoltObj.activeSelf) _lightningBoltObj.SetActive(false);
                }
            }
            else
            {
                _flashEnvelope = 0f;
            }
        }

        public void TriggerLightningStrike(Camera cam = null, bool inFrontOfCamera = false)
        {
            if (cam == null) cam = Camera.main != null ? Camera.main : FindAnyObjectByType<Camera>();

            if (inFrontOfCamera && cam != null)
            {
                Vector3 fwd = new Vector3(cam.transform.forward.x, 0f, cam.transform.forward.z).normalized;
                _lightningDir = new Vector3(fwd.x, 0.35f, fwd.z).normalized;
            }
            else
            {
                float azimuthRad = Random.Range(0f, Mathf.PI * 2f);
                float elevation = Random.Range(0.28f, 0.55f);
                _lightningDir = new Vector3(Mathf.Cos(azimuthRad), elevation, Mathf.Sin(azimuthRad)).normalized;
            }

            _strikeElapsed = 0.10f; // Starts cleanly on bright main return stroke if triggered manually
            _flashEnvelope = 1.0f;
            _pendingThunderDelay = Random.Range(0.14f, 0.52f);

            if (_lightningBoltObj != null && cam != null)
            {
                Vector3 horiz = new Vector3(_lightningDir.x, 0f, _lightningDir.z).normalized;
                float dist = Random.Range(240f, 320f);
                Vector3 boltPos = cam.transform.position + horiz * dist + Vector3.up * 68f;
                _lightningBoltObj.transform.position = boltPos;
                _lightningBoltObj.transform.LookAt(new Vector3(cam.transform.position.x, boltPos.y, cam.transform.position.z));
                float flipX = Random.value > 0.5f ? -1f : 1f;
                float scale = Random.Range(0.95f, 1.35f);
                _lightningBoltObj.transform.localScale = new Vector3(72f * scale * flipX, 148f * scale, 1f);
                _lightningBoltObj.SetActive(true);
            }

            PushCurrentLightingAndSkyboxUniforms();
            if (_wetReflectionProbe != null && Time.unscaledTime >= _nextProbeRefreshTime)
            {
                _nextProbeRefreshTime = Time.unscaledTime + 2.0f;
                _wetReflectionProbe.RenderProbe();
            }
        }

        private static float EvaluateMultiPulseLightningEnvelope(float t)
        {
            if (t < 0.045f) return Mathf.Lerp(0.45f, 0.92f, t / 0.045f);
            if (t < 0.085f) return 0.25f;
            if (t < 0.165f) return 1.0f;
            if (t < 0.215f) return 0.38f;
            if (t < 0.265f) return 0.65f;
            return Mathf.Clamp01(0.65f * Mathf.Exp(-(t - 0.265f) * 9.0f));
        }

        private void BuildHeavyRainRig()
        {
            _vfxFollowRig = new GameObject("_NightStorm_RainVFXRig").transform;
            _vfxFollowRig.SetParent(transform, false);

            Shader particleShader = Shader.Find("Universal Render Pipeline/Particles/Unlit");
            if (particleShader == null) particleShader = Shader.Find("Particles/Standard Unlit");

            // 1. Near-field dense fast diagonal needle-fine rain streaks
            _rainNearPS = CreateRainChild("PS_HardRainNear", _manifest != null ? _manifest.rainStreakTex : null, particleShader, additive: true, stretch: true);
            ConfigureOverheadRainPS(_rainNearPS, heightAboveCam: 11f, boxXZ: 22f, speedDown: -31f, windX: 5.5f, windZ: 1.8f,
                minSize: 0.018f, maxSize: 0.032f, lengthScale: 14.0f, color: new Color(0.72f, 0.82f, 0.96f, 0.48f), maxParticles: 1200, rate: _rainEmissionRate);

            // 2. Outer wider rain curtain for heavy storm depth across the open airbase
            _rainFarPS = CreateRainChild("PS_HardRainCurtain", _manifest != null ? _manifest.rainStreakTex : null, particleShader, additive: true, stretch: true);
            ConfigureOverheadRainPS(_rainFarPS, heightAboveCam: 14f, boxXZ: 42f, speedDown: -28f, windX: 5.0f, windZ: 1.6f,
                minSize: 0.026f, maxSize: 0.046f, lengthScale: 16.0f, color: new Color(0.62f, 0.74f, 0.90f, 0.30f), maxParticles: 560, rate: _outerRainEmissionRate);

            // 3. Terrain-snapped hard rain ground splashes
            _rainSplashPS = CreateRainChild("PS_HardRainSplashes", _manifest != null ? _manifest.rainSplashTex : null, particleShader, additive: true, stretch: false);
            {
                var main = _rainSplashPS.main;
                main.loop = true;
                main.startLifetime = new ParticleSystem.MinMaxCurve(0.16f, 0.28f);
                main.startSpeed = new ParticleSystem.MinMaxCurve(0.4f, 1.1f);
                main.startSize = new ParticleSystem.MinMaxCurve(0.14f, 0.26f);
                main.startColor = new Color(0.76f, 0.86f, 0.98f, 0.36f);
                main.maxParticles = 320;
                main.simulationSpace = ParticleSystemSimulationSpace.World;

                var shape = _rainSplashPS.shape;
                shape.shapeType = ParticleSystemShapeType.Box;
                shape.position = Vector3.zero;
                shape.scale = new Vector3(26f, 0.1f, 26f);

                var sizeOverLife = _rainSplashPS.sizeOverLifetime;
                sizeOverLife.enabled = true;
                sizeOverLife.size = new ParticleSystem.MinMaxCurve(1f, new AnimationCurve(
                    new Keyframe(0f, 0.25f),
                    new Keyframe(1f, 1.35f)));

                var em = _rainSplashPS.emission;
                em.rateOverTime = _splashEmissionRate;
                _rainSplashPS.Play();
            }

            // 4. Sweeping gale storm mist
            _windMistPS = CreateRainChild("PS_NightStormGaleMist", _manifest != null ? _manifest.windMistTex : null, particleShader, additive: true, stretch: true);
            {
                var main = _windMistPS.main;
                main.loop = true;
                main.startLifetime = new ParticleSystem.MinMaxCurve(1.4f, 2.2f);
                main.startSpeed = 0f;
                main.startSize = new ParticleSystem.MinMaxCurve(2.4f, 4.2f);
                main.startColor = new Color(0.42f, 0.56f, 0.72f, 0.11f);
                main.maxParticles = 96;
                main.simulationSpace = ParticleSystemSimulationSpace.World;

                var vel = _windMistPS.velocityOverLifetime;
                vel.enabled = true;
                vel.space = ParticleSystemSimulationSpace.World;
                vel.x = new ParticleSystem.MinMaxCurve(11f, 16f);
                vel.y = new ParticleSystem.MinMaxCurve(-0.5f, 0.5f);
                vel.z = new ParticleSystem.MinMaxCurve(4f, 7f);

                var shape = _windMistPS.shape;
                shape.shapeType = ParticleSystemShapeType.Box;
                shape.position = new Vector3(-14f, 1.5f, -6f);
                shape.scale = new Vector3(6f, 4f, 28f);

                var renderer = _windMistPS.GetComponent<ParticleSystemRenderer>();
                renderer.lengthScale = 3.2f;

                var em = _windMistPS.emission;
                em.rateOverTime = _windMistEmissionRate;
                _windMistPS.Play();
            }

            // 5. Sky Forked Lightning Bolt Billboard
            _lightningBoltObj = GameObject.CreatePrimitive(PrimitiveType.Quad);
            _lightningBoltObj.name = "_NightStorm_LightningBolt";
            _lightningBoltObj.transform.SetParent(transform, false);
            var col = _lightningBoltObj.GetComponent<Collider>();
            if (col != null) Destroy(col);

            var rend = _lightningBoltObj.GetComponent<MeshRenderer>();
            rend.shadowCastingMode = ShadowCastingMode.Off;
            rend.receiveShadows = false;
            if (particleShader != null)
            {
                _lightningBoltMat = new Material(particleShader);
                ConfigureParticleMaterial(_lightningBoltMat, _manifest != null ? _manifest.lightningBoltTex : null, additive: true);
                _lightningBoltMat.SetColor(IdBaseColor, new Color(0.90f, 0.96f, 1f, 1f));
                rend.sharedMaterial = _lightningBoltMat;
            }
            _lightningBoltObj.SetActive(false);
        }

        private static void ConfigureOverheadRainPS(
            ParticleSystem ps,
            float heightAboveCam,
            float boxXZ,
            float speedDown,
            float windX,
            float windZ,
            float minSize,
            float maxSize,
            float lengthScale,
            Color color,
            int maxParticles,
            float rate)
        {
            ps.transform.localRotation = Quaternion.identity;
            var main = ps.main;
            main.loop = true;
            main.startLifetime = new ParticleSystem.MinMaxCurve(0.55f, 0.85f);
            main.startSpeed = 0f;
            main.startSize = new ParticleSystem.MinMaxCurve(minSize, maxSize);
            main.startColor = color;
            main.maxParticles = maxParticles;
            main.simulationSpace = ParticleSystemSimulationSpace.World;

            var vel = ps.velocityOverLifetime;
            vel.enabled = true;
            vel.space = ParticleSystemSimulationSpace.World;
            vel.x = windX;
            vel.y = speedDown;
            vel.z = windZ;

            var shape = ps.shape;
            shape.shapeType = ParticleSystemShapeType.Box;
            shape.position = new Vector3(-windX * 0.15f, heightAboveCam, -windZ * 0.15f);
            shape.scale = new Vector3(boxXZ, 1.5f, boxXZ);

            var renderer = ps.GetComponent<ParticleSystemRenderer>();
            renderer.lengthScale = lengthScale;
            renderer.velocityScale = 0.045f;

            var em = ps.emission;
            em.rateOverTime = rate;
            ps.Play();
        }

        private ParticleSystem CreateRainChild(string goName, Texture2D tex, Shader shader, bool additive, bool stretch)
        {
            var go = new GameObject(goName);
            go.transform.SetParent(_vfxFollowRig, false);
            var ps = go.AddComponent<ParticleSystem>();
            var col = ps.collision;
            col.enabled = false;
            var renderer = go.GetComponent<ParticleSystemRenderer>();
            renderer.renderMode = stretch ? ParticleSystemRenderMode.Stretch : ParticleSystemRenderMode.Billboard;
            renderer.shadowCastingMode = ShadowCastingMode.Off;
            renderer.receiveShadows = false;
            renderer.enableGPUInstancing = true;

            if (shader != null)
            {
                var mat = new Material(shader);
                ConfigureParticleMaterial(mat, tex, additive);
                renderer.sharedMaterial = mat;
            }
            return ps;
        }

        private static void ConfigureParticleMaterial(Material mat, Texture2D tex, bool additive)
        {
            if (tex != null) mat.SetTexture("_BaseMap", tex);
            mat.SetOverrideTag("RenderType", "Transparent");
            mat.SetFloat("_Surface", 1f);
            mat.SetFloat("_Blend", additive ? 2f : 0f);
            mat.SetInt("_SrcBlend", (int)BlendMode.SrcAlpha);
            mat.SetInt("_DstBlend", (int)(additive ? BlendMode.One : BlendMode.OneMinusSrcAlpha));
            mat.SetInt("_SrcBlendAlpha", (int)BlendMode.One);
            mat.SetInt("_DstBlendAlpha", (int)(additive ? BlendMode.One : BlendMode.OneMinusSrcAlpha));
            mat.SetFloat("_ZWrite", 0f);
            mat.SetFloat("_Cull", 0f);
            mat.DisableKeyword("_ALPHAPREMULTIPLY_ON");
            mat.EnableKeyword("_SURFACE_TYPE_TRANSPARENT");
            mat.enableInstancing = true;
            mat.renderQueue = 3000;
        }

        private void BuildStormAudio()
        {
            if (_rainLoopSource == null)
            {
                _rainLoopSource = gameObject.AddComponent<AudioSource>();
                _rainLoopSource.loop = true;
                _rainLoopSource.playOnAwake = false;
                _rainLoopSource.spatialBlend = 0f;
                _rainLoopSource.volume = 0f;
                if (_heavyRainLoopClip == null && ScorchedAudioManager.Instance != null)
                {
                    _heavyRainLoopClip = ScorchedAudioManager.Instance.GetClip("amb_monsoon_deluge_loop");
                }
                _rainLoopSource.clip = _heavyRainLoopClip != null ? _heavyRainLoopClip : SynthesizeHeavyRainLoop();
            }

            if (_thunderSource == null)
            {
                _thunderSource = gameObject.AddComponent<AudioSource>();
                _thunderSource.loop = false;
                _thunderSource.playOnAwake = false;
                _thunderSource.spatialBlend = 0f;
                _thunderSource.volume = 1f;
                _thunderClip = SynthesizeRollingThunderClip();
            }
        }

        private void UpdateStormAudio(float dt)
        {
            if (_rainLoopSource == null) return;
            bool menuOpen = Scorched.UI.MainMenuUIManager.IsMainMenuOpen;
            var audioMgr = ScorchedAudioManager.Instance;
            float ambScale = audioMgr != null
                ? audioMgr.AmbientMixMultiplier
                : ScorchedSettingsManager.AmbientVolume * ScorchedAudioManager.DefaultAmbientMixTrim;

            float targetVol = menuOpen ? 0f : 0.62f * ambScale;
            _rainLoopSource.volume = Mathf.MoveTowards(_rainLoopSource.volume, targetVol, dt * 0.9f);
            if (targetVol > 0.01f && _rainLoopSource.clip != null && !_rainLoopSource.isPlaying)
            {
                _rainLoopSource.Play();
            }
            else if (targetVol <= 0.01f && _rainLoopSource.volume <= 0.01f && _rainLoopSource.isPlaying)
            {
                _rainLoopSource.Stop();
            }
        }

        private void PlayThunderOneShot()
        {
            if (_thunderSource == null || _thunderClip == null) return;
            if (Scorched.UI.MainMenuUIManager.IsMainMenuOpen) return;

            var audioMgr = ScorchedAudioManager.Instance;
            float sfxScale = audioMgr != null
                ? audioMgr.SfxVolumeScale
                : ScorchedSettingsManager.SfxVolume * ScorchedAudioManager.DefaultSfxMixTrim;

            _thunderSource.pitch = Random.Range(0.84f, 1.08f);
            _thunderSource.PlayOneShot(_thunderClip, 0.85f * sfxScale);
        }

        private static AudioClip SynthesizeHeavyRainLoop()
        {
            const int sr = 22050;
            const int samples = sr * 3;
            float[] data = new float[samples];
            var rng = new System.Random(8842);
            float lp = 0f, lpDeep = 0f;
            for (int i = 0; i < samples; i++)
            {
                float w = (float)(rng.NextDouble() * 2.0 - 1.0);
                lp = lp * 0.78f + w * 0.22f;
                lpDeep = lpDeep * 0.95f + w * 0.05f;
                data[i] = Mathf.Clamp((lp * 0.48f + lpDeep * 0.38f + (w - lp) * 0.16f) * 0.42f, -0.9f, 0.9f);
            }
            var clip = AudioClip.Create("PVE_HeavyRainLoop", samples, 1, sr, false);
            clip.SetData(data, 0);
            return clip;
        }

        private static AudioClip SynthesizeRollingThunderClip()
        {
            const int sr = 22050;
            const int samples = (int)(sr * 3.8f);
            float[] data = new float[samples];
            var rng = new System.Random(9017);
            float lp1 = 0f, lp2 = 0f;
            for (int i = 0; i < samples; i++)
            {
                float t = (float)i / sr;
                float w = (float)(rng.NextDouble() * 2.0 - 1.0);
                lp1 = lp1 * 0.972f + w * 0.028f;
                lp2 = lp2 * 0.935f + w * 0.065f;
                float crack = Mathf.Exp(-t * 14f) * (w * 0.45f + lp2 * 0.65f);
                float rumbleMod = 0.72f + 0.28f * Mathf.Sin(t * 7.5f) * Mathf.Cos(t * 3.1f);
                float roll = Mathf.Exp(-t * 0.85f) * lp1 * 2.9f * rumbleMod;
                data[i] = Mathf.Clamp((crack + roll) * 0.85f, -0.95f, 0.95f);
            }
            var clip = AudioClip.Create("PVE_RollingThunder", samples, 1, sr, false);
            clip.SetData(data, 0);
            return clip;
        }

        private void EnsureStormReflectionProbe()
        {
            if (_wetReflectionProbe == null)
            {
                _wetReflectionProbe = GetComponentInChildren<ReflectionProbe>(true);
            }

            if (_wetReflectionProbe == null)
            {
                GameObject probeGo = new GameObject("_PVEStormReflectionProbe");
                probeGo.transform.SetParent(transform, false);
                probeGo.transform.position = new Vector3(-90f, 18f, -45f);
                _wetReflectionProbe = probeGo.AddComponent<ReflectionProbe>();
            }

            _wetReflectionProbe.mode = ReflectionProbeMode.Realtime;
            _wetReflectionProbe.refreshMode = ReflectionProbeRefreshMode.ViaScripting;
            _wetReflectionProbe.timeSlicingMode = ReflectionProbeTimeSlicingMode.IndividualFaces;
            _wetReflectionProbe.resolution = 128;
            _wetReflectionProbe.size = new Vector3(760f, 180f, 540f);
            _wetReflectionProbe.center = Vector3.zero;
            _wetReflectionProbe.boxProjection = false;
            _wetReflectionProbe.cullingMask = LayerMask.GetMask("Default");
            _wetReflectionProbe.clearFlags = ReflectionProbeClearFlags.Skybox;
            _wetReflectionProbe.intensity = 1.40f;
            _wetReflectionProbe.importance = 2;
            _wetReflectionProbe.RenderProbe();
        }

        public void ApplyRainWetness()
        {
            if (_wetnessApplied) return;
            _wetnessApplied = true;
            _wetMatBackups.Clear();
            _wetTerrainBackups.Clear();

            var seenMats = new System.Collections.Generic.HashSet<Material>();
            Renderer[] renderers = FindObjectsByType<Renderer>(FindObjectsInactive.Include);
            for (int i = 0; i < renderers.Length; i++)
            {
                Renderer r = renderers[i];
                if (r == null || r is ParticleSystemRenderer) continue;
                Material[] mats = r.sharedMaterials;
                for (int j = 0; j < mats.Length; j++)
                {
                    Material m = mats[j];
                    if (m != null && seenMats.Add(m))
                    {
                        BackupAndWetMaterial(m);
                    }
                }
            }

            // Also include loaded Zombie & Loot Crate materials so dynamically spawned prefabs glisten in rain
            Material[] allLoaded = Resources.FindObjectsOfTypeAll<Material>();
            for (int i = 0; i < allLoaded.Length; i++)
            {
                Material m = allLoaded[i];
                if (m == null || seenMats.Contains(m)) continue;
                string n = m.name;
                if (n.StartsWith("Zombie ", System.StringComparison.OrdinalIgnoreCase) ||
                    n.StartsWith("Drop Supply", System.StringComparison.OrdinalIgnoreCase))
                {
                    seenMats.Add(m);
                    BackupAndWetMaterial(m);
                }
            }

            Terrain[] terrains = Terrain.activeTerrains;
            for (int i = 0; i < terrains.Length; i++)
            {
                Terrain ter = terrains[i];
                if (ter == null || ter.terrainData == null) continue;
                TerrainLayer[] layers = ter.terrainData.terrainLayers;
                for (int l = 0; l < layers.Length; l++)
                {
                    TerrainLayer tl = layers[l];
                    if (tl == null) continue;
                    _wetTerrainBackups.Add(new TerrainLayerBackup
                    {
                        Layer = tl,
                        Smoothness = tl.smoothness,
                        Specular = tl.specular,
                        Metallic = tl.metallic
                    });
                    tl.smoothness = Mathf.Max(tl.smoothness, 0.78f);
                    tl.specular = new Color(0.55f, 0.64f, 0.78f, 1f);
                    tl.metallic = Mathf.Max(tl.metallic, 0.06f);
                }
            }
        }

        private void BackupAndWetMaterial(Material m)
        {
            if (m == null || m.shader == null) return;
            string sName = m.shader.name;
            string mName = m.name;

            // Skip transparent glass, particles, skybeams, or UI materials
            if (sName.Contains("Particle") || sName.Contains("SkyBeacon") || sName.Contains("Glass") ||
                sName.Contains("Volumetric") || sName.Contains("Skybox") || mName.Contains("Emissive") ||
                mName.Contains("Glass"))
            {
                return;
            }

            var bk = new MatBackup { Mat = m };
            if (m.HasProperty(IdRoughnessIntensity)) { bk.HasRoughInt = true; bk.RoughInt = m.GetFloat(IdRoughnessIntensity); }
            if (m.HasProperty(IdRoughness)) { bk.HasRough = true; bk.Rough = m.GetFloat(IdRoughness); }
            if (m.HasProperty(IdSmoothness)) { bk.HasSmooth = true; bk.Smooth = m.GetFloat(IdSmoothness); }
            if (m.HasProperty(IdGlossiness)) { bk.HasGloss = true; bk.Gloss = m.GetFloat(IdGlossiness); }
            if (m.HasProperty(IdNormalStrength)) { bk.HasNormStr = true; bk.NormStr = m.GetFloat(IdNormalStrength); }
            if (m.HasProperty(IdBaseMapTint)) { bk.HasBaseTint = true; bk.BaseTint = m.GetColor(IdBaseMapTint); }
            if (m.HasProperty(IdAsphaltBaseTint)) { bk.HasAsphaltTint = true; bk.AsphaltTint = m.GetColor(IdAsphaltBaseTint); }
            if (m.HasProperty(IdBaseColor)) { bk.HasBaseCol = true; bk.BaseCol = m.GetColor(IdBaseColor); }
            _wetMatBackups.Add(bk);

            bool isGroundOrConcrete = mName.Contains("Concrete") || mName.Contains("Pavement") || mName.Contains("Grass") || mName.Contains("Carpark") || mName.Contains("Foundation");
            bool isMetalOrHangar = mName.Contains("Metal") || mName.Contains("Corrugated") || mName.Contains("Container") || mName.Contains("Roof") || mName.Contains("Pipe");

            if (sName == "Shader Graphs/S_General")
            {
                // In S_General: Smoothness = (1 - RoughnessTex) * _RoughnessIntensity
                float targetMult = isGroundOrConcrete ? 2.60f : (isMetalOrHangar ? 2.35f : 2.05f);
                bool alreadyWet = bk.HasRoughInt && bk.RoughInt >= targetMult - 0.05f;
                if (bk.HasRoughInt) m.SetFloat(IdRoughnessIntensity, Mathf.Max(bk.RoughInt, targetMult));
                if (bk.HasNormStr) m.SetFloat(IdNormalStrength, Mathf.Max(bk.NormStr, 1.20f));
                if (bk.HasBaseTint && !alreadyWet)
                {
                    float darken = isMetalOrHangar ? 0.84f : 0.72f;
                    m.SetColor(IdBaseMapTint, new Color(bk.BaseTint.r * darken, bk.BaseTint.g * darken, bk.BaseTint.b * (darken + 0.03f), bk.BaseTint.a));
                }
            }
            else if (sName == "Shader Graphs/S_Runway")
            {
                // In S_Runway: Smoothness = 1 - (RoughnessTex * _Roughness)
                bool alreadyWet = bk.HasRough && bk.Rough <= 0.24f;
                if (bk.HasRough) m.SetFloat(IdRoughness, Mathf.Min(bk.Rough, 0.22f));
                if (!alreadyWet)
                {
                    if (bk.HasBaseTint) m.SetColor(IdBaseMapTint, new Color(bk.BaseTint.r * 0.72f, bk.BaseTint.g * 0.73f, bk.BaseTint.b * 0.76f, bk.BaseTint.a));
                    if (bk.HasAsphaltTint) m.SetColor(IdAsphaltBaseTint, new Color(bk.AsphaltTint.r * 0.72f, bk.AsphaltTint.g * 0.73f, bk.AsphaltTint.b * 0.76f, bk.AsphaltTint.a));
                }
            }
            else if (sName == "Scorched/Environment/ExtractionPadConduit")
            {
                bool alreadyWet = bk.HasSmooth && bk.Smooth >= 0.85f;
                if (bk.HasSmooth) m.SetFloat(IdSmoothness, Mathf.Max(bk.Smooth, 0.88f));
                if (bk.HasBaseCol && !alreadyWet) m.SetColor(IdBaseColor, new Color(bk.BaseCol.r * 0.78f, bk.BaseCol.g * 0.79f, bk.BaseCol.b * 0.82f, bk.BaseCol.a));
            }
            else if (sName.Contains("Universal Render Pipeline/Lit") || sName == "Standard")
            {
                float targetSm = isGroundOrConcrete ? 0.85f : 0.78f;
                if (bk.HasSmooth) m.SetFloat(IdSmoothness, Mathf.Max(bk.Smooth, targetSm));
                if (bk.HasGloss) m.SetFloat(IdGlossiness, Mathf.Max(bk.Gloss, targetSm));
                if (m.HasProperty(IdSpecularHighlights)) m.SetFloat(IdSpecularHighlights, 1f);
                if (m.HasProperty(IdEnvironmentReflections)) m.SetFloat(IdEnvironmentReflections, 1f);
                m.DisableKeyword("_SPECULARHIGHLIGHTS_OFF");
                m.DisableKeyword("_ENVIRONMENT_REFLECTIONS_OFF");
            }
        }

        public void RestoreRainWetness()
        {
            if (!_wetnessApplied) return;
            _wetnessApplied = false;

            for (int i = 0; i < _wetMatBackups.Count; i++)
            {
                MatBackup bk = _wetMatBackups[i];
                if (bk.Mat == null) continue;
                if (bk.HasRoughInt) bk.Mat.SetFloat(IdRoughnessIntensity, bk.RoughInt);
                if (bk.HasRough) bk.Mat.SetFloat(IdRoughness, bk.Rough);
                if (bk.HasSmooth) bk.Mat.SetFloat(IdSmoothness, bk.Smooth);
                if (bk.HasGloss) bk.Mat.SetFloat(IdGlossiness, bk.Gloss);
                if (bk.HasNormStr) bk.Mat.SetFloat(IdNormalStrength, bk.NormStr);
                if (bk.HasBaseTint) bk.Mat.SetColor(IdBaseMapTint, bk.BaseTint);
                if (bk.HasAsphaltTint) bk.Mat.SetColor(IdAsphaltBaseTint, bk.AsphaltTint);
                if (bk.HasBaseCol) bk.Mat.SetColor(IdBaseColor, bk.BaseCol);
            }
            _wetMatBackups.Clear();

            for (int i = 0; i < _wetTerrainBackups.Count; i++)
            {
                TerrainLayerBackup tb = _wetTerrainBackups[i];
                if (tb.Layer == null) continue;
                tb.Layer.smoothness = tb.Smoothness;
                tb.Layer.specular = tb.Specular;
                tb.Layer.metallic = tb.Metallic;
            }
            _wetTerrainBackups.Clear();
        }
    }
}
