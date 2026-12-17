using System.Collections.Generic;
using RiskOfMagic.Feedback;
using RiskOfMagic.Player;
using RiskOfMagic.Vfx;
using UnityEngine;

namespace RiskOfMagic.Enemies
{
    /// <summary>
    /// Cosmetic appearance of an enemy (every peer), timed on the replicated <see cref="EnemyActor.SpawnAnimationStart"/>:
    /// a ground sign with rumbling debris while the enemy is hidden (colliders off, invulnerable on the server), then its
    /// definition's <see cref="EnemySpawnStyle"/> (rise, drop, grow) applied to the root's children, a burst + flash when it
    /// shows and a squash when it settles. The brain holds still until the appearance ends.
    /// </summary>
    public class EnemySpawnAnimation : MonoBehaviour
    {
        private const float DescendHeight = 9f;
        private const float SettleDuration = 0.22f;
        private const float RumbleInterval = 0.09f;

        private EnemyActor actor;
        private bool begun, shown, settled;
        private Transform pivot;                                // holds the visuals while they move (see Begin)
        private readonly List<Transform> moved = new();
        private readonly List<Renderer> hiddenRenderers = new();
        private readonly List<Collider> disabledColliders = new();
        private float height = 2f;
        private float nextRumble;
        private GameObject sign;
        private LineRenderer thread;

        private void Awake() => actor = GetComponent<EnemyActor>();

        private void OnDestroy()
        {
            if (thread != null)
                Destroy(thread.gameObject);
            StopSign();
        }


        private void Update()
        {
            if (actor == null || !actor.IsSpawned)
                return;
            var def = actor.Definition;
            double start = actor.SpawnAnimationStart;
            if (def == null || start < 0.0 || def.spawnStyle == EnemySpawnStyle.Instant)
            {
                enabled = false;
                return;
            }

            float t = (float)(actor.NetworkManager.ServerTime.Time - start);
            float end = def.spawnTelegraph + def.spawnDuration;
            if (!begun)
            {
                begun = true;
                if (t >= end) // joined late: already there
                {
                    enabled = false;
                    return;
                }
                Begin(def, t);
            }

            if (t < def.spawnTelegraph)
            {
                Rumble(def, t / Mathf.Max(0.01f, def.spawnTelegraph));
                return;
            }
            if (!shown)
                Show(def);

            float k = Mathf.Clamp01((t - def.spawnTelegraph) / def.spawnDuration);
            if (k < 1f)
            {
                Pose(def.spawnStyle, k, 0f);
                UpdateThread(def);
                return;
            }
            if (!settled)
                Settle(def);
            float s = (t - end) / SettleDuration;
            if (s >= 1f)
            {
                Finish();
                return;
            }
            Pose(def.spawnStyle, 1f, s);
        }

        // ---------------------------------------------------------------- Phases

        private void Begin(EnemyDefinition def, float elapsed)
        {
            // Size before hiding: drives the rise/drop distance (local space of the root, which may be scaled).
            var bounds = new Bounds(transform.position, Vector3.zero);
            bool any = false;
            foreach (var r in GetComponentsInChildren<Renderer>())
            {
                if (!r.enabled)
                    continue;
                if (!any)
                    bounds = r.bounds;
                else
                    bounds.Encapsulate(r.bounds);
                any = true;
            }
            float scaleY = Mathf.Max(0.01f, transform.lossyScale.y);
            height = Mathf.Max(0.5f, (any ? bounds.size.y : 2f) / scaleY);

            // Children go under a pivot for the appearance: procedural motion, hit feedback and model scripts keep
            // driving their own local transforms, only the pivot is animated. Put back by Finish.
            pivot = new GameObject("SpawnPivot").transform;
            pivot.SetParent(transform, false);
            for (int i = transform.childCount - 1; i >= 0; i--)
            {
                var child = transform.GetChild(i);
                if (child != pivot)
                    moved.Add(child);
            }
            for (int i = moved.Count - 1; i >= 0; i--)
                moved[i].SetParent(pivot, false);

            float remaining = def.spawnTelegraph - elapsed;
            if (remaining > 0f)
            {
                foreach (var r in GetComponentsInChildren<Renderer>())
                    if (r.enabled)
                    {
                        r.enabled = false;
                        hiddenRenderers.Add(r);
                    }
                foreach (var c in GetComponentsInChildren<Collider>())
                    if (c.enabled)
                    {
                        c.enabled = false;
                        disabledColliders.Add(c);
                    }
                sign = SpawnEffect(def.spawnTelegraphVfx, Ground(), def.spawnVfxScale, remaining + def.spawnDuration * 0.6f);
            }
            Pose(def.spawnStyle, 0f, 0f);
        }

        /// <summary>Ground sign phase: debris kicked up faster and faster.</summary>
        private void Rumble(EnemyDefinition def, float progress)
        {
            if (Time.time < nextRumble)
                return;
            nextRumble = Time.time + Mathf.Lerp(RumbleInterval * 2f, RumbleInterval, progress);
            float radius = 0.6f * def.spawnVfxScale;
            Vector2 offset = Random.insideUnitCircle * radius;
            Vector3 point = Ground() + new Vector3(offset.x, 0f, offset.y);
            Vector3 up = def.spawnStyle == EnemySpawnStyle.Descend ? Vector3.down : Vector3.up;
            if (def.spawnStyle == EnemySpawnStyle.Descend)
                point += Vector3.up * DescendHeight * transform.lossyScale.y;
            HitSparks.Burst(point, up, StyleColor(def.spawnStyle), Mathf.RoundToInt(Mathf.Lerp(2f, 6f, progress)), 0.7f, 0.9f);
        }

        private void Show(EnemyDefinition def)
        {
            shown = true;
            foreach (var r in hiddenRenderers)
                if (r != null)
                    r.enabled = true;
            hiddenRenderers.Clear();
            if (actor.Health == null || actor.Health.IsAlive)
                foreach (var c in disabledColliders)
                    if (c != null)
                        c.enabled = true;
            disabledColliders.Clear();

            Color color = StyleColor(def.spawnStyle);
            bool descend = def.spawnStyle == EnemySpawnStyle.Descend;
            Vector3 burstAt = descend ? transform.position + Vector3.up * DescendHeight * transform.lossyScale.y : Ground();
            SpawnEffect(def.spawnBurstVfx, burstAt, def.spawnVfxScale, 3f);
            HitSparks.Burst(burstAt + Vector3.up * 0.2f, descend ? Vector3.down : Vector3.up, color, Mathf.RoundToInt(22 * def.spawnVfxScale), 1.4f, 1.3f);
            actor.Flash(Color.Lerp(color, Color.white, 0.5f), 0.45f);
            if (descend)
                CreateThread();
            Shake(def.spawnShake);
        }

        /// <summary>Touchdown: dust ring, a stronger flash and a small shake for heavy enemies.</summary>
        private void Settle(EnemyDefinition def)
        {
            settled = true;
            StopSign();
            if (thread != null)
                Destroy(thread.gameObject);
            Color dust = Color.Lerp(StyleColor(def.spawnStyle), new Color(0.75f, 0.7f, 0.62f), 0.6f);
            HitSparks.Burst(Ground() + Vector3.up * 0.1f, Vector3.up, dust, Mathf.RoundToInt(16 * def.spawnVfxScale), 1f, 1.2f);
            actor.Flash(Color.white, 0.2f);
            Shake(def.spawnShake * 0.6f);
        }

        private void Finish()
        {
            Restore();
            enabled = false;
        }

        private void Restore()
        {
            if (pivot == null)
                return;
            int index = 0;
            for (int i = moved.Count - 1; i >= 0; i--) // original sibling order
                if (moved[i] != null && moved[i].parent == pivot)
                {
                    moved[i].SetParent(transform, false);
                    moved[i].SetSiblingIndex(index++);
                }
            while (pivot.childCount > 0) // added during the appearance (status effects)
                pivot.GetChild(0).SetParent(transform, false);
            moved.Clear();
            Destroy(pivot.gameObject);
            pivot = null;
        }

        // ---------------------------------------------------------------- Motion

        /// <param name="k">Appearance progress 0..1.</param>
        /// <param name="settle">After the appearance: 0..1 of the squash-and-recover.</param>
        private void Pose(EnemySpawnStyle style, float k, float settle)
        {
            if (pivot == null)
                return;
            Vector3 offset = Vector3.zero;
            Vector3 scale = Vector3.one;
            float yaw = 0f;
            switch (style)
            {
                case EnemySpawnStyle.Emerge:
                    // Claws out of the soil: fast start, overshoots above the ground, falls back.
                    offset.y = -height * (1f - EaseOutBack(k, 1.8f));
                    offset.x = Mathf.Sin(k * 70f) * 0.06f * (1f - k);
                    scale = new Vector3(Mathf.Lerp(0.85f, 1f, k), Mathf.Lerp(1.15f, 1f, k), Mathf.Lerp(0.85f, 1f, k));
                    break;
                case EnemySpawnStyle.ShadowPool:
                    // Slides up out of the shadow, thin first.
                    offset.y = -height * Mathf.Pow(1f - k, 3f);
                    scale = new Vector3(Mathf.Lerp(0.6f, 1f, k), Mathf.Lerp(1.3f, 1f, k), Mathf.Lerp(0.6f, 1f, k));
                    break;
                case EnemySpawnStyle.Mist:
                    // Grows out of the mist with a half turn, overshooting its size.
                    scale = Vector3.one * Mathf.LerpUnclamped(0.05f, 1f, EaseOutBack(k, 2.2f));
                    yaw = (1f - EaseOutCubic(k)) * -180f;
                    break;
                case EnemySpawnStyle.Descend:
                    // Drops on its thread, accelerating, stretched by the speed.
                    offset.y = DescendHeight * (1f - k * k);
                    float stretch = Mathf.Lerp(1f, 1.35f, k * k);
                    scale = new Vector3(1f / Mathf.Sqrt(stretch), stretch, 1f / Mathf.Sqrt(stretch));
                    break;
                case EnemySpawnStyle.FlamePillar:
                    // Stretches up inside the flame column, then snaps to shape.
                    float s = EaseOutBack(k, 2f);
                    scale = new Vector3(Mathf.Lerp(0.3f, 1f, EaseOutCubic(k)), Mathf.LerpUnclamped(0.05f, 1f, s), Mathf.Lerp(0.3f, 1f, EaseOutCubic(k)));
                    yaw = (1f - EaseOutCubic(k)) * 360f;
                    break;
            }
            if (settle > 0f)
            {
                // Squash on touchdown, then a damped wobble back to shape.
                float w = Mathf.Sin(settle * Mathf.PI * 2.5f) * (1f - settle);
                scale = new Vector3(1f + 0.14f * w, 1f - 0.18f * w, 1f + 0.14f * w);
                offset = Vector3.zero;
                yaw = 0f;
            }
            pivot.localPosition = offset;
            pivot.localRotation = Quaternion.Euler(0f, yaw, 0f);
            pivot.localScale = scale;
        }

        // ---------------------------------------------------------------- Effects

        /// <summary>
        /// Pooled generated effect (TimedEffect) or plugged art (particle pack): instantiated, emission stopped at the end
        /// of the sign, destroyed a bit later.
        /// </summary>
        private static GameObject SpawnEffect(GameObject prefab, Vector3 position, float scale, float lifetime)
        {
            if (prefab == null)
                return null;
            if (prefab.GetComponent<TimedEffect>() != null)
            {
                var pooled = VfxUtility.Spawn(prefab, position, Quaternion.identity, scale);
                if (pooled != null && pooled.TryGetComponent(out TimedEffect timed))
                    timed.SetLifetimeForThisUse(lifetime);
                return null; // released by its TimedEffect
            }
            var go = Instantiate(prefab, position, prefab.transform.rotation);
            go.transform.localScale = prefab.transform.localScale * scale;
            Destroy(go, lifetime + 2.5f);
            return go;
        }

        private void StopSign()
        {
            if (sign == null)
                return;
            foreach (var particles in sign.GetComponentsInChildren<ParticleSystem>())
                particles.Stop(true, ParticleSystemStopBehavior.StopEmitting);
            sign = null;
        }

        /// <summary>Spider thread from the sky to the body while it drops.</summary>
        private void CreateThread()
        {
            var config = HitFeedbackConfig.Instance;
            if (config == null || config.sparkMaterial == null)
                return;
            var go = new GameObject("SpawnThread");
            thread = go.AddComponent<LineRenderer>();
            thread.sharedMaterial = config.sparkMaterial;
            thread.positionCount = 2;
            thread.widthMultiplier = 0.035f;
            thread.startColor = thread.endColor = new Color(0.9f, 0.95f, 1f, 0.8f);
            thread.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            thread.receiveShadows = false;
        }

        private void UpdateThread(EnemyDefinition def)
        {
            if (thread == null || pivot == null)
                return;
            Vector3 top = transform.position + Vector3.up * (DescendHeight + 6f) * transform.lossyScale.y;
            Vector3 body = pivot.position + Vector3.up * height * 0.8f * transform.lossyScale.y;
            thread.SetPosition(0, top);
            thread.SetPosition(1, body);
        }

        private void Shake(float amount)
        {
            if (amount <= 0f || PlayerAvatar.Local == null || PlayerAvatar.Local.Look == null || PlayerAvatar.Local.Look.Effects == null)
                return;
            float distance = Vector3.Distance(PlayerAvatar.Local.transform.position, transform.position);
            PlayerAvatar.Local.Look.Effects.AddTrauma(amount * Mathf.Clamp01(1f - distance / 50f));
        }

        private static Color StyleColor(EnemySpawnStyle style) => style switch
        {
            EnemySpawnStyle.Emerge => new Color(0.85f, 0.62f, 0.38f),
            EnemySpawnStyle.ShadowPool => new Color(0.55f, 0.25f, 0.9f),
            EnemySpawnStyle.Mist => new Color(0.6f, 0.8f, 1f),
            EnemySpawnStyle.Descend => new Color(0.7f, 1f, 0.45f),
            EnemySpawnStyle.FlamePillar => new Color(1f, 0.5f, 0.12f),
            _ => Color.white
        };

        private Vector3 Ground() => transform.position + Vector3.up * 0.05f;

        private static float EaseOutBack(float k, float overshoot)
        {
            float c3 = overshoot + 1f;
            float x = k - 1f;
            return 1f + c3 * x * x * x + overshoot * x * x;
        }

        private static float EaseOutCubic(float k) => 1f - Mathf.Pow(1f - k, 3f);
    }
}
