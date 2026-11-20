using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem;
using UnityEngine.UI;
using Scorched.Backend;
using Scorched.Settings;

namespace Scorched.UI
{
    /// <summary>
    /// Modern AAA tabbed tactical settings screen (Mouse/Display, Keyboard Rebinds, Video Basics/Performance, Sound)
    /// featuring stepped selectors with indicator pips, sliders, live description panel, and Apply/Discard/Reset actions.
    /// </summary>
    public class ScorchedSettingsUIBuilder : MonoBehaviour
    {
        public enum SettingsTab
        {
            MouseDisplay = 0,
            Keyboard = 1,
            Video = 2,
            Sound = 3
        }

        private static readonly Color ColPanelBg = new Color(0.05f, 0.06f, 0.075f, 0.96f);
        private static readonly Color ColCardBg = new Color(0.08f, 0.095f, 0.115f, 0.90f);
        private static readonly Color ColControlBg = new Color(0.11f, 0.13f, 0.155f, 0.95f);
        private static readonly Color ColDivider = new Color(1f, 1f, 1f, 0.08f);
        private static readonly Color ColTeal = new Color(0.22f, 0.92f, 0.80f, 1f);
        private static readonly Color ColAmber = new Color(0.95f, 0.70f, 0.22f, 1f);
        private static readonly Color ColMuted = new Color(0.60f, 0.65f, 0.72f, 1f);
        private static readonly Color ColBright = new Color(0.94f, 0.96f, 0.98f, 1f);

        private Font _font;
        private Action _onCloseRequested;
        private Action _onLogoutOrAccountRequested;

        private ScorchedSettingsData _pending;
        private ScorchedSettingsData _applied;
        private SettingsTab _activeTab = SettingsTab.Video;
        private int _videoSubTab = 1; // 0 = Basics, 1 = Performance

        private Transform _contentListParent;
        private ScrollRect _scrollRect;
        private RectTransform _scrollRt;

        // Tab UI refs
        private readonly Button[] _tabButtons = new Button[4];
        private readonly Text[] _tabLabels = new Text[4];
        private readonly Image[] _tabUnderlines = new Image[4];

        // Sub-tab refs (Video)
        private GameObject _videoSubTabBar;
        private Button _subBasicsBtn;
        private Button _subPerfBtn;
        private Image _subBasicsBg;
        private Image _subPerfBg;

        // Right panel refs
        private Text _detailTitleText;
        private Text _detailBodyText;
        private Text _detailValueText;
        private Text _accountStatusText;
        private Button _accountBtn;
        private Text _accountBtnText;
        private Button _applyBtn;
        private Image _applyBtnBg;
        private Text _applyBtnText;
        private Button _discardBtn;
        private Text _pendingBannerText;

        // Keybind listening state
        private bool _isListeningForKey;
        private ScorchedKeyAction _listeningAction;
        private Text _listeningButtonText;
        private Image _listeningButtonBg;

        public bool IsListeningForKey => _isListeningForKey;
        public SettingsTab ActiveTab => _activeTab;

        public static GameObject CreateSettingsPanel(
            Transform parent,
            Font font,
            Action onCloseRequested,
            Action onLogoutOrAccountRequested,
            out ScorchedSettingsUIBuilder controller)
        {
            var panelGo = new GameObject("Screen_Settings", typeof(RectTransform), typeof(Image), typeof(RectMask2D));
            panelGo.transform.SetParent(parent, false);

            var rt = panelGo.GetComponent<RectTransform>();
            rt.anchorMin = new Vector2(0.5f, 0.5f);
            rt.anchorMax = new Vector2(0.5f, 0.5f);
            rt.pivot = new Vector2(0.5f, 0.5f);
            rt.anchoredPosition = new Vector2(0f, -14f);
            rt.sizeDelta = new Vector2(1020f, 640f);

            var bg = panelGo.GetComponent<Image>();
            ScorchedProgressionUIManager.ApplySkinnedSprite(bg, "ui_panel_glass_charcoal", Color.white);
            bg.color = new Color(0.92f, 0.94f, 0.96f, 0.98f);

            controller = panelGo.AddComponent<ScorchedSettingsUIBuilder>();
            controller.Initialize(font, onCloseRequested, onLogoutOrAccountRequested);
            return panelGo;
        }

        private void Initialize(Font font, Action onCloseRequested, Action onLogoutOrAccountRequested)
        {
            _font = font != null ? font : Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
            _onCloseRequested = onCloseRequested;
            _onLogoutOrAccountRequested = onLogoutOrAccountRequested;

            _applied = ScorchedSettingsManager.Current.Clone();
            _pending = _applied.Clone();

            BuildLayout();
            SelectTab(SettingsTab.MouseDisplay);
        }

        private void OnEnable()
        {
            _applied = ScorchedSettingsManager.Current.Clone();
            _pending = _applied.Clone();
            _isListeningForKey = false;
            RefreshAccountDisplay();
            RebuildCurrentTabRows();
            UpdateDirtyStateUI();
        }

        private void Update()
        {
            var kb = Keyboard.current;
            if (kb == null) return;

            if (_isListeningForKey)
            {
                if (kb.escapeKey.wasPressedThisFrame)
                {
                    CancelKeyListen();
                    return;
                }

                foreach (Key k in Enum.GetValues(typeof(Key)))
                {
                    if (!ScorchedSettingsManager.IsBindableKey(k)) continue;
                    var ctrl = kb[k];
                    if (ctrl != null && ctrl.wasPressedThisFrame)
                    {
                        ScorchedSettingsManager.TryBindKeyInSnapshot(ref _pending, _listeningAction, k);
                        _isListeningForKey = false;
                        RebuildCurrentTabRows();
                        UpdateDirtyStateUI();
                        SetDescription(_listeningAction.ToString().ToUpperInvariant(),
                            $"Bound to [{ScorchedSettingsManager.FormatKeyLabel(k)}]. Click Apply Changes to save.",
                            ScorchedSettingsManager.FormatKeyLabel(k));
                        return;
                    }
                }
                return;
            }

            if (kb.qKey.wasPressedThisFrame)
            {
                int prev = (((int)_activeTab - 1) + 4) % 4;
                SelectTab((SettingsTab)prev);
            }
            else if (kb.eKey.wasPressedThisFrame)
            {
                int next = ((int)_activeTab + 1) % 4;
                SelectTab((SettingsTab)next);
            }
            else if (kb.fKey.wasPressedThisFrame && HasPendingChanges())
            {
                ApplyPendingChanges();
            }
            else if (kb.xKey.wasPressedThisFrame && HasPendingChanges())
            {
                DiscardPendingChanges();
            }
            else if (kb.rKey.wasPressedThisFrame)
            {
                ResetCurrentTabToDefaults();
            }
        }

        public void SelectTab(SettingsTab tab)
        {
            _isListeningForKey = false;
            _activeTab = tab;

            for (int i = 0; i < 4; i++)
            {
                bool active = (int)tab == i;
                if (_tabLabels[i] != null)
                    _tabLabels[i].color = active ? ColTeal : ColMuted;
                if (_tabUnderlines[i] != null)
                    _tabUnderlines[i].gameObject.SetActive(active);
            }

            if (_videoSubTabBar != null)
            {
                _videoSubTabBar.SetActive(tab == SettingsTab.Video);
            }
            if (_scrollRt != null)
            {
                _scrollRt.offsetMax = new Vector2(672f, tab == SettingsTab.Video ? -104f : -66f);
            }

            RebuildCurrentTabRows();
            UpdateSubTabVisuals();
        }

        public void SetVideoSubTab(int subTab)
        {
            _videoSubTab = Mathf.Clamp(subTab, 0, 1);
            UpdateSubTabVisuals();
            RebuildCurrentTabRows();
        }

        public void RefreshAccountDisplay()
        {
            var fb = ScorchedFirebaseManager.Instance;
            bool isSignedIn = fb != null && fb.IsGoogleSignedIn;
            if (_accountStatusText != null)
            {
                if (isSignedIn)
                {
                    _accountStatusText.text = $"CLOUD LINKED: {fb.CurrentProfile?.googleEmail}";
                    _accountStatusText.color = new Color(0.28f, 0.94f, 0.56f);
                }
                else
                {
                    _accountStatusText.text = "GUEST SESSION (LOCAL PROFILE)";
                    _accountStatusText.color = ColAmber;
                }
            }

            if (_accountBtnText != null)
            {
                _accountBtnText.text = isSignedIn ? "LOGOUT ACCOUNT" : "LINK GOOGLE ACCOUNT";
            }
        }

        public bool HasPendingChanges()
        {
            return !_pending.Equals(_applied);
        }

        public void ApplyPendingChanges()
        {
            ScorchedSettingsManager.ApplyAndSave(_pending);
            _applied = ScorchedSettingsManager.Current.Clone();
            _pending = _applied.Clone();
            RebuildCurrentTabRows();
            UpdateDirtyStateUI();
            SetDescription("SETTINGS APPLIED", "All Video, Audio, Mouse/Display, and Keybind changes have been applied and saved.", "SAVED");
        }

        public void DiscardPendingChanges()
        {
            _isListeningForKey = false;
            _pending = _applied.Clone();
            RebuildCurrentTabRows();
            UpdateDirtyStateUI();
            SetDescription("CHANGES DISCARDED", "Unsaved settings were reverted back to the last applied configuration.", "REVERTED");
        }

        public void ResetCurrentTabToDefaults()
        {
            _isListeningForKey = false;
            var def = ScorchedSettingsManager.CreateDefaultSnapshot();
            switch (_activeTab)
            {
                case SettingsTab.MouseDisplay:
                    _pending.mouseSensitivity = def.mouseSensitivity;
                    _pending.adsSensitivityMultiplier = def.adsSensitivityMultiplier;
                    _pending.invertY = def.invertY;
                    _pending.fieldOfView = def.fieldOfView;
                    _pending.displayModeIndex = def.displayModeIndex;
                    _pending.resolutionIndex = def.resolutionIndex;
                    break;
                case SettingsTab.Keyboard:
                    _pending.keybinds = (Key[])def.keybinds.Clone();
                    break;
                case SettingsTab.Video:
                    _pending.graphicsPresetIndex = def.graphicsPresetIndex;
                    _pending.maxFrameRateIndex = def.maxFrameRateIndex;
                    _pending.textureQualityIndex = def.textureQualityIndex;
                    _pending.renderScale = def.renderScale;
                    _pending.antiAliasingIndex = def.antiAliasingIndex;
                    _pending.shadowQualityIndex = def.shadowQualityIndex;
                    _pending.vfxQualityIndex = def.vfxQualityIndex;
                    _pending.drawDistanceIndex = def.drawDistanceIndex;
                    _pending.vSyncEnabled = def.vSyncEnabled;
                    _pending.motionBlurIndex = def.motionBlurIndex;
                    _pending.vegetationDensityIndex = def.vegetationDensityIndex;
                    break;
                case SettingsTab.Sound:
                    _pending.masterVolume = def.masterVolume;
                    _pending.musicVolume = def.musicVolume;
                    _pending.ambientVolume = def.ambientVolume;
                    _pending.sfxVolume = def.sfxVolume;
                    _pending.uiVolume = def.uiVolume;
                    _pending.voiceVolume = def.voiceVolume;
                    break;
            }
            RebuildCurrentTabRows();
            UpdateDirtyStateUI();
            SetDescription("DEFAULTS RESTORED", $"Reset {_activeTab} values to recommended defaults. Click Apply to commit.", "DEFAULT");
        }

        private void BuildLayout()
        {
            // 1. Top Header Bar with Q / Tabs / E
            var topBar = CreateRect("TopTabBar", transform, new Vector2(0f, 1f), new Vector2(1f, 1f), new Vector2(0.5f, 1f),
                new Vector2(0f, 0f), new Vector2(0f, 54f));
            var topBg = topBar.AddComponent<Image>();
            topBg.color = new Color(0.03f, 0.04f, 0.05f, 0.92f);

            var topDiv = CreateRect("TopDivider", transform, new Vector2(0f, 1f), new Vector2(1f, 1f), new Vector2(0.5f, 1f),
                new Vector2(0f, -54f), new Vector2(0f, 1f));
            topDiv.AddComponent<Image>().color = new Color(1f, 1f, 1f, 0.14f);

            var titleLbl = CreateText("TitleLbl", topBar.transform, "// SETTINGS", 14, FontStyle.Bold, TextAnchor.MiddleLeft, ColAmber);
            var titleRt = titleLbl.rectTransform;
            titleRt.anchorMin = new Vector2(0f, 0f);
            titleRt.anchorMax = new Vector2(0f, 1f);
            titleRt.pivot = new Vector2(0f, 0.5f);
            titleRt.anchoredPosition = new Vector2(20f, 0f);
            titleRt.sizeDelta = new Vector2(140f, 54f);

            // Centered tab strip: [Q] MOUSE/DISPLAY | KEYBOARD | VIDEO | SOUND [E]
            CreateKeyHintBadge("KeyQHint", topBar.transform, "Q", new Vector2(-280f, 0f));
            string[] tabTitles = { "MOUSE / DISPLAY", "KEYBOARD", "VIDEO", "SOUND" };
            float[] tabXs = { -172f, -44f, 68f, 176f };
            float[] tabWidths = { 142f, 110f, 94f, 96f };

            for (int i = 0; i < 4; i++)
            {
                int idx = i;
                var tabGo = CreateRect("Tab_" + i, topBar.transform, new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f),
                    new Vector2(tabXs[i], 0f), new Vector2(tabWidths[i], 46f));
                var tabImg = tabGo.AddComponent<Image>();
                tabImg.color = new Color(1f, 1f, 1f, 0.001f);
                var btn = tabGo.AddComponent<Button>();
                btn.targetGraphic = tabImg;
                btn.onClick.AddListener(() => SelectTab((SettingsTab)idx));
                _tabButtons[i] = btn;

                var lbl = CreateText("Lbl", tabGo.transform, tabTitles[i], 13, FontStyle.Bold, TextAnchor.MiddleCenter, ColMuted);
                StretchFull(lbl.rectTransform);
                _tabLabels[i] = lbl;

                var uGo = CreateRect("Underline", tabGo.transform, new Vector2(0.1f, 0f), new Vector2(0.9f, 0f), new Vector2(0.5f, 0f),
                    Vector2.zero, new Vector2(0f, 3f));
                var uImg = uGo.AddComponent<Image>();
                uImg.color = ColTeal;
                _tabUnderlines[i] = uImg;
            }
            CreateKeyHintBadge("KeyEHint", topBar.transform, "E", new Vector2(260f, 0f));

            // Close button top-right
            var closeGo = CreateActionButton("Btn_TopClose", topBar.transform, "CLOSE [ESC]", new Vector2(108f, 32f),
                new Color(0.16f, 0.18f, 0.21f, 0.95f), ColBright, () => _onCloseRequested?.Invoke());
            var clRt = closeGo.GetComponent<RectTransform>();
            clRt.anchorMin = new Vector2(1f, 0.5f);
            clRt.anchorMax = new Vector2(1f, 0.5f);
            clRt.pivot = new Vector2(1f, 0.5f);
            clRt.anchoredPosition = new Vector2(-16f, 0f);

            // 2. Video Sub-Tab Bar (BASICS | PERFORMANCE)
            _videoSubTabBar = CreateRect("VideoSubTabBar", transform, new Vector2(0f, 1f), new Vector2(0f, 1f), new Vector2(0f, 1f),
                new Vector2(24f, -64f), new Vector2(640f, 32f));

            (_subBasicsBtn, _subBasicsBg) = CreateSubTabButton("Sub_Basics", _videoSubTabBar.transform, "BASICS", new Vector2(0f, 0f), 110f, () => SetVideoSubTab(0));
            (_subPerfBtn, _subPerfBg) = CreateSubTabButton("Sub_Perf", _videoSubTabBar.transform, "PERFORMANCE", new Vector2(118f, 0f), 140f, () => SetVideoSubTab(1));

            // 3. Left Scrollable Setting Rows Area
            var scrollGo = CreateRect("SettingsScroll", transform, new Vector2(0f, 0f), new Vector2(0f, 1f), new Vector2(0f, 0.5f),
                new Vector2(24f, -20f), new Vector2(648f, -138f));
            _scrollRt = scrollGo.GetComponent<RectTransform>();
            _scrollRt.offsetMin = new Vector2(24f, 22f);
            _scrollRt.offsetMax = new Vector2(672f, -104f);

            var viewport = CreateRect("Viewport", scrollGo.transform, Vector2.zero, Vector2.one, new Vector2(0.5f, 0.5f), Vector2.zero, Vector2.zero);
            StretchFull(viewport.GetComponent<RectTransform>());
            viewport.AddComponent<Image>().color = new Color(0f, 0f, 0f, 0.01f);
            viewport.AddComponent<Mask>().showMaskGraphic = false;

            var content = CreateRect("Content", viewport.transform, new Vector2(0f, 1f), new Vector2(1f, 1f), new Vector2(0.5f, 1f),
                Vector2.zero, new Vector2(0f, 100f));
            var vlg = content.AddComponent<VerticalLayoutGroup>();
            vlg.spacing = 4f;
            vlg.padding = new RectOffset(0, 12, 4, 16);
            vlg.childControlWidth = true;
            vlg.childControlHeight = false;
            vlg.childForceExpandWidth = true;
            vlg.childForceExpandHeight = false;

            var csf = content.AddComponent<ContentSizeFitter>();
            csf.verticalFit = ContentSizeFitter.FitMode.PreferredSize;

            _scrollRect = scrollGo.AddComponent<ScrollRect>();
            _scrollRect.viewport = viewport.GetComponent<RectTransform>();
            _scrollRect.content = content.GetComponent<RectTransform>();
            _scrollRect.horizontal = false;
            _scrollRect.vertical = true;
            _scrollRect.scrollSensitivity = 32f;
            _scrollRect.movementType = ScrollRect.MovementType.Clamped;

            _contentListParent = content.transform;

            // Vertical divider between left list and right info column
            var vDiv = CreateRect("CenterDivider", transform, new Vector2(0f, 0f), new Vector2(0f, 1f), new Vector2(0.5f, 0.5f),
                Vector2.zero, Vector2.zero);
            var vdRt = vDiv.GetComponent<RectTransform>();
            vdRt.offsetMin = new Vector2(684f, 22f);
            vdRt.offsetMax = new Vector2(685f, -66f);
            vDiv.AddComponent<Image>().color = ColDivider;

            // 4. Right Column: Setting Details + Account Info + Bottom Action Buttons
            var rightCol = CreateRect("RightPanel", transform, new Vector2(0f, 0f), new Vector2(1f, 1f), new Vector2(0.5f, 0.5f),
                Vector2.zero, Vector2.zero);
            var rcRt = rightCol.GetComponent<RectTransform>();
            rcRt.offsetMin = new Vector2(698f, 22f);
            rcRt.offsetMax = new Vector2(-20f, -66f);

            // Setting detail preview box
            var detailCard = CreateRect("DetailCard", rightCol.transform, new Vector2(0f, 1f), new Vector2(1f, 1f), new Vector2(0.5f, 1f),
                new Vector2(0f, 0f), new Vector2(0f, 260f));
            var dImg = detailCard.AddComponent<Image>();
            dImg.color = ColCardBg;

            _detailTitleText = CreateText("DetailTitle", detailCard.transform, "OPERATIONAL SETTINGS", 15, FontStyle.Bold, TextAnchor.UpperLeft, ColTeal);
            SetInset(_detailTitleText.rectTransform, 16f, 180f, -16f, -16f);

            _detailValueText = CreateText("DetailVal", detailCard.transform, "", 12, FontStyle.Bold, TextAnchor.UpperLeft, ColAmber);
            SetInset(_detailValueText.rectTransform, 16f, 146f, -16f, -44f);

            _detailBodyText = CreateText("DetailBody", detailCard.transform,
                "Hover or adjust any option on the left to inspect its effect. Press [Q] / [E] to switch categories or click any Keybind to rebind.",
                12, FontStyle.Normal, TextAnchor.UpperLeft, new Color(0.80f, 0.85f, 0.90f));
            _detailBodyText.horizontalOverflow = HorizontalWrapMode.Wrap;
            _detailBodyText.verticalOverflow = VerticalWrapMode.Overflow;
            SetInset(_detailBodyText.rectTransform, 16f, 18f, -16f, -72f);

            // Account card inside right panel
            var accCard = CreateRect("AccountCard", rightCol.transform, new Vector2(0f, 1f), new Vector2(1f, 1f), new Vector2(0.5f, 1f),
                new Vector2(0f, -274f), new Vector2(0f, 92f));
            accCard.AddComponent<Image>().color = ColCardBg;

            _accountStatusText = CreateText("AccStatus", accCard.transform, "GUEST SESSION", 11, FontStyle.Bold, TextAnchor.MiddleCenter, ColAmber);
            SetInset(_accountStatusText.rectTransform, 10f, 48f, -10f, -8f);

            _accountBtn = CreateActionButton("Btn_AccountAction", accCard.transform, "LINK GOOGLE ACCOUNT", new Vector2(246f, 34f),
                new Color(0.20f, 0.08f, 0.08f, 0.95f), new Color(1.0f, 0.56f, 0.48f), () => _onLogoutOrAccountRequested?.Invoke());
            var abRt = _accountBtn.GetComponent<RectTransform>();
            abRt.anchorMin = new Vector2(0.5f, 0f);
            abRt.anchorMax = new Vector2(0.5f, 0f);
            abRt.pivot = new Vector2(0.5f, 0f);
            abRt.anchoredPosition = new Vector2(0f, 10f);
            _accountBtnText = _accountBtn.GetComponentInChildren<Text>(true);

            // Pending indicator + Apply / Discard / Reset buttons
            _pendingBannerText = CreateText("PendingBanner", rightCol.transform, "ALL CHANGES APPLIED", 11, FontStyle.Bold, TextAnchor.MiddleCenter, ColMuted);
            var pbRt = _pendingBannerText.rectTransform;
            pbRt.anchorMin = new Vector2(0f, 0f);
            pbRt.anchorMax = new Vector2(1f, 0f);
            pbRt.pivot = new Vector2(0.5f, 0f);
            pbRt.anchoredPosition = new Vector2(0f, 114f);
            pbRt.sizeDelta = new Vector2(0f, 22f);

            _applyBtn = CreateActionButton("Btn_Apply", rightCol.transform, "[F] APPLY CHANGES", new Vector2(0f, 42f),
                new Color(0.14f, 0.48f, 0.44f, 1f), Color.white, ApplyPendingChanges);
            _applyBtnBg = _applyBtn.GetComponent<Image>();
            _applyBtnText = _applyBtn.GetComponentInChildren<Text>(true);
            var apRt = _applyBtn.GetComponent<RectTransform>();
            apRt.anchorMin = new Vector2(0f, 0f);
            apRt.anchorMax = new Vector2(1f, 0f);
            apRt.pivot = new Vector2(0.5f, 0f);
            apRt.anchoredPosition = new Vector2(0f, 64f);
            apRt.sizeDelta = new Vector2(0f, 42f);

            _discardBtn = CreateActionButton("Btn_Discard", rightCol.transform, "[X] DISCARD", new Vector2(142f, 36f),
                ColControlBg, ColBright, DiscardPendingChanges);
            var diRt = _discardBtn.GetComponent<RectTransform>();
            diRt.anchorMin = new Vector2(0f, 0f);
            diRt.anchorMax = new Vector2(0.48f, 0f);
            diRt.pivot = new Vector2(0.5f, 0f);
            diRt.anchoredPosition = new Vector2(0f, 14f);
            diRt.sizeDelta = new Vector2(0f, 36f);

            var resetBtn = CreateActionButton("Btn_Reset", rightCol.transform, "[R] RESET TAB", new Vector2(142f, 36f),
                ColControlBg, ColAmber, ResetCurrentTabToDefaults);
            var reRt = resetBtn.GetComponent<RectTransform>();
            reRt.anchorMin = new Vector2(0.52f, 0f);
            reRt.anchorMax = new Vector2(1f, 0f);
            reRt.pivot = new Vector2(0.5f, 0f);
            reRt.anchoredPosition = new Vector2(0f, 14f);
            reRt.sizeDelta = new Vector2(0f, 36f);
        }

        private void UpdateSubTabVisuals()
        {
            if (_subBasicsBg != null)
                _subBasicsBg.color = _videoSubTab == 0 ? new Color(0.10f, 0.42f, 0.38f, 0.95f) : new Color(0.08f, 0.10f, 0.12f, 0.65f);
            if (_subPerfBg != null)
                _subPerfBg.color = _videoSubTab == 1 ? new Color(0.10f, 0.42f, 0.38f, 0.95f) : new Color(0.08f, 0.10f, 0.12f, 0.65f);
        }

        private void RebuildCurrentTabRows()
        {
            if (_contentListParent == null) return;
            for (int i = _contentListParent.childCount - 1; i >= 0; i--)
            {
                Destroy(_contentListParent.GetChild(i).gameObject);
            }

            switch (_activeTab)
            {
                case SettingsTab.MouseDisplay:
                    BuildMouseDisplayRows();
                    break;
                case SettingsTab.Keyboard:
                    BuildKeyboardRows();
                    break;
                case SettingsTab.Video:
                    BuildVideoRows();
                    break;
                case SettingsTab.Sound:
                    BuildSoundRows();
                    break;
            }

            if (_scrollRect != null)
            {
                _scrollRect.verticalNormalizedPosition = 1f;
            }
            UpdateDirtyStateUI();
        }

        private void BuildMouseDisplayRows()
        {
            AddSectionHeader("CAMERA & AIM");
            AddSliderRow("Mouse Look Sensitivity", "Base hip-fire camera rotation speed.",
                0.5f, 5.0f, _pending.mouseSensitivity, v => v.ToString("F1"),
                v => { _pending.mouseSensitivity = v; }, false);
            AddSliderRow("ADS Aim Sensitivity Scale", "Multiplier applied to mouse sensitivity while aiming down sights or scoped.",
                0.25f, 1.50f, _pending.adsSensitivityMultiplier, v => $"{Mathf.RoundToInt(v * 100)}%",
                v => { _pending.adsSensitivityMultiplier = v; }, false);
            AddCycleRow("Invert Y-Axis", "Inverts vertical mouse pitch looking up and down.",
                new[] { "Disabled", "Enabled" }, _pending.invertY ? 1 : 0,
                idx => { _pending.invertY = idx == 1; }, _pending.invertY != _applied.invertY);
            AddSliderRow("Field of View (FOV)", "Horizontal/vertical camera view angle in degrees while exploring and fighting.",
                60f, 95f, _pending.fieldOfView, v => $"{Mathf.RoundToInt(v)}°",
                v => { _pending.fieldOfView = Mathf.RoundToInt(v); }, true);

            AddSectionHeader("DISPLAY");
            AddCycleRow("Window Mode", "Choose Exclusive Fullscreen, Borderless Window, or Desktop Windowed mode.",
                new[] { "Fullscreen", "Borderless", "Windowed" }, _pending.displayModeIndex,
                idx => { _pending.displayModeIndex = idx; }, _pending.displayModeIndex != _applied.displayModeIndex);

            var resList = ScorchedSettingsManager.SupportedResolutions;
            string[] resLabels = new string[resList.Count];
            for (int i = 0; i < resList.Count; i++) resLabels[i] = resList[i].Label;
            AddCycleRow("Screen Resolution", "Output display resolution in pixels.",
                resLabels, Mathf.Clamp(_pending.resolutionIndex, 0, Mathf.Max(0, resLabels.Length - 1)),
                idx => { _pending.resolutionIndex = idx; }, _pending.resolutionIndex != _applied.resolutionIndex);
        }

        private void BuildKeyboardRows()
        {
            AddSectionHeader("MOVEMENT");
            AddKeybindRow("Move Forward", "Walk or sprint forward.", ScorchedKeyAction.MoveForward);
            AddKeybindRow("Move Backward", "Step or move backward.", ScorchedKeyAction.MoveBackward);
            AddKeybindRow("Strafe Left", "Move laterally to the left.", ScorchedKeyAction.MoveLeft);
            AddKeybindRow("Strafe Right", "Move laterally to the right.", ScorchedKeyAction.MoveRight);
            AddKeybindRow("Sprint / Steady Scope", "Hold to tactical sprint, or hold while scoped to steady breathing.", ScorchedKeyAction.Sprint);
            AddKeybindRow("Crouch / Stealth", "Lower stance to dampen footstep sound radius.", ScorchedKeyAction.Crouch);
            AddKeybindRow("Jump", "Vault obstacles or jump.", ScorchedKeyAction.Jump);

            AddSectionHeader("COMBAT & INTERACTION");
            AddKeybindRow("Reload Weapon", "Reload active AK-47 magazine from reserve 7.62 ammo.", ScorchedKeyAction.Reload);
            AddKeybindRow("Melee / Toggle Knife", "Switch cleanly between Combat Knife and crafted firearm.", ScorchedKeyAction.Melee);
            AddKeybindRow("Interact / Loot / Revive", "Open Loot Boxes, Trashcans, Supply Drops, Extraction Pads, or revive.", ScorchedKeyAction.Interact);
            AddKeybindRow("Deliver All Resources", "Quick-deliver backpack resources (excluding gun parts & attachments) at Extraction Pads.", ScorchedKeyAction.DeliverAll);
            AddKeybindRow("Open Inventory", "Toggle survivor backpack and crafting grid.", ScorchedKeyAction.Inventory);

            AddSectionHeader("UTILITY & VOICE");
            AddKeybindRow("Flashlight", "Toggle shoulder-mounted tactical flashlight.", ScorchedKeyAction.Flashlight);
            AddKeybindRow("Push-to-Talk", "Hold to broadcast proximity voice chat to nearby survivors.", ScorchedKeyAction.PushToTalk);
            AddKeybindRow("Voice Chat Toggle", "Toggle microphone proximity chat system ON or OFF.", ScorchedKeyAction.VoiceToggle);
            AddKeybindRow("Scoreboard", "Hold to peek or tap to toggle live survivor scoreboard.", ScorchedKeyAction.Scoreboard);
            AddKeybindRow("Tactical Map", "Toggle full real-time tactical map showing hangars, players, and zombies.", ScorchedKeyAction.TacticalMap);
            AddKeybindRow("Hotbar Slot 1 (Weapon)", "Draw primary AK-47 or Combat Knife.", ScorchedKeyAction.Hotbar1);
            AddKeybindRow("Hotbar Slot 2 (Water)", "Select or consume Water ration.", ScorchedKeyAction.Hotbar2);
            AddKeybindRow("Hotbar Slot 3 (Food)", "Select or consume Food ration.", ScorchedKeyAction.Hotbar3);
            AddKeybindRow("Hotbar Slot 4 (Medkit)", "Select or apply Bandage healing.", ScorchedKeyAction.Hotbar4);
        }

        private void BuildVideoRows()
        {
            if (_videoSubTab == 0)
            {
                AddSectionHeader("DISPLAY BASICS");
                AddCycleRow("Graphics Quality Preset", "Quickly configures textures, shadows, anti-aliasing, and draw distance together.",
                    new[] { "Low", "Medium", "High", "Ultra" }, _pending.graphicsPresetIndex,
                    idx =>
                    {
                        ScorchedSettingsManager.ApplyPresetToSnapshot(ref _pending, idx);
                        RebuildCurrentTabRows();
                    }, _pending.graphicsPresetIndex != _applied.graphicsPresetIndex);

                AddSliderRow("Field of View (FOV)", "Horizontal/vertical camera angle in degrees.",
                    60f, 95f, _pending.fieldOfView, v => $"{Mathf.RoundToInt(v)}°",
                    v => { _pending.fieldOfView = Mathf.RoundToInt(v); }, true);

                AddCycleRow("Window Mode", "Select Exclusive Fullscreen, Borderless Window, or Desktop Windowed.",
                    new[] { "Fullscreen", "Borderless", "Windowed" }, _pending.displayModeIndex,
                    idx => { _pending.displayModeIndex = idx; }, _pending.displayModeIndex != _applied.displayModeIndex);
                return;
            }

            AddSectionHeader("PERFORMANCE");
            AddCycleRow("Graphics", "Overall graphics quality tier preset.",
                new[] { "Low", "Medium", "High", "Ultra" }, _pending.graphicsPresetIndex,
                idx =>
                {
                    ScorchedSettingsManager.ApplyPresetToSnapshot(ref _pending, idx);
                    RebuildCurrentTabRows();
                }, _pending.graphicsPresetIndex != _applied.graphicsPresetIndex);

            AddCycleRow("Max Frame Rate", "Caps rendering frame rate to reduce GPU load or matches your monitor refresh.",
                new[] { "30", "60", "120", "144", "Unlimited" }, _pending.maxFrameRateIndex,
                idx => { _pending.maxFrameRateIndex = idx; }, _pending.maxFrameRateIndex != _applied.maxFrameRateIndex);

            AddCycleRow("Texture Quality", "Controls texture mipmap resolution detail across terrain, weapons, and buildings.",
                new[] { "Low", "Medium", "High" }, _pending.textureQualityIndex,
                idx => { _pending.textureQualityIndex = idx; }, _pending.textureQualityIndex != _applied.textureQualityIndex);

            AddSliderRow("Render Scale", "Internal URP rendering resolution percentage (lower increases FPS sharply).",
                50f, 100f, _pending.renderScale, v => $"{Mathf.RoundToInt(v)}",
                v => { _pending.renderScale = Mathf.RoundToInt(v); }, true);

            AddCycleRow("Anti-Aliasing", "Multisample anti-aliasing (MSAA) smoothness on geometry edges.",
                new[] { "Disabled", "2x MSAA", "4x MSAA", "8x MSAA" }, _pending.antiAliasingIndex,
                idx => { _pending.antiAliasingIndex = idx; }, _pending.antiAliasingIndex != _applied.antiAliasingIndex);

            AddCycleRow("Shadow Quality", "Dynamic shadow draw distance across streets and buildings.",
                new[] { "Low", "Medium", "High", "Very High" }, _pending.shadowQualityIndex,
                idx => { _pending.shadowQualityIndex = idx; }, _pending.shadowQualityIndex != _applied.shadowQualityIndex);

            AddCycleRow("VFX", "Soft particles and storm/heatwave visual effect detail.",
                new[] { "Low", "Medium", "High" }, _pending.vfxQualityIndex,
                idx => { _pending.vfxQualityIndex = idx; }, _pending.vfxQualityIndex != _applied.vfxQualityIndex);

            AddCycleRow("Draw Distance", "Level-of-Detail bias for buildings, props, and wreckage at distance.",
                new[] { "Low", "Medium", "High", "Very High" }, _pending.drawDistanceIndex,
                idx => { _pending.drawDistanceIndex = idx; }, _pending.drawDistanceIndex != _applied.drawDistanceIndex);

            AddCycleRow("V-Sync", "Synchronizes frame output with monitor vertical refresh to eliminate tearing.",
                new[] { "Disabled", "Enabled" }, _pending.vSyncEnabled ? 1 : 0,
                idx => { _pending.vSyncEnabled = idx == 1; }, _pending.vSyncEnabled != _applied.vSyncEnabled);

            AddCycleRow("Motion Blur", "Camera motion blur during rapid turns and sprints.",
                new[] { "Disabled", "Low", "High" }, _pending.motionBlurIndex,
                idx => { _pending.motionBlurIndex = idx; }, _pending.motionBlurIndex != _applied.motionBlurIndex);

            AddCycleRow("Vegetation Density", "Ground foliage and grass detail density.",
                new[] { "Low", "Medium", "High" }, _pending.vegetationDensityIndex,
                idx => { _pending.vegetationDensityIndex = idx; }, _pending.vegetationDensityIndex != _applied.vegetationDensityIndex);
        }

        private void BuildSoundRows()
        {
            AddSectionHeader("AUDIO MIXER CHANNELS");
            AddSliderRow("Master Volume", "Global output volume across all game audio channels.",
                0f, 1f, _pending.masterVolume, v => $"{Mathf.RoundToInt(v * 100)}%",
                v => { _pending.masterVolume = v; AudioListener.volume = v; }, false);
            AddSliderRow("Menu & Music Volume", "Main menu tactical soundtrack and musical stingers.",
                0f, 1f, _pending.musicVolume, v => $"{Mathf.RoundToInt(v * 100)}%",
                v => { _pending.musicVolume = v; }, false);
            AddSliderRow("Ambient & Storm Audio", "Desert wind, thunder, torrential monsoon rain, and environmental loops.",
                0f, 1f, _pending.ambientVolume, v => $"{Mathf.RoundToInt(v * 100)}%",
                v => { _pending.ambientVolume = v; }, false);
            AddSliderRow("Combat & SFX Volume", "AK-47 gunfire, footsteps, reloads, pickups, and hazard hits.",
                0f, 1f, _pending.sfxVolume, v => $"{Mathf.RoundToInt(v * 100)}%",
                v => { _pending.sfxVolume = v; }, false);
            AddSliderRow("UI & Prompts Volume", "Button clicks, crafting cues, and HUD alert notifications.",
                0f, 1f, _pending.uiVolume, v => $"{Mathf.RoundToInt(v * 100)}%",
                v => { _pending.uiVolume = v; }, false);
            AddSliderRow("Proximity Voice Volume", "Incoming voice transmission volume from nearby survivors.",
                0f, 1f, _pending.voiceVolume, v => $"{Mathf.RoundToInt(v * 100)}%",
                v => { _pending.voiceVolume = v; }, false);
        }

        private void AddSectionHeader(string title)
        {
            var hdr = CreateRect("Hdr_" + title, _contentListParent, Vector2.zero, Vector2.one, new Vector2(0.5f, 0.5f),
                Vector2.zero, new Vector2(0f, 26f));
            var txt = CreateText("Txt", hdr.transform, title, 11, FontStyle.Bold, TextAnchor.LowerLeft, ColTeal);
            SetInset(txt.rectTransform, 6f, 4f, -6f, 0f);
        }

        private void AddCycleRow(string label, string description, string[] options, int currentIndex, Action<int> onChanged, bool isDirty)
        {
            var row = CreateRowContainer(label, description, options[Mathf.Clamp(currentIndex, 0, options.Length - 1)], isDirty);

            var ctrlBox = CreateRect("CycleCtrl", row.transform, new Vector2(1f, 0.5f), new Vector2(1f, 0.5f), new Vector2(1f, 0.5f),
                new Vector2(-12f, 0f), new Vector2(266f, 32f));
            ctrlBox.AddComponent<Image>().color = ColControlBg;

            var valTxt = CreateText("Val", ctrlBox.transform, options[Mathf.Clamp(currentIndex, 0, options.Length - 1)],
                12, FontStyle.Bold, TextAnchor.MiddleCenter, ColBright);
            SetInset(valTxt.rectTransform, 34f, 6f, -34f, -2f);

            // Step pips underneath current option value (Image 2 signature visual!)
            var pipsRow = CreateRect("Pips", ctrlBox.transform, new Vector2(0.5f, 0f), new Vector2(0.5f, 0f), new Vector2(0.5f, 0f),
                new Vector2(0f, 3f), new Vector2(120f, 3f));
            var hlg = pipsRow.AddComponent<HorizontalLayoutGroup>();
            hlg.spacing = 4f;
            hlg.childAlignment = TextAnchor.MiddleCenter;
            hlg.childControlWidth = true;
            hlg.childControlHeight = true;
            hlg.childForceExpandWidth = true;

            int clampedCount = Mathf.Min(options.Length, 8);
            var pipImgs = new Image[clampedCount];
            for (int i = 0; i < clampedCount; i++)
            {
                var pip = CreateRect("Pip_" + i, pipsRow.transform, Vector2.zero, Vector2.one, new Vector2(0.5f, 0.5f), Vector2.zero, new Vector2(12f, 2f));
                var pImg = pip.AddComponent<Image>();
                pImg.color = (i == currentIndex) ? ColTeal : new Color(1f, 1f, 1f, 0.20f);
                pipImgs[i] = pImg;
            }

            int idxState = Mathf.Clamp(currentIndex, 0, options.Length - 1);
            void Step(int delta)
            {
                idxState = (idxState + delta + options.Length) % options.Length;
                valTxt.text = options[idxState];
                for (int p = 0; p < pipImgs.Length; p++)
                {
                    if (pipImgs[p] != null)
                        pipImgs[p].color = (p == idxState) ? ColTeal : new Color(1f, 1f, 1f, 0.20f);
                }
                onChanged?.Invoke(idxState);
                UpdateDirtyStateUI();
                SetDescription(label, description, options[idxState]);
            }

            CreateArrowButton("Prev", ctrlBox.transform, "<", true, () => Step(-1));
            CreateArrowButton("Next", ctrlBox.transform, ">", false, () => Step(1));
        }

        private void AddSliderRow(string label, string description, float min, float max, float currentVal, Func<float, string> formatter, Action<float> onChanged, bool wholeNumbers)
        {
            var row = CreateRowContainer(label, description, formatter(currentVal), false);

            var ctrlBox = CreateRect("SliderCtrl", row.transform, new Vector2(1f, 0.5f), new Vector2(1f, 0.5f), new Vector2(1f, 0.5f),
                new Vector2(-12f, 0f), new Vector2(266f, 32f));
            ctrlBox.AddComponent<Image>().color = ColControlBg;

            var sldGo = CreateRect("Slider", ctrlBox.transform, new Vector2(0f, 0.5f), new Vector2(1f, 0.5f), new Vector2(0.5f, 0.5f),
                Vector2.zero, Vector2.zero);
            var sRt = sldGo.GetComponent<RectTransform>();
            sRt.offsetMin = new Vector2(14f, -8f);
            sRt.offsetMax = new Vector2(-56f, 8f);

            var track = CreateRect("Background", sldGo.transform, new Vector2(0f, 0.5f), new Vector2(1f, 0.5f), new Vector2(0.5f, 0.5f),
                Vector2.zero, new Vector2(0f, 4f));
            track.AddComponent<Image>().color = new Color(1f, 1f, 1f, 0.16f);

            var fillArea = CreateRect("Fill Area", sldGo.transform, new Vector2(0f, 0.5f), new Vector2(1f, 0.5f), new Vector2(0.5f, 0.5f),
                Vector2.zero, new Vector2(0f, 4f));
            var fill = CreateRect("Fill", fillArea.transform, Vector2.zero, new Vector2(0f, 1f), new Vector2(0f, 0.5f),
                Vector2.zero, Vector2.zero);
            fill.AddComponent<Image>().color = ColTeal;

            var handleArea = CreateRect("Handle Slide Area", sldGo.transform, Vector2.zero, Vector2.one, new Vector2(0.5f, 0.5f), Vector2.zero, Vector2.zero);
            StretchFull(handleArea.GetComponent<RectTransform>());
            var handle = CreateRect("Handle", handleArea.transform, new Vector2(0f, 0.5f), new Vector2(0f, 0.5f), new Vector2(0.5f, 0.5f),
                Vector2.zero, new Vector2(10f, 18f));
            var hImg = handle.AddComponent<Image>();
            hImg.color = ColBright;

            var valTxt = CreateText("Val", ctrlBox.transform, formatter(currentVal), 12, FontStyle.Bold, TextAnchor.MiddleRight, ColBright);
            SetInset(valTxt.rectTransform, 210f, 2f, -10f, -2f);

            var slider = sldGo.AddComponent<Slider>();
            slider.fillRect = fill.GetComponent<RectTransform>();
            slider.handleRect = handle.GetComponent<RectTransform>();
            slider.targetGraphic = hImg;
            slider.minValue = min;
            slider.maxValue = max;
            slider.wholeNumbers = wholeNumbers;
            slider.value = Mathf.Clamp(currentVal, min, max);
            slider.onValueChanged.AddListener(v =>
            {
                string fmt = formatter(v);
                valTxt.text = fmt;
                onChanged?.Invoke(v);
                UpdateDirtyStateUI();
                SetDescription(label, description, fmt);
            });
        }

        private void AddKeybindRow(string label, string description, ScorchedKeyAction action)
        {
            Key bound = (_pending.keybinds != null && (int)action < _pending.keybinds.Length)
                ? _pending.keybinds[(int)action]
                : ScorchedSettingsManager.GetDefaultKey(action);
            Key appliedKey = (_applied.keybinds != null && (int)action < _applied.keybinds.Length)
                ? _applied.keybinds[(int)action]
                : bound;

            string keyName = ScorchedSettingsManager.FormatKeyLabel(bound);
            var row = CreateRowContainer(label, description, keyName, bound != appliedKey);

            var btnGo = CreateRect("KeyBtn", row.transform, new Vector2(1f, 0.5f), new Vector2(1f, 0.5f), new Vector2(1f, 0.5f),
                new Vector2(-12f, 0f), new Vector2(190f, 30f));
            var bImg = btnGo.AddComponent<Image>();
            bImg.color = ColControlBg;

            var outline = btnGo.AddComponent<Outline>();
            outline.effectColor = new Color(1f, 1f, 1f, 0.14f);
            outline.effectDistance = new Vector2(1f, -1f);

            var txt = CreateText("KeyLabel", btnGo.transform, keyName, 12, FontStyle.Bold, TextAnchor.MiddleCenter, ColBright);
            StretchFull(txt.rectTransform);

            var btn = btnGo.AddComponent<Button>();
            btn.targetGraphic = bImg;
            btn.onClick.AddListener(() =>
            {
                if (_isListeningForKey) CancelKeyListen();
                _isListeningForKey = true;
                _listeningAction = action;
                _listeningButtonText = txt;
                _listeningButtonBg = bImg;
                txt.text = "PRESS ANY KEY...";
                txt.color = ColAmber;
                bImg.color = new Color(0.24f, 0.18f, 0.06f, 0.96f);
                SetDescription(label, "Press any keyboard key to assign it, or press [ESC] to cancel.", "LISTENING...");
            });
        }

        private void CancelKeyListen()
        {
            _isListeningForKey = false;
            if (_listeningButtonText != null && _pending.keybinds != null && (int)_listeningAction < _pending.keybinds.Length)
            {
                _listeningButtonText.text = ScorchedSettingsManager.FormatKeyLabel(_pending.keybinds[(int)_listeningAction]);
                _listeningButtonText.color = ColBright;
            }
            if (_listeningButtonBg != null)
            {
                _listeningButtonBg.color = ColControlBg;
            }
            _listeningButtonText = null;
            _listeningButtonBg = null;
        }

        private GameObject CreateRowContainer(string label, string description, string currentValDisplay, bool isDirty)
        {
            var row = CreateRect("Row_" + label, _contentListParent, Vector2.zero, Vector2.one, new Vector2(0.5f, 0.5f),
                Vector2.zero, new Vector2(0f, 40f));
            var rowBg = row.AddComponent<Image>();
            rowBg.color = new Color(1f, 1f, 1f, 0.015f);

            var txt = CreateText("Lbl", row.transform, label, 13, FontStyle.Normal, TextAnchor.MiddleLeft, new Color(0.86f, 0.90f, 0.94f));
            SetInset(txt.rectTransform, 10f, 2f, -288f, -2f);

            var div = CreateRect("Div", row.transform, new Vector2(0f, 0f), new Vector2(1f, 0f), new Vector2(0.5f, 0f),
                Vector2.zero, new Vector2(0f, 1f));
            div.AddComponent<Image>().color = ColDivider;

            if (isDirty)
            {
                var notch = CreateRect("DirtyNotch", row.transform, new Vector2(1f, 0.5f), new Vector2(1f, 0.5f), new Vector2(1f, 0.5f),
                    new Vector2(-2f, 0f), new Vector2(4f, 16f));
                notch.AddComponent<Image>().color = ColAmber;
            }

            var trigger = row.AddComponent<EventTrigger>();
            var entry = new EventTrigger.Entry { eventID = EventTriggerType.PointerEnter };
            entry.callback.AddListener(_ =>
            {
                rowBg.color = new Color(1f, 1f, 1f, 0.055f);
                SetDescription(label, description, currentValDisplay);
            });
            trigger.triggers.Add(entry);

            var exit = new EventTrigger.Entry { eventID = EventTriggerType.PointerExit };
            exit.callback.AddListener(_ => rowBg.color = new Color(1f, 1f, 1f, 0.015f));
            trigger.triggers.Add(exit);

            return row;
        }

        private void SetDescription(string title, string body, string currentVal)
        {
            if (_detailTitleText != null) _detailTitleText.text = title.ToUpperInvariant();
            if (_detailValueText != null) _detailValueText.text = string.IsNullOrEmpty(currentVal) ? "" : $"CURRENT: {currentVal}";
            if (_detailBodyText != null) _detailBodyText.text = body;
        }

        private void UpdateDirtyStateUI()
        {
            bool dirty = HasPendingChanges();
            if (_pendingBannerText != null)
            {
                _pendingBannerText.text = dirty ? "UNSAVED CHANGES PENDING" : "ALL CHANGES APPLIED";
                _pendingBannerText.color = dirty ? ColAmber : ColMuted;
            }
            if (_applyBtn != null) _applyBtn.interactable = dirty;
            if (_discardBtn != null) _discardBtn.interactable = dirty;
            if (_applyBtnBg != null)
            {
                _applyBtnBg.color = dirty ? new Color(0.14f, 0.58f, 0.52f, 1f) : new Color(0.12f, 0.14f, 0.16f, 0.70f);
            }
            if (_applyBtnText != null)
            {
                _applyBtnText.color = dirty ? Color.white : ColMuted;
            }
        }

        private (Button btn, Image bg) CreateSubTabButton(string name, Transform parent, string text, Vector2 pos, float width, Action onClick)
        {
            var go = CreateRect(name, parent, new Vector2(0f, 0.5f), new Vector2(0f, 0.5f), new Vector2(0f, 0.5f),
                pos, new Vector2(width, 28f));
            var img = go.AddComponent<Image>();
            img.color = new Color(0.08f, 0.10f, 0.12f, 0.65f);
            var btn = go.AddComponent<Button>();
            btn.targetGraphic = img;
            btn.onClick.AddListener(() => onClick?.Invoke());
            var lbl = CreateText("Txt", go.transform, text, 11, FontStyle.Bold, TextAnchor.MiddleCenter, ColBright);
            StretchFull(lbl.rectTransform);
            return (btn, img);
        }

        private void CreateKeyHintBadge(string name, Transform parent, string keyText, Vector2 pos)
        {
            var go = CreateRect(name, parent, new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f),
                pos, new Vector2(22f, 22f));
            var img = go.AddComponent<Image>();
            img.color = new Color(0.16f, 0.19f, 0.23f, 0.95f);
            var outl = go.AddComponent<Outline>();
            outl.effectColor = new Color(1f, 1f, 1f, 0.25f);
            var txt = CreateText("Txt", go.transform, keyText, 11, FontStyle.Bold, TextAnchor.MiddleCenter, ColBright);
            StretchFull(txt.rectTransform);
        }

        private void CreateArrowButton(string name, Transform parent, string symbol, bool left, Action onClick)
        {
            var go = CreateRect(name, parent, new Vector2(left ? 0f : 1f, 0.5f), new Vector2(left ? 0f : 1f, 0.5f),
                new Vector2(left ? 0f : 1f, 0.5f), new Vector2(left ? 2f : -2f, 0f), new Vector2(28f, 28f));
            var img = go.AddComponent<Image>();
            img.color = new Color(1f, 1f, 1f, 0.04f);
            var btn = go.AddComponent<Button>();
            btn.targetGraphic = img;
            btn.onClick.AddListener(() => onClick?.Invoke());
            var lbl = CreateText("Sym", go.transform, symbol, 14, FontStyle.Bold, TextAnchor.MiddleCenter, ColBright);
            StretchFull(lbl.rectTransform);
        }

        private Button CreateActionButton(string name, Transform parent, string label, Vector2 size, Color bgCol, Color txtCol, Action onClick)
        {
            var go = CreateRect(name, parent, new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), Vector2.zero, size);
            var img = go.AddComponent<Image>();
            img.color = bgCol;
            var outl = go.AddComponent<Outline>();
            outl.effectColor = new Color(1f, 1f, 1f, 0.14f);
            var btn = go.AddComponent<Button>();
            btn.targetGraphic = img;
            btn.onClick.AddListener(() => onClick?.Invoke());
            var lbl = CreateText("Lbl", go.transform, label, 12, FontStyle.Bold, TextAnchor.MiddleCenter, txtCol);
            StretchFull(lbl.rectTransform);
            return btn;
        }

        private static GameObject CreateRect(string name, Transform parent, Vector2 anchorMin, Vector2 anchorMax, Vector2 pivot, Vector2 pos, Vector2 size)
        {
            var go = new GameObject(name, typeof(RectTransform));
            go.transform.SetParent(parent, false);
            var rt = go.GetComponent<RectTransform>();
            rt.anchorMin = anchorMin;
            rt.anchorMax = anchorMax;
            rt.pivot = pivot;
            rt.anchoredPosition = pos;
            rt.sizeDelta = size;
            return go;
        }

        private Text CreateText(string name, Transform parent, string content, int fontSize, FontStyle style, TextAnchor align, Color color)
        {
            var go = new GameObject(name, typeof(RectTransform), typeof(Text));
            go.transform.SetParent(parent, false);
            var txt = go.GetComponent<Text>();
            txt.font = _font;
            txt.text = content;
            txt.fontSize = fontSize;
            txt.fontStyle = style;
            txt.alignment = align;
            txt.color = color;
            txt.raycastTarget = false;
            return txt;
        }

        private static void StretchFull(RectTransform rt)
        {
            rt.anchorMin = Vector2.zero;
            rt.anchorMax = Vector2.one;
            rt.offsetMin = Vector2.zero;
            rt.offsetMax = Vector2.zero;
        }

        private static void SetInset(RectTransform rt, float left, float bottom, float right, float top)
        {
            rt.anchorMin = Vector2.zero;
            rt.anchorMax = Vector2.one;
            rt.offsetMin = new Vector2(left, bottom);
            rt.offsetMax = new Vector2(right, top);
        }
    }
}
