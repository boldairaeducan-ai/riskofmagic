using System.Collections.Generic;
using RiskOfMagic.Core;
using RiskOfMagic.Equipment;
using RiskOfMagic.Interaction;
using RiskOfMagic.Player;
using Unity.Netcode;
using UnityEngine;

namespace RiskOfMagic.Items
{
    /// <summary>
    /// Floating pickup.
    /// Choice pickups (chests, event rewards) carry a rarity: walking into one offers its player a choice between two
    /// items of that rarity (ChoiceMenu), rolled once; closing the menu leaves it on the ground (walk in again to reopen).
    /// A choice pickup can be reserved for one player: it only exists on that client and only they can take it.
    /// Fixed-item pickups are taken by the first living player walking into them; equipment requires an interaction (E).
    /// </summary>
    public class ItemPickup : NetworkBehaviour, IInteractable
    {
        private static readonly int ColorId = Shader.PropertyToID("_Color");
        private static readonly int BaseColorId = Shader.PropertyToID("_BaseColor");
        private static readonly List<ItemPickup> active = new();

        [SerializeField] private Transform floatingVisual;
        [SerializeField] private float pickupRadius = 1.6f;
        [SerializeField] private float pickupDelay = 0.6f;
        [SerializeField] private float floatHeight = 0.8f;
        [SerializeField] private float bobAmplitude = 0.2f;
        [SerializeField] private float spinSpeed = 90f;

        private readonly NetworkVariable<int> itemIndex = new(-1);
        private readonly NetworkVariable<int> equipmentIndex = new(-1);
        private readonly NetworkVariable<Vector3> launchFrom = new();
        private readonly NetworkVariable<int> choiceRarity = new(-1);
        private readonly NetworkVariable<ulong> reservedFor = new(ulong.MaxValue);
        private const int ChoiceCount = 2;
        private int[] offer;                                   // server: rolled at the first touch, kept until taken
        private readonly HashSet<ulong> inside = new();        // server: players inside the radius (re-entering reopens)

        /// <summary>Raised on the chooser's machine: (pickup, offered item indices in the GameCatalog).</summary>
        public static event System.Action<ItemPickup, int[]> LocalChoiceOffered;
        private MaterialPropertyBlock propertyBlock;
        private float spawnTime;
        private Transform beam;
        private bool beamIsArt;
        private bool landed = true;
        private float landedAt = -10f;
        private float beamHeight = 3f;
        private Vector3 visualScale = Vector3.one;
        private const float LaunchDuration = 0.55f;
        private const float BounceDuration = 0.5f;
        private const float BounceHeight = 0.4f;
        private const float SquashDuration = 0.4f;
        private const float TrailInterval = 0.04f;
        private float nextTrail;
        private const float BeamGrowDuration = 0.35f;

        public static IReadOnlyList<ItemPickup> Active => active;

        public ItemDefinition Item => GameCatalog.Instance != null ? GameCatalog.Instance.GetItem(itemIndex.Value) : null;
        public EquipmentDefinition Equipment => GameCatalog.Instance != null ? GameCatalog.Instance.GetEquipment(equipmentIndex.Value) : null;
        public bool IsChoice => choiceRarity.Value >= 0;
        public ItemRarity ChoiceRarity => (ItemRarity)Mathf.Max(0, choiceRarity.Value);
        /// <summary>Reserved pickups only show for their player (the host holds every copy but hides the others').</summary>
        public bool IsVisibleToLocal => reservedFor.Value == ulong.MaxValue || NetworkManager == null || NetworkManager.LocalClientId == reservedFor.Value;
        public string DisplayName => !IsVisibleToLocal ? string.Empty
            : IsChoice ? $"Objet {ItemDefinition.GetRarityName(ChoiceRarity).ToLowerInvariant()}"
            : Item != null ? Item.displayName : Equipment != null ? Equipment.displayName : string.Empty;
        public Color DisplayColor => IsChoice ? ItemDefinition.GetRarityColor(ChoiceRarity)
            : Item != null ? ItemDefinition.GetRarityColor(Item.rarity) : EquipmentDefinition.DisplayColor;
        public Vector3 VisualPosition => transform.position + Vector3.up * floatHeight;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetStatics()
        {
            active.Clear();
            LocalChoiceOffered = null;
        }

        /// <summary>
        /// Server only: a choice pickup of <paramref name="rarity"/>. <paramref name="reservedClient"/> = only this player
        /// sees and takes it (ulong.MaxValue = anyone). <paramref name="launchFrom"/>: flies from there (chest opening).
        /// </summary>
        public static ItemPickup SpawnChoice(ItemRarity rarity, Vector3 position, ulong reservedClient = ulong.MaxValue, Vector3? launchFrom = null)
        {
            var prefab = GameCatalog.Instance != null ? GameCatalog.Instance.PickupPrefab : null;
            if (prefab == null)
            {
                Debug.LogError("[ItemPickup] GameCatalog has no pickup prefab.");
                return null;
            }
            var pickup = Instantiate(prefab, position, Quaternion.identity);
            pickup.choiceRarity.Value = (int)rarity;
            pickup.reservedFor.Value = reservedClient;
            if (launchFrom.HasValue)
                pickup.launchFrom.Value = launchFrom.Value;
            if (reservedClient != ulong.MaxValue)
                pickup.NetworkObject.CheckObjectVisibility = client => client == reservedClient; // other clients never get it
            pickup.NetworkObject.Spawn(true);
            return pickup;
        }

        /// <summary>
        /// Server only: one reserved choice pickup per player around <paramref name="center"/> (event rewards: boss, tomb,
        /// altars). <paramref name="rollRarity"/> is called once per player.
        /// </summary>
        public static void SpawnRewardForEachPlayer(System.Func<ItemRarity> rollRarity, Vector3 center)
        {
            var players = PlayerAvatar.All;
            for (int i = 0; i < players.Count; i++)
            {
                var player = players[i];
                if (player == null)
                    continue;
                float angle = i * Mathf.PI * 2f / Mathf.Max(1, players.Count);
                Vector3 offset = players.Count > 1 ? new Vector3(Mathf.Cos(angle), 0f, Mathf.Sin(angle)) * 1.5f : Vector3.zero;
                Vector3 position = center + offset;
                if (UnityEngine.AI.NavMesh.SamplePosition(position, out var hit, 3f, UnityEngine.AI.NavMesh.AllAreas))
                    position = hit.position;
                SpawnChoice(rollRarity(), position, player.OwnerClientId, center + Vector3.up * 1.5f);
            }
        }

        /// <summary>Server only, uses GameCatalog.PickupPrefab. <paramref name="launchFrom"/>: flies from there in an arc.</summary>
        public static ItemPickup SpawnItem(ItemDefinition item, Vector3 position, Vector3? launchFrom = null)
            => Spawn(position, launchFrom, p => p.Initialize(item));

        /// <summary>Server only, uses GameCatalog.PickupPrefab. <paramref name="launchFrom"/>: flies from there in an arc.</summary>
        public static ItemPickup SpawnEquipment(EquipmentDefinition equipment, Vector3 position, Vector3? launchFrom = null)
            => Spawn(position, launchFrom, p => p.Initialize(equipment));

        private static ItemPickup Spawn(Vector3 position, Vector3? launchFrom, System.Action<ItemPickup> init)
        {
            var prefab = GameCatalog.Instance != null ? GameCatalog.Instance.PickupPrefab : null;
            if (prefab == null)
            {
                Debug.LogError("[ItemPickup] GameCatalog has no pickup prefab.");
                return null;
            }
            var pickup = Instantiate(prefab, position, Quaternion.identity);
            init(pickup);
            if (launchFrom.HasValue)
                pickup.launchFrom.Value = launchFrom.Value;
            pickup.NetworkObject.Spawn(true);
            return pickup;
        }

        /// <summary>Server, before Spawn(): the visual flies from this point to the pickup in an arc (chest opening).</summary>
        public void SetLaunchOrigin(Vector3 worldPosition) => launchFrom.Value = worldPosition;

        /// <summary>Server, before Spawn().</summary>
        public void Initialize(ItemDefinition item) => itemIndex.Value = GameCatalog.Instance.IndexOf(item);

        /// <summary>Server, before Spawn().</summary>
        public void Initialize(EquipmentDefinition equipment) => equipmentIndex.Value = GameCatalog.Instance.IndexOf(equipment);

        public override void OnNetworkSpawn()
        {
            active.Add(this);
            spawnTime = Time.time;
            itemIndex.OnValueChanged += OnContentChanged;
            equipmentIndex.OnValueChanged += OnContentChanged;
            choiceRarity.OnValueChanged += OnContentChanged;
            landed = launchFrom.Value == Vector3.zero;
            if (landed)
                landedAt = Time.time - 10f; // no arc: beam already up, no bounce
            if (floatingVisual != null)
                visualScale = floatingVisual.localScale;
            ApplyVisual();
        }

        public override void OnNetworkDespawn()
        {
            // Picked up (or cleared): a flash in the rarity color.
            if ((Item != null || Equipment != null || IsChoice) && IsVisibleToLocal)
            {
                var slot = ArtLibrary.Juice?.itemPickup;
                if (slot != null && slot.IsSet)
                    slot.Spawn(VisualPosition, Quaternion.identity);
                else
                    RiskOfMagic.Feedback.HitSparks.Burst(VisualPosition, Vector3.up, DisplayColor, 22, 1.1f, 1.3f);
            }
            active.Remove(this);
            itemIndex.OnValueChanged -= OnContentChanged;
            equipmentIndex.OnValueChanged -= OnContentChanged;
            choiceRarity.OnValueChanged -= OnContentChanged;
        }

        // ---------------------------------------------------------------- Choice (server)

        private bool MayTake(PlayerAvatar player)
            => player != null && player.IsAlive && (reservedFor.Value == ulong.MaxValue || player.OwnerClientId == reservedFor.Value);

        /// <summary>Server: walking into the pickup offers the choice; leaving and coming back offers it again.</summary>
        private void UpdateChoiceTouches()
        {
            foreach (var player in PlayerAvatar.All)
            {
                if (!MayTake(player))
                    continue;
                Vector3 offset = player.transform.position + Vector3.up * 0.9f - VisualPosition;
                bool touching = offset.sqrMagnitude <= pickupRadius * pickupRadius;
                if (touching && inside.Add(player.OwnerClientId))
                    SendOffer(player);
                else if (!touching && offset.sqrMagnitude > (pickupRadius + 1f) * (pickupRadius + 1f))
                    inside.Remove(player.OwnerClientId);
            }
        }

        private void SendOffer(PlayerAvatar player)
        {
            if (offer == null)
            {
                var catalog = GameCatalog.Instance;
                var items = catalog.RollDistinctItems(ChoiceRarity, ChoiceCount);
                if (items.Count == 0)
                {
                    NetworkObject.Despawn();
                    return;
                }
                offer = new int[items.Count];
                for (int i = 0; i < items.Count; i++)
                    offer[i] = catalog.IndexOf(items[i]);
            }
            OfferRpc(offer, RpcTarget.Single(player.OwnerClientId, RpcTargetUse.Temp));
        }

        [Rpc(SendTo.SpecifiedInParams)]
        private void OfferRpc(int[] itemIndices, RpcParams rpcParams = default) => LocalChoiceOffered?.Invoke(this, itemIndices);

        /// <summary>Called by the chooser's UI.</summary>
        public void Choose(int choice) => ChooseRpc(choice);

        [Rpc(SendTo.Server)]
        private void ChooseRpc(int choice, RpcParams rpcParams = default)
        {
            var player = PlayerAvatar.FindByClient(rpcParams.Receive.SenderClientId);
            if (!IsSpawned || offer == null || choice < 0 || choice >= offer.Length || !MayTake(player))
                return;
            if ((player.transform.position - transform.position).sqrMagnitude > 12f * 12f)
                return; // walked away (the menu is closed client-side too)
            var item = GameCatalog.Instance.GetItem(offer[choice]);
            if (item == null)
                return;
            player.Inventory.AddItem(item);
            NetworkObject.Despawn();
        }

        // ---------------------------------------------------------------- Equipment interaction

        public bool CanInteract(PlayerAvatar player) => Equipment != null && player.IsAlive && player.Equipment != null;

        public string GetPrompt(PlayerAvatar player)
            => Equipment != null ? $"[E] Prendre {Equipment.displayName} (équipement)" : string.Empty;

        public void Interact(PlayerAvatar player)
        {
            var equipment = Equipment;
            if (!IsServer || equipment == null || player.Equipment == null)
                return;
            NetworkObject.Despawn();
            player.Equipment.SetEquipment(equipment);
        }

        // ---------------------------------------------------------------- Visuals & item pickup

        private void OnContentChanged(int previous, int current) => ApplyVisual();

        private void ApplyVisual()
        {
            if (floatingVisual == null || (Item == null && Equipment == null && !IsChoice))
                return;
            if (!IsVisibleToLocal)
            {
                // Someone else's reward (host only: other clients don't even have it).
                foreach (var r in GetComponentsInChildren<Renderer>(true))
                    r.enabled = false;
                return;
            }
            var color = DisplayColor;
            propertyBlock ??= new MaterialPropertyBlock();
            foreach (var r in floatingVisual.GetComponentsInChildren<Renderer>())
            {
                r.GetPropertyBlock(propertyBlock);
                propertyBlock.SetColor(ColorId, color);
                propertyBlock.SetColor(BaseColorId, color);
                r.SetPropertyBlock(propertyBlock);
            }
            EnsureBeam(color);
        }

        /// <summary>Light beam in the rarity color, visible from afar (taller for rarer items).</summary>
        private void EnsureBeam(Color color)
        {
            var config = RiskOfMagic.Feedback.HitFeedbackConfig.Instance;
            var art = Item != null ? ArtLibrary.FindRarity(Item.rarity) : IsChoice ? ArtLibrary.FindRarity(ChoiceRarity) : null;
            if (art != null && art.beam != null)
            {
                // Plugged beam for this rarity: used as is (child of the pickup, not scaled or tinted).
                if (beam == null)
                {
                    beam = Instantiate(art.beam, transform, false).transform;
                    beamIsArt = true;
                    beam.gameObject.SetActive(landed);
                }
                return;
            }
            if (config == null || config.sparkMaterial == null)
                return;
            if (beam == null)
            {
                var go = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
                go.name = "RarityBeam";
                Destroy(go.GetComponent<Collider>());
                go.transform.SetParent(transform, false);
                var renderer = go.GetComponent<Renderer>();
                renderer.sharedMaterial = config.sparkMaterial;
                renderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                renderer.receiveShadows = false;
                beam = go.transform;
            }
            ItemRarity? beamRarity = Item != null ? Item.rarity : IsChoice ? (ItemRarity?)ChoiceRarity : null;
            beamHeight = beamRarity == null ? 3f : beamRarity.Value switch
            {
                ItemRarity.Common => 2.5f,
                ItemRarity.Uncommon => 4f,
                ItemRarity.Rare => 7f,
                _ => 9f // legendary, boss
            };
            UpdateBeam();
            var block = new MaterialPropertyBlock();
            var glow = new Color(color.r, color.g, color.b, 0.35f) * new Color(config.sparkGlow, config.sparkGlow, config.sparkGlow, 1f);
            block.SetColor(ColorId, glow);
            block.SetColor(BaseColorId, glow);
            beam.GetComponent<Renderer>().SetPropertyBlock(block);
        }

        /// <summary>Flies from the chest to the resting point in an arc, then lands with a burst.</summary>
        private void AnimateLaunch()
        {
            float t = (Time.time - spawnTime) / LaunchDuration;
            if (t >= 1f)
            {
                landed = true;
                landedAt = Time.time;
                floatingVisual.localScale = visualScale;
                if (beam != null && beamIsArt)
                    beam.gameObject.SetActive(true);
                if (!IsVisibleToLocal)
                    return;
                float power = RarityPower;
                var slot = ArtLibrary.Juice?.itemLanding;
                if (slot != null && slot.IsSet)
                    slot.Spawn(VisualPosition, Quaternion.identity, Mathf.Lerp(1f, 1.6f, (power - 1f) / 1.8f));
                RiskOfMagic.Feedback.HitSparks.Burst(VisualPosition, Vector3.up, DisplayColor, Mathf.RoundToInt(14 * power), 0.8f * power, 1.2f);
                var local = RiskOfMagic.Player.PlayerAvatar.Local;
                if (power >= 2f && local != null && local.Look != null && local.Look.Effects != null) // rare and above thump
                    local.Look.Effects.AddTrauma(0.12f * power * Mathf.Clamp01(1f - Vector3.Distance(local.transform.position, VisualPosition) / 25f));
                RiskOfMagic.Audio.AudioService.PlayAt(RiskOfMagic.Audio.AudioService.Config != null ? RiskOfMagic.Audio.AudioService.Config.itemLanding : null, VisualPosition);
                return;
            }
            Vector3 from = launchFrom.Value;
            Vector3 to = floatingVisual.position;
            Vector3 position = Vector3.Lerp(from, to, t) + Vector3.up * (Mathf.Sin(t * Mathf.PI) * 2.2f);
            floatingVisual.position = position;
            // Stretched along the flight, rarity-coloured spark trail.
            float grow = Mathf.Lerp(0.3f, 1f, Mathf.Clamp01(t * 2f));
            float stretch = 1f + 0.25f * Mathf.Sin(t * Mathf.PI);
            floatingVisual.localScale = Vector3.Scale(visualScale, new Vector3(grow / Mathf.Sqrt(stretch), grow * stretch, grow / Mathf.Sqrt(stretch)));
            if (Time.time >= nextTrail && IsVisibleToLocal)
            {
                nextTrail = Time.time + TrailInterval;
                RiskOfMagic.Feedback.HitSparks.Burst(position, Vector3.up, DisplayColor, Mathf.RoundToInt(2 * RarityPower), 0.25f, 0.7f);
            }
        }

        /// <summary>Landing burst strength: 1 (common) to ~2.8 (legendary / boss).</summary>
        private float RarityPower
        {
            get
            {
                ItemRarity? rarity = Item != null ? Item.rarity : IsChoice ? (ItemRarity?)ChoiceRarity : null;
                return rarity switch
                {
                    ItemRarity.Uncommon => 1.4f,
                    ItemRarity.Rare => 2f,
                    ItemRarity.Legendary or ItemRarity.Boss => 2.8f,
                    _ => 1f
                };
            }
        }

        /// <summary>Generated beam: grows out of the ground after the landing, then pulses.</summary>
        private void UpdateBeam()
        {
            if (beam == null || beamIsArt)
                return;
            float grow = landed ? Mathf.Clamp01((Time.time - landedAt) / BeamGrowDuration) : 0f;
            grow = 1f - (1f - grow) * (1f - grow);
            float pulse = 1f + Mathf.Sin(Time.time * 3f) * 0.25f;
            float flare = 1f + 2.5f * (1f - grow) * (landed ? 1f : 0f); // shoots out wide, then thins to a laser
            float height = Mathf.Max(0.001f, beamHeight * grow);
            beam.localPosition = Vector3.up * height;
            beam.localScale = new Vector3(0.12f * pulse * flare, height, 0.12f * pulse * flare); // cylinder = 2 m tall at scale 1
        }

        private void Update()
        {
            if (floatingVisual != null)
            {
                // Small decaying double hop right after the landing.
                float bounce = 0f;
                float since = Time.time - landedAt;
                if (landed && since < BounceDuration)
                {
                    float b = since / BounceDuration;
                    bounce = Mathf.Abs(Mathf.Sin(b * Mathf.PI * 2f)) * BounceHeight * (1f - b);
                }
                floatingVisual.localPosition = Vector3.up * (floatHeight + bounce + Mathf.Sin(Time.time * 2f) * bobAmplitude);
                // Tumbles fast in flight, then spins down to the idle turn.
                float spin = landed ? Mathf.Lerp(spinSpeed * 6f, spinSpeed, Mathf.Clamp01(since / 0.6f)) : spinSpeed * 6f;
                floatingVisual.Rotate(0f, spin * Time.deltaTime, 0f, Space.World);
                if (landed && since < SquashDuration)
                {
                    // Squash on impact, damped wobble back to shape.
                    float k = since / SquashDuration;
                    float w = Mathf.Sin(k * Mathf.PI * 2.5f) * (1f - k);
                    floatingVisual.localScale = Vector3.Scale(visualScale, new Vector3(1f + 0.35f * w, 1f - 0.3f * w, 1f + 0.35f * w));
                }
                else if (landed && since < SquashDuration + 0.1f)
                    floatingVisual.localScale = visualScale;
                if (!landed)
                    AnimateLaunch();
            }
            UpdateBeam();

            if (!IsServer || !IsSpawned || Time.time < spawnTime + pickupDelay)
                return;
            if (IsChoice)
            {
                UpdateChoiceTouches();
                return;
            }
            var item = Item;
            if (item == null)
                return;

            foreach (var player in PlayerAvatar.All)
            {
                if (!player.IsAlive)
                    continue;
                Vector3 offset = player.transform.position + Vector3.up * 0.9f - VisualPosition;
                if (offset.sqrMagnitude > pickupRadius * pickupRadius)
                    continue;
                player.Inventory.AddItem(item);
                NetworkObject.Despawn();
                return;
            }
        }
    }
}
