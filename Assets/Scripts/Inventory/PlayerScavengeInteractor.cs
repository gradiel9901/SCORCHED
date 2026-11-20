using Unity.Netcode;
using UnityEngine;
using UnityEngine.InputSystem;
using Scorched.Player;
using Scorched.UI;

namespace Scorched.Inventory
{
    /// <summary>
    /// Handles first-person raycast interaction within 3.0m (hold E for 1.0s to scavenge chests,
    /// tap E to pick up WorldItemPickups) and toggles the Cabal 30-slot Inventory & Crafting overlay
    /// via Tab or I while synchronizing Cursor.lockState.
    /// </summary>
    [DisallowMultipleComponent]
    public class PlayerScavengeInteractor : NetworkBehaviour
    {
        [Header("Scavenge Interaction")]
        [SerializeField] private float _interactDistance = 3.0f;
        [SerializeField] private LayerMask _interactMask = ~0;

        private PlayerInventoryController _inventory;
        private PlayerMovement _playerMovement;
        private PlayerHealthController _healthController;

        private LootContainerInteractable _focusedContainer;
        private LootContainerInteractable _openContainer;
        private WorldItemPickup _focusedPickup;
        private ExtractionPadInteractable _focusedExtractionPad;
        private ExtractionPadInteractable _openExtractionPad;
        private float _uiOpenGraceUntil = -1f;
        private float _openStartTime = -1f;
        private int _openedOnFrame = -1;
        private float _extractionOpenStartTime = -1f;
        private int _extractionOpenedOnFrame = -1;

        private void Awake()
        {
            _inventory = GetComponent<PlayerInventoryController>();
            _playerMovement = GetComponent<PlayerMovement>();
            _healthController = GetComponent<PlayerHealthController>();
        }

        public void CloseAllPanelsForMatchEnd()
        {
            if (ScorchedInputGates.IsExtractionOpen) CloseExtractionTerminal();
            if (ScorchedInputGates.IsBackpackOpen) SetInventoryOpen(false);
            if (ScorchedInputGates.IsContainerOpen) CloseContainerWindow();
            ClearInteractionPrompt();
        }

        private void Update()
        {
            if (IsSpawned && !IsOwner) return;
            if (Scorched.UI.MainMenuUIManager.IsMenuOpen ||
                ScorchedInputGates.IsMatchEnded ||
                (Scorched.Combat.NetworkMatchManager.Instance != null && Scorched.Combat.NetworkMatchManager.Instance.IsPreMatchFrozen))
            {
                CloseAllPanelsForMatchEnd();
                return;
            }

            var keyboard = Keyboard.current;
            bool isAlive = _healthController == null || _healthController.IsAlive;

            if (!isAlive)
            {
                if (ScorchedInputGates.IsExtractionOpen) CloseExtractionTerminal();
                if (ScorchedInputGates.IsBackpackOpen) SetInventoryOpen(false);
                if (ScorchedInputGates.IsContainerOpen) CloseContainerWindow();
                ClearInteractionPrompt();
                return;
            }

            if (keyboard != null && (Scorched.Settings.ScorchedSettingsManager.WasActionPressedThisFrame(keyboard, Scorched.Settings.ScorchedKeyAction.Inventory) || keyboard.iKey.wasPressedThisFrame))
            {
                if (ScorchedInputGates.IsExtractionOpen)
                {
                    CloseExtractionTerminal();
                }
                else if (ScorchedInputGates.IsContainerOpen && keyboard.iKey.wasPressedThisFrame)
                {
                    CloseContainerWindow();
                    SetInventoryOpen(false);
                    ScorchedInputGates.LastUiClosedFrame = Time.frameCount;
                    return;
                }
                else
                {
                    SetInventoryOpen(!ScorchedInputGates.IsBackpackOpen);
                }
            }

            if (ScorchedInputGates.IsInventoryOpen && keyboard != null && keyboard.escapeKey.wasPressedThisFrame)
            {
                CloseExtractionTerminal();
                CloseContainerWindow();
                SetInventoryOpen(false);
                ScorchedInputGates.LastUiClosedFrame = Time.frameCount;
                ClearInteractionPrompt();
                return;
            }

            if (ScorchedInputGates.IsExtractionOpen)
            {
                ExtractionPadInteractable activePad = _openExtractionPad != null
                    ? _openExtractionPad
                    : ExtractionUIController.Instance?.ActivePad;

                bool pastExtractDebounce = keyboard != null
                    && Time.frameCount > _extractionOpenedOnFrame
                    && (Time.unscaledTime - _extractionOpenStartTime) >= 0.2f;

                if (pastExtractDebounce && Scorched.Settings.ScorchedSettingsManager.WasActionPressedThisFrame(keyboard, Scorched.Settings.ScorchedKeyAction.DeliverAll))
                {
                    ExtractionUIController.Instance?.DeliverAllFromInventory();
                }
                else if (pastExtractDebounce && Scorched.Settings.ScorchedSettingsManager.WasActionPressedThisFrame(keyboard, Scorched.Settings.ScorchedKeyAction.Interact))
                {
                    if (ExtractionUIController.Instance != null && ExtractionUIController.Instance.HasQueuedItems)
                    {
                        ExtractionUIController.Instance.DeliverQueuedResources();
                    }
                    else
                    {
                        CloseExtractionTerminal();
                        ScorchedInputGates.LastUiClosedFrame = Time.frameCount;
                        ClearInteractionPrompt();
                        return;
                    }
                }

                if (ScorchedInputGates.IsExtractionOpen &&
                    (activePad == null || !activePad.IsOpen || !activePad.IsPlayerWithinZone(transform.position)))
                {
                    CloseExtractionTerminal();
                }
            }

            if (ScorchedInputGates.IsContainerOpen)
            {
                Cursor.lockState = CursorLockMode.None;
                Cursor.visible = true;

                bool tabPressed = keyboard != null && (keyboard.tabKey.wasPressedThisFrame || Scorched.Settings.ScorchedSettingsManager.WasActionPressedThisFrame(keyboard, Scorched.Settings.ScorchedKeyAction.Inventory));
                bool eShortcutPressed = keyboard != null && Scorched.Settings.ScorchedSettingsManager.WasActionPressedThisFrame(keyboard, Scorched.Settings.ScorchedKeyAction.Interact)
                    && Time.frameCount > _openedOnFrame;

                if (tabPressed)
                {
                    CloseContainerWindow();
                    ClearInteractionPrompt();
                    return;
                }
                else if (eShortcutPressed)
                {
                    bool lootedAll = ScorchedContainerLootUI.Instance != null
                        && ScorchedContainerLootUI.Instance.TriggerLootAllShortcut();
                    if (!lootedAll)
                    {
                        CloseContainerWindow();
                        ClearInteractionPrompt();
                        return;
                    }
                    // Immediate auto-close inside TriggerLootAllShortcut/OnLootChanged may have closed the window on this frame.
                    if (!ScorchedInputGates.IsContainerOpen)
                    {
                        ClearInteractionPrompt();
                        return;
                    }
                }
                else if (_openContainer == null
                    || (Time.unscaledTime >= _uiOpenGraceUntil && !_openContainer.IsWithinReach(transform.position, 4.5f)))
                {
                    CloseContainerWindow();
                }
            }

            if (ScorchedInputGates.IsInventoryOpen)
            {
                ClearInteractionPrompt();
                return;
            }

            UpdateTargetAndInteraction(keyboard);
        }

        public static void SetInventoryOpen(bool open)
        {
            bool wasOpen = ScorchedInputGates.IsBackpackOpen;
            ScorchedInputGates.IsBackpackOpen = open;
            SyncCursorAndOverlayLayout();
            if (wasOpen != open)
            {
                if (open) Scorched.Audio.ScorchedAudioManager.Instance?.PlayUIOpen();
                else Scorched.Audio.ScorchedAudioManager.Instance?.PlayUIClose();
            }
        }

        public static void CloseActiveContainer()
        {
            var local = PlayerInventoryController.LocalInstance;
            var interactor = local != null ? local.GetComponent<PlayerScavengeInteractor>() : null;
            if (interactor != null)
            {
                interactor.CloseContainerWindow();
                return;
            }

            bool wasOpen = ScorchedInputGates.IsContainerOpen;
            ScorchedInputGates.UiOpenGraceUntil = -1f;
            ScorchedInputGates.IsContainerOpen = false;
            ScorchedContainerLootUI.Instance?.SetContainer(null);
            SyncCursorAndOverlayLayout();
        }

        public static void OpenActiveExtractionTerminal(ExtractionPadInteractable pad)
        {
            if (pad == null || !pad.IsOpen) return;
            var local = PlayerInventoryController.LocalInstance;
            var interactor = local != null ? local.GetComponent<PlayerScavengeInteractor>() : null;
            if (interactor != null)
            {
                interactor.OpenExtractionTerminal(pad);
                return;
            }

            ScorchedInputGates.IsContainerOpen = false;
            ScorchedInputGates.IsExtractionOpen = true;
            ScorchedInputGates.IsBackpackOpen = true;
            ExtractionUIController.Instance?.SetTerminalPad(pad);
            SyncCursorAndOverlayLayout();
        }

        public static void CloseActiveExtractionTerminal()
        {
            var local = PlayerInventoryController.LocalInstance;
            var interactor = local != null ? local.GetComponent<PlayerScavengeInteractor>() : null;
            if (interactor != null)
            {
                interactor.CloseExtractionTerminal();
                return;
            }

            ScorchedInputGates.IsExtractionOpen = false;
            ScorchedInputGates.IsBackpackOpen = false;
            ExtractionUIController.Instance?.SetTerminalPad(null);
            SyncCursorAndOverlayLayout();
        }

        private void OpenExtractionTerminal(ExtractionPadInteractable pad)
        {
            if (pad == null || !pad.IsOpen) return;
            CloseContainerWindow();
            _openExtractionPad = pad;
            _extractionOpenedOnFrame = Time.frameCount;
            _extractionOpenStartTime = Time.unscaledTime;
            ScorchedInputGates.IsExtractionOpen = true;
            ScorchedInputGates.IsBackpackOpen = true;
            ExtractionUIController.Instance?.SetTerminalPad(pad);
            SyncCursorAndOverlayLayout();
        }

        private void CloseExtractionTerminal()
        {
            bool wasOpen = _openExtractionPad != null || ScorchedInputGates.IsExtractionOpen;
            _openExtractionPad = null;
            ScorchedInputGates.IsExtractionOpen = false;
            if (wasOpen) ScorchedInputGates.IsBackpackOpen = false;
            ExtractionUIController.Instance?.SetTerminalPad(null);
            SyncCursorAndOverlayLayout();
            if (wasOpen) Scorched.Audio.ScorchedAudioManager.Instance?.PlayUIClose();
        }

        private void OpenContainerWindow(LootContainerInteractable container)
        {
            CloseExtractionTerminal();
            if (container == null)
            {
                CloseContainerWindow();
                return;
            }

            if (_openContainer == container && ScorchedInputGates.IsContainerOpen)
            {
                ScorchedContainerLootUI.Instance?.OpenLootUI(container);
                SyncCursorAndOverlayLayout();
                return;
            }

            bool wasClosed = !ScorchedInputGates.IsContainerOpen;
            _openContainer = container;
            _openedOnFrame = Time.frameCount;
            _openStartTime = Time.unscaledTime;
            _uiOpenGraceUntil = Time.unscaledTime + 1.2f;
            ScorchedInputGates.UiOpenGraceUntil = _uiOpenGraceUntil;
            ScorchedInputGates.IsContainerOpen = true;
            ScorchedContainerLootUI.Instance?.OpenLootUI(container);
            SyncCursorAndOverlayLayout();
            if (wasClosed) Scorched.Audio.ScorchedAudioManager.Instance?.PlayLootContainerOpenSFX((byte)container.ContainerType);
        }

        private void CloseContainerWindow()
        {
            LootContainerInteractable closedContainer = _openContainer;
            bool wasOpen = closedContainer != null || ScorchedInputGates.IsContainerOpen;
            _openContainer = null;
            _uiOpenGraceUntil = -1f;
            ScorchedInputGates.UiOpenGraceUntil = -1f;
            ScorchedInputGates.IsContainerOpen = false;
            ScorchedInputGates.LastUiClosedFrame = Time.frameCount;
            ScorchedContainerLootUI.Instance?.SetContainer(null);
            SyncCursorAndOverlayLayout();
            if (wasOpen && closedContainer != null)
            {
                Scorched.Audio.ScorchedAudioManager.Instance?.PlayLootContainerCloseSFX((byte)closedContainer.ContainerType);
            }
        }

        private static void SyncCursorAndOverlayLayout()
        {
            ScorchedInventoryUI.Instance?.SetVisible(ScorchedInputGates.IsBackpackOpen || ScorchedInputGates.IsExtractionOpen);
            ScorchedCraftingUI.Instance?.SetVisible(ScorchedInputGates.IsBackpackOpen && !ScorchedInputGates.IsContainerOpen && !ScorchedInputGates.IsExtractionOpen);
            ScorchedContainerLootUI.Instance?.UpdatePanelPlacement();

            if (ScorchedInputGates.IsInventoryOpen)
            {
                Cursor.lockState = CursorLockMode.None;
                Cursor.visible = true;
            }
            else
            {
                Cursor.lockState = CursorLockMode.Locked;
                Cursor.visible = false;
            }
        }

        private void UpdateTargetAndInteraction(Keyboard keyboard)
        {
            Transform cam = _playerMovement != null && _playerMovement.CameraTransform != null
                ? _playerMovement.CameraTransform
                : (Camera.main != null ? Camera.main.transform : null);

            if (cam == null)
            {
                ClearInteractionPrompt();
                return;
            }

            FindBestInteractable(cam, out LootContainerInteractable nextContainer, out WorldItemPickup nextPickup);

            _focusedContainer = nextContainer;
            _focusedPickup = nextPickup;

            if (_focusedContainer != null)
            {
                ScorchedHUDController.Instance?.UpdateInteractionPrompt(_focusedContainer.GetPromptLabel(), 0f, true);
                if (_focusedContainer.CanScavenge && keyboard != null && Scorched.Settings.ScorchedSettingsManager.WasActionPressedThisFrame(keyboard, Scorched.Settings.ScorchedKeyAction.Interact))
                {
                    _focusedContainer.RequestOpen(_inventory);
                    OpenContainerWindow(_focusedContainer);
                }
                return;
            }

            if (_focusedPickup != null && !_focusedPickup.IsCollected)
            {
                ScorchedHUDController.Instance?.UpdateInteractionPrompt(_focusedPickup.GetPromptLabel(), 0f, true);
                if (keyboard != null && Scorched.Settings.ScorchedSettingsManager.WasActionPressedThisFrame(keyboard, Scorched.Settings.ScorchedKeyAction.Interact))
                {
                    _focusedPickup.RequestPickup(_inventory);
                }
                return;
            }

            _focusedExtractionPad = FindExtractionPadWithinZone(transform.position);
            if (_focusedExtractionPad != null)
            {
                ScorchedHUDController.Instance?.UpdateInteractionPrompt(_focusedExtractionPad.GetPromptLabel(), 0f, true);
                if (_focusedExtractionPad.IsOpen && keyboard != null && Scorched.Settings.ScorchedSettingsManager.WasActionPressedThisFrame(keyboard, Scorched.Settings.ScorchedKeyAction.Interact))
                {
                    OpenExtractionTerminal(_focusedExtractionPad);
                }
                return;
            }

            ClearInteractionPrompt();
        }

        private static ExtractionPadInteractable FindExtractionPadWithinZone(Vector3 worldPos)
        {
            ExtractionPadInteractable best = null;
            float bestDistSq = float.MaxValue;
            var pads = ExtractionPadInteractable.AllPads;
            for (int i = 0; i < pads.Count; i++)
            {
                var pad = pads[i];
                if (pad == null || !pad.gameObject.activeInHierarchy) continue;
                if (!pad.IsPlayerWithinZone(worldPos)) continue;
                float dSq = (pad.transform.position - worldPos).sqrMagnitude;
                if (dSq < bestDistSq)
                {
                    bestDistSq = dSq;
                    best = pad;
                }
            }
            return best;
        }

        private void FindBestInteractable(
            Transform cam,
            out LootContainerInteractable bestContainer,
            out WorldItemPickup bestPickup)
        {
            bestContainer = null;
            bestPickup = null;

            float aimRange = _interactDistance + 0.5f;
            float bestDist = float.MaxValue;

            // Pass 1a: Exact center raycast so aiming through gaps between adjacent boxes won't falsely target either box.
            var rayHits = Physics.RaycastAll(cam.position, cam.forward, aimRange, _interactMask, QueryTriggerInteraction.Collide);
            for (int i = 0; i < rayHits.Length; i++)
            {
                var col = rayHits[i].collider;
                if (col == null || col.transform.IsChildOf(transform)) continue;

                var container = col.GetComponentInParent<LootContainerInteractable>();
                var pickup = container == null ? col.GetComponentInParent<WorldItemPickup>() : null;
                if (container == null && pickup == null) continue;
                if (container != null && !container.IsMatchLootEnabled) continue;
                if (pickup != null && pickup.IsCollected) continue;

                Transform targetRoot = container != null ? container.transform : pickup.transform;
                if (!HasLineOfSight(cam.position, rayHits[i].point, targetRoot)) continue;

                if (rayHits[i].distance < bestDist)
                {
                    bestDist = rayHits[i].distance;
                    bestContainer = container;
                    bestPickup = pickup;
                }
            }

            if (bestContainer != null || bestPickup != null)
            {
                return;
            }

            // Pass 1b: Tight forgiveness SphereCastAll (0.10m radius) if the center ray missed slightly.
            var hits = Physics.SphereCastAll(cam.position, 0.10f, cam.forward, aimRange, _interactMask, QueryTriggerInteraction.Collide);
            for (int i = 0; i < hits.Length; i++)
            {
                var col = hits[i].collider;
                if (col == null || col.transform.IsChildOf(transform)) continue;

                var container = col.GetComponentInParent<LootContainerInteractable>();
                var pickup = container == null ? col.GetComponentInParent<WorldItemPickup>() : null;
                if (container == null && pickup == null) continue;
                if (container != null && !container.IsMatchLootEnabled) continue;
                if (pickup != null && pickup.IsCollected) continue;

                Transform targetRoot = container != null ? container.transform : pickup.transform;
                Vector3 samplePoint = hits[i].point != Vector3.zero
                    ? hits[i].point
                    : col.ClosestPoint(cam.position);
                if (!HasLineOfSight(cam.position, samplePoint, targetRoot)) continue;

                float d = hits[i].distance;
                if (d < bestDist)
                {
                    bestDist = d;
                    bestContainer = container;
                    bestPickup = pickup;
                }
            }

            if (bestContainer != null || bestPickup != null)
            {
                return;
            }

            // Pass 2: Close-proximity forward-cone fallback so standing beside low floor boxes or large trash cans works without looking straight down.
            Vector3 bodyCenter = transform.position + Vector3.up * 0.9f;
            var nearby = Physics.OverlapSphere(bodyCenter, _interactDistance + 0.5f, _interactMask, QueryTriggerInteraction.Collide);
            Vector3 flatFwd = Vector3.ProjectOnPlane(cam.forward, Vector3.up);
            bool hasFlatFwd = flatFwd.sqrMagnitude > 0.0001f;
            if (hasFlatFwd) flatFwd.Normalize();

            float bestScore = float.MaxValue;
            for (int i = 0; i < nearby.Length; i++)
            {
                var col = nearby[i];
                if (col == null || col.transform.IsChildOf(transform)) continue;

                var container = col.GetComponentInParent<LootContainerInteractable>();
                var pickup = container == null ? col.GetComponentInParent<WorldItemPickup>() : null;
                if (container != null && !container.CanScavenge) continue;
                if (pickup != null && pickup.IsCollected) continue;
                if (container == null && pickup == null) continue;

                Vector3 closest = col.isTrigger ? col.bounds.center : col.ClosestPoint(cam.position);
                float distToCam = Vector3.Distance(cam.position, closest);
                if (distToCam > _interactDistance + 0.75f) continue;

                Vector3 toTarget = closest - cam.position;
                if (toTarget.sqrMagnitude < 0.0001f) continue;

                float dot3D = Vector3.Dot(cam.forward, toTarget.normalized);
                Vector3 flatToTarget = Vector3.ProjectOnPlane(toTarget, Vector3.up);
                float dotFlat = hasFlatFwd && flatToTarget.sqrMagnitude > 0.0001f
                    ? Vector3.Dot(flatFwd, flatToTarget.normalized)
                    : -1f;

                if (dot3D < 0.35f && dotFlat < 0.50f) continue;

                Transform targetRoot = container != null ? container.transform : pickup.transform;
                Vector3 losPoint = closest + Vector3.up * 0.12f;
                if (!HasLineOfSight(cam.position, losPoint, targetRoot)) continue;

                float score = distToCam - Mathf.Max(dot3D, dotFlat) * 1.2f;
                if (score < bestScore)
                {
                    bestScore = score;
                    bestContainer = container;
                    bestPickup = pickup;
                }
            }
        }

        private bool HasLineOfSight(Vector3 from, Vector3 to, Transform targetRoot)
        {
            Vector3 dir = to - from;
            float dist = dir.magnitude;
            if (dist <= 0.05f) return true;

            var blockers = Physics.RaycastAll(from, dir / dist, dist, _interactMask, QueryTriggerInteraction.Ignore);
            for (int i = 0; i < blockers.Length; i++)
            {
                var c = blockers[i].collider;
                if (c == null) continue;
                if (c.transform.IsChildOf(transform)) continue;
                if (targetRoot != null && c.transform.IsChildOf(targetRoot)) continue;
                // Ignore small edge-grazing right next to target surface (< 0.15m from target point)
                if (blockers[i].distance >= dist - 0.15f) continue;
                return false;
            }
            return true;
        }

        private void ClearInteractionPrompt()
        {
            _focusedContainer = null;
            _focusedPickup = null;
            _focusedExtractionPad = null;
            ScorchedHUDController.Instance?.UpdateInteractionPrompt(string.Empty, 0f, false);
        }
    }
}

