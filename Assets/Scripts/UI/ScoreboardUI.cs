using System.Collections.Generic;
using Unity.Netcode;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.UI;
using Scorched.Combat;
using Scorched.Inventory;

namespace Scorched.UI
{
    /// <summary>
    /// Dark Tech-Brutalist Scoreboard activated via TAB (supports both hold-to-peek and quick-tap toggle).
    /// Displays active survivors, their faction affiliations, individual delivered points,
    /// and 4 distinct ScorchedCustomBar progress meters (Food, Water, Bandage, Ammo) driven live by FactionManager.
    /// </summary>
    [DisallowMultipleComponent]
    public class ScoreboardUI : MonoBehaviour
    {
        public static ScoreboardUI Instance { get; private set; }

        private Font _font;
        private Sprite _frameSprite;
        private Sprite _trackSprite;
        private Sprite _fillSegmentedSprite;
        private Sprite _fillRazorSprite;

        private GameObject _rootPanel;
        private Text _factionTitleText;
        private Text _quotaSummaryText;
        private GameObject _victoryBannerGo;
        private Text _victoryBannerText;

        private ScorchedCustomBar _foodBar;
        private ScorchedCustomBar _waterBar;
        private ScorchedCustomBar _bandageBar;
        private ScorchedCustomBar _ammoBar;

        private Text _foodValueText;
        private Text _waterValueText;
        private Text _bandageValueText;
        private Text _ammoValueText;

        private RectTransform _rosterContainer;
        private readonly List<GameObject> _rosterRows = new List<GameObject>();
        private readonly List<ulong> _rosterRowClientIds = new List<ulong>();
        private readonly List<Image> _rosterVoiceIcons = new List<Image>();
        private readonly List<PlayerExtractionEntry> _entryScratch = new List<PlayerExtractionEntry>();
        private Sprite _micTransmittingSprite;
        private Sprite _voiceDisabledSprite;

        private bool _isVisible;
        private bool _latchedOpen;
        private float _tabPressStartTime = -1f;

        public bool IsVisible => _isVisible;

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
            if (FactionManager.Instance != null)
            {
                FactionManager.Instance.OnFactionProgressUpdated -= RefreshAll;
            }
        }

        public void Initialize(Font font, Sprite frameSprite, Sprite trackSprite, Sprite fillSegmentedSprite, Sprite fillRazorSprite)
        {
            _font = font;
            _frameSprite = frameSprite;
            _trackSprite = trackSprite;
            _fillSegmentedSprite = fillSegmentedSprite;
            _fillRazorSprite = fillRazorSprite;
            BuildUI();
            SetVisible(false);

            if (FactionManager.Instance != null)
            {
                FactionManager.Instance.OnFactionProgressUpdated -= RefreshAll;
                FactionManager.Instance.OnFactionProgressUpdated += RefreshAll;
            }
        }

        private Unity.Netcode.NetworkObject _boundLocalPlayer;

        public void BindToLocalPlayer(Unity.Netcode.NetworkObject playerObject)
        {
            if (playerObject == null) return;
            _boundLocalPlayer = playerObject;
            if (_isVisible) RefreshAll();
        }

        private void Update()
        {
            if (_boundLocalPlayer == null && NetworkManager.Singleton?.LocalClient?.PlayerObject != null)
            {
                BindToLocalPlayer(NetworkManager.Singleton.LocalClient.PlayerObject);
            }

            var kb = Keyboard.current;
            if (kb == null) return;

            if (ScorchedInputGates.IsGameplayBlocked || ScorchedInputGates.LastUiClosedFrame == Time.frameCount)
            {
                if (_isVisible)
                {
                    _latchedOpen = false;
                    SetVisible(false);
                }
                return;
            }

            if (Scorched.Settings.ScorchedSettingsManager.WasActionPressedThisFrame(kb, Scorched.Settings.ScorchedKeyAction.Scoreboard))
            {
                _tabPressStartTime = Time.unscaledTime;
                if (_latchedOpen)
                {
                    _latchedOpen = false;
                    SetVisible(false);
                    _tabPressStartTime = -1f;
                }
                else
                {
                    SetVisible(true);
                }
            }
            else if (Scorched.Settings.ScorchedSettingsManager.WasActionReleasedThisFrame(kb, Scorched.Settings.ScorchedKeyAction.Scoreboard) && _tabPressStartTime >= 0f)
            {
                float holdDuration = Time.unscaledTime - _tabPressStartTime;
                _tabPressStartTime = -1f;
                if (holdDuration >= 0.22f)
                {
                    // Held TAB to peek -> hide cleanly on release
                    _latchedOpen = false;
                    SetVisible(false);
                }
                else if (_isVisible)
                {
                    // Short tap -> latch open until next TAB or ESC
                    _latchedOpen = true;
                }
            }

            if (_isVisible && kb.escapeKey.wasPressedThisFrame)
            {
                _latchedOpen = false;
                SetVisible(false);
            }

            if (_isVisible)
            {
                UpdateLiveVoiceIcons();
            }
        }

        public void SetVisible(bool visible)
        {
            _isVisible = visible;
            if (_rootPanel != null)
            {
                _rootPanel.SetActive(visible);
            }
            if (visible)
            {
                if (FactionManager.Instance != null)
                {
                    FactionManager.Instance.OnFactionProgressUpdated -= RefreshAll;
                    FactionManager.Instance.OnFactionProgressUpdated += RefreshAll;
                }
                RefreshAll();
            }
        }

        private void BuildUI()
        {
            if (_rootPanel != null) Destroy(_rootPanel);

            _rootPanel = new GameObject("ScoreboardPanel", typeof(RectTransform), typeof(Image), typeof(RectMask2D));
            _rootPanel.transform.SetParent(transform, false);
            var rect = _rootPanel.GetComponent<RectTransform>();
            rect.anchorMin = new Vector2(0.5f, 0.5f);
            rect.anchorMax = new Vector2(0.5f, 0.5f);
            rect.pivot = new Vector2(0.5f, 0.5f);
            rect.anchoredPosition = Vector2.zero;
            rect.sizeDelta = new Vector2(760f, 540f);

            var bg = _rootPanel.GetComponent<Image>();
            bg.sprite = _frameSprite;
            bg.type = _frameSprite != null && _frameSprite.border.sqrMagnitude > 0f ? Image.Type.Sliced : Image.Type.Simple;
            bg.color = new Color(0.08f, 0.09f, 0.11f, 0.96f);

            // Header
            _factionTitleText = CreateLabel("HeaderTitle", _rootPanel.transform, "ADMINISTRATIVE COALITION // EXTRACTION LEDGER",
                16, FontStyle.Bold, TextAnchor.MiddleLeft, new Color(0.96f, 0.65f, 0.14f, 1f),
                new Vector2(24f, -18f), new Vector2(480f, 26f), new Vector2(0f, 1f), new Vector2(0f, 1f));

            _quotaSummaryText = CreateLabel("QuotaSummary", _rootPanel.transform, "QUOTA: 0 / 1000 PTS",
                13, FontStyle.Bold, TextAnchor.MiddleRight, new Color(0.28f, 0.90f, 0.76f, 1f),
                new Vector2(-24f, -18f), new Vector2(210f, 26f), new Vector2(1f, 1f), new Vector2(1f, 1f));

            // Optional Victory Banner Strip
            _victoryBannerGo = new GameObject("VictoryBanner", typeof(RectTransform), typeof(Image));
            _victoryBannerGo.transform.SetParent(_rootPanel.transform, false);
            var vRect = _victoryBannerGo.GetComponent<RectTransform>();
            vRect.anchorMin = new Vector2(0.5f, 1f);
            vRect.anchorMax = new Vector2(0.5f, 1f);
            vRect.pivot = new Vector2(0.5f, 1f);
            vRect.anchoredPosition = new Vector2(0f, -50f);
            vRect.sizeDelta = new Vector2(712f, 28f);
            _victoryBannerGo.GetComponent<Image>().color = new Color(0.14f, 0.48f, 0.34f, 0.95f);
            _victoryBannerText = CreateLabel("VictoryText", _victoryBannerGo.transform, "[ FACTION VICTORY: ADMINISTRATIVE COALITION SECURED ]",
                12, FontStyle.Bold, TextAnchor.MiddleCenter, Color.white, Vector2.zero, new Vector2(700f, 26f), new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f));
            _victoryBannerGo.SetActive(false);

            // 4 Distinct Resource Progress Bars Section (Y: -86 .. -250)
            var barsBox = new GameObject("ResourceBarsContainer", typeof(RectTransform), typeof(Image));
            barsBox.transform.SetParent(_rootPanel.transform, false);
            var bRect = barsBox.GetComponent<RectTransform>();
            bRect.anchorMin = new Vector2(0.5f, 1f);
            bRect.anchorMax = new Vector2(0.5f, 1f);
            bRect.pivot = new Vector2(0.5f, 1f);
            bRect.anchoredPosition = new Vector2(0f, -86f);
            bRect.sizeDelta = new Vector2(712f, 158f);
            barsBox.GetComponent<Image>().color = new Color(0.05f, 0.06f, 0.08f, 0.88f);

            BuildCategoryBar(barsBox.transform, "FOOD RESERVES", -14f, new Color(0.96f, 0.65f, 0.14f, 1f), out _foodBar, out _foodValueText);
            BuildCategoryBar(barsBox.transform, "WATER PURIFICATION", -50f, new Color(0.18f, 0.66f, 1.00f, 1f), out _waterBar, out _waterValueText);
            BuildCategoryBar(barsBox.transform, "MEDICAL BANDAGES", -86f, new Color(0.20f, 0.84f, 0.30f, 1f), out _bandageBar, out _bandageValueText);
            BuildCategoryBar(barsBox.transform, "7.62MM AMMUNITION", -122f, new Color(0.91f, 0.77f, 0.28f, 1f), out _ammoBar, out _ammoValueText);

            // Player Roster Header Row
            var headerRow = new GameObject("RosterHeaderRow", typeof(RectTransform), typeof(Image));
            headerRow.transform.SetParent(_rootPanel.transform, false);
            var hRect = headerRow.GetComponent<RectTransform>();
            hRect.anchorMin = new Vector2(0.5f, 1f);
            hRect.anchorMax = new Vector2(0.5f, 1f);
            hRect.pivot = new Vector2(0.5f, 1f);
            hRect.anchoredPosition = new Vector2(0f, -256f);
            hRect.sizeDelta = new Vector2(712f, 26f);
            headerRow.GetComponent<Image>().color = new Color(0.12f, 0.14f, 0.18f, 0.96f);

            CreateLabel("ColSurvivor", headerRow.transform, "OPERATIVE / GOOGLE ID", 10, FontStyle.Bold, TextAnchor.MiddleLeft,
                new Color(0.65f, 0.70f, 0.76f, 1f), new Vector2(12f, 0f), new Vector2(180f, 26f), new Vector2(0f, 0.5f), new Vector2(0f, 0.5f));
            CreateLabel("ColFaction", headerRow.transform, "COMPETITIVE RANK / FACTION", 10, FontStyle.Bold, TextAnchor.MiddleLeft,
                new Color(0.65f, 0.70f, 0.76f, 1f), new Vector2(198f, 0f), new Vector2(170f, 26f), new Vector2(0f, 0.5f), new Vector2(0f, 0.5f));
            CreateLabel("ColCats", headerRow.transform, "FOOD / WATER / MED / AMMO", 10, FontStyle.Bold, TextAnchor.MiddleCenter,
                new Color(0.65f, 0.70f, 0.76f, 1f), new Vector2(372f, 0f), new Vector2(215f, 26f), new Vector2(0f, 0.5f), new Vector2(0f, 0.5f));
            CreateLabel("ColTotal", headerRow.transform, "SCORE", 10, FontStyle.Bold, TextAnchor.MiddleRight,
                new Color(0.65f, 0.70f, 0.76f, 1f), new Vector2(-14f, 0f), new Vector2(96f, 26f), new Vector2(1f, 0.5f), new Vector2(1f, 0.5f));

            // Player Roster List Area
            var listGo = new GameObject("RosterContainer", typeof(RectTransform), typeof(Image), typeof(RectMask2D));
            listGo.transform.SetParent(_rootPanel.transform, false);
            _rosterContainer = listGo.GetComponent<RectTransform>();
            _rosterContainer.anchorMin = new Vector2(0.5f, 1f);
            _rosterContainer.anchorMax = new Vector2(0.5f, 1f);
            _rosterContainer.pivot = new Vector2(0.5f, 1f);
            _rosterContainer.anchoredPosition = new Vector2(0f, -284f);
            _rosterContainer.sizeDelta = new Vector2(712f, 214f);
            listGo.GetComponent<Image>().color = new Color(0.05f, 0.06f, 0.08f, 0.85f);

            CreateLabel("FooterHint", _rootPanel.transform, "HOLD OR PRESS [TAB] TO TOGGLE SCOREBOARD   |   DELIVER RESOURCES AT EXTRACTION PADS",
                9, FontStyle.Bold, TextAnchor.MiddleCenter, new Color(0.62f, 0.66f, 0.72f, 1f),
                new Vector2(0f, 14f), new Vector2(680f, 18f), new Vector2(0.5f, 0f), new Vector2(0.5f, 0f));
        }

        private void BuildCategoryBar(Transform parent, string labelText, float posY, Color barColor,
            out ScorchedCustomBar bar, out Text valueLabel)
        {
            CreateLabel($"{labelText}_Title", parent, labelText, 11, FontStyle.Bold, TextAnchor.MiddleLeft,
                new Color(0.86f, 0.88f, 0.92f, 1f), new Vector2(16f, posY), new Vector2(165f, 24f), new Vector2(0f, 1f), new Vector2(0f, 1f));

            var barGo = new GameObject($"{labelText}_Bar", typeof(RectTransform));
            barGo.transform.SetParent(parent, false);
            var barRect = barGo.GetComponent<RectTransform>();
            barRect.anchorMin = new Vector2(0f, 1f);
            barRect.anchorMax = new Vector2(0f, 1f);
            barRect.pivot = new Vector2(0f, 1f);
            barRect.anchoredPosition = new Vector2(190f, posY - 5f);
            barRect.sizeDelta = new Vector2(390f, 14f);

            bar = barGo.AddComponent<ScorchedCustomBar>();
            bar.Configure(
                _trackSprite,
                _fillSegmentedSprite != null ? _fillSegmentedSprite : _fillRazorSprite,
                _fillRazorSprite != null ? _fillRazorSprite : _fillSegmentedSprite,
                barColor,
                new Color(1f, 1f, 1f, 0.25f),
                Color.white,
                true,
                0f);

            valueLabel = CreateLabel($"{labelText}_Val", parent, "0.0 / 250", 11, FontStyle.Bold, TextAnchor.MiddleRight,
                barColor, new Vector2(-16f, posY), new Vector2(105f, 24f), new Vector2(1f, 1f), new Vector2(1f, 1f));
        }

        public void RefreshAll()
        {
            if (_rootPanel == null) return;

            var fm = FactionManager.Instance;
            byte localFaction = FactionManager.FactionCoalitionId;
            if (fm != null && NetworkManager.Singleton != null)
            {
                localFaction = fm.GetPlayerFactionId(NetworkManager.Singleton.LocalClientId);
            }

            FactionResourceProgress prog = fm != null ? fm.GetFactionProgress(localFaction) : default;
            float catTarget = fm != null ? fm.CategoryVisualTarget : 250f;
            float quota = fm != null ? fm.VictoryQuota : 1000f;

            if (_factionTitleText != null)
            {
                _factionTitleText.text = $"{FactionManager.GetFactionDisplayName(localFaction)} // EXTRACTION LEDGER";
            }
            if (_quotaSummaryText != null)
            {
                _quotaSummaryText.text = $"QUOTA: {prog.TotalScore:0.0} / {quota:0} PTS";
            }

            if (_victoryBannerGo != null)
            {
                bool isEndlessEnd = fm != null && fm.IsMatchEnded && fm.CurrentMatchEndReason == MatchEndReason.EndlessAllPlayersDead;
                bool hasWin = isEndlessEnd || (fm != null && fm.HasWinner);
                _victoryBannerGo.SetActive(hasWin);
                if (hasWin && _victoryBannerText != null)
                {
                    if (isEndlessEnd)
                    {
                        bool isMonsoon = Scorched.Survival.HeatwaveHazardManager.Instance != null && Scorched.Survival.HeatwaveHazardManager.Instance.IsMonsoonMode;
                        string modeTag = isMonsoon ? "ENDLESS DELUGE" : "ENDLESS HEATWAVE";
                        _victoryBannerText.text = fm.WinningClientId != FactionManager.NoWinningClient
                            ? $"[ {modeTag} WINNER: {fm.WinnerNamesSummary} ({fm.WinningDeliveryScore:0.0} PTS) ]"
                            : $"[ {modeTag} COMPLETE: NO WINNER (0 DELIVERIES) ]";
                    }
                    else
                    {
                        _victoryBannerText.text = $"[ FACTION VICTORY: {FactionManager.GetFactionDisplayName(fm.WinningFactionId)} SECURED ]";
                    }
                }
            }

            UpdateBar(_foodBar, _foodValueText, prog.FoodScore, catTarget);
            UpdateBar(_waterBar, _waterValueText, prog.WaterScore, catTarget);
            UpdateBar(_bandageBar, _bandageValueText, prog.BandageScore, catTarget);
            UpdateBar(_ammoBar, _ammoValueText, prog.AmmoScore, catTarget);

            RefreshRosterRows(fm, localFaction);
        }

        private static void UpdateBar(ScorchedCustomBar bar, Text label, float score, float target)
        {
            if (bar != null) bar.SetValue(score, Mathf.Max(1f, target), snapImmediately: true);
            if (label != null) label.text = $"{score:0.0} / {target:0}";
        }

        private void RefreshRosterRows(FactionManager fm, byte localFaction)
        {
            for (int i = 0; i < _rosterRows.Count; i++)
            {
                if (_rosterRows[i] != null) Destroy(_rosterRows[i]);
            }
            _rosterRows.Clear();
            _rosterRowClientIds.Clear();
            _rosterVoiceIcons.Clear();

            if (_rosterContainer == null) return;
            _entryScratch.Clear();
            if (fm != null) fm.GetRankedPlayerEntries(_entryScratch);

            if (_entryScratch.Count == 0)
            {
                ulong cid = NetworkManager.Singleton != null ? NetworkManager.Singleton.LocalClientId : 0;
                _entryScratch.Add(new PlayerExtractionEntry
                {
                    ClientId = cid,
                    FactionId = localFaction,
                    PlayerName = $"SURVIVOR {cid + 1}",
                    FoodScore = 0f,
                    WaterScore = 0f,
                    BandageScore = 0f,
                    AmmoScore = 0f,
                    DeliveredItemsCount = 0
                });
            }

            if (_micTransmittingSprite == null) _micTransmittingSprite = Scorched.Audio.ScorchedProximityVoiceChat.LoadVoiceHudSprite("icon_mic_transmitting");
            if (_voiceDisabledSprite == null) _voiceDisabledSprite = Scorched.Audio.ScorchedProximityVoiceChat.LoadVoiceHudSprite("icon_voice_disabled");

            float rowH = 24f;
            float gap = 3f;
            for (int i = 0; i < _entryScratch.Count && i < 8; i++)
            {
                var entry = _entryScratch[i];
                var rowGo = new GameObject($"RosterRow_{i}", typeof(RectTransform), typeof(Image));
                rowGo.transform.SetParent(_rosterContainer, false);
                var rr = rowGo.GetComponent<RectTransform>();
                rr.anchorMin = new Vector2(0f, 1f);
                rr.anchorMax = new Vector2(1f, 1f);
                rr.pivot = new Vector2(0.5f, 1f);
                rr.anchoredPosition = new Vector2(0f, -(5f + i * (rowH + gap)));
                rr.sizeDelta = new Vector2(-12f, rowH);

                bool isLocal = NetworkManager.Singleton != null && entry.ClientId == NetworkManager.Singleton.LocalClientId;
                rowGo.GetComponent<Image>().color = isLocal
                    ? new Color(0.14f, 0.22f, 0.25f, 0.94f)
                    : new Color(0.10f, 0.12f, 0.15f, 0.90f);

                string dispName = entry.PlayerName.ToString();
                int dispLevel = 1;
                string dispRank = "SCAVENGER I";
                bool dispPremium = false;
                string dispAvatar = "avatar_default_01_nomad";

                if (Scorched.Backend.ScorchedFirebaseManager.Instance != null &&
                    Scorched.Backend.ScorchedFirebaseManager.Instance.TryGetConnectedPlayerSummary(entry.ClientId, out var cloudSum))
                {
                    if (!string.IsNullOrWhiteSpace(cloudSum.displayName)) dispName = cloudSum.displayName;
                    dispLevel = Mathf.Max(1, cloudSum.level);
                    if (!string.IsNullOrWhiteSpace(cloudSum.rankTitle)) dispRank = cloudSum.rankTitle;
                    dispPremium = cloudSum.hasPremiumPass;
                    if (!string.IsNullOrWhiteSpace(cloudSum.equippedAvatarId)) dispAvatar = cloudSum.equippedAvatarId;
                }

                // Equipped Nano Banana Profile Picture (20x20)
                Sprite avSprite = Scorched.Backend.ScorchedFirebaseManager.LoadAvatarSprite(dispAvatar);
                if (avSprite != null)
                {
                    var avGo = new GameObject("PlayerAvatar", typeof(RectTransform), typeof(Image));
                    avGo.transform.SetParent(rowGo.transform, false);
                    var ar = avGo.GetComponent<RectTransform>();
                    ar.anchorMin = new Vector2(0f, 0.5f);
                    ar.anchorMax = new Vector2(0f, 0.5f);
                    ar.pivot = new Vector2(0f, 0.5f);
                    ar.anchoredPosition = new Vector2(6f, 0f);
                    ar.sizeDelta = new Vector2(20f, 20f);
                    var avImg = avGo.GetComponent<Image>();
                    avImg.sprite = avSprite;
                    avImg.preserveAspect = true;
                    avImg.raycastTarget = false;
                }

                // Rank Emblem Icon (18x18)
                Sprite rankSprite = Scorched.Backend.ScorchedFirebaseManager.GetRankEmblemSprite(dispRank);
                if (rankSprite != null)
                {
                    var iconGo = new GameObject("RankEmblem", typeof(RectTransform), typeof(Image));
                    iconGo.transform.SetParent(rowGo.transform, false);
                    var ir = iconGo.GetComponent<RectTransform>();
                    ir.anchorMin = new Vector2(0f, 0.5f);
                    ir.anchorMax = new Vector2(0f, 0.5f);
                    ir.pivot = new Vector2(0f, 0.5f);
                    ir.anchoredPosition = new Vector2(29f, 0f);
                    ir.sizeDelta = new Vector2(18f, 18f);
                    var img = iconGo.GetComponent<Image>();
                    img.sprite = rankSprite;
                    img.preserveAspect = true;
                    img.raycastTarget = false;
                }

                // Live Proximity Voice Speaking / Deafened Indicator Icon (16x16)
                var voiceGo = new GameObject("VoiceSpeakingIcon", typeof(RectTransform), typeof(Image));
                voiceGo.transform.SetParent(rowGo.transform, false);
                var vr = voiceGo.GetComponent<RectTransform>();
                vr.anchorMin = new Vector2(0f, 0.5f);
                vr.anchorMax = new Vector2(0f, 0.5f);
                vr.pivot = new Vector2(0.5f, 0.5f);
                vr.anchoredPosition = new Vector2(184f, 0f);
                vr.sizeDelta = new Vector2(16f, 16f);
                var voiceImg = voiceGo.GetComponent<Image>();
                voiceImg.sprite = _micTransmittingSprite;
                voiceImg.preserveAspect = true;
                voiceImg.raycastTarget = false;
                voiceImg.enabled = false;

                string premiumTag = dispPremium ? " [★]" : "";
                CreateLabel("Name", rowGo.transform, $"[LVL {dispLevel}] {dispName}{premiumTag}", 10, FontStyle.Bold, TextAnchor.MiddleLeft,
                    dispPremium ? new Color(1.0f, 0.84f, 0.26f, 1f) : (isLocal ? new Color(0.28f, 0.90f, 0.76f, 1f) : Color.white),
                    new Vector2(50f, 0f), new Vector2(124f, rowH), new Vector2(0f, 0.5f), new Vector2(0f, 0.5f));

                string shortFaction = entry.FactionId == FactionManager.FactionSyndicateId ? "SYNDICATE" : "COALITION";
                CreateLabel("Faction", rowGo.transform, $"{dispRank} • {shortFaction}", 9, FontStyle.Bold, TextAnchor.MiddleLeft,
                    entry.FactionId == FactionManager.FactionSyndicateId ? new Color(0.96f, 0.45f, 0.25f, 1f) : new Color(0.96f, 0.65f, 0.14f, 1f),
                    new Vector2(196f, 0f), new Vector2(174f, rowH), new Vector2(0f, 0.5f), new Vector2(0f, 0.5f));

                CreateLabel("Breakdown", rowGo.transform, $"{entry.FoodScore:0.0} / {entry.WaterScore:0.0} / {entry.BandageScore:0.0} / {entry.AmmoScore:0.0}",
                    10, FontStyle.Normal, TextAnchor.MiddleCenter, new Color(0.80f, 0.84f, 0.88f, 1f),
                    new Vector2(372f, 0f), new Vector2(215f, rowH), new Vector2(0f, 0.5f), new Vector2(0f, 0.5f));

                CreateLabel("Total", rowGo.transform, $"{entry.TotalScore:0.0} PTS", 11, FontStyle.Bold, TextAnchor.MiddleRight,
                    Color.white, new Vector2(-10f, 0f), new Vector2(96f, rowH), new Vector2(1f, 0.5f), new Vector2(1f, 0.5f));

                _rosterRows.Add(rowGo);
                _rosterRowClientIds.Add(entry.ClientId);
                _rosterVoiceIcons.Add(voiceImg);
            }

            UpdateLiveVoiceIcons();
        }

        private void UpdateLiveVoiceIcons()
        {
            if (_micTransmittingSprite == null) _micTransmittingSprite = Scorched.Audio.ScorchedProximityVoiceChat.LoadVoiceHudSprite("icon_mic_transmitting");
            if (_voiceDisabledSprite == null) _voiceDisabledSprite = Scorched.Audio.ScorchedProximityVoiceChat.LoadVoiceHudSprite("icon_voice_disabled");

            float pulse = 1.0f + 0.14f * Mathf.Sin(Time.unscaledTime * 11f);
            for (int i = 0; i < _rosterVoiceIcons.Count && i < _rosterRowClientIds.Count; i++)
            {
                Image icon = _rosterVoiceIcons[i];
                if (icon == null) continue;

                ulong cid = _rosterRowClientIds[i];
                bool deafened = Scorched.Audio.ScorchedProximityVoiceChat.IsClientDeafened(cid);
                bool speaking = !deafened && Scorched.Audio.ScorchedProximityVoiceChat.IsClientSpeaking(cid);

                if (speaking)
                {
                    icon.enabled = true;
                    icon.sprite = _micTransmittingSprite;
                    icon.color = new Color(1.00f, 0.72f, 0.18f, 1f);
                    icon.rectTransform.localScale = Vector3.one * pulse;
                }
                else if (deafened)
                {
                    icon.enabled = true;
                    icon.sprite = _voiceDisabledSprite;
                    icon.color = new Color(1.00f, 0.23f, 0.19f, 0.9f);
                    icon.rectTransform.localScale = Vector3.one;
                }
                else
                {
                    icon.enabled = false;
                }
            }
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
    }
}
