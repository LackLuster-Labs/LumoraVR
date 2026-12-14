// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using Helio.UI;
using Lumora.Core;
using Lumora.Core.Input;
using Lumora.Core.Localization;
using Lumora.Core.Math;

namespace Lumora.Core.Components.Avatar;

// only the host writes occupancy and only the wearer reparents their rig
// keep occupancy and restore poses out of saves because their slots belong to the current session - xlinka
[ComponentCategory("Users/Avatar")]
public class Seat : Component, ICustomInspectorUI, ISeatAnchor, IPoseFilter
{
    // OCCUPANCY

    // host writes only, OccupyingUser is the live value, derived from parenting
    [NonPersistent, DontCopy]
    public readonly SyncRef<User> Occupant;

    // bumped on every authority ruling, a peer that sat before the last bump and isn't named by Occupant has lost the seat
    [NonPersistent, DontCopy]
    private readonly Sync<int> _verdict;

    // POSE

    // defaults to this slot
    public readonly SyncRef<Slot> SeatSpace;

    public readonly Sync<UserRoot.UserNode> PositionNode;

    // defaults to this slot
    public readonly SyncRef<Slot> PositionReference;

    public readonly Sync<UserRoot.UserNode> RotationNode;

    // defaults to this slot
    public readonly SyncRef<Slot> RotationReference;

    // user faces a reference's forward (-Z), a seat authored to face +Z carries a half turn here
    public readonly Sync<floatQ> RotationOffset;

    public readonly Sync<float> MinScale;

    public readonly Sync<float> MaxScale;

    // levels the rig's up to the seat space on entry, so a tilted seat doesn't tip the user
    public readonly Sync<bool> PreserveUpOnEnter;

    // levels the rig's up to the world on exit
    public readonly Sync<bool> PreserveUpOnExit;

    // RESTORE

    public readonly Sync<SeatRestoreMode> RestoreMode;

    public readonly Sync<UserRoot.UserNode> RestoreNode;

    // used by SeatRestoreMode.Reference
    public readonly SyncRef<Slot> RestoreReference;

    // EXIT

    // on by default, sitting suppresses locomotion so with no SeatReleaseOnMove on the slot theres no other way out
    // off for a ride that cant be left mid-flight -xlinka
    public readonly Sync<bool> ReleaseOnJump;

    // BODY POSES

    public readonly SyncList<SeatBodyPose> BodyPoses;

    // FILTERS

    // ignored when no owner can be resolved
    public readonly Sync<bool> OwnerOnly;

    // empty = no limit (subject to OwnerOnly)
    public readonly SyncRefList<User> AllowedUsers;

    // EVENTS

    public readonly SyncDelegate<SeatUserEvent> SatAction;

    public readonly SyncDelegate<SeatUserEvent> StayAction;

    public readonly SyncDelegate<SeatUserEvent> ReleasedAction;

    // raised on the occupant's peer
    public event SeatUserEvent? Sat;

    // raised on the occupant's peer every update while seated
    public event SeatUserEvent? Stay;

    // raised on the occupant's peer
    public event SeatUserEvent? Released;

    // RESTORE SNAPSHOT
    // plain fields on the sitters machine, a guest cant write synced fields on a host-owned seat
    // pose kept in seat frame and world so a seat destroyed mid-sit still has a place to put the sitter -xlinka
    private Slot? _restoreSpace;
    private float3 _restorePosition;
    private floatQ _restoreRotation = floatQ.Identity;
    private float3 _restoreWorldPosition;
    private floatQ _restoreWorldRotation = floatQ.Identity;
    private float _restoreScale = 1f;

    public Seat()
    {
        Occupant = new SyncRef<User>(this);
        _verdict = new Sync<int>(this, 0);
        SeatSpace = new SyncRef<Slot>(this);
        PositionNode = new Sync<UserRoot.UserNode>(this, UserRoot.UserNode.Root);
        PositionReference = new SyncRef<Slot>(this);
        RotationNode = new Sync<UserRoot.UserNode>(this, UserRoot.UserNode.Root);
        RotationReference = new SyncRef<Slot>(this);
        RotationOffset = new Sync<floatQ>(this, floatQ.Identity);
        MinScale = new Sync<float>(this, 1f);
        MaxScale = new Sync<float>(this, 1f);
        PreserveUpOnEnter = new Sync<bool>(this, false);
        PreserveUpOnExit = new Sync<bool>(this, true);

        RestoreMode = new Sync<SeatRestoreMode>(this, SeatRestoreMode.SeatRelative);
        RestoreNode = new Sync<UserRoot.UserNode>(this, UserRoot.UserNode.Root);
        RestoreReference = new SyncRef<Slot>(this);
        ReleaseOnJump = new Sync<bool>(this, true);
        BodyPoses = new SyncList<SeatBodyPose>();

        OwnerOnly = new Sync<bool>(this, false);
        AllowedUsers = new SyncRefList<User>(this);

        SatAction = new SyncDelegate<SeatUserEvent>(this);
        StayAction = new SyncDelegate<SeatUserEvent>(this);
        ReleasedAction = new SyncDelegate<SeatUserEvent>(this);
    }

    // LOCAL STATE

    private bool _seatedLocally;
    private User _seatedUser = null!;
    private Slot _attachedSpace = null!;
    private int _verdictAtSit;
    private int _arbitrationCountdown;
    private float _jumpGrace;

    // the jump into the seat is usually still held on the landing frame so the first half second of a sit ignores it
    // same window as SeatReleaseOnMove
    private const float JumpGracePeriod = 0.5f;

    private const int ArbitrationInterval = 6;

    public bool IsOccupied => FindSeatedUser() != null;

    // ISeatAnchor stuff all forwards to the seats own calls, the interface just lets tools menus and worlds treat
    // any
    // anchor the same -xlinka
    Component ISeatAnchor.Component => this;

    public User? AnchoredUser => FindSeatedUser() ?? Occupant.Target;

    // local and cosmetic, a highlight follows where the local user points
    public bool Highlight { get; set; }

    bool ISeatAnchor.CanAnchor(User user) => CanSit(user);

    bool ISeatAnchor.Anchor(User user) => TrySit(user);

    // derived from the parenting
    public User? OccupyingUser => FindSeatedUser();

    public bool IsLocalUserSeated => _seatedLocally;

    // LIFECYCLE

    public override void OnAwake()
    {
        base.OnAwake();
        World?.RegisterEventReceiver(this);
        SeatIndex.Add(this);
    }

    public override void OnStart()
    {
        base.OnStart();

        // a seat from a save or duplicate has to come back empty. the fields are non-persistent, this catches a
        // reference
        // that snuck through some other route
        if (World?.IsAuthority == true && Occupant.Target != null && !WorldStillHas(Occupant.Target))
            Rule(null);

        WatchSpace();
    }

    public override void OnUserLeft(User user)
    {
        // a leaving peer cant vacate its own seat so the host clears the ruling. RawTarget because the leavers
        // reference
        // already reads empty
        if (World?.IsAuthority == true && user != null && Occupant.RawTarget == user)
            Rule(null);
    }

    public override void OnChanges()
    {
        base.OnChanges();
        CheckVerdict();

        WatchSpace();
        if (_posedRoot != null)
        {
            LiftPoses();
            LayPoses();
        }
    }

    public override void OnUpdate(float delta)
    {
        base.OnUpdate(delta);

        if (World?.IsAuthority == true && --_arbitrationCountdown <= 0)
        {
            _arbitrationCountdown = ArbitrationInterval;
            Arbitrate();
        }

        MaintainPoses();

        if (!_seatedLocally)
            return;

        // an avatar swap or disconnect can rip the rig out from under the seat, dont fire Stay at a corpse
        if (_seatedUser == null || _seatedUser.IsDestroyed || ResolveRoot(_seatedUser)?.Slot == null)
        {
            RestoreLocalUser();
            return;
        }

        CheckVerdict();
        if (!_seatedLocally)
            return;

        if (CheckJumpRelease(delta))
            return;

        Stay?.Invoke(this, _seatedUser);
        StayAction.Target?.Invoke(this, _seatedUser);
    }

    // raw action not a locomotion module, sitting mutes the locomotion set
    // true when it let go so the caller stops before firing Stay
    private bool CheckJumpRelease(float delta)
    {
        if (!ReleaseOnJump.Value)
            return false;

        if (_jumpGrace > 0f)
        {
            _jumpGrace -= delta;
            return false;
        }

        if (ReleaseKeysBusy(World) || !MovementInputs.ReadJump(Engine.Current?.InputInterface!))
            return false;

        Release();
        return true;
    }

    // the screen's free camera flies on the same keys and a held tool or calibration can own them too, then they
    // move nothing of ours so they don't unseat either (issue 406). same rule as locomotion's InputBlocked -xlinka
    internal static bool ReleaseKeysBusy(World? world)
    {
        var state = world?.LocalUser?.Root?.Slot?.GetComponent<UserInputState>();
        return state is { IsDestroyed: false } && (state.FreeCamActive || state.DesktopInputSuppressed);
    }

    // AUTHORITY

    // poll whos parented in and stamp the winner. ties go to the lists first, arbitrary as fuck but CONSISTENT across peers -xlinka
    private void Arbitrate()
    {
        var seated = FindSeatedUser();

        if (seated == null)
        {
            if (Occupant.Target != null)
                Rule(null);
            return;
        }

        // ruling still matches, leave it so the counter stays quiet
        if (Occupant.Target == seated)
            return;

        Rule(seated);
    }

    private void Rule(User? winner)
    {
        if (winner == null)
            Occupant.Clear();
        else
            Occupant.Target = winner;
        _verdict.Value = unchecked(_verdict.Value + 1);
    }

    // ruling landed after sitting with another name, race lost, stand up
    // empty ruling is host bookkeeping, can predate this sit. acting on it evicts from a free seat till next poll -xlinka
    private void CheckVerdict()
    {
        if (!_seatedLocally)
            return;
        if (_verdict.Value == _verdictAtSit)
            return;

        var ruled = Occupant.Target;
        if (ruled == null || ruled.IsDestroyed || ruled == _seatedUser)
            return;

        RestoreLocalUser();
    }

    public override void OnDestroying()
    {
        // children get destroyed before components so an occupied seat takes the occupants rig down with it. unseat first ffs
        if (_seatedLocally)
            RestoreLocalUser();
        base.OnDestroying();
    }

    public override void OnDestroy()
    {
        if (_seatedLocally)
            RestoreLocalUser();
        DetachSpaceWatch();
        LiftPoses();
        _posedRoot = null;
        UnwatchSpace();
        World?.UnregisterEventReceiver(this);
        SeatIndex.Remove(World, this);
        base.OnDestroy();
    }

    // API

    public bool CanSit(User user)
    {
        if (user == null || user.IsDestroyed || !Enabled.Value || IsDestroyed)
            return false;

        var seated = FindSeatedUser();
        if (seated != null && seated != user)
            return false;
        if (Occupant.Target != null && Occupant.Target != user && !Occupant.Target.IsDestroyed)
            return false;

        var userRoot = ResolveRoot(user);
        if (userRoot?.Slot == null || userRoot.Slot.IsDestroyed)
            return false;

        // a seat on the user's own avatar would parent their rig into itself
        var space = ResolveSpace();
        if (space == null || space.IsDestroyed || space.IsDescendantOf(userRoot.Slot))
            return false;

        if (AllowedUsers.Count > 0 && !AllowedUsers.Contains(user))
            return false;

        if (OwnerOnly.Value)
        {
            var owner = Slot?.ActiveUserRoot?.ActiveUser;
            if (owner != null && owner != user)
                return false;
        }

        // filters can only refuse, never grant -xlinka
        return AnchorFilters.Allow(Slot, user);
    }

    public bool TrySit(User user)
    {
        if (!CanSit(user))
            return false;
        if (user != World?.LocalUser)
            return false;
        if (_seatedLocally)
            return true;

        var userRoot = ResolveRoot(user)!;
        var rootSlot = userRoot.Slot;
        var space = ResolveSpace()!;

        CaptureRestore(userRoot);

        // a later ruling that doesnt name this user unseats, the one in force at sit time mustnt
        _verdictAtSit = _verdict.Value;

        // reparent keeping the global transform then pose. drop that and the rig gets flung to its old local numbers
        // in the
        // new space for a frame
        rootSlot.SetParent(space, preserveGlobalTransform: true);
        _attachedSpace = space;
        space.OnPrepareDestroy += OnAttachedSpaceDestroying;

        ApplySeatedScale(rootSlot);

        var rotationTarget = RotationReference.Target ?? Slot;
        if (rotationTarget != null && !rotationTarget.IsDestroyed)
            userRoot.SetGlobalRotation(RotationNode.Value, (rotationTarget.GlobalRotation * RotationOffset.Value).Normalized);

        if (PreserveUpOnEnter.Value)
            LevelRoot(rootSlot, space.GlobalRotation * float3.Up);

        var positionTarget = PositionReference.Target ?? Slot;
        if (positionTarget != null && !positionTarget.IsDestroyed)
            userRoot.SetGlobalPosition(PositionNode.Value, positionTarget.GlobalPosition);

        SuspendLocomotion(userRoot, true);
        AdoptRootYaw(userRoot);
        PlaceStandIns(userRoot);
        RefreshPosedUser();
        LayPoses();

        _seatedLocally = true;
        _seatedUser = user;
        _jumpGrace = JumpGracePeriod;

        // rule immediately when authority so a single-peer world never waits on the poll
        if (World?.IsAuthority == true)
        {
            Rule(user);
            _verdictAtSit = _verdict.Value;
        }

        Sat?.Invoke(this, user);
        SatAction.Target?.Invoke(this, user);
        return true;
    }

    public bool Release()
    {
        if (_seatedLocally)
        {
            var user = _seatedUser;
            RestoreLocalUser();
            if (World?.IsAuthority == true && Occupant.Target == user)
                Rule(null);
            return true;
        }

        return false;
    }

    // SEATING MECHANICS

    private void CaptureRestore(UserRoot userRoot)
    {
        var rootSlot = userRoot.Slot;
        _restoreSpace = rootSlot.Parent;
        _restoreScale = rootSlot.LocalScale.Value.x;

        var node = RestoreNode.Value;
        var position = userRoot.GetGlobalPosition(node);
        var rotation = userRoot.GetGlobalRotation(node);
        _restoreWorldPosition = position;
        _restoreWorldRotation = rotation;

        // seat-relative stays in the seats frame so a moving seat like a vehicle or lift carries the exit spot along
        _restorePosition = Slot.GlobalPointToLocal(position);
        _restoreRotation = Slot.GlobalRotationToLocal(rotation);
    }

    private void RestoreLocalUser()
    {
        if (!_seatedLocally)
            return;

        var user = _seatedUser;
        var userRoot = user != null ? ResolveRoot(user) : null;

        // clear the flags first ffs, the restore writes can re-enter through OnChanges and a second pass restores
        // from a
        // consumed snapshot
        _seatedLocally = false;
        _seatedUser = null!;
        DetachSpaceWatch();

        var rootSlot = userRoot?.Slot;
        if (rootSlot != null && !rootSlot.IsDestroyed)
        {
            var target = _restoreSpace;
            if (target == null || target.IsDestroyed)
                target = World?.RootSlot;
            if (target != null)
                rootSlot.SetParent(target, preserveGlobalTransform: true);

            ApplyRestorePose(userRoot!, rootSlot);

            if (PreserveUpOnExit.Value)
                LevelRoot(rootSlot, rootSlot.GetComponent<CharacterController>()?.StandUp ?? float3.Up);

            SuspendLocomotion(userRoot!, false);
            AdoptRootYaw(userRoot!);
        }

        RemoveStandIns();
        RefreshPosedUser();
        _restoreSpace = null;

        // host clears the ruling and its scan sees the empty seat next poll. a client isnt allowed that write
        if (World?.IsAuthority == true && Occupant.Target == user)
            Rule(null);

        if (user != null)
        {
            Released?.Invoke(this, user);
            ReleasedAction.Target?.Invoke(this, user);
        }
    }

    private void ApplyRestorePose(UserRoot userRoot, Slot rootSlot)
    {
        var node = RestoreNode.Value;

        switch (RestoreMode.Value)
        {
            case SeatRestoreMode.None:
                break;

            case SeatRestoreMode.SeatRelative:
                SetLocalScale(rootSlot, _restoreScale);
                // a seat being destroyed may have no frame left, use the world pose captured with it
                if (Slot == null || Slot.IsDestroyed)
                {
                    userRoot.SetGlobalRotation(node, _restoreWorldRotation);
                    userRoot.SetGlobalPosition(node, _restoreWorldPosition);
                    break;
                }
                userRoot.SetGlobalRotation(node, Slot.LocalRotationToGlobal(_restoreRotation));
                userRoot.SetGlobalPosition(node, Slot.LocalPointToGlobal(_restorePosition));
                break;

            case SeatRestoreMode.WorldTransform:
                SetLocalScale(rootSlot, _restoreScale);
                userRoot.SetGlobalRotation(node, _restoreWorldRotation);
                userRoot.SetGlobalPosition(node, _restoreWorldPosition);
                break;

            case SeatRestoreMode.Reference:
                var reference = RestoreReference.Target;
                if (reference == null || reference.IsDestroyed)
                    break;
                SetLocalScale(rootSlot, _restoreScale);
                userRoot.SetGlobalRotation(node, (reference.GlobalRotation * RotationOffset.Value).Normalized);
                userRoot.SetGlobalPosition(node, reference.GlobalPosition);
                break;
        }
    }

    private void ApplySeatedScale(Slot rootSlot)
    {
        float min = MathF.Min(MinScale.Value, MaxScale.Value);
        float max = MathF.Max(MinScale.Value, MaxScale.Value);
        if (max <= 0f)
            return;

        float current = rootSlot.LocalScale.Value.x;
        SetLocalScale(rootSlot, System.Math.Clamp(current, MathF.Max(min, 0.0001f), max));
    }

    private static void SetLocalScale(Slot rootSlot, float scale)
    {
        if (scale <= 0f || float.IsNaN(scale))
            return;
        rootSlot.LocalScale.Value = float3.One * scale;
    }

    // movement flag only, the desktop suppression flag also eats mouse look snap turn and blink
    // character stops simulating or gravity drags a rig parented to a moving seat -xlinka
    private void SuspendLocomotion(UserRoot userRoot, bool suspend)
    {
        if (userRoot == null)
            return;

        var character = userRoot.Slot?.GetComponent<CharacterController>();
        character?.SetSimulationEnabled(!suspend);
        if (suspend)
            character?.SetMovementDirection(float3.Zero);

        var inputState = userRoot.Slot?.GetComponent<UserInputState>();
        inputState?.SetMovementSuppressed(this, suspend);
    }

    // desktop look rewrites root yaw from its accumulator every bloody frame, hand it the pose or its gone next update -xlinka
    private static void AdoptRootYaw(UserRoot userRoot)
    {
        userRoot?.Slot?.GetComponent<LocomotionController>()?.SyncYawFromRoot();
    }

    // the rig hangs off the seat space and Slot.Destroy takes children before components so unseat BEFORE that or the
    // users whole fucking body gets destroyed with the furniture -xlinka
    private void OnAttachedSpaceDestroying(Slot slot)
    {
        if (_seatedLocally)
            RestoreLocalUser();
    }

    private void DetachSpaceWatch()
    {
        if (_attachedSpace != null)
        {
            _attachedSpace.OnPrepareDestroy -= OnAttachedSpaceDestroying;
            _attachedSpace = null!;
        }
    }

    // BODY POSES ON EVERY MACHINE
    // filters applied locally from scene graph state, nothing travels. missing socket gets retried each seated frame -xlinka
    private const int ReferenceFacingPriority = int.MinValue + 1;
    private UserRoot? _posedRoot;
    private readonly List<(AvatarSocket Socket, IPoseFilter Filter)> _laidFilters = new();
    private readonly List<int> _posedParts = new();
    private bool _posesPending;
    private Slot? _watchedSpace;
    private readonly List<AvatarSocket> _socketScratch = new();

    // sitters machine only, its own slot under the sitters root holds the stand-ins and the walk animation mute
    // the roots the hosts so anything added straight onto it could never be removed again
    private Slot? _seatedParts;
    private bool _occupancyDirty;

    private void WatchSpace()
    {
        var space = IsDestroyed ? null : ResolveSpace();
        if (ReferenceEquals(space, _watchedSpace))
            return;
        UnwatchSpace();
        _watchedSpace = space;
        if (space != null)
        {
            space.OnChildAdded += OnSpaceChildAdded;
            space.OnChildRemoved += OnSpaceChildRemoved;
        }
        RefreshPosedUser();
    }

    private void UnwatchSpace()
    {
        if (_watchedSpace == null)
            return;
        _watchedSpace.OnChildAdded -= OnSpaceChildAdded;
        _watchedSpace.OnChildRemoved -= OnSpaceChildRemoved;
        _watchedSpace = null;
    }

    // both fire mid-reparent before the bloody parent reads the new value so check on the next update
    private void OnSpaceChildAdded(Slot space, Slot child)
    {
        if (child != null && child.GetComponent<UserRoot>() != null)
            _occupancyDirty = true;
    }

    private void OnSpaceChildRemoved(Slot space, Slot child)
    {
        if (_posedRoot != null && ReferenceEquals(_posedRoot.Slot, child))
            _occupancyDirty = true;
    }

    private void RefreshPosedUser()
    {
        var user = IsDestroyed ? null : FindSeatedUser();
        var root = user != null ? ResolveRoot(user) : null;
        if (ReferenceEquals(root, _posedRoot))
            return;
        LiftPoses();
        _posedRoot = root;
        LayPoses();
    }

    private void MaintainPoses()
    {
        if (_occupancyDirty)
        {
            _occupancyDirty = false;
            RefreshPosedUser();
        }
        var root = _posedRoot;
        if (root == null)
            return;
        if (root.IsDestroyed || root.Slot == null || !ReferenceEquals(root.Slot.Parent, _watchedSpace))
        {
            RefreshPosedUser();
            return;
        }
        for (int i = 0; i < _laidFilters.Count; i++)
        {
            if (_laidFilters[i].Socket.IsDestroyed)
            {
                LiftPoses();
                break;
            }
        }
        if (_posesPending)
            LayPoses();
    }

    private void LayPoses()
    {
        var root = _posedRoot;
        if (root == null || root.IsDestroyed)
        {
            _posesPending = false;
            return;
        }
        bool missing = false;
        _socketScratch.Clear();
        root.GetRegisteredComponents(_socketScratch);
        for (int i = 0; i < BodyPoses.Count; i++)
        {
            if (_posedParts.Contains(i))
                continue;
            var pose = BodyPoses[i];
            var socket = pose != null ? FindSocket(pose.Node.Value) : null;
            if (socket == null)
            {
                missing |= pose != null;
                continue;
            }
            for (int k = 0; k < pose!.Filters.Count; k++)
            {
                var entry = pose.Filters[k];
                if (entry?.Filter.Target is { } filter && !ReferenceEquals(filter, this))
                    Lay(socket, filter, entry.Priority.Value);
            }
            Lay(socket, this, ReferenceFacingPriority);
            _posedParts.Add(i);
        }
        _socketScratch.Clear();
        _posesPending = missing;
    }

    private void Lay(AvatarSocket socket, IPoseFilter filter, int priority)
    {
        socket.AddFilter(filter, priority);
        _laidFilters.Add((socket, filter));
    }

    private void LiftPoses()
    {
        for (int i = 0; i < _laidFilters.Count; i++)
        {
            var (socket, filter) = _laidFilters[i];
            if (!socket.IsDestroyed)
                socket.RemoveFilter(filter);
        }
        _laidFilters.Clear();
        _posedParts.Clear();
        _posesPending = _posedRoot != null;
    }

    // reads the list LayPoses and PlaceStandIns fill
    private AvatarSocket? FindSocket(BodyNode node)
    {
        for (int i = 0; i < _socketScratch.Count; i++)
        {
            var socket = _socketScratch[i];
            if (!socket.IsDestroyed && socket.Node.Value == node)
                return socket;
        }
        return null;
    }

    void IPoseFilter.ProcessPose(AvatarSocket socket, Slot space, ref float3 position, ref floatQ rotation, ref bool isTracking)
    {
        if (isTracking && socket != null && !socket.IsTracking.Value)
            rotation = (rotation * RotationOffset.Value).Normalized;
    }

    // sitters machine, every Required part with no socket gets a stand-in, an untracked socket under the sitters root
    // for the filters to pose and the worn avatars IK uses it for that part
    // walk animation muted too, feet included when the seat holds both. all removed on stand-up
    private void PlaceStandIns(UserRoot userRoot)
    {
        RemoveStandIns();
        var parts = _seatedParts = userRoot.Slot.AddSlot("Seat Pose");
        _socketScratch.Clear();
        userRoot.GetRegisteredComponents(_socketScratch);
        bool leftFoot = false, rightFoot = false;
        for (int i = 0; i < BodyPoses.Count; i++)
        {
            var pose = BodyPoses[i];
            if (pose == null)
                continue;
            var node = pose.Node.Value;
            leftFoot |= node == BodyNode.LeftFoot;
            rightFoot |= node == BodyNode.RightFoot;
            if (!pose.Required.Value || node == BodyNode.NONE || FindSocket(node) != null || HasStandIn(node))
                continue;
            var socket = parts.AddSlot(node.ToString()).AttachComponent<AvatarSocket>();
            socket.IsTracking.Value = false;
            socket.Node.Value = node;
        }
        _socketScratch.Clear();

        var quiet = parts.AttachComponent<WalkAnimationHold>();
        quiet.SuppressFeet.Value = leftFoot && rightFoot;
    }

    private bool HasStandIn(BodyNode node)
    {
        if (_seatedParts == null || _seatedParts.IsDestroyed)
            return false;
        foreach (var child in _seatedParts.Children)
        {
            if (child.GetComponent<AvatarSocket>()?.Node.Value == node)
                return true;
        }
        return false;
    }

    private void RemoveStandIns()
    {
        var parts = _seatedParts;
        _seatedParts = null;
        if (parts == null || parts.IsDestroyed)
            return;
        foreach (var child in parts.Children)
            child.GetComponent<AvatarSocket>()?.Unequip(null!);
        parts.Destroy();
    }

    // PERSISTENCE

    // HELPERS

    private User? FindSeatedUser()
    {
        var space = ResolveSpace();
        if (space == null || World == null)
            return null;

        foreach (var user in World.GetAllUsers())
        {
            if (user == null || user.IsDestroyed)
                continue;
            var rootSlot = ResolveRoot(user)?.Slot;
            if (rootSlot != null && !rootSlot.IsDestroyed && ReferenceEquals(rootSlot.Parent, space))
                return user;
        }
        return null;
    }

    private Slot? ResolveSpace()
    {
        var space = SeatSpace.Target;
        if (space != null && !space.IsDestroyed)
            return space;
        return Slot != null && !Slot.IsDestroyed ? Slot : null;
    }

    // on a client a remote users Root backing field never gets set, only the synced ref, so fall through to that
    private static UserRoot? ResolveRoot(User user)
    {
        if (user == null)
            return null;
        var root = user.Root;
        if (root != null && !root.IsDestroyed)
            return root;
        root = user.UserRootRef.Target;
        return root != null && !root.IsDestroyed ? root : null;
    }

    private bool WorldStillHas(User user)
    {
        if (user == null || user.IsDestroyed || World == null)
            return false;
        foreach (var candidate in World.GetAllUsers())
        {
            if (candidate == user)
                return true;
        }
        return false;
    }

    // axis-angle not floatQ.LookRotation, it fucking returns the inverse so a seated rig lies sideways at oblique angles -xlinka
    private static void LevelRoot(Slot rootSlot, float3 desiredUp)
    {
        if (desiredUp.LengthSquared < 1e-6f)
            return;
        desiredUp = desiredUp.Normalized;

        var currentUp = rootSlot.GlobalRotation * float3.Up;
        if (currentUp.LengthSquared < 1e-6f)
            return;
        currentUp = currentUp.Normalized;

        float d = System.Math.Clamp(float3.Dot(currentUp, desiredUp), -1f, 1f);
        if (d > 0.99999f)
            return;

        floatQ swing;
        if (d < -0.99999f)
        {
            var fallback = float3.Cross(currentUp, float3.Right);
            if (fallback.LengthSquared < 1e-6f)
                fallback = float3.Cross(currentUp, float3.Forward);
            swing = floatQ.AxisAngleRad(fallback.Normalized, MathF.PI);
        }
        else
        {
            var axis = float3.Cross(currentUp, desiredUp);
            if (axis.LengthSquared < 1e-9f)
                return;
            swing = floatQ.AxisAngleRad(axis.Normalized, MathF.Acos(d));
        }

        rootSlot.GlobalRotation = (swing * rootSlot.GlobalRotation).Normalized;
    }

    // INSPECTOR

    public void BuildInspectorBody(UIBuilder ui)
    {
        var occupant = FindSeatedUser();
        var ruled = Occupant.Target;
        AddStatRow(ui, AvatarLocale.Occupant, occupant?.UserName?.Value is { } seatedName ? seatedName : AvatarLocale.Empty);
        AddStatRow(ui, AvatarLocale.HostRuling, ruled == null || ruled.IsDestroyed ? AvatarLocale.None
            : ruled.UserName?.Value is { } ruledName ? ruledName : AvatarLocale.Unnamed);
        AddStatRow(ui, AvatarLocale.LocalUser, _seatedLocally ? AvatarLocale.Seated : AvatarLocale.NotSeated);
        AddStatRow(ui, AvatarLocale.Restore, RestoreMode.Value.ToString());
        AddStatRow(ui, AvatarLocale.RestoreNode, RestoreNode.Value.ToString());
        AddStatRow(ui, AvatarLocale.Space, ResolveSpace()?.SlotName?.Value is { } space ? space : AvatarLocale.None);
        AddStatRow(ui, AvatarLocale.ScaleClamp, $"{MathF.Min(MinScale.Value, MaxScale.Value):0.##} - {MathF.Max(MinScale.Value, MaxScale.Value):0.##}");
        AddStatRow(ui, AvatarLocale.AllowList, AllowedUsers.Count == 0 ? AvatarLocale.Anyone : AvatarLocale.Users(AllowedUsers.Count));
    }

    private static void AddStatRow(UIBuilder ui, in LocaleText label, in LocaleText value)
    {
        // theme from the hosting panels UI tree NOT the components world slot, a seat prop has no UITheme above it
        // and fontless text renders fuck all
        InspectorUI.FixedRow(ui.Root, label.Fallback ?? string.Empty, 24f, out var rowUi, ui.Root);
        rowUi.PushStyle();
        rowUi.MinWidth(150f);
        rowUi.PreferredWidth(190f);
        rowUi.FlexibleWidth(0f);
        var labelText = rowUi.Text(in label, InspectorUI.FontSize - 1f, InspectorUI.MutedColor);
        InspectorUI.FillParent(labelText.RectTransform!);
        labelText.HorizontalAlignment.Value = TextHorizontalAlignment.Left;
        labelText.VerticalAlignment.Value = TextVerticalAlignment.Middle;
        rowUi.PopStyle();
        rowUi.PushStyle();
        rowUi.FlexibleWidth(1f);
        var valueText = rowUi.Text(in value, InspectorUI.FontSize - 1f, InspectorUI.TextColor);
        InspectorUI.FillParent(valueText.RectTransform!);
        valueText.HorizontalAlignment.Value = TextHorizontalAlignment.Left;
        valueText.VerticalAlignment.Value = TextVerticalAlignment.Middle;
        rowUi.PopStyle();
    }
}
