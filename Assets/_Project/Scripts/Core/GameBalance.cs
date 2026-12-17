using System;
using UnityEngine;

namespace RiskOfMagic.Core
{
    /// <summary>
    /// Global game balance (Resources/GameBalance.asset, created once by the builder, never overwritten): run difficulty,
    /// combat director, player experience, status effects and regular enemy multipliers. Read live by the systems:
    /// changes apply in Play mode. Missing asset = these code defaults.
    /// </summary>
    [CreateAssetMenu(menuName = "Risk of Magic/Game Balance", fileName = "GameBalance")]
    public class GameBalance : ScriptableObject
    {
        public const string ResourcePath = "GameBalance";

        [Serializable]
        public class DifficultyBalance
        {
            public float scalingPerMinute = 0.05f; // x difficulty value (Normal 2, Hard 3): 0.1 / 0.15 per minute, like RoR2
            public float playerFactorPerPlayer = 0.3f;
            public float stageMultiplier = 1.08f;
            [Min(1f), Tooltip("Coefficient at the very start of a run (×player factor): stage 1 starts busy.")] public float startingCoefficient = 1f;
            public float levelStep = 0.33f;
            public int maxEnemyLevel = 99;
            public float hardDirectorCreditMultiplier = 1.3f;
            public float hardDetectionMultiplier = 1.25f;
            [Tooltip("Enemy variety unlocks as if the run were this much further.")] public float hardUnlockMultiplier = 1.2f;
        }

        [Serializable]
        public class DirectorBalance
        {
            public float creditMultiplier = 1f;
            public float startingCredits = 40f;
            [Min(0f), Tooltip("Credits spent on idle enemies at stage start (scaled by sqrt(difficulty coefficient)).")] public float stagePopulationCredits = 110f;
            [Min(0f)] public float populationMinDistanceFromSpawns = 60f;
            [Min(0f)] public float populationMinSpacing = 6f;
            [Tooltip("Outside events, wave enemies know a player immediately instead of waiting for detection.")] public bool wavesHuntPlayers;
            public Vector2 waveInterval = new(8f, 15f);
            [Header("Stage 1 (easier start)")]
            [Min(0f), Tooltip("Stage 1 (first loop): stage population and starting credits multiplier.")] public float firstStageCreditMultiplier = 0.8f;
            [Min(0.1f), Tooltip("Stage 1: wave interval multiplier (1.25 = waves 25% less often).")] public float firstStageWaveIntervalMultiplier = 1.25f;
            [Header("Breather at stage start (no director waves, no credit income; teleporter event excluded)")]
            [Min(0f), Tooltip("Stage 1 (first loop): seconds without director waves.")] public float firstStageGraceSeconds = 45f;
            [Min(0f), Tooltip("Later stages: seconds without director waves.")] public float stageGraceSeconds = 20f;
            [Header("Wave fade-out (pushes players to move on)")]
            [Min(0f), Tooltip("Seconds into the stage before wave credits start to fade (teleporter event excluded).")] public float waveDecayStartSeconds = 240f;
            [Min(0f), Tooltip("Seconds into the stage when the fade reaches its floor.")] public float waveDecayEndSeconds = 480f;
            [Range(0f, 1f), Tooltip("Wave credit multiplier once faded.")] public float waveDecayFloor = 0.15f;
            [Header("Later stages: items held")]
            [Min(0f), Tooltip("From stage 2: stage population and starting credits +X per item held (average per player).")] public float creditsPerItem = 0.03f;
            [Min(1f), Tooltip("Cap of that multiplier.")] public float maxItemCreditMultiplier = 2f;
            [Min(1)] public int maxSpawnsPerWave = 4;
            [Min(1)] public int maxAliveEnemies = 22;
            [Min(0f), Tooltip("Run progress (like SpawnCard.minCoefficient) from which waves can be elite.")] public float eliteMinProgress = 1.5f;
            [Range(0f, 1f), Tooltip("Chance for a wave to be elite (same affix), if the boosted cost is affordable.")] public float eliteWaveChance = 0.35f;
            [Tooltip("Normal waves: distance band to the NEAREST living player.")] public Vector2 farSpawnDistance = new(60f, 120f);
            [Tooltip("Event waves (teleporter): distance band around a random living player.")] public float minSpawnDistance = 12f;
            public float maxSpawnDistance = 40f;
        }

        [Serializable]
        public class PlayerBalance
        {
            [Min(0f), Tooltip("Landing speed (m/s) from which falls hurt. Gravity 30: 22 m/s = a fall of about 8 m.")] public float fallDamageMinSpeed = 22f;
            [Min(0f), Tooltip("Max health lost per m/s above the threshold (0.025 = 2.5%).")] public float fallDamagePerSpeed = 0.025f;
            [Range(0f, 1f), Tooltip("Cap, fraction of max health. Fall damage never kills (at least 1 HP left).")] public float fallDamageMax = 0.5f;
        }

        [Serializable]
        public class ExperienceBalance
        {
            [Min(0f), Tooltip("Experience per point of gold reward.")] public float experiencePerGold = 0.6f;
            [Min(1f), Tooltip("Experience to go from level 1 to 2.")] public float firstLevelExperience = 35f;
            [Min(1.01f), Tooltip("Each level needs this much more experience than the previous one.")] public float levelGrowth = 1.65f;
            [Min(1)] public int maxLevel = 99;
        }

        [Serializable]
        public class StatusBalance
        {
            public float curseDamageDealtMultiplier = 0.5f;
            public float curseSpeedMultiplier = 0.9f;
            public float curseDamageTakenMultiplier = 1.3f;
            public float chillSpeedMultiplier = 0.7f;
            [Tooltip("Bolas (Ensnared): move speed multiplier.")] public float ensnareSpeedMultiplier = 0.5f;
            [Tooltip("Bolas on bosses and elites.")] public float ensnareReducedSpeedMultiplier = 0.75f;
            [Tooltip("Résine collante (Resin): move speed lost per stack.")] public float resinSlowPerStack = 0.1f;
            [Range(0f, 0.9f), Tooltip("Curse on enemies: max health removed for the curse duration (current health too).")] public float curseMaxHealthReduction = 0.1f;
            [Tooltip("Tome sombre (DarkPact): damage bonus.")] public float darkPactDamageBonus = 0.4f;
            [Range(0f, 1f), Tooltip("Tome sombre (DarkPact): share of the damage dealt healed.")] public float darkPactLifesteal = 0.03f;
            [Tooltip("Talisman de frénésie (Frenzy): attack speed per stack.")] public float frenzyAttackSpeedPerStack = 0.1f;
            [Tooltip("Warrior Fury: attack speed per stack.")] public float furyAttackSpeedPerStack = 0.04f;
            [Min(1), Tooltip("Warrior Fury: max stacks.")] public int furyMaxStacks = 10;
            [Min(0.1f), Tooltip("Warrior Fury: every stack is lost after this long without hitting (s).")] public float furyDuration = 4f;
            [Tooltip("Brise-armure (Shattered): damage taken per stack.")] public float shatteredDamageTakenPerStack = 0.03f;
            [Tooltip("Envol de corbeaux: move speed bonus.")] public float ravenFormSpeedBonus = 0.6f;
            public float channelingSpeedMultiplier = 0.5f;
            public float bannerDamageBonus = 0.2f;
            [Tooltip("Bannière de guerre: extra damage bonus per extra stack of the item.")] public float bannerDamageBonusPerExtraStack = 0.1f;
            public float stealthSpeedBonus = 0.3f;
            public float markedDamageTakenMultiplier = 1.5f;
            [Tooltip("Marque de mort: share of the damage the marked target takes dealt to the enemies around it.")] public float markedEchoFraction = 0.3f;
            [Tooltip("Marque de mort: echo radius (m).")] public float markedEchoRadius = 8f;
            public float runeBlessingDamageBonus = 0.3f;
            public float rallyBonus = 0.4f;
            public float warhornBonusPerStack = 0.15f;
        }

        [Serializable]
        public class InteractableCost
        {
            [Tooltip("Generated prefab name (Chest_Small, Chest_Large, Chest_Choice, EquipmentBarrel, HealingShrine, Merchant).")]
            public string name;
            [Min(1)] public int credits = 15;
            [Min(0f), Tooltip("Relative chance to be picked among the affordable ones.")] public float weight = 1f;
            [Min(0), Tooltip("Always spawned this many times (outside the budget).")] public int guaranteed;
        }

        [Serializable]
        public class EconomyBalance
        {
            [Min(0.01f), Tooltip("Enemy gold multiplier (experience is not affected).")] public float enemyGoldMultiplier = 0.5f;
            [Min(0f), Tooltip("Prices = base × difficulty coefficient ^ this (chests, shrines, merchant).")] public float costExponent = 1.4f;

            [Header("Interactables per stage: a credit budget spent at random")]
            public float normalCredits = 220f;
            public float hardCredits = 140f;
            [Tooltip("Budget growth per stage after the first (0.25 = +25 % per stage).")] public float normalGrowthPerStage = 0.25f;
            public float hardGrowthPerStage = 0.2f;
            [Tooltip("Budget growth per extra player.")] public float perExtraPlayer = 0.3f;
            public InteractableCost[] costs =
            {
                new() { name = "Chest_Small", credits = 15, weight = 6f },
                new() { name = "Chest_Large", credits = 30, weight = 1.5f },
                new() { name = "Chest_Choice", credits = 30, weight = 1.2f },
                new() { name = "EquipmentBarrel", credits = 10, weight = 1.5f },
                new() { name = "HealingShrine", credits = 15, weight = 1f },
                new() { name = "Merchant", credits = 1, weight = 0f, guaranteed = 1 },
            };

            public InteractableCost Find(string prefabName)
            {
                foreach (var cost in costs)
                    if (cost != null && cost.name == prefabName)
                        return cost;
                return null;
            }
        }

        [Serializable]
        public class EnemyBalance
        {
            [Min(0.1f), Tooltip("Damage multiplier of regular (non-boss) enemies.")] public float regularDamageMultiplier = 1.15f;
            [Min(0.1f), Tooltip("Attack rate multiplier of regular enemies (cooldowns divided by it).")] public float regularAttackRateMultiplier = 1.3f;
            [Min(0.1f), Tooltip("Damage multiplier of bosses (teleporter, secret, final).")] public float bossDamageMultiplier = 1f;
            [Min(0.1f), Tooltip("Attack rate multiplier of bosses.")] public float bossAttackRateMultiplier = 1f;
            [Min(0f), Tooltip("Boss max health bonus per player beyond the first (0.5 = x2.5 with 4 players).")] public float bossHealthPerExtraPlayer = 0.5f;
        }

        [Serializable]
        public class RuneBalance
        {
            [Header("Guerre: warleaders")]
            [Range(0f, 1f), Tooltip("Chance that a regular enemy spawns as a warleader.")] public float warleaderChance = 0.08f;
            [Min(0f), Tooltip("Aura radius (m): other enemies inside get the bonus.")] public float warleaderRadius = 12f;
            [Min(0f), Tooltip("Move speed, attack speed and damage bonus of enemies in the aura (0.3 = +30 %).")] public float warleaderAuraBonus = 0.3f;
            [Min(0f), Tooltip("Warleader max health bonus (0.2 = +20 %).")] public float warleaderHealthBonus = 0.2f;

            [Header("Cheval pâle: reapers")]
            [Range(0f, 1f), Tooltip("Chance that a killed enemy summons a reaper.")] public float reaperChance = 0.03f;
            [Min(1), Tooltip("Reapers alive at once (whole team).")] public int reaperMax = 2;
            [Min(1f), Tooltip("Lifetime (s), activation delay included.")] public float reaperDuration = 25f;
            [Min(0f), Tooltip("Harmless and still after appearing (s): melee players can step away.")] public float reaperActivationDelay = 2.5f;
            [Min(0.1f), Tooltip("Speed (m/s), flies through walls toward the nearest standing player.")] public float reaperSpeed = 2.5f;
            [Min(0.1f), Tooltip("Contact radius (m): an active reaper kills a standing player inside it.")] public float reaperContactRadius = 1.1f;
        }

        [Tooltip("Run difficulty: coefficient = (player factor × starting coefficient + minutes × scaling) × stage multiplier^stages.")] public DifficultyBalance difficulty = new();
        [Tooltip("Combat director: credits, stage population, waves, elites, placement.")] public DirectorBalance director = new();
        [Tooltip("Player levels (experience = gold reward × experiencePerGold).")] public ExperienceBalance experience = new();
        [Tooltip("Players: fall damage.")] public PlayerBalance player = new();
        [Tooltip("Status effect strengths (players and enemies).")] public StatusBalance statuses = new();
        [Tooltip("Global multipliers on top of each enemy's attack data.")] public EnemyBalance enemies = new();
        [Tooltip("Gold, prices and the number of chests per stage.")] public EconomyBalance economy = new();
        [Tooltip("Runes with tunable mechanics (Guerre, Cheval pâle).")] public RuneBalance runes = new();

        private static GameBalance instance;

        public static GameBalance Instance
        {
            get
            {
                if (instance == null)
                {
                    instance = Resources.Load<GameBalance>(ResourcePath);
                    if (instance == null)
                        instance = CreateInstance<GameBalance>();
                }
                return instance;
            }
        }
    }
}
