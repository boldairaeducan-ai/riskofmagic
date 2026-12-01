using System;
using RiskOfMagic.Characters;
using RiskOfMagic.Items;
using RiskOfMagic.Meta;
using RiskOfMagic.Run;
using RiskOfMagic.Skills;
using UnityEngine;
using UnityEngine.UIElements;

namespace RiskOfMagic.UI
{
    /// <summary>
    /// Main menu Sanctuary (Sanctuary.uxml): spends soul shards on runes (run handicaps for more gold, enabled in the
    /// lobby by the host) and on challenge-locked content. The Arcanist is not sold here (arcane altar only).
    /// Rows are built in code with USS classes (sanctuary-row, __text, __buy, --owned).
    /// </summary>
    public sealed class SanctuaryScreen
    {
        private enum Tab { Runes, Unlocks }

        private const string ActiveTabClass = "tab--active";
        private const string OwnedClass = "sanctuary-row--owned";

        private readonly VisualElement root;
        private readonly Button[] tabButtons;
        private readonly Label balanceLabel;
        private readonly Label hintLabel;
        private readonly VisualElement list;
        private readonly ScrollView scroll;
        private Action onClosed;
        private Tab tab;

        public bool IsOpen => MenuUi.IsShown(root);

        public SanctuaryScreen(VisualElement root)
        {
            this.root = root;
            tabButtons = new[]
            {
                MenuUi.Require<Button>(root, "runesTab"),
                MenuUi.Require<Button>(root, "unlocksTab")
            };
            for (int i = 0; i < tabButtons.Length; i++)
            {
                var target = (Tab)i;
                if (tabButtons[i] != null)
                    tabButtons[i].clicked += () => Show(target);
            }
            balanceLabel = MenuUi.Require<Label>(root, "balanceLabel");
            hintLabel = MenuUi.Require<Label>(root, "hintLabel");
            list = MenuUi.Require<VisualElement>(root, "list");
            scroll = MenuUi.Require<ScrollView>(root, "scroll");
            var back = MenuUi.Require<Button>(root, "backButton");
            if (back != null)
                back.clicked += Close;
            MenuSounds.Register(root);
        }

        public void Open(Action closed)
        {
            onClosed = closed;
            MenuUi.Show(root);
            Show(tab);
        }

        public void Close()
        {
            if (!IsOpen)
                return;
            MenuUi.Hide(root);
            var closed = onClosed;
            onClosed = null;
            closed?.Invoke();
        }

        private void Show(Tab next, bool keepScroll = false)
        {
            tab = next;
            for (int i = 0; i < tabButtons.Length; i++)
                tabButtons[i]?.EnableInClassList(ActiveTabClass, i == (int)tab);
            MenuUi.SetText(balanceLabel, $"Éclats d'âme : <b>{MetaProgression.Shards}</b>");
            list?.Clear();
            if (tab == Tab.Runes)
                BuildRunes();
            else
                BuildUnlocks();
            if (!keepScroll && scroll != null)
                scroll.scrollOffset = Vector2.zero;
            if (!keepScroll)
                MenuUi.Focus(tabButtons[(int)tab]);
        }

        private void Refresh() => Show(tab, keepScroll: true);

        // ---------------------------------------------------------------- Runes

        private void BuildRunes()
        {
            MenuUi.SetText(hintLabel,
                "Une rune achetée reste acquise. L'hôte choisit au salon celles qui s'appliquent à la partie : chacune ajoute un malus " +
                "et augmente l'or gagné sur les ennemis. Les neuf ensemble : partie hardcore.");
            for (int i = 0; i < Runes.Count; i++)
            {
                var rune = (RuneType)i;
                var info = Runes.Get(rune);
                bool owned = MetaProgression.OwnsRune(rune);
                AddRow($"<b>{info.name}</b>   <color=#E8C060>or +{info.goldBonus * 100f:0} %</color>\n<size=85%><alpha=#C0>{info.malus}",
                    owned, info.price, () => MetaProgression.TryBuyRune(rune));
            }
        }

        // ---------------------------------------------------------------- Unlocks

        private void BuildUnlocks()
        {
            MenuUi.SetText(hintLabel,
                "Débloquez sans attendre le contenu réservé aux défis (objet 15, compétence 20, classe 40). " +
                "L'Arcaniste ne se vend pas ici : cherchez l'autel arcanique en partie.");
            int shown = 0;
            foreach (var challenge in MetaProgression.Challenges)
            {
                int price = MetaProgression.UnlockPrice(challenge);
                if (price <= 0)
                    continue;
                bool owned = MetaProgression.IsCompleted(challenge);
                string kind = challenge.reward switch
                {
                    CharacterDefinition => "Classe",
                    ItemDefinition => "Objet",
                    SkillDefinition => "Compétence",
                    _ => string.Empty
                };
                string name = challenge.reward switch
                {
                    CharacterDefinition c => c.displayName,
                    ItemDefinition item => $"<color=#{ColorUtility.ToHtmlStringRGB(ItemDefinition.GetRarityColor(item.rarity))}>{item.displayName}</color>",
                    SkillDefinition s => challenge.character != null ? $"{s.displayName} ({challenge.character.displayName})" : s.displayName,
                    _ => "?"
                };
                string progress = owned ? string.Empty : $"   ·   {MetaProgression.Progress(challenge):N0} / {challenge.target:N0}";
                AddRow($"<alpha=#A0>{kind}<alpha=#FF>  <b>{name}</b>\n<size=85%><alpha=#C0>Défi « {challenge.displayName} » : {challenge.description}{progress}",
                    owned, price, () => MetaProgression.TryBuyUnlock(challenge));
                shown++;
            }
            if (shown == 0 && list != null)
                list.Add(new Label("Rien à débloquer.") { name = "empty" });
        }

        // ---------------------------------------------------------------- Rows

        private void AddRow(string text, bool owned, int price, Func<bool> buy)
        {
            if (list == null)
                return;
            var row = new VisualElement();
            row.AddToClassList("sanctuary-row");
            row.EnableInClassList(OwnedClass, owned);
            var label = new Label(text) { enableRichText = true };
            label.AddToClassList("sanctuary-row__text");
            row.Add(label);

            var button = new Button { text = owned ? "Acquis" : $"Acheter · {price}" };
            button.AddToClassList("sanctuary-row__buy");
            button.SetEnabled(!owned && MetaProgression.Shards >= price);
            button.clicked += () =>
            {
                if (buy())
                    Refresh();
            };
            row.Add(button);
            list.Add(row);
            MenuSounds.Register(row);
        }
    }
}
