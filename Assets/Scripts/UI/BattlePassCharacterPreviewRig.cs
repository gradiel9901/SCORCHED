using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;
using Scorched.Backend;
using Scorched.Player;

namespace Scorched.UI
{
    /// <summary>
    /// Isolated 3D RenderTexture character preview rig for the Battle Pass UI.
    /// Supports drag-to-rotate, head close-up / full-body camera framing, and live helmet cosmetic previewing
    /// (including Ghost Rider burning skull) before purchasing the Blackcell Pass.
    /// </summary>
    [DisallowMultipleComponent]
    public class BattlePassCharacterPreviewRig : MonoBehaviour, IBeginDragHandler, IDragHandler
    {
        private RawImage _targetRawImage;
        private RenderTexture _renderTexture;
        private GameObject _stageRoot;
        private Camera _previewCamera;
        private Transform _characterPivot;
        private GameObject _characterInstance;
        private Transform _headBone;

        private GameObject _previewHelmetInstance;
        private string _activeHelmetId = string.Empty;

        private float _yawAngle = -16f; // Heroic front-facing 3/4 view toward camera
        private bool _isDragging;
        private bool _closeUpMode;
        private float _zoomBlend = 0f; // 0 = full body, 1 = head close-up

        private static readonly Vector3 StageOrigin = new Vector3(0f, -650f, 0f);

        public bool IsCloseUpMode => _closeUpMode;

        public void Initialize(RawImage targetRawImage)
        {
            _targetRawImage = targetRawImage;
            EnsureStage();
            SetStageActive(false);
        }

        private void OnDestroy()
        {
            if (_renderTexture != null)
            {
                if (_previewCamera != null) _previewCamera.targetTexture = null;
                _renderTexture.Release();
                Destroy(_renderTexture);
                _renderTexture = null;
            }
            if (_stageRoot != null)
            {
                Destroy(_stageRoot);
                _stageRoot = null;
            }
        }

        public void SetStageActive(bool active)
        {
            if (active)
            {
                EnsureStage();
            }
            if (_stageRoot != null)
            {
                _stageRoot.SetActive(active);
            }
            if (_previewCamera != null)
            {
                _previewCamera.enabled = active;
            }
            if (active && _targetRawImage != null && _renderTexture != null)
            {
                _targetRawImage.texture = _renderTexture;
            }
        }

        public void SetCloseUpMode(bool closeUp)
        {
            _closeUpMode = closeUp;
        }

        public void ToggleCloseUpMode()
        {
            _closeUpMode = !_closeUpMode;
        }

        public void ResetRotation()
        {
            _yawAngle = -16f;
            if (_characterPivot != null)
            {
                _characterPivot.localRotation = Quaternion.Euler(0f, _yawAngle, 0f);
            }
        }

        public void PreviewCosmetic(BattlePassRewardItem item, PlayerCloudProfile profile)
        {
            EnsureStage();
            if (item == null)
            {
                ApplyHelmetVisual(profile != null ? profile.equippedHelmetId : string.Empty);
                _closeUpMode = false;
                return;
            }

            if (item.rewardType == BattlePassRewardType.HelmetSkin)
            {
                ApplyHelmetVisual(item.rewardId);
                _closeUpMode = true;
            }
            else
            {
                ApplyHelmetVisual(profile != null ? profile.equippedHelmetId : string.Empty);
                _closeUpMode = false;
            }
        }

        private void Update()
        {
            if (_stageRoot == null || !_stageRoot.activeSelf) return;

            if (!_isDragging)
            {
                _yawAngle += Time.unscaledDeltaTime * 10f;
            }

            if (_characterPivot != null)
            {
                _characterPivot.localRotation = Quaternion.Euler(0f, _yawAngle, 0f);
            }

            if (_previewCamera != null)
            {
                float targetBlend = _closeUpMode ? 1f : 0f;
                _zoomBlend = Mathf.MoveTowards(_zoomBlend, targetBlend, Time.unscaledDeltaTime * 5.5f);

                Vector3 fullPos = StageOrigin + new Vector3(0f, 1.15f, 2.85f);
                Vector3 fullLook = StageOrigin + new Vector3(0f, 0.98f, 0f);

                Vector3 headPos = StageOrigin + new Vector3(0f, 1.66f, 1.48f);
                Vector3 headLook = StageOrigin + new Vector3(0f, 1.60f, 0f);

                Vector3 camPos = Vector3.Lerp(fullPos, headPos, _zoomBlend);
                Vector3 lookTarget = Vector3.Lerp(fullLook, headLook, _zoomBlend);
                _previewCamera.transform.position = camPos;
                _previewCamera.transform.LookAt(lookTarget, Vector3.up);
            }
        }

        private void LateUpdate()
        {
            if (_stageRoot == null || !_stageRoot.activeSelf) return;

            if (_headBone != null)
            {
                bool hasHelmet = !string.IsNullOrEmpty(_activeHelmetId);
                Vector3 desiredHeadScale = hasHelmet ? new Vector3(0.001f, 0.001f, 0.001f) : Vector3.one;
                if (_headBone.localScale != desiredHeadScale)
                {
                    _headBone.localScale = desiredHeadScale;
                }

                if (_previewHelmetInstance != null)
                {
                    _previewHelmetInstance.transform.SetPositionAndRotation(_headBone.position, _headBone.rotation);
                }
            }
        }

        public void OnBeginDrag(PointerEventData eventData)
        {
            _isDragging = true;
        }

        public void OnDrag(PointerEventData eventData)
        {
            _yawAngle -= eventData.delta.x * 0.65f;
            if (_characterPivot != null)
            {
                _characterPivot.localRotation = Quaternion.Euler(0f, _yawAngle, 0f);
            }
        }

        private void OnDisable()
        {
            _isDragging = false;
        }

        public void OnPointerUpResetDrag()
        {
            _isDragging = false;
        }

        private void EnsureStage()
        {
            if (_renderTexture == null)
            {
                _renderTexture = new RenderTexture(640, 720, 24, RenderTextureFormat.ARGB32)
                {
                    name = "RT_BattlePassCharacterPreview",
                    antiAliasing = 2
                };
                _renderTexture.Create();
            }

            if (_targetRawImage != null && _targetRawImage.texture != _renderTexture)
            {
                _targetRawImage.texture = _renderTexture;
            }

            if (_stageRoot != null) return;

            _stageRoot = new GameObject("BattlePass_CharacterPreviewStage");
            DontDestroyOnLoad(_stageRoot);
            _stageRoot.transform.position = StageOrigin;

            // Preview Camera
            var camGo = new GameObject("PreviewCamera");
            camGo.transform.SetParent(_stageRoot.transform, false);
            _previewCamera = camGo.AddComponent<Camera>();
            _previewCamera.clearFlags = CameraClearFlags.SolidColor;
            _previewCamera.backgroundColor = new Color(0.055f, 0.068f, 0.088f, 1f);
            _previewCamera.fieldOfView = 33f;
            _previewCamera.nearClipPlane = 0.05f;
            _previewCamera.farClipPlane = 20f;
            _previewCamera.targetTexture = _renderTexture;
            _previewCamera.allowHDR = true;

            // Key Light (directional light angled from front-upper-right to sculpt cheekbones, brow, & teeth cleanly)
            var keyLightGo = new GameObject("PreviewKeyLight");
            keyLightGo.transform.SetParent(_stageRoot.transform, false);
            keyLightGo.transform.localPosition = new Vector3(1.5f, 2.4f, 2.0f);
            var keyLight = keyLightGo.AddComponent<Light>();
            keyLight.type = LightType.Point;
            keyLight.range = 10f;
            keyLight.intensity = 4.6f;
            keyLight.color = new Color(1.0f, 0.96f, 0.90f);

            // Rim Light (fiery amber-orange back-left silhouette)
            var rimLightGo = new GameObject("PreviewRimLight");
            rimLightGo.transform.SetParent(_stageRoot.transform, false);
            rimLightGo.transform.localPosition = new Vector3(-1.5f, 2.15f, -1.35f);
            var rimLight = rimLightGo.AddComponent<Light>();
            rimLight.type = LightType.Point;
            rimLight.range = 9f;
            rimLight.intensity = 6.2f;
            rimLight.color = new Color(1.0f, 0.44f, 0.10f);

            // Cool Fill Light (front-left for high-contrast anatomical shading)
            var fillLightGo = new GameObject("PreviewFillLight");
            fillLightGo.transform.SetParent(_stageRoot.transform, false);
            fillLightGo.transform.localPosition = new Vector3(-1.55f, 1.35f, 1.85f);
            var fillLight = fillLightGo.AddComponent<Light>();
            fillLight.type = LightType.Point;
            fillLight.range = 8f;
            fillLight.intensity = 2.1f;
            fillLight.color = new Color(0.50f, 0.70f, 0.98f);

            // Tactical Pedestal Disc
            var pedestal = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
            pedestal.name = "PreviewPedestal";
            pedestal.transform.SetParent(_stageRoot.transform, false);
            pedestal.transform.localPosition = new Vector3(0f, -0.04f, 0f);
            pedestal.transform.localScale = new Vector3(1.05f, 0.04f, 1.05f);
            var pedCol = pedestal.GetComponent<Collider>();
            if (pedCol != null) Destroy(pedCol);
            var pedRend = pedestal.GetComponent<Renderer>();
            if (pedRend != null)
            {
                Shader lit = Shader.Find("Universal Render Pipeline/Lit") ?? Shader.Find("Standard");
                if (lit != null)
                {
                    var mat = new Material(lit);
                    mat.color = new Color(0.11f, 0.13f, 0.16f, 1f);
                    if (mat.HasProperty("_Metallic")) mat.SetFloat("_Metallic", 0.65f);
                    if (mat.HasProperty("_Smoothness")) mat.SetFloat("_Smoothness", 0.45f);
                    pedRend.sharedMaterial = mat;
                }
            }

            // Character Pivot
            var pivotGo = new GameObject("CharacterPivot");
            pivotGo.transform.SetParent(_stageRoot.transform, false);
            pivotGo.transform.localPosition = Vector3.zero;
            pivotGo.transform.localRotation = Quaternion.Euler(0f, _yawAngle, 0f);
            _characterPivot = pivotGo.transform;

            GameObject charPrefab = Resources.Load<GameObject>("Cosmetics/BattlePassCharacterPreview");
            if (charPrefab != null)
            {
                _characterInstance = Instantiate(charPrefab, _characterPivot, false);
                _characterInstance.name = "PreviewOperatorModel";
                _characterInstance.transform.localPosition = Vector3.zero;
                _characterInstance.transform.localRotation = Quaternion.identity;

                var anim = _characterInstance.GetComponentInChildren<Animator>(true);
                if (anim != null)
                {
                    anim.applyRootMotion = false;
                    anim.cullingMode = AnimatorCullingMode.AlwaysAnimate;
                    _headBone = anim.GetBoneTransform(HumanBodyBones.Head);
                }
                if (_headBone == null)
                {
                    _headBone = FindDeepChild(_characterInstance.transform, "head.x")
                        ?? FindDeepChild(_characterInstance.transform, "Head")
                        ?? FindDeepChild(_characterInstance.transform, "Bip01 Head");
                }
            }
            else
            {
                Debug.LogWarning("[BattlePassCharacterPreviewRig] Missing Resources/Cosmetics/BattlePassCharacterPreview prefab.");
            }
        }

        private void ApplyHelmetVisual(string helmetId)
        {
            string normalized = helmetId ?? string.Empty;
            if (string.Equals(_activeHelmetId, normalized, System.StringComparison.OrdinalIgnoreCase) &&
                (string.IsNullOrEmpty(normalized) || _previewHelmetInstance != null))
            {
                return;
            }

            _activeHelmetId = normalized;
            if (_previewHelmetInstance != null)
            {
                Destroy(_previewHelmetInstance);
                _previewHelmetInstance = null;
            }

            if (_headBone != null)
            {
                _headBone.localScale = string.IsNullOrEmpty(_activeHelmetId)
                    ? Vector3.one
                    : new Vector3(0.001f, 0.001f, 0.001f);
            }

            if (string.Equals(_activeHelmetId, PlayerHelmetCosmeticController.GhostRiderHelmetId, System.StringComparison.OrdinalIgnoreCase) &&
                _characterPivot != null)
            {
                GameObject skullPrefab = Resources.Load<GameObject>("Cosmetics/GhostRiderSkull");
                if (skullPrefab != null)
                {
                    _previewHelmetInstance = Instantiate(skullPrefab, _characterPivot, false);
                    _previewHelmetInstance.name = "PreviewHelmet_GhostRiderSkull";
                    _previewHelmetInstance.transform.localScale = Vector3.one;

                    var particles = _previewHelmetInstance.GetComponentsInChildren<ParticleSystem>(true);
                    for (int i = 0; i < particles.Length; i++)
                    {
                        var main = particles[i].main;
                        main.simulationSpace = ParticleSystemSimulationSpace.Local;
                        particles[i].Simulate(0.55f, true, true);
                        particles[i].Play(true);
                    }

                    if (_headBone != null)
                    {
                        _previewHelmetInstance.transform.SetPositionAndRotation(_headBone.position, _headBone.rotation);
                    }
                }
            }
        }

        private static Transform FindDeepChild(Transform root, string targetName)
        {
            if (root == null) return null;
            if (string.Equals(root.name, targetName, System.StringComparison.OrdinalIgnoreCase)) return root;
            for (int i = 0; i < root.childCount; i++)
            {
                Transform found = FindDeepChild(root.GetChild(i), targetName);
                if (found != null) return found;
            }
            return null;
        }
    }
}
