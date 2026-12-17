using System.Collections;
using System.Collections.Generic;
using RiskOfMagic.Combat;
using RiskOfMagic.Combat.Projectiles;
using RiskOfMagic.Core;
using RiskOfMagic.Enemies;
using RiskOfMagic.Enemies.Elites;
using RiskOfMagic.Items;
using RiskOfMagic.Player;
using RiskOfMagic.UI;
using RiskOfMagic.Vfx;
using Unity.Netcode;
using UnityEngine;
using UnityEngine.AI;
using Random = UnityEngine.Random;

namespace RiskOfMagic.Run.Sanctum
{
    /// <summary>
    /// Chaos altar holding up a SanctumBarrier (enemy team, no AI). Guarded by a pack spawned with it; the first hit
    /// awakens it: waves of hunting enemies every few seconds and a riposte (bolt volleys, fire nova) until it breaks.
    /// Its destruction opens its barrier and gives items to each player. Tuning: ChaosAltarSettings.
    /// </summary>
    [RequireComponent(typeof(Health))]
    public class SanctumAltar : NetworkBehaviour
    {
        [SerializeField] private ChaosAltarSettings tuning;
        [SerializeField] private GameObject visual;
        [SerializeField, Tooltip("Shown once awakened (flames, runes).")] private GameObject awakenedVisual;
        [SerializeField] private GameObject breakVfx;
        [SerializeField] private GameObject novaWarningVfx;
        [SerializeField] private GameObject novaVfx;
        [SerializeField] private Vector3 muzzleOffset = new(0f, 3.2f, 0f);

        private static readonly Color ChaosColor = new(1f, 0.25f, 0.15f);

        private readonly NetworkVariable<bool> awakened = new();
        private Health health;
        private int barrier;
        private float nextWave, nextBolt, nextNova;
        private bool broken;
        private SanctumAltarChains chains;

        /// <summary>Barrier of the site the altar stands on (the index itself is server only).</summary>
        private int NearestSiteBarrier()
        {
            int best = 0;
            float bestSqr = float.MaxValue;
            foreach (var site in FindObjectsByType<SanctumAltarSite>(FindObjectsSortMode.None))
            {
                float sqr = (site.transform.position - transform.position).sqrMagnitude;
                if (sqr < bestSqr)
                {
                    bestSqr = sqr;
                    best = site.barrier;
                }
            }
            return best;
        }

        public ChaosAltarSettings Settings => tuning;

        private void Awake() => health = GetComponent<Health>();

        /// <summary>Server, before Spawn().</summary>
        public void Setup(int barrierIndex, float maxHealth)
        {
            barrier = barrierIndex;
            health.SetBaseMaxHealth(maxHealth);
        }

        public override void OnNetworkSpawn()
        {
            health.Died += OnDied;
            awakened.OnValueChanged += OnAwakenedChanged;
            if (awakenedVisual != null)
                awakenedVisual.SetActive(awakened.Value);
            if (health.IsAlive)
            {
                chains = gameObject.AddComponent<SanctumAltarChains>();
                chains.Build(Settings, NearestSiteBarrier());
            }
            if (!IsServer)
                return;
            if (Settings != null)
                health.DamageTakenMultiplier = Settings.damageTaken;
            Health.ServerDamaged += OnServerDamaged;
            SpawnGuardians();
        }

        public override void OnNetworkDespawn()
        {
            health.Died -= OnDied;
            awakened.OnValueChanged -= OnAwakenedChanged;
            Health.ServerDamaged -= OnServerDamaged;
        }

        // ---------------------------------------------------------------- Server

        private static float Level => RunDifficulty.CurrentEnemyLevel;

        private float DamageScale => Settings != null ? 1f + Settings.damagePerLevel * (Level - 1f) : 1f;

        private void SpawnGuardians()
        {
            var settings = Settings;
            var director = CombatDirector.Instance;
            if (settings == null || director == null)
                return;
            float budget = settings.guardianCredits * Mathf.Sqrt(RunDifficulty.CurrentCoefficient);
            for (int i = 0; i < settings.guardianMax && budget > 0f; i++)
            {
                var card = director.PickAffordableCard(budget);
                if (card == null)
                    break;
                var elite = Random.value < settings.guardianEliteChance && GameCatalog.Instance != null ? GameCatalog.Instance.RollElite() : null;
                float cost = card.cost * (elite != null ? elite.costMultiplier : 1f);
                if (cost > budget)
                    elite = null;
                if (SpawnNear(card, elite, settings.guardianDistance, hunt: false) == null)
                    break;
                budget -= elite != null ? cost : card.cost;
            }
        }

        private void OnServerDamaged(Health victim, DamageInfo info)
        {
            if (victim != health || awakened.Value || broken || info.SourceTeam != Team.Player)
                return;
            awakened.Value = true;
            nextWave = Time.time + (Settings != null ? Settings.firstWaveDelay : 1.5f);
            nextBolt = Time.time + 1f;
            nextNova = Time.time + 3f;
            AnnounceRpc();
        }

        private void Update()
        {
            if (!IsServer || !IsSpawned || !awakened.Value || broken || Settings == null || !health.IsAlive)
                return;
            var settings = Settings;
            if (Time.time >= nextWave)
            {
                nextWave = Time.time + settings.waveInterval;
                SpawnWave(settings);
            }
            if (Time.time >= nextBolt)
            {
                nextBolt = Time.time + settings.boltInterval;
                FireBolts(settings);
            }
            if (Time.time >= nextNova)
            {
                nextNova = Time.time + settings.novaInterval;
                if (AnyPlayerWithin(settings.novaRadius + 2f))
                    StartCoroutine(Nova(settings));
            }
        }

        private void SpawnWave(ChaosAltarSettings settings)
        {
            var director = CombatDirector.Instance;
            if (director == null || CombatDirector.SpawnsLocked)
                return;
            float budget = settings.waveCredits * (1f + settings.waveCoefficientScaling * RunDifficulty.CurrentCoefficient);
            for (int i = 0; i < settings.waveMaxEnemies && budget > 0f; i++)
            {
                var card = director.PickAffordableCard(budget);
                if (card == null || SpawnNear(card, null, settings.waveDistance, hunt: true) == null)
                    break;
                budget -= card.cost;
            }
        }

        private EnemyActor SpawnNear(SpawnCard card, EliteAffix elite, Vector2 distance, bool hunt)
        {
            var director = CombatDirector.Instance;
            if (director == null || EnemyActor.Active.Count >= GameBalance.Instance.director.maxAliveEnemies)
                return null;
            for (int attempt = 0; attempt < 10; attempt++)
            {
                Vector2 dir = Random.insideUnitCircle.normalized * Random.Range(distance.x, distance.y);
                if (!NavMesh.SamplePosition(transform.position + new Vector3(dir.x, 0f, dir.y), out var hit, 3f, NavMesh.AllAreas))
                    continue;
                if (ChaosSanctum.BlocksSpawn(hit.position))
                    continue;
                var facing = Vector3.ProjectOnPlane(transform.position - hit.position, Vector3.up);
                var enemy = director.Spawn(card, hit.position, facing.sqrMagnitude > 0.01f ? Quaternion.LookRotation(-facing) : Quaternion.identity,
                    RunDifficulty.CurrentEnemyLevel, elite);
                if (hunt && enemy.TryGetComponent(out EnemyBrain brain))
                {
                    var target = NearestPlayer(hit.position, float.MaxValue);
                    if (target != null)
                        brain.Alert(target, false);
                }
                return enemy;
            }
            return null;
        }

        private void FireBolts(ChaosAltarSettings settings)
        {
            if (settings.boltProjectile == null)
                return;
            Vector3 origin = transform.TransformPoint(muzzleOffset);
            var target = NearestPlayer(origin, settings.boltRange);
            if (target == null)
                return;
            Vector3 direction = target.transform.position + Vector3.up - origin;
            var info = DamageInfo.Create(settings.boltDamage * DamageScale, DamageType.Fire, NetworkObject, Team.Enemy, origin, direction);
            int count = Mathf.Max(1, settings.boltCount);
            for (int i = 0; i < count; i++)
            {
                float angle = count > 1 ? Mathf.Lerp(-settings.boltSpread * 0.5f, settings.boltSpread * 0.5f, i / (count - 1f)) : 0f;
                ProjectileNetwork.FireServer(settings.boltProjectile, origin, Quaternion.AngleAxis(angle, Vector3.up) * direction, 1f, info, NetworkObject);
            }
        }

        private IEnumerator Nova(ChaosAltarSettings settings)
        {
            NovaWarningRpc(settings.novaRadius);
            yield return new WaitForSeconds(settings.novaWarning);
            if (broken || !health.IsAlive)
                yield break;
            NovaRpc(settings.novaRadius);
            var info = DamageInfo.Create(settings.novaDamage * DamageScale, DamageType.Fire, NetworkObject, Team.Enemy, transform.position, Vector3.up);
            AreaDamage.Apply(transform.position + Vector3.up, settings.novaRadius, info, Physics.DefaultRaycastLayers);
        }

        private bool AnyPlayerWithin(float radius) => NearestPlayer(transform.position, radius) != null;

        private static PlayerAvatar NearestPlayer(Vector3 from, float range)
        {
            PlayerAvatar best = null;
            float bestSqr = range * range;
            foreach (var player in PlayerAvatar.All)
            {
                if (player == null || !player.IsStanding)
                    continue;
                float sqr = (player.transform.position - from).sqrMagnitude;
                if (sqr <= bestSqr)
                {
                    bestSqr = sqr;
                    best = player;
                }
            }
            return best;
        }

        private void OnDied(DamageInfo info)
        {
            if (chains != null)
                chains.Break();
            foreach (var c in GetComponentsInChildren<Collider>())
                c.enabled = false;
            if (visual != null)
                visual.SetActive(false);
            if (awakenedVisual != null)
                awakenedVisual.SetActive(false);
            VfxUtility.Spawn(breakVfx, transform.position + Vector3.up * 1.5f, Quaternion.identity, 2f);
            if (!IsServer || broken)
                return;
            broken = true;
            StopAllCoroutines();
            if (SanctumEvent.Instance != null)
                SanctumEvent.Instance.OpenBarrier(barrier);
            if (Settings != null)
            {
                var rarity = Settings.rewardRarity;
                for (int i = 0; i < Settings.rewardsPerPlayer; i++)
                    ItemPickup.SpawnRewardForEachPlayer(() => rarity, transform.position + Quaternion.Euler(0f, i * 120f, 0f) * transform.forward * 3f);
            }
            StartCoroutine(DespawnLater());
        }

        private IEnumerator DespawnLater()
        {
            yield return new WaitForSeconds(1.5f);
            if (IsSpawned)
                NetworkObject.Despawn();
        }

        // ---------------------------------------------------------------- Every peer

        private void OnAwakenedChanged(bool previous, bool current)
        {
            if (awakenedVisual != null)
                awakenedVisual.SetActive(current);
        }

        [Rpc(SendTo.Everyone)]
        private void AnnounceRpc()
            => HudAnnouncements.Show("L'autel du chaos s'éveille", "Des démons affluent tant qu'il tient debout !", ChaosColor);

        [Rpc(SendTo.Everyone)]
        private void NovaWarningRpc(float radius)
        {
            if (novaWarningVfx != null)
                VfxUtility.Spawn(novaWarningVfx, transform.position + Vector3.up * 0.1f, Quaternion.identity, radius);
        }

        [Rpc(SendTo.Everyone)]
        private void NovaRpc(float radius)
        {
            if (novaVfx != null)
                VfxUtility.Spawn(novaVfx, transform.position + Vector3.up * 0.5f, Quaternion.identity, radius * 0.5f);
        }
    }
}
