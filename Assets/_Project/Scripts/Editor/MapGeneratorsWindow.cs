using System;
using System.Collections.Generic;
using System.Linq;
using RiskOfMagic.Maps;
using RiskOfMagic.Player;
using RiskOfMagic.Run.Secrets;
using Unity.AI.Navigation;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.AI;

namespace RiskOfMagic.Editor
{
    /// <summary>
    /// Tuning window of the map generators, one tab per map: edits its settings asset (Configs/Maps), regenerates the
    /// scene (optionally on every change) and checks that every spawn and spot reaches the map's reference point in
    /// every combination of its geometry variants. Tabs without a scene edit a prefab's settings (chaos altar) and rebuild it.
    /// </summary>
    public class MapGeneratorsWindow : EditorWindow
    {
        private const double AutoDelay = 1.0;

        private sealed class MapTab
        {
            public string Label, SceneName;
            public Func<bool, ScriptableObject> Load;
            public Func<string> Generate;
            /// <summary>Where every spawn and spot must be able to walk to (evaluated in the open scene).</summary>
            public Func<Vector3> Reference;
            public string ReferenceName;
            public bool IsMap => SceneName != null;
        }

        private static readonly MapTab[] Tabs =
        {
            new()
            {
                Label = "Forêt", SceneName = ForestMapGenerator.SceneName, Load = create => ForestMapSettings.Load(create),
                Generate = ForestMapGenerator.GenerateNow, ReferenceName = "la colline centrale",
                Reference = () =>
                {
                    var terrain = Terrain.activeTerrain;
                    var p = new Vector3(0f, 0f, 5f * ForestMapSettings.Load().mapScale);
                    return terrain != null ? new Vector3(p.x, terrain.SampleHeight(p) + terrain.transform.position.y, p.z) : p;
                }
            },
            new()
            {
                Label = "Nécropole", SceneName = "Map_Necropolis", Load = create => NecropolisMapSettings.Load(create),
                Generate = NecropolisMapGenerator.Generate, ReferenceName = "le sommet de la ziggourat",
                Reference = () =>
                {
                    var ritual = FindAnyObjectByType<SkullRitual>();
                    return ritual != null ? ritual.transform.position : Vector3.zero;
                }
            },
            new()
            {
                Label = "Tombe du volcan", SceneName = VolcanoTombMapGenerator.SceneName, Load = create => VolcanoTombMapSettings.Load(create),
                Generate = VolcanoTombMapGenerator.GenerateNow, ReferenceName = "l'entrée du temple",
                Reference = () => VolcanoTombMapGenerator.ValidationReference
            },
            new()
            {
                Label = "Pic de la montagne", SceneName = MountainPeakMapGenerator.SceneName, Load = create => MountainPeakMapSettings.Load(create),
                Generate = MountainPeakMapGenerator.GenerateNow, ReferenceName = "la salle du roi",
                Reference = () => MountainPeakMapGenerator.ValidationReference
            },
            new()
            {
                Label = "Sanctuaire du Chaos", SceneName = ChaosSanctumMapGenerator.SceneName, Load = create => ChaosSanctumMapSettings.Load(create),
                Generate = ChaosSanctumMapGenerator.GenerateNow, ReferenceName = "le Sanctuaire",
                Reference = () => ChaosSanctumMapGenerator.ValidationReference
            },
            new()
            {
                Label = "Autel du chaos", Load = PrototypeSceneBuilder.LoadChaosAltarSettings,
                Generate = PrototypeSceneBuilder.RebuildChaosAltarPrefab
            }
        };

        [SerializeField] private int tab;
        [SerializeField] private bool autoRegenerate;
        [NonSerialized] private ScriptableObject settings;
        [NonSerialized] private SerializedObject serialized;
        [NonSerialized] private int loadedTab = -1;
        private Vector2 scroll;
        private double regenerateAt = -1;
        private string report = "";
        private MessageType reportType = MessageType.None;

        private MapTab Current => Tabs[Mathf.Clamp(tab, 0, Tabs.Length - 1)];

        [MenuItem("Tools/Risk of Magic/Maps/Map Generators")]
        public static void Open() => GetWindow<MapGeneratorsWindow>("Générateurs de cartes");

        private void OnEnable() => EditorApplication.update += Tick;

        private void OnDisable() => EditorApplication.update -= Tick;

        private void EnsureLoaded()
        {
            if (loadedTab == tab && settings != null && serialized != null && serialized.targetObject != null && serialized.targetObject == settings)
                return;
            settings = Current.Load(true);
            serialized = new SerializedObject(settings);
            loadedTab = tab;
        }

        private void OnGUI()
        {
            int newTab = GUILayout.Toolbar(tab, Tabs.Select(t => t.Label).ToArray(), GUILayout.Height(24f));
            if (newTab != tab)
            {
                tab = newTab;
                regenerateAt = -1;
                Show("", MessageType.None);
            }
            EnsureLoaded();
            try
            {
                serialized.Update();
            }
            catch (Exception e) when (e is NullReferenceException || e is ArgumentNullException)
            {
                // The native object behind the SerializedObject went away (script reload, asset reimport): rebuild it.
                loadedTab = -1;
                EnsureLoaded();
                serialized.Update();
            }
            scroll = EditorGUILayout.BeginScrollView(scroll);
            EditorGUI.BeginChangeCheck();
            var property = serialized.GetIterator();
            for (bool enter = true; property.NextVisible(enter); enter = false)
                if (property.name != "m_Script")
                    EditorGUILayout.PropertyField(property, true);
            if (EditorGUI.EndChangeCheck())
            {
                serialized.ApplyModifiedProperties();
                EditorUtility.SetDirty(settings);
                if (autoRegenerate)
                    regenerateAt = EditorApplication.timeSinceStartup + AutoDelay;
            }
            EditorGUILayout.EndScrollView();

            EditorGUILayout.Space();
            if (!Current.IsMap)
                EditorGUILayout.HelpBox("Les valeurs de jeu s'appliquent tout de suite ; l'apparence quand le prefab est reconstruit.", MessageType.None);
            autoRegenerate = EditorGUILayout.ToggleLeft(Current.IsMap ? "Régénérer automatiquement (1 s après la dernière modification)"
                : "Reconstruire le prefab automatiquement (1 s après la dernière modification)", autoRegenerate);
            using (new EditorGUILayout.HorizontalScope())
            {
                // Scene and asset work runs after this GUI pass (opening a scene mid-layout breaks the layout groups).
                if (GUILayout.Button(Current.IsMap ? "Générer" : "Reconstruire le prefab", GUILayout.Height(28f)))
                    Defer(() => Regenerate(validate: false));
                if (Current.IsMap && GUILayout.Button("Valider", GUILayout.Height(28f)))
                    Defer(Validate);
                if (GUILayout.Button("Valeurs par défaut", GUILayout.Height(28f)) &&
                    EditorUtility.DisplayDialog(Title, Current.IsMap ? "Remettre tous les réglages de cette carte à leurs valeurs par défaut ?"
                        : "Remettre tous les réglages de l'autel à leurs valeurs par défaut ?", "Réinitialiser", "Annuler"))
                {
                    Undo.RecordObject(settings, "Map settings reset");
                    var defaults = CreateInstance(settings.GetType());
                    EditorUtility.CopySerialized(defaults, settings);
                    DestroyImmediate(defaults);
                    (settings as IMapSettings)?.EnsureAssets(); // default prefabs again
                    EditorUtility.SetDirty(settings);
                    AssetDatabase.SaveAssets();
                    Current.Load(true); // default references again (altar projectile)
                    serialized.Update();
                }
            }
            if (!string.IsNullOrEmpty(report))
                EditorGUILayout.HelpBox(report, reportType);
        }

        private void Defer(Action action)
        {
            EditorApplication.delayCall += () =>
            {
                if (this != null)
                    action();
            };
        }

        private string Title => Current.IsMap ? $"Générateur {Current.Label}" : Current.Label;

        private void Tick()
        {
            if (regenerateAt < 0 || EditorApplication.timeSinceStartup < regenerateAt || EditorApplication.isPlayingOrWillChangePlaymode)
                return;
            regenerateAt = -1;
            Regenerate(validate: false);
        }

        private void Regenerate(bool validate)
        {
            if (!MapTools.PrefabsReady(out _, out _, out _, out _))
            {
                Show("Lance d'abord Tools → Risk of Magic → Build Prototype Scene (prefabs manquants).", MessageType.Error);
                return;
            }
            if (!Current.IsMap)
            {
                AssetDatabase.SaveAssets();
                string prefab = Current.Generate();
                if (string.IsNullOrEmpty(prefab))
                    Show("Prefab introuvable : lance d'abord Tools → Risk of Magic → Build Prototype Scene.", MessageType.Error);
                else
                    Show($"{prefab} reconstruit.", MessageType.Info);
                return;
            }
            var active = EditorSceneManager.GetActiveScene();
            if (active.isDirty && active.name != Current.SceneName && !EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo())
                return;
            AssetDatabase.SaveAssets();
            var watch = System.Diagnostics.Stopwatch.StartNew();
            string path = Current.Generate();
            if (string.IsNullOrEmpty(path))
            {
                Show("Échec de la génération (voir la console).", MessageType.Error);
                return;
            }
            EditorSceneManager.OpenScene(path);
            Show($"{Current.SceneName} générée en {watch.Elapsed.TotalSeconds:0.0} s.", MessageType.Info);
            if (validate)
                Validate();
        }

        /// <summary>Path check from every spawn and spot to the reference point, for every combination of the geometry variants.</summary>
        private void Validate()
        {
            var scene = EditorSceneManager.GetActiveScene();
            if (scene.name != Current.SceneName)
            {
                Show($"Ouvre ou génère {Current.SceneName} d'abord.", MessageType.Warning);
                return;
            }
            var surface = FindAnyObjectByType<NavMeshSurface>();
            if (surface == null)
            {
                Show("Pas de NavMeshSurface dans la scène.", MessageType.Error);
                return;
            }
            // Geometry variants only (the spawn-site group moves no collider).
            var groups = FindObjectsByType<LayoutVariantGroup>(FindObjectsInactive.Include)
                .Where(g => g.GetComponentInChildren<PlayerSpawnPoint>(true) == null).ToArray();
            var saved = groups.ToDictionary(g => g, g => Enumerable.Range(0, g.transform.childCount).Select(i => g.transform.GetChild(i).gameObject.activeSelf).ToArray());
            var targets = FindObjectsByType<PlayerSpawnPoint>(FindObjectsInactive.Include).Select(s => s.transform)
                .Concat(FindObjectsByType<SpawnSpot>(FindObjectsInactive.Include)
                    .Where(s => s.Type != SpawnSpotType.SecretFragment && s.Type != SpawnSpotType.RitualSkull) // hidden fragments and wall mounts
                    .Where(s => s.transform.parent == null || s.transform.parent.name != "FloatingOnlySpots") // reached on moving rocks only
                    .Select(s => s.transform))
                .Concat(FindObjectsByType<RiskOfMagic.Run.Sanctum.SanctumAltarSite>(FindObjectsInactive.Include).Select(s => s.transform))
                .ToArray();
            var failures = new SortedDictionary<string, List<string>>();
            int combos = 0;
            try
            {
                // Every option of every group; groups that allow none also get an "all off" option.
                var choices = groups.Select(g => Enumerable.Range(g.AllowNone ? -1 : 0, g.transform.childCount + (g.AllowNone ? 1 : 0)).ToArray()).ToArray();
                int total = choices.Aggregate(1, (n, c) => n * c.Length);
                var index = new int[groups.Length];
                do
                {
                    combos++;
                    if (EditorUtility.DisplayCancelableProgressBar($"Validation {Current.Label}", $"Combinaison {combos} / {total}", combos / (float)total))
                        break;
                    string label = string.Join(", ", groups.Select((g, i) => $"{g.name}={choices[i][index[i]]}"));
                    for (int i = 0; i < groups.Length; i++)
                        for (int c = 0; c < groups[i].transform.childCount; c++)
                            groups[i].transform.GetChild(c).gameObject.SetActive(c == choices[i][index[i]]);
                    Physics.SyncTransforms();
                    surface.BuildNavMesh();
                    foreach (var miss in Unreachable(targets, Current.Reference(), Current.ReferenceName))
                    {
                        if (!failures.TryGetValue(miss, out var labels))
                            failures[miss] = labels = new List<string>();
                        labels.Add(label);
                    }
                } while (Next(index, choices));
            }
            finally
            {
                EditorUtility.ClearProgressBar();
                foreach (var (group, states) in saved)
                    for (int c = 0; c < states.Length; c++)
                        group.transform.GetChild(c).gameObject.SetActive(states[c]);
                Physics.SyncTransforms();
                surface.BuildNavMesh();
            }
            if (failures.Count == 0)
                Show($"OK : {targets.Length} spawns et emplacements atteignables depuis {Current.ReferenceName} dans les {combos} combinaisons de variantes.", MessageType.Info);
            else
                Show($"{failures.Count} emplacement(s) en défaut ({combos} combinaisons testées) :\n" + string.Join("\n", failures.Take(40).Select(f =>
                    f.Value.Count == combos ? $"{f.Key} (toujours)" : $"{f.Key} ({f.Value.Count}/{combos}, ex. {f.Value[0]})")), MessageType.Error);
        }

        private static IEnumerable<string> Unreachable(Transform[] targets, Vector3 reference, string referenceName)
        {
            if (!NavMesh.SamplePosition(reference, out var goal, 4f, NavMesh.AllAreas))
            {
                yield return $"Point de référence ({referenceName}) hors NavMesh";
                yield break;
            }
            var path = new NavMeshPath();
            foreach (var t in targets)
            {
                bool on = NavMesh.SamplePosition(t.position, out var hit, 1.5f, NavMesh.AllAreas);
                if (!on)
                    yield return $"{t.parent.name}/{t.name} {t.position:F0} : hors NavMesh";
                else if (!NavMesh.CalculatePath(hit.position, goal.position, NavMesh.AllAreas, path) || path.status != NavMeshPathStatus.PathComplete)
                    yield return $"{t.parent.name}/{t.name} {t.position:F0} : inaccessible";
            }
        }

        private static bool Next(int[] index, int[][] choices)
        {
            for (int i = 0; i < index.Length; i++)
            {
                if (++index[i] < choices[i].Length)
                    return true;
                index[i] = 0;
            }
            return false;
        }

        private void Show(string message, MessageType type)
        {
            report = message;
            reportType = type;
            Repaint();
        }
    }
}
