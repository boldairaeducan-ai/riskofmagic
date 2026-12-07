using UnityEngine;
using UnityEngine.AI;
public static class Ray
{
    public static string Run(float x0, float z0, float x1, float z1)
    {
        var t = Object.FindAnyObjectByType<Terrain>();
        Vector3 P(float x, float z) => new Vector3(x, t.SampleHeight(new Vector3(x, 0, z)), z);
        NavMesh.SamplePosition(P(x0, z0), out var a, 2f, NavMesh.AllAreas);
        NavMesh.SamplePosition(P(x1, z1), out var b, 2f, NavMesh.AllAreas);
        bool blocked = NavMesh.Raycast(a.position, b.position, out var hit, NavMesh.AllAreas);
        var sb = new System.Text.StringBuilder($"a={a.position:F1} b={b.position:F1} blocked={blocked} at={hit.position:F1}; ");
        var cols = Physics.OverlapSphere(hit.position, 3f);
        foreach (var c in cols) if (!(c is TerrainCollider)) sb.Append($"{c.name}({c.GetType().Name}) {c.bounds.center:F0} {c.bounds.size:F0}; ");
        return sb.ToString();
    }
}
