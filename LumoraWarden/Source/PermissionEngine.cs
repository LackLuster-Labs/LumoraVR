// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using System.Threading;

namespace Lumora.Warden;

// host authoritative, worlds authority flag and host assigned allocation bytes, never a client sent value -xlinka
public sealed class PermissionEngine
{
    private sealed class Scope : IDisposable
    {
        private readonly IPermissionActor? _previousActor;
        private readonly int _previousBypassDepth;
        private readonly IPermissionTarget? _previousOwn;
        private readonly PermissionEngine? _previousOwnEngine;
        private bool _disposed;

        // an actor is set, even a null one, so a component pass around this stops counting as its own upkeep
        public Scope(IPermissionActor? actor, bool systemBypass)
        {
            _previousActor = s_currentActor;
            _previousBypassDepth = s_systemBypassDepth;
            _previousOwn = s_ownUpkeep;
            _previousOwnEngine = s_ownUpkeepEngine;
            s_currentActor = actor;
            s_ownUpkeep = null;
            s_ownUpkeepEngine = null;
            if (systemBypass)
            {
                s_systemBypassDepth = _previousBypassDepth + 1;
            }
        }

        public void Dispose()
        {
            if (_disposed)
            {
                return;
            }

            s_currentActor = _previousActor;
            s_systemBypassDepth = _previousBypassDepth;
            s_ownUpkeep = _previousOwn;
            s_ownUpkeepEngine = _previousOwnEngine;
            _disposed = true;
        }
    }

    private sealed class AuthoredContentScope : IDisposable
    {
        private readonly int _previousDepth;
        private readonly bool _armed;
        private bool _disposed;

        public AuthoredContentScope(bool armed)
        {
            _armed = armed;
            // unarmed scope leaves the counter alone, the inert singleton is shared by every thread
            _previousDepth = armed ? s_authoredContentDepth : 0;
            if (armed)
                s_authoredContentDepth = _previousDepth + 1;
        }

        public void Dispose()
        {
            if (_disposed)
                return;
            if (_armed)
                s_authoredContentDepth = _previousDepth;
            _disposed = true;
        }
    }

    private static readonly AuthoredContentScope s_inertScope = new(armed: false);

    // compiled caps for one role plus the host config on top. rebuilt per policy change, so a domain check is a
    // dictionary probe and a field read
    private readonly struct DomainCaps
    {
        public readonly bool Spawn;
        public readonly bool SaveCopy;
        public readonly bool Export;
        public readonly bool ToolUse;
        public readonly bool Touch;
        public readonly bool Script;
        public readonly float MinScale;
        public readonly float MaxScale;
        // one bit per PermissionFeature
        public readonly ulong Features;
        public readonly int VoiceCeiling;
        public readonly string[]? Tools;

        public DomainCaps(bool spawn, bool saveCopy, bool export, bool toolUse, bool touch, bool script, float minScale = 0f, float maxScale = 0f,
            ulong features = 0, int voiceCeiling = 0, string[]? tools = null)
        {
            Spawn = spawn;
            SaveCopy = saveCopy;
            Export = export;
            ToolUse = toolUse;
            Touch = touch;
            Script = script;
            MinScale = minScale;
            MaxScale = maxScale;
            Features = features;
            VoiceCeiling = voiceCeiling;
            Tools = tools;
        }

        public DomainCaps WithFeatures(ulong features)
            => new(Spawn, SaveCopy, Export, ToolUse, Touch, Script, MinScale, MaxScale, features, VoiceCeiling, Tools);

        public bool Has(PermissionFeature feature) => (Features & Bit(feature)) != 0;

        public bool Allows(PermissionDomain domain) => domain switch
        {
            PermissionDomain.Spawn => Spawn,
            PermissionDomain.SaveCopy => SaveCopy,
            PermissionDomain.Export => Export,
            PermissionDomain.ToolUse => ToolUse,
            PermissionDomain.Touch => Touch,
            PermissionDomain.Script => Script,
            _ => false
        };

        public DomainCaps With(PermissionRoleCap cap)
        {
            ulong features = Features;
            foreach (var pair in cap.Features)
            {
                if (pair.Value == PermissionToggle.Grant)
                    features |= Bit(pair.Key);
                else if (pair.Value == PermissionToggle.Deny)
                    features &= ~Bit(pair.Key);
            }
            return new(
                Resolve(Spawn, cap.Spawn),
                Resolve(SaveCopy, cap.SaveCopy),
                Resolve(Export, cap.Export),
                Resolve(ToolUse, cap.ToolUse),
                Resolve(Touch, cap.Touch),
                Resolve(Script, cap.Script),
                cap.MinScale > 0f ? cap.MinScale : MinScale,
                cap.MaxScale > 0f ? cap.MaxScale : MaxScale,
                features,
                cap.VoiceCeiling > 0 ? cap.VoiceCeiling : VoiceCeiling,
                cap.Tools ?? Tools);
        }

        private static bool Resolve(bool compiled, PermissionToggle toggle) => toggle switch
        {
            PermissionToggle.Grant => true,
            PermissionToggle.Deny => false,
            _ => compiled
        };
    }

    private static ulong Bit(PermissionFeature feature) => 1UL << (int)feature;

    private static ulong Bits(params PermissionFeature[] features)
    {
        ulong bits = 0;
        foreach (var feature in features)
            bits |= Bit(feature);
        return bits;
    }

    // read on every gated write, set around every script node call. plain thread statics, a field read instead of a
    // ThreadLocal lookup -xlinka
    [ThreadStatic] private static IPermissionActor? s_currentActor;
    [ThreadStatic] private static int s_systemBypassDepth;
    [ThreadStatic] private static int s_authoredContentDepth;
    [ThreadStatic] private static int s_quietDepth;
    [ThreadStatic] private static IPermissionTarget? s_upkeepSource;
    [ThreadStatic] private static IPermissionTarget? s_ownUpkeep;
    [ThreadStatic] private static PermissionEngine? s_ownUpkeepEngine;

    // the control in use on this thread from EnterControlUse, bound to its own world, never another one on the thread
    [ThreadStatic] private static PermissionEngine? s_controlEngine;
    [ThreadStatic] private static IPermissionTarget? s_controlInUse;
    [ThreadStatic] private static int s_worldControlDepth;
    [ThreadStatic] private static IPermissionActor? s_controlPresser;
    [ThreadStatic] private static IPermissionActor? s_controlUser;
    [ThreadStatic] private static ControlRefusal s_controlRefusal;
    // the element being used right now, saved or not, only while it takes input. a disabled or read only one isnt here
    [ThreadStatic] private static IPermissionTarget? s_controlTouched;

    private readonly IPermissionWorldFacts _world;
    private readonly IPermissionIdSpace _ids;
    private readonly List<IPermissionRule> _rules = new();
    private readonly Dictionary<ulong, PermissionRole> _userRoles = new();

    // distinct denials already logged so a per frame denial doesnt spam thousands of identical bloody lines -xlinka
    private readonly HashSet<string> _loggedDenials = new();

    // LUMORA_OWN_CONTENT=0 handles a persons own graphs and parts on other machines as before -xlinka
    public static readonly bool OwnContent = Environment.GetEnvironmentVariable("LUMORA_OWN_CONTENT") != "0";

    // THE HOST'S CONFIG, RESOLVED
    // never read from the data model at request time, ApplyPolicy rebuilds these from a snapshot -xlinka
    private readonly Dictionary<PermissionRole, DomainCaps> _compiledCaps = new();
    private readonly Dictionary<PermissionRole, DomainCaps> _resolvedCaps = new();
    private readonly Dictionary<string, PermissionRole> _rolesByName = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, PermissionRole> _assignedByMachine = new(StringComparer.Ordinal);
    private readonly Dictionary<string, PermissionRole> _assignedByAccount = new(StringComparer.Ordinal);
    private readonly Dictionary<string, PermissionToggle[]> _toggles = new(StringComparer.OrdinalIgnoreCase);
    private PermissionRole? _defaultJoinerRole;
    private WorldMode _mode = WorldMode.Builder;

    // THE ROLE ORDER
    // highest first, host not in it. custom role objects live as long as the host keeps the entry so a held role
    // stays the same object across config edits -xlinka
    private readonly List<PermissionRole> _order = new();
    private readonly Dictionary<string, PermissionRole> _customRoles = new(StringComparer.OrdinalIgnoreCase);
    private PermissionRole[] _builtInOrder = Array.Empty<PermissionRole>();
    private PermissionRole[] _frozenOrder = Array.Empty<PermissionRole>();

    // dropped on any policy change. never filled before the host authors the actors identity or its wrong on arrival
    private readonly Dictionary<ulong, (string Account, PermissionRole? Role)> _assignmentCache = new();

    // THE GROUP ROSTER, AS THE HOST FETCHED IT
    // authority fills these, never the wire. empty until the first fetch lands, which is the fail-closed state -xlinka
    private readonly Dictionary<string, string> _groupRoster = new(StringComparer.Ordinal);
    private readonly HashSet<string> _groupBans = new(StringComparer.Ordinal);

    // denial and refusal messages, the engine has no logger of its own
    public Action<string>? Warn { get; set; }

    // set by ApplyMode, the per-domain ceilings read it
    public WorldMode Mode => _mode;

    // full power, not assignable, the host can't be demoted
    public PermissionRole HostRole { get; }
    // assignable roles in descending power. presets cover OTHER users objects, own objects are always fully editable
    // host assigns per access class or per user
    public PermissionRole AdminRole { get; }
    public PermissionRole BuilderRole { get; }
    public PermissionRole ModeratorRole { get; }
    public PermissionRole GuestRole { get; }
    public PermissionRole SpectatorRole { get; }
    // the hosts order, built-ins and its own roles, highest first
    public IReadOnlyList<PermissionRole> AssignableRoles => _order;

    private readonly Dictionary<PermissionAccessClass, PermissionRole> _defaultRoles = new();

    private bool _enabled = true;

    // disabling makes every Authorize() pass so only the authority can clear it and only with a known world context
    // non authority clears get ignored. re-enabling is always allowed -xlinka
    public bool Enabled
    {
        get => _enabled;
        set
        {
            // re-enabling is always allowed, it can only tighten enforcement
            if (value)
            {
                _enabled = true;
                return;
            }

            // disabling needs a known authoritative context, fail closed otherwise
            if (_world == null || _world.IsDisposed || !_world.IsAuthority)
            {
                Warn?.Invoke("Refused to disable datamodel permission enforcement: not host-authoritative.");
                return;
            }

            _enabled = false;
        }
    }

    public bool LogDeniedMutations { get; set; } = true;

    // host and admins included, no live toggle. set by ApplyMode
    // grabbables and hinges still work by the ordinary grab rules
    public bool SocialLock { get; set; }

    // for whoever FreezesWireFor holds. on, a value they send into world content stands only when the world hands it to
    // people to work, a control, a press target, a graph binding, a player, see IPermissionTarget.IsOperable. off,
    // their value writes on world content stand as before. the shape of the world is locked for them either way
    public bool StrictWorldWrites { get; set; }

    // whose remote changes go through the freeze: everyone in a frozen world, in an open one whoever the hosts own role
    // table doesnt let build, so a guest without the right cant plant nodes or parts in world content -xlinka
    public bool FreezesWireFor(IPermissionActor? actor)
        => SocialLock || (actor != null && !IsHostUser(actor) && !GetRole(actor).Allows(BuildActions, ownsTarget: false));

    private const PermissionAction BuildActions = PermissionAction.Write | PermissionAction.Create;

    public PermissionEngine(IPermissionWorldFacts world, IPermissionIdSpace ids)
    {
        _world = world ?? throw new ArgumentNullException(nameof(world));
        _ids = ids ?? throw new ArgumentNullException(nameof(ids));

        var all = PermissionAction.All;
        var view = PermissionAction.Read | PermissionAction.CollectionEnumerate;
        // person boundary, world freeze and configuration locks still limit which targets -xlinka
        var build = view | PermissionAction.Mutation;
        var moderate = view | PermissionAction.Destroy | PermissionAction.CollectionRemove
            | PermissionAction.CollectionClear;

        // a saved copy of another users unprotected item isnt an edit, a marker or seal still refuses it -xlinka
        var keep = PermissionAction.SaveCopy;

        HostRole = new PermissionRole("Host", all, all);
        AdminRole = new PermissionRole("Admin", all, all);
        BuilderRole = new PermissionRole("Builder", all, build | keep);
        ModeratorRole = new PermissionRole("Moderator", all, moderate);
        // "User" = full control of OWN objects, view only on others, can save a copy of unprotected ones
        // the normal member role, social/event set is Moderator / User / Spectator
        GuestRole = new PermissionRole("User", all, view | keep);

        // view only on foreign objects only, Event visitors default to Spectator and need a per peer rig
        // defined by the FOREIGN mask and Spawn domain ceiling which GrabSpawnerBase reads -xlinka
        SpectatorRole = new PermissionRole("Spectator", all, view);
        _builtInOrder = new[] { AdminRole, BuilderRole, ModeratorRole, GuestRole, SpectatorRole };

        _defaultRoles[PermissionAccessClass.Anonymous] = SpectatorRole;
        _defaultRoles[PermissionAccessClass.Visitor] = GuestRole;
        _defaultRoles[PermissionAccessClass.Contact] = BuilderRole;
        _defaultRoles[PermissionAccessClass.Host] = AdminRole;
        _defaultRoles[PermissionAccessClass.Group] = BuilderRole;

        foreach (var role in new[] { HostRole, AdminRole, BuilderRole, ModeratorRole, GuestRole, SpectatorRole })
            _rolesByName[role.Name] = role;

        // COMPILED DOMAIN CAPS
        // floor for a missing or nonsense config so its tight. Export stays off even for builders
        // Script covers graphs riding on a person, their avatar and what they made and wear or hold. on for every
        // role in every mode, only the host switching it off for a role stops them -xlinka
        // moderation sits with Co-host and Moderator and nobody below, Ban is Co-host only till the host says otherwise
        // the everyday switches are on for every role
        ulong every = ulong.MaxValue;
        ulong member = Bits(PermissionFeature.SeeRoles, PermissionFeature.JumpToUser, PermissionFeature.SwapAvatar,
            PermissionFeature.Grab, PermissionFeature.Walk, PermissionFeature.Fly, PermissionFeature.Teleport,
            PermissionFeature.Noclip, PermissionFeature.GrabWorld, PermissionFeature.CameraFirstPerson,
            PermissionFeature.CameraThirdPerson, PermissionFeature.CameraGroup, PermissionFeature.CameraStationary,
            PermissionFeature.CameraManual, PermissionFeature.FrameOthers);
        // sharing a screen is for everyone who takes part, a viewer only watches
        ulong sharer = member | Bit(PermissionFeature.ShareScreen);
        ulong moderator = sharer | Bits(PermissionFeature.Kick, PermissionFeature.Silence, PermissionFeature.Respawn,
            PermissionFeature.AssignRoles);
        _compiledCaps[HostRole] = new DomainCaps(true, true, true, true, true, true, features: every);
        _compiledCaps[AdminRole] = new DomainCaps(true, true, true, true, true, true, features: every);
        _compiledCaps[BuilderRole] = new DomainCaps(true, true, true, true, true, true, features: sharer);
        // self scale range per role, a host's per-role entry still overrides it. spectators keep their size
        _compiledCaps[ModeratorRole] = new DomainCaps(true, true, false, true, true, true, 0.05f, 20f, moderator);
        _compiledCaps[GuestRole] = new DomainCaps(true, true, false, false, true, true, 0.05f, 20f, sharer);
        _compiledCaps[SpectatorRole] = new DomainCaps(false, false, false, false, true, true, 1f, 1f, member);

        RebuildOrder(null);
        RebuildResolvedCaps();
    }

    // CONFIGURATION
    // null policy = empty, back to the compiled defaults, never wider -xlinka
    public void ApplyPolicy(PermissionPolicy? policy)
    {
        _assignedByMachine.Clear();
        _assignedByAccount.Clear();
        _toggles.Clear();
        _assignmentCache.Clear();
        _defaultJoinerRole = null;

        // the order first, assignments and caps naming a host made role resolve against it
        RebuildOrder(policy);

        if (policy != null)
        {
            foreach (var assignment in policy.Assignments)
            {
                if (assignment == null || !TryResolveAssignableRole(assignment.RoleName, out var role))
                    continue;

                // a row made for an account is that accounts alone, the machine only keys a row with no account
                if (!string.IsNullOrEmpty(assignment.AccountKey))
                    _assignedByAccount[assignment.AccountKey!] = role;
                else if (!string.IsNullOrEmpty(assignment.MachineKey))
                    _assignedByMachine[assignment.MachineKey!] = role;
            }

            foreach (var cap in policy.Caps)
            {
                if (cap == null || string.IsNullOrEmpty(cap.RoleName) || !_rolesByName.ContainsKey(cap.RoleName!))
                    continue;
                _toggles[cap.RoleName!] = new[] { cap.Spawn, cap.SaveCopy, cap.Export, cap.ToolUse, cap.Touch, cap.Script };
            }

            // a default naming an unknown or non assignable role gets binned, the modes per access class default stands
            if (TryResolveAssignableRole(policy.DefaultJoinerRole, out var joinerRole))
                _defaultJoinerRole = joinerRole;
        }

        RebuildResolvedCaps(policy);
    }

    private bool TryResolveAssignableRole(string? name, out PermissionRole role)
    {
        role = GuestRole;
        if (string.IsNullOrWhiteSpace(name) || !_rolesByName.TryGetValue(name!, out var found))
            return false;

        if (ReferenceEquals(found, HostRole))
            return false;

        role = found;
        return true;
    }

    // a list missing a built-in puts it back in front of the first built-in that follows it, so a broken save never
    // drops Co-host to the bottom. ids are unique, Host is never in it -xlinka
    private void RebuildOrder(PermissionPolicy? policy)
    {
        _order.Clear();
        foreach (var builtIn in _builtInOrder)
            builtIn.Label = string.Empty;

        var keep = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        if (policy != null)
        {
            foreach (var definition in policy.Roles)
            {
                string? id = definition?.Id?.Trim();
                if (definition == null || string.IsNullOrEmpty(id) || string.Equals(id, HostRole.Name, StringComparison.OrdinalIgnoreCase))
                    continue;

                PermissionRole role;
                if (BuiltIn(id) is { } builtIn)
                {
                    role = builtIn;
                }
                else
                {
                    var actsLike = BuiltIn(definition.ActsLike) ?? GuestRole;
                    if (!_customRoles.TryGetValue(id!, out role!))
                    {
                        role = new PermissionRole(id!, actsLike.AllowedOwnActions, actsLike.AllowedForeignActions);
                        _customRoles[id!] = role;
                    }
                    role.ActsLike = actsLike;
                    role.AllowedOwnActions = actsLike.AllowedOwnActions;
                    role.AllowedForeignActions = actsLike.AllowedForeignActions;
                    keep.Add(id!);
                }
                if (_order.Contains(role))
                    continue;
                role.Label = definition.Label?.Trim() ?? string.Empty;
                _order.Add(role);
            }
        }

        for (int i = 0; i < _builtInOrder.Length; i++)
        {
            var builtIn = _builtInOrder[i];
            if (_order.Contains(builtIn))
                continue;
            int at = _order.Count;
            for (int next = i + 1; next < _builtInOrder.Length; next++)
            {
                int found = _order.IndexOf(_builtInOrder[next]);
                if (found >= 0)
                {
                    at = found;
                    break;
                }
            }
            _order.Insert(at, builtIn);
        }

        var gone = new List<string>();
        foreach (var pair in _customRoles)
        {
            if (!keep.Contains(pair.Key))
                gone.Add(pair.Key);
        }
        foreach (var id in gone)
        {
            var removed = _customRoles[id];
            _customRoles.Remove(id);
            _rolesByName.Remove(id);
            // a session override or arrival role naming it would keep a role nobody can see, back to the defaults
            var holders = new List<ulong>();
            foreach (var pair in _userRoles)
            {
                if (ReferenceEquals(pair.Value, removed))
                    holders.Add(pair.Key);
            }
            foreach (var holder in holders)
                _userRoles.Remove(holder);
            foreach (var accessClass in new List<PermissionAccessClass>(_defaultRoles.Keys))
            {
                if (ReferenceEquals(_defaultRoles[accessClass], removed))
                    _defaultRoles[accessClass] = SeedRoleFor(_mode, accessClass);
            }
        }
        foreach (var pair in _customRoles)
            _rolesByName[pair.Key] = pair.Value;

        HostRole.Rank = int.MaxValue;
        var frozen = new List<PermissionRole>(_order.Count);
        for (int i = 0; i < _order.Count; i++)
        {
            var role = _order[i];
            role.Rank = _order.Count - i;
            if (OfferedWhenFrozen(role))
                frozen.Add(role);
        }
        _frozenOrder = frozen.ToArray();
    }

    // assignable built-ins only, Host never
    private PermissionRole? BuiltIn(string? name)
    {
        if (string.IsNullOrWhiteSpace(name))
            return null;
        foreach (var role in _builtInOrder)
        {
            if (string.Equals(role.Name, name!.Trim(), StringComparison.OrdinalIgnoreCase))
                return role;
        }
        return null;
    }

    private bool OfferedWhenFrozen(PermissionRole role)
        => ReferenceEquals(role.ActsLike, ModeratorRole) || ReferenceEquals(role.ActsLike, GuestRole)
            || ReferenceEquals(role.ActsLike, SpectatorRole);

    public bool IsBuiltIn(string? name)
        => string.Equals(name, HostRole.Name, StringComparison.OrdinalIgnoreCase) || BuiltIn(name) != null;

    private void RebuildResolvedCaps(PermissionPolicy? policy = null)
    {
        _resolvedCaps.Clear();
        foreach (var pair in _compiledCaps)
            _resolvedCaps[pair.Key] = pair.Value;
        // a host made role starts from the role it acts like
        foreach (var custom in _customRoles.Values)
            _resolvedCaps[custom] = _compiledCaps.TryGetValue(custom.ActsLike, out var start) ? start : default;

        if (policy == null)
            return;

        foreach (var cap in policy.Caps)
        {
            if (cap == null || string.IsNullOrEmpty(cap.RoleName)
                || !_rolesByName.TryGetValue(cap.RoleName!, out var role)
                || !_resolvedCaps.TryGetValue(role, out var current))
                continue;

            _resolvedCaps[role] = current.With(cap);
        }
    }

    private DomainCaps CapsFor(PermissionRole role)
        => _resolvedCaps.TryGetValue(role, out var caps) ? caps : default;


    private PermissionToggle ToggleFor(PermissionRole role, PermissionDomain domain)
        => _toggles.TryGetValue(role.Name, out var set) && (int)domain < set.Length
            ? set[(int)domain]
            : PermissionToggle.Inherit;

    // mode whose ceilings apply. SocialLock can be set on its own not just by the mode preset
    // so a hand set lock drops the domain ceilings too and tools dont stay live in a frozen world -xlinka
    private WorldMode EffectiveMode => SocialLock && _mode == WorldMode.Builder ? WorldMode.Social : _mode;

    // THE one place the mode floor lands for domains. role cap and host toggle resolve first and the ceiling goes on
    // after
    // so a toggle can only restrict below it. binds every role host included, on purpose -xlinka
    public bool AllowsDomain(IPermissionActor? actor, PermissionDomain domain)
        => AllowsDomainFor(GetRole(actor), domain);

    public bool AllowsDomainFor(PermissionRole role, PermissionDomain domain)
    {
        if (!Enabled)
            return true;

        bool allowed = CapsFor(role).Allows(domain);
        return allowed && WorldModePolicy.ModeAllows(EffectiveMode, domain);
    }

    // bounds at or below zero are inactive, that's an unset config
    public float ClampScale(IPermissionActor? actor, float requested)
    {
        if (!Enabled)
            return requested;

        var caps = CapsFor(GetRole(actor));
        if (caps.MinScale > 0f && requested < caps.MinScale)
            return caps.MinScale;
        if (caps.MaxScale > 0f && requested > caps.MaxScale)
            return caps.MaxScale;
        return requested;
    }

    public bool TryGetScaleBounds(IPermissionActor? actor, out float min, out float max)
    {
        var caps = CapsFor(GetRole(actor));
        min = caps.MinScale;
        max = caps.MaxScale;
        return min > 0f || max > 0f;
    }

    // PER ROLE FEATURES
    // never opened by turning enforcement off, a switched off gate must not hand a guest the kick -xlinka
    public bool AllowsFeature(IPermissionActor? actor, PermissionFeature feature)
        => AllowsFeatureFor(GetRole(actor), feature);

    public bool AllowsFeatureFor(PermissionRole role, PermissionFeature feature)
        => role != null && CapsFor(role).Has(feature) && WorldModePolicy.ModeAllowsFeature(EffectiveMode, feature);

    // the role switch alone, for a screen showing the hosts choice under a mode that overrules it
    public bool RoleHasFeature(PermissionRole role, PermissionFeature feature)
        => role != null && CapsFor(role).Has(feature);

    // zero = no ceiling
    public int VoiceCeilingFor(IPermissionActor? actor) => CapsFor(GetRole(actor)).VoiceCeiling;

    public int VoiceCeilingOf(PermissionRole role) => role == null ? 0 : CapsFor(role).VoiceCeiling;

    public IReadOnlyList<string>? ToolsOf(PermissionRole role) => role == null ? null : CapsFor(role).Tools;

    // Use tools is the ToolUse domain, this is the roles own list on top. no list = any tool
    public bool AllowsTool(IPermissionActor? actor, string? toolKind)
    {
        var tools = CapsFor(GetRole(actor)).Tools;
        if (tools == null)
            return true;
        if (string.IsNullOrEmpty(toolKind))
            return false;
        foreach (var listed in tools)
        {
            if (string.Equals(listed, toolKind, StringComparison.Ordinal))
                return true;
        }
        return false;
    }

    // equal ranks reach each other, the host is above everyone and nobody reaches the host
    public bool Reaches(PermissionRole actor, PermissionRole target)
        => actor != null && target != null && !ReferenceEquals(target, HostRole)
            && (ReferenceEquals(actor, HostRole) || actor.Rank >= target.Rank);

    public PermissionRole GetDefaultRole(PermissionAccessClass accessClass)
        => _defaultRoles.TryGetValue(accessClass, out var role) ? role : GuestRole;

    public void SetDefaultRole(PermissionAccessClass accessClass, PermissionRole role)
    {
        if (role != null)
            _defaultRoles[accessClass] = role;
    }

    // GROUP ROSTER
    // whole snapshot replace. a failed fetch must NOT call this, the previous roster stands
    public void SetGroupRoster(IReadOnlyDictionary<string, string>? members, IReadOnlyCollection<string>? bans)
    {
        _groupRoster.Clear();
        _groupBans.Clear();

        if (members != null)
        {
            foreach (var pair in members)
            {
                if (!string.IsNullOrEmpty(pair.Key))
                    _groupRoster[pair.Key] = pair.Value ?? string.Empty;
            }
        }

        if (bans != null)
        {
            foreach (var account in bans)
            {
                if (!string.IsNullOrEmpty(account))
                    _groupBans.Add(account);
            }
        }
    }

    public bool IsGroupMember(string? accountKey)
        => !string.IsNullOrEmpty(accountKey) && _groupRoster.ContainsKey(accountKey!);

    public bool IsGroupBanned(string? accountKey)
        => !string.IsNullOrEmpty(accountKey) && _groupBans.Contains(accountKey!);

    // group rung for this account or empty. these are the group services names Owner, Admin, Moderator, Builder,
    // Member
    // not engine roles, mapped to a world role in exactly one place below
    public string GroupRoleOf(string? accountKey)
        => !string.IsNullOrEmpty(accountKey) && _groupRoster.TryGetValue(accountKey!, out var role)
            ? role
            : string.Empty;

    public int GroupRosterCount => _groupRoster.Count;

    public int GroupBanCount => _groupBans.Count;

    // top three of the group services five rungs compared by name. an unknown rung isnt a moderator, the safe way to be wrong
    public static bool IsGroupModeratorRank(string? groupRole)
        => string.Equals(groupRole, "Moderator", StringComparison.OrdinalIgnoreCase)
            || string.Equals(groupRole, "Admin", StringComparison.OrdinalIgnoreCase)
            || string.Equals(groupRole, "Owner", StringComparison.OrdinalIgnoreCase);

    public int UserOverrideCount => _userRoles.Count;

    // persisted assignments in the current policy, counted by identity key
    public int AssignmentCount => _assignedByAccount.Count + _assignedByMachine.Count;

    public void ClearUserOverrides()
    {
        _userRoles.Clear();
        _assignmentCache.Clear();
    }

    public IDisposable EnterActor(IPermissionActor? actor) => new Scope(actor, systemBypass: false);

    // Pair each SetActor with Restore using its returned mark, innermost first. A value type avoids allocations in script calls. - xlinka
    public readonly struct ActorMark
    {
        internal readonly IPermissionActor? Actor;
        internal readonly IPermissionTarget? OwnUpkeep;
        internal readonly PermissionEngine? OwnUpkeepEngine;
        internal readonly int Bypass;

        internal ActorMark(IPermissionActor? actor, int bypass)
        {
            Actor = actor;
            Bypass = bypass;
            OwnUpkeep = s_ownUpkeep;
            OwnUpkeepEngine = s_ownUpkeepEngine;
        }
    }

    public static ActorMark SetActor(IPermissionActor? actor)
    {
        var mark = new ActorMark(s_currentActor, s_systemBypassDepth);
        s_currentActor = actor;
        s_ownUpkeep = null;
        s_ownUpkeepEngine = null;
        return mark;
    }

    public static void Restore(in ActorMark mark)
    {
        s_currentActor = mark.Actor;
        s_systemBypassDepth = mark.Bypass;
        s_ownUpkeep = mark.OwnUpkeep;
        s_ownUpkeepEngine = mark.OwnUpkeepEngine;
    }

    // true when this thread already acts as that actor with no scope open that lifts the gate
    public static bool IsActingAs(IPermissionActor? actor)
        => ReferenceEquals(s_currentActor, actor) && s_systemBypassDepth == 0 && s_authoredContentDepth == 0 && s_upkeepSource == null
            && s_worldControlDepth == 0 && s_controlPresser == null && s_ownUpkeep == null;

    // null outside an actor scope. for callers that judge by the actors account themselves, like an item seal, not a
    // permission decision
    public static IPermissionActor? CurrentActor => s_currentActor;

    // a saved control can act as its maker but protection still checks who pressed it - xlinka
    public static IPermissionActor? CurrentControlUserFor(IPermissionWorldFacts? world)
        => world != null && ReferenceEquals(s_controlEngine?._world, world) ? s_controlUser : null;

    // a value type since IK and bone scopes open every frame. restores the prior actor and depth, a default scope
    // does nothing - xlinka
    public readonly struct BypassScope : IDisposable
    {
        private readonly IPermissionActor? _previousActor;
        private readonly int _previousDepth;
        private readonly bool _open;

        internal BypassScope(IPermissionActor? previousActor, int previousDepth)
        {
            _previousActor = previousActor;
            _previousDepth = previousDepth;
            _open = true;
        }

        public void Dispose()
        {
            if (!_open)
                return;
            s_currentActor = _previousActor;
            s_systemBypassDepth = _previousDepth;
        }
    }

    public BypassScope EnterSystemBypass()
    {
        var scope = new BypassScope(s_currentActor, s_systemBypassDepth);
        s_systemBypassDepth++;
        return scope;
    }

    // source and target both authority authored, a visitors spawned control opens nothing
    // authority only, mutations and reads only, dynamic extent of the using block
    // authored controls use this not the full bypass -xlinka
    public IDisposable EnterAuthoredContentScope(IPermissionTarget? source)
    {
        if (!_world.IsAuthority || _world.IsDisposed || !IsAuthorityAuthored(source))
            return s_inertScope;

        return new AuthoredContentScope(armed: true);
    }

    // never peers, the host cant split that from real writes. skips person boundary only, role and freeze still apply
    // source = own slot or below only so an inspector on an avatar refreshes rows, never the avatar -xlinka
    public UpkeepScope EnterUpkeepScope(IPermissionTarget? source)
    {
        if (source == null || !_world.IsAuthority || _world.IsDisposed)
            return default;
        var scope = new UpkeepScope(s_upkeepSource);
        s_upkeepSource = source;
        return scope;
    }

    public readonly struct UpkeepScope : IDisposable
    {
        private readonly IPermissionTarget? _previous;
        private readonly bool _open;

        internal UpkeepScope(IPermissionTarget? previous)
        {
            _previous = previous;
            _open = true;
        }

        public void Dispose()
        {
            if (_open)
                s_upkeepSource = _previous;
        }
    }

    // local host upkeep with no actor or control may maintain world authored parts of a components own object,
    // ordinary upkeep never touches user content, other objects or slot placement
    // IsHostKept fields also allow a direct Write on a world or host authored keeper, and that narrow branch doesnt
    // need the object unheld
    // null clears upkeep, actor and control scopes clear it and use their own permissions - xlinka
    public OwnUpkeepScope EnterOwnUpkeep(IPermissionTarget? component)
    {
        var scope = new OwnUpkeepScope(s_ownUpkeep, s_ownUpkeepEngine);
        s_ownUpkeep = component;
        s_ownUpkeepEngine = component != null ? this : null;
        return scope;
    }

    // a pass running many components one after another saves the keeper once and hands each its turn, two thread
    // local writes a component not a scope each. the scope this returns puts back what was there before the pass -xlinka
    public OwnUpkeepScope EnterOwnUpkeepPass() => new OwnUpkeepScope(s_ownUpkeep, s_ownUpkeepEngine);

    public void KeepOwnUpkeep(IPermissionTarget? component)
    {
        s_ownUpkeep = component;
        s_ownUpkeepEngine = component != null ? this : null;
    }

    public readonly struct OwnUpkeepScope : IDisposable
    {
        private readonly IPermissionTarget? _previous;
        private readonly PermissionEngine? _previousEngine;
        private readonly bool _open;

        internal OwnUpkeepScope(IPermissionTarget? previous, PermissionEngine? previousEngine)
        {
            _previous = previous;
            _previousEngine = previousEngine;
            _open = true;
        }

        public void Dispose()
        {
            if (!_open)
                return;
            s_ownUpkeep = _previous;
            s_ownUpkeepEngine = _previousEngine;
        }
    }

    private bool IsOwnUpkeep(in PermissionRequest request, IPermissionWorldFacts world)
    {
        if (s_ownUpkeep is not { } keeper || !ReferenceEquals(s_ownUpkeepEngine, this) || request.IsNetwork
            || request.Actor != null || s_currentActor != null || s_controlInUse != null || s_controlPresser != null || s_worldControlDepth > 0)
            return false;
        // a guests copy of a world part only writes what the host would take from it, nothing gets sent to be refused
        if (!world.IsAuthority)
            return world.LocalActor is { } here && IsWorldUpkeep(in request, keeper, world, host: false)
                && PassesFrozenWire(in request, here, world);
        // a value the host keeps for everyone, written straight onto the keeper by its own pass, a plain write and
        // nothing more. only on what the world or the host made, one in someones hands still needs its count. a guests
        // own link is filled from their own machine, the hosts view of its other sessions is none of their business -xlinka
        if (request.Member is { IsHostKept: true } && request.Action == PermissionAction.Write && ReferenceEquals(request.Parent, keeper)
            && (IsAuthorityAuthored(keeper) || (world.LocalActor is { } host && OwnsId(host, keeper.Id))))
            return true;
        if ((request.Action & ~(PermissionAction.Mutation | PermissionAction.Read | PermissionAction.CollectionEnumerate)) != 0)
            return false;
        // own object only and world made only, nothing moved in or out of it
        var reached = request.Target ?? request.Parent;
        if (reached == null)
            return false;
        if (!reached.IsSlotPlacement && reached.IsOwnPartOf(keeper) && IsAuthorityAuthored(keeper) && !BelongsToAUser(keeper)
            && IsAuthorityAuthored(reached) && !BelongsToAUser(reached))
            return true;
        return IsWorldUpkeep(in request, keeper, world, host: true);
    }

    // where the world is locked for this machines person, the worlds own parts still keep the worlds content, a list
    // building its rows, a variable passing its value on, a tally counting. a person cant add a part there so any world
    // made keeper is the world makers. on the host that is the world itself, shape included. on a guest only values,
    // which go out and get judged on the host like any other remote write -xlinka
    private bool IsWorldUpkeep(in PermissionRequest request, IPermissionTarget keeper, IPermissionWorldFacts world, bool host)
    {
        if (!FreezesWireFor(world.LocalActor) || !IsAuthorityAuthored(keeper) || BelongsToAUser(keeper))
            return false;
        if (host ? (request.Action & ~(PermissionAction.Mutation | PermissionAction.Read | PermissionAction.CollectionEnumerate)) != 0
                : !IsValueWrite(in request))
            return false;
        var reached = request.Target ?? request.Parent;
        if (reached == null || !IsAuthorityAuthored(reached) || BelongsToAUser(reached))
            return false;
        // a removal names what it takes by key, that has to be the worlds too
        if ((request.Action & RemovalActions) != 0 && _ids.TryGetElementId(request.Key, out var keyId))
        {
            var removed = world.FindTarget(keyId);
            return removed != null ? IsAuthorityAuthored(removed) && !BelongsToAUser(removed) : _ids.IsAuthority(keyId);
        }
        return true;
    }

    // authority upkeep scope open over shared UI this element is part of
    private bool InUpkeepOf(IPermissionTarget? reached)
        => s_upkeepSource is { } source && reached != null && _world.IsAuthority && reached.IsInside(source);

    // saved world controls can use world authority over world content for touch authorized users, frozen worlds
    // included, the extra scope only opens when ordinary rights arent already enough
    // saved user controls act as their present author, unsaved ones or ones whose author left act as the presser. the
    // pressers person boundary check always stays, the authors body and held items included
    // the scope belongs to this world, read Refusal before disposing. usable means the caller says the element takes
    // input and is writable right now - xlinka
    public ControlUseScope EnterControlUse(IPermissionTarget? control, IPermissionActor? user, IPermissionActor? author, bool saved,
        bool usable = false, IPermissionActor? inputUser = null)
    {
        var scope = new ControlUseScope(keepsRefusal: false);
        s_currentActor = user;
        s_controlEngine = this;
        s_controlUser = inputUser ?? user ?? _world.LocalActor;
        // an unsaved panel already keeps its own hover state in UnderFreePanel and shows no refusals
        s_controlInUse = saved ? control : null;
        s_controlTouched = usable ? control : null;
        s_controlPresser = null;
        s_worldControlDepth = 0;
        s_controlRefusal = ControlRefusal.None;
        // no user given, judge this machines own user
        var judged = user ?? _world.LocalActor;
        if (control == null || judged == null || !saved || !Enabled || _world.IsDisposed || judged.IsWorldContent)
            return scope;

        if (IsAuthorityAuthored(control))
        {
            if (AllowsDomain(judged, PermissionDomain.Touch)
                && (SocialLock || !GetRole(judged).Allows(PermissionAction.Mutation, ownsTarget: false)))
                s_worldControlDepth = 1;
            return scope;
        }

        if (author != null && author.Id != judged.Id && !author.IsWorldContent)
        {
            s_currentActor = author;
            s_controlPresser = judged;
        }
        return scope;
    }

    // parts of a control its maker didnt make, a receiver another user put on its slot or a script, run as the user
    // only. undone on dispose
    public static ControlUseScope PauseControlUse()
    {
        var scope = new ControlUseScope(keepsRefusal: true);
        if (s_controlUser != null)
            s_currentActor = s_controlUser;
        s_controlPresser = null;
        s_worldControlDepth = 0;
        return scope;
    }

    public readonly struct ControlUseScope : IDisposable
    {
        private readonly IPermissionActor? _actor;
        private readonly PermissionEngine? _engine;
        private readonly IPermissionTarget? _control;
        private readonly IPermissionTarget? _touched;
        private readonly IPermissionActor? _presser;
        private readonly IPermissionActor? _user;
        private readonly int _worldDepth;
        private readonly ControlRefusal _refusal;
        private readonly IPermissionTarget? _ownUpkeep;
        private readonly PermissionEngine? _ownUpkeepEngine;
        private readonly bool _keepsRefusal;
        private readonly bool _open;

        // a control in use counts as a user acting, the keeper of a pass around it is cleared for its extent
        internal ControlUseScope(bool keepsRefusal)
        {
            _actor = s_currentActor;
            _engine = s_controlEngine;
            _control = s_controlInUse;
            _touched = s_controlTouched;
            _presser = s_controlPresser;
            _user = s_controlUser;
            _worldDepth = s_worldControlDepth;
            _refusal = s_controlRefusal;
            _ownUpkeep = s_ownUpkeep;
            _ownUpkeepEngine = s_ownUpkeepEngine;
            _keepsRefusal = keepsRefusal;
            _open = true;
            s_ownUpkeep = null;
            s_ownUpkeepEngine = null;
        }

        // the first write this control was refused, while the scope is open
        public ControlRefusal Refusal => _open ? s_controlRefusal : ControlRefusal.None;

        public void Dispose()
        {
            if (!_open)
                return;
            s_currentActor = _actor;
            s_controlEngine = _engine;
            s_controlInUse = _control;
            s_controlTouched = _touched;
            s_controlPresser = _presser;
            s_controlUser = _user;
            s_worldControlDepth = _worldDepth;
            s_ownUpkeep = _ownUpkeep;
            s_ownUpkeepEngine = _ownUpkeepEngine;
            if (!_keepsRefusal || _refusal != ControlRefusal.None)
                s_controlRefusal = _refusal;
        }
    }

    private bool UsingControlHere => s_controlInUse != null && ReferenceEquals(s_controlEngine, this);

    private bool InControlInUse(IPermissionTarget? reached)
        => UsingControlHere && reached != null && reached.IsInside(s_controlInUse!);

    // what a world control in use reaches is the worlds own, minted by the authority. a removal names it by key
    // and a destroy has taken the slot out of the id table before the registrys last step, which only has the id, ffs
    private bool ReachesWorldContent(in PermissionRequest request, IPermissionWorldFacts world)
    {
        var reached = request.Target ?? request.Parent;
        if ((request.Action & PermissionAction.CollectionRemove) != 0 && _ids.TryGetElementId(request.Key, out var keyId))
        {
            reached = world.FindTarget(keyId);
            if (reached == null)
                return _ids.IsAuthority(keyId);
        }
        return IsAuthorityAuthored(reached);
    }

    // script runtime refuses to start a call inside one or the script gets the scopes rights not its authors
    public static bool IsGateOpenOnThisThread => s_systemBypassDepth > 0 || s_authoredContentDepth > 0 || s_upkeepSource != null
        || s_worldControlDepth > 0 || s_controlPresser != null;

    // engine work only, authored content, upkeep and controls get judged like anyone else
    public static bool InSystemBypass => s_systemBypassDepth > 0;

    // authority mints user roots, so authority-authored alone doesn't make it the world's
    private static bool BelongsToAUser(IPermissionTarget? target)
    {
        for (int depth = 0; target != null && depth < 8; depth++)
        {
            if (target.StructuralOwner != null)
                return true;
            target = target.OwnershipParent;
        }
        return false;
    }

    // minted by the authority, walks the ownership chain like OwnsIdStrong. a users object never passes wherever its parented
    private bool IsAuthorityAuthored(IPermissionTarget? target)
    {
        for (int depth = 0; target != null && depth < 8; depth++)
        {
            if (_ids.IsAuthority(target.Id))
                return true;
            if (!_ids.IsNull(target.Id) && _ids.IsValidOwnerByte(_ids.OwnerByte(target.Id)))
                return false;
            target = target.OwnershipParent;
        }
        return false;
    }

    // what consent opens to a graph. create, move and remove under a user stay that users, whoevers graph asks
    private const PermissionAction GraphValueWrites = PermissionAction.Write | PermissionAction.ReferenceWrite | PermissionAction.CollectionSet;

    private const PermissionAction OwnObjectActions = PermissionAction.Read | PermissionAction.CollectionEnumerate
        | PermissionAction.Write | PermissionAction.ReferenceWrite | PermissionAction.Create
        | PermissionAction.CollectionAdd | PermissionAction.CollectionInsert | PermissionAction.CollectionSet;

    // graph inside something a user wears or holds that isnt theirs, the host maintains its parts. the users own
    // stuff only changes on their machine
    private bool InOwnWornObject(IPermissionActor actor, IPermissionTarget? reached, PermissionAction action)
    {
        if (reached == null || (action & ~OwnObjectActions) != 0 || actor.ScriptHome is not { } home)
            return false;
        var root = home.SharedObjectRoot(reached);
        if (root == null || root.StructuralOwner is not { } wearer || ReferenceEquals(root, wearer.RootElement)
            || OwnsIdStrong(wearer, root))
            return false;
        if (ReferenceEquals(reached, root) || ReferenceEquals(reached.OwnershipParent, root))
            return false;
        return !reached.IsWearerMachinery;
    }

    public void AddRule(IPermissionRule rule)
    {
        if (rule == null)
        {
            throw new ArgumentNullException(nameof(rule));
        }

        _rules.Add(rule);
    }

    public bool RemoveRule(IPermissionRule rule) => _rules.Remove(rule);

    public void ClearRules() => _rules.Clear();

    public void SetUserRole(IPermissionActor user, PermissionRole role)
    {
        if (user == null)
        {
            throw new ArgumentNullException(nameof(user));
        }
        if (role == null)
        {
            throw new ArgumentNullException(nameof(role));
        }

        _userRoles[user.Id] = role;
        _assignmentCache.Remove(user.Id);
    }

    public void ClearUserRole(IPermissionActor user)
    {
        if (user != null)
        {
            _userRoles.Remove(user.Id);
            _assignmentCache.Remove(user.Id);
        }
    }

    public PermissionRole GetRole(IPermissionActor? user)
    {
        if (user == null)
        {
            return GetDefaultRole(PermissionAccessClass.Anonymous);
        }

        if (IsHostUser(user))
        {
            return HostRole;
        }

        // order is explicit assignment, this sessions host override or the persisted one matching the users identity
        // then the hosts joiner default, then the modes per access class default
        if (TryGetAssignedRole(user, out var assigned))
            return assigned;

        if (TryGetGroupModeratorRole(user, out var groupModerator))
            return groupModerator;

        return _defaultJoinerRole ?? GetDefaultRole(GetAccessClass(user));
    }

    private bool TryGetGroupModeratorRole(IPermissionActor user, out PermissionRole role)
    {
        role = ModeratorRole;
        if (_mode != WorldMode.Event || _groupRoster.Count == 0)
            return false;
        return IsGroupModeratorRank(GroupRoleOf(user.AccountKey));
    }

    // EXPLICIT assignment only, no default fallback. GetAccessClass is built on this, a default reading the class
    // would loop, ffs
    private bool TryGetAssignedRole(IPermissionActor user, out PermissionRole role)
    {
        // live host override outranks the persisted assignment on purpose so a live role change isnt undone by the file
        if (_userRoles.TryGetValue(user.Id, out role!))
            return true;

        var account = user.AccountKey;
        var machine = user.MachineKey;

        // kept with the account it was read for, a sign in mid session reads again
        if (_assignmentCache.TryGetValue(user.Id, out var cached)
            && string.Equals(cached.Account, account ?? string.Empty, StringComparison.Ordinal))
        {
            role = cached.Role!;
            return cached.Role != null;
        }

        // an account goes by its own row only, the machine is for someone with no account, so two accounts on one
        // machine never borrow each others role -xlinka
        PermissionRole? found = null;
        if (!string.IsNullOrEmpty(account))
        {
            if (_assignedByAccount.TryGetValue(account!, out var byAccount))
                found = byAccount;
        }
        else if (!string.IsNullOrEmpty(machine) && _assignedByMachine.TryGetValue(machine!, out var byMachine))
        {
            found = byMachine;
        }

        // cache only once the host authored an identity or a no-assignment from before MachineID syncs sticks all
        // session -xlinka
        if (!string.IsNullOrEmpty(machine))
            _assignmentCache[user.Id] = (account ?? string.Empty, found);

        role = found!;
        return found != null;
    }

    // Group only from the HOST's roster fetch keyed on the host authored account id, client input reaches neither
    // empty roster before the first fetch = Visitor, which refuses -xlinka
    public PermissionAccessClass GetAccessClass(IPermissionActor? user)
    {
        if (user == null)
        {
            return PermissionAccessClass.Anonymous;
        }

        if (IsHostUser(user))
        {
            return PermissionAccessClass.Host;
        }

        if (TryGetAssignedRole(user, out var role))
        {
            return AccessClassOf(role);
        }

        if (IsGroupMember(user.AccountKey))
        {
            return PermissionAccessClass.Group;
        }

        return PermissionAccessClass.Visitor;
    }

    public PermissionAccessClass AccessClassOf(PermissionRole role)
    {
        if (ReferenceEquals(role, HostRole))
            return PermissionAccessClass.Host;
        var kind = role?.ActsLike;
        if (ReferenceEquals(kind, AdminRole))
            return PermissionAccessClass.Host;
        if (ReferenceEquals(kind, BuilderRole) || ReferenceEquals(kind, ModeratorRole))
            return PermissionAccessClass.Contact;
        if (ReferenceEquals(kind, SpectatorRole))
            return PermissionAccessClass.Anonymous;
        return PermissionAccessClass.Visitor;
    }

    public PermissionRole? FindRole(string? name)
        => !string.IsNullOrWhiteSpace(name) && _rolesByName.TryGetValue(name!, out var role) ? role : null;

    public IReadOnlyList<PermissionRole> AssignableRolesFor(WorldMode mode)
    {
        // Social and Event are view/interact only, roles acting like Moderator User Spectator, no Builder/Admin
        if (mode == WorldMode.Social || mode == WorldMode.Event)
            return _frozenOrder;

        return _order;
    }

    // a new access class must go here or it fucking silently inherits Visitors role
    // rows the host cleared read this table too so each returns to exactly the modes role -xlinka
    public PermissionRole SeedRoleFor(WorldMode mode, PermissionAccessClass accessClass)
    {
        if (accessClass == PermissionAccessClass.Host)
            return AdminRole;
        if (accessClass == PermissionAccessClass.Anonymous)
            return SpectatorRole;

        return mode switch
        {
            WorldMode.Social => GuestRole,
            // strictest, view and interact only, no spawning even your own items
            WorldMode.Event => SpectatorRole,
            _ => BuilderRole
        };
    }

    // lock floor plus default role per access class, baked at host time. the floor comes from WorldModePolicy so it's
    // defined in one place
    public void ApplyMode(WorldMode mode)
    {
        _mode = mode;
        SocialLock = WorldModePolicy.SocialLockFloor(mode);

        SetDefaultRole(PermissionAccessClass.Anonymous, SeedRoleFor(mode, PermissionAccessClass.Anonymous));
        SetDefaultRole(PermissionAccessClass.Visitor, SeedRoleFor(mode, PermissionAccessClass.Visitor));
        SetDefaultRole(PermissionAccessClass.Contact, SeedRoleFor(mode, PermissionAccessClass.Contact));
        SetDefaultRole(PermissionAccessClass.Group, SeedRoleFor(mode, PermissionAccessClass.Group));
    }

    // reads and enumeration need no actor or role, render hooks read synced lists on threads with no actor context
    // or a guests hook throws "no actor for datamodel mutation" every bloody frame
    // Read/Enumerate only, Replicate/Serialize and real mutations still go through ownership -xlinka
    public const PermissionAction ReadOnlyActions = PermissionAction.Read | PermissionAction.CollectionEnumerate;

    // granted on every path so a caller holding only these doesn't need to build a request at all
    public static bool OnlyReads(PermissionAction action) => (action & ~ReadOnlyActions) == 0;

    public bool Authorize(in PermissionRequest request, out string? reason)
    {
        reason = null;
        if (!Enabled)
        {
            return true;
        }

        var world = request.World ?? _world;
        if (world.IsDisposed || !world.IsRunning)
        {
            return true;
        }

        if (s_systemBypassDepth > 0 || IsSystemMutation(request))
        {
            return true;
        }

        if (request.IsNetwork && !world.IsAuthority)
        {
            return true;
        }

        if (OnlyReads(request.Action))
        {
            return true;
        }

        if (s_ownUpkeep != null && IsOwnUpkeep(in request, world))
        {
            return true;
        }

        var actor = request.IsNetwork
            ? request.Actor
            : request.Actor ?? s_currentActor ?? world.LocalActor;
        if (actor == null)
        {
            reason = "no actor for datamodel mutation";
            return Deny(request, reason);
        }

        foreach (var rule in _rules)
        {
            var result = rule.Evaluate(request, actor, out var ruleReason);
            if (result == PermissionResult.Allow)
            {
                return true;
            }
            if (result == PermissionResult.Deny)
            {
                reason = ruleReason ?? "denied by datamodel permission rule";
                return Deny(request, reason);
            }
        }

        // a marker naming an owner travels with every copy and the copys byte is the copiers. only the named owner
        // and the host can change, disable or remove it
        // judged where the change is made and again on the host, a modified game skips its own check and the host
        // knows the senders account and machine for itself -xlinka
        if ((request.Action & PermissionAction.Mutation) != 0
            && NamedMarkerTouched(in request, world) is { } named && !IsKeyOf(actor, named.OwnerKey) && !IsHostUser(actor))
        {
            reason = "this protection belongs to whoever it names; only they or the host can change or remove it";
            return Deny(request, reason);
        }

        // graphs run on every machine, have no author and write what they reach. the only wall is a users body and
        // what they hold
        // changed on their own machine or on the host for a held item that isnt theirs
        // above the freeze on purpose. no copy or export
        // one exception, a value write not at root level under a user who consented to the local user, by a graph
        // wholly the local users own
        // it continues as the local user, hand, root, role and freeze included. the host sees that users write and
        // checks the same consent, a world graph never gets here -xlinka
        // a graph a persons game made a node of, on world content or someone elses loose thing, gets what that person
        // gets from the wire wherever the world is locked for them, a frozen world or no build right: values the world
        // hands out and loose props, never its shape. otherwise anyone could carry a graph in and have every machine,
        // the host included, change the world for them. a copy a world spawner made on a guests press is the guests too,
        // its bindings to the worlds own values are what the world handed out -xlinka
        if (actor.IsWorldContent && actor.IsPersonMade && (request.Action & PermissionAction.Mutation) != 0
            && PersonReached(in request, world, out _, out _) == null)
        {
            var maker = actor.Maker;
            if (maker != null ? FreezesWireFor(maker) : SocialLock)
            {
                if (PassesFrozenWire(in request, maker ?? actor, world))
                    return true;
                if (maker == null)
                {
                    reason = "a graph a person brought changes no more of a frozen world once they are gone";
                    return Deny(request, reason);
                }
                actor = maker;
            }
        }

        if (actor.IsWorldContent)
        {
            const PermissionAction graphActions =
                PermissionAction.Mutation | PermissionAction.Read | PermissionAction.CollectionEnumerate;
            bool ownGraphWithYes = false;
            if ((request.Action & ~graphActions) == 0)
            {
                var wearer = PersonReached(in request, world, out bool wornRootLevel, out var reachedThing);
                if (wearer == null || wearer.Id == world.LocalActor?.Id
                    || (world.IsAuthority && InOwnWornObject(actor, reachedThing, request.Action)))
                    return true;
                ownGraphWithYes = !wornRootLevel && (request.Action & ~(GraphValueWrites | PermissionAction.Read | PermissionAction.CollectionEnumerate)) == 0
                    && request.Member is not { IsSlotPlacement: true }
                    && world.LocalActor is { } here && wearer.AllowsEditsBy(here) && actor.IsOwnGraphOf(here);
            }
            if (!ownGraphWithYes)
            {
                reason = "a graph changes a person's things only on that person's machine, or with their yes from the machine of whoever they said it to, by that one's own graph";
                return Deny(request, reason, ControlRefusal.Person);
            }
            actor = world.LocalActor!;
        }

        // a users control acting as its maker, the user pressing it still has to pass the person boundary, same check
        // the host applies to this machines change
        if (s_controlPresser is { } presser && !request.IsNetwork && UsingControlHere && presser.Id != actor.Id
            && (request.Action & PermissionAction.Mutation) != 0
            && PersonReached(in request, world, out bool presserRootLevel, out _) is { } presserReached
            && presserReached.Id != presser.Id && !presserReached.AllowsEditsBy(presser)
            && (presserRootLevel || request.Member is not { IsUiState: true }))
        {
            reason = "another person's body and what they hold are theirs to change; ask them first";
            return Deny(request, reason, ControlRefusal.Person);
        }

        // THE PERSON BOUNDARY. under a user root nobody else changes anything, host included, without session consent
        // consent lives on the owners record, actor input is ignored. with it the actor is judged as the owner root
        // included
        // grab protocol fields pass, restrictions apply. every mode
        // moderation writes the user record, not under the root. engine body work runs past the gate -xlinka
        var owner = actor;
        bool asPerson = false;
        if ((request.Action & PermissionAction.Mutation) != 0
            && PersonReached(in request, world, out bool rootLevel, out var reachedTarget) is { } person && person.Id != actor.Id)
        {
            if (person.AllowsEditsBy(actor))
            {
                owner = person;
                // own items check as the user role included. held only items stay on the actors role or consent would
                // grant whatever the holder carries
                asPerson = reachedTarget == null || !reachedTarget.IsCarriedBy(person) || OwnsIdStrong(person, reachedTarget);
            }
            else if (!rootLevel && KeepsSharedUi(in request, reachedTarget))
            {
                // pointing at a held panel or authority upkeep only passes the boundary, role and freeze below still decide
            }
            else if (rootLevel || !IsAllowedGrabWrite(in request, actor, world))
            {
                reason = "another person's body and what they hold are theirs to change; ask them first";
                return Deny(request, reason, ControlRefusal.Person);
            }
        }

        // hover, press, scroll and view state on an open panel or the control in use belongs to the control, whoever
        // holds or spawned the panel
        // the role check would refuse it for a plain user, control looks fucking dead
        if (request.Member is { IsUiState: true } && (request.Action & PermissionAction.Mutation) != 0
            && (UnderFreePanel(request.Target ?? request.Parent) || (!request.IsNetwork && InControlInUse(request.Target ?? request.Parent))))
        {
            return true;
        }

        // unsaved runtime world UI has no saved control authority, so only a local Write to the touched world authored
        // elements own IsUiState value goes, while it takes input and the actor may Touch
        // user owned elements, references and lists are out, the state marker alone grants nothing - xlinka
        if (request.Member is { IsUiState: true } && !request.IsNetwork && request.Action == PermissionAction.Write
            && s_controlTouched is { } touched && ReferenceEquals(s_controlEngine, this) && ReferenceEquals(request.Parent, touched)
            && IsAuthorityAuthored(touched) && !BelongsToAUser(touched) && AllowsDomain(actor, PermissionDomain.Touch))
        {
            return true;
        }

        // every machine runs the graph and the host cant tell a graphs write from anyone elses. past the person
        // boundary a remote change stands
        // roles and freeze get judged where the change is made by an unmodified clients gate, client integrity covers
        // modified ones
        // host only and config locked members are refused on the wire before this -xlinka
        // a frozen world and a sender who may not build are the exception. the worlds shape and other peoples loose
        // things go through the freeze and role checks below like a change made here, so a modified game cant add,
        // remove or move what the world is made of -xlinka
        if (request.IsNetwork && (request.Action & PermissionAction.Copy) == 0 && (!FreezesWireFor(actor) || PassesFrozenWire(in request, actor, world)))
        {
            return true;
        }

        var role = GetRole(actor);
        var personRole = asPerson ? GetRole(owner) : role;
        var question = RoleQuestion(request.Action);
        bool ownsTarget = OwnsTarget(owner, request.Target) ||
                          OwnsTarget(owner, request.Parent);

        // world kit on a users body, the inject copy, stays the worlds whoever wears it
        // count it as owned and its menu entries press with world rights at whatever the wearer aims them at, ffs -xlinka
        if (ownsTarget && (request.Action & PermissionAction.Mutation) != 0
            && (request.Target is { IsWorldGiven: true } || request.Parent is { IsWorldGiven: true }))
            ownsTarget = false;

        // slot registry has a null parent so an add or remove keyed in the actors byte counts as own object
        // key = slot id, minted in the creators byte and never changed by a grab, the strong kind of ownership
        // SCOPED TO THE REGISTRY. relax per slot collections and a guest can bolt live components onto host geometry -xlinka
        bool ownsRegistryKey = ReferenceEquals(request.Target, world.SlotRegistry) &&
            _ids.TryGetElementId(request.Key, out var keyId) &&
            OwnsId(owner, keyId);
        if (!ownsTarget && ownsRegistryKey &&
            (request.Action & (PermissionAction.CollectionAdd | PermissionAction.CollectionInsert | PermissionAction.CollectionRemove)) != 0)
        {
            ownsTarget = true;
        }

        bool ownsRemovedEntry = !ownsTarget && request.Surface == PermissionSurface.List &&
            (request.Action & PermissionAction.CollectionRemove) != 0 &&
            (request.Action & (PermissionAction.CollectionAdd | PermissionAction.CollectionInsert | PermissionAction.CollectionSet |
                PermissionAction.CollectionClear | PermissionAction.CollectionResize | PermissionAction.Create)) == 0 &&
            _ids.TryGetElementId(request.Key, out var entryId) &&
            OwnsId(owner, entryId);
        if (ownsRemovedEntry)
        {
            ownsTarget = true;
        }

        // SAVE-COPY / EXPORT
        // settled before the freeze and role check. copy bits alongside real mutations fall through to be judged -xlinka
        if ((request.Action & PermissionAction.Copy) != 0)
        {
            if (!AuthorizeCopy(in request, role, actor, out var copyReason))
            {
                reason = copyReason;
                return Deny(request, reason!);
            }

            if ((request.Action & ~PermissionAction.Copy) == 0)
            {
                return true;
            }
        }

        // above the freeze on purpose, the freeze is the only gate this scope lifts. see EnterAuthoredContentScope
        if (s_authoredContentDepth > 0
            && world.IsAuthority
            && (request.Action & ~(PermissionAction.Mutation | PermissionAction.Read | PermissionAction.CollectionEnumerate)) == 0
            && IsAuthorityAuthored(request.Target ?? request.Parent))
        {
            return true;
        }

        // a world control in use on any machine, what it changes in the worlds own content isnt an edit, freeze and
        // role included. see EnterControlUse
        if (s_worldControlDepth > 0 && !request.IsNetwork && UsingControlHere
            && (request.Action & ~(PermissionAction.Mutation | PermissionAction.Read | PermissionAction.CollectionEnumerate)) == 0
            && ReachesWorldContent(in request, world))
        {
            return true;
        }

        // owned only by holding, a held foreign object and everything it carries sit under the holders root and
        // OwnsTarget reads that as ownership
        // computed once for the freeze and the role check below -xlinka
        bool carriedOnly = ownsTarget && (request.Action & PermissionAction.Mutation) != 0
            && IsCarriedOnly(in request, owner, ownsRegistryKey || ownsRemovedEntry);

        if ((request.Action & PermissionAction.Mutation) != 0 && IsFreeRemoval(in request, world))
        {
            return true;
        }

        if (SocialLock && (!ownsTarget || carriedOnly) && (request.Action & PermissionAction.Mutation) != 0)
        {
            if (IsAllowedGrabWrite(in request, actor, world))
            {
                return true;
            }
            if (!IsItemRemoval(in request, actor, world) && !HostKeepsRecord(in request, actor, world))
            {
                reason = "editing is disabled in this world (social)";
                return Deny(request, reason);
            }
        }

        if (IsAllowedGrabWrite(in request, actor, world))
        {
            return true;
        }

        // held foreign object rides under the holders root and OwnsTarget reads that as ownership, roles foreign
        // check
        // child slots too. only strips the grab flip, per byte ownership still reads as owned -xlinka
        if (carriedOnly)
        {
            ownsTarget = false;
            if (!role.Allows(question, ownsTarget))
            {
                reason = "editing a held object requires ownership, not just holding it";
                return Deny(request, reason);
            }
        }

        // needs REAL per byte ownership. a grab flips the structural owner which OwnsTarget reads as ownership
        // so a client could fucking destroy host content next batch. own byte equipment still passes -xlinka
        if ((request.Action & DestructiveActions) != 0 && ownsTarget)
        {
            bool ownsTargetStrong = OwnsIdStrong(owner, request.Target) ||
                                    OwnsIdStrong(owner, request.Parent) ||
                                    ownsRegistryKey || ownsRemovedEntry;
            if (!ownsTargetStrong)
            {
                // strip the grab flip, judge the role as if not held, denying outright refuses the host removing from
                // its held item
                // guest holding host content still fails on role. on consent judged as that users body removal, no
                // held items -xlinka
                ownsTarget = false;
                if (!personRole.Allows(question, ownsTarget))
                {
                    reason = "destroying a held object requires ownership, not just holding it";
                    return Deny(request, reason);
                }
                if (asPerson)
                    return true;
            }
        }

        if (role.Allows(question, ownsTarget) || (asPerson && personRole.Allows(question, ownsTarget)))
        {
            return true;
        }

        reason = $"role '{role.Name}' cannot perform {request.Action} on {request.Surface}";
        return Deny(request, reason);
    }

    public void Assert(in PermissionRequest request)
    {
        if (!Authorize(request, out var reason))
        {
            throw new UnauthorizedAccessException(reason ?? "datamodel mutation denied");
        }
    }

    // Authorizes result with no side effects, nothing logged nothing counted
    public bool Allows(in PermissionRequest request)
    {
        s_quietDepth++;
        try
        {
            return Authorize(in request, out _);
        }
        finally
        {
            s_quietDepth--;
        }
    }

    // no bypass or authored scope open on this thread. never allows more than Authorize -xlinka
    public bool AllowsUnscoped(in PermissionRequest request)
    {
        int bypass = s_systemBypassDepth;
        int authored = s_authoredContentDepth;
        var upkeep = s_upkeepSource;
        int worldControl = s_worldControlDepth;
        var ownUpkeep = s_ownUpkeep;
        var ownUpkeepEngine = s_ownUpkeepEngine;
        s_systemBypassDepth = 0;
        s_authoredContentDepth = 0;
        s_upkeepSource = null;
        s_worldControlDepth = 0;
        s_ownUpkeep = null;
        s_ownUpkeepEngine = null;
        try
        {
            return Allows(in request);
        }
        finally
        {
            s_systemBypassDepth = bypass;
            s_authoredContentDepth = authored;
            s_upkeepSource = upkeep;
            s_worldControlDepth = worldControl;
            s_ownUpkeep = ownUpkeep;
            s_ownUpkeepEngine = ownUpkeepEngine;
        }
    }

    private bool Deny(in PermissionRequest request, string reason, ControlRefusal kind = ControlRefusal.Edit)
    {
        var actor = request.IsNetwork
            ? request.Actor
            : request.Actor ?? s_currentActor ?? request.World?.LocalActor;

        if (s_quietDepth > 0)
            return false;

        // first real refusal while a control is in use, for its users note. hover and press state never count
        if (UsingControlHere && !request.IsNetwork && s_controlRefusal == ControlRefusal.None
            && request.Member is not { IsUiState: true })
        {
            s_controlRefusal = kind == ControlRefusal.Edit && !AllowsDomain(s_controlPresser ?? actor, PermissionDomain.Touch)
                ? ControlRefusal.Touch
                : kind;
        }

        if (LogDeniedMutations && !(OwnContent && IsOwnCodeElsewhere(in request, actor)))
        {
            var actorName = actor?.DisplayName ?? "none";
            var target = request.Target?.HierarchyPath ?? request.Parent?.HierarchyPath ?? "(unknown)";

            // log each DISTINCT denial once, a driven or own body write denied every frame buries the console in
            // identical shite -xlinka
            var key = $"{actorName}|{request.Action}|{request.Surface}|{target}|{reason}";
            bool firstTime;
            lock (_loggedDenials)
            {
                firstTime = _loggedDenials.Add(key);
                if (_loggedDenials.Count > 512)
                    _loggedDenials.Clear();
            }

            if (firstTime)
                Warn?.Invoke($"Datamodel permission denied: actor={actorName}, action={request.Action}, surface={request.Surface}, target={target}, reason={reason}");
        }

        return false;
    }

    private bool AuthorizeCopy(in PermissionRequest request, PermissionRole role, IPermissionActor actor, out string? reason)
    {
        reason = null;
        var action = request.Action & PermissionAction.Copy;

        // Copy ownership uses allocation identity, not parenting/grab/equip ownership. Holding an object never grants copying. - xlinka
        // Protection markers use their named owner because a copied object's allocation byte belongs to its copier. - xlinka
        var protection = (request.Target ?? request.Parent)?.CopyProtection;
        if (protection?.OwnerKey is { Length: > 0 } owner
                ? IsKeyOf(actor, owner)
                : OwnsIdStrong(actor, request.Target) || OwnsIdStrong(actor, request.Parent))
            return true;

        // authority holds every byte of this world in memory, a marker stopping it is pure theatre -xlinka
        if (IsHostUser(actor))
            return true;

        if (protection != null)
        {
            if ((action & PermissionAction.SaveCopy) != 0 && protection.BlocksSaveCopy)
            {
                reason = "this object is marked as not copyable";
                return false;
            }
            if ((action & PermissionAction.Export) != 0 && protection.BlocksExport)
            {
                reason = "this object is marked as not exportable";
                return false;
            }
        }

        if ((action & PermissionAction.SaveCopy) != 0
            && !AllowsForeignCopy(role, PermissionDomain.SaveCopy, PermissionAction.SaveCopy))
        {
            reason = $"role '{role.Name}' cannot save a copy of another user's object";
            return false;
        }

        if ((action & PermissionAction.Export) != 0
            && !AllowsForeignCopy(role, PermissionDomain.Export, PermissionAction.Export))
        {
            reason = $"role '{role.Name}' cannot export another user's object";
            return false;
        }

        return true;
    }

    // a file one user hands another. skips the compiled Export mask cos on its defaults nobody could hand a friend
    // anything
    // a role the host switched off and the objects marker still refuse. maker and host pass like any copy
    public bool AllowsHandedFile(IPermissionActor? actor, IPermissionTarget? target, out string? reason)
    {
        reason = null;
        if (!Enabled || actor == null || IsHostUser(actor))
            return true;
        var protection = target?.CopyProtection;
        if (protection?.OwnerKey is { Length: > 0 } owner ? IsKeyOf(actor, owner) : OwnsIdStrong(actor, target))
            return true;
        if (protection is { BlocksExport: true })
        {
            reason = "this object is marked as not exportable";
            return false;
        }
        var role = GetRole(actor);
        if (ToggleFor(role, PermissionDomain.Export) != PermissionToggle.Deny)
            return true;
        reason = $"role '{role.Name}' cannot export another user's object";
        return false;
    }

    private bool AllowsForeignCopy(PermissionRole role, PermissionDomain domain, PermissionAction action)
    {
        if (!AllowsDomainFor(role, domain))
            return false;

        // compiled result first, only the host tier has copy rights over other users objects
        // explicit Grant widens it, Inherit leaves the compiled cap
        if (role.Allows(action, ownsTarget: false))
            return true;

        return ToggleFor(role, domain) == PermissionToggle.Grant;
    }

    private static bool IsSystemMutation(in PermissionRequest request)
    {
        if (!request.IsNetwork && request.Target is { IsLocalElement: true })
        {
            return true;
        }

        if (request.Member is { PermissionKind: PermissionTargetKind.SyncElement, IsInitializing: true })
        {
            return true;
        }

        return request.Target is { PermissionKind: PermissionTargetKind.SyncElement, IsInitializing: true };
    }

    private bool IsHostUser(IPermissionActor user)
    {
        return user.IsHost || (_world.IsAuthority && ReferenceEquals(_world.LocalActor, user));
    }

    // a users record is the sessions, not the worlds, so the social freeze isnt about it. the host keeps everyones,
    // the account card a join proved and the silence that comes with it. only the hosts own change made on the host,
    // nothing off the wire, and only members of a record, nothing in the world tree. the role check and each fields
    // host only or own user only mark still decide after this - xlinka
    private bool HostKeepsRecord(in PermissionRequest request, IPermissionActor actor, IPermissionWorldFacts world)
    {
        if (request.IsNetwork || !world.IsAuthority || !IsHostUser(actor) || actor.IsWorldContent)
            return false;
        var target = request.Target ?? request.Parent;
        for (int depth = 0; target != null && depth < 8; depth++)
        {
            if (target.PermissionKind is PermissionTargetKind.Slot or PermissionTargetKind.Component)
                return false;
            if (target is IPermissionActor { IsWorldContent: false })
                return true;
            target = target.OwnershipParent;
        }
        return false;
    }

    // false isnt refused, grab protocol has no opinion so ownership/role rules decide
    // SAME BATCH HolderRef claim buys Transform, GrabState, validated pre-decode, never on a held unstealable object
    // Placing = releaser keeps Transform and GrabState till the receiver puts it down or a new grab ends it
    // The authority checks replicated writes against the holder at the start of the batch.
    public static bool IsAllowedGrabWrite(in PermissionRequest request, IPermissionActor actor, IPermissionWorldFacts world)
    {
        // no root means no hands, an actor without one like a script gets no grab allowance, ordinary ownership
        // applies -xlinka
        if (actor.RootElement == null)
            return false;

        var member = request.Member;
        if (member == null)
            return false;

        if (request.Parent is not IPermissionGrabSurface surface)
            return false;

        var kind = surface.ClassifyGrabWrite(member);
        if (kind == GrabWriteKind.None || !surface.AllowsGrab)
            return false;

        var holder = surface.CurrentHolder;

        // a current hold or placement stays valid when moving the item changes its wearer filter. a new claimant has
        // to pass the objects own restrictions first -xlinka
        if (!ReferenceEquals(holder, actor) && !ReferenceEquals(surface.Placer, actor) && !surface.AllowsGrabBy(actor))
            return false;

        if (kind == GrabWriteKind.Transform && !surface.AllowsCarryBy(actor))
            return false;

        if (kind == GrabWriteKind.HolderRef)
        {
            if (ReferenceEquals(holder, actor))
                return true;
            if (holder != null && !surface.AllowsSteal)
                return false;
            return !request.IsNetwork || world.BatchClaimsGrab(surface, actor);
        }

        if (ReferenceEquals(holder, actor))
            return true;

        if (holder == null && ReferenceEquals(surface.Placer, actor))
            return true;

        if (!request.IsNetwork)
            return holder == null;

        if (holder == null)
            return world.BatchClaimsGrab(surface, actor);

        return surface.AllowsSteal && world.BatchClaimsGrab(surface, actor);
    }

    // true when the actor only owns the target by holding it, under a grab the actor holds and not the actors by id
    private bool IsCarriedOnly(in PermissionRequest request, IPermissionActor actor, bool ownsRegistryKey)
        => !ownsRegistryKey
            && !OwnsIdStrong(actor, request.Target) && !OwnsIdStrong(actor, request.Parent)
            && (IsHeldByActor(in request, actor) || (request.Target ?? request.Parent)?.IsCarriedBy(actor) == true);

    // sole Social/Event pass to the role, manual Destroy with no script or world of another users spawned item
    // in no body or hands, never a worn avatar, user root or world. role still decides, moderator mask and up -xlinka
    private const PermissionAction RemovalActions = PermissionAction.Destroy | PermissionAction.CollectionRemove;

    // removing a panel or anything under one, and nothing else in the same request
    private bool IsFreeRemoval(in PermissionRequest request, IPermissionWorldFacts world)
    {
        var action = request.Action & ~(PermissionAction.Write | PermissionAction.Replicate);
        if ((action & PermissionAction.Destroy) == 0 || (action & ~RemovalActions) != 0)
            return false;

        IPermissionTarget? removed = request.Target;
        if ((action & PermissionAction.CollectionRemove) != 0)
        {
            if (!_ids.TryGetElementId(request.Key, out var keyId))
                return false;
            removed = world.FindTarget(keyId);
            // a destroy drops the slot from the id table before the registry so its last step finds fuck all here
            // the removal was judged when the destroy began. local only, never from the wire
            if (removed == null)
                return !request.IsNetwork;
        }
        return UnderFreePanel(removed);
    }

    private static bool UnderFreePanel(IPermissionTarget? node)
    {
        for (; node != null; node = node.OwnershipParent)
        {
            if (node.IsFreeToRemove)
                return true;
        }
        return false;
    }

    private bool IsItemRemoval(in PermissionRequest request, IPermissionActor actor, IPermissionWorldFacts world)
    {
        if (actor.RootElement == null || actor.IsWorldContent)
            return false;
        var action = request.Action & ~(PermissionAction.Write | PermissionAction.Replicate);
        if ((action & PermissionAction.Destroy) == 0 || (action & ~RemovalActions) != 0)
            return false;

        // a collection removal names the removed item by key, a destroy as its target
        IPermissionTarget? removed = request.Target;
        if ((action & PermissionAction.CollectionRemove) != 0)
        {
            if (!_ids.TryGetElementId(request.Key, out var keyId))
                return false;
            removed = world.FindTarget(keyId);
            // a destroy drops the slot from the id table before the registry so its last step finds nothing here, ffs
            // the removal was judged when the destroy began. local only, never from the wire
            if (removed == null)
                return !request.IsNetwork && !_ids.IsAuthority(keyId) && _ids.IsValidOwnerByte(_ids.OwnerByte(keyId))
                    && !OwnsId(actor, keyId);
        }
        // in the removers own hand its still loose for this. held it sits under their root and reads as a body, so the
        // host cant bin a guests item its holding -xlinka
        if (removed == null || (BelongsToAUser(removed) && !removed.IsCarriedBy(actor)))
            return false;

        for (int depth = 0; removed != null && depth < 8; depth++)
        {
            if (_ids.IsAuthority(removed.Id))
                return false;
            if (!_ids.IsNull(removed.Id) && _ids.IsValidOwnerByte(_ids.OwnerByte(removed.Id)))
                return !OwnsId(actor, removed.Id);
            removed = removed.OwnershipParent;
        }
        return false;
    }

    // removals name the target by key. rootLevel = target is the root slot, its member or its component
    private IPermissionActor? PersonReached(in PermissionRequest request, IPermissionWorldFacts world, out bool rootLevel,
        out IPermissionTarget? reached)
    {
        rootLevel = false;
        reached = request.Target ?? request.Parent;
        if ((request.Action & RemovalActions) != 0 && _ids.TryGetElementId(request.Key, out var keyId))
            reached = world.FindTarget(keyId) ?? reached;
        var node = reached;
        for (int depth = 0; node != null && depth < 8; depth++)
        {
            if (node.StructuralOwner is { } person)
            {
                var slot = node.PermissionKind == PermissionTargetKind.Slot ? node : node.OwnershipParent;
                rootLevel = slot != null && ReferenceEquals(slot, person.RootElement);
                return person;
            }
            node = node.OwnershipParent;
        }
        return null;
    }

    // a graph or a parts own pass on a person changing that same person, on a machine that isnt theirs. theirs runs the
    // same code and makes the change, so the refusal here is by design and logs nothing
    private bool IsOwnCodeElsewhere(in PermissionRequest request, IPermissionActor? actor)
    {
        if (request.IsNetwork || (request.Action & PermissionAction.Mutation) == 0)
            return false;
        IPermissionTarget? code;
        if (actor is { IsWorldContent: true })
            code = actor.ScriptHome;
        else if (request.Actor == null && s_currentActor == null && s_controlInUse == null && s_controlPresser == null
                 && ReferenceEquals(s_ownUpkeepEngine, this))
            code = s_ownUpkeep;
        else
            return false;
        var world = request.World ?? _world;
        return code != null && PersonReached(in request, world, out _, out _) is { } person && person.Id != world.LocalActor?.Id
            && PersonAt(code)?.Id == person.Id;
    }

    private static IPermissionActor? PersonAt(IPermissionTarget? node)
    {
        for (int depth = 0; node != null && depth < 8; depth++)
        {
            if (node.StructuralOwner is { } person)
                return person;
            node = node.OwnershipParent;
        }
        return null;
    }

    private bool KeepsSharedUi(in PermissionRequest request, IPermissionTarget? reached)
        => request.Member is { IsUiState: true } || (!request.IsNetwork && InUpkeepOf(reached));

    // a remote change FreezesWireFor holds, already past the person boundary. true stands, false goes on to the freeze
    // and role checks, which pass grab writes, a removal the role allows and the senders own things and nothing else
    // only a value write on something the world made can stand here, never a slot, a component, a parent or an order
    private bool PassesFrozenWire(in PermissionRequest request, IPermissionActor actor, IPermissionWorldFacts world)
    {
        var reached = request.Target ?? request.Parent;
        if (!IsAuthorityAuthored(reached))
            return false;
        if (IsLoosePropMove(in request, actor))
            return true;
        if (!IsValueWrite(in request))
            return false;
        if (!StrictWorldWrites || IsAllowedGrabWrite(in request, actor, world))
            return true;
        // hover, press, caret and scroll on the worlds own ui, look only
        if (request.Member is { IsUiState: true } && (request.Action & ~PermissionAction.Replicate) == PermissionAction.Write)
            return AllowsDomain(actor, PermissionDomain.Touch);
        return (request.Member ?? reached) is { IsOperable: true };
    }

    // a world prop nobody else holds that the sender may pick up, its pose, parent or order written by the senders game.
    // carrying it does the same, and a world graph dealing cards or a magnet putting a tool back runs on whoever
    // pressed or let go. where it lands is checked on the parent ref, never under someone unless grabbed into a hand
    private static bool IsLoosePropMove(in PermissionRequest request, IPermissionActor actor)
    {
        if (request.Parent is not IPermissionGrabSurface surface || request.Member is not { } member
            || (request.Action & ~PermissionAction.Replicate) != PermissionAction.Write)
            return false;
        if (surface.ClassifyGrabWrite(member) != GrabWriteKind.Transform && !member.IsSlotPlacement)
            return false;
        if (!surface.AllowsGrab || !surface.AllowsGrabBy(actor))
            return false;
        var holder = surface.CurrentHolder;
        return holder == null || ReferenceEquals(holder, actor);
    }

    // values only. a list, array or table on a component holds values so adding or taking one counts, the slot
    // registry and a slots components are the worlds shape and go through ReplicatedDictionary
    private static bool IsValueWrite(in PermissionRequest request)
    {
        if (request.Member is { IsSlotPlacement: true } || request.Target is { IsSlotPlacement: true })
            return false;
        var action = request.Action & ~PermissionAction.Replicate;
        if ((action & ~(PermissionAction.Write | PermissionAction.ReferenceWrite | PermissionAction.CollectionSet)) == 0)
            return true;
        return request.Surface is PermissionSurface.List or PermissionSurface.Array or PermissionSurface.Dictionary or PermissionSurface.Bag
            && (action & ~(PermissionAction.Write | PermissionAction.Create | PermissionAction.Destroy | PermissionAction.CollectionMutation)) == 0;
    }

    public bool AllowsPlacingUnder(IPermissionActor? actor, IPermissionTarget? placed, IPermissionTarget? parent, bool isNetwork)
    {
        if (!Enabled || parent == null || _world.IsDisposed || !_world.IsRunning || s_systemBypassDepth > 0)
            return true;
        if (isNetwork && !_world.IsAuthority)
            return true;
        if (!isNetwork && (placed is { IsLocalElement: true } || parent.IsLocalElement))
            return true;

        actor = isNetwork ? actor : actor ?? s_currentActor ?? _world.LocalActor;
        if (actor == null)
            return false;

        IPermissionActor? person = null;
        for (var node = parent; node != null && person == null; node = node.OwnershipParent)
            person = node.StructuralOwner;
        if (person == null)
            return true;
        // a user's control acting as its maker can only place under a user where the user pressing it could too
        if (!isNetwork && s_controlPresser is { } presser && UsingControlHere && presser.Id != actor.Id && person.Id != presser.Id
            && !person.AllowsEditsBy(presser))
            return false;
        if (person.Id == actor.Id)
            return true;
        if (placed != null && ReferenceEquals(placed, actor.RootElement))
            return true;
        if (!isNetwork && InUpkeepOf(parent) && (placed == null || InUpkeepOf(placed)))
            return true;
        if (actor.IsWorldContent)
            return person.Id == _world.LocalActor?.Id || (_world.IsAuthority && InOwnWornObject(actor, parent, PermissionAction.Create));
        return person.AllowsEditsBy(actor);
    }

    // walks ownership cos a write to another component on a held prop has that component as parent not the slot
    private static bool IsHeldByActor(in PermissionRequest request, IPermissionActor actor)
    {
        var node = request.Parent ?? request.Target;
        for (int depth = 0; node != null && depth < 4; depth++)
        {
            if (node is IPermissionGrabSurface surface
                && surface.AllowsGrab
                && ReferenceEquals(surface.CurrentHolder, actor))
            {
                return true;
            }
            node = node.OwnershipParent;
        }
        return false;
    }

    // a HELD foreign object needs real ownership, the creators allocation byte, not the parent a grab flips -xlinka
    private const PermissionAction DestructiveActions =
        PermissionAction.Destroy |
        PermissionAction.CollectionRemove |
        PermissionAction.CollectionClear;

    private const PermissionAction StructuralActions =
        PermissionAction.Create |
        PermissionAction.Destroy |
        PermissionAction.CollectionAdd |
        PermissionAction.CollectionInsert |
        PermissionAction.CollectionRemove |
        PermissionAction.CollectionClear |
        PermissionAction.CollectionResize;

    // Replicate stays out of the mask test, no foreign mask carries it so every remote foreign write would fail
    // structural ops test the op not Write, moderator mask has Destroy, Remove, no Write. CollectionSet keeps Write -xlinka
    private static PermissionAction RoleQuestion(PermissionAction action)
    {
        var question = action & ~PermissionAction.Replicate;
        if ((question & StructuralActions) != 0)
            question &= ~PermissionAction.Write;
        return question == 0 ? action : question;
    }

    public const string WorldOwnerKey = "world";
    private const string AccountKeyPrefix = "account:";
    private const string MachineKeyPrefix = "machine:";

    // what a marker records for whoever its for. the machine key is only ever stored hashed cos saves travel -xlinka
    public static string? OwnerKeyOf(IPermissionActor? actor)
        => actor?.AccountKey is { Length: > 0 } account ? AccountKeyPrefix + account
            : actor?.MachineKey is { Length: > 0 } machine ? MachineKeyPrefix + MachineHash(machine)
            : null;

    public static bool IsKeyOf(IPermissionActor? actor, string? key)
    {
        if (actor == null || string.IsNullOrEmpty(key))
            return false;
        if (key.StartsWith(AccountKeyPrefix, StringComparison.Ordinal))
            return actor.AccountKey is { Length: > 0 } account && key.AsSpan(AccountKeyPrefix.Length).SequenceEqual(account);
        if (key.StartsWith(MachineKeyPrefix, StringComparison.Ordinal))
            return actor.MachineKey is { Length: > 0 } machine && key.AsSpan(MachineKeyPrefix.Length).SequenceEqual(MachineHash(machine));
        return false;
    }

    private static string MachineHash(string machine)
        => Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(machine))).Substring(0, 32);

    // the marker, one of its fields, or the marker taken off its slot by key. type tests only until a marker turns up
    private IPermissionCopyProtection? NamedMarkerTouched(in PermissionRequest request, IPermissionWorldFacts world)
    {
        if (request.Parent is IPermissionCopyProtection { OwnerKey.Length: > 0 } onField)
            return onField;
        if (request.Target is IPermissionCopyProtection { OwnerKey.Length: > 0 } onSelf)
            return onSelf;
        if (request.Surface == PermissionSurface.ReplicatedDictionary && (request.Action & PermissionAction.CollectionRemove) != 0
            && _ids.TryGetElementId(request.Key, out var keyId) && world.FindTarget(keyId) is IPermissionCopyProtection { OwnerKey.Length: > 0 } removed)
            return removed;
        return null;
    }

    // STRONG ownership, per byte signal and self only. a grab flips the structural owner to the grabber
    // so gating on that lets a client destroy a host prop by holding it, ffs. a grab never changes the ids creator byte -xlinka
    private bool OwnsIdStrong(IPermissionActor actor, IPermissionTarget? target)
    {
        if (target == null)
            return false;
        if (ReferenceEquals(actor, target))
            return true;
        if (OwnsId(actor, target.Id))
            return true;

        // same ownership chain as OwnsTarget but ONLY by the byte signal, never the structural owner
        // a components owner is its slots byte, a sync elements or workers is its parents
        return target.PermissionKind switch
        {
            PermissionTargetKind.Component or PermissionTargetKind.SyncElement or PermissionTargetKind.Worker
                => OwnsIdStrong(actor, target.OwnershipParent),
            _ => false
        };
    }

    private bool OwnsTarget(IPermissionActor actor, IPermissionTarget? target)
    {
        if (target == null)
        {
            return false;
        }

        if (ReferenceEquals(actor, target))
        {
            return true;
        }

        if (OwnsId(actor, target.Id))
        {
            return true;
        }

        // allocation byte reads 0 on the owners client till the hosts value syncs, cached root lags the body build
        // either would deny a user driving own head, hands, nameplate, ffs. user -> root link is set on both ends -xlinka
        if (target.PermissionKind is PermissionTargetKind.Slot or PermissionTargetKind.Component)
        {
            return ReferenceEquals(target.StructuralOwner, actor) || target.IsUnderActorRoot(actor);
        }

        if (target.PermissionKind is PermissionTargetKind.SyncElement or PermissionTargetKind.Worker)
        {
            return OwnsTarget(actor, target.OwnershipParent);
        }

        return false;
    }

    private bool OwnsId(IPermissionActor actor, ulong id)
    {
        if (_ids.IsNull(id) || _ids.IsAuthority(id))
        {
            return false;
        }

        byte owner = _ids.OwnerByte(id);
        byte itemByte = actor.ItemAllocationByte;
        if (_ids.IsValidOwnerByte(itemByte) && owner == itemByte)
        {
            return true;
        }

        byte actorByte = actor.AllocationByte;
        if (!_ids.IsValidOwnerByte(actorByte))
        {
            actorByte = _ids.OwnerByte(actor.Id);
        }

        return _ids.IsValidOwnerByte(actorByte) && owner == actorByte;
    }
}
