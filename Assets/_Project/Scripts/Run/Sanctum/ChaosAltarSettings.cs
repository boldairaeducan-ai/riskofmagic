using RiskOfMagic.Combat.Projectiles;
using RiskOfMagic.Items;
using UnityEngine;

namespace RiskOfMagic.Run.Sanctum
{
    /// <summary>
    /// Tuning of the chaos altars (Configs/Maps/ChaosAltarSettings.asset), referenced by the Sanctum_Altar prefab and
    /// edited in Maps → Map Generators (tab « Autel du chaos »). Gameplay values apply at once; the look ones when the
    /// prefab is rebuilt.
    /// </summary>
    [CreateAssetMenu(menuName = "Risk of Magic/Chaos Altar Settings", fileName = "ChaosAltarSettings")]
    public class ChaosAltarSettings : ScriptableObject
    {
        [Header("Résistance")]
        [Min(1f), Tooltip("PV au niveau d'ennemi 1.")] public float health = 6000f;
        [Range(0f, 1f), Tooltip("PV en plus par niveau d'ennemi (0,25 = +25 %).")] public float healthPerLevel = 0.25f;
        [Range(0.1f, 1f), Tooltip("Multiplicateur de dégâts subis (0,5 = 50 % d'armure).")] public float damageTaken = 0.5f;

        [Header("Gardiens (apparaissent avec l'autel)")]
        [Range(0f, 600f), Tooltip("Crédits du directeur dépensés en gardiens (x racine du coefficient).")] public float guardianCredits = 150f;
        [Range(0f, 1f), Tooltip("Chance que chaque gardien soit élite.")] public float guardianEliteChance = 0.5f;
        [Range(0, 20)] public int guardianMax = 12;
        [Tooltip("Distance des gardiens à l'autel (min, max).")] public Vector2 guardianDistance = new(4f, 9f);

        [Header("Vagues (du premier coup jusqu'à la destruction)")]
        [Range(2f, 40f), Tooltip("Intervalle entre deux vagues (s).")] public float waveInterval = 12f;
        [Range(0f, 10f), Tooltip("Délai de la première vague après l'éveil (s).")] public float firstWaveDelay = 1.5f;
        [Range(0f, 300f), Tooltip("Crédits par vague.")] public float waveCredits = 60f;
        [Range(0f, 2f), Tooltip("Crédits par vague x (1 + ce facteur x coefficient).")] public float waveCoefficientScaling = 0.4f;
        [Range(1, 15)] public int waveMaxEnemies = 6;
        [Tooltip("Distance d'apparition des vagues (min, max).")] public Vector2 waveDistance = new(10f, 22f);

        [Header("Riposte : salves de traits")]
        public ProjectileDefinition boltProjectile;
        [Range(0.3f, 10f), Tooltip("Intervalle des salves (s).")] public float boltInterval = 2.5f;
        [Range(1, 9)] public int boltCount = 3;
        [Range(0f, 60f), Tooltip("Ouverture de l'éventail (°).")] public float boltSpread = 18f;
        [Range(0f, 80f)] public float boltDamage = 18f;
        [Range(5f, 80f), Tooltip("Portée de visée (m).")] public float boltRange = 45f;

        [Header("Riposte : nova de feu")]
        [Range(1f, 20f), Tooltip("Intervalle (s) ; seulement si un joueur est proche.")] public float novaInterval = 6f;
        [Range(1f, 18f)] public float novaRadius = 9f;
        [Range(0f, 120f)] public float novaDamage = 30f;
        [Range(0.2f, 3f), Tooltip("Avertissement avant l'explosion (s).")] public float novaWarning = 1.2f;
        [Range(0f, 1f), Tooltip("Dégâts de riposte en plus par niveau d'ennemi (0,2 = +20 %).")] public float damagePerLevel = 0.2f;

        [Header("Récompense (à la destruction)")]
        public ItemRarity rewardRarity = ItemRarity.Uncommon;
        [Range(0, 3), Tooltip("Objets par joueur.")] public int rewardsPerPlayer = 1;

        [Header("Chaînes célestes (repère visible de loin, appliqué en jeu)")]
        [Range(0, 8), Tooltip("Chaînes qui plongent du ciel sur l'autel (0 = aucune).")] public int chainCount = 4;
        [Range(20f, 200f), Tooltip("Hauteur d'où tombent les chaînes (m).")] public float chainHeight = 95f;
        [Range(0f, 80f), Tooltip("Écart horizontal de leur point d'attache dans le ciel (m).")] public float chainSpread = 26f;
        [Range(0.4f, 5f), Tooltip("Taille d'un maillon (m).")] public float chainLinkSize = 1.8f;
        [Range(0f, 4f), Tooltip("Distance de l'axe de l'autel où les chaînes mordent (m).")] public float chainAnchorRadius = 0.9f;
        [Range(0f, 8f), Tooltip("Hauteur du point d'attache sur l'autel (m, x échelle).")] public float chainAnchorHeight = 2.4f;
        [Range(0.5f, 8f), Tooltip("Luminosité HDR (bloom, perce le brouillard).")] public float chainGlow = 3.5f;
        [Tooltip("Couleur par barrière (0 Gouffre, 1 Cité de Dis / Forges, 2 Archipel).")]
        public Color[] chainColors = { new(1f, 0.12f, 0.08f), new(1f, 0.5f, 0.08f), new(0.65f, 0.2f, 1f) };

        [Header("Apparence (appliquée en reconstruisant le prefab)")]
        [Range(0.5f, 2.5f)] public float scale = 1f;
        public Color heartColor = new(1f, 0.22f, 0.08f);
        public Color runeColor = new(1f, 0.35f, 0.1f);
        public Color stoneColor = new(0.08f, 0.04f, 0.05f);
        public Color hornColor = new(0.6f, 0.52f, 0.45f);
        [Range(0f, 10f)] public float glowIntensity = 3f;
        [Range(0f, 15f), Tooltip("Lumière une fois éveillé.")] public float awakenedGlowIntensity = 5f;

        /// <summary>Health at an enemy level.</summary>
        public float HealthAt(float level) => health * (1f + healthPerLevel * (level - 1f));
    }
}
