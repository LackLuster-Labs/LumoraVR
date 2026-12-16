// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using Helio.UI.Listing;
using Lumora.Core.Localization;

namespace Lumora.Core.Components.UI;

// what a page shows, put together from the rows it was given. rows are the same items everywhere, nothing is
// copied - xlinka
internal sealed class SettingsPageSource : IListingSource, ILocaleLineHolder
{
    public const string KindCards = "settingscards";
    public const string KindSwitches = "settingsswitches";
    public const string KindFields = "settingsfields";
    // path of the search results, not a real page
    public const string FindPath = "settings.find";

    private const float TwoCards = 560f;
    private const float TwoSwitches = 620f;
    private const float FieldLeast = 170f;
    // a field with at most this many characters, like a port or an address, can share its line
    private const int ShortField = 16;
    private const float Indent = 14f;

    private readonly ListingItemSource _entries;
    private readonly Func<string, IReadOnlyList<SettingsPage>> _under;
    private readonly List<ListingItem> _shown = new();
    private readonly HashSet<ListingItem> _inside = new();
    private string? _shownFor;
    private string _shownSearch = string.Empty;
    private float _width;

    public event Action<IListingSource, ListingChangeEvent>? Changed;

    // goes up when rows are added or removed
    public int Version { get; private set; }

    // a row put above everything else on a page
    public Func<string, ListingItem?>? Head;
    public Func<IReadOnlyList<ListingItem>>? Found;

    public SettingsPageSource(ListingItemSource entries, Func<string, IReadOnlyList<SettingsPage>> under)
    {
        _entries = entries;
        _under = under;
        _entries.Changed += OnEntriesChanged;
    }

    // width of the list, how many things share a line goes by it
    public float Width
    {
        get => _width;
        set
        {
            if (_width == value)
                return;
            bool same = Places(_width) == Places(value);
            _width = value;
            if (!same)
                Recompose();
        }
    }

    private static (int, int, int) Places(float width)
        => (width >= TwoCards ? 2 : 1, width >= TwoSwitches ? 2 : 1, FieldsAcross(width));

    private static int FieldsAcross(float width)
        => System.Math.Clamp((int)((width - SettingsMetrics.RowInset * 2f - Indent) / FieldLeast), 1, SettingsFieldsTemplate.Most);

    public void Detach() => _entries.Changed -= OnEntriesChanged;

    public void SwapLines(Dictionary<string, string> keys) => _entries.SwapLines(keys);

    public IReadOnlyList<ListingItem> ItemsAt(string path) => _entries.ItemsAt(path);

    public float IndentOf(ListingItem item) => _inside.Contains(item) ? Indent : 0f;

    // call when a row opened or closed, the search changed or the width did
    public void Recompose()
    {
        _shownFor = null;
        Changed?.Invoke(this, new ListingChangeEvent(ListingChange.Reset));
    }

    private void OnEntriesChanged(IListingSource source, ListingChangeEvent change)
    {
        if (change.Change != ListingChange.Updated)
        {
            _shownFor = null;
            Version++;
        }
        Changed?.Invoke(this, change);
    }

    // a page with only headers counts as empty, nothing on it applies to this machine
    public bool HasRows(string path)
    {
        foreach (var item in _entries.ItemsAt(path))
        {
            if (item is ListingHeader)
                continue;
            if (item.Kind != KindCards || _under(path).Count > 0)
                return true;
        }
        return false;
    }

    // in order, rows inside an opener count even while its shut
    public void EveryRow(string path, Action<ListingItem, SettingsOpener?> each, SettingsOpener? inside = null)
    {
        var rows = new List<ListingItem>();
        _entries.Fetch(new ListingQuery(new[] { path }, string.Empty), rows);
        foreach (var item in rows)
        {
            if (item is ListingHeader || item.Kind == KindCards)
                continue;
            each(item, inside);
            if (item is SettingsOpener opener)
            {
                opener.Within = inside;
                EveryRow(opener.Inside, each, opener);
            }
        }
    }

    // a path with a slash is the inside of an opener, page path plus the openers key
    public void Compose(string path, List<ListingItem> into) => Compose(path, into, within: path.Contains('/'));

    private void Compose(string path, List<ListingItem> into, bool within)
    {
        var rows = new List<ListingItem>();
        _entries.Fetch(new ListingQuery(new[] { path }, string.Empty), rows);
        for (int i = 0; i < rows.Count; i++)
        {
            var item = rows[i];
            if (item.Kind == KindCards)
            {
                var pages = _under(path);
                for (int p = 0; p < pages.Count; p += CardsAcross)
                {
                    var line = new SettingsLine(pages[p].Path, KindCards) { Places = CardsAcross };
                    for (int c = p; c < System.Math.Min(pages.Count, p + CardsAcross); c++)
                        line.Items.Add(new ListingCustom(pages[c].Path, KindCards, pages[c].Title) { Tag = pages[c] });
                    into.Add(line);
                }
                continue;
            }
            if (LineOf(rows, i, within) is { } shared)
            {
                Add(shared, into, within);
                i += shared.Items.Count - 1;
                continue;
            }
            Add(item, into, within);
            if (item is SettingsOpener { Open: true } opener)
                Compose(opener.Inside, into, within: true);
        }
    }

    private void Add(ListingItem item, List<ListingItem> into, bool within)
    {
        into.Add(item);
        if (within)
            _inside.Add(item);
        else
            _inside.Remove(item);
    }

    private int CardsAcross => _width >= TwoCards || _width <= 0f ? 2 : 1;

    // null when the row gets a line of its own
    private SettingsLine? LineOf(List<ListingItem> rows, int from, bool within)
    {
        string kind;
        int places;
        if (rows[from] is ListingToggle { Half: true })
        {
            kind = KindSwitches;
            places = _width >= TwoSwitches || _width <= 0f ? 2 : 1;
            if (places == 1)
                return null;
        }
        else if (IsShortField(rows[from], within))
        {
            kind = KindFields;
            places = _width <= 0f ? SettingsFieldsTemplate.Most : FieldsAcross(_width);
        }
        else
        {
            return null;
        }
        var line = new SettingsLine(rows[from].Key, kind) { Places = places };
        for (int i = from; i < rows.Count && line.Items.Count < places; i++)
        {
            bool fits = kind == KindSwitches ? rows[i] is ListingToggle { Half: true } : IsShortField(rows[i], within);
            if (!fits)
                break;
            line.Items.Add(rows[i]);
        }
        return line;
    }

    private static bool IsShortField(ListingItem item, bool within)
        => item is ListingTextField { Kind: "" } field && (field.Half || within && field.MaxLength is > 0 and <= ShortField);

    public string KeyOfRow(string path, string key)
    {
        var rows = new List<ListingItem>();
        Compose(path, rows);
        foreach (var item in rows)
        {
            if (item is SettingsLine line && line.Holds(key))
                return line.Key;
        }
        return key;
    }

    public int TotalCount(in ListingQuery query) => Resolve(in query).Count;

    public ListingFetch Fetch(in ListingQuery query, List<ListingItem> page)
    {
        var source = Resolve(in query);
        int end = query.Count <= 0 ? source.Count : System.Math.Min(source.Count, query.Offset + query.Count);
        for (int i = query.Offset; i < end; i++)
            page.Add(source[i]);
        return ListingFetch.Ready;
    }

    private List<ListingItem> Resolve(in ListingQuery query)
    {
        string path = ListingItemSource.PathKey(query.Path);
        if (path == _shownFor && query.Search == _shownSearch)
            return _shown;
        _shownFor = path;
        _shownSearch = query.Search;
        _shown.Clear();
        _inside.Clear();
        if (path == FindPath)
        {
            if (Found != null)
                _shown.AddRange(Found());
            return _shown;
        }
        if (Head?.Invoke(path) is { } head)
            _shown.Add(head);
        Compose(path, _shown);
        if (!string.IsNullOrWhiteSpace(query.Search))
        {
            string search = query.Search;
            _shown.RemoveAll(item => !ListingSearch.Matches(item, search));
        }
        return _shown;
    }
}
