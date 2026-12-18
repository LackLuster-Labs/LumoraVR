// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System.Collections.Generic;
using Helio.UI;
using Helio.UI.Listing;
using Lumora.Core.Assets;
using Lumora.Core.Math;

namespace Lumora.Core.Components.UI;


internal static class PeopleFormRow
{
    public const float LabelTop = 8f;
    public const float LabelHeight = 18f;
    public const float ControlBottom = 10f;

    public static RoundedPanel Card(Slot row) => SettingsUI.Panel(row, DashTheme.Surface, DashTheme.Outline, DashTheme.RadiusCard);

    public static Text Label(Slot row, SettingsFonts fonts)
        => SettingsUI.Label(row, "Label", fonts.Medium, DashTheme.FontSmall, DashTheme.TextDim, TextHorizontalAlignment.Left,
            new float2(0f, 1f), new float2(1f, 1f), new float2(SettingsMetrics.RowInset, -(LabelTop + LabelHeight)),
            new float2(-SettingsMetrics.RowInset, -LabelTop));
}

// typing stays in the field until Enter or focus loss, then goes to the item which writes the draft. nothing is sent until Save
internal sealed class PeopleFieldTemplate : ListingRowTemplate
{
    private readonly SettingsFonts _fonts;

    public PeopleFieldTemplate(SettingsFonts fonts) => _fonts = fonts;

    public override float Height => PeopleMetrics.FieldHeight;
    public override float HeightFor(ListingItem item) => item is PeopleFieldItem { Multiline: true } ? PeopleMetrics.BioHeight : Height;
    public override bool UsesRowBackground => false;
    public override void ConfigureRow(Slot row, ListingStyle style) { }

    public override ListingRow Build(ListingView view, UIBuilder builder, Slot row)
    {
        PeopleFormRow.Card(row);
        var label = PeopleFormRow.Label(row, _fonts);
        var host = SettingsUI.Child(row, "Field", float2.Zero, float2.One,
            new float2(SettingsMetrics.RowInset, PeopleFormRow.ControlBottom),
            new float2(-SettingsMetrics.RowInset, -(PeopleFormRow.LabelTop + PeopleFormRow.LabelHeight + 4f)));
        var input = DashTextField.Attach(host, _fonts.Body, DashTheme.FontBody, string.Empty, 64);
        input.SubmitOnBlur.Value = true;
        var text = host.FindChild("Text")?.GetComponent<Text>();
        var listingRow = new FieldRow { Label = label, Input = input, Text = text };
        input.EditingStarted += _ => listingRow.EditingKey = listingRow.Item?.Key;
        input.EditingFinished += (_, value) => listingRow.Commit(value);
        input.FocusLost += (_, _) => listingRow.EndEdit();
        return listingRow;
    }

    private sealed class FieldRow : ListingRow
    {
        public required Text Label;
        public required TextInput Input;
        public Text? Text;
        public string? EditingKey;

        public void Commit(string value)
        {
            if (Item is PeopleFieldItem field && field.Key == EditingKey)
                field.Write?.Invoke(value);
            EditingKey = null;
            if (Item != null)
                Bind(Item);
        }

        public void EndEdit()
        {
            if (Item != null && !Input.IsFocused)
                Bind(Item);
        }

        public override void Bind(ListingItem item)
        {
            ListingStyle.SetText(Label, item.Label);
            if (item is not PeopleFieldItem field)
                return;
            if (Input.Multiline.Value != field.Multiline)
                Input.Multiline.Value = field.Multiline;
            if (Text != null)
            {
                if (Text.WordWrap.Value != field.Multiline)
                    Text.WordWrap.Value = field.Multiline;
                var align = field.Multiline ? TextVerticalAlignment.Top : TextVerticalAlignment.Middle;
                if (Text.VerticalAlignment.Value != align)
                    Text.VerticalAlignment.Value = align;
                var rect = SettingsUI.Rect(Text.Slot);
                SettingsUI.SetOffsets(rect, new float2(DashTextField.TextInset, field.Multiline ? 8f : 0f),
                    new float2(-DashTextField.TextInset, field.Multiline ? -8f : 0f));
            }
            if (!string.Equals(Input.Placeholder.Value, field.Placeholder, System.StringComparison.Ordinal))
                Input.Placeholder.Value = field.Placeholder;
            if (Input.MaxLength.Value != field.MaxLength)
                Input.MaxLength.Value = field.MaxLength;
            if (Input.IsFocused)
                return;
            string value = field.Read?.Invoke() ?? string.Empty;
            if (!string.Equals(Input.Text.Value, value, System.StringComparison.Ordinal))
                Input.Text.Value = value;
        }

        public override void Unbind()
        {
            if (Input.IsFocused)
                Input.Unfocus();
            EditingKey = null;
        }
    }
}
