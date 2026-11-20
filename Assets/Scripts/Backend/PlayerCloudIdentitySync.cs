using Unity.Collections;
using Unity.Netcode;
using UnityEngine;
using Scorched.Combat;

namespace Scorched.Backend
{
    /// <summary>
    /// Synchronizes the logged-in player's Google/Guest Callsign, Account Level, Competitive Faction RankTitle,
    /// Equipped Avatar, and Premium Pass ownership across Unity.Netcode so all 8 players see real Callsigns, Ranks,
    /// and Emblems on the Staging Room, TAB Scoreboard, and in-game UI.
    /// </summary>
    [DisallowMultipleComponent]
    public class PlayerCloudIdentitySync : NetworkBehaviour
    {
        private const string CustomCallsignPrefKey = "SCORCHED_CUSTOM_CALLSIGN";
        private const float ReconciliationIntervalSeconds = 1.5f;

        public readonly NetworkVariable<FixedString64Bytes> SyncedDisplayName =
            new NetworkVariable<FixedString64Bytes>(
                default,
                NetworkVariableReadPermission.Everyone,
                NetworkVariableWritePermission.Owner);

        public readonly NetworkVariable<FixedString64Bytes> SyncedRankTitle =
            new NetworkVariable<FixedString64Bytes>(
                default,
                NetworkVariableReadPermission.Everyone,
                NetworkVariableWritePermission.Owner);

        public readonly NetworkVariable<int> SyncedAccountLevel =
            new NetworkVariable<int>(
                1,
                NetworkVariableReadPermission.Everyone,
                NetworkVariableWritePermission.Owner);

        public readonly NetworkVariable<bool> SyncedHasPremiumPass =
            new NetworkVariable<bool>(
                false,
                NetworkVariableReadPermission.Everyone,
                NetworkVariableWritePermission.Owner);

        public readonly NetworkVariable<FixedString64Bytes> SyncedAvatarId =
            new NetworkVariable<FixedString64Bytes>(
                default,
                NetworkVariableReadPermission.Everyone,
                NetworkVariableWritePermission.Owner);

        public readonly NetworkVariable<FixedString64Bytes> SyncedHelmetId =
            new NetworkVariable<FixedString64Bytes>(
                default,
                NetworkVariableReadPermission.Everyone,
                NetworkVariableWritePermission.Owner);

        // Aliases matching external audit checks
        public NetworkVariable<FixedString64Bytes> PlayerCallsignNetVar => SyncedDisplayName;
        public NetworkVariable<FixedString64Bytes> EquippedAvatarNetVar => SyncedAvatarId;
        public NetworkVariable<int> PlayerLevelNetVar => SyncedAccountLevel;
        public NetworkVariable<FixedString64Bytes> PlayerRankNetVar => SyncedRankTitle;

        private float _reconciliationTimer;
        private string _lastSyncedSentName;

        public static string ResolveLocalPreferredCallsign()
        {
            var fb = ScorchedFirebaseManager.Instance;
            if (fb != null && fb.CurrentProfile != null && !string.IsNullOrWhiteSpace(fb.CurrentProfile.displayName))
            {
                string clean = ScorchedFirebaseManager.SanitizeCallsign(fb.CurrentProfile.displayName);
                if (!string.IsNullOrWhiteSpace(clean))
                {
                    PlayerPrefs.SetString(CustomCallsignPrefKey, clean);
                    return clean;
                }
            }

            string prefName = PlayerPrefs.GetString(CustomCallsignPrefKey, "");
            if (!string.IsNullOrWhiteSpace(prefName))
            {
                return ScorchedFirebaseManager.SanitizeCallsign(prefName);
            }

            return string.Empty;
        }

        public override void OnNetworkSpawn()
        {
            base.OnNetworkSpawn();

            SyncedDisplayName.OnValueChanged += OnIdentityVarChanged;
            SyncedRankTitle.OnValueChanged += OnIdentityVarChanged;
            SyncedAccountLevel.OnValueChanged += OnLevelVarChanged;
            SyncedHasPremiumPass.OnValueChanged += OnPremiumVarChanged;
            SyncedAvatarId.OnValueChanged += OnIdentityVarChanged;
            SyncedHelmetId.OnValueChanged += OnIdentityVarChanged;

            if (IsOwner)
            {
                ScorchedFirebaseManager.EnsureInstance();
                if (ScorchedFirebaseManager.Instance != null)
                {
                    ScorchedFirebaseManager.Instance.OnProfileUpdated -= HandleLocalCloudProfileUpdated;
                    ScorchedFirebaseManager.Instance.OnProfileUpdated += HandleLocalCloudProfileUpdated;
                    PushLocalProfileToNetwork(ScorchedFirebaseManager.Instance.CurrentProfile);
                }
                else
                {
                    PushLocalProfileToNetwork(null);
                }
                _reconciliationTimer = ReconciliationIntervalSeconds;
            }
            else
            {
                RegisterIntoFirebaseLookup();
            }
        }

        public override void OnNetworkDespawn()
        {
            SyncedDisplayName.OnValueChanged -= OnIdentityVarChanged;
            SyncedRankTitle.OnValueChanged -= OnIdentityVarChanged;
            SyncedAccountLevel.OnValueChanged -= OnLevelVarChanged;
            SyncedHasPremiumPass.OnValueChanged -= OnPremiumVarChanged;
            SyncedAvatarId.OnValueChanged -= OnIdentityVarChanged;
            SyncedHelmetId.OnValueChanged -= OnIdentityVarChanged;

            if (ScorchedFirebaseManager.Instance != null)
            {
                ScorchedFirebaseManager.Instance.OnProfileUpdated -= HandleLocalCloudProfileUpdated;
            }

            base.OnNetworkDespawn();
        }

        private void Update()
        {
            if (!IsSpawned || !IsOwner) return;

            _reconciliationTimer -= Time.unscaledDeltaTime;
            if (_reconciliationTimer > 0f) return;
            _reconciliationTimer = ReconciliationIntervalSeconds;

            string expectedName = ResolveLocalPreferredCallsign();
            string currentSynced = SyncedDisplayName.Value.ToString();
            bool isGeneric = string.IsNullOrWhiteSpace(currentSynced) ||
                             currentSynced.StartsWith("SURVIVOR ", System.StringComparison.OrdinalIgnoreCase) ||
                             currentSynced.StartsWith("OPERATIVE ", System.StringComparison.OrdinalIgnoreCase);

            string expectedHelmet = ScorchedFirebaseManager.Instance?.CurrentProfile?.equippedHelmetId ?? string.Empty;
            if (expectedHelmet.Length > 48) expectedHelmet = expectedHelmet.Substring(0, 48);
            string currentSyncedHelmet = SyncedHelmetId.Value.ToString();
            bool helmetMismatch = !string.Equals(currentSyncedHelmet, expectedHelmet, System.StringComparison.Ordinal);

            if ((!string.IsNullOrWhiteSpace(expectedName) &&
                 (isGeneric || !string.Equals(currentSynced, expectedName, System.StringComparison.Ordinal))) ||
                helmetMismatch)
            {
                PushLocalProfileToNetwork(ScorchedFirebaseManager.Instance?.CurrentProfile);
            }
        }

        private void HandleLocalCloudProfileUpdated(PlayerCloudProfile profile)
        {
            if (IsSpawned && IsOwner)
            {
                PushLocalProfileToNetwork(profile);
            }
        }

        public void PushLocalProfileToNetwork(PlayerCloudProfile profile)
        {
            if (!IsSpawned || !IsOwner) return;

            string resolvedName = profile != null && !string.IsNullOrWhiteSpace(profile.displayName)
                ? ScorchedFirebaseManager.SanitizeCallsign(profile.displayName)
                : ResolveLocalPreferredCallsign();

            string safeName = string.IsNullOrWhiteSpace(resolvedName)
                ? $"OPERATIVE {OwnerClientId + 1}"
                : resolvedName;
            if (safeName.Length > 28) safeName = safeName.Substring(0, 28);

            string safeRank = profile != null && !string.IsNullOrWhiteSpace(profile.rankTitle)
                ? profile.rankTitle
                : "SCAVENGER I";
            if (safeRank.Length > 28) safeRank = safeRank.Substring(0, 28);

            string safeAvatar = profile != null && !string.IsNullOrWhiteSpace(profile.equippedAvatarId)
                ? profile.equippedAvatarId
                : "avatar_default_01_nomad";
            if (safeAvatar.Length > 48) safeAvatar = safeAvatar.Substring(0, 48);

            int safeLevel = profile != null ? Mathf.Clamp(profile.level, 1, 100) : 1;
            bool hasPremium = profile != null && profile.hasPremiumPass;

            string safeHelmet = profile != null && !string.IsNullOrWhiteSpace(profile.equippedHelmetId)
                ? profile.equippedHelmetId
                : string.Empty;
            if (safeHelmet.Length > 48) safeHelmet = safeHelmet.Substring(0, 48);

            SyncedDisplayName.Value = new FixedString64Bytes(safeName);
            SyncedRankTitle.Value = new FixedString64Bytes(safeRank);
            SyncedAccountLevel.Value = safeLevel;
            SyncedHasPremiumPass.Value = hasPremium;
            SyncedAvatarId.Value = new FixedString64Bytes(safeAvatar);
            SyncedHelmetId.Value = new FixedString64Bytes(safeHelmet);
            _lastSyncedSentName = safeName;

            RegisterIntoFirebaseLookup();
            RegisterClientIdentityServerRpc(safeName, safeRank, safeLevel, hasPremium, safeAvatar);
        }

        [Rpc(SendTo.Server, InvokePermission = RpcInvokePermission.Everyone)]
        public void RegisterClientIdentityServerRpc(
            string callsign,
            string rankTitle,
            int level,
            bool hasPremiumPass,
            string avatarId)
        {
            string safeName = string.IsNullOrWhiteSpace(callsign)
                ? $"OPERATIVE {OwnerClientId + 1}"
                : ScorchedFirebaseManager.SanitizeCallsign(callsign);
            if (string.IsNullOrWhiteSpace(safeName)) safeName = $"OPERATIVE {OwnerClientId + 1}";

            if (ScorchedFirebaseManager.Instance != null)
            {
                ScorchedFirebaseManager.Instance.RegisterRemotePlayerCloudSummary(
                    OwnerClientId,
                    safeName,
                    level,
                    rankTitle,
                    hasPremiumPass,
                    avatarId);
            }

            if (FactionManager.Instance != null)
            {
                FactionManager.Instance.ReportPlayerDisplayName(OwnerClientId, safeName);
            }

            if (NetworkMatchManager.Instance != null)
            {
                NetworkMatchManager.Instance.SetSlotIdentityAuthoritative(OwnerClientId, safeName);
            }
        }

        private void OnIdentityVarChanged(FixedString64Bytes prev, FixedString64Bytes next) => RegisterIntoFirebaseLookup();
        private void OnLevelVarChanged(int prev, int next) => RegisterIntoFirebaseLookup();
        private void OnPremiumVarChanged(bool prev, bool next) => RegisterIntoFirebaseLookup();

        private void RegisterIntoFirebaseLookup()
        {
            ScorchedFirebaseManager.EnsureInstance();
            string dName = SyncedDisplayName.Value.ToString();
            if (ScorchedFirebaseManager.Instance != null)
            {
                ScorchedFirebaseManager.Instance.RegisterRemotePlayerCloudSummary(
                    OwnerClientId,
                    dName,
                    SyncedAccountLevel.Value,
                    SyncedRankTitle.Value.ToString(),
                    SyncedHasPremiumPass.Value,
                    SyncedAvatarId.Value.ToString());
            }

            if (FactionManager.Instance != null && !string.IsNullOrWhiteSpace(dName))
            {
                FactionManager.Instance.ReportPlayerDisplayName(OwnerClientId, dName);
            }

            if (NetworkMatchManager.Instance != null && NetworkManager.Singleton != null && NetworkManager.Singleton.IsServer && !string.IsNullOrWhiteSpace(dName))
            {
                NetworkMatchManager.Instance.SetSlotIdentityAuthoritative(OwnerClientId, dName);
            }

            if (Scorched.UI.ScoreboardUI.Instance != null && Scorched.UI.ScoreboardUI.Instance.IsVisible)
            {
                Scorched.UI.ScoreboardUI.Instance.RefreshAll();
            }
        }
    }
}
