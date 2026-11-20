#if UNITY_EDITOR
using System;
using System.IO;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;

namespace Scorched.EditorTools.Architecture
{
    /// <summary>
    /// Phase 2: Generates high-resolution seamless 1024x1024 PBR textures (Albedo, Tangent-Space Normal, Mask),
    /// creates architectural URP materials, and registers Scorched/IndustrialArchitecture into GraphicsSettings.
    /// </summary>
    public static class ScorchedArchitectureAssetBuilder
    {
        public const string TexDir = "Assets/Textures/Architecture_2ndFloor";
        public const string MatDir = "Assets/Materials/Architecture_2ndFloor";
        public const string ShaderName = "Scorched/IndustrialArchitecture";

        public const string MatAdminFloorPath = MatDir + "/M_AdminMezzanine_Floor.mat";
        public const string MatFoodFloorPath  = MatDir + "/M_FoodFactoryMezzanine_Floor.mat";
        public const string MatIBeamPath      = MatDir + "/M_Structural_IBeam_Girder.mat";
        public const string MatStairTreadPath = MatDir + "/M_StairTread_NonSlip.mat";

        [MenuItem("Tools/SCORCHED/2nd Floor/Phase 2 - Build Industrial PBR Textures & Materials")]
        public static void BuildAllAssets()
        {
            Directory.CreateDirectory(TexDir);
            Directory.CreateDirectory(MatDir);

            // 1. Generate 4 seamless 1024x1024 PBR Texture Sets
            var grating = BuildSteelGratingTextures(1024);
            var planks  = BuildHeavyFactoryPlanksTextures(1024);
            var ibeam   = BuildStructuralIBeamTextures(1024);
            var stair   = BuildNonSlipStairTreadTextures(1024);

            AssetDatabase.Refresh(ImportAssetOptions.ForceUpdate);

            Shader archShader = Shader.Find(ShaderName);
            if (archShader == null)
            {
                Debug.LogWarning($"[ScorchedArchitectureAssetBuilder] Could not find '{ShaderName}', falling back to URP Lit.");
                archShader = Shader.Find("Universal Render Pipeline/Lit");
            }
            else
            {
                EnsureAlwaysIncludedShader(archShader);
            }

            // 2. Build Materials matching M_AdminMezzanine_Floor, M_FoodFactoryMezzanine_Floor, M_Structural_IBeam_Girder, M_StairTread_NonSlip
            CreateOrUpdateMaterial(
                MatAdminFloorPath, archShader, grating,
                baseColor: new Color(0.78f, 0.80f, 0.82f, 1f),
                edgeWear:  new Color(0.32f, 0.17f, 0.09f, 1f),
                metallic:  0.88f, smoothness: 0.62f, bumpScale: 1.35f,
                useTriplanar: 0.25f, triplanarScale: 0.55f, rustAmt: 0.34f
            );

            CreateOrUpdateMaterial(
                MatFoodFloorPath, archShader, planks,
                baseColor: new Color(0.86f, 0.82f, 0.76f, 1f),
                edgeWear:  new Color(0.24f, 0.18f, 0.13f, 1f),
                metallic:  0.22f, smoothness: 0.42f, bumpScale: 1.25f,
                useTriplanar: 0.20f, triplanarScale: 0.45f, rustAmt: 0.28f
            );

            CreateOrUpdateMaterial(
                MatIBeamPath, archShader, ibeam,
                baseColor: new Color(0.68f, 0.70f, 0.69f, 1f),
                edgeWear:  new Color(0.34f, 0.17f, 0.09f, 1f),
                metallic:  0.82f, smoothness: 0.54f, bumpScale: 1.05f,
                useTriplanar: 0.85f, triplanarScale: 0.65f, rustAmt: 0.42f
            );

            CreateOrUpdateMaterial(
                MatStairTreadPath, archShader, stair,
                baseColor: new Color(0.84f, 0.84f, 0.84f, 1f),
                edgeWear:  new Color(0.36f, 0.19f, 0.10f, 1f),
                metallic:  0.85f, smoothness: 0.58f, bumpScale: 1.40f,
                useTriplanar: 0.05f, triplanarScale: 0.85f, rustAmt: 0.30f
            );

            AssetDatabase.SaveAssets();
            AssetDatabase.Refresh();
            Debug.Log("[ScorchedArchitectureAssetBuilder] Phase 2 PBR textures, shader registration, and architectural materials built successfully.");
        }

        private struct PbrTexSet
        {
            public Texture2D Albedo;
            public Texture2D Normal;
            public Texture2D Mask;
        }

        private static PbrTexSet BuildSteelGratingTextures(int size)
        {
            float[,] height = new float[size, size];
            Color32[] albedo = new Color32[size * size];
            Color32[] mask   = new Color32[size * size];

            int cells = 16; // 16x16 welded industrial bar cells per tile
            for (int y = 0; y < size; y++)
            {
                float v = (float)y / size;
                for (int x = 0; x < size; x++)
                {
                    float u = (float)x / size;
                    float nMacro = TileableFbm(u * 6f, v * 6f, 6);
                    float nMicro = TileableFbm(u * 28f, v * 28f, 28);
                    float nFine  = Hash2D(x & 511, y & 511) * 0.08f;

                    float gx = Mathf.Repeat(u * cells, 1f);
                    float gy = Mathf.Repeat(v * cells, 1f);
                    float dx = Mathf.Abs(gx - 0.5f);
                    float dy = Mathf.Abs(gy - 0.5f);

                    // Heavy primary steel bar + narrower perpendicular bearing bar + riveted frame edge
                    float barX = SmoothStep01(0.14f, 0.08f, dx);
                    float barY = SmoothStep01(0.10f, 0.05f, dy);
                    // Diagonal safety serration notches on top of main bars
                    float serration = Mathf.Sin((u + v) * 96f * Mathf.PI) * 0.5f + 0.5f;
                    float plateRim = Mathf.Max(SmoothStep01(0.03f, 0.01f, Mathf.Min(u, 1f - u)), SmoothStep01(0.03f, 0.01f, Mathf.Min(v, 1f - v)));

                    float isSolid = Mathf.Clamp01(Mathf.Max(Mathf.Max(barX, barY), plateRim));
                    // Dark perforated recess underneath
                    float hVal = isSolid * (0.68f + 0.16f * serration * barX + 0.10f * nMicro) + (1f - isSolid) * (0.12f + 0.08f * nMacro);
                    height[y, x] = hVal;

                    float rust = SmoothStep01(0.56f, 0.78f, nMacro + 0.25f * nMicro);
                    float grime = (1f - isSolid) * 0.65f + (1f - nMicro) * 0.12f;

                    Color steel = Color.Lerp(new Color(0.24f, 0.26f, 0.28f), new Color(0.42f, 0.44f, 0.46f), serration * barX * 0.65f + nMicro * 0.35f);
                    Color oxidized = new Color(0.32f, 0.16f, 0.09f);
                    Color baseCol = Color.Lerp(steel, oxidized, rust * 0.75f);
                    Color recessed = new Color(0.07f, 0.075f, 0.08f);
                    Color finalCol = Color.Lerp(recessed, baseCol, isSolid) * (1f - grime * 0.25f + nFine);
                    finalCol.a = 1f;

                    albedo[y * size + x] = (Color32)(Color)finalCol;

                    byte mR = (byte)(Mathf.Clamp01(isSolid * (0.92f - rust * 0.65f)) * 255f);
                    byte mG = (byte)(Mathf.Clamp01(0.22f + isSolid * 0.78f) * 255f);
                    byte mB = (byte)(Mathf.Clamp01(rust) * 255f);
                    byte mA = (byte)(Mathf.Clamp01(isSolid * (0.58f - rust * 0.35f + serration * 0.15f)) * 255f);
                    mask[y * size + x] = new Color32(mR, mG, mB, mA);
                }
            }

            return SavePbrSet("tex_mezzanine_steel_grating", size, height, albedo, mask, normalStrength: 3.4f);
        }

        private static PbrTexSet BuildHeavyFactoryPlanksTextures(int size)
        {
            float[,] height = new float[size, size];
            Color32[] albedo = new Color32[size * size];
            Color32[] mask   = new Color32[size * size];

            int plankCount = 8;
            for (int y = 0; y < size; y++)
            {
                float v = (float)y / size;
                int plankIdx = Mathf.FloorToInt(v * plankCount);
                float py = Mathf.Repeat(v * plankCount, 1f);
                float seamY = Mathf.Min(py, 1f - py);
                float plankSeed = HashInt(plankIdx * 73 + 11);

                for (int x = 0; x < size; x++)
                {
                    float u = (float)x / size;
                    float staggeredU = Mathf.Repeat(u * 2f + (plankIdx % 2) * 0.5f, 1f);
                    float seamX = Mathf.Min(staggeredU, 1f - staggeredU);

                    float groove = Mathf.Min(SmoothStep01(0.015f, 0.045f, seamY), SmoothStep01(0.008f, 0.025f, seamX));
                    float grain = TileableFbm(u * 4f + plankSeed * 7f, v * 48f, 48);
                    float wear  = TileableFbm(u * 10f, v * 10f, 10);

                    // Steel bolt heads near butt joints
                    float dxBolt = Mathf.Abs(staggeredU - 0.045f);
                    float dyBolt = Mathf.Abs(py - 0.25f);
                    float dyBolt2 = Mathf.Abs(py - 0.75f);
                    float bolt = Mathf.Max(
                        SmoothStep01(0.022f, 0.010f, Mathf.Sqrt(dxBolt * dxBolt + dyBolt * dyBolt * 0.25f)),
                        SmoothStep01(0.022f, 0.010f, Mathf.Sqrt(dxBolt * dxBolt + dyBolt2 * dyBolt2 * 0.25f))
                    );

                    float hVal = groove * (0.58f + 0.18f * grain + 0.08f * wear) + bolt * 0.22f;
                    height[y, x] = hVal;

                    Color woodLight = new Color(0.36f, 0.27f, 0.19f);
                    Color woodDark  = new Color(0.18f, 0.14f, 0.10f);
                    Color wood = Color.Lerp(woodDark, woodLight, 0.35f + grain * 0.45f + (plankSeed - 0.5f) * 0.22f);
                    // Oil stains in industrial food manufacturing deck
                    float oilStain = SmoothStep01(0.58f, 0.76f, wear);
                    wood = Color.Lerp(wood, new Color(0.10f, 0.09f, 0.08f), oilStain * 0.55f);
                    wood *= Mathf.Lerp(0.30f, 1.0f, groove);
                    Color finalCol = Color.Lerp(wood, new Color(0.38f, 0.36f, 0.34f), bolt);
                    finalCol.a = 1f;

                    albedo[y * size + x] = (Color32)(Color)finalCol;
                    byte mR = (byte)(Mathf.Clamp01(0.08f + bolt * 0.85f) * 255f);
                    byte mG = (byte)(Mathf.Clamp01(0.35f + groove * 0.65f) * 255f);
                    byte mB = (byte)(Mathf.Clamp01(oilStain * 0.8f) * 255f);
                    byte mA = (byte)(Mathf.Clamp01(0.24f + oilStain * 0.28f + bolt * 0.42f) * 255f);
                    mask[y * size + x] = new Color32(mR, mG, mB, mA);
                }
            }

            return SavePbrSet("tex_heavy_factory_planks", size, height, albedo, mask, normalStrength: 2.8f);
        }

        private static PbrTexSet BuildStructuralIBeamTextures(int size)
        {
            float[,] height = new float[size, size];
            Color32[] albedo = new Color32[size * size];
            Color32[] mask   = new Color32[size * size];

            for (int y = 0; y < size; y++)
            {
                float v = (float)y / size;
                for (int x = 0; x < size; x++)
                {
                    float u = (float)x / size;
                    float macro = TileableFbm(u * 6f, v * 6f, 6);
                    float brushed = TileableFbm(u * 40f, v * 8f, 40);
                    float streak = TileableFbm(u * 16f, v * 4f, 16);

                    // Subtle rivet line & welded flange seams
                    float rivetBand = SmoothStep01(0.06f, 0.01f, Mathf.Abs(Mathf.Repeat(v * 4f, 1f) - 0.12f));
                    float rivetCol = SmoothStep01(0.035f, 0.012f, Mathf.Abs(Mathf.Repeat(u * 8f, 1f) - 0.5f));
                    float rivet = rivetBand * rivetCol;

                    float paintChip = SmoothStep01(0.55f, 0.62f, macro * 0.7f + streak * 0.35f);
                    float hVal = 0.55f + brushed * 0.08f + paintChip * 0.04f + rivet * 0.25f;
                    height[y, x] = hVal;

                    Color sovietSteel = new Color(0.22f, 0.25f, 0.24f); // Cold Soviet industrial steel-olive charcoal
                    Color bareIron = new Color(0.34f, 0.35f, 0.37f);
                    Color rustCol = new Color(0.33f, 0.16f, 0.09f);

                    Color col = Color.Lerp(sovietSteel, bareIron, brushed * 0.35f + rivet * 0.5f);
                    col = Color.Lerp(col, rustCol, paintChip * 0.78f);

                    albedo[y * size + x] = (Color32)(Color)col;
                    byte mR = (byte)(Mathf.Clamp01(0.75f - paintChip * 0.45f) * 255f);
                    byte mG = (byte)(Mathf.Clamp01(0.78f + (1f - paintChip) * 0.22f) * 255f);
                    byte mB = (byte)(Mathf.Clamp01(paintChip) * 255f);
                    byte mA = (byte)(Mathf.Clamp01(0.46f - paintChip * 0.28f + brushed * 0.15f) * 255f);
                    mask[y * size + x] = new Color32(mR, mG, mB, mA);
                }
            }

            return SavePbrSet("tex_structural_ibeam_steel", size, height, albedo, mask, normalStrength: 2.2f);
        }

        private static PbrTexSet BuildNonSlipStairTreadTextures(int size)
        {
            float[,] height = new float[size, size];
            Color32[] albedo = new Color32[size * size];
            Color32[] mask   = new Color32[size * size];

            for (int y = 0; y < size; y++)
            {
                float v = (float)y / size;
                // Hazard yellow warning stripe on front stair nosing edge (v in 0..0.14)
                bool isNoseBand = v < 0.14f;
                for (int x = 0; x < size; x++)
                {
                    float u = (float)x / size;
                    float wear = TileableFbm(u * 8f, v * 8f, 8);
                    float micro = TileableFbm(u * 24f, v * 24f, 24);

                    // Alternating diamond-plate lugs (checkerboard 24x24 cells)
                    float cx = Mathf.Repeat(u * 24f, 1f) - 0.5f;
                    float cy = Mathf.Repeat(v * 24f, 1f) - 0.5f;
                    int cellId = (Mathf.FloorToInt(u * 24f) + Mathf.FloorToInt(v * 24f)) & 1;
                    float rx = cellId == 0 ? (cx + cy) * 0.7071f : (cx - cy) * 0.7071f;
                    float ry = cellId == 0 ? (-cx + cy) * 0.7071f : (cx + cy) * 0.7071f;
                    float diamond = SmoothStep01(0.11f, 0.06f, Mathf.Abs(rx)) * SmoothStep01(0.32f, 0.24f, Mathf.Abs(ry));

                    float hVal = 0.45f + diamond * 0.38f + micro * 0.08f;
                    height[y, x] = hVal;

                    Color treadMetal = Color.Lerp(new Color(0.20f, 0.21f, 0.23f), new Color(0.48f, 0.50f, 0.52f), diamond * 0.75f + wear * 0.25f);
                    if (isNoseBand)
                    {
                        float chevron = Mathf.Repeat((u * 10f) + (v * 5f), 1f);
                        Color hazYellow = new Color(0.76f, 0.54f, 0.10f);
                        Color hazBlack  = new Color(0.10f, 0.10f, 0.11f);
                        Color stripe = chevron < 0.55f ? hazYellow : hazBlack;
                        float paintScuff = SmoothStep01(0.50f, 0.72f, wear);
                        treadMetal = Color.Lerp(stripe, treadMetal, paintScuff * 0.60f);
                    }

                    float rust = SmoothStep01(0.62f, 0.80f, wear);
                    treadMetal = Color.Lerp(treadMetal, new Color(0.32f, 0.16f, 0.09f), rust * 0.50f);

                    albedo[y * size + x] = (Color32)(Color)treadMetal;
                    byte mR = (byte)(Mathf.Clamp01((isNoseBand ? 0.35f : 0.82f) + diamond * 0.15f - rust * 0.45f) * 255f);
                    byte mG = (byte)(Mathf.Clamp01(0.75f + diamond * 0.25f) * 255f);
                    byte mB = (byte)(Mathf.Clamp01(rust) * 255f);
                    byte mA = (byte)(Mathf.Clamp01(0.45f + diamond * 0.25f - rust * 0.25f) * 255f);
                    mask[y * size + x] = new Color32(mR, mG, mB, mA);
                }
            }

            return SavePbrSet("tex_stair_tread_nonslip", size, height, albedo, mask, normalStrength: 3.0f);
        }

        private static PbrTexSet SavePbrSet(string baseName, int size, float[,] height, Color32[] albedo, Color32[] mask, float normalStrength)
        {
            Color32[] normals = new Color32[size * size];
            for (int y = 0; y < size; y++)
            {
                int ym = (y - 1 + size) % size;
                int yp = (y + 1) % size;
                for (int x = 0; x < size; x++)
                {
                    int xm = (x - 1 + size) % size;
                    int xp = (x + 1) % size;

                    float dx = (height[y, xp] - height[y, xm]) * normalStrength;
                    float dy = (height[yp, x] - height[ym, x]) * normalStrength;
                    Vector3 n = new Vector3(-dx, -dy, 1f).normalized;
                    normals[y * size + x] = new Color32(
                        (byte)Mathf.Clamp(Mathf.RoundToInt((n.x * 0.5f + 0.5f) * 255f), 0, 255),
                        (byte)Mathf.Clamp(Mathf.RoundToInt((n.y * 0.5f + 0.5f) * 255f), 0, 255),
                        (byte)Mathf.Clamp(Mathf.RoundToInt((n.z * 0.5f + 0.5f) * 255f), 0, 255),
                        255
                    );
                }
            }

            string albPath = $"{TexDir}/{baseName}_albedo.png";
            string nrmPath = $"{TexDir}/{baseName}_normal.png";
            string mskPath = $"{TexDir}/{baseName}_mask.png";

            WritePng(albPath, size, albedo);
            WritePng(nrmPath, size, normals);
            WritePng(mskPath, size, mask);

            AssetDatabase.ImportAsset(albPath, ImportAssetOptions.ForceUpdate);
            AssetDatabase.ImportAsset(nrmPath, ImportAssetOptions.ForceUpdate);
            AssetDatabase.ImportAsset(mskPath, ImportAssetOptions.ForceUpdate);

            ConfigureImporter(albPath, isNormal: false, sRGB: true);
            ConfigureImporter(nrmPath, isNormal: true,  sRGB: false);
            ConfigureImporter(mskPath, isNormal: false, sRGB: false);

            return new PbrTexSet
            {
                Albedo = AssetDatabase.LoadAssetAtPath<Texture2D>(albPath),
                Normal = AssetDatabase.LoadAssetAtPath<Texture2D>(nrmPath),
                Mask   = AssetDatabase.LoadAssetAtPath<Texture2D>(mskPath)
            };
        }

        private static void WritePng(string assetPath, int size, Color32[] pixels)
        {
            var tex = new Texture2D(size, size, TextureFormat.RGBA32, false, false);
            tex.SetPixels32(pixels);
            tex.Apply();
            File.WriteAllBytes(assetPath, tex.EncodeToPNG());
            UnityEngine.Object.DestroyImmediate(tex);
        }

        private static void ConfigureImporter(string assetPath, bool isNormal, bool sRGB)
        {
            var imp = AssetImporter.GetAtPath(assetPath) as TextureImporter;
            if (imp == null) return;
            imp.textureType = isNormal ? TextureImporterType.NormalMap : TextureImporterType.Default;
            imp.sRGBTexture = sRGB;
            imp.wrapMode = TextureWrapMode.Repeat;
            imp.filterMode = FilterMode.Trilinear;
            imp.anisoLevel = 8;
            imp.mipmapEnabled = true;
            imp.maxTextureSize = 1024;
            imp.SaveAndReimport();
        }

        private static void CreateOrUpdateMaterial(
            string matPath,
            Shader shader,
            PbrTexSet texSet,
            Color baseColor,
            Color edgeWear,
            float metallic,
            float smoothness,
            float bumpScale,
            float useTriplanar,
            float triplanarScale,
            float rustAmt)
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

            mat.SetColor("_BaseColor", baseColor);
            mat.SetTexture("_BaseMap", texSet.Albedo);
            mat.SetTexture("_BumpMap", texSet.Normal);
            mat.SetFloat("_BumpScale", bumpScale);
            mat.SetTexture("_MaskMap", texSet.Mask);
            mat.SetFloat("_Metallic", metallic);
            mat.SetFloat("_Smoothness", smoothness);
            mat.SetFloat("_OcclusionStrength", 0.85f);
            mat.SetFloat("_UseTriplanar", useTriplanar);
            mat.SetFloat("_TriplanarScale", triplanarScale);
            mat.SetColor("_EdgeWearColor", edgeWear);
            mat.SetFloat("_RustAmount", rustAmt);
            mat.SetFloat("_VertexAOStrength", 0.65f);
            mat.enableInstancing = true;
            EditorUtility.SetDirty(mat);
        }

        private static void EnsureAlwaysIncludedShader(Shader shader)
        {
            if (shader == null) return;
            var gs = AssetDatabase.LoadAllAssetsAtPath("ProjectSettings/GraphicsSettings.asset");
            if (gs == null || gs.Length == 0) return;

            var so = new SerializedObject(gs[0]);
            var prop = so.FindProperty("m_AlwaysIncludedShaders");
            if (prop == null) return;

            for (int i = 0; i < prop.arraySize; i++)
            {
                if (prop.GetArrayElementAtIndex(i).objectReferenceValue == shader)
                    return;
            }

            int idx = prop.arraySize;
            prop.InsertArrayElementAtIndex(idx);
            prop.GetArrayElementAtIndex(idx).objectReferenceValue = shader;
            so.ApplyModifiedPropertiesWithoutUndo();
            AssetDatabase.SaveAssets();
        }

        private static float SmoothStep01(float edge0, float edge1, float x)
        {
            float denom = edge1 - edge0;
            if (Mathf.Abs(denom) < 1e-6f) return x >= edge1 ? 1f : 0f;
            float t = Mathf.Clamp01((x - edge0) / denom);
            return t * t * (3f - 2f * t);
        }

        private static float HashInt(int n)
        {
            uint x = (uint)n;
            x = (x ^ 61u) ^ (x >> 16);
            x *= 9u;
            x = x ^ (x >> 4);
            x *= 0x27d4eb2du;
            x = x ^ (x >> 15);
            return (x & 0xFFFFu) / 65535f;
        }

        private static float Hash2D(int ix, int iy)
        {
            return HashInt(ix * 374761393 + iy * 668265263);
        }

        private static float TileableValueNoise(float x, float y, int period)
        {
            int x0 = Mathf.FloorToInt(x);
            int y0 = Mathf.FloorToInt(y);
            float tx = x - x0;
            float ty = y - y0;
            tx = tx * tx * (3f - 2f * tx);
            ty = ty * ty * (3f - 2f * ty);

            int p = Mathf.Max(1, period);
            int ix0 = ((x0 % p) + p) % p;
            int iy0 = ((y0 % p) + p) % p;
            int ix1 = (ix0 + 1) % p;
            int iy1 = (iy0 + 1) % p;

            float a = Hash2D(ix0, iy0);
            float b = Hash2D(ix1, iy0);
            float c = Hash2D(ix0, iy1);
            float d = Hash2D(ix1, iy1);
            return Mathf.Lerp(Mathf.Lerp(a, b, tx), Mathf.Lerp(c, d, tx), ty);
        }

        private static float TileableFbm(float x, float y, int basePeriod)
        {
            float sum = 0f;
            float amp = 0.5f;
            int p = basePeriod;
            for (int o = 0; o < 4; o++)
            {
                sum += amp * TileableValueNoise(x, y, p);
                x *= 2f; y *= 2f; p *= 2; amp *= 0.5f;
            }
            return sum;
        }
    }
}
#endif
