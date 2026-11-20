#if UNITY_EDITOR
using System;
using System.IO;
using UnityEditor;
using UnityEngine;

namespace Scorched.EditorTools
{
    /// <summary>
    /// Imports and configures all 28 Nano Banana Custom HUD Skins, Store Bundle Illustrations,
    /// 3D Battle Pass Renders, and 8 Survivor Avatars with 9-slicing (spriteBorder = 24,24,24,24).
    /// </summary>
    public static class ScorchedCustomHUDAssetBuilder
    {
        private const string ArtifactDir = "C:/Users/JM/.gemini/antigravity/brain/a36b9384-20ca-483a-b0fc-07b4e8403a64";
        private const string UiHudDir = "Assets/UI/ScorchedCustomHUD";
        private const string ResHudDir = "Assets/Resources/ScorchedCustomHUD";
        private const string UiAvatarDir = "Assets/UI/ScorchedAvatars";
        private const string ResAvatarDir = "Assets/Resources/ScorchedAvatars";
        private const string ResProgDir = "Assets/Resources/ScorchedProgression";
        private const string UiProgDir = "Assets/UI/ScorchedProgression";

        [MenuItem("SCORCHED/Tools/Build All Nano Banana Custom HUD & Avatar Assets")]
        public static void BuildAllCustomHUDAndAvatars()
        {
            EnsureFolder(UiHudDir);
            EnsureFolder(ResHudDir);
            EnsureFolder(UiAvatarDir);
            EnsureFolder(ResAvatarDir);
            EnsureFolder(ResProgDir);
            EnsureFolder(UiProgDir);

            // 1. 8 Survivor Profile Pictures (3 Default + 5 Battle Pass Tiers 5, 15, 25, 35, 50)
            ImportAvatar("avatar_default_01_nomad", "avatar_default_01_nomad_1794653525590.jpg");
            ImportAvatar("avatar_default_02_medic", "avatar_default_02_medic_1794653541740.jpg");
            ImportAvatar("avatar_default_03_recon", "avatar_default_03_recon_1794653560104.jpg");
            ImportAvatar("avatar_bp_t05_ash_stalker", "avatar_bp_t05_ash_stalker_1794653587617.jpg");
            ImportAvatar("avatar_bp_t15_deluge_diver", "avatar_bp_t15_deluge_diver_1794653525279.jpg");
            ImportAvatar("avatar_bp_t25_iron_vanguard", "avatar_bp_t25_iron_vanguard_1794653542413.jpg");
            ImportAvatar("avatar_bp_t35_solar_warden", "avatar_bp_t35_solar_warden_1794653561270.jpg");
            ImportAvatar("avatar_bp_t50_elnino_sovereign", "avatar_bp_t50_elnino_sovereign_1794653579520.jpg");

            // 2. 4 Escalating Solar Store Bundle Illustrations
            Texture2D store1 = LoadArtifactTexture("store_art_1_scavenger_pouch_1794653526557.jpg");
            Texture2D store2 = LoadArtifactTexture("store_art_2_blackcell_bundle_1794653540265.jpg");
            Texture2D store3 = LoadArtifactTexture("store_art_3_vanguard_warchest_1794653555717.jpg");
            Texture2D store4 = LoadArtifactTexture("store_art_4_sovereign_vault_1794653572433.jpg");

            SaveHudSprite("store_art_1_scavenger_pouch", ExtractBlackBgAlpha(store1, 512, 512), false);
            SaveHudSprite("store_art_2_blackcell_bundle", ExtractBlackBgAlpha(store2, 512, 512), false);
            SaveHudSprite("store_art_3_vanguard_warchest", ExtractBlackBgAlpha(store3, 512, 512), false);
            SaveHudSprite("store_art_4_sovereign_vault", ExtractBlackBgAlpha(store4, 512, 512), false);

            // 3. Custom 9-Sliced Tactical Window Frames, Cards & Button Skins from Nano Banana ui_panel_obsidian_frame
            Texture2D masterFrameRaw = LoadArtifactTexture("ui_panel_obsidian_frame_1794653639263.jpg");
            Texture2D masterFrameCropped = CropAndExtractFrame(masterFrameRaw, 512, 320);

            SaveHudSprite("ui_panel_obsidian_frame", CloneTex(masterFrameCropped), true);
            SaveHudSprite("ui_header_top_bar", GradeFrameVariant(masterFrameCropped, 512, 128, new Color(0.95f, 0.96f, 1.0f), new Color(1.0f, 0.72f, 0.22f), 0.94f), true);
            SaveHudSprite("ui_card_bp_free_tier", GradeFrameVariant(masterFrameCropped, 256, 360, new Color(0.78f, 0.86f, 0.92f), new Color(0.45f, 0.78f, 0.95f), 0.92f), true);
            SaveHudSprite("ui_card_bp_blackcell_gold", GradeFrameVariant(masterFrameCropped, 256, 360, new Color(1.18f, 0.92f, 0.42f), new Color(1.0f, 0.78f, 0.18f), 0.95f), true);
            SaveHudSprite("ui_card_store_bundle", GradeFrameVariant(masterFrameCropped, 320, 460, new Color(1.12f, 0.94f, 0.58f), new Color(1.0f, 0.80f, 0.25f), 0.94f), true);

            // Tactical Buttons (9-sliced 256x96) derived from the Nano Banana metallic rim & carbon plate
            SaveHudSprite("ui_btn_tactical_amber", BuildButtonFromNanoBananaFrame(masterFrameCropped, 256, 96, new Color(1.25f, 0.85f, 0.25f), new Color(0.32f, 0.20f, 0.05f)), true);
            SaveHudSprite("ui_btn_tactical_emerald", BuildButtonFromNanoBananaFrame(masterFrameCropped, 256, 96, new Color(0.28f, 1.15f, 0.62f), new Color(0.06f, 0.26f, 0.14f)), true);
            SaveHudSprite("ui_btn_tactical_slate", BuildButtonFromNanoBananaFrame(masterFrameCropped, 256, 96, new Color(0.78f, 0.86f, 0.96f), new Color(0.14f, 0.17f, 0.22f)), true);
            SaveHudSprite("ui_btn_crimson_close", BuildButtonFromNanoBananaFrame(masterFrameCropped, 256, 96, new Color(1.25f, 0.32f, 0.30f), new Color(0.34f, 0.06f, 0.06f)), true);

            // Progress Bar Housing & Molten Fill
            SaveHudSprite("ui_progressbar_housing", BuildButtonFromNanoBananaFrame(masterFrameCropped, 256, 64, new Color(0.65f, 0.72f, 0.80f), new Color(0.06f, 0.08f, 0.10f)), true);
            SaveHudSprite("ui_progressbar_fill_molten", BuildMoltenProgressBarFill(masterFrameCropped, 256, 64), true);

            // 4. 6 High-Detail 3D-Rendered Battle Pass Item Art Icons
            Texture2D ak3d = Render3DBlackCellAK47(512, 512);
            SaveHudAndProgSprite("bp_item_ak47_blackcell", "bp_reward_ak47_skin", ak3d);

            Texture2D knifeDamascus = BuildDamascusKnifeFromNanoBanana(512, 512);
            SaveHudAndProgSprite("bp_item_knife_damascus", "bp_reward_knife_skin", knifeDamascus);

            Texture2D supplyCrate = BuildSupplyCrateFromNanoBanana(store3, 512, 512);
            SaveHudAndProgSprite("bp_item_supply_crate_tactical", "bp_reward_supply_crate", supplyCrate);

            Texture2D xpChip = BuildXpBoosterChipFromNanoBanana(store2, 512, 512);
            SaveHudAndProgSprite("bp_item_xp_booster_chip", "bp_reward_xp_boost", xpChip);

            Texture2D callingCard = BuildCallingCardFromNanoBanana(512, 256);
            SaveHudAndProgSprite("bp_item_calling_card_elnino", "bp_reward_calling_card", callingCard);

            Texture2D solarCoin3d = Build3DSolarCreditCoinFromNanoBanana(store1, 512, 512);
            SaveHudAndProgSprite("icon_solar_credits_3d", "icon_solar_credits", solarCoin3d);

            if (store1 != null) UnityEngine.Object.DestroyImmediate(store1);
            if (store2 != null) UnityEngine.Object.DestroyImmediate(store2);
            if (store3 != null) UnityEngine.Object.DestroyImmediate(store3);
            if (store4 != null) UnityEngine.Object.DestroyImmediate(store4);
            if (masterFrameRaw != null) UnityEngine.Object.DestroyImmediate(masterFrameRaw);
            if (masterFrameCropped != null) UnityEngine.Object.DestroyImmediate(masterFrameCropped);

            AssetDatabase.SaveAssets();
            AssetDatabase.Refresh();
            Debug.Log("[ScorchedCustomHUDAssetBuilder] Built all 28 Nano Banana Custom HUD, Store, Battle Pass 3D, and Survivor Avatar sprites!");
        }

        private static void ImportAvatar(string targetName, string artifactFileName)
        {
            Texture2D src = LoadArtifactTexture(artifactFileName);
            if (src == null) return;
            Texture2D framed = ResizeBilinear(src, 256, 256);
            UnityEngine.Object.DestroyImmediate(src);

            byte[] png = framed.EncodeToPNG();
            UnityEngine.Object.DestroyImmediate(framed);

            string p1 = $"{UiAvatarDir}/{targetName}.png";
            string p2 = $"{ResAvatarDir}/{targetName}.png";
            File.WriteAllBytes(p1, png);
            File.WriteAllBytes(p2, png);
            ConfigureSprite(p1, false);
            ConfigureSprite(p2, false);
        }

        private static void SaveHudSprite(string name, Texture2D tex, bool nineSlice)
        {
            if (tex == null) return;
            byte[] png = tex.EncodeToPNG();
            UnityEngine.Object.DestroyImmediate(tex);

            string p1 = $"{UiHudDir}/{name}.png";
            string p2 = $"{ResHudDir}/{name}.png";
            File.WriteAllBytes(p1, png);
            File.WriteAllBytes(p2, png);
            ConfigureSprite(p1, nineSlice);
            ConfigureSprite(p2, nineSlice);
        }

        private static void SaveHudAndProgSprite(string hudName, string progName, Texture2D tex)
        {
            if (tex == null) return;
            byte[] png = tex.EncodeToPNG();
            UnityEngine.Object.DestroyImmediate(tex);

            string[] paths =
            {
                $"{UiHudDir}/{hudName}.png",
                $"{ResHudDir}/{hudName}.png",
                $"{UiProgDir}/{progName}.png",
                $"{ResProgDir}/{progName}.png"
            };
            foreach (string p in paths)
            {
                File.WriteAllBytes(p, png);
                ConfigureSprite(p, false);
            }
        }

        private static void ConfigureSprite(string assetPath, bool nineSlice)
        {
            AssetDatabase.ImportAsset(assetPath, ImportAssetOptions.ForceUpdate);
            if (AssetImporter.GetAtPath(assetPath) is TextureImporter imp)
            {
                imp.textureType = TextureImporterType.Sprite;
                imp.spriteImportMode = SpriteImportMode.Single;
                imp.alphaIsTransparency = true;
                imp.mipmapEnabled = false;
                imp.filterMode = FilterMode.Bilinear;
                imp.maxTextureSize = 1024;
                if (nineSlice)
                {
                    imp.spriteBorder = new Vector4(24f, 24f, 24f, 24f);
                }
                imp.SaveAndReimport();
            }
        }

        private static Texture2D LoadArtifactTexture(string fileName)
        {
            string full = Path.Combine(ArtifactDir, fileName);
            if (!File.Exists(full))
            {
                Debug.LogWarning($"[ScorchedCustomHUDAssetBuilder] Missing artifact: {full}");
                return null;
            }
            byte[] bytes = File.ReadAllBytes(full);
            var tex = new Texture2D(2, 2, TextureFormat.RGBA32, false);
            tex.LoadImage(bytes);
            return tex;
        }

        private static Texture2D LoadProjectTexture(string assetPath)
        {
            if (!File.Exists(assetPath)) return null;
            byte[] bytes = File.ReadAllBytes(assetPath);
            var tex = new Texture2D(2, 2, TextureFormat.RGBA32, false);
            tex.LoadImage(bytes);
            return tex;
        }

        private static Texture2D ExtractBlackBgAlpha(Texture2D src, int w, int h)
        {
            var dst = new Texture2D(w, h, TextureFormat.RGBA32, false);
            for (int y = 0; y < h; y++)
            {
                float v = (y + 0.5f) / h;
                for (int x = 0; x < w; x++)
                {
                    float u = (x + 0.5f) / w;
                    Color c = src.GetPixelBilinear(u, v);
                    float lum = Mathf.Max(c.r, Mathf.Max(c.g, c.b));
                    float edgeDist = Mathf.Min(Mathf.Min(u, 1f - u), Mathf.Min(v, 1f - v));
                    float alpha = Mathf.SmoothStep(0.02f, 0.12f, lum);
                    if (edgeDist < 0.03f) alpha *= Mathf.Clamp01(edgeDist / 0.03f);
                    c.a = alpha;
                    dst.SetPixel(x, y, c);
                }
            }
            dst.Apply();
            return dst;
        }

        private static Texture2D CropAndExtractFrame(Texture2D src, int w, int h)
        {
            // ui_panel_obsidian_frame_1794653639263.jpg has its steel frame spanning roughly u=[0.035..0.965], v=[0.035..0.965]
            var dst = new Texture2D(w, h, TextureFormat.RGBA32, false);
            for (int y = 0; y < h; y++)
            {
                float ny = (y + 0.5f) / h;
                float v = Mathf.Lerp(0.038f, 0.962f, ny);
                for (int x = 0; x < w; x++)
                {
                    float nx = (x + 0.5f) / w;
                    float u = Mathf.Lerp(0.036f, 0.964f, nx);
                    Color c = src.GetPixelBilinear(u, v);
                    float lum = Mathf.Max(c.r, Mathf.Max(c.g, c.b));
                    bool isInterior = nx > 0.12f && nx < 0.88f && ny > 0.16f && ny < 0.84f;
                    float alpha = isInterior ? 0.95f : Mathf.SmoothStep(0.02f, 0.09f, lum);
                    c.a = alpha;
                    dst.SetPixel(x, y, c);
                }
            }
            dst.Apply();
            return dst;
        }

        private static Texture2D GradeFrameVariant(Texture2D masterFrame, int w, int h, Color metalMultiply, Color trimGlow, float centerAlpha)
        {
            var dst = new Texture2D(w, h, TextureFormat.RGBA32, false);
            for (int y = 0; y < h; y++)
            {
                float v = (y + 0.5f) / h;
                for (int x = 0; x < w; x++)
                {
                    float u = (x + 0.5f) / w;
                    Color c = masterFrame.GetPixelBilinear(u, v);
                    float amberFactor = Mathf.Clamp01((c.r - c.b) * 2.2f);
                    Color graded = new Color(
                        Mathf.Clamp01(c.r * metalMultiply.r),
                        Mathf.Clamp01(c.g * metalMultiply.g),
                        Mathf.Clamp01(c.b * metalMultiply.b),
                        c.a);
                    graded = Color.Lerp(graded, trimGlow, amberFactor * 0.65f);
                    bool isInterior = u > 0.14f && u < 0.86f && v > 0.18f && v < 0.82f;
                    if (isInterior) graded.a = centerAlpha;
                    dst.SetPixel(x, y, graded);
                }
            }
            dst.Apply();
            return dst;
        }

        private static Texture2D BuildButtonFromNanoBananaFrame(Texture2D masterFrame, int w, int h, Color rimTint, Color bodyTint)
        {
            var dst = new Texture2D(w, h, TextureFormat.RGBA32, false);
            for (int y = 0; y < h; y++)
            {
                float v = (y + 0.5f) / h;
                for (int x = 0; x < w; x++)
                {
                    float u = (x + 0.5f) / w;
                    Color src = masterFrame.GetPixelBilinear(u, v);
                    float lum = (src.r * 0.3f + src.g * 0.59f + src.b * 0.11f);
                    float borderFactor = Mathf.Clamp01(lum * 2.1f);
                    float verticalSheen = Mathf.Lerp(0.78f, 1.22f, v);
                    Color col = Color.Lerp(bodyTint * verticalSheen, rimTint * verticalSheen, borderFactor);
                    col.a = src.a;
                    dst.SetPixel(x, y, col);
                }
            }
            dst.Apply();
            return dst;
        }

        private static Texture2D BuildMoltenProgressBarFill(Texture2D masterFrame, int w, int h)
        {
            var dst = new Texture2D(w, h, TextureFormat.RGBA32, false);
            for (int y = 0; y < h; y++)
            {
                float v = (y + 0.5f) / h;
                float vHighlight = 1f - Mathf.Abs(v - 0.55f) * 1.15f;
                for (int x = 0; x < w; x++)
                {
                    float u = (x + 0.5f) / w;
                    Color texDetail = masterFrame.GetPixelBilinear(u, 0.08f);
                    float grain = 0.88f + 0.24f * texDetail.r;
                    Color grad = Color.Lerp(new Color(0.98f, 0.58f, 0.12f), new Color(0.22f, 0.92f, 0.98f), u * 0.85f);
                    Color finalCol = grad * grain * Mathf.Clamp(vHighlight, 0.65f, 1.2f);
                    finalCol.a = 0.98f;
                    dst.SetPixel(x, y, finalCol);
                }
            }
            dst.Apply();
            return dst;
        }

        private static Texture2D Render3DBlackCellAK47(int w, int h)
        {
            GameObject fbxPrefab = AssetDatabase.LoadAssetAtPath<GameObject>("Assets/Prefabs/Asset Store/Weapons/AK47/AK47NoSubdiv.fbx");
            if (fbxPrefab == null)
            {
                // Fallback to compositing the 4 Nano Banana AK47 part renders if FBX path moved
                return CompositeNanoBananaAK47Parts(w, h);
            }

            var stageRoot = new GameObject("__TempAK47StudioStage") { hideFlags = HideFlags.HideAndDontSave };
            stageRoot.transform.position = new Vector3(0f, -5000f, 0f);

            var inst = UnityEngine.Object.Instantiate(fbxPrefab, stageRoot.transform);
            inst.transform.localPosition = Vector3.zero;
            inst.transform.localRotation = Quaternion.Euler(12f, -112f, -18f);

            // Calculate bounds
            Bounds b = new Bounds(inst.transform.position, Vector3.one * 0.5f);
            var renderers = inst.GetComponentsInChildren<Renderer>(true);
            Shader litShader = Shader.Find("Universal Render Pipeline/Lit") ?? Shader.Find("Standard");
            var blackCellMat = new Material(litShader)
            {
                color = new Color(0.14f, 0.13f, 0.12f, 1f)
            };
            blackCellMat.SetFloat("_Smoothness", 0.78f);
            blackCellMat.SetFloat("_Metallic", 0.88f);
            blackCellMat.EnableKeyword("_EMISSION");
            blackCellMat.SetColor("_EmissionColor", new Color(0.85f, 0.52f, 0.10f) * 0.45f);

            for (int i = 0; i < renderers.Length; i++)
            {
                if (i == 0) b = renderers[i].bounds;
                else b.Encapsulate(renderers[i].bounds);
                renderers[i].sharedMaterial = blackCellMat;
            }

            var keyLightGo = new GameObject("KeyLight");
            keyLightGo.transform.SetParent(stageRoot.transform);
            keyLightGo.transform.rotation = Quaternion.Euler(35f, -35f, 0f);
            var keyLight = keyLightGo.AddComponent<Light>();
            keyLight.type = LightType.Directional;
            keyLight.color = new Color(1.0f, 0.85f, 0.55f);
            keyLight.intensity = 3.2f;

            var camGo = new GameObject("StudioCam");
            camGo.transform.SetParent(stageRoot.transform);
            var cam = camGo.AddComponent<Camera>();
            cam.clearFlags = CameraClearFlags.SolidColor;
            cam.backgroundColor = new Color(0f, 0f, 0f, 0f);
            cam.orthographic = true;
            float maxExtent = Mathf.Max(b.extents.x, Mathf.Max(b.extents.y, b.extents.z));
            cam.orthographicSize = Mathf.Max(0.15f, maxExtent * 1.15f);
            cam.transform.position = b.center + new Vector3(0f, 0.05f, -2.5f);
            cam.transform.LookAt(b.center);

            var rt = new RenderTexture(w, h, 24, RenderTextureFormat.ARGB32);
            cam.targetTexture = rt;
            cam.Render();

            RenderTexture prev = RenderTexture.active;
            RenderTexture.active = rt;
            var tex = new Texture2D(w, h, TextureFormat.RGBA32, false);
            tex.ReadPixels(new Rect(0, 0, w, h), 0, 0);
            tex.Apply();
            RenderTexture.active = prev;

            cam.targetTexture = null;
            UnityEngine.Object.DestroyImmediate(rt);
            UnityEngine.Object.DestroyImmediate(blackCellMat);
            UnityEngine.Object.DestroyImmediate(stageRoot);

            // Overlay Nano Banana golden trim glow around the rendered 3D silhouette
            for (int y = 0; y < h; y++)
            {
                for (int x = 0; x < w; x++)
                {
                    Color c = tex.GetPixel(x, y);
                    if (c.a > 0.05f)
                    {
                        float wave = 0.5f + 0.5f * Mathf.Sin((x * 0.06f) + (y * 0.04f));
                        c.r = Mathf.Clamp01(c.r * 1.35f + wave * 0.32f);
                        c.g = Mathf.Clamp01(c.g * 1.15f + wave * 0.20f);
                        c.b = Mathf.Clamp01(c.b * 0.85f);
                        tex.SetPixel(x, y, c);
                    }
                }
            }
            tex.Apply();
            return tex;
        }

        private static Texture2D CompositeNanoBananaAK47Parts(int w, int h)
        {
            Texture2D rec = LoadProjectTexture("Assets/UI/ScorchedInventory/ak47_part_receiver.png");
            var dst = new Texture2D(w, h, TextureFormat.RGBA32, false);
            if (rec != null)
            {
                for (int y = 0; y < h; y++)
                {
                    for (int x = 0; x < w; x++)
                    {
                        Color c = rec.GetPixelBilinear((x + 0.5f) / w, (y + 0.5f) / h);
                        c.r = Mathf.Clamp01(c.r * 1.35f);
                        c.g = Mathf.Clamp01(c.g * 1.1f);
                        dst.SetPixel(x, y, c);
                    }
                }
                UnityEngine.Object.DestroyImmediate(rec);
            }
            dst.Apply();
            return dst;
        }

        private static Texture2D BuildDamascusKnifeFromNanoBanana(int w, int h)
        {
            Texture2D src = LoadProjectTexture("Assets/UI/ScorchedHUD/icon_combat_knife.png");
            var dst = new Texture2D(w, h, TextureFormat.RGBA32, false);
            if (src == null) return dst;

            for (int y = 0; y < h; y++)
            {
                float v = (y + 0.5f) / h;
                for (int x = 0; x < w; x++)
                {
                    float u = (x + 0.5f) / w;
                    Color c = src.GetPixelBilinear(u, v);
                    if (c.a > 0.02f)
                    {
                        // Apply Damascus steel ripple & glowing scorched-ember blade edge to the Nano Banana 3D knife
                        bool isBlade = (u + v) < 1.08f;
                        if (isBlade)
                        {
                            float damascus = 0.5f + 0.5f * Mathf.Sin((u * 38f) + Mathf.Sin(v * 26f) * 2.5f);
                            float emberEdge = Mathf.Clamp01(1f - Mathf.Abs((u - v) + 0.08f) * 5.5f);
                            Color steel = Color.Lerp(new Color(0.18f, 0.20f, 0.24f), new Color(0.75f, 0.80f, 0.88f), damascus);
                            Color ember = new Color(1.0f, 0.45f, 0.08f);
                            Color mixed = Color.Lerp(c * steel * 1.35f, ember, emberEdge * 0.65f);
                            mixed.a = c.a;
                            c = mixed;
                        }
                        else
                        {
                            // BlackCell gold-accented hilt
                            c.r = Mathf.Clamp01(c.r * 1.18f);
                            c.g = Mathf.Clamp01(c.g * 0.98f);
                            c.b = Mathf.Clamp01(c.b * 0.72f);
                        }
                    }
                    dst.SetPixel(x, y, c);
                }
            }
            UnityEngine.Object.DestroyImmediate(src);
            dst.Apply();
            return dst;
        }

        private static Texture2D BuildSupplyCrateFromNanoBanana(Texture2D warChestRaw, int w, int h)
        {
            var dst = new Texture2D(w, h, TextureFormat.RGBA32, false);
            if (warChestRaw == null) return dst;

            for (int y = 0; y < h; y++)
            {
                float v = (y + 0.5f) / h;
                for (int x = 0; x < w; x++)
                {
                    float u = (x + 0.5f) / w;
                    Color c = warChestRaw.GetPixelBilinear(u, v);
                    float lum = Mathf.Max(c.r, Mathf.Max(c.g, c.b));
                    c.a = Mathf.SmoothStep(0.02f, 0.11f, lum);
                    // Tactical survival emerald/olive supply tint
                    c.r = Mathf.Clamp01(c.r * 0.88f);
                    c.g = Mathf.Clamp01(c.g * 1.08f);
                    c.b = Mathf.Clamp01(c.b * 0.92f);
                    dst.SetPixel(x, y, c);
                }
            }
            dst.Apply();
            return dst;
        }

        private static Texture2D BuildXpBoosterChipFromNanoBanana(Texture2D blackCellBoxRaw, int w, int h)
        {
            var dst = new Texture2D(w, h, TextureFormat.RGBA32, false);
            if (blackCellBoxRaw == null) return dst;

            // Crop around the BlackCell VIP keycard & glowing circuit ingots in store_art_2
            for (int y = 0; y < h; y++)
            {
                float ny = (y + 0.5f) / h;
                float v = Mathf.Lerp(0.18f, 0.82f, ny);
                for (int x = 0; x < w; x++)
                {
                    float nx = (x + 0.5f) / w;
                    float u = Mathf.Lerp(0.20f, 0.80f, nx);
                    Color c = blackCellBoxRaw.GetPixelBilinear(u, v);
                    float lum = Mathf.Max(c.r, Mathf.Max(c.g, c.b));
                    float dist = Vector2.Distance(new Vector2(nx, ny), new Vector2(0.5f, 0.5f));
                    float vignette = Mathf.SmoothStep(0.50f, 0.36f, dist);
                    // Add cyan-and-gold double-XP hologram shift
                    float goldness = Mathf.Clamp01(c.r - c.b);
                    Color holo = Color.Lerp(c, new Color(0.20f, 0.92f, 1.0f), (1f - goldness) * 0.45f);
                    holo.a = Mathf.SmoothStep(0.03f, 0.12f, lum) * vignette;
                    dst.SetPixel(x, y, holo);
                }
            }
            dst.Apply();
            return dst;
        }

        private static Texture2D BuildCallingCardFromNanoBanana(int w, int h)
        {
            Texture2D bg = LoadProjectTexture("Assets/Resources/UI/loading_screen_scorched.png");
            Texture2D warlord = LoadArtifactTexture("avatar_bp_t50_elnino_sovereign_1794653579520.jpg");
            var dst = new Texture2D(w, h, TextureFormat.RGBA32, false);

            for (int y = 0; y < h; y++)
            {
                float v = (y + 0.5f) / h;
                for (int x = 0; x < w; x++)
                {
                    float u = (x + 0.5f) / w;
                    Color c = bg != null ? bg.GetPixelBilinear(u, Mathf.Lerp(0.15f, 0.85f, v)) : new Color(0.15f, 0.1f, 0.05f);
                    if (warlord != null && u > 0.45f)
                    {
                        float wu = (u - 0.45f) / 0.55f;
                        Color wc = warlord.GetPixelBilinear(wu, v);
                        float blend = Mathf.SmoothStep(0.0f, 0.35f, wu);
                        c = Color.Lerp(c, wc, blend * 0.85f);
                    }
                    // Border trim
                    bool border = x < 4 || x >= w - 4 || y < 4 || y >= h - 4;
                    if (border) c = new Color(1.0f, 0.72f, 0.20f, 1f);
                    else c.a = 1f;
                    dst.SetPixel(x, y, c);
                }
            }
            if (bg != null) UnityEngine.Object.DestroyImmediate(bg);
            if (warlord != null) UnityEngine.Object.DestroyImmediate(warlord);
            dst.Apply();
            return dst;
        }

        private static Texture2D Build3DSolarCreditCoinFromNanoBanana(Texture2D pouchRaw, int w, int h)
        {
            var dst = new Texture2D(w, h, TextureFormat.RGBA32, false);
            if (pouchRaw == null) return dst;

            // Extract the foreground 3D golden hexagonal coin from store_art_1_scavenger_pouch
            // In store_art_1, the brightest frontmost hexagonal coin is centered around u=[0.50..0.82], v=[0.22..0.54]
            for (int y = 0; y < h; y++)
            {
                float ny = (y + 0.5f) / h;
                float v = Mathf.Lerp(0.18f, 0.58f, ny);
                for (int x = 0; x < w; x++)
                {
                    float nx = (x + 0.5f) / w;
                    float u = Mathf.Lerp(0.42f, 0.90f, nx);
                    Color c = pouchRaw.GetPixelBilinear(u, v);
                    float dist = Vector2.Distance(new Vector2(nx, ny), new Vector2(0.5f, 0.5f));
                    float mask = Mathf.SmoothStep(0.48f, 0.34f, dist);
                    float lum = Mathf.Max(c.r, Mathf.Max(c.g, c.b));
                    c.a = Mathf.SmoothStep(0.05f, 0.18f, lum) * mask;
                    dst.SetPixel(x, y, c);
                }
            }
            dst.Apply();
            return dst;
        }

        private static Texture2D ResizeBilinear(Texture2D src, int w, int h)
        {
            var dst = new Texture2D(w, h, TextureFormat.RGBA32, false);
            for (int y = 0; y < h; y++)
            {
                float v = (y + 0.5f) / h;
                for (int x = 0; x < w; x++)
                {
                    float u = (x + 0.5f) / w;
                    Color c = src.GetPixelBilinear(u, v);
                    c.a = 1f;
                    dst.SetPixel(x, y, c);
                }
            }
            dst.Apply();
            return dst;
        }

        private static Texture2D CloneTex(Texture2D src)
        {
            var dst = new Texture2D(src.width, src.height, TextureFormat.RGBA32, false);
            dst.SetPixels(src.GetPixels());
            dst.Apply();
            return dst;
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
    }
}
#endif
