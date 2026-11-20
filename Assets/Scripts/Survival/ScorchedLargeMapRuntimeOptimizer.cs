using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;

namespace Scorched.Survival
{
    /// <summary>
    /// Applies smooth runtime LOD, shadow-distance, and terrain draw tuning tailored for large open-world
    /// scenes such as PVE Map without permanently altering global settings for other scenes.
    /// </summary>
    [DisallowMultipleComponent]
    public class ScorchedLargeMapRuntimeOptimizer : MonoBehaviour
    {
        [Header("Large Map Smoothness Targets")]
        [SerializeField, Range(0.5f, 2.0f)] private float _targetLodBias = 1.0f;
        [SerializeField, Range(60f, 300f)] private float _targetShadowDistance = 110f;
        [SerializeField, Range(300f, 900f)] private float _targetCameraFarClip = 580f;
        [SerializeField] private float _smallPropCullDistance = 240f;

        private float _prevLodBias;
        private float _prevShadowDistance;
        private bool _capturedPrev;

        private void OnEnable()
        {
            ApplyOptimizations();
        }

        private void Start()
        {
            ApplyOptimizations();
        }

        private void OnDisable()
        {
            if (!_capturedPrev) return;
            QualitySettings.lodBias = _prevLodBias;
            QualitySettings.shadowDistance = _prevShadowDistance;
            if (GraphicsSettings.currentRenderPipeline is UniversalRenderPipelineAsset urp)
            {
                urp.shadowDistance = _prevShadowDistance;
            }
            _capturedPrev = false;
        }

        public void ApplyOptimizations()
        {
            if (!_capturedPrev)
            {
                _prevLodBias = QualitySettings.lodBias;
                _prevShadowDistance = QualitySettings.shadowDistance;
                _capturedPrev = true;
            }

            // Cap excessive LOD bias (e.g. 2.0) that forces high-poly LOD0s out to extreme distances
            QualitySettings.lodBias = Mathf.Min(_prevLodBias, _targetLodBias);
            QualitySettings.shadowDistance = Mathf.Min(_prevShadowDistance, _targetShadowDistance);

            if (GraphicsSettings.currentRenderPipeline is UniversalRenderPipelineAsset urp)
            {
                urp.shadowDistance = Mathf.Min(urp.shadowDistance, _targetShadowDistance);
            }

            ConfigureCameraAndTerrain(Camera.main);
            var fallbackCam = GetComponent<Camera>();
            if (fallbackCam != null && fallbackCam != Camera.main)
            {
                ConfigureCameraAndTerrain(fallbackCam);
            }
        }

        private void ConfigureCameraAndTerrain(Camera cam)
        {
            if (cam != null)
            {
                cam.useOcclusionCulling = true;
                if (cam.farClipPlane > _targetCameraFarClip)
                {
                    cam.farClipPlane = _targetCameraFarClip;
                }

                // Cull tiny debris/detail layers cleanly with spherical distance culling
                float[] distances = cam.layerCullDistances;
                if (distances == null || distances.Length != 32)
                {
                    distances = new float[32];
                }
                int detailLayer = LayerMask.NameToLayer("Detail");
                if (detailLayer >= 0 && detailLayer < 32)
                {
                    distances[detailLayer] = _smallPropCullDistance;
                }
                cam.layerCullDistances = distances;
                cam.layerCullSpherical = true;
            }

            Terrain[] terrains = Terrain.activeTerrains;
            for (int i = 0; i < terrains.Length; i++)
            {
                Terrain t = terrains[i];
                if (t == null) continue;
                t.drawInstanced = true;
            }
        }
    }
}
