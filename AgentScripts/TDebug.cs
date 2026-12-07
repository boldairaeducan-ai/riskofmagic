using UnityEngine;
using UnityEditor;
public static class TDebug
{
    public static string Run()
    {
        string path = "Assets/_Project/Scenes/Maps/Terrain/_TDebug.asset";
        var sb = new System.Text.StringBuilder();
        for (int pass = 0; pass < 2; pass++)
        {
            var data = new TerrainData { heightmapResolution = 257, size = new Vector3(220, 60, 220) };
            AssetDatabase.DeleteAsset(path);
            AssetDatabase.CreateAsset(data, path);
            var h = new float[257, 257];
            for (int z = 0; z < 257; z++) for (int x = 0; x < 257; x++) h[z, x] = 0.3f;
            data.SetHeights(0, 0, h);
            sb.Append($"pass{pass} afterSet={data.GetHeight(10,10):F1} ");
            EditorUtility.SetDirty(data);
            AssetDatabase.SaveAssets();
            sb.Append($"afterSave={data.GetHeight(10,10):F1} res={data.heightmapResolution}; ");
        }
        AssetDatabase.DeleteAsset(path);
        return sb.ToString();
    }
}
