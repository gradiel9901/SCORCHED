#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using Scorched.Environment;
using Scorched.Inventory;
using Scorched.Survival;
using Unity.Netcode;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace Scorched.EditorTools.Architecture
{
    /// <summary>
    /// Phase 3 & 4 Generator: Builds welded, Z-fighting-free 2nd-floor mezzanines, exterior steel overlook decks,
    /// H-profile I-beam framing, ergonomic staircases with smooth climb colliders, safety guardrails, Class B weather canopies,
    /// saves readable .asset meshes + GloveTightCollider bindings, places Inside_Chest loot containers, and updates ShadeZoneBuilding triggers.
    /// </summary>
    public static class ScorchedSecondFloorGenerator
    {
        public const string MeshOutDir = "Assets/Meshes/GeneratedArchitecture";
        public const string TargetScenePath = "Assets/Scenes/Level 0 - Test Environment.unity";
        private const string GeneratedNodeName = "_2ndFloor_Structure";
        private const string SecondFloorChestsRootName = "_LootContainers_2ndFloor";
        private const string InsideChestPrefabPath = "Assets/Prefabs/Container/Inside_Chest.prefab";
        private const string HighlightOverlayMatPath = "Assets/Materials/M_LootHighlightOverlay.mat";

        private class MeshGeomBuilder
        {
            public readonly List<Vector3> Vertices = new List<Vector3>(4096);
            public readonly List<Vector3> Normals  = new List<Vector3>(4096);
            public readonly List<Vector2> UVs      = new List<Vector2>(4096);
            public readonly List<Color>   Colors   = new List<Color>(4096);
            public readonly List<int>     Triangles = new List<int>(6144);

            public int VertexCount => Vertices.Count;

            /// <summary>
            /// Appends an axis-aligned box with clean per-face normals, planar world-meter UVs, and optional vertex AO.
            /// </summary>
            public void AddBox(Vector3 center, Vector3 size, Color aoBottom, Color aoTop, float uvScale = 0.5f)
            {
                Vector3 h = size * 0.5f;
                Vector3[] p =
                {
                    center + new Vector3(-h.x, -h.y,  h.z), // 0 FBL
                    center + new Vector3( h.x, -h.y,  h.z), // 1 FBR
                    center + new Vector3( h.x,  h.y,  h.z), // 2 FTR
                    center + new Vector3(-h.x,  h.y,  h.z), // 3 FTL
                    center + new Vector3(-h.x, -h.y, -h.z), // 4 BBL
                    center + new Vector3( h.x, -h.y, -h.z), // 5 BBR
                    center + new Vector3( h.x,  h.y, -h.z), // 6 BTR
                    center + new Vector3(-h.x,  h.y, -h.z)  // 7 BTL
                };

                // +Y Top
                AddQuad(p[3], p[2], p[6], p[7], Vector3.up, size.x * uvScale, size.z * uvScale, aoTop, aoTop);
                // -Y Bottom
                AddQuad(p[4], p[5], p[1], p[0], Vector3.down, size.x * uvScale, size.z * uvScale, aoBottom, aoBottom);
                // +X Right
                AddQuad(p[1], p[5], p[6], p[2], Vector3.right, size.z * uvScale, size.y * uvScale, aoBottom, aoTop);
                // -X Left
                AddQuad(p[4], p[0], p[3], p[7], Vector3.left, size.z * uvScale, size.y * uvScale, aoBottom, aoTop);
                // +Z Front
                AddQuad(p[0], p[1], p[2], p[3], Vector3.forward, size.x * uvScale, size.y * uvScale, aoBottom, aoTop);
                // -Z Back
                AddQuad(p[5], p[4], p[7], p[6], Vector3.back, size.x * uvScale, size.y * uvScale, aoBottom, aoTop);
            }

            /// <summary>
            /// Appends an oriented beam/prism along an arbitrary local forward axis with cross-section (width, height).
            /// </summary>
            public void AddOrientedBeam(Vector3 p0, Vector3 p1, float width, float height, Color col0, Color col1, float uvScale = 0.5f)
            {
                Vector3 delta = p1 - p0;
                float len = delta.magnitude;
                if (len < 0.005f) return;

                Vector3 fwd = delta / len;
                Vector3 right = Vector3.Cross(Vector3.up, fwd);
                if (right.sqrMagnitude < 1e-4f) right = Vector3.right;
                right.Normalize();
                Vector3 up = Vector3.Cross(fwd, right).normalized;

                float hw = width * 0.5f;
                float hh = height * 0.5f;

                Vector3 a0 = p0 - right * hw - up * hh;
                Vector3 b0 = p0 + right * hw - up * hh;
                Vector3 c0 = p0 + right * hw + up * hh;
                Vector3 d0 = p0 - right * hw + up * hh;

                Vector3 a1 = p1 - right * hw - up * hh;
                Vector3 b1 = p1 + right * hw - up * hh;
                Vector3 c1 = p1 + right * hw + up * hh;
                Vector3 d1 = p1 - right * hw + up * hh;

                // Top (+up)
                AddQuad(d0, c0, c1, d1, up, width * uvScale, len * uvScale, col0, col1);
                // Bottom (-up)
                AddQuad(a1, b1, b0, a0, -up, width * uvScale, len * uvScale, col1, col0);
                // Right (+right)
                AddQuad(b0, b1, c1, c0, right, len * uvScale, height * uvScale, col0, col1);
                // Left (-right)
                AddQuad(a1, a0, d0, d1, -right, len * uvScale, height * uvScale, col1, col0);
                // Caps
                AddQuad(a0, b0, c0, d0, -fwd, width * uvScale, height * uvScale, col0, col0);
                AddQuad(b1, a1, d1, c1, fwd, width * uvScale, height * uvScale, col1, col1);
            }

            /// <summary>
            /// Appends a single stair tread with oriented non-slip UVs so V in [0..0.14] hazard stripe always aligns to front nosing.
            /// </summary>
            public void AddStairTreadBox(Vector3 treadCenter, Vector3 fwd, Vector3 right, float width, float runDepth, float thickness, Color ao)
            {
                float hw = width * 0.5f;
                float hd = runDepth * 0.5f;
                float ht = thickness * 0.5f;

                // Bottom-front-left .. Top-back-right in stair coordinates (front edge is -fwd facing ascending climber)
                Vector3 flb = treadCenter - right * hw - fwd * hd - Vector3.up * ht;
                Vector3 frb = treadCenter + right * hw - fwd * hd - Vector3.up * ht;
                Vector3 brb = treadCenter + right * hw + fwd * hd - Vector3.up * ht;
                Vector3 blb = treadCenter - right * hw + fwd * hd - Vector3.up * ht;

                Vector3 flt = flb + Vector3.up * thickness;
                Vector3 frt = frb + Vector3.up * thickness;
                Vector3 brt = brb + Vector3.up * thickness;
                Vector3 blt = blb + Vector3.up * thickness;

                // Top walking face: V=0 at front nosing (flt/frt), V=1 at back edge (blt/brt)
                AddQuadCustomUV(flt, frt, brt, blt, Vector3.up,
                    new Vector2(0f, 0f), new Vector2(1f, 0f), new Vector2(1f, 0.98f), new Vector2(0f, 0.98f), ao, ao);
                // Front riser nosing face: uses hazard stripe V=0..0.14
                AddQuadCustomUV(flb, frb, frt, flt, -fwd,
                    new Vector2(0f, 0.02f), new Vector2(1f, 0.02f), new Vector2(1f, 0.13f), new Vector2(0f, 0.13f), ao * 0.85f, ao);
                // Bottom face (solid metal part V=0.3..0.9)
                AddQuadCustomUV(blb, brb, frb, flb, Vector3.down,
                    new Vector2(0f, 0.35f), new Vector2(1f, 0.35f), new Vector2(1f, 0.85f), new Vector2(0f, 0.85f), ao * 0.72f, ao * 0.72f);
                // Back face
                AddQuadCustomUV(brb, blb, blt, brt, fwd,
                    new Vector2(0f, 0.35f), new Vector2(1f, 0.35f), new Vector2(1f, 0.65f), new Vector2(0f, 0.65f), ao * 0.8f, ao * 0.8f);
                // Sides
                AddQuadCustomUV(frb, brb, brt, frt, right,
                    new Vector2(0f, 0.35f), new Vector2(0.5f, 0.35f), new Vector2(0.5f, 0.65f), new Vector2(0f, 0.65f), ao * 0.85f, ao * 0.9f);
                AddQuadCustomUV(blb, flb, flt, blt, -right,
                    new Vector2(0f, 0.35f), new Vector2(0.5f, 0.35f), new Vector2(0.5f, 0.65f), new Vector2(0f, 0.65f), ao * 0.85f, ao * 0.9f);
            }

            public void AddQuad(Vector3 v0, Vector3 v1, Vector3 v2, Vector3 v3, Vector3 normal, float uSize, float vSize, Color c0, Color c1)
            {
                AddQuadCustomUV(v0, v1, v2, v3, normal,
                    new Vector2(0f, 0f), new Vector2(uSize, 0f), new Vector2(uSize, vSize), new Vector2(0f, vSize), c0, c1);
            }

            public void AddQuadCustomUV(Vector3 v0, Vector3 v1, Vector3 v2, Vector3 v3, Vector3 normal, Vector2 uv0, Vector2 uv1, Vector2 uv2, Vector2 uv3, Color c0, Color c1)
            {
                // Auto-fix winding so triangle normal matches requested outward normal (Zero accidental inverted faces!)
                Vector3 geoN = Vector3.Cross(v1 - v0, v2 - v0);
                bool flip = Vector3.Dot(geoN, normal) < 0f;

                int idx = Vertices.Count;
                Vertices.Add(v0); Vertices.Add(v1); Vertices.Add(v2); Vertices.Add(v3);
                for (int i = 0; i < 4; i++) Normals.Add(normal);
                UVs.Add(uv0); UVs.Add(uv1); UVs.Add(uv2); UVs.Add(uv3);
                Colors.Add(c0); Colors.Add(c0); Colors.Add(c1); Colors.Add(c1);

                if (!flip)
                {
                    Triangles.Add(idx + 0); Triangles.Add(idx + 1); Triangles.Add(idx + 2);
                    Triangles.Add(idx + 0); Triangles.Add(idx + 2); Triangles.Add(idx + 3);
                }
                else
                {
                    Triangles.Add(idx + 0); Triangles.Add(idx + 2); Triangles.Add(idx + 1);
                    Triangles.Add(idx + 0); Triangles.Add(idx + 3); Triangles.Add(idx + 2);
                }
            }

            public Mesh BuildAndSaveMeshAsset(string meshName, string assetPath)
            {
                if (Vertices.Count == 0) return null;

                var mesh = new Mesh
                {
                    name = meshName,
                    indexFormat = Vertices.Count > 65000 ? UnityEngine.Rendering.IndexFormat.UInt32 : UnityEngine.Rendering.IndexFormat.UInt16
                };
                mesh.SetVertices(Vertices);
                mesh.SetNormals(Normals);
                mesh.SetUVs(0, UVs);
                mesh.SetColors(Colors);
                mesh.SetTriangles(Triangles, 0);
                mesh.RecalculateBounds();
                mesh.RecalculateTangents();

                // Delete previous version cleanly & persist as readable .asset (isReadable stays true!)
                if (File.Exists(assetPath))
                {
                    AssetDatabase.DeleteAsset(assetPath);
                }
                AssetDatabase.CreateAsset(mesh, assetPath);
                return AssetDatabase.LoadAssetAtPath<Mesh>(assetPath);
            }
        }

        [MenuItem("Tools/SCORCHED/2nd Floor/Phase 3 & 4 - Build All 2nd Floors, Loot & Safe-Zones")]
        public static void ExecuteFullPipeline()
        {
            var scene = SceneManager.GetActiveScene();
            if (scene.path != TargetScenePath)
            {
                scene = EditorSceneManager.OpenScene(TargetScenePath, OpenSceneMode.Single);
            }

            // Ensure materials exist first
            Material adminDeckMat = AssetDatabase.LoadAssetAtPath<Material>(ScorchedArchitectureAssetBuilder.MatAdminFloorPath);
            Material foodDeckMat  = AssetDatabase.LoadAssetAtPath<Material>(ScorchedArchitectureAssetBuilder.MatFoodFloorPath);
            Material ibeamMat     = AssetDatabase.LoadAssetAtPath<Material>(ScorchedArchitectureAssetBuilder.MatIBeamPath);
            Material stairMat     = AssetDatabase.LoadAssetAtPath<Material>(ScorchedArchitectureAssetBuilder.MatStairTreadPath);
            if (adminDeckMat == null || foodDeckMat == null || ibeamMat == null || stairMat == null)
            {
                ScorchedArchitectureAssetBuilder.BuildAllAssets();
                adminDeckMat = AssetDatabase.LoadAssetAtPath<Material>(ScorchedArchitectureAssetBuilder.MatAdminFloorPath);
                foodDeckMat  = AssetDatabase.LoadAssetAtPath<Material>(ScorchedArchitectureAssetBuilder.MatFoodFloorPath);
                ibeamMat     = AssetDatabase.LoadAssetAtPath<Material>(ScorchedArchitectureAssetBuilder.MatIBeamPath);
                stairMat     = AssetDatabase.LoadAssetAtPath<Material>(ScorchedArchitectureAssetBuilder.MatStairTreadPath);
            }

            Directory.CreateDirectory(MeshOutDir);

            // Clean old 2nd-floor generated meshes and chests BEFORE analyzing buildings so analysis sees pure original masonry
            var oldChestsRoot = GameObject.Find(SecondFloorChestsRootName);
            if (oldChestsRoot != null) UnityEngine.Object.DestroyImmediate(oldChestsRoot);
            foreach (string distName in new[] { "_Administrative_District", "Food_Manufacturing_District" })
            {
                var distGo = GameObject.Find(distName);
                if (distGo == null) continue;
                for (int c = 0; c < distGo.transform.childCount; c++)
                {
                    var oldStruct = distGo.transform.GetChild(c).Find(GeneratedNodeName);
                    if (oldStruct != null) UnityEngine.Object.DestroyImmediate(oldStruct.gameObject);
                }
            }
            Physics.SyncTransforms();

            var chestsRoot = new GameObject(SecondFloorChestsRootName);

            GameObject insideChestPrefab = AssetDatabase.LoadAssetAtPath<GameObject>(InsideChestPrefabPath);
            Material highlightOverlayMat = AssetDatabase.LoadAssetAtPath<Material>(HighlightOverlayMatPath);

            // Analyze every structure in _Administrative_District & Food_Manufacturing_District
            var blueprints = ScorchedArchitecturalAnalyzer.AnalyzeAllDistrictBuildings(out string report);
            File.WriteAllText(Path.Combine(MeshOutDir, "ArchitecturalAnalysisReport.txt"), report);

            int builtCount = 0;
            int totalChests = 0;
            int updatedZones = 0;
            var genLog = new StringBuilder();

            bool prevBF = Physics.queriesHitBackfaces;
            Physics.queriesHitBackfaces = true;

            try
            {
                for (int i = 0; i < blueprints.Count; i++)
                {
                    var bp = blueprints[i];
                    Material deckMat = bp.DistrictName == "_Administrative_District" ? adminDeckMat : foodDeckMat;

                    // Cleanup previous generated structure inside building
                    Transform prev = bp.BuildingRoot.transform.Find(GeneratedNodeName);
                    if (prev != null) UnityEngine.Object.DestroyImmediate(prev.gameObject);

                    if (GenerateBuildingSecondFloor(bp, i, deckMat, ibeamMat, stairMat, out var deckWorldSpawnPts))
                    {
                        builtCount++;
                        int chestsPlaced = SpawnSecondFloorChests(bp, deckWorldSpawnPts, insideChestPrefab, highlightOverlayMat, chestsRoot.transform, ref totalChests);
                        if (UpdateShadeZoneForSecondFloor(bp)) updatedZones++;
                        genLog.AppendLine($"[{bp.BuildingName}] ({bp.ArchitectureClass}) -> Built 2ndFloor | SpawnPts={deckWorldSpawnPts.Count}, Chests={chestsPlaced}");
                    }
                    else
                    {
                        genLog.AppendLine($"[{bp.BuildingName}] -> SKIPPED (no valid non-colliding deck cells)");
                    }
                }
            }
            finally
            {
                Physics.queriesHitBackfaces = prevBF;
            }

            // Re-assign district types across all containers cleanly via ContainerSpawnManager helper
            ContainerSpawnManager.AssignContainerDistricts();

            AssetDatabase.SaveAssets();
            AssetDatabase.Refresh();
            EditorSceneManager.MarkSceneDirty(scene);
            EditorSceneManager.SaveScene(scene);

            File.WriteAllText(Path.Combine(MeshOutDir, "GenerationSummary.txt"), genLog.ToString());
            Debug.Log($"[ScorchedSecondFloorGenerator] Built {builtCount}/{blueprints.Count} 2nd floors, spawned {totalChests} 2nd-floor Inside_Chests, updated {updatedZones} ShadeZoneBuildings. Scene saved.");
        }

        private static bool GenerateBuildingSecondFloor(
            BuildingArchitecturalBlueprint bp,
            int buildingIdx,
            Material deckMat,
            Material ibeamMat,
            Material stairMat,
            out List<Vector3> outDeckChestPointsWorld)
        {
            outDeckChestPointsWorld = new List<Vector3>();
            Transform bTr = bp.BuildingRoot.transform;
            string safeName = SanitizeFileName($"{bp.DistrictName}_{bp.BuildingName}_{buildingIdx:00}");

            // 1. Build 0.25m occupancy grid over planned platforms, subtracting stairwell voids, brick corner bevels, and physical wall overlaps
            const float cell = 0.25f;
            float minX = float.MaxValue, maxX = float.MinValue, minZ = float.MaxValue, maxZ = float.MinValue;
            for (int p = 0; p < bp.DeckPlatforms.Count; p++)
            {
                var r = bp.DeckPlatforms[p];
                if (r.MinX < minX) minX = r.MinX;
                if (r.MaxX > maxX) maxX = r.MaxX;
                if (r.MinZ < minZ) minZ = r.MinZ;
                if (r.MaxZ > maxZ) maxZ = r.MaxZ;
            }
            if (maxX <= minX || maxZ <= minZ) return false;

            int nx = Mathf.Clamp(Mathf.CeilToInt((maxX - minX) / cell), 1, 200);
            int nz = Mathf.Clamp(Mathf.CeilToInt((maxZ - minZ) / cell), 1, 200);
            bool[,] solid = new bool[nx, nz];

            // Detect diagonal corner chamfer planes (sm_Wall_B_06_01) in building local space so zero corner cells ever clip brick diagonal walls
            var chamferPlanes = ExtractCornerWallCutouts(bp.BuildingRoot);

            for (int ix = 0; ix < nx; ix++)
            {
                float cx = minX + (ix + 0.5f) * cell;
                for (int iz = 0; iz < nz; iz++)
                {
                    float cz = minZ + (iz + 0.5f) * cell;

                    bool inPlat = false;
                    for (int p = 0; p < bp.DeckPlatforms.Count; p++)
                    {
                        var r = bp.DeckPlatforms[p];
                        if (cx >= r.MinX && cx <= r.MaxX && cz >= r.MinZ && cz <= r.MaxZ)
                        {
                            inPlat = true;
                            break;
                        }
                    }
                    if (!inPlat) continue;

                    // Cut out the stairwell void so ascending player always has unobstructed headroom
                    var sv = bp.StairwellVoidRect;
                    if (cx >= sv.MinX && cx <= sv.MaxX && cz >= sv.MinZ && cz <= sv.MaxZ)
                        continue;

                    if (bp.ArchitectureClass == BuildingArchitectureClass.ClassA_InteriorMezzanine)
                    {
                        // Strict wall & chamfer exclusion
                        if (cx < bp.SafeInteriorRect.MinX || cx > bp.SafeInteriorRect.MaxX ||
                            cz < bp.SafeInteriorRect.MinZ || cz > bp.SafeInteriorRect.MaxZ)
                            continue;

                        bool clippedChamfer = false;
                        for (int c = 0; c < chamferPlanes.Count; c++)
                        {
                            if (chamferPlanes[c].Contains2D(cx, cz, 0.36f))
                            {
                                clippedChamfer = true;
                                break;
                            }
                        }
                        if (clippedChamfer) continue;

                        // Physics overlap check vertically from DeckY..DeckY+1.90m against existing interior pillars / brick pilasters / hanging pipes
                        Vector3 worldCellCheck = bTr.TransformPoint(new Vector3(cx, bp.DeckElevationY + 0.92f, cz));
                        var hits = Physics.OverlapBox(worldCellCheck, new Vector3(0.16f, 0.95f, 0.16f), bTr.rotation, ~0, QueryTriggerInteraction.Ignore);
                        bool overlapsWallOrPipe = false;
                        for (int h = 0; h < hits.Length; h++)
                        {
                            if (hits[h] == null || hits[h] is TerrainCollider) continue;
                            if (hits[h].transform.IsChildOf(bTr))
                            {
                                string hn = hits[h].gameObject.name.ToLowerInvariant();
                                if (!hn.Contains("roof") && !hn.Contains("foundation"))
                                {
                                    overlapsWallOrPipe = true;
                                    break;
                                }
                            }
                        }
                        if (overlapsWallOrPipe) continue;
                    }

                    solid[ix, iz] = true;
                }
            }

            // Ensure solid bridge right at stair top arrival so there's never an accidental 0.25m gap at top step
            EnsureStairTopLandingCells(bp, solid, minX, minZ, cell, nx, nz);

            // Greedy merge solid[,] into non-overlapping rectangles
            List<Rect2D> mergedSlabs = GreedyMergeGrid(solid, minX, minZ, cell, nx, nz);
            if (mergedSlabs.Count == 0) return false;

            // Create root container node under building (preserving static/dynamic flags off so GloveTightCollider keeps colliders exact)
            var structGo = new GameObject(GeneratedNodeName);
            structGo.transform.SetParent(bTr, false);
            structGo.transform.localPosition = Vector3.zero;
            structGo.transform.localRotation = Quaternion.identity;
            structGo.transform.localScale = Vector3.one;

            var boundColliders = new List<GloveTightCollider.BoundColliderEntry>();

            // 2. Build Mesh 1: Deck Slabs (0.18m thick, top flush at DeckElevationY)
            var deckBuilder = new MeshGeomBuilder();
            float slabHalfT = bp.SlabThickness * 0.5f;
            float slabCenterY = bp.DeckElevationY - slabHalfT;
            Color aoPerimeter = new Color(0.76f, 0.76f, 0.76f, 1f);
            Color aoInner     = new Color(0.96f, 0.96f, 0.96f, 1f);

            for (int s = 0; s < mergedSlabs.Count; s++)
            {
                Rect2D r = mergedSlabs[s];
                Vector3 c = new Vector3(r.Center.x, slabCenterY, r.Center.y);
                Vector3 sz = new Vector3(r.Width, bp.SlabThickness, r.Depth);
                deckBuilder.AddBox(c, sz, aoPerimeter, aoInner, uvScale: 0.45f);
            }

            Mesh deckMesh = deckBuilder.BuildAndSaveMeshAsset($"{safeName}_DeckSlab", $"{MeshOutDir}/{safeName}_DeckSlab.asset");
            if (deckMesh != null)
            {
                var deckGo = CreateSubMeshObject("DeckSlab", structGo.transform, deckMesh, deckMat, addMeshCollider: true);
                boundColliders.Add(new GloveTightCollider.BoundColliderEntry
                {
                    Collider = deckGo.GetComponent<MeshCollider>(),
                    VisualMesh = deckMesh
                });
            }

            // 3. Build Mesh 2: Structural H-Profile I-Beams, Wall Flange Ledgers, Vertical Columns + Baseplates, Guardrails & Toe-Boards
            var steelBuilder = new MeshGeomBuilder();
            var railColliderBoxes = new List<(Vector3 center, Vector3 size)>();
            BuildFramingAndColumns(bp, bTr, mergedSlabs, solid, minX, minZ, cell, nx, nz, steelBuilder);
            BuildGuardrailsAndToeBoards(bp, mergedSlabs, solid, minX, minZ, cell, nx, nz, steelBuilder, railColliderBoxes);

            // Class B Weather Canopy (overhead rain + solar heatwave cover directly anchored to Class B overlook columns!)
            if (bp.NeedsExteriorWeatherCanopy)
            {
                BuildClassBWeatherCanopy(bp, safeName, mergedSlabs, structGo.transform, steelBuilder, ibeamMat, boundColliders);
            }

            Mesh steelMesh = steelBuilder.BuildAndSaveMeshAsset($"{safeName}_SteelFramingAndRails", $"{MeshOutDir}/{safeName}_SteelFraming.asset");
            if (steelMesh != null)
            {
                // Visual steel mesh (columns + beams + rails); collision handled cleanly by explicit box colliders for snag-free human movement
                var steelGo = CreateSubMeshObject("SteelFramingAndRails", structGo.transform, steelMesh, ibeamMat, addMeshCollider: true);
                boundColliders.Add(new GloveTightCollider.BoundColliderEntry
                {
                    Collider = steelGo.GetComponent<MeshCollider>(),
                    VisualMesh = steelMesh
                });
            }

            // Add clean anti-fall invisible barrier colliders along exposed guardrails so fast sprinting doesn't slip between stanchions
            if (railColliderBoxes.Count > 0)
            {
                var barrierParent = new GameObject("GuardrailBarriers");
                barrierParent.transform.SetParent(structGo.transform, false);
                for (int r = 0; r < railColliderBoxes.Count; r++)
                {
                    var bGo = new GameObject($"RailBarrier_{r:00}");
                    bGo.transform.SetParent(barrierParent.transform, false);
                    var bc = bGo.AddComponent<BoxCollider>();
                    bc.center = railColliderBoxes[r].center;
                    bc.size = railColliderBoxes[r].size;
                }
            }

            // 4. Build Mesh 3: Ergonomic Staircase Treads (M_StairTread_NonSlip) + Stringers + Handrails + Flush Smooth Climb Ramp Collider
            var treadBuilder = new MeshGeomBuilder();
            var stringerRailBuilder = new MeshGeomBuilder();
            var rampColBuilder = new MeshGeomBuilder();

            BuildErgonomicStaircase(bp, bTr, treadBuilder, stringerRailBuilder, rampColBuilder);

            Mesh treadMesh = treadBuilder.BuildAndSaveMeshAsset($"{safeName}_StairTreads", $"{MeshOutDir}/{safeName}_StairTreads.asset");
            if (treadMesh != null)
            {
                // Visual treads only (collider is on smooth flush climb ramp so movement has zero step jitter!)
                CreateSubMeshObject("StairTreads_Visual", structGo.transform, treadMesh, stairMat, addMeshCollider: false);
            }

            Mesh stringerMesh = stringerRailBuilder.BuildAndSaveMeshAsset($"{safeName}_StairStringers", $"{MeshOutDir}/{safeName}_StairStringers.asset");
            if (stringerMesh != null)
            {
                var stGo = CreateSubMeshObject("StairStringersAndHandrails", structGo.transform, stringerMesh, ibeamMat, addMeshCollider: true);
                boundColliders.Add(new GloveTightCollider.BoundColliderEntry
                {
                    Collider = stGo.GetComponent<MeshCollider>(),
                    VisualMesh = stringerMesh
                });
            }

            Mesh rampMesh = rampColBuilder.BuildAndSaveMeshAsset($"{safeName}_StairSmoothRampCollider", $"{MeshOutDir}/{safeName}_StairRampCol.asset");
            if (rampMesh != null)
            {
                var rampGo = new GameObject("StairSmoothRampCollider");
                rampGo.transform.SetParent(structGo.transform, false);
                var mc = rampGo.AddComponent<MeshCollider>();
                mc.sharedMesh = rampMesh;
                mc.convex = false;
                boundColliders.Add(new GloveTightCollider.BoundColliderEntry
                {
                    Collider = mc,
                    VisualMesh = rampMesh
                });
            }

            // Attach GloveTightCollider to preserve readable colliders & lock exact 1:1 physics in Windows builds
            var glove = structGo.AddComponent<GloveTightCollider>();
            glove.SetBindingsEditor(boundColliders);

            // Collect 1..2 prime chest candidate world points strictly on walkable mergedSlabs (well away from stair landing & edges)
            CollectChestCandidatePoints(bp, bTr, solid, minX, minZ, cell, nx, nz, outDeckChestPointsWorld);

            EditorUtility.SetDirty(bp.BuildingRoot);
            return true;
        }

        private struct CornerCutout2D
        {
            public Bounds BoxLocal;
            public Vector2 InwardDirXZ;

            public bool Contains2D(float x, float z, float margin)
            {
                // Quick reject outside corner tile box
                if (x < BoxLocal.min.x - margin || x > BoxLocal.max.x + margin ||
                    z < BoxLocal.min.z - margin || z > BoxLocal.max.z + margin)
                    return false;

                // Diagonal corner plane passes through midpoint of diagonal wall with normal pointing toward building center
                Vector2 mid = new Vector2(BoxLocal.center.x, BoxLocal.center.z);
                float signedDist = Vector2.Dot(new Vector2(x, z) - mid, InwardDirXZ);
                return signedDist < margin;
            }
        }

        private static List<CornerCutout2D> ExtractCornerWallCutouts(GameObject buildingRoot)
        {
            var result = new List<CornerCutout2D>();
            Transform tr = buildingRoot.transform;
            var mfs = buildingRoot.GetComponentsInChildren<MeshFilter>(true);

            Bounds totalB = new Bounds();
            bool hasT = false;
            var cornerMfs = new List<MeshFilter>();

            for (int i = 0; i < mfs.Length; i++)
            {
                var mf = mfs[i];
                if (mf == null || mf.sharedMesh == null) continue;
                string ln = mf.gameObject.name.ToLowerInvariant();
                if (ln.Contains("lod1") || ln.Contains("lod2") || ln.Contains("lod3")) continue;
                if (ln.Contains("wall_b_06_01")) cornerMfs.Add(mf);

                Bounds b = mf.sharedMesh.bounds;
                for (int sx = -1; sx <= 1; sx += 2)
                    for (int sy = -1; sy <= 1; sy += 2)
                        for (int sz = -1; sz <= 1; sz += 2)
                        {
                            Vector3 lp = tr.InverseTransformPoint(mf.transform.TransformPoint(b.center + Vector3.Scale(b.extents, new Vector3(sx, sy, sz))));
                            if (!hasT) { totalB = new Bounds(lp, Vector3.zero); hasT = true; }
                            else totalB.Encapsulate(lp);
                        }
            }

            Vector2 center2D = new Vector2(totalB.center.x, totalB.center.z);
            for (int i = 0; i < cornerMfs.Count; i++)
            {
                var mf = cornerMfs[i];
                Bounds cb = new Bounds();
                bool hc = false;
                var vs = mf.sharedMesh.vertices;
                for (int v = 0; v < vs.Length; v += 4)
                {
                    Vector3 lp = tr.InverseTransformPoint(mf.transform.TransformPoint(vs[v]));
                    if (!hc) { cb = new Bounds(lp, Vector3.zero); hc = true; }
                    else cb.Encapsulate(lp);
                }
                if (!hc) continue;

                Vector2 cornerC = new Vector2(cb.center.x, cb.center.z);
                Vector2 inward = (center2D - cornerC).normalized;
                result.Add(new CornerCutout2D { BoxLocal = cb, InwardDirXZ = inward });
            }

            return result;
        }

        private static void EnsureStairTopLandingCells(
            BuildingArchitecturalBlueprint bp,
            bool[,] solid,
            float minX,
            float minZ,
            float cell,
            int nx,
            int nz)
        {
            Vector3 dir = bp.StairDirectionLocal;
            Vector3 perp = Vector3.Cross(Vector3.up, dir).normalized;
            // Fill small 1.6m x 0.9m arrival pad immediately past StairTopLocal inside deck platforms
            for (float forwardD = 0.05f; forwardD <= 0.85f; forwardD += cell * 0.8f)
            {
                for (float side = -bp.StairWidth * 0.45f; side <= bp.StairWidth * 0.45f; side += cell * 0.8f)
                {
                    Vector3 pt = bp.StairTopLocal + dir * forwardD + perp * side;
                    int ix = Mathf.FloorToInt((pt.x - minX) / cell);
                    int iz = Mathf.FloorToInt((pt.z - minZ) / cell);
                    if (ix >= 0 && ix < nx && iz >= 0 && iz < nz)
                    {
                        bool okBounds = bp.ArchitectureClass == BuildingArchitectureClass.ClassB_ExteriorCatwalkOverlook
                            || (pt.x >= bp.SafeInteriorRect.MinX && pt.x <= bp.SafeInteriorRect.MaxX &&
                                pt.z >= bp.SafeInteriorRect.MinZ && pt.z <= bp.SafeInteriorRect.MaxZ);
                        if (okBounds)
                        {
                            solid[ix, iz] = true;
                        }
                    }
                }
            }
        }

        private static List<Rect2D> GreedyMergeGrid(bool[,] solid, float minX, float minZ, float cell, int nx, int nz)
        {
            bool[,] used = new bool[nx, nz];
            var rects = new List<Rect2D>();

            for (int x = 0; x < nx; x++)
            {
                for (int z = 0; z < nz; z++)
                {
                    if (!solid[x, z] || used[x, z]) continue;

                    int w = 1;
                    while (x + w < nx && solid[x + w, z] && !used[x + w, z]) w++;

                    int h = 1;
                    while (z + h < nz)
                    {
                        bool rowOk = true;
                        for (int k = 0; k < w; k++)
                        {
                            if (!solid[x + k, z + h] || used[x + k, z + h]) { rowOk = false; break; }
                        }
                        if (!rowOk) break;
                        h++;
                    }

                    for (int kx = 0; kx < w; kx++)
                        for (int kz = 0; kz < h; kz++)
                            used[x + kx, z + kz] = true;

                    rects.Add(new Rect2D(
                        minX + x * cell,
                        minX + (x + w) * cell,
                        minZ + z * cell,
                        minZ + (z + h) * cell
                    ));
                }
            }

            return rects;
        }

        private static void BuildFramingAndColumns(
            BuildingArchitecturalBlueprint bp,
            Transform bTr,
            List<Rect2D> slabs,
            bool[,] solid,
            float minX,
            float minZ,
            float cell,
            int nx,
            int nz,
            MeshGeomBuilder steel)
        {
            // Offset underside beams 2mm below deck slab underside to prevent Z-fighting
            float slabBottomY = bp.DeckElevationY - bp.SlabThickness;
            float beamTopY = slabBottomY - 0.002f;
            float beamH = bp.JoistDepth; // 0.22m
            float beamCenterY = beamTopY - beamH * 0.5f;

            Color aoBeam = new Color(0.66f, 0.66f, 0.66f, 1f);
            Color aoLight = new Color(0.92f, 0.92f, 0.92f, 1f);

            var columnCandidates = new List<Vector2>();

            // Build structural I-beam rim girders + transverse joists (~2.4m spacing) under every slab
            for (int s = 0; s < slabs.Count; s++)
            {
                Rect2D r = slabs[s];
                if (r.Width < 0.45f || r.Depth < 0.45f) continue;

                // Perimeter girder beams inset slightly inside slab edges
                float inset = 0.09f;
                float gx0 = r.MinX + inset;
                float gx1 = r.MaxX - inset;
                float gz0 = r.MinZ + inset;
                float gz1 = r.MaxZ - inset;

                if (gx1 > gx0 + 0.25f && gz1 > gz0 + 0.25f)
                {
                    AddHProfileIBeam(steel, new Vector3(gx0, beamCenterY, gz0), new Vector3(gx1, beamCenterY, gz0), 0.14f, beamH, aoBeam);
                    AddHProfileIBeam(steel, new Vector3(gx0, beamCenterY, gz1), new Vector3(gx1, beamCenterY, gz1), 0.14f, beamH, aoBeam);
                    AddHProfileIBeam(steel, new Vector3(gx0, beamCenterY, gz0), new Vector3(gx0, beamCenterY, gz1), 0.14f, beamH, aoBeam);
                    AddHProfileIBeam(steel, new Vector3(gx1, beamCenterY, gz0), new Vector3(gx1, beamCenterY, gz1), 0.14f, beamH, aoBeam);

                    // Cross-joists every ~2.4m along longer dimension
                    if (r.Width >= r.Depth)
                    {
                        int count = Mathf.Max(1, Mathf.FloorToInt(r.Width / 2.4f));
                        for (int k = 1; k < count; k++)
                        {
                            float jx = Mathf.Lerp(gx0, gx1, (float)k / count);
                            AddHProfileIBeam(steel, new Vector3(jx, beamCenterY, gz0 + 0.08f), new Vector3(jx, beamCenterY, gz1 - 0.08f), 0.10f, beamH * 0.85f, aoBeam);
                        }
                    }
                    else
                    {
                        int count = Mathf.Max(1, Mathf.FloorToInt(r.Depth / 2.4f));
                        for (int k = 1; k < count; k++)
                        {
                            float jz = Mathf.Lerp(gz0, gz1, (float)k / count);
                            AddHProfileIBeam(steel, new Vector3(gx0 + 0.08f, beamCenterY, jz), new Vector3(gx1 - 0.08f, beamCenterY, jz), 0.10f, beamH * 0.85f, aoBeam);
                        }
                    }

                    // Candidate support column corners spaced max ~5m
                    int segX = Mathf.Max(1, Mathf.CeilToInt((gx1 - gx0) / 5.2f));
                    int segZ = Mathf.Max(1, Mathf.CeilToInt((gz1 - gz0) / 5.2f));
                    for (int ix = 0; ix <= segX; ix++)
                    {
                        for (int iz = 0; iz <= segZ; iz++)
                        {
                            // Place columns around perimeter/corners rather than blocking center aisles unnecessarily
                            if (ix > 0 && ix < segX && iz > 0 && iz < segZ) continue;
                            columnCandidates.Add(new Vector2(Mathf.Lerp(gx0, gx1, (float)ix / segX), Mathf.Lerp(gz0, gz1, (float)iz / segZ)));
                        }
                    }
                }
            }

            // De-duplicate columns within 1.8m and verify doorway + stair keep-outs
            var placedCols = new List<Vector2>();
            for (int c = 0; c < columnCandidates.Count; c++)
            {
                Vector2 pt = columnCandidates[c];

                bool tooClose = false;
                for (int p = 0; p < placedCols.Count; p++)
                {
                    if ((placedCols[p] - pt).sqrMagnitude < 2.2f * 2.2f) { tooClose = true; break; }
                }
                if (tooClose) continue;

                // Keep doorways & stair corridor unobstructed
                bool blocked = false;
                for (int d = 0; d < bp.DoorwayKeepOuts.Count; d++)
                {
                    var k = bp.DoorwayKeepOuts[d];
                    if (pt.x >= k.MinXZ.x && pt.x <= k.MaxXZ.x && pt.y >= k.MinXZ.y && pt.y <= k.MaxXZ.y) { blocked = true; break; }
                }
                if (blocked) continue;

                var sv = bp.StairwellVoidRect;
                if (pt.x >= sv.MinX - 0.35f && pt.x <= sv.MaxX + 0.35f && pt.y >= sv.MinZ - 0.35f && pt.y <= sv.MaxZ + 0.35f)
                    continue;

                // For Class B roof overlook sitting atop a building roof, anchor columns to building roof surface instead of punching through roof interior
                float colFootY = bp.GroundFloorY;
                Vector3 rayStartWorld = bTr.TransformPoint(new Vector3(pt.x, beamTopY - 0.1f, pt.y));
                if (Physics.Raycast(rayStartWorld, Vector3.down, out RaycastHit floorHit, 15.0f, ~0, QueryTriggerInteraction.Ignore))
                {
                    float hitLocalY = bTr.InverseTransformPoint(floorHit.point).y;
                    if (hitLocalY < beamTopY - 0.5f)
                        colFootY = hitLocalY;
                }

                float colTopY = beamTopY - 0.02f;
                if (colTopY - colFootY < 0.45f) continue;

                placedCols.Add(pt);

                // Vertical H-column (0.20m x 0.20m) + 0.36x0.36x0.05 baseplate
                AddVerticalHColumn(steel, new Vector3(pt.x, colFootY - 0.05f, pt.y), colTopY, 0.20f, aoBeam, aoLight);
                steel.AddBox(new Vector3(pt.x, colFootY + 0.025f, pt.y), new Vector3(0.36f, 0.05f, 0.36f), aoBeam, aoLight, uvScale: 1f);

                // Diagonal knee-brace gussets under girder beams (only if column tall enough >= 2.2m)
                if (colTopY - colFootY >= 2.2f)
                {
                    Vector3 jct = new Vector3(pt.x, colTopY - 0.08f, pt.y);
                    TryAddKneeBrace(steel, solid, minX, minZ, cell, nx, nz, jct, Vector3.right, aoBeam);
                    TryAddKneeBrace(steel, solid, minX, minZ, cell, nx, nz, jct, Vector3.left, aoBeam);
                    TryAddKneeBrace(steel, solid, minX, minZ, cell, nx, nz, jct, Vector3.forward, aoBeam);
                    TryAddKneeBrace(steel, solid, minX, minZ, cell, nx, nz, jct, Vector3.back, aoBeam);
                }
            }
        }

        private static void TryAddKneeBrace(
            MeshGeomBuilder steel,
            bool[,] solid,
            float minX,
            float minZ,
            float cell,
            int nx,
            int nz,
            Vector3 colTopPt,
            Vector3 dirXZ,
            Color ao)
        {
            Vector3 probe = colTopPt + dirXZ * 0.55f;
            int ix = Mathf.FloorToInt((probe.x - minX) / cell);
            int iz = Mathf.FloorToInt((probe.z - minZ) / cell);
            if (ix < 0 || ix >= nx || iz < 0 || iz >= nz || !solid[ix, iz]) return;

            steel.AddOrientedBeam(colTopPt - Vector3.up * 0.42f, colTopPt + dirXZ * 0.42f, 0.06f, 0.06f, ao, ao, uvScale: 1f);
        }

        private static void AddHProfileIBeam(MeshGeomBuilder b, Vector3 p0, Vector3 p1, float width, float height, Color ao)
        {
            Vector3 delta = p1 - p0;
            float len = delta.magnitude;
            if (len < 0.05f) return;

            float flangeT = 0.024f;
            float webT = 0.022f;
            // Top flange
            b.AddOrientedBeam(p0 + Vector3.up * (height * 0.5f - flangeT * 0.5f), p1 + Vector3.up * (height * 0.5f - flangeT * 0.5f), width, flangeT, ao, ao, uvScale: 0.7f);
            // Bottom flange
            b.AddOrientedBeam(p0 - Vector3.up * (height * 0.5f - flangeT * 0.5f), p1 - Vector3.up * (height * 0.5f - flangeT * 0.5f), width, flangeT, ao, ao, uvScale: 0.7f);
            // Center web
            b.AddOrientedBeam(p0, p1, webT, height - flangeT * 2f, ao * 0.85f, ao * 0.85f, uvScale: 0.7f);
        }

        private static void AddVerticalHColumn(MeshGeomBuilder b, Vector3 basePt, float topY, float size, Color aoBot, Color aoTop)
        {
            float h = topY - basePt.y;
            if (h < 0.1f) return;
            float midY = (basePt.y + topY) * 0.5f;
            float flangeT = 0.028f;
            float webT = 0.024f;

            // Flange -X, Flange +X, Center Web
            b.AddBox(new Vector3(basePt.x - size * 0.5f + flangeT * 0.5f, midY, basePt.z), new Vector3(flangeT, h, size), aoBot, aoTop, 0.75f);
            b.AddBox(new Vector3(basePt.x + size * 0.5f - flangeT * 0.5f, midY, basePt.z), new Vector3(flangeT, h, size), aoBot, aoTop, 0.75f);
            b.AddBox(new Vector3(basePt.x, midY, basePt.z), new Vector3(size - flangeT * 2f, h, webT), aoBot * 0.85f, aoTop * 0.85f, 0.75f);
        }

        private static void BuildGuardrailsAndToeBoards(
            BuildingArchitecturalBlueprint bp,
            List<Rect2D> slabs,
            bool[,] solid,
            float minX,
            float minZ,
            float cell,
            int nx,
            int nz,
            MeshGeomBuilder steel,
            List<(Vector3 center, Vector3 size)> outBarrierColliders)
        {
            float topY = bp.DeckElevationY;
            Color ao = new Color(0.88f, 0.88f, 0.88f, 1f);

            bool IsCellSolid(int ix, int iz) => ix >= 0 && ix < nx && iz >= 0 && iz < nz && solid[ix, iz];

            bool IsBlockedFromRail(float x, float z)
            {
                // Keep open at stair-top arrival throat!
                Vector2 top2 = new Vector2(bp.StairTopLocal.x, bp.StairTopLocal.z);
                Vector2 dir2 = new Vector2(bp.StairDirectionLocal.x, bp.StairDirectionLocal.z);
                Vector2 perp2 = new Vector2(-dir2.y, dir2.x);
                Vector2 rel = new Vector2(x, z) - top2;
                float along = Vector2.Dot(rel, dir2);
                float across = Mathf.Abs(Vector2.Dot(rel, perp2));
                if (along >= -0.55f && along <= 0.75f && across <= bp.StairWidth * 0.62f)
                    return true;

                // On Class A interior decks, skip guardrails flush against exterior brick walls!
                if (bp.ArchitectureClass == BuildingArchitectureClass.ClassA_InteriorMezzanine)
                {
                    if (Mathf.Abs(x - bp.SafeInteriorRect.MinX) < 0.30f ||
                        Mathf.Abs(x - bp.SafeInteriorRect.MaxX) < 0.30f ||
                        Mathf.Abs(z - bp.SafeInteriorRect.MinZ) < 0.30f ||
                        Mathf.Abs(z - bp.SafeInteriorRect.MaxZ) < 0.30f)
                        return true;
                }
                return false;
            }

            void EmitRailSegment(Vector3 p0, Vector3 p1, bool alongX)
            {
                float length = Vector3.Distance(p0, p1);
                if (length < 0.45f) return;

                Vector3 mid = (p0 + p1) * 0.5f;
                // Toe-board (kick-plate 0.12m high) sitting +2mm on top of slab
                Vector3 toeSize = alongX ? new Vector3(length, 0.12f, 0.025f) : new Vector3(0.025f, 0.12f, length);
                steel.AddBox(new Vector3(mid.x, topY + 0.062f, mid.z), toeSize, ao * 0.8f, ao, 1f);

                // Top rail (1.05m) & Mid rail (0.54m)
                Vector3 railSize = alongX ? new Vector3(length, 0.045f, 0.045f) : new Vector3(0.045f, 0.045f, length);
                steel.AddBox(new Vector3(mid.x, topY + 1.05f, mid.z), railSize, ao, ao, 1f);
                steel.AddBox(new Vector3(mid.x, topY + 0.54f, mid.z), railSize * 0.85f, ao * 0.9f, ao * 0.9f, 1f);

                // Vertical stanchions every <= 1.5m
                int posts = Mathf.Max(2, Mathf.CeilToInt(length / 1.50f) + 1);
                for (int i = 0; i < posts; i++)
                {
                    Vector3 pt = Vector3.Lerp(p0, p1, (float)i / (posts - 1));
                    steel.AddBox(new Vector3(pt.x, topY + 0.535f, pt.z), new Vector3(0.05f, 1.06f, 0.05f), ao * 0.8f, ao, 1f);
                }

                // Invisible safety rail barrier collider
                Vector3 barSize = alongX ? new Vector3(length, 1.10f, 0.08f) : new Vector3(0.08f, 1.10f, length);
                outBarrierColliders.Add((new Vector3(mid.x, topY + 0.55f, mid.z), barSize));
            }

            // Scan exposed horizontal runs (+Z / -Z faces)
            for (int iz = 0; iz < nz; iz++)
            {
                for (int sideSign = -1; sideSign <= 1; sideSign += 2)
                {
                    float edgeZ = minZ + (sideSign > 0 ? (iz + 1) * cell - 0.03f : iz * cell + 0.03f);
                    int ix = 0;
                    while (ix < nx)
                    {
                        bool exposed = IsCellSolid(ix, iz) && !IsCellSolid(ix, iz + sideSign) && !IsBlockedFromRail(minX + (ix + 0.5f) * cell, edgeZ);
                        if (!exposed) { ix++; continue; }

                        int start = ix;
                        while (ix < nx && IsCellSolid(ix, iz) && !IsCellSolid(ix, iz + sideSign) && !IsBlockedFromRail(minX + (ix + 0.5f) * cell, edgeZ))
                            ix++;

                        EmitRailSegment(
                            new Vector3(minX + start * cell, topY, edgeZ),
                            new Vector3(minX + ix * cell, topY, edgeZ),
                            alongX: true
                        );
                    }
                }
            }

            // Scan exposed vertical runs (+X / -X faces)
            for (int ix = 0; ix < nx; ix++)
            {
                for (int sideSign = -1; sideSign <= 1; sideSign += 2)
                {
                    float edgeX = minX + (sideSign > 0 ? (ix + 1) * cell - 0.03f : ix * cell + 0.03f);
                    int iz = 0;
                    while (iz < nz)
                    {
                        bool exposed = IsCellSolid(ix, iz) && !IsCellSolid(ix + sideSign, iz) && !IsBlockedFromRail(edgeX, minZ + (iz + 0.5f) * cell);
                        if (!exposed) { iz++; continue; }

                        int start = iz;
                        while (iz < nz && IsCellSolid(ix, iz) && !IsCellSolid(ix + sideSign, iz) && !IsBlockedFromRail(edgeX, minZ + (iz + 0.5f) * cell))
                            iz++;

                        EmitRailSegment(
                            new Vector3(edgeX, topY, minZ + start * cell),
                            new Vector3(edgeX, topY, minZ + iz * cell),
                            alongX: false
                        );
                    }
                }
            }
        }

        private static void BuildClassBWeatherCanopy(
            BuildingArchitecturalBlueprint bp,
            string safeName,
            List<Rect2D> slabs,
            Transform parent,
            MeshGeomBuilder steel,
            Material steelMat,
            List<GloveTightCollider.BoundColliderEntry> boundColliders)
        {
            if (slabs.Count == 0) return;

            // Canopy spans main largest Class B platform at +2.65m clear overhead so players remain covered from Heatwave & Monsoon Rain
            Rect2D main = slabs[0];
            for (int i = 1; i < slabs.Count; i++)
                if (slabs[i].Area > main.Area) main = slabs[i];

            float canopyY = bp.DeckElevationY + 2.65f;
            float overhang = 0.28f;
            float cMinX = main.MinX - overhang, cMaxX = main.MaxX + overhang;
            float cMinZ = main.MinZ - overhang, cMaxZ = main.MaxZ + overhang;
            Color ao = new Color(0.75f, 0.75f, 0.75f, 1f);

            // Corner/intermediate steel roof posts rising from deck surface
            int zPosts = Mathf.Max(2, Mathf.CeilToInt(main.Depth / 4.5f) + 1);
            for (int k = 0; k < zPosts; k++)
            {
                float pz = Mathf.Lerp(main.MinZ + 0.14f, main.MaxZ - 0.14f, (float)k / (zPosts - 1));
                float pxL = main.MinX + 0.14f;
                float pxR = main.MaxX - 0.14f;
                steel.AddBox(new Vector3(pxL, bp.DeckElevationY + 1.32f, pz), new Vector3(0.11f, 2.65f, 0.11f), ao, Color.white, 1f);
                steel.AddBox(new Vector3(pxR, bp.DeckElevationY + 1.32f, pz), new Vector3(0.11f, 2.65f, 0.11f), ao, Color.white, 1f);
                // Transverse steel roof truss purlin
                AddHProfileIBeam(steel, new Vector3(cMinX, canopyY - 0.10f, pz), new Vector3(cMaxX, canopyY - 0.10f), 0.10f, 0.16f, ao);
            }

            // Dedicated roof/canopy mesh named with "Canopy_Roof" so ShadeZoneBuilding.VerifyOverheadCover & burn collapse detect it automatically
            var roofB = new MeshGeomBuilder();
            roofB.AddBox(
                new Vector3((cMinX + cMaxX) * 0.5f, canopyY + 0.04f, (cMinZ + cMaxZ) * 0.5f),
                new Vector3(cMaxX - cMinX, 0.10f, cMaxZ - cMinZ),
                ao, Color.white, uvScale: 0.45f
            );

            Mesh roofMesh = roofB.BuildAndSaveMeshAsset($"{safeName}_CanopyRoof", $"{MeshOutDir}/{safeName}_CanopyRoof.asset");
            if (roofMesh != null)
            {
                var canopyGo = CreateSubMeshObject("ClassB_WeatherCanopy_Roof", parent, roofMesh, steelMat, addMeshCollider: true);
                boundColliders.Add(new GloveTightCollider.BoundColliderEntry
                {
                    Collider = canopyGo.GetComponent<MeshCollider>(),
                    VisualMesh = roofMesh
                });
            }
        }

        private static void BuildErgonomicStaircase(
            BuildingArchitecturalBlueprint bp,
            Transform bTr,
            MeshGeomBuilder treadB,
            MeshGeomBuilder stringerB,
            MeshGeomBuilder rampColB)
        {
            Vector3 pStart = bp.StairStartLocal;
            Vector3 pTop = bp.StairTopLocal;

            // Ground check under stair entry on sloped terrain so first step never floats
            Vector3 wStart = bTr.TransformPoint(pStart + Vector3.up * 0.8f);
            if (Physics.Raycast(wStart, Vector3.down, out RaycastHit gh, 4.0f, ~0, QueryTriggerInteraction.Ignore))
            {
                pStart.y = bTr.InverseTransformPoint(gh.point).y;
            }

            Vector3 flatDelta = new Vector3(pTop.x - pStart.x, 0f, pTop.z - pStart.z);
            float totalRun = flatDelta.magnitude;
            if (totalRun < 1.2f) return;

            Vector3 fwd = flatDelta / totalRun;
            Vector3 right = Vector3.Cross(Vector3.up, fwd).normalized;
            float width = bp.StairWidth; // 1.45m
            float totalRise = Mathf.Max(0.5f, pTop.y - pStart.y);

            if (bp.HasMidLanding && totalRun > 4.2f)
            {
                // Split into Lower Flight + 1.35m Intermediate Landing + Upper Flight
                float landingLen = 1.30f;
                float flightRun = (totalRun - landingLen) * 0.5f;
                float midY = pStart.y + totalRise * 0.5f;

                Vector3 l0End   = pStart + fwd * flightRun; l0End.y = midY;
                Vector3 l1Start = l0End + fwd * landingLen; l1Start.y = midY;

                BuildSingleFlight(pStart, l0End, fwd, right, width, treadB, stringerB, rampColB);

                // Intermediate steel landing platform + 2 supporting legs
                Vector3 landCenter = (l0End + l1Start) * 0.5f;
                Color ao = new Color(0.84f, 0.84f, 0.84f, 1f);
                treadB.AddStairTreadBox(new Vector3(landCenter.x, midY - 0.04f, landCenter.z), fwd, right, width + 0.08f, landingLen + 0.06f, 0.08f, ao);
                rampColB.AddOrientedBeam(l0End - Vector3.up * 0.04f, l1Start - Vector3.up * 0.04f, width + 0.06f, 0.08f, Color.white, Color.white);
                float colH = midY - pStart.y;
                if (colH > 0.3f)
                {
                    stringerB.AddBox(new Vector3(landCenter.x - right.x * (width * 0.45f), pStart.y + colH * 0.5f, landCenter.z - right.z * (width * 0.45f)), new Vector3(0.14f, colH, 0.14f), ao * 0.8f, ao, 1f);
                    stringerB.AddBox(new Vector3(landCenter.x + right.x * (width * 0.45f), pStart.y + colH * 0.5f, landCenter.z + right.z * (width * 0.45f)), new Vector3(0.14f, colH, 0.14f), ao * 0.8f, ao, 1f);
                }

                BuildSingleFlight(l1Start, pTop, fwd, right, width, treadB, stringerB, rampColB);
            }
            else
            {
                BuildSingleFlight(pStart, pTop, fwd, right, width, treadB, stringerB, rampColB);
            }
        }

        private static void BuildSingleFlight(
            Vector3 s,
            Vector3 e,
            Vector3 fwd,
            Vector3 right,
            float width,
            MeshGeomBuilder treadB,
            MeshGeomBuilder stringerB,
            MeshGeomBuilder rampColB)
        {
            float rise = e.y - s.y;
            float run = Vector3.Distance(new Vector3(s.x, 0f, s.z), new Vector3(e.x, 0f, e.z));
            int steps = Mathf.Max(4, Mathf.CeilToInt(rise / 0.175f));
            float stepRise = rise / steps;
            float stepRun = run / steps;
            float treadDepth = stepRun + 0.04f; // slight architectural nosing overhang

            Color aoStair = new Color(0.86f, 0.86f, 0.86f, 1f);

            // Individual non-slip diamond-plate steps
            for (int i = 0; i < steps; i++)
            {
                float frac = (i + 0.5f) / steps;
                Vector3 treadPos = new Vector3(s.x, 0f, s.z) + fwd * (frac * run);
                treadPos.y = s.y + (i + 1) * stepRise - 0.02f; // top surface aligns cleanly along s.y..e.y
                treadB.AddStairTreadBox(treadPos, fwd, right, width, treadDepth, 0.04f, aoStair);
            }

            // Twin angled C-channel steel stringers flanking left & right tread edges
            float halfSpanW = width * 0.5f + 0.035f;
            Vector3 strOff = Vector3.down * 0.14f;
            stringerB.AddOrientedBeam(s - right * halfSpanW + strOff, e - right * halfSpanW + strOff, 0.06f, 0.22f, aoStair * 0.78f, aoStair, 0.8f);
            stringerB.AddOrientedBeam(s + right * halfSpanW + strOff, e + right * halfSpanW + strOff, 0.06f, 0.22f, aoStair * 0.78f, aoStair, 0.8f);

            // Sloped tubular handrails on both sides (1.00m vertical height above step pitch line)
            Vector3 hTop = Vector3.up * 1.00f;
            Vector3 hMid = Vector3.up * 0.52f;
            stringerB.AddOrientedBeam(s - right * halfSpanW + hTop, e - right * halfSpanW + hTop, 0.045f, 0.045f, aoStair, aoStair, 1f);
            stringerB.AddOrientedBeam(s + right * halfSpanW + hTop, e + right * halfSpanW + hTop, 0.045f, 0.045f, aoStair, aoStair, 1f);
            stringerB.AddOrientedBeam(s - right * halfSpanW + hMid, e - right * halfSpanW + hMid, 0.035f, 0.035f, aoStair, aoStair, 1f);
            stringerB.AddOrientedBeam(s + right * halfSpanW + hMid, e + right * halfSpanW + hMid, 0.035f, 0.035f, aoStair, aoStair, 1f);

            int stanchions = Mathf.Max(2, Mathf.CeilToInt(steps / 3f) + 1);
            for (int k = 0; k < stanchions; k++)
            {
                float t = (float)k / (stanchions - 1);
                Vector3 baseL = Vector3.Lerp(s, e, t) - right * halfSpanW;
                Vector3 baseR = Vector3.Lerp(s, e, t) + right * halfSpanW;
                stringerB.AddBox(baseL + Vector3.up * 0.44f, new Vector3(0.045f, 1.12f, 0.045f), aoStair * 0.8f, aoStair, 1f);
                stringerB.AddBox(baseR + Vector3.up * 0.44f, new Vector3(0.045f, 1.12f, 0.045f), aoStair * 0.8f, aoStair, 1f);
            }

            // Flush invisible ~32 deg Smooth Climb Ramp Collider (bottom ofCharacterController glides smoothly with ZERO step snag)
            Vector3 rampStart = s - fwd * (stepRun * 0.35f) - Vector3.up * 0.05f;
            Vector3 rampEnd   = e + fwd * 0.08f - Vector3.up * 0.05f;
            rampColB.AddOrientedBeam(rampStart, rampEnd, width, 0.10f, Color.white, Color.white);
        }

        private static GameObject CreateSubMeshObject(string name, Transform parent, Mesh mesh, Material mat, bool addMeshCollider)
        {
            var go = new GameObject(name);
            go.transform.SetParent(parent, false);
            var mf = go.AddComponent<MeshFilter>();
            mf.sharedMesh = mesh;
            var mr = go.AddComponent<MeshRenderer>();
            mr.sharedMaterial = mat;
            mr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.On;
            mr.receiveShadows = true;

            if (addMeshCollider)
            {
                var mc = go.AddComponent<MeshCollider>();
                mc.sharedMesh = mesh;
                mc.convex = false;
            }
            return go;
        }

        private static void CollectChestCandidatePoints(
            BuildingArchitecturalBlueprint bp,
            Transform bTr,
            bool[,] solid,
            float minX,
            float minZ,
            float cell,
            int nx,
            int nz,
            List<Vector3> outWorldPts)
        {
            var validCells = new List<Vector2>();
            for (int ix = 2; ix < nx - 2; ix++)
            {
                for (int iz = 2; iz < nz - 2; iz++)
                {
                    // Require a full 5x5 cell block (1.25m x 1.25m) of solid deck around chest so zero chests sit on stair lips or drop-offs
                    bool allSolid = true;
                    for (int dx = -2; dx <= 2 && allSolid; dx++)
                        for (int dz = -2; dz <= 2; dz++)
                            if (!solid[ix + dx, iz + dz]) { allSolid = false; break; }
                    if (!allSolid) continue;

                    float lx = minX + (ix + 0.5f) * cell;
                    float lz = minZ + (iz + 0.5f) * cell;
                    Vector2 top2 = new Vector2(bp.StairTopLocal.x, bp.StairTopLocal.z);
                    if ((new Vector2(lx, lz) - top2).sqrMagnitude < 1.6f * 1.6f) continue;

                    validCells.Add(new Vector2(lx, lz));
                }
            }

            if (validCells.Count == 0) return;

            // Pick 1st point near center of validCells, 2nd point furthest >= 3.2m away from 1st
            Vector2 p1 = validCells[validCells.Count / 2];
            outWorldPts.Add(bTr.TransformPoint(new Vector3(p1.x, bp.DeckElevationY, p1.y)));

            Vector2 bestP2 = Vector2.zero;
            float bestDistSq = 3.2f * 3.2f;
            for (int i = 0; i < validCells.Count; i++)
            {
                float dSq = (validCells[i] - p1).sqrMagnitude;
                if (dSq > bestDistSq)
                {
                    bestDistSq = dSq;
                    bestP2 = validCells[i];
                }
            }
            if (bestDistSq > 3.2f * 3.2f && bestP2 != Vector2.zero)
            {
                outWorldPts.Add(bTr.TransformPoint(new Vector3(bestP2.x, bp.DeckElevationY, bestP2.y)));
            }
        }

        private static int SpawnSecondFloorChests(
            BuildingArchitecturalBlueprint bp,
            List<Vector3> worldSpawnPts,
            GameObject insideChestPrefab,
            Material highlightMat,
            Transform chestsRoot,
            ref int runningTotal)
        {
            if (insideChestPrefab == null || worldSpawnPts.Count == 0) return 0;

            int count = 0;
            float[] rots = { 0f, 90f, 180f, 270f };
            LootDistrictType distType = bp.DistrictName == "_Administrative_District"
                ? LootDistrictType.Administrative
                : LootDistrictType.FoodManufacturing;

            for (int i = 0; i < worldSpawnPts.Count; i++)
            {
                Vector3 wp = worldSpawnPts[i];
                // Snap flush onto newly generated deck collider
                if (Physics.Raycast(wp + Vector3.up * 0.6f, Vector3.down, out RaycastHit hit, 1.5f, ~0, QueryTriggerInteraction.Ignore))
                {
                    wp = hit.point;
                }

                // Ensure no overhead railing/wall overlap
                Collider[] overlaps = Physics.OverlapBox(wp + Vector3.up * 0.40f, new Vector3(0.32f, 0.25f, 0.32f), Quaternion.identity, ~0, QueryTriggerInteraction.Ignore);
                bool blocked = false;
                for (int k = 0; k < overlaps.Length; k++)
                {
                    if (overlaps[k] != null && !overlaps[k].isTrigger && overlaps[k] != hit.collider)
                    {
                        blocked = true;
                        break;
                    }
                }
                if (blocked) continue;

                runningTotal++;
                count++;
                var chestObj = (GameObject)PrefabUtility.InstantiatePrefab(insideChestPrefab, chestsRoot);
                chestObj.name = $"Inside_Chest_2ndFloor_{runningTotal:00}_{bp.BuildingName}";
                float rotY = rots[(runningTotal + i) % rots.Length];
                chestObj.transform.SetPositionAndRotation(wp, Quaternion.Euler(0f, rotY, 0f));

                var interactable = chestObj.GetComponent<LootContainerInteractable>();
                if (interactable != null)
                {
                    interactable.SetDistrictType(distType);
                    if (highlightMat != null) interactable.SetHighlightOverlayMaterial(highlightMat);
                    EditorUtility.SetDirty(interactable);
                }
                EditorUtility.SetDirty(chestObj);
            }

            return count;
        }

        private static bool UpdateShadeZoneForSecondFloor(BuildingArchitecturalBlueprint bp)
        {
            var shade = bp.BuildingRoot.GetComponent<ShadeZoneBuilding>();
            if (shade == null)
            {
                shade = Undo.AddComponent<ShadeZoneBuilding>(bp.BuildingRoot);
            }

            Transform bTr = bp.BuildingRoot.transform;
            Transform trigTr = bTr.Find("ShadeTriggerVolume");
            GameObject trigGo = trigTr != null ? trigTr.gameObject : new GameObject("ShadeTriggerVolume");
            if (trigTr == null)
            {
                trigGo.transform.SetParent(bTr, false);
                trigGo.layer = 2; // Ignore Raycast
            }
            trigGo.transform.localPosition = Vector3.zero;
            trigGo.transform.localRotation = Quaternion.identity;
            trigGo.transform.localScale = Vector3.one;

            var box = trigGo.GetComponent<BoxCollider>() ?? trigGo.AddComponent<BoxCollider>();
            box.isTrigger = true;

            // Compute expanded trigger covering ground floor AND 2nd floor + Class B overlook canopy cleanly
            float minX = bp.SafeInteriorRect.MinX - 0.15f;
            float maxX = bp.SafeInteriorRect.MaxX + 0.15f;
            float minZ = bp.SafeInteriorRect.MinZ - 0.15f;
            float maxZ = bp.SafeInteriorRect.MaxZ + 0.15f;

            if (bp.ArchitectureClass == BuildingArchitectureClass.ClassB_ExteriorCatwalkOverlook)
            {
                for (int i = 0; i < bp.DeckPlatforms.Count; i++)
                {
                    var d = bp.DeckPlatforms[i];
                    if (d.MinX < minX) minX = d.MinX;
                    if (d.MaxX > maxX) maxX = d.MaxX;
                    if (d.MinZ < minZ) minZ = d.MinZ;
                    if (d.MaxZ > maxZ) maxZ = d.MaxZ;
                }
            }

            float minY = bp.GroundFloorY - 0.35f;
            float maxY = bp.NeedsExteriorWeatherCanopy
                ? Mathf.Max(bp.CeilingSoffitY + 0.5f, bp.DeckElevationY + 2.65f)
                : Mathf.Max(bp.CeilingSoffitY + 0.45f, bp.DeckElevationY + 2.50f);

            box.center = new Vector3((minX + maxX) * 0.5f, (minY + maxY) * 0.5f, (minZ + maxZ) * 0.5f);
            box.size   = new Vector3(Mathf.Max(2f, maxX - minX), Mathf.Max(4.5f, maxY - minY), Mathf.Max(2f, maxZ - minZ));

            var proxy = trigGo.GetComponent<ShadeTriggerProxy>() ?? trigGo.AddComponent<ShadeTriggerProxy>();
            proxy.Bind(shade);
            shade.SetTriggerVolume(box);
            shade.ComputeElevationBounds();

            EditorUtility.SetDirty(box);
            EditorUtility.SetDirty(proxy);
            EditorUtility.SetDirty(shade);
            return true;
        }

        private static string SanitizeFileName(string raw)
        {
            var sb = new StringBuilder(raw.Length);
            for (int i = 0; i < raw.Length; i++)
            {
                char ch = raw[i];
                sb.Append(char.IsLetterOrDigit(ch) || ch == '_' ? ch : '_');
            }
            return sb.ToString();
        }
    }
}
#endif
