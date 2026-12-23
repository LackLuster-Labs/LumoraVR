// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using Lumora.Core.Networking.Sync;
using Lumora.Warden;
using LumoraLogger = Lumora.Core.Logging.Logger;

namespace Lumora.Core;

internal sealed class RefIDPermissionIdSpace : IPermissionIdSpace
{
    public static readonly RefIDPermissionIdSpace Instance = new();

    private RefIDPermissionIdSpace() { }

    public bool IsNull(ulong id) => new RefID(id).IsNull;

    public bool IsAuthority(ulong id) => new RefID(id).IsAuthorityID;

    public byte OwnerByte(ulong id) => new RefID(id).GetUserByte();

    public bool IsValidOwnerByte(byte ownerByte) => RefIDConstants.IsValidUserByte(ownerByte);

    public bool TryGetElementId(object? key, out ulong id)
    {
        if (key is RefID refId)
        {
            id = refId.RawValue;
            return true;
        }

        id = 0;
        return false;
    }
}

public sealed class DataModelPermissionController
{
    // building the gate is part of building the world. if it fails the world constructor throws and theres no world
    // to write to, fail-closed
    // private so the forwarding members below are the only way in -xlinka
    private readonly PermissionEngine _engine;

    // reused across republishes. the gate copies the snapshot into its own dictionaries, so refill this one, no fresh
    // graph per config edit
    private readonly PermissionPolicy _policy = new();

    private readonly World _world;

    public DataModelPermissionController(World world)
    {
        if (world == null)
        {
            throw new ArgumentNullException(nameof(world));
        }

        _world = world;

        _engine = new PermissionEngine(world, RefIDPermissionIdSpace.Instance)
        {
            Warn = LumoraLogger.Warn
        };
    }

    public DataModelPermissionRole HostRole => _engine.HostRole;
    public DataModelPermissionRole AdminRole => _engine.AdminRole;
    public DataModelPermissionRole BuilderRole => _engine.BuilderRole;
    public DataModelPermissionRole ModeratorRole => _engine.ModeratorRole;
    public DataModelPermissionRole GuestRole => _engine.GuestRole;
    public DataModelPermissionRole SpectatorRole => _engine.SpectatorRole;
    public IReadOnlyList<DataModelPermissionRole> AssignableRoles => _engine.AssignableRoles;

    // HOST-AUTHORITATIVE, FAIL-CLOSED. only the authority can turn enforcement off and the refusal is decided inside the gate
    public bool Enabled
    {
        get => _engine.Enabled;
        set => _engine.Enabled = value;
    }

    public bool LogDeniedMutations
    {
        get => _engine.LogDeniedMutations;
        set => _engine.LogDeniedMutations = value;
    }

    // authored world frozen, host and admins included. only a user's own runtime objects mutate
    public bool SocialLock
    {
        get => _engine.SocialLock;
        set => _engine.SocialLock = value;
    }

    // from WorldSettings. see PermissionEngine.StrictWorldWrites and WorldOperables
    public bool StrictWorldWrites
    {
        get => _engine.StrictWorldWrites;
        set => _engine.StrictWorldWrites = value;
    }

    // a frozen world, or a sender the hosts role table doesnt let build
    public bool FreezesWireFor(User? sender) => _engine.FreezesWireFor(sender);

    public DataModelPermissionRole GetDefaultRole(DataModelAccessClass accessClass) => _engine.GetDefaultRole(accessClass);

    public void SetDefaultRole(DataModelAccessClass accessClass, DataModelPermissionRole role)
    {
        _engine.SetDefaultRole(accessClass, role);
        RightsChanged();
    }

    public int UserOverrideCount => _engine.UserOverrideCount;

    public void ClearUserOverrides()
    {
        _engine.ClearUserOverrides();
        RightsChanged();
    }

    public IDisposable EnterActor(User? actor) => _engine.EnterActor(actor);

    // non-User actor like a script principal carries its authors identity and byte, never the authors root or host status
    public IDisposable EnterActor(IPermissionActor? actor) => _engine.EnterActor(actor);

    public Lumora.Warden.PermissionEngine.BypassScope EnterSystemBypass() => _engine.EnterSystemBypass();

    // arms only if the acting component is authority authored too, a visitors control opens nothing
    // permits authority authored targets on the authority, other gates still run. EnterSystemBypass skips all
    public IDisposable EnterAuthoredContentScope(IWorldElement? source) => _engine.EnterAuthoredContentScope(source);

    // authority upkeep of a held or pinned shared panel. pass the upkeep component, only its slot and below
    // pass person boundary, authority only. every other gate check still runs
    public Lumora.Warden.PermissionEngine.UpkeepScope EnterUiUpkeep(IWorldElement? source) => _engine.EnterUpkeepScope(source);

    // the update manager and asset refresh running one component. one on the world root, a local one or no component
    // at all keeps nothing, and still clears the keeper of a pass it runs inside
    public Lumora.Warden.PermissionEngine.OwnUpkeepScope EnterOwnUpkeep(Component? component)
        => _engine.EnterOwnUpkeep(component is { Slot: { IsRootSlot: false, IsLocalElement: false } } ? component : null);

    // same keeper as EnterOwnUpkeep, for a pass that opened EnterOwnUpkeepPass once around all of them
    public Lumora.Warden.PermissionEngine.OwnUpkeepScope EnterOwnUpkeepPass() => _engine.EnterOwnUpkeepPass();

    public void KeepOwnUpkeep(Component? component)
        => _engine.KeepOwnUpkeep(component is { Slot: { IsRootSlot: false, IsLocalElement: false } } ? component : null);

    // who a press, tick or slide on a control acts as
    // saved with the world or in the worlds kit on a body = anyone allowed to touch things here
    // saved by a user = that user while theyre here
    // anything else = the user pressing it, PermissionEngine.EnterControlUse -xlinka
    public PermissionEngine.ControlUseScope EnterControlUse(Component? control, User? user, User? inputUser = null)
    {
        if (control == null || control.IsDestroyed || control.ReferenceID.IsLocalID)
            return _engine.EnterControlUse(null, inputUser ?? user, null, saved: false, inputUser: inputUser);
        bool usable = TakesInput(control);
        if (IsInspectorControl(control))
            return _engine.EnterControlUse(control, inputUser ?? user, null, saved: false, usable, inputUser);
        if (Components.Avatar.WorldInjected.Covers(control))
            return _engine.EnterControlUse(control, user, null, saved: true, usable, inputUser);
        bool saved = SavesWithWorld(control);
        // maker = the user holding the byte it was minted in, bytes never change hands within a session
        var author = saved && !control.ReferenceID.IsAuthorityID ? _world.UserHoldingByte(control.ReferenceID.GetUserByte()) : null;
        return _engine.EnterControlUse(control, user, author, saved, usable, inputUser);
    }

    // a switched off or read only element takes no input so its use opens nothing for its own state
    private static bool TakesInput(Component control)
        => control is Helio.UI.PointerElement { CanInteract: true } element && element is not Helio.UI.TextInput { ReadOnly.Value: true };

    private static bool IsInspectorControl(Component control)
        => control.Slot.GetComponentInParents<Components.SceneInspectorPanel>() != null
           || control.Slot.GetComponentInParents<Components.MaterialInspectorPanel>() != null
           || control.Slot.GetComponentInParents<Components.ComponentWindow>() != null
           || control.Slot.GetComponentInParents<Components.UserInspectorPanel>() != null
           || control.Slot.GetComponentInParents<Components.EditorRow>() != null;

    // a menu entry the world injected on spawn is the worlds own control on that users body, same use as a saved
    // world panel
    // anything else, another users or moved out of the worlds copy, keeps the already open use
    public PermissionEngine.ControlUseScope EnterGivenControlUse(Component? control, User? user)
        => control is { IsDestroyed: false } && Components.Avatar.WorldInjected.Covers(control)
            ? _engine.EnterControlUse(control, user, null, saved: true, TakesInput(control))
            : default;

    // saved with the world means it and every slot above it are persistent, an opened panel never is
    private static bool SavesWithWorld(Component control)
    {
        if (!control.Persistent)
            return false;
        for (var slot = control.Slot; slot != null; slot = slot.Parent)
        {
            if (!slot.Persistent.Value && !slot.ForcedPersistent)
                return false;
        }
        return true;
    }

    public void AddRule(IDataModelPermissionRule rule) => _engine.AddRule(rule);

    public bool RemoveRule(IDataModelPermissionRule rule) => _engine.RemoveRule(rule);

    public void ClearRules() => _engine.ClearRules();

    public void SetUserRole(User user, DataModelPermissionRole role)
    {
        _engine.SetUserRole(user, role);
        RightsChanged();
    }

    public void ClearUserRole(User user)
    {
        _engine.ClearUserRole(user);
        RightsChanged();
    }

    public DataModelPermissionRole GetRole(User? user) => _engine.GetRole(user);

    public DataModelAccessClass GetAccessClass(User? user) => _engine.GetAccessClass(user);

    public IReadOnlyList<DataModelPermissionRole> AssignableRolesFor(WorldMode mode) => _engine.AssignableRolesFor(mode);

    // GROUP ROSTER
    // host only, via GroupHostRoster. a failed fetch leaves the last good roster. reads on a guest are always false -xlinka
    public void SetGroupRoster(IReadOnlyDictionary<string, string>? members, IReadOnlyCollection<string>? bans)
        => _engine.SetGroupRoster(members, bans);

    public bool IsGroupMember(string? accountId) => _engine.IsGroupMember(accountId);

    public bool IsGroupBanned(string? accountId) => _engine.IsGroupBanned(accountId);

    public string GroupRoleOf(string? accountId) => _engine.GroupRoleOf(accountId);

    public bool IsGroupModerator(User? user)
        => user != null && PermissionEngine.IsGroupModeratorRank(_engine.GroupRoleOf(((IPermissionActor)user).AccountKey));

    public int GroupRosterCount => _engine.GroupRosterCount;

    // Social/Event lock floor plus the default role per access class
    public void ApplyMode(WorldMode mode)
    {
        _engine.ApplyMode(mode);
        RightsChanged();
    }

    internal void RightsChanged()
    {
        _world.LinkManager?.ScheduleGrantRecheck();
    }

    public DataModelPermissionRole? FindRole(string? name) => _engine.FindRole(name);

    public bool IsBuiltInRole(string? name) => _engine.IsBuiltIn(name);

    public DataModelAccessClass AccessClassOf(DataModelPermissionRole role) => _engine.AccessClassOf(role);

    public int AssignmentCount => _engine.AssignmentCount;

    // LIVE CONFIG
    // one way only, the gate never reads the data model. null config resets to the compiled defaults -xlinka
    public void ApplyConfig(WorldPermissionConfig? config)
    {
        _policy.Assignments.Clear();
        _policy.Caps.Clear();
        _policy.Roles.Clear();
        _policy.DefaultJoinerRole = null;

        if (config == null || config.IsDestroyed)
        {
            PushDefaultRoles(null);
            _engine.ApplyPolicy(_policy);
            RightsChanged();
            return;
        }

        AddAssignments(config.Assignments);
        // a server's rows go after the world's own so they win while it hosts, and never reach a save - xlinka
        AddAssignments(config.ServerAssignments);

        foreach (var entry in ServerCapsAfter(config))
        {
            if (entry == null || entry.IsDestroyed || string.IsNullOrWhiteSpace(entry.Role.Value))
                continue;

            var cap = new PermissionRoleCap
            {
                RoleName = entry.Role.Value,
                Spawn = entry.Spawn.Value,
                SaveCopy = entry.SaveCopy.Value,
                Export = entry.Export.Value,
                ToolUse = entry.ToolUse.Value,
                Touch = entry.Touch.Value,
                Script = entry.Script.Value,
                MinScale = entry.MinScale.Value,
                MaxScale = entry.MaxScale.Value,
                VoiceCeiling = entry.VoiceCeiling.Value,
                Tools = entry.ToolList()
            };
            entry.CopyFeaturesTo(cap.Features);
            _policy.Caps.Add(cap);
        }

        foreach (var entry in config.RoleList)
        {
            if (entry == null || entry.IsDestroyed || string.IsNullOrWhiteSpace(entry.Id.Value))
                continue;
            _policy.Roles.Add(new PermissionRoleSlot
            {
                Id = entry.Id.Value,
                Label = entry.Label.Value,
                ActsLike = entry.ActsLike.Value
            });
        }

        _policy.DefaultJoinerRole = config.ServerArrivalRole.Value.Length > 0 ? config.ServerArrivalRole.Value : config.DefaultJoinerRole.Value;

        // policy first, an arrival row naming a host made role only resolves once the gate knows the role
        _engine.ApplyPolicy(_policy);
        PushDefaultRoles(config);
        RightsChanged();
    }

    // runs AFTER ApplyMode at both call sites and overlays the hosts rows on the mode seed, ordering trap
    // empty row, role the mode lacks, or Host falls back to the modes seed not the previous config -xlinka
    private void PushDefaultRoles(WorldPermissionConfig? config)
    {
        var mode = _engine.Mode;
        string? server = config?.ServerArrivalRole.Value is { Length: > 0 } arrival ? arrival : null;
        PushDefaultRole(mode, DataModelAccessClass.Anonymous, config?.AnonymousRole.Value);
        PushDefaultRole(mode, DataModelAccessClass.Visitor, server ?? config?.VisitorRole.Value);
        PushDefaultRole(mode, DataModelAccessClass.Contact, server ?? config?.ContactRole.Value);
        PushDefaultRole(mode, DataModelAccessClass.Group, server ?? config?.GroupRole.Value);
    }

    private void AddAssignments(SyncList<PermissionRoleAssignment> rows)
    {
        foreach (var entry in rows)
        {
            if (entry == null || entry.IsDestroyed || string.IsNullOrWhiteSpace(entry.Role.Value))
                continue;

            _policy.Assignments.Add(new PermissionAssignment
            {
                MachineKey = entry.MachineId.Value,
                AccountKey = entry.AccountId.Value,
                RoleName = entry.Role.Value
            });
        }
    }

    // a role's rows apply in turn, so a server's Deny after the world's own takes - xlinka
    private static IEnumerable<PermissionRoleCapEntry> ServerCapsAfter(WorldPermissionConfig config)
    {
        foreach (var entry in config.RoleCaps)
            yield return entry;
        foreach (var entry in config.ServerCaps)
            yield return entry;
    }

    private void PushDefaultRole(WorldMode mode, DataModelAccessClass accessClass, string? roleName)
    {
        var role = _engine.FindRole(roleName);
        // a Builder save re-hosted as Event must not keep signed-in Builders -xlinka
        if (role != null && !IsAssignableIn(mode, role))
            role = null;
        if (role == null || ReferenceEquals(role, _engine.HostRole))
            role = _engine.SeedRoleFor(mode, accessClass);
        _engine.SetDefaultRole(accessClass, role);
    }

    private bool IsAssignableIn(WorldMode mode, DataModelPermissionRole role)
    {
        var roles = _engine.AssignableRolesFor(mode);
        for (int i = 0; i < roles.Count; i++)
        {
            if (ReferenceEquals(roles[i], role))
                return true;
        }
        return false;
    }

    // PER-DOMAIN QUERIES
    // the mode ceiling is applied inside the gate so callers can't forget it
    public bool AllowsDomain(User? user, DataModelPermissionDomain domain) => _engine.AllowsDomain(user, domain);

    public bool AllowsHandedFile(User? user, Slot target, out string? reason) => _engine.AllowsHandedFile(user, target, out reason);

    // same order as the per-user path, compiled cap then host toggle then world mode ceiling last and binding
    public bool AllowsDomainFor(DataModelPermissionRole role, DataModelPermissionDomain domain)
        => role != null && _engine.AllowsDomainFor(role, domain);

    public DataModelPermissionRole SeedRoleFor(WorldMode mode, DataModelAccessClass accessClass)
        => _engine.SeedRoleFor(mode, accessClass);

    // PER ROLE FEATURES
    // mode ceiling inside like the domains. never opened by switching enforcement off -xlinka
    public bool AllowsFeature(User? user, DataModelPermissionFeature feature) => _engine.AllowsFeature(user, feature);

    public bool AllowsFeatureFor(DataModelPermissionRole role, DataModelPermissionFeature feature)
        => role != null && _engine.AllowsFeatureFor(role, feature);

    public bool RoleHasFeature(DataModelPermissionRole role, DataModelPermissionFeature feature)
        => role != null && _engine.RoleHasFeature(role, feature);

    // null = no ceiling for this role
    public Audio.VoiceMode? VoiceCeilingFor(User? user) => VoiceOf(_engine.VoiceCeilingFor(user));

    public Audio.VoiceMode? VoiceCeilingOf(DataModelPermissionRole role) => VoiceOf(role == null ? 0 : _engine.VoiceCeilingOf(role));

    private static Audio.VoiceMode? VoiceOf(int ceiling)
        => ceiling > 0 && Enum.IsDefined(typeof(Audio.VoiceMode), ceiling - 1) ? (Audio.VoiceMode)(ceiling - 1) : null;

    public IReadOnlyList<string>? ToolsOf(DataModelPermissionRole role) => role == null ? null : _engine.ToolsOf(role);

    public bool AllowsTool(User? user, string? toolKind) => _engine.AllowsTool(user, toolKind);

    // equal ranks reach each other, the host is above everyone and nobody reaches the host
    public bool Reaches(User? actor, User? target)
        => actor != null && target != null && _engine.Reaches(_engine.GetRole(actor), _engine.GetRole(target));

    public bool RoleReaches(DataModelPermissionRole actor, DataModelPermissionRole target) => _engine.Reaches(actor, target);

    // the wearers Script permission only counts for graphs under their root whose nodes all use bytes they hold,
    // world content they carry keeps its own script rights - xlinka
    public bool AllowsScriptsFor(Scripting.ScriptNodeGroup? group)
    {
        var user = group?.Slot?.ActiveUserRoot?.ActiveUser;
        if (group == null || user == null || user.IsDestroyed)
            return true;
        return _engine.AllowsDomain(user, DataModelPermissionDomain.Script) || !AllMadeInBytesOf(group, user);
    }

    // its own method so the lambda's closure is only built when this last test runs. inside AllowsScriptsFor the
    // compiler built it on entry, for every script group's check every frame, the early returns too -xlinka
    private static bool AllMadeInBytesOf(Scripting.ScriptNodeGroup group, User user)
        => group.AllMadeBy(b => RefIDConstants.IsValidUserByte(b) && user.HoldsByte(b));

    // grabbing what isnt theirs. own things, made in their byte, always come along
    public bool AllowsGrabOf(User? user, Slot? slot)
    {
        if (user == null || slot == null || slot.IsDestroyed)
            return true;
        if (!slot.ReferenceID.IsLocalID && user.HoldsByte(slot.ReferenceID.GetUserByte()))
            return true;
        return _engine.AllowsFeature(user, DataModelPermissionFeature.Grab);
    }

    public float ClampScale(User? user, float requested) => _engine.ClampScale(user, requested);

    public bool TryGetScaleBounds(User? user, out float min, out float max)
        => _engine.TryGetScaleBounds(user, out min, out max);

    // a gate that throws denies, an exception here must never ever read as permission -xlinka
    public bool Authorize(in DataModelPermissionRequest request, out string? reason)
    {
        try
        {
            return _engine.Authorize(in request, out reason);
        }
        catch (Exception ex)
        {
            reason = $"permission check failed: {ex.Message}";
            LumoraLogger.Error($"Datamodel permission check threw, denying: {ex}");
            return false;
        }
    }

    public bool Allows(in DataModelPermissionRequest request, bool unscoped = false)
    {
        try
        {
            return unscoped ? _engine.AllowsUnscoped(in request) : _engine.Allows(in request);
        }
        catch (Exception ex)
        {
            LumoraLogger.Error($"Datamodel permission check threw, denying: {ex}");
            return false;
        }
    }

    // person boundary for a new child or reparent. sender = wire move, checked on the host
    // null = this threads actor. fails closed
    public bool AllowsPlacingUnder(Slot? placed, Slot? parent, User? sender = null)
    {
        try
        {
            var actor = sender ?? PermissionEngine.CurrentActor ?? _world.LocalUser;
            if (!PermissionEngine.InSystemBypass && Enabled && _world.State == World.WorldState.Running
                && (sender == null || _world.IsAuthority) && actor != null
                && Security.ItemSeals.JudgeEdit(parent, actor,
                    sender == null ? PermissionEngine.CurrentControlUserFor(_world) as User : null, below: false, out _)
                    == Security.SealVerdict.Refused)
                return false;
            return _engine.AllowsPlacingUnder(sender, placed, parent, isNetwork: sender != null);
        }
        catch (Exception ex)
        {
            LumoraLogger.Error($"Datamodel placement check threw, denying: {ex}");
            return false;
        }
    }

    public void Assert(in DataModelPermissionRequest request)
    {
        if (!Authorize(request, out var reason))
        {
            throw new UnauthorizedAccessException(reason ?? "datamodel mutation denied");
        }
    }
}
