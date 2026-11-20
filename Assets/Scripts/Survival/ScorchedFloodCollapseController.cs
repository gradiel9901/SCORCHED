using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;
using Scorched.Inventory;

namespace Scorched.Survival
{
    /// <summary>
    /// Multi-Stage Catastrophic Monsoon Flood Collapse Controller for targeted ShadeZoneBuildings reaching 0% durability:
    /// - Stage 1 (0.0s - 0.55s): Structural concrete/timber fracture crack audio, proximity camera tremor,
    ///   14 GPU-instanced fractured debris chunks propelled radially into the water, and immediate interior flood/collider disable.
    /// - Stage 2 (0.25s - 2.65s): MonsoonShelterDevour_VFX muddy torrent eruption + expanding foam ring + 18-degree structural tilt & -4.5m sink.
    /// </summary>
    public class ScorchedFloodCollapseController : MonoBehaviour
    {
        private struct DebrisShardState
        {
            public Vector3 Position;
            public Vector3 Velocity;
            public Quaternion Rotation;
            public Vector3 SpinEuler;
            public Vector3 Scale;
        }

        private const int DebrisShardCount = 14;
        private static Mesh _sharedShardMesh;
        private static Material _sharedDebrisMat;
        private static Material _sharedTorrentVfxMat;
        private static Material _sharedFoamRingMat;

        private bool _isCollapsing;

        public static void TriggerCollapse(ShadeZoneBuilding building)
        {
            if (building == null || MonsoonDelugeController.IsPveNoFloodActive) return;
            var existing = building.GetComponent<ScorchedFloodCollapseController>();
            if (existing == null) existing = building.gameObject.AddComponent<ScorchedFloodCollapseController>();
            existing.BeginCollapse(building);
        }

        private void BeginCollapse(ShadeZoneBuilding building)
        {
            if (_isCollapsing) return;
            _isCollapsing = true;
            StartCoroutine(CollapseRoutine(building));
        }

        private IEnumerator CollapseRoutine(ShadeZoneBuilding building)
        {
            Bounds bBounds = ComputeVisualBounds(building);
            float waterY = Mathf.Max(bBounds.min.y + 0.35f, MonsoonDelugeController.CurrentFloodWaterY);

            // Stage 1A: Immediately strip shelter protection & flood interior containers so nobody camps inside
            DisableShelterColliders(building);
            FloodInteriorContainers(building);

            // Stage 1B: Audio & proximity camera tremor + initial radial splash bursts
            PlayWaterBreachAudio(bBounds.center);
            SpawnMonsoonDevourVfx(bBounds, waterY);

            // Stage 1C: Initialize 14 GPU-instanced 3D fractured masonry/timber chunks (zero per-shard GameObjects)
            EnsureSharedAssets();
            var shards = new DebrisShardState[DebrisShardCount];
            var matrices = new Matrix4x4[DebrisShardCount];
            for (int i = 0; i < DebrisShardCount; i++)
            {
                float angle = (i / (float)DebrisShardCount) * Mathf.PI * 2f + UnityEngine.Random.Range(-0.22f, 0.22f);
                Vector3 radial = new Vector3(Mathf.Cos(angle), 0f, Mathf.Sin(angle));
                Vector3 spawnPos = new Vector3(
                    bBounds.center.x + radial.x * UnityEngine.Random.Range(0.4f, bBounds.extents.x * 0.72f),
                    waterY + UnityEngine.Random.Range(0.8f, Mathf.Max(1.8f, bBounds.size.y * 0.65f)),
                    bBounds.center.z + radial.z * UnityEngine.Random.Range(0.4f, bBounds.extents.z * 0.72f));

                shards[i] = new DebrisShardState
                {
                    Position = spawnPos,
                    Velocity = radial * UnityEngine.Random.Range(3.2f, 7.8f) + Vector3.up * UnityEngine.Random.Range(2.4f, 6.2f),
                    Rotation = UnityEngine.Random.rotationUniform,
                    SpinEuler = new Vector3(
                        UnityEngine.Random.Range(-220f, 220f),
                        UnityEngine.Random.Range(-220f, 220f),
                        UnityEngine.Random.Range(-220f, 220f)),
                    Scale = new Vector3(
                        UnityEngine.Random.Range(0.28f, 0.72f),
                        UnityEngine.Random.Range(0.18f, 0.52f),
                        UnityEngine.Random.Range(0.32f, 0.85f))
                };
                matrices[i] = Matrix4x4.TRS(shards[i].Position, shards[i].Rotation, shards[i].Scale);
            }

            // Collect structural child panels to fracture & tilt up to 18 degrees during devour sink
            var fragments = CollectTiltTargets(building.transform);
            var startRotList = new List<Quaternion>(fragments.Count);
            var tiltEulers = new List<Vector3>(fragments.Count);
            for (int i = 0; i < fragments.Count; i++)
            {
                Transform t = fragments[i];
                startRotList.Add(t.localRotation);
                tiltEulers.Add(new Vector3(
                    UnityEngine.Random.Range(-18f, 18f),
                    UnityEngine.Random.Range(-8f, 8f),
                    UnityEngine.Random.Range(-18f, 18f)));
            }

            Vector3 rootStart = building.transform.position;
            const float sinkDuration = 2.55f;
            float elapsed = 0f;

            while (elapsed < sinkDuration)
            {
                float dt = Time.deltaTime;
                elapsed += dt;
                float u = Mathf.Clamp01(elapsed / sinkDuration);
                float ease = u * u * (3f - 2f * u);

                // Subtle tremor shudder during Stage 1 + smooth -4.5m engulfing sink
                float tremor = elapsed < 0.75f ? (1f - elapsed / 0.75f) * 0.08f : 0f;
                Vector3 shakeOffset = tremor > 0.001f
                    ? new Vector3(Mathf.Sin(elapsed * 54f) * tremor, 0f, Mathf.Cos(elapsed * 49f) * tremor)
                    : Vector3.zero;
                building.transform.position = rootStart + new Vector3(0f, -4.5f * ease, 0f) + shakeOffset;

                for (int i = 0; i < fragments.Count; i++)
                {
                    if (fragments[i] == null) continue;
                    fragments[i].localRotation = startRotList[i] * Quaternion.Euler(tiltEulers[i] * ease);
                }

                // Update & GPU-instance draw all 14 debris chunks in 1 instanced draw call
                int activeShards = 0;
                for (int i = 0; i < DebrisShardCount; i++)
                {
                    if (shards[i].Position.y < waterY - 1.2f) continue;
                    shards[i].Velocity.y -= 14.5f * dt;
                    shards[i].Position += shards[i].Velocity * dt;
                    shards[i].Rotation = Quaternion.Euler(shards[i].SpinEuler * dt) * shards[i].Rotation;
                    matrices[activeShards++] = Matrix4x4.TRS(shards[i].Position, shards[i].Rotation, shards[i].Scale);
                }

                if (activeShards > 0 && _sharedShardMesh != null && _sharedDebrisMat != null)
                {
                    Graphics.DrawMeshInstanced(_sharedShardMesh, 0, _sharedDebrisMat, matrices, activeShards, null, ShadowCastingMode.Off, false);
                }

                yield return null;
            }

            // Hide visuals cleanly once sunk beneath floodwater
            var renderers = building.GetComponentsInChildren<Renderer>(true);
            for (int i = 0; i < renderers.Length; i++)
            {
                if (renderers[i] != null && renderers[i].GetComponent<ParticleSystem>() == null)
                {
                    renderers[i].enabled = false;
                }
            }
        }

        private static Bounds ComputeVisualBounds(ShadeZoneBuilding building)
        {
            var renderers = building.GetComponentsInChildren<Renderer>(true);
            bool hasBounds = false;
            Bounds total = default;
            for (int i = 0; i < renderers.Length; i++)
            {
                if (renderers[i] == null || renderers[i] is ParticleSystemRenderer) continue;
                if (!hasBounds) { total = renderers[i].bounds; hasBounds = true; }
                else total.Encapsulate(renderers[i].bounds);
            }
            return hasBounds ? total : new Bounds(building.transform.position + Vector3.up * 2f, new Vector3(8f, 4f, 8f));
        }

        private static void DisableShelterColliders(ShadeZoneBuilding building)
        {
            var cols = building.GetComponentsInChildren<Collider>(true);
            for (int i = 0; i < cols.Length; i++)
            {
                if (cols[i] != null && !cols[i].isTrigger)
                {
                    cols[i].enabled = false;
                }
            }
        }

        private static void FloodInteriorContainers(ShadeZoneBuilding building)
        {
            var containers = LootContainerInteractable.ActiveContainers;
            for (int i = 0; i < containers.Count; i++)
            {
                LootContainerInteractable c = containers[i];
                if (c != null && building != null && building.ContainsWorldPoint(c.transform.position))
                {
                    c.IncinerateIntoAshesAuthoritative();
                }
            }
        }

        private static List<Transform> CollectTiltTargets(Transform root)
        {
            var list = new List<Transform>(root.childCount);
            for (int i = 0; i < root.childCount; i++)
            {
                Transform child = root.GetChild(i);
                if (child != null && child.GetComponent<ParticleSystem>() == null)
                {
                    list.Add(child);
                }
            }
            return list;
        }

        private static void EnsureSharedAssets()
        {
            if (_sharedShardMesh == null)
            {
                var tmp = GameObject.CreatePrimitive(PrimitiveType.Cube);
                _sharedShardMesh = tmp.GetComponent<MeshFilter>().sharedMesh;
                Destroy(tmp);
            }

            var manifest = MonsoonResourceManifest.Load();

            if (_sharedDebrisMat == null)
            {
                Shader sh = Shader.Find("Scorched/Environment/ScorchedFloodCollapse")
                            ?? Shader.Find("Universal Render Pipeline/Lit");
                if (sh != null)
                {
                    _sharedDebrisMat = new Material(sh)
                    {
                        name = "M_MonsoonDebris_Instanced",
                        enableInstancing = true
                    };
                    if (_sharedDebrisMat.HasProperty("_BaseColor"))
                    {
                        _sharedDebrisMat.SetColor("_BaseColor", new Color(0.28f, 0.25f, 0.22f, 1f));
                    }
                    if (manifest != null)
                    {
                        if (manifest.splinteredDebrisAtlasTex != null && _sharedDebrisMat.HasProperty("_BaseMap"))
                        {
                            _sharedDebrisMat.SetTexture("_BaseMap", manifest.splinteredDebrisAtlasTex);
                        }
                        if (manifest.collapseFractureNormalTex != null && _sharedDebrisMat.HasProperty("_CrackNormalMap"))
                        {
                            _sharedDebrisMat.SetTexture("_CrackNormalMap", manifest.collapseFractureNormalTex);
                        }
                    }
                    _sharedDebrisMat.SetFloat("_CrackIntensity", 0.85f);
                    _sharedDebrisMat.SetFloat("_WaterlogLevel", 0.90f);
                }
            }
        }

        private static void SpawnMonsoonDevourVfx(Bounds b, float waterY)
        {
            var manifest = MonsoonResourceManifest.Load();
            Texture2D torrentTex = manifest != null
                ? (manifest.muddyTorrentEruptionTex ?? manifest.rainSplashTex ?? manifest.eventFogSheetTex)
                : null;
            Texture2D foamTex = manifest != null
                ? (manifest.floodFoamTex ?? manifest.eventFogSheetTex)
                : null;

            Shader shader = Shader.Find("Universal Render Pipeline/Particles/Unlit") ?? Shader.Find("Particles/Standard Unlit");

            var fxRoot = new GameObject("MonsoonShelterDevour_VFX");
            fxRoot.transform.position = new Vector3(b.center.x, waterY, b.center.z);

            // 1. Muddy Torrent Eruption Plume
            var ps = fxRoot.AddComponent<ParticleSystem>();
            ps.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
            var renderer = fxRoot.GetComponent<ParticleSystemRenderer>();
            renderer.renderMode = ParticleSystemRenderMode.Billboard;
            renderer.shadowCastingMode = ShadowCastingMode.Off;
            renderer.enableGPUInstancing = true;

            if (_sharedTorrentVfxMat == null && shader != null)
            {
                _sharedTorrentVfxMat = new Material(shader) { name = "M_MonsoonDevourTorrent", enableInstancing = true };
                if (torrentTex != null) _sharedTorrentVfxMat.SetTexture("_BaseMap", torrentTex);
                _sharedTorrentVfxMat.SetFloat("_Surface", 1f);
                _sharedTorrentVfxMat.SetFloat("_Blend", 2f);
                _sharedTorrentVfxMat.EnableKeyword("_SURFACE_TYPE_TRANSPARENT");
                _sharedTorrentVfxMat.renderQueue = 3000;
            }
            if (_sharedTorrentVfxMat != null) renderer.sharedMaterial = _sharedTorrentVfxMat;

            var main = ps.main;
            main.duration = 2.6f;
            main.loop = false;
            main.maxParticles = 96;
            main.startLifetime = new ParticleSystem.MinMaxCurve(1.2f, 2.2f);
            main.startSpeed = new ParticleSystem.MinMaxCurve(3.4f, 8.2f);
            main.startSize = new ParticleSystem.MinMaxCurve(2.4f, 5.4f);
            main.startColor = new Color(0.58f, 0.56f, 0.52f, 0.72f);
            main.gravityModifier = 0.65f;

            var shape = ps.shape;
            shape.shapeType = ParticleSystemShapeType.Box;
            shape.scale = new Vector3(Mathf.Max(3f, b.size.x * 0.78f), 0.7f, Mathf.Max(3f, b.size.z * 0.78f));

            var em = ps.emission;
            em.rateOverTime = 0f;
            em.SetBursts(new[]
            {
                new ParticleSystem.Burst(0f, 36),
                new ParticleSystem.Burst(0.35f, 32),
                new ParticleSystem.Burst(0.85f, 24)
            });

            // 2. Expanding Horizontal Churning Foam Ring
            var ringGo = new GameObject("FloodDevour_FoamWaveRing");
            ringGo.transform.SetParent(fxRoot.transform, false);
            ringGo.transform.localPosition = new Vector3(0f, 0.08f, 0f);
            var ringPs = ringGo.AddComponent<ParticleSystem>();
            ringPs.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
            var ringRend = ringGo.GetComponent<ParticleSystemRenderer>();
            ringRend.renderMode = ParticleSystemRenderMode.HorizontalBillboard;
            ringRend.shadowCastingMode = ShadowCastingMode.Off;
            ringRend.enableGPUInstancing = true;

            if (_sharedFoamRingMat == null && shader != null)
            {
                _sharedFoamRingMat = new Material(shader) { name = "M_MonsoonDevourFoamRing", enableInstancing = true };
                if (foamTex != null) _sharedFoamRingMat.SetTexture("_BaseMap", foamTex);
                _sharedFoamRingMat.SetFloat("_Surface", 1f);
                _sharedFoamRingMat.EnableKeyword("_SURFACE_TYPE_TRANSPARENT");
                _sharedFoamRingMat.renderQueue = 3001;
            }
            if (_sharedFoamRingMat != null) ringRend.sharedMaterial = _sharedFoamRingMat;

            var rMain = ringPs.main;
            rMain.duration = 2.6f;
            rMain.loop = false;
            rMain.maxParticles = 24;
            rMain.startLifetime = 2.0f;
            rMain.startSpeed = 0.8f;
            rMain.startSize = Mathf.Max(b.size.x, b.size.z) * 1.15f;
            rMain.startColor = new Color(0.76f, 0.84f, 0.86f, 0.55f);

            var rSize = ringPs.sizeOverLifetime;
            rSize.enabled = true;
            rSize.size = new ParticleSystem.MinMaxCurve(1f, new AnimationCurve(new Keyframe(0f, 0.45f), new Keyframe(1f, 1.85f)));

            var rEm = ringPs.emission;
            rEm.rateOverTime = 0f;
            rEm.SetBursts(new[] { new ParticleSystem.Burst(0f, 6), new ParticleSystem.Burst(0.55f, 6) });

            ps.Play();
            ringPs.Play();
            Destroy(fxRoot, 5.5f);
        }

        private static void PlayWaterBreachAudio(Vector3 pos)
        {
            const int rate = 22050;
            int samples = (int)(rate * 2.1f);
            float[] data = new float[samples];
            var rng = new System.Random(5150);
            float lp = 0f;
            for (int i = 0; i < samples; i++)
            {
                float t = (float)i / rate;
                float w = (float)(rng.NextDouble() * 2.0 - 1.0);
                lp = lp * 0.94f + w * 0.06f;
                float crackSnap = t < 0.14f ? Mathf.Exp(-t * 28f) * w * 0.65f : 0f;
                float env = Mathf.Exp(-t * 1.5f);
                data[i] = Mathf.Clamp((lp * 1.85f + w * 0.25f) * env + crackSnap, -0.95f, 0.95f);
            }
            var clip = AudioClip.Create("FloodCollapseSplash", samples, 1, rate, false);
            clip.SetData(data, 0);
            float sfxScale = Scorched.Audio.ScorchedAudioManager.Instance != null
                ? Scorched.Audio.ScorchedAudioManager.Instance.SfxVolumeScale
                : Scorched.Settings.ScorchedSettingsManager.SfxVolume * Scorched.Audio.ScorchedAudioManager.DefaultSfxMixTrim;
            AudioSource.PlayClipAtPoint(clip, pos, 0.90f * sfxScale);
        }
    }
}
