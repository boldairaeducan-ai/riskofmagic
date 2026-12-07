using UnityEngine;
public static class THeights
{
    public static string Run()
    {
        var t = Object.FindAnyObjectByType<Terrain>();
        var d = t.terrainData;
        return $"{UnityEditor.AssetDatabase.GetAssetPath(d)} size={d.size} h(128,128)={d.GetHeight(128,128):F2} hmax={d.bounds.max.y:F1} pos={t.transform.position} sample0={t.SampleHeight(Vector3.zero):F1}";
    }
}
