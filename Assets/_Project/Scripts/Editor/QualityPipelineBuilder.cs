using System;
using System.IO;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;

namespace RiskOfMagic.Editor
{
    /// <summary>
    /// One URP asset per quality level (Settings/Quality/URP_{level}.asset, copies of the default URP asset) so the
    /// « Qualité graphique » option really changes rendering cost: render scale, MSAA, HDR, shadows, SSAO, lights.
    /// Low tiers use a copy of the renderer without SSAO. Assets are created once (tune them freely); Reset re-applies
    /// the values below.
    /// </summary>
    public static class QualityPipelineBuilder
    {
        private const string Folder = "Assets/_Project/Settings/Quality";
        private const string NoSsaoRendererPath = Folder + "/URP_Renderer_NoSSAO.asset";
        private const string DefaultLevel = "High";

        private readonly struct Tier
        {
            public readonly float RenderScale, ShadowDistance;
            public readonly int Msaa, Cascades, ShadowResolution, LightsPerObject;
            public readonly bool Hdr, SoftShadows, Ssao;

            public Tier(float renderScale, int msaa, bool hdr, float shadowDistance, int cascades, int shadowResolution,
                bool softShadows, bool ssao, int lightsPerObject)
            {
                RenderScale = renderScale; Msaa = msaa; Hdr = hdr; ShadowDistance = shadowDistance; Cascades = cascades;
                ShadowResolution = shadowResolution; SoftShadows = softShadows; Ssao = ssao; LightsPerObject = lightsPerObject;
            }
        }

        private static Tier For(string level) => level switch
        {
            "Very Low" => new Tier(0.7f, 1, false, 25f, 1, 512, false, false, 2),
            "Low" => new Tier(0.85f, 1, true, 35f, 1, 1024, false, false, 2),
            "Medium" => new Tier(1f, 1, true, 50f, 1, 1024, false, false, 4),
            "High" => new Tier(1f, 2, true, 60f, 2, 2048, false, true, 4),
            "Very High" => new Tier(1f, 4, true, 80f, 2, 2048, true, true, 8),
            "Ultra" => new Tier(1f, 4, true, 120f, 4, 4096, true, true, 8),
            _ => new Tier(1f, 1, true, 50f, 1, 1024, false, false, 4)
        };

        [MenuItem("Tools/Risk of Magic/Quality/Build Quality Pipelines")]
        public static void Build() => Run(reset: false);

        [MenuItem("Tools/Risk of Magic/Quality/Reset Quality Pipelines")]
        public static void Reset()
        {
            if (EditorUtility.DisplayDialog("Qualité", "Réappliquer les valeurs par défaut à tous les assets URP de qualité ?", "Oui", "Annuler"))
                Run(reset: true);
        }

        private static void Run(bool reset)
        {
            if (GraphicsSettings.defaultRenderPipeline is not UniversalRenderPipelineAsset source)
            {
                Debug.LogWarning("[Quality] No URP asset in Graphics settings.");
                return;
            }
            Directory.CreateDirectory(Folder);
            AssetDatabase.Refresh();

            var noSsao = NoSsaoRenderer(source);
            var quality = new SerializedObject(AssetDatabase.LoadAllAssetsAtPath("ProjectSettings/QualitySettings.asset")[0]);
            var levels = quality.FindProperty("m_QualitySettings");
            for (int i = 0; i < levels.arraySize; i++)
            {
                var level = levels.GetArrayElementAtIndex(i);
                string name = level.FindPropertyRelative("name").stringValue;
                string path = $"{Folder}/URP_{name.Replace(" ", "")}.asset";
                var asset = AssetDatabase.LoadAssetAtPath<UniversalRenderPipelineAsset>(path);
                bool created = asset == null;
                if (created)
                {
                    AssetDatabase.CopyAsset(AssetDatabase.GetAssetPath(source), path);
                    asset = AssetDatabase.LoadAssetAtPath<UniversalRenderPipelineAsset>(path);
                }
                if (created || reset)
                    Apply(asset, For(name), noSsao);
                level.FindPropertyRelative("customRenderPipeline").objectReferenceValue = asset;
            }
            quality.ApplyModifiedPropertiesWithoutUndo();

            int defaultIndex = Array.IndexOf(QualitySettings.names, DefaultLevel);
            if (defaultIndex >= 0)
                QualitySettings.SetQualityLevel(defaultIndex, true);
            AssetDatabase.SaveAssets();
            Debug.Log($"[Quality] URP assets assigned to {levels.arraySize} quality levels (default: {DefaultLevel}).");
        }

        private static void Apply(UniversalRenderPipelineAsset asset, Tier tier, UniversalRendererData noSsao)
        {
            var so = new SerializedObject(asset);
            Set(so, "m_RenderScale", tier.RenderScale);
            Set(so, "m_UpscalingFilter", tier.RenderScale < 1f ? 3 : 0); // FSR when downscaled (enum value: FSR = 3)
            Set(so, "m_MSAA", tier.Msaa);
            Set(so, "m_SupportsHDR", tier.Hdr);
            Set(so, "m_ShadowDistance", tier.ShadowDistance);
            Set(so, "m_ShadowCascadeCount", tier.Cascades);
            Set(so, "m_MainLightShadowmapResolution", tier.ShadowResolution);
            Set(so, "m_SoftShadowsSupported", tier.SoftShadows);
            Set(so, "m_AdditionalLightsPerObjectLimit", tier.LightsPerObject);
            Set(so, "m_AdditionalLightShadowsSupported", false);
            if (!tier.Ssao && noSsao != null)
            {
                var list = so.FindProperty("m_RendererDataList");
                list.arraySize = 1;
                list.GetArrayElementAtIndex(0).objectReferenceValue = noSsao;
                Set(so, "m_DefaultRendererIndex", 0);
            }
            so.ApplyModifiedPropertiesWithoutUndo();
            EditorUtility.SetDirty(asset);
        }

        /// <summary>Copy of the default renderer with its SSAO feature turned off (created once).</summary>
        private static UniversalRendererData NoSsaoRenderer(UniversalRenderPipelineAsset source)
        {
            var existing = AssetDatabase.LoadAssetAtPath<UniversalRendererData>(NoSsaoRendererPath);
            if (existing != null)
                return existing;
            var list = new SerializedObject(source).FindProperty("m_RendererDataList");
            if (list == null || list.arraySize == 0 || list.GetArrayElementAtIndex(0).objectReferenceValue is not UniversalRendererData renderer)
                return null;
            AssetDatabase.CopyAsset(AssetDatabase.GetAssetPath(renderer), NoSsaoRendererPath);
            var copy = AssetDatabase.LoadAssetAtPath<UniversalRendererData>(NoSsaoRendererPath);
            if (copy == null)
                return null;
            foreach (var feature in copy.rendererFeatures)
                if (feature != null && feature.GetType().Name == "ScreenSpaceAmbientOcclusion")
                {
                    feature.SetActive(false);
                    EditorUtility.SetDirty(feature);
                }
            EditorUtility.SetDirty(copy);
            return copy;
        }

        private static void Set(SerializedObject so, string path, object value)
        {
            var property = so.FindProperty(path);
            if (property == null)
            {
                Debug.LogWarning($"[Quality] {so.targetObject.name}: property {path} not found (URP version?).");
                return;
            }
            switch (value)
            {
                case bool b: property.boolValue = b; break;
                case int i: property.intValue = i; break;
                case float f: property.floatValue = f; break;
            }
        }
    }
}
