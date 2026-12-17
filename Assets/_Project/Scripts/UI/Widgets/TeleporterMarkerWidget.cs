using RiskOfMagic.Run;
using TMPro;
using UnityEngine;

namespace RiskOfMagic.UI
{
    /// <summary>
    /// Once the teleporter is open (charged and boss defeated: <see cref="TeleporterState.Ready"/>), a marker over it with
    /// the distance; off screen or behind the camera, it sticks to the screen edge with an arrow pointing to it.
    /// </summary>
    public class TeleporterMarkerWidget : HudWidget
    {
        [SerializeField] private RectTransform marker;
        [SerializeField] private RectTransform arrow;
        [SerializeField] private TMP_Text distanceLabel;
        [SerializeField] private float heightOffset = 4f;
        [SerializeField, Tooltip("Screen-edge margin (canvas units).")] private float edgeMargin = 60f;

        private RectTransform space;
        private int shownDistance = -1;

        private void Awake()
        {
            space = (RectTransform)transform;
            SetVisible(false);
        }

        protected override void OnUnbind() => SetVisible(false);

        protected override void Tick()
        {
            var teleporter = Teleporter.Instance;
            var cam = ScreenProjection.GetGameplayCamera();
            if (teleporter == null || !teleporter.IsSpawned || teleporter.State != TeleporterState.Ready || cam == null || marker == null)
            {
                SetVisible(false);
                return;
            }
            SetVisible(true);

            Vector3 world = teleporter.transform.position + Vector3.up * heightOffset;
            Vector3 screen = cam.WorldToScreenPoint(world);
            bool behind = screen.z < 0f;
            if (behind) // mirrored behind the camera: push it to the opposite edge
                screen = new Vector3(Screen.width - screen.x, Screen.height - screen.y, -screen.z);
            RectTransformUtility.ScreenPointToLocalPointInRectangle(space, screen, null, out var local);

            Rect rect = space.rect;
            Vector2 center = rect.center;
            Vector2 half = rect.size * 0.5f - Vector2.one * edgeMargin;
            Vector2 offset = local - center;
            bool outside = behind || Mathf.Abs(offset.x) > half.x || Mathf.Abs(offset.y) > half.y;
            if (outside)
            {
                if (behind && offset.sqrMagnitude < 1f)
                    offset = Vector2.down; // straight behind: bottom edge
                float scale = Mathf.Min(half.x / Mathf.Max(0.001f, Mathf.Abs(offset.x)), half.y / Mathf.Max(0.001f, Mathf.Abs(offset.y)));
                offset *= scale;
            }
            marker.anchoredPosition = center + offset;

            if (arrow != null)
            {
                arrow.gameObject.SetActive(outside);
                if (outside)
                {
                    float angle = Mathf.Atan2(offset.y, offset.x) * Mathf.Rad2Deg;
                    arrow.localRotation = Quaternion.Euler(0f, 0f, angle - 90f);
                    arrow.anchoredPosition = offset.normalized * 34f;
                }
            }

            if (distanceLabel != null && Player != null)
            {
                int meters = Mathf.RoundToInt(Vector3.Distance(Player.transform.position, teleporter.transform.position));
                if (meters != shownDistance)
                {
                    shownDistance = meters;
                    distanceLabel.text = $"{meters} m";
                }
            }
        }

        private void SetVisible(bool visible)
        {
            if (marker != null && marker.gameObject.activeSelf != visible)
                marker.gameObject.SetActive(visible);
        }
    }
}
