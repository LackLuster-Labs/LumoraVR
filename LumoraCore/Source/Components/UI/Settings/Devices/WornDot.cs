// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Helio.UI;
using Helio.UI.Listing;
using Lumora.Core.Assets;
using Lumora.Core.Math;

namespace Lumora.Core.Components.UI;

internal sealed class WornDot
{
    public const float Size = 24f;

    private readonly RoundedPanel _panel;
    private readonly Text _mark;

    public Slot Slot { get; }

    public WornDot(Slot host, IAssetProvider<FontSet>? bold)
    {
        Slot = host;
        _panel = SettingsUI.Panel(host, WornColours.IdleDot, color.Transparent, Size * 0.5f);
        _mark = SettingsUI.FillLabel(host, "Mark", bold, 12f, DashTheme.TextOnLight);
        _mark.HitTarget.Value = false;
    }

    public void Show(string mark, in color hue, bool used, bool lit)
    {
        ListingStyle.SetText(_mark, mark);
        ListingStyle.SetTextColor(_mark, used ? DashTheme.TextOnLight : WornColours.IdleMark);
        SettingsUI.SetPaint(_panel, used ? hue : WornColours.IdleDot, lit ? DashTheme.Text : color.Transparent, 2f);
    }
}
