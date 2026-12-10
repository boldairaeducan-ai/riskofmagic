using System.Collections.Generic;
using UnityEngine;

namespace RiskOfMagic.Run.Sanctum
{
    /// <summary>
    /// Level design: magic wall closing the way to the Sanctum, up while the chaos altar of the same index stands.
    /// Driven on every peer by the replicated SanctumEvent mask (no NetworkObject); fades out when it falls.
    /// </summary>
    public class SanctumBarrier : MonoBehaviour
    {
        private static readonly List<SanctumBarrier> all = new();

        [Min(0)] public int index;
        [SerializeField, Tooltip("Hidden when the barrier falls (the frame and pillars stay).")] private GameObject field;
        [SerializeField, Min(0.05f)] private float fadeTime = 1.2f;

        private Collider[] colliders;
        private bool open;
        private float fade = 1f;
        private Vector3 fieldScale;

        public static IReadOnlyList<SanctumBarrier> All => all;

        private void Awake()
        {
            if (field != null)
            {
                colliders = field.GetComponentsInChildren<Collider>(true);
                fieldScale = field.transform.localScale;
            }
            else
                colliders = new Collider[0];
        }

        private void OnEnable() => all.Add(this);
        private void OnDisable() => all.Remove(this);

        /// <summary>Every peer. Immediate when the barrier was already down on join.</summary>
        public void SetOpen(bool value, bool instant)
        {
            if (open == value)
                return;
            open = value;
            foreach (var c in colliders)
                if (c != null)
                    c.enabled = !value;
            if (instant || !value)
            {
                fade = value ? 0f : 1f;
                Apply();
            }
        }

        private void Update()
        {
            if (!open || fade <= 0f)
                return;
            fade = Mathf.Max(0f, fade - Time.deltaTime / fadeTime);
            Apply();
        }

        private void Apply()
        {
            if (field == null)
                return;
            field.SetActive(fade > 0f);
            field.transform.localScale = new Vector3(fieldScale.x, fieldScale.y * Mathf.Max(0.01f, fade), fieldScale.z);
        }
    }
}
