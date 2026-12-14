// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using Helio.UI.Listing;
using Lumora.Core.Localization;

namespace Lumora.Core.Components.UI;

// settings as one list for the quick menu. a few everyday rows first, then every category as a folded row that opens
// in place with the rest of its rows, one open at a time. the rows are the same items the full settings page shows,
// nothing is copied or left out. any other path is the plain category list, the cloud variable pages use those - xlinka
internal sealed class SettingsFoldSource : IListingSource
{
    public const string KindFold = "settingsfold";
    public const string Path = "fold";

    private readonly ListingItemSource _entries;
    private readonly IReadOnlyList<(string Path, string Key)> _everyday;
    private readonly ListingHeader _everydayHeader;
    private readonly ListingHeader _allHeader;
    private readonly List<ListingCustom> _folds = new();
    private readonly List<ListingItem> _composed = new();
    private readonly List<ListingItem> _filtered = new();
    private readonly List<ListingItem> _buffer = new();
    private readonly HashSet<ListingItem> _lifted = new();
    private bool _dirty = true;
    private string _filteredFor = "\0";
    private string? _open;

    public event Action<IListingSource, ListingChangeEvent>? Changed;

    public string? Open
    {
        get => _open;
        set
        {
            if (string.Equals(_open, value, StringComparison.Ordinal))
                return;
            _open = value;
            _dirty = true;
            Changed?.Invoke(this, new ListingChangeEvent(ListingChange.Reset));
        }
    }

    public IReadOnlyList<ListingCustom> Folds => _folds;

    public SettingsFoldSource(ListingItemSource entries, IReadOnlyList<ListingItem> categories,
        IReadOnlyList<(string Path, string Key)> everyday, in LocaleText everydayLabel, in LocaleText allLabel)
    {
        _entries = entries;
        _everyday = everyday;
        _everydayHeader = new ListingHeader("fold.h.everyday", everydayLabel);
        _allHeader = new ListingHeader("fold.h.all", allLabel);
        foreach (var category in categories)
            _folds.Add(new ListingCustom("fold." + category.Key, KindFold, category.LabelText) { Tag = category.Key });
        _entries.Changed += OnEntriesChanged;
    }

    public void Detach() => _entries.Changed -= OnEntriesChanged;

    public bool IsOpen(string category) => string.Equals(_open, category, StringComparison.Ordinal);

    public IReadOnlyList<ListingItem> Composed => Compose();

    private void OnEntriesChanged(IListingSource source, ListingChangeEvent change)
    {
        if (change.Change != ListingChange.Updated)
            _dirty = true;
        Changed?.Invoke(this, change.Change == ListingChange.Updated ? change : new ListingChangeEvent(ListingChange.Reset));
    }

    public int TotalCount(in ListingQuery query)
        => IsFoldPath(query.Path) ? Filter(query.Search).Count : _entries.TotalCount(in query);

    public ListingFetch Fetch(in ListingQuery query, List<ListingItem> page)
    {
        if (!IsFoldPath(query.Path))
            return _entries.Fetch(in query, page);
        var source = Filter(query.Search);
        int end = query.Count <= 0 ? source.Count : System.Math.Min(source.Count, query.Offset + query.Count);
        for (int i = query.Offset; i < end; i++)
            page.Add(source[i]);
        return ListingFetch.Ready;
    }

    private static bool IsFoldPath(IReadOnlyList<string> path) => path.Count == 1 && path[0] == Path;

    private List<ListingItem> Filter(string search)
    {
        bool rebuilt = _dirty;
        var composed = Compose();
        if (!rebuilt && search == _filteredFor)
            return _filtered;
        _filteredFor = search;
        _filtered.Clear();
        foreach (var item in composed)
        {
            if (item.Kind == KindFold || item is ListingHeader || ListingSearch.Matches(item, search))
                _filtered.Add(item);
        }
        return _filtered;
    }

    private List<ListingItem> Compose()
    {
        if (!_dirty)
            return _composed;
        _dirty = false;
        _filteredFor = "\0";
        _composed.Clear();
        _lifted.Clear();
        _composed.Add(_everydayHeader);
        foreach (var (path, key) in _everyday)
        {
            var item = Find(path, key);
            if (item == null)
                continue;
            _composed.Add(item);
            _lifted.Add(item);
        }
        _composed.Add(_allHeader);
        foreach (var fold in _folds)
        {
            _composed.Add(fold);
            if (fold.Tag is not string category || !IsOpen(category))
                continue;
            _buffer.Clear();
            _entries.Fetch(new ListingQuery(new[] { category }, string.Empty), _buffer);
            foreach (var item in _buffer)
            {
                if (!_lifted.Contains(item))
                    _composed.Add(item);
            }
            _buffer.Clear();
        }
        return _composed;
    }

    private ListingItem? Find(string path, string key)
    {
        var items = _entries.ItemsAt(path);
        for (int i = 0; i < items.Count; i++)
        {
            if (string.Equals(items[i].Key, key, StringComparison.Ordinal))
                return items[i];
        }
        return null;
    }
}
