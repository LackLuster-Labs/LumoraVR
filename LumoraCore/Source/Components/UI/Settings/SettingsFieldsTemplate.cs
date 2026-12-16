// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using Helio.UI;
using Helio.UI.Listing;
using Lumora.Core.Math;

namespace Lumora.Core.Components.UI;

// short fields inside an opened row like a port or an address, up to Most side by side. one on its own gets its
// hint beside it
internal sealed class SettingsFieldsTemplate : SettingsRowTemplate
{
    public const int Most = 3;
    private const float Gap = 12f;
    private const float NameGap = 4f;
    private const float FieldHeight = 34f;
    private const float Alone = 200f;
    private const float TopPad = 2f;
    private const float BottomPad = 13f;

    public SettingsFieldsTemplate(SettingsFonts fonts) : base(fonts) { }

    private float Indent(SettingsLine line) => Room.IndentOf?.Invoke(line) ?? 0f;

    private float CellWidth(SettingsLine line)
    {
        float room = Room.Inner - Indent(line);
        return line.Items.Count == 1 ? MathF.Min(room, Alone) : (room - Gap * (line.Places - 1)) / line.Places;
    }

    private (float Name, float Hint) WordsOf(SettingsLine line, ListingItem item)
    {
        float cell = CellWidth(line);
        bool beside = line.Items.Count == 1;
        return (Room.Block(Fonts.Body, item.Label, SettingsMetrics.HintSize, beside ? Room.Inner - Indent(line) : cell),
            item.DetailText.IsEmpty ? 0f : Room.Block(Fonts.Body, item.Detail, SettingsMetrics.HintSize, beside ? Room.Inner - Indent(line) - cell - Gap : cell));
    }

    private (float Name, float Hint) Tallest(SettingsLine line)
    {
        float name = 0f, hint = 0f;
        foreach (var item in line.Items)
        {
            var words = WordsOf(line, item);
            name = MathF.Max(name, words.Name);
            hint = MathF.Max(hint, words.Hint);
        }
        return (name, hint);
    }

    public override float HeightFor(ListingItem item)
    {
        if (item is not SettingsLine line)
            return Height;
        var (name, hint) = Tallest(line);
        float under = line.Items.Count == 1 ? MathF.Max(0f, hint - FieldHeight) : hint > 0f ? NameGap + hint : 0f;
        return TopPad + name + NameGap + FieldHeight + under + BottomPad;
    }

    public override ListingRow Build(ListingView view, UIBuilder builder, Slot row)
    {
        SettingsUI.Card(row);
        return new FieldsRow { Template = this };
    }

    private sealed class Cell
    {
        public required Text Name;
        public required Text Hint;
        public required TextInput Input;
        public ListingTextField? Item;
        // rows are pooled, an edit belongs to the item it started on, not whatever the row shows when it ends
        public string? EditingKey;

        public void Show(bool shown)
        {
            ListingStyle.SetActive(Name.Slot, shown);
            ListingStyle.SetActive(Hint.Slot, shown && Item is { DetailText.IsEmpty: false });
            ListingStyle.SetActive(Input.Slot, shown);
        }

        // a timer rebinds the row, what is being typed stays
        public void Read()
        {
            if (Item is not { } field)
                return;
            Input.ReadOnly.Value = !field.Interactable;
            if (!string.Equals(Input.Placeholder.Value, field.Placeholder, StringComparison.Ordinal))
                Input.Placeholder.Value = field.Placeholder;
            if (Input.MaxLength.Value != field.MaxLength)
                Input.MaxLength.Value = field.MaxLength;
            if (Input.IsFocused)
                return;
            string value = field.Read() ?? string.Empty;
            if (!string.Equals(Input.Text.Value, value, StringComparison.Ordinal))
                Input.Text.Value = value;
        }
    }

    private sealed class FieldsRow : ListingRow
    {
        public required SettingsFieldsTemplate Template;
        private readonly List<Cell> _cells = new();

        private Cell Add()
        {
            var corner = new float2(0f, 1f);
            var fonts = Template.Fonts;
            Text Words(string name, in color ink)
            {
                var text = SettingsUI.Label(Slot, name, fonts.Body, SettingsMetrics.HintSize, ink, TextHorizontalAlignment.Left, corner, corner, float2.Zero, float2.Zero);
                text.WordWrap.Value = true;
                text.Ellipsis.Value = false;
                text.HitTarget.Value = false;
                return text;
            }
            var input = SettingsTextFieldTemplate.Field(SettingsUI.Child(Slot, "Field", corner, corner, float2.Zero, float2.Zero), fonts);
            // blur commits like Enter, Escape still drops it
            input.SubmitOnBlur.Value = true;
            var cell = new Cell { Name = Words("Name", DashTheme.TextDim), Hint = Words("Hint", BigPaint.RowGlyph), Input = input };
            input.EditingStarted += _ => cell.EditingKey = cell.Item?.Key;
            input.EditingFinished += (_, text) =>
            {
                if (cell.Item is { Interactable: true } field && field.Key == cell.EditingKey)
                    field.Write(text);
                cell.EditingKey = null;
                cell.Read();
            };
            input.FocusLost += (_, _) => cell.Read();
            return cell;
        }

        public override void Bind(ListingItem item)
        {
            if (item is not SettingsLine line)
                return;
            while (_cells.Count < line.Items.Count)
                _cells.Add(Add());
            float left = SettingsMetrics.RowInset + Template.Indent(line), width = Template.CellWidth(line);
            var (name, hint) = Template.Tallest(line);
            bool alone = line.Items.Count == 1;
            for (int i = 0; i < _cells.Count; i++)
            {
                var cell = _cells[i];
                var field = i < line.Items.Count ? line.Items[i] as ListingTextField : null;
                if (!ReferenceEquals(cell.Item, field) && cell.Input.IsFocused)
                    cell.Input.Cancel();
                cell.Item = field;
                cell.Show(field != null);
                if (field == null)
                    continue;
                float x = left + i * (width + Gap), top = TopPad;
                ListingStyle.SetText(cell.Name, field.Label);
                SettingsUI.Place(cell.Name.Slot, x, top, alone ? Template.Room.Inner - Template.Indent(line) : width, name);
                top += name + NameGap;
                SettingsUI.Place(cell.Input.Slot, x, top, width, FieldHeight);
                if (hint > 0f)
                {
                    ListingStyle.SetText(cell.Hint, field.Detail);
                    if (alone)
                        SettingsUI.Place(cell.Hint.Slot, x + width + Gap, top, Template.Room.Inner - Template.Indent(line) - width - Gap, MathF.Max(FieldHeight, hint));
                    else
                        SettingsUI.Place(cell.Hint.Slot, x, top + FieldHeight + NameGap, width, Template.WordsOf(line, field).Hint);
                }
                cell.Read();
            }
        }

        public override void Unbind()
        {
            foreach (var cell in _cells)
            {
                if (cell.Input.IsFocused)
                    cell.Input.Cancel();
                cell.EditingKey = null;
                cell.Item = null;
            }
        }
    }
}
