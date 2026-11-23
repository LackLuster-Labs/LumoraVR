// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using Lumora.Core.Math;

namespace Lumora.Core.Components.Gizmos;

public abstract class ComponentGizmo : ImplementableComponent, IComponentGizmo, IGizmoDragHost
{
    public readonly SyncRef<Component> Target;

    // synced so the authority can clear it when that user leaves. never persisted, its editor chrome and the user
    // doesnt outlive the session either
    [NonPersistent]
    public readonly SyncRef<User> Owner;

    // no park pool here, each is a different type and cant be re-pointed at another kind of component so the toggle
    // destroys
    // this is for hiding one without losing it
    public readonly Sync<bool> Active;

    private readonly GizmoWireBuilder _wire = new();
    private readonly List<IChangeable> _watched = new();
    private readonly List<ExtentHandle> _handles = new();

    private Component? _watchedComponent;
    private Slot? _watchedSlot;
    private Slot? _followSlot;
    private Slot? _shapeRoot;
    private bool _shapeDirty;
    private bool _rebuildQueued;
    private bool _handlesBuilt;
    private int _wireVersion;

    // only the peer that ran Setup builds this gizmos slots. elsewhere the rig arrives over the wire and a second
    // peer adding its own "Shape" slot leaves a bloody duplicate for the session
    // so remote peers resolve by name and wait -xlinka
    private bool _buildsChrome;
    private int _draggingHandles;

    // guarded follow state, a target moving every frame writes nothing when the values land on the same numbers
    // like a parented object on a still hierarchy
    private float3 _followPosition = new(float.NaN, 0f, 0f);
    private floatQ _followRotation = new(float.NaN, 0f, 0f, 1f);
    private float3 _followScale = new(float.NaN, 1f, 1f);

    protected ComponentGizmo()
    {
        Target = new SyncRef<Component>(this);
        Owner = new SyncRef<User>(this);
        Active = new Sync<bool>(this, true);
    }

    // PUBLIC SURFACE

    public Component? TargetComponent => Target?.Target is { IsDestroyed: false } component ? component : null;

    bool IComponentGizmo.IsActive
    {
        get => Active?.Value ?? false;
        set
        {
            if (Active != null)
                Active.Value = value;
        }
    }

    // read in pairs, in ShapeRoot space
    public IReadOnlyList<float3> WireVertices => _wire.Vertices;

    public IReadOnlyList<color> WireColors => _wire.Colors;

    // bumped only when the wireframe actually changed, so the hook can skip a redraw
    public int WireVersion => _wireVersion;

    // carries the targets global scale. shapes emit in the components own local units, the transform does the rest
    public Slot? ShapeRoot => _shapeRoot is { IsRemoved: false, IsDestroyed: false } ? _shapeRoot : null;

    public bool IsInteracting => _draggingHandles > 0;

    public bool IsVisible => Active.Value && Enabled.Value && TargetComponent != null;

    // only the owners machine writes the rig, everyone else gets it over the wire
    public bool IsMine => Owner?.Target is { } owner && ReferenceEquals(owner, World?.LocalUser);

    // SETUP AND TEARDOWN

    public void Setup(Component target) => Setup(target, World?.LocalUser);

    public void Setup(Component target, User? owner)
    {
        if (target == null || target.IsDestroyed)
            return;

        _buildsChrome = true;
        Owner.Target = owner!;
        Active.Value = true;
        Target.Target = target;
        HandleTargetChanged();
    }

    internal void DestroySelf()
    {
        Unwatch();
        WorldGizmos.For(World)?.UntrackComponent(Target?.RawTarget, this);
        Slot?.Destroy();
    }

    private Component? _parkedComponent;
    private bool _targetGone;
    private bool _removalQueued;
    private int _hierarchyEpoch = -1;

    private void LoseTarget()
    {
        var target = _watchedComponent;
        Unwatch();
        WorldGizmos.For(World)?.UntrackComponent(target, this);
        _parkedComponent = target is { IsDestroyed: false, Slot: { IsDestroyed: false } } ? target : null;
        OnTargetGone();
    }

    private void OnTargetGone()
    {
        if (IsDestroyed)
            return;
        _targetGone = true;
        Slot?.SetLocallyHidden(true);
        if (MayTakeDown())
            QueueRemoval();
    }

    private void ShowAgain()
    {
        if (!_targetGone)
            return;
        _targetGone = false;
        Slot?.SetLocallyHidden(false);
    }

    private bool MayTakeDown()
    {
        var owner = Owner?.Target;
        return owner != null ? ReferenceEquals(owner, World?.LocalUser) : World?.IsAuthority == true;
    }

    private void QueueRemoval()
    {
        if (_removalQueued || World == null)
            return;
        _removalQueued = true;
        World.RunSynchronously(() =>
        {
            _removalQueued = false;
            if (IsDestroyed || !_targetGone || !MayTakeDown())
                return;
            using (Owner?.Target == null ? World?.DataModelPermissions?.EnterSystemBypass() : null)
                DestroySelf();
        });
    }

    // a parking delete only moves the hierarchy so this is the only per-frame work here, an int compare until
    // something gets reparented
    public override void OnUpdate(float delta)
    {
        base.OnUpdate(delta);
        int epoch = Slot.HierarchyEpoch;
        if (epoch == _hierarchyEpoch)
            return;
        _hierarchyEpoch = epoch;

        var slot = _watchedSlot;
        if (slot != null)
        {
            if (slot.IsDestroyed || UndoGraveyard.Holds(slot))
                LoseTarget();
            return;
        }
        var parked = _parkedComponent;
        if (parked == null)
            return;
        if (parked.IsDestroyed || parked.Slot is not { IsDestroyed: false } parkedSlot)
            _parkedComponent = null;
        else if (!UndoGraveyard.Holds(parkedSlot))
        {
            _parkedComponent = null;
            HandleTargetChanged();
        }
    }

    public override void OnAwake()
    {
        base.OnAwake();
        WorldGizmos.For(World)?.Enrol(this);
        Target.OnTargetChange += _ => HandleTargetChanged();
        Owner.OnTargetChange += _ => WorldGizmos.For(World)?.ReindexComponentOwner(this);
        Active.OnChanged += _ =>
        {
            RunLayoutHandles();
            NotifyChanged();
        };
    }

    public override void OnStart()
    {
        base.OnStart();
        // a gizmo that came over the wire never ran Setup, and its target ref may resolve after the component lands
        HandleTargetChanged();
        if (Slot != null)
            Slot.SubtreeStructureChanged += OnOwnStructureChanged;
    }

    // the shape slot may land after this component, on a peer that only received the gizmo
    private void OnOwnStructureChanged(Slot slot)
    {
        if (_shapeRoot is { IsRemoved: false })
            return;
        if (!EnsureShapeRoot())
            return;
        FollowTarget();
        NotifyChanged();
    }

    public override void OnUserLeft(User user)
    {
        // only the authority prunes, every peer sees the departure and a peers delete would be refused. RawTarget
        // since the leaving users ref already reads null. one naming nobody goes by its mint byte
        if (World is not { IsAuthority: true } world || user == null || Slot is not { IsDestroyed: false } slot)
            return;
        var named = Owner?.RawTarget;
        byte minted = slot.ReferenceID.GetUserByte();
        if (ReferenceEquals(user, named)
            || ((named == null || named.IsDestroyed) && RefIDConstants.IsValidUserByte(minted) && user.HoldsByte(minted)))
        {
            using (world.DataModelPermissions?.EnterSystemBypass())
                DestroySelf();
        }
    }

    public override void OnDestroy()
    {
        if (Slot != null)
            Slot.SubtreeStructureChanged -= OnOwnStructureChanged;
        Unwatch();
        var registry = WorldGizmos.For(World);
        registry?.UntrackComponent(Target?.RawTarget, this);
        registry?.Forget(this);
        base.OnDestroy();
    }

    private void HandleTargetChanged()
    {
        var target = TargetComponent;
        if (ReferenceEquals(target, _watchedComponent))
            return;

        var previous = _watchedComponent;
        Unwatch();
        var registry = WorldGizmos.For(World);
        if (previous != null)
            registry?.UntrackComponent(previous, this);
        _parkedComponent = null;

        if (target == null)
        {
            _wire.Clear();
            _wireVersion++;
            if (previous != null)
                OnTargetGone();
            NotifyChanged();
            return;
        }
        if (target.Slot is { } targetSlot && UndoGraveyard.Holds(targetSlot))
        {
            _parkedComponent = target;
            OnTargetGone();
            return;
        }

        ShowAgain();
        Watch(target);
        registry?.TrackComponent(target, this);
        EnsureShapeRoot();
        if (!_handlesBuilt && _buildsChrome)
        {
            BuildHandles();
            _handlesBuilt = true;
        }
        RebuildShape();
        FollowTarget();
    }

    // WATCHES, every source that can change the shape or pose and nothing else. a still unedited target gets no
    // callbacks at all
    private void Watch(Component target)
    {
        _watchedComponent = target;
        target.Changed += OnTargetChanged;
        WatchShapeFields();

        // lifetime hangs off the components OWN slot, the pose can come from another one, a plungers travel is
        // authored in its parents space
        var slot = target.Slot;
        if (slot != null && !slot.IsDestroyed)
        {
            _watchedSlot = slot;
            slot.OnPrepareDestroy += OnTargetSlotDestroyed;
            slot.OnComponentRemoved += OnSlotComponentRemoved;
            slot.ParentChanged += OnTargetSlotMoved;
            slot.ActiveChanged += OnTargetSlotMoved;
        }

        var follow = FollowSlot;
        if (follow == null || follow.IsDestroyed)
            follow = slot;
        if (follow == null || follow.IsDestroyed)
            return;
        _followSlot = follow;
        follow.WorldTransformChanged += OnTargetTransformChanged;
    }

    private void WatchShapeFields()
    {
        UnwatchShapeFields();
        if (_watchedComponent == null)
            return;
        CollectShapeFields(_watched);
        for (int i = 0; i < _watched.Count; i++)
        {
            if (_watched[i] != null)
                _watched[i].Changed += OnShapeFieldChanged;
        }
    }

    private void UnwatchShapeFields()
    {
        for (int i = 0; i < _watched.Count; i++)
        {
            if (_watched[i] != null)
                _watched[i].Changed -= OnShapeFieldChanged;
        }
        _watched.Clear();
    }

    private void Unwatch()
    {
        if (_watchedComponent != null)
            _watchedComponent.Changed -= OnTargetChanged;
        _watchedComponent = null;
        UnwatchShapeFields();

        if (_watchedSlot != null)
        {
            _watchedSlot.OnPrepareDestroy -= OnTargetSlotDestroyed;
            _watchedSlot.OnComponentRemoved -= OnSlotComponentRemoved;
            _watchedSlot.ParentChanged -= OnTargetSlotMoved;
            _watchedSlot.ActiveChanged -= OnTargetSlotMoved;
        }
        _watchedSlot = null;

        if (_followSlot != null)
            _followSlot.WorldTransformChanged -= OnTargetTransformChanged;
        _followSlot = null;
    }

    // the components coalesced change covers what per-field watches cant, extent from a REFERENCE like a collider or
    // renderer mesh, and the enabled flag
    private void OnTargetChanged(IChangeable changed) => MarkShapeDirty();

    private void OnShapeFieldChanged(IChangeable changed) => MarkShapeDirty();

    private void OnTargetTransformChanged(Slot slot) => FollowTarget();

    private void OnTargetSlotDestroyed(Slot slot) => LoseTarget();

    private void OnTargetSlotMoved(Slot slot)
    {
        if (UndoGraveyard.Holds(slot))
            LoseTarget();
    }

    private void OnSlotComponentRemoved(Slot slot, Component component)
    {
        if (ReferenceEquals(component, _watchedComponent))
            LoseTarget();
    }

    // deferred and coalesced, a field change can arrive mid-decode and an edit writing four fields at
    // once still has to rebuild once
    protected void MarkShapeDirty()
    {
        _shapeDirty = true;
        if (_rebuildQueued)
            return;
        _rebuildQueued = true;
        World?.RunSynchronously(() =>
        {
            _rebuildQueued = false;
            if (!IsDestroyed && _shapeDirty)
                RebuildShape();
        });
    }

    private void RebuildShape()
    {
        _shapeDirty = false;
        if (TargetComponent == null)
            return;

        // extent from something the target REFERENCES like a colliders mesh needs its watches re-aimed when the ref
        // is
        // repointed or the shape stops tracking
        // everything else keeps the set collected when the target resolved
        if (ShapeFieldsVary)
            WatchShapeFields();

        _wire.Clear();
        _wire.Tint = BaseTint;
        BuildWire(_wire);
        _wireVersion++;

        RunLayoutHandles();
        NotifyChanged();
    }

    // FOLLOW, gizmo slot carries the targets pose, a child carries its scale. two writers on one node fight like
    // hell so nothing downstream touches the gizmo slots transform
    private void FollowTarget()
    {
        // a rig destroyed this frame keeps its watches until its OnDestroy later in the same update
        var slot = _followSlot;
        var gizmoSlot = Slot;
        if (slot == null || slot.IsDestroyed || gizmoSlot == null || gizmoSlot.IsRemoved || IsDestroyed || !IsMine
            || World?.LocalUser is not { } local || !WorldGizmos.MadeBy(gizmoSlot, World, local))
            return;

        var position = slot.GlobalPosition;
        var rotation = slot.GlobalRotation;
        if (!Approximately(position, _followPosition))
        {
            _followPosition = position;
            gizmoSlot.GlobalPosition = position;
        }
        if (!Approximately(rotation, _followRotation))
        {
            _followRotation = rotation;
            gizmoSlot.GlobalRotation = rotation;
        }

        var scale = ShapeUsesTargetScale ? slot.GlobalScale : float3.One;
        if (Approximately(scale, _followScale))
            return;
        // resolve the slot BEFORE recording the value, a first resolve forces the guard open again and recording
        // first throws that fucking reset away
        if (!EnsureShapeRoot())
            return;
        _followScale = scale;
        _shapeRoot!.LocalScale.Value = scale;
        RunLayoutHandles();
    }

    private bool EnsureShapeRoot()
    {
        if (_shapeRoot is { IsRemoved: false, IsDestroyed: false })
            return true;
        var gizmoSlot = Slot;
        if (gizmoSlot == null || gizmoSlot.IsRemoved)
            return false;

        _shapeRoot = gizmoSlot.FindChild("Shape", recursive: false);
        if (_shapeRoot == null)
        {
            if (!_buildsChrome)
                return false; // still in flight from the peer that built it
            _shapeRoot = gizmoSlot.AddSlot("Shape");
            _shapeRoot.Persistent.Value = false;
        }
        // force the first write through
        _followScale = new float3(float.NaN, 1f, 1f);
        return true;
    }

    // SUBCLASS SURFACE

    // subclasses override to stay distinguishable when several are up at once
    protected virtual color BaseTint => new(0.35f, 0.95f, 0.85f, 0.9f);

    // subscribed individually, which is what keeps the gizmo silent while nothing is being edited
    protected abstract void CollectShapeFields(List<IChangeable> fields);

    // true for anything reading through a reference, where the field set can change while the target
    // stays the same
    protected virtual bool ShapeFieldsVary => false;

    // emits in the target components local space before global scale, the shape root applies the scale
    protected abstract void BuildWire(GizmoWireBuilder wire);

    // called once, when the target is first resolved
    protected virtual void BuildHandles() { }

    // called after every re-emit and after a scale change, and only on the peer that owns the rig
    protected virtual void LayoutHandles() { }

    // ownership-gated, pad positions replicate so a receiving peer would be a second writer on the same slots
    // a growing pad set would build a duplicate rig on every peer
    private void RunLayoutHandles()
    {
        if (!_buildsChrome)
            return;
        LayoutHandles();
    }

    protected T? TargetAs<T>() where T : Component => TargetComponent as T;

    // false for the handful of components whose numbers are already world metres like a LOD switch
    // distance, where re-applying the scale would draw the ring in the wrong place and a non-uniform
    // scale would turn a sphere into an ellipsoid
    protected virtual bool ShapeUsesTargetScale => true;

    // one for gizmos that opt out of the scale mirror
    protected float3 TargetScale
        => ShapeUsesTargetScale ? _followSlot?.GlobalScale ?? float3.One : float3.One;

    // defaults to the targets own slot, overridden by the few components whose extent is authored in another slots space
    protected virtual Slot? FollowSlot => TargetComponent?.Slot;

    // HANDLES

    protected IReadOnlyList<ExtentHandle> Handles => _handles;

    // pad sits at value * distancePerUnit along the axis, so a radius uses 1 and a box half-extent 0.5
    protected ExtentHandle AddHandle(string name, in float3 axis, IField<float>? field, float distancePerUnit,
        GizmoMaterialKind material, float minimum = 0f, float maximum = float.MaxValue)
    {
        var handle = CreateHandle(name, axis, distancePerUnit, material, minimum, maximum);
        handle.FloatField.Target = field!;
        return handle;
    }

    protected ExtentHandle AddHandle(string name, in float3 axis, IField<float3>? field, int vectorAxis,
        float distancePerUnit, GizmoMaterialKind material, float minimum = 0f, float maximum = float.MaxValue)
    {
        var handle = CreateHandle(name, axis, distancePerUnit, material, minimum, maximum);
        handle.VectorField.Target = field!;
        handle.VectorAxis.Value = vectorAxis;
        return handle;
    }

    private ExtentHandle CreateHandle(string name, in float3 axis, float distancePerUnit,
        GizmoMaterialKind material, float minimum, float maximum)
    {
        var gizmoSlot = Slot;
        var host = gizmoSlot.FindChild(name, recursive: false) ?? gizmoSlot.AddSlot(name);
        host.Persistent.Value = false;

        var handle = host.GetComponent<ExtentHandle>() ?? host.AttachComponent<ExtentHandle>();
        handle.TargetSlot.Target = (_followSlot ?? _watchedSlot)!;
        handle.AxisReference.Target = gizmoSlot;
        handle.LocalAxis.Value = axis;
        handle.DistancePerUnit.Value = distancePerUnit;
        handle.MinValue.Value = minimum;
        handle.MaxValue.Value = maximum;
        handle.SetPickBox(float3.Zero, float3.One * (PadSize * 1.6f));

        if (host.GetComponent<MeshRenderer>() == null)
        {
            var mesh = host.AttachComponent<Meshes.BoxMesh>();
            mesh.Size.Value = float3.One * PadSize;
            var renderer = host.AttachComponent<MeshRenderer>();
            renderer.Mesh.Target = mesh;
            renderer.ShadowCastMode.Value = ShadowCastMode.Off;
            var shared = WorldGizmos.For(World)?.GetMaterial(World, material);
            if (shared != null)
                renderer.Material.Target = shared;
        }

        // named lookup so a gizmo whose pad set grows later, like a LOD level added, can call this again without
        // stacking duplicates
        if (!_handles.Contains(handle))
            _handles.Add(handle);
        return handle;
    }

    protected void PlaceHandle(ExtentHandle? handle, in float3 localPoint)
    {
        if (handle == null || handle.IsDestroyed)
            return;
        var host = handle.Slot;
        if (host == null || host.IsRemoved)
            return;

        var scale = TargetScale;
        host.LocalPosition.Value = new float3(localPoint.x * scale.x, localPoint.y * scale.y, localPoint.z * scale.z);
        host.ActiveSelf.Value = IsVisible;

        // axis distance picks up the targets scale so the pad drag divides by the same or a scaled object edits at
        // the wrong rate
        var axis = handle.LocalAxis.Value;
        float axisScale = MathF.Abs(axis.x) * scale.x + MathF.Abs(axis.y) * scale.y + MathF.Abs(axis.z) * scale.z;
        float length = MathF.Sqrt(axis.LengthSquared);
        if (length > 1e-6f)
            axisScale /= length;
        handle.DragScale.Value = handle.DistancePerUnit.Value * MathF.Max(axisScale, 1e-4f);
    }

    // e.g. a spot-angle pad on a point light
    protected static void HideHandle(ExtentHandle? handle)
    {
        var host = handle?.Slot;
        if (host != null && !host.IsRemoved && host.ActiveSelf.Value)
            host.ActiveSelf.Value = false;
    }

    public void NotifyHandleDrag(bool dragging)
    {
        int previous = _draggingHandles;
        _draggingHandles = System.Math.Max(0, dragging ? previous + 1 : previous - 1);
        if ((previous > 0) != (_draggingHandles > 0))
            NotifyChanged();
    }

    protected const float PadSize = 0.03f;

    private static bool Approximately(in float3 a, in float3 b)
        => MathF.Abs(a.x - b.x) < 1e-5f && MathF.Abs(a.y - b.y) < 1e-5f && MathF.Abs(a.z - b.z) < 1e-5f;

    private static bool Approximately(in floatQ a, in floatQ b)
        => MathF.Abs(a.x - b.x) < 1e-5f && MathF.Abs(a.y - b.y) < 1e-5f
        && MathF.Abs(a.z - b.z) < 1e-5f && MathF.Abs(a.w - b.w) < 1e-5f;
}
