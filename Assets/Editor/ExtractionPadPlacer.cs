#if UNITY_EDITOR
using System.Collections.Generic;
using Unity.Netcode;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using Scorched.Combat;
using Scorched.Environment;
using Scorched.Inventory;

namespace Scorched.Editor
{
    public static class ExtractionPadPlacer
    {
        private const string MeshDir = "Assets/Meshes/ExtractionPad";
        private const string PadPrefabPath = "Assets/Prefabs/Environment/ExtractionPad/ExtractionPad.prefab";
        private const string BeamVfxPrefabPath = "Assets/VFX/Extraction/ExtractionBeam_VFX.prefab";

        private const string DeckTopMatPath = "Assets/Materials/M_ExtractionPad.mat";
        private const string FoundationWallMatPath = "Assets/Materials/M_ExtractionFoundationWall.mat";
        private const string TerminalMatPath = "Assets/Materials/M_ExtractionTerminal.mat";
        private const string BeaconCoreMatPath = "Assets/Materials/VFX/M_InfiniteSkyBeacon.mat";
        private const string BeaconOuterMatPath = "Assets/Materials/VFX/M_InfiniteSkyBeacon_Outer.mat";
        private const string BeamParticleMatPath = "Assets/Materials/VFX/M_ExtractionBeamParticle.mat";

        private const string DeckTopTexPath = "Assets/Textures/ExtractionPad/tex_extraction_deck_top.png";
        private const string FoundationWallTexPath = "Assets/Textures/ExtractionPad/tex_extraction_foundation_wall.png";
        private const string TerminalTexPath = "Assets/Textures/ExtractionPad/tex_extraction_terminal.png";
        private const string SoftGlowTexPath = "Assets/Textures/VFX/particle_soft_glow.png";

        [MenuItem("Tools/SCORCHED/Extraction/Build Assets & Place 5 Extraction Pads")]
        public static void BuildAndPlaceAll()
        {
            if (EditorApplication.isPlaying)
            {
                Debug.LogWarning("[ExtractionPadPlacer] Exit Play Mode before rebuilding Extraction Pads.");
                return;
            }

            AssetDatabase.Refresh(ImportAssetOptions.ForceSynchronousImport);
            ConfigureTextureImports();
            CreateMaterials(
                out Material deckTopMat,
                out Material foundationWallMat,
                out Material terminalMat,
                out Material beaconCoreMat,
                out Material beaconOuterMat,
                out Material particleMat);

            CreateExtractionMeshes(
                out Mesh deckTopMesh,
                out Mesh skirtMesh,
                out Mesh rampMesh,
                out Mesh beaconInnerMesh,
                out Mesh beaconOuterMesh);

            GameObject beamVfxPrefab = CreateOrUpdateBeamVfxPrefab(particleMat);
            GameObject padPrefab = CreateOrUpdateExtractionPadPrefab(
                deckTopMat, foundationWallMat, terminalMat, beaconCoreMat, beaconOuterMat,
                deckTopMesh, skirtMesh, rampMesh, beaconInnerMesh, beaconOuterMesh,
                beamVfxPrefab);

            RegisterNetworkPrefab(padPrefab);
            EnsureFactionManagerInScene();
            PlacePadsInCurrentScene(padPrefab);

            EditorSceneManager.MarkSceneDirty(SceneManager.GetActiveScene());
            EditorSceneManager.SaveOpenScenes();
            AssetDatabase.SaveAssets();
            Debug.Log("[ExtractionPadPlacer] Overhauled slope-adaptive ExtractionPad + 2500m InfiniteSkyBeacon and placed all 5 pads cleanly.");
        }

        private static void ConfigureTextureImports()
        {
            ConfigureTex(SoftGlowTexPath, true, TextureWrapMode.Clamp, 512);
            ConfigureTex(DeckTopTexPath, false, TextureWrapMode.Clamp, 1024);
            ConfigureTex(FoundationWallTexPath, false, TextureWrapMode.Repeat, 1024);
            ConfigureTex(TerminalTexPath, false, TextureWrapMode.Clamp, 1024);
        }

        private static void ConfigureTex(string path, bool alphaTrans, TextureWrapMode wrap, int maxSize)
        {
            if (AssetImporter.GetAtPath(path) is TextureImporter imp)
            {
                imp.textureType = TextureImporterType.Default;
                imp.alphaIsTransparency = alphaTrans;
                imp.wrapMode = wrap;
                imp.maxTextureSize = maxSize;
                imp.mipmapEnabled = true;
                imp.SaveAndReimport();
            }
        }

        private static void EnsureFolder(string folderPath)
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

        private static void CreateMaterials(
            out Material deckTopMat,
            out Material foundationWallMat,
            out Material terminalMat,
            out Material beaconCoreMat,
            out Material beaconOuterMat,
            out Material particleMat)
        {
            EnsureFolder("Assets/Materials/VFX");

            Texture2D deckTex = AssetDatabase.LoadAssetAtPath<Texture2D>(DeckTopTexPath);
            Texture2D wallTex = AssetDatabase.LoadAssetAtPath<Texture2D>(FoundationWallTexPath);
            Texture2D termTex = AssetDatabase.LoadAssetAtPath<Texture2D>(TerminalTexPath);
            Texture2D glowTex = AssetDatabase.LoadAssetAtPath<Texture2D>(SoftGlowTexPath);

            // 1. Deck Top Material (Planar gunmetal + hazard rim + glowing conduits)
            Shader padShader = Shader.Find("Scorched/Environment/ExtractionPadConduit")
                ?? AssetDatabase.LoadAssetAtPath<Shader>("Assets/Shaders/ExtractionPadConduit.shader")
                ?? Shader.Find("Universal Render Pipeline/Lit");
            deckTopMat = LoadOrCreateMaterial(DeckTopMatPath, padShader);
            if (deckTex != null) deckTopMat.SetTexture("_MainTex", deckTex);
            deckTopMat.SetColor("_BaseColor", new Color(0.86f, 0.86f, 0.88f, 1f));
            deckTopMat.SetColor("_ConduitColor", new Color(1.0f, 0.52f, 0.10f, 1f));
            deckTopMat.SetColor("_PulseSecondaryColor", new Color(0.18f, 0.90f, 0.96f, 1f));
            deckTopMat.SetFloat("_Metallic", 0.45f);
            deckTopMat.SetFloat("_Smoothness", 0.48f);
            deckTopMat.SetFloat("_GlowIntensity", 1.15f);
            deckTopMat.SetFloat("_StateGlowScale", 1.0f);
            EditorUtility.SetDirty(deckTopMat);

            // 2. Foundation Wall Material (Seamless ribbed concrete + rusted steel skirt)
            Shader litShader = Shader.Find("Universal Render Pipeline/Lit");
            foundationWallMat = LoadOrCreateMaterial(FoundationWallMatPath, litShader);
            if (wallTex != null)
            {
                foundationWallMat.SetTexture("_BaseMap", wallTex);
                foundationWallMat.SetTexture("_MainTex", wallTex);
            }
            foundationWallMat.SetColor("_BaseColor", new Color(0.88f, 0.86f, 0.84f, 1f));
            foundationWallMat.SetFloat("_Metallic", 0.25f);
            foundationWallMat.SetFloat("_Smoothness", 0.30f);
            EditorUtility.SetDirty(foundationWallMat);

            // 3. Terminal & Rim Pylon Material (Rugged steel + crisp illuminated cyan/amber control panels)
            terminalMat = LoadOrCreateMaterial(TerminalMatPath, litShader);
            if (termTex != null)
            {
                terminalMat.SetTexture("_BaseMap", termTex);
                terminalMat.SetTexture("_MainTex", termTex);
                terminalMat.SetTexture("_EmissionMap", termTex);
            }
            terminalMat.SetColor("_BaseColor", new Color(0.95f, 0.95f, 0.95f, 1f));
            terminalMat.SetFloat("_Metallic", 0.35f);
            terminalMat.SetFloat("_Smoothness", 0.45f);
            terminalMat.EnableKeyword("_EMISSION");
            terminalMat.SetColor("_EmissionColor", new Color(0.45f, 0.55f, 0.62f, 1f));
            EditorUtility.SetDirty(terminalMat);

            // 4. Infinite Sky Beacon Materials (Inner White-Hot Core + Outer Cyan/Amber Plasma Aura)
            AssetDatabase.ImportAsset("Assets/Shaders/ScorchedInfiniteSkyBeacon.shader", ImportAssetOptions.ForceUpdate);
            Shader beaconShader = AssetDatabase.LoadAssetAtPath<Shader>("Assets/Shaders/ScorchedInfiniteSkyBeacon.shader")
                ?? Shader.Find("Scorched/VFX/InfiniteSkyBeacon");
            if (beaconShader == null || !beaconShader.isSupported)
            {
                Debug.LogError($"[ExtractionPadPlacer] InfiniteSkyBeacon shader invalid or unsupported: {beaconShader}");
            }
            beaconCoreMat = LoadOrCreateMaterial(BeaconCoreMatPath, beaconShader);
            if (!beaconCoreMat.HasProperty("_CoreColor"))
            {
                Debug.LogError("[ExtractionPadPlacer] Beacon shader missing _CoreColor property - check shader syntax!");
            }
            beaconCoreMat.SetColor("_CoreColor", new Color(1.0f, 1.0f, 1.0f, 1f));
            beaconCoreMat.SetColor("_AuraColor", new Color(0.45f, 0.96f, 1.0f, 1f));
            beaconCoreMat.SetColor("_SecondaryColor", new Color(1.0f, 0.82f, 0.35f, 1f));
            beaconCoreMat.SetFloat("_Intensity", 5.2f);
            beaconCoreMat.SetFloat("_AlphaMultiplier", 0.88f);
            beaconCoreMat.SetFloat("_EdgeSoftness", 1.8f);
            beaconCoreMat.SetFloat("_HelixMix", 0.22f);
            beaconCoreMat.SetFloat("_BandFrequency", 0.15f);
            beaconCoreMat.SetFloat("_ScrollSpeed", 2.5f);
            beaconCoreMat.SetFloat("_HelixTwist", 0.18f);
            EditorUtility.SetDirty(beaconCoreMat);

            beaconOuterMat = LoadOrCreateMaterial(BeaconOuterMatPath, beaconShader);
            beaconOuterMat.SetColor("_CoreColor", new Color(0.30f, 0.95f, 1.0f, 1f));
            beaconOuterMat.SetColor("_AuraColor", new Color(0.22f, 0.92f, 1.0f, 1f));
            beaconOuterMat.SetColor("_SecondaryColor", new Color(1.0f, 0.72f, 0.18f, 1f));
            beaconOuterMat.SetFloat("_Intensity", 3.4f);
            beaconOuterMat.SetFloat("_AlphaMultiplier", 0.46f);
            beaconOuterMat.SetFloat("_EdgeSoftness", 2.8f);
            beaconOuterMat.SetFloat("_HelixMix", 0.82f);
            beaconOuterMat.SetFloat("_BandFrequency", 0.15f);
            beaconOuterMat.SetFloat("_ScrollSpeed", 2.5f);
            beaconOuterMat.SetFloat("_HelixTwist", 0.28f);
            EditorUtility.SetDirty(beaconOuterMat);

            // 5. Base Emitter Ember Particles
            Shader particleShader = Shader.Find("Scorched/Particles/GlowingParticle") ?? Shader.Find("Universal Render Pipeline/Particles/Unlit");
            particleMat = LoadOrCreateMaterial(BeamParticleMatPath, particleShader);
            if (glowTex != null)
            {
                if (particleMat.HasProperty("_BaseMap")) particleMat.SetTexture("_BaseMap", glowTex);
                if (particleMat.HasProperty("_MainTex")) particleMat.SetTexture("_MainTex", glowTex);
            }
            particleMat.SetColor("_BaseColor", new Color(0.95f, 0.75f, 0.32f, 1f));
            if (particleMat.HasProperty("_EmissionIntensity")) particleMat.SetFloat("_EmissionIntensity", 2.2f);
            EditorUtility.SetDirty(particleMat);
        }

        private static Material LoadOrCreateMaterial(string path, Shader shader)
        {
            Material mat = AssetDatabase.LoadAssetAtPath<Material>(path);
            if (mat == null)
            {
                mat = new Material(shader);
                AssetDatabase.CreateAsset(mat, path);
            }
            else if (shader != null && mat.shader != shader)
            {
                mat.shader = shader;
            }
            return mat;
        }

        private static void CreateExtractionMeshes(
            out Mesh deckTopMesh,
            out Mesh skirtMesh,
            out Mesh rampMesh,
            out Mesh beaconInnerMesh,
            out Mesh beaconOuterMesh)
        {
            EnsureFolder(MeshDir);

            deckTopMesh = SaveMeshAsset(BuildPlanarDiscDeckMesh(2.25f, 0.16f, 24), $"{MeshDir}/PadDeckTop.asset");
            skirtMesh = SaveMeshAsset(BuildFoundationSkirtMesh(2.25f, 2.58f, 0.12f, -4.50f, 24, 4f, 1.5f), $"{MeshDir}/PadFoundationSkirt.asset");
            rampMesh = SaveMeshAsset(BuildEntryRampMesh(1.65f, 2.15f, 3.45f, 0.16f, -0.58f), $"{MeshDir}/PadEntryRamp.asset");
            beaconInnerMesh = SaveMeshAsset(BuildBeaconTubeMesh(0.22f, 2500f, 24), $"{MeshDir}/BeaconCyl_Inner.asset");
            beaconOuterMesh = SaveMeshAsset(BuildBeaconTubeMesh(0.55f, 2500f, 24), $"{MeshDir}/BeaconCyl_Outer.asset");
        }

        private static Mesh SaveMeshAsset(Mesh mesh, string assetPath)
        {
            Mesh existing = AssetDatabase.LoadAssetAtPath<Mesh>(assetPath);
            if (existing != null)
            {
                EditorUtility.CopySerialized(mesh, existing);
                Object.DestroyImmediate(mesh);
                EditorUtility.SetDirty(existing);
                return existing;
            }
            AssetDatabase.CreateAsset(mesh, assetPath);
            return mesh;
        }

        /// <summary>
        /// Builds a clean circular top platform deck with crisp planar UVs (zero radial rim stretch).
        /// </summary>
        private static Mesh BuildPlanarDiscDeckMesh(float radius, float height, int segments)
        {
            var mesh = new Mesh { name = "PadDeckTop" };
            var verts = new List<Vector3>();
            var normals = new List<Vector3>();
            var uvs = new List<Vector2>();
            var tris = new List<int>();

            // Center top vertex
            verts.Add(new Vector3(0f, height, 0f));
            normals.Add(Vector3.up);
            uvs.Add(new Vector2(0.5f, 0.5f));

            for (int i = 0; i <= segments; i++)
            {
                float angle = (i / (float)segments) * Mathf.PI * 2f;
                float x = Mathf.Cos(angle) * radius;
                float z = Mathf.Sin(angle) * radius;
                verts.Add(new Vector3(x, height, z));
                normals.Add(Vector3.up);
                uvs.Add(new Vector2(0.5f + x / (radius * 2f), 0.5f + z / (radius * 2f)));
            }

            for (int i = 1; i <= segments; i++)
            {
                tris.Add(0);
                tris.Add(i + 1);
                tris.Add(i);
            }

            // Outer bevel lip
            int sideStart = verts.Count;
            for (int i = 0; i <= segments; i++)
            {
                float angle = (i / (float)segments) * Mathf.PI * 2f;
                float cos = Mathf.Cos(angle);
                float sin = Mathf.Sin(angle);
                Vector3 n = new Vector3(cos, 0f, sin);
                float u = (i / (float)segments) * 4f;

                verts.Add(new Vector3(cos * radius, height, sin * radius));
                normals.Add(n);
                uvs.Add(new Vector2(u, 0.98f));

                verts.Add(new Vector3(cos * (radius + 0.06f), 0f, sin * (radius + 0.06f)));
                normals.Add(n);
                uvs.Add(new Vector2(u, 0.90f));
            }

            for (int i = 0; i < segments; i++)
            {
                int a = sideStart + i * 2;
                int b = a + 1;
                int c = a + 2;
                int d = a + 3;
                tris.Add(a); tris.Add(c); tris.Add(b);
                tris.Add(c); tris.Add(d); tris.Add(b);
            }

            mesh.SetVertices(verts);
            mesh.SetNormals(normals);
            mesh.SetUVs(0, uvs);
            mesh.SetTriangles(tris, 0);
            mesh.RecalculateBounds();
            return mesh;
        }

        /// <summary>
        /// Builds a 4.5m deep cylindrical/tapered concrete bulkhead skirt with clean wrapped wall UVs.
        /// </summary>
        private static Mesh BuildFoundationSkirtMesh(
            float topRadius, float bottomRadius,
            float topY, float bottomY,
            int segments, float uRepeat, float vRepeat)
        {
            var mesh = new Mesh { name = "PadFoundationSkirt" };
            var verts = new List<Vector3>();
            var normals = new List<Vector3>();
            var uvs = new List<Vector2>();
            var tris = new List<int>();

            for (int i = 0; i <= segments; i++)
            {
                float t = i / (float)segments;
                float angle = t * Mathf.PI * 2f;
                float cos = Mathf.Cos(angle);
                float sin = Mathf.Sin(angle);
                Vector3 n = new Vector3(cos, 0.1f, sin).normalized;

                verts.Add(new Vector3(cos * topRadius, topY, sin * topRadius));
                normals.Add(n);
                uvs.Add(new Vector2(t * uRepeat, vRepeat));

                verts.Add(new Vector3(cos * bottomRadius, bottomY, sin * bottomRadius));
                normals.Add(n);
                uvs.Add(new Vector2(t * uRepeat, 0f));
            }

            for (int i = 0; i < segments; i++)
            {
                int a = i * 2;
                int b = a + 1;
                int c = a + 2;
                int d = a + 3;
                tris.Add(a); tris.Add(c); tris.Add(b);
                tris.Add(c); tris.Add(d); tris.Add(b);
            }

            mesh.SetVertices(verts);
            mesh.SetNormals(normals);
            mesh.SetUVs(0, uvs);
            mesh.SetTriangles(tris, 0);
            mesh.RecalculateBounds();
            return mesh;
        }

        /// <summary>
        /// Builds an accessible concrete entry ramp wedge extending smoothly down from the deck edge.
        /// </summary>
        private static Mesh BuildEntryRampMesh(float width, float innerZ, float outerZ, float topY, float bottomY)
        {
            float hw = width * 0.5f;
            float baseFloor = bottomY - 1.8f;

            Vector3[] rawCorners =
            {
                new Vector3(-hw, topY, -innerZ),     // 0 Top-Inner-Left
                new Vector3( hw, topY, -innerZ),     // 1 Top-Inner-Right
                new Vector3(-hw, bottomY, -outerZ),  // 2 Top-Outer-Left
                new Vector3( hw, bottomY, -outerZ),  // 3 Top-Outer-Right
                new Vector3(-hw, baseFloor, -innerZ),// 4 Bot-Inner-Left
                new Vector3( hw, baseFloor, -innerZ),// 5 Bot-Inner-Right
                new Vector3(-hw, baseFloor, -outerZ),// 6 Bot-Outer-Left
                new Vector3( hw, baseFloor, -outerZ) // 7 Bot-Outer-Right
            };

            var verts = new List<Vector3>();
            var uvs = new List<Vector2>();
            var tris = new List<int>();

            void AddQuad(Vector3 a, Vector3 b, Vector3 c, Vector3 d)
            {
                int start = verts.Count;
                verts.Add(a); verts.Add(b); verts.Add(c); verts.Add(d);
                uvs.Add(new Vector2(0, 1)); uvs.Add(new Vector2(1, 1));
                uvs.Add(new Vector2(1, 0)); uvs.Add(new Vector2(0, 0));
                tris.Add(start); tris.Add(start + 1); tris.Add(start + 2);
                tris.Add(start); tris.Add(start + 2); tris.Add(start + 3);
            }

            // Ramp sloped top surface
            AddQuad(rawCorners[0], rawCorners[1], rawCorners[3], rawCorners[2]);
            // Left wall
            AddQuad(rawCorners[2], rawCorners[6], rawCorners[4], rawCorners[0]);
            // Right wall
            AddQuad(rawCorners[1], rawCorners[5], rawCorners[7], rawCorners[3]);
            // Front vertical apron
            AddQuad(rawCorners[2], rawCorners[3], rawCorners[7], rawCorners[6]);

            var mesh = new Mesh { name = "PadEntryRamp" };
            mesh.SetVertices(verts);
            mesh.SetUVs(0, uvs);
            mesh.SetTriangles(tris, 0);
            mesh.RecalculateNormals();
            mesh.RecalculateBounds();
            return mesh;
        }

        /// <summary>
        /// Open-ended vertical cylinder reaching from Y=0 to Y=height (2500m) for Minecraft-style sky ray.
        /// </summary>
        private static Mesh BuildBeaconTubeMesh(float radius, float height, int segments)
        {
            var mesh = new Mesh { name = $"BeaconTube_{radius:0.00}_{height:0}" };
            var verts = new List<Vector3>();
            var normals = new List<Vector3>();
            var uvs = new List<Vector2>();
            var tris = new List<int>();

            for (int i = 0; i <= segments; i++)
            {
                float t = i / (float)segments;
                float angle = t * Mathf.PI * 2f;
                float cos = Mathf.Cos(angle);
                float sin = Mathf.Sin(angle);
                Vector3 n = new Vector3(cos, 0f, sin);

                verts.Add(new Vector3(cos * radius, height, sin * radius));
                normals.Add(n);
                uvs.Add(new Vector2(t, 1f));

                verts.Add(new Vector3(cos * radius, 0f, sin * radius));
                normals.Add(n);
                uvs.Add(new Vector2(t, 0f));
            }

            for (int i = 0; i < segments; i++)
            {
                int a = i * 2;
                int b = a + 1;
                int c = a + 2;
                int d = a + 3;
                tris.Add(a); tris.Add(c); tris.Add(b);
                tris.Add(c); tris.Add(d); tris.Add(b);
            }

            mesh.SetVertices(verts);
            mesh.SetNormals(normals);
            mesh.SetUVs(0, uvs);
            mesh.SetTriangles(tris, 0);
            mesh.RecalculateBounds();
            return mesh;
        }

        private static GameObject CreateOrUpdateBeamVfxPrefab(Material particleMat)
        {
            EnsureFolder("Assets/VFX/Extraction");

            var root = new GameObject("ExtractionBeam_VFX");

            // Smooth Ambient Base Embers (zero harsh cubes/blobs, subtle plasma embers right at pad core)
            var emberGo = new GameObject("SwirlingRimEmbers");
            emberGo.transform.SetParent(root.transform, false);
            var ePs = emberGo.AddComponent<ParticleSystem>();
            var eMain = ePs.main;
            eMain.duration = 2.0f;
            eMain.loop = true;
            eMain.startLifetime = new ParticleSystem.MinMaxCurve(1.4f, 2.2f);
            eMain.startSpeed = new ParticleSystem.MinMaxCurve(1.0f, 2.5f);
            eMain.startSize = new ParticleSystem.MinMaxCurve(0.06f, 0.14f);
            eMain.maxParticles = 45;
            eMain.simulationSpace = ParticleSystemSimulationSpace.World;
            eMain.startColor = new Color(1.0f, 0.72f, 0.25f, 0.72f);

            var eEmit = ePs.emission;
            eEmit.rateOverTime = 16f;

            var eShape = ePs.shape;
            eShape.shapeType = ParticleSystemShapeType.Circle;
            eShape.radius = 1.15f;
            eShape.radiusThickness = 0.2f;
            eShape.rotation = new Vector3(-90f, 0f, 0f);

            var eVel = ePs.velocityOverLifetime;
            eVel.enabled = true;
            eVel.orbitalY = new ParticleSystem.MinMaxCurve(1.8f);
            eVel.y = new ParticleSystem.MinMaxCurve(2.2f);

            var grad = new Gradient();
            grad.SetKeys(
                new[] {
                    new GradientColorKey(new Color(1.0f, 0.68f, 0.22f), 0.0f),
                    new GradientColorKey(new Color(0.28f, 0.94f, 1.0f), 0.55f),
                    new GradientColorKey(new Color(1.0f, 1.0f, 1.0f), 1.0f)
                },
                new[] {
                    new GradientAlphaKey(0.0f, 0.0f),
                    new GradientAlphaKey(0.65f, 0.2f),
                    new GradientAlphaKey(0.0f, 1.0f)
                });
            var eColorLife = ePs.colorOverLifetime;
            eColorLife.enabled = true;
            eColorLife.color = new ParticleSystem.MinMaxGradient(grad);

            var eRend = emberGo.GetComponent<ParticleSystemRenderer>();
            eRend.renderMode = ParticleSystemRenderMode.Billboard;
            eRend.sharedMaterial = particleMat;
            eRend.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;

            GameObject saved = PrefabUtility.SaveAsPrefabAsset(root, BeamVfxPrefabPath);
            Object.DestroyImmediate(root);
            return saved;
        }

        private static GameObject CreateOrUpdateExtractionPadPrefab(
            Material deckTopMat,
            Material foundationWallMat,
            Material terminalMat,
            Material beaconCoreMat,
            Material beaconOuterMat,
            Mesh deckTopMesh,
            Mesh skirtMesh,
            Mesh rampMesh,
            Mesh beaconInnerMesh,
            Mesh beaconOuterMesh,
            GameObject beamVfxPrefab)
        {
            EnsureFolder("Assets/Prefabs/Environment/ExtractionPad");

            var root = new GameObject("ExtractionPad");
            root.AddComponent<NetworkObject>();
            var trigger = root.AddComponent<BoxCollider>();
            trigger.isTrigger = true;
            trigger.center = new Vector3(0f, 1.5f, 0f);
            trigger.size = new Vector3(4.5f, 3.8f, 4.5f);

            var gloveBindings = new List<GloveTightCollider.BoundColliderEntry>();

            void AddBoundMeshChild(string childName, Mesh mesh, Material mat, Vector3 localPos, Quaternion localRot, Vector3 localScale)
            {
                var go = new GameObject(childName, typeof(MeshFilter), typeof(MeshRenderer), typeof(MeshCollider));
                go.transform.SetParent(root.transform, false);
                go.transform.localPosition = localPos;
                go.transform.localRotation = localRot;
                go.transform.localScale = localScale;
                go.GetComponent<MeshFilter>().sharedMesh = mesh;
                go.GetComponent<MeshRenderer>().sharedMaterial = mat;
                var mc = go.GetComponent<MeshCollider>();
                mc.sharedMesh = mesh;
                mc.convex = false;
                gloveBindings.Add(new GloveTightCollider.BoundColliderEntry { Collider = mc, VisualMesh = mesh });
            }

            // 1. Level Top Landing Deck (planar UV gunmetal + chevrons + plasma core)
            AddBoundMeshChild("PadDeckTop", deckTopMesh, deckTopMat, Vector3.zero, Quaternion.identity, Vector3.one);

            // 2. Deep 4.5m Sub-Surface Concrete & Steel Foundation Skirt (never floats on steep slopes)
            AddBoundMeshChild("PadFoundationSkirt", skirtMesh, foundationWallMat, Vector3.zero, Quaternion.identity, Vector3.one);

            // 3. Walkable Concrete Entry Ramp
            AddBoundMeshChild("PadEntryRamp", rampMesh, foundationWallMat, Vector3.zero, Quaternion.identity, Vector3.one);

            // 4. 4 Deep Corner Hydraulic Support Struts plunging 4.5m into hillsides + Illuminated Rim Conduit Pylons
            float[] angles = { 45f, 135f, 225f, 315f };
            for (int i = 0; i < angles.Length; i++)
            {
                float rad = angles[i] * Mathf.Deg2Rad;
                float cos = Mathf.Cos(rad);
                float sin = Mathf.Sin(rad);
                Quaternion rot = Quaternion.Euler(0f, -angles[i], 0f);

                // Heavy sub-surface diagonal concrete/steel strut leg (Y: +0.05 down to -4.50)
                var strut = GameObject.CreatePrimitive(PrimitiveType.Cube);
                strut.name = $"HydraulicStrut_{i}";
                strut.transform.SetParent(root.transform, false);
                strut.transform.localPosition = new Vector3(cos * 2.38f, -2.18f, sin * 2.38f);
                strut.transform.localRotation = rot * Quaternion.Euler(0f, 0f, -7.5f);
                strut.transform.localScale = new Vector3(0.46f, 4.65f, 0.56f);
                strut.GetComponent<Renderer>().sharedMaterial = foundationWallMat;

                // Top Illuminated Industrial Conduit Pylon (textured with terminalMat so never pitch black)
                var pylon = GameObject.CreatePrimitive(PrimitiveType.Cube);
                pylon.name = $"RimConduitPylon_{i}";
                pylon.transform.SetParent(root.transform, false);
                pylon.transform.localPosition = new Vector3(cos * 1.92f, 0.34f, sin * 1.92f);
                pylon.transform.localRotation = rot;
                pylon.transform.localScale = new Vector3(0.42f, 0.42f, 0.32f);
                pylon.GetComponent<Renderer>().sharedMaterial = terminalMat;
            }

            // 5. Biometric Uplink Terminal Pedestal + Screen (crisp illuminated terminal texture)
            var pedestal = GameObject.CreatePrimitive(PrimitiveType.Cube);
            pedestal.name = "BiometricUplinkTerminal";
            pedestal.transform.SetParent(root.transform, false);
            pedestal.transform.localPosition = new Vector3(0f, 0.64f, 1.56f);
            pedestal.transform.localScale = new Vector3(0.56f, 0.98f, 0.38f);
            pedestal.GetComponent<Renderer>().sharedMaterial = terminalMat;

            var consoleFace = GameObject.CreatePrimitive(PrimitiveType.Quad);
            consoleFace.name = "TerminalScreenDisplay";
            consoleFace.transform.SetParent(pedestal.transform, false);
            consoleFace.transform.localPosition = new Vector3(0f, 0.16f, -0.52f);
            consoleFace.transform.localRotation = Quaternion.Euler(14f, 180f, 0f);
            consoleFace.transform.localScale = new Vector3(0.84f, 0.52f, 1f);
            Object.DestroyImmediate(consoleFace.GetComponent<Collider>());
            consoleFace.GetComponent<Renderer>().sharedMaterial = terminalMat;

            // Attach GloveTightCollider binding all static pad MeshColliders
            var gtc = root.AddComponent<GloveTightCollider>();
            gtc.SetBindingsEditor(gloveBindings);

            // 6. Dual-Layer Endless 2500m Minecraft-Style Sky Beacon Root
            var beaconRoot = new GameObject("BeaconRay_Root");
            beaconRoot.transform.SetParent(root.transform, false);
            beaconRoot.transform.localPosition = new Vector3(0f, 0.16f, 0f);

            var innerCore = new GameObject("Beacon_InnerCore", typeof(MeshFilter), typeof(MeshRenderer));
            innerCore.transform.SetParent(beaconRoot.transform, false);
            innerCore.GetComponent<MeshFilter>().sharedMesh = beaconInnerMesh;
            var innerRend = innerCore.GetComponent<MeshRenderer>();
            innerRend.sharedMaterial = beaconCoreMat;
            innerRend.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            innerRend.receiveShadows = false;

            var outerAura = new GameObject("Beacon_OuterAura", typeof(MeshFilter), typeof(MeshRenderer));
            outerAura.transform.SetParent(beaconRoot.transform, false);
            outerAura.GetComponent<MeshFilter>().sharedMesh = beaconOuterMesh;
            var outerRend = outerAura.GetComponent<MeshRenderer>();
            outerRend.sharedMaterial = beaconOuterMat;
            outerRend.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            outerRend.receiveShadows = false;

            // 7. Ambient Ember Particle System at pad core
            GameObject fxChild = (GameObject)PrefabUtility.InstantiatePrefab(beamVfxPrefab);
            fxChild.name = "ExtractionBeam_FX";
            fxChild.transform.SetParent(root.transform, false);
            fxChild.transform.localPosition = new Vector3(0f, 0.22f, 0f);

            var interactable = root.AddComponent<ExtractionPadInteractable>();
            var so = new SerializedObject(interactable);
            so.FindProperty("_zoneTrigger").objectReferenceValue = trigger;
            so.FindProperty("_beaconRayRoot").objectReferenceValue = beaconRoot;
            so.FindProperty("_beamOrigin").objectReferenceValue = fxChild.transform;
            so.FindProperty("_burstVfxPrefab").objectReferenceValue = beamVfxPrefab;
            so.ApplyModifiedPropertiesWithoutUndo();

            GameObject savedPrefab = PrefabUtility.SaveAsPrefabAsset(root, PadPrefabPath);
            Object.DestroyImmediate(root);
            return savedPrefab;
        }

        private static void RegisterNetworkPrefab(GameObject prefab)
        {
            if (prefab == null) return;
            string[] guids = AssetDatabase.FindAssets("t:NetworkPrefabsList");
            for (int i = 0; i < guids.Length; i++)
            {
                string path = AssetDatabase.GUIDToAssetPath(guids[i]);
                var list = AssetDatabase.LoadAssetAtPath<NetworkPrefabsList>(path);
                if (list == null) continue;
                bool exists = false;
                foreach (var entry in list.PrefabList)
                {
                    if (entry != null && entry.Prefab == prefab)
                    {
                        exists = true;
                        break;
                    }
                }
                if (!exists)
                {
                    list.Add(new NetworkPrefab { Prefab = prefab });
                    EditorUtility.SetDirty(list);
                }
            }
        }

        private static void EnsureFactionManagerInScene()
        {
            var existing = Object.FindAnyObjectByType<FactionManager>(FindObjectsInactive.Include);
            FactionManager targetFm = existing;
            if (targetFm == null)
            {
                GameObject hostGo = GameObject.Find("[SCORCHED_Managers]");
                if (hostGo == null)
                {
                    hostGo = new GameObject("FactionManager");
                }
                if (hostGo.GetComponent<NetworkObject>() == null)
                {
                    hostGo.AddComponent<NetworkObject>();
                }
                targetFm = hostGo.AddComponent<FactionManager>();
            }
            else if (targetFm.GetComponent<NetworkObject>() == null)
            {
                targetFm.gameObject.AddComponent<NetworkObject>();
            }

            var fmSo = new SerializedObject(targetFm);
            var concurrentProp = fmSo.FindProperty("_targetConcurrentOpenPads");
            var initialProp = fmSo.FindProperty("_initialPadOpenDelay");
            var intervalProp = fmSo.FindProperty("_padOpenInterval");
            if (concurrentProp != null) concurrentProp.intValue = 5;
            if (initialProp != null) initialProp.floatValue = 30.0f;
            if (intervalProp != null) intervalProp.floatValue = 60.0f;
            fmSo.ApplyModifiedPropertiesWithoutUndo();
            EditorUtility.SetDirty(targetFm.gameObject);
        }

        private static void PlacePadsInCurrentScene(GameObject padPrefab)
        {
            GameObject parent = GameObject.Find("_ExtractionPads");
            if (parent != null)
            {
                Object.DestroyImmediate(parent);
            }
            parent = new GameObject("_ExtractionPads");

            Bounds mapBounds = ComputeMapBounds();
            Vector3 minB = mapBounds.min;
            Vector3 maxB = mapBounds.max;

            (string padId, Vector2 xz)[] targets =
            {
                ("PAD-1-NW", new Vector2(minB.x * 0.87f, maxB.z * 0.88f)),
                ("PAD-2-NE", new Vector2(maxB.x * 0.87f, maxB.z * 0.88f)),
                ("PAD-3-SW", new Vector2(minB.x * 0.87f, minB.z * 0.88f)),
                ("PAD-4-SE", new Vector2(maxB.x * 0.87f, minB.z * 0.88f)),
                ("PAD-5-CENTER", new Vector2(0f, 0f))
            };

            for (int i = 0; i < targets.Length; i++)
            {
                Vector3 candidatePos = ResolveSlopeAnchoredPosition(targets[i].xz);
                GameObject instance = (GameObject)PrefabUtility.InstantiatePrefab(padPrefab);
                instance.name = $"ExtractionPad_{targets[i].padId}";
                instance.transform.SetParent(parent.transform, true);
                instance.transform.position = candidatePos;
                instance.transform.rotation = Quaternion.LookRotation(
                    targets[i].xz.sqrMagnitude > 1f
                        ? new Vector3(-targets[i].xz.x, 0f, -targets[i].xz.y).normalized
                        : Vector3.forward,
                    Vector3.up);

                var comp = instance.GetComponent<ExtractionPadInteractable>();
                if (comp != null)
                {
                    var so = new SerializedObject(comp);
                    so.FindProperty("_padId").stringValue = targets[i].padId;
                    so.ApplyModifiedPropertiesWithoutUndo();
                    comp.ApplyVisualState();
                }

                Debug.Log($"[ExtractionPadPlacer] Placed {instance.name} anchored at {candidatePos}");
            }
        }

        private static Bounds ComputeMapBounds()
        {
            var map = GameObject.Find("SCORCHED_Town_Map");
            if (map != null)
            {
                var rends = map.GetComponentsInChildren<Renderer>();
                Bounds b = new Bounds(map.transform.position, Vector3.zero);
                bool has = false;
                foreach (var r in rends)
                {
                    if (r == null || r is ParticleSystemRenderer) continue;
                    if (!has) { b = r.bounds; has = true; }
                    else b.Encapsulate(r.bounds);
                }
                if (has) return b;
            }
            return new Bounds(Vector3.zero, new Vector3(130f, 20f, 170f));
        }

        /// <summary>
        /// Samples center + 8 perimeter points around 2.5m radius to anchor deck slightly above
        /// highest uphill contact (maxPerimeterY + 0.15f), allowing the 4.5m skirt & struts to
        /// embed deeply into downhill terrain with zero floating gaps.
        /// </summary>
        private static Vector3 ResolveSlopeAnchoredPosition(Vector2 targetXZ)
        {
            Vector2 current = targetXZ;
            Terrain terrain = Terrain.activeTerrain;

            for (int step = 0; step < 12; step++)
            {
                float centerY = SampleGroundY(current, terrain);
                float maxPerimeterY = centerY;
                float minPerimeterY = centerY;

                const float perimeterRadius = 2.5f;
                for (int k = 0; k < 8; k++)
                {
                    float a = (k / 8f) * Mathf.PI * 2f;
                    Vector2 sampleXZ = current + new Vector2(Mathf.Cos(a), Mathf.Sin(a)) * perimeterRadius;
                    float py = SampleGroundY(sampleXZ, terrain);
                    if (py > maxPerimeterY) maxPerimeterY = py;
                    if (py < minPerimeterY) minPerimeterY = py;
                }

                // Clamp steep ridge edge offset while keeping top deck clear of terrain clipping
                float anchoredY = Mathf.Min(maxPerimeterY + 0.15f, centerY + 1.45f);
                anchoredY = Mathf.Max(anchoredY, maxPerimeterY + 0.08f);

                Vector3 probeCenter = new Vector3(current.x, anchoredY + 1.8f, current.y);
                Collider[] overlaps = Physics.OverlapSphere(probeCenter, 2.95f, ~0, QueryTriggerInteraction.Ignore);

                bool blocked = false;
                for (int i = 0; i < overlaps.Length; i++)
                {
                    var c = overlaps[i];
                    if (c == null || c is TerrainCollider) continue;
                    blocked = true;
                    break;
                }

                if (!blocked)
                {
                    return new Vector3(current.x, anchoredY, current.y);
                }

                if (current.sqrMagnitude > 1f)
                {
                    current -= current.normalized * 1.1f;
                }
                else
                {
                    current += new Vector2(1.2f, 0f);
                }
            }

            return new Vector3(current.x, SampleGroundY(current, terrain) + 0.15f, current.y);
        }

        private static float SampleGroundY(Vector2 xz, Terrain terrain)
        {
            if (terrain != null)
            {
                return terrain.SampleHeight(new Vector3(xz.x, 0f, xz.y)) + terrain.transform.position.y;
            }
            if (Physics.Raycast(new Vector3(xz.x, 40f, xz.y), Vector3.down, out RaycastHit hit, 80f, ~0, QueryTriggerInteraction.Ignore))
            {
                return hit.point.y;
            }
            return 0f;
        }
    }
}
#endif
