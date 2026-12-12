// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using Helio.UI;
using Helio.UI.Listing;
using Lumora.Core.Math;

namespace Lumora.Core.Components.UI;

// rows are kept and rebound, a chip press reads whoever the row shows now
internal sealed class QuickPersonRow
{
    public const float Height = 52f;
    private const float ChipHeight = 30f;
    private const float ChipGap = 8f;

    public readonly Slot Slot;
    private readonly RoundedPanel _panel;
    private readonly RoundedPanel _dot;
    private readonly Text _name;
    private readonly Text _detail;
    private readonly RectTransform _linesRect;
    private readonly List<SettingsChip> _chips = new();
    private readonly List<float> _widths = new();
    private readonly List<bool> _shown = new();
    private readonly ProfileLink _link;

    public object? Tag { get; set; }

    // a hidden chip keeps its room so the chips left of it stay in the same column on every row
    public bool KeepPlaces
    {
        get => _keepPlaces;
        set
        {
            if (_keepPlaces == value)
                return;
            _keepPlaces = value;
            LayChips();
        }
    }

    private bool _keepPlaces;
    public string NameShown => _name.Content.Value;
    public string DetailShown => _detail.Content.Value;
    public IReadOnlyList<SettingsChip> Chips => _chips;

    private QuickPersonRow(Slot slot, RoundedPanel panel, RoundedPanel dot, Text name, Text detail)
    {
        Slot = slot;
        _panel = panel;
        _dot = dot;
        _name = name;
        _detail = detail;
        _linesRect = SettingsUI.Rect(name.Slot.Parent);
        _link = ProfileLink.On(name);
    }

    public static QuickPersonRow Build(Dashboard dash, Slot host, Action<QuickPersonRow, int> press, params float[] chipWidths)
    {
        host.AttachComponent<DrawBatchRoot>();
        var panel = SettingsUI.Panel(host, DashTheme.GlassCard, DashTheme.Outline, DashTheme.RadiusCard);
        var dotSlot = SettingsUI.Child(host, "Dot", new float2(0f, 0.5f), new float2(0f, 0.5f), new float2(16f, -5f), new float2(26f, 5f));
        var dot = SettingsUI.Panel(dotSlot, DashTheme.TextMuted, color.Transparent, 5f);
        var semibold = dash.FontSemibold.Target ?? dash.Font.Target;
        // name over detail centred together on the dot's line, with no detail the name sits on it alone
        var lines = QuickCentre.Column(host, "Lines", 4f, 38f, 12f);
        var name = QuickCentre.Shrink(QuickCentre.Word(lines, "Name", semibold, DashTheme.FontBody, DashTheme.Text, TextHorizontalAlignment.Left));
        // the name is the profile link's press
        name.HitTarget.Value = true;
        var detail = QuickCentre.Shrink(QuickCentre.Word(lines, "Detail", dash.Font.Target, DashTheme.FontLabel, DashTheme.TextDim,
            TextHorizontalAlignment.Left));
        var row = new QuickPersonRow(host, panel, dot, name, detail);
        for (int i = 0; i < chipWidths.Length; i++)
        {
            var chipHost = SettingsUI.Child(host, "Chip" + i, new float2(1f, 0.5f), new float2(1f, 0.5f), float2.Zero, float2.Zero);
            var chip = SettingsChip.Build(chipHost, semibold, DashTheme.FontSmall, DashTheme.RadiusControl);
            QuickCentre.Ink(chip.Text);
            int index = i;
            chip.Button.Clicked += (_, _) => press(row, index);
            row._chips.Add(chip);
            row._widths.Add(chipWidths[i]);
            row._shown.Add(true);
        }
        row.LayChips();
        return row;
    }

    // the name opens the profile when there is an account behind it, the link paints the name
    public void Bind(string name, in color nameTint, string detail, in color dot, string? account)
    {
        ListingStyle.SetText(_name, name);
        _link.Bind(account, nameTint, !string.IsNullOrEmpty(account));
        ListingStyle.SetText(_detail, detail);
        ListingStyle.SetActive(_detail.Slot, detail.Length > 0);
        SettingsUI.SetFill(_dot, dot);
    }

    public void SetChip(int index, string label, in color hue, bool shown, bool enabled, string tip = "")
    {
        if (index < 0 || index >= _chips.Count)
            return;
        var chip = _chips[index];
        ListingStyle.SetActive(chip.Slot, shown);
        if (_shown[index] != shown)
        {
            _shown[index] = shown;
            LayChips();
        }
        if (!shown)
            return;
        ListingStyle.SetText(chip.Text, label);
        chip.SetPaint(hue.WithAlpha(0.2f), hue.WithAlpha(0.32f), hue.WithAlpha(0.6f), enabled ? DashTheme.GlyphInk(hue) : DashTheme.TextMuted, 1.25f);
        chip.SetInteractable(enabled);
        if (chip.Button.Tip.Value != tip)
            chip.Button.Tip.Value = tip;
    }

    public bool ChipShown(int index) => index >= 0 && index < _shown.Count && _shown[index] && _chips[index].Slot.ActiveSelf.Value;

    private void LayChips()
    {
        float right = 12f;
        for (int i = _chips.Count - 1; i >= 0; i--)
        {
            if (!_shown[i])
            {
                if (_keepPlaces)
                    right += _widths[i] + ChipGap;
                continue;
            }
            SettingsUI.SetOffsets(SettingsUI.Rect(_chips[i].Slot), new float2(-(right + _widths[i]), -ChipHeight * 0.5f),
                new float2(-right, ChipHeight * 0.5f));
            right += _widths[i] + ChipGap;
        }
        SettingsUI.SetOffsets(_linesRect, new float2(38f, 0f), new float2(-(right + 4f), 0f));
    }
}
