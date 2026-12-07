public static class Lineup2
{
    public static string Run(string path)
    {
        string[] paths = { "Assets/Supercyan Free Forest Sample/Prefabs/High Quality/Stone/forestpack_stone_large_1.prefab", "Assets/Supercyan Free Forest Sample/Prefabs/High Quality/Stone/forestpack_stone_medium_1.prefab", "Assets/LowPolyDungeonsLite/Prefabs/Rock_01.prefab", "Assets/LowPolyDungeonsLite/Prefabs/Column_01.prefab", "Assets/HQP STUDIOS/Rocks and Terrains Pack - Low Poly/Prefabs/Rocks/Square Rocks/Square Rocks" };
        var holder = new UnityEngine.GameObject("Lineup");
        float x = 0f; var info = new System.Text.StringBuilder();
        foreach (var p in paths)
        {
            UnityEngine.GameObject prefab;
            if (p.EndsWith(".prefab")) prefab = UnityEditor.AssetDatabase.LoadAssetAtPath<UnityEngine.GameObject>(p);
            else prefab = UnityEditor.AssetDatabase.LoadAssetAtPath<UnityEngine.GameObject>(UnityEditor.AssetDatabase.GUIDToAssetPath(UnityEditor.AssetDatabase.FindAssets("t:Prefab", new[] { p })[3]));
            var go = (UnityEngine.GameObject)UnityEditor.PrefabUtility.InstantiatePrefab(prefab);
            go.transform.SetParent(holder.transform);
            var b = go.GetComponentInChildren<UnityEngine.Renderer>().bounds;
            go.transform.localScale *= 4f / UnityEngine.Mathf.Max(b.size.x, b.size.y, b.size.z);
            go.transform.position = new UnityEngine.Vector3(x, 300f, 0f);
            info.Append($"{prefab.name}: {b.size}; ");
            x += 6f;
        }
        ForestCam.Shot(12f, 303f, -12f, 10f, 0f, 60f, path, false);
        UnityEngine.Object.DestroyImmediate(holder);
        return info.ToString();
    }
}
