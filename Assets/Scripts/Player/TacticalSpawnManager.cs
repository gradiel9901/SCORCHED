using System;
using System.Collections.Generic;
using UnityEngine;
using Scorched.Combat;

namespace Scorched.Player
{
    /// <summary>
    /// Tactical spawn point definition with position and view rotation.
    /// </summary>
    [Serializable]
    public struct SpawnPointData
    {
        public Vector3 Position;
        public float YawAngle;

        public SpawnPointData(Vector3 pos, float yaw)
        {
            Position = pos;
            YawAngle = yaw;
        }

        public Quaternion Rotation => Quaternion.Euler(0f, YawAngle, 0f);
    }

    /// <summary>
    /// Tactical multiplayer spawn management system for "Scorched".
    /// Distributes players across distinct, balanced spawn points to eliminate overlapping spawns.
    /// Supports both Free For All (perimeter/randomized distribution) and Team Match
    /// (Alpha Base West vs Bravo Base East).
    /// </summary>
    [DisallowMultipleComponent]
    public class TacticalSpawnManager : MonoBehaviour
    {
        public static TacticalSpawnManager Instance { get; private set; }

        #region Factory Map Outdoor Concrete Courtyard Spawn Points
        // Team Alpha Bases (West side of outdoor concrete courtyard)
        private static readonly SpawnPointData[] TeamAlphaSpawns = new SpawnPointData[]
        {
            new SpawnPointData(new Vector3(-13.0f, 1.2f, 1.5f), 90f),  // West Rail - Facing East
            new SpawnPointData(new Vector3(-9.0f, 1.2f, -1.0f), 70f),  // West South - Facing East-North
            new SpawnPointData(new Vector3(-9.0f, 1.2f, 4.0f), 110f),  // West North - Facing East-South
            new SpawnPointData(new Vector3(-5.0f, 1.2f, 1.5f), 90f)   // Mid West - Facing East
        };

        // Team Bravo Bases (East side of outdoor concrete courtyard)
        private static readonly SpawnPointData[] TeamBravoSpawns = new SpawnPointData[]
        {
            new SpawnPointData(new Vector3(4.0f, 1.2f, 1.5f), 270f),   // Mid East - Facing West
            new SpawnPointData(new Vector3(8.0f, 1.2f, -1.5f), 290f),  // East South - Facing West-North
            new SpawnPointData(new Vector3(8.0f, 1.2f, 4.0f), 250f),   // East North - Facing West-South
            new SpawnPointData(new Vector3(12.0f, 1.2f, 1.0f), 270f)   // East Rail - Facing West
        };

        // PVE Map Hangar Interior Spawns (players always spawn inside an intact hangar, clear of crates/walls)
        private static readonly SpawnPointData[] PveMapSpawns = new SpawnPointData[]
        {
            new SpawnPointData(new Vector3(-158.85f, -12.93f, 19.72f), 0f),   // Weaponry Hangar 1
            new SpawnPointData(new Vector3(-223.15f, -12.93f, 19.70f), 0f),   // Weaponry Hangar 2
            new SpawnPointData(new Vector3(-104.10f, -12.93f, -80.72f), 0f),  // Medicine Hangar 3
            new SpawnPointData(new Vector3(-158.85f, -12.93f, -83.02f), 0f),  // Medicine Hangar 4
            new SpawnPointData(new Vector3(-224.20f, -12.93f, -83.02f), 0f),  // Medicine Hangar 5
            new SpawnPointData(new Vector3(182.90f, -12.93f, -73.42f), 180f), // Food Hangar 9
            new SpawnPointData(new Vector3(108.30f, -12.93f, -73.42f), 180f), // Food Hangar 10
            new SpawnPointData(new Vector3(23.60f, -12.93f, -73.42f), 180f),  // Food Hangar 11
            new SpawnPointData(new Vector3(-104.10f, -12.93f, -169.92f), 0f), // Water Hangar 6
            new SpawnPointData(new Vector3(-158.85f, -12.93f, -172.22f), 0f), // Water Hangar 7
            new SpawnPointData(new Vector3(-224.20f, -12.93f, -172.22f), 0f)  // Water Hangar 8
        };

        private static bool IsPveSceneActive()
        {
            if (string.Equals(
                UnityEngine.SceneManagement.SceneManager.GetActiveScene().name,
                Scorched.Networking.ScorchedMatchSettings.PveCombatSceneName,
                StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
            if (NetworkMatchManager.Instance != null && NetworkMatchManager.Instance.IsPvEMode)
            {
                return true;
            }
            if (Scorched.Networking.ScorchedMatchSettings.Instance != null &&
                Scorched.Networking.ScorchedMatchSettings.Instance.SelectedGameMode == GameMode.PvE)
            {
                return true;
            }
            return false;
        }

        // All 8 Outdoor Concrete Spawns for Free For All (distributed across outdoor courtyard)
        private static readonly SpawnPointData[] AllFfaSpawns = new SpawnPointData[]
        {
            new SpawnPointData(new Vector3(-13.0f, 1.2f, 1.5f), 90f),
            new SpawnPointData(new Vector3(-9.0f, 1.2f, -1.0f), 70f),
            new SpawnPointData(new Vector3(-9.0f, 1.2f, 4.0f), 110f),
            new SpawnPointData(new Vector3(-5.0f, 1.2f, 1.5f), 90f),
            new SpawnPointData(new Vector3(4.0f, 1.2f, 1.5f), 270f),
            new SpawnPointData(new Vector3(8.0f, 1.2f, -1.5f), 290f),
            new SpawnPointData(new Vector3(8.0f, 1.2f, 4.0f), 250f),
            new SpawnPointData(new Vector3(12.0f, 1.2f, 1.0f), 270f)
        };
        #endregion

        private readonly Dictionary<ulong, int> _assignedSpawnIndices = new Dictionary<ulong, int>();
        private readonly HashSet<int> _occupiedSpawnIndices = new HashSet<int>();

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
        private static void AutoInitialize()
        {
            if (Instance == null && FindAnyObjectByType<TacticalSpawnManager>() == null)
            {
                var go = new GameObject("TacticalSpawnManager");
                go.AddComponent<TacticalSpawnManager>();
            }
        }

        private void Awake()
        {
            if (Instance != null && Instance != this)
            {
                Destroy(gameObject);
                return;
            }
            Instance = this;
            DontDestroyOnLoad(gameObject);
        }

        private void OnDestroy()
        {
            if (Instance == this)
            {
                Instance = null;
            }
        }

        /// <summary>
        /// Clears all spawn reservations when a match resets or server stops.
        /// </summary>
        public void ResetSpawns()
        {
            _assignedSpawnIndices.Clear();
            _occupiedSpawnIndices.Clear();
            Debug.Log("[TacticalSpawnManager] Reset all tactical spawn reservations.");
        }

        /// <summary>
        /// Releases a spawn point when a player disconnects.
        /// </summary>
        public void ReleaseSpawn(ulong clientId)
        {
            if (_assignedSpawnIndices.TryGetValue(clientId, out int spawnIdx))
            {
                _occupiedSpawnIndices.Remove(spawnIdx);
                _assignedSpawnIndices.Remove(clientId);
                Debug.Log($"[TacticalSpawnManager] Released spawn point index {spawnIdx} for Client {clientId}.");
            }
        }

        /// <summary>
        /// Retrieves the previously assigned spawn position and rotation for a client, if known.
        /// </summary>
        public bool TryGetAssignedSpawn(ulong clientId, out Vector3 position, out Quaternion rotation)
        {
            if (_assignedSpawnIndices.TryGetValue(clientId, out int idx))
            {
                SpawnPointData[] roster = IsPveSceneActive() ? PveMapSpawns : AllFfaSpawns;
                SpawnPointData data = idx >= 0 && idx < roster.Length ? roster[idx] : roster[0];

                position = SnapToFloor(data.Position);
                rotation = data.Rotation;
                return true;
            }

            position = Vector3.zero;
            rotation = Quaternion.identity;
            return false;
        }

        /// <summary>
        /// Assigns and retrieves a distinct, randomized tactical spawn point for the given player.
        /// </summary>
        public void GetSpawn(ulong clientId, int team, GameMode mode, out Vector3 position, out Quaternion rotation)
        {
            SpawnPointData selectedData;

            if (mode == GameMode.TeamMatch && !IsPveSceneActive())
            {
                // Select from respective team roster
                var teamSpawns = (team == 0) ? TeamAlphaSpawns : TeamBravoSpawns;
                int teamOffset = (team == 0) ? 0 : 4;

                // Pick first unoccupied spawn in this team's base, or modulo index
                int chosenLocalIdx = 0;
                bool foundEmpty = false;
                for (int i = 0; i < teamSpawns.Length; i++)
                {
                    if (!_occupiedSpawnIndices.Contains(teamOffset + i))
                    {
                        chosenLocalIdx = i;
                        foundEmpty = true;
                        break;
                    }
                }

                if (!foundEmpty)
                {
                    chosenLocalIdx = (int)(clientId % (ulong)teamSpawns.Length);
                }

                int globalIdx = teamOffset + chosenLocalIdx;
                _occupiedSpawnIndices.Add(globalIdx);
                _assignedSpawnIndices[clientId] = globalIdx;

                selectedData = teamSpawns[chosenLocalIdx];
                Debug.Log($"[TacticalSpawnManager] Client {clientId} assigned Team {(team == 0 ? "Alpha" : "Bravo")} spawn index {globalIdx} at {selectedData.Position}.");
            }
            else
            {
                SpawnPointData[] spawnPool = IsPveSceneActive() ? PveMapSpawns : AllFfaSpawns;
                int chosenIdx;
                if (_assignedSpawnIndices.TryGetValue(clientId, out int existingIdx) &&
                    existingIdx >= 0 && existingIdx < spawnPool.Length)
                {
                    chosenIdx = existingIdx;
                }
                else
                {
                    // Pick unoccupied spawn from pool
                    List<int> availableIndices = new List<int>();
                    for (int i = 0; i < spawnPool.Length; i++)
                    {
                        if (!_occupiedSpawnIndices.Contains(i))
                        {
                            availableIndices.Add(i);
                        }
                    }

                    if (availableIndices.Count > 0)
                    {
                        int r = UnityEngine.Random.Range(0, availableIndices.Count);
                        chosenIdx = availableIndices[r];
                    }
                    else
                    {
                        chosenIdx = (int)(clientId % (ulong)spawnPool.Length);
                    }

                    _occupiedSpawnIndices.Add(chosenIdx);
                    _assignedSpawnIndices[clientId] = chosenIdx;
                }
                selectedData = spawnPool[chosenIdx];
                Debug.Log($"[TacticalSpawnManager] Client {clientId} assigned {(IsPveSceneActive() ? "PVE Map" : "FFA")} spawn index {chosenIdx} at {selectedData.Position}.");
            }

            // Snap position to terrain/floor surface
            position = SnapToFloor(selectedData.Position);
            rotation = selectedData.Rotation;
        }

        /// <summary>
        /// Samples active Unity Terrain heights across the character capsule footprint and raycasts downward
        /// so players always spawn cleanly above sculpted terrain or solid ground surfaces.
        /// </summary>
        public static Vector3 SnapToFloor(Vector3 targetPos)
        {
            const float capsuleSampleRadius = 0.40f;
            const float groundClearance = 0.18f;

            bool isPve = IsPveSceneActive();
            bool hasTerrain = TrySampleMaxTerrainHeight(targetPos.x, targetPos.z, capsuleSampleRadius, out float maxTerrainY);
            float baseReferenceY = isPve
                ? targetPos.y
                : (hasTerrain ? Mathf.Max(targetPos.y, maxTerrainY) : targetPos.y);

            // Start 3m above interior floor height so we catch hangar floors/runway without ever hitting a hangar roof overhead.
            Vector3 nearRayStart = new Vector3(targetPos.x, baseReferenceY + 3.0f, targetPos.z);
            if (Physics.Raycast(nearRayStart, Vector3.down, out RaycastHit hit, 18.0f, ~0, QueryTriggerInteraction.Ignore))
            {
                float surfaceY = hasTerrain ? Mathf.Max(maxTerrainY, hit.point.y) : hit.point.y;
                return new Vector3(targetPos.x, surfaceY + groundClearance, targetPos.z);
            }

            // Never cast from high sky altitude on PVE Map where spawns are intentionally inside roofed hangars!
            if (!isPve)
            {
                Vector3 highRayStart = new Vector3(targetPos.x, Mathf.Max(baseReferenceY, 0f) + 150.0f, targetPos.z);
                if (Physics.Raycast(highRayStart, Vector3.down, out RaycastHit highHit, 300.0f, ~0, QueryTriggerInteraction.Ignore))
                {
                    float surfaceY = hasTerrain ? Mathf.Max(maxTerrainY, highHit.point.y) : highHit.point.y;
                    return new Vector3(targetPos.x, surfaceY + groundClearance, targetPos.z);
                }
            }

            if (hasTerrain)
            {
                return new Vector3(targetPos.x, maxTerrainY + groundClearance, targetPos.z);
            }

            return targetPos;
        }

        private static bool TrySampleMaxTerrainHeight(float worldX, float worldZ, float footprintRadius, out float maxTerrainY)
        {
            Terrain[] terrains = Terrain.activeTerrains;
            maxTerrainY = float.NegativeInfinity;

            if (terrains == null || terrains.Length == 0)
            {
                Terrain active = Terrain.activeTerrain;
                if (active == null) return false;
                terrains = new[] { active };
            }

            bool found = false;
            Vector2[] offsets =
            {
                Vector2.zero,
                new Vector2(footprintRadius, 0f),
                new Vector2(-footprintRadius, 0f),
                new Vector2(0f, footprintRadius),
                new Vector2(0f, -footprintRadius)
            };

            for (int tIdx = 0; tIdx < terrains.Length; tIdx++)
            {
                Terrain terrain = terrains[tIdx];
                if (terrain == null || !terrain.isActiveAndEnabled || terrain.terrainData == null) continue;

                Vector3 tPos = terrain.transform.position;
                Vector3 tSize = terrain.terrainData.size;
                if (worldX < tPos.x || worldX > tPos.x + tSize.x || worldZ < tPos.z || worldZ > tPos.z + tSize.z)
                {
                    continue;
                }

                for (int o = 0; o < offsets.Length; o++)
                {
                    Vector3 samplePos = new Vector3(worldX + offsets[o].x, 0f, worldZ + offsets[o].y);
                    float y = terrain.SampleHeight(samplePos) + tPos.y;
                    if (!found || y > maxTerrainY)
                    {
                        maxTerrainY = y;
                        found = true;
                    }
                }
            }

            return found;
        }
    }
}
