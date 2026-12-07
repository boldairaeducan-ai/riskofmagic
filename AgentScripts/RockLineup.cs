using UnityEditor;
using UnityEngine;
public static class RockLineup
{
    public static string Run(string path)
    {
        string root = "Assets/HQP STUDIOS/Rocks and Terrains Pack - Low Poly/Prefabs/Rocks/";
        string[] folders = { "Block Rocks/Moss Block Rocks", "Flat Rocks/Moss Flat Rocks", "Sharp Rocks/Moss Sharp Rocks", "Square Rocks/Moss Square Rocks", "Stonehenge Rocks/Moss_Stonehenges", "Tiles/Moss Tiles", "Block Rocks/Block Rocks", "Sharp Rocks/Sharp Rocks" };
        var holder = new GameObject("Lineup");
        float x = 0f;
        var info = new System.Text.StringBuilder();
        foreach (var f in folders)
        {
            var guids = AssetDatabase.FindAssets("t:Prefab", new[] { root + f });
            var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(AssetDatabase.GUIDToAssetPath(guids[0]));
            var go = (GameObject)PrefabUtility.InstantiatePrefab(prefab);
            go.transform.SetParent(holder.transform);
            var b = go.GetComponentInChildren<Renderer>().bounds;
            float s = 4f / Mathf.Max(b.size.x, b.size.y, b.size.z);
            go.transform.localScale *= s;
            go.transform.position = new Vector3(x, 300f, 0f);
            info.Append($"{f}: {b.size}; ");
            x += 6f;
        }
        holder.transform.position = new Vector3(0, 0, 0);
        ForestCam.Shot(21f, 304f, -14f, 15f, 0f, 60f, path, false);
        Object.DestroyImmediate(holder);
        return info.ToString();
    }
}
