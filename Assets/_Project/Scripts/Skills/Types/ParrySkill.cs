using System.Collections;
using RiskOfMagic.Combat;
using RiskOfMagic.Core;
using RiskOfMagic.Vfx;
using UnityEngine;

namespace RiskOfMagic.Skills.Types
{
    /// <summary>
    /// Parade (channelled): blocks damage while the button is held, up to maxDuration or until the blocked damage reaches
    /// a share of max health, then counter-attacks around the caster for the damage blocked.
    /// castDuration should be >= maxDuration: releasing the button frees the cast lock (SkillController.ReleaseChannel).
    /// </summary>
    [CreateAssetMenu(menuName = "Risk of Magic/Skills/Parry", fileName = "Skill_Parry")]
    public class ParrySkill : SkillDefinition
    {
        [Range(0f, 1f)] public float damageReduction = 1f;
        [Min(0.1f), Tooltip("Longest block (button held).")] public float maxDuration = 5f;
        [Min(0f), Tooltip("Shortest block (quick tap).")] public float minDuration = 0.3f;
        [Min(0.1f), Tooltip("The block ends once the damage blocked reaches this share of max health (3 = 300%).")] public float maxAbsorbedHealthFraction = 3f;

        [Header("Counter-attack")]
        [Min(0.1f)] public float radius = 4f;
        [Min(0f), Tooltip("Counter damage = damage blocked × this.")] public float counterMultiplier = 1f;
        public DamageType damageType = DamageType.Physical;
        [Min(0f)] public float knockbackDistance = 3f;
        [Tooltip("A block that stopped damage fills the caster's Fury.")] public bool fillFuryOnBlock = true;
        public GameObject counterVfx;

        public override void OnOwnerExecute(SkillContext context, in SkillActivation activation)
        {
            base.OnOwnerExecute(context, activation);
            context.Run(WatchRelease(context));
        }

        /// <summary>Owner: ends the block when the button is released.</summary>
        private IEnumerator WatchRelease(SkillContext context)
        {
            int index = context.Controller.IndexOf(this);
            if (index < 0)
                yield break;
            var slot = (SkillSlot)index;
            float start = Time.time;
            yield return null;
            while (Time.time - start < maxDuration && context.Input.IsSkillHeld(slot) && context.Avatar.IsStanding)
                yield return null;
            while (Time.time - start < minDuration)
                yield return null;
            context.Controller.ReleaseChannel(this);
        }

        public override void OnServerExecute(SkillContext context, in SkillActivation activation)
        {
            int index = context.Controller.IndexOf(this);
            if (index < 0)
                return;
            var state = context.Controller.GetSlot((SkillSlot)index);
            state.ChannelReleased = false;
            var health = context.Avatar.Health;
            health.ResetShieldAbsorbed();
            health.AddShield(damageReduction, maxDuration);
            if (context.Avatar.Status != null)
                context.Avatar.Status.Apply(StatusType.Channeling, maxDuration);
            context.Run(Block(context, state));
        }

        private IEnumerator Block(SkillContext context, SkillSlotState state)
        {
            var health = context.Avatar.Health;
            float cap = health.Max * maxAbsorbedHealthFraction;
            float start = Time.time;
            while (Time.time - start < maxDuration && !state.ChannelReleased && health.ShieldAbsorbed < cap && context.Avatar.IsStanding)
                yield return null;

            health.ClearShield();
            var status = context.Avatar.Status;
            if (status != null)
                status.Clear(StatusType.Channeling);
            float absorbed = Mathf.Min(health.ShieldAbsorbed, cap);
            health.ResetShieldAbsorbed();
            if (!context.Avatar.IsStanding || absorbed <= 0f)
                yield break;

            if (fillFuryOnBlock && status != null)
                status.FillFury();
            Vector3 center = context.Transform.position;
            if (counterMultiplier > 0f)
            {
                var info = DamageInfo.Create(absorbed * counterMultiplier, damageType, context.NetworkObject, context.Team, center + Vector3.up, Vector3.zero);
                AreaDamage.Apply(center + Vector3.up, radius, info, context.HitMask);
            }
            SkillUtility.Knockback(context, center, radius, knockbackDistance);
            VfxNetwork.Spawn(counterVfx, center, Quaternion.identity, radius);
        }
    }
}
