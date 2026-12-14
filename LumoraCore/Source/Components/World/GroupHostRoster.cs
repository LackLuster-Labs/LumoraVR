// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using Lumora.Nexus.Cloud.Cdn;
using LumoraLogger = Lumora.Core.Logging.Logger;

namespace Lumora.Core.Components;

// trust only rosters fetched with the hosts token
// deny until the first fetch succeeds and retain the last good roster on later failures - xlinka
[ComponentCategory("Hidden")]
public sealed class GroupHostRoster : Component
{
    // service limit is 30 calls a minute per address, this makes two every five minutes -xlinka
    public const float RefreshSeconds = 300f;

    private readonly Dictionary<string, string> _members = new(StringComparer.Ordinal);
    private readonly HashSet<string> _bans = new(StringComparer.Ordinal);

    private float _countdown;
    private bool _fetching;

    public IReadOnlyDictionary<string, string> Members => _members;

    public IReadOnlyCollection<string> Bans => _bans;

    public bool HasRoster { get; private set; }

    public DateTime LastFetchUtc { get; private set; }

    public string GroupId => World?.Configuration?.HostGroupId.Value ?? string.Empty;

    public override void OnStart()
    {
        base.OnStart();
        if (World == null || !World.IsAuthority)
            return;

        // push the empty roster first, the gate might still hold one from an earlier hosted world in this process
        Push();
        _countdown = RefreshSeconds;
        Fetch();
    }

    public override void OnCommonUpdate()
    {
        base.OnCommonUpdate();
        if (World == null || !World.IsAuthority)
            return;

        _countdown -= World.Time.Delta;
        if (_countdown > 0f)
            return;
        _countdown = RefreshSeconds;
        Fetch();
    }

    public void RequestRefresh()
    {
        if (World == null || !World.IsAuthority)
            return;
        _countdown = RefreshSeconds;
        Fetch();
    }

    // the session moved to another group or off one, the old group's members must not get through the door while
    // the new roster is on its way
    public void GroupChanged()
    {
        if (World == null || !World.IsAuthority)
            return;
        _members.Clear();
        _bans.Clear();
        HasRoster = false;
        Push();
        _countdown = RefreshSeconds;
        Fetch();
    }

    private void Fetch()
    {
        if (_fetching || IsDestroyed)
            return;

        string groupId = GroupId;
        var client = Engine.Current?.CDNClient;
        if (string.IsNullOrEmpty(groupId) || client == null || !client.IsAuthenticated)
            return;

        _fetching = true;
        StartTask(async () =>
        {
            List<GroupMemberInfo>? members = null;
            List<GroupBanInfo>? bans = null;
            string? failure = null;

            try
            {
                await WorldContext.ToBackground();
                var membersTask = client.GetGroupMembers(groupId);
                var bansTask = client.GetGroupBans(groupId);
                var memberResult = await membersTask;
                var banResult = await bansTask;

                if (memberResult is { Success: true, Data: not null })
                    members = memberResult.Data;
                else
                    failure = memberResult?.Message;

                // bans are Admin-only so a 403 here isnt a fetch failure, the ban list stays empty and members stay
                if (banResult is { Success: true, Data: not null })
                    bans = banResult.Data;
            }
            catch (Exception ex)
            {
                failure = ex.Message;
            }

            await WorldContext.ToWorld();
            _fetching = false;
            if (IsDestroyed || World == null || !World.IsAuthority)
                return;
            // answered for a group the session has since left, ask again for the one it is on now
            if (!string.Equals(groupId, GroupId, StringComparison.Ordinal))
            {
                Fetch();
                return;
            }

            if (members == null)
            {
                LumoraLogger.Warn($"GroupHostRoster: could not read group '{groupId}' " +
                    $"({failure ?? "no answer"}); keeping the roster we already had.");
                return;
            }

            _members.Clear();
            for (int i = 0; i < members.Count; i++)
            {
                var member = members[i];
                if (member != null && !string.IsNullOrEmpty(member.UserId))
                    _members[member.UserId] = member.Role ?? string.Empty;
            }

            if (bans != null)
            {
                _bans.Clear();
                for (int i = 0; i < bans.Count; i++)
                {
                    var ban = bans[i];
                    if (ban != null && !string.IsNullOrEmpty(ban.UserId))
                        _bans.Add(ban.UserId);
                }
            }

            HasRoster = true;
            LastFetchUtc = DateTime.UtcNow;
            Push();
        });
    }

    private void Push()
    {
        var permissions = World?.DataModelPermissions;
        if (permissions == null || World?.IsAuthority != true)
            return;
        permissions.SetGroupRoster(_members, _bans);
    }
}
