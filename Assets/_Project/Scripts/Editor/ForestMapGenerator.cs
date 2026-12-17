using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using RiskOfMagic.Maps;
using RiskOfMagic.Run;
using RiskOfMagic.Run.Secrets;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using Object = UnityEngine.Object;
using Random = System.Random;

namespace RiskOfMagic.Editor
{
    /// <summary>
    /// Tools → Risk of Magic → Maps → Generate Forest Map: rebuilds Map_GrimForest with a sculpted terrain (rolling hills,
    /// central hill, cliff plateau with ramps, ravine, rocky grotto, rock spire, mountain rim) dressed with the pack assets
    /// (Supercyan forest, HQP rocks, LowPolyDungeons, camping props), layout variants, spawn spots and a map secret.
    /// Deterministic (fixed seed). Overwrites the scene after confirmation.
    /// </summary>
    public static class ForestMapGenerator
    {
        public const string SceneName = "Map_GrimForest";
        private const string TerrainFolder = "Assets/_Project/Scenes/Maps/Terrain";

        // Terrain: 220 m square centered on the origin, heights up to 60 m.
        // Tuning: Configs/Maps/ForestMapSettings.asset (Tools → Risk of Magic → Maps → Map Generators).
        private static ForestMapSettings S => settings != null ? settings : settings = ForestMapSettings.Load();
        private static ForestMapSettings settings;
        private static float TerrainSize => S.mapSize;
        private const float TerrainHeight = 60f;
        private static int Resolution => TerrainSize > 240f ? 513 : 257;
        private static float RimStart => Mathf.Min(S.rimStart, TerrainSize * 0.5f - 4f);
        private static float SeedOffset => S.terrainSeed * 37.31f;

        // Points of interest (x, z).
        private static readonly Vector2 Spawn = new(-70f, -70f);
        /// <summary>Other player spawn sites (clearings without trees); one of the 4 sites is picked each stage.</summary>
        private static readonly Vector2[] ExtraSpawns = { new(85f, 20f), new(10f, 85f), new(0f, -85f) };
        private static readonly Vector2 Hill = new(0f, 5f);
        private static readonly Vector2 Plateau = new(62f, 62f);
        private static readonly Vector2 Grotto = new(68f, -66f);
        private static readonly Vector2 Mushrooms = new(-60f, 58f);
        private static readonly Vector2 Spire = new(-25f, 72f);
        private static readonly Vector2 Merchant = new(18f, -12f);

        private static float HillHeight => S.hillHeight;
        private static float HillRadius => S.hillRadius;
        private static float PlateauHeight => S.plateauHeight;
        private static float PlateauRadius => S.plateauRadius;
        private static float SpireHeight => S.spireHeight;
        private static float RavineDepth => S.ravineDepth;
        private const float GrottoGapA = 135f, GrottoGapB = 20f; // entrance angles (degrees, from +x toward +z)
        /// <summary>Grotto radii shift with the inner radius (13 m by default: ring 13–25 m).</summary>
        private static float GrottoShift => S.grottoInnerRadius - 13f;
        /// <summary>
        /// Plateau ramps: ledges hugging the cliff, rising from the foot angle toward foot + side × arc (degrees, around the
        /// plateau). They stay within the ledge band, so nothing sticks out behind the plateau.
        /// </summary>
        private static readonly (float foot, float side)[] AllRamps = { (225f, -1f), (270f, 1f), (135f, -1f), (0f, 1f) };
        private static int RampCount => Mathf.Clamp(S.plateauRamps, 1, AllRamps.Length);
        private const float RampWidth = 7f, RampSlope = 25f, RampLanding = 5f;
        /// <summary>Radius of the ledge centre line.</summary>
        private static float RampRadius => PlateauRadius + 1f + RampWidth * 0.5f;
        private static float MetersToDegrees(float meters) => meters / RampRadius * Mathf.Rad2Deg;
        /// <summary>Arc (degrees) of the rising part (~25° slope).</summary>
        private static float RampArc => MetersToDegrees(PlateauHeight / Mathf.Tan(RampSlope * Mathf.Deg2Rad));
        /// <summary>Rising part + level landing at the top.</summary>
        private static float RampEnd => RampArc + MetersToDegrees(RampLanding);
        /// <summary>Degrees from ramp <paramref name="index"/>'s foot toward its top, for a direction around the plateau.</summary>
        private static float RampProgress(int index, float angle) => Mathf.DeltaAngle(AllRamps[index].foot, angle) * AllRamps[index].side;
        private static Vector2 RampPoint(int index, float degrees, float radius) =>
            Plateau + Dir(AllRamps[index].foot + AllRamps[index].side * degrees) * radius;
        /// <summary>Approach point a few metres before the ramp starts (end of the forest paths).</summary>
        private static Vector2 RampFoot(int index) => RampPoint(index, -MetersToDegrees(8f), RampRadius);

        // Optional thickets closing a path (layout variants).
        private static readonly Vector2[] ThicketCenters = { new(12f, 15f), new(-45f, 44f), new(30f, -28f) };

        private static readonly Vector2[] RavineBase =
        {
            new(-100f, 35f), new(-55f, 20f), new(-35f, -15f), new(-10f, -45f), new(30f, -52f), new(60f, -30f), new(100f, -10f)
        };
        private static Vector2[] ravine;
        private static Vector2[][] paths;

        /// <summary>Ravine course: the base polyline, inner points pushed sideways by the wiggle setting.</summary>
        private static Vector2[] Ravine
        {
            get
            {
                if (ravine != null)
                    return ravine;
                ravine = (Vector2[])RavineBase.Clone();
                for (int i = 1; i < ravine.Length - 1; i++)
                {
                    var side = Perpendicular((RavineBase[i + 1] - RavineBase[i - 1]).normalized);
                    ravine[i] += side * (S.ravineWiggle * 2f * (Mathf.PerlinNoise(i * 1.7f + SeedOffset + 0.37f, 3.3f) - 0.5f));
                }
                return ravine;
            }
        }

        private static Vector2[][] Paths => paths ??= new[]
        {
            new[] { Spawn, new Vector2(-40f, -45f), new Vector2(-15f, -20f), Hill },
            new[] { Hill, new Vector2(20f, 20f), RampFoot(0) },
            new[] { Hill, new Vector2(35f, -5f), RampFoot(Mathf.Min(1, RampCount - 1)) },
            new[] { Hill, new Vector2(-30f, 30f), Mushrooms },
            new[] { Hill, Merchant, new Vector2(35f, -35f), Grotto + Dir(GrottoGapA) * (26f + GrottoShift) },
            new[] { Mushrooms, new Vector2(-40f, 70f), Spire },
            new[] { Spawn, new Vector2(-85f, -30f), new Vector2(-75f, 10f), Mushrooms }
        };

        /// <summary>Forgets the cached settings and the derived polylines (before each generation).</summary>
        private static void Reload()
        {
            settings = null;
            ravine = null;
            paths = null;
        }

        /// <summary>Generates Map_GrimForest with the current settings (no confirmation); returns the scene path.</summary>
        internal static string GenerateNow()
        {
            Directory.CreateDirectory(TerrainFolder);
            return MapTools.CreateMapScene(Spec());
        }

        [MenuItem("Tools/Risk of Magic/Maps/Generate Forest Map (Grim Forest)")]
        public static void Generate()
        {
            if (!MapTools.PrefabsReady(out _, out _, out _, out _))
            {
                EditorUtility.DisplayDialog("Forest map", "Run Tools → Risk of Magic → Build Prototype Scene first (prefabs missing).", "OK");
                return;
            }
            if (!EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo())
                return;
            if (File.Exists(MapTools.ScenePathFor(SceneName)) && !EditorUtility.DisplayDialog("Forest map",
                    $"{SceneName} existe déjà : la régénérer (le level design fait à la main dans cette scène sera perdu) ?", "Régénérer", "Annuler"))
                return;
            Directory.CreateDirectory(TerrainFolder);
            MapTools.CreateMapScene(Spec());
            EditorSceneManager.OpenScene(MapTools.ScenePathFor(SceneName));
        }

        internal static MapTools.MapSpec Spec()
        {
            Reload();
            var spec = new MapTools.MapSpec
            {
                SceneName = SceneName,
                Scale = S.mapScale,
                BoundsCenter = new Vector3(0f, 22f, 0f),
                BoundsSize = new Vector3((RimStart + 6f) * 2f, 70f, (RimStart + 6f) * 2f),
                PlayerSpawnSites = { new MapTools.SpawnSite(Spawn.x, Spawn.y, 45f) },
                Atmosphere = _ => Atmosphere()
            };
            foreach (var site in ExtraSpawns)
                spec.PlayerSpawnSites.Add(MapTools.SpawnSite.FacingCenter(site.x, site.y));
            spec.BuildLevel = level =>
            {
                var terrain = BuildTerrain(level);
                Dress(level, terrain);
                Wisps(level, terrain);
            };
            return spec;
        }

        // ================================================================ Height field

        /// <summary>Ground height (m) at world x, z.</summary>
        private static float Height(float x, float z)
        {
            var p = new Vector2(x, z);
            float h = S.baseHeight + S.hillAmplitude * Fbm(x * S.hillNoiseScale + 13.1f + SeedOffset, z * S.hillNoiseScale + 7.7f + SeedOffset)
                      + 0.6f * Fbm(x * 0.09f + 3f + SeedOffset, z * 0.09f + 41f + SeedOffset);

            // Central hill (smooth top: stone circle).
            h += HillHeight * (1f - Smooth(0f, HillRadius, Vector2.Distance(p, Hill)));

            // Cliff plateau, reached by ledges climbing along the cliff.
            float rPlateau = Vector2.Distance(p, Plateau);
            float plateau = PlateauHeight * (1f - Smooth(PlateauRadius, PlateauRadius + 3f, rPlateau));
            float ledge = 1f - Smooth(RampRadius + RampWidth * 0.5f - 0.5f, RampRadius + RampWidth * 0.5f + 2f, rPlateau);
            if (ledge > 0f)
            {
                float around = Mathf.Atan2(p.y - Plateau.y, p.x - Plateau.x) * Mathf.Rad2Deg;
                for (int i = 0; i < RampCount; i++)
                {
                    float along = RampProgress(i, around);
                    float rise = Mathf.Clamp01(along / RampArc);
                    float end = 1f - Smooth(RampEnd, RampEnd + MetersToDegrees(2.5f), along); // the landing ends on a drop
                    plateau = Mathf.Max(plateau, PlateauHeight * rise * end * ledge); // inside, the plateau is higher anyway
                }
            }
            h += plateau;

            // Rock spire (climbed with stepping stones).
            h += SpireHeight * (1f - Smooth(2f, 6f, Vector2.Distance(p, Spire)));

            // Grotto: ring of rock with two openings around a sunken floor.
            float rGrotto = Vector2.Distance(p, Grotto);
            float g = GrottoShift;
            float ring = S.grottoRingHeight * Smooth(13f + g, 16f + g, rGrotto) * (1f - Smooth(21f + g, 25f + g, rGrotto));
            float angle = Mathf.Atan2(p.y - Grotto.y, p.x - Grotto.x) * Mathf.Rad2Deg;
            float gap = Mathf.Max(GapMask(angle, GrottoGapA), GapMask(angle, GrottoGapB));
            h += ring * (1f - gap) - 2f * (1f - Smooth(10f + g, 15f + g, rGrotto));

            // Ravine crossing the map (banks under ~35°).
            h -= RavineDepth * (1f - Smooth(S.ravineBottom, Mathf.Max(S.ravineBanks, S.ravineBottom + 2f), DistanceToPolyline(p, Ravine)));

            // Flat clearings.
            h = Flatten(h, p, Spawn, 12f, 20f, 3.5f);
            h = Flatten(h, p, Mushrooms, 10f, 18f, 4.5f);

            // Mountain rim closing the map.
            float edge = Mathf.Max(Mathf.Abs(x), Mathf.Abs(z));
            h += S.rimHeight * Smooth(RimStart, RimStart + 16f, edge);
            return Mathf.Clamp(h, 0.5f, TerrainHeight - 1f);
        }

        private static float GapMask(float angle, float gapAngle) => 1f - Smooth(S.grottoEntranceWidth - 7f, S.grottoEntranceWidth, Mathf.Abs(Mathf.DeltaAngle(angle, gapAngle)));

        private static float Flatten(float h, Vector2 p, Vector2 center, float inner, float outer, float level)
            => Mathf.Lerp(level, h, Smooth(inner, outer, Vector2.Distance(p, center)));

        private static Terrain BuildTerrain(Transform level)
        {
            // Layer assets first: creating assets after the TerrainData would reload it from disk (flat).
            var layers = new[]
            {
                Layer("Grass", new Color(0.24f, 0.36f, 0.16f), new Color(0.2f, 0.31f, 0.13f), 6f),
                Layer("Moss", new Color(0.15f, 0.25f, 0.13f), new Color(0.12f, 0.2f, 0.1f), 5f),
                Layer("Dirt", new Color(0.4f, 0.31f, 0.21f), new Color(0.33f, 0.25f, 0.17f), 4f),
                Layer("Rock", new Color(0.42f, 0.42f, 0.4f), new Color(0.32f, 0.33f, 0.31f), 8f)
            };

            var data = new TerrainData { heightmapResolution = Resolution, size = new Vector3(TerrainSize, TerrainHeight, TerrainSize) };
            // Saved before painting: the splat maps then live in the asset.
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
            var terrain = go.GetComponent<Terrain>();
            terrain.heightmapPixelError = 3f;
            terrain.basemapDistance = 250f;
            terrain.Flush();
            return terrain;
        }

        private static void PaintSplat(TerrainData data)
        {
            int res = data.alphamapResolution;
            var maps = new float[res, res, 4];
            for (int zi = 0; zi < res; zi++)
                for (int xi = 0; xi < res; xi++)
                {
                    float u = xi / (res - 1f), v = zi / (res - 1f);
                    var p = new Vector2(-TerrainSize * 0.5f + u * TerrainSize, -TerrainSize * 0.5f + v * TerrainSize);
                    float steep = data.GetSteepness(u, v);
                    float rock = Smooth(30f, 42f, steep);
                    float path = Paths.Max(line => 1f - Smooth(1.5f, 3.5f, DistanceToPolyline(p, line)));
                    float ravine = 1f - Smooth(2f, 6f, DistanceToPolyline(p, Ravine));
                    float camp = 1f - Smooth(4f, 9f, Vector2.Distance(p, Spawn));
                    float dirt = Mathf.Max(Mathf.Max(path, ravine * 0.8f), camp) * (1f - rock);
                    float moss = Smooth(0.45f, 0.65f, Mathf.PerlinNoise(p.x * 0.05f + 91f, p.y * 0.05f + 17f)) * (1f - rock) * (1f - dirt);
                    float grass = Mathf.Max(0f, 1f - rock - dirt - moss);
                    float sum = grass + moss + dirt + rock;
                    maps[zi, xi, 0] = grass / sum;
                    maps[zi, xi, 1] = moss / sum;
                    maps[zi, xi, 2] = dirt / sum;
                    maps[zi, xi, 3] = rock / sum;
                }
            data.SetAlphamaps(0, 0, maps);
        }

        /// <summary>Noisy flat-color texture + terrain layer, recreated each generation.</summary>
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
                    color.a = 0f; // URP terrain reads the diffuse alpha as smoothness: keep it matte
                    texture.SetPixel(x, y, color);
                }
            texture.Apply();
            AssetDatabase.CreateAsset(texture, texturePath);
            var layer = new TerrainLayer { diffuseTexture = texture, tileSize = new Vector2(tile, tile), smoothness = 0f };
            AssetDatabase.CreateAsset(layer, layerPath);
            return layer;
        }

        // ================================================================ Dressing

        /// <summary>Prefabs by category, from the settings (Assets block); see ForestMapSettings.ForestAssets.</summary>
        private sealed class Kit
        {
            public GameObject[] Firs, LeafTrees, Stumps, Grass, BigMushrooms, SmallMushrooms, Pebbles, RuinRocks, Columns, Campfires, Signs;
            public GameObject[] BlockRocks, FlatRocks, SharpRocks, SquareRocks, Stonehenges, Tiles;
            /// <summary>Picks among several prefabs of a category (separate sequence: the layout does not move).</summary>
            public Random Variant;

            public GameObject One(GameObject[] options) => MapSettingsAssets.One(Variant, options);

            /// <summary>Prefab for a roll already drawn in [0, 1) (keeps the random sequence of the original two-prefab choice).</summary>
            public static GameObject At(double roll, GameObject[] options)
                => options == null || options.Length == 0 ? null : options[Mathf.Min((int)(roll * options.Length), options.Length - 1)];
        }

        private static Kit LoadKit()
        {
            static GameObject[] Valid(GameObject[] list) => (list ?? Array.Empty<GameObject>()).Where(p => p != null).ToArray();
            var a = S.assets;
            return new Kit
            {
                Firs = Valid(a.firs), LeafTrees = Valid(a.leafTrees), Stumps = Valid(a.stumps), Grass = Valid(a.grass),
                BigMushrooms = Valid(a.bigMushrooms), SmallMushrooms = Valid(a.smallMushrooms), Pebbles = Valid(a.pebbles),
                RuinRocks = Valid(a.ruinRocks), Columns = Valid(a.columns), Campfires = Valid(a.campfires), Signs = Valid(a.signs),
                BlockRocks = Valid(a.boulders), FlatRocks = Valid(a.flatRocks), SharpRocks = Valid(a.sharpRocks),
                SquareRocks = Valid(a.squareRocks), Stonehenges = Valid(a.megaliths), Tiles = Valid(a.steppingStones),
                Variant = new Random(S.decorSeed + 1)
            };
        }

        private static void Dress(Transform level, Terrain terrain)
        {
            var kit = LoadKit();
            var rng = new Random(S.decorSeed);
            var occupied = new List<(Vector2 p, float r)>();
            bool Free(Vector2 p, float r) => occupied.All(o => (o.p - p).sqrMagnitude >= (o.r + r) * (o.r + r));
            void Occupy(Vector2 p, float r) => occupied.Add((p, r));

            // Points of interest first (they reserve their space).
            Camp(Group(level, "Camp"), terrain, kit, rng, Occupy);
            foreach (var site in ExtraSpawns)
                Occupy(site, 9f); // spawn clearings
            StoneCircle(level, terrain, kit, rng, Occupy);
            PlateauRuins(level, terrain, kit, rng, Occupy);
            GrottoRocks(level, terrain, kit, rng, Occupy);
            MushroomGlade(Group(level, "MushroomGlade"), terrain, kit, rng, Occupy);
            SpireSteps(Group(level, "Spire"), terrain, kit, Occupy);
            RavineDressing(level, terrain, kit, rng, Occupy);
            Thickets(level, terrain, kit, rng);
            foreach (var (_, p) in SpotList())
                Occupy(p, 3.5f); // room for chests, teleporters and the merchant

            Forest(Group(level, "Forest"), terrain, kit, rng, Free, Occupy);
            GroundCover(Group(level, "GroundCover"), terrain, kit, rng, Free);
            Spots(Group(level, "SpawnSpots"), terrain);
            Secret(level, terrain);
        }

        private static void Camp(Transform camp, Terrain terrain, Kit kit, Random rng, Action<Vector2, float> occupy)
        {
            occupy(Spawn, 14f);
            var forward = Dir(45f);
            Place(camp, kit.One(kit.Campfires), terrain, Spawn + forward * 5f, 0f, height: 1f);
            for (int i = 0; i < 4; i++)
                Place(camp, kit.One(kit.Stumps), terrain, Spawn + forward * 5f + Dir(i * 90f + 20f) * 2.6f, Range(rng, 0f, 360f), height: 0.7f);
            Place(camp, kit.One(kit.Signs), terrain, Spawn + forward * 12f + Dir(135f) * 3f, 45f, height: 2.4f);
            for (int i = 0; i < 6; i++)
                Place(camp, Pick(rng, kit.BlockRocks), terrain, Spawn + Dir(160f + i * 25f) * Range(rng, 12f, 15f), Range(rng, 0f, 360f),
                    height: Range(rng, 2f, 4f), sink: 0.25f);
        }

        private static void StoneCircle(Transform level, Terrain terrain, Kit kit, Random rng, Action<Vector2, float> occupy)
        {
            occupy(Hill, 14f);
            int count = 9;
            Variants(level, "StoneCircle", false,
                option =>
                {
                    for (int i = 0; i < count; i++)
                        Place(option, Pick(rng, kit.Stonehenges, i), terrain, Hill + Dir(i * 360f / count) * 10f, i * 360f / count + 90f, height: 5f, sink: 0.1f);
                },
                option =>
                {
                    for (int i = 0; i < count; i++)
                    {
                        var p = Hill + Dir(i * 360f / count) * 10f;
                        var stone = Place(option, Pick(rng, kit.Stonehenges, i), terrain, p, i * 360f / count + 90f, height: 5f, sink: 0.1f);
                        if (stone != null && i % 3 == 1)
                        {
                            // Fallen stone: lying on its side.
                            stone.transform.rotation = Quaternion.Euler(0f, i * 40f, 0f) * Quaternion.Euler(80f, 0f, 0f);
                            stone.transform.position = OnGround(terrain, p) + Vector3.up * 0.8f;
                        }
                    }
                });
        }

        private static void PlateauRuins(Transform level, Terrain terrain, Kit kit, Random rng, Action<Vector2, float> occupy)
        {
            occupy(Plateau, 13f);
            Variants(level, "PlateauRuins", false,
                option => Columns(option, terrain, kit, rng, broken: false),
                option => Columns(option, terrain, kit, rng, broken: true));

            // Rocks along the cliff (skipping the ramps).
            var cliff = Group(level, "PlateauCliff");
            for (float a = 0f; a < 360f; a += 8f)
            {
                float angle = a;
                // Boulders are ~1.4x wider than tall: keep the ledge and its approach clear.
                if (Enumerable.Range(0, RampCount).Any(i => RampProgress(i, angle) > -MetersToDegrees(7f)
                                                            && RampProgress(i, angle) < RampEnd + MetersToDegrees(2f)))
                    continue;
                var p = Plateau + Dir(a + Range(rng, -2f, 2f)) * (PlateauRadius + Range(rng, 1.5f, 3.5f));
                Place(cliff, Pick(rng, rng.NextDouble() < 0.6 ? kit.BlockRocks : kit.SharpRocks), terrain, p, Range(rng, 0f, 360f),
                    height: Range(rng, 5f, 8f), sink: 0.3f);
            }
            // Ramp ledges: no trees on them, a low parapet of flat rocks on the outer edge.
            float step = MetersToDegrees(3f);
            for (int i = 0; i < RampCount; i++)
            {
                for (float d = -MetersToDegrees(8f); d <= RampEnd; d += step)
                    occupy(RampPoint(i, d, RampRadius), 4.5f);
                for (float t = 0.2f; t <= 0.9f; t += 0.175f)
                    Place(cliff, Pick(rng, kit.FlatRocks), terrain, RampPoint(i, t * RampArc, RampRadius + RampWidth * 0.5f - 0.8f),
                        Range(rng, 0f, 360f), height: Range(rng, 0.8f, 1.5f), sink: 0.3f);
            }
        }

        private static void Columns(Transform parent, Terrain terrain, Kit kit, Random rng, bool broken)
        {
            for (int i = 0; i < 8; i++)
            {
                var p = Plateau + Dir(i * 45f + 22.5f) * 9f;
                float height = broken && i % 2 == 0 ? Range(rng, 1.5f, 3f) : 6f;
                Place(parent, kit.One(kit.Columns), terrain, p, i * 45f, height: height, sink: 0.05f);
            }
            var walls = new[] { (Dir(0f) * 4f, 0f), (Dir(120f) * 4f, 120f), (Dir(240f) * 4f, 240f) };
            foreach (var (offset, yaw) in walls.Take(broken ? 1 : 3))
                Place(parent, Pick(rng, kit.SquareRocks), terrain, Plateau + offset * 1.6f, yaw, height: broken ? 1.5f : 3f, sink: 0.2f);
            for (int i = 0; i < (broken ? 6 : 2); i++)
                Place(parent, kit.One(kit.RuinRocks), terrain, Plateau + Dir(Range(rng, 0f, 360f)) * Range(rng, 3f, 11f), Range(rng, 0f, 360f),
                    height: Range(rng, 0.6f, 1.4f), sink: 0.2f);
        }

        private static void GrottoRocks(Transform level, Terrain terrain, Kit kit, Random rng, Action<Vector2, float> occupy)
        {
            occupy(Grotto, 24f);
            var ring = Group(level, "Grotto");
            for (float a = 0f; a < 360f; a += 13f)
            {
                if (Mathf.Abs(Mathf.DeltaAngle(a, GrottoGapA)) < S.grottoEntranceWidth || Mathf.Abs(Mathf.DeltaAngle(a, GrottoGapB)) < S.grottoEntranceWidth)
                    continue;
                Place(ring, Pick(rng, kit.SharpRocks), terrain, Grotto + Dir(a) * (Range(rng, 17f, 21f) + GrottoShift), Range(rng, 0f, 360f),
                    height: Range(rng, 7f, 12f), sink: 0.25f);
            }
            for (int i = 0; i < 6; i++)
                Place(ring, kit.One(kit.BigMushrooms), terrain, Grotto + Dir(Range(rng, 0f, 360f)) * Range(rng, 5f, 11f), Range(rng, 0f, 360f),
                    height: Range(rng, 1.5f, 3f), colliders: false);

            // One of the two entrances is blocked by a rockfall.
            Variants(level, "GrottoEntrance", false,
                option => Rockfall(option, terrain, kit, rng, GrottoGapB),
                option => Rockfall(option, terrain, kit, rng, GrottoGapA));
        }

        private static void Rockfall(Transform parent, Terrain terrain, Kit kit, Random rng, float angle)
        {
            // A wall of boulders across the opening.
            for (int i = -2; i <= 2; i++)
                Place(parent, Pick(rng, kit.BlockRocks), terrain, Grotto + Dir(angle + i * 7f) * (Range(rng, 18f, 20f) + GrottoShift), Range(rng, 0f, 360f),
                    height: Range(rng, 5f, 7f), sink: 0.2f);
        }

        private static void MushroomGlade(Transform glade, Terrain terrain, Kit kit, Random rng, Action<Vector2, float> occupy)
        {
            occupy(Mushrooms, 12f);
            for (int i = 0; i < S.bigMushrooms; i++)
                Place(glade, kit.One(kit.BigMushrooms), terrain, Mushrooms + Dir(i * 360f / S.bigMushrooms + Range(rng, -10f, 10f)) * Range(rng, 9f, 13f), Range(rng, 0f, 360f),
                    height: Range(rng, 4f, 7f));
            for (int i = 0; i < S.smallMushrooms; i++)
                Place(glade, kit.One(kit.SmallMushrooms), terrain, Mushrooms + Dir(Range(rng, 0f, 360f)) * Range(rng, 2f, 14f), Range(rng, 0f, 360f),
                    height: Range(rng, 0.4f, 0.9f), colliders: false);
            Place(glade, kit.One(kit.FlatRocks), terrain, Mushrooms + new Vector2(2f, -1f), 30f, height: 1.2f, sink: 0.2f);
        }

        /// <summary>Spiral of stepping stones up the rock spire (1.6 m jumps).</summary>
        private static void SpireSteps(Transform spire, Terrain terrain, Kit kit, Action<Vector2, float> occupy)
        {
            occupy(Spire, 9f);
            if (kit.Tiles.Length == 0)
                return;
            float baseY = OnGround(terrain, Spire + Dir(0f) * 9f).y;
            float top = OnGround(terrain, Spire).y;
            int steps = Mathf.CeilToInt((top - baseY) / 1f);
            for (int i = 0; i < steps; i++)
            {
                float angle = i * 38f;
                var p = Spire + Dir(angle) * 5.6f;
                var stone = Place(spire, kit.Tiles[i % kit.Tiles.Length], terrain, p, angle, height: 0.7f);
                if (stone == null)
                    continue;
                Fit(stone, new Vector3(2.8f, 0.7f, 2.8f));
                float stepTop = baseY + 1f + i * (top - baseY) / steps;
                var position = stone.transform.position;
                position.y = stepTop - LocalBounds(kit.Tiles[i % kit.Tiles.Length]).max.y * stone.transform.localScale.y;
                stone.transform.position = position;
            }
        }

        private static void RavineDressing(Transform level, Terrain terrain, Kit kit, Random rng, Action<Vector2, float> occupy)
        {
            var ravine = Group(level, "Ravine");
            float length = PolylineLength(Ravine);
            for (float d = 6f; d < length - 6f; d += 7f)
            {
                var p = PointOnPolyline(Ravine, d) + new Vector2(Range(rng, -2.5f, 2.5f), Range(rng, -2.5f, 2.5f));
                Place(ravine, Pick(rng, kit.FlatRocks), terrain, p, Range(rng, 0f, 360f), height: Range(rng, 0.4f, 1f), sink: 0.3f);
                if (rng.NextDouble() < 0.35)
                    Place(ravine, Pick(rng, kit.BlockRocks), terrain, p + Perpendicular(Tangent(Ravine, d)) * Range(rng, 6f, 9f) * (rng.NextDouble() < 0.5 ? -1f : 1f),
                        Range(rng, 0f, 360f), height: Range(rng, 2f, 4f), sink: 0.3f);
            }
            for (float d = 4f; d < length; d += 10f)
                occupy(PointOnPolyline(Ravine, d), 3f);

            // Sometimes a fallen fir bridges the ravine.
            Variants(level, "FallenTree", true, option =>
            {
                float d = length * 0.42f;
                var p = PointOnPolyline(Ravine, d);
                var across = Perpendicular(Tangent(Ravine, d));
                var log = Place(option, kit.One(kit.Firs), terrain, p, 0f, height: 16f);
                if (log == null)
                    return;
                float yaw = Mathf.Atan2(across.x, across.y) * Mathf.Rad2Deg;
                log.transform.rotation = Quaternion.Euler(0f, yaw, 0f) * Quaternion.Euler(88f, 0f, 0f);
                log.transform.position = OnGround(terrain, p - across * 7f) + Vector3.up * 1.2f;
            });
        }

        private static void Thickets(Transform level, Terrain terrain, Kit kit, Random rng)
        {
            if (!S.thickets)
                return;
            var centers = ThicketCenters;
            for (int t = 0; t < centers.Length; t++)
            {
                var center = centers[t];
                Variants(level, $"Thicket_{t}", true, option =>
                {
                    for (int i = 0; i < S.treesPerThicket; i++)
                        Tree(option, terrain, kit, rng, center + new Vector2(Range(rng, -6f, 6f), Range(rng, -6f, 6f)));
                });
            }
        }

        private static void Forest(Transform forest, Terrain terrain, Kit kit, Random rng, Func<Vector2, float, bool> free, Action<Vector2, float> occupy)
        {
            int placed = 0;
            for (int attempt = 0; attempt < S.trees * 8 && placed < S.trees; attempt++)
            {
                var p = new Vector2(Range(rng, -RimStart - 12f, RimStart + 12f), Range(rng, -RimStart - 12f, RimStart + 12f));
                if (!free(p, 2.2f) || Steepness(terrain, p) > 33f)
                    continue;
                float onPath = Paths.Min(line => DistanceToPolyline(p, line));
                if (onPath < S.pathClearance || DistanceToPolyline(p, Ravine) < S.ravineClearance)
                    continue;
                // Denser in noisy patches: clearings form on their own.
                if (Mathf.PerlinNoise(p.x * 0.04f + 5f + SeedOffset, p.y * 0.04f + 9f + SeedOffset) < S.clearings)
                    continue;
                Tree(forest, terrain, kit, rng, p);
                occupy(p, 2.2f);
                placed++;
                if (rng.NextDouble() < S.stumpShare)
                    Place(forest, kit.One(kit.Stumps), terrain, p + Dir(Range(rng, 0f, 360f)) * 3f, Range(rng, 0f, 360f), height: Range(rng, 0.6f, 1.1f));
            }
        }

        private static void Tree(Transform parent, Terrain terrain, Kit kit, Random rng, Vector2 p)
        {
            bool fir = rng.NextDouble() < S.firShare;
            var tree = Place(parent, kit.One(fir ? kit.Firs : kit.LeafTrees), terrain, p, Range(rng, 0f, 360f),
                height: fir ? Range(rng, S.firHeight.x, S.firHeight.y) : Range(rng, S.leafTreeHeight.x, S.leafTreeHeight.y), sink: 0.02f);
            if (tree == null)
                return;
            // Only the trunk blocks (the canopy mesh collider would bake NavMesh on top of the trees).
            foreach (var collider in tree.GetComponentsInChildren<MeshCollider>(true))
                collider.enabled = false;
        }

        private static void GroundCover(Transform cover, Terrain terrain, Kit kit, Random rng, Func<Vector2, float, bool> free)
        {
            for (int i = 0; i < S.groundCover; i++)
            {
                var p = new Vector2(Range(rng, -RimStart - 8f, RimStart + 8f), Range(rng, -RimStart - 8f, RimStart + 8f));
                if (Steepness(terrain, p) > 30f)
                    continue;
                double roll = rng.NextDouble();
                if (roll < 0.62)
                    Place(cover, Kit.At(rng.NextDouble(), kit.Grass), terrain, p, Range(rng, 0f, 360f), height: Range(rng, 0.4f, 0.8f),
                        colliders: false, shadows: false);
                else if (roll < 0.82)
                    Place(cover, kit.One(kit.SmallMushrooms), terrain, p, Range(rng, 0f, 360f), height: Range(rng, 0.3f, 0.7f), colliders: false, shadows: false);
                else if (roll < 0.95 && free(p, 1f))
                    Place(cover, kit.One(kit.Pebbles), terrain, p, Range(rng, 0f, 360f), height: Range(rng, 0.4f, 0.9f), sink: 0.3f);
                else if (free(p, 2f))
                    Place(cover, Pick(rng, kit.BlockRocks), terrain, p, Range(rng, 0f, 360f), height: Range(rng, 1.2f, 2.5f), sink: 0.3f);
            }
        }

        // ================================================================ Gameplay spots

        private static void Spots(Transform spots, Terrain terrain)
        {
            foreach (var (type, p) in SpotList())
                MapTools.AddSpot(spots.gameObject, type, OnGround(terrain, p));
        }

        private static List<(SpawnSpotType type, Vector2 p)> SpotList()
        {
            var list = new List<(SpawnSpotType, Vector2)>();
            void S(SpawnSpotType type, Vector2 p) => list.Add((type, p));

            S(SpawnSpotType.Teleporter, Hill);
            S(SpawnSpotType.Teleporter, Plateau);
            S(SpawnSpotType.Teleporter, Grotto);
            S(SpawnSpotType.Teleporter, Mushrooms);
            S(SpawnSpotType.Merchant, Merchant);

            foreach (float a in new[] { 30f, 150f, 270f })
                S(SpawnSpotType.Interactable, Hill + Dir(a) * 14f);
            foreach (float a in new[] { 0f, 90f, 180f, 315f })
                S(SpawnSpotType.Interactable, Plateau + Dir(a) * 16f);
            foreach (float a in new[] { 60f, 200f, 300f })
                S(SpawnSpotType.Interactable, Grotto + Dir(a) * 8f);
            foreach (float a in new[] { 0f, 120f, 240f })
                S(SpawnSpotType.Interactable, Mushrooms + Dir(a) * 7f);
            S(SpawnSpotType.Interactable, Spawn + Dir(45f) * 18f);
            S(SpawnSpotType.Interactable, Spire + Dir(200f) * 10f);
            S(SpawnSpotType.Interactable, Spire + Dir(330f) * 10f);
            float length = PolylineLength(Ravine);
            foreach (float f in new[] { 0.2f, 0.35f, 0.55f, 0.75f })
                S(SpawnSpotType.Interactable, PointOnPolyline(Ravine, length * f));
            foreach (var line in Paths)
            {
                float half = PolylineLength(line) * 0.5f;
                var p = PointOnPolyline(line, half) + Perpendicular(Tangent(line, half)) * 4f;
                if (ThicketCenters.All(c => Vector2.Distance(c, p) > 12f))
                    S(SpawnSpotType.Interactable, p);
            }
            return list;
        }

        /// <summary>Corrupted Sylvan secret: altar candidates in remote places, fragments in hiding spots.</summary>
        private static void Secret(Transform level, Terrain terrain)
        {
            var root = new GameObject("Secret");
            root.transform.SetParent(level, false);
            var secret = root.AddComponent<MapSecret>();
            secret.bossCard = AssetDatabase.LoadAssetAtPath<SpawnCard>("Assets/_Project/Configs/Enemies/SpawnCard_Secret_CorruptedSylvan.asset");

            void S(SpawnSpotType type, Vector3 position, string name)
            {
                var go = new GameObject(name);
                go.transform.SetParent(root.transform, false);
                go.transform.position = position;
                var so = new SerializedObject(go.AddComponent<SpawnSpot>());
                so.FindProperty("type").intValue = (int)type;
                so.ApplyModifiedPropertiesWithoutUndo();
            }

            S(SpawnSpotType.SecretAltar, OnGround(terrain, Grotto + Dir(250f) * 9f), "AltarSpot_Grotto");
            S(SpawnSpotType.SecretAltar, OnGround(terrain, Plateau + Dir(45f) * 14f), "AltarSpot_Plateau");
            S(SpawnSpotType.SecretAltar, OnGround(terrain, Mushrooms + Dir(160f) * 4f), "AltarSpot_Glade");

            float length = PolylineLength(Ravine);
            var fragments = new (Vector2 p, string name)[]
            {
                (Spire, "Spire_Top"),
                (PointOnPolyline(Ravine, length * 0.42f + 4f), "Ravine_FallenTree"),
                (PointOnPolyline(Ravine, length * 0.9f), "Ravine_East"),
                (Hill + Dir(200f) * 11.5f, "StoneCircle_Behind"),
                (Plateau + Dir(345f) * (RampRadius + RampWidth * 0.5f + 4f), "Plateau_CliffFoot"),
                (Grotto + Dir(90f) * (12f + GrottoShift), "Grotto_Back"),
                (Spawn + Dir(250f) * 16f, "Camp_Rocks"),
                (new Vector2(-88f, -10f), "WestRim"),
                (new Vector2(30f, 86f), "NorthRim"),
                (Mushrooms + Dir(300f) * 15f, "Glade_Edge")
            };
            foreach (var (p, name) in fragments)
                S(SpawnSpotType.SecretFragment, OnGround(terrain, p) + Vector3.up * 0.5f, $"FragmentSpot_{name}");
        }

        private static void Atmosphere()
        {
            RenderSettings.fog = true;
            RenderSettings.fogMode = FogMode.ExponentialSquared;
            RenderSettings.fogColor = S.fogColor;
            RenderSettings.fogDensity = S.fogDensity;
            RenderSettings.ambientMode = UnityEngine.Rendering.AmbientMode.Trilight;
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
                light.shadowStrength = S.sunShadowStrength;
                light.transform.rotation = Quaternion.Euler(S.sunPitch, S.sunYaw, 0f);
                RenderSettings.sun = light;
            }
        }

        private const string DefaultSkyPath = "Assets/AllSkyFree/Overcast Low/AllSky_Overcast4_Low.mat";
        private const string SkyFolder = "Assets/_Project/Scenes/Maps/Map_GrimForest_Sky";

        /// <summary>Copy of the settings skybox (pack material untouched) with the map tint, exposure and rotation.</summary>
        private static Material SkyMaterial()
        {
            var source = S.skybox != null ? S.skybox : AssetDatabase.LoadAssetAtPath<Material>(DefaultSkyPath);
            if (source == null)
            {
                Debug.LogWarning("[Risk of Magic] Grim Forest: no skybox (AllSkyFree missing?), keeping the scene default.");
                return RenderSettings.skybox;
            }
            if (!AssetDatabase.IsValidFolder(SkyFolder))
                AssetDatabase.CreateFolder("Assets/_Project/Scenes/Maps", "Map_GrimForest_Sky");
            string path = SkyFolder + "/M_Sky_GrimForest.mat";
            var material = AssetDatabase.LoadAssetAtPath<Material>(path);
            if (material == null)
            {
                material = new Material(source);
                AssetDatabase.CreateAsset(material, path);
            }
            else
            {
                material.shader = source.shader;
                material.CopyPropertiesFromMaterial(source);
            }
            if (material.HasProperty("_Tint"))
                material.SetColor("_Tint", S.skyTint);
            if (material.HasProperty("_Exposure"))
                material.SetFloat("_Exposure", S.skyExposure);
            if (material.HasProperty("_Rotation"))
                material.SetFloat("_Rotation", S.skyRotation);
            EditorUtility.SetDirty(material);
            return material;
        }

        /// <summary>Will-o'-the-wisps: pale lights drifting between the trees, away from the player camp.</summary>
        private static void Wisps(Transform level, Terrain terrain)
        {
            if (S.wispCount <= 0)
                return;
            var group = Group(level, "Wisps");
            var rng = new Random(S.decorSeed + 77);
            var sparks = AssetDatabase.LoadAssetAtPath<GameObject>("Assets/Hovl Studio/Magic effects pack/Prefabs/Sparks/Sparks flashing green.prefab");
            float extent = RimStart - 8f;
            int placed = 0;
            for (int attempt = 0; attempt < S.wispCount * 10 && placed < S.wispCount; attempt++)
            {
                var p = new Vector2((float)(rng.NextDouble() * 2 - 1) * extent, (float)(rng.NextDouble() * 2 - 1) * extent);
                if (p.magnitude > extent || Vector2.Distance(p, Spawn) < 25f || Steepness(terrain, p) > 30f)
                    continue;
                var wisp = new GameObject($"Wisp_{placed:00}");
                wisp.transform.SetParent(group, false);
                wisp.transform.position = OnGround(terrain, p) + Vector3.up * (1.6f + (float)rng.NextDouble() * 1.8f);
                var light = new GameObject("Glow").AddComponent<Light>();
                light.transform.SetParent(wisp.transform, false);
                light.type = LightType.Point;
                light.color = S.wispColor;
                light.intensity = S.wispIntensity;
                light.range = S.wispRange;
                light.shadows = LightShadows.None;
                if (sparks != null)
                {
                    var fx = (GameObject)PrefabUtility.InstantiatePrefab(sparks, level.gameObject.scene);
                    fx.transform.SetParent(wisp.transform, false);
                    fx.transform.localScale = Vector3.one * 0.35f;
                }
                wisp.AddComponent<HauntedWisp>();
                placed++;
            }
        }

        // ================================================================ Placement helpers

        private static readonly Dictionary<GameObject, Bounds> boundsCache = new();

        private static GameObject Instantiate(Transform parent, GameObject prefab)
        {
            if (prefab == null)
                return null;
            var go = (GameObject)PrefabUtility.InstantiatePrefab(prefab, parent.gameObject.scene);
            go.transform.SetParent(parent, false);
            return go;
        }

        /// <summary>Bounds of the prefab at identity (pivot-relative, unscaled).</summary>
        private static Bounds LocalBounds(GameObject prefab)
        {
            if (boundsCache.TryGetValue(prefab, out var cached))
                return cached;
            var temp = (GameObject)PrefabUtility.InstantiatePrefab(prefab);
            temp.transform.SetPositionAndRotation(Vector3.zero, Quaternion.identity);
            temp.transform.localScale = Vector3.one;
            var renderers = temp.GetComponentsInChildren<Renderer>();
            var bounds = renderers.Length > 0 ? renderers[0].bounds : new Bounds(Vector3.zero, Vector3.one);
            foreach (var renderer in renderers)
                bounds.Encapsulate(renderer.bounds);
            Object.DestroyImmediate(temp);
            if (bounds.size.y < 0.01f)
                bounds.size = new Vector3(bounds.size.x, 1f, bounds.size.z);
            boundsCache[prefab] = bounds;
            return bounds;
        }

        /// <summary>Non-uniform fit to a box size (stepping stones).</summary>
        private static void Fit(GameObject go, Vector3 size)
        {
            var prefab = PrefabUtility.GetCorrespondingObjectFromSource(go) ?? go;
            var b = LocalBounds(prefab).size;
            go.transform.localScale = new Vector3(size.x / Mathf.Max(0.01f, b.x), size.y / Mathf.Max(0.01f, b.y), size.z / Mathf.Max(0.01f, b.z));
        }

        /// <summary>Prefab standing on the terrain at p, scaled to a height; sink = share of the height buried.</summary>
        private static GameObject Place(Transform parent, GameObject prefab, Terrain terrain, Vector2 p, float yaw, float height,
            float sink = 0f, bool colliders = true, bool shadows = true)
        {
            var go = Instantiate(parent, prefab);
            if (go == null)
                return null;
            var bounds = LocalBounds(prefab);
            float scale = height / bounds.size.y;
            go.transform.localScale = Vector3.one * scale;
            go.transform.rotation = Quaternion.Euler(0f, yaw, 0f);
            go.transform.position = OnGround(terrain, p) + Vector3.up * (-bounds.min.y * scale - sink * height);
            if (!colliders)
                foreach (var collider in go.GetComponentsInChildren<Collider>(true))
                    collider.enabled = false;
            if (!shadows)
                foreach (var renderer in go.GetComponentsInChildren<Renderer>(true))
                    renderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            return go;
        }

        private static Vector3 OnGround(Terrain terrain, Vector2 p)
        {
            var position = new Vector3(p.x, 0f, p.y);
            position.y = terrain.SampleHeight(position) + terrain.transform.position.y;
            return position;
        }

        private static float Steepness(Terrain terrain, Vector2 p)
        {
            var local = new Vector2(p.x + TerrainSize * 0.5f, p.y + TerrainSize * 0.5f) / TerrainSize;
            return terrain.terrainData.GetSteepness(Mathf.Clamp01(local.x), Mathf.Clamp01(local.y));
        }

        private static Transform Group(Transform parent, string name)
        {
            var go = new GameObject(name);
            go.transform.SetParent(parent, false);
            return go.transform;
        }

        private static void Variants(Transform parent, string name, bool allowNone, params Action<Transform>[] options)
        {
            var group = Group(parent, name);
            var variant = group.gameObject.AddComponent<LayoutVariantGroup>();
            if (allowNone)
            {
                var so = new SerializedObject(variant);
                so.FindProperty("allowNone").boolValue = true;
                so.ApplyModifiedPropertiesWithoutUndo();
            }
            for (int i = 0; i < options.Length; i++)
                options[i](Group(group, $"Option{(char)('A' + i)}"));
        }

        private static GameObject Pick(Random rng, GameObject[] options, int index = -1)
        {
            if (options == null || options.Length == 0)
                return null;
            return options[index >= 0 ? index % options.Length : rng.Next(options.Length)];
        }

        // ================================================================ Math

        private static Vector2 Dir(float degrees) => new(Mathf.Cos(degrees * Mathf.Deg2Rad), Mathf.Sin(degrees * Mathf.Deg2Rad));

        private static Vector2 Perpendicular(Vector2 v) => new Vector2(-v.y, v.x).normalized;

        private static float Range(Random rng, float min, float max) => min + (float)rng.NextDouble() * (max - min);

        /// <summary>0 below edge0, 1 above edge1, smooth in between.</summary>
        private static float Smooth(float edge0, float edge1, float value)
        {
            float t = Mathf.Clamp01((value - edge0) / (edge1 - edge0));
            return t * t * (3f - 2f * t);
        }

        private static float Fbm(float x, float z)
        {
            float sum = 0f, amplitude = 0.5f, frequency = 1f;
            for (int i = 0; i < 4; i++)
            {
                sum += amplitude * (Mathf.PerlinNoise(x * frequency, z * frequency) * 2f - 1f);
                amplitude *= 0.5f;
                frequency *= 2f;
            }
            return sum;
        }

        /// <summary>Position of p along a → b (0..1, unclamped) and its distance to the line.</summary>
        private static float Project(Vector2 p, Vector2 a, Vector2 b, out float lateral)
        {
            Vector2 ab = b - a;
            float t = Vector2.Dot(p - a, ab) / ab.sqrMagnitude;
            lateral = Vector2.Distance(p, a + ab * t);
            return t;
        }

        private static float DistanceToPolyline(Vector2 p, Vector2[] line)
        {
            float best = float.MaxValue;
            for (int i = 0; i < line.Length - 1; i++)
            {
                float t = Mathf.Clamp01(Project(p, line[i], line[i + 1], out _));
                best = Mathf.Min(best, Vector2.Distance(p, Vector2.Lerp(line[i], line[i + 1], t)));
            }
            return best;
        }

        private static float PolylineLength(Vector2[] line)
        {
            float length = 0f;
            for (int i = 0; i < line.Length - 1; i++)
                length += Vector2.Distance(line[i], line[i + 1]);
            return length;
        }

        private static Vector2 PointOnPolyline(Vector2[] line, float distance)
        {
            for (int i = 0; i < line.Length - 1; i++)
            {
                float segment = Vector2.Distance(line[i], line[i + 1]);
                if (distance <= segment)
                    return Vector2.Lerp(line[i], line[i + 1], distance / segment);
                distance -= segment;
            }
            return line[^1];
        }

        private static Vector2 Tangent(Vector2[] line, float distance)
        {
            for (int i = 0; i < line.Length - 1; i++)
            {
                float segment = Vector2.Distance(line[i], line[i + 1]);
                if (distance <= segment)
                    return (line[i + 1] - line[i]).normalized;
                distance -= segment;
            }
            return (line[^1] - line[^2]).normalized;
        }
    }
}
