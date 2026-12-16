// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Helio.UI;
using Helio.UI.Listing;
using Lumora.Core.Math;

namespace Lumora.Core.Components.UI.Worlds;

internal static class SheetWords
{
    public static Text Label(Slot row, SettingsFonts fonts) => Make(row, "Label", fonts.Medium, SettingsMetrics.LabelSize, DashTheme.Text);

    public static Text Hint(Slot row, SettingsFonts fonts) => Make(row, "Hint", fonts.Body, SettingsMetrics.HintSize, BigPaint.RowGlyph);

    private static Text Make(Slot row, string name, Lumora.Core.Assets.IAssetProvider<Lumora.Core.Assets.FontSet>? font, float size, in color ink)
    {
        var text = SettingsUI.Label(row, name, font, size, ink, TextHorizontalAlignment.Left, float2.Zero, float2.Zero, float2.Zero, float2.Zero);
        text.WordWrap.Value = true;
        text.Ellipsis.Value = false;
        text.HitTarget.Value = false;
        return text;
    }

    // returns the y where the row's own parts start
    public static float Place(Text label, Text hint, ListingItem item, in SettingsRowWords words, float width)
    {
        ListingStyle.SetText(label, item.Label);
        string said = item.DetailText.IsEmpty ? string.Empty : item.Detail;
        ListingStyle.SetText(hint, said);
        ListingStyle.SetActive(hint.Slot, said.Length > 0);
        float y = SettingsMetrics.RowPad + 1f;
        SettingsUI.Place(label.Slot, SettingsMetrics.RowInset, y, width, words.Label);
        y += words.Label;
        if (said.Length > 0)
        {
            SettingsUI.Place(hint.Slot, SettingsMetrics.RowInset, y + SettingsMetrics.WordGap, width, words.Hint);
            y += SettingsMetrics.WordGap + words.Hint;
        }
        return y + SettingsMetrics.StackGap;
    }
}
