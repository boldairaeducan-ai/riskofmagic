using UnityEngine;
using UnityEngine.AI;
public static class VariantCheck
{
    // Keeps one option of GrottoEntrance, rebakes, tests both grotto gaps, then restores.
    public static string Run(int keep)
    {
        var group = GameObject.Find("Level/GrottoEntrance").transform;
        for (int i = 0; i < group.childCount; i++) group.GetChild(i).gameObject.SetActive(i == keep);
        var surface = Object.FindAnyObjectByType<Unity.AI.Navigation.NavMeshSurface>();
        var data = surface.navMeshData;
        surface.BuildNavMesh();
        var spawn = GameObject.Find("PlayerSpawns").transform.position;
        NavMesh.SamplePosition(spawn, out var s, 4f, NavMesh.AllAreas);
        var grotto = new Vector3(68f, 0f, -66f);
        NavMesh.SamplePosition(grotto + Vector3.up * 5f, out var g, 10f, NavMesh.AllAreas);
        var path = new NavMeshPath();
        NavMesh.CalculatePath(s.position, g.position, NavMesh.AllAreas, path);
        float len = 0f; for (int i = 1; i < path.corners.Length; i++) len += Vector3.Distance(path.corners[i - 1], path.corners[i]);
        var last = path.corners.Length > 1 ? path.corners[path.corners.Length - 2] : Vector3.zero;
        for (int i = 0; i < group.childCount; i++) group.GetChild(i).gameObject.SetActive(true);
        surface.navMeshData = data; surface.AddData();
        return $"keep={keep} status={path.status} length={len:F0} entry corner={last:F0}";
    }
}
