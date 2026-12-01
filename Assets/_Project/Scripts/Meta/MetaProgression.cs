using System;
using System.Collections.Generic;
using RiskOfMagic.Characters;
using RiskOfMagic.Core;
using RiskOfMagic.Enemies;
using RiskOfMagic.Items;
using RiskOfMagic.Run;
using UnityEngine;
using Object = UnityEngine.Object;

namespace RiskOfMagic.Meta
{
    /// <summary>
    /// Local meta progression: counters, challenges, unlocks, loadouts. Each player has their own profile; in coop the
    /// server rolls items with the host's unlocks and each player picks among their own characters and skills.
    /// </summary>
    public static class MetaProgression
    {
        private static PlayerProfile profile;
        private static readonly List<ChallengeDefinition> completedThisRun = new();

        /// <summary>Raised when a challenge is completed (local).</summary>
        public static event Action<ChallengeDefinition> ChallengeCompleted;

        public static PlayerProfile Profile => profile ??= PlayerProfile.Load();
        public static IReadOnlyList<ChallengeDefinition> Challenges =>
            GameCatalog.Instance != null ? GameCatalog.Instance.Challenges : Array.Empty<ChallengeDefinition>();
        /// <summary>Completed since the last ClearRunLog (end screen).</summary>
        public static IReadOnlyList<ChallengeDefinition> CompletedThisRun => completedThisRun;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetStatics()
        {
            profile = null;
            ChallengeCompleted = null;
            ShardsChanged = null;
            completedThisRun.Clear();
            Array.Clear(shardsThisRun, 0, shardsThisRun.Length);
        }

        public static void Save() => Profile.Save();

        public static void ClearRunLog()
        {
            completedThisRun.Clear();
            Array.Clear(shardsThisRun, 0, shardsThisRun.Length);
        }

        // ---------------------------------------------------------------- Soul shards

        private static readonly int[] shardsThisRun = new int[Enum.GetValues(typeof(ShardSource)).Length];

        /// <summary>(new balance, delta, source). Local.</summary>
        public static event Action<int, int, ShardSource> ShardsChanged;

        public static int Shards => Profile.soulShards;
        public static int ShardsThisRun(ShardSource source) => shardsThisRun[(int)source];

        public static int TotalShardsThisRun
        {
            get
            {
                int total = 0;
                foreach (int amount in shardsThisRun)
                    total += amount;
                return total;
            }
        }

        public static void AddShards(int amount, ShardSource source)
        {
            if (amount <= 0)
                return;
            Profile.soulShards += amount;
            Profile.soulShardsEarned += amount;
            shardsThisRun[(int)source] += amount;
            Save();
            ShardsChanged?.Invoke(Profile.soulShards, amount, source);
        }

        public static bool TrySpendShards(int amount)
        {
            if (amount < 0 || Profile.soulShards < amount)
                return false;
            Profile.soulShards -= amount;
            Save();
            ShardsChanged?.Invoke(Profile.soulShards, -amount, ShardSource.Spent);
            return true;
        }

        // ---------------------------------------------------------------- Runes

        public static bool OwnsRune(RuneType rune) => (Profile.ownedRunes & (1 << (int)rune)) != 0;

        public static bool TryBuyRune(RuneType rune)
        {
            if (OwnsRune(rune) || !TrySpendShards(Runes.Get(rune).price))
                return false;
            Profile.ownedRunes |= 1 << (int)rune;
            Save();
            return true;
        }

        /// <summary>Runes last enabled in the lobby, limited to the owned ones.</summary>
        public static int EnabledRunes
        {
            get => Profile.enabledRunes & Profile.ownedRunes;
            set
            {
                Profile.enabledRunes = value & Profile.ownedRunes;
                Save();
            }
        }

        // ---------------------------------------------------------------- Sanctuary unlocks

        /// <summary>Shard price to unlock this challenge's reward in the Sanctuary (0 = cannot be bought).</summary>
        public static int UnlockPrice(ChallengeDefinition challenge)
        {
            if (challenge == null || challenge.unlocksHardMode || challenge.stat == ChallengeStat.ArcaneAltar)
                return 0;
            return challenge.reward switch
            {
                CharacterDefinition => 40,
                ItemDefinition => 15,
                RiskOfMagic.Skills.SkillDefinition => 20,
                _ => 0
            };
        }

        /// <summary>Completes the challenge in exchange for shards (Sanctuary).</summary>
        public static bool TryBuyUnlock(ChallengeDefinition challenge)
        {
            int price = UnlockPrice(challenge);
            if (price <= 0 || IsCompleted(challenge) || !TrySpendShards(price))
                return false;
            Complete(challenge);
            return true;
        }

        // ---------------------------------------------------------------- Counters

        private static string Key(ChallengeStat stat, CharacterDefinition character)
            => character != null ? $"{stat}@{character.name}" : stat.ToString();

        public static long GetStat(ChallengeStat stat, CharacterDefinition character = null) => Profile.Get(Profile.counters, Key(stat, character));

        /// <summary>Adds to the global counter and to the character's.</summary>
        public static void Add(ChallengeStat stat, long amount, CharacterDefinition character)
        {
            if (amount <= 0)
                return;
            var p = Profile;
            p.Set(p.counters, Key(stat, null), p.Get(p.counters, Key(stat, null)) + amount);
            if (character != null)
                p.Set(p.counters, Key(stat, character), p.Get(p.counters, Key(stat, character)) + amount);
            CheckChallenges(stat);
        }

        /// <summary>Keeps the highest value (records such as the max stage).</summary>
        public static void Max(ChallengeStat stat, long value, CharacterDefinition character)
        {
            var p = Profile;
            if (value > p.Get(p.counters, Key(stat, null)))
                p.Set(p.counters, Key(stat, null), value);
            if (character != null && value > p.Get(p.counters, Key(stat, character)))
                p.Set(p.counters, Key(stat, character), value);
            CheckChallenges(stat);
        }

        // ---------------------------------------------------------------- Challenges & unlocks

        public static bool IsCompleted(ChallengeDefinition challenge) => challenge != null && Profile.completedChallenges.Contains(challenge.Id);

        public static long Progress(ChallengeDefinition challenge) =>
            Math.Min(challenge.target, GetStat(challenge.stat, challenge.character));

        private static void CheckChallenges(ChallengeStat stat)
        {
            foreach (var challenge in Challenges)
            {
                if (challenge == null || challenge.stat != stat || IsCompleted(challenge))
                    continue;
                if (GetStat(stat, challenge.character) < challenge.target)
                    continue;
                Complete(challenge);
            }
        }

        private static void Complete(ChallengeDefinition challenge)
        {
            Profile.completedChallenges.Add(challenge.Id);
            completedThisRun.Add(challenge);
            Save();
            Debug.Log($"[Meta] Challenge completed: {challenge.displayName} → {challenge.RewardName}");
            ChallengeCompleted?.Invoke(challenge);
        }

        private const string UnlockAllKey = "RiskOfMagic.Debug.UnlockAll";

        /// <summary>
        /// Testing: every character, skill, item and the hard mode are available (Options → Debug, or
        /// Tools → Risk of Magic → Debug). Challenges still progress and complete normally.
        /// </summary>
        public static bool DebugUnlockAll
        {
            get => PlayerPrefs.GetInt(UnlockAllKey, 0) == 1;
            set
            {
                PlayerPrefs.SetInt(UnlockAllKey, value ? 1 : 0);
                PlayerPrefs.Save();
            }
        }

        /// <summary>The challenge that unlocks this reward (null = available from the start).</summary>
        public static ChallengeDefinition UnlockedBy(Object reward)
        {
            if (reward == null || DebugUnlockAll)
                return null;
            foreach (var challenge in Challenges)
                if (challenge != null && challenge.reward == reward)
                    return challenge;
            return null;
        }

        public static bool IsUnlocked(Object reward)
        {
            var challenge = UnlockedBy(reward);
            return challenge == null || IsCompleted(challenge);
        }

        public static ChallengeDefinition HardModeChallenge
        {
            get
            {
                if (DebugUnlockAll)
                    return null;
                foreach (var challenge in Challenges)
                    if (challenge != null && challenge.unlocksHardMode)
                        return challenge;
                return null;
            }
        }

        public static bool IsHardModeUnlocked => HardModeChallenge == null || IsCompleted(HardModeChallenge);

        // ---------------------------------------------------------------- Loadouts, discoveries

        /// <summary>Bit i set = alternative skill in slot i (only kept if still unlocked).</summary>
        public static byte GetLoadout(CharacterDefinition character)
        {
            if (character == null)
                return 0;
            byte mask = (byte)Profile.Get(Profile.loadouts, character.name);
            for (int i = 0; i < 4; i++)
            {
                var alt = character.GetAlternative((SkillSlot)i);
                if ((mask & (1 << i)) != 0 && (alt == null || !IsUnlocked(alt)))
                    mask &= (byte)~(1 << i);
            }
            return mask;
        }

        public static void SetLoadout(CharacterDefinition character, byte mask)
        {
            if (character == null)
                return;
            Profile.Set(Profile.loadouts, character.name, mask);
            Save();
        }

        public static void Discover(ItemDefinition item)
        {
            if (item != null && !Profile.discoveredItems.Contains(item.name))
                Profile.discoveredItems.Add(item.name);
        }

        public static bool IsDiscovered(ItemDefinition item) => item != null && Profile.discoveredItems.Contains(item.name);

        public static void SeeEnemy(EnemyDefinition enemy)
        {
            if (enemy != null && !Profile.seenEnemies.Contains(enemy.name))
                Profile.seenEnemies.Add(enemy.name);
        }

        public static void AddEnemyKill(EnemyDefinition enemy)
        {
            if (enemy == null)
                return;
            SeeEnemy(enemy);
            Profile.Set(Profile.enemyKills, enemy.name, Profile.Get(Profile.enemyKills, enemy.name) + 1);
        }

        public static long GetEnemyKills(EnemyDefinition enemy) => enemy != null ? Profile.Get(Profile.enemyKills, enemy.name) : 0;
        public static bool HasSeen(EnemyDefinition enemy) => enemy != null && Profile.seenEnemies.Contains(enemy.name);

        public static void RecordVictoryTime(float seconds)
        {
            if (seconds > 0f && (Profile.bestVictoryTime <= 0f || seconds < Profile.bestVictoryTime))
                Profile.bestVictoryTime = seconds;
        }
    }
}
