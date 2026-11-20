using System;
using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.Networking;
using UnityEngine.UI;
using Scorched.Backend;

namespace Scorched.UI
{
    /// <summary>
    /// Modern-Warfare-style Operative Career Profile hub framed around the live 3D Operator.
    /// Reads and cloud-syncs directly with <see cref="ScorchedFirebaseManager"/> (<see cref="PlayerCloudProfile"/>)
    /// so players view identical SCORCHED combat, extraction, and seasonal telemetry on any PC.
    /// </summary>
    [DisallowMultipleComponent]
    public class ScorchedCareerProfileUI : MonoBehaviour
    {
        private static readonly Color CardBgColor = new Color(0.055f, 0.068f, 0.082f, 0.90f);
        private static readonly Color CardBorderColor = new Color(0.32f, 0.42f, 0.48f, 0.42f);
        private static readonly Color CardHeaderBgColor = new Color(0.11f, 0.145f, 0.175f, 0.94f);
        private static readonly Color TealAccent = new Color(0.32f, 0.88f, 0.78f, 1f);
        private static readonly Color OliveHeaderBg = new Color(0.16f, 0.25f, 0.21f, 0.96f);
        private static readonly Color AmberAccent = new Color(1.0f, 0.76f, 0.24f, 1f);
        private static readonly Color DangerAccent = new Color(0.96f, 0.36f, 0.34f, 1f);
        private static readonly Color MutedText = new Color(0.68f, 0.75f, 0.82f, 1f);

        private Font _font;
        private GameObject _root;
        private bool _subscribed;
        private bool _isFetchingLeaderboard;

        // Top Header & Footer
        private Text _headerCallsignText;
        private Text _cloudSyncBadgeText;
        private Image _cloudSyncBadgeBg;
        private Button _forceSyncBtn;
        private Text _forceSyncBtnText;
        private Text _footerAccountText;

        // Left Wing: Progression
        private Image _progRankEmblem;
        private Text _progLevelText;
        private Text _progRankSubtitleText;
        private Text _progXpText;
        private RectTransform _progXpFillRt;

        // Left Wing: Combat & Survival Stats
        private Text _wlRatioValueText;
        private Text _kdRatioValueText;
        private Text _statMatchesText;
        private Text _statWinsText;
        private Text _statKillsDeathsText;
        private Text _statRevivesText;

        // Left Wing: Leaderboards Snapshot
        private readonly Text[] _lbNameTexts = new Text[3];
        private readonly Text[] _lbRpTexts = new Text[3];
        private readonly Text[] _lbWinTexts = new Text[3];
        private Text _lbStatusText;
        private readonly List<LeaderboardCloudEntry> _cachedTopEntries = new List<LeaderboardCloudEntry>();

        // Left Wing: Extraction & Scavenge Logistics
        private Text _logFoodText;
        private Text _logWaterText;
        private Text _logMedAmmoText;
        private Text _logScoreText;
        private Text _logAkText;
        private Text _logLootWaveText;

        // Bottom-Center: Profile Card
        private Image _profileAvatarImg;
        private Text _profileCallsignText;
        private Text _profilePassTagText;
        private Text _profileSublineText;
        private Text _profileEquippedLoadoutText;

        // Right Wing: Season 1 Challenges
        private Text _chalBpTierText;
        private Text _chalRewardsText;
        private Text _chalRosterText;
        private RectTransform _chalBpFillRt;

        // Right Wing: Last Deployment
        private Image _lastBannerBg;
        private Text _lastResultText;
        private Text _lastModeWaveText;
        private Text _lastDeliveredText;
        private Text _lastTimestampText;

        // Right Wing: Achievements
        private Text _achCountText;
        private Text _achPercentText;
        private RectTransform _achFillRt;
        private readonly Text[] _achRowTitleTexts = new Text[5];
        private readonly Text[] _achRowStatusTexts = new Text[5];

        public GameObject RootObject => _root;
        public bool IsOpen => _root != null && _root.activeSelf;

        /// <summary>
        /// Builds the full-screen Career Profile view hierarchy (initially inactive).
        /// </summary>
        public GameObject Build(Transform parent, Font font)
        {
            if (_root != null) return _root;
            _font = font != null ? font : Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");

            _root = CreateUIObject("Modal_CareerProfile", parent);
            StretchFull(_root.GetComponent<RectTransform>());
            _root.SetActive(false);

            BuildEdgeVignettes();
            BuildTopBar();
            BuildLeftWing();
            BuildBottomCenterProfileCard();
            BuildRightWing();
            BuildFooterBar();

            EnsureSubscriptions();
            return _root;
        }

        private void OnEnable()
        {
            EnsureSubscriptions();
        }

        private void OnDestroy()
        {
            var fb = ScorchedFirebaseManager.Instance;
            if (fb != null && _subscribed)
            {
                fb.OnProfileUpdated -= HandleProfileUpdated;
                fb.OnSyncStatusChanged -= HandleSyncStatusChanged;
            }
            _subscribed = false;
        }

        private void Update()
        {
            if (!IsOpen) return;
            var kb = Keyboard.current ?? InputSystem.GetDevice<Keyboard>();
            if (kb != null && kb.escapeKey.wasPressedThisFrame)
            {
                CloseCareerView();
            }
        }

        public void Open(bool triggerCloudPull = true)
        {
            if (_root == null) return;
            EnsureSubscriptions();
            _root.SetActive(true);
            _root.transform.SetAsLastSibling();
            Refresh();

            var fb = ScorchedFirebaseManager.Instance;
            if (triggerCloudPull && fb != null && fb.IsGoogleSignedIn && !fb.IsCloudSyncing)
            {
                fb.ForcePullAndRefreshCloudProfile();
            }

            if (gameObject.activeInHierarchy && !_isFetchingLeaderboard)
            {
                StartCoroutine(FetchLeaderboardSnapshotRoutine());
            }
        }

        public void Close()
        {
            if (_root != null) _root.SetActive(false);
        }

        private void CloseCareerView()
        {
            if (ScorchedProgressionUIManager.Instance != null)
            {
                ScorchedProgressionUIManager.Instance.CloseAllModals();
            }
            else
            {
                Close();
            }
        }

        private void EnsureSubscriptions()
        {
            if (_subscribed) return;
            var fb = ScorchedFirebaseManager.Instance;
            if (fb == null) return;
            fb.OnProfileUpdated += HandleProfileUpdated;
            fb.OnSyncStatusChanged += HandleSyncStatusChanged;
            _subscribed = true;
        }

        private void HandleProfileUpdated(PlayerCloudProfile _)
        {
            if (IsOpen) Refresh();
        }

        private void HandleSyncStatusChanged(string _)
        {
            if (IsOpen) RefreshCloudBadges();
        }

        public void Refresh()
        {
            if (_root == null) return;
            var fb = ScorchedFirebaseManager.Instance;
            if (fb == null || fb.CurrentProfile == null) return;
            var p = fb.CurrentProfile;

            string callsign = string.IsNullOrWhiteSpace(p.displayName)
                ? "OPERATIVE"
                : p.displayName.Trim().ToUpperInvariant();

            if (_headerCallsignText != null)
                _headerCallsignText.text = $"// {callsign} SERVICE RECORD";

            RefreshCloudBadges();
            RefreshProgressionCard(fb, p);
            RefreshCombatStatsCard(p);
            RefreshLeaderboardSnapshotCard(p);
            RefreshLogisticsCard(p);
            RefreshCenterProfileCard(p, callsign);
            RefreshChallengesCard(p);
            RefreshLastDeploymentCard(p);
            RefreshAchievementsCard(p);
        }

        private void RefreshCloudBadges()
        {
            var fb = ScorchedFirebaseManager.Instance;
            if (fb == null || fb.CurrentProfile == null) return;
            var p = fb.CurrentProfile;

            if (_cloudSyncBadgeText != null && _cloudSyncBadgeBg != null)
            {
                if (!fb.IsGoogleSignedIn)
                {
                    _cloudSyncBadgeText.text = "GUEST LOCAL  •  CLICK TO LINK GOOGLE";
                    _cloudSyncBadgeText.color = AmberAccent;
                    _cloudSyncBadgeBg.color = new Color(0.24f, 0.16f, 0.05f, 0.90f);
                }
                else if (fb.IsCloudSyncing)
                {
                    _cloudSyncBadgeText.text = "CLOUD SYNCING...";
                    _cloudSyncBadgeText.color = Color.white;
                    _cloudSyncBadgeBg.color = new Color(0.14f, 0.25f, 0.36f, 0.92f);
                }
                else if (fb.IsCloudConnected)
                {
                    _cloudSyncBadgeText.text = "CLOUD SYNCED  •  CROSS-PC READY";
                    _cloudSyncBadgeText.color = new Color(0.45f, 0.96f, 0.72f, 1f);
                    _cloudSyncBadgeBg.color = new Color(0.06f, 0.22f, 0.16f, 0.90f);
                }
                else
                {
                    _cloudSyncBadgeText.text = string.IsNullOrEmpty(fb.LastSyncStatus)
                        ? "CLOUD CACHED LOCAL"
                        : fb.LastSyncStatus.ToUpperInvariant();
                    _cloudSyncBadgeText.color = new Color(0.75f, 0.88f, 1.0f, 1f);
                    _cloudSyncBadgeBg.color = new Color(0.09f, 0.15f, 0.22f, 0.90f);
                }
            }

            if (_forceSyncBtn != null && _forceSyncBtnText != null)
            {
                _forceSyncBtn.interactable = fb.IsGoogleSignedIn && !fb.IsCloudSyncing;
                _forceSyncBtnText.text = fb.IsGoogleSignedIn
                    ? (fb.IsCloudSyncing ? "SYNCING..." : "SYNC NOW")
                    : "SIGN IN";
            }

            if (_footerAccountText != null)
            {
                string updated = p.lastUpdatedTimestamp > 0
                    ? FormatRelativeTimestamp(p.lastUpdatedTimestamp)
                    : "NEVER";
                _footerAccountText.text = fb.IsGoogleSignedIn
                    ? $"CLOUD ACCOUNT: {p.googleEmail}   |   LAST CLOUD UPDATE: {updated}"
                    : "LOCAL GUEST PROFILE — LINK GOOGLE ACCOUNT TO SYNC STATS ACROSS ALL PCS";
            }
        }

        private void RefreshProgressionCard(ScorchedFirebaseManager fb, PlayerCloudProfile p)
        {
            if (_progRankEmblem != null)
                _progRankEmblem.sprite = ScorchedFirebaseManager.GetRankEmblemSprite(p.rankTitle);
            if (_progLevelText != null)
                _progLevelText.text = $"LEVEL {p.level}";
            if (_progRankSubtitleText != null)
                _progRankSubtitleText.text = $"{p.rankTitle}  •  {p.rankPoints:N0} RP";
            if (_progXpText != null)
                _progXpText.text = $"{p.currentXP}/{ScorchedFirebaseManager.XpPerAccountLevel} XP  •  {fb.GetEffectiveXpMultiplier():0.00}x";
            if (_progXpFillRt != null)
            {
                float ratio = Mathf.Clamp01((float)p.currentXP / ScorchedFirebaseManager.XpPerAccountLevel);
                _progXpFillRt.anchorMax = new Vector2(Mathf.Max(0.04f, ratio), 1f);
            }
        }

        private void RefreshCombatStatsCard(PlayerCloudProfile p)
        {
            int played = Mathf.Max(p.matchesWon, p.matchesPlayed);
            int losses = Mathf.Max(0, played - p.matchesWon);
            float wl = losses > 0 ? (float)p.matchesWon / losses : p.matchesWon;
            float kd = p.totalDeaths > 0 ? (float)p.totalKills / p.totalDeaths : p.totalKills;

            if (_wlRatioValueText != null)
                _wlRatioValueText.text = played == 0 ? "0.00" : wl.ToString("0.00");
            if (_kdRatioValueText != null)
                _kdRatioValueText.text = (p.totalKills == 0 && p.totalDeaths == 0) ? "0.00" : kd.ToString("0.00");

            if (_statMatchesText != null) _statMatchesText.text = played.ToString("N0");
            if (_statWinsText != null) _statWinsText.text = p.matchesWon.ToString("N0");
            if (_statKillsDeathsText != null) _statKillsDeathsText.text = $"{p.totalKills} / {p.totalDeaths}";
            if (_statRevivesText != null) _statRevivesText.text = p.totalRevives.ToString("N0");
        }

        private void RefreshLeaderboardSnapshotCard(PlayerCloudProfile p)
        {
            var fb = ScorchedFirebaseManager.Instance;
            LeaderboardCloudEntry selfEntry = fb != null ? fb.BuildLeaderboardEntryFromCurrent() : null;

            List<LeaderboardCloudEntry> rows = new List<LeaderboardCloudEntry>(_cachedTopEntries);
            if (selfEntry != null && !rows.Exists(r => r != null && r.uid == selfEntry.uid))
            {
                rows.Add(selfEntry);
            }
            rows.Sort((a, b) =>
            {
                int rpCmp = b.rankPoints.CompareTo(a.rankPoints);
                return rpCmp != 0 ? rpCmp : b.matchesWon.CompareTo(a.matchesWon);
            });

            if (_lbStatusText != null)
            {
                _lbStatusText.text = _isFetchingLeaderboard
                    ? "UPDATING..."
                    : (_cachedTopEntries.Count > 0 ? "CLOUD TOP 3  >" : "LOCAL SNAPSHOT  >");
            }

            for (int i = 0; i < 3; i++)
            {
                if (i < rows.Count && rows[i] != null)
                {
                    var entry = rows[i];
                    bool isSelf = selfEntry != null && entry.uid == selfEntry.uid;
                    string name = string.IsNullOrWhiteSpace(entry.displayName)
                        ? "OPERATIVE"
                        : entry.displayName.Trim().ToUpperInvariant();
                    Color rowColor = isSelf ? TealAccent : Color.white;

                    if (_lbNameTexts[i] != null)
                    {
                        _lbNameTexts[i].text = isSelf ? $"{i + 1}  {name} (YOU)" : $"{i + 1}  {name}";
                        _lbNameTexts[i].color = rowColor;
                    }
                    if (_lbRpTexts[i] != null)
                    {
                        _lbRpTexts[i].text = $"{entry.rankPoints:N0}";
                        _lbRpTexts[i].color = isSelf ? AmberAccent : MutedText;
                    }
                    if (_lbWinTexts[i] != null)
                    {
                        _lbWinTexts[i].text = $"{entry.matchesWon}W";
                        _lbWinTexts[i].color = rowColor;
                    }
                }
                else
                {
                    if (_lbNameTexts[i] != null) { _lbNameTexts[i].text = $"{i + 1}  ---"; _lbNameTexts[i].color = MutedText; }
                    if (_lbRpTexts[i] != null) { _lbRpTexts[i].text = "--"; _lbRpTexts[i].color = MutedText; }
                    if (_lbWinTexts[i] != null) { _lbWinTexts[i].text = "--"; _lbWinTexts[i].color = MutedText; }
                }
            }
        }

        private void RefreshLogisticsCard(PlayerCloudProfile p)
        {
            if (_logFoodText != null) _logFoodText.text = p.totalFoodDelivered.ToString("N0");
            if (_logWaterText != null) _logWaterText.text = p.totalWaterDelivered.ToString("N0");
            if (_logMedAmmoText != null) _logMedAmmoText.text = (p.totalBandagesDelivered + p.totalAmmoDelivered).ToString("N0");
            if (_logScoreText != null) _logScoreText.text = p.totalResourceScore.ToString("N0");
            if (_logAkText != null) _logAkText.text = p.totalAk47Crafted.ToString("N0");
            if (_logLootWaveText != null) _logLootWaveText.text = $"{p.totalContainersLooted} / W{p.highestWaveSurvived}";
        }

        private void RefreshCenterProfileCard(PlayerCloudProfile p, string callsign)
        {
            if (_profileAvatarImg != null)
                _profileAvatarImg.sprite = ScorchedFirebaseManager.LoadAvatarSprite(p.equippedAvatarId);
            if (_profileCallsignText != null)
                _profileCallsignText.text = p.hasPremiumPass ? $"{callsign} ★" : callsign;
            if (_profilePassTagText != null)
            {
                _profilePassTagText.text = p.hasPremiumPass ? "BLACKCELL PASS" : "STANDARD";
                _profilePassTagText.color = p.hasPremiumPass ? AmberAccent : MutedText;
            }
            if (_profileSublineText != null)
            {
                int avatarCount = p.unlockedAvatarIds != null ? p.unlockedAvatarIds.Count : 0;
                int cosmeticCount = p.unlockedCosmeticIds != null ? p.unlockedCosmeticIds.Count : 0;
                _profileSublineText.text = $"LVL {p.level} • BP T{p.battlePassTier}/50 • {avatarCount}/8 OPERATORS • {cosmeticCount} COSMETICS";
            }
            if (_profileEquippedLoadoutText != null)
            {
                string helmetLbl = string.IsNullOrEmpty(p.equippedHelmetId) ? "DEFAULT HEAD" : "HELLFIRE SKULL";
                string akLbl = string.IsNullOrEmpty(p.equippedAk47SkinId) ? "STANDARD AK-47" : p.equippedAk47SkinId.ToUpperInvariant().Replace("_", " ");
                string knifeLbl = string.IsNullOrEmpty(p.equippedKnifeSkinId) ? "STANDARD KNIFE" : p.equippedKnifeSkinId.ToUpperInvariant().Replace("_", " ");
                _profileEquippedLoadoutText.text = $"EQUIPPED: {helmetLbl}  •  {akLbl}  •  {knifeLbl}";
            }
        }

        private void RefreshChallengesCard(PlayerCloudProfile p)
        {
            float bpPct = Mathf.Clamp01((float)p.battlePassTier / ScorchedFirebaseManager.MaxBattlePassTier) * 100f;
            int cosmeticCount = p.unlockedCosmeticIds != null ? p.unlockedCosmeticIds.Count : 0;
            int avatarCount = p.unlockedAvatarIds != null ? p.unlockedAvatarIds.Count : 0;

            if (_chalBpTierText != null) _chalBpTierText.text = $"{p.battlePassTier}/{ScorchedFirebaseManager.MaxBattlePassTier} ({bpPct:0}%)";
            if (_chalRewardsText != null) _chalRewardsText.text = $"{cosmeticCount}/50";
            if (_chalRosterText != null) _chalRosterText.text = $"{avatarCount}/8";
            if (_chalBpFillRt != null)
            {
                _chalBpFillRt.anchorMax = new Vector2(Mathf.Max(0.04f, bpPct / 100f), 1f);
            }
        }

        private void RefreshLastDeploymentCard(PlayerCloudProfile p)
        {
            bool hasRecord = !string.IsNullOrWhiteSpace(p.lastMatchResult) || p.lastMatchTimestamp > 0;
            if (!hasRecord)
            {
                if (_lastResultText != null) { _lastResultText.text = "NO DEPLOYMENT LOGGED"; _lastResultText.color = MutedText; }
                if (_lastBannerBg != null) _lastBannerBg.color = new Color(0.11f, 0.14f, 0.17f, 0.92f);
                if (_lastModeWaveText != null) _lastModeWaveText.text = "SOLAR DROUGHT / MONSOON DELUGE";
                if (_lastDeliveredText != null) _lastDeliveredText.text = "EXTRACT OR SURVIVE A MATCH TO LOG";
                if (_lastTimestampText != null) _lastTimestampText.text = "--";
                return;
            }

            string result = string.IsNullOrWhiteSpace(p.lastMatchResult) ? "EXTRACTED" : p.lastMatchResult.ToUpperInvariant();
            bool won = result.Contains("VICTORY") || result.Contains("WIN");

            if (_lastResultText != null)
            {
                _lastResultText.text = won ? "EXTRACTION VICTORY" : result;
                _lastResultText.color = won ? TealAccent : DangerAccent;
            }
            if (_lastBannerBg != null)
            {
                _lastBannerBg.color = won
                    ? new Color(0.09f, 0.22f, 0.18f, 0.94f)
                    : new Color(0.24f, 0.09f, 0.09f, 0.94f);
            }
            if (_lastModeWaveText != null)
            {
                string mode = string.IsNullOrWhiteSpace(p.lastMatchMode) ? "SCORCHED ZONE" : p.lastMatchMode.ToUpperInvariant();
                _lastModeWaveText.text = $"{mode}  •  WAVE {Mathf.Max(1, p.lastMatchWave)}";
            }
            if (_lastDeliveredText != null)
            {
                _lastDeliveredText.text = $"{p.lastMatchDelivered} RESOURCES DELIVERED";
            }
            if (_lastTimestampText != null)
            {
                _lastTimestampText.text = p.lastMatchTimestamp > 0
                    ? FormatRelativeTimestamp(p.lastMatchTimestamp)
                    : "RECENT";
            }
        }

        private void RefreshAchievementsCard(PlayerCloudProfile p)
        {
            var milestones = EvaluateMilestones(p);
            int unlocked = 0;
            for (int i = 0; i < milestones.Count; i++)
            {
                if (milestones[i].done) unlocked++;
            }

            int pct = Mathf.RoundToInt((unlocked / (float)milestones.Count) * 100f);
            if (_achCountText != null) _achCountText.text = $"TOTAL COMPLETION   {unlocked}/{milestones.Count}";
            if (_achPercentText != null) _achPercentText.text = $"{pct}%";
            if (_achFillRt != null)
            {
                _achFillRt.anchorMax = new Vector2(Mathf.Max(0.04f, unlocked / (float)milestones.Count), 1f);
            }

            for (int i = 0; i < _achRowTitleTexts.Length; i++)
            {
                if (i >= milestones.Count) continue;
                var m = milestones[i];
                if (_achRowTitleTexts[i] != null)
                {
                    _achRowTitleTexts[i].text = m.title;
                    _achRowTitleTexts[i].color = m.done ? Color.white : MutedText;
                }
                if (_achRowStatusTexts[i] != null)
                {
                    _achRowStatusTexts[i].text = m.done ? "UNLOCKED" : m.progress;
                    _achRowStatusTexts[i].color = m.done ? TealAccent : AmberAccent;
                }
            }
        }

        private static List<(string title, string progress, bool done)> EvaluateMilestones(PlayerCloudProfile p)
        {
            return new List<(string, string, bool)>(8)
            {
                ("FIRST EXTRACTION", $"{Mathf.Min(1, p.totalResourceScore)}/1", p.totalResourceScore > 0),
                ("SOLAR VICTOR", $"{Mathf.Min(1, p.matchesWon)}/1", p.matchesWon >= 1),
                ("AK-47 GUNSMITH", $"{Mathf.Min(1, p.totalAk47Crafted)}/1", p.totalAk47Crafted >= 1),
                ("FIELD MEDIC", $"{Mathf.Min(3, p.totalRevives)}/3", p.totalRevives >= 3),
                ("WAVE BREAKER (W5)", $"W{Mathf.Min(5, p.highestWaveSurvived)}/W5", p.highestWaveSurvived >= 5),
                ("APEX SCAVENGER", $"{Mathf.Min(500, p.totalResourceScore)}/500", p.totalResourceScore >= 500),
                ("WASTELAND SLAYER", $"{Mathf.Min(25, p.totalKills)}/25", p.totalKills >= 25),
                ("SUPPLY HOARDER", $"{Mathf.Min(20, p.totalContainersLooted)}/20", p.totalContainersLooted >= 20),
            };
        }

        private IEnumerator FetchLeaderboardSnapshotRoutine()
        {
            var fb = ScorchedFirebaseManager.Instance;
            if (fb == null || string.IsNullOrEmpty(fb.FirebaseDatabaseUrl))
            {
                RefreshLeaderboardSnapshotCard(fb != null ? fb.CurrentProfile : new PlayerCloudProfile());
                yield break;
            }

            _isFetchingLeaderboard = true;
            if (_lbStatusText != null) _lbStatusText.text = "UPDATING...";

            string url = $"{fb.FirebaseDatabaseUrl.TrimEnd('/')}/leaderboard.json?orderBy=\"rankPoints\"&limitToLast=5";
            using (var req = UnityWebRequest.Get(url))
            {
                req.timeout = 8;
                yield return req.SendWebRequest();

                if (req.result == UnityWebRequest.Result.Success && !string.IsNullOrEmpty(req.downloadHandler.text) &&
                    req.downloadHandler.text != "null")
                {
                    var parsed = ParseLeaderboardDictionaryJson(req.downloadHandler.text);
                    if (parsed.Count > 0)
                    {
                        _cachedTopEntries.Clear();
                        _cachedTopEntries.AddRange(parsed);
                    }
                }
            }

            _isFetchingLeaderboard = false;
            if (fb.CurrentProfile != null && IsOpen)
            {
                RefreshLeaderboardSnapshotCard(fb.CurrentProfile);
            }
        }

        private static List<LeaderboardCloudEntry> ParseLeaderboardDictionaryJson(string json)
        {
            var results = new List<LeaderboardCloudEntry>();
            if (string.IsNullOrEmpty(json)) return results;

            int depth = 0;
            int objStart = -1;
            bool inQuotes = false;
            bool escaped = false;

            for (int i = 0; i < json.Length; i++)
            {
                char c = json[i];
                if (escaped) { escaped = false; continue; }
                if (c == '\\') { escaped = true; continue; }
                if (c == '"') { inQuotes = !inQuotes; continue; }
                if (inQuotes) continue;

                if (c == '{')
                {
                    depth++;
                    if (depth == 2) objStart = i;
                }
                else if (c == '}')
                {
                    if (depth == 2 && objStart >= 0)
                    {
                        string slice = json.Substring(objStart, i - objStart + 1);
                        try
                        {
                            var entry = JsonUtility.FromJson<LeaderboardCloudEntry>(slice);
                            if (entry != null && !string.IsNullOrEmpty(entry.displayName))
                            {
                                results.Add(entry);
                            }
                        }
                        catch { }
                        objStart = -1;
                    }
                    depth--;
                }
            }

            return results;
        }

        private static string FormatRelativeTimestamp(long unixSeconds)
        {
            if (unixSeconds <= 0) return "--";
            var utc = DateTimeOffset.FromUnixTimeSeconds(unixSeconds).UtcDateTime;
            var span = DateTime.UtcNow - utc;
            if (span.TotalMinutes < 2) return "JUST NOW";
            if (span.TotalHours < 24 && utc.Date == DateTime.UtcNow.Date) return "TODAY";
            if (span.TotalDays < 2) return "YESTERDAY";
            return utc.ToLocalTime().ToString("MMM dd, yyyy").ToUpperInvariant();
        }

        #region Procedural UI Layout Builders

        private void BuildEdgeVignettes()
        {
            CreateGradientPanel("LeftWingVignette", Vector2.zero, new Vector2(0.36f, 1f), true, false, 0.74f);
            CreateGradientPanel("RightWingVignette", new Vector2(0.64f, 0f), Vector2.one, true, true, 0.74f);
            CreateGradientPanel("TopHeaderVignette", new Vector2(0f, 0.89f), Vector2.one, false, true, 0.76f);
            CreateGradientPanel("BottomFooterVignette", Vector2.zero, new Vector2(1f, 0.08f), false, false, 0.76f);
        }

        private void CreateGradientPanel(string name, Vector2 anchorMin, Vector2 anchorMax, bool horizontal, bool invert, float maxAlpha)
        {
            var go = CreateUIObject(name, _root.transform);
            var rt = go.GetComponent<RectTransform>();
            rt.anchorMin = anchorMin;
            rt.anchorMax = anchorMax;
            rt.offsetMin = Vector2.zero;
            rt.offsetMax = Vector2.zero;

            var img = go.AddComponent<Image>();
            img.sprite = CreateFadeSprite(horizontal, invert, maxAlpha);
            img.color = Color.white;
            img.raycastTarget = false;
        }

        private static Sprite CreateFadeSprite(bool horizontal, bool invert, float maxAlpha)
        {
            const int size = 32;
            var tex = horizontal
                ? new Texture2D(size, 1, TextureFormat.RGBA32, false)
                : new Texture2D(1, size, TextureFormat.RGBA32, false);
            tex.wrapMode = TextureWrapMode.Clamp;
            tex.filterMode = FilterMode.Bilinear;

            for (int i = 0; i < size; i++)
            {
                float t = i / (float)(size - 1);
                float alphaT = invert ? t : (1f - t);
                // Smooth quadratic falloff so edge fade is seamless with zero seam lines
                float a = alphaT * alphaT * maxAlpha;
                var col = new Color(0.025f, 0.032f, 0.042f, a);
                if (horizontal) tex.SetPixel(i, 0, col);
                else tex.SetPixel(0, i, col);
            }
            tex.Apply(false, true);
            return Sprite.Create(tex, new Rect(0, 0, tex.width, tex.height), new Vector2(0.5f, 0.5f));
        }

        private void BuildTopBar()
        {
            var topBar = CreateUIObject("CareerTopBar", _root.transform);
            var rt = topBar.GetComponent<RectTransform>();
            rt.anchorMin = new Vector2(0f, 1f);
            rt.anchorMax = new Vector2(1f, 1f);
            rt.pivot = new Vector2(0.5f, 1f);
            rt.anchoredPosition = new Vector2(0f, -10f);
            rt.sizeDelta = new Vector2(0f, 44f);

            var backBtn = CreateActionButton("Btn_CareerBack", topBar.transform, "<  CAREER",
                new Vector2(34f, 0f), new Vector2(150f, 36f), new Vector2(0f, 0.5f),
                new Color(0.11f, 0.14f, 0.17f, 0.94f), Color.white, 15, CloseCareerView);
            backBtn.GetComponent<RectTransform>().anchoredPosition = new Vector2(34f, 0f);

            _headerCallsignText = CreateLabel("HeaderServiceRecordText", topBar.transform,
                "// OPERATIVE SERVICE RECORD", 14, FontStyle.Bold, TextAnchor.MiddleLeft,
                TealAccent, new Vector2(198f, 0f), new Vector2(360f, 32f), new Vector2(0f, 0.5f));

            // Top bar quick access to Cosmetics / Wardrobe Locker
            CreateActionButton("Btn_TopWardrobe", topBar.transform, "COSMETICS / WARDROBE",
                new Vector2(-436f, 0f), new Vector2(174f, 32f), new Vector2(1f, 0.5f),
                new Color(0.24f, 0.16f, 0.05f, 0.96f), AmberAccent, 11,
                () => ScorchedProgressionUIManager.Instance?.OpenAvatarCustomizerModal(1));

            // Right side: Cloud Status Badge (clickable to open Google Auth) + Sync Now
            var cloudBtnGo = CreateUIObject("Btn_CloudStatus", topBar.transform);
            var cRt = cloudBtnGo.GetComponent<RectTransform>();
            cRt.anchorMin = new Vector2(1f, 0.5f);
            cRt.anchorMax = new Vector2(1f, 0.5f);
            cRt.pivot = new Vector2(1f, 0.5f);
            cRt.anchoredPosition = new Vector2(-150f, 0f);
            cRt.sizeDelta = new Vector2(276f, 32f);
            _cloudSyncBadgeBg = cloudBtnGo.AddComponent<Image>();
            _cloudSyncBadgeBg.color = new Color(0.09f, 0.15f, 0.22f, 0.90f);
            AddOutline(cloudBtnGo, CardBorderColor);
            var cloudBtn = cloudBtnGo.AddComponent<Button>();
            cloudBtn.targetGraphic = _cloudSyncBadgeBg;
            cloudBtn.onClick.AddListener(() =>
            {
                var mgr = ScorchedProgressionUIManager.Instance;
                if (mgr != null) mgr.OpenGoogleAuthModal(false);
            });

            _cloudSyncBadgeText = CreateLabel("CloudStatusText", cloudBtnGo.transform,
                "CLOUD SYNC CHECKING...", 11, FontStyle.Bold, TextAnchor.MiddleCenter,
                Color.white, Vector2.zero, Vector2.zero, new Vector2(0.5f, 0.5f));
            StretchFull(_cloudSyncBadgeText.GetComponent<RectTransform>(), 8f, 2f);
            ScorchedProgressionUIManager.ApplySafeTextAndMask(cloudBtnGo, _cloudSyncBadgeText, 8f, 2f, 8, 11, false);

            _forceSyncBtn = CreateActionButton("Btn_ForceCloudSync", topBar.transform, "SYNC NOW",
                new Vector2(-34f, 0f), new Vector2(106f, 32f), new Vector2(1f, 0.5f),
                new Color(0.14f, 0.28f, 0.25f, 0.96f), TealAccent, 11, () =>
                {
                    var fb = ScorchedFirebaseManager.Instance;
                    if (fb == null) return;
                    if (!fb.IsGoogleSignedIn)
                    {
                        ScorchedProgressionUIManager.Instance?.OpenGoogleAuthModal(false);
                        return;
                    }
                    fb.ForcePullAndRefreshCloudProfile();
                    if (gameObject.activeInHierarchy && !_isFetchingLeaderboard)
                    {
                        StartCoroutine(FetchLeaderboardSnapshotRoutine());
                    }
                    RefreshCloudBadges();
                });
            _forceSyncBtnText = _forceSyncBtn.GetComponentInChildren<Text>();
        }

        private void BuildLeftWing()
        {
            var leftWing = CreateUIObject("LeftWingColumn", _root.transform);
            var lwRt = leftWing.GetComponent<RectTransform>();
            lwRt.anchorMin = new Vector2(0f, 0.5f);
            lwRt.anchorMax = new Vector2(0f, 0.5f);
            lwRt.pivot = new Vector2(0f, 0.5f);
            lwRt.anchoredPosition = new Vector2(34f, -4f);
            lwRt.sizeDelta = new Vector2(328f, 540f);

            // 1. PROGRESSION CARD (y = 0..-98)
            var progCard = CreateCard(leftWing.transform, "Card_Progression", 0f, 98f, "PROGRESSION", OliveHeaderBg);
            var embGo = CreateUIObject("RankEmblem", progCard);
            var embRt = embGo.GetComponent<RectTransform>();
            embRt.anchorMin = new Vector2(0f, 0.5f);
            embRt.anchorMax = new Vector2(0f, 0.5f);
            embRt.pivot = new Vector2(0f, 0.5f);
            embRt.anchoredPosition = new Vector2(12f, -9f);
            embRt.sizeDelta = new Vector2(48f, 48f);
            _progRankEmblem = embGo.AddComponent<Image>();
            _progRankEmblem.preserveAspect = true;

            _progLevelText = CreateLabel("LevelText", progCard, "LEVEL 1", 20, FontStyle.Bold,
                TextAnchor.MiddleLeft, Color.white, new Vector2(70f, 2f), new Vector2(246f, 26f), new Vector2(0f, 0.5f));
            _progRankSubtitleText = CreateLabel("RankSubText", progCard, "SCAVENGER I • 100 RP", 11, FontStyle.Bold,
                TextAnchor.MiddleLeft, new Color(0.84f, 0.94f, 0.88f), new Vector2(70f, -15f), new Vector2(246f, 18f), new Vector2(0f, 0.5f));
            _progXpText = CreateLabel("XpText", progCard, "0/500 XP • 1.00x", 10, FontStyle.Bold,
                TextAnchor.MiddleLeft, MutedText, new Vector2(70f, -31f), new Vector2(246f, 16f), new Vector2(0f, 0.5f));

            _progXpFillRt = CreateProgressBar(progCard, "ProgXpBar", new Vector2(12f, 5f), new Vector2(-12f, 4f), TealAccent);

            // 2. COMBAT & SURVIVAL STATS (y = -108..-228)
            var statsCard = CreateCard(leftWing.transform, "Card_CombatStats", -108f, 120f, "COMBAT & SURVIVAL STATS");
            _wlRatioValueText = CreateHeroMetric(statsCard, "WLMetric", "W/L RATIO", "0.00", new Vector2(24f, -44f), 130f);
            _kdRatioValueText = CreateHeroMetric(statsCard, "KDMetric", "K/D RATIO", "0.00", new Vector2(174f, -44f), 130f);

            _statMatchesText = CreateMiniStatCell(statsCard, "MatchesCell", "MATCHES", "0", 12f, -96f, 72f);
            _statWinsText = CreateMiniStatCell(statsCard, "WinsCell", "WINS", "0", 90f, -96f, 68f);
            _statKillsDeathsText = CreateMiniStatCell(statsCard, "KdCell", "KILLS / D", "0 / 0", 164f, -96f, 82f);
            _statRevivesText = CreateMiniStatCell(statsCard, "RevivesCell", "REVIVES", "0", 252f, -96f, 64f);

            // 3. LEADERBOARDS SNAPSHOT (y = -238..-370)
            var lbCard = CreateCard(leftWing.transform, "Card_Leaderboard", -238f, 132f, "LEADERBOARDS",
                out _lbStatusText, CardHeaderBgColor, () => ScorchedProgressionUIManager.Instance?.OpenLeaderboardModal());
            CreateLabel("LbColOp", lbCard, "OPERATIVE", 9, FontStyle.Bold, TextAnchor.MiddleLeft,
                MutedText, new Vector2(12f, -34f), new Vector2(160f, 16f), new Vector2(0f, 1f));
            CreateLabel("LbColRp", lbCard, "RP", 9, FontStyle.Bold, TextAnchor.MiddleRight,
                MutedText, new Vector2(226f, -34f), new Vector2(44f, 16f), new Vector2(0f, 1f));
            CreateLabel("LbColWins", lbCard, "WINS", 9, FontStyle.Bold, TextAnchor.MiddleRight,
                MutedText, new Vector2(276f, -34f), new Vector2(40f, 16f), new Vector2(0f, 1f));

            for (int i = 0; i < 3; i++)
            {
                float y = -56f - i * 24f;
                _lbNameTexts[i] = CreateLabel($"LbName_{i}", lbCard, $"{i + 1}  ---", 11, FontStyle.Bold,
                    TextAnchor.MiddleLeft, Color.white, new Vector2(12f, y), new Vector2(204f, 20f), new Vector2(0f, 1f));
                _lbRpTexts[i] = CreateLabel($"LbRp_{i}", lbCard, "--", 11, FontStyle.Bold,
                    TextAnchor.MiddleRight, MutedText, new Vector2(218f, y), new Vector2(52f, 20f), new Vector2(0f, 1f));
                _lbWinTexts[i] = CreateLabel($"LbWin_{i}", lbCard, "--", 11, FontStyle.Bold,
                    TextAnchor.MiddleRight, Color.white, new Vector2(274f, y), new Vector2(42f, 20f), new Vector2(0f, 1f));
            }

            // 4. EXTRACTION & SCAVENGE LOGISTICS (y = -380..-538)
            var logCard = CreateCard(leftWing.transform, "Card_Logistics", -380f, 158f, "EXTRACTION & SCAVENGE LOGISTICS");
            _logFoodText = CreateLogisticsBox(logCard, "LogFood", "FOOD", "0", 12f, -44f);
            _logWaterText = CreateLogisticsBox(logCard, "LogWater", "WATER", "0", 114f, -44f);
            _logMedAmmoText = CreateLogisticsBox(logCard, "LogMedAmmo", "MEDS & AMMO", "0", 216f, -44f);
            _logScoreText = CreateLogisticsBox(logCard, "LogScore", "RES. SCORE", "0", 12f, -100f);
            _logAkText = CreateLogisticsBox(logCard, "LogAk47", "AK-47 CRAFT", "0", 114f, -100f);
            _logLootWaveText = CreateLogisticsBox(logCard, "LogLootWave", "LOOTED / WAVE", "0 / W0", 216f, -100f);
        }

        private void BuildBottomCenterProfileCard()
        {
            var cardGo = CreateUIObject("Card_CenterProfile", _root.transform);
            var rt = cardGo.GetComponent<RectTransform>();
            rt.anchorMin = new Vector2(0.5f, 0f);
            rt.anchorMax = new Vector2(0.5f, 0f);
            rt.pivot = new Vector2(0.5f, 0f);
            rt.anchoredPosition = new Vector2(0f, 40f);
            rt.sizeDelta = new Vector2(452f, 134f);

            var bg = cardGo.AddComponent<Image>();
            bg.color = CardBgColor;
            AddOutline(cardGo, CardBorderColor);

            // Header bar
            var hdrGo = CreateUIObject("ProfileHeader", cardGo.transform);
            var hRt = hdrGo.GetComponent<RectTransform>();
            hRt.anchorMin = new Vector2(0f, 1f);
            hRt.anchorMax = Vector2.one;
            hRt.pivot = new Vector2(0.5f, 1f);
            hRt.offsetMin = new Vector2(0f, -24f);
            hRt.offsetMax = Vector2.zero;
            hdrGo.AddComponent<Image>().color = CardHeaderBgColor;

            CreateLabel("ProfileTitle", hdrGo.transform, "PROFILE & WARDROBE LOADOUT", 10, FontStyle.Bold,
                TextAnchor.MiddleLeft, Color.white, new Vector2(12f, 0f), new Vector2(210f, 20f), new Vector2(0f, 0.5f));
            _profilePassTagText = CreateLabel("ProfilePassTag", hdrGo.transform, "STANDARD", 10, FontStyle.Bold,
                TextAnchor.MiddleRight, MutedText, new Vector2(-12f, 0f), new Vector2(180f, 20f), new Vector2(1f, 0.5f));

            // Avatar + Callsign
            var avGo = CreateUIObject("ProfileAvatar", cardGo.transform);
            var avRt = avGo.GetComponent<RectTransform>();
            avRt.anchorMin = new Vector2(0f, 1f);
            avRt.anchorMax = new Vector2(0f, 1f);
            avRt.pivot = new Vector2(0f, 1f);
            avRt.anchoredPosition = new Vector2(12f, -31f);
            avRt.sizeDelta = new Vector2(54f, 54f);
            _profileAvatarImg = avGo.AddComponent<Image>();
            _profileAvatarImg.preserveAspect = true;
            AddOutline(avGo, CardBorderColor);

            _profileCallsignText = CreateLabel("ProfileCallsign", cardGo.transform, "OPERATIVE", 16, FontStyle.Bold,
                TextAnchor.MiddleLeft, Color.white, new Vector2(76f, -30f), new Vector2(360f, 22f), new Vector2(0f, 1f));
            _profileSublineText = CreateLabel("ProfileSubline", cardGo.transform, "LVL 1 • BP T1/50 • 3/8 OPERATORS", 10, FontStyle.Bold,
                TextAnchor.MiddleLeft, MutedText, new Vector2(76f, -52f), new Vector2(360f, 16f), new Vector2(0f, 1f));
            _profileEquippedLoadoutText = CreateLabel("ProfileEquippedLoadout", cardGo.transform, "EQUIPPED: DEFAULT HEAD  •  STANDARD AK-47  •  STANDARD KNIFE", 9, FontStyle.Bold,
                TextAnchor.MiddleLeft, AmberAccent, new Vector2(76f, -70f), new Vector2(364f, 16f), new Vector2(0f, 1f));

            // 3 Action Buttons: EDIT CALLSIGN | AVATARS | COSMETICS / WARDROBE
            CreateActionButton("Btn_CareerEditCallsign", cardGo.transform, "EDIT CALLSIGN",
                new Vector2(12f, 8f), new Vector2(130f, 28f), new Vector2(0f, 0f),
                new Color(0.14f, 0.18f, 0.22f, 0.96f), Color.white, 10,
                () => ScorchedProgressionUIManager.Instance?.OpenCallsignModal(false));

            CreateActionButton("Btn_CareerCustomizeAvatar", cardGo.transform, "AVATARS",
                new Vector2(150f, 8f), new Vector2(114f, 28f), new Vector2(0f, 0f),
                new Color(0.14f, 0.25f, 0.22f, 0.96f), TealAccent, 10,
                () => ScorchedProgressionUIManager.Instance?.OpenAvatarCustomizerModal(0));

            CreateActionButton("Btn_CareerCosmeticWardrobe", cardGo.transform, "COSMETICS / WARDROBE",
                new Vector2(-12f, 8f), new Vector2(168f, 28f), new Vector2(1f, 0f),
                new Color(0.28f, 0.18f, 0.06f, 0.98f), AmberAccent, 10,
                () => ScorchedProgressionUIManager.Instance?.OpenAvatarCustomizerModal(1));
        }

        private void BuildRightWing()
        {
            var rightWing = CreateUIObject("RightWingColumn", _root.transform);
            var rwRt = rightWing.GetComponent<RectTransform>();
            rwRt.anchorMin = new Vector2(1f, 0.5f);
            rwRt.anchorMax = new Vector2(1f, 0.5f);
            rwRt.pivot = new Vector2(1f, 0.5f);
            rwRt.anchoredPosition = new Vector2(-34f, -4f);
            rwRt.sizeDelta = new Vector2(328f, 540f);

            // 1. SEASON 1 CHALLENGES (y = 0..-132)
            var chalCard = CreateCard(rightWing.transform, "Card_SeasonChallenges", 0f, 132f, "SEASON 1 CHALLENGES",
                out Text chalActionLbl, CardHeaderBgColor, () => ScorchedProgressionUIManager.Instance?.OpenBattlePassModal());
            if (chalActionLbl != null) chalActionLbl.text = "OPEN PASS  >";

            _chalBpTierText = CreateChallengeRow(chalCard, "Row_BpTier", "SUPER EL NINO PASS", "1/50 (2%)", -36f);
            _chalRewardsText = CreateChallengeRow(chalCard, "Row_PassRewards", "COSMETIC UNLOCKS", "0/50", -64f);
            _chalRosterText = CreateChallengeRow(chalCard, "Row_Roster", "SURVIVOR ROSTER", "3/8", -92f);
            _chalBpFillRt = CreateProgressBar(chalCard, "ChalBpBar", new Vector2(12f, 6f), new Vector2(-12f, 5f), AmberAccent);

            // 2. LAST DEPLOYMENT (y = -142..-268)
            var lastCard = CreateCard(rightWing.transform, "Card_LastDeployment", -142f, 126f, "LAST DEPLOYMENT");
            var bannerGo = CreateUIObject("LastMatchBanner", lastCard);
            var bRt = bannerGo.GetComponent<RectTransform>();
            bRt.anchorMin = new Vector2(0f, 1f);
            bRt.anchorMax = new Vector2(1f, 1f);
            bRt.pivot = new Vector2(0.5f, 1f);
            bRt.offsetMin = new Vector2(12f, -66f);
            bRt.offsetMax = new Vector2(-12f, -32f);
            _lastBannerBg = bannerGo.AddComponent<Image>();
            _lastBannerBg.color = new Color(0.11f, 0.14f, 0.17f, 0.92f);

            _lastResultText = CreateLabel("LastResult", bannerGo.transform, "NO DEPLOYMENT LOGGED", 13, FontStyle.Bold,
                TextAnchor.MiddleCenter, MutedText, Vector2.zero, Vector2.zero, new Vector2(0.5f, 0.5f));
            StretchFull(_lastResultText.GetComponent<RectTransform>(), 6f, 2f);

            _lastModeWaveText = CreateLabel("LastModeWave", lastCard, "SOLAR DROUGHT • WAVE 1", 11, FontStyle.Bold,
                TextAnchor.MiddleLeft, Color.white, new Vector2(12f, -76f), new Vector2(304f, 18f), new Vector2(0f, 1f));
            _lastDeliveredText = CreateLabel("LastDelivered", lastCard, "0 RESOURCES DELIVERED", 10, FontStyle.Bold,
                TextAnchor.MiddleLeft, MutedText, new Vector2(12f, -96f), new Vector2(210f, 18f), new Vector2(0f, 1f));
            _lastTimestampText = CreateLabel("LastTimestamp", lastCard, "--", 10, FontStyle.Bold,
                TextAnchor.MiddleRight, TealAccent, new Vector2(-12f, -96f), new Vector2(90f, 18f), new Vector2(1f, 1f));

            // 3. ACHIEVEMENTS (y = -278..-538)
            var achCard = CreateCard(rightWing.transform, "Card_Achievements", -278f, 260f, "ACHIEVEMENTS");
            _achCountText = CreateLabel("AchCount", achCard, "TOTAL COMPLETION   0/8", 11, FontStyle.Bold,
                TextAnchor.MiddleLeft, MutedText, new Vector2(12f, -36f), new Vector2(220f, 20f), new Vector2(0f, 1f));
            _achPercentText = CreateLabel("AchPercent", achCard, "0%", 20, FontStyle.Bold,
                TextAnchor.MiddleRight, TealAccent, new Vector2(-12f, -32f), new Vector2(84f, 28f), new Vector2(1f, 1f));

            _achFillRt = CreateProgressBar(achCard, "AchBar", new Vector2(12f, 188f), new Vector2(-12f, 6f), TealAccent);
            // Position AchBar directly under completion header
            var achBarParentRt = _achFillRt.parent.GetComponent<RectTransform>();
            achBarParentRt.anchorMin = new Vector2(0f, 1f);
            achBarParentRt.anchorMax = new Vector2(1f, 1f);
            achBarParentRt.pivot = new Vector2(0.5f, 1f);
            achBarParentRt.offsetMin = new Vector2(12f, -68f);
            achBarParentRt.offsetMax = new Vector2(-12f, -62f);

            for (int i = 0; i < _achRowTitleTexts.Length; i++)
            {
                float y = -80f - i * 33f;
                var rowBg = CreateUIObject($"AchRow_{i}", achCard);
                var rRt = rowBg.GetComponent<RectTransform>();
                rRt.anchorMin = new Vector2(0f, 1f);
                rRt.anchorMax = new Vector2(1f, 1f);
                rRt.pivot = new Vector2(0.5f, 1f);
                rRt.offsetMin = new Vector2(12f, y - 27f);
                rRt.offsetMax = new Vector2(-12f, y);
                rowBg.AddComponent<Image>().color = new Color(0.08f, 0.10f, 0.12f, 0.85f);

                _achRowTitleTexts[i] = CreateLabel("Title", rowBg.transform, "MILESTONE", 10, FontStyle.Bold,
                    TextAnchor.MiddleLeft, Color.white, new Vector2(8f, 0f), new Vector2(204f, 22f), new Vector2(0f, 0.5f));
                _achRowStatusTexts[i] = CreateLabel("Status", rowBg.transform, "0/1", 10, FontStyle.Bold,
                    TextAnchor.MiddleRight, AmberAccent, new Vector2(-8f, 0f), new Vector2(86f, 22f), new Vector2(1f, 0.5f));
            }
        }

        private void BuildFooterBar()
        {
            var footer = CreateUIObject("CareerFooterBar", _root.transform);
            var fRt = footer.GetComponent<RectTransform>();
            fRt.anchorMin = Vector2.zero;
            fRt.anchorMax = new Vector2(1f, 0f);
            fRt.pivot = new Vector2(0.5f, 0f);
            fRt.anchoredPosition = new Vector2(0f, 6f);
            fRt.sizeDelta = new Vector2(0f, 28f);

            _footerAccountText = CreateLabel("FooterAccountText", footer.transform,
                "CLOUD SYNC ACCOUNT READY", 10, FontStyle.Bold, TextAnchor.MiddleLeft,
                MutedText, new Vector2(34f, 0f), new Vector2(760f, 24f), new Vector2(0f, 0.5f));

            CreateActionButton("Btn_FooterEscBack", footer.transform, "[ESC]  BACK",
                new Vector2(-34f, 0f), new Vector2(118f, 24f), new Vector2(1f, 0.5f),
                new Color(0.11f, 0.14f, 0.17f, 0.94f), Color.white, 10, CloseCareerView);
        }

        private Transform CreateCard(Transform parent, string name, float topY, float height, string title,
            Color? headerColor = null)
        {
            return CreateCard(parent, name, topY, height, title, out _, headerColor, null);
        }

        private Transform CreateCard(Transform parent, string name, float topY, float height, string title,
            out Text rightHintText, Color? headerColor = null, UnityEngine.Events.UnityAction onClick = null)
        {
            var go = CreateUIObject(name, parent);
            var rt = go.GetComponent<RectTransform>();
            rt.anchorMin = new Vector2(0f, 1f);
            rt.anchorMax = new Vector2(1f, 1f);
            rt.pivot = new Vector2(0.5f, 1f);
            rt.offsetMin = new Vector2(0f, topY - height);
            rt.offsetMax = new Vector2(0f, topY);

            var bg = go.AddComponent<Image>();
            bg.color = CardBgColor;
            AddOutline(go, CardBorderColor);

            if (onClick != null)
            {
                var btn = go.AddComponent<Button>();
                btn.targetGraphic = bg;
                var cols = btn.colors;
                cols.highlightedColor = new Color(1.16f, 1.16f, 1.16f, 1f);
                btn.colors = cols;
                btn.onClick.AddListener(onClick);
            }

            var hdr = CreateUIObject("Header", go.transform);
            var hRt = hdr.GetComponent<RectTransform>();
            hRt.anchorMin = new Vector2(0f, 1f);
            hRt.anchorMax = Vector2.one;
            hRt.pivot = new Vector2(0.5f, 1f);
            hRt.offsetMin = new Vector2(0f, -24f);
            hRt.offsetMax = Vector2.zero;
            hdr.AddComponent<Image>().color = headerColor ?? CardHeaderBgColor;

            CreateLabel("Title", hdr.transform, title, 10, FontStyle.Bold,
                TextAnchor.MiddleLeft, Color.white, new Vector2(12f, 0f), new Vector2(210f, 20f), new Vector2(0f, 0.5f));

            rightHintText = CreateLabel("RightHint", hdr.transform, "", 9, FontStyle.Bold,
                TextAnchor.MiddleRight, TealAccent, new Vector2(-10f, 0f), new Vector2(120f, 18f), new Vector2(1f, 0.5f));

            return go.transform;
        }

        private Text CreateHeroMetric(Transform parent, string name, string label, string value, Vector2 pos, float width)
        {
            var box = CreateUIObject(name, parent);
            var rt = box.GetComponent<RectTransform>();
            rt.anchorMin = new Vector2(0f, 1f);
            rt.anchorMax = new Vector2(0f, 1f);
            rt.pivot = new Vector2(0f, 1f);
            rt.anchoredPosition = pos + new Vector2(0f, 12f);
            rt.sizeDelta = new Vector2(width, 46f);

            CreateLabel("Lbl", box.transform, label, 9, FontStyle.Bold, TextAnchor.MiddleCenter,
                MutedText, new Vector2(0f, -2f), new Vector2(width, 16f), new Vector2(0.5f, 1f));
            return CreateLabel("Val", box.transform, value, 22, FontStyle.Bold, TextAnchor.MiddleCenter,
                Color.white, new Vector2(0f, -22f), new Vector2(width, 26f), new Vector2(0.5f, 1f));
        }

        private Text CreateMiniStatCell(Transform parent, string name, string label, string value, float x, float y, float width)
        {
            var cell = CreateUIObject(name, parent);
            var rt = cell.GetComponent<RectTransform>();
            rt.anchorMin = new Vector2(0f, 1f);
            rt.anchorMax = new Vector2(0f, 1f);
            rt.pivot = new Vector2(0f, 1f);
            rt.anchoredPosition = new Vector2(x, y + 14f);
            rt.sizeDelta = new Vector2(width, 32f);
            cell.AddComponent<Image>().color = new Color(0.08f, 0.10f, 0.12f, 0.85f);

            CreateLabel("Lbl", cell.transform, label, 8, FontStyle.Bold, TextAnchor.MiddleCenter,
                MutedText, new Vector2(0f, -2f), new Vector2(width - 4f, 12f), new Vector2(0.5f, 1f));
            return CreateLabel("Val", cell.transform, value, 11, FontStyle.Bold, TextAnchor.MiddleCenter,
                Color.white, new Vector2(0f, -15f), new Vector2(width - 4f, 15f), new Vector2(0.5f, 1f));
        }

        private Text CreateLogisticsBox(Transform parent, string name, string label, string value, float x, float y)
        {
            var cell = CreateUIObject(name, parent);
            var rt = cell.GetComponent<RectTransform>();
            rt.anchorMin = new Vector2(0f, 1f);
            rt.anchorMax = new Vector2(0f, 1f);
            rt.pivot = new Vector2(0f, 1f);
            rt.anchoredPosition = new Vector2(x, y + 10f);
            rt.sizeDelta = new Vector2(96f, 48f);
            cell.AddComponent<Image>().color = new Color(0.08f, 0.10f, 0.13f, 0.88f);
            AddOutline(cell, new Color(0.24f, 0.30f, 0.36f, 0.45f));

            CreateLabel("Lbl", cell.transform, label, 8, FontStyle.Bold, TextAnchor.MiddleCenter,
                MutedText, new Vector2(0f, -5f), new Vector2(90f, 14f), new Vector2(0.5f, 1f));
            return CreateLabel("Val", cell.transform, value, 13, FontStyle.Bold, TextAnchor.MiddleCenter,
                TealAccent, new Vector2(0f, -21f), new Vector2(90f, 22f), new Vector2(0.5f, 1f));
        }

        private Text CreateChallengeRow(Transform parent, string name, string label, string value, float y)
        {
            var row = CreateUIObject(name, parent);
            var rt = row.GetComponent<RectTransform>();
            rt.anchorMin = new Vector2(0f, 1f);
            rt.anchorMax = new Vector2(1f, 1f);
            rt.pivot = new Vector2(0.5f, 1f);
            rt.offsetMin = new Vector2(12f, y - 22f);
            rt.offsetMax = new Vector2(-12f, y);
            row.AddComponent<Image>().color = new Color(0.08f, 0.10f, 0.12f, 0.85f);

            CreateLabel("Lbl", row.transform, label, 10, FontStyle.Bold, TextAnchor.MiddleLeft,
                Color.white, new Vector2(8f, 0f), new Vector2(180f, 18f), new Vector2(0f, 0.5f));
            return CreateLabel("Val", row.transform, value, 11, FontStyle.Bold, TextAnchor.MiddleRight,
                AmberAccent, new Vector2(-8f, 0f), new Vector2(110f, 18f), new Vector2(1f, 0.5f));
        }

        private static RectTransform CreateProgressBar(Transform parent, string name, Vector2 offsetMin, Vector2 sizeAndTop, Color fillColor)
        {
            var bgGo = CreateUIObject(name, parent);
            var bgRt = bgGo.GetComponent<RectTransform>();
            bgRt.anchorMin = new Vector2(0f, 0f);
            bgRt.anchorMax = new Vector2(1f, 0f);
            bgRt.pivot = new Vector2(0.5f, 0f);
            bgRt.offsetMin = new Vector2(offsetMin.x, offsetMin.y);
            bgRt.offsetMax = new Vector2(sizeAndTop.x, offsetMin.y + sizeAndTop.y);
            bgGo.AddComponent<Image>().color = new Color(0.03f, 0.04f, 0.05f, 0.95f);

            var fillGo = CreateUIObject("Fill", bgGo.transform);
            var fillRt = fillGo.GetComponent<RectTransform>();
            fillRt.anchorMin = Vector2.zero;
            fillRt.anchorMax = new Vector2(0.1f, 1f);
            fillRt.offsetMin = Vector2.zero;
            fillRt.offsetMax = Vector2.zero;
            fillGo.AddComponent<Image>().color = fillColor;
            return fillRt;
        }

        private Button CreateActionButton(string name, Transform parent, string label, Vector2 pos, Vector2 size,
            Vector2 anchor, Color bgColor, Color textColor, int fontSize, UnityEngine.Events.UnityAction onClick)
        {
            var go = CreateUIObject(name, parent);
            var rt = go.GetComponent<RectTransform>();
            rt.anchorMin = anchor;
            rt.anchorMax = anchor;
            rt.pivot = anchor;
            rt.anchoredPosition = pos;
            rt.sizeDelta = size;

            var img = go.AddComponent<Image>();
            img.color = bgColor;
            AddOutline(go, CardBorderColor);

            var btn = go.AddComponent<Button>();
            btn.targetGraphic = img;
            var colors = btn.colors;
            colors.highlightedColor = new Color(1.20f, 1.20f, 1.20f, 1f);
            colors.pressedColor = new Color(0.82f, 0.82f, 0.82f, 1f);
            btn.colors = colors;
            if (onClick != null) btn.onClick.AddListener(onClick);

            var txt = CreateLabel("Label", go.transform, label, fontSize, FontStyle.Bold, TextAnchor.MiddleCenter,
                textColor, Vector2.zero, Vector2.zero, new Vector2(0.5f, 0.5f));
            StretchFull(txt.GetComponent<RectTransform>(), 6f, 2f);
            ScorchedProgressionUIManager.ApplySafeTextAndMask(go, txt, 6f, 2f, 8, fontSize, false);
            return btn;
        }

        private Text CreateLabel(string name, Transform parent, string text, int fontSize, FontStyle style,
            TextAnchor align, Color color, Vector2 pos, Vector2 size, Vector2 anchor)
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
            txt.resizeTextForBestFit = true;
            txt.resizeTextMinSize = 7;
            txt.resizeTextMaxSize = fontSize;
            txt.horizontalOverflow = HorizontalWrapMode.Wrap;
            txt.verticalOverflow = VerticalWrapMode.Truncate;
            return txt;
        }

        private static GameObject CreateUIObject(string name, Transform parent)
        {
            var go = new GameObject(name, typeof(RectTransform));
            go.transform.SetParent(parent, false);
            return go;
        }

        private static void StretchFull(RectTransform rt, float padX = 0f, float padY = 0f)
        {
            if (rt == null) return;
            rt.anchorMin = Vector2.zero;
            rt.anchorMax = Vector2.one;
            rt.offsetMin = new Vector2(padX, padY);
            rt.offsetMax = new Vector2(-padX, -padY);
        }

        private static void AddOutline(GameObject go, Color color)
        {
            var outline = go.AddComponent<Outline>();
            outline.effectColor = color;
            outline.effectDistance = new Vector2(1f, -1f);
        }

        #endregion
    }
}
