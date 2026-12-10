// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System.Collections.Generic;
using Helio.UI;
using Helio.UI.Listing;
using Lumora.Core.Localization;
using Lumora.Core.Math;

namespace Lumora.Core.Components.UI;

[ComponentCategory("Hidden")]
[UserspaceOnly]
public sealed class QuickNameplatesPage : QuickPage
{
    private const float RowHeight = 52f;
    private const float RowGap = 8f;
    private const float Mark = 20f;

    private sealed class Choice
    {
        public EngineSettings.NameplateVisibilityMode Mode;
        public Slot Slot = null!;
        public RoundedPanel Panel = null!;
        public RoundedPanel Ring = null!;
        public RoundedPanel Dot = null!;
        public bool Hovered;
    }

    private static readonly (EngineSettings.NameplateVisibilityMode Mode, LocaleText Label)[] Options =
    {
        (EngineSettings.NameplateVisibilityMode.ShowAll, "Widget.Nameplates.Everyone".AsLocale("Everyone")),
        (EngineSettings.NameplateVisibilityMode.HideNonFriends, "Widget.Nameplates.Friends".AsLocale("Friends only")),
        (EngineSettings.NameplateVisibilityMode.HideFriends, "Widget.Nameplates.NonFriends".AsLocale("Non-friends only")),
        (EngineSettings.NameplateVisibilityMode.HideAll, "Widget.Nameplates.Hidden".AsLocale("Hidden; chat bubbles stay visible")),
    };

    private readonly List<Choice> _choices = new();
    private QuickSwitchRow? _bubbles;
    private color _hue;

    public override LocaleText Title => QuickLocale.TitleNameplates;

    public IReadOnlyList<Slot> ChoiceSlots
    {
        get
        {
            var slots = new List<Slot>(_choices.Count);
            foreach (var choice in _choices)
                slots.Add(choice.Slot);
            return slots;
        }
    }

    internal QuickSwitchRow? Bubbles => _bubbles;

    protected override void Build(Slot root, Dashboard dash)
    {
        _hue = ActionColour.Of(ActionColour.Nameplates);
        float top = 0f;
        foreach (var (mode, label) in Options)
        {
            var host = Band(root, mode.ToString(), top, RowHeight);
            host.AttachComponent<DrawBatchRoot>();
            var choice = new Choice { Mode = mode, Slot = host };
            choice.Panel = SettingsUI.Panel(host, DashTheme.GlassCard, DashTheme.Outline, DashTheme.RadiusCard);
            var ring = SettingsUI.Child(host, "Ring", new float2(0f, 0.5f), new float2(0f, 0.5f),
                new float2(16f, -Mark * 0.5f), new float2(16f + Mark, Mark * 0.5f));
            choice.Ring = SettingsUI.Panel(ring, color.Transparent, DashTheme.TextDim, Mark * 0.5f);
            choice.Ring.OutlineThickness.Value = 2f;
            var dot = SettingsUI.Child(ring, "Dot", float2.Zero, float2.One, new float2(5f, 5f), new float2(-5f, -5f));
            choice.Dot = SettingsUI.Panel(dot, _hue, color.Transparent, (Mark - 10f) * 0.5f);
            var text = SettingsUI.Label(host, "Label", Semibold(dash), DashTheme.FontBody, DashTheme.Text, TextHorizontalAlignment.Left,
                float2.Zero, float2.One, new float2(16f + Mark + 14f, 0f), new float2(-14f, 0f), shrinkToFit: true);
            LocaleTextRegistry.Bind(text, label);
            text.HitTarget.Value = false;
            var button = host.AttachComponent<RoundedButton>();
            button.CornerRadius.Value = DashTheme.RadiusCard;
            button.Clicked += (_, _) =>
            {
                EngineSettings.Nameplates = choice.Mode;
                Poll();
            };
            button.HoverEntered += _ => { choice.Hovered = true; Paint(choice); };
            button.HoverExited += _ => { choice.Hovered = false; Paint(choice); };
            _choices.Add(choice);
            top += RowHeight + RowGap;
        }
        top += 8f;
        _bubbles = QuickSwitchRow.Build(dash, Band(root, "Bubbles", top, QuickSwitchRow.Height), QuickLocale.ChatBubbles,
            QuickLocale.ChatBubblesHint, () => EngineSettings.ShowChatBubbles, v => EngineSettings.ShowChatBubbles = v);
    }

    private void Paint(Choice choice)
    {
        bool on = EngineSettings.Nameplates == choice.Mode;
        SettingsUI.SetPaint(choice.Panel, on ? _hue.WithAlpha(choice.Hovered ? 0.26f : 0.18f) : choice.Hovered ? DashTheme.GlassCardHover : DashTheme.GlassCard,
            on ? _hue.WithAlpha(0.7f) : DashTheme.Outline, on ? 1.5f : DashTheme.OutlineWidth);
        SettingsUI.SetPaint(choice.Ring, color.Transparent, on ? _hue : DashTheme.TextDim, 2f);
        ListingStyle.SetActive(choice.Dot.Slot, on);
    }

    protected override void Poll()
    {
        foreach (var choice in _choices)
            Paint(choice);
        _bubbles?.Refresh();
    }
}
