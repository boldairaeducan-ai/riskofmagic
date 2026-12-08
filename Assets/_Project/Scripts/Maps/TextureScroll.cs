using UnityEngine;

namespace RiskOfMagic.Maps
{
    /// <summary>Scrolls the main texture of this renderer (drifting clouds, water). Local and cosmetic only.</summary>
    [RequireComponent(typeof(Renderer))]
    public class TextureScroll : MonoBehaviour
    {
        [SerializeField, Tooltip("UV offset per second.")] private Vector2 speed = new(0.002f, 0.001f);
        [SerializeField] private string textureProperty = "_BaseMap";

        private Material material;
        private Vector2 baseOffset;

        private void Start()
        {
            material = GetComponent<Renderer>().material; // own instance
            if (!material.HasProperty(textureProperty))
                textureProperty = "_MainTex";
            baseOffset = material.GetTextureOffset(textureProperty);
        }

        private void Update()
        {
            if (material == null)
                return;
            Vector2 offset = baseOffset + speed * Time.time;
            material.SetTextureOffset(textureProperty, new Vector2(Mathf.Repeat(offset.x, 1f), Mathf.Repeat(offset.y, 1f)));
        }

        private void OnDestroy()
        {
            if (material != null)
                Destroy(material);
        }
    }
}
