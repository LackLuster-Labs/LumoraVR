// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using Helio.UI;
using Helio.UI.Layout;
using Helio.UI.Listing;
using Lumora.Core.Localization;
using Lumora.Core.Management;
using Lumora.Core.Math;
using Lumora.Nexus.Cloud.Cdn;

namespace Lumora.Core.Components.UI;

public sealed partial class QuickMenu
{
    private const float Disc = 40f;
    private const float StatusRow = 36f;
    private const float StatusMenuWidth = 190f;
    private const float StatusMenuPad = 8f;

    private static readonly string[] StatusModesOffered = { StatusModes.Online, StatusModes.Away, StatusModes.Busy, StatusModes.Invisible };

    private sealed class Head
    {
        public Slot Profile = null!;
        public RoundedPanel Plate = null!;
        public QuickFace Face = null!;
        public Slot FaceSlot = null!;
        public Slot StandIn = null!;
        public Text Name = null!;
        public Text Status = null!;
        public Text Clock = null!;
        public Text? Fps;
        public Text? World;
        public Text? People;
        public bool Hovered;
    }

    private Head? _smallHead;
    private Head? _bigHead;
    private Slot? _placeSlot;
    private QuickButton? _alertsButton;
    private QuickButton? _smallButton;
    private QuickButton? _smallCoins;
    private QuickButton? _bigCoins;
    private Slot? _statusPopover;
    private readonly List<(string Mode, RoundedPanel Plate, Text Name, Slot Check)> _statusRows = new();
    private string? _statusShown;

    private Head? ShownHead => BigOpen ? _bigHead : _smallHead;

    public bool StatusOpen => _statusPopover != null && !_statusPopover.IsDestroyed && _statusPopover.ActiveSelf.Value;
    public Slot? StatusPopover => _statusPopover;
    public Slot? ProfileSlot => ShownHead?.Profile;
    public Slot? AlertsSlot => _alertsButton?.Slot;
    public Slot? SmallMenuSlot => _smallButton?.Slot;
    public string NameShown => ShownHead?.Name.Content.Value ?? string.Empty;
    public string StatusWord => ShownHead?.Status.Content.Value ?? string.Empty;
    public string FpsShown => _smallHead?.Fps?.Content.Value ?? string.Empty;
    public string WorldShown => _bigHead?.World?.Content.Value ?? string.Empty;
    public string PeopleShown => _bigHead?.People?.Content.Value ?? string.Empty;

    private void BuildSmallHead(Dashboard dash, Slot head)
    {
        var row = QuickCentre.Row(head, "Row", 10f, MainAxisAlignment.Start, 8f, 14f);
        var made = _smallHead = BuildProfile(dash, row);
        _smallCoins = CoinChip(dash, row);
        var time = QuickCentre.Box(row, "Time", 54f, 40f);
        time.AttachComponent<DrawBatchRoot>();
        var lines = QuickCentre.Column(time, "Lines", 2f);
        made.Clock = QuickCentre.Word(lines, "Clock", Semibold, DashTheme.FontBody, DashTheme.Text, TextHorizontalAlignment.Right);
        made.Fps = QuickCentre.Shrink(QuickCentre.Word(lines, "Fps", dash.Font.Target, 11.5f, DashTheme.TextMuted, TextHorizontalAlignment.Right));
        _bigButton = QuickButton.InRow(dash, row, "BigMenu", "maximize", QuickLocale.ToBig, QuickButton.Look.Plain, OpenBigHere, 14f);
        CloseButton(dash, row);
    }

    private void BuildBigHead(Dashboard dash, Slot head)
    {
        var row = QuickCentre.Row(head, "Row", 11f, MainAxisAlignment.Start, 12f, 18f);
        var made = _bigHead = BuildProfile(dash, row);

        var place = row.AddSlot("Place");
        place.AttachComponent<RectTransform>();
        place.AttachComponent<DrawBatchRoot>();
        var size = place.AttachComponent<LayoutElement>();
        size.FlexibleWidth.Value = 1f;
        size.MinHeight.Value = QuickButton.Height;
        size.PreferredHeight.Value = QuickButton.Height;
        _placeSlot = place;
        var inner = QuickCentre.Row(place, "Group", 8f, MainAxisAlignment.End);
        made.World = QuickCentre.Word(inner, "World", Semibold, 14f, DashTheme.TextDim, TextHorizontalAlignment.Right);
        QuickCentre.Glyph(inner, dash, "Glyph", "avatar", 14f, DashTheme.TextDim);
        made.People = QuickCentre.Word(inner, "People", Semibold, 14f, DashTheme.TextDim);
        var door = place.AttachComponent<RoundedButton>();
        door.CornerRadius.Value = DashTheme.RadiusControl;
        door.Tip.Value = QuickLocale.PeopleTip.Resolve();
        door.Clicked += (_, _) => OpenSocial(SocialSection.Here);
        door.HoverEntered += _ => ListingStyle.SetTextColor(made.World, DashTheme.Text);
        door.HoverExited += _ => ListingStyle.SetTextColor(made.World, DashTheme.TextDim);

        var rule = QuickCentre.Box(row, "Rule", 1f, 24f).AttachComponent<Image>();
        rule.Tint.Value = BigPaint.CardRim;
        rule.HitTarget.Value = false;
        var time = row.AddSlot("Time");
        time.AttachComponent<RectTransform>();
        var timeSize = time.AttachComponent<HorizontalLayout>();
        timeSize.StretchWidth.Value = false;
        timeSize.StretchHeight.Value = false;
        made.Clock = QuickCentre.Word(time, "Clock", Semibold, DashTheme.FontBody, DashTheme.Text);
        _bigCoins = CoinChip(dash, row);
        _alertsButton = QuickButton.InRow(dash, row, "Alerts", "bell", LocaleText.Plain("0"), QuickButton.Look.Plain,
            () => SetAlertsOpen(!AlertsOpen), 15f, ActionColour.Of(ActionColour.Alerts));
        _alertsButton.SetTip(QuickLocale.TabAlerts.Resolve());
        _smallButton = QuickButton.InRow(dash, row, "SmallMenu", "minimize", QuickLocale.ToSmall, QuickButton.Look.Plain, OpenSmall, 14f);
        CloseButton(dash, row);
    }

    private QuickButton CoinChip(Dashboard dash, Slot row)
    {
        var chip = QuickButton.InRow(dash, row, "Coins", "coin", LocaleText.Plain(MarketCoins.Shown), QuickButton.Look.Plain,
            () => MarketCoins.Open(_dash), 15f, MarketLook.Coin);
        chip.SetShown(false);
        return chip;
    }

    private static void CloseButton(Dashboard dash, Slot row)
        => QuickButton.InRow(dash, row, "Close", "close", LocaleText.Empty, QuickButton.Look.Quiet, QuickActions.CloseDash, 13f)
            .SetTip(QuickLocale.Close.Resolve());

    private Head BuildProfile(Dashboard dash, Slot row)
    {
        var made = new Head();
        var profile = row.AddSlot("Profile");
        profile.AttachComponent<RectTransform>();
        profile.AttachComponent<DrawBatchRoot>();
        var size = profile.AttachComponent<LayoutElement>();
        size.FlexibleWidth.Value = 1f;
        size.MinHeight.Value = Disc + 6f;
        size.PreferredHeight.Value = Disc + 6f;
        made.Profile = profile;
        made.Plate = SettingsUI.Panel(profile, color.Transparent, color.Transparent, DashTheme.RadiusCard);
        var disc = SettingsUI.Child(profile, "Disc", new float2(0f, 0.5f), new float2(0f, 0.5f),
            new float2(6f, -Disc * 0.5f), new float2(6f + Disc, Disc * 0.5f));
        made.FaceSlot = SettingsUI.Fill(disc, "Face");
        made.Face = new QuickFace(dash, made.FaceSlot, Disc);
        made.FaceSlot.ActiveSelf.Value = false;
        made.StandIn = SettingsUI.Fill(disc, "StandIn");
        SettingsUI.Panel(made.StandIn, DashTheme.Field, BigPaint.CardRim, Disc * 0.5f);
        var glyph = SettingsUI.Child(made.StandIn, "Glyph", float2.Zero, float2.One, new float2(9f, 9f), new float2(-9f, -9f));
        var image = glyph.AttachComponent<Image>();
        image.Texture.Target = dash.IconProvider("avatar");
        image.PreserveAspect.Value = true;
        image.HitTarget.Value = false;
        image.Tint.Value = DashTheme.GlyphInk(ActionColour.Of(ActionColour.Profile));

        var lines = QuickCentre.Column(profile, "Lines", 2f, 6f + Disc + 10f, 4f);
        made.Name = QuickCentre.Shrink(QuickCentre.Word(lines, "Name", Bold, 16f, DashTheme.Text, TextHorizontalAlignment.Left));
        made.Status = QuickCentre.Shrink(QuickCentre.Word(lines, "Status", dash.Font.Target, 12.5f, DashTheme.TextDim, TextHorizontalAlignment.Left));

        var button = profile.AttachComponent<RoundedButton>();
        button.CornerRadius.Value = DashTheme.RadiusCard;
        button.Clicked += (_, _) => PressProfile();
        button.HoverEntered += _ => { made.Hovered = true; PaintProfile(made); };
        button.HoverExited += _ => { made.Hovered = false; PaintProfile(made); };
        return made;
    }

    private void PaintProfile(Head? head)
    {
        if (head == null || head.Plate.IsDestroyed)
            return;
        SettingsUI.SetFill(head.Plate, StatusOpen ? BigPaint.Soft(DashTheme.Accent) : head.Hovered ? DashTheme.Surface : color.Transparent);
    }

    private void BuildStatusPopover(Dashboard dash)
    {
        var popover = SettingsUI.Child(Slot, "StatusPopover", Middle, Middle, float2.Zero, float2.Zero);
        popover.AttachComponent<DrawBatchRoot>().OverlayLevel = 2;
        SettingsUI.Panel(popover, DashTheme.Panel, DashTheme.OutlineStrong, DashTheme.RadiusCard);
        popover.AttachComponent<PointerElement>();
        for (int i = 0; i < StatusModesOffered.Length; i++)
        {
            string mode = StatusModesOffered[i];
            var row = SettingsUI.Child(popover, mode, TopLeft, TopRight,
                new float2(StatusMenuPad, -(StatusMenuPad + (i + 1) * StatusRow)), new float2(-StatusMenuPad, -(StatusMenuPad + i * StatusRow)));
            row.AttachComponent<DrawBatchRoot>().OverlayLevel = 3;
            var plate = SettingsUI.Panel(row, color.Transparent, color.Transparent, DashTheme.RadiusControl);
            var dot = SettingsUI.Child(row, "Dot", new float2(0f, 0.5f), new float2(0f, 0.5f), new float2(10f, -5f), new float2(20f, 5f));
            SettingsUI.Panel(dot, PeopleFormat.StatusColor(mode), color.Transparent, 5f);
            var name = SettingsUI.Label(row, "Name", dash.Font.Target, 14f, DashTheme.Text, TextHorizontalAlignment.Left,
                float2.Zero, float2.One, new float2(30f, 0f), new float2(-30f, 0f)).Shrinks();
            name.HitTarget.Value = false;
            var check = SettingsUI.Child(row, "Check", new float2(1f, 0.5f), new float2(1f, 0.5f), new float2(-24f, -7f), new float2(-10f, 7f));
            var image = check.AttachComponent<Image>();
            image.Texture.Target = dash.IconProvider("check");
            image.PreserveAspect.Value = true;
            image.HitTarget.Value = false;
            image.Tint.Value = DashTheme.Accent;
            check.ActiveSelf.Value = false;
            var button = row.AttachComponent<RoundedButton>();
            button.CornerRadius.Value = DashTheme.RadiusControl;
            button.Clicked += (_, _) => PickStatus(mode);
            button.HoverEntered += _ => SettingsUI.SetFill(plate, DashTheme.SurfaceHover);
            button.HoverExited += _ => SettingsUI.SetFill(plate, color.Transparent);
            _statusRows.Add((mode, plate, name, check));
        }
        popover.ActiveSelf.Value = false;
        _statusPopover = popover;
    }

    private void LayStatus()
    {
        if (_statusPopover == null)
            return;
        var menu = Bounds;
        float left = menu.x + 14f;
        float top = menu.yMax - (BigOpen ? _bigBands.Head : _bands.Head) + 4f;
        SettingsUI.SetOffsets(SettingsUI.Rect(_statusPopover),
            new float2(left, top - StatusMenuPad * 2f - StatusModesOffered.Length * StatusRow), new float2(left + StatusMenuWidth, top));
    }

    public void SetStatusOpen(bool open)
    {
        if (_statusPopover == null || _statusPopover.IsDestroyed)
            return;
        if (open && Engine.Current?.Social?.SelfId == null)
            open = false;
        if (open)
            SetAlertsOpen(false);
        ListingStyle.SetActive(_statusPopover, open);
        PaintProfile(_smallHead);
        PaintProfile(_bigHead);
    }

    private void PressProfile()
    {
        var account = _dash?.TopBar?.Account;
        if (account == null || !account.IsSignedIn)
        {
            if (_dash?.DeskScreen is HomeScreen home)
                home.OpenSignIn();
            else
                account?.OpenSignInDialog();
            return;
        }
        SetStatusOpen(!StatusOpen);
    }

    private async void PickStatus(string mode)
    {
        SetStatusOpen(false);
        var social = Engine.Current?.Social;
        if (social == null)
            return;
        var answer = social.SetOwnStatusModeAsync(mode);
        _statusShown = null;
        RefreshHeads();
        await answer;
        World?.RunInUpdates(0, () =>
        {
            if (IsDestroyed)
                return;
            _statusShown = null;
            RefreshHeads();
        });
    }

    private void RefreshHeads()
    {
        var account = _dash?.TopBar?.Account;
        bool signedIn = account?.IsSignedIn == true;
        string name = !signedIn ? QuickLocale.SignIn.Resolve()
            : string.IsNullOrEmpty(account!.ProfileName) ? "Dash.Bar.Account".AsLocale("Account").Resolve() : account.ProfileName;
        string clock = DateTime.Now.ToString("HH:mm");
        if (ShownHead is { } head)
        {
            var social = Engine.Current?.Social;
            // a restored sign in is there before the social service is, no name or picture until that comes up
            bool known = signedIn && social?.SelfId != null && !string.IsNullOrEmpty(account!.ProfileName);
            if (known)
                head.Face.Bind(social!.SelfId, account!.ProfileName ?? string.Empty, social.OwnAvatarHash, social.OwnAnimatedPictures, social.OwnStatusMode);
            ListingStyle.SetActive(head.FaceSlot, known);
            ListingStyle.SetActive(head.StandIn, !known);
            ListingStyle.SetText(head.Name, name);
            ListingStyle.SetTextColor(head.Name, signedIn ? DashTheme.Text : DashTheme.AccentHover);
            ListingStyle.SetText(head.Clock, clock);
            if (head.Fps != null)
                ListingStyle.SetText(head.Fps, DashStatusIsland.FpsText());
            if (head.World != null)
            {
                var world = Engine.Current?.WorldManager?.FocusedWorld;
                bool hasWorld = world != null && !world.IsDestroyed && !world.IsUserspace;
                ListingStyle.SetText(head.World, hasWorld ? Short(WorldManager.DisplayName(world)) : QuickLocale.NoWorld.Resolve());
                ListingStyle.SetText(head.People!, hasWorld ? PeopleIn(world!).ToString() : "0");
            }
        }
        RefreshStatus();
        RefreshCoins(_smallCoins);
        RefreshCoins(_bigCoins);
    }

    private static void RefreshCoins(QuickButton? chip)
    {
        if (chip == null)
            return;
        bool offered = MarketCoins.Offered;
        chip.SetShown(offered);
        if (!offered)
            return;
        chip.SetText(MarketCoins.Shown);
        chip.SetTip(MarketCoins.Tip);
    }

    private static string Short(string name) => name.Length <= 30 ? name : string.Concat(name.AsSpan(0, 29).TrimEnd(), "…");

    private void RefreshStatus()
    {
        var social = Engine.Current?.Social;
        string? mode = social?.SelfId != null ? social.OwnStatusMode : null;
        bool signedIn = mode != null || _dash?.TopBar?.Account?.IsSignedIn == true;
        string shown = (BigOpen ? "b:" : "s:") + (signedIn ? mode ?? "offline" : null);
        if (shown == _statusShown)
            return;
        _statusShown = shown;
        if (ShownHead is { } head)
            ListingStyle.SetText(head.Status, signedIn ? PeopleFormat.StatusLabel(mode) : QuickLocale.SignInHint.Resolve());
        foreach (var row in _statusRows)
        {
            ListingStyle.SetText(row.Name, PeopleFormat.StatusLabel(row.Mode));
            ListingStyle.SetActive(row.Check, row.Mode == mode);
        }
    }
}
