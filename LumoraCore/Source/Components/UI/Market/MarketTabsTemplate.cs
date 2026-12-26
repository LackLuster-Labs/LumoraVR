// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System.Collections.Generic;
using Helio.UI;
using Helio.UI.Listing;
using Lumora.Core.Math;

namespace Lumora.Core.Components.UI.Market;

internal sealed class MarketTabsTemplate : ListingRowTemplate
{
    private const float Tall = 40f;
    private const float Pad = 3f;
    private const float Icon = 15f;

    private readonly Dashboard _dash;
    private readonly SettingsFonts _fonts;

    public required SettingsRowFit Fit { get; init; }

    public MarketTabsTemplate(Dashboard dash, SettingsFonts fonts)
    {
        _dash = dash;
        _fonts = fonts;
    }

    public override bool UsesRowBackground => false;

    public override void ConfigureRow(Slot row, ListingStyle style)
    {
    }

    public override float HeightFor(ListingItem item) => Tall;

    public override ListingRow Build(ListingView view, UIBuilder builder, Slot row)
    {
        row.AttachComponent<DrawBatchRoot>();
        SettingsUI.Panel(row, DashTheme.Field, BigPaint.CardRim, DashTheme.RadiusControl + 2f);
        return new TabsRow { Owner = this, Host = row };
    }

    private sealed class Cell
    {
        public Slot Slot = null!;
        public RoundedPanel Plate = null!;
        public Image Glyph = null!;
        public Text Word = null!;
        public Text Count = null!;
        public bool Hovered;
        public string Icon = string.Empty;
    }

    internal sealed class TabsRow : ListingRow
    {
        public required MarketTabsTemplate Owner;
        public required Slot Host;
        private readonly List<Cell> _cells = new();

        public Slot? SlotOf(int index) => index < _cells.Count ? _cells[index].Slot : null;

        private Cell Make(int index)
        {
            var slot = SettingsUI.Child(Host, "Tab" + index, new float2(0f, 1f), new float2(0f, 1f), float2.Zero, float2.Zero);
            var cell = new Cell { Slot = slot, Plate = SettingsUI.Panel(slot, color.Transparent, color.Transparent, DashTheme.RadiusControl) };
            var middle = new float2(0f, 0.5f);
            cell.Glyph = SettingsUI.Child(slot, "Glyph", middle, middle, float2.Zero, float2.Zero).AttachComponent<Image>();
            cell.Glyph.PreserveAspect.Value = true;
            cell.Glyph.HitTarget.Value = false;
            cell.Word = SettingsUI.Label(slot, "Word", Owner._fonts.Medium, DashTheme.FontSmall, DashTheme.TextDim, TextHorizontalAlignment.Left,
                middle, middle, float2.Zero, float2.Zero);
            cell.Count = SettingsUI.Label(slot, "Count", Owner._fonts.Body, DashTheme.FontLabel, DashTheme.TextMuted, TextHorizontalAlignment.Left,
                middle, middle, float2.Zero, float2.Zero);
            cell.Word.HitTarget.Value = cell.Count.HitTarget.Value = false;
            var button = slot.AttachComponent<RoundedButton>();
            button.CornerRadius.Value = DashTheme.RadiusControl;
            button.Clicked += (_, _) =>
            {
                if (Item is MarketTabs tabs && index < tabs.Options.Count)
                    tabs.Write(index);
            };
            button.HoverEntered += _ => { cell.Hovered = true; if (Item != null) Bind(Item); };
            button.HoverExited += _ => { cell.Hovered = false; if (Item != null) Bind(Item); };
            return cell;
        }

        // each tab sized to its words and the leftover shared out, so a long word never squeezes a short one
        public override void Bind(ListingItem item)
        {
            if (item is not MarketTabs tabs)
                return;
            float width = Owner.Fit.Measured ? Owner.Fit.Width : 800f;
            int count = tabs.Options.Count, picked = tabs.Read();
            while (_cells.Count < count)
                _cells.Add(Make(_cells.Count));
            var own = new float[count];
            float total = 0f;
            for (int i = 0; i < count; i++)
            {
                var (_, word, number) = tabs.Options[i];
                own[i] = 14f + Icon + 8f + BigAction.Letters(word) + (number.Length > 0 ? 6f + BigAction.Letters(number) * 0.9f : 0f) + 14f;
                total += own[i];
            }
            float room = width - Pad * 2f - 2f * (count - 1);
            float spare = System.MathF.Max(0f, (room - total) / System.Math.Max(1, count));
            float x = Pad;
            for (int i = 0; i < _cells.Count; i++)
            {
                var cell = _cells[i];
                ListingStyle.SetActive(cell.Slot, i < count);
                if (i >= count)
                    continue;
                var (icon, word, number) = tabs.Options[i];
                float wide = own[i] + spare;
                if (total > room)
                    wide = own[i] * room / total;
                SettingsUI.Place(cell.Slot, x, Pad, wide, Tall - Pad * 2f);
                x += wide + 2f;
                if (cell.Icon != icon)
                {
                    cell.Icon = icon;
                    cell.Glyph.Texture.Target = Owner._dash.IconProvider(icon)!;
                }
                bool on = i == picked;
                var hue = MarketSheet.Hue;
                SettingsUI.SetPaint(cell.Plate, on ? BigPaint.On(hue, cell.Hovered) : cell.Hovered ? DashTheme.Surface : color.Transparent,
                    on ? BigPaint.OnRim(hue) : color.Transparent);
                SettingsUI.SetTint(cell.Glyph, on ? hue : BigPaint.RowGlyph);
                ListingStyle.SetTextColor(cell.Word, on ? DashTheme.Text : BigPaint.RowWord);
                ListingStyle.SetText(cell.Word, word);
                ListingStyle.SetText(cell.Count, number);
                // the words stay one block in the middle of the tab, the glyph leads them
                float words = BigAction.Letters(word), digits = number.Length > 0 ? BigAction.Letters(number) * 0.9f : 0f;
                float block = Icon + 8f + words + (digits > 0f ? 6f + digits : 0f);
                float start = System.MathF.Max(10f, (wide - block) * 0.5f);
                SettingsUI.SetOffsets(SettingsUI.Rect(cell.Glyph.Slot), new float2(start, -Icon * 0.5f), new float2(start + Icon, Icon * 0.5f));
                float wordLeft = start + Icon + 8f;
                SettingsUI.SetOffsets(SettingsUI.Rect(cell.Word.Slot), new float2(wordLeft, -10f), new float2(System.MathF.Min(wide - 6f, wordLeft + words + 2f), 10f));
                SettingsUI.SetOffsets(SettingsUI.Rect(cell.Count.Slot), new float2(wordLeft + words + 6f, -10f), new float2(wordLeft + words + 6f + digits + 4f, 10f));
            }
        }

        public override void Unbind()
        {
        }
    }
}
