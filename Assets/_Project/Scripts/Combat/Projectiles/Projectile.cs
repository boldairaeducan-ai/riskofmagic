using System;
using System.Collections.Generic;
using RiskOfMagic.Audio;
using RiskOfMagic.Core;
using RiskOfMagic.Vfx;
using UnityEngine;

namespace RiskOfMagic.Combat.Projectiles
{
    /// <summary>
    /// Non-networked projectile simulated identically on every peer.
    /// Only the authoritative (server) instance deals damage; the others are visual.
    /// </summary>
    public class Projectile : MonoBehaviour
    {
        private static readonly RaycastHit[] hits = new RaycastHit[16];

        private readonly HashSet<Health> damaged = new();
        private static readonly List<Health> freezeTargets = new();
        private ProjectileDefinition definition;
        private DamageInfo damage;
        private bool authoritative;
        private Transform ignoreRoot;
        private Vector3 velocity;
        private float age;
        private float travelled;
        private float scale;
        private int pierced;
        private TrailRenderer[] trails;
        private Transform homingTarget;
        private bool returning;

        public static Projectile Launch(ProjectileDefinition definition, Vector3 origin, Vector3 direction, float scale,
            DamageInfo damage, bool authoritative, Transform ignoreRoot, float speedOverride = -1f, Transform homingTarget = null)
        {
            if (definition == null || definition.visualPrefab == null)
            {
                Debug.LogWarning("[Projectile] Missing definition or visual prefab.");
                return null;
            }

            direction = direction.sqrMagnitude > 0.0001f ? direction.normalized : Vector3.forward;
            var go = GameObjectPool.Spawn(definition.visualPrefab, origin, Quaternion.LookRotation(direction));
            if (!go.TryGetComponent(out Projectile projectile))
                projectile = go.AddComponent<Projectile>();
            projectile.Init(definition, direction, scale, damage, authoritative, ignoreRoot, speedOverride);
            projectile.homingTarget = homingTarget;
            AudioService.PlayAt(definition.fireSound, origin);
            return projectile;
        }

        private void Init(ProjectileDefinition def, Vector3 direction, float newScale, DamageInfo info, bool isAuthoritative, Transform ignore, float speedOverride)
        {
            definition = def;
            damage = info;
            authoritative = isAuthoritative;
            ignoreRoot = ignore;
            scale = newScale;
            velocity = direction * (speedOverride > 0f ? speedOverride : def.speed);
            age = 0f;
            travelled = 0f;
            pierced = 0;
            returning = false;
            damaged.Clear();
            transform.localScale = def.visualPrefab.transform.localScale * newScale;

            trails ??= GetComponentsInChildren<TrailRenderer>(true);
            foreach (var trail in trails)
                trail.Clear();
        }

        private void Update()
        {
            float dt = Time.deltaTime;
            age += dt;
            if (age >= definition.lifetime || (definition.maxRange > 0f && travelled >= definition.maxRange))
            {
                if (TryStartReturn())
                    return;
                if (definition.explodeOnExpire)
                    Impact(transform.position);
                else
                    Release();
                return;
            }

            if (returning)
            {
                if (ignoreRoot == null)
                {
                    Release();
                    return;
                }
                Vector3 toShooter = ignoreRoot.position + Vector3.up * 1.2f - transform.position;
                if (toShooter.magnitude <= Mathf.Max(1f, definition.speed * dt))
                {
                    Release();
                    return;
                }
                velocity = toShooter.normalized * definition.speed;
            }
            else
                velocity += Vector3.down * (definition.gravity * dt);
            if (!returning && homingTarget != null && definition.homingTurnRate > 0f)
            {
                Vector3 desired = homingTarget.position + Vector3.up - transform.position;
                velocity = Vector3.RotateTowards(velocity, desired.normalized * velocity.magnitude, definition.homingTurnRate * Mathf.Deg2Rad * dt, 0f);
            }
            Vector3 step = velocity * dt;
            float distance = step.magnitude;
            if (distance < 0.00001f)
                return;

            Vector3 position = transform.position;
            Vector3 direction = step / distance;
            int count = Physics.SphereCastNonAlloc(position, definition.radius, direction, hits, distance, definition.hitMask, QueryTriggerInteraction.Ignore);
            Array.Sort(hits, 0, count, RaycastHitDistanceComparer.Instance);

            for (int i = 0; i < count; i++)
            {
                var hit = hits[i];
                if (ignoreRoot != null && hit.collider.transform.IsChildOf(ignoreRoot))
                    continue;

                Vector3 point = hit.distance <= 0f ? position : hit.point;
                if (CombatUtility.TryGetDamageable(hit.collider, out var target))
                {
                    if (target.Team == damage.SourceTeam || !target.IsAlive || !damaged.Add(target.Health))
                        continue; // allies and already-hit targets don't block

                    if (authoritative)
                    {
                        var info = damage;
                        info.Point = point;
                        info.Direction = direction;
                        if (definition.backstabCritical && !info.IsCritical && RiskOfMagic.Skills.SkillContext.IsBehind(target.Health.transform, direction))
                        {
                            info.Amount *= definition.criticalMultiplier;
                            info.IsCritical = true;
                        }
                        else if (info.IsCritical && !Mathf.Approximately(definition.criticalMultiplier, 2f))
                            info.Amount *= definition.criticalMultiplier / 2f; // rolled criticals are already x2
                        if (definition.detonateSeals)
                            SealSystem.Detonate(target.Health, info, definition.sealDamageCoefficient, definition.sealHealFraction, definition.sealHealRadius, definition.sealVfx);
                        target.ApplyDamage(info);
                        if (definition.dot != null)
                            DotSystem.Apply(target.Health, definition.dot, info);
                        if (definition.freezeDuration > 0f && target.Health.TryGetComponent(out RiskOfMagic.Enemies.EnemyActor frozen))
                            frozen.Freeze(definition.freezeDuration);
                    }

                    if (pierced < definition.pierceCount)
                    {
                        pierced++;
                        continue;
                    }
                }
                else if (returning)
                {
                    continue; // a returning boomerang flies through walls
                }

                if (TryStartReturn())
                {
                    VfxUtility.Spawn(definition.impactVfx, point, Quaternion.identity, scale);
                    return;
                }
                Impact(point);
                return;
            }

            transform.position = position + step;
            travelled += distance;
            transform.rotation = Quaternion.LookRotation(velocity);
        }

        /// <summary>Boomerang: turns back toward the shooter once; enemies can be hit again on the way back.</summary>
        private bool TryStartReturn()
        {
            if (!definition.returnsToShooter || returning || ignoreRoot == null)
                return false;
            returning = true;
            damaged.Clear();
            pierced = 0;
            age = 0f;
            travelled = 0f;
            return true;
        }

        private void Impact(Vector3 point)
        {
            if (authoritative && definition.explosionRadius > 0f)
            {
                var info = damage;
                AreaDamage.Apply(point, definition.explosionRadius * scale, info, definition.hitMask, damaged, definition.dot);
                if (definition.freezeDuration > 0f)
                {
                    TargetFinder.FindHostiles(point, definition.explosionRadius * scale, damage.SourceTeam, freezeTargets, definition.hitMask);
                    foreach (var health in freezeTargets)
                        if (health.TryGetComponent(out RiskOfMagic.Enemies.EnemyActor enemy))
                            enemy.Freeze(definition.freezeDuration);
                }
            }
            VfxUtility.Spawn(definition.impactVfx, point, Quaternion.identity, scale);
            AudioService.PlayAt(definition.impactSound, point);
            Release();
        }

        private void Release() => GameObjectPool.Release(gameObject);
    }
}
