// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using Helio.UI;
using Helio.UI.Listing;
using Lumora.Core.Assets;
using Lumora.Core.Localization;
using Lumora.Core.Math;
using Lumora.Nexus.Cloud.Cdn;

namespace Lumora.Core.Components.UI;

// one item on a shelf or in a grid. square art since the spin frames are square, the wide one for Featured puts the
// words beside it
internal sealed class MarketTile
{
    public const float WordsHeight = 46f;
    private const float Inset = 5f;
    private const float ArtRadius = 10f;
    private const float PillHeight = 20f;
    private const float PillInset = 6f;
    private const float WidePad = 14f;

    public readonly Slot Slot;
    public readonly RoundedButton Button;
    private readonly Dashboard _dash;
    private readonly bool _wide;
    private readonly RoundedPanel _plate;
    private readonly Slot _art;
    private readonly Slot _standIn;
    private readonly Image _standInGlyph;
    private readonly Slot _imageSlot;
    private readonly RawImage _image;
    private readonly Slot _price;
    private readonly Image _priceGlyph;
    private readonly Text _priceText;
    private readonly Slot _lock;
    private readonly Slot _owned;
    private readonly Text _ownedText;
    private readonly Slot _mature;
    private readonly Text _name;
    private readonly Text _line;
    private readonly Text _tags;
    private readonly Slot _gets;
    private readonly Text _getsText;
    private MarketFeed? _feed;
    private bool _hovered;
    private string _icon = string.Empty;
    private float2 _laid;

    public MarketCard? Card { get; private set; }
    public bool PictureShown => _imageSlot.ActiveSelf.Value;

    public static float HeightFor(float width) => MathF.Round(width - Inset * 2f + Inset + WordsHeight);

    public MarketTile(Dashboard dash, Slot host, Action<MarketCard> open, bool wide = false)
    {
        Slot = host;
        _dash = dash;
        _wide = wide;
        if (host.GetComponent<DrawBatchRoot>() == null)
            host.AttachComponent<DrawBatchRoot>();
        var semibold = dash.FontSemibold.Target ?? dash.Font.Target;
        var bold = dash.FontBold.Target ?? semibold;
        _plate = SettingsUI.Panel(host, BigPaint.Card, BigPaint.CardRim, DashTheme.RadiusCard);

        _art = SettingsUI.Child(host, "Art", float2.Zero, float2.Zero, float2.Zero, float2.Zero);
        _standIn = SettingsUI.Fill(_art, "StandIn");
        SettingsUI.Panel(_standIn, DashTheme.Field, color.Transparent, ArtRadius);
        _standInGlyph = SettingsUI.Child(_standIn, "Glyph", new float2(0.5f, 0.5f), new float2(0.5f, 0.5f), new float2(-15f, -15f), new float2(15f, 15f))
            .AttachComponent<Image>();
        _standInGlyph.PreserveAspect.Value = true;
        _standInGlyph.HitTarget.Value = false;
        _standInGlyph.Tint.Value = BigPaint.Mix(DashTheme.Field, DashTheme.TextMuted, 0.6f);
        _imageSlot = SettingsUI.Fill(_art, "Image");
        _image = _imageSlot.AttachComponent<RawImage>();
        _image.Cover.Value = true;
        _image.CornerRadius.Value = ArtRadius;
        _image.HitTarget.Value = false;
        _imageSlot.ActiveSelf.Value = false;

        _price = Pill(_art, "Price", new float2(0f, 1f));
        _priceGlyph = SettingsUI.Child(_price, "Glyph", new float2(0f, 0.5f), new float2(0f, 0.5f), new float2(7f, -6f), new float2(19f, 6f)).AttachComponent<Image>();
        _priceGlyph.Texture.Target = dash.IconProvider("coin");
        _priceGlyph.PreserveAspect.Value = true;
        _priceGlyph.HitTarget.Value = false;
        _priceGlyph.Tint.Value = MarketLook.Coin;
        _priceText = SettingsUI.Label(_price, "Text", bold, 11.5f, DashTheme.Positive, TextHorizontalAlignment.Center,
            float2.Zero, float2.One, new float2(8f, 0f), new float2(-8f, 0f));
        _priceText.Ellipsis.Value = false;
        _priceText.HitTarget.Value = false;

        _mature = Pill(_art, "Mature", new float2(0f, 1f));
        var mature = SettingsUI.FillLabel(_mature, "Text", bold, 11.5f, DashTheme.Negative);
        mature.HitTarget.Value = false;
        LocaleTextRegistry.Bind(mature, QuickWorldLocale.Mature);

        _lock = Pill(_art, "Lock", new float2(1f, 1f));
        SettingsUI.SetOffsets(SettingsUI.Rect(_lock), new float2(-(PillInset + PillHeight), -(PillInset + PillHeight)), new float2(-PillInset, -PillInset));
        var lockGlyph = SettingsUI.Child(_lock, "Glyph", new float2(0.5f, 0.5f), new float2(0.5f, 0.5f), new float2(-5.5f, -5.5f), new float2(5.5f, 5.5f)).AttachComponent<Image>();
        lockGlyph.Texture.Target = dash.IconProvider("lock");
        lockGlyph.PreserveAspect.Value = true;
        lockGlyph.HitTarget.Value = false;
        lockGlyph.Tint.Value = DashTheme.Text;

        _owned = Pill(_art, "Owned", float2.Zero);
        var check = SettingsUI.Child(_owned, "Glyph", new float2(0f, 0.5f), new float2(0f, 0.5f), new float2(7f, -5.5f), new float2(18f, 5.5f)).AttachComponent<Image>();
        check.Texture.Target = dash.IconProvider("check");
        check.PreserveAspect.Value = true;
        check.HitTarget.Value = false;
        check.Tint.Value = MarketLook.Hue;
        _ownedText = SettingsUI.Label(_owned, "Text", bold, 11.5f, DashTheme.Text, TextHorizontalAlignment.Left,
            float2.Zero, float2.One, new float2(22f, 0f), new float2(-8f, 0f));
        _ownedText.Ellipsis.Value = false;
        _ownedText.HitTarget.Value = false;
        LocaleTextRegistry.Bind(_ownedText, MarketLocale.Owned);

        _name = SettingsUI.Label(host, "Name", bold, wide ? 16f : 14f, DashTheme.Text, TextHorizontalAlignment.Left,
            float2.Zero, float2.Zero, float2.Zero, float2.Zero);
        _name.HitTarget.Value = false;
        _line = SettingsUI.Label(host, "Line", dash.Font.Target, wide ? 12.5f : 12f, wide ? DashTheme.TextDim : DashTheme.TextMuted, TextHorizontalAlignment.Left,
            float2.Zero, float2.Zero, float2.Zero, float2.Zero);
        _line.HitTarget.Value = false;
        _tags = SettingsUI.Label(host, "Tags", dash.Font.Target, 12f, DashTheme.TextMuted, TextHorizontalAlignment.Left,
            float2.Zero, float2.Zero, float2.Zero, float2.Zero);
        _tags.HitTarget.Value = false;
        _tags.Slot.ActiveSelf.Value = wide;

        _gets = SettingsUI.Child(host, "Gets", float2.Zero, float2.Zero, float2.Zero, float2.Zero);
        var getsGlyph = SettingsUI.Child(_gets, "Glyph", new float2(0f, 0.5f), new float2(0f, 0.5f), new float2(0f, -5.5f), new float2(11f, 5.5f)).AttachComponent<Image>();
        getsGlyph.Texture.Target = dash.IconProvider("save");
        getsGlyph.PreserveAspect.Value = true;
        getsGlyph.HitTarget.Value = false;
        getsGlyph.Tint.Value = DashTheme.TextMuted;
        _getsText = SettingsUI.Label(_gets, "Text", semibold, 11.5f, DashTheme.TextMuted, TextHorizontalAlignment.Left,
            float2.Zero, float2.One, new float2(15f, 0f), float2.Zero);
        _getsText.Ellipsis.Value = false;
        _getsText.HitTarget.Value = false;

        Button = host.AttachComponent<RoundedButton>();
        Button.CornerRadius.Value = DashTheme.RadiusCard;
        Button.Clicked += (_, _) =>
        {
            if (Card != null)
                open(Card);
        };
        Button.HoverEntered += _ => { _hovered = true; Paint(); };
        Button.HoverExited += _ => { _hovered = false; Paint(); };
        Paint();
    }

    private static Slot Pill(Slot art, string name, in float2 corner)
    {
        var slot = SettingsUI.Child(art, name, corner, corner, float2.Zero, float2.Zero);
        SettingsUI.Panel(slot, DashTheme.Backdrop.WithAlpha(0.82f), color.Transparent, PillHeight * 0.5f);
        slot.ActiveSelf.Value = false;
        return slot;
    }

    public void Bind(MarketCard card, MarketFeed feed)
    {
        Card = card;
        _feed = feed;
        ListingStyle.SetText(_name, card.Name);
        // the handle is what the search box takes after an @, so cards teach it
        ListingStyle.SetText(_line, _wide ? QuickWorldLocale.By(card.Store.Name).Resolve() + "  " + MarketLook.Handle(card.Store.Handle) : MarketLook.Handle(card.Store.Handle));
        if (_wide)
            ListingStyle.SetText(_tags, string.Join("  ·  ", card.Tags));
        string icon = MarketLook.IconOf(card.Kind);
        if (_icon != icon)
        {
            _icon = icon;
            _standInGlyph.Texture.Target = _dash.IconProvider(icon);
        }
        ShowPicture(feed.Picture(card.Id));

        bool paid = card.Price > 0;
        ListingStyle.SetActive(_priceGlyph.Slot, paid);
        ListingStyle.SetText(_priceText, paid ? MarketLook.Amount(card.Price) : MarketLocale.Free.Resolve());
        ListingStyle.SetTextColor(_priceText, paid ? MarketLook.Coin : DashTheme.Positive);
        SettingsUI.SetOffsets(SettingsUI.Rect(_priceText.Slot), new float2(paid ? 22f : 8f, 0f), new float2(-8f, 0f));
        float priceWidth = MathF.Ceiling(BigAction.Letters(_priceText.Content.Value) * 11.5f / DashTheme.FontSmall) + (paid ? 30f : 16f);
        ListingStyle.SetActive(_price, true);
        SettingsUI.SetOffsets(SettingsUI.Rect(_price), new float2(PillInset, -(PillInset + PillHeight)), new float2(PillInset + priceWidth, -PillInset));
        ListingStyle.SetActive(_mature, card.Mature);
        float matureLeft = PillInset + priceWidth + 4f;
        SettingsUI.SetOffsets(SettingsUI.Rect(_mature), new float2(matureLeft, -(PillInset + PillHeight)), new float2(matureLeft + 36f, -PillInset));
        ListingStyle.SetActive(_lock, card.Locked);
        bool owned = card.Owned;
        ListingStyle.SetActive(_owned, owned);
        if (owned)
        {
            float width = MathF.Ceiling(BigAction.Letters(_ownedText.Content.Value) * 11.5f / DashTheme.FontSmall) + 30f;
            SettingsUI.SetOffsets(SettingsUI.Rect(_owned), new float2(PillInset, PillInset), new float2(PillInset + width, PillInset + PillHeight));
        }
        ListingStyle.SetActive(_gets, true);
        ListingStyle.SetText(_getsText, MarketLook.Short(card.Gets));
        string tip = MarketLocale.Gets(card.Gets, MarketLook.Amount(card.Gets)).Resolve();
        if (Button.Tip.Value != tip)
            Button.Tip.Value = tip;
        _laid = default;
        Layout();
    }

    public void Blank(string kind)
    {
        Card = null;
        ListingStyle.SetText(_name, string.Empty);
        ListingStyle.SetText(_line, string.Empty);
        ListingStyle.SetText(_tags, string.Empty);
        ListingStyle.SetText(_getsText, string.Empty);
        foreach (var part in new[] { _price, _mature, _lock, _owned, _gets })
            ListingStyle.SetActive(part, false);
        string icon = MarketLook.IconOf(kind);
        if (_icon != icon)
        {
            _icon = icon;
            _standInGlyph.Texture.Target = _dash.IconProvider(icon);
        }
        ListingStyle.SetActive(_imageSlot, false);
        ListingStyle.SetActive(_standIn, true);
        _laid = default;
        Layout();
    }

    public void RefreshPicture()
    {
        if (Card != null && _feed != null && !PictureShown)
            ShowPicture(_feed.Picture(Card.Id));
    }

    private void ShowPicture(IAssetProvider<TextureAsset>? texture)
    {
        if (!ReferenceEquals(_image.Texture.Target, texture))
            _image.Texture.Target = texture!;
        bool art = PeoplePictureCache.Ready(texture);
        ListingStyle.SetActive(_imageSlot, art);
        ListingStyle.SetActive(_standIn, !art);
    }

    // call after the host was placed
    public void Layout()
    {
        var size = SettingsUI.Rect(Slot).OffsetMax.Value - SettingsUI.Rect(Slot).OffsetMin.Value;
        if (size.x <= 1f || size == _laid)
            return;
        _laid = size;
        float getsWidth = MathF.Ceiling(BigAction.Letters(_getsText.Content.Value) * 11.5f / DashTheme.FontSmall) + 17f;
        if (_wide)
        {
            float art = size.y - Inset * 2f;
            SettingsUI.Place(_art, Inset, Inset, art, art);
            float left = Inset + art + WidePad;
            float top = WidePad + 2f;
            SettingsUI.Place(_name.Slot, left, top, size.x - left - WidePad, 22f);
            SettingsUI.Place(_line.Slot, left, top + 24f, size.x - left - WidePad, 18f);
            SettingsUI.Place(_tags.Slot, left, top + 46f, size.x - left - WidePad, 18f);
            SettingsUI.Place(_gets, left, size.y - WidePad - 16f, getsWidth, 16f);
            return;
        }
        float side = size.x - Inset * 2f;
        SettingsUI.Place(_art, Inset, Inset, side, side);
        SettingsUI.Place(_name.Slot, 10f, Inset + side + 5f, size.x - 18f, 19f);
        SettingsUI.Place(_line.Slot, 10f, Inset + side + 24f, size.x - 20f - getsWidth - 6f, 16f);
        SettingsUI.Place(_gets, size.x - 10f - getsWidth, Inset + side + 24f, getsWidth, 16f);
    }

    private void Paint()
    {
        if (_plate.IsDestroyed)
            return;
        var hue = MarketLook.Hue;
        SettingsUI.SetPaint(_plate, _hovered ? BigPaint.CardHover : BigPaint.Card, _hovered ? BigPaint.SoftRim(hue) : BigPaint.CardRim);
    }
}
