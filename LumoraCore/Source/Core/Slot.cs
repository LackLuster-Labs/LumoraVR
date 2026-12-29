// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading.Tasks;
using Lumora.Core.Assets;
using Lumora.Core.Components;
using Lumora.Core.Math;
using Lumora.Core.Networking.Sync;
using Lumora.Core.Persistence;
using Lumora.Warden;

namespace Lumora.Core;

public class Slot : ContainerWorker<Component>, IImplementable<IHook<Slot>>, IChangeable, IInitializable, IPermissionGrabSurface
{
    #region Fields

    private readonly List<Slot> _children = new();
    private readonly List<Slot> _localChildren = new();
    // which of the parent's two child lists holds this slot, so neither gets walked to find out
    private Slot? _filedUnder;
    private bool _filedLocal;
    private readonly List<Component> _components = new();

    private ReadOnlyListView<Component>? _componentsReadOnly;
    private ReadOnlyListView<Slot>? _childrenReadOnly;
    private ReadOnlyListView<Slot>? _localChildrenReadOnly;
    private Slot _parent = null!;
    private bool _isRemoved;

    private int _transformDirty = 0;
    private float4x4 _cachedTRS = float4x4.Identity;
    private float4x4 _cachedLocalToWorld = float4x4.Identity;
    private float4x4 _cachedWorldToLocal = float4x4.Identity;
    private float3 _cachedGlobalPosition = float3.Zero;
    private floatQ _cachedGlobalRotation = floatQ.Identity;
    private float3 _cachedGlobalScale = float3.One;

    private const int DIRTY_TRS = 1;
    private const int DIRTY_LOCAL_TO_WORLD = 2;
    private const int DIRTY_WORLD_TO_LOCAL = 4;
    private const int DIRTY_GLOBAL_POSITION = 8;
    private const int DIRTY_GLOBAL_ROTATION = 16;
    private const int DIRTY_GLOBAL_SCALE = 32;
    private const int DIRTY_ALL_GLOBAL = DIRTY_LOCAL_TO_WORLD | DIRTY_WORLD_TO_LOCAL |
                                          DIRTY_GLOBAL_POSITION | DIRTY_GLOBAL_ROTATION | DIRTY_GLOBAL_SCALE;

    private readonly Queue<Action> _scheduledActions = new();
    private readonly object _scheduleLock = new();

    #endregion

    #region Events

    public event Action<IChangeable> Changed = null!;

    public event Action<Slot, Slot> OnChildAdded = null!;

    public event Action<Slot, Slot> OnChildRemoved = null!;

    public event Action<Slot, Component> OnComponentAdded = null!;

    public event Action<Slot, Component> OnComponentRemoved = null!;

    public event Action<Slot, Slot, Slot> OnParentChanged = null!;

    public event Action<Slot, bool> OnActiveChanged = null!;

    public event Action<Slot, string> OnNameChanged = null!;

    public event Action<Slot> ChildOrderChanged = null!;

    // event aliases for UI code
    public event Action<Slot> ActiveChanged = null!;
    public event Action<Slot> ParentChanged = null!;

    public event Action<Slot> PersistentChanged = null!;

    public event Action<Slot> OrderOffsetChanged = null!;

    // fires before children and components are torn down
    public event Action<Slot> OnPrepareDestroy = null!;

    // deferred, once per frame. handlers run before hook updates so a re-drive takes effect the same frame
    // move cascade stops at a stale uncomputed slot so compute the listeners transform here, it walks parents too -xlinka
    private Action<Slot>? _worldTransformChanged;

    // colliders here a cast should see where the slot is now, a move hands the slot to the next cast to place first
    internal int QueryColliders;

    public event Action<Slot> WorldTransformChanged
    {
        add
        {
            _worldTransformChanged += value;
            EnsureValidLocalToWorld();
        }
        remove => _worldTransformChanged -= value;
    }

    public event Action<Slot> SubtreeStructureChanged = null!;

    // bubbles to the root, ancestors with no listener cost one null check each
    private void RaiseSubtreeStructureChanged()
    {
        System.Threading.Interlocked.Increment(ref s_structureEpoch);
        var current = this;
        while (current != null)
        {
            current.SubtreeStructureChanged?.Invoke(this);
            current = current._parent;
        }
    }

    #endregion

    #region Sync Fields

    public readonly Sync<string> Name = new();

    [NameOverride("Parent")]
    public readonly SyncRef<Slot> ParentSlotRef = new();

    public readonly Sync<string> Tag = new();

    [NameOverride("Active")]
    public readonly Sync<bool> ActiveSelf = new();

    [NameOverride("Persistent")]
    [NonPersistent]
    public readonly Sync<bool> Persistent = new();

    [NameOverride("Position")]
    public readonly Sync<float3> LocalPosition = new();

    [NameOverride("Rotation")]
    public readonly Sync<floatQ> LocalRotation = new();

    [NameOverride("Scale")]
    public readonly Sync<float3> LocalScale = new();

    [NameOverride("OrderOffset")]
    public readonly Sync<long> OrderOffset = new();

    // PERMISSION GATE VIEW
    // a grab writes parent and pose on the slot not the grab component, so only those four can be grab traffic
    // and only what this slots grab moves, carried all four or hinge rotation. the rest stays owner-gated -xlinka

    internal Components.ISlotGrabSurface? GrabSurface
    {
        get
        {
            Components.ISlotGrabSurface? first = null;
            for (int i = 0; i < _components.Count; i++)
            {
                var component = _components[i];
                if (component is not Components.ISlotGrabSurface surface || component.IsDestroyed || !component.Enabled.Value)
                    continue;
                if (surface.CurrentHolder != null)
                    return surface;
                first ??= surface;
            }
            return first;
        }
    }

    bool IPermissionGrabSurface.AllowsGrab => GrabSurface?.AllowsGrab ?? false;

    bool IPermissionGrabSurface.AllowsGrabBy(IPermissionActor actor) => GrabSurface?.AllowsGrabBy(actor) ?? false;

    bool IPermissionGrabSurface.AllowsCarryBy(IPermissionActor actor) => GrabSurface?.AllowsCarryBy(actor) ?? true;

    bool IPermissionGrabSurface.AllowsSteal => GrabSurface?.AllowsSteal ?? false;

    IPermissionActor? IPermissionGrabSurface.CurrentHolder => GrabSurface?.CurrentHolder;

    IPermissionActor? IPermissionGrabSurface.Placer => GrabSurface?.Placer;

    GrabWriteKind IPermissionGrabSurface.ClassifyGrabWrite(IPermissionTarget? member)
    {
        bool transformOrParent =
            ReferenceEquals(member, ParentSlotRef) ||
            ReferenceEquals(member, LocalPosition) ||
            ReferenceEquals(member, LocalRotation) ||
            ReferenceEquals(member, LocalScale);
        return transformOrParent && GrabSurface is { } surface && surface.MovesSlotMember(this, member!)
            ? GrabWriteKind.Transform
            : GrabWriteKind.None;
    }

    public Sync<string> SlotName => Name;

    #endregion

    #region Properties

    public ulong RefIdNumeric => (ulong)ReferenceID;

    public override bool IsPersistent => Persistent.Value;

    public bool IsProtected { get; private set; }

    // stays true while a destroy strips the panel's components ahead of the slot
    public bool IsPanel { get; internal set; }

    // on or under a panel left open in the world. a saved world's own persistent panels don't count
    public bool IsInOpenPanel
    {
        get
        {
            for (var slot = this; slot != null && !slot.IsRootSlot; slot = slot.Parent)
            {
                if (slot.IsPanel && !slot.Persistent.Value)
                    return true;
            }
            return false;
        }
    }

    // Persistent counts as forced on by MarkProtected forcePersistent. the Persistent field stays writable so
    // serializers have to respect this
    public bool ForcedPersistent { get; private set; }

    public void MarkProtected(bool forcePersistent = false)
    {
        IsProtected = true;
        if (forcePersistent)
        {
            ForcedPersistent = true;
            if (!Persistent.Value)
                Persistent.Value = true;
        }
        _parent?.MarkProtected(forcePersistent);
    }

    // THE WORLD ROOT
    // host included, no disable, move, unparent, copy or destroy. members host-only, non-drivable, config-locked
    // MarkProtected covers Destroy, DestroyPreservingAssets and RemoveFromHierarchy. Name and Tag stay writable by
    // hand, flows are refused both, see ScriptSlotWrites.Editable -xlinka
    internal void MarkAsWorldRoot()
    {
        MarkProtected();

        LockRootMember(ActiveSelf);
        LockRootMember(Persistent);
        LockRootMember(LocalPosition);
        LockRootMember(LocalRotation);
        LockRootMember(LocalScale);
        LockRootMember(OrderOffset);
        LockRootMember(ParentSlotRef);
    }

    private static void LockRootMember(ConflictingSyncElement member)
    {
        member.MarkHostOnly();
        member.MarkNonDrivable();
        member.MarkConfigLocked();
    }

    // one Warn per refusal reason per slot, a retrying tool like a drag proposing a reparent every frame would spam
    // the same line to hell
    private int _rootRefusalWarned;

    private bool RefuseOnRoot(string operation, int reasonBit)
    {
        if (!IsRootSlot)
            return false;
        if ((_rootRefusalWarned & reasonBit) == 0)
        {
            _rootRefusalWarned |= reasonBit;
            Logging.Logger.Warn($"Slot: refused {operation} on the world root - the world root is fixed for the session.");
        }
        return true;
    }

    private const int RootRefusalDestroy = 1 << 0;
    private const int RootRefusalStrip = 1 << 1;
    private const int RootRefusalDuplicate = 1 << 2;
    private const int RootRefusalReparent = 1 << 3;
    private const int RootRefusalRemove = 1 << 4;

    // read ActiveUserRoot dont climb. a slot with its own UserRoot ignores propagation -xlinka
    public UserRoot ActiveUserRoot { get; private set; } = null!;

    public User ActiveUser => (ActiveUserRoot?.ActiveUser) ?? null!;

    public event Action<Slot> ActiveUserRootChanged = null!;

    internal void RegisterUserRoot(UserRoot userRoot)
    {
        if (userRoot == null || userRoot == ActiveUserRoot)
            return;

        if (ActiveUserRoot != null
            && ActiveUserRoot.Slot != null
            && userRoot.Slot != null
            && ActiveUserRoot.Slot != userRoot.Slot
            && ActiveUserRoot.Slot.IsDescendantOf(userRoot.Slot))
        {
            return;
        }

        ActiveUserRoot = userRoot;
        PropagateActiveUserRootToChildren();
        ActiveUserRootChanged?.Invoke(this);
    }

    internal void UnregisterUserRootHierarchy(UserRoot userRoot)
    {
        if (userRoot == null || userRoot != ActiveUserRoot)
            return;

        ActiveUserRoot = null!;
        PropagateActiveUserRootToChildren();
        ActiveUserRootChanged?.Invoke(this);
    }

    private void RefreshActiveUserRootFromParent()
    {
        // slots with their own UserRoot keep their ref, parent propagation skips them
        if (ActiveUserRoot != null && ActiveUserRoot.Slot == this)
            return;

        var inherited = _parent?.ActiveUserRoot;
        if (inherited == ActiveUserRoot)
            return;

        ActiveUserRoot = inherited!;
        PropagateActiveUserRootToChildren();
        ActiveUserRootChanged?.Invoke(this);
    }

    private void PropagateActiveUserRootToChildren()
    {
        foreach (var child in _children)
            child.RefreshActiveUserRootFromParent();
        foreach (var child in _localChildren)
            child.RefreshActiveUserRootFromParent();
    }

    public override IEnumerable<IWorldElement> GetReferencedObjects(bool assetRefOnly, bool persistentOnly = true)
    {
        if (ParentSlotRef?.Target != null && (!persistentOnly || ParentSlotRef.Target.IsPersistent))
            yield return ParentSlotRef.Target;

        foreach (var component in _components)
        {
            if (!persistentOnly || component.IsPersistent)
                yield return component;
        }

        foreach (var child in _children)
        {
            if (!persistentOnly || child.IsPersistent)
                yield return child;
        }
    }

    public IHook<Slot> Hook { get; private set; } = null!;

    IHook IImplementable.Hook => Hook;

    Slot IImplementable.Slot => this;

    public override bool IsRemoved => _isRemoved;

    public ReadOnlyListView<Slot> Children => _childrenReadOnly ??= new ReadOnlyListView<Slot>(_children);

    public ReadOnlyListView<Slot> LocalChildren => _localChildrenReadOnly ??= new ReadOnlyListView<Slot>(_localChildren);

    public int ChildCount => _children.Count;

    public int LocalChildCount => _localChildren.Count;

    public new ReadOnlyListView<Component> Components => _componentsReadOnly ??= new ReadOnlyListView<Component>(_components);

    public new int ComponentCount => _components.Count;

    public bool IsRootSlot => World != null && ReferenceEquals(World.RootSlot, this);

    public bool HasPendingParent => _parent == null && ParentSlotRef != null && !ParentSlotRef.Value.IsNull;

    // sync members decode separately from slots so the parent is unknown till ParentSlotRef decodes
    public bool IsParentUnknown => _parent == null && ParentSlotRef != null && ParentSlotRef.IsInInitPhase;

    // unlike IsRootSlot, false for slots waiting on parent resolution AND slots whose ParentSlotRef hasn't decoded yet
    public bool IsTrueRootSlot => _parent == null &&
        ParentSlotRef != null &&
        !ParentSlotRef.IsInInitPhase &&
        ParentSlotRef.Value.IsNull;

    public Slot Root
    {
        get
        {
            var current = this;
            while (current._parent != null)
                current = current._parent;
            return current;
        }
    }

    public int Depth
    {
        get
        {
            int depth = 0;
            var current = _parent;
            while (current != null)
            {
                depth++;
                current = current._parent;
            }
            return depth;
        }
    }

    public int SiblingIndex => _parent?._children.IndexOf(this) ?? 0;

    public Slot ObjectRoot
    {
        get
        {
            var current = this;
            while (current != null)
            {
                if (current.GetComponent<ObjectRoot>() != null)
                    return current;
                if (current._parent == null)
                    return current;
                current = current._parent;
            }
            return this;
        }
    }

    public bool IsUnderLocalUser
    {
        get
        {
            var userRoot = ActiveUserRoot;
            return userRoot != null && userRoot.ActiveUser == World?.LocalUser;
        }
    }

    // authority alone is not enough: a guest avatar can sit at the world root while loading.
    // only claim world content or content whose owner left, or the host can take a guest's fields - xlinka
    public bool HostSetsUp
    {
        get
        {
            var world = World;
            if (world is not { IsAuthority: true } || IsDestroyed)
                return false;
            if (IsLocalElement || ReferenceID.IsAuthorityID)
                return true;
            byte maker = ReferenceID.GetUserByte();
            return !RefIDConstants.IsValidUserByte(maker) || world.LocalUser?.HoldsByte(maker) == true
                || world.UserHoldingByte(maker) == null;
        }
    }

    // cached on ActiveUserRoot, UserRoot.OnAwake registers through Slot.RegisterUserRoot -xlinka
    public UserRoot GetUserRoot() => ActiveUserRoot;

    #endregion

    #region Parent Property

    public new Slot Parent
    {
        get => _parent;
        set => SetParent(value, preserveGlobalTransform: false);
    }

    // writes ParentSlotRef, which drives network sync and the internal update. warns on a parent change during init
    public void SetParent(Slot newParent, bool preserveGlobalTransform = false)
    {
        if (IsRemoved)
        {
            return;
        }

        // root cant move. null target resolves to the root further down, silent no-op. otherwise the whole world ends
        // up hung off a prop -xlinka
        if (IsRootSlot && newParent != null && !ReferenceEquals(newParent, this))
        {
            RefuseOnRoot("reparent", RootRefusalReparent);
            return;
        }

        if (_parent == newParent)
        {
            return;
        }

        if (IsInInitPhase && newParent != null && !newParent.IsInInitPhase)
        {
            throw new InvalidOperationException("A slot keeps its parent until it has finished setting up");
        }

        if (newParent == null && World != null)
        {
            newParent = World.RootSlot;
        }

        // a destroyed slot never reads as removed, that flag is only RemoveFromHierarchy. its id went out to every peer
        // as a parent nobody has, then this machine wrote the root over it a moment later -xlinka
        if (newParent != null && (newParent.IsRemoved || newParent.IsDestroyed))
        {
            Logging.Logger.Warn($"Trying to assign a removed parent for slot '{Name?.Value}', resetting to root.");
            newParent = World?.RootSlot!;
        }

        // no self-parent, the descendant check misses it. a self-reference reaches synced ParentSlotRef, peers decode
        // a
        // self-parent and the slot briefly sits in its own child list, cursed. world root lands here through the
        // null-parent fallback -xlinka
        if (ReferenceEquals(newParent, this))
        {
            return;
        }

        if (newParent != null && newParent.IsDescendantOf(this))
        {
            return;
        }

        // a holder's own part going into a market item that takes added parts is marked theirs before any gate looks
        if (newParent != null && !IsInInitPhase && World is { } marking && Security.ItemSeals.CountIn(marking) > 0)
            Security.ItemSeals.MarkAdding(this, newParent, Security.ItemSeals.ActingAccount(marking));

        // no parenting onto another users body without consent. the write targets this slots parent so the gate cant
        // see the body unless checked here. your own body can still sit in another users seat -xlinka
        if (newParent != null && !IsInInitPhase && World?.DataModelPermissions is { } gate && !gate.AllowsPlacingUnder(this, newParent))
            return;

        // a part of another users protected item stays in it, consent lets them change it not carry it off -xlinka
        if (newParent != null && !IsInInitPhase && World is { } here
            && Security.ItemSeals.RefusesTakingOut(this, newParent, Security.ItemSeals.ActingAccount(here), out var keeping))
        {
            Security.ItemSeals.TellKept(here, keeping);
            return;
        }

        // one owners Avatar Protection per thing, nobody elses goes into it or around it. engine work passes -xlinka
        if (newParent != null && !IsInInitPhase && World is { } stackWorld && !Lumora.Warden.PermissionEngine.InSystemBypass
            && Security.ItemSeals.WouldStack(this, newParent) is { } stacked)
        {
            Security.ItemSeals.TellStacked(stackWorld, stacked);
            return;
        }

        float3 globalPos = float3.Zero;
        floatQ globalRot = floatQ.Identity;
        float3 globalScale = float3.One;

        if (preserveGlobalTransform)
        {
            globalPos = GlobalPosition;
            globalRot = GlobalRotation;
            globalScale = GlobalScale;
        }

        // fires OnParentSlotRefChanged, which updates _parent and the child lists and raises events
        ParentSlotRef.Target = newParent!;

        InvalidateGlobalTransforms();

        if (preserveGlobalTransform && newParent != null)
        {
            GlobalPosition = globalPos;
            GlobalRotation = globalRot;
            GlobalScale = globalScale;
        }
    }

    public bool TrySetParent(Slot newParent, bool preserveGlobalTransform = true)
    {
        if (IsRemoved || IsDestroyed)
            return false;

        newParent ??= World?.RootSlot!;
        if (newParent == null || newParent.IsRemoved || newParent.IsDestroyed)
            return false;

        if (ReferenceEquals(newParent, this) || newParent.IsDescendantOf(this))
            return false;

        if (ReferenceEquals(_parent, newParent))
            return true; // already there, nothing refused

        if (IsInInitPhase && !newParent.IsInInitPhase)
            return false;

        if (!AuthorizeStructuralChange(World, DataModelPermissionAction.ReferenceWrite,
                DataModelPermissionSurface.Slot, this, _parent, throwOnError: false))
        {
            return false;
        }

        try
        {
            SetParent(newParent, preserveGlobalTransform);
        }
        catch (Exception ex)
        {
            Logging.Logger.Warn($"Slot.TrySetParent: '{Name?.Value}' -> '{newParent.Name?.Value}' refused: {ex.Message}");
            return false;
        }

        return ReferenceEquals(_parent, newParent);
    }

    // parents up to root, -1 when root isn't above this slot. like Depth but against any slot
    public int ComputeHierarchyDepth(Slot root)
    {
        int depth = 0;
        var current = this;
        while (current != null && !ReferenceEquals(current, root))
        {
            depth++;
            current = current._parent;
        }
        return current == null ? -1 : depth;
    }

    #endregion

    #region Active State

    private static int s_activeEpoch;
    private int _activeEpoch = -1;
    private bool _activeCached;

    private static void ActiveStateMoved() => System.Threading.Interlocked.Increment(ref s_activeEpoch);

    internal static int ActiveEpoch => System.Threading.Volatile.Read(ref s_activeEpoch);

    // bumped when any slot reparents or leaves the tree. cached walks up the tree check it before trusting the hit
    private static int s_hierarchyEpoch;

    internal static int HierarchyEpoch => System.Threading.Volatile.Read(ref s_hierarchyEpoch);

    // bumped when any component or slot is added or removed, or children reorder
    // cached component searches above or below a slot check it before trusting the hit
    private static int s_structureEpoch;

    internal static int StructureEpoch => System.Threading.Volatile.Read(ref s_structureEpoch);

    // the slot part of the structure epoch only: a child added, removed or put in a new place. a name search caches
    // on it, every component made anywhere in a world threw a graph's Find Child results away and walked the world
    // again - xlinka
    private static int s_childrenEpoch;

    internal static int ChildrenEpoch => System.Threading.Volatile.Read(ref s_childrenEpoch);

    private static void ChildrenMoved() => System.Threading.Interlocked.Increment(ref s_childrenEpoch);

    // bumped on any slot name or tag change, cached name/tag searches check it too
    private static int s_labelEpoch;

    internal static int LabelEpoch => System.Threading.Volatile.Read(ref s_labelEpoch);

    public bool IsActive
    {
        get
        {
            int epoch = System.Threading.Volatile.Read(ref s_activeEpoch);
            if (_activeEpoch == epoch)
                return _activeCached;
            bool active = ActiveSelf.Value && (_parent?.IsActive ?? true);
            _activeCached = active;
            _activeEpoch = epoch;
            return active;
        }
    }

    public bool IsActiveAndEnabled => IsActive && !IsDestroyed && !_isRemoved;

    private void PropagateActiveChangedToDescendants()
    {
        foreach (var child in Children)
            PropagateActiveChangedToChild(child);
        foreach (var child in LocalChildren)
            PropagateActiveChangedToChild(child);
    }

    private static void PropagateActiveChangedToChild(Slot child)
    {
        if (child == null || child.IsDestroyed || !child.ActiveSelf.Value)
            return;
        child.OnActiveChanged?.Invoke(child, child.IsActive);
        child.ActiveChanged?.Invoke(child);
        child.PropagateActiveChangedToDescendants();
    }

    public void SetActive(bool active, bool recursive = false)
    {
        // the field's handler raises the change for this slot and everything under it
        ActiveSelf.Value = active;

        if (recursive)
        {
            foreach (var child in _children)
                child.SetActive(active, true);
            foreach (var child in _localChildren)
                child.SetActive(active, true);
        }
    }

    // this machine only and the slot stays active so components run and colliders collide. never replicated or saved -xlinka
    public bool IsLocallyHidden => _localHides != 0;

    [System.Flags]
    public enum LocalHide : byte
    {
        Other = 1,
        StandIn = 2,
        // past the viewers avatar budget, nothing drawn and its files let go, see AvatarBudget
        Parked = 4,
    }

    private LocalHide _localHides;

    // platform draws this slot at its simulated body, between physics steps too, so pose writes don't queue a flush
    // the code that sets it also clears it and puts the node back on the slot pose. never replicated, never saved
    public bool NodePoseDriven { get; set; }

    // no renderer under this slot so pose writes queue no flush and the node stays put, cut loose from its parent
    // set by the owning skeleton, clearing writes the pose in full. never replicated, never saved -xlinka
    public bool NodePoseUnused
    {
        get => _nodePoseUnused;
        set
        {
            if (_nodePoseUnused == value)
                return;
            _nodePoseUnused = value;
            QueueHookUpdate();
        }
    }

    private volatile bool _nodePoseUnused;

    public int PoseWrites { get; private set; }

    public void SetLocallyHidden(bool hidden) => SetLocallyHidden(LocalHide.Other, hidden);

    public void SetLocallyHidden(LocalHide reason, bool hidden)
    {
        var next = hidden ? _localHides | reason : _localHides & ~reason;
        if (next == _localHides)
            return;
        bool was = _localHides != 0;
        _localHides = next;
        if (was != (next != 0))
            QueueHookUpdate();
    }

    public bool IsLocallyHiddenFor(LocalHide reason) => (_localHides & reason) != 0;

    #endregion

    #region Transform Properties

    public float3 Position
    {
        get => LocalPosition.Value;
        set => LocalPosition.Value = value;
    }

    public floatQ Rotation
    {
        get => LocalRotation.Value;
        set => LocalRotation.Value = value;
    }

    public floatQ Quaternion
    {
        get => LocalRotation.Value;
        set => LocalRotation.Value = value;
    }

    public float3 Scale
    {
        get => LocalScale.Value;
        set => LocalScale.Value = value;
    }

    public float3 GlobalPosition
    {
        get
        {
            if ((_transformDirty & DIRTY_GLOBAL_POSITION) != 0)
            {
                EnsureValidLocalToWorld();
                _cachedGlobalPosition = new float3(_cachedLocalToWorld.c3.x, _cachedLocalToWorld.c3.y, _cachedLocalToWorld.c3.z);
                _transformDirty &= ~DIRTY_GLOBAL_POSITION;
            }
            return _cachedGlobalPosition;
        }
        set
        {
            if (_parent == null)
            {
                LocalPosition.Value = value;
                _cachedGlobalPosition = value;
                _transformDirty &= ~DIRTY_GLOBAL_POSITION;
                return;
            }

            var parentScale = _parent.GlobalScale;
            var invParentRot = _parent.GlobalRotation.Inverse;
            var delta = value - _parent.GlobalPosition;
            var unrotated = invParentRot * delta;

            float3 safeScale = new float3(
                parentScale.x == 0 ? 1 : parentScale.x,
                parentScale.y == 0 ? 1 : parentScale.y,
                parentScale.z == 0 ? 1 : parentScale.z
            );

            LocalPosition.Value = new float3(
                unrotated.x / safeScale.x,
                unrotated.y / safeScale.y,
                unrotated.z / safeScale.z
            );

            if ((_parent._transformDirty & DIRTY_ALL_GLOBAL) == 0)
            {
                _cachedGlobalPosition = value;
                _transformDirty &= ~DIRTY_GLOBAL_POSITION;
            }
        }
    }

    public floatQ GlobalRotation
    {
        get
        {
            if ((_transformDirty & DIRTY_GLOBAL_ROTATION) != 0)
            {
                _cachedGlobalRotation = _parent == null
                    ? LocalRotation.Value
                    : _parent.GlobalRotation * LocalRotation.Value;
                _transformDirty &= ~DIRTY_GLOBAL_ROTATION;
            }
            return _cachedGlobalRotation;
        }
        set
        {
            if (_parent == null)
            {
                LocalRotation.Value = value;
                _cachedGlobalRotation = value;
                _transformDirty &= ~DIRTY_GLOBAL_ROTATION;
                return;
            }
            LocalRotation.Value = _parent.GlobalRotation.Inverse * value;
            if ((_parent._transformDirty & DIRTY_GLOBAL_ROTATION) == 0)
            {
                _cachedGlobalRotation = value;
                _transformDirty &= ~DIRTY_GLOBAL_ROTATION;
            }
        }
    }

    // skips hand-edit checks per step. a linked position or rotation still goes through its ordinary setter
    public void SetSimulatedPose(in float3 position, in floatQ rotation)
    {
        float3 local = position;
        floatQ localRotation = rotation;
        if (_parent != null)
        {
            var parentScale = _parent.GlobalScale;
            var inverse = _parent.GlobalRotation.Inverse;
            var unrotated = inverse * (position - _parent.GlobalPosition);
            local = new float3(
                unrotated.x / (parentScale.x == 0 ? 1 : parentScale.x),
                unrotated.y / (parentScale.y == 0 ? 1 : parentScale.y),
                unrotated.z / (parentScale.z == 0 ? 1 : parentScale.z));
            localRotation = inverse * rotation;
        }
        if (!LocalPosition.SetSimulatedValue(local))
            LocalPosition.Value = local;
        if (!LocalRotation.SetSimulatedValue(localRotation))
            LocalRotation.Value = localRotation;
        if (_parent == null || (_parent._transformDirty & DIRTY_ALL_GLOBAL) == 0)
        {
            _cachedGlobalPosition = position;
            _cachedGlobalRotation = rotation;
            _transformDirty &= ~(DIRTY_GLOBAL_POSITION | DIRTY_GLOBAL_ROTATION);
        }
    }

    public void SetGlobalPositionSilently(float3 value)
    {
        if (_parent == null)
        {
            LocalPosition.SetValueSilently(value, change: true);
            _cachedGlobalPosition = value;
            _transformDirty &= ~DIRTY_GLOBAL_POSITION;
            return;
        }

        var parentScale = _parent.GlobalScale;
        var invParentRot = _parent.GlobalRotation.Inverse;
        var delta = value - _parent.GlobalPosition;
        var unrotated = invParentRot * delta;

        float3 safeScale = new float3(
            parentScale.x == 0 ? 1 : parentScale.x,
            parentScale.y == 0 ? 1 : parentScale.y,
            parentScale.z == 0 ? 1 : parentScale.z
        );

        LocalPosition.SetValueSilently(new float3(
            unrotated.x / safeScale.x,
            unrotated.y / safeScale.y,
            unrotated.z / safeScale.z
        ), change: true);

        if ((_parent._transformDirty & DIRTY_ALL_GLOBAL) == 0)
        {
            _cachedGlobalPosition = value;
            _transformDirty &= ~DIRTY_GLOBAL_POSITION;
        }
    }

    // no field sync delta, see SetGlobalPositionSilently -xlinka
    public void SetGlobalRotationSilently(floatQ value)
    {
        if (_parent == null)
        {
            LocalRotation.SetValueSilently(value, change: true);
            _cachedGlobalRotation = value;
            _transformDirty &= ~DIRTY_GLOBAL_ROTATION;
            return;
        }
        LocalRotation.SetValueSilently(_parent.GlobalRotation.Inverse * value, change: true);
        if ((_parent._transformDirty & DIRTY_GLOBAL_ROTATION) == 0)
        {
            _cachedGlobalRotation = value;
            _transformDirty &= ~DIRTY_GLOBAL_ROTATION;
        }
    }

    // no field sync delta, see SetGlobalPositionSilently -xlinka
    public void SetGlobalScaleSilently(float3 value)
    {
        if (_parent == null)
        {
            LocalScale.SetValueSilently(value, change: true);
            _cachedGlobalScale = value;
            _transformDirty &= ~DIRTY_GLOBAL_SCALE;
            return;
        }

        var parentScale = _parent.GlobalScale;
        LocalScale.SetValueSilently(new float3(
            value.x / (parentScale.x == 0 ? 1 : parentScale.x),
            value.y / (parentScale.y == 0 ? 1 : parentScale.y),
            value.z / (parentScale.z == 0 ? 1 : parentScale.z)
        ), change: true);

        if ((_parent._transformDirty & DIRTY_GLOBAL_SCALE) == 0)
        {
            _cachedGlobalScale = value;
            _transformDirty &= ~DIRTY_GLOBAL_SCALE;
        }
    }

    public float3 GlobalScale
    {
        get
        {
            if ((_transformDirty & DIRTY_GLOBAL_SCALE) != 0)
            {
                if (_parent == null)
                {
                    _cachedGlobalScale = LocalScale.Value;
                }
                else
                {
                    var parentScale = _parent.GlobalScale;
                    var local = LocalScale.Value;
                    _cachedGlobalScale = new float3(parentScale.x * local.x, parentScale.y * local.y, parentScale.z * local.z);
                }
                _transformDirty &= ~DIRTY_GLOBAL_SCALE;
            }
            return _cachedGlobalScale;
        }
        set
        {
            if (_parent == null)
            {
                LocalScale.Value = value;
                _cachedGlobalScale = value;
                _transformDirty &= ~DIRTY_GLOBAL_SCALE;
                return;
            }

            var parentScale = _parent.GlobalScale;
            float3 safeParentScale = new float3(
                parentScale.x == 0 ? 1 : parentScale.x,
                parentScale.y == 0 ? 1 : parentScale.y,
                parentScale.z == 0 ? 1 : parentScale.z
            );

            LocalScale.Value = new float3(
                value.x / safeParentScale.x,
                value.y / safeParentScale.y,
                value.z / safeParentScale.z
            );

            if ((_parent._transformDirty & DIRTY_GLOBAL_SCALE) == 0)
            {
                _cachedGlobalScale = value;
                _transformDirty &= ~DIRTY_GLOBAL_SCALE;
            }
        }
    }

    public float4x4 LocalTransform
    {
        get
        {
            EnsureValidTRS();
            return _cachedTRS;
        }
    }

    public float4x4 GlobalTransform
    {
        get
        {
            EnsureValidLocalToWorld();
            return _cachedLocalToWorld;
        }
    }

    public float4x4 LocalToWorld
    {
        get
        {
            EnsureValidLocalToWorld();
            return _cachedLocalToWorld;
        }
    }

    public float4x4 WorldToLocal
    {
        get
        {
            EnsureValidWorldToLocal();
            return _cachedWorldToLocal;
        }
    }

    public float3 Forward => GlobalRotation * float3.Forward;

    public float3 Right => GlobalRotation * float3.Right;

    public float3 Up => GlobalRotation * float3.Up;

    public float3 Backward => GlobalRotation * float3.Backward;

    public float3 Left => GlobalRotation * float3.Left;

    public float3 Down => GlobalRotation * float3.Down;

    #endregion

    #region Transform Methods

    private void InvalidateTransformCache()
    {
        _transformDirty |= DIRTY_TRS;
        InvalidateGlobalTransforms();
    }

    private void InvalidateGlobalTransforms()
    {
        // before the dirty early-return so this slot always registers, the queue dedups
        if (_worldTransformChanged != null)
            World?.UpdateManager?.RegisterMovedSlot(this);
        else if (QueryColliders != 0)
            World?.UpdateManager?.RegisterMovedColliderSlot(this);

        if ((_transformDirty & DIRTY_ALL_GLOBAL) == DIRTY_ALL_GLOBAL)
            return;

        _transformDirty |= DIRTY_ALL_GLOBAL;

        foreach (var child in _children)
            child.InvalidateGlobalTransforms();
        foreach (var child in _localChildren)
            child.InvalidateGlobalTransforms();
    }

    // a transform worked out away from the slot, like a body solve on a worker, starts from what this slot holds and
    // lands
    // back the same way, dirty bits and cached values, so the next read here gives what this slot would have worked
    // out
    // itself. the locals have to already be the ones it was worked out from -xlinka
    internal void ReadTransformState(out int dirty, out float4x4 trs, out float4x4 localToWorld, out float4x4 worldToLocal,
        out float3 position, out floatQ rotation, out float3 scale)
    {
        dirty = _transformDirty;
        trs = _cachedTRS;
        localToWorld = _cachedLocalToWorld;
        worldToLocal = _cachedWorldToLocal;
        position = _cachedGlobalPosition;
        rotation = _cachedGlobalRotation;
        scale = _cachedGlobalScale;
    }

    internal void TakeTransformState(int dirty, in float4x4 trs, in float4x4 localToWorld, in float4x4 worldToLocal,
        in float3 position, in floatQ rotation, in float3 scale)
    {
        _transformDirty = dirty;
        _cachedTRS = trs;
        _cachedLocalToWorld = localToWorld;
        _cachedWorldToLocal = worldToLocal;
        _cachedGlobalPosition = position;
        _cachedGlobalRotation = rotation;
        _cachedGlobalScale = scale;
    }

    // a write that ended up changing nothing still dirtied everything below on the way, so that has to happen here too
    internal void DropTransformCache() => InvalidateTransformCache();

    internal void FireWorldTransformChanged()
    {
        EnsureValidLocalToWorld();
        _worldTransformChanged?.Invoke(this);
    }

    private void EnsureValidTRS()
    {
        if ((_transformDirty & DIRTY_TRS) != 0)
        {
            _cachedTRS = float4x4.TRS(LocalPosition.Value, LocalRotation.Value, LocalScale.Value);
            _transformDirty &= ~DIRTY_TRS;
        }
    }

    private void EnsureValidLocalToWorld()
    {
        if ((_transformDirty & DIRTY_LOCAL_TO_WORLD) != 0)
        {
            if (_parent == null)
            {
                EnsureValidTRS();
                _cachedLocalToWorld = _cachedTRS;
            }
            else
            {
                _parent.EnsureValidLocalToWorld();
                EnsureValidTRS();
                _cachedLocalToWorld = _parent._cachedLocalToWorld * _cachedTRS;
            }
            _transformDirty &= ~DIRTY_LOCAL_TO_WORLD;
        }
    }

    private void EnsureValidWorldToLocal()
    {
        if ((_transformDirty & DIRTY_WORLD_TO_LOCAL) != 0)
        {
            EnsureValidLocalToWorld();
            _cachedWorldToLocal = _cachedLocalToWorld.Inverse;
            _transformDirty &= ~DIRTY_WORLD_TO_LOCAL;
        }
    }

    public float3 GlobalPointToLocal(float3 globalPoint)
    {
        EnsureValidWorldToLocal();
        return _cachedWorldToLocal.MultiplyPoint(globalPoint);
    }

    public float3 GlobalPointToLocal(in float3 globalPoint)
    {
        EnsureValidWorldToLocal();
        return _cachedWorldToLocal.MultiplyPoint(in globalPoint);
    }

    public float3 LocalPointToGlobal(float3 localPoint)
    {
        EnsureValidLocalToWorld();
        return _cachedLocalToWorld.MultiplyPoint(localPoint);
    }

    public float3 LocalPointToGlobal(in float3 localPoint)
    {
        EnsureValidLocalToWorld();
        return _cachedLocalToWorld.MultiplyPoint(in localPoint);
    }

    public float3 GlobalDirectionToLocal(float3 globalDirection)
    {
        EnsureValidWorldToLocal();
        return _cachedWorldToLocal.MultiplyVector(globalDirection);
    }

    public float3 LocalDirectionToGlobal(float3 localDirection)
    {
        EnsureValidLocalToWorld();
        return _cachedLocalToWorld.MultiplyVector(localDirection);
    }

    public floatQ GlobalRotationToLocal(floatQ globalRotation)
    {
        return GlobalRotation.Inverse * globalRotation;
    }

    public floatQ LocalRotationToGlobal(floatQ localRotation)
    {
        return GlobalRotation * localRotation;
    }

    public float3 LocalVectorToGlobal(in float3 localVector)
        => IsRootSlot ? localVector : LocalToWorld.MultiplyVector(in localVector);

    public float3 GlobalVectorToLocal(in float3 globalVector)
        => IsRootSlot ? globalVector : WorldToLocal.MultiplyVector(in globalVector);

    // ── Scale conversions ───────────────────────────────────────────────────────

    public float3 LocalScaleToGlobal(in float3 localScale)
        => IsRootSlot ? localScale : localScale * GlobalScale;

    public float3 GlobalScaleToLocal(in float3 globalScale)
        => IsRootSlot ? globalScale : globalScale / GlobalScale;

    // averages the components after converting
    public float LocalScaleToGlobal(float localScale)
        => IsRootSlot ? localScale : AvgComponent(LocalScaleToGlobal(new float3(localScale, localScale, localScale)));

    // averages the components after converting
    public float GlobalScaleToLocal(float globalScale)
        => IsRootSlot ? globalScale : AvgComponent(GlobalScaleToLocal(new float3(globalScale, globalScale, globalScale)));

    // PARENT-SPACE CONVERSIONS (this slot's local space to and from its parent's space)

    public float3 LocalPointToParent(in float3 localPoint)
        => IsRootSlot ? localPoint : LocalTransform.MultiplyPoint(in localPoint);

    public float3 ParentPointToLocal(in float3 parentPoint)
        => IsRootSlot ? parentPoint : LocalTransform.Inverse.MultiplyPoint(in parentPoint);

    public float3 LocalDirectionToParent(in float3 localDirection)
        => IsRootSlot ? localDirection : LocalRotation.Value * localDirection;

    public float3 ParentDirectionToLocal(in float3 parentDirection)
        => IsRootSlot ? parentDirection : LocalRotation.Value.Inverse * parentDirection;

    public float3 LocalVectorToParent(in float3 localVector)
        => IsRootSlot ? localVector : LocalTransform.MultiplyVector(in localVector);

    public float3 ParentVectorToLocal(in float3 parentVector)
        => IsRootSlot ? parentVector : LocalTransform.Inverse.MultiplyVector(in parentVector);

    public floatQ LocalRotationToParent(in floatQ localRotation)
        => IsRootSlot ? localRotation : LocalRotation.Value * localRotation;

    public floatQ ParentRotationToLocal(in floatQ parentRotation)
        => IsRootSlot ? parentRotation : LocalRotation.Value.Inverse * parentRotation;

    public float3 LocalScaleToParent(in float3 localScale)
        => IsRootSlot ? localScale : LocalScale.Value * localScale;

    public float LocalScaleToParent(float localScale)
        => IsRootSlot ? localScale : AvgComponent(LocalScale.Value * new float3(localScale, localScale, localScale));

    // ARBITRARY-SPACE CONVERSIONS (this slot's local space to and from another slot's)
    // built on the cached global/local primitives, shortcuts when the target space is this slot or its direct parent

    public float3 LocalPointToSpace(in float3 localPoint, Slot space)
    {
        if (ReferenceEquals(space, this)) return localPoint;
        if (ReferenceEquals(space, Parent)) return LocalPointToParent(in localPoint);
        return space.GlobalPointToLocal(LocalPointToGlobal(in localPoint));
    }

    public float3 SpacePointToLocal(in float3 spacePoint, Slot space)
    {
        if (ReferenceEquals(space, this)) return spacePoint;
        if (ReferenceEquals(space, Parent)) return ParentPointToLocal(in spacePoint);
        return GlobalPointToLocal(space.LocalPointToGlobal(in spacePoint));
    }

    public float3 LocalDirectionToSpace(in float3 localDirection, Slot space)
        => ReferenceEquals(space, this) ? localDirection : space.GlobalDirectionToLocal(LocalDirectionToGlobal(localDirection));

    public float3 SpaceDirectionToLocal(in float3 spaceDirection, Slot space)
        => ReferenceEquals(space, this) ? spaceDirection : GlobalDirectionToLocal(space.LocalDirectionToGlobal(spaceDirection));

    public float3 LocalVectorToSpace(in float3 localVector, Slot space)
        => ReferenceEquals(space, this) ? localVector : space.GlobalVectorToLocal(LocalVectorToGlobal(in localVector));

    public float3 SpaceVectorToLocal(in float3 spaceVector, Slot space)
        => ReferenceEquals(space, this) ? spaceVector : GlobalVectorToLocal(space.LocalVectorToGlobal(in spaceVector));

    public float3 LocalScaleToSpace(in float3 localScale, Slot space)
        => ReferenceEquals(space, this) ? localScale : space.GlobalScaleToLocal(LocalScaleToGlobal(in localScale));

    public float LocalScaleToSpace(float localScale, Slot space)
        => ReferenceEquals(space, this) ? localScale : space.GlobalScaleToLocal(LocalScaleToGlobal(localScale));

    public float3 SpaceScaleToLocal(in float3 spaceScale, Slot space)
        => ReferenceEquals(space, this) ? spaceScale : GlobalScaleToLocal(space.LocalScaleToGlobal(in spaceScale));

    public float SpaceScaleToLocal(float spaceScale, Slot space)
        => ReferenceEquals(space, this) ? spaceScale : GlobalScaleToLocal(space.LocalScaleToGlobal(spaceScale));

    public floatQ LocalRotationToSpace(in floatQ localRotation, Slot space)
        => ReferenceEquals(space, this) ? localRotation : space.GlobalRotationToLocal(LocalRotationToGlobal(localRotation));

    public floatQ SpaceRotationToLocal(in floatQ spaceRotation, Slot space)
        => ReferenceEquals(space, this) ? spaceRotation : GlobalRotationToLocal(space.LocalRotationToGlobal(spaceRotation));

    public float4x4 GetLocalToSpaceMatrix(Slot space)
        => space.WorldToLocal * LocalToWorld;

    private static float AvgComponent(float3 v) => (v.x + v.y + v.z) / 3f;

    public void LookAt(float3 target, float3? up = null)
    {
        var upVec = up ?? float3.Up;
        var direction = (target - GlobalPosition).Normalized;
        if (direction.LengthSquared > 0.0001f)
        {
            GlobalRotation = floatQ.LookRotation(direction, upVec);
        }
    }

    // euler angles in degrees
    public void Rotate(float3 eulerAngles, bool worldSpace = false)
    {
        const float Deg2Rad = (float)(System.Math.PI / 180.0);
        var rotation = floatQ.FromEuler(eulerAngles * Deg2Rad);
        if (worldSpace)
        {
            GlobalRotation = rotation * GlobalRotation;
        }
        else
        {
            LocalRotation.Value = LocalRotation.Value * rotation;
        }
    }

    public void Translate(float3 translation, bool worldSpace = false)
    {
        if (worldSpace)
        {
            GlobalPosition += translation;
        }
        else
        {
            LocalPosition.Value += translation;
        }
    }

    public void SetLocalTransform(float3 position, floatQ rotation, float3 scale)
    {
        LocalPosition.Value = position;
        LocalRotation.Value = rotation;
        LocalScale.Value = scale;
    }

    public void SetGlobalTransform(float3 position, floatQ rotation, float3 scale)
    {
        GlobalPosition = position;
        GlobalRotation = rotation;
        GlobalScale = scale;
    }

    public void CopyTransformFrom(Slot source, bool global = false)
    {
        if (source == null) return;

        if (global)
        {
            GlobalPosition = source.GlobalPosition;
            GlobalRotation = source.GlobalRotation;
            GlobalScale = source.GlobalScale;
        }
        else
        {
            LocalPosition.Value = source.LocalPosition.Value;
            LocalRotation.Value = source.LocalRotation.Value;
            LocalScale.Value = source.LocalScale.Value;
        }
    }

    public void ResetTransform()
    {
        LocalPosition.Value = float3.Zero;
        LocalRotation.Value = floatQ.Identity;
        LocalScale.Value = float3.One;
    }

    // TRANSFORM BY ANOTHER
    // TRS since matrix round trips lose to shear under non-uniform scale + rotation and fuck up exact values -xlinka

    public void GetTransformedByAnother(Slot other, in float3 globalPosition, in floatQ globalRotation,
        in float3 globalScale, out float3 position, out floatQ rotation, out float3 scale)
    {
        if (other == null)
        {
            position = GlobalPosition;
            rotation = GlobalRotation;
            scale = GlobalScale;
            return;
        }

        var otherRotation = other.GlobalRotation;
        var otherScale = NonZero(other.GlobalScale);
        var inverseOtherRotation = otherRotation.Inverse;

        var relativePosition = (inverseOtherRotation * (GlobalPosition - other.GlobalPosition)) / otherScale;
        var relativeRotation = inverseOtherRotation * GlobalRotation;
        var relativeScale = GlobalScale / otherScale;

        position = globalPosition + globalRotation * (globalScale * relativePosition);
        rotation = globalRotation * relativeRotation;
        scale = globalScale * relativeScale;
    }

    public float4x4 GetTransformedByAnother(Slot other, in float3 globalPosition, in floatQ globalRotation,
        in float3 globalScale)
    {
        GetTransformedByAnother(other, in globalPosition, in globalRotation, in globalScale,
            out var position, out var rotation, out var scale);
        return float4x4.TRS(position, rotation, scale);
    }

    public void TransformByAnother(Slot other, in float3 globalPosition, in floatQ globalRotation,
        in float3 globalScale)
    {
        if (other == null)
            return;

        GetTransformedByAnother(other, in globalPosition, in globalRotation, in globalScale,
            out var position, out var rotation, out var scale);
        SetGlobalTransform(position, rotation, scale);
    }

    private static float3 NonZero(in float3 value) => new float3(
        value.x == 0f ? 1f : value.x,
        value.y == 0f ? 1f : value.y,
        value.z == 0f ? 1f : value.z);

    #endregion

    #region Constructor & Initialization

    public Slot()
    {
        InitializeSyncFields();

        ComponentAdded += HandleComponentAdded;
        ComponentRemoved += HandleComponentRemoved;
        ParentSlotRef.CheckRemoteSets(AllowsRemoteMove);
    }

    // no Spawn domain, a senders own slot cant leave its root. other moves are for the gate and grab rules
    // a parent in the senders byte might be new in the same batch, the registrys Spawn check follows up -xlinka
    private bool AllowsRemoteMove(User? sender, RefID claimed, Slot? newParent)
    {
        var world = World;
        if (world == null || sender == null)
            return true;

        var permissions = world.DataModelPermissions;
        if (newParent != null && permissions != null && !permissions.AllowsPlacingUnder(this, newParent, sender))
            return false;
        // A hand parent can arrive independently of the grabber reference.
        if (world.IsAuthority && global::Lumora.Core.Components.Interaction.Grabber.IsHolderSlot(newParent)
            && !Grabbable.CanCarryAvatar(this, sender))
            return false;
        // the host's half of the same rule, for a client that skips its own
        if (newParent != null && world.IsAuthority
            && Security.ItemSeals.RefusesTakingOut(this, newParent, Security.ItemSeals.AccountOf(sender), out _))
            return false;
        // any sender, merging two owners protected items is how an older one gets ahead of the items own
        if (newParent != null && world.IsAuthority && Security.ItemSeals.WouldStack(this, newParent) != null)
            return false;
        // loose props can be moved about inside a frozen world or by someone who may not build, but the worlds own
        // things only go into a body by a grab, the hand claiming it in this batch or already holding it. pulled under
        // a root any other way a world prop would read as that persons own -xlinka
        if (newParent?.ActiveUserRoot != null && ActiveUserRoot == null && ReferenceID.IsAuthorityID && world.IsAuthority
            && permissions is { Enabled: true } && permissions.FreezesWireFor(sender) && !GrabbedBy(world, sender))
            return false;

        byte senderByte = sender.AllocationID.Value;
        if (ReferenceID.GetUserByte() != senderByte)
            return true;

        if (permissions == null || permissions.AllowsDomain(sender, DataModelPermissionDomain.Spawn))
            return true;

        if (claimed.GetUserByte() == senderByte)
            return true;

        Lumora.Warden.IPermissionTarget? target = newParent;
        return target != null && target.IsUnderActorRoot(sender);
    }

    private bool GrabbedBy(World world, User sender)
    {
        IPermissionGrabSurface surface = this;
        return ReferenceEquals(surface.CurrentHolder, sender) || ((IPermissionWorldFacts)world).BatchClaimsGrab(surface, sender);
    }

    private void InitializeSyncFields()
    {
        Name.Value = "Slot";
        ActiveSelf.Value = true;
        LocalPosition.Value = float3.Zero;
        LocalRotation.Value = floatQ.Identity;
        LocalScale.Value = float3.One;
        Tag.Value = string.Empty;
        Persistent.Value = true;
        OrderOffset.Value = 0;

        ((ISyncMember)Name).Name = "Name";
        ((ISyncMember)ParentSlotRef).Name = "Parent";
        ((ISyncMember)Tag).Name = "Tag";
        ((ISyncMember)ActiveSelf).Name = "Active";
        ((ISyncMember)Persistent).Name = "Persistent";
        ((ISyncMember)LocalPosition).Name = "Position";
        ((ISyncMember)LocalRotation).Name = "Rotation";
        ((ISyncMember)LocalScale).Name = "Scale";
        ((ISyncMember)OrderOffset).Name = "OrderOffset";
        ((ISyncMember)componentCollection).Name = "Components";

        Persistent.MarkNonPersistent();

        LocalPosition.OnChanged += _ =>
        {
            PoseWrites++;
            InvalidateTransformCache();
            if (!NodePoseDriven && !_nodePoseUnused)
                QueueHookUpdate();
        };
        LocalRotation.OnChanged += _ =>
        {
            PoseWrites++;
            InvalidateTransformCache();
            if (!NodePoseDriven && !_nodePoseUnused)
                QueueHookUpdate();
        };
        LocalScale.OnChanged += _ =>
        {
            PoseWrites++;
            InvalidateTransformCache();
            if (!_nodePoseUnused)
                QueueHookUpdate();
        };
        ActiveSelf.OnChanged += _ =>
        {
            ActiveStateMoved();
            OnActiveChanged?.Invoke(this, ActiveSelf.Value);
            ActiveChanged?.Invoke(this);
            PropagateActiveChangedToDescendants();
            OnChanged();
        };
        Name.OnChanged += _ =>
        {
            System.Threading.Interlocked.Increment(ref s_labelEpoch);
            OnNameChanged?.Invoke(this, Name.Value);
            OnChanged();
        };
        Tag.OnChanged += static _ => System.Threading.Interlocked.Increment(ref s_labelEpoch);
        Persistent.OnChanged += _ =>
        {
            PersistentChanged?.Invoke(this);
        };
        OrderOffset.OnChanged += _ =>
        {
            _parent?.Reposition(this);
            OrderOffsetChanged?.Invoke(this);
        };

        ParentSlotRef.OnTargetChange += OnParentSlotRefChanged;

        // value change hook covers ParentSlotRef decoding as RefID.Null for a true root slot, OnTargetChange never
        // fires
        // there with no target to resolve
        ParentSlotRef.OnChanged += OnParentSlotRefValueChanged;
    }

    private void HandleComponentAdded(Component component)
    {
        if (component == null)
            return;

        if (!_components.Contains(component))
        {
            _components.Add(component);
        }

        World?.RegisterComponent(component);
        if (component is SpawnZone zone)
            SpawnZone.Note(World, zone, added: true);
        OnComponentAdded?.Invoke(this, component);
        RaiseSubtreeStructureChanged();
        OnChanged();
    }

    private void HandleComponentRemoved(Component component)
    {
        if (component == null)
            return;

        _components.Remove(component);
        World?.UnregisterComponent(component);
        if (component is SpawnZone zone)
            SpawnZone.Note(World, zone, added: false);
        OnComponentRemoved?.Invoke(this, component);
        RaiseSubtreeStructureChanged();
        OnChanged();
    }

    private void OnParentSlotRefValueChanged(RefID newValue)
    {
        if (Hook != null && !ParentSlotRef.IsInInitPhase)
        {
            QueueHookUpdate();
        }
    }

    // no null-to-RootSlot fallback during batch decode, the real parent may not be registered yet
    private void OnParentSlotRefChanged(SyncRef<Slot> syncRef)
    {
        if (IsDestroyed)
        {
            return;
        }

        if (IsRootSlot)
        {
            // null is the root's own value and saves write it like any member, so every load reports it. nothing
            // wrong, nothing to undo
            if (syncRef.Target == null)
                return;

            Logging.Logger.Warn($"The root slot takes no parent, {syncRef.Target} refused");
            // config-locked member, the fix needs the WorldConfigEdit scope like the engine's own paths
            World?.RunSynchronously(() =>
            {
                using (WorldConfigEdit.Enter())
                    syncRef.Target = null!;
            });
            return;
        }

        var restoreParent = _parent;
        if (restoreParent == null || restoreParent.IsDestroyed)
        {
            restoreParent = World?.RootSlot;
        }

        // a pending id never lands here, only a cleared value or a parent that is gone
        var target = syncRef.Target;
        if (target == null)
        {
            if (World is { RootSlot: not null } world)
            {
                // whether this machine made the change is read now while it is unsent, whether it may write is read
                // when the queued step runs, not mid decode
                bool changedHere = syncRef.WasLastModifiedBy(world.LocalUser);
                world.RunSynchronously(() => FallBackToRoot(syncRef, changedHere));
            }
            return;
        }

        if (target == _parent)
        {
            return;
        }

        if (target == this || target.IsDescendantOf(this))
        {
            Logging.Logger.Warn("New parent is a descendant of this slot, reverting to a safe parent.");
            var resetParent = World?.RootSlot;
            if (restoreParent != null && !restoreParent.IsDescendantOf(this))
            {
                resetParent = restoreParent;
            }

            if (resetParent != null)
            {
                World?.RunSynchronously(() => syncRef.Target = resetParent);
            }
            return;
        }

        MoveUnder(target);
    }

    // queued, a newer parent may have landed since. who writes the root: the machine that made the change, the slots
    // maker or the authority, and only if it may. every other machine wrote it over the owners value too, a fight with
    // refusals on anything sealed or on a body. the rest only lift the slot out of a dead parent and wait -xlinka
    private void FallBackToRoot(SyncRef<Slot> parentRef, bool changedHere)
    {
        var world = World;
        if (IsDestroyed || world?.RootSlot is not { } root || parentRef.State is not (ReferenceState.Null or ReferenceState.Removed))
            return;
        bool decides = IsLocalElement
            || ((world.IsAuthority || IsMintedHere || changedHere) && parentRef.IsWriteAllowedQuietly());
        if (decides)
        {
            Logging.Logger.Warn("Parent went missing, the slot goes under the root");
            parentRef.Target = root;
        }
        else if (_parent == null || _parent.IsDestroyed)
        {
            ReattachLocally(root);
        }
    }

    // local half of a parent change, lists, cached transforms, events, the hook
    private void MoveUnder(Slot target)
    {
        bool wasActive = IsActive;
        var oldParent = _parent;
        if (_parent != null)
        {
            _parent.DetachChildInternal(this);
        }

        target.AttachChildInternal(this);
        _parent = target;
        ActiveStateMoved();
        System.Threading.Interlocked.Increment(ref s_hierarchyEpoch);

        InvalidateTransformCache();
        RefreshActiveUserRootFromParent();
        OnParentChanged?.Invoke(this, oldParent, target);
        ParentChanged?.Invoke(this);

        if (IsActive != wasActive)
        {
            OnActiveChanged?.Invoke(this, IsActive);
            ActiveChanged?.Invoke(this);
            PropagateActiveChangedToDescendants();
        }
        OnChanged();

        if (oldParent == null && Hook != null)
        {
            QueueHookUpdate();
        }
    }

    internal void ReattachLocally(Slot newParent)
    {
        if (IsDestroyed || newParent == null || newParent.IsDestroyed || ReferenceEquals(newParent, _parent)
            || ReferenceEquals(newParent, this) || newParent.IsDescendantOf(this))
            return;
        MoveUnder(newParent);
    }

    public void Initialize(World world)
    {
        if (world == null)
            throw new ArgumentNullException(nameof(world));

        IsInInitPhase = true;
        base.Initialize(world, _parent);
        EndInitializationStageForMembers();

        // mark sync members dirty after registration, values set before Initialize() didnt invalidate since World was null
        if (World?.State == World.WorldState.Running)
        {
            InvalidateSyncMembersForNewSlot();
        }

        AttachToParentLists();

        if (IsRootSlot)
        {
            _transformDirty = 0;
            _cachedTRS = float4x4.TRS(LocalPosition.Value, LocalRotation.Value, LocalScale.Value);
            _cachedLocalToWorld = _cachedTRS;
            _cachedWorldToLocal = _cachedTRS.Inverse;
            _cachedGlobalPosition = LocalPosition.Value;
            _cachedGlobalRotation = LocalRotation.Value;
            _cachedGlobalScale = LocalScale.Value;
        }

        RegisterExistingComponents();
        InitializeHook();
        EndInitPhase();
    }

    // sync thread: defer scene hook initialization to the main thread - xlinka
    internal void InitializeFromReplicator(World world, RefID assignedId)
    {
        if (world == null)
            throw new ArgumentNullException(nameof(world));

        var refController = world.ReferenceController;
        if (refController == null)
        {
            throw new InvalidOperationException("ReferenceController required for replicated slot initialization");
        }

        IsInInitPhase = true;
        refController.AllocationBlockBegin(assignedId);
        try
        {
            base.Initialize(world, _parent);
        }
        finally
        {
            refController.AllocationBlockEnd();
        }

        EndInitializationStageForMembers();

        AttachToParentLists();

        if (IsRootSlot)
        {
            _transformDirty = 0;
            _cachedTRS = float4x4.TRS(LocalPosition.Value, LocalRotation.Value, LocalScale.Value);
            _cachedLocalToWorld = _cachedTRS;
            _cachedWorldToLocal = _cachedTRS.Inverse;
            _cachedGlobalPosition = LocalPosition.Value;
            _cachedGlobalRotation = LocalRotation.Value;
            _cachedGlobalScale = LocalScale.Value;
        }

        // DO NOT call InitializeHook() here, this is the bloody sync thread. hook creation goes to the main thread
        // via
        // World.RunSynchronously
        World?.RunSynchronously(() =>
        {
            if (IsDestroyed || World == null)
                return;

            InitializeHook();
        });

        EndInitPhase();
    }

    private void InvalidateSyncMembersForNewSlot()
    {
        Name?.InvalidateSyncElement();
        ActiveSelf?.InvalidateSyncElement();
        LocalPosition?.InvalidateSyncElement();
        LocalRotation?.InvalidateSyncElement();
        LocalScale?.InvalidateSyncElement();
        Tag?.InvalidateSyncElement();
        Persistent?.InvalidateSyncElement();
        OrderOffset?.InvalidateSyncElement();
        ParentSlotRef?.InvalidateSyncElement();
    }

    private void InitializeHook()
    {
        if (World == null) return;
        if (World.HookTypes.GetHookType(typeof(Slot)) == null) return;

        // in a load scope the platform node is BUILT LATER in budgeted bites while the world is held pre-Running
        // queued in init order (parent before child) so a child's node never looks for a parent node that isn't there yet -xlinka
        if (World.DeferHookCreation)
        {
            World.QueueHookCreation(CreateHook);
            return;
        }

        CreateHook();
    }

    // in a running world a components startup can beat the load-scope queue so build at once, ancestors first
    // the queued creation then no-ops on the Hook != null guard -xlinka
    internal void EnsureHookCreated()
    {
        if (Hook != null || IsDestroyed || _isRemoved || World == null)
            return;
        _parent?.EnsureHookCreated();
        CreateHook();
    }

    private void CreateHook()
    {
        if (IsDestroyed || _isRemoved || World == null || Hook != null)
            return;

        // deferred and network arrivals aren't in hierarchy order, a child can't init its platform node before its
        // ancestor hooks exist
        _parent?.EnsureHookCreated();

        Type hookType = World.HookTypes.GetHookType(typeof(Slot));
        if (hookType == null) return;

        Hook = (IHook<Slot>)Activator.CreateInstance(hookType)!;
        Hook?.AssignOwner(this);
        Hook?.Initialize();
        QueueHookUpdate();
    }

    private void AttachToParentLists()
    {
        if (_parent != null)
        {
            _parent.AttachChildInternal(this);
        }
    }

    private void RegisterExistingComponents()
    {
        if (World == null || _components.Count == 0)
            return;

        var refController = World.ReferenceController;
        if (refController == null)
            return;

        bool needsLocalBlock = IsLocalElement && !refController.IsInLocalAllocation;
        using (refController.ElementAllocationScope(RefID.Null, needsLocalBlock))
        {
            var existing = _components.ToArray();
            _components.Clear();

            foreach (var component in existing)
            {
                if (component == null)
                    continue;

                var key = refController.PeekID();
                componentCollection.Add(key, component, isNewlyCreated: true, skipSync: true);
            }
        }
    }

    #endregion

    #region Scheduling

    public override void RunInUpdates(int updateCount, Action action)
    {
        if (action == null) return;

        if (updateCount <= 0)
        {
            action();
            return;
        }

        World?.RunInUpdates(updateCount, action);
    }

    public override void RunSynchronously(Action action)
    {
        if (action == null) return;
        World?.RunSynchronously(action);
    }

    public void RunNextFrame(Action action)
    {
        RunInUpdates(1, action);
    }

    internal void ProcessScheduledActions()
    {
        lock (_scheduleLock)
        {
            while (_scheduledActions.Count > 0)
            {
                var action = _scheduledActions.Dequeue();
                try
                {
                    action?.Invoke();
                }
                catch (Exception ex)
                {
                    Logging.Logger.Error($"Error in scheduled action: {ex}");
                }
            }
        }
    }

    #endregion

    #region Component Methods

    public T AttachComponent<T>() where T : Component, new()
    {
        if (World == null)
        {
            var component = new T();
            if (!_components.Contains(component))
            {
                _components.Add(component);
            }
            return component;
        }

        return base.AttachComponent<T>();
    }

    public Component AttachComponent(Type componentType)
    {
        if (!typeof(Component).IsAssignableFrom(componentType))
            throw new ArgumentException("Type must derive from Component", nameof(componentType));

        if (World == null)
        {
            var component = (Component)Activator.CreateInstance(componentType)!;
            if (!_components.Contains(component))
            {
                _components.Add(component);
            }
            return component;
        }

        return base.AttachComponent(componentType);
    }

    public T GetOrAttachComponent<T>() where T : Component, new()
    {
        var existing = GetComponent<T>();
        return existing ?? AttachComponent<T>();
    }

    public T GetComponent<T>() where T : Component
    {
        // hot path, the UI hit-test calls this per slot, twice per laser, every frame
        // plain loop, OfType<T>().FirstOrDefault() allocates an iterator EVERY call and across the UI tree thats a
        // shit ton of per-frame GC churn -xlinka
        for (int i = 0; i < _components.Count; i++)
        {
            if (_components[i] is T match)
                return match;
        }
        return null!;
    }

    public Component GetComponent(Type type)
    {
        for (int i = 0; i < _components.Count; i++)
        {
            if (type.IsInstanceOfType(_components[i]))
                return _components[i];
        }
        return null!;
    }

    public IEnumerable<T> GetComponents<T>() where T : Component
    {
        return _components.OfType<T>();
    }

    public IEnumerable<Component> GetAllComponents()
    {
        return _components;
    }

    // unlike GetComponents, works with interface types
    public IEnumerable<T> GetComponentsImplementing<T>() where T : class
    {
        return _components.OfType<T>();
    }

    public bool TryGetComponent<T>(out T component) where T : Component
    {
        component = GetComponent<T>();
        return component != null;
    }

    public T GetComponent<T>(Func<T, bool> predicate) where T : Component
    {
        for (int i = 0; i < _components.Count; i++)
        {
            if (_components[i] is T match && predicate(match))
                return match;
        }
        return null!;
    }

    public T GetComponentInParent<T>(bool includeSelf = true) where T : Component
    {
        if (includeSelf)
        {
            var comp = GetComponent<T>();
            if (comp != null) return comp;
        }

        return (_parent?.GetComponentInParent<T>(true)) ?? null!;
    }

    public T GetComponentInParents<T>(bool includeSelf = true) where T : Component
        => GetComponentInParent<T>(includeSelf);

    // plain loops over both child lists, the child iterator allocates an enumerator per slot walked, about 15 KB a
    // call on a user root, and undo history called it every bloody frame -xlinka
    public T GetComponentInChildren<T>(bool includeSelf = true) where T : Component
    {
        if (includeSelf)
        {
            var comp = GetComponent<T>();
            if (comp != null) return comp;
        }

        for (int i = 0; i < _children.Count; i++)
        {
            var comp = _children[i].GetComponentInChildren<T>(true);
            if (comp != null) return comp;
        }
        for (int i = 0; i < _localChildren.Count; i++)
        {
            var comp = _localChildren[i].GetComponentInChildren<T>(true);
            if (comp != null) return comp;
        }

        return null!;
    }

    // one walk with its own stack, depth first in the same order. nested iterators pass every component up through
    // each ancestor, a fucking 600 ms for a walk on a 196612 slot package -xlinka
    public IEnumerable<T> GetComponentsInChildren<T>(bool includeSelf = true) where T : Component
    {
        if (includeSelf)
        {
            for (int i = 0; i < _components.Count; i++)
            {
                if (_components[i] is T match)
                    yield return match;
            }
        }

        var pending = new Stack<Slot>();
        PushChildren(pending, this);
        while (pending.Count > 0)
        {
            var slot = pending.Pop();
            var components = slot._components;
            for (int i = 0; i < components.Count; i++)
            {
                if (components[i] is T match)
                    yield return match;
            }
            PushChildren(pending, slot);
        }
    }

    private static void PushChildren(Stack<Slot> pending, Slot slot)
    {
        for (int i = slot._localChildren.Count - 1; i >= 0; i--)
            pending.Push(slot._localChildren[i]);
        for (int i = slot._children.Count - 1; i >= 0; i--)
            pending.Push(slot._children[i]);
    }

    // fills a caller-provided list, ideally reused, no iterator state machine + OfType wrapper per slot. the
    // per-frame laser raycast walks the whole world with this -xlinka
    public void GetComponentsInChildren<T>(List<T> results, bool includeSelf = true) where T : Component
    {
        if (includeSelf)
        {
            for (int i = 0; i < _components.Count; i++)
                if (_components[i] is T match) results.Add(match);
        }
        for (int i = 0; i < _children.Count; i++)
            _children[i].GetComponentsInChildren(results, true);
        for (int i = 0; i < _localChildren.Count; i++)
            _localChildren[i].GetComponentsInChildren(results, true);
    }

    public IEnumerable<T> GetComponentsInParent<T>(bool includeSelf = true) where T : Component
    {
        if (includeSelf)
        {
            foreach (var comp in _components.OfType<T>())
                yield return comp;
        }

        if (_parent != null)
        {
            foreach (var comp in _parent.GetComponentsInParent<T>(true))
                yield return comp;
        }
    }

    public T GetComponentInParentsOrChildren<T>() where T : Component
    {
        var comp = GetComponentInParents<T>();
        return comp != null ? comp : GetComponentInChildren<T>(includeSelf: false);
    }

    public T GetComponentInChildrenOrParents<T>() where T : Component
    {
        var comp = GetComponentInChildren<T>();
        return comp != null ? comp : GetComponentInParents<T>(includeSelf: false);
    }

    public void ForeachComponentInParents<T>(Action<T> action, bool includeSelf = true) where T : Component
    {
        foreach (var comp in GetComponentsInParent<T>(includeSelf))
            action(comp);
    }

    // filter is required so the parameterless overloads stay unambiguous, null matches anything
    // disabled = owning slot inactive or the component's Enabled is false

    public T GetComponentInChildren<T>(Predicate<T>? filter, bool excludeDisabled = false) where T : Component
    {
        if (excludeDisabled && !IsActive)
            return null!;
        for (int i = 0; i < _components.Count; i++)
        {
            if (_components[i] is not T comp) continue;
            if (excludeDisabled && !comp.Enabled.Value) continue;
            if (filter == null || filter(comp)) return comp;
        }
        for (int i = 0; i < _children.Count; i++)
        {
            var found = _children[i].GetComponentInChildren<T>(filter, excludeDisabled);
            if (found != null) return found;
        }
        for (int i = 0; i < _localChildren.Count; i++)
        {
            var found = _localChildren[i].GetComponentInChildren<T>(filter, excludeDisabled);
            if (found != null) return found;
        }
        return null!;
    }

    public IEnumerable<T> GetComponentsInChildren<T>(Predicate<T>? filter, bool excludeDisabled = false) where T : Component
    {
        var pending = new Stack<Slot>();
        pending.Push(this);
        while (pending.Count > 0)
        {
            var slot = pending.Pop();
            if (excludeDisabled && !slot.IsActive)
                continue;
            var components = slot._components;
            for (int i = 0; i < components.Count; i++)
            {
                if (components[i] is not T comp)
                    continue;
                if (excludeDisabled && !comp.Enabled.Value)
                    continue;
                if (filter == null || filter(comp))
                    yield return comp;
            }
            PushChildren(pending, slot);
        }
    }

    // by index not OfType, scoped variable lookups walk this up the tree thousands of times a frame and the iterator
    // pair per level was most of a busy worlds script allocations -xlinka
    public T GetComponentInParents<T>(Predicate<T>? filter, bool excludeDisabled = false) where T : Component
    {
        var current = this;
        while (current != null)
        {
            if (!excludeDisabled || current.IsActive)
            {
                var components = current._components;
                for (int i = 0; i < components.Count; i++)
                {
                    if (components[i] is not T comp) continue;
                    if (excludeDisabled && !comp.Enabled.Value) continue;
                    if (filter == null || filter(comp)) return comp;
                }
            }
            current = current._parent;
        }
        return null!;
    }

    public IEnumerable<T> GetComponentsInParent<T>(Predicate<T>? filter, bool excludeDisabled = false) where T : Component
    {
        var current = this;
        while (current != null)
        {
            if (!excludeDisabled || current.IsActive)
            {
                foreach (var comp in current._components.OfType<T>())
                {
                    if (excludeDisabled && !comp.Enabled.Value) continue;
                    if (filter == null || filter(comp)) yield return comp;
                }
            }
            current = current._parent;
        }
    }

    public new void RemoveComponent(Component component)
    {
        if (component == null)
            return;

        base.RemoveComponent(component);
    }

    public void RemoveComponents<T>() where T : Component
    {
        var toRemove = _components.OfType<T>().ToArray();
        foreach (var comp in toRemove)
            RemoveComponent(comp);
    }

    public bool HasComponent<T>() where T : Component
    {
        return _components.OfType<T>().Any();
    }

    public void ForeachComponent(Action<Component> action)
    {
        foreach (var comp in _components)
            action(comp);
    }

    public void ForeachComponentInChildren<T>(Action<T> action, bool includeSelf = true) where T : Component
    {
        if (includeSelf)
        {
            for (int i = 0; i < _components.Count; i++)
            {
                if (_components[i] is T comp)
                    action(comp);
            }
        }

        for (int i = 0; i < _children.Count; i++)
            _children[i].ForeachComponentInChildren(action, true);
        for (int i = 0; i < _localChildren.Count; i++)
            _localChildren[i].ForeachComponentInChildren(action, true);
    }

    #endregion

    #region Persistence

    // serialize polymorphic components and children here, excluding the Components member collection.
    // base serialization still handles [NonPersistent] fields. Saved slots were filtered by Persistent,
    // so the constructor's true default restores that state - xlinka
    protected override bool ShouldSerializeMember(ISyncMember member)
        => !ReferenceEquals(member, componentCollection) && base.ShouldSerializeMember(member);

    public override DataTreeNode Save(SaveControl control)
    {
        var dictionary = SaveOwn(control);

        // child slots recurse, always Slot so no type tag
        var childList = new DataTreeList();
        foreach (var child in Children)
        {
            if (child == null || !control.Writes(child) || control.LeavesOut(child))
                continue;
            childList.Add(child.Save(control));
        }
        dictionary.Add("Children", childList);

        return dictionary;
    }

    // members and components without the children, the undo pen writes those a few at a time - xlinka
    internal DataTreeDictionary SaveOwn(SaveControl control)
    {
        var dictionary = (DataTreeDictionary)base.Save(control);

        // a bone a chain swings on this machine goes in at rest, see SpringChain.RestForSave -xlinka
        if (control.SwungBones != null && control.SwungBones.TryGetValue(this, out var rest))
        {
            if (rest.Turn is { } turn)
                dictionary.AddOrUpdate(GetSyncMemberName(IndexOfMember(LocalRotation)), DataTreeCoder.Encode(turn));
            if (rest.Position is { } position)
                dictionary.AddOrUpdate(GetSyncMemberName(IndexOfMember(LocalPosition)), DataTreeCoder.Encode(position));
        }

        if (control.KeepAll && !Persistent.Value)
            dictionary.Add(SaveControl.TransientKey, true);

        var componentList = new DataTreeList();
        foreach (var component in Components)
        {
            if (component == null || !control.Writes(component) || control.LeavesOut(component))
                continue;
            var entry = WorkerSaveLoad.SaveWorker(component, control);
            if (control.KeepAll && !component.Persistent)
                entry.Add(SaveControl.TransientKey, true);
            componentList.Add(entry);
        }
        dictionary.Add("Components", componentList);
        return dictionary;
    }

    public override void Load(DataTreeNode node, LoadControl control)
    {
        if (node is not DataTreeDictionary dictionary)
            return;

        LoadOwn(dictionary, control);
        ActiveStateMoved();

        if (dictionary.TryGetList("Children") is { } childList)
        {
            foreach (var entry in childList.Children)
            {
                var child = AddSlot(string.Empty);
                child.Load(entry, control);
            }
        }
    }

    // siblings take ids in saved order, as in the full load, so the order comes out the same -xlinka
    internal void LoadShallow(DataTreeNode node, LoadControl control, Queue<(Slot Slot, DataTreeNode Node)> later)
    {
        if (node is not DataTreeDictionary dictionary)
            return;

        LoadOwn(dictionary, control);
        ActiveStateMoved();

        if (dictionary.TryGetList("Children") is { } childList)
        {
            foreach (var entry in childList.Children)
                later.Enqueue((AddSlot(string.Empty), entry));
        }
    }

    private void LoadOwn(DataTreeDictionary dictionary, LoadControl control)
    {
        // members first, maps this slots RefID to its saved GUID
        // root pose, flags and order are config-locked so the scope covers the member pass only, not the subtree -xlinka
        if (IsRootSlot)
        {
            using (WorldConfigEdit.Enter())
                base.Load(dictionary, control);
        }
        else
        {
            base.Load(dictionary, control);
            // a load sets the order offset without a change event, after the slot already took its place
            _parent?.Reposition(this);
            // the pose loads with no change event either, so a pose cached before the load stays stale and so does
            // every slot loaded under it. sounds and colliders read it, lovely -xlinka
            InvalidateTransformCache();
            if (IsTransient(dictionary))
                Persistent.Value = false;
        }

        if (dictionary.TryGetList("Components") is { } componentList)
        {
            foreach (var entry in componentList.Children)
            {
                var (typeName, data) = WorkerSaveLoad.ExtractWorker(entry, control);
                var type = WorkerManager.GetType(typeName);
                if (type == null || !typeof(Component).IsAssignableFrom(type))
                {
                    Lumora.Core.Logging.Logger.Warn($"Slot.Load: unknown component type '{typeName}', skipping.");
                    continue;
                }
                if (!ComponentExecutionPolicy.CanAttach(type, World))
                {
                    Lumora.Core.Logging.Logger.Warn($"Slot.Load: skipped userspace-only component '{typeName}'.");
                    continue;
                }
                // config components are single-instance and usually already on the root so load into that one
                // a second gets the saved settings on a component nothing reads, then the single-instance guard bins it -xlinka
                var component = WorldConfigLock.IsConfigComponentType(type) ? GetComponent(type) : null;
                // runOnAttachBehavior false so attach defaults don't overwrite the loaded state
                component ??= AttachComponent(type, runOnAttachBehavior: false);
                component.Load(data, control);
                if (entry is DataTreeDictionary saved && IsTransient(saved))
                    component.Persistent = false;
            }
        }
    }

    private static bool IsTransient(DataTreeDictionary dictionary)
        => dictionary.TryGetNode(SaveControl.TransientKey) is DataTreeValue { IsNull: false } marker && marker.Extract<bool>();

    // GRAPH SAVE / LOAD
    // subtree as a standalone graph, optionally with its asset deps. loads into any world, spawn, inventory, copy-paste

    public void GenerateHierarchy(HashSet<Slot> set)
    {
        if (set == null || !set.Add(this))
            return;
        for (int i = 0; i < _children.Count; i++)
            _children[i].GenerateHierarchy(set);
        for (int i = 0; i < _localChildren.Count; i++)
            _localChildren[i].GenerateHierarchy(set);
    }

    // same walk as Save, a local or non-persistent child and everything under it is skipped
    public void GenerateSavedHierarchy(HashSet<Slot> set)
    {
        if (set == null || !set.Add(this))
            return;
        for (int i = 0; i < _children.Count; i++)
        {
            if (_children[i].IsPersistent)
                _children[i].GenerateSavedHierarchy(set);
        }
    }

    // DEPENDENCIES
    // references into the subtree are never listed -xlinka

    public List<Slot> CollectDependencies(bool includeNonPersistent = false)
    {
        var rootHierarchy = new HashSet<Slot>();
        GenerateHierarchy(rootHierarchy);

        var output = new List<Slot>();
        CollectDependencySlots(rootHierarchy, new HashSet<Slot>(), output, includeNonPersistent);
        return output;
    }

    public List<Component> CollectAssetDependencies()
    {
        var savedHierarchy = new HashSet<Slot>();
        GenerateSavedHierarchy(savedHierarchy);

        var output = new List<Component>();
        CollectAssetDependencies(savedHierarchy, new HashSet<Component>(), output);
        return output;
    }

    // refs outside the subtree and its collected dependencies are nulled so the graph stands alone
    public SavedGraph SaveObject(DependencyHandling dependencyHandling = DependencyHandling.BreakExternal,
                                 bool saveNonPersistent = false, ReferenceTranslator? refTranslator = null)
    {
        if (World == null)
            throw new InvalidOperationException("Cannot SaveObject a slot that isn't in a world.");

        refTranslator ??= new ReferenceTranslator();
        var control = new SaveControl(this, refTranslator)
        {
            SaveNonPersistent = saveNonPersistent,
            SwungBones = SpringChain.RestForSave(World),
        };

        var rootHierarchy = new HashSet<Slot>();
        GenerateHierarchy(rootHierarchy);

        // loom cards out past this object that its graph is wired to go in the save packed under it, a packed card has
        // no grab body. see ScriptGraphCopies
        var outside = Scripting.ScriptGraphCopies.Outside(this, leaving: true)?.Taken;
        outside?.RemoveAll(node => !saveNonPersistent && !node.Slot.IsPersistent);
        if (outside != null)
        {
            foreach (var node in outside)
            {
                node.Slot.GenerateHierarchy(rootHierarchy);
                if (!node.Packed.Value)
                    control.LeaveOutComponents(node.Slot.Components.Where(component => component is Grabbable or BoxCollider).ToList());
            }
        }

        // CollectAssets takes referenced asset providers, CollectAll takes every referenced slot as a deep copy
        // dependencyHierarchy = every slot under the collected slot deps, used for the allow set and dedup
        List<Component>? assetDependencies = null;
        List<Slot>? slotDependencies = null;
        var dependencyHierarchy = new HashSet<Slot>();

        if (dependencyHandling == DependencyHandling.CollectAssets)
        {
            assetDependencies = new List<Component>();
            slotDependencies = new List<Slot>();
            var seen = new HashSet<Component>();
            var savedHierarchy = new HashSet<Slot>();
            GenerateSavedHierarchy(savedHierarchy);
            if (outside != null)
            {
                foreach (var node in outside)
                    node.Slot.GenerateSavedHierarchy(savedHierarchy);
            }
            CollectAssetDependencies(savedHierarchy, seen, assetDependencies);
            CollectAssetSlots(this, savedHierarchy, dependencyHierarchy, seen, assetDependencies, slotDependencies, saveNonPersistent);
        }
        else if (dependencyHandling == DependencyHandling.CollectAll)
        {
            slotDependencies = new List<Slot>();
            CollectDependencySlots(rootHierarchy, dependencyHierarchy, slotDependencies, saveNonPersistent);
        }

        // deps go with the save, so a ref into another user's protected item can't carry its parts off -xlinka
        if (Security.ItemSeals.RefusesCarrying(World, assetDependencies, slotDependencies, Security.ItemSeals.ActingAccount(World), out var carried))
            throw new UnauthorizedAccessException(carried);
        // another user's Avatar Protection stacked on it is left out, the save reloads with the object's own only
        Security.ItemSeals.LeaveOutIntruders(control, this, slotDependencies);

        // refs can target anything in the subtree or a collected dep, slots, their components, their sync members
        // the rest is nulled
        var allowed = new HashSet<RefID>();
        foreach (var slot in rootHierarchy)
            AddSlotReferenceableIds(slot, allowed);
        foreach (var slot in dependencyHierarchy)
            AddSlotReferenceableIds(slot, allowed);
        if (assetDependencies != null)
            foreach (var dependency in assetDependencies)
                AddReferenceableIds(dependency, allowed);
        control.ReferenceFilter = r => (r == RefID.Null || allowed.Contains(r)) ? r : RefID.Null;

        // reserve ids after the filter is set so refs leaving the subtree are skipped
        // then order inside the graph doesn't matter, a ref to a field resolves whether its holder was written before
        // or after it
        control.ReserveSubtreeIdentities(this);
        if (outside != null)
        {
            foreach (var node in outside)
                control.ReserveSubtreeIdentities(node.Slot);
        }
        if (slotDependencies != null)
        {
            foreach (var dependency in slotDependencies)
                control.ReserveSubtreeIdentities(dependency);
        }
        if (assetDependencies != null)
        {
            foreach (var dependency in assetDependencies)
                control.ReserveWorkerIdentities(dependency);
        }

        var dictionary = new DataTreeDictionary();
        var saved = (DataTreeDictionary)Save(control);
        // held objects save world pose. Their local pose is relative to the hand and would spawn sideways
        // or give a lying-down avatar measurement - xlinka
        if (GetComponentInParents<Components.Interaction.Grabber>() != null)
        {
            saved.AddOrUpdate(GetSyncMemberName(IndexOfMember(LocalPosition)), DataTreeCoder.Encode(GlobalPosition));
            saved.AddOrUpdate(GetSyncMemberName(IndexOfMember(LocalRotation)), DataTreeCoder.Encode(GlobalRotation));
            saved.AddOrUpdate(GetSyncMemberName(IndexOfMember(LocalScale)), DataTreeCoder.Encode(GlobalScale));
        }
        if (outside is { Count: > 0 } && saved.TryGetList("Children") is { } children)
        {
            foreach (var node in outside)
                children.Add(PackedUnder(node, control));
        }
        dictionary.Add("Object", saved);

        if (slotDependencies != null && slotDependencies.Count > 0)
        {
            var dependencyList = new DataTreeList();
            foreach (var dependency in slotDependencies)
                dependencyList.Add(dependency.Save(control));
            dictionary.Add("Dependencies", dependencyList);
        }

        if (assetDependencies != null && assetDependencies.Count > 0)
        {
            control.SaveNonPersistent = true; // dependency components save regardless of slot persistence
            var assetList = new DataTreeList();
            foreach (var dependency in assetDependencies)
                assetList.Add(WorkerSaveLoad.SaveWorker(dependency, control));
            dictionary.Add("Assets", assetList);
        }

        var typeVersions = new DataTreeDictionary();
        control.StoreTypeVersions(typeVersions);
        dictionary.Add("TypeVersions", typeVersions);

        return new SavedGraph(dictionary);
    }

    // an outside card saved as a packed child of this object at its pose to this one. its cut parent ref goes or the
    // load hangs it off the world root a frame later
    private DataTreeDictionary PackedUnder(Components.Scripting.ScriptGraphNode node, SaveControl control)
    {
        var slot = node.Slot;
        var saved = (DataTreeDictionary)slot.Save(control);
        saved.Remove(GetSyncMemberName(IndexOfMember(ParentSlotRef)));
        saved.AddOrUpdate(GetSyncMemberName(IndexOfMember(LocalPosition)), DataTreeCoder.Encode(GlobalPointToLocal(slot.GlobalPosition)));
        saved.AddOrUpdate(GetSyncMemberName(IndexOfMember(LocalRotation)), DataTreeCoder.Encode(GlobalRotationToLocal(slot.GlobalRotation)));
        saved.AddOrUpdate(GetSyncMemberName(IndexOfMember(LocalScale)), DataTreeCoder.Encode(GlobalScaleToLocal(slot.GlobalScale)));
        if (saved.TryGetList("Components") is { } components)
        {
            string packed = node.GetSyncMemberName(node.IndexOfMember(node.Packed));
            foreach (var entry in components.Children)
            {
                if (entry is DataTreeDictionary component && component.TryGetNode("Type") is DataTreeValue type
                    && type.Extract<string>() == node.WorkerTypeName && component.TryGetNode("Data") is DataTreeDictionary data)
                    data.AddOrUpdate(packed, DataTreeCoder.Encode(true));
            }
        }
        return saved;
    }

    private static void AddReferenceableIds(Worker worker, HashSet<RefID> set)
    {
        set.Add(worker.ReferenceID);
        for (int i = 0; i < worker.SyncMemberCount; i++)
        {
            var member = worker.GetSyncMember(i);
            if (member != null)
                AddReferenceableIds(member, set);
        }
    }

    private static void AddReferenceableIds(ISyncMember member, HashSet<RefID> set)
    {
        set.Add(member.ReferenceID);
        foreach (var (_, inner) in InnerMembers(member))
            AddReferenceableIds(inner, set);
    }

    // test is written not under root, a material on a non-persistent child travels as an asset -xlinka
    private static void CollectAssetDependencies(HashSet<Slot> savedHierarchy, HashSet<Component> seen,
                                                 List<Component> output)
    {
        foreach (var slot in savedHierarchy)
            CollectSavedAssetRefs(slot, savedHierarchy, seen, output);
    }

    private static void CollectSavedAssetRefs(Slot slot, HashSet<Slot> savedHierarchy, HashSet<Component> seen,
                                              List<Component> output)
    {
        CollectWorkerAssetRefs(slot, savedHierarchy, seen, output);
        foreach (var component in slot.Components)
        {
            if (component.Persistent)
                CollectWorkerAssetRefs(component, savedHierarchy, seen, output);
        }
    }

    private static bool WrittenWith(Component component, HashSet<Slot> savedHierarchy)
        => component.Persistent && component.Slot != null && savedHierarchy.Contains(component.Slot);

    private static void CollectWorkerAssetRefs(Worker worker, HashSet<Slot> savedHierarchy,
        HashSet<Component> seen, List<Component> output)
    {
        var referenced = new List<IWorldElement>();
        for (int i = 0; i < worker.SyncMemberCount; i++)
        {
            if (worker.GetSyncMember(i) is { } member)
                referenced.AddRange(CollectMemberReferences(member, assetRefOnly: true, persistentOnly: false));
        }

        foreach (var element in referenced)
        {
            if (element is not Component target || target.IsDestroyed)
                continue;
            if (target is not IAssetProvider && !target.PreserveWithAssets)
                continue;
            if (WrittenWith(target, savedHierarchy))
                continue;
            if (!seen.Add(target))
                continue;
            output.Add(target);
            CollectWorkerAssetRefs(target, savedHierarchy, seen, output);
        }
    }

    // a shader graphs material needs its graphs node slots so those travel whole beside the object
    // never a slot the saved object already holds or hangs under -xlinka
    private static void CollectAssetSlots(Slot root, HashSet<Slot> savedHierarchy, HashSet<Slot> dependencyHierarchy,
        HashSet<Component> seen, List<Component> assets, List<Slot> output, bool saveNonPersistent)
    {
        var inside = new HashSet<Slot>(savedHierarchy);
        for (int i = 0; i < assets.Count; i++)
        {
            if (assets[i] is not IAssetSlotDependencies carrier)
                continue;
            foreach (var slot in carrier.SlotDependencies)
            {
                if (slot == null || slot.IsDestroyed || inside.Contains(slot) || root.IsDescendantOf(slot))
                    continue;
                if (!saveNonPersistent && !slot.IsPersistent)
                    continue;

                var subtree = new HashSet<Slot>();
                slot.GenerateSavedHierarchy(subtree);
                output.RemoveAll(existing => subtree.Contains(existing));
                output.Add(slot);
                inside.UnionWith(subtree);
                dependencyHierarchy.UnionWith(subtree);
                foreach (var carried in subtree)
                    CollectSavedAssetRefs(carried, inside, seen, assets);
            }
        }

        // an asset inside a carried slot saves with that slot, not twice
        assets.RemoveAll(asset => WrittenWith(asset, dependencyHierarchy));
    }

    private static void AddSlotReferenceableIds(Slot slot, HashSet<RefID> set)
    {
        AddReferenceableIds(slot, set);
        foreach (var component in slot.Components)
            AddReferenceableIds(component, set);
    }

    // every slot outside the subtree that something inside references, recursive so each collected dep subtree is scanned too
    private static void CollectDependencySlots(HashSet<Slot> rootHierarchy, HashSet<Slot> dependencyHierarchy,
                                               List<Slot> output, bool saveNonPersistent)
    {
        var toScan = new Queue<Slot>(rootHierarchy);
        while (toScan.Count > 0)
        {
            var slot = toScan.Dequeue();
            ScanForDependencySlots(slot, rootHierarchy, dependencyHierarchy, output, toScan, saveNonPersistent);
            foreach (var component in slot.Components)
                ScanForDependencySlots(component, rootHierarchy, dependencyHierarchy, output, toScan, saveNonPersistent);
        }
    }

    private static void ScanForDependencySlots(Worker worker, HashSet<Slot> rootHierarchy,
        HashSet<Slot> dependencyHierarchy, List<Slot> output, Queue<Slot> toScan, bool saveNonPersistent)
    {
        // parent ref isnt a dependency, a dependency drags its subtree so following it pulls in the entire bloody world -xlinka
        var parentRef = (worker as Slot)?.ParentSlotRef;

        var targets = new List<IWorldElement>();
        for (int i = 0; i < worker.SyncMemberCount; i++)
        {
            var member = worker.GetSyncMember(i);
            if (member != null && (parentRef == null || !ReferenceEquals(member, parentRef)))
                targets.AddRange(CollectMemberReferences(member, assetRefOnly: false, persistentOnly: false));
        }

        foreach (var target in targets)
        {
            if (target == null || target.IsDestroyed)
                continue;
            var slot = target as Slot ?? (target as Component)?.Slot;
            if (slot == null || slot.IsDestroyed)
                continue;
            if (rootHierarchy.Contains(slot) || dependencyHierarchy.Contains(slot))
                continue;
            if (!saveNonPersistent && !slot.IsPersistent)
                continue;

            var subtree = new HashSet<Slot>();
            slot.GenerateHierarchy(subtree);
            output.RemoveAll(existing => subtree.Contains(existing));
            output.Add(slot);
            foreach (var s in subtree)
                if (dependencyHierarchy.Add(s))
                    toScan.Enqueue(s);
        }
    }

    // intended for an empty target slot. collected "Assets" attach under assetsRoot or the object's holder
    public void LoadObject(DataTreeDictionary node, Slot? assetsRoot = null, ReferenceTranslator? refTranslator = null)
    {
        if (IsDestroyed)
            throw new InvalidOperationException("Cannot LoadObject onto a destroyed slot.");
        if (World == null)
            throw new InvalidOperationException("Cannot LoadObject onto a slot that isn't in a world.");
        node = MatureContent.ForLoad(World, node) ?? throw new InvalidOperationException(ItemInfoLocale.MatureRefused.Resolve());
        LoadObjectChecked(node, assetsRoot, refTranslator);
    }

    private void LoadObjectChecked(DataTreeDictionary node, Slot? assetsRoot = null, ReferenceTranslator? refTranslator = null)
    {
        refTranslator ??= new ReferenceTranslator();
        var control = new LoadControl(World, refTranslator);

        // past the threshold nodes are collected and built in budgeted bites from the worlds update
        // small spawns stay inline, spawn-then-configure callers assume a prop is fully built on return -xlinka
        bool deferred = World.State == World.WorldState.Running
            && CountSavedSlots(node) >= DeferredSpawnSlotThreshold;
        if (deferred)
            World.BeginDeferredHookCreation();

        try
        {
            if (node.TryGetDictionary("TypeVersions") is { } typeVersions)
                control.LoadTypeVersions(typeVersions);

            // the filter nulled the saved root's parent ref, keep the current parent so loading doesn't detach it
            var originalParent = _parent;

            if (node.TryGetNode("Object") is { } objectNode)
                Load(WithoutCutParent(objectNode), control);

            if (originalParent != null && !ReferenceEquals(_parent, originalParent))
                SetParent(originalParent, preserveGlobalTransform: false);

            if (node.TryGetList("Dependencies") is { } dependencyList && dependencyList.Children.Count > 0)
            {
                var dependencyHost = ObjectAssetHolders.For(this, ObjectAssetHolders.DependenciesName);
                foreach (var entry in dependencyList.Children)
                    dependencyHost.AddSlot(string.Empty).Load(WithoutCutParent(entry), control);
            }

            if (node.TryGetList("Assets") is { } assetList && assetList.Children.Count > 0)
                (assetsRoot ?? ObjectAssetHolders.For(this, ObjectAssetHolders.AssetsName)).AttachSavedComponents(assetList, control);
        }
        finally
        {
            control.FinishLoad();
            if (deferred)
                World.EndDeferredHookCreation();
        }
    }

    // startup waits till every staged slot exists and scope is re-entered for each slice
    // small objects or a stopped world load in one call. whenStarted allows placement once its own fields load
    // whenDone gets the whole object, or null if it failed or got destroyed - xlinka
    public void LoadObjectStaged(DataTreeDictionary node, Func<IDisposable?>? scope, Action<Slot>? whenStarted, Action<Slot?>? whenDone)
    {
        if (IsDestroyed)
            throw new InvalidOperationException("Cannot LoadObject onto a destroyed slot.");
        var world = World ?? throw new InvalidOperationException("Cannot LoadObject onto a slot that isn't in a world.");
        if (MatureContent.ForLoad(world, node) is not { } checkedNode)
        {
            whenDone?.Invoke(null);
            return;
        }
        node = checkedNode;
        if (world.State != World.WorldState.Running || CountSavedSlots(node) < DeferredSpawnSlotThreshold)
        {
            using (scope?.Invoke())
                LoadObjectChecked(node);
            whenStarted?.Invoke(this);
            whenDone?.Invoke(this);
            return;
        }
        new StagedObjectLoad(this, world, node, scope, whenStarted, whenDone).Bite();
    }

    private sealed class StagedObjectLoad
    {
        // min slots per bite so a load still moves when the frame budget is already spent
        private const int MinSlotsPerBite = 16;

        private readonly Slot _root;
        private readonly World _world;
        private readonly DataTreeDictionary _node;
        private readonly Func<IDisposable?>? _scope;
        private readonly Action<Slot>? _whenStarted;
        private readonly Action<Slot?>? _whenDone;
        private readonly LoadControl _control;
        private readonly Queue<(Slot Slot, DataTreeNode Node)> _later = new();
        private readonly List<IUpdatable> _held = new();
        private readonly Action _next;
        private bool _begun;
        private bool _treeDone;
        private int _assetIndex;
        private Slot? _assetsHost;

        public StagedObjectLoad(Slot root, World world, DataTreeDictionary node, Func<IDisposable?>? scope, Action<Slot>? whenStarted, Action<Slot?>? whenDone)
        {
            _root = root;
            _world = world;
            _node = node;
            _scope = scope;
            _whenStarted = whenStarted;
            _whenDone = whenDone;
            _control = new LoadControl(world, new ReferenceTranslator());
            _next = Bite;
        }

        public void Bite()
        {
            if (_world.IsDisposed)
                return;
            long started = System.Diagnostics.Stopwatch.GetTimestamp();
            long until = started + World.StagedBudgetTicks;
            bool first = !_begun;
            bool done = false;
            bool failed = false;
            var updates = _world.UpdateManager;
            _world.BeginDeferredHookCreation();
            updates?.HoldStartups(_held);
            try
            {
                using (_scope?.Invoke())
                {
                    if (first)
                    {
                        _begun = true;
                        var originalParent = _root._parent;
                        if (_node.TryGetDictionary("TypeVersions") is { } typeVersions)
                            _control.LoadTypeVersions(typeVersions);
                        if (_node.TryGetNode("Object") is { } objectNode)
                            _root.LoadShallow(_root.WithoutCutParent(objectNode), _control, _later);
                        if (originalParent != null && !ReferenceEquals(_root._parent, originalParent))
                            _root.SetParent(originalParent, preserveGlobalTransform: false);
                    }

                    int ran = 0;
                    while (_later.Count > 0 && !_root.IsDestroyed)
                    {
                        var (slot, child) = _later.Dequeue();
                        if (!slot.IsDestroyed)
                            slot.LoadShallow(child, _control, _later);
                        if (++ran >= MinSlotsPerBite
                            && (System.Diagnostics.Stopwatch.GetTimestamp() >= until || Engine.LoadAllowanceSpent(started, Engine.LoadShareAll)))
                            break;
                    }

                    if ((_later.Count == 0 || _root.IsDestroyed) && !_treeDone)
                    {
                        _treeDone = true;
                        if (!_root.IsDestroyed && _node.TryGetList("Dependencies") is { } dependencyList && dependencyList.Children.Count > 0)
                        {
                            var dependencyHost = ObjectAssetHolders.For(_root, ObjectAssetHolders.DependenciesName);
                            foreach (var entry in dependencyList.Children)
                                dependencyHost.AddSlot(string.Empty).Load(_root.WithoutCutParent(entry), _control);
                        }
                    }

                    if (_treeDone && !_root.IsDestroyed && _node.TryGetList("Assets") is { } assetList && _assetIndex < assetList.Children.Count
                        && System.Diagnostics.Stopwatch.GetTimestamp() < until)
                    {
                        _assetsHost ??= ObjectAssetHolders.For(_root, ObjectAssetHolders.AssetsName);
                        _assetIndex = _assetsHost.AttachSavedComponents(assetList, _control, _assetIndex, until);
                    }

                    if (_treeDone && (_root.IsDestroyed || _node.TryGetList("Assets") is not { } assets || _assetIndex >= assets.Children.Count))
                    {
                        done = true;
                        _control.FinishLoad();
                    }
                }
            }
            catch (Exception ex)
            {
                Lumora.Core.Logging.Logger.Error($"Slot.LoadObjectStaged: loading '{_root.Name}' failed: {ex.Message}");
                failed = true;
                if (!done)
                {
                    done = true;
                    try { _control.FinishLoad(); } catch (Exception) { }
                }
            }
            finally
            {
                updates?.EndStartupHold();
                _world.EndDeferredHookCreation();
                Engine.ChargeLoad(started);
            }

            if (first && !failed && !_root.IsDestroyed)
                _whenStarted?.Invoke(_root);
            if (!done)
            {
                _world.RunOnNextUpdate(_next);
                return;
            }
            updates?.ReleaseStartups(_held);
            _whenDone?.Invoke(failed || _root.IsDestroyed ? null : _root);
        }
    }

    internal void AttachSavedComponents(DataTreeList list, LoadControl control)
        => AttachSavedComponents(list, control, 0, long.MaxValue);

    // attaches from start until the clock passes until, at least one entry. returns the index to resume from
    internal int AttachSavedComponents(DataTreeList list, LoadControl control, int start, long until)
    {
        var entries = list.Children;
        int i = start;
        while (i < entries.Count)
        {
            var entry = entries[i++];
            if (i - start > 1 && System.Diagnostics.Stopwatch.GetTimestamp() >= until)
            {
                i--;
                break;
            }
            var (typeName, data) = WorkerSaveLoad.ExtractWorker(entry, control);
            var type = WorkerManager.GetType(typeName);
            if (type == null || !typeof(Component).IsAssignableFrom(type))
            {
                Lumora.Core.Logging.Logger.Warn($"Slot.AttachSavedComponents: unknown asset component type '{typeName}', skipping.");
                continue;
            }
            if (!ComponentExecutionPolicy.CanAttach(type, World))
            {
                Lumora.Core.Logging.Logger.Warn($"Slot.AttachSavedComponents: skipped userspace-only asset '{typeName}'.");
                continue;
            }
            var component = AttachComponent(type, runOnAttachBehavior: false);
            component.Load(data, control);
        }
        return i;
    }

    internal DataTreeNode SaveDetached(SaveControl control)
    {
        var node = Save(control);
        if (node is DataTreeDictionary dictionary)
            dictionary.Remove(GetSyncMemberName(IndexOfMember(ParentSlotRef)));
        return node;
    }

    // the save cut the parent refs of the object and each dep, and loading that null ref reparents to the world root
    // a
    // frame later. so its dropped and the slot stays where the load put it, the object where the caller made it and a
    // dep
    // under the dependencies holder -xlinka
    private DataTreeNode WithoutCutParent(DataTreeNode slotNode)
    {
        var key = GetSyncMemberName(IndexOfMember(ParentSlotRef));
        if (slotNode is not DataTreeDictionary dictionary || dictionary.TryGetNode(key) is not DataTreeValue { IsNull: true })
            return slotNode;
        var trimmed = new DataTreeDictionary();
        foreach (var (name, child) in dictionary.Children)
        {
            if (name != key)
                trimmed.Add(name, child);
        }
        return trimmed;
    }

    // above what spawn-inline callers rely on, below a real prop -xlinka
    public const int DeferredSpawnSlotThreshold = 96;

    // MatureBatch relies on this sitting a fixed id count past the slot's own
    internal RefID ComponentsID => componentCollection.ReferenceID;

    // object node plus every descendant in its Children lists. walks the parsed tree only, builds nothing
    public static int CountSavedSlots(DataTreeDictionary node)
    {
        var objectNode = node.TryGetNode("Object") as DataTreeDictionary;
        int total = objectNode != null ? CountSlotSubtree(objectNode) : 0;

        if (node.TryGetList("Dependencies") is { } dependencies)
        {
            foreach (var entry in dependencies.Children)
            {
                if (entry is DataTreeDictionary dependency)
                    total += CountSlotSubtree(dependency);
            }
        }
        return total;
    }

    private static int CountSlotSubtree(DataTreeDictionary slotNode)
    {
        int total = 1;
        if (slotNode.TryGetList("Children") is { } children)
        {
            foreach (var child in children.Children)
            {
                if (child is DataTreeDictionary childDictionary)
                    total += CountSlotSubtree(childDictionary);
            }
        }
        return total;
    }

    // encrypt stores it AES-GCM at rest, for inventory items and saved objects
    public void SaveObjectToFile(string path, DependencyHandling dependencyHandling = DependencyHandling.CollectAssets,
                                 bool saveNonPersistent = false, bool encrypt = false)
    {
        if (Security.ItemSeals.Refuses(this, Security.SealRule.Export, out var refusal))
            throw new UnauthorizedAccessException($"'{Name.Value}' cannot be written to a file: {refusal}");
        if (PublishedWorldCopies.RefusesObject(this, null, out var copyRefusal))
            throw new UnauthorizedAccessException($"'{Name.Value}' cannot be written to a file: {copyRefusal}");
        var graph = SaveObject(dependencyHandling, saveNonPersistent);
        var bytes = graph.SaveToBytes();
        if (encrypt)
            bytes = LocalEncryption.Encrypt(bytes);
        File.WriteAllBytes(path, bytes);
    }

    public void LoadObjectFromFile(string path, Slot? assetsRoot = null, ReferenceTranslator? refTranslator = null)
    {
        if (DataTreeConverter.LoadFromBytes(LocalEncryption.Decrypt(File.ReadAllBytes(path))) is DataTreeDictionary dictionary)
            LoadObject(dictionary, assetsRoot, refTranslator);
        else
            throw new InvalidDataException("File does not contain a saved object graph.");
    }

    public async Task LoadObjectAsync(string path, Slot? assetsRoot = null, ReferenceTranslator? refTranslator = null)
    {
        WorldContext.Enter(World, this);
        await WorldContext.ToBackground();

        var bytes = await File.ReadAllBytesAsync(path);
        var node = DataTreeConverter.LoadFromBytes(LocalEncryption.Decrypt(bytes));

        await WorldContext.ToWorld();
        if (node is DataTreeDictionary dictionary)
            LoadObject(dictionary, assetsRoot, refTranslator);
    }

    #endregion

    #region Child Slot Methods

    public Slot AddSlot(string name = "Slot")
    {
        if (World == null)
        {
            var uninitializedSlot = new Slot();
            uninitializedSlot.Name.Value = name;
            uninitializedSlot.Parent = this;
            return uninitializedSlot;
        }

        var refController = World.ReferenceController;
        if (refController == null)
            throw new InvalidOperationException("ReferenceController required for slot allocation");

        if (IsLocalElement)
        {
            return AddLocalSlot(name);
        }

        if (World.DataModelPermissions is { } gate && !gate.AllowsPlacingUnder(null, this))
            throw new UnauthorizedAccessException("another person's body and what they hold are theirs to change; ask them first");

        using var inherited = refController.InheritedAllocationScope(ReferenceID);
        var slot = new Slot();
        slot.Name.Value = name;
        slot.Parent = this;
        try
        {
            slot.Initialize(World);
            World.RegisterSlot(slot);
        }
        catch (UnauthorizedAccessException)
        {
            // refused into the registry it would hang here on this machine only and nobody else ever sees it, take it
            // back out. never in the registry so its removal asks nobody -xlinka
            if (!slot.IsDestroyed)
                slot.Destroy();
            throw;
        }

        return slot;
    }

    public Slot AddLocalSlot(string name = "LocalSlot")
    {
        if (World == null)
            return AddSlot(name);

        var refController = World.ReferenceController;
        if (refController == null)
        {
            var unscoped = new Slot();
            unscoped.Name.Value = name;
            unscoped.Parent = this;
            unscoped.Initialize(World);
            World.RegisterSlot(unscoped);
            return unscoped;
        }

        using (refController.LocalAllocationScope())
        {
            var slot = new Slot();
            slot.Name.Value = name;
            slot.Parent = this;
            slot.Initialize(World);
            World.RegisterSlot(slot);
            return slot;
        }
    }

    private bool ShouldStoreInLocalChildren(Slot child)
    {
        return child != null && child.IsLocalElement && !IsLocalElement;
    }

    private void AttachChildInternal(Slot child)
    {
        if (child == null)
            return;

        // a local child only gets its RefID in Initialize, after the first attach filed it under _children
        // re-file or it double-registers and leaks into Children, saves, duplication and the inspector tree, what a mess -xlinka
        var list = ShouldStoreInLocalChildren(child) ? _localChildren : _children;
        bool local = !ReferenceEquals(list, _children);
        // child stores where its filed. walking both lists slows every add, 65536 children under one slot took 7 s ffs -xlinka
        bool filedHere = ReferenceEquals(child._filedUnder, this);
        bool refiled = filedHere && child._filedLocal != local
            && (child._filedLocal ? _localChildren.Remove(child) : RemoveOrdered(child));

        if (!filedHere || refiled)
        {
            if (local)
                list.Add(child);
            else
                _children.Insert(OrderedIndex(child), child);
            child._filedUnder = this;
            child._filedLocal = local;
            ChildrenMoved();
            if (IsInInitPhase && !refiled)
            {
                childInitializables.Add(child);
            }
            if (!refiled)
            {
                OnChildAdded?.Invoke(this, child);
                RaiseSubtreeStructureChanged();
            }
        }
        else if (!local)
        {
            Reposition(child);
        }
    }

    // ORDER
    // shared children sort by order offset, then RefID, both replicated. local children keep arrival order -xlinka

    private const long OrderStep = 100;

    private static int CompareOrder(Slot a, Slot b)
    {
        int byOffset = a.OrderOffset.Value.CompareTo(b.OrderOffset.Value);
        return byOffset != 0 ? byOffset : OrderId(a).CompareTo(OrderId(b));
    }

    // no RefID yet sorts as newest
    private static ulong OrderId(Slot slot) => slot.ReferenceID.IsNull ? ulong.MaxValue : slot.ReferenceID.RawValue;

    // insert index for child, after anything that sorts equal
    private int OrderedIndex(Slot child)
    {
        int low = 0;
        int high = _children.Count;
        while (low < high)
        {
            int middle = (low + high) >> 1;
            if (CompareOrder(_children[middle], child) <= 0)
                low = middle + 1;
            else
                high = middle;
        }
        return low;
    }

    // finds the child by its order key, walks the list only if the key moved under it
    private bool RemoveOrdered(Slot child)
    {
        int at = OrderedIndex(child) - 1;
        if (at >= 0 && ReferenceEquals(_children[at], child))
        {
            _children.RemoveAt(at);
            return true;
        }
        return _children.Remove(child);
    }

    private void Reposition(Slot child)
    {
        int at = _children.LastIndexOf(child);
        if (at < 0)
            return;
        if ((at == 0 || CompareOrder(_children[at - 1], child) <= 0)
            && (at == _children.Count - 1 || CompareOrder(child, _children[at + 1]) <= 0))
            return;
        _children.RemoveAt(at);
        _children.Insert(OrderedIndex(child), child);
        System.Threading.Interlocked.Increment(ref s_structureEpoch);
        ChildrenMoved();
        ChildOrderChanged?.Invoke(this);
    }

    private void DetachChildInternal(Slot child)
    {
        if (child == null)
            return;

        bool removed;
        if (ReferenceEquals(child._filedUnder, this))
        {
            // a destroying slot clears its lists in one go after its children are gone, removing each from the front
            // shifts the whole list every time
            removed = IsDestroyed || (child._filedLocal ? _localChildren.Remove(child) : RemoveOrdered(child));
            child._filedUnder = null;
        }
        else
        {
            // check both lists, the child's local flag can change between attach and detach -xlinka
            removed = _children.Remove(child);
            removed |= _localChildren.Remove(child);
        }
        if (removed)
        {
            ChildrenMoved();
            OnChildRemoved?.Invoke(this, child);
            RaiseSubtreeStructureChanged();
        }
    }

    private IEnumerable<Slot> EnumerateAllChildren()
    {
        foreach (var child in _children)
            yield return child;
        foreach (var child in _localChildren)
            yield return child;
    }

    public Slot GetChild(int index)
    {
        if (index < 0 || index >= _children.Count)
            return null!;
        return _children[index];
    }

    public Slot this[int index] => GetChild(index);

    public Slot this[string name] => GetChild(name);

    public Slot GetChild(string name)
    {
        return _children.FirstOrDefault(c => c.Name.Value == name)!;
    }

    public Slot FindChild(string name, bool recursive = false, int maxDepth = -1)
    {
        // hot path, several a frame, so no predicate and no enumerator. same order as the walk below -xlinka
        if (!recursive)
        {
            foreach (var child in _children)
            {
                if (child.Name.Value == name)
                    return child;
            }
            foreach (var child in _localChildren)
            {
                if (child.Name.Value == name)
                    return child;
            }
            return null!;
        }
        return FindChild(s => s.Name.Value == name, recursive, maxDepth);
    }

    public Slot FindChild(Predicate<Slot> predicate, bool recursive = false, int maxDepth = -1)
    {
        foreach (var child in EnumerateAllChildren())
        {
            if (predicate(child))
                return child;

            if (recursive && maxDepth != 0)
            {
                var found = child.FindChild(predicate, true, maxDepth > 0 ? maxDepth - 1 : -1);
                if (found != null)
                    return found;
            }
        }
        return null!;
    }

    public IEnumerable<Slot> FindChildren(Predicate<Slot> predicate, bool recursive = false)
    {
        foreach (var child in EnumerateAllChildren())
        {
            if (predicate(child))
                yield return child;

            if (recursive)
            {
                foreach (var found in child.FindChildren(predicate, true))
                    yield return found;
            }
        }
    }

    public IEnumerable<Slot> FindChildrenByTag(string tag, bool recursive = false)
    {
        return FindChildren(s => s.Tag.Value == tag, recursive);
    }

    public void TagHierarchy(string tag)
    {
        Tag.Value = tag;
        foreach (var child in EnumerateAllChildren())
            child.TagHierarchy(tag);
    }

    public List<Slot> GetChildrenWithTag(string tag)
    {
        var result = new List<Slot>();
        GetChildrenWithTag(tag, result);
        return result;
    }

    public void GetChildrenWithTag(string tag, List<Slot> children)
    {
        foreach (var child in EnumerateAllChildren())
        {
            if (child.Tag.Value == tag)
                children.Add(child);
            child.GetChildrenWithTag(tag, children);
        }
    }

    public Slot FindChildOrAdd(string name, bool recursive = false)
    {
        var found = FindChild(name, recursive);
        return found ?? AddSlot(name);
    }

    public Slot GetSlotAtPath(string path, bool createIfMissing = false)
    {
        if (string.IsNullOrEmpty(path))
            return this;

        var parts = path.Split('/');
        var current = this;

        foreach (var part in parts)
        {
            if (string.IsNullOrEmpty(part) || part == ".")
                continue;

            if (part == "..")
            {
                current = current._parent ?? current;
                continue;
            }

            var child = current.GetChild(part);
            if (child == null)
            {
                if (!createIfMissing)
                    return null!;
                child = current.AddSlot(part);
            }
            current = child;
        }

        return current;
    }

    public void ForeachChild(Action<Slot> action)
    {
        foreach (var child in EnumerateAllChildren())
            action(child);
    }

    public void ForeachChildRecursive(Action<Slot> action)
    {
        foreach (var child in EnumerateAllChildren())
        {
            action(child);
            child.ForeachChildRecursive(action);
        }
    }

    // index clamps to first/last. writes order offsets so it replicates
    public void MoveChildToIndex(Slot child, int index)
    {
        var writes = new List<(Slot Slot, long Offset)>();
        if (!PlanChildMove(child, index, writes))
            return;
        foreach (var (slot, offset) in writes)
            slot.OrderOffset.Value = offset;
    }

    public bool PlanChildMove(Slot child, int index, List<(Slot Slot, long Offset)> writes, Func<Slot, bool>? canWrite = null)
    {
        writes.Clear();
        int at = _children.IndexOf(child);
        if (at < 0)
            return false;
        index = System.Math.Clamp(index, 0, _children.Count - 1);
        if (index == at)
            return true;

        var order = new List<Slot>(_children);
        order.RemoveAt(at);
        order.Insert(index, child);
        var before = index > 0 ? order[index - 1] : null;
        var after = index < order.Count - 1 ? order[index + 1] : null;

        if (TryOffsetBetween(before, after, child, out long between))
        {
            if (canWrite != null && !canWrite(child))
                return false;
            writes.Add((child, between));
            return true;
        }

        // up = from the slot before it to the end, down = from the slot after it to the start
        // no neighbour on that side means the run is the whole list, numbered from 0
        var up = new List<(Slot Slot, long Offset)>();
        bool upFits = before == null
            ? PlanRun(order, 0, order.Count - 1, 0, up, canWrite)
            : before.OrderOffset.Value <= long.MaxValue - OrderStep
                && PlanRun(order, index, order.Count - 1, before.OrderOffset.Value + OrderStep, up, canWrite);
        var down = new List<(Slot Slot, long Offset)>();
        bool downFits = after == null
            ? PlanRun(order, 0, order.Count - 1, 0, down, canWrite)
            : after.OrderOffset.Value >= long.MinValue + OrderStep * (index + 1)
                && PlanRun(order, 0, index, after.OrderOffset.Value - OrderStep * (index + 1), down, canWrite);

        if (!upFits && !downFits)
            return false;
        writes.AddRange(upFits && (!downFits || up.Count <= down.Count) ? up : down);
        return true;
    }

    // offset strictly between the neighbours, or equal to one where the RefID tiebreak still puts the child on the right side
    private static bool TryOffsetBetween(Slot? before, Slot? after, Slot child, out long offset)
    {
        offset = 0;
        if (before == null || after == null)
        {
            if (after != null && after.OrderOffset.Value >= long.MinValue + OrderStep)
            {
                offset = after.OrderOffset.Value - OrderStep;
                return true;
            }
            if (before != null && before.OrderOffset.Value <= long.MaxValue - OrderStep)
            {
                offset = before.OrderOffset.Value + OrderStep;
                return true;
            }
            return false;
        }

        long low = before.OrderOffset.Value;
        long high = after.OrderOffset.Value;
        ulong gap = unchecked((ulong)high - (ulong)low);
        if (gap >= 2)
        {
            offset = unchecked(low + (long)(gap / 2));
            return true;
        }
        ulong id = OrderId(child);
        if (OrderId(before) < id && (gap == 1 || id < OrderId(after)))
        {
            offset = low;
            return true;
        }
        if (gap == 1 && id < OrderId(after))
        {
            offset = high;
            return true;
        }
        return false;
    }

    private static bool PlanRun(List<Slot> order, int from, int to, long first, List<(Slot Slot, long Offset)> writes,
        Func<Slot, bool>? canWrite)
    {
        writes.Clear();
        long offset = first;
        for (int i = from; i <= to; i++)
        {
            if (i > from)
            {
                if (offset > long.MaxValue - OrderStep)
                    return false;
                offset += OrderStep;
            }
            var slot = order[i];
            if (slot.OrderOffset.Value == offset)
                continue;
            if (canWrite != null && !canWrite(slot))
                return false;
            writes.Add((slot, offset));
        }
        return true;
    }

    // child index as a swap, everyone else keeps their place. trading the two offsets writes nobody else when it
    // lands both exactly. ties (fresh slots all start at 0) spread the whole list 100 apart in the swapped order
    // once, so swaps after that are trades -xlinka
    public bool PlanChildSwap(Slot a, Slot b, List<(Slot Slot, long Offset)> writes, Func<Slot, bool>? canWrite = null)
    {
        writes.Clear();
        int ia = _children.IndexOf(a);
        int ib = _children.IndexOf(b);
        if (ia < 0 || ib < 0)
            return false;
        if (ia == ib)
            return true;
        if (ia > ib)
        {
            (a, b) = (b, a);
            (ia, ib) = (ib, ia);
        }

        if (TradeLandsExactly(a, b, ia, ib))
        {
            if (canWrite != null && (!canWrite(a) || !canWrite(b)))
                return false;
            writes.Add((a, b.OrderOffset.Value));
            writes.Add((b, a.OrderOffset.Value));
            return true;
        }

        long offset = 0;
        for (int i = 0; i < _children.Count; i++, offset += OrderStep)
        {
            var slot = i == ia ? b : i == ib ? a : _children[i];
            if (slot.OrderOffset.Value == offset)
                continue;
            if (canWrite != null && !canWrite(slot))
                return false;
            writes.Add((slot, offset));
        }
        return true;
    }

    // a on b's offset and b on a's sit exactly where the other was, with every sibling still in its place
    private bool TradeLandsExactly(Slot a, Slot b, int ia, int ib)
    {
        long oa = a.OrderOffset.Value;
        long ob = b.OrderOffset.Value;
        ulong idA = OrderId(a);
        ulong idB = OrderId(b);
        if (CompareKeys(oa, idB, ob, idA) >= 0)
            return false;
        for (int i = 0; i < _children.Count; i++)
        {
            if (i == ia || i == ib)
                continue;
            var sibling = _children[i];
            long os = sibling.OrderOffset.Value;
            ulong ids = OrderId(sibling);
            int toB = CompareKeys(os, ids, oa, idB);
            int toA = CompareKeys(os, ids, ob, idA);
            bool kept = i < ia ? toB < 0 : i < ib ? toB > 0 && toA < 0 : toA > 0;
            if (!kept)
                return false;
        }
        return true;
    }

    private static int CompareKeys(long offsetX, ulong idX, long offsetY, ulong idY)
    {
        int byOffset = offsetX.CompareTo(offsetY);
        return byOffset != 0 ? byOffset : idX.CompareTo(idY);
    }

    public void InsertAtIndex(int index)
    {
        _parent?.MoveChildToIndex(this, index);
    }

    public static void SwapChildren(Slot a, Slot b)
    {
        if (a == null || b == null || ReferenceEquals(a, b))
            return;
        var parent = a._parent;
        if (parent == null || !ReferenceEquals(parent, b._parent))
            return;

        int indexA = a.SiblingIndex;
        int indexB = b.SiblingIndex;
        // move to the lower index first, MoveChildToIndex re-clamps against the current list so this order lands both
        if (indexA < indexB)
        {
            parent.MoveChildToIndex(b, indexA);
            parent.MoveChildToIndex(a, indexB);
        }
        else
        {
            parent.MoveChildToIndex(a, indexB);
            parent.MoveChildToIndex(b, indexA);
        }
    }

    public Slot InsertSlot(int index, string name = "Slot")
    {
        var slot = AddSlot(name);
        MoveChildToIndex(slot, index);
        return slot;
    }

    public IEnumerable<Slot> GetAncestors(bool includeSelf = false)
    {
        if (includeSelf)
            yield return this;

        var current = _parent;
        while (current != null)
        {
            yield return current;
            current = current._parent;
        }
    }

    public IEnumerable<Slot> GetDescendants(bool includeSelf = false)
    {
        if (includeSelf)
            yield return this;

        foreach (var child in EnumerateAllChildren())
        {
            yield return child;
            foreach (var desc in child.GetDescendants(false))
                yield return desc;
        }
    }

    public bool IsDescendantOf(Slot slot)
    {
        if (slot == null) return false;
        var current = _parent;
        while (current != null)
        {
            if (current == slot)
                return true;
            current = current._parent;
        }
        return false;
    }

    public bool IsAncestorOf(Slot slot)
    {
        return slot?.IsDescendantOf(this) ?? false;
    }

    public Slot FindCommonAncestor(Slot other)
    {
        if (other == null) return null!;

        var ancestors = new HashSet<Slot>(GetAncestors(true));
        foreach (var ancestor in other.GetAncestors(true))
        {
            if (ancestors.Contains(ancestor))
                return ancestor;
        }
        return null!;
    }

    public int CountDescendants()
    {
        int count = _children.Count + _localChildren.Count;
        foreach (var child in _children)
            count += child.CountDescendants();
        foreach (var child in _localChildren)
            count += child.CountDescendants();
        return count;
    }

    #endregion

    #region Duplication

    // bringGraph off leaves loom cards outside the object behind and the copy wired to them, see ScriptGraphCopies
    public Slot Duplicate(Slot newParent = null!, bool preserveGlobalTransform = false, bool bringGraph = true)
    {
        // before parent resolution, the root has no parent and would fail below with no reason logged -xlinka
        if (RefuseOnRoot("duplicate", RootRefusalDuplicate))
            return null!;
        if (RefusedBySeal())
            return null!;
        if (RefusedCarriedFile())
            return null!;
        newParent ??= _parent;
        if (newParent == null || World == null)
            return null!;
        if (newParent == this || newParent.IsDescendantOf(this))
            return null!;
        if (RefusedLeaving(newParent.World))
            return null!;
        if (RefusedStacking(newParent))
            return null!;
        if (!MatureContent.MayCopy(this, newParent.World))
            return null!;
        var leftOut = MatureContent.CutsCopies(newParent.World) ? new List<Slot>() : null;

        DemandCopyScope(newParent.World);
        // read before the first clone turns up, working the groups out mid copy would see half made nodes
        var outside = bringGraph ? Scripting.ScriptGraphCopies.Outside(this, leaving: !ReferenceEquals(newParent.World, World)) : null;
        var elementMap = new Dictionary<RefID, RefID>();
        var slotPairs = new List<(Slot source, Slot clone)>();
        var componentPairs = new List<(Component source, Component target)>();
        var deferredRefs = new List<(ISyncRef cloneRef, ISyncRef sourceRef)>();

        var clone = DuplicateStructure(newParent, elementMap, slotPairs, componentPairs, leftOut);
        if (clone == null)
            return null!;
        if (leftOut is { Count: > 0 })
            MatureContent.TellLeftOut(newParent.World, leftOut.Count);
        HashSet<RefID>? cut = null;
        var along = outside is { } found ? DuplicateOutside(found, newParent, elementMap, slotPairs, componentPairs, ref cut) : null;

        foreach (var (source, target) in slotPairs)
            CopySlotMembers(source, target, elementMap, deferredRefs);

        foreach (var (source, target) in componentPairs)
            CopyComponentData(source, target, elementMap, deferredRefs);

        foreach (var (cloneRef, sourceRef) in deferredRefs)
        {
            // a wire to a node that couldnt come along stays empty, never shared with the original
            if (cut != null && cut.Contains(sourceRef.Value))
                continue;
            TransferReference(cloneRef, sourceRef, elementMap);
        }

        if (preserveGlobalTransform)
        {
            clone.GlobalPosition = GlobalPosition;
            clone.GlobalRotation = GlobalRotation;
            clone.GlobalScale = GlobalScale;
        }

        if (along != null)
        {
            foreach (var (source, copy) in along)
            {
                copy.GlobalPosition = clone.LocalPointToGlobal(GlobalPointToLocal(source.GlobalPosition));
                copy.GlobalRotation = clone.LocalRotationToGlobal(GlobalRotationToLocal(source.GlobalRotation));
                copy.GlobalScale = clone.LocalScaleToGlobal(GlobalScaleToLocal(source.GlobalScale));
            }
            Scripting.ScriptGraphCopies.Remember(clone, along.ConvertAll(pair => pair.Copy));
        }

        // runs after all data and refs are in place so components can rebind runtime state
        foreach (var (_, target) in componentPairs)
        {
            try
            {
                target.OnDuplicate();
            }
            catch (Exception ex)
            {
                Logging.Logger.Warn($"OnDuplicate failed for {target.GetType().Name}: {ex.Message}");
            }
        }

        return clone;
    }

    // loom cards out past this object that its graph is wired to, copied in the same pass so the remap points the copys
    // wires at them. see ScriptGraphCopies
    private List<(Slot Source, Slot Copy)>? DuplicateOutside(Scripting.ScriptGraphCopies.OutsideNodes outside, Slot newParent,
        Dictionary<RefID, RefID> elementMap, List<(Slot source, Slot clone)> slotPairs,
        List<(Component source, Component target)> componentPairs, ref HashSet<RefID>? cut)
    {
        var destination = newParent.World;
        foreach (var node in outside.Refused)
            (cut ??= new HashSet<RefID>()).Add(node.ReferenceID);
        List<(Slot Source, Slot Copy)>? along = null;
        foreach (var node in outside.Taken)
        {
            var source = node.Slot;
            var parent = ReferenceEquals(destination, World)
                ? Scripting.ScriptGraphCopies.ParentFor(node, destination.RootSlot)
                : destination.RootSlot;
            if (destination.DataModelPermissions is { } gate && !gate.AllowsPlacingUnder(null, parent))
                parent = newParent;
            int slots = slotPairs.Count, components = componentPairs.Count;
            Slot? copy = null;
            try
            {
                source.DemandCopyScope(destination);
                copy = source.DuplicateStructure(parent, elementMap, slotPairs, componentPairs);
            }
            catch (Exception ex) when (ex is UnauthorizedAccessException or InvalidOperationException)
            {
                copy = null;
            }
            if (copy != null)
            {
                (along ??= new List<(Slot Source, Slot Copy)>()).Add((source, copy));
                continue;
            }
            // a refused attach leaves half a card behind, take it back out
            for (int i = slotPairs.Count - 1; i >= slots; i--)
                elementMap.Remove(slotPairs[i].source.ReferenceID);
            for (int i = componentPairs.Count - 1; i >= components; i--)
                elementMap.Remove(componentPairs[i].source.ReferenceID);
            if (slotPairs.Count > slots)
            {
                var half = slotPairs[slots].clone;
                slotPairs.RemoveRange(slots, slotPairs.Count - slots);
                componentPairs.RemoveRange(components, componentPairs.Count - components);
                try
                {
                    if (!half.IsDestroyed)
                        half.Destroy();
                }
                catch (UnauthorizedAccessException)
                {
                }
            }
            (cut ??= new HashSet<RefID>()).Add(node.ReferenceID);
        }
        return along;
    }

    // host and scripts too, an account seal in or over this object refuses all but its owner, see Security.ItemSeals
    private bool RefusedBySeal()
    {
        if (!Security.ItemSeals.Refuses(this, Security.SealRule.SaveCopy, out var reason))
            return false;
        Logging.Logger.Log($"Slot: refused to duplicate '{Name.Value}': {reason}");
        return true;
    }

    // a duplicate is its maker's own, so a file copied in place could then be saved past the export rule
    private bool RefusedCarriedFile()
    {
        if (GetComponentInChildren<global::Lumora.Core.Components.Files.CarriedFile>() == null
            || global::Lumora.Core.Components.ItemProtection.AllowsFileTake(this, null, out var reason))
            return false;
        Logging.Logger.Log($"Slot: refused to duplicate '{Name.Value}': {reason}");
        return true;
    }

    // refuses a copy carrying one user's Avatar Protection into an item protected for another user
    private bool RefusedStacking(Slot parent)
    {
        if (World == null || Lumora.Warden.PermissionEngine.InSystemBypass || Security.ItemSeals.WouldStack(this, parent) is not { } stacked)
            return false;
        Logging.Logger.Log($"Slot: refused to duplicate '{Name.Value}' into '{parent.Name.Value}': it has Avatar Protection for someone else");
        Security.ItemSeals.TellStacked(World, stacked);
        return true;
    }

    private bool RefusedLeaving(World destination)
    {
        if (ReferenceEquals(destination, World) || !PublishedWorldCopies.RefusesObject(this, null, out var reason))
            return false;
        Logging.Logger.Log($"Slot: refused to copy '{Name.Value}' out of its world: {reason}");
        return true;
    }

    private void DemandCopyScope(World destination)
    {
        foreach (var component in _components)
            ComponentExecutionPolicy.Demand(component.GetType(), destination);
        foreach (var child in EnumerateAllChildren())
            child.DemandCopyScope(destination);
    }

    private Slot? DuplicateStructure(
        Slot newParent,
        Dictionary<RefID, RefID> elementMap,
        List<(Slot source, Slot clone)> slotPairs,
        List<(Component source, Component target)> componentPairs,
        List<Slot>? leftOut = null)
    {
        if (ActiveUserRoot != null && ActiveUserRoot.Slot == this)
            return null;

        var clone = newParent.AddSlot(Name.Value);
        elementMap[ReferenceID] = clone.ReferenceID;
        slotPairs.Add((this, clone));

        foreach (var component in _components)
        {
            if (component.DontDuplicate)
                continue;

            // attach behaviors off for clones, the copied data is the state and OnAttach side effects like
            // auto-attached
            // helpers and default setup would fight it
            var cloneComp = clone.AttachComponent(component.GetType(), runOnAttachBehavior: false);
            elementMap[component.ReferenceID] = cloneComp.ReferenceID;
            componentPairs.Add((component, cloneComp));
        }

        foreach (var child in _children)
        {
            if (leftOut != null && MatureContent.Marked(child))
            {
                leftOut.Add(child);
                continue;
            }
            child.DuplicateStructure(clone, elementMap, slotPairs, componentPairs, leftOut);
        }

        return clone;
    }

    private static (string Name, Func<Slot, ISyncMember?> Read)[]? _copiedSlotMembers;

    private static (string, Func<Slot, ISyncMember?>)[] CopiedSlotMembers()
    {
        var members = new List<(string, Func<Slot, ISyncMember?>)>();
        var slot = System.Linq.Expressions.Expression.Parameter(typeof(Slot), "slot");
        foreach (var field in typeof(Slot).GetFields(BindingFlags.Public | BindingFlags.Instance))
        {
            if (!typeof(ISyncMember).IsAssignableFrom(field.FieldType) || field.Name == nameof(ParentSlotRef))
                continue;
            var read = System.Linq.Expressions.Expression.Lambda<Func<Slot, ISyncMember?>>(
                System.Linq.Expressions.Expression.Convert(System.Linq.Expressions.Expression.Field(slot, field), typeof(ISyncMember)), slot);
            members.Add((field.Name, read.Compile()));
        }
        foreach (var prop in typeof(Slot).GetProperties(BindingFlags.Public | BindingFlags.Instance))
        {
            if (!typeof(ISyncMember).IsAssignableFrom(prop.PropertyType) || prop.GetIndexParameters().Length != 0 || !prop.CanRead)
                continue;
            var read = System.Linq.Expressions.Expression.Lambda<Func<Slot, ISyncMember?>>(
                System.Linq.Expressions.Expression.Convert(System.Linq.Expressions.Expression.Property(slot, prop), typeof(ISyncMember)), slot);
            members.Add((prop.Name, read.Compile()));
        }
        return members.ToArray();
    }

    private void CopySlotMembers(Slot source, Slot clone, Dictionary<RefID, RefID> elementMap,
        List<(ISyncRef cloneRef, ISyncRef sourceRef)> deferredRefs)
    {
        foreach (var (name, read) in _copiedSlotMembers ??= CopiedSlotMembers())
        {
            try
            {
                CopyMemberPair(read(source), read(clone), elementMap, deferredRefs);
            }
            catch (Exception ex)
            {
                Logging.Logger.Warn($"Failed to copy slot member {name}: {ex.Message}");
            }
        }
    }

    private sealed class CopyPlan
    {
        public int[] SyncMembers = Array.Empty<int>();
    }

    private static readonly Dictionary<Type, CopyPlan> _copyPlans = new();

    private static CopyPlan GetCopyPlan(Type type)
    {
        if (_copyPlans.TryGetValue(type, out var cached))
            return cached;

        var info = WorkerInitializer.GetInitInfo(type);
        var sync = new List<int>(info.SyncMemberFields.Length);
        for (int i = 0; i < info.SyncMemberFields.Length; i++)
        {
            if (!info.SyncMemberDontCopy[i])
                sync.Add(i);
        }

        var plan = new CopyPlan { SyncMembers = sync.ToArray() };
        _copyPlans[type] = plan;
        return plan;
    }

    private void CopyComponentData(Component source, Component target, Dictionary<RefID, RefID> elementMap,
        List<(ISyncRef cloneRef, ISyncRef sourceRef)> deferredRefs)
    {
        var plan = GetCopyPlan(source.GetType());

        // by index from the workers member table, filled once at init, no reflection per copied field
        foreach (int index in plan.SyncMembers)
        {
            try
            {
                CopyMemberPair(source.GetSyncMember(index), target.GetSyncMember(index), elementMap, deferredRefs);
            }
            catch (Exception ex)
            {
                Logging.Logger.Warn($"Failed to copy member {source.GetSyncMemberName(index)}: {ex.Message}");
            }
        }
    }

    private void CopyMemberPair(ISyncMember? sourceMember, ISyncMember? targetMember,
        Dictionary<RefID, RefID> elementMap, List<(ISyncRef cloneRef, ISyncRef sourceRef)> deferredRefs)
    {
        if (sourceMember != null && targetMember != null)
        {
            CopySyncMemberValue(sourceMember, targetMember, elementMap, deferredRefs);
        }
    }

    private void CopySyncMemberValue(ISyncMember source, ISyncMember target,
        Dictionary<RefID, RefID> elementMap, List<(ISyncRef cloneRef, ISyncRef sourceRef)> deferredRefs)
    {
        var sourceType = source.GetType();
        var targetType = target.GetType();

        if (sourceType != targetType) return;

        // register every member, field, ref, list element, so refs targeting it relocate to the clones member
        // otherwise a ref to a field stays bound to the originals field
        elementMap[source.ReferenceID] = target.ReferenceID;

        // host-only members are left for the host to fill on a guests copy
        // copied here they go out as the guests write and the host refuses them as host-only writes -xlinka
        if (target is ConflictingSyncElement { IsHostOnly: true } hostOnly && hostOnly.World?.IsAuthority == false)
            return;

        // copied values suppress attach defaults even when links were cleared or pointed outside the copy - xlinka
        if (target is SyncElement copiedElement)
            copiedElement.ValueCameFromData = true;

        // deferred, the targets clone might not exist yet. the transfer phase resolves against the complete map
        if (source is ISyncRef sourceRef && target is ISyncRef targetRef)
        {
            if (source is ISyncDelegate sourceDelegate && target is ISyncDelegate targetDelegate)
                targetDelegate.SetMethod(sourceDelegate.MethodName, sourceDelegate.StaticType);

            deferredRefs.Add((targetRef, sourceRef));
            return;
        }

        // lists like SyncList/SyncAssetList grow the clones list and copy per element, recursing so elements register
        // and nested refs defer
        if (source is ISyncList sourceList && target is ISyncList targetList)
        {
            int count = sourceList.Count;
            for (int i = 0; i < count; i++)
            {
                var sourceElement = sourceList.GetElement(i);
                var targetElement = i < targetList.Count ? targetList.GetElement(i) : targetList.AddElement();
                if (sourceElement != null && targetElement != null)
                {
                    CopySyncMemberValue(sourceElement, targetElement, elementMap, deferredRefs);
                }
            }
            return;
        }

        if (source is ISyncMemberCopy && target is ISyncMemberCopy targetCopy)
        {
            targetCopy.CopyFromSource(source, (s, t) => CopySyncMemberValue(s, t, elementMap, deferredRefs));
            return;
        }

        // a composite entry with no copy of its own like a LOD level or gradient stop gets its members walked like
        // any
        // other. skip it and every entry of a copy comes out at defaults -xlinka
        if (source is SyncElement { MemberType: SyncMemberType.Object })
        {
            var copied = new List<ISyncMember>();
            foreach (var member in CompositeMembers(sourceType))
            {
                if (MemberValue(member, source) is not ISyncMember from || MemberValue(member, target) is not ISyncMember to
                    || copied.Contains(from))
                    continue;
                copied.Add(from);
                CopySyncMemberValue(from, to, elementMap, deferredRefs);
            }
            return;
        }

        // plain field goes through its own setter, same one reflected Value hits, without a property lookup and
        // invoke per member
        if (source is IField sourceField && target is IField targetField)
        {
            var boxed = sourceField.BoxedValue;
            if (boxed != null)
            {
                try
                {
                    targetField.BoxedValue = boxed;
                }
                catch
                {
                }
            }
            return;
        }

        var sourceVal = source.GetValueAsObject();
        if (sourceVal != null)
        {
            var valueProperty = targetType.GetProperty("Value");
            if (valueProperty != null && valueProperty.CanWrite)
            {
                try
                {
                    valueProperty.SetValue(target, sourceVal);
                }
                catch
                {
                }
            }
        }
    }

    private static readonly Dictionary<Type, MemberInfo[]> _compositeMembers = new();

    internal static MemberInfo[] CompositeMembers(Type type)
    {
        lock (_compositeMembers)
        {
            if (_compositeMembers.TryGetValue(type, out var known))
                return known;
            const BindingFlags flags = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance;
            var members = new List<MemberInfo>();
            foreach (var field in type.GetFields(flags))
            {
                if (typeof(ISyncMember).IsAssignableFrom(field.FieldType))
                    members.Add(field);
            }
            foreach (var property in type.GetProperties(flags))
            {
                if (typeof(ISyncMember).IsAssignableFrom(property.PropertyType) && property.CanRead
                    && property.GetIndexParameters().Length == 0)
                    members.Add(property);
            }
            known = members.ToArray();
            _compositeMembers[type] = known;
            return known;
        }
    }

    internal static object? MemberValue(MemberInfo member, object owner)
    {
        try
        {
            return member switch
            {
                FieldInfo field => field.GetValue(owner),
                PropertyInfo property => property.GetValue(owner),
                _ => null,
            };
        }
        catch
        {
            return null;
        }
    }

    // external link stays null, a forked link would fight the original over the target. other external refs stay shared
    private void TransferReference(ISyncRef cloneRef, ISyncRef sourceRef, Dictionary<RefID, RefID> elementMap)
    {
        var sourceTarget = sourceRef.Value;
        if (sourceTarget == RefID.Null)
            return;

        if (elementMap.TryGetValue(sourceTarget, out var clonedTarget))
            cloneRef.Value = clonedTarget;
        else if (sourceRef is not ILinkRef)
            cloneRef.Value = sourceTarget;
    }

    public Slot DeepCopy(Slot newParent = null!)
    {
        return Duplicate(newParent, false);
    }

    public static List<Slot?> DuplicateTogether(IReadOnlyList<Slot> sources, IReadOnlyList<Slot> parents, bool preserveGlobalTransform = false)
    {
        // validate every source before the first clone, a rejected personal panel must leave no partial copy of its
        // local labels or contents in a shared world
        for (int i = 0; i < sources.Count && i < parents.Count; i++)
            if (sources[i] is { IsDestroyed: false } source && parents[i] is { IsDestroyed: false } parent)
                source.DemandCopyScope(parent.World);
        var copies = new List<Slot?>(sources.Count);
        var elementMap = new Dictionary<RefID, RefID>();
        var slotPairs = new List<(Slot source, Slot clone)>();
        var componentPairs = new List<(Component source, Component target)>();
        var deferredRefs = new List<(ISyncRef cloneRef, ISyncRef sourceRef)>();
        var roots = new List<(Slot source, Slot clone)>();

        for (int i = 0; i < sources.Count; i++)
        {
            var source = sources[i];
            var parent = i < parents.Count ? parents[i] : null;
            Slot? clone = null;
            if (source != null && !source.IsDestroyed && source.World != null && parent != null && !parent.IsDestroyed
                && !ReferenceEquals(parent, source) && !parent.IsDescendantOf(source) && !InsideAnother(source, sources)
                && !source.RefuseOnRoot("duplicate", RootRefusalDuplicate) && !source.RefusedBySeal() && !source.RefusedLeaving(parent.World)
                && !source.RefusedStacking(parent))
            {
                clone = source.DuplicateStructure(parent, elementMap, slotPairs, componentPairs);
                if (clone != null)
                    roots.Add((source, clone));
            }
            copies.Add(clone);
        }
        if (roots.Count == 0)
            return copies;

        var first = roots[0].source;
        foreach (var (source, target) in slotPairs)
            first.CopySlotMembers(source, target, elementMap, deferredRefs);

        foreach (var (source, target) in componentPairs)
            first.CopyComponentData(source, target, elementMap, deferredRefs);

        foreach (var (cloneRef, sourceRef) in deferredRefs)
            first.TransferReference(cloneRef, sourceRef, elementMap);

        if (preserveGlobalTransform)
        {
            foreach (var (source, clone) in roots)
            {
                clone.GlobalPosition = source.GlobalPosition;
                clone.GlobalRotation = source.GlobalRotation;
                clone.GlobalScale = source.GlobalScale;
            }
        }

        foreach (var (_, target) in componentPairs)
        {
            try
            {
                target.OnDuplicate();
            }
            catch (Exception ex)
            {
                Logging.Logger.Warn($"OnDuplicate failed for {target.GetType().Name}: {ex.Message}");
            }
        }

        return copies;
    }

    // copies one component next to itself the way a slot copy would. refs into the component follow to the copy, a
    // drive
    // aimed outside stays unset instead of fighting the original for its target -xlinka
    public Component? DuplicateComponent(Component source)
    {
        if (source == null || source.IsDestroyed || !ReferenceEquals(source.Slot, this) || World == null)
            return null;
        ComponentExecutionPolicy.Demand(source.GetType(), World);
        var clone = AttachComponent(source.GetType(), runOnAttachBehavior: false);
        var elementMap = new Dictionary<RefID, RefID> { [source.ReferenceID] = clone.ReferenceID };
        var deferredRefs = new List<(ISyncRef cloneRef, ISyncRef sourceRef)>();
        CopyComponentData(source, clone, elementMap, deferredRefs);
        foreach (var (cloneRef, sourceRef) in deferredRefs)
            TransferReference(cloneRef, sourceRef, elementMap);
        try
        {
            clone.OnDuplicate();
        }
        catch (Exception ex)
        {
            Logging.Logger.Warn($"OnDuplicate failed for {clone.GetType().Name}: {ex.Message}");
        }
        return clone;
    }

    private static bool InsideAnother(Slot slot, IReadOnlyList<Slot> sources)
    {
        foreach (var other in sources)
        {
            if (other != null && !ReferenceEquals(other, slot) && slot.IsDescendantOf(other))
                return true;
        }
        return false;
    }

    #endregion

    #region Path & Hierarchy

    public string GetPath()
    {
        if (_parent == null)
            return Name.Value;
        return _parent.GetPath() + "/" + Name.Value;
    }

    public string GetRelativePath(Slot relativeTo)
    {
        if (relativeTo == null || relativeTo == this)
            return ".";

        if (IsDescendantOf(relativeTo))
        {
            var path = new List<string>();
            var current = this;
            while (current != relativeTo)
            {
                path.Insert(0, current.Name.Value);
                current = current._parent;
            }
            return string.Join("/", path);
        }

        var ancestor = FindCommonAncestor(relativeTo);
        if (ancestor == null)
            return GetPath();

        var upCount = 0;
        var check = relativeTo;
        while (check != ancestor)
        {
            upCount++;
            check = check._parent;
        }

        var relativePath = GetRelativePath(ancestor);
        var ups = string.Join("/", Enumerable.Repeat("..", upCount));
        return ups + "/" + relativePath;
    }

    public override string ParentHierarchyToString()
    {
        return GetPath();
    }

    public string PrintHierarchy(int indent = 0)
    {
        var sb = new System.Text.StringBuilder();
        var prefix = new string(' ', indent * 2);
        sb.AppendLine($"{prefix}{Name.Value} [{_components.Count} components]");
        foreach (var child in _children)
        {
            sb.Append(child.PrintHierarchy(indent + 1));
        }
        foreach (var child in _localChildren)
        {
            sb.Append(child.PrintHierarchy(indent + 1));
        }
        return sb.ToString();
    }

    #endregion

    #region Destroy & Cleanup

    // destroys set off while applying a peer's destroy are judged as this peer on a client, the sender on host
    // the plain bypass sends unowned destroys from a client and hands a guest's destroy the host's reach -xlinka
    [ThreadStatic] private static int s_replicatedDestroyDepth;
    [ThreadStatic] private static User? s_replicatedDestroyActor;
    private static bool s_loggedNestedRefusal;

    internal static bool InsideReplicatedDestroy => s_replicatedDestroyDepth > 0;

    internal static bool MayTakeOut<T>(Networking.Sync.ReplicatedDictionary<RefID, T> collection, in RefID id)
        where T : class, IWorldElement
        => s_replicatedDestroyDepth == 0
            ? collection.MayRemoveQuietly(id)
            : s_replicatedDestroyActor is { } actor && collection.MayRemoveQuietly(id, actor, unscoped: true);

    // true when a replicated destroy set this off and that peer isnt allowed to make it
    // logged once at debug, the slot stays and its owners own destroy still reaches it
    private bool RefusedInsideReplicatedDestroy(World world)
    {
        if (s_replicatedDestroyDepth == 0 || IsLocalElement || world.SlotRegistry is not { } registry
            || !registry.ContainsKey(ReferenceID) || MayTakeOut(registry, ReferenceID))
            return false;
        if (!s_loggedNestedRefusal)
        {
            s_loggedNestedRefusal = true;
            Logging.Logger.Debug($"Slot.Destroy: '{Name.Value}' left alone; another peer's destroy set it off here and it is not {s_replicatedDestroyActor?.UserName.Value ?? "anyone"}'s to remove");
        }
        return true;
    }

    public bool MayDestroy()
    {
        if (IsDestroyed)
            return false;
        var world = World;
        if (world == null || world.IsDisposed || world.IsDestroyed)
            return true;
        if (IsProtected)
            return false;
        if (IsLocalElement)
            return true;
        return world.SlotRegistry is not { IsLoading: false, IsInInitPhase: false } registry
            || !registry.ContainsKey(ReferenceID) || registry.MayRemoveQuietly(ReferenceID);
    }

    internal bool MayBeDestroyedBy(User actor)
    {
        if (IsDestroyed || IsProtected || World is not { } world || world.IsDisposed || world.IsDestroyed)
            return false;
        return IsLocalElement || world.SlotRegistry is not { } registry || !registry.ContainsKey(ReferenceID)
            || registry.MayRemoveQuietly(ReferenceID, actor, unscoped: true);
    }

    private static bool HeldByAnother(Slot slot)
    {
        var holder = ((IPermissionGrabSurface)slot).CurrentHolder;
        return holder != null && !ReferenceEquals(holder, slot.World?.LocalUser);
    }

    public void Destroy()
    {
        if (IsDestroyed) return;
        bool teardown = World == null || World.IsDisposed || World.IsDestroyed;
        if (IsProtected && !teardown)
        {
            if (RefuseOnRoot("destroy", RootRefusalDestroy))
                return;
            Logging.Logger.Warn($"Slot.Destroy: refusing to destroy protected slot '{Name.Value}' (RefID {ReferenceID})");
            return;
        }

        if (!teardown && RefusedInsideReplicatedDestroy(World!))
            return;

        // authorise removal before teardown or refusal leaves a registered slot with destroyed contents - xlinka
        if (!teardown && !IsLocalElement && World?.SlotRegistry is { IsLoading: false, IsInInitPhase: false } own
            && own.ContainsKey(ReferenceID) && !own.MayRemove(ReferenceID))
            throw new UnauthorizedAccessException("datamodel mutation denied: destroying this slot");

        IsDestroyed = true;
        OnPrepareDestroy?.Invoke(this);

        var registry = World?.SlotRegistry;
        var survivorParent = SurvivorParent();
        foreach (var child in _children.ToArray())
        {
            // child got reparented mid-destroy, like a seat or carrier dropping its rider. a destroying slots lists
            // only
            // clear at the end so the entry is still here
            if (!ReferenceEquals(child._parent, this))
                continue;
            // rider or sitter keeps the body, lowered onto the world. a user root only goes when destroyed itself
            if (!teardown && ((child.ActiveUserRoot is { IsDestroyed: false } body && ReferenceEquals(body.Slot, child))
                || HeldByAnother(child)))
            {
                MoveSurvivorOut(child, survivorParent, fromReplication: s_replicatedDestroyDepth > 0);
                continue;
            }
            if (teardown || child.IsLocalElement || registry == null || MayTakeOut(registry, child.ReferenceID))
                child.Destroy();
            else
                MoveSurvivorOut(child, survivorParent, fromReplication: s_replicatedDestroyDepth > 0);
        }
        foreach (var child in _localChildren.ToArray())
        {
            // same as above, a loom card lifted out as its node goes stays out - xlinka
            if (ReferenceEquals(child._parent, this))
                child.Destroy();
        }

        foreach (var component in _components.ToArray())
        {
            if (teardown || IsLocalElement || MayRemoveComponentQuietly(component))
            {
                RemoveComponent(component);
            }
            else
            {
                using (World?.DataModelPermissions?.EnterSystemBypass())
                    RemoveComponentWithoutSync(component);
            }
        }

        _children.Clear();
        _localChildren.Clear();

        _parent?.DetachChildInternal(this);

        World?.ReferenceController?.UnregisterObject(this);
        World?.UnregisterSlot(this);

        Hook?.Dispose();
        DisposeSlotSyncMembers();
    }

    // removals came children first so whats still alive here couldnt be destroyed and survives at the world root
    // send nothing back, a guests echo reads as that guest destroying everyone elses things
    // runs as the system, state already judged by the authority -xlinka
    internal void DestroyFromReplication(User? remover = null)
    {
        var world = World;
        if (IsDestroyed || IsProtected || world == null || world.IsDisposed)
            return;

        var outerActor = s_replicatedDestroyActor;
        s_replicatedDestroyActor = world.IsAuthority ? remover : world.LocalUser;
        s_replicatedDestroyDepth++;
        try
        {
            ApplyReplicatedDestroy(world);
        }
        finally
        {
            s_replicatedDestroyDepth--;
            s_replicatedDestroyActor = outerActor;
        }
    }

    private void ApplyReplicatedDestroy(World world)
    {
        using var system = world.DataModelPermissions?.EnterSystemBypass();
        IsDestroyed = true;
        OnPrepareDestroy?.Invoke(this);

        var survivorParent = SurvivorParent();
        foreach (var child in _children.ToArray())
        {
            if (!child.IsDestroyed && ReferenceEquals(child._parent, this))
                MoveSurvivorOut(child, survivorParent, fromReplication: true);
        }
        foreach (var child in _localChildren.ToArray())
        {
            if (ReferenceEquals(child._parent, this))
                child.Destroy();
        }

        foreach (var component in _components.ToArray())
            RemoveComponentWithoutSync(component);

        _children.Clear();
        _localChildren.Clear();

        _parent?.DetachChildInternal(this);

        world.ReferenceController?.UnregisterObject(this);
        world.UnregisterSlot(this);

        Hook?.Dispose();
        DisposeSlotSyncMembers();
    }

    private void DisposeSlotSyncMembers()
    {
        // registry removal leaves a slot's fields in full-state snapshots, pointing at slots a joiner never receives
        // release them on local and replicated deletion
        for (int i = 0; i < SyncMemberCount; i++)
            GetSyncMember(i)?.Dispose();
    }

    // never up a level, inside the destroyers hierarchy a world object reads as the destroyers to edit -xlinka
    private Slot? SurvivorParent() => World?.RootSlot;

    // authority writes the move as system so all peers converge. others use a real write when permitted, which is
    // how a holder releases, otherwise local only till the authoritys write lands
    // a receiver never writes, the authority already did
    private static void MoveSurvivorOut(Slot child, Slot? newParent, bool fromReplication)
    {
        if (newParent == null || child.IsDestroyed)
            return;

        var world = child.World;
        // body only moves on the owners machine, pose streams in parent space so a move elsewhere is undone next
        // sample
        // elsewhere it sits on the new parent locally till the owners move arrives
        if (child.ActiveUserRoot is { IsDestroyed: false } body && ReferenceEquals(body.Slot, child) && body.ActiveUser is { } person)
        {
            if (person.IsLocal)
            {
                using (world?.DataModelPermissions?.EnterSystemBypass())
                    child.SetParent(newParent, preserveGlobalTransform: true);
            }
            else
            {
                child.ReattachLocally(newParent);
            }
            return;
        }
        if (world?.IsAuthority == true)
        {
            using (world.DataModelPermissions?.EnterSystemBypass())
                child.SetParent(newParent, preserveGlobalTransform: true);
        }
        else if (!fromReplication && child.ParentSlotRef.IsWriteAllowedQuietly())
        {
            child.SetParent(newParent, preserveGlobalTransform: true);
        }
        else
        {
            child.ReattachLocally(newParent);
        }
    }

    // what a destroy of this slot leaves standing, topmost of each. a body, another users hold, a slot this actor
    // cant remove
    // undo snapshots leave them out and hang them back on the rebuilt parent
    internal void CollectSurvivors(List<Slot> into)
    {
        into.Clear();
        CollectSurvivors(this, into);
    }

    private static void CollectSurvivors(Slot slot, List<Slot> into)
    {
        var registry = slot.World?.SlotRegistry;
        foreach (var child in slot._children)
        {
            if (child.IsDestroyed || child.IsLocalElement || !ReferenceEquals(child._parent, slot))
                continue;
            if ((child.ActiveUserRoot is { IsDestroyed: false } body && ReferenceEquals(body.Slot, child))
                || HeldByAnother(child) || (registry != null && !MayTakeOut(registry, child.ReferenceID)))
                into.Add(child);
            else
                CollectSurvivors(child, into);
        }
    }

    // moves to the world root the same way a destroy moves survivors
    internal static void LetOut(Slot survivor) => MoveSurvivorOut(survivor, survivor.World?.RootSlot, fromReplication: false);

    // undo side, same write rule. as system on the authority, else only where this machine can write
    internal static void HangBack(Slot survivor, Slot parent, float3 position, floatQ rotation, float3 scale)
    {
        var world = survivor.World;
        bool authority = world?.IsAuthority == true;
        if (!authority && !survivor.ParentSlotRef.IsWriteAllowedQuietly())
            return;
        using (authority ? world!.DataModelPermissions?.EnterSystemBypass() : default)
        {
            survivor.SetParent(parent, preserveGlobalTransform: false);
            survivor.LocalPosition.Value = position;
            survivor.LocalRotation.Value = rotation;
            survivor.LocalScale.Value = scale;
        }
    }

    public void DestroyPreservingAssets(Slot? relocateAssets = null) => DestroyKeepingAssets(relocateAssets, out _);

    // what the kept assets are in, made = a new holder at the root was made for them
    internal Slot? DestroyKeepingAssets(Slot? relocateAssets, out bool made)
    {
        made = false;
        if (RefuseOnRoot("destroy keeping assets", RootRefusalStrip))
            return null;
        if (IsDestroyed || IsProtected || World == null)
            return null;
        if (relocateAssets != null && (relocateAssets == this || relocateAssets.IsDescendantOf(this)))
            return null;
        // check before the strip, refuse after it and the components are already gone on this machine
        if (!MayDestroy())
            throw new UnauthorizedAccessException("datamodel mutation denied: destroying this slot");

        var hierarchy = new HashSet<Slot>();
        GenerateHierarchy(hierarchy);

        // a holder, or something in one, keeps what is still used right where it is. a new holder per delete of a
        // holder chained forever -xlinka
        Slot? target = relocateAssets ?? ObjectAssetHolders.HolderAround(this);
        bool madeHolder = false;
        Slot GetRelocationTarget()
        {
            if (target != null)
                return target;
            // the deleters own like anything they spawn, so a guest in a Social world can delete it again later
            target = World.AddSpawnSlot(World.RootSlot, ObjectAssetHolders.HolderName(Name.Value));
            madeHolder = true;
            return target;
        }

        var memo = new Dictionary<IAssetProvider, Slot?>();
        StripNonAssetComponents(hierarchy, memo);
        if (ReferenceEquals(target, this))
        {
            for (int i = _children.Count - 1; i >= 0; i--)
                _children[i].RelocateOrDestroyEmpty(GetRelocationTarget);
            for (int i = _localChildren.Count - 1; i >= 0; i--)
                _localChildren[i].RelocateOrDestroyEmpty(GetRelocationTarget);
            if (_components.Count == 0 && _children.Count == 0 && _localChildren.Count == 0)
            {
                Destroy();
                return null;
            }
        }
        else
        {
            RelocateOrDestroyEmpty(GetRelocationTarget);
        }
        made = madeHolder;
        return target;
    }

    public bool HasAssetsReferencedOutside() => AssetUsersOutside(firstOnly: true).Count > 0;

    // one live user outside per asset under this slot that still has one
    internal List<Slot> AssetUsersOutside(bool firstOnly = false)
    {
        var hierarchy = new HashSet<Slot>();
        GenerateHierarchy(hierarchy);
        var memo = new Dictionary<IAssetProvider, Slot?>();
        var users = new List<Slot>();
        foreach (var slot in hierarchy)
        {
            foreach (var component in slot.Components)
            {
                if (component is not IAssetProvider provider || component.IsDestroyed || component.IsLocalElement
                    || ExternalUser(provider, hierarchy, memo) is not { } user || users.Contains(user))
                    continue;
                users.Add(user);
                if (firstOnly)
                    return users;
            }
        }
        return users;
    }

    // bottom-up, drops every component that isn't an externally referenced asset provider
    // PreserveWithAssets components stay only next to a surviving provider. a local provider never stays, moved under
    // a world holder it left everyone else an empty one -xlinka
    private void StripNonAssetComponents(HashSet<Slot> hierarchy, Dictionary<IAssetProvider, Slot?> memo)
    {
        for (int i = _children.Count - 1; i >= 0; i--)
            _children[i].StripNonAssetComponents(hierarchy, memo);
        for (int i = _localChildren.Count - 1; i >= 0; i--)
            _localChildren[i].StripNonAssetComponents(hierarchy, memo);

        for (int i = _components.Count - 1; i >= 0; i--)
        {
            var component = _components[i];
            if (component.IsDestroyed)
                continue;
            if (component.PreserveWithAssets)
                continue;
            if (component is IAssetProvider provider && !component.IsLocalElement && ExternalUser(provider, hierarchy, memo) != null)
                continue;
            component.Destroy();
        }

        bool hasProvider = false;
        foreach (var component in _components)
        {
            if (component is IAssetProvider)
            {
                hasProvider = true;
                break;
            }
        }
        if (!hasProvider)
        {
            for (int i = _components.Count - 1; i >= 0; i--)
            {
                if (_components[i].PreserveWithAssets)
                    _components[i].Destroy();
            }
        }
    }

    // bottom-up, bare slots are destroyed, slots that kept components move flattened under the relocation target
    private void RelocateOrDestroyEmpty(Func<Slot> getRelocationTarget)
    {
        for (int i = _children.Count - 1; i >= 0; i--)
            _children[i].RelocateOrDestroyEmpty(getRelocationTarget);
        for (int i = _localChildren.Count - 1; i >= 0; i--)
            _localChildren[i].RelocateOrDestroyEmpty(getRelocationTarget);

        if (_components.Count == 0)
        {
            Destroy();
            return;
        }

        var target = getRelocationTarget();
        if (!ReferenceEquals(_parent, target))
            SetParent(target);
    }

    // find live users outside this tree, including users reached through its providers
    // ignore local previews, caches, destroyed components and parked undo slots - xlinka
    private static Slot? ExternalUser(IAssetProvider provider, HashSet<Slot> hierarchy, Dictionary<IAssetProvider, Slot?> memo)
    {
        if (memo.TryGetValue(provider, out var cached))
            return cached;
        memo[provider] = null;

        Slot? user = null;
        foreach (var reference in provider.References)
        {
            var element = reference as IWorldElement;
            var owner = FindOwningSlot(element);
            if (owner == null || !UsesForReal(element!, owner))
                continue;
            if (!hierarchy.Contains(owner))
            {
                user = owner;
                break;
            }
            var owningProvider = FindOwningComponent(element) as IAssetProvider;
            if (owningProvider != null && !ReferenceEquals(owningProvider, provider)
                && ExternalUser(owningProvider, hierarchy, memo) is { } through)
            {
                user = through;
                break;
            }
        }
        memo[provider] = user;
        return user;
    }

    private static bool UsesForReal(IWorldElement element, Slot owner)
    {
        if (owner.IsDestroyed || owner.IsLocalElement || element.IsDestroyed || element is SyncElement { IsLocalElement: true })
            return false;
        if (FindOwningComponent(element) is { } component && (component.IsDestroyed || component.IsLocalElement))
            return false;
        return !owner.IsInOpenPanel && !UndoGraveyard.Holds(owner);
    }

    private static Slot? FindOwningSlot(IWorldElement? element)
    {
        while (element != null)
        {
            if (element is Slot slot)
                return slot;
            if (element is Component component)
                return component.Slot;
            element = (element as SyncElement)?.Parent;
        }
        return null;
    }

    private static Component? FindOwningComponent(IWorldElement? element)
    {
        while (element != null)
        {
            if (element is Component component)
                return component;
            element = (element as SyncElement)?.Parent;
        }
        return null;
    }

    public void RemoveFromHierarchy()
    {
        if (RefuseOnRoot("removal from the hierarchy", RootRefusalRemove))
            return;
        if (IsProtected)
        {
            Logging.Logger.Warn($"Slot.RemoveFromHierarchy: refusing on protected slot '{Name.Value}' (RefID {ReferenceID})");
            return;
        }

        _isRemoved = true;
        _parent?.DetachChildInternal(this);
        _parent = null!;
        ActiveStateMoved();
        System.Threading.Interlocked.Increment(ref s_hierarchyEpoch);
    }

    // protected children skip, their Destroy() no-ops with a warning
    public void DestroyChildren()
    {
        foreach (var child in _children.ToArray())
            child.Destroy();
        foreach (var child in _localChildren.ToArray())
            child.Destroy();
    }

    public void DestroyChildren(Predicate<Slot> predicate)
    {
        foreach (var child in _children.ToArray())
        {
            if (predicate(child))
                child.Destroy();
        }
        foreach (var child in _localChildren.ToArray())
        {
            if (predicate(child))
                child.Destroy();
        }
    }

    public void DestroyDelayed(float seconds)
    {
        int updates = (int)(seconds * 60); // assumes 60 fps
        RunInUpdates(updates, Destroy);
    }

    #endregion

    #region Update

    public void UpdateComponents(float delta)
    {
        ProcessScheduledActions();

        foreach (var component in _components)
        {
            if (component.Enabled.Value)
                component.OnUpdate(delta);
        }
    }

    private void OnChanged()
    {
        QueueHookUpdate();
        Changed?.Invoke(this);
    }

    private void QueueHookUpdate()
    {
        if (Hook == null || World == null || IsDestroyed)
        {
            return;
        }

        World.UpdateManager?.RegisterHookUpdate(this);
    }

    #endregion

    #region Network Serialization

    public void Encode(BinaryWriter writer)
    {
        writer.Write((ulong)ReferenceID);
        writer.Write((ulong)(_parent?.ReferenceID ?? RefID.Null));

        EncodeSyncField(writer, Name);
        EncodeSyncField(writer, ActiveSelf);
        EncodeSyncField(writer, LocalPosition);
        EncodeSyncField(writer, LocalRotation);
        EncodeSyncField(writer, LocalScale);
        EncodeSyncField(writer, Tag);
        EncodeSyncField(writer, Persistent);
        EncodeSyncField(writer, OrderOffset);

        writer.Write(_components.Count);
        foreach (var comp in _components)
        {
            writer.Write(comp.GetType().AssemblyQualifiedName ?? comp.GetType().FullName ?? "");
            writer.Write((ulong)comp.ReferenceID);
            comp.Encode(writer);
        }

        // count only, children are encoded separately
        writer.Write(_children.Count);
        foreach (var child in _children)
        {
            writer.Write((ulong)child.ReferenceID);
        }
    }

    public void Decode(BinaryReader reader, Dictionary<RefID, object> refLookup)
    {
        var refId = new RefID(reader.ReadUInt64());
        var parentRefId = new RefID(reader.ReadUInt64());

        DecodeSyncField(reader, Name);
        DecodeSyncField(reader, ActiveSelf);
        DecodeSyncField(reader, LocalPosition);
        DecodeSyncField(reader, LocalRotation);
        DecodeSyncField(reader, LocalScale);
        DecodeSyncField(reader, Tag);
        DecodeSyncField(reader, Persistent);
        DecodeSyncField(reader, OrderOffset);

        int compCount = reader.ReadInt32();
        for (int i = 0; i < compCount; i++)
        {
            var typeName = reader.ReadString();
            var compRefId = new RefID(reader.ReadUInt64());

            var type = Type.GetType(typeName);
            if (type != null)
            {
                // attach behaviors off, they'd overwrite the decoded state with defaults and attach duplicate helpers
                var comp = AttachComponent(type, runOnAttachBehavior: false);
                comp.Decode(reader);
                refLookup[compRefId] = comp;
            }
        }

        // child refs resolve after all slots are decoded
        int childCount = reader.ReadInt32();
        for (int i = 0; i < childCount; i++)
        {
            var childRefId = new RefID(reader.ReadUInt64());
        }
    }

    private void EncodeSyncField<T>(BinaryWriter writer, Sync<T> field)
    {
        field?.Encode(writer);
    }

    private void DecodeSyncField<T>(BinaryReader reader, Sync<T> field)
    {
        field?.Decode(reader);
    }

    #endregion

    #region Binary Serialization (File Save/Load)

    public void SaveToBinary(BinaryWriter writer)
    {
        writer.Write("SLOT"); // magic
        writer.Write(1); // version

        writer.Write(Name.Value ?? "");
        writer.Write(ActiveSelf.Value);
        writer.Write(Tag.Value ?? "");
        writer.Write(Persistent.Value);
        writer.Write(OrderOffset.Value);

        WriteFloat3(writer, LocalPosition.Value);
        WriteFloatQ(writer, LocalRotation.Value);
        WriteFloat3(writer, LocalScale.Value);

        writer.Write(_components.Count);
        foreach (var comp in _components)
        {
            writer.Write(comp.GetType().AssemblyQualifiedName ?? comp.GetType().FullName ?? "");
            SaveComponentToBinary(writer, comp);
        }

        writer.Write(_children.Count);
        foreach (var child in _children)
            child.SaveToBinary(writer);
    }

    public void LoadFromBinary(BinaryReader reader)
    {
        var magic = reader.ReadString();
        if (magic != "SLOT")
            throw new InvalidDataException("Invalid slot data format");

        var version = reader.ReadInt32();
        if (version > 1)
            throw new InvalidDataException($"Unsupported slot version: {version}");

        Name.Value = reader.ReadString();
        ActiveSelf.Value = reader.ReadBoolean();
        Tag.Value = reader.ReadString();
        Persistent.Value = reader.ReadBoolean();
        OrderOffset.Value = reader.ReadInt64();

        LocalPosition.Value = ReadFloat3(reader);
        LocalRotation.Value = ReadFloatQ(reader);
        LocalScale.Value = ReadFloat3(reader);

        int compCount = reader.ReadInt32();
        for (int i = 0; i < compCount; i++)
        {
            var typeName = reader.ReadString();
            var type = Type.GetType(typeName);
            if (type != null)
            {
                // same as decode, loaded data is the state so attach behaviors stay off
                var comp = AttachComponent(type, runOnAttachBehavior: false);
                LoadComponentFromBinary(reader, comp);
            }
            else
            {
                SkipComponentData(reader);
            }
        }

        int childCount = reader.ReadInt32();
        for (int i = 0; i < childCount; i++)
        {
            var child = AddSlot();
            child.LoadFromBinary(reader);
        }
    }

    private void SaveComponentToBinary(BinaryWriter writer, Component comp)
    {
        var type = comp.GetType();
        var properties = type.GetProperties(BindingFlags.Public | BindingFlags.Instance)
            .Where(p => typeof(ISyncMember).IsAssignableFrom(p.PropertyType))
            .ToArray();

        writer.Write(properties.Length);

        foreach (var prop in properties)
        {
            writer.Write(prop.Name);
            var syncMember = prop.GetValue(comp) as ISyncMember;
            if (syncMember != null)
            {
                var value = syncMember.GetValueAsObject();
                WriteValue(writer, value!);
            }
            else
            {
                WriteValue(writer, null!);
            }
        }
    }

    private void LoadComponentFromBinary(BinaryReader reader, Component comp)
    {
        var type = comp.GetType();
        int propCount = reader.ReadInt32();

        for (int i = 0; i < propCount; i++)
        {
            var propName = reader.ReadString();
            var value = ReadValue(reader);

            var prop = type.GetProperty(propName, BindingFlags.Public | BindingFlags.Instance);
            if (prop != null && typeof(ISyncMember).IsAssignableFrom(prop.PropertyType))
            {
                var syncMember = prop.GetValue(comp) as ISyncMember;
                if (syncMember != null)
                {
                    SetSyncMemberValue(syncMember, value);
                }
            }
        }
    }

    private void SkipComponentData(BinaryReader reader)
    {
        int propCount = reader.ReadInt32();
        for (int i = 0; i < propCount; i++)
        {
            reader.ReadString(); // property name
            ReadValue(reader); // value, discarded
        }
    }

    private void SetSyncMemberValue(ISyncMember member, object value)
    {
        if (value == null) return;

        var type = member.GetType();
        var valueProp = type.GetProperty("Value");
        if (valueProp != null && valueProp.CanWrite)
        {
            try
            {
                var convertedValue = Convert.ChangeType(value, valueProp.PropertyType);
                valueProp.SetValue(member, convertedValue);
            }
            catch
            {
                try
                {
                    valueProp.SetValue(member, value);
                }
                catch
                {
                }
            }
        }
    }

    private void WriteValue(BinaryWriter writer, object value)
    {
        if (value == null)
        {
            writer.Write((byte)0); // null marker
            return;
        }

        var type = value.GetType();

        if (type == typeof(bool))
        {
            writer.Write((byte)1);
            writer.Write((bool)value);
        }
        else if (type == typeof(int))
        {
            writer.Write((byte)2);
            writer.Write((int)value);
        }
        else if (type == typeof(float))
        {
            writer.Write((byte)3);
            writer.Write((float)value);
        }
        else if (type == typeof(double))
        {
            writer.Write((byte)4);
            writer.Write((double)value);
        }
        else if (type == typeof(string))
        {
            writer.Write((byte)5);
            writer.Write((string)value ?? "");
        }
        else if (type == typeof(float3))
        {
            writer.Write((byte)6);
            WriteFloat3(writer, (float3)value);
        }
        else if (type == typeof(floatQ))
        {
            writer.Write((byte)7);
            WriteFloatQ(writer, (floatQ)value);
        }
        else if (type == typeof(float2))
        {
            writer.Write((byte)8);
            var v = (float2)value;
            writer.Write(v.x);
            writer.Write(v.y);
        }
        else if (type == typeof(float4))
        {
            writer.Write((byte)9);
            var v = (float4)value;
            writer.Write(v.x);
            writer.Write(v.y);
            writer.Write(v.z);
            writer.Write(v.w);
        }
        else if (type == typeof(color))
        {
            writer.Write((byte)10);
            var c = (color)value;
            writer.Write(c.r);
            writer.Write(c.g);
            writer.Write(c.b);
            writer.Write(c.a);
        }
        else if (type == typeof(long))
        {
            writer.Write((byte)11);
            writer.Write((long)value);
        }
        else if (type == typeof(RefID))
        {
            writer.Write((byte)12);
            writer.Write((ulong)(RefID)value);
        }
        else if (type.IsEnum)
        {
            writer.Write((byte)13);
            writer.Write(type.AssemblyQualifiedName ?? type.FullName ?? "");
            writer.Write(Convert.ToInt32(value));
        }
        else
        {
            writer.Write((byte)255);
            writer.Write(value.ToString() ?? "");
        }
    }

    private object ReadValue(BinaryReader reader)
    {
        var typeCode = reader.ReadByte();

        return typeCode switch
        {
            0 => null!,
            1 => reader.ReadBoolean(),
            2 => reader.ReadInt32(),
            3 => reader.ReadSingle(),
            4 => reader.ReadDouble(),
            5 => reader.ReadString(),
            6 => ReadFloat3(reader),
            7 => ReadFloatQ(reader),
            8 => new float2(reader.ReadSingle(), reader.ReadSingle()),
            9 => new float4(reader.ReadSingle(), reader.ReadSingle(), reader.ReadSingle(), reader.ReadSingle()),
            10 => new color(reader.ReadSingle(), reader.ReadSingle(), reader.ReadSingle(), reader.ReadSingle()),
            11 => reader.ReadInt64(),
            12 => new RefID(reader.ReadUInt64()),
            13 => ReadEnumValue(reader),
            255 => reader.ReadString(), // string fallback
            _ => null!
        };
    }

    private object ReadEnumValue(BinaryReader reader)
    {
        var typeName = reader.ReadString();
        var intValue = reader.ReadInt32();

        var type = Type.GetType(typeName);
        if (type != null && type.IsEnum)
        {
            return Enum.ToObject(type, intValue);
        }
        return intValue;
    }

    private static void WriteFloat3(BinaryWriter writer, float3 v)
    {
        writer.Write(v.x);
        writer.Write(v.y);
        writer.Write(v.z);
    }

    private static float3 ReadFloat3(BinaryReader reader)
    {
        return new float3(reader.ReadSingle(), reader.ReadSingle(), reader.ReadSingle());
    }

    private static void WriteFloatQ(BinaryWriter writer, floatQ q)
    {
        writer.Write(q.x);
        writer.Write(q.y);
        writer.Write(q.z);
        writer.Write(q.w);
    }

    private static floatQ ReadFloatQ(BinaryReader reader)
    {
        return new floatQ(reader.ReadSingle(), reader.ReadSingle(), reader.ReadSingle(), reader.ReadSingle());
    }

    #endregion

    #region ToString

    public override string ToString()
    {
        return $"Slot({Name.Value}, RefID={ReferenceID}, Children={_children.Count}, Components={_components.Count})";
    }

    #endregion
}
