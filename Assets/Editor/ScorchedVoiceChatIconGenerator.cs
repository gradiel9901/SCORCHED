using System.IO;
using UnityEditor;
using UnityEngine;

namespace Scorched.EditorTools
{
    public static class ScorchedVoiceChatIconGenerator
    {
        private const int IconSize = 256;
        private const string UiFolder = "Assets/UI/ScorchedVoiceHUD";
        private const string ResourcesFolder = "Assets/Resources/UI/ScorchedVoiceHUD";

        [MenuItem("SCORCHED/Audio/Generate Voice HUD Icons")]
        public static void GenerateAllIcons()
        {
            EnsureDirectory(UiFolder);
            EnsureDirectory(ResourcesFolder);

            SaveIcon("icon_mic_transmitting.png", RenderMicTransmitting());
            SaveIcon("icon_mic_standby.png", RenderMicStandby());
            SaveIcon("icon_voice_disabled.png", RenderVoiceDisabled());
            SaveIcon("icon_acoustic_indoor_echo.png", RenderAcousticIndoorEcho());

            AssetDatabase.Refresh(ImportAssetOptions.ForceSynchronousImport);

            ConfigureSpriteImporter($"{UiFolder}/icon_mic_transmitting.png");
            ConfigureSpriteImporter($"{UiFolder}/icon_mic_standby.png");
            ConfigureSpriteImporter($"{UiFolder}/icon_voice_disabled.png");
            ConfigureSpriteImporter($"{UiFolder}/icon_acoustic_indoor_echo.png");

            ConfigureSpriteImporter($"{ResourcesFolder}/icon_mic_transmitting.png");
            ConfigureSpriteImporter($"{ResourcesFolder}/icon_mic_standby.png");
            ConfigureSpriteImporter($"{ResourcesFolder}/icon_voice_disabled.png");
            ConfigureSpriteImporter($"{ResourcesFolder}/icon_acoustic_indoor_echo.png");

            AssetDatabase.SaveAssets();
            Debug.Log("[ScorchedVoiceChatIconGenerator] Generated and configured 4 tactical voice HUD sprites in Assets/UI/ScorchedVoiceHUD/ and Assets/Resources/UI/ScorchedVoiceHUD/.");
        }

        private static void EnsureDirectory(string assetPath)
        {
            string fullPath = Path.Combine(Directory.GetCurrentDirectory(), assetPath);
            if (!Directory.Exists(fullPath))
            {
                Directory.CreateDirectory(fullPath);
            }
        }

        private static void SaveIcon(string fileName, Texture2D tex)
        {
            byte[] png = tex.EncodeToPNG();
            Object.DestroyImmediate(tex);

            File.WriteAllBytes(Path.Combine(Directory.GetCurrentDirectory(), UiFolder, fileName), png);
            File.WriteAllBytes(Path.Combine(Directory.GetCurrentDirectory(), ResourcesFolder, fileName), png);
        }

        private static void ConfigureSpriteImporter(string assetPath)
        {
            var importer = AssetImporter.GetAtPath(assetPath) as TextureImporter;
            if (importer == null) return;

            importer.textureType = TextureImporterType.Sprite;
            importer.spriteImportMode = SpriteImportMode.Single;
            importer.alphaIsTransparency = true;
            importer.mipmapEnabled = false;
            importer.filterMode = FilterMode.Bilinear;
            importer.wrapMode = TextureWrapMode.Clamp;
            importer.SaveAndReimport();
        }

        private static float SdfRoundedBox(Vector2 p, Vector2 center, Vector2 halfSize, float radius)
        {
            Vector2 d = new Vector2(Mathf.Abs(p.x - center.x), Mathf.Abs(p.y - center.y)) - halfSize + new Vector2(radius, radius);
            return Mathf.Min(Mathf.Max(d.x, d.y), 0f) + Vector2.Max(d, Vector2.zero).magnitude - radius;
        }

        private static float SdfSegment(Vector2 p, Vector2 a, Vector2 b)
        {
            Vector2 pa = p - a;
            Vector2 ba = b - a;
            float h = Mathf.Clamp01(Vector2.Dot(pa, ba) / Mathf.Max(0.0001f, Vector2.Dot(ba, ba)));
            return (pa - ba * h).magnitude;
        }

        private static float SmoothAlpha(float sdf, float aa = 1.6f)
        {
            return Mathf.Clamp01(0.5f - sdf / aa);
        }

        private static float SdfMicBodyAndStand(Vector2 p, out float grilleMask)
        {
            // Capsule head: centered at (128, 152), half-size (26, 44), corner radius 26
            float capsule = SdfRoundedBox(p, new Vector2(128f, 152f), new Vector2(26f, 44f), 26f);

            // Grille horizontal slits inside top half of capsule
            grilleMask = 0f;
            if (capsule < -4f && p.y > 134f && p.y < 184f && Mathf.Abs(p.x - 128f) < 18f)
            {
                float row = Mathf.Sin((p.y - 134f) * (Mathf.PI / 7.0f));
                if (row > 0.35f) grilleMask = 1f;
            }

            // U-cradle arc around lower half of capsule: center (128, 146), radius 42, thickness 5.5
            Vector2 rel = p - new Vector2(128f, 146f);
            float cradleDist = Mathf.Abs(rel.magnitude - 42f) - 5.2f;
            if (rel.y > 4f)
            {
                float leftTip = (p - new Vector2(86f, 150f)).magnitude - 5.2f;
                float rightTip = (p - new Vector2(170f, 150f)).magnitude - 5.2f;
                cradleDist = Mathf.Min(leftTip, rightTip);
            }

            // Vertical stem: (128, 104) to (128, 68)
            float stem = SdfSegment(p, new Vector2(128f, 104f), new Vector2(128f, 68f)) - 5.5f;

            // Base plate: (92, 66) to (164, 66)
            float basePlate = SdfRoundedBox(p, new Vector2(128f, 65f), new Vector2(36f, 6f), 4f);

            return Mathf.Min(Mathf.Min(capsule, cradleDist), Mathf.Min(stem, basePlate));
        }

        private static Texture2D RenderMicTransmitting()
        {
            var tex = new Texture2D(IconSize, IconSize, TextureFormat.RGBA32, false);
            Color amberCore = new Color(1.00f, 0.76f, 0.22f, 1f);   // #FFC238
            Color amberHot = new Color(1.00f, 0.93f, 0.65f, 1f);
            Color darkSlit = new Color(0.12f, 0.09f, 0.04f, 1f);

            for (int y = 0; y < IconSize; y++)
            {
                for (int x = 0; x < IconSize; x++)
                {
                    Vector2 p = new Vector2(x, y);
                    float micSdf = SdfMicBodyAndStand(p, out float grille);

                    // Soundwave arcs on left & right of capsule center (128, 152)
                    Vector2 rel = p - new Vector2(128f, 152f);
                    float angle = Mathf.Abs(Mathf.Atan2(rel.y, Mathf.Abs(rel.x)) * Mathf.Rad2Deg);
                    float r = rel.magnitude;

                    float waveSdf = 999f;
                    if (angle < 42f)
                    {
                        float w1 = Mathf.Abs(r - 62f) - 4.2f;
                        float w2 = Mathf.Abs(r - 82f) - 4.2f;
                        float w3 = Mathf.Abs(r - 102f) - 4.0f;
                        waveSdf = Mathf.Min(w1, Mathf.Min(w2, w3));
                    }
                    else
                    {
                        // Soft rounded caps on wave arcs
                        for (int wi = 0; wi < 3; wi++)
                        {
                            float rad = 62f + wi * 20f;
                            float radAng = 42f * Mathf.Deg2Rad;
                            Vector2 cPos = new Vector2(Mathf.Cos(radAng) * rad, Mathf.Sin(radAng) * rad);
                            Vector2 q = new Vector2(Mathf.Abs(rel.x), Mathf.Abs(rel.y));
                            waveSdf = Mathf.Min(waveSdf, (q - cPos).magnitude - 4.1f);
                        }
                    }

                    float combinedSdf = Mathf.Min(micSdf, waveSdf);
                    float bodyAlpha = SmoothAlpha(combinedSdf);

                    // Outer soft radial glow
                    float glow = Mathf.Exp(-Mathf.Max(0f, combinedSdf) * 0.095f) * 0.48f;
                    float outAlpha = Mathf.Clamp01(bodyAlpha + glow);

                    Color col = Color.Lerp(amberCore, amberHot, bodyAlpha * 0.55f);
                    if (grille > 0.5f && micSdf < 0f)
                    {
                        col = Color.Lerp(col, darkSlit, 0.72f);
                    }

                    col.a = outAlpha;
                    tex.SetPixel(x, y, col);
                }
            }
            tex.Apply();
            return tex;
        }

        private static Texture2D RenderMicStandby()
        {
            var tex = new Texture2D(IconSize, IconSize, TextureFormat.RGBA32, false);
            Color steelLight = new Color(0.82f, 0.86f, 0.92f, 1f);
            Color steelEdge = new Color(0.54f, 0.60f, 0.68f, 1f);
            Color darkSlit = new Color(0.10f, 0.12f, 0.15f, 1f);

            for (int y = 0; y < IconSize; y++)
            {
                for (int x = 0; x < IconSize; x++)
                {
                    Vector2 p = new Vector2(x, y);
                    float micSdf = SdfMicBodyAndStand(p, out float grille);

                    // Subtle tactical corner brackets
                    Vector2 q = new Vector2(Mathf.Abs(x - 128f), Mathf.Abs(y - 128f));
                    float bracketSdf = 999f;
                    if (q.x > 64f && q.y > 64f && q.x < 98f && q.y < 98f)
                    {
                        float hBar = SdfSegment(q, new Vector2(68f, 92f), new Vector2(92f, 92f)) - 2.6f;
                        float vBar = SdfSegment(q, new Vector2(92f, 68f), new Vector2(92f, 92f)) - 2.6f;
                        bracketSdf = Mathf.Min(hBar, vBar);
                    }

                    float combined = Mathf.Min(micSdf, bracketSdf);
                    float alpha = SmoothAlpha(combined);

                    float grad = Mathf.Clamp01((y - 50f) / 150f);
                    Color col = Color.Lerp(steelEdge, steelLight, grad);
                    if (grille > 0.5f && micSdf < 0f)
                    {
                        col = Color.Lerp(col, darkSlit, 0.75f);
                    }

                    col.a = alpha;
                    tex.SetPixel(x, y, col);
                }
            }
            tex.Apply();
            return tex;
        }

        private static Texture2D RenderVoiceDisabled()
        {
            var tex = new Texture2D(IconSize, IconSize, TextureFormat.RGBA32, false);
            Color crimson = new Color(1.00f, 0.23f, 0.19f, 1f);     // #FF3B30
            Color crimsonHot = new Color(1.00f, 0.56f, 0.52f, 1f);
            Color darkGap = new Color(0.08f, 0.04f, 0.04f, 1f);

            for (int y = 0; y < IconSize; y++)
            {
                for (int x = 0; x < IconSize; x++)
                {
                    Vector2 p = new Vector2(x, y);
                    float micSdf = SdfMicBodyAndStand(p, out float grille);

                    // Diagonal slash from top-left (60, 196) to bottom-right (196, 60)
                    float slashDist = SdfSegment(p, new Vector2(58f, 198f), new Vector2(198f, 58f));
                    float slashSdf = slashDist - 6.5f;

                    // Outer ring
                    float ringSdf = Mathf.Abs((p - new Vector2(128f, 128f)).magnitude - 96f) - 4.5f;

                    // Carve a crisp gap around the slash through the mic body
                    if (slashDist < 13.5f && slashDist > 6.5f)
                    {
                        micSdf = Mathf.Max(micSdf, 4f);
                    }

                    float combined = Mathf.Min(micSdf, Mathf.Min(slashSdf, ringSdf));
                    float alpha = SmoothAlpha(combined);
                    float glow = Mathf.Exp(-Mathf.Max(0f, combined) * 0.11f) * 0.35f;

                    Color col = Color.Lerp(crimson, crimsonHot, alpha * 0.4f);
                    if (grille > 0.5f && micSdf < 0f && slashDist > 13.5f)
                    {
                        col = Color.Lerp(col, darkGap, 0.7f);
                    }

                    col.a = Mathf.Clamp01(alpha + glow);
                    tex.SetPixel(x, y, col);
                }
            }
            tex.Apply();
            return tex;
        }

        private static Texture2D RenderAcousticIndoorEcho()
        {
            var tex = new Texture2D(IconSize, IconSize, TextureFormat.RGBA32, false);
            Color cyanEcho = new Color(0.36f, 0.88f, 0.90f, 1f);    // #5CE1E6
            Color amberWall = new Color(1.00f, 0.72f, 0.18f, 1f);   // #FFB82E

            for (int y = 0; y < IconSize; y++)
            {
                for (int x = 0; x < IconSize; x++)
                {
                    Vector2 p = new Vector2(x, y);

                    // Architectural empty-room cross-section (roof + left/right concrete walls + floor ticks)
                    float leftWall = SdfSegment(p, new Vector2(44f, 54f), new Vector2(44f, 168f)) - 5.0f;
                    float rightWall = SdfSegment(p, new Vector2(212f, 54f), new Vector2(212f, 168f)) - 5.0f;
                    float leftRoof = SdfSegment(p, new Vector2(38f, 164f), new Vector2(128f, 210f)) - 5.5f;
                    float rightRoof = SdfSegment(p, new Vector2(128f, 210f), new Vector2(218f, 164f)) - 5.5f;
                    float roomSdf = Mathf.Min(Mathf.Min(leftWall, rightWall), Mathf.Min(leftRoof, rightRoof));

                    // Internal bouncing acoustic wave rings + reflection arrows
                    Vector2 center = new Vector2(128f, 114f);
                    float r = (p - center).magnitude;
                    float emitterDot = r - 10f;
                    float wave1 = Mathf.Abs(r - 30f) - 3.6f;
                    float wave2 = Mathf.Abs(r - 52f) - 3.6f;

                    // Reflected wave arcs off the left & right bare walls
                    float reflLeft = Mathf.Abs((p - new Vector2(44f, 114f)).magnitude - 26f) - 3.2f;
                    if (p.x < 48f || Mathf.Abs(p.y - 114f) > 22f) reflLeft = 999f;

                    float reflRight = Mathf.Abs((p - new Vector2(212f, 114f)).magnitude - 26f) - 3.2f;
                    if (p.x > 208f || Mathf.Abs(p.y - 114f) > 22f) reflRight = 999f;

                    float waveSdf = Mathf.Min(emitterDot, Mathf.Min(Mathf.Min(wave1, wave2), Mathf.Min(reflLeft, reflRight)));

                    float aRoom = SmoothAlpha(roomSdf);
                    float aWave = SmoothAlpha(waveSdf);
                    float outAlpha = Mathf.Clamp01(aRoom + aWave);

                    Color col = aRoom >= aWave ? amberWall : cyanEcho;
                    col.a = outAlpha;
                    tex.SetPixel(x, y, col);
                }
            }
            tex.Apply();
            return tex;
        }
    }
}
