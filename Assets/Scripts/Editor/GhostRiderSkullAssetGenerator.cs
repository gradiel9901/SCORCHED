using System.Collections.Generic;
using System.IO;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;

namespace Scorched.EditorTools
{
    /// <summary>
    /// Builds the Ghost Rider Burning Skull cosmetic around the user's Assets/Prefabs/Skull/Skull.prefab
    /// with scorched/glowing URP materials and multi-layered raging hyper-realistic custom particle systems.
    /// </summary>
    public static class GhostRiderSkullAssetGenerator
    {
        private const string CosmeticsResDir = "Assets/Resources/Cosmetics";
        private const string MeshDir = "Assets/Models/Cosmetics";
        private const string PrefabPath = CosmeticsResDir + "/GhostRiderSkull.prefab";
        private const string UserSkullPrefabPath = "Assets/Prefabs/Skull/Skull.prefab";

        [MenuItem("Tools/SCORCHED/Cosmetics/Generate Ghost Rider Skull")]
        public static string GenerateAll()
        {
            EnsureFolder("Assets/Resources");
            EnsureFolder(CosmeticsResDir);
            EnsureFolder("Assets/Models");
            EnsureFolder(MeshDir);

            // 1. Load user's Skull prefab
            GameObject userSkullPrefab = AssetDatabase.LoadAssetAtPath<GameObject>(UserSkullPrefabPath);
            if (userSkullPrefab == null)
            {
                Debug.LogError($"[GhostRiderSkullAssetGenerator] Missing user skull prefab at '{UserSkullPrefabPath}'.");
                return "Failed: Missing Assets/Prefabs/Skull/Skull.prefab";
            }

            // 2. Bake high-density turbulent Curl-FBM Flame Flipbook, Radial Ember Spark, and Ash Smoke textures
            string flameTexPath = CosmeticsResDir + "/T_Hellfire_FlameSheet.png";
            string sparkTexPath = CosmeticsResDir + "/T_Hellfire_EmberSpark.png";
            string smokeTexPath = CosmeticsResDir + "/T_Hellfire_AshSmoke.png";

            BakeRagingFlameFlipbookTexture(flameTexPath, 1024, 4);
            BakeEmberSparkTexture(sparkTexPath, 256);
            BakeAshSmokeFlipbookTexture(smokeTexPath, 512, 2);
            AssetDatabase.Refresh();

            ConfigureParticleTextureImport(flameTexPath);
            ConfigureParticleTextureImport(sparkTexPath);
            ConfigureParticleTextureImport(smokeTexPath);

            Texture2D flameTex = AssetDatabase.LoadAssetAtPath<Texture2D>(flameTexPath);
            Texture2D sparkTex = AssetDatabase.LoadAssetAtPath<Texture2D>(sparkTexPath);
            Texture2D smokeTex = AssetDatabase.LoadAssetAtPath<Texture2D>(smokeTexPath);

            // 3. Configure URP Shaders & Register AlwaysIncludedShaders
            Shader userSkullShader = Shader.Find("Scorched/Cosmetics/GhostRiderUserSkull");
            Shader particleShader = Shader.Find("Scorched/Cosmetics/GhostRiderParticle");
            Shader eyeCoreShader = Shader.Find("Scorched/Cosmetics/GhostRiderSkull");

            RegisterAlwaysIncludedShader(userSkullShader);
            RegisterAlwaysIncludedShader(particleShader);
            RegisterAlwaysIncludedShader(eyeCoreShader);

            // Create scorched fiery material preserving FullSkull's authentic Albedo, Normal & Roughness maps
            Texture2D userAlbedo = AssetDatabase.LoadAssetAtPath<Texture2D>("Assets/Models/Skull/T_Skull_Albedo.png");
            Texture2D userNormal = AssetDatabase.LoadAssetAtPath<Texture2D>("Assets/Models/Skull/T_Skull_Normal.png");
            Texture2D userRough = AssetDatabase.LoadAssetAtPath<Texture2D>("Assets/Models/Skull/T_Skull_Roughness.png");

            Material scorchedSkullMat = CreateOrUpdateMaterial(CosmeticsResDir + "/M_GhostRiderUserSkull.mat", userSkullShader);
            if (scorchedSkullMat != null)
            {
                if (userAlbedo != null) scorchedSkullMat.SetTexture("_MainTex", userAlbedo);
                if (userNormal != null) scorchedSkullMat.SetTexture("_BumpMap", userNormal);
                if (userRough != null) scorchedSkullMat.SetTexture("_RoughnessMap", userRough);
                scorchedSkullMat.SetColor("_BaseColor", new Color(0.52f, 0.44f, 0.39f, 1f));
                scorchedSkullMat.SetFloat("_SootDarkness", 1.48f);
                scorchedSkullMat.SetFloat("_BumpScale", 1.40f);
                scorchedSkullMat.SetFloat("_SmoothnessScale", 0.90f);
                scorchedSkullMat.SetColor("_EmberColor", new Color(3.6f, 0.95f, 0.10f, 1f));
                scorchedSkullMat.SetColor("_CoreHeatColor", new Color(4.5f, 1.85f, 0.25f, 1f));
                scorchedSkullMat.SetFloat("_RimHeat", 1.35f);
                scorchedSkullMat.SetFloat("_JawGlow", 1.10f);
                EditorUtility.SetDirty(scorchedSkullMat);
            }

            // Fiery pinpoint pupils inside dark eye sockets (matches reference image)
            Mesh eyePinpointMesh = BuildEyePinpointMeshes();
            AssetDatabase.CreateAsset(eyePinpointMesh, MeshDir + "/M_GhostRider_EyeCores.asset");
            Material eyeMat = CreateOrUpdateMaterial(CosmeticsResDir + "/M_GhostRiderEyeCore.mat", eyeCoreShader);
            if (eyeMat != null)
            {
                eyeMat.SetColor("_BaseColor", new Color(1.0f, 0.45f, 0.04f, 1f));
                eyeMat.SetColor("_CharColor", new Color(1.0f, 0.32f, 0.02f, 1f));
                eyeMat.SetColor("_EmberColor", new Color(5.8f, 2.2f, 0.25f, 1f));
                eyeMat.SetFloat("_CrackGlow", 2.8f);
                EditorUtility.SetDirty(eyeMat);
            }

            // Custom Particle Materials (white-hot HDR cores & curl erosion)
            Material ragingFlameMat = CreateParticleMaterial(CosmeticsResDir + "/M_GhostRiderFlameParticle.mat", particleShader, flameTex,
                new Color(1.0f, 0.92f, 0.65f, 1f), intensity: 1.55f, turbulence: 0.68f, additive: true);
            Material cheekFlameMat = CreateParticleMaterial(CosmeticsResDir + "/M_GhostRiderCheekFlame.mat", particleShader, flameTex,
                new Color(1.0f, 0.84f, 0.48f, 1f), intensity: 1.40f, turbulence: 0.78f, additive: true);
            Material emberMat = CreateParticleMaterial(CosmeticsResDir + "/M_GhostRiderEmber.mat", particleShader, sparkTex,
                new Color(1.0f, 0.90f, 0.48f, 1f), intensity: 3.80f, turbulence: 0.0f, additive: true);
            Material smokeMat = CreateParticleMaterial(CosmeticsResDir + "/M_GhostRiderAshSmoke.mat", particleShader, smokeTex,
                new Color(0.14f, 0.10f, 0.09f, 0.50f), intensity: 1.0f, turbulence: 0.25f, additive: false);

            // 4. Assemble Prefab
            var root = new GameObject("GhostRiderSkull");

            var skullGo = (GameObject)PrefabUtility.InstantiatePrefab(userSkullPrefab);
            skullGo.name = "Skull_Anatomy";
            skullGo.transform.SetParent(root.transform, false);
            // Lowered to y=-0.018 and shifted back to z=-0.032 (scale 1.05) so the lower jaw/chin sits completely
            // tucked inside the hood collar and the top of the skull cranium is compact and never makes the character tall!
            skullGo.transform.localPosition = new Vector3(0f, -0.018f, -0.032f);
            skullGo.transform.localRotation = Quaternion.identity;
            skullGo.transform.localScale = new Vector3(1.05f, 1.05f, 1.05f);
            if (scorchedSkullMat != null)
            {
                var r = skullGo.GetComponentInChildren<MeshRenderer>(true);
                if (r != null) r.sharedMaterial = scorchedSkullMat;
            }

            // Ensure no physics colliders ever exist on the cosmetic prefab
            var strayCols = root.GetComponentsInChildren<Collider>(true);
            for (int i = 0; i < strayCols.Length; i++)
            {
                Object.DestroyImmediate(strayCols[i]);
            }

            // Blazing orange-red pinpoint pupils deep inside dark orbital sockets
            var eyeGo = new GameObject("Skull_EyePinpoints", typeof(MeshFilter), typeof(MeshRenderer));
            eyeGo.transform.SetParent(root.transform, false);
            eyeGo.GetComponent<MeshFilter>().sharedMesh = eyePinpointMesh;
            if (eyeMat != null) eyeGo.GetComponent<MeshRenderer>().sharedMaterial = eyeMat;

            // Layer 1: Raging Top & Crown Hellfire Mane (dense golden-white cores -> orange -> swept crimson tongues)
            BuildRagingCrownParticleSystem(root.transform, ragingFlameMat);

            // Layer 2: Raging Side Cheekbone, Temple & Jawline Mane (wraps skull edges tightly like reference art!)
            BuildSideCheekManeParticleSystem(root.transform, cheekFlameMat);

            // Layer 3: Glowing Golden Jaw & Throat Furnace (matches white-hot mouth/collar glow in reference image)
            BuildThroatFurnaceParticleSystem(root.transform, ragingFlameMat);

            // Layer 4: Orbital Socket Fire Embers
            BuildSocketGlowParticleSystem(root.transform, ragingFlameMat);

            // Layer 5: High-velocity Swirling Golden Ember Sparks
            BuildEmberSparksParticleSystem(root.transform, emberMat);

            // Layer 6: Dark Soaring Smoke Wisps above flame tips
            BuildAshSmokeParticleSystem(root.transform, smokeMat);

            // Intense warm fiery light illuminating skull bone & operator jacket/shoulders
            var lightGo = new GameObject("Hellfire_GlowLight", typeof(Light));
            lightGo.transform.SetParent(root.transform, false);
            lightGo.transform.localPosition = new Vector3(0f, 0.105f, 0.00f);
            var lt = lightGo.GetComponent<Light>();
            lt.type = LightType.Point;
            lt.color = new Color(1.0f, 0.50f, 0.10f, 1f);
            lt.intensity = 2.15f;
            lt.range = 3.0f;
            lt.shadows = LightShadows.None;

            PrefabUtility.SaveAsPrefabAsset(root, PrefabPath);
            Object.DestroyImmediate(root);

            AssetDatabase.SaveAssets();
            AssetDatabase.Refresh();
            var mf = userSkullPrefab.GetComponentInChildren<MeshFilter>(true);
            int vCount = mf != null && mf.sharedMesh != null ? mf.sharedMesh.vertexCount : 0;
            return $"Generated Raging Ghost Rider Skull ({UserSkullPrefabPath}, verts={vCount}) + 6 Custom Particle Layers at '{PrefabPath}'.";
        }

        private static void BuildRagingCrownParticleSystem(Transform parent, Material mat)
        {
            var go = new GameObject("Hellfire_CrownFlames", typeof(ParticleSystem));
            go.transform.SetParent(parent, false);
            // Placed behind the front brow/cheek plane (z = -0.095) so the entire sculpted face renders cleanly IN FRONT of the raging blaze!
            go.transform.localPosition = new Vector3(0f, 0.039f, -0.095f);
            go.transform.localRotation = Quaternion.Euler(-70f, 0f, 0f); // Sweeps upward and backward (-Z)

            var ps = go.GetComponent<ParticleSystem>();
            var main = ps.main;
            main.loop = true;
            main.prewarm = true;
            main.startLifetime = new ParticleSystem.MinMaxCurve(0.26f, 0.48f);
            main.startSpeed = new ParticleSystem.MinMaxCurve(0.45f, 0.88f);
            main.startSize = new ParticleSystem.MinMaxCurve(0.115f, 0.210f);
            main.startRotation = new ParticleSystem.MinMaxCurve(-0.26f, 0.26f);
            main.startColor = new ParticleSystem.MinMaxGradient(
                new Color(1.0f, 0.96f, 0.72f, 0.95f),
                new Color(1.0f, 0.62f, 0.12f, 0.88f));
            main.simulationSpace = ParticleSystemSimulationSpace.World;
            main.maxParticles = 220;
            main.gravityModifier = -0.45f;

            var em = ps.emission;
            em.rateOverTime = 155f;

            var sh = ps.shape;
            sh.shapeType = ParticleSystemShapeType.Box;
            sh.scale = new Vector3(0.135f, 0.025f, 0.035f);

            var vel = ps.velocityOverLifetime;
            vel.enabled = true;
            vel.space = ParticleSystemSimulationSpace.Local;
            vel.x = new ParticleSystem.MinMaxCurve(0f);
            vel.y = new ParticleSystem.MinMaxCurve(-0.14f);
            vel.z = new ParticleSystem.MinMaxCurve(0.32f);
            vel.orbitalX = new ParticleSystem.MinMaxCurve(0f);
            vel.orbitalY = new ParticleSystem.MinMaxCurve(0f);
            vel.orbitalZ = new ParticleSystem.MinMaxCurve(0f);
            vel.radial = new ParticleSystem.MinMaxCurve(0f);

            var sheet = ps.textureSheetAnimation;
            sheet.enabled = true;
            sheet.mode = ParticleSystemAnimationMode.Grid;
            sheet.numTilesX = 4;
            sheet.numTilesY = 4;
            sheet.timeMode = ParticleSystemAnimationTimeMode.Lifetime;
            sheet.startFrame = new ParticleSystem.MinMaxCurve(0f, 0.99f);
            sheet.cycleCount = 1;

            var noise = ps.noise;
            noise.enabled = true;
            noise.strength = 0.36f;
            noise.frequency = 3.8f;
            noise.scrollSpeed = 2.4f;
            noise.octaveCount = 2;

            var sizeLife = ps.sizeOverLifetime;
            sizeLife.enabled = true;
            sizeLife.size = new ParticleSystem.MinMaxCurve(1f, new AnimationCurve(
                new Keyframe(0f, 0.68f),
                new Keyframe(0.25f, 1.15f),
                new Keyframe(1f, 0.35f)));

            // True Blackbody Inferno Ramp: keep high green/yellow channels in core so flame burns golden-white!
            var colLife = ps.colorOverLifetime;
            colLife.enabled = true;
            var grad = new Gradient();
            grad.SetKeys(
                new[]
                {
                    new GradientColorKey(new Color(1.0f, 0.98f, 0.82f), 0f),
                    new GradientColorKey(new Color(1.0f, 0.72f, 0.14f), 0.38f),
                    new GradientColorKey(new Color(1.0f, 0.30f, 0.02f), 0.72f),
                    new GradientColorKey(new Color(0.55f, 0.06f, 0.01f), 1f)
                },
                new[]
                {
                    new GradientAlphaKey(0f, 0f),
                    new GradientAlphaKey(0.95f, 0.12f),
                    new GradientAlphaKey(0.70f, 0.55f),
                    new GradientAlphaKey(0f, 1f)
                });
            colLife.color = new ParticleSystem.MinMaxGradient(grad);

            var rend = go.GetComponent<ParticleSystemRenderer>();
            rend.renderMode = ParticleSystemRenderMode.Billboard;
            if (mat != null) rend.sharedMaterial = mat;
        }

        private static void BuildSideCheekManeParticleSystem(Transform parent, Material mat)
        {
            var go = new GameObject("Hellfire_SideCheekMane", typeof(ParticleSystem));
            go.transform.SetParent(parent, false);
            // Positioned behind the cheekbones & temples so fire silhouettes both sides without blocking face
            go.transform.localPosition = new Vector3(0f, -0.031f, -0.088f);
            go.transform.localRotation = Quaternion.Euler(-66f, 0f, 0f);

            var ps = go.GetComponent<ParticleSystem>();
            var main = ps.main;
            main.loop = true;
            main.prewarm = true;
            main.startLifetime = new ParticleSystem.MinMaxCurve(0.22f, 0.38f);
            main.startSpeed = new ParticleSystem.MinMaxCurve(0.34f, 0.64f);
            main.startSize = new ParticleSystem.MinMaxCurve(0.085f, 0.145f);
            main.startRotation = new ParticleSystem.MinMaxCurve(-0.35f, 0.35f);
            main.startColor = new ParticleSystem.MinMaxGradient(
                new Color(1.0f, 0.88f, 0.48f, 0.90f),
                new Color(1.0f, 0.48f, 0.06f, 0.85f));
            main.simulationSpace = ParticleSystemSimulationSpace.World;
            main.maxParticles = 140;
            main.gravityModifier = -0.35f;

            var em = ps.emission;
            em.rateOverTime = 105f;

            var sh = ps.shape;
            sh.shapeType = ParticleSystemShapeType.Donut;
            sh.radius = 0.062f;
            sh.donutRadius = 0.010f;
            sh.scale = new Vector3(1.15f, 0.25f, 0.75f);

            var vel = ps.velocityOverLifetime;
            vel.enabled = true;
            vel.space = ParticleSystemSimulationSpace.Local;
            vel.x = new ParticleSystem.MinMaxCurve(0f);
            vel.y = new ParticleSystem.MinMaxCurve(-0.14f);
            vel.z = new ParticleSystem.MinMaxCurve(0.28f);
            vel.orbitalX = new ParticleSystem.MinMaxCurve(0f);
            vel.orbitalY = new ParticleSystem.MinMaxCurve(0f);
            vel.orbitalZ = new ParticleSystem.MinMaxCurve(0f);
            vel.radial = new ParticleSystem.MinMaxCurve(0.05f); // Hugs cheekbones/temples tightly upward into crown blaze

            var sheet = ps.textureSheetAnimation;
            sheet.enabled = true;
            sheet.mode = ParticleSystemAnimationMode.Grid;
            sheet.numTilesX = 4;
            sheet.numTilesY = 4;
            sheet.startFrame = new ParticleSystem.MinMaxCurve(0f, 0.99f);

            var noise = ps.noise;
            noise.enabled = true;
            noise.strength = 0.32f;
            noise.frequency = 4.2f;
            noise.scrollSpeed = 2.6f;

            var colLife = ps.colorOverLifetime;
            colLife.enabled = true;
            var grad = new Gradient();
            grad.SetKeys(
                new[]
                {
                    new GradientColorKey(new Color(1.0f, 0.94f, 0.62f), 0f),
                    new GradientColorKey(new Color(1.0f, 0.56f, 0.08f), 0.48f),
                    new GradientColorKey(new Color(0.75f, 0.10f, 0.01f), 1f)
                },
                new[]
                {
                    new GradientAlphaKey(0f, 0f),
                    new GradientAlphaKey(0.88f, 0.18f),
                    new GradientAlphaKey(0f, 1f)
                });
            colLife.color = new ParticleSystem.MinMaxGradient(grad);

            var rend = go.GetComponent<ParticleSystemRenderer>();
            if (mat != null) rend.sharedMaterial = mat;
        }

        private static void BuildThroatFurnaceParticleSystem(Transform parent, Material mat)
        {
            var go = new GameObject("Hellfire_ThroatFurnace", typeof(ParticleSystem));
            go.transform.SetParent(parent, false);
            // Nested neatly in the collar throat behind the chin so teeth & chin stay sharp
            go.transform.localPosition = new Vector3(0f, -0.092f, -0.024f);
            go.transform.localRotation = Quaternion.Euler(-85f, 0f, 0f);

            var ps = go.GetComponent<ParticleSystem>();
            var main = ps.main;
            main.loop = true;
            main.prewarm = true;
            main.startLifetime = new ParticleSystem.MinMaxCurve(0.16f, 0.28f);
            main.startSpeed = new ParticleSystem.MinMaxCurve(0.12f, 0.24f);
            main.startSize = new ParticleSystem.MinMaxCurve(0.038f, 0.062f);
            main.startColor = new ParticleSystem.MinMaxGradient(
                new Color(1.0f, 0.96f, 0.72f, 0.90f),
                new Color(1.0f, 0.65f, 0.10f, 0.82f));
            main.simulationSpace = ParticleSystemSimulationSpace.Local;
            main.maxParticles = 42;

            var em = ps.emission;
            em.rateOverTime = 38f;

            var sh = ps.shape;
            sh.shapeType = ParticleSystemShapeType.Sphere;
            sh.radius = 0.018f;
            sh.scale = new Vector3(1.2f, 0.6f, 0.6f);

            var sheet = ps.textureSheetAnimation;
            sheet.enabled = true;
            sheet.mode = ParticleSystemAnimationMode.Grid;
            sheet.numTilesX = 4;
            sheet.numTilesY = 4;
            sheet.startFrame = new ParticleSystem.MinMaxCurve(0f, 0.99f);

            var colLife = ps.colorOverLifetime;
            colLife.enabled = true;
            var grad = new Gradient();
            grad.SetKeys(
                new[]
                {
                    new GradientColorKey(new Color(1.0f, 0.98f, 0.78f), 0f),
                    new GradientColorKey(new Color(1.0f, 0.62f, 0.08f), 0.55f),
                    new GradientColorKey(new Color(0.85f, 0.16f, 0.01f), 1f)
                },
                new[]
                {
                    new GradientAlphaKey(0f, 0f),
                    new GradientAlphaKey(0.90f, 0.22f),
                    new GradientAlphaKey(0f, 1f)
                });
            colLife.color = new ParticleSystem.MinMaxGradient(grad);

            var rend = go.GetComponent<ParticleSystemRenderer>();
            if (mat != null) rend.sharedMaterial = mat;
        }

        private static void BuildSocketGlowParticleSystem(Transform parent, Material mat)
        {
            var go = new GameObject("Hellfire_SocketGlow", typeof(ParticleSystem));
            go.transform.SetParent(parent, false);
            go.transform.localPosition = new Vector3(0f, -0.008f, 0.018f);
            go.transform.localRotation = Quaternion.Euler(-90f, 0f, 0f);

            var ps = go.GetComponent<ParticleSystem>();
            var main = ps.main;
            main.loop = true;
            main.prewarm = true;
            main.startLifetime = new ParticleSystem.MinMaxCurve(0.14f, 0.24f);
            main.startSpeed = new ParticleSystem.MinMaxCurve(0.03f, 0.08f);
            main.startSize = new ParticleSystem.MinMaxCurve(0.011f, 0.019f);
            main.startColor = new ParticleSystem.MinMaxGradient(
                new Color(1.0f, 0.68f, 0.16f, 0.65f),
                new Color(0.95f, 0.28f, 0.02f, 0.55f));
            main.simulationSpace = ParticleSystemSimulationSpace.Local;
            main.maxParticles = 24;

            var em = ps.emission;
            em.rateOverTime = 18f;

            var sh = ps.shape;
            sh.shapeType = ParticleSystemShapeType.Box;
            sh.scale = new Vector3(0.058f, 0.008f, 0.008f);

            var sheet = ps.textureSheetAnimation;
            sheet.enabled = true;
            sheet.mode = ParticleSystemAnimationMode.Grid;
            sheet.numTilesX = 4;
            sheet.numTilesY = 4;
            sheet.startFrame = new ParticleSystem.MinMaxCurve(0f, 0.99f);

            var colLife = ps.colorOverLifetime;
            colLife.enabled = true;
            var grad = new Gradient();
            grad.SetKeys(
                new[] { new GradientColorKey(new Color(1f, 0.90f, 0.42f), 0f), new GradientColorKey(new Color(1f, 0.32f, 0.02f), 1f) },
                new[] { new GradientAlphaKey(0f, 0f), new GradientAlphaKey(0.85f, 0.25f), new GradientAlphaKey(0f, 1f) });
            colLife.color = new ParticleSystem.MinMaxGradient(grad);

            var rend = go.GetComponent<ParticleSystemRenderer>();
            if (mat != null) rend.sharedMaterial = mat;
        }

        private static void BuildEmberSparksParticleSystem(Transform parent, Material mat)
        {
            var go = new GameObject("Hellfire_Embers", typeof(ParticleSystem));
            go.transform.SetParent(parent, false);
            go.transform.localPosition = new Vector3(0f, 0.019f, -0.045f);
            go.transform.localRotation = Quaternion.Euler(-80f, 0f, 0f);

            var ps = go.GetComponent<ParticleSystem>();
            var main = ps.main;
            main.loop = true;
            main.prewarm = true;
            main.startLifetime = new ParticleSystem.MinMaxCurve(0.45f, 1.05f);
            main.startSpeed = new ParticleSystem.MinMaxCurve(0.55f, 1.25f);
            main.startSize = new ParticleSystem.MinMaxCurve(0.010f, 0.024f);
            main.startColor = new ParticleSystem.MinMaxGradient(
                new Color(1.0f, 0.96f, 0.62f, 1f),
                new Color(1.0f, 0.52f, 0.08f, 0.95f));
            main.simulationSpace = ParticleSystemSimulationSpace.World;
            main.maxParticles = 160;
            main.gravityModifier = -0.35f;

            var em = ps.emission;
            em.rateOverTime = 115f;

            var sh = ps.shape;
            sh.shapeType = ParticleSystemShapeType.Sphere;
            sh.radius = 0.095f;

            var noise = ps.noise;
            noise.enabled = true;
            noise.strength = 0.55f;
            noise.frequency = 3.0f;
            noise.scrollSpeed = 1.8f;
            noise.damping = true;

            var sizeLife = ps.sizeOverLifetime;
            sizeLife.enabled = true;
            sizeLife.size = new ParticleSystem.MinMaxCurve(1f, new AnimationCurve(
                new Keyframe(0f, 0.6f),
                new Keyframe(0.2f, 1.0f),
                new Keyframe(1f, 0.08f)));

            var colLife = ps.colorOverLifetime;
            colLife.enabled = true;
            var grad = new Gradient();
            grad.SetKeys(
                new[]
                {
                    new GradientColorKey(new Color(1.0f, 0.96f, 0.65f), 0f),
                    new GradientColorKey(new Color(1.0f, 0.54f, 0.08f), 0.55f),
                    new GradientColorKey(new Color(0.85f, 0.16f, 0.02f), 1f)
                },
                new[]
                {
                    new GradientAlphaKey(0f, 0f),
                    new GradientAlphaKey(1f, 0.10f),
                    new GradientAlphaKey(0f, 1f)
                });
            colLife.color = new ParticleSystem.MinMaxGradient(grad);

            var rend = go.GetComponent<ParticleSystemRenderer>();
            rend.renderMode = ParticleSystemRenderMode.Stretch;
            rend.velocityScale = 0.028f;
            rend.lengthScale = 1.45f;
            if (mat != null) rend.sharedMaterial = mat;
        }

        private static void BuildAshSmokeParticleSystem(Transform parent, Material mat)
        {
            var go = new GameObject("Hellfire_AshSmoke", typeof(ParticleSystem));
            go.transform.SetParent(parent, false);
            go.transform.localPosition = new Vector3(0f, 0.112f, -0.065f);
            go.transform.localRotation = Quaternion.Euler(-78f, 0f, 0f);

            var ps = go.GetComponent<ParticleSystem>();
            var main = ps.main;
            main.loop = true;
            main.prewarm = true;
            main.startLifetime = new ParticleSystem.MinMaxCurve(0.55f, 1.05f);
            main.startSpeed = new ParticleSystem.MinMaxCurve(0.32f, 0.62f);
            main.startSize = new ParticleSystem.MinMaxCurve(0.10f, 0.20f);
            main.startRotation = new ParticleSystem.MinMaxCurve(0f, Mathf.PI * 2f);
            main.startColor = new Color(0.16f, 0.12f, 0.10f, 0.45f);
            main.simulationSpace = ParticleSystemSimulationSpace.World;
            main.maxParticles = 48;

            var em = ps.emission;
            em.rateOverTime = 24f;

            var sh = ps.shape;
            sh.shapeType = ParticleSystemShapeType.Cone;
            sh.angle = 22f;
            sh.radius = 0.068f;

            var sheet = ps.textureSheetAnimation;
            sheet.enabled = true;
            sheet.mode = ParticleSystemAnimationMode.Grid;
            sheet.numTilesX = 2;
            sheet.numTilesY = 2;
            sheet.startFrame = new ParticleSystem.MinMaxCurve(0f, 0.99f);

            var sizeLife = ps.sizeOverLifetime;
            sizeLife.enabled = true;
            sizeLife.size = new ParticleSystem.MinMaxCurve(1f, new AnimationCurve(
                new Keyframe(0f, 0.65f),
                new Keyframe(1f, 1.85f)));

            var colLife = ps.colorOverLifetime;
            colLife.enabled = true;
            var grad = new Gradient();
            grad.SetKeys(
                new[] { new GradientColorKey(new Color(0.24f, 0.14f, 0.09f), 0f), new GradientColorKey(new Color(0.06f, 0.06f, 0.06f), 1f) },
                new[] { new GradientAlphaKey(0f, 0f), new GradientAlphaKey(0.45f, 0.25f), new GradientAlphaKey(0f, 1f) });
            colLife.color = new ParticleSystem.MinMaxGradient(grad);

            var rend = go.GetComponent<ParticleSystemRenderer>();
            if (mat != null) rend.sharedMaterial = mat;
        }

        private static Mesh BuildEyePinpointMeshes()
        {
            var verts = new List<Vector3>(128);
            var uvs = new List<Vector2>(128);
            var cols = new List<Color>(128);
            var tris = new List<int>(256);

            // Tiny intense blazing pinpoint coals centered inside FullSkull's eye orbits (lowered with skull to y = -0.008, z = 0.021)
            AddSpherePatch(verts, uvs, cols, tris, new Vector3(-0.029f, -0.008f, 0.021f), 0.0044f);
            AddSpherePatch(verts, uvs, cols, tris, new Vector3(0.029f, -0.008f, 0.021f), 0.0044f);

            var mesh = new Mesh { name = "GhostRider_EyeCores" };
            mesh.SetVertices(verts);
            mesh.SetUVs(0, uvs);
            mesh.SetColors(cols);
            mesh.SetTriangles(tris, 0);
            mesh.RecalculateNormals();
            mesh.RecalculateTangents();
            return mesh;
        }

        private static void AddSpherePatch(List<Vector3> verts, List<Vector2> uvs, List<Color> cols, List<int> tris, Vector3 c, float r)
        {
            const int segs = 12;
            int b = verts.Count;
            for (int iy = 0; iy <= segs; iy++)
            {
                float v = (float)iy / segs;
                float phi = (v - 0.5f) * Mathf.PI;
                for (int ix = 0; ix <= segs; ix++)
                {
                    float u = (float)ix / segs;
                    float theta = u * Mathf.PI * 2f;
                    Vector3 p = c + new Vector3(Mathf.Cos(phi) * Mathf.Sin(theta), Mathf.Sin(phi), Mathf.Cos(phi) * Mathf.Cos(theta)) * r;
                    verts.Add(p);
                    uvs.Add(new Vector2(u, v));
                    cols.Add(new Color(0.25f, 1.0f, 0f, 1f));
                }
            }
            int stride = segs + 1;
            for (int iy = 0; iy < segs; iy++)
            {
                for (int ix = 0; ix < segs; ix++)
                {
                    int a = b + iy * stride + ix;
                    int bt = a + 1;
                    int ct = a + stride;
                    int d = ct + 1;
                    tris.Add(a); tris.Add(ct); tris.Add(bt);
                    tris.Add(bt); tris.Add(ct); tris.Add(d);
                }
            }
        }

        /// <summary>
        /// Bakes a 1024x1024 4x4 sprite sheet of broad, domain-warped curl-turbulent raging fire plumes
        /// with white-gold incandescent filament cores -> bright amber-orange -> crimson wispy tendrils.
        /// </summary>
        private static void BakeRagingFlameFlipbookTexture(string path, int size, int grid)
        {
            var tex = new Texture2D(size, size, TextureFormat.RGBA32, false);
            var pixels = new Color32[size * size];
            int cellSize = size / grid;

            for (int cy = 0; cy < grid; cy++)
            {
                for (int cx = 0; cx < grid; cx++)
                {
                    float seed = (cy * grid + cx) * 23.71f + 5.1f;
                    for (int py = 0; py < cellSize; py++)
                    {
                        float v = (py + 0.5f) / cellSize; // 0 = base, 1 = licking tip
                        for (int px = 0; px < cellSize; px++)
                        {
                            float u = (px + 0.5f) / cellSize;

                            // Dual-octave domain warp for organic curling/forking fluid fire tendrils
                            float wX = Fbm2D(u * 4.5f + seed, v * 4.5f - seed * 0.3f) - 0.5f;
                            float wY = Fbm2D(u * 6.5f - seed * 0.5f, v * 6.0f + seed * 0.7f) - 0.5f;
                            float wu = u + wX * Mathf.Lerp(0.18f, 0.38f, v);
                            float wv = v + wY * 0.14f;

                            // Broad turbulent flame body that forks into jagged licking flames upward
                            float nFine = Fbm2D(wu * 9.5f + seed * 1.3f, wv * 7.8f - seed * 0.8f);
                            float nMacro = Fbm2D(wu * 4.2f - seed, wv * 3.5f + seed * 0.4f);

                            float halfW = Mathf.Lerp(0.40f, 0.08f, Mathf.Pow(v, 0.78f)) * (0.72f + 0.42f * Mathf.Sin(Mathf.Clamp01(v * 0.90f + 0.10f) * Mathf.PI));
                            float dx = Mathf.Abs(wu - 0.5f) / Mathf.Max(0.05f, halfW);
                            float coreBody = Mathf.Clamp01(1.0f - dx * dx);

                            float edgeX = SmoothStepEdge(0f, 0.16f, Mathf.Min(u, 1f - u));
                            float edgeY = SmoothStepEdge(0.02f, 0.28f, v) * SmoothStepEdge(0f, 0.18f, 1f - v);
                            // Round the base into a soft oval so overlapping quads never show flat bottom bars
                            float baseTaper = Mathf.Clamp01((v - 0.05f) / 0.25f);
                            float ovalBase = Mathf.Clamp01(1.0f - Mathf.Pow((u - 0.5f) * 2.3f, 2f) * (1.0f - baseTaper));

                            float tendrils = nMacro * 0.52f + nFine * 0.48f;
                            float density = coreBody * ovalBase * SmoothStepEdge(0.16f, 0.74f, coreBody * 0.55f + tendrils * 0.68f);
                            float alpha = Mathf.Clamp01(density * edgeX * edgeY * 1.95f);

                            // Blackbody gradient: white-hot core veins -> vivid golden yellow -> fiery orange -> crimson tip
                            float heat = Mathf.Clamp01(coreBody * (1.0f - v * 0.50f) * 0.65f + tendrils * 0.55f);
                            Color col = Color.Lerp(new Color(0.88f, 0.14f, 0.01f), new Color(1.0f, 0.54f, 0.04f), SmoothStepEdge(0.12f, 0.52f, heat));
                            col = Color.Lerp(col, new Color(1.0f, 0.94f, 0.58f), SmoothStepEdge(0.52f, 0.86f, heat));
                            col = Color.Lerp(col, new Color(1.0f, 0.99f, 0.92f), SmoothStepEdge(0.86f, 1.0f, heat));
                            col.a = alpha;

                            pixels[(cy * cellSize + py) * size + (cx * cellSize + px)] = col;
                        }
                    }
                }
            }

            tex.SetPixels32(pixels);
            tex.Apply();
            File.WriteAllBytes(path, tex.EncodeToPNG());
            Object.DestroyImmediate(tex);
        }

        private static void BakeEmberSparkTexture(string path, int size)
        {
            var tex = new Texture2D(size, size, TextureFormat.RGBA32, false);
            var pixels = new Color32[size * size];

            for (int py = 0; py < size; py++)
            {
                float v = (py + 0.5f) / size * 2f - 1f;
                for (int px = 0; px < size; px++)
                {
                    float u = (px + 0.5f) / size * 2f - 1f;
                    float r = Mathf.Sqrt(u * u * 1.15f + v * v);
                    float falloff = Mathf.Clamp01(1.0f - r);
                    float core = Mathf.Pow(falloff, 3.2f);
                    float halo = Mathf.Pow(falloff, 1.55f);

                    Color col = Color.Lerp(new Color(1.0f, 0.34f, 0.02f), new Color(1.0f, 0.98f, 0.82f), core);
                    col.a = Mathf.Clamp01(halo * (r >= 0.98f ? 0f : 1f));
                    pixels[py * size + px] = col;
                }
            }

            tex.SetPixels32(pixels);
            tex.Apply();
            File.WriteAllBytes(path, tex.EncodeToPNG());
            Object.DestroyImmediate(tex);
        }

        private static void BakeAshSmokeFlipbookTexture(string path, int size, int grid)
        {
            var tex = new Texture2D(size, size, TextureFormat.RGBA32, false);
            var pixels = new Color32[size * size];
            int cellSize = size / grid;

            for (int cy = 0; cy < grid; cy++)
            {
                for (int cx = 0; cx < grid; cx++)
                {
                    float seed = (cy * grid + cx) * 29.1f + 9.2f;
                    for (int py = 0; py < cellSize; py++)
                    {
                        float v = (py + 0.5f) / cellSize * 2f - 1f;
                        for (int px = 0; px < cellSize; px++)
                        {
                            float u = (px + 0.5f) / cellSize * 2f - 1f;
                            float r = Mathf.Sqrt(u * u + v * v);
                            float radial = Mathf.Clamp01(1.0f - r);
                            float wisp = Fbm2D((u + 1.5f) * 2.6f + seed, (v + 1.5f) * 2.6f - seed);
                            float alpha = Mathf.Clamp01(Mathf.Pow(radial, 1.4f) * SmoothStepEdge(0.18f, 0.85f, wisp) * 1.15f);
                            float shade = Mathf.Lerp(0.12f, 0.28f, wisp);
                            pixels[(cy * cellSize + py) * size + (cx * cellSize + px)] = new Color(shade, shade * 0.9f, shade * 0.85f, alpha);
                        }
                    }
                }
            }

            tex.SetPixels32(pixels);
            tex.Apply();
            File.WriteAllBytes(path, tex.EncodeToPNG());
            Object.DestroyImmediate(tex);
        }

        private static float SmoothStepEdge(float edge0, float edge1, float x)
        {
            float t = Mathf.Clamp01((x - edge0) / Mathf.Max(1e-5f, edge1 - edge0));
            return t * t * (3f - 2f * t);
        }

        private static float Fbm2D(float x, float y)
        {
            float sum = 0f, amp = 0.5f;
            for (int i = 0; i < 4; i++)
            {
                sum += amp * Noise2D(x, y);
                x = x * 2.03f + 13.7f;
                y = y * 2.07f + 7.1f;
                amp *= 0.5f;
            }
            return sum;
        }

        private static float Noise2D(float x, float y)
        {
            int ix = Mathf.FloorToInt(x);
            int iy = Mathf.FloorToInt(y);
            float fx = x - ix;
            float fy = y - iy;
            fx = fx * fx * (3f - 2f * fx);
            fy = fy * fy * (3f - 2f * fy);
            float a = Hash2(ix, iy);
            float b = Hash2(ix + 1, iy);
            float c = Hash2(ix, iy + 1);
            float d = Hash2(ix + 1, iy + 1);
            return Mathf.Lerp(Mathf.Lerp(a, b, fx), Mathf.Lerp(c, d, fx), fy);
        }

        private static float Hash2(int x, int y)
        {
            int n = x * 374761393 + y * 668265263;
            n = (n ^ (n >> 13)) * 1274126177;
            return ((n ^ (n >> 16)) & 0x7FFFFFFF) / 2147483647f;
        }

        private static Material CreateParticleMaterial(string path, Shader sh, Texture2D tex, Color tint, float intensity, float turbulence, bool additive)
        {
            var mat = CreateOrUpdateMaterial(path, sh);
            if (mat == null) return null;
            if (tex != null) mat.SetTexture("_BaseMap", tex);
            mat.SetColor("_BaseColor", tint);
            mat.SetFloat("_Intensity", intensity);
            mat.SetFloat("_Turbulence", turbulence);
            mat.SetFloat("_SrcBlend", (float)BlendMode.SrcAlpha);
            mat.SetFloat("_DstBlend", (float)(additive ? BlendMode.One : BlendMode.OneMinusSrcAlpha));
            EditorUtility.SetDirty(mat);
            return mat;
        }

        private static Material CreateOrUpdateMaterial(string path, Shader sh)
        {
            if (sh == null) return null;
            var mat = AssetDatabase.LoadAssetAtPath<Material>(path);
            if (mat == null)
            {
                mat = new Material(sh);
                AssetDatabase.CreateAsset(mat, path);
            }
            else
            {
                mat.shader = sh;
            }
            return mat;
        }

        private static void ConfigureParticleTextureImport(string path)
        {
            var imp = AssetImporter.GetAtPath(path) as TextureImporter;
            if (imp == null) return;
            imp.textureType = TextureImporterType.Default;
            imp.sRGBTexture = true;
            imp.alphaIsTransparency = true;
            imp.wrapMode = TextureWrapMode.Clamp;
            imp.mipmapEnabled = true;
            imp.maxTextureSize = 1024;
            imp.SaveAndReimport();
        }

        private static void RegisterAlwaysIncludedShader(Shader sh)
        {
            if (sh == null) return;
            var gs = AssetDatabase.LoadAllAssetsAtPath("ProjectSettings/GraphicsSettings.asset");
            if (gs == null || gs.Length == 0) return;
            var so = new SerializedObject(gs[0]);
            var prop = so.FindProperty("m_AlwaysIncludedShaders");
            for (int i = 0; i < prop.arraySize; i++)
            {
                if (prop.GetArrayElementAtIndex(i).objectReferenceValue == sh) return;
            }
            int idx = prop.arraySize;
            prop.InsertArrayElementAtIndex(idx);
            prop.GetArrayElementAtIndex(idx).objectReferenceValue = sh;
            so.ApplyModifiedProperties();
        }

        private static void EnsureFolder(string path)
        {
            if (AssetDatabase.IsValidFolder(path)) return;
            string parent = Path.GetDirectoryName(path)?.Replace("\\", "/");
            string name = Path.GetFileName(path);
            if (!string.IsNullOrEmpty(parent) && !string.IsNullOrEmpty(name))
            {
                AssetDatabase.CreateFolder(parent, name);
            }
        }
    }
}
