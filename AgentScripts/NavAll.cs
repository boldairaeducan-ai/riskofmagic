using UnityEngine; using UnityEngine.AI;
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
public static class NavCheck2
{
    // Bakes with the grotto rockfall variant 0 only (as the runtime does after picking a layout), then runs NavCheck.
    public static string Run()
    {
        var group = GameObject.Find("Level/GrottoEntrance").transform;
        for (int i = 0; i < group.childCount; i++) group.GetChild(i).gameObject.SetActive(i == 0);
        var surface = Object.FindAnyObjectByType<Unity.AI.Navigation.NavMeshSurface>();
        var data = surface.navMeshData;
        surface.BuildNavMesh();
        string r = NavCheck.Run();
        for (int i = 0; i < group.childCount; i++) group.GetChild(i).gameObject.SetActive(true);
        surface.navMeshData = data; surface.AddData();
        return r;
    }
}
