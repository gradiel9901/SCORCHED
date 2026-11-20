using UnityEngine;
using Scorched.Backend;
using Scorched.UI;

namespace Scorched.Player
{
    /// <summary>
    /// Attaches and synchronizes equipped 3D Helmet Cosmetics (e.g., Ghost Rider Burning Skull)
    /// across Main Menu preview, 3rd-person local states, and remote multiplayer observers.
    /// </summary>
    [DisallowMultipleComponent]
    public class PlayerHelmetCosmeticController : MonoBehaviour
    {
        public const string GhostRiderHelmetId = "helmet_ghostrider_skull_t1";

        private PlayerMovement _movement;
        private PlayerHealthController _health;
        private PlayerCloudIdentitySync _identitySync;

        private string _appliedHelmetId = "";
        private GameObject _helmetInstance;
        private Renderer[] _helmetRenderers;
        private ParticleSystem[] _helmetParticles;
        private Light _helmetLight;
        private float _baseLightIntensity = 2.4f;
        private bool _wasHiddenForFps = false;

        private void Awake()
        {
            _movement = GetComponent<PlayerMovement>();
            _health = GetComponent<PlayerHealthController>();
            _identitySync = GetComponent<PlayerCloudIdentitySync>();
        }

        private void OnDestroy()
        {
            if (_helmetInstance != null)
            {
                Destroy(_helmetInstance);
                _helmetInstance = null;
            }
        }

        private void Update()
        {
            string desired = ResolveDesiredHelmetId();
            if (!string.Equals(desired, _appliedHelmetId, System.StringComparison.OrdinalIgnoreCase))
            {
                ApplyHelmet(desired);
            }

            if (_movement != null)
            {
                bool hasGhostRider = string.Equals(_appliedHelmetId, GhostRiderHelmetId, System.StringComparison.OrdinalIgnoreCase);
                if (_movement.HideOriginalHeadForHelmet != hasGhostRider)
                {
                    _movement.HideOriginalHeadForHelmet = hasGhostRider;
                }
            }

            UpdateFirstPersonVisibility();
        }

        private void LateUpdate()
        {
            if (_helmetInstance == null || _movement == null) return;

            Transform head = _movement.HeadBone;
            if (head != null)
            {
                _helmetInstance.transform.SetPositionAndRotation(head.position, head.rotation);
            }
        }

        private string ResolveDesiredHelmetId()
        {
            if (_movement != null && _movement.IsSpawned)
            {
                if (_movement.IsOwner && ScorchedFirebaseManager.Instance?.CurrentProfile != null)
                {
                    return ScorchedFirebaseManager.Instance.CurrentProfile.equippedHelmetId ?? string.Empty;
                }
                if (_identitySync != null)
                {
                    return _identitySync.SyncedHelmetId.Value.ToString();
                }
                return string.Empty;
            }

            if (ScorchedFirebaseManager.Instance?.CurrentProfile != null)
            {
                return ScorchedFirebaseManager.Instance.CurrentProfile.equippedHelmetId ?? string.Empty;
            }
            return string.Empty;
        }

        private void ApplyHelmet(string helmetId)
        {
            _appliedHelmetId = helmetId ?? string.Empty;

            if (_helmetInstance != null)
            {
                Destroy(_helmetInstance);
                _helmetInstance = null;
                _helmetRenderers = null;
                _helmetParticles = null;
                _helmetLight = null;
            }

            bool hasGhostRider = string.Equals(_appliedHelmetId, GhostRiderHelmetId, System.StringComparison.OrdinalIgnoreCase);
            if (_movement != null)
            {
                _movement.HideOriginalHeadForHelmet = hasGhostRider;
            }

            if (!hasGhostRider) return;

            GameObject prefab = Resources.Load<GameObject>("Cosmetics/GhostRiderSkull");
            if (prefab == null)
            {
                Debug.LogWarning("[PlayerHelmetCosmetic] GhostRiderSkull prefab not found at Resources/Cosmetics/GhostRiderSkull.");
                return;
            }

            _helmetInstance = Instantiate(prefab, transform);
            _helmetInstance.name = "EquippedHelmet_GhostRiderSkull";
            _helmetInstance.transform.localScale = Vector3.one;

            // Ensure no stray physics colliders exist on the cosmetic helmet that could block doorways or structures
            var strayColliders = _helmetInstance.GetComponentsInChildren<Collider>(true);
            for (int i = 0; i < strayColliders.Length; i++)
            {
                Destroy(strayColliders[i]);
            }

            _helmetRenderers = _helmetInstance.GetComponentsInChildren<Renderer>(true);
            _helmetParticles = _helmetInstance.GetComponentsInChildren<ParticleSystem>(true);
            _helmetLight = _helmetInstance.GetComponentInChildren<Light>(true);
            _baseLightIntensity = _helmetLight != null ? _helmetLight.intensity : 2.4f;
            _wasHiddenForFps = false;

            Transform head = _movement != null ? _movement.HeadBone : null;
            if (head != null)
            {
                _helmetInstance.transform.SetPositionAndRotation(head.position, head.rotation);
            }

            UpdateFirstPersonVisibility(force: true);
        }

        private void UpdateFirstPersonVisibility(bool force = false)
        {
            if (_helmetInstance == null) return;

            bool isLocalOwner = _movement == null || !_movement.IsSpawned || _movement.IsOwner;
            bool isAlive = _health == null || _health.IsAlive;
            bool inMainMenuScene = string.Equals(
                UnityEngine.SceneManagement.SceneManager.GetActiveScene().name,
                "MainMenu",
                System.StringComparison.OrdinalIgnoreCase);

            // Hide face-blocking flame cards in 1st-person alive gameplay while preserving the skull shadow
            // and soft hellfire rim illumination, and keeping 100% visibility on remote players, menus, and dead/downed views.
            bool hideForFirstPerson = isLocalOwner && isAlive && !inMainMenuScene && !MainMenuUIManager.IsMenuOpen;
            if (!force && hideForFirstPerson == _wasHiddenForFps) return;
            _wasHiddenForFps = hideForFirstPerson;

            if (_helmetRenderers != null)
            {
                for (int i = 0; i < _helmetRenderers.Length; i++)
                {
                    var r = _helmetRenderers[i];
                    if (r == null) continue;
                    if (r is ParticleSystemRenderer)
                    {
                        r.enabled = !hideForFirstPerson;
                    }
                    else
                    {
                        bool isFlame = r.name.IndexOf("Flame", System.StringComparison.OrdinalIgnoreCase) >= 0;
                        if (isFlame)
                        {
                            r.enabled = !hideForFirstPerson;
                        }
                        else
                        {
                            r.enabled = true;
                            r.shadowCastingMode = hideForFirstPerson
                                ? UnityEngine.Rendering.ShadowCastingMode.ShadowsOnly
                                : UnityEngine.Rendering.ShadowCastingMode.On;
                        }
                    }
                }
            }

            if (_helmetParticles != null)
            {
                for (int i = 0; i < _helmetParticles.Length; i++)
                {
                    var ps = _helmetParticles[i];
                    if (ps == null) continue;
                    if (hideForFirstPerson)
                    {
                        ps.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
                    }
                    else
                    {
                        if (!ps.isPlaying)
                        {
                            ps.Simulate(0.35f, true, true);
                            ps.Play(true);
                        }
                    }
                }
            }

            if (_helmetLight != null)
            {
                _helmetLight.enabled = true;
                _helmetLight.intensity = hideForFirstPerson ? _baseLightIntensity * 0.5f : _baseLightIntensity;
            }
        }
    }
}
