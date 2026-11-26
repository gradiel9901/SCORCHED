using System;
using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Networking;
using UnityEngine.UI;
using Scorched.Backend;

namespace Scorched.UI
{
    /// <summary>
    /// Custom Nano-Banana-Skinned AAA Command Center UI for Google Authentication,
    /// Equipped Survivor Avatar Customizer (3 Default + 5 Battle Pass Unlocks),
    /// 50-Tier Dual-Track Battle Pass ("Season 1: Super El Niño"),
    /// 4-Bundle Solar Credits Monetization Store, and Live Cloud Leaderboard.
    /// </summary>
    [DisallowMultipleComponent]
    public class ScorchedProgressionUIManager : MonoBehaviour
    {
        public static ScorchedProgressionUIManager Instance { get; private set; }

        private Font _font;
        private Transform _overlayParent;

        // Top Command Bar (Zone 1)
        private GameObject _topHeaderBar;
        private Image _headerAvatarImg;
        private Text _headerDisplayNameText;
        private Text _headerEmailSyncText;
        private Image _headerRankEmblemImg;
        private Text _headerRankTitleText;
        private Text _headerLevelXpText;
        private RectTransform _headerXpFillRt;
        private Image _headerCreditsIcon;
        private Text _headerCreditsValueText;
        private Text _headerToastBannerText;

        // 5-Zone Warzone Lobby Hub (Zones 2-5 + Center Overhead Operator Tag)
        private GameObject _lobbyHubRoot;
        private bool _lobbyHubAllowed = true;
        private Image _hubOverheadRankImg;
        private Text _hubOverheadTagText;
        private readonly Text[] _directiveProgressTexts = new Text[4];
        private readonly RectTransform[] _directiveFillRts = new RectTransform[4];
        private Text _directiveFooterText;
        private Text _hubAnomalyModeText;
        private Text _hubAnomalySubText;
        private Button _hubCycleWeatherBtn;
        private Text _hubBoostRankText;
        private Text _hubBoostMultiplierText;
        private Text _hubDeploySubText;
        private readonly Image[] _modeCardOutlines = new Image[4];
        private readonly Image[] _modeCardBgs = new Image[4];
        private readonly Text[] _modeCardTitles = new Text[4];
        private readonly Text[] _modeCardSubs = new Text[4];
        private GameObject _pveCardLockOverlay;
        private Text _pveCardLockReqText;
        private static Sprite _cachedPadlockSprite;

        // Modals
        private GameObject _startupAuthGateModal;
        private GameObject _battlePassModal;
        private GameObject _storeModal;
        private GameObject _avatarModal;
        private GameObject _leaderboardModal;
        private GameObject _googleAuthModal;
        private GameObject _callsignModal;
        private GameObject _mergeConflictModal;
        private GameObject _careerProfileModal;
        private ScorchedCareerProfileUI _careerProfileUi;
        private CanvasGroup _topHeaderCanvasGroup;
        private bool _openedAuthFromStartupGate;

        // Battle Pass UI elements
        private int _currentBpPage = 0; // 0..4 (10 tiers per page = 50 tiers)
        private Text _bpHeaderStatusText;
        private Text _bpPageLabelText;
        private Button _bpUnlockPremiumBtn;
        private Text _bpUnlockPremiumBtnText;
        private Transform _bpFreeRowContainer;
        private Transform _bpPremiumRowContainer;
        private readonly List<GameObject> _spawnedBpCards = new List<GameObject>();

        // Battle Pass Side Character Preview elements
        private BattlePassCharacterPreviewRig _bpPreviewRig;
        private Text _bpPreviewZoomBtnText;
        private Text _bpPreviewTitleText;
        private Text _bpPreviewMetaText;
        private Image _bpPreviewBadgeImg;
        private Button _bpPreviewActionBtn;
        private Text _bpPreviewActionBtnText;
        private BattlePassRewardItem _bpSelectedPreviewItem;
        private string _lastRenderedProfileUid = "";

        // Store UI elements
        private Text _storeBalanceText;
        private Text _storeStatusText;

        // Avatar & Cosmetic Wardrobe UI elements
        private Transform _avatarGridContainer;
        private Text _avatarStatusText;
        private Text _avatarModalHeaderText;
        private Text _avatarModalSubHeaderText;
        private Button _wardrobeTabAvatarsBtn;
        private Button _wardrobeTabGearBtn;
        private int _activeWardrobeTabIndex = 0; // 0 = Survivor Avatars, 1 = Cosmetics & Gear
        private readonly List<GameObject> _spawnedAvatarCards = new List<GameObject>();

        // Leaderboard UI elements
        private Transform _leaderboardRowsContainer;
        private Text _leaderboardStatusText;
        private readonly List<GameObject> _spawnedLeaderboardRows = new List<GameObject>();

        // Google Auth Modal elements
        private InputField _authEmailInput;
        private InputField _authNameInput;
        private Text _authModalStatusText;

        // Callsign Modal elements
        private InputField _callsignInput;
        private Text _callsignModalTitleText;
        private Text _callsignErrorText;
        private Button _callsignCancelBtn;
        private bool _callsignModalMandatory;

        // Guest-to-Google Merge Conflict Modal elements
        private Text _mergeConflictSummaryText;
        private string _pendingConflictEmail;

        public void Initialize(Transform overlayRoot, Font tacticalFont)
        {
            Instance = this;
            _overlayParent = overlayRoot;
            _font = tacticalFont != null ? tacticalFont : Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");

            ScorchedFirebaseManager.EnsureInstance();

            BuildTopOperativeHeaderBar();
            BuildWarzoneLobbyHub();
            BuildStartupAuthGateModal();
            BuildBattlePassModal();
            BuildStoreModal();
            BuildAvatarCustomizerModal();
            BuildLeaderboardModal();
            BuildGoogleAuthModal();
            BuildCallsignModal();
            BuildCareerProfileView();
            BuildMergeConflictModal();

            if (ScorchedFirebaseManager.Instance != null)
            {
                ScorchedFirebaseManager.Instance.OnProfileUpdated -= HandleProfileUpdated;
                ScorchedFirebaseManager.Instance.OnProfileUpdated += HandleProfileUpdated;
                ScorchedFirebaseManager.Instance.OnSyncStatusChanged -= HandleSyncStatusChanged;
                ScorchedFirebaseManager.Instance.OnSyncStatusChanged += HandleSyncStatusChanged;
                ScorchedFirebaseManager.Instance.OnProgressionToast -= HandleProgressionToast;
                ScorchedFirebaseManager.Instance.OnProgressionToast += HandleProgressionToast;
                ScorchedFirebaseManager.Instance.OnGoogleMergeConflict -= HandleGoogleMergeConflict;
                ScorchedFirebaseManager.Instance.OnGoogleMergeConflict += HandleGoogleMergeConflict;
                ScorchedFirebaseManager.Instance.OnGoogleMergeSucceeded -= HandleGoogleMergeSucceeded;
                ScorchedFirebaseManager.Instance.OnGoogleMergeSucceeded += HandleGoogleMergeSucceeded;
                ScorchedFirebaseManager.Instance.OnGoogleAuthFinished -= HandleGoogleAuthFinished;
                ScorchedFirebaseManager.Instance.OnGoogleAuthFinished += HandleGoogleAuthFinished;
            }

            RefreshAllUI();

            var fb = ScorchedFirebaseManager.Instance;
            if (fb != null)
            {
                if (!fb.HasChosenStartupAuthMode)
                {
                    OpenStartupAuthGateModal();
                }
                else if (fb.NeedsCustomCallsign)
                {
                    OpenCallsignModal(true);
                }
            }
        }

        private void OnDestroy()
        {
            if (ScorchedFirebaseManager.Instance != null)
            {
                ScorchedFirebaseManager.Instance.OnProfileUpdated -= HandleProfileUpdated;
                ScorchedFirebaseManager.Instance.OnSyncStatusChanged -= HandleSyncStatusChanged;
                ScorchedFirebaseManager.Instance.OnProgressionToast -= HandleProgressionToast;
                ScorchedFirebaseManager.Instance.OnGoogleMergeConflict -= HandleGoogleMergeConflict;
                ScorchedFirebaseManager.Instance.OnGoogleMergeSucceeded -= HandleGoogleMergeSucceeded;
                ScorchedFirebaseManager.Instance.OnGoogleAuthFinished -= HandleGoogleAuthFinished;
            }
            if (Instance == this) Instance = null;
        }

        public bool HasOpenModal =>
            (_startupAuthGateModal != null && _startupAuthGateModal.activeSelf) ||
            (_battlePassModal != null && _battlePassModal.activeSelf) ||
            (_storeModal != null && _storeModal.activeSelf) ||
            (_avatarModal != null && _avatarModal.activeSelf) ||
            (_leaderboardModal != null && _leaderboardModal.activeSelf) ||
            (_googleAuthModal != null && _googleAuthModal.activeSelf) ||
            (_callsignModal != null && _callsignModal.activeSelf) ||
            (_mergeConflictModal != null && _mergeConflictModal.activeSelf) ||
            (_careerProfileModal != null && _careerProfileModal.activeSelf);

        public void SetHeaderVisible(bool visible)
        {
            if (_topHeaderBar != null) _topHeaderBar.SetActive(visible);
            if (!visible)
            {
                _lobbyHubAllowed = false;
                CloseAllModals();
            }
            else
            {
                RefreshLobbyHubVisibility();
                RefreshAllUI();
                var fb = ScorchedFirebaseManager.Instance;
                if (fb != null && !fb.HasChosenStartupAuthMode && !HasOpenModal)
                {
                    OpenStartupAuthGateModal();
                }
            }
        }

        public void SetLobbyHubAllowed(bool allowed)
        {
            _lobbyHubAllowed = allowed;
            RefreshLobbyHubVisibility();
        }

        private void RefreshLobbyHubVisibility()
        {
            if (_lobbyHubRoot == null) return;
            bool showHub = _lobbyHubAllowed && _topHeaderBar != null && _topHeaderBar.activeSelf && !HasOpenModal;
            _lobbyHubRoot.SetActive(showHub);
        }

        public void CloseAllModals()
        {
            CloseAllModalsInternal(true);
        }

        private void CloseAllModalsInternal(bool playCloseSound)
        {
            bool hadAnyOpen = HasOpenModal;
            if (_startupAuthGateModal != null) _startupAuthGateModal.SetActive(false);
            if (_battlePassModal != null) _battlePassModal.SetActive(false);
            if (_bpPreviewRig != null) _bpPreviewRig.SetStageActive(false);
            if (_storeModal != null) _storeModal.SetActive(false);
            if (_avatarModal != null) _avatarModal.SetActive(false);
            if (_leaderboardModal != null) _leaderboardModal.SetActive(false);
            if (_googleAuthModal != null) _googleAuthModal.SetActive(false);
            if (_callsignModal != null) _callsignModal.SetActive(false);
            if (_mergeConflictModal != null) _mergeConflictModal.SetActive(false);
            if (_careerProfileUi != null) _careerProfileUi.Close();
            else if (_careerProfileModal != null) _careerProfileModal.SetActive(false);
            SetHeaderBarVisible(true);
            RefreshLobbyHubVisibility();
            if (playCloseSound && hadAnyOpen)
            {
                Scorched.Audio.ScorchedAudioManager.Instance?.PlayUIClose();
            }
        }

        private void SetHeaderBarVisible(bool visible)
        {
            if (_topHeaderBar == null) return;
            if (_topHeaderCanvasGroup == null)
            {
                _topHeaderCanvasGroup = _topHeaderBar.GetComponent<CanvasGroup>();
                if (_topHeaderCanvasGroup == null)
                    _topHeaderCanvasGroup = _topHeaderBar.AddComponent<CanvasGroup>();
            }
            _topHeaderCanvasGroup.alpha = visible ? 1f : 0f;
            _topHeaderCanvasGroup.interactable = visible;
            _topHeaderCanvasGroup.blocksRaycasts = visible;
        }

        private void BuildCareerProfileView()
        {
            if (_careerProfileUi == null)
            {
                _careerProfileUi = gameObject.GetComponent<ScorchedCareerProfileUI>();
                if (_careerProfileUi == null)
                    _careerProfileUi = gameObject.AddComponent<ScorchedCareerProfileUI>();
            }
            _careerProfileModal = _careerProfileUi.Build(_overlayParent, _font);
        }

        public void OpenCareerProfileModal()
        {
            CloseAllModalsInternal(false);
            if (_careerProfileUi == null) BuildCareerProfileView();
            SetHeaderBarVisible(false);
            if (_careerProfileUi != null)
            {
                _careerProfileUi.Open(triggerCloudPull: true);
            }
            else if (_careerProfileModal != null)
            {
                _careerProfileModal.SetActive(true);
                _careerProfileModal.transform.SetAsLastSibling();
            }
            RefreshLobbyHubVisibility();
            Scorched.Audio.ScorchedAudioManager.Instance?.PlayUIOpen();
        }

        public void OpenStartupAuthGateModal()
        {
            CloseAllModalsInternal(false);
            MainMenuUIManager.Instance?.ReturnToMainMenuBackdropIfSubPanelOpen();
            if (_startupAuthGateModal != null)
            {
                _startupAuthGateModal.SetActive(true);
                _startupAuthGateModal.transform.SetAsLastSibling();
            }
            RefreshLobbyHubVisibility();
        }

        public void OpenBattlePassModal()
        {
            CloseAllModalsInternal(false);
            MainMenuUIManager.Instance?.ReturnToMainMenuBackdropIfSubPanelOpen();
            if (_battlePassModal != null)
            {
                _battlePassModal.SetActive(true);
                _battlePassModal.transform.SetAsLastSibling();
                _bpSelectedPreviewItem = null;
                if (_bpPreviewRig != null)
                {
                    _bpPreviewRig.SetStageActive(true);
                    _bpPreviewRig.ResetRotation();
                }
                RefreshBattlePassModal();
                Scorched.Audio.ScorchedAudioManager.Instance?.PlayUIOpen();
            }
            RefreshLobbyHubVisibility();
        }

        public void OpenStoreModal()
        {
            CloseAllModalsInternal(false);
            MainMenuUIManager.Instance?.ReturnToMainMenuBackdropIfSubPanelOpen();
            if (_storeModal != null)
            {
                _storeModal.SetActive(true);
                _storeModal.transform.SetAsLastSibling();
                RefreshStoreModal();
                Scorched.Audio.ScorchedAudioManager.Instance?.PlayUIOpen();
            }
            RefreshLobbyHubVisibility();
        }

        public void OpenAvatarCustomizerModal(int initialTab = 0)
        {
            CloseAllModalsInternal(false);
            MainMenuUIManager.Instance?.ReturnToMainMenuBackdropIfSubPanelOpen();
            _activeWardrobeTabIndex = Mathf.Clamp(initialTab, 0, 1);
            if (_avatarModal != null)
            {
                _avatarModal.SetActive(true);
                _avatarModal.transform.SetAsLastSibling();
                RefreshAvatarModal();
                Scorched.Audio.ScorchedAudioManager.Instance?.PlayUIOpen();
            }
            RefreshLobbyHubVisibility();
        }

        public void OpenLeaderboardModal()
        {
            CloseAllModalsInternal(false);
            MainMenuUIManager.Instance?.ReturnToMainMenuBackdropIfSubPanelOpen();
            if (_leaderboardModal != null)
            {
                _leaderboardModal.SetActive(true);
                _leaderboardModal.transform.SetAsLastSibling();
                RefreshLeaderboardModal();
                Scorched.Audio.ScorchedAudioManager.Instance?.PlayUIOpen();
            }
            RefreshLobbyHubVisibility();
        }

        public void OpenGoogleAuthModal(bool fromStartupGate = false)
        {
            CloseAllModalsInternal(false);
            _openedAuthFromStartupGate = fromStartupGate;
            MainMenuUIManager.Instance?.ReturnToMainMenuBackdropIfSubPanelOpen();
            if (_googleAuthModal != null)
            {
                _googleAuthModal.SetActive(true);
                _googleAuthModal.transform.SetAsLastSibling();
                Scorched.Audio.ScorchedAudioManager.Instance?.PlayUIOpen();
                var fb = ScorchedFirebaseManager.Instance;
                var p = fb?.CurrentProfile;
                bool signedIn = fb != null && fb.IsGoogleSignedIn;
                if (signedIn && p != null)
                {
                    if (_authEmailInput != null) _authEmailInput.text = p.googleEmail;
                    if (_authNameInput != null) _authNameInput.text = p.displayName;
                    if (_authModalStatusText != null)
                        _authModalStatusText.text = $"SIGNED IN AS {p.googleEmail} // CLICK LOGOUT TO SWITCH ACCOUNTS";
                }
                else
                {
                    if (_authEmailInput != null) _authEmailInput.text = "";
                    // Leave optional callsign empty unless already named in this session (never hardcode a default name!)
                    if (_authNameInput != null)
                    {
                        bool keepGuestName = fb != null && fb.HasChosenStartupAuthMode && p != null && p.hasCreatedCustomCallsign && !ScorchedFirebaseManager.IsPlaceholderCallsign(p.displayName);
                        _authNameInput.text = keepGuestName ? p.displayName : "";
                    }
                    if (_authModalStatusText != null)
                    {
                        _authModalStatusText.text = fromStartupGate
                            ? "ENTER YOUR GOOGLE EMAIL OR CLICK BROWSER OAUTH TO LOAD YOUR CLOUD ACCOUNT"
                            : "GUEST SESSION // LINK A GOOGLE ACCOUNT TO MERGE 100% OF YOUR PROGRESS";
                    }
                }
            }
            RefreshLobbyHubVisibility();
        }

        #region 1. Warzone Zone 1 Top Navigation Bar & Zones 2-5 Lobby Hub
        private void BuildTopOperativeHeaderBar()
        {
            _topHeaderBar = CreateUIObject("TopOperativeCloudHeader", _overlayParent);
            var rt = _topHeaderBar.GetComponent<RectTransform>();
            rt.anchorMin = new Vector2(0f, 1f);
            rt.anchorMax = new Vector2(1f, 1f);
            rt.pivot = new Vector2(0.5f, 1f);
            rt.anchoredPosition = Vector2.zero;
            rt.sizeDelta = new Vector2(0f, 68f);

            var bg = _topHeaderBar.AddComponent<Image>();
            bg.sprite = ProceduralUISprites.GetSolidWhiteSprite();
            bg.color = new Color(0.04f, 0.05f, 0.07f, 0.86f);
            bg.raycastTarget = true;

            var bottomLineGo = CreateUIObject("TopBarBottomHairline", _topHeaderBar.transform);
            var blRt = bottomLineGo.GetComponent<RectTransform>();
            blRt.anchorMin = new Vector2(0f, 0f);
            blRt.anchorMax = new Vector2(1f, 0f);
            blRt.pivot = new Vector2(0.5f, 0f);
            blRt.anchoredPosition = Vector2.zero;
            blRt.sizeDelta = new Vector2(0f, 1.5f);
            var blImg = bottomLineGo.AddComponent<Image>();
            blImg.color = new Color(1.00f, 0.72f, 0.18f, 0.42f);
            blImg.raycastTarget = false;

            // Left: Brand Mark
            var brand = CreateLabel("BrandTitle", _topHeaderBar.transform, "SCORCHED",
                20, FontStyle.Bold, TextAnchor.MiddleLeft, new Color(1.00f, 0.74f, 0.18f, 1f),
                new Vector2(28f, 4f), new Vector2(142f, 34f), new Vector2(0f, 0.5f));
            ApplySafeTextAndMask(_topHeaderBar, brand, 0f, 0f, 14, 22, false);

            CreateLabel("SeasonBadge", _topHeaderBar.transform, "S1 // DELUGE",
                9, FontStyle.Bold, TextAnchor.MiddleLeft, new Color(0.62f, 0.70f, 0.80f, 1f),
                new Vector2(28f, -15f), new Vector2(142f, 16f), new Vector2(0f, 0.5f));

            // 6 Frameless Warzone Navigation Tabs
            float tabX = 196f;
            float tabW = 116f;
            float tabGap = 6f;

            CreateFramelessNavTab("Tab_Deploy", "DEPLOY", tabX, tabW, true, () =>
            {
                CloseAllModals();
                MainMenuUIManager.Instance?.ReturnToMainMenuBackdropIfSubPanelOpen();
                RefreshLobbyHubVisibility();
            });
            tabX += tabW + tabGap;

            CreateFramelessNavTab("Tab_Rooms", "ROOMS", tabX, tabW, false, () =>
            {
                CloseAllModals();
                MainMenuUIManager.Instance?.OpenLobby();
            });
            tabX += tabW + tabGap;

            CreateFramelessNavTab("Tab_Operators", "OPERATORS", tabX, tabW + 8f, false, () => OpenAvatarCustomizerModal(0));
            tabX += tabW + 8f + tabGap;

            CreateFramelessNavTab("Tab_BattlePass", "BATTLE PASS", tabX, tabW + 14f, false, OpenBattlePassModal);
            tabX += tabW + 14f + tabGap;

            CreateFramelessNavTab("Tab_Store", "STORE", tabX, tabW - 14f, false, OpenStoreModal);
            tabX += tabW - 14f + tabGap;

            CreateFramelessNavTab("Tab_Ranks", "RANKS", tabX, tabW - 16f, false, OpenLeaderboardModal);

            // Right Utility Cluster: Quit | Settings | Profile Pill | Solar Credits | Google Cloud Auth
            float rightEdge = -24f;

            var quitBtn = CreateSkinnedButton("Btn_NavQuit", _topHeaderBar.transform, "✖",
                new Vector2(42f, 40f), "ui_btn_clean_tactical", new Color(1.0f, 0.56f, 0.56f),
                () => MainMenuUIManager.Instance?.ExecuteQuit());
            AnchorRightCenter(quitBtn.GetComponent<RectTransform>(), rightEdge);
            rightEdge -= 48f;

            var settingsBtn = CreateSkinnedButton("Btn_NavSettings", _topHeaderBar.transform, "⚙",
                new Vector2(42f, 40f), "ui_btn_clean_tactical", new Color(0.84f, 0.90f, 0.98f),
                () =>
                {
                    CloseAllModals();
                    MainMenuUIManager.Instance?.OpenSettings();
                });
            AnchorRightCenter(settingsBtn.GetComponent<RectTransform>(), rightEdge);
            rightEdge -= 52f;

            // Player Profile Pill
            var profilePill = CreateUIObject("HeaderProfilePill", _topHeaderBar.transform);
            var ppRt = profilePill.GetComponent<RectTransform>();
            AnchorRightCenter(ppRt, rightEdge);
            ppRt.sizeDelta = new Vector2(274f, 46f);
            var ppBg = profilePill.AddComponent<Image>();
            ApplySkinnedSprite(ppBg, "ui_btn_clean_tactical", Color.white);
            var ppBtn = profilePill.AddComponent<Button>();
            ppBtn.targetGraphic = ppBg;
            ppBtn.onClick.AddListener(OpenCareerProfileModal);

            var avGo = CreateUIObject("HeaderAvatarPortrait", profilePill.transform);
            var avRt = avGo.GetComponent<RectTransform>();
            avRt.anchorMin = new Vector2(0f, 0.5f);
            avRt.anchorMax = new Vector2(0f, 0.5f);
            avRt.pivot = new Vector2(0f, 0.5f);
            avRt.anchoredPosition = new Vector2(6f, 0f);
            avRt.sizeDelta = new Vector2(36f, 36f);
            _headerAvatarImg = avGo.AddComponent<Image>();
            _headerAvatarImg.sprite = ScorchedFirebaseManager.LoadAvatarSprite("avatar_default_01_nomad");
            _headerAvatarImg.preserveAspect = true;
            _headerAvatarImg.raycastTarget = false;

            _headerDisplayNameText = CreateLabel("OperativeName", profilePill.transform, "OPERATIVE",
                12, FontStyle.Bold, TextAnchor.MiddleLeft, Color.white,
                new Vector2(48f, 9f), new Vector2(180f, 18f), new Vector2(0f, 0.5f));
            ApplySafeTextAndMask(profilePill, _headerDisplayNameText, 4f, 1f, 9, 13, false);

            _headerRankTitleText = CreateLabel("RankTitle", profilePill.transform, "LVL 1 • SCAVENGER I",
                10, FontStyle.Bold, TextAnchor.MiddleLeft, new Color(1.00f, 0.78f, 0.24f, 1f),
                new Vector2(48f, -9f), new Vector2(180f, 16f), new Vector2(0f, 0.5f));
            ApplySafeTextAndMask(profilePill, _headerRankTitleText, 4f, 1f, 8, 10, false);

            var emGo = CreateUIObject("RankEmblem", profilePill.transform);
            var emRt = emGo.GetComponent<RectTransform>();
            emRt.anchorMin = new Vector2(1f, 0.5f);
            emRt.anchorMax = new Vector2(1f, 0.5f);
            emRt.pivot = new Vector2(1f, 0.5f);
            emRt.anchoredPosition = new Vector2(-6f, 0f);
            emRt.sizeDelta = new Vector2(32f, 32f);
            _headerRankEmblemImg = emGo.AddComponent<Image>();
            _headerRankEmblemImg.sprite = ScorchedFirebaseManager.LoadProgressionSprite("rank_1_scavenger");
            _headerRankEmblemImg.preserveAspect = true;
            _headerRankEmblemImg.raycastTarget = false;

            rightEdge -= (274f + 8f);

            // Solar Credits Pill
            var scPill = CreateUIObject("HeaderCreditsPill", _topHeaderBar.transform);
            var scRt = scPill.GetComponent<RectTransform>();
            AnchorRightCenter(scRt, rightEdge);
            scRt.sizeDelta = new Vector2(138f, 46f);
            var scBg = scPill.AddComponent<Image>();
            ApplySkinnedSprite(scBg, "ui_btn_clean_tactical", Color.white);
            var scBtn = scPill.AddComponent<Button>();
            scBtn.targetGraphic = scBg;
            scBtn.onClick.AddListener(OpenStoreModal);

            var scIconGo = CreateUIObject("SolarCreditsIcon3D", scPill.transform);
            var scIconRt = scIconGo.GetComponent<RectTransform>();
            scIconRt.anchorMin = new Vector2(0f, 0.5f);
            scIconRt.anchorMax = new Vector2(0f, 0.5f);
            scIconRt.pivot = new Vector2(0f, 0.5f);
            scIconRt.anchoredPosition = new Vector2(8f, 0f);
            scIconRt.sizeDelta = new Vector2(26f, 26f);
            _headerCreditsIcon = scIconGo.AddComponent<Image>();
            _headerCreditsIcon.sprite = ScorchedFirebaseManager.LoadCustomHudSprite("icon_solar_credits_3d");
            _headerCreditsIcon.preserveAspect = true;
            _headerCreditsIcon.raycastTarget = false;

            _headerCreditsValueText = CreateLabel("SolarCreditsValue", scPill.transform, "500 SC",
                12, FontStyle.Bold, TextAnchor.MiddleLeft, new Color(1.0f, 0.84f, 0.25f, 1f),
                new Vector2(38f, 0f), new Vector2(92f, 24f), new Vector2(0f, 0.5f));
            ApplySafeTextAndMask(scPill, _headerCreditsValueText, 2f, 1f, 9, 13, false);

            rightEdge -= (138f + 8f);

            // Google Auth Cloud Pill
            var authPill = CreateUIObject("HeaderCloudAuthPill", _topHeaderBar.transform);
            var authRt = authPill.GetComponent<RectTransform>();
            AnchorRightCenter(authRt, rightEdge);
            authRt.sizeDelta = new Vector2(154f, 46f);
            var authBg = authPill.AddComponent<Image>();
            ApplySkinnedSprite(authBg, "ui_btn_clean_tactical", Color.white);
            var authBtn = authPill.AddComponent<Button>();
            authBtn.targetGraphic = authBg;
            authBtn.onClick.AddListener(() => OpenGoogleAuthModal(false));

            _headerEmailSyncText = CreateLabel("OperativeEmailSync", authPill.transform, "[G] CLOUD LIVE",
                10, FontStyle.Bold, TextAnchor.MiddleCenter, new Color(0.45f, 0.96f, 0.72f, 1f),
                Vector2.zero, new Vector2(142f, 32f), new Vector2(0.5f, 0.5f));
            ApplySafeTextAndMask(authPill, _headerEmailSyncText, 6f, 4f, 8, 11, false);

            // Hidden legacy progress bar placeholders kept initialized for compatibility
            _headerLevelXpText = CreateLabel("HeaderXpSummaryHidden", _topHeaderBar.transform, "",
                9, FontStyle.Bold, TextAnchor.MiddleLeft, new Color(0.8f, 0.85f, 0.9f, 0f),
                new Vector2(28f, -26f), new Vector2(10f, 10f), new Vector2(0f, 0.5f));
            _headerLevelXpText.gameObject.SetActive(false);

            _headerToastBannerText = CreateLabel("ProgressionToastBanner", _topHeaderBar.transform, "",
                11, FontStyle.Bold, TextAnchor.MiddleCenter, new Color(1.0f, 0.84f, 0.25f, 1f),
                new Vector2(0f, -46f), new Vector2(860f, 20f), new Vector2(0.5f, 0.5f));
        }

        private void CreateFramelessNavTab(string name, string label, float xPos, float width, bool isActive, UnityEngine.Events.UnityAction onClick)
        {
            var go = CreateUIObject(name, _topHeaderBar.transform);
            var rt = go.GetComponent<RectTransform>();
            rt.anchorMin = new Vector2(0f, 0f);
            rt.anchorMax = new Vector2(0f, 1f);
            rt.pivot = new Vector2(0f, 0.5f);
            rt.anchoredPosition = new Vector2(xPos, 0f);
            rt.sizeDelta = new Vector2(width, 0f);

            var hitImg = go.AddComponent<Image>();
            hitImg.color = isActive ? new Color(1.00f, 0.72f, 0.18f, 0.10f) : new Color(1f, 1f, 1f, 0.004f);

            var btn = go.AddComponent<Button>();
            btn.targetGraphic = hitImg;
            var colors = btn.colors;
            colors.normalColor = Color.white;
            colors.highlightedColor = new Color(1.8f, 1.8f, 1.8f, 1f);
            colors.pressedColor = new Color(0.85f, 0.85f, 0.85f, 1f);
            btn.colors = colors;
            if (onClick != null) btn.onClick.AddListener(onClick);

            if (isActive)
            {
                var lineGo = CreateUIObject("ActiveUnderline", go.transform);
                var lRt = lineGo.GetComponent<RectTransform>();
                lRt.anchorMin = new Vector2(0.12f, 0f);
                lRt.anchorMax = new Vector2(0.88f, 0f);
                lRt.pivot = new Vector2(0.5f, 0f);
                lRt.anchoredPosition = Vector2.zero;
                lRt.sizeDelta = new Vector2(0f, 3f);
                var lImg = lineGo.AddComponent<Image>();
                lImg.color = new Color(1.00f, 0.74f, 0.18f, 1f);
                lImg.raycastTarget = false;
            }

            var txt = CreateLabel("TabLabel", go.transform, label, 12, FontStyle.Bold, TextAnchor.MiddleCenter,
                isActive ? new Color(1.00f, 0.86f, 0.36f, 1f) : new Color(0.84f, 0.88f, 0.94f, 1f),
                Vector2.zero, new Vector2(width - 10f, 32f), new Vector2(0.5f, 0.5f));
            ApplySafeTextAndMask(go, txt, 4f, 4f, 9, 13, false);
        }

        private static void AnchorRightCenter(RectTransform rt, float rightOffset)
        {
            rt.anchorMin = new Vector2(1f, 0.5f);
            rt.anchorMax = new Vector2(1f, 0.5f);
            rt.pivot = new Vector2(1f, 0.5f);
            rt.anchoredPosition = new Vector2(rightOffset, 0f);
        }

        private void BuildWarzoneLobbyHub()
        {
            _lobbyHubRoot = CreateUIObject("WarzoneLobbyHub", _overlayParent);
            var hubRt = _lobbyHubRoot.GetComponent<RectTransform>();
            hubRt.anchorMin = Vector2.zero;
            hubRt.anchorMax = Vector2.one;
            hubRt.sizeDelta = Vector2.zero;
            // Place hub behind modals & header bar so modals always overlay cleanly.
            _lobbyHubRoot.transform.SetSiblingIndex(0);

            // Center Overhead Operator Identification Float Tag (clearly above 3D Operator's head, below top header)
            var ovGo = CreateUIObject("OperatorOverheadTag", _lobbyHubRoot.transform);
            var ovRt = ovGo.GetComponent<RectTransform>();
            ovRt.anchorMin = new Vector2(0.5f, 0.5f);
            ovRt.anchorMax = new Vector2(0.5f, 0.5f);
            ovRt.pivot = new Vector2(0.5f, 0.5f);
            ovRt.anchoredPosition = new Vector2(0f, 392f);
            ovRt.sizeDelta = new Vector2(400f, 38f);
            var ovBg = ovGo.AddComponent<Image>();
            ovBg.color = new Color(0.04f, 0.05f, 0.07f, 0.78f);
            ovBg.raycastTarget = false;
            ovGo.AddComponent<RectMask2D>();

            var ovPip = CreateUIObject("AmberPip", ovGo.transform);
            var pipRt = ovPip.GetComponent<RectTransform>();
            pipRt.anchorMin = new Vector2(0f, 0f);
            pipRt.anchorMax = new Vector2(0f, 1f);
            pipRt.pivot = new Vector2(0f, 0.5f);
            pipRt.anchoredPosition = Vector2.zero;
            pipRt.sizeDelta = new Vector2(3f, 0f);
            ovPip.AddComponent<Image>().color = new Color(1.00f, 0.72f, 0.18f, 1f);

            var ovRankGo = CreateUIObject("OverheadRankIcon", ovGo.transform);
            var ovRankRt = ovRankGo.GetComponent<RectTransform>();
            ovRankRt.anchorMin = new Vector2(0f, 0.5f);
            ovRankRt.anchorMax = new Vector2(0f, 0.5f);
            ovRankRt.pivot = new Vector2(0f, 0.5f);
            ovRankRt.anchoredPosition = new Vector2(10f, 0f);
            ovRankRt.sizeDelta = new Vector2(24f, 24f);
            _hubOverheadRankImg = ovRankGo.AddComponent<Image>();
            _hubOverheadRankImg.preserveAspect = true;
            _hubOverheadRankImg.raycastTarget = false;

            _hubOverheadTagText = CreateLabel("OverheadTagText", ovGo.transform,
                "LVL 1  •  SCAVENGER I  •  OPERATIVE  •  ☁ LIVE",
                11, FontStyle.Bold, TextAnchor.MiddleLeft, Color.white,
                new Vector2(40f, 0f), new Vector2(350f, 30f), new Vector2(0f, 0.5f));
            ApplySafeTextAndMask(ovGo, _hubOverheadTagText, 4f, 2f, 8, 12, false);

            // ZONE 2: Mid-Left Faction Extraction Directives Card
            BuildZone2DirectivesCard();

            // ZONE 3: Mid-Lower-Right Climate Anomaly & Progression Boosts
            BuildZone3RightColumnCards();

            // ZONE 4: Bottom-Left Hero Deploy Card
            BuildZone4HeroDeployCard();

            // ZONE 5: Bottom-Center 4 Square Illustrated Mode Cards
            BuildZone5ModeCards();
        }

        private void BuildZone2DirectivesCard()
        {
            var card = CreateUIObject("Zone2_FactionDirectives", _lobbyHubRoot.transform);
            var rt = card.GetComponent<RectTransform>();
            rt.anchorMin = new Vector2(0f, 0.5f);
            rt.anchorMax = new Vector2(0f, 0.5f);
            rt.pivot = new Vector2(0f, 0.5f);
            rt.anchoredPosition = new Vector2(36f, 44f);
            rt.sizeDelta = new Vector2(356f, 286f);

            var bg = card.AddComponent<Image>();
            ApplySkinnedSprite(bg, "ui_panel_glass_charcoal", Color.white);
            card.AddComponent<RectMask2D>();

            CreateLabel("CardHeader", card.transform, "FACTION DIRECTIVES // DAILY OPS",
                12, FontStyle.Bold, TextAnchor.MiddleLeft, new Color(1.00f, 0.74f, 0.18f, 1f),
                new Vector2(16f, -14f), new Vector2(324f, 22f), new Vector2(0f, 1f));

            string[] directiveNames =
            {
                "EXTRACT FOOD RATIONS",
                "DELIVER CLEAN WATER",
                "SUPPLY BANDAGES & AMMO",
                "COMBAT ELIMINATIONS"
            };

            for (int i = 0; i < 4; i++)
            {
                float rowY = -44f - i * 51f;
                var rowGo = CreateUIObject($"DirectiveRow_{i}", card.transform);
                var rowRt = rowGo.GetComponent<RectTransform>();
                rowRt.anchorMin = new Vector2(0f, 1f);
                rowRt.anchorMax = new Vector2(1f, 1f);
                rowRt.pivot = new Vector2(0.5f, 1f);
                rowRt.anchoredPosition = new Vector2(0f, rowY);
                rowRt.sizeDelta = new Vector2(-28f, 44f);
                rowGo.AddComponent<RectMask2D>();

                var titleTxt = CreateLabel("DirTitle", rowGo.transform, directiveNames[i],
                    10, FontStyle.Bold, TextAnchor.MiddleLeft, new Color(0.88f, 0.92f, 0.96f, 1f),
                    new Vector2(0f, -4f), new Vector2(220f, 18f), new Vector2(0f, 1f));
                ApplySafeTextAndMask(rowGo, titleTxt, 0f, 0f, 8, 11, false);

                var progTxt = CreateLabel("DirProg", rowGo.transform, "0 / 10",
                    10, FontStyle.Bold, TextAnchor.MiddleRight, new Color(1.00f, 0.80f, 0.25f, 1f),
                    new Vector2(0f, -4f), new Vector2(96f, 18f), new Vector2(1f, 1f));
                _directiveProgressTexts[i] = progTxt;

                var barBg = CreateUIObject("BarBg", rowGo.transform);
                var barBgRt = barBg.GetComponent<RectTransform>();
                barBgRt.anchorMin = new Vector2(0f, 0f);
                barBgRt.anchorMax = new Vector2(1f, 0f);
                barBgRt.pivot = new Vector2(0f, 0f);
                barBgRt.anchoredPosition = new Vector2(0f, 6f);
                barBgRt.sizeDelta = new Vector2(0f, 8f);
                barBg.AddComponent<Image>().color = new Color(0.14f, 0.17f, 0.22f, 0.95f);

                var fillGo = CreateUIObject("BarFill", barBg.transform);
                var fillRt = fillGo.GetComponent<RectTransform>();
                fillRt.anchorMin = Vector2.zero;
                fillRt.anchorMax = new Vector2(0.1f, 1f);
                fillRt.sizeDelta = Vector2.zero;
                fillGo.AddComponent<Image>().color = new Color(1.00f, 0.72f, 0.18f, 1f);
                _directiveFillRts[i] = fillRt;
            }

            _directiveFooterText = CreateLabel("DirectiveFooter", card.transform,
                "BP TIER 1/50  •  1.00x XP ACTIVE",
                10, FontStyle.Bold, TextAnchor.MiddleLeft, new Color(0.55f, 0.92f, 0.74f, 1f),
                new Vector2(16f, 14f), new Vector2(324f, 20f), new Vector2(0f, 0f));
            ApplySafeTextAndMask(card, _directiveFooterText, 2f, 1f, 8, 11, false);
        }

        private void BuildZone3RightColumnCards()
        {
            // Climate Anomaly Protocol Card
            var anomalyCard = CreateUIObject("Zone3_ClimateAnomalyCard", _lobbyHubRoot.transform);
            var acRt = anomalyCard.GetComponent<RectTransform>();
            acRt.anchorMin = new Vector2(1f, 0.5f);
            acRt.anchorMax = new Vector2(1f, 0.5f);
            acRt.pivot = new Vector2(1f, 0.5f);
            acRt.anchoredPosition = new Vector2(-36f, 94f);
            acRt.sizeDelta = new Vector2(316f, 134f);

            var acBg = anomalyCard.AddComponent<Image>();
            ApplySkinnedSprite(acBg, "ui_panel_glass_charcoal", Color.white);
            anomalyCard.AddComponent<RectMask2D>();

            CreateLabel("CardLabel", anomalyCard.transform, "CLIMATE ANOMALY PROTOCOL",
                10, FontStyle.Bold, TextAnchor.MiddleLeft, new Color(0.68f, 0.74f, 0.82f, 1f),
                new Vector2(16f, -12f), new Vector2(284f, 18f), new Vector2(0f, 1f));

            _hubAnomalyModeText = CreateLabel("AnomalyModeText", anomalyCard.transform, "SOLAR DROUGHT",
                16, FontStyle.Bold, TextAnchor.MiddleLeft, new Color(1.00f, 0.74f, 0.18f, 1f),
                new Vector2(16f, -34f), new Vector2(284f, 24f), new Vector2(0f, 1f));

            _hubAnomalySubText = CreateLabel("AnomalySubText", anomalyCard.transform,
                "Scorching Heatwaves • Dehydration Surge",
                10, FontStyle.Normal, TextAnchor.MiddleLeft, new Color(0.80f, 0.85f, 0.90f, 1f),
                new Vector2(16f, -58f), new Vector2(284f, 20f), new Vector2(0f, 1f));
            ApplySafeTextAndMask(anomalyCard, _hubAnomalySubText, 2f, 1f, 8, 10, false);

            var cycleBtn = CreateSkinnedButton("Btn_CycleWeatherProtocol", anomalyCard.transform,
                "CYCLE WEATHER ANOMALY ↻", new Vector2(284f, 34f), "ui_btn_clean_tactical",
                Color.white, () => MainMenuUIManager.Instance?.CycleWeatherProtocolFromLobby());
            _hubCycleWeatherBtn = cycleBtn;
            var cbRt = cycleBtn.GetComponent<RectTransform>();
            cbRt.anchorMin = new Vector2(0.5f, 0f);
            cbRt.anchorMax = new Vector2(0.5f, 0f);
            cbRt.pivot = new Vector2(0.5f, 0f);
            cbRt.anchoredPosition = new Vector2(0f, 12f);

            // Progression Boosts Card
            var boostCard = CreateUIObject("Zone3_ProgressionBoostCard", _lobbyHubRoot.transform);
            var bcRt = boostCard.GetComponent<RectTransform>();
            bcRt.anchorMin = new Vector2(1f, 0.5f);
            bcRt.anchorMax = new Vector2(1f, 0.5f);
            bcRt.pivot = new Vector2(1f, 0.5f);
            bcRt.anchoredPosition = new Vector2(-36f, -56f);
            bcRt.sizeDelta = new Vector2(316f, 138f);

            var bcBg = boostCard.AddComponent<Image>();
            ApplySkinnedSprite(bcBg, "ui_panel_glass_charcoal", Color.white);
            boostCard.AddComponent<RectMask2D>();

            CreateLabel("BoostHeader", boostCard.transform, "SEASON 01 // PROGRESSION",
                10, FontStyle.Bold, TextAnchor.MiddleLeft, new Color(0.68f, 0.74f, 0.82f, 1f),
                new Vector2(16f, -12f), new Vector2(284f, 18f), new Vector2(0f, 1f));

            _hubBoostRankText = CreateLabel("BoostRankText", boostCard.transform, "SCAVENGER I (100 RP)",
                15, FontStyle.Bold, TextAnchor.MiddleLeft, Color.white,
                new Vector2(16f, -34f), new Vector2(284f, 22f), new Vector2(0f, 1f));

            _hubBoostMultiplierText = CreateLabel("BoostMultiText", boostCard.transform,
                "1.00x XP RATE • TIER 1/50",
                10, FontStyle.Bold, TextAnchor.MiddleLeft, new Color(0.45f, 0.96f, 0.72f, 1f),
                new Vector2(16f, -58f), new Vector2(284f, 20f), new Vector2(0f, 1f));

            var bpBtn = CreateSkinnedButton("Btn_OpenPassFromHub", boostCard.transform,
                "OPEN BATTLE PASS [50 TIERS]", new Vector2(284f, 34f), "ui_btn_clean_amber_cta",
                Color.white, OpenBattlePassModal);
            var bpRt = bpBtn.GetComponent<RectTransform>();
            bpRt.anchorMin = new Vector2(0.5f, 0f);
            bpRt.anchorMax = new Vector2(0.5f, 0f);
            bpRt.pivot = new Vector2(0.5f, 0f);
            bpRt.anchoredPosition = new Vector2(0f, 12f);
        }

        private void BuildZone4HeroDeployCard()
        {
            var container = CreateUIObject("Zone4_HeroDeployContainer", _lobbyHubRoot.transform);
            var cRt = container.GetComponent<RectTransform>();
            cRt.anchorMin = new Vector2(0f, 0f);
            cRt.anchorMax = new Vector2(0f, 0f);
            cRt.pivot = new Vector2(0f, 0f);
            cRt.anchoredPosition = new Vector2(36f, 34f);
            cRt.sizeDelta = new Vector2(356f, 168f);

            // Hero Launch CTA
            var heroGo = CreateUIObject("Btn_HeroDeployToZone", container.transform);
            var hRt = heroGo.GetComponent<RectTransform>();
            hRt.anchorMin = new Vector2(0.5f, 1f);
            hRt.anchorMax = new Vector2(0.5f, 1f);
            hRt.pivot = new Vector2(0.5f, 1f);
            hRt.anchoredPosition = Vector2.zero;
            hRt.sizeDelta = new Vector2(356f, 118f);

            var hImg = heroGo.AddComponent<Image>();
            ApplySkinnedSprite(hImg, "ui_btn_hero_deploy", Color.white);
            heroGo.AddComponent<RectMask2D>();

            var heroBtn = heroGo.AddComponent<Button>();
            heroBtn.targetGraphic = hImg;
            var colors = heroBtn.colors;
            colors.normalColor = Color.white;
            colors.highlightedColor = new Color(1.14f, 1.14f, 1.14f, 1f);
            colors.pressedColor = new Color(0.84f, 0.84f, 0.84f, 1f);
            heroBtn.colors = colors;
            heroBtn.onClick.AddListener(() =>
            {
                CloseAllModals();
                MainMenuUIManager.Instance?.OpenCreateRoom();
            });

            var hTitle = CreateLabel("HeroTitle", heroGo.transform, "▶  DEPLOY TO ZONE",
                22, FontStyle.Bold, TextAnchor.MiddleLeft, Color.white,
                new Vector2(20f, -18f), new Vector2(316f, 34f), new Vector2(0f, 1f));
            ApplySafeTextAndMask(heroGo, hTitle, 4f, 1f, 16, 23, false);

            _hubDeploySubText = CreateLabel("HeroSub", heroGo.transform,
                "SOLO FREE FOR ALL • SOLAR DROUGHT • MAX 4",
                10, FontStyle.Bold, TextAnchor.MiddleLeft, new Color(1.00f, 0.78f, 0.24f, 1f),
                new Vector2(20f, -54f), new Vector2(316f, 20f), new Vector2(0f, 1f));
            ApplySafeTextAndMask(heroGo, _hubDeploySubText, 4f, 1f, 8, 11, false);

            CreateLabel("HeroHint", heroGo.transform,
                "HOST LOCAL LAN (0.0.0.0) OR ONLINE RELAY →",
                9, FontStyle.Bold, TextAnchor.MiddleLeft, new Color(0.76f, 0.82f, 0.90f, 1f),
                new Vector2(20f, -78f), new Vector2(316f, 20f), new Vector2(0f, 1f));

            // Secondary Strip: Find / Join Operations
            var joinBtn = CreateSkinnedButton("Btn_JoinOperationsStrip", container.transform,
                "◈  JOIN OPERATION / SERVER BROWSER", new Vector2(356f, 40f), "ui_btn_clean_tactical",
                new Color(0.92f, 0.95f, 1.0f), () =>
                {
                    CloseAllModals();
                    MainMenuUIManager.Instance?.OpenLobby();
                });
            var jRt = joinBtn.GetComponent<RectTransform>();
            jRt.anchorMin = new Vector2(0.5f, 0f);
            jRt.anchorMax = new Vector2(0.5f, 0f);
            jRt.pivot = new Vector2(0.5f, 0f);
            jRt.anchoredPosition = Vector2.zero;
        }

        private void BuildZone5ModeCards()
        {
            var container = CreateUIObject("Zone5_EngagementProtocols", _lobbyHubRoot.transform);
            var cRt = container.GetComponent<RectTransform>();
            cRt.anchorMin = new Vector2(0.5f, 0f);
            cRt.anchorMax = new Vector2(0.5f, 0f);
            cRt.pivot = new Vector2(0.5f, 0f);
            cRt.anchoredPosition = new Vector2(0f, 34f);
            cRt.sizeDelta = new Vector2(636f, 178f);

            CreateLabel("ProtocolSectionTitle", container.transform, "SELECT ENGAGEMENT PROTOCOL",
                11, FontStyle.Bold, TextAnchor.MiddleLeft, new Color(1.00f, 0.74f, 0.18f, 1f),
                new Vector2(0f, 0f), new Vector2(360f, 22f), new Vector2(0f, 1f));

            string[] spriteNames =
            {
                "card_mode_1_ffa",
                "card_mode_2_ranked_ffa",
                "card_mode_3_pve",
                "card_mode_4_custom_room"
            };
            string[] titles = { "FFA", "RANKED FFA", "PVE", "CUSTOM ROOM" };
            string[] subs =
            {
                "Free For All • Max 8",
                "Competitive • Ranked XP",
                "Co-op Survival • No PvP",
                "Private Ops • LAN & Relay"
            };

            float cardSize = 148f;
            float gap = 14f;

            for (int i = 0; i < 4; i++)
            {
                int idx = i;
                var cardGo = CreateUIObject($"ModeCard_{i}", container.transform);
                var rt = cardGo.GetComponent<RectTransform>();
                rt.anchorMin = new Vector2(0f, 0f);
                rt.anchorMax = new Vector2(0f, 0f);
                rt.pivot = new Vector2(0f, 0f);
                rt.anchoredPosition = new Vector2(i * (cardSize + gap), 0f);
                rt.sizeDelta = new Vector2(cardSize, cardSize);

                var bg = cardGo.AddComponent<Image>();
                ApplySkinnedSprite(bg, spriteNames[i], Color.white);
                bg.type = Image.Type.Simple;
                cardGo.AddComponent<RectMask2D>();
                _modeCardBgs[i] = bg;

                var outline = cardGo.AddComponent<Outline>();
                outline.effectColor = new Color(1.00f, 0.74f, 0.18f, idx == 0 ? 0.95f : 0f);
                outline.effectDistance = new Vector2(2f, -2f);

                // Selection indicator bar on top edge
                var topAccentGo = CreateUIObject("SelectionHighlight", cardGo.transform);
                var taRt = topAccentGo.GetComponent<RectTransform>();
                taRt.anchorMin = new Vector2(0f, 1f);
                taRt.anchorMax = new Vector2(1f, 1f);
                taRt.pivot = new Vector2(0.5f, 1f);
                taRt.anchoredPosition = Vector2.zero;
                taRt.sizeDelta = new Vector2(0f, 4f);
                var taImg = topAccentGo.AddComponent<Image>();
                taImg.color = new Color(1.00f, 0.74f, 0.18f, idx == 0 ? 1f : 0f);
                taImg.raycastTarget = false;
                _modeCardOutlines[i] = taImg;

                var btn = cardGo.AddComponent<Button>();
                btn.targetGraphic = bg;
                var colors = btn.colors;
                colors.normalColor = Color.white;
                colors.highlightedColor = new Color(1.16f, 1.16f, 1.16f, 1f);
                colors.pressedColor = new Color(0.84f, 0.84f, 0.84f, 1f);
                btn.colors = colors;
                btn.onClick.AddListener(() => OnClickModeCard(idx));

                var titleTxt = CreateLabel("ModeTitle", cardGo.transform, titles[i],
                    12, FontStyle.Bold, TextAnchor.MiddleLeft, Color.white,
                    new Vector2(12f, 24f), new Vector2(cardSize - 20f, 20f), new Vector2(0f, 0f));
                ApplySafeTextAndMask(cardGo, titleTxt, 2f, 1f, 9, 13, false);
                _modeCardTitles[i] = titleTxt;

                var subTxt = CreateLabel("ModeSub", cardGo.transform, subs[i],
                    9, FontStyle.Bold, TextAnchor.MiddleLeft, new Color(0.78f, 0.85f, 0.92f, 1f),
                    new Vector2(12f, 8f), new Vector2(cardSize - 20f, 16f), new Vector2(0f, 0f));
                ApplySafeTextAndMask(cardGo, subTxt, 2f, 1f, 8, 10, false);
                _modeCardSubs[i] = subTxt;

                if (i == 2)
                {
                    // Full-card tactical LOCKED shroud over PVE card when locked
                    _pveCardLockOverlay = CreateUIObject("ModeCardLockOverlay", cardGo.transform);
                    var lockRt = _pveCardLockOverlay.GetComponent<RectTransform>();
                    lockRt.anchorMin = Vector2.zero;
                    lockRt.anchorMax = Vector2.one;
                    lockRt.offsetMin = Vector2.zero;
                    lockRt.offsetMax = Vector2.zero;

                    var shroudImg = _pveCardLockOverlay.AddComponent<Image>();
                    shroudImg.color = new Color(0.06f, 0.03f, 0.04f, 0.68f);
                    shroudImg.raycastTarget = false;

                    var lockBorder = _pveCardLockOverlay.AddComponent<Outline>();
                    lockBorder.effectColor = new Color(0.95f, 0.26f, 0.20f, 0.90f);
                    lockBorder.effectDistance = new Vector2(1.5f, -1.5f);

                    // Top-right LOCKED pill badge
                    var topPillGo = CreateUIObject("LockedTopPill", _pveCardLockOverlay.transform);
                    var tpRt = topPillGo.GetComponent<RectTransform>();
                    tpRt.anchorMin = new Vector2(1f, 1f);
                    tpRt.anchorMax = new Vector2(1f, 1f);
                    tpRt.pivot = new Vector2(1f, 1f);
                    tpRt.anchoredPosition = new Vector2(-8f, -8f);
                    tpRt.sizeDelta = new Vector2(64f, 18f);
                    var tpBg = topPillGo.AddComponent<Image>();
                    tpBg.color = new Color(0.86f, 0.16f, 0.14f, 0.98f);
                    tpBg.raycastTarget = false;
                    CreateLabel("LockedPillLabel", topPillGo.transform, "LOCKED",
                        9, FontStyle.Bold, TextAnchor.MiddleCenter, Color.white,
                        Vector2.zero, new Vector2(64f, 18f), new Vector2(0.5f, 0.5f));

                    // Centered procedural Padlock Icon
                    var iconGo = CreateUIObject("PadlockIcon", _pveCardLockOverlay.transform);
                    var icRt = iconGo.GetComponent<RectTransform>();
                    icRt.anchorMin = new Vector2(0.5f, 0.5f);
                    icRt.anchorMax = new Vector2(0.5f, 0.5f);
                    icRt.pivot = new Vector2(0.5f, 0.5f);
                    icRt.anchoredPosition = new Vector2(0f, 22f);
                    icRt.sizeDelta = new Vector2(34f, 34f);
                    var icImg = iconGo.AddComponent<Image>();
                    icImg.sprite = GetPadlockIconSprite();
                    icImg.color = new Color(1.0f, 0.50f, 0.34f, 1f);
                    icImg.preserveAspect = true;
                    icImg.raycastTarget = false;

                    // Requirement banner strip across middle
                    var reqBannerGo = CreateUIObject("LockReqBanner", _pveCardLockOverlay.transform);
                    var rbRt = reqBannerGo.GetComponent<RectTransform>();
                    rbRt.anchorMin = new Vector2(0f, 0.5f);
                    rbRt.anchorMax = new Vector2(1f, 0.5f);
                    rbRt.pivot = new Vector2(0.5f, 0.5f);
                    rbRt.anchoredPosition = new Vector2(0f, -6f);
                    rbRt.sizeDelta = new Vector2(-12f, 20f);
                    var rbBg = reqBannerGo.AddComponent<Image>();
                    rbBg.color = new Color(0.20f, 0.05f, 0.05f, 0.96f);
                    rbBg.raycastTarget = false;
                    var rbOut = reqBannerGo.AddComponent<Outline>();
                    rbOut.effectColor = new Color(0.95f, 0.34f, 0.24f, 0.75f);
                    rbOut.effectDistance = new Vector2(1f, -1f);

                    _pveCardLockReqText = CreateLabel("LockReqText", reqBannerGo.transform, "5 DROUGHT + 1 MONSOON",
                        8, FontStyle.Bold, TextAnchor.MiddleCenter, new Color(1.0f, 0.80f, 0.64f, 1f),
                        Vector2.zero, new Vector2(cardSize - 18f, 20f), new Vector2(0.5f, 0.5f));

                    // Keep bottom card title ("PVE [LOCKED]") and subtitle above the shroud so they remain 100% readable!
                    titleTxt.transform.SetAsLastSibling();
                    subTxt.transform.SetAsLastSibling();
                }
            }
        }

        private void OnClickModeCard(int idx)
        {
            var fb = ScorchedFirebaseManager.Instance;
            if (idx == 2 && fb != null && !fb.IsPveModeUnlocked())
            {
                fb.NotifyLockedModeToast(fb.GetPveLockRequirementText());
                RefreshLobbyHubData();
                return;
            }
            for (int i = 0; i < _modeCardOutlines.Length; i++)
            {
                if (_modeCardOutlines[i] != null)
                {
                    _modeCardOutlines[i].color = new Color(1.00f, 0.74f, 0.18f, i == idx ? 1f : 0f);
                }

                var cardTransform = _modeCardOutlines[i] != null ? _modeCardOutlines[i].transform.parent : null;
                var outline = cardTransform != null ? cardTransform.GetComponent<Outline>() : null;
                if (outline != null)
                {
                    outline.effectColor = new Color(1.00f, 0.74f, 0.18f, i == idx ? 0.95f : 0f);
                }
            }

            if (idx == 0)
            {
                MainMenuUIManager.Instance?.SelectQuickPresetFromLobby(Scorched.Combat.GameMode.FreeForAll, 8, false);
            }
            else if (idx == 1)
            {
                MainMenuUIManager.Instance?.SelectQuickPresetFromLobby(Scorched.Combat.GameMode.RankedFreeForAll, 8, false);
            }
            else if (idx == 2)
            {
                MainMenuUIManager.Instance?.SelectQuickPresetFromLobby(Scorched.Combat.GameMode.PvE, 4, false);
            }
            else
            {
                CloseAllModals();
                MainMenuUIManager.Instance?.OpenCreateRoom();
                return;
            }

            RefreshLobbyHubData();
        }
        #endregion

        #region 2. 50-Tier Dual-Track Battle Pass Modal (ui_panel_obsidian_frame + ui_card_bp_*)
        private void BuildBattlePassModal()
        {
            _battlePassModal = CreateModalWindow("Modal_BattlePassS1", new Vector2(1660f, 690f),
                "// SEASON 1 BATTLE PASS: SUPER EL NIÑO (50 TIERS)", out Transform contentRoot);

            var badgeGo = CreateUIObject("BlackCellBadge", contentRoot);
            var badgeRt = badgeGo.GetComponent<RectTransform>();
            badgeRt.anchorMin = new Vector2(0f, 1f);
            badgeRt.anchorMax = new Vector2(0f, 1f);
            badgeRt.pivot = new Vector2(0f, 1f);
            badgeRt.anchoredPosition = new Vector2(26f, -16f);
            badgeRt.sizeDelta = new Vector2(44f, 44f);
            var badgeImg = badgeGo.AddComponent<Image>();
            badgeImg.sprite = ScorchedFirebaseManager.LoadProgressionSprite("icon_premium_pass_badge");
            badgeImg.preserveAspect = true;

            var bpHdrTr = contentRoot.Find("ModalHeaderTitle");
            if (bpHdrTr != null)
            {
                var bpHdrRt = bpHdrTr.GetComponent<RectTransform>();
                if (bpHdrRt != null) bpHdrRt.sizeDelta = new Vector2(580f, 26f);
            }

            _bpHeaderStatusText = CreateLabel("BpStatusText", contentRoot,
                "FREE TRACK + EL NIÑO BLACKCELL PREMIUM • CLICK ANY COSMETIC TO PREVIEW ON OPERATOR",
                11, FontStyle.Bold, TextAnchor.MiddleLeft, new Color(0.82f, 0.88f, 0.94f, 1f),
                new Vector2(78f, -48f), new Vector2(600f, 22f), new Vector2(0f, 1f));
            ApplySafeTextAndMask(contentRoot.gameObject, _bpHeaderStatusText, 2f, 1f, 8, 11, false);

            // Unlock Premium Pass Button (aligned within left 1230px track area)
            _bpUnlockPremiumBtn = CreateSkinnedButton("Btn_UnlockPremiumPass", contentRoot,
                "UNLOCK BLACKCELL PASS (1,000 SC)", new Vector2(290f, 40f), "ui_btn_clean_amber_cta",
                Color.white, OnClickUnlockPremiumPass);
            var upRt = _bpUnlockPremiumBtn.GetComponent<RectTransform>();
            upRt.anchorMin = new Vector2(0f, 1f);
            upRt.anchorMax = new Vector2(0f, 1f);
            upRt.pivot = new Vector2(0f, 1f);
            upRt.anchoredPosition = new Vector2(695f, -22f);
            _bpUnlockPremiumBtnText = _bpUnlockPremiumBtn.GetComponentInChildren<Text>();

            // +1 Tier Instant Skip Button
            var tierSkipBtn = CreateSkinnedButton("Btn_BuyBattlePassTier", contentRoot,
                "+1 TIER (+300 BP-XP / 150 SC)", new Vector2(215f, 40f), "ui_btn_clean_tactical",
                new Color(0.65f, 1.0f, 0.82f), OnClickSkipBattlePassTier);
            var tsRt = tierSkipBtn.GetComponent<RectTransform>();
            tsRt.anchorMin = new Vector2(0f, 1f);
            tsRt.anchorMax = new Vector2(0f, 1f);
            tsRt.pivot = new Vector2(0f, 1f);
            tsRt.anchoredPosition = new Vector2(998f, -22f);

            // Track Labels
            CreateTrackSideBanner(contentRoot, "FREE\nSURVIVOR\nTRACK", -96f, "ui_panel_glass_charcoal", new Color(0.65f, 0.92f, 1.0f));
            CreateTrackSideBanner(contentRoot, "EL NIÑO\nBLACKCELL\nPREMIUM", -346f, "ui_panel_glass_charcoal", new Color(1.0f, 0.82f, 0.25f));

            // Free Row Container (10 cards per page)
            var freeRowGo = CreateUIObject("FreeTrackRow", contentRoot);
            var freeRt = freeRowGo.GetComponent<RectTransform>();
            freeRt.anchorMin = new Vector2(0f, 1f);
            freeRt.anchorMax = new Vector2(0f, 1f);
            freeRt.pivot = new Vector2(0f, 1f);
            freeRt.anchoredPosition = new Vector2(150f, -96f);
            freeRt.sizeDelta = new Vector2(1075f, 232f);
            _bpFreeRowContainer = freeRowGo.transform;

            // Premium Row Container (10 cards per page)
            var premRowGo = CreateUIObject("PremiumTrackRow", contentRoot);
            var premRt = premRowGo.GetComponent<RectTransform>();
            premRt.anchorMin = new Vector2(0f, 1f);
            premRt.anchorMax = new Vector2(0f, 1f);
            premRt.pivot = new Vector2(0f, 1f);
            premRt.anchoredPosition = new Vector2(150f, -346f);
            premRt.sizeDelta = new Vector2(1075f, 232f);
            _bpPremiumRowContainer = premRowGo.transform;

            // Pagination Bar centered under left 10-card track
            var prevBtn = CreateSkinnedButton("Btn_PrevBpPage", contentRoot, "< PREV 10 TIERS", new Vector2(185f, 38f),
                "ui_btn_clean_tactical", Color.white, () =>
                {
                    _currentBpPage = Mathf.Max(0, _currentBpPage - 1);
                    RefreshBattlePassModal();
                });
            var prevRt = prevBtn.GetComponent<RectTransform>();
            prevRt.anchorMin = new Vector2(0f, 0f);
            prevRt.anchorMax = new Vector2(0f, 0f);
            prevRt.pivot = new Vector2(0.5f, 0f);
            prevRt.anchoredPosition = new Vector2(447f, 22f);

            _bpPageLabelText = CreateLabel("BpPageLabel", contentRoot, "DISPLAYING TIERS 1 – 10 OF 50",
                13, FontStyle.Bold, TextAnchor.MiddleCenter, new Color(1.0f, 0.80f, 0.25f, 1f),
                new Vector2(687f, 24f), new Vector2(280f, 34f), new Vector2(0f, 0f));
            var pageLblRt = _bpPageLabelText.GetComponent<RectTransform>();
            if (pageLblRt != null)
            {
                pageLblRt.pivot = new Vector2(0.5f, 0f);
                pageLblRt.anchoredPosition = new Vector2(687f, 24f);
            }

            var nextBtn = CreateSkinnedButton("Btn_NextBpPage", contentRoot, "NEXT 10 TIERS >", new Vector2(185f, 38f),
                "ui_btn_clean_tactical", Color.white, () =>
                {
                    _currentBpPage = Mathf.Min(4, _currentBpPage + 1);
                    RefreshBattlePassModal();
                });
            var nextRt = nextBtn.GetComponent<RectTransform>();
            nextRt.anchorMin = new Vector2(0f, 0f);
            nextRt.anchorMax = new Vector2(0f, 0f);
            nextRt.pivot = new Vector2(0.5f, 0f);
            nextRt.anchoredPosition = new Vector2(927f, 22f);

            // Right-Side 3D Character Cosmetic Preview Panel
            BuildBattlePassCharacterPreviewPanel(contentRoot);

            _battlePassModal.SetActive(false);
        }

        private void BuildBattlePassCharacterPreviewPanel(Transform contentRoot)
        {
            var panelGo = CreateUIObject("Panel_BpCharacterPreview", contentRoot);
            var pRt = panelGo.GetComponent<RectTransform>();
            pRt.anchorMin = new Vector2(1f, 1f);
            pRt.anchorMax = new Vector2(1f, 1f);
            pRt.pivot = new Vector2(1f, 1f);
            pRt.anchoredPosition = new Vector2(-24f, -76f);
            pRt.sizeDelta = new Vector2(390f, 588f);

            var panelBg = panelGo.AddComponent<Image>();
            ApplySkinnedSprite(panelBg, "ui_panel_glass_charcoal", new Color(0.95f, 0.96f, 1.0f, 0.98f));
            panelGo.AddComponent<RectMask2D>();

            var hdr = CreateLabel("PreviewHdr", panelGo.transform, "// OPERATOR PREVIEW",
                12, FontStyle.Bold, TextAnchor.MiddleLeft, new Color(1.0f, 0.78f, 0.22f, 1f),
                new Vector2(14f, -12f), new Vector2(220f, 24f), new Vector2(0f, 1f));

            var zoomBtn = CreateSkinnedButton("Btn_BpPreviewZoom", panelGo.transform, "CLOSE-UP",
                new Vector2(118f, 28f), "ui_btn_clean_tactical", new Color(0.80f, 0.92f, 1.0f), () =>
                {
                    if (_bpPreviewRig != null)
                    {
                        _bpPreviewRig.ToggleCloseUpMode();
                        RefreshBattlePassPreviewPanel();
                    }
                });
            var zRt = zoomBtn.GetComponent<RectTransform>();
            zRt.anchorMin = new Vector2(1f, 1f);
            zRt.anchorMax = new Vector2(1f, 1f);
            zRt.pivot = new Vector2(1f, 1f);
            zRt.anchoredPosition = new Vector2(-12f, -10f);
            _bpPreviewZoomBtnText = zoomBtn.GetComponentInChildren<Text>();

            // 3D RenderTexture Viewport
            var vpGo = CreateUIObject("BpPreviewViewport", panelGo.transform);
            var vpRt = vpGo.GetComponent<RectTransform>();
            vpRt.anchorMin = new Vector2(0.5f, 1f);
            vpRt.anchorMax = new Vector2(0.5f, 1f);
            vpRt.pivot = new Vector2(0.5f, 1f);
            vpRt.anchoredPosition = new Vector2(0f, -46f);
            vpRt.sizeDelta = new Vector2(366f, 376f);

            var rawImg = vpGo.AddComponent<RawImage>();
            rawImg.color = Color.white;
            _bpPreviewRig = vpGo.AddComponent<BattlePassCharacterPreviewRig>();
            _bpPreviewRig.Initialize(rawImg);

            CreateLabel("DragHint", vpGo.transform, "◀ DRAG TO ROTATE ▶",
                10, FontStyle.Bold, TextAnchor.MiddleCenter, new Color(0.82f, 0.88f, 0.95f, 0.75f),
                new Vector2(0f, 8f), new Vector2(180f, 18f), new Vector2(0.5f, 0f));

            // Previewed Cosmetic Info Bar
            var badgeGo = CreateUIObject("PreviewItemBadge", panelGo.transform);
            var bRt = badgeGo.GetComponent<RectTransform>();
            bRt.anchorMin = new Vector2(0f, 1f);
            bRt.anchorMax = new Vector2(0f, 1f);
            bRt.pivot = new Vector2(0f, 1f);
            bRt.anchoredPosition = new Vector2(14f, -434f);
            bRt.sizeDelta = new Vector2(52f, 52f);
            _bpPreviewBadgeImg = badgeGo.AddComponent<Image>();
            _bpPreviewBadgeImg.preserveAspect = true;
            _bpPreviewBadgeImg.enabled = false;

            _bpPreviewTitleText = CreateLabel("PreviewItemTitle", panelGo.transform, "CURRENT OPERATOR LOADOUT",
                13, FontStyle.Bold, TextAnchor.MiddleLeft, Color.white,
                new Vector2(74f, -432f), new Vector2(302f, 26f), new Vector2(0f, 1f));
            ApplySafeTextAndMask(panelGo, _bpPreviewTitleText, 2f, 1f, 9, 13, false);

            _bpPreviewMetaText = CreateLabel("PreviewItemMeta", panelGo.transform, "CLICK ANY BATTLE PASS ITEM TO PREVIEW",
                10, FontStyle.Bold, TextAnchor.UpperLeft, new Color(0.75f, 0.84f, 0.92f, 1f),
                new Vector2(74f, -458f), new Vector2(302f, 38f), new Vector2(0f, 1f));
            ApplySafeTextAndMask(panelGo, _bpPreviewMetaText, 2f, 1f, 8, 10, true);

            // Bottom Action Buttons
            _bpPreviewActionBtn = CreateSkinnedButton("Btn_BpPreviewAction", panelGo.transform,
                "UNLOCK BLACKCELL", new Vector2(236f, 38f), "ui_btn_clean_amber_cta", Color.white, OnClickPreviewPanelAction);
            var paRt = _bpPreviewActionBtn.GetComponent<RectTransform>();
            paRt.anchorMin = new Vector2(0f, 0f);
            paRt.anchorMax = new Vector2(0f, 0f);
            paRt.pivot = new Vector2(0f, 0f);
            paRt.anchoredPosition = new Vector2(14f, 14f);
            _bpPreviewActionBtnText = _bpPreviewActionBtn.GetComponentInChildren<Text>();

            var resetBtn = CreateSkinnedButton("Btn_BpPreviewReset", panelGo.transform,
                "RESET VIEW", new Vector2(116f, 38f), "ui_btn_clean_tactical", Color.white, () =>
                {
                    _bpSelectedPreviewItem = null;
                    if (_bpPreviewRig != null)
                    {
                        _bpPreviewRig.ResetRotation();
                    }
                    RefreshBattlePassModal();
                });
            var rRt = resetBtn.GetComponent<RectTransform>();
            rRt.anchorMin = new Vector2(1f, 0f);
            rRt.anchorMax = new Vector2(1f, 0f);
            rRt.pivot = new Vector2(1f, 0f);
            rRt.anchoredPosition = new Vector2(-14f, 14f);
        }

        private void CreateTrackSideBanner(Transform parent, string label, float topY, string frameSkin, Color textColor)
        {
            var go = CreateUIObject("TrackBanner_" + label, parent);
            var rt = go.GetComponent<RectTransform>();
            rt.anchorMin = new Vector2(0f, 1f);
            rt.anchorMax = new Vector2(0f, 1f);
            rt.pivot = new Vector2(0f, 1f);
            rt.anchoredPosition = new Vector2(24f, topY);
            rt.sizeDelta = new Vector2(118f, 232f);

            var img = go.AddComponent<Image>();
            Color bannerTint = frameSkin.Contains("blackcell") ? new Color(1.0f, 0.94f, 0.78f, 0.96f) : Color.white;
            ApplySkinnedSprite(img, "ui_panel_glass_charcoal", bannerTint);
            go.AddComponent<RectMask2D>();

            var txt = CreateLabel("TrackTxt", go.transform, label, 12, FontStyle.Bold, TextAnchor.MiddleCenter, textColor,
                Vector2.zero, new Vector2(104f, 210f), new Vector2(0.5f, 0.5f));
            ApplySafeTextAndMask(go, txt, 6f, 6f, 9, 13, true);
        }

        private void RefreshBattlePassModal()
        {
            var fb = ScorchedFirebaseManager.Instance;
            if (fb == null || fb.CurrentProfile == null) return;
            var p = fb.CurrentProfile;

            for (int i = 0; i < _spawnedBpCards.Count; i++)
            {
                if (_spawnedBpCards[i] != null) Destroy(_spawnedBpCards[i]);
            }
            _spawnedBpCards.Clear();

            int startTier = _currentBpPage * 10 + 1;
            int endTier = Mathf.Min(50, startTier + 9);

            if (_bpPageLabelText != null)
            {
                _bpPageLabelText.text = $"DISPLAYING TIERS {startTier} – {endTier} OF 50\n(CURRENT TIER: {p.battlePassTier} • {p.battlePassXP}/300 BP-XP)";
            }

            if (_bpUnlockPremiumBtnText != null)
            {
                _bpUnlockPremiumBtnText.text = p.hasPremiumPass
                    ? "★ BLACKCELL PASS ACTIVE (+25% XP)"
                    : "UNLOCK BLACKCELL PASS (1,000 SC)";
            }

            float cardW = 102f;
            float cardH = 232f;
            float gap = 5f;

            for (int i = 0; i < 10; i++)
            {
                int tier = startTier + i;
                if (tier > 50) break;
                float xPos = i * (cardW + gap);

                var freeItem = fb.FreeTrackRewards[tier - 1];
                var premItem = fb.PremiumTrackRewards[tier - 1];

                _spawnedBpCards.Add(BuildBattlePassTierCard(_bpFreeRowContainer, freeItem, xPos, cardW, cardH, p));
                _spawnedBpCards.Add(BuildBattlePassTierCard(_bpPremiumRowContainer, premItem, xPos, cardW, cardH, p));
            }

            if (_bpPreviewRig != null && _battlePassModal != null && _battlePassModal.activeSelf)
            {
                _bpPreviewRig.PreviewCosmetic(_bpSelectedPreviewItem, p);
            }
            RefreshBattlePassPreviewPanel();
        }

        private void SelectBattlePassPreviewItem(BattlePassRewardItem item)
        {
            _bpSelectedPreviewItem = item;
            var p = ScorchedFirebaseManager.Instance?.CurrentProfile;
            if (_bpPreviewRig != null)
            {
                _bpPreviewRig.PreviewCosmetic(item, p);
            }
            Scorched.Audio.ScorchedAudioManager.Instance?.PlayUIClick();
            RefreshBattlePassModal();
        }

        private void RefreshBattlePassPreviewPanel()
        {
            var fb = ScorchedFirebaseManager.Instance;
            var p = fb?.CurrentProfile;
            if (_bpPreviewZoomBtnText != null && _bpPreviewRig != null)
            {
                _bpPreviewZoomBtnText.text = _bpPreviewRig.IsCloseUpMode ? "FULL BODY" : "CLOSE-UP";
            }

            if (_bpSelectedPreviewItem == null)
            {
                bool hasEquippedSkull = p != null && !string.IsNullOrEmpty(p.equippedHelmetId);
                if (_bpPreviewBadgeImg != null)
                {
                    _bpPreviewBadgeImg.sprite = hasEquippedSkull
                        ? ScorchedFirebaseManager.LoadCustomHudSprite("bp_item_ghostrider_skull")
                        : null;
                    _bpPreviewBadgeImg.enabled = hasEquippedSkull && _bpPreviewBadgeImg.sprite != null;
                }
                if (_bpPreviewTitleText != null)
                {
                    _bpPreviewTitleText.text = hasEquippedSkull
                        ? "HELLFIRE SKULL (EQUIPPED)"
                        : "DEFAULT OPERATOR";
                }
                if (_bpPreviewMetaText != null)
                {
                    _bpPreviewMetaText.text = "CLICK ANY BATTLE PASS CARD TO PREVIEW COSMETICS BEFORE BUYING";
                }
                if (_bpPreviewActionBtn != null && _bpPreviewActionBtnText != null)
                {
                    bool hasPass = p != null && p.hasPremiumPass;
                    _bpPreviewActionBtnText.text = hasPass ? "★ BLACKCELL ACTIVE" : "UNLOCK BLACKCELL (1,000 SC)";
                    _bpPreviewActionBtn.interactable = !hasPass;
                }
                return;
            }

            var item = _bpSelectedPreviewItem;
            if (_bpPreviewBadgeImg != null)
            {
                _bpPreviewBadgeImg.sprite = ResolveBattlePassItemSprite(item);
                _bpPreviewBadgeImg.enabled = _bpPreviewBadgeImg.sprite != null;
            }
            if (_bpPreviewTitleText != null)
            {
                _bpPreviewTitleText.text = item.title;
            }

            bool isClaimed = p != null && (item.isPremium ? p.claimedPremiumTiers.Contains(item.tier) : p.claimedFreeTiers.Contains(item.tier));
            bool unlockedByTier = p != null && p.battlePassTier >= item.tier;
            bool hasTrackAccess = !item.isPremium || (p != null && p.hasPremiumPass);
            bool isEquippableCosmetic = item.rewardType == BattlePassRewardType.HelmetSkin ||
                                        item.rewardType == BattlePassRewardType.Ak47Skin ||
                                        item.rewardType == BattlePassRewardType.KnifeSkin ||
                                        item.rewardType == BattlePassRewardType.CallingCard ||
                                        item.rewardType == BattlePassRewardType.AvatarUnlock;
            bool isEquipped = p != null && item.rewardType switch
            {
                BattlePassRewardType.HelmetSkin => string.Equals(p.equippedHelmetId, item.rewardId, StringComparison.OrdinalIgnoreCase),
                BattlePassRewardType.Ak47Skin => string.Equals(p.equippedAk47SkinId, item.rewardId, StringComparison.OrdinalIgnoreCase),
                BattlePassRewardType.KnifeSkin => string.Equals(p.equippedKnifeSkinId, item.rewardId, StringComparison.OrdinalIgnoreCase),
                BattlePassRewardType.CallingCard => string.Equals(p.equippedCallingCardId, item.rewardId, StringComparison.OrdinalIgnoreCase),
                BattlePassRewardType.AvatarUnlock => string.Equals(p.equippedAvatarId, item.rewardId, StringComparison.OrdinalIgnoreCase),
                _ => false
            };

            if (_bpPreviewMetaText != null)
            {
                string trackLabel = item.isPremium ? "EL NIÑO BLACKCELL" : "FREE TRACK";
                string stateLabel = isClaimed
                    ? (isEquipped ? "EQUIPPED" : "UNLOCKED")
                    : (item.isPremium && (p == null || !p.hasPremiumPass) ? "LOCKED • PREVIEW MODE" : $"TIER {item.tier} REWARD");
                _bpPreviewMetaText.text = $"TIER {item.tier} • {trackLabel} • {stateLabel}";
            }

            if (_bpPreviewActionBtn != null && _bpPreviewActionBtnText != null)
            {
                if (isClaimed && isEquippableCosmetic)
                {
                    _bpPreviewActionBtnText.text = isEquipped ? "UNEQUIP COSMETIC" : "EQUIP COSMETIC";
                    _bpPreviewActionBtn.interactable = true;
                }
                else if (unlockedByTier && hasTrackAccess && !isClaimed)
                {
                    _bpPreviewActionBtnText.text = $"CLAIM TIER {item.tier}";
                    _bpPreviewActionBtn.interactable = true;
                }
                else if (item.isPremium && (p == null || !p.hasPremiumPass))
                {
                    _bpPreviewActionBtnText.text = "UNLOCK BLACKCELL (1,000 SC)";
                    _bpPreviewActionBtn.interactable = true;
                }
                else
                {
                    _bpPreviewActionBtnText.text = isClaimed ? "CLAIMED ✓" : $"LOCKED (TIER {item.tier})";
                    _bpPreviewActionBtn.interactable = false;
                }
            }
        }

        private void OnClickPreviewPanelAction()
        {
            var fb = ScorchedFirebaseManager.Instance;
            if (fb == null || fb.CurrentProfile == null) return;
            var p = fb.CurrentProfile;

            if (_bpSelectedPreviewItem == null)
            {
                if (!p.hasPremiumPass) OnClickUnlockPremiumPass();
                return;
            }

            var item = _bpSelectedPreviewItem;
            bool isClaimed = item.isPremium ? p.claimedPremiumTiers.Contains(item.tier) : p.claimedFreeTiers.Contains(item.tier);
            bool unlockedByTier = p.battlePassTier >= item.tier;
            bool hasTrackAccess = !item.isPremium || p.hasPremiumPass;
            bool isEquippableCosmetic = item.rewardType == BattlePassRewardType.HelmetSkin ||
                                        item.rewardType == BattlePassRewardType.Ak47Skin ||
                                        item.rewardType == BattlePassRewardType.KnifeSkin ||
                                        item.rewardType == BattlePassRewardType.CallingCard ||
                                        item.rewardType == BattlePassRewardType.AvatarUnlock;

            if (isClaimed && isEquippableCosmetic)
            {
                bool eq = item.rewardType switch
                {
                    BattlePassRewardType.HelmetSkin => string.Equals(p.equippedHelmetId, item.rewardId, StringComparison.OrdinalIgnoreCase),
                    BattlePassRewardType.Ak47Skin => string.Equals(p.equippedAk47SkinId, item.rewardId, StringComparison.OrdinalIgnoreCase),
                    BattlePassRewardType.KnifeSkin => string.Equals(p.equippedKnifeSkinId, item.rewardId, StringComparison.OrdinalIgnoreCase),
                    BattlePassRewardType.CallingCard => string.Equals(p.equippedCallingCardId, item.rewardId, StringComparison.OrdinalIgnoreCase),
                    BattlePassRewardType.AvatarUnlock => string.Equals(p.equippedAvatarId, item.rewardId, StringComparison.OrdinalIgnoreCase),
                    _ => false
                };
                string nextId = eq
                    ? (item.rewardType == BattlePassRewardType.AvatarUnlock ? "avatar_default_01_nomad" : string.Empty)
                    : item.rewardId;
                fb.EquipWeaponOrBannerCosmetic(item.rewardType, nextId, item.title);
                if (_bpHeaderStatusText != null)
                {
                    _bpHeaderStatusText.text = eq ? $"UNEQUIPPED {item.title}" : $"EQUIPPED: {item.title}!";
                }
                RefreshAllUI();
            }
            else if (unlockedByTier && hasTrackAccess && !isClaimed)
            {
                fb.TryClaimTierReward(item.tier, item.isPremium, out string msg);
                if (_bpHeaderStatusText != null) _bpHeaderStatusText.text = msg;
                RefreshAllUI();
            }
            else if (item.isPremium && !p.hasPremiumPass)
            {
                OnClickUnlockPremiumPass();
            }
        }

        private GameObject BuildBattlePassTierCard(Transform parent, BattlePassRewardItem item, float xPos, float w, float h, PlayerCloudProfile p)
        {
            bool unlockedByTier = p.battlePassTier >= item.tier;
            bool hasTrackAccess = !item.isPremium || p.hasPremiumPass;
            bool isClaimed = item.isPremium ? p.claimedPremiumTiers.Contains(item.tier) : p.claimedFreeTiers.Contains(item.tier);

            var cardGo = CreateUIObject($"BpCard_T{item.tier}_{(item.isPremium ? "P" : "F")}", parent);
            var rt = cardGo.GetComponent<RectTransform>();
            rt.anchorMin = new Vector2(0f, 1f);
            rt.anchorMax = new Vector2(0f, 1f);
            rt.pivot = new Vector2(0f, 1f);
            rt.anchoredPosition = new Vector2(xPos, 0f);
            rt.sizeDelta = new Vector2(w, h);

            bool isSelectedPreview = _bpSelectedPreviewItem != null &&
                _bpSelectedPreviewItem.tier == item.tier &&
                _bpSelectedPreviewItem.isPremium == item.isPremium;

            var bg = cardGo.AddComponent<Image>();
            Color cardTint = isSelectedPreview
                ? new Color(1.0f, 0.86f, 0.35f, 1f)
                : (isClaimed
                    ? new Color(0.75f, 1.0f, 0.85f, 1f)
                    : (item.isPremium
                        ? (unlockedByTier ? new Color(1.0f, 0.94f, 0.78f, 1f) : new Color(0.78f, 0.74f, 0.62f, 0.94f))
                        : (unlockedByTier ? Color.white : new Color(0.72f, 0.75f, 0.80f, 0.94f))));
            ApplySkinnedSprite(bg, "ui_panel_glass_charcoal", cardTint);
            cardGo.AddComponent<RectMask2D>();

            // Clicking anywhere on the card previews the cosmetic on the side 3D Character View
            var previewSelectBtn = cardGo.AddComponent<Button>();
            previewSelectBtn.transition = Selectable.Transition.ColorTint;
            BattlePassRewardItem capturedPreviewItem = item;
            previewSelectBtn.onClick.AddListener(() => SelectBattlePassPreviewItem(capturedPreviewItem));

            // Tier Header
            var tierHdr = CreateLabel("TierNum", cardGo.transform, $"TIER {item.tier}", 11, FontStyle.Bold, TextAnchor.MiddleCenter,
                item.isPremium ? new Color(1.0f, 0.84f, 0.25f, 1f) : new Color(0.78f, 0.90f, 1.0f, 1f),
                new Vector2(0f, -14f), new Vector2(w - 14f, 20f), new Vector2(0.5f, 1f));
            ApplySafeTextAndMask(cardGo, tierHdr, 4f, 1f, 8, 12, false);

            // 3D Render / Avatar Icon
            var iconGo = CreateUIObject("RewardIcon", cardGo.transform);
            var iconRt = iconGo.GetComponent<RectTransform>();
            iconRt.anchorMin = new Vector2(0.5f, 0.5f);
            iconRt.anchorMax = new Vector2(0.5f, 0.5f);
            iconRt.pivot = new Vector2(0.5f, 0.5f);
            iconRt.anchoredPosition = new Vector2(0f, 20f);
            iconRt.sizeDelta = new Vector2(68f, 68f);
            var iconImg = iconGo.AddComponent<Image>();
            iconImg.sprite = ResolveBattlePassItemSprite(item);
            iconImg.preserveAspect = true;

            // Title
            var rTitle = CreateLabel("RewardTitle", cardGo.transform, item.title, 10, FontStyle.Bold, TextAnchor.MiddleCenter,
                Color.white, new Vector2(0f, -42f), new Vector2(w - 14f, 34f), new Vector2(0.5f, 0.5f));
            ApplySafeTextAndMask(cardGo, rTitle, 4f, 2f, 7, 10, true);

            // Claim / Status Button
            string btnText;
            string btnSkin;
            Color txtCol;
            bool isEquippableItem = item.rewardType == BattlePassRewardType.HelmetSkin ||
                                    item.rewardType == BattlePassRewardType.Ak47Skin ||
                                    item.rewardType == BattlePassRewardType.KnifeSkin ||
                                    item.rewardType == BattlePassRewardType.CallingCard ||
                                    item.rewardType == BattlePassRewardType.AvatarUnlock;
            bool isCosmeticEquipped = isEquippableItem && item.rewardType switch
            {
                BattlePassRewardType.HelmetSkin => string.Equals(p.equippedHelmetId, item.rewardId, StringComparison.OrdinalIgnoreCase),
                BattlePassRewardType.Ak47Skin => string.Equals(p.equippedAk47SkinId, item.rewardId, StringComparison.OrdinalIgnoreCase),
                BattlePassRewardType.KnifeSkin => string.Equals(p.equippedKnifeSkinId, item.rewardId, StringComparison.OrdinalIgnoreCase),
                BattlePassRewardType.CallingCard => string.Equals(p.equippedCallingCardId, item.rewardId, StringComparison.OrdinalIgnoreCase),
                BattlePassRewardType.AvatarUnlock => string.Equals(p.equippedAvatarId, item.rewardId, StringComparison.OrdinalIgnoreCase),
                _ => false
            };

            if (isClaimed)
            {
                if (isEquippableItem)
                {
                    btnText = isCosmeticEquipped ? "EQUIPPED ✓" : "EQUIP";
                    btnSkin = isCosmeticEquipped ? "ui_btn_clean_tactical" : "ui_btn_clean_amber_cta";
                    txtCol = isCosmeticEquipped ? new Color(0.65f, 1.0f, 0.78f) : Color.white;
                }
                else
                {
                    btnText = "CLAIMED ✓";
                    btnSkin = "ui_btn_clean_tactical";
                    txtCol = new Color(0.65f, 1.0f, 0.78f);
                }
            }
            else if (unlockedByTier && hasTrackAccess)
            {
                btnText = "CLAIM";
                btnSkin = "ui_btn_clean_amber_cta";
                txtCol = Color.white;
            }
            else if (item.isPremium && !p.hasPremiumPass)
            {
                btnText = "BLACKCELL";
                btnSkin = "ui_btn_clean_tactical";
                txtCol = new Color(0.92f, 0.78f, 0.36f);
            }
            else
            {
                btnText = $"LOCKED T{item.tier}";
                btnSkin = "ui_btn_clean_tactical";
                txtCol = new Color(0.68f, 0.72f, 0.78f);
            }

            int capturedTier = item.tier;
            bool capturedPrem = item.isPremium;
            bool capturedClaimedEquippable = isClaimed && isEquippableItem;
            BattlePassRewardType capturedType = item.rewardType;
            string capturedRewardId = item.rewardId;
            string capturedTitle = item.title;
            var claimBtn = CreateSkinnedButton("Btn_Claim", cardGo.transform, btnText, new Vector2(w - 14f, 30f), btnSkin, txtCol, () =>
            {
                var mgr = ScorchedFirebaseManager.Instance;
                if (mgr != null && mgr.CurrentProfile != null)
                {
                    if (capturedClaimedEquippable)
                    {
                        var prof = mgr.CurrentProfile;
                        bool eq = capturedType switch
                        {
                            BattlePassRewardType.HelmetSkin => string.Equals(prof.equippedHelmetId, capturedRewardId, StringComparison.OrdinalIgnoreCase),
                            BattlePassRewardType.Ak47Skin => string.Equals(prof.equippedAk47SkinId, capturedRewardId, StringComparison.OrdinalIgnoreCase),
                            BattlePassRewardType.KnifeSkin => string.Equals(prof.equippedKnifeSkinId, capturedRewardId, StringComparison.OrdinalIgnoreCase),
                            BattlePassRewardType.CallingCard => string.Equals(prof.equippedCallingCardId, capturedRewardId, StringComparison.OrdinalIgnoreCase),
                            BattlePassRewardType.AvatarUnlock => string.Equals(prof.equippedAvatarId, capturedRewardId, StringComparison.OrdinalIgnoreCase),
                            _ => false
                        };
                        string nextId = eq
                            ? (capturedType == BattlePassRewardType.AvatarUnlock ? "avatar_default_01_nomad" : string.Empty)
                            : capturedRewardId;
                        mgr.EquipWeaponOrBannerCosmetic(capturedType, nextId, capturedTitle);
                        if (_bpHeaderStatusText != null)
                        {
                            _bpHeaderStatusText.text = eq ? $"UNEQUIPPED {capturedTitle}" : $"EQUIPPED: {capturedTitle}!";
                        }
                    }
                    else
                    {
                        mgr.TryClaimTierReward(capturedTier, capturedPrem, out string msg);
                        if (_bpHeaderStatusText != null) _bpHeaderStatusText.text = msg;
                    }
                    _bpSelectedPreviewItem = capturedPreviewItem;
                    RefreshAllUI();
                }
            });
            var cRt = claimBtn.GetComponent<RectTransform>();
            cRt.anchorMin = new Vector2(0.5f, 0f);
            cRt.anchorMax = new Vector2(0.5f, 0f);
            cRt.pivot = new Vector2(0.5f, 0f);
            cRt.anchoredPosition = new Vector2(0f, 10f);

            return cardGo;
        }

        private static Sprite ResolveBattlePassItemSprite(BattlePassRewardItem item)
        {
            if (item == null) return null;
            if (item.rewardType == BattlePassRewardType.AvatarUnlock)
            {
                return ScorchedFirebaseManager.LoadAvatarSprite(item.spriteName);
            }
            return item.rewardType switch
            {
                BattlePassRewardType.Ak47Skin => ScorchedFirebaseManager.LoadCustomHudSprite("bp_item_ak47_blackcell"),
                BattlePassRewardType.KnifeSkin => ScorchedFirebaseManager.LoadCustomHudSprite("bp_item_knife_damascus"),
                BattlePassRewardType.SupplyCrate => ScorchedFirebaseManager.LoadCustomHudSprite("bp_item_supply_crate_tactical"),
                BattlePassRewardType.XpBoostToken => ScorchedFirebaseManager.LoadCustomHudSprite("bp_item_xp_booster_chip"),
                BattlePassRewardType.CallingCard => ScorchedFirebaseManager.LoadCustomHudSprite("bp_item_calling_card_elnino"),
                BattlePassRewardType.SolarCredits => ScorchedFirebaseManager.LoadCustomHudSprite("icon_solar_credits_3d"),
                BattlePassRewardType.HelmetSkin => ScorchedFirebaseManager.LoadCustomHudSprite(item.spriteName),
                _ => ScorchedFirebaseManager.LoadProgressionSprite(item.spriteName)
            };
        }

        private void OnClickUnlockPremiumPass()
        {
            if (ScorchedFirebaseManager.Instance == null) return;
            bool ok = ScorchedFirebaseManager.Instance.TryPurchasePremiumPass(out string msg);
            if (_bpHeaderStatusText != null) _bpHeaderStatusText.text = msg;
            if (!ok && ScorchedFirebaseManager.Instance.CurrentProfile != null &&
                ScorchedFirebaseManager.Instance.CurrentProfile.solarCredits < ScorchedFirebaseManager.PremiumPassCostCredits)
            {
                OpenStoreModal();
            }
            else
            {
                RefreshAllUI();
            }
        }

        private void OnClickSkipBattlePassTier()
        {
            var fb = ScorchedFirebaseManager.Instance;
            if (fb == null || fb.CurrentProfile == null) return;
            if (fb.CurrentProfile.battlePassTier >= 50)
            {
                if (_bpHeaderStatusText != null) _bpHeaderStatusText.text = "MAXIMUM BATTLE PASS TIER 50 REACHED!";
                return;
            }
            if (fb.CurrentProfile.solarCredits < 150)
            {
                if (_bpHeaderStatusText != null) _bpHeaderStatusText.text = "NEED 150 SOLAR CREDITS FOR TIER SKIP — OPENING STORE";
                OpenStoreModal();
                return;
            }
            fb.CurrentProfile.solarCredits -= 150;
            fb.ApplyProgressionGain(0, 300, 0, "TIER SKIP PURCHASED (+1 BATTLE PASS TIER)");
            RefreshAllUI();
        }
        #endregion

        #region 3. Solar Credits Monetization Store Modal (4 Unique Nano Banana Illustrations)
        private void BuildStoreModal()
        {
            _storeModal = CreateModalWindow("Modal_SolarCreditsStore", new Vector2(1180f, 620f),
                "// SOLAR CREDITS MONETIZATION ARMORY STORE", out Transform contentRoot);

            var coinGo = CreateUIObject("StoreHeaderCoin", contentRoot);
            var coinRt = coinGo.GetComponent<RectTransform>();
            coinRt.anchorMin = new Vector2(0f, 1f);
            coinRt.anchorMax = new Vector2(0f, 1f);
            coinRt.pivot = new Vector2(0f, 1f);
            coinRt.anchoredPosition = new Vector2(26f, -16f);
            coinRt.sizeDelta = new Vector2(44f, 44f);
            var coinImg = coinGo.AddComponent<Image>();
            coinImg.sprite = ScorchedFirebaseManager.LoadCustomHudSprite("icon_solar_credits_3d");
            coinImg.preserveAspect = true;

            _storeBalanceText = CreateLabel("StoreBalance", contentRoot, "CURRENT BALANCE: 500 SOLAR CREDITS",
                14, FontStyle.Bold, TextAnchor.MiddleLeft, new Color(1.0f, 0.84f, 0.25f, 1f),
                new Vector2(78f, -50f), new Vector2(520f, 22f), new Vector2(0f, 1f));

            string[] titles = { "SCAVENGER POUCH", "BLACKCELL BUNDLE", "VANGUARD WAR CHEST", "EL NIÑO SOVEREIGN VAULT" };
            int[] amounts = { 500, 1100, 2500, 5000 };
            string[] prices = { "$4.99 // STARTER CACHE", "$9.99 // UNLOCKS BATTLE PASS", "$19.99 // +25% BONUS CREDITS", "$39.99 // +40% APEX VALUE" };
            string[] artSprites =
            {
                "store_art_1_scavenger_pouch",
                "store_art_2_blackcell_bundle",
                "store_art_3_vanguard_warchest",
                "store_art_4_sovereign_vault"
            };

            float cardW = 262f;
            float cardH = 420f;
            float gap = 18f;
            float startX = 38f;

            for (int i = 0; i < 4; i++)
            {
                int idx = i;
                var cardGo = CreateUIObject($"StoreCard_{i}", contentRoot);
                var rt = cardGo.GetComponent<RectTransform>();
                rt.anchorMin = new Vector2(0f, 1f);
                rt.anchorMax = new Vector2(0f, 1f);
                rt.pivot = new Vector2(0f, 1f);
                rt.anchoredPosition = new Vector2(startX + i * (cardW + gap), -92f);
                rt.sizeDelta = new Vector2(cardW, cardH);

                var bg = cardGo.AddComponent<Image>();
                ApplySkinnedSprite(bg, "ui_panel_glass_charcoal", Color.white);
                cardGo.AddComponent<RectMask2D>();

                var bTitle = CreateLabel("BundleTitle", cardGo.transform, titles[i], 13, FontStyle.Bold, TextAnchor.MiddleCenter,
                    new Color(1.0f, 0.84f, 0.25f, 1f), new Vector2(0f, -20f), new Vector2(cardW - 24f, 24f), new Vector2(0.5f, 1f));
                ApplySafeTextAndMask(cardGo, bTitle, 4f, 1f, 9, 14, false);

                // Unique Escalating Nano Banana Treasure Illustration
                var artGo = CreateUIObject("BundleArt", cardGo.transform);
                var artRt = artGo.GetComponent<RectTransform>();
                artRt.anchorMin = new Vector2(0.5f, 0.5f);
                artRt.anchorMax = new Vector2(0.5f, 0.5f);
                artRt.pivot = new Vector2(0.5f, 0.5f);
                artRt.anchoredPosition = new Vector2(0f, 36f);
                artRt.sizeDelta = new Vector2(182f, 182f);
                var artImg = artGo.AddComponent<Image>();
                artImg.sprite = ScorchedFirebaseManager.LoadCustomHudSprite(artSprites[i]);
                artImg.preserveAspect = true;

                var bAmt = CreateLabel("BundleAmount", cardGo.transform, $"+{amounts[i]:N0} SC", 24, FontStyle.Bold, TextAnchor.MiddleCenter,
                    Color.white, new Vector2(0f, -84f), new Vector2(cardW - 24f, 30f), new Vector2(0.5f, 0.5f));
                ApplySafeTextAndMask(cardGo, bAmt, 4f, 1f, 14, 24, false);

                var bPrice = CreateLabel("BundlePrice", cardGo.transform, prices[i], 10, FontStyle.Bold, TextAnchor.MiddleCenter,
                    new Color(0.75f, 0.84f, 0.92f, 1f), new Vector2(0f, -112f), new Vector2(cardW - 24f, 22f), new Vector2(0.5f, 0.5f));
                ApplySafeTextAndMask(cardGo, bPrice, 4f, 1f, 8, 11, false);

                var buyBtn = CreateSkinnedButton("Btn_PurchaseBundle", cardGo.transform, "PURCHASE & SYNC",
                    new Vector2(cardW - 36f, 42f), "ui_btn_clean_amber_cta", Color.white, () =>
                    {
                        ScorchedFirebaseManager.Instance?.PurchaseSolarCreditsPack(amounts[idx], titles[idx]);
                        if (_storeStatusText != null)
                        {
                            _storeStatusText.text = $"PURCHASED +{amounts[idx]:N0} SOLAR CREDITS ({titles[idx]}) — SYNCED TO FIREBASE CLOUD ✓";
                        }
                        RefreshAllUI();
                    });
                var bRt = buyBtn.GetComponent<RectTransform>();
                bRt.anchorMin = new Vector2(0.5f, 0f);
                bRt.anchorMax = new Vector2(0.5f, 0f);
                bRt.pivot = new Vector2(0.5f, 0f);
                bRt.anchoredPosition = new Vector2(0f, 20f);
            }

            _storeStatusText = CreateLabel("StoreStatus", contentRoot,
                "ALL TRANSACTIONS SYNC IMMEDIATELY TO LIVE FIREBASE REALTIME DATABASE (/users & /transactions)",
                11, FontStyle.Bold, TextAnchor.MiddleCenter, new Color(0.35f, 0.95f, 0.65f, 1f),
                new Vector2(0f, 26f), new Vector2(960f, 24f), new Vector2(0.5f, 0f));

            _storeModal.SetActive(false);
        }

        private void RefreshStoreModal()
        {
            var p = ScorchedFirebaseManager.Instance?.CurrentProfile;
            if (p != null && _storeBalanceText != null)
            {
                _storeBalanceText.text = $"CURRENT BALANCE: {p.solarCredits:N0} SOLAR CREDITS";
            }
        }
        #endregion

        #region 4. Survivor Avatar & Cosmetic Wardrobe Locker Modal (Avatars + Helmets, Weapons & Banners)
        private void BuildAvatarCustomizerModal()
        {
            _avatarModal = CreateModalWindow("Modal_AvatarCustomizer", new Vector2(1140f, 650f),
                "// OPERATIVE WARDROBE & COSMETICS LOCKER", out Transform contentRoot);

            var hdrTr = contentRoot.Find("ModalHeaderTitle");
            if (hdrTr != null)
            {
                _avatarModalHeaderText = hdrTr.GetComponent<Text>();
                var hdrRt = hdrTr.GetComponent<RectTransform>();
                if (hdrRt != null)
                {
                    hdrRt.anchoredPosition = new Vector2(34f, -18f);
                    hdrRt.sizeDelta = new Vector2(360f, 26f);
                }
            }

            _avatarModalSubHeaderText = CreateLabel("AvatarSubHeader", contentRoot,
                "EQUIP OR UNEQUIP YOUR UNLOCKED HELMETS, WEAPON SKINS, CALLING CARDS & SURVIVOR AVATARS • SYNCED TO FIREBASE CLOUD",
                10, FontStyle.Bold, TextAnchor.MiddleLeft, new Color(0.78f, 0.86f, 0.94f, 1f),
                new Vector2(34f, -46f), new Vector2(620f, 20f), new Vector2(0f, 1f));

            // Sub-tab buttons: [SURVIVOR AVATARS (8)] | [COSMETICS & GEAR (8)]
            _wardrobeTabAvatarsBtn = CreateSkinnedButton("Btn_WardrobeTabAvatars", contentRoot,
                "SURVIVOR AVATARS (8)", new Vector2(210f, 34f), "ui_btn_clean_amber_cta",
                Color.white, () =>
                {
                    _activeWardrobeTabIndex = 0;
                    Scorched.Audio.ScorchedAudioManager.Instance?.PlayUIClick();
                    RefreshAvatarModal();
                });
            var tab0Rt = _wardrobeTabAvatarsBtn.GetComponent<RectTransform>();
            tab0Rt.anchorMin = new Vector2(1f, 1f);
            tab0Rt.anchorMax = new Vector2(1f, 1f);
            tab0Rt.pivot = new Vector2(1f, 1f);
            tab0Rt.anchoredPosition = new Vector2(-524f, -20f);

            _wardrobeTabGearBtn = CreateSkinnedButton("Btn_WardrobeTabGear", contentRoot,
                "COSMETICS & GEAR (8)", new Vector2(210f, 34f), "ui_btn_clean_tactical",
                new Color(0.84f, 0.90f, 0.96f), () =>
                {
                    _activeWardrobeTabIndex = 1;
                    Scorched.Audio.ScorchedAudioManager.Instance?.PlayUIClick();
                    RefreshAvatarModal();
                });
            var tab1Rt = _wardrobeTabGearBtn.GetComponent<RectTransform>();
            tab1Rt.anchorMin = new Vector2(1f, 1f);
            tab1Rt.anchorMax = new Vector2(1f, 1f);
            tab1Rt.pivot = new Vector2(1f, 1f);
            tab1Rt.anchoredPosition = new Vector2(-306f, -20f);

            var renameBtn = CreateSkinnedButton("Btn_OpenCallsignFromAvatars", contentRoot,
                "CHANGE CALLSIGN", new Vector2(158f, 34f), "ui_btn_clean_tactical",
                new Color(1.0f, 0.84f, 0.25f), () => OpenCallsignModal(false));
            var rRt = renameBtn.GetComponent<RectTransform>();
            rRt.anchorMin = new Vector2(1f, 1f);
            rRt.anchorMax = new Vector2(1f, 1f);
            rRt.pivot = new Vector2(1f, 1f);
            rRt.anchoredPosition = new Vector2(-138f, -20f);

            var gridGo = CreateUIObject("AvatarGridContainer", contentRoot);
            var gridRt = gridGo.GetComponent<RectTransform>();
            gridRt.anchorMin = new Vector2(0f, 1f);
            gridRt.anchorMax = new Vector2(0f, 1f);
            gridRt.pivot = new Vector2(0f, 1f);
            gridRt.anchoredPosition = new Vector2(36f, -82f);
            gridRt.sizeDelta = new Vector2(1068f, 496f);
            _avatarGridContainer = gridGo.transform;

            _avatarStatusText = CreateLabel("AvatarStatusText", contentRoot,
                "CLICK ANY UNLOCKED COSMETIC OR AVATAR TO EQUIP / UNEQUIP ACROSS MAIN MENU, FIREBASE CLOUD & IN-GAME",
                11, FontStyle.Bold, TextAnchor.MiddleCenter, new Color(1.0f, 0.84f, 0.25f, 1f),
                new Vector2(0f, 20f), new Vector2(1020f, 24f), new Vector2(0.5f, 0f));

            _avatarModal.SetActive(false);
        }

        private struct WardrobeCosmeticEntry
        {
            public BattlePassRewardType rewardType;
            public string rewardId;
            public string title;
            public string categorySubtitle;
            public string spriteName;
            public int requiredTier;
            public bool requiresPremiumPass;
        }

        private static readonly WardrobeCosmeticEntry[] AllWardrobeGearCosmetics = new[]
        {
            new WardrobeCosmeticEntry
            {
                rewardType = BattlePassRewardType.HelmetSkin,
                rewardId = "helmet_ghostrider_skull_t1",
                title = "HELLFIRE SKULL",
                categorySubtitle = "3D HELMET // BLACKCELL TIER 1",
                spriteName = "bp_item_ghostrider_skull",
                requiredTier = 1,
                requiresPremiumPass = true
            },
            new WardrobeCosmeticEntry
            {
                rewardType = BattlePassRewardType.Ak47Skin,
                rewardId = "ak47_blackcell_t20",
                title = "BLACKCELL AK-47 T20",
                categorySubtitle = "AK-47 SKIN // BLACKCELL TIER 20",
                spriteName = "bp_item_ak47_blackcell",
                requiredTier = 20,
                requiresPremiumPass = true
            },
            new WardrobeCosmeticEntry
            {
                rewardType = BattlePassRewardType.Ak47Skin,
                rewardId = "ak47_blackcell_t35",
                title = "BLACKCELL AK-47 T35",
                categorySubtitle = "AK-47 SKIN // BLACKCELL TIER 35",
                spriteName = "bp_item_ak47_blackcell",
                requiredTier = 35,
                requiresPremiumPass = true
            },
            new WardrobeCosmeticEntry
            {
                rewardType = BattlePassRewardType.Ak47Skin,
                rewardId = "ak47_blackcell_t50",
                title = "APEX EL NIÑO AK-47",
                categorySubtitle = "MYTHIC AK-47 // BLACKCELL TIER 50",
                spriteName = "bp_item_ak47_blackcell",
                requiredTier = 50,
                requiresPremiumPass = true
            },
            new WardrobeCosmeticEntry
            {
                rewardType = BattlePassRewardType.KnifeSkin,
                rewardId = "knife_molten_t10",
                title = "MOLTEN DAMASCUS T10",
                categorySubtitle = "KNIFE SKIN // BLACKCELL TIER 10",
                spriteName = "bp_item_knife_damascus",
                requiredTier = 10,
                requiresPremiumPass = true
            },
            new WardrobeCosmeticEntry
            {
                rewardType = BattlePassRewardType.KnifeSkin,
                rewardId = "free_cosmetic_25",
                title = "RUSTED DAMASCUS KNIFE",
                categorySubtitle = "KNIFE SKIN // FREE TRACK TIER 25",
                spriteName = "bp_item_knife_damascus",
                requiredTier = 25,
                requiresPremiumPass = false
            },
            new WardrobeCosmeticEntry
            {
                rewardType = BattlePassRewardType.KnifeSkin,
                rewardId = "knife_molten_t45",
                title = "MOLTEN DAMASCUS T45",
                categorySubtitle = "KNIFE SKIN // BLACKCELL TIER 45",
                spriteName = "bp_item_knife_damascus",
                requiredTier = 45,
                requiresPremiumPass = true
            },
            new WardrobeCosmeticEntry
            {
                rewardType = BattlePassRewardType.CallingCard,
                rewardId = "prem_card_3",
                title = "EL NIÑO BANNER",
                categorySubtitle = "CALLING CARD // BLACKCELL TIER 3",
                spriteName = "bp_item_calling_card_elnino",
                requiredTier = 3,
                requiresPremiumPass = true
            }
        };

        private void RefreshAvatarModal()
        {
            var fb = ScorchedFirebaseManager.Instance;
            if (fb == null || fb.CurrentProfile == null || _avatarGridContainer == null) return;
            var p = fb.CurrentProfile;

            for (int i = 0; i < _spawnedAvatarCards.Count; i++)
            {
                if (_spawnedAvatarCards[i] != null) Destroy(_spawnedAvatarCards[i]);
            }
            _spawnedAvatarCards.Clear();

            // Update tab button visuals
            bool isGearTab = _activeWardrobeTabIndex == 1;
            if (_wardrobeTabAvatarsBtn != null)
            {
                ApplySkinnedSprite(_wardrobeTabAvatarsBtn.GetComponent<Image>(),
                    !isGearTab ? "ui_btn_clean_amber_cta" : "ui_btn_clean_tactical", Color.white);
                var lbl = _wardrobeTabAvatarsBtn.GetComponentInChildren<Text>();
                if (lbl != null) lbl.color = !isGearTab ? Color.white : new Color(0.78f, 0.84f, 0.92f);
            }
            if (_wardrobeTabGearBtn != null)
            {
                ApplySkinnedSprite(_wardrobeTabGearBtn.GetComponent<Image>(),
                    isGearTab ? "ui_btn_clean_amber_cta" : "ui_btn_clean_tactical", Color.white);
                var lbl = _wardrobeTabGearBtn.GetComponentInChildren<Text>();
                if (lbl != null) lbl.color = isGearTab ? Color.white : new Color(0.78f, 0.84f, 0.92f);
            }
            if (_avatarModalHeaderText != null)
            {
                _avatarModalHeaderText.text = isGearTab
                    ? "// COSMETICS & WARDROBE"
                    : "// SURVIVOR AVATARS (8)";
            }
            if (_avatarModalSubHeaderText != null)
            {
                _avatarModalSubHeaderText.text = isGearTab
                    ? "VIEW YOUR COSMETICS & CLICK TO EQUIP OR UNEQUIP HELMETS, AK-47 SKINS, KNIVES & BANNERS"
                    : "3 DEFAULT STARTER AVATARS (LVL 1) + 5 SEASON 1 BATTLE PASS AVATARS (TIERS 5, 15, 25, 35, 50)";
            }

            float cardW = 250f;
            float cardH = 238f;
            float gapX = 20f;
            float gapY = 16f;

            if (isGearTab)
            {
                for (int i = 0; i < AllWardrobeGearCosmetics.Length; i++)
                {
                    var entry = AllWardrobeGearCosmetics[i];
                    int col = i % 4;
                    int row = i / 4;

                    bool isUnlocked = fb.IsCosmeticUnlocked(entry.rewardId);
                    bool canClaimNow = !isUnlocked &&
                                       p.battlePassTier >= entry.requiredTier &&
                                       (!entry.requiresPremiumPass || p.hasPremiumPass);
                    bool isEquipped = entry.rewardType switch
                    {
                        BattlePassRewardType.HelmetSkin => string.Equals(p.equippedHelmetId, entry.rewardId, StringComparison.OrdinalIgnoreCase),
                        BattlePassRewardType.Ak47Skin => string.Equals(p.equippedAk47SkinId, entry.rewardId, StringComparison.OrdinalIgnoreCase),
                        BattlePassRewardType.KnifeSkin => string.Equals(p.equippedKnifeSkinId, entry.rewardId, StringComparison.OrdinalIgnoreCase),
                        BattlePassRewardType.CallingCard => string.Equals(p.equippedCallingCardId, entry.rewardId, StringComparison.OrdinalIgnoreCase),
                        _ => false
                    };

                    var cardGo = CreateUIObject($"WardrobeCard_{entry.rewardId}", _avatarGridContainer);
                    var rt = cardGo.GetComponent<RectTransform>();
                    rt.anchorMin = new Vector2(0f, 1f);
                    rt.anchorMax = new Vector2(0f, 1f);
                    rt.pivot = new Vector2(0f, 1f);
                    rt.anchoredPosition = new Vector2(col * (cardW + gapX), -row * (cardH + gapY));
                    rt.sizeDelta = new Vector2(cardW, cardH);

                    var bg = cardGo.AddComponent<Image>();
                    Color cardTint = isEquipped
                        ? new Color(1.0f, 0.94f, 0.78f, 1f)
                        : (isUnlocked ? Color.white : new Color(0.65f, 0.68f, 0.72f, 0.94f));
                    ApplySkinnedSprite(bg, "ui_panel_glass_charcoal", cardTint);
                    cardGo.AddComponent<RectMask2D>();

                    // Cosmetic Preview Image
                    var portGo = CreateUIObject("CosmeticArt", cardGo.transform);
                    var portRt = portGo.GetComponent<RectTransform>();
                    portRt.anchorMin = new Vector2(0.5f, 1f);
                    portRt.anchorMax = new Vector2(0.5f, 1f);
                    portRt.pivot = new Vector2(0.5f, 1f);
                    portRt.anchoredPosition = new Vector2(0f, -14f);
                    portRt.sizeDelta = new Vector2(116f, 116f);
                    var portImg = portGo.AddComponent<Image>();
                    portImg.sprite = ScorchedFirebaseManager.LoadCustomHudSprite(entry.spriteName);
                    portImg.preserveAspect = true;
                    portImg.color = (isUnlocked || canClaimNow) ? Color.white : new Color(0.45f, 0.45f, 0.45f, 0.9f);

                    // Status Pill in top-right corner of card
                    var statusPillGo = CreateUIObject("StatusBadge", cardGo.transform);
                    var spRt = statusPillGo.GetComponent<RectTransform>();
                    spRt.anchorMin = new Vector2(1f, 1f);
                    spRt.anchorMax = new Vector2(1f, 1f);
                    spRt.pivot = new Vector2(1f, 1f);
                    spRt.anchoredPosition = new Vector2(-8f, -8f);
                    spRt.sizeDelta = new Vector2(82f, 18f);
                    var spBg = statusPillGo.AddComponent<Image>();
                    spBg.color = isEquipped
                        ? new Color(0.14f, 0.56f, 0.34f, 0.96f)
                        : (isUnlocked
                            ? new Color(0.18f, 0.32f, 0.48f, 0.94f)
                            : new Color(0.68f, 0.16f, 0.16f, 0.94f));
                    string pillText = isEquipped ? "EQUIPPED" : (isUnlocked ? "OWNED" : $"LOCKED T{entry.requiredTier}");
                    CreateLabel("PillLbl", statusPillGo.transform, pillText, 8, FontStyle.Bold, TextAnchor.MiddleCenter,
                        Color.white, Vector2.zero, new Vector2(80f, 18f), new Vector2(0.5f, 0.5f));

                    var cTitle = CreateLabel("CosmeticTitle", cardGo.transform, entry.title, 12, FontStyle.Bold, TextAnchor.MiddleCenter,
                        Color.white, new Vector2(0f, -138f), new Vector2(cardW - 20f, 20f), new Vector2(0.5f, 1f));
                    ApplySafeTextAndMask(cardGo, cTitle, 4f, 1f, 9, 13, false);

                    var cSub = CreateLabel("CosmeticSub", cardGo.transform, entry.categorySubtitle, 9, FontStyle.Bold, TextAnchor.MiddleCenter,
                        entry.requiresPremiumPass ? new Color(1.0f, 0.80f, 0.25f) : new Color(0.65f, 0.88f, 1.0f),
                        new Vector2(0f, -158f), new Vector2(cardW - 20f, 18f), new Vector2(0.5f, 1f));
                    ApplySafeTextAndMask(cardGo, cSub, 4f, 1f, 8, 10, false);

                    string btnLabel;
                    string btnSkin;
                    Color btnTxtCol;
                    if (isUnlocked)
                    {
                        btnLabel = isEquipped ? "UNEQUIP (EQUIPPED ✓)" : "EQUIP COSMETIC";
                        btnSkin = isEquipped ? "ui_btn_clean_tactical" : "ui_btn_clean_amber_cta";
                        btnTxtCol = isEquipped ? new Color(0.65f, 1.0f, 0.78f) : Color.white;
                    }
                    else if (canClaimNow)
                    {
                        btnLabel = $"CLAIM & EQUIP (T{entry.requiredTier})";
                        btnSkin = "ui_btn_clean_amber_cta";
                        btnTxtCol = Color.white;
                    }
                    else if (entry.requiresPremiumPass && !p.hasPremiumPass)
                    {
                        btnLabel = "VIEW IN BATTLE PASS";
                        btnSkin = "ui_btn_clean_tactical";
                        btnTxtCol = new Color(1.0f, 0.82f, 0.32f);
                    }
                    else
                    {
                        btnLabel = $"LOCKED (REACH T{entry.requiredTier})";
                        btnSkin = "ui_btn_clean_tactical";
                        btnTxtCol = new Color(0.68f, 0.72f, 0.78f);
                    }

                    var capturedEntry = entry;
                    bool capturedUnlocked = isUnlocked;
                    bool capturedCanClaim = canClaimNow;
                    bool capturedEquipped = isEquipped;

                    var eqBtn = CreateSkinnedButton("Btn_EquipCosmetic", cardGo.transform, btnLabel,
                        new Vector2(cardW - 28f, 34f), btnSkin, btnTxtCol, () =>
                        {
                            var mgr = ScorchedFirebaseManager.Instance;
                            if (mgr == null) return;

                            if (capturedUnlocked)
                            {
                                string nextId = capturedEquipped ? string.Empty : capturedEntry.rewardId;
                                mgr.EquipWeaponOrBannerCosmetic(capturedEntry.rewardType, nextId, capturedEntry.title);
                                if (_avatarStatusText != null)
                                {
                                    _avatarStatusText.text = capturedEquipped
                                        ? $"UNEQUIPPED {capturedEntry.title} (REVERTED TO DEFAULT)"
                                        : $"EQUIPPED {capturedEntry.title} — SYNCED TO FIREBASE CLOUD ✓";
                                }
                                RefreshAllUI();
                            }
                            else if (capturedCanClaim)
                            {
                                if (mgr.TryClaimTierReward(capturedEntry.requiredTier, capturedEntry.requiresPremiumPass, out string claimMsg))
                                {
                                    mgr.EquipWeaponOrBannerCosmetic(capturedEntry.rewardType, capturedEntry.rewardId, capturedEntry.title);
                                }
                                if (_avatarStatusText != null) _avatarStatusText.text = claimMsg;
                                RefreshAllUI();
                            }
                            else
                            {
                                OpenBattlePassModal();
                            }
                        });
                    var eqRt = eqBtn.GetComponent<RectTransform>();
                    eqRt.anchorMin = new Vector2(0.5f, 0f);
                    eqRt.anchorMax = new Vector2(0.5f, 0f);
                    eqRt.pivot = new Vector2(0.5f, 0f);
                    eqRt.anchoredPosition = new Vector2(0f, 12f);

                    _spawnedAvatarCards.Add(cardGo);
                }
                return;
            }

            var defs = ScorchedFirebaseManager.AllSurvivorAvatars;
            for (int i = 0; i < defs.Length; i++)
            {
                var def = defs[i];
                int col = i % 4;
                int row = i / 4;

                bool isUnlocked = fb.IsAvatarUnlocked(def.avatarId);
                bool isEquipped = string.Equals(p.equippedAvatarId, def.avatarId, StringComparison.OrdinalIgnoreCase);

                var cardGo = CreateUIObject($"AvatarCard_{def.avatarId}", _avatarGridContainer);
                var rt = cardGo.GetComponent<RectTransform>();
                rt.anchorMin = new Vector2(0f, 1f);
                rt.anchorMax = new Vector2(0f, 1f);
                rt.pivot = new Vector2(0f, 1f);
                rt.anchoredPosition = new Vector2(col * (cardW + gapX), -row * (cardH + gapY));
                rt.sizeDelta = new Vector2(cardW, cardH);

                var bg = cardGo.AddComponent<Image>();
                Color cardTint = isEquipped
                    ? new Color(1.0f, 0.94f, 0.78f, 1f)
                    : (isUnlocked ? Color.white : new Color(0.65f, 0.68f, 0.72f, 0.94f));
                ApplySkinnedSprite(bg, "ui_panel_glass_charcoal", cardTint);
                cardGo.AddComponent<RectMask2D>();

                // Portrait Image
                var portGo = CreateUIObject("Portrait", cardGo.transform);
                var portRt = portGo.GetComponent<RectTransform>();
                portRt.anchorMin = new Vector2(0.5f, 1f);
                portRt.anchorMax = new Vector2(0.5f, 1f);
                portRt.pivot = new Vector2(0.5f, 1f);
                portRt.anchoredPosition = new Vector2(0f, -14f);
                portRt.sizeDelta = new Vector2(118f, 118f);
                var portImg = portGo.AddComponent<Image>();
                portImg.sprite = ScorchedFirebaseManager.LoadAvatarSprite(def.avatarId);
                portImg.preserveAspect = true;
                portImg.color = isUnlocked ? Color.white : new Color(0.45f, 0.45f, 0.45f, 0.9f);

                var avTitle = CreateLabel("AvTitle", cardGo.transform, def.title, 12, FontStyle.Bold, TextAnchor.MiddleCenter,
                    Color.white, new Vector2(0f, -138f), new Vector2(cardW - 22f, 20f), new Vector2(0.5f, 1f));
                ApplySafeTextAndMask(cardGo, avTitle, 4f, 1f, 9, 13, false);

                var avSub = CreateLabel("AvSub", cardGo.transform, def.subtitle, 10, FontStyle.Bold, TextAnchor.MiddleCenter,
                    def.requiredBattlePassTier > 0 ? new Color(1.0f, 0.80f, 0.25f) : new Color(0.65f, 0.88f, 1.0f),
                    new Vector2(0f, -158f), new Vector2(cardW - 22f, 18f), new Vector2(0.5f, 1f));
                ApplySafeTextAndMask(cardGo, avSub, 4f, 1f, 8, 10, false);

                string btnLabel = isEquipped ? "★ EQUIPPED (DEFAULT RESET)" : (isUnlocked ? "EQUIP OPERATOR" : $"LOCKED (T{def.requiredBattlePassTier})");
                string btnSkin = isEquipped ? "ui_btn_clean_amber_cta" : "ui_btn_clean_tactical";
                Color btnTxtCol = isEquipped ? Color.white : (isUnlocked ? new Color(0.65f, 1.0f, 0.78f) : new Color(0.68f, 0.72f, 0.78f));

                string capturedId = def.avatarId;
                bool capturedEquipped = isEquipped;
                var eqBtn = CreateSkinnedButton("Btn_EquipAvatar", cardGo.transform, btnLabel,
                    new Vector2(cardW - 28f, 34f), btnSkin, btnTxtCol, () =>
                    {
                        if (ScorchedFirebaseManager.Instance != null)
                        {
                            string targetAvatar = capturedEquipped ? "avatar_default_01_nomad" : capturedId;
                            ScorchedFirebaseManager.Instance.TryEquipAvatar(targetAvatar, out string msg);
                            if (_avatarStatusText != null) _avatarStatusText.text = msg;
                            RefreshAllUI();
                        }
                    });
                var eqRt = eqBtn.GetComponent<RectTransform>();
                eqRt.anchorMin = new Vector2(0.5f, 0f);
                eqRt.anchorMax = new Vector2(0.5f, 0f);
                eqRt.pivot = new Vector2(0.5f, 0f);
                eqRt.anchoredPosition = new Vector2(0f, 12f);

                _spawnedAvatarCards.Add(cardGo);
            }
        }
        #endregion

        #region 5. Competitive Faction Leaderboard Modal (/leaderboard.json)
        private void BuildLeaderboardModal()
        {
            _leaderboardModal = CreateModalWindow("Modal_Leaderboard", new Vector2(980f, 600f),
                "// GLOBAL COMPETITIVE FACTION LEADERBOARD (FIREBASE LIVE)", out Transform contentRoot);

            _leaderboardStatusText = CreateLabel("LbStatus", contentRoot, "CONNECTING TO LIVE FIREBASE DATABASE (/leaderboard)...",
                11, FontStyle.Bold, TextAnchor.MiddleLeft, new Color(0.35f, 0.95f, 0.65f, 1f),
                new Vector2(32f, -48f), new Vector2(760f, 24f), new Vector2(0f, 1f));

            var refreshBtn = CreateSkinnedButton("Btn_RefreshLeaderboard", contentRoot, "REFRESH", new Vector2(104f, 30f),
                "ui_btn_clean_tactical", Color.white, () => RefreshLeaderboardModal());
            var refRt = refreshBtn.GetComponent<RectTransform>();
            refRt.anchorMin = new Vector2(1f, 1f);
            refRt.anchorMax = new Vector2(1f, 1f);
            refRt.pivot = new Vector2(1f, 1f);
            refRt.anchoredPosition = new Vector2(-142f, -18f);

            // Scrollable Viewport so all real Firebase database operatives can be browsed cleanly
            var viewportGo = CreateUIObject("LeaderboardViewport", contentRoot);
            var vpRt = viewportGo.GetComponent<RectTransform>();
            vpRt.anchorMin = new Vector2(0f, 1f);
            vpRt.anchorMax = new Vector2(0f, 1f);
            vpRt.pivot = new Vector2(0f, 1f);
            vpRt.anchoredPosition = new Vector2(32f, -84f);
            vpRt.sizeDelta = new Vector2(916f, 476f);
            viewportGo.AddComponent<RectMask2D>();
            var vpBg = viewportGo.AddComponent<Image>();
            vpBg.color = new Color(0.02f, 0.03f, 0.04f, 0.35f);

            var scroll = viewportGo.AddComponent<ScrollRect>();
            scroll.horizontal = false;
            scroll.vertical = true;
            scroll.movementType = ScrollRect.MovementType.Clamped;
            scroll.scrollSensitivity = 28f;
            scroll.viewport = vpRt;

            var rowsGo = CreateUIObject("LeaderboardRows", viewportGo.transform);
            var rowsRt = rowsGo.GetComponent<RectTransform>();
            rowsRt.anchorMin = new Vector2(0f, 1f);
            rowsRt.anchorMax = new Vector2(1f, 1f);
            rowsRt.pivot = new Vector2(0.5f, 1f);
            rowsRt.anchoredPosition = Vector2.zero;
            rowsRt.sizeDelta = new Vector2(0f, 476f);
            scroll.content = rowsRt;
            _leaderboardRowsContainer = rowsGo.transform;

            _leaderboardModal.SetActive(false);
        }

        private void RefreshLeaderboardModal()
        {
            if (_leaderboardRowsContainer == null) return;
            var fb = ScorchedFirebaseManager.Instance;
            if (fb == null) return;

            if (_leaderboardStatusText != null)
            {
                _leaderboardStatusText.color = new Color(0.96f, 0.74f, 0.24f, 1f);
                _leaderboardStatusText.text = "FETCHING LIVE RANKINGS FROM FIREBASE DATABASE (/leaderboard)...";
            }

            // Show cached real cloud entries immediately while fetching fresh live data
            if (fb.CachedGlobalLeaderboard != null && fb.CachedGlobalLeaderboard.Count > 0)
            {
                PopulateLeaderboardRows(fb.CachedGlobalLeaderboard, isLiveCloud: true);
            }

            fb.FetchGlobalLeaderboard((entries, cloudOk) =>
            {
                if (this == null || _leaderboardRowsContainer == null) return;
                PopulateLeaderboardRows(entries, cloudOk);
            });
        }

        private void PopulateLeaderboardRows(IReadOnlyList<LeaderboardCloudEntry> entries, bool isLiveCloud)
        {
            if (_leaderboardRowsContainer == null) return;
            for (int i = 0; i < _spawnedLeaderboardRows.Count; i++)
            {
                if (_spawnedLeaderboardRows[i] != null) Destroy(_spawnedLeaderboardRows[i]);
            }
            _spawnedLeaderboardRows.Clear();

            var fb = ScorchedFirebaseManager.Instance;
            string localUid = fb != null && fb.CurrentProfile != null ? fb.CurrentProfile.uid : string.Empty;

            if (entries == null || entries.Count == 0)
            {
                if (_leaderboardStatusText != null)
                {
                    _leaderboardStatusText.color = isLiveCloud ? new Color(0.95f, 0.72f, 0.22f, 1f) : new Color(0.95f, 0.35f, 0.30f, 1f);
                    _leaderboardStatusText.text = isLiveCloud
                        ? "LIVE FIREBASE DATABASE CONNECTED • NO REGISTERED PLAYERS FOUND YET"
                        : "UNABLE TO REACH FIREBASE DATABASE • CHECK CONNECTION AND CLICK REFRESH";
                }
                return;
            }

            int localRankPos = -1;
            int localRp = 0;
            for (int i = 0; i < entries.Count; i++)
            {
                if (!string.IsNullOrEmpty(localUid) && string.Equals(entries[i].uid, localUid, StringComparison.OrdinalIgnoreCase))
                {
                    localRankPos = i + 1;
                    localRp = entries[i].rankPoints;
                    break;
                }
            }

            if (_leaderboardStatusText != null)
            {
                _leaderboardStatusText.color = isLiveCloud ? new Color(0.35f, 0.95f, 0.65f, 1f) : new Color(0.95f, 0.72f, 0.22f, 1f);
                string selfSummary = localRankPos > 0 ? $"  •  YOUR RANK: #{localRankPos} ({localRp} RP)" : "";
                _leaderboardStatusText.text = isLiveCloud
                    ? $"LIVE FIREBASE DATABASE  •  {entries.Count} REGISTERED OPERATIVES{selfSummary}"
                    : $"OFFLINE SNAPSHOT  •  {entries.Count} OPERATIVES{selfSummary}";
            }

            float rowH = 56f;
            float gap = 6f;
            int maxRows = Mathf.Min(entries.Count, 50);

            var rowsRt = _leaderboardRowsContainer as RectTransform;
            if (rowsRt != null)
            {
                rowsRt.sizeDelta = new Vector2(0f, Mathf.Max(476f, maxRows * (rowH + gap) + 8f));
            }

            for (int i = 0; i < maxRows; i++)
            {
                var e = entries[i];
                bool isLocal = !string.IsNullOrEmpty(localUid) && string.Equals(e.uid, localUid, StringComparison.OrdinalIgnoreCase);

                var rowGo = CreateUIObject($"LbRow_{i}", _leaderboardRowsContainer);
                var rt = rowGo.GetComponent<RectTransform>();
                rt.anchorMin = new Vector2(0f, 1f);
                rt.anchorMax = new Vector2(1f, 1f);
                rt.pivot = new Vector2(0.5f, 1f);
                rt.anchoredPosition = new Vector2(0f, -i * (rowH + gap));
                rt.sizeDelta = new Vector2(0f, rowH);

                var bg = rowGo.AddComponent<Image>();
                Color rowTint = isLocal
                    ? new Color(0.76f, 0.96f, 1.0f, 1f)
                    : (e.hasPremiumPass ? new Color(1.0f, 0.94f, 0.78f, 1f) : Color.white);
                ApplySkinnedSprite(bg, "ui_panel_glass_charcoal", rowTint);
                rowGo.AddComponent<RectMask2D>();

                Color posCol = i == 0
                    ? new Color(1.0f, 0.84f, 0.22f)
                    : (i == 1 ? new Color(0.84f, 0.88f, 0.94f) : (i == 2 ? new Color(0.88f, 0.56f, 0.28f) : new Color(0.68f, 0.74f, 0.82f)));
                CreateLabel("RankPos", rowGo.transform, $"#{i + 1}", 16, FontStyle.Bold, TextAnchor.MiddleCenter,
                    posCol, new Vector2(16f, 0f), new Vector2(46f, rowH), new Vector2(0f, 0.5f));

                // Avatar
                var avGo = CreateUIObject("Avatar", rowGo.transform);
                var avRt = avGo.GetComponent<RectTransform>();
                avRt.anchorMin = new Vector2(0f, 0.5f);
                avRt.anchorMax = new Vector2(0f, 0.5f);
                avRt.pivot = new Vector2(0f, 0.5f);
                avRt.anchoredPosition = new Vector2(68f, 0f);
                avRt.sizeDelta = new Vector2(40f, 40f);
                var avImg = avGo.AddComponent<Image>();
                avImg.sprite = ScorchedFirebaseManager.LoadAvatarSprite(e.equippedAvatarId);
                avImg.preserveAspect = true;

                // Emblem
                var emGo = CreateUIObject("Emblem", rowGo.transform);
                var emRt = emGo.GetComponent<RectTransform>();
                emRt.anchorMin = new Vector2(0f, 0.5f);
                emRt.anchorMax = new Vector2(0f, 0.5f);
                emRt.pivot = new Vector2(0f, 0.5f);
                emRt.anchoredPosition = new Vector2(116f, 0f);
                emRt.sizeDelta = new Vector2(38f, 38f);
                var emImg = emGo.AddComponent<Image>();
                emImg.sprite = ScorchedFirebaseManager.GetRankEmblemSprite(e.rankTitle);
                emImg.preserveAspect = true;

                string youTag = isLocal ? " (YOU)" : "";
                string passTag = e.hasPremiumPass ? " [★ BLACKCELL]" : "";
                var lbName = CreateLabel("Name", rowGo.transform, $"[LVL {Mathf.Max(1, e.level)}] {e.displayName}{youTag}{passTag}",
                    14, FontStyle.Bold, TextAnchor.MiddleLeft, isLocal ? new Color(0.45f, 0.96f, 1f) : Color.white,
                    new Vector2(166f, 0f), new Vector2(316f, rowH), new Vector2(0f, 0.5f));
                ApplySafeTextAndMask(rowGo, lbName, 4f, 2f, 9, 14, false);

                var lbRank = CreateLabel("RankTitle", rowGo.transform, $"{e.rankTitle} ({e.rankPoints} RP)",
                    13, FontStyle.Bold, TextAnchor.MiddleLeft, new Color(1.0f, 0.80f, 0.25f),
                    new Vector2(490f, 0f), new Vector2(240f, rowH), new Vector2(0f, 0.5f));
                ApplySafeTextAndMask(rowGo, lbRank, 4f, 2f, 9, 13, false);

                var lbStats = CreateLabel("Stats", rowGo.transform, $"KILLS: {e.totalKills}  •  WINS: {e.matchesWon}",
                    12, FontStyle.Bold, TextAnchor.MiddleRight, new Color(0.75f, 0.88f, 0.98f),
                    new Vector2(-24f, 0f), new Vector2(180f, rowH), new Vector2(1f, 0.5f));
                ApplySafeTextAndMask(rowGo, lbStats, 4f, 2f, 9, 12, false);

                _spawnedLeaderboardRows.Add(rowGo);
            }
        }
        #endregion

        #region 6. Startup Auth Gate, Google Authentication & Multi-Client Cloud Modal
        private void BuildStartupAuthGateModal()
        {
            _startupAuthGateModal = CreateModalWindow("Modal_StartupAuthGate", new Vector2(580f, 340f),
                "// SCORCHED // OPERATIVE AUTHENTICATION", out Transform contentRoot);

            // Mandatory gate at startup: hide X close button so user explicitly chooses Google or Guest
            var closeTr = contentRoot.Find("Btn_CloseModal");
            if (closeTr != null) closeTr.gameObject.SetActive(false);

            var desc = CreateLabel("AuthGateSubLbl", contentRoot,
                "CHOOSE HOW YOU WANT TO DEPLOY:\nSIGN IN WITH GOOGLE TO LOAD CROSS-DEVICE CLOUD PROGRESS, OR PLAY LOCALLY AS A GUEST.",
                12, FontStyle.Bold, TextAnchor.MiddleCenter, new Color(0.84f, 0.89f, 0.94f),
                new Vector2(0f, -92f), new Vector2(500f, 52f), new Vector2(0.5f, 1f));
            ApplySafeTextAndMask(_startupAuthGateModal, desc, 6f, 2f, 9, 12, true);

            var googleBtn = CreateSkinnedButton("Btn_StartupGoogleSignIn", contentRoot,
                "SIGN IN WITH GOOGLE", new Vector2(420f, 54f),
                "ui_btn_clean_amber_cta", Color.white, () =>
                {
                    OpenGoogleAuthModal(true);
                });
            var gRt = googleBtn.GetComponent<RectTransform>();
            gRt.anchorMin = new Vector2(0.5f, 1f);
            gRt.anchorMax = new Vector2(0.5f, 1f);
            gRt.pivot = new Vector2(0.5f, 1f);
            gRt.anchoredPosition = new Vector2(0f, -168f);

            var guestBtn = CreateSkinnedButton("Btn_StartupPlayGuest", contentRoot,
                "PLAY AS GUEST", new Vector2(420f, 50f),
                "ui_btn_clean_tactical", new Color(0.75f, 0.96f, 0.80f), () =>
                {
                    var fb = ScorchedFirebaseManager.Instance;
                    fb?.ContinueAsGuest();
                    CloseAllModals();
                    RefreshAllUI();
                    if (fb != null && fb.NeedsCustomCallsign)
                    {
                        OpenCallsignModal(true);
                    }
                });
            var guRt = guestBtn.GetComponent<RectTransform>();
            guRt.anchorMin = new Vector2(0.5f, 1f);
            guRt.anchorMax = new Vector2(0.5f, 1f);
            guRt.pivot = new Vector2(0.5f, 1f);
            guRt.anchoredPosition = new Vector2(0f, -238f);

            _startupAuthGateModal.SetActive(false);
        }

        private void BuildGoogleAuthModal()
        {
            _googleAuthModal = CreateModalWindow("Modal_GoogleAuthentication", new Vector2(680f, 420f),
                "// GOOGLE AUTHENTICATION & FIREBASE CLOUD", out Transform contentRoot);

            // If opened from Startup Auth Gate (not signed in yet), closing returns to Startup Auth Gate instead of bypassing auth
            var closeTr = contentRoot.Find("Btn_CloseModal");
            if (closeTr != null && closeTr.GetComponent<Button>() is Button closeBtn)
            {
                closeBtn.onClick.RemoveAllListeners();
                closeBtn.onClick.AddListener(() =>
                {
                    var fb = ScorchedFirebaseManager.Instance;
                    if (_openedAuthFromStartupGate && fb != null && !fb.HasChosenStartupAuthMode)
                    {
                        OpenStartupAuthGateModal();
                    }
                    else
                    {
                        CloseAllModals();
                    }
                });
            }

            var gIconGo = CreateUIObject("GoogleGIcon", contentRoot);
            var gRt = gIconGo.GetComponent<RectTransform>();
            gRt.anchorMin = new Vector2(0f, 1f);
            gRt.anchorMax = new Vector2(0f, 1f);
            gRt.pivot = new Vector2(0f, 1f);
            gRt.anchoredPosition = new Vector2(30f, -18f);
            gRt.sizeDelta = new Vector2(36f, 36f);
            var gImg = gIconGo.AddComponent<Image>();
            gImg.sprite = ScorchedFirebaseManager.LoadProgressionSprite("icon_google_g");
            gImg.preserveAspect = true;

            var browserBtn = CreateSkinnedButton("Btn_BrowserGoogleOAuth", contentRoot,
                "SIGN IN VIA BROWSER GOOGLE OAUTH 2.0 (127.0.0.1:51789)", new Vector2(580f, 44f),
                "ui_btn_clean_tactical", new Color(0.78f, 0.92f, 1.0f), () =>
                {
                    ScorchedFirebaseManager.Instance?.StartBrowserGoogleOAuthLoopback();
                    if (_authModalStatusText != null)
                        _authModalStatusText.text = "OPENED SYSTEM BROWSER ON 127.0.0.1:51789 — COMPLETE GOOGLE SIGN-IN";
                });
            var bRt = browserBtn.GetComponent<RectTransform>();
            bRt.anchorMin = new Vector2(0.5f, 1f);
            bRt.anchorMax = new Vector2(0.5f, 1f);
            bRt.pivot = new Vector2(0.5f, 1f);
            bRt.anchoredPosition = new Vector2(0f, -86f);

            CreateLabel("EmailLbl", contentRoot, "GOOGLE ACCOUNT EMAIL:", 11, FontStyle.Bold, TextAnchor.MiddleLeft,
                new Color(0.78f, 0.84f, 0.90f), new Vector2(50f, -148f), new Vector2(400f, 20f), new Vector2(0f, 1f));
            _authEmailInput = CreateStyledInputField("Input_GoogleEmail", contentRoot, "", new Vector2(0f, -174f), new Vector2(580f, 38f), "Enter Google email (e.g. player@gmail.com)...");

            CreateLabel("NameLbl", contentRoot, "OPTIONAL CALLSIGN (LEAVE BLANK TO LOAD FIREBASE OR KEEP GUEST NAME):", 11, FontStyle.Bold, TextAnchor.MiddleLeft,
                new Color(0.78f, 0.84f, 0.90f), new Vector2(50f, -226f), new Vector2(580f, 20f), new Vector2(0f, 1f));
            _authNameInput = CreateStyledInputField("Input_DisplayName", contentRoot, "", new Vector2(0f, -252f), new Vector2(580f, 38f), "Optional custom callsign...");

            var linkBtn = CreateSkinnedButton("Btn_LinkGoogleCloud", contentRoot,
                "SIGN IN / LINK GOOGLE", new Vector2(288f, 44f),
                "ui_btn_clean_amber_cta", Color.white, () =>
                {
                    string email = _authEmailInput != null ? _authEmailInput.text : "";
                    string name = _authNameInput != null ? _authNameInput.text : "";
                    if (string.IsNullOrWhiteSpace(email))
                    {
                        if (_authModalStatusText != null)
                            _authModalStatusText.text = "ENTER A VALID GOOGLE EMAIL ADDRESS TO CONTINUE";
                        return;
                    }
                    if (_authModalStatusText != null)
                        _authModalStatusText.text = $"CHECKING FIREBASE ACCOUNT ({email.Trim().ToLowerInvariant()})...";
                    ScorchedFirebaseManager.Instance?.SignInWithGoogleAccount(email, name);
                });
            var lRt = linkBtn.GetComponent<RectTransform>();
            lRt.anchorMin = new Vector2(0.5f, 1f);
            lRt.anchorMax = new Vector2(0.5f, 1f);
            lRt.pivot = new Vector2(0.5f, 1f);
            lRt.anchoredPosition = new Vector2(-146f, -308f);

            var guestBtn = CreateSkinnedButton("Btn_ContinueGuest", contentRoot,
                "PLAY AS GUEST", new Vector2(150f, 44f),
                "ui_btn_clean_tactical", new Color(0.72f, 0.96f, 0.78f), () =>
                {
                    string name = _authNameInput != null ? _authNameInput.text : "";
                    var fb = ScorchedFirebaseManager.Instance;
                    fb?.ContinueAsGuest(name);
                    CloseAllModals();
                    RefreshAllUI();
                    if (fb != null && fb.NeedsCustomCallsign)
                    {
                        OpenCallsignModal(true);
                    }
                });
            var gBtnRt = guestBtn.GetComponent<RectTransform>();
            gBtnRt.anchorMin = new Vector2(0.5f, 1f);
            gBtnRt.anchorMax = new Vector2(0.5f, 1f);
            gBtnRt.pivot = new Vector2(0.5f, 1f);
            gBtnRt.anchoredPosition = new Vector2(82f, -308f);

            var logoutBtn = CreateSkinnedButton("Btn_SignOutGoogle", contentRoot,
                "LOGOUT", new Vector2(124f, 44f),
                "ui_btn_clean_tactical", new Color(1.0f, 0.50f, 0.42f), () =>
                {
                    ScorchedFirebaseManager.Instance?.SignOut();
                    if (_authEmailInput != null) _authEmailInput.text = "";
                    if (_authNameInput != null) _authNameInput.text = "";
                    OpenStartupAuthGateModal();
                });
            var loRt = logoutBtn.GetComponent<RectTransform>();
            loRt.anchorMin = new Vector2(0.5f, 1f);
            loRt.anchorMax = new Vector2(0.5f, 1f);
            loRt.pivot = new Vector2(0.5f, 1f);
            loRt.anchoredPosition = new Vector2(228f, -308f);

            _authModalStatusText = CreateLabel("AuthModalStatus", contentRoot,
                "READY // SUPPORTS SAFE GUEST-TO-GOOGLE MERGE + BROWSER OAUTH 2.0",
                10, FontStyle.Bold, TextAnchor.MiddleCenter, new Color(0.68f, 0.82f, 0.96f),
                new Vector2(0f, 22f), new Vector2(620f, 20f), new Vector2(0.5f, 0f));
            ApplySafeTextAndMask(_googleAuthModal, _authModalStatusText, 6f, 2f, 8, 10, false);

            _googleAuthModal.SetActive(false);
        }
        #endregion

        #region 7. Custom Callsign & Safe Guest-to-Google Merge Conflict Modals
        public void OpenCallsignModal(bool isMandatory = false)
        {
            CloseAllModalsInternal(false);
            MainMenuUIManager.Instance?.ReturnToMainMenuBackdropIfSubPanelOpen();
            _callsignModalMandatory = isMandatory;

            if (_callsignModal != null)
            {
                _callsignModal.SetActive(true);
                _callsignModal.transform.SetAsLastSibling();
                Scorched.Audio.ScorchedAudioManager.Instance?.PlayUIOpen();

                var fb = ScorchedFirebaseManager.Instance;
                var p = fb?.CurrentProfile;
                if (_callsignModalTitleText != null)
                {
                    _callsignModalTitleText.text = isMandatory
                        ? "// CREATE YOUR OPERATIVE CALLSIGN"
                        : "// CHANGE OPERATIVE CALLSIGN";
                }
                if (_callsignInput != null)
                {
                    _callsignInput.text = (p != null && p.hasCreatedCustomCallsign) ? p.displayName : "";
                }
                if (_callsignErrorText != null)
                {
                    _callsignErrorText.text = (fb != null && fb.IsGuestSession)
                        ? "GUEST SESSION: ENTER YOUR CUSTOM IN-GAME NAME (2-20 CHARS)"
                        : "ENTER YOUR CUSTOM IN-GAME NAME (SYNCED TO FIREBASE & SCOREBOARD)";
                    _callsignErrorText.color = new Color(0.75f, 0.86f, 0.96f);
                }
                if (_callsignCancelBtn != null)
                {
                    _callsignCancelBtn.gameObject.SetActive(!isMandatory);
                }
            }
            RefreshLobbyHubVisibility();
        }

        private void BuildCallsignModal()
        {
            _callsignModal = CreateModalWindow("Modal_CallsignSetup", new Vector2(560f, 300f),
                "// CREATE YOUR OPERATIVE CALLSIGN", out Transform contentRoot);

            var hdrTr = contentRoot.Find("ModalHeaderTitle");
            if (hdrTr != null) _callsignModalTitleText = hdrTr.GetComponent<Text>();

            var closeBtnTr = contentRoot.Find("Btn_CloseModal");
            if (closeBtnTr != null) _callsignCancelBtn = closeBtnTr.GetComponent<Button>();

            var callsignPromptLbl = CreateLabel("CallsignPromptLbl", contentRoot, "CHOOSE YOUR UNIQUE CALLSIGN (DISPLAYED IN LOBBY, SCOREBOARD & FIREBASE):",
                11, FontStyle.Bold, TextAnchor.MiddleLeft, new Color(0.80f, 0.86f, 0.92f),
                new Vector2(40f, -82f), new Vector2(480f, 24f), new Vector2(0f, 1f));
            ApplySafeTextAndMask(contentRoot.gameObject, callsignPromptLbl, 0f, 0f, 9, 11, false);

            _callsignInput = CreateStyledInputField("Input_Callsign", contentRoot, "", new Vector2(0f, -116f), new Vector2(480f, 44f), "Enter operative callsign (2-20 chars)...");

            _callsignErrorText = CreateLabel("CallsignErrorText", contentRoot, "",
                11, FontStyle.Bold, TextAnchor.MiddleCenter, new Color(1.0f, 0.42f, 0.36f),
                new Vector2(0f, -174f), new Vector2(480f, 22f), new Vector2(0.5f, 1f));
            ApplySafeTextAndMask(_callsignModal, _callsignErrorText, 4f, 2f, 8, 11, false);

            Button confirmBtn = null;
            confirmBtn = CreateSkinnedButton("Btn_ConfirmCallsign", contentRoot,
                "CONFIRM CALLSIGN", new Vector2(240f, 44f),
                "ui_btn_clean_amber_cta", Color.white, () =>
                {
                    string raw = _callsignInput != null ? _callsignInput.text : "";
                    var fb = ScorchedFirebaseManager.Instance;
                    if (fb == null)
                    {
                        if (_callsignErrorText != null)
                        {
                            _callsignErrorText.text = "FIREBASE MANAGER UNAVAILABLE";
                            _callsignErrorText.color = new Color(1.0f, 0.38f, 0.32f);
                        }
                        return;
                    }

                    if (confirmBtn != null) confirmBtn.interactable = false;
                    if (_callsignErrorText != null)
                    {
                        _callsignErrorText.text = "CHECKING CALLSIGN AVAILABILITY...";
                        _callsignErrorText.color = new Color(0.95f, 0.78f, 0.32f);
                    }

                    fb.SetCustomCallsignValidatedAsync(raw, (ok, msg) =>
                    {
                        if (confirmBtn != null) confirmBtn.interactable = true;
                        if (ok)
                        {
                            CloseAllModals();
                            RefreshAllUI();
                        }
                        else if (_callsignErrorText != null)
                        {
                            _callsignErrorText.text = msg;
                            _callsignErrorText.color = new Color(1.0f, 0.38f, 0.32f);
                        }
                    });
                });
            var cRt = confirmBtn.GetComponent<RectTransform>();
            cRt.anchorMin = new Vector2(0.5f, 1f);
            cRt.anchorMax = new Vector2(0.5f, 1f);
            cRt.pivot = new Vector2(0.5f, 1f);
            cRt.anchoredPosition = new Vector2(0f, -214f);

            _callsignModal.SetActive(false);
        }

        private void BuildMergeConflictModal()
        {
            _mergeConflictModal = CreateModalWindow("Modal_MergeConflict", new Vector2(640f, 380f),
                "// ACCOUNT ALREADY EXISTS IN FIREBASE", out Transform contentRoot);

            CreateLabel("ConflictWarnLbl", contentRoot,
                "CANNOT MERGE GUEST DATA: THIS GOOGLE EMAIL ALREADY HAS AN EXISTING CLOUD ACCOUNT.",
                12, FontStyle.Bold, TextAnchor.MiddleCenter, new Color(1.0f, 0.46f, 0.38f),
                new Vector2(0f, -84f), new Vector2(560f, 26f), new Vector2(0.5f, 1f));

            _mergeConflictSummaryText = CreateLabel("ConflictSummaryText", contentRoot, "",
                12, FontStyle.Bold, TextAnchor.MiddleCenter, new Color(0.88f, 0.92f, 0.96f),
                new Vector2(0f, -124f), new Vector2(560f, 120f), new Vector2(0.5f, 1f));
            ApplySafeTextAndMask(_mergeConflictModal, _mergeConflictSummaryText, 8f, 4f, 10, 13, true);

            var switchBtn = CreateSkinnedButton("Btn_SwitchExistingAccount", contentRoot,
                "SWITCH TO EXISTING ACCOUNT", new Vector2(264f, 44f),
                "ui_btn_clean_amber_cta", Color.white, () =>
                {
                    string targetEmail = _pendingConflictEmail;
                    _pendingConflictEmail = null;
                    CloseAllModals();
                    if (!string.IsNullOrEmpty(targetEmail))
                    {
                        ScorchedFirebaseManager.Instance?.SignInWithGoogleAccount(targetEmail, null, null, true);
                    }
                });
            var swRt = switchBtn.GetComponent<RectTransform>();
            swRt.anchorMin = new Vector2(0.5f, 1f);
            swRt.anchorMax = new Vector2(0.5f, 1f);
            swRt.pivot = new Vector2(0.5f, 1f);
            swRt.anchoredPosition = new Vector2(-142f, -280f);

            var cancelBtn = CreateSkinnedButton("Btn_CancelMergeKeepGuest", contentRoot,
                "CANCEL (KEEP GUEST PROGRESS)", new Vector2(264f, 44f),
                "ui_btn_clean_tactical", new Color(0.75f, 0.96f, 0.80f), () =>
                {
                    _pendingConflictEmail = null;
                    OpenGoogleAuthModal();
                });
            var caRt = cancelBtn.GetComponent<RectTransform>();
            caRt.anchorMin = new Vector2(0.5f, 1f);
            caRt.anchorMax = new Vector2(0.5f, 1f);
            caRt.pivot = new Vector2(0.5f, 1f);
            caRt.anchoredPosition = new Vector2(142f, -280f);

            _mergeConflictModal.SetActive(false);
        }

        private void HandleGoogleMergeConflict(string email, PlayerCloudProfile guestProfile, PlayerCloudProfile existingProfile)
        {
            _pendingConflictEmail = email;
            CloseAllModals();
            MainMenuUIManager.Instance?.ReturnToMainMenuBackdropIfSubPanelOpen();

            if (_mergeConflictModal != null)
            {
                _mergeConflictModal.SetActive(true);
                _mergeConflictModal.transform.SetAsLastSibling();
                if (_mergeConflictSummaryText != null && guestProfile != null && existingProfile != null)
                {
                    _mergeConflictSummaryText.text =
                        $"CURRENT GUEST ({guestProfile.displayName}):\n" +
                        $"LVL {guestProfile.level} • {guestProfile.rankTitle} • {guestProfile.solarCredits:N0} SC • BP TIER {guestProfile.battlePassTier}\n\n" +
                        $"EXISTING GOOGLE ({email} • {existingProfile.displayName}):\n" +
                        $"LVL {existingProfile.level} • {existingProfile.rankTitle} • {existingProfile.solarCredits:N0} SC • BP TIER {existingProfile.battlePassTier}";
                }
            }
            RefreshLobbyHubVisibility();
        }

        private void HandleGoogleMergeSucceeded(string message)
        {
            RefreshAllUI();
        }
        #endregion

        #region Refresh & Event Handlers
        public void RefreshAllUI()
        {
            var fb = ScorchedFirebaseManager.Instance;
            if (fb == null || fb.CurrentProfile == null) return;
            var p = fb.CurrentProfile;

            string currentUid = p.uid ?? "";
            if (!string.Equals(_lastRenderedProfileUid, currentUid, StringComparison.Ordinal))
            {
                _lastRenderedProfileUid = currentUid;
                _bpSelectedPreviewItem = null;
                _currentBpPage = 0;
                if (_bpPreviewRig != null)
                {
                    _bpPreviewRig.PreviewCosmetic(null, p);
                }
            }

            string cleanName = string.IsNullOrWhiteSpace(p.displayName)
                ? "OPERATIVE"
                : p.displayName.Trim().ToUpperInvariant();

            if (_headerAvatarImg != null)
            {
                _headerAvatarImg.sprite = ScorchedFirebaseManager.LoadAvatarSprite(p.equippedAvatarId);
            }
            if (_headerDisplayNameText != null)
            {
                string premTag = p.hasPremiumPass ? " ★" : "";
                _headerDisplayNameText.text = $"{cleanName}{premTag}";
            }
            if (_headerEmailSyncText != null)
            {
                if (!fb.IsGoogleSignedIn)
                {
                    _headerEmailSyncText.text = "[G] SIGN IN";
                    _headerEmailSyncText.color = new Color(1.0f, 0.80f, 0.25f, 1f);
                }
                else
                {
                    _headerEmailSyncText.text = fb.IsCloudConnected ? "[G] CLOUD LIVE" : "[G] LOCAL SYNC";
                    _headerEmailSyncText.color = fb.IsCloudConnected
                        ? new Color(0.45f, 0.96f, 0.72f, 1f)
                        : new Color(0.75f, 0.86f, 0.98f, 1f);
                }
            }
            if (_headerRankEmblemImg != null)
            {
                _headerRankEmblemImg.sprite = ScorchedFirebaseManager.GetRankEmblemSprite(p.rankTitle);
            }
            if (_headerRankTitleText != null)
            {
                _headerRankTitleText.text = $"LVL {p.level} • {p.rankTitle}";
            }
            if (_headerLevelXpText != null)
            {
                _headerLevelXpText.text = $"LVL {p.level} ({p.currentXP}/{ScorchedFirebaseManager.XpPerAccountLevel} XP)  |  BP TIER {p.battlePassTier}/50 ({fb.GetEffectiveXpMultiplier():0.00}x XP)";
            }
            if (_headerXpFillRt != null)
            {
                float ratio = Mathf.Clamp01((float)p.currentXP / ScorchedFirebaseManager.XpPerAccountLevel);
                _headerXpFillRt.anchorMax = new Vector2(Mathf.Max(0.06f, ratio), 1f);
            }
            if (_headerCreditsValueText != null)
            {
                _headerCreditsValueText.text = $"{p.solarCredits:N0} SC";
            }

            RefreshLobbyHubData();

            if (_battlePassModal != null && _battlePassModal.activeSelf) RefreshBattlePassModal();
            if (_storeModal != null && _storeModal.activeSelf) RefreshStoreModal();
            if (_avatarModal != null && _avatarModal.activeSelf) RefreshAvatarModal();
            if (_leaderboardModal != null && _leaderboardModal.activeSelf) RefreshLeaderboardModal();
            if (_careerProfileUi != null && _careerProfileUi.IsOpen) _careerProfileUi.Refresh();
        }

        public void RefreshLobbyHubData()
        {
            var fb = ScorchedFirebaseManager.Instance;
            if (fb == null || fb.CurrentProfile == null) return;
            var p = fb.CurrentProfile;

            string cleanName = string.IsNullOrWhiteSpace(p.displayName)
                ? "OPERATIVE"
                : p.displayName.Trim().ToUpperInvariant();

            if (_hubOverheadRankImg != null)
            {
                _hubOverheadRankImg.sprite = ScorchedFirebaseManager.GetRankEmblemSprite(p.rankTitle);
            }
            if (_hubOverheadTagText != null)
            {
                string cloudTag = !fb.IsGoogleSignedIn ? "SIGN IN TO SYNC" : (fb.IsCloudConnected ? "☁ LIVE" : "☁ LOCAL");
                _hubOverheadTagText.text = $"LVL {p.level}  •  {p.rankTitle}  •  {cleanName}  •  {cloudTag}";
            }

            UpdateDirectiveRow(0, p.totalFoodDelivered, 10, $"{p.totalFoodDelivered} / 10");
            UpdateDirectiveRow(1, p.totalWaterDelivered, 10, $"{p.totalWaterDelivered} / 10");
            int medAmmo = p.totalBandagesDelivered + p.totalAmmoDelivered;
            UpdateDirectiveRow(2, medAmmo, 15, $"{medAmmo} / 15");
            int killsWins = p.totalKills + p.matchesWon;
            UpdateDirectiveRow(3, killsWins, 10, $"{p.totalKills}K / {p.matchesWon}W");

            if (_directiveFooterText != null)
            {
                _directiveFooterText.text = $"BP TIER {p.battlePassTier}/50  •  {fb.GetEffectiveXpMultiplier():0.00}x XP ACTIVE";
            }

            if (_hubBoostRankText != null)
            {
                _hubBoostRankText.text = $"{p.rankTitle} ({p.rankPoints} RP)";
            }
            if (_hubBoostMultiplierText != null)
            {
                string passBadge = p.hasPremiumPass ? "BLACKCELL PASS" : "STANDARD PASS";
                _hubBoostMultiplierText.text = $"{fb.GetEffectiveXpMultiplier():0.00}x XP RATE • {passBadge} T{p.battlePassTier}/50";
            }

            var menu = MainMenuUIManager.Instance;
            var weather = menu != null ? menu.CurrentWeatherMode : Scorched.Survival.WeatherAnomalyMode.SolarDrought;
            var gameMode = menu != null ? menu.SelectedGameMode : Scorched.Combat.GameMode.FreeForAll;
            int maxPlayers = menu != null ? menu.SelectedMaxPlayers : 4;

            bool isPve = gameMode == Scorched.Combat.GameMode.PvE;
            string weatherTitle;
            string weatherSub;
            Color weatherColor;
            if (isPve)
            {
                weatherTitle = "RAINY & STORMY NIGHT";
                weatherSub = "PVE Map • Fog, Lightning & Hypothermia (No Flood)";
                weatherColor = new Color(0.24f, 0.90f, 0.82f, 1f);
            }
            else
            {
                switch (weather)
                {
                    case Scorched.Survival.WeatherAnomalyMode.MonsoonDeluge:
                        weatherTitle = "MONSOON DELUGE";
                        weatherSub = "Rising Floodwater • Hypothermia & Lightning";
                        weatherColor = new Color(0.24f, 0.90f, 0.82f, 1f);
                        break;
                    case Scorched.Survival.WeatherAnomalyMode.Random:
                        weatherTitle = "RANDOM ANOMALY";
                        weatherSub = "Randomized Dual-Climate Catastrophe";
                        weatherColor = new Color(1.00f, 0.48f, 0.36f, 1f);
                        break;
                    default:
                        weatherTitle = "SOLAR DROUGHT";
                        weatherSub = "Scorching Heatwaves • Dehydration Surge";
                        weatherColor = new Color(1.00f, 0.74f, 0.18f, 1f);
                        break;
                }
            }

            if (_hubCycleWeatherBtn != null)
            {
                _hubCycleWeatherBtn.gameObject.SetActive(!isPve);
                bool monsoonOk = fb.IsMonsoonDelugeUnlocked();
                int dDone = Mathf.Min(fb.DroughtMatchesCompleted, ScorchedFirebaseManager.RequiredDroughtMatchesForMonsoon);
                var cycleTxt = _hubCycleWeatherBtn.GetComponentInChildren<Text>();
                if (cycleTxt != null)
                {
                    cycleTxt.text = monsoonOk
                        ? "CYCLE WEATHER ANOMALY ↻"
                        : $"MONSOON LOCKED ({dDone}/{ScorchedFirebaseManager.RequiredDroughtMatchesForMonsoon} DROUGHT)";
                }
                ApplyButtonLockOverlay(_hubCycleWeatherBtn, !monsoonOk, "LOCKED", Color.white);
            }

            // Update PVE mode card lock status dynamically
            bool pveUnlocked = fb.IsPveModeUnlocked();
            if (_pveCardLockOverlay != null)
            {
                _pveCardLockOverlay.SetActive(!pveUnlocked);
            }
            if (_pveCardLockReqText != null && !pveUnlocked)
            {
                if (!fb.IsMonsoonDelugeUnlocked())
                {
                    int dDone = Mathf.Min(fb.DroughtMatchesCompleted, ScorchedFirebaseManager.RequiredDroughtMatchesForMonsoon);
                    _pveCardLockReqText.text = $"5 DROUGHT ({dDone}/5) + 1 MONSOON";
                }
                else
                {
                    int mDone = Mathf.Min(fb.MonsoonMatchesCompleted, ScorchedFirebaseManager.RequiredMonsoonMatchesForPve);
                    _pveCardLockReqText.text = $"PLAY 1 MONSOON ({mDone}/1)";
                }
            }
            if (_modeCardTitles[2] != null)
            {
                _modeCardTitles[2].text = pveUnlocked ? "PVE" : "PVE [LOCKED]";
                _modeCardTitles[2].color = pveUnlocked ? Color.white : new Color(1.0f, 0.56f, 0.42f, 1f);
            }
            if (_modeCardSubs[2] != null)
            {
                if (pveUnlocked)
                {
                    _modeCardSubs[2].text = "Co-op Survival • No PvP";
                    _modeCardSubs[2].color = new Color(0.78f, 0.85f, 0.92f, 1f);
                }
                else if (!fb.IsMonsoonDelugeUnlocked())
                {
                    int dDone = Mathf.Min(fb.DroughtMatchesCompleted, ScorchedFirebaseManager.RequiredDroughtMatchesForMonsoon);
                    _modeCardSubs[2].text = $"Need {dDone}/5 Drought + 1 Monsoon";
                    _modeCardSubs[2].color = new Color(1.0f, 0.68f, 0.54f, 0.95f);
                }
                else
                {
                    int mDone = Mathf.Min(fb.MonsoonMatchesCompleted, ScorchedFirebaseManager.RequiredMonsoonMatchesForPve);
                    _modeCardSubs[2].text = $"Play 1 Monsoon Deluge ({mDone}/1)";
                    _modeCardSubs[2].color = new Color(1.0f, 0.68f, 0.54f, 0.95f);
                }
            }
            if (_modeCardBgs[2] != null)
            {
                _modeCardBgs[2].color = pveUnlocked ? Color.white : new Color(0.42f, 0.44f, 0.48f, 0.95f);
            }

            if (_hubAnomalyModeText != null)
            {
                _hubAnomalyModeText.text = weatherTitle;
                _hubAnomalyModeText.color = weatherColor;
            }
            if (_hubAnomalySubText != null)
            {
                _hubAnomalySubText.text = weatherSub;
            }
            if (_hubDeploySubText != null)
            {
                string modeLabel = gameMode switch
                {
                    Scorched.Combat.GameMode.RankedFreeForAll => "RANKED FFA",
                    Scorched.Combat.GameMode.PvE => "PVE CO-OP • PVE MAP",
                    Scorched.Combat.GameMode.TeamMatch => "TEAM MATCH (4v4)",
                    _ => "FFA"
                };
                _hubDeploySubText.text = $"{modeLabel} • {weatherTitle} • MAX {maxPlayers}";
            }
        }

        private void UpdateDirectiveRow(int index, int value, int target, string label)
        {
            if (index < 0 || index >= _directiveProgressTexts.Length) return;
            if (_directiveProgressTexts[index] != null)
            {
                _directiveProgressTexts[index].text = label;
            }
            if (_directiveFillRts[index] != null)
            {
                float ratio = target > 0 ? Mathf.Clamp01((float)value / target) : 0f;
                _directiveFillRts[index].anchorMax = new Vector2(Mathf.Max(0.06f, ratio), 1f);
            }
        }

        private void HandleGoogleAuthFinished(bool needsCallsign)
        {
            CloseAllModals();
            RefreshAllUI();
            if (needsCallsign)
            {
                OpenCallsignModal(true);
            }
        }

        private void HandleProfileUpdated(PlayerCloudProfile profile)
        {
            RefreshAllUI();
            var fb = ScorchedFirebaseManager.Instance;
            if (_topHeaderBar != null && _topHeaderBar.activeSelf && !HasOpenModal &&
                fb != null && fb.HasChosenStartupAuthMode && !fb.IsAwaitingCloudAuthResponse && fb.NeedsCustomCallsign)
            {
                OpenCallsignModal(true);
            }
        }

        private void HandleSyncStatusChanged(string status)
        {
            RefreshAllUI();
        }

        private void HandleProgressionToast(string toast)
        {
            if (_headerToastBannerText != null)
            {
                _headerToastBannerText.text = toast;
            }
        }
        #endregion

        #region Custom-Skinned UI Factory Helpers
        private GameObject CreateModalWindow(string name, Vector2 size, string title, out Transform windowRoot)
        {
            var backdrop = CreateUIObject(name, _overlayParent);
            var bRt = backdrop.GetComponent<RectTransform>();
            bRt.anchorMin = Vector2.zero;
            bRt.anchorMax = Vector2.one;
            bRt.sizeDelta = Vector2.zero;

            var bImg = backdrop.AddComponent<Image>();
            bImg.color = new Color(0.02f, 0.03f, 0.04f, 0.80f);

            var win = CreateUIObject("WindowFrame", backdrop.transform);
            windowRoot = win.transform;
            var wRt = win.GetComponent<RectTransform>();
            wRt.anchorMin = new Vector2(0.5f, 0.5f);
            wRt.anchorMax = new Vector2(0.5f, 0.5f);
            wRt.pivot = new Vector2(0.5f, 0.5f);
            wRt.anchoredPosition = new Vector2(0f, -24f);
            wRt.sizeDelta = size;

            var wImg = win.AddComponent<Image>();
            ApplySkinnedSprite(wImg, "ui_panel_glass_charcoal", Color.white);
            win.AddComponent<RectMask2D>();

            var modalHdr = CreateLabel("ModalHeaderTitle", win.transform, title, 17, FontStyle.Bold, TextAnchor.MiddleLeft,
                new Color(1.0f, 0.76f, 0.20f, 1f), new Vector2(78f, -18f), new Vector2(size.x - 230f, 26f), new Vector2(0f, 1f));
            ApplySafeTextAndMask(win, modalHdr, 4f, 2f, 11, 17, false);

            var closeBtn = CreateSkinnedButton("Btn_CloseModal", win.transform, "CLOSE [X]", new Vector2(104f, 38f),
                "ui_btn_clean_tactical", new Color(1.0f, 0.72f, 0.72f), CloseAllModals);
            var cRt = closeBtn.GetComponent<RectTransform>();
            cRt.anchorMin = new Vector2(1f, 1f);
            cRt.anchorMax = new Vector2(1f, 1f);
            cRt.pivot = new Vector2(1f, 1f);
            cRt.anchoredPosition = new Vector2(-20f, -20f);

            return backdrop;
        }

        public static void ApplySkinnedSprite(Image img, string spriteName, Color tint)
        {
            if (img == null) return;
            Sprite s = ScorchedFirebaseManager.LoadCustomHudSprite(spriteName);
            if (s != null)
            {
                img.sprite = s;
                img.type = s.border.sqrMagnitude > 0f ? Image.Type.Sliced : Image.Type.Simple;
                img.color = tint;
            }
            else
            {
                img.sprite = ProceduralUISprites.GetRoundedBoxSprite();
                img.type = Image.Type.Sliced;
                img.color = tint * new Color(0.14f, 0.16f, 0.18f, 0.96f);
            }
        }

        private Button CreateSkinnedButton(string name, Transform parent, string label, Vector2 size, string skinName, Color textColor, UnityEngine.Events.UnityAction onClick)
        {
            var go = CreateUIObject(name, parent);
            var rt = go.GetComponent<RectTransform>();
            rt.sizeDelta = size;

            var img = go.AddComponent<Image>();
            ApplySkinnedSprite(img, skinName, Color.white);

            var btn = go.AddComponent<Button>();
            btn.targetGraphic = img;
            var colors = btn.colors;
            colors.normalColor = Color.white;
            colors.highlightedColor = new Color(1.15f, 1.15f, 1.15f, 1f);
            colors.pressedColor = new Color(0.82f, 0.82f, 0.82f, 1f);
            btn.colors = colors;
            if (onClick != null) btn.onClick.AddListener(onClick);

            var txt = CreateLabel("Label", go.transform, label, 12, FontStyle.Bold, TextAnchor.MiddleCenter,
                textColor, Vector2.zero, size, new Vector2(0.5f, 0.5f));
            txt.raycastTarget = false;
            ApplySafeTextAndMask(go, txt, 10f, 4f, 8, 13, false);

            return btn;
        }

        public static void ApplySafeTextAndMask(GameObject container, Text label, float padX, float padY, int minFontSize = 9, int maxFontSize = 16, bool allowWrap = false)
        {
            if (container != null && container.GetComponent<RectMask2D>() == null)
            {
                container.AddComponent<RectMask2D>();
            }

            if (label == null) return;

            var rt = label.GetComponent<RectTransform>();
            if (rt != null && label.transform.parent == container?.transform &&
                rt.anchorMin == Vector2.zero && rt.anchorMax == Vector2.one)
            {
                rt.offsetMin = new Vector2(padX, padY);
                rt.offsetMax = new Vector2(-padX, -padY);
            }

            label.resizeTextForBestFit = true;
            label.resizeTextMinSize = Mathf.Max(6, minFontSize);
            label.resizeTextMaxSize = Mathf.Max(label.resizeTextMinSize, maxFontSize);
            label.horizontalOverflow = allowWrap ? HorizontalWrapMode.Wrap : HorizontalWrapMode.Wrap;
            label.verticalOverflow = VerticalWrapMode.Truncate;
        }

        public static void EnforceSafeMasksAndTextInHierarchy(Transform root)
        {
            if (root == null) return;

            var buttons = root.GetComponentsInChildren<Button>(true);
            for (int i = 0; i < buttons.Length; i++)
            {
                if (buttons[i] == null) continue;
                if (buttons[i].GetComponent<RectMask2D>() == null)
                {
                    buttons[i].gameObject.AddComponent<RectMask2D>();
                }
                var texts = buttons[i].GetComponentsInChildren<Text>(true);
                if (texts != null && texts.Length == 1 && texts[0] != null)
                {
                    var label = texts[0];
                    var rt = label.GetComponent<RectTransform>();
                    if (rt != null)
                    {
                        rt.anchorMin = Vector2.zero;
                        rt.anchorMax = Vector2.one;
                        rt.offsetMin = new Vector2(10f, 4f);
                        rt.offsetMax = new Vector2(-10f, -4f);
                    }
                    ApplySafeTextAndMask(buttons[i].gameObject, label, 10f, 4f, 8, Mathf.Clamp(label.fontSize, 10, 15), false);
                }
            }
        }

        private InputField CreateStyledInputField(string name, Transform parent, string defaultVal, Vector2 anchoredPos, Vector2 size, string placeholder = "Enter text...")
        {
            var go = CreateUIObject(name, parent);
            var rt = go.GetComponent<RectTransform>();
            rt.anchorMin = new Vector2(0.5f, 1f);
            rt.anchorMax = new Vector2(0.5f, 1f);
            rt.pivot = new Vector2(0.5f, 1f);
            rt.anchoredPosition = anchoredPos;
            rt.sizeDelta = size;

            var bg = go.AddComponent<Image>();
            ApplySkinnedSprite(bg, "ui_btn_clean_tactical", new Color(0.58f, 0.64f, 0.72f, 1f));

            var mask = go.AddComponent<RectMask2D>();
            mask.padding = new Vector4(12f, 4f, 12f, 4f);

            var phGo = CreateUIObject("Placeholder", go.transform);
            var phRt = phGo.GetComponent<RectTransform>();
            phRt.anchorMin = Vector2.zero;
            phRt.anchorMax = Vector2.one;
            phRt.offsetMin = new Vector2(16f, 4f);
            phRt.offsetMax = new Vector2(-16f, -4f);
            var phTxt = phGo.AddComponent<Text>();
            phTxt.font = _font;
            phTxt.fontSize = 13;
            phTxt.fontStyle = FontStyle.Italic;
            phTxt.color = new Color(0.56f, 0.62f, 0.70f, 0.72f);
            phTxt.alignment = TextAnchor.MiddleLeft;
            phTxt.supportRichText = false;
            phTxt.raycastTarget = false;
            phTxt.text = placeholder;

            var textGo = CreateUIObject("Text", go.transform);
            var tRt = textGo.GetComponent<RectTransform>();
            tRt.anchorMin = Vector2.zero;
            tRt.anchorMax = Vector2.one;
            tRt.offsetMin = new Vector2(16f, 4f);
            tRt.offsetMax = new Vector2(-16f, -4f);
            var txt = textGo.AddComponent<Text>();
            txt.font = _font;
            txt.fontSize = 14;
            txt.fontStyle = FontStyle.Bold;
            txt.color = Color.white;
            txt.alignment = TextAnchor.MiddleLeft;
            txt.horizontalOverflow = HorizontalWrapMode.Overflow;
            txt.supportRichText = false;
            txt.raycastTarget = false;

            var input = go.AddComponent<InputField>();
            input.targetGraphic = bg;
            input.textComponent = txt;
            input.placeholder = phTxt;
            input.caretColor = new Color(1.0f, 0.78f, 0.25f, 1f);
            input.selectionColor = new Color(0.95f, 0.62f, 0.14f, 0.35f);
            input.text = defaultVal;
            return input;
        }

        private Text CreateLabel(string name, Transform parent, string text, int fontSize, FontStyle style, TextAnchor align, Color color, Vector2 pos, Vector2 size, Vector2 anchor)
        {
            var go = CreateUIObject(name, parent);
            var rt = go.GetComponent<RectTransform>();
            rt.anchorMin = anchor;
            rt.anchorMax = anchor;
            rt.pivot = anchor;
            rt.anchoredPosition = pos;
            rt.sizeDelta = size;

            var txt = go.AddComponent<Text>();
            txt.font = _font;
            txt.text = text;
            txt.fontSize = fontSize;
            txt.fontStyle = style;
            txt.alignment = align;
            txt.color = color;
            txt.raycastTarget = false;
            return txt;
        }

        private static GameObject CreateUIObject(string name, Transform parent)
        {
            var go = new GameObject(name, typeof(RectTransform));
            go.transform.SetParent(parent, false);
            return go;
        }

        /// <summary>
        /// Generates a crisp 64x64 procedural padlock icon Sprite so locked buttons and cards
        /// always display a high-visibility lock icon regardless of font glyph support.
        /// </summary>
        public static Sprite GetPadlockIconSprite()
        {
            if (_cachedPadlockSprite != null) return _cachedPadlockSprite;

            const int size = 64;
            var tex = new Texture2D(size, size, TextureFormat.RGBA32, false)
            {
                name = "T_ProceduralPadlockIcon",
                filterMode = FilterMode.Bilinear,
                wrapMode = TextureWrapMode.Clamp
            };

            var pixels = new Color[size * size];
            for (int y = 0; y < size; y++)
            {
                for (int x = 0; x < size; x++)
                {
                    float fx = x + 0.5f;
                    float fy = y + 0.5f;
                    float alpha = 0f;

                    // 1. Rounded rectangular padlock body: x in [12..52], y in [8..36]
                    float bx = Mathf.Max(0f, Mathf.Abs(fx - 32f) - 16f);
                    float by = Mathf.Max(0f, Mathf.Abs(fy - 22f) - 10f);
                    float bodyDist = Mathf.Sqrt(bx * bx + by * by) - 4.2f;
                    if (bodyDist < 1.0f)
                    {
                        alpha = Mathf.Clamp01(1.0f - bodyDist);
                    }

                    // 2. Shackle arch above body: center (32, 39), outer radius 13.5, inner radius 7.8
                    if (fy >= 33f)
                    {
                        float dx = fx - 32f;
                        float dy = Mathf.Max(0f, fy - 42f);
                        float r = Mathf.Sqrt(dx * dx + dy * dy);
                        float ringDist = Mathf.Abs(r - 10.6f) - 2.9f;
                        if (ringDist < 1.0f)
                        {
                            alpha = Mathf.Max(alpha, Mathf.Clamp01(1.0f - ringDist));
                        }
                    }

                    // 3. Keyhole cutout inside body: circle at (32, 24.5) r=3.6 + slot [29.6..34.4, 14..24]
                    float khCircle = Mathf.Sqrt((fx - 32f) * (fx - 32f) + (fy - 24.5f) * (fy - 24.5f)) - 3.6f;
                    float khSlot = Mathf.Max(Mathf.Abs(fx - 32f) - 2.1f, Mathf.Abs(fy - 19f) - 4.8f);
                    float khDist = Mathf.Min(khCircle, khSlot);
                    if (khDist < 0.8f)
                    {
                        float cutout = Mathf.Clamp01(0.8f - khDist);
                        alpha *= (1.0f - cutout);
                    }

                    pixels[y * size + x] = new Color(1f, 1f, 1f, alpha);
                }
            }

            tex.SetPixels(pixels);
            tex.Apply(false, false);
            _cachedPadlockSprite = Sprite.Create(tex, new Rect(0, 0, size, size), new Vector2(0.5f, 0.5f), 100f);
            return _cachedPadlockSprite;
        }

        /// <summary>
        /// Attaches or updates an unmistakable tactical LOCKED visual overlay on any Button:
        /// dark crimson-tinted plate, bright left Padlock icon, top-right crimson LOCKED badge,
        /// crimson border outline, and muted label color so players immediately recognize it is locked.
        /// </summary>
        public static void ApplyButtonLockOverlay(Button btn, bool isLocked, string badgeText, Color unlockedTextColor)
        {
            if (btn == null) return;

            // Find main button label (direct child "Text" or first Text not inside LockVisualOverlay)
            Text mainLabel = null;
            var allTexts = btn.GetComponentsInChildren<Text>(true);
            for (int i = 0; i < allTexts.Length; i++)
            {
                if (allTexts[i].transform.parent == btn.transform)
                {
                    mainLabel = allTexts[i];
                    break;
                }
            }

            Transform overlayTr = btn.transform.Find("LockVisualOverlay");
            if (!isLocked)
            {
                if (overlayTr != null) overlayTr.gameObject.SetActive(false);
                if (mainLabel != null)
                {
                    mainLabel.color = unlockedTextColor;
                    var lRt = mainLabel.GetComponent<RectTransform>();
                    if (lRt != null)
                    {
                        lRt.anchorMin = Vector2.zero;
                        lRt.anchorMax = Vector2.one;
                        lRt.pivot = new Vector2(0.5f, 0.5f);
                        lRt.offsetMin = new Vector2(8f, 3f);
                        lRt.offsetMax = new Vector2(-8f, -3f);
                    }
                }
                return;
            }

            if (overlayTr == null)
            {
                var overlayGo = CreateUIObject("LockVisualOverlay", btn.transform);
                overlayTr = overlayGo.transform;
                var oRt = overlayGo.GetComponent<RectTransform>();
                oRt.anchorMin = Vector2.zero;
                oRt.anchorMax = Vector2.one;
                oRt.offsetMin = Vector2.zero;
                oRt.offsetMax = Vector2.zero;

                // Dark crimson-slate shroud BEHIND the button text
                var shroud = overlayGo.AddComponent<Image>();
                shroud.color = new Color(0.14f, 0.04f, 0.05f, 0.72f);
                shroud.raycastTarget = false;

                // High-visibility crimson border outline
                var outline = overlayGo.AddComponent<Outline>();
                outline.effectColor = new Color(0.95f, 0.25f, 0.20f, 0.92f);
                outline.effectDistance = new Vector2(1.4f, -1.4f);

                // Left Padlock icon
                var iconGo = CreateUIObject("PadlockIcon", overlayTr);
                var icRt = iconGo.GetComponent<RectTransform>();
                icRt.anchorMin = new Vector2(0f, 0.5f);
                icRt.anchorMax = new Vector2(0f, 0.5f);
                icRt.pivot = new Vector2(0f, 0.5f);
                icRt.anchoredPosition = new Vector2(7f, 0f);
                icRt.sizeDelta = new Vector2(14f, 14f);
                var icImg = iconGo.AddComponent<Image>();
                icImg.sprite = GetPadlockIconSprite();
                icImg.color = new Color(1.0f, 0.48f, 0.34f, 1f);
                icImg.preserveAspect = true;
                icImg.raycastTarget = false;

                // Top-right high-contrast crimson LOCKED badge
                var pillGo = CreateUIObject("LockedBadgePill", overlayTr);
                var pRt = pillGo.GetComponent<RectTransform>();
                pRt.anchorMin = new Vector2(1f, 1f);
                pRt.anchorMax = new Vector2(1f, 1f);
                pRt.pivot = new Vector2(1f, 1f);
                pRt.anchoredPosition = new Vector2(-3f, -2f);
                pRt.sizeDelta = new Vector2(54f, 11f);
                var pBg = pillGo.AddComponent<Image>();
                pBg.color = new Color(0.86f, 0.16f, 0.14f, 0.98f);
                pBg.raycastTarget = false;

                var pTxtGo = CreateUIObject("PillText", pillGo.transform);
                var ptRt = pTxtGo.GetComponent<RectTransform>();
                ptRt.anchorMin = Vector2.zero;
                ptRt.anchorMax = Vector2.one;
                ptRt.offsetMin = Vector2.zero;
                ptRt.offsetMax = Vector2.zero;
                var pt = pTxtGo.AddComponent<Text>();
                pt.font = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
                pt.fontSize = 8;
                pt.fontStyle = FontStyle.Bold;
                pt.alignment = TextAnchor.MiddleCenter;
                pt.color = Color.white;
                pt.raycastTarget = false;
                pt.text = string.IsNullOrEmpty(badgeText) ? "LOCKED" : badgeText;
            }
            else
            {
                overlayTr.gameObject.SetActive(true);
                var pillTxt = overlayTr.Find("LockedBadgePill/PillText")?.GetComponent<Text>();
                if (pillTxt != null)
                {
                    pillTxt.text = string.IsNullOrEmpty(badgeText) ? "LOCKED" : badgeText;
                }
            }

            // Place shroud behind mainLabel so mainLabel stays crisp and legible!
            overlayTr.SetAsFirstSibling();
            if (mainLabel != null)
            {
                mainLabel.transform.SetAsLastSibling();
                mainLabel.color = new Color(1.0f, 0.72f, 0.64f, 0.95f);
                var lRt = mainLabel.GetComponent<RectTransform>();
                if (lRt != null)
                {
                    lRt.anchorMin = Vector2.zero;
                    lRt.anchorMax = Vector2.one;
                    lRt.pivot = new Vector2(0.5f, 0.5f);
                    lRt.offsetMin = new Vector2(23f, 2f);
                    lRt.offsetMax = new Vector2(-8f, -10f);
                }
            }
        }
        #endregion
    }
}
