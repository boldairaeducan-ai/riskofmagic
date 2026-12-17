using UnityEngine;

namespace RiskOfMagic.Maps
{
    /// <summary>
    /// Cosmetic will-o'-the-wisp (every peer, local time): drifts slowly around its placed position, bobs, and its light
    /// breathes and sometimes gutters out for a moment. No collider, not networked.
    /// </summary>
    public class HauntedWisp : MonoBehaviour
    {
        [SerializeField] private float driftRadius = 2.5f;
        [SerializeField] private float driftSpeed = 0.15f;
        [SerializeField] private float bobHeight = 0.5f;
        [SerializeField, Range(0f, 1f)] private float pulse = 0.45f;

        private Vector3 origin;
        private Light glow;
        private float baseIntensity, seed;

        private void Awake()
        {
            origin = transform.localPosition;
            glow = GetComponentInChildren<Light>();
            if (glow != null)
                baseIntensity = glow.intensity;
            seed = Random.value * 100f;
        }

        private void Update()
        {
            float t = Time.time;
            float scale = transform.parent != null ? Mathf.Max(0.01f, transform.parent.lossyScale.x) : 1f;
            float r = driftRadius / scale;
            var offset = new Vector3(
                (Mathf.PerlinNoise(seed, t * driftSpeed) * 2f - 1f) * r,
                Mathf.Sin(t * 0.9f + seed) * bobHeight / scale,
                (Mathf.PerlinNoise(seed + 31f, t * driftSpeed) * 2f - 1f) * r);
            transform.localPosition = origin + offset;
            if (glow == null)
                return;
            float breathe = 1f + (Mathf.PerlinNoise(seed + 7f, t * 1.7f) * 2f - 1f) * pulse;
            float gutter = Mathf.PerlinNoise(seed + 13f, t * 0.6f) < 0.22f ? 0.15f : 1f; // briefly almost out
            glow.intensity = Mathf.Lerp(glow.intensity, baseIntensity * breathe * gutter, 1f - Mathf.Exp(-8f * Time.deltaTime));
        }
    }
}
