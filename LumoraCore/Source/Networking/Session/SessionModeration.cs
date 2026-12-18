// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using System.Text;
using Lumora.Core.Localization;
using Lumora.Core.Logging;

namespace Lumora.Core.Networking.Session;

public enum ModerationAct
{
    Kick,
    // saved with this worlds bans
    Ban,
    // until the host closes the game
    TempBan,
    Silence,
    Unsilence,
    Mute,
    Unmute,
    Respawn,
    Role,
}

// The host rechecks moderation permissions; UI availability grants nothing. Never target the host or anyone above the requester, and never grant a stronger role. - xlinka
public static class SessionModeration
{
    // the door sends this as is and the joiners own machine shows it from its table, see BuildRefusals.Localize
    public const string KickedRefusal = "You were just kicked from this world. Try again in a few minutes.";

    public static readonly LocaleText KickedRefusalText = "Session.Join.Kicked".AsLocale(KickedRefusal);

    public const string BannedRefusal = "You are banned from this world";

    public static readonly LocaleText BannedRefusalText = "Session.Join.Banned".AsLocale(BannedRefusal);

    public const int AskDepth = 8;
    private const int MaxRecordChars = AskDepth * 64;

    private sealed class AskerState
    {
        public int LastSeen;
    }

    private static readonly ConditionalWeakTable<User, AskerState> Askers = new();

    public static DataModelPermissionFeature FeatureOf(ModerationAct act) => act switch
    {
        ModerationAct.Kick => DataModelPermissionFeature.Kick,
        ModerationAct.Ban or ModerationAct.TempBan => DataModelPermissionFeature.Ban,
        ModerationAct.Respawn => DataModelPermissionFeature.Respawn,
        ModerationAct.Role => DataModelPermissionFeature.AssignRoles,
        _ => DataModelPermissionFeature.Silence,
    };

    // RULES

    public static bool May(World? world, User? actor, User? target, ModerationAct act)
    {
        var permissions = world?.DataModelPermissions;
        if (world == null || world.IsDestroyed || permissions == null || actor == null || target == null
            || actor.IsDestroyed || target.IsDestroyed || ReferenceEquals(actor, target))
            return false;
        var targetRole = permissions.GetRole(target);
        if (ReferenceEquals(targetRole, permissions.HostRole) || target.IsHost)
            return false;
        var actorRole = permissions.GetRole(actor);
        if (ReferenceEquals(actorRole, permissions.HostRole))
            return true;
        return permissions.AllowsFeature(actor, FeatureOf(act)) && permissions.RoleReaches(actorRole, targetRole);
    }

    public static bool MayGiveRole(World? world, User? actor, User? target, DataModelPermissionRole? role)
    {
        var permissions = world?.DataModelPermissions;
        if (world == null || permissions == null || role == null || ReferenceEquals(role, permissions.HostRole)
            || !May(world, actor, target, ModerationAct.Role) || !Offered(world, role))
            return false;
        var actorRole = permissions.GetRole(actor);
        return ReferenceEquals(actorRole, permissions.HostRole) || Givable(permissions, actorRole, role);
    }

    // up to the givers place in the order, and never a role acting like a stronger one than the givers own however
    // the host ordered them, or a Moderator could hand out a Co-host made role parked under it -xlinka
    private static bool Givable(DataModelPermissionController permissions, DataModelPermissionRole giver, DataModelPermissionRole role)
        => permissions.RoleReaches(giver, role) && Power(permissions, role) <= Power(permissions, giver);

    private static int Power(DataModelPermissionController permissions, DataModelPermissionRole role)
    {
        var kind = role.ActsLike;
        if (ReferenceEquals(role, permissions.HostRole) || ReferenceEquals(kind, permissions.AdminRole))
            return 5;
        if (ReferenceEquals(kind, permissions.BuilderRole))
            return 4;
        if (ReferenceEquals(kind, permissions.ModeratorRole))
            return 3;
        return ReferenceEquals(kind, permissions.GuestRole) ? 2 : 1;
    }

    // the roles this person may hand out here, highest first
    public static List<DataModelPermissionRole> GivableBy(World? world, User? actor)
    {
        var result = new List<DataModelPermissionRole>();
        var permissions = world?.DataModelPermissions;
        if (world == null || permissions == null || actor == null)
            return result;
        var actorRole = permissions.GetRole(actor);
        bool host = ReferenceEquals(actorRole, permissions.HostRole);
        if (!host && !permissions.AllowsFeature(actor, DataModelPermissionFeature.AssignRoles))
            return result;
        foreach (var role in permissions.AssignableRolesFor(world.Mode))
        {
            if (host || Givable(permissions, actorRole, role))
                result.Add(role);
        }
        return result;
    }

    // roles show for anyone whose role sees them, the host always
    public static bool SeesRoles(World? world, User? viewer)
    {
        var permissions = world?.DataModelPermissions;
        if (world == null || permissions == null || viewer == null)
            return true;
        return viewer.IsHost || ReferenceEquals(permissions.GetRole(viewer), permissions.HostRole)
            || permissions.AllowsFeature(viewer, DataModelPermissionFeature.SeeRoles)
            || permissions.AllowsFeature(viewer, DataModelPermissionFeature.AssignRoles);
    }

    private static bool Offered(World world, DataModelPermissionRole role)
    {
        var roles = world.DataModelPermissions?.AssignableRolesFor(world.Mode);
        if (roles == null)
            return false;
        for (int i = 0; i < roles.Count; i++)
        {
            if (ReferenceEquals(roles[i], role))
                return true;
        }
        return false;
    }

    // THE ASKERS SIDE

    // call on the worlds own update. the host acts at once, anyone else gets it onto their record for the host
    public static bool Ask(World? world, User? target, ModerationAct act, string? roleName = null)
    {
        var me = world?.LocalUser;
        if (world == null || me == null || me.IsDestroyed || target == null || target.IsDestroyed)
            return false;
        if (world.IsAuthority)
            return Act(world, me, target, act, roleName);
        bool allowed = act == ModerationAct.Role
            ? MayGiveRole(world, me, target, world.DataModelPermissions?.FindRole(roleName))
            : May(world, me, target, act);
        if (!allowed)
            return false;

        var asks = Parse(me.ModerationAsks.Value, out int highest);
        asks.Add(new AskLine(highest + 1, act, target.ReferenceID.RawValue, act == ModerationAct.Role ? roleName ?? string.Empty : string.Empty));
        while (asks.Count > AskDepth)
            asks.RemoveAt(0);
        var text = new StringBuilder();
        foreach (var ask in asks)
        {
            text.Append(ask.Number).Append(' ').Append(Word(ask.Act)).Append(' ').Append(ask.Target);
            if (ask.Role.Length > 0)
                text.Append(' ').Append(ask.Role);
            text.Append('\n');
        }
        me.ModerationAsks.Value = text.ToString();
        return true;
    }

    // THE HOSTS SIDE

    public static void TakeAsks(World world, User asker)
    {
        if (world == null || !world.IsAuthority || asker == null || asker.IsDestroyed || ReferenceEquals(asker, world.LocalUser))
            return;
        var state = Askers.GetOrCreateValue(asker);
        foreach (var ask in Parse(asker.ModerationAsks.Value, out _))
        {
            if (ask.Number <= state.LastSeen)
                continue;
            state.LastSeen = ask.Number;
            var target = FindUser(world, ask.Target);
            if (target == null)
                continue;
            Act(world, asker, target, ask.Act, ask.Role);
        }
    }

    // host only, every rule again on this machines view
    internal static bool Act(World world, User actor, User target, ModerationAct act, string? roleName)
    {
        if (!world.IsAuthority || target.IsDestroyed)
            return false;
        var permissions = world.DataModelPermissions;
        var role = act == ModerationAct.Role ? permissions?.FindRole(roleName) : null;
        bool allowed = act == ModerationAct.Role ? MayGiveRole(world, actor, target, role) : May(world, actor, target, act);
        if (!allowed)
        {
            Logger.Warn($"Moderation: refused {act} on '{target.UserName.Value}' asked by '{actor.UserName.Value}'");
            return false;
        }

        if (!ReferenceEquals(actor, world.LocalUser))
            Logger.Log($"Moderation: '{actor.UserName.Value}' {act} '{target.UserName.Value}'{(role != null ? " to " + role.Name : string.Empty)}");

        switch (act)
        {
            case ModerationAct.Kick:
                target.Kick();
                break;
            case ModerationAct.Ban:
                target.Ban();
                break;
            case ModerationAct.TempBan:
                // TEMP not durable, one bad session doesnt warrant permanent and User.Ban() writes a permanent record
                Security.BanManager.TempBan(target.AccountId.Value, target.MachineID.Value, Security.BanManager.DevicesOf(target));
                target.Kick();
                break;
            // another users record, the social freeze would refuse it, so the host writes it as policy
            case ModerationAct.Silence:
            case ModerationAct.Unsilence:
                using (permissions?.EnterSystemBypass())
                    target.IsSilenced.Value = act == ModerationAct.Silence;
                break;
            case ModerationAct.Mute:
            case ModerationAct.Unmute:
                using (permissions?.EnterSystemBypass())
                    target.IsMuted.Value = act == ModerationAct.Mute;
                break;
            case ModerationAct.Respawn:
                world.RespawnUser(target);
                break;
            case ModerationAct.Role:
                // config is the durable half, the gates session override applies at once, both or it lapses on rejoin
                if (role == null || world.PermissionConfig is not { IsDestroyed: false } config)
                    return false;
                using (world.EnterConfigEdit())
                    config.SetRole(target, role.Name);
                permissions?.SetUserRole(target, role);
                break;
        }
        return true;
    }

    private static User? FindUser(World world, ulong id)
    {
        foreach (var user in world.GetAllUsers())
        {
            if (user != null && !user.IsDestroyed && user.ReferenceID.RawValue == id)
                return user;
        }
        return null;
    }

    // wire row is number act target [role] with target as raw user RefID - xlinka

    private readonly record struct AskLine(int Number, ModerationAct Act, ulong Target, string Role);

    private static string Word(ModerationAct act) => act.ToString().ToLowerInvariant();

    private static List<AskLine> Parse(string? text, out int highest)
    {
        highest = 0;
        var asks = new List<AskLine>();
        if (string.IsNullOrEmpty(text) || text.Length > MaxRecordChars)
            return asks;
        foreach (var raw in text.Split('\n', StringSplitOptions.RemoveEmptyEntries))
        {
            var parts = raw.Split(' ', StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length < 3 || parts.Length > 4 || !int.TryParse(parts[0], out int number) || number <= 0
                || !Enum.TryParse<ModerationAct>(parts[1], ignoreCase: true, out var act) || !Enum.IsDefined(act)
                || !ulong.TryParse(parts[2], out ulong target))
                continue;
            string role = parts.Length == 4 ? parts[3] : string.Empty;
            if (role.Length > 40)
                continue;
            asks.Add(new AskLine(number, act, target, role));
            if (number > highest)
                highest = number;
        }
        return asks;
    }
}
