using System;
using System.Linq;
using UnityEditor;
using UnityEngine;

namespace RiskOfMagic.Editor
{
    /// <summary>
    /// Editor-only tuning of the Grim Forest generator (Configs/Maps/ForestMapSettings.asset), edited in the Map Generators
    /// window. Points of interest stay put; spots, paths and secrets follow the relief.
    /// </summary>
    public class ForestMapSettings : ScriptableObject, IMapSettings
    {
        public const string AssetPath = "Assets/_Project/Configs/Maps/ForestMapSettings.asset";

        [Header("Général")]
        [Range(0.5f, 2f), Tooltip("Échelle de toute la carte autour de son centre (bâtiments, ponts, relief, lumières compris ; les joueurs gardent leur taille). 1 = taille d'origine.")] public float mapScale = 1f;
        [Tooltip("Décale le bruit du relief et des clairières (0 = relief actuel).")] public int terrainSeed;
        [Tooltip("Placement du décor (arbres, rochers, sous-bois).")] public int decorSeed = 4242;

        [Header("Terrain")]
        [Range(200f, 320f)] public float mapSize = 220f;
        [Range(0f, 10f)] public float baseHeight = 4f;
        [Range(0f, 10f), Tooltip("Amplitude des collines (m).")] public float hillAmplitude = 3f;
        [Range(0.005f, 0.06f), Tooltip("Taille des collines : plus petit = collines plus larges.")] public float hillNoiseScale = 0.022f;
        [Range(0f, 40f)] public float rimHeight = 26f;
        [Range(88f, 150f), Tooltip("Distance du centre où commence le mur de montagne (m).")] public float rimStart = 92f;

        [Header("Colline centrale")]
        [Range(0f, 20f)] public float hillHeight = 9f;
        [Range(15f, 45f)] public float hillRadius = 30f;

        [Header("Plateau")]
        [Range(4f, 20f)] public float plateauHeight = 12f;
        [Range(16f, 34f)] public float plateauRadius = 26f;
        [Range(1, 4)] public int plateauRamps = 2;

        [Header("Ravin")]
        [Range(0f, 12f)] public float ravineDepth = 5f;
        [Range(1f, 8f), Tooltip("Demi-largeur du fond (m).")] public float ravineBottom = 3f;
        [Range(8f, 24f), Tooltip("Distance où les berges rejoignent le sol (m).")] public float ravineBanks = 14f;
        [Range(0f, 20f), Tooltip("Ondulation du tracé (0 = tracé actuel).")] public float ravineWiggle;

        [Header("Grotte")]
        [Range(3f, 14f)] public float grottoRingHeight = 8f;
        [Range(9f, 18f)] public float grottoInnerRadius = 13f;
        [Range(10f, 40f), Tooltip("Largeur angulaire des entrées (°).")] public float grottoEntranceWidth = 16f;

        [Header("Aiguille rocheuse")]
        [Range(6f, 24f)] public float spireHeight = 14f;

        [Header("Forêt")]
        [Range(0, 1500)] public int trees = 520;
        [Range(0f, 1f)] public float firShare = 0.62f;
        public Vector2 firHeight = new(11f, 18f);
        public Vector2 leafTreeHeight = new(8f, 12f);
        [Range(0f, 0.8f), Tooltip("Plus haut = plus de clairières naturelles.")] public float clearings = 0.32f;
        [Range(1f, 12f)] public float pathClearance = 4f;
        [Range(1f, 12f)] public float ravineClearance = 4f;
        [Range(0f, 0.5f)] public float stumpShare = 0.08f;

        [Header("Sous-bois")]
        [Range(0, 3000)] public int groundCover = 700;

        [Header("Fourrés")]
        [Tooltip("Variantes où des fourrés bloquent un chemin.")] public bool thickets = true;
        [Range(1, 30)] public int treesPerThicket = 9;

        [Header("Clairière aux champignons")]
        [Range(0, 24)] public int bigMushrooms = 8;
        [Range(0, 100)] public int smallMushrooms = 25;

        [Header("Ambiance")]
        [Tooltip("Skybox (6 Sided). Vide : ciel couvert AllSkyFree « Overcast Low ». Copiée dans la map avec la teinte et l'exposition ci-dessous.")]
        public Material skybox;
        [Tooltip("Teinte du ciel (0,5 gris = neutre).")] public Color skyTint = new(0.44f, 0.47f, 0.45f);
        [Range(0f, 3f)] public float skyExposure = 1f;
        [Range(0f, 360f)] public float skyRotation = 0f;
        public Color fogColor = new(0.3f, 0.33f, 0.31f);
        [Range(0f, 0.05f)] public float fogDensity = 0.014f;
        public Color sunColor = new(0.7f, 0.74f, 0.72f);
        [Range(0f, 3f)] public float sunIntensity = 0.9f;
        [Range(5f, 90f)] public float sunPitch = 28f;
        [Range(-180f, 180f)] public float sunYaw = -40f;
        [Range(0f, 1f), Tooltip("Ciel couvert : ombres diffuses.")] public float sunShadowStrength = 0.55f;
        public Color ambientSky = new(0.48f, 0.52f, 0.52f);
        public Color ambientEquator = new(0.34f, 0.37f, 0.34f);
        public Color ambientGround = new(0.16f, 0.16f, 0.14f);

        [Header("Feux follets")]
        [Range(0, 40)] public int wispCount = 14;
        public Color wispColor = new(0.55f, 1f, 0.8f);
        [Range(0f, 5f)] public float wispIntensity = 1.6f;
        [Range(1f, 20f)] public float wispRange = 7f;


        [Header("Assets (par catégorie ; plusieurs prefabs = tirage au hasard, liste vide = catégorie désactivée)")]
        public ForestAssets assets = new();
        [SerializeField, HideInInspector] private bool assetsInitialized;

        [Serializable]
        public class ForestAssets
        {
            [Tooltip("Sapins (forêt, fourrés, arbre tombé sur le ravin).")] public GameObject[] firs;
            [Tooltip("Arbres à feuilles.")] public GameObject[] leafTrees;
            [Tooltip("Souches (forêt, sièges du campement).")] public GameObject[] stumps;
            [Tooltip("Touffes d'herbe du sous-bois.")] public GameObject[] grass;
            [Tooltip("Gros champignons (clairière, grotte).")] public GameObject[] bigMushrooms;
            [Tooltip("Petits champignons (clairière, sous-bois).")] public GameObject[] smallMushrooms;
            [Tooltip("Rochers ronds (falaises, ravin, grotte, sous-bois) ; un doublon pèse plus dans le tirage.")] public GameObject[] boulders;
            [Tooltip("Pierres plates (lit du ravin, pierre de la clairière).")] public GameObject[] flatRocks;
            [Tooltip("Cailloux du sous-bois.")] public GameObject[] pebbles;
            [Tooltip("Rochers pointus (anneau de la grotte).")] public GameObject[] sharpRocks;
            [Tooltip("Blocs taillés (ruines du plateau).")] public GameObject[] squareRocks;
            [Tooltip("Rochers des ruines du plateau.")] public GameObject[] ruinRocks;
            [Tooltip("Mégalithes (cercle de pierres de la colline).")] public GameObject[] megaliths;
            [Tooltip("Dalles (marches de l'aiguille rocheuse).")] public GameObject[] steppingStones;
            [Tooltip("Colonnes (ruines du plateau).")] public GameObject[] columns;
            [Tooltip("Feu de camp (spawn).")] public GameObject[] campfires;
            [Tooltip("Panneau (spawn).")] public GameObject[] signs;
        }

        private const string ForestPrefabs = "Assets/Supercyan Free Forest Sample/Prefabs/High Quality";
        private const string HqpRocks = "Assets/HQP STUDIOS/Rocks and Terrains Pack - Low Poly/Prefabs/Rocks";

        /// <summary>The prefabs the generator was built with (Supercyan forest, HQP rocks, LowPolyDungeons, camping props).</summary>
        public static ForestAssets DefaultAssets()
        {
            GameObject[] P(string path) => MapSettingsAssets.Prefab(path);
            var stoneLarge = P($"{ForestPrefabs}/Stone/forestpack_stone_large_1.prefab");
            var stoneMedium = P($"{ForestPrefabs}/Stone/forestpack_stone_medium_1.prefab");
            var dungeonRock = P("Assets/LowPolyDungeonsLite/Prefabs/Rock_01.prefab");
            return new ForestAssets
            {
                firs = P($"{ForestPrefabs}/Tree/Fir/forestpack_tree_fir_tall.prefab"),
                leafTrees = P($"{ForestPrefabs}/Tree/Leaf/Normal/forestpack_tree_1_leaf_1.prefab"),
                stumps = P($"{ForestPrefabs}/Tree/Treestump/forestpack_tree_stump_1.prefab"),
                grass = P($"{ForestPrefabs}/Foliage/Grass/forestpack_foliage_grassPatch_small_1.prefab")
                    .Concat(P($"{ForestPrefabs}/Foliage/Grass/forestpack_foliage_grassPatch_small_2.prefab")).ToArray(),
                bigMushrooms = P($"{ForestPrefabs}/Foliage/Mushroom/forestpack_foliage_mushroom_blue_big.prefab"),
                smallMushrooms = P($"{ForestPrefabs}/Foliage/Mushroom/forestpack_foliage_mushroom_red_small.prefab"),
                // Organic boulders (Supercyan + dungeon rock) match the cartoon trees better than the HQP slabs.
                boulders = stoneLarge.Concat(stoneLarge).Concat(dungeonRock).Concat(stoneMedium).ToArray(),
                flatRocks = stoneLarge,
                pebbles = stoneMedium,
                sharpRocks = MapSettingsAssets.Folder($"{HqpRocks}/Sharp Rocks/Moss Sharp Rocks"),
                squareRocks = MapSettingsAssets.Folder($"{HqpRocks}/Square Rocks/Moss Square Rocks"),
                ruinRocks = dungeonRock,
                megaliths = MapSettingsAssets.Folder($"{HqpRocks}/Stonehenge Rocks/Moss_Stonehenges"),
                steppingStones = MapSettingsAssets.Folder($"{HqpRocks}/Tiles/Moss Tiles"),
                columns = P("Assets/LowPolyDungeonsLite/Prefabs/Column_01.prefab"),
                campfires = P("Assets/URP GanzSe Free Camping Props/Prefabs/FCP_Campfire_Type1_Color1.prefab"),
                signs = P($"{ForestPrefabs}/Sign/forestpack_roadSign_westEast_1.prefab")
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

        public static ForestMapSettings Load(bool create = false) => MapSettingsAssets.Load<ForestMapSettings>(AssetPath, create);
    }
}
