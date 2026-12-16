// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using Helio.UI;
using Helio.UI.Listing;
using Lumora.Core.Math;

namespace Lumora.Core.Components.UI.Worlds;

internal sealed class SheetAreaTemplate : ListingRowTemplate
{
    private readonly SettingsFonts _fonts;

    public required SettingsRowFit Fit { get; init; }

    public SheetAreaTemplate(SettingsFonts fonts) => _fonts = fonts;

    public override bool UsesRowBackground => false;
    public override bool Joined => true;

    public override void ConfigureRow(Slot row, ListingStyle style)
    {
    }

    private SettingsRowWords Words(ListingItem item) => Fit.Words(_fonts, item.Label, item.DetailText.IsEmpty ? string.Empty : item.Detail, Fit.Inner);

    public override float HeightFor(ListingItem item)
        => SettingsMetrics.RowPad * 2f + Words(item).Height + SettingsMetrics.StackGap + (item is SheetArea area ? area.Tall : 76f) + 4f;

    public override ListingRow Build(ListingView view, UIBuilder builder, Slot row)
    {
        SettingsUI.Card(row);
        var label = SheetWords.Label(row, _fonts);
        var hint = SheetWords.Hint(row, _fonts);
        var host = SettingsUI.Child(row, "Field", float2.Zero, float2.Zero, float2.Zero, float2.Zero);
        var input = SettingsTextFieldTemplate.Field(host, _fonts);
        input.Multiline.Value = true;
        input.SubmitOnBlur.Value = true;
        foreach (string name in new[] { "Text", "Placeholder" })
        {
            if (host.FindChild(name, recursive: false)?.GetComponent<Text>() is not { } text)
                continue;
            text.WordWrap.Value = true;
            text.VerticalAlignment.Value = TextVerticalAlignment.Top;
            SettingsUI.SetOffsets(SettingsUI.Rect(text.Slot), new float2(DashTextField.TextInset, 7f), new float2(-DashTextField.TextInset, -8f));
        }
        var made = new AreaRow { Owner = this, LabelText = label, HintText = hint, Field = host, Input = input };
        input.EditingStarted += _ => made.Editing = made.Item?.Key;
        input.EditingFinished += (_, text) => made.Commit(text);
        input.FocusLost += (_, _) => made.Back();
        return made;
    }

    internal sealed class AreaRow : ListingRow
    {
        public required SheetAreaTemplate Owner;
        public required Text LabelText;
        public required Text HintText;
        public required Slot Field;
        public required TextInput Input;
        public string? Editing;

        public void Commit(string text)
        {
            if (Item is SheetArea area && area.Key == Editing)
                area.Write(text);
            Editing = null;
            Back();
        }

        public void Back()
        {
            if (Item != null && !Input.IsFocused)
                Bind(Item);
        }

        public override void Bind(ListingItem item)
        {
            if (item is not SheetArea area)
                return;
            var words = Owner.Words(item);
            float y = SheetWords.Place(LabelText, HintText, item, words, Owner.Fit.Inner);
            SettingsUI.Place(Field, SettingsMetrics.RowInset, y, Owner.Fit.Inner, area.Tall);
            string hint = area.Placeholder.Resolve();
            if (Input.Placeholder.Value != hint)
                Input.Placeholder.Value = hint;
            if (Input.MaxLength.Value != area.MaxLength)
                Input.MaxLength.Value = area.MaxLength;
            if (Input.IsFocused)
                return;
            string value = area.Read();
            if (Input.Text.Value != value)
                Input.Text.Value = value;
        }

        public override void Unbind()
        {
            if (Input.IsFocused)
                Input.Cancel();
            Editing = null;
        }
    }
}
