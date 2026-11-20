using System.Collections.Generic;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;
using Scorched.Combat;
using Scorched.Inventory;

namespace Scorched.UI
{
    /// <summary>
    /// Faction Extraction Terminal UI opened when pressing E inside an Extraction Pad trigger zone.
    /// Pairs side-by-side (Right Panel, +270px) with the 6x5 Cabal Inventory Grid (Left Panel, -265px)
    /// so players can right-click or drag-and-drop Food, Water, Bandages, and 7.62 Ammo into a 3x3
    /// deposit matrix and click [ DELIVER RESOURCES TO FACTION ] for server-validated delivery.
    /// </summary>
    [DisallowMultipleComponent]
    public class ExtractionUIController : MonoBehaviour
    {
        public static ExtractionUIController Instance { get; private set; }

        public const int DepositColumns = 3;
        public const int DepositRows = 3;
        public const int MaxDepositSlots = DepositColumns * DepositRows; // 9 deposit slots

        private Canvas _canvas;
        private Font _font;
        private Sprite _frameSprite;
        private Sprite _cellSprite;

        private GameObject _rootPanel;
        private RectTransform _panelRect;
        private RectTransform _depositMatrixRect;
        private Outline _depositZoneOutline;

        private Text _padBadgeText;
        private Text _slotUsageText;
        private Text _breakdownText;
        private Text _totalValueText;
        private Button _deliverButton;
        private Text _deliverButtonLabel;

        private readonly Image[] _slotBgImages = new Image[MaxDepositSlots];
        private readonly Image[] _slotIconImages = new Image[MaxDepositSlots];
        private readonly Image[] _slotGradeBars = new Image[MaxDepositSlots];
        private readonly Text[] _slotCountTexts = new Text[MaxDepositSlots];
        private readonly Text[] _slotValueTexts = new Text[MaxDepositSlots];

        private readonly List<InventoryItemInstance> _queuedItems = new List<InventoryItemInstance>(MaxDepositSlots);
        private ExtractionPadInteractable _activePad;
        private PlayerInventoryController _boundInventory;
        private Unity.Netcode.NetworkObject _boundLocalPlayer;
        private bool _isVisible;

        public bool IsVisible => _isVisible;
        public ExtractionPadInteractable ActivePad => _activePad;
        public int QueuedCount => _queuedItems.Count;
        public bool HasQueuedItems => _queuedItems.Count > 0;
        public IReadOnlyList<InventoryItemInstance> QueuedItems => _queuedItems;

        private void Awake()
        {
            if (Instance != null && Instance != this)
            {
                Destroy(this);
                return;
            }
            Instance = this;
        }

        private void OnDestroy()
        {
            if (Instance == this) Instance = null;
            ReturnAllQueuedItemsToBackpack();
            UnbindInventory();
        }

        private void Update()
        {
            if (_boundLocalPlayer == null || _boundInventory == null)
            {
                var netObj = Unity.Netcode.NetworkManager.Singleton?.LocalClient?.PlayerObject;
                if (netObj != null)
                {
                    BindToLocalPlayer(netObj);
                }
                else if (PlayerInventoryController.LocalInstance != null && _boundInventory != PlayerInventoryController.LocalInstance)
                {
                    BindInventory(PlayerInventoryController.LocalInstance);
                }
            }

            if (_isVisible)
            {
                if (Cursor.lockState != CursorLockMode.None || !Cursor.visible)
                {
                    Cursor.lockState = CursorLockMode.None;
                    Cursor.visible = true;
                }
            }
        }

        public void BindToLocalPlayer(Unity.Netcode.NetworkObject playerObject)
        {
            if (playerObject == null) return;
            _boundLocalPlayer = playerObject;
            var inv = playerObject.GetComponent<PlayerInventoryController>();
            if (inv != null && inv != _boundInventory)
            {
                BindInventory(inv);
                if (_isVisible) RefreshAll();
            }
        }

        private void BindInventory(PlayerInventoryController inv)
        {
            if (_boundInventory == inv) return;
            UnbindInventory();
            _boundInventory = inv;
            if (_boundInventory != null)
            {
                _boundInventory.OnInventoryChanged += HandleInventoryChanged;
            }
        }

        public void Initialize(Canvas canvas, Font font, Sprite frameSprite, Sprite cellSprite)
        {
            _canvas = canvas;
            _font = font;
            _frameSprite = frameSprite;
            _cellSprite = cellSprite;
            BuildUI();
            SetTerminalPad(null);
        }

        public void SetTerminalPad(ExtractionPadInteractable pad)
        {
            if (pad == null && _queuedItems.Count > 0)
            {
                ReturnAllQueuedItemsToBackpack();
            }

            _activePad = pad;
            _isVisible = pad != null;

            if (_rootPanel != null)
            {
                _rootPanel.SetActive(_isVisible);
            }

            if (_isVisible)
            {
                Scorched.Audio.ScorchedAudioManager.Instance?.PlayExtractionTerminalOpenSFX();
                EnsureEventSystemExists();
                Cursor.lockState = CursorLockMode.None;
                Cursor.visible = true;

                var localInv = PlayerInventoryController.LocalInstance
                            ?? Unity.Netcode.NetworkManager.Singleton?.LocalClient?.PlayerObject?.GetComponent<PlayerInventoryController>();
                if (localInv != null)
                {
                    BindInventory(localInv);
                }
                RefreshAll();
            }
        }

        public void ReturnAllQueuedItemsToBackpack()
        {
            if (_queuedItems.Count == 0) return;
            var itemsToReturn = new List<InventoryItemInstance>(_queuedItems);
            _queuedItems.Clear();

            var targetInv = _boundInventory ?? PlayerInventoryController.LocalInstance;
            if (targetInv != null)
            {
                for (int i = 0; i < itemsToReturn.Count; i++)
                {
                    if (itemsToReturn[i] != null)
                    {
                        targetInv.RestoreFromExtractionDeposit(itemsToReturn[i]);
                    }
                }
            }
            ScorchedInventoryUI.Instance?.RefreshAll();
            RefreshAll();
        }

        private void UnbindInventory()
        {
            if (_boundInventory != null)
            {
                _boundInventory.OnInventoryChanged -= HandleInventoryChanged;
                _boundInventory = null;
            }
        }

        private void HandleInventoryChanged()
        {
            if (_isVisible)
            {
                RefreshAll();
            }
        }

        public bool IsQueued(string instanceGuid)
        {
            if (string.IsNullOrEmpty(instanceGuid)) return false;
            for (int i = 0; i < _queuedItems.Count; i++)
            {
                if (_queuedItems[i] != null && _queuedItems[i].InstanceGuid == instanceGuid) return true;
            }
            return false;
        }

        public bool IsScreenPointOverDepositZone(Vector2 screenPos)
        {
            if (!_isVisible || _panelRect == null || !_rootPanel.activeInHierarchy) return false;
            Camera cam = _canvas != null && _canvas.renderMode != RenderMode.ScreenSpaceOverlay ? _canvas.worldCamera : null;
            return RectTransformUtility.RectangleContainsScreenPoint(_panelRect, screenPos, cam);
        }

        public bool TryQueueItem(InventoryItemInstance inst)
        {
            if (!_isVisible || inst == null) return false;
            if (_boundInventory == null)
            {
                _boundInventory = PlayerInventoryController.LocalInstance
                               ?? Unity.Netcode.NetworkManager.Singleton?.LocalClient?.PlayerObject?.GetComponent<PlayerInventoryController>();
            }
            if (_boundInventory == null) return false;

            if (IsQueued(inst.InstanceGuid))
            {
                _boundInventory.RaiseNotice("ITEM ALREADY QUEUED IN EXTRACTION TERMINAL");
                return false;
            }

            if (!FactionManager.IsDeliverableExtractionResource(inst.Id) ||
                !FactionManager.TryEvaluateResourceValue(inst.Id, inst.StackCount, out _, out _))
            {
                string msg = (ScorchedItemCatalog.IsAK47Part(inst.Id) || ScorchedItemCatalog.IsAttachment(inst.Id))
                    ? "GUN PARTS & ATTACHMENTS CANNOT BE EXTRACTED!"
                    : "ONLY FOOD, WATER, BANDAGES & 7.62 AMMO CAN BE DELIVERED";
                _boundInventory.RaiseNotice(msg);
                return false;
            }

            if (_queuedItems.Count >= MaxDepositSlots)
            {
                _boundInventory.RaiseNotice("EXTRACTION MATRIX FULL (9/9) - DELIVER FIRST");
                return false;
            }

            var stagedCopy = new InventoryItemInstance
            {
                InstanceGuid = inst.InstanceGuid,
                Id = inst.Id,
                StackCount = inst.StackCount,
                GridX = inst.GridX,
                GridY = inst.GridY
            };

            // Atomic move: remove immediately from Field Backpack at the exact same moment it enters Deposit Matrix
            _boundInventory.StageRemoveForExtractionDeposit(inst);
            _queuedItems.Add(stagedCopy);

            ScorchedInventoryUI.Instance?.RefreshAll();
            RefreshAll();
            return true;
        }

        public void UnqueueSlot(int slotIndex)
        {
            if (slotIndex < 0 || slotIndex >= _queuedItems.Count) return;
            var itemToRestore = _queuedItems[slotIndex];
            _queuedItems.RemoveAt(slotIndex);

            var targetInv = _boundInventory ?? PlayerInventoryController.LocalInstance;
            if (targetInv != null && itemToRestore != null)
            {
                targetInv.RestoreFromExtractionDeposit(itemToRestore);
            }

            ScorchedInventoryUI.Instance?.RefreshAll();
            RefreshAll();
        }

        public void DeliverQueuedResources()
        {
            if (!_isVisible || _activePad == null || _boundInventory == null) return;
            if (_queuedItems.Count == 0)
            {
                _boundInventory.RaiseNotice("DEPOSIT MATRIX EMPTY - R-CLICK OR DRAG ITEMS HERE");
                return;
            }

            var itemsToDeliver = new List<InventoryItemInstance>(_queuedItems);
            _queuedItems.Clear();
            RefreshAll();
            ScorchedInventoryUI.Instance?.RefreshAll();
            _activePad.RequestDeliverResources(_boundInventory, itemsToDeliver);
        }

        /// <summary>
        /// Automatically delivers any currently staged items plus all eligible extraction supplies
        /// from the player's backpack (Food, Water, Bandages, Ammo), skipping Gun Parts, Weapons,
        /// and Attachments so weapon upgrades remain untouched in inventory.
        /// </summary>
        public bool DeliverAllFromInventory()
        {
            if (!_isVisible || _activePad == null || _boundInventory == null) return false;
            if (!_activePad.IsOpen)
            {
                _boundInventory.RaiseNotice("EXTRACTION PAD NOT OPEN");
                return false;
            }

            var gridItems = _boundInventory.Grid.Items;
            var combined = new List<InventoryItemInstance>(_queuedItems.Count + gridItems.Count);
            var seenGuids = new HashSet<string>();

            for (int i = 0; i < _queuedItems.Count; i++)
            {
                var q = _queuedItems[i];
                if (q == null || q.Id == ItemId.None || q.StackCount <= 0) continue;
                if (FactionManager.IsDeliverableExtractionResource(q.Id) &&
                    FactionManager.TryEvaluateResourceValue(q.Id, q.StackCount, out _, out _))
                {
                    combined.Add(q);
                    if (!string.IsNullOrEmpty(q.InstanceGuid)) seenGuids.Add(q.InstanceGuid);
                }
            }

            for (int i = 0; i < gridItems.Count; i++)
            {
                var inst = gridItems[i];
                if (inst == null || inst.Id == ItemId.None || inst.StackCount <= 0) continue;
                if (!string.IsNullOrEmpty(inst.InstanceGuid) && !seenGuids.Add(inst.InstanceGuid)) continue;

                // Exclude Gun Parts, Weapons, and Attachments via FactionManager whitelist
                if (!FactionManager.IsDeliverableExtractionResource(inst.Id)) continue;
                if (!FactionManager.TryEvaluateResourceValue(inst.Id, inst.StackCount, out _, out _)) continue;

                combined.Add(inst);
            }

            if (combined.Count == 0)
            {
                _boundInventory.RaiseNotice("NO DELIVERABLE SUPPLIES (GUN PARTS & ATTACHMENTS KEPT)");
                return false;
            }

            _queuedItems.Clear();
            RefreshAll();
            ScorchedInventoryUI.Instance?.RefreshAll();
            _activePad.RequestDeliverResources(_boundInventory, combined);
            return true;
        }

        private void BuildUI()
        {
            if (_rootPanel != null) Destroy(_rootPanel);

            // Right Panel (430x560) placed side-by-side with Left Backpack (-265) at +245
            _rootPanel = new GameObject("ExtractionTerminalPanel", typeof(RectTransform), typeof(Image), typeof(RectMask2D));
            _rootPanel.transform.SetParent(transform, false);
            _panelRect = _rootPanel.GetComponent<RectTransform>();
            _panelRect.anchorMin = new Vector2(0.5f, 0.5f);
            _panelRect.anchorMax = new Vector2(0.5f, 0.5f);
            _panelRect.pivot = new Vector2(0.5f, 0.5f);
            _panelRect.anchoredPosition = new Vector2(245f, 0f);
            _panelRect.sizeDelta = new Vector2(430f, 560f);

            var bg = _rootPanel.GetComponent<Image>();
            bg.sprite = _frameSprite;
            bg.type = _frameSprite != null && _frameSprite.border.sqrMagnitude > 0f ? Image.Type.Sliced : Image.Type.Simple;
            bg.color = new Color(0.08f, 0.09f, 0.11f, 0.96f);

            CreateLabel("HeaderTitle", _rootPanel.transform, "FACTION EXTRACTION TERMINAL", 15, FontStyle.Bold, TextAnchor.MiddleLeft,
                new Color(0.28f, 0.90f, 0.76f, 1f), new Vector2(22f, -18f), new Vector2(290f, 26f), new Vector2(0f, 1f), new Vector2(0f, 1f));

            _padBadgeText = CreateLabel("PadIdBadge", _rootPanel.transform, "PAD-ALPHA", 10, FontStyle.Bold, TextAnchor.MiddleRight,
                new Color(0.96f, 0.65f, 0.14f, 1f), new Vector2(-56f, -18f), new Vector2(110f, 24f), new Vector2(1f, 1f), new Vector2(1f, 1f));

            // Close [X] Button
            var closeGo = new GameObject("CloseButton", typeof(RectTransform), typeof(Image), typeof(Button));
            closeGo.transform.SetParent(_rootPanel.transform, false);
            var closeRect = closeGo.GetComponent<RectTransform>();
            closeRect.anchorMin = new Vector2(1f, 1f);
            closeRect.anchorMax = new Vector2(1f, 1f);
            closeRect.pivot = new Vector2(1f, 1f);
            closeRect.anchoredPosition = new Vector2(-18f, -18f);
            closeRect.sizeDelta = new Vector2(26f, 26f);
            closeGo.GetComponent<Image>().color = new Color(0.24f, 0.14f, 0.14f, 0.94f);
            closeGo.GetComponent<Button>().onClick.AddListener(PlayerScavengeInteractor.CloseActiveExtractionTerminal);
            CreateLabel("X", closeGo.transform, "X", 11, FontStyle.Bold, TextAnchor.MiddleCenter,
                Color.white, Vector2.zero, new Vector2(26f, 26f), new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f));

            // Subtitle strip
            var subStrip = new GameObject("SubHeaderStrip", typeof(RectTransform), typeof(Image));
            subStrip.transform.SetParent(_rootPanel.transform, false);
            var subRect = subStrip.GetComponent<RectTransform>();
            subRect.anchorMin = new Vector2(0.5f, 1f);
            subRect.anchorMax = new Vector2(0.5f, 1f);
            subRect.pivot = new Vector2(0.5f, 1f);
            subRect.anchoredPosition = new Vector2(0f, -52f);
            subRect.sizeDelta = new Vector2(386f, 34f);
            subStrip.GetComponent<Image>().color = new Color(0.11f, 0.13f, 0.16f, 0.95f);

            CreateLabel("DropPrompt", subStrip.transform, "DEPOSIT MATRIX  |  DRAG OR R-CLICK BACKPACK ITEMS", 10, FontStyle.Bold, TextAnchor.MiddleLeft,
                new Color(0.84f, 0.87f, 0.92f, 1f), new Vector2(12f, 0f), new Vector2(300f, 34f), new Vector2(0f, 0.5f), new Vector2(0f, 0.5f));

            _slotUsageText = CreateLabel("SlotUsage", subStrip.transform, "0/9", 11, FontStyle.Bold, TextAnchor.MiddleRight,
                new Color(0.28f, 0.90f, 0.76f, 1f), new Vector2(-12f, 0f), new Vector2(60f, 34f), new Vector2(1f, 0.5f), new Vector2(1f, 0.5f));

            // 3x3 Deposit Matrix Container
            const float cellSize = 98f;
            const float cellGap = 8f;
            float matrixW = DepositColumns * cellSize + (DepositColumns - 1) * cellGap;
            float matrixH = DepositRows * cellSize + (DepositRows - 1) * cellGap;

            var matrixGo = new GameObject("DepositMatrix", typeof(RectTransform), typeof(Image), typeof(Outline));
            matrixGo.transform.SetParent(_rootPanel.transform, false);
            _depositMatrixRect = matrixGo.GetComponent<RectTransform>();
            _depositMatrixRect.anchorMin = new Vector2(0.5f, 1f);
            _depositMatrixRect.anchorMax = new Vector2(0.5f, 1f);
            _depositMatrixRect.pivot = new Vector2(0.5f, 1f);
            _depositMatrixRect.anchoredPosition = new Vector2(0f, -98f);
            _depositMatrixRect.sizeDelta = new Vector2(matrixW + 20f, matrixH + 20f);
            matrixGo.GetComponent<Image>().color = new Color(0.05f, 0.06f, 0.08f, 0.88f);

            _depositZoneOutline = matrixGo.GetComponent<Outline>();
            _depositZoneOutline.effectColor = new Color(0.28f, 0.90f, 0.76f, 0.35f);
            _depositZoneOutline.effectDistance = new Vector2(1f, -1f);

            for (int r = 0; r < DepositRows; r++)
            {
                for (int c = 0; c < DepositColumns; c++)
                {
                    int idx = r * DepositColumns + c;
                    float px = 10f + c * (cellSize + cellGap);
                    float py = -(10f + r * (cellSize + cellGap));

                    var slotGo = new GameObject($"DepositSlot_{idx}", typeof(RectTransform), typeof(Image), typeof(Outline));
                    slotGo.transform.SetParent(_depositMatrixRect, false);
                    var sr = slotGo.GetComponent<RectTransform>();
                    sr.anchorMin = new Vector2(0f, 1f);
                    sr.anchorMax = new Vector2(0f, 1f);
                    sr.pivot = new Vector2(0f, 1f);
                    sr.anchoredPosition = new Vector2(px, py);
                    sr.sizeDelta = new Vector2(cellSize, cellSize);

                    var sBg = slotGo.GetComponent<Image>();
                    sBg.sprite = _cellSprite;
                    sBg.type = _cellSprite != null && _cellSprite.border.sqrMagnitude > 0f ? Image.Type.Sliced : Image.Type.Simple;
                    sBg.color = new Color(0.14f, 0.16f, 0.20f, 0.92f);
                    _slotBgImages[idx] = sBg;

                    var sOutline = slotGo.GetComponent<Outline>();
                    sOutline.effectColor = new Color(0.24f, 0.28f, 0.34f, 0.75f);
                    sOutline.effectDistance = new Vector2(1f, -1f);

                    var handler = slotGo.AddComponent<ExtractionSlotClickHandler>();
                    handler.Bind(this, idx);

                    // Top grade accent stripe
                    var gradeGo = new GameObject("GradeStripe", typeof(RectTransform), typeof(Image));
                    gradeGo.transform.SetParent(slotGo.transform, false);
                    var gr = gradeGo.GetComponent<RectTransform>();
                    gr.anchorMin = new Vector2(0f, 1f);
                    gr.anchorMax = new Vector2(1f, 1f);
                    gr.pivot = new Vector2(0.5f, 1f);
                    gr.anchoredPosition = Vector2.zero;
                    gr.sizeDelta = new Vector2(0f, 3f);
                    var gImg = gradeGo.GetComponent<Image>();
                    gImg.color = Color.clear;
                    gImg.raycastTarget = false;
                    _slotGradeBars[idx] = gImg;

                    // Item icon
                    var iconGo = new GameObject("Icon", typeof(RectTransform), typeof(Image));
                    iconGo.transform.SetParent(slotGo.transform, false);
                    var ir = iconGo.GetComponent<RectTransform>();
                    ir.anchorMin = new Vector2(0.5f, 0.5f);
                    ir.anchorMax = new Vector2(0.5f, 0.5f);
                    ir.pivot = new Vector2(0.5f, 0.5f);
                    ir.anchoredPosition = new Vector2(0f, 4f);
                    ir.sizeDelta = new Vector2(62f, 62f);
                    var iconImg = iconGo.GetComponent<Image>();
                    iconImg.preserveAspect = true;
                    iconImg.enabled = false;
                    iconImg.raycastTarget = false;
                    _slotIconImages[idx] = iconImg;

                    // Points value bottom-left
                    _slotValueTexts[idx] = CreateLabel("Points", slotGo.transform, "", 10, FontStyle.Bold, TextAnchor.LowerLeft,
                        new Color(0.28f, 0.90f, 0.76f, 1f), new Vector2(6f, 4f), new Vector2(64f, 18f), new Vector2(0f, 0f), new Vector2(0f, 0f));

                    // Stack count bottom-right
                    _slotCountTexts[idx] = CreateLabel("Count", slotGo.transform, "", 11, FontStyle.Bold, TextAnchor.LowerRight,
                        Color.white, new Vector2(-6f, 4f), new Vector2(46f, 18f), new Vector2(1f, 0f), new Vector2(1f, 0f));
                }
            }

            // Summary telemetry box
            var summaryGo = new GameObject("SummaryBand", typeof(RectTransform), typeof(Image));
            summaryGo.transform.SetParent(_rootPanel.transform, false);
            var sumRect = summaryGo.GetComponent<RectTransform>();
            sumRect.anchorMin = new Vector2(0.5f, 0f);
            sumRect.anchorMax = new Vector2(0.5f, 0f);
            sumRect.pivot = new Vector2(0.5f, 0f);
            sumRect.anchoredPosition = new Vector2(0f, 88f);
            sumRect.sizeDelta = new Vector2(386f, 46f);
            summaryGo.GetComponent<Image>().color = new Color(0.11f, 0.13f, 0.16f, 0.95f);

            _breakdownText = CreateLabel("Breakdown", summaryGo.transform, "FOOD 0  |  WATER 0  |  BANDAGE 0  |  AMMO 0", 10, FontStyle.Bold, TextAnchor.UpperLeft,
                new Color(0.76f, 0.80f, 0.86f, 1f), new Vector2(12f, -6f), new Vector2(360f, 18f), new Vector2(0f, 1f), new Vector2(0f, 1f));

            _totalValueText = CreateLabel("TotalValue", summaryGo.transform, "TOTAL EXTRACTION CREDIT: +0.0 PTS", 12, FontStyle.Bold, TextAnchor.LowerLeft,
                new Color(0.96f, 0.65f, 0.14f, 1f), new Vector2(12f, 6f), new Vector2(360f, 20f), new Vector2(0f, 0f), new Vector2(0f, 0f));

            // Deliver Button
            var btnGo = new GameObject("DeliverResourcesButton", typeof(RectTransform), typeof(Image), typeof(Button), typeof(Outline));
            btnGo.transform.SetParent(_rootPanel.transform, false);
            var btnRect = btnGo.GetComponent<RectTransform>();
            btnRect.anchorMin = new Vector2(0.5f, 0f);
            btnRect.anchorMax = new Vector2(0.5f, 0f);
            btnRect.pivot = new Vector2(0.5f, 0f);
            btnRect.anchoredPosition = new Vector2(0f, 36f);
            btnRect.sizeDelta = new Vector2(386f, 42f);
            btnGo.GetComponent<Image>().color = new Color(0.12f, 0.48f, 0.36f, 0.96f);

            var btnOutline = btnGo.GetComponent<Outline>();
            btnOutline.effectColor = new Color(0.28f, 0.90f, 0.76f, 0.85f);
            btnOutline.effectDistance = new Vector2(1f, -1f);

            _deliverButton = btnGo.GetComponent<Button>();
            var cols = _deliverButton.colors;
            cols.normalColor = Color.white;
            cols.highlightedColor = new Color(1.15f, 1.15f, 1.15f, 1f);
            cols.pressedColor = new Color(0.85f, 0.85f, 0.85f, 1f);
            cols.disabledColor = new Color(0.45f, 0.45f, 0.45f, 0.65f);
            _deliverButton.colors = cols;
            _deliverButton.onClick.AddListener(DeliverQueuedResources);

            _deliverButtonLabel = CreateLabel("DeliverLabel", btnGo.transform, "[E] DELIVER RESOURCES TO FACTION", 13, FontStyle.Bold, TextAnchor.MiddleCenter,
                Color.white, Vector2.zero, new Vector2(370f, 36f), new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f));

            CreateLabel("FooterHint", _rootPanel.transform, "[G] DELIVER ALL (NO PARTS/ATT.)  |  R-CLICK: RETURN  |  ESC: CLOSE", 9, FontStyle.Bold, TextAnchor.MiddleCenter,
                new Color(0.62f, 0.66f, 0.72f, 1f), new Vector2(0f, 12f), new Vector2(390f, 16f), new Vector2(0.5f, 0f), new Vector2(0.5f, 0f));
        }

        public void RefreshAll()
        {
            if (_padBadgeText != null)
            {
                _padBadgeText.text = _activePad != null ? $"{_activePad.PadId.ToUpperInvariant()} // ONLINE" : "OFFLINE";
            }
            if (_slotUsageText != null)
            {
                _slotUsageText.text = $"{_queuedItems.Count}/{MaxDepositSlots}";
            }

            float fPts = 0f, wPts = 0f, bPts = 0f, aPts = 0f;

            for (int i = 0; i < MaxDepositSlots; i++)
            {
                InventoryItemInstance inst = i < _queuedItems.Count ? _queuedItems[i] : null;

                if (inst == null)
                {
                    _slotIconImages[i].enabled = false;
                    _slotGradeBars[i].color = Color.clear;
                    _slotCountTexts[i].text = string.Empty;
                    _slotValueTexts[i].text = string.Empty;
                    _slotBgImages[i].color = new Color(0.13f, 0.15f, 0.19f, 0.85f);
                    continue;
                }

                var def = ScorchedItemCatalog.Instance != null ? ScorchedItemCatalog.Instance.GetDefinition(inst.Id) : null;
                _slotIconImages[i].sprite = def != null ? def.Icon : null;
                _slotIconImages[i].enabled = _slotIconImages[i].sprite != null;
                _slotGradeBars[i].color = GetItemAccentColor(def, inst.Id);
                _slotCountTexts[i].text = inst.StackCount > 1 ? $"x{inst.StackCount}" : string.Empty;
                _slotBgImages[i].color = new Color(0.16f, 0.21f, 0.24f, 0.96f);

                if (FactionManager.TryEvaluateResourceValue(inst.Id, inst.StackCount, out var cat, out float pts))
                {
                    _slotValueTexts[i].text = $"+{pts:0.0}";
                    switch (cat)
                    {
                        case FactionResourceCategory.Food: fPts += pts; break;
                        case FactionResourceCategory.Water: wPts += pts; break;
                        case FactionResourceCategory.Bandage: bPts += pts; break;
                        case FactionResourceCategory.Ammo: aPts += pts; break;
                    }
                }
                else
                {
                    _slotValueTexts[i].text = "0.0";
                }
            }

            float totalPts = fPts + wPts + bPts + aPts;
            if (_breakdownText != null)
            {
                _breakdownText.text = $"FOOD +{fPts:0.0}  |  WATER +{wPts:0.0}  |  BANDAGE +{bPts:0.0}  |  AMMO +{aPts:0.0}";
            }
            if (_totalValueText != null)
            {
                _totalValueText.text = $"TOTAL EXTRACTION CREDIT: +{totalPts:0.0} PTS";
            }
            if (_deliverButton != null)
            {
                _deliverButton.interactable = _queuedItems.Count > 0;
            }
        }

        private static Color GetItemAccentColor(ItemDefinition def, ItemId id)
        {
            if (id == ItemId.Ammo_762 || (def != null && def.Category == ItemCategory.Ammo))
            {
                return new Color(0.91f, 0.77f, 0.28f, 1f);
            }
            ItemGrade g = def != null ? def.Grade : ItemGrade.Poor;
            return g switch
            {
                ItemGrade.Great => new Color(1.00f, 0.84f, 0.04f, 1f),
                ItemGrade.Good => new Color(0.20f, 0.84f, 0.29f, 1f),
                _ => new Color(0.62f, 0.65f, 0.70f, 1f)
            };
        }

        private Text CreateLabel(string name, Transform parent, string content, int size, FontStyle style, TextAnchor align, Color col,
            Vector2 pos, Vector2 sizeDelta, Vector2 anchorMin, Vector2 anchorMax)
        {
            var go = new GameObject(name, typeof(RectTransform), typeof(Text));
            go.transform.SetParent(parent, false);
            var rect = go.GetComponent<RectTransform>();
            rect.anchorMin = anchorMin;
            rect.anchorMax = anchorMax;
            rect.pivot = anchorMin;
            rect.anchoredPosition = pos;
            rect.sizeDelta = sizeDelta;
            var txt = go.GetComponent<Text>();
            txt.font = _font;
            txt.text = content;
            txt.fontSize = size;
            txt.fontStyle = style;
            txt.alignment = align;
            txt.color = col;
            txt.raycastTarget = false;
            return txt;
        }

        private static void EnsureEventSystemExists()
        {
            if (EventSystem.current != null) return;
            var es = new GameObject("EventSystem", typeof(EventSystem), typeof(UnityEngine.InputSystem.UI.InputSystemUIInputModule));
            DontDestroyOnLoad(es);
        }

        private sealed class ExtractionSlotClickHandler : MonoBehaviour, IPointerClickHandler
        {
            private ExtractionUIController _owner;
            private int _slotIndex;

            public void Bind(ExtractionUIController owner, int slotIndex)
            {
                _owner = owner;
                _slotIndex = slotIndex;
            }

            public void OnPointerClick(PointerEventData eventData)
            {
                if (_owner == null) return;
                if (eventData.button == PointerEventData.InputButton.Right)
                {
                    _owner.UnqueueSlot(_slotIndex);
                }
            }
        }
    }
}

