using System.Collections.Generic;
using Unity.Netcode;
using UnityEngine;
using Scorched.Combat;

namespace Scorched.Player
{
    /// <summary>
    /// Applies a Valorant-style bright red Fresnel + silhouette overlay material to remote enemy players
    /// so opponents are clearly readable against dark environments, while strictly excluding the local player (IsOwner)
    /// and friendly teammates in Team Match mode.
    /// </summary>
    [DisallowMultipleComponent]
    public class PlayerEnemyOverlayController : MonoBehaviour
    {
        private static Material s_sharedEnemyOverlayMat;

        private readonly List<Renderer> _targetRenderers = new List<Renderer>();
        private readonly Dictionary<Renderer, Material[]> _originalMaterials = new Dictionary<Renderer, Material[]>();
        private NetworkObject _netObj;
        private PlayerHealthController _healthController;
        private bool _overlayApplied;
        private float _nextTeamCheckTime;

        private void Awake()
        {
            _netObj = GetComponent<NetworkObject>();
            _healthController = GetComponent<PlayerHealthController>();
            CacheCharacterBodyRenderers();
        }

        private void Start()
        {
            CacheCharacterBodyRenderers();
            EvaluateOverlayState();
        }

        private void OnDisable()
        {
            RemoveOverlay();
        }

        private void Update()
        {
            if (_netObj == null || !_netObj.IsSpawned)
            {
                return;
            }

            if (Time.unscaledTime >= _nextTeamCheckTime)
            {
                _nextTeamCheckTime = Time.unscaledTime + 0.35f;
                EvaluateOverlayState();
            }
        }

        private void CacheCharacterBodyRenderers()
        {
            _targetRenderers.Clear();
            var renderers = GetComponentsInChildren<SkinnedMeshRenderer>(true);
            for (int i = 0; i < renderers.Length; i++)
            {
                var r = renderers[i];
                if (r == null) continue;
                if (IsInsideViewmodelOrWeapon(r.transform)) continue;

                _targetRenderers.Add(r);
                if (!_originalMaterials.ContainsKey(r))
                {
                    _originalMaterials[r] = r.sharedMaterials;
                }
            }
        }

        private static bool IsInsideViewmodelOrWeapon(Transform t)
        {
            Transform cur = t;
            while (cur != null)
            {
                string n = cur.name;
                if (n == "FPS_ViewmodelRig" || n == "WeaponSocket" || n == "Rifle")
                    return true;
                cur = cur.parent;
            }
            return false;
        }

        private bool ShouldShowEnemyOverlay()
        {
            if (_netObj == null || !_netObj.IsSpawned) return false;
            // Never show on the local player themselves
            if (_netObj.IsOwner) return false;

            if (_healthController != null && _healthController.LifeState == PlayerLifeState.Dead)
                return false;

            // In Team Match or PvE Co-op mode, hide enemy red overlay on friendly teammates
            var mm = NetworkMatchManager.Instance;
            var nm = NetworkManager.Singleton;
            if (mm != null && nm != null && (mm.CurrentGameMode == GameMode.TeamMatch || mm.CurrentGameMode == GameMode.PvE))
            {
                if (mm.CurrentGameMode == GameMode.PvE ||
                    mm.GetPlayerTeam(nm.LocalClientId) == mm.GetPlayerTeam(_netObj.OwnerClientId))
                    return false;
            }

            return true;
        }

        private void EvaluateOverlayState()
        {
            bool shouldShow = ShouldShowEnemyOverlay();
            if (shouldShow && !_overlayApplied)
            {
                ApplyOverlay();
            }
            else if (!shouldShow && _overlayApplied)
            {
                RemoveOverlay();
            }
        }

        private void ApplyOverlay()
        {
            Material overlayMat = GetOrCreateEnemyOverlayMaterial();
            if (overlayMat == null) return;

            for (int i = 0; i < _targetRenderers.Count; i++)
            {
                var r = _targetRenderers[i];
                if (r == null) continue;

                if (!_originalMaterials.TryGetValue(r, out Material[] baseMats) || baseMats == null)
                {
                    baseMats = r.sharedMaterials;
                    _originalMaterials[r] = baseMats;
                }

                bool alreadyHas = false;
                for (int m = 0; m < baseMats.Length; m++)
                {
                    if (baseMats[m] == overlayMat)
                    {
                        alreadyHas = true;
                        break;
                    }
                }

                if (alreadyHas)
                {
                    r.sharedMaterials = baseMats;
                }
                else
                {
                    var expanded = new Material[baseMats.Length + 1];
                    for (int m = 0; m < baseMats.Length; m++)
                    {
                        expanded[m] = baseMats[m];
                    }
                    expanded[baseMats.Length] = overlayMat;
                    r.sharedMaterials = expanded;
                }
            }

            _overlayApplied = true;
        }

        private void RemoveOverlay()
        {
            if (!_overlayApplied) return;

            for (int i = 0; i < _targetRenderers.Count; i++)
            {
                var r = _targetRenderers[i];
                if (r == null) continue;
                if (_originalMaterials.TryGetValue(r, out Material[] baseMats) && baseMats != null)
                {
                    r.sharedMaterials = baseMats;
                }
            }

            _overlayApplied = false;
        }

        private static Material GetOrCreateEnemyOverlayMaterial()
        {
            if (s_sharedEnemyOverlayMat != null) return s_sharedEnemyOverlayMat;

            s_sharedEnemyOverlayMat = Resources.Load<Material>("VFX/M_EnemyHighlightOverlay");
            if (s_sharedEnemyOverlayMat != null && s_sharedEnemyOverlayMat.shader != null && s_sharedEnemyOverlayMat.shader.isSupported)
            {
                return s_sharedEnemyOverlayMat;
            }

            Shader shader = Shader.Find("Scorched/VFX/EnemyHighlightOverlay");
            if (shader != null)
            {
                s_sharedEnemyOverlayMat = new Material(shader);
                s_sharedEnemyOverlayMat.SetColor("_OverlayColor", new Color(1.6f, 0.14f, 0.12f, 1.0f));
                s_sharedEnemyOverlayMat.SetFloat("_FresnelPower", 2.1f);
                s_sharedEnemyOverlayMat.SetFloat("_RimIntensity", 1.85f);
                s_sharedEnemyOverlayMat.SetFloat("_FillAlpha", 0.16f);
                s_sharedEnemyOverlayMat.SetFloat("_PulseSpeed", 2.4f);
                s_sharedEnemyOverlayMat.SetFloat("_NormalExpand", 0.003f);
            }

            return s_sharedEnemyOverlayMat;
        }
    }
}
