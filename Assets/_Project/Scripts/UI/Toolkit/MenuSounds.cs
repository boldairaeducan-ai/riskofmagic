using System.Collections.Generic;
using RiskOfMagic.Audio;
using UnityEngine.UIElements;

namespace RiskOfMagic.UI
{
    /// <summary>
    /// Hover / click sounds of UI Toolkit buttons (AudioConfig.uiHover / uiClick, uiBack for back / cancel / leave
    /// buttons) and slider steps (uiSlider), the counterpart of UiSoundTrigger for uGUI. Add the USS class "silent" to a
    /// control to mute it. Hovering a button also gives it the focus, so mouse, keyboard and gamepad share a single
    /// highlight (unless a text field is being typed in).
    /// </summary>
    public static class MenuSounds
    {
        private const string WiredClass = "ui-sound";
        private const string SilentClass = "silent";
        private const string BackClass = "back-sound";

        private static readonly HashSet<string> BackNames = new()
        {
            "backButton", "leaveButton", "confirmNoButton", "runeConfirmCancel", "quitButton", "abandonButton"
        };

        public static void Register(VisualElement root)
        {
            root?.Query<Button>().ForEach(Wire);
            root?.Query<Slider>().ForEach(WireSlider);
        }

        public static void Wire(Button button)
        {
            if (button == null || button.ClassListContains(WiredClass))
                return;
            button.AddToClassList(WiredClass);
            bool hovered = false;
            button.RegisterCallback<PointerEnterEvent>(_ =>
            {
                hovered = true;
                Play(button, Slot(c => c.uiHover));
                FocusOnHover(button);
            });
            button.RegisterCallback<PointerLeaveEvent>(_ => hovered = false);
            button.RegisterCallback<FocusInEvent>(_ =>
            {
                if (!hovered)
                    Play(button, Slot(c => c.uiHover)); // keyboard / gamepad navigation
            });
            button.clicked += () =>
            {
                var config = AudioService.Config;
                if (config == null)
                    return;
                bool back = BackNames.Contains(button.name) || button.ClassListContains(BackClass);
                Play(button, back ? AudioService.Pick(config.uiBack, config.uiClick) : config.uiClick);
            };
        }

        private static void WireSlider(Slider slider)
        {
            if (slider == null || slider.ClassListContains(WiredClass))
                return;
            slider.AddToClassList(WiredClass);
            // SetValueWithoutNotify (refresh) does not trigger it: only player changes tick.
            slider.RegisterValueChangedCallback(evt =>
            {
                if (evt.newValue != evt.previousValue)
                    Play(slider, Slot(c => c.uiSlider));
            });
        }

        /// <summary>A menu screen opens (MenuUi.Show).</summary>
        public static void PlayOpen()
        {
            var config = AudioService.Config;
            if (config != null)
                AudioService.Play2D(config.uiOpen);
        }

        private static SoundEvent Slot(System.Func<AudioConfig, SoundEvent> get)
        {
            var config = AudioService.Config;
            return config != null ? get(config) : null;
        }

        private static void FocusOnHover(Button button)
        {
            if (!button.enabledInHierarchy || !button.canGrabFocus)
                return;
            var focused = button.focusController?.focusedElement as VisualElement;
            if (focused is TextField || focused?.GetFirstAncestorOfType<TextField>() != null)
                return; // don't steal focus from a field being typed in
            button.Focus();
        }

        private static void Play(VisualElement element, SoundEvent sound)
        {
            if (sound == null || !element.enabledInHierarchy || element.ClassListContains(SilentClass))
                return;
            AudioService.Play2D(sound);
        }
    }
}
