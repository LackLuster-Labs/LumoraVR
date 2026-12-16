// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using Helio.UI;
using Helio.UI.Listing;
using Lumora.Core.Localization;
using Lumora.Core.Math;

namespace Lumora.Core.Components.UI;

internal sealed class SessionHeadCard
{
    public const float Height = 84f;
    private const float Inset = 10f;
    private const float PictureWidth = 120f;
    private const float NarrowPicture = 88f;
    private const float NarrowUnder = 600f;
    private const float ChipHeight = 26f;
    private const float ButtonHeight = 32f;

    public readonly Slot Slot;
    private readonly Worlds.ArtBlock _art;
    private readonly Worlds.ThumbnailCache _cache;
    private readonly Slot _artHost;
    private readonly Text _name;
    private readonly Text _line;
    private readonly Text _about;
    private readonly Slot _chip;
    private readonly RoundedPanel _chipPlate;
    private readonly Text _chipWord;
    private readonly BigAction _invite;
    private float _width;
    private World? _world;

    public string NameShown => _name.Content.Value;
    public string LineShown => _line.Content.Value;
    public string AboutShown => _about.Content.Value;
    public string ModeShown => _chip.ActiveSelf.Value ? _chipWord.Content.Value : string.Empty;
    public BigAction Invite => _invite;

    public SessionHeadCard(Dashboard dash, SettingsFonts fonts, Slot host, Worlds.ThumbnailCache cache, Action invite)
    {
        Slot = host;
        _cache = cache;
        host.AttachComponent<DrawBatchRoot>();
        SettingsUI.Panel(host, BigPaint.Card, BigPaint.CardRim, DashTheme.RadiusCard);
        _artHost = SettingsUI.Child(host, "Picture", float2.Zero, new float2(0f, 1f), float2.Zero, float2.Zero);
        _art = new Worlds.ArtBlock(new Worlds.BrowserParts { Regular = fonts.Body, Semibold = fonts.Medium, Bold = fonts.Strong }, _artHost, 8f, 26f, 0f);
        _name = Line(fonts.Strong, "Name", 17f, DashTheme.Text, 12f, 22f);
        _line = Line(fonts.Body, "Line", 13f, DashTheme.TextDim, 35f, 18f);
        _about = Line(fonts.Body, "About", 12f, DashTheme.TextMuted, 54f, 17f);
        var right = new float2(1f, 0.5f);
        _chip = SettingsUI.Child(host, "Mode", right, right, float2.Zero, float2.Zero);
        _chipPlate = SettingsUI.Panel(_chip, BigPaint.Card, BigPaint.CardRim, 8f);
        _chipWord = SettingsUI.FillLabel(_chip, "Word", fonts.Medium, DashTheme.FontSmall, DashTheme.Text, TextHorizontalAlignment.Center);
        _invite = new BigAction(dash, SettingsUI.Child(host, "Invite", right, right, float2.Zero, float2.Zero), "plus", InviteLocale.Invite, SessionScreen.Hue, BigAction.Look.Main, invite);
    }

    private Text Line(Lumora.Core.Assets.IAssetProvider<Lumora.Core.Assets.FontSet>? font, string name, float size, in color ink, float top, float height)
    {
        var text = SettingsUI.Label(Slot, name, font, size, ink, TextHorizontalAlignment.Left, new float2(0f, 1f), float2.One,
            new float2(0f, -(top + height)), new float2(0f, -top)).Shrinks();
        text.Ellipsis.Value = true;
        text.HitTarget.Value = false;
        return text;
    }

    public void Bind(World? world)
    {
        _world = world;
        if (world == null)
            return;
        _cache.OfferBase64("current", world.PreviewThumbnailBase64, () => Bind(_world));
        _art.SetPlaceholder(world.Mode, Management.WorldManager.DisplayName(world));
        _art.SetTexture(_cache.Get("current"));
        ListingStyle.SetText(_name, Management.WorldManager.DisplayName(world));
        string access = AccessLabels.Label(world.Configuration?.AccessLevel.Value ?? World.WorldAccessLevel.Private).Resolve();
        int most = world.Configuration?.MaxUsers.Value ?? 16, here = world.GetAllUsers().Count;
        string host = world.Session?.Metadata?.HostUsername ?? string.Empty;
        ListingStyle.SetText(_line, (world.IsAuthority ? SessionLocale.HeadHosting(access, here, most)
            : host.Length > 0 ? SessionLocale.HeadHosted(access, here, most, host) : SessionLocale.HeadOpen(access, here, most)).Resolve());
        string about = world.Session?.Metadata?.Description ?? string.Empty;
        about = about.ReplaceLineEndings(" ").Trim();
        ListingStyle.SetText(_about, about);
        float lift = about.Length == 0 ? 9f : 0f;
        Down(_name, 12f + lift, 22f);
        Down(_line, 35f + lift, 18f);
        var tint = DashTheme.ModeTint(world.Mode);
        string mode = DashTheme.ModeLabel(world.Mode);
        if (_chipWord.Content.Value != mode)
        {
            ListingStyle.SetText(_chipWord, mode);
            ListingStyle.SetTextColor(_chipWord, tint);
            SettingsUI.SetPaint(_chipPlate, BigPaint.Soft(tint), BigPaint.SoftRim(tint));
            float width = _width;
            _width = 0f;
            Layout(width);
        }
        PaintInvite(_invite, world);
    }

    private static void Down(Text text, float top, float height)
    {
        var rect = SettingsUI.Rect(text.Slot);
        SettingsUI.SetOffsets(rect, new float2(rect.OffsetMin.Value.x, -(top + height)), new float2(rect.OffsetMax.Value.x, -top));
    }

    // pressing it while it isn't allowed opens the picker all the same, which says why
    public static void PaintInvite(BigAction button, World world)
    {
        var right = Networking.Session.SessionInvites.RightOf(world, world.LocalUser);
        button.Set(InviteLocale.Invite, look: right.Allowed ? BigAction.Look.Main : BigAction.Look.Plain);
        string tip = right.Allowed ? string.Empty : InviteLocale.Bar(right.Bar).Resolve();
        if (button.Button.Tip.Value != tip)
            button.Button.Tip.Value = tip;
    }

    public void Layout(float width)
    {
        if (width <= 1f || MathF.Abs(width - _width) < 0.5f)
            return;
        _width = width;
        bool narrow = width < NarrowUnder;
        float picture = narrow ? NarrowPicture : PictureWidth;
        SettingsUI.SetOffsets(SettingsUI.Rect(_artHost), new float2(Inset, Inset), new float2(Inset + picture, -Inset));
        float invite = BigAction.WidthFor(_invite.Word);
        float right = 16f;
        Middle(_invite.Slot, right, invite, ButtonHeight);
        right += invite + 10f;
        float chip = BigAction.Letters(_chipWord.Content.Value) + 22f;
        ListingStyle.SetActive(_chip, !narrow);
        if (!narrow)
        {
            Middle(_chip, right, chip, ChipHeight);
            right += chip + 14f;
        }
        float left = Inset + picture + 14f;
        foreach (var text in new[] { _name, _line, _about })
        {
            var rect = SettingsUI.Rect(text.Slot);
            SettingsUI.SetOffsets(rect, new float2(left, rect.OffsetMin.Value.y), new float2(-right, rect.OffsetMax.Value.y));
        }
    }

    private static void Middle(Slot slot, float right, float width, float height)
        => SettingsUI.SetOffsets(SettingsUI.Rect(slot), new float2(-(right + width), -height * 0.5f), new float2(-right, height * 0.5f));
}
