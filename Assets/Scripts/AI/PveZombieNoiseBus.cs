using System;
using UnityEngine;

namespace Scorched.AI
{
    /// <summary>
    /// Lightweight spatial audio-stimulus bus used on the authoritative server (or offline)
    /// so player footsteps, sprint landings, and gunshots immediately alert nearby PVE zombies.
    /// </summary>
    public static class PveZombieNoiseBus
    {
        public static event Action<Vector3, float> OnNoiseEmitted;

        public static void EmitNoise(Vector3 worldPosition, float hearingRadius)
        {
            if (hearingRadius <= 0.1f) return;
            OnNoiseEmitted?.Invoke(worldPosition, hearingRadius);
        }
    }
}
