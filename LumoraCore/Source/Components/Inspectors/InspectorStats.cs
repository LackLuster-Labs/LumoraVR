// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Helio.UI;
using Lumora.Core.Localization;

namespace Lumora.Core.Components;

// themed from ui.Root not the components slot, providers generally have no UITheme above
// Helio text with no resolved font renders fuck all, no error -xlinka
public static class InspectorStats
{
    public const float RowHeight = 24f;

    // empty label continues the previous row's value column
    public static Text AddRow(UIBuilder ui, in LocaleText label, in LocaleText value)
    {
        InspectorUI.FixedRow(ui.Root, LocaleManager.ResolveEnglish(in label), RowHeight, out var rowUi, ui.Root);

        rowUi.PushStyle();
        rowUi.MinWidth(150f);
        rowUi.PreferredWidth(190f);
        rowUi.FlexibleWidth(0f);
        var labelText = rowUi.Text(in label, InspectorUI.FontSize - 1f, InspectorUI.MutedColor);
        InspectorUI.FillParent(labelText.RectTransform!);
        labelText.HorizontalAlignment.Value = TextHorizontalAlignment.Left;
        labelText.VerticalAlignment.Value = TextVerticalAlignment.Middle;
        rowUi.PopStyle();

        rowUi.PushStyle();
        rowUi.FlexibleWidth(1f);
        var valueText = rowUi.Text(in value, InspectorUI.FontSize - 1f, InspectorUI.TextColor);
        InspectorUI.FillParent(valueText.RectTransform!);
        valueText.HorizontalAlignment.Value = TextHorizontalAlignment.Left;
        valueText.VerticalAlignment.Value = TextVerticalAlignment.Middle;
        rowUi.PopStyle();

        return valueText;
    }

    // binary units, one decimal above KB
    public static string Bytes(long bytes)
    {
        if (bytes < 1024)
            return $"{bytes} B";
        if (bytes < 1024 * 1024)
            return $"{bytes / 1024f:0.#} KB";
        return $"{bytes / (1024f * 1024f):0.##} MB";
    }

    // what the card holds now, and the whole chain beside it while the renderer keeps less of it -xlinka
    public static string OnCard(long whole, long? card)
        => card is { } held && held != whole ? $"{Bytes(held)} on the card of {Bytes(whole)}" : Bytes(whole);

    // size, format, mips and variant cap on one line for a texture readout
    public static string TextureLine(Lumora.Core.Assets.TextureAsset? asset)
    {
        if (asset == null || asset.Width <= 0)
            return "---";

        string size = $"{asset.Width}x{asset.Height}";
        var metadata = asset.Metadata;
        if (metadata == null)
            return size;

        string line = $"{size}  {metadata.DescribeFormat()}";
        if (metadata.MipCount > 1)
            line += $"  {metadata.MipCount} mips";
        if (asset.LoadedVariant is { IsOriginal: false } variant)
            line += $"  [{variant.MaxSize}px]";
        // only while streaming keeps fewer levels on the card than it built
        if (metadata.GpuBytes is { } whole && metadata.CardBytes is { } card && card != whole)
            line += $"  {OnCard(whole, card)}";
        return line;
    }
}
