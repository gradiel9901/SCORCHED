#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using UnityEditor;
using UnityEngine;

namespace Scorched.EditorTools.Architecture
{
    public enum BuildingArchitectureClass
    {
        ClassA_InteriorMezzanine,
        ClassB_ExteriorCatwalkOverlook
    }

    [Serializable]
    public struct KeepOutZone
    {
        public Vector2 MinXZ;
        public Vector2 MaxXZ;
        public string Reason;
    }

    [Serializable]
    public struct Rect2D
    {
        public float MinX;
        public float MaxX;
        public float MinZ;
        public float MaxZ;

        public float Width => MaxX - MinX;
        public float Depth => MaxZ - MinZ;
        public float Area => Mathf.Max(0f, Width) * Mathf.Max(0f, Depth);
        public Vector2 Center => new Vector2((MinX + MaxX) * 0.5f, (MinZ + MaxZ) * 0.5f);

        public Rect2D(float minX, float maxX, float minZ, float maxZ)
        {
            MinX = minX;
            MaxX = maxX;
            MinZ = minZ;
            MaxZ = maxZ;
        }
    }

    public class BuildingArchitecturalBlueprint
    {
        public GameObject BuildingRoot;
        public string DistrictName;
        public string BuildingName;
        public BuildingArchitectureClass ArchitectureClass;

        // Raw local oriented bounds from LOD0 geometry
        public Bounds LocalOuterBounds;
        public float GroundFloorY;
        public float CeilingSoffitY;
        public float ClearHeight;
        public bool IsSealedExterior;

        // Measured masonry wall inner boundary (strictly inset >= WallInsetMargin from outer facade)
        public float MeasuredWallThicknessX;
        public float MeasuredWallThicknessZ;
        public Rect2D SafeInteriorRect; // Safe horizontal area strictly clear of outer/inner walls
        public bool HasChamferedCorners;
        public float ChamferCutSize;    // Corner chamfer cut in meters (e.g. Factory_01_01 octagons)

        // Keep-out zones (doorways + interior columns/pipes) in building local XZ
        public List<KeepOutZone> DoorwayKeepOuts = new List<KeepOutZone>();
        public List<KeepOutZone> InteriorObstacleKeepOuts = new List<KeepOutZone>();

        // Planned 2nd-floor deck geometry (in building local space!)
        public float DeckElevationY;        // Top walkable surface Y in building local space
        public float SlabThickness = 0.18f;
        public float JoistDepth = 0.22f;
        public List<Rect2D> DeckPlatforms = new List<Rect2D>(); // Walkable deck rectangles (composited L/U/Catwalk)
        public Rect2D StairwellVoidRect;    // Void/opening or stair footprint
        public Vector3 StairStartLocal;     // Ground landing entry (local X, groundY, local Z)
        public Vector3 StairTopLocal;       // Upper landing arrival (local X, DeckElevationY, local Z)
        public Vector3 StairDirectionLocal; // Horizontal unit vector from start -> top
        public float StairWidth = 1.45f;
        public bool HasMidLanding;
        public Vector3 MidLandingCenterLocal;
        public bool NeedsExteriorWeatherCanopy; // Class B rooftop/exterior overlook needs overhead shelter roof

        public float FootprintCoverageRatio;
        public string Notes;
    }

    /// <summary>
    /// Phase 1: Molecular-level vertex and physics topology analyzer for _Administrative_District
    /// and Food_Manufacturing_District buildings in Local Oriented Space.
    /// </summary>
    public static class ScorchedArchitecturalAnalyzer
    {
        public const float WallInsetMargin = 0.34f; // Strict minimum clearance inside outer brick facade
        public const float MinHeadroom = 2.20f;
        public const float IdealDeckElevation = 2.85f;
        public const float ClassAHeightThreshold = 5.20f;

        private static readonly string[] TargetDistricts =
        {
            "_Administrative_District",
            "Food_Manufacturing_District"
        };

        [MenuItem("Tools/SCORCHED/2nd Floor/Phase 1 - Run Architectural Topology Analysis")]
        public static void RunAnalysisMenu()
        {
            var blueprints = AnalyzeAllDistrictBuildings(out string report);
            string reportPath = Path.GetFullPath("Assets/Meshes/GeneratedArchitecture/ArchitecturalAnalysisReport.txt");
            Directory.CreateDirectory(Path.GetDirectoryName(reportPath));
            File.WriteAllText(reportPath, report);
            AssetDatabase.Refresh();
            Debug.Log($"[ScorchedArchitecturalAnalyzer] Analyzed {blueprints.Count} buildings. Report saved to {reportPath}\n{report}");
        }

        public static List<BuildingArchitecturalBlueprint> AnalyzeAllDistrictBuildings(out string summaryReport)
        {
            var result = new List<BuildingArchitecturalBlueprint>();
            var sb = new StringBuilder();
            sb.AppendLine("=== SCORCHED ARCHITECTURAL TOPOLOGY REPORT (LOCAL ORIENTED SPACE) ===");

            bool prevBackfaces = Physics.queriesHitBackfaces;
            Physics.queriesHitBackfaces = true;

            try
            {
                foreach (var districtName in TargetDistricts)
                {
                    var root = GameObject.Find(districtName);
                    if (root == null)
                    {
                        sb.AppendLine($"WARNING: District root '{districtName}' not found.");
                        continue;
                    }

                    sb.AppendLine($"\n--- DISTRICT: {districtName} ({root.transform.childCount} structures) ---");
                    for (int i = 0; i < root.transform.childCount; i++)
                    {
                        var child = root.transform.GetChild(i).gameObject;
                        if (!child.activeInHierarchy) continue;

                        var bp = AnalyzeBuilding(child, districtName);
                        if (bp == null) continue;
                        result.Add(bp);

                        sb.AppendLine(
                            $"[{bp.BuildingName}] -> {bp.ArchitectureClass} | OuterSize={bp.LocalOuterBounds.size:F2} | " +
                            $"FloorY={bp.GroundFloorY:F2}, CeilY={bp.CeilingSoffitY:F2}, ClearH={bp.ClearHeight:F2}m | " +
                            $"WallThick=(X:{bp.MeasuredWallThicknessX:F2}m, Z:{bp.MeasuredWallThicknessZ:F2}m) | " +
                            $"SafeInterior=({bp.SafeInteriorRect.MinX:F2}..{bp.SafeInteriorRect.MaxX:F2}, {bp.SafeInteriorRect.MinZ:F2}..{bp.SafeInteriorRect.MaxZ:F2}) | " +
                            $"Doors={bp.DoorwayKeepOuts.Count}, Obstacles={bp.InteriorObstacleKeepOuts.Count} | " +
                            $"DeckY={bp.DeckElevationY:F2}m, Platforms={bp.DeckPlatforms.Count}, Coverage={bp.FootprintCoverageRatio * 100f:F0}%, " +
                            $"Stair={bp.StairStartLocal:F2} -> {bp.StairTopLocal:F2} | {bp.Notes}"
                        );
                    }
                }
            }
            finally
            {
                Physics.queriesHitBackfaces = prevBackfaces;
            }

            summaryReport = sb.ToString();
            return result;
        }

        private static bool IsGeneratedSecondFloorNode(Transform t, Transform buildingRoot)
        {
            while (t != null && t != buildingRoot)
            {
                if (t.name.StartsWith("_2ndFloor", StringComparison.OrdinalIgnoreCase)) return true;
                t = t.parent;
            }
            return false;
        }

        private static bool IsAnyGeneratedSecondFloorCollider(Collider col)
        {
            if (col == null) return false;
            Transform t = col.transform;
            while (t != null)
            {
                if (t.name.StartsWith("_2ndFloor", StringComparison.OrdinalIgnoreCase)) return true;
                t = t.parent;
            }
            return false;
        }

        public static BuildingArchitecturalBlueprint AnalyzeBuilding(GameObject buildingRoot, string districtName)
        {
            Transform tr = buildingRoot.transform;
            var mfs = buildingRoot.GetComponentsInChildren<MeshFilter>(true);

            var bp = new BuildingArchitecturalBlueprint
            {
                BuildingRoot = buildingRoot,
                DistrictName = districtName,
                BuildingName = buildingRoot.name
            };

            // 1. Collect LOD0 structural vertices & normals in Building Local Space
            Bounds outerBounds = new Bounds();
            bool hasOuter = false;
            var wallVerts = new List<(Vector3 pos, Vector3 nrm, string part)>(4096);
            var roofVertsY = new List<float>(512);
            var floorVertsY = new List<float>(512);
            float avgFoundationTopY = float.MinValue;
            bool hasFoundation = false;

            for (int m = 0; m < mfs.Length; m++)
            {
                var mf = mfs[m];
                if (mf == null || mf.sharedMesh == null) continue;
                string gName = mf.gameObject.name;
                string lower = gName.ToLowerInvariant();

                // Skip secondary LODs, decals, and already-generated 2nd-floor parts (including children of _2ndFloor_Structure)
                if (lower.Contains("lod1") || lower.Contains("lod2") || lower.Contains("lod3") || lower.Contains("lod4")) continue;
                if (lower.Contains("decal") || IsGeneratedSecondFloorNode(mf.transform, tr)) continue;

                Mesh mesh = mf.sharedMesh;
                if (!mesh.isReadable)
                {
                    // Bounds fallback if non-readable
                    Bounds mb = mesh.bounds;
                    for (int sx = -1; sx <= 1; sx += 2)
                        for (int sy = -1; sy <= 1; sy += 2)
                            for (int sz = -1; sz <= 1; sz += 2)
                            {
                                Vector3 lp = tr.InverseTransformPoint(mf.transform.TransformPoint(mb.center + Vector3.Scale(mb.extents, new Vector3(sx, sy, sz))));
                                if (!hasOuter) { outerBounds = new Bounds(lp, Vector3.zero); hasOuter = true; }
                                else outerBounds.Encapsulate(lp);
                            }
                    continue;
                }

                Vector3[] verts = mesh.vertices;
                Vector3[] norms = mesh.normals;
                bool hasNormals = norms != null && norms.Length == verts.Length;

                bool isRoofPart = lower.Contains("roof") || lower.Contains("ceiling");
                bool isFoundationPart = lower.Contains("foundation");
                bool isWallOrStructPart = lower.Contains("wall") || lower.Contains("column") || lower.Contains("factory");
                bool isLampOrPipe = lower.Contains("lamp") || lower.Contains("pipe") || lower.Contains("background");

                for (int v = 0; v < verts.Length; v++)
                {
                    Vector3 lp = tr.InverseTransformPoint(mf.transform.TransformPoint(verts[v]));
                    Vector3 ln = hasNormals
                        ? tr.InverseTransformDirection(mf.transform.TransformDirection(norms[v])).normalized
                        : Vector3.up;

                    if (!isLampOrPipe)
                    {
                        if (!hasOuter) { outerBounds = new Bounds(lp, Vector3.zero); hasOuter = true; }
                        else outerBounds.Encapsulate(lp);
                    }

                    if (isFoundationPart && ln.y > 0.7f && lp.y < 1.3f)
                    {
                        hasFoundation = true;
                        if (lp.y > avgFoundationTopY) avgFoundationTopY = lp.y;
                    }

                    if (isRoofPart && lp.y > 2.5f)
                    {
                        roofVertsY.Add(lp.y);
                    }

                    if (isWallOrStructPart && Mathf.Abs(ln.y) < 0.35f)
                    {
                        wallVerts.Add((lp, ln, gName));
                    }

                    if (isLampOrPipe && lower.Contains("background") && lp.y < 6.0f && lp.y > 1.5f)
                    {
                        // Interior hanging obstruction bounds recorded separately
                    }
                }
            }

            if (!hasOuter) return null;
            bp.LocalOuterBounds = outerBounds;

            // 2. Raycast interior 5x5 grid to determine exact GroundFloorY & CeilingSoffitY
            float floorSum = 0f; int floorHits = 0;
            float minCeilHitY = float.MaxValue; int ceilHits = 0;
            float probeOriginY = outerBounds.min.y + 1.35f;

            for (int gx = 1; gx <= 5; gx++)
            {
                for (int gz = 1; gz <= 5; gz++)
                {
                    float lx = Mathf.Lerp(outerBounds.min.x + 1.1f, outerBounds.max.x - 1.1f, gx / 6f);
                    float lz = Mathf.Lerp(outerBounds.min.z + 1.1f, outerBounds.max.z - 1.1f, gz / 6f);
                    Vector3 wp = tr.TransformPoint(new Vector3(lx, probeOriginY, lz));

                    var downHits = Physics.RaycastAll(wp, Vector3.down, 5.0f, ~0, QueryTriggerInteraction.Ignore);
                    float bestFloorHitY = float.MinValue;
                    bool foundFloor = false;
                    for (int h = 0; h < downHits.Length; h++)
                    {
                        var fh = downHits[h];
                        if (fh.collider == null || IsAnyGeneratedSecondFloorCollider(fh.collider)) continue;
                        float fy = tr.InverseTransformPoint(fh.point).y;
                        if (!foundFloor || fy > bestFloorHitY) { bestFloorHitY = fy; foundFloor = true; }
                    }
                    if (foundFloor)
                    {
                        floorSum += bestFloorHitY;
                        floorHits++;
                    }

                    var upHits = Physics.RaycastAll(wp, Vector3.up, 14.0f, ~0, QueryTriggerInteraction.Ignore);
                    for (int h = 0; h < upHits.Length; h++)
                    {
                        var ch = upHits[h];
                        if (ch.collider != null && ch.collider.transform.IsChildOf(tr) && !IsGeneratedSecondFloorNode(ch.collider.transform, tr))
                        {
                            float cy = tr.InverseTransformPoint(ch.point).y;
                            if (cy > 2.5f && cy < minCeilHitY) minCeilHitY = cy;
                            ceilHits++;
                        }
                    }
                }
            }

            float measuredFloorY = floorHits > 0 ? floorSum / floorHits : outerBounds.min.y;
            // Clamp stray terrain slope spikes if foundation exists
            if (hasFoundation && avgFoundationTopY > -0.2f && avgFoundationTopY < 1.2f && Mathf.Abs(measuredFloorY - avgFoundationTopY) < 0.7f)
            {
                measuredFloorY = Mathf.Max(measuredFloorY, outerBounds.min.y);
            }
            bp.GroundFloorY = measuredFloorY;

            if (ceilHits > 0 && minCeilHitY < float.MaxValue * 0.5f)
            {
                bp.CeilingSoffitY = minCeilHitY;
            }
            else if (roofVertsY.Count > 0)
            {
                roofVertsY.Sort();
                bp.CeilingSoffitY = roofVertsY[Mathf.Clamp(roofVertsY.Count / 10, 0, roofVertsY.Count - 1)];
            }
            else
            {
                bp.CeilingSoffitY = outerBounds.max.y - 0.35f;
            }

            bp.ClearHeight = Mathf.Max(0f, bp.CeilingSoffitY - bp.GroundFloorY);

            // 3. Extract molecular wall thickness & true inner perimeter coordinates
            // Band: mid-height walls (ground + 0.6m to ceiling - 0.5m)
            float bandMinY = bp.GroundFloorY + 0.60f;
            float bandMaxY = Mathf.Min(bp.CeilingSoffitY - 0.40f, bp.GroundFloorY + 4.50f);
            ComputeWallBoundaries(wallVerts, outerBounds, bandMinY, bandMaxY,
                out float safeMinX, out float safeMaxX, out float safeMinZ, out float safeMaxZ,
                out float thickX, out float thickZ, out bool hasChamfer, out float chamferSize);

            bp.MeasuredWallThicknessX = thickX;
            bp.MeasuredWallThicknessZ = thickZ;
            bp.HasChamferedCorners = hasChamfer;
            bp.ChamferCutSize = chamferSize;
            bp.SafeInteriorRect = new Rect2D(safeMinX, safeMaxX, safeMinZ, safeMaxZ);

            // 4. Detect Doorways & Interior Obstacles (pillars / hanging pipes)
            DetectDoorwaysAndObstacles(buildingRoot, bp);

            // 5. Classify Architecture: Class A vs Class B
            string lowerName = bp.BuildingName.ToLowerInvariant();
            bool explicitClosed = lowerName.Contains("closed") || lowerName.StartsWith("factory_02_03") || lowerName.StartsWith("factory_02_04");
            bp.IsSealedExterior = explicitClosed || (bp.DoorwayKeepOuts.Count == 0 && lowerName.Contains("closed"));

            bool canFitInteriorMezzanine = !bp.IsSealedExterior
                                           && bp.ClearHeight >= ClassAHeightThreshold
                                           && bp.SafeInteriorRect.Width >= 5.5f
                                           && bp.SafeInteriorRect.Depth >= 5.5f;

            if (canFitInteriorMezzanine)
            {
                bp.ArchitectureClass = BuildingArchitectureClass.ClassA_InteriorMezzanine;
                PlanClassAMezzanineLayout(bp);
            }
            else
            {
                bp.ArchitectureClass = BuildingArchitectureClass.ClassB_ExteriorCatwalkOverlook;
                PlanClassBExteriorCatwalkLayout(bp);
            }

            return bp;
        }

        private static void ComputeWallBoundaries(
            List<(Vector3 pos, Vector3 nrm, string part)> wallVerts,
            Bounds outerBounds,
            float bandMinY,
            float bandMaxY,
            out float safeMinX,
            out float safeMaxX,
            out float safeMinZ,
            out float safeMaxZ,
            out float thickX,
            out float thickZ,
            out bool hasChamfer,
            out float chamferSize)
        {
            // Default strictly inset by WallInsetMargin + pilaster buffer from outer bounds
            float defaultInset = Mathf.Max(WallInsetMargin, 0.48f);
            safeMinX = outerBounds.min.x + defaultInset;
            safeMaxX = outerBounds.max.x - defaultInset;
            safeMinZ = outerBounds.min.z + defaultInset;
            safeMaxZ = outerBounds.max.z - defaultInset;
            thickX = 0.34f;
            thickZ = 0.34f;
            hasChamfer = false;
            chamferSize = 0f;

            if (wallVerts.Count == 0) return;

            // Measure outer & inner facing wall vertices on each face within 1.35m of outer perimeter
            var outNegX = new List<float>(); var inNegX = new List<float>();
            var outPosX = new List<float>(); var inPosX = new List<float>();
            var outNegZ = new List<float>(); var inNegZ = new List<float>();
            var outPosZ = new List<float>(); var inPosZ = new List<float>();
            int diagonalCornerCount = 0;

            float edgeBand = 1.45f;
            for (int i = 0; i < wallVerts.Count; i++)
            {
                Vector3 p = wallVerts[i].pos;
                Vector3 n = wallVerts[i].nrm;
                if (p.y < bandMinY || p.y > bandMaxY) continue;

                // Diagonal chamfer check (45-degree corner walls like sm_Wall_B_06_01)
                if (Mathf.Abs(n.x) > 0.45f && Mathf.Abs(n.z) > 0.45f && wallVerts[i].part.Contains("06_01"))
                {
                    diagonalCornerCount++;
                }

                // -X wall band
                if (p.x < outerBounds.min.x + edgeBand && p.z > outerBounds.min.z + 1.5f && p.z < outerBounds.max.z - 1.5f)
                {
                    if (Vector3.Dot(n, Vector3.left) > 0.7f) outNegX.Add(p.x);
                    else if (Vector3.Dot(n, Vector3.right) > 0.7f) inNegX.Add(p.x);
                }
                // +X wall band
                if (p.x > outerBounds.max.x - edgeBand && p.z > outerBounds.min.z + 1.5f && p.z < outerBounds.max.z - 1.5f)
                {
                    if (Vector3.Dot(n, Vector3.right) > 0.7f) outPosX.Add(p.x);
                    else if (Vector3.Dot(n, Vector3.left) > 0.7f) inPosX.Add(p.x);
                }
                // -Z wall band
                if (p.z < outerBounds.min.z + edgeBand && p.x > outerBounds.min.x + 1.5f && p.x < outerBounds.max.x - 1.5f)
                {
                    if (Vector3.Dot(n, Vector3.back) > 0.7f) outNegZ.Add(p.z);
                    else if (Vector3.Dot(n, Vector3.forward) > 0.7f) inNegZ.Add(p.z);
                }
                // +Z wall band
                if (p.z > outerBounds.max.z - edgeBand && p.x > outerBounds.min.x + 1.5f && p.x < outerBounds.max.x - 1.5f)
                {
                    if (Vector3.Dot(n, Vector3.forward) > 0.7f) outPosZ.Add(p.z);
                    else if (Vector3.Dot(n, Vector3.back) > 0.7f) inPosZ.Add(p.z);
                }
            }

            float Median(List<float> list, float fallback, float pct = 0.5f)
            {
                if (list.Count == 0) return fallback;
                list.Sort();
                return list[Mathf.Clamp(Mathf.RoundToInt((list.Count - 1) * pct), 0, list.Count - 1)];
            }

            float wOutNegX = Median(outNegX, outerBounds.min.x, 0.25f);
            float wInNegX  = Median(inNegX,  wOutNegX + 0.34f, 0.75f);
            float wOutPosX = Median(outPosX, outerBounds.max.x, 0.75f);
            float wInPosX  = Median(inPosX,  wOutPosX - 0.34f, 0.25f);

            float wOutNegZ = Median(outNegZ, outerBounds.min.z, 0.25f);
            float wInNegZ  = Median(inNegZ,  wOutNegZ + 0.34f, 0.75f);
            float wOutPosZ = Median(outPosZ, outerBounds.max.z, 0.75f);
            float wInPosZ  = Median(inPosZ,  wOutPosZ - 0.34f, 0.25f);

            float tx1 = Mathf.Clamp(wInNegX - wOutNegX, 0.26f, 0.65f);
            float tx2 = Mathf.Clamp(wOutPosX - wInPosX, 0.26f, 0.65f);
            float tz1 = Mathf.Clamp(wInNegZ - wOutNegZ, 0.26f, 0.65f);
            float tz2 = Mathf.Clamp(wOutPosZ - wInPosZ, 0.26f, 0.65f);

            thickX = (tx1 + tx2) * 0.5f;
            thickZ = (tz1 + tz2) * 0.5f;

            // Enforce BOTH WallInsetMargin from outer surface AND inner-wall face clearance (+0.04m against Z-fighting)
            // Note: modular masonry columns/pilasters bulge ~0.48m inward, so taking max ensures zero clipping into brick pilasters.
            safeMinX = Mathf.Max(wOutNegX + WallInsetMargin, wInNegX + 0.04f, outerBounds.min.x + 0.52f);
            safeMaxX = Mathf.Min(wOutPosX - WallInsetMargin, wInPosX - 0.04f, outerBounds.max.x - 0.52f);
            safeMinZ = Mathf.Max(wOutNegZ + WallInsetMargin, wInNegZ + 0.04f, outerBounds.min.z + 0.52f);
            safeMaxZ = Mathf.Min(wOutPosZ - WallInsetMargin, wInPosZ - 0.04f, outerBounds.max.z - 0.52f);

            if (diagonalCornerCount > 20 && (outerBounds.max.z - outerBounds.min.z) > 13.0f)
            {
                hasChamfer = true;
                chamferSize = 4.20f;
            }
        }

        private static void DetectDoorwaysAndObstacles(GameObject buildingRoot, BuildingArchitecturalBlueprint bp)
        {
            Transform tr = buildingRoot.transform;
            Bounds ob = bp.LocalOuterBounds;

            // 1. Scan for doorway openings along all 4 perimeter faces (Y = floor + 0.3m .. floor + 1.8m)
            float probeYLow = bp.GroundFloorY + 0.65f;
            float probeYHigh = bp.GroundFloorY + 1.55f;

            Vector3[] dirs = { Vector3.right, Vector3.left, Vector3.forward, Vector3.back };
            for (int d = 0; d < 4; d++)
            {
                float spanMin = (d < 2 ? bp.SafeInteriorRect.MinZ : bp.SafeInteriorRect.MinX) + 0.6f;
                float spanMax = (d < 2 ? bp.SafeInteriorRect.MaxZ : bp.SafeInteriorRect.MaxX) - 0.6f;
                if (spanMax <= spanMin) continue;

                float startT = 0f, endT = 0f;
                bool inOpening = false;
                float insideOffset = 1.15f;
                float rayDist = 2.40f;

                for (float t = spanMin; t <= spanMax; t += 0.25f)
                {
                    Vector3 originLow = new Vector3(
                        d == 0 ? bp.SafeInteriorRect.MaxX - insideOffset : (d == 1 ? bp.SafeInteriorRect.MinX + insideOffset : t),
                        probeYLow,
                        d == 2 ? bp.SafeInteriorRect.MaxZ - insideOffset : (d == 3 ? bp.SafeInteriorRect.MinZ + insideOffset : t)
                    );
                    Vector3 originHigh = originLow + Vector3.up * (probeYHigh - probeYLow);

                    Vector3 wDir = tr.TransformDirection(dirs[d]);
                    bool hitLow = RaycastBuildingOnly(tr.TransformPoint(originLow), wDir, rayDist, tr)
                               || RaycastBuildingOnly(tr.TransformPoint(originLow) + wDir * rayDist, -wDir, rayDist, tr);
                    bool hitHigh = RaycastBuildingOnly(tr.TransformPoint(originHigh), wDir, rayDist, tr)
                                || RaycastBuildingOnly(tr.TransformPoint(originHigh) + wDir * rayDist, -wDir, rayDist, tr);

                    bool isOpen = !hitLow && !hitHigh;
                    if (isOpen)
                    {
                        if (!inOpening) { inOpening = true; startT = t; }
                        endT = t;
                    }
                    else
                    {
                        if (inOpening && (endT - startT) >= 0.70f)
                        {
                            AddDoorKeepOut(bp, d, (startT + endT) * 0.5f);
                        }
                        inOpening = false;
                    }
                }
                if (inOpening && (endT - startT) >= 0.70f)
                {
                    AddDoorKeepOut(bp, d, (startT + endT) * 0.5f);
                }
            }

            // 2. Scan interior MeshFilters for obstacles inside the interior rect (pipes/dividers/interior walls/columns)
            var mfs = buildingRoot.GetComponentsInChildren<MeshFilter>(true);
            for (int i = 0; i < mfs.Length; i++)
            {
                var mf = mfs[i];
                if (mf == null || mf.sharedMesh == null) continue;
                string ln = mf.gameObject.name.ToLowerInvariant();
                if (ln.Contains("lod1") || ln.Contains("lod2") || ln.Contains("lod3") || ln.Contains("roof") || ln.Contains("foundation") || ln.Contains("lamp") || ln.Contains("decal")) continue;
                if (IsGeneratedSecondFloorNode(mf.transform, tr)) continue;

                // Measure part bounds in local space
                Bounds partB = new Bounds();
                bool hasB = false;
                var vs = mf.sharedMesh.vertices;
                for (int v = 0; v < vs.Length; v += 3)
                {
                    Vector3 lp = tr.InverseTransformPoint(mf.transform.TransformPoint(vs[v]));
                    if (!hasB) { partB = new Bounds(lp, Vector3.zero); hasB = true; }
                    else partB.Encapsulate(lp);
                }
                if (!hasB) continue;

                // Check if part lies noticeably INSIDE SafeInteriorRect (more than 0.45m inside walls) and overlaps walking/headroom height above ground or 2nd-floor deck (Y = 0.8..5.3m)
                bool isBackgroundPipe = ln.Contains("background");
                bool overlapsHeadroom = partB.max.y > bp.GroundFloorY + 2.0f && partB.min.y < bp.GroundFloorY + 5.3f;
                bool insideX = partB.min.x > bp.SafeInteriorRect.MinX + (isBackgroundPipe ? 0.2f : 0.55f)
                            && partB.max.x < bp.SafeInteriorRect.MaxX - (isBackgroundPipe ? 0.2f : 0.55f);
                bool insideZ = partB.min.z > bp.SafeInteriorRect.MinZ + (isBackgroundPipe ? 0.2f : 0.55f)
                            && partB.max.z < bp.SafeInteriorRect.MaxZ - (isBackgroundPipe ? 0.2f : 0.55f);

                if (overlapsHeadroom && insideX && insideZ)
                {
                    bp.InteriorObstacleKeepOuts.Add(new KeepOutZone
                    {
                        MinXZ = new Vector2(partB.min.x - 0.55f, partB.min.z - 0.55f),
                        MaxXZ = new Vector2(partB.max.x + 0.55f, partB.max.z + 0.55f),
                        Reason = mf.gameObject.name
                    });
                }
            }
        }

        private static bool RaycastBuildingOnly(Vector3 origin, Vector3 dir, float dist, Transform buildingRoot)
        {
            var hits = Physics.RaycastAll(origin, dir, dist, ~0, QueryTriggerInteraction.Ignore);
            for (int i = 0; i < hits.Length; i++)
            {
                if (hits[i].collider != null
                    && hits[i].collider.transform.IsChildOf(buildingRoot)
                    && !IsGeneratedSecondFloorNode(hits[i].collider.transform, buildingRoot))
                    return true;
            }
            return false;
        }

        private static void AddDoorKeepOut(BuildingArchitecturalBlueprint bp, int dirIdx, float alongCoord)
        {
            const float half = 1.20f; // 2.4m x 2.4m keep-out zone
            Vector2 center;
            switch (dirIdx)
            {
                case 0: center = new Vector2(bp.SafeInteriorRect.MaxX - 0.90f, alongCoord); break; // +X door
                case 1: center = new Vector2(bp.SafeInteriorRect.MinX + 0.90f, alongCoord); break; // -X door
                case 2: center = new Vector2(alongCoord, bp.SafeInteriorRect.MaxZ - 0.90f); break; // +Z door
                default: center = new Vector2(alongCoord, bp.SafeInteriorRect.MinZ + 0.90f); break; // -Z door
            }

            bp.DoorwayKeepOuts.Add(new KeepOutZone
            {
                MinXZ = new Vector2(center.x - half, center.y - half),
                MaxXZ = new Vector2(center.x + half, center.y + half),
                Reason = $"Doorway_Dir{dirIdx}"
            });
        }

        private static void PlanClassAMezzanineLayout(BuildingArchitecturalBlueprint bp)
        {
            // Calculate ideal deck height respecting >= 2.25m clear headroom underneath AND >= 2.25m headroom above slab
            float maxSafeDeckY = bp.CeilingSoffitY - 2.30f;
            float minSafeDeckY = bp.GroundFloorY + 2.65f;
            bp.DeckElevationY = Mathf.Clamp(bp.GroundFloorY + IdealDeckElevation, minSafeDeckY, Mathf.Max(minSafeDeckY, maxSafeDeckY));

            Rect2D sr = bp.SafeInteriorRect;
            // For chamfered octagons (Factory_01_01), keep outer perimeter trim away from the 4 bevel corners
            if (bp.HasChamferedCorners && bp.ChamferCutSize > 0.5f)
            {
                // Inset Z slightly so wing edges cleanly avoid beveled 45-degree walls
                float cornerBuffer = 2.60f;
                sr = new Rect2D(sr.MinX + 0.15f, sr.MaxX - 0.15f, sr.MinZ + cornerBuffer, sr.MaxZ - cornerBuffer);
            }

            float w = sr.Width;
            float d = sr.Depth;
            float totalArea = Mathf.Max(1f, w * d);

            // Build L-Shaped or U-Shaped Mezzanine targeting ~55%-65% of interior floor area
            if (w >= 12.0f && d >= 10.0f)
            {
                // Large octagonal hall (Factory_01_01): Grand U-shaped mezzanine wrapping North (+Z), West (-X), and East (+X) sides,
                // leaving central full-height vaulted atrium & south bay clear of doors!
                float wingDepthZ = Mathf.Clamp(d * 0.40f, 4.2f, 5.8f);
                float sideWidthX = Mathf.Clamp(w * 0.28f, 3.8f, 5.2f);

                // North main deck (full Safe X width - small chamfer trim)
                var northDeck = new Rect2D(sr.MinX + 0.8f, sr.MaxX - 0.8f, sr.MaxZ - wingDepthZ, sr.MaxZ);
                // West wing extending toward -Z (inset X clear of chamfer)
                var westWing = new Rect2D(sr.MinX, sr.MinX + sideWidthX, sr.MinZ + 0.8f, northDeck.MinZ);
                // East wing extending toward -Z
                var eastWing = new Rect2D(sr.MaxX - sideWidthX, sr.MaxX, sr.MinZ + 0.8f, northDeck.MinZ);

                bp.DeckPlatforms.Add(northDeck);
                bp.DeckPlatforms.Add(westWing);
                bp.DeckPlatforms.Add(eastWing);

                // Place ergonomic staircase cleanly inside chamfer-safe atrium ascending +Z onto North Deck!
                PlaceInteriorStairCleanly(bp, northDeck, preferAxisZ: true, ascendPositive: true,
                    atriumRect: new Rect2D(sr.MinX + 0.8f, sr.MaxX - 0.8f, sr.MinZ + 0.8f, sr.MaxZ));
            }
            else if (w > d * 1.25f)
            {
                // Wide rectangular hall along X (Factory_01_04 / FactoryIndoor_01_04: ~14.8m x 7.5m)
                // Avoid hanging pipe obstructions on one half if detected; choose best half for main wing
                float deckDepthZ = Mathf.Clamp(d * 0.56f, 3.4f, 4.8f);
                var mainWing = new Rect2D(sr.MinX, sr.MaxX, sr.MaxZ - deckDepthZ, sr.MaxZ);
                // Check if -Z side is freer of pipes/obstacles than +Z side
                float obsPosZ = CountObstacleOverlap(bp, mainWing);
                var altWing = new Rect2D(sr.MinX, sr.MaxX, sr.MinZ, sr.MinZ + deckDepthZ);
                float obsNegZ = CountObstacleOverlap(bp, altWing);

                Rect2D chosen = (obsNegZ < obsPosZ) ? altWing : mainWing;
                // Add L-return end platform along +X so it reaches ~60% footprint and gives spacious loot deck + stair landing!
                float returnW = Mathf.Clamp(w * 0.30f, 3.4f, 4.8f);
                Rect2D returnWing = (chosen.MinZ == sr.MinZ)
                    ? new Rect2D(sr.MaxX - returnW, sr.MaxX, chosen.MaxZ, sr.MaxZ)
                    : new Rect2D(sr.MaxX - returnW, sr.MaxX, sr.MinZ, chosen.MinZ);

                bp.DeckPlatforms.Add(chosen);
                bp.DeckPlatforms.Add(returnWing);

                // Stair ascends +X along open floor corridor directly onto returnWing so player walks straight onto 4.5m of clear deck!
                PlaceInteriorStairCleanly(bp, returnWing, preferAxisZ: false, ascendPositive: true, atriumRect: sr);
            }
            else
            {
                // Long rectangular bay along Z (Factory_01_02: ~6.8m x 16.0m)
                // L-Shaped mezzanine: full-width upper end platform at +Z + side catwalk balcony along -X or +X
                float galleryWidthX = Mathf.Clamp(w * 0.54f, 3.4f, 4.4f);
                float endBayDepthZ = Mathf.Clamp(d * 0.34f, 4.0f, 5.8f);

                var endDeck = new Rect2D(sr.MinX, sr.MaxX, sr.MaxZ - endBayDepthZ, sr.MaxZ);
                // Side gallery along +X or -X leaving opposing side as double-height atrium
                var posXGallery = new Rect2D(sr.MaxX - galleryWidthX, sr.MaxX, sr.MinZ, endDeck.MinZ);
                var negXGallery = new Rect2D(sr.MinX, sr.MinX + galleryWidthX, sr.MinZ, endDeck.MinZ);

                Rect2D gallery = (CountDoorOverlap(bp, negXGallery) <= CountDoorOverlap(bp, posXGallery))
                    ? negXGallery : posXGallery;

                bp.DeckPlatforms.Add(endDeck);
                bp.DeckPlatforms.Add(gallery);

                // Stair runs along the inner edge of the gallery or opposite atrium side up to End Deck
                PlaceInteriorStairCleanly(bp, endDeck, preferAxisZ: true, ascendPositive: true, atriumRect: sr);
            }

            // Compute coverage ratio
            float covered = 0f;
            for (int i = 0; i < bp.DeckPlatforms.Count; i++) covered += bp.DeckPlatforms[i].Area;
            bp.FootprintCoverageRatio = Mathf.Clamp01(covered / totalArea);
            bp.Notes = bp.HasChamferedCorners ? "Octagon-safe U-mezzanine" : "Modular L-mezzanine";
        }

        private static void PlaceInteriorStairCleanly(
            BuildingArchitecturalBlueprint bp,
            Rect2D targetDeck,
            bool preferAxisZ,
            bool ascendPositive,
            Rect2D? atriumRect = null)
        {
            float rise = bp.DeckElevationY - bp.GroundFloorY;
            float runLen = Mathf.Max(3.6f, rise / Mathf.Tan(32f * Mathf.Deg2Rad)); // ~32 deg industrial stair slope (~4.56m run for 2.85m rise)
            float halfW = bp.StairWidth * 0.5f;
            Rect2D sr = atriumRect ?? bp.SafeInteriorRect;
            Transform bTr = bp.BuildingRoot.transform;

            Vector3 bestStart = Vector3.zero, bestTop = Vector3.zero;
            float bestPenalty = float.MaxValue;

            // Evaluate 4 candidate stair placements tucked cleanly alongside targetDeck edge inside SafeInteriorRect
            var candidates = new List<(Vector3 start, Vector3 top, Vector3 dir)>();
            if (preferAxisZ)
            {
                float topZ = targetDeck.MinZ;
                float startZ = Mathf.Max(sr.MinZ + 1.25f, topZ - runLen);
                // If run gets slightly clamped, adjust start/top to maintain comfortable <=35° slope
                float actualRun = Mathf.Max(3.2f, topZ - startZ);
                if (actualRun < runLen && targetDeck.MaxZ - topZ > 1.8f)
                {
                    topZ = Mathf.Min(targetDeck.MaxZ - 1.4f, startZ + runLen);
                }

                float[] xOffsets = {
                    sr.MinX + halfW + 0.35f,
                    sr.MaxX - halfW - 0.35f,
                    targetDeck.Center.x,
                    Mathf.Clamp(sr.MinX + halfW + 4.4f, sr.MinX + halfW + 0.35f, sr.MaxX - halfW - 0.35f)
                };
                foreach (float cx in xOffsets)
                {
                    if (cx < targetDeck.MinX + halfW || cx > targetDeck.MaxX - halfW) continue;
                    candidates.Add((new Vector3(cx, bp.GroundFloorY, startZ), new Vector3(cx, bp.DeckElevationY, topZ), Vector3.forward));
                }
            }
            else
            {
                // Ascend +X straight onto targetDeck (L-return wing) or -X if targetDeck sits on MinX
                bool deckOnPosX = targetDeck.Center.x >= sr.Center.x;
                float zMin = targetDeck.MinZ + halfW + 0.30f;
                float zMax = targetDeck.MaxZ - halfW - 0.30f;
                if (zMax < zMin) zMax = zMin = targetDeck.Center.y;
                float[] zOffsets = { zMin, (zMin + zMax) * 0.5f, zMax };

                if (deckOnPosX)
                {
                    float baseTopX = targetDeck.MinX;
                    float[] topXs = (targetDeck.MaxX - (baseTopX + 1.25f) >= 2.2f)
                        ? new[] { baseTopX, baseTopX + 1.25f }
                        : new[] { baseTopX };
                    foreach (float tx in topXs)
                    {
                        float topX = tx;
                        float startX = Mathf.Max(sr.MinX + 0.85f, topX - runLen);
                        if (topX - startX < runLen && targetDeck.MaxX - topX > 1.8f)
                            topX = Mathf.Min(targetDeck.MaxX - 1.4f, startX + runLen);
                        foreach (float cz in zOffsets)
                            candidates.Add((new Vector3(startX, bp.GroundFloorY, cz), new Vector3(topX, bp.DeckElevationY, cz), Vector3.right));
                    }
                }
                else
                {
                    float baseTopX = targetDeck.MaxX;
                    float[] topXs = ((baseTopX - 1.25f) - targetDeck.MinX >= 2.2f)
                        ? new[] { baseTopX, baseTopX - 1.25f }
                        : new[] { baseTopX };
                    foreach (float tx in topXs)
                    {
                        float topX = tx;
                        float startX = Mathf.Min(sr.MaxX - 0.85f, topX + runLen);
                        if (startX - topX < runLen && topX - targetDeck.MinX > 1.8f)
                            topX = Mathf.Max(targetDeck.MinX + 1.4f, startX - runLen);
                        foreach (float cz in zOffsets)
                            candidates.Add((new Vector3(startX, bp.GroundFloorY, cz), new Vector3(topX, bp.DeckElevationY, cz), Vector3.left));
                    }
                }
            }

            foreach (var c in candidates)
            {
                // Penalty for doorway intersections or interior obstacles along entire stair corridor & landing!
                float penalty = 0f;
                Vector2 entryXZ = new Vector2(c.start.x, c.start.z);
                Vector2 midXZ   = (entryXZ + new Vector2(c.top.x, c.top.z)) * 0.5f;
                Vector2 topXZ   = new Vector2(c.top.x, c.top.z);
                Vector2 topNext = topXZ + new Vector2(c.dir.x, c.dir.z) * 0.9f;
                Vector2[] checkPts = { entryXZ, midXZ, topXZ, topNext };

                for (int cp = 0; cp < checkPts.Length; cp++)
                {
                    Vector2 pt = checkPts[cp];
                    for (int d = 0; d < bp.DoorwayKeepOuts.Count; d++)
                    {
                        var k = bp.DoorwayKeepOuts[d];
                        if (pt.x >= k.MinXZ.x && pt.x <= k.MaxXZ.x && pt.y >= k.MinXZ.y && pt.y <= k.MaxXZ.y)
                            penalty += 100f;
                    }
                    for (int o = 0; o < bp.InteriorObstacleKeepOuts.Count; o++)
                    {
                        var k = bp.InteriorObstacleKeepOuts[o];
                        if (pt.x >= k.MinXZ.x && pt.x <= k.MaxXZ.x && pt.y >= k.MinXZ.y && pt.y <= k.MaxXZ.y)
                            penalty += 120f;
                    }
                }

                // 3D physics capsule sweep along candidate stair corridor (including 0.45m before stair foot) so chests, pipes, pillars & walls are avoided
                for (int sp = -1; sp <= 5; sp++)
                {
                    Vector3 lPt = sp < 0
                        ? c.start - c.dir * 0.45f
                        : (sp < 5 ? Vector3.Lerp(c.start, c.top, Mathf.Min(1f, sp / 4f)) : c.top + c.dir * 0.85f);
                    Vector3 capBot = bTr.TransformPoint(lPt + Vector3.up * 0.42f);
                    Vector3 capTop = bTr.TransformPoint(lPt + Vector3.up * 1.55f);
                    var cols = Physics.OverlapCapsule(capBot, capTop, 0.34f, ~0, QueryTriggerInteraction.Ignore);
                    for (int h = 0; h < cols.Length; h++)
                    {
                        var col = cols[h];
                        if (col == null || col is TerrainCollider || IsAnyGeneratedSecondFloorCollider(col)) continue;
                        string cn = col.gameObject.name.ToLowerInvariant();
                        if (cn.Contains("roof") || cn.Contains("foundation")) continue;
                        penalty += 250f;
                        break;
                    }
                }

                // Check straight path inside safe interior
                if (c.start.x < sr.MinX + 0.3f || c.start.x > sr.MaxX - 0.3f || c.start.z < sr.MinZ + 0.3f || c.start.z > sr.MaxZ - 0.3f)
                    penalty += 200f;

                if (penalty < bestPenalty)
                {
                    bestPenalty = penalty;
                    bestStart = c.start;
                    bestTop = c.top;
                }
            }

            bp.StairStartLocal = bestStart;
            bp.StairTopLocal = bestTop;
            Vector3 flat = new Vector3(bestTop.x - bestStart.x, 0f, bestTop.z - bestStart.z);
            bp.StairDirectionLocal = flat.sqrMagnitude > 0.001f ? flat.normalized : Vector3.forward;

            // Define stairwell void cutout aligned along stair flight so upper deck never blocks stair headroom!
            Vector3 perp = Vector3.Cross(Vector3.up, bp.StairDirectionLocal).normalized;
            Vector3 mid = (bestStart + bestTop) * 0.5f;
            float stairRun = flat.magnitude;
            float voidHalfW = 1.10f; // 2.2m total stairwell width
            float voidHalfL = Mathf.Max(1.90f, stairRun * 0.5f + 0.35f);
            float vx = Mathf.Abs(bp.StairDirectionLocal.x) * voidHalfL + Mathf.Abs(perp.x) * voidHalfW;
            float vz = Mathf.Abs(bp.StairDirectionLocal.z) * voidHalfL + Mathf.Abs(perp.z) * voidHalfW;
            bp.StairwellVoidRect = new Rect2D(mid.x - vx, mid.x + vx, mid.z - vz, mid.z + vz);

            bp.HasMidLanding = rise > 3.20f;
            if (bp.HasMidLanding)
            {
                bp.MidLandingCenterLocal = (bestStart + bestTop) * 0.5f;
            }
        }

        private static void PlanClassBExteriorCatwalkLayout(BuildingArchitecturalBlueprint bp)
        {
            // Class B: Sealed or low-headroom (<5.2m clearHeight) structures.
            // Build an exterior structural upper catwalk / roof overlook deck anchored to exterior facade + steel support legs + weather canopy,
            // testing all 4 exterior sides against neighboring buildings so stairs & catwalks NEVER collide with adjacent structures!
            Bounds ob = bp.LocalOuterBounds;
            Transform bTr = bp.BuildingRoot.transform;

            bool IsBoxClearInScene(Vector3 localCenter, Vector3 halfExtents)
            {
                Vector3 wp = bTr.TransformPoint(localCenter);
                var cols = Physics.OverlapBox(wp, halfExtents, bTr.rotation, ~0, QueryTriggerInteraction.Ignore);
                for (int i = 0; i < cols.Length; i++)
                {
                    if (cols[i] == null || cols[i].isTrigger || cols[i] is TerrainCollider || IsAnyGeneratedSecondFloorCollider(cols[i])) continue;
                    if (!cols[i].transform.IsChildOf(bTr))
                    {
                        return false;
                    }
                }
                // Also avoid sinking exterior footprints far below terrain or steep cliff slopes (> 2.5m below GroundFloorY)
                var terrainHits = Physics.RaycastAll(wp + Vector3.up * 6f, Vector3.down, 16f, ~0, QueryTriggerInteraction.Ignore);
                float bestGroundY = float.MinValue;
                bool hasGroundHit = false;
                for (int i = 0; i < terrainHits.Length; i++)
                {
                    var th = terrainHits[i];
                    if (th.collider == null || IsAnyGeneratedSecondFloorCollider(th.collider)) continue;
                    if (!hasGroundHit || th.point.y > bestGroundY) { bestGroundY = th.point.y; hasGroundHit = true; }
                }
                if (hasGroundHit)
                {
                    float localGroundY = bTr.InverseTransformPoint(new Vector3(wp.x, bestGroundY, wp.z)).y;
                    if (Mathf.Abs(localGroundY - bp.GroundFloorY) > 2.2f) return false;
                }
                return true;
            }

            if (bp.BuildingName.ToLowerInvariant().Contains("closed") && ob.max.y - bp.CeilingSoffitY > 1.5f)
            {
                float deckW = 3.30f;
                float deckL = Mathf.Clamp(ob.size.z * 0.60f, 8.0f, 13.0f);
                bp.DeckElevationY = bp.GroundFloorY + 3.45f;
                float runLen = Mathf.Max(4.5f, (bp.DeckElevationY - bp.GroundFloorY) / Mathf.Tan(32f * Mathf.Deg2Rad));

                // Candidate 4 sides around closed warehouse perimeter: +X, -X, +Z, -Z
                var candidates = new List<(Rect2D deck, Vector3 stairStart, Vector3 stairTop, Vector3 dir)>
                {
                    // Side 0: +X exterior wall
                    (new Rect2D(ob.max.x + 0.08f, ob.max.x + 0.08f + deckW, ob.center.z - deckL * 0.5f, ob.center.z + deckL * 0.5f),
                     new Vector3(ob.max.x + 0.08f + deckW * 0.5f, bp.GroundFloorY, ob.center.z - deckL * 0.5f - runLen),
                     new Vector3(ob.max.x + 0.08f + deckW * 0.5f, bp.DeckElevationY, ob.center.z - deckL * 0.5f),
                     Vector3.forward),
                    // Side 1: +X wall descending +Z instead of -Z
                    (new Rect2D(ob.max.x + 0.08f, ob.max.x + 0.08f + deckW, ob.center.z - deckL * 0.5f, ob.center.z + deckL * 0.5f),
                     new Vector3(ob.max.x + 0.08f + deckW * 0.5f, bp.GroundFloorY, ob.center.z + deckL * 0.5f + runLen),
                     new Vector3(ob.max.x + 0.08f + deckW * 0.5f, bp.DeckElevationY, ob.center.z + deckL * 0.5f),
                     Vector3.back),
                    // Side 2: -Z gable wall
                    (new Rect2D(ob.center.x - deckL * 0.5f, ob.center.x + deckL * 0.5f, ob.min.z - 0.08f - deckW, ob.min.z - 0.08f),
                     new Vector3(ob.center.x - deckL * 0.5f - runLen, bp.GroundFloorY, ob.min.z - 0.08f - deckW * 0.5f),
                     new Vector3(ob.center.x - deckL * 0.5f, bp.DeckElevationY, ob.min.z - 0.08f - deckW * 0.5f),
                     Vector3.right),
                    // Side 3: +Z gable wall
                    (new Rect2D(ob.center.x - deckL * 0.5f, ob.center.x + deckL * 0.5f, ob.max.z + 0.08f, ob.max.z + 0.08f + deckW),
                     new Vector3(ob.center.x + deckL * 0.5f + runLen, bp.GroundFloorY, ob.max.z + 0.08f + deckW * 0.5f),
                     new Vector3(ob.center.x + deckL * 0.5f, bp.DeckElevationY, ob.max.z + 0.08f + deckW * 0.5f),
                     Vector3.left),
                    // Side 4: -X exterior wall
                    (new Rect2D(ob.min.x - 0.08f - deckW, ob.min.x - 0.08f, ob.center.z - deckL * 0.5f, ob.center.z + deckL * 0.5f),
                     new Vector3(ob.min.x - 0.08f - deckW * 0.5f, bp.GroundFloorY, ob.center.z + deckL * 0.5f + runLen),
                     new Vector3(ob.min.x - 0.08f - deckW * 0.5f, bp.DeckElevationY, ob.center.z + deckL * 0.5f),
                     Vector3.back)
                };

                int chosenIdx = 0;
                for (int c = 0; c < candidates.Count; c++)
                {
                    var cand = candidates[c];
                    bool deckClear = IsBoxClearInScene(
                        new Vector3(cand.deck.Center.x, bp.DeckElevationY + 1.0f, cand.deck.Center.y),
                        new Vector3(cand.deck.Width * 0.48f, 1.5f, cand.deck.Depth * 0.48f));
                    Vector3 stairMid = (cand.stairStart + cand.stairTop) * 0.5f + Vector3.up * 0.8f;
                    bool stairClear = IsBoxClearInScene(stairMid, new Vector3(0.95f, 1.2f, 2.2f))
                                   && IsBoxClearInScene(cand.stairStart + Vector3.up * 0.9f, new Vector3(0.95f, 0.8f, 0.95f));
                    if (deckClear && stairClear)
                    {
                        chosenIdx = c;
                        break;
                    }
                }

                var best = candidates[chosenIdx];
                bp.DeckPlatforms.Add(best.deck);
                bp.StairStartLocal = best.stairStart;
                bp.StairTopLocal = best.stairTop;
                bp.StairDirectionLocal = best.dir;
                Vector3 svMid = (best.stairStart + best.stairTop) * 0.5f;
                Vector3 perp = Vector3.Cross(Vector3.up, best.dir).normalized;
                float halfSpanX = Mathf.Abs(best.dir.x) * (runLen * 0.5f) + Mathf.Abs(perp.x) * 1.1f;
                float halfSpanZ = Mathf.Abs(best.dir.z) * (runLen * 0.5f) + Mathf.Abs(perp.z) * 1.1f;
                bp.StairwellVoidRect = new Rect2D(svMid.x - halfSpanX, svMid.x + halfSpanX, svMid.z - halfSpanZ, svMid.z + halfSpanZ);
                bp.NeedsExteriorWeatherCanopy = true;
                bp.FootprintCoverageRatio = 0.55f;
                bp.Notes = $"Class B Sealed-Wall Exterior Catwalk (side {chosenIdx}) + Weather Canopy";
            }
            else
            {
                // Low-height shed (Factory_02_03: roof top concrete parapet ~3.75m):
                // Measure exact outer roof deck membrane height (above 3.1m soffit, below 4.2m parapet/chimney) so deck sits cleanly ABOVE concrete roof!
                float roofTopY = bp.CeilingSoffitY + 0.65f;
                var roofHits = Physics.RaycastAll(bTr.TransformPoint(new Vector3(ob.center.x, ob.max.y + 1.0f, ob.center.z)), Vector3.down, 6.0f, ~0, QueryTriggerInteraction.Ignore);
                for (int i = 0; i < roofHits.Length; i++)
                {
                    var roofTopHit = roofHits[i];
                    if (roofTopHit.collider != null
                        && roofTopHit.collider.transform.IsChildOf(bTr)
                        && !IsGeneratedSecondFloorNode(roofTopHit.collider.transform, bTr))
                    {
                        float hitLocalY = bTr.InverseTransformPoint(roofTopHit.point).y;
                        if (hitLocalY > bp.CeilingSoffitY + 0.1f && hitLocalY < ob.max.y - 0.15f)
                        {
                            roofTopY = hitLocalY;
                            break;
                        }
                    }
                }

                float margin = 0.55f;
                float deckW = Mathf.Max(3.6f, ob.size.x - margin * 2f);
                float deckL = Mathf.Max(6.0f, ob.size.z - margin * 2f);
                var roofOverlook = new Rect2D(
                    ob.center.x - deckW * 0.5f,
                    ob.center.x + deckW * 0.5f,
                    ob.center.z - deckL * 0.5f,
                    ob.center.z + deckL * 0.5f
                );

                // Sit 0.26m proudly above concrete roof slab so H-beam girders & plank/grating deck rest visibly atop the building roof!
                bp.DeckElevationY = roofTopY + 0.26f;
                bp.DeckPlatforms.Add(roofOverlook);

                float runLen = Mathf.Max(4.6f, (bp.DeckElevationY - bp.GroundFloorY) / Mathf.Tan(32f * Mathf.Deg2Rad));
                float stairX = ob.max.x + 0.95f;
                float sStartZ = roofOverlook.MinZ - 0.4f;
                float sTopZ = sStartZ + runLen;

                // Test -X alternate side if +X stair foot collides with neighbor
                if (!IsBoxClearInScene(new Vector3(stairX, bp.GroundFloorY + 1.0f, sStartZ), new Vector3(1.1f, 0.9f, 1.5f)))
                {
                    stairX = ob.min.x - 0.95f;
                }

                bp.StairStartLocal = new Vector3(stairX, bp.GroundFloorY, sStartZ);
                bp.StairTopLocal = new Vector3(stairX, bp.DeckElevationY, sTopZ);
                bp.StairDirectionLocal = Vector3.forward;

                Rect2D landingBridge = stairX > ob.center.x
                    ? new Rect2D(roofOverlook.MaxX - 0.1f, stairX + 0.90f, bp.StairTopLocal.z - 0.7f, Mathf.Min(roofOverlook.MaxZ + 0.4f, bp.StairTopLocal.z + 2.2f))
                    : new Rect2D(stairX - 0.90f, roofOverlook.MinX + 0.1f, bp.StairTopLocal.z - 0.7f, Mathf.Min(roofOverlook.MaxZ + 0.4f, bp.StairTopLocal.z + 2.2f));
                bp.DeckPlatforms.Add(landingBridge);
                bp.StairwellVoidRect = new Rect2D(stairX - 1.0f, stairX + 1.0f, bp.StairStartLocal.z, bp.StairTopLocal.z);
                bp.NeedsExteriorWeatherCanopy = true;
                bp.FootprintCoverageRatio = 0.78f;
                bp.Notes = "Class B Roof Overlook Deck + Exterior Gable Stair + Weather Canopy";
            }
        }

        private static float CountObstacleOverlap(BuildingArchitecturalBlueprint bp, Rect2D rect)
        {
            float score = 0f;
            for (int i = 0; i < bp.InteriorObstacleKeepOuts.Count; i++)
            {
                var o = bp.InteriorObstacleKeepOuts[i];
                if (o.MaxXZ.x >= rect.MinX && o.MinXZ.x <= rect.MaxX && o.MaxXZ.y >= rect.MinZ && o.MinXZ.y <= rect.MaxZ)
                    score += 1f;
            }
            return score;
        }

        private static float CountDoorOverlap(BuildingArchitecturalBlueprint bp, Rect2D rect)
        {
            float score = 0f;
            for (int i = 0; i < bp.DoorwayKeepOuts.Count; i++)
            {
                var d = bp.DoorwayKeepOuts[i];
                if (d.MaxXZ.x >= rect.MinX && d.MinXZ.x <= rect.MaxX && d.MaxXZ.y >= rect.MinZ && d.MinXZ.y <= rect.MaxZ)
                    score += 1f;
            }
            return score;
        }
    }
}
#endif
