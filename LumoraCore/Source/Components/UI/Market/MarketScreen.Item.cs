// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using Helio.UI;
using Helio.UI.Listing;
using Lumora.Core.Assets;
using Lumora.Core.Components.UI.Worlds;
using Lumora.Core.Localization;
using Lumora.Core.Math;
using Lumora.Nexus.Cloud.Cdn;

namespace Lumora.Core.Components.UI;

public sealed partial class MarketScreen
{
    private const float ColumnGap = 22f;
    private const float StackUnder = 640f;
    private const float SpinMost = 420f;
    private const float StoreChipHeight = 46f;
    private const float StoreDisc = 32f;
    private const float CardPad = 14f;

    private Slot? _itemView;
    private BigTitleRow? _itemHead;
    private BigPane? _itemPane;
    private MarketSpin? _spin;
    private Slot? _storeChip;
    private RoundedPanel? _storeChipPlate;
    private RawImage? _storeDisc;
    private Slot? _storeDiscStandIn;
    private Text? _storeName;
    private Text? _storeHandle;
    private Text? _price;
    private Image? _priceGlyph;
    private Text? _priceNote;
    private BigGoButton? _go;
    private BigAction? _try;
    private BigAction? _inventory;
    private BigAction? _report;
    private BigAction? _withdraw;
    private Slot? _reviewCard;
    private RoundedPanel? _reviewPlate;
    private Image? _reviewGlyph;
    private Text? _reviewTitle;
    private Text? _reviewText;
    private MarketReviewLook.Stage _stage;
    private Slot? _lockCard;
    private Image? _lockGlyph;
    private Text? _lockText;
    private Text? _facts;
    private Text? _gets;
    private Slot? _tagsHost;
    private readonly List<PickChip> _tagChips = new();
    private Text? _about;
    private MarketCard? _item;

    private void BuildItem(Dashboard dash, Slot content)
    {
        _itemView = SettingsUI.Fill(content, "Item");
        var head = SettingsUI.Child(_itemView, "Head", new float2(0f, 1f), new float2(1f, 1f), new float2(Side, -(PadTop + 40f)), new float2(-Side, -PadTop));
        _itemHead = new BigTitleRow(dash, head, () => Back());
        _itemPane = new BigPane(SettingsUI.Fill(_itemView, "Body", Side, 0f, Side, PadTop + 40f + Gap), DashWindow.GripSize);
        var body = _itemPane.Content;

        _spin = new MarketSpin(dash, Part(body, "Spin"));

        _storeChip = Part(body, "Store");
        _storeChip.AttachComponent<DrawBatchRoot>();
        _storeChipPlate = SettingsUI.Panel(_storeChip, DashTheme.Surface, BigPaint.CardRim, DashTheme.RadiusCard);
        var disc = SettingsUI.Child(_storeChip, "Disc", new float2(0f, 0.5f), new float2(0f, 0.5f), new float2(8f, -StoreDisc * 0.5f), new float2(8f + StoreDisc, StoreDisc * 0.5f));
        _storeDiscStandIn = SettingsUI.Fill(disc, "StandIn");
        SettingsUI.Panel(_storeDiscStandIn, DashTheme.Field, BigPaint.CardRim, StoreDisc * 0.5f);
        var standGlyph = SettingsUI.Child(_storeDiscStandIn, "Glyph", float2.Zero, float2.One, new float2(8f, 8f), new float2(-8f, -8f)).AttachComponent<Image>();
        standGlyph.Texture.Target = dash.IconProvider("market");
        standGlyph.PreserveAspect.Value = true;
        standGlyph.HitTarget.Value = false;
        standGlyph.Tint.Value = MarketLook.Hue;
        _storeDisc = SettingsUI.Fill(disc, "Picture").AttachComponent<RawImage>();
        _storeDisc.Cover.Value = true;
        _storeDisc.CornerRadius.Value = StoreDisc * 0.5f;
        _storeDisc.HitTarget.Value = false;
        _storeDisc.Slot.ActiveSelf.Value = false;
        _storeName = SettingsUI.Label(_storeChip, "Name", SemiboldFont, 14f, DashTheme.Text, TextHorizontalAlignment.Left,
            float2.Zero, float2.One, new float2(8f + StoreDisc + 10f, 21f), new float2(-28f, -5f)).Shrinks();
        _storeName.HitTarget.Value = false;
        _storeHandle = SettingsUI.Label(_storeChip, "Handle", BodyFont, 12f, DashTheme.TextDim, TextHorizontalAlignment.Left,
            float2.Zero, float2.One, new float2(8f + StoreDisc + 10f, 5f), new float2(-28f, -23f)).Shrinks();
        _storeHandle.HitTarget.Value = false;
        var go = SettingsUI.Child(_storeChip, "Chevron", new float2(1f, 0.5f), new float2(1f, 0.5f), new float2(-22f, -6f), new float2(-10f, 6f)).AttachComponent<Image>();
        go.Texture.Target = dash.IconProvider("chevron-right");
        go.PreserveAspect.Value = true;
        go.HitTarget.Value = false;
        go.Tint.Value = DashTheme.TextMuted;
        var storeButton = _storeChip.AttachComponent<RoundedButton>();
        storeButton.CornerRadius.Value = DashTheme.RadiusCard;
        storeButton.Clicked += (_, _) =>
        {
            if (_item != null)
                OpenStore(_item.Store.Id);
        };
        storeButton.HoverEntered += _ => SettingsUI.SetPaint(_storeChipPlate, DashTheme.SurfaceHover, BigPaint.SoftRim(MarketLook.Hue));
        storeButton.HoverExited += _ => SettingsUI.SetPaint(_storeChipPlate, DashTheme.Surface, BigPaint.CardRim);

        _priceGlyph = Part(body, "PriceGlyph").AttachComponent<Image>();
        _priceGlyph.Texture.Target = dash.IconProvider("coin");
        _priceGlyph.PreserveAspect.Value = true;
        _priceGlyph.HitTarget.Value = false;
        _price = Words(body, "Price", BoldFont, 22f, DashTheme.Positive);
        _priceNote = Words(body, "PriceNote", SemiboldFont, 12.5f, DashTheme.Warning);

        _go = new BigGoButton(dash, Part(body, "Go"), "save", MarketLook.Hue, PressGo, () => { });
        _try = new BigAction(dash, Part(body, "Try"), "avatar", MarketLocale.Try(7), MarketLook.Hue, BigAction.Look.Main, PressTry, centred: true);
        _inventory = new BigAction(dash, Part(body, "Inventory"), "inventory", MarketLocale.OpenInventory, ActionColour.Of(ActionColour.Inventory), BigAction.Look.Plain,
            () => QuickActions.Inventory(_dashboard), centred: true);
        _report = new BigAction(dash, Part(body, "Report"), "alert", ReportLocale.Report, ActionColour.Of(ActionColour.Report), BigAction.Look.Plain, PressReport, centred: true);
        _withdraw = new BigAction(dash, Part(body, "Withdraw"), "undo", MarketLocale.Withdraw, MarketLook.Hue, BigAction.Look.Plain, PressWithdraw, centred: true);

        // the owner's own page while staff have something of it to look at
        _reviewCard = Part(body, "Review");
        _reviewCard.AttachComponent<DrawBatchRoot>();
        _reviewPlate = SettingsUI.Panel(_reviewCard, BigPaint.Card, BigPaint.CardRim, DashTheme.RadiusCard);
        _reviewGlyph = SettingsUI.Child(_reviewCard, "Glyph", new float2(0f, 1f), new float2(0f, 1f), new float2(CardPad, -(CardPad + 17f)), new float2(CardPad + 17f, -CardPad))
            .AttachComponent<Image>();
        _reviewGlyph.PreserveAspect.Value = true;
        _reviewGlyph.HitTarget.Value = false;
        _reviewTitle = SettingsUI.Label(_reviewCard, "Title", SemiboldFont, 14f, DashTheme.Text, TextHorizontalAlignment.Left,
            new float2(0f, 1f), new float2(1f, 1f), new float2(CardPad + 17f + 10f, -(CardPad + 18f)), new float2(-CardPad, -(CardPad - 1f)));
        _reviewTitle.HitTarget.Value = false;
        _reviewText = SettingsUI.Label(_reviewCard, "Text", BodyFont, 13f, DashTheme.TextDim, TextHorizontalAlignment.Left,
            float2.Zero, float2.One, new float2(CardPad + 17f + 10f, CardPad - 3f), new float2(-CardPad, -(CardPad + 22f)));
        _reviewText.WordWrap.Value = true;
        _reviewText.Ellipsis.Value = false;
        _reviewText.VerticalAlignment.Value = TextVerticalAlignment.Top;
        _reviewText.HitTarget.Value = false;

        _lockCard = Part(body, "Lock");
        _lockCard.AttachComponent<DrawBatchRoot>();
        SettingsUI.Panel(_lockCard, BigPaint.Card, BigPaint.CardRim, DashTheme.RadiusCard);
        _lockGlyph = SettingsUI.Child(_lockCard, "Glyph", new float2(0f, 0.5f), new float2(0f, 0.5f), new float2(CardPad, -8f), new float2(CardPad + 16f, 8f))
            .AttachComponent<Image>();
        _lockGlyph.PreserveAspect.Value = true;
        _lockGlyph.HitTarget.Value = false;
        _lockText = SettingsUI.Label(_lockCard, "Text", BodyFont, 13.5f, DashTheme.Text, TextHorizontalAlignment.Left,
            float2.Zero, float2.One, new float2(CardPad + 16f + 10f, CardPad - 2f), new float2(-CardPad, -(CardPad - 2f)));
        _lockText.WordWrap.Value = true;
        _lockText.Ellipsis.Value = false;
        _lockText.HitTarget.Value = false;

        _facts = Words(body, "Facts", BodyFont, 12.5f, DashTheme.TextDim);
        _gets = Words(body, "Gets", BodyFont, 12.5f, DashTheme.TextDim);
        _tagsHost = Part(body, "Tags");
        _about = Words(body, "About", BodyFont, 13.5f, DashTheme.Text);
        _about.WordWrap.Value = true;
        _about.Ellipsis.Value = false;
        _about.VerticalAlignment.Value = TextVerticalAlignment.Top;
        _itemView.ActiveSelf.Value = false;
    }

    private static Slot Part(Slot body, string name) => SettingsUI.Child(body, name, new float2(0f, 1f), new float2(0f, 1f), float2.Zero, float2.Zero);

    private static Text Words(Slot body, string name, IAssetProvider<FontSet>? font, float size, in color tint)
    {
        var text = SettingsUI.Label(body, name, font, size, tint, TextHorizontalAlignment.Left, new float2(0f, 1f), new float2(0f, 1f), float2.Zero, float2.Zero);
        text.HitTarget.Value = false;
        return text;
    }

    private void ShowItem(MarketCard card)
    {
        if (_item?.Id != card.Id)
            _itemPane?.ToTop();
        _item = card;
        Feed.OfferStorePicture(card.Store);
        Feed.Detail(card.Id, out _);
    }

    private void PollItem(MarketFeed feed, bool changed)
    {
        if (_item == null)
            return;
        var detail = feed.Detail(_item.Id, out var state);
        if (detail != null && !ReferenceEquals(detail, _item))
        {
            _item = detail;
            changed = true;
        }
        _spin?.Refresh();
        if (_storeDisc != null)
        {
            var picture = feed.Picture(MarketFeed.StoreKey(_item.Store.Id));
            if (!ReferenceEquals(_storeDisc.Texture.Target, picture))
                _storeDisc.Texture.Target = picture!;
            bool art = PeoplePictureCache.Ready(picture);
            ListingStyle.SetActive(_storeDisc.Slot, art);
            ListingStyle.SetActive(_storeDiscStandIn!, !art);
        }
        if (changed)
            DrawItem(feed, detail, state);
    }

    private void DrawItem(MarketFeed feed, MarketDetail? detail, MarketFeed.State state)
    {
        var card = _item!;
        _itemHead!.Set(card.Name, QuickWorldLocale.By(card.Store.Name).Resolve() + "  " + MarketLook.Handle(card.Store.Handle) + "  ·  " + MarketLook.One(card.Kind).Resolve(),
            back: true, search: false);
        _spin!.Bind(feed.Picture(MarketFeed.SpinKey(card.Id)), card.SpinFrames > 0 ? card.SpinFrames : 36, card.Kind);
        ListingStyle.SetText(_storeName!, card.Store.Name);
        ListingStyle.SetText(_storeHandle!, "@" + card.Store.Handle);

        bool paid = card.Price > 0;
        ListingStyle.SetActive(_priceGlyph!.Slot, paid);
        ListingStyle.SetText(_price!, paid ? MarketLocale.Price(MarketLook.Amount(card.Price), MarketLocale.CoinName).Resolve() : MarketLocale.Free.Resolve());
        ListingStyle.SetTextColor(_price!, paid ? DashTheme.TextMuted : DashTheme.Positive);
        SettingsUI.SetTint(_priceGlyph, BigPaint.Mix(DashTheme.Panel, MarketLook.Coin, 0.55f));
        ListingStyle.SetActive(_priceNote!.Slot, paid);
        if (paid)
            LocaleTextRegistry.Bind(_priceNote, MarketLocale.PaidLater);

        bool owned = card.Owned;
        bool getting = feed.Getting(card.Id);
        int version = detail?.Version ?? 0;
        int have = detail?.HaveVersion ?? 0;
        bool stale = owned && version > 0 && have > 0 && have < version;
        _stage = detail is { CanEdit: true } own ? MarketReviewLook.Of(own) : MarketReviewLook.Stage.Live;
        // nothing to get until staff let a first version through
        bool up = _stage is MarketReviewLook.Stage.Live or MarketReviewLook.Stage.Changes or MarketReviewLook.Stage.ChangesRejected;
        DrawReview(detail);
        ListingStyle.SetActive(_go!.Slot, !paid && up);
        ListingStyle.SetActive(_try!.Slot, paid && detail?.TrialDays is > 0);
        if (paid)
        {
            _try.Set(MarketLocale.Try(detail?.TrialDays ?? 7));
            _try.SetAvailable(false, MarketLocale.PaidLaterLine.Resolve());
        }
        else if (getting)
            _go.Set(MarketLocale.Getting.Resolve(), MarketLocale.GetNote.Resolve(), available: false);
        else if (stale)
            _go.Set(MarketLocale.Update.Resolve(), MarketLocale.UpdateNote(version, have).Resolve(), available: true);
        else if (owned && card.Kind == MarketKinds.Avatar)
            _go.Set(MarketLocale.Equip.Resolve(), MarketLocale.HaveNote.Resolve(), available: true);
        else if (owned)
            _go.Set(InventoryScreenLocale.Spawn.Resolve(), MarketLocale.HaveNote.Resolve(), available: true);
        else
            _go.Set(MarketLocale.Get.Resolve(), MarketLocale.GetNote.Resolve(), available: state != MarketFeed.State.Gone);
        _go.SetIcon(!owned || stale ? "save" : card.Kind == MarketKinds.Avatar ? "avatar" : "plus");
        bool withdraw = detail is { CanEdit: true } && MarketReviewLook.Pending(detail);
        ListingStyle.SetActive(_withdraw!.Slot, withdraw);
        _withdraw.SetAvailable(!getting);
        ListingStyle.SetActive(_inventory!.Slot, owned && card.Kind == MarketKinds.Avatar && !withdraw);

        _lockGlyph!.Texture.Target = _dashboard!.IconProvider(card.Locked ? "lock" : "key");
        SettingsUI.SetTint(_lockGlyph, card.Locked ? MarketLook.Hue : DashTheme.TextDim);
        LocaleTextRegistry.Bind(_lockText!, MarketLook.LockLine(card));

        string when = WorldAgo.Since(detail?.VersionAt ?? card.Updated);
        string version_ = detail != null ? MarketLocale.Version(detail.Version, when).Resolve() : when;
        ListingStyle.SetText(_facts!, detail != null && detail.Size > 0 ? MarketLocale.Facts(version_, MarketLook.Size(detail.Size)).Resolve() : version_);
        LocaleTextRegistry.Bind(_gets!, MarketLocale.Gets(card.Gets, MarketLook.Amount(card.Gets)));

        while (_tagChips.Count < card.Tags.Count)
        {
            int at = _tagChips.Count;
            _tagChips.Add(new PickChip(_dashboard, _tagsHost!, "Tag" + at, string.Empty, MarketLook.Hue, () => SearchTag(at)));
        }
        for (int i = 0; i < _tagChips.Count; i++)
        {
            bool shown = i < card.Tags.Count;
            ListingStyle.SetActive(_tagChips[i].Slot, shown);
            if (shown)
                _tagChips[i].SetWord(card.Tags[i]);
        }
        ListingStyle.SetText(_about!, detail?.Description ?? string.Empty);
        if (state == MarketFeed.State.Gone)
            Say(MarketLocale.Gone.Resolve(), warn: true);
        _laidFor = default;
    }

    private void DrawReview(MarketDetail? detail)
    {
        bool shown = _stage != MarketReviewLook.Stage.Live && detail != null;
        ListingStyle.SetActive(_reviewCard!, shown);
        if (!shown)
            return;
        bool refused = _stage is MarketReviewLook.Stage.Rejected or MarketReviewLook.Stage.ChangesRejected;
        var (word, ink) = _stage switch
        {
            MarketReviewLook.Stage.Rejected => (MarketLocale.ReviewRejected.Resolve(), DashTheme.Negative),
            MarketReviewLook.Stage.ChangesRejected => (MarketLocale.ReviewChangesRejected.Resolve(), DashTheme.Negative),
            _ => MarketReviewLook.Chip(_stage),
        };
        _reviewGlyph!.Texture.Target = _dashboard!.IconProvider(refused ? "alert" : "shield");
        SettingsUI.SetTint(_reviewGlyph, ink);
        SettingsUI.SetPaint(_reviewPlate!, BigPaint.Card, BigPaint.SoftRim(ink));
        ListingStyle.SetText(_reviewTitle!, word);
        ListingStyle.SetText(_reviewText!, _stage switch
        {
            MarketReviewLook.Stage.Waiting => MarketLocale.ReviewWaitingCard.Resolve(),
            MarketReviewLook.Stage.Changes => MarketLocale.ReviewChangesCard.Resolve(),
            MarketReviewLook.Stage.Rejected => MarketReviewLook.Why(detail!.Review),
            MarketReviewLook.Stage.ChangesRejected => MarketReviewLook.Why(detail!.Review) + " " + MarketLocale.ReviewKept.Resolve(),
            _ => MarketReviewLook.Line(detail!),
        });
    }

    private void PressWithdraw()
    {
        if (_item == null)
            return;
        string name = _item.Name;
        Feed.Withdraw(_item.Id, error => Say(error == null ? MarketLocale.Withdrawn(name).Resolve() : Market.MarketWords.Problem(error, null), warn: error != null));
    }

    private void SearchTag(int index)
    {
        if (_item == null || index >= _item.Tags.Count || _head?.Search is not { } box)
            return;
        string tag = _item.Tags[index];
        _kind = _item.Kind;
        Enter(View.Shelves);
        box.Text.Value = tag;
    }

    private void LayItem(float width, float height)
    {
        if (_itemHead == null || _item == null)
            return;
        _itemHead.Layout(width);
        float top = PadTop + _itemHead.Height + Gap;
        SettingsUI.SetOffsets(SettingsUI.Rect(_itemHead.Slot), new float2(Side, -(PadTop + _itemHead.Height)), new float2(-Side, -PadTop));
        SettingsUI.SetOffsets(SettingsUI.Rect(_itemPane!.Slot), new float2(Side, 0f), new float2(-Side, -top));
        float paneHeight = MathF.Max(40f, height - top);

        bool stacked = width < StackUnder;
        float side = stacked ? MathF.Min(width, 360f) : MathF.Min(SpinMost, MathF.Min(MathF.Round(width * 0.46f), paneHeight - 30f));
        side = MathF.Max(180f, side);
        _spin!.Layout(side);
        SettingsUI.Place(_spin.Slot, stacked ? (width - side) * 0.5f : 0f, 0f, side, _spin.Height);
        float x = stacked ? 0f : side + ColumnGap;
        float y = stacked ? _spin.Height + 18f : 0f;
        float column = width - x;

        SettingsUI.Place(_storeChip!, x, y, MathF.Min(column, StoreChipWidth()), StoreChipHeight);
        y += StoreChipHeight + 14f;

        bool paid = _item.Price > 0;
        if (paid)
        {
            SettingsUI.Place(_priceGlyph!.Slot, x, y + 4f, 20f, 20f);
            SettingsUI.Place(_price!.Slot, x + 28f, y, column - 28f, 28f);
            y += 30f;
            SettingsUI.Place(_priceNote!.Slot, x, y, column, 18f);
            y += 26f;
            SettingsUI.Place(_try!.Slot, x, y, column, BigAction.Height + 4f);
            y += BigAction.Height + 4f + 12f;
        }
        else
        {
            SettingsUI.Place(_price!.Slot, x, y, column, 28f);
            y += 36f;
            if (_go!.Slot.ActiveSelf.Value)
            {
                SettingsUI.Place(_go.Slot, x, y, column, BigGoButton.Height);
                y += BigGoButton.Height + 12f;
            }
        }

        if (_reviewCard!.ActiveSelf.Value)
        {
            int reviewLines = BigAction.LinesFor(_reviewText!.Content.Value, 13f, column - CardPad * 2f - 27f);
            float reviewTall = CardPad * 2f + 22f + reviewLines * 18f - 2f;
            SettingsUI.Place(_reviewCard, x, y, column, reviewTall);
            y += reviewTall + 12f;
        }

        bool owned = _item.Owned && !paid && _item.Kind == MarketKinds.Avatar;
        float half = (column - 10f) * 0.5f;
        if (_withdraw!.Slot.ActiveSelf.Value)
        {
            SettingsUI.Place(_withdraw.Slot, x, y, half, BigAction.Height);
            SettingsUI.Place(_report!.Slot, x + half + 10f, y, half, BigAction.Height);
        }
        else if (owned)
        {
            SettingsUI.Place(_inventory!.Slot, x, y, half, BigAction.Height);
            SettingsUI.Place(_report!.Slot, x + half + 10f, y, half, BigAction.Height);
        }
        else
        {
            SettingsUI.Place(_report!.Slot, x, y, MathF.Min(column, 150f), BigAction.Height);
        }
        y += BigAction.Height + 16f;

        int lockLines = BigAction.LinesFor(_lockText!.Content.Value, 13.5f, column - CardPad * 2f - 26f);
        float lockTall = CardPad * 2f + lockLines * 18f - 4f;
        SettingsUI.Place(_lockCard!, x, y, column, lockTall);
        y += lockTall + 14f;

        SettingsUI.Place(_facts!.Slot, x, y, column, 17f);
        y += 19f;
        SettingsUI.Place(_gets!.Slot, x, y, column, 17f);
        y += 27f;

        float tagsTall = PickChip.Flow(_tagChips, 0f, 0f, column);
        if (_item.Tags.Count > 0)
        {
            SettingsUI.Place(_tagsHost!, x, y, column, tagsTall);
            y += tagsTall + 16f;
        }
        int aboutLines = string.IsNullOrEmpty(_about!.Content.Value) ? 0 : BigAction.LinesFor(_about.Content.Value, 13.5f, column) + _about.Content.Value.Split('\n').Length - 1;
        SettingsUI.Place(_about.Slot, x, y, column, aboutLines * 19f + 4f);
        y += aboutLines * 19f + 12f;

        float tall = MathF.Max(y, stacked ? 0f : _spin.Height + 8f);
        _itemPane.SetHeight(tall, paneHeight);
    }

    private float StoreChipWidth()
        => MathF.Ceiling(MathF.Max(BigAction.Letters(_storeName!.Content.Value) * 14f / DashTheme.FontSmall, BigAction.Letters(_storeHandle!.Content.Value) * 12f / DashTheme.FontSmall))
            + 8f + StoreDisc + 10f + 34f;

    private void PressGo()
    {
        if (_item == null)
            return;
        var card = _item;
        bool stale = Feed.Detail(card.Id, out _) is { HaveVersion: { } have, Version: var now } && have < now;
        if (card.Owned && !stale)
        {
            Use(card);
            return;
        }
        Feed.Get(card.Id, (error, _) =>
        {
            if (error != null)
                Say(Market.MarketWords.Problem(error, null), warn: true);
        });
    }

    // get is idempotent and answers with the copy in the inventory, so wearing or spawning asks for it again instead of
    // keeping ids
    private void Use(MarketCard card)
    {
        Feed.Get(card.Id, (error, itemId) =>
        {
            if (error != null || itemId == null || World == null)
            {
                Say(Market.MarketWords.Problem(error ?? MarketErrors.BadItem, null), warn: true);
                return;
            }
            if (card.Kind == MarketKinds.Avatar)
                AvatarWear.StartById(World, itemId, card.Name, report => Say(report.Words.Resolve(), warn: report.Step == AvatarWear.Step.Refused));
            else
                InventorySpawn.StartById(World, itemId, card.Name, report => Say(report.Words.Resolve(), warn: report.Step == InventorySpawn.Step.Refused));
        });
    }

    // greyed while paid items are off, the trial itself refuses then too
    private void PressTry()
    {
        if (_item == null || World == null)
            return;
        void Tell(AvatarWear.Report report) => Say(report.Words.Resolve(), warn: report.Step == AvatarWear.Step.Refused);
        // one trial per listing ever, a running one only goes on again
        if (_item.TrialEndsAt > DateTime.UtcNow)
            MarketTrial.WearAgain(World, _item.Id, _item.Name, Tell, _item.PictureHash);
        else
            MarketTrial.Start(World, _item.Id, _item.Name, Tell, _item.PictureHash);
    }

    // from anywhere that only has the id, a trial strip or a link. the page fills in as the item is read
    public void OpenItem(string listingId)
    {
        if (string.IsNullOrEmpty(listingId))
            return;
        if (_view is View.Shelves or View.List)
            _before = _view;
        var known = Feed.Detail(listingId, out _);
        ShowItem(known ?? new MarketCard { Id = listingId });
        Enter(View.Item);
    }

    private void PressReport()
    {
        if (_item != null)
            OpenReport(_item);
    }
}
