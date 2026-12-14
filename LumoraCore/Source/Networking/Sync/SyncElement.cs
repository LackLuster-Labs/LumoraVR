// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using System.IO;
using LumoraLogger = Lumora.Core.Logging.Logger;
using Lumora.Core;

namespace Lumora.Core.Networking.Sync;

public abstract class SyncElement : IWorldElement, IDisposable, IInitializable, ISyncMember, ILinkable
{
    protected int _flags;

    private int _modificationLevel;

    private ILinkRef? _directLink;
    private ILinkRef? _inheritedLink;

    protected World _world = null!;
    protected RefID _referenceID;

    private int _memberIndex;
    private string? _memberName;
    private ulong _version;

    protected IWorldElement? _parent;

    public IWorldElement? Parent
    {
        get => _parent;
        protected set => _parent = value;
    }

    protected SyncElement()
    {
        IsDrivable = true;
        IsInInitPhase = true;
    }

    // base throws so a member type with no Save override gets caught at save
    public virtual Persistence.DataTreeNode Save(Persistence.SaveControl control)
        => throw new NotSupportedException($"{GetType().Name} does not support persistence.");

    public virtual void Load(Persistence.DataTreeNode node, Persistence.LoadControl control)
        => throw new NotSupportedException($"{GetType().Name} does not support persistence.");

    public virtual void Initialize(World world, IWorldElement? parent)
    {
        if (world == null)
            throw new ArgumentNullException(nameof(world));

        Parent = parent;
        IsInInitPhase = true;

        // allocate the RefID before setting World
        ReferenceID = world.ReferenceController.AllocateID();
        if (ReferenceID.IsLocalID)
            IsLocalElement = true;

        World = world;
        world.ReferenceController.RegisterObject(this);
        
        world.SyncController?.RegisterSyncElement(this);

        WasChanged = true;
    }

    protected enum InternalFlags
    {
        IsInitialized = 0,
        IsDisposed,
        IsLocalElement,
        IsSyncDirty,
        WasChanged,
        IsInInitPhase,
        HasInitializableChildren,
        NonPersistent,
        IsDrivable,
        IsLoading,
        IsWithinHookCallback,
        ModificationBlocked,
        DriveErrorLogged,
        // 13-17 are NOT free, 13-15 ConflictingSyncElement (IsValid/IsHostOnly/DirectAccessOnly), 16 SyncRef,
        // 17 LinkBase. a base-class flag there reads back as another class's state. keep this bloody map current -xlinka
        ValueCameFromData = 18,
        HasInboundRules = 19,
        IsConfigLocked = 20,
        ConfigLockWarned = 21,
        // 22 belongs to ConflictingSyncElement (OwnUserOnly)
        UiState = 23,
        // 24 belongs to ConflictingSyncElement
        HostKept = 25,
        // 26 belongs to SyncRef, 27-28 to ConflictingSyncElement, 29+ available for derived classes
    }

    public World World
    {
        get => _world;
        protected set
        {
            _world = value;
            SetFlag((int)InternalFlags.IsInitialized, value != null);
        }
    }

    public RefID ReferenceID
    {
        get => _referenceID;
        protected set => _referenceID = value;
    }

    public ulong RefIdNumeric => (ulong)ReferenceID;

    internal void SetWorldAndReference(World world, RefID id)
    {
        ReferenceID = id;
        World = world;
        if (ReferenceID.IsLocalID)
        {
            MarkLocalElement();
        }
    }

    // does NOT allocate a RefID, for FullBatch decode
    internal void InitializeFromReplicator(World world, IWorldElement? parent, RefID assignedId)
    {
        if (world == null)
            throw new ArgumentNullException(nameof(world));

        Parent = parent;
        IsInInitPhase = true;

        ReferenceID = assignedId;
        if (ReferenceID.IsLocalID)
            IsLocalElement = true;

        World = world;
        world.ReferenceController.RegisterObject(this);

        world.SyncController?.RegisterSyncElement(this);

        WasChanged = true;
    }

    protected bool GetFlag(int flag) => (_flags & (1 << flag)) != 0;

    protected void SetFlag(int flag, bool value)
    {
        if (value)
            _flags |= (1 << flag);
        else
            _flags &= ~(1 << flag);
    }

    public bool IsInitialized => GetFlag((int)InternalFlags.IsInitialized);
    public bool IsDisposed { get => GetFlag((int)InternalFlags.IsDisposed); protected set => SetFlag((int)InternalFlags.IsDisposed, value); }
    public bool IsLocalElement { get => GetFlag((int)InternalFlags.IsLocalElement); protected set => SetFlag((int)InternalFlags.IsLocalElement, value); }
    public bool IsSyncDirty { get => GetFlag((int)InternalFlags.IsSyncDirty); protected set => SetFlag((int)InternalFlags.IsSyncDirty, value); }
    public bool WasChanged { get => GetFlag((int)InternalFlags.WasChanged); protected set => SetFlag((int)InternalFlags.WasChanged, value); }
    public bool IsInInitPhase { get => GetFlag((int)InternalFlags.IsInInitPhase); protected set => SetFlag((int)InternalFlags.IsInInitPhase, value); }
    public bool HasInitializableChildren { get => GetFlag((int)InternalFlags.HasInitializableChildren); protected set => SetFlag((int)InternalFlags.HasInitializableChildren, value); }
    public bool NonPersistent { get => GetFlag((int)InternalFlags.NonPersistent); protected set => SetFlag((int)InternalFlags.NonPersistent, value); }
    public bool IsDrivable { get => GetFlag((int)InternalFlags.IsDrivable); protected set => SetFlag((int)InternalFlags.IsDrivable, value); }
    public bool IsLoading { get => GetFlag((int)InternalFlags.IsLoading); internal set => SetFlag((int)InternalFlags.IsLoading, value); }
    public bool IsWithinHookCallback { get => GetFlag((int)InternalFlags.IsWithinHookCallback); protected set => SetFlag((int)InternalFlags.IsWithinHookCallback, value); }
    public bool ModificationBlocked { get => GetFlag((int)InternalFlags.ModificationBlocked); protected set => SetFlag((int)InternalFlags.ModificationBlocked, value); }
    public bool DriveErrorLogged { get => GetFlag((int)InternalFlags.DriveErrorLogged); protected set => SetFlag((int)InternalFlags.DriveErrorLogged, value); }

    // cache rule presence so unrestricted members avoid virtual validation calls - xlinka
    public bool HasInboundRules { get => GetFlag((int)InternalFlags.HasInboundRules); private set => SetFlag((int)InternalFlags.HasInboundRules, value); }

    protected void MarkInboundRules() => HasInboundRules = true;

    // CONFIG LOCK
    // refuses every write from inside the world, host included, unless a WorldConfigEdit scope is open
    // load and network apply pass under IsLoading, constructor defaults in init. MarkHostOnly covers only the wire -xlinka
    public bool IsConfigLocked { get => GetFlag((int)InternalFlags.IsConfigLocked); private set => SetFlag((int)InternalFlags.IsConfigLocked, value); }

    private bool ConfigLockWarned { get => GetFlag((int)InternalFlags.ConfigLockWarned); set => SetFlag((int)InternalFlags.ConfigLockWarned, value); }

    public void MarkConfigLocked()
    {
        IsConfigLocked = true;
        MarkInboundRules();
    }

    public bool AllowsConfigWrite
        => !IsConfigLocked || WorldConfigEdit.IsOpen || IsLoading || IsWithinHookCallback || IsInInitPhase;

    protected bool ConfigLockRefuses(string operation)
    {
        if (AllowsConfigWrite)
            return false;

        if (!ConfigLockWarned)
        {
            ConfigLockWarned = true;
            LumoraLogger.Warn(
                $"Config lock: refused {operation} on '{ParentHierarchyToString()}' - world configuration is "
                + "editable only from the Session dashboard.");
        }
        return true;
    }

    // track whether the member came from a save or peer. A cleared link is an edit, so attach-time defaults
    // must not restore it. Only members absent from older saves receive their new defaults - xlinka
    public bool ValueCameFromData { get => GetFlag((int)InternalFlags.ValueCameFromData); internal set => SetFlag((int)InternalFlags.ValueCameFromData, value); }

    // running world = mark to send, peers only get marked changes. world being built = join state carries it, quiet
    // host-only member = a guests loaded copy stays on the guest -xlinka
    protected virtual bool LoadReplicates
        => World?.State == Lumora.Core.World.WorldState.Running && (World.IsAuthority || !IsConfigLocked);

    public bool IsPersistent => !NonPersistent;
    public bool IsDestroyed => IsDisposed;
    public bool GenerateSyncData => !IsLocalElement && World?.State == World.WorldState.Running;

    public virtual bool IsValid => true;

    // LINKING
    // ResolveActiveLink stays a METHOD cos a public property cant override a protected one
    // and `public new ILinkRef? ActiveLink` hides the base so every drive gate binds to an always-null property,
    // fucking C# -xlinka
    protected virtual ILinkRef? ResolveActiveLink() => _inheritedLink ?? _directLink;

    public ILinkRef? ActiveLink => ResolveActiveLink();

    public ILinkRef? DirectLink => _directLink;

    public ILinkRef? InheritedLink => _inheritedLink;

    public virtual IEnumerable<ILinkable>? LinkableChildren => null;

    public virtual void Link(ILinkRef link)
    {
        _directLink = link;
        if (ReferenceEquals(link, ResolveActiveLink()))
        {
            UpdateLinkHierarchy(link);
        }
        OnLinkStateChanged();
    }

    public virtual void InheritLink(ILinkRef link)
    {
        _inheritedLink = link;
        UpdateLinkHierarchy(link);
        OnLinkStateChanged();
    }

    public virtual void ReleaseLink(ILinkRef link)
    {
        if (ReferenceEquals(_directLink, link))
        {
            _directLink = null;
            UpdateLinkHierarchy(link);
            OnLinkStateChanged();
        }
    }

    public virtual void ReleaseInheritedLink(ILinkRef link)
    {
        if (!ReferenceEquals(_inheritedLink, link))
            throw new InvalidOperationException("Released link does not match the inherited one");

        _inheritedLink = null;
        UpdateLinkHierarchy(link);
        OnLinkStateChanged();
    }

    protected void UpdateLinkHierarchy(ILinkRef changedLink)
    {
        if (IsDisposed)
            return;

        if (changedLink.WasLinkGranted && changedLink.IsDriving)
        {
            // register before invalidating while the link can still be confirmed granted and driving
            // ReleaseLink/ReleaseInheritedLink null the link first so IsDriven is already false like the drain
            // expects -xlinka
            World?.LinkManager?.DriveReleased(this);
            DriveLetGo(changedLink);
        }

        // no sync member type has linkable children, nothing to walk
    }

    // link change notification, element types with a Changed event fire it here
    protected virtual void OnLinkStateChanged()
    {
        WasChanged = true;
    }

    public bool IsLinked => ResolveActiveLink() != null;

    // a write would go nowhere, a driven value is out of sync so only this machine sees it. a hook holding the field
    // is the only way in, it takes the write
    public bool IsHeldAgainstWrites
    {
        get
        {
            var link = ResolveActiveLink();
            return IsDriven && link != null && link.WasLinkGranted && (!link.IsHooking || link.IsModificationAllowed);
        }
    }

    // same for a user edit, except an animator keeps the typed value as the base under its clips
    public bool IsHeldAgainstEdits => IsHeldAgainstWrites && ResolveActiveLink() is not AnyFieldDrive { TakesEdit: not null };

    public AnyFieldDrive? DriveTakingEdits => ResolveActiveLink() as AnyFieldDrive is { TakesEdit: not null } drive ? drive : null;

    // driven values are DERIVED, excluded from value sync both ways in InvalidateSyncElement and
    // ConflictingSyncElement.Validate
    public bool IsDriven
    {
        get
        {
            var link = ResolveActiveLink();
            return link != null && link.IsDriving && IsDrivable;
        }
    }

    public bool IsHooked => ResolveActiveLink()?.IsHooking ?? false;

    protected virtual string Name => GetType().Name;
    
    public abstract SyncMemberType MemberType { get; }

    public virtual string ParentHierarchyToString() => Name;

    // a HOOKED link intercepts the write instead of rejecting it, so it never blocks
    public bool IsBlockedByDrive
    {
        get
        {
            var link = ResolveActiveLink();
            return IsDriven && link != null && link.WasLinkGranted && !link.IsModificationAllowed && !IsHooked;
        }
    }

    protected bool AuthorizeDataModelAccess(
        DataModelPermissionAction action,
        DataModelPermissionSurface surface = DataModelPermissionSurface.SyncElement,
        User? actor = null,
        bool isNetwork = false,
        bool isFullState = false,
        int? index = null,
        object? key = null,
        bool throwOnError = true)
    {
        // read-only actions skip the permission request, the engine never refuses one and building it costs 50 ns of
        // a
        // 55 ns element read, taking the piss. a skinned mesh reads each of its shapes twice every time a weight on
        // it moves -xlinka
        if (Lumora.Warden.PermissionEngine.OnlyReads(action))
        {
            return true;
        }

        var permissions = World?.DataModelPermissions;
        if (permissions == null)
        {
            return true;
        }

        var request = new DataModelPermissionRequest(
            World,
            actor,
            this,
            Parent,
            this,
            surface,
            action,
            isNetwork,
            isFullState,
            index,
            key);

        if (permissions.Authorize(request, out var reason))
        {
            return true;
        }

        if (throwOnError)
        {
            throw new UnauthorizedAccessException(reason ?? "datamodel mutation denied");
        }

        return false;
    }

    protected bool AuthorizeDataModelMutation(
        DataModelPermissionAction action,
        DataModelPermissionSurface surface = DataModelPermissionSurface.SyncElement,
        User? actor = null,
        bool isNetwork = false,
        bool isFullState = false,
        int? index = null,
        object? key = null,
        bool throwOnError = true)
    {
        return AuthorizeDataModelAccess(action, surface, actor, isNetwork, isFullState, index, key, throwOnError);
    }

    protected bool AllowsDataModelMutation(
        DataModelPermissionAction action,
        DataModelPermissionSurface surface,
        User? actor,
        object? key,
        bool unscoped)
    {
        var permissions = World?.DataModelPermissions;
        if (permissions == null)
            return true;

        var request = new DataModelPermissionRequest(
            World,
            actor,
            this,
            Parent,
            this,
            surface,
            action,
            false,
            false,
            null,
            key);
        return permissions.Allows(request, unscoped);
    }

    protected void BeginHook()
    {
        if (IsWithinHookCallback)
            throw new InvalidOperationException("Hook callback entered twice");
        IsWithinHookCallback = true;
    }

    protected void EndHook()
    {
        if (!IsWithinHookCallback)
            throw new InvalidOperationException("Hook callback left without being entered");
        IsWithinHookCallback = false;
    }

    protected void BlockModification()
    {
        if (ModificationBlocked)
            throw new InvalidOperationException("Modification already blocked!");
        ModificationBlocked = true;
    }

    protected void UnblockModification()
    {
        if (!ModificationBlocked)
            throw new InvalidOperationException("Modification not blocked!");
        ModificationBlocked = false;
    }

    public void EndInitPhase()
    {
        if (!IsInInitPhase)
            throw new InvalidOperationException("Setup has finished already");

        if (HasInitializableChildren)
        {
            World?.UpdateManager?.EndInitPhaseInChildren(this);
            HasInitializableChildren = false;
        }

        IsInInitPhase = false;
    }

    protected void RegisterNewInitializable(IInitializable initializable)
    {
        if (initializable == null || World == null)
            return;

        HasInitializableChildren = true;
        World.UpdateManager?.AddInitializableChild(this, initializable);
    }

    protected bool BeginModification(bool throwOnError = true)
    {
        if (ModificationBlocked)
        {
            throw new InvalidOperationException("Modification blocked during callback");
        }

        if (_modificationLevel == 0)
        {
            if (IsDisposed)
            {
                var msg = $"Cannot modify disposed element: {this.ParentHierarchyToString()}";
                if (throwOnError) throw new InvalidOperationException(msg);
                LumoraLogger.Error(msg);
                return false;
            }

            World?.HookManager?.ThreadCheck();

            if (IsBlockedByDrive && !IsLoading && !IsWithinHookCallback && !IsInInitPhase)
            {
                var msg = $"Element {Name} is driven and cannot be modified directly";
                if (throwOnError) throw new InvalidOperationException(msg);
                if (!DriveErrorLogged)
                {
                    DriveErrorLogged = true;
                    LumoraLogger.Warn(msg);
                }
                return false;
            }

            // never throws, ignores throwOnError, undo replay onto a locked member has to no-op not unwind half a batch -xlinka
            if (ConfigLockRefuses("write"))
                return false;

            if (!IsLoading && !IsWithinHookCallback && !IsInInitPhase &&
                !AuthorizeDataModelMutation(
                    DataModelPermissionAction.Write,
                    this is IField ? DataModelPermissionSurface.Field : DataModelPermissionSurface.SyncElement,
                    throwOnError: throwOnError))
            {
                return false;
            }
        }

        _modificationLevel++;
        return true;
    }

    public bool IsWriteAllowed()
        => AuthorizeDataModelMutation(
            DataModelPermissionAction.Write,
            this is IField ? DataModelPermissionSurface.Field : DataModelPermissionSurface.SyncElement,
            throwOnError: false);

    // same check with no logging, for picking a path before writing
    public bool IsWriteAllowedQuietly()
        => AllowsDataModelMutation(
            DataModelPermissionAction.Write,
            this is IField ? DataModelPermissionSurface.Field : DataModelPermissionSurface.SyncElement,
            null,
            null,
            unscoped: false);

    protected void EndModification()
    {
        if (_modificationLevel == 0)
            throw new InvalidOperationException("Not in modification state");
        _modificationLevel--;
    }

    public void InvalidateSyncElement()
    {
        // IsInInitPhase/IsLoading cos elements created during decode mustnt go dirty
        if (IsLocalElement || IsDisposed || IsSyncDirty || IsInInitPhase || IsLoading || !IsValid || !GenerateSyncData)
            return;

        // granted drive, every peer computes this value so sending it would fight the remote computation
        // pairs with ConflictingSyncElement.Validate which ignores inbound and LinkManager which re-broadcasts on
        // release -xlinka
        if (IsDriven && ResolveActiveLink()!.WasLinkGranted)
            return;

        if (World?.SyncController == null)
            return;

        if (ReferenceID.IsNull)
        {
            LumoraLogger.Warn($"SyncElement: Skipping sync for element with null RefID [{GetType().Name}] Parent={Parent?.GetType().Name ?? "null"}");
            return;
        }

        // host with no peers, a plain values delta only gets dropped next cycle after a lock and set insert per
        // write, fucking pointless
        // joiners get full state
        if (World.SyncController.DropFieldDeltas && DeltaIsCurrentValue)
            return;

        IsSyncDirty = true;
        World.SyncController.AddDirtySyncElement(this);
    }

    public void MarkNonPersistent()
    {
        NonPersistent = true;
    }

    // UI state of a control like hover, press, scroll, typed text or a panels view, settable on held or pinned panels
    // role and freeze still decide. list entries follow the list. the controls edited value is judged as an edit -xlinka
    public bool IsUiState => GetFlag((int)InternalFlags.UiState) || (Parent as SyncElement)?.GetFlag((int)InternalFlags.UiState) == true;

    public void MarkUiState() => SetFlag((int)InternalFlags.UiState, true);

    // the host keeps this value for everyone from its components own pass, people writing it get judged as normal
    public bool IsHostKept => GetFlag((int)InternalFlags.HostKept);

    public void MarkHostKept() => SetFlag((int)InternalFlags.HostKept, true);

    public void MarkNonDrivable()
    {
        IsDrivable = false;
    }

    public void MarkLocalElement()
    {
        IsLocalElement = true;
    }

    #region Encoding/Decoding

    // ops only apply against the exact base, receiver refuses the whole record if its count differs
    // base captured when a mutation opens the delta window and held till encode, count from before every op in it
    // INDEX-addressed only, key-addressed collections change on every peer at once so a shared count rejects valid ops -xlinka
    private int _deltaBaseCount;
    private bool _deltaBaseCaptured;

    // call BEFORE mutating on every path that can make a delta record, repeat calls in the same window are ignored
    protected void CaptureDeltaBase(int currentCount)
    {
        if (_deltaBaseCaptured)
            return;
        _deltaBaseCaptured = true;
        _deltaBaseCount = currentCount;
    }

    protected void ResetDeltaBase()
    {
        _deltaBaseCaptured = false;
        _deltaBaseCount = 0;
    }

    internal virtual bool DeltaIsCurrentValue => false;

    private uint _lastDeltaCycle;
    internal const uint HotCycles = 16;

    internal bool StampDelta(ulong cycle)
    {
        uint now = (uint)cycle | 1u;
        bool hot = _lastDeltaCycle != 0 && now - _lastDeltaCycle <= HotCycles;
        _lastDeltaCycle = now;
        return hot;
    }

    internal void DropDelta()
    {
        IsSyncDirty = false;
        InternalClearDirty();
        ResetDeltaBase();
    }

    // count the delta window started from, live count when no mutation opened one cos an element can encode dirty
    // with no op recorded
    protected int GetDeltaBaseCount(int currentCount) => _deltaBaseCaptured ? _deltaBaseCount : currentCount;

    protected void WriteDeltaBaseCount(BinaryWriter writer, int currentCount)
        => writer.Write7BitEncoded((ulong)GetDeltaBaseCount(currentCount));

    // throws before any op applies, the session layer turns that into a full re-encode of this element
    protected void ReadAndCheckDeltaBaseCount(BinaryReader reader, int localCount)
    {
        int senderCount = (int)reader.Read7BitEncoded();
        if (senderCount != localCount)
        {
            throw new ElementResyncRequiredException(
                ReferenceID,
                $"{GetType().Name} {ReferenceID}: delta base count {senderCount} but local count is {localCount}");
        }
    }

    protected bool ReadDeltaBaseCountMatches(BinaryReader reader, int localCount)
        => (int)reader.Read7BitEncoded() == localCount;


    public virtual void EncodeFull(BinaryWriter writer, BinaryMessageBatch outboundMessage)
    {
        EncodeFull(writer, outboundMessage, forFullBatch: false);
    }

    // forFullBatch skips the authority check
    public virtual void EncodeFull(BinaryWriter writer, BinaryMessageBatch outboundMessage, bool forFullBatch)
    {
        if (!forFullBatch)
        {
            if (World == null || !World.IsAuthority)
                throw new InvalidOperationException("Only the authority writes a full state");
            if (IsSyncDirty)
                throw new InvalidOperationException("Full state asked for while changes are still pending");
        }

        // non-authority = network send, the Authorize escape lets a peer encode its optimistic change and host
        // re-validates
        // authority = NOT a network send, that resolves a null actor and denies every bloody host delta and joiner
        // full state -xlinka
        bool nonAuthority = World == null || !World.IsAuthority;
        AuthorizeDataModelAccess(
            DataModelPermissionAction.Serialize | DataModelPermissionAction.Replicate,
            actor: nonAuthority ? null : World?.LocalUser,
            isNetwork: nonAuthority,
            isFullState: forFullBatch);
        InternalEncodeFull(writer, outboundMessage);
    }

    public virtual void DecodeFull(BinaryReader reader, BinaryMessageBatch inboundMessage)
    {
        DecodeFull(reader, inboundMessage, forFullBatch: false);
    }

    // forFullBatch skips the authority check
    public virtual void DecodeFull(BinaryReader reader, BinaryMessageBatch inboundMessage, bool forFullBatch)
    {
        if (!forFullBatch)
        {
            if (World == null || World.IsAuthority)
                throw new InvalidOperationException("The authority never reads a full state");
        }

        // try/finally so a decode throwing part-way cant leave IsLoading stuck
        // a stuck flag is silent and permanent, kills this elements dirty marking and skips its permission gate all
        // session, nasty as fuck -xlinka
        IsLoading = true;
        try
        {
            InternalDecodeFull(reader, inboundMessage);
            InternalClearDirty();
            ResetDeltaBase();
        }
        finally
        {
            IsLoading = false;
        }
        ValueCameFromData = true;
    }

    public virtual void EncodeDelta(BinaryWriter writer, BinaryMessageBatch outboundMessage)
    {
        bool nonAuthority = World == null || !World.IsAuthority;
        AuthorizeDataModelAccess(
            DataModelPermissionAction.Serialize | DataModelPermissionAction.Replicate,
            actor: nonAuthority ? null : World?.LocalUser,
            isNetwork: nonAuthority);
        InternalEncodeDelta(writer, outboundMessage);
        IsSyncDirty = false;
        InternalClearDirty();
        ResetDeltaBase();
    }

    public virtual void DecodeDelta(BinaryReader reader, BinaryMessageBatch inboundMessage)
    {
        if (IsSyncDirty)
        {
            // client side the authority wins, clear dirty and apply. elements can get marked dirty during init
            if (World != null && !World.IsAuthority)
            {
                IsSyncDirty = false;
                InternalClearDirty();
            }
            else
            {
                throw new InvalidOperationException("Delta arrived while local changes are still pending");
            }
        }

        // same as DecodeFull, a collection refusing its delta on a base-count mismatch throws out of here by design
        // and mustnt strand the flag
        IsLoading = true;
        try
        {
            InternalDecodeDelta(reader, inboundMessage);
        }
        finally
        {
            IsLoading = false;
        }
        ValueCameFromData = true;
    }

    protected abstract void InternalEncodeFull(BinaryWriter writer, BinaryMessageBatch outboundMessage);
    protected abstract void InternalDecodeFull(BinaryReader reader, BinaryMessageBatch inboundMessage);
    protected abstract void InternalEncodeDelta(BinaryWriter writer, BinaryMessageBatch outboundMessage);
    protected abstract void InternalDecodeDelta(BinaryReader reader, BinaryMessageBatch inboundMessage);
    protected abstract void InternalClearDirty();

    #endregion

    #region Validation

    public virtual MessageValidity Validate(BinaryMessageBatch syncMessage, BinaryReader reader, List<ValidationGroup.Rule> rules)
    {
        return MessageValidity.Valid;
    }

    // AUTHORITY-side per-member rule, only with MarkInboundRules, a plain field pays a bit test. reader can read
    // freely, decode re-seeks. `rules` = cross-record conditions ValidationGroup resolves after all records
    // Conflict refuses, record dropped and authority sends current value. NEVER throw, ValidateDeltaMessages catches -xlinka
    protected virtual MessageValidity ValidateInboundWrite(
        BinaryMessageBatch inboundMessage, BinaryReader reader, List<ValidationGroup.Rule> rules)
        => MessageValidity.Valid;

    // shared validate entry, gated on the flag so a rule-less member never makes the virtual call
    protected MessageValidity RunInboundRules(
        BinaryMessageBatch inboundMessage, BinaryReader reader, List<ValidationGroup.Rule> rules)
        => HasInboundRules ? ValidateInboundWrite(inboundMessage, reader, rules) : MessageValidity.Valid;

    // peer only mints in its own byte, below the script fence
    // ownership reads the byte so an element in another users byte passes as that users -xlinka
    protected bool IsCreatableBySender(User? sender, in RefID id)
    {
        if (sender != null && id.GetUserByte() == sender.AllocationID.Value
            && World?.ReferenceController?.BelowScriptFence(id) != false)
            return true;

        return false;
    }

    public virtual void Invalidate()
    {
        InvalidateSyncElement();
    }

    protected virtual void DriveLetGo(ILinkRef link) => Invalidate();

    public virtual void Confirm(ulong confirmSyncTime)
    {
        IsSyncDirty = false;
        WasChanged = false;
        DriveErrorLogged = false;
    }

    #endregion

    #region ISyncMember Implementation

    public int MemberIndex
    {
        get => _memberIndex;
        set => _memberIndex = value;
    }

    string? ISyncMember.Name
    {
        get => _memberName ?? Name;
        set => _memberName = value;
    }

    bool ISyncMember.IsDirty
    {
        get => IsSyncDirty;
        set => IsSyncDirty = value;
    }

    public ulong Version
    {
        get => _version;
        set => _version = value;
    }

    void ISyncMember.Encode(BinaryWriter writer)
    {
        AuthorizeDataModelAccess(DataModelPermissionAction.Serialize);
        InternalEncodeDelta(writer, null!);
    }

    void ISyncMember.Decode(BinaryReader reader)
    {
        InternalDecodeDelta(reader, null!);
    }

    public virtual object? GetValueAsObject() => null;

    #endregion

    #region Trash Support

    // for deletes the authority may reject that need restoring
    public void MoveToTrash(ulong tick)
    {
        World?.ReferenceController?.MoveToTrash(this, tick);
    }

    public static bool RestoreFromTrash(World world, RefID id)
    {
        return world?.ReferenceController?.RestoreFromTrash(id) ?? false;
    }

    public static IWorldElement TryRetrieveFromTrash(World world, ulong tick, RefID id)
    {
        return (world?.ReferenceController?.TryRetrieveFromTrash(tick, id)) ?? null!;
    }

    public static void DeleteFromTrash(World world, RefID id)
    {
        world?.ReferenceController?.DeleteFromTrash(id);
    }

    #endregion

    #region Disposal

    public virtual void Dispose()
    {
        // unregister the entry's fields too. Leaving them registered puts orphaned material and animation values
        // in full batches, where joining peers cannot attach them - xlinka
        if (MemberType == SyncMemberType.Object)
            DisposeEntryMembers();

        World?.ReferenceController?.UnregisterObject(this);
        World?.SyncController?.UnregisterSyncElement(this);

        _directLink = null;
        _inheritedLink = null;
        IsDisposed = true;
        _parent = null;
        World = null!;
    }

    // the readonly member fields discovery gave the entry. one already gone is left be cos a list disposed twice throws
    private void DisposeEntryMembers()
    {
        foreach (var (_, member) in Worker.InnerMembers(this))
        {
            if (member is SyncElement { IsDisposed: true })
                continue;
            member.Dispose();
        }
    }

    public void Destroy()
    {
        Dispose();
    }

    #endregion
}

public enum MessageValidity
{
    Valid,
    Invalid,
    Conflict,
    Ignore
}

