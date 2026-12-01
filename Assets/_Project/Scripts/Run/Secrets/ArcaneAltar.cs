using RiskOfMagic.Interaction;
using RiskOfMagic.Meta;
using RiskOfMagic.Player;
using RiskOfMagic.UI;
using Unity.Netcode;
using UnityEngine;

namespace RiskOfMagic.Run.Secrets
{
    /// <summary>
    /// Hidden altar (from stage 2, InteractableSpawner) where a player pays soul shards from their own profile to
    /// unlock the Arcanist for good (completes the challenge whose stat is ArcaneAltar). Everything is local to each
    /// player: the server only forwards the interaction to its owner. Hidden for players who already unlocked it.
    /// </summary>
    public class ArcaneAltar : NetworkBehaviour, IInteractable
    {
        [SerializeField, Min(0)] private int price = 25;
        [SerializeField] private Renderer[] glowRenderers = System.Array.Empty<Renderer>();

        private static readonly Color AltarColor = new(0.65f, 0.45f, 1f);
        private Renderer[] renderers;
        private Collider[] colliders;
        private bool hidden;

        public int Price => price;

        /// <summary>The challenge paid here (the Arcanist's), null if the catalog has none.</summary>
        public static ChallengeDefinition Challenge
        {
            get
            {
                foreach (var challenge in MetaProgression.Challenges)
                    if (challenge != null && challenge.stat == ChallengeStat.ArcaneAltar)
                        return challenge;
                return null;
            }
        }

        /// <summary>Local profile: the reward is still locked.</summary>
        public static bool LocallyAvailable
        {
            get
            {
                var challenge = Challenge;
                return challenge != null && !MetaProgression.IsCompleted(challenge) && !MetaProgression.DebugUnlockAll;
            }
        }

        private void Awake()
        {
            renderers = GetComponentsInChildren<Renderer>(true);
            colliders = GetComponentsInChildren<Collider>(true);
        }

        public override void OnNetworkSpawn() => RefreshVisibility();

        private void Update()
        {
            if (hidden == LocallyAvailable)
                RefreshVisibility();
            if (hidden || glowRenderers.Length == 0)
                return;
            float pulse = 0.75f + 0.25f * Mathf.Sin(Time.time * 2.2f);
            foreach (var r in glowRenderers)
                if (r != null)
                    r.transform.localScale = Vector3.one * 0.35f * pulse;
        }

        /// <summary>Local: hidden (renderers and colliders) once this player has the reward.</summary>
        private void RefreshVisibility()
        {
            hidden = !LocallyAvailable;
            foreach (var r in renderers)
                if (r != null)
                    r.enabled = !hidden;
            foreach (var c in colliders)
                if (c != null)
                    c.enabled = !hidden;
        }

        // ---------------------------------------------------------------- Interaction

        public bool CanInteract(PlayerAvatar player)
        {
            if (player == null || !player.IsStanding)
                return false;
            // Own player: this peer's profile decides. A remote player checked their own profile before asking.
            return !player.IsOwner || (LocallyAvailable && MetaProgression.Shards >= price);
        }

        public string GetPrompt(PlayerAvatar player)
        {
            if (player == null || !player.IsOwner || !LocallyAvailable)
                return string.Empty;
            var challenge = Challenge;
            string reward = challenge != null && challenge.reward is RiskOfMagic.Characters.CharacterDefinition c ? c.displayName : "?";
            return MetaProgression.Shards >= price
                ? $"[E] Autel arcanique : payer {price} éclats d'âme pour débloquer {reward}"
                : $"Autel arcanique : {price} éclats d'âme pour débloquer {reward} (vous en avez {MetaProgression.Shards})";
        }

        /// <summary>Server: the payment happens on the interacting player's machine.</summary>
        public void Interact(PlayerAvatar player)
        {
            if (IsServer && player != null)
                PayRpc(RpcTarget.Single(player.OwnerClientId, RpcTargetUse.Temp));
        }

        [Rpc(SendTo.SpecifiedInParams)]
        private void PayRpc(RpcParams rpcParams = default)
        {
            if (!LocallyAvailable || !MetaProgression.TrySpendShards(price))
                return;
            MetaProgression.Add(ChallengeStat.ArcaneAltar, 1, null); // completes the challenge → unlock notification
            HudAnnouncements.Show("Pacte arcanique", "L'Arcaniste est débloqué : choisissez-le au salon de la prochaine partie.", AltarColor);
            RefreshVisibility();
        }
    }
}
