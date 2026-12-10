// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using Lumora.Nexus.Cloud.Cdn;

namespace Lumora.Core.Components.UI;

public sealed partial class GroupsScreen
{
    private bool _friendInviteBusy;

    private static bool CanInvite(GroupInfo? group)
        => group != null && !IsLibrary(group) && GroupPermits.Allows(group, GroupPermits.ManageRequests);

    private bool InviteContextMatches(string groupId, string accountId)
        => !IsDestroyed && SignedIn && MyId == accountId && _pane == PaneView.Group
            && _groupId == groupId && CanInvite(Loaded());

    private async void OpenFriendInvites()
    {
        var client = Client;
        var group = Loaded();
        if (_friendInviteBusy || client == null || !SignedIn || !CanInvite(group))
            return;
        var host = ModalHost.For(Slot);
        if (host == null || host.IsOpen)
            return;

        string groupId = group!.Id;
        string groupName = group.Name;
        string accountId = MyId;
        var world = World;
        var loading = new ModalRequest
        {
            Title = GroupsLocale.InviteFriend,
            Message = GroupsLocale.Loading,
            Invoker = Slot,
        }.AddOption(GroupsLocale.Cancel);
        if (!host.Open(loading))
            return;

        ApiResponse<List<FriendInfo>> friends;
        ApiResponse<List<GroupInviteInfo>> invites;
        try
        {
            var friendsTask = client.GetFriends();
            var invitesTask = client.GetGroupInvites(groupId);
            await Task.WhenAll(friendsTask, invitesTask);
            friends = await friendsTask;
            invites = await invitesTask;
        }
        catch (Exception ex)
        {
            string message = ex.Message;
            OnUi(world, () =>
            {
                if (host.IsDestroyed || !ReferenceEquals(host.Current, loading))
                    return;
                host.Complete(-1);
                if (InviteContextMatches(groupId, accountId))
                    SetError(message, false);
            });
            return;
        }

        OnUi(world, () =>
        {
            if (host.IsDestroyed || !ReferenceEquals(host.Current, loading))
                return;
            host.Complete(-1);
            if (!InviteContextMatches(groupId, accountId))
                return;
            if (!friends.Success || friends.Data == null || !invites.Success || invites.Data == null)
            {
                SetError(!friends.Success || friends.Data == null ? friends.Message : invites.Message, false);
                return;
            }

            _invites = invites.Data;
            _paneDirty = true;
            var excluded = new HashSet<string>(StringComparer.Ordinal) { accountId };
            foreach (var member in _members)
                excluded.Add(member.UserId);
            foreach (var invite in _invites)
                excluded.Add(invite.UserId);
            foreach (var ban in _bans)
                excluded.Add(ban.UserId);

            var choices = new List<FriendInfo>();
            foreach (var friend in friends.Data)
            {
                if (!string.IsNullOrEmpty(friend.UserId) && excluded.Add(friend.UserId)
                    && Engine.Current?.Social?.IsBlocked(friend.UserId) != true)
                    choices.Add(friend);
            }
            choices.Sort((a, b) => StringComparer.CurrentCultureIgnoreCase.Compare(a.Username, b.Username));

            var picker = new ModalRequest
            {
                Title = GroupsLocale.InviteFriend,
                Message = choices.Count == 0 ? GroupsLocale.NoFriendsToInvite : GroupsLocale.PickFriendFor(groupName),
                SearchChoices = choices.Count > 0,
                CloseOnChoice = true,
                Invoker = Slot,
                ChoiceChanged = index =>
                {
                    if (index >= 0 && index < choices.Count && InviteContextMatches(groupId, accountId))
                        InviteFriend(groupId, groupName, accountId, choices[index]);
                },
            };
            foreach (var friend in choices)
                picker.AddChoice(string.IsNullOrWhiteSpace(friend.Username) ? GroupsFormat.ShortId(friend.UserId) : friend.Username);
            picker.AddOption(GroupsLocale.Cancel);
            host.Open(picker);
        });
    }

    private async void InviteFriend(string groupId, string groupName, string accountId, FriendInfo friend)
    {
        var client = Client;
        if (_friendInviteBusy || client == null || !InviteContextMatches(groupId, accountId))
            return;
        _friendInviteBusy = true;
        _headerDirty = true;
        var world = World;
        string? error = null;
        try
        {
            var result = await client.InviteToGroup(groupId, friend.UserId);
            if (!result.Success)
                error = string.IsNullOrWhiteSpace(result.Message) ? GroupsLocale.ActionFailed.Resolve() : result.Message;
        }
        catch (Exception ex)
        {
            error = ex.Message;
        }

        OnUi(world, () =>
        {
            _friendInviteBusy = false;
            _headerDirty = true;
            if (!InviteContextMatches(groupId, accountId))
                return;
            if (error != null)
            {
                SetError(error, false);
                return;
            }

            ClearError();
            _invites.Add(new GroupInviteInfo { UserId = friend.UserId, Username = friend.Username });
            ReloadAdmin();
            ModalHost.For(Slot)?.Open(new ModalRequest
            {
                Title = GroupsLocale.InviteSent,
                Message = GroupsLocale.InvitedFriend(friend.Username, groupName),
                Invoker = Slot,
            });
        });
    }
}
