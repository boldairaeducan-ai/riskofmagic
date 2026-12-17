using System;
using UnityEditor;
using UnityEngine;

namespace RiskOfMagic.Editor
{
    /// <summary>
    /// Editor-only tuning of the Necropolis generator (Configs/Maps/NecropolisMapSettings.asset), edited in the Map
    /// Generators window. Gameplay spots, spawn sites and the ritual follow the geometry.
    /// </summary>
    public class NecropolisMapSettings : ScriptableObject, IMapSettings
    {
        public const string AssetPath = "Assets/_Project/Configs/Maps/NecropolisMapSettings.asset";

        [Header("Général")]
        [Range(0.5f, 2f), Tooltip("Échelle de toute la carte autour de son centre (bâtiments, ponts, relief, lumières compris ; les joueurs gardent leur taille). 1 = taille d'origine.")] public float mapScale = 1f;
        public int seed = 2026;

        [Header("Salle centrale")]
        [Range(40f, 80f)] public float hallRadius = 56f;
        [Range(16f, 40f)] public float hallWallHeight = 24f;
        [Range(1, 8)] public int hallOpenings = 4;
        [Range(6f, 24f), Tooltip("Largeur des ouvertures vers le couloir (m).")] public float hallOpeningWidth = 12.7f;

        [Header("Couloir circulaire")]
        [Range(8f, 24f)] public float corridorWidth = 14f;
        [Range(8f, 20f)] public float corridorCeiling = 14f;
        public bool corridorCollapse = true;
        [Range(0, 20)] public int rocksPerCollapse = 9;

        [Header("Salles latérales")]
        [Range(1, 7), Tooltip("Salles de téléporteur, réparties autour avec le vestibule de spawn.")] public int teleporterRooms = 5;
        [Range(0f, 360f), Tooltip("Angle du vestibule (0 = est, 90 = nord).")] public float spawnRoomAngle = 270f;
        [Range(20f, 48f)] public float roomDepth = 32f;
        [Range(20f, 48f)] public float roomWidth = 32f;
        [Range(10f, 24f)] public float roomHeight = 16f;
        [Range(6f, 20f)] public float doorWidth = 13.8f;
        [Range(6f, 16f)] public float doorHeight = 12f;

        [Header("Ziggourat")]
        [Range(16f, 36f), Tooltip("Demi-largeur de l'étage 1 (m).")] public float tier1Half = 26f;
        [Range(6f, 16f)] public float tier1Top = 11f;
        [Range(8f, 24f), Tooltip("Demi-largeur de l'étage 2 (m).")] public float tier2Half = 14f;
        [Range(16f, 32f)] public float summitHeight = 22f;
        [Range(3f, 10f)] public float tier1RampWidth = 6f;
        [Range(3f, 10f)] public float tier2RampWidth = 5f;

        [Header("Passerelles hautes")]
        [Range(14f, 34f), Tooltip("Distance des piliers au centre, sur chaque axe (m).")] public float pillarOffset = 22f;
        [Range(3f, 10f)] public float pillarWidth = 6f;
        [Range(0, 4), Tooltip("Balcons sur les diagonales, reliés aux piliers.")] public int balconies = 4;
        [Range(8f, 24f)] public float balconyHeight = 16f;
        [Range(36f, 76f)] public float balconyRadius = 51f;
        [Range(6f, 20f)] public float balconyWidth = 14f;
        [Tooltip("Variantes où les ponts nord / sud de l'anneau sont cassés.")] public bool brokenBridges = true;

        [Header("Décor")]
        [Range(0, 120)] public int hallDebris = 30;
        [Range(0f, 1f)] public float brokenColumnShare = 0.4f;
        public bool sarcophagiAndBones = true;

        [Header("Ambiance")]
        public Color fogColor = new(0.1f, 0.12f, 0.18f);
        [Range(0f, 0.05f)] public float fogDensity = 0.01f;
        public Color moonColor = new(0.62f, 0.72f, 1f);
        [Range(0f, 3f)] public float moonIntensity = 1.1f;
        [Range(5f, 90f)] public float moonPitch = 30f;
        [Range(0f, 360f)] public float moonYaw = 30f;
        public Color ambientSky = new(0.36f, 0.42f, 0.56f);
        public Color ambientEquator = new(0.26f, 0.28f, 0.36f);
        public Color ambientGround = new(0.12f, 0.12f, 0.16f);
        [Tooltip("Skybox (6 Sided). Vide : ciel AllSkyFree par défaut de la carte. Copiée dans la map avec la teinte et l'exposition ci-dessous.")]
        public Material skybox;
        [Tooltip("Teinte du ciel (0,5 gris = neutre).")] public Color skyTint = new(0.5f, 0.5f, 0.55f);
        [Range(0f, 3f)] public float skyExposure = 1.5f;
        [Tooltip("Tourne le ciel pour placer son soleil / sa lune dans l'axe de la lumière directionnelle.")] public bool alignSkyToLight = true;
        [Range(0f, 360f), Tooltip("Rotation du ciel (ajoutée à l'alignement si coché).")] public float skyRotation;
        [Range(0.2f, 3f), Tooltip("Multiplicateur de portée des braseros.")] public float brazierRange = 1f;

        [Header("Assets (par catégorie ; plusieurs prefabs = tirage au hasard, liste vide = catégorie désactivée)")]
        public NecropolisAssets assets = new();
        [SerializeField, HideInInspector] private bool assetsInitialized;

        /// <summary>Pack prefabs; the architecture, sarcophagi, bones and braziers are generated meshes.</summary>
        [Serializable]
        public class NecropolisAssets
        {
            [Tooltip("Colonnes entières (salle hypostyle, sommet de la ziggourat).")] public GameObject[] columns;
            [Tooltip("Statues gardiennes du vestibule de spawn.")] public GameObject[] statues;
            [Tooltip("Colonnes brisées (débris de la salle, ossuaire).")] public GameObject[] brokenColumns;
            [Tooltip("Rochers (éboulement du couloir, débris de la salle).")] public GameObject[] rocks;
            [Tooltip("Feu de camp (vestibule).")] public GameObject[] campfires;
            [Tooltip("Cercle magique du rituel (sommet).")] public GameObject[] magicCircles;
        }

        /// <summary>The prefabs the generator was built with (LowPolyDungeons, camping props, Hovl magic circles).</summary>
        public static NecropolisAssets DefaultAssets()
        {
            var column = MapSettingsAssets.Prefab("Assets/LowPolyDungeonsLite/Prefabs/Column_01.prefab");
            return new NecropolisAssets
            {
                columns = column,
                statues = column,
                brokenColumns = column,
                rocks = MapSettingsAssets.Prefab("Assets/LowPolyDungeonsLite/Prefabs/Rock_01.prefab"),
                campfires = MapSettingsAssets.Prefab("Assets/URP GanzSe Free Camping Props/Prefabs/FCP_Campfire_Type1_Color1.prefab"),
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


        public static NecropolisMapSettings Load(bool create = false) => MapSettingsAssets.Load<NecropolisMapSettings>(AssetPath, create);
    }
}
