using System.Collections.Generic;
using RiskOfMagic.Audio;
using RiskOfMagic.Feedback;
using RiskOfMagic.Player;
using UnityEngine;
using UnityEngine.Rendering;

namespace RiskOfMagic.Run.Sanctum
{
    /// <summary>
    /// Cosmetic (every peer): giant glowing chains plunging from the sky onto a chaos altar, in the colour of its barrier,
    /// so the altars are seen from across the map. When the altar breaks they snap: the lowest links fall, the rest is
    /// pulled back up into the sky. Tuning: ChaosAltarSettings (« Chaînes »).
    /// </summary>
    public class SanctumAltarChains : MonoBehaviour
    {
        private static readonly Dictionary<(int links, float size), Mesh> Meshes = new();
        private static readonly int BaseColorId = Shader.PropertyToID("_BaseColor");
        private static readonly int ColorId = Shader.PropertyToID("_Color");

        private const int StubLinks = 5;

        private readonly List<Chain> chains = new();
        private Material material;
        private Color glow;
        private float pulseSeed;
        private bool broken;

        private class Chain
        {
            public Transform Root;
            public Vector3 Direction;
            public float Speed;
            public Transform Stub;
            public Vector3 StubVelocity, StubSpin;
        }

        /// <summary>Builds the chains around the altar (call once, after spawn).</summary>
        public void Build(ChaosAltarSettings settings, int barrier)
        {
            if (settings == null || settings.chainCount <= 0 || chains.Count > 0)
                return;
            var colors = settings.chainColors;
            Color color = colors != null && colors.Length > 0 ? colors[Mathf.Clamp(barrier, 0, colors.Length - 1)] : new Color(1f, 0.25f, 0.1f);
            glow = color * settings.chainGlow;
            glow.a = 1f;
            material = CreateMaterial(glow);
            pulseSeed = Random.value * 10f;

            float link = Mathf.Max(0.2f, settings.chainLinkSize);
            Vector3 anchor = AnchorPoint(settings);
            float yaw = Random.Range(0f, 360f);
            for (int i = 0; i < settings.chainCount; i++)
            {
                float angle = yaw + i * 360f / settings.chainCount + Random.Range(-12f, 12f);
                var horizontal = Quaternion.Euler(0f, angle, 0f) * Vector3.forward * settings.chainSpread * Random.Range(0.8f, 1.2f);
                Vector3 sky = anchor + horizontal + Vector3.up * settings.chainHeight * Random.Range(0.9f, 1.1f);
                Vector3 bottom = anchor + horizontal.normalized * settings.chainAnchorRadius;
                Vector3 direction = (sky - bottom).normalized;
                float length = Vector3.Distance(bottom, sky);
                int links = Mathf.CeilToInt(length / (link * 0.78f));

                var go = new GameObject($"SkyChain_{i}");
                go.transform.SetParent(transform, true);
                go.transform.SetPositionAndRotation(bottom, Quaternion.FromToRotation(Vector3.up, direction) * Quaternion.Euler(0f, Random.Range(0f, 90f), 0f));
                AddRenderer(go, ChainMesh(links, link));
                chains.Add(new Chain { Root = go.transform, Direction = direction });

                // Iron shackle where the chain bites into the altar.
                var shackle = GameObject.CreatePrimitive(PrimitiveType.Cube);
                Destroy(shackle.GetComponent<Collider>());
                shackle.name = "Shackle";
                shackle.transform.SetParent(go.transform, false);
                shackle.transform.localScale = new Vector3(link * 0.9f, link * 0.5f, link * 0.9f);
                shackle.GetComponent<Renderer>().sharedMaterial = material;
            }
        }

        private Vector3 AnchorPoint(ChaosAltarSettings settings) => transform.position + Vector3.up * (settings.chainAnchorHeight * Mathf.Max(0.5f, settings.scale));

        /// <summary>The altar broke: chains snap and are pulled back into the sky.</summary>
        public void Break()
        {
            if (broken || chains.Count == 0)
                return;
            broken = true;
            var settings = GetComponent<SanctumAltar>() != null ? GetComponent<SanctumAltar>().Settings : null;
            float link = settings != null ? Mathf.Max(0.2f, settings.chainLinkSize) : 1.6f;

            // The chains outlive the altar (despawned shortly after): moved to a root of their own.
            var holder = new GameObject("SkyChains_Broken").transform;
            foreach (var chain in chains)
            {
                chain.Root.SetParent(holder, true);
                Vector3 bottom = chain.Root.position;
                // The lowest links break off and fall; the chain itself jumps up past them.
                var stub = new GameObject("FallingLinks");
                stub.transform.SetParent(holder, false);
                stub.transform.SetPositionAndRotation(bottom, chain.Root.rotation);
                AddRenderer(stub, ChainMesh(StubLinks, link));
                chain.Stub = stub.transform;
                chain.StubVelocity = -chain.Direction * 2f + Random.insideUnitSphere * 3f + Vector3.up * 2f;
                chain.StubSpin = Random.insideUnitSphere * 220f;
                chain.Root.position += chain.Direction * (StubLinks * link * 0.78f);
                if (chain.Root.childCount > 0)
                    Destroy(chain.Root.GetChild(0).gameObject); // shackle stays on the altar's wreck
                chain.Speed = 4f;
                HitSparks.Burst(bottom, chain.Direction, glow, 26, 1.6f, 1.5f);
            }
            var runner = holder.gameObject.AddComponent<BrokenChainsRunner>();
            runner.Init(chains.ToArray(), material);
            chains.Clear();

            var config = AudioService.Config;
            AudioService.PlayAt(config != null ? config.sanctumChainsBreak : null, transform.position);
            var local = PlayerAvatar.Local;
            if (local != null && local.Look != null && local.Look.Effects != null)
            {
                float distance = Vector3.Distance(local.transform.position, transform.position);
                local.Look.Effects.AddTrauma(0.6f * Mathf.Clamp01(1f - distance / 70f));
            }
        }

        private void Update()
        {
            if (material == null || broken)
                return;
            float pulse = 0.8f + 0.2f * Mathf.Sin(Time.time * 2.2f + pulseSeed);
            SetColor(material, glow * pulse);
        }

        private void OnDestroy()
        {
            // Without a break (stage ended), the chains go with the altar; the material is shared with broken chains otherwise.
            if (!broken && material != null)
                Destroy(material);
        }

        // ---------------------------------------------------------------- Broken chains

        private class BrokenChainsRunner : MonoBehaviour
        {
            private const float Lifetime = 3.5f;
            private Chain[] items;
            private Material material;
            private float age;
            private Color baseColor;

            public void Init(Chain[] chains, Material shared)
            {
                items = chains;
                material = shared;
                baseColor = shared != null ? GetColor(shared) : Color.white;
            }

            private void Update()
            {
                float dt = Time.deltaTime;
                age += dt;
                foreach (var chain in items)
                {
                    if (chain.Root != null)
                    {
                        chain.Speed += 30f * dt; // yanked up, faster and faster
                        chain.Root.position += chain.Direction * chain.Speed * dt;
                    }
                    if (chain.Stub != null)
                    {
                        chain.StubVelocity += Physics.gravity * dt;
                        chain.Stub.position += chain.StubVelocity * dt;
                        chain.Stub.Rotate(chain.StubSpin * dt, Space.World);
                        float shrink = Mathf.Clamp01((Lifetime - age) / 1f);
                        chain.Stub.localScale = Vector3.one * shrink;
                    }
                }
                if (material != null)
                    SetColor(material, baseColor * Mathf.Clamp01(1f - age / Lifetime));
                if (age >= Lifetime)
                    Destroy(gameObject);
            }

            private void OnDestroy()
            {
                if (material != null)
                    Destroy(material);
            }
        }

        // ---------------------------------------------------------------- Mesh and material

        private void AddRenderer(GameObject go, Mesh mesh)
        {
            go.AddComponent<MeshFilter>().sharedMesh = mesh;
            var renderer = go.AddComponent<MeshRenderer>();
            renderer.sharedMaterial = material;
            renderer.shadowCastingMode = ShadowCastingMode.Off; // 100 m of chain: no shadow cost
            renderer.receiveShadows = false;
        }

        private static Material CreateMaterial(Color color)
        {
            var shader = Shader.Find("Universal Render Pipeline/Unlit");
            Material result;
            if (shader != null)
                result = new Material(shader);
            else
            {
                var config = HitFeedbackConfig.Instance;
                result = config != null && config.sparkMaterial != null ? new Material(config.sparkMaterial) : new Material(Shader.Find("Sprites/Default"));
            }
            result.name = "SkyChain";
            if (result.HasProperty("_Cull"))
                result.SetFloat("_Cull", 0f); // both faces: generated links
            SetColor(result, color);
            return result;
        }

        private static void SetColor(Material material, Color color)
        {
            if (material.HasProperty(BaseColorId))
                material.SetColor(BaseColorId, color);
            if (material.HasProperty(ColorId))
                material.SetColor(ColorId, color);
        }

        private static Color GetColor(Material material)
            => material.HasProperty(BaseColorId) ? material.GetColor(BaseColorId) : material.HasProperty(ColorId) ? material.GetColor(ColorId) : Color.white;

        /// <summary>Chain of oval links along +Y from the origin, alternate links turned 90° (shared per length).</summary>
        private static Mesh ChainMesh(int links, float size)
        {
            var key = (links, Mathf.Round(size * 100f) / 100f);
            if (Meshes.TryGetValue(key, out var cached) && cached != null)
                return cached;

            const int ringSegments = 14, tubeSegments = 6;
            float halfLength = size * 0.5f, halfWidth = size * 0.3f, tube = size * 0.11f;
            float pitch = size * 0.78f;
            var vertices = new List<Vector3>(links * ringSegments * tubeSegments);
            var normals = new List<Vector3>(vertices.Capacity);
            var triangles = new List<int>(links * ringSegments * tubeSegments * 6);
            for (int l = 0; l < links; l++)
            {
                var rotation = Quaternion.Euler(0f, l % 2 == 0 ? 0f : 90f, 0f);
                var center = Vector3.up * (halfLength + l * pitch);
                int start = vertices.Count;
                for (int i = 0; i < ringSegments; i++)
                {
                    float a = i / (float)ringSegments * Mathf.PI * 2f;
                    // Oval link in the XY plane.
                    var ring = new Vector3(Mathf.Cos(a) * halfWidth, Mathf.Sin(a) * halfLength, 0f);
                    var outward = new Vector3(Mathf.Cos(a) / halfWidth, Mathf.Sin(a) / halfLength, 0f).normalized;
                    for (int j = 0; j < tubeSegments; j++)
                    {
                        float b = j / (float)tubeSegments * Mathf.PI * 2f;
                        var normal = outward * Mathf.Cos(b) + Vector3.forward * Mathf.Sin(b);
                        vertices.Add(center + rotation * (ring + normal * tube));
                        normals.Add(rotation * normal);
                    }
                }
                for (int i = 0; i < ringSegments; i++)
                    for (int j = 0; j < tubeSegments; j++)
                    {
                        int i1 = (i + 1) % ringSegments, j1 = (j + 1) % tubeSegments;
                        int a0 = start + i * tubeSegments + j, a1 = start + i * tubeSegments + j1;
                        int b0 = start + i1 * tubeSegments + j, b1 = start + i1 * tubeSegments + j1;
                        triangles.Add(a0); triangles.Add(b0); triangles.Add(b1);
                        triangles.Add(a0); triangles.Add(b1); triangles.Add(a1);
                    }
            }
            var mesh = new Mesh { name = $"SkyChain_{links}" };
            if (vertices.Count > 65000)
                mesh.indexFormat = IndexFormat.UInt32;
            mesh.SetVertices(vertices);
            mesh.SetNormals(normals);
            mesh.SetTriangles(triangles, 0);
            mesh.RecalculateBounds();
            Meshes[key] = mesh;
            return mesh;
        }
    }
}
