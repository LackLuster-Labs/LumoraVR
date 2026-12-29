// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using Lumora.Core.Localization;
using Lumora.Core.Management;
using Lumora.Core.Math;
using Lumora.Core.Networking.Session;
using Lumora.Core.Social;
using Lumora.Nexus.Cloud.Cdn;

namespace Lumora.Core.Components.UI;

public sealed partial class BigSocialPage
{
    private const float SearchPause = 0.35f;
    private const float ColumnWidth = 360f;
    private const float PlaceColumnWidth = 220f;
    // from this width the volume and three buttons still fit beside the name
    private const float HereBeside = 660f;
    // seconds of silence before the service counts as out of reach and not only slow
    private const float ServicePatience = 6f;

    private string _query = string.Empty;
    private float _searchWait = -1f;
    private string _foundFor = string.Empty;
    private bool _searchFailed;
    private List<UserSearchResult> _found = new();
    private readonly List<User> _users = new();
    private long _hereSeen;
    private float _serviceWait;

    private void Typed(string text)
    {
        text = text.Trim();
        if (text == _query)
            return;
        bool was = Searching;
        _query = text;
        _searchWait = text.Length >= 2 ? SearchPause : -1f;
        _dirty = true;
        if (was != Searching)
            Turn(top: true);
        else
            _keepPlace = false;
    }

    private void SearchNow()
    {
        if (_query.Length >= 2 && _foundFor != _query)
            _searchWait = 0f;
    }

    private void ClearSearch()
    {
        _query = string.Empty;
        _searchWait = -1f;
        _foundFor = string.Empty;
        _head?.Clear();
    }

    private void StepSearch(float delta)
    {
        if (_searchWait < 0f)
            return;
        _searchWait -= delta;
        if (_searchWait > 0f)
            return;
        _searchWait = -1f;
        Search(_query);
    }

    private async void Search(string words)
    {
        var social = Engine.Current?.Social;
        var world = World;
        if (social == null || world == null)
            return;
        _searchFailed = false;
        _foundFor = string.Empty;
        _dirty = true;
        ApiResponse<List<UserSearchResult>>? answer = null;
        try
        {
            answer = await social.SearchAsync(words);
        }
        catch (Exception ex)
        {
            Logging.Logger.Warn($"BigSocialPage: search failed - {ex.Message}");
        }
        world.RunInUpdates(0, () =>
        {
            // drops the results of a search that has been typed over since
            if (IsDestroyed || words != _query)
                return;
            _foundFor = words;
            _searchFailed = answer is not { Success: true };
            _found = answer?.Data ?? new List<UserSearchResult>();
            _dirty = true;
        });
    }

    // signed in but the first lists arent here yet, true when the text about that has to change
    private bool WaitsForService(ISocialService? social)
    {
        if (social is not { IsReady: false, SelfId: not null })
        {
            _serviceWait = 0f;
            return false;
        }
        float before = _serviceWait;
        _serviceWait += PollInterval;
        return before < ServicePatience && _serviceWait >= ServicePatience;
    }

    private void Draw(ISocialService? social, bool keep)
    {
        var list = _list!;
        list.Begin(keep);
        if (Searching)
            DrawFound(social);
        else if (_section == QuickMenu.SocialSection.Here)
            DrawHere(social);
        else if (social?.SelfId == null)
            AddSignIn();
        else if (!social.IsReady)
            list.Add(new SocialNoteItem("wait", (_serviceWait >= ServicePatience ? SocialText.Unreachable : PeopleLocale.Loading).Resolve()));
        else
            DrawSection(social);
        list.End();
    }

    private void AddSignIn()
        => _list!.Add(new SocialNoteItem("out", (Rich ? PeopleLocale.SignedOutBody : QuickLocale.SignedOut).Resolve()) { Icon = "avatar", Button = QuickLocale.SignIn.Resolve(), Press = SignIn });

    private void DrawSection(ISocialService social)
    {
        switch (_section)
        {
            case QuickMenu.SocialSection.Where:
                DrawWhere(social);
                break;
            case QuickMenu.SocialSection.Friends:
                DrawFriends(social);
                break;
            case QuickMenu.SocialSection.Requests:
                DrawRequests(social);
                break;
            case QuickMenu.SocialSection.Blocked:
                DrawBlocked(social);
                break;
        }
    }

    private int Columns => _width >= ColumnWidth * 2f ? 2 : 1;

    private void Cards(string key, List<SocialEntry> people, int? columns = null)
    {
        int across = columns ?? Columns;
        for (int i = 0; i < people.Count; i += across)
        {
            var line = new SocialCardsItem(key + people[i].Key) { Columns = across };
            for (int j = i; j < i + across && j < people.Count; j++)
                line.People.Add(people[j]);
            _list!.Add(line);
        }
    }

    private void DrawWhere(ISocialService social)
    {
        if (social.Friends.Count == 0)
        {
            _list!.Add(new SocialNoteItem("none", SocialText.NoFriends.Resolve()));
            return;
        }
        var places = SocialPlaces.Read(social, _desk.Refused);
        int columns = System.Math.Clamp((int)(_width / PlaceColumnWidth), 1, 3);
        foreach (var place in places)
            _list!.Add(new SocialPlaceItem(place) { Columns = columns });
        if (places.Count == 0)
        {
            _list!.Add(new SocialNoteItem("nobody", QuickLocale.NobodyOnline.Resolve())
            {
                Button = SocialText.All.Resolve(),
                Press = () => PickSection(QuickMenu.SocialSection.Friends),
            });
        }
    }

    private void DrawFriends(ISocialService social)
    {
        if (social.Friends.Count == 0)
        {
            _list!.Add(new SocialNoteItem("none", SocialText.NoFriends.Resolve()));
            return;
        }
        if (Rich)
        {
            DrawSorted(social);
            return;
        }
        var online = new List<FriendInfo>();
        var offline = new List<FriendInfo>();
        foreach (var friend in social.Friends)
            (PeopleFormat.IsOnline(friend.Presence?.Mode) ? online : offline).Add(friend);
        online.Sort(SocialPlaces.ByName);
        offline.Sort(SocialPlaces.ByName);
        if (online.Count > 0)
        {
            _list!.Add(new SocialHeadItem("h.on", SocialText.Online(online.Count).Resolve()));
            Cards("on.", Entries(social, online));
        }
        if (offline.Count > 0)
        {
            _list!.Add(new SocialHeadItem("h.off", SocialText.Offline(offline.Count).Resolve()));
            Cards("off.", Entries(social, offline));
        }
    }

    private void DrawSorted(ISocialService social)
    {
        var pinned = new List<FriendInfo>();
        var inWorld = new List<FriendInfo>();
        var online = new List<FriendInfo>();
        var offline = new List<FriendInfo>();
        var bots = new List<FriendInfo>();
        foreach (var friend in social.Friends)
        {
            (friend.Pinned ? pinned : AccountKinds.IsBot(friend.AccountKind) ? bots : PeopleFormat.InWorld(friend.Presence) ? inWorld
                : PeopleFormat.IsOnline(friend.Presence?.Mode) ? online : offline).Add(friend);
        }
        void Part(string key, LocaleText title, List<FriendInfo> friends)
        {
            if (friends.Count == 0)
                return;
            friends.Sort((a, b) =>
            {
                int unread = social.UnreadFrom(b.UserId).CompareTo(social.UnreadFrom(a.UserId));
                return unread != 0 ? unread : SocialPlaces.ByName(a, b);
            });
            _list!.Add(new SocialHeadItem("h." + key, SocialText.Pair(title.Resolve(), friends.Count.ToString()).Resolve()));
            Cards(key + ".", Entries(social, friends));
        }
        Part("pin", PeopleLocale.SectionPinned, pinned);
        Part("world", PeopleLocale.SectionInWorld, inWorld);
        Part("on", PeopleLocale.SectionOnline, online);
        Part("off", PeopleLocale.SectionOffline, offline);
        Part("bot", PeopleLocale.SectionBots, bots);
    }

    private List<SocialEntry> Entries(ISocialService social, List<FriendInfo> friends)
    {
        var entries = new List<SocialEntry>(friends.Count);
        foreach (var friend in friends)
            entries.Add(SocialPlaces.FriendEntry(social, friend, _desk.Refused, Rich));
        return entries;
    }

    private void DrawRequests(ISocialService social)
    {
        var asks = JoinAskDesk.Current.Entries;
        var incoming = new List<SocialEntry>();
        var outgoing = new List<SocialEntry>();
        foreach (var request in social.Requests)
        {
            var entry = new SocialEntry
            {
                Key = "r." + request.Id,
                AccountId = request.OtherId,
                Name = request.OtherName,
                NameInk = PeopleFormat.NameColor(request.NameColor),
                Hash = request.AvatarHash,
                Moving = request.AnimatedPictures,
                Ref = request.Id,
                Line = (request.Incoming ? PeopleLocale.AskedAgo(PeopleFormat.Ago(request.CreatedAt)) : PeopleLocale.SentAgo(PeopleFormat.Ago(request.CreatedAt))).Resolve(),
            };
            _desk.Say(entry);
            if (request.Incoming)
            {
                entry.Offer(SocialAct.Accept, PeopleLocale.Accept.Resolve(), ActionColour.Of(ActionColour.Friends))
                    .Offer(SocialAct.Decline, PeopleLocale.Decline.Resolve(), null);
                incoming.Add(entry);
            }
            else
            {
                entry.Offer(SocialAct.Cancel, PeopleLocale.Cancel.Resolve(), null);
                outgoing.Add(entry);
            }
        }
        if (asks.Count == 0 && incoming.Count == 0 && outgoing.Count == 0)
        {
            _list!.Add(new SocialNoteItem("none", SocialText.NoRequests.Resolve()) { Icon = "plus" });
            return;
        }
        if (asks.Count > 0)
        {
            var people = new List<SocialEntry>(asks.Count);
            foreach (var ask in asks)
                people.Add(_desk.Say(SocialAlerts.AskEntry(ask)));
            _list!.Add(new SocialHeadItem("h.asks", SocialText.WantIn(asks.Count).Resolve()));
            Cards("ask.", people, 1);
        }
        if (incoming.Count > 0)
        {
            _list!.Add(new SocialHeadItem("h.in", SocialText.WantFriends(incoming.Count).Resolve()));
            Cards("in.", incoming);
        }
        if (outgoing.Count > 0)
        {
            _list!.Add(new SocialHeadItem("h.out", SocialText.YouAsked(outgoing.Count).Resolve()));
            Cards("out.", outgoing);
        }
    }

    private void DrawBlocked(ISocialService social)
    {
        if (social.Blocks.Count == 0)
        {
            _list!.Add(new SocialNoteItem("none", PeopleLocale.BlockedEmpty.Resolve()) { Icon = "lock" });
            return;
        }
        var people = new List<SocialEntry>(social.Blocks.Count);
        foreach (var block in social.Blocks)
        {
            var entry = new SocialEntry
            {
                Key = "b." + block.UserId,
                AccountId = block.UserId,
                Name = block.Username,
                NameInk = PeopleFormat.NameColor(block.NameColor),
                Hash = block.AvatarHash,
                Line = PeopleLocale.BlockedSince(PeopleFormat.Ago(block.CreatedAt)).Resolve(),
            };
            people.Add(_desk.Say(entry).Offer(SocialAct.Unblock, PeopleLocale.Unblock.Resolve(), ActionColour.Of(ActionColour.Unblock)));
        }
        Cards("b.", people);
    }

    private void DrawFound(ISocialService? social)
    {
        if (social?.SelfId == null)
        {
            AddSignIn();
            return;
        }
        var mine = new List<FriendInfo>();
        foreach (var friend in social.Friends)
        {
            if (friend.Username.Contains(_query, StringComparison.CurrentCultureIgnoreCase))
                mine.Add(friend);
        }
        mine.Sort(static (a, b) =>
        {
            bool onA = PeopleFormat.IsOnline(a.Presence?.Mode), onB = PeopleFormat.IsOnline(b.Presence?.Mode);
            return onA != onB ? onA ? -1 : 1 : SocialPlaces.ByName(a, b);
        });
        if (mine.Count > 0)
        {
            _list!.Add(new SocialHeadItem("h.mine", PeopleLocale.SearchFriends.Resolve()));
            Cards("s.f.", Entries(social, mine));
        }
        void Note(string key, LocaleText words, bool loud = false, string icon = "inspect")
            => _list!.Add(new SocialNoteItem(key, words.Resolve()) { Icon = icon, Aside = mine.Count > 0, Loud = loud });
        if (_query.Length < 2)
        {
            Note("short", PeopleLocale.SearchShort);
            return;
        }
        if (_foundFor != _query)
        {
            Note("busy", PeopleLocale.Searching);
            return;
        }
        if (_searchFailed)
        {
            _list!.Add(new SocialNoteItem("failed", PeopleLocale.LoadFailed.Resolve())
            {
                Icon = "alert",
                Loud = true,
                Button = PeopleLocale.ChatRetry.Resolve(),
                Press = () => Search(_query),
            });
            return;
        }
        var others = new List<SocialEntry>();
        foreach (var hit in _found)
        {
            if (social.IsFriend(hit.Id) || hit.Id == social.SelfId)
                continue;
            var entry = new SocialEntry
            {
                Key = "s.a." + hit.Id,
                AccountId = hit.Id,
                Name = hit.Username,
                NameInk = PeopleFormat.NameColor(hit.NameColor),
                Hash = hit.AvatarHash,
                Moving = hit.AnimatedPictures,
                Line = AccountKinds.IsBot(hit.AccountKind) ? PeopleLocale.ChipBot.Resolve() : string.Empty,
            };
            OfferTie(social, entry);
            others.Add(_desk.Say(entry));
        }
        if (others.Count > 0)
        {
            _list!.Add(new SocialHeadItem("h.all", PeopleLocale.SearchAccounts.Resolve()));
            Cards("s.a.", others);
        }
        else if (mine.Count == 0)
        {
            Note("nobody", PeopleLocale.SearchNone);
        }
    }

    private static void OfferTie(ISocialService social, SocialEntry entry)
    {
        string id = entry.AccountId!;
        var friends = ActionColour.Of(ActionColour.Friends);
        if (social.IsBlocked(id))
        {
            entry.Offer(SocialAct.Unblock, PeopleLocale.Unblock.Resolve(), ActionColour.Of(ActionColour.Unblock));
            return;
        }
        foreach (var request in social.Requests)
        {
            if (request.OtherId != id)
                continue;
            entry.Ref = request.Id;
            if (request.Incoming)
                entry.Offer(SocialAct.Accept, PeopleLocale.Accept.Resolve(), friends).Offer(SocialAct.Decline, PeopleLocale.Decline.Resolve(), null);
            else
                entry.Offer(SocialAct.Cancel, PeopleLocale.CancelRequest.Resolve(), null);
            return;
        }
        entry.Offer(SocialAct.Add, PeopleLocale.AddFriend.Resolve(), friends);
    }

    private static World? HereWorld
        => Engine.Current?.WorldManager?.FocusedWorld is { IsDestroyed: false, IsUserspace: false } world ? world : null;

    // hashed on every poll because a mute or a late user name raises nothing to listen to - xlinka
    private bool HereMoved()
    {
        long seen = 17;
        if (HereWorld is { } world)
        {
            _users.Clear();
            world.GetAllUsers(_users);
            seen = seen * 31 + world.GetHashCode();
            foreach (var user in _users)
            {
                if (user != null && !user.IsDestroyed)
                    seen = seen * 31 + user.GetHashCode() * 8L + (user.IsAudioLocallyBlocked ? 1 : 0) + (user.IsBlockedByMe ? 2 : 0) + (user.UserName.Value?.GetHashCode() ?? 0);
            }
            _users.Clear();
        }
        if (seen == _hereSeen)
            return false;
        _hereSeen = seen;
        return true;
    }

    private void DrawHere(ISocialService? social)
    {
        var world = HereWorld;
        if (world == null)
        {
            _list!.Add(new SocialNoteItem("noworld", QuickLocale.NoWorld.Resolve()) { Icon = "location" });
            return;
        }
        _users.Clear();
        world.GetAllUsers(_users);
        _users.RemoveAll(static u => u == null || u.IsDestroyed);
        _users.Sort(static (a, b) => a.IsLocal != b.IsLocal ? a.IsLocal ? 1 : -1
            : string.Compare(a.UserName.Value, b.UserName.Value, StringComparison.CurrentCultureIgnoreCase));
        _list!.Add(new SocialHeadItem("h.here", SocialText.HereIn(_users.Count, WorldManager.DisplayName(world)).Resolve()));
        bool stacked = _width < HereBeside;
        foreach (var user in _users)
            _list.Add(new SocialHereItem(HereEntry(social, user)) { Stacked = stacked });
        if (_users.Count <= 1)
            _list.Add(new SocialNoteItem("alone", SocialText.Alone.Resolve()) { Aside = true });
        else if (SessionInvites.IsHostTeam(world, world.LocalUser))
        {
            _list.Add(new SocialNoteItem("host", SocialText.HostToolsLine.Resolve())
            {
                Icon = "shield",
                Button = SocialText.HostTools.Resolve(),
                Press = () => QuickActions.Open<SessionScreen>(Dash, session => session.ShowUsers()),
            });
        }
        _users.Clear();
    }

    private SocialEntry HereEntry(ISocialService? social, User user)
    {
        string? account = user.IsLocal ? social?.SelfId : user.AccountId?.Value;
        bool guest = string.IsNullOrEmpty(account);
        var look = guest ? default : _faces.Of(account!, null, null);
        var friend = guest ? null : social?.FindFriend(account!);
        bool blocked = !user.IsLocal && user.IsBlockedByMe;
        bool muted = !user.IsLocal && user.IsAudioLocallyBlocked;
        var entry = new SocialEntry
        {
            Key = "here." + user.ReferenceID,
            AccountId = guest ? null : account,
            User = user,
            Name = user.UserName?.Value ?? WidgetLocale.Someone.Resolve(),
            NameInk = guest ? Lumora.Core.Components.Avatar.NameplateTheme.GuestInk : friend != null ? PeopleFormat.NameColor(friend.NameColor) : DashTheme.Text,
            Hash = look.Hash,
            Moving = look.Animated,
            Mode = friend?.Presence?.Mode,
            Line = blocked ? SessionLocale.BlockedByYou.Resolve() : muted ? SessionLocale.MutedForMe.Resolve() : user.IsLocal ? PeopleLocale.You.Resolve()
                : guest ? QuickLocale.Guest.Resolve() : friend != null ? PeopleLocale.Friend.Resolve() : string.Empty,
        };
        if (user.IsLocal)
            return entry;
        _desk.Say(entry);
        bool signedIn = social?.SelfId != null;
        if (!guest && signedIn && friend == null && !blocked)
            OfferTie(social!, entry);
        entry.Offer(SocialAct.Mute, (muted ? QuickLocale.Unmute : QuickLocale.MuteForMe).Resolve(), null);
        if (!guest && signedIn)
        {
            entry.Deeds.Add(blocked ? new SocialDeed(SocialAct.Unblock, QuickLocale.Unblock.Resolve(), ActionColour.Of(ActionColour.Unblock))
                : new SocialDeed(SocialAct.Block, QuickLocale.Block.Resolve(), DashTheme.NegativeHover, Quiet: true));
        }
        return entry;
    }
}
