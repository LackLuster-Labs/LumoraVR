// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using Lumora.Core.Social;

namespace Lumora.Core.Components.UI;

internal static class SocialAlerts
{
    private static readonly Dictionary<string, DateTime> AskedAt = new(StringComparer.Ordinal);

    public static List<(SocialEntry Entry, DateTime At)> Read(ISocialService social)
    {
        var alerts = new List<(SocialEntry, DateTime)>();
        foreach (var ask in JoinAskDesk.Current.Entries)
        {
            // an ask says how long it runs and not when it was made, so count from when its first seen
            if (!AskedAt.TryGetValue(ask.Key, out var at))
                AskedAt[ask.Key] = at = DateTime.UtcNow;
            alerts.Add((AskEntry(ask), at));
        }
        if (AskedAt.Count > 64 && JoinAskDesk.Current.Entries.Count == 0)
            AskedAt.Clear();
        foreach (var request in social.Requests)
        {
            if (!request.Incoming)
                continue;
            var entry = new SocialEntry
            {
                Key = "a.req." + request.Id,
                AccountId = request.FromUserId,
                Name = request.FromUsername,
                NameInk = PeopleFormat.NameColor(request.NameColor),
                Hash = request.AvatarHash,
                Moving = request.AnimatedPictures,
                Ref = request.Id,
                Line = SocialText.WantsFriends.Resolve(),
            };
            entry.Offer(SocialAct.Accept, PeopleLocale.Accept.Resolve(), ActionColour.Of(ActionColour.Friends))
                .Offer(SocialAct.Decline, PeopleLocale.Decline.Resolve(), null);
            alerts.Add((entry, request.CreatedAt));
        }

        var inbox = SocialInbox.Current;
        var invitesFrom = new Dictionary<string, int>(StringComparer.Ordinal);
        foreach (var invite in inbox.Invites)
        {
            invitesFrom[invite.SenderId] = invitesFrom.GetValueOrDefault(invite.SenderId) + 1;
            if (inbox.Passed(invite) || !SocialInbox.StillGood(invite) || social.UnreadFrom(invite.SenderId) == 0 || social.FindFriend(invite.SenderId) is not { } friend)
                continue;
            var entry = SocialPlaces.EntryOf("a.inv." + invite.Id, friend);
            entry.Message = invite;
            entry.Line = SocialText.InvitesYou(invite.Invite!.WorldName).Resolve();
            entry.Offer(SocialAct.JoinInvite, PeopleLocale.Join.Resolve(), ActionColour.Of(ActionColour.Join))
                .Offer(SocialAct.NotNow, JoinAskLocale.NotNow.Resolve(), null);
            alerts.Add((entry, invite.CreatedAt));
        }
        foreach (var chat in inbox.Chats)
        {
            int unread = social.UnreadFrom(chat.UserId) - invitesFrom.GetValueOrDefault(chat.UserId);
            if (unread <= 0 || chat.Last == null || social.FindFriend(chat.UserId) is not { } friend)
                continue;
            var entry = SocialPlaces.EntryOf("a.msg." + chat.UserId, friend);
            string last = SocialInbox.Preview(chat.Last, social.SelfId);
            entry.Line = unread > 1 ? SocialText.NewMessages(unread, last).Resolve() : last;
            entry.Offer(SocialAct.Chat, SocialText.Answer.Resolve(), ActionColour.Of(ActionColour.Messages))
                .Offer(SocialAct.Seen, SocialText.Seen.Resolve(), null);
            alerts.Add((entry, chat.Last.CreatedAt));
        }
        alerts.Sort(static (a, b) => b.Item2.ToUniversalTime().CompareTo(a.Item2.ToUniversalTime()));
        return alerts;
    }

    public static SocialEntry AskEntry(JoinAskEntry ask)
    {
        string world = string.IsNullOrEmpty(ask.World.WorldName?.Value) ? ask.World.Name : ask.World.WorldName!.Value;
        var entry = new SocialEntry
        {
            Key = "a.ask." + ask.Key,
            AccountId = ask.AccountId,
            Name = ask.Name,
            NameInk = PeopleFormat.NameColor(ask.NameColor),
            Hash = ask.AvatarHash,
            Moving = ask.AnimatedPictures,
            Ref = ask.Key,
            Mode = Engine.Current?.Social?.FindFriend(ask.AccountId)?.Presence?.Mode,
            Line = (ask.Working ? ask.PassesOn ? JoinAskLocale.RowWithHost : JoinAskLocale.RowInviting
                : !string.IsNullOrEmpty(ask.FriendName) ? JoinAskLocale.RowGuest(ask.FriendName, world) : JoinAskLocale.RowFriend(world)).Resolve(),
        };
        if (!ask.Working)
        {
            entry.Offer(SocialAct.LetIn, (ask.PassesOn ? JoinAskLocale.AskHost : JoinAskLocale.LetIn).Resolve(), ActionColour.Of(ActionColour.Join))
                .Offer(SocialAct.NotNow, JoinAskLocale.NotNow.Resolve(), null);
        }
        return entry;
    }
}
