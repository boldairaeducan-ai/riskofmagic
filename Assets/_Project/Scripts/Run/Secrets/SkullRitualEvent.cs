using RiskOfMagic.Combat;
using RiskOfMagic.Enemies;
using RiskOfMagic.Items;
using RiskOfMagic.Player;
using RiskOfMagic.Run.MapEvents;
using RiskOfMagic.UI;
using Unity.Collections;
using Unity.Netcode;
using UnityEngine;

namespace RiskOfMagic.Run.Secrets
{
    /// <summary>
    /// State of a map's SkullRitual (spawned by InteractableSpawner at the ritual point): counts the skulls destroyed,
    /// then summons the ritual boss there; its death drops a Rare item per player. Not interactable, only a HUD objective.
    /// </summary>
    public class SkullRitualEvent : MapEvent
    {
        public enum RitualState : byte { Dormant, BossFight, Done }

        private static readonly Color RitualColor = new(0.7f, 0.45f, 1f);

        private readonly NetworkVariable<RitualState> state = new();
        private readonly NetworkVariable<int> destroyed = new();
        private readonly NetworkVariable<int> required = new(4);
        private readonly NetworkVariable<FixedString64Bytes> bossName = new();
        private EnemyActor boss;

        public static SkullRitualEvent Instance { get; private set; }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetRitualStatics() => Instance = null;

        /// <summary>Server, before Spawn().</summary>
        public void Setup(int skullCount) => required.Value = Mathf.Max(1, skullCount);

        public override void OnNetworkSpawn()
        {
            base.OnNetworkSpawn();
            Instance = this;
            destroyed.OnValueChanged += OnDestroyedChanged;
            if (IsServer)
                EnemyActor.Killed += OnEnemyKilled;
        }

        public override void OnNetworkDespawn()
        {
            base.OnNetworkDespawn();
            if (Instance == this)
                Instance = null;
            destroyed.OnValueChanged -= OnDestroyedChanged;
            EnemyActor.Killed -= OnEnemyKilled;
        }

        public override bool CanInteract(PlayerAvatar player) => false;

        public override string GetPrompt(PlayerAvatar player) => string.Empty;

        public override void Interact(PlayerAvatar player) { }

        public override string GetObjective(PlayerAvatar player) => state.Value switch
        {
            RitualState.Dormant when destroyed.Value > 0 => $"Crânes maudits détruits : {destroyed.Value}/{required.Value}",
            RitualState.BossFight => $"Vaincre {bossName.Value} au sommet de la ziggourat",
            _ => string.Empty
        };

        /// <summary>Server (RitualSkull destroyed).</summary>
        public void AddSkull()
        {
            if (!IsServer || state.Value != RitualState.Dormant)
                return;
            destroyed.Value = Mathf.Min(required.Value, destroyed.Value + 1);
            if (destroyed.Value >= required.Value)
                Summon();
        }

        private void Summon()
        {
            var ritual = SkullRitual.Current;
            boss = ritual != null && ritual.bossCard != null ? SpawnEnemy(new Vector2(0f, 4f), null, ritual.bossCard) : null;
            if (boss == null)
            {
                // No boss available: the ritual still pays out.
                Reward(transform.position);
                return;
            }
            boss.Health.SetMaxHealth(boss.Health.Max * ritual.bossHealthMultiplier, keepRatio: true);
            string title = string.IsNullOrEmpty(ritual.bossTitle) ? boss.DisplayName : ritual.bossTitle;
            bossName.Value = new FixedString64Bytes(title);
            state.Value = RitualState.BossFight;
            AnnounceRpc(title, "Le rituel est accompli : il s'éveille au sommet de la ziggourat !");
        }

        private void OnEnemyKilled(EnemyActor enemy, DamageInfo killingBlow)
        {
            if (enemy != boss || state.Value != RitualState.BossFight)
                return;
            boss = null;
            Reward(enemy.transform.position);
            AnnounceRpc($"{bossName.Value} vaincu", "Chaque joueur reçoit un objet rare.");
        }

        private void Reward(Vector3 position)
        {
            ItemPickup.SpawnRewardForEachPlayer(() => ItemRarity.Rare, position);
            state.Value = RitualState.Done;
        }

        private void OnDestroyedChanged(int previous, int current)
        {
            if (current <= previous)
                return;
            HudAnnouncements.Show("Crâne maudit détruit", current >= required.Value
                ? "Tous les crânes sont brisés..."
                : $"{current}/{required.Value} crânes détruits.", RitualColor);
        }

        [Rpc(SendTo.Everyone)]
        private void AnnounceRpc(FixedString128Bytes title, FixedString512Bytes description)
            => HudAnnouncements.Show(title.ToString(), description.ToString(), RitualColor);
    }
}
