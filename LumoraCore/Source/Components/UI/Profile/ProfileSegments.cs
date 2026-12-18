// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using Helio.UI;
using Helio.UI.Layout;
using Helio.UI.Listing;
using Lumora.Core.Localization;
using Lumora.Core.Math;

namespace Lumora.Core.Components.UI;

// one choice out of a few, side by side in a well, each as wide as the others
internal sealed class ProfileSegments
{
    public const float Height = 36f;
    private const float Pad = 3f;

    private sealed class Cell
    {
        public RoundedPanel Plate = null!;
        public Text Word = null!;
        public RoundedButton Button = null!;
        public bool Hovered;
    }

    public readonly Slot Slot;
    private readonly List<Cell> _cells = new();
    private int _picked = -1;

    public int Picked => _picked;

    public ProfileSegments(Dashboard dash, Slot column, string name, IReadOnlyList<LocaleText> words, Action<int> pick)
    {
        Slot = QuickCentre.Box(column, name, 0f, Height);
        Slot.GetComponent<LayoutElement>()!.FlexibleWidth.Value = 1f;
        Slot.AttachComponent<DrawBatchRoot>();
        SettingsUI.Panel(Slot, DashTheme.Field, BigPaint.CardRim, DashTheme.RadiusControl);
        var row = Slot.AttachComponent<HorizontalLayout>();
        row.Spacing.Value = 2f;
        row.PaddingLeft.Value = Pad;
        row.PaddingRight.Value = Pad;
        row.PaddingTop.Value = Pad;
        row.PaddingBottom.Value = Pad;
        row.StretchWidth.Value = true;
        row.StretchHeight.Value = true;
        var font = dash.FontSemibold.Target ?? dash.Font.Target;
        for (int i = 0; i < words.Count; i++)
        {
            int index = i;
            var slot = Slot.AddSlot("Choice" + i);
            slot.AttachComponent<RectTransform>();
            var size = slot.AttachComponent<LayoutElement>();
            size.FlexibleWidth.Value = 1f;
            size.MinWidth.Value = 10f;
            var cell = new Cell
            {
                Plate = SettingsUI.Panel(slot, color.Transparent, color.Transparent, DashTheme.RadiusControl - 2f),
                Word = SettingsUI.FillLabel(slot, "Word", font, DashTheme.FontSmall, DashTheme.TextDim, shrinkToFit: true),
                Button = slot.AttachComponent<RoundedButton>(),
            };
            cell.Word.HitTarget.Value = false;
            LocaleTextRegistry.Bind(cell.Word, words[i]);
            cell.Button.CornerRadius.Value = DashTheme.RadiusControl - 2f;
            cell.Button.Clicked += (_, _) => pick(index);
            cell.Button.HoverEntered += _ => { cell.Hovered = true; Paint(); };
            cell.Button.HoverExited += _ => { cell.Hovered = false; Paint(); };
            _cells.Add(cell);
        }
        Paint();
    }

    public void Set(int picked)
    {
        if (picked == _picked)
            return;
        _picked = picked;
        Paint();
    }

    private void Paint()
    {
        for (int i = 0; i < _cells.Count; i++)
        {
            var cell = _cells[i];
            bool on = i == _picked;
            SettingsUI.SetFill(cell.Plate, on ? DashTheme.Accent : cell.Hovered ? DashTheme.Surface : color.Transparent);
            ListingStyle.SetTextColor(cell.Word, on ? DashTheme.OnAccent : cell.Hovered ? DashTheme.Text : DashTheme.TextDim);
        }
    }
}
