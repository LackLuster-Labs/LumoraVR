// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.IO;
using Lumora.Core.Networking.Sync;
using Lumora.Core.Persistence;

namespace Lumora.Core;

// Replicate host policy for UI, but permit edits only through WorldConfigEdit; inspectors and guest deltas stay blocked. Keep it separate from ordinary WorldSettings. - xlinka
[ComponentCategory(ComponentLibrary.HiddenCategory)]
[SingleInstancePerSlot]
public sealed class WorldPermissionConfig : Component
{
    [Group("Roles")]
    public readonly SyncList<PermissionRoleAssignment> Assignments;

    // role for a joiner with no assignment. empty = per-access-class default baked by the world mode, never wider
    // superseded by the four per-class fields below, not in the UI. kept, saved worlds carry it, gate honours it
    // session screen clears it on the first per-class row edit -xlinka
    public readonly Sync<string> DefaultJoinerRole;

    // arrival role per access class. empty = world modes seed, pushed by ApplyConfig via SetDefaultRole on clear
    // Group is configurable before anything classifies a user into it, see PermissionEngine.GetAccessClass
    public readonly Sync<string> AnonymousRole;
    public readonly Sync<string> VisitorRole;
    public readonly Sync<string> ContactRole;
    public readonly Sync<string> GroupRole;

    [Group("Capabilities")]
    public readonly SyncList<PermissionRoleCapEntry> RoleCaps;

    // the hosts role order, highest first. empty = the built-ins in their usual order, filled the first time the host
    // adds, renames or moves one. last so every earlier member keeps its wire place -xlinka
    [Group("Roles")]
    public readonly SyncList<PermissionRoleDefinition> RoleList;

    // what a server's own config lays over the world while it hosts it. everyone sees it so every screen agrees with
    // the host, and it never goes into a save, the world keeps what it had. after the rows above on the wire - xlinka
    [Group("Server")]
    [NonPersistent]
    public readonly SyncList<PermissionRoleAssignment> ServerAssignments;
    [NonPersistent]
    public readonly SyncList<PermissionRoleCapEntry> ServerCaps;
    [NonPersistent]
    public readonly Sync<string> ServerArrivalRole;

    public WorldPermissionConfig()
    {
        Assignments = new SyncList<PermissionRoleAssignment>();
        RoleCaps = new SyncList<PermissionRoleCapEntry>();
        RoleList = new SyncList<PermissionRoleDefinition>();
        ServerAssignments = new SyncList<PermissionRoleAssignment>();
        ServerCaps = new SyncList<PermissionRoleCapEntry>();
        ServerArrivalRole = new Sync<string>(this, string.Empty);
        DefaultJoinerRole = new Sync<string>(this, string.Empty);
        AnonymousRole = new Sync<string>(this, string.Empty);
        VisitorRole = new Sync<string>(this, string.Empty);
        ContactRole = new Sync<string>(this, string.Empty);
        GroupRole = new Sync<string>(this, string.Empty);
    }

    public override void OnInit()
    {
        base.OnInit();
        using var configEdit = WorldConfigEdit.Enter();
        DefaultJoinerRole.Value = string.Empty;
        AnonymousRole.Value = string.Empty;
        VisitorRole.Value = string.Empty;
        ContactRole.Value = string.Empty;
        GroupRole.Value = string.Empty;
        ServerArrivalRole.Value = string.Empty;
    }

    public override void OnAwake()
    {
        base.OnAwake();

        // lists locked too or a guest could just ADD an assignment naming itself -xlinka
        for (int i = 0; i < SyncMemberCount; i++)
        {
            if (GetSyncMember(i) is ConflictingSyncElement element)
            {
                element.MarkHostOnly();
                element.MarkNonDrivable();
                // also locked against the hosts OWN hands, host-only only guards the wire and the hosts user could
                // retype the role table from a scene inspector row -xlinka
                element.MarkConfigLocked();
            }
        }

        // OnAwake not OnStart, startup is deferred a tick, a role assigned right after attach would reach no listener -xlinka
        for (int i = 0; i < SyncMemberCount; i++)
        {
            if (GetSyncMember(i) is IChangeable changeable)
                changeable.Changed += _ => Republish();
        }

        // list change event skips fields INSIDE entries, hook each entry as it arrives, host-added or decoded
        Assignments.ElementsAdded += (list, index, count) => TrackAssignments(list, index, count);
        Assignments.ElementsRemoved += (_, _, _) => Republish();
        RoleCaps.ElementsAdded += (list, index, count) => TrackCaps(list, index, count);
        RoleCaps.ElementsRemoved += (_, _, _) => Republish();
        RoleList.ElementsAdded += (list, index, count) => TrackRoles(list, index, count);
        RoleList.ElementsRemoved += (_, _, _) => Republish();
        ServerAssignments.ElementsAdded += (list, index, count) => TrackAssignments(list, index, count);
        ServerAssignments.ElementsRemoved += (_, _, _) => Republish();
        ServerCaps.ElementsAdded += (list, index, count) => TrackCaps(list, index, count);
        ServerCaps.ElementsRemoved += (_, _, _) => Republish();
    }

    private void TrackRoles(SyncElementList<PermissionRoleDefinition> list, int index, int count)
    {
        for (int i = index; i < index + count && i < list.Count; i++)
            list[i]?.OnAnyChange(Republish);
        Republish();
    }

    private void TrackAssignments(SyncElementList<PermissionRoleAssignment> list, int index, int count)
    {
        for (int i = index; i < index + count && i < list.Count; i++)
            list[i]?.OnAnyChange(Republish);
        Republish();
    }

    private void TrackCaps(SyncElementList<PermissionRoleCapEntry> list, int index, int count)
    {
        for (int i = index; i < index + count && i < list.Count; i++)
            list[i]?.OnAnyChange(Republish);
        Republish();
    }

    public override void OnStart()
    {
        base.OnStart();

        if (World != null && World.IsAuthority && WorldConfigLock.IsMisplaced(this))
        {
            Logging.Logger.Warn(
                $"WorldPermissionConfig on '{Slot?.Name?.Value ?? "?"}' is not the world root - removing it.");
            using (WorldConfigEdit.Enter())
                Destroy();
            return;
        }

        Republish();
    }

    // the shared Worker.Load writes members directly, so the load runs inside the edit scope
    public override void Load(DataTreeNode node, LoadControl control)
    {
        using var configEdit = WorldConfigEdit.Enter();
        base.Load(node, control);
    }

    // fresh snapshot for the gate, one rebuild per config edit, never per frame
    public void Republish() => World?.DataModelPermissions?.ApplyConfig(this);

    // FINDERS / EDITORS
    // host-side, a guests writes get refused so UI has to gate on World.IsAuthority

    // an account matches only its own row. the machine is for someone with no account and only finds a row made for
    // nobodys account, two accounts on one machine keep a row each -xlinka
    public PermissionRoleAssignment? FindAssignment(string? machineId, string? accountId)
    {
        bool signedIn = !string.IsNullOrEmpty(accountId);
        foreach (var entry in Assignments)
        {
            if (entry == null)
                continue;
            if (signedIn)
            {
                if (entry.AccountId.Value == accountId)
                    return entry;
            }
            else if (!string.IsNullOrEmpty(machineId) && entry.MachineId.Value == machineId
                     && string.IsNullOrEmpty(entry.AccountId.Value))
            {
                return entry;
            }
        }
        return null;
    }

    public PermissionRoleAssignment? FindAssignment(User? user)
        => user == null ? null : FindAssignment(user.MachineID.Value, user.AccountId.Value);

    public void SetRole(User? user, string? roleName)
    {
        if (user == null || World == null || !World.IsAuthority)
            return;

        using var configEdit = WorldConfigEdit.Enter();

        var existing = FindAssignment(user);
        if (string.IsNullOrWhiteSpace(roleName))
        {
            if (existing != null)
                Assignments.Remove(existing);
            Republish();
            return;
        }

        var entry = existing ?? Assignments.Add();
        entry.MachineId.Value = user.MachineID.Value ?? string.Empty;
        entry.AccountId.Value = user.AccountId.Value ?? string.Empty;
        entry.Role.Value = roleName!;
        Republish();
    }

    public PermissionRoleCapEntry GetOrAddCap(string roleName)
    {
        foreach (var entry in RoleCaps)
        {
            if (entry.Role.Value == roleName)
                return entry;
        }

        using var configEdit = WorldConfigEdit.Enter();
        var added = RoleCaps.Add();
        added.Role.Value = roleName;
        return added;
    }

    // ROLE ORDER
    // host side, the screen wraps these in World.EnterConfigEdit. ids are minted from the first name and never
    // change, so a rename leaves saves, assignments and scripts pointing at the same role -xlinka
    public const int MaxRoleLabel = 32;

    public PermissionRoleDefinition? FindRoleEntry(string? id)
    {
        if (string.IsNullOrEmpty(id))
            return null;
        foreach (var entry in RoleList)
        {
            if (entry != null && !entry.IsDestroyed && string.Equals(entry.Id.Value, id, StringComparison.OrdinalIgnoreCase))
                return entry;
        }
        return null;
    }

    // the gates order copied in first, so a first edit leaves every role where it stood. copied out before adding,
    // each add republishes and the gate rebuilds the list being read
    private void EnsureRoleList()
    {
        if (RoleList.Count > 0 || World?.DataModelPermissions is not { } permissions)
            return;
        var roles = new System.Collections.Generic.List<DataModelPermissionRole>(permissions.AssignableRoles);
        using var configEdit = WorldConfigEdit.Enter();
        foreach (var role in roles)
        {
            var entry = RoleList.Add();
            entry.Id.Value = role.Name;
            entry.Label.Value = role.Label;
            entry.ActsLike.Value = role.ActsLike.Name;
        }
    }

    // lands right under the role it acts like, a new role starts out at the power it was made from
    public string? AddRole(string? label, string? actsLike)
    {
        if (World is not { IsAuthority: true } world || world.DataModelPermissions is not { } permissions)
            return null;
        string name = CleanRoleLabel(label);
        var kind = permissions.FindRole(actsLike);
        if (name.Length == 0 || kind == null || kind.IsCustom || ReferenceEquals(kind, permissions.HostRole))
            return null;
        EnsureRoleList();
        using var configEdit = WorldConfigEdit.Enter();
        string id = MintRoleId(name, permissions);
        int at = RoleList.Count;
        for (int i = 0; i < RoleList.Count; i++)
        {
            if (string.Equals(RoleList[i].Id.Value, kind.Name, StringComparison.OrdinalIgnoreCase))
                at = i + 1;
        }
        var entry = RoleList.Insert(at);
        entry.Id.Value = id;
        entry.Label.Value = name;
        entry.ActsLike.Value = kind.Name;
        return id;
    }

    public void RenameRole(string? id, string? label)
    {
        if (World is not { IsAuthority: true })
            return;
        EnsureRoleList();
        var entry = FindRoleEntry(id);
        if (entry == null)
            return;
        string name = CleanRoleLabel(label);
        bool custom = !IsBuiltInId(entry.Id.Value);
        // a host made role always has a name, a built-in falls back to its own
        if (custom && name.Length == 0)
            return;
        using var configEdit = WorldConfigEdit.Enter();
        if (entry.Label.Value != name)
            entry.Label.Value = name;
    }

    public void SetActsLike(string? id, string? actsLike)
    {
        if (World is not { IsAuthority: true } || World.DataModelPermissions is not { } permissions)
            return;
        var entry = FindRoleEntry(id);
        var kind = permissions.FindRole(actsLike);
        if (entry == null || IsBuiltInId(entry.Id.Value) || kind == null || kind.IsCustom || ReferenceEquals(kind, permissions.HostRole))
            return;
        using var configEdit = WorldConfigEdit.Enter();
        if (entry.ActsLike.Value != kind.Name)
            entry.ActsLike.Value = kind.Name;
    }

    // up is towards more power. moves by swapping what two entries hold, the list itself never reorders
    public bool MoveRole(string? id, int step)
    {
        if (World is not { IsAuthority: true } || step == 0)
            return false;
        EnsureRoleList();
        var entry = FindRoleEntry(id);
        if (entry == null)
            return false;
        int from = RoleList.IndexOfElement(entry);
        int to = from - System.Math.Sign(step);
        if (from < 0 || to < 0 || to >= RoleList.Count)
            return false;
        var other = RoleList[to];
        using var configEdit = WorldConfigEdit.Enter();
        (string a, string b, string c) = (entry.Id.Value, entry.Label.Value, entry.ActsLike.Value);
        entry.Id.Value = other.Id.Value;
        entry.Label.Value = other.Label.Value;
        entry.ActsLike.Value = other.ActsLike.Value;
        other.Id.Value = a;
        other.Label.Value = b;
        other.ActsLike.Value = c;
        return true;
    }

    // host made roles only. people holding it drop to their arrival role, its switches go with it
    public bool RemoveRole(string? id)
    {
        if (World is not { IsAuthority: true })
            return false;
        var entry = FindRoleEntry(id);
        if (entry == null || IsBuiltInId(entry.Id.Value))
            return false;
        string gone = entry.Id.Value;
        using var configEdit = WorldConfigEdit.Enter();
        RoleList.Remove(entry);
        RoleCaps.RemoveAll(cap => cap != null && string.Equals(cap.Role.Value, gone, StringComparison.OrdinalIgnoreCase));
        Assignments.RemoveAll(assignment => assignment != null
            && string.Equals(assignment.Role.Value, gone, StringComparison.OrdinalIgnoreCase));
        foreach (var field in new[] { AnonymousRole, VisitorRole, ContactRole, GroupRole, DefaultJoinerRole })
        {
            if (string.Equals(field.Value, gone, StringComparison.OrdinalIgnoreCase))
                field.Value = string.Empty;
        }
        return true;
    }

    private bool IsBuiltInId(string? id) => World?.DataModelPermissions?.IsBuiltInRole(id) == true;

    // Co-host itself or a role the host made to act like it. the Private door reads this off the worlds thread, plain
    // list reads, a built-in only ever counts as itself
    public bool IsCoHostRole(string? role)
    {
        if (string.IsNullOrEmpty(role))
            return false;
        if (string.Equals(role, Networking.Session.SessionInvites.CoHostRole, StringComparison.Ordinal))
            return true;
        return !IsBuiltInId(role) && FindRoleEntry(role) is { } entry
            && string.Equals(entry.ActsLike.Value, Networking.Session.SessionInvites.CoHostRole, StringComparison.OrdinalIgnoreCase);
    }

    public static string CleanRoleLabel(string? label)
    {
        string text = (label ?? string.Empty).Trim();
        var kept = new System.Text.StringBuilder(text.Length);
        foreach (char c in text)
        {
            if (!char.IsControl(c))
                kept.Append(c);
        }
        text = kept.ToString().Trim();
        return text.Length > MaxRoleLabel ? text.Substring(0, MaxRoleLabel).TrimEnd() : text;
    }

    // letters and digits of the first name, so a script reading a role sees something it can match on
    private string MintRoleId(string label, DataModelPermissionController permissions)
    {
        var id = new System.Text.StringBuilder();
        foreach (char c in label)
        {
            if (char.IsAsciiLetterOrDigit(c))
                id.Append(c);
            if (id.Length >= 24)
                break;
        }
        string stem = id.Length == 0 || char.IsAsciiDigit(id[0]) ? "Role" + id : id.ToString();
        string candidate = stem;
        for (int n = 2; permissions.IsBuiltInRole(candidate) || FindRoleEntry(candidate) != null; n++)
            candidate = stem + n;
        return candidate;
    }

    // shared by the entry types. config members are host-authored only, a drive would let a world component author
    // the permission config that gates it -xlinka
    internal static void LockToHost(params SyncElement[] members)
    {
        foreach (var member in members)
        {
            if (member is ConflictingSyncElement element)
            {
                element.MarkHostOnly();
                element.MarkNonDrivable();
                element.MarkConfigLocked();
            }
        }
    }

    internal static void Subscribe(Action handler, params SyncElement[] members)
    {
        foreach (var member in members)
        {
            if (member is IChangeable changeable)
                changeable.Changed += _ => handler();
        }
    }
}
