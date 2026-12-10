using UnityEngine;

namespace RiskOfMagic.Run.Sanctum
{
    /// <summary>Level design: candidate location of the chaos altar holding up the SanctumBarrier of the same index (one picked per stage).</summary>
    public class SanctumAltarSite : MonoBehaviour
    {
        [Min(0)] public int barrier;

        private void OnDrawGizmos()
        {
            Gizmos.color = new Color(1f, 0.2f, 0.1f);
            Gizmos.DrawWireCube(transform.position + Vector3.up * 1.5f, new Vector3(2f, 3f, 2f));
        }
    }
}
