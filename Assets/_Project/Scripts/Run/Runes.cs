using System;
using UnityEngine;

namespace RiskOfMagic.Run
{
    /// <summary>Run modifiers bought with soul shards: a handicap for more gold. All nine = hardcore run.</summary>
    public enum RuneType : byte
    {
        // Bit index = saved in profiles: never reorder, only rename or append.
        Iron,       // Fer
        Blood,      // Sang
        War,        // Guerre (warleaders)
        Pestilence, // Pestilence (healing −50 %)
        Crown,      // Couronne
        Hourglass,  // Sablier
        Famine,     // Famine (player max HP −20 %)
        Hunt,       // Traque
        PaleHorse   // Cheval pâle (reapers)
    }

    /// <summary>
    /// Rune table (validated design) and the active runes of the current run. The host's lobby choice is copied to
    /// RunSettings.Runes, then replicated by RunDifficulty; every effect reads the static helpers below.
    /// </summary>
    public static class Runes
    {
        public readonly struct Info
        {
            public readonly string name;
            public readonly string malus;
            /// <summary>Kill gold bonus (0.1 = +10%).</summary>
            public readonly float goldBonus;
            public readonly int price;
            /// <summary>
            /// Estimated difficulty added by the malus alone (0.1 = +10 %), solo / coop (Balance Simulator model:
            /// sqrt(offense × defense) over stages 1-6). Coop differs where knock-downs, wave counts or scaling weigh more.
            /// </summary>
            public readonly float difficultySolo, difficultyCoop;

            public Info(string name, string malus, float goldBonus, int price, float difficultySolo, float difficultyCoop)
            {
                this.name = name;
                this.malus = malus;
                this.goldBonus = goldBonus;
                this.price = price;
                this.difficultySolo = difficultySolo;
                this.difficultyCoop = difficultyCoop;
            }

            public float Difficulty(int players) => players > 1 ? difficultyCoop : difficultySolo;
        }

        public const int Count = 9;
        public const int AllMask = (1 << Count) - 1;

        private static readonly Info[] table =
        {
            new("Rune de Fer", "PV des ennemis +20 %.", 0.05f, 10, 0.10f, 0.10f),
            new("Rune de Sang", "Dégâts des ennemis +20 %.", 0.06f, 15, 0.10f, 0.10f),
            new("Rune de Guerre", "Des chefs de guerre apparaissent (+20 % PV) : les ennemis proches gagnent +30 % de vitesse, de cadence et de dégâts.", 0.06f, 15, 0.10f, 0.10f),
            new("Rune de Pestilence", "Soins et régénération −50 %.", 0.06f, 15, 0.07f, 0.07f),
            new("Rune de la Couronne", "Vagues d'élites deux fois plus fréquentes, et les élites coûtent deux fois moins cher au directeur (plus nombreuses).", 0.075f, 20, 0.03f, 0.20f),
            new("Rune du Sablier", "La difficulté monte 25 % plus vite.", 0.075f, 20, 0.10f, 0.19f),
            new("Rune de Famine", "PV max des joueurs −20 %.", 0.075f, 25, 0.12f, 0.12f),
            new("Rune de la Traque", "Les vagues ne s'essoufflent plus, détection des ennemis +50 %.", 0.075f, 25, 0.02f, 0.13f),
            new("Rune du Cheval pâle", "Un ennemi tué peut invoquer une faucheuse : lente, elle traverse les murs vers vous et tue au contact.", 0.10f, 35, 0.12f, 0.12f)
        };

        public const float IronEnemyHealth = 1.2f;
        public const float BloodEnemyDamage = 1.2f;
        public const float PestilenceHealing = 0.5f;
        public const float CrownEliteChance = 2f;
        /// <summary>Couronne: director cost of elites ×0.5 (×3 instead of ×6): more elites, not just more elite waves.</summary>
        public const float CrownEliteCost = 0.5f;
        public const float HourglassScaling = 1.25f;
        public const float FaminePlayerHealth = 0.8f;
        public const float HuntDetection = 1.5f;

        /// <summary>Every peer, when the run's runes are replicated (stats depending on runes are recalculated).</summary>
        public static event Action Changed;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetStatics() => Changed = null;

        public static Info Get(RuneType rune) => table[(int)rune];

        public static string Name(RuneType rune) => table[(int)rune].name;

        /// <summary>Runes of the current run (replicated). 0 outside a run.</summary>
        public static int ActiveMask => RunDifficulty.Instance != null && RunDifficulty.Instance.IsSpawned ? RunDifficulty.Instance.RuneMask : 0;

        public static bool IsActive(RuneType rune) => (ActiveMask & (1 << (int)rune)) != 0;

        public static bool IsHardcore => (ActiveMask & AllMask) == AllMask;

        public static int CountActive(int mask)
        {
            int count = 0;
            for (int i = 0; i < Count; i++)
                if ((mask & (1 << i)) != 0)
                    count++;
            return count;
        }

        /// <summary>Kill gold multiplier of a rune set (bonuses add up).</summary>
        public static float GoldMultiplier(int mask)
        {
            float bonus = 0f;
            for (int i = 0; i < Count; i++)
                if ((mask & (1 << i)) != 0)
                    bonus += table[i].goldBonus;
            return 1f + bonus;
        }

        public static float CurrentGoldMultiplier => GoldMultiplier(ActiveMask);

        /// <summary>Kill experience gets half of the gold bonus (+64 % gold → +32 % XP).</summary>
        public static float CurrentExperienceMultiplier => 1f + (CurrentGoldMultiplier - 1f) * 0.5f;

        /// <summary>Estimated difficulty multiplier of a rune set (maluses multiply), gold not counted.</summary>
        public static float DifficultyMultiplier(int mask, int players)
        {
            float multiplier = 1f;
            for (int i = 0; i < Count; i++)
                if ((mask & (1 << i)) != 0)
                    multiplier *= 1f + table[i].Difficulty(players);
            return multiplier;
        }

        // ---------------------------------------------------------------- Effects (read where they apply)

        public static float EnemyHealthMultiplier => IsActive(RuneType.Iron) ? IronEnemyHealth : 1f;
        public static float EnemyDamageMultiplier => IsActive(RuneType.Blood) ? BloodEnemyDamage : 1f;
        public static float PlayerHealingMultiplier => IsActive(RuneType.Pestilence) ? PestilenceHealing : 1f;
        public static float EliteChanceMultiplier => IsActive(RuneType.Crown) ? CrownEliteChance : 1f;
        public static float EliteCostMultiplier => IsActive(RuneType.Crown) ? CrownEliteCost : 1f;
        public static float ScalingMultiplier => IsActive(RuneType.Hourglass) ? HourglassScaling : 1f;
        public static float PlayerHealthMultiplier => IsActive(RuneType.Famine) ? FaminePlayerHealth : 1f;
        public static bool NoWaveFade => IsActive(RuneType.Hunt);
        public static float DetectionMultiplier => IsActive(RuneType.Hunt) ? HuntDetection : 1f;
        public static bool Warleaders => IsActive(RuneType.War);
        public static bool Reapers => IsActive(RuneType.PaleHorse);

        internal static void RaiseChanged() => Changed?.Invoke();
    }
}
