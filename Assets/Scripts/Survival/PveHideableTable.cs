using System.Collections.Generic;
using UnityEngine;
using UnityEngine.SceneManagement;
using Scorched.Player;

namespace Scorched.Survival
{
    /// <summary>
    /// Tactical hideable table object for PVE (Hold the Line).
    /// Features a hollow underside with crouch-height clearance so survivors can slip underneath
    /// to break zombie line-of-sight, and defines the exact under-table HidePoint and open-floor DragOutPoint
    /// used when a zombie crawls on all fours to drag a noisy player out.
    /// </summary>
    [DisallowMultipleComponent]
    public class PveHideableTable : MonoBehaviour
    {
        public static readonly List<PveHideableTable> AllTables = new List<PveHideableTable>(32);

        [Header("Table Hide & Drag Geometry")]
        [SerializeField] private Vector3 _localHideOffset = new Vector3(0f, 0.05f, 0f);
        [SerializeField] private Vector3 _localDragOutOffset = new Vector3(0f, 0.05f, 2.25f);
        [SerializeField] private float _interactRadius = 2.65f;

        private PlayerHealthController _occupant;

        public PlayerHealthController Occupant => _occupant;
        public bool IsOccupied => _occupant != null && _occupant.IsAlive;
        public float InteractRadius => _interactRadius;

        public Vector3 WorldHidePosition => transform.TransformPoint(_localHideOffset);
        public Vector3 WorldDragOutPosition => transform.TransformPoint(_localDragOutOffset);
        public Vector3 WorldExitForward => transform.forward;

        private void OnEnable()
        {
            if (!AllTables.Contains(this))
            {
                AllTables.Add(this);
            }
        }

        private void OnDisable()
        {
            AllTables.Remove(this);
            if (_occupant != null)
            {
                _occupant = null;
            }
        }

        public bool TryClaimOccupant(PlayerHealthController player)
        {
            if (player == null || !player.IsAlive) return false;
            if (IsOccupied && _occupant != player) return false;
            _occupant = player;
            return true;
        }

        public void ReleaseOccupant(PlayerHealthController player)
        {
            if (_occupant == player)
            {
                _occupant = null;
            }
        }

        public static PveHideableTable FindNearestAvailableTable(Vector3 worldPos, float maxRadius, PlayerHealthController requester = null)
        {
            PveHideableTable best = null;
            float bestSq = maxRadius * maxRadius;
            for (int i = 0; i < AllTables.Count; i++)
            {
                PveHideableTable t = AllTables[i];
                if (t == null || !t.gameObject.activeInHierarchy) continue;
                if (t.IsOccupied && t._occupant != requester) continue;

                Vector3 delta = t.transform.position - worldPos;
                delta.y = 0f;
                float sq = delta.sqrMagnitude;
                if (sq <= bestSq)
                {
                    bestSq = sq;
                    best = t;
                }
            }
            return best;
        }

        public static PveHideableTable FindTableOccupiedBy(PlayerHealthController player)
        {
            if (player == null) return null;
            for (int i = 0; i < AllTables.Count; i++)
            {
                PveHideableTable t = AllTables[i];
                if (t != null && t._occupant == player)
                {
                    return t;
                }
            }
            return null;
        }

        /// <summary>
        /// Builds a clean, realistic tactical steel-and-wood workbench table at runtime (or editor)
        /// with a hollow underside (height 1.06m, width 2.35m, depth 1.35m) so players and all-fours zombies fit underneath.
        /// </summary>
        public static GameObject CreateHideableTableObject(string name, Vector3 position, Quaternion rotation, Transform parent = null)
        {
            GameObject root = new GameObject(name);
            root.transform.SetParent(parent, false);
            root.transform.SetPositionAndRotation(position, rotation);

            Shader litShader = Shader.Find("Universal Render Pipeline/Lit") ?? Shader.Find("Standard");

            Material woodMat = new Material(litShader)
            {
                name = "Mat_HideTable_WoodTop",
                color = new Color(0.32f, 0.23f, 0.16f, 1f)
            };
            woodMat.SetFloat("_Smoothness", 0.24f);
            woodMat.SetFloat("_Metallic", 0.05f);

            Material steelMat = new Material(litShader)
            {
                name = "Mat_HideTable_DarkSteel",
                color = new Color(0.16f, 0.18f, 0.20f, 1f)
            };
            steelMat.SetFloat("_Smoothness", 0.45f);
            steelMat.SetFloat("_Metallic", 0.78f);

            Material clothMat = new Material(litShader)
            {
                name = "Mat_HideTable_TacticalTarp",
                color = new Color(0.22f, 0.25f, 0.20f, 1f)
            };
            clothMat.SetFloat("_Smoothness", 0.12f);

            // Dimensions: 2.35m wide (X), 1.35m deep (Z), 1.08m high (Y) -> 0.98m hollow clearance underneath!
            const float tableW = 2.35f;
            const float tableD = 1.35f;
            const float topY = 1.04f;
            const float topThickness = 0.09f;

            // Tabletop slab (solid collider on top only so underside stays completely open!)
            CreatePart("TableTop_Wood", root.transform, new Vector3(0f, topY, 0f), new Vector3(tableW, topThickness, tableD), woodMat, addCollider: true);

            // Steel edge trim framing the tabletop
            CreatePart("SteelRim_Front", root.transform, new Vector3(0f, topY - 0.02f, tableD * 0.5f + 0.015f), new Vector3(tableW + 0.04f, 0.11f, 0.03f), steelMat, addCollider: false);
            CreatePart("SteelRim_Back", root.transform, new Vector3(0f, topY - 0.02f, -tableD * 0.5f - 0.015f), new Vector3(tableW + 0.04f, 0.11f, 0.03f), steelMat, addCollider: false);
            CreatePart("SteelRim_Left", root.transform, new Vector3(-tableW * 0.5f - 0.015f, topY - 0.02f, 0f), new Vector3(0.03f, 0.11f, tableD), steelMat, addCollider: false);
            CreatePart("SteelRim_Right", root.transform, new Vector3(tableW * 0.5f + 0.015f, topY - 0.02f, 0f), new Vector3(0.03f, 0.11f, tableD), steelMat, addCollider: false);

            // 4 Heavy Steel Corner Legs (positioned at outer corners leaving wide 2.05m x 1.05m hiding cavity)
            float lx = tableW * 0.5f - 0.08f;
            float lz = tableD * 0.5f - 0.08f;
            float legH = topY - topThickness * 0.5f;
            CreatePart("Leg_FL", root.transform, new Vector3(-lx, legH * 0.5f, lz), new Vector3(0.09f, legH, 0.09f), steelMat, addCollider: true);
            CreatePart("Leg_FR", root.transform, new Vector3(lx, legH * 0.5f, lz), new Vector3(0.09f, legH, 0.09f), steelMat, addCollider: true);
            CreatePart("Leg_BL", root.transform, new Vector3(-lx, legH * 0.5f, -lz), new Vector3(0.09f, legH, 0.09f), steelMat, addCollider: true);
            CreatePart("Leg_BR", root.transform, new Vector3(lx, legH * 0.5f, -lz), new Vector3(0.09f, legH, 0.09f), steelMat, addCollider: true);

            // Side & Back Tactical Tarp / Drape Skirt (visual shadow cover on back & sides; front stays open for entry/peek!)
            CreatePart("BackCoverPanel", root.transform, new Vector3(0f, legH * 0.56f, -lz), new Vector3(tableW - 0.18f, legH * 0.82f, 0.025f), clothMat, addCollider: false);
            CreatePart("LeftSideBrace", root.transform, new Vector3(-lx, 0.24f, 0f), new Vector3(0.04f, 0.05f, tableD - 0.18f), steelMat, addCollider: false);
            CreatePart("RightSideBrace", root.transform, new Vector3(lx, 0.24f, 0f), new Vector3(0.04f, 0.05f, tableD - 0.18f), steelMat, addCollider: false);

            var table = root.AddComponent<PveHideableTable>();
            table._localHideOffset = new Vector3(0f, 0.04f, -0.05f);
            table._localDragOutOffset = new Vector3(0f, 0.04f, 2.35f);
            table._interactRadius = 2.65f;
            return root;
        }

        private static void CreatePart(string name, Transform parent, Vector3 localPos, Vector3 localScale, Material mat, bool addCollider)
        {
            GameObject part = GameObject.CreatePrimitive(PrimitiveType.Cube);
            part.name = name;
            part.transform.SetParent(parent, false);
            part.transform.localPosition = localPos;
            part.transform.localScale = localScale;
            var mr = part.GetComponent<MeshRenderer>();
            if (mr != null && mat != null)
            {
                mr.sharedMaterial = mat;
            }
            if (!addCollider)
            {
                var col = part.GetComponent<Collider>();
                if (col != null)
                {
                    if (Application.isPlaying) Destroy(col);
                    else DestroyImmediate(col);
                }
            }
        }

        /// <summary>
        /// Guarantees hideable tables exist inside every PVE hangar at runtime even if not pre-baked in scene.
        /// </summary>
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void RegisterSceneAutoSpawner()
        {
            SceneManager.sceneLoaded -= OnSceneLoadedEnsureTables;
            SceneManager.sceneLoaded += OnSceneLoadedEnsureTables;
            EnsurePveTablesInActiveScene();
        }

        private static void OnSceneLoadedEnsureTables(Scene scene, LoadSceneMode mode)
        {
            EnsurePveTablesInActiveScene();
        }

        public static void EnsurePveTablesInActiveScene()
        {
            string sceneName = SceneManager.GetActiveScene().name;
            bool isPve = HeatwaveHazardManager.IsPveNoFloodMode ||
                         string.Equals(sceneName, Scorched.Networking.ScorchedMatchSettings.PveCombatSceneName, System.StringComparison.OrdinalIgnoreCase);
            if (!isPve) return;

            if (AllTables.Count > 0) return;

            GameObject container = GameObject.Find("_PVE_HideableTables") ?? new GameObject("_PVE_HideableTables");
            GameObject prefab = Resources.Load<GameObject>("Prefabs/PVE/HideableTable");

            // Deterministic hangar interior positions clear of spawns & loot crates (2 hideable tables per major hangar)
            (Vector3 pos, float yaw)[] placements =
            {
                (new Vector3(-153.5f, -12.93f, 22.8f), 180f),
                (new Vector3(-164.2f, -12.93f, 16.4f), 0f),
                (new Vector3(-217.8f, -12.93f, 22.8f), 180f),
                (new Vector3(-228.5f, -12.93f, 16.4f), 0f),
                (new Vector3(-98.8f,  -12.93f, -77.5f), 180f),
                (new Vector3(-109.5f, -12.93f, -83.8f), 0f),
                (new Vector3(-153.5f, -12.93f, -79.8f), 180f),
                (new Vector3(-164.2f, -12.93f, -86.2f), 0f),
                (new Vector3(-218.8f, -12.93f, -79.8f), 180f),
                (new Vector3(-229.5f, -12.93f, -86.2f), 0f),
                (new Vector3(177.5f,  -12.93f, -70.2f), 0f),
                (new Vector3(188.2f,  -12.93f, -76.6f), 180f),
                (new Vector3(103.0f,  -12.93f, -70.2f), 0f),
                (new Vector3(113.6f,  -12.93f, -76.6f), 180f),
                (new Vector3(18.2f,   -12.93f, -70.2f), 0f),
                (new Vector3(29.0f,   -12.93f, -76.6f), 180f),
                (new Vector3(-98.8f,  -12.93f, -166.5f), 180f),
                (new Vector3(-153.5f, -12.93f, -169.0f), 180f),
                (new Vector3(-218.8f, -12.93f, -169.0f), 180f),
            };

            for (int i = 0; i < placements.Length; i++)
            {
                Quaternion rot = Quaternion.Euler(0f, placements[i].yaw, 0f);
                Vector3 p = FindClearTablePosition(placements[i].pos, rot);
                if (prefab != null)
                {
                    GameObject inst = Instantiate(prefab, p, rot, container.transform);
                    inst.name = $"HideableTable_{i + 1:00}";
                }
                else
                {
                    CreateHideableTableObject($"HideableTable_{i + 1:00}", p, rot, container.transform);
                }
            }

            Debug.Log($"[PveHideableTable] Spawned {placements.Length} hideable tactical tables across PVE hangars.");
        }

        /// <summary>
        /// Ensures a hideable table never clips into hangar props (missile pallets, barrels, crates, walls)
        /// and that its front drag-out path is clear of solid obstacles.
        /// </summary>
        public static Vector3 FindClearTablePosition(Vector3 desiredPos, Quaternion rot)
        {
            if (TryValidateTableSpot(desiredPos, rot, out Vector3 snapped))
            {
                return snapped;
            }

            // Spiral outward in 0.85m rings (8 cardinal/diagonal directions) to find the nearest unobstructed hangar floor spot
            float[] radii = { 0.9f, 1.8f, 2.7f, 3.6f, 4.6f, 5.8f };
            for (int r = 0; r < radii.Length; r++)
            {
                float rad = radii[r];
                for (int a = 0; a < 8; a++)
                {
                    float angleRad = a * (Mathf.PI * 0.25f);
                    Vector3 candidate = desiredPos + new Vector3(Mathf.Cos(angleRad) * rad, 0f, Mathf.Sin(angleRad) * rad);
                    if (TryValidateTableSpot(candidate, rot, out Vector3 validPos))
                    {
                        return validPos;
                    }
                }
            }

            // Fallback: floor-snapped original position
            Vector3 fallback = desiredPos;
            if (Physics.Raycast(fallback + Vector3.up * 2.5f, Vector3.down, out RaycastHit fbHit, 8.0f, ~0, QueryTriggerInteraction.Ignore))
            {
                fallback.y = fbHit.point.y;
            }
            return fallback;
        }

        private static bool TryValidateTableSpot(Vector3 candidate, Quaternion rot, out Vector3 snappedPos)
        {
            snappedPos = candidate;
            if (!Physics.Raycast(candidate + Vector3.up * 2.5f, Vector3.down, out RaycastHit floorHit, 8.0f, ~0, QueryTriggerInteraction.Ignore))
            {
                return false;
            }

            snappedPos.y = floorHit.point.y;

            // Check table footprint volume (slightly padded) for any overlapping props/walls/crates (excluding the floor collider itself)
            Collider[] hits = Physics.OverlapBox(
                snappedPos + Vector3.up * 0.60f,
                new Vector3(1.22f, 0.48f, 0.72f),
                rot,
                ~0,
                QueryTriggerInteraction.Ignore);

            for (int i = 0; i < hits.Length; i++)
            {
                Collider c = hits[i];
                if (c == null || c == floorHit.collider) continue;
                string lower = c.name.ToLowerInvariant();
                if (lower.Contains("floor") || lower.Contains("ground") || lower.Contains("terrain")) continue;
                return false;
            }

            // Check front drag-out path (2.35m in front of table) is clear so zombies never drag a player into a wall/prop
            Vector3 dragStart = snappedPos + Vector3.up * 0.65f;
            Vector3 dragEnd = snappedPos + rot * new Vector3(0f, 0.65f, 2.35f);
            if (Physics.Linecast(dragStart, dragEnd, out RaycastHit dragHit, ~0, QueryTriggerInteraction.Ignore))
            {
                if (dragHit.collider != null && dragHit.collider != floorHit.collider)
                {
                    return false;
                }
            }

            return true;
        }
    }
}
