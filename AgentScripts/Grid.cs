using UnityEngine;
using UnityEngine.AI;
public static class Grid
{
    // ASCII navmesh map around a point: '#' on navmesh, '.' off, 'C' collider above terrain.
    public static string Run(float cx, float cz, float half, float step)
    {
        var t = Object.FindAnyObjectByType<Terrain>();
        var sb = new System.Text.StringBuilder("\n");
        for (float z = cz + half; z >= cz - half; z -= step)
        {
            for (float x = cx - half; x <= cx + half; x += step)
            {
                var q = new Vector3(x, t.SampleHeight(new Vector3(x, 0, z)), z);
                bool on = NavMesh.SamplePosition(q, out _, 0.7f, NavMesh.AllAreas);
                bool col = Physics.Raycast(q + Vector3.up * 30, Vector3.down, out var h, 60f) && !(h.collider is TerrainCollider) && h.point.y > q.y + 0.3f;
                sb.Append(col ? (on ? 'c' : 'C') : on ? '#' : '.');
            }
            sb.Append('\n');
        }
        return sb.ToString();
    }
}
