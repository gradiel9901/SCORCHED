using UnityEngine;
using Scorched.Backend;
using Scorched.Player;
#if UNITY_EDITOR
using UnityEditor;
#endif

namespace Scorched.UI
{
    [ExecuteAlways]
    public class ScorchedLobbyOperatorController : MonoBehaviour
    {
        [SerializeField] private Animator targetAnimator;
        [SerializeField] private AnimationClip idleClip;
        [SerializeField] private Transform skeletonRoot;
        [SerializeField] private Transform weaponTransform;
        [SerializeField] private Transform neckTransform;
        [SerializeField] private Transform headTransform;
        [SerializeField] private float breathSpeed = 1.15f;
        [SerializeField] private float swayDegrees = 2.8f;

        private Quaternion _baseRootRotation;
        private bool _hasBaseRotation;
        private float _playTime;
        private string _appliedHelmetId = string.Empty;
        private GameObject _helmetInstance;
        private ScorchedFirebaseManager _subscribedFirebase;

        private void OnEnable()
        {
            ResolveReferences();
            if (!_hasBaseRotation)
            {
                _baseRootRotation = transform.localRotation;
                _hasBaseRotation = true;
            }
            if (Application.isPlaying)
            {
                EnsureProfileSubscription();
                SyncEquippedHelmet();
            }
            SamplePose(Application.isPlaying ? _playTime : 0.45f);
        }

        private void OnDisable()
        {
            if (_subscribedFirebase != null)
            {
                _subscribedFirebase.OnProfileUpdated -= HandleProfileUpdated;
                _subscribedFirebase = null;
            }
            ClearHelmetInstance();
            if (headTransform != null)
            {
                headTransform.localScale = Vector3.one;
            }
        }

        private void EnsureProfileSubscription()
        {
            var mgr = ScorchedFirebaseManager.Instance;
            if (mgr == _subscribedFirebase) return;

            if (_subscribedFirebase != null)
            {
                _subscribedFirebase.OnProfileUpdated -= HandleProfileUpdated;
            }
            _subscribedFirebase = mgr;
            if (_subscribedFirebase != null)
            {
                _subscribedFirebase.OnProfileUpdated -= HandleProfileUpdated;
                _subscribedFirebase.OnProfileUpdated += HandleProfileUpdated;
            }
        }

        private void HandleProfileUpdated(PlayerCloudProfile profile)
        {
            if (!Application.isPlaying) return;
            SyncEquippedHelmet(profile);
        }

        private void Update()
        {
            if (!Application.isPlaying)
            {
                return;
            }

            EnsureProfileSubscription();
            SyncEquippedHelmet();
            _playTime += Time.deltaTime;
            SamplePose(_playTime);
        }

        private void LateUpdate()
        {
            if (!Application.isPlaying)
            {
                return;
            }

            SamplePose(_playTime);
        }

        public void Configure(Animator anim, AnimationClip clip, Transform root, Transform rifle)
        {
            targetAnimator = anim;
            idleClip = clip;
            skeletonRoot = root != null ? root : (anim != null ? anim.transform : transform);
            weaponTransform = rifle;
            _baseRootRotation = transform.localRotation;
            _hasBaseRotation = true;
            if (targetAnimator != null)
            {
                targetAnimator.enabled = false;
            }
            if (weaponTransform != null)
            {
                weaponTransform.gameObject.SetActive(true);
            }
            SamplePose(0.45f);
        }

        public void SamplePose(float timeSeconds)
        {
            ResolveReferences();

            if (targetAnimator != null && targetAnimator.enabled)
            {
                targetAnimator.enabled = false;
            }

            if (weaponTransform != null && !weaponTransform.gameObject.activeSelf)
            {
                weaponTransform.gameObject.SetActive(true);
            }

            GameObject sampleTarget = skeletonRoot != null
                ? skeletonRoot.gameObject
                : (targetAnimator != null ? targetAnimator.gameObject : gameObject);

            if (idleClip != null && sampleTarget != null)
            {
                float clipLen = Mathf.Max(0.1f, idleClip.length);
                idleClip.SampleAnimation(sampleTarget, timeSeconds % clipLen);
            }

            if (neckTransform != null)
            {
                neckTransform.localScale = Vector3.one;
            }
            bool hasEquippedGhostRider = Application.isPlaying &&
                string.Equals(_appliedHelmetId, PlayerHelmetCosmeticController.GhostRiderHelmetId, System.StringComparison.OrdinalIgnoreCase) &&
                _helmetInstance != null;
            if (headTransform != null)
            {
                headTransform.localScale = hasEquippedGhostRider
                    ? new Vector3(0.001f, 0.001f, 0.001f)
                    : Vector3.one;
            }

            if (_hasBaseRotation)
            {
                float sway = Mathf.Sin(timeSeconds * breathSpeed * 0.55f) * swayDegrees;
                transform.localRotation = _baseRootRotation * Quaternion.Euler(0f, sway, 0f);
            }

            if (hasEquippedGhostRider && headTransform != null)
            {
                _helmetInstance.transform.SetPositionAndRotation(headTransform.position, headTransform.rotation);
            }
        }

        private void SyncEquippedHelmet(PlayerCloudProfile profile = null)
        {
            if (!Application.isPlaying) return;

            var activeProfile = profile ?? ScorchedFirebaseManager.Instance?.CurrentProfile;
            string desiredId = activeProfile != null ? (activeProfile.equippedHelmetId ?? string.Empty) : string.Empty;

            if (string.Equals(_appliedHelmetId, desiredId, System.StringComparison.OrdinalIgnoreCase) &&
                (!string.Equals(desiredId, PlayerHelmetCosmeticController.GhostRiderHelmetId, System.StringComparison.OrdinalIgnoreCase) || _helmetInstance != null))
            {
                return;
            }

            _appliedHelmetId = desiredId;
            ClearHelmetInstance();

            if (!string.Equals(_appliedHelmetId, PlayerHelmetCosmeticController.GhostRiderHelmetId, System.StringComparison.OrdinalIgnoreCase))
            {
                return;
            }

            ResolveReferences();
            GameObject skullPrefab = Resources.Load<GameObject>("Cosmetics/GhostRiderSkull");
            if (skullPrefab == null)
            {
                Debug.LogWarning("[ScorchedLobbyOperator] GhostRiderSkull prefab missing at Resources/Cosmetics/GhostRiderSkull.");
                return;
            }

            _helmetInstance = Instantiate(skullPrefab, transform);
            _helmetInstance.name = "LobbyHelmet_GhostRiderSkull";
            _helmetInstance.transform.localScale = Vector3.one;

            var particles = _helmetInstance.GetComponentsInChildren<ParticleSystem>(true);
            for (int i = 0; i < particles.Length; i++)
            {
                var main = particles[i].main;
                main.simulationSpace = ParticleSystemSimulationSpace.Local;
                particles[i].Simulate(0.55f, true, true);
                particles[i].Play(true);
            }

            if (headTransform != null)
            {
                headTransform.localScale = new Vector3(0.001f, 0.001f, 0.001f);
                _helmetInstance.transform.SetPositionAndRotation(headTransform.position, headTransform.rotation);
            }
        }

        private void ClearHelmetInstance()
        {
            if (_helmetInstance != null)
            {
                if (Application.isPlaying)
                {
                    Destroy(_helmetInstance);
                }
                else
                {
                    DestroyImmediate(_helmetInstance);
                }
                _helmetInstance = null;
            }
        }

        private void ResolveReferences()
        {
            if (targetAnimator == null)
            {
                targetAnimator = GetComponentInChildren<Animator>(true);
            }

            if (skeletonRoot == null)
            {
                skeletonRoot = targetAnimator != null ? targetAnimator.transform : transform;
            }

            if (weaponTransform == null || neckTransform == null || headTransform == null)
            {
                Transform[] all = GetComponentsInChildren<Transform>(true);
                for (int i = 0; i < all.Length; i++)
                {
                    if (weaponTransform == null && all[i].name == "Rifle")
                    {
                        weaponTransform = all[i];
                    }
                    else if (neckTransform == null && all[i].name == "neck.x")
                    {
                        neckTransform = all[i];
                    }
                    else if (headTransform == null && all[i].name == "head.x")
                    {
                        headTransform = all[i];
                    }
                }
            }

#if UNITY_EDITOR
            if (idleClip == null)
            {
                idleClip = AssetDatabase.LoadAssetAtPath<AnimationClip>("Assets/Animations/Player/Idle.fbx");
            }
#endif
        }
    }
}
