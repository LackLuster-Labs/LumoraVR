// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Helio.UI;
using Helio.UI.Listing;
using Lumora.Core.Assets;
using Lumora.Core.Input.Worn;
using Lumora.Core.Math;

namespace Lumora.Core.Components.UI;

// the battery is only drawn when a level is known, otherwise there are only words
internal sealed class BatteryGauge
{
    public const float Width = 78f;
    private const float Case = 24f;
    private const float CaseHeight = 12f;
    private const float Wall = 3f;
    private static readonly color Rim = BigPaint.Mix(DashTheme.TextMuted, DashTheme.TextDim, 0.6f);

    private readonly Text _words;
    private readonly Slot _case;
    private readonly RectTransform _wordsRect;
    private readonly RectTransform _fillRect;
    private readonly RoundedPanel _fill;

    public BatteryGauge(Slot host, IAssetProvider<FontSet>? font)
    {
        _words = SettingsUI.FillLabel(host, "Words", font, 12.5f, DashTheme.TextDim, TextHorizontalAlignment.Right, shrinkToFit: true);
        _words.HitTarget.Value = false;
        _wordsRect = SettingsUI.Rect(_words.Slot);
        var right = new float2(1f, 0.5f);
        _case = SettingsUI.Child(host, "Case", right, right, new float2(-Case, -CaseHeight * 0.5f), new float2(0f, CaseHeight * 0.5f));
        SettingsUI.Panel(_case, color.Transparent, Rim, 3f).OutlineThickness.Value = 1.5f;
        var level = SettingsUI.Child(_case, "Level", float2.Zero, new float2(0f, 1f), new float2(Wall, Wall), new float2(Case - Wall, -Wall));
        _fill = SettingsUI.Panel(level, DashTheme.Positive, color.Transparent, 1f);
        _fillRect = SettingsUI.Rect(level);
    }

    public void Show(in BatteryState battery, bool silent = false)
    {
        bool known = battery.Known;
        ListingStyle.SetActive(_case, known);
        _words.WordWrap.Value = !known;
        ListingStyle.SetText(_words, known || !silent ? WornWords.Battery(battery) : string.Empty);
        ListingStyle.SetTextColor(_words, known ? BigPaint.RowWord : BigPaint.RowGlyph);
        SettingsUI.SetOffsets(_wordsRect, float2.Zero, new float2(known ? -(Case + 7f) : 0f, 0f));
        if (!known)
            return;
        float share = battery.HasLevel ? battery.Level : battery.Step switch
        {
            BatteryStep.Full => 1f,
            BatteryStep.Medium => 0.6f,
            BatteryStep.Low => 0.28f,
            _ => 0.1f,
        };
        SettingsUI.SetFill(_fill, share > 0.3f ? DashTheme.Positive : share > 0.15f ? DashTheme.Warning : DashTheme.Negative);
        SettingsUI.SetOffsets(_fillRect, new float2(Wall, Wall), new float2(Wall + System.MathF.Max(1.5f, (Case - Wall * 2f) * share), -Wall));
    }
}
