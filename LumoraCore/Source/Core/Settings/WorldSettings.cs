// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Lumora.Core.Networking.Sync;
using Lumora.Nexus.Cloud;
using Lumora.Script;

namespace Lumora.Core;

[ComponentCategory(ComponentLibrary.HiddenCategory)]
[SingleInstancePerSlot]
public sealed class WorldSettings : Component
{
    [Group("Access")]
    public readonly Sync<int> MaxUsers = new();
    public readonly Sync<bool> AllowJoin = new();
    public readonly Sync<bool> IsPublic = new();
    public readonly Sync<World.WorldAccessLevel> AccessLevel = new();
    // 18+, hidden from and closed to accounts without a verified age, same door as a mature published world. saved
    // with the world -xlinka
    public readonly Sync<bool> Mature = new();

    public readonly Sync<string> HostGroupId = new();

    // baked at host time, drives the permission preset
    [Group("Mode")]
    public readonly Sync<WorldMode> Mode = new();

    internal bool SeededByEngine;

    public readonly Sync<bool> MobileFriendly = new();
    [Group("Session")]
    public readonly Sync<bool> HideFromSessionLists = new();
    public readonly Sync<bool> AutoKickAFK = new();
    [Quantity(typeof(TimeKind), Stored = "min")]
    public readonly Sync<int> MaxAFKMinutes = new();
    [Group("Assets")]
    public readonly Sync<bool> CleanupUnusedAssets = new();
    [Quantity(typeof(TimeKind))]
    public readonly Sync<float> AssetCleanupInterval = new();
    [Group("Info")]
    // host seeds it at start and renames through it, every peer's world reads it so guests see a rename
    // empty keeps the name the world was opened under
    [NonPersistent]
    public readonly Sync<string> SessionName = new();
    public readonly Sync<string> SessionId = new();
    public readonly Sync<string> Description = new();
    [Group("Persistence")]
    public readonly Sync<bool> EnablePersistence = new();
    [Quantity(typeof(TimeKind))]
    public readonly Sync<float> AutoSaveInterval = new();
    [Quantity(typeof(DataSizeKind), Stored = "MB")]
    public readonly Sync<int> MaxWorldSizeMB = new();

    // the world's own tags, saved with it. publishing takes them by default, the session lists them next to the mode
    // and group tags. host only
    [Group("Discovery")]
    public readonly SyncFieldList<string> Tags = new();

    // published world this session shows, its owners copy rule comes from it
    // host sets it on open, never saved, the rule belongs to the published record not the file
    [NonPersistent]
    public readonly Sync<string> PublishedFrom = new();

    // Hz. host-only, a guest lowering it only starves its own loop. MarkHostOnly enforces, the UI only hides it -xlinka
    [Group("Network")]
    [Quantity(typeof(FrequencyKind))]
    public readonly Sync<int> NetworkTickRate = new();

    // frozen worlds and anyone the role table doesnt let build. on, a value they send into world content stands only on
    // what the world hands people to work, see WorldOperables. saved with the world so one that needs the open way
    // can keep it -xlinka
    [Group("Mode")]
    public readonly Sync<bool> StrictWorldWrites = new();

    // desktop third person and free camera, off puts everyone back in their eyes. a modified game can still fly its own
    // camera but every other machine keeps its voice on the body -xlinka
    [Group("Cameras")]
    public readonly Sync<bool> AllowThirdPersonCamera = new();
    public readonly Sync<bool> AllowFreeCamera = new();

    // post effects people bring along on avatars and items, a PostProcessing, zone, screen effect or a screen filter
    // box someone wears. off, only what the world itself holds draws, see WorldEffectRules
    [Group("Effects")]
    public readonly Sync<bool> AllowPeoplesEffects = new();

    // the shared Worker.Load writes the members directly, so the load runs inside the edit scope or its own lock
    // refuses it -xlinka
    public override void Load(Persistence.DataTreeNode node, Persistence.LoadControl control)
    {
        using var configEdit = WorldConfigEdit.Enter();
        base.Load(node, control);
    }

    public const int DefaultTickRate = 70;
    public const int MinTickRate = 10;
    public const int MaxTickRate = 120;

    public override void OnInit()
    {
        base.OnInit();
        using var configEdit = WorldConfigEdit.Enter();
        MaxUsers.Value = 32;
        AllowJoin.Value = true;
        IsPublic.Value = false;
        AccessLevel.Value = World.WorldAccessLevel.Private;
        Mature.Value = false;
        HostGroupId.Value = string.Empty;
        Mode.Value = WorldMode.Builder;
        MobileFriendly.Value = false;
        HideFromSessionLists.Value = false;
        AutoKickAFK.Value = false;
        MaxAFKMinutes.Value = 30;
        CleanupUnusedAssets.Value = true;
        AssetCleanupInterval.Value = 300f;
        SessionName.Value = string.Empty;
        SessionId.Value = string.Empty;
        Description.Value = string.Empty;
        EnablePersistence.Value = false;
        AutoSaveInterval.Value = 0f;
        MaxWorldSizeMB.Value = 512;
        NetworkTickRate.Value = DefaultTickRate;
        PublishedFrom.Value = string.Empty;
        StrictWorldWrites.Value = true;
        AllowThirdPersonCamera.Value = true;
        AllowFreeCamera.Value = true;
        AllowPeoplesEffects.Value = true;
    }

    public override void OnAwake()
    {
        base.OnAwake();

        PublishedFrom.OnChanged += id =>
        {
            if (!string.IsNullOrEmpty(id))
                PublishedWorldLookup.Read(id);
        };

        for (int i = 0; i < SyncMemberCount; i++)
        {
            if (GetSyncMember(i) is ConflictingSyncElement element)
            {
                element.MarkHostOnly();
                element.MarkNonDrivable();
                element.MarkConfigLocked();
            }
        }

        AccessLevel.LocalFilter = (level, _) => KeepHomePrivate(level);
    }

    private World.WorldAccessLevel KeepHomePrivate(World.WorldAccessLevel level)
    {
        if (level == World.WorldAccessLevel.Private || !Management.WorldManager.IsLocalHome(World))
            return level;
        Logging.Logger.Warn($"WorldSettings: the local world stays private, access {level} refused");
        return World.WorldAccessLevel.Private;
    }

    public override void OnStart()
    {
        base.OnStart();

        // config component off the world root came from a copied item, pasted graph or crafted save, not trusted,
        // removed -xlinka
        if (World != null && World.IsAuthority && WorldConfigLock.IsMisplaced(this))
        {
            Logging.Logger.Warn(
                $"WorldSettings on '{Slot?.Name?.Value ?? "?"}' is not the world root - removing it.");
            using (WorldConfigEdit.Enter())
                Destroy();
            return;
        }

        using var configEdit = WorldConfigEdit.Enter();

        // older saves load the tick rate as 0, normalize on the authority so the Session screen shows a real number
        if (World != null && World.IsAuthority && NetworkTickRate.Value <= 0)
            NetworkTickRate.Value = DefaultTickRate;

        // a load writes members past the filter so a home saved on another level comes back Private here -xlinka
        if (World != null && World.IsAuthority && AccessLevel.Value != World.WorldAccessLevel.Private
            && Management.WorldManager.IsLocalHome(World))
            AccessLevel.Value = World.WorldAccessLevel.Private;

        // push the rate to the sync manager on the MAIN thread, the sync loop reads its cached copy every idle wait
        // resolving the component from there would race the main thread's attaches -xlinka
        PublishTickRate();
        NetworkTickRate.OnChanged += _ => PublishTickRate();
        // preset runs on every peer, without it a guest keeps the constructors Builder defaults and authorises edits
        // locally that the host just bins. host stays the only gate -xlinka
        if (World != null)
        {
            WorldModePermissions.Apply(World, Mode.Value);
            StampModeTag();
        }
        Mode.OnChanged += _ =>
        {
            if (World != null)
            {
                WorldModePermissions.Apply(World, Mode.Value);
                StampModeTag();
            }
        };
        ApplyStrictWrites();
        StrictWorldWrites.OnChanged += _ => ApplyStrictWrites();
        AllowPeoplesEffects.OnChanged += _ => ApplyPeoplesEffects();

        // access level is live host state, a runtime change re-advertises the session and starts/stops the LAN beacon
        // gated to host and a Running world so the StartSession create-time seed cant fire before the session exists
        // clients never touch the beacon. IsPublic follows too, seeded once at creation, Discord presence reads it
        AccessLevel.OnChanged += _ =>
        {
            if (World == null || !World.IsAuthority || World.State != World.WorldState.Running)
                return;
            var visibility = ToVisibility(AccessLevel.Value, HostGroupId.Value.Length > 0);
            using (WorldConfigEdit.Enter())
                IsPublic.Value = visibility == SessionVisibility.Public;
            // a group tier change keeps the listing Public, the access tag is what moves, so it goes out now - xlinka
            var session = World.Session;
            string? before = session?.Metadata?.Tags?.Find(t => t.StartsWith("groupaccess:", System.StringComparison.OrdinalIgnoreCase));
            session?.UpdateMetadata(metadata => GroupSessionTags.StampAccess(metadata.Tags, HostGroupId.Value, AccessLevel.Value));
            string? after = session?.Metadata?.Tags?.Find(t => t.StartsWith("groupaccess:", System.StringComparison.OrdinalIgnoreCase));
            session?.SetVisibility(visibility);
            if (!string.Equals(before, after, System.StringComparison.Ordinal))
                session?.RefreshListing();
        };

        ApplyHiddenFromLists();
        HideFromSessionLists.OnChanged += _ => ApplyHiddenFromLists();
        ApplyMature();
        Mature.OnChanged += _ => ApplyMature();
        StampWorldTags();
        Tags.OnChanged += _ => QueueWorldTags();

        ApplySessionName();
        SessionName.OnChanged += _ => ApplySessionName();
        ApplyMaxUsers();
        MaxUsers.OnChanged += _ => ApplyMaxUsers();
        ApplySessionId();
        SessionId.OnChanged += _ => ApplySessionId();
    }

    // every peer, each one draws or skips people's effects itself
    private void ApplyPeoplesEffects()
    {
        WorldEffectRules.Flipped();
        Components.PostProcessing.Refresh(World);
    }

    private void ApplyStrictWrites()
    {
        if (World?.DataModelPermissions is { } permissions)
            permissions.StrictWorldWrites = StrictWorldWrites.Value;
    }

    // listing mode tag follows Mode. hosting stamps it before a saved worlds settings are in, so a Social or Event
    // save lists as Builder -xlinka
    private void StampModeTag()
    {
        var world = World;
        var session = world?.Session;
        if (world is not { IsAuthority: true } || session?.Metadata?.Tags is not { } tags
            || tags.Contains(WorldModePermissions.ModeTag(Mode.Value)))
            return;
        session.UpdateMetadata(metadata => WorldModePermissions.StampModeTag(metadata.Tags, Mode.Value));
    }

    private void ApplyHiddenFromLists()
    {
        var world = World;
        if (world is { IsAuthority: true })
            world.Session?.SetHiddenFromLists(HideFromSessionLists.Value);
    }

    // listing, LAN beacon and door all read the session flag, so update the host's metadata at once
    private void ApplyMature()
    {
        var world = World;
        if (world is { IsAuthority: true })
            world.Session?.RefreshWorldClaim();
    }

    private bool _tagsQueued;

    // SyncFieldList reports an insertion before the new field has its value.
    private void QueueWorldTags()
    {
        if (_tagsQueued || World is not { IsAuthority: true } world)
            return;
        _tagsQueued = true;
        world.RunInUpdates(1, () =>
        {
            _tagsQueued = false;
            if (!IsDestroyed && ReferenceEquals(world.Configuration, this))
                StampWorldTags();
        });
    }

    // listing tags follow the world's tags, the directory gets them next heartbeat. tags the game writes itself stay
    private void StampWorldTags()
    {
        var world = World;
        var session = world?.Session;
        if (world is not { IsAuthority: true } || session?.Metadata == null)
            return;
        var own = new System.Collections.Generic.List<string>();
        for (int i = 0; i < Tags.Count; i++)
            own.Add(Tags[i]);
        session.UpdateMetadata(metadata => metadata.Tags = WorldTags.Merge(metadata.Tags, own));
    }

    // a guest's world opens as "Unknown", takes the host's id once it arrives
    private void ApplySessionId()
    {
        var world = World;
        string id = SessionId.Value ?? string.Empty;
        if (world != null && !world.IsAuthority && SessionIdentifier.IsValid(id) && world.SessionID.Value != id)
            world.SessionID.Value = id;
    }

    // host, the LAN beacon updates at once, the directory next heartbeat
    // bans go by the worlds record, a rename leaves them where they are
    private void ApplySessionName()
    {
        var world = World;
        string name = SessionName.Value?.Trim() ?? string.Empty;
        if (world == null || name.Length == 0)
            return;
        string old = world.WorldName.Value ?? string.Empty;
        if (!string.Equals(old, name, System.StringComparison.Ordinal))
            world.WorldName.Value = name;
        var session = world.Session;
        if (world.IsAuthority && session?.Metadata != null
            && !string.Equals(session.Metadata.Name, name, System.StringComparison.Ordinal))
            session.UpdateMetadata(metadata => metadata.Name = name);
    }

    // the door counts against this and the listing shows it
    private void ApplyMaxUsers()
    {
        var world = World;
        var session = world?.Session;
        if (world is not { IsAuthority: true } || session?.Metadata == null)
            return;
        int max = System.Math.Max(1, MaxUsers.Value);
        if (session.Metadata.MaxUsers != max)
            session.UpdateMetadata(metadata => metadata.MaxUsers = max);
    }

    private void PublishTickRate()
    {
        int rate = NetworkTickRate.Value;
        if (rate <= 0)
            rate = DefaultTickRate;
        World?.Session?.Sync?.SetSyncRate(System.Math.Clamp(rate, MinTickRate, MaxTickRate));
    }

    // group-hosted world advertises publicly on any group tier, members must find it before the door refuses others
    // group tier with no HostGroupId has no door behind it, stays silent, not published to the directory -xlinka
    internal static SessionVisibility ToVisibility(World.WorldAccessLevel level, bool hostedForGroup = false)
    {
        bool groupTier = level == World.WorldAccessLevel.GroupMembers
            || level == World.WorldAccessLevel.GroupPlus;
        if (groupTier && hostedForGroup)
            return SessionVisibility.Public;

        return level switch
        {
            World.WorldAccessLevel.Private => SessionVisibility.Private,
            World.WorldAccessLevel.LAN => SessionVisibility.LAN,
            World.WorldAccessLevel.Contacts or World.WorldAccessLevel.ContactsPlus
                or World.WorldAccessLevel.GroupMembers or World.WorldAccessLevel.GroupPlus
                => SessionVisibility.Contacts,
            _ => SessionVisibility.Public,
        };
    }
}
