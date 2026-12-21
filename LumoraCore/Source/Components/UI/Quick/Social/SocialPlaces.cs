// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using Lumora.Core.Components.UI.Worlds;
using Lumora.Core.Social;
using Lumora.Core.WorldBrowsing;
using Lumora.Nexus.Cloud;
using Lumora.Nexus.Cloud.Cdn;

namespace Lumora.Core.Components.UI;

// friends grouped by the world they are in, only from what each friend lets this account see - xlinka
internal static class SocialPlaces
{
    // worlds with the most friends first, then the hidden ones, then friends in no world
    public static List<SocialPlace> Read(ISocialService social, Dictionary<string, string> refused)
    {
        var bySession = new Dictionary<string, SocialPlace>(StringComparer.OrdinalIgnoreCase);
        var places = new List<SocialPlace>();
        var hidden = new SocialPlace { Key = "hidden", Kind = SocialPlace.Sort.Hidden, Name = SocialText.Hidden.Resolve(), Line = SocialText.HiddenLine.Resolve() };
        var nowhere = new SocialPlace { Key = "nowhere", Kind = SocialPlace.Sort.Nowhere, Name = SocialText.Nowhere.Resolve(), Line = SocialText.NowhereLine.Resolve() };
        foreach (var friend in social.Friends)
        {
            var presence = friend.Presence;
            if (!PeopleFormat.IsOnline(presence?.Mode))
                continue;
            if (!FriendJoinAccess.HasLocation(presence))
            {
                (presence!.IsPrivate || !string.IsNullOrEmpty(presence.WorldName) ? hidden : nowhere).Friends.Add(friend);
                continue;
            }
            if (!bySession.TryGetValue(presence!.SessionId!, out var place))
            {
                bySession[presence.SessionId!] = place = new SocialPlace { Key = presence.SessionId!, Name = presence.WorldName ?? string.Empty };
                places.Add(place);
            }
            place.Friends.Add(friend);
        }

        if (places.Count > 0)
        {
            foreach (var session in WorldDirectory.Sessions(new SessionFilter { IncludeOpenHere = true }))
            {
                if (bySession.TryGetValue(session.SessionId, out var place))
                    place.Session = session;
            }
        }
        foreach (var place in places)
            Describe(place, refused);
        places.Sort(static (a, b) =>
        {
            bool openA = a.Deed is { Live: true }, openB = b.Deed is { Live: true };
            if (openA != openB)
                return openA ? -1 : 1;
            return b.Friends.Count != a.Friends.Count ? b.Friends.Count.CompareTo(a.Friends.Count)
                : string.Compare(a.Name, b.Name, StringComparison.OrdinalIgnoreCase);
        });
        if (hidden.Friends.Count > 0)
            places.Add(hidden);
        if (nowhere.Friends.Count > 0)
            places.Add(nowhere);
        foreach (var place in places)
        {
            place.Friends.Sort(ByName);
            foreach (var friend in place.Friends)
            {
                var entry = EntryOf("w." + friend.UserId, friend);
                // the card already says the world name, so this line is the friends status
                entry.Line = friend.StatusText.Length > 0 ? friend.StatusText : PeopleFormat.StatusLabel(friend.Presence?.Mode);
                place.Entries.Add(entry);
            }
        }
        return places;
    }

    private static void Describe(SocialPlace place, Dictionary<string, string> refused)
    {
        var session = place.Session;
        string? worldId = session?.ListedWorldId ?? (session == null ? place.Friends[0].Presence?.WorldId : session.WorldId);
        if (session != null)
            place.World = QuickWorldEntry.FromSession(session);
        else if (!string.IsNullOrEmpty(worldId) && WorldDirectory.Cached(worldId!) is { } record)
            place.World = QuickWorldEntry.FromWorld(record);
        if (session != null && session.Name.Length > 0)
            place.Name = session.Name;
        if (place.Name.Length == 0)
            place.Name = SocialText.Hidden.Resolve();

        // an open door wins, then one that takes an ask, otherwise it says why its shut
        FriendDoor best = FriendDoor.None;
        foreach (var friend in place.Friends)
        {
            var door = FriendJoinAccess.DoorOf(friend.UserId, friend.Presence);
            if (place.Way == null || Rank(door) < Rank(best))
                (place.Way, best) = (friend, door);
        }
        place.Deed = DeedOf(place.Way!, best, session, many: place.Friends.Count > 1);

        string? said = FriendJoinAccess.LineOf(best) ?? refused.GetValueOrDefault(place.Way!.UserId);
        if (said != null)
            place.Line = said;
        else if (session != null)
            place.Line = SocialText.Pair(SocialText.PeopleOf(session.People, session.Capacity).Resolve(), AccessOf(session.Access, session.MembersOnly)).Resolve();
        else
            place.Line = best is FriendDoor.Ask or FriendDoor.Asked ? SocialText.Shut.Resolve()
                : best == FriendDoor.Join ? PeopleFormat.StatusLabel(place.Way!.Presence?.Mode) : FriendJoinAccess.Reason(place.Way!.Presence).Resolve();
    }

    private static int Rank(FriendDoor door) => door switch
    {
        FriendDoor.Join => 0,
        FriendDoor.Invited => 1,
        FriendDoor.Asked or FriendDoor.Waiting => 2,
        FriendDoor.Ask => 3,
        FriendDoor.Failed => 4,
        FriendDoor.Shut => 5,
        _ => 6,
    };

    private static string AccessOf(SessionVisibility access, bool membersOnly) => (membersOnly ? AccessLabels.MembersOnly : access switch
    {
        SessionVisibility.Public => SocialText.OpenToAll,
        SessionVisibility.Contacts => SocialText.FriendsOnly,
        SessionVisibility.LAN => SocialText.NetworkOnly,
        _ => SocialText.InvitedOnly,
    }).Resolve();

    // null when theres nowhere to go
    public static SocialDeed? DeedOf(FriendInfo friend, FriendDoor door, LiveSession? session, bool many = false)
    {
        var join = ActionColour.Of(ActionColour.Join);
        var presence = friend.Presence;
        if (FriendJoinAccess.OpenHere(presence?.SessionId) is { } open)
        {
            bool here = ReferenceEquals(open, Engine.Current?.WorldManager?.FocusedWorld);
            return new SocialDeed(SocialAct.Join, (here ? SocialText.WithYou : SocialText.GoThere).Resolve(), join, !here);
        }
        string tip = FriendJoinAccess.Tip(door, friend.Username, presence);
        switch (door)
        {
            case FriendDoor.None:
                return null;
            case FriendDoor.Ask:
                return new SocialDeed(SocialAct.Join, JoinAskLocale.Ask.Resolve(), ActionColour.Of(ActionColour.Requests), true, tip);
            case FriendDoor.Asked:
            case FriendDoor.Waiting:
                return new SocialDeed(SocialAct.Join, JoinAskLocale.Asked.Resolve(), null, false, tip);
            case FriendDoor.Failed:
                return new SocialDeed(SocialAct.Join, JoinAskLocale.Ask.Resolve(), null, false, tip);
            case FriendDoor.Shut when presence?.JoinStatus == "full":
                session ??= SessionOf(presence.SessionId);
                if (session == null || session.Entry.AllJoinUrls.Count == 0)
                    return new SocialDeed(SocialAct.Join, SocialText.Full.Resolve(), null, false, tip);
                return JoinFlow.IsWaitingFor(session.SessionId)
                    ? new SocialDeed(SocialAct.WaitPlace, SocialText.WaitingPlace.Resolve(), null, false)
                    : new SocialDeed(SocialAct.WaitPlace, SocialText.WaitPlace.Resolve(), join, true, tip);
            case FriendDoor.Shut:
                return new SocialDeed(SocialAct.Join, PeopleLocale.Join.Resolve(), null, false, tip);
            default:
                return new SocialDeed(SocialAct.Join, (many ? SocialText.JoinThem : PeopleLocale.Join).Resolve(), join, Icon: many ? "forward" : "");
        }
    }

    public static LiveSession? SessionOf(string? sessionId)
    {
        if (string.IsNullOrEmpty(sessionId))
            return null;
        foreach (var session in WorldDirectory.Sessions(new SessionFilter { IncludeOpenHere = true }))
        {
            if (string.Equals(session.SessionId, sessionId, StringComparison.OrdinalIgnoreCase))
                return session;
        }
        return null;
    }

    public static SocialEntry EntryOf(string key, FriendInfo friend) => new()
    {
        Key = key,
        AccountId = friend.UserId,
        Name = friend.Username,
        NameInk = PeopleFormat.NameColor(friend.NameColor),
        Hash = friend.AvatarHash,
        Moving = friend.AnimatedPictures,
        Mode = friend.Presence?.Mode ?? StatusModes.Offline,
    };

    // the way in when there is one else a chat, and anything unread keeps the chat
    // both = the chat is there too however they can be reached
    public static SocialEntry FriendEntry(ISocialService social, FriendInfo friend, Dictionary<string, string> refused, bool both = false)
    {
        var door = FriendJoinAccess.DoorOf(friend.UserId, friend.Presence);
        var entry = EntryOf("f." + friend.UserId, friend);
        entry.Line = WhereOf(friend, door, refused);
        entry.LineLoud = refused.ContainsKey(friend.UserId);
        int unread = social.UnreadFrom(friend.UserId);
        var way = DeedOf(friend, door, null);
        if (way == null || unread > 0 || both)
        {
            entry.Deeds.Add(new SocialDeed(SocialAct.Chat, (unread > 0 ? PeopleLocale.TabChatUnread(unread) : QuickLocale.Chat).Resolve(),
                ActionColour.Of(ActionColour.Messages), Quiet: both && unread == 0));
        }
        if (way is { } deed)
            entry.Deeds.Add(deed);
        return entry;
    }

    public static string WhereOf(FriendInfo friend, FriendDoor door, Dictionary<string, string>? refused = null)
    {
        if (FriendJoinAccess.LineOf(door) is { } asked)
            return asked;
        if (refused != null && refused.TryGetValue(friend.UserId, out var why))
            return why;
        var presence = friend.Presence;
        if (presence == null || !presence.IsOnline)
            return presence?.LastSeen is DateTime seen ? SocialText.LastSeen(PeopleFormat.Ago(seen)).Resolve() : PeopleLocale.OfflineNow.Resolve();
        if (presence.IsPrivate)
            return PeopleLocale.PrivateWorld.Resolve();
        if (!string.IsNullOrEmpty(presence.WorldName))
            return presence.WorldName!;
        return friend.StatusText.Length > 0 ? friend.StatusText : PeopleFormat.StatusLabel(presence.Mode);
    }

    public static int ByName(FriendInfo a, FriendInfo b)
        => a.Pinned != b.Pinned ? a.Pinned ? -1 : 1 : string.Compare(a.Username, b.Username, StringComparison.CurrentCultureIgnoreCase);
}
