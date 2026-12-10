using Unity.Netcode;
using UnityEngine;

namespace RiskOfMagic.Maps
{
    /// <summary>
    /// Floating rock that forms and breaks a path on a cycle: it rests at its formed pose (in the path) for part of the
    /// period, drifts away to its scattered offset, then comes back. Read from the server time, so every peer moves it in
    /// sync without a NetworkObject. Players standing on it are carried (PlayerMotor). Never in the NavMesh: the paths it
    /// makes are shortcuts for players only.
    /// </summary>
    public class FloatingRock : MonoBehaviour
    {
        [SerializeField, Min(1f)] private float period = 16f;
        [SerializeField, Min(0f)] private float phaseOffset;
        [SerializeField, Range(0.1f, 0.9f), Tooltip("Share of the period spent in the formed pose.")] private float formedShare = 0.45f;
        [SerializeField, Range(0.05f, 0.45f), Tooltip("Share of the period spent moving each way.")] private float travelShare = 0.15f;
        [SerializeField, Tooltip("Offset from the formed pose when scattered (world space).")] private Vector3 scatteredOffset = new(0f, -6f, 8f);
        [SerializeField, Tooltip("Yaw turned when scattered (degrees).")] private float scatteredYaw = 40f;
        [SerializeField, Min(0f), Tooltip("Idle bobbing (m), also in the formed pose.")] private float bob = 0.15f;

        private Vector3 formedPosition;
        private Quaternion formedRotation;
        private bool initialized;

        /// <summary>0 = formed, 1 = scattered.</summary>
        public float Scatter { get; private set; }

        private void Awake() => Initialize();

        private void Initialize()
        {
            if (initialized)
                return;
            initialized = true;
            formedPosition = transform.position;
            formedRotation = transform.rotation;
        }

        private static double Now
        {
            get
            {
                var manager = NetworkManager.Singleton;
                return manager != null && manager.IsListening ? manager.ServerTime.Time : Time.timeAsDouble;
            }
        }

        private void FixedUpdate() => Move();

        private void Update() => Move();

        private void Move()
        {
            Initialize();
            double t = Now + phaseOffset;
            float cycle = (float)(t % period) / period;
            // formed → travel out → scattered → travel back.
            float scatteredShare = Mathf.Max(0f, 1f - formedShare - 2f * travelShare);
            float s;
            if (cycle < formedShare)
                s = 0f;
            else if (cycle < formedShare + travelShare)
                s = Mathf.SmoothStep(0f, 1f, (cycle - formedShare) / travelShare);
            else if (cycle < formedShare + travelShare + scatteredShare)
                s = 1f;
            else
                s = Mathf.SmoothStep(1f, 0f, (cycle - formedShare - travelShare - scatteredShare) / travelShare);
            Scatter = s;
            float wobble = Mathf.Sin((float)(t * 0.9) + phaseOffset) * bob;
            transform.SetPositionAndRotation(formedPosition + scatteredOffset * s + Vector3.up * wobble,
                Quaternion.Euler(0f, scatteredYaw * s, 0f) * formedRotation);
        }

        private void OnDrawGizmosSelected()
        {
            var origin = Application.isPlaying ? formedPosition : transform.position;
            Gizmos.color = new Color(1f, 0.4f, 0.2f);
            Gizmos.DrawLine(origin, origin + scatteredOffset);
            Gizmos.DrawWireSphere(origin + scatteredOffset, 1f);
        }
    }
}
