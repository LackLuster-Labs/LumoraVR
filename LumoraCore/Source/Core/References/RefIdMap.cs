// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System.Collections;
using System.Collections.Generic;

namespace Lumora.Core;

// page IDs to avoid large dictionary growth and allow concurrent readers only while no writes occur - xlinka
public sealed class RefIdMap<T> : IEnumerable<KeyValuePair<RefID, T>> where T : class
{
    private const int PageBits = 10;
    private const int PageSize = 1 << PageBits;
    private const ulong PageMask = PageSize - 1;

    private sealed class Page
    {
        public readonly T?[] Items = new T?[PageSize];
        public int Count;
    }

    private readonly Dictionary<ulong, Page> _pages = new();
    // walks over many slices that need the pages as they were when they began, see View
    private List<View>? _views;

    public int Count { get; private set; }

    private static ulong PageKey(RefID id, out int index)
    {
        ulong position = id.GetPosition();
        index = (int)(position & PageMask);
        return ((position >> PageBits) << RefID.USER_BITS) | id.GetUserByte();
    }

    public bool TryGetValue(RefID id, out T value)
    {
        if (_pages.TryGetValue(PageKey(id, out int index), out var page) && page.Items[index] is { } found)
        {
            value = found;
            return true;
        }
        value = null!;
        return false;
    }

    public bool ContainsKey(RefID id) => TryGetValue(id, out _);

    public T this[RefID id]
    {
        get => TryGetValue(id, out var value) ? value : throw new KeyNotFoundException($"No element under {id}");
        set => Put(id, value, replace: true);
    }

    public void Add(RefID id, T value) => Put(id, value, replace: false);

    private void Put(RefID id, T value, bool replace)
    {
        ulong key = PageKey(id, out int index);
        if (_views != null)
            BeforeChange(key);
        if (!_pages.TryGetValue(key, out var page))
        {
            page = new Page();
            _pages.Add(key, page);
        }
        ref var slot = ref page.Items[index];
        if (slot == null)
        {
            page.Count++;
            Count++;
        }
        else if (!replace)
        {
            throw new System.ArgumentException($"An element is already registered under {id}");
        }
        slot = value;
    }

    public bool Remove(RefID id)
    {
        ulong key = PageKey(id, out int index);
        if (!_pages.TryGetValue(key, out var page) || page.Items[index] == null)
            return false;
        if (_views != null)
            BeforeChange(key);
        page.Items[index] = null;
        Count--;
        if (--page.Count == 0)
            _pages.Remove(key);
        return true;
    }

    public void Clear()
    {
        if (_views != null)
        {
            foreach (var view in _views)
                view.Gone = true;
            _views = null;
        }
        _pages.Clear();
        Count = 0;
    }

    public IEnumerable<RefID> Keys
    {
        get
        {
            foreach (var pair in this)
                yield return pair.Key;
        }
    }

    public IEnumerable<T> Values
    {
        get
        {
            foreach (var page in _pages.Values)
            {
                var items = page.Items;
                for (int i = 0; i < items.Length; i++)
                {
                    if (items[i] is { } item)
                        yield return item;
                }
            }
        }
    }

    // the kept values in raw id order, position first and the user byte after. the pages come sorted and a block's
    // users are walked side by side, so no sort over every element. a join snapshot sorting two million ids held the
    // world lock past half a second - xlinka
    internal (ulong[] Keys, T[] Values) InIdOrder(System.Predicate<T> keep)
    {
        var pageKeys = new ulong[_pages.Count];
        _pages.Keys.CopyTo(pageKeys, 0);
        System.Array.Sort(pageKeys);
        int count = 0;
        foreach (var page in _pages.Values)
        {
            var items = page.Items;
            for (int i = 0; i < items.Length; i++)
            {
                if (items[i] is { } item && keep(item))
                    count++;
            }
        }
        var keys = new ulong[count];
        var values = new T[count];
        int at = 0;
        var block = new List<Page>(4);
        var users = new List<byte>(4);
        for (int b = 0; b < pageKeys.Length && at < count;)
        {
            ulong blockIndex = pageKeys[b] >> RefID.USER_BITS;
            block.Clear();
            users.Clear();
            for (; b < pageKeys.Length && pageKeys[b] >> RefID.USER_BITS == blockIndex; b++)
            {
                block.Add(_pages[pageKeys[b]]);
                users.Add((byte)(pageKeys[b] & RefID.USER_MASK));
            }
            ulong first = blockIndex << PageBits;
            for (int i = 0; i < PageSize && at < count; i++)
            {
                for (int p = 0; p < block.Count && at < count; p++)
                {
                    if (block[p].Items[i] is { } item && keep(item))
                    {
                        keys[at] = RefID.Construct(users[p], first + (ulong)i);
                        values[at] = item;
                        at++;
                    }
                }
            }
        }
        if (at < count)
        {
            System.Array.Resize(ref keys, at);
            System.Array.Resize(ref values, at);
        }
        return (keys, values);
    }

    // A WALK OVER MANY SLICES SEES THE MAP AS IT WAS WHEN IT BEGAN
    // a join's snapshot copied every replicated id and element into two arrays at the tag, 4.2 million of each in a
    // 40 avatar world, a third of a second under the world lock and 68 MB of large-object memory per join. a view keeps
    // only the sorted page keys at the tag, and each slice walks on from where the last stopped, in the same raw id
    // order. a page the world changes before every walk has passed it gets copied first, so a walk sees exactly the
    // elements that were there at the tag: nothing made after it, nothing removed since missing from it. cost is a page
    // copy, 8 KB, for each page changed while a walk is still short of it -xlinka
    internal View OpenView()
    {
        var view = new View(this);
        (_views ??= new List<View>()).Add(view);
        return view;
    }

    private void BeforeChange(ulong key)
    {
        var views = _views!;
        for (int v = 0; v < views.Count; v++)
            views[v].BeforeChange(key);
    }

    internal sealed class View
    {
        private readonly RefIdMap<T> _map;
        internal readonly ulong[] PageKeys;
        private readonly Dictionary<ulong, T?[]> _frozen = new();
        private readonly List<Cursor> _cursors = new();
        internal int Version;
        internal bool Gone;

        // everything registered at the tag outside the local user byte. an element is local exactly when its id is, so
        // for the sync map this is the replicated count InIdOrder would give, read off the page counts -xlinka
        public int NotLocal { get; }

        internal View(RefIdMap<T> map)
        {
            _map = map;
            PageKeys = new ulong[map._pages.Count];
            map._pages.Keys.CopyTo(PageKeys, 0);
            System.Array.Sort(PageKeys);
            int local = 0;
            foreach (var (key, page) in map._pages)
            {
                if ((byte)(key & RefID.USER_MASK) == RefIDConstants.LOCAL_BYTE)
                    local += page.Count;
            }
            NotLocal = map.Count - local;
        }

        public Cursor Start()
        {
            var cursor = new Cursor(this);
            _cursors.Add(cursor);
            return cursor;
        }

        internal Cursor Fork(Cursor from)
        {
            var cursor = from.Copy();
            _cursors.Add(cursor);
            return cursor;
        }

        internal void Close(Cursor cursor)
        {
            _cursors.Remove(cursor);
            if (_cursors.Count > 0)
                return;
            _map._views?.Remove(this);
            if (_map._views is { Count: 0 })
                _map._views = null;
            _frozen.Clear();
        }

        // a page that was there at the tag, about to change while some walk hasn't finished its block
        internal void BeforeChange(ulong key)
        {
            if (_frozen.ContainsKey(key) || System.Array.BinarySearch(PageKeys, key) < 0)
                return;
            ulong block = key >> RefID.USER_BITS;
            bool walking = false;
            foreach (var cursor in _cursors)
            {
                if (cursor.Block <= block)
                {
                    walking = true;
                    break;
                }
            }
            if (!walking || !_map._pages.TryGetValue(key, out var page))
                return;
            _frozen[key] = (T?[])page.Items.Clone();
            Version++;
        }

        internal T?[]? Items(ulong key)
        {
            if (_frozen.TryGetValue(key, out var copy))
                return copy;
            return _map._pages.TryGetValue(key, out var page) ? page.Items : null;
        }

        internal T? Live(ulong key, int slot) => _map._pages.TryGetValue(key, out var page) ? page.Items[slot] : null;
    }

    // one walk over a view in raw id order, position first then user byte, the order InIdOrder gives
    internal sealed class Cursor
    {
        private readonly View _view;
        // first page of the block being walked, one past its last, the slot within the pages and the page next
        private int _from;
        private int _to;
        private int _slot;
        private int _page;
        private T?[]?[] _items = System.Array.Empty<T?[]?>();
        private int _itemsVersion = -1;

        internal Cursor(View view) => _view = view;

        internal Cursor Copy() => new(_view) { _from = _from, _to = _to, _slot = _slot, _page = _page };

        public int Expected => _view.NotLocal;

        public bool Done => _view.Gone || _from >= _view.PageKeys.Length;

        // the block being walked, everything in a lower one is passed
        internal ulong Block => _from < _view.PageKeys.Length ? _view.PageKeys[_from] >> RefID.USER_BITS : ulong.MaxValue;

        public Cursor Fork() => _view.Fork(this);

        public void Close() => _view.Close(this);

        // the next element keep accepts, false once every page of the view is walked
        public bool Next(System.Predicate<T> keep, out RefID id, out T value)
        {
            var keys = _view.PageKeys;
            while (!_view.Gone && _from < keys.Length)
            {
                if (_to <= _from)
                {
                    ulong block = keys[_from] >> RefID.USER_BITS;
                    _to = _from;
                    while (_to < keys.Length && keys[_to] >> RefID.USER_BITS == block)
                        _to++;
                    _itemsVersion = -1;
                }
                int pages = _to - _from;
                if (_itemsVersion != _view.Version || _items.Length != pages)
                {
                    if (_items.Length != pages)
                        _items = new T?[]?[pages];
                    for (int p = 0; p < pages; p++)
                        _items[p] = _view.Items(keys[_from + p]);
                    _itemsVersion = _view.Version;
                }
                while (_slot < PageSize)
                {
                    while (_page < pages)
                    {
                        int p = _page++;
                        if (_items[p] is { } items && items[_slot] is { } item && keep(item))
                        {
                            ulong key = keys[_from + p];
                            id = RefID.Construct((byte)(key & RefID.USER_MASK), ((key >> RefID.USER_BITS) << PageBits) + (ulong)_slot);
                            value = item;
                            return true;
                        }
                    }
                    _page = 0;
                    _slot++;
                }
                _from = _to;
                _slot = 0;
                _page = 0;
            }
            id = RefID.Null;
            value = null!;
            return false;
        }

        // true when a later step of this walk will reach the element under id, so a change to it rides along then
        public bool Ahead(RefID id, System.Predicate<T> keep)
        {
            if (Done)
                return false;
            ulong key = PageKey(id, out int slot);
            var keys = _view.PageKeys;
            int at = System.Array.BinarySearch(keys, key);
            if (at < 0)
                return false;
            ulong block = key >> RefID.USER_BITS;
            ulong current = Block;
            if (block < current)
                return false;
            if (block == current && _to > _from && (slot < _slot || slot == _slot && at - _from < _page))
                return false;
            var items = _view.Items(key);
            if (items == null || items[slot] is not { } item || !keep(item))
                return false;
            // an id freed and taken again since the tag, a returning user byte for one: the walk carries the old
            // element and skips it as disposed, so the new one has to come as deltas -xlinka
            return _view.Live(key, slot) is not { } live || ReferenceEquals(live, item);
        }
    }

    public IEnumerator<KeyValuePair<RefID, T>> GetEnumerator()
    {
        foreach (var (key, page) in _pages)
        {
            byte user = (byte)(key & RefID.USER_MASK);
            ulong first = (key >> RefID.USER_BITS) << PageBits;
            var items = page.Items;
            for (int i = 0; i < items.Length; i++)
            {
                if (items[i] is { } item)
                    yield return new KeyValuePair<RefID, T>(RefID.Construct(user, first + (ulong)i), item);
            }
        }
    }

    IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();

    // one user byte's entries off that byte's pages alone. a join's purge of its byte read all four million entries of
    // a 40 avatar world in the world update to find nothing -xlinka
    internal IEnumerable<KeyValuePair<RefID, T>> OfUser(byte user)
    {
        foreach (var (key, page) in _pages)
        {
            if ((byte)(key & RefID.USER_MASK) != user)
                continue;
            ulong first = (key >> RefID.USER_BITS) << PageBits;
            var items = page.Items;
            for (int i = 0; i < items.Length; i++)
            {
                if (items[i] is { } item)
                    yield return new KeyValuePair<RefID, T>(RefID.Construct(user, first + (ulong)i), item);
            }
        }
    }
}
