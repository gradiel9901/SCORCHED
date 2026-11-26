using System.Collections.Generic;
using UnityEngine;
using UnityEngine.SceneManagement;
using Scorched.Combat;
using Scorched.Inventory;
using Scorched.Player;
using Scorched.Survival;

namespace Scorched.Audio
{
    /// <summary>
    /// Persistent global audio & climate ambient manager for SCORCHED.
    /// Automatically maintains serialized + Resources/AssetDatabase clip bindings
    /// across MainMenu (Build Index 0) and Level 0 - Test Environment (Build Index 1).
    /// </summary>
    [DisallowMultipleComponent]
    public class ScorchedAudioManager : MonoBehaviour
    {
        public static ScorchedAudioManager Instance { get; private set; }

        public const string AudioCatalogResourcePath = "Audio/ScorchedAudioCatalog";

        [Header("Build-Safe Audio Catalog")]
        [SerializeField] private ScorchedAudioCatalogSO _catalog;

        [Header("Movement - Solar Drought (Dry Cracked Earth & Gravel)")]
        [SerializeField] private AudioClip[] _droughtWalkSteps = new AudioClip[4];
        [SerializeField] private AudioClip[] _droughtRunSteps = new AudioClip[4];
        [SerializeField] private AudioClip[] _droughtCrouchRunSteps = new AudioClip[4];
        [SerializeField] private AudioClip[] _droughtEnemySteps = new AudioClip[4];

        [Header("Movement - Solar Drought (Dry Concrete & Dry Metal)")]
        [SerializeField] private AudioClip[] _droughtConcreteWalkSteps = new AudioClip[4];
        [SerializeField] private AudioClip[] _droughtConcreteRunSteps = new AudioClip[4];
        [SerializeField] private AudioClip[] _droughtConcreteCrouchRunSteps = new AudioClip[4];
        [SerializeField] private AudioClip[] _droughtMetalWalkSteps = new AudioClip[4];
        [SerializeField] private AudioClip[] _droughtMetalRunSteps = new AudioClip[4];
        [SerializeField] private AudioClip[] _droughtMetalCrouchRunSteps = new AudioClip[4];

        [Header("Movement - Monsoon Deluge (Wet Mud Above Floodwater)")]
        [SerializeField] private AudioClip[] _monsoonMudWalkSteps = new AudioClip[4];
        [SerializeField] private AudioClip[] _monsoonMudRunSteps = new AudioClip[4];
        [SerializeField] private AudioClip[] _monsoonMudCrouchRunSteps = new AudioClip[4];
        [SerializeField] private AudioClip[] _monsoonMudEnemySteps = new AudioClip[4];

        [Header("Movement - Monsoon Deluge (Wet Concrete & Wet Metal)")]
        [SerializeField] private AudioClip[] _monsoonConcreteWalkSteps = new AudioClip[4];
        [SerializeField] private AudioClip[] _monsoonConcreteRunSteps = new AudioClip[4];
        [SerializeField] private AudioClip[] _monsoonConcreteCrouchRunSteps = new AudioClip[4];
        [SerializeField] private AudioClip[] _monsoonMetalWalkSteps = new AudioClip[4];
        [SerializeField] private AudioClip[] _monsoonMetalRunSteps = new AudioClip[4];
        [SerializeField] private AudioClip[] _monsoonMetalCrouchRunSteps = new AudioClip[4];

        [Header("Movement - Monsoon Floodwater Wading (Submerged)")]
        [SerializeField] private AudioClip[] _floodWadeWalkSteps = new AudioClip[4];
        [SerializeField] private AudioClip[] _floodChurnRunSteps = new AudioClip[4];
        [SerializeField] private AudioClip[] _floodSloshCrouchSteps = new AudioClip[4];
        [SerializeField] private AudioClip[] _floodSplashEnemySteps = new AudioClip[4];

        [Header("Movement - Stance & Jumping")]
        [SerializeField] private AudioClip _stanceStandToCrouch;
        [SerializeField] private AudioClip _jumpLaunch;
        [SerializeField] private AudioClip _jumpLandDry;
        [SerializeField] private AudioClip _jumpLandWetSplash;

        [Header("Extraction Pads, Loot Containers & Item Delivery")]
        [SerializeField] private AudioClip _extractionBeaconHumLoop;
        [SerializeField] private AudioClip _extractionTerminalOpen;
        [SerializeField] private AudioClip _extractionDeliverItem;
        [SerializeField] private AudioClip _extractionPadCooldownLock;
        [SerializeField] private AudioClip _lootBoxOpen;
        [SerializeField] private AudioClip _lootTrashcanOpen;
        [SerializeField] private AudioClip _lootTrashcanClose;
        [SerializeField] private AudioClip _lootSupplyOpen;
        [SerializeField] private AudioClip _lootSupplyClose;

        [Header("Equipment & Weapon Switch Clips")]
        [SerializeField] private AudioClip _switchFood;
        [SerializeField] private AudioClip _switchWater;
        [SerializeField] private AudioClip _switchBandage;
        [SerializeField] private AudioClip _switchGunAK47;
        [SerializeField] private AudioClip _switchKnife;
        [SerializeField] private AudioClip _drinkWater;
        [SerializeField] private AudioClip _playerEat;
        [SerializeField] private AudioClip _playerBandage;
        [SerializeField] private AudioClip _itemPickup;

        [Header("Player Breathing (Idle & Running)")]
        [SerializeField] private AudioClip _breathIdleLoop;
        [SerializeField] private AudioClip _breathRunLoop;

        [Header("Combat, Gunfire, Reload, Critical, Self-Revive, Death & Crafting Clips")]
        [SerializeField] private AudioClip[] _ak47FireShots = new AudioClip[4];
        [SerializeField] private AudioClip _ak47Reload;
        [SerializeField] private AudioClip _bulletHitSelf;
        [SerializeField] private AudioClip _bulletHitEnemy;
        [SerializeField] private AudioClip _beingStabbed;
        [SerializeField] private AudioClip _criticalDownEnter;
        [SerializeField] private AudioClip _criticalDownHeartbeatLoop;
        [SerializeField] private AudioClip _selfReviveInject;
        [SerializeField] private AudioClip _selfReviveComplete;
        [SerializeField] private AudioClip _playerDeath;
        [SerializeField] private AudioClip[] _playerDeaths = new AudioClip[4];
        [SerializeField] private AudioClip _itemCrafting;

        [Header("Dual-Climate Stereo Ambient, Walkie-Talkie VO & Main Menu Music")]
        [SerializeField] private AudioClip _ambSolarDroughtLoop;
        [SerializeField] private AudioClip _ambMonsoonDelugeLoop;
        [SerializeField] private AudioClip _ambUnderFloodLoop;
        [SerializeField] private AudioClip _mainMenuBgMusic;
        [SerializeField] private AudioClip _voMatchStartIntro;
        [SerializeField] private AudioClip _voDroughtMale;
        [SerializeField] private AudioClip _voDroughtFemale;
        [SerializeField] private AudioClip _voMonsoonMale;
        [SerializeField] private AudioClip _voMonsoonFemale;
        [SerializeField] private AudioClip _voPveMale;
        [SerializeField] private AudioClip _voPveFemale;

        [Header("Main Menu & Modal UI SFX")]
        [SerializeField] private AudioClip _uiButtonHover;
        [SerializeField] private AudioClip _uiButtonClick;
        [SerializeField] private AudioClip _uiRoomCreation;
        [SerializeField] private AudioClip _uiPanelOpen;
        [SerializeField] private AudioClip _uiPanelClose;

        [Header("Ambient & Mixing Levels")]
        [SerializeField] private float _mainMenuBgVolume = 0.34f;
        [SerializeField] private float _droughtBaseVolume = 0.36f;
        [SerializeField] private float _droughtHeatwaveVolume = 0.48f;
        [SerializeField] private float _monsoonGraceVolume = 0.14f;
        [SerializeField] private float _monsoonCountdownVolume = 0.42f;
        [SerializeField] private float _monsoonFloodVolume = 0.78f;
        [SerializeField] private float _underFloodVolume = 0.85f;
        [SerializeField] private float _walkieTalkieVoVolume = 0.64f; // Calibrated slightly louder so VoiceoverMale_mixdown stays clearly intelligible over gunfire, steps & ambient
        [SerializeField] private float _indoorShelterDuckMultiplier = 0.65f; // 35% volume reduction inside intact shade buildings

        public const float DefaultSfxMixTrim = 0.72f;
        public const float DefaultAmbientMixTrim = 0.70f;
        public const float DefaultMusicMixTrim = 0.74f;
        public const float DefaultUiMixTrim = 0.78f;
        private const float VoActiveAmbientDuckMultiplier = 0.58f;
        private const float VoActiveSfxDuckMultiplier = 0.85f;

        private readonly Dictionary<string, AudioClip> _clipLookup =
            new Dictionary<string, AudioClip>(System.StringComparer.OrdinalIgnoreCase);

        private AudioSource _uiAudioSource;
        private AudioSource _sfx2DAudioSource;
        private AudioSource _droughtAmbientSource;
        private AudioSource _monsoonAmbientSource;
        private AudioSource _underFloodAmbientSource;
        private AudioSource _mainMenuBgSource;
        private AudioSource _walkieTalkieVoSource;
        private AudioReverbFilter _walkieTalkieReverbFilter;

        private NetworkMatchManager _subscribedMatchMgr;
        private bool _matchIntroVoPlayedThisMatch = false;
        private float _pendingMatchIntroVoDelay = -1f;
        private float _voEnclosureProbeTimer = 0f;
        private float _currentVoEnclosure01 = 0f;

        private PlayerThermalController _cachedLocalThermal;
        private float _lastHoverPlayTime = -10f;
        private float _lastClickPlayTime = -10f;
        private float _lastUiOpenCloseTime = -10f;
        private float _lastDrinkPlayTime = -10f;
        private float _lastEatPlayTime = -10f;
        private float _lastBandagePlayTime = -10f;
        private float _lastPickupPlayTime = -10f;
        private float _lastLootSfxTime = -10f;
        private float _lastReviveInjectTime = -10f;

        private float _musicVolumeScale = 0.85f;
        private float _ambientVolumeScale = 1.0f;
        private float _sfxVolumeScale = 1.0f;
        private float _uiVolumeScale = 1.0f;

        public float SfxVolumeScale => _sfxVolumeScale * DefaultSfxMixTrim * (IsMatchIntroVoPlaying ? VoActiveSfxDuckMultiplier : 1.0f);
        public float AmbientMixMultiplier => _ambientVolumeScale * DefaultAmbientMixTrim * (IsMatchIntroVoPlaying ? VoActiveAmbientDuckMultiplier : 1.0f);

        public void ApplyVolumeSettings(float music, float ambient, float sfx, float ui)
        {
            _musicVolumeScale = Mathf.Clamp01(music);
            _ambientVolumeScale = Mathf.Clamp01(ambient);
            _sfxVolumeScale = Mathf.Clamp01(sfx);
            _uiVolumeScale = Mathf.Clamp01(ui);
            if (_uiAudioSource != null) _uiAudioSource.volume = _uiVolumeScale * DefaultUiMixTrim;
            if (_sfx2DAudioSource != null) _sfx2DAudioSource.volume = SfxVolumeScale;
        }

        public AudioClip[] DroughtWalkSteps => _droughtWalkSteps;
        public AudioClip[] DroughtRunSteps => _droughtRunSteps;
        public AudioClip[] DroughtCrouchRunSteps => _droughtCrouchRunSteps;
        public AudioClip[] DroughtEnemySteps => _droughtEnemySteps;
        public AudioClip[] DroughtConcreteWalkSteps => _droughtConcreteWalkSteps;
        public AudioClip[] DroughtConcreteRunSteps => _droughtConcreteRunSteps;
        public AudioClip[] DroughtConcreteCrouchRunSteps => _droughtConcreteCrouchRunSteps;
        public AudioClip[] DroughtMetalWalkSteps => _droughtMetalWalkSteps;
        public AudioClip[] DroughtMetalRunSteps => _droughtMetalRunSteps;
        public AudioClip[] DroughtMetalCrouchRunSteps => _droughtMetalCrouchRunSteps;
        public AudioClip[] MonsoonMudWalkSteps => _monsoonMudWalkSteps;
        public AudioClip[] MonsoonMudRunSteps => _monsoonMudRunSteps;
        public AudioClip[] MonsoonMudCrouchRunSteps => _monsoonMudCrouchRunSteps;
        public AudioClip[] MonsoonMudEnemySteps => _monsoonMudEnemySteps;
        public AudioClip[] MonsoonConcreteWalkSteps => _monsoonConcreteWalkSteps;
        public AudioClip[] MonsoonConcreteRunSteps => _monsoonConcreteRunSteps;
        public AudioClip[] MonsoonConcreteCrouchRunSteps => _monsoonConcreteCrouchRunSteps;
        public AudioClip[] MonsoonMetalWalkSteps => _monsoonMetalWalkSteps;
        public AudioClip[] MonsoonMetalRunSteps => _monsoonMetalRunSteps;
        public AudioClip[] MonsoonMetalCrouchRunSteps => _monsoonMetalCrouchRunSteps;
        public AudioClip[] FloodWadeWalkSteps => _floodWadeWalkSteps;
        public AudioClip[] FloodChurnRunSteps => _floodChurnRunSteps;
        public AudioClip[] FloodSloshCrouchSteps => _floodSloshCrouchSteps;
        public AudioClip[] FloodSplashEnemySteps => _floodSplashEnemySteps;
        public AudioClip StanceStandToCrouchClip => _stanceStandToCrouch;
        public AudioClip JumpLaunchClip => _jumpLaunch;
        public AudioClip JumpLandDryClip => _jumpLandDry;
        public AudioClip JumpLandWetSplashClip => _jumpLandWetSplash;
        public AudioClip ExtractionBeaconHumLoopClip => _extractionBeaconHumLoop;
        public AudioClip ExtractionTerminalOpenClip => _extractionTerminalOpen;
        public AudioClip ExtractionDeliverItemClip => _extractionDeliverItem;
        public AudioClip ExtractionPadCooldownLockClip => _extractionPadCooldownLock;
        public AudioClip BreathIdleLoopClip => _breathIdleLoop;
        public AudioClip BreathRunLoopClip => _breathRunLoop;
        public AudioClip DrinkWaterClip => _drinkWater;
        public AudioClip ItemPickupClip => _itemPickup;
        public AudioClip[] Ak47FireShots => _ak47FireShots;
        public AudioClip Ak47ReloadClip => _ak47Reload;
        public AudioClip BulletHitSelfClip => _bulletHitSelf;
        public AudioClip BulletHitEnemyClip => _bulletHitEnemy;
        public AudioClip BeingStabbedClip => _beingStabbed;
        public AudioClip CriticalDownEnterClip => _criticalDownEnter;
        public AudioClip CriticalDownHeartbeatLoopClip => _criticalDownHeartbeatLoop;
        public AudioClip PlayerDeathClip => _playerDeath;
        public AudioClip[] PlayerDeaths => _playerDeaths;
        public AudioClip ItemCraftingClip => _itemCrafting;
        public AudioClip MainMenuBgMusicClip => _mainMenuBgMusic;
        public AudioClip VoMatchStartIntroClip => _voMatchStartIntro;
        public bool IsMatchIntroVoPlaying => _walkieTalkieVoSource != null && _walkieTalkieVoSource.isPlaying;
        public float CurrentVoEnclosure01 => _currentVoEnclosure01;
        public AudioReverbFilter WalkieTalkieReverbFilter => _walkieTalkieReverbFilter;
        public AudioSource WalkieTalkieVoSource => _walkieTalkieVoSource;

        public bool IsPlayingMonsoonAmbient =>
            _monsoonAmbientSource != null && _monsoonAmbientSource.isPlaying && _monsoonAmbientSource.volume > 0.02f;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void EnsureExistsAfterSceneLoad()
        {
            EnsureInstance();
        }

        public static ScorchedAudioManager EnsureInstance()
        {
            if (Instance != null) return Instance;

            var existing = FindAnyObjectByType<ScorchedAudioManager>();
            if (existing != null)
            {
                Instance = existing;
                return existing;
            }

            var go = new GameObject("ScorchedAudioManager");
            Instance = go.AddComponent<ScorchedAudioManager>();
            return Instance;
        }

        private void Awake()
        {
            if (Instance != null && Instance != this)
            {
                Destroy(gameObject);
                return;
            }

            Instance = this;
            DontDestroyOnLoad(gameObject);

            AutoBindAllClips();
            EnsureAudioSources();
        }

        private void OnEnable()
        {
            SceneManager.sceneLoaded += HandleSceneLoaded;
        }

        private void OnDisable()
        {
            SceneManager.sceneLoaded -= HandleSceneLoaded;
            UnsubscribeMatchManager();
        }

        private void OnDestroy()
        {
            UnsubscribeMatchManager();
            if (Instance == this) Instance = null;
        }

        private void HandleSceneLoaded(Scene scene, LoadSceneMode mode)
        {
            _cachedLocalThermal = null;
            EnsureUIAudioAutoBinder();

            ResetMatchStartWalkieTalkieState();
            if (!string.Equals(scene.name, "MainMenu", System.StringComparison.OrdinalIgnoreCase))
            {
                _pendingMatchIntroVoDelay = 0.55f;
            }
        }

        private void Start()
        {
            EnsureUIAudioAutoBinder();
            TrySubscribeMatchManager();
        }

        private void EnsureUIAudioAutoBinder()
        {
            if (GetComponent<ScorchedUIAudioAutoBinder>() == null &&
                FindAnyObjectByType<ScorchedUIAudioAutoBinder>() == null)
            {
                gameObject.AddComponent<ScorchedUIAudioAutoBinder>();
            }
        }

        private void Update()
        {
            TrySubscribeMatchManager();
            UpdateClimateAmbient();
            UpdateWalkieTalkieVO(Time.unscaledDeltaTime);
        }

        public void AutoBindAllClips()
        {
            if (_catalog == null)
            {
                _catalog = Resources.Load<ScorchedAudioCatalogSO>(AudioCatalogResourcePath);
            }

            if (_catalog != null)
            {
                BindArrayFromCatalog(_droughtWalkSteps, _catalog.droughtWalkSteps);
                BindArrayFromCatalog(_droughtRunSteps, _catalog.droughtRunSteps);
                BindArrayFromCatalog(_droughtCrouchRunSteps, _catalog.droughtCrouchRunSteps);
                BindArrayFromCatalog(_droughtEnemySteps, _catalog.droughtEnemySteps);

                BindArrayFromCatalog(_droughtConcreteWalkSteps, _catalog.droughtConcreteWalkSteps);
                BindArrayFromCatalog(_droughtConcreteRunSteps, _catalog.droughtConcreteRunSteps);
                BindArrayFromCatalog(_droughtConcreteCrouchRunSteps, _catalog.droughtConcreteCrouchRunSteps);
                BindArrayFromCatalog(_droughtMetalWalkSteps, _catalog.droughtMetalWalkSteps);
                BindArrayFromCatalog(_droughtMetalRunSteps, _catalog.droughtMetalRunSteps);
                BindArrayFromCatalog(_droughtMetalCrouchRunSteps, _catalog.droughtMetalCrouchRunSteps);

                BindArrayFromCatalog(_monsoonMudWalkSteps, _catalog.monsoonMudWalkSteps);
                BindArrayFromCatalog(_monsoonMudRunSteps, _catalog.monsoonMudRunSteps);
                BindArrayFromCatalog(_monsoonMudCrouchRunSteps, _catalog.monsoonMudCrouchRunSteps);
                BindArrayFromCatalog(_monsoonMudEnemySteps, _catalog.monsoonMudEnemySteps);

                BindArrayFromCatalog(_monsoonConcreteWalkSteps, _catalog.monsoonConcreteWalkSteps);
                BindArrayFromCatalog(_monsoonConcreteRunSteps, _catalog.monsoonConcreteRunSteps);
                BindArrayFromCatalog(_monsoonConcreteCrouchRunSteps, _catalog.monsoonConcreteCrouchRunSteps);
                BindArrayFromCatalog(_monsoonMetalWalkSteps, _catalog.monsoonMetalWalkSteps);
                BindArrayFromCatalog(_monsoonMetalRunSteps, _catalog.monsoonMetalRunSteps);
                BindArrayFromCatalog(_monsoonMetalCrouchRunSteps, _catalog.monsoonMetalCrouchRunSteps);

                BindArrayFromCatalog(_floodWadeWalkSteps, _catalog.floodWadeWalkSteps);
                BindArrayFromCatalog(_floodChurnRunSteps, _catalog.floodChurnRunSteps);
                BindArrayFromCatalog(_floodSloshCrouchSteps, _catalog.floodSloshCrouchSteps);
                BindArrayFromCatalog(_floodSplashEnemySteps, _catalog.floodSplashEnemySteps);

                if (_stanceStandToCrouch == null) _stanceStandToCrouch = _catalog.stanceStandToCrouch;
                if (_jumpLaunch == null) _jumpLaunch = _catalog.jumpLaunch;
                if (_jumpLandDry == null) _jumpLandDry = _catalog.jumpLandDry;
                if (_jumpLandWetSplash == null) _jumpLandWetSplash = _catalog.jumpLandWetSplash;
                if (_extractionBeaconHumLoop == null) _extractionBeaconHumLoop = _catalog.extractionBeaconHumLoop;
                if (_extractionTerminalOpen == null) _extractionTerminalOpen = _catalog.extractionTerminalOpen;
                if (_extractionDeliverItem == null) _extractionDeliverItem = _catalog.extractionDeliverItem;
                if (_extractionPadCooldownLock == null) _extractionPadCooldownLock = _catalog.extractionPadCooldownLock;
                if (_lootBoxOpen == null) _lootBoxOpen = _catalog.lootBoxOpen;
                if (_lootTrashcanOpen == null) _lootTrashcanOpen = _catalog.lootTrashcanOpen;
                if (_lootTrashcanClose == null) _lootTrashcanClose = _catalog.lootTrashcanClose;
                if (_lootSupplyOpen == null) _lootSupplyOpen = _catalog.lootSupplyOpen;
                if (_lootSupplyClose == null) _lootSupplyClose = _catalog.lootSupplyClose;
                if (_switchFood == null) _switchFood = _catalog.switchFood;
                if (_switchWater == null) _switchWater = _catalog.switchWater;
                if (_switchBandage == null) _switchBandage = _catalog.switchBandage;
                if (_switchGunAK47 == null) _switchGunAK47 = _catalog.switchGunAK47;
                if (_switchKnife == null) _switchKnife = _catalog.switchKnife;
                if (_drinkWater == null) _drinkWater = _catalog.drinkWater;
                if (_playerEat == null) _playerEat = _catalog.playerEat;
                if (_playerBandage == null) _playerBandage = _catalog.playerBandage;
                if (_itemPickup == null) _itemPickup = _catalog.itemPickup;
                if (_breathIdleLoop == null) _breathIdleLoop = _catalog.breathIdleLoop;
                if (_breathRunLoop == null) _breathRunLoop = _catalog.breathRunLoop;
                BindArrayFromCatalog(_ak47FireShots, _catalog.ak47FireShots);
                if (_ak47Reload == null) _ak47Reload = _catalog.ak47Reload;
                if (_bulletHitSelf == null) _bulletHitSelf = _catalog.bulletHitSelf;
                if (_bulletHitEnemy == null) _bulletHitEnemy = _catalog.bulletHitEnemy;
                if (_beingStabbed == null) _beingStabbed = _catalog.beingStabbed;
                if (_criticalDownEnter == null) _criticalDownEnter = _catalog.criticalDownEnter;
                if (_criticalDownHeartbeatLoop == null) _criticalDownHeartbeatLoop = _catalog.criticalDownHeartbeatLoop;
                if (_selfReviveInject == null) _selfReviveInject = _catalog.selfReviveInject;
                if (_selfReviveComplete == null) _selfReviveComplete = _catalog.selfReviveComplete;
                if (_playerDeath == null) _playerDeath = _catalog.playerDeath;
                BindArrayFromCatalog(_playerDeaths, _catalog.playerDeaths);
                if (_itemCrafting == null) _itemCrafting = _catalog.itemCrafting;
                if (_ambSolarDroughtLoop == null) _ambSolarDroughtLoop = _catalog.ambSolarDroughtLoop;
                if (_ambMonsoonDelugeLoop == null) _ambMonsoonDelugeLoop = _catalog.ambMonsoonDelugeLoop;
                if (_ambUnderFloodLoop == null) _ambUnderFloodLoop = _catalog.ambUnderFloodLoop;
                if (_mainMenuBgMusic == null) _mainMenuBgMusic = _catalog.mainMenuBgMusic;
                if (_voMatchStartIntro == null) _voMatchStartIntro = _catalog.voMatchStartIntro;
                if (_voDroughtMale == null) _voDroughtMale = _catalog.voDroughtMale;
                if (_voDroughtFemale == null) _voDroughtFemale = _catalog.voDroughtFemale;
                if (_voMonsoonMale == null) _voMonsoonMale = _catalog.voMonsoonMale;
                if (_voMonsoonFemale == null) _voMonsoonFemale = _catalog.voMonsoonFemale;
                if (_voPveMale == null) _voPveMale = _catalog.voPveMale;
                if (_voPveFemale == null) _voPveFemale = _catalog.voPveFemale;
                if (_uiButtonHover == null) _uiButtonHover = _catalog.uiButtonHover;
                if (_uiButtonClick == null) _uiButtonClick = _catalog.uiButtonClick;
                if (_uiRoomCreation == null) _uiRoomCreation = _catalog.uiRoomCreation;
                if (_uiPanelOpen == null) _uiPanelOpen = _catalog.uiPanelOpen;
                if (_uiPanelClose == null) _uiPanelClose = _catalog.uiPanelClose;
            }

            // Build-safe Resources/Audio/VO bindings (works in both Editor and Standalone builds)
            if (_voDroughtMale == null) _voDroughtMale = Resources.Load<AudioClip>("Audio/VO/Drought/Drought_Male");
            if (_voDroughtFemale == null) _voDroughtFemale = Resources.Load<AudioClip>("Audio/VO/Drought/FemaleVO_Drought");
            if (_voMonsoonMale == null) _voMonsoonMale = Resources.Load<AudioClip>("Audio/VO/Monsoon/MaleVO_Monsoon");
            if (_voMonsoonFemale == null) _voMonsoonFemale = Resources.Load<AudioClip>("Audio/VO/Monsoon/femaleVO_Monsoon");
            if (_voPveMale == null) _voPveMale = Resources.Load<AudioClip>("Audio/VO/PVE/PVE_Male");
            if (_voPveFemale == null) _voPveFemale = Resources.Load<AudioClip>("Audio/VO/PVE/PVE_Female");

#if UNITY_EDITOR
            for (int i = 0; i < 4; i++)
            {
                if (_droughtWalkSteps[i] == null) _droughtWalkSteps[i] = LoadEditorClip($"Movement/sfx_walk_drought_dry_0{i + 1}.wav");
                if (_droughtRunSteps[i] == null) _droughtRunSteps[i] = LoadEditorClip($"Movement/sfx_run_drought_dry_0{i + 1}.wav");
                if (_droughtCrouchRunSteps[i] == null) _droughtCrouchRunSteps[i] = LoadEditorClip($"Movement/sfx_crouch_run_drought_dry_0{i + 1}.wav");
                if (_droughtEnemySteps[i] == null) _droughtEnemySteps[i] = LoadEditorClip($"Movement/sfx_enemy_step_drought_dry_0{i + 1}.wav");

                if (_droughtConcreteWalkSteps[i] == null) _droughtConcreteWalkSteps[i] = LoadEditorClip($"Movement/sfx_walk_drought_concrete_0{i + 1}.wav");
                if (_droughtConcreteRunSteps[i] == null) _droughtConcreteRunSteps[i] = LoadEditorClip($"Movement/sfx_run_drought_concrete_0{i + 1}.wav");
                if (_droughtConcreteCrouchRunSteps[i] == null) _droughtConcreteCrouchRunSteps[i] = LoadEditorClip($"Movement/sfx_crouch_run_drought_concrete_0{i + 1}.wav");
                if (_droughtMetalWalkSteps[i] == null) _droughtMetalWalkSteps[i] = LoadEditorClip($"Movement/sfx_walk_drought_metal_0{i + 1}.wav");
                if (_droughtMetalRunSteps[i] == null) _droughtMetalRunSteps[i] = LoadEditorClip($"Movement/sfx_run_drought_metal_0{i + 1}.wav");
                if (_droughtMetalCrouchRunSteps[i] == null) _droughtMetalCrouchRunSteps[i] = LoadEditorClip($"Movement/sfx_crouch_run_drought_metal_0{i + 1}.wav");

                if (_monsoonMudWalkSteps[i] == null) _monsoonMudWalkSteps[i] = LoadEditorClip($"Movement/sfx_walk_monsoon_mud_0{i + 1}.wav");
                if (_monsoonMudRunSteps[i] == null) _monsoonMudRunSteps[i] = LoadEditorClip($"Movement/sfx_run_monsoon_mud_0{i + 1}.wav");
                if (_monsoonMudCrouchRunSteps[i] == null) _monsoonMudCrouchRunSteps[i] = LoadEditorClip($"Movement/sfx_crouch_run_monsoon_mud_0{i + 1}.wav");
                if (_monsoonMudEnemySteps[i] == null) _monsoonMudEnemySteps[i] = LoadEditorClip($"Movement/sfx_enemy_step_monsoon_mud_0{i + 1}.wav");

                if (_monsoonConcreteWalkSteps[i] == null) _monsoonConcreteWalkSteps[i] = LoadEditorClip($"Movement/sfx_walk_monsoon_concrete_0{i + 1}.wav");
                if (_monsoonConcreteRunSteps[i] == null) _monsoonConcreteRunSteps[i] = LoadEditorClip($"Movement/sfx_run_monsoon_concrete_0{i + 1}.wav");
                if (_monsoonConcreteCrouchRunSteps[i] == null) _monsoonConcreteCrouchRunSteps[i] = LoadEditorClip($"Movement/sfx_crouch_run_monsoon_concrete_0{i + 1}.wav");
                if (_monsoonMetalWalkSteps[i] == null) _monsoonMetalWalkSteps[i] = LoadEditorClip($"Movement/sfx_walk_monsoon_metal_0{i + 1}.wav");
                if (_monsoonMetalRunSteps[i] == null) _monsoonMetalRunSteps[i] = LoadEditorClip($"Movement/sfx_run_monsoon_metal_0{i + 1}.wav");
                if (_monsoonMetalCrouchRunSteps[i] == null) _monsoonMetalCrouchRunSteps[i] = LoadEditorClip($"Movement/sfx_crouch_run_monsoon_metal_0{i + 1}.wav");

                if (_floodWadeWalkSteps[i] == null) _floodWadeWalkSteps[i] = LoadEditorClip($"Movement/sfx_walk_flood_wade_0{i + 1}.wav");
                if (_floodChurnRunSteps[i] == null) _floodChurnRunSteps[i] = LoadEditorClip($"Movement/sfx_run_flood_churn_0{i + 1}.wav");
                if (_floodSloshCrouchSteps[i] == null) _floodSloshCrouchSteps[i] = LoadEditorClip($"Movement/sfx_crouch_flood_slosh_0{i + 1}.wav");
                if (_floodSplashEnemySteps[i] == null) _floodSplashEnemySteps[i] = LoadEditorClip($"Movement/sfx_enemy_step_flood_splash_0{i + 1}.wav");

                if (_ak47FireShots[i] == null) _ak47FireShots[i] = LoadEditorClip($"Combat/sfx_ak47_fire_0{i + 1}.wav");
                if (_playerDeaths[i] == null) _playerDeaths[i] = LoadEditorClip($"Combat/sfx_player_death_0{i + 1}.wav");
            }

            if (_stanceStandToCrouch == null) _stanceStandToCrouch = LoadEditorClip("Movement/sfx_stance_stand_to_crouch.wav");
            if (_jumpLaunch == null) _jumpLaunch = LoadEditorClip("Movement/sfx_jump_launch.wav");
            if (_jumpLandDry == null) _jumpLandDry = LoadEditorClip("Movement/sfx_jump_land_dry.wav");
            if (_jumpLandWetSplash == null) _jumpLandWetSplash = LoadEditorClip("Movement/sfx_jump_land_wet_splash.wav");
            if (_breathIdleLoop == null) _breathIdleLoop = LoadEditorClip("Movement/sfx_breath_idle_loop.wav");
            if (_breathRunLoop == null) _breathRunLoop = LoadEditorClip("Movement/sfx_breath_run_loop.wav");
            if (_extractionBeaconHumLoop == null) _extractionBeaconHumLoop = LoadEditorClip("Extraction/sfx_extraction_beacon_hum_loop.wav");
            if (_extractionTerminalOpen == null) _extractionTerminalOpen = LoadEditorClip("Extraction/sfx_extraction_terminal_open.wav");
            if (_extractionDeliverItem == null) _extractionDeliverItem = LoadEditorClip("Extraction/sfx_extraction_deliver_item.wav");
            if (_extractionPadCooldownLock == null) _extractionPadCooldownLock = LoadEditorClip("Extraction/sfx_extraction_pad_cooldown_lock.wav");
            if (_lootBoxOpen == null) _lootBoxOpen = LoadEditorClip("Loot/sfx_loot_box_open.wav");
            if (_lootTrashcanOpen == null) _lootTrashcanOpen = LoadEditorClip("Loot/sfx_loot_trashcan_open.wav");
            if (_lootTrashcanClose == null) _lootTrashcanClose = LoadEditorClip("Loot/sfx_loot_trashcan_close.wav");
            if (_lootSupplyOpen == null) _lootSupplyOpen = LoadEditorClip("Loot/sfx_loot_supply_open.wav");
            if (_lootSupplyClose == null) _lootSupplyClose = LoadEditorClip("Loot/sfx_loot_supply_close.wav");
            if (_switchFood == null) _switchFood = LoadEditorClip("Equipment/sfx_switch_food.wav");
            if (_switchWater == null) _switchWater = LoadEditorClip("Equipment/sfx_switch_water.wav");
            if (_switchBandage == null) _switchBandage = LoadEditorClip("Equipment/sfx_switch_bandage.wav");
            if (_switchGunAK47 == null) _switchGunAK47 = LoadEditorClip("Equipment/sfx_switch_gun_ak47.wav");
            if (_switchKnife == null) _switchKnife = LoadEditorClip("Equipment/sfx_switch_knife.wav");
            if (_drinkWater == null) _drinkWater = LoadEditorAsset("Assets/Audio/New SFX/DrinkSFX.mp3");
            if (_playerEat == null) _playerEat = LoadEditorClip("Equipment/sfx_player_eat.wav");
            if (_playerBandage == null) _playerBandage = LoadEditorClip("Equipment/sfx_player_bandage.wav");
            if (_itemPickup == null) _itemPickup = LoadEditorAsset("Assets/Audio/New SFX/Item_PickupSFX.mp3");
            if (_ak47Reload == null) _ak47Reload = LoadEditorClip("Combat/sfx_ak47_reload.wav");
            if (_bulletHitSelf == null) _bulletHitSelf = LoadEditorClip("Combat/sfx_bullet_hit_self.wav");
            if (_bulletHitEnemy == null) _bulletHitEnemy = LoadEditorClip("Combat/sfx_bullet_hit_enemy.wav");
            if (_beingStabbed == null) _beingStabbed = LoadEditorClip("Combat/sfx_being_stabbed.wav");
            if (_criticalDownEnter == null) _criticalDownEnter = LoadEditorClip("Combat/sfx_critical_down_enter.wav");
            if (_criticalDownHeartbeatLoop == null) _criticalDownHeartbeatLoop = LoadEditorClip("Combat/sfx_critical_down_heartbeat_loop.wav");
            if (_selfReviveInject == null) _selfReviveInject = LoadEditorClip("Combat/sfx_self_revive_inject.wav");
            if (_selfReviveComplete == null) _selfReviveComplete = LoadEditorClip("Combat/sfx_self_revive_complete.wav");
            if (_playerDeath == null) _playerDeath = LoadEditorClip("Combat/sfx_player_death.wav");
            if (_itemCrafting == null) _itemCrafting = LoadEditorClip("Combat/sfx_item_crafting.wav");
            if (_ambSolarDroughtLoop == null) _ambSolarDroughtLoop = LoadEditorClip("Ambient/amb_solar_drought_loop.wav");
            if (_ambMonsoonDelugeLoop == null) _ambMonsoonDelugeLoop = LoadEditorClip("Ambient/amb_monsoon_deluge_loop.wav");
            if (_ambUnderFloodLoop == null) _ambUnderFloodLoop = LoadEditorClip("Ambient/amb_under_flood_loop.wav");
            if (_mainMenuBgMusic == null) _mainMenuBgMusic = LoadEditorAsset("Assets/Audio/New SFX/MainMenu BG.mp3");
            if (_voMatchStartIntro == null) _voMatchStartIntro = LoadEditorAsset("Assets/Audio/VO/VoiceoverMale_mixdown.wav");
            if (_voDroughtMale == null) _voDroughtMale = LoadEditorAsset("Assets/Audio/VO/Drought/Drought_Male.wav");
            if (_voDroughtFemale == null) _voDroughtFemale = LoadEditorAsset("Assets/Audio/VO/Drought/FemaleVO_Drought.wav");
            if (_voMonsoonMale == null) _voMonsoonMale = LoadEditorAsset("Assets/Audio/VO/Monsoon/MaleVO_Monsoon.wav");
            if (_voMonsoonFemale == null) _voMonsoonFemale = LoadEditorAsset("Assets/Audio/VO/Monsoon/femaleVO_Monsoon.wav");
            if (_voPveMale == null) _voPveMale = LoadEditorAsset("Assets/Audio/VO/PVE/PVE_Male.wav");
            if (_voPveFemale == null) _voPveFemale = LoadEditorAsset("Assets/Audio/VO/PVE/PVE_Female.wav");
            if (_uiButtonHover == null) _uiButtonHover = LoadEditorClip("UI/sfx_ui_button_hover.wav");
            if (_uiButtonClick == null) _uiButtonClick = LoadEditorClip("UI/sfx_ui_button_click.wav");
            if (_uiRoomCreation == null) _uiRoomCreation = LoadEditorClip("UI/sfx_ui_room_creation.wav");
            if (_uiPanelOpen == null) _uiPanelOpen = LoadEditorClip("UI/sfx_ui_panel_open.wav");
            if (_uiPanelClose == null) _uiPanelClose = LoadEditorClip("UI/sfx_ui_panel_close.wav");
#endif

            RebuildClipDictionary();
        }

        private void RebuildClipDictionary()
        {
            _clipLookup.Clear();
            RegisterArray(_droughtWalkSteps, "sfx_walk_drought_dry");
            RegisterArray(_droughtRunSteps, "sfx_run_drought_dry");
            RegisterArray(_droughtCrouchRunSteps, "sfx_crouch_run_drought_dry");
            RegisterArray(_droughtEnemySteps, "sfx_enemy_step_drought_dry");

            RegisterArray(_droughtConcreteWalkSteps, "sfx_walk_drought_concrete");
            RegisterArray(_droughtConcreteRunSteps, "sfx_run_drought_concrete");
            RegisterArray(_droughtConcreteCrouchRunSteps, "sfx_crouch_run_drought_concrete");
            RegisterArray(_droughtMetalWalkSteps, "sfx_walk_drought_metal");
            RegisterArray(_droughtMetalRunSteps, "sfx_run_drought_metal");
            RegisterArray(_droughtMetalCrouchRunSteps, "sfx_crouch_run_drought_metal");

            RegisterArray(_monsoonMudWalkSteps, "sfx_walk_monsoon_mud");
            RegisterArray(_monsoonMudRunSteps, "sfx_run_monsoon_mud");
            RegisterArray(_monsoonMudCrouchRunSteps, "sfx_crouch_run_monsoon_mud");
            RegisterArray(_monsoonMudEnemySteps, "sfx_enemy_step_monsoon_mud");

            RegisterArray(_monsoonConcreteWalkSteps, "sfx_walk_monsoon_concrete");
            RegisterArray(_monsoonConcreteRunSteps, "sfx_run_monsoon_concrete");
            RegisterArray(_monsoonConcreteCrouchRunSteps, "sfx_crouch_run_monsoon_concrete");
            RegisterArray(_monsoonMetalWalkSteps, "sfx_walk_monsoon_metal");
            RegisterArray(_monsoonMetalRunSteps, "sfx_run_monsoon_metal");
            RegisterArray(_monsoonMetalCrouchRunSteps, "sfx_crouch_run_monsoon_metal");

            RegisterArray(_floodWadeWalkSteps, "sfx_walk_flood_wade");
            RegisterArray(_floodChurnRunSteps, "sfx_run_flood_churn");
            RegisterArray(_floodSloshCrouchSteps, "sfx_crouch_flood_slosh");
            RegisterArray(_floodSplashEnemySteps, "sfx_enemy_step_flood_splash");

            RegisterSingle("sfx_stance_stand_to_crouch", _stanceStandToCrouch);
            RegisterSingle("sfx_jump_launch", _jumpLaunch);
            RegisterSingle("sfx_jump_land_dry", _jumpLandDry);
            RegisterSingle("sfx_jump_land_wet_splash", _jumpLandWetSplash);
            RegisterSingle("sfx_breath_idle_loop", _breathIdleLoop);
            RegisterSingle("sfx_breath_run_loop", _breathRunLoop);
            RegisterSingle("sfx_extraction_beacon_hum_loop", _extractionBeaconHumLoop);
            RegisterSingle("sfx_extraction_terminal_open", _extractionTerminalOpen);
            RegisterSingle("sfx_extraction_deliver_item", _extractionDeliverItem);
            RegisterSingle("sfx_extraction_pad_cooldown_lock", _extractionPadCooldownLock);
            RegisterSingle("sfx_loot_box_open", _lootBoxOpen);
            RegisterSingle("sfx_loot_trashcan_open", _lootTrashcanOpen);
            RegisterSingle("sfx_loot_trashcan_close", _lootTrashcanClose);
            RegisterSingle("sfx_loot_supply_open", _lootSupplyOpen);
            RegisterSingle("sfx_loot_supply_close", _lootSupplyClose);
            RegisterSingle("sfx_switch_food", _switchFood);
            RegisterSingle("sfx_switch_water", _switchWater);
            RegisterSingle("sfx_switch_bandage", _switchBandage);
            RegisterSingle("sfx_switch_gun_ak47", _switchGunAK47);
            RegisterSingle("sfx_switch_knife", _switchKnife);
            RegisterSingle("sfx_drink_water", _drinkWater);
            RegisterSingle("sfx_player_eat", _playerEat);
            RegisterSingle("sfx_player_bandage", _playerBandage);
            RegisterSingle("sfx_item_pickup", _itemPickup);
            RegisterArray(_ak47FireShots, "sfx_ak47_fire");
            RegisterSingle("sfx_ak47_reload", _ak47Reload);
            RegisterSingle("sfx_bullet_hit_self", _bulletHitSelf);
            RegisterSingle("sfx_bullet_hit_enemy", _bulletHitEnemy);
            RegisterSingle("sfx_being_stabbed", _beingStabbed);
            RegisterSingle("sfx_critical_down_enter", _criticalDownEnter);
            RegisterSingle("sfx_critical_down_heartbeat_loop", _criticalDownHeartbeatLoop);
            RegisterSingle("sfx_self_revive_inject", _selfReviveInject);
            RegisterSingle("sfx_self_revive_complete", _selfReviveComplete);
            RegisterSingle("sfx_player_death", _playerDeath);
            RegisterArray(_playerDeaths, "sfx_player_death");
            RegisterSingle("sfx_item_crafting", _itemCrafting);
            RegisterSingle("amb_solar_drought_loop", _ambSolarDroughtLoop);
            RegisterSingle("amb_monsoon_deluge_loop", _ambMonsoonDelugeLoop);
            RegisterSingle("amb_under_flood_loop", _ambUnderFloodLoop);
            RegisterSingle("sfx_mainmenu_bg", _mainMenuBgMusic);
            RegisterSingle("vo_match_start_intro", _voMatchStartIntro);
            RegisterSingle("vo_drought_male", _voDroughtMale);
            RegisterSingle("vo_drought_female", _voDroughtFemale);
            RegisterSingle("vo_monsoon_male", _voMonsoonMale);
            RegisterSingle("vo_monsoon_female", _voMonsoonFemale);
            RegisterSingle("vo_pve_male", _voPveMale);
            RegisterSingle("vo_pve_female", _voPveFemale);
            RegisterSingle("sfx_ui_button_hover", _uiButtonHover);
            RegisterSingle("sfx_ui_button_click", _uiButtonClick);
            RegisterSingle("sfx_ui_room_creation", _uiRoomCreation);
            RegisterSingle("sfx_ui_panel_open", _uiPanelOpen);
            RegisterSingle("sfx_ui_panel_close", _uiPanelClose);
        }

        private void RegisterArray(AudioClip[] arr, string prefix)
        {
            if (arr == null) return;
            for (int i = 0; i < arr.Length; i++)
            {
                if (arr[i] != null) _clipLookup[$"{prefix}_0{i + 1}"] = arr[i];
            }
        }

        private void RegisterSingle(string key, AudioClip clip)
        {
            if (clip != null) _clipLookup[key] = clip;
        }

        private static void BindArrayFromCatalog(AudioClip[] dst, AudioClip[] src)
        {
            if (dst == null || src == null) return;
            int len = Mathf.Min(dst.Length, src.Length);
            for (int i = 0; i < len; i++)
            {
                if (dst[i] == null) dst[i] = src[i];
            }
        }

#if UNITY_EDITOR
        private static AudioClip LoadEditorClip(string relPath)
        {
            return UnityEditor.AssetDatabase.LoadAssetAtPath<AudioClip>($"Assets/Audio/SFX/{relPath}");
        }

        private static AudioClip LoadEditorAsset(string fullAssetPath)
        {
            return UnityEditor.AssetDatabase.LoadAssetAtPath<AudioClip>(fullAssetPath);
        }
#endif

        public AudioClip GetClip(string key)
        {
            if (string.IsNullOrEmpty(key)) return null;
            return _clipLookup.TryGetValue(key, out AudioClip c) ? c : null;
        }

        private void EnsureAudioSources()
        {
            if (_uiAudioSource == null)
            {
                _uiAudioSource = CreateChildAudioSource("UIAudioSource", false, 0f);
            }

            if (_sfx2DAudioSource == null)
            {
                _sfx2DAudioSource = CreateChildAudioSource("SFX2DAudioSource", false, 0f);
            }

            if (_droughtAmbientSource == null)
            {
                _droughtAmbientSource = CreateChildAudioSource("Ambient_SolarDrought", true, 0f);
                _droughtAmbientSource.clip = _ambSolarDroughtLoop;
            }

            if (_monsoonAmbientSource == null)
            {
                _monsoonAmbientSource = CreateChildAudioSource("Ambient_MonsoonDeluge", true, 0f);
                _monsoonAmbientSource.clip = _ambMonsoonDelugeLoop;
            }

            if (_underFloodAmbientSource == null)
            {
                _underFloodAmbientSource = CreateChildAudioSource("Ambient_UnderFlood", true, 0f);
                _underFloodAmbientSource.clip = _ambUnderFloodLoop;
            }

            if (_mainMenuBgSource == null)
            {
                _mainMenuBgSource = CreateChildAudioSource("MainMenuBgMusicSource", true, 0f);
                _mainMenuBgSource.clip = _mainMenuBgMusic;
            }

            if (_walkieTalkieVoSource == null)
            {
                _walkieTalkieVoSource = CreateChildAudioSource("WalkieTalkieVOSource", false, 0f);
                _walkieTalkieVoSource.bypassReverbZones = true;
                _walkieTalkieVoSource.clip = _voMatchStartIntro;

                _walkieTalkieReverbFilter = _walkieTalkieVoSource.GetComponent<AudioReverbFilter>();
                if (_walkieTalkieReverbFilter == null)
                {
                    _walkieTalkieReverbFilter = _walkieTalkieVoSource.gameObject.AddComponent<AudioReverbFilter>();
                }
                ScorchedProximityVoiceChat.ApplyConcreteRoomReverb(_walkieTalkieReverbFilter, 0f, disableWhenOutdoor: true, preserveDialogueClarity: true);
            }
        }

        private AudioSource CreateChildAudioSource(string childName, bool loop, float spatialBlend)
        {
            var existing = transform.Find(childName);
            GameObject go = existing != null ? existing.gameObject : new GameObject(childName);
            if (existing == null) go.transform.SetParent(transform, false);

            var src = go.GetComponent<AudioSource>();
            if (src == null) src = go.AddComponent<AudioSource>();
            src.playOnAwake = false;
            src.loop = loop;
            src.spatialBlend = spatialBlend;
            src.volume = loop ? 0f : 1f;
            return src;
        }

        /// <summary>
        /// Crossfades Solar Drought and Monsoon Deluge climate ambient loops cleanly based on
        /// HeatwaveHazardManager.ActiveWeatherMode, storm/flood phase, and indoor shelter status.
        /// </summary>
        public void UpdateClimateAmbient()
        {
            EnsureAudioSources();

            string sceneName = SceneManager.GetActiveScene().name;
            var matchMgr = Scorched.Combat.NetworkMatchManager.Instance;
            bool isPreMatchFrozen = matchMgr != null && matchMgr.IsPreMatchFrozen;
            bool isMainMenu = string.Equals(sceneName, "MainMenu", System.StringComparison.OrdinalIgnoreCase)
                || Scorched.UI.MainMenuUIManager.IsMainMenuOpen
                || isPreMatchFrozen;
            var hazard = HeatwaveHazardManager.Instance;

            float targetDroughtVol = 0f;
            float targetMonsoonVol = 0f;
            float targetUnderFloodVol = 0f;

            if (!isMainMenu && hazard != null)
            {
                WeatherAnomalyMode activeWeather = hazard.IsSpawned
                    ? (WeatherAnomalyMode)hazard.ActiveWeatherMode.Value
                    : hazard.CurrentActiveWeather;

                MatchPhase phase = hazard.CurrentMatchPhase;
                bool isSurgeActive = phase == MatchPhase.HeatwaveActive || hazard.IsPermanentHeatwave;
                bool isShelteredIndoors = IsLocalPlayerInsideIntactShade();
                float shelterMult = isShelteredIndoors ? _indoorShelterDuckMultiplier : 1.0f;

                if (activeWeather == WeatherAnomalyMode.MonsoonDeluge)
                {
                    if (phase == MatchPhase.GraceWindow)
                    {
                        targetMonsoonVol = _monsoonGraceVolume * shelterMult;
                    }
                    else if (isSurgeActive)
                    {
                        targetMonsoonVol = _monsoonFloodVolume * shelterMult;
                    }
                    else
                    {
                        targetMonsoonVol = _monsoonCountdownVolume * shelterMult;
                    }

                    // Under-the-flood underwater pressure rumble & bubbles when camera/head submerges
                    float floodY = hazard.CurrentFloodWaterY;
                    if (floodY > -100f)
                    {
                        float headY = Camera.main != null ? Camera.main.transform.position.y
                            : (_cachedLocalThermal != null ? _cachedLocalThermal.transform.position.y + 1.62f : float.MaxValue);
                        float underDepth = floodY - headY;
                        if (underDepth > 0.01f)
                        {
                            float subFactor = Mathf.Clamp01(underDepth / 0.30f);
                            targetUnderFloodVol = _underFloodVolume * subFactor;
                            targetMonsoonVol *= Mathf.Lerp(1.0f, 0.22f, subFactor);
                        }
                    }
                }
                else
                {
                    targetDroughtVol = (isSurgeActive ? _droughtHeatwaveVolume : _droughtBaseVolume) * shelterMult;
                }
            }

            float dt = Time.unscaledDeltaTime;
            float voMusicDuck = IsMatchIntroVoPlaying ? VoActiveAmbientDuckMultiplier : 1.0f;
            float targetMenuVol = (isMainMenu ? _mainMenuBgVolume : 0f) * _musicVolumeScale * DefaultMusicMixTrim * voMusicDuck;
            float ambientScale = AmbientMixMultiplier;
            UpdateLoopSource(_mainMenuBgSource, _mainMenuBgMusic, targetMenuVol, dt);
            UpdateLoopSource(_droughtAmbientSource, _ambSolarDroughtLoop, targetDroughtVol * ambientScale, dt);
            UpdateLoopSource(_monsoonAmbientSource, _ambMonsoonDelugeLoop, targetMonsoonVol * ambientScale, dt);
            UpdateLoopSource(_underFloodAmbientSource, _ambUnderFloodLoop, targetUnderFloodVol * ambientScale, dt);
            if (_uiAudioSource != null) _uiAudioSource.volume = _uiVolumeScale * DefaultUiMixTrim;
            if (_sfx2DAudioSource != null) _sfx2DAudioSource.volume = SfxVolumeScale;
        }

        private static void UpdateLoopSource(AudioSource src, AudioClip clip, float targetVol, float dt)
        {
            if (src == null) return;
            if (src.clip == null && clip != null) src.clip = clip;

            src.volume = Mathf.MoveTowards(src.volume, targetVol, dt * 0.85f);
            if (targetVol > 0.005f && src.clip != null && !src.isPlaying)
            {
                src.Play();
            }
            else if (targetVol <= 0.005f && src.volume <= 0.005f && src.isPlaying)
            {
                src.Stop();
            }
        }

        private bool IsLocalPlayerInsideIntactShade()
        {
            if (_cachedLocalThermal == null || !_cachedLocalThermal.gameObject.activeInHierarchy)
            {
                var allPlayers = PlayerHealthController.ActiveInstances;
                for (int i = 0; i < allPlayers.Count; i++)
                {
                    var p = allPlayers[i];
                    if (p != null && (!p.IsSpawned || p.IsOwner))
                    {
                        _cachedLocalThermal = p.GetComponent<PlayerThermalController>();
                        break;
                    }
                }
            }

            return _cachedLocalThermal != null && _cachedLocalThermal.IsInShade;
        }

        #region Match-Start Walkie-Talkie VO & Adaptive Structure Reverb
        private void TrySubscribeMatchManager()
        {
            var matchMgr = NetworkMatchManager.Instance;
            if (matchMgr == _subscribedMatchMgr) return;

            UnsubscribeMatchManager();
            _subscribedMatchMgr = matchMgr;
            if (_subscribedMatchMgr != null)
            {
                _subscribedMatchMgr.OnMatchLaunched += HandleMatchLaunched;
                _subscribedMatchMgr.OnPreMatchPhaseChanged += HandlePreMatchPhaseChanged;
            }
        }

        private void UnsubscribeMatchManager()
        {
            if (_subscribedMatchMgr != null)
            {
                _subscribedMatchMgr.OnMatchLaunched -= HandleMatchLaunched;
                _subscribedMatchMgr.OnPreMatchPhaseChanged -= HandlePreMatchPhaseChanged;
                _subscribedMatchMgr = null;
            }
        }

        private void HandleMatchLaunched()
        {
            string sceneName = SceneManager.GetActiveScene().name;
            if (string.Equals(sceneName, "MainMenu", System.StringComparison.OrdinalIgnoreCase)) return;
            if (!_matchIntroVoPlayedThisMatch)
            {
                _pendingMatchIntroVoDelay = 0.55f;
            }
        }

        private void HandlePreMatchPhaseChanged(PreMatchPhase phase)
        {
            if (phase == PreMatchPhase.WaitingInRoom || phase == PreMatchPhase.SynchronizedLoading)
            {
                ResetMatchStartWalkieTalkieState();
            }
            else if (phase == PreMatchPhase.MatchActive)
            {
                HandleMatchLaunched();
            }
        }

        public void ResetMatchStartWalkieTalkieState()
        {
            _matchIntroVoPlayedThisMatch = false;
            _pendingMatchIntroVoDelay = -1f;
            _currentVoEnclosure01 = 0f;
            if (_walkieTalkieVoSource != null && _walkieTalkieVoSource.isPlaying)
            {
                _walkieTalkieVoSource.Stop();
            }
            ScorchedProximityVoiceChat.ApplyConcreteRoomReverb(_walkieTalkieReverbFilter, 0f, disableWhenOutdoor: true);
        }

        public AudioClip SelectRandomModeIntroVoClip(out string modeLabel, out string voiceGender)
        {
            bool isPve = HeatwaveHazardManager.IsPveNoFloodMode ||
                         (NetworkMatchManager.Instance != null && NetworkMatchManager.Instance.IsPvEMode) ||
                         string.Equals(SceneManager.GetActiveScene().name, Scorched.Networking.ScorchedMatchSettings.PveCombatSceneName, System.StringComparison.OrdinalIgnoreCase);

            bool isMonsoon = !isPve &&
                             HeatwaveHazardManager.Instance != null &&
                             HeatwaveHazardManager.Instance.IsMonsoonMode;

            AudioClip maleClip;
            AudioClip femaleClip;
            if (isPve)
            {
                modeLabel = "PVE";
                maleClip = _voPveMale != null ? _voPveMale : GetClip("vo_pve_male");
                femaleClip = _voPveFemale != null ? _voPveFemale : GetClip("vo_pve_female");
            }
            else if (isMonsoon)
            {
                modeLabel = "MONSOON";
                maleClip = _voMonsoonMale != null ? _voMonsoonMale : GetClip("vo_monsoon_male");
                femaleClip = _voMonsoonFemale != null ? _voMonsoonFemale : GetClip("vo_monsoon_female");
            }
            else
            {
                modeLabel = "DROUGHT";
                maleClip = _voDroughtMale != null ? _voDroughtMale : GetClip("vo_drought_male");
                femaleClip = _voDroughtFemale != null ? _voDroughtFemale : GetClip("vo_drought_female");
            }

            bool pickFemale = Random.value < 0.5f;
            if (pickFemale && femaleClip != null)
            {
                voiceGender = "FEMALE";
                return femaleClip;
            }
            if (!pickFemale && maleClip != null)
            {
                voiceGender = "MALE";
                return maleClip;
            }
            if (femaleClip != null)
            {
                voiceGender = "FEMALE";
                return femaleClip;
            }
            if (maleClip != null)
            {
                voiceGender = "MALE";
                return maleClip;
            }

            voiceGender = "FALLBACK";
            return _voMatchStartIntro != null ? _voMatchStartIntro : GetClip("vo_match_start_intro");
        }

        public void PlayMatchStartWalkieTalkieVO()
        {
            EnsureAudioSources();
            AudioClip selectedClip = SelectRandomModeIntroVoClip(out string modeLabel, out string voiceGender);
            if (selectedClip == null || _walkieTalkieVoSource == null) return;

            _matchIntroVoPlayedThisMatch = true;
            _pendingMatchIntroVoDelay = -1f;
            _voEnclosureProbeTimer = 1.0f; // Force immediate indoor/outdoor reverb evaluation on start frame

            Vector3 headPos = ResolveLocalPlayerHeadPosition();
            _currentVoEnclosure01 = ScorchedProximityVoiceChat.ProbeIndoorEnclosureFactor(headPos);
            ScorchedProximityVoiceChat.ApplyConcreteRoomReverb(_walkieTalkieReverbFilter, _currentVoEnclosure01, disableWhenOutdoor: true, preserveDialogueClarity: true);

            _walkieTalkieVoSource.clip = selectedClip;
            _walkieTalkieVoSource.volume = ComputeEffectiveWalkieTalkieVolume();
            _walkieTalkieVoSource.pitch = 1.0f;
            _walkieTalkieVoSource.Play();
            Debug.Log($"[ScorchedAudioManager] Playing Match-Start VO: Mode={modeLabel}, Voice={voiceGender}, Clip={selectedClip.name}");
        }

        public void UpdateWalkieTalkieVO(float dt)
        {
            string sceneName = SceneManager.GetActiveScene().name;
            bool isMainMenu = string.Equals(sceneName, "MainMenu", System.StringComparison.OrdinalIgnoreCase);
            if (isMainMenu)
            {
                if (_walkieTalkieVoSource != null && _walkieTalkieVoSource.isPlaying) _walkieTalkieVoSource.Stop();
                return;
            }

            if (!_matchIntroVoPlayedThisMatch)
            {
                var matchMgr = _subscribedMatchMgr ?? NetworkMatchManager.Instance;
                bool matchLive = (matchMgr == null || !matchMgr.IsPreMatchFrozen) &&
                                 !ScorchedMatchModifierManager.IsRevealFreezeActive;
                if (matchLive)
                {
                    if (_pendingMatchIntroVoDelay < 0f) _pendingMatchIntroVoDelay = 0.35f;
                    _pendingMatchIntroVoDelay -= dt;
                    if (_pendingMatchIntroVoDelay <= 0f)
                    {
                        PlayMatchStartWalkieTalkieVO();
                    }
                }
            }

            if (_walkieTalkieVoSource == null || !_walkieTalkieVoSource.isPlaying) return;

            _walkieTalkieVoSource.volume = ComputeEffectiveWalkieTalkieVolume();

            // Sample indoor vs outdoor enclosure at ~15Hz and adapt walkie-talkie reverb cleanly
            _voEnclosureProbeTimer += dt;
            if (_voEnclosureProbeTimer >= 0.066f)
            {
                _voEnclosureProbeTimer = 0f;
                Vector3 headPos = ResolveLocalPlayerHeadPosition();
                float targetEnclosure = ScorchedProximityVoiceChat.ProbeIndoorEnclosureFactor(headPos);
                _currentVoEnclosure01 = Mathf.MoveTowards(_currentVoEnclosure01, targetEnclosure, 0.25f);
                ScorchedProximityVoiceChat.ApplyConcreteRoomReverb(_walkieTalkieReverbFilter, _currentVoEnclosure01, disableWhenOutdoor: true, preserveDialogueClarity: true);
            }
        }

        private float ComputeEffectiveWalkieTalkieVolume()
        {
            float voiceSetting = Mathf.Clamp01(Scorched.Settings.ScorchedSettingsManager.VoiceVolume);
            float baseVol = _walkieTalkieVoVolume * voiceSetting;
            var hazard = HeatwaveHazardManager.Instance;
            if (hazard != null && hazard.IsMonsoonMode && hazard.CurrentFloodWaterY > -100f)
            {
                float headY = ResolveLocalPlayerHeadPosition().y;
                if (headY < hazard.CurrentFloodWaterY)
                {
                    float sub = Mathf.Clamp01((hazard.CurrentFloodWaterY - headY) / 0.30f);
                    baseVol *= Mathf.Lerp(1.0f, 0.52f, sub);
                }
            }
            return baseVol;
        }

        private Vector3 ResolveLocalPlayerHeadPosition()
        {
            if (Camera.main != null) return Camera.main.transform.position;
            if (_cachedLocalThermal != null && _cachedLocalThermal.gameObject.activeInHierarchy)
            {
                return _cachedLocalThermal.transform.position + Vector3.up * 1.55f;
            }
            var allPlayers = PlayerHealthController.ActiveInstances;
            for (int i = 0; i < allPlayers.Count; i++)
            {
                var p = allPlayers[i];
                if (p != null && (!p.IsSpawned || p.IsOwner))
                {
                    return p.transform.position + Vector3.up * 1.55f;
                }
            }
            return Vector3.zero;
        }
        #endregion

        #region 2D UI, Crafting & Hotbar Equip Playback
        public void PlayUIHover()
        {
            EnsureAudioSources();
            if (_uiButtonHover == null || _uiAudioSource == null) return;
            if (Time.unscaledTime - _lastHoverPlayTime < 0.045f) return;
            _lastHoverPlayTime = Time.unscaledTime;
            _uiAudioSource.pitch = Random.Range(0.97f, 1.03f);
            _uiAudioSource.PlayOneShot(_uiButtonHover, 0.42f);
        }

        public void PlayUIClick()
        {
            EnsureAudioSources();
            if (_uiButtonClick == null || _uiAudioSource == null) return;
            if (Time.unscaledTime - _lastClickPlayTime < 0.04f) return;
            _lastClickPlayTime = Time.unscaledTime;
            _uiAudioSource.pitch = Random.Range(0.98f, 1.02f);
            _uiAudioSource.PlayOneShot(_uiButtonClick, 0.72f);
        }

        public void PlayUIOpen()
        {
            EnsureAudioSources();
            if (_uiPanelOpen == null || _uiAudioSource == null) return;
            if (Time.unscaledTime - _lastUiOpenCloseTime < 0.05f) return;
            _lastUiOpenCloseTime = Time.unscaledTime;
            _uiAudioSource.pitch = 1.0f;
            _uiAudioSource.PlayOneShot(_uiPanelOpen, 0.74f);
        }

        public void PlayUIClose()
        {
            EnsureAudioSources();
            if (_uiPanelClose == null || _uiAudioSource == null) return;
            if (Time.unscaledTime - _lastUiOpenCloseTime < 0.05f) return;
            _lastUiOpenCloseTime = Time.unscaledTime;
            _uiAudioSource.pitch = 1.0f;
            _uiAudioSource.PlayOneShot(_uiPanelClose, 0.70f);
        }

        public void PlayRoomCreationSFX()
        {
            EnsureAudioSources();
            if (_uiRoomCreation == null || _uiAudioSource == null) return;
            _uiAudioSource.pitch = 1.0f;
            _uiAudioSource.PlayOneShot(_uiRoomCreation, 0.88f);
        }

        public void PlayCraftingSFX()
        {
            EnsureAudioSources();
            if (_itemCrafting == null || _sfx2DAudioSource == null) return;
            _sfx2DAudioSource.pitch = 1.0f;
            _sfx2DAudioSource.PlayOneShot(_itemCrafting, 0.85f);
        }

        public void PlayItemSwitchSFX(ScorchedAudioItemCategory category)
        {
            EnsureAudioSources();
            if (_sfx2DAudioSource == null) return;

            AudioClip clip = category switch
            {
                ScorchedAudioItemCategory.Food => _switchFood,
                ScorchedAudioItemCategory.Water => _switchWater,
                ScorchedAudioItemCategory.Bandage => _switchBandage,
                ScorchedAudioItemCategory.Gun => _switchGunAK47,
                ScorchedAudioItemCategory.Knife => _switchKnife,
                _ => null
            };

            if (clip != null)
            {
                _sfx2DAudioSource.pitch = Random.Range(0.97f, 1.03f);
                _sfx2DAudioSource.PlayOneShot(clip, 0.78f);
            }
        }

        public void PlayItemSwitchSFX(ItemCategory category, bool isKnife = false)
        {
            if (isKnife)
            {
                PlayItemSwitchSFX(ScorchedAudioItemCategory.Knife);
                return;
            }

            switch (category)
            {
                case ItemCategory.Food:
                    PlayItemSwitchSFX(ScorchedAudioItemCategory.Food);
                    break;
                case ItemCategory.Water:
                    PlayItemSwitchSFX(ScorchedAudioItemCategory.Water);
                    break;
                case ItemCategory.Bandage:
                    PlayItemSwitchSFX(ScorchedAudioItemCategory.Bandage);
                    break;
                case ItemCategory.Weapon:
                    PlayItemSwitchSFX(ScorchedAudioItemCategory.Gun);
                    break;
            }
        }

        public void PlayBulletHitConfirmLocal()
        {
            EnsureAudioSources();
            if (_bulletHitEnemy == null || _sfx2DAudioSource == null) return;
            _sfx2DAudioSource.pitch = Random.Range(0.97f, 1.04f);
            _sfx2DAudioSource.PlayOneShot(_bulletHitEnemy, 0.55f);
        }

        public void PlayExtractionTerminalOpenSFX()
        {
            EnsureAudioSources();
            if (_extractionTerminalOpen == null || _uiAudioSource == null) return;
            _uiAudioSource.pitch = 1.0f;
            _uiAudioSource.PlayOneShot(_extractionTerminalOpen, 0.78f);
        }

        public void PlayExtractionDeliverLocal2D()
        {
            EnsureAudioSources();
            if (_extractionDeliverItem == null || _sfx2DAudioSource == null) return;
            _sfx2DAudioSource.pitch = 1.0f;
            _sfx2DAudioSource.PlayOneShot(_extractionDeliverItem, 0.65f);
        }

        public void PlayDrinkSFX() => PlayDebouncedConsumable(_drinkWater, ref _lastDrinkPlayTime, 0.85f);
        public void PlayEatSFX() => PlayDebouncedConsumable(_playerEat, ref _lastEatPlayTime, 0.86f);
        public void PlayBandageSFX() => PlayDebouncedConsumable(_playerBandage, ref _lastBandagePlayTime, 0.88f);

        private void PlayDebouncedConsumable(AudioClip clip, ref float lastTime, float vol)
        {
            EnsureAudioSources();
            if (clip == null || _sfx2DAudioSource == null) return;
            if (Time.unscaledTime - lastTime < 0.15f) return;
            lastTime = Time.unscaledTime;
            _sfx2DAudioSource.pitch = Random.Range(0.97f, 1.03f);
            _sfx2DAudioSource.PlayOneShot(clip, vol);
        }

        public void PlaySelfReviveInjectSFX()
        {
            EnsureAudioSources();
            if (_selfReviveInject == null || _sfx2DAudioSource == null) return;
            if (Time.unscaledTime - _lastReviveInjectTime < 0.95f) return;
            _lastReviveInjectTime = Time.unscaledTime;
            _sfx2DAudioSource.pitch = Random.Range(0.98f, 1.02f);
            _sfx2DAudioSource.PlayOneShot(_selfReviveInject, 0.86f);
        }

        public void PlaySelfReviveCompleteSFX()
        {
            EnsureAudioSources();
            if (_selfReviveComplete == null || _sfx2DAudioSource == null) return;
            _sfx2DAudioSource.pitch = 1.0f;
            _sfx2DAudioSource.PlayOneShot(_selfReviveComplete, 0.90f);
        }

        public void PlayLootContainerOpenSFX(byte containerTypeByte)
        {
            EnsureAudioSources();
            if (_sfx2DAudioSource == null) return;
            if (Time.unscaledTime - _lastLootSfxTime < 0.06f) return;
            AudioClip clip = containerTypeByte switch
            {
                1 => _lootTrashcanOpen,   // OutsideChest (Trashcan)
                2 => _lootSupplyOpen,     // DropSupplyBox (Supply Drop)
                0 => _lootBoxOpen,        // InsideChest (Loot Box)
                _ => _lootBoxOpen
            };
            if (clip == null) { PlayUIOpen(); return; }
            _lastLootSfxTime = Time.unscaledTime;
            _sfx2DAudioSource.pitch = Random.Range(0.97f, 1.03f);
            _sfx2DAudioSource.PlayOneShot(clip, 0.86f);
        }

        public void PlayLootContainerCloseSFX(byte containerTypeByte)
        {
            EnsureAudioSources();
            if (_sfx2DAudioSource == null) return;
            if (Time.unscaledTime - _lastLootSfxTime < 0.06f) return;
            AudioClip clip = containerTypeByte switch
            {
                1 => _lootTrashcanClose,  // OutsideChest (Trashcan)
                2 => _lootSupplyClose,    // DropSupplyBox (Supply Drop)
                _ => null                 // Loot Box & Death Bag close silently (no UI close/laser sound)
            };
            if (clip == null) return;
            _lastLootSfxTime = Time.unscaledTime;
            _sfx2DAudioSource.pitch = Random.Range(0.97f, 1.03f);
            _sfx2DAudioSource.PlayOneShot(clip, 0.84f);
        }

        public void PlayItemPickupSFX()
        {
            EnsureAudioSources();
            if (_itemPickup == null || _sfx2DAudioSource == null) return;
            if (Time.unscaledTime - _lastPickupPlayTime < 0.08f) return;
            _lastPickupPlayTime = Time.unscaledTime;
            _sfx2DAudioSource.pitch = Random.Range(0.96f, 1.04f);
            _sfx2DAudioSource.PlayOneShot(_itemPickup, 0.82f);
        }

        public void PlayClipAtPoint3D(AudioClip clip, Vector3 worldPos, float volume = 0.9f, float minDistance = 2.5f, float maxDistance = 32f, float pitch = 1.0f)
        {
            if (clip == null) return;

            var go = new GameObject("ScorchedOneShot3D");
            go.transform.position = worldPos;
            var src = go.AddComponent<AudioSource>();
            src.clip = clip;
            src.volume = volume * SfxVolumeScale;
            src.pitch = pitch;
            src.spatialBlend = 1.0f;
            src.dopplerLevel = 0.0f;
            src.rolloffMode = AudioRolloffMode.Linear;
            src.minDistance = minDistance;
            src.maxDistance = maxDistance;
            src.Play();
            Destroy(go, (clip.length / Mathf.Max(0.25f, pitch)) + 0.1f);
        }
        #endregion
    }
}
