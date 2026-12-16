// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using Helio.UI;
using Helio.UI.Layout;
using Lumora.Core.Math;

namespace Lumora.Core.Components.UI.Boards;

internal readonly struct StripItem
{
    public readonly string Key;
    public readonly int Kind;
    public readonly float Height;
    public readonly object Item;

    public StripItem(string key, int kind, float height, object item)
    {
        Key = key;
        Kind = kind;
        Height = height;
        Item = item;
    }
}

// a pooled row. handlers wired in the constructor read Item when they fire, the row serves many
internal abstract class StripRow
{
    public string Key = string.Empty;
    public int Kind;
    public object? Item;
    public Slot Slot = null!;
    public RectTransform Rect = null!;

    // true while its typed in or held, the row then keeps its item and stays built even out of sight
    public virtual bool Busy => false;

    public abstract void Show();

    public virtual void Away() { }
}

// a scrolling column that only builds the rows on show and keeps each with its item by key, so a row being typed in
// stays the same row while others come and go around it. a gap can be held open for something about to land -xlinka
internal sealed class RowStrip
{
    private const float Over = 60f;

    private readonly Func<int, Slot, StripRow> _make;
    private readonly float _spacing;
    private readonly Slot _contentSlot;
    private readonly RectTransform _content;
    private readonly List<StripItem> _items = new();
    private readonly List<float> _tops = new();
    private readonly Dictionary<string, StripRow> _live = new(StringComparer.Ordinal);
    private readonly Dictionary<int, Stack<StripRow>> _spare = new();
    private readonly Dictionary<string, int> _index = new(StringComparer.Ordinal);
    private readonly List<string> _leaving = new();
    private readonly DashScrollbar _bar;
    private readonly Slot _track;
    private readonly bool _keepRoom;
    private float _x, _top, _width, _height;
    private bool _barred;
    private float _total;
    private int _gapAt = -1;
    private float _gap;
    private bool _moved = true;
    private bool _rebind = true;
    private float _shownAt = -1f;
    private RectTransform? _mark;
    private string? _reveal;

    public readonly Slot Slot;
    public readonly ScrollRect Scroll;
    public readonly RectTransform View;

    public const float BarRoom = DashScrollbar.Width + 6f;

    // keepRoom leaves the bars width clear whether it shows or not, otherwise the words wrap again every bloody time it
    // comes and goes
    public RowStrip(Slot host, float x, float top, float width, float height, float spacing, Func<int, Slot, StripRow> make, bool keepRoom = false)
    {
        _make = make;
        _spacing = spacing;
        _keepRoom = keepRoom;
        (_x, _top, _width, _height) = (x, top, width, height);
        Slot = BoardParts.Box(host, "Rows", x, top, width - (keepRoom ? BarRoom : 0f), height);
        View = SettingsUI.Rect(Slot);
        Slot.AttachComponent<Mask>();
        Scroll = Slot.AttachComponent<ScrollRect>();
        Scroll.ScrollSensitivity.Value = new float2(1f, 1f);
        Scroll.HoldsPlace = true;
        // invisible but needed, the bloody scroll never sees a drag that doesnt land on something
        Slot.AttachComponent<Image>().Tint.Value = color.Transparent;

        _contentSlot = Slot.AddSlot("Content");
        _content = _contentSlot.AttachComponent<RectTransform>();
        _content.AnchorMin.Value = new float2(0f, 1f);
        _content.AnchorMax.Value = new float2(1f, 1f);
        _content.OffsetMin.Value = new float2(0f, -32f);
        _content.OffsetMax.Value = float2.Zero;
        _contentSlot.AttachComponent<DrawBatchRoot>().ScrollContent = true;
        Scroll.Content.Target = _content;

        _track = BoardParts.Box(host, "Bar", x + width - DashScrollbar.Width, top, DashScrollbar.Width, height);
        _bar = DashScrollbar.OnRightEdge(_track, 0f, 0f, 0f);
        _bar.Bind(Scroll, View, _content);
    }

    public IReadOnlyList<StripItem> Items => _items;

    public int LiveRows => _live.Count;

    public float ContentHeight => _total;

    public void Set(List<StripItem> items)
    {
        _items.Clear();
        _items.AddRange(items);
        _index.Clear();
        for (int i = 0; i < _items.Count; i++)
            _index[_items[i].Key] = i;
        Stack();
        _rebind = true;
    }

    // holds height open in front of row at, -1 closes the gap
    public void OpenGap(int at, float height)
    {
        if (at == _gapAt && (at < 0 || MathF.Abs(height - _gap) < 0.5f))
            return;
        _gapAt = at;
        _gap = height;
        Stack();
        if (at < 0)
        {
            if (_mark != null)
                _mark.Slot.ActiveSelf.Value = false;
            return;
        }
        if (_mark == null)
        {
            var slot = _contentSlot.AddSlot("Gap");
            _mark = slot.AttachComponent<RectTransform>();
            _mark.AnchorMin.Value = new float2(0f, 1f);
            _mark.AnchorMax.Value = new float2(1f, 1f);
            slot.AttachComponent<DrawBatchRoot>();
            SettingsUI.Panel(slot, DashTheme.AccentSoft, DashTheme.Accent, DashTheme.RadiusControl);
        }
        float top = _tops[System.Math.Min(at, _tops.Count - 1)] - _gap - _spacing;
        SettingsUI.SetOffsets(_mark, new float2(0f, -(top + _gap)), new float2(0f, -top));
        _mark.Slot.ActiveSelf.Value = true;
    }

    private void Stack()
    {
        _tops.Clear();
        float y = 0f;
        for (int i = 0; i <= _items.Count; i++)
        {
            if (i == _gapAt)
                y += _gap + _spacing;
            _tops.Add(y);
            if (i < _items.Count)
                y += _items[i].Height + _spacing;
        }
        _total = MathF.Max(0f, y - _spacing);
        _moved = true;
        // the open gap doesnt count, a scroll bar popping up mid drag makes every row narrower and thats annoying as shit
        bool barred = _total - (_gapAt >= 0 ? _gap + _spacing : 0f) > _height + 0.5f;
        if (barred == _barred)
            return;
        _barred = barred;
        Place();
    }

    public void Frame(float x, float top, float width, float height)
    {
        if (MathF.Abs(height - _height) > 0.5f)
            _moved = true;
        (_x, _top, _width, _height) = (x, top, width, height);
        Place();
    }

    private void Place()
    {
        SettingsUI.Place(Slot, _x, _top, _width - (_keepRoom || _barred ? BarRoom : 0f), _height);
        SettingsUI.Place(_track, _x + _width - DashScrollbar.Width, _top, DashScrollbar.Width, _height);
    }

    public StripRow? RowOf(string key) => _live.TryGetValue(key, out var row) ? row : null;

    public int IndexOf(string key) => _index.TryGetValue(key, out int at) ? at : -1;

    public float TopOf(int index) => _tops[System.Math.Clamp(index, 0, _tops.Count - 1)];

    public void Reveal(string key) => _reveal = key;

    public void ToTop() => Scroll.AbsolutePosition = float2.Zero;

    public void ScrollBy(float units)
    {
        float most = MathF.Max(0f, _total - _height);
        Scroll.AbsolutePosition = new float2(0f, System.Math.Clamp(Scroll.AbsolutePosition.y + units, 0f, most));
    }

    // point is in the canvas space of the rows parent
    public int PlaceAt(in float2 seen)
    {
        var view = View.ArrangedRect;
        float y = view.yMax - seen.y + Scroll.AbsolutePosition.y;
        for (int i = 0; i < _items.Count; i++)
        {
            float top = _tops[i] - (_gapAt >= 0 && i >= _gapAt ? _gap + _spacing : 0f);
            if (y < top + _items[i].Height * 0.5f)
                return i;
        }
        return _items.Count;
    }

    public void Update()
    {
        float pinned = MathF.Max(_total, 32f);
        if (MathF.Abs(_content.OffsetMin.Value.y + pinned) > 0.01f)
            _content.OffsetMin.Value = new float2(0f, -pinned);
        Scroll.SetContentExtent(pinned);

        if (_reveal != null && _index.TryGetValue(_reveal, out int wanted))
        {
            float at = Scroll.AbsolutePosition.y, top = _tops[wanted], end = top + _items[wanted].Height;
            float most = MathF.Max(0f, _total - _height);
            if (Scroll.ScrollRange.y >= most - 1f || most <= 0f)
            {
                if (end > at + _height)
                    at = end - _height;
                if (top < at)
                    at = top;
                Scroll.AbsolutePosition = new float2(0f, System.Math.Clamp(at, 0f, most));
                _reveal = null;
            }
        }

        float y = Scroll.AbsolutePosition.y;
        if (!_moved && !_rebind && MathF.Abs(y - _shownAt) < 0.01f)
        {
            _bar.Refresh();
            return;
        }
        _shownAt = y;

        int first = First(y - Over), last = first;
        while (last < _items.Count && _tops[last] <= y + _height + Over)
            last++;

        _leaving.Clear();
        foreach (var (key, row) in _live)
        {
            bool known = _index.TryGetValue(key, out int at);
            if (!known || _items[at].Kind != row.Kind || (at < first || at >= last) && !row.Busy)
                _leaving.Add(key);
        }
        foreach (string key in _leaving)
            PutAway(key);

        foreach (var (key, row) in _live)
        {
            int at = _index[key];
            Place(row, at);
            if (_rebind)
                Bind(row, at);
        }
        for (int i = first; i < last; i++)
        {
            var item = _items[i];
            if (_live.ContainsKey(item.Key))
                continue;
            var row = Take(item.Kind);
            _live[item.Key] = row;
            Place(row, i);
            Bind(row, i);
            if (!row.Slot.ActiveSelf.Value)
                row.Slot.ActiveSelf.Value = true;
        }
        _moved = _rebind = false;
        _bar.Refresh();
    }

    private int First(float y)
    {
        int low = 0, high = System.Math.Max(0, _items.Count - 1);
        while (low < high)
        {
            int mid = (low + high + 1) >> 1;
            if (_tops[mid] <= y)
                low = mid;
            else
                high = mid - 1;
        }
        return _items.Count == 0 ? 0 : low;
    }

    private void Place(StripRow row, int at)
        => SettingsUI.SetOffsets(row.Rect, new float2(0f, -(_tops[at] + _items[at].Height)), new float2(0f, -_tops[at]));

    private void Bind(StripRow row, int at)
    {
        row.Key = _items[at].Key;
        row.Item = _items[at].Item;
        row.Show();
    }

    private StripRow Take(int kind)
    {
        if (_spare.TryGetValue(kind, out var spare) && spare.Count > 0)
            return spare.Pop();
        var slot = _contentSlot.AddSlot("Row");
        var rect = slot.AttachComponent<RectTransform>();
        rect.AnchorMin.Value = new float2(0f, 1f);
        rect.AnchorMax.Value = new float2(1f, 1f);
        rect.OffsetMin.Value = rect.OffsetMax.Value = float2.Zero;
        slot.AttachComponent<DrawBatchRoot>();
        var row = _make(kind, slot);
        row.Kind = kind;
        row.Slot = slot;
        row.Rect = rect;
        return row;
    }

    private void PutAway(string key)
    {
        if (!_live.Remove(key, out var row))
            return;
        row.Away();
        row.Item = null;
        row.Key = string.Empty;
        row.Slot.ActiveSelf.Value = false;
        if (!_spare.TryGetValue(row.Kind, out var spare))
            _spare[row.Kind] = spare = new Stack<StripRow>();
        spare.Push(row);
    }
}
