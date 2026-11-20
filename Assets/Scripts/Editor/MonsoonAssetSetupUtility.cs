using System;
using System.IO;
using System.Reflection;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;

namespace Scorched.EditorTools
{
    /// <summary>
    /// Synthesizes any remaining smooth organic Monsoon textures (zero voxel/block artifacts),
    /// configures TextureImporter settings across Assets/Textures/MonsoonDeluge/, builds the 3 URP Materials,
    /// registers the 3 custom shaders in GraphicsSettings.asset AlwaysIncludedShaders,
    /// and wires HypothermiaFrost_FullScreenPass into PC_Renderer and Mobile_Renderer.
    /// </summary>
    public static class MonsoonAssetSetupUtility
    {
        private const string TexDir = "Assets/Textures/MonsoonDeluge";
        private const string MatDir = "Assets/Materials/Monsoon";

        [MenuItem("Tools/SCORCHED/Setup/Configure Monsoon Assets")]
        public static void ConfigureAllMonsoonAssets()
        {
            Directory.CreateDirectory(TexDir);
            Directory.CreateDirectory(MatDir);

            GenerateRemainingSmoothTextures();
            AssetDatabase.Refresh(ImportAssetOptions.ForceUpdate);

            ConfigureTextureImporters();
            AssetDatabase.Refresh(ImportAssetOptions.ForceUpdate);

            BuildMaterialsAndRenderFeatures();
            BuildRuntimeManifest();
            EnsureAlwaysIncludedShaders();

            AssetDatabase.SaveAssets();
            Debug.Log("[MonsoonAssetSetupUtility] All Monsoon textures, materials, AlwaysIncludedShaders, RuntimeManifest, and URP FullScreenPass features configured successfully.");
        }

        private static void GenerateRemainingSmoothTextures()
        {
            WriteIfMissingOrSmooth("tex_flood_water_normal_b.png", BuildFloodWaterNormalB(512));
            WriteIfMissingOrSmooth("tex_rain_streak_hyperreal.png", BuildRainStreakHyperreal(128, 512));
            WriteIfMissingOrSmooth("tex_rain_ground_splash.png", BuildRainGroundSplash(512));
            WriteIfMissingOrSmooth("tex_wind_gale_mist_streak.png", BuildWindGaleMistStreak(512, 256));
            WriteIfMissingOrSmooth("tex_flood_event_fog_sheet.png", BuildFloodEventFogSheet(512));
            WriteIfMissingOrSmooth("tex_lightning_bolt_branch.png", BuildLightningBoltBranch(512));
            WriteIfMissingOrSmooth("tex_hypothermia_ice_frost.png", BuildHypothermiaIceFrost(512));
            WriteIfMissingOrSmooth("tex_lens_raindrops_normal.png", BuildLensRaindropsNormal(512));
            WriteIfMissingOrSmooth("tex_wall_flood_waterlogged.png", BuildWallFloodWaterlogged(512));
            WriteIfMissingOrSmooth("tex_wading_water_spray.png", BuildWadingWaterSpray(512));
            ImportOrKeepNanoBananaWakeTextures();
        }

        private static void ImportOrKeepNanoBananaWakeTextures()
        {
            const string artifactDir = @"C:\Users\JM\.gemini\antigravity\brain\a36b9384-20ca-483a-b0fc-07b4e8403a64";

            string wakeDst = Path.Combine(TexDir, "tex_player_bow_wake_foam.png");
            string wakeSrc = Path.Combine(artifactDir, "tex_player_bow_wake_foam_1794643359633.jpg");
            if (File.Exists(wakeSrc))
            {
                ConvertJpgArtifactToFeatherPng(wakeSrc, wakeDst, isNormalMap: false);
            }

            string rippleDst = Path.Combine(TexDir, "tex_player_ripple_ring_normal.png");
            string rippleSrc = Path.Combine(artifactDir, "tex_player_ripple_ring_normal_1794643409895.jpg");
            if (File.Exists(rippleSrc))
            {
                ConvertJpgArtifactToFeatherPng(rippleSrc, rippleDst, isNormalMap: true);
            }
        }

        private static float SmoothStep01(float edge0, float edge1, float x)
        {
            float t = Mathf.Clamp01((x - edge0) / Mathf.Max(0.0001f, edge1 - edge0));
            return t * t * (3f - 2f * t);
        }

        private static void ConvertJpgArtifactToFeatherPng(string srcPath, string dstPath, bool isNormalMap)
        {
            byte[] raw = File.ReadAllBytes(srcPath);
            // Match sRGB/linear encoding cleanly so EncodeToPNG never crushes gamma on JPGs
            var tmp = new Texture2D(2, 2, TextureFormat.RGBA32, false, isNormalMap);
            if (!tmp.LoadImage(raw))
            {
                UnityEngine.Object.DestroyImmediate(tmp);
                return;
            }

            int w = tmp.width;
            int h = tmp.height;
            Color32[] srcCols = tmp.GetPixels32();
            Color32[] dstCols = new Color32[srcCols.Length];

            for (int y = 0; y < h; y++)
            {
                float ny = ((float)y / (h - 1)) * 2f - 1f;
                for (int x = 0; x < w; x++)
                {
                    float nx = ((float)x / (w - 1)) * 2f - 1f;
                    float edgeDist = Mathf.Max(Mathf.Abs(nx), Mathf.Abs(ny));
                    float borderFade = 1f - SmoothStep01(0.88f, 0.99f, edgeDist);
                    int idx = y * w + x;
                    Color32 c = srcCols[idx];
                    if (isNormalMap)
                    {
                        byte r = (byte)Mathf.RoundToInt(Mathf.Lerp(128f, c.r, borderFade));
                        byte g = (byte)Mathf.RoundToInt(Mathf.Lerp(128f, c.g, borderFade));
                        byte b = (byte)Mathf.RoundToInt(Mathf.Lerp(255f, c.b, borderFade));
                        dstCols[idx] = new Color32(r, g, b, 255);
                    }
                    else
                    {
                        // Boost wake contrast cleanly while feathering outer borders to black
                        byte r = (byte)Mathf.Clamp(Mathf.RoundToInt(c.r * borderFade * 1.15f), 0, 255);
                        byte g = (byte)Mathf.Clamp(Mathf.RoundToInt(c.g * borderFade * 1.15f), 0, 255);
                        byte b = (byte)Mathf.Clamp(Mathf.RoundToInt(c.b * borderFade * 1.15f), 0, 255);
                        dstCols[idx] = new Color32(r, g, b, 255);
                    }
                }
            }

            var outTex = new Texture2D(w, h, TextureFormat.RGBA32, false, isNormalMap);
            outTex.SetPixels32(dstCols);
            outTex.Apply(false, false);
            File.WriteAllBytes(dstPath, outTex.EncodeToPNG());
            UnityEngine.Object.DestroyImmediate(tmp);
            UnityEngine.Object.DestroyImmediate(outTex);
        }

        private static Texture2D BuildWadingWaterSpray(int size)
        {
            var tex = new Texture2D(size, size, TextureFormat.RGBA32, false, false);
            var cols = new Color32[size * size];
            var rng = new System.Random(20261116);

            // Accumulate organic mist + spray droplets
            var accum = new float[size * size];
            for (int y = 0; y < size; y++)
            {
                float ny = ((float)y / (size - 1)) * 2f - 1f;
                float uBase = (float)y / size;
                for (int x = 0; x < size; x++)
                {
                    float nx = ((float)x / (size - 1)) * 2f - 1f;
                    float r = Mathf.Sqrt(nx * nx + ny * ny);
                    float ang = Mathf.Atan2(ny, nx);
                    float mistFbm = TileFbm((float)x / size * 1.5f, uBase * 1.5f, 5, 4, 419);
                    float ray = Mathf.Pow(0.5f + 0.5f * Mathf.Sin(ang * 11f + mistFbm * 3.2f), 1.8f);
                    float coreMist = Mathf.Exp(-r * r * 3.2f) * SmoothStep01(0.14f, 0.78f, mistFbm) * (0.65f + 0.35f * ray);
                    accum[y * size + x] = Mathf.Clamp01(coreMist * 1.35f);
                }
            }

            // Scatter crisp curved airborne liquid droplets (zero cubes/voxels)
            for (int d = 0; d < 120; d++)
            {
                double a = rng.NextDouble() * Math.PI * 2.0;
                double dist = 0.06 + Math.Pow(rng.NextDouble(), 0.7) * 0.74;
                float cx = (float)(0.5 + Math.Cos(a) * dist * 0.45);
                float cy = (float)(0.5 + Math.Sin(a) * dist * 0.45);
                float radPx = (float)(3.0 + rng.NextDouble() * 6.5);
                int minX = Mathf.Max(1, Mathf.FloorToInt(cx * size - radPx * 1.6f));
                int maxX = Mathf.Min(size - 2, Mathf.CeilToInt(cx * size + radPx * 1.6f));
                int minY = Mathf.Max(1, Mathf.FloorToInt(cy * size - radPx * 1.6f));
                int maxY = Mathf.Min(size - 2, Mathf.CeilToInt(cy * size + radPx * 1.6f));
                float fade = 1f - SmoothStep01(0.45f, 0.88f, (float)dist);

                for (int py = minY; py <= maxY; py++)
                {
                    float dy = py - cy * size;
                    for (int px = minX; px <= maxX; px++)
                    {
                        float dx = px - cx * size;
                        float d2 = (dx * dx + dy * dy) / (radPx * radPx);
                        if (d2 < 1.8f)
                        {
                            float drop = Mathf.Exp(-d2 * 2.2f) * fade;
                            int idx = py * size + px;
                            accum[idx] = Mathf.Clamp01(accum[idx] + drop * 0.92f);
                        }
                    }
                }
            }

            for (int y = 0; y < size; y++)
            {
                float ny = ((float)y / (size - 1)) * 2f - 1f;
                for (int x = 0; x < size; x++)
                {
                    float nx = ((float)x / (size - 1)) * 2f - 1f;
                    float edge = 1f - SmoothStep01(0.68f, 0.96f, Mathf.Sqrt(nx * nx + ny * ny));
                    float a = Mathf.Clamp01(accum[y * size + x] * edge * 1.65f);
                    byte ab = (byte)Mathf.RoundToInt(a * 255f);
                    cols[y * size + x] = new Color32(240, 248, 255, ab);
                }
            }

            tex.SetPixels32(cols);
            tex.Apply(false, false);
            return tex;
        }

        private static void WriteIfMissingOrSmooth(string fileName, Texture2D tex)
        {
            string fullPath = Path.Combine(TexDir, fileName);
            byte[] png = tex.EncodeToPNG();
            File.WriteAllBytes(fullPath, png);
            UnityEngine.Object.DestroyImmediate(tex);
        }

        private static float Hash2D(int x, int y, int period, int seed)
        {
            int px = ((x % period) + period) % period;
            int py = ((y % period) + period) % period;
            uint h = (uint)(px * 374761393 + py * 668265263 + seed * 1442695041);
            h = (h ^ (h >> 13)) * 1274126177u;
            return ((h ^ (h >> 16)) & 0x00FFFFFFu) / 16777215f;
        }

        private static float TileNoise(float u, float v, int period, int seed)
        {
            float fx = u * period;
            float fy = v * period;
            int ix = Mathf.FloorToInt(fx);
            int iy = Mathf.FloorToInt(fy);
            float tx = fx - ix;
            float ty = fy - iy;
            tx = tx * tx * (3f - 2f * tx);
            ty = ty * ty * (3f - 2f * ty);

            float a = Hash2D(ix, iy, period, seed);
            float b = Hash2D(ix + 1, iy, period, seed);
            float c = Hash2D(ix, iy + 1, period, seed);
            float d = Hash2D(ix + 1, iy + 1, period, seed);
            return Mathf.Lerp(Mathf.Lerp(a, b, tx), Mathf.Lerp(c, d, tx), ty);
        }

        private static float TileFbm(float u, float v, int basePeriod, int octaves, int seed)
        {
            float sum = 0f;
            float amp = 0.5f;
            float norm = 0f;
            int p = basePeriod;
            for (int o = 0; o < octaves; o++)
            {
                sum += TileNoise(u, v, p, seed + o * 19) * amp;
                norm += amp;
                amp *= 0.5f;
                p *= 2;
            }
            return norm > 0f ? sum / norm : 0f;
        }

        private static Texture2D BuildFloodWaterNormalB(int size)
        {
            var heights = new float[size * size];
            for (int y = 0; y < size; y++)
            {
                float v = (float)y / size;
                for (int x = 0; x < size; x++)
                {
                    float u = (float)x / size;
                    float warpU = TileFbm(u + 0.13f, v + 0.31f, 4, 3, 11) * 0.14f;
                    float warpV = TileFbm(u + 0.67f, v + 0.53f, 4, 3, 29) * 0.14f;
                    float swellA = Mathf.Sin((u + warpU * 0.5f) * Mathf.PI * 6f + (v + warpV * 0.5f) * Mathf.PI * 4f);
                    float swellB = Mathf.Sin((u - warpU * 0.4f) * Mathf.PI * 8f - (v + warpV * 0.4f) * Mathf.PI * 10f) * 0.55f;
                    float fbm = TileFbm(u + warpU, v + warpV, 6, 4, 47) * 1.4f;
                    heights[y * size + x] = swellA * 0.35f + swellB * 0.25f + fbm;
                }
            }

            var tex = new Texture2D(size, size, TextureFormat.RGBA32, false, true);
            var cols = new Color[size * size];
            float strength = 3.2f;
            for (int y = 0; y < size; y++)
            {
                int ym = (y - 1 + size) % size;
                int yp = (y + 1) % size;
                for (int x = 0; x < size; x++)
                {
                    int xm = (x - 1 + size) % size;
                    int xp = (x + 1) % size;
                    float dx = (heights[y * size + xp] - heights[y * size + xm]) * strength;
                    float dy = (heights[yp * size + x] - heights[ym * size + x]) * strength;
                    Vector3 n = new Vector3(-dx, -dy, 1f).normalized;
                    cols[y * size + x] = new Color(n.x * 0.5f + 0.5f, n.y * 0.5f + 0.5f, n.z * 0.5f + 0.5f, 1f);
                }
            }
            tex.SetPixels(cols);
            tex.Apply(false, false);
            return tex;
        }

        private static Texture2D BuildRainStreakHyperreal(int w, int h)
        {
            var tex = new Texture2D(w, h, TextureFormat.RGBA32, false, false);
            var cols = new Color[w * h];
            for (int y = 0; y < h; y++)
            {
                float v = (float)y / (h - 1);
                float envY = Mathf.Sin(v * Mathf.PI);
                envY = Mathf.Pow(Mathf.Clamp01(envY), 0.72f);
                float headBias = Mathf.Lerp(0.35f, 1.15f, Mathf.Pow(1f - v, 1.4f));
                for (int x = 0; x < w; x++)
                {
                    float dx = Mathf.Abs(((float)x / (w - 1)) - 0.5f) * 2f;
                    float core = Mathf.Exp(-dx * dx * 32f);
                    float halo = Mathf.Exp(-dx * dx * 8f) * 0.4f;
                    float alpha = Mathf.Clamp01((core + halo) * envY * headBias);
                    cols[y * w + x] = new Color(0.84f, 0.93f, 1.0f, alpha);
                }
            }
            tex.SetPixels(cols);
            tex.Apply(false, false);
            return tex;
        }

        private static Texture2D BuildRainGroundSplash(int size)
        {
            var tex = new Texture2D(size, size, TextureFormat.RGBA32, false, false);
            var cols = new Color[size * size];
            for (int y = 0; y < size; y++)
            {
                float ny = ((float)y / (size - 1)) * 2f - 1f;
                for (int x = 0; x < size; x++)
                {
                    float nx = ((float)x / (size - 1)) * 2f - 1f;
                    float r = Mathf.Sqrt(nx * nx + ny * ny);
                    float ang = Mathf.Atan2(ny, nx);
                    float outerRing = Mathf.Exp(-Mathf.Pow((r - 0.68f) / 0.055f, 2f));
                    float innerRing = Mathf.Exp(-Mathf.Pow((r - 0.38f) / 0.045f, 2f)) * 0.7f;
                    float petalMod = 0.65f + 0.35f * Mathf.Sin(ang * 14f + Mathf.Cos(ang * 7f));
                    float droplets = Mathf.Pow(Mathf.Max(0f, Mathf.Sin(ang * 19f + 1.2f)), 8f) *
                                     Mathf.Exp(-Mathf.Pow((r - 0.54f) / 0.16f, 2f)) * 0.65f;
                    float edgeFade = 1f - SmoothStep01(0.82f, 0.98f, r);
                    float alpha = Mathf.Clamp01((outerRing * petalMod + innerRing + droplets) * edgeFade);
                    cols[y * size + x] = new Color(0.86f, 0.94f, 1.0f, alpha);
                }
            }
            tex.SetPixels(cols);
            tex.Apply(false, false);
            return tex;
        }

        private static Texture2D BuildWindGaleMistStreak(int w, int h)
        {
            var tex = new Texture2D(w, h, TextureFormat.RGBA32, false, false);
            var cols = new Color[w * h];
            for (int y = 0; y < h; y++)
            {
                float ny = ((float)y / (h - 1)) * 2f - 1f;
                for (int x = 0; x < w; x++)
                {
                    float nx = ((float)x / (w - 1)) * 2f - 1f;
                    float u = (float)x / w;
                    float v = (float)y / h;
                    float fbm = TileFbm(u * 1.5f + 0.2f, v * 3.0f, 4, 4, 83);
                    float ellipse = Mathf.Exp(-(nx * nx * 2.1f + ny * ny * 7.5f));
                    float wisps = SmoothStep01(0.25f, 0.85f, fbm);
                    float alpha = Mathf.Clamp01(ellipse * wisps * 1.15f);
                    cols[y * w + x] = new Color(0.76f, 0.86f, 0.95f, alpha);
                }
            }
            tex.SetPixels(cols);
            tex.Apply(false, false);
            return tex;
        }

        private static Texture2D BuildFloodEventFogSheet(int size)
        {
            var tex = new Texture2D(size, size, TextureFormat.RGBA32, false, false);
            var cols = new Color[size * size];
            for (int y = 0; y < size; y++)
            {
                float ny = ((float)y / (size - 1)) * 2f - 1f;
                float v = (float)y / size;
                for (int x = 0; x < size; x++)
                {
                    float nx = ((float)x / (size - 1)) * 2f - 1f;
                    float u = (float)x / size;
                    float r2 = nx * nx + ny * ny;
                    float radial = Mathf.Clamp01(1f - SmoothStep01(0.18f, 0.95f, Mathf.Sqrt(r2)));
                    float cloud = TileFbm(u + 0.11f, v + 0.37f, 4, 4, 107);
                    float alpha = Mathf.Clamp01(radial * radial * SmoothStep01(0.2f, 0.88f, cloud) * 1.1f);
                    cols[y * size + x] = new Color(0.68f, 0.78f, 0.88f, alpha);
                }
            }
            tex.SetPixels(cols);
            tex.Apply(false, false);
            return tex;
        }

        private static Texture2D BuildLightningBoltBranch(int size)
        {
            var intensity = new float[size * size];
            var rng = new System.Random(20261114);

            void DrawSegment(Vector2 a, Vector2 b, float thickness, float energy)
            {
                Vector2 ab = b - a;
                float len2 = Mathf.Max(1e-5f, Vector2.Dot(ab, ab));
                int minX = Mathf.Max(0, Mathf.FloorToInt(Mathf.Min(a.x, b.x) - thickness * 4f));
                int maxX = Mathf.Min(size - 1, Mathf.CeilToInt(Mathf.Max(a.x, b.x) + thickness * 4f));
                int minY = Mathf.Max(0, Mathf.FloorToInt(Mathf.Min(a.y, b.y) - thickness * 4f));
                int maxY = Mathf.Min(size - 1, Mathf.CeilToInt(Mathf.Max(a.y, b.y) + thickness * 4f));
                for (int y = minY; y <= maxY; y++)
                {
                    for (int x = minX; x <= maxX; x++)
                    {
                        Vector2 p = new Vector2(x, y);
                        float t = Mathf.Clamp01(Vector2.Dot(p - a, ab) / len2);
                        Vector2 proj = a + ab * t;
                        float d = Vector2.Distance(p, proj);
                        float core = Mathf.Exp(-(d * d) / (thickness * thickness));
                        float glow = Mathf.Exp(-(d * d) / (thickness * thickness * 9.5f)) * 0.42f;
                        int idx = y * size + x;
                        intensity[idx] = Mathf.Max(intensity[idx], Mathf.Clamp01((core + glow) * energy));
                    }
                }
            }

            void TraceBolt(Vector2 start, Vector2 end, int depth, float thickness, float energy)
            {
                int steps = depth == 0 ? 18 : 10;
                Vector2 dir = (end - start).normalized;
                Vector2 perp = new Vector2(-dir.y, dir.x);
                float totalLen = Vector2.Distance(start, end);
                Vector2 prev = start;

                for (int i = 1; i <= steps; i++)
                {
                    float frac = (float)i / steps;
                    float jitterAmp = totalLen * (depth == 0 ? 0.085f : 0.06f) * Mathf.Sin(frac * Mathf.PI);
                    float jitter = ((float)rng.NextDouble() * 2f - 1f) * jitterAmp;
                    Vector2 next = Vector2.Lerp(start, end, frac) + perp * jitter;
                    if (i == steps) next = end;
                    DrawSegment(prev, next, thickness * Mathf.Lerp(1.05f, 0.55f, frac), energy);

                    if (depth < 2 && i > 1 && i < steps - 1 && rng.NextDouble() < (depth == 0 ? 0.34 : 0.28))
                    {
                        float side = rng.NextDouble() < 0.5 ? -1f : 1f;
                        Vector2 bDir = (dir + perp * side * (0.45f + (float)rng.NextDouble() * 0.45f)).normalized;
                        float bLen = totalLen * (depth == 0 ? 0.34f : 0.42f) * (1f - frac * 0.4f);
                        TraceBolt(next, next + bDir * bLen, depth + 1, thickness * 0.55f, energy * 0.72f);
                    }
                    prev = next;
                }
            }

            TraceBolt(new Vector2(size * 0.52f, size * 0.96f), new Vector2(size * 0.48f, size * 0.06f), 0, 5.2f, 1.0f);

            var tex = new Texture2D(size, size, TextureFormat.RGBA32, false, false);
            var cols = new Color[size * size];
            for (int i = 0; i < cols.Length; i++)
            {
                float v = intensity[i];
                Color c = Color.Lerp(new Color(0.32f, 0.68f, 1.0f, 1f), Color.white, Mathf.Pow(v, 1.4f));
                c.a = Mathf.Clamp01(v);
                cols[i] = c;
            }
            tex.SetPixels(cols);
            tex.Apply(false, false);
            return tex;
        }

        private static Texture2D BuildHypothermiaIceFrost(int size)
        {
            var tex = new Texture2D(size, size, TextureFormat.RGBA32, false, false);
            var cols = new Color[size * size];
            for (int y = 0; y < size; y++)
            {
                float ny = ((float)y / (size - 1)) * 2f - 1f;
                float v = (float)y / size;
                for (int x = 0; x < size; x++)
                {
                    float nx = ((float)x / (size - 1)) * 2f - 1f;
                    float u = (float)x / size;
                    float radial = Mathf.Sqrt(nx * nx * 0.85f + ny * ny);
                    float ang = Mathf.Atan2(ny, nx);
                    float spire = Mathf.Abs(Mathf.Sin(ang * 16f + TileFbm(u, v, 6, 3, 131) * 4.5f)) * 0.16f;
                    float crystal = TileFbm(u * 2.2f, v * 2.2f, 8, 4, 151);
                    float fine = TileFbm(u * 5.0f, v * 5.0f, 16, 3, 173);
                    float mask = Mathf.Clamp01((radial - 0.36f + spire + crystal * 0.38f + fine * 0.18f) * 1.55f);
                    float iceAlpha = SmoothStep01(0.18f, 0.92f, mask);
                    cols[y * size + x] = new Color(0.84f, 0.95f, 1.0f, iceAlpha);
                }
            }
            tex.SetPixels(cols);
            tex.Apply(false, false);
            return tex;
        }

        private static Texture2D BuildLensRaindropsNormal(int size)
        {
            var heights = new float[size * size];
            var rng = new System.Random(90125);
            for (int d = 0; d < 180; d++)
            {
                float cx = (float)rng.NextDouble() * size;
                float cy = (float)rng.NextDouble() * size;
                float radius = Mathf.Lerp(4f, 22f, Mathf.Pow((float)rng.NextDouble(), 1.9f));
                float stretchY = rng.NextDouble() < 0.3 ? 1.55f : 1.08f;

                int minX = Mathf.FloorToInt(cx - radius - 2);
                int maxX = Mathf.CeilToInt(cx + radius + 2);
                int minY = Mathf.FloorToInt(cy - radius * stretchY - 2);
                int maxY = Mathf.CeilToInt(cy + radius * stretchY + 2);

                for (int y = minY; y <= maxY; y++)
                {
                    int wy = ((y % size) + size) % size;
                    float dy = (y - cy) / (radius * stretchY);
                    for (int x = minX; x <= maxX; x++)
                    {
                        int wx = ((x % size) + size) % size;
                        float dx = (x - cx) / radius;
                        float r2 = dx * dx + dy * dy;
                        if (r2 < 1f)
                        {
                            float dome = Mathf.Sqrt(1f - r2) * radius * 0.08f;
                            int idx = wy * size + wx;
                            if (dome > heights[idx]) heights[idx] = dome;
                        }
                    }
                }
            }

            var tex = new Texture2D(size, size, TextureFormat.RGBA32, false, true);
            var cols = new Color[size * size];
            for (int y = 0; y < size; y++)
            {
                int ym = (y - 1 + size) % size;
                int yp = (y + 1) % size;
                for (int x = 0; x < size; x++)
                {
                    int xm = (x - 1 + size) % size;
                    int xp = (x + 1) % size;
                    float dx = (heights[y * size + xp] - heights[y * size + xm]) * 1.4f;
                    float dy = (heights[yp * size + x] - heights[ym * size + x]) * 1.4f;
                    Vector3 n = new Vector3(-dx, -dy, 1f).normalized;
                    cols[y * size + x] = new Color(n.x * 0.5f + 0.5f, n.y * 0.5f + 0.5f, n.z * 0.5f + 0.5f, 1f);
                }
            }
            tex.SetPixels(cols);
            tex.Apply(false, false);
            return tex;
        }

        private static Texture2D BuildWallFloodWaterlogged(int size)
        {
            var tex = new Texture2D(size, size, TextureFormat.RGBA32, false, false);
            var cols = new Color[size * size];
            for (int y = 0; y < size; y++)
            {
                float v = (float)y / size;
                for (int x = 0; x < size; x++)
                {
                    float u = (float)x / size;
                    float concrete = TileFbm(u, v, 8, 4, 211);
                    float drips = TileFbm(u * 4f, v * 0.7f, 6, 3, 223);
                    float waterLine = Mathf.Clamp01(1f - SmoothStep01(0.32f, 0.78f, v + drips * 0.24f - 0.12f));
                    Color drySoak = new Color(0.26f, 0.25f, 0.24f, 1f);
                    Color mudSoak = new Color(0.08f, 0.11f, 0.10f, 1f);
                    Color c = Color.Lerp(drySoak, mudSoak, waterLine);
                    float grit = Mathf.Lerp(0.78f, 1.16f, concrete);
                    c.r *= grit;
                    c.g *= grit;
                    c.b *= grit;
                    c.a = 1f;
                    cols[y * size + x] = c;
                }
            }
            tex.SetPixels(cols);
            tex.Apply(false, false);
            return tex;
        }

        private static void ConfigureTextureImporters()
        {
            string[] normalMaps =
            {
                "tex_flood_water_normal_a.png",
                "tex_flood_water_normal_b.png",
                "tex_night_storm_clouds_normal.png",
                "tex_lens_raindrops_normal.png"
            };

            foreach (string n in normalMaps)
            {
                ConfigureImporter(Path.Combine(TexDir, n), isNormal: true, wrapClamp: false);
            }

            ConfigureImporter(Path.Combine(TexDir, "tex_player_ripple_ring_normal.png"), isNormal: true, wrapClamp: true);

            string[] linearOrRepeatColor =
            {
                "tex_flood_churning_foam.png",
                "tex_flood_rain_ripples.png",
                "tex_night_storm_clouds_albedo.png",
                "tex_night_stars_moon_haze.png",
                "tex_wall_flood_waterlogged.png"
            };

            foreach (string t in linearOrRepeatColor)
            {
                ConfigureImporter(Path.Combine(TexDir, t), isNormal: false, wrapClamp: false);
            }

            // Wake foam keeps black-to-white RGB (opaque) with Clamp so shader samples .r cleanly
            var wakeImporter = AssetImporter.GetAtPath(Path.Combine(TexDir, "tex_player_bow_wake_foam.png")) as TextureImporter;
            if (wakeImporter != null)
            {
                wakeImporter.textureType = TextureImporterType.Default;
                wakeImporter.sRGBTexture = true;
                wakeImporter.wrapMode = TextureWrapMode.Clamp;
                wakeImporter.alphaIsTransparency = false;
                wakeImporter.SaveAndReimport();
            }

            string[] clampParticles =
            {
                "tex_rain_streak_hyperreal.png",
                "tex_rain_ground_splash.png",
                "tex_wind_gale_mist_streak.png",
                "tex_flood_event_fog_sheet.png",
                "tex_lightning_bolt_branch.png",
                "tex_hypothermia_ice_frost.png",
                "tex_wading_water_spray.png"
            };

            foreach (string p in clampParticles)
            {
                ConfigureImporter(Path.Combine(TexDir, p), isNormal: false, wrapClamp: true);
            }
        }

        private static void ConfigureImporter(string assetPath, bool isNormal, bool wrapClamp)
        {
            var importer = AssetImporter.GetAtPath(assetPath) as TextureImporter;
            if (importer == null) return;

            bool dirty = false;
            TextureImporterType desiredType = isNormal ? TextureImporterType.NormalMap : TextureImporterType.Default;
            if (importer.textureType != desiredType) { importer.textureType = desiredType; dirty = true; }
            if (importer.sRGBTexture != !isNormal) { importer.sRGBTexture = !isNormal; dirty = true; }
            TextureWrapMode desiredWrap = wrapClamp ? TextureWrapMode.Clamp : TextureWrapMode.Repeat;
            if (importer.wrapMode != desiredWrap) { importer.wrapMode = desiredWrap; dirty = true; }
            if (importer.alphaIsTransparency != (!isNormal && wrapClamp)) { importer.alphaIsTransparency = !isNormal && wrapClamp; dirty = true; }

            if (dirty)
            {
                importer.SaveAndReimport();
            }
        }

        private static Material CreateOrUpdateMaterial(string assetPath, string shaderName)
        {
            Shader shader = Shader.Find(shaderName);
            if (shader == null)
            {
                Debug.LogError($"[MonsoonAssetSetupUtility] Could not find shader '{shaderName}'.");
                return null;
            }

            var mat = AssetDatabase.LoadAssetAtPath<Material>(assetPath);
            if (mat == null)
            {
                mat = new Material(shader);
                AssetDatabase.CreateAsset(mat, assetPath);
            }
            else if (mat.shader != shader)
            {
                mat.shader = shader;
            }
            EditorUtility.SetDirty(mat);
            return mat;
        }

        private static Texture2D LoadTex(string fileName)
        {
            return AssetDatabase.LoadAssetAtPath<Texture2D>(Path.Combine(TexDir, fileName));
        }

        private static void BuildMaterialsAndRenderFeatures()
        {
            // 1. M_HyperRealisticFlood.mat
            var floodMat = CreateOrUpdateMaterial(Path.Combine(MatDir, "M_HyperRealisticFlood.mat"), "Scorched/Environment/ScorchedHyperRealisticFlood");
            if (floodMat != null)
            {
                floodMat.SetTexture("_NormalMapA", LoadTex("tex_flood_water_normal_a.png"));
                floodMat.SetTexture("_NormalMapB", LoadTex("tex_flood_water_normal_b.png"));
                floodMat.SetTexture("_RainRippleMap", LoadTex("tex_flood_rain_ripples.png"));
                floodMat.SetTexture("_FoamMap", LoadTex("tex_flood_churning_foam.png"));
                floodMat.SetTexture("_BowWakeFoamMap", LoadTex("tex_player_bow_wake_foam.png"));
                floodMat.SetColor("_ShallowColor", new Color(0.165f, 0.208f, 0.173f, 0.88f));
                floodMat.SetColor("_DeepColor", new Color(0.031f, 0.063f, 0.078f, 0.98f));
                floodMat.SetFloat("_FoamDepth", 0.55f);
                floodMat.SetFloat("_WaveAmplitude", 0.055f);
                floodMat.SetFloat("_WakeIntensity", 1.65f);
                EditorUtility.SetDirty(floodMat);
            }

            // 2. M_StormNightSkybox.mat
            var skyMat = CreateOrUpdateMaterial(Path.Combine(MatDir, "M_StormNightSkybox.mat"), "Scorched/Sky/ScorchedStormNightSkybox");
            if (skyMat != null)
            {
                skyMat.SetTexture("_CloudAlbedoTex", LoadTex("tex_night_storm_clouds_albedo.png"));
                skyMat.SetTexture("_CloudNormalTex", LoadTex("tex_night_storm_clouds_normal.png"));
                skyMat.SetTexture("_StarsHazeTex", LoadTex("tex_night_stars_moon_haze.png"));
                EditorUtility.SetDirty(skyMat);
            }

            // 3. M_HypothermiaFrost.mat
            var frostMat = CreateOrUpdateMaterial(Path.Combine(MatDir, "M_HypothermiaFrost.mat"), "Scorched/PostProcessing/ScorchedHypothermiaFrost");
            if (frostMat != null)
            {
                frostMat.SetTexture("_IceFrostTex", LoadTex("tex_hypothermia_ice_frost.png"));
                frostMat.SetTexture("_RaindropNormalTex", LoadTex("tex_lens_raindrops_normal.png"));
                frostMat.SetFloat("_HypothermiaNormalized", 0f);
                frostMat.SetFloat("_RainIntensity", 0f);
                EditorUtility.SetDirty(frostMat);

                WireFullScreenFeature("Assets/Settings/PC_Renderer.asset", frostMat);
                WireFullScreenFeature("Assets/Settings/Mobile_Renderer.asset", frostMat);
            }
        }

        private static void BuildRuntimeManifest()
        {
            const string resDir = "Assets/Resources";
            Directory.CreateDirectory(resDir);
            const string manifestPath = "Assets/Resources/MonsoonResourceManifest.asset";

            var manifest = AssetDatabase.LoadAssetAtPath<Scorched.Survival.MonsoonResourceManifest>(manifestPath);
            if (manifest == null)
            {
                manifest = ScriptableObject.CreateInstance<Scorched.Survival.MonsoonResourceManifest>();
                AssetDatabase.CreateAsset(manifest, manifestPath);
            }

            manifest.hyperRealisticFloodMat = AssetDatabase.LoadAssetAtPath<Material>(Path.Combine(MatDir, "M_HyperRealisticFlood.mat"));
            manifest.stormNightSkyboxMat = AssetDatabase.LoadAssetAtPath<Material>(Path.Combine(MatDir, "M_StormNightSkybox.mat"));
            manifest.hypothermiaFrostMat = AssetDatabase.LoadAssetAtPath<Material>(Path.Combine(MatDir, "M_HypothermiaFrost.mat"));

            manifest.rainStreakTex = LoadTex("tex_rain_streak_hyperreal.png");
            manifest.rainSplashTex = LoadTex("tex_rain_ground_splash.png");
            manifest.windMistTex = LoadTex("tex_wind_gale_mist_streak.png");
            manifest.eventFogSheetTex = LoadTex("tex_flood_event_fog_sheet.png");
            manifest.lightningBoltTex = LoadTex("tex_lightning_bolt_branch.png");
            manifest.wallFloodWaterloggedTex = LoadTex("tex_wall_flood_waterlogged.png");
            manifest.floodFoamTex = LoadTex("tex_flood_churning_foam.png");
            manifest.bowWakeFoamTex = LoadTex("tex_player_bow_wake_foam.png");
            manifest.rippleRingNormalTex = LoadTex("tex_player_ripple_ring_normal.png");
            manifest.wadingSprayTex = LoadTex("tex_wading_water_spray.png");

            EditorUtility.SetDirty(manifest);
        }

        private static void WireFullScreenFeature(string rendererAssetPath, Material frostMat)
        {
            var rendererData = AssetDatabase.LoadAssetAtPath<ScriptableRendererData>(rendererAssetPath);
            if (rendererData == null) return;

            const string featureName = "HypothermiaFrost_FullScreenPass";
            FullScreenPassRendererFeature targetFeature = null;
            for (int i = 0; i < rendererData.rendererFeatures.Count; i++)
            {
                if (rendererData.rendererFeatures[i] is FullScreenPassRendererFeature f && f.name == featureName)
                {
                    targetFeature = f;
                    break;
                }
            }

            if (targetFeature == null)
            {
                targetFeature = ScriptableObject.CreateInstance<FullScreenPassRendererFeature>();
                targetFeature.name = featureName;
                AssetDatabase.AddObjectToAsset(targetFeature, rendererAssetPath);
                rendererData.rendererFeatures.Add(targetFeature);

                // Keep m_RendererFeatureMap aligned
                var so = new SerializedObject(rendererData);
                var mapProp = so.FindProperty("m_RendererFeatureMap");
                if (mapProp != null && mapProp.isArray)
                {
                    if (AssetDatabase.TryGetGUIDAndLocalFileIdentifier(targetFeature, out string _, out long localId))
                    {
                        mapProp.arraySize = rendererData.rendererFeatures.Count;
                        mapProp.GetArrayElementAtIndex(mapProp.arraySize - 1).longValue = localId;
                        so.ApplyModifiedPropertiesWithoutUndo();
                    }
                }
            }

            targetFeature.passMaterial = frostMat;
            targetFeature.injectionPoint = FullScreenPassRendererFeature.InjectionPoint.AfterRenderingPostProcessing;
            targetFeature.requirements = ScriptableRenderPassInput.Color;
            targetFeature.SetActive(true);
            EditorUtility.SetDirty(targetFeature);
            EditorUtility.SetDirty(rendererData);
            rendererData.SetDirty();
        }

        private static void EnsureAlwaysIncludedShaders()
        {
            string[] shaderNames =
            {
                "Scorched/Environment/ScorchedHyperRealisticFlood",
                "Scorched/Sky/ScorchedStormNightSkybox",
                "Scorched/PostProcessing/ScorchedHypothermiaFrost"
            };

            var gsObj = AssetDatabase.LoadMainAssetAtPath("ProjectSettings/GraphicsSettings.asset");
            if (gsObj == null) return;

            var so = new SerializedObject(gsObj);
            var prop = so.FindProperty("m_AlwaysIncludedShaders");
            if (prop == null || !prop.isArray) return;

            bool changed = false;
            foreach (string sName in shaderNames)
            {
                Shader sh = Shader.Find(sName);
                if (sh == null) continue;

                bool found = false;
                for (int i = 0; i < prop.arraySize; i++)
                {
                    if (prop.GetArrayElementAtIndex(i).objectReferenceValue == sh)
                    {
                        found = true;
                        break;
                    }
                }
                if (!found)
                {
                    int idx = prop.arraySize;
                    prop.InsertArrayElementAtIndex(idx);
                    prop.GetArrayElementAtIndex(idx).objectReferenceValue = sh;
                    changed = true;
                }
            }

            if (changed)
            {
                so.ApplyModifiedPropertiesWithoutUndo();
                EditorUtility.SetDirty(gsObj);
            }
        }

        [MenuItem("Tools/SCORCHED/Setup/Bake Monsoon Flood Elevations & Player Interactor")]
        public static void BakeSceneElevationsAndPlayerPrefabs()
        {
            ConfigureAllMonsoonAssets();

            string[] prefabPaths =
            {
                "Assets/Prefabs/Player.prefab",
                "Assets/Prefabs/ScorchedPlayer.prefab"
            };

            foreach (string path in prefabPaths)
            {
                if (!File.Exists(path)) continue;
                GameObject root = PrefabUtility.LoadPrefabContents(path);
                if (root == null) continue;

                if (root.GetComponent<Scorched.Survival.FloodWaterInteractor>() == null)
                {
                    root.AddComponent<Scorched.Survival.FloodWaterInteractor>();
                }
                PrefabUtility.SaveAsPrefabAsset(root, path);
                PrefabUtility.UnloadPrefabContents(root);
                Debug.Log($"[MonsoonAssetSetupUtility] Attached FloodWaterInteractor to '{path}'.");
            }

            var shades = UnityEngine.Object.FindObjectsByType<Scorched.Survival.ShadeZoneBuilding>(FindObjectsInactive.Include, FindObjectsSortMode.None);
            float minBase = float.MaxValue;
            float maxBase = float.MinValue;
            for (int i = 0; i < shades.Length; i++)
            {
                if (shades[i] == null) continue;
                shades[i].ComputeElevationBounds();
                EditorUtility.SetDirty(shades[i]);
                if (shades[i].FoundationMinY < minBase) minBase = shades[i].FoundationMinY;
                if (shades[i].FoundationMinY > maxBase) maxBase = shades[i].FoundationMinY;
            }

            Scene activeScene = SceneManager.GetActiveScene();
            if (activeScene.IsValid())
            {
                EditorSceneManager.MarkSceneDirty(activeScene);
                EditorSceneManager.SaveScene(activeScene);
            }

            AssetDatabase.SaveAssets();
            Debug.Log($"[MonsoonAssetSetupUtility] Baked elevation bounds on {shades.Length} ShadeZoneBuildings (FoundationMinY range: {minBase:0.00}m .. {maxBase:0.00}m) and saved scene '{activeScene.path}'.");
        }
    }
}
