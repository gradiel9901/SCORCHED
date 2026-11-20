using System.Collections.Generic;
using UnityEngine;

namespace Scorched.Survival
{
    /// <summary>
    /// Tracks survivor movement in rising Monsoon floodwater, feeds the global 8-player arrays
    /// (_ActivePlayerCount, _PlayerWaterStates[8], _PlayerVelocities[8]) to ScorchedHyperRealisticFlood.shader
    /// vertex/fragment passes once per frame, and drives the smooth non-voxel PlayerFloodWake_VFX particle emitter.
    /// </summary>
    [DisallowMultipleComponent]
    public class FloodWaterInteractor : MonoBehaviour
    {
        private const int MaxTrackedPlayers = 8;
        private const string WakeRigName = "PlayerFloodWake_VFX";

        private static readonly List<FloodWaterInteractor> _activeInteractors = new List<FloodWaterInteractor>(MaxTrackedPlayers);
        private static readonly Vector4[] _shaderStates = new Vector4[MaxTrackedPlayers];
        private static readonly Vector4[] _shaderVelocities = new Vector4[MaxTrackedPlayers];

        private static readonly int IdActivePlayerCount = Shader.PropertyToID("_ActivePlayerCount");
        private static readonly int IdPlayerWaterStates = Shader.PropertyToID("_PlayerWaterStates");
        private static readonly int IdPlayerVelocities = Shader.PropertyToID("_PlayerVelocities");

        [Header("Wake & Splash Calibration")]
        [SerializeField] private float _referenceMaxSpeed = 6.0f;
        [SerializeField] private float _minSubmersionForWake = 0.08f;

        private Vector3 _prevPos;
        private Vector3 _smoothedHorizVel;
        private Vector2 _lastForwardXZ = Vector2.up;
        private bool _hasPrevPos;

        private Transform _wakeRigTransform;
        private ParticleSystem _rippleRingPS;
        private ParticleSystem _wadingSprayPS;

        public float CurrentSubmersionDepth { get; private set; }
        public float CurrentHorizontalSpeed { get; private set; }
        public Vector3 SmoothedHorizontalVelocity => _smoothedHorizVel;

        private void OnEnable()
        {
            if (!_activeInteractors.Contains(this))
            {
                _activeInteractors.Add(this);
            }
            _prevPos = transform.position;
            _hasPrevPos = true;
            EnsureWakeVfxRig();
        }

        private void OnDisable()
        {
            _activeInteractors.Remove(this);
            if (_activeInteractors.Count == 0)
            {
                Shader.SetGlobalInt(IdActivePlayerCount, 0);
            }
            SetEmitterRate(_rippleRingPS, 0f);
            SetEmitterRate(_wadingSprayPS, 0f);
        }

        private void LateUpdate()
        {
            float dt = Application.isPlaying ? Time.deltaTime : 0f;
            SampleMovementState(dt);
            UpdateWakeVfxRig();

            // Upload global shader arrays ONCE per frame from the first registered active interactor
            if (_activeInteractors.Count > 0 && _activeInteractors[0] == this)
            {
                PushGlobalShaderArrays();
            }
        }

        private void SampleMovementState(float dt)
        {
            Vector3 currentPos = transform.position;
            if (!_hasPrevPos || dt <= 0.0001f)
            {
                _prevPos = currentPos;
                _hasPrevPos = true;
                CurrentHorizontalSpeed = 0f;
                CurrentSubmersionDepth = MonsoonDelugeController.GetLocalSubmersionDepth(currentPos.y);
                return;
            }

            Vector3 delta = currentPos - _prevPos;
            delta.y = 0f;
            _prevPos = currentPos;

            Vector3 instantVel = delta / dt;
            if (instantVel.sqrMagnitude > 225f)
            {
                // Ignore large respawn/teleport jumps cleanly
                instantVel = Vector3.zero;
            }

            _smoothedHorizVel = Vector3.Lerp(_smoothedHorizVel, instantVel, Mathf.Clamp01(dt * 12f));
            CurrentHorizontalSpeed = new Vector2(_smoothedHorizVel.x, _smoothedHorizVel.z).magnitude;

            if (CurrentHorizontalSpeed > 0.12f)
            {
                _lastForwardXZ = new Vector2(_smoothedHorizVel.x, _smoothedHorizVel.z).normalized;
            }
            else
            {
                Vector3 fwd = transform.forward;
                Vector2 fxz = new Vector2(fwd.x, fwd.z);
                if (fxz.sqrMagnitude > 0.001f)
                {
                    _lastForwardXZ = fxz.normalized;
                }
            }

            CurrentSubmersionDepth = MonsoonDelugeController.GetLocalSubmersionDepth(currentPos.y);
        }

        private void UpdateWakeVfxRig()
        {
            if (_wakeRigTransform == null)
            {
                EnsureWakeVfxRig();
                if (_wakeRigTransform == null) return;
            }

            bool floodVisible = MonsoonDelugeController.IsMonsoonActive &&
                                MonsoonDelugeController.Instance != null &&
                                MonsoonDelugeController.Instance.IsFloodWaterVisible;
            bool shouldEmit = floodVisible && CurrentSubmersionDepth > _minSubmersionForWake;

            if (!shouldEmit)
            {
                if (_wakeRigTransform.gameObject.activeSelf)
                {
                    SetEmitterRate(_rippleRingPS, 0f);
                    SetEmitterRate(_wadingSprayPS, 0f);
                }
                return;
            }

            if (!_wakeRigTransform.gameObject.activeSelf)
            {
                _wakeRigTransform.gameObject.SetActive(true);
            }

            float waterY = MonsoonDelugeController.CurrentFloodWaterY;
            _wakeRigTransform.position = new Vector3(transform.position.x, waterY + 0.03f, transform.position.z);

            float speed01 = Mathf.Clamp01(CurrentHorizontalSpeed / Mathf.Max(0.5f, _referenceMaxSpeed));
            float rippleRate = 1.6f + speed01 * 7.5f;
            float sprayRate = CurrentHorizontalSpeed > 0.35f ? (6f + speed01 * 28f) : 0f;

            SetEmitterRate(_rippleRingPS, rippleRate);
            SetEmitterRate(_wadingSprayPS, sprayRate);
        }

        private static void PushGlobalShaderArrays()
        {
            if (!MonsoonDelugeController.IsMonsoonActive ||
                MonsoonDelugeController.Instance == null ||
                !MonsoonDelugeController.Instance.IsFloodWaterVisible)
            {
                Shader.SetGlobalInt(IdActivePlayerCount, 0);
                return;
            }

            float waterY = MonsoonDelugeController.CurrentFloodWaterY;
            int count = 0;

            for (int i = _activeInteractors.Count - 1; i >= 0 && count < MaxTrackedPlayers; i--)
            {
                FloodWaterInteractor interactor = _activeInteractors[i];
                if (interactor == null || !interactor.isActiveAndEnabled)
                {
                    continue;
                }

                Vector3 pos = interactor.transform.position;
                float depth = MonsoonDelugeController.GetLocalSubmersionDepth(pos.y);
                float speedMps = interactor.CurrentHorizontalSpeed;
                float speedNorm = Mathf.Clamp01(speedMps / Mathf.Max(0.5f, interactor._referenceMaxSpeed));
                Vector2 dirXZ = interactor._lastForwardXZ;

                _shaderStates[count] = new Vector4(pos.x, pos.z, waterY, speedNorm);
                _shaderVelocities[count] = new Vector4(dirXZ.x, dirXZ.y, speedMps, depth);
                count++;
            }

            for (int i = count; i < MaxTrackedPlayers; i++)
            {
                _shaderStates[i] = Vector4.zero;
                _shaderVelocities[i] = Vector4.zero;
            }

            Shader.SetGlobalInt(IdActivePlayerCount, count);
            Shader.SetGlobalVectorArray(IdPlayerWaterStates, _shaderStates);
            Shader.SetGlobalVectorArray(IdPlayerVelocities, _shaderVelocities);
        }

        private void EnsureWakeVfxRig()
        {
            Transform existing = transform.Find(WakeRigName);
            if (existing != null)
            {
                _wakeRigTransform = existing;
                var psList = existing.GetComponentsInChildren<ParticleSystem>(true);
                if (psList.Length >= 2)
                {
                    _rippleRingPS = psList[0];
                    _wadingSprayPS = psList[1];
                }
                return;
            }

            var rigGo = new GameObject(WakeRigName);
            rigGo.transform.SetParent(transform, false);
            _wakeRigTransform = rigGo.transform;

            MonsoonResourceManifest manifest = MonsoonResourceManifest.Load();
            Texture2D rippleTex = manifest != null && manifest.rainSplashTex != null
                ? manifest.rainSplashTex
                : (manifest != null ? manifest.bowWakeFoamTex : null);
            Texture2D sprayTex = manifest != null && manifest.wadingSprayTex != null
                ? manifest.wadingSprayTex
                : (manifest != null ? manifest.eventFogSheetTex : null);

            _rippleRingPS = CreateRippleRingEmitter(rigGo.transform, rippleTex);
            _wadingSprayPS = CreateWadingSprayEmitter(rigGo.transform, sprayTex);
        }

        private static Material _sharedRippleMaterial;
        private static Material _sharedSprayMaterial;

        private static ParticleSystem CreateRippleRingEmitter(Transform parent, Texture2D tex)
        {
            var go = new GameObject("WadingRippleRings");
            go.transform.SetParent(parent, false);
            go.transform.localPosition = Vector3.zero;
            go.transform.localRotation = Quaternion.Euler(90f, 0f, 0f);

            var ps = go.AddComponent<ParticleSystem>();
            var main = ps.main;
            main.playOnAwake = false;
            main.loop = true;
            main.simulationSpace = ParticleSystemSimulationSpace.World;
            main.startLifetime = new ParticleSystem.MinMaxCurve(0.85f, 1.25f);
            main.startSpeed = 0f;
            main.startSize = new ParticleSystem.MinMaxCurve(0.55f, 0.85f);
            main.startColor = new ParticleSystem.MinMaxGradient(new Color(0.82f, 0.90f, 0.96f, 0.55f));
            main.maxParticles = 32;

            var em = ps.emission;
            em.enabled = true;
            em.rateOverTime = 0f;

            var shape = ps.shape;
            shape.enabled = true;
            shape.shapeType = ParticleSystemShapeType.Circle;
            shape.radius = 0.14f;

            var sizeLife = ps.sizeOverLifetime;
            sizeLife.enabled = true;
            sizeLife.size = new ParticleSystem.MinMaxCurve(1f, AnimationCurve.Linear(0f, 0.45f, 1f, 2.35f));

            var colLife = ps.colorOverLifetime;
            colLife.enabled = true;
            var grad = new Gradient();
            grad.SetKeys(
                new[] { new GradientColorKey(new Color(0.86f, 0.93f, 0.98f), 0f), new GradientColorKey(new Color(0.68f, 0.78f, 0.85f), 1f) },
                new[] { new GradientAlphaKey(0.65f, 0f), new GradientAlphaKey(0f, 1f) }
            );
            colLife.color = new ParticleSystem.MinMaxGradient(grad);

            var psr = go.GetComponent<ParticleSystemRenderer>();
            psr.renderMode = ParticleSystemRenderMode.HorizontalBillboard;
            if (_sharedRippleMaterial == null) _sharedRippleMaterial = CreateSmoothParticleMaterial(tex, additive: true);
            psr.sharedMaterial = _sharedRippleMaterial;
            psr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            psr.receiveShadows = false;
            psr.enableGPUInstancing = true;
            return ps;
        }

        private static ParticleSystem CreateWadingSprayEmitter(Transform parent, Texture2D tex)
        {
            var go = new GameObject("WadingSprayDroplets");
            go.transform.SetParent(parent, false);
            go.transform.localPosition = Vector3.zero;

            var ps = go.AddComponent<ParticleSystem>();
            var main = ps.main;
            main.playOnAwake = false;
            main.loop = true;
            main.simulationSpace = ParticleSystemSimulationSpace.World;
            main.startLifetime = new ParticleSystem.MinMaxCurve(0.32f, 0.60f);
            main.startSpeed = new ParticleSystem.MinMaxCurve(0.85f, 2.15f);
            main.startSize = new ParticleSystem.MinMaxCurve(0.24f, 0.48f);
            main.gravityModifier = 1.65f;
            main.startColor = new ParticleSystem.MinMaxGradient(new Color(0.88f, 0.94f, 0.98f, 0.62f));
            main.maxParticles = 64;

            var em = ps.emission;
            em.enabled = true;
            em.rateOverTime = 0f;

            var shape = ps.shape;
            shape.enabled = true;
            shape.shapeType = ParticleSystemShapeType.Cone;
            shape.angle = 52f;
            shape.radius = 0.22f;
            shape.rotation = new Vector3(-90f, 0f, 0f);

            var colLife = ps.colorOverLifetime;
            colLife.enabled = true;
            var grad = new Gradient();
            grad.SetKeys(
                new[] { new GradientColorKey(Color.white, 0f), new GradientColorKey(new Color(0.75f, 0.85f, 0.92f), 1f) },
                new[] { new GradientAlphaKey(0.72f, 0f), new GradientAlphaKey(0f, 1f) }
            );
            colLife.color = new ParticleSystem.MinMaxGradient(grad);

            var psr = go.GetComponent<ParticleSystemRenderer>();
            psr.renderMode = ParticleSystemRenderMode.Billboard;
            if (_sharedSprayMaterial == null) _sharedSprayMaterial = CreateSmoothParticleMaterial(tex, additive: false);
            psr.sharedMaterial = _sharedSprayMaterial;
            psr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            psr.receiveShadows = false;
            psr.enableGPUInstancing = true;
            return ps;
        }

        private static Material CreateSmoothParticleMaterial(Texture2D tex, bool additive)
        {
            Shader sh = Shader.Find("Universal Render Pipeline/Particles/Unlit") ?? Shader.Find("Particles/Standard Unlit");
            var mat = new Material(sh) { enableInstancing = true };
            if (tex != null) mat.SetTexture("_BaseMap", tex);
            mat.SetFloat("_Surface", 1f);
            mat.SetFloat("_Blend", additive ? 2f : 0f);
            mat.EnableKeyword("_SURFACE_TYPE_TRANSPARENT");
            mat.renderQueue = 3001;
            mat.SetInt("_ZWrite", 0);
            mat.SetInt("_SrcBlend", (int)UnityEngine.Rendering.BlendMode.SrcAlpha);
            mat.SetInt("_DstBlend", (int)(additive ? UnityEngine.Rendering.BlendMode.One : UnityEngine.Rendering.BlendMode.OneMinusSrcAlpha));
            return mat;
        }

        private static void SetEmitterRate(ParticleSystem ps, float rate)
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
    }
}
