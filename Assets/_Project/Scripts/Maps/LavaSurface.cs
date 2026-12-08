using System.Collections.Generic;
using RiskOfMagic.Combat;
using RiskOfMagic.Core;
using RiskOfMagic.Enemies;
using Unity.Netcode;
using UnityEngine;

namespace RiskOfMagic.Maps
{
    /// <summary>
    /// Lava level of a map (lakes, rivers below the walkable ground). A player sinking under it is sent back to safe
    /// ground by FallRecovery (owner) with its fall penalty; an enemy knocked into it dies (server).
    /// The basins under the surface must be excluded from the NavMesh (NavMeshModifierVolume, Not Walkable).
    /// </summary>
    public class LavaSurface : MonoBehaviour
    {
        private static readonly List<LavaSurface> surfaces = new();

        [SerializeField, Tooltip("Half size (x, z) of the lava area around this object.")] private Vector2 halfExtents = new(120f, 120f);
        [SerializeField, Min(0f), Tooltip("Depth under the surface before a body counts as submerged.")] private float sinkDepth = 0.4f;

        private float nextEnemyCheck;

        public static bool IsSubmerged(Vector3 position)
        {
            foreach (var surface in surfaces)
                if (surface.Contains(position))
                    return true;
            return false;
        }

        private bool Contains(Vector3 position)
        {
            Vector3 local = position - transform.position;
            return local.y < -sinkDepth && local.y > -30f && Mathf.Abs(local.x) <= halfExtents.x && Mathf.Abs(local.z) <= halfExtents.y;
        }

        private void OnEnable() => surfaces.Add(this);
        private void OnDisable() => surfaces.Remove(this);

        private void Update()
        {
            var manager = NetworkManager.Singleton;
            if (manager == null || !manager.IsServer || Time.time < nextEnemyCheck)
                return;
            nextEnemyCheck = Time.time + 0.5f;
            var enemies = EnemyActor.Active;
            for (int i = enemies.Count - 1; i >= 0; i--)
            {
                var enemy = enemies[i];
                if (enemy == null || enemy.Health == null || !enemy.Health.IsAlive || !Contains(enemy.transform.position))
                    continue;
                enemy.Health.Kill(DamageInfo.Create(1f, DamageType.Fire, null, Team.Neutral, enemy.transform.position, Vector3.up));
            }
        }

        private void OnDrawGizmosSelected()
        {
            Gizmos.color = new Color(1f, 0.35f, 0.05f, 0.6f);
            Gizmos.DrawWireCube(transform.position, new Vector3(halfExtents.x * 2f, 0.05f, halfExtents.y * 2f));
        }
    }
}
