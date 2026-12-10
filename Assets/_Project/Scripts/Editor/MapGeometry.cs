using System;
using System.Collections.Generic;
using System.Linq;
using RiskOfMagic.Maps;
using Unity.AI.Navigation;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;
using Object = UnityEngine.Object;
using Random = System.Random;

namespace RiskOfMagic.Editor
{
    /// <summary>
    /// Shared building blocks of the map generators (use with <c>using static</c>): boxes with world-scaled UVs stored in
    /// one mesh asset per map, procedural stone / unlit / transparent materials, terrain from a height function, pack
    /// props, layout variants, NavMesh flags, small geometry math. Call <see cref="Begin"/> first in BuildLevel.
    /// </summary>
    internal static class MapGeometry
    {
        private static string folder, prefix;
        private static Object meshContainer;
        private static readonly Dictionary<Vector3, Mesh> boxMeshes = new();
        private static readonly Dictionary<GameObject, Bounds> propBounds = new();
        private const float Tile = 4f;

        /// <summary>Prepares the map's asset folder (Assets/_Project/Scenes/Maps/{name}) and its (recreated) mesh asset.</summary>
        public static void Begin(string mapFolderName, string assetPrefix)
        {
            folder = $"Assets/_Project/Scenes/Maps/{mapFolderName}";
            prefix = assetPrefix;
            if (!AssetDatabase.IsValidFolder(folder))
                AssetDatabase.CreateFolder("Assets/_Project/Scenes/Maps", mapFolderName);
            string meshPath = $"{folder}/{prefix}_Meshes.asset";
            AssetDatabase.DeleteAsset(meshPath);
            meshContainer = new Mesh { name = $"{prefix}_Meshes" };
            AssetDatabase.CreateAsset(meshContainer, meshPath);
            boxMeshes.Clear();
        }

        public static string AssetFolder => folder;

        // ================================================================ Hierarchy

        public static Transform Group(Transform parent, string name)
        {
            var go = new GameObject(name);
            go.transform.SetParent(parent, false);
            return go.transform;
        }

        /// <summary>LayoutVariantGroup with one child per option (OptionA, OptionB...), one picked per stage.</summary>
        /// <summary>The option when enabled in the settings, else null (dropped by Variants).</summary>
        public static Action<Transform> When(bool enabled, Action<Transform> option) => enabled ? option : null;

        public static void Variants(Transform parent, string name, bool allowNone, params Action<Transform>[] options)
        {
            var group = Group(parent, name);
            var variant = group.gameObject.AddComponent<LayoutVariantGroup>();
            var so = new SerializedObject(variant);
            so.FindProperty("allowNone").boolValue = allowNone;
            so.ApplyModifiedPropertiesWithoutUndo();
            options = options.Where(o => o != null).ToArray(); // disabled options
            for (int i = 0; i < options.Length; i++)
                options[i](Group(group, $"Option{(char)('A' + i)}"));
        }

        /// <summary>Still an obstacle for the NavMesh, but nobody spawns or walks on its tops.</summary>
        public static void NotWalkable(GameObject go)
        {
            if (go.TryGetComponent(out NavMeshModifier _))
                return;
            var modifier = go.AddComponent<NavMeshModifier>();
            modifier.overrideArea = true;
            modifier.area = 1; // Not Walkable
            modifier.applyToChildren = true;
        }

        /// <summary>No walkable NavMesh below the given height (chasms, lava basins).</summary>
        public static void NoNavMeshBelow(Transform parent, float top, float extent)
        {
            var volume = new GameObject("NavMesh_NoFloor").AddComponent<NavMeshModifierVolume>();
            volume.transform.SetParent(parent, false);
            const float bottom = -20f;
            volume.center = new Vector3(0f, (bottom + top) * 0.5f, 0f);
            volume.size = new Vector3(extent, top - bottom, extent);
            volume.area = 1;
        }

        // ================================================================ Primitives

        public static GameObject Box(Transform parent, string name, Vector3 center, Vector3 size, Material material, float yaw = 0f)
        {
            var go = Visual(parent, name, center, size, material, Quaternion.Euler(0f, yaw, 0f));
            go.AddComponent<BoxCollider>().size = size;
            return go;
        }

        /// <summary>Box without collider (decoration, moving trap parts).</summary>
        public static GameObject Visual(Transform parent, string name, Vector3 center, Vector3 size, Material material, Quaternion rotation)
        {
            var go = new GameObject(name);
            go.transform.SetParent(parent, false);
            go.transform.SetPositionAndRotation(center, rotation);
            go.AddComponent<MeshFilter>().sharedMesh = BoxMesh(size);
            go.AddComponent<MeshRenderer>().sharedMaterial = material;
            return go;
        }

        /// <summary>Sphere without collider.</summary>
        public static GameObject Sphere(Transform parent, string name, Vector3 center, float diameter, Material material)
        {
            var go = GameObject.CreatePrimitive(PrimitiveType.Sphere);
            go.name = name;
            go.transform.SetParent(parent, false);
            go.transform.position = center;
            go.transform.localScale = Vector3.one * diameter;
            go.GetComponent<Renderer>().sharedMaterial = material;
            Object.DestroyImmediate(go.GetComponent<Collider>());
            return go;
        }

        /// <summary>Solid cylinder standing on basePosition.</summary>
        public static GameObject Cylinder(Transform parent, string name, Vector3 basePosition, float diameter, float height, Material material)
        {
            var go = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
            go.name = name;
            go.transform.SetParent(parent, false);
            go.transform.position = basePosition + Vector3.up * (height * 0.5f);
            go.transform.localScale = new Vector3(diameter, height * 0.5f, diameter);
            go.GetComponent<Renderer>().sharedMaterial = material;
            MapTools.UseMeshCollider(go);
            return go;
        }

        /// <summary>Walkable slab whose top goes from `from` to `to` (keep it under ~30°).</summary>
        public static GameObject Ramp(Transform parent, string name, Vector3 from, Vector3 to, float width, Material material, float thickness = 0.8f)
        {
            Vector3 dir = to - from;
            var go = Box(parent, name, Vector3.zero, new Vector3(width, thickness, dir.magnitude + 0.6f), material);
            go.transform.rotation = Quaternion.LookRotation(dir);
            go.transform.position = (from + to) * 0.5f - go.transform.up * (thickness * 0.5f);
            return go;
        }

        public static void PointLight(Transform parent, Vector3 p, Color color, float range, float intensity)
        {
            var light = new GameObject("Light").AddComponent<Light>();
            light.transform.SetParent(parent, false);
            light.transform.position = p;
            light.type = LightType.Point;
            light.color = color;
            light.range = range;
            light.intensity = intensity;
            light.shadows = LightShadows.None;
        }

        // ================================================================ Pack props

        public static GameObject LoadPrefab(string path, string mapLabel)
        {
            var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(path);
            if (prefab == null)
                Debug.LogWarning($"[{mapLabel}] Missing prefab {path}: skipped.");
            return prefab;
        }

        public static GameObject[] LoadPrefabFolder(string path, string mapLabel)
        {
            if (!AssetDatabase.IsValidFolder(path))
            {
                Debug.LogWarning($"[{mapLabel}] Missing folder {path}: skipped.");
                return Array.Empty<GameObject>();
            }
            return AssetDatabase.FindAssets("t:Prefab", new[] { path })
                .Select(guid => AssetDatabase.LoadAssetAtPath<GameObject>(AssetDatabase.GUIDToAssetPath(guid)))
                .Where(p => p != null).OrderBy(p => p.name).ToArray();
        }

        public static GameObject Pick(Random rng, GameObject[] prefabs) => prefabs == null || prefabs.Length == 0 ? null : prefabs[rng.Next(prefabs.Length)];

        /// <summary>Pack prop standing on p, scaled to the given height; optional material override; always solid.</summary>
        public static GameObject Prop(Transform parent, GameObject prefab, Vector3 p, float yaw, float height, Material material = null)
            => PlaceProp(parent, prefab, p, yaw, prefab == null ? 1f : height / Mathf.Max(0.01f, LocalBounds(prefab).size.y), material);

        /// <summary>Like Prop, but scaled so its largest dimension is `size` (elongated rocks stay compact).</summary>
        public static GameObject PropFit(Transform parent, GameObject prefab, Vector3 p, float yaw, float size, Material material = null)
        {
            if (prefab == null)
                return null;
            var extent = LocalBounds(prefab).size;
            return PlaceProp(parent, prefab, p, yaw, size / Mathf.Max(0.01f, Mathf.Max(extent.x, Mathf.Max(extent.y, extent.z))), material);
        }

        private static GameObject PlaceProp(Transform parent, GameObject prefab, Vector3 p, float yaw, float scale, Material material)
        {
            if (prefab == null)
                return null;
            var go = (GameObject)PrefabUtility.InstantiatePrefab(prefab, parent);
            go.transform.rotation = Quaternion.Euler(0f, yaw, 0f);
            var bounds = LocalBounds(prefab);
            go.transform.localScale = prefab.transform.localScale * scale;
            go.transform.position = p - Vector3.up * (bounds.min.y * scale);
            if (material != null)
                foreach (var renderer in go.GetComponentsInChildren<Renderer>(true))
                    renderer.sharedMaterials = Enumerable.Repeat(material, renderer.sharedMaterials.Length).ToArray();
            MapTools.UseMeshCollider(go);
            if (go.GetComponentInChildren<Collider>(true) == null)
                foreach (var filter in go.GetComponentsInChildren<MeshFilter>(true))
                    if (filter.sharedMesh != null)
                        filter.gameObject.AddComponent<MeshCollider>().sharedMesh = filter.sharedMesh;
            return go;
        }

        private static Bounds LocalBounds(GameObject prefab)
        {
            if (propBounds.TryGetValue(prefab, out var cached))
                return cached;
            var go = (GameObject)PrefabUtility.InstantiatePrefab(prefab);
            go.transform.SetPositionAndRotation(Vector3.zero, Quaternion.identity);
            go.transform.localScale = Vector3.one;
            var renderers = go.GetComponentsInChildren<Renderer>();
            var bounds = renderers.Length > 0 ? renderers[0].bounds : new Bounds(Vector3.zero, Vector3.one);
            foreach (var r in renderers)
                bounds.Encapsulate(r.bounds);
            Object.DestroyImmediate(go);
            propBounds[prefab] = bounds;
            return bounds;
        }

        // ================================================================ Terrain

        private const string TerrainFolder = "Assets/_Project/Scenes/Maps/Terrain";

        /// <summary>Square terrain centered on the origin from a world height function; layers painted by `paint` (weights per layer).</summary>
        public static Terrain BuildTerrain(Transform level, string sceneName, float size, float maxHeight, int resolution, Func<float, float, float> height,
            TerrainLayer[] layers, Action<TerrainData, float[,,], int, int, float, float> paint)
        {
            System.IO.Directory.CreateDirectory(TerrainFolder);
            var data = new TerrainData { heightmapResolution = resolution, size = new Vector3(size, maxHeight, size) };
            string dataPath = $"{TerrainFolder}/{sceneName}_TerrainData.asset";
            AssetDatabase.DeleteAsset(dataPath);
            AssetDatabase.CreateAsset(data, dataPath);
            var heights = new float[resolution, resolution];
            for (int zi = 0; zi < resolution; zi++)
                for (int xi = 0; xi < resolution; xi++)
                {
                    float x = -size * 0.5f + xi / (resolution - 1f) * size;
                    float z = -size * 0.5f + zi / (resolution - 1f) * size;
                    heights[zi, xi] = Mathf.Clamp(height(x, z), 0.2f, maxHeight - 0.5f) / maxHeight;
                }
            data.SetHeights(0, 0, heights);
            data.terrainLayers = layers;
            int res = data.alphamapResolution;
            var maps = new float[res, res, layers.Length];
            for (int zi = 0; zi < res; zi++)
                for (int xi = 0; xi < res; xi++)
                {
                    float u = xi / (res - 1f), v = zi / (res - 1f);
                    paint(data, maps, zi, xi, u, v);
                    float sum = 0f;
                    for (int l = 0; l < layers.Length; l++)
                        sum += maps[zi, xi, l];
                    for (int l = 0; l < layers.Length; l++)
                        maps[zi, xi, l] = sum > 0f ? maps[zi, xi, l] / sum : (l == 0 ? 1f : 0f);
                }
            data.SetAlphamaps(0, 0, maps);
            EditorUtility.SetDirty(data);
            AssetDatabase.SaveAssets();

            var go = Terrain.CreateTerrainGameObject(data);
            go.name = "Terrain";
            go.transform.SetParent(level, false);
            go.transform.position = new Vector3(-size * 0.5f, 0f, -size * 0.5f);
            var t = go.GetComponent<Terrain>();
            t.heightmapPixelError = 3f;
            t.basemapDistance = 250f;
            t.Flush();
            return t;
        }

        /// <summary>Terrain layer with a generated noise texture. Create layers before the TerrainData (asset reloads).</summary>
        public static TerrainLayer TerrainLayerAsset(string sceneName, string name, Color a, Color b, float tile, float smoothness = 0f)
        {
            System.IO.Directory.CreateDirectory(TerrainFolder);
            string texturePath = $"{TerrainFolder}/{sceneName}_{name}.asset";
            string layerPath = $"{TerrainFolder}/{sceneName}_{name}.terrainlayer";
            AssetDatabase.DeleteAsset(texturePath);
            AssetDatabase.DeleteAsset(layerPath);
            const int size = 64;
            var texture = new Texture2D(size, size, TextureFormat.RGBA32, true) { wrapMode = TextureWrapMode.Repeat, name = name };
            var rng = new Random(name.GetHashCode());
            for (int y = 0; y < size; y++)
                for (int x = 0; x < size; x++)
                {
                    float n = 0.65f * Mathf.PerlinNoise(x * 0.12f, y * 0.12f) + 0.35f * (float)rng.NextDouble();
                    var color = Color.Lerp(a, b, n);
                    color.a = smoothness;
                    texture.SetPixel(x, y, color);
                }
            texture.Apply();
            AssetDatabase.CreateAsset(texture, texturePath);
            var layer = new TerrainLayer { diffuseTexture = texture, tileSize = new Vector2(tile, tile), smoothness = 0f };
            AssetDatabase.CreateAsset(layer, layerPath);
            return layer;
        }

        public static Vector3 OnTerrain(Terrain terrain, float x, float z)
        {
            var p = new Vector3(x, 0f, z);
            p.y = terrain.SampleHeight(p) + terrain.transform.position.y;
            return p;
        }

        // ================================================================ Meshes (world-scaled UVs, stored in the map's mesh asset)

        /// <summary>Saves a generated mesh into the map's mesh asset.</summary>
        public static Mesh StoreMesh(Mesh mesh) => Store(mesh);

        private static Mesh Store(Mesh mesh)
        {
            mesh.RecalculateBounds();
            AssetDatabase.AddObjectToAsset(mesh, meshContainer);
            return mesh;
        }

        public static Mesh BoxMesh(Vector3 size)
        {
            var key = new Vector3(Mathf.Round(size.x * 100f) / 100f, Mathf.Round(size.y * 100f) / 100f, Mathf.Round(size.z * 100f) / 100f);
            if (boxMeshes.TryGetValue(key, out var cached))
                return cached;
            var h = key * 0.5f;
            var vertices = new List<Vector3>();
            var normals = new List<Vector3>();
            var uvs = new List<Vector2>();
            var triangles = new List<int>();
            void Face(Vector3 normal, Vector3 right, Vector3 up, float width, float height)
            {
                int start = vertices.Count;
                Vector3 c = Vector3.Scale(normal, h);
                Vector3 rx = right * (width * 0.5f), uy = up * (height * 0.5f);
                vertices.AddRange(new[] { c - rx - uy, c + rx - uy, c + rx + uy, c - rx + uy });
                for (int i = 0; i < 4; i++)
                    normals.Add(normal);
                uvs.AddRange(new[] { new Vector2(0f, 0f), new Vector2(width / Tile, 0f), new Vector2(width / Tile, height / Tile), new Vector2(0f, height / Tile) });
                triangles.AddRange(new[] { start, start + 2, start + 1, start, start + 3, start + 2 });
            }
            Face(Vector3.forward, Vector3.left, Vector3.up, key.x, key.y);
            Face(Vector3.back, Vector3.right, Vector3.up, key.x, key.y);
            Face(Vector3.right, Vector3.forward, Vector3.up, key.z, key.y);
            Face(Vector3.left, Vector3.back, Vector3.up, key.z, key.y);
            Face(Vector3.up, Vector3.right, Vector3.forward, key.x, key.z);
            Face(Vector3.down, Vector3.right, Vector3.back, key.x, key.z);
            var mesh = new Mesh { name = $"Box_{key.x}x{key.y}x{key.z}" };
            mesh.SetVertices(vertices);
            mesh.SetNormals(normals);
            mesh.SetUVs(0, uvs);
            mesh.SetTriangles(triangles, 0);
            mesh.RecalculateTangents();
            boxMeshes[key] = Store(mesh);
            return mesh;
        }

        /// <summary>Horizontal quad (facing up) centered on its origin, UVs repeating `tiles` times.</summary>
        public static Mesh QuadMesh(string name, float size, float tiles)
        {
            float h = size * 0.5f;
            var mesh = new Mesh { name = name };
            mesh.SetVertices(new[] { new Vector3(-h, 0f, -h), new Vector3(h, 0f, -h), new Vector3(h, 0f, h), new Vector3(-h, 0f, h) });
            mesh.SetNormals(new[] { Vector3.up, Vector3.up, Vector3.up, Vector3.up });
            mesh.SetUVs(0, new[] { Vector2.zero, new Vector2(tiles, 0f), new Vector2(tiles, tiles), new Vector2(0f, tiles) });
            mesh.SetTriangles(new[] { 0, 2, 1, 0, 3, 2 }, 0);
            return Store(mesh);
        }

        // ================================================================ Materials

        /// <summary>Lit material with a generated texture: bricks (staggered courses) or slabs. Rebuilt texture, kept material.</summary>
        public static Material StoneMaterial(string name, Color color, bool bricks, float courses, float smoothness = 0.3f)
        {
            string texturePath = $"{folder}/T_{prefix}_{name}.asset";
            string materialPath = $"{folder}/M_{prefix}_{name}.mat";
            const int size = 256;
            var texture = new Texture2D(size, size, TextureFormat.RGBA32, true) { name = $"T_{prefix}_{name}", wrapMode = TextureWrapMode.Repeat };
            int rows = bricks ? Mathf.Max(2, Mathf.RoundToInt(8f * courses)) : 2;
            int cols = bricks ? Mathf.Max(1, rows / 2) : 2;
            var seed = new Random(name.GetHashCode());
            float[] tint = new float[rows * cols * 2];
            for (int i = 0; i < tint.Length; i++)
                tint[i] = Range(seed, -0.08f, 0.08f);
            for (int y = 0; y < size; y++)
                for (int x = 0; x < size; x++)
                {
                    float u = x / (float)size, v = y / (float)size;
                    int row = Mathf.FloorToInt(v * rows);
                    float shifted = u * cols + (row % 2 == 1 ? 0.5f : 0f);
                    int col = Mathf.FloorToInt(shifted) % cols;
                    float fx = shifted - Mathf.Floor(shifted), fy = v * rows - row;
                    float edge = Mathf.Min(Mathf.Min(fx, 1f - fx) * size / cols, Mathf.Min(fy, 1f - fy) * size / rows);
                    float mortar = Mathf.SmoothStep(0f, 2.5f, edge);
                    float n = Mathf.PerlinNoise(u * 14f + name.Length, v * 14f) * 0.5f + Mathf.PerlinNoise(u * 48f, v * 48f + 7f) * 0.25f;
                    float k = 0.8f + n * 0.4f + tint[(row * cols + col) % tint.Length];
                    var c = color * Mathf.Lerp(0.45f, k, mortar);
                    c.a = 0.08f + n * 0.1f;
                    texture.SetPixel(x, y, c);
                }
            texture.Apply(true);
            AssetDatabase.DeleteAsset(texturePath);
            AssetDatabase.CreateAsset(texture, texturePath);

            var material = LoadOrCreateMaterial(materialPath, "Universal Render Pipeline/Lit", "Standard");
            material.SetTexture("_BaseMap", texture);
            material.mainTexture = texture;
            material.SetColor("_BaseColor", Color.white);
            material.SetFloat("_Smoothness", smoothness);
            material.SetFloat("_SmoothnessTextureChannel", 0f);
            EditorUtility.SetDirty(material);
            return material;
        }

        /// <summary>Unlit material (HDR tint feeds the bloom); transparent: alpha-blended, no depth write.</summary>
        public static Material UnlitMaterial(string name, Texture2D texture, Color tint, bool transparent, bool particles = false)
        {
            string materialPath = $"{folder}/M_{prefix}_{name}.mat";
            var material = LoadOrCreateMaterial(materialPath, particles ? "Universal Render Pipeline/Particles/Unlit" : "Universal Render Pipeline/Unlit",
                particles ? "Particles/Standard Unlit" : "Unlit/Transparent");
            if (texture != null)
            {
                material.SetTexture("_BaseMap", texture);
                material.mainTexture = texture;
            }
            material.SetColor("_BaseColor", tint);
            if (transparent)
            {
                material.SetFloat("_Surface", 1f);
                material.SetFloat("_Blend", 0f);
                material.SetFloat("_SrcBlend", (float)BlendMode.SrcAlpha);
                material.SetFloat("_DstBlend", (float)BlendMode.OneMinusSrcAlpha);
                material.SetFloat("_ZWrite", 0f);
                material.SetOverrideTag("RenderType", "Transparent");
                material.EnableKeyword("_SURFACE_TYPE_TRANSPARENT");
                material.renderQueue = (int)RenderQueue.Transparent;
            }
            EditorUtility.SetDirty(material);
            return material;
        }

        /// <summary>Tileable noise texture saved in the map folder (rgb = color ramp a→b, alpha = alpha ramp).</summary>
        public static Texture2D NoiseTexture(string name, Color a, Color b, float frequency, float alphaMin, float alphaMax)
        {
            string texturePath = $"{folder}/T_{prefix}_{name}.asset";
            const int size = 256;
            var texture = new Texture2D(size, size, TextureFormat.RGBA32, true) { name = $"T_{prefix}_{name}", wrapMode = TextureWrapMode.Repeat };
            for (int y = 0; y < size; y++)
                for (int x = 0; x < size; x++)
                {
                    float u = x / (float)size, v = y / (float)size;
                    float n = TileNoise(u, v, frequency, 3f) * 0.7f + TileNoise(u, v, frequency * 3f, 11f) * 0.3f;
                    var c = Color.Lerp(a, b, n);
                    c.a = Mathf.Lerp(alphaMin, alphaMax, Mathf.SmoothStep(0.3f, 0.75f, n));
                    texture.SetPixel(x, y, c);
                }
            texture.Apply(true);
            AssetDatabase.DeleteAsset(texturePath);
            AssetDatabase.CreateAsset(texture, texturePath);
            return texture;
        }

        /// <summary>Soft round puff (white, alpha fading to the edge, a little noise) for cloud or smoke particles.</summary>
        public static Texture2D PuffTexture(string name)
        {
            string texturePath = $"{folder}/T_{prefix}_{name}.asset";
            const int size = 128;
            var texture = new Texture2D(size, size, TextureFormat.RGBA32, true) { name = $"T_{prefix}_{name}", wrapMode = TextureWrapMode.Clamp };
            for (int y = 0; y < size; y++)
                for (int x = 0; x < size; x++)
                {
                    float u = x / (size - 1f) * 2f - 1f, v = y / (size - 1f) * 2f - 1f;
                    float r = Mathf.Sqrt(u * u + v * v) + 0.25f * (Mathf.PerlinNoise(x * 0.06f, y * 0.06f) - 0.5f);
                    float a = Mathf.Pow(1f - Mathf.SmoothStep(0.15f, 1f, r), 1.6f);
                    texture.SetPixel(x, y, new Color(1f, 1f, 1f, a));
                }
            texture.Apply(true);
            AssetDatabase.DeleteAsset(texturePath);
            AssetDatabase.CreateAsset(texture, texturePath);
            return texture;
        }

        private static Material LoadOrCreateMaterial(string path, string urpShader, string fallbackShader)
        {
            var material = AssetDatabase.LoadAssetAtPath<Material>(path);
            if (material != null)
                return material;
            bool urp = GraphicsSettings.currentRenderPipeline != null;
            material = new Material(Shader.Find(urp ? urpShader : fallbackShader));
            AssetDatabase.CreateAsset(material, path);
            return material;
        }

        public static float TileNoise(float u, float v, float frequency, float offset)
        {
            float a = Mathf.PerlinNoise(u * frequency + offset, v * frequency + offset);
            float b = Mathf.PerlinNoise((u - 1f) * frequency + offset, v * frequency + offset);
            float c = Mathf.PerlinNoise(u * frequency + offset, (v - 1f) * frequency + offset);
            float d = Mathf.PerlinNoise((u - 1f) * frequency + offset, (v - 1f) * frequency + offset);
            return Mathf.Lerp(Mathf.Lerp(a, b, u), Mathf.Lerp(c, d, u), v);
        }

        // ================================================================ Math

        public static float Range(Random rng, float min, float max) => min + (float)rng.NextDouble() * (max - min);

        public static float Smooth(float a, float b, float x) => Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(a, b, x));

        public static Vector2 Dir(float degrees) => new(Mathf.Cos(degrees * Mathf.Deg2Rad), Mathf.Sin(degrees * Mathf.Deg2Rad));

        public static Vector3 Polar(float radius, float degrees) => new(Mathf.Cos(degrees * Mathf.Deg2Rad) * radius, 0f, Mathf.Sin(degrees * Mathf.Deg2Rad) * radius);

        public static Vector3 Flat(Vector2 p, float y) => new(p.x, y, p.y);

        public static float YawOf(Vector3 direction) => Mathf.Atan2(direction.x, direction.z) * Mathf.Rad2Deg;

        public static float DistanceToSegment(Vector2 p, Vector2 a, Vector2 b)
        {
            Vector2 ab = b - a;
            float t = Mathf.Clamp01(Vector2.Dot(p - a, ab) / Mathf.Max(ab.sqrMagnitude, 1e-4f));
            return Vector2.Distance(p, a + ab * t);
        }

        public static float RectDistance(Vector2 p, Rect r)
        {
            float dx = Mathf.Max(r.xMin - p.x, 0f, p.x - r.xMax);
            float dz = Mathf.Max(r.yMin - p.y, 0f, p.y - r.yMax);
            return Mathf.Sqrt(dx * dx + dz * dz);
        }
    }
}
