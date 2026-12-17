using System;
using UnityEditor;
using UnityEngine;

namespace RiskOfMagic.Editor
{
    /// <summary>
    /// Editor-only tuning of the Volcano Tomb generator (Configs/Maps/VolcanoTombMapSettings.asset), edited in the Map
    /// Generators window. The layout (island, lakes, mesas, caves, spots) stays fixed: these are the values that do not
    /// move gameplay spots.
    /// </summary>
    public class VolcanoTombMapSettings : ScriptableObject, IMapSettings
    {
        public const string AssetPath = "Assets/_Project/Configs/Maps/VolcanoTombMapSettings.asset";

        [Header("Général")]
        [Range(0.5f, 2f), Tooltip("Échelle de toute la carte autour de son centre (bâtiments, ponts, relief, lumières compris ; les joueurs gardent leur taille). 1 = taille d'origine.")] public float mapScale = 1f;
        public int seed = 4040;

        [Header("Terrain")]
        [Range(0f, 4f), Tooltip("Amplitude du relief de cendre (m).")] public float groundRelief = 1.4f;
        [Range(0f, 2f), Tooltip("Amplitude des petites bosses (m).")] public float groundDetail = 0.4f;
        [Range(10f, 36f), Tooltip("Hauteur du rebord de la caldeira (m).")] public float rimHeight = 26f;
        [Range(0f, 10f)] public float rimRoughness = 4f;

        [Header("Lave, mesas, grottes")]
        [Range(8f, 16f), Tooltip("Largeur de la rivière de lave (m) ; les ponts suivent.")] public float riverWidth = 12f;
        [Range(16f, 26f), Tooltip("Hauteur du sommet des mesas (m, sol à 10).")] public float mesaHeight = 22f;
        [Range(5f, 9f)] public float caveHeight = 6.5f;
        [Range(2.5f, 4f), Tooltip("Demi-largeur des tunnels (m).")] public float tunnelRadius = 3f;

        [Header("Variantes (une par étape)")]
        [Tooltip("Mur est du temple parfois effondré (brèche vers le caveau est).")] public bool templeEastBreach = true;
        [Tooltip("Passerelle ouest parfois cassée.")] public bool westBridgeBroken = true;
        [Tooltip("Passerelle nord (certaines étapes seulement).")] public bool northBridge = true;
        [Tooltip("Pont de planches en amont de la rivière (certaines étapes).")] public bool riverPlankBridge = true;
        [Tooltip("Passerelle haute mesa A → pilier parfois cassée.")] public bool highWalkwayBroken = true;
        [Tooltip("Blocs tombés dans les ruines sud (certaines étapes).")] public bool southRuinsCover = true;

        [Header("Pièges")]
        public bool fireVents = true;
        [Range(1.5f, 8f)] public float fireVentPeriod = 3.2f;
        [Range(0f, 0.3f), Tooltip("% des PV max par tick (0,35 s).")] public float fireVentDamage = 0.06f;
        public bool crushers = true;
        [Range(2f, 8f)] public float crusherPeriod = 3.9f;
        [Range(0f, 1f), Tooltip("% des PV max par coup.")] public float crusherDamage = 0.35f;
        public bool spikes = true;
        [Range(1.5f, 6f)] public float spikePeriod = 2.6f;
        [Range(0f, 0.6f), Tooltip("% des PV max par coup.")] public float spikeDamage = 0.2f;
        [Range(0f, 15f)] public float spikeLaunch = 7f;

        [Header("Décor")]
        [Range(0, 80), Tooltip("Aiguilles de roche sur le sol de la caldeira.")] public int spires = 34;
        [Range(2f, 10f)] public float spireMinHeight = 4f;
        [Range(4f, 20f)] public float spireMaxHeight = 11f;
        [Range(0, 16)] public int fallenDrums = 6;
        [Range(0f, 1f), Tooltip("Part des colonnes du vestibule brisées.")] public float brokenColumnShare = 0.3f;
        [Range(0, 12)] public int southObelisks = 7;
        [Range(0f, 1f)] public float brokenObeliskShare = 0.45f;
        [Range(0, 16), Tooltip("Rochers sur le toit de chaque grotte.")] public int caveRoofBoulders = 7;
        [Range(0, 8), Tooltip("Rochers sur chaque mesa.")] public int mesaRocks = 3;
        public bool goldHoards = true;

        [Header("Ambiance")]
        public Color fogColor = new(0.2f, 0.1f, 0.09f);
        [Range(0f, 0.04f)] public float fogDensity = 0.01f;
        public Color sunColor = new(1f, 0.5f, 0.32f);
        [Range(0f, 3f)] public float sunIntensity = 1f;
        [Range(5f, 90f)] public float sunPitch = 22f;
        [Range(0f, 360f)] public float sunYaw = 125f;
        public Color ambientSky = new(0.46f, 0.32f, 0.34f);
        public Color ambientEquator = new(0.4f, 0.24f, 0.18f);
        public Color ambientGround = new(0.36f, 0.14f, 0.06f);
        [Tooltip("Skybox (6 Sided). Vide : ciel AllSkyFree par défaut de la carte. Copiée dans la map avec la teinte et l'exposition ci-dessous.")]
        public Material skybox;
        [Tooltip("Teinte du ciel (0,5 gris = neutre).")] public Color skyTint = new(0.55f, 0.46f, 0.44f);
        [Range(0f, 3f)] public float skyExposure = 1.3f;
        [Tooltip("Tourne le ciel pour placer son soleil / sa lune dans l'axe de la lumière directionnelle.")] public bool alignSkyToLight = true;
        [Range(0f, 360f), Tooltip("Rotation du ciel (ajoutée à l'alignement si coché).")] public float skyRotation;
        [Range(0.5f, 4f), Tooltip("Luminosité HDR de la lave (bloom).")] public float lavaBrightness = 1.9f;
        [Range(0f, 3f), Tooltip("Multiplicateur d'intensité des lueurs de lave.")] public float lavaGlow = 1f;
        [Range(0.2f, 3f), Tooltip("Multiplicateur de portée des braseros.")] public float brazierRange = 1f;
        [Range(0f, 3f), Tooltip("Densité des braises (0 = aucune).")] public float embers = 1f;

        [Header("Assets (par catégorie ; plusieurs prefabs = tirage au hasard, liste vide = catégorie désactivée)")]
        public VolcanoAssets assets = new();
        [SerializeField, HideInInspector] private bool assetsInitialized;

        /// <summary>Pack prefabs; the temple, bridges, caves, traps and the statue are generated meshes.</summary>
        [Serializable]
        public class VolcanoAssets
        {
            [Tooltip("Colonnes du temple (vestibule, sanctuaire).")] public GameObject[] columns;
            [Tooltip("Roches pointues (aiguilles, façades des grottes, stalagmites, mesas).")] public GameObject[] sharpRocks;
            [Tooltip("Blocs (toits des grottes, éboulis de la brèche).")] public GameObject[] blockRocks;
            [Tooltip("Cercle magique devant le dieu.")] public GameObject[] magicCircles;
        }

        private const string HqpRocks = "Assets/HQP STUDIOS/Rocks and Terrains Pack - Low Poly/Prefabs/Rocks";

        /// <summary>The prefabs the generator was built with (LowPolyDungeons, HQP rocks, Hovl magic circles).</summary>
        public static VolcanoAssets DefaultAssets()
        {
            var block = MapSettingsAssets.Folder($"{HqpRocks}/Block Rocks/Block Rocks");
            if (block.Length == 0)
                block = MapSettingsAssets.Prefab("Assets/LowPolyDungeonsLite/Prefabs/Rock_01.prefab");
            var sharp = MapSettingsAssets.Folder($"{HqpRocks}/Sharp Rocks/Sharp Rocks");
            if (sharp.Length == 0)
                sharp = block;
            return new VolcanoAssets
            {
                columns = MapSettingsAssets.Prefab("Assets/LowPolyDungeonsLite/Prefabs/Column_01.prefab"),
                sharpRocks = sharp,
                blockRocks = block,
                magicCircles = MapSettingsAssets.Prefab("Assets/Hovl Studio/Magic effects pack/Prefabs/Magic circles/Magic circle.prefab")
            };
        }

        public void EnsureAssets()
        {
            if (assetsInitialized)
                return;
            assets = DefaultAssets();
            assetsInitialized = true;
            if (AssetDatabase.Contains(this))
            {
                EditorUtility.SetDirty(this);
                AssetDatabase.SaveAssetIfDirty(this);
            }
        }

        public static VolcanoTombMapSettings Load(bool create = false) => MapSettingsAssets.Load<VolcanoTombMapSettings>(AssetPath, create);
    }
}
