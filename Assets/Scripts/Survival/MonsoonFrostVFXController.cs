using UnityEngine;

namespace Scorched.Survival
{
    /// <summary>
    /// Drives the HypothermiaFrost_FullScreenPass material in real time during Monsoon Deluge mode:
    /// - Lens raindrops when outside in storm rain
    /// - Stage 1 (10-40%): Icy cyan edge vignette & cold mist
    /// - Stage 2 (40-75%): Crawling crystalline frost needles + cold shiver tremor
    /// - Stage 3 (75-100%): Deep frost closure + severe shiver + freezing diplopia (double vision)
    /// Zeroed completely in Solar Drought mode so there is zero interference.
    /// </summary>
    [DisallowMultipleComponent]
    public class MonsoonFrostVFXController : MonoBehaviour
    {
        public static MonsoonFrostVFXController Instance { get; private set; }

        private static readonly int IdHypoNormalized = Shader.PropertyToID("_HypothermiaNormalized");
        private static readonly int IdRainIntensity = Shader.PropertyToID("_RainIntensity");
        private static readonly int IdVignetteIntensity = Shader.PropertyToID("_VignetteIntensity");
        private static readonly int IdVignetteRadius = Shader.PropertyToID("_VignetteRadius");
        private static readonly int IdShiverStrength = Shader.PropertyToID("_ShiverStrength");
        private static readonly int IdDoubleVisionIntensity = Shader.PropertyToID("_DoubleVisionIntensity");

        private MonsoonResourceManifest _manifest;
        private Material _frostMat;
        private float _smoothedHypo = 0f;
        private float _smoothedRain = 0f;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void EnsureExistsAfterSceneLoad()
        {
            if (Instance == null && FindAnyObjectByType<MonsoonFrostVFXController>() == null)
            {
                var go = new GameObject("MonsoonFrostVFXController");
                go.AddComponent<MonsoonFrostVFXController>();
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
            if (_manifest != null)
            {
                _frostMat = _manifest.hypothermiaFrostMat;
            }
        }

        private void OnDisable()
        {
            ResetMaterialUniforms();
        }

        private void OnDestroy()
        {
            if (Instance == this)
            {
                ResetMaterialUniforms();
                Instance = null;
            }
        }

        private void ResetMaterialUniforms()
        {
            if (_frostMat == null) return;
            _frostMat.SetFloat(IdHypoNormalized, 0f);
            _frostMat.SetFloat(IdRainIntensity, 0f);
            _frostMat.SetFloat(IdVignetteIntensity, 0f);
            _frostMat.SetFloat(IdVignetteRadius, 0.62f);
            _frostMat.SetFloat(IdShiverStrength, 0f);
            _frostMat.SetFloat(IdDoubleVisionIntensity, 0f);
        }

        private void Update()
        {
            if (_frostMat == null)
            {
                _manifest = MonsoonResourceManifest.Load();
                if (_manifest != null) _frostMat = _manifest.hypothermiaFrostMat;
                if (_frostMat == null) return;
            }

            if (!MonsoonDelugeController.IsMonsoonActive)
            {
                _smoothedHypo = 0f;
                _smoothedRain = 0f;
                ResetMaterialUniforms();
                return;
            }

            var thermal = ResolveLocalThermal();
            float targetHypo = thermal != null ? Mathf.Clamp01(thermal.HeatExposure / Mathf.Max(1f, thermal.MaxHeatExposure)) : 0f;
            bool inShelter = thermal != null && thermal.IsInShade;
            bool raining = MonsoonDelugeController.IsRainingNow;
            bool flooding = MonsoonDelugeController.IsFloodingEventActive;
            float targetRain = (raining && !inShelter) ? (flooding ? 1.0f : 0.68f) : 0f;

            float dt = Time.deltaTime;
            _smoothedHypo = Mathf.MoveTowards(_smoothedHypo, targetHypo, dt * 1.8f);
            _smoothedRain = Mathf.MoveTowards(_smoothedRain, targetRain, dt * 1.4f);

            // Stage mapping cleanly from Hypothermia 0..100%
            float vignette = _smoothedHypo > 0.10f
                ? Mathf.InverseLerp(0.10f, 0.85f, _smoothedHypo) * 0.88f
                : 0f;
            float radius = Mathf.Lerp(0.64f, 0.34f, Mathf.Clamp01(_smoothedHypo));
            float shiver = _smoothedHypo > 0.40f
                ? Mathf.InverseLerp(0.40f, 1.0f, _smoothedHypo) * 0.0085f
                : 0f;
            float diplopia = _smoothedHypo > 0.75f
                ? Mathf.InverseLerp(0.75f, 1.0f, _smoothedHypo) * 0.011f
                : 0f;

            _frostMat.SetFloat(IdHypoNormalized, _smoothedHypo);
            _frostMat.SetFloat(IdRainIntensity, _smoothedRain);
            _frostMat.SetFloat(IdVignetteIntensity, vignette);
            _frostMat.SetFloat(IdVignetteRadius, radius);
            _frostMat.SetFloat(IdShiverStrength, shiver);
            _frostMat.SetFloat(IdDoubleVisionIntensity, diplopia);
        }

        private PlayerThermalController _cachedLocalThermal;

        private PlayerThermalController ResolveLocalThermal()
        {
            if (_cachedLocalThermal != null && _cachedLocalThermal.gameObject.activeInHierarchy &&
                (!_cachedLocalThermal.IsSpawned || _cachedLocalThermal.IsOwner))
            {
                return _cachedLocalThermal;
            }

            var players = Scorched.Player.PlayerHealthController.ActiveInstances;
            for (int i = 0; i < players.Count; i++)
            {
                var hc = players[i];
                if (hc != null && hc.gameObject.activeInHierarchy && (!hc.IsSpawned || hc.IsOwner))
                {
                    var tc = hc.GetComponent<PlayerThermalController>();
                    if (tc != null)
                    {
                        _cachedLocalThermal = tc;
                        return tc;
                    }
                }
            }
            return null;
        }
    }
}
