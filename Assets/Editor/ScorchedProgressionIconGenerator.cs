#if UNITY_EDITOR
using System;
using System.IO;
using UnityEditor;
using UnityEngine;

namespace Scorched.EditorTools
{
    public static class ScorchedProgressionIconGenerator
    {
        private const string TargetUiDir = "Assets/UI/ScorchedProgression";
        private const string TargetResDir = "Assets/Resources/ScorchedProgression";
        private const string NanoBananaRank1Artifact =
            "C:/Users/JM/.gemini/antigravity/brain/a36b9384-20ca-483a-b0fc-07b4e8403a64/rank_1_scavenger_1794650628439.jpg";

        [MenuItem("SCORCHED/Tools/Build Progression & Monetization Sprites")]
        public static void GenerateAllProgressionSprites()
        {
            EnsureFolder(TargetUiDir);
            EnsureFolder(TargetResDir);

            // 1. Auth & Currency Icons
            SaveSpritePair("icon_google_g", BuildGoogleGIcon(256));
            SaveSpritePair("icon_solar_credits", BuildSolarCreditsIcon(256));
            SaveSpritePair("icon_premium_pass_badge", BuildPremiumPassCrest(256));

            // 2. 5 Competitive Faction Rank Emblems
            SaveSpritePair("rank_1_scavenger", BuildRank1Scavenger(256));
            SaveSpritePair("rank_2_stalker", BuildRankEmblem(256, 2, new Color(0.62f, 0.68f, 0.76f), new Color(0.28f, 0.33f, 0.40f), new Color(0.45f, 0.85f, 1.0f)));
            SaveSpritePair("rank_3_vanguard", BuildRankEmblem(256, 3, new Color(0.98f, 0.74f, 0.22f), new Color(0.52f, 0.30f, 0.06f), new Color(1.0f, 0.88f, 0.42f)));
            SaveSpritePair("rank_4_solar_warden", BuildRankEmblem(256, 4, new Color(1.0f, 0.34f, 0.16f), new Color(0.58f, 0.08f, 0.06f), new Color(1.0f, 0.78f, 0.22f)));
            SaveSpritePair("rank_5_apex_survivor", BuildRankEmblem(256, 5, new Color(0.25f, 0.96f, 1.0f), new Color(0.10f, 0.32f, 0.56f), new Color(1.0f, 0.92f, 0.55f)));

            // 3. Battle Pass Reward Icons ("Season 1: Super El Nino")
            SaveSpritePair("bp_reward_knife_skin", BuildKnifeSkinIcon(256));
            SaveSpritePair("bp_reward_ak47_skin", BuildAk47SkinIcon(256));
            SaveSpritePair("bp_reward_supply_crate", BuildSupplyCrateIcon(256));
            SaveSpritePair("bp_reward_calling_card", BuildCallingCardIcon(256));
            SaveSpritePair("bp_reward_xp_boost", BuildXpBoostIcon(256));

            WirePrefabsAndScene();

            AssetDatabase.SaveAssets();
            AssetDatabase.Refresh();
            Debug.Log("[ScorchedProgressionIconGenerator] Generated all 13 progression & monetization sprites & wired prefabs/scene.");
        }

        public static void OpenLatestOAuthUrl()
        {
            string urlPath = Path.Combine(Application.dataPath, "../Temp/firebase_oauth_url.txt");
            if (File.Exists(urlPath))
            {
                string url = File.ReadAllText(urlPath).Trim();
                if (!string.IsNullOrEmpty(url))
                {
                    Application.OpenURL(url);
                    Debug.Log($"[ScorchedProgressionIconGenerator] Opened Firebase OAuth URL in browser: {url}");
                }
            }
        }

        private static void WirePrefabsAndScene()
        {
            string[] prefabPaths =
            {
                "Assets/Prefabs/ScorchedPlayer.prefab",
                "Assets/Prefabs/Player.prefab"
            };

            foreach (string path in prefabPaths)
            {
                if (!File.Exists(path)) continue;
                GameObject root = PrefabUtility.LoadPrefabContents(path);
                if (root == null) continue;

                bool dirty = false;
                if (root.GetComponent<Scorched.Backend.PlayerCloudIdentitySync>() == null)
                {
                    root.AddComponent<Scorched.Backend.PlayerCloudIdentitySync>();
                    dirty = true;
                }

                if (dirty)
                {
                    PrefabUtility.SaveAsPrefabAsset(root, path);
                    Debug.Log($"[ScorchedProgressionIconGenerator] Attached PlayerCloudIdentitySync to {path}");
                }
                PrefabUtility.UnloadPrefabContents(root);
            }

            if (!Application.isPlaying)
            {
                AssetDatabase.ImportAsset("Assets/Resources/ScorchedFirebaseConfig.json", ImportAssetOptions.ForceUpdate);
                var existing = UnityEngine.Object.FindFirstObjectByType<Scorched.Backend.ScorchedFirebaseManager>(FindObjectsInactive.Include);
                if (existing == null)
                {
                    var go = new GameObject("ScorchedFirebaseManager");
                    existing = go.AddComponent<Scorched.Backend.ScorchedFirebaseManager>();
                }
                existing.LoadConfigFromResources();
                EditorUtility.SetDirty(existing);
                UnityEditor.SceneManagement.EditorSceneManager.MarkSceneDirty(UnityEngine.SceneManagement.SceneManager.GetActiveScene());
                UnityEditor.SceneManagement.EditorSceneManager.SaveOpenScenes();
                Debug.Log($"[ScorchedProgressionIconGenerator] Synced ScorchedFirebaseManager in scene: {existing.FirebaseDatabaseUrl}");
            }
        }

        private static void EnsureFolder(string path)
        {
            string[] parts = path.Split('/');
            string cur = parts[0];
            for (int i = 1; i < parts.Length; i++)
            {
                string next = $"{cur}/{parts[i]}";
                if (!AssetDatabase.IsValidFolder(next))
                {
                    AssetDatabase.CreateFolder(cur, parts[i]);
                }
                cur = next;
            }
        }

        private static void SaveSpritePair(string baseName, Texture2D tex)
        {
            byte[] png = tex.EncodeToPNG();
            UnityEngine.Object.DestroyImmediate(tex);

            string uiPath = $"{TargetUiDir}/{baseName}.png";
            string resPath = $"{TargetResDir}/{baseName}.png";

            File.WriteAllBytes(uiPath, png);
            File.WriteAllBytes(resPath, png);

            ConfigureSpriteImporter(uiPath);
            ConfigureSpriteImporter(resPath);
        }

        private static void ConfigureSpriteImporter(string assetPath)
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
                imp.SaveAndReimport();
            }
        }

        private static Texture2D BuildRank1Scavenger(int size)
        {
            if (File.Exists(NanoBananaRank1Artifact))
            {
                try
                {
                    byte[] raw = File.ReadAllBytes(NanoBananaRank1Artifact);
                    var src = new Texture2D(2, 2, TextureFormat.RGBA32, false);
                    if (src.LoadImage(raw))
                    {
                        var outTex = new Texture2D(size, size, TextureFormat.RGBA32, false);
                        var pixels = new Color32[size * size];
                        for (int y = 0; y < size; y++)
                        {
                            float v = (y + 0.5f) / size;
                            for (int x = 0; x < size; x++)
                            {
                                float u = (x + 0.5f) / size;
                                Color c = src.GetPixelBilinear(u, v);
                                float lum = Mathf.Max(c.r, Mathf.Max(c.g, c.b));
                                float edgeDist = Vector2.Distance(new Vector2(u, v), new Vector2(0.5f, 0.5f));
                                float mask = SmoothStep(0.05f, 0.16f, lum) * (1f - SmoothStep(0.45f, 0.495f, edgeDist));
                                pixels[y * size + x] = new Color(c.r, c.g, c.b, mask);
                            }
                        }
                        UnityEngine.Object.DestroyImmediate(src);
                        outTex.SetPixels32(pixels);
                        outTex.Apply(false, false);
                        return outTex;
                    }
                    UnityEngine.Object.DestroyImmediate(src);
                }
                catch (Exception e)
                {
                    Debug.LogWarning($"[ScorchedProgressionIconGenerator] Fallback for rank_1_scavenger: {e.Message}");
                }
            }

            return BuildRankEmblem(size, 1, new Color(0.76f, 0.46f, 0.24f), new Color(0.32f, 0.18f, 0.10f), new Color(0.95f, 0.62f, 0.28f));
        }

        private static Texture2D BuildGoogleGIcon(int size)
        {
            var tex = new Texture2D(size, size, TextureFormat.RGBA32, false);
            var pixels = new Color32[size * size];

            Color blue = new Color(0.259f, 0.522f, 0.957f);
            Color red = new Color(0.918f, 0.263f, 0.208f);
            Color yellow = new Color(0.984f, 0.737f, 0.020f);
            Color green = new Color(0.204f, 0.659f, 0.325f);

            for (int y = 0; y < size; y++)
            {
                float py = ((y + 0.5f) / size - 0.5f) * 2f;
                for (int x = 0; x < size; x++)
                {
                    float px = ((x + 0.5f) / size - 0.5f) * 2f;
                    float r = Mathf.Sqrt(px * px + py * py);
                    float deg = Mathf.Atan2(py, px) * Mathf.Rad2Deg;
                    if (deg < 0f) deg += 360f;

                    // Outer dark disc + subtle white rim
                    float bgDisc = 1f - SmoothStep(0.88f, 0.92f, r);
                    Color col = new Color(0.10f, 0.12f, 0.15f, bgDisc * 0.92f);

                    // Ring of the 'G': radius [0.38 .. 0.66], gap on upper-right [12..46 deg]
                    float ringMask = (1f - SmoothStep(0.65f, 0.68f, r)) * SmoothStep(0.37f, 0.40f, r);
                    float gapCut = (deg >= 12f && deg <= 46f) ? 0f : 1f;
                    ringMask *= gapCut;

                    // Horizontal crossbar of the 'G' on right side
                    float barMask = 0f;
                    if (px >= 0.0f && px <= 0.66f && py >= -0.13f && py <= 0.13f && r <= 0.67f)
                    {
                        barMask = 1f - SmoothStep(0.11f, 0.14f, Mathf.Abs(py));
                    }

                    float gMask = Mathf.Max(ringMask, barMask);
                    if (gMask > 0.001f)
                    {
                        Color gCol = blue;
                        if (barMask > 0.5f || deg >= 315f || deg < 12f)
                            gCol = blue;
                        else if (deg >= 46f && deg < 148f)
                            gCol = red;
                        else if (deg >= 148f && deg < 222f)
                            gCol = yellow;
                        else
                            gCol = green;

                        col = Color.Lerp(col, new Color(gCol.r, gCol.g, gCol.b, 1f), gMask);
                        col.a = Mathf.Max(col.a, gMask);
                    }

                    pixels[y * size + x] = col;
                }
            }

            tex.SetPixels32(pixels);
            tex.Apply(false, false);
            return tex;
        }

        private static Texture2D BuildSolarCreditsIcon(int size)
        {
            var tex = new Texture2D(size, size, TextureFormat.RGBA32, false);
            var pixels = new Color32[size * size];

            for (int y = 0; y < size; y++)
            {
                float py = ((y + 0.5f) / size - 0.5f) * 2f;
                for (int x = 0; x < size; x++)
                {
                    float px = ((x + 0.5f) / size - 0.5f) * 2f;
                    float hexDist = HexDistance(px, py);
                    float alpha = 1f - SmoothStep(0.78f, 0.82f, hexDist);
                    if (alpha <= 0.001f)
                    {
                        pixels[y * size + x] = new Color32(0, 0, 0, 0);
                        continue;
                    }

                    float bevel = SmoothStep(0.64f, 0.78f, hexDist);
                    float innerRecess = 1f - SmoothStep(0.56f, 0.60f, hexDist);
                    float spec = Mathf.Clamp01((px * -0.6f + py * 0.8f) * 0.6f + 0.5f);

                    Color outerGold = Color.Lerp(new Color(0.85f, 0.52f, 0.08f), new Color(1.0f, 0.90f, 0.38f), spec);
                    Color innerBronze = Color.Lerp(new Color(0.32f, 0.18f, 0.04f), new Color(0.75f, 0.44f, 0.08f), spec * 0.7f);
                    Color c = Color.Lerp(outerGold, innerBronze, innerRecess * (1f - bevel));

                    // Embossed Sun Star in center
                    float r = Mathf.Sqrt(px * px + py * py);
                    float a = Mathf.Atan2(py, px);
                    float rays = Mathf.Cos(a * 8f) * 0.08f;
                    float sunCore = 1f - SmoothStep(0.24f + rays, 0.28f + rays, r);
                    float innerRing = (1f - SmoothStep(0.45f, 0.48f, r)) * SmoothStep(0.40f, 0.43f, r);

                    c = Color.Lerp(c, new Color(1.0f, 0.94f, 0.58f), Mathf.Max(sunCore, innerRing));
                    c.a = alpha;
                    pixels[y * size + x] = c;
                }
            }

            tex.SetPixels32(pixels);
            tex.Apply(false, false);
            return tex;
        }

        private static Texture2D BuildPremiumPassCrest(int size)
        {
            var tex = new Texture2D(size, size, TextureFormat.RGBA32, false);
            var pixels = new Color32[size * size];

            for (int y = 0; y < size; y++)
            {
                float py = ((y + 0.5f) / size - 0.5f) * 2f;
                for (int x = 0; x < size; x++)
                {
                    float px = ((x + 0.5f) / size - 0.5f) * 2f;
                    float ax = Mathf.Abs(px);

                    // Shield + wings silhouette
                    float shieldW = Mathf.Lerp(0.18f, 0.62f, Mathf.Clamp01((py + 0.78f) / 1.45f));
                    float shieldMask = (py >= -0.78f && py <= 0.68f)
                        ? 1f - SmoothStep(shieldW - 0.03f, shieldW + 0.03f, ax)
                        : 0f;

                    // Side wings
                    float wingY = py - (ax - 0.35f) * 0.55f;
                    float wingMask = (ax >= 0.32f && ax <= 0.90f && wingY >= -0.15f && wingY <= 0.42f)
                        ? 1f - SmoothStep(0.86f, 0.90f, ax)
                        : 0f;

                    float alpha = Mathf.Max(shieldMask, wingMask);
                    if (alpha <= 0.001f)
                    {
                        pixels[y * size + x] = new Color32(0, 0, 0, 0);
                        continue;
                    }

                    float r = Mathf.Sqrt(px * px + py * py);
                    float glow = Mathf.Exp(-r * 2.4f);
                    float stripe = Mathf.Sin((ay(py) + ax) * 26f) * 0.5f + 0.5f;

                    Color baseCol = Color.Lerp(new Color(0.16f, 0.11f, 0.04f), new Color(0.98f, 0.72f, 0.16f), glow * 0.9f + stripe * 0.25f);
                    if (r < 0.26f)
                    {
                        baseCol = Color.Lerp(baseCol, new Color(1.0f, 0.95f, 0.68f), 1f - SmoothStep(0.18f, 0.26f, r));
                    }
                    baseCol.a = alpha;
                    pixels[y * size + x] = baseCol;
                }
            }

            tex.SetPixels32(pixels);
            tex.Apply(false, false);
            return tex;
        }

        private static Texture2D BuildRankEmblem(int size, int tier, Color primary, Color darkMetal, Color coreGlow)
        {
            Texture2D baseSrc = null;
            if (File.Exists(NanoBananaRank1Artifact))
            {
                try
                {
                    byte[] raw = File.ReadAllBytes(NanoBananaRank1Artifact);
                    baseSrc = new Texture2D(2, 2, TextureFormat.RGBA32, false);
                    baseSrc.LoadImage(raw);
                }
                catch { baseSrc = null; }
            }

            var tex = new Texture2D(size, size, TextureFormat.RGBA32, false);
            var pixels = new Color32[size * size];

            for (int y = 0; y < size; y++)
            {
                float v = (y + 0.5f) / size;
                float py = (v - 0.5f) * 2f;
                for (int x = 0; x < size; x++)
                {
                    float u = (x + 0.5f) / size;
                    float px = (u - 0.5f) * 2f;
                    float ax = Mathf.Abs(px);
                    float r = Mathf.Sqrt(px * px + py * py);

                    // Angular tactical shield + tier-scaled side wings
                    float finSpread = 0.54f + tier * 0.055f;
                    float shieldHalfW = Mathf.Lerp(0.14f, finSpread, Mathf.Clamp01((py + 0.82f) / 1.52f));
                    float inShield = (py >= -0.82f && py <= 0.72f)
                        ? 1f - SmoothStep(shieldHalfW - 0.03f, shieldHalfW + 0.03f, ax)
                        : 0f;

                    // Starburst rays for high tiers (Tier 3, 4 & 5)
                    float rayMask = 0f;
                    if (tier >= 3)
                    {
                        float ang = Mathf.Atan2(py, px);
                        float spikes = Mathf.Cos(ang * (tier == 5 ? 12f : (tier == 4 ? 8f : 6f))) * (0.08f + tier * 0.02f);
                        rayMask = 1f - SmoothStep(0.58f + spikes, 0.63f + spikes, r);
                    }

                    float baseAlpha = 0f;
                    float metalDetail = 0.5f;
                    if (baseSrc != null)
                    {
                        Color sc = baseSrc.GetPixelBilinear(u, v);
                        float lum = sc.r * 0.3f + sc.g * 0.59f + sc.b * 0.11f;
                        float edgeDist = Vector2.Distance(new Vector2(u, v), new Vector2(0.5f, 0.5f));
                        baseAlpha = SmoothStep(0.05f, 0.16f, Mathf.Max(sc.r, Mathf.Max(sc.g, sc.b))) * (1f - SmoothStep(0.45f, 0.495f, edgeDist));
                        metalDetail = lum;
                    }

                    float alpha = Mathf.Max(baseAlpha, Mathf.Max(inShield, rayMask));
                    if (alpha <= 0.001f)
                    {
                        pixels[y * size + x] = new Color32(0, 0, 0, 0);
                        continue;
                    }

                    // Metallic bevel & weathered Nano Banana relief + stacked chevrons
                    float spec = Mathf.Clamp01((-px * 0.5f + py * 0.7f) * 0.5f + 0.5f);
                    float relief = Mathf.Lerp(spec, metalDetail * 1.35f, baseAlpha * 0.78f);
                    Color c = Color.Lerp(darkMetal, primary, Mathf.Clamp01(relief));

                    float chevAccum = 0f;
                    for (int k = 0; k < tier; k++)
                    {
                        float cy = -0.36f + k * 0.175f;
                        float chevronY = cy - ax * 0.62f;
                        float d = Mathf.Abs(py - chevronY);
                        if (ax < 0.36f)
                        {
                            chevAccum = Mathf.Max(chevAccum, 1f - SmoothStep(0.032f, 0.052f, d));
                        }
                    }

                    float centerStar = 1f - SmoothStep(0.11f, 0.18f, Vector2.Distance(new Vector2(px, py), new Vector2(0f, 0.28f)));
                    c = Color.Lerp(c, coreGlow, Mathf.Max(chevAccum, centerStar * 0.9f));
                    c.a = alpha;
                    pixels[y * size + x] = c;
                }
            }

            if (baseSrc != null) UnityEngine.Object.DestroyImmediate(baseSrc);
            tex.SetPixels32(pixels);
            tex.Apply(false, false);
            return tex;
        }

        private static Texture2D BuildKnifeSkinIcon(int size)
        {
            var tex = new Texture2D(size, size, TextureFormat.RGBA32, false);
            var pixels = new Color32[size * size];

            for (int y = 0; y < size; y++)
            {
                float py = ((y + 0.5f) / size - 0.5f) * 2f;
                for (int x = 0; x < size; x++)
                {
                    float px = ((x + 0.5f) / size - 0.5f) * 2f;
                    // Rotate -42 deg
                    float c45 = 0.743f, s45 = -0.669f;
                    float rx = px * c45 - py * s45;
                    float ry = px * s45 + py * c45;

                    float mask = 0f;
                    Color col = new Color(0.18f, 0.16f, 0.15f, 1f);

                    // Grip: rx [-0.72 .. -0.18]
                    if (rx >= -0.72f && rx <= -0.18f && Mathf.Abs(ry) <= 0.11f)
                    {
                        mask = 1f - SmoothStep(0.085f, 0.11f, Mathf.Abs(ry));
                        float gripRib = Mathf.Sin(rx * 55f) * 0.5f + 0.5f;
                        col = Color.Lerp(new Color(0.18f, 0.12f, 0.08f), new Color(0.85f, 0.48f, 0.12f), gripRib * 0.45f);
                    }
                    // Crossguard: rx [-0.18 .. -0.10]
                    else if (rx >= -0.18f && rx <= -0.10f && Mathf.Abs(ry) <= 0.22f)
                    {
                        mask = 1f - SmoothStep(0.19f, 0.22f, Mathf.Abs(ry));
                        col = new Color(0.95f, 0.68f, 0.18f);
                    }
                    // Damascus molten blade: rx [-0.10 .. +0.78]
                    else if (rx > -0.10f && rx <= 0.78f)
                    {
                        float t = Mathf.InverseLerp(-0.10f, 0.78f, rx);
                        float halfH = Mathf.Lerp(0.125f, 0.005f, t * t);
                        if (Mathf.Abs(ry) <= halfH + 0.02f)
                        {
                            mask = 1f - SmoothStep(halfH - 0.01f, halfH + 0.02f, Mathf.Abs(ry));
                            float damascus = Mathf.Sin(rx * 38f + Mathf.Sin(ry * 42f) * 2.5f) * 0.5f + 0.5f;
                            float edgeGlow = SmoothStep(halfH * 0.45f, halfH, Mathf.Abs(ry));
                            col = Color.Lerp(new Color(0.22f, 0.24f, 0.28f), new Color(1.0f, 0.58f, 0.12f), damascus * 0.65f + edgeGlow * 0.55f);
                        }
                    }

                    col.a = mask;
                    pixels[y * size + x] = col;
                }
            }

            tex.SetPixels32(pixels);
            tex.Apply(false, false);
            return tex;
        }

        private static Texture2D BuildAk47SkinIcon(int size)
        {
            var tex = new Texture2D(size, size, TextureFormat.RGBA32, false);
            var pixels = new Color32[size * size];

            for (int y = 0; y < size; y++)
            {
                float py = ((y + 0.5f) / size - 0.5f) * 2f;
                for (int x = 0; x < size; x++)
                {
                    float px = ((x + 0.5f) / size - 0.5f) * 2f;
                    float mask = 0f;
                    Color col = new Color(0.22f, 0.24f, 0.27f);

                    // Receiver body: px [-0.36..0.28], py [-0.02..0.15]
                    if (px >= -0.36f && px <= 0.28f && py >= -0.02f && py <= 0.15f)
                    {
                        mask = 1f;
                        col = Color.Lerp(new Color(0.18f, 0.19f, 0.22f), new Color(0.96f, 0.68f, 0.18f), SmoothStep(0.06f, 0.14f, py));
                    }
                    // Buttstock: px [-0.84..-0.36]
                    else if (px >= -0.84f && px < -0.36f)
                    {
                        float t = Mathf.InverseLerp(-0.36f, -0.84f, px);
                        float top = Mathf.Lerp(0.12f, 0.04f, t);
                        float bot = Mathf.Lerp(-0.02f, -0.22f, t);
                        if (py >= bot && py <= top)
                        {
                            mask = 1f;
                            col = new Color(0.72f, 0.48f, 0.18f);
                        }
                    }
                    // Handguard + Barrel: px [0.28..0.86]
                    else if (px > 0.28f && px <= 0.86f)
                    {
                        if (px <= 0.56f && py >= 0.01f && py <= 0.13f)
                        {
                            mask = 1f;
                            col = new Color(0.88f, 0.58f, 0.16f);
                        }
                        else if (py >= 0.06f && py <= 0.105f)
                        {
                            mask = 1f;
                            col = new Color(0.35f, 0.38f, 0.42f);
                        }
                        else if (px >= 0.78f && px <= 0.84f && py >= 0.10f && py <= 0.18f)
                        {
                            mask = 1f; // Front sight post
                            col = new Color(0.35f, 0.38f, 0.42f);
                        }
                    }

                    // Curved Banana Magazine: px [-0.02..0.22], py [-0.42..-0.02]
                    if (py < -0.02f && py >= -0.44f)
                    {
                        float curveX = 0.06f + Mathf.Pow((-py - 0.02f), 1.5f) * 0.38f;
                        if (Mathf.Abs(px - curveX) <= 0.075f)
                        {
                            mask = 1f;
                            col = new Color(0.95f, 0.62f, 0.14f);
                        }
                    }

                    // Pistol grip: px [-0.28..-0.14], py [-0.28..-0.02]
                    if (py < -0.02f && py >= -0.28f)
                    {
                        float gx = -0.18f + (py + 0.02f) * 0.28f;
                        if (Mathf.Abs(px - gx) <= 0.055f)
                        {
                            mask = 1f;
                            col = new Color(0.24f, 0.22f, 0.20f);
                        }
                    }

                    col.a = mask;
                    pixels[y * size + x] = col;
                }
            }

            tex.SetPixels32(pixels);
            tex.Apply(false, false);
            return tex;
        }

        private static Texture2D BuildSupplyCrateIcon(int size)
        {
            var tex = new Texture2D(size, size, TextureFormat.RGBA32, false);
            var pixels = new Color32[size * size];

            for (int y = 0; y < size; y++)
            {
                float py = ((y + 0.5f) / size - 0.5f) * 2f;
                for (int x = 0; x < size; x++)
                {
                    float px = ((x + 0.5f) / size - 0.5f) * 2f;
                    float ax = Mathf.Abs(px);
                    float ay = Mathf.Abs(py);

                    float box = 1f - SmoothStep(0.68f, 0.72f, Mathf.Max(ax, ay * 1.18f));
                    if (box <= 0.001f)
                    {
                        pixels[y * size + x] = new Color32(0, 0, 0, 0);
                        continue;
                    }

                    bool border = ax > 0.56f || ay * 1.18f > 0.56f;
                    bool crossConduit = Mathf.Abs(py) < 0.06f || Mathf.Abs(px) < 0.06f;

                    Color c = new Color(0.18f, 0.22f, 0.25f, box);
                    if (border) c = new Color(0.36f, 0.42f, 0.48f, box);
                    if (crossConduit) c = new Color(1.0f, 0.68f, 0.16f, box);

                    pixels[y * size + x] = c;
                }
            }

            tex.SetPixels32(pixels);
            tex.Apply(false, false);
            return tex;
        }

        private static Texture2D BuildCallingCardIcon(int size)
        {
            var tex = new Texture2D(size, size, TextureFormat.RGBA32, false);
            var pixels = new Color32[size * size];

            for (int y = 0; y < size; y++)
            {
                float py = ((y + 0.5f) / size - 0.5f) * 2f;
                for (int x = 0; x < size; x++)
                {
                    float px = ((x + 0.5f) / size - 0.5f) * 2f;
                    float ax = Mathf.Abs(px);
                    float ay = Mathf.Abs(py);

                    float card = (1f - SmoothStep(0.84f, 0.88f, ax)) * (1f - SmoothStep(0.46f, 0.50f, ay));
                    if (card <= 0.001f)
                    {
                        pixels[y * size + x] = new Color32(0, 0, 0, 0);
                        continue;
                    }

                    float horizon = SmoothStep(-0.35f, 0.45f, py);
                    float sun = 1f - SmoothStep(0.18f, 0.34f, Vector2.Distance(new Vector2(px, py), new Vector2(-0.25f, 0.05f)));
                    float stripe = Mathf.Sin((px - py * 0.5f) * 18f) * 0.5f + 0.5f;

                    Color c = Color.Lerp(new Color(0.14f, 0.06f, 0.04f), new Color(0.88f, 0.36f, 0.10f), horizon * 0.7f + stripe * 0.15f);
                    c = Color.Lerp(c, new Color(1.0f, 0.88f, 0.35f), sun);
                    if (ax > 0.79f || ay > 0.41f) c = new Color(0.96f, 0.65f, 0.14f);
                    c.a = card;
                    pixels[y * size + x] = c;
                }
            }

            tex.SetPixels32(pixels);
            tex.Apply(false, false);
            return tex;
        }

        private static Texture2D BuildXpBoostIcon(int size)
        {
            var tex = new Texture2D(size, size, TextureFormat.RGBA32, false);
            var pixels = new Color32[size * size];

            for (int y = 0; y < size; y++)
            {
                float py = ((y + 0.5f) / size - 0.5f) * 2f;
                for (int x = 0; x < size; x++)
                {
                    float px = ((x + 0.5f) / size - 0.5f) * 2f;
                    float ax = Mathf.Abs(px);
                    float hex = HexDistance(px, py);
                    float alpha = 1f - SmoothStep(0.76f, 0.80f, hex);
                    if (alpha <= 0.001f)
                    {
                        pixels[y * size + x] = new Color32(0, 0, 0, 0);
                        continue;
                    }

                    // Double upward cyan/gold chevrons
                    float chev1 = 1f - SmoothStep(0.045f, 0.07f, Mathf.Abs(py - (0.18f - ax * 0.75f)));
                    float chev2 = 1f - SmoothStep(0.045f, 0.07f, Mathf.Abs(py - (-0.12f - ax * 0.75f)));
                    if (ax > 0.42f) { chev1 = 0f; chev2 = 0f; }

                    float rim = SmoothStep(0.66f, 0.76f, hex);
                    Color c = Color.Lerp(new Color(0.06f, 0.18f, 0.26f), new Color(0.22f, 0.92f, 1.0f), rim * 0.85f);
                    c = Color.Lerp(c, new Color(1.0f, 0.86f, 0.28f), Mathf.Max(chev1, chev2));
                    c.a = alpha;
                    pixels[y * size + x] = c;
                }
            }

            tex.SetPixels32(pixels);
            tex.Apply(false, false);
            return tex;
        }

        private static float HexDistance(float px, float py)
        {
            float ax = Mathf.Abs(px);
            float ay = Mathf.Abs(py);
            return Mathf.Max(ax * 0.8660254f + ay * 0.5f, ay);
        }

        private static float ay(float v) => Mathf.Abs(v);

        private static float SmoothStep(float a, float b, float x)
        {
            float t = Mathf.Clamp01((x - a) / Mathf.Max(0.0001f, b - a));
            return t * t * (3f - 2f * t);
        }
    }
}
#endif
