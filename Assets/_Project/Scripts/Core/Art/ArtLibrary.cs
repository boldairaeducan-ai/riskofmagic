using System;
using System.Collections.Generic;
using RiskOfMagic.Combat;
using RiskOfMagic.Enemies.Elites;
using RiskOfMagic.Items;
using UnityEngine;

namespace RiskOfMagic.Core
{
    /// <summary>
    /// User-owned art slots (Resources/ArtLibrary.asset): never overwritten by the builders, which only append
    /// missing entries. Prefab entries are applied by Build Prototype Scene (the model is nested in the generated
    /// prefab and replaces the placeholder renderers); menu art, cursor and icons are read at runtime.
    /// </summary>
    [CreateAssetMenu(menuName = "Risk of Magic/Art Library", fileName = "ArtLibrary")]
    public class ArtLibrary : ScriptableObject
    {
        public const string ResourcePath = "ArtLibrary";

        public enum Category : byte { Vfx, Projectile, Interactable }

        [Serializable]
        public class PrefabArt
        {
            [Tooltip("Generated prefab name (do not edit).")] public string name;
            [Tooltip("Your model / effect. Empty = placeholder.")] public GameObject model;
            [Tooltip("Keep the placeholder renderers visible as well (lines, rings, trails driven by code).")] public bool keepPlaceholder;
            public Vector3 offset;
            public Vector3 rotation;
            public float scale = 1f;
            [Min(0f), Tooltip("Effects only: minimum time (s) before the effect is released. 0 = automatic (Particle System durations). Needed for VFX Graph art.")]
            public float lifetime;
            [Tooltip("Children of the model whose name contains one of these words are hidden (effect packs: Smoke, Dust).")]
            public string[] hiddenParts = { "Smoke", "Dust" };
        }

        /// <summary>Deactivates the children of <paramref name="root"/> whose name contains one of <paramref name="words"/>.</summary>
        public static void HideParts(GameObject root, string[] words)
        {
            if (root == null || words == null || words.Length == 0)
                return;
            foreach (var child in root.GetComponentsInChildren<Transform>(true))
            {
                if (child == root.transform)
                    continue;
                foreach (string word in words)
                    if (!string.IsNullOrEmpty(word) && child.name.IndexOf(word, StringComparison.OrdinalIgnoreCase) >= 0)
                    {
                        child.gameObject.SetActive(false);
                        break;
                    }
            }
        }

        [Serializable]
        public class StatusArt
        {
            [Tooltip("Do not edit.")] public string name;
            public StatusType status;
            public Sprite icon;
            [Tooltip("Shown in the HUD status bar.")] public bool visible = true;
            public bool debuff;
            [Tooltip("Also shown in the icon row above enemies.")] public bool aboveEnemies;
            [Tooltip("Optional effect attached at the feet of anyone under this status (every peer).")] public GameObject attachedEffect;
        }

        [Serializable]
        public class RarityArt
        {
            [Tooltip("Do not edit.")] public string name;
            public ItemRarity rarity;
            [Tooltip("Fallback icon of items of this rarity without their own icon.")] public Sprite icon;
            [Tooltip("Optional light beam above dropped items of this rarity (child of the pickup, feet at its pivot). Empty = generated beam.")]
            public GameObject beam;
        }

        /// <summary>One-shot effect played by code (juice). Empty prefab = the generated placeholder effect.</summary>
        [Serializable]
        public class EffectSlot
        {
            public GameObject prefab;
            [Min(0.01f)] public float scale = 1f;
            [Min(0.1f), Tooltip("Destroyed after this many seconds (orbs: ignored, they live until they reach the player).")] public float lifetime = 2f;

            public bool IsSet => prefab != null;

            /// <summary>Instantiates the prefab (local, not networked) and destroys it after its lifetime. Null if unset.</summary>
            public GameObject Spawn(Vector3 position, Quaternion rotation, float scaleMultiplier = 1f)
            {
                if (prefab == null)
                    return null;
                var go = UnityEngine.Object.Instantiate(prefab, position, rotation);
                go.transform.localScale = prefab.transform.localScale * (scale * scaleMultiplier);
                UnityEngine.Object.Destroy(go, lifetime);
                return go;
            }
        }

        /// <summary>Juice effects driven by code (RewardOrbs, ItemPickup, chests, landing, teleporter).</summary>
        [Serializable]
        public class JuiceArt
        {
            [Tooltip("One orb (pooled, moved by code towards the player).")] public EffectSlot goldOrb = new();
            public EffectSlot experienceOrb = new();
            [Tooltip("Item picked up, at the item.")] public EffectSlot itemPickup = new();
            [Tooltip("Item landing after flying out of a chest.")] public EffectSlot itemLanding = new();
            [Tooltip("Chest opened, at the chest.")] public EffectSlot chestOpen = new();
            [Tooltip("Local player landing from a fall, at the feet (scaled up to x1.5 with the fall speed).")] public EffectSlot landingDust = new();
            [Tooltip("Teleporter fully charged, at the teleporter.")] public EffectSlot teleporterCharged = new();
            [Tooltip("Teleporter event completed, at the teleporter.")] public EffectSlot teleporterReady = new();
            [Tooltip("Charge column (child of the teleporter): authored 1 m tall and 1 m wide, feet at the pivot; scaled with the charge.")]
            public GameObject teleporterPillar;
        }

        [Serializable]
        public class EliteArt
        {
            [Tooltip("Do not edit.")] public string name;
            public EliteAffix affix;
            [Tooltip("Shown above elite enemies.")] public Sprite icon;
        }

        [Serializable]
        public class DotArt
        {
            [Tooltip("Do not edit.")] public string name;
            public DamageType type;
            [Tooltip("Shown above enemies and in the player's status bar while the damage over time is active.")] public Sprite icon;
        }

        [Header("Menus")]
        [Tooltip("Replaces the « RISK OF MAGIC » title of the main menu.")] public Sprite logo;
        [Tooltip("Optional full-screen image covering the 3D menu set (Prefabs/Menu/MenuBackdrop).")] public Sprite menuBackground;
        [Tooltip("Full-screen image of the loading screen.")] public Sprite loadingBackground;
        [Tooltip("Texture imported as « Cursor ».")] public Texture2D cursor;
        public Vector2 cursorHotspot;

        [Header("Icons")]
        public List<StatusArt> statuses = new();
        public List<RarityArt> rarities = new();
        public List<EliteArt> elites = new();
        public List<DotArt> dots = new();

        [Header("Juice (effects played by code; empty = generated effect)")]
        public JuiceArt juice = new();

        /// <summary>Juice slots, or null without an ArtLibrary.</summary>
        public static JuiceArt Juice => Instance != null ? Instance.juice : null;

        public static RarityArt FindRarity(ItemRarity rarity)
        {
            var library = Instance;
            if (library == null)
                return null;
            foreach (var entry in library.rarities)
                if (entry != null && entry.rarity == rarity)
                    return entry;
            return null;
        }

        [Header("Prefabs (applied at runtime by ArtSlot: no rebuild needed)")]
        public List<PrefabArt> vfx = new();
        public List<PrefabArt> projectiles = new();
        public List<PrefabArt> interactables = new();

        private static ArtLibrary instance;
        private static bool loaded;

        /// <summary>Null when the asset doesn't exist (everything falls back to placeholders).</summary>
        public static ArtLibrary Instance
        {
            get
            {
                if (!loaded)
                {
                    instance = Resources.Load<ArtLibrary>(ResourcePath);
                    loaded = true;
                }
                return instance;
            }
        }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetStatics()
        {
            instance = null;
            loaded = false;
        }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void ApplyCursor()
        {
            var library = Instance;
            if (library != null && library.cursor != null)
                Cursor.SetCursor(library.cursor, library.cursorHotspot, CursorMode.Auto);
        }

        public PrefabArt Find(Category category, string key)
        {
            var list = category switch
            {
                Category.Vfx => vfx,
                Category.Projectile => projectiles,
                _ => interactables
            };
            foreach (var entry in list)
                if (entry.name == key)
                    return entry;
            return null;
        }

        public StatusArt GetStatus(StatusType type)
        {
            foreach (var entry in statuses)
                if (entry.status == type)
                    return entry;
            return null;
        }

        /// <summary>Item icon, else its rarity icon, else <paramref name="fallback"/>.</summary>
        public static Sprite ItemIcon(ItemDefinition item, Sprite fallback)
        {
            if (item == null)
                return fallback;
            if (item.icon != null)
                return item.icon;
            var rarityIcon = Instance != null ? Instance.GetRarityIcon(item.rarity) : null;
            return rarityIcon != null ? rarityIcon : fallback;
        }

        public Sprite GetEliteIcon(EliteAffix affix)
        {
            foreach (var entry in elites)
                if (entry.affix == affix)
                    return entry.icon;
            return null;
        }

        public DotArt GetDot(DamageType type)
        {
            foreach (var entry in dots)
                if (entry.type == type)
                    return entry;
            return null;
        }

        public Sprite GetRarityIcon(ItemRarity rarity)
        {
            foreach (var entry in rarities)
                if (entry.rarity == rarity)
                    return entry.icon;
            return null;
        }
    }
}
