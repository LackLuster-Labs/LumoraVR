// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using Lumora.Core;
using Lumora.Core.Localization;
using Lumora.Core.Math;

namespace Helio.UI.Listing;

// rows free-anchored on purpose, a layout controller fights the clip_offset scroll and the pinned content size and
// makes a right mess
[SingleInstancePerSlot]
[ComponentCategory("UI/Helio")]
public sealed class ListingView : Component, ILocaleLineHolder
{
    private const float PlaceEpsilon = 0.01f;
    // rows each side of the visible band. two hides a fast flick without doubling the realized set
    private const int DefaultOverscan = 2;
    private const int PageSize = 128;
    // a zero viewport collapses the window to nothing
    private const float MinViewportHeight = 32f;
    // RectTransform 100x100 default, at or below this no layout pass has touched the rect
    private const float UnlaidRectHeight = 100f;

    private sealed class RowHandle
    {
        public ListingRowTemplate Template = null!;
        public ListingRow Row = null!;
        public Slot Slot = null!;
        public RectTransform Rect = null!;
        public BorderedImage? Background;
        public CardRow? Card;
        public int Index = -1;
    }

    public ListingStyle Style { get; private set; } = new ListingStyle();
    public ListingTemplateMapper Templates { get; private set; } = new ListingTemplateMapper();
    public IListingSource? Source { get; private set; }

    public int Overscan { get; set; } = DefaultOverscan;
    public float Spacing { get; set; } = 6f;
    public float SidePadding { get; set; }
    public float EndPadding { get; set; }

    public event Action<ListingView, ListingItem>? ItemActivated;
    public event Action<ListingView, IReadOnlyList<string>>? PathChanged;

    private ScrollRect? _scroll;
    private RectTransform? _viewportRect;
    private Slot? _contentSlot;
    private RectTransform? _contentRect;

    private readonly List<string> _path = new();
    private string _search = string.Empty;
    private string _selectedKey = string.Empty;

    private readonly List<ListingItem> _items = new();
    private readonly List<ListingItem> _fetchBuffer = new();
    // _tops[i] = row i's top edge down from the content top, _tops[Extent] = total content height with no trailing spacing
    private readonly List<float> _tops = new();
    // _gaps[i] = what stands between row i and the next
    private readonly List<float> _gaps = new();

    private readonly Dictionary<int, RowHandle> _live = new();
    private readonly Dictionary<ListingRowTemplate, Stack<RowHandle>> _pool = new();
    private readonly List<RowHandle> _spare = new();

    private int _declaredTotal = -1;
    private bool _sourcePending;
    private bool _endOfData;
    private bool _itemsDirty = true;
    private bool _rebindDirty;
    private bool _offsetsChanged = true;
    private int _firstRealized;
    private int _lastRealized = -1;
    private int _pooledCount;

    public IReadOnlyList<string> Path => _path;
    public int ItemCount => _items.Count;
    public int Extent => _declaredTotal >= 0 ? _declaredTotal : _items.Count;
    public int LiveRowCount => _live.Count;
    public int PooledRowCount => _pooledCount;
    public float ContentHeight => _tops.Count == 0 ? 0f : _tops[_tops.Count - 1];
    public ScrollRect? Scroll => _scroll;
    public Slot? ContentSlot => _contentSlot;

    public string Search
    {
        get => _search;
        set
        {
            value ??= string.Empty;
            if (_search == value)
                return;
            _search = value;
            ResetToTop();
        }
    }

    public string SelectedKey
    {
        get => _selectedKey;
        set
        {
            value ??= string.Empty;
            if (_selectedKey == value)
                return;
            _selectedKey = value;
            _rebindDirty = true;
        }
    }

    // viewport, mask + scroll, and scrolled content go under host. never writes hosts rect, it keeps the metrics its
    // parent gave it
    public static ListingView Attach(Slot host, ListingStyle style, ListingTemplateMapper templates, IListingSource source)
    {
        var viewportRect = host.GetComponent<RectTransform>() ?? host.AttachComponent<RectTransform>();
        if (host.GetComponent<Mask>() == null)
            host.AttachComponent<Mask>();
        var scroll = host.GetComponent<ScrollRect>() ?? host.AttachComponent<ScrollRect>();
        scroll.ScrollSensitivity.Value = new float2(1f, 1f);
        // rows act on press like every other control, a drag that starts on a row still passes to the scroll once it
        // moves
        // lists where a stray press is costly turn RowsActOnRelease on

        var contentSlot = host.AddSlot("Content");
        var contentRect = contentSlot.AttachComponent<RectTransform>();
        contentRect.AnchorMin.Value = new float2(0f, 1f);
        contentRect.AnchorMax.Value = new float2(1f, 1f);
        contentRect.OffsetMin.Value = new float2(0f, -MinViewportHeight);
        contentRect.OffsetMax.Value = float2.Zero;
        if (Canvas.ScrollRenderOffset)
        {
            var chunk = contentSlot.AttachComponent<DrawBatchRoot>();
            chunk.ScrollContent = true;
        }
        scroll.Content.Target = contentRect;

        var view = host.GetComponent<ListingView>() ?? host.AttachComponent<ListingView>();
        view.Style = style;
        view.Templates = templates;
        view._scroll = scroll;
        view._viewportRect = viewportRect;
        view._contentSlot = contentSlot;
        view._contentRect = contentRect;
        view.Spacing = style.RowSpacing;
        view.SidePadding = style.RowPadding;
        view.SetSource(source);
        return view;
    }

    public void SetSource(IListingSource? source)
    {
        if (Source != null)
            Source.Changed -= OnSourceChanged;
        Source = source;
        if (Source != null)
            Source.Changed += OnSourceChanged;
        ResetToTop();
    }

    public override void OnDestroy()
    {
        if (Source != null)
            Source.Changed -= OnSourceChanged;
        Source = null;
        base.OnDestroy();
    }

    public void SetPath(params string[] path)
    {
        _path.Clear();
        if (path != null)
            _path.AddRange(path);
        ResetToTop();
        PathChanged?.Invoke(this, _path);
    }

    public void OpenCategory(string key)
    {
        if (string.IsNullOrEmpty(key))
            return;
        _path.Add(key);
        ResetToTop();
        PathChanged?.Invoke(this, _path);
    }

    public bool NavigateUp()
    {
        if (_path.Count == 0)
            return false;
        _path.RemoveAt(_path.Count - 1);
        ResetToTop();
        PathChanged?.Invoke(this, _path);
        return true;
    }

    public void Refresh()
    {
        _itemsDirty = true;
        _rebindDirty = true;
    }

    // value-only refresh, no structural work, re-reads every visible row's accessors
    public void RefreshValues() => _rebindDirty = true;

    public void SwapLines(Dictionary<string, string> keys)
    {
        (Source as ILocaleLineHolder)?.SwapLines(keys);
        RefreshValues();
    }

    public void ResetToTop()
    {
        _itemsDirty = true;
        _rebindDirty = true;
        _holdAt = null;
        if (_scroll != null)
            _scroll.NormalizedPosition = float2.Zero;
    }

    // waits for layout, then puts the row at the top with this much of what comes above it still in view
    public void ShowItem(string key, float above = 0f)
    {
        _showKey = key;
        _showAbove = above;
    }

    // glow is 0..1
    public void PointOut(string? key, float glow)
    {
        if (_pointedOut == key && _glow == glow)
            return;
        _pointedOut = key;
        _glow = glow;
        _rebindDirty = true;
    }

    // scrolls just far enough to show the row, but never so far that keep goes out at the top
    public void RevealItem(string key, string? keep = null)
    {
        _revealKey = key;
        _keepKey = keep;
    }

    private string? _revealKey;
    private string? _keepKey;
    private string? _pointedOut;
    private float _glow;
    private float _showAbove;

    // the scroll is kept as a share of the list, so rows coming or going anywhere in it would slide the one under the
    // pointer away. this keeps the top edge where it is through the next change
    public void HoldPlace() => _holdAt ??= _scroll?.AbsolutePosition.y;

    // back to where a list was left. after SetPath, which goes to the top
    public void ShowAt(float top) => _holdAt = top;

    private string? _showKey;
    private float? _holdAt;

    private void TakePlace(ScrollRect scroll)
    {
        // every height has to be the real one, a guessed one further down moves the share again when its row comes in
        for (int before = -1; before != _items.Count;)
        {
            before = _items.Count;
            EnsureMaterialized(Extent - 1);
        }
        RebuildOffsets();
        PinContentHeight(Pinned);
        int at = IndexOf(_showKey);
        if (at >= 0)
            scroll.AbsolutePosition = new float2(0f, MathF.Max(0f, _tops[at] - _showAbove));
        else if (_holdAt is { } held)
            scroll.AbsolutePosition = new float2(0f, held);
        int reveal = IndexOf(_revealKey), keep = IndexOf(_keepKey);
        if (reveal >= 0)
        {
            float top = _tops[reveal], bottom = top + HeightOf(reveal), room = ViewportHeight(), now = scroll.AbsolutePosition.y;
            if (keep >= 0)
                top = MathF.Min(top, _tops[keep]);
            if (bottom > now + room)
                scroll.AbsolutePosition = new float2(0f, MathF.Min(top, bottom - room));
            else if (top < now)
                scroll.AbsolutePosition = new float2(0f, top);
        }
        _showKey = null;
        _revealKey = null;
        _keepKey = null;
        _holdAt = null;
    }

    private int IndexOf(string? key)
        => key == null ? -1 : _items.FindIndex(item => string.Equals(item.Key, key, StringComparison.Ordinal));

    public void Activate(ListingItem? item)
    {
        if (item == null || !item.Interactable)
            return;
        SelectedKey = item.Key;
        if (item is ListingCategory category)
        {
            OpenCategory(category.Key);
            return;
        }
        ItemActivated?.Invoke(this, item);
    }

    public ListingItem? ItemAt(int index)
        => index >= 0 && index < _items.Count ? _items[index] : null;

    private void OnSourceChanged(IListingSource source, ListingChangeEvent change)
    {
        switch (change.Change)
        {
            case ListingChange.Updated:
                _rebindDirty = true;
                break;
            default:
                _itemsDirty = true;
                _rebindDirty = true;
                break;
        }
    }

    public override void OnUpdate(float delta)
    {
        base.OnUpdate(delta);
        if (Source == null || _contentRect == null || _contentSlot == null || _scroll == null)
            return;
        if (_contentSlot.IsDestroyed)
            return;

        if (_itemsDirty)
        {
            _itemsDirty = false;
            _items.Clear();
            _sourcePending = false;
            _endOfData = false;
            _declaredTotal = Source.TotalCount(new ListingQuery(_path, _search));
            RebuildOffsets();
        }

        Reconcile();
    }

    private void Reconcile()
    {
        int extent = Extent;
        if (extent <= 0)
        {
            ReleaseAll();
            PinContentHeight(0f);
            _firstRealized = 0;
            _lastRealized = -1;
            return;
        }

        if ((_showKey != null || _holdAt != null || _revealKey != null) && _scroll != null)
            TakePlace(_scroll);

        ComputeWindow(out int first, out int last);
        // materializing can grow the extent with no reported total and move every offset below
        // so re-derive the window once, dont realize against a stale table
        int before = _items.Count;
        EnsureMaterialized(last);
        if (_items.Count != before)
        {
            // the last row so far may have a neighbour now
            _rebindDirty = true;
            RebuildOffsets();
            ComputeWindow(out first, out last);
        }

        PinContentHeight(Pinned);

        // live rows take their top edge from the offsets table so an unchanged window over a changed table still has
        // to re-Place -xlinka
        if (!_rebindDirty && !_offsetsChanged && first == _firstRealized && last == _lastRealized)
            return;

        bool rebind = _rebindDirty;
        _rebindDirty = false;
        _offsetsChanged = false;
        _firstRealized = first;
        _lastRealized = last;

        _spare.Clear();
        foreach (var pair in _live)
        {
            if (pair.Key < first || pair.Key > last)
                _spare.Add(pair.Value);
        }
        for (int i = 0; i < _spare.Count; i++)
            _live.Remove(_spare[i].Index);

        for (int index = first; index <= last; index++)
        {
            // past what the source has delivered with the page still in flight, leave the gap. the row shows up when
            // the page lands and Changed fires
            if (index >= _items.Count)
                continue;

            var item = _items[index];
            var template = Templates.Resolve(item);
            if (template == null)
                continue;

            if (_live.TryGetValue(index, out var existing))
            {
                if (ReferenceEquals(existing.Template, template))
                {
                    Place(existing, index);
                    if (rebind)
                        BindRow(existing, index, item);
                    continue;
                }
                _live.Remove(index);
                _spare.Add(existing);
            }

            var handle = TakeSpare(template) ?? TakePooled(template) ?? BuildRow(template);
            handle.Index = index;
            _live[index] = handle;
            if (!handle.Slot.ActiveSelf.Value)
                handle.Slot.ActiveSelf.Value = true;
            Place(handle, index);
            BindRow(handle, index, item);
        }

        for (int i = 0; i < _spare.Count; i++)
        {
            var handle = _spare[i];
            if (handle.Index >= 0 && _live.TryGetValue(handle.Index, out var claimed) && ReferenceEquals(claimed, handle))
                continue;
            Recycle(handle);
        }
        _spare.Clear();
    }

    // a rect with no layout pass yet reports its bloody 100x100 default, fall back to the nearest laid-out ancestor
    // under-realizing blanks the page, over-realizing a row or two costs nothing -xlinka
    private float ViewportHeight()
    {
        float height = _viewportRect?.ArrangedRect.height ?? 0f;
        if (height <= UnlaidRectHeight)
        {
            for (var parent = _viewportRect?.RectParent; parent != null; parent = parent.RectParent)
            {
                float parentHeight = parent.ArrangedRect.height;
                if (parentHeight > height)
                {
                    height = parentHeight;
                    break;
                }
            }
        }
        return MathF.Max(MinViewportHeight, height);
    }

    private void ComputeWindow(out int first, out int last)
    {
        int extent = Extent;
        float viewportHeight = ViewportHeight();
        float scrollY = _scroll?.AbsolutePosition.y ?? 0f;
        if (scrollY < 0f)
            scrollY = 0f;

        first = IndexAt(scrollY) - Overscan;
        last = IndexAt(scrollY + viewportHeight) + Overscan;
        if (first < 0) first = 0;
        if (last > extent - 1) last = extent - 1;
        if (last < first) last = first;
    }

    // largest index whose top edge is at or above y
    private int IndexAt(float y)
    {
        int extent = Extent;
        if (extent <= 0 || _tops.Count < 2)
            return 0;
        int low = 0;
        int high = extent - 1;
        while (low < high)
        {
            int mid = (low + high + 1) >> 1;
            if (_tops[mid] <= y)
                low = mid;
            else
                high = mid - 1;
        }
        return low;
    }

    private void EnsureMaterialized(int throughIndex)
    {
        if (Source == null || _sourcePending || _endOfData)
            return;
        if (_declaredTotal >= 0 && _items.Count >= _declaredTotal)
            return;

        int guard = 0;
        while (_items.Count <= throughIndex && guard++ < 64)
        {
            _fetchBuffer.Clear();
            var query = new ListingQuery(_path, _search, _items.Count, PageSize);
            if (Source.Fetch(query, _fetchBuffer) == ListingFetch.Pending)
            {
                _sourcePending = true;
                return;
            }
            if (_fetchBuffer.Count == 0)
            {
                _endOfData = true;
                return;
            }
            _items.AddRange(_fetchBuffer);
            if (_fetchBuffer.Count < PageSize)
            {
                _endOfData = true;
                return;
            }
            if (_declaredTotal >= 0 && _items.Count >= _declaredTotal)
                return;
        }
    }

    private void RebuildOffsets()
    {
        _offsetsChanged = true;
        _tops.Clear();
        _gaps.Clear();
        int extent = Extent;
        float y = 0f, gap = 0f;
        for (int i = 0; i < extent; i++)
        {
            _tops.Add(y);
            float height = i < _items.Count ? Templates.HeightFor(_items[i]) : Templates.DefaultHeight;
            gap = GapAfter(i);
            _gaps.Add(gap);
            y += height + gap;
        }
        _tops.Add(extent > 0 ? MathF.Max(0f, y - gap) : 0f);
    }

    private float Pinned => ContentHeight > 0f ? ContentHeight + EndPadding : 0f;

    private float GapAfter(int index)
    {
        if (index + 1 >= _items.Count || Templates.Resolve(_items[index]) is not { } template || Templates.Resolve(_items[index + 1]) is not { } next)
            return Spacing;
        return template.GapTo(next, Spacing);
    }

    private bool Joins(int above)
        => above >= 0 && above + 1 < _items.Count
            && Templates.Resolve(_items[above]) is { Joined: true } && Templates.Resolve(_items[above + 1]) is { Joined: true };

    private float HeightOf(int index)
    {
        int extent = Extent;
        if (index < 0 || index >= extent)
            return Templates.DefaultHeight;
        if (index + 1 < extent)
            return _tops[index + 1] - _tops[index] - _gaps[index];
        return _tops[extent] - _tops[index];
    }

    private void Place(RowHandle handle, int index)
    {
        float top = _tops[index];
        float height = HeightOf(index);
        var rect = handle.Rect;
        // top-anchored strip, OffsetMax.y = top edge with negative = down from the content top, OffsetMin.y = bottom.
        // same convention as the session scrollbar handle
        var anchorMin = new float2(0f, 1f);
        var anchorMax = new float2(1f, 1f);
        if (!rect.AnchorMin.Value.Equals(anchorMin))
            rect.AnchorMin.Value = anchorMin;
        if (!rect.AnchorMax.Value.Equals(anchorMax))
            rect.AnchorMax.Value = anchorMax;

        var offsetMax = new float2(-SidePadding, -top);
        var offsetMin = new float2(SidePadding, -(top + height));
        // sync writes have no equality gate so an unchanged write still dirties the rect and re-meshes the row chunk
        // on a still list thats a re-tessellation per frame for fuck all
        if (!Approximately(rect.OffsetMax.Value, offsetMax))
            rect.OffsetMax.Value = offsetMax;
        if (!Approximately(rect.OffsetMin.Value, offsetMin))
            rect.OffsetMin.Value = offsetMin;
    }

    private void PinContentHeight(float total)
    {
        var rect = _contentRect;
        if (rect == null)
            return;
        float pinned = MathF.Max(total, MinViewportHeight);
        var offsetMin = rect.OffsetMin.Value;
        if (MathF.Abs(offsetMin.y + pinned) > PlaceEpsilon)
            rect.OffsetMin.Value = new float2(0f, -pinned);
        var offsetMax = rect.OffsetMax.Value;
        if (offsetMax.y != 0f || offsetMax.x != 0f)
            rect.OffsetMax.Value = float2.Zero;
        // the rect only reports this size after a canvas re-measure and a page-height change takes the scoped
        // relayout path, which never re-runs the scroll pass
        // pass the number straight over so the scroll range and drawn offset move with the page, not a pass later or never -xlinka
        _scroll?.SetContentExtent(pinned);
    }

    private void BindRow(RowHandle handle, int index, ListingItem item)
    {
        var row = handle.Row;
        row.JoinsAbove = Joins(index - 1);
        row.JoinsBelow = Joins(index);
        if (handle.Card is { IsDestroyed: false } card)
        {
            card.SetEdges(!row.JoinsAbove, !row.JoinsBelow, index > 0 && Templates.Resolve(_items[index - 1])?.RuleBelow(_items[index - 1]) != false);
            float glow = _glow > 0f && string.Equals(_pointedOut, item.Key, StringComparison.Ordinal) ? _glow : 0f;
            if (card.Glow.Value != glow)
                card.Glow.Value = glow;
        }
        row.Item = item;
        row.Selected = _selectedKey.Length > 0 && string.Equals(_selectedKey, item.Key, StringComparison.Ordinal);
        if (handle.Background != null && !handle.Background.IsDestroyed)
        {
            ListingStyle.SetTint(handle.Background, !item.Interactable
                ? Style.DisabledFill
                : row.Selected ? Style.RowSelectedFill : Style.RowFill);
        }
        row.Bind(item);
        row.OnSelectionChanged();
    }

    private RowHandle? TakeSpare(ListingRowTemplate template)
    {
        for (int i = 0; i < _spare.Count; i++)
        {
            var handle = _spare[i];
            if (!ReferenceEquals(handle.Template, template))
                continue;
            _spare.RemoveAt(i);
            return handle;
        }
        return null;
    }

    private RowHandle? TakePooled(ListingRowTemplate template)
    {
        if (!_pool.TryGetValue(template, out var stack) || stack.Count == 0)
            return null;
        var handle = stack.Pop();
        _pooledCount--;
        return handle;
    }

    private void Recycle(RowHandle handle)
    {
        handle.Index = -1;
        handle.Row.Unbind();
        handle.Row.Item = null;
        handle.Row.Selected = false;
        if (handle.Slot != null && !handle.Slot.IsDestroyed && handle.Slot.ActiveSelf.Value)
            handle.Slot.ActiveSelf.Value = false;
        if (!_pool.TryGetValue(handle.Template, out var stack))
        {
            stack = new Stack<RowHandle>();
            _pool[handle.Template] = stack;
        }
        stack.Push(handle);
        _pooledCount++;
    }

    private void ReleaseAll()
    {
        if (_live.Count == 0)
            return;
        _spare.Clear();
        foreach (var pair in _live)
            _spare.Add(pair.Value);
        _live.Clear();
        for (int i = 0; i < _spare.Count; i++)
            Recycle(_spare[i]);
        _spare.Clear();
    }

    private RowHandle BuildRow(ListingRowTemplate template)
    {
        var slot = _contentSlot!.AddSlot("Row");
        var rect = slot.AttachComponent<RectTransform>();
        // per-row chunk. rows are built lazily here, the case the canvas warns about. attaching components raises
        // MarkStructuralDirty so the next root pass finds and meshes the chunk -xlinka
        slot.AttachComponent<DrawBatchRoot>();
        var background = Style.ApplyPanel(slot, Style.RowFill, Style.RowBorder);
        if (!template.UsesRowBackground)
        {
            background.Tint.Value = color.Transparent;
            background.BorderTint.Value = color.Transparent;
        }
        template.ConfigureRow(slot, Style);

        var handle = new RowHandle
        {
            Template = template,
            Slot = slot,
            Rect = rect,
            Background = template.UsesRowBackground ? background : null,
        };

        var builder = Style.RowBuilder(slot);
        var row = template.Build(this, builder, slot);
        row.View = this;
        row.Slot = slot;
        handle.Row = row;
        handle.Card = slot.GetComponent<CardRow>();
        return handle;
    }

    private static bool Approximately(in float2 a, in float2 b)
        => MathF.Abs(a.x - b.x) <= PlaceEpsilon && MathF.Abs(a.y - b.y) <= PlaceEpsilon;
}
