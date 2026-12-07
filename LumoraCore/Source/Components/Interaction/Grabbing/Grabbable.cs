// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using Lumora.Core.Components.Interaction;
using Lumora.Core.Math;
using Lumora.Warden;
using Lumora.Script;

namespace Lumora.Core.Components;

[ComponentCategory("Interaction")]
public sealed class Grabbable : Component, IGrabbable, ISlotGrabSurface, IGrabHolderSurface
{
    public readonly Sync<bool> AllowGrab = new();
    public readonly Sync<bool> Scalable = new();
    [OldName("Receivable")]
    public readonly Sync<bool> Droppable = new();
    [OldName("AllowOnlyPhysicalGrab")]
    public readonly Sync<bool> HandGrabOnly = new();
    public readonly Sync<int> GrabPriority = new();
    public readonly Sync<int> InteractionPriority = new();

    [OldName("AllowSteal")]
    public readonly Sync<bool> AllowSnatch = new();

    // disabled while held means let go, dont stay stuck under the hand -xlinka
    [OldName("DropOnDisable")]
    public readonly Sync<bool> ReleaseOnDisable = new();

    public readonly Sync<bool> BlockWhenWorn = new();

    // a parent that refuses it back, IReleaseReturnBlock like a socket or a drop surface, sends it to the root
    public readonly Sync<bool> ReturnToParent = new();

    // destroyed on release. the authority does it when the release lands so it works for guests on world content too
    [OldName("DestroyOnRelease")]
    public readonly Sync<bool> DiscardOnRelease = new();

    [OldName("EditModeOnly")]
    public readonly Sync<bool> BuildersOnly = new();

    public readonly Sync<GrabUserFilter> UserFilter = new();

    [OldName("OnlyUsers")]
    public readonly SyncRefList<User> AllowedUsers = new();

    // priority while already held, null keeps GrabPriority
    public readonly Sync<int?> HeldGrabPriority = new();

    // THROW TUNABLES
    // ThrowMultiplier scales linear and spin. MaxThrowSpeed in m/s, applied by the simulating peer not the sender -xlinka
    public readonly Sync<bool> KeepMomentum = new();
    public readonly Sync<float> ThrowMultiplier = new();
    [Quantity(typeof(SpeedKind))]
    public readonly Sync<float> MaxThrowSpeed = new();

    // world units. releasing hand writes these since a guest can throw a prop it doesnt own
    // every peer reads on holder clear, only the bodys simulator acts -xlinka
    [NonPersistent]
    [Quantity(typeof(SpeedKind))]
    public readonly Sync<float3> ReleaseLinearVelocity = new();

    [NonPersistent]
    public readonly Sync<float3> ReleaseAngularVelocity = new();

    // replicated holder, null = not held. every peer reads the holder from here -xlinka
    public readonly SyncRef<Grabber> GrabberRef = new();

    // parent before the grab, replicated so ANY peer or the host when the holder disconnects can put it back. null
    // when not held -xlinka
    public readonly SyncRef<Slot> LastParentRef = new();

    // releasing hand while a socket or surface eases this in, IPermissionGrabSurface.Placer keeps pose writes open
    // written in the release itself so only the holder can name a hand here -xlinka
    [NonPersistent]
    public readonly SyncRef<Grabber> PlacedBy = new();

    // hand releasing on this machine, valid for that update only
    // a placer claims the placing during the release, same batch as the holder clear -xlinka
    private Grabber? _releasedBy;
    private ulong _releasedUpdate;
    private int _placings;

    // set while our own grab writes the holder so its change event isn't mistaken for an authority write
    private bool _grabbingHere;

    // last holder seen locally to spot a steal, the ref changing under us -xlinka
    private Grabber? _lastKnownHolder;

    // the pending release came from a hand that measured a throw. local to the releaser -xlinka
    private bool _momentumStaged;

    private GrabMoveUndo? _moveUndo;
    internal int GrabRevision { get; private set; }
    internal bool IsBeingPlaced => _placings > 0;

    // specialized carries like graph nodes and magnets record their own full undo step
    internal void SuppressMoveUndo() => _moveUndo = null;

    // a tool taken up by the grip leaves the hand's grab while in use and comes back on release
    // its move is from where it lay to where it's dropped, so the step from the first grab carries over
    internal GrabMoveUndo? TakeMoveUndo()
    {
        var undo = _moveUndo;
        _moveUndo = null;
        return undo;
    }

    internal void CarryMoveUndo(GrabMoveUndo? undo)
    {
        if (undo != null && IsGrabbed)
            _moveUndo = undo;
    }

    public bool IsGrabbed => GrabberRef.Target != null;
    public Grabber? Grabber => GrabberRef.Target;

    // PERMISSION GATE VIEW
    // only the two replicated grab refs count, everything else here stays owner-gated -xlinka

    bool IPermissionGrabSurface.AllowsGrab => !IsDestroyed && Enabled.Value && AllowGrab.Value;

    // the host judges a remote claim here, seal included or a changed game could still lift a sealed part off
    bool IPermissionGrabSurface.AllowsGrabBy(IPermissionActor actor)
        => actor is User user && PassesUserGates(user)
            && !(BlockWhenWorn.Value && Slot?.ActiveUserRoot != null)
            && !OnAnotherPerson(user)
            && Slot is { } slot && !DriveHolds(slot)
            && !Security.ItemSeals.KeepsPart(slot, Security.ItemSeals.AccountOf(user));

    // a fresh grab on something on another persons body takes it off them, worn or tucked inside what they hold, and
    // once its in a hand its loose enough to bin. only a thing already held goes by the steal rules, the rest needs
    // that persons yes -xlinka
    private bool OnAnotherPerson(User? claimant)
    {
        if (GrabberRef.Target != null || claimant == null)
            return false;
        var person = Slot?.ActiveUserRoot?.ActiveUser;
        return person is { IsDestroyed: false } && !ReferenceEquals(person, claimant) && !Networking.Session.SessionEditConsent.Allows(person, claimant);
    }

    // driven transform belongs to whatever drives it, a grab fights the driver every frame and it snaps the fuck
    // back. a hooked drive takes the write itself, scale only counts on what can be resized
    private bool DriveHolds(Slot slot)
        => Holds(slot.LocalPosition) || Holds(slot.LocalRotation) || (Scalable.Value && Holds(slot.LocalScale));

    private static bool Holds(Networking.Sync.SyncElement field) => field.IsDriven && !field.IsHooked;

    bool IPermissionGrabSurface.AllowsSteal => AllowSnatch.Value;

    IPermissionActor? IPermissionGrabSurface.CurrentHolder => GrabberRef.Target?.OwningUser;

    IPermissionActor? IPermissionGrabSurface.Placer => PlacedBy.Target?.OwningUser;

    RefID IGrabHolderSurface.GrabHolderRefId => GrabberRef.ReferenceID;

    GrabWriteKind IPermissionGrabSurface.ClassifyGrabWrite(IPermissionTarget? member)
    {
        if (ReferenceEquals(member, GrabberRef))
            return GrabWriteKind.HolderRef;
        if (ReferenceEquals(member, LastParentRef)
            || ReferenceEquals(member, ReleaseLinearVelocity)
            || ReferenceEquals(member, ReleaseAngularVelocity)
            || ReferenceEquals(member, PlacedBy))
            return GrabWriteKind.GrabState;
        return GrabWriteKind.None;
    }

    // a carried object moves its whole slot, parent position rotation and scale
    bool ISlotGrabSurface.MovesSlotMember(Slot slot, IPermissionTarget member) => ReferenceEquals(slot, Slot);

    bool IGrabbable.Scalable => Scalable.Value;
    bool IGrabbable.Droppable => Droppable.Value;
    bool IGrabbable.HandGrabOnly => HandGrabOnly.Value;
    int IGrabbable.GrabPriority => IsGrabbed && HeldGrabPriority.Value is int held ? held : GrabPriority.Value;
    bool IGrabbable.CanBeStolen => AllowSnatch.Value;

    public int InteractionTargetPriority => InteractionPriority.Value;

    public InteractionDescription GetInteractionDescription(InteractionBeam laser)
    {
        // grab cursor only when a grab would work, allowed AND free or stealable. a locked held object reads disabled -xlinka
        bool grabbable = AllowGrab.Value && (!IsGrabbed || AllowSnatch.Value)
            && !(BlockWhenWorn.Value && Slot?.ActiveUserRoot != null)
            && PassesUserGates(World?.LocalUser);
        // in the users other hand and resizable, a grip from this beam stretches it
        bool stretch = IsGrabbed && laser.Slot?.GetComponentInParents<Tool>()?.Grabber is { } hand && hand.IsScaleCandidate(this);
        return new InteractionDescription
        {
            Name = Slot?.SlotName.Value,
            Cursor = stretch ? LaserCursor.Scale : grabbable ? LaserCursor.Grab : LaserCursor.Disabled,
            ForceActivate = false,
        };
    }

    public event Action<IGrabbable>? OnLocalGrabbed;
    public event Action<IGrabbable>? OnLocalReleased;

    public override void OnAwake()
    {
        base.OnAwake();
        // runs on every instance incl network-decoded ones unlike OnInit. watches the holder ref so a steal the host
        // grants drops it locally -xlinka
        GrabberRef.OnTargetChange += OnHolderChanged;
    }

    // a copy the authority made for one of our hands turns up already held and setting the holder during the build
    // raised no event
    public override void OnStart()
    {
        base.OnStart();
        var holder = GrabberRef.Target;
        _lastKnownHolder ??= holder;
        if (holder != null && IsLocalGrabber(holder) && holder.Adopt(this))
            OnLocalGrabbed?.Invoke(this);
    }

    public override void OnInit()
    {
        base.OnInit();
        AllowGrab.Value = true;
        Scalable.Value = true;
        Droppable.Value = true;
        HandGrabOnly.Value = false;
        GrabPriority.Value = 0;
        InteractionPriority.Value = 0;
        AllowSnatch.Value = false;
        ReleaseOnDisable.Value = true;
        BlockWhenWorn.Value = false;
        ReturnToParent.Value = true;
        DiscardOnRelease.Value = false;
        BuildersOnly.Value = false;
        UserFilter.Value = GrabUserFilter.Anyone;
        KeepMomentum.Value = true;
        ThrowMultiplier.Value = 1f;
        // the throw ceiling, a body's own MaxSpeed can cut it lower after release -xlinka
        MaxThrowSpeed.Value = 8f;
    }

    // copy starts unheld. made while the original is held it claims that holder, a hand that doesnt list it, and
    // turns ungrabbable -xlinka
    public override void OnDuplicate()
    {
        base.OnDuplicate();
        if (GrabberRef.Value.IsNull && LastParentRef.Value.IsNull && PlacedBy.Value.IsNull)
            return;
        using (World?.DataModelPermissions?.EnterSystemBypass())
        {
            GrabberRef.Target = null!;
            LastParentRef.Target = null!;
            PlacedBy.Target = null!;
        }
    }

    public override void OnDisabled()
    {
        base.OnDisabled();
        // disabled while held, let go so it goes back to the restore parent not dangling under the holder slot
        // grab the holder first, Release nulls it -xlinka
        var holder = GrabberRef.Target;
        if (holder != null && ReleaseOnDisable.Value)
        {
            Release(holder);
        }
    }

    public bool CanGrab(Grabber grabber)
    {
        // a switched-off grabbable is how a world locks a prop in place
        if (IsDestroyed || !Enabled.Value || !AllowGrab.Value) return false;

        // worn avatar/equipment under a live user root, not grabbable
        if (BlockWhenWorn.Value && Slot?.ActiveUserRoot != null) return false;

        if (!PassesUserGates(grabber.OwningUser ?? World?.LocalUser)) return false;

        if (OnAnotherPerson(grabber.OwningUser ?? World?.LocalUser)) return false;

        // the hosts own grab skips the gate and nothing else checks it so in Social/Event worlds it gets checked here
        // like a guest claim on arrival
        // world things only not a users -xlinka
        if (World is { IsAuthority: true } world && world.DataModelPermissions?.SocialLock == true && IsLocalGrabber(grabber)
            && !GrabberRef.IsWriteAllowed())
            return false;

        var slot = Slot;
        if (slot != null && DriveHolds(slot))
            return false;

        // a grab hangs it on the hand, out of the protected thing its part of, so only its owner takes it off
        if (slot != null && Security.ItemSeals.KeepsPart(slot, Security.ItemSeals.AccountOf(grabber.OwningUser ?? World?.LocalUser)))
            return false;

        var current = GrabberRef.Target;
        if (current != null)
        {
            // own is the grabber's user, valid when this machine checks a remote hand - xlinka
            if (!AllowSnatch.Value) return false;
            if (ReferenceEquals(current, grabber)) return false;
            var holdingUser = current.OwningUser;
            if (holdingUser != null && ReferenceEquals(holdingUser, grabber.OwningUser ?? World?.LocalUser)) return false;
        }
        return true;
    }

    public IGrabbable Grab(Grabber grabber, Slot holdSlot, bool suppressEvents = false)
    {
        if (!CanGrab(grabber)) return this;

        var prior = GrabberRef.Target;
        if (prior != null && !ReferenceEquals(prior, grabber))
            prior.NotifyStolen(this);

        _grabbingHere = true;
        try
        {
            using (World?.DataModelPermissions?.EnterSystemBypass())
            {
                LastParentRef.Target = Slot?.Parent!;
                GrabberRef.Target = grabber;
                if (!PlacedBy.Value.IsNull)
                    PlacedBy.Target = null!;
            }
        }
        finally
        {
            _grabbingHere = false;
        }
        _lastKnownHolder = grabber;
        _placings = 0;
        _releasedBy = null;

        // capture before reparenting under the hand changes what the local pose means
        // a steal starts under another moving hand, no stable parent to restore
        _moveUndo = prior == null ? GrabMoveUndo.Begin(this, grabber) : null;

        // a moving bodys object can trail its physics by a few steps, refresh so its taken where it is
        FindMomentumBody()?.RefreshPose();

        // preserveGlobalTransform keeps world position when grabbed so the object doesnt snap to the hand origin -xlinka
        Slot?.SetParent(holdSlot, preserveGlobalTransform: true);

        if (!suppressEvents)
            OnLocalGrabbed?.Invoke(this);
        return this;
    }

    public void Release(Grabber grabber, bool suppressEvents = false)
    {
        // only the recorded holder releases. a client that got stolen from must not yank it out of the new holder's
        // hand with a stale release -xlinka
        if (!ReferenceEquals(GrabberRef.Target, grabber)) return;

        var moveUndo = _moveUndo;
        _moveUndo = null;

        // release not from a hand, disable steal cleanup teardown, has no throw. wipe the staged values or every peer
        // replays the last bloody one -xlinka
        if (!_momentumStaged) WriteReleaseMomentum(float3.Zero, float3.Zero);
        _momentumStaged = false;

        var restoreParent = ReturnToParent.Value ? LastParentRef.Target : null;

        using (World?.DataModelPermissions?.EnterSystemBypass())
        {
            GrabberRef.Target = null!;
            LastParentRef.Target = null!;
        }
        _lastKnownHolder = null;
        _releasedBy = grabber;
        _releasedUpdate = World?.Time.UpdateIndex ?? 0;
        _placings = 0;

        // back to where it came from, unless that's gone, inside the object itself or refuses it, then the world root -xlinka
        if (restoreParent == null || restoreParent.IsDestroyed || (Slot != null && restoreParent.IsDescendantOf(Slot))
            || ReleaseReturnGuard.Blocks(restoreParent)
            || World?.DataModelPermissions?.AllowsPlacingUnder(Slot, restoreParent) == false)
        {
            restoreParent = World?.RootSlot;
        }
        Slot?.SetParent(restoreParent!, preserveGlobalTransform: true);

        if (!suppressEvents) OnLocalReleased?.Invoke(this);
        moveUndo?.Released();
    }

    // holder's user left the session. the authority releases for that hand before the body is torn down
    // or a world prop a guest left holding dies with the body. no throw, back to where it came from, else the world root -xlinka
    internal void ReleaseForLeaver(Slot leaving)
    {
        if (World is not { IsAuthority: true } world || Slot is not { IsDestroyed: false } slot)
            return;

        WriteReleaseMomentum(float3.Zero, float3.Zero);
        _momentumStaged = false;
        var restoreParent = ReturnToParent.Value ? LastParentRef.Target : null;
        if (restoreParent == null || restoreParent.IsDestroyed || restoreParent.IsDescendantOf(slot)
            || ReferenceEquals(restoreParent, leaving) || restoreParent.IsDescendantOf(leaving) || ReleaseReturnGuard.Blocks(restoreParent))
        {
            restoreParent = world.RootSlot;
        }

        using (world.DataModelPermissions?.EnterSystemBypass())
        {
            GrabberRef.Target = null!;
            LastParentRef.Target = null!;
            slot.SetParent(restoreParent, preserveGlobalTransform: true);
        }
        _lastKnownHolder = null;
        _releasedBy = null;
        _placings = 0;
    }

    private void OnHolderChanged(SyncRef<Grabber> reference)
    {
        // peer changes land while ref reads as loading, skip init phase only or remote grabs and steals get fucking
        // lost
        // hands live under unsaved user roots, a world load brings back no holder -xlinka
        if (reference.IsInInitPhase) return;

        var newHolder = reference.Target;
        var oldHolder = _lastKnownHolder;
        _lastKnownHolder = newHolder;

        if (ReferenceEquals(oldHolder, newHolder)) return;

        GrabRevision++;
        _moveUndo = null;

        // deferred one update on purpose, the release lands as a delta batch and the velocity fields can decode after
        // the holder ref that triggers this, ordering shit
        // one update later the whole batch is on every peer incl the releaser -xlinka
        if (oldHolder != null && newHolder == null)
        {
            RunInUpdates(1, ApplyReleaseMomentum);
            if (DiscardOnRelease.Value && World?.IsAuthority == true)
                RunInUpdates(1, DestroyReleased);
        }

        // holder flipped to another user under a local hold = host handed it off as a steal, so let go here
        // skip null, a normal release goes through Release() and would fire the released event twice -xlinka
        if (oldHolder != null && newHolder != null && IsLocalGrabber(oldHolder))
        {
            oldHolder.NotifyStolen(this);
            OnLocalReleased?.Invoke(this);
        }

        // the authority put it in one of our hands, a dispense for that hand, so adopt it like a local grip
        if (newHolder != null && !_grabbingHere && IsLocalGrabber(newHolder) && newHolder.Adopt(this))
            OnLocalGrabbed?.Invoke(this);
    }

    // destroy on release works on world content in Social/Event worlds too, its part of the grab not an edit
    // so it runs in the authored-content scope which only reaches the worlds own things -xlinka
    private void DestroyReleased()
    {
        if (IsDestroyed || IsGrabbed || !DiscardOnRelease.Value || Slot is not { IsDestroyed: false } slot || slot.IsProtected)
            return;
        using (World?.DataModelPermissions?.EnterAuthoredContentScope(this))
            slot.Destroy();
    }

    private bool PassesUserGates(User? user)
    {
        if (BuildersOnly.Value && !BuilderAccess.Allows(user))
            return false;
        if (!UserFilter.Value.Allows(Slot, user))
            return false;
        // the roles Grab switch, picking up what isnt theirs. hinges and sliders are the worlds controls and stay out of it
        if (World?.DataModelPermissions?.AllowsGrabOf(user, Slot) == false)
            return false;
        if (AllowedUsers.Count == 0)
            return true;
        foreach (var listed in AllowedUsers)
        {
            if (listed != null && ReferenceEquals(listed, user))
                return true;
        }
        return false;
    }

    // PLACING
    // claim during the release on this machine, the claim rides the releases batch
    // nothing to claim from a remote or earlier release -xlinka
    public bool BeginPlacing()
    {
        var by = _releasedBy;
        if (by == null || by.IsDestroyed || IsGrabbed || World == null || World.Time.UpdateIndex != _releasedUpdate)
            return false;
        _placings++;
        if (!ReferenceEquals(PlacedBy.Target, by))
        {
            using (World.DataModelPermissions?.EnterSystemBypass())
                PlacedBy.Target = by;
        }
        return true;
    }

    public void EndPlacing()
    {
        if (_placings <= 0)
            return;
        if (--_placings > 0 || IsDestroyed || PlacedBy.Value.IsNull)
            return;
        using (World?.DataModelPermissions?.EnterSystemBypass())
            PlacedBy.Target = null!;
    }

    private bool IsLocalGrabber(Grabber grabber)
    {
        var owner = grabber.OwningUser;
        return owner != null && ReferenceEquals(owner, World?.LocalUser);
    }

    // THROW HAND-OFF
    // feed runs one update later on every peer, only the peer simulating the body acts, other writes are no-ops -xlinka

    internal void StageReleaseMomentum(float3 linear, float3 angular)
    {
        if (!KeepMomentum.Value)
        {
            linear = float3.Zero;
            angular = float3.Zero;
        }
        else
        {
            float multiplier = ThrowMultiplier.Value;
            linear *= multiplier;
            angular *= multiplier;
        }

        WriteReleaseMomentum(linear, angular);
        _momentumStaged = true;
    }

    private void WriteReleaseMomentum(float3 linear, float3 angular)
    {
        if (ReleaseLinearVelocity.Value == linear && ReleaseAngularVelocity.Value == angular) return;

        using (World?.DataModelPermissions?.EnterSystemBypass())
        {
            ReleaseLinearVelocity.Value = linear;
            ReleaseAngularVelocity.Value = angular;
        }
    }

    private void ApplyReleaseMomentum()
    {
        if (IsDestroyed || IsGrabbed || !KeepMomentum.Value) return;

        var linear = ReleaseLinearVelocity.Value;
        var angular = ReleaseAngularVelocity.Value;
        if (linear == float3.Zero && angular == float3.Zero) return;

        var body = FindMomentumBody();
        if (body == null || body.IsDestroyed || !body.Enabled.Value || body.IsKinematic.Value) return;

        // clamped HERE by the simulating peer, not the sender, so a silly number gets cut on arrival
        // the body's own MaxSpeed still caps anything past a generous MaxThrowSpeed -xlinka
        float max = MaxThrowSpeed.Value;
        if (max > 0f && linear.LengthSquared > max * max) linear = linear.Normalized * max;

        body.SetVelocities(linear, angular);
    }

    // body is normally on the grabbables slot, a compound prop can have the Grabbable on the root and the body on the
    // collider part
    // never looks upward, by now the object is back under its restore parent and up is the rest of the world -xlinka
    private RigidBody? FindMomentumBody()
    {
        var slot = Slot;
        if (slot == null || slot.IsRemoved) return null;
        return OwnParts.Component<RigidBody>(slot);
    }
}
