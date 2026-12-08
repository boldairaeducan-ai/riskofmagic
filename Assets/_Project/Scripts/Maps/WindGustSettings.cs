using UnityEngine;

namespace RiskOfMagic.Maps
{
    /// <summary>Tuning shared by the WindGustZones of a map (cycle, push strength, shelter test, snow visuals).</summary>
    [CreateAssetMenu(menuName = "Risk of Magic/Maps/Wind Gust Settings", fileName = "WindGust")]
    public class WindGustSettings : ScriptableObject
    {
        [Header("Cycle (seconds)")]
        [Min(1f)] public float period = 9f;
        [Min(0f), Tooltip("Snow lifted, before the push.")] public float warnDuration = 1.5f;
        [Min(0.1f)] public float gustDuration = 2f;
        [Min(0.01f), Tooltip("Fade in / out of the push inside the gust.")] public float rampTime = 0.35f;

        [Header("Push (players only)")]
        [Min(0f), Tooltip("Sideways speed given to an airborne player at full gust (m/s).")] public float pushSpeed = 10f;
        [Range(0f, 1f), Tooltip("Fraction of the push applied while grounded.")] public float groundedFactor = 0.6f;
        [Min(0.1f), Tooltip("How fast the player's wind drift follows the gust (m/s²).")] public float acceleration = 30f;

        [Header("Shelter")]
        [Min(0f), Tooltip("An obstacle this close upwind (at chest height) blocks the gust.")] public float shelterDistance = 4f;
        public LayerMask shelterMask = Physics.DefaultRaycastLayers;

        [Header("Visuals")]
        [Min(0f)] public float warnSnowRate = 40f;
        [Min(0f)] public float gustSnowRate = 350f;
    }
}
