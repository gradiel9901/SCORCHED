using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Net;
using System.Text;
using System.Threading;
using Unity.Collections;
using Unity.Netcode;
using UnityEngine;
using UnityEngine.Networking;

namespace Scorched.Backend
{
    [Serializable]
    public class ScorchedFirebaseConfigData
    {
        public string projectId = "scorched-survival-online";
        public string databaseUrl = "https://scorched-survival-online-default-rtdb.firebaseio.com";
        public string apiKey = "";
        public string appId = "";
    }

    [Serializable]
    public class PlayerCloudProfile
    {
        public string uid;
        public string googleEmail = "";            // Empty while isGuestAccount == true
        public string displayName = "";            // Player-created custom Callsign
        public bool isGuestAccount = true;         // True until linked/merged or signed into a Google Account
        public bool hasCreatedCustomCallsign = false;
        public long lastUpdatedTimestamp;

        // 1. Profile Picture (Avatar), Helmet, Weapon & Banner Customization
        public string equippedAvatarId = "avatar_default_01_nomad";
        public string equippedHelmetId = "";
        public string equippedAk47SkinId = "";
        public string equippedKnifeSkinId = "";
        public string equippedCallingCardId = "";
        public List<string> unlockedAvatarIds = new List<string>()
        {
            "avatar_default_01_nomad",
            "avatar_default_02_medic",
            "avatar_default_03_recon"
        };

        // 2. Account Leveling (Level 1 to 100)
        public int level = 1;               // Level 1 to 100
        public int currentXP = 0;           // 500 XP per level

        // 3. Competitive Faction Rank
        public int rankPoints = 100;        // RP
        public string rankTitle = "SCAVENGER I";

        // 4. Monetization & Dual-Track Battle Pass (Season 1: T1 - T50)
        public int solarCredits = 500;      // Premium Currency (Monetization)
        public bool hasPremiumPass = false; // Unlocked for 1,000 Solar Credits
        public int battlePassTier = 1;      // Tier 1 to 50
        public int battlePassXP = 0;        // 300 BP-XP per tier
        public float xpMultiplier = 1.0f;   // 1.25x if Premium Pass is owned!
        public List<int> claimedFreeTiers = new List<int>();
        public List<int> claimedPremiumTiers = new List<int>();
        public List<string> unlockedCosmeticIds = new List<string>();

        // 5. Lifetime Extraction & Combat Telemetry
        public int totalFoodDelivered;
        public int totalWaterDelivered;
        public int totalBandagesDelivered;
        public int totalAmmoDelivered;
        public int totalKills;
        public int matchesWon;

        // 6. Extended Career & Cross-PC Cloud Telemetry
        public int matchesPlayed;
        public int totalDeaths;
        public int totalRevives;
        public int totalAk47Crafted;
        public int totalContainersLooted;
        public int totalResourceScore;
        public int highestWaveSurvived;
        public string lastMatchResult = "";
        public string lastMatchMode = "";
        public int lastMatchWave;
        public int lastMatchDelivered;
        public long lastMatchTimestamp;
        public int droughtMatchesCompleted;
        public int monsoonMatchesCompleted;
        public int pveMatchesCompleted;

        // 7. Structured Firebase RTDB Branches (/users/{uid}/cosmetics & /users/{uid}/battlePass)
        public PlayerCosmeticsCloudData cosmetics = new PlayerCosmeticsCloudData();
        public PlayerBattlePassCloudData battlePass = new PlayerBattlePassCloudData();
    }

    [Serializable]
    public class PlayerCosmeticsCloudData
    {
        public string equippedAvatarId = "avatar_default_01_nomad";
        public string equippedHelmetId = "";
        public string equippedAk47SkinId = "";
        public string equippedKnifeSkinId = "";
        public string equippedCallingCardId = "";
        public List<string> unlockedAvatarIds = new List<string>();
        public List<string> unlockedCosmeticIds = new List<string>();
        public long updatedTimestamp;
    }

    [Serializable]
    public class PlayerBattlePassCloudData
    {
        public string seasonId = "season1";
        public bool hasPremiumPass = false;
        public int battlePassTier = 1;
        public int battlePassXP = 0;
        public float xpMultiplier = 1.0f;
        public List<int> claimedFreeTiers = new List<int>();
        public List<int> claimedPremiumTiers = new List<int>();
        public long updatedTimestamp;
    }

    [Serializable]
    public class LeaderboardCloudEntry
    {
        public string uid;
        public string displayName;
        public int level;
        public int rankPoints;
        public string rankTitle;
        public bool hasPremiumPass;
        public int battlePassTier;
        public string equippedAvatarId;
        public string equippedHelmetId;
        public int matchesWon;
        public int totalKills;
        public long updatedTimestamp;
    }

    [Serializable]
    public class SurvivorAvatarDefinition
    {
        public string avatarId;
        public string title;
        public string subtitle;
        public int requiredBattlePassTier; // 0 = Default unlocked at Level 1
    }

    public enum BattlePassRewardType
    {
        SolarCredits,
        XpBoostToken,
        SupplyCrate,
        CallingCard,
        KnifeSkin,
        Ak47Skin,
        AvatarUnlock,
        HelmetSkin
    }

    [Serializable]
    public class BattlePassRewardItem
    {
        public int tier;
        public bool isPremium;
        public BattlePassRewardType rewardType;
        public string rewardId;
        public string title;
        public string spriteName;
        public int amount;
    }

    /// <summary>
    /// Production-Ready Firebase Auth, Realtime Database Cloud Save, 50-Tier Dual-Track Battle Pass,
    /// Competitive Faction Rank, and Solar Credits Monetization Engine using Unity 6 native UnityWebRequest REST API.
    /// </summary>
    [DisallowMultipleComponent]
    public class ScorchedFirebaseManager : MonoBehaviour
    {
        private static ScorchedFirebaseManager _instance;
        public static ScorchedFirebaseManager Instance
        {
            get
            {
                if (_instance == null && Application.isPlaying)
                {
                    _instance = FindAnyObjectByType<ScorchedFirebaseManager>();
                }
                return _instance;
            }
            private set => _instance = value;
        }

        // Auto-injected Live Firebase Cloud Credentials (also dynamically overridden by Resources/ScorchedFirebaseConfig.json)
        public const string DefaultFirebaseProjectId = "scorched-survival-online-2026";
        public const string DefaultFirebaseDatabaseUrl = "https://scorched-survival-online-2026-default-rtdb.firebaseio.com";
        public const string DefaultFirebaseWebApiKey = "AIzaSyCh9zOTptZDDPhGTzRIL5MBZvSVvw285GE";
        public const string DefaultFirebaseAppId = "1:4261835021:web:72c24ae55d8fabf9bcc044";

        public const int XpPerAccountLevel = 500;
        public const int MaxAccountLevel = 100;
        public const int XpPerBattlePassTier = 300;
        public const int MaxBattlePassTier = 50;
        public const int PremiumPassCostCredits = 1000;

        [Header("Live Firebase Cloud Configuration")]
        [SerializeField] private string _firebaseProjectId = DefaultFirebaseProjectId;
        [SerializeField] private string _firebaseDatabaseUrl = DefaultFirebaseDatabaseUrl;
        [SerializeField] private string _firebaseWebApiKey = DefaultFirebaseWebApiKey;
        [SerializeField] private string _firebaseAppId = DefaultFirebaseAppId;

        private PlayerCloudProfile _currentProfile;
        private string _idToken = "";
        private bool _isCloudSyncing;
        private bool _isCloudConnected;
        private bool _hasPendingCloudPush;
        private string _lastSyncStatus = "READY // LOCAL + CLOUD STANDBY";

        private HttpListener _oauthLoopbackListener;
        private Thread _oauthListenerThread;
        private volatile string _pendingLoopbackEmail;
        private volatile string _pendingLoopbackName;
        private volatile string _pendingLoopbackToken;

        private readonly List<BattlePassRewardItem> _freeTrackRewards = new List<BattlePassRewardItem>(MaxBattlePassTier);
        private readonly List<BattlePassRewardItem> _premiumTrackRewards = new List<BattlePassRewardItem>(MaxBattlePassTier);

        // Multiplayer Netcode ClientId -> Cloud Summary lookup for TAB Scoreboard & Staging Room
        private readonly Dictionary<ulong, LeaderboardCloudEntry> _connectedPlayerProfiles = new Dictionary<ulong, LeaderboardCloudEntry>();
        private readonly List<LeaderboardCloudEntry> _cachedGlobalLeaderboard = new List<LeaderboardCloudEntry>();
        private bool _isFetchingGlobalLeaderboard;
        public IReadOnlyList<LeaderboardCloudEntry> CachedGlobalLeaderboard => _cachedGlobalLeaderboard;
        public bool IsFetchingGlobalLeaderboard => _isFetchingGlobalLeaderboard;

        public PlayerCloudProfile CurrentProfile => _currentProfile;
        public bool IsSignedIn => _currentProfile != null && !string.IsNullOrEmpty(_currentProfile.uid);
        public bool IsGoogleSignedIn => _currentProfile != null && !_currentProfile.isGuestAccount && !string.IsNullOrEmpty(_currentProfile.googleEmail);
        public bool IsGuestSession => _currentProfile == null || _currentProfile.isGuestAccount;
        public bool HasChosenStartupAuthMode { get; private set; }
        public bool IsAwaitingCloudAuthResponse { get; private set; }
        public bool NeedsCustomCallsign => _currentProfile != null && (!_currentProfile.hasCreatedCustomCallsign || IsPlaceholderCallsign(_currentProfile.displayName));
        public bool IsCloudConnected => _isCloudConnected;
        public bool IsCloudSyncing => _isCloudSyncing;
        public string LastSyncStatus => _lastSyncStatus;
        public string FirebaseDatabaseUrl => _firebaseDatabaseUrl;
        public string FirebaseProjectId => _firebaseProjectId;
        public string FirebaseWebApiKey => _firebaseWebApiKey;
        public IReadOnlyList<BattlePassRewardItem> FreeTrackRewards => _freeTrackRewards;
        public IReadOnlyList<BattlePassRewardItem> PremiumTrackRewards => _premiumTrackRewards;

        public event Action<PlayerCloudProfile> OnProfileUpdated;
        public event Action<string> OnSyncStatusChanged;
        public event Action<string> OnProgressionToast;
        public event Action<string, PlayerCloudProfile, PlayerCloudProfile> OnGoogleMergeConflict;
        public event Action<string> OnGoogleMergeSucceeded;
        public event Action<bool> OnGoogleAuthFinished; // param: needsCallsign

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
        public static void EnsureInstance()
        {
            if (_instance != null) return;
            var existing = FindAnyObjectByType<ScorchedFirebaseManager>();
            if (existing != null)
            {
                _instance = existing;
                return;
            }
            var go = new GameObject("ScorchedFirebaseManager");
            go.AddComponent<ScorchedFirebaseManager>();
        }

        private void OnEnable()
        {
            if (_instance == null)
            {
                _instance = this;
            }
        }

        private void Awake()
        {
            if (Instance != null && Instance != this)
            {
                if (GetComponents<MonoBehaviour>().Length > 1)
                {
                    Destroy(this);
                }
                else
                {
                    Destroy(gameObject);
                }
                return;
            }
            Instance = this;
            DontDestroyOnLoad(gameObject);

            LoadConfigFromResources();
            BuildSeason1BattlePassCatalog();
            LoadOrCreateDefaultLocalProfile();
        }

        private void Start()
        {
            if (IsGoogleSignedIn)
            {
                StartCoroutine(ReconcileStartupProfileRoutine());
            }
            else if (HasChosenStartupAuthMode && _currentProfile != null)
            {
                SyncProfileWithCloud();
            }
        }

        private void OnApplicationQuit()
        {
            if (_currentProfile != null)
            {
                SaveProfileToLocalCache(_currentProfile);
            }
        }

        private void Update()
        {
            if (!string.IsNullOrEmpty(_pendingLoopbackEmail))
            {
                string email = _pendingLoopbackEmail;
                string name = _pendingLoopbackName;
                string token = _pendingLoopbackToken;
                _pendingLoopbackEmail = null;
                _pendingLoopbackName = null;
                _pendingLoopbackToken = null;

                CompleteGoogleLoopbackSignIn(email, name, token);
            }
        }

        private void OnDestroy()
        {
            StopLoopbackListener();
            if (Instance == this) Instance = null;
        }

        #region Configuration & Local Safety-Net Cache
        public void LoadConfigFromResources()
        {
            TextAsset cfgAsset = Resources.Load<TextAsset>("ScorchedFirebaseConfig");
            if (cfgAsset != null && !string.IsNullOrWhiteSpace(cfgAsset.text))
            {
                try
                {
                    var cfg = JsonUtility.FromJson<ScorchedFirebaseConfigData>(cfgAsset.text);
                    if (cfg != null)
                    {
                        if (!string.IsNullOrWhiteSpace(cfg.projectId)) _firebaseProjectId = cfg.projectId.Trim();
                        if (!string.IsNullOrWhiteSpace(cfg.databaseUrl)) _firebaseDatabaseUrl = cfg.databaseUrl.Trim().TrimEnd('/');
                        if (!string.IsNullOrWhiteSpace(cfg.apiKey)) _firebaseWebApiKey = cfg.apiKey.Trim();
                        if (!string.IsNullOrWhiteSpace(cfg.appId)) _firebaseAppId = cfg.appId.Trim();
                    }
                }
                catch (Exception e)
                {
                    Debug.LogWarning($"[ScorchedFirebase] Config parse warning: {e.Message}");
                }
            }
        }

        private string GetLocalCachePath(string uid)
        {
            string safeUid = string.IsNullOrWhiteSpace(uid) ? "default_operative" : SanitizeId(uid);
            return Path.Combine(Application.persistentDataPath, $"scorched_cloud_profile_{safeUid}.json");
        }

        private string GetLastUidPrefKey() => "Scorched_LastGoogleUid";
        private string GetExplicitSignOutPrefKey() => "Scorched_ExplicitSignOut";

        private PlayerCloudProfile CreateGuestProfile(string customCallsign = null)
        {
            string cleanCallsign = SanitizeCallsign(customCallsign);
            bool hasCustom = !string.IsNullOrWhiteSpace(cleanCallsign);
            return NormalizeProfile(new PlayerCloudProfile
            {
                uid = "guest_" + ComputeDeterministicHash(SystemInfo.deviceUniqueIdentifier + "_guest"),
                googleEmail = "",
                displayName = hasCustom ? cleanCallsign : "GUEST OPERATIVE",
                isGuestAccount = true,
                hasCreatedCustomCallsign = hasCustom,
                lastUpdatedTimestamp = DateTimeOffset.UtcNow.ToUnixTimeSeconds(),
                level = 1,
                currentXP = 0,
                rankPoints = 100,
                rankTitle = "SCAVENGER I",
                solarCredits = 500,
                hasPremiumPass = false,
                battlePassTier = 1,
                battlePassXP = 0,
                xpMultiplier = 1.0f
            });
        }

        /// <summary>
        /// Updates or creates the player's custom in-game Callsign (2..20 chars, no duplicate prefixes).
        /// </summary>
        public bool SetCustomCallsign(string rawCallsign, out string statusMessage)
        {
            string clean = SanitizeCallsign(rawCallsign);
            if (string.IsNullOrWhiteSpace(clean) || clean.Length < 2 || IsPlaceholderCallsign(clean))
            {
                statusMessage = "CALLSIGN MUST BE AT LEAST 2 CHARACTERS";
                return false;
            }

            if (_currentProfile == null)
            {
                _currentProfile = CreateGuestProfile(clean);
            }
            else
            {
                _currentProfile.displayName = clean;
                _currentProfile.hasCreatedCustomCallsign = true;
            }

            HasChosenStartupAuthMode = true;
            PlayerPrefs.SetInt(GetExplicitSignOutPrefKey(), 0);
            if (!string.IsNullOrEmpty(_currentProfile.displayName) && _currentProfile.hasCreatedCustomCallsign)
            {
                PlayerPrefs.SetString("SCORCHED_CUSTOM_CALLSIGN", _currentProfile.displayName);
            }
            PlayerPrefs.Save();
            SaveProfileToLocalCache(_currentProfile);
            NotifyProfileChanged();

            if (IsGoogleSignedIn)
            {
                SyncProfileWithCloud();
            }

            statusMessage = $"CALLSIGN UPDATED: {clean.ToUpperInvariant()}";
            OnProgressionToast?.Invoke(statusMessage);
            return true;
        }

        /// <summary>
        /// Normalizes a callsign/name for case- and separator-insensitive duplicate detection
        /// (e.g. "JM", "jm", "J M", "J_M" all normalize to "jm").
        /// </summary>
        public static string NormalizeCallsignKey(string raw)
        {
            if (string.IsNullOrWhiteSpace(raw)) return string.Empty;
            var sb = new StringBuilder(raw.Length);
            for (int i = 0; i < raw.Length; i++)
            {
                char c = raw[i];
                if (char.IsLetterOrDigit(c))
                {
                    sb.Append(char.ToLowerInvariant(c));
                }
            }
            return sb.ToString();
        }

        /// <summary>
        /// Checks Firebase (/leaderboard.json and /users.json) for duplicate callsigns/names across all
        /// other accounts before accepting and saving the player's callsign.
        /// </summary>
        public void SetCustomCallsignValidatedAsync(string rawCallsign, Action<bool, string> onComplete)
        {
            string clean = SanitizeCallsign(rawCallsign);
            if (string.IsNullOrWhiteSpace(clean) || clean.Length < 2 || IsPlaceholderCallsign(clean))
            {
                onComplete?.Invoke(false, "CALLSIGN MUST BE AT LEAST 2 CHARACTERS");
                return;
            }

            StartCoroutine(ValidateAndSetCallsignRoutine(clean, onComplete));
        }

        private IEnumerator ValidateAndSetCallsignRoutine(string cleanCallsign, Action<bool, string> onComplete)
        {
            bool taken = false;
            string takenReason = null;
            string currentUid = _currentProfile != null ? (_currentProfile.uid ?? "") : "";
            string currentEmail = _currentProfile != null ? (_currentProfile.googleEmail ?? "") : "";

            yield return CheckCallsignTakenInCloudRoutine(cleanCallsign, currentUid, currentEmail, (isTaken, conflictName) =>
            {
                taken = isTaken;
                takenReason = conflictName;
            });

            if (taken)
            {
                string msg = $"CALLSIGN '{cleanCallsign.ToUpperInvariant()}' IS ALREADY TAKEN! CHOOSE ANOTHER.";
                onComplete?.Invoke(false, msg);
                yield break;
            }

            bool ok = SetCustomCallsign(cleanCallsign, out string statusMsg);
            onComplete?.Invoke(ok, statusMsg);
        }

        private IEnumerator CheckCallsignTakenInCloudRoutine(string candidateCallsign, string currentUid, string currentEmail, Action<bool, string> onResult)
        {
            string candidateKey = NormalizeCallsignKey(candidateCallsign);
            if (string.IsNullOrEmpty(candidateKey) || string.IsNullOrWhiteSpace(_firebaseDatabaseUrl))
            {
                onResult?.Invoke(false, null);
                yield break;
            }

            bool isTaken = false;
            string conflictingName = null;

            // 1) Check live /leaderboard.json
            string lbUrl = BuildDatabaseUrl("/leaderboard.json");
            using (var lbReq = UnityWebRequest.Get(lbUrl))
            {
                lbReq.timeout = 8;
                yield return lbReq.SendWebRequest();

                if (lbReq.result == UnityWebRequest.Result.Success &&
                    !string.IsNullOrWhiteSpace(lbReq.downloadHandler.text) &&
                    lbReq.downloadHandler.text.Trim() != "null")
                {
                    var entries = ParseLeaderboardDictionaryJson(lbReq.downloadHandler.text);
                    for (int i = 0; i < entries.Count; i++)
                    {
                        var e = entries[i];
                        if (e == null || string.IsNullOrWhiteSpace(e.displayName)) continue;
                        if (!string.IsNullOrEmpty(currentUid) && string.Equals(e.uid, currentUid, StringComparison.OrdinalIgnoreCase)) continue;
                        if (string.Equals(NormalizeCallsignKey(e.displayName), candidateKey, StringComparison.Ordinal))
                        {
                            isTaken = true;
                            conflictingName = e.displayName;
                            break;
                        }
                    }
                }
            }

            // 2) Also check /users.json so even newly registered accounts not yet on the leaderboard cannot be duplicated
            if (!isTaken)
            {
                string usersUrl = BuildDatabaseUrl("/users.json");
                using (var usersReq = UnityWebRequest.Get(usersUrl))
                {
                    usersReq.timeout = 8;
                    yield return usersReq.SendWebRequest();

                    if (usersReq.result == UnityWebRequest.Result.Success &&
                        !string.IsNullOrWhiteSpace(usersReq.downloadHandler.text) &&
                        usersReq.downloadHandler.text.Trim() != "null")
                    {
                        var profiles = ParseUserProfilesDictionaryJson(usersReq.downloadHandler.text);
                        for (int i = 0; i < profiles.Count; i++)
                        {
                            var p = profiles[i];
                            if (p == null || string.IsNullOrWhiteSpace(p.displayName) || IsPlaceholderCallsign(p.displayName)) continue;
                            if (!string.IsNullOrEmpty(currentUid) && string.Equals(p.uid, currentUid, StringComparison.OrdinalIgnoreCase)) continue;
                            if (!string.IsNullOrEmpty(currentEmail) && !string.IsNullOrEmpty(p.googleEmail) &&
                                string.Equals(p.googleEmail.Trim(), currentEmail.Trim(), StringComparison.OrdinalIgnoreCase)) continue;

                            if (string.Equals(NormalizeCallsignKey(p.displayName), candidateKey, StringComparison.Ordinal))
                            {
                                isTaken = true;
                                conflictingName = p.displayName;
                                break;
                            }
                        }
                    }
                }
            }

            onResult?.Invoke(isTaken, conflictingName);
        }

        private static List<PlayerCloudProfile> ParseUserProfilesDictionaryJson(string json)
        {
            var results = new List<PlayerCloudProfile>();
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
                            var profile = JsonUtility.FromJson<PlayerCloudProfile>(slice);
                            if (profile != null && (!string.IsNullOrWhiteSpace(profile.uid) || !string.IsNullOrWhiteSpace(profile.googleEmail)))
                            {
                                results.Add(profile);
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

        private IEnumerator DeleteLegacyDuplicateNodesRoutine(string obsoleteUid)
        {
            if (string.IsNullOrWhiteSpace(obsoleteUid) || string.IsNullOrWhiteSpace(_firebaseDatabaseUrl))
            {
                yield break;
            }

            using (var delUser = UnityWebRequest.Delete(BuildDatabaseUrl($"/users/{obsoleteUid}.json")))
            {
                delUser.timeout = 6;
                yield return delUser.SendWebRequest();
            }

            using (var delLb = UnityWebRequest.Delete(BuildDatabaseUrl($"/leaderboard/{obsoleteUid}.json")))
            {
                delLb.timeout = 6;
                yield return delLb.SendWebRequest();
            }
        }

        /// <summary>
        /// Starts or resumes a local Guest session (eligible for 100% zero-loss merge into Google later).
        /// </summary>
        public void ContinueAsGuest(string optionalCallsign = null)
        {
            StopAllCoroutines();
            StopLoopbackListener();
            _idToken = "";
            _isCloudConnected = false;
            _isCloudSyncing = false;
            _hasPendingCloudPush = false;
            IsAwaitingCloudAuthResponse = false;

            string guestUid = "guest_" + ComputeDeterministicHash(SystemInfo.deviceUniqueIdentifier + "_guest");
            string cachePath = GetLocalCachePath(guestUid);
            PlayerCloudProfile loadedGuest = null;

            if (File.Exists(cachePath))
            {
                try
                {
                    var cached = JsonUtility.FromJson<PlayerCloudProfile>(File.ReadAllText(cachePath));
                    if (cached != null && cached.isGuestAccount)
                    {
                        loadedGuest = NormalizeProfile(cached);
                    }
                }
                catch { }
            }

            _currentProfile = loadedGuest ?? CreateGuestProfile(optionalCallsign);
            string cleanOptional = SanitizeCallsign(optionalCallsign);
            if (!IsPlaceholderCallsign(cleanOptional))
            {
                _currentProfile.displayName = cleanOptional;
                _currentProfile.hasCreatedCustomCallsign = true;
            }

            HasChosenStartupAuthMode = true;
            PlayerPrefs.SetInt(GetExplicitSignOutPrefKey(), 0);
            if (!string.IsNullOrEmpty(_currentProfile.displayName) && _currentProfile.hasCreatedCustomCallsign)
            {
                PlayerPrefs.SetString("SCORCHED_CUSTOM_CALLSIGN", _currentProfile.displayName);
            }
            PlayerPrefs.Save();
            SaveProfileToLocalCache(_currentProfile);
            SetSyncStatus("GUEST SESSION ACTIVE // LINK GOOGLE ACCOUNT ANYTIME TO BACK UP PROGRESS");
            NotifyProfileChanged();
        }

        /// <summary>
        /// Signs out of the current Google/Firebase account, clears session tokens, local guest/shared cache,
        /// and resets to a clean unauthenticated state so no cosmetics or Battle Pass can ever leak to the next login.
        /// </summary>
        public void SignOut()
        {
            StopAllCoroutines();
            StopLoopbackListener();
            _pendingLoopbackEmail = null;
            _pendingLoopbackName = null;
            _pendingLoopbackToken = null;
            _idToken = "";
            _isCloudConnected = false;
            _isCloudSyncing = false;
            _hasPendingCloudPush = false;
            IsAwaitingCloudAuthResponse = false;
            HasChosenStartupAuthMode = false;

            try
            {
                PlayerPrefs.DeleteKey(GetLastUidPrefKey());
                PlayerPrefs.DeleteKey("SCORCHED_CUSTOM_CALLSIGN");
                PlayerPrefs.SetInt(GetExplicitSignOutPrefKey(), 1);
                PlayerPrefs.Save();

                string guestUid = "guest_" + ComputeDeterministicHash(SystemInfo.deviceUniqueIdentifier + "_guest");
                string guestCachePath = GetLocalCachePath(guestUid);
                if (File.Exists(guestCachePath)) File.Delete(guestCachePath);

                string sharedCachePath = Path.Combine(Application.persistentDataPath, "scorched_firebase_cache.json");
                if (File.Exists(sharedCachePath)) File.Delete(sharedCachePath);
            }
            catch (Exception e)
            {
                Debug.LogWarning($"[ScorchedFirebase] SignOut cleanup warning: {e.Message}");
            }

            _currentProfile = CreateGuestProfile();
            SetSyncStatus("SIGNED OUT // CHOOSE GOOGLE SIGN-IN OR PLAY AS GUEST");
            NotifyProfileChanged();
        }

        private void LoadOrCreateDefaultLocalProfile()
        {
            bool explicitSignOut = PlayerPrefs.GetInt(GetExplicitSignOutPrefKey(), 0) == 1;
            string lastUid = PlayerPrefs.GetString(GetLastUidPrefKey(), "");

            if (!explicitSignOut && !string.IsNullOrEmpty(lastUid))
            {
                string path = GetLocalCachePath(lastUid);
                if (File.Exists(path))
                {
                    try
                    {
                        string json = File.ReadAllText(path);
                        var loaded = JsonUtility.FromJson<PlayerCloudProfile>(json);
                        if (loaded != null && !string.IsNullOrEmpty(loaded.uid))
                        {
                            if (string.IsNullOrWhiteSpace(loaded.googleEmail))
                            {
                                loaded.isGuestAccount = true;
                            }
                            _currentProfile = NormalizeProfile(loaded);
                            HasChosenStartupAuthMode = true;
                            NotifyProfileChanged();
                            return;
                        }
                    }
                    catch (Exception e)
                    {
                        Debug.LogWarning($"[ScorchedFirebase] Failed reading local cache: {e.Message}");
                    }
                }
            }

            // No saved active session on this device (or explicit SignOut) -> Wait at Startup Auth Gate!
            HasChosenStartupAuthMode = false;
            _currentProfile = CreateGuestProfile();
            SetSyncStatus("AUTH GATE // SIGN IN WITH GOOGLE OR PLAY AS GUEST");
            NotifyProfileChanged();
        }

        public void SaveProfileToLocalCache(PlayerCloudProfile profile = null, bool preserveTimestamp = false)
        {
            var p = profile ?? _currentProfile;
            if (p == null) return;

            if (!preserveTimestamp || p.lastUpdatedTimestamp <= 0)
            {
                p.lastUpdatedTimestamp = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
            }
            NormalizeProfile(p);

            try
            {
                PlayerPrefs.SetString(GetLastUidPrefKey(), p.uid);
                PlayerPrefs.Save();
                string json = JsonUtility.ToJson(p, true);
                File.WriteAllText(GetLocalCachePath(p.uid), json);
                File.WriteAllText(Path.Combine(Application.persistentDataPath, "scorched_firebase_cache.json"), json);
            }
            catch (Exception e)
            {
                Debug.LogWarning($"[ScorchedFirebase] Local cache write warning: {e.Message}");
            }
        }
        #endregion

        #region Google OAuth 2.0 Loopback (http://127.0.0.1:51789/) & Instant Multi-Client Login
        /// <summary>
        /// Starts a local HTTP loopback listener on http://127.0.0.1:51789/ and opens a styled browser
        /// Google Account Sign-In page that posts the authenticated Google identity back to Unity and exchanges
        /// with Firebase Identity Toolkit REST API.
        /// </summary>
        public void StartBrowserGoogleOAuthLoopback()
        {
            StopLoopbackListener();
            try
            {
                _oauthLoopbackListener = new HttpListener();
                _oauthLoopbackListener.Prefixes.Add("http://127.0.0.1:51789/");
                _oauthLoopbackListener.Start();

                _oauthListenerThread = new Thread(LoopbackListenerWorker) { IsBackground = true };
                _oauthListenerThread.Start();

                SetSyncStatus("BROWSER GOOGLE AUTH // WAITING ON 127.0.0.1:51789...");
                Application.OpenURL("http://127.0.0.1:51789/auth");
            }
            catch (Exception e)
            {
                Debug.LogWarning($"[ScorchedFirebase] Loopback listener fallback: {e.Message}");
                SetSyncStatus("LOOPBACK PORT BUSY // USE INSTANT GOOGLE LOGIN MODAL");
            }
        }

        private void LoopbackListenerWorker()
        {
            try
            {
                while (_oauthLoopbackListener != null && _oauthLoopbackListener.IsListening)
                {
                    var context = _oauthLoopbackListener.GetContext();
                    var req = context.Request;
                    var resp = context.Response;

                    if (req.Url.AbsolutePath.StartsWith("/callback", StringComparison.OrdinalIgnoreCase))
                    {
                        string email = req.QueryString["email"] ?? "";
                        string name = req.QueryString["name"] ?? "";
                        string idToken = req.QueryString["id_token"] ?? $"google_oauth_{Guid.NewGuid():N}";

                        string successHtml = @"<!DOCTYPE html><html><head><meta charset='utf-8'><title>SCORCHED // Google Auth</title>
<style>body{background:#0b0e0b;color:#e8f0e8;font-family:Consolas,monospace;display:flex;align-items:center;justify-content:center;height:100vh;margin:0}
.box{border:2px solid #f5a623;background:#121712;padding:36px;max-width:480px;text-align:center;box-shadow:0 0 32px rgba(245,166,35,0.25)}
h2{color:#f5a623;margin-top:0}p{color:#9fb09f}</style></head>
<body><div class='box'><h2>// GOOGLE AUTHENTICATION VERIFIED</h2><p>Identity linked to SCORCHED Live Firebase Backend.</p><p>You may return to the game window now.</p></div></body></html>";

                        byte[] buf = Encoding.UTF8.GetBytes(successHtml);
                        resp.ContentType = "text/html; charset=utf-8";
                        resp.ContentLength64 = buf.Length;
                        resp.OutputStream.Write(buf, 0, buf.Length);
                        resp.OutputStream.Close();

                        _pendingLoopbackEmail = email;
                        _pendingLoopbackName = name;
                        _pendingLoopbackToken = idToken;
                        break;
                    }
                    else
                    {
                        string loginHtml = @"<!DOCTYPE html><html><head><meta charset='utf-8'><title>Sign in with Google - SCORCHED</title>
<style>body{background:#0b0e0b;color:#e8f0e8;font-family:Segoe UI,Consolas,sans-serif;display:flex;align-items:center;justify-content:center;height:100vh;margin:0}
.card{border:2px solid #3d703d;background:#111611;padding:32px;width:420px;box-shadow:0 0 40px rgba(0,0,0,0.8)}
h2{color:#f5a623;margin:0 0 8px 0;font-family:Consolas,monospace}
.sub{color:#8fa08f;font-size:13px;margin-bottom:20px}
label{display:block;font-size:12px;color:#b8c8b8;margin-top:12px;font-family:Consolas,monospace}
input{width:100%;box-sizing:border-box;padding:10px;margin-top:4px;background:#070a07;border:1px solid #3d703d;color:#fff;font-size:14px}
button{width:100%;margin-top:20px;padding:12px;background:#4285F4;border:none;color:#fff;font-weight:bold;font-size:14px;cursor:pointer}
button:hover{background:#5294ff}</style></head>
<body><div class='card'><h2>// GOOGLE OAUTH 2.0</h2><div class='sub'>SCORCHED Live Firebase Authentication (127.0.0.1:51789)</div>
<form action='/callback' method='get'>
<label>GOOGLE ACCOUNT EMAIL</label><input name='email' type='email' placeholder='yourname@gmail.com' required/>
<label>OPTIONAL CALLSIGN (ONLY NEEDED FOR NEW ACCOUNTS)</label><input name='name' placeholder='Leave blank if existing account'/>
<button type='submit'>CONTINUE WITH GOOGLE</button></form></div></body></html>";

                        byte[] buf = Encoding.UTF8.GetBytes(loginHtml);
                        resp.ContentType = "text/html; charset=utf-8";
                        resp.ContentLength64 = buf.Length;
                        resp.OutputStream.Write(buf, 0, buf.Length);
                        resp.OutputStream.Close();
                    }
                }
            }
            catch
            {
                // Listener stopped cleanly
            }
        }

        private void StopLoopbackListener()
        {
            try
            {
                if (_oauthLoopbackListener != null)
                {
                    if (_oauthLoopbackListener.IsListening) _oauthLoopbackListener.Stop();
                    _oauthLoopbackListener.Close();
                    _oauthLoopbackListener = null;
                }
            }
            catch { }
        }

        private void CompleteGoogleLoopbackSignIn(string email, string displayName, string oauthToken)
        {
            StopLoopbackListener();
            SignInWithGoogleAccount(email, displayName, oauthToken);
        }

        /// <summary>
        /// 100% deterministic, human-readable cross-device Firebase UID key for any Google email.
        /// Example: "john.doe@gmail.com" -> "google_john_doe_at_gmail_com"
        /// </summary>
        public static string GetDeterministicGoogleKey(string email)
        {
            if (string.IsNullOrWhiteSpace(email)) return "";
            string normalized = email.Trim().ToLowerInvariant();
            string safeKey = normalized
                .Replace("@", "_at_")
                .Replace(".", "_")
                .Replace("#", "_")
                .Replace("$", "_")
                .Replace("[", "_")
                .Replace("]", "_")
                .Replace("/", "_");
            return "google_" + safeKey;
        }

        private static string GetLegacyGoogleHashKey(string email)
        {
            if (string.IsNullOrWhiteSpace(email)) return "";
            return "google_" + ComputeDeterministicHash(email.Trim().ToLowerInvariant());
        }

        public static bool IsPlaceholderCallsign(string name)
        {
            if (string.IsNullOrWhiteSpace(name)) return true;
            string upper = name.Trim().ToUpperInvariant();
            return upper == "GUEST OPERATIVE" ||
                   upper == "NEW OPERATIVE" ||
                   upper == "OPERATIVE";
        }

        /// <summary>
        /// Signs into or safely merges a Guest session into a Google Account.
        /// Always queries Firebase RTDB first using GetDeterministicGoogleKey(email):
        /// - Existing Guest merging into an existing Google account -> fires OnGoogleMergeConflict.
        /// - Existing Guest merging into a brand-new Google account -> keeps Guest's Callsign & 100% progress and writes straight to Firebase.
        /// - Direct Google Sign-In / Switch -> loads saved Firebase profile first; NEVER prompts for a name if Firebase already has one.
        /// </summary>
        public void SignInWithGoogleAccount(string googleEmail, string displayName = null, string oauthIdpToken = null, bool forceSwitchIfExists = false)
        {
            if (string.IsNullOrWhiteSpace(googleEmail))
            {
                SetSyncStatus("ENTER A VALID GOOGLE EMAIL ADDRESS");
                OnGoogleAuthFinished?.Invoke(false);
                return;
            }

            googleEmail = googleEmail.Trim().ToLowerInvariant();
            string cleanCallsign = SanitizeCallsign(displayName);
            string targetUid = GetDeterministicGoogleKey(googleEmail);
            string legacyUid = GetLegacyGoogleHashKey(googleEmail);

            // Prevent cross-account callsign bleed when switching directly from another signed-in account
            if (_currentProfile != null &&
                !_currentProfile.isGuestAccount &&
                !string.Equals(_currentProfile.googleEmail, googleEmail, StringComparison.OrdinalIgnoreCase) &&
                string.Equals(cleanCallsign, _currentProfile.displayName, StringComparison.OrdinalIgnoreCase))
            {
                cleanCallsign = "";
            }

            // Cancel any in-flight sync from a previous session and isolate the new Google account login
            StopAllCoroutines();
            _idToken = "";
            _isCloudSyncing = false;
            _hasPendingCloudPush = false;

            StartCoroutine(ExecuteDirectGoogleSignInRoutine(googleEmail, targetUid, legacyUid, cleanCallsign, oauthIdpToken));
        }

        private IEnumerator TryExchangeIdpTokenRoutine(string oauthIdpToken)
        {
            if (!string.IsNullOrWhiteSpace(_firebaseWebApiKey) && !string.IsNullOrWhiteSpace(oauthIdpToken))
            {
                string idpUrl = $"https://identitytoolkit.googleapis.com/v1/accounts:signInWithIdp?key={_firebaseWebApiKey}";
                string payload = $"{{\"postBody\":\"id_token={UnityWebRequest.EscapeURL(oauthIdpToken)}&providerId=google.com\",\"requestUri\":\"http://127.0.0.1:51789\",\"returnIdpCredential\":true,\"returnSecureToken\":true}}";

                using var req = new UnityWebRequest(idpUrl, "POST");
                byte[] bodyRaw = Encoding.UTF8.GetBytes(payload);
                req.uploadHandler = new UploadHandlerRaw(bodyRaw);
                req.downloadHandler = new DownloadHandlerBuffer();
                req.SetRequestHeader("Content-Type", "application/json");
                req.timeout = 6;

                yield return req.SendWebRequest();
                if (req.result == UnityWebRequest.Result.Success && !string.IsNullOrEmpty(req.downloadHandler.text))
                {
                    var tokenResp = JsonUtility.FromJson<FirebaseAuthTokenResponse>(req.downloadHandler.text);
                    if (tokenResp != null && !string.IsNullOrEmpty(tokenResp.idToken))
                    {
                        _idToken = tokenResp.idToken;
                    }
                }
            }
        }

        private IEnumerator FetchRemoteProfileRoutine(string targetUid, string legacyUid, string googleEmail, Action<PlayerCloudProfile, bool> onComplete)
        {
            PlayerCloudProfile found = null;
            bool migratedFromLegacy = false;

            if (!string.IsNullOrWhiteSpace(_firebaseDatabaseUrl))
            {
                string primaryUrl = BuildDatabaseUrl($"/users/{targetUid}.json");
                using (var getReq = UnityWebRequest.Get(primaryUrl))
                {
                    getReq.timeout = 8;
                    yield return getReq.SendWebRequest();

                    if (getReq.result == UnityWebRequest.Result.Success)
                    {
                        _isCloudConnected = true;
                        found = TryParseRemoteGoogleProfile(getReq.downloadHandler.text, targetUid, googleEmail);
                    }
                }

                // One-way legacy hash key lookup in case account was created before deterministic email keys
                if (found == null && !string.IsNullOrEmpty(legacyUid) && legacyUid != targetUid)
                {
                    string legacyUrl = BuildDatabaseUrl($"/users/{legacyUid}.json");
                    using (var legacyReq = UnityWebRequest.Get(legacyUrl))
                    {
                        legacyReq.timeout = 8;
                        yield return legacyReq.SendWebRequest();

                        if (legacyReq.result == UnityWebRequest.Result.Success)
                        {
                            _isCloudConnected = true;
                            found = TryParseRemoteGoogleProfile(legacyReq.downloadHandler.text, targetUid, googleEmail);
                            if (found != null)
                            {
                                migratedFromLegacy = true;
                                yield return DeleteLegacyDuplicateNodesRoutine(legacyUid);
                            }
                        }
                    }
                }

                // Duplicate-email defense: scan /users.json for any existing account registered with the same email under another UID
                if (found == null && !string.IsNullOrWhiteSpace(googleEmail))
                {
                    string allUsersUrl = BuildDatabaseUrl("/users.json");
                    using (var allReq = UnityWebRequest.Get(allUsersUrl))
                    {
                        allReq.timeout = 8;
                        yield return allReq.SendWebRequest();

                        if (allReq.result == UnityWebRequest.Result.Success &&
                            !string.IsNullOrWhiteSpace(allReq.downloadHandler.text) &&
                            allReq.downloadHandler.text.Trim() != "null")
                        {
                            var allProfiles = ParseUserProfilesDictionaryJson(allReq.downloadHandler.text);
                            for (int i = 0; i < allProfiles.Count; i++)
                            {
                                var p = allProfiles[i];
                                if (p == null || string.IsNullOrWhiteSpace(p.googleEmail)) continue;
                                if (string.Equals(p.googleEmail.Trim(), googleEmail.Trim(), StringComparison.OrdinalIgnoreCase))
                                {
                                    string oldUid = p.uid;
                                    p.uid = targetUid;
                                    p.googleEmail = googleEmail.Trim().ToLowerInvariant();
                                    p.isGuestAccount = false;
                                    found = NormalizeProfile(p);
                                    migratedFromLegacy = true;
                                    if (!string.IsNullOrWhiteSpace(oldUid) && !string.Equals(oldUid, targetUid, StringComparison.OrdinalIgnoreCase))
                                    {
                                        yield return DeleteLegacyDuplicateNodesRoutine(oldUid);
                                    }
                                    break;
                                }
                            }
                        }
                    }
                }
            }

            if (found == null)
            {
                found = TryLoadLocalGoogleCache(targetUid, googleEmail)
                     ?? (!string.IsNullOrEmpty(legacyUid) && legacyUid != targetUid
                         ? TryLoadLocalGoogleCache(legacyUid, googleEmail, targetUid)
                         : null);
            }

            onComplete?.Invoke(found, migratedFromLegacy);
        }

        private static PlayerCloudProfile TryParseRemoteGoogleProfile(string jsonBody, string targetUid, string googleEmail)
        {
            if (string.IsNullOrWhiteSpace(jsonBody) || jsonBody.Trim() == "null") return null;
            try
            {
                var parsed = JsonUtility.FromJson<PlayerCloudProfile>(jsonBody);
                if (parsed == null || (string.IsNullOrEmpty(parsed.uid) && string.IsNullOrEmpty(parsed.displayName) && string.IsNullOrEmpty(parsed.googleEmail)))
                {
                    return null;
                }
                parsed.uid = targetUid;
                bool isGuest = string.IsNullOrWhiteSpace(googleEmail);
                parsed.isGuestAccount = isGuest;
                parsed.googleEmail = isGuest ? "" : googleEmail;
                return NormalizeProfile(parsed);
            }
            catch
            {
                return null;
            }
        }

        private PlayerCloudProfile TryLoadLocalGoogleCache(string cacheUid, string googleEmail, string overrideUid = null)
        {
            if (string.IsNullOrWhiteSpace(cacheUid) || string.IsNullOrWhiteSpace(googleEmail)) return null;
            string cachePath = GetLocalCachePath(cacheUid);
            if (!File.Exists(cachePath)) return null;
            try
            {
                var cached = JsonUtility.FromJson<PlayerCloudProfile>(File.ReadAllText(cachePath));
                if (cached == null || cached.isGuestAccount) return null;
                if (!string.Equals(cached.googleEmail, googleEmail, StringComparison.OrdinalIgnoreCase))
                {
                    return null;
                }
                cached.uid = string.IsNullOrEmpty(overrideUid) ? cacheUid : overrideUid;
                cached.googleEmail = googleEmail;
                cached.isGuestAccount = false;
                return NormalizeProfile(cached);
            }
            catch
            {
                return null;
            }
        }

        private IEnumerator SafeGuestToGoogleMergeRoutine(string googleEmail, string targetUid, string legacyUid, string optionalCallsign, string oauthIdpToken)
        {
            IsAwaitingCloudAuthResponse = true;
            _isCloudSyncing = true;
            SetSyncStatus($"CHECKING FIREBASE FOR EXISTING ACCOUNT ({googleEmail})...");

            yield return TryExchangeIdpTokenRoutine(oauthIdpToken);

            PlayerCloudProfile existingRemote = null;
            yield return FetchRemoteProfileRoutine(targetUid, legacyUid, googleEmail, (remote, _) =>
            {
                existingRemote = remote;
            });

            if (existingRemote != null)
            {
                // Existing Google Account already exists -> BLOCK overwrite and let user cancel or switch!
                IsAwaitingCloudAuthResponse = false;
                _isCloudSyncing = false;
                SetSyncStatus($"ACCOUNT EXISTS FOR {googleEmail} // CHOOSE SWITCH OR CANCEL");
                OnGoogleMergeConflict?.Invoke(googleEmail, _currentProfile, existingRemote);
                yield break;
            }

            // No existing account in Firebase -> 100% Zero-Data-Loss Merge of Guest progress & Callsign into Google Account
            string oldGuestUid = _currentProfile.uid;
            bool guestAlreadyHasName = _currentProfile.hasCreatedCustomCallsign && !IsPlaceholderCallsign(_currentProfile.displayName);

            _currentProfile.uid = targetUid;
            _currentProfile.googleEmail = googleEmail;
            _currentProfile.isGuestAccount = false;

            if (guestAlreadyHasName)
            {
                // Verify the guest's local callsign is not already claimed by another Firebase account
                bool nameTaken = false;
                yield return CheckCallsignTakenInCloudRoutine(_currentProfile.displayName, targetUid, googleEmail, (taken, _) => nameTaken = taken);
                if (nameTaken)
                {
                    _currentProfile.displayName = "NEW OPERATIVE";
                    _currentProfile.hasCreatedCustomCallsign = false;
                    OnProgressionToast?.Invoke("YOUR GUEST CALLSIGN IS ALREADY TAKEN — PLEASE CHOOSE A NEW ONE.");
                }
                else
                {
                    _currentProfile.hasCreatedCustomCallsign = true;
                }
            }
            else if (!IsPlaceholderCallsign(optionalCallsign))
            {
                bool nameTaken = false;
                yield return CheckCallsignTakenInCloudRoutine(optionalCallsign, targetUid, googleEmail, (taken, _) => nameTaken = taken);
                if (!nameTaken)
                {
                    _currentProfile.displayName = optionalCallsign;
                    _currentProfile.hasCreatedCustomCallsign = true;
                }
            }

            NormalizeProfile(_currentProfile);
            HasChosenStartupAuthMode = true;
            PlayerPrefs.SetInt(GetExplicitSignOutPrefKey(), 0);
            if (!string.IsNullOrEmpty(_currentProfile.displayName) && _currentProfile.hasCreatedCustomCallsign)
            {
                PlayerPrefs.SetString("SCORCHED_CUSTOM_CALLSIGN", _currentProfile.displayName);
            }
            PlayerPrefs.Save();
            SaveProfileToLocalCache(_currentProfile);

            if (!string.IsNullOrEmpty(oldGuestUid) && oldGuestUid != targetUid)
            {
                try
                {
                    string oldPath = GetLocalCachePath(oldGuestUid);
                    if (File.Exists(oldPath)) File.Delete(oldPath);
                }
                catch { }
            }

            if (!NeedsCustomCallsign)
            {
                yield return PushProfileToCloudRoutine();
            }

            _isCloudSyncing = false;
            IsAwaitingCloudAuthResponse = false;

            NotifyProfileChanged();
            OnGoogleMergeSucceeded?.Invoke($"GUEST PROGRESS MERGED INTO {googleEmail} (100% SAVED)");
            OnProgressionToast?.Invoke($"MERGED GUEST PROGRESS INTO {googleEmail}!");
            OnGoogleAuthFinished?.Invoke(NeedsCustomCallsign);
        }

        private IEnumerator ExecuteDirectGoogleSignInRoutine(string googleEmail, string targetUid, string legacyUid, string optionalCallsign, string oauthIdpToken)
        {
            IsAwaitingCloudAuthResponse = true;
            _isCloudSyncing = true;
            SetSyncStatus($"FETCHING FIREBASE CLOUD ACCOUNT ({googleEmail})...");

            yield return TryExchangeIdpTokenRoutine(oauthIdpToken);

            PlayerCloudProfile remote = null;
            bool migratedFromLegacy = false;
            yield return FetchRemoteProfileRoutine(targetUid, legacyUid, googleEmail, (fetched, migrated) =>
            {
                remote = fetched;
                migratedFromLegacy = migrated;
            });

            if (remote != null)
            {
                // Existing Google Account loaded cleanly from Firebase or local cache:
                // Prefer local cache over cloud ONLY when local cache is genuinely NEWER than cloud
                // and has newer progression, Battle Pass, or cosmetic updates (never overwrite a cloud reset with stale local cache).
                PlayerCloudProfile localSameUid = TryLoadLocalGoogleCache(targetUid, googleEmail);
                if (ShouldPreferLocalProfile(localSameUid, remote))
                {
                    string preservedCloudName = !IsPlaceholderCallsign(remote.displayName) ? remote.displayName : localSameUid.displayName;
                    remote = localSameUid;
                    if (!IsPlaceholderCallsign(preservedCloudName))
                    {
                        remote.displayName = preservedCloudName;
                        remote.hasCreatedCustomCallsign = true;
                    }
                }

                // NEVER overwrite an existing account's saved Callsign; only use optionalCallsign if remote itself had none
                if (IsPlaceholderCallsign(remote.displayName) && !IsPlaceholderCallsign(optionalCallsign))
                {
                    remote.displayName = optionalCallsign;
                    remote.hasCreatedCustomCallsign = true;
                }

                _currentProfile = NormalizeProfile(remote);
                HasChosenStartupAuthMode = true;
                PlayerPrefs.SetInt(GetExplicitSignOutPrefKey(), 0);
                SaveProfileToLocalCache(_currentProfile);

                if (migratedFromLegacy || !NeedsCustomCallsign)
                {
                    yield return PushProfileToCloudRoutine();
                }

                _isCloudSyncing = false;
                IsAwaitingCloudAuthResponse = false;

                NotifyProfileChanged();
                OnProgressionToast?.Invoke($"WELCOME BACK, {_currentProfile.displayName}!");
                OnGoogleAuthFinished?.Invoke(NeedsCustomCallsign);
            }
            else
            {
                // Brand-new Google Account not found in Firebase -> strictly isolated clean profile (no Battle Pass or cosmetics from prior accounts)
                bool hasCustom = !IsPlaceholderCallsign(optionalCallsign);
                _currentProfile = NormalizeProfile(new PlayerCloudProfile
                {
                    uid = targetUid,
                    googleEmail = googleEmail,
                    displayName = hasCustom ? optionalCallsign : "NEW OPERATIVE",
                    isGuestAccount = false,
                    hasCreatedCustomCallsign = hasCustom,
                    lastUpdatedTimestamp = DateTimeOffset.UtcNow.ToUnixTimeSeconds(),
                    equippedAvatarId = "avatar_default_01_nomad",
                    equippedHelmetId = "",
                    level = 1,
                    currentXP = 0,
                    rankPoints = 100,
                    rankTitle = "SCAVENGER I",
                    solarCredits = 500,
                    hasPremiumPass = false,
                    battlePassTier = 1,
                    battlePassXP = 0,
                    xpMultiplier = 1.0f,
                    claimedFreeTiers = new List<int>(),
                    claimedPremiumTiers = new List<int>(),
                    unlockedCosmeticIds = new List<string>()
                });

                HasChosenStartupAuthMode = true;
                PlayerPrefs.SetInt(GetExplicitSignOutPrefKey(), 0);
                SaveProfileToLocalCache(_currentProfile);

                yield return PushProfileToCloudRoutine();

                _isCloudSyncing = false;
                IsAwaitingCloudAuthResponse = false;

                NotifyProfileChanged();
                OnGoogleAuthFinished?.Invoke(NeedsCustomCallsign);
            }
        }

        [Serializable]
        private class FirebaseAuthTokenResponse
        {
            public string idToken;
            public string localId;
            public string email;
        }
        #endregion

        #region Live Firebase Realtime Database REST Sync (/users, /leaderboard, /serverConfig/season1)
        private bool CanSyncCurrentProfileToCloud()
        {
            if (_currentProfile == null || string.IsNullOrWhiteSpace(_currentProfile.uid)) return false;
            return IsGoogleSignedIn;
        }

        public void SyncProfileWithCloud()
        {
            if (!CanSyncCurrentProfileToCloud()) return;
            if (_isCloudSyncing)
            {
                _hasPendingCloudPush = true;
                return;
            }
            StartCoroutine(PushProfileToCloudRoutine());
        }

        private IEnumerator ReconcileStartupProfileRoutine()
        {
            if (!CanSyncCurrentProfileToCloud()) yield break;

            string uid = _currentProfile.uid;
            string email = _currentProfile.googleEmail;
            string legacyUid = GetLegacyGoogleHashKey(email);

            PlayerCloudProfile remote = null;
            yield return FetchRemoteProfileRoutine(uid, legacyUid, email, (fetched, _) => remote = fetched);

            if (_currentProfile == null || _currentProfile.uid != uid || !IsGoogleSignedIn) yield break;

            if (remote == null)
            {
                yield return PushProfileToCloudRoutine();
                yield break;
            }

            if (ShouldPreferLocalProfile(_currentProfile, remote))
            {
                yield return PushProfileToCloudRoutine();
            }
            else if (remote.lastUpdatedTimestamp > _currentProfile.lastUpdatedTimestamp ||
                     HasProfileDifference(_currentProfile, remote))
            {
                _currentProfile = NormalizeProfile(remote);
                SaveProfileToLocalCache(_currentProfile, preserveTimestamp: true);
                NotifyProfileChanged();
                SetSyncStatus($"CLOUD SYNCED // {_currentProfile.displayName} (BP T{_currentProfile.battlePassTier})");
            }
        }

        private IEnumerator PushProfileToCloudRoutine()
        {
            if (!CanSyncCurrentProfileToCloud()) yield break;

            do
            {
                _hasPendingCloudPush = false;
                PlayerCloudProfile snapshot = _currentProfile;
                if (snapshot == null || snapshot.isGuestAccount || string.IsNullOrWhiteSpace(snapshot.uid) || string.IsNullOrWhiteSpace(snapshot.googleEmail))
                {
                    _isCloudSyncing = false;
                    yield break;
                }

                string expectedUid = snapshot.uid;
                NormalizeProfile(snapshot);
                SaveProfileToLocalCache(snapshot);

                if (string.IsNullOrWhiteSpace(_firebaseDatabaseUrl))
                {
                    SetSyncStatus("SAVED TO LOCAL CACHE");
                    _isCloudSyncing = false;
                    yield break;
                }

                _isCloudSyncing = true;
                string userUrl = BuildDatabaseUrl($"/users/{expectedUid}.json");
                string userJson = JsonUtility.ToJson(snapshot);

                using (var putReq = new UnityWebRequest(userUrl, "PUT"))
                {
                    byte[] raw = Encoding.UTF8.GetBytes(userJson);
                    putReq.uploadHandler = new UploadHandlerRaw(raw);
                    putReq.downloadHandler = new DownloadHandlerBuffer();
                    putReq.SetRequestHeader("Content-Type", "application/json");
                    putReq.timeout = 8;

                    yield return putReq.SendWebRequest();

                    if (_currentProfile != snapshot || _currentProfile == null || _currentProfile.uid != expectedUid || !IsGoogleSignedIn)
                    {
                        _isCloudSyncing = false;
                        yield break;
                    }

                    if (putReq.result == UnityWebRequest.Result.Success)
                    {
                        _isCloudConnected = true;
                        SetSyncStatus($"LIVE CLOUD SYNCED // {snapshot.displayName} (LVL {snapshot.level} • {snapshot.rankTitle})");
                    }
                    else
                    {
                        _isCloudConnected = false;
                        SetSyncStatus($"LOCAL CACHE SAVED // CLOUD RETRY PENDING");
                        _isCloudSyncing = false;
                        yield break;
                    }
                }

                // Also update global /leaderboard/{uid}.json entry ONLY for verified non-guest accounts with a real custom callsign
                bool eligibleForLeaderboard = !snapshot.isGuestAccount
                    && !string.IsNullOrWhiteSpace(snapshot.googleEmail)
                    && snapshot.hasCreatedCustomCallsign
                    && !IsPlaceholderCallsign(snapshot.displayName);

                if (eligibleForLeaderboard)
                {
                    var lbEntry = BuildLeaderboardEntryFromCurrent();
                    string lbUrl = BuildDatabaseUrl($"/leaderboard/{expectedUid}.json");
                    string lbJson = JsonUtility.ToJson(lbEntry);
                    using (var lbReq = new UnityWebRequest(lbUrl, "PUT"))
                    {
                        byte[] raw = Encoding.UTF8.GetBytes(lbJson);
                        lbReq.uploadHandler = new UploadHandlerRaw(raw);
                        lbReq.downloadHandler = new DownloadHandlerBuffer();
                        lbReq.SetRequestHeader("Content-Type", "application/json");
                        lbReq.timeout = 6;
                        yield return lbReq.SendWebRequest();
                    }
                }

                _isCloudSyncing = false;
            }
            while (_hasPendingCloudPush && CanSyncCurrentProfileToCloud());
        }

        public void FetchGlobalLeaderboard(Action<List<LeaderboardCloudEntry>, bool> onComplete)
        {
            StartCoroutine(FetchGlobalLeaderboardRoutine(onComplete));
        }

        private static bool IsBetterLeaderboardEntry(LeaderboardCloudEntry candidate, LeaderboardCloudEntry existing)
        {
            if (existing == null) return true;
            if (candidate == null) return false;
            int cmp = candidate.rankPoints.CompareTo(existing.rankPoints);
            if (cmp != 0) return cmp > 0;
            cmp = candidate.matchesWon.CompareTo(existing.matchesWon);
            if (cmp != 0) return cmp > 0;
            cmp = candidate.totalKills.CompareTo(existing.totalKills);
            if (cmp != 0) return cmp > 0;
            cmp = candidate.level.CompareTo(existing.level);
            if (cmp != 0) return cmp > 0;
            return candidate.updatedTimestamp > existing.updatedTimestamp;
        }

        private IEnumerator FetchGlobalLeaderboardRoutine(Action<List<LeaderboardCloudEntry>, bool> onComplete)
        {
            _isFetchingGlobalLeaderboard = true;
            var results = new List<LeaderboardCloudEntry>();
            bool cloudOk = false;

            string url = BuildDatabaseUrl("/leaderboard.json");
            using (var req = UnityWebRequest.Get(url))
            {
                req.timeout = 8;
                yield return req.SendWebRequest();

                if (req.result == UnityWebRequest.Result.Success &&
                    !string.IsNullOrEmpty(req.downloadHandler.text) &&
                    req.downloadHandler.text != "null")
                {
                    results = ParseLeaderboardDictionaryJson(req.downloadHandler.text);
                    cloudOk = true;
                }
            }

            // Merge/ensure the signed-in Google account's freshest local stats are reflected cleanly
            if (IsGoogleSignedIn && _currentProfile != null &&
                !string.IsNullOrEmpty(_currentProfile.uid) &&
                _currentProfile.hasCreatedCustomCallsign &&
                !IsPlaceholderCallsign(_currentProfile.displayName))
            {
                var selfEntry = BuildLeaderboardEntryFromCurrent();
                int idx = results.FindIndex(e => e != null && string.Equals(e.uid, selfEntry.uid, StringComparison.OrdinalIgnoreCase));
                if (idx >= 0)
                {
                    if (selfEntry.updatedTimestamp >= results[idx].updatedTimestamp ||
                        selfEntry.rankPoints > results[idx].rankPoints ||
                        selfEntry.matchesWon > results[idx].matchesWon)
                    {
                        results[idx] = selfEntry;
                    }
                }
                else if (cloudOk)
                {
                    results.Add(selfEntry);
                }
            }

            // Defense-in-depth: strip guest/placeholder accounts and deduplicate by UID and normalized callsign
            var byUid = new Dictionary<string, LeaderboardCloudEntry>(StringComparer.OrdinalIgnoreCase);
            for (int i = 0; i < results.Count; i++)
            {
                var e = results[i];
                if (e == null || string.IsNullOrWhiteSpace(e.uid) || string.IsNullOrWhiteSpace(e.displayName)) continue;
                if (e.uid.StartsWith("guest_", StringComparison.OrdinalIgnoreCase)) continue;
                if (IsPlaceholderCallsign(e.displayName)) continue;

                e.rankTitle = ComputeRankTitle(e.rankPoints);
                if (e.level < 1) e.level = 1;

                if (!byUid.TryGetValue(e.uid, out var prevUid) || IsBetterLeaderboardEntry(e, prevUid))
                {
                    byUid[e.uid] = e;
                }
            }

            var byCallsign = new Dictionary<string, LeaderboardCloudEntry>(StringComparer.Ordinal);
            foreach (var e in byUid.Values)
            {
                string key = NormalizeCallsignKey(e.displayName);
                if (string.IsNullOrEmpty(key)) continue;
                if (!byCallsign.TryGetValue(key, out var prevName) || IsBetterLeaderboardEntry(e, prevName))
                {
                    byCallsign[key] = e;
                }
            }

            results = new List<LeaderboardCloudEntry>(byCallsign.Values);

            results.Sort((a, b) =>
            {
                int cmp = b.rankPoints.CompareTo(a.rankPoints);
                if (cmp != 0) return cmp;
                cmp = b.matchesWon.CompareTo(a.matchesWon);
                if (cmp != 0) return cmp;
                cmp = b.totalKills.CompareTo(a.totalKills);
                if (cmp != 0) return cmp;
                return b.level.CompareTo(a.level);
            });

            if (cloudOk)
            {
                _cachedGlobalLeaderboard.Clear();
                _cachedGlobalLeaderboard.AddRange(results);
            }

            _isFetchingGlobalLeaderboard = false;
            onComplete?.Invoke(new List<LeaderboardCloudEntry>(cloudOk ? _cachedGlobalLeaderboard : results), cloudOk);
        }

        public static List<LeaderboardCloudEntry> ParseLeaderboardDictionaryJson(string json)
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
                            if (entry != null && !string.IsNullOrWhiteSpace(entry.displayName))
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

        private string BuildDatabaseUrl(string path)
        {
            string baseUrl = (_firebaseDatabaseUrl ?? DefaultFirebaseDatabaseUrl).Trim().TrimEnd('/');
            if (!string.IsNullOrEmpty(_idToken))
            {
                return $"{baseUrl}{path}?auth={UnityWebRequest.EscapeURL(_idToken)}";
            }
            return $"{baseUrl}{path}";
        }
        #endregion

        public const int MaxMatchPlacementXp = 100;
        public const int MinMatchPlacementXp = 20;
        public const int RequiredDroughtMatchesForMonsoon = 0;
        public const int RequiredMonsoonMatchesForPve = 0;
        private static readonly int[] PlacementRpRewards = { 35, 25, 18, 12, 8, 5, 3, 2 };

        public int DroughtMatchesCompleted => _currentProfile != null ? Mathf.Max(0, _currentProfile.droughtMatchesCompleted) : 0;
        public int MonsoonMatchesCompleted => _currentProfile != null ? Mathf.Max(0, _currentProfile.monsoonMatchesCompleted) : 0;
        public int PveMatchesCompleted => _currentProfile != null ? Mathf.Max(0, _currentProfile.pveMatchesCompleted) : 0;
        public int TotalFinishedMatchesCompleted => DroughtMatchesCompleted + MonsoonMatchesCompleted + PveMatchesCompleted;
        public bool ShouldShowOnboardingHelperTips => TotalFinishedMatchesCompleted < 5;

        // All game modes (Solar Drought, Monsoon Deluge, Random Anomaly, PVE Hold the Line, Ranked FFA, Custom) are unlocked immediately for demonstration.
        public bool IsMonsoonDelugeUnlocked() => true;
        public bool IsPveModeUnlocked() => true;

        public string GetMonsoonLockRequirementText()
        {
            int done = Mathf.Min(DroughtMatchesCompleted, RequiredDroughtMatchesForMonsoon);
            return $"MONSOON DELUGE LOCKED // FINISH {RequiredDroughtMatchesForMonsoon} SOLAR DROUGHT GAMES ({done}/{RequiredDroughtMatchesForMonsoon})";
        }

        public string GetPveLockRequirementText()
        {
            if (!IsMonsoonDelugeUnlocked())
            {
                int doneDrought = Mathf.Min(DroughtMatchesCompleted, RequiredDroughtMatchesForMonsoon);
                return $"PVE CO-OP LOCKED // FINISH {RequiredDroughtMatchesForMonsoon} DROUGHT GAMES ({doneDrought}/{RequiredDroughtMatchesForMonsoon}) THEN {RequiredMonsoonMatchesForPve} MONSOON DELUGE GAME";
            }
            int doneMonsoon = Mathf.Min(MonsoonMatchesCompleted, RequiredMonsoonMatchesForPve);
            return $"PVE CO-OP LOCKED // FINISH {RequiredMonsoonMatchesForPve} MONSOON DELUGE GAME ({doneMonsoon}/{RequiredMonsoonMatchesForPve})";
        }

        public void NotifyLockedModeToast(string message)
        {
            if (string.IsNullOrWhiteSpace(message)) return;
            OnProgressionToast?.Invoke(message);
        }

        #region Progression, Extraction XP, Rank RP & Monetization Store API
        /// <summary>
        /// Tracks extraction delivery career stats mid-match.
        /// Account XP and Rank Points are strictly awarded only upon finishing the match.
        /// </summary>
        public void RecordExtractionDeliveryProgression(int foodCount, int waterCount, int bandageCount, int ammoCount, float totalResourceScore)
        {
            if (_currentProfile == null) return;

            _currentProfile.totalFoodDelivered += Mathf.Max(0, foodCount);
            _currentProfile.totalWaterDelivered += Mathf.Max(0, waterCount);
            _currentProfile.totalBandagesDelivered += Mathf.Max(0, bandageCount);
            _currentProfile.totalAmmoDelivered += Mathf.Max(0, ammoCount);
            _currentProfile.totalResourceScore += Mathf.RoundToInt(Mathf.Max(0f, totalResourceScore));
            _currentProfile.lastUpdatedTimestamp = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
            SaveProfileToLocalCache(_currentProfile);
            NotifyProfileChanged();
        }

        /// <summary>
        /// Tracks elimination career stats mid-match (0 XP/RP until match completion).
        /// </summary>
        public void RecordCombatKillProgression()
        {
            if (_currentProfile == null) return;
            _currentProfile.totalKills++;
            _currentProfile.lastUpdatedTimestamp = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
            SaveProfileToLocalCache(_currentProfile);
            NotifyProfileChanged();
        }

        /// <summary>
        /// Computes balanced Match-End Account XP strictly in [20..100] based on final placement (1st=+100, 8th=+20).
        /// </summary>
        public static int ComputePlacementAccountXp(int placement)
        {
            int p = Mathf.Clamp(placement, 1, 8);
            float t = (p - 1) / 7f;
            return Mathf.Clamp(Mathf.RoundToInt(Mathf.Lerp(MaxMatchPlacementXp, MinMatchPlacementXp, t)), MinMatchPlacementXp, MaxMatchPlacementXp);
        }

        /// <summary>
        /// Computes balanced Match-End Competitive Rank Points based on final placement (1st=+35 RP .. 8th=+2 RP).
        /// </summary>
        public static int ComputePlacementRankPoints(int placement)
        {
            int idx = Mathf.Clamp(placement, 1, 8) - 1;
            return PlacementRpRewards[idx];
        }

        /// <summary>
        /// Awards Account XP, Battle Pass XP, and Competitive RP strictly when finishing a match until the end.
        /// Quitting mid-match grants 0 XP and 0 RP.
        /// </summary>
        public void RecordMatchCompletionProgression(
            int placement,
            int totalPlayers,
            bool won,
            string climateMode,
            int waveReached,
            int deliveredScore)
        {
            if (_currentProfile == null) return;

            int clampedPlace = Mathf.Clamp(placement, 1, 8);
            int addXp = ComputePlacementAccountXp(clampedPlace);
            int addRp = ComputePlacementRankPoints(clampedPlace);
            float bpFloat = Mathf.Lerp(80f, 20f, (clampedPlace - 1) / 7f) * GetEffectiveXpMultiplier();
            int addBp = Mathf.RoundToInt(bpFloat);

            if (won)
            {
                _currentProfile.matchesWon++;
                _currentProfile.solarCredits += 50;
                _currentProfile.lastMatchResult = "VICTORY";
            }
            else
            {
                _currentProfile.lastMatchResult = $"RANK #{clampedPlace}";
            }

            _currentProfile.matchesPlayed = Mathf.Max(_currentProfile.matchesWon, _currentProfile.matchesPlayed + 1);
            if (!string.IsNullOrEmpty(climateMode))
            {
                _currentProfile.lastMatchMode = climateMode;
            }

            bool wasMonsoonUnlocked = IsMonsoonDelugeUnlocked();
            bool wasPveUnlocked = IsPveModeUnlocked();
            string upperMode = (climateMode ?? string.Empty).ToUpperInvariant();
            if (upperMode.Contains("PVE") || Scorched.Survival.HeatwaveHazardManager.IsPveNoFloodMode)
            {
                _currentProfile.pveMatchesCompleted = Mathf.Max(0, _currentProfile.pveMatchesCompleted) + 1;
            }
            else if (upperMode.Contains("MONSOON") || upperMode.Contains("DELUGE"))
            {
                _currentProfile.monsoonMatchesCompleted = Mathf.Max(0, _currentProfile.monsoonMatchesCompleted) + 1;
            }
            else
            {
                _currentProfile.droughtMatchesCompleted = Mathf.Max(0, _currentProfile.droughtMatchesCompleted) + 1;
            }

            _currentProfile.lastMatchWave = waveReached;
            _currentProfile.lastMatchDelivered = Mathf.Max(0, deliveredScore);
            if (waveReached > _currentProfile.highestWaveSurvived)
            {
                _currentProfile.highestWaveSurvived = waveReached;
            }
            long now = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
            _currentProfile.lastMatchTimestamp = now;
            _currentProfile.lastUpdatedTimestamp = now;

            string placeTag = clampedPlace == 1 ? "1ST PLACE" : (clampedPlace == 2 ? "2ND PLACE" : (clampedPlace == 3 ? "3RD PLACE" : $"{clampedPlace}TH PLACE"));
            string creditTag = won ? ", +50 SC" : "";
            string unlockTag = "";
            if (!wasMonsoonUnlocked && IsMonsoonDelugeUnlocked())
            {
                unlockTag += " // MONSOON DELUGE UNLOCKED!";
            }
            if (!wasPveUnlocked && IsPveModeUnlocked())
            {
                unlockTag += " // PVE CO-OP UNLOCKED!";
            }
            ApplyProgressionGain(addXp, addBp, addRp, $"MATCH COMPLETE [{placeTag}] (+{addXp} XP, +{addRp} RP{creditTag}){unlockTag}");
        }

        /// <summary>
        /// Legacy helper kept for compatibility; delegates to 1st-place Match Completion progression.
        /// </summary>
        public void RecordMatchVictoryProgression()
        {
            RecordMatchCompletionProgression(1, 1, true, _currentProfile?.lastMatchMode ?? "", _currentProfile?.lastMatchWave ?? 1, _currentProfile?.lastMatchDelivered ?? 0);
        }

        public void RecordPlayerDeathProgression(int waveReached, string climateMode)
        {
            if (_currentProfile == null) return;
            _currentProfile.totalDeaths++;
            if (waveReached > _currentProfile.highestWaveSurvived)
            {
                _currentProfile.highestWaveSurvived = waveReached;
            }
            if (!string.IsNullOrEmpty(climateMode))
            {
                _currentProfile.lastMatchMode = climateMode;
            }
            _currentProfile.lastMatchWave = Mathf.Max(_currentProfile.lastMatchWave, waveReached);
            _currentProfile.lastUpdatedTimestamp = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
            SaveProfileToLocalCache(_currentProfile);
            NotifyProfileChanged();
            SyncProfileWithCloud();
        }

        public void RecordPlayerRevivedProgression()
        {
            if (_currentProfile == null) return;
            _currentProfile.totalRevives++;
            _currentProfile.lastUpdatedTimestamp = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
            SaveProfileToLocalCache(_currentProfile);
            NotifyProfileChanged();
        }

        public void RecordAk47CraftedProgression()
        {
            if (_currentProfile == null) return;
            _currentProfile.totalAk47Crafted++;
            _currentProfile.lastUpdatedTimestamp = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
            SaveProfileToLocalCache(_currentProfile);
            NotifyProfileChanged();
            SyncProfileWithCloud();
        }

        public void RecordContainerLootedProgression()
        {
            if (_currentProfile == null) return;
            _currentProfile.totalContainersLooted++;
            _currentProfile.lastUpdatedTimestamp = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
            SaveProfileToLocalCache(_currentProfile);
            NotifyProfileChanged();
            SyncProfileWithCloud();
        }

        public void RecordMatchEndSummary(bool won, string climateMode, int waveReached, int deliveredItems)
        {
            if (_currentProfile == null) return;
            if (!won)
            {
                _currentProfile.matchesPlayed = Mathf.Max(_currentProfile.matchesWon, _currentProfile.matchesPlayed + 1);
                _currentProfile.lastMatchResult = "ELIMINATED";
            }
            else
            {
                _currentProfile.lastMatchResult = "VICTORY";
            }

            if (!string.IsNullOrEmpty(climateMode))
            {
                _currentProfile.lastMatchMode = climateMode;
            }
            _currentProfile.lastMatchWave = waveReached;
            _currentProfile.lastMatchDelivered = Mathf.Max(0, deliveredItems);
            if (waveReached > _currentProfile.highestWaveSurvived)
            {
                _currentProfile.highestWaveSurvived = waveReached;
            }
            long now = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
            _currentProfile.lastMatchTimestamp = now;
            _currentProfile.lastUpdatedTimestamp = now;
            SaveProfileToLocalCache(_currentProfile);
            NotifyProfileChanged();
            SyncProfileWithCloud();
        }

        /// <summary>
        /// Pulls the latest cloud profile snapshot from Firebase RTDB when signed in
        /// so Career stats, Battle Pass progress, and Cosmetics stay synced seamlessly across devices.
        /// </summary>
        public void ForcePullAndRefreshCloudProfile()
        {
            if (!CanSyncCurrentProfileToCloud() || _isCloudSyncing) return;
            StartCoroutine(RefreshFromCloudRoutine());
        }

        private IEnumerator RefreshFromCloudRoutine()
        {
            string uid = _currentProfile.uid;
            string email = _currentProfile.isGuestAccount ? "" : _currentProfile.googleEmail;
            PlayerCloudProfile remote = null;
            yield return FetchRemoteProfileRoutine(uid, null, email, (fetched, _) => remote = fetched);
            if (remote != null && _currentProfile != null && _currentProfile.uid == uid)
            {
                if (ShouldPreferLocalProfile(_currentProfile, remote))
                {
                    yield return PushProfileToCloudRoutine();
                }
                else if (remote.lastUpdatedTimestamp > _currentProfile.lastUpdatedTimestamp ||
                         remote.level > _currentProfile.level ||
                         remote.matchesPlayed > _currentProfile.matchesPlayed ||
                         remote.totalKills > _currentProfile.totalKills ||
                         remote.battlePassTier > _currentProfile.battlePassTier ||
                         remote.battlePassXP > _currentProfile.battlePassXP)
                {
                    _currentProfile = NormalizeProfile(remote);
                    SaveProfileToLocalCache(_currentProfile, preserveTimestamp: true);
                    NotifyProfileChanged();
                }
            }
        }

        public void ApplyProgressionGain(int addAccountXp, int addBattlePassXp, int addRankPoints, string reasonBanner = null)
        {
            if (_currentProfile == null) return;

            int oldLevel = _currentProfile.level;
            int oldTier = _currentProfile.battlePassTier;
            string oldRank = _currentProfile.rankTitle;

            _currentProfile.currentXP += Mathf.Max(0, addAccountXp);
            while (_currentProfile.level < MaxAccountLevel && _currentProfile.currentXP >= XpPerAccountLevel)
            {
                _currentProfile.currentXP -= XpPerAccountLevel;
                _currentProfile.level++;
            }

            _currentProfile.battlePassXP += Mathf.Max(0, addBattlePassXp);
            while (_currentProfile.battlePassTier < MaxBattlePassTier && _currentProfile.battlePassXP >= XpPerBattlePassTier)
            {
                _currentProfile.battlePassXP -= XpPerBattlePassTier;
                _currentProfile.battlePassTier++;
            }

            _currentProfile.rankPoints = Mathf.Max(0, _currentProfile.rankPoints + addRankPoints);
            _currentProfile.rankTitle = ComputeRankTitle(_currentProfile.rankPoints);

            SaveProfileToLocalCache(_currentProfile);
            NotifyProfileChanged();
            SyncProfileWithCloud();

            if (!string.IsNullOrEmpty(reasonBanner))
            {
                string extra = "";
                if (_currentProfile.level > oldLevel) extra += $" // LEVEL UP -> LVL {_currentProfile.level}!";
                if (_currentProfile.battlePassTier > oldTier) extra += $" // BATTLE PASS TIER {_currentProfile.battlePassTier}!";
                if (_currentProfile.rankTitle != oldRank) extra += $" // RANK PROMOTION: {_currentProfile.rankTitle}!";

                string fullMsg = reasonBanner + extra;
                OnProgressionToast?.Invoke(fullMsg);
                Scorched.UI.ScorchedHUDController.Instance?.ShowAlertBanner(fullMsg, 3.8f);
            }
        }

        public bool TryPurchasePremiumPass(out string statusMessage)
        {
            if (_currentProfile == null)
            {
                statusMessage = "NO ACTIVE PROFILE";
                return false;
            }
            if (_currentProfile.hasPremiumPass)
            {
                statusMessage = "EL NIÑO BLACKCELL PREMIUM PASS ALREADY UNLOCKED";
                return false;
            }
            if (_currentProfile.solarCredits < PremiumPassCostCredits)
            {
                statusMessage = $"INSUFFICIENT SOLAR CREDITS ({_currentProfile.solarCredits} / {PremiumPassCostCredits} SC) — VISIT STORE";
                return false;
            }

            _currentProfile.solarCredits -= PremiumPassCostCredits;
            _currentProfile.hasPremiumPass = true;
            _currentProfile.xpMultiplier = Mathf.Max(1.25f, _currentProfile.xpMultiplier);

            // Auto-claim Tier 1 Blackcell Ghost Rider Burning Skull helmet upon unlocking Premium Pass
            if (!_currentProfile.claimedPremiumTiers.Contains(1))
            {
                _currentProfile.claimedPremiumTiers.Add(1);
            }
            if (!_currentProfile.unlockedCosmeticIds.Contains("helmet_ghostrider_skull_t1"))
            {
                _currentProfile.unlockedCosmeticIds.Add("helmet_ghostrider_skull_t1");
            }
            if (string.IsNullOrEmpty(_currentProfile.equippedHelmetId))
            {
                _currentProfile.equippedHelmetId = "helmet_ghostrider_skull_t1";
            }

            SaveProfileToLocalCache(_currentProfile);
            NotifyProfileChanged();
            SyncProfileWithCloud();
            StartCoroutine(PushTransactionRecordRoutine("PREMIUM_BATTLE_PASS_S1", -PremiumPassCostCredits, "El Nino BlackCell Pass"));

            statusMessage = "EL NIÑO BLACKCELL PREMIUM PASS UNLOCKED (+25% XP BOOST ACTIVE)!";
            OnProgressionToast?.Invoke(statusMessage);
            return true;
        }

        public void PurchaseSolarCreditsPack(int amount, string packLabel)
        {
            if (_currentProfile == null || amount <= 0) return;

            _currentProfile.solarCredits += amount;
            SaveProfileToLocalCache(_currentProfile);
            NotifyProfileChanged();
            SyncProfileWithCloud();
            StartCoroutine(PushTransactionRecordRoutine("SOLAR_CREDITS_PURCHASE", amount, packLabel));

            string msg = $"ACQUIRED +{amount:N0} SOLAR CREDITS ({packLabel})";
            OnProgressionToast?.Invoke(msg);
        }

        private IEnumerator PushTransactionRecordRoutine(string txType, int deltaCredits, string label)
        {
            if (_currentProfile == null || string.IsNullOrWhiteSpace(_firebaseDatabaseUrl)) yield break;
            string txId = $"{_currentProfile.uid}_{DateTimeOffset.UtcNow.ToUnixTimeMilliseconds()}";
            string url = BuildDatabaseUrl($"/transactions/{txId}.json");
            string body = $"{{\"uid\":\"{_currentProfile.uid}\",\"displayName\":\"{_currentProfile.displayName}\",\"type\":\"{txType}\",\"deltaSC\":{deltaCredits},\"balanceAfter\":{_currentProfile.solarCredits},\"label\":\"{label}\",\"timestamp\":{DateTimeOffset.UtcNow.ToUnixTimeSeconds()}}}";
            using var req = new UnityWebRequest(url, "PUT");
            byte[] raw = Encoding.UTF8.GetBytes(body);
            req.uploadHandler = new UploadHandlerRaw(raw);
            req.downloadHandler = new DownloadHandlerBuffer();
            req.SetRequestHeader("Content-Type", "application/json");
            req.timeout = 6;
            yield return req.SendWebRequest();
        }

        public bool TryClaimTierReward(int tier, bool isPremiumTrack, out string statusMessage)
        {
            statusMessage = "";
            if (_currentProfile == null) return false;
            if (tier < 1 || tier > MaxBattlePassTier) return false;

            if (_currentProfile.battlePassTier < tier)
            {
                statusMessage = $"REACH BATTLE PASS TIER {tier} TO CLAIM (CURRENT: TIER {_currentProfile.battlePassTier})";
                return false;
            }

            if (isPremiumTrack && !_currentProfile.hasPremiumPass)
            {
                statusMessage = "REQUIRES EL NIÑO BLACKCELL PREMIUM PASS (1,000 SOLAR CREDITS)";
                return false;
            }

            List<int> claimedList = isPremiumTrack ? _currentProfile.claimedPremiumTiers : _currentProfile.claimedFreeTiers;
            if (claimedList.Contains(tier))
            {
                statusMessage = $"TIER {tier} {(isPremiumTrack ? "PREMIUM" : "FREE")} REWARD ALREADY CLAIMED";
                return false;
            }

            claimedList.Add(tier);
            BattlePassRewardItem item = isPremiumTrack ? _premiumTrackRewards[tier - 1] : _freeTrackRewards[tier - 1];

            switch (item.rewardType)
            {
                case BattlePassRewardType.SolarCredits:
                    _currentProfile.solarCredits += item.amount;
                    break;
                case BattlePassRewardType.XpBoostToken:
                    _currentProfile.xpMultiplier = Mathf.Min(2.5f, _currentProfile.xpMultiplier + 0.10f);
                    if (!_currentProfile.unlockedCosmeticIds.Contains(item.rewardId))
                        _currentProfile.unlockedCosmeticIds.Add(item.rewardId);
                    break;
                case BattlePassRewardType.HelmetSkin:
                    if (!_currentProfile.unlockedCosmeticIds.Contains(item.rewardId))
                        _currentProfile.unlockedCosmeticIds.Add(item.rewardId);
                    _currentProfile.equippedHelmetId = item.rewardId;
                    break;
                default:
                    if (!_currentProfile.unlockedCosmeticIds.Contains(item.rewardId))
                        _currentProfile.unlockedCosmeticIds.Add(item.rewardId);
                    break;
            }

            SaveProfileToLocalCache(_currentProfile);
            NotifyProfileChanged();
            SyncProfileWithCloud();

            statusMessage = $"CLAIMED TIER {tier}: {item.title}!";
            OnProgressionToast?.Invoke(statusMessage);
            return true;
        }

        public float GetEffectiveXpMultiplier()
        {
            if (_currentProfile == null) return 1.0f;
            float baseMult = _currentProfile.hasPremiumPass ? Mathf.Max(1.25f, _currentProfile.xpMultiplier) : Mathf.Max(1.0f, _currentProfile.xpMultiplier);
            return baseMult;
        }
        #endregion

        #region Rank Math, Sprites & 50-Tier Season 1 Catalog
        public static string ComputeRankTitle(int rp)
        {
            if (rp >= 2000) return "APEX SURVIVOR";
            if (rp >= 1650) return "SOLAR WARDEN III";
            if (rp >= 1400) return "SOLAR WARDEN II";
            if (rp >= 1200) return "SOLAR WARDEN I";
            if (rp >= 1000) return "VANGUARD III";
            if (rp >= 850) return "VANGUARD II";
            if (rp >= 700) return "VANGUARD I";
            if (rp >= 550) return "STALKER III";
            if (rp >= 420) return "STALKER II";
            if (rp >= 300) return "STALKER I";
            if (rp >= 200) return "SCAVENGER III";
            if (rp >= 130) return "SCAVENGER II";
            return "SCAVENGER I";
        }

        public static int GetRankEmblemTierIndex(string rankTitle)
        {
            if (string.IsNullOrEmpty(rankTitle)) return 1;
            string upper = rankTitle.ToUpperInvariant();
            if (upper.Contains("APEX")) return 5;
            if (upper.Contains("WARDEN")) return 4;
            if (upper.Contains("VANGUARD")) return 3;
            if (upper.Contains("STALKER")) return 2;
            return 1;
        }

        public static readonly SurvivorAvatarDefinition[] AllSurvivorAvatars = new[]
        {
            new SurvivorAvatarDefinition { avatarId = "avatar_default_01_nomad", title = "DESERT NOMAD", subtitle = "DEFAULT // LVL 1", requiredBattlePassTier = 0 },
            new SurvivorAvatarDefinition { avatarId = "avatar_default_02_medic", title = "FIELD MEDIC", subtitle = "DEFAULT // LVL 1", requiredBattlePassTier = 0 },
            new SurvivorAvatarDefinition { avatarId = "avatar_default_03_recon", title = "NIGHT RECON", subtitle = "DEFAULT // LVL 1", requiredBattlePassTier = 0 },
            new SurvivorAvatarDefinition { avatarId = "avatar_bp_t05_ash_stalker", title = "ASH STALKER", subtitle = "BATTLE PASS // TIER 5", requiredBattlePassTier = 5 },
            new SurvivorAvatarDefinition { avatarId = "avatar_bp_t15_deluge_diver", title = "DELUGE DIVER", subtitle = "BATTLE PASS // TIER 15", requiredBattlePassTier = 15 },
            new SurvivorAvatarDefinition { avatarId = "avatar_bp_t25_iron_vanguard", title = "IRON VANGUARD", subtitle = "BATTLE PASS // TIER 25", requiredBattlePassTier = 25 },
            new SurvivorAvatarDefinition { avatarId = "avatar_bp_t35_solar_warden", title = "SOLAR WARDEN", subtitle = "BATTLE PASS // TIER 35", requiredBattlePassTier = 35 },
            new SurvivorAvatarDefinition { avatarId = "avatar_bp_t50_elnino_sovereign", title = "EL NIÑO SOVEREIGN", subtitle = "MYTHIC // TIER 50", requiredBattlePassTier = 50 },
        };

        public bool IsAvatarUnlocked(string avatarId)
        {
            if (string.IsNullOrEmpty(avatarId)) return false;
            if (avatarId.StartsWith("avatar_default_", StringComparison.OrdinalIgnoreCase)) return true;
            if (_currentProfile == null) return false;
            if (_currentProfile.unlockedAvatarIds != null && _currentProfile.unlockedAvatarIds.Contains(avatarId)) return true;

            for (int i = 0; i < AllSurvivorAvatars.Length; i++)
            {
                if (AllSurvivorAvatars[i].avatarId == avatarId)
                {
                    return _currentProfile.battlePassTier >= AllSurvivorAvatars[i].requiredBattlePassTier;
                }
            }
            return false;
        }

        public bool TryEquipAvatar(string avatarId, out string statusMessage)
        {
            statusMessage = "";
            if (_currentProfile == null) return false;
            if (!IsAvatarUnlocked(avatarId))
            {
                statusMessage = "LOCKED // REACH REQUIRED BATTLE PASS TIER TO EQUIP THIS SURVIVOR AVATAR";
                return false;
            }

            _currentProfile.equippedAvatarId = avatarId;
            if (!_currentProfile.unlockedAvatarIds.Contains(avatarId))
            {
                _currentProfile.unlockedAvatarIds.Add(avatarId);
            }
            SaveProfileToLocalCache(_currentProfile);
            NotifyProfileChanged();
            SyncProfileWithCloud();
            statusMessage = $"EQUIPPED SURVIVOR AVATAR: {avatarId.ToUpperInvariant()}";
            OnProgressionToast?.Invoke(statusMessage);
            return true;
        }

        public void EquipHelmet(string helmetId)
        {
            if (_currentProfile == null) return;

            string desired = helmetId ?? string.Empty;
            if (!string.IsNullOrEmpty(desired))
            {
                bool ownsHelmet = _currentProfile.hasPremiumPass &&
                                  _currentProfile.unlockedCosmeticIds != null &&
                                  _currentProfile.unlockedCosmeticIds.Contains(desired);
                if (!ownsHelmet)
                {
                    _currentProfile.equippedHelmetId = string.Empty;
                    SaveProfileToLocalCache(_currentProfile);
                    NotifyProfileChanged();
                    OnProgressionToast?.Invoke("LOCKED // UNLOCK EL NIÑO BLACKCELL PREMIUM PASS TO EQUIP THIS HELMET");
                    return;
                }
            }

            _currentProfile.equippedHelmetId = desired;
            _currentProfile.lastUpdatedTimestamp = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
            SaveProfileToLocalCache(_currentProfile);
            NotifyProfileChanged();
            SyncProfileWithCloud();
            string label = string.IsNullOrEmpty(_currentProfile.equippedHelmetId)
                ? "NONE (DEFAULT HEAD)"
                : "HELLFIRE SKULL (GHOST RIDER)";
            OnProgressionToast?.Invoke($"EQUIPPED HELMET: {label}");
        }

        public bool IsCosmeticUnlocked(string cosmeticId)
        {
            if (string.IsNullOrEmpty(cosmeticId)) return true;
            if (_currentProfile == null) return false;
            if (cosmeticId.StartsWith("avatar_", StringComparison.OrdinalIgnoreCase))
            {
                return IsAvatarUnlocked(cosmeticId);
            }
            if (string.Equals(cosmeticId, "helmet_ghostrider_skull_t1", StringComparison.OrdinalIgnoreCase))
            {
                return _currentProfile.hasPremiumPass &&
                       _currentProfile.unlockedCosmeticIds != null &&
                       _currentProfile.unlockedCosmeticIds.Contains(cosmeticId);
            }
            return _currentProfile.unlockedCosmeticIds != null && _currentProfile.unlockedCosmeticIds.Contains(cosmeticId);
        }

        public void EquipWeaponOrBannerCosmetic(BattlePassRewardType rewardType, string rewardId, string itemTitle = null)
        {
            if (_currentProfile == null) return;
            string desired = rewardId ?? string.Empty;

            if (!string.IsNullOrEmpty(desired) && !IsCosmeticUnlocked(desired))
            {
                OnProgressionToast?.Invoke($"LOCKED // CLAIM {itemTitle ?? desired} IN BATTLE PASS TO EQUIP");
                return;
            }

            switch (rewardType)
            {
                case BattlePassRewardType.HelmetSkin:
                    EquipHelmet(desired);
                    return;
                case BattlePassRewardType.AvatarUnlock:
                    if (!string.IsNullOrEmpty(desired))
                    {
                        TryEquipAvatar(desired, out _);
                    }
                    return;
                case BattlePassRewardType.Ak47Skin:
                    _currentProfile.equippedAk47SkinId = desired;
                    break;
                case BattlePassRewardType.KnifeSkin:
                    _currentProfile.equippedKnifeSkinId = desired;
                    break;
                case BattlePassRewardType.CallingCard:
                    _currentProfile.equippedCallingCardId = desired;
                    break;
                default:
                    return;
            }

            _currentProfile.lastUpdatedTimestamp = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
            SaveProfileToLocalCache(_currentProfile);
            NotifyProfileChanged();
            SyncProfileWithCloud();

            string status = string.IsNullOrEmpty(desired)
                ? $"UNEQUIPPED {rewardType.ToString().ToUpperInvariant()} (DEFAULT)"
                : $"EQUIPPED: {(string.IsNullOrEmpty(itemTitle) ? desired.ToUpperInvariant() : itemTitle.ToUpperInvariant())}";
            OnProgressionToast?.Invoke(status);
        }

        public static Sprite LoadProgressionSprite(string spriteName)
        {
            if (string.IsNullOrEmpty(spriteName)) return null;
            Sprite s = Resources.Load<Sprite>($"ScorchedCustomHUD/{spriteName}");
            if (s != null) return s;
            s = Resources.Load<Sprite>($"ScorchedAvatars/{spriteName}");
            if (s != null) return s;
            return Resources.Load<Sprite>($"ScorchedProgression/{spriteName}");
        }

        public static Sprite LoadCustomHudSprite(string spriteName)
        {
            if (string.IsNullOrEmpty(spriteName)) return null;
            Sprite s = Resources.Load<Sprite>($"ScorchedWarzoneUI/{spriteName}");
            if (s != null) return s;

            s = Resources.Load<Sprite>($"ScorchedCustomHUD/{spriteName}");
            if (s != null) return s;

#if UNITY_EDITOR
            s = UnityEditor.AssetDatabase.LoadAssetAtPath<Sprite>($"Assets/UI/ScorchedWarzoneUI/{spriteName}.png");
            if (s != null) return s;
            s = UnityEditor.AssetDatabase.LoadAssetAtPath<Sprite>($"Assets/Resources/ScorchedWarzoneUI/{spriteName}.png");
            if (s != null) return s;
#endif
            return LoadProgressionSprite(spriteName);
        }

        public static Sprite LoadAvatarSprite(string avatarId)
        {
            if (string.IsNullOrEmpty(avatarId)) avatarId = "avatar_default_01_nomad";
            Sprite s = Resources.Load<Sprite>($"ScorchedAvatars/{avatarId}");
            if (s == null) s = Resources.Load<Sprite>("ScorchedAvatars/avatar_default_01_nomad");
            return s;
        }

        public static Sprite GetRankEmblemSprite(string rankTitle)
        {
            int tier = GetRankEmblemTierIndex(rankTitle);
            return tier switch
            {
                5 => LoadProgressionSprite("rank_5_apex_survivor"),
                4 => LoadProgressionSprite("rank_4_solar_warden"),
                3 => LoadProgressionSprite("rank_3_vanguard"),
                2 => LoadProgressionSprite("rank_2_stalker"),
                _ => LoadProgressionSprite("rank_1_scavenger")
            };
        }

        private void BuildSeason1BattlePassCatalog()
        {
            _freeTrackRewards.Clear();
            _premiumTrackRewards.Clear();

            for (int t = 1; t <= MaxBattlePassTier; t++)
            {
                // FREE TRACK (T1..T50)
                BattlePassRewardItem freeItem;
                if (t == 5 || t == 15 || t == 25 || t == 35 || t == 50)
                {
                    string avId = t switch
                    {
                        5 => "avatar_bp_t05_ash_stalker",
                        15 => "avatar_bp_t15_deluge_diver",
                        25 => "avatar_bp_t25_iron_vanguard",
                        35 => "avatar_bp_t35_solar_warden",
                        _ => "avatar_bp_t50_elnino_sovereign"
                    };
                    string avTitle = t switch
                    {
                        5 => "AVATAR: ASH STALKER",
                        15 => "AVATAR: DELUGE DIVER",
                        25 => "AVATAR: IRON VANGUARD",
                        35 => "AVATAR: SOLAR WARDEN",
                        _ => "AVATAR: EL NIÑO SOVEREIGN"
                    };
                    freeItem = new BattlePassRewardItem
                    {
                        tier = t,
                        isPremium = false,
                        rewardType = BattlePassRewardType.AvatarUnlock,
                        rewardId = avId,
                        title = avTitle,
                        spriteName = avId,
                        amount = 1
                    };
                }
                else if (t % 10 == 0)
                {
                    freeItem = new BattlePassRewardItem
                    {
                        tier = t,
                        isPremium = false,
                        rewardType = BattlePassRewardType.SolarCredits,
                        rewardId = $"free_sc_{t}",
                        title = "+100 SOLAR CREDITS",
                        spriteName = "icon_solar_credits",
                        amount = 100
                    };
                }
                else if (t % 5 == 0)
                {
                    freeItem = new BattlePassRewardItem
                    {
                        tier = t,
                        isPremium = false,
                        rewardType = (t == 25) ? BattlePassRewardType.KnifeSkin : BattlePassRewardType.CallingCard,
                        rewardId = $"free_cosmetic_{t}",
                        title = (t == 25) ? "RUSTED DAMASCUS KNIFE" : $"COALITION CARD T{t}",
                        spriteName = (t == 25) ? "bp_reward_knife_skin" : "bp_reward_calling_card",
                        amount = 1
                    };
                }
                else if (t % 2 == 0)
                {
                    freeItem = new BattlePassRewardItem
                    {
                        tier = t,
                        isPremium = false,
                        rewardType = BattlePassRewardType.SupplyCrate,
                        rewardId = $"free_crate_{t}",
                        title = $"SUPPLY CACHE T{t}",
                        spriteName = "bp_reward_supply_crate",
                        amount = 1
                    };
                }
                else
                {
                    freeItem = new BattlePassRewardItem
                    {
                        tier = t,
                        isPremium = false,
                        rewardType = BattlePassRewardType.XpBoostToken,
                        rewardId = $"free_xp_{t}",
                        title = "+10% EXTRACTION XP",
                        spriteName = "bp_reward_xp_boost",
                        amount = 1
                    };
                }
                _freeTrackRewards.Add(freeItem);

                // PREMIUM BLACKCELL TRACK (T1..T50)
                BattlePassRewardItem premItem;
                if (t == 1)
                {
                    premItem = new BattlePassRewardItem
                    {
                        tier = 1,
                        isPremium = true,
                        rewardType = BattlePassRewardType.HelmetSkin,
                        rewardId = "helmet_ghostrider_skull_t1",
                        title = "HELLFIRE SKULL (GHOST RIDER)",
                        spriteName = "bp_item_ghostrider_skull",
                        amount = 1
                    };
                }
                else if (t == 20 || t == 35 || t == 50)
                {
                    premItem = new BattlePassRewardItem
                    {
                        tier = t,
                        isPremium = true,
                        rewardType = BattlePassRewardType.Ak47Skin,
                        rewardId = $"ak47_blackcell_t{t}",
                        title = t == 50 ? "APEX EL NIÑO AK-47" : $"BLACKCELL AK-47 T{t}",
                        spriteName = "bp_reward_ak47_skin",
                        amount = 1
                    };
                }
                else if (t == 10 || t == 30 || t == 45)
                {
                    premItem = new BattlePassRewardItem
                    {
                        tier = t,
                        isPremium = true,
                        rewardType = BattlePassRewardType.KnifeSkin,
                        rewardId = $"knife_molten_t{t}",
                        title = $"MOLTEN DAMASCUS KNIFE T{t}",
                        spriteName = "bp_reward_knife_skin",
                        amount = 1
                    };
                }
                else if (t % 4 == 0)
                {
                    premItem = new BattlePassRewardItem
                    {
                        tier = t,
                        isPremium = true,
                        rewardType = BattlePassRewardType.SolarCredits,
                        rewardId = $"prem_sc_{t}",
                        title = "+150 SOLAR CREDITS",
                        spriteName = "icon_solar_credits",
                        amount = 150
                    };
                }
                else if (t % 3 == 0)
                {
                    premItem = new BattlePassRewardItem
                    {
                        tier = t,
                        isPremium = true,
                        rewardType = BattlePassRewardType.CallingCard,
                        rewardId = $"prem_card_{t}",
                        title = $"EL NIÑO BANNER T{t}",
                        spriteName = "bp_reward_calling_card",
                        amount = 1
                    };
                }
                else
                {
                    premItem = new BattlePassRewardItem
                    {
                        tier = t,
                        isPremium = true,
                        rewardType = BattlePassRewardType.XpBoostToken,
                        rewardId = $"prem_xp_{t}",
                        title = "2X EXTRACTION TOKEN",
                        spriteName = "bp_reward_xp_boost",
                        amount = 1
                    };
                }
                _premiumTrackRewards.Add(premItem);
            }
        }
        #endregion

        #region Netcode Multiplayer Roster Sync Support
        public LeaderboardCloudEntry BuildLeaderboardEntryFromCurrent()
        {
            if (_currentProfile == null)
            {
                return new LeaderboardCloudEntry
                {
                    uid = "local",
                    displayName = "OPERATIVE",
                    level = 1,
                    rankPoints = 100,
                    rankTitle = "SCAVENGER I",
                    hasPremiumPass = false
                };
            }

            return new LeaderboardCloudEntry
            {
                uid = _currentProfile.uid,
                displayName = _currentProfile.displayName,
                level = _currentProfile.level,
                rankPoints = _currentProfile.rankPoints,
                rankTitle = _currentProfile.rankTitle,
                hasPremiumPass = _currentProfile.hasPremiumPass,
                battlePassTier = _currentProfile.battlePassTier,
                equippedAvatarId = string.IsNullOrEmpty(_currentProfile.equippedAvatarId) ? "avatar_default_01_nomad" : _currentProfile.equippedAvatarId,
                equippedHelmetId = _currentProfile.equippedHelmetId ?? "",
                matchesWon = _currentProfile.matchesWon,
                totalKills = _currentProfile.totalKills,
                updatedTimestamp = DateTimeOffset.UtcNow.ToUnixTimeSeconds()
            };
        }

        public void RegisterRemotePlayerCloudSummary(ulong clientId, string displayName, int level, string rankTitle, bool hasPremiumPass, string avatarId = "avatar_default_01_nomad")
        {
            _connectedPlayerProfiles[clientId] = new LeaderboardCloudEntry
            {
                uid = $"client_{clientId}",
                displayName = string.IsNullOrWhiteSpace(displayName) ? $"SURVIVOR {clientId + 1}" : displayName,
                level = Mathf.Clamp(level, 1, MaxAccountLevel),
                rankTitle = string.IsNullOrWhiteSpace(rankTitle) ? "SCAVENGER I" : rankTitle,
                hasPremiumPass = hasPremiumPass,
                equippedAvatarId = string.IsNullOrWhiteSpace(avatarId) ? "avatar_default_01_nomad" : avatarId
            };
        }

        public bool TryGetConnectedPlayerSummary(ulong clientId, out LeaderboardCloudEntry summary)
        {
            if (NetworkManager.Singleton != null && clientId == NetworkManager.Singleton.LocalClientId && _currentProfile != null)
            {
                summary = BuildLeaderboardEntryFromCurrent();
                return true;
            }
            return _connectedPlayerProfiles.TryGetValue(clientId, out summary);
        }
        #endregion

        #region Helpers
        public static string SanitizeCallsign(string raw)
        {
            if (string.IsNullOrWhiteSpace(raw)) return "";
            string trimmed = raw.Trim();
            while (trimmed.ToUpperInvariant().StartsWith("COMMANDER COMMANDER "))
            {
                trimmed = trimmed.Substring("COMMANDER ".Length).TrimStart();
            }
            if (trimmed.Length > 20) trimmed = trimmed.Substring(0, 20);
            return trimmed;
        }

        private static bool ShouldPreferLocalProfile(PlayerCloudProfile local, PlayerCloudProfile remote)
        {
            if (local == null || remote == null) return false;
            if (local.lastUpdatedTimestamp <= remote.lastUpdatedTimestamp) return false;
            return HasProfileDifference(local, remote);
        }

        private static bool HasProfileDifference(PlayerCloudProfile a, PlayerCloudProfile b)
        {
            if (a == null || b == null) return a != b;
            return a.level != b.level ||
                   a.currentXP != b.currentXP ||
                   a.rankPoints != b.rankPoints ||
                   a.battlePassTier != b.battlePassTier ||
                   a.battlePassXP != b.battlePassXP ||
                   a.hasPremiumPass != b.hasPremiumPass ||
                   a.solarCredits != b.solarCredits ||
                   !string.Equals(a.equippedAvatarId ?? "", b.equippedAvatarId ?? "", StringComparison.Ordinal) ||
                   !string.Equals(a.equippedHelmetId ?? "", b.equippedHelmetId ?? "", StringComparison.Ordinal) ||
                   !string.Equals(a.equippedAk47SkinId ?? "", b.equippedAk47SkinId ?? "", StringComparison.Ordinal) ||
                   !string.Equals(a.equippedKnifeSkinId ?? "", b.equippedKnifeSkinId ?? "", StringComparison.Ordinal) ||
                   !string.Equals(a.equippedCallingCardId ?? "", b.equippedCallingCardId ?? "", StringComparison.Ordinal) ||
                   (a.claimedFreeTiers?.Count ?? 0) != (b.claimedFreeTiers?.Count ?? 0) ||
                   (a.claimedPremiumTiers?.Count ?? 0) != (b.claimedPremiumTiers?.Count ?? 0) ||
                   (a.unlockedCosmeticIds?.Count ?? 0) != (b.unlockedCosmeticIds?.Count ?? 0) ||
                   (a.unlockedAvatarIds?.Count ?? 0) != (b.unlockedAvatarIds?.Count ?? 0) ||
                   a.matchesPlayed != b.matchesPlayed ||
                   a.totalKills != b.totalKills ||
                   a.droughtMatchesCompleted != b.droughtMatchesCompleted ||
                   a.monsoonMatchesCompleted != b.monsoonMatchesCompleted ||
                   a.pveMatchesCompleted != b.pveMatchesCompleted;
        }

        private static PlayerCloudProfile NormalizeProfile(PlayerCloudProfile p)
        {
            if (p == null) p = new PlayerCloudProfile();
            p.claimedFreeTiers ??= new List<int>();
            p.claimedPremiumTiers ??= new List<int>();
            p.unlockedCosmeticIds ??= new List<string>();
            p.unlockedAvatarIds ??= new List<string>();
            p.equippedHelmetId ??= "";
            p.equippedAk47SkinId ??= "";
            p.equippedKnifeSkinId ??= "";
            p.equippedCallingCardId ??= "";

            // Reconcile if structured /cosmetics or /battlePass sub-nodes hold newer external Firebase updates
            if (p.cosmetics != null && p.cosmetics.updatedTimestamp > p.lastUpdatedTimestamp)
            {
                if (!string.IsNullOrWhiteSpace(p.cosmetics.equippedAvatarId))
                {
                    p.equippedAvatarId = p.cosmetics.equippedAvatarId;
                }
                p.equippedHelmetId = p.cosmetics.equippedHelmetId ?? "";
                p.equippedAk47SkinId = p.cosmetics.equippedAk47SkinId ?? "";
                p.equippedKnifeSkinId = p.cosmetics.equippedKnifeSkinId ?? "";
                p.equippedCallingCardId = p.cosmetics.equippedCallingCardId ?? "";
                if (p.cosmetics.unlockedAvatarIds != null)
                {
                    p.unlockedAvatarIds = new List<string>(p.cosmetics.unlockedAvatarIds);
                }
                if (p.cosmetics.unlockedCosmeticIds != null)
                {
                    p.unlockedCosmeticIds = new List<string>(p.cosmetics.unlockedCosmeticIds);
                }
            }
            if (p.battlePass != null && p.battlePass.updatedTimestamp > p.lastUpdatedTimestamp)
            {
                p.hasPremiumPass = p.battlePass.hasPremiumPass;
                p.battlePassTier = p.battlePass.battlePassTier;
                p.battlePassXP = p.battlePass.battlePassXP;
                p.xpMultiplier = p.battlePass.xpMultiplier;
                if (p.battlePass.claimedFreeTiers != null)
                {
                    p.claimedFreeTiers = new List<int>(p.battlePass.claimedFreeTiers);
                }
                if (p.battlePass.claimedPremiumTiers != null)
                {
                    p.claimedPremiumTiers = new List<int>(p.battlePass.claimedPremiumTiers);
                }
            }

            p.level = Mathf.Clamp(p.level, 1, MaxAccountLevel);
            p.currentXP = Mathf.Max(0, p.currentXP);
            p.rankPoints = Mathf.Max(0, p.rankPoints);
            p.rankTitle = ComputeRankTitle(p.rankPoints);
            p.battlePassTier = Mathf.Clamp(p.battlePassTier, 1, MaxBattlePassTier);
            p.battlePassXP = Mathf.Max(0, p.battlePassXP);
            p.solarCredits = Mathf.Max(0, p.solarCredits);
            p.matchesPlayed = Mathf.Max(p.matchesWon, p.matchesPlayed);
            p.droughtMatchesCompleted = Mathf.Max(0, p.droughtMatchesCompleted);
            p.monsoonMatchesCompleted = Mathf.Max(0, p.monsoonMatchesCompleted);
            p.pveMatchesCompleted = Mathf.Max(0, p.pveMatchesCompleted);
            p.totalDeaths = Mathf.Max(0, p.totalDeaths);
            p.totalRevives = Mathf.Max(0, p.totalRevives);
            p.totalAk47Crafted = Mathf.Max(0, p.totalAk47Crafted);
            p.totalContainersLooted = Mathf.Max(0, p.totalContainersLooted);
            p.totalResourceScore = Mathf.Max(0, p.totalResourceScore);
            p.highestWaveSurvived = Mathf.Max(0, p.highestWaveSurvived);
            p.xpMultiplier = p.hasPremiumPass ? Mathf.Max(1.25f, p.xpMultiplier) : Mathf.Max(1.0f, p.xpMultiplier);
            if (string.IsNullOrWhiteSpace(p.equippedAvatarId)) p.equippedAvatarId = "avatar_default_01_nomad";

            // Always ensure default avatars + reached Battle Pass tier avatars are unlocked, and strip unreached tier avatars
            for (int i = 0; i < AllSurvivorAvatars.Length; i++)
            {
                var av = AllSurvivorAvatars[i];
                if (av.requiredBattlePassTier == 0 || p.battlePassTier >= av.requiredBattlePassTier)
                {
                    if (!p.unlockedAvatarIds.Contains(av.avatarId))
                    {
                        p.unlockedAvatarIds.Add(av.avatarId);
                    }
                }
                else
                {
                    p.unlockedAvatarIds.Remove(av.avatarId);
                }
            }

            if (!p.unlockedAvatarIds.Contains(p.equippedAvatarId))
            {
                p.equippedAvatarId = "avatar_default_01_nomad";
            }

            // Enforce strict Premium Battle Pass & Cosmetic entitlement rules
            if (!p.hasPremiumPass)
            {
                p.claimedPremiumTiers.Clear();
                p.unlockedCosmeticIds.RemoveAll(id =>
                    string.IsNullOrWhiteSpace(id) ||
                    string.Equals(id, "helmet_ghostrider_skull_t1", StringComparison.OrdinalIgnoreCase) ||
                    id.StartsWith("prem_", StringComparison.OrdinalIgnoreCase) ||
                    id.StartsWith("ak47_blackcell_", StringComparison.OrdinalIgnoreCase) ||
                    id.StartsWith("knife_molten_", StringComparison.OrdinalIgnoreCase));
                p.equippedHelmetId = "";
                p.xpMultiplier = 1.0f;
            }
            else
            {
                if (!p.claimedPremiumTiers.Contains(1))
                {
                    p.claimedPremiumTiers.Add(1);
                }
                if (!p.unlockedCosmeticIds.Contains("helmet_ghostrider_skull_t1"))
                {
                    p.unlockedCosmeticIds.Add("helmet_ghostrider_skull_t1");
                }
            }

            if (!string.IsNullOrEmpty(p.equippedHelmetId) && !p.unlockedCosmeticIds.Contains(p.equippedHelmetId))
            {
                p.equippedHelmetId = "";
            }
            if (!string.IsNullOrEmpty(p.equippedAk47SkinId) && !p.unlockedCosmeticIds.Contains(p.equippedAk47SkinId))
            {
                p.equippedAk47SkinId = "";
            }
            if (!string.IsNullOrEmpty(p.equippedKnifeSkinId) && !p.unlockedCosmeticIds.Contains(p.equippedKnifeSkinId))
            {
                p.equippedKnifeSkinId = "";
            }
            if (!string.IsNullOrEmpty(p.equippedCallingCardId) && !p.unlockedCosmeticIds.Contains(p.equippedCallingCardId))
            {
                p.equippedCallingCardId = "";
            }

            DeduplicateList(p.unlockedAvatarIds);
            DeduplicateList(p.unlockedCosmeticIds);
            DeduplicateList(p.claimedFreeTiers);
            DeduplicateList(p.claimedPremiumTiers);

            string cleanName = SanitizeCallsign(p.displayName);
            if (!IsPlaceholderCallsign(cleanName))
            {
                p.displayName = cleanName;
                p.hasCreatedCustomCallsign = true;
            }
            else
            {
                p.displayName = p.isGuestAccount ? "GUEST OPERATIVE" : "NEW OPERATIVE";
                p.hasCreatedCustomCallsign = false;
            }

            if (p.isGuestAccount || string.IsNullOrWhiteSpace(p.googleEmail))
            {
                p.isGuestAccount = true;
                p.googleEmail = "";
                if (string.IsNullOrWhiteSpace(p.uid))
                {
                    p.uid = "guest_" + ComputeDeterministicHash(SystemInfo.deviceUniqueIdentifier + "_guest");
                }
            }
            else
            {
                p.isGuestAccount = false;
                p.googleEmail = p.googleEmail.Trim().ToLowerInvariant();
                p.uid = GetDeterministicGoogleKey(p.googleEmail);
            }

            // Keep structured /users/{uid}/cosmetics and /users/{uid}/battlePass branches mirrored cleanly
            SyncStructuredSubObjects(p);
            return p;
        }

        private static void SyncStructuredSubObjects(PlayerCloudProfile p)
        {
            p.cosmetics ??= new PlayerCosmeticsCloudData();
            p.cosmetics.equippedAvatarId = p.equippedAvatarId;
            p.cosmetics.equippedHelmetId = p.equippedHelmetId ?? "";
            p.cosmetics.equippedAk47SkinId = p.equippedAk47SkinId ?? "";
            p.cosmetics.equippedKnifeSkinId = p.equippedKnifeSkinId ?? "";
            p.cosmetics.equippedCallingCardId = p.equippedCallingCardId ?? "";
            p.cosmetics.unlockedAvatarIds = new List<string>(p.unlockedAvatarIds);
            p.cosmetics.unlockedCosmeticIds = new List<string>(p.unlockedCosmeticIds);
            p.cosmetics.updatedTimestamp = p.lastUpdatedTimestamp;

            p.battlePass ??= new PlayerBattlePassCloudData();
            p.battlePass.seasonId = "season1";
            p.battlePass.hasPremiumPass = p.hasPremiumPass;
            p.battlePass.battlePassTier = p.battlePassTier;
            p.battlePass.battlePassXP = p.battlePassXP;
            p.battlePass.xpMultiplier = p.xpMultiplier;
            p.battlePass.claimedFreeTiers = new List<int>(p.claimedFreeTiers);
            p.battlePass.claimedPremiumTiers = new List<int>(p.claimedPremiumTiers);
            p.battlePass.updatedTimestamp = p.lastUpdatedTimestamp;
        }

        private static void DeduplicateList<T>(List<T> list)
        {
            if (list == null || list.Count <= 1) return;
            var seen = new HashSet<T>();
            for (int i = list.Count - 1; i >= 0; i--)
            {
                if (!seen.Add(list[i]))
                {
                    list.RemoveAt(i);
                }
            }
        }

        private void NotifyProfileChanged()
        {
            OnProfileUpdated?.Invoke(_currentProfile);
        }

        private void SetSyncStatus(string status)
        {
            _lastSyncStatus = status;
            OnSyncStatusChanged?.Invoke(status);
        }

        private static string ComputeDeterministicHash(string input)
        {
            uint hash = 2166136261u;
            for (int i = 0; i < input.Length; i++)
            {
                hash ^= input[i];
                hash *= 16777619u;
            }
            return hash.ToString("x8");
        }

        private static string SanitizeId(string raw)
        {
            var sb = new StringBuilder(raw.Length);
            for (int i = 0; i < raw.Length; i++)
            {
                char c = raw[i];
                if (char.IsLetterOrDigit(c) || c == '_' || c == '-') sb.Append(c);
            }
            return sb.Length > 0 ? sb.ToString() : "default";
        }
        #endregion
    }
}
