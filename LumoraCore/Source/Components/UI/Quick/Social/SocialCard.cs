// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using Helio.UI;
using Helio.UI.Layout;
using Helio.UI.Listing;
using Lumora.Core.Math;

namespace Lumora.Core.Components.UI;

// pooled and bound again, so a press reads whichever person it shows by then - xlinka
internal sealed class SocialCard
{
    internal readonly record struct Cut(float Height, float Face, float NameSize, float LineSize, float Pad, float Gap, int Chips, bool Plated);

    // a friend in a list, a friend inside a world's card, a row of the small menu
    public static readonly Cut Wide = new(76f, 52f, DashTheme.FontBody, 12.5f, 12f, 12f, 3, true);
    public static readonly Cut Mini = new(60f, 44f, 14f, DashTheme.FontLabel, 10f, 10f, 0, false);
    public static readonly Cut Small = new(60f, 44f, 14f, DashTheme.FontLabel, 10f, 10f, 2, true);

    public readonly Slot Slot;
    private readonly RoundedPanel _plate;
    private readonly bool _plated;
    private readonly QuickFace _face;
    private readonly Text _name;
    private readonly Text _line;
    private readonly SocialChip[] _chips;
    private readonly RoundedButton _button;
    private bool _hovered;

    public SocialEntry? Entry { get; private set; }
    public QuickFace Face => _face;
    public string NameShown => _name.Content.Value;
    public string LineShown => _line.Content.Value;
    public System.Collections.Generic.IReadOnlyList<SocialChip> Chips => _chips;

    public SocialCard(Dashboard dash, Slot host, in Cut cut, Action<SocialEntry, SocialAct> press)
    {
        Slot = host;
        _plated = cut.Plated;
        _plate = SettingsUI.Panel(host, Fill(false), _plated ? BigPaint.CardRim : color.Transparent, _plated ? DashTheme.RadiusCard : 10f);
        var row = QuickCentre.Row(host, "Row", cut.Gap, MainAxisAlignment.Start, cut.Pad, cut.Pad);
        _face = QuickFace.InRow(dash, row, cut.Face, behind: Fill(false));
        var lines = QuickCentre.Lines(row, "Lines", 3f);
        SocialLay.Wide(lines);
        var semibold = dash.FontSemibold.Target ?? dash.Font.Target;
        _name = QuickCentre.Word(lines, "Name", dash.FontBold.Target ?? semibold, cut.NameSize, DashTheme.Text, TextHorizontalAlignment.Left).Shrinks();
        _line = QuickCentre.Word(lines, "Line", dash.Font.Target, cut.LineSize, DashTheme.TextDim, TextHorizontalAlignment.Left).Shrinks();
        _button = host.AttachComponent<RoundedButton>();
        _button.CornerRadius.Value = _plated ? DashTheme.RadiusCard : 10f;
        _button.Clicked += (_, _) => { if (Entry != null) press(Entry, SocialAct.Open); };
        _button.HoverEntered += _ => { _hovered = true; Paint(); };
        _button.HoverExited += _ => { _hovered = false; Paint(); };
        _chips = new SocialChip[cut.Chips];
        if (cut.Chips == 0)
            return;
        var chips = QuickCentre.Strip(row, "Chips", 8f, MainAxisAlignment.End);
        for (int i = 0; i < _chips.Length; i++)
            _chips[i] = new SocialChip(dash, chips, "Chip" + i, act => { if (Entry != null) press(Entry, act); });
    }

    private color Fill(bool hovered)
        => _plated ? hovered ? BigPaint.CardHover : BigPaint.Card : hovered ? DashTheme.SurfaceHover : DashTheme.Surface;

    public void Bind(SocialEntry entry)
    {
        Entry = entry;
        _face.Bind(entry.AccountId ?? entry.Name, entry.Name, entry.Hash, entry.Moving, entry.Mode);
        ListingStyle.SetText(_name, entry.Name);
        ListingStyle.SetTextColor(_name, entry.NameInk);
        ListingStyle.SetText(_line, entry.Line);
        ListingStyle.SetTextColor(_line, entry.LineLoud ? DashTheme.Warning : DashTheme.TextDim);
        ListingStyle.SetActive(_line.Slot, entry.Line.Length > 0);
        ListingStyle.SetInteractable(_button, !string.IsNullOrEmpty(entry.AccountId));
        for (int i = 0; i < _chips.Length; i++)
        {
            bool on = i < entry.Deeds.Count;
            _chips[i].Show(on);
            if (on)
                _chips[i].Set(entry.Deeds[i]);
        }
    }

    public void Show(bool shown)
    {
        ListingStyle.SetActive(Slot, shown);
        if (shown)
            return;
        Entry = null;
        _hovered = false;
    }

    private void Paint()
    {
        if (!_plate.IsDestroyed)
            SettingsUI.SetPaint(_plate, Fill(_hovered), _plated ? BigPaint.CardRim : color.Transparent);
    }
}
