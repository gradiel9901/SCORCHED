#if UNITY_EDITOR
using System;
using System.IO;
using UnityEditor;
using UnityEngine;

namespace Scorched.EditorTools
{
    public static class FlashlightAssetBuilder
    {
        private const string ResourcesFlashlightDir = "Assets/Resources/Flashlight";
        private const string ResourcesUiDir = "Assets/Resources/UI";
        private const string ShaderPath = "Assets/Shaders/ScorchedVolumetricFlashlight.shader";

        [MenuItem("SCORCHED/Tools/Build Realistic Flashlight Assets")]
        public static void BuildAllAssets()
        {
            EnsureFolders();

            Texture2D cookieTex = CreatePhotometricCookieTexture();
            Texture2D dustTex = CreateTileableDustNoiseTexture();
            CreateFlashlightHudIcon();
            AudioClip clickClip = CreateMechanicalClickWav();

            Mesh bodyMesh = CreateTacticalFlashlightBodyMesh();
            Mesh lensMesh = CreateLensDiscMesh();
            Mesh coneMesh = CreateVolumetricConeMesh();

            Shader urpLit = Shader.Find("Universal Render Pipeline/Lit") ?? Shader.Find("Standard");
            Shader volShader = AssetDatabase.LoadAssetAtPath<Shader>(ShaderPath) ?? Shader.Find("Scorched/VFX/VolumetricFlashlight");

            Material bodyMat = CreateOrUpdateMaterial(
                $"{ResourcesFlashlightDir}/M_Flashlight_Body.mat",
                urpLit,
                mat =>
                {
                    mat.SetColor("_BaseColor", new Color(0.11f, 0.12f, 0.14f, 1f));
                    mat.SetFloat("_Metallic", 0.85f);
                    mat.SetFloat("_Smoothness", 0.46f);
                });

            Material lensMat = CreateOrUpdateMaterial(
                $"{ResourcesFlashlightDir}/M_Flashlight_LensEmissive.mat",
                urpLit,
                mat =>
                {
                    mat.SetColor("_BaseColor", new Color(0.95f, 0.93f, 0.88f, 1f));
                    mat.SetFloat("_Metallic", 0.1f);
                    mat.SetFloat("_Smoothness", 0.92f);
                    mat.EnableKeyword("_EMISSION");
                    mat.SetColor("_EmissionColor", new Color(1.0f, 0.92f, 0.78f, 1f) * 3.8f);
                });

            Material volMat = CreateOrUpdateMaterial(
                $"{ResourcesFlashlightDir}/M_Flashlight_VolumetricBeam.mat",
                volShader,
                mat =>
                {
                    mat.SetTexture("_DustTex", dustTex);
                    mat.SetColor("_BeamColor", new Color(1.0f, 0.95f, 0.86f, 1f));
                    mat.SetColor("_OuterColor", new Color(0.75f, 0.88f, 1.0f, 1f));
                    mat.SetFloat("_Intensity", 0.68f);
                    mat.SetFloat("_FresnelPower", 1.85f);
                    mat.SetFloat("_AxialStartFade", 0.08f);
                    mat.SetFloat("_AxialEndPower", 1.35f);
                    mat.SetFloat("_BeamClipFrac", 1.0f);
                    mat.SetFloat("_NearFadeStart", 0.20f);
                    mat.SetFloat("_NearFadeEnd", 0.85f);
                    mat.SetFloat("_DepthSoftness", 1.45f);
                    mat.SetVector("_DustScale", new Vector4(1.8f, 3.2f, 0.14f, 0.22f));
                    mat.SetFloat("_DustContrast", 0.50f);
                    mat.SetFloat("_SmokeDensity", 1.0f);
                    mat.enableInstancing = true;
                });

            AssetDatabase.SaveAssets();
            AssetDatabase.Refresh();

            AttachToPlayerPrefabs(cookieTex, dustTex, bodyMesh, lensMesh, coneMesh, bodyMat, lensMat, volMat, clickClip);

            Debug.Log($"[FlashlightAssetBuilder] Built realistic flashlight assets & wired prefabs cleanly.");
        }

        [MenuItem("SCORCHED/Tools/Attach Flashlight To Player Prefabs")]
        public static void AttachToPlayerPrefabsFromMenu()
        {
            Texture2D cookieTex = Resources.Load<Texture2D>("Flashlight/tex_flashlight_cookie");
            Texture2D dustTex = Resources.Load<Texture2D>("Flashlight/tex_flashlight_dust_noise");
            Mesh bodyMesh = Resources.Load<Mesh>("Flashlight/Mesh_FlashlightBody");
            Mesh lensMesh = Resources.Load<Mesh>("Flashlight/Mesh_FlashlightLens");
            Mesh coneMesh = Resources.Load<Mesh>("Flashlight/Mesh_FlashlightVolumetricCone");
            Material bodyMat = Resources.Load<Material>("Flashlight/M_Flashlight_Body");
            Material lensMat = Resources.Load<Material>("Flashlight/M_Flashlight_LensEmissive");
            Material volMat = Resources.Load<Material>("Flashlight/M_Flashlight_VolumetricBeam");
            AudioClip clickClip = Resources.Load<AudioClip>("Flashlight/sfx_flashlight_toggle");

            AttachToPlayerPrefabs(cookieTex, dustTex, bodyMesh, lensMesh, coneMesh, bodyMat, lensMat, volMat, clickClip);
        }

        private static void AttachToPlayerPrefabs(
            Texture2D cookieTex,
            Texture2D dustTex,
            Mesh bodyMesh,
            Mesh lensMesh,
            Mesh coneMesh,
            Material bodyMat,
            Material lensMat,
            Material volMat,
            AudioClip clickClip)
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

                try
                {
                    var ctrl = root.GetComponent<Scorched.Player.PlayerFlashlightController>();
                    if (ctrl == null)
                    {
                        ctrl = root.AddComponent<Scorched.Player.PlayerFlashlightController>();
                    }

                    var so = new SerializedObject(ctrl);
                    so.FindProperty("_permanentlyOwned").boolValue = true;
                    so.FindProperty("_hotspotIntensity").floatValue = 72.0f;
                    so.FindProperty("_hotspotCloseWallIntensity").floatValue = 14.5f;
                    so.FindProperty("_hotspotRange").floatValue = 48.0f;
                    so.FindProperty("_hotspotSpotAngle").floatValue = 48.0f;
                    so.FindProperty("_hotspotInnerAngle").floatValue = 20.0f;
                    so.FindProperty("_spillIntensity").floatValue = 7.5f;
                    so.FindProperty("_spillRange").floatValue = 26.0f;
                    so.FindProperty("_spillSpotAngle").floatValue = 86.0f;
                    so.FindProperty("_spillInnerAngle").floatValue = 24.0f;
                    so.FindProperty("_bounceMaxIntensity").floatValue = 3.4f;
                    so.FindProperty("_bounceMaxDistance").floatValue = 6.5f;
                    so.FindProperty("_bounceBaseRange").floatValue = 6.8f;
                    so.FindProperty("_volumetricBaseIntensity").floatValue = 0.72f;
                    so.FindProperty("_cookieTexture").objectReferenceValue = cookieTex;
                    so.FindProperty("_dustNoiseTexture").objectReferenceValue = dustTex;
                    so.FindProperty("_bodyMesh").objectReferenceValue = bodyMesh;
                    so.FindProperty("_lensMesh").objectReferenceValue = lensMesh;
                    so.FindProperty("_volumetricConeMesh").objectReferenceValue = coneMesh;
                    so.FindProperty("_bodyMaterial").objectReferenceValue = bodyMat;
                    so.FindProperty("_lensEmissiveMaterial").objectReferenceValue = lensMat;
                    so.FindProperty("_volumetricMaterial").objectReferenceValue = volMat;
                    so.FindProperty("_toggleClickClip").objectReferenceValue = clickClip;
                    so.ApplyModifiedPropertiesWithoutUndo();

                    PrefabUtility.SaveAsPrefabAsset(root, path);
                    Debug.Log($"[FlashlightAssetBuilder] Attached & wired PlayerFlashlightController on {path}");
                }
                finally
                {
                    PrefabUtility.UnloadPrefabContents(root);
                }
            }

            AssetDatabase.SaveAssets();
        }

        private static void EnsureFolders()
        {
            CreateFolderRecursive("Assets/Resources/Flashlight");
            CreateFolderRecursive("Assets/Resources/UI");
        }

        private static void CreateFolderRecursive(string folderPath)
        {
            string[] parts = folderPath.Split('/');
            string current = parts[0];
            for (int i = 1; i < parts.Length; i++)
            {
                string next = $"{current}/{parts[i]}";
                if (!AssetDatabase.IsValidFolder(next))
                {
                    AssetDatabase.CreateFolder(current, parts[i]);
                }
                current = next;
            }
        }

        private static Texture2D CreatePhotometricCookieTexture()
        {
            const int size = 512;
            var tex = new Texture2D(size, size, TextureFormat.RGBA32, false);
            var pixels = new Color32[size * size];

            float invHalf = 1f / (size * 0.5f);
            for (int y = 0; y < size; y++)
            {
                float ny = (y + 0.5f) * invHalf - 1f;
                for (int x = 0; x < size; x++)
                {
                    float nx = (x + 0.5f) * invHalf - 1f;
                    float r = Mathf.Sqrt(nx * nx + ny * ny);
                    float angle = Mathf.Atan2(ny, nx);

                    // Physically inspired CREE LED reflector optics:
                    // 1) Concentrated central hotspot (smooth high-lumen core)
                    float hotspot = Mathf.Exp(-(r * r) / (0.23f * 0.23f));
                    // 2) Subtle textured orange-peel reflector corona + micro optics caustics
                    float angularFacet = 1f + 0.035f * Mathf.Sin(angle * 12f + r * 6f) + 0.02f * Mathf.Cos(angle * 24f - r * 9f);
                    float spill = 0.34f * Mathf.Exp(-(r * r) / (0.64f * 0.64f)) * angularFacet;
                    // 3) Subtle faint outer bezel ring around r ~ 0.68 typical of deep tactical reflectors
                    float coronaRing = 0.06f * Mathf.Exp(-Mathf.Pow((r - 0.66f) / 0.09f, 2f));
                    // 4) Strict circular aperture fade to exact 0 before texture border
                    float borderMask = 1f - SmoothStep(0.76f, 0.94f, r);

                    float lum = Mathf.Clamp01((hotspot * 0.96f + spill + coronaRing) * borderMask);
                    byte b = (byte)Mathf.RoundToInt(lum * 255f);
                    pixels[y * size + x] = new Color32(b, b, b, b);
                }
            }

            tex.SetPixels32(pixels);
            tex.Apply(false, false);

            string path = $"{ResourcesFlashlightDir}/tex_flashlight_cookie.png";
            File.WriteAllBytes(path, tex.EncodeToPNG());
            UnityEngine.Object.DestroyImmediate(tex);

            AssetDatabase.ImportAsset(path, ImportAssetOptions.ForceUpdate);
            var importer = AssetImporter.GetAtPath(path) as TextureImporter;
            if (importer != null)
            {
                importer.textureType = TextureImporterType.Cookie;
                importer.alphaSource = TextureImporterAlphaSource.FromInput;
                importer.wrapMode = TextureWrapMode.Clamp;
                importer.filterMode = FilterMode.Bilinear;
                importer.mipmapEnabled = false;
                importer.maxTextureSize = 512;
                importer.SaveAndReimport();
            }

            return AssetDatabase.LoadAssetAtPath<Texture2D>(path);
        }

        private static Texture2D CreateTileableDustNoiseTexture()
        {
            const int size = 256;
            var tex = new Texture2D(size, size, TextureFormat.RGBA32, false);
            var pixels = new Color32[size * size];

            for (int y = 0; y < size; y++)
            {
                float v = (float)y / size;
                for (int x = 0; x < size; x++)
                {
                    float u = (float)x / size;
                    float n =
                        0.50f * TileableNoise(u, v, 4f, 1.3f) +
                        0.28f * TileableNoise(u, v, 9f, 7.9f) +
                        0.15f * TileableNoise(u, v, 19f, 15.2f) +
                        0.07f * Mathf.Pow(TileableNoise(u, v, 41f, 33.7f), 3f);

                    byte c = (byte)Mathf.RoundToInt(Mathf.Clamp01(n) * 255f);
                    pixels[y * size + x] = new Color32(c, c, c, 255);
                }
            }

            tex.SetPixels32(pixels);
            tex.Apply(false, false);

            string path = $"{ResourcesFlashlightDir}/tex_flashlight_dust_noise.png";
            File.WriteAllBytes(path, tex.EncodeToPNG());
            UnityEngine.Object.DestroyImmediate(tex);

            AssetDatabase.ImportAsset(path, ImportAssetOptions.ForceUpdate);
            var importer = AssetImporter.GetAtPath(path) as TextureImporter;
            if (importer != null)
            {
                importer.textureType = TextureImporterType.Default;
                importer.sRGBTexture = false;
                importer.wrapMode = TextureWrapMode.Repeat;
                importer.filterMode = FilterMode.Bilinear;
                importer.mipmapEnabled = true;
                importer.maxTextureSize = 256;
                importer.SaveAndReimport();
            }

            return AssetDatabase.LoadAssetAtPath<Texture2D>(path);
        }

        private static void CreateFlashlightHudIcon()
        {
            const int size = 128;
            var tex = new Texture2D(size, size, TextureFormat.RGBA32, false);
            var pixels = new Color32[size * size];

            for (int y = 0; y < size; y++)
            {
                float py = (y + 0.5f) / size;
                for (int x = 0; x < size; x++)
                {
                    float px = (x + 0.5f) / size;
                    // Draw a sleek 35-degree tilted tactical flashlight silhouette + 3 crisp light rays
                    float cx = px - 0.38f;
                    float cy = py - 0.38f;
                    float cos = Mathf.Cos(-35f * Mathf.Deg2Rad);
                    float sin = Mathf.Sin(-35f * Mathf.Deg2Rad);
                    float rx = cx * cos - cy * sin;
                    float ry = cx * sin + cy * cos;

                    float alpha = 0f;
                    // Handle cylinder: rx [-0.26..0.06], |ry| < 0.085
                    alpha = Mathf.Max(alpha, BoxMask(rx, ry, -0.24f, 0.05f, 0.075f, 0.015f));
                    // Flared head: rx [0.05..0.18], halfHeight linearly widens 0.075 -> 0.135
                    if (rx >= 0.04f && rx <= 0.19f)
                    {
                        float t = Mathf.InverseLerp(0.05f, 0.17f, rx);
                        float hh = Mathf.Lerp(0.08f, 0.135f, t);
                        alpha = Mathf.Max(alpha, BoxMask(rx, ry, 0.05f, 0.17f, hh, 0.014f));
                    }

                    // Three light rays projecting out to top-right (+rx)
                    alpha = Mathf.Max(alpha, CapsuleMask(rx, ry, 0.25f, 0.0f, 0.44f, 0.0f, 0.022f, 0.012f));
                    alpha = Mathf.Max(alpha, CapsuleMask(rx, ry, 0.24f, 0.09f, 0.41f, 0.18f, 0.020f, 0.012f));
                    alpha = Mathf.Max(alpha, CapsuleMask(rx, ry, 0.24f, -0.09f, 0.41f, -0.18f, 0.020f, 0.012f));

                    byte a = (byte)Mathf.RoundToInt(Mathf.Clamp01(alpha) * 255f);
                    pixels[y * size + x] = new Color32(255, 255, 255, a);
                }
            }

            tex.SetPixels32(pixels);
            tex.Apply(false, false);

            string path = $"{ResourcesUiDir}/icon_flashlight.png";
            File.WriteAllBytes(path, tex.EncodeToPNG());
            UnityEngine.Object.DestroyImmediate(tex);

            AssetDatabase.ImportAsset(path, ImportAssetOptions.ForceUpdate);
            var importer = AssetImporter.GetAtPath(path) as TextureImporter;
            if (importer != null)
            {
                importer.textureType = TextureImporterType.Sprite;
                importer.spritePixelsPerUnit = 100f;
                importer.alphaIsTransparency = true;
                importer.mipmapEnabled = false;
                importer.SaveAndReimport();
            }
        }

        private static AudioClip CreateMechanicalClickWav()
        {
            const int sampleRate = 44100;
            const float duration = 0.095f;
            int totalSamples = Mathf.CeilToInt(sampleRate * duration);
            var samples = new float[totalSamples];

            var rng = new System.Random(1337);
            for (int i = 0; i < totalSamples; i++)
            {
                float t = (float)i / sampleRate;
                float val = 0f;

                // Primary mechanical detent snap at t = 0.002s
                if (t >= 0.001f && t < 0.032f)
                {
                    float dt = t - 0.001f;
                    float env = Mathf.Exp(-dt * 240f);
                    float metallic = Mathf.Sin(2f * Mathf.PI * 1920f * dt) * 0.48f
                                   + Mathf.Sin(2f * Mathf.PI * 4150f * dt) * 0.35f;
                    float noise = ((float)rng.NextDouble() * 2f - 1f) * 0.45f;
                    val += (metallic + noise) * env;
                }

                // Secondary latch rebound click at t = 0.028s
                if (t >= 0.028f && t < 0.075f)
                {
                    float dt = t - 0.028f;
                    float env = Mathf.Exp(-dt * 195f);
                    float metallic = Mathf.Sin(2f * Mathf.PI * 1450f * dt) * 0.35f
                                   + Mathf.Sin(2f * Mathf.PI * 3100f * dt) * 0.25f;
                    float noise = ((float)rng.NextDouble() * 2f - 1f) * 0.25f;
                    val += (metallic + noise) * env * 0.62f;
                }

                samples[i] = Mathf.Clamp(val * 0.85f, -0.98f, 0.98f);
            }

            string path = $"{ResourcesFlashlightDir}/sfx_flashlight_toggle.wav";
            WriteMonoWav16(path, samples, sampleRate);
            AssetDatabase.ImportAsset(path, ImportAssetOptions.ForceUpdate);
            return AssetDatabase.LoadAssetAtPath<AudioClip>(path);
        }

        private static Mesh CreateTacticalFlashlightBodyMesh()
        {
            // Oriented along +Z: tail cap at z = -0.095m, flared bezel head ending at z = +0.055m
            float[] zProfiles = { -0.095f, -0.088f, -0.085f, -0.005f, 0.015f, 0.048f, 0.055f };
            float[] rProfiles = {  0.016f,  0.019f,  0.017f,  0.017f, 0.026f, 0.027f, 0.023f };
            Mesh mesh = BuildLatheMesh("Mesh_FlashlightBody", zProfiles, rProfiles, 20);
            return SaveOrUpdateMeshAsset(mesh, $"{ResourcesFlashlightDir}/Mesh_FlashlightBody.asset");
        }

        private static Mesh CreateLensDiscMesh()
        {
            const int segs = 20;
            var mesh = new Mesh { name = "Mesh_FlashlightLens" };
            var verts = new Vector3[segs + 1];
            var normals = new Vector3[segs + 1];
            var uvs = new Vector2[segs + 1];
            var tris = new int[segs * 3];

            verts[0] = new Vector3(0f, 0f, 0.053f);
            normals[0] = Vector3.forward;
            uvs[0] = new Vector2(0.5f, 0.5f);

            const float radius = 0.021f;
            for (int i = 0; i < segs; i++)
            {
                float a = (float)i / segs * Mathf.PI * 2f;
                float c = Mathf.Cos(a);
                float s = Mathf.Sin(a);
                verts[i + 1] = new Vector3(c * radius, s * radius, 0.053f);
                normals[i + 1] = Vector3.forward;
                uvs[i + 1] = new Vector2(0.5f + c * 0.5f, 0.5f + s * 0.5f);

                int next = (i + 1) % segs + 1;
                tris[i * 3 + 0] = 0;
                tris[i * 3 + 1] = i + 1;
                tris[i * 3 + 2] = next;
            }

            mesh.vertices = verts;
            mesh.normals = normals;
            mesh.uv = uvs;
            mesh.triangles = tris;
            mesh.RecalculateBounds();
            return SaveOrUpdateMeshAsset(mesh, $"{ResourcesFlashlightDir}/Mesh_FlashlightLens.asset");
        }

        private static Mesh CreateVolumetricConeMesh()
        {
            const int radialSegs = 40;
            const int axialRings = 16;
            const float startZ = 0.05f;
            const float lengthZ = 14.0f;
            const float startRadius = 0.030f;
            const float endRadius = 4.65f;

            var mesh = new Mesh { name = "Mesh_FlashlightVolumetricCone" };
            int vertCount = (axialRings + 1) * (radialSegs + 1);
            var verts = new Vector3[vertCount];
            var normals = new Vector3[vertCount];
            var uvs = new Vector2[vertCount];
            var tris = new int[axialRings * radialSegs * 6];

            int vIdx = 0;
            for (int r = 0; r <= axialRings; r++)
            {
                float v = (float)r / axialRings;
                float z = startZ + v * lengthZ;
                float rad = Mathf.Lerp(startRadius, endRadius, v);

                for (int s = 0; s <= radialSegs; s++)
                {
                    float u = (float)s / radialSegs;
                    float theta = u * Mathf.PI * 2f;
                    float cx = Mathf.Cos(theta);
                    float sy = Mathf.Sin(theta);

                    verts[vIdx] = new Vector3(cx * rad, sy * rad, z);
                    // Clean radial + slight backward slope normal for authentic Fresnel silhouette fade
                    normals[vIdx] = new Vector3(cx, sy, -0.28f).normalized;
                    uvs[vIdx] = new Vector2(u, v);
                    vIdx++;
                }
            }

            int tIdx = 0;
            int stride = radialSegs + 1;
            for (int r = 0; r < axialRings; r++)
            {
                for (int s = 0; s < radialSegs; s++)
                {
                    int bl = r * stride + s;
                    int br = bl + 1;
                    int tl = (r + 1) * stride + s;
                    int tr = tl + 1;

                    tris[tIdx++] = bl;
                    tris[tIdx++] = br;
                    tris[tIdx++] = tl;

                    tris[tIdx++] = br;
                    tris[tIdx++] = tr;
                    tris[tIdx++] = tl;
                }
            }

            mesh.vertices = verts;
            mesh.normals = normals;
            mesh.uv = uvs;
            mesh.triangles = tris;
            mesh.RecalculateBounds();
            return SaveOrUpdateMeshAsset(mesh, $"{ResourcesFlashlightDir}/Mesh_FlashlightVolumetricCone.asset");
        }

        private static Mesh BuildLatheMesh(string name, float[] zPos, float[] radii, int segs)
        {
            int rings = zPos.Length;
            int vertCount = rings * (segs + 1);
            var verts = new Vector3[vertCount];
            var uvs = new Vector2[vertCount];
            var tris = new int[(rings - 1) * segs * 6];

            int idx = 0;
            for (int r = 0; r < rings; r++)
            {
                float v = (float)r / (rings - 1);
                for (int s = 0; s <= segs; s++)
                {
                    float u = (float)s / segs;
                    float a = u * Mathf.PI * 2f;
                    verts[idx] = new Vector3(Mathf.Cos(a) * radii[r], Mathf.Sin(a) * radii[r], zPos[r]);
                    uvs[idx] = new Vector2(u, v);
                    idx++;
                }
            }

            int t = 0;
            int stride = segs + 1;
            for (int r = 0; r < rings - 1; r++)
            {
                for (int s = 0; s < segs; s++)
                {
                    int bl = r * stride + s;
                    int br = bl + 1;
                    int tl = (r + 1) * stride + s;
                    int tr = tl + 1;

                    tris[t++] = bl;
                    tris[t++] = br;
                    tris[t++] = tl;

                    tris[t++] = br;
                    tris[t++] = tr;
                    tris[t++] = tl;
                }
            }

            var mesh = new Mesh { name = name, vertices = verts, uv = uvs, triangles = tris };
            mesh.RecalculateNormals();
            mesh.RecalculateBounds();
            return mesh;
        }

        private static Mesh SaveOrUpdateMeshAsset(Mesh mesh, string path)
        {
            var existing = AssetDatabase.LoadAssetAtPath<Mesh>(path);
            if (existing != null)
            {
                EditorUtility.CopySerialized(mesh, existing);
                UnityEngine.Object.DestroyImmediate(mesh);
                EditorUtility.SetDirty(existing);
                return existing;
            }

            AssetDatabase.CreateAsset(mesh, path);
            return AssetDatabase.LoadAssetAtPath<Mesh>(path);
        }

        private static Material CreateOrUpdateMaterial(string path, Shader shader, Action<Material> configure)
        {
            Material mat = AssetDatabase.LoadAssetAtPath<Material>(path);
            if (mat == null)
            {
                mat = new Material(shader);
                configure?.Invoke(mat);
                AssetDatabase.CreateAsset(mat, path);
                return mat;
            }

            if (shader != null && mat.shader != shader)
            {
                mat.shader = shader;
            }
            configure?.Invoke(mat);
            EditorUtility.SetDirty(mat);
            return mat;
        }

        private static void WriteMonoWav16(string path, float[] samples, int sampleRate)
        {
            using var fs = new FileStream(path, FileMode.Create, FileAccess.Write);
            using var bw = new BinaryWriter(fs);

            int byteCount = samples.Length * 2;
            bw.Write(System.Text.Encoding.ASCII.GetBytes("RIFF"));
            bw.Write(36 + byteCount);
            bw.Write(System.Text.Encoding.ASCII.GetBytes("WAVE"));
            bw.Write(System.Text.Encoding.ASCII.GetBytes("fmt "));
            bw.Write(16);
            bw.Write((short)1);
            bw.Write((short)1);
            bw.Write(sampleRate);
            bw.Write(sampleRate * 2);
            bw.Write((short)2);
            bw.Write((short)16);
            bw.Write(System.Text.Encoding.ASCII.GetBytes("data"));
            bw.Write(byteCount);

            for (int i = 0; i < samples.Length; i++)
            {
                short pcm = (short)Mathf.RoundToInt(Mathf.Clamp(samples[i], -1f, 1f) * 32767f);
                bw.Write(pcm);
            }
        }

        private static float TileableNoise(float u, float v, float freq, float seed)
        {
            // Wrap-seamless bilinear hash lattice noise
            int period = Mathf.Max(1, Mathf.RoundToInt(freq));
            float x = u * period;
            float y = v * period;
            int x0 = Mathf.FloorToInt(x) % period;
            int y0 = Mathf.FloorToInt(y) % period;
            int x1 = (x0 + 1) % period;
            int y1 = (y0 + 1) % period;
            float fx = x - Mathf.Floor(x);
            float fy = y - Mathf.Floor(y);
            fx = fx * fx * (3f - 2f * fx);
            fy = fy * fy * (3f - 2f * fy);

            float a = Hash2(x0, y0, seed);
            float b = Hash2(x1, y0, seed);
            float c = Hash2(x0, y1, seed);
            float d = Hash2(x1, y1, seed);
            return Mathf.Lerp(Mathf.Lerp(a, b, fx), Mathf.Lerp(c, d, fx), fy);
        }

        private static float Hash2(int x, int y, float seed)
        {
            float n = Mathf.Sin(x * 127.1f + y * 311.7f + seed * 74.7f) * 43758.5453123f;
            return n - Mathf.Floor(n);
        }

        private static float SmoothStep(float a, float b, float x)
        {
            float t = Mathf.Clamp01((x - a) / Mathf.Max(0.0001f, b - a));
            return t * t * (3f - 2f * t);
        }

        private static float BoxMask(float rx, float ry, float minX, float maxX, float halfY, float aa)
        {
            float dx = Mathf.Max(minX - rx, rx - maxX);
            float dy = Mathf.Abs(ry) - halfY;
            float dist = Mathf.Max(dx, dy);
            return 1f - SmoothStep(-aa, aa, dist);
        }

        private static float CapsuleMask(float px, float py, float ax, float ay, float bx, float by, float r, float aa)
        {
            float pax = px - ax;
            float pay = py - ay;
            float bax = bx - ax;
            float bay = by - ay;
            float h = Mathf.Clamp01((pax * bax + pay * bay) / Mathf.Max(0.00001f, bax * bax + bay * bay));
            float dist = Mathf.Sqrt((pax - bax * h) * (pax - bax * h) + (pay - bay * h) * (pay - bay * h)) - r;
            return 1f - SmoothStep(-aa, aa, dist);
        }
    }
}
#endif
