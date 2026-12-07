using UnityEngine;
using UnityEngine.AI;
public static class NavCheck
{
    public static string Run()
    {
        var tri = NavMesh.CalculateTriangulation();
        var sb = new System.Text.StringBuilder($"navmesh verts={tri.vertices.Length}; ");
        var spawn = GameObject.Find("PlayerSpawns").transform.position;
        if (!NavMesh.SamplePosition(spawn, out var s, 4f, NavMesh.AllAreas)) return sb + "spawn not on navmesh";
        int ok = 0, bad = 0;
        foreach (var spot in Object.FindObjectsByType<RiskOfMagic.Maps.SpawnSpot>(FindObjectsInactive.Exclude))
        {
            var path = new NavMeshPath();
            bool on = NavMesh.SamplePosition(spot.transform.position, out var h, 3f, NavMesh.AllAreas);
            if (on && NavMesh.CalculatePath(s.position, h.position, NavMesh.AllAreas, path) && path.status == NavMeshPathStatus.PathComplete) ok++;
            else { bad++; sb.Append($"{spot.Type} {spot.name} at {spot.transform.position:F0} on={on} status={path.status}; "); }
        }
        return sb + $"reachable={ok} unreachable={bad}";
    }
}
