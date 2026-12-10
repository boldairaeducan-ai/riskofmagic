using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using RiskOfMagic.Maps;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using Object = UnityEngine.Object;
using Random = System.Random;

namespace RiskOfMagic.Editor
{
    /// <summary>
    /// Tools → Risk of Magic → Maps → Generate Map Skeletons: 5 playable greybox maps (placeholders only) with terrain or
    /// blocks, layout variants, SpawnSpots, baked NavMesh, atmosphere. Meant to be replaced by real level design:
    /// existing scenes are only overwritten after confirmation.
    /// </summary>
    public static class MapSkeletons
    {
        private const string MapsFolder = "Assets/_Project/Scenes/Maps";
        private const string TerrainFolder = MapsFolder + "/Terrain";

        private static readonly string[] SceneNames =
        {
            "Map_GrimForest", "Map_Necropolis", "Map_MountainPeak", "Map_VolcanoTomb", "Map_ChaosSanctum"
        };

        [MenuItem("Tools/Risk of Magic/Maps/Generate Map Skeletons")]
        public static void GenerateAll()
        {
            if (!MapTools.PrefabsReady(out _, out _, out _, out _))
            {
                EditorUtility.DisplayDialog("Map skeletons", "Run Tools → Risk of Magic → Build Prototype Scene first (prefabs missing).", "OK");
                return;
            }
            if (!EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo())
                return;

            var specs = new[] { ForestMapGenerator.Spec(), NecropolisMapGenerator.Spec(), MountainPeakMapGenerator.Spec(), VolcanoTombMapGenerator.Spec(), ChaosSanctumMapGenerator.Spec() };
            var existing = specs.Where(s => File.Exists(MapTools.ScenePathFor(s.SceneName))).Select(s => s.SceneName).ToList();
            bool overwrite = existing.Count == 0 || EditorUtility.DisplayDialog("Map skeletons",
                $"Ces cartes existent déjà :\n{string.Join("\n", existing)}\n\nLes écraser (level design perdu) ?", "Écraser", "Garder les existantes");

            Directory.CreateDirectory(TerrainFolder);
            foreach (var spec in specs)
            {
                if (!overwrite && existing.Contains(spec.SceneName))
                    continue;
                MapTools.CreateMapScene(spec);
            }

            if (MapTools.TrySetDefaultRotation(SceneNames))
                Debug.Log("[Risk of Magic] MapRotation set: stage 1 Grim Forest, 2 Necropolis, 3 Mountain Peak, 4 Volcano Tomb, 5 Chaos Sanctum (final).");
            else
                Debug.Log($"[Risk of Magic] MapRotation already customized: add {string.Join(", ", SceneNames)} to Configs/MapRotation yourself.");
            EditorSceneManager.OpenScene(MapTools.ScenePathFor(SceneNames[0]));
        }

        // Grim Forest: ForestMapGenerator (sculpted terrain dressed with the pack assets).

        // Necropolis: NecropolisMapGenerator (ring corridor, side rooms, ziggurat with high walkways).

        // Mountain Peak: MountainPeakMapGenerator (peaks linked by rope bridges over the void, dwarven fortress, wind, avalanches).

        // Volcano Tomb: VolcanoTombMapGenerator (lava lakes, bridges, caves, trapped temple).

        // Chaos Sanctum: ChaosSanctumMapGenerator (hell descent, altars and barriers, floating rocks, pylon arena).

        /// <summary>The greybox maps still generated here (for the spawn site update).</summary>
        internal static IEnumerable<MapTools.MapSpec> SkeletonSpecs()
        {
            yield break;
        }

        // ================================================================ Helpers


        private static Terrain CreateTerrain(Transform parent, string mapName, Vector3 size, Color color, Func<float, float, float> height01)
        {
            const int resolution = 257;
            var data = new TerrainData { heightmapResolution = resolution, size = size };
            var heights = new float[resolution, resolution];
            for (int z = 0; z < resolution; z++)
                for (int x = 0; x < resolution; x++)
                    heights[z, x] = Mathf.Clamp01(height01(x / (resolution - 1f), z / (resolution - 1f)));
            data.SetHeights(0, 0, heights);

            string dataPath = $"{TerrainFolder}/{mapName}_TerrainData.asset";
            string texturePath = $"{TerrainFolder}/{mapName}_Ground.asset";
            string layerPath = $"{TerrainFolder}/{mapName}_Ground.terrainlayer";
            AssetDatabase.DeleteAsset(dataPath);
            AssetDatabase.DeleteAsset(texturePath);
            AssetDatabase.DeleteAsset(layerPath);

            var texture = new Texture2D(4, 4);
            texture.SetPixels(Enumerable.Repeat(color, 16).ToArray());
            texture.Apply();
            AssetDatabase.CreateAsset(texture, texturePath);
            var layer = new TerrainLayer { diffuseTexture = texture, tileSize = new Vector2(10f, 10f) };
            AssetDatabase.CreateAsset(layer, layerPath);
            data.terrainLayers = new[] { layer };
            AssetDatabase.CreateAsset(data, dataPath);

            var go = Terrain.CreateTerrainGameObject(data);
            go.name = "Terrain";
            go.transform.SetParent(parent, false);
            go.transform.position = new Vector3(-size.x * 0.5f, 0f, -size.z * 0.5f);
            var terrain = go.GetComponent<Terrain>();
            terrain.Flush();
            return terrain;
        }

        private static Vector3 OnTerrain(Terrain terrain, float x, float z)
        {
            var p = new Vector3(x, 0f, z);
            p.y = terrain.SampleHeight(p) + terrain.transform.position.y;
            return p;
        }

        private static void Atmosphere(Color fogColor, float fogDensity, Color lightColor, float lightIntensity, Color ambient)
        {
            RenderSettings.fog = true;
            RenderSettings.fogMode = FogMode.ExponentialSquared;
            RenderSettings.fogColor = fogColor;
            RenderSettings.fogDensity = fogDensity;
            RenderSettings.ambientMode = UnityEngine.Rendering.AmbientMode.Flat;
            RenderSettings.ambientLight = ambient;
            foreach (var light in Object.FindObjectsByType<Light>(FindObjectsInactive.Exclude))
            {
                if (light.type != LightType.Directional)
                    continue;
                light.color = lightColor;
                light.intensity = lightIntensity;
            }
        }

        private static Material M(string name, Color color, bool unlit = false) => PrototypeSceneBuilder.Mat("M_Map_" + name, color, unlit);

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

        private static GameObject Block(Transform parent, string name, Vector3 center, Vector3 size, Material material, float yaw = 0f)
        {
            var go = GameObject.CreatePrimitive(PrimitiveType.Cube);
            go.name = name;
            go.transform.SetParent(parent, false);
            go.transform.SetPositionAndRotation(center, Quaternion.Euler(0f, yaw, 0f));
            go.transform.localScale = size;
            go.GetComponent<Renderer>().sharedMaterial = material;
            return go;
        }

        /// <summary>Cylinder standing on basePosition.</summary>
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

        private static GameObject Sphere(Transform parent, string name, Vector3 center, float diameter, Material material)
        {
            var go = GameObject.CreatePrimitive(PrimitiveType.Sphere);
            go.name = name;
            go.transform.SetParent(parent, false);
            go.transform.position = center;
            go.transform.localScale = Vector3.one * diameter;
            go.GetComponent<Renderer>().sharedMaterial = material;
            return go;
        }

        /// <summary>Walkable slab from the top of `from` to the top of `to` (keep it under ~30°).</summary>
        private static GameObject Ramp(Transform parent, string name, Vector3 from, Vector3 to, float width, Material material)
        {
            const float thickness = 0.6f;
            Vector3 dir = to - from;
            var go = GameObject.CreatePrimitive(PrimitiveType.Cube);
            go.name = name;
            go.transform.SetParent(parent, false);
            go.transform.rotation = Quaternion.LookRotation(dir);
            go.transform.position = (from + to) * 0.5f - go.transform.up * (thickness * 0.5f);
            go.transform.localScale = new Vector3(width, thickness, dir.magnitude + 0.5f);
            go.GetComponent<Renderer>().sharedMaterial = material;
            return go;
        }

        private static void Ring(Transform parent, string name, Vector3 center, float radius, int count, Action<Vector3, int> place)
        {
            for (int i = 0; i < count; i++)
            {
                float angle = i * Mathf.PI * 2f / count;
                place(center + new Vector3(Mathf.Cos(angle), 0f, Mathf.Sin(angle)) * radius, i);
            }
        }

        private static void Spot(Transform parent, SpawnSpotType type, Vector3 position) => MapTools.AddSpot(parent.gameObject, type, position);

        private static float Range(Random rng, float min, float max) => min + (float)rng.NextDouble() * (max - min);
    }
}
