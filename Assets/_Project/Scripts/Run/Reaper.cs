using System.Collections.Generic;
using RiskOfMagic.Combat;
using RiskOfMagic.Core;
using RiskOfMagic.Player;
using RiskOfMagic.UI;
using Unity.Netcode;
using UnityEngine;

namespace RiskOfMagic.Run
{
    /// <summary>
    /// Cheval pâle rune: summoned by a killed enemy (CombatDirector). Harmless and still during its activation delay
    /// (rises from the ground), then glides slowly through walls toward the nearest standing player and kills them on
    /// contact (nothing prevents it). Leaves after a kill or when its time is up. Movement is server-side (NetworkTransform).
    /// </summary>
    public class Reaper : NetworkBehaviour
    {
        [SerializeField, Tooltip("Scaled from 0 to 1 while waking up, pulses while active.")] private Transform visual;
        [SerializeField] private float hoverHeight = 0.6f;

        private static readonly List<Reaper> active = new();
        private static readonly Color AnnounceColor = new(0.75f, 0.9f, 0.75f);

        private readonly NetworkVariable<double> activeAt = new();
        private readonly NetworkVariable<double> endAt = new();
        private bool leaving;

        /// <summary>Reapers alive (every peer).</summary>
        public static int ActiveCount => active.Count;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetStatics() => active.Clear();

        private static GameBalance.RuneBalance Balance => GameBalance.Instance.runes;

        public override void OnNetworkSpawn()
        {
            active.Add(this);
            if (visual != null)
                visual.localScale = Vector3.zero;
            if (!IsServer)
                return;
            double now = NetworkManager.ServerTime.Time;
            activeAt.Value = now + Balance.reaperActivationDelay;
            endAt.Value = now + Mathf.Max(Balance.reaperDuration, Balance.reaperActivationDelay + 1f);
            AnnounceRpc();
        }

        public override void OnNetworkDespawn() => active.Remove(this);

        public override void OnDestroy()
        {
            active.Remove(this);
            base.OnDestroy();
        }

        [Rpc(SendTo.Everyone)]
        private void AnnounceRpc() => HudAnnouncements.Show("Cheval pâle", "Une faucheuse s'éveille. Ne la laissez pas vous toucher.", AnnounceColor);

        private void Update()
        {
            if (!IsSpawned)
                return;
            double now = NetworkManager.ServerTime.Time;
            UpdateVisual(now);
            if (!IsServer || leaving)
                return;
            if (now >= endAt.Value || (StageManager.Instance != null && StageManager.Instance.IsGameOver))
            {
                Leave();
                return;
            }
            if (now < activeAt.Value)
                return;

            var target = NearestStandingPlayer();
            if (target == null)
                return;
            Vector3 goal = target.transform.position + Vector3.up * hoverHeight;
            transform.position = Vector3.MoveTowards(transform.position, goal, Balance.reaperSpeed * Time.deltaTime); // through walls
            Vector3 flat = goal - transform.position;
            flat.y = 0f;
            if (flat.sqrMagnitude > 0.01f)
                transform.rotation = Quaternion.Slerp(transform.rotation, Quaternion.LookRotation(flat), 6f * Time.deltaTime);

            float radius = Balance.reaperContactRadius;
            foreach (var player in PlayerAvatar.All)
            {
                if (player == null || !player.IsStanding)
                    continue;
                Vector3 offset = player.transform.position + Vector3.up * hoverHeight - transform.position;
                if (offset.sqrMagnitude > radius * radius)
                    continue;
                player.Health.Kill(DamageInfo.Create(1f, DamageType.Arcane, NetworkObject, Team.Enemy, player.transform.position, offset.normalized));
                Leave(); // one soul per reaper
                return;
            }
        }

        private PlayerAvatar NearestStandingPlayer()
        {
            PlayerAvatar nearest = null;
            float best = float.MaxValue;
            foreach (var player in PlayerAvatar.All)
            {
                if (player == null || !player.IsStanding)
                    continue;
                float sqr = (player.transform.position - transform.position).sqrMagnitude;
                if (sqr < best)
                {
                    best = sqr;
                    nearest = player;
                }
            }
            return nearest;
        }

        /// <summary>Every peer: rises (scale 0 → 1) during the delay, flickers in the last second before activating.</summary>
        private void UpdateVisual(double now)
        {
            if (visual == null)
                return;
            float delay = Mathf.Max(0.01f, Balance.reaperActivationDelay);
            float wake = Mathf.Clamp01(1f - (float)(activeAt.Value - now) / delay);
            float remaining = (float)(endAt.Value - now);
            float scale = Mathf.SmoothStep(0f, 1f, wake) * Mathf.Clamp01(remaining / 0.6f); // shrinks away at the end
            if (wake < 1f && activeAt.Value - now < 1f)
                scale *= 0.85f + 0.15f * Mathf.Sin(Time.time * 40f); // about to move
            else if (wake >= 1f)
                scale *= 1f + 0.04f * Mathf.Sin(Time.time * 3f);
            visual.localScale = Vector3.one * Mathf.Max(0f, scale);
        }

        private void Leave()
        {
            leaving = true;
            if (IsSpawned)
                NetworkObject.Despawn();
        }
    }
}
