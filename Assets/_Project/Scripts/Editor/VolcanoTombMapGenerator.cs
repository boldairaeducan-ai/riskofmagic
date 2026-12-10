using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using RiskOfMagic.Maps;
using RiskOfMagic.Run;
using RiskOfMagic.Run.Secrets;
using Unity.AI.Navigation;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;
using Object = UnityEngine.Object;
using Random = System.Random;

namespace RiskOfMagic.Editor
{
    /// <summary>
    /// Tools → Risk of Magic → Maps → Generate Volcano Tomb Map: Map_VolcanoTomb, a caldera of ash and basalt.
    /// A lava lake rings the island of the ruined temple of the volcano god (trapped halls: fire vents, crushers, spikes,
    /// treasure vaults), reached by a stone bridge, a plank walkway, a north footbridge and basalt stepping columns.
    /// A lava river with two bridges cuts the south-west; two basalt mesas are linked by a high walkway above a second
    /// lake; two caves (north-west, east) hide treasure nooks. One lava level for the whole map (LavaSurface): falling
    /// in sends players back to safe ground with a penalty. Deterministic; overwrites the scene after confirmation.
    /// </summary>
    public static class VolcanoTombMapGenerator
    {
        public const string SceneName = "Map_VolcanoTomb";
        private const string AssetFolder = "Assets/_Project/Scenes/Maps/VolcanoTomb";
        private const string MeshAssetPath = AssetFolder + "/Map_VolcanoTomb_Meshes.asset";
        private const string TerrainFolder = "Assets/_Project/Scenes/Maps/Terrain";

        /// <summary>Tuning (Configs/Maps/VolcanoTombMapSettings.asset, window Tools → Risk of Magic → Maps → Map Generators).</summary>
        private static VolcanoTombMapSettings S => settings != null ? settings : settings = VolcanoTombMapSettings.Load();
        private static VolcanoTombMapSettings settings;

        // Terrain: 240 m square centered on the origin.
        private const float TerrainSize = 240f, TerrainHeight = 50f;
        private const int Resolution = 257;

        // Levels (world y).
        private const float Ground = 10f, LavaY = 5f, BasinFloor = 2.5f;

        // Central lake and the temple island.
        private static readonly Vector2 Island = new(0f, 8f);
        private const float IslandRadius = 24f, LakeRadius = 42f, IslandY = 11f;
        private const float TempleFloor = IslandY + 1.2f; // stylobate top

        // North-east lake between the two mesas.
        private static readonly Vector2 NeLake = new(62f, 56f);
        private const float NeLakeRadius = 17f;
        private static float MesaTop => S.mesaHeight;
        private static readonly Rect MesaA = Rect.MinMaxRect(26f, 64f, 46f, 80f);
        private static readonly Rect MesaB = Rect.MinMaxRect(77f, 28f, 95f, 48f);

        // Lava river from the central lake to the west rim.
        private static readonly Vector2[] River = { new(-26f, -20f), new(-50f, -40f), new(-78f, -46f), new(-118f, -50f) };
        private static float RiverHalfWidth => S.riverWidth * 0.5f;

        // Caves: footprints flattened to Ground, walls on a 2 m grid, flat roof.
        private const float CaveCell = 2f;
        private static float CaveHeight => S.caveHeight;
        private static float TunnelRadius => S.tunnelRadius;

        private sealed class CaveSpec
        {
            public string Name;
            public Rect Area;
            public (Vector2 a, Vector2 b)[] Tunnels;
            public (Vector2 c, float r)[] Chambers;
            public (Vector2 c, float r)[] Pools;
            public (Vector2 p, float yaw)[] Entrances;
        }

        private static readonly CaveSpec CaveNorthWest = new()
        {
            Name = "Cave_NorthWest",
            Area = Rect.MinMaxRect(-98f, 34f, -52f, 84f),
            Tunnels = new[]
            {
                (new Vector2(-72f, 30f), new Vector2(-70f, 44f)), (new Vector2(-70f, 44f), new Vector2(-80f, 52f)),
                (new Vector2(-80f, 52f), new Vector2(-79f, 62f)), (new Vector2(-74f, 68f), new Vector2(-62f, 72f)),
                (new Vector2(-62f, 72f), new Vector2(-50f, 74f)), (new Vector2(-85f, 70f), new Vector2(-89f, 77f)),
                (new Vector2(-80f, 52f), new Vector2(-91f, 48f))
            },
            Chambers = new[] { (new Vector2(-80f, 66f), 7f), (new Vector2(-89f, 79f), 4.5f), (new Vector2(-92f, 48f), 3.2f) },
            Pools = new[] { (new Vector2(-83f, 64f), 2.2f) },
            Entrances = new[] { (new Vector2(-72f, 33f), 180f), (new Vector2(-52f, 74f), 90f) }
        };

        private static readonly CaveSpec CaveEast = new()
        {
            Name = "Cave_East",
            Area = Rect.MinMaxRect(64f, -38f, 98f, -6f),
            Tunnels = new[]
            {
                (new Vector2(62f, -24f), new Vector2(74f, -22f)), (new Vector2(74f, -22f), new Vector2(81f, -28f)),
                (new Vector2(84f, -22f), new Vector2(83f, -12f))
            },
            Chambers = new[] { (new Vector2(85f, -29f), 7f), (new Vector2(83f, -11f), 4f) },
            Pools = new[] { (new Vector2(89f, -32f), 2.6f) },
            Entrances = new[] { (new Vector2(64f, -24f), 270f) }
        };

        private static readonly CaveSpec[] Caves = { CaveNorthWest, CaveEast };

        // Player spawn sites (one picked per stage), facing into the caldera.
        private static readonly (Vector2 p, float yaw)[] SpawnSites =
        {
            (new Vector2(-72f, -78f), 45f), (new Vector2(72f, -74f), 315f), (new Vector2(-88f, 12f), 90f), (new Vector2(-20f, 86f), 180f)
        };

        private static readonly Vector2 SouthRuins = new(35f, -45f);

        [MenuItem("Tools/Risk of Magic/Maps/Generate Volcano Tomb Map")]
        public static void Generate()
        {
            if (!MapTools.PrefabsReady(out _, out _, out _, out _))
            {
                EditorUtility.DisplayDialog("Volcano map", "Run Tools → Risk of Magic → Build Prototype Scene first (prefabs missing).", "OK");
                return;
            }
            if (!EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo())
                return;
            if (File.Exists(MapTools.ScenePathFor(SceneName)) && !EditorUtility.DisplayDialog("Tombe du dieu volcan",
                    $"{SceneName} existe déjà : la régénérer (le level design fait à la main dans cette scène sera perdu) ?", "Régénérer", "Annuler"))
                return;
            GenerateNow();
            EditorSceneManager.OpenScene(MapTools.ScenePathFor(SceneName));
        }

        /// <summary>Generates Map_VolcanoTomb with the current settings (no confirmation); returns the scene path.</summary>
        internal static string GenerateNow()
        {
            Directory.CreateDirectory(TerrainFolder);
            return MapTools.CreateMapScene(Spec());
        }

        /// <summary>Temple entrance (stylobate, south side): every spawn and spot must walk there (Map Generators validation).</summary>
        internal static Vector3 ValidationReference => new Vector3(0f, TempleFloor, -10f) * S.mapScale;

        internal static MapTools.MapSpec Spec()
        {
            settings = null; // reload the asset
            var spec = new MapTools.MapSpec
            {
                SceneName = SceneName,
                Scale = S.mapScale,
                BoundsCenter = new Vector3(0f, 22f, 0f),
                BoundsSize = new Vector3(200f, 44f, 200f),
                BuildLevel = Build,
                Atmosphere = _ => Atmosphere()
            };
            foreach (var (p, yaw) in SpawnSites)
                spec.PlayerSpawnSites.Add(new MapTools.SpawnSite(p.x, p.y, yaw));
            return spec;
        }

        // ================================================================ Build

        private static Materials mat;
        private static Terrain terrain;
        private static readonly Dictionary<Vector3, Mesh> boxMeshes = new();
        private static Object meshContainer;

        private sealed class Materials
        {
            public Material Basalt, Temple, TempleDark, Wood, Metal, Obsidian, Flame, Ember, Lava, Gold, Bone;
        }

        private static void Build(Transform level)
        {
            var rng = new Random(S.seed);
            variantRng = new Random(S.seed + 1);
            PrepareMeshAsset();
            mat = CreateMaterials();
            terrain = BuildTerrain(level);

            Lava(level);
            var walkable = Group(level, "Walkable");
            Temple(level, walkable, rng);
            IslandBridges(level, walkable, rng);
            RiverBridges(level, walkable);
            Mesas(level, walkable, rng);
            foreach (var cave in Caves)
                Cave(level, cave, rng);
            SouthRuinsDressing(level, rng);
            Spires(level, rng);
            Lights(level);
            Embers(level);
            Spots(level);
            Secret(level);
            AssetDatabase.SaveAssets();
        }

        // ================================================================ Height field

        private static float Height(float x, float z)
        {
            var p = new Vector2(x, z);
            float h = Ground + S.groundRelief * (Mathf.PerlinNoise(x * 0.03f + 5f, z * 0.03f + 11f) - 0.5f) * 2f
                             + S.groundDetail * (Mathf.PerlinNoise(x * 0.11f, z * 0.11f + 3f) - 0.5f) * 2f;

            // Caldera rim closing the map.
            float edge = Mathf.Max(Mathf.Abs(x), Mathf.Abs(z));
            h += S.rimHeight * Smooth(88f, 112f, edge) + S.rimRoughness * Smooth(88f, 112f, edge) * Mathf.PerlinNoise(x * 0.08f, z * 0.08f);

            // Flat cave floors and mesa bases.
            foreach (var cave in Caves)
                h = Mathf.Lerp(Ground, h, Smooth(0f, 6f, RectDistance(p, cave.Area)));
            h = Mathf.Lerp(Ground, h, Smooth(0f, 4f, RectDistance(p, MesaA)));
            h = Mathf.Lerp(Ground, h, Smooth(0f, 4f, RectDistance(p, MesaB)));

            // Lava basins (lava level at LavaY, floor hidden below it).
            float r = Vector2.Distance(p, Island);
            h = Basin(h, r, LakeRadius - 3f, LakeRadius);
            h = Mathf.Lerp(IslandY, h, Smooth(IslandRadius, IslandRadius + 2.5f, r));
            h = Basin(h, Vector2.Distance(p, NeLake), NeLakeRadius - 3f, NeLakeRadius);
            h = Basin(h, DistanceToPolyline(p, River), RiverHalfWidth, RiverHalfWidth + 3f);
            foreach (var cave in Caves)
                foreach (var (c, pr) in cave.Pools)
                    h = Basin(h, Vector2.Distance(p, c), pr, pr + 1.2f);
            return Mathf.Clamp(h, 0.5f, TerrainHeight - 1f);
        }

        private static float Basin(float h, float distance, float inner, float outer) => Mathf.Lerp(Mathf.Min(h, BasinFloor), h, Smooth(inner, outer, distance));

        private static Terrain BuildTerrain(Transform level)
        {
            // Layer assets first: creating assets after the TerrainData would reload it from disk (flat).
            var layers = new[]
            {
                Layer("Ash", new Color(0.24f, 0.21f, 0.2f), new Color(0.17f, 0.15f, 0.15f), 6f),
                Layer("Basalt", new Color(0.12f, 0.11f, 0.12f), new Color(0.07f, 0.065f, 0.07f), 8f),
                Layer("Scorch", new Color(0.32f, 0.13f, 0.07f), new Color(0.18f, 0.07f, 0.05f), 5f)
            };
            var data = new TerrainData { heightmapResolution = Resolution, size = new Vector3(TerrainSize, TerrainHeight, TerrainSize) };
            string dataPath = $"{TerrainFolder}/{SceneName}_TerrainData.asset";
            AssetDatabase.DeleteAsset(dataPath);
            AssetDatabase.CreateAsset(data, dataPath);
            var heights = new float[Resolution, Resolution];
            for (int zi = 0; zi < Resolution; zi++)
                for (int xi = 0; xi < Resolution; xi++)
                {
                    float x = -TerrainSize * 0.5f + xi / (Resolution - 1f) * TerrainSize;
                    float z = -TerrainSize * 0.5f + zi / (Resolution - 1f) * TerrainSize;
                    heights[zi, xi] = Height(x, z) / TerrainHeight;
                }
            data.SetHeights(0, 0, heights);
            data.terrainLayers = layers;
            PaintSplat(data);
            EditorUtility.SetDirty(data);
            AssetDatabase.SaveAssets();

            var go = Terrain.CreateTerrainGameObject(data);
            go.name = "Terrain";
            go.transform.SetParent(level, false);
            go.transform.position = new Vector3(-TerrainSize * 0.5f, 0f, -TerrainSize * 0.5f);
            var t = go.GetComponent<Terrain>();
            t.heightmapPixelError = 3f;
            t.basemapDistance = 250f;
            t.Flush();
            return t;
        }

        private static void PaintSplat(TerrainData data)
        {
            int res = data.alphamapResolution;
            var maps = new float[res, res, 3];
            for (int zi = 0; zi < res; zi++)
                for (int xi = 0; xi < res; xi++)
                {
                    float u = xi / (res - 1f), v = zi / (res - 1f);
                    float x = -TerrainSize * 0.5f + u * TerrainSize, z = -TerrainSize * 0.5f + v * TerrainSize;
                    float h = data.GetInterpolatedHeight(u, v);
                    float basalt = Smooth(28f, 40f, data.GetSteepness(u, v));
                    float scorch = (1f - Smooth(LavaY + 2f, LavaY + 5f, h)) * (1f - basalt);
                    scorch = Mathf.Max(scorch, 0.35f * Smooth(0.55f, 0.75f, Mathf.PerlinNoise(x * 0.04f + 31f, z * 0.04f + 7f)) * (1f - basalt));
                    float ash = Mathf.Max(0f, 1f - basalt - scorch);
                    float sum = ash + basalt + scorch;
                    maps[zi, xi, 0] = ash / sum;
                    maps[zi, xi, 1] = basalt / sum;
                    maps[zi, xi, 2] = scorch / sum;
                }
            data.SetAlphamaps(0, 0, maps);
        }

        private static TerrainLayer Layer(string name, Color a, Color b, float tile)
        {
            string texturePath = $"{TerrainFolder}/{SceneName}_{name}.asset";
            string layerPath = $"{TerrainFolder}/{SceneName}_{name}.terrainlayer";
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
                    color.a = 0f; // matte
                    texture.SetPixel(x, y, color);
                }
            texture.Apply();
            AssetDatabase.CreateAsset(texture, texturePath);
            var layer = new TerrainLayer { diffuseTexture = texture, tileSize = new Vector2(tile, tile), smoothness = 0f };
            AssetDatabase.CreateAsset(layer, layerPath);
            return layer;
        }

        // ================================================================ Lava

        /// <summary>One lava plane at LavaY under the whole map (the terrain hides it outside the basins).</summary>
        private static void Lava(Transform level)
        {
            var root = Group(level, "Lava");
            var plane = new GameObject("LavaPlane");
            plane.transform.SetParent(root, false);
            plane.transform.position = new Vector3(0f, LavaY, 0f);
            plane.AddComponent<MeshFilter>().sharedMesh = QuadMesh(TerrainSize, TerrainSize / 10f);
            var renderer = plane.AddComponent<MeshRenderer>();
            renderer.sharedMaterial = mat.Lava;
            renderer.shadowCastingMode = ShadowCastingMode.Off;

            var surface = plane.AddComponent<LavaSurface>();
            var so = new SerializedObject(surface);
            so.FindProperty("halfExtents").vector2Value = new Vector2(TerrainSize * 0.5f, TerrainSize * 0.5f);
            so.ApplyModifiedPropertiesWithoutUndo();

            // Nobody spawns nor walks in the basins (their floor is under the lava).
            var volume = new GameObject("NavMesh_NoLava").AddComponent<NavMeshModifierVolume>();
            volume.transform.SetParent(root, false);
            const float bottom = -10f, top = LavaY + 0.8f;
            volume.center = new Vector3(0f, (bottom + top) * 0.5f, 0f);
            volume.size = new Vector3(TerrainSize + 20f, top - bottom, TerrainSize + 20f);
            volume.area = 1; // Not Walkable
        }

        // ================================================================ Temple of the volcano god

        // Hall walls (interior): x in [-10.4, 10.4], z in [-5.4, 23.4]; outer walls centered on x = ±11, z = -6 and 24.
        private const float WallT = 1.2f;

        private static void Temple(Transform level, Transform walkable, Random rng)
        {
            float f = TempleFloor;
            // Stylobate: a stepped platform whose foundations sink into the lava at its corners.
            Box(walkable, "Stylobate", new Vector3(0f, (1.5f + f) * 0.5f, 6.5f), new Vector3(30f, f - 1.5f, 39f), mat.Temple);
            Ramp(walkable, "Ramp_West", new Vector3(-19.5f, IslandY, -1f), new Vector3(-15f, f, -1f), 5f, mat.Temple);
            Ramp(walkable, "Ramp_East", new Vector3(19.5f, IslandY, -1f), new Vector3(15f, f, -1f), 5f, mat.Temple);
            Ramp(walkable, "Ramp_North", new Vector3(0f, IslandY, 30.5f), new Vector3(0f, f, 26f), 5f, mat.Temple);

            var walls = Group(level, "TempleWalls");
            NotWalkable(walls.gameObject);
            // Outer walls (ruined: uneven heights).
            WallX(walls, -6f, -11.6f, 11.6f, new[] { (-2.5f, 2.5f) }, rng, 4.5f, 8.5f);
            WallX(walls, 24f, -11.6f, 11.6f, Array.Empty<(float, float)>(), rng, 7f, 9f);
            WallZ(walls, -11f, -6.6f, 24.6f, new[] { (-3f, 1f) }, rng, 4f, 8.5f);
            Variants(level, "TempleEastWall", false,
                option =>
                {
                    WallZ(option, 11f, -6.6f, 24.6f, new[] { (-3f, 1f) }, rng, 4f, 8.5f);
                    NotWalkable(option.gameObject);
                },
                When(S.templeEastBreach, option =>
                {
                    // Collapsed: a breach opens the east vault (treasure without the crushers).
                    WallZ(option, 11f, -6.6f, 24.6f, new[] { (-3f, 1f), (5f, 11f) }, rng, 3f, 8f);
                    NotWalkable(option.gameObject);
                    for (int i = 0; i < 5; i++)
                        Prop(option, Pick(rng, S.assets.blockRocks), new Vector3(Range(rng, 12.5f, 14.5f), f, Range(rng, 4f, 12f)), Range(rng, 0f, 360f), Range(rng, 0.8f, 1.6f), mat.Temple);
                }));

            // Inner walls: entrance hall | crusher corridor + side vaults | sanctum.
            foreach (float s in new[] { -1f, 1f })
            {
                WallX(walls, 4f, s > 0 ? 4.6f : -10.4f, s > 0 ? 10.4f : -4.6f, Array.Empty<(float, float)>(), rng, 6f, 7.5f);
                WallX(walls, 14f, s > 0 ? 4.6f : -10.4f, s > 0 ? 10.4f : -4.6f, Array.Empty<(float, float)>(), rng, 6.5f, 8f);
                WallZ(walls, s * 4f, 3.4f, 14.6f, new[] { (8.2f, 10.2f) }, rng, 8f, 8f);
            }
            // Corridor roof (the crushers hang under it) and broken sanctum roof.
            var roofs = Group(level, "TempleRoofs");
            NotWalkable(roofs.gameObject);
            Box(roofs, "CorridorRoof", new Vector3(0f, f + 8.4f, 9f), new Vector3(9.2f, 0.8f, 11.2f), mat.TempleDark);
            Box(roofs, "SanctumRoof_W", new Vector3(-6.5f, f + 9f, 21f), new Vector3(10.2f, 1f, 7.2f), mat.TempleDark);
            Box(roofs, "SanctumRoof_E", new Vector3(7.5f, f + 9f, 22.2f), new Vector3(8.2f, 1f, 4.8f), mat.TempleDark);

            // Columns: entrance hall and sanctum (some broken), fallen drums outside.
            var columns = Group(level, "TempleColumns");
            NotWalkable(columns.gameObject);
            foreach (var p in new[] { new Vector3(-8.4f, 0f, -4.4f), new Vector3(8.4f, 0f, -4.4f), new Vector3(-8.4f, 0f, 2.6f), new Vector3(8.4f, 0f, 2.6f) })
                Prop(columns, Column(), p + Vector3.up * f, 0f, rng.NextDouble() < S.brokenColumnShare ? Range(rng, 2f, 4f) : 7f);
            foreach (var p in new[] { new Vector3(-8.5f, 0f, 16f), new Vector3(8.5f, 0f, 16f) })
                Prop(columns, Column(), p + Vector3.up * f, 0f, 8.5f);
            for (int i = 0; i < S.fallenDrums; i++)
            {
                var p = new Vector3(Range(rng, -14f, 14f), f + 0.5f, rng.NextDouble() < 0.5 ? Range(rng, -12f, -8f) : Range(rng, 25f, 25.5f));
                if (Mathf.Abs(p.x) < 4f)
                    continue;
                Box(columns, "FallenDrum", p, new Vector3(1.2f, 1f, Range(rng, 1.5f, 3f)), mat.Temple, Range(rng, 0f, 180f));
            }

            Sanctum(level, walkable);
            if (S.fireVents)
                FireVents(level);
            if (S.crushers)
                Crushers(level);
            if (S.spikes)
                SpikeTraps(level);
            if (S.goldHoards)
            {
                Treasure(level, new Vector3(-7.5f, f, 9f), rng);
                Treasure(level, new Vector3(7.5f, f, 9f), rng);
                Treasure(level, new Vector3(-9f, f, 22.4f), rng);
                Treasure(level, new Vector3(9f, f, 22.4f), rng);
            }
        }

        private static void Sanctum(Transform level, Transform walkable)
        {
            float f = TempleFloor;
            const float daisHeight = 1.4f;
            Box(walkable, "Dais", new Vector3(0f, f + daisHeight * 0.5f, 21f), new Vector3(10f, daisHeight, 4.8f), mat.TempleDark);
            Ramp(walkable, "DaisRamp", new Vector3(0f, f, 15.4f), new Vector3(0f, f + daisHeight, 18.6f), 4f, mat.TempleDark);

            // The volcano god: obsidian colossus, molten eyes, a lava offering bowl at its feet.
            var statue = Group(level, "Statue");
            NotWalkable(statue.gameObject);
            float b = f + daisHeight;
            Box(statue, "Plinth", new Vector3(0f, b + 0.5f, 22.4f), new Vector3(4f, 1f, 1.8f), mat.TempleDark);
            Box(statue, "Body", new Vector3(0f, b + 4f, 22.4f), new Vector3(3f, 6f, 1.8f), mat.Obsidian);
            Box(statue, "Shoulders", new Vector3(0f, b + 6.6f, 22.4f), new Vector3(5.2f, 1.2f, 2f), mat.Obsidian);
            foreach (float s in new[] { -1f, 1f })
            {
                Visual(statue, "Arm", new Vector3(s * 2.4f, b + 4.6f, 21.8f), new Vector3(1f, 4f, 1f), mat.Obsidian, Quaternion.Euler(-20f, 0f, s * 8f));
                Visual(statue, "Horn", new Vector3(s * 1.2f, b + 9.2f, 22.4f), new Vector3(0.4f, 1.8f, 0.4f), mat.Obsidian, Quaternion.Euler(0f, 0f, -s * 25f));
                var eye = Sphere(statue, "Eye", new Vector3(s * 0.45f, b + 8f, 21.6f), 0.35f, mat.Flame);
                eye.GetComponent<Renderer>().shadowCastingMode = ShadowCastingMode.Off;
            }
            Sphere(statue, "Head", new Vector3(0f, b + 8f, 22.4f), 2.2f, mat.Obsidian);
            Visual(statue, "Bowl", new Vector3(0f, b + 0.35f, 19.6f), new Vector3(3f, 0.7f, 1.4f), mat.Metal, Quaternion.identity);
            var molten = Visual(statue, "BowlLava", new Vector3(0f, b + 0.72f, 19.6f), new Vector3(2.6f, 0.06f, 1.1f), mat.Lava, Quaternion.identity);
            molten.GetComponent<Renderer>().shadowCastingMode = ShadowCastingMode.Off;
            PointLight(statue, new Vector3(0f, b + 2f, 19f), new Color(1f, 0.45f, 0.15f), 12f, 5f * S.lavaGlow);
            PointLight(statue, new Vector3(0f, b + 8f, 20.5f), new Color(1f, 0.3f, 0.1f), 6f, 3f * S.lavaGlow);
            var magicCircle = MapSettingsAssets.One(variantRng, S.assets.magicCircles?.Where(c => c != null).ToArray());
            if (magicCircle != null)
            {
                var circle = (GameObject)PrefabUtility.InstantiatePrefab(magicCircle, statue);
                circle.transform.position = new Vector3(0f, f + 0.05f, 16.8f);
                circle.transform.localScale = Vector3.one * 1.4f;
            }
        }

        /// <summary>Entrance hall: two rows of floor vents spitting fire in turn.</summary>
        private static void FireVents(Transform level)
        {
            var root = Group(level, "Trap_FireVents");
            NotWalkable(root.gameObject);
            float f = TempleFloor;
            var rows = new[] { (-3.2f, 0f), (0.6f, 1.6f) };
            foreach (var (z, offset) in rows)
            {
                var trapGo = new GameObject($"FireVentRow_{z:0.#}");
                trapGo.transform.SetParent(root, false);
                trapGo.transform.position = new Vector3(0f, f, z);
                var warn = new GameObject("Warn");
                warn.transform.SetParent(trapGo.transform, false);
                var active = new GameObject("Fire");
                active.transform.SetParent(trapGo.transform, false);
                for (int i = 0; i < 4; i++)
                {
                    float x = -7.8f + i * 5.2f;
                    Visual(trapGo.transform, "Grate", new Vector3(x, f + 0.03f, z), new Vector3(4.6f, 0.06f, 2.2f), mat.Metal, Quaternion.identity);
                    var glow = Visual(warn.transform, "Embers", new Vector3(x, f + 0.08f, z), new Vector3(4f, 0.02f, 1.6f), mat.Ember, Quaternion.identity);
                    glow.GetComponent<Renderer>().shadowCastingMode = ShadowCastingMode.Off;
                    for (int j = 0; j < 3; j++)
                    {
                        var flame = Sphere(active.transform, "Flame", new Vector3(x - 1.4f + j * 1.4f, f + 1.8f, z), 1f, mat.Flame);
                        flame.transform.localScale = new Vector3(1.1f, 3.6f, 1.1f);
                        flame.GetComponent<Renderer>().shadowCastingMode = ShadowCastingMode.Off;
                    }
                }
                PointLight(active.transform, new Vector3(0f, f + 2.5f, z), new Color(1f, 0.5f, 0.15f), 14f, 6f);
                warn.SetActive(false);
                active.SetActive(false);
                var trap = trapGo.AddComponent<PeriodicTrap>();
                ConfigureTrap(trap, so =>
                {
                    so.FindProperty("period").floatValue = S.fireVentPeriod;
                    so.FindProperty("phaseOffset").floatValue = offset * S.fireVentPeriod / 3.2f;
                    so.FindProperty("warnDuration").floatValue = 0.7f;
                    so.FindProperty("activeDuration").floatValue = 1.1f;
                    so.FindProperty("warnVisual").objectReferenceValue = warn;
                    so.FindProperty("activeVisual").objectReferenceValue = active;
                    so.FindProperty("zoneCenter").vector3Value = new Vector3(0f, 1.6f, 0f);
                    so.FindProperty("zoneSize").vector3Value = new Vector3(20.8f, 3.2f, 2.4f);
                    so.FindProperty("damagePercent").floatValue = S.fireVentDamage;
                    so.FindProperty("flatDamage").floatValue = 4f;
                    so.FindProperty("tickInterval").floatValue = 0.35f;
                    so.FindProperty("damageType").intValue = (int)RiskOfMagic.Combat.DamageType.Fire;
                });
            }
        }

        /// <summary>Corridor to the sanctum: three crushing blocks drop in sequence; the vault doors open under the middle one.</summary>
        private static void Crushers(Transform level)
        {
            var root = Group(level, "Trap_Crushers");
            NotWalkable(root.gameObject);
            float f = TempleFloor;
            var rows = new[] { (6.1f, 0f), (9f, 1.3f), (11.9f, 2.6f) };
            foreach (var (z, offset) in rows)
            {
                var trapGo = new GameObject($"Crusher_{z:0.#}");
                trapGo.transform.SetParent(root, false);
                trapGo.transform.position = new Vector3(0f, f, z);
                var mover = new GameObject("Block");
                mover.transform.SetParent(trapGo.transform, false);
                mover.transform.localPosition = new Vector3(0f, 6f, 0f);
                Visual(mover.transform, "Stone", mover.transform.position, new Vector3(6.6f, 2f, 2.7f), mat.TempleDark, Quaternion.identity);
                Visual(mover.transform, "Teeth", mover.transform.position - Vector3.up * 1.1f, new Vector3(6.2f, 0.2f, 2.3f), mat.Metal, Quaternion.identity);
                Visual(mover.transform, "Piston", mover.transform.position + Vector3.up * 4f, new Vector3(0.7f, 6f, 0.7f), mat.Metal, Quaternion.identity);
                var trap = trapGo.AddComponent<PeriodicTrap>();
                ConfigureTrap(trap, so =>
                {
                    so.FindProperty("period").floatValue = S.crusherPeriod;
                    so.FindProperty("phaseOffset").floatValue = offset * S.crusherPeriod / 3.9f;
                    so.FindProperty("warnDuration").floatValue = 0.9f;
                    so.FindProperty("activeDuration").floatValue = 0.9f;
                    so.FindProperty("mover").objectReferenceValue = mover.transform;
                    so.FindProperty("restLocalPosition").vector3Value = new Vector3(0f, 6f, 0f);
                    so.FindProperty("activeLocalPosition").vector3Value = new Vector3(0f, 1f, 0f);
                    so.FindProperty("strikeTime").floatValue = 0.12f;
                    so.FindProperty("returnTime").floatValue = 1.4f;
                    so.FindProperty("warnShake").floatValue = 0.06f;
                    so.FindProperty("zoneCenter").vector3Value = new Vector3(0f, 1.2f, 0f);
                    so.FindProperty("zoneSize").vector3Value = new Vector3(6.8f, 2.4f, 2.7f);
                    so.FindProperty("damagePercent").floatValue = S.crusherDamage;
                    so.FindProperty("flatDamage").floatValue = 10f;
                    so.FindProperty("tickInterval").floatValue = 0f;
                    so.FindProperty("damageType").intValue = (int)RiskOfMagic.Combat.DamageType.Physical;
                });
            }
            PointLight(root, new Vector3(0f, f + 3f, 9f), new Color(1f, 0.55f, 0.25f), 10f, 2.5f);
        }

        /// <summary>Sanctum corners: spike plates guard the two treasure nooks beside the dais.</summary>
        private static void SpikeTraps(Transform level)
        {
            var root = Group(level, "Trap_Spikes");
            NotWalkable(root.gameObject);
            float f = TempleFloor;
            foreach (float s in new[] { -1f, 1f })
            {
                var trapGo = new GameObject(s < 0 ? "Spikes_West" : "Spikes_East");
                trapGo.transform.SetParent(root, false);
                trapGo.transform.position = new Vector3(s * 7.7f, f, 19.3f);
                Visual(trapGo.transform, "Plate", trapGo.transform.position + Vector3.up * 0.02f, new Vector3(5f, 0.04f, 2.8f), mat.Metal, Quaternion.identity);
                var mover = new GameObject("Spikes");
                mover.transform.SetParent(trapGo.transform, false);
                for (int i = 0; i < 5; i++)
                    for (int j = 0; j < 3; j++)
                    {
                        var spike = Sphere(mover.transform, "Spike", Vector3.zero, 1f, mat.Metal);
                        spike.transform.localPosition = new Vector3(-2f + i, 0.5f, -0.9f + j * 0.9f);
                        spike.transform.localScale = new Vector3(0.18f, 1.1f, 0.18f);
                    }
                mover.transform.localPosition = new Vector3(0f, -1.2f, 0f);
                var trap = trapGo.AddComponent<PeriodicTrap>();
                ConfigureTrap(trap, so =>
                {
                    so.FindProperty("period").floatValue = S.spikePeriod;
                    so.FindProperty("phaseOffset").floatValue = s < 0 ? 0f : S.spikePeriod * 0.5f;
                    so.FindProperty("warnDuration").floatValue = 0.55f;
                    so.FindProperty("activeDuration").floatValue = 0.8f;
                    so.FindProperty("mover").objectReferenceValue = mover.transform;
                    so.FindProperty("restLocalPosition").vector3Value = new Vector3(0f, -1.2f, 0f);
                    so.FindProperty("activeLocalPosition").vector3Value = Vector3.zero;
                    so.FindProperty("strikeTime").floatValue = 0.08f;
                    so.FindProperty("returnTime").floatValue = 0.5f;
                    so.FindProperty("warnShake").floatValue = 0f;
                    so.FindProperty("zoneCenter").vector3Value = new Vector3(0f, 0.8f, 0f);
                    so.FindProperty("zoneSize").vector3Value = new Vector3(5f, 1.6f, 2.8f);
                    so.FindProperty("damagePercent").floatValue = S.spikeDamage;
                    so.FindProperty("flatDamage").floatValue = 8f;
                    so.FindProperty("tickInterval").floatValue = 0f;
                    so.FindProperty("damageType").intValue = (int)RiskOfMagic.Combat.DamageType.Physical;
                    so.FindProperty("playerLaunch").floatValue = S.spikeLaunch;
                });
            }
        }

        private static void ConfigureTrap(PeriodicTrap trap, Action<SerializedObject> configure)
        {
            var so = new SerializedObject(trap);
            configure(so);
            so.ApplyModifiedPropertiesWithoutUndo();
        }

        /// <summary>Wall along x at z (from x0 to x1, minus the gaps), cut in ~3 m chunks of random heights.</summary>
        private static void WallX(Transform parent, float z, float x0, float x1, (float a, float b)[] gaps, Random rng, float hMin, float hMax)
        {
            foreach (var (a, b) in Subtract(x0, x1, gaps))
                foreach (var (c0, c1) in Chunks(a, b, 3f))
                {
                    float h = Range(rng, hMin, hMax);
                    Box(parent, "Wall", new Vector3((c0 + c1) * 0.5f, TempleFloor + h * 0.5f, z), new Vector3(c1 - c0, h, WallT), mat.Temple);
                }
        }

        private static void WallZ(Transform parent, float x, float z0, float z1, (float a, float b)[] gaps, Random rng, float hMin, float hMax)
        {
            foreach (var (a, b) in Subtract(z0, z1, gaps))
                foreach (var (c0, c1) in Chunks(a, b, 3f))
                {
                    float h = Range(rng, hMin, hMax);
                    Box(parent, "Wall", new Vector3(x, TempleFloor + h * 0.5f, (c0 + c1) * 0.5f), new Vector3(WallT, h, c1 - c0), mat.Temple);
                }
        }

        private static List<(float a, float b)> Subtract(float from, float to, (float a, float b)[] gaps)
        {
            var result = new List<(float, float)>();
            float start = from;
            foreach (var (a, b) in gaps.OrderBy(g => g.a))
            {
                if (a > start)
                    result.Add((start, Mathf.Min(a, to)));
                start = Mathf.Max(start, b);
            }
            if (start < to)
                result.Add((start, to));
            return result;
        }

        private static IEnumerable<(float, float)> Chunks(float a, float b, float size)
        {
            int n = Mathf.Max(1, Mathf.RoundToInt((b - a) / size));
            for (int i = 0; i < n; i++)
                yield return (a + (b - a) * i / n, a + (b - a) * (i + 1) / n);
        }

        // ================================================================ Bridges

        private static void IslandBridges(Transform level, Transform walkable, Random rng)
        {
            // South: the stone bridge of ashes (always there), rising straight onto the stylobate.
            var southStart = OnTerrain(0f, -39f);
            var southEnd = new Vector3(0f, TempleFloor, -13f);
            StoneBridge(level, walkable, "Bridge_South", southStart, southEnd, 6f);

            // East: basalt stepping columns (jumps), always there.
            var columns = Group(walkable, "SteppingColumns_East");
            for (int i = 0; i < 5; i++)
            {
                float x = 25.8f + i * 3.4f;
                float top = IslandY + (i % 2 == 0 ? 0.2f : 0.6f);
                var column = Cylinder(columns, "Column", new Vector3(x, BasinFloor - 1f, Island.y + Range(rng, -0.6f, 0.6f)), 2.3f, top - BasinFloor + 1f, mat.Basalt);
                column.isStatic = true;
            }

            // West: plank walkway, intact or broken.
            var westStart = OnTerrain(-46f, Island.y);
            var westEnd = new Vector3(-22f, IslandY, Island.y);
            Variants(walkable, "Bridge_West", false,
                option => PlankBridge(option, level, westStart, westEnd, 0f, 1f),
                When(S.westBridgeBroken, option =>
                {
                    PlankBridge(option, level, westStart, westEnd, 0f, 0.44f);
                    PlankBridge(option, level, westStart, westEnd, 0.55f, 1f);
                }));

            // North: long footbridge (only on some stages).
            var northStart = OnTerrain(0f, 53f);
            var northEnd = new Vector3(0f, IslandY, 31.5f);
            if (S.northBridge)
                Variants(walkable, "Bridge_North", true, option => PlankBridge(option, level, northStart, northEnd, 0f, 1f));
        }

        private static void RiverBridges(Transform level, Transform walkable)
        {
            // Stone bridge on the middle stretch (always), plank bridge upstream (some stages).
            var (stoneA, stoneB) = AcrossRiver(1, 0.5f, RiverHalfWidth + 5f);
            StoneBridge(level, walkable, "Bridge_River", stoneA, stoneB, 5f);
            var (plankA, plankB) = AcrossRiver(0, 0.55f, RiverHalfWidth + 4.5f);
            if (S.riverPlankBridge)
                Variants(walkable, "Bridge_RiverPlanks", true, option => PlankBridge(option, level, plankA, plankB, 0f, 1f));
        }

        /// <summary>Bank points across the river at a fraction of one of its segments.</summary>
        private static (Vector3 a, Vector3 b) AcrossRiver(int segment, float t, float halfSpan)
        {
            Vector2 a = River[segment], b = River[segment + 1];
            Vector2 c = Vector2.Lerp(a, b, t);
            Vector2 n = Perpendicular((b - a).normalized);
            return (OnTerrain(c.x + n.x * halfSpan, c.y + n.y * halfSpan), OnTerrain(c.x - n.x * halfSpan, c.y - n.y * halfSpan));
        }

        private static void StoneBridge(Transform level, Transform walkable, string name, Vector3 from, Vector3 to, float width)
        {
            var deck = Ramp(walkable, name, from, to, width, mat.Temple);
            var deco = Group(level, name + "_Deco");
            NotWalkable(deco.gameObject);
            Vector3 dir = to - from;
            var flat = new Vector3(dir.x, 0f, dir.z);
            var side = Vector3.Cross(Vector3.up, flat.normalized);
            float yaw = Quaternion.LookRotation(flat).eulerAngles.y;
            // Parapets (keep players on the deck) and piers plunging into the lava.
            foreach (float s in new[] { -1f, 1f })
            {
                var parapet = Box(deco, "Parapet", (from + to) * 0.5f + side * (s * (width * 0.5f + 0.25f)) + Vector3.up * 0.45f,
                    new Vector3(0.5f, 0.9f, dir.magnitude), mat.TempleDark);
                parapet.transform.rotation = deck.transform.rotation;
            }
            int piers = Mathf.Max(1, Mathf.FloorToInt(flat.magnitude / 9f));
            for (int i = 1; i <= piers; i++)
            {
                var p = Vector3.Lerp(from, to, i / (piers + 1f));
                float top = p.y - 0.8f;
                Box(deco, "Pier", new Vector3(p.x, (top + BasinFloor - 1f) * 0.5f, p.z), new Vector3(width - 0.6f, top - BasinFloor + 1f, 2.2f), mat.TempleDark, yaw);
            }
        }

        /// <summary>Plank walkway from `from` to `to`, only the [t0, t1] part (broken variants), with posts and ropes (no collider).</summary>
        private static void PlankBridge(Transform walkable, Transform level, Vector3 from, Vector3 to, float t0, float t1)
        {
            var a = Vector3.Lerp(from, to, t0);
            var b = Vector3.Lerp(from, to, t1);
            Ramp(walkable, "Planks", a, b, 3f, mat.Wood);
            var deco = Group(walkable, "Rails");
            NotWalkable(deco.gameObject);
            Vector3 dir = b - a;
            var side = Vector3.Cross(Vector3.up, new Vector3(dir.x, 0f, dir.z).normalized);
            int posts = Mathf.Max(2, Mathf.RoundToInt(dir.magnitude / 3.5f));
            for (int i = 0; i <= posts; i++)
            {
                var p = Vector3.Lerp(a, b, i / (float)posts);
                foreach (float s in new[] { -1f, 1f })
                    Visual(deco, "Post", p + side * (s * 1.55f) + Vector3.up * 0.55f, new Vector3(0.18f, 1.3f, 0.18f), mat.Wood, Quaternion.identity);
                // Support pile down into the lava every other post.
                if (i % 2 == 1)
                    Visual(deco, "Pile", new Vector3(p.x, (p.y + BasinFloor) * 0.5f, p.z), new Vector3(0.35f, p.y - BasinFloor, 0.35f), mat.Wood, Quaternion.identity);
            }
            foreach (float s in new[] { -1f, 1f })
                Visual(deco, "Rope", (a + b) * 0.5f + side * (s * 1.55f) + Vector3.up * 1.1f, new Vector3(0.06f, 0.06f, dir.magnitude), mat.Wood, Quaternion.LookRotation(dir));
        }

        // ================================================================ Mesas and the high walkway

        private static void Mesas(Transform level, Transform walkable, Random rng)
        {
            Mesa(walkable, level, "Mesa_A", MesaA, rng);
            Mesa(walkable, level, "Mesa_B", MesaB, rng);

            // Ramps hugging the ground (basalt slabs on piers).
            var aFoot = OnTerrain(-2f, 72f);
            MesaRamp(walkable, level, "MesaRamp_A", aFoot, new Vector3(MesaA.xMin + 0.5f, MesaTop, 72f));
            var bFoot = OnTerrain(86f, -2f);
            MesaRamp(walkable, level, "MesaRamp_B", bFoot, new Vector3(86f, MesaTop, MesaB.yMin + 0.5f));

            // Basalt pillar in the middle of the lake, walkway A → pillar → B (one half sometimes broken).
            var pillar = new Vector3(NeLake.x, MesaTop, NeLake.y);
            Box(walkable, "LakePillar", new Vector3(pillar.x, (MesaTop + BasinFloor - 1f) * 0.5f, pillar.z), new Vector3(6f, MesaTop - BasinFloor + 1f, 6f), mat.Basalt, 12f);
            var a = new Vector3(44f, MesaTop, 67f);
            var b = new Vector3(79f, MesaTop, 45f);
            HighWalkway(walkable, level, "Walkway_PillarB", pillar, b, 0f, 1f);
            Variants(walkable, "Walkway_APillar", false,
                option => HighWalkway(option, level, "Walkway", a, pillar, 0f, 1f),
                When(S.highWalkwayBroken, option =>
                {
                    HighWalkway(option, level, "WalkwayA", a, pillar, 0f, 0.42f);
                    HighWalkway(option, level, "WalkwayB", a, pillar, 0.55f, 1f);
                }));

            // Low route: stepping stones along the south shore of the lake.
            var stones = Group(walkable, "LakeStones");
            for (int i = 0; i < 6; i++)
            {
                float angle = 200f + i * 14f;
                var p = NeLake + Dir(angle) * (NeLakeRadius - 4.5f);
                Cylinder(stones, "Stone", new Vector3(p.x, BasinFloor - 1f, p.y), Range(rng, 2f, 2.6f), Ground + Range(rng, -0.4f, 0.3f) - BasinFloor + 1f, mat.Basalt);
            }

            // Lava seeping from the mesas' cracks into the lake.
            var seeps = Group(level, "LavaSeeps");
            NotWalkable(seeps.gameObject);
            foreach (var (p, yaw) in new[] { (new Vector3(MesaA.xMax + 0.15f, 0f, 70f), 90f), (new Vector3(80f, 0f, MesaB.yMax + 0.15f), 0f) })
            {
                var seep = Visual(seeps, "Seep", new Vector3(p.x, (MesaTop - 3f + LavaY) * 0.5f, p.z), new Vector3(1.6f, MesaTop - 3f - LavaY, 0.2f), mat.Lava, Quaternion.Euler(0f, yaw, 0f));
                seep.GetComponent<Renderer>().shadowCastingMode = ShadowCastingMode.Off;
                PointLight(seeps, new Vector3(p.x, Ground + 2f, p.z) + Quaternion.Euler(0f, yaw, 0f) * Vector3.forward * 2f, new Color(1f, 0.45f, 0.1f), 12f, 3f * S.lavaGlow);
            }
        }

        private static void Mesa(Transform walkable, Transform level, string name, Rect area, Random rng)
        {
            Box(walkable, name, new Vector3(area.center.x, (MesaTop + Ground - 3f) * 0.5f, area.center.y), new Vector3(area.width, MesaTop - Ground + 3f, area.height), mat.Basalt);
            // Broken basalt columns along the cliff faces, sharp rocks at the foot, a ruined watch post on top.
            var deco = Group(level, name + "_Deco");
            NotWalkable(deco.gameObject);
            float perimeter = 2f * (area.width + area.height);
            for (float d = 0f; d < perimeter; d += 4.5f)
            {
                var (p, outward) = OnRectPerimeter(area, d);
                var foot = p + outward * Range(rng, 0.6f, 1.6f);
                if (NearRamp(foot, 5f))
                    continue;
                float h = Range(rng, MesaTop - Ground - 5f, MesaTop - Ground - 0.6f); // never above the top (walkway, ramp landings)
                Box(deco, "BasaltColumn", new Vector3(foot.x, Ground - 1f + h * 0.5f, foot.y), new Vector3(Range(rng, 1.6f, 2.6f), h + 2f, Range(rng, 1.6f, 2.6f)), mat.Basalt, Range(rng, 0f, 90f));
            }
            for (int i = 0; i < S.mesaRocks; i++)
            {
                var p = new Vector3(Range(rng, area.xMin + 3f, area.xMax - 3f), MesaTop, Range(rng, area.yMin + 3f, area.yMax - 3f));
                if (NearSpotOrWalkway(new Vector2(p.x, p.z), 5f))
                    continue;
                Prop(deco, Pick(rng, S.assets.sharpRocks), p, Range(rng, 0f, 360f), Range(rng, 1.5f, 3f), mat.Basalt);
            }
            Brazier(deco, new Vector3(area.center.x, MesaTop, area.yMax - 2f), 16f);
        }

        private static void MesaRamp(Transform walkable, Transform level, string name, Vector3 foot, Vector3 top)
        {
            Ramp(walkable, name, foot, top, 5f, mat.Basalt);
            var piers = Group(level, name + "_Piers");
            NotWalkable(piers.gameObject);
            for (float t = 0.2f; t < 0.95f; t += 0.18f)
            {
                var p = Vector3.Lerp(foot, top, t);
                float ground = OnTerrain(p.x, p.z).y - 1f;
                float h = p.y - 0.8f - ground;
                if (h > 0.5f)
                    Box(piers, "Pier", new Vector3(p.x, ground + h * 0.5f, p.z), new Vector3(4.4f, h, 2f), mat.Basalt, Quaternion.LookRotation(new Vector3(top.x - foot.x, 0f, top.z - foot.z)).eulerAngles.y);
            }
        }

        private static void HighWalkway(Transform walkable, Transform level, string name, Vector3 from, Vector3 to, float t0, float t1)
        {
            var a = Vector3.Lerp(from, to, t0);
            var b = Vector3.Lerp(from, to, t1);
            Vector3 dir = b - a;
            var deck = Box(walkable, name, (a + b) * 0.5f - Vector3.up * 0.4f, new Vector3(3f, 0.8f, dir.magnitude), mat.Wood);
            deck.transform.rotation = Quaternion.LookRotation(new Vector3(dir.x, 0f, dir.z));
            var rails = Group(walkable, name + "_Rails");
            NotWalkable(rails.gameObject);
            var side = Vector3.Cross(Vector3.up, new Vector3(dir.x, 0f, dir.z).normalized);
            int posts = Mathf.Max(2, Mathf.RoundToInt(dir.magnitude / 3f));
            for (int i = 0; i <= posts; i++)
            {
                var p = Vector3.Lerp(a, b, i / (float)posts);
                foreach (float s in new[] { -1f, 1f })
                    Visual(rails, "Post", p + side * (s * 1.4f) + Vector3.up * 0.55f, new Vector3(0.16f, 1.1f, 0.16f), mat.Wood, Quaternion.identity);
            }
            foreach (float s in new[] { -1f, 1f })
                Visual(rails, "Rope", (a + b) * 0.5f + side * (s * 1.4f) + Vector3.up * 1f, new Vector3(0.06f, 0.06f, dir.magnitude), mat.Wood, Quaternion.LookRotation(dir));
        }

        // ================================================================ Caves

        private static bool CaveOpen(CaveSpec cave, Vector2 p)
        {
            foreach (var (a, b) in cave.Tunnels)
                if (DistanceToSegment(p, a, b) <= TunnelRadius)
                    return true;
            foreach (var (c, r) in cave.Chambers)
                if (Vector2.Distance(p, c) <= r)
                    return true;
            return false;
        }

        private static void Cave(Transform level, CaveSpec cave, Random rng)
        {
            var root = Group(level, cave.Name);
            NotWalkable(root.gameObject);
            int nx = Mathf.RoundToInt(cave.Area.width / CaveCell), nz = Mathf.RoundToInt(cave.Area.height / CaveCell);
            var open = new bool[nx, nz];
            Vector2 Cell(int i, int j) => cave.Area.min + new Vector2((i + 0.5f) * CaveCell, (j + 0.5f) * CaveCell);
            for (int i = 0; i < nx; i++)
                for (int j = 0; j < nz; j++)
                    open[i, j] = CaveOpen(cave, Cell(i, j));

            bool Wall(int i, int j)
            {
                if (open[i, j])
                    return false;
                if (i == 0 || j == 0 || i == nx - 1 || j == nz - 1)
                    return true;
                for (int di = -1; di <= 1; di++)
                    for (int dj = -1; dj <= 1; dj++)
                        if (open[i + di, j + dj])
                            return true;
                return false;
            }

            // Walls: runs of wall cells merged along x, floor to roof.
            var walls = Group(root, "Walls");
            float wallBottom = Ground - 1f, wallTop = Ground + CaveHeight + 0.5f;
            for (int j = 0; j < nz; j++)
            {
                int i = 0;
                while (i < nx)
                {
                    if (!Wall(i, j))
                    {
                        i++;
                        continue;
                    }
                    int start = i;
                    while (i < nx && Wall(i, j))
                        i++;
                    var c0 = Cell(start, j);
                    var c1 = Cell(i - 1, j);
                    Box(walls, "Rock", new Vector3((c0.x + c1.x) * 0.5f, (wallBottom + wallTop) * 0.5f, c0.y),
                        new Vector3((i - start) * CaveCell, wallTop - wallBottom, CaveCell), mat.Basalt);
                }
            }
            Box(root, "Roof", new Vector3(cave.Area.center.x, Ground + CaveHeight + 0.8f, cave.Area.center.y), new Vector3(cave.Area.width + 1f, 1.6f, cave.Area.height + 1f), mat.Basalt);

            // Outside: big sharp rocks along the faces (hide the box), boulders on the roof; inside: stalagmites on chamber rims.
            var dressing = Group(root, "Dressing");
            float perimeter = 2f * (cave.Area.width + cave.Area.height);
            for (float d = 0f; d < perimeter; d += 6f)
            {
                var (p, outward) = OnRectPerimeter(cave.Area, d);
                if (cave.Entrances.Any(e => Vector2.Distance(e.p, p) < 7f) || Mathf.Max(Mathf.Abs(p.x), Mathf.Abs(p.y)) > 96f || NearRamp(p, 6f))
                    continue;
                var foot = p + outward * Range(rng, 0.5f, 1.5f);
                Prop(dressing, Pick(rng, S.assets.sharpRocks), new Vector3(foot.x, OnTerrain(foot.x, foot.y).y - 0.6f, foot.y), Range(rng, 0f, 360f), Range(rng, 6.5f, 10f), mat.Basalt);
            }
            for (int i = 0; i < S.caveRoofBoulders; i++)
            {
                var p = new Vector3(Range(rng, cave.Area.xMin + 3f, cave.Area.xMax - 3f), Ground + CaveHeight + 1.6f, Range(rng, cave.Area.yMin + 3f, cave.Area.yMax - 3f));
                Prop(dressing, Pick(rng, S.assets.blockRocks), p, Range(rng, 0f, 360f), Range(rng, 3f, 7f), mat.Basalt);
            }
            foreach (var (c, r) in cave.Chambers)
            {
                int count = Mathf.RoundToInt(r * 1.2f);
                for (int i = 0; i < count; i++)
                {
                    var p = c + Dir(Range(rng, 0f, 360f)) * (r - 0.5f);
                    if (cave.Tunnels.Any(t => DistanceToSegment(p, t.a, t.b) < TunnelRadius + 0.5f) || cave.Pools.Any(pool => Vector2.Distance(p, pool.c) < pool.r + 1.5f))
                        continue;
                    Prop(dressing, Pick(rng, S.assets.sharpRocks), new Vector3(p.x, Ground - 0.2f, p.y), Range(rng, 0f, 360f), Range(rng, 1f, 2.4f), mat.Basalt);
                }
            }
            foreach (var (p, yaw) in cave.Entrances)
            {
                var side = Quaternion.Euler(0f, yaw, 0f) * Vector3.right;
                foreach (float s in new[] { -1f, 1f })
                {
                    var q = new Vector3(p.x, 0f, p.y) + side * (s * (TunnelRadius + 0.8f)) + Quaternion.Euler(0f, yaw, 0f) * Vector3.forward * 1.5f;
                    Brazier(dressing, OnTerrain(q.x, q.z), 12f);
                }
            }

            // Light: lava pools, chambers, tunnels.
            foreach (var (c, _) in cave.Pools)
                PointLight(root, new Vector3(c.x, Ground + 1.5f, c.y), new Color(1f, 0.42f, 0.1f), 14f, 6f * S.lavaGlow);
            foreach (var (c, r) in cave.Chambers)
                PointLight(root, new Vector3(c.x, Ground + CaveHeight - 1.2f, c.y), new Color(1f, 0.6f, 0.35f), r + 6f, 2f);
            foreach (var (a, b) in cave.Tunnels)
            {
                var m = (a + b) * 0.5f;
                PointLight(root, new Vector3(m.x, Ground + 3f, m.y), new Color(1f, 0.5f, 0.25f), 9f, 1.4f);
            }
        }

        // ================================================================ Dressing

        private static void SouthRuinsDressing(Transform level, Random rng)
        {
            var root = Group(level, "SouthRuins");
            NotWalkable(root.gameObject);
            for (int i = 0; i < S.southObelisks; i++)
            {
                var p = SouthRuins + Dir(i * 360f / S.southObelisks + 10f) * 10f;
                var foot = OnTerrain(p.x, p.y);
                bool broken = rng.NextDouble() < S.brokenObeliskShare;
                float h = broken ? Range(rng, 1.5f, 3.5f) : Range(rng, 5f, 7f);
                Box(root, "Obelisk", foot + Vector3.up * (h * 0.5f - 0.3f), new Vector3(1.4f, h, 1.4f), mat.Temple, Range(rng, 0f, 90f));
            }
            if (S.southRuinsCover)
                Variants(level, "SouthRuinsCover", true,
                    option =>
                    {
                        for (int i = 0; i < 4; i++)
                        {
                            var p = SouthRuins + Dir(Range(rng, 0f, 360f)) * Range(rng, 4f, 7f);
                            Box(option, "FallenBlock", OnTerrain(p.x, p.y) + Vector3.up * 0.7f, new Vector3(Range(rng, 2f, 3.5f), 1.6f, Range(rng, 1.5f, 2.5f)), mat.Temple, Range(rng, 0f, 180f));
                        }
                    });
            Brazier(root, OnTerrain(SouthRuins.x + 3f, SouthRuins.y - 3f), 14f);
        }

        private static void Spires(Transform level, Random rng)
        {
            var root = Group(level, "Spires");
            NotWalkable(root.gameObject);
            int placed = 0;
            for (int attempt = 0; attempt < 400 + S.spires * 8 && placed < S.spires; attempt++)
            {
                var p = new Vector2(Range(rng, -92f, 92f), Range(rng, -92f, 92f));
                if (!Clear(p, 7f))
                    continue;
                Prop(root, Pick(rng, S.assets.sharpRocks), OnTerrain(p.x, p.y) - Vector3.up * 0.5f, Range(rng, 0f, 360f), Range(rng, S.spireMinHeight, Mathf.Max(S.spireMinHeight, S.spireMaxHeight)), mat.Basalt);
                placed++;
            }
        }

        // Mesa ramps (ground foot → landing) and the high walkway anchors, kept clear of dressing.
        private static readonly (Vector2 a, Vector2 b)[] MesaRamps = { (new Vector2(-2f, 72f), new Vector2(26f, 72f)), (new Vector2(86f, -2f), new Vector2(86f, 28f)) };
        private static readonly Vector2[] WalkwayAnchors = { new(44f, 67f), new(79f, 45f) };

        private static bool NearRamp(Vector2 p, float margin) => MesaRamps.Any(r => DistanceToSegment(p, r.a, r.b) < margin);

        private static bool NearSpotOrWalkway(Vector2 p, float margin)
            => WalkwayAnchors.Any(a => Vector2.Distance(a, p) < margin)
               || SpotList().Any(s => Vector2.Distance(new Vector2(s.p.x, s.p.z), p) < margin);

        /// <summary>Free ground (not lava, cave, mesa, island, bridges, spawn sites or gameplay spots).</summary>
        private static bool Clear(Vector2 p, float margin)
        {
            if (Vector2.Distance(p, Island) < LakeRadius + margin || Vector2.Distance(p, NeLake) < NeLakeRadius + margin
                || DistanceToPolyline(p, River) < RiverHalfWidth + 3f + margin || Vector2.Distance(p, SouthRuins) < 14f)
                return false;
            foreach (var cave in Caves)
                if (RectDistance(p, cave.Area) < margin)
                    return false;
            if (RectDistance(p, MesaA) < margin + 2f || RectDistance(p, MesaB) < margin + 2f)
                return false;
            if (DistanceToSegment(p, new Vector2(-2f, 72f), new Vector2(26f, 72f)) < margin || DistanceToSegment(p, new Vector2(86f, -2f), new Vector2(86f, 28f)) < margin)
                return false;
            foreach (var (s, _) in SpawnSites)
                if (Vector2.Distance(p, s) < 12f)
                    return false;
            foreach (var (_, q) in SpotList())
                if (Vector2.Distance(p, new Vector2(q.x, q.z)) < 6f)
                    return false;
            return true;
        }

        private static void Treasure(Transform level, Vector3 spot, Random rng)
        {
            var root = Group(level, "TreasureHoard");
            NotWalkable(root.gameObject);
            for (int i = 0; i < 4; i++)
            {
                var p = spot + Quaternion.Euler(0f, Range(rng, 0f, 360f), 0f) * Vector3.forward * Range(rng, 1.6f, 2.4f);
                var pile = Sphere(root, "Gold", p, 1f, mat.Gold);
                pile.transform.localScale = new Vector3(Range(rng, 0.7f, 1.2f), Range(rng, 0.25f, 0.45f), Range(rng, 0.7f, 1.2f));
            }
            var skull = Sphere(root, "Skull", spot + Quaternion.Euler(0f, Range(rng, 0f, 360f), 0f) * Vector3.forward * 2.2f + Vector3.up * 0.2f, 0.4f, mat.Bone);
        }

        private static void Lights(Transform level)
        {
            var root = Group(level, "LavaGlow");
            for (float a = 0f; a < 360f; a += 30f)
                PointLight(root, new Vector3(Island.x, LavaY + 2.5f, Island.y) + Polar(LakeRadius - 6f, a), new Color(1f, 0.4f, 0.1f), 22f, 4f * S.lavaGlow);
            for (float a = 0f; a < 360f; a += 60f)
                PointLight(root, new Vector3(NeLake.x, LavaY + 2.5f, NeLake.y) + Polar(NeLakeRadius - 5f, a), new Color(1f, 0.4f, 0.1f), 18f, 3.5f * S.lavaGlow);
            for (int s = 0; s < River.Length - 1; s++)
                for (float t = 0.25f; t < 1f; t += 0.5f)
                {
                    var p = Vector2.Lerp(River[s], River[s + 1], t);
                    PointLight(root, new Vector3(p.x, LavaY + 2.5f, p.y), new Color(1f, 0.4f, 0.1f), 18f, 3.5f * S.lavaGlow);
                }
            var braziers = Group(level, "Braziers");
            NotWalkable(braziers.gameObject);
            foreach (var p in new[] { new Vector3(-4f, TempleFloor, -11f), new Vector3(4f, TempleFloor, -11f), new Vector3(-13f, TempleFloor, 24.5f), new Vector3(13f, TempleFloor, 24.5f) })
                Brazier(braziers, p, 16f);
            foreach (var (site, _) in SpawnSites)
                Brazier(braziers, OnTerrain(site.x + 4f, site.y + 4f), 14f);
        }

        /// <summary>Embers drifting up from the lakes.</summary>
        private static void Embers(Transform level)
        {
            if (S.embers <= 0f)
                return;
            var root = Group(level, "Embers");
            foreach (var (c, size) in new[] { (Island, LakeRadius * 2f), (NeLake, NeLakeRadius * 2f) })
            {
                var ps = new GameObject("Embers").AddComponent<ParticleSystem>();
                ps.transform.SetParent(root, false);
                ps.transform.position = new Vector3(c.x, LavaY + 0.5f, c.y);
                var main = ps.main;
                main.startLifetime = new ParticleSystem.MinMaxCurve(3f, 6f);
                main.startSpeed = new ParticleSystem.MinMaxCurve(0.5f, 1.5f);
                main.startSize = new ParticleSystem.MinMaxCurve(0.05f, 0.14f);
                main.maxParticles = Mathf.CeilToInt(600 * Mathf.Max(1f, S.embers));
                main.simulationSpace = ParticleSystemSimulationSpace.World;
                var emission = ps.emission;
                emission.rateOverTime = size * 1.5f * S.embers;
                var shape = ps.shape;
                shape.shapeType = ParticleSystemShapeType.Box;
                shape.scale = new Vector3(size, 0.5f, size);
                shape.rotation = new Vector3(-90f, 0f, 0f);
                var velocity = ps.velocityOverLifetime;
                velocity.enabled = true;
                velocity.space = ParticleSystemSimulationSpace.World;
                velocity.x = new ParticleSystem.MinMaxCurve(-0.6f, 0.6f);
                velocity.y = new ParticleSystem.MinMaxCurve(1.2f, 3f);
                velocity.z = new ParticleSystem.MinMaxCurve(-0.6f, 0.6f);
                var renderer = ps.GetComponent<ParticleSystemRenderer>();
                renderer.sharedMaterial = mat.Flame;
                renderer.shadowCastingMode = ShadowCastingMode.Off;
            }
        }

        // ================================================================ Gameplay spots

        private static IEnumerable<(SpawnSpotType type, Vector3 p)> SpotList()
        {
            float f = TempleFloor;
            // Teleporter: island flank, mesa B, north-west cave hall, south ruins.
            yield return (SpawnSpotType.Teleporter, new Vector3(19.5f, IslandY, 16f));
            yield return (SpawnSpotType.Teleporter, new Vector3(88f, MesaTop, 38f));
            yield return (SpawnSpotType.Teleporter, new Vector3(-77f, Ground, 68f));
            yield return (SpawnSpotType.Teleporter, new Vector3(SouthRuins.x, float.NaN, SouthRuins.y));
            yield return (SpawnSpotType.Merchant, new Vector3(-14f, float.NaN, -46f));

            // Treasure nooks (chests fill them first): caves, temple vaults and sanctum, mesa A.
            yield return (SpawnSpotType.Treasure, new Vector3(-89f, Ground, 80f));
            yield return (SpawnSpotType.Treasure, new Vector3(-92.5f, Ground, 48f));
            yield return (SpawnSpotType.Treasure, new Vector3(-84f, Ground, 69f));
            yield return (SpawnSpotType.Treasure, new Vector3(88f, Ground, -25.5f));
            yield return (SpawnSpotType.Treasure, new Vector3(83f, Ground, -10f));
            yield return (SpawnSpotType.Treasure, new Vector3(-7.5f, f, 9f));
            yield return (SpawnSpotType.Treasure, new Vector3(7.5f, f, 9f));
            yield return (SpawnSpotType.Treasure, new Vector3(-9f, f, 22.4f));
            yield return (SpawnSpotType.Treasure, new Vector3(9f, f, 22.4f));
            yield return (SpawnSpotType.Treasure, new Vector3(42f, MesaTop, 77f));

            // Shrines and events.
            foreach (var p in new[]
                     {
                         new Vector2(-40f, 45f), new Vector2(-30f, 72f), new Vector2(20f, 55f), new Vector2(55f, -10f), new Vector2(47f, 20f),
                         new Vector2(-55f, -12f), new Vector2(-58f, -64f), new Vector2(18f, -62f), new Vector2(-30f, -70f), new Vector2(56f, -52f),
                         new Vector2(80f, 66f)
                     })
                yield return (SpawnSpotType.Interactable, new Vector3(p.x, float.NaN, p.y));
            yield return (SpawnSpotType.Interactable, new Vector3(-19.5f, IslandY, 14f));
            yield return (SpawnSpotType.Interactable, new Vector3(-12f, IslandY, 28f));
            yield return (SpawnSpotType.Interactable, new Vector3(31f, MesaTop, 68f));
            yield return (SpawnSpotType.Interactable, new Vector3(91f, MesaTop, 31f));
        }

        private static void Spots(Transform level)
        {
            var root = Group(level, "SpawnSpots");
            foreach (var (type, p) in SpotList())
                MapTools.AddSpot(root.gameObject, type, float.IsNaN(p.y) ? OnTerrain(p.x, p.z) : p);
            // Gold hoards around the cave and mesa nooks (the temple ones are placed with the temple).
            if (!S.goldHoards)
                return;
            var rng = new Random(S.seed + 1);
            foreach (var (type, p) in SpotList())
                if (type == SpawnSpotType.Treasure && Mathf.Abs(p.x) > 20f)
                    Treasure(level, p, rng);
        }

        /// <summary>Rune secret: the Titan Smith. Fragments hidden on ledges, in dead ends and behind the god.</summary>
        private static void Secret(Transform level)
        {
            var root = Group(level, "Secret");
            var secret = root.gameObject.AddComponent<MapSecret>();
            secret.bossCard = AssetDatabase.LoadAssetAtPath<SpawnCard>("Assets/_Project/Configs/Enemies/SpawnCard_Secret_TitanSmith.asset");
            void S(SpawnSpotType type, Vector3 p, string name)
            {
                MapTools.AddSpot(root.gameObject, type, p);
                root.GetChild(root.childCount - 1).name = name;
            }
            S(SpawnSpotType.SecretAltar, new Vector3(32f, MesaTop, 75f), "AltarSpot_MesaA");
            S(SpawnSpotType.SecretAltar, new Vector3(81f, Ground, -31f), "AltarSpot_EastCave");
            S(SpawnSpotType.SecretAltar, new Vector3(-19.5f, IslandY, 4f), "AltarSpot_IslandWest");
            var fragments = new (Vector3 p, string name)[]
            {
                (new Vector3(NeLake.x, MesaTop + 0.8f, NeLake.y), "LakePillar"),
                (new Vector3(0f, TempleFloor + 2.2f, 23.6f), "BehindTheGod"),
                (new Vector3(-93f, Ground + 0.8f, 47f), "CaveDeadEnd"),
                (new Vector3(87f, Ground + 0.6f, -35.5f), "EastCavePool"),
                (new Vector3(32.6f, IslandY + 1f, Island.y), "SteppingColumn"),
                (OnTerrain(12f, 72f) + Vector3.up * 0.6f, "UnderMesaRamp"),
                (OnTerrain(SouthRuins.x + 2f, SouthRuins.y - 6f) + Vector3.up * 0.6f, "SouthRuins"),
                (new Vector3(-9.5f, TempleFloor + 0.6f, 13f), "WestVault"),
                (OnTerrain(-92f, -92f) + Vector3.up * 0.6f, "RimCorner"),
                (new Vector3(93f, MesaTop + 0.6f, 46f), "MesaB")
            };
            foreach (var (p, name) in fragments)
                S(SpawnSpotType.SecretFragment, p, $"FragmentSpot_{name}");
        }

        // ================================================================ Atmosphere

        private static void Atmosphere()
        {
            RenderSettings.fog = true;
            RenderSettings.fogMode = FogMode.ExponentialSquared;
            RenderSettings.fogColor = S.fogColor;
            RenderSettings.fogDensity = S.fogDensity;
            RenderSettings.ambientMode = AmbientMode.Trilight;
            RenderSettings.ambientSkyColor = S.ambientSky;
            RenderSettings.ambientEquatorColor = S.ambientEquator;
            RenderSettings.ambientGroundColor = S.ambientGround;
            RenderSettings.skybox = SkyMaterial();
            foreach (var light in Object.FindObjectsByType<Light>(FindObjectsInactive.Exclude))
            {
                if (light.type != LightType.Directional)
                    continue;
                light.color = S.sunColor;
                light.intensity = S.sunIntensity;
                light.shadows = LightShadows.Soft;
                light.transform.rotation = Quaternion.Euler(S.sunPitch, S.sunYaw, 0f);
            }
        }

        private static Material SkyMaterial()
        {
            string path = AssetFolder + "/M_Sky_VolcanoTomb.mat";
            var material = AssetDatabase.LoadAssetAtPath<Material>(path);
            if (material != null)
                return material;
            material = new Material(Shader.Find("Skybox/Procedural"));
            material.SetFloat("_SunSize", 0.06f);
            material.SetFloat("_AtmosphereThickness", 2.2f);
            material.SetColor("_SkyTint", new Color(0.5f, 0.2f, 0.12f));
            material.SetColor("_GroundColor", new Color(0.12f, 0.05f, 0.03f));
            material.SetFloat("_Exposure", 0.45f);
            AssetDatabase.CreateAsset(material, path);
            return material;
        }

        // ================================================================ Props

        /// <summary>Picks among the column and magic circle prefabs (own sequence: never moves the layout).</summary>
        private static Random variantRng;

        private static GameObject Column() => MapSettingsAssets.One(variantRng ??= new Random(S.seed + 1), S.assets.columns?.Where(c => c != null).ToArray());

        /// <summary>Random prefab of a category (always draws once, so emptying a list moves nothing else).</summary>
        private static GameObject Pick(Random rng, GameObject[] prefabs)
        {
            int i = rng.Next(Math.Max(1, prefabs?.Length ?? 0));
            return prefabs == null || prefabs.Length == 0 ? null : prefabs[i];
        }

        /// <summary>Pack prop standing on p, scaled to the given height; optional material override; always solid.</summary>
        private static void Prop(Transform parent, GameObject prefab, Vector3 p, float yaw, float height, Material material = null)
        {
            if (prefab == null)
                return;
            var go = (GameObject)PrefabUtility.InstantiatePrefab(prefab, parent);
            go.transform.rotation = Quaternion.Euler(0f, yaw, 0f);
            var bounds = LocalBounds(prefab);
            float scale = height / Mathf.Max(0.01f, bounds.size.y);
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
        }

        private static readonly Dictionary<GameObject, Bounds> propBounds = new();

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

        private static void Brazier(Transform parent, Vector3 p, float range)
        {
            var root = new GameObject("Brazier");
            root.transform.SetParent(parent, false);
            root.transform.position = p;
            Visual(root.transform, "Stand", p + Vector3.up * 0.6f, new Vector3(0.35f, 1.2f, 0.35f), mat.Metal, Quaternion.identity);
            Box(root.transform, "Bowl", p + Vector3.up * 1.3f, new Vector3(1f, 0.3f, 1f), mat.Metal, 45f);
            var flame = Sphere(root.transform, "Flame", p + Vector3.up * 1.7f, 1f, mat.Flame);
            flame.transform.localScale = new Vector3(0.6f, 0.8f, 0.6f);
            flame.GetComponent<Renderer>().shadowCastingMode = ShadowCastingMode.Off;
            PointLight(root.transform, p + Vector3.up * 2.2f, new Color(1f, 0.62f, 0.3f), range * S.brazierRange, 5f);
        }

        private static void PointLight(Transform parent, Vector3 p, Color color, float range, float intensity)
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

        // ================================================================ Geometry helpers

        private static Vector3 OnTerrain(float x, float z)
        {
            var p = new Vector3(x, 0f, z);
            p.y = terrain.SampleHeight(p) + terrain.transform.position.y;
            return p;
        }

        private static float Smooth(float a, float b, float x) => Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(a, b, x));

        private static Vector2 Dir(float degrees) => new(Mathf.Cos(degrees * Mathf.Deg2Rad), Mathf.Sin(degrees * Mathf.Deg2Rad));

        private static Vector3 Polar(float radius, float degrees) => new(Mathf.Cos(degrees * Mathf.Deg2Rad) * radius, 0f, Mathf.Sin(degrees * Mathf.Deg2Rad) * radius);

        private static Vector2 Perpendicular(Vector2 v) => new(-v.y, v.x);

        private static float RectDistance(Vector2 p, Rect r)
        {
            float dx = Mathf.Max(r.xMin - p.x, 0f, p.x - r.xMax);
            float dz = Mathf.Max(r.yMin - p.y, 0f, p.y - r.yMax);
            return Mathf.Sqrt(dx * dx + dz * dz);
        }

        /// <summary>Point at distance d along the rectangle's outline (counter-clockwise from its min corner) and the outward normal.</summary>
        private static (Vector2 p, Vector2 outward) OnRectPerimeter(Rect r, float d)
        {
            if (d < r.width)
                return (new Vector2(r.xMin + d, r.yMin), Vector2.down);
            d -= r.width;
            if (d < r.height)
                return (new Vector2(r.xMax, r.yMin + d), Vector2.right);
            d -= r.height;
            if (d < r.width)
                return (new Vector2(r.xMax - d, r.yMax), Vector2.up);
            d -= r.width;
            return (new Vector2(r.xMin, r.yMax - Mathf.Min(d, r.height)), Vector2.left);
        }

        private static float DistanceToSegment(Vector2 p, Vector2 a, Vector2 b)
        {
            Vector2 ab = b - a;
            float t = Mathf.Clamp01(Vector2.Dot(p - a, ab) / Mathf.Max(ab.sqrMagnitude, 1e-4f));
            return Vector2.Distance(p, a + ab * t);
        }

        private static float DistanceToPolyline(Vector2 p, Vector2[] line)
        {
            float best = float.MaxValue;
            for (int i = 0; i < line.Length - 1; i++)
                best = Mathf.Min(best, DistanceToSegment(p, line[i], line[i + 1]));
            return best;
        }

        private static Transform Group(Transform parent, string name)
        {
            var go = new GameObject(name);
            go.transform.SetParent(parent, false);
            return go.transform;
        }

        /// <summary>The option when enabled in the settings, else null (dropped by Variants).</summary>
        private static Action<Transform> When(bool enabled, Action<Transform> option) => enabled ? option : null;

        private static void Variants(Transform parent, string name, bool allowNone, params Action<Transform>[] options)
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
        private static void NotWalkable(GameObject go)
        {
            if (go.TryGetComponent(out NavMeshModifier _))
                return;
            var modifier = go.AddComponent<NavMeshModifier>();
            modifier.overrideArea = true;
            modifier.area = 1; // Not Walkable
            modifier.applyToChildren = true;
        }

        private static float Range(Random rng, float min, float max) => min + (float)rng.NextDouble() * (max - min);

        private static GameObject Box(Transform parent, string name, Vector3 center, Vector3 size, Material material, float yaw = 0f)
        {
            var go = new GameObject(name);
            go.transform.SetParent(parent, false);
            go.transform.SetPositionAndRotation(center, Quaternion.Euler(0f, yaw, 0f));
            go.AddComponent<MeshFilter>().sharedMesh = BoxMesh(size);
            go.AddComponent<MeshRenderer>().sharedMaterial = material;
            go.AddComponent<BoxCollider>().size = size;
            return go;
        }

        /// <summary>Box without collider (decoration, moving trap parts).</summary>
        private static GameObject Visual(Transform parent, string name, Vector3 center, Vector3 size, Material material, Quaternion rotation)
        {
            var go = new GameObject(name);
            go.transform.SetParent(parent, false);
            go.transform.SetPositionAndRotation(center, rotation);
            go.AddComponent<MeshFilter>().sharedMesh = BoxMesh(size);
            go.AddComponent<MeshRenderer>().sharedMaterial = material;
            return go;
        }

        private static GameObject Sphere(Transform parent, string name, Vector3 center, float diameter, Material material)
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

        /// <summary>Cylinder standing on basePosition (solid).</summary>
        private static GameObject Cylinder(Transform parent, string name, Vector3 basePosition, float diameter, float height, Material material)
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

        /// <summary>Walkable slab from the top of `from` to the top of `to` (keep it under ~30°).</summary>
        private static GameObject Ramp(Transform parent, string name, Vector3 from, Vector3 to, float width, Material material)
        {
            const float thickness = 0.8f;
            Vector3 dir = to - from;
            var go = Box(parent, name, Vector3.zero, new Vector3(width, thickness, dir.magnitude + 0.6f), material);
            go.transform.rotation = Quaternion.LookRotation(dir);
            go.transform.position = (from + to) * 0.5f - go.transform.up * (thickness * 0.5f);
            return go;
        }

        // ================================================================ Meshes (world-scaled UVs, stored in one asset)

        private const float Tile = 4f;

        private static void PrepareMeshAsset()
        {
            if (!AssetDatabase.IsValidFolder(AssetFolder))
                AssetDatabase.CreateFolder("Assets/_Project/Scenes/Maps", "VolcanoTomb");
            AssetDatabase.DeleteAsset(MeshAssetPath);
            meshContainer = new Mesh { name = "Map_VolcanoTomb_Meshes" };
            AssetDatabase.CreateAsset(meshContainer, MeshAssetPath);
            boxMeshes.Clear();
        }

        private static Mesh Store(Mesh mesh)
        {
            mesh.RecalculateBounds();
            AssetDatabase.AddObjectToAsset(mesh, meshContainer);
            return mesh;
        }

        private static Mesh BoxMesh(Vector3 size)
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
        private static Mesh QuadMesh(float size, float tiles)
        {
            float h = size * 0.5f;
            var mesh = new Mesh { name = "LavaQuad" };
            mesh.SetVertices(new[] { new Vector3(-h, 0f, -h), new Vector3(h, 0f, -h), new Vector3(h, 0f, h), new Vector3(-h, 0f, h) });
            mesh.SetNormals(new[] { Vector3.up, Vector3.up, Vector3.up, Vector3.up });
            mesh.SetUVs(0, new[] { Vector2.zero, new Vector2(tiles, 0f), new Vector2(tiles, tiles), new Vector2(0f, tiles) });
            mesh.SetTriangles(new[] { 0, 2, 1, 0, 3, 2 }, 0);
            return Store(mesh);
        }

        // ================================================================ Materials (procedural textures)

        private static Materials CreateMaterials() => new()
        {
            Basalt = StoneMaterial("Basalt", new Color(0.16f, 0.14f, 0.15f), bricks: false, 0.2f),
            Temple = StoneMaterial("Temple", new Color(0.46f, 0.32f, 0.25f), bricks: true, 1f),
            TempleDark = StoneMaterial("TempleDark", new Color(0.26f, 0.19f, 0.16f), bricks: false, 0.5f),
            Wood = StoneMaterial("Wood", new Color(0.32f, 0.21f, 0.13f), bricks: true, 2f),
            Metal = PrototypeSceneBuilder.Mat("M_Map_VolcanoIron", new Color(0.1f, 0.09f, 0.09f)),
            Obsidian = PrototypeSceneBuilder.Mat("M_Map_VolcanoObsidian", new Color(0.05f, 0.04f, 0.06f)),
            Flame = PrototypeSceneBuilder.Mat("M_Map_VolcanoFlame", new Color(1f, 0.5f, 0.12f), unlit: true),
            Ember = PrototypeSceneBuilder.Mat("M_Map_VolcanoEmber", new Color(0.7f, 0.16f, 0.03f), unlit: true),
            Gold = PrototypeSceneBuilder.Mat("M_Map_VolcanoGold", new Color(0.95f, 0.72f, 0.2f)),
            Bone = PrototypeSceneBuilder.Mat("M_Map_VolcanoBone", new Color(0.78f, 0.74f, 0.64f)),
            Lava = LavaMaterial()
        };

        /// <summary>Lit material with a generated stone texture: bricks (staggered courses) or slabs.</summary>
        private static Material StoneMaterial(string name, Color color, bool bricks, float courses)
        {
            string texturePath = $"{AssetFolder}/T_Volcano_{name}.asset";
            string materialPath = $"{AssetFolder}/M_Volcano_{name}.mat";
            const int size = 256;
            var texture = new Texture2D(size, size, TextureFormat.RGBA32, true) { name = $"T_Volcano_{name}", wrapMode = TextureWrapMode.Repeat };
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

            var material = AssetDatabase.LoadAssetAtPath<Material>(materialPath);
            if (material == null)
            {
                material = new Material(Shader.Find("Universal Render Pipeline/Lit"));
                AssetDatabase.CreateAsset(material, materialPath);
            }
            material.SetTexture("_BaseMap", texture);
            material.SetColor("_BaseColor", Color.white);
            material.SetFloat("_Smoothness", 0.3f);
            material.SetFloat("_SmoothnessTextureChannel", 0f);
            EditorUtility.SetDirty(material);
            return material;
        }

        /// <summary>Unlit HDR lava: bright cracks between dark cooling crust plates.</summary>
        private static Material LavaMaterial()
        {
            string texturePath = $"{AssetFolder}/T_Volcano_Lava.asset";
            string materialPath = $"{AssetFolder}/M_Volcano_Lava.mat";
            const int size = 256;
            var texture = new Texture2D(size, size, TextureFormat.RGBA32, true) { name = "T_Volcano_Lava", wrapMode = TextureWrapMode.Repeat };
            var hot = new Color(1f, 0.62f, 0.12f);
            var warm = new Color(0.85f, 0.22f, 0.04f);
            var crust = new Color(0.22f, 0.05f, 0.02f);
            for (int y = 0; y < size; y++)
                for (int x = 0; x < size; x++)
                {
                    float u = x / (float)size, v = y / (float)size;
                    // Tileable noise: sample on a torus-like wrap by blending the four shifted copies.
                    float n = TileNoise(u, v, 6f, 3f) * 0.7f + TileNoise(u, v, 16f, 11f) * 0.3f;
                    float cracks = 1f - Mathf.Abs(n - 0.5f) * 2f; // ridges along the 0.5 contour
                    float glow = Mathf.SmoothStep(0.55f, 0.95f, cracks);
                    var c = Color.Lerp(Color.Lerp(crust, warm, TileNoise(u, v, 4f, 23f)), hot, glow);
                    c.a = 1f;
                    texture.SetPixel(x, y, c);
                }
            texture.Apply(true);
            AssetDatabase.DeleteAsset(texturePath);
            AssetDatabase.CreateAsset(texture, texturePath);

            var material = AssetDatabase.LoadAssetAtPath<Material>(materialPath);
            if (material == null)
            {
                bool urp = GraphicsSettings.currentRenderPipeline != null;
                material = new Material(Shader.Find(urp ? "Universal Render Pipeline/Unlit" : "Unlit/Texture"));
                AssetDatabase.CreateAsset(material, materialPath);
            }
            material.SetTexture("_BaseMap", texture);
            material.mainTexture = texture;
            float hdr = S.lavaBrightness;
            material.SetColor("_BaseColor", new Color(hdr, hdr, hdr, 1f)); // HDR: feeds the bloom
            EditorUtility.SetDirty(material);
            return material;
        }

        private static float TileNoise(float u, float v, float frequency, float offset)
        {
            float a = Mathf.PerlinNoise(u * frequency + offset, v * frequency + offset);
            float b = Mathf.PerlinNoise((u - 1f) * frequency + offset, v * frequency + offset);
            float c = Mathf.PerlinNoise(u * frequency + offset, (v - 1f) * frequency + offset);
            float d = Mathf.PerlinNoise((u - 1f) * frequency + offset, (v - 1f) * frequency + offset);
            return Mathf.Lerp(Mathf.Lerp(a, b, u), Mathf.Lerp(c, d, u), v);
        }
    }
}
