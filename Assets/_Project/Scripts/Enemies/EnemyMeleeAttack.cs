using System.Collections;
using RiskOfMagic.Combat;
using RiskOfMagic.Player;
using UnityEngine;

namespace RiskOfMagic.Enemies
{
    public class EnemyMeleeAttack : EnemyAttack
    {
        private MeleeAttackData D => data as MeleeAttackData ?? (MeleeAttackData)(data = ScriptableObject.CreateInstance<MeleeAttackData>());

        private float damage => D.damage;
        private DamageType damageType => D.damageType;
        private float windup => D.windup;
        public override float WindupTime => D.windup;
        public override float RecoveryTime => D.recovery;
        private float recovery => D.recovery;
        private Vector3 hitOffset => D.hitOffset;
        private float hitRadius => D.hitRadius;
        private LayerMask hitMask => D.hitMask;

        protected override IEnumerator Perform(PlayerAvatar target)
        {
            yield return new WaitForSeconds(windup);
            if (Actor.Health.IsAlive)
            {
                Vector3 center = transform.TransformPoint(hitOffset);
                var info = DamageInfo.Create(damage * Actor.DamageMultiplier, damageType, NetworkObject, Actor.Health.Team, center, transform.forward);
                AreaDamage.Apply(center, hitRadius, info, hitMask);
                if (D.recoilDistance > 0f)
                    yield return Recoil();
            }
            yield return new WaitForSeconds(recovery);
        }

        /// <summary>Jumps back along the NavMesh (ease out), e.g. the archer after a dagger strike.</summary>
        private IEnumerator Recoil()
        {
            var agent = GetComponent<UnityEngine.AI.NavMeshAgent>();
            if (agent == null || !agent.enabled || !agent.isOnNavMesh)
                yield break;
            Vector3 back = -transform.forward;
            back.y = 0f;
            Vector3 displacement = back.normalized * D.recoilDistance;
            Actor.BroadcastCue(EnemyAnimationCue.Dodge);
            Vector3 moved = Vector3.zero;
            for (float t = 0f; t < 1f && Actor.Health.IsAlive;)
            {
                t = Mathf.Min(1f, t + Time.deltaTime / D.recoilDuration);
                Vector3 step = displacement * (1f - (1f - t) * (1f - t)) - moved;
                if (agent.enabled && agent.isOnNavMesh)
                    agent.Move(step);
                moved += step;
                yield return null;
            }
        }

        private void OnDrawGizmosSelected()
        {
            Gizmos.color = Color.red;
            Gizmos.DrawWireSphere(transform.TransformPoint(hitOffset), hitRadius);
        }
    }
}
