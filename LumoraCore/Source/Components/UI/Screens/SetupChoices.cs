// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using Helio.UI;
using Lumora.Core.Localization;
using Lumora.Core.Math;

namespace Lumora.Core.Components.UI;

internal static class SetupChoices
{
    public const float RowHeight = 40f;
    private const float LabelWidth = 124f;
    private const int PerRow = 4;

    public static float Height(int count)
    {
        int rows = SettingsSegments.Lines(count, PerRow);
        return rows * RowHeight + (rows - 1) * SettingsMetrics.SegmentGap;
    }

    public static void Build(Slot parent, SettingsFonts fonts, LocaleText title, string[] labels, int selected, Action<int> pick)
    {
        var caption = SettingsUI.Label(parent, "Label", fonts.Medium, DashTheme.FontBody, DashTheme.Text,
            TextHorizontalAlignment.Left, new float2(0f, 1f), new float2(0f, 1f),
            new float2(0f, -RowHeight), new float2(LabelWidth - 8f, 0f), shrinkToFit: true);
        LocaleTextRegistry.Bind(caption, title);

        var rows = new SettingsSegments[SettingsSegments.Lines(labels.Length, PerRow)];
        for (int row = 0; row < rows.Length; row++)
        {
            int start = row * PerRow;
            int count = System.Math.Min(PerRow, labels.Length - start);
            float top = -row * (RowHeight + SettingsMetrics.SegmentGap);
            var strip = SettingsUI.Child(parent, "Choices", new float2(0f, 1f), float2.One,
                new float2(LabelWidth, top - RowHeight), new float2(SettingsMetrics.SegmentGap, top));
            var segments = rows[row] = new SettingsSegments(strip, fonts);
            segments.Grow(count, index => Select(start + index));
            segments.Layout(count);
        }
        Paint();

        void Select(int index)
        {
            selected = index;
            Paint();
            pick(index);
        }

        void Paint()
        {
            for (int i = 0; i < labels.Length; i++)
                rows[i / PerRow].Paint(i % PerRow, labels[i], i == selected, interactable: true);
        }
    }
}
