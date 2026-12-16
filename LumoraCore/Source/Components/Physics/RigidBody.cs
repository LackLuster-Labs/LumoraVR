// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using Helio.UI;
using Lumora.Simulation;
using Lumora.Core.Localization;
using Lumora.Core.Math;
using Lumora.Core.Physics;
using Lumora.Script;

namespace Lumora.Core.Components;

// Includes solid colliders on this slot and its descendants, stopping at the next rigid body.
[ComponentCategory("Physics")]
public class RigidBody : ImplementableComponent, ILiveInspectorBody
{
    // SYNC FIELDS

    // kilograms
    [Quantity(typeof(MassKind))]
    public readonly Sync<float> Mass;

    public readonly Sync<SimulationDevice> SimulationDevice;
    [Quantity(typeof(SpeedKind))]
    public readonly Sync<float3> LinearVelocity;

    // radians per second
    public readonly Sync<float3> AngularVelocity;

    public readonly Sync<bool> UseGravity;

    public readonly Sync<bool> IsKinematic;

    public readonly Sync<float> LinearDamping;

    public readonly Sync<float> AngularDamping;

    // 0 = no cap past the physics engine's own
    [Quantity(typeof(SpeedKind))]
    public readonly Sync<float> MaxSpeed;

    public readonly Sync<bool> FreezePositionX;
    public readonly Sync<bool> FreezePositionY;
    public readonly Sync<bool> FreezePositionZ;

    public readonly Sync<bool> FreezeRotationX;
    public readonly Sync<bool> FreezeRotationY;
    public readonly Sync<bool> FreezeRotationZ;

    // simulating user, the holder, else the seated user or the one pushing it, else the host
    // the host sets it, everyone elses copy follows the object
    [NonPersistent]
    [DontCopy]
    public readonly SyncRef<User> SimulatingUser;

    // see BodySpace. while simulated the body follows this slot and not its parent, without moving
    // in the hierarchy. empty = the parent
    public readonly SyncRef<Slot> SimulationSpace;

    // which parts follow SimulationSpace, the rest follow the parent
    public readonly Sync<bool> SpacePosition;
    public readonly Sync<bool> SpaceRotation;
    public readonly Sync<bool> SpaceScale;

    // the space in use and the pose in it, written by the simulating machine
    [NonPersistent]
    [DontCopy]
    [HideInInspector]
    public readonly SyncRef<Slot> SpaceNow;
    [NonPersistent]
    [DontCopy]
    [HideInInspector]
    public readonly Sync<int> SpaceNowParts;
    [NonPersistent]
    [DontCopy]
    [HideInInspector]
    public readonly Sync<float3> PositionInSpace;
    [NonPersistent]
    [DontCopy]
    [HideInInspector]
    public readonly Sync<floatQ> RotationInSpace;
    [NonPersistent]
    [DontCopy]
    [HideInInspector]
    public readonly Sync<float3> ScaleInSpace;

    private readonly SimulationAuthority _authority;

    // RUNTIME STATE

    public string SimulationStatus { get; set; } = "CPU";
    public long SimulationGpuBytes { get; set; }

    // owner-local, only valid on the simulating peer
    public bool IsSleeping { get; set; }

    // owner-local, only valid on the simulating peer
    public bool IsColliding { get; set; }

    public void BuildInspectorBody(UIBuilder ui)
    {
        InspectorStats.AddRow(ui, "Inspector.Physics.Simulation".AsLocale("Simulation"), SimulationStatus);
        InspectorStats.AddRow(ui, "Inspector.Physics.WorldGpuBuffers".AsLocale("World GPU buffers"), $"{SimulationGpuBytes / 1048576.0:F2} MiB");
        BodySpaceInspector.Build(ui, this);
    }

    string ILiveInspectorBody.InspectorState() => BodySpaceInspector.State(this);

    // INITIALIZATION

    public RigidBody()
    {
        Mass = new Sync<float>(this, 1f);
        SimulationDevice = new Sync<SimulationDevice>(this, Lumora.Simulation.SimulationDevice.Automatic);
        LinearVelocity = new Sync<float3>(this, float3.Zero);
        AngularVelocity = new Sync<float3>(this, float3.Zero);
        UseGravity = new Sync<bool>(this, true);
        IsKinematic = new Sync<bool>(this, false);
        LinearDamping = new Sync<float>(this, 0.05f);
        AngularDamping = new Sync<float>(this, 0.05f);
        MaxSpeed = new Sync<float>(this, 0f);
        FreezePositionX = new Sync<bool>(this, false);
        FreezePositionY = new Sync<bool>(this, false);
        FreezePositionZ = new Sync<bool>(this, false);
        FreezeRotationX = new Sync<bool>(this, false);
        FreezeRotationY = new Sync<bool>(this, false);
        FreezeRotationZ = new Sync<bool>(this, false);
        SimulatingUser = new SyncRef<User>(this);
        SimulationSpace = new SyncRef<Slot>(this);
        SpacePosition = new Sync<bool>(this, true);
        SpaceRotation = new Sync<bool>(this, true);
        SpaceScale = new Sync<bool>(this, false);
        SpaceNow = new SyncRef<Slot>(this);
        SpaceNowParts = new Sync<int>(this, 0);
        PositionInSpace = new Sync<float3>(this, float3.Zero);
        RotationInSpace = new Sync<floatQ>(this, new floatQ(0f, 0f, 0f, 0f));
        ScaleInSpace = new Sync<float3>(this, float3.One);
        _authority = new SimulationAuthority(this, SimulatingUser, Settled, RunApplyChanges, keepThrower: false);
    }

    public override void OnAwake()
    {
        base.OnAwake();
        WatchMoves(true);
        // an inactive slot stops updating, this event is the only signal the hook gets -xlinka
        Slot.ActiveChanged += OnSlotActiveChanged;
        Slot.SubtreeStructureChanged += OnSubtreeChanged;
        // a grab puts the object under the holder's user, moving simulation to that machine
        Slot.ActiveUserRootChanged += OnOwnerChanged;
        // only the host sets the simulating user, whoever it names takes over
        SimulatingUser.MarkHostOnly();
        SimulatingUser.OnTargetChange += OnNamed;
        SimulationSpace.OnTargetChange += OnSpaceChanged;
        SpaceNow.OnTargetChange += OnSpaceChanged;
    }

    public override void OnStart()
    {
        base.OnStart();
        OnSpaceChanged(SimulationSpace);
        OnSpaceChanged(SpaceNow);
        GatherColliders();
        Slot.GetComponent<Grabbable>()?.TellBody();
    }

    public override void OnDestroy()
    {
        if (Slot != null)
        {
            WatchMoves(false);
            Slot.ActiveChanged -= OnSlotActiveChanged;
            Slot.SubtreeStructureChanged -= OnSubtreeChanged;
            Slot.ActiveUserRootChanged -= OnOwnerChanged;
        }
        SimulatingUser.OnTargetChange -= OnNamed;
        SimulationSpace.OnTargetChange -= OnSpaceChanged;
        SpaceNow.OnTargetChange -= OnSpaceChanged;
        if (_space != null)
        {
            if (Slot != null)
                Slot.WorldTransformChanged -= OnMovedInSpace;
            _space.Gone();
        }
        foreach (var collider in _colliders)
        {
            if (collider.Body != this)
                continue;
            collider.Body = null;
            if (!collider.IsDestroyed)
                collider.RunApplyChanges();
        }
        _colliders.Clear();
        base.OnDestroy();
    }

    // COLLIDERS

    private readonly List<Collider> _colliders = new();
    private readonly HashSet<Collider> _gathered = new();
    private readonly List<Collider> _gatherOrder = new();
    private bool _collidersDirty = true;
    private bool _gatherQueued;

    // every peer gathers simulating or not, a collider handed here stops being its own body on every machine
    public IReadOnlyList<Collider> Colliders
    {
        get
        {
            if (_collidersDirty)
                GatherColliders();
            return _colliders;
        }
    }

    public void MarkCollidersDirty()
    {
        if (IsDestroyed)
            return;
        _collidersDirty = true;
        RunApplyChanges();
        if (_gatherQueued || World == null)
            return;
        _gatherQueued = true;
        World.RunInUpdates(1, () =>
        {
            _gatherQueued = false;
            if (_collidersDirty && !IsDestroyed)
                GatherColliders();
        });
    }

    // nearest rigid body at or above a slot, the one a solid collider there belongs to
    public static RigidBody? Above(Slot? slot)
    {
        for (var s = slot; s != null; s = s.Parent)
        {
            var body = s.GetComponent<RigidBody>();
            if (body != null && !body.IsDestroyed)
                return body;
        }
        return null;
    }

    private void OnSubtreeChanged(Slot _) => MarkCollidersDirty();

    // writes the body's last physics pose to the object before something reads it
    // with many bodies moving the object is only written every few steps
    public void RefreshPose() => (Hook as IRigidBodyHook)?.WritePoseNow();

    // pose drawn this frame, the slots own pose when the hook draws it nowhere else
    public void ShownPose(out float3 position, out floatQ rotation)
    {
        if (Hook is IRigidBodyHook hook && hook.TryShownPose(out position, out rotation))
            return;
        position = Slot.GlobalPosition;
        rotation = Slot.GlobalRotation;
    }

    // a collider further down the model moved, repose its shape relative to the body
    public void MarkPartMoved() => RunApplyChanges();

    private void GatherColliders()
    {
        _collidersDirty = false;
        _gathered.Clear();
        _gatherOrder.Clear();
        if (!IsDestroyed && Slot != null && !Slot.IsDestroyed)
            Gather(Slot, isRoot: true);

        foreach (var collider in _colliders)
        {
            if (_gathered.Contains(collider) || collider.Body != this)
                continue;
            collider.Body = null;
            if (!collider.IsDestroyed)
                collider.RunApplyChanges();
        }
        foreach (var collider in _gatherOrder)
        {
            if (collider.Body == this)
                continue;
            collider.Body = this;
            collider.RunApplyChanges();
        }
        _colliders.Clear();
        _colliders.AddRange(_gatherOrder);
    }

    private void Gather(Slot slot, bool isRoot)
    {
        if (slot.IsDestroyed)
            return;
        if (!isRoot && slot.GetComponent<RigidBody>() is { IsDestroyed: false })
            return;
        foreach (var component in slot.Components)
        {
            if (component is Collider { IsDestroyed: false } collider && collider.IsSolid && _gathered.Add(collider))
                _gatherOrder.Add(collider);
        }
        foreach (var child in slot.Children)
            Gather(child, isRoot: false);
    }

    private void OnSlotActiveChanged(Slot _) => RunApplyChanges();

    // the simulating hook reports velocity here. output only, not a change for the hook to apply, or every moving
    // body requeues its hook each step
    public void ReportMotion(in float3 linear, in float3 angular)
    {
        if (!LinearVelocity.SetSimulatedValue(linear))
            LinearVelocity.Value = linear;
        if (!AngularVelocity.SetSimulatedValue(angular))
            AngularVelocity.Value = angular;
    }

    protected override void OnSyncMemberChanged(IChangeable member)
    {
        if (ReferenceEquals(member, LinearVelocity) || ReferenceEquals(member, AngularVelocity))
            return;
        // these are read every physics step anyway
        if (_space != null && (ReferenceEquals(member, PositionInSpace) || ReferenceEquals(member, RotationInSpace) || ReferenceEquals(member, ScaleInSpace)))
            return;
        base.OnSyncMemberChanged(member);
    }

    // true once it was physics held or given a SimulationSpace. most bodies never are, so the
    // hook checks neither until ExtrasCame
    public bool HasExtras { get; private set; }

    private void GetExtras()
    {
        if (HasExtras)
            return;
        HasExtras = true;
        (Hook as IRigidBodyHook)?.ExtrasCame();
    }

    // made the first time a space is named, nearly every body does without
    private BodySpace? _space;

    public bool InSpace => _space is { Active: true };

    private void OnSpaceChanged(SyncRef<Slot> changed)
    {
        if (World is not { } world || IsDestroyed || Slot == null)
            return;
        if (_space == null)
        {
            if (changed.Value.IsNull)
                return;
            bool watching = _watchingMoves;
            WatchMoves(false);
            _space = new BodySpace(this);
            WatchMoves(watching);
            Slot.WorldTransformChanged += OnMovedInSpace;
            GetExtras();
        }
        _space.List(world);
    }

    private void OnMovedInSpace(Slot _) => _space?.OnOwnMoved();

    // applies a changed SimulationSpace, call before the hook reads the rest
    public void SettleSpace() => _space?.Settle();

    // in a locked world a grab moves the body here straight away, but the host only
    // takes velocity from the user it named
    public bool SpeedWaits => Gripped != null && !ReferenceEquals(SimulatingUser.Target, World?.LocalUser)
        && World is { IsAuthority: false, DataModelPermissions.SocialLock: true };

    public void WriteSimulatedPose(in float3 position, in floatQ rotation)
    {
        if (_space is { Active: true } space)
            space.Write(position, rotation);
        else
            Slot.SetSimulatedPose(position, rotation);
    }

    // pose of the space at one moment, used to carry a stored pose along with it
    public readonly struct SpaceMark
    {
        private readonly float3 _at;
        private readonly floatQ _turn;
        private readonly floatQ _facing;
        private readonly Slot? _place;
        private readonly Slot? _facer;

        internal SpaceMark(Slot? place, Slot? facer)
        {
            _place = place;
            _facer = facer;
            _at = place?.GlobalPosition ?? float3.Zero;
            _turn = place?.GlobalRotation ?? floatQ.Identity;
            _facing = facer?.GlobalRotation ?? floatQ.Identity;
        }

        // false when the space didnt move or is a different one now
        public bool Moved(in SpaceMark now)
            => _place != null && ReferenceEquals(_place, now._place) && ReferenceEquals(_facer, now._facer) && (float3.DistanceSquared(_at, now._at) > 1e-12f
                || MathF.Abs(floatQ.Dot(_turn, now._turn)) < 0.99999999f || MathF.Abs(floatQ.Dot(_facing, now._facing)) < 0.99999999f);

        public void Carry(in SpaceMark now, ref float3 position, ref floatQ rotation)
        {
            position = now._at + now._turn * (_turn.Inverse * (position - _at));
            rotation = (now._facing * (_facing.Inverse * rotation)).Normalized;
        }

        public float3 Turned(in SpaceMark now, in float3 way) => now._facing * (_facing.Inverse * way);
    }

    public SpaceMark MarkSpace() => _space is { Active: true } space ? space.Mark() : default;

    internal void TellSpaceMoved() => (Hook as IRigidBodyHook)?.SpaceMoved();

    private User? _underUser;

    private void OnOwnerChanged(Slot _)
    {
        var now = Slot?.ActiveUser;
        if (now == null && _underUser != null)
            _authority.LetGo(_underUser);
        _underUser = now;
        _authority.Look();
        RunApplyChanges();
    }

    // item whose hands pull on this body while its held in UsePhysics mode, else null
    public Grabbable? Gripped { get; private set; }

    // world time the person pulling on it last changed, -infinity before the first one
    internal double GrippedAt { get; private set; } = double.NegativeInfinity;

    private User? _gripper;

    internal void Grip(Grabbable? by)
    {
        var user = by?.PullingUser;
        if (by == null && Gripped == null)
            return;
        Gripped = by;
        _authority.Gripped = by != null;
        GetExtras();
        if (!ReferenceEquals(user, _gripper))
        {
            if (_gripper != null)
                _authority.LetGo(_gripper);
            _gripper = user;
            GrippedAt = World?.Time.TotalTime ?? 0d;
            _authority.Taken(user);
            foreach (var view in Slot.GetComponentsInChildren<HolderViewOverride>())
                view.Look();
        }
        _authority.Look();
        RunApplyChanges();
    }

    // a name the host wouldnt give, like an edit by hand, gets put right on the next look
    private void OnNamed(SyncRef<User> _)
    {
        _authority.Look();
        RunApplyChanges();
    }

    // a users body hit this one this physics step on this machine, the local user or the stand-in for a remote one
    // the pusher simulates it from then, see SimulationAuthority
    public void Touched(User user) => _authority.Touched(user);

    // at rest by the object's pose, hasn't moved for a while. the simulating machine may know sooner
    private float3 _stillAt;
    private double _stillSince;

    private bool Settled()
    {
        var slot = Slot;
        var world = World;
        if (slot == null || world == null)
            return true;
        double now = world.Time.TotalTime;
        var at = slot.GlobalPosition;
        if (float3.DistanceSquared(at, _stillAt) > 0.005f * 0.005f)
        {
            _stillAt = at;
            _stillSince = now;
        }
        return now - _stillSince > 0.5 || (IsSimulationOwner && IsSleeping);
    }

    // a body this machine doesn't simulate still follows its object, so casts and searches hit it where the object
    // is, and a resting, carried or disabled one resumes from where it was put
    // only on a move so a still one costs nothing. the hook notes it and does the work once a frame
    private void OnSlotMoved(Slot _)
    {
        if (Hook is IRigidBodyHook body)
            body.SlotMoved();
        else
            RunApplyChanges();
    }

    private void OnSlotMovedWithSpace(Slot _)
    {
        // the parent moved but this body follows its space, put it back before that counts as a move
        _space?.Settle();
        if (Hook is IRigidBodyHook body)
            body.SlotMovedWithSpace();
        else
            RunApplyChanges();
    }

    private bool _watchingMoves;

    // off while the hook moves the object every physics step or each write would queue a notice
    // on again once the body rests or stops being simulated here
    public void WatchMoves(bool watch)
    {
        if (watch == _watchingMoves || Slot == null)
            return;
        _watchingMoves = watch;
        Action<Slot> moved = _space == null ? OnSlotMoved : OnSlotMovedWithSpace;
        if (watch)
            Slot.WorldTransformChanged += moved;
        else
            Slot.WorldTransformChanged -= moved;
    }

    public override void OnInit()
    {
        base.OnInit();

        // attach here not OnAwake, OnAwake runs inside the allocation soft-block and a component created there logs a
        // "RefID allocation during OnAwake" warning per bloody member. OnInit runs after the block is released
        // only the machine that made the body, the rest get it with the body. one made on each machine stays behind as an
        // unsent add and the host then throws out the first component a guest puts on the body - xlinka
        var respawnData = Slot.GetComponent<RespawnData>();
        if (respawnData == null && IsMintedHere)
        {
            respawnData = Slot.AttachComponent<RespawnData>();
            respawnData.StoreCurrentPosition();
        }
    }

    // AUTHORITY

    public bool IsSimulationOwner
    {
        get
        {
            var world = World;
            if (world == null)
                return false;

            // local element, only exists here, so this machine moves it
            if (IsLocalElement)
                return true;

            // under a user's root, that user's peer simulates it. IsUnderLocalUser is structural and survives the
            // allocation-byte/ownership-link lag at join -xlinka
            var userRoot = Slot?.ActiveUserRoot;
            if (userRoot != null)
                return Slot!.IsUnderLocalUser;

            // world content, whoever the host names, else the host. pushing it here takes over straight away
            return _authority.Runs();
        }
    }

    // non-owner mustnt ApplyChanges here, a replicated velocity/pose write kicks off a local sim that diverges and
    // its a mess
    // ImplementableComponent.OnStart still creates the body on every peer -xlinka
    public override void OnChanges()
    {
        if (IsSimulationOwner)
            base.OnChanges();
    }

    // FORCE METHODS

    // no-op on a non-owner, only the simulating peer integrates forces
    public void AddForce(float3 force)
    {
        if (!IsSimulationOwner)
            return;
        PendingForce += force;
        RunApplyChanges();
    }

    // instantaneous velocity change, no-op on a non-owner
    public void AddImpulse(float3 impulse)
    {
        if (!IsSimulationOwner)
            return;
        PendingImpulse += impulse;
        RunApplyChanges();
    }

    // no-op on a non-owner
    public void AddTorque(float3 torque)
    {
        if (!IsSimulationOwner)
            return;
        PendingTorque += torque;
        RunApplyChanges();
    }

    // reset and respawn make slot pose authoritative for one physics frame or the next step overwrites it - xlinka
    public bool HasPendingTeleport;
    public void Teleport(float3 position, floatQ rotation)
    {
        Slot.GlobalPosition = position;
        Slot.GlobalRotation = rotation;
        LinearVelocity.Value = float3.Zero;
        AngularVelocity.Value = float3.Zero;
        HasPendingTeleport = true;
        RunApplyChanges();
    }
    public const float MaxTransferSpeed = 64f;
    public const float MaxTransferSpin = 64f;

    // bounded = clamped to MaxTransferSpeed and MaxTransferSpin for throws, unbounded = anything finite for scripts
    public void SetVelocities(float3 linear, float3 angular, bool bounded = true)
    {
        if (!IsSimulationOwner)
            return;

        PendingLinearVelocity = Bound(linear, bounded ? MaxTransferSpeed : float.PositiveInfinity);
        PendingAngularVelocity = Bound(angular, bounded ? MaxTransferSpin : float.PositiveInfinity);
        HasPendingVelocity = true;
        RunApplyChanges();
    }

    private static float3 Bound(float3 value, float limit)
    {
        float lengthSquared = value.LengthSquared;
        if (!float.IsFinite(lengthSquared))
            return float3.Zero;
        return lengthSquared > limit * limit ? value.Normalized * limit : value;
    }

    // pending forces, consumed by the hook on its next apply
    public float3 PendingForce;
    public float3 PendingImpulse;
    public float3 PendingTorque;

    public float3 PendingLinearVelocity;
    public float3 PendingAngularVelocity;
    public bool HasPendingVelocity;

    // the velocity is for the slots origin, the centre of mass can be somewhere else
    public bool PendingAtOrigin;

    // called by the hook after applying pending forces
    public void ClearPendingForces()
    {
        PendingForce = float3.Zero;
        PendingImpulse = float3.Zero;
        PendingTorque = float3.Zero;
        PendingLinearVelocity = float3.Zero;
        PendingAngularVelocity = float3.Zero;
        HasPendingVelocity = false;
        PendingAtOrigin = false;
    }
}

