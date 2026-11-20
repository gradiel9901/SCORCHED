using UnityEngine;
using UnityEngine.AI;

namespace Scorched.AI
{
    /// <summary>
    /// Registers pre-baked NavMeshData for PVE Map so NavMeshAgent zombies navigate around
    /// hangars, crates, fences, silos, and helideck stairs cleanly without extra packages.
    /// </summary>
    [DisallowMultipleComponent]
    public class PveNavMeshBinder : MonoBehaviour
    {
        [SerializeField] private NavMeshData _navMeshData;
        private NavMeshDataInstance _instance;

        public NavMeshData NavMeshDataAsset
        {
            get => _navMeshData;
            set => _navMeshData = value;
        }

        private void OnEnable()
        {
            RegisterNavMesh();
        }

        private void OnDisable()
        {
            UnregisterNavMesh();
        }

        public void RegisterNavMesh()
        {
            if (_navMeshData == null || _instance.valid) return;
            _instance = NavMesh.AddNavMeshData(_navMeshData);
        }

        public void UnregisterNavMesh()
        {
            if (_instance.valid)
            {
                _instance.Remove();
                _instance = default;
            }
        }
    }
}
