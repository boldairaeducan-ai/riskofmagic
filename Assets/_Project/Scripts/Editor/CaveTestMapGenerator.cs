using System.IO;
using RiskOfMagic.Maps;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using static RiskOfMagic.Editor.MapGeometry;
using Object = UnityEngine.Object;

namespace RiskOfMagic.Editor
{
    /// <summary>
    /// Tools → Risk of Magic → Maps → Test → Generate Cave Test Map: Map_CaveTest, a prototype of caves "inside" the terrain.
    /// A hill is crossed by a cave (west entrance → chamber under the summit → east exit), with a shaft opening on the top.
    /// The cave is a signed distance field (tunnel capsules with a flat floor + shaft, noisy walls) meshed with surface nets;
    /// only the part under the terrain is kept, and the terrain gets holes (TerrainData.SetHoles, also in the collider)
    /// where its surface lies inside the cave. The NavMesh bakes the cave mesh collider and the holed terrain together.
    /// </summary>
    public static class CaveTestMapGenerator
    {
        public const string SceneName = "Map_CaveTest";
        private const float TerrainSize = 180f, TerrainHeight = 60f, BaseHeight = 10f;
        private const int Resolution = 513;
        private const float HillHeight = 24f, HillRadiusX = 58f, HillRadiusZ = 42f;
        private const float FloorRatio = 0.6f;    // floor this fraction of the radius below the tunnel axis

        /// <summary>Tunnel node: x/z, floor height, radius.</summary>
        private readonly struct Node
        {
            public readonly float X, Z, Floor, Radius;
            public Node(float x, float z, float floor, float radius) { X = x; Z = z; Floor = floor; Radius = radius; }
            public Vector3 Axis => new(X, Floor + FloorRatio * Radius, Z);
        }

        // West entrance (trench then tunnel) → chamber under the summit → east exit. Floors start 0.1 m under the ground,
        // so the approach is carved into the (flattened) terrain instead of floating above it.
        private static readonly Node[][] Tunnels =
        {
            new[] { new Node(-82f, 4f, 9.9f, 3.2f), new Node(-52f, 2f, 9.9f, 3.2f), new Node(-36f, -3f, 9f, 3.4f), new Node(-18f, 0f, 8f, 3.6f), new Node(0f, 0f, 7f, 9f) },
            new[] { new Node(0f, 0f, 7f, 9f), new Node(18f, 8f, 8f, 3.4f), new Node(36f, 12f, 9.4f, 3.2f), new Node(54f, 14f, 9.9f, 3.2f), new Node(82f, 16f, 9.9f, 3.2f) }
        };
        private static readonly Vector3 ShaftBottom = new(4f, 14f, -3f), ShaftTop = new(4f, 50f, -3f);
        private const float ShaftRadius = 2.6f;

        [MenuItem("Tools/Risk of Magic/Maps/Test/Generate Cave Test Map")]
        public static void Generate()
        {
            if (!MapTools.PrefabsReady(out _, out _, out _, out _))
            {
                EditorUtility.DisplayDialog("Cave test", "Run Tools → Risk of Magic → Build Prototype Scene first (prefabs missing).", "OK");
                return;
            }
            if (!EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo())
                return;
            if (File.Exists(MapTools.ScenePathFor(SceneName)) && !EditorUtility.DisplayDialog("Caverne (test)",
                    $"{SceneName} existe déjà : la régénérer ?", "Régénérer", "Annuler"))
                return;
            MapTools.CreateMapScene(Spec());
            EditorSceneManager.OpenScene(MapTools.ScenePathFor(SceneName));
        }

        private static MapTools.MapSpec Spec()
        {
            var spec = new MapTools.MapSpec
            {
                SceneName = SceneName,
                BoundsCenter = new Vector3(0f, 25f, 0f),
                BoundsSize = new Vector3(170f, 50f, 170f),
                BuildLevel = Build,
                Atmosphere = _ => Atmosphere()
            };
            spec.PlayerSpawnSites.Add(MapTools.SpawnSite.FacingCenter(-72f, -40f));
            spec.PlayerSpawnSites.Add(MapTools.SpawnSite.FacingCenter(70f, -45f));
            spec.PlayerSpawnSites.Add(MapTools.SpawnSite.FacingCenter(-60f, 60f));
            return spec;
        }

        private static void Build(Transform level)
        {
            Begin("CaveTest", "CaveTest");
            var layers = new[]
            {
                TerrainLayerAsset(SceneName, "Grass", new Color(0.22f, 0.27f, 0.16f), new Color(0.15f, 0.19f, 0.11f), 5f),
                TerrainLayerAsset(SceneName, "Rock", new Color(0.3f, 0.29f, 0.27f), new Color(0.18f, 0.17f, 0.16f), 7f)
            };
            BuildTerrain(level, SceneName, TerrainSize, TerrainHeight, Resolution, Height, layers, (data, maps, zi, xi, u, v) =>
            {
                float steep = data.GetSteepness(u, v);
                float rock = Smooth(28f, 40f, steep);
                maps[zi, xi, 0] = 1f - rock;
                maps[zi, xi, 1] = rock;
            });
            CreateCave(level);
            Lights(level);
            Spots(level);
        }

        // ================================================================ Terrain

        private static float Height(float x, float z)
        {
            // Ground noise, flattened along the tunnels so the carved approaches have a clean floor.
            float flatten = Smooth(5f, 12f, DistanceToTunnelsXZ(new Vector2(x, z)));
            float h = BaseHeight + 0.6f * flatten * (Mathf.PerlinNoise(x * 0.04f + 11f, z * 0.04f + 5f) - 0.5f);
            float e = Mathf.Sqrt(x * x / (HillRadiusX * HillRadiusX) + z * z / (HillRadiusZ * HillRadiusZ));
            float hill = HillHeight * (1f - Smooth(0f, 1f, e));
            hill *= 0.85f + 0.3f * Mathf.PerlinNoise(x * 0.05f + 3f, z * 0.05f + 9f);
            return h + hill;
        }

        private static float DistanceToTunnelsXZ(Vector2 p)
        {
            float best = float.MaxValue;
            foreach (var tunnel in Tunnels)
                for (int i = 0; i < tunnel.Length - 1; i++)
                    best = Mathf.Min(best, DistanceToSegment(p, new Vector2(tunnel[i].X, tunnel[i].Z), new Vector2(tunnel[i + 1].X, tunnel[i + 1].Z)));
            return best;
        }

        // ================================================================ Cave (carved by CaveCarver, as a hand-placed CaveShape)

        private static void CreateCave(Transform level)
        {
            var go = new GameObject("Cave");
            go.transform.SetParent(level, false);
            var shape = go.AddComponent<CaveShape>();
            shape.material = StoneMaterial("CaveRock", new Color(0.26f, 0.24f, 0.22f), false, 1f, 0.15f);
            CaveNode chamber = null;
            foreach (var tunnel in Tunnels)
                for (int i = 0; i < tunnel.Length; i++)
                {
                    var n = tunnel[i];
                    if (chamber != null && tunnel == Tunnels[1] && i == 0)
                        continue; // the east tunnel starts at the chamber
                    var node = AddNode(go.transform, n.Axis, n.Radius, true);
                    if (tunnel == Tunnels[1] && i == 1)
                    {
                        node.startsNewBranch = true;
                        node.branchFrom = chamber;
                    }
                    if (n.Radius > 6f)
                        chamber = node;
                }
            AddNode(go.transform, ShaftBottom, ShaftRadius, false).startsNewBranch = true;
            AddNode(go.transform, ShaftTop, ShaftRadius, false);
            AssetDatabase.DeleteAsset($"{AssetFolder}/Cave_Cave.asset"); // previous generation
            CaveCarver.Carve(shape, AssetFolder);
        }

        private static CaveNode AddNode(Transform parent, Vector3 position, float radius, bool floor)
        {
            var go = new GameObject($"Node_{parent.childCount}");
            go.transform.SetParent(parent, false);
            go.transform.position = position;
            var node = go.AddComponent<CaveNode>();
            node.radius = radius;
            node.flatFloor = floor;
            node.floorDepth = FloorRatio;
            return node;
        }

        // ================================================================ Dressing

        private static void Lights(Transform level)
        {
            var group = Group(level, "CaveLights");
            var warm = new Color(1f, 0.62f, 0.3f);
            PointLight(group, new Vector3(0f, 11f, 0f), warm, 18f, 2.5f);
            PointLight(group, new Vector3(-30f, 12f, -2f), warm, 12f, 1.6f);
            PointLight(group, new Vector3(30f, 12f, 11f), warm, 12f, 1.6f);
        }

        private static void Spots(Transform level)
        {
            var root = Group(level, "SpawnSpots");
            MapTools.AddSpot(root.gameObject, SpawnSpotType.Teleporter, new Vector3(-4f, 7.2f, 2f));
            MapTools.AddSpot(root.gameObject, SpawnSpotType.Teleporter, new Vector3(-62f, BaseHeight, 40f));
            MapTools.AddSpot(root.gameObject, SpawnSpotType.Treasure, new Vector3(5f, 7.2f, -5f));
            foreach (var p in new[] { new Vector2(-40f, 50f), new Vector2(40f, 55f), new Vector2(60f, -55f), new Vector2(-20f, -60f), new Vector2(0f, 20f) })
                MapTools.AddSpot(root.gameObject, SpawnSpotType.Interactable, new Vector3(p.x, Height(p.x, p.y), p.y));
        }

        private static void Atmosphere()
        {
            RenderSettings.fog = true;
            RenderSettings.fogMode = FogMode.ExponentialSquared;
            RenderSettings.fogColor = new Color(0.36f, 0.38f, 0.42f);
            RenderSettings.fogDensity = 0.008f;
            foreach (var light in Object.FindObjectsByType<Light>(FindObjectsInactive.Exclude))
            {
                if (light.type != LightType.Directional)
                    continue;
                light.shadows = LightShadows.Soft;
                light.transform.rotation = Quaternion.Euler(45f, 30f, 0f);
            }
        }
    }
}
