// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System.Collections.Generic;
using Helio.UI;
using Helio.UI.Layout;
using Helio.UI.Listing;
using Lumora.Core.Localization;
using Lumora.Core.Management;
using Lumora.Core.Math;
using Lumora.Core.Networking.Session;
using Lumora.Core.Social;
using Lumora.Nexus.Cloud.Cdn;

namespace Lumora.Core.Components.UI;

// the chat is the dashs own screen borrowed, only the head above it is ours. when narrow the list and the chat take
// turns - xlinka
internal sealed class SocialChats
{
    private const float ListWidth = 262f;
    private const float Gap = 26f;
    // an invite card in the chat wont bloody shrink and it has to fit beside the list - xlinka
    private const float NarrowUnder = 670f;
    private const float HeadHeight = 52f;
    private const float Face = 40f;

    private readonly BigSocialPage _page;
    private readonly Slot _listHost;
    private readonly SocialList _list;
    private readonly Slot _rule;
    private readonly Slot _open;
    private readonly Slot _head;
    private readonly Slot _screen;
    private readonly Slot _nobody;
    private readonly Text _nobodyWords;
    private readonly QuickFace _face;
    private readonly Text _name;
    private readonly Text _line;
    private readonly SocialChip _go;
    private readonly SocialChip _profile;
    // only on a Rich page, let in, not now and invite
    private readonly SocialChip[] _more;
    // no chats at all, the empty note takes the whole page
    private bool _bare;
    private bool _low;
    private SocialEntry? _entry;

    public string OpenId { get; private set; } = string.Empty;
    public bool Narrow { get; private set; }
    public bool Covers => Narrow && OpenId.Length > 0;
    public SocialList List => _list;
    public Slot ScreenArea => _screen;
    public SocialChip Profile => _profile;
    public SocialChip Go => _go;
    public string NameShown => _name.Content.Value;

    public SocialChats(BigSocialPage page, Dashboard dash, Slot host)
    {
        _page = page;
        _listHost = SettingsUI.Child(host, "Chats", float2.Zero, new float2(0f, 1f), float2.Zero, new float2(ListWidth, 0f));
        _list = new SocialList(dash, _listHost, SocialCard.Mini, Press, spacing: 2f);
        _rule = SettingsUI.Child(host, "Rule", float2.Zero, new float2(0f, 1f), new float2(ListWidth + Gap * 0.5f, 0f), new float2(ListWidth + Gap * 0.5f + 1f, 0f));
        var rule = _rule.AttachComponent<Image>();
        rule.Tint.Value = BigPaint.Rule;
        rule.HitTarget.Value = false;

        _open = SettingsUI.Fill(host, "Open", ListWidth + Gap, 0f, 0f, 0f);
        _head = SettingsUI.Child(_open, "Head", new float2(0f, 1f), new float2(1f, 1f), new float2(0f, -(HeadHeight - 8f)), float2.Zero);
        var row = QuickCentre.Row(_head, "Row", 10f, MainAxisAlignment.Start);
        _face = QuickFace.InRow(dash, row, Face);
        var lines = QuickCentre.Lines(row, "Lines", 3f);
        SocialLay.Wide(lines);
        _name = QuickCentre.Word(lines, "Name", dash.FontBold.Target ?? dash.FontSemibold.Target ?? dash.Font.Target, 16f, DashTheme.Text, TextHorizontalAlignment.Left).Shrinks();
        _line = QuickCentre.Word(lines, "Line", dash.Font.Target, 12.5f, DashTheme.TextDim, TextHorizontalAlignment.Left).Shrinks();
        _more = new SocialChip[page.Rich ? 3 : 0];
        for (int i = 0; i < _more.Length; i++)
            _more[i] = new SocialChip(dash, row, "More" + i, act => { if (_entry != null) _page.Press(_entry, act); });
        _go = new SocialChip(dash, row, "Go", act => { if (_entry != null) _page.Press(_entry, act); });
        _profile = new SocialChip(dash, row, "Profile", _ => PressProfile());
        _screen = SettingsUI.Fill(_open, "Screen", 0f, 0f, 0f, HeadHeight);
        _screen.AttachComponent<Mask>().ShowShape.Value = false;

        _nobody = SettingsUI.Fill(host, "Nobody", ListWidth + Gap, 0f, 0f, 0f);
        _nobodyWords = SettingsUI.Label(_nobody, "Words", dash.Font.Target, 14f, DashTheme.TextDim, TextHorizontalAlignment.Center,
            new float2(0f, 0.5f), new float2(1f, 0.5f), new float2(20f, -30f), new float2(-20f, 30f));
        _nobodyWords.WordWrap.Value = true;
        _nobodyWords.HitTarget.Value = false;
        LocaleTextRegistry.Bind(_nobodyWords, SocialText.PickChat);
        _open.ActiveSelf.Value = false;
    }

    private void PressProfile()
    {
        if (_entry == null)
            return;
        // a friends nameplate opens on the side used last, so save it
        if (_page.Rich)
            PeopleOpenOn.Remember(chat: false);
        _page.Press(_entry, SocialAct.Open);
    }

    public void Open(string accountId)
    {
        if (OpenId == accountId)
            return;
        OpenId = accountId;
    }

    public void Close()
    {
        if (OpenId.Length == 0)
            return;
        OpenId = string.Empty;
        Arrange();
        _page.Lay();
        _page.LetScreen();
        _page.Redraw();
    }

    public bool Back()
    {
        if (!Covers)
            return false;
        Close();
        return true;
    }

    private void Press(SocialEntry entry, SocialAct act)
    {
        if (entry.AccountId == null || entry.AccountId == OpenId)
            return;
        Open(entry.AccountId);
        _page.Lay();
        Show();
        _page.Redraw();
    }

    // call when the section comes back, the shared chat screen may have been taken since
    public void Show()
    {
        Arrange();
        Draw();
        if (OpenId.Length > 0)
            _page.TakeScreen(_screen)?.ShowPart(PeopleScreen.Part.Chat, OpenId);
    }

    // low = not enough height for a chat under the full size head, so the head shrinks
    public void Layout(float width, bool low)
    {
        bool narrow = width > 1f && (width < NarrowUnder || low);
        if (low != _low)
        {
            _low = low;
            float tall = low ? Face : HeadHeight - 8f;
            SettingsUI.SetOffsets(SettingsUI.Rect(_head), new float2(0f, -tall), float2.Zero);
            SettingsUI.SetOffsets(SettingsUI.Rect(_screen), float2.Zero, new float2(0f, -(low ? Face + 4f : HeadHeight)));
        }
        if (narrow == Narrow)
            return;
        Narrow = narrow;
        Arrange();
    }

    private void Arrange()
    {
        bool open = OpenId.Length > 0;
        ListingStyle.SetActive(_listHost, !Covers);
        ListingStyle.SetActive(_rule, !Narrow && !_bare);
        ListingStyle.SetActive(_open, open);
        SettingsUI.SetAnchors(SettingsUI.Rect(_listHost), float2.Zero, new float2(Narrow || _bare ? 1f : 0f, 1f));
        SettingsUI.SetOffsets(SettingsUI.Rect(_listHost), float2.Zero, new float2(Narrow || _bare ? 0f : ListWidth, 0f));
        SettingsUI.SetOffsets(SettingsUI.Rect(_open), new float2(Narrow ? 0f : ListWidth + Gap, 0f), float2.Zero);
    }

    public void Step()
    {
        if (!Covers)
            _list.Step();
    }

    public void Draw()
    {
        var social = Engine.Current?.Social;
        if (social?.SelfId == null)
            return;
        var inbox = SocialInbox.Current;
        _list.Begin(keepPlace: true);
        bool listed = false;
        int rows = 0;
        foreach (var chat in inbox.Chats)
        {
            // not a friend any more, nobody to write to on the other side
            if (social.FindFriend(chat.UserId) is not { } friend)
                continue;
            listed |= chat.UserId == OpenId;
            rows++;
            _list.Add(RowOf(social, friend, chat));
        }
        // a chat opened to write the first message, nothing in it yet so its not in the list
        if (OpenId.Length > 0 && !listed && inbox.Loaded && social.FindFriend(OpenId) is { } fresh)
        {
            rows++;
            _list.Add(RowOf(social, fresh, null));
        }
        if (rows == 0)
            _list.Add(new SocialNoteItem("none", (inbox.Failed ? SocialText.Unreachable : inbox.Loaded ? SocialText.NoChats : PeopleLocale.Loading).Resolve()) { Icon = "chat" });
        _list.End();
        bool bare = rows == 0 && OpenId.Length == 0;
        if (bare != _bare)
        {
            _bare = bare;
            Arrange();
        }
        ListingStyle.SetActive(_nobody, !Narrow && OpenId.Length == 0 && rows > 0);
        DrawHead(social);
    }

    private SocialChatItem RowOf(ISocialService social, FriendInfo friend, ChatSummaryInfo? chat)
    {
        var entry = SocialPlaces.EntryOf("c." + friend.UserId, friend);
        entry.Line = chat?.Last == null ? string.Empty : SocialInbox.Preview(chat.Last, social.SelfId);
        entry.Unread = social.UnreadFrom(friend.UserId);
        return new SocialChatItem(entry) { When = chat?.Last == null ? string.Empty : SocialInbox.When(chat.Last.CreatedAt), Open = friend.UserId == OpenId };
    }

    private void DrawHead(ISocialService social)
    {
        if (OpenId.Length == 0 || social.FindFriend(OpenId) is not { } friend)
            return;
        var door = FriendJoinAccess.DoorOf(friend.UserId, friend.Presence);
        _entry = SocialPlaces.EntryOf("h." + friend.UserId, friend);
        _face.Bind(friend);
        ListingStyle.SetText(_name, friend.Username);
        ListingStyle.SetTextColor(_name, _entry.NameInk);
        ListingStyle.SetText(_line, _page.Writes(friend.UserId) ? PeopleLocale.ChatTyping.Resolve() : SocialPlaces.WhereOf(friend, door));
        var way = SocialPlaces.DeedOf(friend, door, null);
        _go.Show(way != null);
        if (way is { } deed)
            _go.Set(deed);
        _profile.Set(new SocialDeed(SocialAct.Open, PeopleLocale.TabProfile.Resolve(), null));
        if (_more.Length > 0)
            DrawMore(friend);
    }

    private void DrawMore(FriendInfo friend)
    {
        var deeds = new List<SocialDeed>(3);
        if (JoinAskDesk.Current.FromFriend(friend.UserId) is { } ask)
        {
            _entry!.Ref = ask.Key;
            var join = ActionColour.Of(ActionColour.Join);
            if (ask.Working)
                deeds.Add(new SocialDeed(SocialAct.LetIn, (ask.PassesOn ? JoinAskLocale.RowWithHost : JoinAskLocale.RowInviting).Resolve(), null, false));
            else
            {
                deeds.Add(new SocialDeed(SocialAct.LetIn, (ask.PassesOn ? JoinAskLocale.AskHost : JoinAskLocale.LetIn).Resolve(), join));
                deeds.Add(new SocialDeed(SocialAct.NotNow, JoinAskLocale.NotNow.Resolve(), null));
            }
        }
        // no invite button while they ask to join, letting them in already is the invite
        else if (Engine.Current?.WorldManager?.FocusedWorld is { IsDestroyed: false, IsUserspace: false } world
            && SessionInvites.RightOf(world, world.LocalUser).Allowed && SessionInvites.UserOf(world, friend.UserId) == null)
            deeds.Add(new SocialDeed(SocialAct.Invite, InviteLocale.Invite.Resolve(), ActionColour.Of(ActionColour.Invite), true, InviteLocale.InviteTo(WorldManager.DisplayName(world)).Resolve()));
        for (int i = 0; i < _more.Length; i++)
        {
            _more[i].Show(i < deeds.Count);
            if (i < deeds.Count)
                _more[i].Set(deeds[i]);
        }
    }
}
