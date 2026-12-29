// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using Lumora.Core.Components.Network;
using Lumora.Core.Components.UI.Worlds;
using Lumora.Core.Localization;
using Lumora.Nexus.Cloud.Cdn;

namespace Lumora.Core.Components.UI;

// THE CALLS
public sealed partial class GroupsScreen
{
    private const long SliceStep = 64L * 1024L * 1024L;
    private const float LiveScanSeconds = 1f;

    // highest first. only what the page offers, the service enforces rank
    private static readonly string[] RoleLadder = { "Owner", "Admin", "Moderator", "Builder", "Member" };

    private LoadState _groupLoad = LoadState.Idle;
    private GroupInfo? _group;
    private string? _groupLoadError;
    private List<GroupMemberInfo> _members = new();
    private List<GroupEventInfo> _events = new();
    private List<GroupAnnouncementInfo> _announcements = new();

    private LoadState _adminLoad = LoadState.Idle;
    private string? _adminLoadError;
    private List<GroupJoinRequestInfo> _requests = new();
    private List<GroupInviteInfo> _invites = new();
    private List<GroupBanInfo> _bans = new();

    // groups asked to join this session and not answered yet, for a service that does not say so itself -xlinka
    private readonly HashSet<string> _requested = new(StringComparer.Ordinal);
    // the group a join or request call is out for, its pill waits on the answer
    private string _joining = string.Empty;

    private string _createName = string.Empty;
    private string _createVisibility = "Public";
    private bool _createMature;
    private string? _createError;
    private GroupAllowanceInfo? _allowance;

    private string _editName = string.Empty;
    private string _editTag = string.Empty;
    private string _editBio = string.Empty;
    private string _editColor = string.Empty;
    private string _editVisibility = "Public";
    private bool _editMature;
    private World.WorldAccessLevel _editWorldAccess = SettingsCatalog.GroupJoinLevel.Default;
    private string? _editIcon;
    private string? _editBanner;
    private bool _iconPicked;
    private bool _bannerPicked;
    private bool _editLoaded;
    private string _inviteId = string.Empty;
    private string _announcement = string.Empty;
    private string _eventTitle = string.Empty;
    private string _eventWorld = string.Empty;
    private string _eventDate = string.Empty;
    private string _eventTime = string.Empty;

    private readonly Dictionary<string, long> _pendingSlice = new(StringComparer.Ordinal);

    // permission key -> the role picked on the admin page and not saved yet
    private readonly Dictionary<string, string> _editPermits = new(StringComparer.Ordinal);

    // owner's whole storage pool, only read when the local user owns the shown group
    private GroupStorageInfo? _ownerPool;
    private long? _pendingShare;
    private long _shareMin;
    private long _shareMax;

    // LIVE EVENTS
    // read off the browsers cache, no polling. discovery only runs once the Worlds tab has been opened -xlinka
    private readonly Dictionary<string, SessionListEntry> _liveEvents = new(StringComparer.Ordinal);
    private readonly Dictionary<string, SessionListEntry> _liveByName = new(StringComparer.Ordinal);
    private float _liveScanCountdown;

    // LOADS

    private async void LoadList()
    {
        var client = Client;
        if (client == null || !client.IsAuthenticated)
        {
            _listLoad = LoadState.Idle;
            _listDirty = true;
            return;
        }

        int ticket = ++_listTicket;
        _listLoad = LoadState.Loading;
        _listError = null;
        _listDirty = true;
        var world = World;
        bool browse = _view == ListView.Browse;
        string? query = _query.Length > 0 ? _query : null;
        try
        {
            // invites load with either list so pending ones sit on top whichever list is open
            var invitesTask = client.GetMyGroupInvites();
            var listTask = browse ? client.GetGroups(query, 0, 50) : client.GetMyGroups();
            var result = await listTask;
            var invites = await invitesTask;
            OnUi(world, () =>
            {
                if (ticket != _listTicket)
                    return;
                if (result.Success && result.Data != null)
                {
                    if (browse)
                        _browse = result.Data;
                    else
                        _mine = result.Data;
                    _listLoad = LoadState.Loaded;
                }
                else
                {
                    _listLoad = LoadState.Error;
                    _listError = result.Message;
                }
                if (invites.Success && invites.Data != null)
                    _myInvites = invites.Data;
                _listDirty = true;
                _headerDirty = true;
            });
        }
        catch (Exception ex)
        {
            var message = ex.Message;
            OnUi(world, () =>
            {
                if (ticket != _listTicket)
                    return;
                _listLoad = LoadState.Error;
                _listError = message;
                _listDirty = true;
            });
        }
    }

    private async void LoadGroup(string groupId)
    {
        var client = Client;
        if (client == null || !client.IsAuthenticated)
        {
            _groupLoad = LoadState.Idle;
            _paneDirty = true;
            return;
        }

        _groupLoad = LoadState.Loading;
        _groupLoadError = null;
        _paneDirty = true;
        _headerDirty = true;
        var world = World;
        try
        {
            var group = await client.GetGroup(groupId);
            bool member = group.Success && group.Data != null && !string.IsNullOrEmpty(group.Data.MyRole);
            bool owner = member && group.Data!.MyRole == "Owner";

            // members, events and announcements are member-only routes, so a non-member gets the header and join
            // pill, not three refusals -xlinka
            ApiResponse<List<GroupMemberInfo>>? members = null;
            ApiResponse<List<GroupEventInfo>>? events = null;
            ApiResponse<List<GroupAnnouncementInfo>>? news = null;
            ApiResponse<GroupStorageInfo>? pool = null;
            if (member)
            {
                var membersTask = client.GetGroupMembers(groupId);
                var eventsTask = client.GetGroupEvents(groupId);
                var newsTask = client.GetGroupAnnouncements(groupId);
                var poolTask = owner ? client.GetGroupStorage() : null;
                members = await membersTask;
                events = await eventsTask;
                news = await newsTask;
                if (poolTask != null)
                    pool = await poolTask;
            }

            OnUi(world, () =>
            {
                if (!string.Equals(_groupId, groupId, StringComparison.Ordinal))
                    return;
                if (!group.Success || group.Data == null)
                {
                    _groupLoad = LoadState.Error;
                    _groupLoadError = group.Message;
                    _paneDirty = true;
                    _headerDirty = true;
                    return;
                }
                _group = group.Data;
                _members = members is { Success: true, Data: not null } ? members.Data : new();
                _events = events is { Success: true, Data: not null } ? events.Data : new();
                _announcements = news is { Success: true, Data: not null } ? news.Data : new();
                _ownerPool = pool is { Success: true, Data: not null } ? pool.Data : null;
                _groupLoad = LoadState.Loaded;
                if (!_editLoaded)
                    SeedEditBuffers();
                _paneDirty = true;
                _headerDirty = true;
                _listDirty = true;
            });
        }
        catch (Exception ex)
        {
            var message = ex.Message;
            OnUi(world, () =>
            {
                if (!string.Equals(_groupId, groupId, StringComparison.Ordinal))
                    return;
                _groupLoad = LoadState.Error;
                _groupLoadError = message;
                _paneDirty = true;
            });
        }
    }

    private async void LoadAdmin(string groupId)
    {
        var client = Client;
        if (client == null || !client.IsAuthenticated)
        {
            _adminLoad = LoadState.Idle;
            return;
        }

        _adminLoad = LoadState.Loading;
        _adminLoadError = null;
        if (_tab == GroupTab.Admin)
            _paneDirty = true;
        var world = World;
        // only what the role reaches, a list the service would refuse reads as empty anyway
        var known = Loaded();
        bool asks = known == null || GroupPermits.Allows(known, GroupPermits.ManageRequests);
        bool bans = known == null || GroupPermits.Allows(known, GroupPermits.BanMembers);
        try
        {
            var requestsTask = asks ? client.GetGroupRequests(groupId) : null;
            var invitesTask = asks ? client.GetGroupInvites(groupId) : null;
            var bansTask = bans ? client.GetGroupBans(groupId) : null;
            var requests = requestsTask == null ? null : await requestsTask;
            var invites = invitesTask == null ? null : await invitesTask;
            var banList = bansTask == null ? null : await bansTask;

            OnUi(world, () =>
            {
                if (!string.Equals(_groupId, groupId, StringComparison.Ordinal))
                    return;
                _requests = requests is { Success: true, Data: not null } ? requests.Data : new();
                _invites = invites is { Success: true, Data: not null } ? invites.Data : new();
                _bans = banList is { Success: true, Data: not null } ? banList.Data : new();
                _adminLoad = LoadState.Loaded;
                if (_tab == GroupTab.Admin)
                    _paneDirty = true;
            });
        }
        catch (Exception ex)
        {
            var message = ex.Message;
            OnUi(world, () =>
            {
                _adminLoad = LoadState.Error;
                _adminLoadError = message;
                if (_tab == GroupTab.Admin)
                    _paneDirty = true;
            });
        }
    }

    private void ReloadAdmin()
    {
        if (_groupId.Length == 0)
            return;
        LoadGroup(_groupId);
        LoadAdmin(_groupId);
    }

    // ACTIONS

    // fromList = show a refusal over the list, the pane might be showing another group
    internal void Dispatch(GroupAction action, string groupId, string subject, bool fromList = false)
    {
        if (IsDestroyed)
            return;

        string target = groupId.Length > 0 ? groupId : _groupId;
        switch (action)
        {
            case GroupAction.Open:
                OpenGroup(target);
                break;
            case GroupAction.Join:
            case GroupAction.AcceptInvite:
                JoinGroup(target, fromList);
                break;
            case GroupAction.DeclineInvite:
                {
                    string me = MyId;
                    RunAction(c => c.WithdrawGroupInvite(target, me), LoadList, fromList);
                    break;
                }
            case GroupAction.Leave:
                Ask(GroupsLocale.LeaveTitle(GroupName(target)), GroupsLocale.LeaveMessage, GroupsLocale.Leave,
                    () => RunAction(c => c.LeaveGroup(target), () =>
                    {
                        LoadGroup(target);
                        LoadList();
                    }));
                break;
            case GroupAction.Represent:
                RunAction(c => c.RepresentGroup(target), () =>
                {
                    LoadGroup(target);
                    _listDirty = true;
                });
                break;
            case GroupAction.Unrepresent:
                RunAction(c => c.ClearRepresentedGroup(), () =>
                {
                    LoadGroup(target);
                    _listDirty = true;
                });
                break;
            case GroupAction.Approve:
                RunAction(c => c.ApproveGroupRequest(target, subject), ReloadAdmin);
                break;
            case GroupAction.Deny:
                RunAction(c => c.DenyGroupRequest(target, subject), ReloadAdmin);
                break;
            case GroupAction.Kick:
                Ask(GroupsLocale.KickTitle(MemberName(subject)), GroupsLocale.KickMessage, GroupsLocale.Kick,
                    () => RunAction(c => c.KickGroupMember(target, subject), ReloadAdmin));
                break;
            case GroupAction.Ban:
                Ask(GroupsLocale.BanTitle(MemberName(subject)), GroupsLocale.BanMessage, GroupsLocale.Ban,
                    () => RunAction(c => c.BanGroupMember(target, subject), ReloadAdmin));
                break;
            case GroupAction.Unban:
                RunAction(c => c.UnbanGroupMember(target, subject), ReloadAdmin);
                break;
            case GroupAction.MakeOwner:
                Ask(GroupsLocale.OwnerTitle(MemberName(subject)), GroupsLocale.OwnerMessage, GroupsLocale.MakeOwner,
                    () => RunAction(c => c.TransferGroup(target, subject), ReloadAdmin));
                break;
            case GroupAction.Withdraw:
                RunAction(c => c.WithdrawGroupInvite(target, subject), ReloadAdmin);
                break;
            case GroupAction.Invite:
                InviteTyped(target);
                break;
            case GroupAction.InviteFriend:
                OpenFriendInvites();
                break;
            case GroupAction.Save:
                SaveEdits(target);
                break;
            case GroupAction.PostAnnouncement:
                PostAnnouncement(target);
                break;
            case GroupAction.DeleteAnnouncement:
                RunAction(c => c.DeleteGroupAnnouncement(target, subject), () => LoadGroup(target));
                break;
            case GroupAction.CreateEvent:
                CreateEvent(target);
                break;
            case GroupAction.DeleteEvent:
                RunAction(c => c.DeleteGroupEvent(target, subject), () => LoadGroup(target));
                break;
            case GroupAction.HostEventWorld:
                HostEventWorld(subject);
                break;
            case GroupAction.JoinEventWorld:
                JoinEventWorld(subject);
                break;
            case GroupAction.DeleteGroup:
                Ask(GroupsLocale.DeleteTitle(GroupName(target)), GroupsLocale.DeleteMessage, GroupsLocale.DeleteGroup,
                    () => RunAction(c => c.DeleteGroup(target), () =>
                    {
                        ResetPane();
                        LoadList();
                    }));
                break;
            case GroupAction.Create:
                ConfirmCreate();
                break;
            case GroupAction.CancelCreate:
                CancelCreate();
                break;
            case GroupAction.EvenShare:
                RunAction(c => c.SetGroupPool(target, null), () =>
                {
                    _pendingShare = null;
                    LoadGroup(target);
                });
                break;
        }
    }

    private void Ask(LocaleText title, LocaleText message, LocaleText confirm, Action confirmed)
        => ModalHost.Confirm(Slot, title, message, confirm, () =>
        {
            if (!IsDestroyed)
                confirmed();
        });

    // THE TWO WORLD CONTROLS ON AN EVENT ROW
    private void HostEventWorld(string eventId)
    {
        var group = Loaded();
        if (group == null || string.IsNullOrEmpty(group.Id) || !CanPost(group))
            return;

        GroupEventInfo? found = null;
        for (int i = 0; i < _events.Count; i++)
        {
            if (string.Equals(_events[i].Id, eventId, StringComparison.Ordinal))
            {
                found = _events[i];
                break;
            }
        }
        if (found == null)
            return;

        var dash = _dashboard;
        if (dash == null)
            return;

        foreach (var screen in dash.Screens)
        {
            if (screen is not WorldsScreen worlds)
                continue;
            dash.SwitchTo(worlds);
            worlds.OpenCreateForGroup(
                new GroupHosting(group.Id, group.Tag, HostForGroups.MembersOnlyByDefault(group.DefaultJoinLevel)),
                group.Name, found.Title, WorldMode.Event);
            return;
        }
    }

    private void JoinEventWorld(string eventId)
    {
        if (!_liveEvents.TryGetValue(eventId, out var entry) || entry == null)
            return;

        var dash = _dashboard;
        if (dash == null)
            return;

        foreach (var screen in dash.Screens)
        {
            if (screen is WorldsScreen worlds)
            {
                worlds.JoinListedSession(entry);
                return;
            }
        }
    }

    internal void SetMemberRole(string userId, string role)
    {
        if (_groupId.Length == 0 || userId.Length == 0)
            return;
        string groupId = _groupId;
        RunAction(c => c.SetGroupRole(groupId, userId, role), ReloadAdmin);
    }

    // join, request and accept invite are one call and the response gives the outcome
    // so reload list and group, dont guess from visibility -xlinka
    private async void JoinGroup(string groupId, bool fromList)
    {
        var client = Client;
        if (client == null || !client.IsAuthenticated || groupId.Length == 0 || _joining.Length > 0)
            return;

        _joining = groupId;
        _headerDirty = true;
        var world = World;
        try
        {
            var result = await client.JoinGroup(groupId);
            OnUi(world, () =>
            {
                _joining = string.Empty;
                _headerDirty = true;
                if (result.Failed)
                {
                    SetError(result.Message, fromList);
                    return;
                }
                // a request already waiting answers the same as a new one
                if (result.Data is { Requested: true, Joined: false })
                    _requested.Add(groupId);
                else
                    _requested.Remove(groupId);
                ClearError();
                LoadList();
                if (string.Equals(_groupId, groupId, StringComparison.Ordinal) && _pane == PaneView.Group)
                {
                    _paneDirty = true;
                    LoadGroup(groupId);
                }
            });
        }
        catch (Exception ex)
        {
            var message = ex.Message;
            OnUi(world, () =>
            {
                _joining = string.Empty;
                _headerDirty = true;
                SetError(message, fromList);
            });
        }
    }

    // the service says on the group page, an older one never does so this sessions own answer stands in
    private bool RequestPending(GroupInfo group)
        => !IsMember(group) && (group.MyRequestPending ?? _requested.Contains(group.Id));

    private void InviteTyped(string groupId)
    {
        string userId = _inviteId.Trim();
        if (userId.Length == 0)
            return;
        RunAction(c => c.InviteToGroup(groupId, userId), () =>
        {
            _inviteId = string.Empty;
            ReloadAdmin();
        });
    }

    // patch changed fields only, re-posting the whole group would stomp on another admins edit
    private void SaveEdits(string groupId)
    {
        var group = Loaded();
        if (group == null)
            return;

        var patch = new GroupPatch
        {
            Name = _editName.Trim() != group.Name ? _editName.Trim() : null,
            Tag = _editTag.Trim().ToUpperInvariant() != group.Tag ? _editTag.Trim().ToUpperInvariant() : null,
            Description = _editBio != group.Description ? _editBio : null,
            Color = _editColor.Trim() != group.Color ? _editColor.Trim() : null,
            Visibility = _editVisibility != group.Visibility ? _editVisibility : null,
            Mature = _editMature != group.Mature ? _editMature : null,
            DefaultJoinLevel = _editWorldAccess != HostForGroups.GroupDefault(group.DefaultJoinLevel)
                ? _editWorldAccess.ToString()
                : null,
            // empty hash removes the picture
            IconHash = (_editIcon ?? string.Empty) != (group.IconHash ?? string.Empty) ? _editIcon ?? string.Empty : null,
            BannerHash = (_editBanner ?? string.Empty) != (group.BannerHash ?? string.Empty) ? _editBanner ?? string.Empty : null,
        };

        // permissions go by their own route, only the keys moved from what the group has now so another admin's change
        // to a different key stays
        var permits = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var (key, role) in _editPermits)
        {
            if (role != GroupPermits.RoleFor(group, key))
                permits[key] = role;
        }

        if (patch.IsEmpty && permits.Count == 0)
        {
            _paneError = GroupsLocale.NothingToSave.Resolve();
            _paneDirty = true;
            return;
        }

        RunAction(async c =>
        {
            if (!patch.IsEmpty)
            {
                var result = await c.UpdateGroup(groupId, patch);
                if (!result.Success)
                    return ApiResponse.Fail(result.Status, result.Message);
            }
            if (permits.Count > 0)
                return await c.SetGroupPermissions(groupId, permits);
            return ApiResponse.Ok();
        }, () =>
        {
            _editLoaded = false;
            ReloadAdmin();
            LoadList();
        });
    }

    private void PostAnnouncement(string groupId)
    {
        string text = _announcement.Trim();
        if (text.Length == 0)
        {
            _paneError = GroupsLocale.AnnouncementEmpty.Resolve();
            _paneDirty = true;
            return;
        }
        RunAction(async c =>
        {
            var result = await c.PostGroupAnnouncement(groupId, text);
            return result.Success ? ApiResponse.Ok() : ApiResponse.Fail(result.Status, result.Message);
        }, () =>
        {
            _announcement = string.Empty;
            LoadGroup(groupId);
        });
    }

    private void CreateEvent(string groupId)
    {
        string title = _eventTitle.Trim();
        if (title.Length == 0)
        {
            _paneError = GroupsLocale.EventNoTitle.Resolve();
            _paneDirty = true;
            return;
        }
        if (!TryReadStart(out var starts))
        {
            _paneError = GroupsLocale.EventBadDate.Resolve();
            _paneDirty = true;
            return;
        }

        string world = _eventWorld.Trim();
        RunAction(async c =>
        {
            var result = await c.CreateGroupEvent(groupId, title, string.Empty, world, starts);
            return result.Success ? ApiResponse.Ok() : ApiResponse.Fail(result.Status, result.Message);
        }, () =>
        {
            _eventTitle = string.Empty;
            _eventWorld = string.Empty;
            _eventDate = string.Empty;
            _eventTime = string.Empty;
            LoadGroup(groupId);
        });
    }

    // typed as local wall time, sent as UTC since the service stores an instant
    private bool TryReadStart(out DateTime starts)
    {
        starts = default;
        string text = (_eventDate.Trim() + " " + _eventTime.Trim()).Trim();
        if (text.Length == 0)
            return false;
        if (!DateTime.TryParse(text, System.Globalization.CultureInfo.InvariantCulture,
                System.Globalization.DateTimeStyles.AssumeLocal, out var local))
        {
            return false;
        }
        starts = local.ToUniversalTime();
        return true;
    }

    // off the update thread until the response returns, then marshals the reload onto it -xlinka
    private async void RunAction(Func<LumoraClient, Task<ApiResponse>> action, Action onSuccess, bool fromList = false)
    {
        var client = Client;
        if (client == null || !client.IsAuthenticated)
            return;

        var world = World;
        try
        {
            var result = await action(client);
            OnUi(world, () =>
            {
                if (result.Success)
                {
                    ClearError();
                    onSuccess();
                    return;
                }
                SetError(result.Message, fromList);
            });
        }
        catch (Exception ex)
        {
            var message = ex.Message;
            OnUi(world, () => SetError(message, fromList));
        }
    }

    private void SetError(string? message, bool fromList)
    {
        string text = string.IsNullOrWhiteSpace(message) ? GroupsLocale.ActionFailed.Resolve() : message!;
        if (fromList || _pane == PaneView.Empty)
        {
            _listProblem = text;
            _listDirty = true;
        }
        else if (_pane == PaneView.Create)
        {
            _createError = text;
            _paneDirty = true;
        }
        else
        {
            _paneError = text;
            _paneDirty = true;
        }
    }

    private void ClearError()
    {
        if (_paneError != null || _createError != null)
            _paneDirty = true;
        if (_listProblem != null)
            _listDirty = true;
        _paneError = null;
        _createError = null;
        _listProblem = null;
    }

    // STORAGE SLICES

    private long PendingSliceFor(string userId)
    {
        if (_pendingSlice.TryGetValue(userId, out long pending))
            return pending;
        for (int i = 0; i < _members.Count; i++)
        {
            if (_members[i].UserId == userId)
                return _members[i].AllocatedBytes;
        }
        return 0L;
    }

    // drag only moves the number, the call waits for release so a full drag is one request
    internal void PreviewStorage(string userId, float bytes)
    {
        if (userId.Length == 0)
            return;
        _pendingSlice[userId] = SnapSlice(bytes);
        _body?.RefreshValues();
    }

    internal void CommitStorage(string userId, float bytes)
    {
        if (userId.Length == 0 || _groupId.Length == 0)
            return;
        long snapped = SnapSlice(bytes);
        _pendingSlice[userId] = snapped;

        for (int i = 0; i < _members.Count; i++)
        {
            if (_members[i].UserId == userId && _members[i].AllocatedBytes == snapped)
                return;   // the handle came back to where it started
        }

        string groupId = _groupId;
        RunAction(c => c.SetGroupMemberStorage(groupId, userId, snapped), () =>
        {
            _pendingSlice.Remove(userId);
            ReloadAdmin();
        });
    }

    private static long SnapSlice(float bytes)
    {
        if (bytes <= 0f)
            return 0L;
        double steps = System.Math.Round(bytes / SliceStep);
        return (long)steps * SliceStep;
    }

    // THE OWNER'S SHARE
    // same as a slice, drag moves the number, release sends one request, 64 MB steps

    private static GroupPoolShare? FindShare(GroupStorageInfo? pool, string groupId)
    {
        if (pool == null)
            return null;
        for (int i = 0; i < pool.Groups.Count; i++)
        {
            if (string.Equals(pool.Groups[i].GroupId, groupId, StringComparison.Ordinal))
                return pool.Groups[i];
        }
        return null;
    }

    private long PendingShare()
    {
        if (_pendingShare.HasValue)
            return _pendingShare.Value;
        var row = FindShare(_ownerPool, _groupId);
        return row == null ? 0L : row.PinnedBytes ?? row.ShareBytes;
    }

    private long ClampShare(long bytes) => System.Math.Clamp(bytes, _shareMin, System.Math.Max(_shareMin, _shareMax));

    internal void PreviewShare(float bytes)
    {
        if (_groupId.Length == 0)
            return;
        _pendingShare = ClampShare(SnapSlice(bytes));
        _body?.RefreshValues();
    }

    internal void CommitShare(float bytes)
    {
        var row = FindShare(_ownerPool, _groupId);
        if (row == null || _groupId.Length == 0)
            return;
        long snapped = ClampShare(SnapSlice(bytes));
        _pendingShare = snapped;
        if (snapped == ClampShare(SnapSlice(row.PinnedBytes ?? row.ShareBytes)))
            return;   // the handle came back to where it started

        string groupId = _groupId;
        RunAction(c => c.SetGroupPool(groupId, snapped), () =>
        {
            _pendingShare = null;
            LoadGroup(groupId);
        });
    }

    // NEW GROUP

    private void OpenCreate()
    {
        _pane = PaneView.Create;
        _createName = string.Empty;
        _createMature = false;
        _createError = null;
        _allowance = null;
        _narrowPane = true;
        _body?.ResetToTop();
        _listDirty = true;
        _paneDirty = true;
        _headerDirty = true;
        ApplyPaneVisibility();
        LoadAllowance();
    }

    // asked on every open, a tier change or a deleted group moves it. no answer (older service, offline) lets the press
    // go out as before -xlinka
    private async void LoadAllowance()
    {
        var client = Client;
        if (client == null || !client.IsAuthenticated)
            return;

        var world = World;
        try
        {
            var result = await client.GetGroupAllowance();
            OnUi(world, () =>
            {
                if (!result.Success || result.Data == null)
                    return;
                _allowance = result.Data;
                string? block = CreateBlock();
                if (_pane != PaneView.Create || block == null)
                    return;
                _createError = block;
                _paneDirty = true;
            });
        }
        catch (Exception)
        {
            // same as no answer
        }
    }

    private string? CreateBlock()
    {
        var allowance = _allowance;
        if (allowance == null)
            return null;

        string? tier = string.IsNullOrWhiteSpace(allowance.UnlockTier) ? null : allowance.UnlockTier;
        if (!allowance.Allowed)
            return (tier == null ? GroupsLocale.CreateNotAllowed : GroupsLocale.CreateNeedsTier(tier)).Resolve();
        if (allowance.Owned < allowance.MaxGroups)
            return null;

        string reached = GroupsLocale.CreateAtLimit(allowance.MaxGroups).Resolve();
        return tier == null ? reached : reached + " " + GroupsLocale.CreateMoreWithTier(tier).Resolve();
    }

    private void CancelCreate()
    {
        if (_pane != PaneView.Create)
            return;
        _createName = string.Empty;
        _createError = null;
        _pane = _groupId.Length > 0 ? PaneView.Group : PaneView.Empty;
        if (!_wide)
            _narrowPane = false;
        _actionsSignature = string.Empty;
        _listDirty = true;
        _paneDirty = true;
        _headerDirty = true;
        ApplyPaneVisibility();
    }

    private async void ConfirmCreate()
    {
        string? block = CreateBlock();
        if (block != null)
        {
            _createError = block;
            _paneDirty = true;
            return;
        }

        string name = _createName.Trim();
        if (name.Length == 0)
        {
            _createError = GroupsLocale.NameEmpty.Resolve();
            _paneDirty = true;
            return;
        }

        var client = Client;
        if (client == null || !client.IsAuthenticated)
            return;

        var world = World;
        string visibility = _createVisibility;
        try
        {
            var result = await client.CreateGroup(name, string.Empty, visibility, _createMature);
            OnUi(world, () =>
            {
                if (result.Success && result.Data != null)
                {
                    _createName = string.Empty;
                    _createError = null;
                    OpenGroup(result.Data.Id);
                    LoadList();
                    return;
                }
                _createError = string.IsNullOrWhiteSpace(result.Message)
                    ? GroupsLocale.ActionFailed.Resolve()
                    : result.Message;
                _paneDirty = true;
            });
        }
        catch (Exception ex)
        {
            var message = ex.Message;
            OnUi(world, () =>
            {
                _createError = message;
                _paneDirty = true;
            });
        }
    }

    private void SeedEditBuffers()
    {
        var group = Loaded();
        if (group == null)
            return;
        _editName = group.Name;
        _editTag = group.Tag;
        _editBio = group.Description;
        _editColor = group.Color;
        _editVisibility = group.Visibility;
        _editMature = group.Mature;
        _editWorldAccess = HostForGroups.GroupDefault(group.DefaultJoinLevel);
        _editIcon = group.IconHash;
        _editBanner = group.BannerHash;
        _iconPicked = false;
        _bannerPicked = false;
        _editPermits.Clear();
        _editLoaded = true;
    }

    // THE PICTURE PICKER

    private InventoryPicker? _picker;
    private GroupPick _pick;

    private InventoryPicker Picker => _picker ??= new InventoryPicker(() => _inventory, () => World,
        () => _pane == PaneView.Pick, () =>
        {
            _paneDirty = true;
            _headerDirty = true;
        });

    internal void OpenPicker(GroupPick purpose)
    {
        if (_pane != PaneView.Group || Loaded() == null)
            return;
        _pick = purpose;
        _pane = PaneView.Pick;
        _paneError = null;
        _headerDirty = true;
        _body?.ResetToTop();
        Picker.Open(items: false);
    }

    private void ClosePicker()
    {
        if (_pane != PaneView.Pick)
            return;
        _pane = PaneView.Group;
        _body?.ResetToTop();
        _paneDirty = true;
        _headerDirty = true;
    }

    internal void ClearPicture(bool banner)
    {
        if (banner)
        {
            _editBanner = string.Empty;
            _bannerPicked = false;
        }
        else
        {
            _editIcon = string.Empty;
            _iconPicked = false;
        }
        _paneDirty = true;
    }

    private void BuildPickItems()
    {
        _bodyItems.AddRoot(new GroupNoteItem("pick.hint", PeopleLocale.PickPictureHint));
        if (Picker.Load == InventoryPicker.LoadState.Loading)
        {
            _bodyItems.AddRoot(new GroupNoteItem("pick.loading", GroupsLocale.Loading));
            return;
        }
        if (!string.IsNullOrEmpty(Picker.Problem))
            _bodyItems.AddRoot(new GroupNoteItem("pick.problem", Picker.Problem!) { Tint = DashTheme.Warning });

        var tiles = Picker.Tiles(out int choosable);
        if (choosable == 0 && Picker.Load == InventoryPicker.LoadState.Loaded)
            _bodyItems.AddRoot(new GroupNoteItem("pick.empty", PeopleLocale.PickEmpty));
        Picker.AddRows(_bodyItems, tiles, BodyWidth());
    }

    private void PickTile(PeopleTile tile)
    {
        if (!tile.Enabled)
            return;
        if (Picker.Step(tile))
        {
            _body?.ResetToTop();
            _headerDirty = true;
            return;
        }
        var purpose = _pick;
        Picker.PictureOf(tile, hash =>
        {
            if (_pane != PaneView.Pick || _pick != purpose)
                return;
            if (purpose == GroupPick.Banner)
            {
                _editBanner = hash;
                _bannerPicked = true;
            }
            else
            {
                _editIcon = hash;
                _iconPicked = true;
            }
            ClosePicker();
        });
    }

    // LIVE EVENTS

    // sessions re-report about once a second so polling faster buys nothing. rebuilds only on change
    private void ScanLiveEvents()
    {
        if (IsDestroyed || _pane != PaneView.Group || _groupId.Length == 0 || _events.Count == 0)
        {
            if (_liveEvents.Count > 0)
            {
                _liveEvents.Clear();
                _paneDirty = true;
            }
            return;
        }

        _liveByName.Clear();
        var sessions = FindBrowser()?.GetSessions();
        if (sessions != null)
        {
            for (int i = 0; i < sessions.Count; i++)
            {
                var entry = sessions[i];
                if (entry == null || entry.JoinUrl == null)
                    continue;
                if (!GroupSessionTags.TryRead(entry.Tags, out var id, out _)
                    || !string.Equals(id, _groupId, StringComparison.Ordinal))
                    continue;
                string key = WorldGroup.NormalizeName(entry.Name);
                if (!_liveByName.ContainsKey(key))
                    _liveByName[key] = entry;
            }
        }

        bool changed = false;
        for (int i = 0; i < _events.Count; i++)
        {
            var entry = _events[i];
            if (entry == null || string.IsNullOrEmpty(entry.Id))
                continue;
            _liveByName.TryGetValue(WorldGroup.NormalizeName(entry.Title), out var session);
            bool wasLive = _liveEvents.ContainsKey(entry.Id);
            if (session != null)
            {
                _liveEvents[entry.Id] = session;
                changed |= !wasLive;
            }
            else if (wasLive)
            {
                _liveEvents.Remove(entry.Id);
                changed = true;
            }
        }

        if (changed && _tab == GroupTab.Posts)
            _paneDirty = true;
    }

    // one browser per client on the userspace root. read only, the Worlds screen creates it and starts discovery,
    // this page never starts scanning
    private static SessionBrowser? FindBrowser()
    {
        var root = Engine.Current?.WorldManager?.UserspaceWorld?.RootSlot;
        if (root == null || root.IsDestroyed)
            return null;
        return root.GetComponent<SessionBrowser>();
    }

    // HELPERS

    private static string DisplayName(string username, string userId)
        => string.IsNullOrEmpty(username) ? GroupsFormat.ShortId(userId) : username;

    // name from the already loaded member list, hosts, authors, questions
    private string MemberName(string userId)
    {
        for (int i = 0; i < _members.Count; i++)
        {
            if (string.Equals(_members[i].UserId, userId, StringComparison.Ordinal))
                return DisplayName(_members[i].Username, userId);
        }
        return GroupsFormat.ShortId(userId);
    }

    private string GroupName(string groupId)
    {
        if (string.Equals(groupId, _groupId, StringComparison.Ordinal) && Shown() is { Name.Length: > 0 } shown)
            return shown.Name;
        return GroupsLocale.Title.Resolve();
    }

    private static bool CanPost(GroupInfo group) => GroupPermits.Allows(group, GroupPermits.PostNews);

    private static int RankOf(string? role)
    {
        if (string.IsNullOrEmpty(role))
            return int.MaxValue;
        for (int i = 0; i < RoleLadder.Length; i++)
        {
            if (string.Equals(RoleLadder[i], role, StringComparison.Ordinal))
                return i;
        }
        return int.MaxValue;
    }

    private static string[] AssignableRoles(string? myRole)
    {
        int rank = RankOf(myRole);
        var list = new List<string>(RoleLadder.Length);
        for (int i = 0; i < RoleLadder.Length; i++)
        {
            if (i > rank)
                list.Add(RoleLadder[i]);
        }
        return list.ToArray();
    }
}
