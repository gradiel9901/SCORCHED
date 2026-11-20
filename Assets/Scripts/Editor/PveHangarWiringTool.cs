using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;
using Unity.Netcode;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using Scorched.Inventory;
using Scorched.Survival;

namespace Scorched.EditorTools
{
    public static class PveHangarWiringTool
    {
        private const string HighlightMatPath = "Assets/Materials/M_LootHighlightOverlay.mat";
        private const string ExtractionPadPrefabPath = "Assets/Prefabs/Environment/ExtractionPad/ExtractionPad.prefab";
        private const string WiredPadChildName = "ExtractionPad";

        private struct HangarSpec
        {
            public string RootName;
            public LootDistrictType District;
            public int MinActiveGroup;
            public int MaxActiveGroup;
            public int MinPerBay;
            public int MaxPerBay;
        }

        private static readonly HangarSpec[] Specs =
        {
            new HangarSpec
            {
                RootName = "Weaponry hangar",
                District = LootDistrictType.Administrative,
                MinActiveGroup = 6,
                MaxActiveGroup = 10,
                MinPerBay = 3,
                MaxPerBay = 5
            },
            new HangarSpec
            {
                RootName = "Medicine Hangar",
                District = LootDistrictType.Storage,
                MinActiveGroup = 9,
                MaxActiveGroup = 15,
                MinPerBay = 3,
                MaxPerBay = 5
            },
            new HangarSpec
            {
                RootName = "Food Hangar",
                District = LootDistrictType.FoodManufacturing,
                MinActiveGroup = 9,
                MaxActiveGroup = 15,
                MinPerBay = 3,
                MaxPerBay = 5
            },
            new HangarSpec
            {
                RootName = "Water Hangar",
                District = LootDistrictType.WaterManufacturing,
                MinActiveGroup = 9,
                MaxActiveGroup = 15,
                MinPerBay = 3,
                MaxPerBay = 5
            }
        };

        [MenuItem("Tools/SCORCHED/Wire PVE Hangars Loot, Shade & Extraction")]
        public static void WireAll()
        {
            string summary = WireActivePveScene();
            Debug.Log(summary);
        }

        [MenuItem("Tools/SCORCHED/Fix Prefab FileID Collisions in Active Scene")]
        public static void FixPrefabFileIdCollisionsMenu()
        {
            Debug.Log(FixPrefabFileIdCollisionsInActiveScene());
        }

        /// <summary>
        /// Resolves Unity 6 'fidA != fidB' assertions caused by legacy PrefabInstance scene anchors
        /// whose FileID equals an internal target FileID inside their source prefab.
        /// Unpacks only the exact colliding PrefabInstances while preserving all components and references.
        /// </summary>
        public static string FixPrefabFileIdCollisionsInActiveScene()
        {
            Scene scene = SceneManager.GetActiveScene();
            if (!scene.IsValid() || string.IsNullOrEmpty(scene.path) || !File.Exists(scene.path))
            {
                return "ABORT: Active scene has no saved file on disk.";
            }

            if (scene.isDirty)
            {
                EditorSceneManager.SaveScene(scene);
            }

            var collidingPiIds = new HashSet<ulong>();
            string currentPi = null;
            var rePi = new Regex(@"^--- !u!1001 &(\d+)", RegexOptions.Compiled);
            var reTgt = new Regex(@"^\s*- target: \{fileID: (\d+),", RegexOptions.Compiled);
            var reAnyDoc = new Regex(@"^--- !u!", RegexOptions.Compiled);

            foreach (string line in File.ReadLines(scene.path))
            {
                Match mPi = rePi.Match(line);
                if (mPi.Success)
                {
                    currentPi = mPi.Groups[1].Value;
                    continue;
                }

                if (currentPi != null)
                {
                    Match mTgt = reTgt.Match(line);
                    if (mTgt.Success)
                    {
                        if (mTgt.Groups[1].Value == currentPi && ulong.TryParse(currentPi, out ulong parsedId))
                        {
                            collidingPiIds.Add(parsedId);
                            currentPi = null;
                        }
                        continue;
                    }

                    if (reAnyDoc.IsMatch(line))
                    {
                        currentPi = null;
                    }
                }
            }

            if (collidingPiIds.Count == 0)
            {
                return $"OK: Zero colliding PrefabInstance FileIDs found in '{scene.path}'.";
            }

            var toUnpack = new List<GameObject>(collidingPiIds.Count);
            foreach (GameObject go in UnityEngine.Object.FindObjectsByType<GameObject>(FindObjectsInactive.Include))
            {
                if (go == null || !PrefabUtility.IsAnyPrefabInstanceRoot(go)) continue;
                UnityEngine.Object handle = PrefabUtility.GetPrefabInstanceHandle(go);
                if (handle == null) continue;
                ulong piId = GlobalObjectId.GetGlobalObjectIdSlow(handle).targetObjectId;
                if (collidingPiIds.Contains(piId))
                {
                    toUnpack.Add(go);
                }
            }

            for (int i = 0; i < toUnpack.Count; i++)
            {
                PrefabUtility.UnpackPrefabInstance(toUnpack[i], PrefabUnpackMode.Completely, InteractionMode.AutomatedAction);
            }

            EditorSceneManager.MarkSceneDirty(scene);
            EditorSceneManager.SaveScene(scene);
            return $"Fixed Prefab FileID collisions in '{scene.path}': detected={collidingPiIds.Count}, unpacked={toUnpack.Count}.";
        }

        public static string WireActivePveScene()
        {
            Scene scene = SceneManager.GetActiveScene();
            if (!string.Equals(scene.name, "PVE Map", StringComparison.OrdinalIgnoreCase))
            {
                return $"ABORT: Active scene is '{scene.name}', expected 'PVE Map'.";
            }

            Material highlightMat = AssetDatabase.LoadAssetAtPath<Material>(HighlightMatPath);
            if (highlightMat == null)
            {
                return $"ABORT: Missing highlight overlay material at '{HighlightMatPath}'.";
            }

            var sb = new StringBuilder();
            var groups = new List<PveHangarLootDirector.HangarLootGroup>(Specs.Length);
            int nextShadeIndex = 0;
            int totalCandidatesWired = 0;

            for (int s = 0; s < Specs.Length; s++)
            {
                HangarSpec spec = Specs[s];
                GameObject rootGo = GameObject.Find(spec.RootName);
                if (rootGo == null)
                {
                    sb.AppendLine($"WARN: Hangar root '{spec.RootName}' not found.");
                    continue;
                }

                var group = new PveHangarLootDirector.HangarLootGroup
                {
                    GroupName = spec.RootName,
                    DistrictType = spec.District,
                    MinActiveInGroup = spec.MinActiveGroup,
                    MaxActiveInGroup = spec.MaxActiveGroup,
                    PreferredMinSpacing = 3.5f,
                    Bays = new List<PveHangarLootDirector.HangarBayPool>()
                };

                foreach (Transform bay in rootGo.transform)
                {
                    if (bay == null) continue;

                    Transform shell = FindHangarShell(bay);
                    if (shell == null)
                    {
                        sb.AppendLine($"WARN: No SM_Hangar shell inside '{spec.RootName}/{bay.name}'.");
                        continue;
                    }

                    Bounds shellBounds = ComputeRendererBounds(shell.gameObject);
                    ResolveInteriorFloorAndRoof(shellBounds, out float floorY, out float roofY);

                    WireShadeZone(bay.gameObject, spec.RootName, bay.name, shellBounds, floorY, roofY, nextShadeIndex++);

                    List<LootContainerInteractable> bayCandidates = WireBayLootCandidates(
                        bay,
                        spec.District,
                        highlightMat,
                        floorY,
                        maxCandidates: 12);

                    totalCandidatesWired += bayCandidates.Count;
                    group.Bays.Add(new PveHangarLootDirector.HangarBayPool
                    {
                        BayName = bay.name,
                        MinActiveInBay = spec.MinPerBay,
                        MaxActiveInBay = spec.MaxPerBay,
                        Candidates = bayCandidates
                    });

                    sb.AppendLine($"  Wired {spec.RootName}/{bay.name}: shadeIndex={nextShadeIndex - 1}, district={spec.District}, candidates={bayCandidates.Count}, floorY={floorY:F2}, roofY={roofY:F2}");
                }

                groups.Add(group);
            }

            GameObject managers = GameObject.Find("[SCORCHED_Managers]");
            if (managers != null)
            {
                var director = managers.GetComponent<PveHangarLootDirector>();
                if (director == null) director = Undo.AddComponent<PveHangarLootDirector>(managers);
                director.SetHangarGroups(groups);
                EditorUtility.SetDirty(director);
                sb.AppendLine($"Wired PveHangarLootDirector on [SCORCHED_Managers] with {groups.Count} groups ({totalCandidatesWired} total candidates).");
            }
            else
            {
                sb.AppendLine("WARN: [SCORCHED_Managers] not found in PVE Map.");
            }

            string padResult = WireExtractionPad();
            sb.AppendLine(padResult);

            EditorSceneManager.MarkSceneDirty(scene);
            EditorSceneManager.SaveScene(scene);
            sb.AppendLine($"Saved scene '{scene.path}'.");

            return sb.ToString();
        }

        private static Transform FindHangarShell(Transform bay)
        {
            foreach (Transform child in bay)
            {
                if (child == null) continue;
                string lower = child.name.ToLowerInvariant();
                if (lower.StartsWith("sm_hangar"))
                {
                    return child;
                }
            }
            return null;
        }

        private static Bounds ComputeRendererBounds(GameObject root)
        {
            var renderers = root.GetComponentsInChildren<MeshRenderer>(true);
            Bounds b = new Bounds(root.transform.position, Vector3.zero);
            bool any = false;
            for (int i = 0; i < renderers.Length; i++)
            {
                if (renderers[i] == null) continue;
                if (!any) { b = renderers[i].bounds; any = true; }
                else b.Encapsulate(renderers[i].bounds);
            }
            return b;
        }

        private static void ResolveInteriorFloorAndRoof(Bounds shellBounds, out float floorY, out float roofY)
        {
            Vector3 probe = shellBounds.center;
            floorY = shellBounds.min.y + 1.0f;
            roofY = shellBounds.max.y - 0.85f;

            if (Physics.Raycast(probe, Vector3.down, out RaycastHit downHit, 25f, ~0, QueryTriggerInteraction.Ignore))
            {
                floorY = downHit.point.y;
            }
            if (Physics.Raycast(probe, Vector3.up, out RaycastHit upHit, 25f, ~0, QueryTriggerInteraction.Ignore))
            {
                roofY = upHit.point.y;
            }
        }

        private static void WireShadeZone(
            GameObject bayGo,
            string hangarGroupName,
            string bayName,
            Bounds shellBounds,
            float floorY,
            float roofY,
            int shadeIndex)
        {
            var shade = bayGo.GetComponent<ShadeZoneBuilding>();
            if (shade == null) shade = bayGo.AddComponent<ShadeZoneBuilding>();

            SerializedObject so = new SerializedObject(shade);
            so.FindProperty("_shadeIndex").intValue = shadeIndex;
            so.FindProperty("_customDisplayName").stringValue = $"{hangarGroupName} - {bayName}".ToUpperInvariant();
            so.FindProperty("_maxDurability").floatValue = 100f;
            so.ApplyModifiedPropertiesWithoutUndo();

            Transform trigT = bayGo.transform.Find("ShadeTrigger");
            GameObject trigGo = trigT != null ? trigT.gameObject : new GameObject("ShadeTrigger");
            if (trigT == null)
            {
                trigGo.transform.SetParent(bayGo.transform, true);
            }

            // Inset trigger strictly inside hangar shell walls so outside perimeter is never safe zone
            float width = Mathf.Max(12f, shellBounds.size.x - 2.6f);
            float depth = Mathf.Max(12f, shellBounds.size.z - 2.6f);
            float height = Mathf.Max(6f, (roofY - floorY) - 0.1f);
            Vector3 worldCenter = new Vector3(shellBounds.center.x, floorY + height * 0.5f, shellBounds.center.z);

            trigGo.transform.position = worldCenter;
            trigGo.transform.rotation = Quaternion.identity;
            trigGo.transform.localScale = Vector3.one;

            BoxCollider box = trigGo.GetComponent<BoxCollider>();
            if (box == null) box = trigGo.AddComponent<BoxCollider>();
            box.isTrigger = true;
            box.center = Vector3.zero;
            box.size = new Vector3(width, height, depth);

            var proxy = trigGo.GetComponent<ShadeTriggerProxy>();
            if (proxy == null) proxy = trigGo.AddComponent<ShadeTriggerProxy>();
            proxy.Bind(shade);

            shade.SetTriggerVolume(box);
            SerializedObject shadeSo = new SerializedObject(shade);
            shadeSo.FindProperty("_triggerVolume").objectReferenceValue = box;
            shadeSo.ApplyModifiedPropertiesWithoutUndo();
            shade.ComputeElevationBounds();

            EditorUtility.SetDirty(trigGo);
            EditorUtility.SetDirty(shade);
        }

        private struct PropCandidate
        {
            public GameObject Go;
            public Vector3 Center;
            public int Category; // 0=Container, 1=CrateStack, 2=MissilePallet, 3=BarrelStack, 4=Pallet
        }

        private static List<LootContainerInteractable> WireBayLootCandidates(
            Transform bay,
            LootDistrictType district,
            Material highlightMat,
            float floorY,
            int maxCandidates)
        {
            var eligible = new List<PropCandidate>();

            foreach (Transform child in bay)
            {
                if (child == null) continue;
                string lower = child.name.ToLowerInvariant();
                if (lower == "shadetrigger" || lower.StartsWith("sm_hangar")) continue;

                // Clean previous container components so re-running is strictly idempotent
                var oldLoot = child.GetComponent<LootContainerInteractable>();
                if (oldLoot != null)
                {
                    UnityEngine.Object.DestroyImmediate(oldLoot);
                }

                if (!TryClassifyLootProp(lower, out int category)) continue;

                var cols = child.GetComponentsInChildren<Collider>(true);
                bool hasValidCollider = false;
                for (int c = 0; c < cols.Length; c++)
                {
                    if (cols[c] != null && cols[c].enabled && !cols[c].isTrigger)
                    {
                        hasValidCollider = true;
                        break;
                    }
                }
                if (!hasValidCollider) continue;

                Bounds rb = ComputeRendererBounds(child.gameObject);
                // Ground-reachable check: skip upper stacked crates/containers unreachable from floor
                if (rb.min.y > floorY + 0.45f) continue;
                if (Mathf.Max(rb.size.x, rb.size.z) < 0.7f) continue;

                eligible.Add(new PropCandidate
                {
                    Go = child.gameObject,
                    Center = rb.center,
                    Category = category
                });
            }

            // Deterministically pick well-spaced & category-diverse candidates across the bay floor
            eligible.Sort((a, b) => string.CompareOrdinal(a.Go.name, b.Go.name));

            var chosen = new List<PropCandidate>(maxCandidates);
            var usedCats = new HashSet<int>();

            // Pass A: First pick 1 of each category well-spaced >= 3.2m apart
            for (int c = 0; c < 5 && chosen.Count < maxCandidates; c++)
            {
                for (int i = 0; i < eligible.Count; i++)
                {
                    if (eligible[i].Category != c || usedCats.Contains(c)) continue;
                    if (!IsMinSpaced(eligible[i].Center, chosen, 3.2f)) continue;
                    chosen.Add(eligible[i]);
                    usedCats.Add(c);
                    break;
                }
            }

            // Pass B: Fill remaining slots spacing >= 3.2m
            for (int i = 0; i < eligible.Count && chosen.Count < maxCandidates; i++)
            {
                if (ContainsGo(chosen, eligible[i].Go)) continue;
                if (!IsMinSpaced(eligible[i].Center, chosen, 3.2f)) continue;
                chosen.Add(eligible[i]);
            }

            // Pass C: Fill remaining slots spacing >= 2.0m if needed
            for (int i = 0; i < eligible.Count && chosen.Count < maxCandidates; i++)
            {
                if (ContainsGo(chosen, eligible[i].Go)) continue;
                if (!IsMinSpaced(eligible[i].Center, chosen, 2.0f)) continue;
                chosen.Add(eligible[i]);
            }

            var result = new List<LootContainerInteractable>(chosen.Count);
            for (int i = 0; i < chosen.Count; i++)
            {
                GameObject go = chosen[i].Go;
                var netObj = go.GetComponent<NetworkObject>();
                if (netObj == null) netObj = go.AddComponent<NetworkObject>();

                var loot = go.GetComponent<LootContainerInteractable>();
                if (loot == null) loot = go.AddComponent<LootContainerInteractable>();

                SerializedObject so = new SerializedObject(loot);
                so.FindProperty("_containerType").enumValueIndex = (int)LootContainerType.InsideChest;
                so.FindProperty("_districtType").enumValueIndex = (int)district;
                so.FindProperty("_highlightOverlayMaterial").objectReferenceValue = highlightMat;
                so.FindProperty("_matchLootEnabled").boolValue = false;
                so.ApplyModifiedPropertiesWithoutUndo();

                EditorUtility.SetDirty(go);
                EditorUtility.SetDirty(loot);
                result.Add(loot);
            }

            return result;
        }

        private static bool TryClassifyLootProp(string lowerName, out int category)
        {
            if (lowerName.StartsWith("sm_cone") || lowerName.StartsWith("sm_missile_") || lowerName.StartsWith("sm_missile "))
            {
                category = -1;
                return false;
            }
            if (lowerName.StartsWith("sm_container")) { category = 0; return true; }
            if (lowerName.StartsWith("sm_crate_stack")) { category = 1; return true; }
            if (lowerName.StartsWith("sm_missile_pallet")) { category = 2; return true; }
            if (lowerName.StartsWith("sm_barrel_stack")) { category = 3; return true; }
            if (lowerName.StartsWith("sm_pallet")) { category = 4; return true; }
            category = -1;
            return false;
        }

        private static bool IsMinSpaced(Vector3 center, List<PropCandidate> existing, float minSpacing)
        {
            float sq = minSpacing * minSpacing;
            for (int i = 0; i < existing.Count; i++)
            {
                Vector3 d = existing[i].Center - center;
                d.y = 0f;
                if (d.sqrMagnitude < sq) return false;
            }
            return true;
        }

        private static bool ContainsGo(List<PropCandidate> list, GameObject go)
        {
            for (int i = 0; i < list.Count; i++)
            {
                if (list[i].Go == go) return true;
            }
            return false;
        }

        private static string WireExtractionPad()
        {
            GameObject padRoot = GameObject.Find("Extraction pad");
            if (padRoot == null)
            {
                return "WARN: 'Extraction pad' GameObject not found in PVE Map.";
            }

            Transform existing = padRoot.transform.Find(WiredPadChildName);
            if (existing != null)
            {
                UnityEngine.Object.DestroyImmediate(existing.gameObject);
            }

            Bounds deckBounds = ComputeRendererBounds(padRoot);
            Vector3 probeTop = new Vector3(deckBounds.center.x, deckBounds.max.y + 5f, deckBounds.center.z);
            float surfaceY = -6.36f;
            if (Physics.Raycast(probeTop, Vector3.down, out RaycastHit hit, 20f, ~0, QueryTriggerInteraction.Ignore))
            {
                surfaceY = hit.point.y;
            }

            GameObject prefab = AssetDatabase.LoadAssetAtPath<GameObject>(ExtractionPadPrefabPath);
            if (prefab == null)
            {
                return $"WARN: Missing ExtractionPad prefab at '{ExtractionPadPrefabPath}'.";
            }

            GameObject padInstance = (GameObject)PrefabUtility.InstantiatePrefab(prefab, padRoot.transform);
            padInstance.name = WiredPadChildName;
            // Rest cleanly on top of SM_Helideck (surfaceY ~ -6.36, slab thickness ~ 0.05m) without protruding underneath
            padInstance.transform.position = new Vector3(deckBounds.center.x, surfaceY + 0.08f, deckBounds.center.z);
            padInstance.transform.rotation = Quaternion.identity;
            padInstance.transform.localScale = new Vector3(1.65f, 1.25f, 1.65f);

            // Keep PadFoundationSkirt and PadEntryRamp visible on top of the deck, scaled vertically so nothing pokes below the deck slab
            Transform skirt = padInstance.transform.Find("PadFoundationSkirt");
            if (skirt != null)
            {
                skirt.gameObject.SetActive(true);
                skirt.localPosition = new Vector3(0f, 0.08f, 0f);
                skirt.localScale = new Vector3(1f, 0.032f, 1f);
            }

            Transform ramp = padInstance.transform.Find("PadEntryRamp");
            if (ramp != null)
            {
                ramp.gameObject.SetActive(true);
                ramp.localPosition = new Vector3(0f, 0.145f, 0f);
                ramp.localScale = new Vector3(1f, 0.09f, 1f);
            }

            // Disable only the 4 tall under-pad legs (the helideck already stands on its own steel columns)
            string[] disableLegs = { "HydraulicStrut_0", "HydraulicStrut_1", "HydraulicStrut_2", "HydraulicStrut_3" };
            for (int i = 0; i < disableLegs.Length; i++)
            {
                Transform child = padInstance.transform.Find(disableLegs[i]);
                if (child != null) child.gameObject.SetActive(false);
            }

            var interactable = padInstance.GetComponent<ExtractionPadInteractable>();
            if (interactable != null)
            {
                SerializedObject so = new SerializedObject(interactable);
                so.FindProperty("_padId").stringValue = "HELIDECK-ALPHA";
                so.FindProperty("_interactRadius").floatValue = 9.0f;
                so.ApplyModifiedPropertiesWithoutUndo();
                EditorUtility.SetDirty(interactable);
            }

            var box = padInstance.GetComponent<BoxCollider>();
            if (box != null)
            {
                box.isTrigger = true;
                box.center = new Vector3(0f, 1.8f, 0f);
                box.size = new Vector3(11f, 3.6f, 11f);
            }

            EditorUtility.SetDirty(padInstance);
            return $"Wired ExtractionPad on 'Extraction pad' at ({padInstance.transform.position.x:F2}, {padInstance.transform.position.y:F2}, {padInstance.transform.position.z:F2}) surfaceY={surfaceY:F2}.";
        }
    }
}
