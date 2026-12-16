// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Runtime.CompilerServices;
using Lumora.Core.Components.Avatar;
using Lumora.Core.Input;
using Lumora.Core.Math;

namespace Lumora.Core.Components.Interaction;

// the owner picks the pose and every machine works the hand out from that and the items pose, so
// nothing is sent while the item moves. only the drawn hand goes to the item, the tracked hand used for
// grabbing and throwing stays put - xlinka
[ComponentCategory("Hidden")]
[DefaultUpdateOrder(450)]
public sealed class GrabPoseHand : UserRootPart, IPoseFilter
{
    [NonPersistent]
    public readonly Sync<Chirality> Side = new();

    [NonPersistent, DontCopy]
    public readonly SyncRef<GrabPoses> Item = new();

    [NonPersistent, DontCopy]
    public readonly Sync<int> Pose = new();

    // metres along the poses axis and degrees round it
    [NonPersistent, DontCopy]
    public readonly Sync<float2> Slide = new();

    // bit per finger from the thumb up, set = that finger follows the users own tracking and not the pose
    [NonPersistent, DontCopy]
    public readonly Sync<int> OwnFingers = new();

    // trigger pull and grip squeeze, 0..1. only synced while a pose group on the item follows them
    [NonPersistent, DontCopy]
    public readonly Sync<float> Trigger = new();

    [NonPersistent, DontCopy]
    public readonly Sync<float> Grip = new();

    // lowest priority runs last, after the smoothing on the tracked hand, so the items pose wins - xlinka
    private const int FilterPriority = int.MinValue;

    // metres at scale 1. an item on the laser counts as in the hand inside InHand, and until it is past OutOfHand
    private const float InHand = 0.12f;
    private const float OutOfHand = 0.2f;
    private const float ArmsReach = 0.6f;

    // metres before the shown hand comes off an item that cant follow it, like a door handle
    private const float LeaveReach = 0.6f;
    // max metres between the item pose and the real hand, the pose comes from another machine and could be anywhere
    private const float Believable = 2f;

    private static readonly ConditionalWeakTable<UserRoot, GrabPoseHand?[]> Hands = new();

    private readonly GrabPoseMath.Shape _shape = new();
    private readonly GrabPoseMath.Shape _tried = new();

    // local copy of the synced pose state, updated in Follow
    private GrabPoses? _item;
    private Grabbable? _grab;
    private int _pose = -1;
    private int _stamp;
    private float _blendTime = GrabPose.DefaultBlendTime;
    private float2 _slide;
    private GrabPoseMath.Place _place;
    private bool _placed;

    private AvatarSocket? _socket;
    private UserRoot? _root;
    private Grabber? _grabber;
    private HandTool? _tool;

    public static GrabPoseHand? Of(UserRoot? root, Chirality side)
        => root != null && Hands.TryGetValue(root, out var hands) && hands[(int)side] is { IsDestroyed: false } hand ? hand : null;

    public bool Holding => _item != null;

    // hand owners machine only, adds the component the first time an item with poses is held
    internal static void Watch(HandTool tool)
    {
        var root = tool.Slot?.ActiveUserRoot;
        if (root == null || Of(root, tool.Side.Value) != null || tool.Grabber is not { IsDestroyed: false } grabber)
            return;
        if (!EngineSettings.HandPosesOnItems || Held(tool, grabber, out _) == null)
            return;
        // same allocation scope as the rest of the hand rig, see HandTool.EnsureRig
        using var hostRig = tool.World?.EnterHostRigScope(grabber.Slot);
        var hand = grabber.Slot.GetComponent<GrabPoseHand>() ?? grabber.Slot.AttachComponent<GrabPoseHand>();
        if (hand.Side.Value != tool.Side.Value)
            hand.Side.Value = tool.Side.Value;
    }

    public override void OnUpdate(float delta)
    {
        base.OnUpdate(delta);
        FindBody();
        if (_root == null)
            return;
        if (IsUnderLocalUser)
            Choose();
        Follow(delta);
    }

    public override void OnDestroy()
    {
        _socket?.RemoveFilter(this);
        _socket = null;
        if (_root != null && Hands.TryGetValue(_root, out var hands) && ReferenceEquals(hands[(int)_listed], this))
            hands[(int)_listed] = null;
        base.OnDestroy();
    }

    private Chirality _listed;

    private void FindBody()
    {
        var root = Slot?.ActiveUserRoot;
        var side = Side.Value;
        if (!ReferenceEquals(root, _root) || side != _listed)
        {
            if (_root != null && Hands.TryGetValue(_root, out var old) && ReferenceEquals(old[(int)_listed], this))
                old[(int)_listed] = null;
            _root = root;
            _listed = side;
            _ik = null;
            _driver = null;
        }
        if (root == null)
            return;
        Hands.GetValue(root, static _ => new GrabPoseHand?[3])[(int)side] = this;

        var slot = side == Chirality.Left ? root.LeftHandSlot : root.RightHandSlot;
        if (_socket is { IsDestroyed: false } && ReferenceEquals(_socket.Slot, slot))
            return;
        var socket = slot is { IsDestroyed: false } ? slot.GetComponent<AvatarSocket>() : null;
        if (ReferenceEquals(socket, _socket))
            return;
        _socket?.RemoveFilter(this);
        _socket = socket;
        _socket?.AddFilter(this, FilterPriority);
    }

    // PICKING, runs on the hand owners machine only

    private static GrabPoses? Held(HandTool tool, Grabber grabber, out bool byLaser)
    {
        byLaser = tool.IsHoldingObjectsWithLaser;
        var held = On(grabber);
        if (held != null)
            return held;
        // second hand stretching an item the other hand holds
        if (grabber.ScaleReference is { IsDestroyed: false } other && On(other) is { } shared)
            return shared;
        byLaser = false;
        return tool.ActiveToolItem.Target is { IsDestroyed: false } item ? On(item.Slot) : null;
    }

    private static GrabPoses? On(Grabber grabber)
    {
        var held = grabber.GrabbedObjects;
        for (int i = 0; i < held.Count; i++)
        {
            if (held[i] is Component { IsDestroyed: false } item && On(item.Slot) is { } poses)
                return poses;
        }
        return null;
    }

    private static GrabPoses? On(Slot? slot)
        => slot?.GetComponent<GrabPoses>() is { IsDestroyed: false } poses && poses.Enabled.Value && poses.Poses.Count > 0 ? poses : null;

    private void Choose()
    {
        if (_grabber is not { IsDestroyed: false })
            _grabber = Slot.GetComponent<Grabber>();
        if (_tool is not { IsDestroyed: false })
            _tool = Slot.GetComponentInParents<HandTool>();
        GrabPoses? held = null;
        bool byLaser = false;
        if (EngineSettings.HandPosesOnItems && _grabber != null && _tool != null)
            held = Held(_tool, _grabber, out byLaser);
        if (held == null || !TryTrackedHand(held.Slot, out var hand))
        {
            LetGo();
            return;
        }

        float size = MathF.Max(_root!.GlobalScale, 1e-4f);
        var scale = held.Slot.GlobalScale;
        byLaser &= !held.WithLaser.Value;
        if (ReferenceEquals(Item.Target, held) && held.PoseAt(Pose.Value) is { } current && current.Fits(Side.Value))
        {
            Feel(held, current);
            _tried.Take(held, current, Side.Value, _trigger, _grip);
            var rail = new GrabPoseMath.Rail(current, Side.Value);
            var slide = SlideOn(current, in rail, in _tried.Place, in hand, scale);
            var at = rail.Move(in _tried.Place, slide);
            GrabPoseMath.Cost(in hand, in at, scale, out float off, out _);
            float leave = byLaser ? OutOfHand : held.WithLaser.Value && _tool!.IsHoldingObjectsWithLaser ? ArmsReach * 1.3f
                : MathF.Max(LeaveReach, held.Reach.Value * 2f);
            if (off <= leave * size)
            {
                Say(slide);
                return;
            }
            LetGo();
            return;
        }

        int best = -1;
        float least = float.MaxValue;
        float2 bestSlide = default;
        float reach = byLaser ? InHand : _tool!.IsHoldingObjectsWithLaser ? ArmsReach : MathF.Max(held.Reach.Value, 0f);
        for (int i = 0; i < held.Poses.Count; i++)
        {
            var pose = held.Poses[i];
            if (pose?.Fits(Side.Value) != true)
                continue;
            _tried.Take(held, pose, Side.Value, 0f, 0f);
            // a pose that only bends fingers fits at any distance, its the last choice when nothing closer matches
            if (!_tried.PlacesHand)
            {
                if (least > 1e6f) { least = 1e6f; best = i; bestSlide = default; }
                continue;
            }
            var rail = new GrabPoseMath.Rail(pose, Side.Value);
            var slide = GrabPoseMath.BestSlide(in rail, in _tried.Place, in hand, scale);
            float cost = GrabPoseMath.Cost(in hand, rail.Move(in _tried.Place, slide), scale / size, out float off, out float turned);
            if (!float.IsFinite(cost) || off > reach || turned > held.MaxTurn.Value || cost >= least)
                continue;
            least = cost;
            best = i;
            bestSlide = slide;
        }
        if (best < 0)
        {
            LetGo();
            return;
        }
        _firm = false;
        _ownWanted = 0;
        _trigger = _grip = 0f;
        Tell(Trigger, 0f);
        Tell(Grip, 0f);
        _slideWanted = bestSlide;
        Slide.Value = bestSlide;
        OwnFingers.Value = 0;
        Pose.Value = best;
        Item.Target = held;
    }

    private void LetGo()
    {
        if (!Item.Value.IsNull)
            Item.Target = null!;
    }

    private const float FirmSqueeze = 0.8f;
    private const float LooseSqueeze = 0.65f;
    private float2 _slideWanted;
    private bool _firm;

    private float2 SlideOn(GrabPose pose, in GrabPoseMath.Rail rail, in GrabPoseMath.Place place, in GrabPoseMath.Place hand, float3 scale)
    {
        if (!rail.Slides)
            return float2.Zero;
        bool moves = pose.SlideWhen.Value switch
        {
            GrabPoseSlide.WhenGrabbed => false,
            GrabPoseSlide.LightSqueeze => !Firm(),
            _ => true,
        };
        // the range can be edited while the item is held, so clamp again
        _slideWanted = moves ? GrabPoseMath.BestSlide(in rail, in place, in hand, scale) : rail.Limit(_slideWanted);
        return _slideWanted;
    }

    private bool Firm()
    {
        _firm = Squeeze() > (_firm ? LooseSqueeze : FirmSqueeze);
        return _firm;
    }

    // 0..1, always 1 on desktop or without a controller
    private float Squeeze()
    {
        var input = Engine.Current?.InputInterface;
        if (input?.IsVRActive != true)
            return 1f;
        if (input.GetHand(Side.Value) is { IsTracking: true, Feed: HandFeed.RuntimeSkeleton, ControllerInHand: false } hand)
            return hand.GrabStrength;
        var controller = Side.Value == Chirality.Left ? input.LeftController : input.RightController;
        return controller == null ? 1f : controller.HasGripForce ? controller.GripForce : controller.GripValue;
    }

    // per second, so 1/12 s from open to full. a mouse button or a click jumps straight from 0 to 1
    private const float PullRate = 12f;
    private float _trigger, _grip;

    private void Feel(GrabPoses held, GrabPose pose)
    {
        // the world is in the background, keep the last values
        if (World is not { TakesLiveTracking: true })
            return;
        bool trigger = false, grip = false;
        if (pose.UseGroups.Value)
        {
            foreach (var group in held.Groups)
            {
                if (group.IsDestroyed || !group.Enabled.Value)
                    continue;
                trigger |= group.Follows.Value == GrabPoseFollow.Trigger;
                grip |= group.Follows.Value == GrabPoseFollow.Grip;
            }
        }
        float step = PullRate * MathF.Max(World.Time.Delta, 0f);
        _trigger = trigger ? Toward(_trigger, Pull(), step) : 0f;
        if (grip)
        {
            // any less squeeze would have let go of the item, so count from there
            float least = VRController.GripReleaseFor(EngineSettings.GripPressure);
            _grip = Toward(_grip, (Squeeze() - least) / (1f - least), step);
        }
        else
            _grip = 0f;
        Tell(Trigger, _trigger);
        Tell(Grip, _grip);
    }

    private float Pull()
    {
        var input = Engine.Current?.InputInterface;
        if (input?.IsVRActive != true)
            return _tool is { PrimaryHeld: true } ? 1f : 0f;
        var controller = Side.Value == Chirality.Left ? input.LeftController : input.RightController;
        return controller == null ? 0f : controller is { HasTriggerClick: true, TriggerClick: true } ? 1f : controller.TriggerValue;
    }

    private static float Toward(float now, float goal, float step)
    {
        goal = float.IsFinite(goal) ? System.Math.Clamp(goal, 0f, 1f) : 0f;
        return now + System.Math.Clamp(goal - now, -step, step);
    }

    // rounded to 1/32, finer changes are too small to see and a resting trigger sends nothing
    private static void Tell(Sync<float> field, float value)
    {
        value = MathF.Round(value * 32f) / 32f;
        if (field.Value != value)
            field.Value = value;
    }

    // only sent past 2 mm or 1 degree, remote machines ease between updates
    private void Say(float2 slide)
    {
        var said = Slide.Value;
        if (MathF.Abs(slide.x - said.x) > 0.002f || MathF.Abs(GrabPoseMath.Wrap(slide.y - said.y)) > 1f)
            Slide.Value = slide;
    }

    // SHOWING, runs on every machine

    private double Now => World?.Time.TotalTime ?? 0.0;

    private void Follow(float delta)
    {
        var item = Item.Target is { IsDestroyed: false } target && target.Slot is { IsDestroyed: false } ? target : null;
        var pose = item?.PoseAt(Pose.Value);
        if (pose == null || !pose.Fits(Side.Value))
        {
            item = null;
            pose = null;
        }
        int index = item != null ? Pose.Value : -1;
        if (!ReferenceEquals(item, _item) || index != _pose)
        {
            _item = item;
            _grab = item?.Slot.GetComponent<Grabbable>();
            _pose = index;
            _stamp++;
            _slide = Slide.Value;
            if (!IsUnderLocalUser)
                (_trigger, _grip) = (Unit(Trigger.Value), Unit(Grip.Value));
            if (pose != null)
                _blendTime = float.IsFinite(pose.BlendTime.Value) ? System.Math.Clamp(pose.BlendTime.Value, 0f, 5f) : 0f;
            if (pose == null)
                _placed = false;
        }
        if (pose == null)
            return;

        var goal = IsUnderLocalUser ? _slideWanted : Slide.Value;
        if (IsUnderLocalUser)
            _slide = goal;
        else
        {
            float t = 1f - MathF.Exp(-18f * MathF.Max(delta, 0f));
            _slide = new float2(_slide.x + (goal.x - _slide.x) * t, _slide.y + GrabPoseMath.Wrap(goal.y - _slide.y) * t);
            _trigger += (Unit(Trigger.Value) - _trigger) * t;
            _grip += (Unit(Grip.Value) - _grip) * t;
        }
        _shape.Take(item!, pose, Side.Value, _trigger, _grip);
        var rail = new GrabPoseMath.Rail(pose, Side.Value);
        _place = rail.Move(in _shape.Place, _slide);
        _placed = _shape.PlacesHand && GrabPoseMath.Sane(_place.Position);
    }

    private static float Unit(float value) => float.IsFinite(value) ? System.Math.Clamp(value, 0f, 1f) : 0f;

    private int _wristStamp;
    private bool _wristOn, _wristMoving;
    private double _wristStart;
    // offsets from the tracked hand in its own axes, so a blend that starts during another one doesnt jump
    private float3 _fromPosition, _shownPosition;
    private floatQ _fromRotation = floatQ.Identity, _shownRotation = floatQ.Identity;

    void IPoseFilter.ProcessPose(AvatarSocket socket, Slot space, ref float3 position, ref floatQ rotation, ref bool isTracking)
    {
        if (!ReferenceEquals(socket, _socket) || IsDestroyed)
            return;
        if (_wristStamp != _stamp || _wristOn != _placed)
        {
            bool changed = _wristOn || _placed;
            _wristStamp = _stamp;
            _wristOn = _placed;
            if (changed)
            {
                _fromPosition = _shownPosition;
                _fromRotation = _shownRotation;
                _wristStart = Now;
                _wristMoving = true;
            }
        }
        if (!_wristOn && !_wristMoving)
            return;

        float t = Progress(_wristStart);
        if (t >= 1f)
            _wristMoving = false;
        var goalPosition = position;
        var goalRotation = rotation;
        if (_wristOn && !TryItemPose(space, out goalPosition, out goalRotation))
        {
            position += rotation * _shownPosition;
            rotation = (rotation * _shownRotation).Normalized;
            return;
        }
        if (t < 1f)
        {
            var fromPosition = position + rotation * _fromPosition;
            var fromRotation = (rotation * _fromRotation).Normalized;
            goalPosition = fromPosition + (goalPosition - fromPosition) * t;
            goalRotation = floatQ.Slerp(fromRotation, goalRotation, t).Normalized;
        }
        _shownPosition = rotation.Inverse * (goalPosition - position);
        _shownRotation = (rotation.Inverse * goalRotation).Normalized;
        position = goalPosition;
        rotation = goalRotation;
    }

    private float Progress(double start)
    {
        if (_blendTime <= 0f)
            return 1f;
        float t = System.Math.Clamp((float)(Now - start) / _blendTime, 0f, 1f);
        return t * t * (3f - 2f * t);
    }

    // the grip pose that would put the avatars hand on the item
    private bool TryItemPose(Slot space, out float3 position, out floatQ rotation)
    {
        position = float3.Zero;
        rotation = floatQ.Identity;
        if (_item is not { IsDestroyed: false, Slot: { IsDestroyed: false } slot })
            return false;
        var knuckle = slot.LocalPointToGlobal(_place.Position);
        var turn = slot.GlobalRotation;
        // a physics held item is drawn between two physics steps, its slot is not where it shows
        if (_grab is { IsDestroyed: false, HeldWithPhysics: { Value: true } } grab)
        {
            grab.HeldPose(out var at, out turn);
            knuckle = at + turn * (_place.Position * slot.GlobalScale);
        }
        var hand = (turn * _place.Rotation).Normalized;
        var body = Body();
        var bone = hand * body.HandInBone.Inverse;
        var wrist = knuckle - hand * body.Knuckle;
        rotation = space.GlobalRotationToLocal((bone * body.GripInBone).Normalized).Normalized;
        position = space.GlobalPointToLocal(wrist + bone * body.GripOffset);
        return GrabPoseMath.Sane(position) && float.IsFinite(rotation.x + rotation.y + rotation.z + rotation.w)
            && (_socket is not { IsDestroyed: false, Slot: { IsDestroyed: false } socket }
                || (space.GlobalPointToLocal(socket.GlobalPosition) - position).LengthSquared < Believable * Believable);
    }

    private bool TryTrackedHand(Slot slot, out GrabPoseMath.Place hand)
    {
        hand = default;
        if (_socket is not { IsDestroyed: false, Slot: { IsDestroyed: false } socket })
            return false;
        var world = TrackedHand(socket);
        hand = new GrabPoseMath.Place(slot.GlobalPointToLocal(world.Position), slot.GlobalRotationToLocal(world.Rotation).Normalized);
        return GrabPoseMath.Sane(hand.Position);
    }

    private GrabPoseMath.Place TrackedHand(Slot socket)
    {
        var body = Body();
        var bone = (socket.GlobalRotation * body.GripInBone.Inverse).Normalized;
        var hand = (bone * body.HandInBone).Normalized;
        return new GrabPoseMath.Place(socket.GlobalPosition - bone * body.GripOffset + hand * body.Knuckle, hand);
    }

    // world space, for the pose editor
    internal static bool TryTrackedHand(UserRoot root, Chirality side, out GrabPoseMath.Place hand)
    {
        hand = default;
        var slot = side == Chirality.Left ? root.LeftHandSlot : root.RightHandSlot;
        if (slot is not { IsDestroyed: false })
            return false;
        var body = BodyOf(root, side, null, null);
        var bone = (slot.GlobalRotation * body.GripInBone.Inverse).Normalized;
        var turn = (bone * body.HandInBone).Normalized;
        hand = new GrabPoseMath.Place(slot.GlobalPosition - bone * body.GripOffset + turn * body.Knuckle, turn);
        return GrabPoseMath.Sane(hand.Position);
    }

    private readonly struct HandBody
    {
        // grip offset from the wrist bone, same values the arm IK uses
        public readonly float3 GripOffset;
        public readonly floatQ GripInBone;
        // HandInBone = the hand axes in bone space, Knuckle = metres from the wrist to the middle knuckle in those axes
        public readonly floatQ HandInBone;
        public readonly float3 Knuckle;

        public HandBody(float3 gripOffset, floatQ gripInBone, floatQ handInBone, float3 knuckle)
        {
            GripOffset = gripOffset;
            GripInBone = gripInBone;
            HandInBone = handInBone;
            Knuckle = knuckle;
        }
    }

    private AvatarIK? _ik;
    private HandPoseDriver? _driver;
    private double _lookAgain = double.NegativeInfinity;

    private HandBody Body()
    {
        double now = Now;
        if (_ik is not { IsDestroyed: false, IsEquipped: true } || _driver is not { IsDestroyed: false, IsAssigned: true } || now >= _lookAgain)
        {
            _lookAgain = now + 1.0;
            (_ik, _driver) = Find(_root!, Side.Value);
        }
        return BodyOf(_root!, Side.Value, _ik, _driver);
    }

    private static (AvatarIK?, HandPoseDriver?) Find(UserRoot root, Chirality side)
    {
        var ik = root.GetRegisteredComponent<AvatarIK>(static a => a.IsEquipped);
        // an avatar held in the other hand has HandPoseDrivers too, only take the worn rigs
        var bone = ik?.Rig.Target is { IsDestroyed: false } rig ? rig.TryGetBone(side.HandNode()) : null;
        var driver = bone == null ? null : root.GetRegisteredComponent<HandPoseDriver>(d => d.IsAssigned && ReferenceEquals(d.CurrentHandRoot, bone));
        return (ik, driver);
    }

    private static HandBody BodyOf(UserRoot root, Chirality side, AvatarIK? ik, HandPoseDriver? driver)
    {
        if (ik == null)
            (ik, driver) = Find(root, side);
        bool left = side == Chirality.Left;
        // the grip runs -Z down the fingers and +Y to the thumb
        var handInGrip = HandPoseHelper.FrameRotation(float3.Backward, left ? float3.Left : float3.Right);
        var offset = float3.Zero;
        var grip = floatQ.Identity;
        ik?.TryGetHandOffset(!left, out offset, out grip);
        if (driver is { IsDestroyed: false, IsAssigned: true } && driver.TryGetKnuckle(out var knuckle))
            return new HandBody(offset, grip, HandPoseHelper.FrameRotation(driver.HandForward, driver.HandUp), knuckle);
        float size = MathF.Max(root.GlobalScale, 1e-4f);
        return new HandBody(offset, grip, (grip * handInGrip).Normalized, GrabPoseMath.ModelKnuckle(side) * size);
    }

    private struct Finger
    {
        public int Stamp;
        public bool On, Moving;
        public double Start;
    }

    private readonly Finger[] _fingers = new Finger[5];
    private readonly floatQ[] _tracked = HandPoseHelper.NewRotations();
    private readonly floatQ[] _from = HandPoseHelper.NewRotations();
    private readonly floatQ[] _shown = HandPoseHelper.NewRotations();
    private readonly float3[] _unused = HandPoseHelper.NewPositions();
    private bool _fingersBusy;
    private int _ownWanted;

    // fills all 24 joint rotations in hand space, false when no item pose is active
    internal bool MixFingers(IHandPoseSource? source, floatQ[] into)
    {
        bool holding = _item is { IsDestroyed: false } && _pose >= 0;
        if (!holding && !_fingersBusy)
            return false;
        var side = Side.Value;
        if (source == null || !source.IsHandTracked(side) || !HandPoseHelper.Read(source, side, _tracked, _unused, out _))
            HandPoseHelper.Read(HandPosePresets.Idle, side, _tracked, _unused, out _);
        HandPoseHelper.ToHierarchy(null, _tracked);

        int posed = holding ? _shape.Fingers : 0;
        int own = OwnFingers.Value;
        if (IsUnderLocalUser)
        {
            own = holding ? KeptFingers(posed) : 0;
            if (OwnFingers.Value != own && holding)
                OwnFingers.Value = own;
        }
        posed &= ~own;

        bool busy = false;
        foreach (var type in HandPoseHelper.Fingers)
        {
            ref var finger = ref _fingers[(int)type];
            bool on = (posed & 1 << (int)type) != 0;
            if (finger.On != on || on && finger.Stamp != _stamp)
            {
                GrabPoseMath.CopyFinger(finger.On || finger.Moving ? _shown : _tracked, _from, type);
                finger.On = on;
                finger.Stamp = _stamp;
                finger.Start = Now;
                finger.Moving = true;
            }
            var goal = on ? _shape.Joints : _tracked;
            float t = finger.Moving ? Progress(finger.Start) : 1f;
            if (t >= 1f)
            {
                finger.Moving = false;
                GrabPoseMath.CopyFinger(goal, _shown, type);
            }
            else
                GrabPoseMath.BlendFinger(_from, goal, type, t, _shown);
            busy |= finger.On || finger.Moving;
        }
        _fingersBusy = busy;
        Array.Copy(_shown, into, into.Length);
        HandPoseHelper.ToFlat(null, into);
        return true;
    }

    // degrees off the pose. the pose takes a finger inside TakeFinger and gives it back past GiveBackFinger, the gap
    // stops it flickering on the edge - xlinka
    private const float TakeFinger = 35f;
    private const float GiveBackFinger = 50f;
    // degrees of bend over the whole finger. a controller only senses that a finger is lifted and not how far it
    // wraps, so only clearly lifted ones follow tracking
    private const float LiftedFinger = 95f;
    private const float LaidDownFinger = 60f;
    private const float LiftedBend = 45f;

    private int KeptFingers(int posed)
    {
        var input = Engine.Current?.InputInterface;
        var hand = input?.IsVRActive == true ? input.GetHand(Side.Value) : null;
        if (hand is not { IsTracking: true, Feed: HandFeed.RuntimeSkeleton })
            return _ownWanted = 0;
        bool whole = !hand.ControllerInHand;
        var controller = Side.Value == Chirality.Left ? input!.LeftController : input!.RightController;
        if (!whole && controller?.HasGripForce != true)
            return _ownWanted = 0;

        int kept = 0;
        foreach (var type in HandPoseHelper.Fingers)
        {
            int bit = 1 << (int)type;
            if ((posed & bit) == 0)
                continue;
            bool was = (_ownWanted & bit) != 0;
            bool keep;
            if (whole)
            {
                float off = 0f;
                for (int i = 0; i < 2; i++)
                {
                    int joint = HandPoseHelper.IndexOf(type, GrabPoseMath.Joint(type, i));
                    off = MathF.Max(off, GrabPoseMath.Angle(_tracked[joint], _shape.Joints[joint]));
                }
                keep = off > (was ? TakeFinger : GiveBackFinger);
            }
            else
            {
                if (type == FingerType.Thumb)
                    continue;
                float held = Bend(type, _tracked), wanted = Bend(type, _shape.Joints);
                keep = held < LiftedBend && wanted - held > (was ? LaidDownFinger : LiftedFinger);
            }
            if (keep)
                kept |= bit;
        }
        return _ownWanted = kept;
    }

    private float Bend(FingerType type, floatQ[] joints)
    {
        GrabPoseMath.Read(type, Side.Value, joints, out var bend, out _, out _);
        return bend.x + bend.y + bend.z;
    }
}
