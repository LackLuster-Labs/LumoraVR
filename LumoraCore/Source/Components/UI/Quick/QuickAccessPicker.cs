// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using Helio.UI;
using Helio.UI.Listing;
using Lumora.Core.Localization;
using Lumora.Core.Math;

namespace Lumora.Core.Components.UI;

internal sealed class QuickAccessPicker
{
    public const float Height = 78f;
    public const float ShortHeight = RowHeight;
    private const float HeadHeight = 18f;
    private const float RowHeight = 32f;
    private const float Gap = 6f;

    private sealed class Choice
    {
        public World.WorldAccessLevel Level;
        public Slot Slot = null!;
        public RoundedPanel Plate = null!;
        public Text Word = null!;
        public bool Hovered;
    }

    public readonly Slot Slot;
    private readonly List<Choice> _choices = new();
    private readonly Text _head;
    private readonly Text _hint;
    private bool _short;
    private readonly Action? _changed;

    public World.WorldAccessLevel Level { get; private set; } = EngineSettings.DefaultJoinLevel;
    public string HintShown => _hint.Content.Value;

    public QuickAccessPicker(Dashboard dash, Slot host, Action? changed)
    {
        Slot = host;
        _changed = changed;
        var semibold = dash.FontSemibold.Target ?? dash.Font.Target;
        _head = SettingsUI.Label(host, "Head", semibold, DashTheme.FontSmall, DashTheme.TextDim, TextHorizontalAlignment.Left,
            new float2(0f, 1f), new float2(1f, 1f), new float2(0f, -HeadHeight), float2.Zero);
        _head.HitTarget.Value = false;
        LocaleTextRegistry.Bind(_head, QuickWorldLocale.WhoComesIn);
        var levels = new List<World.WorldAccessLevel> { World.WorldAccessLevel.Private, World.WorldAccessLevel.Contacts, World.WorldAccessLevel.Anyone };
        if (!levels.Contains(Level))
            levels.Insert(2, Level);
        for (int i = 0; i < levels.Count; i++)
        {
            float top = HeadHeight + 4f;
            var slot = SettingsUI.Child(host, levels[i].ToString(), new float2((float)i / levels.Count, 1f), new float2((float)(i + 1) / levels.Count, 1f),
                new float2(i == 0 ? 0f : Gap * 0.5f, -(top + RowHeight)), new float2(i == levels.Count - 1 ? 0f : -Gap * 0.5f, -top));
            slot.AttachComponent<DrawBatchRoot>();
            var choice = new Choice { Level = levels[i], Slot = slot };
            choice.Plate = SettingsUI.Panel(slot, DashTheme.Surface, BigPaint.CardRim, DashTheme.RadiusControl);
            choice.Word = SettingsUI.Label(slot, "Word", semibold, DashTheme.FontSmall, DashTheme.TextDim, TextHorizontalAlignment.Center,
                float2.Zero, float2.One, new float2(6f, 0f), new float2(-6f, 0f)).Shrinks();
            choice.Word.HitTarget.Value = false;
            var button = slot.AttachComponent<RoundedButton>();
            button.CornerRadius.Value = DashTheme.RadiusControl;
            button.Clicked += (_, _) => Pick(choice.Level);
            button.HoverEntered += _ => { choice.Hovered = true; Paint(choice); };
            button.HoverExited += _ => { choice.Hovered = false; Paint(choice); };
            _choices.Add(choice);
        }
        float under = HeadHeight + 4f + RowHeight + 5f;
        _hint = SettingsUI.Label(host, "Hint", dash.Font.Target, 12.5f, DashTheme.TextMuted, TextHorizontalAlignment.Left,
            new float2(0f, 1f), new float2(1f, 1f), new float2(1f, -(under + 18f)), new float2(0f, -under)).Shrinks();
        _hint.HitTarget.Value = false;
        Refresh();
    }

    public void SetShort(bool on)
    {
        if (_short == on)
            return;
        _short = on;
        ListingStyle.SetActive(_head.Slot, !on);
        ListingStyle.SetActive(_hint.Slot, !on);
        float top = on ? 0f : HeadHeight + 4f;
        foreach (var choice in _choices)
        {
            var rect = SettingsUI.Rect(choice.Slot);
            SettingsUI.SetOffsets(rect, new float2(rect.OffsetMin.Value.x, -(top + RowHeight)), new float2(rect.OffsetMax.Value.x, -top));
        }
    }

    public Slot? SlotOf(World.WorldAccessLevel level) => _choices.Find(c => c.Level == level)?.Slot;

    public void Pick(World.WorldAccessLevel level)
    {
        if (Level == level)
            return;
        Level = level;
        Refresh();
        _changed?.Invoke();
    }

    public void Refresh()
    {
        foreach (var choice in _choices)
        {
            ListingStyle.SetText(choice.Word, QuickWorldWords.Access(choice.Level));
            Paint(choice);
        }
        ListingStyle.SetText(_hint, QuickWorldWords.AccessHint(Level));
    }

    private void Paint(Choice choice)
    {
        bool on = choice.Level == Level;
        var hue = ActionColour.Of(ActionColour.Worlds);
        SettingsUI.SetPaint(choice.Plate, on ? BigPaint.On(hue, choice.Hovered) : choice.Hovered ? DashTheme.SurfaceHover : DashTheme.Surface,
            on ? BigPaint.OnRim(hue) : BigPaint.CardRim);
        ListingStyle.SetTextColor(choice.Word, on ? DashTheme.Text : DashTheme.TextDim);
    }
}
