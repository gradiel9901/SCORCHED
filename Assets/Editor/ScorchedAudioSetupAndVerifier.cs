#if UNITY_EDITOR
using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Text;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.UI;
using Scorched.Audio;
using Scorched.Inventory;
using Scorched.Player;
using Scorched.Survival;
using Unity.Netcode;

namespace Scorched.EditorTools
{
    [InitializeOnLoad]
    public static class ScorchedAudioSetupAndVerifier
    {
        private const string PrefRunAudioVerify = "SCORCHED_RUN_AUDIO_VERIFY";
        private const string MainMenuScenePath = "Assets/Scenes/MainMenu.unity";
        private const string Level0ScenePath = "Assets/Scenes/Level 0 - Test Environment.unity";
        private const string CatalogAssetPath = "Assets/Resources/Audio/ScorchedAudioCatalog.asset";
        private const string ResultFilePath = "C:/Users/JM/.gemini/antigravity/brain/a36b9384-20ca-483a-b0fc-07b4e8403a64/scratch/audio_overhaul_verify_result.txt";
        private const string NewSfxFolder = "Assets/Audio/New SFX";
        private const string NewSfxInspectPath = "C:/Users/JM/.gemini/antigravity/brain/a36b9384-20ca-483a-b0fc-07b4e8403a64/scratch/new_sfx_inspection.txt";

        private static readonly string[] ExpectedWavPaths = new[]
        {
            // Movement - Solar Drought (16)
            "Assets/Audio/SFX/Movement/sfx_walk_drought_dry_01.wav",
            "Assets/Audio/SFX/Movement/sfx_walk_drought_dry_02.wav",
            "Assets/Audio/SFX/Movement/sfx_walk_drought_dry_03.wav",
            "Assets/Audio/SFX/Movement/sfx_walk_drought_dry_04.wav",
            "Assets/Audio/SFX/Movement/sfx_run_drought_dry_01.wav",
            "Assets/Audio/SFX/Movement/sfx_run_drought_dry_02.wav",
            "Assets/Audio/SFX/Movement/sfx_run_drought_dry_03.wav",
            "Assets/Audio/SFX/Movement/sfx_run_drought_dry_04.wav",
            "Assets/Audio/SFX/Movement/sfx_crouch_run_drought_dry_01.wav",
            "Assets/Audio/SFX/Movement/sfx_crouch_run_drought_dry_02.wav",
            "Assets/Audio/SFX/Movement/sfx_crouch_run_drought_dry_03.wav",
            "Assets/Audio/SFX/Movement/sfx_crouch_run_drought_dry_04.wav",
            "Assets/Audio/SFX/Movement/sfx_enemy_step_drought_dry_01.wav",
            "Assets/Audio/SFX/Movement/sfx_enemy_step_drought_dry_02.wav",
            "Assets/Audio/SFX/Movement/sfx_enemy_step_drought_dry_03.wav",
            "Assets/Audio/SFX/Movement/sfx_enemy_step_drought_dry_04.wav",

            // Movement - Monsoon Wet Mud (16)
            "Assets/Audio/SFX/Movement/sfx_walk_monsoon_mud_01.wav",
            "Assets/Audio/SFX/Movement/sfx_walk_monsoon_mud_02.wav",
            "Assets/Audio/SFX/Movement/sfx_walk_monsoon_mud_03.wav",
            "Assets/Audio/SFX/Movement/sfx_walk_monsoon_mud_04.wav",
            "Assets/Audio/SFX/Movement/sfx_run_monsoon_mud_01.wav",
            "Assets/Audio/SFX/Movement/sfx_run_monsoon_mud_02.wav",
            "Assets/Audio/SFX/Movement/sfx_run_monsoon_mud_03.wav",
            "Assets/Audio/SFX/Movement/sfx_run_monsoon_mud_04.wav",
            "Assets/Audio/SFX/Movement/sfx_crouch_run_monsoon_mud_01.wav",
            "Assets/Audio/SFX/Movement/sfx_crouch_run_monsoon_mud_02.wav",
            "Assets/Audio/SFX/Movement/sfx_crouch_run_monsoon_mud_03.wav",
            "Assets/Audio/SFX/Movement/sfx_crouch_run_monsoon_mud_04.wav",
            "Assets/Audio/SFX/Movement/sfx_enemy_step_monsoon_mud_01.wav",
            "Assets/Audio/SFX/Movement/sfx_enemy_step_monsoon_mud_02.wav",
            "Assets/Audio/SFX/Movement/sfx_enemy_step_monsoon_mud_03.wav",
            "Assets/Audio/SFX/Movement/sfx_enemy_step_monsoon_mud_04.wav",

            // Movement - Monsoon Floodwater Wading (16)
            "Assets/Audio/SFX/Movement/sfx_walk_flood_wade_01.wav",
            "Assets/Audio/SFX/Movement/sfx_walk_flood_wade_02.wav",
            "Assets/Audio/SFX/Movement/sfx_walk_flood_wade_03.wav",
            "Assets/Audio/SFX/Movement/sfx_walk_flood_wade_04.wav",
            "Assets/Audio/SFX/Movement/sfx_run_flood_churn_01.wav",
            "Assets/Audio/SFX/Movement/sfx_run_flood_churn_02.wav",
            "Assets/Audio/SFX/Movement/sfx_run_flood_churn_03.wav",
            "Assets/Audio/SFX/Movement/sfx_run_flood_churn_04.wav",
            "Assets/Audio/SFX/Movement/sfx_crouch_flood_slosh_01.wav",
            "Assets/Audio/SFX/Movement/sfx_crouch_flood_slosh_02.wav",
            "Assets/Audio/SFX/Movement/sfx_crouch_flood_slosh_03.wav",
            "Assets/Audio/SFX/Movement/sfx_crouch_flood_slosh_04.wav",
            "Assets/Audio/SFX/Movement/sfx_enemy_step_flood_splash_01.wav",
            "Assets/Audio/SFX/Movement/sfx_enemy_step_flood_splash_02.wav",
            "Assets/Audio/SFX/Movement/sfx_enemy_step_flood_splash_03.wav",
            "Assets/Audio/SFX/Movement/sfx_enemy_step_flood_splash_04.wav",

            // Movement - Stance & Jump (4)
            "Assets/Audio/SFX/Movement/sfx_stance_stand_to_crouch.wav",
            "Assets/Audio/SFX/Movement/sfx_jump_launch.wav",
            "Assets/Audio/SFX/Movement/sfx_jump_land_dry.wav",
            "Assets/Audio/SFX/Movement/sfx_jump_land_wet_splash.wav",

            // Movement - Player Breathing (2)
            "Assets/Audio/SFX/Movement/sfx_breath_idle_loop.wav",
            "Assets/Audio/SFX/Movement/sfx_breath_run_loop.wav",

            // Extraction Pads & Delivery (4)
            "Assets/Audio/SFX/Extraction/sfx_extraction_beacon_hum_loop.wav",
            "Assets/Audio/SFX/Extraction/sfx_extraction_terminal_open.wav",
            "Assets/Audio/SFX/Extraction/sfx_extraction_deliver_item.wav",
            "Assets/Audio/SFX/Extraction/sfx_extraction_pad_cooldown_lock.wav",

            // Equipment (5)
            "Assets/Audio/SFX/Equipment/sfx_switch_food.wav",
            "Assets/Audio/SFX/Equipment/sfx_switch_water.wav",
            "Assets/Audio/SFX/Equipment/sfx_switch_bandage.wav",
            "Assets/Audio/SFX/Equipment/sfx_switch_gun_ak47.wav",
            "Assets/Audio/SFX/Equipment/sfx_switch_knife.wav",

            // Combat, Gunfire, Reload, DBNO, Death & Crafting (16)
            "Assets/Audio/SFX/Combat/sfx_ak47_fire_01.wav",
            "Assets/Audio/SFX/Combat/sfx_ak47_fire_02.wav",
            "Assets/Audio/SFX/Combat/sfx_ak47_fire_03.wav",
            "Assets/Audio/SFX/Combat/sfx_ak47_fire_04.wav",
            "Assets/Audio/SFX/Combat/sfx_ak47_reload.wav",
            "Assets/Audio/SFX/Combat/sfx_bullet_hit_self.wav",
            "Assets/Audio/SFX/Combat/sfx_bullet_hit_enemy.wav",
            "Assets/Audio/SFX/Combat/sfx_being_stabbed.wav",
            "Assets/Audio/SFX/Combat/sfx_critical_down_enter.wav",
            "Assets/Audio/SFX/Combat/sfx_critical_down_heartbeat_loop.wav",
            "Assets/Audio/SFX/Combat/sfx_player_death.wav",
            "Assets/Audio/SFX/Combat/sfx_player_death_01.wav",
            "Assets/Audio/SFX/Combat/sfx_player_death_02.wav",
            "Assets/Audio/SFX/Combat/sfx_player_death_03.wav",
            "Assets/Audio/SFX/Combat/sfx_player_death_04.wav",
            "Assets/Audio/SFX/Combat/sfx_item_crafting.wav",

            // Dual-Climate Stereo Ambient Loops (2)
            "Assets/Audio/SFX/Ambient/amb_solar_drought_loop.wav",
            "Assets/Audio/SFX/Ambient/amb_monsoon_deluge_loop.wav",

            // UI (3)
            "Assets/Audio/SFX/UI/sfx_ui_button_hover.wav",
            "Assets/Audio/SFX/UI/sfx_ui_button_click.wav",
            "Assets/Audio/SFX/UI/sfx_ui_room_creation.wav"
        };

        private static readonly string[] DirectNewSfxPaths = new[]
        {
            "Assets/Audio/New SFX/DrinkSFX.mp3",
            "Assets/Audio/New SFX/Item_PickupSFX.mp3",
            "Assets/Audio/New SFX/MainMenu BG.mp3"
        };

        private const int TotalExpectedCatalogEntries = 86; // sfx_player_death alias shares key with _01..04 or separate key => let's verify count dynamically!

        static ScorchedAudioSetupAndVerifier()
        {
            EditorApplication.playModeStateChanged += OnPlayModeChanged;
        }

        [MenuItem("SCORCHED/Audio/Inspect New SFX Clips")]
        public static void InspectNewSfxClips()
        {
            AssetDatabase.Refresh(ImportAssetOptions.ForceSynchronousImport);
            var sb = new StringBuilder();
            string[] guids = AssetDatabase.FindAssets("t:AudioClip", new[] { NewSfxFolder });
            for (int i = 0; i < guids.Length; i++)
            {
                string path = AssetDatabase.GUIDToAssetPath(guids[i]);
                var clip = AssetDatabase.LoadAssetAtPath<AudioClip>(path);
                if (clip == null) continue;
                sb.AppendLine($"=== {path} | len={clip.length:F3}s | ch={clip.channels} | hz={clip.frequency} | samples={clip.samples} ===");
                try
                {
                    int stepFrames = Mathf.Max(1, Mathf.RoundToInt(clip.frequency * 0.25f));
                    int maxReadFrames = Mathf.Min(clip.samples, clip.frequency * 60);
                    float[] data = new float[maxReadFrames * clip.channels];
                    if (clip.GetData(data, 0))
                    {
                        var peaks = new List<string>();
                        for (int f = 0; f < maxReadFrames; f += stepFrames)
                        {
                            int endF = Mathf.Min(maxReadFrames, f + stepFrames);
                            float pk = 0f;
                            for (int x = f * clip.channels; x < endF * clip.channels; x++)
                            {
                                float a = Mathf.Abs(data[x]);
                                if (a > pk) pk = a;
                            }
                            peaks.Add($"{(f / (float)clip.frequency):F2}:{pk:F2}");
                        }
                        sb.AppendLine(string.Join(", ", peaks));
                    }
                    else
                    {
                        sb.AppendLine("[GetData returned false]");
                    }
                }
                catch (Exception ex)
                {
                    sb.AppendLine($"[GetData ex: {ex.Message}]");
                }
            }
            File.WriteAllText(NewSfxInspectPath, sb.ToString());
        }

        [MenuItem("SCORCHED/Audio/Install & Verify Complete SFX Overhaul")]
        public static void InstallAndWireAll()
        {
            AssetDatabase.Refresh(ImportAssetOptions.ForceSynchronousImport);

            var sb = new StringBuilder();
            sb.AppendLine("=== SCORCHED AUDIO OVERHAUL SETUP & STATIC VERIFY ===");

            // 0. Slice user recordings from Assets/Audio/New SFX into crisp normalized game clips
            ExtractSlicesFromNewSfx(sb);
            AssetDatabase.Refresh(ImportAssetOptions.ForceSynchronousImport);

            // 1. Configure AudioImporters & validate all WAV + New SFX clips
            int validClips = ConfigureAndValidateImporters(sb);
            int expectedTotal = ExpectedWavPaths.Length + DirectNewSfxPaths.Length;

            // 2. Build/Update Resources ScorchedAudioCatalog.asset
            ScorchedAudioCatalogSO catalog = BuildOrUpdateAudioCatalog();
            int catalogCount = catalog.BuildLookup(true).Count;
            sb.AppendLine($"[CATALOG] Validated {catalogCount}/{expectedTotal} catalog entries at {CatalogAssetPath}");

            // 3. Wire Prefabs (ScorchedPlayer.prefab, Player.prefab, ExtractionPad.prefab)
            WirePlayerPrefab("Assets/Prefabs/ScorchedPlayer.prefab", catalog, sb);
            WirePlayerPrefab("Assets/Prefabs/Player.prefab", catalog, sb);
            WireExtractionPadPrefab("Assets/Prefabs/Environment/ExtractionPad/ExtractionPad.prefab", catalog, sb);

            // 4. Wire Level 0 - Test Environment.unity
            WireScene(Level0ScenePath, catalog, isMainMenu: false, sb);

            // 5. Wire MainMenu.unity (and leave it open cleanly)
            WireScene(MainMenuScenePath, catalog, isMainMenu: true, sb);

            AssetDatabase.SaveAssets();
            sb.AppendLine($"=== SETUP COMPLETE (ValidClips={validClips}/{expectedTotal}, Catalog={catalogCount}) ===");

            Directory.CreateDirectory(Path.GetDirectoryName(ResultFilePath));
            File.WriteAllText(ResultFilePath, sb.ToString());
            Debug.Log(sb.ToString());

            if (validClips != expectedTotal)
            {
                throw new Exception($"Audio setup missing clips ({validClips}/{expectedTotal})!\n{sb}");
            }
        }

        [MenuItem("SCORCHED/Audio/Extract Slices From New SFX")]
        public static void ExtractSlicesFromNewSfxMenu()
        {
            var sb = new StringBuilder();
            ExtractSlicesFromNewSfx(sb);
            AssetDatabase.Refresh(ImportAssetOptions.ForceSynchronousImport);
            Debug.Log(sb.ToString());
        }

        private static void ExtractSlicesFromNewSfx(StringBuilder sb)
        {
            // Temporarily ensure DecompressOnLoad on sliced MP3s if needed so GetData reads uncompressed samples cleanly
            string[] sliceSourcePaths =
            {
                "Assets/Audio/New SFX/FiringSFX.wav",
                "Assets/Audio/New SFX/Reload.wav",
                "Assets/Audio/New SFX/Critical_Condition_SFX.mp3",
                "Assets/Audio/New SFX/BreathingSounds.mp3",
                "Assets/Audio/New SFX/Jumping.mp3",
                "Assets/Audio/New SFX/Player Death Sounds.mp3",
                "Assets/Audio/New SFX/Walking.mp3"
            };
            for (int i = 0; i < sliceSourcePaths.Length; i++)
            {
                var imp = AssetImporter.GetAtPath(sliceSourcePaths[i]) as AudioImporter;
                if (imp != null && imp.defaultSampleSettings.loadType != AudioClipLoadType.DecompressOnLoad)
                {
                    var s = imp.defaultSampleSettings;
                    s.loadType = AudioClipLoadType.DecompressOnLoad;
                    s.preloadAudioData = true;
                    imp.defaultSampleSettings = s;
                    imp.SaveAndReimport();
                }
            }

            // 1. FiringSFX.wav -> 4 crisp single AK-47 shots
            var firingClip = AssetDatabase.LoadAssetAtPath<AudioClip>("Assets/Audio/New SFX/FiringSFX.wav");
            if (firingClip != null)
            {
                (float a, float b)[] fireSegs = { (0.06f, 0.52f), (0.55f, 0.94f), (0.97f, 1.25f), (1.27f, 1.56f) };
                for (int i = 0; i < 4; i++)
                {
                    float[] mono = ExtractMonoSlice(firingClip, fireSegs[i].a, fireSegs[i].b, snapStartToValley: false, snapEndToValley: false);
                    ApplyFadeAndNormalize(mono, firingClip.frequency, 2f, 16f, 0.90f);
                    WriteMonoWav($"Assets/Audio/SFX/Combat/sfx_ak47_fire_0{i + 1}.wav", mono, firingClip.frequency);
                }
                sb.AppendLine("[SLICE] FiringSFX.wav -> 4 single AK-47 shots (sfx_ak47_fire_01..04)");
            }

            // 2. Reload.wav -> Assemble real recorded mag-release + mag-out + mag-lock + bolt-rack into 2.15s sfx_ak47_reload.wav
            var reloadClip = AssetDatabase.LoadAssetAtPath<AudioClip>("Assets/Audio/New SFX/Reload.wav");
            if (reloadClip != null)
            {
                int sr = reloadClip.frequency;
                float[] assembled = new float[Mathf.RoundToInt(2.15f * sr)];
                (float srcA, float srcB, float dstOffset, float gain)[] stages =
                {
                    (7.64f, 8.05f, 0.02f, 0.95f),  // mag release click
                    (8.67f, 9.02f, 0.42f, 0.90f),  // mag clear clack
                    (9.35f, 9.86f, 0.86f, 0.95f),  // mag lock click
                    (11.37f, 12.02f, 1.44f, 1.00f) // charging handle pull/rack
                };
                for (int i = 0; i < stages.Length; i++)
                {
                    float[] seg = ExtractMonoSlice(reloadClip, stages[i].srcA, stages[i].srcB, false, false);
                    ApplyFadeAndNormalize(seg, sr, 3f, 18f, 0.85f * stages[i].gain);
                    int dstIdx = Mathf.RoundToInt(stages[i].dstOffset * sr);
                    for (int k = 0; k < seg.Length && dstIdx + k < assembled.Length; k++)
                    {
                        assembled[dstIdx + k] = Mathf.Clamp(assembled[dstIdx + k] + seg[k], -0.98f, 0.98f);
                    }
                }
                ApplyFadeAndNormalize(assembled, sr, 2f, 20f, 0.88f);
                WriteMonoWav("Assets/Audio/SFX/Combat/sfx_ak47_reload.wav", assembled, sr);
                sb.AppendLine("[SLICE] Reload.wav -> 2.15s mechanical reload sequence (sfx_ak47_reload)");
            }

            // 3. Critical_Condition_SFX.mp3 -> Tight 3.72s urgent heartbeat loop (avoids 15s flatline fade)
            var critClip = AssetDatabase.LoadAssetAtPath<AudioClip>("Assets/Audio/New SFX/Critical_Condition_SFX.mp3");
            if (critClip != null)
            {
                int sr = critClip.frequency;
                float[] hb = ExtractMonoSlice(critClip, 0.00f, 3.72f, false, false);
                hb = MakeSeamlessLoop(hb, sr, 0.18f);
                ApplyFadeAndNormalize(hb, sr, 0f, 0f, 0.88f);
                WriteMonoWav("Assets/Audio/SFX/Combat/sfx_critical_down_heartbeat_loop.wav", hb, sr);
                sb.AppendLine("[SLICE] Critical_Condition_SFX.mp3 -> seamless heartbeat loop (sfx_critical_down_heartbeat_loop)");
            }

            // 4. BreathingSounds.mp3 -> Calm idle loop (0.38..4.58s) + Intense sprint panting loop (32.42..36.38s)
            var breathClip = AssetDatabase.LoadAssetAtPath<AudioClip>("Assets/Audio/New SFX/BreathingSounds.mp3");
            if (breathClip != null)
            {
                int sr = breathClip.frequency;
                float[] idle = ExtractMonoSlice(breathClip, 0.38f, 4.58f, false, false);
                idle = MakeSeamlessLoop(idle, sr, 0.25f);
                ApplyFadeAndNormalize(idle, sr, 0f, 0f, 0.45f);
                WriteMonoWav("Assets/Audio/SFX/Movement/sfx_breath_idle_loop.wav", idle, sr);

                float[] run = ExtractMonoSlice(breathClip, 32.42f, 36.38f, false, false);
                run = MakeSeamlessLoop(run, sr, 0.22f);
                ApplyFadeAndNormalize(run, sr, 0f, 0f, 0.78f);
                WriteMonoWav("Assets/Audio/SFX/Movement/sfx_breath_run_loop.wav", run, sr);
                sb.AppendLine("[SLICE] BreathingSounds.mp3 -> idle & running breathing loops");
            }

            // 5. Jumping.mp3 -> Trim 0.86s dead air -> crisp 0.44s jump launch
            var jumpClip = AssetDatabase.LoadAssetAtPath<AudioClip>("Assets/Audio/New SFX/Jumping.mp3");
            if (jumpClip != null)
            {
                int sr = jumpClip.frequency;
                float[] jmp = ExtractMonoSlice(jumpClip, 0.86f, 1.30f, false, false);
                ApplyFadeAndNormalize(jmp, sr, 2f, 16f, 0.86f);
                WriteMonoWav("Assets/Audio/SFX/Movement/sfx_jump_launch.wav", jmp, sr);
                sb.AppendLine("[SLICE] Jumping.mp3 -> jump launch (sfx_jump_launch)");
            }

            // 6. Player Death Sounds.mp3 -> 4 distinct death variants without initial silence
            var deathClip = AssetDatabase.LoadAssetAtPath<AudioClip>("Assets/Audio/New SFX/Player Death Sounds.mp3");
            if (deathClip != null)
            {
                int sr = deathClip.frequency;
                (float a, float b)[] deathSegs = { (0.45f, 1.36f), (1.95f, 3.80f), (4.45f, 5.55f), (6.05f, 7.10f) };
                for (int i = 0; i < 4; i++)
                {
                    float[] seg = ExtractMonoSlice(deathClip, deathSegs[i].a, deathSegs[i].b, false, false);
                    ApplyFadeAndNormalize(seg, sr, 4f, 24f, 0.88f);
                    string outPath = $"Assets/Audio/SFX/Combat/sfx_player_death_0{i + 1}.wav";
                    WriteMonoWav(outPath, seg, sr);
                    if (i == 0)
                    {
                        WriteMonoWav("Assets/Audio/SFX/Combat/sfx_player_death.wav", seg, sr);
                    }
                }
                sb.AppendLine("[SLICE] Player Death Sounds.mp3 -> 4 death variations (sfx_player_death_01..04)");
            }

            // 7. Walking.mp3 -> Extract 8 individual step hits for Dry Walk / Run / Crouch / Enemy Steps (keeping Monsoon Mud & Flood splashes)
            var walkClip = AssetDatabase.LoadAssetAtPath<AudioClip>("Assets/Audio/New SFX/Walking.mp3");
            if (walkClip != null)
            {
                int sr = walkClip.frequency;
                (float a, float b)[] walkSegs = { (0.19f, 0.47f), (0.52f, 0.80f), (0.84f, 1.11f), (1.14f, 1.43f) };
                (float a, float b)[] runSegs = { (1.46f, 1.74f), (1.77f, 2.04f), (2.07f, 2.35f), (2.37f, 2.66f) };
                for (int i = 0; i < 4; i++)
                {
                    float[] wStep = ExtractMonoSlice(walkClip, walkSegs[i].a, walkSegs[i].b, true, true);
                    ApplyFadeAndNormalize(wStep, sr, 4f, 18f, 0.82f);
                    WriteMonoWav($"Assets/Audio/SFX/Movement/sfx_walk_drought_dry_0{i + 1}.wav", wStep, sr);

                    float[] cStep = (float[])wStep.Clone();
                    ApplySimpleLowPass(cStep, 0.35f, 0.62f);
                    WriteMonoWav($"Assets/Audio/SFX/Movement/sfx_crouch_run_drought_dry_0{i + 1}.wav", cStep, sr);

                    float[] rStep = ExtractMonoSlice(walkClip, runSegs[i].a, runSegs[i].b, true, true);
                    ApplyFadeAndNormalize(rStep, sr, 2f, 16f, 0.88f);
                    WriteMonoWav($"Assets/Audio/SFX/Movement/sfx_run_drought_dry_0{i + 1}.wav", rStep, sr);

                    float[] eStep = (float[])rStep.Clone();
                    ApplyFadeAndNormalize(eStep, sr, 2f, 14f, 0.92f);
                    WriteMonoWav($"Assets/Audio/SFX/Movement/sfx_enemy_step_drought_dry_0{i + 1}.wav", eStep, sr);
                }
                sb.AppendLine("[SLICE] Walking.mp3 -> dry walk/run/crouch/enemy footstep sets");
            }
        }

        private static float[] ExtractMonoSlice(AudioClip clip, float startSec, float endSec, bool snapStartToValley, bool snapEndToValley)
        {
            int sr = clip.frequency;
            int ch = clip.channels;
            int total = clip.samples;
            int s0 = Mathf.Clamp(Mathf.RoundToInt(startSec * sr), 0, total - 1);
            int s1 = Mathf.Clamp(Mathf.RoundToInt(endSec * sr), s0 + 1, total);

            int padFrames = snapStartToValley || snapEndToValley ? Mathf.RoundToInt(0.06f * sr) : 0;
            int readStart = Mathf.Max(0, s0 - padFrames);
            int readEnd = Mathf.Min(total, s1 + padFrames);
            int readFrames = readEnd - readStart;

            float[] raw = new float[readFrames * ch];
            clip.GetData(raw, readStart);

            float[] mono = new float[readFrames];
            for (int f = 0; f < readFrames; f++)
            {
                float sum = 0f;
                for (int c = 0; c < ch; c++) sum += raw[f * ch + c];
                mono[f] = sum / ch;
            }

            int localStart = s0 - readStart;
            int localEnd = s1 - readStart;
            if (snapStartToValley) localStart = FindQuietValley(mono, localStart, Mathf.RoundToInt(0.045f * sr));
            if (snapEndToValley) localEnd = FindQuietValley(mono, localEnd, Mathf.RoundToInt(0.045f * sr));
            if (localEnd <= localStart + sr / 40) localEnd = Mathf.Min(mono.Length, localStart + sr / 5);

            int len = localEnd - localStart;
            float[] outArr = new float[len];
            Array.Copy(mono, localStart, outArr, 0, len);
            return outArr;
        }

        private static int FindQuietValley(float[] mono, int centerIdx, int radius)
        {
            int lo = Mathf.Max(4, centerIdx - radius);
            int hi = Mathf.Min(mono.Length - 5, centerIdx + radius);
            int bestIdx = Mathf.Clamp(centerIdx, 0, mono.Length - 1);
            float bestEnergy = float.MaxValue;
            for (int i = lo; i <= hi; i += 4)
            {
                float e = 0f;
                for (int j = -4; j <= 4; j++) e += Mathf.Abs(mono[i + j]);
                if (e < bestEnergy)
                {
                    bestEnergy = e;
                    bestIdx = i;
                }
            }
            return bestIdx;
        }

        private static float[] MakeSeamlessLoop(float[] mono, int sr, float xfSec)
        {
            int xf = Mathf.Min(mono.Length / 4, Mathf.RoundToInt(xfSec * sr));
            int outLen = mono.Length - xf;
            if (outLen <= xf) return mono;

            float[] res = new float[outLen];
            Array.Copy(mono, 0, res, 0, outLen);
            for (int i = 0; i < xf; i++)
            {
                float t = i / (float)xf;
                float gHead = Mathf.Sin(t * Mathf.PI * 0.5f);
                float gTail = Mathf.Cos(t * Mathf.PI * 0.5f);
                res[i] = res[i] * gHead + mono[outLen + i] * gTail;
            }
            return res;
        }

        private static void ApplyFadeAndNormalize(float[] samples, int sr, float fadeInMs, float fadeOutMs, float targetPeak)
        {
            if (samples == null || samples.Length == 0) return;
            float pk = 0f;
            for (int i = 0; i < samples.Length; i++)
            {
                float a = Mathf.Abs(samples[i]);
                if (a > pk) pk = a;
            }
            float scale = pk > 0.0001f ? (targetPeak / pk) : 1f;
            for (int i = 0; i < samples.Length; i++) samples[i] *= scale;

            int fi = Mathf.Min(samples.Length / 4, Mathf.RoundToInt(fadeInMs * 0.001f * sr));
            int fo = Mathf.Min(samples.Length / 3, Mathf.RoundToInt(fadeOutMs * 0.001f * sr));
            for (int i = 0; i < fi; i++) samples[i] *= i / (float)Mathf.Max(1, fi);
            for (int i = 0; i < fo; i++) samples[samples.Length - 1 - i] *= i / (float)Mathf.Max(1, fo);
        }

        private static void ApplySimpleLowPass(float[] samples, float alpha, float gain)
        {
            float y = 0f;
            for (int i = 0; i < samples.Length; i++)
            {
                y += alpha * (samples[i] - y);
                samples[i] = y * gain;
            }
        }

        private static void WriteMonoWav(string assetPath, float[] samples, int sr)
        {
            string fullPath = Path.GetFullPath(assetPath);
            Directory.CreateDirectory(Path.GetDirectoryName(fullPath));
            using (var fs = new FileStream(fullPath, FileMode.Create, FileAccess.Write))
            using (var bw = new BinaryWriter(fs))
            {
                int dataBytes = samples.Length * 2;
                bw.Write(Encoding.ASCII.GetBytes("RIFF"));
                bw.Write(36 + dataBytes);
                bw.Write(Encoding.ASCII.GetBytes("WAVE"));
                bw.Write(Encoding.ASCII.GetBytes("fmt "));
                bw.Write(16);
                bw.Write((short)1);  // PCM
                bw.Write((short)1);  // Mono
                bw.Write(sr);
                bw.Write(sr * 2);
                bw.Write((short)2);
                bw.Write((short)16);
                bw.Write(Encoding.ASCII.GetBytes("data"));
                bw.Write(dataBytes);
                for (int i = 0; i < samples.Length; i++)
                {
                    short v = (short)Mathf.Clamp(Mathf.RoundToInt(samples[i] * 32767f), -32767, 32767);
                    bw.Write(v);
                }
            }
        }

        public static void StartPlayModeAudioVerification()
        {
            if (EditorSceneManager.GetActiveScene().path != MainMenuScenePath)
            {
                EditorSceneManager.OpenScene(MainMenuScenePath, OpenSceneMode.Single);
            }

            SessionState.SetBool(PrefRunAudioVerify, true);
            if (!EditorApplication.isPlaying)
            {
                EditorApplication.isPlaying = true;
            }
        }

        private static int ConfigureAndValidateImporters(StringBuilder sb)
        {
            int validCount = 0;

            for (int i = 0; i < ExpectedWavPaths.Length; i++)
            {
                string path = ExpectedWavPaths[i];
                var importer = AssetImporter.GetAtPath(path) as AudioImporter;
                if (importer == null)
                {
                    sb.AppendLine($"[MISSING IMPORTER] {path}");
                    continue;
                }

                bool isAmbient = path.Contains("/Ambient/");
                bool isLoop = isAmbient || path.Contains("_loop");
                bool dirty = false;

                if (!importer.loadInBackground)
                {
                    importer.loadInBackground = true;
                    dirty = true;
                }

                if (importer.forceToMono != !isAmbient)
                {
                    importer.forceToMono = !isAmbient;
                    dirty = true;
                }

                var sampleSettings = importer.defaultSampleSettings;
                AudioClipLoadType targetLoadType = isLoop ? AudioClipLoadType.CompressedInMemory : AudioClipLoadType.DecompressOnLoad;
                AudioCompressionFormat targetFormat = isLoop ? AudioCompressionFormat.Vorbis : AudioCompressionFormat.PCM;
                if (sampleSettings.loadType != targetLoadType ||
                    sampleSettings.compressionFormat != targetFormat ||
                    sampleSettings.preloadAudioData != true)
                {
                    sampleSettings.loadType = targetLoadType;
                    sampleSettings.compressionFormat = targetFormat;
                    sampleSettings.quality = 0.90f;
                    sampleSettings.preloadAudioData = true;
                    importer.defaultSampleSettings = sampleSettings;
                    dirty = true;
                }

                if (dirty)
                {
                    importer.SaveAndReimport();
                }

                var clip = AssetDatabase.LoadAssetAtPath<AudioClip>(path);
                if (clip != null && clip.samples > 0 && clip.length > 0.01f)
                {
                    validCount++;
                }
                else
                {
                    sb.AppendLine($"[INVALID CLIP DATA] {path}");
                }
            }

            // Configure and validate direct New SFX MP3s (Drink, Pickup, Streaming MainMenu BGM)
            for (int i = 0; i < DirectNewSfxPaths.Length; i++)
            {
                string path = DirectNewSfxPaths[i];
                var importer = AssetImporter.GetAtPath(path) as AudioImporter;
                if (importer == null)
                {
                    sb.AppendLine($"[MISSING IMPORTER] {path}");
                    continue;
                }

                bool isMusic = path.Contains("MainMenu BG");
                bool dirty = false;
                if (!importer.loadInBackground)
                {
                    importer.loadInBackground = true;
                    dirty = true;
                }
                if (importer.forceToMono != !isMusic)
                {
                    importer.forceToMono = !isMusic;
                    dirty = true;
                }
                var sampleSettings = importer.defaultSampleSettings;
                AudioClipLoadType targetLoadType = isMusic ? AudioClipLoadType.Streaming : AudioClipLoadType.DecompressOnLoad;
                AudioCompressionFormat targetFormat = isMusic ? AudioCompressionFormat.Vorbis : AudioCompressionFormat.PCM;
                if (sampleSettings.loadType != targetLoadType ||
                    sampleSettings.compressionFormat != targetFormat ||
                    sampleSettings.preloadAudioData != true)
                {
                    sampleSettings.loadType = targetLoadType;
                    sampleSettings.compressionFormat = targetFormat;
                    sampleSettings.quality = 0.85f;
                    sampleSettings.preloadAudioData = true;
                    importer.defaultSampleSettings = sampleSettings;
                    dirty = true;
                }
                if (dirty) importer.SaveAndReimport();

                var clip = AssetDatabase.LoadAssetAtPath<AudioClip>(path);
                if (clip != null && clip.samples > 0 && clip.length > 0.01f)
                {
                    validCount++;
                }
                else
                {
                    sb.AppendLine($"[INVALID CLIP DATA] {path}");
                }
            }

            sb.AppendLine($"[AUDIO AUDIT] {validCount}/{ExpectedWavPaths.Length + DirectNewSfxPaths.Length} clips valid (loadInBackground=true)");
            return validCount;
        }

        private static ScorchedAudioCatalogSO BuildOrUpdateAudioCatalog()
        {
            string dir = Path.GetDirectoryName(CatalogAssetPath);
            if (!Directory.Exists(dir)) Directory.CreateDirectory(dir);

            var catalog = AssetDatabase.LoadAssetAtPath<ScorchedAudioCatalogSO>(CatalogAssetPath);
            if (catalog == null)
            {
                catalog = ScriptableObject.CreateInstance<ScorchedAudioCatalogSO>();
                AssetDatabase.CreateAsset(catalog, CatalogAssetPath);
            }

            for (int i = 0; i < 4; i++)
            {
                catalog.droughtWalkSteps[i] = LoadClip($"Movement/sfx_walk_drought_dry_0{i + 1}.wav");
                catalog.droughtRunSteps[i] = LoadClip($"Movement/sfx_run_drought_dry_0{i + 1}.wav");
                catalog.droughtCrouchRunSteps[i] = LoadClip($"Movement/sfx_crouch_run_drought_dry_0{i + 1}.wav");
                catalog.droughtEnemySteps[i] = LoadClip($"Movement/sfx_enemy_step_drought_dry_0{i + 1}.wav");

                catalog.monsoonMudWalkSteps[i] = LoadClip($"Movement/sfx_walk_monsoon_mud_0{i + 1}.wav");
                catalog.monsoonMudRunSteps[i] = LoadClip($"Movement/sfx_run_monsoon_mud_0{i + 1}.wav");
                catalog.monsoonMudCrouchRunSteps[i] = LoadClip($"Movement/sfx_crouch_run_monsoon_mud_0{i + 1}.wav");
                catalog.monsoonMudEnemySteps[i] = LoadClip($"Movement/sfx_enemy_step_monsoon_mud_0{i + 1}.wav");

                catalog.floodWadeWalkSteps[i] = LoadClip($"Movement/sfx_walk_flood_wade_0{i + 1}.wav");
                catalog.floodChurnRunSteps[i] = LoadClip($"Movement/sfx_run_flood_churn_0{i + 1}.wav");
                catalog.floodSloshCrouchSteps[i] = LoadClip($"Movement/sfx_crouch_flood_slosh_0{i + 1}.wav");
                catalog.floodSplashEnemySteps[i] = LoadClip($"Movement/sfx_enemy_step_flood_splash_0{i + 1}.wav");
            }

            catalog.stanceStandToCrouch = LoadClip("Movement/sfx_stance_stand_to_crouch.wav");
            catalog.jumpLaunch = LoadClip("Movement/sfx_jump_launch.wav");
            catalog.jumpLandDry = LoadClip("Movement/sfx_jump_land_dry.wav");
            catalog.jumpLandWetSplash = LoadClip("Movement/sfx_jump_land_wet_splash.wav");

            catalog.extractionBeaconHumLoop = LoadClip("Extraction/sfx_extraction_beacon_hum_loop.wav");
            catalog.extractionTerminalOpen = LoadClip("Extraction/sfx_extraction_terminal_open.wav");
            catalog.extractionDeliverItem = LoadClip("Extraction/sfx_extraction_deliver_item.wav");
            catalog.extractionPadCooldownLock = LoadClip("Extraction/sfx_extraction_pad_cooldown_lock.wav");

            catalog.switchFood = LoadClip("Equipment/sfx_switch_food.wav");
            catalog.switchWater = LoadClip("Equipment/sfx_switch_water.wav");
            catalog.switchBandage = LoadClip("Equipment/sfx_switch_bandage.wav");
            catalog.switchGunAK47 = LoadClip("Equipment/sfx_switch_gun_ak47.wav");
            catalog.switchKnife = LoadClip("Equipment/sfx_switch_knife.wav");

            catalog.ak47Reload = LoadClip("Combat/sfx_ak47_reload.wav");
            for (int i = 0; i < 4; i++)
            {
                catalog.ak47FireShots[i] = LoadClip($"Combat/sfx_ak47_fire_0{i + 1}.wav");
                catalog.playerDeaths[i] = LoadClip($"Combat/sfx_player_death_0{i + 1}.wav");
            }
            catalog.bulletHitSelf = LoadClip("Combat/sfx_bullet_hit_self.wav");
            catalog.bulletHitEnemy = LoadClip("Combat/sfx_bullet_hit_enemy.wav");
            catalog.beingStabbed = LoadClip("Combat/sfx_being_stabbed.wav");
            catalog.criticalDownEnter = LoadClip("Combat/sfx_critical_down_enter.wav");
            catalog.criticalDownHeartbeatLoop = LoadClip("Combat/sfx_critical_down_heartbeat_loop.wav");
            catalog.playerDeath = LoadClip("Combat/sfx_player_death.wav");
            catalog.breathIdleLoop = LoadClip("Movement/sfx_breath_idle_loop.wav");
            catalog.breathRunLoop = LoadClip("Movement/sfx_breath_run_loop.wav");
            catalog.itemCrafting = LoadClip("Combat/sfx_item_crafting.wav");
            catalog.drinkWater = AssetDatabase.LoadAssetAtPath<AudioClip>("Assets/Audio/New SFX/DrinkSFX.mp3");
            catalog.itemPickup = AssetDatabase.LoadAssetAtPath<AudioClip>("Assets/Audio/New SFX/Item_PickupSFX.mp3");

            catalog.ambSolarDroughtLoop = LoadClip("Ambient/amb_solar_drought_loop.wav");
            catalog.ambMonsoonDelugeLoop = LoadClip("Ambient/amb_monsoon_deluge_loop.wav");
            catalog.mainMenuBgMusic = AssetDatabase.LoadAssetAtPath<AudioClip>("Assets/Audio/New SFX/MainMenu BG.mp3");

            catalog.uiButtonHover = LoadClip("UI/sfx_ui_button_hover.wav");
            catalog.uiButtonClick = LoadClip("UI/sfx_ui_button_click.wav");
            catalog.uiRoomCreation = LoadClip("UI/sfx_ui_room_creation.wav");

            EditorUtility.SetDirty(catalog);
            AssetDatabase.SaveAssets();
            return catalog;
        }

        private static AudioClip LoadClip(string relPath) =>
            AssetDatabase.LoadAssetAtPath<AudioClip>($"Assets/Audio/SFX/{relPath}");

        private static void WirePlayerPrefab(string prefabPath, ScorchedAudioCatalogSO catalog, StringBuilder sb)
        {
            if (!File.Exists(prefabPath)) return;

            var root = PrefabUtility.LoadPrefabContents(prefabPath);
            try
            {
                WirePlayerObject(root, catalog);
                PrefabUtility.SaveAsPrefabAsset(root, prefabPath);
                sb.AppendLine($"[PREFAB] Wired PlayerAudioController + 3D/Heartbeat AudioSources on {prefabPath}");
            }
            finally
            {
                PrefabUtility.UnloadPrefabContents(root);
            }
        }

        private static void WirePlayerObject(GameObject root, ScorchedAudioCatalogSO catalog)
        {
            var audioCtrl = root.GetComponent<PlayerAudioController>();
            if (audioCtrl == null) audioCtrl = root.AddComponent<PlayerAudioController>();
            audioCtrl.EnsureAudioSources();

            var src3dTr = root.transform.Find("FootstepAndCombat3DSource");
            var srcFireTr = root.transform.Find("WeaponFire3DSource");
            var srcHbTr = root.transform.Find("CriticalHeartbeatSource");
            var srcBreathIdleTr = root.transform.Find("BreathIdleLoopSource");
            var srcBreathRunTr = root.transform.Find("BreathRunLoopSource");

            AudioSource src3d = src3dTr != null ? src3dTr.GetComponent<AudioSource>() : null;
            AudioSource srcFire = srcFireTr != null ? srcFireTr.GetComponent<AudioSource>() : null;
            AudioSource srcHb = srcHbTr != null ? srcHbTr.GetComponent<AudioSource>() : null;
            AudioSource srcBreathIdle = srcBreathIdleTr != null ? srcBreathIdleTr.GetComponent<AudioSource>() : null;
            AudioSource srcBreathRun = srcBreathRunTr != null ? srcBreathRunTr.GetComponent<AudioSource>() : null;

            if (src3d != null)
            {
                src3d.playOnAwake = false;
                src3d.loop = false;
                src3d.spatialBlend = 1.0f;
                src3d.rolloffMode = AudioRolloffMode.Linear;
                src3d.minDistance = 2.5f;
                src3d.maxDistance = 32.0f;
                EditorUtility.SetDirty(src3d);
            }

            if (srcFire != null)
            {
                srcFire.playOnAwake = false;
                srcFire.loop = false;
                srcFire.spatialBlend = 1.0f;
                srcFire.rolloffMode = AudioRolloffMode.Logarithmic;
                srcFire.minDistance = 3.5f;
                srcFire.maxDistance = 68.0f;
                EditorUtility.SetDirty(srcFire);
            }

            if (srcHb != null)
            {
                srcHb.playOnAwake = false;
                srcHb.loop = true;
                srcHb.spatialBlend = 0.0f;
                srcHb.clip = catalog.criticalDownHeartbeatLoop;
                EditorUtility.SetDirty(srcHb);
            }

            if (srcBreathIdle != null)
            {
                srcBreathIdle.playOnAwake = false;
                srcBreathIdle.loop = true;
                srcBreathIdle.spatialBlend = 0.0f;
                srcBreathIdle.volume = 0f;
                srcBreathIdle.clip = catalog.breathIdleLoop;
                EditorUtility.SetDirty(srcBreathIdle);
            }

            if (srcBreathRun != null)
            {
                srcBreathRun.playOnAwake = false;
                srcBreathRun.loop = true;
                srcBreathRun.spatialBlend = 0.0f;
                srcBreathRun.volume = 0f;
                srcBreathRun.clip = catalog.breathRunLoop;
                EditorUtility.SetDirty(srcBreathRun);
            }

            var so = new SerializedObject(audioCtrl);
            so.FindProperty("_footstepAndCombat3DSource").objectReferenceValue = src3d;
            so.FindProperty("_weaponFire3DSource").objectReferenceValue = srcFire;
            so.FindProperty("_criticalHeartbeatSource").objectReferenceValue = srcHb;
            so.FindProperty("_breathIdleSource").objectReferenceValue = srcBreathIdle;
            so.FindProperty("_breathRunSource").objectReferenceValue = srcBreathRun;
            AssignClipArray(so.FindProperty("_droughtWalkSteps"), catalog.droughtWalkSteps);
            AssignClipArray(so.FindProperty("_droughtRunSteps"), catalog.droughtRunSteps);
            AssignClipArray(so.FindProperty("_droughtCrouchRunSteps"), catalog.droughtCrouchRunSteps);
            AssignClipArray(so.FindProperty("_droughtEnemySteps"), catalog.droughtEnemySteps);
            AssignClipArray(so.FindProperty("_monsoonMudWalkSteps"), catalog.monsoonMudWalkSteps);
            AssignClipArray(so.FindProperty("_monsoonMudRunSteps"), catalog.monsoonMudRunSteps);
            AssignClipArray(so.FindProperty("_monsoonMudCrouchRunSteps"), catalog.monsoonMudCrouchRunSteps);
            AssignClipArray(so.FindProperty("_monsoonMudEnemySteps"), catalog.monsoonMudEnemySteps);
            AssignClipArray(so.FindProperty("_floodWadeWalkSteps"), catalog.floodWadeWalkSteps);
            AssignClipArray(so.FindProperty("_floodChurnRunSteps"), catalog.floodChurnRunSteps);
            AssignClipArray(so.FindProperty("_floodSloshCrouchSteps"), catalog.floodSloshCrouchSteps);
            AssignClipArray(so.FindProperty("_floodSplashEnemySteps"), catalog.floodSplashEnemySteps);

            so.FindProperty("_stanceStandToCrouch").objectReferenceValue = catalog.stanceStandToCrouch;
            so.FindProperty("_jumpLaunch").objectReferenceValue = catalog.jumpLaunch;
            so.FindProperty("_jumpLandDry").objectReferenceValue = catalog.jumpLandDry;
            so.FindProperty("_jumpLandWetSplash").objectReferenceValue = catalog.jumpLandWetSplash;
            so.FindProperty("_ak47Reload").objectReferenceValue = catalog.ak47Reload;
            AssignClipArray(so.FindProperty("_ak47FireShots"), catalog.ak47FireShots);
            so.FindProperty("_bulletHitSelf").objectReferenceValue = catalog.bulletHitSelf;
            so.FindProperty("_bulletHitEnemy").objectReferenceValue = catalog.bulletHitEnemy;
            so.FindProperty("_beingStabbed").objectReferenceValue = catalog.beingStabbed;
            so.FindProperty("_criticalDownEnter").objectReferenceValue = catalog.criticalDownEnter;
            so.FindProperty("_criticalDownHeartbeatLoop").objectReferenceValue = catalog.criticalDownHeartbeatLoop;
            so.FindProperty("_playerDeath").objectReferenceValue = catalog.playerDeath;
            AssignClipArray(so.FindProperty("_playerDeaths"), catalog.playerDeaths);
            so.FindProperty("_breathIdleLoop").objectReferenceValue = catalog.breathIdleLoop;
            so.FindProperty("_breathRunLoop").objectReferenceValue = catalog.breathRunLoop;
            so.ApplyModifiedPropertiesWithoutUndo();
            EditorUtility.SetDirty(audioCtrl);
        }

        private static void WireExtractionPadPrefab(string prefabPath, ScorchedAudioCatalogSO catalog, StringBuilder sb)
        {
            if (!File.Exists(prefabPath)) return;

            var root = PrefabUtility.LoadPrefabContents(prefabPath);
            try
            {
                WireExtractionPadObject(root, catalog);
                PrefabUtility.SaveAsPrefabAsset(root, prefabPath);
                sb.AppendLine($"[PREFAB] Wired ExtractionPad 3D beacon/delivery/lock audio on {prefabPath}");
            }
            finally
            {
                PrefabUtility.UnloadPrefabContents(root);
            }
        }

        private static int WireExtractionPadObject(GameObject root, ScorchedAudioCatalogSO catalog)
        {
            var pads = root.GetComponentsInChildren<ExtractionPadInteractable>(true);
            for (int i = 0; i < pads.Length; i++)
            {
                var pad = pads[i];
                if (pad == null) continue;
                pad.EnsureAudioSources();

                Transform beaconTr = pad.transform.Find("PadBeaconLoopSource");
                Transform oneShotTr = pad.transform.Find("PadOneShotSource");
                AudioSource beaconSrc = beaconTr != null ? beaconTr.GetComponent<AudioSource>() : null;
                AudioSource oneShotSrc = oneShotTr != null ? oneShotTr.GetComponent<AudioSource>() : null;

                var so = new SerializedObject(pad);
                so.FindProperty("_padBeaconLoopSource").objectReferenceValue = beaconSrc;
                so.FindProperty("_padOneShotSource").objectReferenceValue = oneShotSrc;
                so.FindProperty("_beaconHumLoopClip").objectReferenceValue = catalog.extractionBeaconHumLoop;
                so.FindProperty("_deliverItemClip").objectReferenceValue = catalog.extractionDeliverItem;
                so.FindProperty("_cooldownLockClip").objectReferenceValue = catalog.extractionPadCooldownLock;
                so.ApplyModifiedPropertiesWithoutUndo();
                EditorUtility.SetDirty(pad);
                if (beaconSrc != null) EditorUtility.SetDirty(beaconSrc);
                if (oneShotSrc != null) EditorUtility.SetDirty(oneShotSrc);
            }
            return pads.Length;
        }

        private static void WireScene(string scenePath, ScorchedAudioCatalogSO catalog, bool isMainMenu, StringBuilder sb)
        {
            var scene = EditorSceneManager.OpenScene(scenePath, OpenSceneMode.Single);
            if (!scene.IsValid())
            {
                throw new Exception($"Failed to open scene: {scenePath}");
            }

            var mgr = UnityEngine.Object.FindAnyObjectByType<ScorchedAudioManager>();
            if (mgr == null)
            {
                var go = new GameObject("ScorchedAudioManager");
                mgr = go.AddComponent<ScorchedAudioManager>();
            }

            var binder = mgr.GetComponent<ScorchedUIAudioAutoBinder>();
            if (binder == null) binder = UnityEngine.Object.FindAnyObjectByType<ScorchedUIAudioAutoBinder>();
            if (binder == null) binder = mgr.gameObject.AddComponent<ScorchedUIAudioAutoBinder>();

            var so = new SerializedObject(mgr);
            so.FindProperty("_catalog").objectReferenceValue = catalog;
            AssignClipArray(so.FindProperty("_droughtWalkSteps"), catalog.droughtWalkSteps);
            AssignClipArray(so.FindProperty("_droughtRunSteps"), catalog.droughtRunSteps);
            AssignClipArray(so.FindProperty("_droughtCrouchRunSteps"), catalog.droughtCrouchRunSteps);
            AssignClipArray(so.FindProperty("_droughtEnemySteps"), catalog.droughtEnemySteps);
            AssignClipArray(so.FindProperty("_monsoonMudWalkSteps"), catalog.monsoonMudWalkSteps);
            AssignClipArray(so.FindProperty("_monsoonMudRunSteps"), catalog.monsoonMudRunSteps);
            AssignClipArray(so.FindProperty("_monsoonMudCrouchRunSteps"), catalog.monsoonMudCrouchRunSteps);
            AssignClipArray(so.FindProperty("_monsoonMudEnemySteps"), catalog.monsoonMudEnemySteps);
            AssignClipArray(so.FindProperty("_floodWadeWalkSteps"), catalog.floodWadeWalkSteps);
            AssignClipArray(so.FindProperty("_floodChurnRunSteps"), catalog.floodChurnRunSteps);
            AssignClipArray(so.FindProperty("_floodSloshCrouchSteps"), catalog.floodSloshCrouchSteps);
            AssignClipArray(so.FindProperty("_floodSplashEnemySteps"), catalog.floodSplashEnemySteps);
            so.FindProperty("_stanceStandToCrouch").objectReferenceValue = catalog.stanceStandToCrouch;
            so.FindProperty("_jumpLaunch").objectReferenceValue = catalog.jumpLaunch;
            so.FindProperty("_jumpLandDry").objectReferenceValue = catalog.jumpLandDry;
            so.FindProperty("_jumpLandWetSplash").objectReferenceValue = catalog.jumpLandWetSplash;
            so.FindProperty("_extractionBeaconHumLoop").objectReferenceValue = catalog.extractionBeaconHumLoop;
            so.FindProperty("_extractionTerminalOpen").objectReferenceValue = catalog.extractionTerminalOpen;
            so.FindProperty("_extractionDeliverItem").objectReferenceValue = catalog.extractionDeliverItem;
            so.FindProperty("_extractionPadCooldownLock").objectReferenceValue = catalog.extractionPadCooldownLock;
            so.FindProperty("_switchFood").objectReferenceValue = catalog.switchFood;
            so.FindProperty("_switchWater").objectReferenceValue = catalog.switchWater;
            so.FindProperty("_switchBandage").objectReferenceValue = catalog.switchBandage;
            so.FindProperty("_switchGunAK47").objectReferenceValue = catalog.switchGunAK47;
            so.FindProperty("_switchKnife").objectReferenceValue = catalog.switchKnife;
            so.FindProperty("_ak47Reload").objectReferenceValue = catalog.ak47Reload;
            AssignClipArray(so.FindProperty("_ak47FireShots"), catalog.ak47FireShots);
            so.FindProperty("_bulletHitSelf").objectReferenceValue = catalog.bulletHitSelf;
            so.FindProperty("_bulletHitEnemy").objectReferenceValue = catalog.bulletHitEnemy;
            so.FindProperty("_beingStabbed").objectReferenceValue = catalog.beingStabbed;
            so.FindProperty("_criticalDownEnter").objectReferenceValue = catalog.criticalDownEnter;
            so.FindProperty("_criticalDownHeartbeatLoop").objectReferenceValue = catalog.criticalDownHeartbeatLoop;
            so.FindProperty("_playerDeath").objectReferenceValue = catalog.playerDeath;
            AssignClipArray(so.FindProperty("_playerDeaths"), catalog.playerDeaths);
            so.FindProperty("_breathIdleLoop").objectReferenceValue = catalog.breathIdleLoop;
            so.FindProperty("_breathRunLoop").objectReferenceValue = catalog.breathRunLoop;
            so.FindProperty("_itemCrafting").objectReferenceValue = catalog.itemCrafting;
            so.FindProperty("_drinkWater").objectReferenceValue = catalog.drinkWater;
            so.FindProperty("_itemPickup").objectReferenceValue = catalog.itemPickup;
            so.FindProperty("_ambSolarDroughtLoop").objectReferenceValue = catalog.ambSolarDroughtLoop;
            so.FindProperty("_ambMonsoonDelugeLoop").objectReferenceValue = catalog.ambMonsoonDelugeLoop;
            so.FindProperty("_mainMenuBgMusic").objectReferenceValue = catalog.mainMenuBgMusic;
            so.FindProperty("_uiButtonHover").objectReferenceValue = catalog.uiButtonHover;
            so.FindProperty("_uiButtonClick").objectReferenceValue = catalog.uiButtonClick;
            so.FindProperty("_uiRoomCreation").objectReferenceValue = catalog.uiRoomCreation;
            so.ApplyModifiedPropertiesWithoutUndo();
            EditorUtility.SetDirty(mgr);

            int boundButtons = binder.BindAllButtonsInScene();

            var scenePlayers = UnityEngine.Object.FindObjectsByType<PlayerMovement>(FindObjectsInactive.Include);
            for (int i = 0; i < scenePlayers.Length; i++)
            {
                if (scenePlayers[i] != null)
                {
                    WirePlayerObject(scenePlayers[i].gameObject, catalog);
                }
            }

            var scenePads = UnityEngine.Object.FindObjectsByType<ExtractionPadInteractable>(FindObjectsInactive.Include);
            for (int i = 0; i < scenePads.Length; i++)
            {
                if (scenePads[i] != null)
                {
                    WireExtractionPadObject(scenePads[i].gameObject, catalog);
                }
            }

            EditorSceneManager.MarkSceneDirty(scene);
            bool saved = EditorSceneManager.SaveOpenScenes();
            sb.AppendLine($"[SCENE] {(isMainMenu ? "MainMenu" : "Level 0")} Saved={saved} (AudioMgr=True, PlayersWired={scenePlayers.Length}, ExtractionPadsWired={scenePads.Length}, StaticButtonsBound={boundButtons})");
        }

        private static void AssignClipArray(SerializedProperty prop, AudioClip[] clips)
        {
            if (prop == null || clips == null) return;
            prop.arraySize = clips.Length;
            for (int i = 0; i < clips.Length; i++)
            {
                prop.GetArrayElementAtIndex(i).objectReferenceValue = clips[i];
            }
        }

        private static void OnPlayModeChanged(PlayModeStateChange state)
        {
            if (state == PlayModeStateChange.EnteredPlayMode && SessionState.GetBool(PrefRunAudioVerify, false))
            {
                SessionState.SetBool(PrefRunAudioVerify, false);
                var go = new GameObject("ScorchedAudioPlayModeVerifier");
                UnityEngine.Object.DontDestroyOnLoad(go);
                go.AddComponent<AudioPlayModeVerifierRunner>();
            }
        }

        private class AudioPlayModeVerifierRunner : MonoBehaviour
        {
            private IEnumerator Start()
            {
                var sb = new StringBuilder();
                bool allPass = true;
                sb.AppendLine("=== SCORCHED AUDIO PLAYMODE RUNTIME VERIFICATION ===");

                yield return new WaitForSecondsRealtime(1.2f);

                var mgr = ScorchedAudioManager.Instance;
                var catalog = Resources.Load<ScorchedAudioCatalogSO>(ScorchedAudioManager.AudioCatalogResourcePath);
                int expectedCatalogCount = ExpectedWavPaths.Length + DirectNewSfxPaths.Length;
                int catalogCount = catalog != null ? catalog.BuildLookup(true).Count : 0;
                bool mgrOk = mgr != null && catalog != null && catalogCount == expectedCatalogCount;
                sb.AppendLine($"[CHECK 1] ScorchedAudioManager & Resources Catalog: {(mgrOk ? "PASS" : "FAIL")} (Mgr={mgr != null}, CatalogCount={catalogCount}/{expectedCatalogCount})");
                allPass &= mgrOk;

                // Check UI AutoBinder bound dynamically generated MainMenu buttons
                var binder = UnityEngine.Object.FindAnyObjectByType<ScorchedUIAudioAutoBinder>();
                int boundNow = binder != null ? binder.BindAllButtonsInScene() : 0;
                var buttons = UnityEngine.Object.FindObjectsByType<Button>(FindObjectsInactive.Include);
                int audioAttached = 0;
                bool hostLanBound = false;
                bool hostRelayBound = false;
                for (int i = 0; i < buttons.Length; i++)
                {
                    if (buttons[i].GetComponent<ScorchedUIButtonAudio>() != null) audioAttached++;
                    if (buttons[i].gameObject.name == "Btn_HostDeploy" && buttons[i].GetComponent<ScorchedUIButtonAudio>() != null) hostLanBound = true;
                    if (buttons[i].gameObject.name == "Btn_HostOnlineRelay" && buttons[i].GetComponent<ScorchedUIButtonAudio>() != null) hostRelayBound = true;
                }
                bool uiOk = buttons.Length > 0 && audioAttached == buttons.Length && hostLanBound && hostRelayBound;
                sb.AppendLine($"[CHECK 2] MainMenu UI Button Audio Auto-Binding: {(uiOk ? "PASS" : "FAIL")} (Buttons={audioAttached}/{buttons.Length}, HostLan={hostLanBound}, HostRelay={hostRelayBound}, NewBound={boundNow})");
                allPass &= uiOk;

                // Exercise 2D/UI/Switch/Crafting/Drink/Pickup/BGM methods without exceptions
                bool playbackOk = true;
                bool mainMenuBgPlaying = false;
                try
                {
                    mgr.PlayUIHover();
                    mgr.PlayUIClick();
                    mgr.PlayRoomCreationSFX();
                    mgr.PlayCraftingSFX();
                    mgr.PlayDrinkSFX();
                    mgr.PlayItemPickupSFX();
                    mgr.PlayExtractionTerminalOpenSFX();
                    mgr.PlayExtractionDeliverLocal2D();
                    mgr.PlayItemSwitchSFX(ScorchedAudioItemCategory.Food);
                    mgr.PlayItemSwitchSFX(ScorchedAudioItemCategory.Water);
                    mgr.PlayItemSwitchSFX(ScorchedAudioItemCategory.Bandage);
                    mgr.PlayItemSwitchSFX(ScorchedAudioItemCategory.Gun);
                    mgr.PlayItemSwitchSFX(ScorchedAudioItemCategory.Knife);
                    var bgmSrc = mgr.transform.Find("MainMenuBgMusicSource")?.GetComponent<AudioSource>();
                    mainMenuBgPlaying = bgmSrc != null && bgmSrc.clip != null && bgmSrc.isPlaying;
                    playbackOk &= mainMenuBgPlaying;
                }
                catch (Exception ex)
                {
                    playbackOk = false;
                    sb.AppendLine($"[ERROR] Playback exception: {ex.Message}");
                }
                sb.AppendLine($"[CHECK 3] UI / Crafting / Drink / Pickup / MainMenuBGM / 5x Item Switch SFX Invocation: {(playbackOk ? "PASS" : "FAIL")} (MainMenuBgPlaying={mainMenuBgPlaying})");
                allPass &= playbackOk;

                // Check ScorchedPlayer.prefab & ExtractionPad.prefab 3D + Breathing sources
                var playerPrefab = AssetDatabase.LoadAssetAtPath<GameObject>("Assets/Prefabs/ScorchedPlayer.prefab");
                var pAudio = playerPrefab != null ? playerPrefab.GetComponent<PlayerAudioController>() : null;
                var exPrefab = AssetDatabase.LoadAssetAtPath<GameObject>("Assets/Prefabs/Environment/ExtractionPad/ExtractionPad.prefab");
                var exComp = exPrefab != null ? exPrefab.GetComponentInChildren<ExtractionPadInteractable>(true) : null;
                bool prefabOk = pAudio != null
                    && playerPrefab.transform.Find("FootstepAndCombat3DSource")?.GetComponent<AudioSource>() != null
                    && playerPrefab.transform.Find("WeaponFire3DSource")?.GetComponent<AudioSource>() != null
                    && playerPrefab.transform.Find("CriticalHeartbeatSource")?.GetComponent<AudioSource>() != null
                    && playerPrefab.transform.Find("BreathIdleLoopSource")?.GetComponent<AudioSource>() != null
                    && playerPrefab.transform.Find("BreathRunLoopSource")?.GetComponent<AudioSource>() != null
                    && exComp != null
                    && exComp.transform.Find("PadBeaconLoopSource")?.GetComponent<AudioSource>() != null
                    && exComp.transform.Find("PadOneShotSource")?.GetComponent<AudioSource>() != null;
                sb.AppendLine($"[CHECK 4] ScorchedPlayer.prefab (3D+WeaponFire+Breath+Heartbeat) & ExtractionPad.prefab Wired: {(prefabOk ? "PASS" : "FAIL")}");
                allPass &= prefabOk;

                // Switch to Level 0 in PlayMode to verify Extraction Pads & Climate/Flood Surface Detection
                UnityEngine.SceneManagement.SceneManager.LoadScene("Level 0 - Test Environment", UnityEngine.SceneManagement.LoadSceneMode.Single);
                yield return new WaitForSecondsRealtime(0.8f);

                var levelPads = UnityEngine.Object.FindObjectsByType<ExtractionPadInteractable>(FindObjectsInactive.Include);
                int validPadSources = 0;
                for (int i = 0; i < levelPads.Length; i++)
                {
                    var p = levelPads[i];
                    if (p == null) continue;
                    var bSrc = p.transform.Find("PadBeaconLoopSource")?.GetComponent<AudioSource>();
                    var oSrc = p.transform.Find("PadOneShotSource")?.GetComponent<AudioSource>();
                    if (bSrc != null && oSrc != null && bSrc.spatialBlend > 0.99f && oSrc.spatialBlend > 0.99f)
                    {
                        validPadSources++;
                    }
                }

                bool padCycleOk = false;
                if (levelPads.Length > 0 && levelPads[0] != null)
                {
                    var testPad = levelPads[0];
                    testPad.SetStateAuthoritative(ExtractionPadState.Open);
                    yield return null;
                    var bSrc = testPad.transform.Find("PadBeaconLoopSource")?.GetComponent<AudioSource>();
                    bool openPlaying = bSrc != null && bSrc.isPlaying;
                    testPad.PlayExtractionBurstLocal(true);
                    testPad.SetStateAuthoritative(ExtractionPadState.Cooldown);
                    yield return new WaitForSecondsRealtime(0.45f);
                    bool closedStopped = bSrc != null && !bSrc.isPlaying;
                    padCycleOk = openPlaying && closedStopped;
                }
                bool padsOk = levelPads.Length >= 5 && validPadSources == levelPads.Length && padCycleOk;
                sb.AppendLine($"[CHECK 5] Level 0 Extraction Pads 3D Audio & Open/Cooldown Loop Toggle: {(padsOk ? "PASS" : "FAIL")} (Pads={validPadSources}/{levelPads.Length}, CycleOk={padCycleOk})");
                allPass &= padsOk;

                // Test PlayerAudioController.GetCurrentFootstepSurface across Drought -> Monsoon Mud -> Flood Wade
                var hazard = HeatwaveHazardManager.Instance;
                var testGo = new GameObject("TempAudioSurfaceProbe");
                var probeCtrl = testGo.AddComponent<PlayerAudioController>();
                probeCtrl.EnsureAudioSources();

                FootstepSurface droughtSurf = FootstepSurface.MonsoonWetMud;
                FootstepSurface mudSurf = FootstepSurface.DroughtDryCrunch;
                FootstepSurface floodSurf = FootstepSurface.DroughtDryCrunch;
                float floodSubDepth = 0f;

                if (hazard != null)
                {
                    hazard.SetWeatherModeAuthoritative(WeatherAnomalyMode.SolarDrought, false);
                    yield return null;
                    testGo.transform.position = new Vector3(0f, 10f, 0f);
                    droughtSurf = probeCtrl.GetCurrentFootstepSurface(out _);

                    hazard.SetWeatherModeAuthoritative(WeatherAnomalyMode.MonsoonDeluge, false);
                    hazard.SetPhaseAuthoritative(MatchPhase.HeatwaveActive, 3, 45f);
                    float waitElapsed = 0f;
                    while (hazard.CurrentFloodWaterY < -100f && waitElapsed < 3.0f)
                    {
                        waitElapsed += Time.unscaledDeltaTime;
                        yield return null;
                    }
                    float waterY = hazard.CurrentFloodWaterY;

                    testGo.transform.position = new Vector3(0f, waterY + 2.0f, 0f);
                    mudSurf = probeCtrl.GetCurrentFootstepSurface(out _);

                    testGo.transform.position = new Vector3(0f, waterY - 0.35f, 0f);
                    floodSurf = probeCtrl.GetCurrentFootstepSurface(out floodSubDepth);
                    probeCtrl.PlayWeaponFireAudio(testGo.transform.position, true);
                }

                Destroy(testGo);
                bool surfaceOk = droughtSurf == FootstepSurface.DroughtDryCrunch
                    && mudSurf == FootstepSurface.MonsoonWetMud
                    && floodSurf == FootstepSurface.FloodSubmergedWade
                    && floodSubDepth >= 0.08f;
                sb.AppendLine($"[CHECK 6] Climate & Flood Footstep Surface Transitions: {(surfaceOk ? "PASS" : "FAIL")} (Drought={droughtSurf}, Mud={mudSurf}, Flood={floodSurf}, SubDepth={floodSubDepth:F2}m)");
                allPass &= surfaceOk;

                sb.AppendLine($"=== PLAYMODE AUDIO RESULT: {(allPass ? "ALL PASSED" : "FAILED")} ===");
                Directory.CreateDirectory(Path.GetDirectoryName(ResultFilePath));
                File.AppendAllText(ResultFilePath, "\n" + sb.ToString());
                Debug.Log(sb.ToString());

                EditorApplication.isPlaying = false;
            }
        }
    }
}
#endif
