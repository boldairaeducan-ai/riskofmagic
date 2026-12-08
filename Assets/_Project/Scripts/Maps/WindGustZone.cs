using System.Collections.Generic;
using UnityEngine;

namespace RiskOfMagic.Maps
{
    /// <summary>
    /// Exposed area (bridge, crest) swept by periodic gusts along the zone's forward axis: warning (snow lifted) then a
    /// sideways push on players inside the box, unless an obstacle shelters them upwind. Read on each peer for its own
    /// player by PlayerMotor (movement is owner-authoritative); the cycle follows the server time, no NetworkObject.
    /// </summary>
    public class WindGustZone : MonoBehaviour
    {
        [SerializeField] private WindGustSettings settings;
        [SerializeField, Min(0f)] private float phaseOffset;
        [SerializeField] private Vector3 zoneCenter = new(0f, 2f, 0f);
        [SerializeField] private Vector3 zoneSize = new(8f, 5f, 20f);
        [SerializeField, Tooltip("Snow streaks; emission follows the gust.")] private ParticleSystem snow;

        private static readonly List<WindGustZone> Zones = new();

        /// <summary>0 outside a gust, 1 at full strength.</summary>
        public float Strength { get; private set; }
        public bool Warning { get; private set; }

        private void OnEnable() => Zones.Add(this);

        private void OnDisable() => Zones.Remove(this);

        /// <summary>Wind drift for a player standing at position (sum of the zones containing it, shelter excluded).</summary>
        public static Vector3 VelocityAt(Vector3 position, bool grounded)
        {
            Vector3 total = Vector3.zero;
            foreach (var zone in Zones)
            {
                if (zone.settings == null || zone.Strength <= 0f || !zone.Contains(position))
                    continue;
                Vector3 direction = zone.Direction;
                if (zone.Sheltered(position, direction))
                    continue;
                total += direction * (zone.settings.pushSpeed * zone.Strength * (grounded ? zone.settings.groundedFactor : 1f));
            }
            return total;
        }

        /// <summary>Acceleration used to follow the drift (largest of the zones, or a default).</summary>
        public static float Acceleration
        {
            get
            {
                float best = 0f;
                foreach (var zone in Zones)
                    if (zone.settings != null)
                        best = Mathf.Max(best, zone.settings.acceleration);
                return best > 0f ? best : 30f;
            }
        }

        private Vector3 Direction
        {
            get
            {
                var forward = transform.forward;
                forward.y = 0f;
                return forward.sqrMagnitude > 1e-4f ? forward.normalized : Vector3.forward;
            }
        }

        private void Update()
        {
            if (settings == null)
                return;
            double time = PeriodicTrap.ServerNow() + phaseOffset;
            float phase = (float)(time - System.Math.Floor(time / settings.period) * settings.period);
            Warning = phase < settings.warnDuration;
            float t = phase - settings.warnDuration;
            if (Warning || t > settings.gustDuration)
                Strength = 0f;
            else
                Strength = Mathf.Clamp01(Mathf.Min(t, settings.gustDuration - t) / settings.rampTime);

            if (snow != null)
            {
                var emission = snow.emission;
                emission.rateOverTime = Warning ? settings.warnSnowRate : settings.gustSnowRate * Strength;
            }
        }

        private bool Contains(Vector3 worldPosition)
        {
            Vector3 local = transform.InverseTransformPoint(worldPosition) - zoneCenter;
            Vector3 half = zoneSize * 0.5f;
            return Mathf.Abs(local.x) <= half.x && Mathf.Abs(local.y) <= half.y && Mathf.Abs(local.z) <= half.z;
        }

        private bool Sheltered(Vector3 position, Vector3 direction)
        {
            if (settings.shelterDistance <= 0f)
                return false;
            // From just upwind of the player's body, looking upwind at chest height.
            Vector3 origin = position + Vector3.up * 1.1f - direction * 0.6f;
            return Physics.Raycast(origin, -direction, out var hit, settings.shelterDistance, settings.shelterMask, QueryTriggerInteraction.Ignore)
                   && hit.collider is not CharacterController;
        }

        private void OnDrawGizmos()
        {
            Gizmos.color = new Color(0.6f, 0.85f, 1f, 0.6f);
            Gizmos.matrix = transform.localToWorldMatrix;
            Gizmos.DrawWireCube(zoneCenter, zoneSize);
            Gizmos.DrawLine(zoneCenter, zoneCenter + Vector3.forward * 3f);
        }
    }
}
