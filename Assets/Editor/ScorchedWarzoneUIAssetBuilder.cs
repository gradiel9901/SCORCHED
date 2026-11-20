#if UNITY_EDITOR
using System;
using System.IO;
using UnityEditor;
using UnityEngine;

namespace Scorched.EditorTools
{
    public static class ScorchedWarzoneUIAssetBuilder
    {
        private const string ArtifactDir = @"C:\Users\JM\.gemini\antigravity\brain\a36b9384-20ca-483a-b0fc-07b4e8403a64";
        private const string UiDir = "Assets/UI/ScorchedWarzoneUI";
        private const string ResDir = "Assets/Resources/ScorchedWarzoneUI";
        private const string VfxMatDir = "Assets/Materials/VFX";

        [MenuItem("Scorched/Build Warzone Lobby UI & Particle Materials")]
        public static void BuildAllWarzoneUIAssets()
        {
            Directory.CreateDirectory(UiDir);
            Directory.CreateDirectory(ResDir);
            Directory.CreateDirectory(VfxMatDir);

            BuildParticleMaterials();

            Texture2D heroDeploy = BuildHeroDeployPlate(384, 160);
            SaveSpritePair("ui_btn_hero_deploy", heroDeploy, true, 12f);

            Texture2D cleanTactical = BuildCleanTacticalPlate(256, 128);
            SaveSpritePair("ui_btn_clean_tactical", cleanTactical, true, 12f);

            Texture2D cleanAmber = BuildCleanAmberCtaPlate(256, 128);
            SaveSpritePair("ui_btn_clean_amber_cta", cleanAmber, true, 12f);

            Texture2D glassCharcoal = BuildGlassCharcoalPanel(256, 256);
            SaveSpritePair("ui_panel_glass_charcoal", glassCharcoal, true, 12f);

            SaveSpritePair("card_mode_1_ffa_solo",
                BuildModeCard("scorched_loading_screen_bg_", "avatar_bp_t35_solar_warden_", new Color(1.00f, 0.72f, 0.22f), 256),
                false, 0f);

            SaveSpritePair("card_mode_2_team_4v4",
                BuildModeCard("store_art_3_vanguard_warchest_", "avatar_bp_t25_iron_vanguard_", new Color(0.32f, 0.68f, 1.00f), 256),
                false, 0f);

            SaveSpritePair("card_mode_3_duos_coop",
                BuildModeCard("tex_night_storm_clouds_albedo_", "avatar_bp_t15_deluge_diver_", new Color(0.24f, 0.88f, 0.78f), 256),
                false, 0f);

            SaveSpritePair("card_mode_4_custom_room",
                BuildModeCard("extraction_terminal_texture_", "avatar_bp_t50_elnino_sovereign_", new Color(0.95f, 0.62f, 0.16f), 256),
                false, 0f);

            AssetDatabase.SaveAssets();
            AssetDatabase.Refresh();
            Debug.Log("[ScorchedWarzoneUIAssetBuilder] Built Scorched/MenuParticle VFX materials and all 8 Warzone Lobby UI textures cleanly.");
        }

        public static void BuildParticleMaterials()
        {
            Shader menuParticleShader = Shader.Find("Scorched/MenuParticle");
            if (menuParticleShader == null)
                menuParticleShader = AssetDatabase.LoadAssetAtPath<Shader>("Assets/Shaders/ScorchedMenuParticle.shader");

            if (menuParticleShader == null)
            {
                Debug.LogError("[ScorchedWarzoneUIAssetBuilder] Could not find shader Scorched/MenuParticle at Assets/Shaders/ScorchedMenuParticle.shader.");
                return;
            }

            CreateOrUpdateParticleMaterial(
                $"{VfxMatDir}/M_ScorchedMenuEmbers.mat",
                menuParticleShader,
                new Color(1.00f, 0.54f, 0.14f, 0.90f),
                2.8f,
                2.2f);

            CreateOrUpdateParticleMaterial(
                $"{VfxMatDir}/M_ScorchedMenuDust.mat",
                menuParticleShader,
                new Color(0.84f, 0.68f, 0.50f, 0.34f),
                0.85f,
                1.65f);

            Material supplyEmbers = AssetDatabase.LoadAssetAtPath<Material>($"{VfxMatDir}/M_SupplyDropEmbers.mat");
            if (supplyEmbers != null && (supplyEmbers.shader == null || !supplyEmbers.shader.isSupported || supplyEmbers.shader.name == "Hidden/InternalErrorShader"))
            {
                supplyEmbers.shader = menuParticleShader;
                supplyEmbers.SetColor("_Color", new Color(1.00f, 0.56f, 0.16f, 0.90f));
                supplyEmbers.SetFloat("_CoreIntensity", 2.4f);
                supplyEmbers.SetFloat("_FalloffPower", 2.0f);
                EditorUtility.SetDirty(supplyEmbers);
            }
        }

        private static void CreateOrUpdateParticleMaterial(string matPath, Shader shader, Color color, float coreIntensity, float falloff)
        {
            Material mat = AssetDatabase.LoadAssetAtPath<Material>(matPath);
            if (mat == null)
            {
                mat = new Material(shader);
                AssetDatabase.CreateAsset(mat, matPath);
            }
            else if (mat.shader != shader)
            {
                mat.shader = shader;
            }

            mat.SetColor("_Color", color);
            mat.SetFloat("_CoreIntensity", coreIntensity);
            mat.SetFloat("_FalloffPower", falloff);
            EditorUtility.SetDirty(mat);
        }

        private static Texture2D BuildHeroDeployPlate(int w, int h)
        {
            Texture2D src = LoadArtifactByPrefix("ui_btn_hero_deploy_");
            Texture2D tex = src != null ? ResizeBilinear(src, w, h) : new Texture2D(w, h, TextureFormat.RGBA32, false);
            if (src != null) UnityEngine.Object.DestroyImmediate(src);

            for (int y = 0; y < h; y++)
            {
                float ny = (float)y / (h - 1);
                for (int x = 0; x < w; x++)
                {
                    float nx = (float)x / (w - 1);
                    int edgeDist = Mathf.Min(Mathf.Min(x, w - 1 - x), Mathf.Min(y, h - 1 - y));
                    int cornerDist = Mathf.Min(x, w - 1 - x) + Mathf.Min(y, h - 1 - y);

                    if (cornerDist < 6)
                    {
                        tex.SetPixel(x, y, Color.clear);
                        continue;
                    }

                    Color c = src != null
                        ? tex.GetPixel(x, y)
                        : new Color(0.08f, 0.09f, 0.11f, 0.96f);

                    // Darken interior slightly so overlaid crisp white & amber text hits high contrast.
                    if (edgeDist >= 4)
                    {
                        float darken = Mathf.Lerp(0.46f, 0.62f, ny * 0.55f + (1f - nx) * 0.45f);
                        c.r *= darken;
                        c.g *= darken;
                        c.b *= darken;
                        c.a = 0.97f;

                        if (x >= 5 && x <= 8 && y >= 14 && y <= h - 15)
                        {
                            c = new Color(1.00f, 0.72f, 0.18f, 1.00f);
                        }
                    }
                    else if (edgeDist <= 1 || cornerDist == 6)
                    {
                        c = new Color(0.95f, 0.68f, 0.20f, 0.95f);
                    }
                    else
                    {
                        c = new Color(0.24f, 0.18f, 0.10f, 0.98f);
                    }

                    tex.SetPixel(x, y, c);
                }
            }

            tex.Apply(false, false);
            return tex;
        }

        private static Texture2D BuildCleanTacticalPlate(int w, int h)
        {
            var tex = new Texture2D(w, h, TextureFormat.RGBA32, false);
            for (int y = 0; y < h; y++)
            {
                float ny = (float)y / (h - 1);
                for (int x = 0; x < w; x++)
                {
                    int edge = Mathf.Min(Mathf.Min(x, w - 1 - x), Mathf.Min(y, h - 1 - y));
                    int chamfer = Mathf.Min(x, w - 1 - x) + Mathf.Min(y, h - 1 - y);
                    if (chamfer < 5)
                    {
                        tex.SetPixel(x, y, Color.clear);
                        continue;
                    }

                    if (edge == 0 || chamfer == 5)
                    {
                        tex.SetPixel(x, y, new Color(0.38f, 0.43f, 0.50f, 0.72f));
                        continue;
                    }

                    if (y == h - 2 && x > 8 && x < w - 9)
                    {
                        tex.SetPixel(x, y, new Color(0.65f, 0.72f, 0.80f, 0.18f));
                        continue;
                    }

                    // 92%+ flat uniform interior with subtle vertical metal sheen
                    float shade = Mathf.Lerp(0.075f, 0.115f, ny);
                    float micro = ((x + y) % 4 == 0) ? 0.004f : 0f;
                    tex.SetPixel(x, y, new Color(shade + micro, shade + 0.010f + micro, shade + 0.022f + micro, 0.92f));
                }
            }

            tex.Apply(false, false);
            return tex;
        }

        private static Texture2D BuildCleanAmberCtaPlate(int w, int h)
        {
            var tex = new Texture2D(w, h, TextureFormat.RGBA32, false);
            for (int y = 0; y < h; y++)
            {
                float ny = (float)y / (h - 1);
                for (int x = 0; x < w; x++)
                {
                    int edge = Mathf.Min(Mathf.Min(x, w - 1 - x), Mathf.Min(y, h - 1 - y));
                    int chamfer = Mathf.Min(x, w - 1 - x) + Mathf.Min(y, h - 1 - y);
                    if (chamfer < 6)
                    {
                        tex.SetPixel(x, y, Color.clear);
                        continue;
                    }

                    if (edge <= 1 || chamfer == 6)
                    {
                        tex.SetPixel(x, y, new Color(1.00f, 0.75f, 0.22f, 0.96f));
                        continue;
                    }

                    if (y == h - 3 && x > 10 && x < w - 11)
                    {
                        tex.SetPixel(x, y, new Color(1.00f, 0.88f, 0.55f, 0.45f));
                        continue;
                    }

                    // Rich obsidian-amber interior giving high contrast for crisp white/cream text
                    float v = Mathf.Lerp(0.28f, 0.44f, ny);
                    Color c = new Color(v * 1.15f, v * 0.68f, v * 0.14f, 0.96f);
                    tex.SetPixel(x, y, c);
                }
            }

            tex.Apply(false, false);
            return tex;
        }

        private static Texture2D BuildGlassCharcoalPanel(int w, int h)
        {
            var tex = new Texture2D(w, h, TextureFormat.RGBA32, false);
            for (int y = 0; y < h; y++)
            {
                float ny = (float)y / (h - 1);
                for (int x = 0; x < w; x++)
                {
                    int edge = Mathf.Min(Mathf.Min(x, w - 1 - x), Mathf.Min(y, h - 1 - y));
                    int chamfer = Mathf.Min(x, w - 1 - x) + Mathf.Min(y, h - 1 - y);
                    if (chamfer < 5)
                    {
                        tex.SetPixel(x, y, Color.clear);
                        continue;
                    }

                    if (edge == 0 || chamfer == 5)
                    {
                        Color rim = ny > 0.82f
                            ? new Color(0.92f, 0.66f, 0.20f, 0.68f)
                            : new Color(0.32f, 0.36f, 0.44f, 0.55f);
                        tex.SetPixel(x, y, rim);
                        continue;
                    }

                    float baseShade = Mathf.Lerp(0.050f, 0.072f, ny);
                    float diag = ((x + y) % 6 == 0) ? 0.004f : 0f;
                    tex.SetPixel(x, y, new Color(baseShade + diag, baseShade + 0.008f + diag, baseShade + 0.018f + diag, 0.91f));
                }
            }

            tex.Apply(false, false);
            return tex;
        }

        private static Texture2D BuildModeCard(string bgPrefix, string fgPrefix, Color accentTint, int size)
        {
            Texture2D bgSrc = LoadArtifactByPrefix(bgPrefix);
            Texture2D fgSrc = LoadArtifactByPrefix(fgPrefix);
            Texture2D bg = bgSrc != null ? ResizeBilinear(bgSrc, size, size) : new Texture2D(size, size, TextureFormat.RGBA32, false);
            Texture2D fg = fgSrc != null ? ResizeBilinear(fgSrc, size, size) : null;
            if (bgSrc != null) UnityEngine.Object.DestroyImmediate(bgSrc);
            if (fgSrc != null) UnityEngine.Object.DestroyImmediate(fgSrc);

            var tex = new Texture2D(size, size, TextureFormat.RGBA32, false);
            for (int y = 0; y < size; y++)
            {
                float ny = (float)y / (size - 1);
                for (int x = 0; x < size; x++)
                {
                    float nx = (float)x / (size - 1);
                    int edge = Mathf.Min(Mathf.Min(x, size - 1 - x), Mathf.Min(y, size - 1 - y));
                    int chamfer = Mathf.Min(x, size - 1 - x) + Mathf.Min(y, size - 1 - y);

                    if (chamfer < 6)
                    {
                        tex.SetPixel(x, y, Color.clear);
                        continue;
                    }

                    if (edge <= 1 || chamfer == 6)
                    {
                        Color border = ny > 0.72f ? Color.Lerp(new Color(0.35f, 0.38f, 0.42f), accentTint, 0.75f) : new Color(0.24f, 0.27f, 0.32f, 0.95f);
                        tex.SetPixel(x, y, border);
                        continue;
                    }

                    Color b = bgSrc != null ? bg.GetPixel(x, y) : new Color(0.08f, 0.09f, 0.11f, 1f);
                    if (fg != null)
                    {
                        Color f = fg.GetPixel(x, y);
                        float rad = Vector2.Distance(new Vector2(nx, ny), new Vector2(0.56f, 0.56f));
                        float fgMask = Mathf.Clamp01(1f - Mathf.SmoothStep(0.18f, 0.60f, rad)) * 0.78f;
                        b = Color.Lerp(b, f, fgMask);
                    }

                    // Atmospheric color grading & top key glow
                    float topRim = Mathf.Pow(Mathf.Clamp01(ny), 2.5f) * 0.22f;
                    b = Color.Lerp(b, b * accentTint * 1.35f, 0.28f) + accentTint * topRim;

                    // Dark bottom 42% scrim so bottom-left typography pops
                    float bottomScrim = Mathf.SmoothStep(0.52f, 0.04f, ny);
                    b = Color.Lerp(b, new Color(0.04f, 0.05f, 0.06f, 1f), bottomScrim * 0.88f);

                    // Crisp 3px accent bar in bottom-left margin
                    if (x >= 12 && x <= 15 && y >= 14 && y <= 54)
                        b = Color.Lerp(b, accentTint, 0.92f);

                    b.a = 1f;
                    tex.SetPixel(x, y, b);
                }
            }

            UnityEngine.Object.DestroyImmediate(bg);
            if (fg != null) UnityEngine.Object.DestroyImmediate(fg);
            tex.Apply(false, false);
            return tex;
        }

        private static Texture2D LoadArtifactByPrefix(string prefix)
        {
            if (Directory.Exists(ArtifactDir))
            {
                string[] matches = Directory.GetFiles(ArtifactDir, prefix + "*.jpg");
                if (matches.Length == 0) matches = Directory.GetFiles(ArtifactDir, prefix + "*.png");
                if (matches.Length > 0)
                {
                    byte[] bytes = File.ReadAllBytes(matches[0]);
                    var tex = new Texture2D(2, 2, TextureFormat.RGBA32, false);
                    tex.LoadImage(bytes);
                    return tex;
                }
            }

            if (prefix.StartsWith("avatar_"))
            {
                string resCandidate = $"Assets/Resources/ScorchedAvatars/{prefix.TrimEnd('_')}.png";
                if (File.Exists(resCandidate))
                {
                    byte[] bytes = File.ReadAllBytes(resCandidate);
                    var tex = new Texture2D(2, 2, TextureFormat.RGBA32, false);
                    tex.LoadImage(bytes);
                    return tex;
                }
            }

            return null;
        }

        private static void SaveSpritePair(string name, Texture2D tex, bool nineSlice, float border)
        {
            if (tex == null) return;
            byte[] png = tex.EncodeToPNG();
            UnityEngine.Object.DestroyImmediate(tex);

            string p1 = $"{UiDir}/{name}.png";
            string p2 = $"{ResDir}/{name}.png";
            File.WriteAllBytes(p1, png);
            File.WriteAllBytes(p2, png);
            ConfigureSprite(p1, nineSlice, border);
            ConfigureSprite(p2, nineSlice, border);
        }

        private static void ConfigureSprite(string assetPath, bool nineSlice, float border)
        {
            AssetDatabase.ImportAsset(assetPath, ImportAssetOptions.ForceUpdate);
            if (AssetImporter.GetAtPath(assetPath) is TextureImporter imp)
            {
                imp.textureType = TextureImporterType.Sprite;
                imp.spriteImportMode = SpriteImportMode.Single;
                imp.alphaIsTransparency = true;
                imp.mipmapEnabled = false;
                imp.filterMode = FilterMode.Bilinear;
                imp.maxTextureSize = 512;
                imp.spriteBorder = nineSlice ? new Vector4(border, border, border, border) : Vector4.zero;
                imp.SaveAndReimport();
            }
        }

        private static Texture2D ResizeBilinear(Texture2D src, int w, int h)
        {
            RenderTexture rt = RenderTexture.GetTemporary(w, h, 0, RenderTextureFormat.ARGB32);
            RenderTexture prev = RenderTexture.active;
            Graphics.Blit(src, rt);
            RenderTexture.active = rt;
            var dst = new Texture2D(w, h, TextureFormat.RGBA32, false);
            dst.ReadPixels(new Rect(0, 0, w, h), 0, 0);
            dst.Apply(false, false);
            RenderTexture.active = prev;
            RenderTexture.ReleaseTemporary(rt);
            return dst;
        }
    }
}
#endif
