using RiskOfMagic.Run;
using TMPro;
using UnityEngine;

namespace RiskOfMagic.UI
{
    /// <summary>Current stage objective (teleporter) with its charge bar.</summary>
    public class ObjectiveWidget : HudWidget
    {
        [SerializeField] private TMP_Text label;
        [SerializeField] private CanvasGroup chargeGroup;
        [SerializeField] private RectTransform chargeFill;

        private float nextRefresh;

        protected override void Tick()
        {
            var charging = Teleporter.Instance;
            if (charging != null && (charging.State == TeleporterState.Charging || charging.State == TeleporterState.Charged))
                SetFill(chargeFill, charging.Charge01); // smooth bar every frame
            // The objective text (teleporter %, map events) only needs a few refreshes per second.
            if (Time.unscaledTime < nextRefresh)
                return;
            nextRefresh = Time.unscaledTime + 0.2f;
            var teleporter = Teleporter.Instance;
            string text = string.Empty;
            bool showCharge = false;

            if (teleporter != null)
            {
                switch (teleporter.State)
                {
                    case TeleporterState.Idle:
                        text = "Trouvez et activez le téléporteur";
                        break;
                    case TeleporterState.Charging:
                        showCharge = true;
                        text = $"Chargement du téléporteur : {Mathf.FloorToInt(teleporter.Charge01 * 100f)}%";
                        if (!teleporter.IsInside(Player.transform.position))
                            text += "\n<size=80%>Restez dans la zone pour charger</size>";
                        break;
                    case TeleporterState.Charged:
                        showCharge = true;
                        text = "Vainquez le boss";
                        break;
                    case TeleporterState.Ready:
                        text = "Téléporteur prêt : rejoignez-le pour partir";
                        break;
                }
            }

            foreach (var mapEvent in RiskOfMagic.Run.MapEvents.MapEvent.Active)
            {
                string line = mapEvent != null ? mapEvent.GetObjective(Player) : string.Empty;
                if (!string.IsNullOrEmpty(line))
                    text = string.IsNullOrEmpty(text) ? line : $"{text}\n<size=85%>{line}</size>";
            }

            if (label != null && label.text != text)
                label.text = text;
            if (chargeGroup != null)
                chargeGroup.alpha = showCharge ? 1f : 0f;
            if (showCharge)
                SetFill(chargeFill, teleporter.Charge01);
        }
    }
}
