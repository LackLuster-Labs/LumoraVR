// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using Helio.UI;
using Helio.UI.Listing;
using Lumora.Core.Assets;
using Lumora.Core.Math;
using Lumora.Nexus.Cloud.Cdn;

namespace Lumora.Core.Components.UI;

// one store in the stores list: its picture, name, @handle and how much it has up
internal sealed class MarketStoreTile
{
    public const float Height = 84f;
    private const float Pad = 12f;
    private const float Disc = 56f;

    public readonly Slot Slot;
    private readonly RoundedPanel _plate;
    private readonly Slot _standIn;
    private readonly Slot _imageSlot;
    private readonly RawImage _image;
    private readonly Text _name;
    private readonly Text _handle;
    private readonly Text _facts;
    private readonly Image _chevron;
    private MarketFeed? _feed;
    private bool _hovered;

    public MarketStoreCard? Card { get; private set; }

    public MarketStoreTile(Dashboard dash, Slot host, Action<MarketStoreCard> open)
    {
        Slot = host;
        if (host.GetComponent<DrawBatchRoot>() == null)
            host.AttachComponent<DrawBatchRoot>();
        var bold = dash.FontBold.Target ?? dash.FontSemibold.Target ?? dash.Font.Target;
        _plate = SettingsUI.Panel(host, BigPaint.Card, BigPaint.CardRim, DashTheme.RadiusCard);

        var disc = SettingsUI.Child(host, "Disc", new float2(0f, 0.5f), new float2(0f, 0.5f), new float2(Pad, -Disc * 0.5f), new float2(Pad + Disc, Disc * 0.5f));
        _standIn = SettingsUI.Fill(disc, "StandIn");
        SettingsUI.Panel(_standIn, DashTheme.Field, BigPaint.CardRim, Disc * 0.5f);
        var glyph = SettingsUI.Child(_standIn, "Glyph", float2.Zero, float2.One, new float2(16f, 16f), new float2(-16f, -16f)).AttachComponent<Image>();
        glyph.Texture.Target = dash.IconProvider("market");
        glyph.PreserveAspect.Value = true;
        glyph.HitTarget.Value = false;
        glyph.Tint.Value = MarketLook.Hue;
        _imageSlot = SettingsUI.Fill(disc, "Picture");
        _image = _imageSlot.AttachComponent<RawImage>();
        _image.Cover.Value = true;
        _image.CornerRadius.Value = Disc * 0.5f;
        _image.HitTarget.Value = false;
        _imageSlot.ActiveSelf.Value = false;

        float left = Pad + Disc + 14f;
        var corner = new float2(0f, 1f);
        _name = SettingsUI.Label(host, "Name", bold, 15f, DashTheme.Text, TextHorizontalAlignment.Left,
            corner, new float2(1f, 1f), new float2(left, -36f), new float2(-30f, -15f)).Shrinks();
        _name.HitTarget.Value = false;
        _handle = SettingsUI.Label(host, "Handle", dash.Font.Target, 12.5f, DashTheme.TextDim, TextHorizontalAlignment.Left,
            corner, new float2(1f, 1f), new float2(left, -54f), new float2(-30f, -37f));
        _handle.HitTarget.Value = false;
        _facts = SettingsUI.Label(host, "Facts", dash.Font.Target, 12f, DashTheme.TextMuted, TextHorizontalAlignment.Left,
            corner, new float2(1f, 1f), new float2(left, -72f), new float2(-30f, -56f));
        _facts.HitTarget.Value = false;
        _chevron = SettingsUI.Child(host, "Chevron", new float2(1f, 0.5f), new float2(1f, 0.5f), new float2(-24f, -6f), new float2(-12f, 6f)).AttachComponent<Image>();
        _chevron.Texture.Target = dash.IconProvider("chevron-right");
        _chevron.PreserveAspect.Value = true;
        _chevron.HitTarget.Value = false;
        _chevron.Tint.Value = DashTheme.TextMuted;

        var button = host.AttachComponent<RoundedButton>();
        button.CornerRadius.Value = DashTheme.RadiusCard;
        button.Clicked += (_, _) =>
        {
            if (Card != null)
                open(Card);
        };
        button.HoverEntered += _ => { _hovered = true; Paint(); };
        button.HoverExited += _ => { _hovered = false; Paint(); };
        Paint();
    }

    public void Bind(MarketStoreCard card, MarketFeed feed)
    {
        Card = card;
        _feed = feed;
        ListingStyle.SetText(_name, card.Name);
        ListingStyle.SetText(_handle, MarketLook.Handle(card.Handle));
        ListingStyle.SetText(_facts, MarketLocale.StoreListed(card.Listed).Resolve() + "  ·  " + MarketLocale.StoreGets(card.Gets, MarketLook.Short(card.Gets)).Resolve());
        ShowPicture(feed.Picture(MarketFeed.StoreKey(card.Id)));
    }

    public void RefreshPicture()
    {
        if (Card != null && _feed != null && !_imageSlot.ActiveSelf.Value)
            ShowPicture(_feed.Picture(MarketFeed.StoreKey(Card.Id)));
    }

    private void ShowPicture(IAssetProvider<TextureAsset>? texture)
    {
        if (!ReferenceEquals(_image.Texture.Target, texture))
            _image.Texture.Target = texture!;
        bool art = PeoplePictureCache.Ready(texture);
        ListingStyle.SetActive(_imageSlot, art);
        ListingStyle.SetActive(_standIn, !art);
    }

    private void Paint()
    {
        if (_plate.IsDestroyed)
            return;
        SettingsUI.SetPaint(_plate, _hovered ? BigPaint.CardHover : BigPaint.Card, _hovered ? BigPaint.SoftRim(MarketLook.Hue) : BigPaint.CardRim);
        SettingsUI.SetTint(_chevron, _hovered ? DashTheme.Text : DashTheme.TextMuted);
    }
}
