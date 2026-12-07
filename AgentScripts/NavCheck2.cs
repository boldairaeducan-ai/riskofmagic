using UnityEngine;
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
