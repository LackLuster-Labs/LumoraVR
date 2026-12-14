// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System.Collections.Generic;
using Helio.UI;
using Helio.UI.Listing;
using Lumora.Core.Localization;
using Lumora.Core.Math;

namespace Lumora.Core.Components.UI;

// the simple world browser: one search box, then shelves of worlds. a card opens the world's own page
[ComponentCategory("Hidden")]
[UserspaceOnly]
public sealed class QuickWorldsPage : QuickPage
{
    private const float SearchHeight = 40f;
    private const float AreaTop = SearchHeight + 12f;
    private const float ShelfGap = 18f;
    private const float ClearSize = 28f;

    private enum Shelf
    {
        Friends,
        Now,
        Popular,
        Saved,
        Recent,
    }

    private TextInput? _search;
    private Slot? _clear;
    private Slot? _paste;
    private Slot? _content;
    private RectTransform? _contentRect;
    private ScrollRect? _scroll;
    private DashScrollbar? _bar;
    private Text? _offline;
    private readonly QuickWorldShelf?[] _shelves = new QuickWorldShelf?[5];
    private QuickWorldShelf? _results;
    private bool _dirty = true;

    public override LocaleText Title => QuickWorldLocale.Title;

    internal QuickWorldFeed? Feed => Menu?.WorldFeed;
    internal TextInput? SearchField => _search;
    internal Slot? ClearSlot => _clear;
    internal Slot? PasteSlot => _paste;
    internal QuickWorldShelf? Results => _results;
    internal QuickWorldShelf? FriendShelf => _shelves[(int)Shelf.Friends];
    internal QuickWorldShelf? NowShelf => _shelves[(int)Shelf.Now];
    internal QuickWorldShelf? PopularShelf => _shelves[(int)Shelf.Popular];
    internal QuickWorldShelf? SavedShelf => _shelves[(int)Shelf.Saved];
    internal QuickWorldShelf? RecentShelf => _shelves[(int)Shelf.Recent];
    public string OfflineShown => _offline != null && _offline.Slot.ActiveSelf.Value ? _offline.Content.Value : string.Empty;

    protected override void Build(Slot root, Dashboard dash)
    {
        var searchHost = Band(root, "Search", 0f, SearchHeight, 0f, SearchHeight + 8f);
        _search = DashTextField.Attach(searchHost, Regular(dash), DashTheme.FontBody, QuickWorldLocale.Search.Resolve(), 64);
        _search.EditingChanged += (_, text) => Typed(text);
        _search.Text.OnChanged += _ => Typed(_search.Text.Value ?? string.Empty);
        _search.EditingFinished += (_, text) =>
        {
            Typed(text);
            Feed?.SearchNow();
        };
        _clear = SettingsUI.Child(searchHost, "Clear", new float2(1f, 0.5f), new float2(1f, 0.5f),
            new float2(-(ClearSize + 6f), -ClearSize * 0.5f), new float2(-6f, ClearSize * 0.5f));
        IconButton(dash, _clear, "close", QuickWorldLocale.ClearSearch, () =>
        {
            if (_search != null)
                _search.Text.Value = string.Empty;
        });
        _clear.ActiveSelf.Value = false;
        // an empty box offers the clipboard where a full one offers Clear, a headset or a phone has no Ctrl+V
        _paste = SettingsUI.Child(searchHost, "Paste", new float2(1f, 0.5f), new float2(1f, 0.5f),
            new float2(-(ClearSize + 6f), -ClearSize * 0.5f), new float2(-6f, ClearSize * 0.5f));
        IconButton(dash, _paste, "paste", QuickWorldLocale.PasteSearch, PasteSearch);
        _paste.ActiveSelf.Value = TextInput.ClipboardAvailable;
        var refresh = SettingsUI.Child(root, "Refresh", new float2(1f, 1f), new float2(1f, 1f),
            new float2(-SearchHeight, -SearchHeight), float2.Zero);
        IconButton(dash, refresh, "refresh", QuickWorldLocale.Refresh, () =>
        {
            Feed?.Refresh();
            _dirty = true;
        });

        var area = SettingsUI.Fill(root, "Area", 0f, 0f, 0f, AreaTop);
        var viewport = SettingsUI.Fill(area, "Viewport", 0f, 0f, DashScrollbar.Width + 8f, 0f);
        viewport.AttachComponent<Mask>().ShowShape.Value = false;
        _scroll = viewport.AttachComponent<ScrollRect>();
        _scroll.ScrollSensitivity.Value = new float2(1f, 1f);
        _content = SettingsUI.Child(viewport, "Shelves", new float2(0f, 1f), new float2(1f, 1f), new float2(0f, -200f), float2.Zero);
        _contentRect = SettingsUI.Rect(_content);
        if (Canvas.ScrollRenderOffset)
            _content.AttachComponent<DrawBatchRoot>().ScrollContent = true;
        _scroll.Content.Target = _contentRect;
        _bar = DashScrollbar.OnRightEdge(area, 0f, 0f, 0f);
        _bar.Bind(_scroll, SettingsUI.Rect(viewport), _contentRect, () => Slot.GetComponentInParents<Canvas>()?.MarkLayoutDirty());

        _offline = SettingsUI.Label(_content, "Offline", Regular(dash), DashTheme.FontSmall, DashTheme.Warning, TextHorizontalAlignment.Left,
            new float2(0f, 1f), new float2(1f, 1f), new float2(2f, -24f), new float2(0f, 0f));
        _offline.HitTarget.Value = false;
        LocaleTextRegistry.Bind(_offline, QuickWorldLocale.Offline);
        _offline.Slot.ActiveSelf.Value = false;

        LocaleText[] titles = { QuickWorldLocale.ShelfFriends, QuickWorldLocale.ShelfNow, QuickWorldLocale.ShelfPopular,
            QuickWorldLocale.ShelfSaved, QuickWorldLocale.ShelfRecent };
        for (int i = 0; i < _shelves.Length; i++)
        {
            var host = SettingsUI.Child(_content, ((Shelf)i).ToString(), new float2(0f, 1f), new float2(1f, 1f), float2.Zero, float2.Zero);
            var shelf = new QuickWorldShelf(dash, host, 1, Open);
            shelf.SetTitle(titles[i]);
            _shelves[i] = shelf;
        }
        var resultsHost = SettingsUI.Child(_content, "Results", new float2(0f, 1f), new float2(1f, 1f), float2.Zero, float2.Zero);
        _results = new QuickWorldShelf(dash, resultsHost, 2, Open);
        resultsHost.ActiveSelf.Value = false;
    }

    private void IconButton(Dashboard dash, Slot host, string icon, in LocaleText tip, System.Action press)
    {
        host.AttachComponent<DrawBatchRoot>();
        var plate = SettingsUI.Panel(host, DashTheme.GlassCard, DashTheme.Outline, DashTheme.RadiusControl);
        var glyph = QuickCentre.Glyph(QuickCentre.Row(host, "Group", 0f), dash, "Glyph", icon, 16f, DashTheme.TextDim);
        var button = host.AttachComponent<RoundedButton>();
        button.CornerRadius.Value = DashTheme.RadiusControl;
        button.Tip.Value = tip.Resolve();
        button.Clicked += (_, _) => press();
        button.HoverEntered += _ => { SettingsUI.SetFill(plate, DashTheme.GlassCardHover); SettingsUI.SetTint(glyph, DashTheme.Text); };
        button.HoverExited += _ => { SettingsUI.SetFill(plate, DashTheme.GlassCard); SettingsUI.SetTint(glyph, DashTheme.TextDim); };
    }

    // first line only, a copied paragraph would search for all of it
    private void PasteSearch()
    {
        if (_search == null)
            return;
        string text = Engine.Current?.InputInterface?.ClipboardText?.GetText() ?? string.Empty;
        int lineEnd = text.IndexOfAny(new[] { '\r', '\n' });
        if (lineEnd >= 0)
            text = text.Substring(0, lineEnd);
        text = text.Trim();
        int most = _search.MaxLength.Value;
        if (most > 0 && text.Length > most)
            text = text.Substring(0, most);
        if (text.Length > 0)
            _search.Text.Value = text;
    }

    private void Typed(string text)
    {
        var feed = Feed;
        if (feed == null)
            return;
        string before = feed.SearchText;
        feed.Type(text);
        if (_clear != null)
            ListingStyle.SetActive(_clear, text.Length > 0);
        if (_paste != null)
            ListingStyle.SetActive(_paste, text.Length == 0 && TextInput.ClipboardAvailable);
        if (before != feed.SearchText)
        {
            _results?.ResetPage();
            _dirty = true;
        }
    }

    private void Open(QuickWorldEntry entry) => Menu?.OpenWorld(entry);

    protected override void OnShown()
    {
        Feed?.Wake();
        _dirty = true;
        Redraw();
    }

    protected override void Poll()
    {
        var feed = Feed;
        if (feed == null || _content == null)
            return;
        if (feed.Tick(PollInterval))
            _dirty = true;
        Redraw();
        foreach (var shelf in _shelves)
        {
            if (shelf!.Slot.ActiveSelf.Value)
                shelf.RefreshPictures();
        }
        if (_results!.Slot.ActiveSelf.Value)
            _results.RefreshPictures();
    }

    // shelves are rebuilt from the feed only when something moved, a picture landing only redraws the cards
    private void Redraw()
    {
        var feed = Feed;
        if (!_dirty || feed == null || _content == null)
            return;
        _dirty = false;
        bool searching = feed.SearchText.Length > 0;
        float top = 0f;
        bool offline = !feed.Reachable;
        ListingStyle.SetActive(_offline!.Slot, offline);
        if (offline)
            top += 30f;

        if (searching)
        {
            foreach (var shelf in _shelves)
                ListingStyle.SetActive(shelf!.Slot, false);
            var results = feed.Results();
            string empty = feed.Searching ? QuickWorldLocale.Searching.Resolve()
                : feed.SearchError != null && results.Count == 0 ? QuickWorldLocale.Offline.Resolve()
                : QuickWorldLocale.NoResults(feed.SearchText).Resolve();
            _results!.SetTitleText(QuickWorldLocale.Results(feed.SearchText).Resolve());
            _results.Set(results, CreatorOrPeople, empty, feed.Pictures, feed.Faces);
            ListingStyle.SetActive(_results.Slot, true);
            top = Place(_results, top);
        }
        else
        {
            ListingStyle.SetActive(_results!.Slot, false);
            bool signedIn = feed.SignedIn;
            Fill(Shelf.Friends, feed.FriendShelf(), FriendsMeta, string.Empty, hideEmpty: true);
            Fill(Shelf.Now, feed.NowShelf(), CreatorOrPeople, offline ? string.Empty : QuickWorldLocale.NowEmpty.Resolve(), hideEmpty: false);
            // the banner over the shelves already says the list can't be reached
            Fill(Shelf.Popular, feed.PopularShelf(), CreatorOrPeople,
                !feed.PopularAsked ? QuickWorldLocale.Loading.Resolve() : feed.PopularError != null && !offline ? QuickWorldLocale.Offline.Resolve() : string.Empty,
                hideEmpty: feed.PopularAsked && (feed.PopularError == null || offline));
            Fill(Shelf.Saved, signedIn ? feed.SavedShelf() : new List<QuickWorldEntry>(), CreatorOrPeople,
                signedIn ? QuickWorldLocale.SavedEmpty.Resolve() : QuickWorldLocale.SignedOut.Resolve(), hideEmpty: false);
            Fill(Shelf.Recent, signedIn ? feed.RecentShelf() : new List<QuickWorldEntry>(), VisitedMeta,
                QuickWorldLocale.RecentEmpty.Resolve(), hideEmpty: !signedIn);
            foreach (var shelf in _shelves)
            {
                if (shelf!.Slot.ActiveSelf.Value)
                    top = Place(shelf, top);
            }
        }
        SettingsUI.SetOffsets(_contentRect!, new float2(0f, -System.MathF.Max(top, 1f)), float2.Zero);
        Slot.GetComponentInParents<Canvas>()?.MarkLayoutDirty();
    }

    private void Fill(Shelf which, List<QuickWorldEntry> entries, System.Func<QuickWorldEntry, string> meta, string empty, bool hideEmpty)
    {
        var shelf = _shelves[(int)which]!;
        var feed = Feed!;
        shelf.Set(entries, meta, empty, feed.Pictures, feed.Faces);
        ListingStyle.SetActive(shelf.Slot, entries.Count > 0 || !hideEmpty);
    }

    private static float Place(QuickWorldShelf shelf, float top)
    {
        float height = shelf.Height;
        SettingsUI.SetOffsets(SettingsUI.Rect(shelf.Slot), new float2(0f, -(top + height)), new float2(0f, -top));
        return top + height + ShelfGap;
    }

    private static string FriendsMeta(QuickWorldEntry entry) => QuickWorldWords.FriendsLine(entry);

    private static string CreatorOrPeople(QuickWorldEntry entry) => QuickWorldWords.CreatorLine(entry);

    private static string VisitedMeta(QuickWorldEntry entry)
        => entry.Recent != null ? QuickWorldWords.VisitedLine(entry.Recent.VisitedAt) : QuickWorldWords.CreatorLine(entry);
}
