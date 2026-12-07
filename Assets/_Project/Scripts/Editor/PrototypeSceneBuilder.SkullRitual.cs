using RiskOfMagic.Combat;
using RiskOfMagic.Core;
using RiskOfMagic.Run.Secrets;
using Unity.Netcode;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;

namespace RiskOfMagic.Editor
{
    public static partial class PrototypeSceneBuilder
    {
        /// <summary>Invisible network object tracking a map's SkullRitual (HUD objective, boss, reward).</summary>
        private static GameObject BuildSkullRitualEventPrefab()
        {
            var root = new GameObject("SkullRitualEvent");
            root.AddComponent<NetworkObject>();
            root.AddComponent<SkullRitualEvent>();
            return SavePrefab(root, Prefabs + "/Secret_SkullRitualEvent.prefab");
        }

        /// <summary>Cursed skull: a floating bone skull with glowing eyes, enemy team, shootable.</summary>
        private static GameObject BuildRitualSkullPrefab()
        {
            var root = new GameObject("RitualSkull");
            var collider = root.AddComponent<SphereCollider>();
            collider.radius = 0.6f;
            collider.center = new Vector3(0f, 0.6f, 0f);

            var visual = new GameObject("Visual");
            visual.transform.SetParent(root.transform, false);
            visual.transform.localPosition = new Vector3(0f, 0.6f, 0f);
            var bone = Mat("M_RitualSkullBone", new Color(0.78f, 0.74f, 0.64f));
            var glow = Mat("M_RitualSkullGlow", new Color(0.75f, 0.35f, 1f), unlit: true);
            void Part(PrimitiveType type, string name, Vector3 position, Vector3 scale, Material material)
            {
                var part = GameObject.CreatePrimitive(type);
                part.name = name;
                Object.DestroyImmediate(part.GetComponent<Collider>());
                part.transform.SetParent(visual.transform, false);
                part.transform.localPosition = position;
                part.transform.localScale = scale;
                part.GetComponent<Renderer>().sharedMaterial = material;
                if (material == glow)
                    part.GetComponent<Renderer>().shadowCastingMode = ShadowCastingMode.Off;
            }
            Part(PrimitiveType.Sphere, "Cranium", new Vector3(0f, 0.08f, 0f), new Vector3(0.8f, 0.75f, 0.85f), bone);
            Part(PrimitiveType.Cube, "Jaw", new Vector3(0f, -0.3f, 0.12f), new Vector3(0.48f, 0.22f, 0.5f), bone);
            Part(PrimitiveType.Sphere, "EyeL", new Vector3(-0.17f, 0.04f, 0.36f), new Vector3(0.2f, 0.17f, 0.12f), glow);
            Part(PrimitiveType.Sphere, "EyeR", new Vector3(0.17f, 0.04f, 0.36f), new Vector3(0.2f, 0.17f, 0.12f), glow);
            var light = new GameObject("Glow").AddComponent<Light>();
            light.transform.SetParent(visual.transform, false);
            light.transform.localPosition = new Vector3(0f, 0f, 0.6f);
            light.type = LightType.Point;
            light.color = new Color(0.7f, 0.35f, 1f);
            light.range = 6f;
            light.intensity = 2.5f;
            light.shadows = LightShadows.None;

            root.AddComponent<NetworkObject>();
            var health = root.AddComponent<Health>();
            SetProperties(health, so => so.FindProperty("team").enumValueIndex = (int)Team.Enemy);
            var skull = root.AddComponent<RitualSkull>();
            SetProperties(skull, so =>
            {
                so.FindProperty("visual").objectReferenceValue = visual;
                so.FindProperty("breakVfx").objectReferenceValue = AssetDatabase.LoadAssetAtPath<GameObject>(VfxFolder + "/VFX_CursePulse.prefab");
            });
            return SavePrefab(root, Prefabs + "/Secret_RitualSkull.prefab");
        }
    }
}
