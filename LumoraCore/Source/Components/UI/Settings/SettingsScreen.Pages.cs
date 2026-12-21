// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using Helio.UI.Listing;
using Lumora.Core.Assets;
using Lumora.Core.Localization;

namespace Lumora.Core.Components.UI;

// a category is a start page with its own rows and a card for each page under it, those pages only show in the
// sidebar while you are in that category - xlinka
public sealed partial class SettingsScreen
{
    private const string KindNavPage = "navpage";

    private static readonly LocaleText MoreLabel = "Settings.Pages.More".AsLocale("More");
    private static readonly LocaleText BackLabel = "Settings.CloudVars.Back.Button".AsLocale("Back");

    private readonly Dictionary<string, SettingsPage> _pages = new(StringComparer.Ordinal);
    private readonly List<SettingsPage> _pageOrder = new();
    private SettingsPageSource? _pageSource;
    private string? _wantedPage;
    private int _railVersion = -1;
    private string _revealed = string.Empty;

    private void AddCategory(string path, string icon, LocaleText title)
        => Keep(new SettingsPage { Path = path, Icon = icon, Title = title });

    // card is a line for the card alone, now is asked for every time the card draws
    // a page without rows on this machine shows up nowhere
    private void AddPage(string parent, string path, string icon, LocaleText title, LocaleText blurb, LocaleText card = default, Func<string>? now = null)
        => Keep(new SettingsPage { Path = path, Parent = parent, Icon = icon, Title = title, Blurb = blurb, Card = card, Now = now });

    private void Keep(SettingsPage page)
    {
        if (_pages.Remove(page.Path, out var old))
            _pageOrder.Remove(old);
        _pages[page.Path] = page;
        _pageOrder.Add(page);
    }

    private void Describe(string path, LocaleText blurb)
    {
        if (_pages.TryGetValue(path, out var page))
            page.Blurb = blurb;
    }

    // the page cards sit at this point among a category's rows, without this call they go at the end
    private void Cards(string path, LocaleText label = default)
    {
        if (!label.IsEmpty)
            Header(path, "Cards", label);
        _entries.Add(path, new ListingCustom(path + ".cards", SettingsPageSource.KindCards));
    }

    // inside is handed the path its rows go to, now is the few words on the right while it is shut
    private SettingsOpener Opens(string path, string key, LocaleText label, LocaleText hint, Func<string>? now, Action<string> inside)
    {
        var opener = _entries.Add(path, new SettingsOpener(key, label) { Inside = path + "/" + key, DetailText = hint, Now = now });
        inside(opener.Inside);
        return opener;
    }

    private SettingsOpener SwitchOpens(string path, string key, LocaleText label, LocaleText hint, Func<bool> read, Action<bool> write, Func<string>? now, Action<string> inside)
    {
        var opener = Opens(path, key, label, hint, now, inside);
        opener.Read = read;
        opener.Write = write;
        return opener;
    }

    private void FinishPages()
    {
        _pageSource ??= new SettingsPageSource(_entries, PagesUnder);
        foreach (var page in _pageOrder)
        {
            if (page.Parent.Length > 0 || !HasPagesUnder(page.Path))
                continue;
            bool placed = false;
            foreach (var item in _entries.ItemsAt(page.Path))
                placed |= item.Kind == SettingsPageSource.KindCards;
            if (!placed)
                Cards(page.Path, MoreLabel);
        }
    }

    private bool HasPagesUnder(string path)
    {
        foreach (var page in _pageOrder)
        {
            if (page.Parent == path && Listed(page))
                return true;
        }
        return false;
    }

    private IReadOnlyList<SettingsPage> PagesUnder(string path)
    {
        var under = new List<SettingsPage>();
        foreach (var page in _pageOrder)
        {
            if (page.Parent == path && Listed(page))
                under.Add(page);
        }
        return under;
    }

    private bool Listed(SettingsPage page) => _pageSource?.HasRows(page.Path) == true;

    private SettingsPage? PageAt(string path) => _pages.TryGetValue(path, out var page) ? page : null;

    // one variable's page isnt in the tree, it counts as the list it came from
    private SettingsPage? Here
    {
        get
        {
            for (string path = _activeCategory; path.Length > 0; path = path.LastIndexOf('.') is > 0 and var dot ? path[..dot] : string.Empty)
            {
                if (PageAt(path) is { } page)
                    return page;
            }
            return null;
        }
    }

    private IAssetProvider<TextureAsset>? Icon(string name) => _dashboard?.IconProvider(name);

    private IAssetProvider<TextureAsset>? PageIcon(string path) => Icon(PageAt(path)?.Icon ?? "settings");

    private bool IsWithin(string path) => _find.Length == 0 && Here?.Parent is { Length: > 0 } parent && parent == path;

    // before the screen was ever up the path is kept and it opens there
    internal void OpenPage(string path)
    {
        if (_entryView == null)
        {
            _wantedPage = path;
            return;
        }
        if (PageAt(path) is not { } page || !Listed(page))
            return;
        // leaving Controls mid rebind must cancel the listener, while it waits every action set is gated off, an
        // abandoned capture looks like dead input
        CancelPendingRebind();
        if (_find.Length == 0)
            LeaveAt(_activeCategory);
        StopFinding();
        if (Folded && page.Parent.Length == 0)
        {
            ShowFolds(path);
            return;
        }
        _activeCategory = path;
        ArriveAt(path);
        ShowRail();
        _entryView.SetPath(path);
        ShowHead();
        MarkDirty();
    }

    private void ArriveAt(string path)
    {
        if (SheetAt(path) is { } sheet)
            ReadSheet(sheet, fresh: true);
        if (path == VehiclePath)
            BuildVehicleDevices();
        if (path == NetworkPath)
            MeasureNodes(force: false);
        if (path == CloudPath)
            LoadCloudVariables(force: false);
        if (path == ServersPath)
            LoadHostKeys(force: false);
    }

    private void LeavePage()
    {
        if (PageAt(_activeCategory)?.Parent is not { Length: > 0 } parent)
            return;
        OpenPage(parent);
        if (!Folded)
            ComeBackTo(parent);
    }

    private void PickCategory(ListingItem? item)
    {
        if (item != null)
            OpenPage(item.Key);
    }

    // a page without rows isnt listed, so the rail is redone when the rows change
    private void FollowPages()
    {
        if (_pageSource == null || _pageSource.Version == _railVersion)
            return;
        ShowRail();
    }

    private void ShowRail()
    {
        _railVersion = _pageSource?.Version ?? -1;
        var here = Here;
        string open = here is { Parent.Length: > 0 } ? here.Parent : here?.Path ?? string.Empty;
        var rows = new List<ListingItem>();
        foreach (var page in _pageOrder)
        {
            if (page.Parent.Length > 0 || !Listed(page))
                continue;
            rows.Add(new ListingCustom(page.Path, KindNavCategory, page.Title));
            if (page.Path != open)
                continue;
            foreach (var child in PagesUnder(page.Path))
                rows.Add(new ListingCustom(child.Path, KindNavPage, child.Title));
        }
        var there = _categories.ItemsAt(string.Empty);
        bool same = there.Count == rows.Count;
        for (int i = 0; same && i < rows.Count; i++)
            same = there[i].Key == rows[i].Key;
        if (!same)
        {
            _sidebarView?.HoldPlace();
            _categories.ClearAll();
            foreach (var row in rows)
                _categories.AddRoot(row);
        }
        if (_sidebarView != null)
        {
            string at = here?.Path ?? string.Empty;
            _sidebarView.SelectedKey = _find.Length > 0 ? string.Empty : at;
            // only once per page, doing it on every refresh would yank the bloody column back under your scroll - xlinka
            if (_revealed != at)
                _sidebarView.RevealItem(at);
            _revealed = at;
            _sidebarView.RefreshValues();
        }
        if (here != null)
            _place?.Show(NameOf(here).Resolve(), interactable: true);
    }

    internal void ToggleOpener(SettingsOpener opener)
    {
        if (!opener.Interactable)
            return;
        opener.Open = !opener.Open;
        _entryView?.HoldPlace();
        Recompose();
        if (opener.Open)
            RevealInside(opener.Inside, opener.Key);
        MarkDirty();
    }

    private void RevealInside(string path, string opened)
    {
        var rows = new List<ListingItem>();
        _pageSource?.Compose(path, rows);
        if (rows.Count > 0)
            _entryView?.RevealItem(rows[^1].Key, opened);
    }
}
