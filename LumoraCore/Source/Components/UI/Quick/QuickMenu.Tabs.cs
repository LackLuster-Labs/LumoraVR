// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using Helio.UI;
using Helio.UI.Listing;
using Lumora.Core.Localization;
using Lumora.Core.Math;

namespace Lumora.Core.Components.UI;

public sealed partial class QuickMenu
{
    private sealed class TabBar
    {
        private sealed class Entry
        {
            public Slot Slot = null!;
            public RoundedPanel Plate = null!;
            public Text Word = null!;
            public color Hue;
            public bool Hovered;
            public int Badge;
            public Slot? BadgeSlot;
            public Text? BadgeText;
        }

        private readonly Dashboard _dash;
        private readonly Slot _band;
        private readonly Slot _row;
        private readonly Slot? _under;
        private readonly int _count;
        private readonly bool _stacked;
        private readonly Action<int> _press;
        private readonly List<Entry> _entries = new();
        private readonly List<Slot> _slots = new();
        private int _selected = -1;
        private float _edge = 8f;

        public IReadOnlyList<Slot> Slots => _slots;
        public int BadgeOf(int index) => index >= 0 && index < _entries.Count ? _entries[index].Badge : 0;

        public TabBar(Dashboard dash, Slot panel, int count, bool stacked, Action<int> press)
        {
            _dash = dash;
            _count = count;
            _stacked = stacked;
            _press = press;
            _band = SettingsUI.Child(panel, "Tabs", float2.Zero, BottomRight, float2.Zero, float2.Zero);
            if (stacked)
            {
                var fill = _band.AttachComponent<Image>();
                fill.Tint.Value = DashTheme.Field;
                fill.HitTarget.Value = false;
                Rule(_band, top: false);
            }
            else
            {
                // last band of the panel so its bottom corners have to stay round, its a rounded sheet with the
                // top half painted over - xlinka
                var sheet = SettingsUI.Child(_band, "Sheet", float2.Zero, float2.One, new float2(1f, 1f), new float2(-1f, PanelRadius));
                SettingsUI.Panel(sheet, DashTheme.Field, color.Transparent, PanelRadius - 1f);
                _under = SettingsUI.Child(_band, "Over", TopLeft, TopRight, new float2(1f, 0f), new float2(-1f, PanelRadius));
                var over = _under.AttachComponent<Image>();
                over.Tint.Value = DashTheme.Panel;
                over.HitTarget.Value = false;
            }
            Rule(_band, top: true);
            _row = SettingsUI.Fill(_band, "Row");
        }

        public void Place(float bottom, float height, float side, float inset, float gapBelow)
        {
            SettingsUI.SetOffsets(SettingsUI.Rect(_band), new float2(_stacked ? 1f : 0f, bottom), new float2(_stacked ? -1f : 0f, bottom + height));
            SettingsUI.SetOffsets(SettingsUI.Rect(_row), new float2(side, inset + gapBelow), new float2(-side, -inset));
        }

        // narrow tabs push the badge right into the corner so it doesnt cover the word
        public void Fit(float width)
        {
            // no word fits a tab narrower than this, only the icons show then
            bool worded = width / _count >= 72f;
            foreach (var entry in _entries)
                ListingStyle.SetActive(entry.Word.Slot, worded);
            float edge = width / _count < 130f ? -1f : 8f;
            if (edge == _edge)
                return;
            _edge = edge;
            foreach (var entry in _entries)
                PlaceBadge(entry);
        }

        private void PlaceBadge(Entry entry)
        {
            if (entry.BadgeSlot == null || entry.BadgeText == null)
                return;
            float width = MathF.Max(18f, 7f * entry.BadgeText.Content.Value.Length + 9f);
            var min = _stacked ? new float2(6f, -21f) : new float2(-(width + _edge), _edge < 0f ? -16f : -20f);
            SettingsUI.SetOffsets(SettingsUI.Rect(entry.BadgeSlot), min, min + new float2(width, 18f));
        }

        public void Add(string icon, in color hue, in LocaleText label)
        {
            int index = _entries.Count;
            var slot = SettingsUI.Child(_row, icon, new float2((float)index / _count, 0f), new float2((float)(index + 1) / _count, 1f),
                new float2(TabGap * 0.5f, 0f), new float2(-TabGap * 0.5f, 0f));
            slot.AttachComponent<DrawBatchRoot>();
            var entry = new Entry { Slot = slot, Hue = hue };
            entry.Plate = SettingsUI.Panel(slot, color.Transparent, color.Transparent, 10f);
            var font = _dash.FontSemibold.Target ?? _dash.Font.Target;
            if (_stacked)
            {
                var column = QuickCentre.Column(slot, "Group", 4f, 1f, 1f);
                var box = QuickCentre.Box(column, "GlyphBox", 20f, 20f);
                var glyph = SettingsUI.Child(box, "Glyph", Middle, Middle, new float2(-10f, -10f), new float2(10f, 10f));
                Paint(glyph.AttachComponent<Image>(), icon, hue);
                entry.Word = QuickCentre.Shrink(QuickCentre.Word(column, "Word", font, 11.5f, DashTheme.TextDim));
            }
            else
            {
                var row = QuickCentre.Row(slot, "Group", 8f, left: 4f, right: 4f);
                Paint(QuickCentre.Box(row, "Glyph", 18f, 18f).AttachComponent<Image>(), icon, hue);
                entry.Word = QuickCentre.Word(row, "Word", font, 14f, DashTheme.TextDim);
            }
            LocaleTextRegistry.Bind(entry.Word, label);
            var button = slot.AttachComponent<RoundedButton>();
            button.CornerRadius.Value = 10f;
            button.Clicked += (_, _) => _press(index);
            button.HoverEntered += _ => { entry.Hovered = true; Paint(index); };
            button.HoverExited += _ => { entry.Hovered = false; Paint(index); };
            _entries.Add(entry);
            _slots.Add(slot);
            Paint(index);
        }

        private void Paint(Image image, string icon, in color hue)
        {
            image.Texture.Target = _dash.IconProvider(icon);
            image.PreserveAspect.Value = true;
            image.HitTarget.Value = false;
            image.Tint.Value = hue;
        }

        public void Select(int index)
        {
            if (_selected == index)
                return;
            int before = _selected;
            _selected = index;
            Paint(before);
            Paint(index);
        }

        private void Paint(int index)
        {
            if (index < 0 || index >= _entries.Count)
                return;
            var entry = _entries[index];
            if (entry.Plate.IsDestroyed)
                return;
            bool on = index == _selected;
            SettingsUI.SetPaint(entry.Plate, on ? BigPaint.On(entry.Hue, entry.Hovered) : entry.Hovered ? DashTheme.Surface : color.Transparent,
                on ? BigPaint.OnRim(entry.Hue) : color.Transparent);
            ListingStyle.SetTextColor(entry.Word, on || entry.Hovered ? DashTheme.Text : DashTheme.TextDim);
        }

        public void SetBadge(int index, int count)
        {
            var entry = _entries[index];
            if (entry.Badge == count)
                return;
            entry.Badge = count;
            if (count <= 0)
            {
                if (entry.BadgeSlot != null)
                    ListingStyle.SetActive(entry.BadgeSlot, false);
                return;
            }
            if (entry.BadgeSlot == null)
            {
                entry.BadgeSlot = SettingsUI.Child(entry.Slot, "Badge", _stacked ? new float2(0.5f, 1f) : TopRight,
                    _stacked ? new float2(0.5f, 1f) : TopRight, float2.Zero, float2.Zero);
                SettingsUI.Panel(entry.BadgeSlot, DashTheme.Negative, color.Transparent, 9f);
                entry.BadgeText = QuickCentre.Ink(SettingsUI.FillLabel(entry.BadgeSlot, "Count", _dash.FontBold.Target ?? _dash.Font.Target, 11.5f,
                    DashTheme.OnAccent));
                entry.BadgeText.HitTarget.Value = false;
            }
            string text = count > 99 ? "99+" : count.ToString();
            ListingStyle.SetText(entry.BadgeText!, text);
            PlaceBadge(entry);
            ListingStyle.SetActive(entry.BadgeSlot, true);
        }
    }
}
