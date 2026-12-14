using System.IO;
using RiskOfMagic.Feedback;
using RiskOfMagic.Player;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace RiskOfMagic.Editor
{
    /// <summary>
    /// Makes the editor show a map like the game does, so its ambience can be tuned outside Play mode:
    /// - the scene camera (Game view) gets the gameplay camera setup: post-processing on, gameplay FOV, at a player spawn;
    /// - the environment lighting (ambient probe, default reflections from the skybox) is baked into the scene. A scene
    ///   loaded at runtime without that data has no skybox reflections, which is why it looked different once played.
    /// Generated maps get both automatically; the menu applies them to the open scene after hand edits.
    /// </summary>
    public static class AmbiencePreview
    {
        /// <summary>Default gameplay field of view (GameSettings, « fov » option).</summary>
        private const float GameplayFov = 80f;
        private const float EyeHeight = 1.6f;

        [MenuItem("Tools/Risk of Magic/Maps/Preview Ambience As In Game (open scene)")]
        public static void PreviewOpenScene()
        {
            var scene = SceneManager.GetActiveScene();
            if (string.IsNullOrEmpty(scene.path))
            {
                EditorUtility.DisplayDialog("Ambiance", "Enregistre d'abord la scène.", "OK");
                return;
            }
            SetupCamera(scene);
            EditorSceneManager.SaveScene(scene);
            BakeEnvironment(scene);
            Debug.Log($"[Risk of Magic] {scene.name}: Game view camera set up like the gameplay camera, environment lighting baked.");
        }

        /// <summary>The scene's camera renders like the player's: post-processing, FOV, from the first player spawn.</summary>
        public static void SetupCamera(Scene scene)
        {
            Camera camera = null;
            foreach (var root in scene.GetRootGameObjects())
            {
                camera = root.GetComponentInChildren<Camera>(true);
                if (camera != null && camera.CompareTag("MainCamera"))
                    break;
            }
            if (camera == null)
                return;
            PostProcessCamera.Enable(camera);
            camera.fieldOfView = GameplayFov; // vertical, like PlayerLook
            camera.nearClipPlane = 0.05f;
            var spawn = Object.FindAnyObjectByType<PlayerSpawnPoint>(FindObjectsInactive.Include);
            if (spawn != null)
                camera.transform.SetPositionAndRotation(spawn.transform.position + Vector3.up * EyeHeight, spawn.transform.rotation);
            EditorUtility.SetDirty(camera);
            EditorSceneManager.MarkSceneDirty(scene);
        }

        /// <summary>
        /// Bakes only the environment lighting (no lightmaps: baked and realtime GI off) and saves the scene. The scene must
        /// be saved and open.
        /// </summary>
        public static void BakeEnvironment(Scene scene)
        {
            if (string.IsNullOrEmpty(scene.path))
                return;
            string settingsPath = Path.ChangeExtension(scene.path, null) + "_Lighting.lighting";
            var settings = AssetDatabase.LoadAssetAtPath<LightingSettings>(settingsPath);
            if (settings == null)
            {
                settings = new LightingSettings { name = scene.name + "_Lighting" };
                AssetDatabase.CreateAsset(settings, settingsPath);
            }
            settings.bakedGI = false;
            settings.realtimeGI = false;
            EditorUtility.SetDirty(settings);
            Lightmapping.lightingSettings = settings;
            if (!Lightmapping.Bake())
                Debug.LogWarning($"[Risk of Magic] {scene.name}: environment lighting bake failed.");
            EditorSceneManager.MarkSceneDirty(scene);
            EditorSceneManager.SaveScene(scene);
        }
    }
}
