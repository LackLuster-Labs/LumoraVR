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
    private SettingsChip? _leave;
    private QuickTile? _invite;
    private QuickTile? _people;
    private QuickTile? _chat;
    private QuickTile? _info;
    private Slot? _pasteRow;
    private QuickTile? _paste;
    private PeopleHereWidgetPreset? _list;
    private readonly List<User> _users = new();

    public override LocaleText Title => QuickLocale.TabHere;

    internal QuickTile? InviteTile => _invite;
    internal QuickTile? PeopleTile => _people;
    internal QuickTile? ChatTile => _chat;
    internal QuickTile? InfoTile => _info;
    internal QuickTile? PasteTile => _paste;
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
        // who hosts it, or at home what home is, there's no host to name and no Leave beside it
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

        // one wide row under the four, its glyph and words on the same left column as theirs
        _pasteRow = Band(left, "Tiles3", TilesTop + (TileHeight + TileGap) * 2f, TileHeight);
        _pasteRow.AttachComponent<DrawBatchRoot>();
        _paste = QuickTile.Inline(dash, _pasteRow, "paste", ActionColour.Of(ActionColour.Paste), WidgetLocale.Paste,
            () => QuickActions.Paste());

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
        {
            ListingStyle.SetText(_host, home ? QuickLocale.AtHome.Resolve() : host.Length > 0 ? QuickLocale.HostedBy(host).Resolve() : string.Empty);
            SettingsUI.SetOffsets(SettingsUI.Rect(_host.Slot), new float2(16f, 38f), new float2(home ? -16f : -150f, 58f));
        }
        if (_count != null)
            ListingStyle.SetText(_count, QuickLocale.Count(count).Resolve());
        if (_leave != null)
            ListingStyle.SetActive(_leave.Slot, has && !home);
        string? noWorld = has ? null : QuickLocale.NoWorld.Resolve();
        _invite?.SetAvailable(noWorld);
        _people?.SetAvailable(noWorld);
        _chat?.SetAvailable(noWorld);
        _info?.SetAvailable(noWorld);
        if (_pasteRow != null && _paste != null)
        {
            bool offered = QuickActions.PasteOffered;
            ListingStyle.SetActive(_pasteRow, offered);
            if (offered)
            {
                string? why = has ? QuickActions.PasteUnavailable : noWorld;
                _paste.SetNote(why ?? QuickLocale.PasteNote.Resolve());
                _paste.SetAvailable(why);
            }
        }
    }
}
