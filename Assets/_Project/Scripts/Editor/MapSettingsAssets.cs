using System;
using System.Linq;
using UnityEditor;
using UnityEngine;

namespace RiskOfMagic.Editor
{
    /// <summary>Settings of a map generator: fills its asset lists with the default prefabs once (new asset or reset).</summary>
    internal interface IMapSettings
    {
        void EnsureAssets();
    }

    /// <summary>Loads (or creates) the editor-only settings assets of the map generators, in Configs/Maps.</summary>
    internal static class MapSettingsAssets
    {
        /// <summary>The asset at path, or defaults when it does not exist (create = make the asset).</summary>
        public static T Load<T>(string path, bool create) where T : ScriptableObject
        {
            var settings = AssetDatabase.LoadAssetAtPath<T>(path);
            if (settings == null)
            {
                settings = ScriptableObject.CreateInstance<T>();
                if (create)
                {
                    if (!AssetDatabase.IsValidFolder("Assets/_Project/Configs/Maps"))
                        AssetDatabase.CreateFolder("Assets/_Project/Configs", "Maps");
                    AssetDatabase.CreateAsset(settings, path);
                }
            }
            (settings as IMapSettings)?.EnsureAssets();
            return settings;
        }

        /// <summary>Prefab at path (warning when missing: the category is then empty).</summary>
        public static GameObject[] Prefab(string path)
        {
            var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(path);
            if (prefab == null)
                Debug.LogWarning($"[Map settings] Missing default prefab {path}.");
            return prefab != null ? new[] { prefab } : Array.Empty<GameObject>();
        }

        /// <summary>Every prefab of a folder, sorted by path (stable order).</summary>
        public static GameObject[] Folder(string folder)
        {
            if (!AssetDatabase.IsValidFolder(folder))
            {
                Debug.LogWarning($"[Map settings] Missing default folder {folder}.");
                return Array.Empty<GameObject>();
            }
            return AssetDatabase.FindAssets("t:Prefab", new[] { folder })
                .Select(AssetDatabase.GUIDToAssetPath).OrderBy(p => p, StringComparer.Ordinal)
                .Select(AssetDatabase.LoadAssetAtPath<GameObject>).Where(p => p != null).ToArray();
        }

        /// <summary>One prefab of a category: the only one without touching the random sequence, else a random one.</summary>
        public static GameObject One(System.Random rng, GameObject[] options)
        {
            if (options == null || options.Length == 0)
                return null;
            return options.Length == 1 ? options[0] : options[rng.Next(options.Length)];
        }
    }
}
