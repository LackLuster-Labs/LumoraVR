// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using Helio.UI;
using Lumora.Core.Localization;
using Lumora.Core.Math;

namespace Lumora.Core.Components.UI.Boards;

// one field per line but it has to type like one text, enter makes a line, backspace takes one away and the arrows
// walk through - xlinka
internal sealed class LineSheet : ILineHolder
{
    private const float LineGap = 4f;
    private const float LeastLine = 28f;
    private const float BoxSize = 24f;
    private const float BoxRoom = 34f;
    private const float LineTop = 2f;

    private enum Landing
    {
        At,
        FirstRow,
        LastRow,
    }

    private readonly WritingSurface _surface;
    private readonly BoardParts _parts;
    private readonly SharedText _shared;
    private readonly RowStrip _strip;
    private readonly float _width;
    private readonly List<string> _lines = new();
    private readonly List<int> _ids = new();
    private readonly List<StripItem> _items = new();
    private int _next;
    private bool _hideDone;
    private bool _write;
    private bool _laid;
    private int _generation = -1;
    private (int Id, Landing Landing, int Caret, float X)? _focus;
    private readonly Dictionary<(string Words, bool Box), (float Height, float Words, float Box)> _heights = new();

    public LineSheet(WritingSurface surface, BoardParts parts, Slot host, float x, float top, float width, float height)
    {
        _surface = surface;
        _parts = parts;
        _width = width - RowStrip.BarRoom;
        _shared = new SharedText(surface, Moved);
        _strip = new RowStrip(host, x, top, width, height, LineGap, (_, slot) => new Row(this, slot), keepRoom: true);
        // submitted fires for a press below the last line, carry on typing at the end
        _strip.Scroll.Submitted += _ => FocusEnd();
        Read(string.Empty);
    }

    public RowStrip Strip => _strip;

    public string Hint { get; set; } = string.Empty;

    // fired when the caret goes up out of the first line
    public Action? Before;

    public int Done { get; private set; }

    public bool Focused => Writing != null;

    private Row? Writing
    {
        get
        {
            foreach (int id in _ids)
            {
                if (_strip.RowOf(KeyOf(id)) is Row { Busy: true } row)
                    return row;
            }
            return null;
        }
    }

    public bool HideDone
    {
        get => _hideDone;
        set
        {
            _hideDone = value;
            _laid = false;
        }
    }

    public void Bind(BoardEntry? entry, Sync<string>? field, LocaleText step)
    {
        _shared.Bind(entry, field, step);
        Read(_shared.Shown);
        _focus = null;
        _strip.ToTop();
    }

    public void Swap(BoardEntry entry, Sync<string> field) => _shared.Swap(entry, field);

    public void Let(bool write)
    {
        if (_write == write)
            return;
        _write = write;
        _laid = false;
    }

    public void LetGo() => _shared.Unbind();

    public void Drop()
    {
        _shared.Flush();
        _shared.Unbind();
    }

    public void Update()
    {
        _shared.Update();
        if (_generation != _parts.Generation)
        {
            _generation = _parts.Generation;
            _heights.Clear();
            _laid = false;
        }
        if (!_laid)
            Lay();
        _strip.Update();
        if (_focus is { } want && _strip.RowOf(KeyOf(want.Id)) is Row row)
        {
            _focus = null;
            row.Take(want.Landing == Landing.At ? want.Caret : row.IndexAt(want.X, want.Landing == Landing.FirstRow));
        }
    }

    private static string KeyOf(int id) => "l" + id;

    private int IndexOf(Row row) => int.TryParse(row.Key.AsSpan(1), out int id) ? _ids.IndexOf(id) : -1;

    private void Read(string text)
    {
        _lines.Clear();
        _lines.AddRange(TickText.Lines(text));
        _ids.Clear();
        for (int i = 0; i < _lines.Count; i++)
            _ids.Add(_next++);
        _laid = false;
    }

    private bool Hidden(int at) => _hideDone && TickText.Read(_lines[at], out _) == TickKind.Done;

    private void Lay()
    {
        _laid = true;
        _items.Clear();
        Done = 0;
        for (int i = 0; i < _lines.Count; i++)
        {
            var kind = TickText.Read(_lines[i], out string words);
            if (kind == TickKind.Done)
                Done++;
            if (Hidden(i))
                continue;
            _items.Add(new StripItem(KeyOf(_ids[i]), 0, RoomOf(words, kind != TickKind.None).Height, _lines[i]));
        }
        _strip.Set(_items);
    }

    // Words and Box are offsets from the top of the line, both centred on the first row of the words
    private (float Height, float Words, float Box) RoomOf(string words, bool box)
    {
        if (_heights.TryGetValue((words, box), out var kept))
            return kept;
        if (_heights.Count > 4000)
            _heights.Clear();
        float room = _width - (box ? BoxRoom : 0f) - 4f;
        float first = _parts.FirstLine(words, BoardParts.FontNote, room);
        float middle = LineTop + MathF.Max(first, BoxSize) * 0.5f;
        float top = middle - first * 0.5f;
        kept = (MathF.Max(LeastLine, _parts.Height(words, BoardParts.FontNote, room) + top * 2f), top, middle - BoxSize * 0.5f);
        _heights[(words, box)] = kept;
        return kept;
    }

    private void Say()
    {
        _laid = false;
        _shared.Type(string.Join('\n', _lines));
    }

    // an undo step of its own, kept apart from the typing around it
    private void SayOnce()
    {
        _shared.NewSession();
        Say();
        _shared.NewSession();
    }

    private void Moved(string old, string now)
    {
        var row = Writing;
        int at = row == null ? -1 : IndexOf(row);
        int caret = -1, anchor = -1;
        if (at >= 0)
        {
            int start = StartOf(at) + _lines[at].Length - row!.Words.Length;
            caret = TextMerge.Follow(old, now, start + row.Input.CaretIndex);
            anchor = row.Input.SelectionAnchor is >= 0 and var from ? TextMerge.Follow(old, now, start + from) : caret;
        }

        var lines = TickText.Lines(now);
        int head = 0, tail = 0, most = System.Math.Min(lines.Length, _lines.Count);
        while (head < most && lines[head] == _lines[head])
            head++;
        while (tail < most - head && lines[^(tail + 1)] == _lines[^(tail + 1)])
            tail++;
        var ids = new List<int>(lines.Length);
        for (int i = 0; i < lines.Length; i++)
        {
            ids.Add(i < head ? _ids[i]
                : i >= lines.Length - tail ? _ids[_lines.Count - (lines.Length - i)]
                : i < _lines.Count - tail ? _ids[i] : _next++);
        }
        int mine = at >= 0 ? _ids[at] : -1;
        _lines.Clear();
        _lines.AddRange(lines);
        _ids.Clear();
        _ids.AddRange(ids);

        if (caret >= 0)
        {
            // find the line with the caret first, it has to keep its field even when the text around it moved
            int line = 0, start = 0;
            while (line < _lines.Count - 1 && start + _lines[line].Length < caret)
                start += _lines[line++].Length + 1;
            int had = _ids.IndexOf(mine);
            if (had != line)
            {
                if (had >= 0)
                    _ids[had] = _next++;
                _ids[line] = mine;
            }
            TickText.Read(_lines[line], out string words);
            start += _lines[line].Length - words.Length;
            row!.Retype(words, System.Math.Max(0, anchor - start), System.Math.Max(0, caret - start));
        }
        _laid = false;
    }

    private int StartOf(int line)
    {
        int start = 0;
        for (int i = 0; i < line; i++)
            start += _lines[i].Length + 1;
        return start;
    }

    private void Typed(Row row, string value)
    {
        int at = IndexOf(row);
        if (at < 0)
            return;
        var kind = TickText.Read(_lines[at], out _);
        if (kind == TickKind.None && TickText.Typed(value, out var made, out string words))
        {
            int caret = System.Math.Max(0, row.Input.CaretIndex - (value.Length - words.Length));
            _lines[at] = TickText.Write(made, words);
            Say();
            row.Retype(words, caret, caret);
            return;
        }
        _lines[at] = TickText.Write(kind, value);
        Say();
    }

    private void Tick(Row row)
    {
        int at = IndexOf(row);
        if (at < 0 || !_write)
            return;
        var kind = TickText.Read(_lines[at], out string words);
        _lines[at] = TickText.Write(kind == TickKind.Done ? TickKind.Open : TickKind.Done, words);
        SayOnce();
    }

    public void ToggleTick()
    {
        if (!_write)
            return;
        var row = Writing;
        int at = row == null ? -1 : IndexOf(row);
        if (at >= 0)
        {
            int caret = row!.Input.CaretIndex;
            var kind = TickText.Read(_lines[at], out string words);
            _lines[at] = TickText.Write(kind == TickKind.None ? TickKind.Open : TickKind.None, words);
            SayOnce();
            Go(_ids[at], Landing.At, caret);
            return;
        }
        int last = _lines.Count - 1;
        if (TickText.Read(_lines[last], out string rest) == TickKind.None && rest.Length == 0)
            _lines[last] = TickText.Write(TickKind.Open, string.Empty);
        else
        {
            _lines.Add(TickText.Write(TickKind.Open, string.Empty));
            _ids.Add(_next++);
            last++;
        }
        SayOnce();
        Go(_ids[last], Landing.At, 0);
    }

    public void FocusEnd()
    {
        if (!_write)
            return;
        for (int i = _lines.Count - 1; i >= 0; i--)
        {
            if (Hidden(i))
                continue;
            Go(_ids[i], Landing.At, int.MaxValue);
            return;
        }
        // every line is ticked off and hidden so theres nothing to focus, give it an empty one
        _lines.Add(string.Empty);
        _ids.Add(_next++);
        Say();
        Go(_ids[^1], Landing.At, 0);
    }

    // caret in the whole text, so typing carries on there after the board is laid out again. -1 = nothing focused
    public int Place => Writing is { } row && IndexOf(row) is >= 0 and var at
        ? StartOf(at) + _lines[at].Length - row.Words.Length + row.Input.CaretIndex : -1;

    public void FocusAt(int place)
    {
        int line = 0, start = 0;
        while (line < _lines.Count - 1 && start + _lines[line].Length < place)
            start += _lines[line++].Length + 1;
        TickText.Read(_lines[line], out string words);
        Go(_ids[line], Landing.At, System.Math.Max(0, place - start - (_lines[line].Length - words.Length)));
    }

    public void FocusStart()
    {
        int at = Beside(-1, 1);
        if (at >= 0)
            Go(_ids[at], Landing.At, 0);
    }

    private void Go(int id, Landing landing, int caret = 0, float x = 0f)
    {
        _focus = (id, landing, caret, x);
        _strip.Reveal(KeyOf(id));
        // more keys from this frame can still come and the row has to be there for them, so lay it out here and not next update
        if (!_laid)
            Lay();
        _strip.Update();
        if (_strip.RowOf(KeyOf(id)) is Row row && landing == Landing.At)
        {
            _focus = null;
            row.Take(caret);
        }
    }

    private int Beside(int at, int step)
    {
        for (int i = at + step; i >= 0 && i < _lines.Count; i += step)
        {
            if (!Hidden(i))
                return i;
        }
        return -1;
    }

    public bool Leave(TextInput field, LineExit exit)
    {
        if (Writing is not { } row || !ReferenceEquals(row.Input, field) || IndexOf(row) is not (>= 0 and var at))
            return false;
        var kind = TickText.Read(_lines[at], out string words);
        switch (exit)
        {
            case LineExit.Enter:
                {
                    if (kind != TickKind.None && words.Length == 0)
                    {
                        // enter on an empty tick box ends the list and leaves a plain line
                        _lines[at] = string.Empty;
                        Say();
                        return true;
                    }
                    int to = System.Math.Clamp(field.CaretIndex, 0, words.Length);
                    int from = field.SelectionAnchor is >= 0 and var anchor ? System.Math.Clamp(anchor, 0, words.Length) : to;
                    (from, to) = (System.Math.Min(from, to), System.Math.Max(from, to));
                    _lines[at] = TickText.Write(kind, words[..from]);
                    _lines.Insert(at + 1, TickText.Write(kind == TickKind.None ? TickKind.None : TickKind.Open, words[to..]));
                    _ids.Insert(at + 1, _next++);
                    row.Retype(words[..from], from, from);
                    Say();
                    Go(_ids[at + 1], Landing.At, 0);
                    return true;
                }
            case LineExit.Back:
                {
                    if (kind != TickKind.None)
                    {
                        _lines[at] = words;
                        Say();
                        return true;
                    }
                    int before = Beside(at, -1);
                    if (before < 0)
                        return true;
                    if (before == at - 1)
                    {
                        var above = TickText.Read(_lines[before], out string head);
                        _lines[before] = TickText.Write(above, head + words);
                        _lines.RemoveAt(at);
                        _ids.RemoveAt(at);
                        Say();
                        Go(_ids[before], Landing.At, head.Length);
                    }
                    else
                        Go(_ids[before], Landing.At, int.MaxValue);
                    return true;
                }
            case LineExit.Delete:
                {
                    if (Beside(at, 1) != at + 1)
                        return true;
                    TickText.Read(_lines[at + 1], out string tail);
                    _lines[at] = TickText.Write(kind, words + tail);
                    _lines.RemoveAt(at + 1);
                    _ids.RemoveAt(at + 1);
                    Say();
                    row.Retype(words + tail, words.Length, words.Length);
                    return true;
                }
            case LineExit.Left:
            case LineExit.Right:
                {
                    int next = Beside(at, exit == LineExit.Left ? -1 : 1);
                    if (next >= 0)
                        Go(_ids[next], Landing.At, exit == LineExit.Left ? int.MaxValue : 0);
                    return true;
                }
            default:
                {
                    bool up = exit == LineExit.Up;
                    if (row.Step(up, out float x))
                        return true;
                    int next = Beside(at, up ? -1 : 1);
                    if (next >= 0)
                        Go(_ids[next], up ? Landing.LastRow : Landing.FirstRow, 0, x);
                    else if (up)
                        Before?.Invoke();
                    return true;
                }
        }
    }

    public bool Paste(TextInput field, string text)
    {
        if (Writing is not { } row || !ReferenceEquals(row.Input, field) || IndexOf(row) is not (>= 0 and var at))
            return false;
        string[] pieces = text.Replace("\r\n", "\n").Replace('\r', '\n').Replace("\t", "    ").Split('\n');
        if (pieces.Length == 1)
            return false;
        var kind = TickText.Read(_lines[at], out string words);
        int to = System.Math.Clamp(field.CaretIndex, 0, words.Length);
        int from = field.SelectionAnchor is >= 0 and var anchor ? System.Math.Clamp(anchor, 0, words.Length) : to;
        (from, to) = (System.Math.Min(from, to), System.Math.Max(from, to));
        string end = words[to..];
        // pasted onto an empty line the list keeps its own tick boxes, pasted into a tick box every line gets one
        _lines[at] = from == 0 && kind == TickKind.None ? pieces[0] : TickText.Write(kind, words[..from] + pieces[0]);
        for (int i = 1; i < pieces.Length; i++)
        {
            string line = TickText.Read(pieces[i], out _) == TickKind.None && kind != TickKind.None
                ? TickText.Write(TickKind.Open, pieces[i]) : pieces[i];
            _lines.Insert(at + i, i == pieces.Length - 1 ? line + end : line);
            _ids.Insert(at + i, _next++);
        }
        TickText.Read(_lines[at], out string first);
        row.Retype(first, first.Length, first.Length);
        SayOnce();
        int last = at + pieces.Length - 1;
        TickText.Read(_lines[last], out string whole);
        Go(_ids[last], Landing.At, whole.Length - end.Length);
        return true;
    }

    internal static bool RightToLeft(string words)
    {
        foreach (char c in words)
        {
            if (c is >= '\u0590' and <= '\u08FF' or >= '\uFB1D' and <= '\uFDFF' or >= '\uFE70' and <= '\uFEFC')
                return true;
            if (char.IsLetter(c))
                return false;
        }
        return false;
    }

    private sealed class Row : StripRow
    {
        private readonly LineSheet _sheet;
        private readonly Slot _box;
        private readonly RectTransform _boxRect;
        private readonly RoundedPanel _boxPanel;
        private readonly Slot _mark;
        private readonly PointerElement _boxPress;
        private readonly RectTransform _fieldRect;
        private readonly Text _text;
        private readonly Text _hint;
        private int _pressed;

        public readonly TextInput Input;

        public Row(LineSheet sheet, Slot slot)
        {
            _sheet = sheet;
            _box = BoardParts.Box(slot, "Tick", 0f, 2f, BoxSize, BoxSize);
            _boxRect = SettingsUI.Rect(_box);
            _boxPanel = SettingsUI.Panel(_box, DashTheme.Field, DashTheme.TextDim, 6f);
            _boxPanel.OutlineThickness.Value = 1.5f;
            _mark = _sheet._parts.Icon(_box, "check", DashTheme.OnAccent, 15f).Slot;
            _boxPress = _box.AttachComponent<PointerElement>();
            _boxPress.HitOutset.Value = 5f;
            _boxPress.Submitted += _ => _sheet.Tick(this);

            var field = slot.AddSlot("Field");
            _fieldRect = field.AttachComponent<RectTransform>();
            _fieldRect.AnchorMin.Value = float2.Zero;
            _fieldRect.AnchorMax.Value = float2.One;
            (Input, _text) = SharedField.Field(field, sheet._parts.Regular, BoardParts.FontNote, 2f);
            _text.WordWrap.Value = true;
            _text.VerticalAlignment.Value = TextVerticalAlignment.Top;
            _hint = SharedField.Hint(field, sheet._parts.Regular, BoardParts.FontNote, string.Empty, 2f);
            _hint.VerticalAlignment.Value = TextVerticalAlignment.Top;
            Input.Lines = sheet;
            Input.EditingChanged += (_, value) => _sheet.Typed(this, value);
            Input.EditingStarted += _ => Paint();
            Input.FocusLost += (_, _) => { _sheet._shared.Flush(); _sheet._shared.NewSession(); Paint(); };
            Input.Pressed += context =>
            {
                if (!Input.IsFocused)
                    return;
                _pressed = At(context);
                Input.SelectRange(_pressed, _pressed);
            };
            Input.Dragged += context =>
            {
                if (Input.IsFocused)
                    Input.SelectRange(_pressed, At(context));
            };
        }

        public override bool Busy => Input.IsFocused;

        public string Words => Input.Text.Value ?? string.Empty;

        private int At(UIInteractionContext context) => System.Math.Max(0, _text.IndexAt(context.PointIn(_text.Slot)));

        public override void Show()
        {
            var kind = TickText.Read((string)Item!, out string words);
            bool box = kind != TickKind.None;
            if (_box.ActiveSelf.Value != box)
                _box.ActiveSelf.Value = box;
            bool mirrored = RightToLeft(words);
            float room = box ? BoxRoom : 0f;
            SettingsUI.SetOffsets(_fieldRect, new float2(mirrored ? 0f : room, 0f), new float2(mirrored ? -room : 0f, 0f));
            var corner = new float2(mirrored ? 1f : 0f, 1f);
            SettingsUI.SetAnchors(_boxRect, corner, corner);
            var at = _sheet.RoomOf(words, box);
            SettingsUI.SetOffsets(_boxRect, new float2(mirrored ? -BoxSize : 0f, -(at.Box + BoxSize)), new float2(mirrored ? 0f : BoxSize, -at.Box));
            SettingsUI.SetOffsets(_text.RectTransform!, new float2(2f, 0f), new float2(-2f, -at.Words));
            SettingsUI.SetOffsets(_hint.RectTransform!, new float2(2f, 0f), new float2(-2f, -at.Words));
            bool done = kind == TickKind.Done;
            if (_mark.ActiveSelf.Value != done)
                _mark.ActiveSelf.Value = done;
            SettingsUI.SetPaint(_boxPanel, done ? DashTheme.Accent : DashTheme.Field, done ? DashTheme.Accent : DashTheme.TextDim, 1.5f);
            Helio.UI.Listing.ListingStyle.SetInteractable(_boxPress, _sheet._write);
            if (Words != words)
                Input.Text.Value = words;
            if (Input.ReadOnly.Value == _sheet._write)
                Input.ReadOnly.Value = !_sheet._write;
            var side = mirrored ? TextHorizontalAlignment.Right : TextHorizontalAlignment.Left;
            if (_text.HorizontalAlignment.Value != side)
                _text.HorizontalAlignment.Value = side;
            Paint();
        }

        private void Paint()
        {
            bool done = Item is string line && TickText.Read(line, out _) == TickKind.Done;
            Helio.UI.Listing.ListingStyle.SetTextColor(_text, done ? DashTheme.TextMuted : DashTheme.Text);
            bool hint = _sheet._lines.Count == 1 && Words.Length == 0 && !_box.ActiveSelf.Value;
            if (_hint.Slot.ActiveSelf.Value != hint)
                _hint.Slot.ActiveSelf.Value = hint;
            if (hint)
                WritingSurface.Show(_hint, _sheet.Hint);
        }

        public void Retype(string words, int anchor, int caret)
        {
            if (Words != words)
                Input.Text.Value = words;
            if (Input.IsFocused)
                Input.SelectRange(System.Math.Min(anchor, words.Length), System.Math.Min(caret, words.Length));
        }

        public void Take(int caret)
        {
            if (Input.ReadOnly.Value)
                return;
            Input.Focus();
            int at = System.Math.Min(caret, Words.Length);
            Input.SelectRange(at, at);
        }

        // moves the caret one visual row inside a wrapped line. false = already at the edge, x is where the caret was
        public bool Step(bool up, out float x)
        {
            x = 0f;
            if (!_text.TryGetCaretPoint(Input.CaretIndex, out var point, out float line))
                return false;
            x = point.x;
            var rect = _text.RectTransform!.ArrangedRect;
            var to = new float2(point.x, point.y + (up ? line : -line));
            float top = rect.yMax, bottom = top - _text.ShapedLines * line;
            if (to.y > top || to.y < bottom)
                return false;
            int at = System.Math.Max(0, _text.IndexAt(to));
            Input.SelectRange(at, at);
            return true;
        }

        public int IndexAt(float x, bool first)
        {
            var rect = _text.RectTransform!.ArrangedRect;
            return System.Math.Max(0, _text.IndexAt(new float2(x, first ? rect.yMax - 2f : rect.yMax - System.Math.Max(1, _text.ShapedLines) * _text.LineAdvance + 2f)));
        }
    }
}
