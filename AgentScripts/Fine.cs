using UnityEngine;
public static class Fine
{
    public static string Run(float x, float z0, float z1)
    {
        var t = Object.FindAnyObjectByType<Terrain>();
        var sb = new System.Text.StringBuilder();
        for (float z = z0; z <= z1; z += 0.5f) sb.Append($"{z}:{t.SampleHeight(new Vector3(x, 0, z)):F2} ");
        return sb.ToString();
    }
}
