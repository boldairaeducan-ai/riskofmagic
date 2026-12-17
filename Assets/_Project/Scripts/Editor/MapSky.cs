using UnityEditor;
using UnityEngine;

namespace RiskOfMagic.Editor
{
    /// <summary>
    /// Map skyboxes from the AllSkyFree pack (Skybox/6 Sided): each map gets its own copy of the source material (pack
    /// untouched, rewritten at each generation) with its tint, exposure and rotation. The pack skies have their sun/moon in
    /// the front (+Z) face: <see cref="AlignedRotation"/> turns the sky so it sits where the map's directional light comes from.
    /// </summary>
    public static class MapSky
    {
        /// <summary>Copy of <paramref name="source"/> (or of the pack material at <paramref name="defaultPath"/>) at <paramref name="path"/>.</summary>
        public static Material Apply(string path, Material source, string defaultPath, Color tint, float exposure, float rotation)
        {
            if (source == null)
                source = AssetDatabase.LoadAssetAtPath<Material>(defaultPath);
            if (source == null)
            {
                Debug.LogWarning($"[Risk of Magic] Sky {defaultPath} not found (AllSkyFree missing?): scene skybox kept.");
                return RenderSettings.skybox;
            }
            string folder = System.IO.Path.GetDirectoryName(path)?.Replace('\\', '/');
            if (!string.IsNullOrEmpty(folder) && !AssetDatabase.IsValidFolder(folder))
            {
                System.IO.Directory.CreateDirectory(folder);
                AssetDatabase.Refresh();
            }
            var material = AssetDatabase.LoadAssetAtPath<Material>(path);
            if (material == null)
            {
                material = new Material(source);
                AssetDatabase.CreateAsset(material, path);
            }
            else
            {
                material.shader = source.shader; // was a procedural sky before
                material.CopyPropertiesFromMaterial(source);
            }
            if (material.HasProperty("_Tint"))
                material.SetColor("_Tint", tint);
            if (material.HasProperty("_Exposure"))
                material.SetFloat("_Exposure", exposure);
            if (material.HasProperty("_Rotation"))
                material.SetFloat("_Rotation", Mathf.Repeat(rotation, 360f));
            EditorUtility.SetDirty(material);
            return material;
        }

        /// <summary>Sky rotation that puts the pack's sun (front face) opposite to a directional light of yaw <paramref name="lightYaw"/>.</summary>
        public static float AlignedRotation(float lightYaw, float offset = 0f) => Mathf.Repeat(-(lightYaw + 180f) + offset, 360f);
    }
}
