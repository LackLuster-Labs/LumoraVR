// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using Helio.UI;
using Lumora.Core.Localization;
using Lumora.Core.Math;

namespace Lumora.Core.Components.UI.Boards;

// only whole columns show, the rest are a page further. the page, the open card and every scroll are local - xlinka
[ComponentCategory("UI/Boards")]
public sealed partial class KanbanBoard : WritingSurface, IEntryPageHost
{
    internal const double Step = 1024.0;

    private const float LeastColumn = 236f;
    private const float WidestColumn = 420f;
    private const float WideFrom = 880f;
    private const float PageWidth = 380f;
    private const float PagerHeight = 34f;

    private readonly List<PageAction> _actions = new();
    private readonly List<(string Key, string Name)> _places = new();
    private readonly List<KanbanColumn> _columns = new();
    private readonly Dictionary<string, ColumnView> _views = new(StringComparer.Ordinal);
    private readonly List<string> _gone = new();
    private Slot? _area;
    private EntryPage? _page;
    private Slot? _pageBack;
    private BoardChip? _back, _next;
    private Text? _pager;
    private float2 _size;
    private bool _wide = true;
    private int _first;
    private int _shown = 1;
    private string _open = string.Empty;
    private string _edit = string.Empty;
    private string _adding = string.Empty;
    private string _addWords = string.Empty;
    private string _naming = string.Empty;
    private double _clock;
    private int _goOn = -1;
    private int _goOnTitle;

    internal override float2 StartSize => new(1160f, 700f);
    internal override float2 LeastSize => new(380f, 440f);
    protected override string StoreName => "Cards";
    protected override LocaleText KindName => BoardLocale.Kanban;

    internal string OpenKey => _open;
    internal EntryPage? Page => _page;
    internal IReadOnlyDictionary<string, ColumnView> Views => _views;

    protected override void FirstEntries()
    {
        double order = 0.0;
        foreach (var name in new[] { BoardLocale.ToDo, BoardLocale.Doing, BoardLocale.Done })
        {
            order += Step;
            double at = order;
            Make<KanbanColumn>(column =>
            {
                column.Title.Value = name.Resolve();
                column.Order.Value = at;
            });
        }
    }

    internal IReadOnlyList<KanbanColumn> Columns()
    {
        _columns.Clear();
        _columns.AddRange(All<KanbanColumn>());
        _columns.Sort((a, b) => a.Order.Value != b.Order.Value ? a.Order.Value.CompareTo(b.Order.Value) : string.CompareOrdinal(a.Key.Value, b.Key.Value));
        return _columns;
    }

    internal string ColumnOf(KanbanCard card)
        => Find<KanbanColumn>(card.Column.Value) != null ? card.Column.Value : _columns.Count > 0 ? _columns[0].Key.Value : string.Empty;

    internal List<KanbanCard> CardsIn(string column, KanbanCard? without = null)
    {
        var cards = new List<KanbanCard>();
        foreach (var card in All<KanbanCard>())
        {
            if (!ReferenceEquals(card, without) && ColumnOf(card) == column)
                cards.Add(card);
        }
        cards.Sort((a, b) => a.Order.Value != b.Order.Value ? a.Order.Value.CompareTo(b.Order.Value) : string.CompareOrdinal(a.Key.Value, b.Key.Value));
        return cards;
    }

    // order value for a card going in front of index. spread = its neighbours are too close together, the whole column has
    // to be respaced first
    private static double OrderAt(List<KanbanCard> cards, int index, out bool spread)
    {
        spread = false;
        if (cards.Count == 0)
            return Step;
        if (index <= 0)
            return cards[0].Order.Value - Step;
        if (index >= cards.Count)
            return cards[^1].Order.Value + Step;
        double above = cards[index - 1].Order.Value, below = cards[index].Order.Value;
        double middle = above + (below - above) * 0.5;
        if (middle > above && middle < below && below - above > 1e-6)
            return middle;
        spread = true;
        return index * Step + Step * 0.5;
    }

    private static int PlaceOf(KanbanCard card, List<KanbanCard> others)
    {
        int at = 0;
        while (at < others.Count && (others[at].Order.Value < card.Order.Value
            || others[at].Order.Value == card.Order.Value && string.CompareOrdinal(others[at].Key.Value, card.Key.Value) < 0))
            at++;
        return at;
    }

    internal void Put(KanbanCard card, string column, int index)
    {
        var cards = CardsIn(column, card);
        index = System.Math.Clamp(index, 0, cards.Count);
        if (ColumnOf(card) == column && PlaceOf(card, cards) == index)
            return;
        double order = OrderAt(cards, index, out bool spread);
        var touched = new List<BoardEntry> { card };
        if (spread)
            touched.AddRange(cards);
        Do(BoardLocale.StepMoveCard, touched, () =>
        {
            if (spread)
            {
                for (int i = 0; i < cards.Count; i++)
                    Set(cards[i], cards[i].Order, (i + 1) * Step);
            }
            Set(card, card.Column, column);
            Set(card, card.Order, order);
            return null;
        });
    }

    protected override void BuildFace(Slot content, float2 size)
    {
        _size = size;
        _wide = size.x >= WideFrom;
        BuildBar(content, size, (BoardLocale.AddColumn, "plus", AddColumn));
        _area = SettingsUI.Fill(content, "Columns");
        float y = size.y - BoardParts.Pad - PagerHeight;
        _back = Parts.Chip(content, BoardLocale.EarlierColumns, () => Turn(-1), BoardParts.Pad, y, 130f, PagerHeight).With("back");
        _next = Parts.Chip(content, BoardLocale.LaterColumns, () => Turn(1), BoardParts.Pad + 300f, y, 130f, PagerHeight).With("forward");
        BoardChip.Group(new[] { _back, _next }, stacked: false);
        _pager = Parts.Label(content, "Pager", BoardParts.FontSmall, DashTheme.TextDim, 0f, y, 200f, PagerHeight, TextHorizontalAlignment.Center);

        float width = _wide ? PageWidth : size.x - BoardParts.Pad * 2f;
        float left = size.x - BoardParts.Pad - width;
        float height = size.y - BarRoom - BoardParts.Pad;
        _pageBack = BoardParts.Box(content, "CardPage", left, BarRoom, width, height);
        if (_wide)
            SettingsUI.Panel(_pageBack, DashTheme.Field, DashTheme.OutlineStrong, DashTheme.RadiusCard);
        float pad = _wide ? 12f : 0f;
        _page = new EntryPage(this, Parts, this, _pageBack, pad, pad, width - pad * 2f, height - pad * 2f);
        BuildDrag(content);
    }

    protected override void DropFace()
    {
        if (_page != null)
            (_goOn, _goOnTitle) = (_page.Place, _page.Place == -2 ? _page.TitleCaret : 0);
        _page?.Drop();
        _page = null;
        EndDrag();
        foreach (var view in _views.Values)
            view.Drop();
        _views.Clear();
        base.DropFace();
    }

    protected override void LetGo()
    {
        _page?.LetGo();
        foreach (var view in _views.Values)
            view.Name.LetGo();
    }

    private void Turn(int by)
    {
        _first += by;
        Dirty();
    }

    protected override void RefreshFace()
    {
        if (_page == null || _area == null)
            return;
        RefreshBar();
        var columns = Columns();
        _places.Clear();
        foreach (var column in columns)
            _places.Add((column.Key.Value, NameOf(column)));

        var open = Find<KanbanCard>(_open);
        if (open == null)
            _open = string.Empty;
        _page.Show(open);
        _page.Refresh();
        if (_pageBack!.ActiveSelf.Value != (open != null))
            _pageBack.ActiveSelf.Value = open != null;
        bool area = _wide || open == null;
        if (_area.ActiveSelf.Value != area)
            _area.ActiveSelf.Value = area;

        LayColumns(columns, open != null);
        if (_goOn != -1)
        {
            _page.GoOn(_goOn, _goOnTitle);
            _goOn = -1;
        }
    }

    private void LayColumns(IReadOnlyList<KanbanColumn> columns, bool open)
    {
        const float between = 10f;
        float room = _size.x - BoardParts.Pad * 2f - (open && _wide ? PageWidth + BoardParts.Gap : 0f);
        _shown = System.Math.Clamp((int)((room + between) / (LeastColumn + between)), 1, System.Math.Max(1, columns.Count));
        _first = System.Math.Clamp(_first, 0, System.Math.Max(0, columns.Count - _shown));
        for (int i = 0; _naming.Length > 0 && i < columns.Count; i++)
        {
            if (columns[i].Key.Value == _naming)
                _first = System.Math.Clamp(_first, System.Math.Max(0, i - _shown + 1), i);
        }
        bool pages = columns.Count > _shown;
        float width = MathF.Min(WidestColumn, (room - between * (_shown - 1)) / _shown);
        float height = _size.y - BarRoom - BoardParts.Pad - (pages ? PagerHeight + BoardParts.Gap : 0f);

        _gone.Clear();
        _gone.AddRange(_views.Keys);
        bool empty = true;
        foreach (var _ in All<KanbanCard>())
        {
            empty = false;
            break;
        }
        bool pencils = PencilsFit(columns, width);
        for (int i = 0; i < _shown && _first + i < columns.Count; i++)
        {
            var column = columns[_first + i];
            string key = column.Key.Value;
            _gone.Remove(key);
            if (!_views.TryGetValue(key, out var view))
                _views[key] = view = new ColumnView(this, _area!, key);
            view.Refresh(column, BoardParts.Pad + i * (width + between), BarRoom, width, height, _first + i, columns.Count,
                hint: empty && _first + i == 0, pencils);
        }
        foreach (string key in _gone)
        {
            _views[key].Drop();
            _views.Remove(key);
        }

        bool bar = pages && _area!.ActiveSelf.Value;
        ShowSlot(_back!.Slot, bar);
        ShowSlot(_next!.Slot, bar);
        ShowSlot(_pager!.Slot, bar);
        if (!bar)
            return;
        string where = (_shown == 1 ? BoardLocale.ColumnOf(_first + 1, columns.Count) : BoardLocale.ColumnsOf(_first + 1, _first + _shown, columns.Count)).Resolve();
        float press = MathF.Min(150f, room * 0.3f);
        float back = MathF.Max(press, BoardChip.Wide(Parts, BoardLocale.EarlierColumns.Resolve(), icon: true));
        float next = MathF.Max(press, BoardChip.Wide(Parts, BoardLocale.LaterColumns.Resolve(), icon: true));
        if (Parts.Width(where, BoardParts.FontSmall) > room - back - next - 18f)
            back = next = press;
        float y = _size.y - BoardParts.Pad - PagerHeight;
        _back.Place(BoardParts.Pad, y, back, PagerHeight);
        _next.Place(BoardParts.Pad + room - next, y, next, PagerHeight);
        SettingsUI.Place(_pager.Slot, BoardParts.Pad + back + 8f, y, room - back - next - 16f, PagerHeight);
        _back.Paint(on: false, can: _first > 0);
        _next.Paint(on: false, can: _first + _shown < columns.Count);
        Show(_pager, where);
    }

    private static void ShowSlot(Slot slot, bool on)
    {
        if (slot.ActiveSelf.Value != on)
            slot.ActiveSelf.Value = on;
    }

    protected override void TickFace()
    {
        if (_page == null)
            return;
        TickBars();
        TickDrag();
        if (_area!.ActiveSelf.Value)
        {
            foreach (var view in _views.Values)
                view.Update();
        }
        _page.Update();
        double now = World!.Time.TotalTime;
        if (now >= _clock)
        {
            _clock = now + 15.0;
            Dirty();
        }
    }

    internal static string NameOf(KanbanColumn column)
        => string.IsNullOrWhiteSpace(column.Title.Value) ? BoardLocale.UnnamedColumn.Resolve() : column.Title.Value;

    private void AddColumn()
    {
        var columns = Columns();
        double order = columns.Count > 0 ? columns[^1].Order.Value + Step : Step;
        BoardEntry? made = null;
        Do(BoardLocale.StepNewColumn, Array.Empty<BoardEntry>(), () => made = Make<KanbanColumn>(column => column.Order.Value = order));
        if (made == null)
            return;
        _naming = made.Key.Value;
        Dirty();
    }

    internal void MoveColumn(string key, int by)
    {
        var columns = new List<KanbanColumn>(Columns());
        int at = columns.FindIndex(c => c.Key.Value == key), to = at + by;
        if (at < 0 || to < 0 || to >= columns.Count)
            return;
        var mine = columns[at];
        var other = columns[to];
        double a = mine.Order.Value, b = other.Order.Value;
        if (a == b)
            b = a + by;
        Do(BoardLocale.StepMoveColumn, new BoardEntry[] { mine, other }, () =>
        {
            Set(mine, mine.Order, b);
            Set(other, other.Order, a);
            return null;
        });
    }

    internal void RemoveColumn(string key)
    {
        var columns = new List<KanbanColumn>(Columns());
        int at = columns.FindIndex(c => c.Key.Value == key);
        if (at < 0 || columns.Count < 2)
            return;
        var column = columns[at];
        var to = columns[at + 1 < columns.Count ? at + 1 : at - 1];
        var cards = CardsIn(key);
        var there = CardsIn(to.Key.Value);
        double order = there.Count > 0 ? there[^1].Order.Value : 0.0;
        var touched = new List<BoardEntry> { column };
        touched.AddRange(cards);
        var step = Do(BoardLocale.StepRemoveColumn, touched, () =>
        {
            foreach (var card in cards)
            {
                order += Step;
                Set(card, card.Column, to.Key.Value);
                Set(card, card.Order, order);
            }
            Remove(column);
            return null;
        });
        _edit = string.Empty;
        Offer(cards.Count > 0 ? BoardLocale.ColumnGoneCards(cards.Count, NameOf(to)) : BoardLocale.ColumnGone, step);
    }

    internal void AddCard(string column, string title)
    {
        title = title.Trim();
        if (title.Length == 0)
            return;
        var cards = CardsIn(column);
        double order = cards.Count > 0 ? cards[^1].Order.Value + Step : Step;
        BoardEntry? made = null;
        Do(BoardLocale.StepNewCard, Array.Empty<BoardEntry>(), () => made = Make<KanbanCard>(card =>
        {
            card.Title.Value = title;
            card.Column.Value = column;
            card.Order.Value = order;
        }));
        if (made != null && _views.TryGetValue(column, out var view))
            view.Cards.Reveal(made.Key.Value);
    }

    internal void OpenCard(string key)
    {
        _open = _open == key ? string.Empty : key;
        Dirty();
    }

    LocaleText IEntryPageHost.TitleHint => BoardLocale.CardTitleHint;
    LocaleText IEntryPageHost.WordsHint => BoardLocale.CardWordsHint;
    LocaleText IEntryPageHost.EditStep => BoardLocale.StepEditCard;
    LocaleText IEntryPageHost.BackWords => _wide ? BoardLocale.CloseCard : BoardLocale.BackToBoard;
    string IEntryPageHost.BackIcon => _wide ? "close" : "back";
    bool IEntryPageHost.HasPeople => true;
    bool IEntryPageHost.HasPlaces => true;
    IReadOnlyList<(string Key, string Name)> IEntryPageHost.Places => _places;

    IReadOnlyList<PageAction> IEntryPageHost.Actions
    {
        get
        {
            if (_actions.Count > 0)
                return _actions;
            _actions.Add(new PageAction { Words = BoardLocale.Duplicate, Icon = "copy", Press = Copy });
            _actions.Add(new PageAction { Words = BoardLocale.CopyText, Icon = "paste", Press = CopyText, Reads = true });
            _actions.Add(new PageAction { Words = BoardLocale.DeleteCard, Icon = "trash", Press = Delete, Warns = true });
            return _actions;
        }
    }

    string IEntryPageHost.PlaceOf(WrittenEntry entry) => ColumnOf((KanbanCard)entry);

    void IEntryPageHost.MoveTo(WrittenEntry entry, string place, bool atEnd) => Put((KanbanCard)entry, place, atEnd ? int.MaxValue : 0);

    void IEntryPageHost.ClosePage()
    {
        _open = string.Empty;
        Dirty();
    }

    private void Copy(WrittenEntry entry)
    {
        var card = (KanbanCard)entry;
        var cards = CardsIn(ColumnOf(card));
        double order = OrderAt(cards, cards.IndexOf(card) + 1, out bool spread);
        if (spread)
            order = cards[^1].Order.Value + Step;
        BoardEntry? made = null;
        Do(BoardLocale.StepDuplicate, Array.Empty<BoardEntry>(), () => made = Make<KanbanCard>(copy =>
        {
            CopyOnto(card, copy);
            copy.Order.Value = order;
        }));
        if (made != null)
            _open = made.Key.Value;
    }

    private void Delete(WrittenEntry entry)
    {
        var step = Do(BoardLocale.StepDeleteCard, new[] { entry }, () => { Remove(entry); return null; });
        if (step == null)
            return;
        _open = string.Empty;
        Offer(BoardLocale.CardDeleted, step);
    }
}
