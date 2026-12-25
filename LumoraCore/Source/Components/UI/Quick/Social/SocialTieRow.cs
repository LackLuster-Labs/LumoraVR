// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using Helio.UI;
using Helio.UI.Layout;
using Helio.UI.Listing;
using Lumora.Core.Math;

namespace Lumora.Core.Components.UI;

// a group someone is in or a badge they have
internal sealed class SocialTieRow
{
    private const float Height = 44f;
    private const float Sign = 32f;

    public readonly Slot Slot;
    private readonly RoundedPanel _plate;
    private readonly QuickFace _face;
    private readonly Text _name;
    private readonly Text _line;
    private readonly RoundedButton _button;
    private Action? _press;

    public SocialTieRow(Dashboard dash, Slot column, string name)
    {
        Slot = QuickCentre.Box(column, name, 0f, Height);
        Slot.GetComponent<LayoutElement>()!.FlexibleWidth.Value = 1f;
        _plate = SettingsUI.Panel(Slot, DashTheme.Surface, color.Transparent, 10f);
        var row = QuickCentre.Row(Slot, "Row", 10f, MainAxisAlignment.Start, 8f, 10f);
        _face = QuickFace.InRow(dash, row, Sign, dot: false);
        var lines = QuickCentre.Lines(row, "Lines", 3f);
        SocialLay.Wide(lines);
        _name = QuickCentre.Word(lines, "Name", dash.FontSemibold.Target ?? dash.Font.Target, 14f, DashTheme.Text, TextHorizontalAlignment.Left).Shrinks();
        _line = QuickCentre.Word(lines, "Line", dash.Font.Target, DashTheme.FontLabel, DashTheme.TextMuted, TextHorizontalAlignment.Left).Shrinks();
        _button = Slot.AttachComponent<RoundedButton>();
        _button.CornerRadius.Value = 10f;
        _button.Clicked += (_, _) => _press?.Invoke();
        _button.HoverEntered += _ => SettingsUI.SetFill(_plate, DashTheme.SurfaceHover);
        _button.HoverExited += _ => SettingsUI.SetFill(_plate, DashTheme.Surface);
    }

    public void Show(bool shown) => ListingStyle.SetActive(Slot, shown);

    // press null = read only
    public void Bind(string key, string name, string line, string? picture, Action? press, color? ink = null, string? hue = null)
    {
        _press = press;
        _face.Bind(key, name, picture, false, null, hue);
        ListingStyle.SetText(_name, name);
        ListingStyle.SetTextColor(_name, ink ?? DashTheme.Text);
        ListingStyle.SetText(_line, line);
        ListingStyle.SetActive(_line.Slot, line.Length > 0);
        ListingStyle.SetInteractable(_button, press != null);
    }
}
