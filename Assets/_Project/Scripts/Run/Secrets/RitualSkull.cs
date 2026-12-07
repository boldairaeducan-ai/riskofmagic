using System.Collections;
using RiskOfMagic.Combat;
using RiskOfMagic.Vfx;
using Unity.Netcode;
using UnityEngine;

namespace RiskOfMagic.Run.Secrets
{
    /// <summary>Cursed skull of a SkullRitual: a shootable target (enemy team, no AI). Its destruction counts for the ritual.</summary>
    [RequireComponent(typeof(Health))]
    public class RitualSkull : NetworkBehaviour
    {
        [SerializeField] private GameObject visual;
        [SerializeField] private GameObject breakVfx;
        [SerializeField] private float bobHeight = 0.12f;

        private Health health;
        private Vector3 visualBase;

        private void Awake()
        {
            health = GetComponent<Health>();
            if (visual != null)
                visualBase = visual.transform.localPosition;
        }

        public override void OnNetworkSpawn() => health.Died += OnDied;

        public override void OnNetworkDespawn() => health.Died -= OnDied;

        private void OnDied(DamageInfo info)
        {
            foreach (var c in GetComponentsInChildren<Collider>())
                c.enabled = false;
            if (visual != null)
                visual.SetActive(false);
            VfxUtility.Spawn(breakVfx, transform.position, Quaternion.identity);
            if (!IsServer)
                return;
            if (SkullRitualEvent.Instance != null)
                SkullRitualEvent.Instance.AddSkull();
            StartCoroutine(DespawnLater());
        }

        private IEnumerator DespawnLater()
        {
            yield return new WaitForSeconds(1f);
            if (IsSpawned)
                NetworkObject.Despawn();
        }

        private void Update()
        {
            if (visual != null && visual.activeSelf)
                visual.transform.localPosition = visualBase + Vector3.up * (Mathf.Sin(Time.time * 1.6f) * bobHeight);
        }
    }
}
