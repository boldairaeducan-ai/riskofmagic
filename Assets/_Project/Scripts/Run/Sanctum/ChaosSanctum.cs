using UnityEngine;

namespace RiskOfMagic.Run.Sanctum
{
    /// <summary>
    /// Level design, one per map scene, at the center of the boss arena (Chaos Sanctum). The arena is closed by
    /// SanctumBarriers, each held up by a chaos altar spawned on a random SanctumAltarSite of its group. While this exists,
    /// the teleporter is the Sanctuary: no charge, the final boss appears on use and every other enemy is banished, no
    /// enemy spawns until the end of the fight. Altar tuning: ChaosAltarSettings (on the altar prefab).
    /// </summary>
    public class ChaosSanctum : MonoBehaviour
    {
        [Header("Arena")]
        [Min(10f), Tooltip("Radius of the arena (no enemy is placed there while a barrier stands).")] public float arenaRadius = 60f;

        public static ChaosSanctum Current { get; private set; }

        private void OnEnable() => Current = this;

        private void OnDisable()
        {
            if (Current == this)
                Current = null;
        }

        public bool InArena(Vector3 position)
        {
            Vector3 offset = position - transform.position;
            return offset.x * offset.x + offset.z * offset.z <= arenaRadius * arenaRadius;
        }

        /// <summary>Server: no enemy is placed in the closed arena (population, far waves).</summary>
        public static bool BlocksSpawn(Vector3 position)
            => Current != null && SanctumEvent.Instance != null && SanctumEvent.Instance.ArenaClosed && Current.InArena(position);
    }
}
