using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;
using Scorched.Inventory;

namespace Scorched.Survival
{
    /// <summary>
    /// Custom PVE Hangar Breaking & Collapse Controller triggered when a PVE ShadeZoneBuilding hits 0% durability:
    /// 1) Destroys/incinerates all interior LootContainerInteractable chests and interior props inside the hangar volume.
    /// 2) Applies the custom Scorched/Environment/PveHangarDestruction shader & material across hangar structural meshes.
    /// 3) Plays multi-stage structural breaking animation (seismic shudder, roof buckling/caving, inward wall tilt & sink)
    ///    with 24 GPU-instanced tumbling debris chunks and heavy structural dust/spark bursts.
    /// </summary>
    [DisallowMultipleComponent]
    public class ScorchedPveHangarCollapseController : MonoBehaviour
    {
        private static readonly int BaseMapId = Shader.PropertyToID("_BaseMap");
        private static readonly int MainTexId = Shader.PropertyToID("_MainTex");
        private static readonly int BaseColorId = Shader.PropertyToID("_BaseColor");
        private static readonly int ColorId = Shader.PropertyToID("_Color");
        private static readonly int FractureProgressId = Shader.PropertyToID("_FractureProgress");
        private static readonly int CollapseCutoutId = Shader.PropertyToID("_CollapseCutout");
        private static readonly int BuckleAmplitudeId = Shader.PropertyToID("_BuckleAmplitude");

        private struct DebrisShard
        {
            public Vector3 Position;
            public Vector3 Velocity;
            public Quaternion Rotation;
            public Vector3 SpinEuler;
            public Vector3 Scale;
        }

        private const int DebrisCount = 24;
        private static Mesh s_shardMesh;
        private static Material s_debrisMat;
        private static Material s_destructionTemplateMat;

        private bool _isCollapsing;

        public static void TriggerCollapse(ShadeZoneBuilding building)
        {
            if (building == null) return;
            var ctrl = building.GetComponent<ScorchedPveHangarCollapseController>();
            if (ctrl == null)
            {
                ctrl = building.gameObject.AddComponent<ScorchedPveHangarCollapseController>();
            }
            ctrl.BeginCollapse(building);
        }

        private void BeginCollapse(ShadeZoneBuilding building)
        {
            if (_isCollapsing) return;
            _isCollapsing = true;
            StartCoroutine(CollapseRoutine(building));
        }

        private IEnumerator CollapseRoutine(ShadeZoneBuilding building)
        {
            EnsureSharedAssets();

            Bounds bBounds = ComputeVisualBounds(building);

            // 1. Immediately disable physical roof/shelter protection & destroy all interior loot & objects inside the hangar
            DisableHangarTriggerAndInteriorColliders(building);
            DestroyInteriorLootAndObjects(building, bBounds);
            PlayDestructionAudio(bBounds.center);
            SpawnCollapseDustAndSparks(bBounds);

            // 2. Gather structural hangar renderers & swap onto custom PveHangarDestruction material preserving albedo/tint
            var renderers = new List<Renderer>(64);
            var roofRenderers = new List<Renderer>(16);
            var matPropBlock = new MaterialPropertyBlock();
            CollectHangarRenderers(building, renderers, roofRenderers);
            ApplyDestructionShaderMaterials(renderers);

            // 3. Gather structural child transforms for multi-axis breaking tilt & cave-in animation
            var structuralTargets = CollectStructuralTargets(building.transform);
            var startLocalPositions = new Vector3[structuralTargets.Count];
            var startLocalRots = new Quaternion[structuralTargets.Count];
            var caveRotEulers = new Vector3[structuralTargets.Count];
            var sinkOffsets = new Vector3[structuralTargets.Count];
            Vector3 boundsCenterWorld = bBounds.center;

            for (int i = 0; i < structuralTargets.Count; i++)
            {
                Transform t = structuralTargets[i];
                startLocalPositions[i] = t.localPosition;
                startLocalRots[i] = t.localRotation;

                // Tilt walls inward/sideways and buckle roof downward toward center
                Vector3 toCenter = boundsCenterWorld - t.position;
                toCenter.y = 0f;
                Vector3 sideAxis = toCenter.sqrMagnitude > 0.01f
                    ? Vector3.Cross(Vector3.up, toCenter.normalized)
                    : Vector3.right;
                float angle = Random.Range(14f, 28f) * (Random.value > 0.4f ? 1f : -0.6f);
                caveRotEulers[i] = sideAxis * angle + new Vector3(Random.Range(-6f, 6f), Random.Range(-4f, 4f), Random.Range(-6f, 6f));
                sinkOffsets[i] = new Vector3(
                    Random.Range(-0.45f, 0.45f),
                    -Random.Range(1.2f, 2.9f),
                    Random.Range(-0.45f, 0.45f));
            }

            // 4. Initialize 24 GPU-instanced flying fractured steel/concrete chunks
            var shards = new DebrisShard[DebrisCount];
            var matrices = new Matrix4x4[DebrisCount];
            for (int i = 0; i < DebrisCount; i++)
            {
                float angle = (i / (float)DebrisCount) * Mathf.PI * 2f + Random.Range(-0.25f, 0.25f);
                Vector3 radial = new Vector3(Mathf.Cos(angle), 0f, Mathf.Sin(angle));
                shards[i] = new DebrisShard
                {
                    Position = bBounds.center + new Vector3(
                        Random.Range(-bBounds.extents.x * 0.7f, bBounds.extents.x * 0.7f),
                        Random.Range(1.2f, Mathf.Max(2.5f, bBounds.size.y * 0.7f)),
                        Random.Range(-bBounds.extents.z * 0.7f, bBounds.extents.z * 0.7f)),
                    Velocity = radial * Random.Range(3.5f, 9.5f) + Vector3.up * Random.Range(3.2f, 8.2f),
                    Rotation = Random.rotationUniform,
                    SpinEuler = new Vector3(Random.Range(-280f, 280f), Random.Range(-280f, 280f), Random.Range(-280f, 280f)),
                    Scale = new Vector3(Random.Range(0.28f, 0.85f), Random.Range(0.14f, 0.42f), Random.Range(0.32f, 0.92f))
                };
                matrices[i] = Matrix4x4.TRS(shards[i].Position, shards[i].Rotation, shards[i].Scale);
            }

            // 5. Animate 2.85s multi-stage breaking sequence
            const float totalDuration = 2.85f;
            float elapsed = 0f;
            while (elapsed < totalDuration)
            {
                float dt = Time.deltaTime;
                elapsed += dt;
                float u = Mathf.Clamp01(elapsed / totalDuration);

                // Stage A (0..0.45): intense high-frequency seismic fracture tremor + rapid crack growth
                // Stage B (0.20..1.0): roof/frame buckles, tears, tilts & caves into charred ruin
                float tremorEnv = Mathf.Clamp01(1f - u * 1.4f);
                float shakeAmp = 0.14f * tremorEnv;
                Vector3 shakeVec = new Vector3(
                    Mathf.Sin(elapsed * 53f),
                    Mathf.Cos(elapsed * 47f) * 0.6f,
                    Mathf.Sin(elapsed * 61f)) * shakeAmp;

                float collapseCurve = Mathf.SmoothStep(0f, 1f, Mathf.Clamp01((u - 0.12f) / 0.88f));
                float fractureVal = Mathf.Clamp01(Mathf.Pow(u, 0.65f));
                float cutoutVal = Mathf.Clamp01((u - 0.18f) / 0.82f) * 0.68f;

                for (int i = 0; i < renderers.Count; i++)
                {
                    Renderer r = renderers[i];
                    if (r == null) continue;
                    r.GetPropertyBlock(matPropBlock);
                    matPropBlock.SetFloat(FractureProgressId, fractureVal);
                    matPropBlock.SetFloat(CollapseCutoutId, cutoutVal);
                    r.SetPropertyBlock(matPropBlock);
                }

                for (int i = 0; i < structuralTargets.Count; i++)
                {
                    Transform t = structuralTargets[i];
                    if (t == null) continue;
                    t.localPosition = startLocalPositions[i] + sinkOffsets[i] * collapseCurve + shakeVec;
                    t.localRotation = startLocalRots[i] * Quaternion.Euler(caveRotEulers[i] * collapseCurve);
                }

                float floorY = bBounds.min.y + 0.1f;
                for (int i = 0; i < DebrisCount; i++)
                {
                    DebrisShard s = shards[i];
                    s.Velocity.y -= 16.5f * dt;
                    s.Position += s.Velocity * dt;
                    if (s.Position.y <= floorY)
                    {
                        s.Position.y = floorY;
                        s.Velocity.x *= 0.65f;
                        s.Velocity.z *= 0.65f;
                        s.Velocity.y = Mathf.Abs(s.Velocity.y) * 0.25f;
                        s.SpinEuler *= 0.5f;
                    }
                    s.Rotation = Quaternion.Euler(s.SpinEuler * dt) * s.Rotation;
                    shards[i] = s;
                    matrices[i] = Matrix4x4.TRS(s.Position, s.Rotation, s.Scale);
                }

                if (s_shardMesh != null && s_debrisMat != null)
                {
                    Graphics.RenderMeshInstanced(new RenderParams(s_debrisMat), s_shardMesh, 0, matrices);
                }

                yield return null;
            }

            // 6. Final state: hide collapsed canopy/roof sheets cleanly & disable remaining structural colliders so survivors/AI never wedge in tilted shells
            for (int i = 0; i < roofRenderers.Count; i++)
            {
                if (roofRenderers[i] != null) roofRenderers[i].enabled = false;
            }
            Collider[] finalCols = building.GetComponentsInChildren<Collider>(true);
            for (int i = 0; i < finalCols.Length; i++)
            {
                if (finalCols[i] != null && !(finalCols[i] is TerrainCollider))
                {
                    finalCols[i].enabled = false;
                }
            }
        }

        private static Bounds ComputeVisualBounds(ShadeZoneBuilding building)
        {
            if (building.TriggerVolume != null)
            {
                return building.TriggerVolume.bounds;
            }
            var r = building.GetComponentInChildren<Renderer>();
            return r != null ? r.bounds : new Bounds(building.transform.position + Vector3.up * 3f, new Vector3(24f, 8f, 24f));
        }

        private static void DisableHangarTriggerAndInteriorColliders(ShadeZoneBuilding building)
        {
            if (building.TriggerVolume != null)
            {
                building.TriggerVolume.enabled = false;
            }

            Collider[] cols = building.GetComponentsInChildren<Collider>(true);
            for (int i = 0; i < cols.Length; i++)
            {
                Collider c = cols[i];
                if (c == null) continue;
                string lower = c.name.ToLowerInvariant();
                if (c.isTrigger || lower.Contains("roof") || lower.Contains("canopy") || lower.Contains("ceiling") || lower.Contains("hangar"))
                {
                    // Disable roof/wall shell colliders after short grace or immediately if trigger/roof so survivors are never trapped
                    if (c.isTrigger || lower.Contains("roof") || lower.Contains("canopy") || lower.Contains("ceiling"))
                    {
                        c.enabled = false;
                    }
                }
            }
        }

        private static void DestroyInteriorLootAndObjects(ShadeZoneBuilding building, Bounds volumeBounds)
        {
            // Expand horizontal check slightly inside the hangar footprint, clamped vertically inside hangar interior
            Bounds expanded = volumeBounds;
            expanded.Expand(new Vector3(1.5f, 1.0f, 1.5f));

            // 1. Incinerate/destroy all LootContainerInteractables inside this hangar (parented OR unparented inside bounds)
            var allLoot = FindObjectsByType<LootContainerInteractable>(FindObjectsInactive.Exclude);
            for (int i = 0; i < allLoot.Length; i++)
            {
                LootContainerInteractable container = allLoot[i];
                if (container == null) continue;
                bool isInside = container.transform.IsChildOf(building.transform) ||
                                building.ContainsWorldPoint(container.transform.position) ||
                                expanded.Contains(container.transform.position);
                if (isInside)
                {
                    container.IncinerateIntoAshesAuthoritative();
                }
            }

            // 2. Destroy all interior objects/props inside this hangar (crates, pallets, barrels, containers, loose pickups)
            // Keep the structural hangar shell renderers so the breaking animation plays cleanly on the hangar walls/roof.
            var childTransforms = building.GetComponentsInChildren<Transform>(true);
            for (int i = 0; i < childTransforms.Length; i++)
            {
                Transform child = childTransforms[i];
                if (child == null || child == building.transform) continue;
                if (IsInteriorPropObject(child.name) && child.GetComponentInParent<LootContainerInteractable>(true) == null)
                {
                    DisableOrDestroyPropObject(child.gameObject);
                }
            }

            // Also sweep any non-parented interior objects/pickups resting inside this hangar's TriggerVolume bounds
            Collider[] hitCols = Physics.OverlapBox(
                volumeBounds.center,
                volumeBounds.extents + new Vector3(0.5f, 0.5f, 0.5f),
                Quaternion.identity,
                ~0,
                QueryTriggerInteraction.Collide);

            for (int i = 0; i < hitCols.Length; i++)
            {
                Collider col = hitCols[i];
                if (col == null || col is TerrainCollider) continue;

                GameObject rootObj = col.gameObject;
                if (rootObj.GetComponentInParent<Scorched.Player.PlayerHealthController>() != null) continue;
                if (rootObj.GetComponentInParent<Scorched.AI.PveZombieController>() != null) continue;
                if (rootObj.GetComponentInParent<ExtractionPadInteractable>() != null) continue;

                // Destroy dropped world item pickups inside the destroyed hangar
                var pickup = rootObj.GetComponentInParent<WorldItemPickup>();
                if (pickup != null)
                {
                    DisableOrDestroyPropObject(pickup.gameObject);
                    continue;
                }

                if (!rootObj.transform.IsChildOf(building.transform) && IsInteriorPropObject(rootObj.name))
                {
                    DisableOrDestroyPropObject(rootObj);
                }
            }
        }

        private static bool IsInteriorPropObject(string objName)
        {
            if (string.IsNullOrEmpty(objName)) return false;
            string n = objName.ToLowerInvariant();
            if (n.Contains("hangar") || n.Contains("shadetrigger") || n.Contains("smokedestroy") || n.Contains("scorched"))
            {
                return false;
            }
            return n.Contains("crate") || n.Contains("pallet") || n.Contains("barrel") ||
                   n.Contains("container") || n.Contains("cone") || n.Contains("ammo") ||
                   n.Contains("med") || n.Contains("box") || n.Contains("supply") ||
                   n.Contains("prop") || n.Contains("loot") || n.Contains("rack") || n.Contains("drum");
        }

        private static void DisableOrDestroyPropObject(GameObject go)
        {
            if (go == null) return;
            var cols = go.GetComponentsInChildren<Collider>(true);
            for (int i = 0; i < cols.Length; i++)
            {
                if (cols[i] != null) cols[i].enabled = false;
            }
            var netObj = go.GetComponent<Unity.Netcode.NetworkObject>();
            if (netObj != null && netObj.IsSpawned)
            {
                if (Unity.Netcode.NetworkManager.Singleton != null && Unity.Netcode.NetworkManager.Singleton.IsServer)
                {
                    netObj.Despawn(true);
                }
                return;
            }
            go.SetActive(false);
        }

        private static void CollectHangarRenderers(ShadeZoneBuilding building, List<Renderer> allOut, List<Renderer> roofOut)
        {
            var raw = building.GetComponentsInChildren<Renderer>(false);
            for (int i = 0; i < raw.Length; i++)
            {
                Renderer r = raw[i];
                if (r == null || r is ParticleSystemRenderer) continue;
                allOut.Add(r);
                string n = r.name.ToLowerInvariant();
                if (n.Contains("roof") || n.Contains("canopy"))
                {
                    roofOut.Add(r);
                }
            }
        }

        private static void ApplyDestructionShaderMaterials(List<Renderer> renderers)
        {
            Shader destShader = s_destructionTemplateMat != null
                ? s_destructionTemplateMat.shader
                : Shader.Find("Scorched/Environment/PveHangarDestruction");
            if (destShader == null) return;

            for (int i = 0; i < renderers.Count; i++)
            {
                Renderer r = renderers[i];
                if (r == null) continue;
                Material[] mats = r.materials;
                for (int m = 0; m < mats.Length; m++)
                {
                    if (mats[m] == null) continue;
                    Texture tex = mats[m].HasProperty(BaseMapId)
                        ? mats[m].GetTexture(BaseMapId)
                        : (mats[m].HasProperty(MainTexId) ? mats[m].GetTexture(MainTexId) : null);
                    Color baseCol = mats[m].HasProperty(BaseColorId)
                        ? mats[m].GetColor(BaseColorId)
                        : (mats[m].HasProperty(ColorId) ? mats[m].GetColor(ColorId) : new Color(0.45f, 0.47f, 0.50f, 1f));

                    mats[m].shader = destShader;
                    if (tex != null && mats[m].HasProperty(BaseMapId)) mats[m].SetTexture(BaseMapId, tex);
                    if (mats[m].HasProperty(BaseColorId)) mats[m].SetColor(BaseColorId, baseCol);
                    mats[m].SetFloat(BuckleAmplitudeId, 0.42f);
                }
                r.materials = mats;
            }
        }

        private static List<Transform> CollectStructuralTargets(Transform root)
        {
            var list = new List<Transform>(16);
            for (int i = 0; i < root.childCount; i++)
            {
                Transform child = root.GetChild(i);
                if (child == null) continue;
                string lower = child.name.ToLowerInvariant();
                if (lower.Contains("trigger") || lower.Contains("vfx") || lower.Contains("smoke")) continue;
                if (child.GetComponentInChildren<Renderer>() != null)
                {
                    list.Add(child);
                }
            }
            if (list.Count == 0) list.Add(root);
            return list;
        }

        private static void PlayDestructionAudio(Vector3 pos)
        {
            var mgr = Scorched.Audio.ScorchedAudioManager.Instance;
            if (mgr == null) return;
            AudioClip clip = mgr.GetClip("sfx_shelter_collapse") ?? mgr.GetClip("sfx_explosion");
            if (clip != null)
            {
                AudioSource.PlayClipAtPoint(clip, pos, 1.0f);
            }
        }

        private static void SpawnCollapseDustAndSparks(Bounds b)
        {
            var vfxGo = new GameObject("PveHangarCollapseVFX");
            vfxGo.transform.position = b.center;
            var ps = vfxGo.AddComponent<ParticleSystem>();
            ps.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);

            var main = ps.main;
            main.playOnAwake = false;
            main.duration = 2.6f;
            main.loop = false;
            main.startLifetime = new ParticleSystem.MinMaxCurve(1.4f, 2.8f);
            main.startSpeed = new ParticleSystem.MinMaxCurve(3.5f, 9.0f);
            main.startSize = new ParticleSystem.MinMaxCurve(1.2f, 3.4f);
            main.startColor = new ParticleSystem.MinMaxGradient(
                new Color(0.24f, 0.22f, 0.20f, 0.85f),
                new Color(0.95f, 0.45f, 0.12f, 0.65f));
            main.simulationSpace = ParticleSystemSimulationSpace.World;
            main.maxParticles = 96;

            var em = ps.emission;
            em.rateOverTime = 0f;
            em.SetBursts(new[] { new ParticleSystem.Burst(0f, 65), new ParticleSystem.Burst(0.35f, 40) });

            var sh = ps.shape;
            sh.shapeType = ParticleSystemShapeType.Box;
            sh.scale = new Vector3(b.size.x * 0.7f, Mathf.Max(2f, b.size.y * 0.45f), b.size.z * 0.7f);

            var rend = vfxGo.GetComponent<ParticleSystemRenderer>();
            if (rend != null)
            {
                Material smokeMat = Resources.Load<Material>("VFX/M_SupplyDropSmoke");
                if (smokeMat != null) rend.sharedMaterial = smokeMat;
            }

            ps.Play();
            Destroy(vfxGo, 5.5f);
        }

        private static void EnsureSharedAssets()
        {
            if (s_destructionTemplateMat == null)
            {
                s_destructionTemplateMat = Resources.Load<Material>("VFX/M_PveHangarDestruction");
#if UNITY_EDITOR
                if (s_destructionTemplateMat == null)
                {
                    s_destructionTemplateMat = UnityEditor.AssetDatabase.LoadAssetAtPath<Material>("Assets/Materials/M_PveHangarDestruction.mat");
                }
#endif
            }

            if (s_shardMesh == null)
            {
                var tmp = GameObject.CreatePrimitive(PrimitiveType.Cube);
                s_shardMesh = tmp.GetComponent<MeshFilter>().sharedMesh;
                DestroyImmediate(tmp);
            }

            if (s_debrisMat == null)
            {
                Shader sh = s_destructionTemplateMat != null
                    ? s_destructionTemplateMat.shader
                    : Shader.Find("Scorched/Environment/PveHangarDestruction");
                if (sh == null) sh = Shader.Find("Universal Render Pipeline/Lit");
                if (sh != null)
                {
                    s_debrisMat = new Material(sh) { enableInstancing = true };
                    s_debrisMat.SetColor(BaseColorId, new Color(0.24f, 0.22f, 0.21f, 1f));
                    s_debrisMat.SetFloat(FractureProgressId, 0.75f);
                }
            }
        }
    }
}
