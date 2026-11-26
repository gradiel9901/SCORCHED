using System.Collections.Generic;
using UnityEngine;

namespace Scorched.Audio
{
    public enum ScorchedAudioItemCategory : byte
    {
        Food = 0,
        Water = 1,
        Bandage = 2,
        Gun = 3,
        Knife = 4
    }

    public enum FootstepSurface : byte
    {
        DroughtDryCrunch = 0,
        MonsoonWetMud = 1,
        FloodSubmergedWade = 2,
        DroughtDryConcrete = 3,
        DroughtDryMetal = 4,
        MonsoonWetConcrete = 5,
        MonsoonWetMetal = 6
    }

    /// <summary>
    /// Build-safe Resources catalog referencing all synthesized SCORCHED SFX and Ambient AudioClips.
    /// Ensures zero missing/null AudioClips in both Unity Editor and StandaloneWindows64 builds.
    /// </summary>
    [CreateAssetMenu(fileName = "ScorchedAudioCatalog", menuName = "Scorched/Audio/Audio Catalog", order = 110)]
    public class ScorchedAudioCatalogSO : ScriptableObject
    {
        [Header("Movement - Solar Drought (Dry Cracked Earth & Gravel)")]
        public AudioClip[] droughtWalkSteps = new AudioClip[4];
        public AudioClip[] droughtRunSteps = new AudioClip[4];
        public AudioClip[] droughtCrouchRunSteps = new AudioClip[4];
        public AudioClip[] droughtEnemySteps = new AudioClip[4];

        [Header("Movement - Solar Drought (Dry Concrete & Dry Metal)")]
        public AudioClip[] droughtConcreteWalkSteps = new AudioClip[4];
        public AudioClip[] droughtConcreteRunSteps = new AudioClip[4];
        public AudioClip[] droughtConcreteCrouchRunSteps = new AudioClip[4];
        public AudioClip[] droughtMetalWalkSteps = new AudioClip[4];
        public AudioClip[] droughtMetalRunSteps = new AudioClip[4];
        public AudioClip[] droughtMetalCrouchRunSteps = new AudioClip[4];

        [Header("Movement - Monsoon Deluge (Wet Mud Above Floodwater)")]
        public AudioClip[] monsoonMudWalkSteps = new AudioClip[4];
        public AudioClip[] monsoonMudRunSteps = new AudioClip[4];
        public AudioClip[] monsoonMudCrouchRunSteps = new AudioClip[4];
        public AudioClip[] monsoonMudEnemySteps = new AudioClip[4];

        [Header("Movement - Monsoon Deluge (Wet Concrete & Wet Metal)")]
        public AudioClip[] monsoonConcreteWalkSteps = new AudioClip[4];
        public AudioClip[] monsoonConcreteRunSteps = new AudioClip[4];
        public AudioClip[] monsoonConcreteCrouchRunSteps = new AudioClip[4];
        public AudioClip[] monsoonMetalWalkSteps = new AudioClip[4];
        public AudioClip[] monsoonMetalRunSteps = new AudioClip[4];
        public AudioClip[] monsoonMetalCrouchRunSteps = new AudioClip[4];

        [Header("Movement - Monsoon Floodwater Wading (Submerged)")]
        public AudioClip[] floodWadeWalkSteps = new AudioClip[4];
        public AudioClip[] floodChurnRunSteps = new AudioClip[4];
        public AudioClip[] floodSloshCrouchSteps = new AudioClip[4];
        public AudioClip[] floodSplashEnemySteps = new AudioClip[4];

        [Header("Movement - Stance & Jumping")]
        public AudioClip stanceStandToCrouch;
        public AudioClip jumpLaunch;
        public AudioClip jumpLandDry;
        public AudioClip jumpLandWetSplash;

        [Header("Player Breathing (Idle & Running)")]
        public AudioClip breathIdleLoop;
        public AudioClip breathRunLoop;

        [Header("Extraction Pads, Loot Containers & Item Delivery")]
        public AudioClip extractionBeaconHumLoop;
        public AudioClip extractionTerminalOpen;
        public AudioClip extractionDeliverItem;
        public AudioClip extractionPadCooldownLock;
        public AudioClip lootBoxOpen;
        public AudioClip lootTrashcanOpen;
        public AudioClip lootTrashcanClose;
        public AudioClip lootSupplyOpen;
        public AudioClip lootSupplyClose;

        [Header("Equipment, Consumables & Item Pickup")]
        public AudioClip switchFood;
        public AudioClip switchWater;
        public AudioClip switchBandage;
        public AudioClip switchGunAK47;
        public AudioClip switchKnife;
        public AudioClip drinkWater;
        public AudioClip playerEat;
        public AudioClip playerBandage;
        public AudioClip itemPickup;

        [Header("Combat, Gunfire, Reload, DBNO, Self-Revive, Death & Crafting")]
        public AudioClip[] ak47FireShots = new AudioClip[4];
        public AudioClip ak47Reload;
        public AudioClip bulletHitSelf;
        public AudioClip bulletHitEnemy;
        public AudioClip beingStabbed;
        public AudioClip criticalDownEnter;
        public AudioClip criticalDownHeartbeatLoop;
        public AudioClip selfReviveInject;
        public AudioClip selfReviveComplete;
        public AudioClip playerDeath;
        public AudioClip[] playerDeaths = new AudioClip[4];
        public AudioClip itemCrafting;

        [Header("Dual-Climate Stereo Ambient, Walkie-Talkie VO & Main Menu Music")]
        public AudioClip ambSolarDroughtLoop;
        public AudioClip ambMonsoonDelugeLoop;
        public AudioClip ambUnderFloodLoop;
        public AudioClip mainMenuBgMusic;
        public AudioClip voMatchStartIntro;
        public AudioClip voDroughtMale;
        public AudioClip voDroughtFemale;
        public AudioClip voMonsoonMale;
        public AudioClip voMonsoonFemale;
        public AudioClip voPveMale;
        public AudioClip voPveFemale;

        [Header("Main Menu & Modal UI SFX")]
        public AudioClip uiButtonHover;
        public AudioClip uiButtonClick;
        public AudioClip uiRoomCreation;
        public AudioClip uiPanelOpen;
        public AudioClip uiPanelClose;

        private Dictionary<string, AudioClip> _lookup;

        public IReadOnlyDictionary<string, AudioClip> BuildLookup(bool forceRebuild = false)
        {
            if (!forceRebuild && _lookup != null && _lookup.Count > 0)
            {
                return _lookup;
            }

            _lookup = new Dictionary<string, AudioClip>(System.StringComparer.OrdinalIgnoreCase);
            RegisterArray("sfx_walk_drought_dry", droughtWalkSteps);
            RegisterArray("sfx_run_drought_dry", droughtRunSteps);
            RegisterArray("sfx_crouch_run_drought_dry", droughtCrouchRunSteps);
            RegisterArray("sfx_enemy_step_drought_dry", droughtEnemySteps);

            RegisterArray("sfx_walk_drought_concrete", droughtConcreteWalkSteps);
            RegisterArray("sfx_run_drought_concrete", droughtConcreteRunSteps);
            RegisterArray("sfx_crouch_run_drought_concrete", droughtConcreteCrouchRunSteps);
            RegisterArray("sfx_walk_drought_metal", droughtMetalWalkSteps);
            RegisterArray("sfx_run_drought_metal", droughtMetalRunSteps);
            RegisterArray("sfx_crouch_run_drought_metal", droughtMetalCrouchRunSteps);

            RegisterArray("sfx_walk_monsoon_mud", monsoonMudWalkSteps);
            RegisterArray("sfx_run_monsoon_mud", monsoonMudRunSteps);
            RegisterArray("sfx_crouch_run_monsoon_mud", monsoonMudCrouchRunSteps);
            RegisterArray("sfx_enemy_step_monsoon_mud", monsoonMudEnemySteps);

            RegisterArray("sfx_walk_monsoon_concrete", monsoonConcreteWalkSteps);
            RegisterArray("sfx_run_monsoon_concrete", monsoonConcreteRunSteps);
            RegisterArray("sfx_crouch_run_monsoon_concrete", monsoonConcreteCrouchRunSteps);
            RegisterArray("sfx_walk_monsoon_metal", monsoonMetalWalkSteps);
            RegisterArray("sfx_run_monsoon_metal", monsoonMetalRunSteps);
            RegisterArray("sfx_crouch_run_monsoon_metal", monsoonMetalCrouchRunSteps);

            RegisterArray("sfx_walk_flood_wade", floodWadeWalkSteps);
            RegisterArray("sfx_run_flood_churn", floodChurnRunSteps);
            RegisterArray("sfx_crouch_flood_slosh", floodSloshCrouchSteps);
            RegisterArray("sfx_enemy_step_flood_splash", floodSplashEnemySteps);

            RegisterClip("sfx_stance_stand_to_crouch", stanceStandToCrouch);
            RegisterClip("sfx_jump_launch", jumpLaunch);
            RegisterClip("sfx_jump_land_dry", jumpLandDry);
            RegisterClip("sfx_jump_land_wet_splash", jumpLandWetSplash);
            RegisterClip("sfx_breath_idle_loop", breathIdleLoop);
            RegisterClip("sfx_breath_run_loop", breathRunLoop);

            RegisterClip("sfx_extraction_beacon_hum_loop", extractionBeaconHumLoop);
            RegisterClip("sfx_extraction_terminal_open", extractionTerminalOpen);
            RegisterClip("sfx_extraction_deliver_item", extractionDeliverItem);
            RegisterClip("sfx_extraction_pad_cooldown_lock", extractionPadCooldownLock);
            RegisterClip("sfx_loot_box_open", lootBoxOpen);
            RegisterClip("sfx_loot_trashcan_open", lootTrashcanOpen);
            RegisterClip("sfx_loot_trashcan_close", lootTrashcanClose);
            RegisterClip("sfx_loot_supply_open", lootSupplyOpen);
            RegisterClip("sfx_loot_supply_close", lootSupplyClose);
            RegisterClip("sfx_switch_food", switchFood);
            RegisterClip("sfx_switch_water", switchWater);
            RegisterClip("sfx_switch_bandage", switchBandage);
            RegisterClip("sfx_switch_gun_ak47", switchGunAK47);
            RegisterClip("sfx_switch_knife", switchKnife);
            RegisterClip("sfx_drink_water", drinkWater);
            RegisterClip("sfx_player_eat", playerEat);
            RegisterClip("sfx_player_bandage", playerBandage);
            RegisterClip("sfx_item_pickup", itemPickup);

            RegisterArray("sfx_ak47_fire", ak47FireShots);
            RegisterClip("sfx_ak47_reload", ak47Reload);
            RegisterClip("sfx_bullet_hit_self", bulletHitSelf);
            RegisterClip("sfx_bullet_hit_enemy", bulletHitEnemy);
            RegisterClip("sfx_being_stabbed", beingStabbed);
            RegisterClip("sfx_critical_down_enter", criticalDownEnter);
            RegisterClip("sfx_critical_down_heartbeat_loop", criticalDownHeartbeatLoop);
            RegisterClip("sfx_self_revive_inject", selfReviveInject);
            RegisterClip("sfx_self_revive_complete", selfReviveComplete);
            RegisterClip("sfx_player_death", playerDeath);
            RegisterArray("sfx_player_death", playerDeaths);
            RegisterClip("sfx_item_crafting", itemCrafting);
            RegisterClip("amb_solar_drought_loop", ambSolarDroughtLoop);
            RegisterClip("amb_monsoon_deluge_loop", ambMonsoonDelugeLoop);
            RegisterClip("amb_under_flood_loop", ambUnderFloodLoop);
            RegisterClip("sfx_mainmenu_bg", mainMenuBgMusic);
            RegisterClip("vo_match_start_intro", voMatchStartIntro);
            RegisterClip("vo_drought_male", voDroughtMale);
            RegisterClip("vo_drought_female", voDroughtFemale);
            RegisterClip("vo_monsoon_male", voMonsoonMale);
            RegisterClip("vo_monsoon_female", voMonsoonFemale);
            RegisterClip("vo_pve_male", voPveMale);
            RegisterClip("vo_pve_female", voPveFemale);
            RegisterClip("sfx_ui_button_hover", uiButtonHover);
            RegisterClip("sfx_ui_button_click", uiButtonClick);
            RegisterClip("sfx_ui_room_creation", uiRoomCreation);
            RegisterClip("sfx_ui_panel_open", uiPanelOpen);
            RegisterClip("sfx_ui_panel_close", uiPanelClose);

            return _lookup;
        }

        private void RegisterArray(string prefix, AudioClip[] arr)
        {
            if (arr == null) return;
            for (int i = 0; i < arr.Length; i++)
            {
                if (arr[i] != null)
                {
                    _lookup[$"{prefix}_0{i + 1}"] = arr[i];
                }
            }
        }

        private void RegisterClip(string key, AudioClip clip)
        {
            if (clip != null)
            {
                _lookup[key] = clip;
            }
        }
    }
}
