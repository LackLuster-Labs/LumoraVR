// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using Helio.UI;
using Lumora.Core.Components.Avatar;
using Lumora.Core.Components.Interaction;
using Lumora.Core.Math;
using Lumora.Core.Security;
using Lumora.Warden;
using Lumora.Script;

namespace Lumora.Core.Components;

[ComponentCategory("Interaction")]
public sealed class Grabbable : Component, IGrabbable, ISlotGrabSurface, IGrabHolderSurface, ILiveInspectorBody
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

    // EngineSettings.PhysicsGrab turns it on for everything one user grabs, this turns it
    // on for everyone who grabs this item
    // see PhysicsGrab
    public readonly Sync<GrabMotion> WhenGrabbed = new();

    // the most a hand pulls and pushes with, gravity included
    [Quantity(typeof(ForceKind))]
    public readonly Sync<float> GrabForce = new();

    // a hand this far from an item that doesnt follow lets go of it, 0 = never
    [Quantity(typeof(DistanceKind))]
    public readonly Sync<float> LetGoDistance = new();

    // true while its held in UsePhysics mode, the item stays in the world and isnt parented to the hand
    [NonPersistent]
    [DontCopy]
    [HideInInspector]
    public readonly Sync<bool> HeldWithPhysics = new();

    // hand releasing on this machine, valid for that update only
    // a placer claims the placing during the release, same batch as the holder clear -xlinka
    private Grabber? _releasedBy;
    private ulong _releasedUpdate;
    private int _placings;

    // set while our own grab writes the holder so its change event isn't mistaken for an authority write
    private bool _grabbingHere;
    private bool _releasing;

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

    bool IPermissionGrabSurface.AllowsGrabBy(IPermissionActor actor)
        => actor is User user && CanTake(user);

    private bool CanTake(User? user)
    {
        if (IsDestroyed || !Enabled.Value || !AllowGrab.Value || Slot is not { IsDestroyed: false } slot)
            return false;
        if (BlockWhenWorn.Value && slot.ActiveUserRoot != null)
            return false;
        if (!PassesUserGates(user) || DriveHolds(slot))
            return false;
        // held in place it never leaves the person, so the yes and KeepsPart have nothing to guard
        if (HoldsInPlaceFor(user))
            return CanCarryAvatar(slot, user);
        if (OnAnotherPerson(user))
            return false;
        return !ItemSeals.KeepsPart(slot, ItemSeals.AccountOf(user)) && CanCarryAvatar(slot, user);
    }

    internal static bool CanCarryAvatar(Slot slot, User? user)
    {
        // Imported avatars can already have a Grabbable with BlockWhenWorn off.
        if (slot.GetComponent<AvatarForm>() is { } form && (form.IsEquipped || form.Owner.Target != null))
            return false;

        // A grip moves the whole avatar under the hand before the equip menu ever opens.
        // Check the wrapper too, but leave ordinary protected props movable.
        bool denied = ItemSeals.Judge(slot, user, SealRule.Equip, out _) == SealVerdict.Refused;
        if (!denied && slot.World?.DataModelPermissions?.AllowsFeature(user, DataModelPermissionFeature.SwapAvatar) != false)
            return true;
        var avatar = OwnParts.Component<AvatarForm>(slot);
        return avatar == null || (!denied && avatar.Slot.ReferenceID.IsAuthorityID);
    }

    // a fresh grab on something on another persons body takes it off them, worn or tucked inside what they hold, and
    // once its in a hand its loose enough to bin. only a thing already held goes by the steal rules, the rest needs
    // that persons yes -xlinka
    private bool OnAnotherPerson(User? claimant)
    {
        if (GrabberRef.Target != null || claimant == null)
            return false;
        var person = Slot?.ActiveUserRoot?.ActiveUser;
        return person is { IsDestroyed: false } && !ReferenceEquals(person, claimant) && !Networking.Session.SessionEditConsent.Allows(person, claimant)
            && !AskedOf(person, claimant);
    }

    // a copy the wearer's own dispenser made, taken by a hand of the claimant's that asked that dispenser for one. a
    // dispenser on the wearer's body is the wearer's yes to that grab. read off synced state so the host judges it the
    // same -xlinka
    private bool AskedOf(User person, User claimant)
    {
        if (!PermissionEngine.OwnContent || Slot is not { } slot || slot.GetComponent<GrabSpawnMark>() is not { } mark
            || mark.Source.Target is not { IsDestroyed: false } spawner || !person.HoldsByte(slot.ReferenceID.GetUserByte())
            || !person.HoldsByte(mark.ReferenceID.GetUserByte()) || !ReferenceEquals(WornPress.WearerOf(spawner), person)
            || claimant.Root?.Slot is not { IsDestroyed: false } root)
            return false;
        foreach (var hand in root.GetComponentsInChildren<Grabber>())
        {
            if (ReferenceEquals(hand.DispenseFrom.Target, spawner))
                return true;
        }
        return false;
    }

    // held in place: someone else's grab on a part a person brought onto themselves never takes it off them. every machine
    // moves it after the hand itself and puts it back on let go, only the holder goes on the wire. taking pose writes off
    // the wire would let a modified game park it anywhere for good -xlinka
    private Grabber? _heldInPlace;
    private Slot? _keptUnder;
    private float3 _restPosition;
    private floatQ _restRotation = floatQ.Identity;
    private bool _gripSet;
    private float3 _gripAt;
    private floatQ _gripTurn = floatQ.Identity;

    // the person it's on if they made it, null when it's in a hand, an equipped tool or the body root itself
    private User? WornBy()
    {
        if (Slot is not { IsDestroyed: false } slot || slot.ActiveUserRoot is not { } root || root.Slot is not { } body
            || root.ActiveUser is not { IsDestroyed: false } person || ReferenceEquals(slot, body)
            || !person.HoldsByte(ReferenceID.GetUserByte()) || !person.HoldsByte(slot.ReferenceID.GetUserByte()))
            return null;
        for (var at = slot; at != null && !ReferenceEquals(at, body); at = at.Parent)
        {
            if (Interaction.Grabber.IsHolderSlot(at) || at.GetComponent<HandTool>() != null || at.GetComponent<ToolItem>() is { IsEquipped: true })
                return null;
        }
        return person;
    }

    // someone other than its person, not taking a copy the person's own dispenser made for them, with no yes or kept out
    // by the protection
    private bool HoldsInPlaceFor(User? claimant)
    {
        if (!PermissionEngine.OwnContent || claimant == null || WornBy() is not { } person || ReferenceEquals(person, claimant)
            || AskedOf(person, claimant))
            return false;
        return !Networking.Session.SessionEditConsent.Allows(person, claimant) || ItemSeals.KeepsPart(Slot, ItemSeals.AccountOf(claimant));
    }

    // read off synced state so every machine agrees
    internal bool HeldInPlace => PermissionEngine.OwnContent && GrabberRef.Target is { } hand && !HeldWithPhysics.Value
        && WornBy() is { } person && !ReferenceEquals(person, hand.OwningUser);

    bool IPermissionGrabSurface.AllowsCarryBy(IPermissionActor actor) => actor is not User user || !HoldsInPlaceFor(user);

    private IGrabbable HoldInPlace(Grabber grabber, Slot slot, bool suppressEvents)
    {
        var prior = GrabberRef.Target;
        _grabbingHere = true;
        try
        {
            using (World?.DataModelPermissions?.EnterSystemBypass())
            {
                GrabberRef.Target = grabber;
                if (!ReferenceEquals(GrabberRef.Target, grabber))
                    return this;
                // if its person takes it off this hand, letting go puts it back here
                if (prior == null)
                    LastParentRef.Target = slot.Parent!;
                if (!PlacedBy.Value.IsNull)
                    PlacedBy.Target = null!;
            }
        }
        finally
        {
            _grabbingHere = false;
        }
        HolderChanged(grabber, localGrab: true);
        _placings = 0;
        _releasedBy = null;
        _moveUndo = null;
        if (!suppressEvents)
            OnLocalGrabbed?.Invoke(this);
        return this;
    }

    private void FollowHolder(Grabber? holder)
    {
        if (holder != null && HeldInPlace && Slot is { } slot)
        {
            if (_heldInPlace == null)
            {
                _keptUnder = slot.Parent;
                _restPosition = slot.LocalPosition.Value;
                _restRotation = slot.LocalRotation.Value;
            }
            else
                _heldInPlace.LetGoInPlace(this);
            _heldInPlace = holder;
            _gripSet = false;
            holder.HoldInPlace(this);
            return;
        }
        LeaveInPlace(putBack: true);
    }

    // one frame of the hold, after the hand moved. false once it's over
    internal bool FollowHand(Grabber hand)
    {
        if (!ReferenceEquals(_heldInPlace, hand))
            return false;
        if (!ReferenceEquals(GrabberRef.Target, hand) || !HeldInPlace || Slot is not { IsDestroyed: false } slot
            || slot.Parent is not { } parent || !ReferenceEquals(parent, _keptUnder))
        {
            LeaveInPlace(putBack: false);
            return false;
        }
        if (hand.HeldAt is not { IsRemoved: false } holder)
            return true;
        if (!_gripSet)
        {
            _gripAt = holder.GlobalPointToLocal(slot.GlobalPosition);
            _gripTurn = holder.GlobalRotationToLocal(slot.GlobalRotation);
            _gripSet = true;
        }
        var at = holder.LocalPointToGlobal(_gripAt);
        var turn = (holder.GlobalRotation * _gripTurn).Normalized;
        // the holder's machine lets go past the part's reach, nobody walks off with it
        if (ReferenceEquals(hand.OwningUser, World?.LocalUser))
        {
            float limit = PhysicsGrab.Limit(this, hand.Slot?.ActiveUserRoot?.GlobalScale ?? 1f, hand.BeamLength);
            if (limit > 0f && float3.Distance(at, parent.LocalPointToGlobal(_restPosition)) > limit)
            {
                hand.Release(this);
                return false;
            }
        }
        var local = parent.GlobalPointToLocal(at);
        var localTurn = parent.GlobalRotationToLocal(turn);
        if (!float.IsFinite(local.x) || !float.IsFinite(local.y) || !float.IsFinite(local.z) || !float.IsFinite(localTurn.w))
            return true;
        using (World?.DataModelPermissions?.EnterSystemBypass())
        {
            slot.LocalPosition.SetValueSilently(local);
            slot.LocalRotation.SetValueSilently(localTurn);
        }
        return true;
    }

    private void LeaveInPlace(bool putBack)
    {
        var hand = _heldInPlace;
        if (hand == null)
            return;
        _heldInPlace = null;
        hand.LetGoInPlace(this);
        if (!putBack || Slot is not { IsDestroyed: false } slot || !ReferenceEquals(slot.Parent, _keptUnder))
            return;
        var position = _restPosition;
        var rotation = _restRotation;
        using (World?.DataModelPermissions?.EnterSystemBypass())
        {
            slot.LocalPosition.SetValueSilently(position);
            slot.LocalRotation.SetValueSilently(rotation);
        }
        // the wearer's machine writes it for real so anyone who joined mid hold, and got the hold's pose, lands here too
        if (ReferenceEquals(WornBy(), World?.LocalUser))
        {
            var under = _keptUnder;
            RunInUpdates(1, () =>
            {
                if (IsDestroyed || IsGrabbed || Slot is not { IsDestroyed: false } back || !ReferenceEquals(back.Parent, under))
                    return;
                back.LocalPosition.ForceSet(position);
                back.LocalRotation.ForceSet(rotation);
            });
        }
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
            || ReferenceEquals(member, PlacedBy)
            || ReferenceEquals(member, HeldWithPhysics))
            return GrabWriteKind.GrabState;
        return GrabWriteKind.None;
    }

    // a carried object moves its whole slot, parent position rotation and scale
    bool ISlotGrabSurface.MovesSlotMember(Slot slot, IPermissionTarget member) => ReferenceEquals(slot, Slot);

    bool IGrabbable.Scalable => Scalable.Value && !HeldInPlace;
    bool IGrabbable.Droppable => Droppable.Value && !HeldInPlace;
    bool IGrabbable.HandGrabOnly => HandGrabOnly.Value;
    int IGrabbable.GrabPriority => IsGrabbed && HeldGrabPriority.Value is int held ? held : GrabPriority.Value;
    bool IGrabbable.CanBeStolen => AllowSnatch.Value;

    public int InteractionTargetPriority => InteractionPriority.Value;

    public InteractionDescription GetInteractionDescription(InteractionBeam laser)
    {
        // grab cursor only when a grab would work, allowed AND free or stealable. a locked held object reads disabled -xlinka
        bool grabbable = (!IsGrabbed || AllowSnatch.Value || HeldWithPhysics.Value) && CanTake(World?.LocalUser);
        // in the users other hand and resizable, a grip from this beam stretches it
        bool stretch = IsGrabbed && Scalable.Value && laser.Slot?.GetComponentInParents<Tool>()?.Grabber is { } hand && hand.IsScaleCandidate(this);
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
        // Edit consent can allow ordinary writes. It doesn't grant an avatar grip.
        GrabberRef.CheckRemoteSets((user, _, hand) =>
        {
            if (World?.IsAuthority != true || user == null || (hand != null && ReferenceEquals(hand, GrabberRef.Target)))
                return true;
            if (hand?.OwningUser is { } owner && !ReferenceEquals(user, owner))
                return false;
            return CanTake(user);
        });
        // runs on every instance incl network-decoded ones unlike OnInit. watches the holder ref so a steal the host
        // grants drops it locally -xlinka
        GrabberRef.OnTargetChange += OnHolderChanged;
        HeldWithPhysics.OnChanged += OnPhysicsHoldChanged;
    }

    // a copy the authority made for one of our hands turns up already held and setting the holder during the build
    // raised no event
    public override void OnStart()
    {
        base.OnStart();
        var holder = GrabberRef.Target;
        _lastKnownHolder ??= holder;
        if (holder != null && IsLocalGrabber(holder) && holder.Adopt(this))
        {
            OnLocalGrabbed?.Invoke(this);
            RunInUpdates(1, () => HoldByPhysics(holder));
        }
        else if (holder != null)
            FollowHolder(holder);
        TellBody();
        if (Slot is { } slot)
        {
            slot.ParentChanged += CheckHandParent;
            PlacedBy.OnTargetChange += OnPlacerChanged;
            CheckHandParent(slot);
        }
    }

    public override void OnDestroy()
    {
        if (Slot != null)
            Slot.ParentChanged -= CheckHandParent;
        PlacedBy.OnTargetChange -= OnPlacerChanged;
        GrabberRef.OnTargetChange -= OnHolderChanged;
        HeldWithPhysics.OnChanged -= OnPhysicsHoldChanged;
        LeaveInPlace(putBack: false);
        _pulls.Clear();
        TellBody();
        base.OnDestroy();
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
        WhenGrabbed.Value = GrabMotion.MoveFreely;
        GrabForce.Value = PhysicsGrab.PersonStrength;
        LetGoDistance.Value = PhysicsGrab.PersonReach;
    }

    // copy starts unheld. made while the original is held it claims that holder, a hand that doesnt list it, and
    // turns ungrabbable -xlinka
    public override void OnDuplicate()
    {
        base.OnDuplicate();
        if (GrabberRef.Value.IsNull && LastParentRef.Value.IsNull && PlacedBy.Value.IsNull && !HeldWithPhysics.Value)
            return;
        using (World?.DataModelPermissions?.EnterSystemBypass())
        {
            GrabberRef.Target = null!;
            LastParentRef.Target = null!;
            PlacedBy.Target = null!;
            HeldWithPhysics.Value = false;
        }
    }

    public override void OnDisabled()
    {
        base.OnDisabled();
        if (ReleaseOnDisable.Value && GrabberRef.Target is { } holder)
            Release(holder);
    }

    public bool CanGrab(Grabber grabber)
    {
        var user = grabber.OwningUser ?? World?.LocalUser;
        if (!CanTake(user)) return false;
        if (Joins(grabber)) return true;

        // the hosts own grab skips the gate and nothing else checks it so in Social/Event worlds it gets checked here
        // like a guest claim on arrival
        // world things only not a users -xlinka
        if (World is { IsAuthority: true } world && world.DataModelPermissions?.SocialLock == true && IsLocalGrabber(grabber)
            && !GrabberRef.IsWriteAllowed())
            return false;

        var current = GrabberRef.Target;
        if (current != null)
        {
            // own is the grabber's user, valid when this machine checks a remote hand - xlinka
            if (!AllowSnatch.Value) return false;
            if (ReferenceEquals(current, grabber)) return false;
            var holdingUser = current.OwningUser;
            if (holdingUser != null && ReferenceEquals(holdingUser, user)) return false;
        }
        return true;
    }

    public IGrabbable Grab(Grabber grabber, Slot holdSlot, bool suppressEvents = false)
    {
        if (_releasing || _grabbingHere || !CanGrab(grabber) || Slot is not { } slot || holdSlot == null
            || holdSlot.IsRemoved || holdSlot.IsDestroyed || !ReferenceEquals(slot.World, holdSlot.World))
            return this;

        if (Joins(grabber))
        {
            GripPull.Make(holdSlot, this, holdSlot.GlobalPosition);
            return this;
        }

        if (HoldsInPlaceFor(grabber.OwningUser ?? World?.LocalUser))
            return HoldInPlace(grabber, slot, suppressEvents);

        var prior = GrabberRef.Target;
        var parent = slot.Parent;
        var moveUndo = prior == null ? GrabMoveUndo.Begin(this, grabber) : null;
        // a hand that was already pulling on it stays in physics mode
        bool physics = WantsPhysics(grabber) || (PullOf(grabber) != null && PhysicsGrab.Missing(this) == null);
        var into = physics ? World!.RootSlot : holdSlot;

        // The pose writes need a holder. Only commit the handoff if the parent write succeeds.
        _grabbingHere = true;
        try
        {
            using (World?.DataModelPermissions?.EnterSystemBypass())
                GrabberRef.Target = grabber;

            if (!ReferenceEquals(GrabberRef.Target, grabber)) return this;
            FindMomentumBody()?.RefreshPose();
            slot.SetParent(into, preserveGlobalTransform: true);
            if (!ReferenceEquals(slot.Parent, into) || !ReferenceEquals(GrabberRef.Target, grabber))
                return this;

            using (World?.DataModelPermissions?.EnterSystemBypass())
            {
                if (prior == null)
                    LastParentRef.Target = parent;
                if (!PlacedBy.Value.IsNull)
                    PlacedBy.Target = null!;
                HeldWithPhysics.Value = physics;
            }
            if (!physics)
                EndPull(grabber);
            else if (PullOf(grabber) == null)
                GripPull.Make(holdSlot, this, holdSlot.GlobalPosition);
        }
        finally
        {
            _grabbingHere = false;
            if (!ReferenceEquals(slot.Parent, into) && ReferenceEquals(GrabberRef.Target, grabber))
            {
                using (World?.DataModelPermissions?.EnterSystemBypass())
                    GrabberRef.Target = prior!;
            }
        }
        HolderChanged(grabber, localGrab: true);
        _placings = 0;
        _releasedBy = null;
        _moveUndo = moveUndo;

        if (!suppressEvents)
            OnLocalGrabbed?.Invoke(this);
        return this;
    }

    public void Release(Grabber grabber, bool suppressEvents = false)
    {
        // only the recorded holder releases. a client that got stolen from must not yank it out of the new holder's
        // hand with a stale release -xlinka
        if (_releasing) return;
        if (!ReferenceEquals(GrabberRef.Target, grabber))
        {
            // a helping hand, not the holder
            EndPull(grabber);
            return;
        }
        if (PassToOtherHand(grabber)) return;

        var moveUndo = _moveUndo;
        _moveUndo = null;

        // release not from a hand, disable steal cleanup teardown, has no throw. wipe the staged values or every peer
        // replays the last bloody one -xlinka
        if (!_momentumStaged) WriteReleaseMomentum(float3.Zero, float3.Zero);
        _momentumStaged = false;

        // never left its person, the holder change puts it back on every machine
        if (HeldInPlace)
        {
            using (World?.DataModelPermissions?.EnterSystemBypass())
            {
                GrabberRef.Target = null!;
                LastParentRef.Target = null!;
            }
            EndPull(grabber);
            _lastKnownHolder = null;
            _releasedBy = null;
            _placings = 0;
            if (!suppressEvents) OnLocalReleased?.Invoke(this);
            return;
        }

        var restoreParent = ReturnToParent.Value ? LastParentRef.Target : null;
        if (Slot is { IsDestroyed: false } slot && World is { } world)
        {
            if (restoreParent == null || restoreParent.IsDestroyed || ReferenceEquals(restoreParent, slot)
                || restoreParent.IsDescendantOf(slot) || ReleaseReturnGuard.Blocks(restoreParent)
                || world.DataModelPermissions?.AllowsPlacingUnder(slot, restoreParent) == false)
                restoreParent = world.RootSlot;

            // Keep the holder's permission until the parent and pose writes finish.
            // Moving into an inactive parent can call OnDisabled during SetParent.
            _releasing = true;
            try
            {
                slot.SetParent(restoreParent, preserveGlobalTransform: true);
                if (!ReferenceEquals(restoreParent, world.RootSlot) && Interaction.Grabber.IsHolderSlot(slot.Parent))
                    slot.SetParent(world.RootSlot, preserveGlobalTransform: true);
            }
            finally
            {
                _releasing = false;
            }
        }

        using (World?.DataModelPermissions?.EnterSystemBypass())
        {
            GrabberRef.Target = null!;
            LastParentRef.Target = null!;
            HeldWithPhysics.Value = false;
        }
        EndPull(grabber);
        _lastKnownHolder = null;
        _releasedBy = grabber;
        _releasedUpdate = World?.Time.UpdateIndex ?? 0;
        _placings = 0;

        if (!suppressEvents) OnLocalReleased?.Invoke(this);
        moveUndo?.Released();
    }

    private void OnPlacerChanged(SyncRef<Grabber> placer)
    {
        if (placer.Value.IsNull && Slot is { } slot)
            CheckHandParent(slot);
    }

    // A late parent write can put a released prop back in a hand without changing the holder ref.
    private void CheckHandParent(Slot slot)
    {
        if (World?.IsAuthority == true && GrabberRef.Value.IsNull && PlacedBy.Value.IsNull
            && Interaction.Grabber.IsHolderSlot(slot.Parent))
            RunInUpdates(1, () => RecoverOrphanedGrab());
    }

    internal bool RecoverOrphanedGrab()
    {
        if (IsDestroyed || World?.IsAuthority != true || Slot is not { IsDestroyed: false } slot
            || !Interaction.Grabber.IsHolderSlot(slot.Parent) || slot.GrabSurface?.CurrentHolder != null)
            return false;

        // A hand can still be resolving, or a socket can be moving the item into place.
        foreach (var grip in slot.GetComponents<Grabbable>())
            if (!grip.IsDestroyed && (!grip.GrabberRef.Value.IsNull || !grip.PlacedBy.Value.IsNull || grip.IsBeingPlaced))
                return false;
        return DetachFromHand(slot);
    }

    internal bool TryDetachHeldAvatar()
        => Slot is { IsDestroyed: false } slot && OwnParts.Component<AvatarForm>(slot) != null && DetachFromHand(slot);

    private bool DetachFromHand(Slot slot)
    {
        if (World is not { IsAuthority: true } world || slot.ActiveUserRoot == null
            || !Interaction.Grabber.IsHolderSlot(slot.Parent) || OwnParts.IsBody(slot)
            || slot.GetComponent<ToolItem>()?.IsEquipped == true
            || OwnParts.Component<AvatarForm>(slot, static form => form.IsEquipped || form.Owner.Target != null) != null)
            return false;

        // A rejected grab's return parent is untrusted. Only move the item to the world root.
        var holder = GrabberRef.Target;
        using (world.DataModelPermissions?.EnterSystemBypass())
        {
            slot.SetParent(world.RootSlot, preserveGlobalTransform: true);
            if (!ReferenceEquals(slot.Parent, world.RootSlot))
                return false;
            _lastKnownHolder = null;
            GrabberRef.Target = null!;
            LastParentRef.Target = null!;
            PlacedBy.Target = null!;
        }
        holder?.NotifyStolen(this);
        _moveUndo = null;
        _momentumStaged = false;
        _releasedBy = null;
        _placings = 0;
        return true;
    }

    // holder's user left the session. the authority releases for that hand before the body is torn down
    // or a world prop a guest left holding dies with the body. no throw, back to where it came from, else the world root -xlinka
    internal void ReleaseForLeaver(Slot leaving)
    {
        if (World is not { IsAuthority: true } world || Slot is not { IsDestroyed: false } slot)
            return;

        WriteReleaseMomentum(float3.Zero, float3.Zero);
        _momentumStaged = false;
        // held in place it never left its person, and the parent it names came off the leaver's wire so don't trust it
        if (HeldInPlace)
        {
            using (world.DataModelPermissions?.EnterSystemBypass())
            {
                GrabberRef.Target = null!;
                LastParentRef.Target = null!;
            }
            _lastKnownHolder = null;
            _releasedBy = null;
            _placings = 0;
            return;
        }
        var restoreParent = ReturnToParent.Value ? LastParentRef.Target : null;
        if (restoreParent == null || restoreParent.IsDestroyed || ReferenceEquals(restoreParent, slot) || restoreParent.IsDescendantOf(slot)
            || ReferenceEquals(restoreParent, leaving) || restoreParent.IsDescendantOf(leaving) || ReleaseReturnGuard.Blocks(restoreParent))
        {
            restoreParent = world.RootSlot;
        }

        using (world.DataModelPermissions?.EnterSystemBypass())
        {
            GrabberRef.Target = null!;
            LastParentRef.Target = null!;
            HeldWithPhysics.Value = false;
            slot.SetParent(restoreParent, preserveGlobalTransform: true);
        }
        _lastKnownHolder = null;
        _releasedBy = null;
        _placings = 0;
    }

    private void OnHolderChanged(SyncRef<Grabber> reference)
    {
        // A local grab commits the holder after the parent changes.
        if (reference.IsInInitPhase || _grabbingHere) return;
        HolderChanged(reference.Target, localGrab: false);
    }

    private void HolderChanged(Grabber? newHolder, bool localGrab)
    {
        var oldHolder = _lastKnownHolder;
        _lastKnownHolder = newHolder;

        if (ReferenceEquals(oldHolder, newHolder)) return;

        GrabRevision++;
        _moveUndo = null;
        PullOf(oldHolder)?.End();

        // The parent and throw velocity can both arrive after the holder clears.
        if (oldHolder != null && newHolder == null)
            RunInUpdates(1, FinishRelease);
        TellBody();

        // holder flipped to another user under a local hold = host handed it off as a steal, so let go here
        // skip null, a normal release goes through Release() and would fire the released event twice -xlinka
        if (oldHolder != null && newHolder != null && IsLocalGrabber(oldHolder))
        {
            oldHolder.NotifyStolen(this);
            OnLocalReleased?.Invoke(this);
        }

        // the authority put it in one of our hands, a dispense for that hand, so adopt it like a local grip
        if (newHolder != null && !localGrab && IsLocalGrabber(newHolder) && newHolder.Adopt(this))
        {
            OnLocalGrabbed?.Invoke(this);
            RunInUpdates(1, () => HoldByPhysics(newHolder));
        }
        FollowHolder(newHolder);
    }

    private void FinishRelease()
    {
        if (IsDestroyed || !GrabberRef.Value.IsNull) return;
        bool wasLoose = _wasLoose;
        _wasLoose = false;
        TakeOver();
        if (IsGrabbed || RecoverOrphanedGrab()) return;
        ApplyReleaseMomentum(wasLoose);
        if (DiscardOnRelease.Value && World?.IsAuthority == true && !IsPulled)
            DestroyReleased();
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
        if (!KeepMomentum.Value || HeldInPlace)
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

    private void ApplyReleaseMomentum(bool wasLoose)
    {
        if (IsDestroyed || IsGrabbed) return;
        if (!KeepMomentum.Value)
        {
            // a normally held item has no velocity when its let go, a physics held one does so clear it
            if (wasLoose && !IsPulled)
                FindMomentumBody()?.SetVelocities(float3.Zero, float3.Zero);
            return;
        }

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
        body.PendingAtOrigin = wasLoose;
    }

    // every hand pulling on it, the holder and any helpers. known on every machine, only the one
    // simulating the body uses it - xlinka
    private readonly List<GripPull> _pulls = new();
    private bool _wasLoose;

    public IReadOnlyList<GripPull> Pulls => _pulls;

    // true while any hand pulls on it, also between a holder letting go and a helper taking over
    public bool IsPulled
    {
        get
        {
            for (int i = 0; i < _pulls.Count; i++)
            {
                if (_pulls[i].Counts)
                    return true;
            }
            return false;
        }
    }

    // user whose machine should simulate it, the holder first, else the first helping hand
    internal User? PullingUser
    {
        get
        {
            if (HeldWithPhysics.Value && GrabberRef.Target?.OwningUser is { IsDestroyed: false } holder)
                return holder;
            if (GrabberRef.Target != null)
                return null;
            for (int i = 0; i < _pulls.Count; i++)
            {
                if (_pulls[i].Counts && _pulls[i].Puller is { } helper)
                    return helper;
            }
            return null;
        }
    }

    internal GripPull? PullOf(Grabber? hand)
    {
        if (hand == null)
            return null;
        for (int i = 0; i < _pulls.Count; i++)
        {
            if (!_pulls[i].IsDestroyed && ReferenceEquals(_pulls[i].Hand, hand))
                return _pulls[i];
        }
        return null;
    }

    internal bool IsHeldBy(Grabber hand) => ReferenceEquals(GrabberRef.Target, hand) || PullOf(hand) != null;

    // pose on screen this frame. a physics held item can be stuck behind a wall or on a joint, so a hand drawn on it
    // has to follow this and not the tracked hand
    public void HeldPose(out float3 position, out floatQ rotation)
    {
        if (HeldWithPhysics.Value && PhysicsGrab.BodyOf(this) is { } body)
        {
            body.ShownPose(out position, out rotation);
            return;
        }
        position = Slot.GlobalPosition;
        rotation = Slot.GlobalRotation;
    }

    // slot to move when steering a held item. physics held ones use the GripPull slot
    // in the hand, others the item itself
    internal Slot PlaceIn(Grabber hand) => PullOf(hand)?.Slot is { IsDestroyed: false } place ? place : Slot;

    private bool WantsPhysics(Grabber hand)
        => IsLocalGrabber(hand) && (WhenGrabbed.Value == GrabMotion.UsePhysics || EngineSettings.PhysicsGrab)
            && PhysicsGrab.Missing(this) == null;

    // a second hand helps to pull a physics held item. with AllowSnatch another users hand takes it instead
    private bool Joins(Grabber hand)
        => HeldWithPhysics.Value && GrabberRef.Target is { } holder && !ReferenceEquals(holder, hand)
            && (!AllowSnatch.Value || ReferenceEquals(holder.OwningUser, hand.OwningUser)) && PullOf(hand) == null;

    internal bool LetsJoin(User user) => CanTake(user);

    internal void PullCame(GripPull pull)
    {
        if (!_pulls.Contains(pull))
            _pulls.Add(pull);
        TellBody();
    }

    internal void PullGone(GripPull pull)
    {
        if (_pulls.Remove(pull))
            TellBody();
    }

    private void OnPhysicsHoldChanged(bool _)
    {
        if (HeldWithPhysics.Value)
            _wasLoose = true;
        else if (IsGrabbed)
            RunInUpdates(1, () => _wasLoose &= !IsGrabbed || HeldWithPhysics.Value);
        TellBody();
    }

    internal void TellBody()
    {
        if (Slot is not { IsDestroyed: false } || PhysicsGrab.BodyOf(this) is not { } body)
            return;
        body.Grip(!IsDestroyed && (HeldWithPhysics.Value && IsGrabbed || (GrabberRef.Target == null && _pulls.Count > 0)) ? this : null);
    }

    private void EndPull(Grabber hand) => PullOf(hand)?.End();

    // the holder let go but the same users other hand still pulls, so nothing was dropped
    private bool PassToOtherHand(Grabber from)
    {
        if (!HeldWithPhysics.Value || !IsLocalGrabber(from))
            return false;
        GripPull? next = null;
        foreach (var pull in _pulls)
        {
            if (pull.Hand is { IsDestroyed: false } hand && !ReferenceEquals(hand, from) && IsLocalGrabber(hand))
                next = pull;
        }
        if (next == null)
            return false;
        _grabbingHere = true;
        try
        {
            using (World?.DataModelPermissions?.EnterSystemBypass())
                GrabberRef.Target = next.Hand!;
        }
        finally
        {
            _grabbingHere = false;
        }
        _lastKnownHolder = next.Hand;
        _momentumStaged = false;
        EndPull(from);
        TellBody();
        return true;
    }

    internal void LetGoHere()
    {
        for (int i = _pulls.Count - 1; i >= 0; i--)
        {
            if (i < _pulls.Count && _pulls[i].Hand is { } helper && IsLocalGrabber(helper) && !ReferenceEquals(GrabberRef.Target, helper))
                Release(helper);
        }
        if (GrabberRef.Target is { } hand && IsLocalGrabber(hand))
            Release(hand);
    }

    // the holder let go while a local hand was still helping, so that hand becomes the holder
    private void TakeOver()
    {
        for (int i = _pulls.Count - 1; i >= 0; i--)
        {
            if (_pulls[i].Hand is not { IsDestroyed: false } hand || !IsLocalGrabber(hand))
                continue;
            if (!IsGrabbed && hand.HolderSlot is { } holder)
                Grab(hand, holder);
            if (!ReferenceEquals(GrabberRef.Target, hand) && !IsGrabbed)
                EndPull(hand);
        }
    }

    // back to a normal grab from where it is, for when its body cant be pulled on or the hand took it another way
    internal void HoldPlainly(Grabber hand)
    {
        if (!HeldWithPhysics.Value || !ReferenceEquals(GrabberRef.Target, hand) || hand.HolderSlot is not { } holder || Slot is not { IsDestroyed: false } slot)
            return;
        PhysicsGrab.BodyOf(this)?.RefreshPose();
        slot.SetParent(holder, preserveGlobalTransform: true);
        using (World?.DataModelPermissions?.EnterSystemBypass())
            HeldWithPhysics.Value = false;
        EndPull(hand);
    }

    // the host put the item in this users hand. it cant read their settings or make the GripPull, so this machine does
    internal void HoldByPhysics(Grabber hand)
    {
        if (IsDestroyed || HeldWithPhysics.Value || !ReferenceEquals(GrabberRef.Target, hand) || hand.HolderSlot is not { } holder || Slot is not { IsDestroyed: false } slot
            || !WantsPhysics(hand) || World?.RootSlot is not { } root)
            return;
        slot.SetParent(root, preserveGlobalTransform: true);
        if (!ReferenceEquals(slot.Parent, root))
            return;
        using (World?.DataModelPermissions?.EnterSystemBypass())
            HeldWithPhysics.Value = true;
        if (PullOf(hand) == null)
            GripPull.Make(holder, this, holder.GlobalPosition);
    }

    string ILiveInspectorBody.InspectorState()
        => PhysicsGrabInspector.State(this);

    void ICustomInspectorUI.BuildInspectorBody(UIBuilder ui) => PhysicsGrabInspector.Build(ui, this);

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
