using RiskOfMagic.Combat;
using RiskOfMagic.Combat.Projectiles;
using RiskOfMagic.Core;
using RiskOfMagic.Run.Sanctum;
using Unity.Netcode;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;

namespace RiskOfMagic.Editor
{
    public static partial class PrototypeSceneBuilder
    {
        /// <summary>Invisible network object tracking a map's ChaosSanctum (barrier mask, HUD objective, banishment).</summary>
        private static GameObject BuildSanctumEventPrefab()
        {
            var root = new GameObject("SanctumEvent");
            root.AddComponent<NetworkObject>();
            var sanctumEvent = root.AddComponent<SanctumEvent>();
            SetProperties(sanctumEvent, so => so.FindProperty("banishVfx").objectReferenceValue = AssetDatabase.LoadAssetAtPath<GameObject>(VfxFolder + "/VFX_FireBurst.prefab"));
            return SavePrefab(root, Prefabs + "/Sanctum_Event.prefab");
        }

        internal const string ChaosAltarSettingsPath = "Assets/_Project/Configs/Maps/ChaosAltarSettings.asset";
        private const string SanctumAltarPrefabPath = Prefabs + "/Sanctum_Altar.prefab";

        /// <summary>The chaos altar tuning asset (created with its defaults; the bolt projectile is filled when empty).</summary>
        internal static ChaosAltarSettings LoadChaosAltarSettings(bool create)
        {
            var settings = MapSettingsAssets.Load<ChaosAltarSettings>(ChaosAltarSettingsPath, create);
            if (settings.boltProjectile == null)
            {
                settings.boltProjectile = AssetDatabase.LoadAssetAtPath<ProjectileDefinition>(Root + "/Configs/Projectiles/Projectile_ChaosBolt.asset");
                if (settings.boltProjectile == null)
                    settings.boltProjectile = AssetDatabase.LoadAssetAtPath<ProjectileDefinition>(Root + "/Configs/Projectiles/Projectile_FireBolt.asset");
                if (AssetDatabase.Contains(settings))
                {
                    EditorUtility.SetDirty(settings);
                    AssetDatabase.SaveAssetIfDirty(settings);
                }
            }
            return settings;
        }

        /// <summary>Rebuilds Sanctum_Altar.prefab from the settings (same asset: network id and references kept). Null if the prototype was never built.</summary>
        internal static string RebuildChaosAltarPrefab()
        {
            if (AssetDatabase.LoadAssetAtPath<GameObject>(SanctumAltarPrefabPath) == null)
                return null;
            BuildSanctumAltarPrefab();
            AssetDatabase.SaveAssets();
            return SanctumAltarPrefabPath;
        }

        /// <summary>Chaos altar: an obsidian pyramid with a burning heart, horned obelisks around, enemy team, shootable.</summary>
        private static GameObject BuildSanctumAltarPrefab()
        {
            var settings = LoadChaosAltarSettings(true);
            var root = new GameObject("SanctumAltar");
            var body = root.AddComponent<BoxCollider>();
            body.center = new Vector3(0f, 1.6f, 0f) * settings.scale;
            body.size = new Vector3(3.4f, 3.2f, 3.4f) * settings.scale;

            var obsidian = Mat("M_SanctumAltarObsidian", settings.stoneColor);
            var bone = Mat("M_SanctumAltarBone", settings.hornColor);
            var heart = Mat("M_SanctumAltarHeart", settings.heartColor, unlit: true);
            var rune = Mat("M_SanctumAltarRune", settings.runeColor, unlit: true);

            var visual = new GameObject("Visual");
            visual.transform.SetParent(root.transform, false);
            visual.transform.localScale = Vector3.one * settings.scale;
            GameObject Part(Transform parent, PrimitiveType type, string name, Vector3 position, Vector3 scale, Material material, Vector3 euler = default)
            {
                var part = GameObject.CreatePrimitive(type);
                part.name = name;
                Object.DestroyImmediate(part.GetComponent<Collider>());
                part.transform.SetParent(parent, false);
                part.transform.localPosition = position;
                part.transform.localRotation = Quaternion.Euler(euler);
                part.transform.localScale = scale;
                var renderer = part.GetComponent<Renderer>();
                renderer.sharedMaterial = material;
                if (material == heart || material == rune)
                    renderer.shadowCastingMode = ShadowCastingMode.Off;
                return part;
            }
            Part(visual.transform, PrimitiveType.Cube, "Base", new Vector3(0f, 0.4f, 0f), new Vector3(3.8f, 0.8f, 3.8f), obsidian);
            Part(visual.transform, PrimitiveType.Cube, "Step", new Vector3(0f, 1.1f, 0f), new Vector3(2.8f, 0.6f, 2.8f), obsidian, new Vector3(0f, 45f, 0f));
            Part(visual.transform, PrimitiveType.Cube, "Spire", new Vector3(0f, 2.3f, 0f), new Vector3(1.4f, 1.8f, 1.4f), obsidian);
            Part(visual.transform, PrimitiveType.Sphere, "Heart", new Vector3(0f, 3.6f, 0f), new Vector3(1.2f, 1.2f, 1.2f), heart);
            for (int i = 0; i < 4; i++)
            {
                float angle = i * 90f + 45f;
                var dir = Quaternion.Euler(0f, angle, 0f) * Vector3.forward;
                Part(visual.transform, PrimitiveType.Cube, "Horn", dir * 1.55f + Vector3.up * 2.6f, new Vector3(0.3f, 2.4f, 0.3f), bone, new Vector3(-dir.z * 22f, 0f, dir.x * 22f));
                Part(visual.transform, PrimitiveType.Cube, "Rune", dir * 1.91f + Vector3.up * 0.45f, new Vector3(0.9f, 0.5f, 0.05f), rune, new Vector3(0f, angle, 0f));
            }
            var light = new GameObject("Glow").AddComponent<Light>();
            light.transform.SetParent(visual.transform, false);
            light.transform.localPosition = new Vector3(0f, 3.6f, 0f);
            light.type = LightType.Point;
            light.range = 12f;
            light.intensity = settings.glowIntensity;
            light.color = settings.heartColor;
            light.shadows = LightShadows.None;

            // Awakened: a burning crown above the heart and a brighter light.
            var awakened = new GameObject("Awakened");
            awakened.transform.SetParent(root.transform, false);
            awakened.transform.localScale = Vector3.one * settings.scale;
            for (int i = 0; i < 6; i++)
            {
                var dir = Quaternion.Euler(0f, i * 60f, 0f) * Vector3.forward;
                Part(awakened.transform, PrimitiveType.Sphere, "Flame", dir * 0.9f + Vector3.up * 4.3f, new Vector3(0.35f, 0.9f, 0.35f), heart);
            }
            var fury = new GameObject("Fury").AddComponent<Light>();
            fury.transform.SetParent(awakened.transform, false);
            fury.transform.localPosition = new Vector3(0f, 4f, 0f);
            fury.type = LightType.Point;
            fury.color = new Color(1f, 0.2f, 0.05f);
            fury.range = 18f;
            fury.intensity = settings.awakenedGlowIntensity;
            fury.shadows = LightShadows.None;
            awakened.SetActive(false);

            root.AddComponent<NetworkObject>();
            var health = root.AddComponent<Health>();
            SetProperties(health, so => so.FindProperty("team").enumValueIndex = (int)Team.Enemy);
            var altar = root.AddComponent<SanctumAltar>();
            SetProperties(altar, so =>
            {
                so.FindProperty("tuning").objectReferenceValue = settings;
                so.FindProperty("muzzleOffset").vector3Value = new Vector3(0f, 3.2f * settings.scale, 0f);
                so.FindProperty("visual").objectReferenceValue = visual;
                so.FindProperty("awakenedVisual").objectReferenceValue = awakened;
                so.FindProperty("breakVfx").objectReferenceValue = AssetDatabase.LoadAssetAtPath<GameObject>(VfxFolder + "/VFX_Explosion.prefab");
                so.FindProperty("novaWarningVfx").objectReferenceValue = AssetDatabase.LoadAssetAtPath<GameObject>(VfxFolder + "/VFX_Telegraph.prefab");
                so.FindProperty("novaVfx").objectReferenceValue = AssetDatabase.LoadAssetAtPath<GameObject>(VfxFolder + "/VFX_FireBurst.prefab");
            });
            return SavePrefab(root, SanctumAltarPrefabPath);
        }
    }
}
