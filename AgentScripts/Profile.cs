using UnityEngine;
public static class Profile
{
    // Terrain height and topmost collider hit along a ray from a center.
    public static string Run(float cx, float cz, float angle, float r0, float r1)
    {
        var t = Object.FindAnyObjectByType<Terrain>();
        var sb = new System.Text.StringBuilder();
        for (float r = r0; r <= r1; r += 2)
        {
            var p = new Vector2(cx, cz) + new Vector2(Mathf.Cos(angle * Mathf.Deg2Rad), Mathf.Sin(angle * Mathf.Deg2Rad)) * r;
            float h = t.SampleHeight(new Vector3(p.x, 0, p.y));
            string hit = "";
            if (Physics.Raycast(new Vector3(p.x, 100, p.y), Vector3.down, out var rh, 200f) && rh.collider is not TerrainCollider)
                hit = $"[{rh.collider.name}@{rh.point.y:F0}]";
            sb.Append($"r{r}:{h:F1}{hit} ");
        }
        return sb.ToString();
    }
}
