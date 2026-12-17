using System.Collections.Generic;
using System.IO;
using System.Linq;
using RiskOfMagic.Flow;
using RiskOfMagic.Maps;
using RiskOfMagic.Networking;
using RiskOfMagic.Player;
using RiskOfMagic.Run;
using Unity.AI.Navigation;
using Unity.Netcode;
using Unity.Netcode.Transports.UTP;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.AI;

namespace RiskOfMagic.Editor
{
    /// <summary>Map authoring: new map scene from a template, validation of the open map, map rotation asset.</summary>
    public static class MapTools
    {
        private const string MapsFolder = "Assets/_Project/Scenes/Maps";
        private const string RotationPath = "Assets/_Project/Configs/MapRotation.asset";
        private const string PlayerPrefabPath = "Assets/_Project/Prefabs/Player.prefab";
        private const string GameSystemsPrefabPath = "Assets/_Project/Prefabs/GameSystems.prefab";
        private const string NetworkPrefabsPath = "Assets/_Project/Configs/NetworkPrefabs.asset";

        /// <summary>Creates the rotation (3 stages using the Prototype map) if missing; never overwrites it.</summary>
        public static MapRotation LoadOrCreateRotation()
        {
            var rotation = AssetDatabase.LoadAssetAtPath<MapRotation>(RotationPath);
            if (rotation != null)
                return rotation;
            rotation = ScriptableObject.CreateInstance<MapRotation>();
            for (int i = 0; i < 3; i++)
                rotation.stages.Add(new MapRotation.StagePool { scenes = { GameFlow.GameScene } });
            AssetDatabase.CreateAsset(rotation, RotationPath);
            return rotation;
        }

        /// <summary>Everything a generated map scene needs; geometry comes from BuildLevel (under the Level root).</summary>
        internal sealed class MapSpec
        {
            public string SceneName;
            public Vector3 BoundsCenter = new(0f, 10f, 0f);
            public Vector3 BoundsSize = new(110f, 40f, 110f);
            /// <summary>Player spawn sites (3–4 per map): one is picked at random each stage, the 4 players stand side by side.</summary>
            public List<SpawnSite> PlayerSpawnSites = new();
            /// <summary>Builds the walkable geometry, variants and SpawnSpots under the Level root.</summary>
            public System.Action<Transform> BuildLevel;
            /// <summary>Optional: lighting, fog, weather (scene is active).</summary>
            public System.Action<Transform> Atmosphere;
            /// <summary>Uniform scale of the whole level around the origin (players keep their size); bounds and spawns follow.</summary>
            public float Scale = 1f;
        }

        /// <summary>Where the players appear: x/z, optional ground height hint (NaN = terrain or highest ground), facing yaw.</summary>
        internal readonly struct SpawnSite
        {
            public readonly Vector3 Position;
            public readonly float Yaw;

            public SpawnSite(Vector3 position, float yaw)
            {
                Position = position;
                Yaw = yaw;
            }

            /// <summary>On the terrain (or the highest ground) at x/z.</summary>
            public SpawnSite(float x, float z, float yaw) : this(new Vector3(x, float.NaN, z), yaw) { }

            /// <summary>Same site in a level scaled around the origin.</summary>
            public SpawnSite Scaled(float scale) => new(Position * scale, Yaw);

            /// <summary>On the terrain at x/z, looking toward the map center.</summary>
            public static SpawnSite FacingCenter(float x, float z) => new(x, z, Mathf.Atan2(-x, -z) * Mathf.Rad2Deg);
        }

        private const float SpawnSpacing = 2.5f;

        /// <summary>
        /// PlayerSpawns root: one child per site (4 points each). With several sites it is a LayoutVariantGroup, so the
        /// stage's layout seed activates one site, the same on every peer. Points are put on the ground of the open scene.
        /// </summary>
        internal static GameObject BuildPlayerSpawns(IReadOnlyList<SpawnSite> sites)
        {
            if (sites == null || sites.Count == 0)
                sites = new[] { new SpawnSite(new Vector3(0f, 0f, -3f), 0f) };
            var root = new GameObject("PlayerSpawns");
            if (sites.Count > 1)
                root.AddComponent<LayoutVariantGroup>();
            for (int s = 0; s < sites.Count; s++)
            {
                var rotation = Quaternion.Euler(0f, sites[s].Yaw, 0f);
                var site = new GameObject($"Site_{(char)('A' + s)}");
                site.transform.SetParent(root.transform, false);
                site.transform.SetPositionAndRotation(Ground(sites[s].Position), rotation);
                for (int i = 0; i < 4; i++)
                {
                    var point = new GameObject($"Spawn_{i}");
                    point.transform.SetParent(site.transform, false);
                    Vector3 p = sites[s].Position + rotation * new Vector3((i - 1.5f) * SpawnSpacing, 0f, 0f);
                    point.transform.SetPositionAndRotation(Ground(p) + Vector3.up * 0.1f, rotation);
                    point.AddComponent<PlayerSpawnPoint>();
                }
            }
            return root;
        }

        /// <summary>Ground under a point: terrain height when y is NaN (else the highest collider), or the floor near y.</summary>
        private static Vector3 Ground(Vector3 p)
        {
            if (float.IsNaN(p.y))
            {
                foreach (var terrain in Object.FindObjectsByType<Terrain>())
                {
                    var origin = terrain.transform.position;
                    var size = terrain.terrainData.size;
                    if (p.x < origin.x || p.z < origin.z || p.x > origin.x + size.x || p.z > origin.z + size.z)
                        continue;
                    return new Vector3(p.x, terrain.SampleHeight(p) + origin.y, p.z);
                }
                return Physics.Raycast(new Vector3(p.x, 300f, p.z), Vector3.down, out var top, 600f, Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore)
                    ? top.point
                    : new Vector3(p.x, 0f, p.z);
            }
            return Physics.Raycast(p + Vector3.up * 2f, Vector3.down, out var hit, 6f, Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore)
                ? hit.point
                : p;
        }

        /// <summary>Every generated map, with its spawn sites.</summary>
        private static IEnumerable<MapSpec> KnownMaps()
        {
            yield return ForestMapGenerator.Spec();
            yield return NecropolisMapGenerator.Spec();
            foreach (var spec in MapSkeletons.SkeletonSpecs())
                yield return spec;
            yield return MountainPeakMapGenerator.Spec();
            yield return VolcanoTombMapGenerator.Spec();
            yield return ChaosSanctumMapGenerator.Spec();
        }

        [MenuItem("Tools/Risk of Magic/Maps/Update Player Spawn Sites (all maps)")]
        public static void UpdateSpawnSites()
        {
            if (!EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo())
                return;
            string previous = EditorSceneManager.GetActiveScene().path;
            foreach (var spec in KnownMaps())
            {
                string path = ScenePathFor(spec.SceneName);
                if (!File.Exists(path))
                    continue;
                var scene = EditorSceneManager.OpenScene(path, OpenSceneMode.Single);
                foreach (var root in scene.GetRootGameObjects())
                    if (root.name == "PlayerSpawns")
                        Object.DestroyImmediate(root);
                Physics.SyncTransforms();
                var spawns = BuildPlayerSpawns(spec.PlayerSpawnSites.Select(s => s.Scaled(spec.Scale > 0.01f ? spec.Scale : 1f)).ToList());
                foreach (var point in spawns.GetComponentsInChildren<PlayerSpawnPoint>(true))
                {
                    var p = point.transform.position;
                    if (!NavMesh.SamplePosition(p, out _, 2f, NavMesh.AllAreas))
                        Debug.LogWarning($"[Map] {spec.SceneName}: {point.transform.parent.name}/{point.name} is not on the NavMesh ({p}).", point);
                    else if (!StageBounds.HasClearance(p, 0.4f, 1.8f))
                        Debug.LogWarning($"[Map] {spec.SceneName}: {point.transform.parent.name}/{point.name} is blocked by a collider ({p}).", point);
                }
                EditorSceneManager.MarkSceneDirty(scene);
                EditorSceneManager.SaveScene(scene);
                Debug.Log($"[Map] {spec.SceneName}: {spec.PlayerSpawnSites.Count} player spawn site(s).");
            }
            if (!string.IsNullOrEmpty(previous) && File.Exists(previous))
                EditorSceneManager.OpenScene(previous);
        }

        internal static bool PrefabsReady(out GameObject player, out GameObject systems, out NetworkPrefabsList prefabList, out GameObject hud)
        {
            player = AssetDatabase.LoadAssetAtPath<GameObject>(PlayerPrefabPath);
            systems = AssetDatabase.LoadAssetAtPath<GameObject>(GameSystemsPrefabPath);
            prefabList = AssetDatabase.LoadAssetAtPath<NetworkPrefabsList>(NetworkPrefabsPath);
            hud = AssetDatabase.LoadAssetAtPath<GameObject>(HudBuilder.PrefabPath);
            return player != null && systems != null && prefabList != null && hud != null;
        }

        internal static string ScenePathFor(string sceneName) => $"{MapsFolder}/{sceneName}.unity";

        [MenuItem("Tools/Risk of Magic/Maps/New Map Scene")]
        public static void CreateMap()
        {
            if (!PrefabsReady(out _, out _, out _, out _))
            {
                EditorUtility.DisplayDialog("New Map", "Run Tools → Risk of Magic → Build Prototype Scene first (prefabs missing).", "OK");
                return;
            }
            if (!EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo())
                return;
            Directory.CreateDirectory(MapsFolder);
            string path = AssetDatabase.GenerateUniqueAssetPath($"{MapsFolder}/Map_New.unity");
            CreateMapScene(new MapSpec
            {
                SceneName = Path.GetFileNameWithoutExtension(path),
                BuildLevel = level =>
                {
                    var ground = GameObject.CreatePrimitive(PrimitiveType.Plane);
                    ground.name = "Ground";
                    ground.transform.SetParent(level);
                    ground.transform.localScale = new Vector3(12f, 1f, 12f);

                    var variants = new GameObject("Variants_Example");
                    variants.transform.SetParent(level);
                    variants.AddComponent<LayoutVariantGroup>();
                    for (int i = 0; i < 2; i++)
                    {
                        var option = new GameObject(i == 0 ? "OptionA" : "OptionB");
                        option.transform.SetParent(variants.transform);
                        var block = GameObject.CreatePrimitive(PrimitiveType.Cube);
                        block.transform.SetParent(option.transform);
                        block.transform.position = new Vector3(i == 0 ? -15f : 15f, 1.5f, 15f);
                        block.transform.localScale = new Vector3(6f, 3f, 6f);
                    }

                    var spots = new GameObject("SpawnSpots");
                    spots.transform.SetParent(level);
                    AddSpot(spots, SpawnSpotType.Teleporter, new Vector3(-40f, 0f, 40f));
                    AddSpot(spots, SpawnSpotType.Teleporter, new Vector3(40f, 0f, 40f));
                    AddSpot(spots, SpawnSpotType.Merchant, new Vector3(0f, 0f, 20f));
                }
            });
        }

        /// <summary>Creates, bakes, saves and adds to the build a map scene. Returns its path (null if prefabs are missing).</summary>
        internal static string CreateMapScene(MapSpec spec)
        {
            if (!PrefabsReady(out var player, out var systems, out var prefabList, out var hud))
                return null;
            Directory.CreateDirectory(MapsFolder);
            string path = ScenePathFor(spec.SceneName);
            var scene = EditorSceneManager.NewScene(NewSceneSetup.DefaultGameObjects, NewSceneMode.Single);
            if (Camera.main != null && Camera.main.TryGetComponent(out AudioListener sceneListener))
                Object.DestroyImmediate(sceneListener); // the local player's camera is the only listener

            // Level root: everything walkable goes under it.
            var level = new GameObject("Level");
            var bounds = level.AddComponent<StageBounds>();
            var boundsSo = new SerializedObject(bounds);
            float scale = spec.Scale > 0.01f ? spec.Scale : 1f;
            boundsSo.FindProperty("center").vector3Value = spec.BoundsCenter * scale;
            boundsSo.FindProperty("size").vector3Value = spec.BoundsSize * scale;
            boundsSo.ApplyModifiedPropertiesWithoutUndo();
            level.AddComponent<MapLayout>();
            level.AddComponent<MapLayoutClientSync>();
            spec.BuildLevel?.Invoke(level.transform);
            if (!Mathf.Approximately(scale, 1f))
                ScaleLevel(level.transform, scale);

            var surface = level.AddComponent<NavMeshSurface>();
            surface.collectObjects = CollectObjects.Children;
            surface.useGeometry = NavMeshCollectGeometry.PhysicsColliders;

            Physics.SyncTransforms();
            BuildPlayerSpawns(spec.PlayerSpawnSites.Select(s => s.Scaled(scale)).ToList());

            var bootstrap = new GameObject("GameBootstrap").AddComponent<GameBootstrap>();
            var so = new SerializedObject(bootstrap);
            so.FindProperty("playerPrefab").objectReferenceValue = player.GetComponent<NetworkObject>();
            var list = so.FindProperty("serverPrefabs");
            list.arraySize = 1;
            list.GetArrayElementAtIndex(0).objectReferenceValue = systems.GetComponent<NetworkObject>();
            so.ApplyModifiedPropertiesWithoutUndo();

            // Direct testing from this scene (discarded when arriving from the menu / previous stage).
            var netGo = new GameObject("NetworkManager");
            var manager = netGo.AddComponent<NetworkManager>();
            var transport = netGo.AddComponent<UnityTransport>();
            netGo.AddComponent<PersistentNetworkManager>();
            manager.NetworkConfig ??= new NetworkConfig();
            manager.NetworkConfig.NetworkTransport = transport;
            manager.NetworkConfig.PlayerPrefab = null;
            manager.NetworkConfig.Prefabs.NetworkPrefabsLists.Clear();
            manager.NetworkConfig.Prefabs.NetworkPrefabsLists.Add(prefabList);

            PrefabUtility.InstantiatePrefab(hud);
            new GameObject("EventSystem", typeof(UnityEngine.EventSystems.EventSystem), typeof(UnityEngine.InputSystem.UI.InputSystemUIInputModule));
            spec.Atmosphere?.Invoke(level.transform);
            AddMapMusic(spec.SceneName);
            PostProcessBuilder.AddVolumes(scene, spec.SceneName);

            AmbiencePreview.SetupCamera(scene);
            Physics.SyncTransforms();
            surface.BuildNavMesh();
            EditorSceneManager.SaveScene(scene, path);
            if (surface.navMeshData != null)
            {
                string navPath = Path.ChangeExtension(path, null) + "_NavMesh.asset";
                AssetDatabase.DeleteAsset(navPath);
                AssetDatabase.CreateAsset(surface.navMeshData, navPath);
                EditorSceneManager.SaveScene(scene, path);
            }
            AmbiencePreview.BakeEnvironment(scene); // skybox reflections / ambient as in the game

            var buildScenes = EditorBuildSettings.scenes.ToList();
            if (!buildScenes.Any(s => s.path == path))
            {
                buildScenes.Add(new EditorBuildSettingsScene(path, true));
                EditorBuildSettings.scenes = buildScenes.ToArray();
            }
            Debug.Log($"[Risk of Magic] Map created at {path} (in the build). Add '{spec.SceneName}' to {RotationPath} to play it.");
            return path;
        }

        /// <summary>
        /// Scales the generated level uniformly around the origin: every direct child moves and grows, terrains are resized
        /// (their transform scale is ignored) and resampled so their height and splat detail per metre stays the same,
        /// generated meshes (world-scaled UVs) get their UVs scaled so textures keep their density, and the world-space
        /// values that do not follow a transform are scaled too.
        /// </summary>
        private static void ScaleLevel(Transform level, float scale)
        {
            var terrains = level.GetComponentsInChildren<Terrain>(true);
            foreach (var terrain in terrains)
                terrain.transform.SetParent(level, true);
            for (int i = 0; i < level.childCount; i++)
            {
                var child = level.GetChild(i);
                if (child.TryGetComponent(out Terrain terrain))
                {
                    ResampleTerrain(terrain.terrainData, scale);
                    terrain.terrainData.size *= scale;
                    terrain.basemapDistance = Mathf.Max(terrain.basemapDistance, 250f * scale); // far splat blend stays sharp
                    child.localPosition *= scale;
                    EditorUtility.SetDirty(terrain.terrainData);
                    terrain.Flush();
                    continue;
                }
                child.localPosition *= scale;
                child.localScale *= scale;
            }
            ScaleGeneratedMeshUVs(level, scale);
            foreach (var light in level.GetComponentsInChildren<Light>(true))
                if (light.type != LightType.Directional)
                    light.range *= scale;
            foreach (var particles in level.GetComponentsInChildren<ParticleSystem>(true))
            {
                var main = particles.main;
                main.scalingMode = ParticleSystemScalingMode.Hierarchy;
            }
            ScaleField<LavaSurface>(level, "halfExtents", scale);
            ScaleField<FloatingRock>(level, "scatteredOffset", scale);
            ScaleField<RiskOfMagic.Run.Sanctum.ChaosSanctum>(level, "arenaRadius", scale);
            AssetDatabase.SaveAssets();
        }

        private const int MaxHeightmapResolution = 2049, MaxAlphamapResolution = 2048;

        /// <summary>Raises the heightmap and splat resolutions by <paramref name="scale"/> (bilinear), size kept.</summary>
        private static void ResampleTerrain(TerrainData data, float scale)
        {
            Vector3 size = data.size;
            int oldHeights = data.heightmapResolution;
            int newHeights = Mathf.Min(MaxHeightmapResolution, Mathf.NextPowerOfTwo(Mathf.CeilToInt((oldHeights - 1) * scale)) + 1);
            if (newHeights > oldHeights)
            {
                var source = data.GetHeights(0, 0, oldHeights, oldHeights);
                var target = new float[newHeights, newHeights];
                for (int z = 0; z < newHeights; z++)
                    for (int x = 0; x < newHeights; x++)
                        target[z, x] = Sample(source, oldHeights, x / (newHeights - 1f), z / (newHeights - 1f));
                data.heightmapResolution = newHeights; // resets the size: restored below
                data.size = size;
                data.SetHeights(0, 0, target);
            }

            int oldSplat = data.alphamapResolution;
            int layers = data.alphamapLayers;
            int newSplat = Mathf.Min(MaxAlphamapResolution, Mathf.NextPowerOfTwo(Mathf.CeilToInt(oldSplat * scale)));
            if (newSplat > oldSplat && layers > 0)
            {
                var source = data.GetAlphamaps(0, 0, oldSplat, oldSplat);
                var target = new float[newSplat, newSplat, layers];
                var plane = new float[oldSplat, oldSplat];
                for (int l = 0; l < layers; l++)
                {
                    for (int z = 0; z < oldSplat; z++)
                        for (int x = 0; x < oldSplat; x++)
                            plane[z, x] = source[z, x, l];
                    for (int z = 0; z < newSplat; z++)
                        for (int x = 0; x < newSplat; x++)
                            target[z, x, l] = Sample(plane, oldSplat, x / (newSplat - 1f), z / (newSplat - 1f));
                }
                data.alphamapResolution = newSplat;
                data.size = size;
                data.SetAlphamaps(0, 0, target);
            }
            data.baseMapResolution = Mathf.Min(2048, Mathf.NextPowerOfTwo(Mathf.CeilToInt(data.baseMapResolution * scale)));
        }

        private static float Sample(float[,] grid, int resolution, float u, float v)
        {
            float fx = u * (resolution - 1), fz = v * (resolution - 1);
            int x0 = Mathf.Min((int)fx, resolution - 2), z0 = Mathf.Min((int)fz, resolution - 2);
            float tx = fx - x0, tz = fz - z0;
            float bottom = Mathf.Lerp(grid[z0, x0], grid[z0, x0 + 1], tx);
            float top = Mathf.Lerp(grid[z0 + 1, x0], grid[z0 + 1, x0 + 1], tx);
            return Mathf.Lerp(bottom, top, tz);
        }

        /// <summary>
        /// Generated meshes (stored under the maps folder) carry UVs in world metres: once scaled with the level their
        /// textures would stretch, so their UVs are scaled back (each mesh once). Pack props keep their own UVs.
        /// </summary>
        private static void ScaleGeneratedMeshUVs(Transform level, float scale)
        {
            var done = new HashSet<Mesh>();
            var uvs = new List<Vector2>();
            foreach (var filter in level.GetComponentsInChildren<MeshFilter>(true))
            {
                var mesh = filter.sharedMesh;
                if (mesh == null || !done.Add(mesh))
                    continue;
                string path = AssetDatabase.GetAssetPath(mesh);
                if (!string.IsNullOrEmpty(path) && !path.StartsWith("Assets/_Project/Scenes/Maps/"))
                    continue;
                mesh.GetUVs(0, uvs);
                if (uvs.Count == 0)
                    continue;
                for (int i = 0; i < uvs.Count; i++)
                    uvs[i] *= scale;
                mesh.SetUVs(0, uvs);
                if (!string.IsNullOrEmpty(path))
                    EditorUtility.SetDirty(mesh);
            }
        }

        private static void ScaleField<T>(Transform level, string field, float scale) where T : Component
        {
            foreach (var component in level.GetComponentsInChildren<T>(true))
            {
                var so = new SerializedObject(component);
                var property = so.FindProperty(field);
                if (property == null)
                    continue;
                switch (property.propertyType)
                {
                    case SerializedPropertyType.Float: property.floatValue *= scale; break;
                    case SerializedPropertyType.Vector2: property.vector2Value *= scale; break;
                    case SerializedPropertyType.Vector3: property.vector3Value *= scale; break;
                }
                so.ApplyModifiedPropertiesWithoutUndo();
            }
        }

        private const string MusicFolder = "Assets/_Project/Audio/Music";

        /// <summary>SceneMusic pointing to the map's music asset (created empty once, never overwritten: plug the clips there).</summary>
        private static void AddMapMusic(string sceneName)
        {
            if (!AssetDatabase.IsValidFolder(MusicFolder))
            {
                Directory.CreateDirectory(MusicFolder);
                AssetDatabase.Refresh();
            }
            string path = $"{MusicFolder}/{sceneName}_Music.asset";
            var asset = AssetDatabase.LoadAssetAtPath<RiskOfMagic.Audio.MusicAsset>(path);
            if (asset == null)
            {
                asset = ScriptableObject.CreateInstance<RiskOfMagic.Audio.MusicAsset>();
                AssetDatabase.CreateAsset(asset, path);
            }
            var music = new GameObject("SceneMusic").AddComponent<RiskOfMagic.Audio.SceneMusic>();
            var so = new SerializedObject(music);
            so.FindProperty("slot").enumValueIndex = (int)RiskOfMagic.Audio.MusicSlot.Stage;
            so.FindProperty("music").objectReferenceValue = asset;
            so.ApplyModifiedPropertiesWithoutUndo();
        }

        /// <summary>Replaces the rotation pools if it still is the default one (Prototype only); returns false otherwise.</summary>
        internal static bool TrySetDefaultRotation(IList<string> scenePerStage)
        {
            var rotation = LoadOrCreateRotation();
            bool isDefault = rotation.stages.All(stage => stage.scenes.All(scene => scene == GameFlow.GameScene));
            if (!isDefault)
                return false;
            rotation.stages.Clear();
            foreach (string scene in scenePerStage)
                rotation.stages.Add(new MapRotation.StagePool { scenes = { scene } });
            EditorUtility.SetDirty(rotation);
            AssetDatabase.SaveAssets();
            return true;
        }

        /// <summary>
        /// Primitive cylinders come with a CapsuleCollider: scaled flat (floors, daises) it becomes a huge sphere
        /// the NavMesh is baked on. Swaps it for a MeshCollider of the cylinder.
        /// </summary>
        public static bool UseMeshCollider(GameObject go)
        {
            if (!go.TryGetComponent(out CapsuleCollider capsule) || !go.TryGetComponent(out MeshFilter filter) || filter.sharedMesh == null)
                return false;
            bool enabled = capsule.enabled;
            Object.DestroyImmediate(capsule);
            var mesh = go.AddComponent<MeshCollider>();
            mesh.sharedMesh = filter.sharedMesh;
            mesh.enabled = enabled;
            return true;
        }

        [MenuItem("Tools/Risk of Magic/Maps/Fix Cylinder Colliders + Rebake NavMesh (open map)")]
        public static void FixCollidersAndRebake()
        {
            var scene = EditorSceneManager.GetActiveScene();
            Selection.activeObject = null; // colliders are replaced: don't leave the inspector on them
            int fixedCount = 0;
            foreach (var capsule in Object.FindObjectsByType<CapsuleCollider>(FindObjectsInactive.Include))
            {
                var filter = capsule.GetComponent<MeshFilter>();
                if (filter == null || filter.sharedMesh == null || !filter.sharedMesh.name.StartsWith("Cylinder"))
                    continue;
                Undo.RegisterFullObjectHierarchyUndo(capsule.gameObject, "Fix cylinder collider");
                if (UseMeshCollider(capsule.gameObject))
                    fixedCount++;
            }
            RebakeNavMesh(scene);
            EditorSceneManager.SaveScene(scene);
            Debug.Log($"[Map] {scene.name}: {fixedCount} cylinder collider(s) fixed, NavMesh rebaked and saved.");
        }

        [MenuItem("Tools/Risk of Magic/Maps/Rebake NavMesh (open map)")]
        public static void RebakeOpenMap()
        {
            var scene = EditorSceneManager.GetActiveScene();
            RebakeNavMesh(scene);
            EditorSceneManager.SaveScene(scene);
        }

        private static void RebakeNavMesh(UnityEngine.SceneManagement.Scene scene)
        {
            Physics.SyncTransforms();
            foreach (var surface in Object.FindObjectsByType<NavMeshSurface>(FindObjectsInactive.Exclude))
            {
                surface.BuildNavMesh();
                if (surface.navMeshData == null || string.IsNullOrEmpty(scene.path))
                    continue;
                string navPath = Path.ChangeExtension(scene.path, null) + "_NavMesh.asset";
                AssetDatabase.DeleteAsset(navPath);
                AssetDatabase.CreateAsset(surface.navMeshData, navPath);
                EditorUtility.SetDirty(surface);
            }
            EditorSceneManager.MarkSceneDirty(scene);
        }

        [MenuItem("Tools/Risk of Magic/Maps/Validate Open Map")]
        public static void Validate()
        {
            var scene = EditorSceneManager.GetActiveScene();
            var roots = scene.GetRootGameObjects();
            var errors = new List<string>();
            var warnings = new List<string>();

            T[] All<T>() where T : Component => roots.SelectMany(r => r.GetComponentsInChildren<T>(true)).ToArray();

            if (All<StageBounds>().Length != 1)
                errors.Add("Exactly one StageBounds is required (playable volume).");
            if (All<GameBootstrap>().Length != 1)
                errors.Add("Exactly one GameBootstrap is required.");
            if (All<PlayerSpawnPoint>().Length == 0)
                errors.Add("No PlayerSpawnPoint.");

            var surfaces = All<NavMeshSurface>();
            if (surfaces.Length == 0)
                errors.Add("No NavMeshSurface.");
            foreach (var surface in surfaces.Where(s => s.useGeometry != NavMeshCollectGeometry.PhysicsColliders))
                warnings.Add($"{surface.name}: NavMeshSurface should collect Physics Colliders (runtime rebake per layout).");

            if (All<MapLayout>().Length == 0 && All<LayoutVariantGroup>().Length > 0)
                errors.Add("LayoutVariantGroups found but no MapLayout.");
            foreach (var group in All<LayoutVariantGroup>().Where(g => g.transform.childCount < (g.AllowNone ? 1 : 2)))
                warnings.Add($"{group.name}: a variant group needs at least 2 children (or allowNone).");

            var spotsByType = All<SpawnSpot>().GroupBy(s => s.Type).ToDictionary(g => g.Key, g => g.Count());
            if (!spotsByType.ContainsKey(SpawnSpotType.Teleporter))
                warnings.Add("No Teleporter SpawnSpot: the teleporter will be placed randomly.");
            if (!spotsByType.ContainsKey(SpawnSpotType.Merchant))
                warnings.Add("No Merchant SpawnSpot: the merchant will be placed randomly.");

            if (!EditorBuildSettings.scenes.Any(s => s.path == scene.path && s.enabled))
                errors.Add("The scene is not in the build settings.");
            var rotation = AssetDatabase.LoadAssetAtPath<MapRotation>(RotationPath);
            if (rotation == null || !rotation.stages.Any(stage => stage.scenes.Contains(scene.name)))
                warnings.Add($"'{scene.name}' is not used by {RotationPath}.");

            foreach (var warning in warnings)
                Debug.LogWarning($"[Map] {warning}");
            foreach (var error in errors)
                Debug.LogError($"[Map] {error}");
            Debug.Log($"[Map] {scene.name}: {errors.Count} error(s), {warnings.Count} warning(s).");
        }

        internal static void AddSpot(GameObject parent, SpawnSpotType type, Vector3 position)
        {
            var spot = new GameObject($"Spot_{type}");
            spot.transform.SetParent(parent.transform);
            spot.transform.position = position;
            var so = new SerializedObject(spot.AddComponent<SpawnSpot>());
            so.FindProperty("type").enumValueIndex = (int)type;
            so.ApplyModifiedPropertiesWithoutUndo();
        }
    }
}
