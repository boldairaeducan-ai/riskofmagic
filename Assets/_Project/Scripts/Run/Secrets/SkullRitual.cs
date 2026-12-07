using UnityEngine;

namespace RiskOfMagic.Run.Secrets
{
    /// <summary>
    /// Level design: optional, one per map scene, placed where the boss appears (e.g. the top of a ziggurat). Each stage,
    /// the server hides <see cref="skullCount"/> cursed skulls on random RitualSkull SpawnSpots; destroying them all
    /// summons <see cref="bossCard"/> here, and killing it gives each player a Rare item.
    /// </summary>
    public class SkullRitual : MonoBehaviour
    {
        [Range(0f, 1f), Tooltip("Chance that the skulls are present on a given stage.")] public float activeChance = 1f;
        [Min(1)] public int skullCount = 4;
        [Min(1f), Tooltip("Skull health at enemy level 1 (+25% per level).")] public float skullHealth = 250f;
        public SpawnCard bossCard;
        [Min(0.1f)] public float bossHealthMultiplier = 1f;
        [Tooltip("Optional name announced when it appears (defaults to the enemy's name).")] public string bossTitle;

        public static SkullRitual Current { get; private set; }

        private void OnEnable() => Current = this;

        private void OnDisable()
        {
            if (Current == this)
                Current = null;
        }
    }
}
