using RiskOfMagic.Player;
using UnityEngine;

namespace RiskOfMagic.Items.Types
{
    /// <summary>Heals on kill: flat HP plus a fraction of max health (Croc de loup, ~Monster Tooth).</summary>
    [CreateAssetMenu(menuName = "Risk of Magic/Items/Heal On Kill", fileName = "Item_HealOnKill")]
    public class HealOnKillItem : ItemDefinition
    {
        [Min(0f)] public float healFirstStack = 8f;
        [Min(0f)] public float healPerExtraStack = 6f;
        [Min(0f), Tooltip("Fraction of max health healed (0.02 = 2%).")] public float healFractionFirstStack = 0.02f;
        [Min(0f)] public float healFractionPerExtraStack = 0.02f;

        public override void OnKillServer(PlayerAvatar owner, in ProcEvent proc, int stacks)
            => owner.Health.Heal(Stacked(healFirstStack, healPerExtraStack, stacks)
                                 + owner.Health.Max * Stacked(healFractionFirstStack, healFractionPerExtraStack, stacks));
    }
}
