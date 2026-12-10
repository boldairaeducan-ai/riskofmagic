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
using UnityEngine.Rendering;
using static RiskOfMagic.Editor.MapGeometry;
using Object = UnityEngine.Object;
using Random = System.Random;

namespace RiskOfMagic.Editor
{
    /// <summary>
    /// Tools → Risk of Magic → Maps → Generate Mountain Peak Map: Map_MountainPeak, a lost snowy crest above a sea of clouds
    /// (falling in = back to safe ground with a penalty; enemies die): slender peaks and needles linked by rope bridges (some cut
    /// on some stages) and knife-edge ridges, a forest of rock needles fading into the haze around. The central peak holds a dwarven fortress: gate (collapsed on some stages),
    /// king's hall, cold forge, mine galleries crossing the rock to two exits, ice caves hiding treasure, stairs up to the
    /// battlements (wyvern nest). Hazards: wind gusts on the bridges and the battlements (WindGustZone, tuned in
    /// Configs/Maps/WindGust_MountainPeak), avalanches down three couloirs (push-only PeriodicTrap, 1–2 active per stage).
    /// Secret ledges under the rims hold treasure; expedition camps change per stage. Deterministic; overwrites the scene.
    /// </summary>
    public static class MountainPeakMapGenerator
    {
        public const string SceneName = "Map_MountainPeak";
        private const string Label = "Mountain map";
        private const string WindSettingsPath = "Assets/_Project/Configs/Maps/WindGust_MountainPeak.asset";

        // Terrain: 260 m square centered on the origin; its floor (near 0) stays under the sea of clouds.
        private const float TerrainSize = 320f, TerrainHeight = 160f;
        private const int Resolution = 513;
        private static float Cliff => S.cliffWidth; // horizontal width of a peak's cliff
        private const float CloudY = 12f;        // top of the opaque cloud sea (the kill height is 15)
        private const float NoNavBelow = 24f;    // nobody walks or spawns down there

        /// <summary>Tuning (Configs/Maps/MountainPeakMapSettings.asset, window Tools → Risk of Magic → Maps → Map Generators).</summary>
        private static MountainPeakMapSettings S => settings != null ? settings : settings = MountainPeakMapSettings.Load();
        private static MountainPeakMapSettings settings;

        private sealed class Peak
        {
            public string Name;
            public Vector2 C;
            public float R, Top;
            public Vector3 Center => Flat(C, Top);
            public Vector3 At(float radius, float degrees) => Center + Polar(radius, degrees);
        }

        // The fortress terrace (flank of the northern massif) and a ring of peaks around an empty sky to the south.
        private static readonly Vector2 Void = new(0f, -75f);
        private static readonly Peak Central = new() { Name = "Terrace", C = new Vector2(0f, 0f), R = 36f, Top = 42f };
        private static readonly Peak NorthWest = new() { Name = "NorthWest", C = new Vector2(-52f, -45f), R = 10f, Top = 38f };
        private static readonly Peak West = new() { Name = "West", C = new Vector2(-59f, -85f), R = 17f, Top = 35f };
        private static readonly Peak SouthWest = new() { Name = "SouthWest", C = new Vector2(-34f, -124f), R = 8f, Top = 32f };
        private static readonly Peak South = new() { Name = "South", C = new Vector2(0f, -135f), R = 17f, Top = 30f };
        private static readonly Peak SouthEast = new() { Name = "SouthEast", C = new Vector2(34f, -124f), R = 8f, Top = 33f };
        private static readonly Peak East = new() { Name = "East", C = new Vector2(59f, -85f), R = 17f, Top = 36f };
        private static readonly Peak NorthEast = new() { Name = "NorthEast", C = new Vector2(52f, -45f), R = 10f, Top = 39f };
        private static readonly Peak NeedleWest = new() { Name = "NeedleWest", C = new Vector2(-94f, -62f), R = 6f, Top = 34f };
        private static readonly Peak NeedleEast = new() { Name = "NeedleEast", C = new Vector2(94f, -62f), R = 6f, Top = 34f };
        private static readonly Peak[] Peaks = { Central, NorthWest, West, SouthWest, South, SouthEast, East, NorthEast, NeedleWest, NeedleEast };
        /// <summary>Player spawn sites: the three big ring peaks and the terrace in front of the fortress.</summary>
        private static readonly Peak[] SpawnPeaks = { West, South, East, Central };
        private static readonly Vector2 TerraceSpawn = new(0f, -25f);

        private enum LinkKind { Bridge, CuttableBridge, Ridge }

        /// <summary>
        /// The ring: rope bridges and snowy knife-edge ridges (terrain), plus two dead-end needles: (from, to, kind, wind side).
        /// At most one cuttable bridge is cut per stage (the ring stays connected).
        /// </summary>
        private static readonly (Peak a, Peak b, LinkKind kind, float wind)[] Bridges =
        {
            (Central, NorthWest, LinkKind.CuttableBridge, 1f), (NorthWest, West, LinkKind.Ridge, -1f), (West, SouthWest, LinkKind.Bridge, 1f),
            (SouthWest, South, LinkKind.Ridge, -1f), (South, SouthEast, LinkKind.CuttableBridge, 1f), (SouthEast, East, LinkKind.Bridge, -1f),
            (East, NorthEast, LinkKind.Ridge, 1f), (NorthEast, Central, LinkKind.CuttableBridge, -1f),
            (West, NeedleWest, LinkKind.Bridge, 1f), (East, NeedleEast, LinkKind.Bridge, -1f)
        };

        // The northern massif: its face runs behind the fortress and around the terrace, then plunges into the clouds.
        private static float MassifFace(float x)
        {
            float ax = Mathf.Abs(x);
            return -10f + 16f * Smooth(19f, 23f, ax) + 70f * Smooth(70f, 160f, ax) // recess for the east exit (z 0)
                   + 10f * Smooth(30f, 45f, ax) * (Mathf.PerlinNoise(x * 0.05f + 11f, 4f) - 0.5f);
        }

        /// <summary>Height of the northern massif alone: a jagged wall with ridged summits (no fortress notch).</summary>
        private static float MassifHeight(float x, float z)
        {
            float dz = z - MassifFace(x);
            float rise = Smooth(-6f, 14f, dz);
            float Ridged(float u, float v) => 1f - Mathf.Abs(2f * Mathf.PerlinNoise(u, v) - 1f);
            float top = S.massifHeight * (78f + 32f * Ridged(x * 0.022f + 3f, z * 0.02f + 8f) + 18f * Ridged(x * 0.06f + 1f, z * 0.05f + 4f)
                         + 28f * Smooth(15f, 80f, dz)) * (1f - 0.55f * Smooth(100f, 160f, Mathf.Abs(x)));
            float h = top * rise + rise * (1f - rise) * 14f * (Mathf.PerlinNoise(x * 0.12f, z * 0.12f + 2f) - 0.5f);
            return Mathf.Min(h, TerrainHeight - 2f);
        }

        private static float RidgeHalfWidth => S.ridgeHalfWidth;

        /// <summary>Directions (degrees) of the links leaving a peak.</summary>
        private static IEnumerable<float> LinkAngles(Peak peak)
        {
            foreach (var (a, b, _, _) in Bridges)
                if (a == peak || b == peak)
                {
                    var d = (a == peak ? b.C - a.C : a.C - b.C).normalized;
                    yield return Mathf.Atan2(d.y, d.x) * Mathf.Rad2Deg;
                }
        }

        /// <summary>Angle farthest from the given directions (5° steps).</summary>
        private static float FreestAngle(IEnumerable<float> taken)
        {
            var list = taken.ToList();
            float best = 0f, bestGap = -1f;
            for (float a = 0f; a < 360f; a += 5f)
            {
                float gap = list.Count == 0 ? 180f : list.Min(t => Mathf.Abs(Mathf.DeltaAngle(a, t)));
                if (gap > bestGap)
                {
                    bestGap = gap;
                    best = a;
                }
            }
            return best;
        }

        // Camps (spawn peaks) and secret ledges (three of them), placed away from the links.
        private static float CampAngle(Peak peak) => FreestAngle(LinkAngles(peak));
        private const float LedgeSpan = 36f, LedgeDrop = 5f;
        private static readonly Peak[] LedgePeaks = { South, East, West };

        private static (Peak peak, float from, float to)[] Ledges => LedgePeaks.Select(p =>
        {
            float mid = FreestAngle(LinkAngles(p).Append(CampAngle(p)));
            return (p, mid - LedgeSpan * 0.5f, mid + LedgeSpan * 0.5f);
        }).ToArray();

        // Dwarven fortress carved in the central peak.
        private static float FloorY => Central.Top;
        private const float CellSize = 2f, InnerHeight = 8.5f;
        private static float RoofY => FloorY + InnerHeight + 1.3f; // walkable balcony
        private const float BalconyBack = 0f;                      // the balcony runs from the facade (z -10) to here
        private static readonly Rect Fort = Rect.MinMaxRect(-22f, -10f, 22f, 24f);
        private static readonly Rect Hall = Rect.MinMaxRect(-8f, -8f, 8f, 10f);
        private static readonly Rect Forge = Rect.MinMaxRect(-20f, -4f, -12f, 6f);
        private static readonly (Vector2 c, float r)[] IceCaves = { (new Vector2(17f, -5.5f), 3.2f), (new Vector2(15f, 17f), 4.2f), (new Vector2(-14f, 17f), 4f) };
        private const float TunnelRadius = 2.4f;
        private static readonly (Vector2 a, Vector2 b, float r)[] Tunnels =
        {
            (new Vector2(0f, -13f), new Vector2(0f, -7f), 3.2f), // monumental gate
            (new Vector2(-9f, 1f), new Vector2(-11f, 1f), TunnelRadius),
            (new Vector2(8f, 0f), new Vector2(17f, 0f), TunnelRadius),
            (new Vector2(17f, 0f), new Vector2(25f, 0f), TunnelRadius), // east exit
            (new Vector2(17f, 0f), new Vector2(17f, -5f), TunnelRadius),
            (new Vector2(17f, 0f), new Vector2(15f, 15f), TunnelRadius),
            (new Vector2(5f, 10f), new Vector2(3f, 18f), TunnelRadius),
            (new Vector2(3f, 18f), new Vector2(15f, 17f), TunnelRadius),
            (new Vector2(3f, 18f), new Vector2(-13f, 17f), TunnelRadius),
            (new Vector2(-16f, 6f), new Vector2(-14f, 14f), TunnelRadius)
        };

        // Stairs to the battlements along the east part of the facade (two flights).
        private static Vector3 StairFoot => new(12f, FloorY, -11.6f);
        private static Vector3 StairTurnA => new(23f, FloorY + 5f, -11.6f);
        private static Vector3 StairTurnB => new(23f, FloorY + 5f, -14.6f);
        private static Vector3 StairTop => new(11.6f, RoofY, -14.6f);

        /// <summary>Avalanche couloirs: ground point of the run-out, push direction (degrees, Polar convention).</summary>
        private static readonly (string name, Vector2 p, float dir)[] Couloirs =
        {
            ("West", new Vector2(-31.3f, -1.6f), 250f), ("East", new Vector2(31.3f, -1.6f), 290f), ("Esplanade", new Vector2(-14f, -20.5f), 270f)
        };
        private const float CouloirLength = 17f, CouloirWidth = 8f;

        [MenuItem("Tools/Risk of Magic/Maps/Generate Mountain Peak Map")]
        public static void Generate()
        {
            if (!MapTools.PrefabsReady(out _, out _, out _, out _))
            {
                EditorUtility.DisplayDialog("Mountain map", "Run Tools → Risk of Magic → Build Prototype Scene first (prefabs missing).", "OK");
                return;
            }
            if (!EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo())
                return;
            if (File.Exists(MapTools.ScenePathFor(SceneName)) && !EditorUtility.DisplayDialog("Pic de la montagne",
                    $"{SceneName} existe déjà : la régénérer (le level design fait à la main dans cette scène sera perdu) ?", "Régénérer", "Annuler"))
                return;
            GenerateNow();
            EditorSceneManager.OpenScene(MapTools.ScenePathFor(SceneName));
        }

        /// <summary>Generates Map_MountainPeak with the current settings (no confirmation); returns the scene path.</summary>
        internal static string GenerateNow() => MapTools.CreateMapScene(Spec());

        /// <summary>King's hall (fortress floor): every spawn and spot must walk there (Map Generators validation).</summary>
        internal static Vector3 ValidationReference => new Vector3(0f, FloorY, 2f) * S.mapScale;

        internal static MapTools.MapSpec Spec()
        {
            settings = null; // reload the asset
            var spec = new MapTools.MapSpec
            {
                SceneName = SceneName,
                Scale = S.mapScale,
                // Bottom at 20: below ~15 (kill margin) a fall into the chasm sends players back.
                BoundsCenter = new Vector3(0f, 38f, -70f),
                BoundsSize = new Vector3(220f, 36f, 200f),
                BuildLevel = Build,
                Atmosphere = _ => Atmosphere()
            };
            foreach (var peak in SpawnPeaks)
            {
                var p = peak == Central ? TerraceSpawn : peak.C;
                // Facing the empty sky in the middle of the ring.
                spec.PlayerSpawnSites.Add(new MapTools.SpawnSite(p.x, p.y, Mathf.Atan2(Void.x - p.x, Void.y - p.y) * Mathf.Rad2Deg));
            }
            return spec;
        }

        // ================================================================ Build

        private static Materials mat;
        private static Terrain terrain;
        private static WindGustSettings wind;

        private sealed class Materials
        {
            public Material Rock, DwarfStone, DwarfDark, Wood, Planks, Cloth, Snow, Ice, Metal, Gold, Bone, Flame, Ember, Flake;
            public Material CloudSea, CloudVeil, CloudWisps, CloudPuff;
        }

        private static void Build(Transform level)
        {
            var rng = new Random(S.seed);
            Begin("MountainPeak", "Mountain");
            mat = CreateMaterials();
            wind = LoadWindSettings();
            terrain = CreateTerrain(level);

            Clouds(level);
            var walkable = Group(level, "Walkable");
            foreach (var link in Bridges)
                Link(level, walkable, link.a, link.b, link.kind, link.wind);
            CutBridges(walkable);
            Needles(level, rng);
            Fortress(level, walkable, rng);
            Avalanches(level);
            foreach (var peak in SpawnPeaks.Where(p => p != Central))
                Camp(level, peak, rng);
            foreach (var ledge in Ledges)
                SecretLedge(level, walkable, ledge.peak, ledge.from, ledge.to);
            Boulders(level, rng);
            Spots(level);
            Secret(level);
            AssetDatabase.SaveAssets();
        }

        // ================================================================ Terrain

        private static float Height(float x, float z)
        {
            var p = new Vector2(x, z);
            float h = 1f + 2f * Mathf.PerlinNoise(x * 0.05f + 3f, z * 0.05f + 1f);
            foreach (var peak in Peaks)
            {
                float d = Vector2.Distance(p, peak.C);
                if (d > peak.R + Cliff + 20f)
                    continue;
                // Irregular cliff: its width varies around the peak (the rim itself stays at R).
                float angle = Mathf.Atan2(z - peak.C.y, x - peak.C.x);
                float width = Cliff * (0.6f + Mathf.PerlinNoise(Mathf.Cos(angle) * 1.4f + peak.C.x * 0.1f + 20f, Mathf.Sin(angle) * 1.4f + peak.C.y * 0.1f + 20f));
                float k = Smooth(peak.R, peak.R + width, d);
                float cliff = Mathf.Lerp(peak.Top, 0f, k) + k * (1f - k) * 8f * (Mathf.PerlinNoise(x * 0.17f + 7f, z * 0.17f) - 0.5f);
                // Wide rocky foot, kept under the clouds (a fall never stops above the kill height).
                float foot = Mathf.Min(S.peakFootHeight, CloudY) * (1f - Smooth(peak.R + Cliff, peak.R + Cliff + 18f, d)) * (0.7f + 0.3f * Mathf.PerlinNoise(x * 0.08f, z * 0.08f));
                h = Mathf.Max(h, Mathf.Max(cliff, foot));
            }
            // Snowy knife-edge ridges between some peaks: a flat 5 m crest dropping steeply on both sides.
            foreach (var (a, b, kind, _) in Bridges)
                if (kind == LinkKind.Ridge)
                    h = Mathf.Max(h, RidgeHeight(a, b, p));
            // Northern massif (out of reach): a wall of rock rising behind the terrace; the fortress is carved into its flank.
            h = Mathf.Max(h, MassifHeight(x, z));
            if (RectDistance(p, Fort) < 0.8f)
                h = FloorY; // the fortress notch (walls and the rock plug close it)
            return h;
        }

        private static float RidgeHeight(Peak a, Peak b, Vector2 p)
        {
            Vector2 axis = b.C - a.C;
            float length = axis.magnitude;
            axis /= length;
            float s = Vector2.Dot(p - a.C, axis);
            if (s < 0f || s > length)
                return 0f;
            float t = Mathf.Clamp01((s - a.R) / (length - a.R - b.R));
            float crest = Mathf.Lerp(a.Top, b.Top, t) - 1.2f * Mathf.Sin(t * Mathf.PI);
            float wobble = 1.2f * Mathf.Sin(s * 0.18f) * Mathf.Sin(t * Mathf.PI);
            float lateral = Mathf.Abs(axis.x * (p.y - a.C.y) - axis.y * (p.x - a.C.x) - wobble);
            float k = Smooth(RidgeHalfWidth, RidgeHalfWidth + 7f, lateral);
            return Mathf.Lerp(crest, 0f, k) + k * (1f - k) * 6f * (Mathf.PerlinNoise(p.x * 0.2f, p.y * 0.2f + 5f) - 0.5f);
        }

        private static Terrain CreateTerrain(Transform level)
        {
            var layers = new[]
            {
                TerrainLayerAsset(SceneName, "Snow", new Color(0.86f, 0.9f, 0.95f), new Color(0.74f, 0.8f, 0.88f), 6f, 0.25f),
                TerrainLayerAsset(SceneName, "Rock", new Color(0.24f, 0.25f, 0.29f), new Color(0.13f, 0.14f, 0.17f), 8f),
                TerrainLayerAsset(SceneName, "Scree", new Color(0.18f, 0.19f, 0.23f), new Color(0.1f, 0.11f, 0.14f), 5f)
            };
            return BuildTerrain(level, SceneName, TerrainSize, TerrainHeight, Resolution, Height, layers, (data, maps, zi, xi, u, v) =>
            {
                float x = -TerrainSize * 0.5f + u * TerrainSize, z = -TerrainSize * 0.5f + v * TerrainSize;
                float h = data.GetInterpolatedHeight(u, v);
                float rock = Smooth(30f, 40f, data.GetSteepness(u, v));
                float scree = (1f - Smooth(14f, 22f, h)) * (1f - rock);
                float snow = Mathf.Max(0f, 1f - rock - scree) + 0.15f * Smooth(0.6f, 0.8f, Mathf.PerlinNoise(x * 0.05f, z * 0.05f));
                maps[zi, xi, 0] = snow;
                maps[zi, xi, 1] = rock;
                maps[zi, xi, 2] = scree;
            });
        }

        // ================================================================ Sky: sea of clouds, needles

        /// <summary>
        /// Sea of clouds hiding everything below the peaks: an opaque layer, two drifting veils above it, slow cloud puffs,
        /// all blended into the fog at the horizon. No NavMesh down there.
        /// </summary>
        private static void Clouds(Transform level)
        {
            var root = Group(level, "Clouds");
            CloudLayer(root, "CloudSea", CloudY, 2400f, 40f, mat.CloudSea, new Vector2(0.0015f, 0.0008f) * S.cloudDrift);
            CloudLayer(root, "CloudVeil", CloudY + 5f, 2400f, 26f, mat.CloudVeil, new Vector2(0.004f, 0.002f) * S.cloudDrift);
            CloudLayer(root, "CloudWisps", CloudY + 9f, 1200f, 10f, mat.CloudWisps, new Vector2(-0.003f, 0.0045f) * S.cloudDrift);

            var ps = new GameObject("CloudPuffs").AddComponent<ParticleSystem>();
            ps.transform.SetParent(root, false);
            ps.transform.position = new Vector3(0f, CloudY + 3f, 0f);
            var main = ps.main;
            main.loop = true;
            main.prewarm = true;
            main.startLifetime = new ParticleSystem.MinMaxCurve(40f, 60f);
            main.startSpeed = 0f;
            main.startSize = new ParticleSystem.MinMaxCurve(30f, 70f);
            main.startRotation = new ParticleSystem.MinMaxCurve(0f, Mathf.PI * 2f);
            main.startColor = new Color(1f, 1f, 1f, S.cloudPuffOpacity);
            main.maxParticles = 320;
            main.simulationSpace = ParticleSystemSimulationSpace.World;
            var emission = ps.emission;
            emission.rateOverTime = S.cloudPuffs;
            var shape = ps.shape;
            shape.shapeType = ParticleSystemShapeType.Box;
            shape.scale = new Vector3(520f, 8f, 520f);
            var velocity = ps.velocityOverLifetime;
            velocity.enabled = true;
            velocity.space = ParticleSystemSimulationSpace.World;
            velocity.x = new ParticleSystem.MinMaxCurve(0.6f, 1.6f);
            velocity.y = new ParticleSystem.MinMaxCurve(-0.05f, 0.05f);
            velocity.z = new ParticleSystem.MinMaxCurve(-0.4f, 0.4f);
            var color = ps.colorOverLifetime;
            color.enabled = true;
            var fade = new Gradient();
            fade.SetKeys(new[] { new GradientColorKey(Color.white, 0f), new GradientColorKey(Color.white, 1f) },
                new[] { new GradientAlphaKey(0f, 0f), new GradientAlphaKey(1f, 0.2f), new GradientAlphaKey(1f, 0.8f), new GradientAlphaKey(0f, 1f) });
            color.color = fade;
            var renderer = ps.GetComponent<ParticleSystemRenderer>();
            renderer.sharedMaterial = mat.CloudPuff;
            renderer.renderMode = ParticleSystemRenderMode.HorizontalBillboard;
            renderer.shadowCastingMode = ShadowCastingMode.Off;
            renderer.receiveShadows = false;

            NoNavMeshBelow(root, NoNavBelow, TerrainSize + 40f);
        }

        private static void CloudLayer(Transform root, string name, float y, float size, float tiles, Material material, Vector2 scroll)
        {
            var plane = new GameObject(name);
            plane.transform.SetParent(root, false);
            plane.transform.position = new Vector3(0f, y, 0f);
            plane.AddComponent<MeshFilter>().sharedMesh = QuadMesh($"{name}Quad", size, tiles);
            var renderer = plane.AddComponent<MeshRenderer>();
            renderer.sharedMaterial = material;
            renderer.shadowCastingMode = ShadowCastingMode.Off;
            renderer.receiveShadows = false;
            var scroller = plane.AddComponent<TextureScroll>();
            var so = new SerializedObject(scroller);
            so.FindProperty("speed").vector2Value = scroll;
            so.ApplyModifiedPropertiesWithoutUndo();
        }

        /// <summary>
        /// Rock needles piercing the clouds: thin ones between the playable peaks (solid, never walkable), a forest of far
        /// ones fading into the haze all around. Kept off the peaks, bridges and ridges.
        /// </summary>
        private static void Needles(Transform level, Random rng)
        {
            var root = Group(level, "Needles");
            NotWalkable(root.gameObject);
            var placed = new List<(Vector2 p, float r)>();
            bool Clear(Vector2 p, float radius)
            {
                if (p.y > MassifFace(p.x) - radius - 10f)
                    return false; // in or against the massif
                foreach (var peak in Peaks)
                    if (Vector2.Distance(p, peak.C) < peak.R + Cliff + radius + 3f)
                        return false;
                foreach (var (a, b, _, _) in Bridges)
                    if (DistanceToSegment(p, a.C, b.C) < radius + 8f)
                        return false;
                return placed.All(n => Vector2.Distance(n.p, p) > n.r + radius + 3f);
            }

            // Near: slender, between the peaks; tops from just above the clouds to above the plateaus.
            int near = 0;
            for (int attempt = 0; attempt < 1500 + Mathf.Max(0, S.nearNeedles - 40) * 40 && near < S.nearNeedles; attempt++)
            {
                var p = new Vector2(Range(rng, -115f, 115f), Range(rng, -115f, 115f));
                float radius = Range(rng, 2f, 6.5f);
                if (!Clear(p, radius))
                    continue;
                float top = Range(rng, CloudY + 8f, 50f);
                Needle(root, rng, p, radius, top, solid: true);
                placed.Add((p, radius));
                near++;
            }
            // Horns: a rock spire hugging the cliff of each peak, rising above its rim (summit silhouette), away from the links.
            foreach (var peak in Peaks)
            {
                var taken = LinkAngles(peak).ToList();
                if (SpawnPeaks.Contains(peak))
                    taken.Add(CampAngle(peak));
                taken.AddRange(Ledges.Where(l => l.peak == peak).SelectMany(l => new[] { l.from, l.to }));
                if (peak == Central)
                    taken.AddRange(new[] { -90f, -45f, -135f, 0f, 180f, 45f, 135f }); // gate, stairs, couloirs, corners of the fortress ring
                int count = peak == Central ? 0 : peak.R >= 15f ? 2 : 1; // the massif stands behind the terrace
                for (int i = 0; i < count; i++)
                {
                    float angle = FreestAngle(taken);
                    taken.Add(angle);
                    float radius = peak.R >= 15f ? Range(rng, 6f, 8f) : Range(rng, 4f, 5f);
                    var p = peak.C + Dir(angle) * (peak.R + 1.5f);
                    Needle(root, rng, p, radius, peak.Top + Range(rng, 8f, 16f), solid: true);
                }
            }
            // Far: a crown of tall needles and broken summits up to the horizon.
            int far = 0;
            for (int attempt = 0; attempt < 1500 + Mathf.Max(0, S.farNeedles - 110) * 15 && far < S.farNeedles; attempt++)
            {
                float distance = Range(rng, 125f, 520f);
                var p = Dir(Range(rng, 0f, 360f)) * distance;
                float radius = Range(rng, 4f, 10f) + distance * Range(rng, 0.01f, 0.05f);
                if (!Clear(p, radius))
                    continue;
                float top = Range(rng, 30f, 70f) + distance * Range(rng, 0.02f, 0.14f);
                Needle(root, rng, p, radius, top, solid: false);
                placed.Add((p, radius));
                far++;
            }
        }

        private static void Needle(Transform root, Random rng, Vector2 p, float radius, float top, bool solid)
        {
            const float bottom = -4f;
            var go = new GameObject("Needle");
            go.transform.SetParent(root, false);
            go.transform.SetPositionAndRotation(Flat(p, bottom), Quaternion.Euler(0f, Range(rng, 0f, 360f), 0f));
            var mesh = NeedleMesh(rng, radius, top - bottom, Range(rng, 0.8f, 0.93f));
            go.AddComponent<MeshFilter>().sharedMesh = mesh;
            go.AddComponent<MeshRenderer>().sharedMaterials = new[] { mat.Rock, mat.Snow };
            if (solid)
                go.AddComponent<MeshCollider>().sharedMesh = mesh;
        }

        /// <summary>Faceted, slightly leaning rock cone; faces above the snow line or facing up are snow (second submesh).</summary>
        private static Mesh NeedleMesh(Random rng, float radius, float height, float snowLine)
        {
            const int sides = 9, rings = 10;
            var lean = new Vector3(Range(rng, -1f, 1f), 0f, Range(rng, -1f, 1f)) * radius * 0.6f;
            float exponent = Range(rng, 0.6f, 1.3f);
            bool broken = rng.NextDouble() < S.brokenNeedleShare; // snapped top
            var grid = new Vector3[rings + 1, sides];
            for (int r = 0; r <= rings; r++)
            {
                float t = r / (float)rings;
                for (int s = 0; s < sides; s++)
                {
                    float angle = (s + (r % 2) * 0.5f) * Mathf.PI * 2f / sides;
                    float rad = r == rings ? (broken ? radius * 0.18f : 0f) : radius * Mathf.Pow(1f - t, exponent) * Range(rng, 0.75f, 1.2f);
                    grid[r, s] = new Vector3(Mathf.Cos(angle) * rad, t * height + (r > 0 && r < rings ? Range(rng, -0.4f, 0.4f) * height / rings : 0f),
                        Mathf.Sin(angle) * rad) + lean * (t * t);
                }
            }
            var vertices = new List<Vector3>();
            var uvs = new List<Vector2>();
            var rock = new List<int>();
            var snow = new List<int>();
            void Tri(Vector3 a, Vector3 b, Vector3 c, float t)
            {
                var normal = Vector3.Cross(b - a, c - a).normalized;
                var list = t >= snowLine || normal.y > 0.72f ? snow : rock;
                int i = vertices.Count;
                foreach (var v in new[] { a, b, c })
                {
                    vertices.Add(v);
                    uvs.Add(new Vector2((v.x + v.z) * 0.25f, v.y * 0.25f));
                }
                list.AddRange(new[] { i, i + 1, i + 2 });
            }
            for (int r = 0; r < rings; r++)
            {
                float t = (r + 0.5f) / rings;
                for (int s = 0; s < sides; s++)
                {
                    int n = (s + 1) % sides;
                    var a = grid[r, s];
                    var b = grid[r, n];
                    var c = grid[r + 1, s];
                    var d = grid[r + 1, n];
                    Tri(a, c, b, t);
                    if (r < rings - 1 || broken)
                        Tri(b, c, d, t);
                }
            }
            if (broken)
            {
                var center = Vector3.zero;
                for (int s = 0; s < sides; s++)
                    center += grid[rings, s] / sides;
                for (int s = 0; s < sides; s++)
                {
                    var a = grid[rings, s];
                    var b = grid[rings, (s + 1) % sides];
                    if (Vector3.Cross(b - a, center - a).y > 0f)
                        Tri(a, b, center, 1f);
                    else
                        Tri(a, center, b, 1f);
                }
            }
            var mesh = new Mesh { name = "Needle" };
            mesh.SetVertices(vertices);
            mesh.SetUVs(0, uvs);
            mesh.subMeshCount = 2;
            mesh.SetTriangles(rock, 0);
            mesh.SetTriangles(snow, 1);
            mesh.RecalculateNormals();
            mesh.RecalculateTangents();
            return StoreMesh(mesh);
        }

        // ================================================================ Links: rope bridges and ridges


        /// <summary>Anchor points of a link on both rims.</summary>
        private static (Vector3 a, Vector3 b) Ends(Peak from, Peak to)
        {
            Vector2 dir = (to.C - from.C).normalized;
            return (Flat(from.C + dir * (from.R - 0.8f), from.Top), Flat(to.C - dir * (to.R - 0.8f), to.Top));
        }

        /// <summary>Decks of the cuttable bridges: one variant group, all intact or exactly one snapped (the ring stays connected).</summary>
        private static void CutBridges(Transform walkable)
        {
            var ends = Bridges.Where(l => l.kind == LinkKind.CuttableBridge).Select(l => Ends(l.a, l.b)).ToArray();
            var options = new List<Action<Transform>> { option => { foreach (var (a, b) in ends) Planks(option, a, b, 0f, 1f); } };
            for (int i = 0; i < (S.cutBridges ? ends.Length : 0); i++)
            {
                int cut = i;
                options.Add(option =>
                {
                    for (int j = 0; j < ends.Length; j++)
                    {
                        var (a, b) = ends[j];
                        if (j != cut)
                        {
                            Planks(option, a, b, 0f, 1f);
                            continue;
                        }
                        Planks(option, a, b, 0f, 0.16f);
                        Planks(option, a, b, 0.84f, 1f);
                        Dangling(option, a, b, 0.16f, -1f);
                        Dangling(option, a, b, 0.84f, 1f);
                    }
                });
            }
            Variants(walkable, "CutBridges", false, options.ToArray());
        }
        private static void Link(Transform level, Transform walkable, Peak from, Peak to, LinkKind kind, float windSide)
        {
            Vector2 dir2 = (to.C - from.C).normalized;
            var (a, b) = Ends(from, to);
            string name = $"{(kind == LinkKind.Ridge ? "Ridge" : "Bridge")}_{from.Name}_{to.Name}";
            var flatDir = Flat(dir2, 0f);
            var side = Vector3.Cross(Vector3.up, flatDir);
            float span = Vector2.Distance(new Vector2(a.x, a.z), new Vector2(b.x, b.z));
            int index = Array.FindIndex(Bridges, x => x.a == from && x.b == to);
            // Gusts across the link, alternating sides (ridges are the most exposed).
            GustZone(level, name + "_Wind", (a + b) * 0.5f, side * windSide, new Vector3(span, Mathf.Abs(a.y - b.y) + 6f, kind == LinkKind.Ridge ? 12f : 8f), index * 1.7f);

            if (kind == LinkKind.Ridge)
            {
                // Rocky teeth (gendarmes) down the flanks, snow cornice on the crest edge.
                var deco = Group(level, name + "_Rocks");
                NotWalkable(deco.gameObject);
                var r = new Random(index * 31 + 7);
                for (float d = 4f; d < span - 3f; d += 5f)
                {
                    var p = Vector3.Lerp(a, b, d / span);
                    foreach (float s in new[] { -1f, 1f })
                        if (r.NextDouble() < S.ridgeRocks)
                            PropFit(deco, Pick(r, S.assets.sharpRocks), p + side * (s * Range(r, 4.2f, 5.5f)) - Vector3.up * Range(r, 2.5f, 4f),
                                Range(r, 0f, 360f), Range(r, 2.5f, 4.5f), mat.Rock);
                }
                return;
            }

            if (kind != LinkKind.CuttableBridge)
                Planks(Group(walkable, name), a, b, 0f, 1f); // cuttable decks: CutBridges

            // Anchors: posts on each side.
            var anchors = Group(level, name + "_Anchors");
            NotWalkable(anchors.gameObject);
            foreach (var (p, back) in new[] { (a, -flatDir), (b, flatDir) })
                foreach (float s in new[] { -1f, 1f })
                {
                    var post = p + side * (s * 1.9f) + back * 0.6f;
                    Box(anchors, "AnchorPost", post + Vector3.up * 1.1f, new Vector3(0.45f, 2.4f, 0.45f), mat.Wood);
                }
        }

        /// <summary>Plank deck between t0 and t1 of a→b, with posts and rope handrails (no collider on the ropes).</summary>
        private static void Planks(Transform parent, Vector3 from, Vector3 to, float t0, float t1)
        {
            var a = Vector3.Lerp(from, to, t0);
            var b = Vector3.Lerp(from, to, t1);
            Ramp(parent, "Deck", a, b, 3f, mat.Planks, 0.4f);
            var deco = Group(parent, "Ropes");
            NotWalkable(deco.gameObject);
            Vector3 dir = b - a;
            var side = Vector3.Cross(Vector3.up, new Vector3(dir.x, 0f, dir.z).normalized);
            int posts = Mathf.Max(1, Mathf.RoundToInt(dir.magnitude / 4f));
            for (int i = 0; i <= posts; i++)
            {
                var p = Vector3.Lerp(a, b, i / (float)posts);
                foreach (float s in new[] { -1f, 1f })
                    Visual(deco, "Post", p + side * (s * 1.55f) + Vector3.up * 0.55f, new Vector3(0.14f, 1.2f, 0.14f), mat.Wood, Quaternion.identity);
            }
            foreach (float s in new[] { -1f, 1f })
            {
                Visual(deco, "Rope", (a + b) * 0.5f + side * (s * 1.55f) + Vector3.up * 1.1f, new Vector3(0.06f, 0.06f, dir.magnitude), mat.Wood, Quaternion.LookRotation(dir));
                Visual(deco, "Rope", (a + b) * 0.5f + side * (s * 1.5f) - Vector3.up * 0.25f, new Vector3(0.08f, 0.08f, dir.magnitude), mat.Wood, Quaternion.LookRotation(dir));
            }
        }

        /// <summary>Snapped bridge end: planks hanging down into the void from the stub at t.</summary>
        private static void Dangling(Transform parent, Vector3 from, Vector3 to, float t, float towards)
        {
            var root = Group(parent, "Snapped");
            NotWalkable(root.gameObject);
            var p = Vector3.Lerp(from, to, t);
            var dir = (to - from).normalized * towards;
            var flat = new Vector3(dir.x, 0f, dir.z).normalized;
            var hang = Quaternion.LookRotation(flat) * Quaternion.Euler(72f, 0f, 0f); // tilted down past the stub
            Visual(root, "HangingPlanks", p + flat * 0.4f + hang * Vector3.forward * 3.2f, new Vector3(2.6f, 0.2f, 6.4f), mat.Planks, hang);
            var side = Vector3.Cross(Vector3.up, flat);
            foreach (float s in new[] { -1f, 1f })
                Visual(root, "LooseRope", p + side * (s * 1.5f) + Vector3.down * 2.5f, new Vector3(0.06f, 5f, 0.06f), mat.Wood, Quaternion.Euler(0f, 0f, s * 8f));
        }

        // ================================================================ Wind

        private static WindGustSettings LoadWindSettings()
        {
            var settings = AssetDatabase.LoadAssetAtPath<WindGustSettings>(WindSettingsPath);
            if (settings != null)
                return settings; // tuned by hand: never overwritten
            if (!AssetDatabase.IsValidFolder("Assets/_Project/Configs/Maps"))
                AssetDatabase.CreateFolder("Assets/_Project/Configs", "Maps");
            settings = ScriptableObject.CreateInstance<WindGustSettings>();
            AssetDatabase.CreateAsset(settings, WindSettingsPath);
            return settings;
        }

        /// <summary>WindGustZone at center blowing along direction, box size = (across the wind, height, along the wind), with snow streaks.</summary>
        private static void GustZone(Transform level, string name, Vector3 center, Vector3 direction, Vector3 size, float phase)
        {
            if (!S.windZones)
                return;
            var go = new GameObject(name);
            go.transform.SetParent(level, false);
            go.transform.SetPositionAndRotation(center, Quaternion.LookRotation(direction));

            var ps = new GameObject("Snow").AddComponent<ParticleSystem>();
            ps.transform.SetParent(go.transform, false);
            ps.transform.localPosition = new Vector3(0f, 1.5f, -size.z * 0.5f - 3f);
            var main = ps.main;
            main.startLifetime = new ParticleSystem.MinMaxCurve(0.9f, 1.4f);
            main.startSpeed = 0f;
            main.startSize = new ParticleSystem.MinMaxCurve(0.05f, 0.12f);
            main.maxParticles = 1500;
            main.simulationSpace = ParticleSystemSimulationSpace.World;
            var emission = ps.emission;
            emission.rateOverTime = 0f;
            var shape = ps.shape;
            shape.shapeType = ParticleSystemShapeType.Box;
            shape.scale = new Vector3(size.x, 3f, 1f);
            var velocity = ps.velocityOverLifetime;
            velocity.enabled = true;
            velocity.space = ParticleSystemSimulationSpace.Local;
            velocity.x = new ParticleSystem.MinMaxCurve(-0.5f, 0.5f);
            velocity.y = new ParticleSystem.MinMaxCurve(-0.6f, 0.8f);
            velocity.z = new ParticleSystem.MinMaxCurve(12f, 17f);
            var renderer = ps.GetComponent<ParticleSystemRenderer>();
            renderer.sharedMaterial = mat.Flake;
            renderer.renderMode = ParticleSystemRenderMode.Stretch;
            renderer.velocityScale = 0.08f;
            renderer.shadowCastingMode = ShadowCastingMode.Off;

            var zone = go.AddComponent<WindGustZone>();
            var so = new SerializedObject(zone);
            so.FindProperty("settings").objectReferenceValue = wind;
            so.FindProperty("phaseOffset").floatValue = phase;
            so.FindProperty("zoneCenter").vector3Value = new Vector3(0f, 1.5f, 0f);
            so.FindProperty("zoneSize").vector3Value = size;
            so.FindProperty("snow").objectReferenceValue = ps;
            so.ApplyModifiedPropertiesWithoutUndo();
        }

        // ================================================================ Dwarven fortress

        private static bool FortOpen(Vector2 p)
        {
            if (Hall.Contains(p) || Forge.Contains(p))
                return true;
            foreach (var (c, r) in IceCaves)
                if (Vector2.Distance(p, c) <= r)
                    return true;
            foreach (var (a, b, r) in Tunnels)
                if (DistanceToSegment(p, a, b) <= r)
                    return true;
            return false;
        }

        private static void Fortress(Transform level, Transform walkable, Random rng)
        {
            var root = Group(level, "Fortress");
            var solid = Group(root, "Rock");
            NotWalkable(solid.gameObject);

            // Galleries carved in a 2 m grid: wall cells border the open ones (and close the outside), floor to roof.
            int nx = Mathf.RoundToInt(Fort.width / CellSize), nz = Mathf.RoundToInt(Fort.height / CellSize);
            var open = new bool[nx, nz];
            Vector2 Cell(int i, int j) => Fort.min + new Vector2((i + 0.5f) * CellSize, (j + 0.5f) * CellSize);
            for (int i = 0; i < nx; i++)
                for (int j = 0; j < nz; j++)
                    open[i, j] = FortOpen(Cell(i, j));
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
            float wallBottom = FloorY - 1f, wallTop = FloorY + InnerHeight;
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
                    Box(solid, "Rock", new Vector3((c0.x + c1.x) * 0.5f, (wallBottom + wallTop) * 0.5f, c0.y),
                        new Vector3((i - start) * CellSize, wallTop - wallBottom, CellSize), mat.DwarfStone);
                }
            }

            // Balcony: the front strip of the roof, a crenellated gallery in the cliff (statue, wyvern nest, wind). Behind it
            // a rock plug closes the notch up to the massif.
            var roof = Group(walkable, "Balcony");
            Box(roof, "Roof", new Vector3(Fort.center.x, RoofY - 0.8f, Fort.center.y), new Vector3(Fort.width + 1f, 1.6f, Fort.height + 1f), mat.DwarfDark);
            Merlons(root);
            KingStatue(root, new Vector3(-5f, RoofY, BalconyBack - 4f));
            WyvernNest(root, new Vector3(15f, RoofY, BalconyBack - 4.5f), rng);
            GustZone(level, "Balcony_Wind", new Vector3(Fort.center.x, RoofY, (Fort.yMin + BalconyBack) * 0.5f), Vector3.right,
                new Vector3(BalconyBack - Fort.yMin + 1f, 5f, Fort.width + 4f), 4.5f);
            RockPlug(root, rng);

            Gate(root, level);
            Stairs(walkable, root);
            HallDressing(root);
            ForgeDressing(root);
            foreach (var (c, r) in IceCaves)
                IceCave(root, c, r, rng);

            // Torches along the galleries.
            foreach (var (a, b, _) in Tunnels.Skip(1))
            {
                var m = (a + b) * 0.5f;
                PointLight(root, Flat(m, FloorY + 3.2f), new Color(1f, 0.62f, 0.32f), 9f, 1.6f * S.torchIntensity);
            }
        }

        /// <summary>
        /// Closes the notch above the roof behind the balcony: a cliff rising from the balcony, then the massif's own slopes
        /// (same height function as the terrain), so the fortress reads as carved into the mountain.
        /// </summary>
        private static void RockPlug(Transform root, Random rng)
        {
            const float step = 1.5f, lean = 3f;
            float x0 = Fort.xMin - 1.5f, x1 = Fort.xMax + 1.5f, zTop = BalconyBack + 1f + lean, zBack = Fort.yMax + 1.5f;
            int nx = Mathf.CeilToInt((x1 - x0) / step), nz = Mathf.CeilToInt((zBack - zTop) / step), ny = 14;
            float X(int i) => Mathf.Lerp(x0, x1, i / (float)nx);
            float Jitter(float x, float y) => 1.4f * Mathf.PerlinNoise(x * 0.3f + 5f, y * 0.3f + 9f);

            var vertices = new List<Vector3>();
            var rock = new List<int>();
            var snow = new List<int>();
            void Tri(Vector3 a, Vector3 b, Vector3 c, Vector3 outward)
            {
                var normal = Vector3.Cross(b - a, c - a);
                if (Vector3.Dot(normal, outward) < 0f)
                    (b, c) = (c, b);
                var list = normal.normalized.y > 0.6f ? snow : rock;
                foreach (var v in new[] { a, b, c })
                {
                    list.Add(vertices.Count);
                    vertices.Add(v);
                }
            }
            void Quad(Vector3 a, Vector3 b, Vector3 c, Vector3 d, Vector3 outward)
            {
                Tri(a, b, c, outward);
                Tri(a, c, d, outward);
            }

            // Cliff face above the balcony (leaning back, rough).
            var face = new Vector3[nx + 1, ny + 1];
            for (int i = 0; i <= nx; i++)
            {
                float x = X(i), top = MassifHeight(x, zTop);
                for (int j = 0; j <= ny; j++)
                {
                    float t = j / (float)ny;
                    float y = Mathf.Lerp(RoofY - 0.5f, top, t);
                    face[i, j] = new Vector3(x, y, BalconyBack + 0.2f + lean * t + (j == ny ? 0f : Jitter(x, y)));
                }
            }
            for (int i = 0; i < nx; i++)
                for (int j = 0; j < ny; j++)
                    Quad(face[i, j], face[i + 1, j], face[i + 1, j + 1], face[i, j + 1], Vector3.back);

            // Massif slopes over the notch.
            var slope = new Vector3[nx + 1, nz + 1];
            for (int i = 0; i <= nx; i++)
                for (int k = 0; k <= nz; k++)
                {
                    float z = Mathf.Lerp(zTop, zBack, k / (float)nz);
                    slope[i, k] = new Vector3(X(i), MassifHeight(X(i), z), z);
                }
            for (int i = 0; i < nx; i++)
                for (int k = 0; k < nz; k++)
                    Quad(slope[i, k], slope[i + 1, k], slope[i + 1, k + 1], slope[i, k + 1], Vector3.up);

            var mesh = new Mesh { name = "MountainPeak_RockPlug", indexFormat = UnityEngine.Rendering.IndexFormat.UInt32 };
            mesh.SetVertices(vertices);
            mesh.subMeshCount = 2;
            mesh.SetTriangles(rock, 0);
            mesh.SetTriangles(snow, 1);
            mesh.RecalculateNormals();
            mesh.RecalculateBounds();
            mesh = StoreMesh(mesh);

            var plug = Group(root, "RockPlug");
            NotWalkable(plug.gameObject);
            var go = new GameObject("Cliff");
            go.transform.SetParent(plug, false);
            go.AddComponent<MeshFilter>().sharedMesh = mesh;
            go.AddComponent<MeshRenderer>().sharedMaterials = new[] { mat.Rock, mat.Snow };
            go.AddComponent<MeshCollider>().sharedMesh = mesh;
            for (int i = 0; i < S.balconyBoulders; i++)
            {
                var p = new Vector3(Range(rng, Fort.xMin + 3f, Fort.xMax - 3f), RoofY, BalconyBack + 1.2f);
                PropFit(plug, Pick(rng, S.assets.blockRocks), p, Range(rng, 0f, 360f), Range(rng, 2.5f, 4f), mat.Rock);
            }
        }

        private static void Merlons(Transform root)
        {
            var group = Group(root, "Merlons");
            NotWalkable(group.gameObject);
            float y = RoofY + 0.8f;
            void Row(Vector2 a, Vector2 b)
            {
                float length = Vector2.Distance(a, b);
                for (float d = 1.5f; d < length - 1f; d += 3.2f)
                {
                    var p = Vector2.Lerp(a, b, d / length);
                    if (Mathf.Abs(p.x - 9.8f) < 2.6f && p.y < Fort.yMin + 1f)
                        continue; // stair landing
                    if (Couloirs.Any(c => Vector2.Distance(CouloirTop(c), p) < 4.5f))
                        continue; // couloir heads
                    Box(group, "Merlon", Flat(p, y), new Vector3(1.4f, 1.6f, 1.4f), mat.DwarfStone);
                }
            }
            float x0 = Fort.xMin - 0.1f, x1 = Fort.xMax + 0.1f, z0 = Fort.yMin - 0.1f;
            Row(new Vector2(x0, z0), new Vector2(x1, z0));
            Row(new Vector2(x1, z0), new Vector2(x1, BalconyBack));
            Row(new Vector2(x0, BalconyBack), new Vector2(x0, z0));
        }

        private static void KingStatue(Transform root, Vector3 p)
        {
            var statue = Group(root, "KingStatue");
            NotWalkable(statue.gameObject);
            Box(statue, "Plinth", p + Vector3.up * 0.6f, new Vector3(3.6f, 1.2f, 3.6f), mat.DwarfDark);
            Box(statue, "Body", p + Vector3.up * 3.2f, new Vector3(2.4f, 4f, 1.6f), mat.DwarfStone);
            Box(statue, "Beard", p + new Vector3(0f, 3.6f, -0.9f), new Vector3(1.4f, 2.2f, 0.4f), mat.DwarfStone);
            Box(statue, "Head", p + Vector3.up * 5.8f, new Vector3(1.4f, 1.3f, 1.3f), mat.DwarfStone);
            Box(statue, "Crown", p + Vector3.up * 6.65f, new Vector3(1.5f, 0.4f, 1.4f), mat.Gold);
            Visual(statue, "AxeHaft", p + new Vector3(1.6f, 3.6f, -0.4f), new Vector3(0.25f, 5.5f, 0.25f), mat.Wood, Quaternion.identity);
            Visual(statue, "AxeHead", p + new Vector3(1.6f, 5.9f, -0.4f), new Vector3(0.2f, 1.2f, 1.6f), mat.Metal, Quaternion.identity);
        }

        private static void WyvernNest(Transform root, Vector3 c, Random rng)
        {
            var nest = Group(root, "WyvernNest");
            NotWalkable(nest.gameObject);
            for (int i = 0; i < 14; i++)
            {
                float a = i * 360f / 14f + Range(rng, -6f, 6f);
                var p = c + Polar(3.6f, a);
                var tilt = Quaternion.LookRotation(Polar(1f, a) + Vector3.up * 1.6f);
                Visual(nest, "Bone", p + Vector3.up * 0.9f, new Vector3(0.3f, 0.3f, Range(rng, 1.8f, 2.8f)), mat.Bone, tilt);
            }
            for (int i = 0; i < 3; i++)
            {
                var egg = Sphere(nest, "Egg", c + Polar(1.1f, i * 120f + 20f) + Vector3.up * 0.45f, 0.9f, mat.Ice);
                egg.transform.localScale = new Vector3(0.8f, 1.05f, 0.8f);
            }
            PointLight(nest, c + Vector3.up * 1.2f, new Color(0.55f, 0.8f, 1f), 7f, 2f);
        }

        private static void Gate(Transform root, Transform level)
        {
            var gate = Group(root, "Gate");
            NotWalkable(gate.gameObject);
            float z = Fort.yMin - 1.2f;
            foreach (float s in new[] { -1f, 1f })
                Box(gate, "GatePillar", new Vector3(s * 5.4f, FloorY + 6f, z), new Vector3(2.4f, 12f, 2.4f), mat.DwarfDark);
            Box(gate, "Lintel", new Vector3(0f, FloorY + 11f, z), new Vector3(13.2f, 2f, 2.6f), mat.DwarfDark);
            Box(gate, "Rune", new Vector3(0f, FloorY + 11f, z - 1.35f), new Vector3(4f, 0.8f, 0.1f), mat.Ember);
            // Guardian statue on the west side (the stairs climb on the east side).
            Box(gate, "GuardianPlinth", new Vector3(-10f, FloorY + 0.7f, z - 1.5f), new Vector3(3f, 1.4f, 3f), mat.DwarfDark);
            Box(gate, "Guardian", new Vector3(-10f, FloorY + 4f, z - 1.5f), new Vector3(2f, 5.2f, 1.6f), mat.DwarfStone);
            Box(gate, "GuardianHelm", new Vector3(-10f, FloorY + 7.2f, z - 1.5f), new Vector3(1.5f, 1.3f, 1.5f), mat.Metal);
            Brazier(gate, new Vector3(-3.6f, FloorY, z - 3f), 14f);
            Brazier(gate, new Vector3(3.6f, FloorY, z - 3f), 14f);

            // Collapsed on some stages: rubble fills the gate, the way in is through the mine exits.
            Variants(level, "GateState", false,
                _ => { },
                When(S.gateCollapse, option =>
                {
                    NotWalkable(option.gameObject);
                    var r = new Random(91);
                    for (int i = 0; i < 6; i++)
                    {
                        var p = new Vector3(Range(r, -3f, 3f), FloorY, Fort.yMin + Range(r, -2.5f, 1.5f));
                        PropFit(option, Pick(r, S.assets.blockRocks), p, Range(r, 0f, 360f), Range(r, 3f, 5f), mat.Rock);
                    }
                    Box(option, "Rubble", new Vector3(0f, FloorY + 2.5f, Fort.yMin), new Vector3(7.5f, 5f, 3f), mat.Rock);
                    Box(option, "RubbleSlope", new Vector3(0f, FloorY + 1f, Fort.yMin - 2.6f), new Vector3(8f, 2f, 3f), mat.Rock, 0f);
                }));
        }

        private static void Stairs(Transform walkable, Transform root)
        {
            var stairs = Group(walkable, "Stairs");
            Ramp(stairs, "Flight_1", StairFoot, StairTurnA, 2.6f, mat.DwarfStone);
            Box(stairs, "Landing_1", new Vector3(24.8f, StairTurnA.y - 0.4f, -13.1f), new Vector3(3.6f, 0.8f, 5.8f), mat.DwarfStone);
            Ramp(stairs, "Flight_2", StairTurnB, StairTop, 2.6f, mat.DwarfStone);
            Box(stairs, "Landing_2", new Vector3(9.8f, RoofY - 0.4f, -12.9f), new Vector3(3.6f, 0.8f, 6f), mat.DwarfStone);
            var deco = Group(root, "StairSupports");
            NotWalkable(deco.gameObject);
            foreach (var p in new[] { new Vector3(24.8f, 0f, -15.4f), new Vector3(9.8f, 0f, -15.2f), new Vector3(17.5f, 0f, -15.1f) })
            {
                float top = p.x > 23f ? StairTurnA.y - 0.8f : p.x < 11f ? RoofY - 0.8f : (StairTurnB.y + StairTop.y) * 0.5f - 0.9f;
                Box(deco, "Pillar", new Vector3(p.x, (FloorY + top) * 0.5f, p.z), new Vector3(1f, top - FloorY, 1f), mat.DwarfDark);
            }
        }

        private static void HallDressing(Transform root)
        {
            var hall = Group(root, "KingsHall");
            NotWalkable(hall.gameObject);
            foreach (float x in new[] { -5f, 5f })
                foreach (float z in new[] { -4f, 1f, 6f })
                {
                    Cylinder(hall, "Column", new Vector3(x, FloorY, z), 1.5f, InnerHeight, mat.DwarfDark);
                    Box(hall, "Capital", new Vector3(x, FloorY + InnerHeight - 0.4f, z), new Vector3(2.2f, 0.8f, 2.2f), mat.DwarfStone);
                }
            Box(hall, "Dais", new Vector3(-0.5f, FloorY + 0.3f, 8.6f), new Vector3(6f, 0.6f, 2.8f), mat.DwarfStone);
            Box(hall, "Throne", new Vector3(-0.5f, FloorY + 2f, 9.3f), new Vector3(1.8f, 2.8f, 1.2f), mat.DwarfDark);
            Box(hall, "ThroneBack", new Vector3(-0.5f, FloorY + 3.9f, 9.75f), new Vector3(2.2f, 2.2f, 0.4f), mat.Gold);
            foreach (var p in new[] { new Vector3(-7f, FloorY, -7f), new Vector3(7f, FloorY, -7f), new Vector3(-7f, FloorY, 9f), new Vector3(7f, FloorY, 9f) })
                Brazier(hall, p, 12f);
            foreach (float x in new[] { -7.9f, 7.9f })
                Visual(hall, "Banner", new Vector3(x, FloorY + 5f, 3.5f), new Vector3(0.08f, 4f, 2f), mat.Cloth, Quaternion.identity);
        }

        private static void ForgeDressing(Transform root)
        {
            var forge = Group(root, "Forge");
            NotWalkable(forge.gameObject);
            Box(forge, "Furnace", new Vector3(-18.4f, FloorY + 1.6f, -2.4f), new Vector3(3f, 3.2f, 2.8f), mat.DwarfDark);
            Visual(forge, "Embers", new Vector3(-18.4f, FloorY + 1f, -0.95f), new Vector3(1.6f, 0.8f, 0.1f), mat.Ember, Quaternion.identity);
            Box(forge, "Chimney", new Vector3(-18.4f, FloorY + 5.8f, -2.4f), new Vector3(1.6f, 5.2f, 1.6f), mat.DwarfDark);
            Box(forge, "Anvil", new Vector3(-15f, FloorY + 0.55f, 0f), new Vector3(1.4f, 1.1f, 0.7f), mat.Metal);
            Box(forge, "Quench", new Vector3(-13.4f, FloorY + 0.4f, 4.6f), new Vector3(1.6f, 0.8f, 1f), mat.Wood);
            PointLight(forge, new Vector3(-18.4f, FloorY + 1.4f, 0f), new Color(1f, 0.38f, 0.12f), 9f, 2.4f);
        }

        private static void IceCave(Transform root, Vector2 c, float r, Random rng)
        {
            var cave = Group(root, "IceCave");
            NotWalkable(cave.gameObject);
            Visual(cave, "IceFloor", Flat(c, FloorY + 0.03f), new Vector3(r * 1.6f, 0.06f, r * 1.6f), mat.Ice, Quaternion.Euler(0f, Range(rng, 0f, 90f), 0f));
            int count = Mathf.RoundToInt(r * 3f);
            for (int i = 0; i < count; i++)
            {
                float a = Range(rng, 0f, 360f);
                var p = Flat(c, FloorY) + Polar(r - 0.4f, a);
                if (Tunnels.Any(t => DistanceToSegment(new Vector2(p.x, p.z), t.a, t.b) < t.r + 0.3f))
                    continue;
                float h = Range(rng, 1.2f, 3.4f);
                var tilt = Quaternion.Euler(Range(rng, -18f, 18f), Range(rng, 0f, 360f), Range(rng, -18f, 18f));
                Visual(cave, "Crystal", p + Vector3.up * (h * 0.4f), new Vector3(0.5f, h, 0.5f), mat.Ice, tilt);
                Visual(cave, "Icicle", p + Vector3.up * (InnerHeight - h * 0.3f), new Vector3(0.3f, h * 0.7f, 0.3f), mat.Ice, Quaternion.Euler(180f, Range(rng, 0f, 360f), 0f));
            }
            PointLight(cave, Flat(c, FloorY + 2.5f), new Color(0.45f, 0.75f, 1f), r + 6f, 2.2f);
        }

        // ================================================================ Avalanches

        private static Vector2 CouloirTop((string name, Vector2 p, float dir) c) => c.p - Dir(c.dir) * (CouloirLength * 0.5f + 1f);

        /// <summary>Three couloirs off the fortress (snow tongue, rocks flanking the head); one or two active per stage.</summary>
        private static void Avalanches(Transform level)
        {
            var root = Group(level, "Couloirs");
            NotWalkable(root.gameObject);
            var r = new Random(23);
            foreach (var c in Couloirs)
            {
                var forward = Flat(Dir(c.dir), 0f);
                var side = Vector3.Cross(Vector3.up, forward);
                var ground = Flat(c.p, FloorY);
                Visual(root, $"SnowTongue_{c.name}", ground - forward * 1.5f + Vector3.up * 0.04f, new Vector3(CouloirWidth - 1f, 0.08f, CouloirLength - 3f), mat.Snow, Quaternion.LookRotation(forward));
                var head = Flat(CouloirTop(c), RoofY);
                var cornice = Sphere(root, $"Cornice_{c.name}", head + Vector3.up * 0.5f, 1f, mat.Snow);
                cornice.transform.localScale = new Vector3(6f, 1.8f, 5f);
                foreach (float s in new[] { -1f, 1f })
                    PropFit(root, Pick(r, S.assets.sharpRocks), head + side * (s * 4.2f) - Vector3.up * 0.5f, Range(r, 0f, 360f), Range(r, 3.5f, 5f), mat.Rock);
            }
            if (!S.avalanches)
                return;
            var options = new[] { new[] { 0 }, new[] { 1 }, new[] { 2 }, new[] { 0, 1 }, new[] { 1, 2 }, new[] { 0, 2 } }
                .Where(set => S.twoAvalanches || set.Length == 1).ToArray();
            Variants(level, "Avalanches", false, options.Select(set => (Action<Transform>)(option =>
            {
                foreach (int i in set)
                    Avalanche(option, Couloirs[i], i * 4f);
            })).ToArray());
        }

        private static void Avalanche(Transform parent, (string name, Vector2 p, float dir) c, float phase)
        {
            var forward = Flat(Dir(c.dir), 0f);
            var go = new GameObject($"Avalanche_{c.name}");
            go.transform.SetParent(parent, false);
            go.transform.SetPositionAndRotation(Flat(c.p, FloorY), Quaternion.LookRotation(forward));

            // Warning: powder pouring from the cornice.
            var warn = Powder(go.transform, "Warning", new Vector3(0f, RoofY - FloorY + 0.5f, -CouloirLength * 0.5f - 1f), 3f, 70f);
            // Slide: a snow wave from the cornice down across the run-out (hidden once over).
            var active = new GameObject("Slide");
            active.transform.SetParent(go.transform, false);
            var wave = Sphere(active.transform, "Wave", go.transform.position, 1f, mat.Snow);
            wave.transform.localScale = new Vector3(CouloirWidth, 3f, 6f);
            wave.transform.localRotation = Quaternion.identity;
            Powder(wave.transform, "Spray", Vector3.zero, 0.5f, 120f).transform.localScale = new Vector3(1f / CouloirWidth, 1f / 3f, 1f / 6f);
            warn.SetActive(false);
            active.SetActive(false);

            var trap = go.AddComponent<PeriodicTrap>();
            var so = new SerializedObject(trap);
            so.FindProperty("period").floatValue = S.avalanchePeriod;
            so.FindProperty("phaseOffset").floatValue = phase;
            so.FindProperty("warnDuration").floatValue = S.avalancheWarning;
            so.FindProperty("activeDuration").floatValue = 1.8f;
            so.FindProperty("mover").objectReferenceValue = wave.transform;
            so.FindProperty("restLocalPosition").vector3Value = new Vector3(0f, RoofY - FloorY - 1f, -CouloirLength * 0.5f - 2f);
            so.FindProperty("activeLocalPosition").vector3Value = new Vector3(0f, 0.6f, CouloirLength * 0.5f + 2f);
            so.FindProperty("strikeTime").floatValue = 1.3f;
            so.FindProperty("returnTime").floatValue = 0.05f;
            so.FindProperty("warnShake").floatValue = 0f;
            so.FindProperty("warnVisual").objectReferenceValue = warn;
            so.FindProperty("activeVisual").objectReferenceValue = active;
            so.FindProperty("zoneCenter").vector3Value = new Vector3(0f, 2f, 0f);
            so.FindProperty("zoneSize").vector3Value = new Vector3(CouloirWidth, 5f, CouloirLength + 2f);
            so.FindProperty("damagePercent").floatValue = 0f;
            so.FindProperty("flatDamage").floatValue = 0f;
            so.FindProperty("tickInterval").floatValue = 0.25f;
            so.FindProperty("damageType").intValue = (int)RiskOfMagic.Combat.DamageType.Physical;
            so.FindProperty("hitsEnemies").boolValue = true;
            so.FindProperty("playerLaunch").floatValue = 0f;
            so.FindProperty("playerPushLocal").vector3Value = new Vector3(0f, 2.5f, S.avalanchePush);
            so.FindProperty("enemyPushDistance").floatValue = 2.5f;
            so.ApplyModifiedPropertiesWithoutUndo();
        }

        private static GameObject Powder(Transform parent, string name, Vector3 localPosition, float radius, float rate)
        {
            var ps = new GameObject(name).AddComponent<ParticleSystem>();
            ps.transform.SetParent(parent, false);
            ps.transform.localPosition = localPosition;
            var main = ps.main;
            main.startLifetime = new ParticleSystem.MinMaxCurve(0.8f, 1.6f);
            main.startSpeed = new ParticleSystem.MinMaxCurve(1f, 3f);
            main.startSize = new ParticleSystem.MinMaxCurve(0.6f, 1.6f);
            main.startColor = new Color(1f, 1f, 1f, 0.6f);
            main.maxParticles = 400;
            main.simulationSpace = ParticleSystemSimulationSpace.World;
            var emission = ps.emission;
            emission.rateOverTime = rate;
            var shape = ps.shape;
            shape.shapeType = ParticleSystemShapeType.Sphere;
            shape.radius = radius;
            var renderer = ps.GetComponent<ParticleSystemRenderer>();
            renderer.sharedMaterial = mat.Flake;
            renderer.shadowCastingMode = ShadowCastingMode.Off;
            return ps.gameObject;
        }

        // ================================================================ Camps, ledges, boulders

        /// <summary>Expedition camp (tents, crates, fire) or barricades only, or nothing, per stage.</summary>
        private static void Camp(Transform level, Peak peak, Random rng)
        {
            float angle = CampAngle(peak);
            var c = peak.Center + Polar(9f, angle);
            var facing = Quaternion.LookRotation(-Polar(1f, angle));
            Variants(level, $"Camp_{peak.Name}", true,
                When(S.campTents, option =>
                {
                    NotWalkable(option.gameObject);
                    foreach (float s in new[] { -1f, 1f })
                        Tent(option, c + facing * new Vector3(s * 3.2f, 0f, 1.5f), facing * Quaternion.Euler(0f, s * 20f, 0f));
                    Campfire(option, c + facing * new Vector3(0f, 0f, -1.5f));
                    for (int i = 0; i < 3; i++)
                        Box(option, "Crate", c + facing * new Vector3(-5.5f + i * 0.2f, 0.5f, -2.5f - i * 1.1f), Vector3.one * 1f, mat.Wood, Range(rng, 0f, 90f));
                    Box(option, "Crate", c + facing * new Vector3(-5.4f, 1.5f, -3.0f), Vector3.one * 0.9f, mat.Wood, 30f);
                    Box(option, "Windbreak", c + facing * new Vector3(0f, 0.7f, -5.5f), new Vector3(6f, 1.4f, 0.5f), mat.Planks, YawOf(facing * Vector3.forward));
                }),
                When(S.campBarricades, option =>
                {
                    NotWalkable(option.gameObject);
                    for (int i = -1; i <= 1; i++)
                    {
                        var p = c + facing * (Quaternion.Euler(0f, i * 35f, 0f) * new Vector3(0f, 0f, 3f));
                        Box(option, "Barricade", p + Vector3.up * 0.65f, new Vector3(3.6f, 1.3f, 0.6f), mat.Planks, YawOf(facing * Vector3.forward) + i * 35f);
                    }
                    Campfire(option, c);
                }));
        }

        private static void Tent(Transform parent, Vector3 p, Quaternion rotation)
        {
            var tent = Group(parent, "Tent");
            tent.SetPositionAndRotation(p, rotation);
            foreach (float s in new[] { -1f, 1f })
            {
                var slab = Visual(tent, "Canvas", Vector3.zero, new Vector3(0.08f, 2.1f, 3f), mat.Cloth, rotation * Quaternion.Euler(0f, 0f, s * 38f));
                slab.transform.localPosition = new Vector3(s * 0.62f, 0.85f, 0f);
            }
            var body = tent.gameObject.AddComponent<BoxCollider>();
            body.center = new Vector3(0f, 0.75f, 0f);
            body.size = new Vector3(2f, 1.5f, 3f);
        }

        private static void Campfire(Transform parent, Vector3 p)
        {
            var fire = Group(parent, "Campfire");
            for (int i = 0; i < 3; i++)
                Visual(fire, "Log", p + Vector3.up * 0.15f, new Vector3(0.22f, 0.22f, 1.3f), mat.Wood, Quaternion.Euler(0f, i * 60f, 0f));
            var flame = Sphere(fire, "Flame", p + Vector3.up * 0.55f, 0.7f, mat.Flame);
            flame.transform.localScale = new Vector3(0.6f, 0.9f, 0.6f);
            flame.GetComponent<Renderer>().shadowCastingMode = ShadowCastingMode.Off;
            PointLight(fire, p + Vector3.up * 1.4f, new Color(1f, 0.6f, 0.3f), 11f, 3f);
        }

        /// <summary>
        /// Secret ledge under a rim: a plank landing juts out at `from`, a narrow path runs down along the cliff (chord kept off
        /// the rock) to a rock shelf at `to`, LedgeDrop below the top, holding a treasure nook.
        /// </summary>
        private static void SecretLedge(Transform level, Transform walkable, Peak peak, float from, float to)
        {
            var root = Group(walkable, $"Ledge_{peak.Name}");
            float half = (to - from) * 0.5f * Mathf.Deg2Rad;
            float radius = (peak.R + 2.2f) / Mathf.Cos(half) + 0.3f;
            var start = peak.At(radius, from);
            var end = peak.At(radius, to) - Vector3.up * LedgeDrop;
            // Landing from the rim out to the path start.
            var inner = peak.At(peak.R - 1.2f, from);
            Ramp(root, "Landing", inner, start, 1.8f, mat.Planks, 0.4f);
            Ramp(root, "Path", start, end, 1.4f, mat.Planks, 0.4f);
            var shelfCenter = peak.At(radius + 1.2f, to) - Vector3.up * LedgeDrop;
            Box(root, "Shelf", shelfCenter - Vector3.up * 1.2f, new Vector3(4.4f, 2.4f, 4.4f), mat.Rock, YawOf(Polar(1f, to)));
            var deco = Group(level, $"Ledge_{peak.Name}_Deco");
            NotWalkable(deco.gameObject);
            foreach (var p in new[] { start, Vector3.Lerp(start, end, 0.5f), end })
                Visual(deco, "Strut", p - Vector3.up * 1.6f, new Vector3(0.2f, 3f, 0.2f), mat.Wood, Quaternion.Euler(0f, 0f, 25f));
        }

        private static Vector3 LedgeTreasure((Peak peak, float from, float to) ledge)
        {
            float half = (ledge.to - ledge.from) * 0.5f * Mathf.Deg2Rad;
            float radius = (ledge.peak.R + 2.2f) / Mathf.Cos(half) + 0.3f;
            return ledge.peak.At(radius + 1.6f, ledge.to) - Vector3.up * LedgeDrop;
        }

        /// <summary>Snowy boulders on the peaks (cover, shelter from the gusts at the bridge heads).</summary>
        private static void Boulders(Transform level, Random rng)
        {
            var root = Group(level, "Boulders");
            NotWalkable(root.gameObject);
            foreach (var peak in Peaks)
            {
                // Two at each bridge head, on the side the wind comes from.
                foreach (var (a, b, _, side) in Bridges)
                {
                    if (a != peak && b != peak)
                        continue;
                    var other = a == peak ? b : a;
                    var toward = Flat((other.C - peak.C).normalized, 0f);
                    var windFrom = -Vector3.Cross(Vector3.up, Flat((b.C - a.C).normalized, 0f)) * side;
                    var p = peak.Center + toward * (peak.R - 4.5f) + windFrom * 3.4f;
                    PropFit(root, Pick(rng, S.assets.blockRocks), p - Vector3.up * 0.3f, Range(rng, 0f, 360f), Range(rng, 2.2f, 3f), mat.Rock);
                }
                if (peak.R < 15f)
                    continue;
                int placed = 0;
                int wanted = peak == Central ? S.terraceBoulders : S.peakBoulders;
                for (int attempt = 0; attempt < 60 + Mathf.Max(0, wanted - 8) * 10 && placed < wanted; attempt++)
                {
                    var p2 = peak.C + Dir(Range(rng, 0f, 360f)) * Range(rng, peak == Central ? 25f : 8f, peak.R - 4f);
                    if (!FreeGround(peak, p2))
                        continue;
                    PropFit(root, Pick(rng, S.assets.blockRocks), Flat(p2, peak.Top - 0.3f), Range(rng, 0f, 360f), Range(rng, 2f, 3.8f), mat.Rock);
                    placed++;
                }
            }
        }

        /// <summary>Room for a prop on a peak top: off the bridge heads, camps, ledges, fortress, couloirs, stairs and spots.</summary>
        private static bool FreeGround(Peak peak, Vector2 p)
        {
            foreach (var (a, b, _, _) in Bridges)
            {
                if (a != peak && b != peak)
                    continue;
                var other = a == peak ? b : a;
                var head = peak.C + (other.C - peak.C).normalized * peak.R;
                if (DistanceToSegment(p, peak.C, head) < 4f)
                    return false;
            }
            if (SpawnPeaks.Contains(peak) && peak != Central && Vector2.Distance(p, peak.C + Dir(CampAngle(peak)) * 9f) < 7f)
                return false;
            if (SpawnPeaks.Contains(peak) && Vector2.Distance(p, peak == Central ? TerraceSpawn : peak.C) < 7f)
                return false;
            foreach (var (lp, from, _) in Ledges)
                if (lp == peak && Vector2.Distance(p, peak.C + Dir(from) * peak.R) < 6f)
                    return false;
            if (peak == Central)
            {
                if (p.y > MassifFace(p.x) - 4f || RectDistance(p, Fort) < 6f || Couloirs.Any(c => Vector2.Distance(p, c.p) < CouloirLength * 0.6f))
                    return false;
                if (p.y < Fort.yMin && p.x > 7f && p.x < 29f && p.y > -19f)
                    return false; // stairs
                if (Mathf.Abs(p.x) < 6f && p.y < Fort.yMin)
                    return false; // gate approach
            }
            foreach (var (_, q) in SpotList())
                if (Vector2.Distance(p, new Vector2(q.x, q.z)) < 4f)
                    return false;
            return true;
        }

        // ================================================================ Gameplay spots

        private static IEnumerable<(SpawnSpotType type, Vector3 p)> SpotList()
        {
            // Teleporter: king's hall, two ring peaks, the far peak, the balcony.
            yield return (SpawnSpotType.Teleporter, new Vector3(0f, FloorY, 2f));
            yield return (SpawnSpotType.Teleporter, SouthEast.Center);
            yield return (SpawnSpotType.Teleporter, NorthWest.Center);
            yield return (SpawnSpotType.Teleporter, new Vector3(5f, RoofY, -5.5f));
            yield return (SpawnSpotType.Teleporter, South.Center);
            yield return (SpawnSpotType.Merchant, new Vector3(-7f, FloorY, -28f));

            // Treasure nooks: forge, three ice caves, three secret ledges.
            yield return (SpawnSpotType.Treasure, new Vector3(-18.4f, FloorY, 2.2f));
            yield return (SpawnSpotType.Treasure, new Vector3(18f, FloorY, -6.5f));
            yield return (SpawnSpotType.Treasure, new Vector3(16.5f, FloorY, 18.8f));
            yield return (SpawnSpotType.Treasure, new Vector3(-15.5f, FloorY, 18.6f));
            foreach (var ledge in Ledges)
                yield return (SpawnSpotType.Treasure, LedgeTreasure(ledge));
            yield return (SpawnSpotType.Treasure, NeedleEast.Center);
            yield return (SpawnSpotType.Interactable, NeedleWest.Center);

            // Shrines and events: outer peaks (away from the camps), esplanade, ring, hall, battlements.
            foreach (var peak in SpawnPeaks.Where(p => p != Central))
            {
                var taken = LinkAngles(peak).Append(CampAngle(peak)).Concat(Ledges.Where(l => l.peak == peak).Select(l => (l.from + l.to) * 0.5f)).ToList();
                float first = FreestAngle(taken);
                yield return (SpawnSpotType.Interactable, peak.At(10.5f, first));
                yield return (SpawnSpotType.Interactable, peak.At(10.5f, FreestAngle(taken.Append(first))));
            }
            yield return (SpawnSpotType.Interactable, new Vector3(26f, FloorY, -24f));
            yield return (SpawnSpotType.Interactable, new Vector3(2.5f, FloorY, -6.5f));
            yield return (SpawnSpotType.Interactable, new Vector3(-15f, RoofY, -5.5f));
            yield return (SpawnSpotType.Interactable, new Vector3(-20f, FloorY, -20f));
        }

        private static void Spots(Transform level)
        {
            var root = Group(level, "SpawnSpots");
            foreach (var (type, p) in SpotList())
                MapTools.AddSpot(root.gameObject, type, p);
            // Gold around the ledge and ice cave nooks.
            if (!S.goldHoards)
                return;
            var rng = new Random(77);
            foreach (var (type, p) in SpotList())
                if (type == SpawnSpotType.Treasure)
                    Hoard(level, p, rng);
        }

        private static void Hoard(Transform level, Vector3 spot, Random rng)
        {
            var root = Group(level, "TreasureHoard");
            NotWalkable(root.gameObject);
            for (int i = 0; i < 3; i++)
            {
                var p = spot + Quaternion.Euler(0f, Range(rng, 0f, 360f), 0f) * Vector3.forward * Range(rng, 1.3f, 1.8f);
                var pile = Sphere(root, "Gold", p, 0.9f, mat.Gold);
                pile.transform.localScale = new Vector3(Range(rng, 0.6f, 1f), Range(rng, 0.22f, 0.4f), Range(rng, 0.6f, 1f));
            }
        }

        /// <summary>Rune secret: the Frost Wyvern. Altars on the nest, a small peak and the north peak; fragments on edges and in the mines.</summary>
        private static void Secret(Transform level)
        {
            var root = Group(level, "Secret");
            var secret = root.gameObject.AddComponent<MapSecret>();
            secret.bossCard = AssetDatabase.LoadAssetAtPath<SpawnCard>("Assets/_Project/Configs/Enemies/SpawnCard_Secret_FrostWyvern.asset");
            void S(SpawnSpotType type, Vector3 p, string name)
            {
                MapTools.AddSpot(root.gameObject, type, p);
                root.GetChild(root.childCount - 1).name = name;
            }
            S(SpawnSpotType.SecretAltar, new Vector3(15f, RoofY, -4.5f), "AltarSpot_WyvernNest");
            S(SpawnSpotType.SecretAltar, SouthEast.At(5f, 300f), "AltarSpot_SouthEastPeak");
            S(SpawnSpotType.SecretAltar, West.At(11f, FreestAngle(LinkAngles(West).Append(CampAngle(West)))), "AltarSpot_WestPeak");
            var up = Vector3.up * 0.6f;
            var fragments = new (Vector3 p, string name)[]
            {
                (LedgeTreasure(Ledges[0]) + Polar(1.4f, 90f) + up, "SouthLedge"),
                (LedgeTreasure(Ledges[2]) + Polar(1.4f, 0f) + up, "WestLedge"),
                (new Vector3(16.5f, FloorY, -6.6f) + up, "IceCaveSouthEast"),
                (new Vector3(-12.5f, FloorY, 19.2f) + up, "IceCaveNorthWest"),
                (new Vector3(-2.6f, FloorY + 0.6f, 9.7f) + up, "BehindTheThrone"),
                (new Vector3(24.8f, FloorY, -13.1f) + up, "UnderTheStairs"),
                (new Vector3(-5f, RoofY + 1.2f, -5.6f) + up, "KingsPlinth"),
                (NorthWest.At(5.5f, FreestAngle(LinkAngles(NorthWest))) + up, "NorthWestEdge"),
                (East.At(14f, FreestAngle(LinkAngles(East).Append(CampAngle(East)))) + up, "EastRim"),
                (new Vector3(-17f, FloorY, 10f) + up, "MineGallery")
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
            if (!S.blizzard)
                return;

            // Periodic blizzard (fog thickens, snow around the camera).
            var weather = new GameObject("Weather_Blizzard");
            var blizzard = weather.AddComponent<BlizzardWeather>();
            var snow = new GameObject("Snow").AddComponent<ParticleSystem>();
            snow.transform.SetParent(weather.transform);
            var main = snow.main;
            main.startLifetime = 3f;
            main.startSpeed = 6f;
            main.startSize = 0.12f;
            main.maxParticles = 4000;
            main.simulationSpace = ParticleSystemSimulationSpace.World;
            var shape = snow.shape;
            shape.shapeType = ParticleSystemShapeType.Box;
            shape.scale = new Vector3(40f, 1f, 40f);
            shape.rotation = new Vector3(90f, 0f, 0f);
            var velocity = snow.velocityOverLifetime;
            velocity.enabled = true;
            velocity.space = ParticleSystemSimulationSpace.World;
            velocity.x = new ParticleSystem.MinMaxCurve(6f, 10f);
            velocity.y = new ParticleSystem.MinMaxCurve(-6f, -4f);
            velocity.z = new ParticleSystem.MinMaxCurve(-2f, 2f);
            snow.GetComponent<ParticleSystemRenderer>().sharedMaterial = mat.Flake;
            var so = new SerializedObject(blizzard);
            so.FindProperty("snow").objectReferenceValue = snow;
            so.FindProperty("fogColor").colorValue = RenderSettings.fogColor;
            so.FindProperty("clearDensity").floatValue = RenderSettings.fogDensity;
            so.ApplyModifiedPropertiesWithoutUndo();
        }

        private static Material SkyMaterial()
        {
            string path = AssetFolder + "/M_Sky_MountainPeak.mat";
            var material = AssetDatabase.LoadAssetAtPath<Material>(path);
            if (material == null)
            {
                material = new Material(Shader.Find("Skybox/Procedural"));
                AssetDatabase.CreateAsset(material, path);
            }
            material.SetFloat("_SunSize", 0.04f);
            material.SetFloat("_AtmosphereThickness", 0.8f);
            material.SetColor("_SkyTint", new Color(0.55f, 0.65f, 0.8f));
            material.SetColor("_GroundColor", new Color(0.84f, 0.88f, 0.94f));
            material.SetFloat("_Exposure", 1.1f);
            EditorUtility.SetDirty(material);
            return material;
        }

        // ================================================================ Props and materials

        private static void Brazier(Transform parent, Vector3 p, float range)
        {
            var root = Group(parent, "Brazier");
            root.position = p;
            Visual(root, "Stand", p + Vector3.up * 0.6f, new Vector3(0.35f, 1.2f, 0.35f), mat.Metal, Quaternion.identity);
            Box(root, "Bowl", p + Vector3.up * 1.3f, new Vector3(1f, 0.3f, 1f), mat.Metal, 45f);
            var flame = Sphere(root, "Flame", p + Vector3.up * 1.7f, 1f, mat.Flame);
            flame.transform.localScale = new Vector3(0.6f, 0.8f, 0.6f);
            flame.GetComponent<Renderer>().shadowCastingMode = ShadowCastingMode.Off;
            PointLight(root, p + Vector3.up * 2.2f, new Color(1f, 0.65f, 0.35f), range * S.brazierRange, 4f);
        }

        private static Materials CreateMaterials()
        {
            var cloud = new Color(0.86f, 0.9f, 0.96f);
            var seaTexture = NoiseTexture("CloudSea", new Color(0.78f, 0.83f, 0.9f), Color.white, 5f, 0.93f, 1f);
            var veilTexture = NoiseTexture("CloudVeil", cloud, Color.white, 4f, 0f, 0.85f);
            var wispTexture = NoiseTexture("CloudWisps", cloud, Color.white, 3f, 0f, 0.55f);
            return new Materials
            {
                Rock = StoneMaterial("Rock", new Color(0.42f, 0.43f, 0.47f), bricks: false, 0.3f, 0.2f),
                DwarfStone = StoneMaterial("DwarfStone", new Color(0.5f, 0.47f, 0.43f), bricks: true, 1f),
                DwarfDark = StoneMaterial("DwarfDark", new Color(0.28f, 0.27f, 0.27f), bricks: false, 0.5f),
                Wood = StoneMaterial("Wood", new Color(0.33f, 0.23f, 0.15f), bricks: true, 2f, 0.15f),
                Planks = StoneMaterial("Planks", new Color(0.42f, 0.31f, 0.2f), bricks: true, 1.5f, 0.15f),
                Cloth = StoneMaterial("Cloth", new Color(0.55f, 0.16f, 0.12f), bricks: false, 0.2f, 0.05f),
                Snow = StoneMaterial("Snow", new Color(0.93f, 0.96f, 1f), bricks: false, 0.2f, 0.45f),
                Ice = UnlitMaterial("Ice", null, new Color(0.55f, 0.85f, 1.25f, 0.7f), transparent: true),
                Metal = PrototypeSceneBuilder.Mat("M_Map_MountainIron", new Color(0.16f, 0.16f, 0.18f)),
                Gold = PrototypeSceneBuilder.Mat("M_Map_MountainGold", new Color(0.95f, 0.72f, 0.2f)),
                Bone = PrototypeSceneBuilder.Mat("M_Map_MountainBone", new Color(0.82f, 0.8f, 0.74f)),
                Flame = PrototypeSceneBuilder.Mat("M_Map_MountainFlame", new Color(1f, 0.55f, 0.15f), unlit: true),
                Ember = PrototypeSceneBuilder.Mat("M_Map_MountainEmber", new Color(1f, 0.32f, 0.08f), unlit: true),
                Flake = PrototypeSceneBuilder.Mat("M_Map_MountainFlake", Color.white, unlit: true),
                CloudSea = UnlitMaterial("CloudSea", seaTexture, Color.white, transparent: false),
                CloudVeil = UnlitMaterial("CloudVeil", veilTexture, new Color(1f, 1f, 1f, 0.9f), transparent: true),
                CloudWisps = UnlitMaterial("CloudWisps", wispTexture, new Color(1f, 1f, 1f, 0.8f), transparent: true),
                CloudPuff = UnlitMaterial("CloudPuff", PuffTexture("CloudPuff"), new Color(1f, 1f, 1f, 0.8f), transparent: true, particles: true)
            };
        }
    }
}
