// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using System.Globalization;
using Helio.UI.Listing;
using Lumora.Core.Localization;

namespace Lumora.Core.Components.UI;

// the rows found only point at the real ones, a press opens the page, scrolls there and lights the row up - xlinka
public sealed partial class SettingsScreen
{
    private const string KindFound = "settingsfound";
    private const float GlowFor = 2.2f;
    private const float GlowFade = 0.7f;

    private static readonly LocaleText FindTitle = "Settings.Find".AsLocale("Find a setting");
    private static readonly char[] Spaces = { ' ', '\t', ',' };

    private readonly Dictionary<string, float> _leftAt = new(StringComparer.Ordinal);
    private string _find = string.Empty;
    private string? _glowKey;
    private float _glowLeft;

    private void Find(string text)
    {
        text = text.Trim();
        if (text == _find || _entryView == null)
            return;
        bool was = _find.Length > 0;
        _find = text;
        if (text.Length == 0)
        {
            _entryView.SetPath(OnFolds ? SettingsFoldSource.Path : _activeCategory);
            ComeBackTo(_activeCategory);
        }
        else if (!was)
        {
            CancelPendingRebind();
            LeaveAt(_activeCategory);
            Recompose();
            _entryView.SetPath(SettingsPageSource.FindPath);
        }
        else
        {
            Recompose();
            _entryView.ResetToTop();
        }
        // no page is selected while search results show
        if (_sidebarView != null)
            _sidebarView.SelectedKey = text.Length > 0 ? string.Empty : Here?.Path ?? string.Empty;
        ShowHead();
        MarkDirty();
    }

    // true while the small menu shows its folded list and not a page opened from it
    private bool OnFolds => Folded && (_activeCategory.Length == 0 || PageAt(_activeCategory) is { Parent.Length: 0 });

    private void StopFinding()
    {
        if (_find.Length == 0)
            return;
        _find = string.Empty;
        _finder?.Clear();
    }

    private void LeaveAt(string path)
    {
        if (_entryView?.Scroll is { } scroll)
            _leftAt[path] = scroll.AbsolutePosition.y;
    }

    private void ComeBackTo(string path)
    {
        if (_leftAt.TryGetValue(path, out float at) && at > 0f)
            _entryView?.ShowAt(at);
    }

    private void Recompose()
    {
        _pageSource?.Recompose();
        _fold?.Recompose();
    }

    private string DescribeFound()
    {
        int count = 0;
        foreach (var item in FoundRows())
            count += item.Kind == KindFound ? 1 : 0;
        return (count == 0
            ? "Settings.Find.None".AsLocale("Nothing found for \"{0}\". Try another word", _find)
            : "Settings.Find.Count".AsLocale("{0, plural, one {# setting} other {# settings}} for \"{1}\"", count, _find)).Resolve();
    }

    // 0 = every word is a whole word of the name, 1 = every word starts one in the name, 2 = same with the page name
    // added, 3 = anywhere in the name or hint, 4 = only the page name matches
    private const int Ranks = 5;

    private enum Fit
    {
        Anywhere,
        Start,
        Whole,
    }

    private sealed class FoundPage
    {
        public required SettingsPage Page;
        public int Best = Ranks;
        public readonly List<(int Rank, ListingItem Item)> Rows = new();
    }

    private IReadOnlyList<ListingItem> _found = Array.Empty<ListingItem>();
    private (string Find, int Version, string Locale) _foundFor;

    // cached, both the list and the count above it ask
    private IReadOnlyList<ListingItem> FoundRows()
    {
        var wanted = (_find, _pageSource?.Version ?? 0, LocaleManager.CurrentLocale);
        if (_foundFor != wanted)
        {
            _foundFor = wanted;
            _found = LookEverywhere();
        }
        return _found;
    }

    private IReadOnlyList<ListingItem> LookEverywhere()
    {
        var words = _find.Split(Spaces, StringSplitOptions.RemoveEmptyEntries);
        var rows = new List<ListingItem>();
        if (words.Length == 0)
            return rows;
        var pages = new List<FoundPage>();
        foreach (var category in PagesUnder(string.Empty))
        {
            pages.Add(LookOn(category, words));
            foreach (var page in PagesUnder(category.Path))
                pages.Add(LookOn(page, words));
        }
        for (int rank = 0; rank < Ranks; rank++)
        {
            foreach (var page in pages)
            {
                if (page.Best != rank)
                    continue;
                rows.Add(new ListingHeader("find.h." + page.Page.Path, NameOf(page.Page)));
                // rows that only match by page name are noise when better ones exist
                int worst = page.Best == Ranks - 1 ? Ranks - 1 : Ranks - 2;
                for (int at = page.Best; at <= worst; at++)
                {
                    foreach (var row in page.Rows)
                    {
                        if (row.Rank == at)
                            rows.Add(row.Item);
                    }
                }
            }
        }
        return rows;
    }

    private FoundPage LookOn(SettingsPage page, string[] words)
    {
        var found = new FoundPage { Page = page };
        string title = page.Title.Resolve();
        string place = PageAt(page.Parent) is { } parent ? parent.Title.Resolve() + " " + title : title;
        if (HasAll(words, title, Fit.Anywhere))
            Offer("page", title, page.CardLine, string.Empty, new SettingsFind(page, null, null, null, page.CardLine));
        _pageSource!.EveryRow(page.Path, (item, inside) =>
        {
            if (item.Kind is KindBindRow or KindBindSection or KindBindSearch || item.LabelText.IsEmpty)
                return;
            string hint = item.DetailText.IsEmpty || item is ListingLabel { Read: null, Interactable: true } ? string.Empty : item.Detail;
            Offer(item.Key, item.Label, hint, inside?.Label ?? string.Empty, new SettingsFind(page, item, inside, null, hint));
        });
        // folded keybinds arent in the pages rows, so search the sheet
        if (SheetAt(page.Path) is { } sheet && BindingMap is { } map)
        {
            foreach (var section in sheet.Sections)
            {
                foreach (var row in section.Rows)
                {
                    if (BindList.Lists(map, sheet.Page, row.Action))
                        Offer(row.Item.Key, row.Item.Label, row.Item.Detail, section.Item.Label, new SettingsFind(page, row.Item, null, section, row.Item.Detail));
                }
            }
        }
        return found;

        void Offer(string key, string label, string hint, string around, SettingsFind find)
        {
            string near = label + " " + hint + " " + around;
            if (!HasAll(words, near + " " + place, Fit.Anywhere))
                return;
            int rank = !HasAny(words, near) ? 4
                : !HasAny(words, label) ? 3
                : HasAll(words, label, Fit.Whole) ? 0
                : HasAll(words, label, Fit.Start) ? 1
                : HasAll(words, label + " " + place, Fit.Start) ? 2
                : 3;
            found.Best = System.Math.Min(found.Best, rank);
            found.Rows.Add((rank, new ListingCustom("find." + page.Path + "." + key, KindFound, label) { Tag = find }));
        }
    }

    private static bool HasAll(string[] words, string text, Fit fit)
    {
        foreach (string word in words)
        {
            if (!Has(text, word, fit))
                return false;
        }
        return true;
    }

    private static bool HasAny(string[] words, string text)
    {
        foreach (string word in words)
        {
            if (Has(text, word, Fit.Anywhere))
                return true;
        }
        return false;
    }

    private static bool Has(string text, string word, Fit fit)
    {
        var compare = CultureInfo.CurrentCulture.CompareInfo;
        const CompareOptions loose = CompareOptions.IgnoreCase | CompareOptions.IgnoreNonSpace;
        for (int at = compare.IndexOf(text, word, loose); at >= 0; at = at + 1 < text.Length ? compare.IndexOf(text, word, at + 1, loose) : -1)
        {
            // scripts without spaces have no word boundaries to check
            if (fit == Fit.Anywhere || text[at] >= 0x2E80)
                return true;
            int end = at + word.Length;
            if ((at == 0 || !char.IsLetterOrDigit(text[at - 1])) && (fit == Fit.Start || end >= text.Length || !char.IsLetterOrDigit(text[end])))
                return true;
        }
        return false;
    }

    private void GoToFirst()
    {
        foreach (var item in FoundRows())
        {
            if (item.Tag is not SettingsFind find)
                continue;
            GoToFound(find);
            return;
        }
    }

    private void GoToFound(SettingsFind find)
    {
        OpenPage(find.Page.Path);
        if (find.Row != null)
            PointOut(find.Page.Path, find.Row, find.Inside, find.Section);
    }

    private void PointOut(string path, ListingItem row, SettingsOpener? inside, BindSection? section)
    {
        for (var opener = inside; opener != null; opener = opener.Within)
            opener.Open = true;
        if (section is { Open: false })
            ToggleSection(section);
        Recompose();
        string key = _pageSource!.KeyOfRow(path, row.Key);
        _entryView?.ShowItem(key, SettingsMetrics.SectionHeight + SettingsMetrics.RowHeight);
        _glowKey = key;
        _glowLeft = GlowFor;
        _entryView?.PointOut(key, 1f);
        MarkDirty();
    }

    private void FadeFound(float delta)
    {
        if (_glowKey == null)
            return;
        _glowLeft -= delta;
        // in steps, every one draws the row again
        const float steps = 12f;
        float glow = MathF.Ceiling(System.Math.Clamp(_glowLeft / GlowFade, 0f, 1f) * steps) / steps;
        _entryView?.PointOut(_glowKey, glow);
        if (glow <= 0f)
            _glowKey = null;
    }
}
