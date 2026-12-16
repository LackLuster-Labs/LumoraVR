// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using Helio.UI;
using Helio.UI.Listing;
using Lumora.Core.Math;

namespace Lumora.Core.Components.UI;

internal sealed class SettingsSwitchesTemplate : SettingsRowTemplate
{
    private const float Gap = SettingsMetrics.RowInset;

    public SettingsSwitchesTemplate(SettingsFonts fonts) : base(fonts) { }

    private float HalfWidth => (Room.Inner + SettingsMetrics.RowInset * 2f) * 0.5f;

    private float WordsWidth => HalfWidth - SettingsMetrics.RowInset - Gap - ToggleSwitch.TrackWidth - SettingsMetrics.Between;

    private SettingsRowWords WordsOf(ListingItem item)
        => Room.Words(Fonts, item.Label, item.DetailText.IsEmpty ? string.Empty : item.Detail, WordsWidth);

    public override float HeightFor(ListingItem item)
    {
        float height = SettingsMetrics.RowHeight;
        if (item is SettingsLine line)
        {
            foreach (var each in line.Items)
                height = MathF.Max(height, WordsOf(each).Height + SettingsMetrics.RowPad * 2f);
        }
        return height;
    }

    public override ListingRow Build(ListingView view, UIBuilder builder, Slot row)
    {
        SettingsUI.Card(row);
        var rule = SettingsUI.Child(row, "Rule", new float2(0.5f, 0f), new float2(0.5f, 1f), float2.Zero, new float2(1f, 0f)).AttachComponent<Image>();
        rule.Tint.Value = BigPaint.Rule;
        rule.HitTarget.Value = false;
        return new SwitchesRow { Halves = new[] { AddHalf(row, 0f), AddHalf(row, 0.5f) } };
    }

    private Half AddHalf(Slot row, float from)
    {
        var slot = SettingsUI.Child(row, "Half", new float2(from, 0f), new float2(from + 0.5f, 1f), float2.Zero, float2.Zero);
        var plate = SettingsUI.Panel(SettingsUI.Fill(slot, "Plate", 4f, 4f, 4f, 4f), color.Transparent, color.Transparent, DashTheme.RadiusControl);
        float left = from > 0f ? Gap : SettingsMetrics.RowInset, right = from > 0f ? SettingsMetrics.RowInset : Gap;
        var middle = new float2(0f, 0.5f);
        var label = SettingsUI.Label(slot, "Label", Fonts.Medium, SettingsMetrics.LabelSize, DashTheme.Text, TextHorizontalAlignment.Left, middle, middle, float2.Zero, float2.Zero);
        var hint = SettingsUI.Label(slot, "Hint", Fonts.Body, SettingsMetrics.HintSize, BigPaint.RowGlyph, TextHorizontalAlignment.Left, middle, middle, float2.Zero, float2.Zero);
        foreach (var text in new[] { label, hint })
        {
            text.WordWrap.Value = true;
            text.Ellipsis.Value = false;
            text.HitTarget.Value = false;
        }
        var host = SettingsUI.Child(slot, "Switch", new float2(1f, 0f), float2.One, new float2(-(right + ToggleSwitch.TrackWidth), 0f), new float2(-right, 0f));
        var half = new Half { Template = this, Slot = slot, Plate = plate, Label = label, Hint = hint, Left = left, Switch = ToggleSwitch.Build(host, Fonts.Body, worded: false) };
        half.Button = slot.AttachComponent<Button>();
        half.Button.HoverEntered += _ => half.SetHovered(true);
        half.Button.HoverExited += _ => half.SetHovered(false);
        half.Button.Clicked += (_, _) => half.Press();
        return half;
    }

    private sealed class Half
    {
        public required SettingsSwitchesTemplate Template;
        public required Slot Slot;
        public required RoundedPanel Plate;
        public required Text Label;
        public required Text Hint;
        public required float Left;
        public required ToggleSwitch Switch;
        public Button? Button;

        private ListingToggle? _item;

        public void SetHovered(bool value) => SettingsUI.SetFill(Plate, value && _item is { Interactable: true } ? DashTheme.SurfaceHover : color.Transparent);

        public void Press()
        {
            if (_item is not { Interactable: true } item)
                return;
            item.Write(!item.Read());
            Bind(item);
        }

        public void Bind(ListingToggle? item)
        {
            _item = item;
            ListingStyle.SetActive(Slot, item != null);
            if (item == null)
                return;
            var words = Template.WordsOf(item);
            float half = words.Height * 0.5f, width = Template.WordsWidth;
            ListingStyle.SetText(Label, item.Label);
            ListingStyle.SetTextColor(Label, item.Interactable ? DashTheme.Text : DashTheme.TextMuted);
            SettingsUI.SetOffsets(SettingsUI.Rect(Label.Slot), new float2(Left, half - words.Label), new float2(Left + width, half));
            ListingStyle.SetActive(Hint.Slot, words.Hint > 0f);
            if (words.Hint > 0f)
            {
                ListingStyle.SetText(Hint, item.Detail);
                ListingStyle.SetTextColor(Hint, item.Interactable ? BigPaint.RowGlyph : DashTheme.TextMuted);
                SettingsUI.SetOffsets(SettingsUI.Rect(Hint.Slot), new float2(Left, -half), new float2(Left + width, words.Hint - half));
            }
            Switch.SetValue(item.Read(), item.Interactable);
            ListingStyle.SetInteractable(Button, item.Interactable);
        }
    }

    private sealed class SwitchesRow : ListingRow
    {
        public required Half[] Halves;

        public override void Bind(ListingItem item)
        {
            for (int i = 0; i < Halves.Length; i++)
                Halves[i].Bind(item is SettingsLine line && i < line.Items.Count ? line.Items[i] as ListingToggle : null);
        }

        public override void Unbind()
        {
            foreach (var half in Halves)
                half.Bind(null);
        }
    }
}
