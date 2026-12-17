using System;
using UnityEditor;
using UnityEngine;

namespace RiskOfMagic.Editor
{
    /// <summary>
    /// Editor-only tuning of the Mountain Peak generator (Configs/Maps/MountainPeakMapSettings.asset), edited in the Map
    /// Generators window. The layout (peaks, links, fortress, spots) stays fixed: these are the values that do not move
    /// gameplay spots. Gust strength is in Configs/Maps/WindGust_MountainPeak.asset.
    /// </summary>
    public class MountainPeakMapSettings : ScriptableObject, IMapSettings
    {
        public const string AssetPath = "Assets/_Project/Configs/Maps/MountainPeakMapSettings.asset";

        [Header("Général")]
        [Range(0.5f, 2f), Tooltip("Échelle de toute la carte autour de son centre (bâtiments, ponts, relief, lumières compris ; les joueurs gardent leur taille). 1 = taille d'origine.")] public float mapScale = 1f;
        public int seed = 5150;

        [Header("Relief")]
        [Range(4f, 12f), Tooltip("Largeur horizontale des falaises des pics (m).")] public float cliffWidth = 7f;
        [Range(0f, 12f), Tooltip("Hauteur du pied rocheux des pics (reste sous les nuages).")] public float peakFootHeight = 10f;
        [Range(1.8f, 5f), Tooltip("Demi-largeur de la crête des arêtes (m).")] public float ridgeHalfWidth = 2.6f;
        [Range(0.6f, 1.3f), Tooltip("Hauteur du massif nord.")] public float massifHeight = 1f;

        [Header("Nuages")]
        [Range(0f, 4f), Tooltip("Vitesse de dérive des couches de nuages.")] public float cloudDrift = 1f;
        [Range(0f, 20f), Tooltip("Bancs de nuages émis par seconde.")] public float cloudPuffs = 6f;
        [Range(0f, 1f)] public float cloudPuffOpacity = 0.45f;

        [Header("Variantes (une par étape)")]
        [Tooltip("Un pont coupé par étape parmi les trois ponts coupables.")] public bool cutBridges = true;
        [Tooltip("Porte de la forteresse parfois effondrée.")] public bool gateCollapse = true;
        [Tooltip("Camps d'expédition (tentes) sur les pics de spawn.")] public bool campTents = true;
        [Tooltip("Barricades sur les pics de spawn.")] public bool campBarricades = true;

        [Header("Dangers")]
        [Tooltip("Rafales sur les ponts, arêtes et le balcon (force : WindGust_MountainPeak).")] public bool windZones = true;
        public bool avalanches = true;
        [Tooltip("Jusqu'à deux couloirs actifs par étape (sinon un seul).")] public bool twoAvalanches = true;
        [Range(6f, 30f)] public float avalanchePeriod = 12f;
        [Range(0.5f, 5f), Tooltip("Durée de l'avertissement (poudre) avant la coulée (s).")] public float avalancheWarning = 2.5f;
        [Range(0f, 40f), Tooltip("Poussée des joueurs le long du couloir.")] public float avalanchePush = 18f;

        [Header("Décor")]
        [Range(0, 80), Tooltip("Aiguilles proches (solides) entre les pics.")] public int nearNeedles = 40;
        [Range(0, 250), Tooltip("Aiguilles lointaines jusqu'à l'horizon.")] public int farNeedles = 110;
        [Range(0f, 1f), Tooltip("Part des aiguilles au sommet brisé.")] public float brokenNeedleShare = 0.3f;
        [Range(0f, 1f), Tooltip("Densité des rochers sur les flancs des arêtes.")] public float ridgeRocks = 0.6f;
        [Range(0, 16), Tooltip("Rochers sur la terrasse de la forteresse.")] public int terraceBoulders = 8;
        [Range(0, 8), Tooltip("Rochers sur chaque grand pic.")] public int peakBoulders = 3;
        [Range(0, 10), Tooltip("Rochers au pied de la falaise derrière le balcon.")] public int balconyBoulders = 5;
        public bool goldHoards = true;

        [Header("Ambiance")]
        public Color fogColor = new(0.72f, 0.78f, 0.88f);
        [Range(0f, 0.03f)] public float fogDensity = 0.0045f;
        public Color sunColor = new(1f, 0.93f, 0.82f);
        [Range(0f, 3f)] public float sunIntensity = 1.2f;
        [Range(5f, 90f)] public float sunPitch = 18f;
        [Range(0f, 360f)] public float sunYaw = 210f;
        public Color ambientSky = new(0.5f, 0.6f, 0.78f);
        public Color ambientEquator = new(0.55f, 0.6f, 0.68f);
        public Color ambientGround = new(0.3f, 0.32f, 0.38f);
        [Tooltip("Skybox (6 Sided). Vide : ciel AllSkyFree par défaut de la carte. Copiée dans la map avec la teinte et l'exposition ci-dessous.")]
        public Material skybox;
        [Tooltip("Teinte du ciel (0,5 gris = neutre).")] public Color skyTint = new(0.5f, 0.5f, 0.5f);
        [Range(0f, 3f)] public float skyExposure = 1f;
        [Tooltip("Tourne le ciel pour placer son soleil / sa lune dans l'axe de la lumière directionnelle.")] public bool alignSkyToLight = true;
        [Range(0f, 360f), Tooltip("Rotation du ciel (ajoutée à l'alignement si coché).")] public float skyRotation;
        [Tooltip("Blizzard périodique (brouillard épaissi, neige autour de la caméra).")] public bool blizzard = true;
        [Range(0.2f, 3f), Tooltip("Multiplicateur de portée des braseros.")] public float brazierRange = 1f;
        [Range(0f, 3f), Tooltip("Multiplicateur d'intensité des torches des galeries.")] public float torchIntensity = 1f;

        [Header("Assets (par catégorie ; plusieurs prefabs = tirage au hasard, liste vide = catégorie désactivée)")]
        public MountainAssets assets = new();
        [SerializeField, HideInInspector] private bool assetsInitialized;

        /// <summary>Pack prefabs; peaks, needles, bridges, fortress and camps are generated meshes.</summary>
        [Serializable]
        public class MountainAssets
        {
            [Tooltip("Blocs (rochers des pics, éboulis de la porte, pied de la falaise).")] public GameObject[] blockRocks;
            [Tooltip("Roches pointues (flancs des arêtes, têtes des couloirs).")] public GameObject[] sharpRocks;
        }

        private const string HqpRocks = "Assets/HQP STUDIOS/Rocks and Terrains Pack - Low Poly/Prefabs/Rocks";

        /// <summary>The prefabs the generator was built with (HQP rocks).</summary>
        public static MountainAssets DefaultAssets()
        {
            var block = MapSettingsAssets.Folder($"{HqpRocks}/Block Rocks/Block Rocks");
            var sharp = MapSettingsAssets.Folder($"{HqpRocks}/Sharp Rocks/Sharp Rocks");
            return new MountainAssets { blockRocks = block, sharpRocks = sharp.Length > 0 ? sharp : block };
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

        public static MountainPeakMapSettings Load(bool create = false) => MapSettingsAssets.Load<MountainPeakMapSettings>(AssetPath, create);
    }
}
