// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using Helio.UI;
using Helio.UI.Layout;
using Helio.UI.Listing;
using Lumora.Core.Assets;
using Lumora.Core.Localization;
using Lumora.Core.Math;
using Lumora.Core.Networking.Session;

namespace Lumora.Core.Components.UI;

internal sealed class SessionHeaderChip
{
    private readonly Slot _slot;
    private readonly RoundedPanel _panel;
    private readonly Text _text;

    private SessionHeaderChip(Slot slot, RoundedPanel panel, Text text)
    {
        _slot = slot;
        _panel = panel;
        _text = text;
    }

    public static SessionHeaderChip Build(Slot parent, string name, IAssetProvider<FontSet>? font, float left, float width)
    {
        var slot = SettingsUI.Child(parent, name, float2.Zero, new float2(0f, 1f), new float2(left, 0f),
            new float2(left + width, 0f));
        var panel = SettingsUI.Panel(slot, DashTheme.Field, color.Transparent, DashTheme.RadiusChip);
        var text = SettingsUI.FillLabel(slot, "Text", font, DashTheme.FontLabel, DashTheme.TextDim,
            TextHorizontalAlignment.Center, shrinkToFit: true);
        return new SessionHeaderChip(slot, panel, text);
    }

    public void Set(string content, in color fill, in color textColor)
    {
        ListingStyle.SetText(_text, content);
        ListingStyle.SetTextColor(_text, textColor);
        SettingsUI.SetFill(_panel, fill);
    }

    public void SetActive(bool active) => ListingStyle.SetActive(_slot, active);
}
