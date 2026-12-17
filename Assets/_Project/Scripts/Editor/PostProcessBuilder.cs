using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;
using UnityEngine.SceneManagement;
using Object = UnityEngine.Object;

namespace RiskOfMagic.Editor
{
    /// <summary>
    /// Art direction post-processing (low-poly, colorful, high fantasy): a global grade shared by every scene, a mood
    /// profile per map and one for the main menu, plus the URP asset / renderer settings they rely on.
    /// Profiles live in Assets/_Project/Settings/PostProcess and are created once (tune them freely, never overwritten).
    /// </summary>
    public static class PostProcessBuilder
    {
        public const string Folder = "Assets/_Project/Settings/PostProcess";
        public const string GlobalPath = Folder + "/PP_Global.asset";
        private const string VolumeObjectName = "PostProcess";

        // Global grade, grimdark (maps write absolute values: an override replaces the global one).
        private const float Exposure = -0.1f;
        private const float Contrast = 26f;
        private const float Saturation = -18f;
        private const float Temperature = -4f;

        private static readonly string[] KnownMaps = { "GrimForest", "Necropolis", "MountainPeak", "VolcanoTomb", "ChaosSanctum" };

        // ---------------------------------------------------------------- Menu items

        [MenuItem("Tools/Risk of Magic/Post Process/Apply To All Scenes")]
        public static void ApplyToAllScenes()
        {
            if (!EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo())
                return;
            string current = SceneManager.GetActiveScene().path;
            foreach (string path in ScenePaths())
            {
                var scene = EditorSceneManager.OpenScene(path, OpenSceneMode.Single);
                AddVolumes(scene);
                EditorSceneManager.SaveScene(scene);
            }
            if (!string.IsNullOrEmpty(current) && File.Exists(current))
                EditorSceneManager.OpenScene(current, OpenSceneMode.Single);
            Debug.Log("[Risk of Magic] Post-process volumes added to every scene.");
        }

        /// <summary>Rewrites the global, menu and known map profiles in place (scene references kept) with the builder values.</summary>
        [MenuItem("Tools/Risk of Magic/Post Process/Reset Profiles To Builder Values")]
        public static void ResetProfiles()
        {
            if (!EditorUtility.DisplayDialog("Post Process",
                    "Remplacer les réglages de PP_Global, PP_MainMenu et des profils de maps connues par les valeurs du builder ?",
                    "Remplacer", "Annuler"))
                return;
            Refill(GlobalPath, FillGlobal);
            Refill($"{Folder}/PP_MainMenu.asset", MenuMood);
            foreach (string map in KnownMaps)
                Refill($"{Folder}/PP_Map_{map}.asset", profile => MapMood(profile, map));
            AssetDatabase.SaveAssets();
            Debug.Log("[Risk of Magic] Post-process profiles reset to builder values.");
        }

        private static void Refill(string path, Action<VolumeProfile> fill)
        {
            var profile = AssetDatabase.LoadAssetAtPath<VolumeProfile>(path);
            if (profile == null)
                return;
            foreach (var component in profile.components.ToArray())
            {
                profile.components.Remove(component);
                Object.DestroyImmediate(component, true);
            }
            fill(profile);
            EditorUtility.SetDirty(profile);
        }

        [MenuItem("Tools/Risk of Magic/Post Process/Apply Recommended URP Settings")]
        public static void ConfigurePipeline()
        {
            if (GraphicsSettings.defaultRenderPipeline is not UniversalRenderPipelineAsset asset)
            {
                Debug.LogWarning("[Risk of Magic] No URP asset in Graphics settings: post-processing needs URP.");
                return;
            }
            var so = new SerializedObject(asset);
            Set(so, "m_SupportsHDR", true);
            Set(so, "m_MSAA", 4);                   // crisp flat-shaded edges
            Set(so, "m_ColorGradingMode", 1);       // HDR grading (smoother highlights before tonemapping)
            Set(so, "m_ColorGradingLutSize", 32);
            Set(so, "m_SoftShadowsSupported", true);
            Set(so, "m_ShadowCascadeCount", 2);
            Set(so, "m_ShadowDistance", 80f);
            so.ApplyModifiedPropertiesWithoutUndo();
            EditorUtility.SetDirty(asset);

            var renderers = so.FindProperty("m_RendererDataList");
            for (int i = 0; renderers != null && i < renderers.arraySize; i++)
                if (renderers.GetArrayElementAtIndex(i).objectReferenceValue is UniversalRendererData renderer)
                    ConfigureRenderer(renderer);
            AssetDatabase.SaveAssets();
            Debug.Log($"[Risk of Magic] URP settings applied to {asset.name} (MSAA 4x, HDR grading, soft shadows, Forward+, SSAO).");
        }

        // ---------------------------------------------------------------- Build integration

        /// <summary>First run: profiles + URP settings. Later runs only create what is missing.</summary>
        public static void EnsureSetup()
        {
            if (GraphicsSettings.defaultRenderPipeline is not UniversalRenderPipelineAsset)
                return;
            bool firstRun = AssetDatabase.LoadAssetAtPath<VolumeProfile>(GlobalPath) == null;
            GlobalProfile();
            if (firstRun)
                ConfigurePipeline();
        }

        /// <summary>Global volume + the scene's mood volume (menu, or Map_* by scene name). Replaces a previous one.</summary>
        public static void AddVolumes(Scene scene, string sceneName = null)
        {
            if (GraphicsSettings.defaultRenderPipeline is not UniversalRenderPipelineAsset)
                return;
            foreach (var root in scene.GetRootGameObjects())
                if (root.name == VolumeObjectName)
                    Object.DestroyImmediate(root);

            var go = new GameObject(VolumeObjectName);
            SceneManager.MoveGameObjectToScene(go, scene);
            AddVolume(go, GlobalProfile(), 0f);

            var mood = MoodProfile(string.IsNullOrEmpty(sceneName) ? scene.name : sceneName);
            if (mood != null)
            {
                var child = new GameObject("Mood");
                child.transform.SetParent(go.transform, false);
                AddVolume(child, mood, 1f);
            }
            EditorSceneManager.MarkSceneDirty(scene);
        }

        private static void AddVolume(GameObject go, VolumeProfile profile, float priority)
        {
            var volume = go.AddComponent<Volume>();
            volume.isGlobal = true;
            volume.priority = priority;
            volume.sharedProfile = profile;
        }

        private static IEnumerable<string> ScenePaths()
        {
            foreach (string guid in AssetDatabase.FindAssets("t:Scene", new[] { "Assets/_Project/Scenes" }))
                yield return AssetDatabase.GUIDToAssetPath(guid);
        }

        // ---------------------------------------------------------------- Profiles

        private static VolumeProfile GlobalProfile() => Profile(GlobalPath, FillGlobal);

        private static void FillGlobal(VolumeProfile profile)
        {
            Add<Tonemapping>(profile).mode.Override(TonemappingMode.ACES); // filmic: heavier shadows, muted highlights

            var color = Add<ColorAdjustments>(profile);
            color.postExposure.Override(Exposure);
            color.contrast.Override(Contrast);
            color.saturation.Override(Saturation);

            Add<WhiteBalance>(profile).temperature.Override(Temperature);

            var split = Add<SplitToning>(profile); // cold steel shadows, tarnished gold highlights
            split.shadows.Override(new Color(0.28f, 0.32f, 0.36f));
            split.highlights.Override(new Color(0.9f, 0.78f, 0.6f));
            split.balance.Override(-25f);

            Add<LiftGammaGain>(profile).lift.Override(new Vector4(1f, 1f, 1f, -0.05f)); // crushed blacks

            var bloom = Add<Bloom>(profile); // HDR spells and emissives only
            bloom.threshold.Override(1.1f);
            bloom.intensity.Override(0.55f);
            bloom.scatter.Override(0.62f);
            bloom.tint.Override(new Color(1f, 0.88f, 0.76f));
            bloom.highQualityFiltering.Override(true);

            var vignette = Add<Vignette>(profile);
            vignette.color.Override(new Color(0.03f, 0.01f, 0.01f));
            vignette.intensity.Override(0.38f);
            vignette.smoothness.Override(0.5f);

            var grain = Add<FilmGrain>(profile);
            grain.type.Override(FilmGrainLookup.Medium2);
            grain.intensity.Override(0.25f);
            grain.response.Override(0.8f);
        }

        private static VolumeProfile MoodProfile(string sceneName)
        {
            if (sceneName == "MainMenu")
                return Profile($"{Folder}/PP_MainMenu.asset", MenuMood);
            if (!sceneName.StartsWith("Map_"))
                return null;
            string map = sceneName.Substring(4);
            return Profile($"{Folder}/PP_{sceneName}.asset", profile => MapMood(profile, map));
        }

        private static void MenuMood(VolumeProfile profile)
        {
            Grade(profile, temperature: 8f, saturation: 4f, exposure: 0.05f);
            var dof = Add<DepthOfField>(profile); // soft background behind the menu
            dof.mode.Override(DepthOfFieldMode.Gaussian);
            dof.gaussianStart.Override(14f);
            dof.gaussianEnd.Override(38f);
            dof.gaussianMaxRadius.Override(1f);
            dof.highQualitySampling.Override(true);
            var bloom = Add<Bloom>(profile);
            bloom.intensity.Override(0.9f);
            Vignette(profile, 0.42f, new Color(0.04f, 0.01f, 0.01f));
        }

        /// <summary>Per-map mood, as offsets from the global grade. Unknown maps get an empty profile to tune.</summary>
        private static void MapMood(VolumeProfile profile, string map)
        {
            switch (map)
            {
                case "GrimForest": // haunted wood under a grey sky: drained, dirty green-grey, heavy corners, grain
                    Grade(profile, temperature: -2f, tint: 12f, saturation: -12f, contrast: -2f, exposure: 0.35f, filter: new Color(0.85f, 0.9f, 0.82f));
                    Split(profile, new Color(0.2f, 0.3f, 0.27f), new Color(0.72f, 0.74f, 0.66f)).balance.Override(-10f);
                    Vignette(profile, 0.38f, new Color(0.01f, 0.02f, 0.015f));
                    var wispBloom = Add<Bloom>(profile);
                    wispBloom.threshold.Override(1.1f);
                    wispBloom.intensity.Override(0.45f);
                    wispBloom.scatter.Override(0.7f);
                    wispBloom.tint.Override(new Color(0.82f, 1f, 0.9f));
                    var dirt = Add<FilmGrain>(profile);
                    dirt.type.Override(FilmGrainLookup.Medium4);
                    dirt.intensity.Override(0.35f);
                    dirt.response.Override(0.7f);
                    break;
                case "Necropolis": // dead moonlight, bone grey
                    Grade(profile, temperature: -18f, saturation: -14f, contrast: 8f, filter: new Color(0.88f, 0.9f, 1f));
                    Split(profile, new Color(0.26f, 0.22f, 0.36f), new Color(0.78f, 0.84f, 0.92f));
                    Vignette(profile, 0.45f, new Color(0.03f, 0.01f, 0.05f));
                    break;
                case "MountainPeak": // overcast, frozen and bleak
                    Grade(profile, temperature: -14f, exposure: 0.15f, saturation: -6f, filter: new Color(0.92f, 0.95f, 1f));
                    var snowBloom = Add<Bloom>(profile);
                    snowBloom.threshold.Override(1f);
                    snowBloom.intensity.Override(0.7f);
                    break;
                case "VolcanoTomb": // ash and embers, lava still glows
                    Grade(profile, temperature: 22f, saturation: 10f, contrast: 8f, filter: new Color(1.05f, 0.9f, 0.82f));
                    Split(profile, new Color(0.3f, 0.12f, 0.1f), new Color(1f, 0.65f, 0.35f));
                    Add<Bloom>(profile).intensity.Override(1f);
                    Vignette(profile, 0.42f, new Color(0.08f, 0.01f, 0f));
                    break;
                case "ChaosSanctum": // bleeding crimson rift
                    Grade(profile, temperature: -6f, saturation: 8f, contrast: 10f, filter: new Color(0.98f, 0.88f, 1f));
                    Split(profile, new Color(0.3f, 0.08f, 0.18f), new Color(1f, 0.7f, 0.8f));
                    Add<ChromaticAberration>(profile).intensity.Override(0.18f);
                    Vignette(profile, 0.4f, new Color(0.12f, 0f, 0.04f));
                    break;
            }
        }

        /// <summary>Map grade written as absolute values (global + offset).</summary>
        private static void Grade(VolumeProfile profile, float temperature = 0f, float tint = 0f, float saturation = 0f, float contrast = 0f,
            float exposure = 0f, Color? filter = null)
        {
            var color = Add<ColorAdjustments>(profile);
            if (saturation != 0f)
                color.saturation.Override(Saturation + saturation);
            if (contrast != 0f)
                color.contrast.Override(Contrast + contrast);
            if (exposure != 0f)
                color.postExposure.Override(Exposure + exposure);
            if (filter.HasValue)
                color.colorFilter.Override(filter.Value);
            var balance = Add<WhiteBalance>(profile);
            if (temperature != 0f)
                balance.temperature.Override(Temperature + temperature);
            if (tint != 0f)
                balance.tint.Override(tint);
        }

        private static SplitToning Split(VolumeProfile profile, Color shadows, Color highlights)
        {
            var split = Add<SplitToning>(profile);
            split.shadows.Override(shadows);
            split.highlights.Override(highlights);
            return split;
        }

        private static void Vignette(VolumeProfile profile, float intensity, Color color)
        {
            var vignette = Add<Vignette>(profile);
            vignette.intensity.Override(intensity);
            vignette.color.Override(color);
        }

        /// <summary>Loads the profile, or creates it once with <paramref name="fill"/>.</summary>
        private static VolumeProfile Profile(string path, Action<VolumeProfile> fill)
        {
            var profile = AssetDatabase.LoadAssetAtPath<VolumeProfile>(path);
            if (profile != null)
                return profile;
            Directory.CreateDirectory(Folder);
            AssetDatabase.Refresh();
            profile = ScriptableObject.CreateInstance<VolumeProfile>();
            AssetDatabase.CreateAsset(profile, path);
            fill(profile);
            EditorUtility.SetDirty(profile);
            AssetDatabase.SaveAssets();
            return profile;
        }

        /// <summary>Component stored as a sub-asset (a bare profile.Add would not persist).</summary>
        private static T Add<T>(VolumeProfile profile) where T : VolumeComponent
        {
            if (profile.TryGet(out T existing))
                return existing;
            var component = profile.Add<T>();
            component.name = typeof(T).Name;
            component.hideFlags = HideFlags.HideInInspector | HideFlags.HideInHierarchy;
            AssetDatabase.AddObjectToAsset(component, profile);
            EditorUtility.SetDirty(component);
            return component;
        }

        // ---------------------------------------------------------------- Renderer

        private static void ConfigureRenderer(UniversalRendererData renderer)
        {
            var so = new SerializedObject(renderer);
            Set(so, "m_RenderingMode", 2); // Forward+: many point lights (spells, fires, runes)
            so.ApplyModifiedPropertiesWithoutUndo();

            // SSAO grounds low-poly shapes. The feature class is internal: found by name.
            var ssaoType = Type.GetType("UnityEngine.Rendering.Universal.ScreenSpaceAmbientOcclusion, Unity.RenderPipelines.Universal.Runtime");
            if (ssaoType != null && !renderer.rendererFeatures.Exists(f => f != null && f.GetType() == ssaoType))
            {
                var feature = (ScriptableRendererFeature)ScriptableObject.CreateInstance(ssaoType);
                feature.name = "SSAO";
                var featureSo = new SerializedObject(feature);
                Set(featureSo, "m_Settings.Intensity", 0.7f);
                Set(featureSo, "m_Settings.Radius", 0.35f);
                Set(featureSo, "m_Settings.DirectLightingStrength", 0.25f);
                Set(featureSo, "m_Settings.Falloff", 60f);
                featureSo.ApplyModifiedPropertiesWithoutUndo();

                AssetDatabase.AddObjectToAsset(feature, renderer);
                renderer.rendererFeatures.Add(feature);
                if (AssetDatabase.TryGetGUIDAndLocalFileIdentifier(feature, out _, out long localId))
                {
                    var map = new SerializedObject(renderer);
                    var ids = map.FindProperty("m_RendererFeatureMap");
                    if (ids != null)
                    {
                        ids.InsertArrayElementAtIndex(ids.arraySize);
                        ids.GetArrayElementAtIndex(ids.arraySize - 1).longValue = localId;
                        map.ApplyModifiedPropertiesWithoutUndo();
                    }
                }
            }
            EditorUtility.SetDirty(renderer);
        }

        private static void Set(SerializedObject so, string path, object value)
        {
            var property = so.FindProperty(path);
            if (property == null)
            {
                Debug.LogWarning($"[Risk of Magic] {so.targetObject.name}: property {path} not found (URP version?).");
                return;
            }
            switch (value)
            {
                case bool b: property.boolValue = b; break;
                case int i: property.intValue = i; break; // enum value (not index) for enum fields
                case float f: property.floatValue = f; break;
            }
        }
    }
}
