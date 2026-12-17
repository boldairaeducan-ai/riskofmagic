using UnityEngine;

namespace RiskOfMagic.Maps
{
    /// <summary>
    /// One point of a <see cref="CaveShape"/>'s path: its position is the tunnel axis, the radius its half-width. Nodes are
    /// linked in hierarchy order; a node starting a new branch links to <see cref="branchFrom"/> (or to nothing). A big
    /// node makes a chamber; nodes without flat floor make round tubes (shafts, chimneys). Editor data only.
    /// </summary>
    public class CaveNode : MonoBehaviour
    {
        [Min(0.5f)] public float radius = 3.2f;
        [Tooltip("Sol plat (marchable) sous l'axe. Désactivé : tube rond (puits, cheminée).")]
        public bool flatFloor = true;
        [Range(0f, 1f), Tooltip("Profondeur du sol sous l'axe, en fraction du rayon.")] public float floorDepth = 0.6f;
        [Tooltip("Ne se relie pas au nœud précédent : commence une nouvelle branche.")] public bool startsNewBranch;
        [Tooltip("Nouvelle branche : nœud de départ (souvent une salle). Vide : la branche commence ici.")] public CaveNode branchFrom;

        public float FloorY => transform.position.y - floorDepth * radius;

        private void OnDrawGizmos()
        {
            Gizmos.color = new Color(1f, 0.6f, 0.2f, 0.9f);
            Gizmos.DrawWireSphere(transform.position, radius);
            if (!flatFloor)
                return;
            Gizmos.color = new Color(0.3f, 1f, 0.4f, 0.9f);
            float half = Mathf.Sqrt(Mathf.Max(0f, radius * radius - floorDepth * radius * floorDepth * radius));
            var c = new Vector3(transform.position.x, FloorY, transform.position.z);
            Gizmos.DrawWireCube(c, new Vector3(half * 2f, 0.02f, half * 2f));
        }
    }
}
