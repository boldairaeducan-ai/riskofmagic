using RiskOfMagic.Player;
using Unity.Netcode;
using UnityEngine;

namespace RiskOfMagic.Run
{
    public enum DifficultyLevel : byte
    {
        // Values feed the time scaling (coefficient per minute x value): keep them.
        Normal = 2,
        Hard = 3
    }

    /// <summary>
    /// Run-wide difficulty scaling (RoR2 formula): the coefficient grows with time, player count and stages,
    /// and drives enemy level, director credits, gold rewards and costs.
    /// </summary>
    public class RunDifficulty : NetworkBehaviour
    {
        [SerializeField] private DifficultyLevel startingDifficulty = DifficultyLevel.Normal;
        private float scalingPerMinute => RiskOfMagic.Core.GameBalance.Instance.difficulty.scalingPerMinute;
        private float playerFactorPerPlayer => RiskOfMagic.Core.GameBalance.Instance.difficulty.playerFactorPerPlayer;
        private float stageMultiplier => RiskOfMagic.Core.GameBalance.Instance.difficulty.stageMultiplier;
        private float startingCoefficient => RiskOfMagic.Core.GameBalance.Instance.difficulty.startingCoefficient;
        private float levelStep => RiskOfMagic.Core.GameBalance.Instance.difficulty.levelStep;
        private int maxEnemyLevel => RiskOfMagic.Core.GameBalance.Instance.difficulty.maxEnemyLevel;

        private float hardDirectorCreditMultiplier => RiskOfMagic.Core.GameBalance.Instance.difficulty.hardDirectorCreditMultiplier;
        private float hardDetectionMultiplier => RiskOfMagic.Core.GameBalance.Instance.difficulty.hardDetectionMultiplier;
        private float hardUnlockMultiplier => RiskOfMagic.Core.GameBalance.Instance.difficulty.hardUnlockMultiplier;

        private readonly NetworkVariable<double> runStartTime = new();
        /// <summary>Server time when the solo pause started (0 = running): the run clock is frozen meanwhile.</summary>
        private readonly NetworkVariable<double> pausedAt = new();
        private readonly NetworkVariable<int> stagesCompleted = new();
        private readonly NetworkVariable<DifficultyLevel> difficulty = new(DifficultyLevel.Normal);
        /// <summary>Active runes (bit per RuneType), chosen by the host in the lobby.</summary>
        private readonly NetworkVariable<int> runes = new();

        public int RuneMask => runes.Value;

        public static RunDifficulty Instance { get; private set; }
        public static float CurrentCoefficient => Instance != null && Instance.IsSpawned ? Instance.Coefficient : 1f;
        public static float CurrentDirectorCreditMultiplier => IsHard ? Instance.hardDirectorCreditMultiplier : 1f;
        public static float CurrentDetectionMultiplier => (IsHard ? Instance.hardDetectionMultiplier : 1f) * Runes.DetectionMultiplier;
        public static float CurrentUnlockMultiplier => IsHard ? Instance.hardUnlockMultiplier : 1f;
        public static bool IsHard => Instance != null && Instance.IsSpawned && Instance.difficulty.Value == DifficultyLevel.Hard;

        public static int CurrentEnemyLevel => Instance != null && Instance.IsSpawned ? Instance.EnemyLevel : 1;

        public DifficultyLevel Difficulty => difficulty.Value;
        public int StagesCompleted => stagesCompleted.Value;
        public float ElapsedSeconds => IsSpawned
            ? Mathf.Max(0f, (float)((pausedAt.Value > 0d ? pausedAt.Value : NetworkManager.ServerTime.Time) - runStartTime.Value))
            : 0f;

        /// <summary>Server only (solo pause): freezes the run clock; the paused duration is not counted.</summary>
        public void SetPaused(bool paused)
        {
            if (!IsServer || paused == pausedAt.Value > 0d)
                return;
            double now = NetworkManager.ServerTime.Time;
            if (paused)
            {
                pausedAt.Value = now;
                return;
            }
            runStartTime.Value += now - pausedAt.Value;
            pausedAt.Value = 0d;
        }
        public float PlayerFactor => 1f + playerFactorPerPlayer * (Mathf.Max(1, PlayerAvatar.All.Count) - 1);

        public float Coefficient
        {
            get
            {
                float playerFactor = PlayerFactor;
                float timeFactor = scalingPerMinute * (int)difficulty.Value * Mathf.Pow(playerFactor, 0.2f) * Runes.ScalingMultiplier;
                float stageFactor = Mathf.Pow(stageMultiplier, stagesCompleted.Value);
                return (playerFactor * startingCoefficient + ElapsedSeconds / 60f * timeFactor) * stageFactor;
            }
        }

        /// <summary>Coefficient without the player-count factor: 1 at the start of a run whatever the number of players.</summary>
        public float Progress => Coefficient / PlayerFactor;
        public static float CurrentProgress => Instance != null && Instance.IsSpawned ? Instance.Progress : 1f;

        public int EnemyLevel => Mathf.Clamp(1 + Mathf.FloorToInt((Coefficient - PlayerFactor) / levelStep), 1, maxEnemyLevel);

        public override void OnNetworkSpawn()
        {
            Instance = this;
            runes.OnValueChanged += OnRunesChanged;
            if (IsServer)
            {
                runStartTime.Value = NetworkManager.ServerTime.Time;
                difficulty.Value = RiskOfMagic.Flow.RunSettings.Difficulty ?? startingDifficulty;
                runes.Value = RiskOfMagic.Flow.RunSettings.Runes & Runes.AllMask;
            }
            Runes.RaiseChanged();
        }

        public override void OnNetworkDespawn()
        {
            runes.OnValueChanged -= OnRunesChanged;
            if (Instance == this)
                Instance = null;
            Runes.RaiseChanged();
        }

        private void OnRunesChanged(int previous, int current) => Runes.RaiseChanged();

        /// <summary>Server only: restarts the run clock and stage count.</summary>
        public void ResetRun()
        {
            if (!IsServer)
                return;
            runStartTime.Value = NetworkManager.ServerTime.Time;
            pausedAt.Value = 0d;
            stagesCompleted.Value = 0;
        }

        /// <summary>Server only.</summary>
        public void CompleteStage()
        {
            if (IsServer)
                stagesCompleted.Value++;
        }
    }
}
