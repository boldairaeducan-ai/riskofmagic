namespace RiskOfMagic.Enemies
{
    /// <summary>How an enemy appears when spawned by a wave, an event or a summon (EnemySpawnAnimation).</summary>
    public enum EnemySpawnStyle : byte
    {
        /// <summary>No animation.</summary>
        Instant,
        /// <summary>Rises out of the ground (ghoul, skeleton, thorn root).</summary>
        Emerge,
        /// <summary>Quick rise out of a shadow pool (assassin).</summary>
        ShadowPool,
        /// <summary>Grows out of a mist portal (wolf, ogre).</summary>
        Mist,
        /// <summary>Drops from above on a thread (spider).</summary>
        Descend,
        /// <summary>Stretches up inside a flame column (pyromancer).</summary>
        FlamePillar
    }
}
