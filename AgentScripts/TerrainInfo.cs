public static class TerrainInfo
{
    public static string Run()
    {
        var t = UnityEngine.Object.FindAnyObjectByType<UnityEngine.Terrain>();
        var d = t.terrainData;
        var a = d.GetAlphamaps(d.alphamapResolution / 2, d.alphamapResolution / 2, 1, 1);
        return $"layers={d.terrainLayers.Length} first={d.terrainLayers[0]?.diffuseTexture} mat={t.materialTemplate?.shader?.name} alpha=({a[0,0,0]:F2},{a[0,0,1]:F2},{a[0,0,2]:F2},{a[0,0,3]:F2}) res={d.alphamapResolution}";
    }
}
