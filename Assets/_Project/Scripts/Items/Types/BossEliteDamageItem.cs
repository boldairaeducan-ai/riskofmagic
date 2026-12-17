using RiskOfMagic.Combat;
using RiskOfMagic.Enemies;
using RiskOfMagic.Player;
using UnityEngine;

namespace RiskOfMagic.Items.Types
{
    /// <summary>Bonus damage against bosses and, smaller, against elites (Masse brise-garde). Elite bosses get the boss bonus.</summary>
    [CreateAssetMenu(menuName = "Risk of Magic/Items/Boss Elite Damage", fileName = "Item_BossEliteDamage")]
    public class BossEliteDamageItem : ItemDefinition
    {
        [Min(0f)] public float bossBonusFirstStack = 0.1f;
        [Min(0f)] public float bossBonusPerExtraStack = 0.1f;
        [Min(0f)] public float eliteBonusFirstStack = 0.05f;
        [Min(0f)] public float eliteBonusPerExtraStack = 0.05f;

        public override float ModifyOutgoingDamage(PlayerAvatar owner, Health victim, in DamageInfo info, float amount, int stacks)
        {
            if (victim == null || !victim.TryGetComponent(out EnemyActor enemy))
                return amount;
            if (enemy.IsBoss)
                return amount * (1f + Stacked(bossBonusFirstStack, bossBonusPerExtraStack, stacks));
            if (enemy.IsElite)
                return amount * (1f + Stacked(eliteBonusFirstStack, eliteBonusPerExtraStack, stacks));
            return amount;
        }
    }
}
