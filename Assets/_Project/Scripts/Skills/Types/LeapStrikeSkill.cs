using System.Collections;
using System.Collections.Generic;
using RiskOfMagic.Combat;
using RiskOfMagic.Vfx;
using UnityEngine;

namespace RiskOfMagic.Skills.Types
{
    /// <summary>
    /// Bond d'exécution: leaps (owner-authoritative arc) onto the aimed enemy, then strikes it and the enemies around the
    /// landing point. Consumes the caster's Fury: more damage per stack. Cannot be cast without a target in range.
    /// </summary>
    [CreateAssetMenu(menuName = "Risk of Magic/Skills/Leap Strike", fileName = "Skill_LeapStrike")]
    public class LeapStrikeSkill : SkillDefinition
    {
        [Header("Leap")]
        [Min(1f)] public float range = 20f;
        [Min(0.5f)] public float aimTolerance = 3f;
        [Min(0f), Tooltip("Lands this far in front of the target.")] public float landingOffset = 1.5f;
        [Min(1f), Tooltip("Horizontal speed of the leap (m/s); the flight time is clamped below.")] public float leapSpeed = 30f;
        [Min(0.1f)] public float minFlightTime = 0.3f;
        [Min(0.1f)] public float maxFlightTime = 0.7f;

        [Header("Damage")]
        public DamageType damageType = DamageType.Physical;
        [Min(0f), Tooltip("On the target.")] public float damageCoefficient = 4f;
        [Min(0f), Tooltip("On the other enemies around the landing point.")] public float areaCoefficient = 1.5f;
        [Min(0f)] public float areaRadius = 3f;
        [Min(0f), Tooltip("Damage bonus per Fury stack consumed (0.1 = +10%).")] public float damageBonusPerFury = 0.1f;
        [Min(0f)] public float knockbackDistance;
        public GameObject landingVfx;

        public override float MaxRange => range;

        public override bool CanActivate(SkillContext context, SkillSlotState state)
            => SkillUtility.FindAimedHostile(context, AimPoint(context), range, aimTolerance) != null;

        public override void PrepareActivation(SkillContext context, SkillSlotState state, ref SkillActivation activation)
        {
            var target = SkillUtility.FindAimedHostile(context, activation.Target, range, aimTolerance);
            activation.Origin = context.Transform.position;
            if (target == null)
            {
                activation.Target = activation.Origin;
                return;
            }
            Vector3 toTarget = Vector3.ProjectOnPlane(target.transform.position - activation.Origin, Vector3.up);
            float distance = toTarget.magnitude;
            Vector3 flat = distance > 0.01f ? toTarget / distance : context.Transform.forward;
            Vector3 landing = activation.Origin + flat * Mathf.Max(0f, distance - landingOffset);
            landing.y = target.transform.position.y;
            activation.Target = context.ProjectToGround(landing + Vector3.up, 6f);
            activation.Direction = flat;
            if (target.TryGetComponent(out Unity.Netcode.NetworkObject networkObject))
                activation.TargetIds = new[] { networkObject.NetworkObjectId };
        }

        public override void OnOwnerExecute(SkillContext context, in SkillActivation activation)
        {
            base.OnOwnerExecute(context, activation);
            Vector3 offset = activation.Target - activation.Origin;
            Vector3 flat = Vector3.ProjectOnPlane(offset, Vector3.up);
            float time = FlightTime(activation);
            float gravity = context.Motor.Config != null ? context.Motor.Config.gravity : 20f;
            // Ballistic arc reaching the landing point after `time` (dash keeps the horizontal speed, gravity acts on y).
            float vertical = (offset.y + 0.5f * gravity * time * time) / time;
            context.Motor.Dash(flat / time + Vector3.up * vertical, time, ignoreGravity: false);
        }

        public override void OnServerExecute(SkillContext context, in SkillActivation activation)
        {
            int fury = context.Avatar.Status != null ? context.Avatar.Status.ConsumeFury() : 0;
            ulong targetId = activation.TargetIds != null && activation.TargetIds.Length > 0 ? activation.TargetIds[0] : ulong.MaxValue;
            context.Run(Strike(context, activation.Target, targetId, FlightTime(activation), 1f + fury * damageBonusPerFury));
        }

        private IEnumerator Strike(SkillContext context, Vector3 landing, ulong targetId, float delay, float multiplier)
        {
            yield return new WaitForSeconds(delay);
            if (!context.Avatar.IsAlive)
                yield break;

            var alreadyHit = new HashSet<Health>();
            var spawned = context.Controller.NetworkManager.SpawnManager.SpawnedObjects;
            if (spawned.TryGetValue(targetId, out var targetObject) && targetObject != null && targetObject.TryGetComponent(out Health target)
                && target.IsAlive && target.Team != context.Team
                && (target.transform.position - context.Transform.position).sqrMagnitude <= (range + 5f) * (range + 5f))
            {
                var info = context.CreateDamage(damageCoefficient * multiplier, damageType, TargetFinder.Center(target), Vector3.down);
                target.ApplyDamage(info);
                alreadyHit.Add(target);
            }
            if (areaCoefficient > 0f && areaRadius > 0f)
                context.DamageArea(landing + Vector3.up * 0.5f, areaRadius, areaCoefficient * multiplier, damageType, alreadyHit);
            SkillUtility.Knockback(context, landing, areaRadius, knockbackDistance);
            VfxNetwork.Spawn(landingVfx, landing, Quaternion.identity, Mathf.Max(1f, areaRadius));
        }

        private float FlightTime(in SkillActivation activation)
        {
            float distance = Vector3.ProjectOnPlane(activation.Target - activation.Origin, Vector3.up).magnitude;
            return Mathf.Clamp(distance / leapSpeed, minFlightTime, maxFlightTime);
        }

        private static Vector3 AimPoint(SkillContext context)
        {
            Ray aim = context.Look.AimRay;
            return Physics.Raycast(aim, out var hit, 60f, context.HitMask, QueryTriggerInteraction.Ignore) && !context.IsSelf(hit.collider)
                ? hit.point
                : aim.GetPoint(20f);
        }
    }
}
