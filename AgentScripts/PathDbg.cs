using UnityEngine;
using UnityEngine.AI;
public static class PathDbg
{
    public static string Run(float x, float z)
    {
        var t = Object.FindAnyObjectByType<Terrain>();
        var target = new Vector3(x, t.SampleHeight(new Vector3(x, 0, z)), z);
        var spawn = GameObject.Find("PlayerSpawns").transform.position;
        NavMesh.SamplePosition(spawn, out var s, 4f, NavMesh.AllAreas);
        NavMesh.SamplePosition(target, out var h, 3f, NavMesh.AllAreas);
        var path = new NavMeshPath();
        NavMesh.CalculatePath(s.position, h.position, NavMesh.AllAreas, path);
        var sb = new System.Text.StringBuilder($"{path.status} ");
        foreach (var c in path.corners) sb.Append($"{c:F0} ");
        // Probe the ramp lane on the navmesh.
        for (float r = 26; r <= 50; r += 4)
        {
            var p = new Vector2(62, 62) + new Vector2(Mathf.Cos(225 * Mathf.Deg2Rad), Mathf.Sin(225 * Mathf.Deg2Rad)) * r;
            var q = new Vector3(p.x, t.SampleHeight(new Vector3(p.x, 0, p.y)), p.y);
            bool on = NavMesh.SamplePosition(q, out var hh, 0.6f, NavMesh.AllAreas);
            sb.Append($"| r{r} on={on}");
        }
        return sb.ToString();
    }
}
