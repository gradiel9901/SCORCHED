using UnityEngine;
using Scorched.Combat;

namespace Scorched.AI
{
    public enum ZombieHitZone : byte
    {
        Body = 0,
        Head = 1,
        Limb = 2
    }

    /// <summary>
    /// Anatomical hitbox collider mounted on Zombie skeleton bones.
    /// Implements IDamageable so bullets, ballistics, and combat knives strike zombies natively.
    /// </summary>
    [DisallowMultipleComponent]
    public class PveZombieHitbox : MonoBehaviour, IDamageable
    {
        [SerializeField] private ZombieHitZone _zone = ZombieHitZone.Body;
        [SerializeField] private float _damageMultiplier = 1.0f;
        [SerializeField] private PveZombieController _owner;

        public ZombieHitZone Zone => _zone;
        public float DamageMultiplier => _damageMultiplier;
        public PveZombieController Owner => _owner != null ? _owner : (_owner = GetComponentInParent<PveZombieController>(true));

        public void Configure(PveZombieController owner, ZombieHitZone zone, float multiplier)
        {
            _owner = owner;
            _zone = zone;
            _damageMultiplier = multiplier;
        }

        public void ApplyCombatHit(float healthDamage, float hydrationDamage, ulong attackerClientId, Vector3 hitPoint)
        {
            var zombie = Owner;
            if (zombie == null) return;
            zombie.ApplyDamageAuthoritative(healthDamage * _damageMultiplier, _zone == ZombieHitZone.Head, attackerClientId, hitPoint);
        }
    }
}
