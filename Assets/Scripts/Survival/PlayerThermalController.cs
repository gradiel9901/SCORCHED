using System;
using Unity.Netcode;
using UnityEngine;
using UnityEngine.SceneManagement;
using Scorched.Player;

namespace Scorched.Survival
{
    /// <summary>
    /// Per-player Shade Safe-Zone Detection, Hydration drain/halt, HeatExposure accumulation/cooling,
    /// stamina regen penalty, heatstroke vignette intensity, and sunburn damage through PlayerHealthController.
    /// </summary>
    [DisallowMultipleComponent]
    [RequireComponent(typeof(PlayerHealthController))]
    public class PlayerThermalController : NetworkBehaviour
    {
        private const float ShadeCheckIntervalSeconds = 0.1f;
        private const float _standardSolarFallbackMultiplier = 1.0f;

        [Header("Survival Vitals (0 - 100)")]
        [SerializeField] private float _maxHydration = 100f;
        [SerializeField] private float _maxHeatExposure = 100f;

        [Header("Thermal Drain & Recovery Rates (/sec)")]
        [SerializeField] private float _heatGainBaseRate = 2.5f;
        [SerializeField] private float _heatCoolShadeRate = 24.0f;
        [SerializeField] private float _hydrationDrainBaseRate = 1.2f;
        [SerializeField] private float _hydrationSprintPenaltyRate = 0.8f;

        [Header("Overheat / Dehydration Penalties")]
        [SerializeField] private float _overheatHeatThreshold = 80f;
        [SerializeField] private float _dehydratedThreshold = 20f;
        [SerializeField] private float _staminaRegenPenalty = 0.40f;
        [SerializeField] private float _heatBurnDamagePerSecond = 3.5f;

        public readonly NetworkVariable<float> NetworkHydration = new NetworkVariable<float>(
            100f,
            NetworkVariableReadPermission.Everyone,
            NetworkVariableWritePermission.Server);

        public readonly NetworkVariable<float> NetworkHeatExposure = new NetworkVariable<float>(
            0f,
            NetworkVariableReadPermission.Everyone,
            NetworkVariableWritePermission.Server);

        /// <summary>Single authoritative exposure NetVar alias (used uniformly by Drought Heat & Monsoon Hypothermia).</summary>
        public NetworkVariable<float> NetExposure => NetworkHeatExposure;

        public readonly NetworkVariable<bool> NetworkIsInShade = new NetworkVariable<bool>(
            false,
            NetworkVariableReadPermission.Everyone,
            NetworkVariableWritePermission.Server);

        private PlayerHealthController _healthController;
        private PlayerMovement _playerMovement;
        private ShadeZoneBuilding _currentShadeZone;

        private float _localHydration = 100f;
        private float _localHeatExposure = 0f;
        private bool _localIsInShade = false;
        private float _shadeCheckTimer = 0f;
        private float _networkSyncTimer = 0f;
        private float _burnDamageAccumulator = 0f;
        private bool _wasDead = false;

        public float Hydration => IsPreMatchOrLobbyFrozen()
            ? _maxHydration
            : (IsSpawned ? (IsServer ? _localHydration : NetworkHydration.Value) : _localHydration);
        public float MaxHydration => _maxHydration;
        public float HeatExposure => IsPreMatchOrLobbyFrozen()
            ? 0f
            : (IsSpawned ? (IsServer ? _localHeatExposure : NetworkHeatExposure.Value) : _localHeatExposure);
        public float MaxHeatExposure => _maxHeatExposure;

        public ShadeZoneBuilding CurrentShadeZone => (_currentShadeZone != null && !_currentShadeZone.IsDestroyed) ? _currentShadeZone : null;
        public bool IsAliveForShade => _healthController == null || !_healthController.IsDead;

        /// <summary>
        /// True when standing inside an intact building that is currently targeted by Heatwave/Flooding.
        /// Compromised structures provide ZERO thermal/storm protection (forcing evacuation).
        /// </summary>
        public bool IsShelterCompromised =>
            _currentShadeZone != null &&
            !_currentShadeZone.IsDestroyed &&
            _currentShadeZone.IsTargetedByHeatwave &&
            HeatwaveHazardManager.Instance != null &&
            (HeatwaveHazardManager.Instance.IsHeatwaveSurgeActive || HeatwaveHazardManager.Instance.IsPermanentHeatwave);

        // Owner evaluates ShadeZoneBuilding containment every 0.1s + trigger callbacks; Server validates authoritatively.
        public bool IsInShade => (IsSpawned && !IsServer && !IsOwner)
            ? NetworkIsInShade.Value
            : (_localIsInShade && (_currentShadeZone == null || _currentShadeZone.ProvidesSafeShelter));

        public bool IsOverheatingOrDehydrated => HeatExposure >= _overheatHeatThreshold || Hydration <= _dehydratedThreshold;

        public float StaminaRegenMultiplier => IsOverheatingOrDehydrated ? Mathf.Clamp01(1f - _staminaRegenPenalty) : 1f;

        public float HeatstrokeSeverity01
        {
            get
            {
                if (!IsOverheatingOrDehydrated) return 0f;
                float heatFactor = Mathf.Clamp01(Mathf.InverseLerp(_overheatHeatThreshold, _maxHeatExposure, HeatExposure));
                float waterFactor = Mathf.Clamp01(Mathf.InverseLerp(_dehydratedThreshold, 0f, Hydration));
                return Mathf.Clamp01(Mathf.Max(0.25f, Mathf.Max(heatFactor, waterFactor)));
            }
        }

        private void Awake()
        {
            _healthController = GetComponent<PlayerHealthController>();
            _playerMovement = GetComponent<PlayerMovement>();
            _localHydration = _maxHydration;
            _localHeatExposure = 0f;
            _localIsInShade = false;
        }

        public override void OnNetworkSpawn()
        {
            base.OnNetworkSpawn();
            if (IsServer)
            {
                _localHydration = _maxHydration;
                _localHeatExposure = 0f;
                NetworkHydration.Value = _localHydration;
                NetworkHeatExposure.Value = _localHeatExposure;
                CheckShadeStatus();
                NetworkIsInShade.Value = _localIsInShade;
            }
            else
            {
                _localHydration = NetworkHydration.Value;
                _localHeatExposure = NetworkHeatExposure.Value;
                _localIsInShade = NetworkIsInShade.Value;
            }
        }

        private void Start()
        {
            CheckShadeStatus();
        }

        private static bool IsPreMatchOrLobbyFrozen()
        {
            if (string.Equals(SceneManager.GetActiveScene().name, "MainMenu", StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }

            if (Scorched.UI.MainMenuUIManager.IsMainMenuOpen)
            {
                return true;
            }

            var matchMgr = Scorched.Combat.NetworkMatchManager.Instance;
            if (matchMgr != null && matchMgr.IsPreMatchFrozen)
            {
                return true;
            }

            if (ScorchedMatchModifierManager.IsRevealFreezeActive ||
                Scorched.Inventory.ScorchedInputGates.IsModifierRevealFrozen)
            {
                return true;
            }

            var factionMgr = Scorched.Combat.FactionManager.Instance;
            if (factionMgr != null && factionMgr.IsMatchEnded)
            {
                return true;
            }

            return false;
        }

        private void Update()
        {
            if (IsPreMatchOrLobbyFrozen())
            {
                if (_currentShadeZone != null)
                {
                    _currentShadeZone.UnregisterOccupantId(GetEffectiveClientId());
                    _currentShadeZone = null;
                    _localIsInShade = false;
                }

                _localHydration = _maxHydration;
                _localHeatExposure = 0f;
                _burnDamageAccumulator = 0f;

                if (IsSpawned && IsServer)
                {
                    if (Mathf.Abs(NetworkHydration.Value - _localHydration) > 0.01f) NetworkHydration.Value = _localHydration;
                    if (Mathf.Abs(NetworkHeatExposure.Value - _localHeatExposure) > 0.01f) NetworkHeatExposure.Value = _localHeatExposure;
                    if (NetworkIsInShade.Value) NetworkIsInShade.Value = false;
                }
                return;
            }

            bool isDead = _healthController != null && _healthController.IsDead;

            // Detect respawn transition to cleanly reset survival vitals
            if (_wasDead && !isDead)
            {
                ResetThermalVitals();
            }
            _wasDead = isDead;

            if (isDead)
            {
                if (_currentShadeZone != null)
                {
                    _currentShadeZone.UnregisterOccupantId(GetEffectiveClientId());
                    _currentShadeZone = null;
                    _localIsInShade = false;
                }
                return;
            }

            // Clients mirror authoritative NetVars directly so HUD & fullscreen shaders always stay 100% synced
            if (IsSpawned && !IsServer)
            {
                _localHydration = NetworkHydration.Value;
                _localHeatExposure = NetworkHeatExposure.Value;
            }

            // 1. Safe-zone bounds evaluation every 0.1s (runs on Server & Local Owner)
            if (!IsSpawned || IsServer || IsOwner)
            {
                _shadeCheckTimer += Time.deltaTime;
                if (_shadeCheckTimer >= ShadeCheckIntervalSeconds)
                {
                    _shadeCheckTimer = 0f;
                    CheckShadeStatus();
                }
            }

            // 2. Authoritative simulation (Server in multiplayer, or local when offline/unspawned)
            if (!IsSpawned || IsServer)
            {
                SimulateThermalTick(Time.deltaTime);
            }
        }

        /// <summary>
        /// Dedicated Building Safe-Zone Detection:
        /// Evaluates registered ShadeZoneBuilding trigger volumes under _ShadeCanopies_And_Cover.
        /// Destroyed shades (CurrentDurability &lt;= 0) no longer protect the player.
        /// </summary>
        public bool CheckShadeStatus()
        {
            RefreshShadeContainment();
            return _localIsInShade;
        }

        public ShadeZoneBuilding RefreshShadeContainment()
        {
            ShadeZoneBuilding matched = null;

            if (IsAliveForShade)
            {
                Vector3 probePos = transform.position + Vector3.up * 0.9f;
                var allShades = ShadeZoneBuilding.AllShades;
                for (int i = 0; i < allShades.Count; i++)
                {
                    ShadeZoneBuilding shade = allShades[i];
                    if (shade == null || shade.IsDestroyed)
                    {
                        continue;
                    }

                    if (shade.ContainsWorldPoint(probePos) &&
                        (shade.VerifyOverheadCover(probePos) || shade.VerifyOverheadCover(probePos + Vector3.up * 0.65f)))
                    {
                        matched = shade;
                        break;
                    }
                }
            }

            ulong clientId = GetEffectiveClientId();
            if (_currentShadeZone != null && _currentShadeZone != matched)
            {
                _currentShadeZone.UnregisterOccupantId(clientId);
            }

            _currentShadeZone = matched;
            if (matched != null)
            {
                matched.RegisterOccupantId(clientId);
            }

            // Targeted / compromised shelters stop protecting occupants immediately
            _localIsInShade = matched != null && matched.ProvidesSafeShelter;

            if (IsSpawned && IsServer && NetworkIsInShade.Value != _localIsInShade)
            {
                NetworkIsInShade.Value = _localIsInShade;
            }

            return _currentShadeZone;
        }

        internal void NotifyEnteredShadeZone(ShadeZoneBuilding zone)
        {
            if (zone == null || zone.IsDestroyed || !IsAliveForShade) return;

            Vector3 probePos = transform.position + Vector3.up * 0.9f;
            if (!zone.VerifyOverheadCover(probePos))
            {
                // Trigger entered on outdoor perimeter without solid overhead ceiling/roof - ignore
                return;
            }

            ulong clientId = GetEffectiveClientId();
            if (_currentShadeZone != null && _currentShadeZone != zone)
            {
                _currentShadeZone.UnregisterOccupantId(clientId);
            }

            _currentShadeZone = zone;
            zone.RegisterOccupantId(clientId);
            _localIsInShade = zone.ProvidesSafeShelter;
            if (IsSpawned && IsServer && NetworkIsInShade.Value != _localIsInShade)
            {
                NetworkIsInShade.Value = _localIsInShade;
            }
        }

        internal void NotifyExitedShadeZone(ShadeZoneBuilding zone)
        {
            if (_currentShadeZone == zone)
            {
                RefreshShadeContainment();
            }
        }

        public ulong GetEffectiveClientId()
        {
            return (NetworkObject != null && NetworkObject.IsSpawned) ? NetworkObject.OwnerClientId : 0UL;
        }

        [Rpc(SendTo.Server, InvokePermission = RpcInvokePermission.Everyone)]
        public void ConsumeWaterServerRpc(float amount = 35f)
        {
            RestoreHydrationAuthoritative(amount);
        }

        public void RestoreHydrationAuthoritative(float amount)
        {
            if (IsSpawned && !IsServer)
            {
                ConsumeWaterServerRpc(amount);
                return;
            }
            if (amount <= 0f) return;

            _localHydration = Mathf.Min(_maxHydration, _localHydration + amount);
            _localHeatExposure = Mathf.Max(0f, _localHeatExposure - amount * 0.5f);
            if (IsSpawned && IsServer)
            {
                NetworkHydration.Value = _localHydration;
                NetworkHeatExposure.Value = _localHeatExposure;
            }
        }

        private void SimulateMonsoonThermalTick(float dt, HeatwaveHazardManager hazard, bool inGraceWindow, bool isSprinting)
        {
            if (ScorchedMatchModifierManager.IsRevealFreezeActive ||
                Scorched.Inventory.ScorchedInputGates.IsModifierRevealFrozen)
            {
                _localHydration = _maxHydration;
                _localHeatExposure = 0f;
                _burnDamageAccumulator = 0f;
                return;
            }

            float submersion = MonsoonDelugeController.GetLocalSubmersionDepth(transform.position.y);
            bool deepSubmerged = submersion >= 1.65f;
            bool isFloodEvent = hazard.IsHeatwaveSurgeActive || hazard.IsPermanentHeatwave;

            if (inGraceWindow)
            {
                _localHeatExposure = 0f;
                _burnDamageAccumulator = 0f;
                return;
            }

            if (deepSubmerged)
            {
                // Head/chest submerged in deep floodwater: rapid hypothermia + drowning damage
                _localHeatExposure = Mathf.Min(_maxHeatExposure, _localHeatExposure + 25.0f * dt);
                _burnDamageAccumulator += 12.0f * dt;
                if (_burnDamageAccumulator >= 0.5f)
                {
                    float dmg = _burnDamageAccumulator;
                    _burnDamageAccumulator = 0f;
                    _healthController?.ApplyEnvironmentalDamage(dmg);
                }
                return;
            }

            bool frozenNomadsActive = ScorchedMatchModifierManager.IsModifierActive(MatchModifierId.FrozenNomads);

            if (_localIsInShade)
            {
                // Countdown phase and PVE No-Flood Mode: shelter blocks storm & warms survivor (-15/s) so exposure recovers to 0%.
                // Non-PVE Monsoon Flood Event / Endless: shelter halts hypothermia gain (0/s) without draining it.
                if (!isFloodEvent || HeatwaveHazardManager.IsPveNoFloodMode)
                {
                    float warmRate = frozenNomadsActive ? 25.0f : 15.0f;
                    _localHeatExposure = Mathf.Max(0f, _localHeatExposure - warmRate * dt);
                }
                _burnDamageAccumulator = 0f;
                return;
            }

            // Outdoors in storm rain / rising storm surge
            float hypoGainRate = isFloodEvent ? 14.0f : 5.0f;
            if (frozenNomadsActive)
            {
                // FROZEN NOMADS modifier: Players gain increased Hypothermia resistance (+50% resistance / 0.5x hypothermia gain)
                hypoGainRate *= 0.50f;
            }
            float baseHydrationDrain = isFloodEvent ? 4.0f : 1.5f;

            _localHeatExposure = Mathf.Min(_maxHeatExposure, _localHeatExposure + hypoGainRate * dt);
            float waterDrain = baseHydrationDrain + (isSprinting ? _hydrationSprintPenaltyRate : 0f);
            _localHydration = Mathf.Max(0f, _localHydration - waterDrain * dt);

            // Damage triggers strictly ONLY when Hypothermia reaches >= 99.5% outside Grace Window!
            if (_localHeatExposure >= 99.5f)
            {
                _burnDamageAccumulator += _heatBurnDamagePerSecond * dt;
                if (_burnDamageAccumulator >= 0.5f)
                {
                    float dmg = _burnDamageAccumulator;
                    _burnDamageAccumulator = 0f;
                    _healthController?.ApplyEnvironmentalDamage(dmg);
                }
            }
            else
            {
                _burnDamageAccumulator = 0f;
            }
        }

        private void SimulateThermalTick(float dt)
        {
            if (dt <= 0f) return;

            if (ScorchedMatchModifierManager.IsRevealFreezeActive ||
                Scorched.Inventory.ScorchedInputGates.IsModifierRevealFrozen)
            {
                _localHydration = _maxHydration;
                _localHeatExposure = 0f;
                _burnDamageAccumulator = 0f;
                return;
            }

            HeatwaveHazardManager hazard = HeatwaveHazardManager.Instance;
            bool inGraceWindow = hazard != null
                ? hazard.IsGraceWindowActive
                : (NetworkManager.Singleton != null && NetworkManager.Singleton.IsListening);
            float solarMultiplier = hazard != null ? hazard.CurrentSolarMultiplier : _standardSolarFallbackMultiplier;
            bool isSprinting = _playerMovement != null && _playerMovement.IsSprinting;

            // Destroyed buildings immediately lose shade protection; targeted shelters lose protection immediately while occupied
            if (_currentShadeZone != null && _currentShadeZone.IsDestroyed)
            {
                _currentShadeZone = null;
                _localIsInShade = false;
            }
            else if (_currentShadeZone != null && !_currentShadeZone.ProvidesSafeShelter)
            {
                _localIsInShade = false;
            }

            if (hazard != null && hazard.IsMonsoonMode)
            {
                SimulateMonsoonThermalTick(dt, hazard, inGraceWindow, isSprinting);
            }
            else if (inGraceWindow)
            {
                // Initial 60s Grace Window: ZERO exposure / ZERO environmental HP damage
                _localHeatExposure = 0f;
                _burnDamageAccumulator = 0f;
            }
            else if (_localIsInShade)
            {
                // Intact Shade Safe-Zone: rapid cooling, zero dehydration drain
                _localHeatExposure = Mathf.Max(0f, _localHeatExposure - _heatCoolShadeRate * dt);
                _burnDamageAccumulator = 0f;
            }
            else
            {
                // Exposed to Sun (outside or inside destroyed building): heat rises and water drains
                _localHeatExposure = Mathf.Min(_maxHeatExposure, _localHeatExposure + (_heatGainBaseRate * solarMultiplier) * dt);

                float waterDrain = (_hydrationDrainBaseRate * solarMultiplier) + (isSprinting ? _hydrationSprintPenaltyRate : 0f);
                _localHydration = Mathf.Max(0f, _localHydration - waterDrain * dt);

                // Severe heatstroke damage applies STRICTLY at >= 99.5% exposure (never while exposure < 100%)
                if (_localHeatExposure >= 99.5f)
                {
                    _burnDamageAccumulator += _heatBurnDamagePerSecond * dt;
                    if (_burnDamageAccumulator >= 0.5f)
                    {
                        float dmg = _burnDamageAccumulator;
                        _burnDamageAccumulator = 0f;
                        _healthController?.ApplyEnvironmentalDamage(dmg);
                    }
                }
                else
                {
                    _burnDamageAccumulator = 0f;
                }
            }

            // Replicate authoritative Hydration & Exposure across BOTH Drought and Monsoon!
            if (IsSpawned && IsServer)
            {
                _networkSyncTimer += dt;
                if (_networkSyncTimer >= 0.05f)
                {
                    _networkSyncTimer = 0f;
                    if (Mathf.Abs(NetworkHydration.Value - _localHydration) > 0.01f)
                    {
                        NetworkHydration.Value = _localHydration;
                    }
                    if (Mathf.Abs(NetworkHeatExposure.Value - _localHeatExposure) > 0.01f)
                    {
                        NetworkHeatExposure.Value = _localHeatExposure;
                    }
                }
            }
        }

        public void ResetThermalVitals()
        {
            _localHydration = _maxHydration;
            _localHeatExposure = 0f;
            _burnDamageAccumulator = 0f;
            RefreshShadeContainment();

            if (IsSpawned && IsServer)
            {
                NetworkHydration.Value = _localHydration;
                NetworkHeatExposure.Value = _localHeatExposure;
                NetworkIsInShade.Value = _localIsInShade;
            }
        }

        /// <summary>
        /// Called authoritatively when a Downed player revives (self-revive or teammate revive).
        /// Drops lethal 100% thermal exposure down below the damage threshold and immediately refreshes
        /// shelter containment so entering or reviving in an intact shelter recovers hypothermia/heatstroke cleanly.
        /// </summary>
        public void HandleRevivedAuthoritative()
        {
            if (IsSpawned && !IsServer) return;

            if (_localHeatExposure >= 80f)
            {
                _localHeatExposure = 75f;
            }
            _burnDamageAccumulator = 0f;
            RefreshShadeContainment();

            if (IsSpawned && IsServer)
            {
                NetworkHeatExposure.Value = _localHeatExposure;
                NetworkIsInShade.Value = _localIsInShade;
            }
        }
    }
}

