using UnityEngine;
using UnityEngine.AI;
public static class Path2
{
    public static string Run(float x, float y, float z)
    {
        var spawn = GameObject.Find("PlayerSpawns").transform.position;
        NavMesh.SamplePosition(spawn, out var s, 4f, NavMesh.AllAreas);
        NavMesh.SamplePosition(new Vector3(x, y, z), out var h, 3f, NavMesh.AllAreas);
        var path = new NavMeshPath();
        NavMesh.CalculatePath(s.position, h.position, NavMesh.AllAreas, path);
        var sb = new System.Text.StringBuilder($"{path.status} target={h.position:F1} ");
        foreach (var c in path.corners) sb.Append($"{c:F1} ");
        return sb.ToString();
    }
    // Samples the navmesh along a segment (height from raycast down).
    public static string Line(float x0, float z0, float x1, float z1, int n)
    {
        var sb = new System.Text.StringBuilder();
        for (int i = 0; i <= n; i++)
        {
            var p = Vector3.Lerp(new Vector3(x0, 40, z0), new Vector3(x1, 40, z1), i / (float)n);
            string hit = Physics.Raycast(p, Vector3.down, out var rh, 80f) ? $"{rh.collider.name}@{rh.point.y:F1}" : "none";
            bool on = Physics.Raycast(p, Vector3.down, out rh, 80f) && NavMesh.SamplePosition(rh.point, out var nh, 0.5f, NavMesh.AllAreas);
            sb.Append($"[{p.x:F0},{p.z:F0} {hit} nav={on}] ");
        }
        return sb.ToString();
    }
}
