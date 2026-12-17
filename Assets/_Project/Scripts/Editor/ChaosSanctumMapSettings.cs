using System;
using UnityEditor;
using UnityEngine;

namespace RiskOfMagic.Editor
{
    /// <summary>
    /// Editor-only tuning of the Chaos Sanctum generator (Configs/Maps/ChaosSanctumMapSettings.asset), edited in the Map
    /// Generators window. The layout (zones, islands, barriers, arena, spots) stays fixed. The altars have their own
    /// settings (Run/Sanctum/ChaosAltarSettings, tab « Autel du chaos »).
    /// </summary>
    public class ChaosSanctumMapSettings : ScriptableObject, IMapSettings
    {
        public const string AssetPath = "Assets/_Project/Configs/Maps/ChaosSanctumMapSettings.asset";

        [Header("Général")]
        [Range(0.5f, 2f), Tooltip("Échelle de toute la carte autour de son centre (bâtiments, ponts, relief, lumières compris ; les joueurs gardent leur taille). 1 = taille d'origine.")] public float mapScale = 1f;
        public int seed = 666;

        [Header("Relief")]
        [Range(0f, 2f), Tooltip("Rugosité du sol (m).")] public float groundRoughness = 0.5f;
        [Range(2f, 8f), Tooltip("Largeur des falaises au-dessus de la lave (m).")] public float cliffWidth = 3.5f;
        [Range(10f, 70f), Tooltip("Hauteur des parois de l'Enfer qui bordent la carte.")] public float wallHeight = 45f;

        [Header("Rochers flottants")]
        public bool floatingRocks = true;
        [Range(6f, 40f), Tooltip("Durée d'un cycle formé → dispersé → formé (s).")] public float rockPeriod = 16f;
        [Range(0.2f, 0.8f), Tooltip("Part du cycle où le chemin est formé.")] public float rockFormedShare = 0.45f;
        [Range(3f, 20f), Tooltip("Distance de dispersion (m).")] public float rockScatter = 9f;
        [Range(0, 120), Tooltip("Rochers flottants décoratifs (non praticables) au-dessus de l'abîme.")] public int driftingDebris = 45;

        [Header("Variantes (une par étape)")]
        [Tooltip("Un des deux ponts du Gouffre parfois effondré.")] public bool brokenGulfBridge = true;
        [Tooltip("Éboulis qui bloquent certaines ruelles de la Cité de Dis.")] public bool cityRubble = true;
        [Tooltip("Pont fixe supplémentaire dans l'archipel (certaines étapes).")] public bool extraIslandBridge = true;

        [Header("Arène")]
        [Range(4, 12)] public int pylons = 8;
        [Range(30f, 90f)] public float pylonHeight = 60f;
        [Tooltip("Arcs d'énergie entre les sommets des pylônes.")] public bool pylonArcs = true;

        [Header("Décor")]
        [Range(0, 40), Tooltip("Cages des damnés suspendues dans le Gouffre.")] public int cages = 12;
        [Range(0, 40), Tooltip("Tombeaux ouverts et enflammés dans la Cité.")] public int burningTombs = 18;
        [Range(0, 80), Tooltip("Pics d'obsidienne sur les bords.")] public int spikes = 40;
        [Range(0, 30), Tooltip("Statues de damnés tordus.")] public int damned = 14;
        public bool goldHoards = true;

        [Header("Ambiance")]
        public Color fogColor = new(0.16f, 0.07f, 0.1f);
        [Range(0f, 0.03f)] public float fogDensity = 0.007f;
        public Color sunColor = new(1f, 0.75f, 0.6f);
        [Range(0f, 3f)] public float sunIntensity = 1.1f;
        [Range(5f, 90f)] public float sunPitch = 20f;
        [Range(0f, 360f)] public float sunYaw = 200f;
        public Color ambientSky = new(0.5f, 0.28f, 0.34f);
        public Color ambientEquator = new(0.42f, 0.2f, 0.16f);
        public Color ambientGround = new(0.38f, 0.13f, 0.06f);
        [Tooltip("Skybox (6 Sided). Vide : ciel AllSkyFree par défaut de la carte. Copiée dans la map avec la teinte et l'exposition ci-dessous.")]
        public Material skybox;
        [Tooltip("Teinte du ciel (0,5 gris = neutre).")] public Color skyTint = new(0.55f, 0.42f, 0.46f);
        [Range(0f, 3f)] public float skyExposure = 1f;
        [Tooltip("Tourne le ciel pour placer son soleil / sa lune dans l'axe de la lumière directionnelle.")] public bool alignSkyToLight = true;
        [Range(0f, 360f), Tooltip("Rotation du ciel (ajoutée à l'alignement si coché).")] public float skyRotation;
        [Range(0.5f, 4f), Tooltip("Luminosité HDR de la lave (bloom).")] public float lavaBrightness = 2.2f;
        [Range(0f, 3f), Tooltip("Multiplicateur des lueurs de lave.")] public float lavaGlow = 1f;
        [Range(0f, 3f), Tooltip("Densité des cendres et braises.")] public float embers = 1f;
        [Range(0.2f, 3f), Tooltip("Multiplicateur de portée des braseros.")] public float brazierRange = 1f;

        [Header("Assets (par catégorie ; plusieurs prefabs = tirage au hasard, liste vide = catégorie désactivée)")]
        public SanctumAssets assets = new();
        [SerializeField, HideInInspector] private bool assetsInitialized;

        /// <summary>Pack prefabs; terrain, walls, pylons, altars and barriers are generated.</summary>
        [Serializable]
        public class SanctumAssets
        {
            [Tooltip("Roches pointues (flancs, rochers flottants décoratifs).")] public GameObject[] sharpRocks;
            [Tooltip("Blocs (éboulis, bord des îles).")] public GameObject[] blockRocks;
            [Tooltip("Colonnes (Cité de Dis, parvis).")] public GameObject[] columns;
            [Tooltip("Cercle magique (Sanctuaire, barrières).")] public GameObject[] magicCircles;
        }

        private const string HqpRocks = "Assets/HQP STUDIOS/Rocks and Terrains Pack - Low Poly/Prefabs/Rocks";

        public static SanctumAssets DefaultAssets()
        {
            var block = MapSettingsAssets.Folder($"{HqpRocks}/Block Rocks/Block Rocks");
            var sharp = MapSettingsAssets.Folder($"{HqpRocks}/Sharp Rocks/Sharp Rocks");
            return new SanctumAssets
            {
                sharpRocks = sharp.Length > 0 ? sharp : block,
                blockRocks = block,
                columns = MapSettingsAssets.Prefab("Assets/LowPolyDungeonsLite/Prefabs/Column_01.prefab"),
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

        public static ChaosSanctumMapSettings Load(bool create = false) => MapSettingsAssets.Load<ChaosSanctumMapSettings>(AssetPath, create);
    }
}
