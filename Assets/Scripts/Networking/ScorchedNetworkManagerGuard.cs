using Unity.Netcode;
using UnityEngine;

namespace Scorched.Networking
{
    /// <summary>
    /// Strict singleton guard executed before NetworkManager.Awake() so transitioning between
    /// MainMenu.unity (Build Index 0) and Level 0 - Test Environment.unity (Build Index 1)
    /// never creates a duplicate NetworkManager conflict.
    /// </summary>
    [DefaultExecutionOrder(-1000)]
    [DisallowMultipleComponent]
    public class ScorchedNetworkManagerGuard : MonoBehaviour
    {
        private void Awake()
        {
            var nm = GetComponent<NetworkManager>();
            if (NetworkManager.Singleton != null && NetworkManager.Singleton != nm)
            {
                DestroyImmediate(gameObject); // Prevents duplicate NetworkManager conflict when loading Level 0!
                return;
            }
        }
    }
}
