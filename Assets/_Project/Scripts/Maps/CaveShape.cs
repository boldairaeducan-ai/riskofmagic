using System;
using System.Collections.Generic;
using UnityEngine;

namespace RiskOfMagic.Maps
{
    /// <summary>
    /// Hand-placed cave "inside" the terrain: child <see cref="CaveNode"/>s draw its path. The inspector button « Creuser la
    /// caverne » (Editor/CaveCarver) builds the cave mesh (child CaveMesh, with collider), cuts terrain holes where the
    /// ground lies inside the cave and can rebake the NavMesh. Put it under the map's Level root so the NavMesh sees it.
    /// </summary>
    public class CaveShape : MonoBehaviour
    {
        [Header("Parois")]
        [Min(0f), Tooltip("Relief des parois (m).")] public float wallNoise = 1.1f;
        [Min(0.01f), Tooltip("Fréquence du relief (plus haut = bosses plus petites).")] public float noiseFrequency = 0.14f;
        [Range(0f, 0.5f), Tooltip("Relief du sol, en fraction du relief des parois.")] public float floorNoise = 0.12f;
        public int seed;

        [Header("Maillage")]
        [Range(0.3f, 1.5f), Tooltip("Taille des cellules (m) : plus petit = plus fin et plus lent.")] public float cellSize = 0.5f;
        [Range(0, 10), Tooltip("Passes de lissage du maillage (0 = brut, en marches).")] public int smoothing = 3;
        [Range(0f, 1f), Tooltip("Hauteur gardée au-dessus du terrain, pour couvrir les bords des trous (m).")] public float clipMargin = 0.3f;
        [Tooltip("Vide : matériau de roche par défaut.")] public Material material;

        /// <summary>Holes this cave cut, restored before a new carve or on removal.</summary>
        [Serializable]
        public class CarvedHoles
        {
            public Terrain terrain;
            public List<int> cells = new();
        }

        [HideInInspector] public List<CarvedHoles> carvedHoles = new();
        [HideInInspector] public Mesh carvedMesh;

        public CaveNode[] Nodes => GetComponentsInChildren<CaveNode>();

        /// <summary>Linked node pairs (a node alone gives a pair with itself: a sphere).</summary>
        public List<(CaveNode a, CaveNode b)> Segments()
        {
            var nodes = Nodes;
            var list = new List<(CaveNode, CaveNode)>();
            for (int i = 0; i < nodes.Length; i++)
            {
                var n = nodes[i];
                if (!n.startsNewBranch && i > 0)
                    list.Add((nodes[i - 1], n));
                else if (n.startsNewBranch && n.branchFrom != null && n.branchFrom != n)
                    list.Add((n.branchFrom, n));
                bool linkedBefore = list.Count > 0 && list[^1].Item2 == n;
                bool linkedAfter = i + 1 < nodes.Length && !nodes[i + 1].startsNewBranch;
                if (!linkedBefore && !linkedAfter)
                    list.Add((n, n));
            }
            return list;
        }

        private void OnDrawGizmos()
        {
            Gizmos.color = new Color(1f, 0.75f, 0.3f);
            foreach (var (a, b) in Segments())
                if (a != b)
                    Gizmos.DrawLine(a.transform.position, b.transform.position);
        }
    }
}
