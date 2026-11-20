using System.Collections.Generic;
using Unity.Netcode;
using UnityEngine;
using UnityEngine.InputSystem;
using Scorched.Backend;
using Scorched.Combat;
using Scorched.Inventory;
using Scorched.Survival;
using Scorched.UI;

namespace Scorched.Player
{
    /// <summary>
    /// Spectator camera & target cycling controller active when the local player is Dead
    /// in Drought or Monsoon Deluge modes (FFA / Ranked FFA / Team Match).
    /// Supports cycling living survivors (LMB/E next, RMB/Q prev), smooth mouse orbit, and scroll zoom.
    /// </summary>
    public sealed class ScorchedSpectatorController
    {
        private static ScorchedSpectatorController s_instance;
        public static ScorchedSpectatorController Instance => s_instance ??= new ScorchedSpectatorController();

        private readonly List<PlayerHealthController> _candidates = new List<PlayerHealthController>(8);
        private PlayerHealthController _currentTarget;
        private float _orbitYaw;
        private float _orbitPitch = 18f;
        private float _orbitDistance = 3.2f;
        private bool _wasSpectating;

        public bool IsSpectating { get; private set; }
        public PlayerHealthController CurrentTarget => _currentTarget;

        public string CurrentTargetDisplayName
        {
            get
            {
                if (_currentTarget == null) return "NONE";
                var idSync = _currentTarget.GetComponent<PlayerCloudIdentitySync>();
                if (idSync != null)
                {
                    string synced = idSync.SyncedDisplayName.Value.ToString();
                    if (!string.IsNullOrWhiteSpace(synced))
                    {
                        return synced.Trim().ToUpperInvariant();
                    }
                }
                return $"SURVIVOR {_currentTarget.OwnerClientId + 1}";
            }
        }

        public bool TryUpdateSpectatorCamera(PlayerHealthController localHealth, Transform camTransform)
        {
            if (localHealth == null || camTransform == null)
            {
                ResetSpectatorState();
                return false;
            }

            // Spectator mode activates in Drought and Monsoon modes when Dead
            bool isEligibleMode = !HeatwaveHazardManager.IsPveNoFloodMode;
            bool shouldSpectate = isEligibleMode &&
                                  localHealth.IsDead &&
                                  !ScorchedInputGates.IsMatchEnded &&
                                  !MainMenuUIManager.IsMenuOpen;

            if (!shouldSpectate)
            {
                ResetSpectatorState();
                return false;
            }

            RefreshCandidateList(localHealth);
            if (_candidates.Count == 0)
            {
                IsSpectating = false;
                _currentTarget = null;
                return false;
            }

            if (!_wasSpectating)
            {
                _wasSpectating = true;
                _orbitYaw = _candidates[0].transform.eulerAngles.y;
                _orbitPitch = 16f;
                _orbitDistance = 3.2f;
            }

            if (_currentTarget == null || !_candidates.Contains(_currentTarget))
            {
                _currentTarget = _candidates[0];
                _orbitYaw = _currentTarget.transform.eulerAngles.y;
            }

            HandleSpectatorInputs(localHealth);

            if (_currentTarget == null)
            {
                IsSpectating = false;
                return false;
            }

            IsSpectating = true;
            PositionCameraOnTarget(_currentTarget, camTransform);
            return true;
        }

        public void ResetSpectatorState()
        {
            IsSpectating = false;
            _wasSpectating = false;
            _currentTarget = null;
            _candidates.Clear();
        }

        private void RefreshCandidateList(PlayerHealthController localHealth)
        {
            _candidates.Clear();
            var all = PlayerHealthController.ActiveInstances;
            var mm = NetworkMatchManager.Instance;
            bool isTeamMatch = mm != null && mm.IsTeamMatch;
            int localTeam = mm != null ? mm.GetPlayerTeam(localHealth.OwnerClientId) : -1;

            // If Team Match, prefer living teammates first
            if (isTeamMatch && localTeam >= 0)
            {
                for (int i = 0; i < all.Count; i++)
                {
                    var p = all[i];
                    if (p == null || p == localHealth || p.IsDead) continue;
                    if (mm.GetPlayerTeam(p.OwnerClientId) == localTeam)
                    {
                        _candidates.Add(p);
                    }
                }
                if (_candidates.Count > 0) return;
            }

            for (int i = 0; i < all.Count; i++)
            {
                var p = all[i];
                if (p == null || p == localHealth || p.IsDead) continue;
                _candidates.Add(p);
            }
        }

        private void HandleSpectatorInputs(PlayerHealthController localHealth)
        {
            if (ScorchedInputGates.IsGameplayBlocked || MainMenuUIManager.IsMenuOpen) return;

            var mouse = Mouse.current;
            var kb = Keyboard.current;

            bool nextPressed = (mouse != null && mouse.leftButton.wasPressedThisFrame) ||
                               (kb != null && (kb.eKey.wasPressedThisFrame || kb.rightArrowKey.wasPressedThisFrame));
            bool prevPressed = (mouse != null && mouse.rightButton.wasPressedThisFrame) ||
                               (kb != null && (kb.qKey.wasPressedThisFrame || kb.leftArrowKey.wasPressedThisFrame));

            if (nextPressed && _candidates.Count > 1)
            {
                int idx = _candidates.IndexOf(_currentTarget);
                int nextIdx = (idx + 1) % _candidates.Count;
                _currentTarget = _candidates[nextIdx];
                _orbitYaw = _currentTarget.transform.eulerAngles.y;
            }
            else if (prevPressed && _candidates.Count > 1)
            {
                int idx = _candidates.IndexOf(_currentTarget);
                int prevIdx = idx <= 0 ? _candidates.Count - 1 : idx - 1;
                _currentTarget = _candidates[prevIdx];
                _orbitYaw = _currentTarget.transform.eulerAngles.y;
            }

            if (mouse != null && Cursor.lockState == CursorLockMode.Locked)
            {
                Vector2 lookDelta = mouse.delta.ReadValue();
                float sens = 0.16f;
                _orbitYaw += lookDelta.x * sens;
                _orbitPitch = Mathf.Clamp(_orbitPitch - lookDelta.y * sens, -25f, 70f);

                float scroll = mouse.scroll.ReadValue().y;
                if (Mathf.Abs(scroll) > 0.01f)
                {
                    _orbitDistance = Mathf.Clamp(_orbitDistance - Mathf.Sign(scroll) * 0.35f, 1.8f, 6.0f);
                }
            }
        }

        private void PositionCameraOnTarget(PlayerHealthController target, Transform camTransform)
        {
            Vector3 pivot = target.transform.position + Vector3.up * (target.IsDowned ? 0.85f : 1.55f);
            Quaternion orbitRot = Quaternion.Euler(_orbitPitch, _orbitYaw, 0f);
            Vector3 desiredOffset = orbitRot * new Vector3(0f, 0f, -_orbitDistance);
            float desiredDist = desiredOffset.magnitude;
            Vector3 dir = desiredDist > 0.001f ? desiredOffset / desiredDist : -target.transform.forward;

            Vector3 camPos;
            if (Physics.Raycast(pivot, dir, out RaycastHit hit, desiredDist, ~0, QueryTriggerInteraction.Ignore) &&
                hit.collider != null && hit.collider.transform.root != target.transform)
            {
                camPos = pivot + dir * Mathf.Max(0.45f, hit.distance - 0.18f);
            }
            else
            {
                camPos = pivot + desiredOffset;
            }

            camTransform.position = camPos;
            camTransform.rotation = Quaternion.LookRotation((pivot - camPos).normalized, Vector3.up);
        }
    }
}
