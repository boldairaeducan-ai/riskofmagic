using RiskOfMagic.Combat;
using RiskOfMagic.Core;
using RiskOfMagic.Enemies;
using RiskOfMagic.Player;
using Unity.Netcode;
using UnityEngine;

namespace RiskOfMagic.Maps
{
    /// <summary>
    /// Level trap on a fixed cycle (fire vent, crushing block, spikes, avalanche): warning → active → idle. The cycle is read from
    /// the server time, so every peer animates it in sync without a NetworkObject; damage is applied by the server to
    /// players and enemies standing in the zone (box in local space), plus an optional push (no damage = push-only trap).
    /// No collider moves: the NavMesh is untouched.
    /// </summary>
    public class PeriodicTrap : MonoBehaviour
    {
        [Header("Cycle (seconds)")]
        [SerializeField, Min(0.5f)] private float period = 4f;
        [SerializeField, Min(0f)] private float phaseOffset;
        [SerializeField, Min(0f)] private float warnDuration = 0.8f;
        [SerializeField, Min(0.05f)] private float activeDuration = 1f;

        [Header("Visuals")]
        [SerializeField, Tooltip("Moved from its rest to its active local position (crusher block, spikes).")] private Transform mover;
        [SerializeField] private Vector3 restLocalPosition;
        [SerializeField] private Vector3 activeLocalPosition;
        [SerializeField, Min(0.01f)] private float strikeTime = 0.15f;
        [SerializeField, Min(0.01f)] private float returnTime = 0.8f;
        [SerializeField, Min(0f), Tooltip("Mover shake during the warning.")] private float warnShake = 0.05f;
        [SerializeField] private GameObject warnVisual;
        [SerializeField] private GameObject activeVisual;

        [Header("Damage (server)")]
        [SerializeField] private Vector3 zoneCenter = new(0f, 1f, 0f);
        [SerializeField] private Vector3 zoneSize = new(3f, 2f, 3f);
        [SerializeField, Range(0f, 1f), Tooltip("Fraction of max health per hit.")] private float damagePercent = 0.1f;
        [SerializeField, Min(0f)] private float flatDamage = 5f;
        [SerializeField, Min(0f), Tooltip("0 = one hit per activation (at the end of the strike), else a hit every interval while active.")]
        private float tickInterval;
        [SerializeField] private DamageType damageType = DamageType.Fire;
        [SerializeField] private bool hitsEnemies = true;
        [SerializeField, Min(0f), Tooltip("Upward push given to the players hit.")] private float playerLaunch;
        [SerializeField, Tooltip("Push given to the players hit, in the trap's local space (avalanche: downslope).")] private Vector3 playerPushLocal;
        [SerializeField, Min(0f), Tooltip("Knockback of the enemies hit along playerPushLocal (metres, along the NavMesh).")] private float enemyPushDistance;

        private long lastStrikeCycle = -1;
        private double nextTick;

        public float Period => period;

        /// <summary>Map hazard clock: server time once connected (same on every peer), else local time.</summary>
        public static double ServerNow()
        {
            var manager = NetworkManager.Singleton;
            return manager != null && manager.IsListening ? manager.ServerTime.Time : Time.timeAsDouble;
        }

        private void Update()
        {
            double time = ServerNow() + phaseOffset;
            long cycle = (long)System.Math.Floor(time / period);
            float phase = (float)(time - cycle * (double)period);
            bool warning = phase < warnDuration;
            bool active = !warning && phase < warnDuration + activeDuration;

            UpdateVisuals(phase, warning, active);

            var manager = NetworkManager.Singleton;
            if (!active || manager == null || !manager.IsServer)
                return;
            if (tickInterval <= 0f)
            {
                if (cycle == lastStrikeCycle || phase < warnDuration + strikeTime)
                    return;
                lastStrikeCycle = cycle;
                Strike();
            }
            else if (Time.timeAsDouble >= nextTick)
            {
                nextTick = Time.timeAsDouble + tickInterval;
                Strike();
            }
        }

        private void UpdateVisuals(float phase, bool warning, bool active)
        {
            if (warnVisual != null && warnVisual.activeSelf != warning)
                warnVisual.SetActive(warning);
            if (activeVisual != null && activeVisual.activeSelf != active)
                activeVisual.SetActive(active);
            if (mover == null)
                return;
            float k;
            if (warning)
                k = 0f;
            else if (active)
                k = Mathf.Clamp01((phase - warnDuration) / strikeTime);
            else
                k = 1f - Mathf.Clamp01((phase - warnDuration - activeDuration) / returnTime);
            Vector3 position = Vector3.Lerp(restLocalPosition, activeLocalPosition, k * k);
            if (warning && warnShake > 0f)
                position += new Vector3(Mathf.Sin(phase * 71f), 0f, Mathf.Cos(phase * 53f)) * warnShake;
            mover.localPosition = position;
        }

        private bool InZone(Vector3 worldPosition)
        {
            Vector3 local = transform.InverseTransformPoint(worldPosition) - zoneCenter;
            Vector3 half = zoneSize * 0.5f;
            return Mathf.Abs(local.x) <= half.x && Mathf.Abs(local.y) <= half.y && Mathf.Abs(local.z) <= half.z;
        }

        private void Strike()
        {
            foreach (var player in PlayerAvatar.All)
            {
                if (player == null || !player.IsStanding || !InZone(player.transform.position + Vector3.up * 0.5f))
                    continue;
                Hit(player.Health, player.transform.position);
                Vector3 push = Vector3.up * playerLaunch + transform.TransformDirection(playerPushLocal);
                if (push.sqrMagnitude > 0.01f)
                    player.PushRpc(push);
            }
            if (!hitsEnemies)
                return;
            Vector3 enemyPush = transform.TransformDirection(playerPushLocal);
            enemyPush.y = 0f;
            enemyPush = enemyPush.sqrMagnitude > 1e-4f ? enemyPush.normalized * enemyPushDistance : Vector3.zero;
            var enemies = EnemyActor.Active;
            for (int i = enemies.Count - 1; i >= 0; i--)
            {
                var enemy = enemies[i];
                if (enemy == null || enemy.Health == null || !enemy.Health.IsAlive || !InZone(enemy.transform.position + Vector3.up * 0.5f))
                    continue;
                Hit(enemy.Health, enemy.transform.position);
                if (enemyPush != Vector3.zero && enemy.TryGetComponent(out EnemyBrain brain))
                    brain.Push(enemyPush, Mathf.Max(0.1f, tickInterval));
            }
        }

        private void Hit(Health health, Vector3 point)
        {
            float amount = health.Max * damagePercent + flatDamage;
            if (amount <= 0f)
                return; // push-only trap (avalanche)
            var info = DamageInfo.Create(amount, damageType, null, Team.Neutral, point, Vector3.up);
            info.ProcCoefficient = 0f;
            health.ApplyDamage(info);
        }

        private void OnDrawGizmos()
        {
            Gizmos.color = new Color(1f, 0.2f, 0.1f, 0.6f);
            Gizmos.matrix = transform.localToWorldMatrix;
            Gizmos.DrawWireCube(zoneCenter, zoneSize);
        }
    }
}
