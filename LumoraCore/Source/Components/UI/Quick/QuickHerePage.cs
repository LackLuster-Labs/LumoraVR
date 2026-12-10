// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System.Collections.Generic;
using Helio.UI;
using Helio.UI.Listing;
using Lumora.Core.Localization;
using Lumora.Core.Management;
using Lumora.Core.Math;

namespace Lumora.Core.Components.UI;

[ComponentCategory("Hidden")]
[UserspaceOnly]
public sealed class QuickHerePage : QuickPage
{
    private const float Split = 0.58f;
    private const float CardHeight = 104f;
    private const float TilesTop = 116f;
    private const float TileHeight = 80f;
    private const float TileGap = 12f;
    private const float ListHeight = 288f;

    private Text? _world;
    private Text? _host;
    private Text? _count;
    private RoundedPanel? _modePlate;
    private Text? _mode;
    private Text? _note;
    private SettingsChip? _leave;
    private QuickTile? _invite;
    private QuickTile? _people;
    private QuickTile? _chat;
    private QuickTile? _info;
    private PeopleHereWidgetPreset? _list;
    private readonly List<User> _users = new();

    public override LocaleText Title => QuickLocale.TabHere;

    internal QuickTile? InviteTile => _invite;
    internal QuickTile? PeopleTile => _people;
    internal QuickTile? ChatTile => _chat;
    internal QuickTile? InfoTile => _info;
    internal SettingsChip? LeaveChip => _leave;
    public PeopleHereWidgetPreset? List => _list;
    public string WorldShown => _world?.Content.Value ?? string.Empty;

    protected override void Build(Slot root, Dashboard dash)
    {
        var left = SettingsUI.Child(root, "Left", float2.Zero, new float2(Split, 1f), float2.Zero, new float2(-8f, 0f));
        var card = Band(left, "World", 0f, CardHeight);
        card.AttachComponent<DrawBatchRoot>();
        SettingsUI.Panel(card, DashTheme.GlassCard, DashTheme.Outline, DashTheme.RadiusCard);
        _world = SettingsUI.Label(card, "Name", Bold(dash), DashTheme.FontTitle, DashTheme.Text, TextHorizontalAlignment.Left,
            new float2(0f, 1f), new float2(1f, 1f), new float2(16f, -44f), new float2(-100f, -12f), shrinkToFit: true);
        _world.HitTarget.Value = false;
        var mode = SettingsUI.Child(card, "Mode", new float2(1f, 1f), new float2(1f, 1f), new float2(-88f, -38f), new float2(-14f, -16f));
        _modePlate = SettingsUI.Panel(mode, DashTheme.ModeSocial.WithAlpha(0.16f), color.Transparent, DashTheme.RadiusChip);
        _mode = QuickCentre.Ink(SettingsUI.FillLabel(mode, "Text", Bold(dash), 11f, DashTheme.ModeSocial, TextHorizontalAlignment.Center, true));
        _host = SettingsUI.Label(card, "Host", Regular(dash), DashTheme.FontSmall, DashTheme.TextDim, TextHorizontalAlignment.Left,
            new float2(0f, 0f), new float2(1f, 0f), new float2(16f, 38f), new float2(-150f, 58f), shrinkToFit: true);
        _host.HitTarget.Value = false;
        _count = SettingsUI.Label(card, "Count", Semibold(dash), DashTheme.FontSmall, DashTheme.Text, TextHorizontalAlignment.Left,
            new float2(0f, 0f), new float2(1f, 0f), new float2(16f, 14f), new float2(-150f, 34f), shrinkToFit: true);
        _count.HitTarget.Value = false;
        var leaveHost = SettingsUI.Child(card, "Leave", new float2(1f, 0f), new float2(1f, 0f), new float2(-136f, 14f), new float2(-14f, 44f));
        _leave = SettingsChip.Build(leaveHost, Semibold(dash), DashTheme.FontSmall, DashTheme.RadiusControl);
        QuickCentre.Ink(_leave.Text);
        _leave.SetPaint(DashTheme.Negative.WithAlpha(0.16f), DashTheme.Negative.WithAlpha(0.28f), DashTheme.Negative.WithAlpha(0.55f),
            DashTheme.Negative, 1.25f);
        LocaleTextRegistry.Bind(_leave.Text, QuickLocale.Leave);
        _leave.Button.ActOnRelease.Value = true;
        _leave.Button.Clicked += (_, _) => QuickActions.Leave(Dash);

        var row1 = Cells(Band(left, "Tiles1", TilesTop, TileHeight), 2, TileGap);
        var row2 = Cells(Band(left, "Tiles2", TilesTop + TileHeight + TileGap, TileHeight), 2, TileGap);
        _invite = QuickTile.Inline(dash, row1[0], "plus", ActionColour.Of(ActionColour.Invite), QuickLocale.Invite,
            () => QuickActions.Invite(Dash));
        _people = QuickTile.Inline(dash, row1[1], "friends", ActionColour.Of(ActionColour.PeopleHere), QuickLocale.PeopleHere,
            () => QuickActions.PeopleHere(Dash));
        _chat = QuickTile.Inline(dash, row2[0], "chat", ActionColour.Of(ActionColour.Messages), QuickLocale.ChatHere,
            () => QuickActions.ChatHere());
        _info = QuickTile.Inline(dash, row2[1], "session", ActionColour.Of(ActionColour.Session), QuickLocale.WorldInfo,
            () => QuickActions.Session(Dash));

        _note = SettingsUI.Label(left, "Note", Regular(dash), DashTheme.FontSmall, DashTheme.TextDim, TextHorizontalAlignment.Left,
            new float2(0f, 1f), new float2(1f, 1f), new float2(2f, -(TilesTop + TileHeight * 2f + TileGap + 52f)),
            new float2(0f, -(TilesTop + TileHeight * 2f + TileGap + 10f)));
        _note.WordWrap.Value = true;
        _note.HitTarget.Value = false;

        var right = SettingsUI.Child(root, "Right", new float2(Split, 0f), float2.One, new float2(8f, 0f), float2.Zero);
        var listHost = Band(right, "People", 0f, ListHeight);
        listHost.AttachComponent<DrawBatchRoot>();
        _list = listHost.AttachComponent<PeopleHereWidgetPreset>();
    }

    protected override void Poll()
    {
        if (_world == null)
            return;
        var world = Engine.Current?.WorldManager?.FocusedWorld;
        bool has = world != null && !world.IsDestroyed && !world.IsUserspace;
        ListingStyle.SetText(_world, has ? WorldManager.DisplayName(world) : QuickLocale.NoWorld.Resolve());

        var mode = has ? world!.RootSlot?.GetComponent<WorldSettings>()?.Mode.Value ?? WorldMode.Builder : WorldMode.Builder;
        var tint = DashTheme.ModeTint(mode);
        if (_mode != null)
        {
            ListingStyle.SetText(_mode, has ? DashTheme.ModeLabel(mode).ToUpperInvariant() : string.Empty);
            ListingStyle.SetTextColor(_mode, tint);
        }
        if (_modePlate != null)
            SettingsUI.SetFill(_modePlate, has ? tint.WithAlpha(0.16f) : color.Transparent);

        string host = string.Empty;
        int count = 0;
        if (has)
        {
            _users.Clear();
            world!.GetAllUsers(_users);
            foreach (var user in _users)
            {
                if (user == null || user.IsDestroyed)
                    continue;
                count++;
                if (user.IsHost && host.Length == 0)
                    host = user.UserName?.Value ?? string.Empty;
            }
            _users.Clear();
        }
        bool home = has && !QuickActions.CanLeave(world);
        if (_host != null)
            ListingStyle.SetText(_host, host.Length > 0 && !home ? QuickLocale.HostedBy(host).Resolve() : string.Empty);
        if (_count != null)
            ListingStyle.SetText(_count, QuickLocale.Count(count).Resolve());
        if (_leave != null)
            ListingStyle.SetActive(_leave.Slot, has && !home);
        if (_note != null)
        {
            ListingStyle.SetText(_note, home ? QuickLocale.AtHome.Resolve() : string.Empty);
            ListingStyle.SetActive(_note.Slot, home);
        }
        string? noWorld = has ? null : QuickLocale.NoWorld.Resolve();
        _invite?.SetAvailable(noWorld);
        _people?.SetAvailable(noWorld);
        _chat?.SetAvailable(noWorld);
        _info?.SetAvailable(noWorld);
    }
}
