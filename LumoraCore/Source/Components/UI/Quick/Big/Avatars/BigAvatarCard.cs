// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using Helio.UI;
using Helio.UI.Listing;
using Lumora.Core.Math;

namespace Lumora.Core.Components.UI;

internal sealed class BigAvatarCard
{
    private const float Inset = 5f;
    private const float WordsHeight = 46f;
    // height over width
    private const float ArtShape = 1.16f;
    private const float PillHeight = 26f;
    private const float PillInset = 7f;
    private const float Star = 24f;

    public static float HeightFor(float width) => MathF.Round((width - Inset * 2f) * ArtShape + Inset + WordsHeight);

    public readonly Slot Slot;
    public readonly RoundedButton Button;
    private readonly BigAvatarsPage _page;
    private readonly RoundedPanel _panel;
    private readonly BigAvatarArt _art;
    private readonly Text _name;
    private readonly Text _line;
    private readonly RoundedPanel _pill;
    private readonly RoundedButton _pillButton;
    private readonly Slot _pillCheck;
    private readonly Text _pillWord;
    private readonly Slot _star;
    private readonly Slot _trial;
    private readonly color _hue;
    private BigAvatarPictures.Picture? _picture;
    private string? _heldHash;
    private bool _hovered;
    private bool _pillHovered;
    private bool _worn;

    public AvatarShelf.Avatar? Avatar { get; private set; }
    public string NameShown => _name.Content.Value;
    public string LineShown => _line.Content.Value;
    public string PillShown => _pillWord.Content.Value;
    public Slot PillSlot => _pill.Slot;
    public bool WornShown => _worn;
    public bool StarShown => _star.ActiveSelf.Value;
    public bool PictureShown => _art.PictureShown;
    public bool Waiting => _art.Waiting;

    public BigAvatarCard(BigAvatarsPage page, Dashboard dash, Slot host)
    {
        Slot = host;
        _page = page;
        _hue = BigAvatarsPage.Hue;
        host.AttachComponent<DrawBatchRoot>();
        var regular = dash.Font.Target;
        var semibold = dash.FontSemibold.Target ?? regular;
        var bold = dash.FontBold.Target ?? semibold;
        _panel = SettingsUI.Panel(host, BigPaint.Card, BigPaint.CardRim, DashTheme.RadiusCard);
        _art = new BigAvatarArt(SettingsUI.Fill(host, "Art", Inset, WordsHeight, Inset, Inset), bold, DashTheme.RadiusCard - 2f, 34f);

        _star = SettingsUI.Child(host, "Star", new float2(1f, 1f), new float2(1f, 1f),
            new float2(-(Inset + PillInset + Star), -(Inset + PillInset + Star)), new float2(-(Inset + PillInset), -(Inset + PillInset)));
        SettingsUI.Panel(_star, DashTheme.Field.WithAlpha(0.82f), color.Transparent, Star * 0.5f);
        var star = SettingsUI.Fill(_star, "Glyph", 5f, 5f, 5f, 5f).AttachComponent<Image>();
        star.Texture.Target = dash.IconProvider("star");
        star.PreserveAspect.Value = true;
        star.HitTarget.Value = false;
        star.Tint.Value = DashTheme.Warning;
        _star.ActiveSelf.Value = false;

        // a trial wears its word where an own avatar would wear its star, top left so the two never meet
        _trial = SettingsUI.Child(host, "Trial", new float2(0f, 1f), new float2(0f, 1f),
            new float2(Inset + PillInset, -(Inset + PillInset + Star)), new float2(Inset + PillInset + 52f, -(Inset + PillInset)));
        SettingsUI.Panel(_trial, BigPaint.Mix(DashTheme.Field, Market.MarketSheet.Hue, 0.35f), Market.MarketSheet.Hue, Star * 0.5f);
        SettingsUI.FillLabel(_trial, "Word", semibold, DashTheme.FontLabel, DashTheme.Text).HitTarget.Value = false;
        _trial.ActiveSelf.Value = false;

        _name = SettingsUI.Label(host, "Name", bold, 14f, DashTheme.Text, TextHorizontalAlignment.Left,
            float2.Zero, new float2(1f, 0f), new float2(Inset + 6f, 22f), new float2(-(Inset + 4f), 41f));
        _name.HitTarget.Value = false;
        _line = SettingsUI.Label(host, "Line", regular, 12f, DashTheme.TextMuted, TextHorizontalAlignment.Left,
            float2.Zero, new float2(1f, 0f), new float2(Inset + 6f, 7f), new float2(-(Inset + 4f), 22f), shrinkToFit: true);
        _line.HitTarget.Value = false;

        Button = host.AttachComponent<RoundedButton>();
        Button.CornerRadius.Value = DashTheme.RadiusCard;
        // a trial has nothing but Wear, so its picture opens no page of things to do with it
        Button.Clicked += (_, _) =>
        {
            if (Avatar is { } avatar && avatar.From != AvatarShelf.Origin.Trial)
                _page.OpenAvatar(avatar.Id);
        };
        Button.HoverEntered += _ => { _hovered = true; Paint(); };
        Button.HoverExited += _ => { _hovered = false; Paint(); };

        var pill = SettingsUI.Child(host, "Wear", float2.Zero, new float2(1f, 0f),
            new float2(Inset + PillInset, WordsHeight + PillInset), new float2(-(Inset + PillInset), WordsHeight + PillInset + PillHeight));
        _pill = SettingsUI.Panel(pill, DashTheme.Field, color.Transparent, PillHeight * 0.5f);
        var row = QuickCentre.Row(pill, "Group", 6f);
        _pillCheck = QuickCentre.Glyph(row, dash, "Check", "check", 11f, _hue).Slot;
        _pillWord = QuickCentre.Word(row, "Word", semibold, 12.5f, DashTheme.Text);
        _pillButton = pill.AttachComponent<RoundedButton>();
        _pillButton.CornerRadius.Value = PillHeight * 0.5f;
        _pillButton.Clicked += (_, _) =>
        {
            if (Avatar is not { } avatar)
                return;
            if (_worn)
                _page.PickList(BigAvatarsPage.List.Worn);
            else
                _page.Wear(avatar);
        };
        _pillButton.HoverEntered += _ => { _pillHovered = true; Paint(); };
        _pillButton.HoverExited += _ => { _pillHovered = false; Paint(); };
    }

    public void Bind(AvatarShelf.Avatar avatar, float width)
    {
        Avatar = avatar;
        if (_heldHash != avatar.Entry.ThumbnailHash)
        {
            var old = _picture;
            _picture = _page.Pictures.Hold(avatar.Entry);
            _page.Pictures.Drop(old);
            _heldHash = avatar.Entry.ThumbnailHash;
        }
        _art.Show(avatar.Name, _picture, 1f / ArtShape);
        _page.LookForPictures();
        ListingStyle.SetText(_name, avatar.Name);
        Refresh();
    }

    public void Refresh()
    {
        if (Avatar is not { } avatar)
            return;
        bool trial = avatar.From == AvatarShelf.Origin.Trial;
        _worn = trial ? MarketTrial.WornIn(AvatarWear.FocusedWorld)?.Listing == avatar.Id : AvatarWear.IsWorn(avatar.Entry);
        ListingStyle.SetActive(_trial, trial);
        if (trial)
            ListingStyle.SetText(_trial.GetComponentInChildren<Text>()!, Market.MarketTrialStrip.Badge.Resolve());
        bool coming = _page.ComingId == avatar.Id;
        ListingStyle.SetText(_pillWord, (coming ? BigAvatarLocale.Working : _worn ? BigAvatarLocale.Wearing : BigAvatarLocale.Wear).Resolve());
        ListingStyle.SetActive(_pillCheck, _worn && !coming);
        ListingStyle.SetInteractable(_pillButton, !_page.Coming);
        ListingStyle.SetText(_line, _page.LineFor(avatar));
        ListingStyle.SetActive(_star, !trial && Favourites.IsFavourite(FavouriteKind.Avatar, avatar.Entry));
        _art.Refresh();
        Paint();
    }

    public bool Look(float seconds) => Avatar != null && _art.Look(seconds);

    public void LetGo()
    {
        _page.Pictures.Drop(_picture);
        _picture = null;
        _heldHash = null;
        Avatar = null;
        _hovered = false;
        _pillHovered = false;
    }

    private void Paint()
    {
        if (_panel.IsDestroyed)
            return;
        SettingsUI.SetPaint(_panel, _worn ? BigPaint.On(_hue, _hovered) : _hovered ? BigPaint.CardHover : BigPaint.Card,
            _worn ? BigPaint.OnRim(_hue) : BigPaint.CardRim, _worn ? 1.5f : DashTheme.OutlineWidth);
        bool lit = _pillHovered && !_page.Coming;
        SettingsUI.SetPaint(_pill, lit ? BigPaint.Mix(DashTheme.Field, _hue, 0.45f) : DashTheme.Field.WithAlpha(0.82f),
            _worn || lit ? BigPaint.OnRim(_hue) : color.Transparent);
        ListingStyle.SetTextColor(_pillWord, _page.Coming && !_worn ? DashTheme.TextDim : DashTheme.Text);
    }
}
