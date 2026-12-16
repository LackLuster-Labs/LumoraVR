// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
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
    private const float CardHeight = 62f;
    private const float TilesTop = CardHeight + 10f;
    private const float HeadTop = TilesTop + QuickTile.Height + 12f;
    private const float ListTop = HeadTop + QuickButton.Height + 6f;
    private const float CellHeight = 44f;
    private const float CellGap = 6f;
    private const float Face = 30f;

    private sealed class Cell
    {
        public Slot Slot = null!;
        public RoundedPanel Panel = null!;
        public QuickFace Face = null!;
        public Text Name = null!;
        public Text Detail = null!;
        public RoundedButton Button = null!;
        public string? Account;
        public bool Hovered;
    }

    private Text? _world;
    private Text? _host;
    private RoundedPanel? _modePlate;
    private Text? _mode;
    private QuickButton? _leave;
    private RectTransform? _lines;
    private QuickTile? _invite;
    private QuickTile? _chat;
    private QuickTile? _info;
    private QuickTile? _paste;
    private Text? _count;
    private QuickButton? _all;
    private Text? _alone;
    private readonly List<Cell> _cells = new();
    private readonly List<User> _users = new();
    private float _height;

    public override LocaleText Title => QuickLocale.TabHere;
    public override float ContentHeight => _height;

    internal QuickTile? InviteTile => _invite;
    internal QuickTile? ChatTile => _chat;
    internal QuickTile? InfoTile => _info;
    internal QuickTile? PasteTile => _paste;
    internal QuickButton? LeaveButton => _leave;
    internal QuickButton? AllButton => _all;
    public string WorldShown => _world?.Content.Value ?? string.Empty;
    public int PeopleShown { get; private set; }

    public Slot? PersonSlot(int index) => index >= 0 && index < PeopleShown ? _cells[index].Slot : null;

    protected override void Build(Slot root, Dashboard dash)
    {
        var card = Band(root, "World", 0f, CardHeight);
        card.AttachComponent<DrawBatchRoot>();
        SettingsUI.Panel(card, BigPaint.Card, BigPaint.CardRim, DashTheme.RadiusCard);
        var lines = SettingsUI.Fill(card, "Lines", 14f, 0f, 14f, 0f);
        _lines = SettingsUI.Rect(lines);
        _world = SettingsUI.Label(lines, "Name", Bold(dash), 16f, DashTheme.Text, TextHorizontalAlignment.Left,
            new float2(0f, 1f), float2.One, new float2(0f, -32f), new float2(0f, -11f)).Shrinks();
        _world.HitTarget.Value = false;
        var under = SettingsUI.Child(lines, "Under", float2.Zero, new float2(1f, 0f), new float2(0f, 10f), new float2(0f, 28f));
        var mode = SettingsUI.Child(under, "Mode", float2.Zero, new float2(0f, 1f), float2.Zero, new float2(64f, 0f));
        _modePlate = SettingsUI.Panel(mode, DashTheme.Surface, color.Transparent, DashTheme.RadiusChip);
        _mode = QuickCentre.Ink(SettingsUI.FillLabel(mode, "Text", Bold(dash), 11.5f, DashTheme.ModeSocial, TextHorizontalAlignment.Center).Shrinks());
        _host = SettingsUI.Label(under, "Host", Regular(dash), 12.5f, DashTheme.TextDim, TextHorizontalAlignment.Left,
            float2.Zero, float2.One, new float2(72f, 0f), float2.Zero).Shrinks();
        _host.HitTarget.Value = false;
        var right = QuickCentre.Row(card, "Right", 8f, Helio.UI.Layout.MainAxisAlignment.End, 14f, 14f);
        _leave = QuickButton.InRow(dash, right, "Leave", "leave", QuickLocale.Leave, QuickButton.Look.Danger, () => QuickActions.Leave(Dash));
        _leave.Button.ActOnRelease.Value = true;

        var tiles = Cells(Band(root, "Tiles", TilesTop, QuickTile.Height), QuickActions.PasteOffered ? 4 : 3, 8f);
        _invite = QuickTile.Stacked(dash, tiles[0], "plus", ActionColour.Of(ActionColour.Invite), QuickLocale.Invite,
            () => QuickActions.Invite(Dash));
        _chat = QuickTile.Stacked(dash, tiles[1], "chat", ActionColour.Of(ActionColour.Messages), QuickLocale.ChatHere,
            () => QuickActions.ChatHere());
        _info = QuickTile.Stacked(dash, tiles[2], "session", ActionColour.Of(ActionColour.Session), QuickLocale.WorldInfo,
            () => QuickActions.Session(Dash));
        if (tiles.Length > 3)
            _paste = QuickTile.Stacked(dash, tiles[3], "paste", ActionColour.Of(ActionColour.Paste), WidgetLocale.Paste, () => QuickActions.Paste());

        var head = Band(root, "PeopleHead", HeadTop, QuickButton.Height);
        _count = SettingsUI.Label(head, "Count", Semibold(dash), DashTheme.FontSmall, DashTheme.TextDim, TextHorizontalAlignment.Left,
            float2.Zero, float2.One, float2.Zero, new float2(-120f, 0f)).Shrinks();
        _count.HitTarget.Value = false;
        var more = QuickCentre.Row(head, "More", 8f, Helio.UI.Layout.MainAxisAlignment.End);
        _all = QuickButton.InRow(dash, more, "All", null, QuickLocale.SeeAll, QuickButton.Look.Quiet, () => QuickActions.PeopleHere(Dash));
        _alone = SettingsUI.Label(root, "Alone", Regular(dash), DashTheme.FontSmall, DashTheme.TextMuted, TextHorizontalAlignment.Left,
            new float2(0f, 1f), float2.One, new float2(0f, -(ListTop + 20f)), new float2(0f, -ListTop));
        LocaleTextRegistry.Bind(_alone, QuickLocale.SafetyEmpty);
        _alone.HitTarget.Value = false;
    }

    private Cell CellAt(int index)
    {
        while (_cells.Count <= index)
        {
            int i = _cells.Count;
            float top = ListTop + i / 2 * (CellHeight + CellGap);
            bool left = i % 2 == 0;
            var slot = SettingsUI.Child(Slot, "Person" + i, new float2(left ? 0f : 0.5f, 1f), new float2(left ? 0.5f : 1f, 1f),
                new float2(left ? 0f : CellGap * 0.5f, -(top + CellHeight)), new float2(left ? -CellGap * 0.5f : 0f, -top));
            slot.AttachComponent<DrawBatchRoot>();
            var cell = new Cell { Slot = slot };
            cell.Panel = SettingsUI.Panel(slot, BigPaint.Card, BigPaint.CardRim, 10f);
            var face = SettingsUI.Child(slot, "Face", new float2(0f, 0.5f), new float2(0f, 0.5f),
                new float2(8f, -Face * 0.5f), new float2(8f + Face, Face * 0.5f));
            cell.Face = new QuickFace(Dash!, face, Face, dot: false);
            var lines = QuickCentre.Column(slot, "Lines", 1f, 8f + Face + 10f, 8f);
            cell.Name = QuickCentre.Shrink(QuickCentre.Word(lines, "Name", Semibold(Dash!), DashTheme.FontSmall, DashTheme.Text, TextHorizontalAlignment.Left));
            cell.Detail = QuickCentre.Shrink(QuickCentre.Word(lines, "Detail", Regular(Dash!), 11.5f, DashTheme.TextMuted, TextHorizontalAlignment.Left));
            cell.Button = slot.AttachComponent<RoundedButton>();
            cell.Button.CornerRadius.Value = 10f;
            cell.Button.Clicked += (_, _) =>
            {
                if (!string.IsNullOrEmpty(cell.Account))
                    QuickActions.Person(Dash, cell.Account!);
            };
            cell.Button.HoverEntered += _ => { cell.Hovered = true; Paint(cell); };
            cell.Button.HoverExited += _ => { cell.Hovered = false; Paint(cell); };
            _cells.Add(cell);
        }
        return _cells[index];
    }

    private static void Paint(Cell cell)
        => SettingsUI.SetFill(cell.Panel, cell.Hovered && cell.Button.Interactable.Value ? DashTheme.SurfaceHover : BigPaint.Card);

    protected override void Poll()
    {
        if (_world == null)
            return;
        var world = Engine.Current?.WorldManager?.FocusedWorld;
        bool has = world != null && !world.IsDestroyed && !world.IsUserspace;
        ListingStyle.SetText(_world, has ? WorldManager.DisplayName(world) : QuickLocale.NoWorld.Resolve());

        var mode = has ? world!.RootSlot?.GetComponent<WorldSettings>()?.Mode.Value ?? WorldMode.Builder : WorldMode.Builder;
        var tint = DashTheme.ModeTint(mode);
        ListingStyle.SetText(_mode!, DashTheme.ModeLabel(mode));
        ListingStyle.SetTextColor(_mode!, tint);
        SettingsUI.SetFill(_modePlate!, BigPaint.Soft(tint));
        ListingStyle.SetActive(_modePlate!.Slot, has);

        _users.Clear();
        if (has)
            world!.GetAllUsers(_users);
        _users.RemoveAll(u => u == null || u.IsDestroyed);
        User? host = _users.Find(u => u.IsHost);
        bool home = has && !QuickActions.CanLeave(world);
        ListingStyle.SetText(_host!, home ? QuickLocale.AtHome.Resolve()
            : !string.IsNullOrEmpty(host?.UserName?.Value) ? QuickLocale.HostedBy(host!.UserName!.Value).Resolve() : string.Empty);
        _leave!.SetShown(has && !home);
        SettingsUI.SetOffsets(_lines!, new float2(14f, 0f), new float2(has && !home ? -150f : -14f, 0f));

        string? noWorld = has ? null : QuickLocale.NoWorld.Resolve();
        _invite?.SetAvailable(noWorld);
        _chat?.SetAvailable(noWorld);
        _info?.SetAvailable(noWorld);
        _paste?.SetAvailable(has ? QuickActions.PasteUnavailable : noWorld);

        ListingStyle.SetText(_count!, QuickLocale.Count(_users.Count).Resolve());
        _all!.SetShown(_users.Count > 1);
        ShowPeople();
        _users.Clear();
    }

    private void ShowPeople()
    {
        // host first, then you, then by name so the rows dont jump about between refreshes
        _users.Sort((a, b) =>
        {
            int rank = Rank(a).CompareTo(Rank(b));
            return rank != 0 ? rank : string.Compare(a.UserName?.Value, b.UserName?.Value, StringComparison.CurrentCultureIgnoreCase);
        });
        var social = Engine.Current?.Social;
        bool alone = _users.Count == 1 && _users[0].IsLocal;
        ListingStyle.SetActive(_alone!.Slot, alone);
        int shown = alone ? 0 : _users.Count;
        PeopleShown = shown;
        for (int i = 0; i < shown; i++)
        {
            var user = _users[i];
            var cell = CellAt(i);
            string? account = user.AccountId?.Value;
            var friend = string.IsNullOrEmpty(account) ? null : social?.FindFriend(account!);
            cell.Account = user.IsLocal ? null : account;
            string name = user.UserName?.Value ?? WidgetLocale.Someone.Resolve();
            string? hash = user.IsLocal ? social?.OwnAvatarHash : friend?.AvatarHash;
            cell.Face.Bind(account, name, hash, user.IsLocal ? social?.OwnAnimatedPictures == true : friend?.AnimatedPictures == true, null);
            ListingStyle.SetText(cell.Name, name);
            ListingStyle.SetTextColor(cell.Name, user.IsGuest ? Lumora.Core.Components.Avatar.NameplateTheme.GuestInk : DashTheme.Text);
            string detail = (user.IsLocal ? QuickLocale.You : user.IsHost ? QuickLocale.Host : friend != null ? QuickLocale.AFriend
                : user.IsGuest ? QuickLocale.Guest : LocaleText.Empty).Resolve();
            ListingStyle.SetText(cell.Detail, detail);
            ListingStyle.SetActive(cell.Detail.Slot, detail.Length > 0);
            ListingStyle.SetInteractable(cell.Button, !string.IsNullOrEmpty(cell.Account));
            ListingStyle.SetActive(cell.Slot, true);
        }
        for (int i = shown; i < _cells.Count; i++)
        {
            if (!_cells[i].Slot.ActiveSelf.Value)
                continue;
            _cells[i].Face.Clear();
            ListingStyle.SetActive(_cells[i].Slot, false);
        }
        int rows = (shown + 1) / 2;
        _height = rows == 0 ? 0f : ListTop + rows * (CellHeight + CellGap) + 4f;
    }

    private static int Rank(User user) => user.IsHost ? 0 : user.IsLocal ? 1 : 2;
}
