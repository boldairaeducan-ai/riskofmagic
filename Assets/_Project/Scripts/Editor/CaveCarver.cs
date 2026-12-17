using System.Collections.Generic;
using System.IO;
using RiskOfMagic.Maps;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;

namespace RiskOfMagic.Editor
{
    /// <summary>
    /// Carves a <see cref="CaveShape"/>: signed distance field (tunnel capsules with a flat floor, noisy walls; &lt; 0 = air)
    /// meshed with surface nets, kept only under the terrain (+ clip margin); terrain holes (TerrainData.SetHoles, also in the
    /// collider) where the ground surface lies inside the cave. Re-carving first restores the holes the cave cut before.
    /// The mesh is stored as an asset next to the scene ({scene}_Caves/), reused on later carves.
    /// </summary>
    internal static class CaveCarver
    {
        private const string DefaultMaterialPath = "Assets/_Project/Materials/M_CaveRock.mat";

        private readonly struct Segment
        {
            public readonly Vector3 A, B;
            public readonly float RadiusA, RadiusB, FloorA, FloorB;
            public readonly bool Floor;

            public Segment(CaveNode a, CaveNode b)
            {
                A = a.transform.position;
                B = b.transform.position;
                RadiusA = a.radius;
                RadiusB = b.radius;
                FloorA = a.FloorY;
                FloorB = b.FloorY;
                Floor = a.flatFloor && b.flatFloor;
            }
        }

        private sealed class Context
        {
            public Segment[] Segments;
            public float Noise, Frequency, FloorNoise, Offset;

            public float Field(Vector3 p)
            {
                float wall = Noise * WallNoise(p, Frequency, Offset);
                float d = float.MaxValue;
                foreach (var s in Segments)
                {
                    var ab = s.B - s.A;
                    float t = ab.sqrMagnitude < 1e-4f ? 0f : Mathf.Clamp01(Vector3.Dot(p - s.A, ab) / ab.sqrMagnitude);
                    float capsule = Vector3.Distance(p, s.A + ab * t) - Mathf.Lerp(s.RadiusA, s.RadiusB, t) + wall;
                    if (s.Floor)
                        capsule = Mathf.Max(capsule, Mathf.Lerp(s.FloorA, s.FloorB, t) - p.y + FloorNoise * wall);
                    d = Mathf.Min(d, capsule);
                }
                return d;
            }
        }

        /// <summary>Cheap 3D noise in about [-1, 1] from three Perlin planes, two octaves.</summary>
        private static float WallNoise(Vector3 p, float f, float o)
        {
            static float N(Vector3 q, float f, float o) =>
                (Mathf.PerlinNoise(q.x * f + o, q.y * f + 31f) + Mathf.PerlinNoise(q.y * f + 17f, q.z * f + o) + Mathf.PerlinNoise(q.z * f + 53f, q.x * f + 7f)) / 3f - 0.5f;
            return 2f * N(p, f, o) + 0.6f * N(p, f * 3.2f, o + 91f);
        }

        /// <summary>Carves the cave. assetFolder: where the mesh asset goes (default: {scene folder}/{scene}_Caves).</summary>
        public static bool Carve(CaveShape shape, string assetFolder = null)
        {
            var nodes = shape.Nodes;
            if (nodes.Length == 0)
            {
                Debug.LogWarning($"[Cave] {shape.name} : aucun CaveNode enfant.", shape);
                return false;
            }
            if (assetFolder == null)
            {
                string scenePath = shape.gameObject.scene.path;
                if (string.IsNullOrEmpty(scenePath))
                {
                    EditorUtility.DisplayDialog("Caverne", "Sauvegarde la scène avant de creuser (le maillage est enregistré à côté).", "OK");
                    return false;
                }
                assetFolder = $"{Path.GetDirectoryName(scenePath)?.Replace('\\', '/')}/{Path.GetFileNameWithoutExtension(scenePath)}_Caves";
            }

            var context = new Context
            {
                Segments = shape.Segments().ConvertAll(s => new Segment(s.a, s.b)).ToArray(),
                Noise = shape.wallNoise,
                Frequency = shape.noiseFrequency,
                FloorNoise = shape.floorNoise,
                Offset = shape.seed * 13.37f % 1000f
            };

            // Bounds of the field: every node sphere + wall relief.
            var bounds = new Bounds(nodes[0].transform.position, Vector3.zero);
            float pad = shape.wallNoise * 1.6f + shape.cellSize * 2f;
            foreach (var n in nodes)
                bounds.Encapsulate(new Bounds(n.transform.position, Vector3.one * 2f * (n.radius + pad)));

            Undo.RegisterCompleteObjectUndo(shape, "Creuser la caverne");
            RestoreHoles(shape);
            var terrains = Overlapping(bounds);
            CutHoles(shape, context, bounds, terrains);
            var mesh = BuildMesh(shape, context, bounds, terrains);
            if (mesh == null)
                return false;
            StoreMesh(shape, mesh, assetFolder);
            AttachMesh(shape);
            EditorUtility.SetDirty(shape);
            EditorSceneManager.MarkSceneDirty(shape.gameObject.scene);
            return true;
        }

        /// <summary>Restores the terrain holes and removes the cave mesh object (the mesh asset stays, reused next time).</summary>
        public static void Remove(CaveShape shape)
        {
            Undo.RegisterCompleteObjectUndo(shape, "Retirer la caverne");
            RestoreHoles(shape);
            var child = shape.transform.Find("CaveMesh");
            if (child != null)
                Undo.DestroyObjectImmediate(child.gameObject);
            EditorUtility.SetDirty(shape);
            EditorSceneManager.MarkSceneDirty(shape.gameObject.scene);
        }

        // ================================================================ Terrain holes

        private static List<Terrain> Overlapping(Bounds b)
        {
            var list = new List<Terrain>();
            foreach (var t in Object.FindObjectsByType<Terrain>(FindObjectsSortMode.None))
            {
                if (t.terrainData == null)
                    continue;
                var pos = t.transform.position;
                var size = t.terrainData.size;
                if (b.max.x >= pos.x && b.min.x <= pos.x + size.x && b.max.z >= pos.z && b.min.z <= pos.z + size.z)
                    list.Add(t);
            }
            return list;
        }

        /// <summary>Terrain height and hole map (read once, after the holes are cut).</summary>
        private sealed class GroundSampler
        {
            private readonly List<(Terrain terrain, bool[,] solid, int res)> terrains = new();

            public GroundSampler(List<Terrain> list)
            {
                foreach (var t in list)
                {
                    int res = t.terrainData.holesResolution;
                    terrains.Add((t, t.terrainData.GetHoles(0, 0, res, res), res));
                }
            }

            /// <summary>Ground height at x/z (null outside every terrain); solid = false over a hole.</summary>
            public float? Height(float x, float z, out bool solid)
            {
                foreach (var (t, holes, res) in terrains)
                {
                    var pos = t.transform.position;
                    var size = t.terrainData.size;
                    if (x < pos.x || x > pos.x + size.x || z < pos.z || z > pos.z + size.z)
                        continue;
                    int xi = Mathf.Clamp((int)((x - pos.x) / size.x * res), 0, res - 1);
                    int zi = Mathf.Clamp((int)((z - pos.z) / size.z * res), 0, res - 1);
                    solid = holes[zi, xi];
                    return t.SampleHeight(new Vector3(x, 0f, z)) + pos.y;
                }
                solid = false;
                return null;
            }
        }

        private static void RestoreHoles(CaveShape shape)
        {
            foreach (var carved in shape.carvedHoles)
            {
                if (carved.terrain == null || carved.cells.Count == 0)
                    continue;
                var data = carved.terrain.terrainData;
                int res = data.holesResolution;
                var solid = data.GetHoles(0, 0, res, res);
                foreach (int cell in carved.cells)
                    solid[cell / res, cell % res] = true;
                Undo.RegisterCompleteObjectUndo(data, "Caverne");
                data.SetHoles(0, 0, solid);
                EditorUtility.SetDirty(data);
            }
            shape.carvedHoles.Clear();
        }

        private static void CutHoles(CaveShape shape, Context context, Bounds bounds, List<Terrain> terrains)
        {
            foreach (var terrain in terrains)
            {
                var data = terrain.terrainData;
                var pos = terrain.transform.position;
                int res = data.holesResolution;
                float cellX = data.size.x / res, cellZ = data.size.z / res;
                int x0 = Mathf.Clamp(Mathf.FloorToInt((bounds.min.x - pos.x) / cellX), 0, res - 1);
                int x1 = Mathf.Clamp(Mathf.CeilToInt((bounds.max.x - pos.x) / cellX), 0, res - 1);
                int z0 = Mathf.Clamp(Mathf.FloorToInt((bounds.min.z - pos.z) / cellZ), 0, res - 1);
                int z1 = Mathf.Clamp(Mathf.CeilToInt((bounds.max.z - pos.z) / cellZ), 0, res - 1);
                var solid = data.GetHoles(0, 0, res, res);
                var carved = new CaveShape.CarvedHoles { terrain = terrain };
                for (int zi = z0; zi <= z1; zi++)
                    for (int xi = x0; xi <= x1; xi++)
                    {
                        if (!solid[zi, xi])
                            continue; // already a hole (painted by hand or another cave)
                        float x = pos.x + (xi + 0.5f) * cellX, z = pos.z + (zi + 0.5f) * cellZ;
                        float y = terrain.SampleHeight(new Vector3(x, 0f, z)) + pos.y;
                        if (context.Field(new Vector3(x, y, z)) >= 0f)
                            continue;
                        solid[zi, xi] = false;
                        carved.cells.Add(zi * res + xi);
                    }
                if (carved.cells.Count == 0)
                    continue;
                Undo.RegisterCompleteObjectUndo(data, "Caverne");
                data.SetHoles(0, 0, solid);
                EditorUtility.SetDirty(data);
                shape.carvedHoles.Add(carved);
                Debug.Log($"[Cave] {shape.name} : {carved.cells.Count} cellules de trou dans {terrain.name}.", shape);
            }
        }

        // ================================================================ Mesh (surface nets)

        private static Mesh BuildMesh(CaveShape shape, Context context, Bounds bounds, List<Terrain> terrains)
        {
            float cell = shape.cellSize;
            var min = bounds.min;
            int nx = Mathf.CeilToInt(bounds.size.x / cell) + 1;
            int ny = Mathf.CeilToInt(bounds.size.y / cell) + 1;
            int nz = Mathf.CeilToInt(bounds.size.z / cell) + 1;
            if ((long)nx * ny * nz > 40_000_000L)
            {
                EditorUtility.DisplayDialog("Caverne", $"Grille trop grande ({nx}×{ny}×{nz}) : augmente la taille des cellules ou découpe la caverne.", "OK");
                return null;
            }
            int Index(int i, int j, int k) => (k * ny + j) * nx + i;
            Vector3 Point(int i, int j, int k) => min + new Vector3(i, j, k) * cell;

            var field = new float[nx * ny * nz];
            try
            {
                for (int k = 0; k < nz; k++)
                {
                    if (k % 4 == 0 && EditorUtility.DisplayCancelableProgressBar("Caverne", "Champ de distance…", (float)k / nz))
                        return null;
                    for (int j = 0; j < ny; j++)
                        for (int i = 0; i < nx; i++)
                            field[Index(i, j, k)] = context.Field(Point(i, j, k));
                }
            }
            finally
            {
                EditorUtility.ClearProgressBar();
            }

            // One vertex per cell crossed by the surface: average of the edge crossings.
            int cx = nx - 1, cy = ny - 1, cz = nz - 1;
            int CellIndex(int i, int j, int k) => (k * cy + j) * cx + i;
            var cellVertex = new int[cx * cy * cz];
            var vertices = new List<Vector3>();
            for (int k = 0; k < cz; k++)
                for (int j = 0; j < cy; j++)
                    for (int i = 0; i < cx; i++)
                    {
                        int id = CellIndex(i, j, k);
                        cellVertex[id] = -1;
                        int air = 0;
                        for (int c = 0; c < 8; c++)
                            if (field[Index(i + (c & 1), j + ((c >> 1) & 1), k + ((c >> 2) & 1))] < 0f)
                                air++;
                        if (air == 0 || air == 8)
                            continue;
                        var sum = Vector3.zero;
                        int count = 0;
                        for (int a = 0; a < 8; a++)
                            for (int bit = 1; bit <= 4; bit <<= 1)
                            {
                                if ((a & bit) != 0)
                                    continue;
                                int b = a | bit;
                                int ai = i + (a & 1), aj = j + ((a >> 1) & 1), ak = k + ((a >> 2) & 1);
                                int bi = i + (b & 1), bj = j + ((b >> 1) & 1), bk = k + ((b >> 2) & 1);
                                float fa = field[Index(ai, aj, ak)], fb = field[Index(bi, bj, bk)];
                                if (fa < 0f == fb < 0f)
                                    continue;
                                sum += Vector3.Lerp(Point(ai, aj, ak), Point(bi, bj, bk), fa / (fa - fb));
                                count++;
                            }
                        cellVertex[id] = vertices.Count;
                        vertices.Add(sum / count);
                    }

            // One quad per grid edge crossing the surface, oriented to face the air.
            var quads = new List<int>();
            var axes = new[] { Vector3Int.right, Vector3Int.up, new Vector3Int(0, 0, 1) };
            var q = new int[4];
            for (int k = 0; k < nz; k++)
                for (int j = 0; j < ny; j++)
                    for (int i = 0; i < nx; i++)
                        for (int axis = 0; axis < 3; axis++)
                        {
                            var e = axes[axis];
                            int i2 = i + e.x, j2 = j + e.y, k2 = k + e.z;
                            if (i2 >= nx || j2 >= ny || k2 >= nz)
                                continue;
                            float f0 = field[Index(i, j, k)], f1 = field[Index(i2, j2, k2)];
                            if (f0 < 0f == f1 < 0f)
                                continue;
                            var u = axes[(axis + 1) % 3];
                            var v = axes[(axis + 2) % 3];
                            bool ok = true;
                            for (int n = 0; n < 4 && ok; n++)
                            {
                                int du = n == 1 || n == 2 ? 0 : -1;
                                int dv = n >= 2 ? 0 : -1;
                                int ci = i + u.x * du + v.x * dv, cj = j + u.y * du + v.y * dv, ck = k + u.z * du + v.z * dv;
                                if (ci < 0 || cj < 0 || ck < 0 || ci >= cx || cj >= cy || ck >= cz)
                                    ok = false;
                                else if ((q[n] = cellVertex[CellIndex(ci, cj, ck)]) < 0)
                                    ok = false;
                            }
                            if (!ok)
                                continue;
                            var normal = Vector3.Cross(vertices[q[1]] - vertices[q[0]], vertices[q[2]] - vertices[q[0]]);
                            var toAir = f0 < 0f ? -(Vector3)e : (Vector3)e;
                            if (Vector3.Dot(normal, toAir) >= 0f)
                                quads.AddRange(new[] { q[0], q[1], q[2], q[3] });
                            else
                                quads.AddRange(new[] { q[0], q[3], q[2], q[1] });
                        }

            Smooth(vertices, quads, shape.smoothing);
            var ground = new GroundSampler(terrains);
            SnapUnderSolidGround(vertices, ground);

            // Kept only under the ground (+ margin over the holes).
            var triangles = new List<int>();
            for (int n = 0; n < quads.Count; n += 4)
            {
                int a = quads[n], b = quads[n + 1], c = quads[n + 2], d = quads[n + 3];
                var centroid = (vertices[a] + vertices[b] + vertices[c] + vertices[d]) * 0.25f;
                if (ground.Height(centroid.x, centroid.z, out _) is float h && centroid.y > h + shape.clipMargin)
                    continue;
                triangles.AddRange(new[] { a, b, c, a, c, d });
            }

            if (triangles.Count == 0)
            {
                EditorUtility.DisplayDialog("Caverne", "Aucune paroi sous le terrain : la caverne est entièrement au-dessus du sol ?", "OK");
                return null;
            }

            // Local space of the shape (the mesh object sits at the shape's transform).
            var toLocal = shape.transform.worldToLocalMatrix;
            var local = new List<Vector3>(vertices.Count);
            foreach (var p in vertices)
                local.Add(toLocal.MultiplyPoint3x4(p));
            var mesh = new Mesh { indexFormat = IndexFormat.UInt32 };
            mesh.SetVertices(local);
            mesh.SetTriangles(triangles, 0);
            mesh.RecalculateNormals();
            // Box-projected world UVs (dominant normal axis), 4 m tiles.
            var normals = mesh.normals;
            var uvs = new Vector2[vertices.Count];
            for (int n = 0; n < uvs.Length; n++)
            {
                var p = vertices[n];
                var a = new Vector3(Mathf.Abs(normals[n].x), Mathf.Abs(normals[n].y), Mathf.Abs(normals[n].z));
                uvs[n] = (a.y >= a.x && a.y >= a.z ? new Vector2(p.x, p.z) : a.x >= a.z ? new Vector2(p.z, p.y) : new Vector2(p.x, p.y)) / 4f;
            }
            mesh.uv = uvs;
            mesh.RecalculateTangents();
            mesh.RecalculateBounds();
            Debug.Log($"[Cave] {shape.name} : {vertices.Count} sommets, {triangles.Count / 3} triangles (grille {nx}×{ny}×{nz}).", shape);
            return mesh;
        }

        /// <summary>Taubin smoothing (shrink-free Laplacian) over the quad graph: removes the surface nets' terracing.</summary>
        private static void Smooth(List<Vector3> vertices, List<int> quads, int iterations)
        {
            if (iterations <= 0)
                return;
            var neighbours = new List<int>[vertices.Count];
            void Link(int a, int b)
            {
                (neighbours[a] ??= new List<int>(6)).Add(b);
                (neighbours[b] ??= new List<int>(6)).Add(a);
            }
            for (int n = 0; n < quads.Count; n += 4)
                for (int e = 0; e < 4; e++)
                {
                    int a = quads[n + e], b = quads[n + (e + 1) % 4];
                    if (neighbours[a] == null || !neighbours[a].Contains(b))
                        Link(a, b);
                }
            var next = new Vector3[vertices.Count];
            for (int it = 0; it < iterations * 2; it++)
            {
                float factor = it % 2 == 0 ? 0.5f : -0.53f;
                for (int v = 0; v < vertices.Count; v++)
                {
                    var list = neighbours[v];
                    if (list == null || list.Count == 0)
                    {
                        next[v] = vertices[v];
                        continue;
                    }
                    var avg = Vector3.zero;
                    foreach (int o in list)
                        avg += vertices[o];
                    avg /= list.Count;
                    next[v] = vertices[v] + factor * (avg - vertices[v]);
                }
                for (int v = 0; v < vertices.Count; v++)
                    vertices[v] = next[v];
            }
        }

        /// <summary>
        /// Vertices above solid ground (no hole) go just under it: the mesh border then hides under the terrain instead of
        /// sticking out as a curb along the stair-stepped hole edges, and the floor joins the terrain without a lip.
        /// </summary>
        private static void SnapUnderSolidGround(List<Vector3> vertices, GroundSampler ground)
        {
            const float skin = 0.06f;
            for (int v = 0; v < vertices.Count; v++)
            {
                var p = vertices[v];
                if (ground.Height(p.x, p.z, out bool solid) is float h && solid && p.y > h - skin)
                    vertices[v] = new Vector3(p.x, h - skin, p.z);
            }
        }

        private static void StoreMesh(CaveShape shape, Mesh mesh, string folder)
        {
            mesh.name = $"{shape.name}_Cave";
            if (shape.carvedMesh != null && AssetDatabase.Contains(shape.carvedMesh))
            {
                EditorUtility.CopySerialized(mesh, shape.carvedMesh);
                shape.carvedMesh.name = mesh.name;
                EditorUtility.SetDirty(shape.carvedMesh);
                Object.DestroyImmediate(mesh);
            }
            else
            {
                Directory.CreateDirectory(folder);
                AssetDatabase.Refresh();
                AssetDatabase.CreateAsset(mesh, AssetDatabase.GenerateUniqueAssetPath($"{folder}/{shape.name}_Cave.asset"));
                shape.carvedMesh = mesh;
            }
            AssetDatabase.SaveAssets();
        }

        private static void AttachMesh(CaveShape shape)
        {
            var child = shape.transform.Find("CaveMesh");
            GameObject go;
            if (child != null)
                go = child.gameObject;
            else
            {
                go = new GameObject("CaveMesh");
                Undo.RegisterCreatedObjectUndo(go, "Creuser la caverne");
                go.transform.SetParent(shape.transform, false);
            }
            go.transform.localPosition = Vector3.zero;
            go.transform.localRotation = Quaternion.identity;
            go.transform.localScale = Vector3.one;
            go.layer = shape.gameObject.layer;
            if (!go.TryGetComponent(out MeshFilter filter))
                filter = go.AddComponent<MeshFilter>();
            filter.sharedMesh = shape.carvedMesh;
            if (!go.TryGetComponent(out MeshRenderer renderer))
                renderer = go.AddComponent<MeshRenderer>();
            renderer.sharedMaterial = shape.material != null ? shape.material : DefaultMaterial();
            if (!go.TryGetComponent(out MeshCollider collider))
                collider = go.AddComponent<MeshCollider>();
            collider.sharedMesh = null; // refresh the cooked mesh
            collider.sharedMesh = shape.carvedMesh;
            GameObjectUtility.SetStaticEditorFlags(go, StaticEditorFlags.ContributeGI | StaticEditorFlags.BatchingStatic | StaticEditorFlags.OccluderStatic);
        }

        private static Material DefaultMaterial()
        {
            var material = AssetDatabase.LoadAssetAtPath<Material>(DefaultMaterialPath);
            if (material != null)
                return material;
            var shader = Shader.Find("Universal Render Pipeline/Lit");
            if (shader == null)
                shader = Shader.Find("Standard");
            material = new Material(shader) { name = "M_CaveRock" };
            material.SetColor("_BaseColor", new Color(0.27f, 0.25f, 0.23f));
            material.SetFloat("_Smoothness", 0.15f);
            Directory.CreateDirectory(Path.GetDirectoryName(DefaultMaterialPath) ?? "Assets");
            AssetDatabase.CreateAsset(material, DefaultMaterialPath);
            return material;
        }
    }
}
