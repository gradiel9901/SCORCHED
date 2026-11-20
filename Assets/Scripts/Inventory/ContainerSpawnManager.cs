using System.Collections.Generic;
using Unity.Netcode;
using UnityEngine;
using Scorched.Survival;

namespace Scorched.Inventory
{
    /// <summary>
    /// Server-authoritative manager that periodically drops a `Drop Supply Box` from the sky
    /// every 120 seconds onto clear desert terrain and broadcasts an alert banner across clients.
    /// </summary>
    [DisallowMultipleComponent]
    public class ContainerSpawnManager : NetworkBehaviour
    {
        public static ContainerSpawnManager Instance { get; private set; }

        public const int MaxActiveSupplyDrops = 5;

        [Header("Supply Drop Settings")]
        [SerializeField] private GameObject _dropSupplyBoxPrefab;
        [SerializeField] private float _supplyDropIntervalSeconds = 120.0f;
        [SerializeField] private float _initialDropDelaySeconds = 45.0f;
        [SerializeField] private float _dropHeightAboveTerrain = 70.0f;
        [SerializeField] private float _descentSpeed = 8.0f;
        [SerializeField] private Vector2 _dropBoundsMinXZ = new Vector2(-36f, -50f);
        [SerializeField] private Vector2 _dropBoundsMaxXZ = new Vector2(38f, 50f);

        private readonly List<LootContainerInteractable> _activeSupplyDrops = new List<LootContainerInteractable>(8);

        private static readonly Vector2[] PrimeTownDropZones = new Vector2[]
        {
            new Vector2(1.8f, -2.0f),    // Central Crossroads
            new Vector2(2.2f, 24.0f),    // North Boulevard
            new Vector2(2.2f, 42.0f),    // North Gate
            new Vector2(1.8f, -24.0f),   // South Boulevard Mid
            new Vector2(1.8f, -44.0f),   // South Boulevard Gate
            new Vector2(-12.0f, -2.0f),  // West Cross Street
            new Vector2(-22.0f, -8.0f),  // West Courtyard
            new Vector2(14.0f, -2.0f),   // East Cross Street
            new Vector2(26.0f, 6.0f),    // East Factory Lane
            new Vector2(-20.0f, -48.0f), // South-West Approach
            new Vector2(25.0f, -42.0f),  // South-East Staging Area
            new Vector2(-12.0f, 28.0f)   // North-West Lane
        };

        public float SupplyDropIntervalSeconds => _supplyDropIntervalSeconds;
        public float TimeUntilNextSupplyDrop { get; private set; }

        private void Awake()
        {
            if (Instance != null && Instance != this)
            {
                Destroy(gameObject);
                return;
            }
            Instance = this;
            TimeUntilNextSupplyDrop = _initialDropDelaySeconds;
        }

        public override void OnDestroy()
        {
            if (Instance == this) Instance = null;
            base.OnDestroy();
        }

        public override void OnNetworkSpawn()
        {
            base.OnNetworkSpawn();
            TimeUntilNextSupplyDrop = _initialDropDelaySeconds;
            if (IsServer)
            {
                AssignContainerDistricts();
            }
        }

        private void Start()
        {
            if (!IsSpawned || IsServer)
            {
                AssignContainerDistricts();
            }
        }

        public void ResetSupplyDropTimerAuthoritative()
        {
            TimeUntilNextSupplyDrop = _initialDropDelaySeconds;
        }

        private void Update()
        {
            // Strict authoritative gate: never tick in Main Menu, Waiting Room / Loading, on clients, or while unspawned
            if (NetworkManager.Singleton == null || !NetworkManager.Singleton.IsListening) return;
            if (!IsSpawned || !IsServer || !NetworkManager.Singleton.IsServer) return;
            if (Scorched.UI.MainMenuUIManager.IsMainMenuOpen) return;
            if (Scorched.Combat.NetworkMatchManager.Instance != null && Scorched.Combat.NetworkMatchManager.Instance.IsPreMatchFrozen) return;
            if (Scorched.Survival.ScorchedMatchModifierManager.IsRevealFreezeActive) return;

            // THE CHARIOT modifier: Supply drops arrive only in late game after the 2nd event
            if (Scorched.Survival.ScorchedMatchModifierManager.IsModifierActive(Scorched.Survival.MatchModifierId.TheChariot))
            {
                int completedEvents = HeatwaveHazardManager.Instance != null
                    ? HeatwaveHazardManager.Instance.CompletedHazardWaveCount
                    : 0;
                if (completedEvents < 2)
                {
                    TimeUntilNextSupplyDrop = Mathf.Max(TimeUntilNextSupplyDrop, 15f);
                    return;
                }
            }

            float dt = Mathf.Min(Time.deltaTime, 0.25f);
            TimeUntilNextSupplyDrop -= dt;
            if (TimeUntilNextSupplyDrop <= 0f)
            {
                // Reset timer BEFORE attempting spawn so no frame burst or exception loop can ever trigger floods
                TimeUntilNextSupplyDrop = Mathf.Max(30f, _supplyDropIntervalSeconds);
                if (GetActiveSupplyDropCount() < MaxActiveSupplyDrops)
                {
                    SpawnSupplyDropAuthoritative();
                }
            }
        }

        public int GetActiveSupplyDropCount()
        {
            for (int i = _activeSupplyDrops.Count - 1; i >= 0; i--)
            {
                if (_activeSupplyDrops[i] == null)
                {
                    _activeSupplyDrops.RemoveAt(i);
                }
            }
            return _activeSupplyDrops.Count;
        }

        public LootContainerInteractable SpawnSupplyDropAuthoritative(Vector2? explicitXZ = null)
        {
            if (IsSpawned && !IsServer) return null;

            if (GetActiveSupplyDropCount() >= MaxActiveSupplyDrops)
            {
                Debug.Log($"[ContainerSpawnManager] Supply drop skipped: active cap ({MaxActiveSupplyDrops}) reached.");
                return null;
            }

            Vector3 landingGround = explicitXZ.HasValue
                ? SampleDropGround(explicitXZ.Value.x, explicitXZ.Value.y)
                : FindClearTerrainDropPoint();

            GameObject prefab = _dropSupplyBoxPrefab;
            if (prefab == null)
            {
#if UNITY_EDITOR
                prefab = UnityEditor.AssetDatabase.LoadAssetAtPath<GameObject>("Assets/Prefabs/Container/Drop Supply Box.prefab");
#endif
            }

            GameObject boxGo;
            if (prefab != null)
            {
                boxGo = Instantiate(prefab, landingGround + Vector3.up * _dropHeightAboveTerrain, Quaternion.Euler(0f, UnityEngine.Random.Range(0f, 360f), 0f));
            }
            else
            {
                boxGo = GameObject.CreatePrimitive(PrimitiveType.Cube);
                boxGo.name = "Drop Supply Box";
                boxGo.transform.position = landingGround + Vector3.up * _dropHeightAboveTerrain;
                boxGo.transform.localScale = Vector3.one * 1.4f;
                boxGo.AddComponent<LootContainerInteractable>();
            }

            var container = boxGo.GetComponent<LootContainerInteractable>() ?? boxGo.AddComponent<LootContainerInteractable>();
            container.BeginSkyDropAuthoritative(landingGround.y, _dropHeightAboveTerrain, _descentSpeed);
            _activeSupplyDrops.Add(container);

            var netObj = boxGo.GetComponent<NetworkObject>();
            if (netObj != null && NetworkManager.Singleton != null && NetworkManager.Singleton.IsServer && !netObj.IsSpawned)
            {
                netObj.Spawn(true);
            }

            AnnounceSupplyDropBanner();
            return container;
        }

        private void AnnounceSupplyDropBanner()
        {
            const string msg = "SUPPLY DROP INBOUND";
            if (IsSpawned && IsServer)
            {
                AnnounceSupplyDropClientRpc(msg);
            }
            else
            {
                Scorched.UI.ScorchedHUDController.Instance?.ShowAlertBanner(msg, 4.5f);
            }
        }

        [Rpc(SendTo.Everyone)]
        private void AnnounceSupplyDropClientRpc(string message)
        {
            Scorched.UI.ScorchedHUDController.Instance?.ShowAlertBanner(message, 4.5f);
        }

        private Vector3 FindClearTerrainDropPoint()
        {
            // First 18 attempts: Try one of the verified prime town drop zones with small jitter
            for (int attempt = 0; attempt < 18; attempt++)
            {
                Vector2 baseLZ = PrimeTownDropZones[UnityEngine.Random.Range(0, PrimeTownDropZones.Length)];
                float x = baseLZ.x + UnityEngine.Random.Range(-2.0f, 2.0f);
                float z = baseLZ.y + UnityEngine.Random.Range(-2.0f, 2.0f);
                x = Mathf.Clamp(x, _dropBoundsMinXZ.x, _dropBoundsMaxXZ.x);
                z = Mathf.Clamp(z, _dropBoundsMinXZ.y, _dropBoundsMaxXZ.y);

                // Overhead clearance check: raycast straight down from sky
                if (Physics.Raycast(new Vector3(x, 90f, z), Vector3.down, out RaycastHit skyHit, 120f, ~0, QueryTriggerInteraction.Ignore))
                {
                    bool isGround = skyHit.collider is TerrainCollider ||
                                    skyHit.collider.name.IndexOf("Terrain", System.StringComparison.OrdinalIgnoreCase) >= 0 ||
                                    skyHit.collider.name.IndexOf("Ground", System.StringComparison.OrdinalIgnoreCase) >= 0;
                    if (!isGround) continue; // Roof or building overhang overhead
                }

                Vector3 ground = SampleDropGround(x, z);
                if (ground.y < 0f || ground.y > 14f) continue;
                if (!IsClearOfShadeAndWalls(ground)) continue;

                return ground;
            }

            // Next 18 attempts: Random sample across town street bounds
            for (int attempt = 0; attempt < 18; attempt++)
            {
                float x = UnityEngine.Random.Range(_dropBoundsMinXZ.x, _dropBoundsMaxXZ.x);
                float z = UnityEngine.Random.Range(_dropBoundsMinXZ.y, _dropBoundsMaxXZ.y);

                if (Physics.Raycast(new Vector3(x, 90f, z), Vector3.down, out RaycastHit skyHit, 120f, ~0, QueryTriggerInteraction.Ignore))
                {
                    bool isGround = skyHit.collider is TerrainCollider ||
                                    skyHit.collider.name.IndexOf("Terrain", System.StringComparison.OrdinalIgnoreCase) >= 0 ||
                                    skyHit.collider.name.IndexOf("Ground", System.StringComparison.OrdinalIgnoreCase) >= 0;
                    if (!isGround) continue;
                }

                Vector3 ground = SampleDropGround(x, z);
                if (ground.y < 0f || ground.y > 14f) continue;
                if (!IsClearOfShadeAndWalls(ground)) continue;

                return ground;
            }

            return SampleDropGround(1.8f, -2.0f);
        }

        private static bool IsClearOfShadeAndWalls(Vector3 ground)
        {
            var shades = ShadeZoneBuilding.AllShades;
            for (int s = 0; s < shades.Count; s++)
            {
                if (shades[s] != null && shades[s].ContainsWorldPoint(ground + Vector3.up * 0.5f))
                {
                    return false;
                }
            }

            // Check if there are wall or building obstacles around the landing zone, ignoring terrain
            var colliders = Physics.OverlapSphere(ground + Vector3.up * 1.5f, 1.2f, ~0, QueryTriggerInteraction.Ignore);
            for (int i = 0; i < colliders.Length; i++)
            {
                var col = colliders[i];
                if (col == null) continue;
                if (col is TerrainCollider) continue;
                string cname = col.gameObject.name;
                if (cname.IndexOf("Terrain", System.StringComparison.OrdinalIgnoreCase) >= 0 ||
                    cname.IndexOf("Ground", System.StringComparison.OrdinalIgnoreCase) >= 0) continue;

                return false;
            }

            return true;
        }

        private static Vector3 SampleDropGround(float x, float z)
        {
            float y = 0f;
            if (Physics.Raycast(new Vector3(x, 90f, z), Vector3.down, out RaycastHit hit, 120f, ~0, QueryTriggerInteraction.Ignore))
            {
                bool isGround = hit.collider is TerrainCollider ||
                                hit.collider.name.IndexOf("Terrain", System.StringComparison.OrdinalIgnoreCase) >= 0 ||
                                hit.collider.name.IndexOf("Ground", System.StringComparison.OrdinalIgnoreCase) >= 0;
                if (isGround)
                {
                    y = hit.point.y;
                }
                else if (Terrain.activeTerrain != null)
                {
                    y = Terrain.activeTerrain.SampleHeight(new Vector3(x, 0f, z)) + Terrain.activeTerrain.transform.position.y;
                }
                else
                {
                    y = hit.point.y;
                }
            }
            else if (Terrain.activeTerrain != null)
            {
                y = Terrain.activeTerrain.SampleHeight(new Vector3(x, 0f, z)) + Terrain.activeTerrain.transform.position.y;
            }
            return new Vector3(x, y, z);
        }

        /// <summary>
        /// Phase-locked item tier progression to eliminate early-game RNG disparity.
        /// Early Game (0:00 - 2:00): 100% Poor
        /// Mid Game (2:00 - 4:30): 50% Poor / 50% Good
        /// Late Game (4:30+): 10% Poor / 40% Good / 50% Great
        /// </summary>
        public static ItemGrade RollPhaseLockedGrade(float matchElapsedSeconds)
        {
            if (matchElapsedSeconds < 120f)
            {
                return ItemGrade.Poor;
            }
            if (matchElapsedSeconds < 270f)
            {
                return (UnityEngine.Random.value < 0.50f) ? ItemGrade.Good : ItemGrade.Poor;
            }

            float r = UnityEngine.Random.value;
            if (r < 0.10f) return ItemGrade.Poor;
            if (r < 0.50f) return ItemGrade.Good;
            // THE HERMIT modifier: Tier III (Great) loots are disabled
            if (Scorched.Survival.ScorchedMatchModifierManager.IsModifierActive(Scorched.Survival.MatchModifierId.TheHermit))
            {
                return ItemGrade.Good;
            }
            return ItemGrade.Great;
        }

        public static ItemGrade RollCurrentPhaseGrade()
        {
            float elapsed = HeatwaveHazardManager.Instance != null
                ? HeatwaveHazardManager.Instance.MatchElapsedSeconds
                : 0f;
            return RollPhaseLockedGrade(elapsed);
        }

        private static readonly (LootDistrictType district, string[] names)[] DistrictSearchTable = new[]
        {
            (LootDistrictType.Administrative, new[] { "_Administrative_District", "Weaponry hangar" }),
            (LootDistrictType.WaterManufacturing, new[] { "Water_Manufacturing_District", "_Manufacturing_District_TL", "Water Hangar" }),
            (LootDistrictType.FoodManufacturing, new[] { "Food_Manufacturing_District", "_Manufacturing_District_BL", "Food Hangar" }),
            (LootDistrictType.Storage, new[] { "_Storage_District", "Medicine Hangar" })
        };

        /// <summary>
        /// Automatically assigns every LootContainerInteractable in the scene to its corresponding
        /// LootDistrictType via hierarchy parentage first, then nearest building Renderer.bounds distance.
        /// </summary>
        public static int AssignContainerDistricts()
        {
            var districtRoots = new List<(LootDistrictType district, Transform root, List<Bounds> buildingBounds)>(4);
            for (int i = 0; i < DistrictSearchTable.Length; i++)
            {
                var entry = DistrictSearchTable[i];
                GameObject go = null;
                for (int n = 0; n < entry.names.Length; n++)
                {
                    go = GameObject.Find(entry.names[n]);
                    if (go != null) break;
                }

                if (go == null) continue;

                var boundsList = new List<Bounds>();
                var renderers = go.GetComponentsInChildren<Renderer>(true);
                for (int r = 0; r < renderers.Length; r++)
                {
                    if (renderers[r] == null || renderers[r] is ParticleSystemRenderer) continue;
                    boundsList.Add(renderers[r].bounds);
                }

                districtRoots.Add((entry.district, go.transform, boundsList));
            }

            var containers = LootContainerInteractable.ActiveContainers;
            int assignedCount = 0;

            for (int i = 0; i < containers.Count; i++)
            {
                var c = containers[i];
                if (c == null) continue;

                if (c.ContainerType == LootContainerType.DropSupplyBox)
                {
                    c.SetDistrictType(LootDistrictType.SupplyDrop);
                    assignedCount++;
                    continue;
                }

                if (c.ContainerType == LootContainerType.DeathBag) continue;

                bool matchedByHierarchy = false;
                for (int d = 0; d < districtRoots.Count; d++)
                {
                    if (c.transform.IsChildOf(districtRoots[d].root))
                    {
                        c.SetDistrictType(districtRoots[d].district);
                        matchedByHierarchy = true;
                        assignedCount++;
                        break;
                    }
                }

                if (matchedByHierarchy) continue;

                // Spatial fallback: nearest Renderer.bounds across the 4 districts
                Vector3 pos = c.transform.position;
                float bestSqrDist = float.MaxValue;
                LootDistrictType bestDistrict = LootDistrictType.Storage;
                bool foundAny = false;

                for (int d = 0; d < districtRoots.Count; d++)
                {
                    var bList = districtRoots[d].buildingBounds;
                    if (bList.Count > 0)
                    {
                        for (int b = 0; b < bList.Count; b++)
                        {
                            float sqr = bList[b].SqrDistance(pos);
                            if (sqr < bestSqrDist)
                            {
                                bestSqrDist = sqr;
                                bestDistrict = districtRoots[d].district;
                                foundAny = true;
                            }
                        }
                    }
                    else
                    {
                        float sqr = (districtRoots[d].root.position - pos).sqrMagnitude;
                        if (sqr < bestSqrDist)
                        {
                            bestSqrDist = sqr;
                            bestDistrict = districtRoots[d].district;
                            foundAny = true;
                        }
                    }
                }

                if (foundAny)
                {
                    c.SetDistrictType(bestDistrict);
                    assignedCount++;
                }
            }

            return assignedCount;
        }
    }
}
