// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using Helio.UI;
using Helio.UI.Listing;
using Lumora.Core.Localization;
using Lumora.Core.Math;

namespace Lumora.Core.Components.UI;

internal sealed class SettingsTextFieldTemplate : SettingsRowTemplate
{
    public SettingsTextFieldTemplate(SettingsFonts fonts) : base(fonts) { }

    private const float BrowseWidth = 92f;

    public Action<ListingTextField>? Browse { get; init; }

    public override ListingRow Build(ListingView view, UIBuilder builder, Slot row)
    {
        var shell = BuildShell(row, clickable: false);
        float inset = Browse == null ? 0f : BrowseWidth + DashTheme.Gap;
        var input = Field(SettingsUI.Band(shell.Control, "Field", SettingsMetrics.ControlHeight, 0f, inset), Fonts);
        // blur commits like Enter, Escape still drops it
        input.SubmitOnBlur.Value = true;
        var listingRow = new TextFieldRow { Shell = shell, Input = input };
        if (Browse != null)
        {
            var right = new float2(1f, 0.5f);
            var button = SettingsUI.Child(shell.Control, "Browse", right, right,
                new float2(-BrowseWidth, -SettingsMetrics.ControlHeight * 0.5f),
                new float2(0f, SettingsMetrics.ControlHeight * 0.5f));
            var chip = SettingsChip.Build(button, Fonts.Medium, DashTheme.FontSmall, SettingsMetrics.ControlRadius);
            chip.SetPaint(DashTheme.SurfaceHover, DashTheme.SurfacePressed, BigPaint.CardRim, DashTheme.Text);
            listingRow.Picker = chip;
            chip.Button.Clicked += (_, _) =>
            {
                if (listingRow.Item is ListingTextField { Interactable: true } field)
                    Browse(field);
            };
        }
        input.EditingStarted += _ => listingRow.EditingKey = listingRow.Item?.Key;
        input.EditingFinished += (_, text) => listingRow.Commit(text);
        input.FocusLost += (_, _) => listingRow.EndEdit();
        return listingRow;
    }

    internal static TextInput Field(Slot host, SettingsFonts fonts)
    {
        var input = DashTextField.Attach(host, fonts.Medium, SettingsMetrics.LabelSize, string.Empty, 0, BigPaint.CardRim);
        host.GetComponent<RoundedPanel>()!.CornerRadius.Value = SettingsMetrics.ControlRadius;
        if (host.FindChild("Text", recursive: false)?.GetComponent<Text>() is { } text)
            text.Ellipsis.Value = true;
        return input;
    }

    private sealed class TextFieldRow : ListingRow
    {
        public required SettingsRowShell Shell;
        public required TextInput Input;
        public SettingsChip? Picker;
        // rows are pooled, an edit belongs to the item it started on, not whatever the row shows when it ends
        public string? EditingKey;

        public void Commit(string text)
        {
            if (Item is ListingTextField field && field.Interactable && field.Key == EditingKey)
                field.Write(text);
            EditingKey = null;
            if (Item != null)
                Bind(Item);
        }

        public void EndEdit()
        {
            // FocusLost runs before EditingFinished. Escape and a blur with nothing typed only get this one, the next
            // bind puts back the held value
            if (Item != null && !Input.IsFocused)
                Bind(Item);
        }

        public override void Bind(ListingItem item)
        {
            Shell.Bind(item, useDetailAsHint: true);
            if (item is not ListingTextField field)
                return;
            Input.ReadOnly.Value = !field.Interactable;
            if (Picker != null)
            {
                ListingStyle.SetText(Picker.Text, "Settings.Interface.FontBrowse".AsLocale("Browse").Resolve());
                Picker.SetInteractable(field.Interactable);
            }
            if (!string.Equals(Input.Placeholder.Value, field.Placeholder, System.StringComparison.Ordinal))
                Input.Placeholder.Value = field.Placeholder;
            if (Input.MaxLength.Value != field.MaxLength)
                Input.MaxLength.Value = field.MaxLength;
            // skip while focused, the view rebinds on a timer and a rebind mid-edit would undo the typing
            if (Input.IsFocused)
                return;
            string value = field.Read() ?? string.Empty;
            if (!string.Equals(Input.Text.Value, value, System.StringComparison.Ordinal))
                Input.Text.Value = value;
        }

        public override void Unbind()
        {
            Shell.Unbind();
            if (Input.IsFocused)
                Input.Cancel();
            EditingKey = null;
        }
    }
}
