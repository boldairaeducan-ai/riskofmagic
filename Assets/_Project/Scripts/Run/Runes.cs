using System;
using UnityEngine;

namespace RiskOfMagic.Run
{
    /// <summary>Run modifiers bought with soul shards: a handicap for more gold. All nine = hardcore run.</summary>
    public enum RuneType : byte
    {
        Iron,       // Fer
        Blood,      // Sang
        Haste,      // Hâte
        Famine,     // Famine
        Crown,      // Couronne
        Hourglass,  // Sablier
        Glass,      // Verre
        Hunt,       // Traque
        Demise      // Trépas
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

            public Info(string name, string malus, float goldBonus, int price)
            {
                this.name = name;
                this.malus = malus;
                this.goldBonus = goldBonus;
                this.price = price;
            }
        }

        public const int Count = 9;
        public const int AllMask = (1 << Count) - 1;

        private static readonly Info[] table =
        {
            new("Rune de Fer", "PV des ennemis +20 %.", 0.10f, 10),
            new("Rune de Sang", "Dégâts des ennemis +20 %.", 0.12f, 15),
            new("Rune de Hâte", "Vitesse de déplacement et d'attaque des ennemis +15 %.", 0.12f, 15),
            new("Rune de Famine", "Soins et régénération −50 %.", 0.12f, 15),
            new("Rune de la Couronne", "Vagues d'élites deux fois plus fréquentes.", 0.15f, 20),
            new("Rune du Sablier", "La difficulté monte 25 % plus vite.", 0.15f, 20),
            new("Rune de Verre", "PV max des joueurs −20 %.", 0.15f, 25),
            new("Rune de la Traque", "Les vagues ne s'essoufflent plus, détection des ennemis +50 %.", 0.15f, 25),
            new("Rune du Trépas", "Plus de mise à terre en coop, les chutes peuvent tuer.", 0.20f, 35)
        };

        public const float IronEnemyHealth = 1.2f;
        public const float BloodEnemyDamage = 1.2f;
        public const float HasteEnemySpeed = 1.15f;
        public const float FamineHealing = 0.5f;
        public const float CrownEliteChance = 2f;
        public const float HourglassScaling = 1.25f;
        public const float GlassPlayerHealth = 0.8f;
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

        // ---------------------------------------------------------------- Effects (read where they apply)

        public static float EnemyHealthMultiplier => IsActive(RuneType.Iron) ? IronEnemyHealth : 1f;
        public static float EnemyDamageMultiplier => IsActive(RuneType.Blood) ? BloodEnemyDamage : 1f;
        public static float EnemySpeedMultiplier => IsActive(RuneType.Haste) ? HasteEnemySpeed : 1f;
        public static float PlayerHealingMultiplier => IsActive(RuneType.Famine) ? FamineHealing : 1f;
        public static float EliteChanceMultiplier => IsActive(RuneType.Crown) ? CrownEliteChance : 1f;
        public static float ScalingMultiplier => IsActive(RuneType.Hourglass) ? HourglassScaling : 1f;
        public static float PlayerHealthMultiplier => IsActive(RuneType.Glass) ? GlassPlayerHealth : 1f;
        public static bool NoWaveFade => IsActive(RuneType.Hunt);
        public static float DetectionMultiplier => IsActive(RuneType.Hunt) ? HuntDetection : 1f;
        public static bool NoKnockDown => IsActive(RuneType.Demise);
        public static bool LethalFalls => IsActive(RuneType.Demise);

        internal static void RaiseChanged() => Changed?.Invoke();
    }
}
