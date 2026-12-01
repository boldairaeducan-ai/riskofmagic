using System;
using System.Collections.Generic;
using RiskOfMagic.Core;
using RiskOfMagic.Interaction;
using RiskOfMagic.Items;
using RiskOfMagic.Player;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem;
using UnityEngine.UI;

namespace RiskOfMagic.UI
{
    /// <summary>
    /// Compact "pick one" menu (icons only), opened by a choice pickup (2 items) or a ChoiceChest (whole rarity).
    /// The game keeps running; the cursor is freed. Mouse: click an icon. Gamepad: d-pad / stick to move, A to take.
    /// Keys 1-9 pick directly. Esc / B (or walking away) closes it: the offer stays on the ground / in the chest.
    /// The focused icon's name and description are shown under the row.
    /// </summary>
    public class ChoiceMenu : MonoBehaviour
    {
        [SerializeField] private CanvasGroup group;
        [SerializeField, Tooltip("Icon button template (frame Image + child \"Icon\" Image).")] private Button iconTemplate;
        [SerializeField] private GridLayoutGroup grid;
        [SerializeField] private TMP_Text nameLabel;
        [SerializeField] private TMP_Text descriptionLabel;
        [SerializeField, Min(1)] private int maxColumns = 8;
        [SerializeField, Tooltip("Closes when the player is farther than this from the pickup / chest.")] private float maxDistance = 8f;

        private readonly List<Button> buttons = new();
        private readonly List<ItemDefinition> shown = new();
        private Action<int> choose;
        private Transform source;
        private bool open;
        private bool relockNextFrame;

        private void Awake()
        {
            if (iconTemplate != null)
                iconTemplate.gameObject.SetActive(false);
            SetVisible(false);
        }

        private void OnEnable()
        {
            ChoiceChest.LocalChoiceOffered += OnChestOffer;
            ItemPickup.LocalChoiceOffered += OnPickupOffer;
        }

        private void OnDisable()
        {
            ChoiceChest.LocalChoiceOffered -= OnChestOffer;
            ItemPickup.LocalChoiceOffered -= OnPickupOffer;
        }

        private void OnChestOffer(ChoiceChest chest, int[] items) => Open(chest != null ? chest.transform : null, items, chest.Choose);
        private void OnPickupOffer(ItemPickup pickup, int[] items) => Open(pickup != null ? pickup.transform : null, items, pickup.Choose);

        private void Open(Transform offerSource, int[] itemIndices, Action<int> onChoose)
        {
            if (iconTemplate == null || itemIndices == null || itemIndices.Length == 0)
                return;
            source = offerSource;
            choose = onChoose;
            shown.Clear();
            var catalog = GameCatalog.Instance;
            foreach (int index in itemIndices)
                shown.Add(catalog != null ? catalog.GetItem(index) : null);

            while (buttons.Count < shown.Count)
                buttons.Add(Instantiate(iconTemplate, iconTemplate.transform.parent));
            for (int i = 0; i < buttons.Count; i++)
            {
                var button = buttons[i];
                var item = i < shown.Count ? shown[i] : null;
                button.gameObject.SetActive(item != null);
                if (item == null)
                    continue;
                var color = ItemDefinition.GetRarityColor(item.rarity);
                if (button.targetGraphic is Image frame)
                    frame.color = color;
                var icon = button.transform.Find("Icon");
                if (icon != null && icon.TryGetComponent(out Image image))
                {
                    image.sprite = ArtLibrary.ItemIcon(item, null);
                    image.color = image.sprite != null ? Color.white : new Color(color.r, color.g, color.b, 0.6f);
                }
                var colors = button.colors;
                colors.highlightedColor = colors.selectedColor = Color.Lerp(color, Color.white, 0.55f);
                button.colors = colors;

                int choice = i;
                button.onClick.RemoveAllListeners();
                button.onClick.AddListener(() => Choose(choice));
                if (!button.TryGetComponent(out ChoiceIconFocus focus))
                    focus = button.gameObject.AddComponent<ChoiceIconFocus>();
                focus.Focused = () => ShowDetails(choice);
            }
            if (grid != null)
                grid.constraintCount = Mathf.Clamp(shown.Count, 1, maxColumns); // two items: a row of two, not eight

            open = true;
            SetVisible(true);
            if (PlayerAvatar.Local != null)
                PlayerAvatar.Local.Look.SetCursorLocked(false);
            var first = buttons.Count > 0 ? buttons[0].gameObject : null;
            if (EventSystem.current != null && first != null)
                EventSystem.current.SetSelectedGameObject(first); // gamepad: ready to navigate / press A
            ShowDetails(0);
        }

        private void ShowDetails(int index)
        {
            var item = index >= 0 && index < shown.Count ? shown[index] : null;
            if (nameLabel != null)
            {
                nameLabel.text = item != null ? item.displayName : string.Empty;
                nameLabel.color = item != null ? ItemDefinition.GetRarityColor(item.rarity) : Color.white;
            }
            if (descriptionLabel != null)
                descriptionLabel.text = item != null ? item.description : string.Empty;
        }

        private void Choose(int choice)
        {
            if (!open)
                return;
            choose?.Invoke(choice);
            Close();
        }

        /// <param name="deferLock">Esc: relock the cursor next frame, or the pause menu would see a locked cursor + Esc.</param>
        private void Close(bool deferLock = false)
        {
            open = false;
            choose = null;
            source = null;
            SetVisible(false);
            if (EventSystem.current != null)
                EventSystem.current.SetSelectedGameObject(null);
            if (deferLock)
                relockNextFrame = true;
            else if (PlayerAvatar.Local != null && PlayerAvatar.Local.IsAlive && !PauseMenu.IsOpen)
                PlayerAvatar.Local.Look.SetCursorLocked(true);
        }

        private void Update()
        {
            if (relockNextFrame && !open)
            {
                relockNextFrame = false;
                if (PlayerAvatar.Local != null && PlayerAvatar.Local.IsAlive && !PauseMenu.IsOpen)
                    PlayerAvatar.Local.Look.SetCursorLocked(true);
            }
            if (!open)
                return;
            var local = PlayerAvatar.Local;
            // Source gone (taken, new stage), player dead or walked away: the offer stays, the menu closes.
            if (source == null || local == null || !local.IsAlive
                || (local.transform.position - source.position).sqrMagnitude > maxDistance * maxDistance)
            {
                Close();
                return;
            }
            var keyboard = Keyboard.current;
            var gamepad = Gamepad.current;
            if ((keyboard != null && keyboard.escapeKey.wasPressedThisFrame) || (gamepad != null && gamepad.buttonEast.wasPressedThisFrame))
            {
                Close(deferLock: true);
                return;
            }
            if (keyboard == null)
                return;
            for (int i = 0; i < Mathf.Min(9, shown.Count); i++)
                if (keyboard[Key.Digit1 + i].wasPressedThisFrame || keyboard[Key.Numpad1 + i].wasPressedThisFrame)
                {
                    Choose(i);
                    return;
                }
        }

        private void SetVisible(bool visible)
        {
            if (group == null)
                return;
            group.alpha = visible ? 1f : 0f;
            group.interactable = visible;
            group.blocksRaycasts = visible;
        }
    }

    /// <summary>Hover (mouse) or selection (gamepad) of a choice icon: shows that item's details.</summary>
    public sealed class ChoiceIconFocus : MonoBehaviour, IPointerEnterHandler, ISelectHandler
    {
        public Action Focused { get; set; }

        public void OnPointerEnter(PointerEventData eventData)
        {
            Focused?.Invoke();
            if (EventSystem.current != null)
                EventSystem.current.SetSelectedGameObject(gameObject); // mouse and gamepad share the highlight
        }

        public void OnSelect(BaseEventData eventData) => Focused?.Invoke();
    }
}
