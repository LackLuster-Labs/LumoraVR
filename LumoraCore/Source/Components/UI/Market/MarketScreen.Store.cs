// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using System.Globalization;
using Helio.UI;
using Helio.UI.Listing;
using Lumora.Core.Components.UI.Worlds;
using Lumora.Core.Localization;
using Lumora.Core.Math;
using Lumora.Nexus.Cloud.Cdn;

namespace Lumora.Core.Components.UI;

public sealed partial class MarketScreen
{
    private const float BannerLeast = 120f;
    private const float BannerMost = 210f;
    private const float StorePicture = 92f;
    private const float PictureRing = 4f;
    private const float StoreActionWidth = 150f;

    private Slot? _storeView;
    private BigPane? _storePane;
    private Slot? _bannerStandIn;
    private RawImage? _banner;
    private Slot? _storeBack;
    private Slot? _storePictureSlot;
    private RawImage? _storePicture;
    private Slot? _storePictureStandIn;
    private Text? _storeTitle;
    private Text? _storeLine;
    private Text? _storeAbout;
    private Text? _storeYours;
    private BigAction? _storeEdit;
    private BigAction? _storeReport;
    private readonly List<PickChip> _storeKinds = new();
    private Slot? _storeKindsHost;
    private MarketGrid? _storeGrid;
    private BigEmpty? _storeNote;
    private Slot? _storeNoteHost;
    private BigTitleRow? _storeSearch;
    private string? _storeId;
    private string? _storeKind;
    private string _storeText = string.Empty;

    private void BuildStore(Dashboard dash, Slot content)
    {
        _storeView = SettingsUI.Fill(content, "Store");
        _storePane = new BigPane(SettingsUI.Fill(_storeView, "Body", Side, 0f, Side, PadTop), DashWindow.GripSize);
        var body = _storePane.Content;

        var banner = Part(body, "Banner");
        banner.AttachComponent<DrawBatchRoot>();
        _bannerStandIn = SettingsUI.Fill(banner, "StandIn");
        SettingsUI.Panel(_bannerStandIn, BigPaint.Soft(MarketLook.Hue), BigPaint.CardRim, DashTheme.RadiusCard);
        _banner = SettingsUI.Fill(banner, "Picture").AttachComponent<RawImage>();
        _banner.Cover.Value = true;
        _banner.CornerRadius.Value = DashTheme.RadiusCard;
        _banner.HitTarget.Value = false;
        _banner.Slot.ActiveSelf.Value = false;
        _storeBack = SettingsUI.Child(banner, "Back", new float2(0f, 1f), new float2(0f, 1f), new float2(12f, -44f), new float2(44f, -12f));
        BigTitleRow.IconButton(dash, _storeBack, "back", 14f, QuickLocale.Back, () => Back(), plated: true);

        _storePictureSlot = Part(body, "Picture");
        _storePictureSlot.AttachComponent<DrawBatchRoot>();
        var ring = SettingsUI.Panel(_storePictureSlot, DashTheme.Panel, DashTheme.Panel, StorePicture * 0.5f + PictureRing);
        ring.OutlineThickness.Value = PictureRing;
        var inner = SettingsUI.Fill(_storePictureSlot, "Inner", PictureRing, PictureRing, PictureRing, PictureRing);
        _storePictureStandIn = SettingsUI.Fill(inner, "StandIn");
        SettingsUI.Panel(_storePictureStandIn, DashTheme.Field, color.Transparent, StorePicture * 0.5f);
        var glyph = SettingsUI.Child(_storePictureStandIn, "Glyph", float2.Zero, float2.One, new float2(26f, 26f), new float2(-26f, -26f)).AttachComponent<Image>();
        glyph.Texture.Target = dash.IconProvider("market");
        glyph.PreserveAspect.Value = true;
        glyph.HitTarget.Value = false;
        glyph.Tint.Value = MarketLook.Hue;
        _storePicture = SettingsUI.Fill(inner, "Picture").AttachComponent<RawImage>();
        _storePicture.Cover.Value = true;
        _storePicture.CornerRadius.Value = StorePicture * 0.5f;
        _storePicture.HitTarget.Value = false;
        _storePicture.Slot.ActiveSelf.Value = false;

        _storeTitle = Words(body, "Name", BoldFont, 22f, DashTheme.Text);
        _storeLine = Words(body, "Line", BodyFont, 13f, DashTheme.TextDim);
        _storeYours = Words(body, "Yours", SemiboldFont, 12.5f, MarketLook.Hue);
        _storeAbout = Words(body, "About", BodyFont, 13.5f, DashTheme.Text);
        _storeAbout.WordWrap.Value = true;
        _storeAbout.Ellipsis.Value = false;
        _storeAbout.VerticalAlignment.Value = TextVerticalAlignment.Top;
        _storeEdit = new BigAction(dash, Part(body, "Edit"), "pencil", MarketLocale.StoreEdit, MarketLook.Hue, BigAction.Look.Main, EditStore, centred: true);
        _storeReport = new BigAction(dash, Part(body, "Report"), "alert", ReportLocale.Report, ActionColour.Of(ActionColour.Report), BigAction.Look.Plain,
            () =>
            {
                if (_storeId != null)
                    OpenStoreReport(_storeId);
            }, centred: true);

        _storeSearch = new BigTitleRow(dash, Part(body, "Search"), () => Back(), MarketLocale.StoreSearch, StoreTyped, () => _drawn = -1);
        _storeSearch.Set(string.Empty, string.Empty, back: false);
        _storeKindsHost = Part(body, "Kinds");
        AddStoreKind(dash, null, MarketLocale.StoreAll);
        foreach (var kind in MarketLook.Kinds)
            AddStoreKind(dash, kind, MarketLook.Many(kind));
        _storeGrid = new MarketGrid(dash, Part(body, "Grid"), OpenItem);
        _storeNoteHost = Part(body, "Note");
        _storeNote = new BigEmpty(dash, _storeNoteHost, MarketLook.Hue);
        _storeView.ActiveSelf.Value = false;
    }

    private void AddStoreKind(Dashboard dash, string? kind, in LocaleText word)
    {
        var chip = new PickChip(dash, _storeKindsHost!, "Kind" + _storeKinds.Count, word.Resolve(), MarketLook.Hue, () =>
        {
            _storeKind = kind;
            _drawn = -1;
        });
        _storeKinds.Add(chip);
    }

    public void OpenStore(string idOrHandle)
    {
        if (_view != View.Store)
            _before = _view;
        if (_storeId != idOrHandle)
        {
            _storeKind = null;
            _storeText = string.Empty;
            _storeSearch?.Clear();
            _storePane?.ToTop();
        }
        _storeId = idOrHandle;
        Feed.Store(idOrHandle, out _);
        Enter(View.Store);
    }

    private void StoreTyped(string text)
    {
        string trimmed = text.Trim();
        if (trimmed == _storeText)
            return;
        _storeText = trimmed;
        _drawn = -1;
    }

    private void PollStore(MarketFeed feed, bool changed)
    {
        if (_storeId == null)
            return;
        var store = feed.Store(_storeId, out var state);
        ShowStorePictures(feed, store);
        _storeGrid?.Refresh();
        if (changed)
            DrawStore(feed, store, state);
    }

    private void ShowStorePictures(MarketFeed feed, MarketStore? store)
    {
        if (store == null)
            return;
        var banner = feed.Picture(MarketFeed.BannerKey(store.Id));
        if (!ReferenceEquals(_banner!.Texture.Target, banner))
            _banner.Texture.Target = banner!;
        bool art = PeoplePictureCache.Ready(banner);
        ListingStyle.SetActive(_banner.Slot, art);
        ListingStyle.SetActive(_bannerStandIn!, !art);
        var picture = feed.Picture(MarketFeed.StoreKey(store.Id));
        if (!ReferenceEquals(_storePicture!.Texture.Target, picture))
            _storePicture.Texture.Target = picture!;
        bool face = PeoplePictureCache.Ready(picture);
        ListingStyle.SetActive(_storePicture.Slot, face);
        ListingStyle.SetActive(_storePictureStandIn!, !face);
    }

    private void DrawStore(MarketFeed feed, MarketStore? store, MarketFeed.State state)
    {
        ListingStyle.SetText(_storeTitle!, store?.Name ?? string.Empty);
        string since = store == null ? string.Empty : store.Created.ToLocalTime().ToString("MMMM yyyy", PlayerCulture.Current);
        ListingStyle.SetText(_storeLine!, store == null ? string.Empty
            : MarketLook.Handle(store.Handle) + "   ·   " + MarketLocale.StoreListed(store.Listed).Resolve() + "   ·   " + MarketLocale.StoreSince(since).Resolve());
        ListingStyle.SetText(_storeAbout!, store?.About ?? string.Empty);
        bool mine = store?.CanEdit == true;
        ListingStyle.SetActive(_storeEdit!.Slot, mine);
        ListingStyle.SetActive(_storeReport!.Slot, store != null && !mine);
        ListingStyle.SetActive(_storeYours!.Slot, mine);
        LocaleTextRegistry.Bind(_storeYours!, MarketLocale.StoreYours);
        for (int i = 0; i < _storeKinds.Count; i++)
            _storeKinds[i].Pick((i == 0 ? null : MarketLook.Kinds[i - 1]) == _storeKind);
        if (store != null)
            DrawStoreGrid(feed, feed.OfStore(store.Id, _storeKind, _storeText));
        else
        {
            ListingStyle.SetActive(_storeGrid!.Slot, false);
            ListingStyle.SetActive(_storeNoteHost!, true);
            if (state == MarketFeed.State.SignedOut)
                _storeNote!.Say(MarketLocale.SignedOut, "market", MarketLocale.SignIn, SignIn);
            else if (state == MarketFeed.State.Offline)
                _storeNote!.Say(MarketLocale.Offline, "alert", MarketLocale.Again, () => Feed.Store(_storeId!, out _));
            else
                _storeNote!.Say(MarketLocale.Loading, "market");
        }
        _laidFor = default;
    }

    private MarketFeed.Listing? _storeList;

    private void DrawStoreGrid(MarketFeed feed, MarketFeed.Listing list)
    {
        _storeList = list;
        bool any = list.State == MarketFeed.State.Ready && list.Cards.Count > 0;
        ListingStyle.SetActive(_storeGrid!.Slot, any);
        ListingStyle.SetActive(_storeNoteHost!, !any);
        if (!any)
        {
            switch (list.State)
            {
                case MarketFeed.State.Loading:
                    _storeNote!.Say(MarketLocale.Loading, "market");
                    break;
                case MarketFeed.State.Offline:
                    _storeNote!.Say(MarketLocale.Offline, "alert", MarketLocale.Again, () => Feed.Again(list));
                    break;
                default:
                    if (_storeText.Length > 0)
                        _storeNote!.Say(MarketLocale.StoreNoResults(_storeText), "inspect");
                    else
                        _storeNote!.Say(MarketLocale.StoreEmpty, _storeKind == null ? "market" : MarketLook.IconOf(_storeKind));
                    break;
            }
        }
    }

    private void LayStore(float width, float height)
    {
        if (_storePane == null)
            return;
        float paneHeight = MathF.Max(40f, height - PadTop);
        float bannerTall = System.Math.Clamp(MathF.Round(width / 4.2f), BannerLeast, BannerMost);
        SettingsUI.Place(_banner!.Slot.Parent!, 0f, 0f, width, bannerTall);
        float pictureTop = bannerTall - StorePicture * 0.42f;
        float picture = StorePicture + PictureRing * 2f;
        SettingsUI.Place(_storePictureSlot!, 18f, pictureTop, picture, picture);

        float x = 18f + picture + 16f;
        bool mine = _storeEdit!.Slot.ActiveSelf.Value;
        var action = mine ? _storeEdit : _storeReport!;
        float actionWidth = MathF.Min(StoreActionWidth, MathF.Max(110f, BigAction.WidthFor(action.Word) + 8f));
        float wordsWidth = MathF.Max(120f, width - x - actionWidth - 12f);
        float y = bannerTall + 10f;
        SettingsUI.Place(_storeTitle!.Slot, x, y, wordsWidth, 28f);
        SettingsUI.Place(action.Slot, width - actionWidth, y + 4f, actionWidth, BigAction.Height);
        y += 30f;
        SettingsUI.Place(_storeLine!.Slot, x, y, wordsWidth, 18f);
        y += 20f;
        if (_storeYours!.Slot.ActiveSelf.Value)
        {
            SettingsUI.Place(_storeYours.Slot, x, y, wordsWidth, 17f);
            y += 19f;
        }
        y = MathF.Max(y, pictureTop + picture) + 14f;

        int aboutLines = string.IsNullOrEmpty(_storeAbout!.Content.Value) ? 0 : BigAction.LinesFor(_storeAbout.Content.Value, 13.5f, width);
        SettingsUI.Place(_storeAbout.Slot, 0f, y, width, aboutLines * 19f + 4f);
        y += aboutLines * 19f + (aboutLines > 0 ? 18f : 4f);

        // the search sits at the end of the kind chips, a narrow page puts it on a line of its own above them. the row
        // keeps its search box at the bottom and an empty title over it, so it is placed by that box
        _storeSearch!.Layout(width);
        float box = BigTitleRow.SearchWidth;
        bool beside = width >= box + 320f;
        float drop = _storeSearch.Height - 32f;
        if (!beside)
        {
            SettingsUI.Place(_storeSearch.Slot, 0f, y - drop, width, _storeSearch.Height);
            y += 32f + 10f;
        }
        float chipsRoom = beside ? width - box - 16f : width;
        float chips = PickChip.Flow(_storeKinds, 0f, 0f, chipsRoom);
        SettingsUI.Place(_storeKindsHost!, 0f, y, chipsRoom, chips);
        if (beside)
        {
            SettingsUI.Place(_storeSearch.Slot, 0f, y - 2f - drop, width, _storeSearch.Height);
            chips = MathF.Max(chips, 30f);
        }
        y += chips + 16f;

        if (_storeGrid!.Slot.ActiveSelf.Value && _storeList != null)
        {
            float grid = _storeGrid.Lay(_storeList.Cards, Feed, width);
            SettingsUI.Place(_storeGrid.Slot, 0f, y, width, grid);
            y += grid + 12f;
        }
        else
        {
            SettingsUI.Place(_storeNoteHost!, 0f, y, width, 220f);
            y += 220f;
        }
        _storePane.SetHeight(y, paneHeight);
    }
}
