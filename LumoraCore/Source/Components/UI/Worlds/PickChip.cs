// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using Helio.UI;
using Helio.UI.Listing;
using Lumora.Core.Math;

namespace Lumora.Core.Components.UI.Worlds;

internal sealed class PickChip
{
    public const float Height = 28f;

    public readonly Slot Slot;
    private readonly RoundedPanel _plate;
    private readonly Text _word;
    private readonly RoundedButton _button;
    private readonly color _hue;
    private bool _hovered;

    public bool Picked { get; private set; }
    public string Word => _word.Content.Value;

    public PickChip(Dashboard dash, Slot parent, string name, string word, in color hue, Action press)
    {
        _hue = hue;
        Slot = SettingsUI.Child(parent, name, new float2(0f, 1f), new float2(0f, 1f), float2.Zero, float2.Zero);
        Slot.AttachComponent<DrawBatchRoot>();
        _plate = SettingsUI.Panel(Slot, DashTheme.Surface, BigPaint.CardRim, DashTheme.RadiusControl);
        _word = SettingsUI.Label(Slot, "Word", dash.FontSemibold.Target ?? dash.Font.Target, 12.5f, DashTheme.TextDim, TextHorizontalAlignment.Center,
            float2.Zero, float2.One, new float2(4f, 0f), new float2(-4f, 0f));
        _word.HitTarget.Value = false;
        _button = Slot.AttachComponent<RoundedButton>();
        _button.CornerRadius.Value = DashTheme.RadiusControl;
        _button.Clicked += (_, _) => press();
        _button.HoverEntered += _ => { _hovered = true; Paint(); };
        _button.HoverExited += _ => { _hovered = false; Paint(); };
        SetWord(word);
        Paint();
    }

    public float Width => WidthOf(_word.Content.Value);

    public static float WidthOf(string word) => MathF.Ceiling(BigAction.Letters(word) * 0.97f + 24f);

    public void SetWord(string word) => ListingStyle.SetText(_word, word);

    public void SetTip(string tip)
    {
        if (_button.Tip.Value != tip)
            _button.Tip.Value = tip;
    }

    public void Pick(bool picked)
    {
        if (Picked == picked)
            return;
        Picked = picked;
        Paint();
    }

    private void Paint()
    {
        if (_plate.IsDestroyed)
            return;
        SettingsUI.SetPaint(_plate, Picked ? BigPaint.On(_hue, _hovered) : _hovered ? DashTheme.SurfaceHover : DashTheme.Surface,
            Picked ? BigPaint.OnRim(_hue) : BigPaint.CardRim);
        ListingStyle.SetTextColor(_word, Picked ? DashTheme.Text : BigPaint.RowWord);
    }

    public static float Flow(System.Collections.Generic.IEnumerable<PickChip> chips, float left, float top, float width, float gap = 6f)
    {
        float x = 0f, y = top;
        foreach (var chip in chips)
        {
            if (!chip.Slot.ActiveSelf.Value)
                continue;
            float wide = MathF.Min(width, chip.Width);
            if (x > 0f && x + wide > width)
            {
                x = 0f;
                y += Height + gap;
            }
            SettingsUI.Place(chip.Slot, left + x, y, wide, Height);
            x += wide + gap;
        }
        return y + Height - top;
    }
}
