// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using Helio.UI;
using Helio.UI.Listing;
using Lumora.Core.Localization;
using Lumora.Core.Math;

namespace Lumora.Core.Components.UI;

// only the rows in view and one past them have cards, so a long list costs no more than its first screen
internal sealed class QuickWorldGrid
{
    public const float Gap = 12f;
    private const float CardMin = 178f;
    private const float CardMinNarrow = 148f;
    private const float NarrowUnder = 480f;
    private const int MostColumns = 8;
    private const float TailHeight = 30f;
    private const float BarScale = 0.5f;
    private const float BarGap = 5f;
    // a hover rim sticks out half a unit past its card
    private const float Rim = 1f;

    private sealed class Cell
    {
        public QuickWorldCard Card = null!;
        public int Index = -1;
    }

    public readonly Slot Slot;
    private readonly Dashboard _dash;
    private readonly QuickWorldFeed _feed;
    private readonly Func<QuickWorldEntry, string> _line;
    private readonly Action<QuickWorldEntry> _open;
    private readonly Action? _nearEnd;
    private readonly Func<QuickWorldEntry, WorldCardAct?>? _act;
    private readonly Slot _viewport;
    private readonly ScrollRect _scroll;
    private readonly Slot _content;
    private readonly RectTransform _contentRect;
    private readonly DashScrollbar _bar;
    private readonly Text _tail;
    private readonly Slot _note;
    private readonly Image _noteGlyph;
    private readonly Text _noteText;
    private readonly Slot _noteButton;
    private readonly RoundedPanel _noteButtonPlate;
    private readonly Text _noteButtonText;
    private readonly List<Cell> _cells = new();
    private IReadOnlyList<QuickWorldEntry> _entries = Array.Empty<QuickWorldEntry>();
    private Action? _noteAction;
    private string? _pickedKey;
    private bool _more;
    private float _width;
    private float _height;
    private int _columns = 4;
    private float _cardWidth = 212f;
    private float _cardHeight = 166f;
    private int _firstRow = -1;
    private int _lastRow = -1;
    private float? _holdAt;

    public int Columns => _columns;
    public float CardWidth => _cardWidth;
    public float CardHeight => _cardHeight;
    public int LiveCards => _cells.FindAll(c => c.Index >= 0).Count;
    public int BuiltCards => _cells.Count;
    public IReadOnlyList<QuickWorldEntry> Entries => _entries;
    public ScrollRect Scroll => _scroll;
    public string NoteShown => _note.ActiveSelf.Value ? _noteText.Content.Value : string.Empty;
    public Slot NoteButton => _noteButton;

    // line = the text under a cards name, nearEnd runs when the last row comes into view
    public QuickWorldGrid(Dashboard dash, Slot host, QuickWorldFeed feed, Func<QuickWorldEntry, string> line,
        Action<QuickWorldEntry> open, Action? nearEnd = null, Func<QuickWorldEntry, WorldCardAct?>? act = null)
    {
        _act = act;
        Slot = host;
        _dash = dash;
        _feed = feed;
        _line = line;
        _open = open;
        _nearEnd = nearEnd;
        _viewport = SettingsUI.Fill(host, "Viewport", -Rim, 0f, -Rim, 0f);
        _viewport.AttachComponent<Mask>().ShowShape.Value = false;
        _scroll = _viewport.AttachComponent<ScrollRect>();
        _scroll.ScrollSensitivity.Value = new float2(1f, 1f);
        // so a drag that starts on a card scrolls the list and never opens the world under it - xlinka
        _scroll.RowsActOnRelease.Value = true;
        _scroll.HoldsPlace = true;
        _content = SettingsUI.Child(_viewport, "Cards", new float2(0f, 1f), new float2(1f, 1f), new float2(0f, -200f), float2.Zero);
        _contentRect = SettingsUI.Rect(_content);
        if (Canvas.ScrollRenderOffset)
            _content.AttachComponent<DrawBatchRoot>().ScrollContent = true;
        _scroll.Content.Target = _contentRect;
        _scroll.ScrollChanged += (_, _) => Fill(rebind: false);
        // sits in the page margin so the cards keep the full width
        _bar = DashScrollbar.OnRightEdge(host, -(BarGap + DashScrollbar.Width * BarScale), 0f, act == null ? 8f : DashWindow.GripSize, BarScale);
        _bar.Bind(_scroll, SettingsUI.Rect(_viewport), _contentRect, () => Slot.GetComponentInParents<Canvas>()?.MarkLayoutDirty());

        _tail = SettingsUI.Label(_content, "Tail", dash.Font.Target, 12.5f, DashTheme.TextMuted, TextHorizontalAlignment.Center,
            new float2(0f, 0f), new float2(1f, 0f), float2.Zero, new float2(0f, TailHeight));
        _tail.HitTarget.Value = false;
        LocaleTextRegistry.Bind(_tail, QuickWorldLocale.Loading);
        _tail.Slot.ActiveSelf.Value = false;

        _note = SettingsUI.Child(host, "Note", new float2(0f, 0.5f), new float2(1f, 0.5f), new float2(0f, -50f), new float2(0f, 90f));
        _note.AttachComponent<DrawBatchRoot>();
        var glyph = SettingsUI.Child(_note, "Glyph", new float2(0.5f, 1f), new float2(0.5f, 1f), new float2(-14f, -28f), new float2(14f, 0f));
        _noteGlyph = glyph.AttachComponent<Image>();
        _noteGlyph.PreserveAspect.Value = true;
        _noteGlyph.HitTarget.Value = false;
        _noteGlyph.Tint.Value = DashTheme.TextMuted;
        _noteText = SettingsUI.Label(_note, "Text", dash.Font.Target, 14f, DashTheme.TextDim, TextHorizontalAlignment.Center,
            new float2(0f, 1f), new float2(1f, 1f), new float2(10f, -78f), new float2(-10f, -40f));
        _noteText.WordWrap.Value = true;
        _noteText.VerticalAlignment.Value = TextVerticalAlignment.Top;
        _noteText.HitTarget.Value = false;
        _noteButton = SettingsUI.Child(_note, "Button", new float2(0.5f, 1f), new float2(0.5f, 1f), new float2(-80f, -114f), new float2(80f, -82f));
        _noteButton.AttachComponent<DrawBatchRoot>();
        _noteButtonPlate = SettingsUI.Panel(_noteButton, DashTheme.Surface, BigPaint.CardRim, DashTheme.RadiusControl);
        _noteButtonText = SettingsUI.FillLabel(_noteButton, "Text", dash.FontSemibold.Target ?? dash.Font.Target, DashTheme.FontSmall, DashTheme.Text,
            TextHorizontalAlignment.Center).Shrinks();
        _noteButtonText.HitTarget.Value = false;
        var button = _noteButton.AttachComponent<RoundedButton>();
        button.CornerRadius.Value = DashTheme.RadiusControl;
        button.Clicked += (_, _) => _noteAction?.Invoke();
        button.HoverEntered += _ => SettingsUI.SetFill(_noteButtonPlate, DashTheme.SurfaceHover);
        button.HoverExited += _ => SettingsUI.SetFill(_noteButtonPlate, DashTheme.Surface);
        _note.ActiveSelf.Value = false;
    }

    public float Place
    {
        get => _holdAt ?? _scroll.AbsolutePosition.y;
        // applied by the next Set, the rows here can still belong to another list - xlinka
        set => _holdAt = value;
    }

    public string? PickedKey
    {
        get => _pickedKey;
        set
        {
            _pickedKey = value;
            foreach (var cell in _cells)
            {
                if (cell.Index >= 0)
                    cell.Card.SetPicked(cell.Card.Entry?.Key == value && value != null);
            }
        }
    }

    public QuickWorldCard? CardOf(string key)
    {
        foreach (var cell in _cells)
        {
            if (cell.Index >= 0 && cell.Card.Entry?.Key == key)
                return cell.Card;
        }
        return null;
    }

    public List<QuickWorldCard> CardsInOrder()
    {
        var live = _cells.FindAll(c => c.Index >= 0);
        live.Sort(static (a, b) => a.Index.CompareTo(b.Index));
        return live.ConvertAll(c => c.Card);
    }

    public void Set(IReadOnlyList<QuickWorldEntry> entries, bool more)
    {
        _entries = entries;
        _more = more;
        Pin();
        Settle();
        Fill(rebind: true);
    }

    // null hides the line
    public void Say(string? text, string icon = "worlds", string? button = null, Action? press = null)
    {
        bool said = !string.IsNullOrEmpty(text);
        ListingStyle.SetActive(_note, said);
        if (!said)
            return;
        ListingStyle.SetText(_noteText, text!);
        var texture = _dash.IconProvider(icon);
        if (!ReferenceEquals(_noteGlyph.Texture.Target, texture))
            _noteGlyph.Texture.Target = texture;
        _noteAction = press;
        ListingStyle.SetActive(_noteButton, button != null && press != null);
        if (button != null)
            ListingStyle.SetText(_noteButtonText, button);
    }

    public void Layout(float width, float height)
    {
        if (width <= 1f || height <= 1f || (MathF.Abs(width - _width) < 0.5f && MathF.Abs(height - _height) < 0.5f))
            return;
        _width = width;
        _height = height;
        float least = width < NarrowUnder ? CardMinNarrow : CardMin;
        _columns = System.Math.Clamp((int)((width + Gap) / (least + Gap)), 1, MostColumns);
        _cardWidth = (width - Gap * (_columns - 1)) / _columns;
        _cardHeight = QuickWorldCard.HeightFor(_cardWidth);
        Pin();
        Settle();
        foreach (var cell in _cells)
            cell.Index = -1;
        Fill(rebind: true);
    }

    private int Rows => (_entries.Count + _columns - 1) / _columns;

    private float Stride => _cardHeight + Gap;

    private void Pin()
    {
        int rows = Rows;
        bool tail = _more && rows > 0;
        float height = MathF.Max(1f, rows * Stride - Gap + Rim * 2f + (tail ? TailHeight + 4f : 0f) + 8f);
        SettingsUI.SetOffsets(_contentRect, new float2(0f, -height), float2.Zero);
        _scroll.SetContentExtent(height);
        ListingStyle.SetActive(_tail.Slot, tail);
        _bar.Refresh();
    }

    // the scroll only takes a position once its rects are laid out - xlinka
    private void Settle()
    {
        if (_holdAt is not { } at || _height <= 1f)
            return;
        if (at > 0f && _scroll.ScrollRange.y <= 0f && Rows * Stride > _height)
            return;
        _holdAt = null;
        _scroll.AbsolutePosition = new float2(0f, at);
    }

    // call a few times a second while shown, a held Place and late pictures only go in here
    public void Refresh()
    {
        Settle();
        _bar.Refresh();
        foreach (var cell in _cells)
        {
            if (cell.Index >= 0)
                cell.Card.RefreshPicture();
        }
    }

    private void Fill(bool rebind)
    {
        if (_height <= 1f)
            return;
        int rows = Rows;
        float top = _holdAt ?? _scroll.AbsolutePosition.y;
        int first = System.Math.Max(0, (int)(top / Stride) - 1);
        int last = System.Math.Min(rows - 1, (int)((top + _height) / Stride) + 1);
        if (!rebind && first == _firstRow && last == _lastRow)
            return;
        _firstRow = first;
        _lastRow = last;
        int from = first * _columns;
        int to = System.Math.Min(_entries.Count, (last + 1) * _columns);

        foreach (var cell in _cells)
        {
            if (cell.Index >= 0 && (cell.Index < from || cell.Index >= to))
                cell.Index = -1;
        }
        for (int i = from; i < to; i++)
        {
            var cell = _cells.Find(c => c.Index == i);
            if (cell == null)
            {
                cell = _cells.Find(c => c.Index < 0) ?? Make();
                cell.Index = i;
                Lay(cell);
            }
            else if (!rebind)
                continue;
            else
                Lay(cell);
            var entry = _entries[i];
            cell.Card.Bind(entry, _feed, _line(entry));
            cell.Card.SetPicked(_pickedKey != null && entry.Key == _pickedKey);
        }
        foreach (var cell in _cells)
            ListingStyle.SetActive(cell.Card.Slot, cell.Index >= 0);
        if (_more && last >= rows - 2)
            _nearEnd?.Invoke();
    }

    private Cell Make()
    {
        var slot = SettingsUI.Child(_content, "Card" + _cells.Count, new float2(0f, 1f), new float2(0f, 1f), float2.Zero, float2.Zero);
        var cell = new Cell { Card = new QuickWorldCard(_dash, slot, _open, _act) };
        _cells.Add(cell);
        return cell;
    }

    private void Lay(Cell cell)
        => SettingsUI.Place(cell.Card.Slot, Rim + cell.Index % _columns * (_cardWidth + Gap), Rim + cell.Index / _columns * Stride, _cardWidth, _cardHeight);
}
