using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;
using UnityEngine.SceneManagement;
using Scorched.Audio;
using Scorched.Player;

namespace Scorched.Settings
{
    public enum ScorchedKeyAction
    {
        MoveForward = 0,
        MoveBackward = 1,
        MoveLeft = 2,
        MoveRight = 3,
        Sprint = 4,
        Crouch = 5,
        Jump = 6,
        Reload = 7,
        Melee = 8,
        Interact = 9,
        DeliverAll = 10,
        Inventory = 11,
        Flashlight = 12,
        PushToTalk = 13,
        VoiceToggle = 14,
        Scoreboard = 15,
        Hotbar1 = 16,
        Hotbar2 = 17,
        Hotbar3 = 18,
        Hotbar4 = 19,
        TacticalMap = 20
    }

    [Serializable]
    public struct ScorchedSettingsData : IEquatable<ScorchedSettingsData>
    {
        // Mouse & Display
        public float mouseSensitivity;
        public float adsSensitivityMultiplier;
        public bool invertY;
        public float fieldOfView;
        public int displayModeIndex;      // 0 = Fullscreen, 1 = Borderless, 2 = Windowed
        public int resolutionIndex;       // Index into ScorchedSettingsManager.SupportedResolutions

        // Video & Performance
        public int graphicsPresetIndex;   // 0 = Low, 1 = Medium, 2 = High, 3 = Ultra
        public int maxFrameRateIndex;     // 0 = 30, 1 = 60, 2 = 120, 3 = 144, 4 = Unlimited
        public int textureQualityIndex;   // 0 = Low, 1 = Medium, 2 = High
        public int renderScale;           // 50 - 100 (%)
        public int antiAliasingIndex;     // 0 = Disabled, 1 = 2x MSAA, 2 = 4x MSAA, 3 = 8x MSAA
        public int shadowQualityIndex;    // 0 = Low, 1 = Medium, 2 = High, 3 = Very High
        public int vfxQualityIndex;       // 0 = Low, 1 = Medium, 2 = High
        public int drawDistanceIndex;     // 0 = Low, 1 = Medium, 2 = High, 3 = Very High
        public bool vSyncEnabled;
        public int motionBlurIndex;       // 0 = Disabled, 1 = Low, 2 = High
        public int vegetationDensityIndex;// 0 = Low, 1 = Medium, 2 = High

        // Sound
        public float masterVolume;
        public float musicVolume;
        public float ambientVolume;
        public float sfxVolume;
        public float uiVolume;
        public float voiceVolume;

        public Key[] keybinds;

        public ScorchedSettingsData Clone()
        {
            var copy = this;
            if (keybinds != null)
            {
                copy.keybinds = (Key[])keybinds.Clone();
            }
            return copy;
        }

        public bool Equals(ScorchedSettingsData other)
        {
            if (!Mathf.Approximately(mouseSensitivity, other.mouseSensitivity) ||
                !Mathf.Approximately(adsSensitivityMultiplier, other.adsSensitivityMultiplier) ||
                invertY != other.invertY ||
                !Mathf.Approximately(fieldOfView, other.fieldOfView) ||
                displayModeIndex != other.displayModeIndex ||
                resolutionIndex != other.resolutionIndex ||
                graphicsPresetIndex != other.graphicsPresetIndex ||
                maxFrameRateIndex != other.maxFrameRateIndex ||
                textureQualityIndex != other.textureQualityIndex ||
                renderScale != other.renderScale ||
                antiAliasingIndex != other.antiAliasingIndex ||
                shadowQualityIndex != other.shadowQualityIndex ||
                vfxQualityIndex != other.vfxQualityIndex ||
                drawDistanceIndex != other.drawDistanceIndex ||
                vSyncEnabled != other.vSyncEnabled ||
                motionBlurIndex != other.motionBlurIndex ||
                vegetationDensityIndex != other.vegetationDensityIndex ||
                !Mathf.Approximately(masterVolume, other.masterVolume) ||
                !Mathf.Approximately(musicVolume, other.musicVolume) ||
                !Mathf.Approximately(ambientVolume, other.ambientVolume) ||
                !Mathf.Approximately(sfxVolume, other.sfxVolume) ||
                !Mathf.Approximately(uiVolume, other.uiVolume) ||
                !Mathf.Approximately(voiceVolume, other.voiceVolume))
            {
                return false;
            }

            if (keybinds == null || other.keybinds == null || keybinds.Length != other.keybinds.Length)
            {
                return keybinds == other.keybinds;
            }

            for (int i = 0; i < keybinds.Length; i++)
            {
                if (keybinds[i] != other.keybinds[i]) return false;
            }
            return true;
        }
    }

    /// <summary>
    /// Centralized persistent settings manager for SCORCHED handling Mouse/Display,
    /// Rebindable Keybinds, Video/URP Graphics, and Multi-Channel Sound mixing.
    /// </summary>
    public static class ScorchedSettingsManager
    {
        public readonly struct ResolutionOption
        {
            public readonly int width;
            public readonly int height;

            public ResolutionOption(int w, int h)
            {
                width = w;
                height = h;
            }

            public string Label => $"{width} x {height}";
        }

        private const string PrefPrefix = "Scorched_Cfg_";
        private static readonly int ActionCount = Enum.GetValues(typeof(ScorchedKeyAction)).Length;

        private static bool _initialized;
        private static ScorchedSettingsData _current;
        private static readonly List<ResolutionOption> _resolutions = new List<ResolutionOption>();

        public static event Action OnSettingsApplied;

        public static ScorchedSettingsData Current
        {
            get
            {
                EnsureInitialized();
                return _current;
            }
        }

        public static IReadOnlyList<ResolutionOption> SupportedResolutions
        {
            get
            {
                EnsureInitialized();
                return _resolutions;
            }
        }

        public static float MouseSensitivity => Current.mouseSensitivity;
        public static float AdsSensitivityMultiplier => Current.adsSensitivityMultiplier;
        public static bool InvertY => Current.invertY;
        public static float FieldOfView => Current.fieldOfView;
        public static float MasterVolume => Current.masterVolume;
        public static float MusicVolume => Current.musicVolume;
        public static float AmbientVolume => Current.ambientVolume;
        public static float SfxVolume => Current.sfxVolume;
        public static float UiVolume => Current.uiVolume;
        public static float VoiceVolume => Current.voiceVolume;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
        private static void RuntimeBootstrap()
        {
            EnsureInitialized();
            SceneManager.sceneLoaded -= HandleSceneLoaded;
            SceneManager.sceneLoaded += HandleSceneLoaded;
            ApplyRuntimeHardwareAndSceneSettings(_current);
        }

        private static void HandleSceneLoaded(Scene scene, LoadSceneMode mode)
        {
            ApplyRuntimeHardwareAndSceneSettings(_current);
        }

        public static void EnsureInitialized()
        {
            if (_initialized) return;
            _initialized = true;
            BuildResolutionOptions();
            _current = LoadFromPlayerPrefs();
            ApplyRuntimeHardwareAndSceneSettings(_current);
        }

        private static void BuildResolutionOptions()
        {
            _resolutions.Clear();
            var seen = new HashSet<long>();
            var sysRes = Screen.resolutions;
            if (sysRes != null)
            {
                for (int i = 0; i < sysRes.Length; i++)
                {
                    int w = sysRes[i].width;
                    int h = sysRes[i].height;
                    if (w < 800 || h < 600) continue;
                    long key = ((long)w << 16) | (uint)h;
                    if (seen.Add(key))
                    {
                        _resolutions.Add(new ResolutionOption(w, h));
                    }
                }
            }

            if (_resolutions.Count == 0)
            {
                _resolutions.Add(new ResolutionOption(1280, 720));
                _resolutions.Add(new ResolutionOption(1600, 900));
                _resolutions.Add(new ResolutionOption(1920, 1080));
                _resolutions.Add(new ResolutionOption(2560, 1440));
            }
        }

        public static ScorchedSettingsData CreateDefaultSnapshot()
        {
            EnsureInitialized();
            int defaultResIdx = _resolutions.Count - 1;
            int curW = Screen.width > 0 ? Screen.width : 1920;
            int curH = Screen.height > 0 ? Screen.height : 1080;
            for (int i = 0; i < _resolutions.Count; i++)
            {
                if (_resolutions[i].width == curW && _resolutions[i].height == curH)
                {
                    defaultResIdx = i;
                    break;
                }
            }

            return new ScorchedSettingsData
            {
                mouseSensitivity = 2.0f,
                adsSensitivityMultiplier = 0.75f,
                invertY = false,
                fieldOfView = 75.0f,
                displayModeIndex = 1, // Borderless Fullscreen Window
                resolutionIndex = defaultResIdx,

                graphicsPresetIndex = 2, // High
                maxFrameRateIndex = 4,   // Unlimited
                textureQualityIndex = 2, // High
                renderScale = 100,
                antiAliasingIndex = 1,   // 2x MSAA
                shadowQualityIndex = 2,  // High
                vfxQualityIndex = 2,     // High
                drawDistanceIndex = 2,   // High
                vSyncEnabled = false,
                motionBlurIndex = 0,     // Disabled
                vegetationDensityIndex = 2,

                masterVolume = 1.0f,
                musicVolume = 0.85f,
                ambientVolume = 1.0f,
                sfxVolume = 1.0f,
                uiVolume = 1.0f,
                voiceVolume = 1.0f,

                keybinds = BuildDefaultKeybindArray()
            };
        }

        public static Key GetDefaultKey(ScorchedKeyAction action)
        {
            return action switch
            {
                ScorchedKeyAction.MoveForward => Key.W,
                ScorchedKeyAction.MoveBackward => Key.S,
                ScorchedKeyAction.MoveLeft => Key.A,
                ScorchedKeyAction.MoveRight => Key.D,
                ScorchedKeyAction.Sprint => Key.LeftShift,
                ScorchedKeyAction.Crouch => Key.C,
                ScorchedKeyAction.Jump => Key.Space,
                ScorchedKeyAction.Reload => Key.R,
                ScorchedKeyAction.Melee => Key.V,
                ScorchedKeyAction.Interact => Key.E,
                ScorchedKeyAction.DeliverAll => Key.G,
                ScorchedKeyAction.Inventory => Key.B,
                ScorchedKeyAction.Flashlight => Key.Q,
                ScorchedKeyAction.PushToTalk => Key.T,
                ScorchedKeyAction.VoiceToggle => Key.Y,
                ScorchedKeyAction.Scoreboard => Key.Tab,
                ScorchedKeyAction.Hotbar1 => Key.Digit1,
                ScorchedKeyAction.Hotbar2 => Key.Digit2,
                ScorchedKeyAction.Hotbar3 => Key.Digit3,
                ScorchedKeyAction.Hotbar4 => Key.Digit4,
                ScorchedKeyAction.TacticalMap => Key.M,
                _ => Key.None
            };
        }

        private static Key[] BuildDefaultKeybindArray()
        {
            var keys = new Key[ActionCount];
            for (int i = 0; i < ActionCount; i++)
            {
                keys[i] = GetDefaultKey((ScorchedKeyAction)i);
            }
            return keys;
        }

        private static ScorchedSettingsData LoadFromPlayerPrefs()
        {
            var data = CreateDefaultSnapshot();
            data.mouseSensitivity = Mathf.Clamp(PlayerPrefs.GetFloat("Scorched_MouseSensitivity", data.mouseSensitivity), 0.5f, 5.0f);
            data.adsSensitivityMultiplier = Mathf.Clamp(PlayerPrefs.GetFloat(PrefPrefix + "AdsSensMult", data.adsSensitivityMultiplier), 0.25f, 1.5f);
            data.invertY = PlayerPrefs.GetInt(PrefPrefix + "InvertY", data.invertY ? 1 : 0) == 1;
            data.fieldOfView = Mathf.Clamp(PlayerPrefs.GetFloat("Scorched_FOV", data.fieldOfView), 60f, 95f);
            data.displayModeIndex = Mathf.Clamp(PlayerPrefs.GetInt(PrefPrefix + "DisplayMode", data.displayModeIndex), 0, 2);
            data.resolutionIndex = Mathf.Clamp(PlayerPrefs.GetInt(PrefPrefix + "ResolutionIdx", data.resolutionIndex), 0, Mathf.Max(0, _resolutions.Count - 1));

            data.graphicsPresetIndex = Mathf.Clamp(PlayerPrefs.GetInt(PrefPrefix + "GfxPreset", data.graphicsPresetIndex), 0, 3);
            data.maxFrameRateIndex = Mathf.Clamp(PlayerPrefs.GetInt(PrefPrefix + "MaxFpsIdx", data.maxFrameRateIndex), 0, 4);
            data.textureQualityIndex = Mathf.Clamp(PlayerPrefs.GetInt(PrefPrefix + "TexQual", data.textureQualityIndex), 0, 2);
            data.renderScale = Mathf.Clamp(PlayerPrefs.GetInt(PrefPrefix + "RenderScale", data.renderScale), 50, 100);
            data.antiAliasingIndex = Mathf.Clamp(PlayerPrefs.GetInt(PrefPrefix + "AntiAlias", data.antiAliasingIndex), 0, 3);
            data.shadowQualityIndex = Mathf.Clamp(PlayerPrefs.GetInt(PrefPrefix + "ShadowQual", data.shadowQualityIndex), 0, 3);
            data.vfxQualityIndex = Mathf.Clamp(PlayerPrefs.GetInt(PrefPrefix + "VfxQual", data.vfxQualityIndex), 0, 2);
            data.drawDistanceIndex = Mathf.Clamp(PlayerPrefs.GetInt(PrefPrefix + "DrawDist", data.drawDistanceIndex), 0, 3);
            data.vSyncEnabled = PlayerPrefs.GetInt(PrefPrefix + "VSync", data.vSyncEnabled ? 1 : 0) == 1;
            data.motionBlurIndex = Mathf.Clamp(PlayerPrefs.GetInt(PrefPrefix + "MotionBlur", data.motionBlurIndex), 0, 2);
            data.vegetationDensityIndex = Mathf.Clamp(PlayerPrefs.GetInt(PrefPrefix + "Vegetation", data.vegetationDensityIndex), 0, 2);

            data.masterVolume = Mathf.Clamp01(PlayerPrefs.GetFloat("Scorched_MasterVolume", data.masterVolume));
            data.musicVolume = Mathf.Clamp01(PlayerPrefs.GetFloat(PrefPrefix + "MusicVol", data.musicVolume));
            data.ambientVolume = Mathf.Clamp01(PlayerPrefs.GetFloat(PrefPrefix + "AmbientVol", data.ambientVolume));
            data.sfxVolume = Mathf.Clamp01(PlayerPrefs.GetFloat(PrefPrefix + "SfxVol", data.sfxVolume));
            data.uiVolume = Mathf.Clamp01(PlayerPrefs.GetFloat(PrefPrefix + "UiVol", data.uiVolume));
            data.voiceVolume = Mathf.Clamp01(PlayerPrefs.GetFloat(PrefPrefix + "VoiceVol", data.voiceVolume));

            for (int i = 0; i < ActionCount; i++)
            {
                var act = (ScorchedKeyAction)i;
                int raw = PlayerPrefs.GetInt(PrefPrefix + "Key_" + act, (int)data.keybinds[i]);
                if (Enum.IsDefined(typeof(Key), raw))
                {
                    Key k = (Key)raw;
                    if (IsBindableKey(k))
                    {
                        data.keybinds[i] = k;
                    }
                }
            }
            return data;
        }

        public static void ApplyAndSave(ScorchedSettingsData snapshot)
        {
            EnsureInitialized();
            bool displayChanged = snapshot.displayModeIndex != _current.displayModeIndex
                               || snapshot.resolutionIndex != _current.resolutionIndex;

            _current = snapshot.Clone();
            SaveToPlayerPrefs(_current);
            ApplyRuntimeHardwareAndSceneSettings(_current, applyDisplayChange: displayChanged);
            OnSettingsApplied?.Invoke();
        }

        private static void SaveToPlayerPrefs(ScorchedSettingsData data)
        {
            PlayerPrefs.SetFloat("Scorched_MouseSensitivity", data.mouseSensitivity);
            PlayerPrefs.SetFloat(PrefPrefix + "AdsSensMult", data.adsSensitivityMultiplier);
            PlayerPrefs.SetInt(PrefPrefix + "InvertY", data.invertY ? 1 : 0);
            PlayerPrefs.SetFloat("Scorched_FOV", data.fieldOfView);
            PlayerPrefs.SetInt(PrefPrefix + "DisplayMode", data.displayModeIndex);
            PlayerPrefs.SetInt(PrefPrefix + "ResolutionIdx", data.resolutionIndex);

            PlayerPrefs.SetInt(PrefPrefix + "GfxPreset", data.graphicsPresetIndex);
            PlayerPrefs.SetInt(PrefPrefix + "MaxFpsIdx", data.maxFrameRateIndex);
            PlayerPrefs.SetInt(PrefPrefix + "TexQual", data.textureQualityIndex);
            PlayerPrefs.SetInt(PrefPrefix + "RenderScale", data.renderScale);
            PlayerPrefs.SetInt(PrefPrefix + "AntiAlias", data.antiAliasingIndex);
            PlayerPrefs.SetInt(PrefPrefix + "ShadowQual", data.shadowQualityIndex);
            PlayerPrefs.SetInt(PrefPrefix + "VfxQual", data.vfxQualityIndex);
            PlayerPrefs.SetInt(PrefPrefix + "DrawDist", data.drawDistanceIndex);
            PlayerPrefs.SetInt(PrefPrefix + "VSync", data.vSyncEnabled ? 1 : 0);
            PlayerPrefs.SetInt(PrefPrefix + "MotionBlur", data.motionBlurIndex);
            PlayerPrefs.SetInt(PrefPrefix + "Vegetation", data.vegetationDensityIndex);

            PlayerPrefs.SetFloat("Scorched_MasterVolume", data.masterVolume);
            PlayerPrefs.SetFloat(PrefPrefix + "MusicVol", data.musicVolume);
            PlayerPrefs.SetFloat(PrefPrefix + "AmbientVol", data.ambientVolume);
            PlayerPrefs.SetFloat(PrefPrefix + "SfxVol", data.sfxVolume);
            PlayerPrefs.SetFloat(PrefPrefix + "UiVol", data.uiVolume);
            PlayerPrefs.SetFloat(PrefPrefix + "VoiceVol", data.voiceVolume);

            if (data.keybinds != null)
            {
                for (int i = 0; i < data.keybinds.Length && i < ActionCount; i++)
                {
                    PlayerPrefs.SetInt(PrefPrefix + "Key_" + (ScorchedKeyAction)i, (int)data.keybinds[i]);
                }
            }

            PlayerPrefs.Save();
        }

        public static void ApplyPresetToSnapshot(ref ScorchedSettingsData data, int presetIdx)
        {
            data.graphicsPresetIndex = Mathf.Clamp(presetIdx, 0, 3);
            switch (data.graphicsPresetIndex)
            {
                case 0: // Low
                    data.textureQualityIndex = 0;
                    data.renderScale = 75;
                    data.antiAliasingIndex = 0;
                    data.shadowQualityIndex = 0;
                    data.vfxQualityIndex = 0;
                    data.drawDistanceIndex = 0;
                    data.vegetationDensityIndex = 0;
                    data.motionBlurIndex = 0;
                    break;
                case 1: // Medium
                    data.textureQualityIndex = 1;
                    data.renderScale = 85;
                    data.antiAliasingIndex = 1;
                    data.shadowQualityIndex = 1;
                    data.vfxQualityIndex = 1;
                    data.drawDistanceIndex = 1;
                    data.vegetationDensityIndex = 1;
                    data.motionBlurIndex = 0;
                    break;
                case 2: // High
                    data.textureQualityIndex = 2;
                    data.renderScale = 100;
                    data.antiAliasingIndex = 1;
                    data.shadowQualityIndex = 2;
                    data.vfxQualityIndex = 2;
                    data.drawDistanceIndex = 2;
                    data.vegetationDensityIndex = 2;
                    data.motionBlurIndex = 0;
                    break;
                case 3: // Ultra
                    data.textureQualityIndex = 2;
                    data.renderScale = 100;
                    data.antiAliasingIndex = 2;
                    data.shadowQualityIndex = 3;
                    data.vfxQualityIndex = 2;
                    data.drawDistanceIndex = 3;
                    data.vegetationDensityIndex = 2;
                    data.motionBlurIndex = 1;
                    break;
            }
        }

        private static void ApplyRuntimeHardwareAndSceneSettings(ScorchedSettingsData data, bool applyDisplayChange = false)
        {
            // Audio Master
            AudioListener.volume = data.masterVolume;
            ScorchedAudioManager.Instance?.ApplyVolumeSettings(data.musicVolume, data.ambientVolume, data.sfxVolume, data.uiVolume);

            // V-Sync & FPS cap
            QualitySettings.vSyncCount = data.vSyncEnabled ? 1 : 0;
            Application.targetFrameRate = data.maxFrameRateIndex switch
            {
                0 => 30,
                1 => 60,
                2 => 120,
                3 => 144,
                _ => -1
            };

            // Texture Quality (0 = High -> mip limit 0, 1 = Medium -> 1, 2 = Low -> 2)
            QualitySettings.globalTextureMipmapLimit = Mathf.Clamp(2 - data.textureQualityIndex, 0, 2);

            // VFX & Draw Distance LOD bias
            QualitySettings.softParticles = data.vfxQualityIndex >= 1;
            QualitySettings.lodBias = data.drawDistanceIndex switch
            {
                0 => 0.65f,
                1 => 1.0f,
                2 => 1.35f,
                _ => 1.85f
            };

            // URP Asset settings
            if (GraphicsSettings.currentRenderPipeline is UniversalRenderPipelineAsset urp)
            {
                urp.renderScale = Mathf.Clamp(data.renderScale / 100f, 0.5f, 1.0f);
                urp.msaaSampleCount = data.antiAliasingIndex switch
                {
                    0 => 1,
                    1 => 2,
                    2 => 4,
                    _ => 8
                };
                urp.shadowDistance = data.shadowQualityIndex switch
                {
                    0 => 35f,
                    1 => 65f,
                    2 => 90f,
                    _ => 130f
                };
            }

            // Motion Blur on active Volumes
            var volumes = UnityEngine.Object.FindObjectsByType<Volume>(FindObjectsSortMode.None);
            float mbIntensity = data.motionBlurIndex switch
            {
                1 => 0.25f,
                2 => 0.55f,
                _ => 0f
            };
            for (int i = 0; i < volumes.Length; i++)
            {
                var v = volumes[i];
                if (v == null || v.sharedProfile == null) continue;
                if (v.sharedProfile.TryGet<MotionBlur>(out var mb))
                {
                    mb.active = mbIntensity > 0.001f;
                    mb.intensity.Override(mbIntensity);
                }
            }

            // Terrain vegetation density
            var ter = Terrain.activeTerrain;
            if (ter != null)
            {
                ter.detailObjectDensity = data.vegetationDensityIndex switch
                {
                    0 => 0.35f,
                    1 => 0.70f,
                    _ => 1.0f
                };
            }

            // Resolution & Fullscreen mode (only apply on explicit Display change so Play Mode editor window doesn't snap)
            if (applyDisplayChange && !Application.isEditor)
            {
                FullScreenMode fsMode = data.displayModeIndex switch
                {
                    0 => FullScreenMode.ExclusiveFullScreen,
                    1 => FullScreenMode.FullScreenWindow,
                    _ => FullScreenMode.Windowed
                };
                int idx = Mathf.Clamp(data.resolutionIndex, 0, Mathf.Max(0, _resolutions.Count - 1));
                if (_resolutions.Count > 0)
                {
                    var r = _resolutions[idx];
                    Screen.SetResolution(r.width, r.height, fsMode);
                }
            }

            // Propagate camera & mouse settings to all player movement controllers
            var players = UnityEngine.Object.FindObjectsByType<PlayerMovement>(FindObjectsSortMode.None);
            for (int i = 0; i < players.Length; i++)
            {
                if (players[i] != null)
                {
                    players[i].ApplySettings(data.mouseSensitivity, data.fieldOfView);
                }
            }
        }

        public static Key GetKey(ScorchedKeyAction action)
        {
            EnsureInitialized();
            int idx = (int)action;
            if (_current.keybinds != null && idx >= 0 && idx < _current.keybinds.Length)
            {
                return _current.keybinds[idx];
            }
            return GetDefaultKey(action);
        }

        public static bool IsActionPressed(Keyboard kb, ScorchedKeyAction action)
        {
            if (kb == null) return false;
            Key k = GetKey(action);
            if (k == Key.None) return false;
            var ctrl = kb[k];
            return ctrl != null && ctrl.isPressed;
        }

        public static bool WasActionPressedThisFrame(Keyboard kb, ScorchedKeyAction action)
        {
            if (kb == null) return false;
            Key k = GetKey(action);
            if (k == Key.None) return false;
            var ctrl = kb[k];
            return ctrl != null && ctrl.wasPressedThisFrame;
        }

        public static bool WasActionReleasedThisFrame(Keyboard kb, ScorchedKeyAction action)
        {
            if (kb == null) return false;
            Key k = GetKey(action);
            if (k == Key.None) return false;
            var ctrl = kb[k];
            return ctrl != null && ctrl.wasReleasedThisFrame;
        }

        public static bool IsBindableKey(Key k)
        {
            if (k == Key.None || k == Key.Escape || k == Key.PrintScreen || k == Key.Pause || k == Key.ContextMenu)
                return false;
            int iv = (int)k;
            return iv > 0 && iv <= (int)Key.F12;
        }

        public static string FormatKeyLabel(Key k)
        {
            return k switch
            {
                Key.LeftShift => "L-SHIFT",
                Key.RightShift => "R-SHIFT",
                Key.LeftCtrl => "L-CTRL",
                Key.RightCtrl => "R-CTRL",
                Key.LeftAlt => "L-ALT",
                Key.RightAlt => "R-ALT",
                Key.Space => "SPACE",
                Key.Tab => "TAB",
                Key.Backquote => "~",
                Key.Digit1 => "1",
                Key.Digit2 => "2",
                Key.Digit3 => "3",
                Key.Digit4 => "4",
                Key.Digit5 => "5",
                Key.Digit6 => "6",
                Key.Digit7 => "7",
                Key.Digit8 => "8",
                Key.Digit9 => "9",
                Key.Digit0 => "0",
                _ => k.ToString().ToUpperInvariant()
            };
        }

        public static string GetKeyDisplayName(ScorchedKeyAction action)
        {
            return FormatKeyLabel(GetKey(action));
        }

        public static bool TryBindKeyInSnapshot(ref ScorchedSettingsData snap, ScorchedKeyAction action, Key newKey)
        {
            if (!IsBindableKey(newKey) || snap.keybinds == null) return false;
            int targetIdx = (int)action;
            if (targetIdx < 0 || targetIdx >= snap.keybinds.Length) return false;

            Key previous = snap.keybinds[targetIdx];
            if (previous == newKey) return true;

            // Swap cleanly if another action already uses newKey so no action becomes orphaned
            for (int i = 0; i < snap.keybinds.Length; i++)
            {
                if (i != targetIdx && snap.keybinds[i] == newKey)
                {
                    snap.keybinds[i] = previous;
                }
            }
            snap.keybinds[targetIdx] = newKey;
            return true;
        }
    }
}
