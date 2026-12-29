// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using Lumora.Core.Assets;
using Lumora.Core.Components.Avatar.IK;
using Lumora.Core.Input;
using Lumora.Core.Math;
using Lumora.Core.Physics;
using Lumora.Script;
using LumoraMeshes = Lumora.Core.Components.Meshes;

namespace Lumora.Core.Components.Avatar;

// held poses replicate as fields, grab handles are local to the wearer and each peer applies the pose through its
// own filter
[ComponentCategory("Users/Avatar")]
[DefaultUpdateOrder(400)]
public sealed class BodyPoser : UserRootPart, IPoseFilter
{
    public readonly Sync<bool> Active = new();
    // a screen user's head comes off the view, a headset is its own head -xlinka
    public readonly Sync<bool> PosesHead = new();
    [Quantity(typeof(DistanceKind))]
    public readonly Sync<float3> HipsPosition = new();
    public readonly Sync<floatQ> HipsRotation = new();
    [Quantity(typeof(DistanceKind))]
    public readonly Sync<float3> HeadPosition = new();
    public readonly Sync<floatQ> HeadRotation = new();
    [Quantity(typeof(DistanceKind))]
    public readonly Sync<float3> LeftFootPosition = new();
    public readonly Sync<floatQ> LeftFootRotation = new();
    [Quantity(typeof(DistanceKind))]
    public readonly Sync<float3> RightFootPosition = new();
    public readonly Sync<floatQ> RightFootRotation = new();
    // not the knee, the point it bends toward -xlinka
    [Quantity(typeof(DistanceKind))]
    public readonly Sync<float3> LeftKneePosition = new();
    [Quantity(typeof(DistanceKind))]
    public readonly Sync<float3> RightKneePosition = new();

    private enum Part { Hips, Head, LeftFoot, RightFoot, LeftKnee, RightKnee }

    private const int PartCount = 6;
    private static readonly BodyNode[] StandInNodes =
    {
        BodyNode.Hips, BodyNode.LeftFoot, BodyNode.RightFoot, BodyNode.LeftLowerLeg, BodyNode.RightLowerLeg,
    };

    // ahead of anything else on the socket so smoothing still runs over the pose -xlinka
    private const int FilterPriority = 1 << 20;
    private const float SpineFold = 0.45f;
    // root units at a 0.9 m leg, how high each part rests over a floor -xlinka
    private const float HipsRest = 0.1f;
    private const float HeadRest = 0.1f;
    private const float HeadLift = 0.17f;
    private const float FloorProbe = 0.6f;
    private const float SpineRest = 0.05f;
    private const float MostLift = 0.3f;
    private static readonly BodyNode[] SpineNodes = { BodyNode.Spine, BodyNode.Chest, BodyNode.UpperChest, BodyNode.Neck, BodyNode.Head };
    private const float HeadAwayFromView = 0.35f;
    private const float HeadSlack = 0.2f;
    private const float PullEase = 0.3f;
    // a pose off the wire is only another machine's word, past this many root units it's nonsense -xlinka
    private const float FarthestPart = 50f;

    private static readonly ConcurrentDictionary<World, BodyPoser> Posing = new();
    private static volatile BodyPoser? _headAwayFrom;
    // the last pose turned off in each world, gone with the world -xlinka
    private static readonly ConditionalWeakTable<World, Kept> KeptPoses = new();

    public override void OnInit()
    {
        base.OnInit();
        HipsRotation.Value = floatQ.Identity;
        HeadRotation.Value = floatQ.Identity;
        LeftFootRotation.Value = floatQ.Identity;
        RightFootRotation.Value = floatQ.Identity;
    }

    // only from directly under the user's own root, a copy tucked inside an avatar or a held thing never takes anyone's
    // body -xlinka
    private UserRoot? OwnRoot()
    {
        var root = Slot?.ActiveUserRoot;
        return root != null && !root.IsDestroyed && root.Slot != null && ReferenceEquals(Slot!.Parent, root.Slot) ? root : null;
    }

    private bool Live => Active.Value && Enabled.Value && !IsDestroyed && OwnRoot() != null;

    internal bool IsMine => _mine;

    internal bool BallsHidden => _ballsHidden;

    internal void HideBalls(bool hide)
    {
        if (_mine && Active.Value && !IsDestroyed)
            _ballsHidden = hide;
    }

    internal static BodyPoser? In(World? world)
        => world != null && Posing.TryGetValue(world, out var poser) && !poser.IsDestroyed ? poser : null;

    public static bool IsPosing(World? world)
        => world != null && Posing.TryGetValue(world, out var poser) && !poser.IsDestroyed;

    internal static bool Holds(UserRoot? root)
        => root != null && root.GetRegisteredComponent<BodyPoser>(static p => p.Live) != null;

    internal static bool HoldsHead(UserRoot? root)
        => root != null && root.GetRegisteredComponent<BodyPoser>(static p => p.Live && p.PosesHead.Value) != null;

    // the posed head is off away from the view, the wearer's first person head hide has to let it show -xlinka
    public static bool OwnHeadAway => _headAwayFrom is { IsDestroyed: false } poser
        && poser.World?.Focus == World.WorldFocus.Focused && poser.Live;

    // FILTERS, every machine -xlinka

    private readonly List<AvatarSocket> _laid = new();
    private AvatarSocket? _headSocket;
    private double _headScanAt;

    public override void OnUpdate(float delta)
    {
        base.OnUpdate(delta);
        LayFilters();
        if (_mine)
            Steer(delta);
    }

    private void LayFilters()
    {
        var root = OwnRoot();
        if (root == null || !Active.Value || !Enabled.Value)
        {
            LiftFilters();
            return;
        }
        foreach (var child in Slot.Children)
        {
            if (child.GetComponent<AvatarSocket>() is { IsDestroyed: false } socket)
                Lay(socket);
        }
        var head = PosesHead.Value ? HeadSocket(root) : null;
        if (head != null)
            Lay(head);
        for (int i = _laid.Count - 1; i >= 0; i--)
        {
            var socket = _laid[i];
            if (socket.IsDestroyed || (socket.Node.Value == BodyNode.Head && !ReferenceEquals(socket, head) && !Ours(socket)))
            {
                if (!socket.IsDestroyed)
                    socket.RemoveFilter(this);
                _laid.RemoveAt(i);
            }
        }
    }

    private void Lay(AvatarSocket socket)
    {
        if (_laid.Contains(socket))
            return;
        socket.AddFilter(this, FilterPriority);
        _laid.Add(socket);
    }

    private void LiftFilters()
    {
        foreach (var socket in _laid)
        {
            if (!socket.IsDestroyed)
                socket.RemoveFilter(this);
        }
        _laid.Clear();
    }

    private AvatarSocket? HeadSocket(UserRoot root)
    {
        double now = World?.Time.TotalTime ?? 0.0;
        if (_headSocket is { IsDestroyed: false } cached && ReferenceEquals(cached.Slot?.ActiveUserRoot, root) && now < _headScanAt)
            return cached;
        _headScanAt = now + 1.0;
        _headSocket = root.GetRegisteredComponent<AvatarSocket>(s => !s.IsDestroyed && s.Node.Value == BodyNode.Head && !Ours(s));
        return _headSocket;
    }

    private bool Ours(AvatarSocket socket) => ReferenceEquals(socket.Slot?.Parent, Slot);

    void IPoseFilter.ProcessPose(AvatarSocket socket, Slot space, ref float3 position, ref floatQ rotation, ref bool isTracking)
    {
        if (socket == null || !Active.Value || !Enabled.Value || IsDestroyed)
            return;
        var root = OwnRoot();
        if (root == null || !ReferenceEquals(space, root.Slot))
            return;
        var node = socket.Node.Value;
        if (node == BodyNode.Head)
        {
            if (!PosesHead.Value || Ours(socket) || !Sane(HeadPosition.Value))
                return;
            position = HeadPosition.Value;
            rotation = Unit(HeadRotation.Value);
            return;
        }
        if (!Ours(socket))
            return;
        float3 at;
        floatQ turn = floatQ.Identity;
        switch (node)
        {
            case BodyNode.Hips: at = HipsPosition.Value; turn = HipsRotation.Value; break;
            case BodyNode.LeftFoot: at = LeftFootPosition.Value; turn = LeftFootRotation.Value; break;
            case BodyNode.RightFoot: at = RightFootPosition.Value; turn = RightFootRotation.Value; break;
            case BodyNode.LeftLowerLeg: at = LeftKneePosition.Value; break;
            case BodyNode.RightLowerLeg: at = RightKneePosition.Value; break;
            default: return;
        }
        if (!Sane(at))
            return;
        position = at;
        rotation = Unit(turn);
        isTracking = true;
    }

    private static bool Sane(float3 v)
        => float.IsFinite(v.x) && float.IsFinite(v.y) && float.IsFinite(v.z) && v.LengthSquared < FarthestPart * FarthestPart;

    // a zero turn off the wire would collapse the bone -xlinka
    private static floatQ Unit(floatQ q)
    {
        float length = q.x * q.x + q.y * q.y + q.z * q.z + q.w * q.w;
        return length > 0.25f && float.IsFinite(length) ? q.Normalized : floatQ.Identity;
    }

    // THE WEARERS SIDE -xlinka

    private bool _mine;
    private AvatarIK? _ik;
    private HumanoidRig? _rig;
    private UserInputState? _input;
    private bool _headset;
    private float3 _startTorso = float3.Up;
    private float _spineReach = 0.7f;
    private float _legReach = 0.9f;
    // the foot point's own height over the floor at the start, on a digitigrade rig the hock rides higher -xlinka
    private float _footRest = 0.06f;
    private float3 _hips, _head, _leftFoot, _rightFoot;
    private floatQ _hipsTurn = floatQ.Identity, _headTurn = floatQ.Identity;
    private floatQ _leftFootTurn = floatQ.Identity, _rightFootTurn = floatQ.Identity;
    private floatQ _leftFootRest = floatQ.Identity, _rightFootRest = floatQ.Identity;
    private bool _leftKneeSet, _rightKneeSet;
    private float3 _leftKneeOffset, _rightKneeOffset;
    private floatQ _swing = floatQ.Identity;
    // a headset head bends the back and nothing else. the hips keep the lean they were put with and only stretch
    // toward the head while it reaches past the spine, back where they were put once it stops -xlinka
    private bool _swingSet;
    private float3 _hipsPut;
    private float _pull;
    private bool _settle;
    private floatQ _hipsFinal = floatQ.Identity, _headFinal = floatQ.Identity;
    private floatQ _leftFootFinal = floatQ.Identity, _rightFootFinal = floatQ.Identity;
    private float3 _leftKnee, _rightKnee;
    private float _lift;
    // eyes off the head joint in the views own frame, the head ball is the joint so a lying head turns about it -xlinka
    private float3 _eyeOffset;
    private float3 _leftFootForward = float3.Backward, _rightFootForward = float3.Backward;
    private readonly bool[] _owned = new bool[PartCount];
    private readonly Handle?[] _handles = new Handle?[PartCount];
    private readonly bool[] _moved = new bool[PartCount];
    private Slot? _handleRoot;
    // handles hidden on this machine only, shown again the next time pose mode is turned on - xlinka
    private volatile bool _ballsHidden;
    private readonly List<Slot> _floorExclude = new(1);

    private sealed class Handle
    {
        public Part Part;
        public Slot Slot = null!;
        public Grabbable Grab = null!;
        public UnlitOverlayMaterial Material = null!;
        public bool Held;
        public colorHDR Shown;
        // a pole up off the ball with a knob to take it by. a headset hand or the turn key carries the ball like the end
        // of a stick held in the hand, turned with it, a plain screen carry moves it by the hand's place only -xlinka
        public Slot? Pole;
        public Grabbable? PoleGrab;
        public bool PoleHeld, Gripped, Lever;
        public float3 Grip;
        public floatQ GripTurn = floatQ.Identity, PartTurn = floatQ.Identity, PoleGripTurn = floatQ.Identity;
        // the hand's turn since the grip as it reaches the far end, eased, the hand's own last turn and how fast it
        // has been turning -xlinka
        public floatQ Carried = floatQ.Identity, Raw = floatQ.Identity;
        public float3 Spin;
    }

    // world thread on the wearers own machine, null when this body cant be posed -xlinka
    internal static BodyPoser? Begin(UserRoot root)
    {
        if (root == null || root.IsDestroyed || !root.IsLocalUserRoot || root.World == null)
            return null;
        if (PoseMode.RefusalFor(root) != PoseRefusal.None)
            return null;
        var existing = root.GetRegisteredComponent<BodyPoser>(static p => p.OwnRoot() != null);
        if (existing is { _mine: true } && existing.Active.Value)
            return existing;
        existing?.End();
        var ik = PoseMode.WornIK(root)!;
        var slot = root.Slot.AddSlot("Pose");
        slot.Persistent.Value = false;
        var poser = slot.AttachComponent<BodyPoser>();
        poser.Take(root, ik);
        return poser;
    }

    internal void End()
    {
        if (IsDestroyed)
            return;
        if (_mine && Active.Value)
            KeepPose();
        Active.Value = false;
        LiftFilters();
        foreach (var child in Slot.Children)
            child.GetComponent<AvatarSocket>()?.Unequip(null!);
        Slot.Destroy();
    }

    private void Take(UserRoot root, AvatarIK ik)
    {
        _mine = true;
        _ik = ik;
        _rig = ik.Rig.Target;
        _input = root.Slot.GetComponent<UserInputState>();
        _headset = Engine.Current?.InputInterface?.IsVRActive == true;
        PosesHead.Value = !_headset;

        var space = root.Slot;
        var view = root.HeadSlot;
        float3 eyes = Local(space, view, new float3(0f, 1.6f, 0f));
        _head = Local(space, Bone(BodyNode.Head), eyes - new float3(0f, 0.1f, 0f));
        _hips = Local(space, Bone(BodyNode.Hips), _head - new float3(0f, 0.6f, 0f));
        // where the walk stands a foot is what the solver reads as the foot, a digitigrade hock rides over it -xlinka
        _leftFoot = ik.WalkedFoot(true) is { } leftPlant ? space.GlobalPointToLocal(leftPlant)
            : Local(space, Bone(BodyNode.LeftFoot), _hips + new float3(-0.1f, -0.85f, 0f));
        _rightFoot = ik.WalkedFoot(false) is { } rightPlant ? space.GlobalPointToLocal(rightPlant)
            : Local(space, Bone(BodyNode.RightFoot), _hips + new float3(0.1f, -0.85f, 0f));
        _footRest = System.Math.Clamp(MathF.Min(_leftFoot.y, _rightFoot.y), 0.02f, 0.4f);
        float3 torso = _head - _hips;
        _spineReach = MathF.Max(torso.Length, 0.05f);
        _startTorso = torso.LengthSquared > 1e-8f ? torso.Normalized : float3.Up;
        _legReach = MathF.Max(((_leftFoot - _hips).Length + (_rightFoot - _hips).Length) * 0.5f, 0.05f);

        floatQ look = view != null && !view.IsDestroyed ? space.GlobalRotationToLocal(view.GlobalRotation) : floatQ.Identity;
        _headTurn = Frame(Level(look * float3.Backward), float3.Up);
        _eyeOffset = look.Inverse * (eyes - _head);
        _hipsTurn = floatQ.Identity;
        _leftFootTurn = _rightFootTurn = floatQ.Identity;
        _leftFootRest = FootRestOffset(true);
        _rightFootRest = FootRestOffset(false);
        _hipsPut = _hips;
        if (World != null && KeptPoses.TryGetValue(World, out var kept) && kept.Ik.TryGetTarget(out var keptIk)
            && ReferenceEquals(keptIk, ik) && kept.Headset == _headset)
            TakeKept(kept, space);

        foreach (var node in StandInNodes)
        {
            if (HeldElsewhere(root, node))
                continue;
            var socket = Slot.AddSlot(node.ToString()).AttachComponent<AvatarSocket>();
            socket.IsTracking.Value = false;
            socket.Node.Value = node;
            _owned[(int)PartOf(node)] = true;
        }
        _owned[(int)Part.Head] = PosesHead.Value;

        Resolve(root);
        Publish(true);
        Active.Value = true;
        // walking, turning and teleports carry the whole pose along so it can be put somewhere else. a screen still
        // holds the body's heading or every look round would swing it -xlinka
        if (!_headset)
            _input?.SetTurnHeld(this, true);
        if (World != null)
            Posing[World] = this;
    }

    // KEPT POSE, the same worn body in the same mode picks up where it was turned off -xlinka

    private sealed class Kept
    {
        // weak so a body taken off since isnt held for the rest of the session -xlinka
        public WeakReference<AvatarIK> Ik = null!;
        public bool Headset;
        public floatQ RootTurn;
        public float3 StartTorso, Hips, Head, LeftFoot, RightFoot, LeftKneeOffset, RightKneeOffset;
        public float3 EyeOffset, LeftFootForward, RightFootForward;
        public float SpineReach, LegReach, FootRest, Lift;
        public floatQ Swing, HipsTurn, HeadTurn, LeftFootTurn, RightFootTurn, LeftFootRest, RightFootRest;
        public bool LeftKneeSet, RightKneeSet;
    }

    private void KeepPose()
    {
        var root = OwnRoot();
        if (World == null || root == null || _ik is not { IsDestroyed: false } ik)
            return;
        KeptPoses.AddOrUpdate(World, new Kept
        {
            Ik = new WeakReference<AvatarIK>(ik),
            Headset = _headset,
            RootTurn = root.Slot.GlobalRotation,
            StartTorso = _startTorso,
            Hips = _hipsPut,
            Head = _head,
            LeftFoot = _leftFoot,
            RightFoot = _rightFoot,
            LeftKneeOffset = _leftKneeOffset,
            RightKneeOffset = _rightKneeOffset,
            EyeOffset = _eyeOffset,
            LeftFootForward = _leftFootForward,
            RightFootForward = _rightFootForward,
            SpineReach = _spineReach,
            LegReach = _legReach,
            FootRest = _footRest,
            Lift = _lift,
            Swing = _swing,
            HipsTurn = _hipsTurn,
            HeadTurn = _headTurn,
            LeftFootTurn = _leftFootTurn,
            RightFootTurn = _rightFootTurn,
            LeftFootRest = _leftFootRest,
            RightFootRest = _rightFootRest,
            LeftKneeSet = _leftKneeSet,
            RightKneeSet = _rightKneeSet,
        });
    }

    // the old measurements come back too, the body may still be easing back from the pose. a screen root swings to
    // the view once posing stops so the kept pose is turned back to face the way it did -xlinka
    private void TakeKept(Kept kept, Slot space)
    {
        floatQ swing = (space.GlobalRotation.Inverse * kept.RootTurn).Normalized;
        _startTorso = swing * kept.StartTorso;
        _hips = swing * kept.Hips;
        _hipsPut = _hips;
        _swing = (swing * kept.Swing * swing.Inverse).Normalized;
        _swingSet = true;
        _head = swing * kept.Head;
        _leftFoot = swing * kept.LeftFoot;
        _rightFoot = swing * kept.RightFoot;
        _leftFootForward = swing * kept.LeftFootForward;
        _rightFootForward = swing * kept.RightFootForward;
        _hipsTurn = (swing * kept.HipsTurn).Normalized;
        _headTurn = (swing * kept.HeadTurn).Normalized;
        _leftFootTurn = kept.LeftFootTurn;
        _rightFootTurn = kept.RightFootTurn;
        _leftFootRest = kept.LeftFootRest;
        _rightFootRest = kept.RightFootRest;
        _leftKneeOffset = kept.LeftKneeOffset;
        _rightKneeOffset = kept.RightKneeOffset;
        _leftKneeSet = kept.LeftKneeSet;
        _rightKneeSet = kept.RightKneeSet;
        _eyeOffset = kept.EyeOffset;
        _spineReach = kept.SpineReach;
        _legReach = kept.LegReach;
        _footRest = kept.FootRest;
        _lift = kept.Lift;
    }

    // SAVED POSES, in leg lengths round the floor under the view and turned to the way it looks, so a recall comes back
    // the same way round the user however far they turned or walked since. knee offsets ride the hips and foot turns the
    // shins, those need nothing -xlinka

    internal PoseMemory.Pose Capture()
    {
        float size = MathF.Max(Size, 1e-3f);
        var root = OwnRoot();
        float3 head = PosesHead.Value || root == null ? _head : HeadJoint(root.Slot);
        var (at, facing) = root != null ? ViewFloor(root.Slot) : (float3.Zero, floatQ.Identity);
        var back = facing.Inverse;
        return new PoseMemory.Pose
        {
            HeadPosed = PosesHead.Value,
            AroundView = true,
            Hips = back * (_hipsPut - at) / size,
            Head = back * (head - at) / size,
            LeftFoot = back * (_leftFoot - at) / size,
            RightFoot = back * (_rightFoot - at) / size,
            LeftKnee = _leftKneeOffset / size,
            RightKnee = _rightKneeOffset / size,
            LeftKneeSet = _leftKneeSet,
            RightKneeSet = _rightKneeSet,
            Swing = (back * _swing * facing).Normalized,
            HipsTurn = (back * _hipsTurn).Normalized,
            HeadTurn = (back * _headTurn).Normalized,
            LeftFootTurn = _leftFootTurn,
            RightFootTurn = _rightFootTurn,
        };
    }

    // a headset keeps its own head, the rest comes in at this bodys size and gets the floor and spine checks once -xlinka
    internal void Load(PoseMemory.Pose pose)
    {
        if (!_mine || !Active.Value || IsDestroyed || pose == null)
            return;
        float size = Size;
        var root = OwnRoot();
        var (at, facing) = pose.AroundView && root != null ? ViewFloor(root.Slot) : (float3.Zero, floatQ.Identity);
        float3 Place(float3 part) => at + facing * (part * size);
        _hips = Place(pose.Hips);
        _hipsPut = _hips;
        if (PosesHead.Value)
            _head = Place(pose.Head);
        _leftFoot = Place(pose.LeftFoot);
        _rightFoot = Place(pose.RightFoot);
        _leftKneeOffset = pose.LeftKnee * size;
        _rightKneeOffset = pose.RightKnee * size;
        _leftKneeSet = pose.LeftKneeSet;
        _rightKneeSet = pose.RightKneeSet;
        _swing = (facing * Unit(pose.Swing) * facing.Inverse).Normalized;
        _swingSet = true;
        _hipsTurn = (facing * Unit(pose.HipsTurn)).Normalized;
        _headTurn = (facing * Unit(pose.HeadTurn)).Normalized;
        _leftFootTurn = Unit(pose.LeftFootTurn);
        _rightFootTurn = Unit(pose.RightFootTurn);
        _lift = 0f;
        _settle = true;
    }

    // the floor point under the view and its heading about the up, in the roots space. looking straight down or up the
    // top of the head still points the way the user faces -xlinka
    private (float3 At, floatQ Facing) ViewFloor(Slot space)
    {
        var view = OwnRoot()?.HeadSlot;
        if (view == null || view.IsDestroyed)
            return (float3.Zero, floatQ.Identity);
        float3 at = space.GlobalPointToLocal(view.GlobalPosition);
        at.y = 0f;
        floatQ look = space.GlobalRotationToLocal(view.GlobalRotation);
        float3 ahead = look * float3.Backward;
        float3 top = look * float3.Up;
        float3 flat = new(ahead.x, 0f, ahead.z);
        if (flat.LengthSquared < 0.01f)
            flat = ahead.y < 0f ? new float3(top.x, 0f, top.z) : new float3(-top.x, 0f, -top.z);
        return (at, Frame(Level(flat), float3.Up));
    }

    // a part a real tracker already moves keeps its tracker -xlinka
    private bool HeldElsewhere(UserRoot root, BodyNode node)
        => root.GetRegisteredComponent<AvatarSocket>(s => !s.IsDestroyed && s.Node.Value == node && !Ours(s)) != null;

    private static Part PartOf(BodyNode node) => node switch
    {
        BodyNode.Hips => Part.Hips,
        BodyNode.LeftFoot => Part.LeftFoot,
        BodyNode.RightFoot => Part.RightFoot,
        BodyNode.LeftLowerLeg => Part.LeftKnee,
        BodyNode.RightLowerLeg => Part.RightKnee,
        _ => Part.Head,
    };

    private Slot? Bone(BodyNode node) => _rig is { IsDestroyed: false } rig ? rig.TryGetBone(node) : null;

    private static float3 Local(Slot space, Slot? slot, float3 fallback)
        => slot != null && !slot.IsDestroyed ? space.GlobalPointToLocal(slot.GlobalPosition) : fallback;

    private bool StillPosing(UserRoot? root)
    {
        if (root == null || !root.IsLocalUserRoot || !Active.Value)
            return false;
        if (_ik == null || _ik.IsDestroyed || !_ik.IsEquipped || !ReferenceEquals(PoseMode.WornIK(root), _ik))
            return false;
        if (_input?.IsMovementSuppressedBy<Seat>() == true)
            return false;
        return (Engine.Current?.InputInterface?.IsVRActive == true) == _headset;
    }

    private void Steer(float delta)
    {
        var root = OwnRoot();
        if (!StillPosing(root))
        {
            End();
            return;
        }
        var space = root!.Slot;
        EnsureHandles(space);
        Array.Clear(_moved);
        // a headset head pulls the hips fresh each frame from where they were put, never for good -xlinka
        if (!PosesHead.Value)
            _hips = _hipsPut;
        bool settle = _settle;
        _settle = false;
        if (settle)
            Array.Fill(_moved, true);

        bool deliberate = TurningHeld();
        for (int i = 0; i < PartCount; i++)
        {
            var handle = _handles[i];
            if (handle == null || handle.Slot.IsDestroyed)
                continue;
            handle.PoleHeld = !handle.Grab.IsGrabbed && handle.PoleGrab is { IsDestroyed: false, IsGrabbed: true }
                && handle.Pole is { IsDestroyed: false };
            handle.Held = handle.Grab.IsGrabbed || handle.PoleHeld;
            if (!handle.PoleHeld)
                handle.Gripped = false;
            if (!handle.Held)
                continue;
            float3 at = handle.PoleHeld ? PoleCarry(handle, space, deliberate, delta) : space.GlobalPointToLocal(handle.Slot.GlobalPosition);
            switch (handle.Part)
            {
                case Part.Hips: _hips = at; break;
                case Part.Head: _head = at - _headFinal * float3.Up * (HeadLift * Size); break;
                case Part.LeftFoot: _leftFoot = at; break;
                case Part.RightFoot: _rightFoot = at; break;
                case Part.LeftKnee: _leftKnee = at; break;
                case Part.RightKnee: _rightKnee = at; break;
            }
            _moved[i] = true;
        }

        // floor first so the spine pulls along from where the hips really stop, then again for what that pulled -xlinka
        RestOnFloor(space);
        if (settle)
            _hipsPut = _hips;
        KeepSpine(space);
        RestOnFloor(space);
        if (PosesHead.Value || Held(Part.Hips))
            _hipsPut = _hips;
        LiftSpine(space);
        Resolve(root);

        // a held ball turns its part only when turning is meant, a headset hand or the turn key on a screen. a plain
        // carry swings with the view and would twist the body every time you look round -xlinka
        if (deliberate)
        {
            bool turned = false;
            for (int i = 0; i < PartCount; i++)
            {
                var handle = _handles[i];
                if (handle is not { Held: true } || handle.Slot.IsDestroyed)
                    continue;
                floatQ turn = handle.PoleHeld ? PoleTurn(handle) : space.GlobalRotationToLocal(handle.Slot.GlobalRotation);
                switch (handle.Part)
                {
                    case Part.Hips: _hipsTurn = (_swing.Inverse * turn).Normalized; turned = true; break;
                    case Part.Head: _headTurn = (_swing.Inverse * turn).Normalized; turned = true; break;
                    case Part.LeftFoot: _leftFootTurn = (ShinFrame(true).Inverse * turn).Normalized; turned = true; break;
                    case Part.RightFoot: _rightFootTurn = (ShinFrame(false).Inverse * turn).Normalized; turned = true; break;
                }
            }
            if (turned)
                Resolve(root);
        }

        for (int side = 0; side < 2; side++)
        {
            var handle = _handles[side == 0 ? (int)Part.LeftKnee : (int)Part.RightKnee];
            if (handle is not { Held: true })
                continue;
            float3 goal = side == 0 ? _leftKnee : _rightKnee;
            float3 offset = _hipsFinal.Inverse * (goal - _hips);
            if (side == 0) { _leftKneeOffset = offset; _leftKneeSet = true; }
            else { _rightKneeOffset = offset; _rightKneeSet = true; }
        }
        Resolve(root);
        Publish(false);
        PlaceHandles(root);
        NoteHeadAway(root);
    }

    // ball and rest sizes follow the avatar, a 0.9 m leg is 1 -xlinka
    private float Size => _legReach / 0.9f;

    private static bool TurningHeld()
    {
        var input = Engine.Current?.InputInterface;
        if (input == null)
            return false;
        if (input.IsVRActive)
            return true;
        var actions = input.Actions;
        return actions != null && (actions.Interaction(Chirality.Right).HoldFreeze.Held || actions.Interaction(Chirality.Left).HoldFreeze.Held);
    }

    private bool Held(Part part) => _handles[(int)part] is { Held: true };

    // the spine never stretches or folds flat, the part not in a hand gives way. a headset is the head so the hips
    // give -xlinka
    private void KeepSpine(Slot space)
    {
        _pull = 0f;
        float3 headPoint = HeadJoint(space);
        float3 span = headPoint - _hips;
        float length = span.Length;
        float most = _spineReach;
        // a headset starts at the standing reach, so standing tall or a nod would drag the hips straight off the
        // pose. the head goes a little past first and the back takes it up -xlinka
        bool slack = !PosesHead.Value && !Held(Part.Hips);
        if (slack)
            most *= 1f + HeadSlack;
        float least = _spineReach * SpineFold;
        if (length <= most && length >= least)
            return;
        float3 dir = length > 1e-6f ? span / length : _swing * _startTorso;
        float want = System.Math.Clamp(length, least, most);
        // further out the body follows the head, a headset laid on the floor lays it down. eased in so the hips never
        // snap round, and the leash takes in the slack as it goes -xlinka
        if (slack && length > most)
        {
            _pull = System.Math.Clamp((length - most) / (PullEase * _spineReach), 0f, 1f);
            want = most + (_spineReach - most) * _pull;
        }
        if (PosesHead.Value && !Held(Part.Head))
        {
            _head = _hips + dir * want;
            _moved[(int)Part.Head] = true;
        }
        else
        {
            _hips = headPoint - dir * want;
            _moved[(int)Part.Hips] = true;
        }
    }

    private float3 ViewPoint(Slot space)
    {
        var view = OwnRoot()?.HeadSlot;
        return view != null && !view.IsDestroyed ? space.GlobalPointToLocal(view.GlobalPosition) : _head;
    }

    private float3 HeadJoint(Slot space)
    {
        if (PosesHead.Value)
            return _head;
        var view = OwnRoot()?.HeadSlot;
        if (view == null || view.IsDestroyed)
            return _head;
        return space.GlobalPointToLocal(view.GlobalPosition) - space.GlobalRotationToLocal(view.GlobalRotation) * _eyeOffset;
    }

    private float3 Eyes => _head + _headFinal * _eyeOffset;

    // a part pushed into the floor rests on it. over a drop nothing is found and it hangs free, legs off a ledge -xlinka
    private void RestOnFloor(Slot space)
    {
        if (_moved[(int)Part.Hips])
            _hips = OnFloor(space, _hips, HipsRest * Size);
        if (_moved[(int)Part.Head] && PosesHead.Value)
            _head = OnFloor(space, _head, HeadRest * Size);
        if (_moved[(int)Part.LeftFoot])
            _leftFoot = OnFloor(space, _leftFoot, _footRest);
        if (_moved[(int)Part.RightFoot])
            _rightFoot = OnFloor(space, _rightFoot, _footRest);
    }

    private float3 OnFloor(Slot space, float3 local, float rest)
    {
        float scale = MathF.Max(MathF.Abs(space.GlobalScale.y), 1e-4f);
        float3 at = space.LocalPointToGlobal(local);
        if (!FloorUnder(space, at, out float floor))
            return local;
        float lowest = floor + rest * scale;
        if (at.y >= lowest)
            return local;
        at.y = lowest;
        return space.GlobalPointToLocal(at);
    }

    private bool FloorUnder(Slot space, float3 at, out float floor)
    {
        floor = 0f;
        var world = World;
        if (world?.Physics == null)
            return false;
        float reach = FloorProbe * Size * MathF.Max(MathF.Abs(space.GlobalScale.y), 1e-4f);
        _floorExclude.Clear();
        _floorExclude.Add(space);
        var hit = world.Physics.Raycast(at + float3.Up * reach, new float3(0f, -1f, 0f), _floorExclude, reach * 2f);
        if (!hit.HasValue)
            return false;
        floor = hit.Value.Point.y;
        return true;
    }

    // a standing back has a curve and laid flat the chest dips under the hips and head, so the solved spine lifts the
    // whole body clear of the floor. output only, the balls stay where they were put -xlinka
    private void LiftSpine(Slot space)
    {
        float scale = MathF.Max(MathF.Abs(space.GlobalScale.y), 1e-4f);
        if (!FloorUnder(space, space.LocalPointToGlobal(_hips + Lift), out float floor))
        {
            _lift = 0f;
            return;
        }
        float lowest = float.MaxValue;
        foreach (var node in SpineNodes)
        {
            if (Bone(node) is { IsDestroyed: false } bone)
                lowest = MathF.Min(lowest, bone.GlobalPosition.y);
        }
        if (lowest == float.MaxValue)
            return;
        float missing = (floor + SpineRest * Size * scale - lowest) / scale;
        if (missing > 0.002f)
            _lift = MathF.Min(_lift + missing, MostLift * Size);
        else if (missing < -0.02f)
            _lift = MathF.Max(0f, _lift + missing + 0.02f);
    }

    private float3 Lift => new(0f, _lift, 0f);

    // hips and head lean with the line between them, swung off the line they stood on. knees point the way the hips
    // face unless one was put somewhere. feet keep the turn they had to the shin, so a leg laid flat points its toes
    // up and a kneel tucks them under -xlinka
    private void Resolve(UserRoot root)
    {
        // a headset head is read for the lean only while the hips ball is in hand, looking round never swings the
        // hips and the knees and feet built on them -xlinka
        if (PosesHead.Value || Held(Part.Hips) || !_swingSet)
        {
            float3 torso = HeadJoint(root.Slot) - _hips;
            _swing = torso.LengthSquared > 1e-8f
                ? FabrikSolver.FromToRotation(_startTorso, torso.Normalized, _hipsTurn * float3.Right)
                : floatQ.Identity;
            _swingSet = true;
        }
        floatQ swing = _swing;
        if (_pull > 0f)
        {
            float3 line = HeadJoint(root.Slot) - _hips;
            if (line.LengthSquared > 1e-8f)
                swing = floatQ.Slerp(_swing, FabrikSolver.FromToRotation(_startTorso, line.Normalized, _hipsTurn * float3.Right), _pull).Normalized;
        }
        _hipsFinal = (swing * _hipsTurn).Normalized;
        _headFinal = (swing * _headTurn).Normalized;

        float3 forward = _hipsFinal * float3.Backward;
        if (!Held(Part.LeftKnee))
            _leftKnee = KneeGoal(_leftFoot, _leftKneeSet, _leftKneeOffset, forward);
        if (!Held(Part.RightKnee))
            _rightKnee = KneeGoal(_rightFoot, _rightKneeSet, _rightKneeOffset, forward);
        _leftFootFinal = (ShinFrame(true) * _leftFootTurn).Normalized;
        _rightFootFinal = (ShinFrame(false) * _rightFootTurn).Normalized;
    }

    private float3 KneeGoal(float3 foot, bool set, float3 offset, float3 forward)
        => set ? _hips + _hipsFinal * offset : (_hips + foot) * 0.5f + forward * (_legReach * 0.5f);

    private floatQ ShinFrame(bool left)
    {
        floatQ rest = left ? _leftFootRest : _rightFootRest;
        return (ShinRule(left, _hipsFinal) * rest).Normalized;
    }

    // foot frame off the shin as solved, sole across it, toes the way the hips face. a shin already pointing that way
    // tips the toes down the body instead -xlinka
    private floatQ ShinRule(bool left, floatQ hips)
    {
        ref float3 last = ref (left ? ref _leftFootForward : ref _rightFootForward);
        var space = OwnRoot()?.Slot;
        var knee = Bone(left ? BodyNode.LeftLowerLeg : BodyNode.RightLowerLeg);
        var foot = Bone(left ? BodyNode.LeftFoot : BodyNode.RightFoot);
        float3 shin = space != null && knee != null && foot != null && !knee.IsDestroyed && !foot.IsDestroyed
            ? space.GlobalPointToLocal(foot.GlobalPosition) - space.GlobalPointToLocal(knee.GlobalPosition)
            : new float3(0f, -1f, 0f);
        if (shin.LengthSquared < 1e-10f)
            shin = new float3(0f, -1f, 0f);
        float3 up = -shin.Normalized;
        float3 lean = hips * float3.Backward - hips * float3.Up * 0.25f;
        float3 toes = lean - up * float3.Dot(lean, up);
        if (toes.LengthSquared > 1e-8f)
            last = toes.Normalized;
        return Frame(last, up);
    }

    // the shin rule read on the standing body against the foot as it stood, a leg that never stood straight up keeps
    // its own angle -xlinka
    private floatQ FootRestOffset(bool left)
    {
        floatQ standing = Frame(Level(_hipsTurn * float3.Backward), float3.Up);
        return (ShinRule(left, _hipsTurn).Inverse * standing).Normalized;
    }

    private static float3 Level(float3 forward)
    {
        forward.y = 0f;
        return forward.LengthSquared > 1e-8f ? forward.Normalized : float3.Backward;
    }

    // -Z along forward, +Y turned toward up -xlinka
    private static floatQ Frame(float3 forward, float3 up)
    {
        forward = forward.LengthSquared > 1e-8f ? forward.Normalized : float3.Backward;
        floatQ along = FabrikSolver.FromToRotation(float3.Backward, forward);
        float3 current = along * float3.Up;
        float3 wanted = up - forward * float3.Dot(up, forward);
        if (wanted.LengthSquared < 1e-8f)
            return along.Normalized;
        return (FabrikSolver.FromToRotation(current, wanted.Normalized, forward) * along).Normalized;
    }

    private void Publish(bool force)
    {
        // the free look key turns a posed screen head about its own axes, so the others see where it looks -xlinka
        floatQ head = _headFinal;
        if (PosesHead.Value && OwnRoot()?.Slot.GetComponent<LocomotionController>() is { } look
            && (look.FreeLookYaw != 0f || look.FreeLookPitch != 0f))
        {
            float nod = System.Math.Clamp(look.FreeLookPitch, -DesktopHeadSimulation.HeadPitchLimit, DesktopHeadSimulation.HeadPitchLimit);
            head = (head * floatQ.Euler(look.FreeLookYaw, nod, 0f)).Normalized;
        }
        Put(HipsPosition, _hips + Lift, force);
        Put(HipsRotation, _hipsFinal, force);
        Put(HeadPosition, PosesHead.Value ? _head + head * _eyeOffset + Lift : _head, force);
        Put(HeadRotation, head, force);
        Put(LeftFootPosition, _leftFoot, force);
        Put(LeftFootRotation, _leftFootFinal, force);
        Put(RightFootPosition, _rightFoot, force);
        Put(RightFootRotation, _rightFootFinal, force);
        Put(LeftKneePosition, _leftKnee, force);
        Put(RightKneePosition, _rightKnee, force);
    }

    private static void Put(Sync<float3> field, float3 value, bool force)
    {
        if (force || (field.Value - value).LengthSquared > 1e-8f)
            field.Value = value;
    }

    private static void Put(Sync<floatQ> field, floatQ value, bool force)
    {
        float dot = MathF.Abs(floatQ.Dot(field.Value, value));
        if (force || 1f - dot > 1e-7f)
            field.Value = value;
    }

    // BALLS, wearer only -xlinka

    private void EnsureHandles(Slot space)
    {
        if (_handleRoot == null || _handleRoot.IsDestroyed)
        {
            // off the users root, the beam passes through everything on its own body -xlinka
            _handleRoot = World!.RootSlot.AddLocalSlot("Pose Balls");
            _handleRoot.Persistent.Value = false;
            Array.Clear(_handles);
        }
        for (int i = 0; i < PartCount; i++)
        {
            if (!_owned[i] || (_handles[i] != null && !_handles[i]!.Slot.IsDestroyed))
                continue;
            if (_handles[i]?.Pole is { IsDestroyed: false } stale)
                stale.Destroy();
            _handles[i] = MakeHandle((Part)i);
        }
        // a grabbed handle is parented to the hand, so hiding the root only catches it once its let go
        if (_handleRoot.ActiveSelf.Value == _ballsHidden)
            _handleRoot.ActiveSelf.Value = !_ballsHidden;
    }

    private Handle MakeHandle(Part part)
    {
        var slot = _handleRoot!.AddSlot(part.ToString());
        slot.Persistent.Value = false;
        float radius = part switch
        {
            Part.Hips => 0.065f,
            Part.Head => 0.06f,
            Part.LeftFoot or Part.RightFoot => 0.05f,
            _ => 0.04f,
        };

        var mesh = slot.AttachComponent<LumoraMeshes.SphereMesh>();
        mesh.Radius.Value = radius;
        mesh.Segments.Value = 16;
        mesh.Rings.Value = 12;
        var renderer = slot.AttachComponent<MeshRenderer>();
        renderer.Mesh.Target = mesh;
        renderer.ShadowCastMode.Value = ShadowCastMode.Off;
        var material = slot.AttachComponent<UnlitOverlayMaterial>();
        material.UseVertexColor.Value = false;
        material.BlendMode.Value = BlendMode.Alpha;
        renderer.Material.Target = material;

        // an arrow out of the ball the way the part faces, on a knee the way it bends -xlinka
        var facing = slot.AddSlot("Facing");
        facing.Persistent.Value = false;
        facing.LocalRotation.Value = FabrikSolver.FromToRotation(float3.Up, float3.Backward);
        var arrow = facing.AttachComponent<LumoraMeshes.ArrowMesh>();
        arrow.ShaftRadius.Value = radius * 0.13f;
        arrow.ShaftLength.Value = radius + 0.045f;
        arrow.TipRadius.Value = radius * 0.4f;
        arrow.TipLength.Value = 0.035f;
        arrow.Segments.Value = 10;
        var pointer = facing.AttachComponent<MeshRenderer>();
        pointer.Mesh.Target = arrow;
        pointer.ShadowCastMode.Value = ShadowCastMode.Off;
        pointer.Material.Target = material;

        // a trigger so nothing bumps it, a grab still finds it through the grabbable on it -xlinka
        var collider = slot.AttachComponent<SphereCollider>();
        collider.Radius.Value = radius * 1.3f;
        collider.Type.Value = ColliderType.Trigger;
        var grab = slot.AttachComponent<Grabbable>();
        grab.Scalable.Value = false;
        grab.KeepMomentum.Value = false;
        grab.GrabPriority.Value = 8;
        grab.InteractionPriority.Value = 8;

        var handle = new Handle { Part = part, Slot = slot, Grab = grab, Material = material };
        if (part is Part.Hips or Part.LeftFoot or Part.RightFoot)
            MakePole(handle, radius, material);
        Paint(handle, false);
        return handle;
    }

    // root units at a 0.9 m leg. a standing foot's knob comes to the thigh and the hips' to the chest, reached
    // without bending down -xlinka
    private const float FootPole = 0.75f;
    private const float HipsPole = 0.45f;
    private const float KnobRadius = 0.028f;

    // straight up off the ball whatever way the part faces. only the knob takes a hand, the shaft past a knee ball
    // never steals its grab -xlinka
    private void MakePole(Handle handle, float radius, UnlitOverlayMaterial material)
    {
        float length = handle.Part == Part.Hips ? HipsPole : FootPole;
        var pole = _handleRoot!.AddSlot(handle.Part + " Pole");
        pole.Persistent.Value = false;

        var shaft = pole.AddSlot("Shaft");
        shaft.Persistent.Value = false;
        shaft.LocalPosition.Value = new float3(0f, radius + length * 0.5f, 0f);
        var rod = shaft.AttachComponent<LumoraMeshes.CylinderMesh>();
        rod.Radius.Value = 0.006f;
        rod.Height.Value = length;
        rod.Segments.Value = 8;
        var rodRenderer = shaft.AttachComponent<MeshRenderer>();
        rodRenderer.Mesh.Target = rod;
        rodRenderer.ShadowCastMode.Value = ShadowCastMode.Off;
        rodRenderer.Material.Target = material;

        var knob = pole.AddSlot("Knob");
        knob.Persistent.Value = false;
        knob.LocalPosition.Value = new float3(0f, radius + length, 0f);
        var bead = knob.AttachComponent<LumoraMeshes.SphereMesh>();
        bead.Radius.Value = KnobRadius;
        bead.Segments.Value = 12;
        bead.Rings.Value = 8;
        var knobRenderer = knob.AttachComponent<MeshRenderer>();
        knobRenderer.Mesh.Target = bead;
        knobRenderer.ShadowCastMode.Value = ShadowCastMode.Off;
        knobRenderer.Material.Target = material;
        var collider = knob.AttachComponent<SphereCollider>();
        collider.Radius.Value = KnobRadius * 1.6f;
        collider.Type.Value = ColliderType.Trigger;

        var grab = pole.AttachComponent<Grabbable>();
        grab.Scalable.Value = false;
        grab.KeepMomentum.Value = false;
        grab.GrabPriority.Value = 8;
        grab.InteractionPriority.Value = 8;
        handle.Pole = pole;
        handle.PoleGrab = grab;
    }

    // where the hand on a pole puts its ball. a turning hand swings the ball round the knob like the far end of a stick
    // only when turning is meant, a screen carry swings with the view and would sweep the part round every look. the
    // grip is read again when that changes so the ball never jumps -xlinka
    private float3 PoleCarry(Handle handle, Slot space, bool lever, float delta)
    {
        var hold = handle.Pole!.Parent ?? handle.Pole;
        float3 hand = space.GlobalPointToLocal(hold.GlobalPosition);
        floatQ turn = space.GlobalRotationToLocal(hold.GlobalRotation);
        if (!handle.Gripped || handle.Lever != lever)
        {
            handle.Gripped = true;
            handle.Lever = lever;
            handle.Grip = PartAt(handle.Part) - hand;
            handle.GripTurn = turn;
            handle.PartTurn = PartFinal(handle.Part);
            handle.PoleGripTurn = space.GlobalRotationToLocal(handle.Pole.GlobalRotation);
            handle.Carried = handle.Raw = floatQ.Identity;
            handle.Spin = float3.Zero;
        }
        if (!lever)
            return hand + handle.Grip;
        Ease(handle, (turn * handle.GripTurn.Inverse).Normalized, delta);
        return hand + handle.Carried * handle.Grip;
    }

    // the part turns with the eased hand from how both stood at the grip, the pole and its part are one stick -xlinka
    private static floatQ PoleTurn(Handle handle) => (handle.Carried * handle.PartTurn).Normalized;

    // POLE EASING. a long pole turns a small wrist wobble into a big swing at the far end, so the turn it carries is
    // eased by how fast the hand turns: held still, a shake mostly stays in the hand, a meant turn opens the ease right
    // up and lands a few frames after the hand stops. the hand's place is never eased and the ball stays on the end of
    // the eased stick, which the pole in the hand shows -xlinka
    private const float PoleEaseHz = 1f;
    private const float PoleEasePerTurn = 4f;
    private const float PoleSpinHz = 1f;

    private static void Ease(Handle handle, floatQ raw, float delta)
    {
        float dt = System.Math.Clamp(delta, 1e-4f, 0.1f);
        if (floatQ.Dot(raw, handle.Raw) < 0f)
            raw = new floatQ(-raw.x, -raw.y, -raw.z, -raw.w);
        float3 spin = Spin((raw * handle.Raw.Inverse).Normalized) / dt;
        handle.Raw = raw;
        handle.Spin += (spin - handle.Spin) * Follow(PoleSpinHz, dt);
        float hz = PoleEaseHz + PoleEasePerTurn * handle.Spin.Length;
        handle.Carried = floatQ.Slerp(handle.Carried, raw, Follow(hz, dt)).Normalized;
    }

    // the share of the way a follow at that many hertz closes in one frame
    private static float Follow(float hz, float dt) => dt / (dt + 1f / (2f * MathF.PI * hz));

    // a turn as its axis times its angle in radians
    private static float3 Spin(floatQ turn)
    {
        if (turn.w < 0f)
            turn = new floatQ(-turn.x, -turn.y, -turn.z, -turn.w);
        var axis = new float3(turn.x, turn.y, turn.z);
        float sine = axis.Length;
        if (sine < 1e-7f)
            return axis * 2f;
        return axis * (2f * MathF.Atan2(sine, turn.w) / sine);
    }

    // the pole in a turning hand shows the eased stick, pivoting on the hand, so its end is where the ball goes -xlinka
    private static void ShowEasedPole(Handle handle, Slot space)
    {
        if (!handle.PoleHeld || !handle.Lever || !handle.Gripped || handle.Pole is not { IsDestroyed: false } pole || pole.Parent is not { } hold)
            return;
        float3 hand = space.GlobalPointToLocal(hold.GlobalPosition);
        float3 end = space.LocalPointToGlobal(hand + handle.Carried * handle.Grip);
        if (float3.DistanceSquared(pole.GlobalPosition, end) > 1e-10f)
            pole.GlobalPosition = end;
        pole.GlobalRotation = space.LocalRotationToGlobal((handle.Carried * handle.PoleGripTurn).Normalized);
    }

    private float3 PartAt(Part part) => part switch
    {
        Part.Hips => _hips,
        Part.LeftFoot => _leftFoot,
        Part.RightFoot => _rightFoot,
        _ => _head,
    };

    private floatQ PartFinal(Part part) => part switch
    {
        Part.Hips => _hipsFinal,
        Part.LeftFoot => _leftFootFinal,
        Part.RightFoot => _rightFootFinal,
        _ => _headFinal,
    };

    private void PlaceHandles(UserRoot root)
    {
        var space = root.Slot;
        float scale = MathF.Max(MathF.Abs(space.GlobalScale.y), 1e-4f) * Size;
        var size = new float3(scale, scale, scale);
        for (int i = 0; i < PartCount; i++)
        {
            var handle = _handles[i];
            if (handle == null || handle.Slot.IsDestroyed)
                continue;
            Paint(handle, handle.Held);
            floatQ turn = handle.Part switch
            {
                Part.Hips => _hipsFinal,
                Part.Head => _headFinal,
                Part.LeftFoot => _leftFootFinal,
                Part.RightFoot => _rightFootFinal,
                Part.LeftKnee => KneeTurn(space, true),
                _ => KneeTurn(space, false),
            };
            if (handle.Grab.IsGrabbed)
            {
                // the turn stays the parts own between frames so only a meant turn reaches it -xlinka
                handle.Slot.GlobalRotation = space.LocalRotationToGlobal(turn);
                PlacePole(handle, space, space.GlobalPointToLocal(handle.Slot.GlobalPosition), size);
                continue;
            }
            float3 at = handle.Part switch
            {
                Part.Hips => _hips,
                Part.Head => _head + _headFinal * float3.Up * (HeadLift * Size),
                Part.LeftFoot => _leftFoot,
                Part.RightFoot => _rightFoot,
                Part.LeftKnee => KneeBall(space, true),
                _ => KneeBall(space, false),
            };
            float3 global = space.LocalPointToGlobal(at);
            if (float3.DistanceSquared(handle.Slot.GlobalPosition, global) > 1e-10f)
                handle.Slot.GlobalPosition = global;
            handle.Slot.GlobalRotation = space.LocalRotationToGlobal(turn);
            if ((handle.Slot.LocalScale.Value - size).LengthSquared > 1e-10f)
                handle.Slot.LocalScale.Value = size;
            PlacePole(handle, space, at, size);
        }
    }

    // a pole in a hand stays there, its ball follows it -xlinka
    private static void PlacePole(Handle handle, Slot space, float3 at, in float3 size)
    {
        if (handle.PoleHeld)
            ShowEasedPole(handle, space);
        if (handle.Pole is not { IsDestroyed: false } pole || handle.PoleHeld)
            return;
        float3 global = space.LocalPointToGlobal(at);
        if (float3.DistanceSquared(pole.GlobalPosition, global) > 1e-10f)
            pole.GlobalPosition = global;
        pole.GlobalRotation = space.GlobalRotation;
        if ((pole.LocalScale.Value - size).LengthSquared > 1e-10f)
            pole.LocalScale.Value = size;
    }

    // the knee ball sits on the knee, where it bends toward is the goal -xlinka
    private float3 KneeBall(Slot space, bool left)
    {
        var knee = Bone(left ? BodyNode.LeftLowerLeg : BodyNode.RightLowerLeg);
        return knee != null && !knee.IsDestroyed ? space.GlobalPointToLocal(knee.GlobalPosition) : left ? _leftKnee : _rightKnee;
    }

    // from the knee toward its goal, a held ball is the goal so it still points off the knee -xlinka
    private floatQ KneeTurn(Slot space, bool left)
    {
        float3 toward = (left ? _leftKnee : _rightKnee) - KneeBall(space, left);
        return toward.LengthSquared > 1e-8f ? Frame(toward, _hipsFinal * float3.Up) : _hipsFinal;
    }

    private static void Paint(Handle handle, bool held)
    {
        colorHDR fill = handle.Part switch
        {
            Part.LeftFoot or Part.LeftKnee => new colorHDR(0.25f, 0.7f, 1f, 1f),
            Part.RightFoot or Part.RightKnee => new colorHDR(1f, 0.45f, 0.3f, 1f),
            _ => new colorHDR(0.6f, 0.85f, 0.55f, 1f),
        };
        var shown = held ? fill : new colorHDR(fill.r * 0.8f, fill.g * 0.8f, fill.b * 0.8f, 0.7f);
        if (handle.Shown == shown || handle.Material.IsDestroyed)
            return;
        handle.Shown = shown;
        handle.Material.BaseColor.Value = shown;
        handle.Material.HiddenColor.Value = new colorHDR(shown.r, shown.g, shown.b, shown.a * 0.45f);
    }

    private void NoteHeadAway(UserRoot root)
    {
        bool away = false;
        if (PosesHead.Value && World?.Focus == World.WorldFocus.Focused)
            away = (ViewPoint(root.Slot) - Eyes - Lift).Length > HeadAwayFromView;
        if (away)
            _headAwayFrom = this;
        else if (ReferenceEquals(_headAwayFrom, this))
            _headAwayFrom = null;
    }

    public override void OnDestroy()
    {
        LiftFilters();
        if (_mine)
        {
            _mine = false;
            _input?.SetTurnHeld(this, false);
            if (World != null && Posing.TryGetValue(World, out var posing) && ReferenceEquals(posing, this))
                Posing.TryRemove(World, out _);
            if (ReferenceEquals(_headAwayFrom, this))
                _headAwayFrom = null;
            // one still in a hand hangs off that hand, not off the balls root -xlinka
            foreach (var handle in _handles)
            {
                if (handle?.Pole is { IsDestroyed: false } pole)
                    pole.Destroy();
                if (handle?.Slot is { IsDestroyed: false } ball)
                    ball.Destroy();
            }
            if (_handleRoot is { IsDestroyed: false } balls)
                balls.Destroy();
            _handleRoot = null;
        }
        base.OnDestroy();
    }
}
