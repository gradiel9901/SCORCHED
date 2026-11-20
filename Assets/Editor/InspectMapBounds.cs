#if UNITY_EDITOR
using UnityEditor;
using UnityEngine;

namespace Scorched.Editor
{
    public static class InspectMapBounds
    {
        [MenuItem("Tools/SCORCHED/QA/Inspect Map Bounds")]
        public static void Inspect()
        {
            var map = GameObject.Find("SCORCHED_Town_Map");
            if (map != null)
            {
                var rends = map.GetComponentsInChildren<Renderer>();
                Bounds b = new Bounds(map.transform.position, Vector3.zero);
                foreach (var r in rends)
                {
                    if (r != null && !(r is ParticleSystemRenderer))
                        b.Encapsulate(r.bounds);
                }
                Debug.Log($"[MAP_BOUNDS] Center: {b.center}, Min: {b.min}, Max: {b.max}, Size: {b.size}");

                // Find street / courtyard open spots
                var shades = Object.FindObjectsByType<Scorched.Survival.ShadeZoneBuilding>(FindObjectsInactive.Exclude);
                Bounds bldgBounds = new Bounds();
                bool bInit = false;
                foreach (var s in shades)
                {
                    if (s != null && s.TriggerVolume != null)
                    {
                        Vector3 c = s.TriggerVolume.transform.TransformPoint(s.TriggerVolume.center);
                        if (!bInit) { bldgBounds = new Bounds(c, Vector3.one); bInit = true; }
                        else bldgBounds.Encapsulate(c);
                    }
                }
                Debug.Log($"[BUILDINGS_BOUNDS] Center: {bldgBounds.center}, Min: {bldgBounds.min}, Max: {bldgBounds.max}, Size: {bldgBounds.size}");
            }
            else
            {
                Debug.Log("[MAP_BOUNDS] SCORCHED_Town_Map not found, searching districts...");
                string[] districtRoots = new string[]
                {
                    "_Administrative_District",
                    "_Manufacturing_District_TL",
                    "_Manufacturing_District_BL",
                    "_Storage_District",
                    "_ShadeCanopies_And_Cover"
                };
                Bounds b = new Bounds(Vector3.zero, Vector3.zero);
                bool init = false;
                foreach (var name in districtRoots)
                {
                    var go = GameObject.Find(name);
                    if (go != null)
                    {
                        var rends = go.GetComponentsInChildren<Renderer>();
                        foreach (var r in rends)
                        {
                            if (r != null && !(r is ParticleSystemRenderer))
                            {
                                if (!init) { b = new Bounds(r.bounds.center, r.bounds.size); init = true; }
                                else b.Encapsulate(r.bounds);
                            }
                        }
                    }
                }
                Debug.Log($"[MAP_BOUNDS_FROM_DISTRICTS] Center: {b.center}, Min: {b.min}, Max: {b.max}, Size: {b.size}");
            }

            // Also check Terrain
            var terrain = Terrain.activeTerrain;
            if (terrain != null)
            {
                Debug.Log($"[TERRAIN_BOUNDS] Pos: {terrain.transform.position}, Size: {terrain.terrainData.size}");
            }

            // Also check ContainerSpawnManager
            var csm = Object.FindAnyObjectByType<Scorched.Inventory.ContainerSpawnManager>();
            if (csm != null)
            {
                Debug.Log($"[CONTAINER_SPAWN_MANAGER] Found in scene: {csm.gameObject.name}");
            }
        }
    }
}
#endif