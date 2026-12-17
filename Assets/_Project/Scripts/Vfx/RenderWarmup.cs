using System.Collections;
using System.Collections.Generic;
using RiskOfMagic.Core;
using RiskOfMagic.Player;
using UnityEngine;

namespace RiskOfMagic.Vfx
{
    /// <summary>
    /// Behind the loading screen of each map: shows every catalog effect, projectile visual, impact and enemy / character
    /// model once in front of the local camera for a few frames. Their shaders (pipeline states) get compiled and the
    /// pooled ones are already instantiated, so the first spell, impact or enemy of the stage no longer hitches.
    /// Scripts on the instances are disabled while shown; audio is paused. Local only, every peer.
    /// </summary>
    public class RenderWarmup : MonoBehaviour
    {
        private const int PerFrame = 16;
        private const int FramesShown = 2;
        private const float Distance = 4f;

        private static RenderWarmup instance;

        /// <summary>True while warming up (the loading screen stays up).</summary>
        public static bool Running { get; private set; }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetStatics()
        {
            instance = null;
            Running = false;
        }

        /// <summary>Starts a warmup (no-op if one is running or there is no local camera).</summary>
        public static void Begin()
        {
            if (Running || PlayerAvatar.Local == null || PlayerAvatar.Local.Look == null || PlayerAvatar.Local.Look.Camera == null)
                return;
            if (instance == null)
            {
                var go = new GameObject("RenderWarmup");
                DontDestroyOnLoad(go);
                instance = go.AddComponent<RenderWarmup>();
            }
            Running = true;
            instance.StartCoroutine(instance.Run(PlayerAvatar.Local.Look.Camera));
        }

        private readonly struct Entry
        {
            public readonly GameObject Prefab;
            public readonly bool Pooled;
            public Entry(GameObject prefab, bool pooled) { Prefab = prefab; Pooled = pooled; }
        }

        private static List<Entry> Collect()
        {
            var list = new List<Entry>();
            var seen = new HashSet<GameObject>();
            void Add(GameObject prefab, bool pooled)
            {
                if (prefab != null && seen.Add(prefab))
                    list.Add(new Entry(prefab, pooled));
            }
            var catalog = GameCatalog.Instance;
            if (catalog == null)
                return list;
            foreach (var effect in catalog.Effects)
                Add(effect, true);
            foreach (var projectile in catalog.Projectiles)
                if (projectile != null)
                {
                    Add(projectile.visualPrefab, true);
                    Add(projectile.impactVfx, true);
                }
            foreach (var enemy in catalog.Enemies)
                if (enemy != null)
                    Add(enemy.modelPrefab, false);
            foreach (var character in catalog.Characters)
                if (character != null)
                    Add(character.modelPrefab, false);
            foreach (var elite in catalog.Elites)
                if (elite != null)
                    Add(elite.auraPrefab, false);
            return list;
        }

        private IEnumerator Run(Camera camera)
        {
            bool audioPaused = AudioListener.pause;
            AudioListener.pause = true;
            var shown = new List<(GameObject go, bool pooled, List<Behaviour> disabled)>(PerFrame);
            try
            {
                var entries = Collect();
                for (int start = 0; start < entries.Count; start += PerFrame)
                {
                    if (camera == null)
                        yield break;
                    var cam = camera.transform;
                    int count = Mathf.Min(PerFrame, entries.Count - start);
                    for (int n = 0; n < count; n++)
                    {
                        var entry = entries[start + n];
                        // Spread on a small grid in front of the camera, inside the frustum.
                        float x = (n % 4 - 1.5f) * 0.8f, y = (n / 4 - 1.5f) * 0.6f;
                        var position = cam.position + cam.forward * Distance + cam.right * x + cam.up * y;
                        var go = entry.Pooled
                            ? GameObjectPool.Spawn(entry.Prefab, position, Quaternion.identity)
                            : Instantiate(entry.Prefab, position, Quaternion.identity);
                        shown.Add((go, entry.Pooled, DisableScripts(go)));
                    }
                    for (int f = 0; f < FramesShown; f++)
                        yield return null;
                    foreach (var (go, pooled, disabled) in shown)
                        Hide(go, pooled, disabled);
                    shown.Clear();
                }
            }
            finally
            {
                foreach (var (go, pooled, disabled) in shown)
                    Hide(go, pooled, disabled);
                AudioListener.pause = audioPaused;
                Running = false;
            }
        }

        /// <summary>Scripts off while shown (they expect to be initialised by their spawner); renderers, animators and particles stay on.</summary>
        private static List<Behaviour> DisableScripts(GameObject go)
        {
            var list = new List<Behaviour>();
            foreach (var behaviour in go.GetComponentsInChildren<MonoBehaviour>())
                if (behaviour != null && behaviour.enabled && behaviour is not PooledObject)
                {
                    behaviour.enabled = false;
                    list.Add(behaviour);
                }
            return list;
        }

        private static void Hide(GameObject go, bool pooled, List<Behaviour> disabled)
        {
            if (go == null)
                return;
            if (!pooled)
            {
                Destroy(go);
                return;
            }
            GameObjectPool.Release(go); // deactivated first: re-enabling the scripts below fires no OnEnable
            foreach (var behaviour in disabled)
                if (behaviour != null)
                    behaviour.enabled = true;
        }
    }
}
