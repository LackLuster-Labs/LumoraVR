// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using Helio.UI;
using Helio.UI.Listing;
using Lumora.Core.Math;

namespace Lumora.Core.Components.UI.Boards;

public sealed partial class KanbanBoard
{
    private const float ColumnPad = 10f;
    private const float HeadHeight = 34f;
    private const float CardGap = 8f;
    private const float CardPad = 10f;
    private const float FontCard = 16f;
    private const float FontColumn = 17f;
    private const float CountRoom = 48f;

    // moved and refilled when others come and go, a rebuild would kill the name or card being typed in it
    internal sealed class ColumnView
    {
        private readonly KanbanBoard _board;
        private readonly SharedField _name;
        private readonly Text _count;
        private readonly BoardChip _edit;
        private readonly BoardChip _left, _right, _remove;
        private readonly RoundedPanel _panel;
        private readonly BoardChip _add;
        private readonly Slot _addBox;
        private readonly TextInput _addField;
        private readonly Text _addHint;
        private readonly Text _hint;
        private readonly List<StripItem> _items = new();

        public readonly string Key;
        public readonly Slot Slot;
        public readonly RowStrip Cards;

        public SharedField Name => _name;
        public TextInput AddField => _addField;
        public BoardChip Add => _add;
        public BoardChip Edit => _edit;
        public BoardChip RemoveChip => _remove;
        public BoardChip RightChip => _right;

        public ColumnView(KanbanBoard board, Slot host, string key)
        {
            _board = board;
            Key = key;
            var parts = board.Parts;
            Slot = BoardParts.Box(host, "Column", 0f, 0f, 100f, 100f);
            _panel = SettingsUI.Panel(Slot, DashTheme.Field, DashTheme.Outline, DashTheme.RadiusCard);
            _name = new SharedField(board, BoardParts.Box(Slot, "Name", 0f, 0f, 100f, HeadHeight), parts, FontColumn, BoardLocale.NameColumn.Resolve(), strong: true, boxed: false);
            _name.Onward = () => _name.Input.Unfocus();
            _count = parts.Label(Slot, "Count", BoardParts.FontSmall, DashTheme.TextMuted, 0f, 0f, 30f, HeadHeight, TextHorizontalAlignment.Right);
            _edit = parts.Chip(Slot, BoardLocale.EditColumn, () => { _board._edit = _board._edit == Key ? string.Empty : Key; _board.Dirty(); }, 0f, 0f, 60f, 28f).With("pencil");
            _left = parts.Chip(Slot, BoardLocale.MoveLeft, () => _board.MoveColumn(Key, -1), 0f, 0f, 60f, 30f).With("back");
            _right = parts.Chip(Slot, BoardLocale.MoveRight, () => _board.MoveColumn(Key, 1), 0f, 0f, 60f, 30f).With("forward");
            _remove = parts.Chip(Slot, BoardLocale.RemoveColumn, () => _board.RemoveColumn(Key), 0f, 0f, 60f, 30f).With("trash");
            BoardChip.Group(new[] { _left, _right, _remove }, stacked: false);
            Cards = new RowStrip(Slot, 0f, 0f, 100f, 100f, CardGap, (_, slot) => new CardRow(board, slot));
            _hint = parts.Words(Slot, "Hint", BoardParts.FontSmall, DashTheme.TextDim, 0f, 0f, 100f, 160f);
            _add = parts.Chip(Slot, BoardLocale.AddCard, () => { _board._adding = Key; _board._addWords = string.Empty; _board.Dirty(); }, 0f, 0f, 100f).With("plus");
            _addBox = BoardParts.Box(Slot, "NewCard", 0f, 0f, 100f, BoardParts.Control);
            _addField = DashTextField.Attach(_addBox, parts.Regular, FontCard, string.Empty, 0);
            _addHint = SharedField.Hint(_addBox, parts.Regular, FontCard, BoardLocale.TypeCard.Resolve(), DashTextField.TextInset);
            _addField.Text.OnChanged += words => ShowSlot(_addHint.Slot, string.IsNullOrEmpty(words));
            _addField.Lines = new AddLines(this);
            _addField.EditingChanged += (_, words) => _board._addWords = words;
            _addField.FocusLost += (_, words) =>
            {
                // clicking away with words in it makes a card, same as enter
                if (_board._adding != Key || Slot.IsDestroyed)
                    return;
                _board._adding = string.Empty;
                _board._addWords = string.Empty;
                _board.AddCard(Key, words);
                _board.Dirty();
            };
        }

        private sealed class AddLines : ILineHolder
        {
            private readonly ColumnView _view;

            public AddLines(ColumnView view) => _view = view;

            public bool Leave(TextInput field, LineExit exit)
            {
                if (exit != LineExit.Enter)
                    return false;
                string words = field.Text.Value ?? string.Empty;
                if (words.Trim().Length == 0)
                {
                    field.Unfocus();
                    return true;
                }
                Clear(field);
                _view._board.AddCard(_view.Key, words);
                return true;
            }

            private void Clear(TextInput field)
            {
                field.Text.Value = string.Empty;
                field.SelectRange(0, 0);
                _view._board._addWords = string.Empty;
            }

            public bool Paste(TextInput field, string text)
            {
                string[] lines = text.Replace("\r\n", "\n").Replace('\r', '\n').Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
                if (lines.Length < 2)
                    return false;
                foreach (string line in lines)
                {
                    TickText.Read(line, out string words);
                    _view._board.AddCard(_view.Key, words);
                }
                return true;
            }
        }

        public void Drop()
        {
            _name.Drop();
            if (!Slot.IsDestroyed)
                Slot.Destroy();
        }

        public void Refresh(KanbanColumn column, float x, float top, float width, float height, int at, int count, bool hint, bool pencil)
        {
            bool write = _board.MayWrite;
            bool aimed = _board.DropColumn == Key;
            SettingsUI.Place(Slot, x, top, width, height);
            SettingsUI.SetPaint(_panel, DashTheme.Field, aimed ? DashTheme.Accent : DashTheme.Outline, aimed ? 1.5f : 1f);
            float inner = width - ColumnPad * 2f;
            float edit = _board.EditWidth(pencil);
            _edit.Place(width - ColumnPad - edit, 9f, edit, 28f);
            SettingsUI.Place(_count.Slot, width - ColumnPad - edit - 44f, 6f, 36f, HeadHeight);
            SettingsUI.Place(_name.Input.Slot, ColumnPad, 6f, inner - edit - CountRoom, HeadHeight);
            _name.Bind(column, column.Title, BoardLocale.StepNameColumn);
            _name.Let(write);

            bool open = _board._edit == Key && write;
            _edit.Paint(on: open, can: write);
            ShowSlot(_left.Slot, open);
            ShowSlot(_right.Slot, open);
            ShowSlot(_remove.Slot, open);
            float y = 6f + HeadHeight + 6f;
            if (open)
            {
                var widths = BoardChip.Split(inner, 3, 3, (i, icons) => BoardChip.Need(_board.Parts,
                    (i == 0 ? BoardLocale.MoveLeft : i == 1 ? BoardLocale.MoveRight : BoardLocale.RemoveColumn).Resolve(), icons), gap: 6f);
                _left.Place(ColumnPad, y, widths[0], 30f);
                _right.Place(ColumnPad + widths[0] + 6f, y, widths[1], 30f);
                _remove.Place(width - ColumnPad - widths[2], y, widths[2], 30f);
                _left.Paint(on: false, can: at > 0);
                _right.Paint(on: false, can: at < count - 1);
                _remove.Paint(on: false, can: count > 1, warns: true);
                y += 30f + 8f;
            }

            float foot = height - ColumnPad - BoardParts.Control;
            bool adding = _board._adding == Key && write;
            ShowSlot(_add.Slot, !adding);
            ShowSlot(_addBox, adding);
            _add.Place(ColumnPad, foot, inner, BoardParts.Control);
            SettingsUI.Place(_addBox, ColumnPad, foot, inner, BoardParts.Control);
            _add.Paint(on: false, can: write);
            if (adding && !_addField.IsFocused)
            {
                _addField.Text.Value = _board._addWords;
                _addField.Focus();
            }

            float room = foot - y - BoardParts.Gap;
            Cards.Frame(ColumnPad, y, inner, room);
            var held = _board.CardsIn(Key);
            int cards = held.Count;
            // with the scroll bar there the cards are narrower and their words may need a row more
            if (!Stack(held, inner, room))
                Stack(held, inner - RowStrip.BarRoom, float.MaxValue);
            Cards.Set(_items);
            WritingSurface.Show(_count, cards.ToString());
            ShowSlot(_hint.Slot, hint);
            if (hint)
            {
                SettingsUI.Place(_hint.Slot, ColumnPad + 2f, y + 4f, inner - 4f, 170f);
                WritingSurface.Show(_hint, (write ? BoardLocale.KanbanHint : BoardLocale.KanbanEmpty).Resolve());
            }
            if (_board._naming == Key)
            {
                _board._naming = string.Empty;
                _name.Input.Focus();
            }
        }

        private bool Stack(List<KanbanCard> cards, float width, float room)
        {
            _items.Clear();
            float height = -CardGap;
            foreach (var card in cards)
            {
                if (_board.InHand(card))
                    continue;
                float own = _board.CardHeight(card, width);
                height += own + CardGap;
                _items.Add(new StripItem(card.Key.Value, 0, own, card));
            }
            return height <= room;
        }

        public void Update()
        {
            _name.Update();
            Cards.Update();
        }
    }

    private float EditWidth(bool pencil) => MathF.Max(54f, BoardChip.Wide(Parts, BoardLocale.EditColumn.Resolve(), icon: pencil) - 4f);

    // the pencil icons go as soon as one column name needs the room, so either every column has one or none do
    private bool PencilsFit(IReadOnlyList<KanbanColumn> columns, float width)
    {
        float room = width - ColumnPad * 2f - EditWidth(pencil: true) - CountRoom - 4f;
        for (int i = _first; i < _first + _shown && i < columns.Count; i++)
        {
            if (Parts.Width(columns[i].Title.Value ?? string.Empty, FontColumn, strong: true) > room)
                return false;
        }
        return true;
    }

    private readonly Dictionary<(string Words, float Width), float> _heights = new();
    private int _measured = -1;

    private float CardHeight(KanbanCard card, float width)
    {
        if (_measured != Parts.Generation)
        {
            _measured = Parts.Generation;
            _heights.Clear();
        }
        string words = BoardWords.Title(card);
        if (!_heights.TryGetValue((words, width), out float title))
            _heights[(words, width)] = title = Parts.Height(words, FontCard, width - CardPad * 2f - 8f, most: 3, strong: true);
        return CardPad * 2f + title + (Under(card).Length > 0 ? 22f : 0f);
    }

    private static string Under(KanbanCard card)
    {
        if (HeldByOther(card) is { } other)
            return BoardLocale.IsMoving(other.UserName.Value ?? string.Empty).Resolve();
        var parts = new List<string>(3);
        var (done, all) = TickText.Count(card.Text.Value);
        if (all > 0)
            parts.Add(BoardLocale.DoneOf(done, all).Resolve());
        if (BoardDay.Say(card.Day.Value) is { Length: > 0 } day)
            parts.Add(day);
        if (card.People is { Length: > 0 } people)
            parts.Add(string.Join(", ", people));
        return string.Join("  ·  ", parts);
    }

    private static User? HeldByOther(KanbanCard card)
        => card.HeldBy.Target is { IsDestroyed: false, IsLocal: false } other ? other : null;

    private sealed class CardFace
    {
        private readonly RoundedPanel _panel;
        private readonly RoundedPanel _edge;
        private readonly Text _title;
        private readonly Text _under;

        public CardFace(KanbanBoard board, Slot slot)
        {
            _panel = SettingsUI.Panel(slot, DashTheme.Surface, DashTheme.Outline, DashTheme.RadiusControl);
            _edge = SettingsUI.Panel(SettingsUI.Child(slot, "Colour", float2.Zero, new float2(0f, 1f), new float2(5f, 8f), new float2(10f, -8f)), DashTheme.TextMuted, color.Transparent, 2.5f);
            _title = SettingsUI.Label(slot, "Title", board.Parts.Strong, FontCard, DashTheme.Text, TextHorizontalAlignment.Left,
                float2.Zero, float2.One, new float2(CardPad + 8f, CardPad), new float2(-CardPad, -CardPad));
            _title.WordWrap.Value = true;
            _title.VerticalAlignment.Value = TextVerticalAlignment.Top;
            _title.HitTarget.Value = false;
            _title.RichText.Value = false;
            _under = SettingsUI.Label(slot, "Under", board.Parts.Regular, 13f, DashTheme.TextDim, TextHorizontalAlignment.Left,
                float2.Zero, new float2(1f, 0f), new float2(CardPad + 8f, 8f), new float2(-CardPad, 26f));
            _under.HitTarget.Value = false;
            _under.RichText.Value = false;
        }

        public void Show(KanbanCard card, bool lit, bool open, bool faint)
        {
            WritingSurface.Show(_title, BoardWords.Title(card));
            string under = Under(card);
            WritingSurface.Show(_under, under);
            // a bit of spare height, a line that only just fits would turn into dots
            SettingsUI.SetOffsets(_title.RectTransform!, new float2(CardPad + 8f, under.Length > 0 ? CardPad + 20f : CardPad - 2f), new float2(-CardPad, -CardPad));
            var fill = lit ? BoardPaint.CardHover(card.Colour.Value) : BoardPaint.Card(card.Colour.Value);
            SettingsUI.SetPaint(_panel, faint ? fill.WithAlpha(0.4f) : fill, open ? DashTheme.Accent : DashTheme.Outline, open ? 1.5f : 1f);
            SettingsUI.SetFill(_edge, card.Colour.Value == BoardColour.Plain ? color.Transparent : BoardPaint.Hue(card.Colour.Value));
            ListingStyle.SetTextColor(_title, faint ? DashTheme.TextMuted : DashTheme.Text);
            ListingStyle.SetTextColor(_under, faint ? DashTheme.Accent : DashTheme.TextDim);
        }
    }

    internal sealed class CardRow : StripRow
    {
        private readonly KanbanBoard _board;
        private readonly CardFace _face;
        private readonly PointerElement _press;
        private bool _hovered;
        private float2 _from;

        public CardRow(KanbanBoard board, Slot slot)
        {
            _board = board;
            _face = new CardFace(board, slot);
            _press = slot.AttachComponent<PointerElement>();
            _press.HoverEntered += _ => { _hovered = true; Paint(); };
            _press.HoverExited += _ => { _hovered = false; Paint(); };
            _press.Pressed += context => _from = context.LocalPoint;
            _press.Dragged += context =>
            {
                // switching it off mid press makes the canvas hand that press to the catcher lying over it
                if (Item is KanbanCard card && (context.LocalPoint - _from).Length > PointerElement.DragPassThreshold && _board.Pick(card, this, context, _from))
                    _press.Interactable.Value = false;
            };
            _press.Submitted += _ => { if (Item is KanbanCard card) _board.OpenCard(card.Key.Value); };
        }

        public override void Show()
        {
            // off while its press is on the way to the catcher, see KanbanBoard.Pick
            ListingStyle.SetInteractable(_press, !ReferenceEquals(Item, _board._card));
            Paint();
        }

        private void Paint()
        {
            if (Item is KanbanCard card)
                _face.Show(card, _hovered, card.Key.Value == _board._open, faint: HeldByOther(card) != null);
        }

        public override void Away() => _hovered = false;
    }
}
