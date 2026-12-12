// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using Helio.UI;
using Helio.UI.Listing;
using Lumora.Core.Localization;
using Lumora.Core.Math;
using Lumora.Nexus.Cloud.Cdn;

namespace Lumora.Core.Components.UI;

[ComponentCategory("Hidden")]
[UserspaceOnly]
public sealed class QuickSocialPage : QuickPage
{
    private const float TilesHeight = 84f;
    private const float ListHeadingTop = 100f;
    private const float ListTop = 128f;
    private const float RowGap = 8f;
    private const int MaxRows = 4;
    // chips lay from the right edge in, Chat is on every row so it takes the edge and Join comes and goes beside it
    private const int JoinChip = 0;
    private const int ChatChip = 1;

    private QuickTile? _friends;
    private QuickTile? _groups;
    private QuickTile? _messages;
    private QuickTile? _requests;
    private Text? _listHeading;
    private Text? _more;
    private Text? _empty;
    private Slot? _signIn;
    private readonly QuickPersonRow?[] _rows = new QuickPersonRow?[MaxRows];
    private readonly List<FriendInfo> _online = new();
    private readonly Dictionary<string, string> _refused = new(StringComparer.Ordinal);

    public override LocaleText Title => QuickLocale.TabSocial;

    internal QuickTile? FriendsTile => _friends;
    internal QuickTile? GroupsTile => _groups;
    internal QuickTile? MessagesTile => _messages;
    internal QuickTile? RequestsTile => _requests;
    internal IReadOnlyList<QuickPersonRow?> Rows => _rows;
    public int OnlineShown { get; private set; }
    public Slot? SignInSlot => _signIn;

    protected override void Build(Slot root, Dashboard dash)
    {
        var tiles = Cells(Band(root, "Tiles", 0f, TilesHeight), 4, 12f);
        _friends = QuickTile.Inline(dash, tiles[0], "friends", ActionColour.Of(ActionColour.Friends), QuickLocale.Friends,
            () => QuickActions.Friends(Dash));
        _groups = QuickTile.Inline(dash, tiles[1], "groups", ActionColour.Of(ActionColour.Groups), QuickLocale.Groups,
            () => QuickActions.Groups(Dash));
        _messages = QuickTile.Inline(dash, tiles[2], "chat", ActionColour.Of(ActionColour.Messages), QuickLocale.Messages,
            () => QuickActions.Messages(Dash));
        _requests = QuickTile.Inline(dash, tiles[3], "plus", ActionColour.Of(ActionColour.Requests), QuickLocale.Requests,
            () => QuickActions.Requests(Dash));

        _listHeading = Heading(root, dash, "OnlineHeading", ListHeadingTop, QuickLocale.OnlineNow);
        _more = SettingsUI.Label(root, "More", Semibold(dash), DashTheme.FontSmall, DashTheme.Accent, TextHorizontalAlignment.Right,
            new float2(0f, 1f), new float2(1f, 1f), new float2(0f, -(ListHeadingTop + 22f)), new float2(-2f, -ListHeadingTop));
        var moreButton = _more.Slot.AttachComponent<Button>();
        moreButton.Clicked += (_, _) => QuickActions.Friends(Dash);

        for (int i = 0; i < MaxRows; i++)
        {
            var host = Band(root, "Online" + i, ListTop + i * (QuickPersonRow.Height + RowGap), QuickPersonRow.Height);
            _rows[i] = QuickPersonRow.Build(dash, host, PressRow, 86f, 86f);
            host.ActiveSelf.Value = false;
        }

        _empty = SettingsUI.Label(root, "Empty", Regular(dash), DashTheme.FontBody, DashTheme.TextDim, TextHorizontalAlignment.Left,
            new float2(0f, 1f), new float2(1f, 1f), new float2(2f, -(ListTop + 40f)), new float2(0f, -ListTop));
        _empty.WordWrap.Value = true;
        _empty.HitTarget.Value = false;

        _signIn = Band(root, "SignIn", ListTop + 48f, 40f, 0f, 0f);
        SettingsUI.SetAnchors(SettingsUI.Rect(_signIn), new float2(0f, 1f), new float2(0f, 1f));
        SettingsUI.SetOffsets(SettingsUI.Rect(_signIn), new float2(0f, -(ListTop + 88f)), new float2(180f, -(ListTop + 48f)));
        var chip = SettingsChip.Build(_signIn, Semibold(dash), DashTheme.FontBody, DashTheme.RadiusControl);
        QuickCentre.Ink(chip.Text);
        var hue = ActionColour.Of(ActionColour.Profile);
        chip.SetPaint(hue.WithAlpha(0.22f), hue.WithAlpha(0.34f), hue.WithAlpha(0.6f), DashTheme.GlyphInk(hue), 1.25f);
        LocaleTextRegistry.Bind(chip.Text, QuickLocale.SignIn);
        chip.Button.Clicked += (_, _) => SignIn();
        _signIn.ActiveSelf.Value = false;
    }

    private void SignIn()
    {
        var dash = Dash;
        if (dash?.DeskScreen is HomeScreen home)
            home.OpenSignIn();
        else
            dash?.TopBar?.Account?.OpenSignInDialog();
    }

    private void PressRow(QuickPersonRow row, int chip)
    {
        if (row.Tag is not FriendInfo friend)
            return;
        if (chip == ChatChip)
        {
            QuickActions.Chat(Dash, friend.UserId);
            return;
        }
        var id = friend.UserId;
        FriendJoin.Go(friend.Presence, World, Dash, reason =>
        {
            _refused[id] = reason;
            Poll();
        });
    }

    protected override void Poll()
    {
        if (_friends == null)
            return;
        var social = Engine.Current?.Social;
        bool signedIn = social is { IsReady: true } && social.SelfId != null;
        string? signedOut = signedIn ? null : QuickLocale.SignedOut.Resolve();
        _friends.SetAvailable(signedOut);
        _groups!.SetAvailable(signedOut);
        _messages!.SetAvailable(signedOut);
        _requests!.SetAvailable(signedOut);

        _online.Clear();
        int unread = 0;
        int waiting = 0;
        if (signedIn)
        {
            foreach (var friend in social!.Friends)
            {
                if (PeopleFormat.IsOnline(friend.Presence?.Mode))
                    _online.Add(friend);
            }
            _online.Sort((a, b) => a.Pinned != b.Pinned ? (a.Pinned ? -1 : 1)
                : string.Compare(a.Username, b.Username, StringComparison.OrdinalIgnoreCase));
            unread = social.UnreadTotal;
            foreach (var request in social.Requests)
            {
                if (request.Incoming)
                    waiting++;
            }
        }
        _friends.SetNote(signedIn ? QuickLocale.Online(_online.Count).Resolve() : string.Empty);
        _groups.SetNote(string.Empty);
        _messages.SetNote(unread > 0 ? QuickLocale.Unread(unread).Resolve() : string.Empty);
        _messages.SetBadge(unread);
        _requests.SetNote(waiting > 0 ? QuickLocale.Waiting(waiting).Resolve() : string.Empty);
        _requests.SetBadge(waiting);

        int shown = System.Math.Min(_online.Count, MaxRows);
        OnlineShown = shown;
        for (int i = 0; i < MaxRows; i++)
        {
            var row = _rows[i]!;
            bool on = i < shown;
            ListingStyle.SetActive(row.Slot, on);
            if (!on)
            {
                row.Tag = null;
                continue;
            }
            var friend = _online[i];
            row.Tag = friend;
            string where = _refused.TryGetValue(friend.UserId, out var refusal) ? refusal : PeopleFormat.WhereLine(friend.Presence);
            row.Bind(friend.Username, PeopleFormat.NameColor(friend.NameColor), where, PeopleFormat.StatusColor(friend.Presence?.Mode), friend.UserId);
            var chatHue = ActionColour.Of(ActionColour.Messages);
            row.SetChip(ChatChip, QuickLocale.Chat.Resolve(), chatHue, true, true);
            bool canJoin = FriendJoinAccess.CanJoin(friend.Presence);
            bool located = FriendJoinAccess.HasLocation(friend.Presence);
            row.SetChip(JoinChip, QuickLocale.Join.Resolve(), ActionColour.Of(ActionColour.Join), located, canJoin,
                canJoin ? string.Empty : FriendJoinAccess.Reason(friend.Presence).Resolve());
        }

        if (_more != null)
        {
            int rest = _online.Count - shown;
            ListingStyle.SetText(_more, rest > 0 ? "+" + rest : string.Empty);
        }
        if (_empty != null)
        {
            string text = !signedIn ? QuickLocale.SignedOut.Resolve() : shown == 0 ? QuickLocale.NobodyOnline.Resolve() : string.Empty;
            ListingStyle.SetText(_empty, text);
            ListingStyle.SetActive(_empty.Slot, text.Length > 0);
        }
        if (_signIn != null)
            ListingStyle.SetActive(_signIn, !signedIn && Engine.Current?.CDNClient?.IsAuthenticated != true);
    }
}
