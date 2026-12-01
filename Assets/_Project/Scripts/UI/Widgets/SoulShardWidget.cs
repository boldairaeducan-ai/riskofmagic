using RiskOfMagic.Meta;
using TMPro;
using UnityEngine;

namespace RiskOfMagic.UI
{
    /// <summary>Soul shard balance of the local profile, next to the gold, with a "+N" pop on each gain.</summary>
    public class SoulShardWidget : HudWidget
    {
        [SerializeField] private TMP_Text label;
        [SerializeField, Tooltip("\"+N\" shown briefly on each gain.")] private TMP_Text gainLabel;
        [SerializeField, Min(0.1f)] private float gainDuration = 1.6f;

        private float gainTimer;
        private int pendingGain;

        protected override void OnBind()
        {
            MetaProgression.ShardsChanged += OnShardsChanged;
            SetBalance(MetaProgression.Shards);
            if (gainLabel != null)
                gainLabel.alpha = 0f;
        }

        protected override void OnUnbind() => MetaProgression.ShardsChanged -= OnShardsChanged;

        private void OnShardsChanged(int balance, int delta, ShardSource source)
        {
            SetBalance(balance);
            if (delta <= 0 || gainLabel == null)
                return;
            pendingGain = gainTimer > 0f ? pendingGain + delta : delta;
            gainTimer = gainDuration;
            gainLabel.text = $"+{pendingGain}";
            if (label != null)
                label.transform.localScale = Vector3.one * 1.35f;
        }

        private void SetBalance(int balance)
        {
            if (label != null)
                label.text = balance.ToString();
        }

        protected override void Tick()
        {
            if (label != null)
                label.transform.localScale = Vector3.MoveTowards(label.transform.localScale, Vector3.one, 2f * Time.deltaTime);
            if (gainLabel == null || gainTimer <= 0f)
                return;
            gainTimer -= Time.deltaTime;
            gainLabel.alpha = Mathf.Clamp01(gainTimer / (gainDuration * 0.4f));
        }
    }
}
