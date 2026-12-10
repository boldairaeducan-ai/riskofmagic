using RiskOfMagic.Enemies;
using RiskOfMagic.Player;
using RiskOfMagic.Run.MapEvents;
using RiskOfMagic.UI;
using RiskOfMagic.Vfx;
using Unity.Netcode;
using UnityEngine;

namespace RiskOfMagic.Run.Sanctum
{
    /// <summary>
    /// State of a map's ChaosSanctum (spawned by InteractableSpawner at the arena center): which barriers are down
    /// (replicated mask, applied to the scene's SanctumBarriers on every peer) and the HUD objective. Also the
    /// Sanctuary fight: banishes every enemy and locks the spawns while the final boss is fought.
    /// </summary>
    public class SanctumEvent : MapEvent
    {
        private static readonly Color ChaosColor = new(1f, 0.25f, 0.15f);

        [SerializeField, Tooltip("Played where each banished enemy was.")] private GameObject banishVfx;

        private readonly NetworkVariable<byte> openMask = new();
        private readonly NetworkVariable<byte> required = new(3);

        public static SanctumEvent Instance { get; private set; }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetSanctumStatics() => Instance = null;

        /// <summary>Every peer: at least one barrier still stands.</summary>
        public bool ArenaClosed => OpenCount < required.Value;

        public int OpenCount
        {
            get
            {
                int count = 0;
                for (int i = 0; i < required.Value; i++)
                    if ((openMask.Value & (1 << i)) != 0)
                        count++;
                return count;
            }
        }

        /// <summary>Server, before Spawn().</summary>
        public void Setup(int barrierCount) => required.Value = (byte)Mathf.Clamp(barrierCount, 1, 8);

        public override void OnNetworkSpawn()
        {
            base.OnNetworkSpawn();
            Instance = this;
            openMask.OnValueChanged += OnMaskChanged;
            ApplyBarriers(instant: true);
        }

        public override void OnNetworkDespawn()
        {
            base.OnNetworkDespawn();
            openMask.OnValueChanged -= OnMaskChanged;
            if (Instance == this)
                Instance = null;
        }

        public override bool CanInteract(PlayerAvatar player) => false;
        public override string GetPrompt(PlayerAvatar player) => string.Empty;
        public override void Interact(PlayerAvatar player) { }

        public override string GetObjective(PlayerAvatar player)
        {
            if (ArenaClosed)
                return $"Détruire les autels du chaos : {OpenCount}/{required.Value}";
            var teleporter = Teleporter.Instance;
            return teleporter != null && teleporter.State == TeleporterState.Idle ? "Le Sanctuaire est ouvert : réveille-le" : string.Empty;
        }

        /// <summary>Server (SanctumAltar destroyed).</summary>
        public void OpenBarrier(int index)
        {
            if (!IsServer || index < 0 || index >= required.Value)
                return;
            openMask.Value = (byte)(openMask.Value | (1 << index));
        }

        /// <summary>Server, when the Sanctuary is woken: every enemy (the bosses come after) vanishes in flames.</summary>
        public void BanishEnemies()
        {
            if (!IsServer)
                return;
            var enemies = new System.Collections.Generic.List<EnemyActor>(EnemyActor.Active);
            var positions = new System.Collections.Generic.List<Vector3>();
            foreach (var enemy in enemies)
            {
                if (enemy == null || !enemy.IsSpawned)
                    continue;
                if (positions.Count < 64)
                    positions.Add(enemy.transform.position);
                enemy.NetworkObject.Despawn();
            }
            if (positions.Count > 0)
                BanishVfxRpc(positions.ToArray());
        }

        [Rpc(SendTo.Everyone)]
        private void BanishVfxRpc(Vector3[] positions)
        {
            if (banishVfx == null)
                return;
            foreach (var p in positions)
                VfxUtility.Spawn(banishVfx, p + Vector3.up, Quaternion.identity);
        }

        private void OnMaskChanged(byte previous, byte current)
        {
            ApplyBarriers(instant: false);
            int opened = OpenCount;
            if (current == previous)
                return;
            HudAnnouncements.Show("Une barrière s'effondre", opened >= required.Value
                ? "Le chemin du Sanctuaire est ouvert."
                : $"{opened}/{required.Value} autels du chaos détruits.", ChaosColor);
        }

        private void ApplyBarriers(bool instant)
        {
            foreach (var barrier in SanctumBarrier.All)
                barrier.SetOpen((openMask.Value & (1 << barrier.index)) != 0, instant);
        }
    }
}
