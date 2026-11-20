using Unity.Netcode;
using UnityEngine;
using UnityEngine.InputSystem;
using Scorched.Inventory;
using Scorched.UI;

namespace Scorched.Player
{
    /// <summary>
    /// Permanent default tactical shoulder-rig flashlight for players.
    /// - Owned permanently by every player (persists across death and respawn like the Combat Knife).
    /// - Toggled with [Q] by the local owner when alive and menus are closed.
    /// - Synchronized across all clients via NetworkVariable&lt;bool&gt;.
    /// - Multi-layered realistic optics:
    ///     1. Primary photometric-cookie Spot Light with soft off-axis relief shadows
    ///     2. Secondary wide reflector spill Spot Light for realistic peripheral bounce
    ///     3. Dynamic raycast wall-bounce Point Light for close-range indoor illumination
    ///     4. Depth-softened, Fresnel-faded HDR volumetric dust-scatter cone shader
    ///     5. Emissive lens disc + mechanical toggle click SFX + damped shoulder inertia
    /// </summary>
    [DisallowMultipleComponent]
    public class PlayerFlashlightController : NetworkBehaviour
    {
        private const string CookieResourcePath = "Flashlight/tex_flashlight_cookie";
        private const string DustResourcePath = "Flashlight/tex_flashlight_dust_noise";
        private const string BodyMeshResourcePath = "Flashlight/Mesh_FlashlightBody";
        private const string LensMeshResourcePath = "Flashlight/Mesh_FlashlightLens";
        private const string ConeMeshResourcePath = "Flashlight/Mesh_FlashlightVolumetricCone";
        private const string BodyMatResourcePath = "Flashlight/M_Flashlight_Body";
        private const string LensMatResourcePath = "Flashlight/M_Flashlight_LensEmissive";
        private const string ConeMatResourcePath = "Flashlight/M_Flashlight_VolumetricBeam";
        private const string ClickSfxResourcePath = "Flashlight/sfx_flashlight_toggle";

        [Header("Default Equipment Persistence")]
        [Tooltip("Flashlight is default tactical gear and remains owned across death & respawn.")]
        [SerializeField] private bool _permanentlyOwned = true;

        [Header("Primary Hotspot Optics")]
        [SerializeField] private Color _hotspotColor = new Color(1.0f, 0.945f, 0.855f, 1.0f);
        [SerializeField] private float _hotspotIntensity = 72.0f;
        [SerializeField] private float _hotspotCloseWallIntensity = 14.5f;
        [SerializeField] private float _hotspotRange = 48.0f;
        [SerializeField] private float _hotspotSpotAngle = 48.0f;
        [SerializeField] private float _hotspotInnerAngle = 20.0f;

        [Header("Secondary Wide Spill Optics")]
        [SerializeField] private Color _spillColor = new Color(0.84f, 0.91f, 1.0f, 1.0f);
        [SerializeField] private float _spillIntensity = 7.5f;
        [SerializeField] private float _spillRange = 26.0f;
        [SerializeField] private float _spillSpotAngle = 86.0f;
        [SerializeField] private float _spillInnerAngle = 24.0f;

        [Header("Dynamic Close-Range Wall Bounce")]
        [SerializeField] private Color _bounceColor = new Color(1.0f, 0.89f, 0.74f, 1.0f);
        [SerializeField] private float _bounceMaxIntensity = 3.4f;
        [SerializeField] private float _bounceMaxDistance = 6.5f;
        [SerializeField] private float _bounceBaseRange = 6.8f;

        [Header("Volumetric Cone & Inertia")]
        [SerializeField] private float _volumetricBaseIntensity = 0.72f;
        [SerializeField] private float _aimFollowSpeed = 24.0f;
        [SerializeField] private Vector3 _firstPersonMountOffset = new Vector3(-0.22f, -0.16f, 0.36f);
        [SerializeField] private Vector3 _thirdPersonMountOffset = new Vector3(-0.16f, 0.08f, 0.22f);

        [Header("Asset References (Auto-Resolved from Resources if Unset)")]
        [SerializeField] private Texture2D _cookieTexture;
        [SerializeField] private Texture2D _dustNoiseTexture;
        [SerializeField] private Mesh _bodyMesh;
        [SerializeField] private Mesh _lensMesh;
        [SerializeField] private Mesh _volumetricConeMesh;
        [SerializeField] private Material _bodyMaterial;
        [SerializeField] private Material _lensEmissiveMaterial;
        [SerializeField] private Material _volumetricMaterial;
        [SerializeField] private AudioClip _toggleClickClip;

        /// <summary>
        /// Networked flashlight switch state synced across all connected clients.
        /// Remains owned forever even across deaths/respawns.
        /// </summary>
        public readonly NetworkVariable<bool> IsFlashlightOn = new NetworkVariable<bool>(
            false,
            NetworkVariableReadPermission.Everyone,
            NetworkVariableWritePermission.Owner);

        private PlayerHealthController _healthController;
        private PlayerMovement _playerMovement;

        private Transform _rigRoot;
        private GameObject _housingVisualRoot;
        private MeshRenderer _lensRenderer;
        private Light _primarySpotLight;
        private Light _secondarySpillLight;
        private Light _wallBouncePointLight;
        private MeshRenderer _volumetricConeRenderer;
        private AudioSource _clickAudioSource;

        private MaterialPropertyBlock _conePropBlock;
        private MaterialPropertyBlock _lensPropBlock;
        private readonly RaycastHit[] _raycastHits = new RaycastHit[8];

        private bool _offlineFlashlightOn;
        private bool _lastAppliedVisualOn;
        private bool _rigInitialized;
        private float _activationEnvelope;
        private float _currentHotspotMultiplier = 1.0f;
        private float _currentBounceIntensity;
        private Vector3 _currentBounceWorldPos;
        private float _currentBeamClipFrac = 1.0f;
        private Quaternion _smoothedBeamRotation = Quaternion.identity;
        private bool _hasSmoothedRotation;
        private bool _isWarmingUp;
        private static bool s_shadersWarmedUp;

        private static readonly int ShaderIntensityId = Shader.PropertyToID("_Intensity");
        private static readonly int ShaderBeamClipFracId = Shader.PropertyToID("_BeamClipFrac");
        private static readonly int ShaderSmokeDensityId = Shader.PropertyToID("_SmokeDensity");
        private static readonly int ShaderEmissionColorId = Shader.PropertyToID("_EmissionColor");

        /// <summary>
        /// True permanently for all players (default gear like the Combat Knife).
        /// </summary>
        public bool HasFlashlight => _permanentlyOwned;

        /// <summary>
        /// Desired switch state (even if optics temporarily pause while Dead).
        /// </summary>
        public bool IsSwitchOn => IsSpawned ? IsFlashlightOn.Value : _offlineFlashlightOn;

        /// <summary>
        /// True when both switched ON and player is not Dead (actively emitting light).
        /// </summary>
        public bool IsActivelyEmitting => HasFlashlight && IsSwitchOn && (_healthController == null || !_healthController.IsDead);

        private void Awake()
        {
            _permanentlyOwned = true;
            CacheComponents();
            LoadFallbackAssets();
            EnsureFlashlightRig();
        }

        private void Start()
        {
            if (Application.isPlaying)
            {
                StartCoroutine(WarmupFlashlightShadersRoutine());
            }
        }

        private System.Collections.IEnumerator WarmupFlashlightShadersRoutine()
        {
            if (IsActivelyEmitting)
            {
                yield break;
            }

            _isWarmingUp = true;

            // Keep lights enabled & GameObjects active during 3-frame GPU pre-warm so URP Forward+
            // compiles additional-light + cookie cluster shader variants during spawn rather than first toggle.
            if (_primarySpotLight != null)
            {
                _primarySpotLight.gameObject.SetActive(true);
                _primarySpotLight.enabled = true;
                _primarySpotLight.cullingMask = ~0;
                _primarySpotLight.renderingLayerMask = -1;
                _primarySpotLight.shadows = LightShadows.None;
                _primarySpotLight.spotAngle = 65.0f;
                _primarySpotLight.range = 15.0f;
                _primarySpotLight.intensity = 0.02f;
            }
            if (_secondarySpillLight != null)
            {
                _secondarySpillLight.gameObject.SetActive(true);
                _secondarySpillLight.enabled = true;
                _secondarySpillLight.cullingMask = ~0;
                _secondarySpillLight.renderingLayerMask = -1;
                _secondarySpillLight.shadows = LightShadows.None;
                _secondarySpillLight.range = 12.0f;
                _secondarySpillLight.intensity = 0.01f;
            }
            if (_wallBouncePointLight != null)
            {
                _wallBouncePointLight.gameObject.SetActive(true);
                _wallBouncePointLight.enabled = true;
                _wallBouncePointLight.cullingMask = ~0;
                _wallBouncePointLight.renderingLayerMask = -1;
                _wallBouncePointLight.shadows = LightShadows.None;
                _wallBouncePointLight.range = 5.0f;
                _wallBouncePointLight.intensity = 0.01f;
            }

            if (!s_shadersWarmedUp)
            {
                s_shadersWarmedUp = true;
            }

            for (int f = 0; f < 3; f++)
            {
                yield return null;
            }

            _isWarmingUp = false;
            ApplyOpticsImmediate(IsActivelyEmitting);
        }

        private void CacheComponents()
        {
            if (_healthController == null) _healthController = GetComponent<PlayerHealthController>();
            if (_playerMovement == null) _playerMovement = GetComponent<PlayerMovement>();
        }

        private void LoadFallbackAssets()
        {
            if (_cookieTexture == null) _cookieTexture = Resources.Load<Texture2D>(CookieResourcePath);
            if (_dustNoiseTexture == null) _dustNoiseTexture = Resources.Load<Texture2D>(DustResourcePath);
            if (_bodyMesh == null) _bodyMesh = Resources.Load<Mesh>(BodyMeshResourcePath);
            if (_lensMesh == null) _lensMesh = Resources.Load<Mesh>(LensMeshResourcePath);
            if (_volumetricConeMesh == null) _volumetricConeMesh = Resources.Load<Mesh>(ConeMeshResourcePath);
            if (_bodyMaterial == null) _bodyMaterial = Resources.Load<Material>(BodyMatResourcePath);
            if (_lensEmissiveMaterial == null) _lensEmissiveMaterial = Resources.Load<Material>(LensMatResourcePath);
            if (_volumetricMaterial == null) _volumetricMaterial = Resources.Load<Material>(ConeMatResourcePath);
            if (_toggleClickClip == null) _toggleClickClip = Resources.Load<AudioClip>(ClickSfxResourcePath);
        }

        public override void OnNetworkSpawn()
        {
            base.OnNetworkSpawn();
            CacheComponents();
            LoadFallbackAssets();
            EnsureFlashlightRig();

            IsFlashlightOn.OnValueChanged += HandleNetworkFlashlightChanged;
            if (IsOwner)
            {
                IsFlashlightOn.Value = _offlineFlashlightOn;
            }
            ApplyOpticsImmediate(IsActivelyEmitting);
        }

        public override void OnNetworkDespawn()
        {
            IsFlashlightOn.OnValueChanged -= HandleNetworkFlashlightChanged;
            base.OnNetworkDespawn();
        }

        private void Update()
        {
            if (!HasFlashlight)
            {
                return;
            }

            if (CanReadLocalToggleInput())
            {
                Keyboard kb = Keyboard.current ?? InputSystem.GetDevice<Keyboard>();
                if (kb != null && Scorched.Settings.ScorchedSettingsManager.WasActionPressedThisFrame(kb, Scorched.Settings.ScorchedKeyAction.Flashlight))
                {
                    ToggleFlashlight();
                }
            }
        }

        private void LateUpdate()
        {
            if (!_rigInitialized)
            {
                EnsureFlashlightRig();
            }

            bool emitting = IsActivelyEmitting;
            UpdateRigMountAndInertia();
            UpdateOpticsAndWallBounce(emitting);
        }

        private bool CanReadLocalToggleInput()
        {
            if (IsSpawned && !IsOwner) return false;
            if (MainMenuUIManager.IsMenuOpen) return false;
            if (ScorchedInputGates.IsGameplayBlocked) return false;
            if (_healthController != null && !_healthController.IsAlive) return false;
            return true;
        }

        /// <summary>
        /// Toggles the flashlight ON/OFF (local owner or offline player).
        /// </summary>
        public void ToggleFlashlight()
        {
            SetFlashlightOn(!IsSwitchOn);
        }

        /// <summary>
        /// Explicitly sets flashlight ON/OFF state. Syncs across Netcode when spawned as owner.
        /// </summary>
        public void SetFlashlightOn(bool on)
        {
            if (!HasFlashlight) return;
            if (IsSpawned && !IsOwner) return;

            bool changed = IsSwitchOn != on;
            _offlineFlashlightOn = on;

            if (IsSpawned)
            {
                if (IsFlashlightOn.Value != on)
                {
                    IsFlashlightOn.Value = on;
                }
                else if (changed)
                {
                    PlayToggleClickAudio();
                }
            }
            else if (changed)
            {
                PlayToggleClickAudio();
            }
        }

        /// <summary>
        /// Invoked by PlayerHealthController on life state transitions.
        /// Never strips or drops flashlight ownership; only pauses optics while Dead.
        /// </summary>
        public void HandleLifeStateChanged(PlayerLifeState state)
        {
            _permanentlyOwned = true;
            if (state == PlayerLifeState.Dead)
            {
                ApplyOpticsImmediate(false);
            }
            else if (state == PlayerLifeState.Alive)
            {
                ApplyOpticsImmediate(IsActivelyEmitting);
            }
        }

        /// <summary>
        /// Invoked by PlayerHealthController on respawn to guarantee persistent equipment readiness.
        /// </summary>
        public void ResetFlashlightAfterRespawn()
        {
            _permanentlyOwned = true;
            _hasSmoothedRotation = false;
            EnsureFlashlightRig();
            ApplyOpticsImmediate(IsActivelyEmitting);
        }

        private void HandleNetworkFlashlightChanged(bool previous, bool current)
        {
            if (previous != current)
            {
                PlayToggleClickAudio();
            }
        }

        private void PlayToggleClickAudio()
        {
            if (_clickAudioSource == null || _toggleClickClip == null) return;
            bool isLocalOwner = !IsSpawned || IsOwner;
            _clickAudioSource.spatialBlend = isLocalOwner ? 0.1f : 1.0f;
            _clickAudioSource.pitch = IsSwitchOn ? 1.04f : 0.92f;
            float sfxScale = Scorched.Audio.ScorchedAudioManager.Instance != null
                ? Scorched.Audio.ScorchedAudioManager.Instance.SfxVolumeScale
                : Scorched.Settings.ScorchedSettingsManager.SfxVolume * Scorched.Audio.ScorchedAudioManager.DefaultSfxMixTrim;
            _clickAudioSource.PlayOneShot(_toggleClickClip, (isLocalOwner ? 0.65f : 0.45f) * sfxScale);
        }

        private void EnsureFlashlightRig()
        {
            if (_rigInitialized && _rigRoot != null) return;

            Transform existing = transform.Find("FlashlightRig_Tactical");
            if (existing != null)
            {
                _rigRoot = existing;
            }
            else
            {
                var rigGo = new GameObject("FlashlightRig_Tactical");
                rigGo.transform.SetParent(transform, false);
                _rigRoot = rigGo.transform;
            }

            _conePropBlock ??= new MaterialPropertyBlock();
            _lensPropBlock ??= new MaterialPropertyBlock();

            // 1. Tactical anodized barrel & emissive lens housing
            _housingVisualRoot = FindOrCreateChild(_rigRoot, "FlashlightHousing");
            SetupMeshPart(_housingVisualRoot, _bodyMesh, _bodyMaterial, UnityEngine.Rendering.ShadowCastingMode.Off);

            GameObject lensGo = FindOrCreateChild(_housingVisualRoot.transform, "FlashlightLens");
            _lensRenderer = SetupMeshPart(lensGo, _lensMesh, _lensEmissiveMaterial, UnityEngine.Rendering.ShadowCastingMode.Off);

            // 2. Primary focused hotspot Spot Light (Photometric Cookie + Soft Shadows)
            GameObject primaryGo = FindOrCreateChild(_rigRoot, "Flashlight_PrimaryHotspot");
            primaryGo.transform.localPosition = new Vector3(0f, 0f, 0.06f);
            primaryGo.transform.localRotation = Quaternion.identity;
            _primarySpotLight = GetOrAddComponent<Light>(primaryGo);
            _primarySpotLight.type = LightType.Spot;
            _primarySpotLight.color = _hotspotColor;
            _primarySpotLight.intensity = 0f;
            _primarySpotLight.range = 0.01f;
            _primarySpotLight.spotAngle = _hotspotSpotAngle;
            _primarySpotLight.innerSpotAngle = _hotspotInnerAngle;
            _primarySpotLight.cookie = _cookieTexture;
            _primarySpotLight.cullingMask = ~0;
            _primarySpotLight.renderingLayerMask = -1;
            _primarySpotLight.shadows = LightShadows.None;
            _primarySpotLight.renderMode = LightRenderMode.ForcePixel;
            _primarySpotLight.enabled = true;

            // 3. Secondary wide peripheral reflector flood (indirect scatter fill, no shadows)
            GameObject spillGo = FindOrCreateChild(_rigRoot, "Flashlight_WideSpill");
            spillGo.transform.localPosition = new Vector3(0f, 0f, 0.06f);
            spillGo.transform.localRotation = Quaternion.identity;
            _secondarySpillLight = GetOrAddComponent<Light>(spillGo);
            _secondarySpillLight.type = LightType.Spot;
            _secondarySpillLight.color = _spillColor;
            _secondarySpillLight.intensity = 0f;
            _secondarySpillLight.range = 0.01f;
            _secondarySpillLight.spotAngle = _spillSpotAngle;
            _secondarySpillLight.innerSpotAngle = _spillInnerAngle;
            _secondarySpillLight.cullingMask = ~0;
            _secondarySpillLight.renderingLayerMask = -1;
            _secondarySpillLight.shadows = LightShadows.None;
            _secondarySpillLight.renderMode = LightRenderMode.Auto;
            _secondarySpillLight.enabled = true;

            // 4. Dynamic raycast wall-bounce Point Light (positions dynamically in world space)
            GameObject bounceGo = FindOrCreateChild(_rigRoot, "Flashlight_WallBounce");
            _wallBouncePointLight = GetOrAddComponent<Light>(bounceGo);
            _wallBouncePointLight.type = LightType.Point;
            _wallBouncePointLight.color = _bounceColor;
            _wallBouncePointLight.intensity = 0f;
            _wallBouncePointLight.range = 0.01f;
            _wallBouncePointLight.cullingMask = ~0;
            _wallBouncePointLight.renderingLayerMask = -1;
            _wallBouncePointLight.shadows = LightShadows.None;
            _wallBouncePointLight.enabled = true;

            // 5. GPU depth-faded & Fresnel-faded Volumetric Dust Beam Cone
            GameObject coneGo = FindOrCreateChild(_rigRoot, "Flashlight_VolumetricCone");
            coneGo.transform.localPosition = Vector3.zero;
            coneGo.transform.localRotation = Quaternion.identity;
            _volumetricConeRenderer = SetupMeshPart(coneGo, _volumetricConeMesh, _volumetricMaterial, UnityEngine.Rendering.ShadowCastingMode.Off);

            // 6. Tactile mechanical switch click AudioSource
            _clickAudioSource = GetOrAddComponent<AudioSource>(_rigRoot.gameObject);
            _clickAudioSource.playOnAwake = false;
            _clickAudioSource.loop = false;
            _clickAudioSource.minDistance = 1.5f;
            _clickAudioSource.maxDistance = 12f;
            _clickAudioSource.rolloffMode = AudioRolloffMode.Linear;

            _rigInitialized = true;
            ApplyOpticsImmediate(IsActivelyEmitting);
        }

        private void UpdateRigMountAndInertia()
        {
            if (_rigRoot == null) return;

            bool isLocalOwner = !IsSpawned || IsOwner;
            bool isAlive = _healthController == null || _healthController.IsAlive;
            Transform cam = _playerMovement != null ? _playerMovement.CameraTransform : null;

            Vector3 targetPos;
            Quaternion targetRot;

            if (isLocalOwner && isAlive && cam != null)
            {
                // First-person chest/left-shoulder tactical mount: slightly below & left of camera
                // so the spot light casts true off-axis relief shadows across bricks & props!
                targetPos = cam.TransformPoint(_firstPersonMountOffset);

                Vector3 aimPoint = cam.position + cam.forward * 24f;
                Vector3 rayDir = (aimPoint - targetPos).normalized;
                targetRot = Quaternion.LookRotation(rayDir, cam.up);

                // Keep housing hidden in local 1st-person close view so barrel never obstructs peripheral sight
                if (_housingVisualRoot != null && _housingVisualRoot.activeSelf)
                {
                    _housingVisualRoot.SetActive(false);
                }
            }
            else
            {
                Transform chest = _playerMovement != null ? _playerMovement.UpperChestBone : null;
                if (chest != null)
                {
                    targetPos = chest.TransformPoint(_thirdPersonMountOffset);
                    float pitch = _playerMovement != null ? _playerMovement.CameraPitch : 0f;
                    targetRot = Quaternion.LookRotation(transform.forward, Vector3.up) * Quaternion.Euler(pitch * 0.7f, 0f, 0f);
                }
                else
                {
                    targetPos = transform.position + transform.rotation * new Vector3(-0.16f, 1.38f, 0.24f);
                    float pitch = _playerMovement != null ? _playerMovement.CameraPitch : 0f;
                    targetRot = transform.rotation * Quaternion.Euler(pitch * 0.7f, 0f, 0f);
                }

                if (_housingVisualRoot != null && !_housingVisualRoot.activeSelf)
                {
                    _housingVisualRoot.SetActive(isAlive);
                }
            }

            _rigRoot.position = targetPos;
            if (!_hasSmoothedRotation)
            {
                _smoothedBeamRotation = targetRot;
                _hasSmoothedRotation = true;
            }
            else
            {
                float t = 1f - Mathf.Exp(-_aimFollowSpeed * Time.deltaTime);
                _smoothedBeamRotation = Quaternion.Slerp(_smoothedBeamRotation, targetRot, t);
            }
            _rigRoot.rotation = _smoothedBeamRotation;
        }

        private void UpdateOpticsAndWallBounce(bool emitting)
        {
            float targetEnv = emitting ? 1f : 0f;
            float rate = emitting ? 36f : 44f;
            _activationEnvelope = Mathf.MoveTowards(_activationEnvelope, targetEnv, Time.deltaTime * rate);

            bool active = _activationEnvelope > 0.002f;
            if (_lastAppliedVisualOn != active && !active)
            {
                ApplyOpticsImmediate(false);
                return;
            }
            _lastAppliedVisualOn = active;

            // Smooth LED luminous turn-on curve
            float env = _activationEnvelope * _activationEnvelope * (3f - 2f * _activationEnvelope);

            // Dynamic forward obstacle/wall bounce raycast + volumetric cone clip + close-wall blowout prevention
            float targetBounceIntensity = 0f;
            float targetClipFrac = 1.0f;
            float targetHotspotScale = 1.0f;

            if (active && _rigRoot != null)
            {
                Vector3 origin = _rigRoot.position + _rigRoot.forward * 0.10f;
                Vector3 dir = _rigRoot.forward;
                float hitDist = 14.0f;
                bool foundValidHit = false;
                RaycastHit bestHit = default;

                int count = Physics.SphereCastNonAlloc(origin, 0.07f, dir, _raycastHits, 14.0f, ~0, QueryTriggerInteraction.Ignore);
                for (int i = 0; i < count; i++)
                {
                    RaycastHit hit = _raycastHits[i];
                    if (hit.collider == null || hit.collider.isTrigger) continue;
                    if (hit.transform == transform || hit.transform.IsChildOf(transform)) continue;
                    if (hit.distance < hitDist)
                    {
                        hitDist = hit.distance;
                        bestHit = hit;
                        foundValidHit = true;
                    }
                }

                if (foundValidHit)
                {
                    targetClipFrac = Mathf.Clamp((hitDist + 0.35f) / 14.0f, 0.07f, 1.0f);
                    // Smooth distance-compensated auto-exposure so close walls keep full brick/crate texture
                    // while 8m-35m halls receive high candela punch!
                    float closeBlend = Mathf.SmoothStep(1.2f, 5.2f, hitDist);
                    float closeRatio = Mathf.Clamp01(_hotspotCloseWallIntensity / Mathf.Max(1f, _hotspotIntensity));
                    targetHotspotScale = Mathf.Lerp(closeRatio, 1.0f, closeBlend);

                    if (hitDist <= _bounceMaxDistance)
                    {
                        float proximity = 1f - Mathf.Clamp01(hitDist / _bounceMaxDistance);
                        targetBounceIntensity = _bounceMaxIntensity * Mathf.Pow(proximity, 0.72f) * env;
                        Vector3 desiredPos = bestHit.point + bestHit.normal * 0.34f;
                        _currentBounceWorldPos = _currentBounceIntensity <= 0.01f
                            ? desiredPos
                            : Vector3.Lerp(_currentBounceWorldPos, desiredPos, 1f - Mathf.Exp(-24f * Time.deltaTime));
                    }
                }
            }

            _currentHotspotMultiplier = Mathf.Lerp(_currentHotspotMultiplier, targetHotspotScale, 1f - Mathf.Exp(-14f * Time.deltaTime));
            _currentBounceIntensity = Mathf.Lerp(_currentBounceIntensity, targetBounceIntensity, 1f - Mathf.Exp(-18f * Time.deltaTime));
            _currentBeamClipFrac = Mathf.Lerp(_currentBeamClipFrac, targetClipFrac, 1f - Mathf.Exp(-22f * Time.deltaTime));

            if (_isWarmingUp && !active)
            {
                return;
            }
            if (active)
            {
                _isWarmingUp = false;
            }

            if (_primarySpotLight != null)
            {
                // Keep Light component & GameObject permanently active so URP Forward+ never hitches on toggle.
                _primarySpotLight.enabled = true;
                _primarySpotLight.cullingMask = ~0;
                _primarySpotLight.renderingLayerMask = -1;
                _primarySpotLight.shadows = LightShadows.None;
                _primarySpotLight.spotAngle = _hotspotSpotAngle;
                _primarySpotLight.range = active ? _hotspotRange : 0.05f;
                _primarySpotLight.intensity = active ? (_hotspotIntensity * _currentHotspotMultiplier * env) : 0.001f;
            }

            if (_secondarySpillLight != null)
            {
                _secondarySpillLight.enabled = true;
                _secondarySpillLight.cullingMask = ~0;
                _secondarySpillLight.renderingLayerMask = -1;
                _secondarySpillLight.shadows = LightShadows.None;
                _secondarySpillLight.range = active ? _spillRange : 0.05f;
                _secondarySpillLight.intensity = active ? (_spillIntensity * Mathf.Lerp(0.55f, 1.0f, _currentHotspotMultiplier) * env) : 0.001f;
            }

            if (_wallBouncePointLight != null)
            {
                bool bounceOn = active && _currentBounceIntensity > 0.03f;
                _wallBouncePointLight.enabled = true;
                _wallBouncePointLight.cullingMask = ~0;
                _wallBouncePointLight.renderingLayerMask = -1;
                _wallBouncePointLight.shadows = LightShadows.None;
                _wallBouncePointLight.range = bounceOn ? _bounceBaseRange : 0.05f;
                if (bounceOn)
                {
                    _wallBouncePointLight.transform.position = _currentBounceWorldPos;
                    _wallBouncePointLight.intensity = _currentBounceIntensity;
                }
                else
                {
                    _wallBouncePointLight.intensity = 0.001f;
                }
            }

            if (_volumetricConeRenderer != null)
            {
                _volumetricConeRenderer.enabled = active;
                if (active && _conePropBlock != null)
                {
                    // Subtle volumetric scatter boost when dense storm/valley fog is active
                    float fogBoost = RenderSettings.fog ? Mathf.Lerp(1.0f, 1.65f, Mathf.Clamp01(RenderSettings.fogDensity * 45f)) : 1.0f;
                    _volumetricConeRenderer.GetPropertyBlock(_conePropBlock);
                    _conePropBlock.SetFloat(ShaderIntensityId, _volumetricBaseIntensity * env);
                    _conePropBlock.SetFloat(ShaderBeamClipFracId, _currentBeamClipFrac);
                    _conePropBlock.SetFloat(ShaderSmokeDensityId, fogBoost);
                    _volumetricConeRenderer.SetPropertyBlock(_conePropBlock);
                }
            }

            if (_lensRenderer != null && _lensPropBlock != null)
            {
                _lensRenderer.GetPropertyBlock(_lensPropBlock);
                Color emissive = active
                    ? new Color(1.0f, 0.92f, 0.78f, 1.0f) * (3.8f * env)
                    : Color.black;
                _lensPropBlock.SetColor(ShaderEmissionColorId, emissive);
                _lensRenderer.SetPropertyBlock(_lensPropBlock);
            }
        }

        private void ApplyOpticsImmediate(bool on)
        {
            _activationEnvelope = on ? 1f : 0f;
            _lastAppliedVisualOn = on;
            if (!on)
            {
                _currentBounceIntensity = 0f;
            }

            if (_primarySpotLight != null)
            {
                _primarySpotLight.enabled = true;
                _primarySpotLight.cullingMask = ~0;
                _primarySpotLight.renderingLayerMask = -1;
                _primarySpotLight.shadows = LightShadows.None;
                _primarySpotLight.spotAngle = _hotspotSpotAngle;
                _primarySpotLight.range = on ? _hotspotRange : 0.05f;
                _primarySpotLight.intensity = on ? _hotspotIntensity : 0.001f;
            }
            if (_secondarySpillLight != null)
            {
                _secondarySpillLight.enabled = true;
                _secondarySpillLight.cullingMask = ~0;
                _secondarySpillLight.renderingLayerMask = -1;
                _secondarySpillLight.shadows = LightShadows.None;
                _secondarySpillLight.range = on ? _spillRange : 0.05f;
                _secondarySpillLight.intensity = on ? _spillIntensity : 0.001f;
            }
            if (_wallBouncePointLight != null)
            {
                _wallBouncePointLight.enabled = true;
                _wallBouncePointLight.cullingMask = ~0;
                _wallBouncePointLight.renderingLayerMask = -1;
                _wallBouncePointLight.shadows = LightShadows.None;
                _wallBouncePointLight.range = 0.05f;
                _wallBouncePointLight.intensity = 0.001f;
            }
            if (_volumetricConeRenderer != null)
            {
                _volumetricConeRenderer.enabled = on;
            }
            if (_lensRenderer != null && _lensPropBlock != null)
            {
                _lensRenderer.GetPropertyBlock(_lensPropBlock);
                _lensPropBlock.SetColor(ShaderEmissionColorId, on ? new Color(1.0f, 0.92f, 0.78f, 1.0f) * 3.8f : Color.black);
                _lensRenderer.SetPropertyBlock(_lensPropBlock);
            }
        }

        private static GameObject FindOrCreateChild(Transform parent, string childName)
        {
            Transform existing = parent.Find(childName);
            if (existing != null) return existing.gameObject;

            var go = new GameObject(childName);
            go.transform.SetParent(parent, false);
            return go;
        }

        private static T GetOrAddComponent<T>(GameObject go) where T : Component
        {
            T comp = go.GetComponent<T>();
            return comp != null ? comp : go.AddComponent<T>();
        }

        private static MeshRenderer SetupMeshPart(
            GameObject go,
            Mesh mesh,
            Material material,
            UnityEngine.Rendering.ShadowCastingMode shadowMode)
        {
            var mf = GetOrAddComponent<MeshFilter>(go);
            if (mesh != null) mf.sharedMesh = mesh;

            var mr = GetOrAddComponent<MeshRenderer>(go);
            if (material != null) mr.sharedMaterial = material;
            mr.shadowCastingMode = shadowMode;
            mr.receiveShadows = false;
            mr.lightProbeUsage = UnityEngine.Rendering.LightProbeUsage.Off;
            return mr;
        }
    }
}
