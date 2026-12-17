using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using RiskOfMagic.Maps;
using RiskOfMagic.Run;
using RiskOfMagic.Run.Sanctum;
using RiskOfMagic.Run.Secrets;
using Unity.AI.Navigation;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;
using static RiskOfMagic.Editor.MapGeometry;
using Object = UnityEngine.Object;
using Random = System.Random;

namespace RiskOfMagic.Editor
{
    /// <summary>
    /// Tools → Risk of Magic → Maps → Generate Chaos Sanctum Map: Map_ChaosSanctum, the final stage, a long descent into a
    /// Dantesque hell over a lake of fire, south to north: the Gate of Hell (spawns), the Gulf of the Damned (blood-fire
    /// river, cliffs, hanging cages, east bank terraces), the City of Dis (red-hot iron walls, burning tombs, three-level
    /// citadel), the Infernal Forges (three terraces: chimneys, cranes, great furnace), the Floating Archipelago (islands at
    /// different heights linked by bridges, floating rocks forming and breaking shortcuts), the Forecourt closed by three magic
    /// barriers, and the circular arena of the Sanctuary ringed by giant pylons. Each barrier stands while its chaos altar
    /// (one of three sites in its zone, picked per stage) is not destroyed. Deterministic; tuned in Map Generators.
    /// </summary>
    public static class ChaosSanctumMapGenerator
    {
        public const string SceneName = "Map_ChaosSanctum";
        private const string Label = "Chaos Sanctum map";

        /// <summary>Tuning (Configs/Maps/ChaosSanctumMapSettings.asset, window Tools → Risk of Magic → Maps → Map Generators).</summary>
        private static ChaosSanctumMapSettings S => settings != null ? settings : settings = ChaosSanctumMapSettings.Load();
        private static ChaosSanctumMapSettings settings;

        // Terrain: 760 m square centered on the origin; the map runs along z (south → north).
        private const float TerrainSize = 760f, TerrainHeight = 90f;
        private const int Resolution = 1025;

        /// <summary>Length of the Infernal Forges, between the City of Dis and the archipelago: everything north of it is pushed by this.</summary>
        private const float F = 120f;
        private const float Ground = 10f, LavaY = 4f, Floor = 1.5f;

        // ---------------------------------------------------------------- Layout

        private enum ShapeKind { Rect, Circle }

        private readonly struct Land
        {
            public readonly ShapeKind Kind;
            public readonly Rect Area;
            public readonly Vector2 Center;
            public readonly float Radius, Height;

            private Land(ShapeKind kind, Rect area, Vector2 center, float radius, float height)
            {
                Kind = kind;
                Area = area;
                Center = center;
                Radius = radius;
                Height = height;
            }

            public static Land Box(float x0, float z0, float x1, float z1, float height) => new(ShapeKind.Rect, Rect.MinMaxRect(x0, z0, x1, z1), default, 0f, height);
            public static Land Disc(float x, float z, float radius, float height) => new(ShapeKind.Circle, default, new Vector2(x, z), radius, height);

            /// <summary>0 inside, distance to the edge outside.</summary>
            public float Distance(Vector2 p) => Kind == ShapeKind.Rect ? RectDistance(p, Area) : Mathf.Max(0f, Vector2.Distance(p, Center) - Radius);
        }

        // Zones.
        private static readonly Land Gate = Land.Box(-32f, -250f, 32f, -196f, Ground);
        private static readonly Land GulfWest = Land.Box(-44f, -196f, -10f, -104f, Ground);
        private static readonly Land GulfEast = Land.Box(10f, -196f, 44f, -104f, Ground);
        private static readonly Land Ledge = Land.Box(-44f, -184f, -31f, -152f, Ground + 8f);
        private static readonly Land RiverIsle = Land.Disc(0f, -150f, 6f, Ground - 1f);
        // East bank terraces of the Gulf (+4 / +8 / +12), climbed by ramps; the top one holds an altar site.
        private static readonly Land Terrace1 = Land.Box(28f, -190f, 44f, -166f, Ground + 4f);
        private static readonly Land Terrace2 = Land.Box(32f, -166f, 44f, -142f, Ground + 8f);
        private static readonly Land Terrace3 = Land.Box(28f, -142f, 44f, -114f, Ground + 12f);
        private static readonly (Vector3 a, Vector3 b, float width)[] TerraceRamps =
        {
            (new Vector3(19.5f, Ground, -186f), new Vector3(28.5f, Ground + 4f, -186f), 5f),
            (new Vector3(38f, Ground + 4f, -175f), new Vector3(38f, Ground + 8f, -165.5f), 5f),
            (new Vector3(38f, Ground + 8f, -151f), new Vector3(38f, Ground + 12f, -141.5f), 5f)
        };
        private static readonly Land City = Land.Box(-46f, -104f, 46f, 0f, Ground);
        private static readonly Rect Citadel = Rect.MinMaxRect(-16f, -36f, 16f, -8f);
        private const float CitadelTop = Ground + 4f;   // level 1: the mound
        private const float CitadelMid = Ground + 10f;  // level 2: the keep
        private const float CitadelCrown = Ground + 16f; // level 3: the crown (altar site)

        // Infernal Forges: three terraces climbing north, from the City of Dis to the bridge of the archipelago.
        private static readonly Land ForgeLow = Land.Box(-40f, 14f, 40f, 52f, Ground);
        private static readonly Land ForgeMid = Land.Box(-40f, 52f, 40f, 84f, Ground + 6f);
        private static readonly Land ForgeTop = Land.Box(-26f, 84f, 26f, 112f, Ground + 12f);
        // Floating archipelago, islands at different heights.
        private static readonly Land I1 = Land.Disc(-16f, 18f + F, 10f, Ground + 6f);
        private static readonly Land I2 = Land.Disc(-36f, 42f + F, 9f, Ground + 9f);
        private static readonly Land I3 = Land.Disc(6f, 46f + F, 11f, Ground + 4f);
        private static readonly Land I4 = Land.Disc(34f, 30f + F, 9f, Ground + 8f);
        private static readonly Land I5 = Land.Disc(24f, 70f + F, 10f, Ground + 6f);
        private static readonly Land I6 = Land.Disc(-12f, 76f + F, 10f, Ground + 3f);
        private static readonly Land Islet = Land.Disc(46f, 84f + F, 5f, Ground + 10f);
        private static readonly Land Forecourt = Land.Box(-13f, 90f + F, 13f, 132f + F, Ground);
        private static readonly Land Approach = Land.Box(-7f, 130f + F, 7f, 136f + F, Ground);
        private static readonly Vector2 ArenaCenter = new(0f, 182f + F);
        private const float ArenaRadius = 50f, MoatRadius = 57f;
        private static readonly Land Arena = Land.Disc(ArenaCenter.x, ArenaCenter.y, ArenaRadius, Ground);

        private static readonly Land[] Lands =
        {
            Gate, GulfWest, GulfEast, Ledge, RiverIsle, Terrace1, Terrace2, Terrace3, City, ForgeLow, ForgeMid, ForgeTop,
            I1, I2, I3, I4, I5, I6, Islet, Forecourt, Approach, Arena
        };

        /// <summary>Top of the highest land under p (nearest land when over the abyss).</summary>
        private static float LandTop(Vector2 p)
        {
            float best = float.MinValue, nearest = float.MaxValue, nearestTop = Ground;
            foreach (var land in Lands)
            {
                float d = land.Distance(p);
                if (d <= 0.01f)
                    best = Mathf.Max(best, land.Height);
                else if (d < nearest)
                {
                    nearest = d;
                    nearestTop = land.Height;
                }
            }
            return best > float.MinValue ? best : nearestTop;
        }

        private static Vector3 OnLand(Vector2 p) => Flat(p, LandTop(p));
        private static readonly Land[] Islands = { I1, I2, I3, I4, I5, I6 };

        /// <summary>Barriers across the forecourt (z), index = altar zone: 0 Gulf, 1 City of Dis, 2 Archipelago.</summary>
        private static readonly float[] BarrierZ = { 100f + F, 111f + F, 122f + F };
        private static readonly Color[] BarrierColors = { new(1f, 0.12f, 0.08f), new(1f, 0.5f, 0.08f), new(0.65f, 0.2f, 1f) };

        /// <summary>Altar sites per barrier: position, yaws of the ring's openings (the ways in), ring radius.</summary>
        private static readonly (Vector3 p, float[] open, float radius)[][] AltarSites =
        {
            new[]
            {
                (new Vector3(-38f, Ground + 8f, -170f), new[] { 0f }, 6f),          // high ledge, reached by the ramp
                (new Vector3(0f, Ground - 1f, -150f), new[] { 90f, 270f }, 5.5f),   // isle in the river, bridges both sides
                (new Vector3(37f, Ground + 12f, -126f), new[] { 180f }, 6f)         // top terrace of the east bank
            },
            new[]
            {
                (new Vector3(0f, CitadelCrown, -24f), new[] { 118f }, 5.5f),        // crown of the citadel, way in from the east ramp
                (new Vector3(-32f, Ground, -62f), new[] { 90f }, 8f),
                (new Vector3(32f, Ground, -42f), new[] { 270f }, 8f),
                (new Vector3(4f, Ground + 12f, 95f), new[] { 180f }, 7f)            // Infernal Forges, before the great furnace
            },
            new[]
            {
                (new Vector3(-37f, Ground + 9f, 43f + F), new[] { 139f, 41f }, 7.5f),     // I2: bridges to I1 and (variant) I6
                (new Vector3(35f, Ground + 8f, 31f + F), new[] { 288f, 8f, 205f }, 7.5f), // I4: bridge to I3, rock paths
                (new Vector3(-12f, Ground + 3f, 78f + F), new[] { 103f, 40f, 217f }, 8f)  // I6: bridges to I5, forecourt, I2
            }
        };

        /// <summary>Fixed island bridges (always), plus an optional one.</summary>
        private static readonly (Vector2 a, Vector2 b)[] FixedBridges =
        {
            (new Vector2(-16f, 111.5f), new Vector2(-16f, 129f)),     // Forges (top terrace) → I1
            (new Vector2(-22f, 25f + F), new Vector2(-30f, 35f + F)), // I1 → I2
            (new Vector2(-9f, 24f + F), new Vector2(1f, 39f + F)),    // I1 → I3
            (new Vector2(15f, 42f + F), new Vector2(26f, 34f + F)),   // I3 → I4
            (new Vector2(11f, 54f + F), new Vector2(19f, 63f + F)),   // I3 → I5
            (new Vector2(15f, 72f + F), new Vector2(-3f, 76f + F)),   // I5 → I6
            (new Vector2(-7f, 84f + F), new Vector2(-4f, 91f + F))    // I6 → Forecourt
        };
        private static readonly (Vector2 a, Vector2 b) ExtraBridge = (new Vector2(-31f, 50f + F), new Vector2(-18f, 70f + F)); // I2 → I6

        /// <summary>Floating rock shortcuts (players only): (from, to).</summary>
        private static readonly (Vector2 a, Vector2 b)[] RockPaths =
        {
            (new Vector2(23f, 109f), new Vector2(31f, 141.5f)),        // Forges top → I4
            (new Vector2(36f, 38f + F), new Vector2(27f, 62f + F)),  // I4 → I5
            (new Vector2(32f, 74f + F), new Vector2(43f, 82f + F))   // I5 → treasure islet
        };

        // Player spawn sites (Gate of Hell), facing north.
        private static readonly Vector2[] SpawnSites = { new(-16f, -234f), new(16f, -234f), new(0f, -222f) };

        [MenuItem("Tools/Risk of Magic/Maps/Generate Chaos Sanctum Map")]
        public static void Generate()
        {
            if (!MapTools.PrefabsReady(out _, out _, out _, out _))
            {
                EditorUtility.DisplayDialog("Chaos Sanctum", "Run Tools → Risk of Magic → Build Prototype Scene first (prefabs missing).", "OK");
                return;
            }
            if (!EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo())
                return;
            if (File.Exists(MapTools.ScenePathFor(SceneName)) && !EditorUtility.DisplayDialog("Sanctuaire du Chaos",
                    $"{SceneName} existe déjà : la régénérer (le level design fait à la main dans cette scène sera perdu) ?", "Régénérer", "Annuler"))
                return;
            GenerateNow();
            EditorSceneManager.OpenScene(MapTools.ScenePathFor(SceneName));
        }

        /// <summary>Generates Map_ChaosSanctum with the current settings (no confirmation); returns the scene path.</summary>
        internal static string GenerateNow() => MapTools.CreateMapScene(Spec());

        /// <summary>Sanctuary at the arena center: every spawn and spot must walk there (barriers are not in the NavMesh).</summary>
        internal static Vector3 ValidationReference => Flat(ArenaCenter, Ground + 0.5f) * S.mapScale;

        internal static MapTools.MapSpec Spec()
        {
            settings = null; // reload the asset
            var spec = new MapTools.MapSpec
            {
                SceneName = SceneName,
                Scale = S.mapScale,
                BoundsCenter = new Vector3(0f, 26f, -8f + F * 0.5f),
                BoundsSize = new Vector3(120f, 50f, 490f + F),
                BuildLevel = Build,
                Atmosphere = _ => Atmosphere()
            };
            foreach (var p in SpawnSites)
                spec.PlayerSpawnSites.Add(new MapTools.SpawnSite(p.x, p.y, 0f));
            return spec;
        }

        // ================================================================ Build

        private static Materials mat;
        private static Terrain terrain;
        private static Random variantRng;

        private sealed class Materials
        {
            public Material Basalt, Obsidian, Iron, Bone, Flesh, Flame, Ember, Lava, Gold, Chain;
            public Material[] Barrier;
        }

        private static void Build(Transform level)
        {
            var rng = new Random(S.seed);
            variantRng = new Random(S.seed + 1);
            Begin("ChaosSanctum", "Sanctum");
            mat = CreateMaterials();
            terrain = CreateTerrain(level);

            LakeOfFire(level);
            var walkable = Group(level, "Walkable");
            GateOfHell(level, rng);
            Gulf(level, walkable, rng);
            CityOfDis(level, walkable, rng);
            InfernalForges(level, walkable, rng);
            Archipelago(level, walkable, rng);
            ForecourtAndBarriers(level, walkable);
            ArenaOfTheSanctuary(level, walkable, rng);
            AltarSiteRings(level);
            Spikes(level, rng);
            DriftingDebris(level, rng);
            Embers(level);
            Spots(level);
            Secret(level);
            AssetDatabase.SaveAssets();
        }

        // ================================================================ Terrain

        private static float LandDistance(Vector2 p) => Lands.Min(l => l.Distance(p));

        private static float Height(float x, float z)
        {
            var p = new Vector2(x, z);
            float h = Floor;
            foreach (var land in Lands)
            {
                float d = land.Distance(p);
                if (d > S.cliffWidth + 1f)
                    continue;
                float k = Smooth(0f, S.cliffWidth, d);
                float top = land.Height + S.groundRoughness * (Mathf.PerlinNoise(x * 0.09f + 3f, z * 0.09f + 7f) - 0.5f) * (land.Kind == ShapeKind.Circle ? 0.6f : 1f);
                h = Mathf.Max(h, Mathf.Lerp(top, Floor, k) + k * (1f - k) * 3f * (Mathf.PerlinNoise(x * 0.3f, z * 0.3f) - 0.5f));
            }
            // Citadel mound in the City of Dis.
            float citadel = RectDistance(p, Citadel);
            if (citadel < 2f)
                h = Mathf.Max(h, Mathf.Lerp(CitadelTop, Ground, Smooth(0f, 2f, citadel)));

            // Walls of hell: rock faces along the sides, behind the gate and around the arena.
            float side = S.wallHeight * Smooth(58f, 74f, Mathf.Abs(x));
            float south = S.wallHeight * Smooth(-246f, -258f, z);
            float arena = z > 140f + F ? S.wallHeight * Smooth(MoatRadius + 3f, MoatRadius + 16f, Vector2.Distance(p, ArenaCenter)) * Smooth(140f + F, 160f + F, z) : 0f;
            float wall = Mathf.Max(side, Mathf.Max(south, arena));
            if (wall > 0.5f)
                wall += wall / S.wallHeight * 10f * (Mathf.PerlinNoise(x * 0.05f + 11f, z * 0.05f) - 0.5f);
            h = Mathf.Max(h, Floor + wall);
            return h;
        }

        private static Terrain CreateTerrain(Transform level)
        {
            var layers = new[]
            {
                TerrainLayerAsset(SceneName, "Ash", new Color(0.2f, 0.16f, 0.15f), new Color(0.12f, 0.09f, 0.09f), 6f),
                TerrainLayerAsset(SceneName, "Basalt", new Color(0.13f, 0.08f, 0.08f), new Color(0.06f, 0.04f, 0.04f), 8f),
                TerrainLayerAsset(SceneName, "Scorch", new Color(0.42f, 0.1f, 0.04f), new Color(0.2f, 0.05f, 0.03f), 5f)
            };
            return BuildTerrain(level, SceneName, TerrainSize, TerrainHeight, Resolution, Height, layers, (data, maps, zi, xi, u, v) =>
            {
                float x = -TerrainSize * 0.5f + u * TerrainSize, z = -TerrainSize * 0.5f + v * TerrainSize;
                float h = data.GetInterpolatedHeight(u, v);
                float rock = Smooth(28f, 40f, data.GetSteepness(u, v));
                float scorch = (1f - Smooth(LavaY + 2f, LavaY + 6f, h)) * (1f - rock);
                scorch = Mathf.Max(scorch, 0.4f * Smooth(0.55f, 0.75f, Mathf.PerlinNoise(x * 0.05f + 17f, z * 0.05f + 3f)) * (1f - rock));
                maps[zi, xi, 0] = Mathf.Max(0f, 1f - rock - scorch);
                maps[zi, xi, 1] = rock;
                maps[zi, xi, 2] = scorch;
            });
        }

        private static Vector3 OnGround(float x, float z) => OnTerrain(terrain, x, z);

        // ================================================================ Lake of fire

        private static void LakeOfFire(Transform level)
        {
            var root = Group(level, "LakeOfFire");
            var plane = new GameObject("LavaPlane");
            plane.transform.SetParent(root, false);
            plane.transform.position = new Vector3(0f, LavaY, 0f);
            plane.AddComponent<MeshFilter>().sharedMesh = QuadMesh("LavaQuad", TerrainSize, TerrainSize / 12f);
            var renderer = plane.AddComponent<MeshRenderer>();
            renderer.sharedMaterial = mat.Lava;
            renderer.shadowCastingMode = ShadowCastingMode.Off;
            var scroll = plane.AddComponent<TextureScroll>();
            var scrollSo = new SerializedObject(scroll);
            scrollSo.FindProperty("speed").vector2Value = new Vector2(0.004f, 0.01f);
            scrollSo.ApplyModifiedPropertiesWithoutUndo();
            var surface = plane.AddComponent<LavaSurface>();
            var so = new SerializedObject(surface);
            so.FindProperty("halfExtents").vector2Value = new Vector2(TerrainSize * 0.5f, TerrainSize * 0.5f);
            so.ApplyModifiedPropertiesWithoutUndo();
            NoNavMeshBelow(root, LavaY + 0.8f, TerrainSize + 40f);

            // Glow along the shores.
            var glow = Group(level, "LavaGlow");
            var shore = new Random(S.seed + 7);
            int placed = 0;
            for (int attempt = 0; attempt < 4000 && placed < 90; attempt++)
            {
                var p = new Vector2(Range(shore, -56f, 56f), Range(shore, -240f, 245f + F));
                float d = LandDistance(p);
                if (d < 4f || d > 12f)
                    continue;
                PointLight(glow, Flat(p, LavaY + 2.5f), new Color(1f, 0.32f, 0.08f), 20f, 3.5f * S.lavaGlow);
                placed++;
            }
        }

        // ================================================================ Gate of Hell

        private static void GateOfHell(Transform level, Random rng)
        {
            var root = Group(level, "GateOfHell");
            NotWalkable(root.gameObject);
            const float z = -214f;
            // The great arch: two horned pillars and a lintel bearing the burning inscription.
            foreach (float s in new[] { -1f, 1f })
            {
                Box(root, "ArchPillar", new Vector3(s * 11f, Ground + 9f, z), new Vector3(4f, 18f, 4f), mat.Obsidian);
                Visual(root, "Horn", new Vector3(s * 12.5f, Ground + 20.5f, z), new Vector3(1f, 6f, 1f), mat.Bone, Quaternion.Euler(0f, 0f, -s * 28f));
                Brazier(root, new Vector3(s * 6f, Ground, z - 6f), 16f);
            }
            Box(root, "Lintel", new Vector3(0f, Ground + 17.5f, z), new Vector3(26f, 3f, 4.4f), mat.Obsidian);
            Visual(root, "Inscription", new Vector3(0f, Ground + 17.5f, z - 2.25f), new Vector3(18f, 1f, 0.1f), mat.Ember, Quaternion.identity)
                .GetComponent<Renderer>().shadowCastingMode = ShadowCastingMode.Off;
            PointLight(root, new Vector3(0f, Ground + 15f, z - 4f), new Color(1f, 0.35f, 0.1f), 24f, 4f);
            // Damned souls kneeling before the gate.
            for (int i = 0; i < Mathf.Min(S.damned, 4); i++)
            {
                float dx = Range(rng, 12f, 28f) * (i % 2 == 0 ? -1f : 1f); // on the banks, not before the river
                Damned(root, OnGround(dx, Range(rng, -208f, -200f)), Range(rng, -30f, 30f), rng);
            }
        }

        // ================================================================ Gulf of the Damned

        private static void Gulf(Transform level, Transform walkable, Random rng)
        {
            // West ledge ramp (to the high altar site).
            Ramp(walkable, "LedgeRamp", new Vector3(-37.5f, Ground, -128f), new Vector3(-37.5f, Ground + 8f, -151f), 5f, mat.Basalt);
            var piers = Group(level, "LedgeRamp_Piers");
            NotWalkable(piers.gameObject);
            for (float t = 0.3f; t < 0.95f; t += 0.3f)
            {
                var p = Vector3.Lerp(new Vector3(-37.5f, Ground, -128f), new Vector3(-37.5f, Ground + 8f, -151f), t);
                Box(piers, "Pier", new Vector3(p.x, (Ground - 1f + p.y - 0.8f) * 0.5f, p.z), new Vector3(4.4f, p.y - 0.8f - Ground + 1f, 1.6f), mat.Basalt);
            }

            // Bridges over the river: one of the two main ones may be down; the isle is always reachable.
            Variants(walkable, "GulfBridges", false,
                option => { StoneBridge(option, level, -172f); StoneBridge(option, level, -126f); },
                When(S.brokenGulfBridge, option => { StoneBridge(option, level, -172f); BrokenBridge(option, -126f); }),
                When(S.brokenGulfBridge, option => { BrokenBridge(option, -172f); StoneBridge(option, level, -126f); }));
            // East bank terraces: ramps of basalt cut into the cliffs, braziers at the top of each flight.
            var terraceDeco = Group(level, "TerraceDeco");
            NotWalkable(terraceDeco.gameObject);
            int flight = 0;
            foreach (var (a, b, width) in TerraceRamps)
            {
                Ramp(walkable, $"TerraceRamp_{flight++}", a, b, width, mat.Basalt);
                var dir = (b - a).normalized;
                var side = Vector3.Cross(Vector3.up, new Vector3(dir.x, 0f, dir.z).normalized);
                Brazier(terraceDeco, b + new Vector3(dir.x, 0f, dir.z) * 1.5f + side * (width * 0.5f + 0.8f), 14f);
            }
            // Watch post on the top terrace, seen from the river.
            Box(terraceDeco, "WatchSpire", new Vector3(42f, Ground + 12f + 7f, -117f), new Vector3(2.4f, 14f, 2.4f), mat.Obsidian);
            Visual(terraceDeco, "WatchFire", new Vector3(42f, Ground + 12f + 15f, -117f), new Vector3(1.8f, 1.8f, 1.8f), mat.Flame, Quaternion.Euler(45f, 45f, 0f))
                .GetComponent<Renderer>().shadowCastingMode = ShadowCastingMode.Off;
            PointLight(terraceDeco, new Vector3(42f, Ground + 12f + 16f, -119f), new Color(1f, 0.4f, 0.12f), 26f, 4f);

            StoneSpan(walkable, level, "IsleBridge_W", new Vector3(-10.5f, Ground, -150f), new Vector3(-5f, Ground - 1f, -150f), 4f);
            StoneSpan(walkable, level, "IsleBridge_E", new Vector3(5f, Ground - 1f, -150f), new Vector3(10.5f, Ground, -150f), 4f);

            // Hanging cages of the damned over the river, chains rising into the smoke.
            var cages = Group(level, "Cages");
            NotWalkable(cages.gameObject);
            for (int i = 0; i < S.cages; i++)
            {
                var p = new Vector3(Range(rng, -8f, 8f), Range(rng, Ground + 4f, Ground + 12f), Range(rng, -190f, -108f));
                if (Mathf.Abs(p.z + 172f) < 5f || Mathf.Abs(p.z + 126f) < 5f || Mathf.Abs(p.z + 150f) < 8f)
                    continue;
                Cage(cages, p, rng);
            }

            // Damned statues on the banks, braziers at the bridgeheads.
            var deco = Group(level, "GulfDeco");
            NotWalkable(deco.gameObject);
            for (int i = 0; i < S.damned / 2; i++)
            {
                float x = rng.NextDouble() < 0.5 ? Range(rng, -42f, -16f) : Range(rng, 16f, 42f);
                var p = new Vector2(x, Range(rng, -190f, -110f));
                if (NearSpot(p, 6f) || NearTerraceRamp(p, 4f))
                    continue;
                Damned(deco, OnGround(p.x, p.y), Range(rng, 0f, 360f), rng);
            }
            foreach (float z in new[] { -172f, -126f })
                foreach (float s in new[] { -1f, 1f })
                    Brazier(deco, OnGround(s * 13f, z - 4.5f), 14f);
        }

        private static bool NearTerraceRamp(Vector2 p, float margin)
            => TerraceRamps.Any(t => DistanceToSegment(p, new Vector2(t.a.x, t.a.z), new Vector2(t.b.x, t.b.z)) < t.width * 0.5f + margin);

        private static void StoneBridge(Transform walkable, Transform level, float z)
            => StoneSpan(walkable, level, $"Bridge_{-z:0}", new Vector3(-12f, Ground, z), new Vector3(12f, Ground, z), 6f);

        private static void StoneSpan(Transform walkable, Transform level, string name, Vector3 from, Vector3 to, float width)
        {
            var deck = Ramp(walkable, name, from, to, width, mat.Obsidian);
            var deco = Group(walkable, name + "_Deco");
            NotWalkable(deco.gameObject);
            Vector3 dir = to - from;
            var flat = new Vector3(dir.x, 0f, dir.z);
            var side = Vector3.Cross(Vector3.up, flat.normalized);
            foreach (float s in new[] { -1f, 1f })
            {
                var parapet = Box(deco, "Parapet", (from + to) * 0.5f + side * (s * (width * 0.5f + 0.25f)) + Vector3.up * 0.5f,
                    new Vector3(0.5f, 1f, dir.magnitude), mat.Iron);
                parapet.transform.rotation = deck.transform.rotation;
            }
            var mid = (from + to) * 0.5f;
            Box(deco, "Pier", new Vector3(mid.x, (mid.y - 0.8f + Floor - 1f) * 0.5f, mid.z), new Vector3(width - 0.6f, mid.y - 0.8f - Floor + 1f, 2.4f), mat.Obsidian, YawOf(flat));
        }

        private static void BrokenBridge(Transform parent, float z)
        {
            var root = Group(parent, $"BrokenBridge_{-z:0}");
            Ramp(root, "Stub_W", new Vector3(-12f, Ground, z), new Vector3(-6.5f, Ground, z), 6f, mat.Obsidian);
            Ramp(root, "Stub_E", new Vector3(6.5f, Ground, z), new Vector3(12f, Ground, z), 6f, mat.Obsidian);
            var debris = Group(root, "Debris");
            NotWalkable(debris.gameObject);
            Visual(debris, "Fallen", new Vector3(0f, LavaY + 0.2f, z + 1f), new Vector3(10f, 0.8f, 5f), mat.Obsidian, Quaternion.Euler(8f, 12f, -6f));
        }

        private static void Cage(Transform parent, Vector3 p, Random rng)
        {
            var cage = Group(parent, "Cage");
            cage.position = p;
            const float w = 1.6f, h = 2.4f;
            for (int i = 0; i < 8; i++)
            {
                var offset = Polar(w * 0.5f, i * 45f);
                Visual(cage, "Bar", p + offset, new Vector3(0.08f, h, 0.08f), mat.Iron, Quaternion.identity);
            }
            Visual(cage, "Bottom", p - Vector3.up * (h * 0.5f), new Vector3(w, 0.1f, w), mat.Iron, Quaternion.identity);
            Visual(cage, "Top", p + Vector3.up * (h * 0.5f), new Vector3(w, 0.1f, w), mat.Iron, Quaternion.identity);
            float chain = 40f - p.y;
            Visual(cage, "Chain", p + Vector3.up * (h * 0.5f + chain * 0.5f), new Vector3(0.1f, chain, 0.1f), mat.Chain, Quaternion.identity);
            if (rng.NextDouble() < 0.6)
                Visual(cage, "Prisoner", p - Vector3.up * 0.3f, new Vector3(0.45f, 1.4f, 0.35f), mat.Bone, Quaternion.Euler(Range(rng, -15f, 15f), Range(rng, 0f, 360f), 0f));
            cage.rotation = Quaternion.Euler(0f, Range(rng, 0f, 90f), Range(rng, -4f, 4f));
        }

        private static void Damned(Transform parent, Vector3 p, float yaw, Random rng)
        {
            var figure = Group(parent, "Damned");
            figure.SetPositionAndRotation(p, Quaternion.Euler(0f, yaw, 0f));
            float twist = Range(rng, -25f, 25f);
            var body = Box(figure, "Body", p + Vector3.up * 0.9f, new Vector3(0.7f, 1.4f, 0.5f), mat.Flesh, yaw);
            body.transform.rotation = Quaternion.Euler(Range(rng, 20f, 45f), yaw, twist);
            Visual(figure, "Head", p + Vector3.up * 1.7f + body.transform.forward * 0.35f, new Vector3(0.4f, 0.45f, 0.4f), mat.Flesh, body.transform.rotation);
            foreach (float s in new[] { -1f, 1f })
                Visual(figure, "Arm", p + Vector3.up * 1.5f + body.transform.right * (s * 0.45f), new Vector3(0.18f, 1.2f, 0.18f), mat.Flesh,
                    Quaternion.Euler(Range(rng, -160f, -120f), yaw, s * Range(rng, 10f, 35f))); // raised in despair
        }

        // ================================================================ City of Dis

        private static readonly Rect[] Houses =
        {
            Rect.MinMaxRect(-42f, -96f, -30f, -86f), Rect.MinMaxRect(-24f, -96f, -12f, -88f), Rect.MinMaxRect(12f, -96f, 26f, -88f), Rect.MinMaxRect(30f, -96f, 42f, -84f),
            Rect.MinMaxRect(-42f, -78f, -36f, -66f), Rect.MinMaxRect(-22f, -78f, -10f, -66f), Rect.MinMaxRect(10f, -78f, 24f, -68f), Rect.MinMaxRect(36f, -76f, 42f, -60f),
            Rect.MinMaxRect(-42f, -52f, -34f, -40f), Rect.MinMaxRect(-24f, -52f, -16f, -40f), Rect.MinMaxRect(16f, -56f, 24f, -46f), Rect.MinMaxRect(38f, -54f, 42f, -30f),
            Rect.MinMaxRect(-42f, -26f, -32f, -10f), Rect.MinMaxRect(20f, -26f, 28f, -14f), Rect.MinMaxRect(36f, -22f, 42f, -4f), Rect.MinMaxRect(-28f, -8f, -20f, -2f)
        };

        private static void CityOfDis(Transform level, Transform walkable, Random rng)
        {
            var walls = Group(level, "CityWalls");
            NotWalkable(walls.gameObject);
            // Red-hot iron rampart with a gate, towers at the corners.
            const float zWall = -101f, wallH = 11f;
            WallX(walls, zWall, -46f, -6f, wallH);
            WallX(walls, zWall, 6f, 46f, wallH);
            foreach (float s in new[] { -1f, 1f })
            {
                Box(walls, "GateTower", new Vector3(s * 8f, Ground + wallH * 0.75f, zWall), new Vector3(4f, wallH * 1.5f, 4f), mat.Iron);
                Visual(walls, "TowerFire", new Vector3(s * 8f, Ground + wallH * 1.5f + 0.8f, zWall), new Vector3(1.6f, 1.6f, 1.6f), mat.Flame, Quaternion.Euler(45f, 45f, 0f))
                    .GetComponent<Renderer>().shadowCastingMode = ShadowCastingMode.Off;
                PointLight(walls, new Vector3(s * 8f, Ground + wallH * 1.5f + 2f, zWall - 2f), new Color(1f, 0.4f, 0.12f), 22f, 4f);
                Box(walls, "CornerTower", new Vector3(s * 44f, Ground + wallH * 0.7f, zWall), new Vector3(5f, wallH * 1.4f, 5f), mat.Iron);
                // Side ramparts, low (the lava beyond is the true wall).
                WallZ(walls, s * 45.5f, -98f, -4f, 3.5f);
            }

            // Ruined houses (iron and basalt), burning tombs in the streets.
            var houses = Group(level, "Houses");
            NotWalkable(houses.gameObject);
            foreach (var r in Houses)
            {
                if (AltarSiteNear(r, 10f) || NearSpot(r, 2.5f))
                    continue;
                float h = Range(rng, 4f, 9f);
                Box(houses, "House", Flat(r.center, Ground + h * 0.5f - 0.3f), new Vector3(r.width, h, r.height), rng.NextDouble() < 0.4 ? mat.Iron : mat.Basalt);
                if (rng.NextDouble() < 0.5)
                    Visual(houses, "Roof", Flat(r.center, Ground + h + 0.6f), new Vector3(r.width * 0.8f, 1.2f, r.height * 0.8f), mat.Obsidian, Quaternion.Euler(0f, 0f, Range(rng, -12f, 12f)));
            }
            Variants(level, "CityRubble", true, When(S.cityRubble, option =>
            {
                NotWalkable(option.gameObject);
                foreach (var p in new[] { new Vector2(-28f, -82f), new Vector2(30f, -62f), new Vector2(-5f, -48f) })
                    for (int i = 0; i < 3; i++)
                        PropFit(option, Pick(rng, S.assets.blockRocks), OnGround(p.x + Range(rng, -2.5f, 2.5f), p.y + Range(rng, -2f, 2f)), Range(rng, 0f, 360f), Range(rng, 2.5f, 3.8f), mat.Basalt);
            }));

            var tombs = Group(level, "BurningTombs");
            NotWalkable(tombs.gameObject);
            int placed = 0;
            for (int attempt = 0; attempt < 400 && placed < S.burningTombs; attempt++)
            {
                var p = new Vector2(Range(rng, -42f, 42f), Range(rng, -96f, -4f));
                if (Houses.Any(r => RectDistance(p, r) < 2f) || RectDistance(p, Citadel) < 3f || AltarSiteNear(p, 10f) || NearSpot(p, 4f) || Mathf.Abs(p.x) < 5f)
                    continue;
                Tomb(tombs, OnGround(p.x, p.y), Range(rng, 0f, 180f), rng);
                placed++;
            }

            // Citadel: a three-level tower. Mound (ramps north and south), the keep (west ramp), the crown (east ramp,
            // altar site): the way up spirals around it.
            Ramp(walkable, "CitadelRamp_S", new Vector3(0f, Ground, -46f), new Vector3(0f, CitadelTop, -35.5f), 6f, mat.Obsidian);
            Ramp(walkable, "CitadelRamp_N", new Vector3(0f, CitadelTop, -8.5f), new Vector3(0f, Ground, 0f), 6f, mat.Obsidian);
            var keep = Group(walkable, "CitadelKeep");
            Box(keep, "Keep", new Vector3(0f, (CitadelTop + CitadelMid) * 0.5f, -22f), new Vector3(22f, CitadelMid - CitadelTop, 16f), mat.Obsidian);
            Ramp(keep, "KeepRamp_W", new Vector3(-13.5f, CitadelTop, -34f), new Vector3(-13.5f, CitadelMid, -20.5f), 4.5f, mat.Obsidian);
            Box(keep, "KeepLanding_W", new Vector3(-13.4f, (CitadelTop + CitadelMid) * 0.5f, -19.5f), new Vector3(4.8f, CitadelMid - CitadelTop, 5f), mat.Obsidian);
            Box(keep, "Crown", new Vector3(0f, (CitadelMid + CitadelCrown) * 0.5f, -24f), new Vector3(16f, CitadelCrown - CitadelMid, 12f), mat.Iron);
            Ramp(keep, "CrownRamp_E", new Vector3(9.5f, CitadelMid, -15.5f), new Vector3(9.5f, CitadelCrown, -27.5f), 3f, mat.Obsidian);
            Box(keep, "CrownLanding_E", new Vector3(9.5f, (CitadelMid + CitadelCrown) * 0.5f, -29f), new Vector3(3f, CitadelCrown - CitadelMid, 2f), mat.Iron);

            var citadel = Group(level, "Citadel");
            NotWalkable(citadel.gameObject);
            foreach (var p in new[] { new Vector2(14.5f, -34.5f), new Vector2(14.5f, -9.5f), new Vector2(-14.5f, -9.5f) })
                Prop(citadel, Column(), Flat(p, CitadelTop), 0f, 8f, mat.Obsidian);
            // Battlements and horned crown, lit from far away.
            foreach (var (x, z) in new[] { (-10.6f, -29.6f), (10.6f, -14.4f), (-10.6f, -14.4f) })
                Visual(citadel, "Merlon", new Vector3(x, CitadelMid + 0.8f, z), new Vector3(0.8f, 1.6f, 0.8f), mat.Iron, Quaternion.identity);
            foreach (var (x, z) in new[] { (-7.6f, -29.6f), (-7.6f, -18.4f), (7.6f, -18.4f) })
            {
                Visual(citadel, "CrownHorn", new Vector3(x, CitadelCrown + 2.5f, z), new Vector3(0.7f, 5f, 0.7f), mat.Bone, Quaternion.Euler(0f, 0f, x < 0f ? 18f : -18f));
                PointLight(citadel, new Vector3(x * 0.8f, CitadelCrown + 4f, z), new Color(1f, 0.4f, 0.12f), 18f, 3f);
            }
            foreach (var p in new[] { new Vector3(-7f, Ground, -104f), new Vector3(7f, Ground, -104f), new Vector3(-4f, CitadelTop, -33f), new Vector3(4f, CitadelTop, -33f),
                         new Vector3(-9f, CitadelMid, -15.5f), new Vector3(4.5f, CitadelMid, -14.8f) })
                Brazier(citadel, p, 15f);
        }

        private static void WallX(Transform parent, float z, float x0, float x1, float height)
        {
            for (float x = x0; x < x1 - 0.1f; x += 6f)
            {
                float w = Mathf.Min(6f, x1 - x);
                Box(parent, "Rampart", new Vector3(x + w * 0.5f, Ground + height * 0.5f - 0.5f, z), new Vector3(w, height, 2f), mat.Iron);
                Visual(parent, "Spike", new Vector3(x + w * 0.5f, Ground + height + 0.6f, z), new Vector3(0.4f, 1.6f, 0.4f), mat.Iron, Quaternion.identity);
            }
        }

        private static void WallZ(Transform parent, float x, float z0, float z1, float height)
        {
            for (float z = z0; z < z1 - 0.1f; z += 6f)
            {
                float w = Mathf.Min(6f, z1 - z);
                Box(parent, "Rampart", new Vector3(x, Ground + height * 0.5f - 0.5f, z + w * 0.5f), new Vector3(1.2f, height, w), mat.Iron);
            }
        }

        private static void Tomb(Transform parent, Vector3 p, float yaw, Random rng)
        {
            var tomb = Group(parent, "Tomb");
            var rotation = Quaternion.Euler(0f, yaw, 0f);
            var box = Box(tomb, "Sarcophagus", p + Vector3.up * 0.5f, new Vector3(1.3f, 1f, 2.6f), mat.Basalt, yaw);
            Visual(tomb, "Lid", p + Vector3.up * 1.05f + rotation * new Vector3(0.7f, 0f, 0.3f), new Vector3(1.3f, 0.2f, 2.6f), mat.Basalt, rotation * Quaternion.Euler(0f, 18f, 12f));
            var fire = Sphere(tomb, "Fire", p + Vector3.up * 1.3f, 1f, mat.Flame);
            fire.transform.localScale = new Vector3(1f, Range(rng, 1.2f, 2.2f), 2f);
            fire.transform.rotation = rotation;
            fire.GetComponent<Renderer>().shadowCastingMode = ShadowCastingMode.Off;
            PointLight(tomb, p + Vector3.up * 2.4f, new Color(1f, 0.45f, 0.15f), 10f, 2.5f);
            _ = box;
        }

        // ================================================================ Infernal Forges

        /// <summary>Chimneys of the lower terrace: position, diameter, height.</summary>
        private static readonly (Vector2 p, float diameter, float height)[] Chimneys =
        {
            (new Vector2(-36f, 40f), 6f, 34f), (new Vector2(28f, 28f), 6f, 30f), (new Vector2(18f, 46f), 5f, 40f)
        };

        /// <summary>
        /// Three terraces of foundries between the City and the archipelago: smelting chimneys and a molten trough below,
        /// cranes pouring crucibles into casting pits in the middle, the great furnace (altar site) on top. Bridges from the
        /// city, a great stair and side ramps, a catwalk to a chimney platform (treasure), the bridge to the first island.
        /// </summary>
        private static void InfernalForges(Transform level, Transform walkable, Random rng)
        {
            var deco = Group(level, "Forges");
            NotWalkable(deco.gameObject);
            const float mid = Ground + 6f, top = Ground + 12f;

            // From the city: the main bridge on the citadel axis and a side one.
            StoneSpan(walkable, level, "ForgeBridge_Main", new Vector3(0f, Ground, -1f), new Vector3(0f, Ground, 17f), 8f);
            StoneSpan(walkable, level, "ForgeBridge_West", new Vector3(-30f, Ground, -1f), new Vector3(-30f, Ground, 17f), 5f);

            // Climbing: the great stair and two side ramps (lower → middle), two ramps (middle → top).
            Ramp(walkable, "ForgeStair", new Vector3(0f, Ground, 39f), new Vector3(0f, mid, 52.5f), 8f, mat.Iron);
            Ramp(walkable, "ForgeRamp_W", new Vector3(-26f, Ground, 39f), new Vector3(-26f, mid, 52.5f), 5f, mat.Basalt);
            Ramp(walkable, "ForgeRamp_E", new Vector3(34f, Ground, 39f), new Vector3(34f, mid, 52.5f), 5f, mat.Basalt);
            foreach (float x in new[] { -18f, 18f })
                Ramp(walkable, $"ForgeRamp_Top{(x < 0f ? "W" : "E")}", new Vector3(x, mid, 71f), new Vector3(x, top, 84.5f), 5f, mat.Iron);
            foreach (float s in new[] { -1f, 1f })
            {
                Brazier(deco, new Vector3(s * 5.5f, mid, 54.5f), 16f);
                Brazier(deco, new Vector3(s * 21.5f, top, 86f), 14f);
            }

            // Lower terrace: smelting chimneys belching embers, a molten trough crossed at the lanes, a giant anvil.
            foreach (var (p, diameter, height) in Chimneys)
            {
                var basePos = Flat(p, Ground - 0.5f);
                Cylinder(deco, "Chimney", basePos, diameter, height, mat.Iron);
                for (float h = 6f; h < height - 2f; h += 7f)
                    Visual(deco, "Band", basePos + Vector3.up * h, new Vector3(diameter + 0.4f, 0.5f, diameter + 0.4f), mat.Ember, Quaternion.Euler(0f, 45f, 0f))
                        .GetComponent<Renderer>().shadowCastingMode = ShadowCastingMode.Off;
                var mouth = basePos + Vector3.up * (height + 0.5f);
                Sphere(deco, "ChimneyFire", mouth, diameter * 0.8f, mat.Flame).GetComponent<Renderer>().shadowCastingMode = ShadowCastingMode.Off;
                PointLight(deco, mouth + Vector3.up * 2f, new Color(1f, 0.38f, 0.1f), 36f, 4f);
                ChimneySmoke(deco, mouth, diameter);
            }
            foreach (var (x0, x1) in new[] { (-24f, -6f), (6f, 22f) })
            {
                float cx = (x0 + x1) * 0.5f, length = x1 - x0;
                const float z = 30f;
                Box(deco, "TroughWall", new Vector3(cx, Ground + 0.6f, z - 1.6f), new Vector3(length, 1.2f, 0.5f), mat.Iron);
                Box(deco, "TroughWall", new Vector3(cx, Ground + 0.6f, z + 1.6f), new Vector3(length, 1.2f, 0.5f), mat.Iron);
                Visual(deco, "MoltenMetal", new Vector3(cx, Ground + 0.9f, z), new Vector3(length, 0.2f, 2.7f), mat.Lava, Quaternion.identity)
                    .GetComponent<Renderer>().shadowCastingMode = ShadowCastingMode.Off;
                PointLight(deco, new Vector3(cx, Ground + 2.5f, z), new Color(1f, 0.4f, 0.1f), length * 0.8f, 3f);
            }
            // Giant anvil and its hammer.
            Box(deco, "AnvilFoot", new Vector3(-14f, Ground + 1.2f, 22f), new Vector3(3f, 2.4f, 2.2f), mat.Iron, 20f);
            Box(deco, "AnvilTop", new Vector3(-14f, Ground + 3.1f, 22f), new Vector3(6.5f, 1.4f, 2.6f), mat.Iron, 20f);
            Visual(deco, "HammerHaft", new Vector3(-9.6f, Ground + 4f, 24.5f), new Vector3(0.7f, 9f, 0.7f), mat.Basalt, Quaternion.Euler(0f, 20f, -28f));
            Visual(deco, "HammerHead", new Vector3(-7.5f, Ground + 0.9f, 25.3f), new Vector3(3.2f, 1.8f, 1.8f), mat.Iron, Quaternion.Euler(0f, 20f, -28f));
            // Ingot stacks and cooling moulds along the walls.
            for (int i = 0; i < 10; i++)
            {
                var p = new Vector2(Range(rng, -38f, 38f), Range(rng, 16f, 48f));
                if (Mathf.Abs(p.x) < 7f || Mathf.Abs(p.x + 30f) < 4f || Mathf.Abs(p.y - 30f) < 3.5f || Chimneys.Any(c => Vector2.Distance(p, c.p) < c.diameter)
                    || NearSpot(p, 4f) || Mathf.Abs(p.x + 26f) < 4f && p.y > 36f || Mathf.Abs(p.x - 34f) < 4f && p.y > 36f)
                    continue;
                if (rng.NextDouble() < 0.5)
                    for (int k = 0; k < 3; k++)
                        Box(deco, "Ingots", Flat(p, Ground + 0.25f + k * 0.5f), new Vector3(2.2f - k * 0.4f, 0.5f, 1.2f), mat.Gold, Range(rng, 0f, 180f));
                else
                {
                    Box(deco, "Mould", Flat(p, Ground + 0.3f), new Vector3(2.6f, 0.6f, 1.6f), mat.Iron, Range(rng, 0f, 180f));
                    Visual(deco, "Casting", Flat(p, Ground + 0.62f), new Vector3(2f, 0.05f, 1f), mat.Ember, Quaternion.identity)
                        .GetComponent<Renderer>().shadowCastingMode = ShadowCastingMode.Off;
                }
            }

            // Catwalk from the middle terrace to a platform around the west chimney (treasure).
            var catwalk = Group(walkable, "ChimneyCatwalk");
            var chimney = Chimneys[0].p;
            Ramp(catwalk, "Catwalk", new Vector3(chimney.x, mid, 53f), new Vector3(chimney.x, mid, chimney.y + 5.5f), 3f, mat.Iron, 0.4f);
            Box(catwalk, "ChimneyPlatform", Flat(chimney, mid - 0.3f), new Vector3(11f, 0.6f, 11f), mat.Iron);
            foreach (float s in new[] { -1f, 1f })
                Visual(deco, "CatwalkChain", new Vector3(chimney.x + s * 1.6f, mid + 1f, (53f + chimney.y + 5.5f) * 0.5f), new Vector3(0.1f, 0.1f, 53f - chimney.y - 5.5f), mat.Chain, Quaternion.identity);
            PointLight(deco, Flat(chimney, mid + 3f) + new Vector3(0f, 0f, -5f), new Color(1f, 0.45f, 0.15f), 14f, 2.5f);

            // Middle terrace: cranes pouring crucibles of molten metal into casting pits.
            foreach (var (mast, pit) in new[] { (new Vector2(-34f, 70f), new Vector2(-14f, 66f)), (new Vector2(34f, 62f), new Vector2(12f, 64f)) })
            {
                Box(deco, "CraneMast", Flat(mast, mid + 9f), new Vector3(1.6f, 18f, 1.6f), mat.Iron);
                var armFrom = Flat(mast, mid + 17.5f);
                var armTo = Flat(pit, mid + 17.5f);
                Visual(deco, "CraneArm", (armFrom + armTo) * 0.5f, new Vector3(0.9f, 0.9f, Vector3.Distance(armFrom, armTo) + 1f), mat.Iron, Quaternion.LookRotation(armTo - armFrom));
                Visual(deco, "CraneCable", Flat(pit, mid + 14.5f), new Vector3(0.12f, 6f, 0.12f), mat.Chain, Quaternion.identity);
                var crucible = Flat(pit, mid + 10.5f);
                Visual(deco, "Crucible", crucible, new Vector3(2.6f, 2.2f, 2.6f), mat.Iron, Quaternion.Euler(0f, 0f, 28f));
                Visual(deco, "Pour", Flat(pit + new Vector2(1.2f, 0f), mid + 5f), new Vector3(0.7f, 9.5f, 0.7f), mat.Lava, Quaternion.identity)
                    .GetComponent<Renderer>().shadowCastingMode = ShadowCastingMode.Off;
                Box(deco, "PitRim", Flat(pit + new Vector2(1.2f, 0f), mid + 0.4f), new Vector3(4.5f, 0.8f, 4.5f), mat.Iron);
                Visual(deco, "PitMetal", Flat(pit + new Vector2(1.2f, 0f), mid + 0.82f), new Vector3(3.6f, 0.05f, 3.6f), mat.Lava, Quaternion.identity)
                    .GetComponent<Renderer>().shadowCastingMode = ShadowCastingMode.Off;
                PointLight(deco, Flat(pit, mid + 3f), new Color(1f, 0.45f, 0.12f), 18f, 4f);
            }

            // Top terrace: the great furnace, glowing mouth facing the altar ring, twin stacks.
            var furnace = new Vector3(12f, top, 108f);
            Box(deco, "Furnace", furnace + Vector3.up * 7f, new Vector3(16f, 14f, 8f), mat.Iron);
            Visual(deco, "FurnaceMouth", furnace + new Vector3(0f, 3f, -4.05f), new Vector3(7f, 4.5f, 0.1f), mat.Ember, Quaternion.identity)
                .GetComponent<Renderer>().shadowCastingMode = ShadowCastingMode.Off;
            PointLight(deco, furnace + new Vector3(0f, 3f, -7f), new Color(1f, 0.42f, 0.1f), 30f, 6f);
            foreach (float s in new[] { -1f, 1f })
            {
                var stack = furnace + new Vector3(s * 4.5f, 14f, 1f);
                Cylinder(deco, "FurnaceStack", stack, 3f, 16f, mat.Iron);
                Sphere(deco, "StackFire", stack + Vector3.up * 16.5f, 2.6f, mat.Flame).GetComponent<Renderer>().shadowCastingMode = ShadowCastingMode.Off;
                ChimneySmoke(deco, stack + Vector3.up * 16.5f, 3f);
            }
            Brazier(deco, new Vector3(-12f, top, 108f), 14f);
        }

        /// <summary>Embers and sparks pouring out of a chimney (world space, drift with the wind).</summary>
        private static void ChimneySmoke(Transform parent, Vector3 mouth, float diameter)
        {
            if (S.embers <= 0f)
                return;
            var ps = new GameObject("ChimneyEmbers").AddComponent<ParticleSystem>();
            ps.transform.SetParent(parent, false);
            ps.transform.position = mouth;
            ps.transform.rotation = Quaternion.Euler(-90f, 0f, 0f);
            var main = ps.main;
            main.startLifetime = new ParticleSystem.MinMaxCurve(3f, 6f);
            main.startSpeed = new ParticleSystem.MinMaxCurve(3f, 7f);
            main.startSize = new ParticleSystem.MinMaxCurve(0.12f, 0.35f);
            main.maxParticles = 400;
            main.simulationSpace = ParticleSystemSimulationSpace.World;
            var emission = ps.emission;
            emission.rateOverTime = 45f * S.embers;
            var shape = ps.shape;
            shape.shapeType = ParticleSystemShapeType.Cone;
            shape.angle = 12f;
            shape.radius = diameter * 0.35f;
            var velocity = ps.velocityOverLifetime;
            velocity.enabled = true;
            velocity.space = ParticleSystemSimulationSpace.World;
            velocity.x = new ParticleSystem.MinMaxCurve(1f, 3f);
            velocity.y = new ParticleSystem.MinMaxCurve(0f, 0f);
            velocity.z = new ParticleSystem.MinMaxCurve(-0.5f, 0.5f);
            var renderer = ps.GetComponent<ParticleSystemRenderer>();
            renderer.sharedMaterial = mat.Flame;
            renderer.shadowCastingMode = ShadowCastingMode.Off;
        }

        // ================================================================ Floating archipelago

        private static void Archipelago(Transform level, Transform walkable, Random rng)
        {
            var bridges = Group(walkable, "IslandBridges");
            foreach (var (a, b) in FixedBridges)
                IslandBridge(bridges, a, b);
            Variants(walkable, "ExtraBridge", true, When(S.extraIslandBridge, option => IslandBridge(option, ExtraBridge.a, ExtraBridge.b)));

            // Rocky undersides: each island hangs over the abyss on a rock cone.
            var under = Group(level, "IslandRoots");
            NotWalkable(under.gameObject);
            foreach (var island in Islands.Append(Islet))
            {
                for (int i = 0; i < 5; i++)
                {
                    var offset = Dir(i * 72f + Range(rng, -15f, 15f)) * island.Radius * 0.75f;
                    var prop = PropFit(under, Pick(rng, S.assets.sharpRocks), Flat(island.Center + offset, Floor - 2f), Range(rng, 0f, 360f), island.Radius * 0.9f, mat.Basalt);
                    StripColliders(prop);
                }
            }

            if (S.floatingRocks)
            {
                var rocks = Group(level, "FloatingRocks");
                int path = 0;
                foreach (var (a, b) in RockPaths)
                    RockPath(rocks, a, b, path++, rng);
            }

            var deco = Group(level, "ArchipelagoDeco");
            NotWalkable(deco.gameObject);
            foreach (var island in Islands)
                if (!AltarSiteNear(island.Center, island.Radius))
                    Brazier(deco, OnGround(island.Center.x + 3f, island.Center.y - 3f), 14f);
        }

        private static void IslandBridge(Transform parent, Vector2 a, Vector2 b)
        {
            var from = OnLand(a);
            var to = OnLand(b);
            var deck = Ramp(parent, "Bridge", from, to, 3.6f, mat.Obsidian, 0.6f);
            var chains = Group(parent, "Chains");
            NotWalkable(chains.gameObject);
            Vector3 dir = to - from;
            var side = Vector3.Cross(Vector3.up, new Vector3(dir.x, 0f, dir.z).normalized);
            foreach (float s in new[] { -1f, 1f })
            {
                Visual(chains, "Rail", (from + to) * 0.5f + side * (s * 1.9f) + Vector3.up * 1f, new Vector3(0.12f, 0.12f, dir.magnitude), mat.Chain, Quaternion.LookRotation(dir));
                foreach (var end in new[] { from, to })
                    Visual(chains, "Post", end + side * (s * 1.9f) + Vector3.up * 0.6f, new Vector3(0.3f, 1.4f, 0.3f), mat.Iron, Quaternion.identity);
            }
            _ = deck;
        }

        /// <summary>A chain of floating rocks from a to b: formed in turn into a path, then scattered (staggered phases).</summary>
        private static void RockPath(Transform parent, Vector2 a, Vector2 b, int index, Random rng)
        {
            float length = Vector2.Distance(a, b);
            int count = Mathf.Max(2, Mathf.RoundToInt(length / 4.6f));
            var dir = (b - a).normalized;
            var side = new Vector2(-dir.y, dir.x);
            for (int i = 0; i <= count; i++)
            {
                var p = Vector2.Lerp(a, b, i / (float)count);
                var go = new GameObject($"FloatingRock_{index}_{i}");
                go.transform.SetParent(parent, false);
                float height = Mathf.Lerp(LandTop(a), LandTop(b), i / (float)count);
                go.transform.SetPositionAndRotation(Flat(p, height - 0.6f), Quaternion.Euler(0f, Range(rng, 0f, 360f), 0f));
                go.layer = 2; // Ignore Raycast: never picked as ground by spawns, chests or fall recovery
                var slab = Box(go.transform, "Slab", go.transform.position, new Vector3(3.6f, 1.2f, 3.6f), mat.Basalt, go.transform.eulerAngles.y);
                slab.layer = 2;
                var under = PropFit(go.transform, Pick(rng, S.assets.sharpRocks), go.transform.position - Vector3.up * 0.5f, Range(rng, 0f, 360f), 3.4f, mat.Basalt);
                StripColliders(under);
                if (under != null)
                    under.transform.rotation = Quaternion.Euler(180f, Range(rng, 0f, 360f), 0f) ; // point down
                var body = go.AddComponent<Rigidbody>();
                body.isKinematic = true;
                body.interpolation = RigidbodyInterpolation.None;
                var modifier = go.AddComponent<NavMeshModifier>();
                modifier.ignoreFromBuild = true;
                modifier.applyToChildren = true;
                var rock = go.AddComponent<FloatingRock>();
                var so = new SerializedObject(rock);
                so.FindProperty("period").floatValue = S.rockPeriod;
                so.FindProperty("phaseOffset").floatValue = index * 3.1f + i * S.rockPeriod * 0.03f;
                so.FindProperty("formedShare").floatValue = S.rockFormedShare;
                so.FindProperty("scatteredOffset").vector3Value = Flat(side * ((i % 2 == 0 ? 1f : -1f) * S.rockScatter), -S.rockScatter * 0.4f);
                so.FindProperty("scatteredYaw").floatValue = Range(rng, -60f, 60f);
                so.ApplyModifiedPropertiesWithoutUndo();
            }
            // Ember glow under the path.
            PointLight(parent, Flat((a + b) * 0.5f, (LandTop(a) + LandTop(b)) * 0.5f - 3f), new Color(1f, 0.35f, 0.1f), length * 0.7f, 2f);
        }

        // ================================================================ Forecourt and the three barriers

        private static void ForecourtAndBarriers(Transform level, Transform walkable)
        {
            var root = Group(level, "Forecourt");
            NotWalkable(root.gameObject);
            for (float z = 94f + F; z < 132f + F; z += 8f)
                foreach (float s in new[] { -1f, 1f })
                    Prop(root, Column(), new Vector3(s * 11.8f, Ground, z), 0f, 9f, mat.Obsidian);
            Brazier(root, new Vector3(-6f, Ground, 93f + F), 14f);
            Brazier(root, new Vector3(6f, Ground, 93f + F), 14f);

            var barriers = Group(level, "Barriers");
            for (int i = 0; i < BarrierZ.Length; i++)
                Barrier(barriers, i, BarrierZ[i]);
        }

        private static void Barrier(Transform parent, int index, float z)
        {
            var root = Group(parent, $"Barrier_{index}");
            var barrier = root.gameObject.AddComponent<SanctumBarrier>();
            barrier.index = index;
            // Frame: obsidian pylons with the rune of the altar zone (NavMesh obstacles at the edges).
            var frame = Group(root, "Frame");
            NotWalkable(frame.gameObject);
            foreach (float s in new[] { -1f, 1f })
            {
                Box(frame, "Pylon", new Vector3(s * 14.5f, Ground + 8f, z), new Vector3(2.4f, 18f, 2.4f), mat.Obsidian);
                Visual(frame, "Rune", new Vector3(s * 14.5f, Ground + 12f, z - 1.25f), new Vector3(1.2f, 3f, 0.1f), mat.Barrier[index], Quaternion.identity)
                    .GetComponent<Renderer>().shadowCastingMode = ShadowCastingMode.Off;
            }
            // Field: a glowing wall over the forecourt and the lava on its sides; solid, not in the NavMesh.
            var field = new GameObject("Field");
            field.transform.SetParent(root, false);
            field.transform.position = new Vector3(0f, Ground + 7f, z);
            var wall = Visual(field.transform, "Wall", field.transform.position, new Vector3(36f, 16f, 0.4f), mat.Barrier[index], Quaternion.identity);
            wall.GetComponent<Renderer>().shadowCastingMode = ShadowCastingMode.Off;
            field.AddComponent<BoxCollider>().size = new Vector3(36f, 16f, 1.2f);
            var modifier = field.AddComponent<NavMeshModifier>();
            modifier.ignoreFromBuild = true;
            modifier.applyToChildren = true;
            var light = new GameObject("Glow").AddComponent<Light>();
            light.transform.SetParent(field.transform, false);
            light.type = LightType.Point;
            light.color = BarrierColors[index];
            light.range = 22f;
            light.intensity = 4f;
            light.shadows = LightShadows.None;
            var so = new SerializedObject(barrier);
            so.FindProperty("field").objectReferenceValue = field;
            so.ApplyModifiedPropertiesWithoutUndo();
        }

        // ================================================================ Arena of the Sanctuary

        private static void ArenaOfTheSanctuary(Transform level, Transform walkable, Random rng)
        {
            var center = Flat(ArenaCenter, Ground);
            var sanctumGo = new GameObject("ChaosSanctum");
            sanctumGo.transform.SetParent(level, false);
            sanctumGo.transform.position = center;
            var sanctum = sanctumGo.AddComponent<ChaosSanctum>();
            sanctum.arenaRadius = MoatRadius;

            // Approach bridge over the moat.
            Ramp(walkable, "ArenaBridge", new Vector3(0f, Ground, 129f + F), new Vector3(0f, Ground, ArenaCenter.y - ArenaRadius + 2f), 8f, mat.Obsidian);

            // Dais and throne of the Sanctuary.
            Cylinder(walkable, "Dais", center, 16f, 0.5f, mat.Obsidian);
            var sanctuary = Group(level, "Sanctuary");
            NotWalkable(sanctuary.gameObject);
            Box(sanctuary, "ThroneBase", center + new Vector3(0f, 1f, 6f), new Vector3(4f, 1.5f, 3f), mat.Obsidian);
            Box(sanctuary, "Throne", center + new Vector3(0f, 3.5f, 7f), new Vector3(3f, 4f, 1f), mat.Iron);
            foreach (float s in new[] { -1f, 1f })
                Visual(sanctuary, "ThroneHorn", center + new Vector3(s * 1.4f, 6.5f, 7f), new Vector3(0.4f, 3f, 0.4f), mat.Bone, Quaternion.Euler(0f, 0f, -s * 25f));
            var circle = MapSettingsAssets.One(variantRng, S.assets.magicCircles?.Where(c => c != null).ToArray());
            if (circle != null)
            {
                var instance = (GameObject)PrefabUtility.InstantiatePrefab(circle, sanctuary);
                instance.transform.position = center + Vector3.up * 0.55f;
                instance.transform.localScale = Vector3.one * 3f;
            }
            PointLight(sanctuary, center + Vector3.up * 6f, new Color(1f, 0.2f, 0.1f), 30f, 4f);

            // Giant pylons ringing the arena, energy arcs between their crowns.
            var pylons = Group(level, "Pylons");
            NotWalkable(pylons.gameObject);
            var tops = new List<Vector3>();
            for (int i = 0; i < S.pylons; i++)
            {
                float angle = 90f + 180f / S.pylons + i * 360f / S.pylons; // none in front of the bridge (south)
                var p = center + Polar(ArenaRadius - 6f, angle);
                Box(pylons, "PylonBase", p + Vector3.up * 1.5f, new Vector3(7f, 3f, 7f), mat.Obsidian, angle);
                Cylinder(pylons, "Pylon", p, 4.5f, S.pylonHeight, mat.Obsidian);
                for (float h = 10f; h < S.pylonHeight - 4f; h += 12f)
                    Visual(pylons, "Band", p + Vector3.up * h, new Vector3(5f, 0.6f, 5f), mat.Ember, Quaternion.Euler(0f, angle + 45f, 0f))
                        .GetComponent<Renderer>().shadowCastingMode = ShadowCastingMode.Off;
                var top = p + Vector3.up * (S.pylonHeight + 2.5f);
                var orb = Sphere(pylons, "Orb", top, 4f, mat.Flame);
                orb.GetComponent<Renderer>().shadowCastingMode = ShadowCastingMode.Off;
                PointLight(pylons, top, new Color(1f, 0.3f, 0.1f), 40f, 5f);
                PointLight(pylons, p + Vector3.up * 4f + (center - p).normalized * 4f, new Color(1f, 0.35f, 0.12f), 14f, 2.5f);
                tops.Add(top);
            }
            if (S.pylonArcs)
                for (int i = 0; i < tops.Count; i++)
                {
                    var a = tops[i];
                    var b = tops[(i + 1) % tops.Count];
                    if (tops.Count > 2 && i == tops.Count - 1)
                        b = center + Vector3.up * (S.pylonHeight + 20f); // the last arc rises to a burning eye over the arena
                    var arc = Visual(pylons, "Arc", (a + b) * 0.5f, new Vector3(0.35f, 0.35f, Vector3.Distance(a, b)), mat.Ember, Quaternion.LookRotation(b - a));
                    arc.GetComponent<Renderer>().shadowCastingMode = ShadowCastingMode.Off;
                }
            var eye = Sphere(pylons, "Eye", center + Vector3.up * (S.pylonHeight + 20f), 8f, mat.Flame);
            eye.GetComponent<Renderer>().shadowCastingMode = ShadowCastingMode.Off;

            // Cover: broken obsidian monoliths.
            var cover = Group(level, "ArenaCover");
            NotWalkable(cover.gameObject);
            for (int i = 0; i < 6; i++)
            {
                var p = center + Polar(Range(rng, 22f, 32f), i * 60f + Range(rng, -12f, 12f));
                Box(cover, "Monolith", p + Vector3.up * 2.5f, new Vector3(Range(rng, 2f, 3.5f), Range(rng, 4f, 7f), Range(rng, 1.5f, 2.5f)), mat.Obsidian, Range(rng, 0f, 180f));
            }
            // Moat glow.
            for (float a = 0f; a < 360f; a += 30f)
                PointLight(level, center + Polar((ArenaRadius + MoatRadius) * 0.5f, a) + Vector3.up * (LavaY - Ground + 2.5f), new Color(1f, 0.32f, 0.08f), 18f, 3f * S.lavaGlow);
        }

        // ================================================================ Altar sites: fortified rings

        private static bool AltarSiteNear(Vector2 p, float margin) => AltarSites.SelectMany(g => g).Any(s => Vector2.Distance(new Vector2(s.p.x, s.p.z), p) < margin);
        private static bool AltarSiteNear(Rect r, float margin) => AltarSites.SelectMany(g => g).Any(s => RectDistance(new Vector2(s.p.x, s.p.z), r) < margin);

        private static void AltarSiteRings(Transform level)
        {
            var root = Group(level, "AltarSites");
            for (int b = 0; b < AltarSites.Length; b++)
                foreach (var (p, open, radius) in AltarSites[b])
                {
                    float openYaw = open[0];
                    var site = new GameObject($"AltarSite_{b}");
                    site.transform.SetParent(root, false);
                    site.transform.SetPositionAndRotation(p, Quaternion.Euler(0f, openYaw, 0f));
                    site.AddComponent<SanctumAltarSite>().barrier = b;

                    // A broken ring of spiked basalt walls, open on one side (the way in), braziers at the opening.
                    var ring = Group(root, $"AltarRing_{b}");
                    NotWalkable(ring.gameObject);
                    int walls = Mathf.RoundToInt(radius * 1.25f);
                    for (int i = 0; i < walls; i++)
                    {
                        float angle = i * 360f / walls;
                        if (open.Any(yaw => Mathf.Abs(Mathf.DeltaAngle(angle, 90f - yaw)) < 38f))
                            continue; // opening (Polar angle convention vs. yaw)
                        var q = p + Polar(radius, angle);
                        Box(ring, "Wall", q + Vector3.up * 1.4f, new Vector3(1.2f, 2.8f, radius * 2f * Mathf.PI / walls * 0.75f), mat.Basalt, -angle);
                        Visual(ring, "Spike", q + Vector3.up * 3.4f, new Vector3(0.3f, 1.6f, 0.3f), mat.Iron, Quaternion.identity);
                    }
                    var forward = Quaternion.Euler(0f, openYaw, 0f) * Vector3.forward;
                    var right = Vector3.Cross(Vector3.up, forward);
                    foreach (float s in new[] { -1f, 1f })
                        Brazier(ring, p + forward * (radius + 1f) + right * (s * 3.5f), 12f);
                    Visual(ring, "BloodCircle", p + Vector3.up * 0.04f, new Vector3(6f, 0.04f, 6f), mat.Barrier[b], Quaternion.Euler(0f, 45f, 0f))
                        .GetComponent<Renderer>().shadowCastingMode = ShadowCastingMode.Off;
                }
        }

        // ================================================================ Dressing

        private static void Spikes(Transform level, Random rng)
        {
            var root = Group(level, "ObsidianSpikes");
            NotWalkable(root.gameObject);
            int placed = 0;
            for (int attempt = 0; attempt < 5000 && placed < S.spikes * (490f + F) / 490f; attempt++)
            {
                var p = new Vector2(Range(rng, -56f, 56f), Range(rng, -245f, 240f + F));
                float d = LandDistance(p);
                if (d < 5f || d > 14f || Vector2.Distance(p, ArenaCenter) < MoatRadius + 2f)
                    continue;
                if (FixedBridges.Any(f => DistanceToSegment(p, f.a, f.b) < 6f) || RockPaths.Any(f => DistanceToSegment(p, f.a, f.b) < 8f))
                    continue;
                var spike = PropFit(root, Pick(rng, S.assets.sharpRocks), Flat(p, Floor), Range(rng, 0f, 360f), Range(rng, 7f, 16f), mat.Obsidian);
                StripColliders(spike);
                placed++;
            }
        }

        /// <summary>Rocks drifting over the abyss (decor, never walkable): slow FloatingRocks without colliders.</summary>
        private static void DriftingDebris(Transform level, Random rng)
        {
            var root = Group(level, "DriftingDebris");
            int placed = 0;
            for (int attempt = 0; attempt < 4000 && placed < S.driftingDebris * (490f + F) / 490f; attempt++)
            {
                var p = new Vector2(Range(rng, -54f, 54f), Range(rng, -240f, 240f + F));
                if (LandDistance(p) < 10f || Vector2.Distance(p, ArenaCenter) < ArenaRadius)
                    continue;
                var go = new GameObject("Debris");
                go.transform.SetParent(root, false);
                go.transform.position = Flat(p, Range(rng, Ground + 6f, Ground + 30f));
                var prop = PropFit(go.transform, Pick(rng, S.assets.sharpRocks), go.transform.position, Range(rng, 0f, 360f), Range(rng, 2f, 7f), mat.Basalt);
                StripColliders(prop);
                if (prop != null)
                    prop.transform.rotation = Quaternion.Euler(Range(rng, 0f, 360f), Range(rng, 0f, 360f), Range(rng, 0f, 360f));
                var rock = go.AddComponent<FloatingRock>();
                var so = new SerializedObject(rock);
                so.FindProperty("period").floatValue = Range(rng, 30f, 70f);
                so.FindProperty("phaseOffset").floatValue = Range(rng, 0f, 70f);
                so.FindProperty("formedShare").floatValue = 0.2f;
                so.FindProperty("travelShare").floatValue = 0.3f;
                so.FindProperty("scatteredOffset").vector3Value = new Vector3(Range(rng, -6f, 6f), Range(rng, -4f, 6f), Range(rng, -6f, 6f));
                so.FindProperty("scatteredYaw").floatValue = Range(rng, -120f, 120f);
                so.FindProperty("bob").floatValue = Range(rng, 0.3f, 0.9f);
                so.ApplyModifiedPropertiesWithoutUndo();
                placed++;
            }
        }

        private static void Embers(Transform level)
        {
            if (S.embers <= 0f)
                return;
            var root = Group(level, "Embers");
            foreach (var (z, length) in new[] { (-120f, 260f), (10f + (230f + F) * 0.5f, 230f + F) })
            {
                var ps = new GameObject("Embers").AddComponent<ParticleSystem>();
                ps.transform.SetParent(root, false);
                ps.transform.position = new Vector3(0f, LavaY + 0.5f, z);
                var main = ps.main;
                main.startLifetime = new ParticleSystem.MinMaxCurve(4f, 8f);
                main.startSpeed = new ParticleSystem.MinMaxCurve(0.5f, 1.5f);
                main.startSize = new ParticleSystem.MinMaxCurve(0.06f, 0.16f);
                main.maxParticles = Mathf.CeilToInt(2000 * Mathf.Max(1f, S.embers));
                main.simulationSpace = ParticleSystemSimulationSpace.World;
                var emission = ps.emission;
                emission.rateOverTime = 180f * S.embers * length / 260f;
                var shape = ps.shape;
                shape.shapeType = ParticleSystemShapeType.Box;
                shape.scale = new Vector3(110f, length, 0.5f);
                shape.rotation = new Vector3(-90f, 0f, 0f);
                var velocity = ps.velocityOverLifetime;
                velocity.enabled = true;
                velocity.space = ParticleSystemSimulationSpace.World;
                velocity.x = new ParticleSystem.MinMaxCurve(-0.6f, 0.6f);
                velocity.y = new ParticleSystem.MinMaxCurve(1.5f, 4f);
                velocity.z = new ParticleSystem.MinMaxCurve(-0.6f, 0.6f);
                var renderer = ps.GetComponent<ParticleSystemRenderer>();
                renderer.sharedMaterial = mat.Flame;
                renderer.shadowCastingMode = ShadowCastingMode.Off;
            }
        }

        // ================================================================ Gameplay spots

        private static IEnumerable<(SpawnSpotType type, Vector3 p)> SpotList()
        {
            yield return (SpawnSpotType.Teleporter, Flat(ArenaCenter, Ground + 0.5f));
            yield return (SpawnSpotType.Merchant, new Vector3(-22f, float.NaN, -12f));

            // Treasure nooks: the high ledge, a terrace, tombs of the city, the chimney platform, island backs, the floating islet (rocks only).
            yield return (SpawnSpotType.Treasure, new Vector3(-41f, Ground + 8f, -178f));
            yield return (SpawnSpotType.Treasure, new Vector3(2.5f, Ground - 1f, -153.5f));
            yield return (SpawnSpotType.Treasure, new Vector3(41f, Ground + 8f, -156f));
            yield return (SpawnSpotType.Treasure, new Vector3(-40f, float.NaN, -92f));
            yield return (SpawnSpotType.Treasure, new Vector3(40f, float.NaN, -64f));
            yield return (SpawnSpotType.Treasure, new Vector3(Chimneys[0].p.x, Ground + 6f, Chimneys[0].p.y - 4.4f));
            yield return (SpawnSpotType.Treasure, new Vector3(-42f, Ground + 9f, 47f + F));
            yield return (SpawnSpotType.Treasure, new Vector3(30f, Ground + 6f, 76f + F));
            yield return (SpawnSpotType.Treasure, new Vector3(Islet.Center.x, Islet.Height, Islet.Center.y));

            foreach (var p in new[]
                     {
                         new Vector2(-20f, -212f), new Vector2(20f, -210f), new Vector2(-24f, -186f), new Vector2(-26f, -114f), new Vector2(22f, -176f),
                         new Vector2(24f, -146f), new Vector2(-34f, -84f), new Vector2(34f, -80f), new Vector2(-8f, -72f), new Vector2(14f, -60f),
                         new Vector2(-36f, -32f), new Vector2(38f, -8f), new Vector2(8f, -6f),
                         new Vector2(-35f, 22f), new Vector2(25f, 40f), new Vector2(-26f, 70f), new Vector2(26f, 74f), new Vector2(-14f, 98f),
                         new Vector2(-19f, 20f + F), new Vector2(9f, 50f + F), new Vector2(21f, 72f + F), new Vector2(-30f, 172f + F), new Vector2(30f, 196f + F)
                     })
                yield return (SpawnSpotType.Interactable, new Vector3(p.x, float.NaN, p.y));
        }

        private static bool NearSpot(Vector2 p, float margin) => SpotList().Any(s => Vector2.Distance(new Vector2(s.p.x, s.p.z), p) < margin);
        private static bool NearSpot(Rect r, float margin) => SpotList().Any(s => RectDistance(new Vector2(s.p.x, s.p.z), r) < margin);

        private static void Spots(Transform level)
        {
            var root = Group(level, "SpawnSpots");
            var floating = Group(level, "FloatingOnlySpots"); // reached on the floating rocks only (skipped by the path validation)
            foreach (var (type, p) in SpotList())
            {
                var position = float.IsNaN(p.y) ? OnGround(p.x, p.z) : p;
                bool islet = Vector2.Distance(new Vector2(p.x, p.z), Islet.Center) < Islet.Radius;
                MapTools.AddSpot((islet ? floating : root).gameObject, type, position);
            }
            if (!S.goldHoards)
                return;
            var rng = new Random(S.seed + 3);
            foreach (var (type, p) in SpotList())
                if (type == SpawnSpotType.Treasure)
                    Hoard(level, float.IsNaN(p.y) ? OnGround(p.x, p.z) : p, rng);
        }

        private static void Hoard(Transform level, Vector3 spot, Random rng)
        {
            var root = Group(level, "TreasureHoard");
            NotWalkable(root.gameObject);
            for (int i = 0; i < 3; i++)
            {
                var p = spot + Quaternion.Euler(0f, Range(rng, 0f, 360f), 0f) * Vector3.forward * Range(rng, 1.4f, 2f);
                var pile = Sphere(root, "Gold", p, 0.9f, mat.Gold);
                pile.transform.localScale = new Vector3(Range(rng, 0.6f, 1f), Range(rng, 0.22f, 0.4f), Range(rng, 0.6f, 1f));
            }
            Sphere(root, "Skull", spot + Quaternion.Euler(0f, Range(rng, 0f, 360f), 0f) * Vector3.forward * 2.2f + Vector3.up * 0.2f, 0.4f, mat.Bone);
        }

        /// <summary>Rune secret: the Void Weaver. Altars at the gate, in the city and on an island; fragments in hidden corners.</summary>
        private static void Secret(Transform level)
        {
            var root = Group(level, "Secret");
            var secret = root.gameObject.AddComponent<MapSecret>();
            secret.bossCard = AssetDatabase.LoadAssetAtPath<SpawnCard>("Assets/_Project/Configs/Enemies/SpawnCard_Secret_VoidWeaver.asset");
            void Add(SpawnSpotType type, Vector3 p, string name)
            {
                MapTools.AddSpot(root.gameObject, type, p);
                root.GetChild(root.childCount - 1).name = name;
            }
            Add(SpawnSpotType.SecretAltar, OnGround(-24f, -202f), "AltarSpot_Gate");
            Add(SpawnSpotType.SecretAltar, OnGround(36f, -10f), "AltarSpot_City");
            Add(SpawnSpotType.SecretAltar, new Vector3(28f, Ground + 6f, 66f + F), "AltarSpot_Island");
            var up = Vector3.up * 0.6f;
            var fragments = new (Vector3 p, string name)[]
            {
                (new Vector3(-43f, Ground + 8f, -156f) + up, "LedgeEnd"),
                (new Vector3(-4f, Ground - 1f, -146f) + up, "RiverIsle"),
                (new Vector3(0f, Ground + 19f, -214f) + up, "OnTheLintel"),
                (OnGround(-44f, -98f) + up, "RampartCorner"),
                (new Vector3(-9f, CitadelMid, -15f) + up, "Citadel"),
                (OnGround(43f, -30f) + up, "CityAlley"),
                (new Vector3(Islet.Center.x + 2f, Islet.Height, Islet.Center.y + 1f) + up, "FloatingIslet"),
                (new Vector3(-43f, Ground + 9f, 38f + F) + up, "IslandEdge"),
                (new Vector3(-12f, Ground, 129f + F) + up, "ForecourtCorner"),
                (new Vector3(-24f, Ground + 12f, 110f) + up, "ForgeFurnaceCorner"),
                (Flat(ArenaCenter, Ground) + new Vector3(0f, 1.2f, 8.6f) + up, "BehindTheThrone")
            };
            foreach (var (p, name) in fragments)
                Add(SpawnSpotType.SecretFragment, p, $"FragmentSpot_{name}");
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
                RenderSettings.sun = light;
            }
        }

        private const string DefaultSkyPath = "Assets/AllSkyFree/Space_AnotherPlanet/AllSky_Space_AnotherPlanet.mat";

        /// <summary>Pack sky (MapSky) tinted for the map, its sun / moon turned towards the directional light.</summary>
        private static Material SkyMaterial() => MapSky.Apply(AssetFolder + "/M_Sky_ChaosSanctum.mat", S.skybox, DefaultSkyPath, S.skyTint, S.skyExposure,
            S.alignSkyToLight ? MapSky.AlignedRotation(S.sunYaw, S.skyRotation) : S.skyRotation);

        // ================================================================ Props and materials

        private static GameObject Column() => MapSettingsAssets.One(variantRng, S.assets.columns?.Where(c => c != null).ToArray());

        private static void StripColliders(GameObject go)
        {
            if (go == null)
                return;
            foreach (var c in go.GetComponentsInChildren<Collider>(true))
                Object.DestroyImmediate(c);
        }

        private static void Brazier(Transform parent, Vector3 p, float range)
        {
            var root = Group(parent, "Brazier");
            root.position = p;
            Visual(root, "Stand", p + Vector3.up * 0.6f, new Vector3(0.35f, 1.2f, 0.35f), mat.Iron, Quaternion.identity);
            Box(root, "Bowl", p + Vector3.up * 1.3f, new Vector3(1f, 0.3f, 1f), mat.Iron, 45f);
            var flame = Sphere(root, "Flame", p + Vector3.up * 1.7f, 1f, mat.Flame);
            flame.transform.localScale = new Vector3(0.6f, 0.9f, 0.6f);
            flame.GetComponent<Renderer>().shadowCastingMode = ShadowCastingMode.Off;
            PointLight(root, p + Vector3.up * 2.2f, new Color(1f, 0.45f, 0.18f), range * S.brazierRange, 4f);
        }

        private static Materials CreateMaterials()
        {
            var lavaTexture = NoiseTexture("Lava", new Color(0.25f, 0.03f, 0.01f), new Color(1f, 0.45f, 0.08f), 6f, 1f, 1f);
            float hdr = S.lavaBrightness;
            var barriers = new Material[BarrierColors.Length];
            for (int i = 0; i < barriers.Length; i++)
            {
                var c = BarrierColors[i];
                barriers[i] = UnlitMaterial($"Barrier{i}", null, new Color(c.r * 1.8f, c.g * 1.8f, c.b * 1.8f, 0.45f), transparent: true);
            }
            return new Materials
            {
                Basalt = StoneMaterial("Basalt", new Color(0.17f, 0.11f, 0.11f), bricks: false, 0.3f, 0.15f),
                Obsidian = StoneMaterial("Obsidian", new Color(0.09f, 0.06f, 0.08f), bricks: true, 0.6f, 0.7f),
                Iron = StoneMaterial("Iron", new Color(0.42f, 0.12f, 0.06f), bricks: true, 1.2f, 0.4f),
                Bone = PrototypeSceneBuilder.Mat("M_Map_SanctumBone", new Color(0.72f, 0.66f, 0.56f)),
                Flesh = PrototypeSceneBuilder.Mat("M_Map_SanctumFlesh", new Color(0.4f, 0.22f, 0.2f)),
                Flame = PrototypeSceneBuilder.Mat("M_Map_SanctumFlame", new Color(1f, 0.42f, 0.1f), unlit: true),
                Ember = PrototypeSceneBuilder.Mat("M_Map_SanctumEmber", new Color(1f, 0.2f, 0.05f), unlit: true),
                Gold = PrototypeSceneBuilder.Mat("M_Map_SanctumGold", new Color(0.95f, 0.72f, 0.2f)),
                Chain = PrototypeSceneBuilder.Mat("M_Map_SanctumChain", new Color(0.12f, 0.1f, 0.1f)),
                Lava = UnlitMaterial("Lava", lavaTexture, new Color(hdr, hdr, hdr, 1f), transparent: false),
                Barrier = barriers
            };
        }
    }
}
