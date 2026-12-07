using System;
using RiskOfMagic.Audio;
using RiskOfMagic.Characters;
using RiskOfMagic.Combat;
using RiskOfMagic.Core;
using RiskOfMagic.Player;
using Unity.Netcode;
using UnityEngine;

namespace RiskOfMagic.Skills
{
    /// <summary>
    /// Runs the 4 skill slots. The owner predicts cooldowns and casts; the server re-validates stocks
    /// and executes authoritative effects; other peers replay feedback.
    /// </summary>
    [RequireComponent(typeof(PlayerAvatar), typeof(CharacterStats))]
    public class SkillController : NetworkBehaviour
    {
        public const int SlotCount = 4;

        [SerializeField] private LayerMask aimMask = Physics.DefaultRaycastLayers;
        [SerializeField] private LayerMask hitMask = Physics.DefaultRaycastLayers;
        [SerializeField] private float maxAimDistance = 300f;
        [SerializeField, Tooltip("Max distance between the claimed cast origin and the server-side camera.")]
        private float maxOriginError = 4f;
        [SerializeField] private float serverCooldownTolerance = 0.25f;

        private readonly SkillSlotState[] slots = new SkillSlotState[SlotCount];
        private readonly RaycastHit[] aimHits = new RaycastHit[16];
        private PlayerAvatar avatar;
        private CharacterStats stats;
        private float busyUntil;
        private int chargingSlot = -1;
        private float chargeStartTime;

        /// <summary>Owner only, after a successful local cast.</summary>
        public event Action<SkillSlot> SkillActivated;
        /// <summary>Every peer: a skill was cast (owner on activation, others when the server confirms). Animation hook.</summary>
        public event Action<SkillSlot, SkillDefinition> SkillExecuted;
        public event Action LoadoutChanged;

        public SkillContext Context { get; private set; }
        public LayerMask AimMask => aimMask;
        public LayerMask HitMask => hitMask;
        public bool IsBusy => Time.time < busyUntil;
        public bool IsCharging => chargingSlot >= 0;
        public SkillSlot ChargingSlot => (SkillSlot)Mathf.Max(0, chargingSlot);

        public float ChargeProgress => chargingSlot < 0
            ? 0f
            : Mathf.Clamp01((Time.time - chargeStartTime) / slots[chargingSlot].Definition.maxChargeTime);

        public SkillSlotState GetSlot(SkillSlot slot) => slots[(int)slot];

        /// <summary>Slot index holding this skill, or -1.</summary>
        public int IndexOf(SkillDefinition definition)
        {
            for (int i = 0; i < SlotCount; i++)
                if (slots[i] != null && slots[i].Definition == definition)
                    return i;
            return -1;
        }

        /// <summary>Owner: a channelled skill ends early (button released): frees the cast lock and tells the server.</summary>
        public void ReleaseChannel(SkillDefinition definition)
        {
            int index = IndexOf(definition);
            if (index < 0)
                return;
            busyUntil = Mathf.Min(busyUntil, Time.time);
            if (IsServer)
                slots[index].ChannelReleased = true;
            else
                ChannelReleasedRpc((byte)index);
        }

        [Rpc(SendTo.Server)]
        private void ChannelReleasedRpc(byte slotIndex)
        {
            if (slotIndex < SlotCount && slots[slotIndex] != null)
                slots[slotIndex].ChannelReleased = true;
        }

        private void Awake()
        {
            avatar = GetComponent<PlayerAvatar>();
            stats = GetComponent<CharacterStats>();
            Context = new SkillContext(this, avatar, stats);
        }

        public void SetLoadout(CharacterDefinition character, byte alternatives = 0)
        {
            for (int i = 0; i < SlotCount; i++)
            {
                var skill = character != null ? character.GetSkill((SkillSlot)i, alternatives) : null;
                slots[i] = skill != null ? new SkillSlotState(skill) : null;
            }
            chargingSlot = -1;
            busyUntil = 0f;
            LoadoutChanged?.Invoke();
        }

        /// <summary>Extra charges on every skill except the primary (items).</summary>
        public void SetBonusCharges(int bonus)
        {
            for (int i = 1; i < SlotCount; i++)
                if (slots[i] != null)
                    slots[i].BonusStock = Mathf.Max(0, bonus);
        }

        private void Update()
        {
            if (!IsSpawned)
                return;

            float multiplier = stats.CooldownMultiplier;
            foreach (var slot in slots)
                slot?.Tick(Time.deltaTime, multiplier);

            if (IsOwner)
                HandleInput();
        }

        private void HandleInput()
        {
            if (!avatar.ControlEnabled || !avatar.Look.IsCursorLocked)
            {
                chargingSlot = -1;
                return;
            }

            var input = avatar.Input;
            if (chargingSlot >= 0)
            {
                var charging = (SkillSlot)chargingSlot;
                slots[chargingSlot].Definition.OnChargeTick(Context, slots[chargingSlot], ChargeProgress);
                if (!input.IsSkillHeld(charging))
                {
                    float charge = ChargeProgress;
                    chargingSlot = -1;
                    TryActivate(charging, charge);
                }
                return;
            }

            // Higher slots take priority when several are pressed on the same frame.
            for (int i = SlotCount - 1; i >= 0; i--)
            {
                var state = slots[i];
                if (state == null)
                    continue;

                var slot = (SkillSlot)i;
                var definition = state.Definition;
                bool wants = definition.activationMode == SkillActivationMode.Hold ? input.IsSkillHeld(slot) : input.WasSkillPressed(slot);
                if (!wants || !CanStart(state))
                    continue;

                if (definition.activationMode == SkillActivationMode.Charge)
                {
                    chargingSlot = i;
                    chargeStartTime = Time.time;
                    definition.OnChargeStarted(Context, state);
                    if (!definition.keepsSprint)
                        avatar.Motor.CancelSprint();
                }
                else
                {
                    TryActivate(slot, 0f);
                }
                return;
            }
        }

        private bool CanStart(SkillSlotState state)
            => state.HasStock && (!IsBusy || state.Definition.canCastWhileBusy) && state.Definition.CanActivate(Context, state);

        private void TryActivate(SkillSlot slot, float charge)
        {
            var state = slots[(int)slot];
            if (state == null || !CanStart(state))
                return;

            var definition = state.Definition;
            state.Consume();
            busyUntil = Time.time + definition.GetCastDuration(stats);
            if (!definition.keepsSprint)
                avatar.Motor.CancelSprint();

            var activation = BuildActivation(charge);
            definition.PrepareActivation(Context, state, ref activation);
            state.LastActivationTime = Time.time;

            definition.OnOwnerExecute(Context, activation);
            AudioService.PlayAt(definition.castSound, transform.position);
            var effects = avatar.Look.Effects;
            if (effects != null)
            {
                if (definition.ownerFovKick != 0f)
                    effects.KickFov(definition.ownerFovKick, definition.ownerFovKickDuration);
                if (definition.ownerCameraTrauma > 0f)
                    effects.AddTrauma(definition.ownerCameraTrauma);
                // Generic weapon kick and a light at the hands: small for the primary, bigger for the others.
                bool primary = slot == SkillSlot.Primary;
                effects.Recoil(primary ? 0.9f : 2.2f);
                effects.Flash(primary ? 1.6f : 3f);
            }
            SkillActivated?.Invoke(slot);
            SkillExecuted?.Invoke(slot, definition);

            if (IsServer)
                ExecuteOnServer(slot, activation);
            else
                ActivateRpc((byte)slot, activation);
        }

        private SkillActivation BuildActivation(float charge)
        {
            Ray aim = avatar.Look.AimRay;
            Vector3 target = aim.GetPoint(maxAimDistance);

            int count = Physics.RaycastNonAlloc(aim, aimHits, maxAimDistance, aimMask, QueryTriggerInteraction.Ignore);
            Array.Sort(aimHits, 0, count, RaycastHitDistanceComparer.Instance);
            for (int i = 0; i < count; i++)
            {
                if (Context.IsSelf(aimHits[i].collider))
                    continue;
                target = aimHits[i].point;
                break;
            }

            return new SkillActivation
            {
                Origin = aim.origin,
                Direction = aim.direction,
                Target = target,
                Charge = charge
            };
        }

        [Rpc(SendTo.Server)]
        private void ActivateRpc(byte slotIndex, SkillActivation activation)
        {
            if (slotIndex >= SlotCount || slots[slotIndex] == null || !avatar.IsAlive)
                return;
            if ((activation.Origin - avatar.Look.CameraPivot.position).sqrMagnitude > maxOriginError * maxOriginError)
                return;

            activation.Direction = activation.Direction.sqrMagnitude > 0.0001f ? activation.Direction.normalized : transform.forward;
            activation.Charge = Mathf.Clamp01(activation.Charge);
            if (!slots[slotIndex].TryConsume(serverCooldownTolerance, stats.CooldownMultiplier))
                return;

            ExecuteOnServer((SkillSlot)slotIndex, activation);
        }

        private void ExecuteOnServer(SkillSlot slot, SkillActivation activation)
        {
            slots[(int)slot].Definition.OnServerExecute(Context, activation);
            ExecutedRpc((byte)slot, activation);
        }

        [Rpc(SendTo.NotOwner)]
        private void ExecutedRpc(byte slotIndex, SkillActivation activation)
        {
            var definition = slotIndex < SlotCount ? slots[slotIndex]?.Definition : null;
            if (definition == null)
                return;
            definition.OnRemoteExecute(Context, activation);
            AudioService.PlayAt(definition.castSound, transform.position);
            SkillExecuted?.Invoke((SkillSlot)slotIndex, definition);
        }

        /// <summary>Server: refills the slot holding this skill, on the server and on the owner (cooldown reset).</summary>
        public void RefillSkill(SkillDefinition definition)
        {
            if (!IsServer)
                return;
            for (int i = 0; i < SlotCount; i++)
            {
                if (slots[i] == null || slots[i].Definition != definition)
                    continue;
                slots[i].Refill();
                if (!IsOwner)
                    RefillRpc((byte)i);
            }
        }

        /// <summary>Server: advances the recharge of every slot but the primary, on the server and on the owner.</summary>
        public void ReduceCooldowns(float seconds)
        {
            if (!IsServer || seconds <= 0f)
                return;
            ApplyCooldownReduction(seconds);
            if (!IsOwner)
                ReduceCooldownsRpc(seconds);
        }

        [Rpc(SendTo.Owner)]
        private void ReduceCooldownsRpc(float seconds) => ApplyCooldownReduction(seconds);

        private void ApplyCooldownReduction(float seconds)
        {
            float multiplier = stats.CooldownMultiplier;
            for (int i = 1; i < SlotCount; i++) // 0 = primary
                slots[i]?.Tick(seconds, multiplier);
        }

        [Rpc(SendTo.Owner)]
        private void RefillRpc(byte slotIndex)
        {
            if (slotIndex < SlotCount)
                slots[slotIndex]?.Refill();
        }

        public override void OnNetworkDespawn() => StopAllCoroutines();
    }
}
