using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;

namespace RiskOfMagic.Feedback
{
    /// <summary>Teleport transition particles: one mesh of soft quads stretched along their velocity (single draw call).</summary>
    public class WarpParticles : MaskableGraphic
    {
        public struct Particle
        {
            public Vector2 Position, Velocity;
            public float Acceleration, Width, Stretch, Life, Age, Alpha;
            public Color Color;
        }

        public Texture Texture;
        public int MaxParticles = 900;
        private readonly List<Particle> items = new();

        public override Texture mainTexture => Texture != null ? Texture : s_WhiteTexture;
        public Vector2 HalfSize => rectTransform.rect.size * 0.5f;

        public void Add(Particle particle)
        {
            if (items.Count < MaxParticles)
                items.Add(particle);
        }

        public void Clear()
        {
            items.Clear();
            SetVerticesDirty();
        }

        public void Step(float dt)
        {
            Vector2 half = HalfSize;
            for (int i = items.Count - 1; i >= 0; i--)
            {
                var p = items[i];
                p.Age += dt;
                p.Velocity *= Mathf.Max(0f, 1f + p.Acceleration * dt);
                p.Position += p.Velocity * dt;
                bool outside = Mathf.Abs(p.Position.x) > half.x * 1.3f || Mathf.Abs(p.Position.y) > half.y * 1.3f;
                if (p.Age >= p.Life || outside)
                    items.RemoveAt(i);
                else
                    items[i] = p;
            }
            SetVerticesDirty();
        }

        protected override void OnPopulateMesh(VertexHelper vh)
        {
            vh.Clear();
            Vector2 center = rectTransform.rect.center;
            foreach (var p in items)
            {
                float speed = p.Velocity.magnitude;
                Vector2 along = speed > 0.01f ? p.Velocity / speed : Vector2.up;
                Vector2 across = new Vector2(-along.y, along.x);
                float length = p.Width + speed * p.Stretch;
                float fadeIn = Mathf.Clamp01(p.Age / 0.08f), fadeOut = Mathf.Clamp01((p.Life - p.Age) / 0.2f);
                var c = p.Color;
                c.a = p.Alpha * fadeIn * fadeOut;
                Vector2 pos = center + p.Position;
                Vector2 a = along * length, w = across * p.Width;
                int start = vh.currentVertCount;
                vh.AddVert(pos - a - w, c, new Vector2(0f, 0f));
                vh.AddVert(pos - a + w, c, new Vector2(0f, 1f));
                vh.AddVert(pos + a + w, c, new Vector2(1f, 1f));
                vh.AddVert(pos + a - w, c, new Vector2(1f, 0f));
                vh.AddTriangle(start, start + 1, start + 2);
                vh.AddTriangle(start + 2, start + 3, start);
            }
        }
    }
}
