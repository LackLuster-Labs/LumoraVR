// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using Lumora.Core;
using Lumora.Core.Components.Avatar;
using Lumora.Core.Components.Interaction;
using Lumora.Core.Input;
using Lumora.Core.Math;
using Lumora.Warden;
using Lumora.Script;

namespace Lumora.Core.Components;

// simulation is LOCAL per peer AFTER the IK solve, only the grab replicates
// writes silent swings plus lengths on a stretching chain, never scale, so skinning stays scale safe -xlinka
[ComponentCategory("Physics/Dynamic Bones")]
[DefaultUpdateOrder(2000)]
public class SpringChain : Component, IGrabbable, IPermissionGrabSurface, IGrabHolderSurface
{
    // descendants become the chain when Bones is empty
    public readonly SyncRef<Slot> Root;

    // depth-first, root first. empty = auto-build from Root
    public readonly SyncRefList<Slot> Bones;

    // 0..1, how rigidly base motion carries the chain, 1 = no world-space lag
    public readonly Sync<float> Inertia;

    // the whip when the base moves fast
    [OldName("InertiaForce")]
    public readonly Sync<float> InertiaPull;

    public readonly Sync<float> Damping;

    // spring pull toward the rest pose
    public readonly Sync<float> Elasticity;

    // 0..1 hard limit on deviation from the rest pose, 1 = rigid
    public readonly Sync<float> Stiffness;

    // virtual end particle on leaf bones so the last real bone swings too
    [OldName("SimulateTerminalBones")]
    public readonly Sync<bool> SimulateTips;

    // per-particle collision radius, scaled by the avatar
    [Quantity(typeof(DistanceKind))]
    [OldName("BaseBoneRadius")]
    public readonly Sync<float> BoneRadius;

    [Quantity(typeof(AccelerationKind))]
    public readonly Sync<float3> Gravity;

    // constant force in the frame of the chain roots parent slot, wind or tail curl
    // scales with that slot like the bones so a scaled chain sways the same
    [OldName("LocalForce")]
    public readonly Sync<float3> SelfForce;

    [OldName("GlobalStretch")]
    public readonly Sync<float> StretchScale;

    // share of rest length, 1 = reaches twice its length. shorter limit 0..1, StretchMotion 0..1
    // both limits at zero and the chain only turns bones
    public readonly Sync<float> MaxStretch;
    public readonly Sync<float> MaxSquish;
    public readonly Sync<float> StretchMotion;

    // root bone swings toward its one child like the rest
    // off = root keeps the skeletons pose and only the bones below move, for a root several chains share like a head
    // with both ears
    public readonly Sync<bool> SwingRoot;

    // chain moves with the body not through the world. damping works on motion relative to the rest pose
    // Inertia = how much of the bodys acceleration and turning the bones ride, steady walking carries the chain and
    // changes in motion swing it
    public readonly Sync<bool> RelativeMotion;

    // 0..1 lean of each bones rest direction toward the ground, 1 = straight down, negative leans up
    // share of the angle not a force so it doesnt depend on spring stiffness
    public readonly Sync<float> Sag;

    // 0..1, how much sag is removed while a bone sits in its rest direction
    public readonly Sync<float> SagFalloff;

    // degrees each bone turns from the one before at rest, the chain rolls up like a tail or a curl of hair. drive it
    // and the chain curls and uncurls. about CurlAxis in the root bones own frame, CurlCurve shares it out along the
    // chain - xlinka
    [Quantity(typeof(AngleKind), "°", Stored = "deg")]
    public readonly Sync<float> Curl;
    public readonly Sync<float3> CurlAxis;

    // max turn from the rest direction under the parent, degrees
    public readonly Sync<SpringChainLimit> Limit;
    [Quantity(typeof(AngleKind), "°", Stored = "deg")]
    public readonly Sync<float> LimitAngle;

    // polar limit's second axis, degrees
    [Quantity(typeof(AngleKind), "°", Stored = "deg")]
    public readonly Sync<float> LimitAngleSide;

    // rotates the limit off each bone's rest direction, in the bone's own frame
    public readonly Sync<floatQ> LimitRotation;

    // leaf's virtual end in leaf space, zero extends the leaf along itself
    [Quantity(typeof(DistanceKind))]
    public readonly Sync<float3> EndOffset;

    // bones a driver holds follow even when this is off
    public readonly Sync<bool> FollowAnimation;

    // curves along the chain, points of (0 root .. 1 deepest end, multiplier), linear between, empty = 1 throughout
    // GravityCurve scales Gravity, SelfForce and Sag
    public readonly SyncFieldList<float2> ElasticityCurve;
    public readonly SyncFieldList<float2> DampingCurve;
    public readonly SyncFieldList<float2> StiffnessCurve;
    public readonly SyncFieldList<float2> GravityCurve;
    public readonly SyncFieldList<float2> InertiaCurve;
    public readonly SyncFieldList<float2> RadiusCurve;
    public readonly SyncFieldList<float2> LimitCurve;
    public readonly SyncFieldList<float2> StretchCurve;
    public readonly SyncFieldList<float2> SquishCurve;
    public readonly SyncFieldList<float2> StretchMotionCurve;
    public readonly SyncFieldList<float2> CurlCurve;
    // the polar limit's side angle along the chain on its own, empty = it follows LimitCurve
    public readonly SyncFieldList<float2> LimitSideCurve;
    // share of LimitRotation's turn along the chain, a limit that leans out more toward the tip
    public readonly SyncFieldList<float2> LimitRotationCurve;

    [OldName("StaticColliders")]
    public readonly SyncRefList<ISpringCollider> Colliders;

    // metres from the local users head past which the chain stops simulating, 0 = never pauses
    // from the head not the camera node, the renderers visibility range uses the head too, same as particles
    [Quantity(typeof(DistanceKind))]
    public readonly Sync<float> MaxViewDistance;

    // OTHER users' heads and hands, see SpringPlayerColliders
    public readonly Sync<bool> CollideWithPlayers;

    [OldName("CollideWithOwnBody")]
    public readonly Sync<bool> HitsOwnBody;

    // wearers own hands push the chain, the head never does
    // so a hand can reach its own tail without the head sphere shoving the ears about
    public readonly Sync<bool> CollideWithOwnHands;

    // with RelativeMotion Inertia only applies to the bodys travel through the world, walking turning or being
    // carried
    // the bodys own motion like animation IK or a head turn swings the bones in full
    public readonly Sync<bool> InertiaTravelOnly;

    public readonly Sync<SpringChainFork> RootFork;

    public readonly Sync<bool> Outputs;

    // computed per peer, never sent. Angle = 0 at rest, 1 at half turn. Stretch, Squish = share of the allowed range
    [NonPersistent]
    public readonly Sync<bool> OutputGrabbed;
    [NonPersistent]
    public readonly Sync<float> OutputAngle;
    [NonPersistent]
    public readonly Sync<float> OutputStretch;
    [NonPersistent]
    public readonly Sync<float> OutputSquish;

    // GRAB CONFIGURATION
    // tunables only, the protocol is the three replicated members below

    public readonly Sync<bool> AllowGrab;
    [OldName("AllowSteal")]
    public readonly Sync<bool> AllowSnatch;

    // reach around a bone, metres at 1:1 scale, added to the particle radius
    [Quantity(typeof(DistanceKind))]
    public readonly Sync<float> GrabRadius;

    // how far past the chain's reach the hand can drag the caught bone before it slips out
    [Quantity(typeof(DistanceKind))]
    [OldName("GrabReleaseDistance")]
    public readonly Sync<float> GrabBreakDistance;

    // hold slides to a neighbouring bone as the hand moves along the chain
    [OldName("GrabSlipping")]
    public readonly Sync<bool> GrabSlides;

    // terminal = the virtual tip past the last real bone
    [OldName("GrabTerminalBones")]
    public readonly Sync<bool> GrabTips;

    // caught bone snaps to the middle of the hand, off keeps the catch point
    public readonly Sync<bool> GrabSnapToHand;

    // 0..1, 1 = caught bone sits on the hand, less closes that share of the gap every 1/60 s so the chain trails a bit
    public readonly Sync<float> GrabFollow;

    // first bone is pinned to the animated skeleton so catching it does nothing, off by default
    public readonly Sync<bool> GrabFirstBone;

    public readonly SyncRefList<Slot> UngrabbableBones;

    public readonly Sync<int> GrabPriority;
    public readonly Sync<int> InteractionPriority;

    public readonly Sync<float> ReleaseVelocityScale;

    // THE REPLICATED GRAB PROTOCOL
    // holder, bone, catch point in the holders hand, every peer solves the follow from these -xlinka

    public readonly SyncRef<Grabber> GrabberRef;

    // particle array index, -1 when free. not a bone RefID, the array has virtual tip particles that arent slots
    // every peer builds it the same way from Bones
    public readonly Sync<int> GrabbedBone;

    [NonPersistent]
    public readonly Sync<float3> GrabAnchor;

    // restore the synced rest pose before capture so simulation swing never becomes the saved rest pose - xlinka
    [Group("Rest Pose")]
    protected readonly SyncRefList<Slot> _restBones = new();
    [Group("Rest Pose")]
    protected readonly SyncRefList<Slot> _restParents = new();
    [Group("Rest Pose")]
    protected readonly SyncArray<float3> _restPositions = new();
    [Group("Rest Pose")]
    protected readonly SyncArray<floatQ> _restRotations = new();

    public SpringChain()
    {
        Root = new SyncRef<Slot>(this);
        Bones = new SyncRefList<Slot>(this);
        Inertia = new Sync<float>(this, 0.2f);
        InertiaPull = new Sync<float>(this, 2f);
        Damping = new Sync<float>(this, 5f);
        Elasticity = new Sync<float>(this, 100f);
        Stiffness = new Sync<float>(this, 0.2f);
        SimulateTips = new Sync<bool>(this, true);
        BoneRadius = new Sync<float>(this, 0.025f);
        Gravity = new Sync<float3>(this, float3.Zero);
        SelfForce = new Sync<float3>(this, float3.Zero);
        StretchScale = new Sync<float>(this, 1f);
        MaxStretch = new Sync<float>(this, 0f);
        MaxSquish = new Sync<float>(this, 0f);
        StretchMotion = new Sync<float>(this, 0f);
        SwingRoot = new Sync<bool>(this, true);
        RelativeMotion = new Sync<bool>(this, false);
        Sag = new Sync<float>(this, 0f);
        SagFalloff = new Sync<float>(this, 0f);
        Curl = new Sync<float>(this, 0f);
        CurlAxis = new Sync<float3>(this, float3.Right);
        Limit = new Sync<SpringChainLimit>(this, SpringChainLimit.None);
        LimitAngle = new Sync<float>(this, 45f);
        LimitAngleSide = new Sync<float>(this, 45f);
        LimitRotation = new Sync<floatQ>(this, floatQ.Identity);
        EndOffset = new Sync<float3>(this, float3.Zero);
        FollowAnimation = new Sync<bool>(this, false);
        ElasticityCurve = new SyncFieldList<float2>(this);
        DampingCurve = new SyncFieldList<float2>(this);
        StiffnessCurve = new SyncFieldList<float2>(this);
        GravityCurve = new SyncFieldList<float2>(this);
        InertiaCurve = new SyncFieldList<float2>(this);
        RadiusCurve = new SyncFieldList<float2>(this);
        LimitCurve = new SyncFieldList<float2>(this);
        StretchCurve = new SyncFieldList<float2>(this);
        SquishCurve = new SyncFieldList<float2>(this);
        StretchMotionCurve = new SyncFieldList<float2>(this);
        CurlCurve = new SyncFieldList<float2>(this);
        LimitSideCurve = new SyncFieldList<float2>(this);
        LimitRotationCurve = new SyncFieldList<float2>(this);
        Colliders = new SyncRefList<ISpringCollider>(this);
        MaxViewDistance = new Sync<float>(this, 0f);
        CollideWithPlayers = new Sync<bool>(this, true);
        HitsOwnBody = new Sync<bool>(this, false);
        CollideWithOwnHands = new Sync<bool>(this, false);
        InertiaTravelOnly = new Sync<bool>(this, false);
        RootFork = new Sync<SpringChainFork>(this, SpringChainFork.Hold);
        Outputs = new Sync<bool>(this, false);
        OutputGrabbed = new Sync<bool>(this, false);
        OutputAngle = new Sync<float>(this, 0f);
        OutputStretch = new Sync<float>(this, 0f);
        OutputSquish = new Sync<float>(this, 0f);
        AllowGrab = new Sync<bool>(this, false);
        AllowSnatch = new Sync<bool>(this, true);
        GrabRadius = new Sync<float>(this, 0.08f);
        GrabBreakDistance = new Sync<float>(this, 0.75f);
        GrabSlides = new Sync<bool>(this, true);
        GrabTips = new Sync<bool>(this, true);
        GrabSnapToHand = new Sync<bool>(this, false);
        GrabFollow = new Sync<float>(this, 1f);
        GrabFirstBone = new Sync<bool>(this, false);
        UngrabbableBones = new SyncRefList<Slot>(this);
        GrabPriority = new Sync<int>(this, 0);
        InteractionPriority = new Sync<int>(this, 0);
        ReleaseVelocityScale = new Sync<float>(this, 1f);
        GrabberRef = new SyncRef<Grabber>(this);
        GrabbedBone = new Sync<int>(this, -1);
        GrabAnchor = new Sync<float3>(this, float3.Zero);
    }

    private struct Particle
    {
        public Slot? Bone;            // null = virtual terminal extension
        public int ParentIndex;
        public float3 RestOffsetRootSpace; // offset from parent particle, in the ROOT's capture rotation frame
        public float3 RestDirParentSpace;  // normalized offset in the PARENT bone's capture rotation frame
        public floatQ RestRotParentSpace;  // bone rotation relative to parent bone at capture
        public float Length;               // capture-time world segment length
        public float3 Pos;
        public float3 PrevPos;
        public float3 Vel;
        public floatQ Rot;                 // solved world rotation this frame
        public floatQ Frame;               // rest turn under the parent's solved turn, before this bone's own swing
        public floatQ AnimLocal;           // rest turn under the parent bone this frame, captured or animated pose
        public floatQ AnimFrame;           // the rest pose's world turn this frame, animation included
        public floatQ HelperTurn;          // turn of any slots between the parent bone and this one
        public floatQ WrittenLocal;
        public bool HasWritten;
        public float3 PrevRest;            // last frame's rest target
        public float3 RestVel;             // rest target velocity, with RelativeMotion Vel is relative to it
        public float3 TravelVel;           // part of RestVel from the body's travel through the world
        public float3 RestNow;             // this frame's rest offset from the parent, before any sag
        public bool Middle;                // the virtual point a root turns toward when it follows all its children
        public float Along;                // 0 at the root, 1 at the deepest end
        public float ElasticityScale, DampingScale, StiffnessScale, GravityScale, InertiaScale, RadiusScale, LimitScale;
        public float LimitSideScale, LimitTurnScale;
        public float CurlShare;
        public float CurlTurns;            // the shares from the root down to here, how far this bone has turned in all
        public bool Held;                  // on the path from the root to the caught bone
        public bool Pinned;                // hangs from a parent that doesnt turn, placed by the skeleton never the solve
        public int RotationRoot;           // nearest held ancestor, 0 when none
        public floatQ RotOffset;           // how far that held ancestor swung off its rest direction
        public float StretchScale, SquishScale, MotionScale; // the length settings along the chain
        public float RestLength;           // this frame's rest length to the parent, an animated one included
        public float LengthScale;          // that rest length against the captured one
        public float Deviation;            // how far from its rest length the segment ended last frame
        public float SolvedLength;         // the length the step left it at, before a hand's solve
        public float3 RestLocalPos;        // the bones local position at rest, as captured or whatever a driver put there
        public floatQ RestLocalRot;        // the bones local turn at the last capture, put back before a rebuild captures again
        public floatQ RestTurnNow;         // the bones local turn at rest this frame, the captured one or the animated pose
        public Slot? CaptureParent;        // parent slot at capture, a different parent means recapture
        public float CaptureLocalLength;
        public float3 WrittenLocalPos;
        public bool PosWritten;
    }

    private Particle[]? _particles;
    private int[]? _childCounts;
    private floatQ _captureRootRotInverse;
    private floatQ _rootRestLocalRot;
    private floatQ _rootWrittenLocalRot;
    private bool _rootWritten;
    private float _captureRootScale = 1f;
    private bool _needsRebuild = true;
    private bool _storingRest;
    // bones left out of the capture with no chain bone above them, plus the slot each hung from -xlinka
    private (Slot Bone, Slot? Parent)[] _strays = Array.Empty<(Slot, Slot?)>();
    private bool _curvesDirty;
    private bool _wasSimulating;
    private bool _paused;
    private bool _hasStepped;
    private ulong _lastSteppedFrame;

    private Slot? _lodRoot;
    private ulong _lodRootFrame = ulong.MaxValue;
    private float _lodDelta;
    private const ulong LodRootRefresh = 60;

    // a chain going still behind the viewer, out of range or under a picture settles toward its hang first
    // otherwise it freezes mid swing and drops the second its looked at again -xlinka
    private const float SettleSeconds = 0.6f;
    private const float SettleDamping = 12f;
    private bool _settling;
    private float _settleLeft;
    private float _settleDamping;

    private Slot? LodRoot(ulong frame)
    {
        if (_lodRootFrame == ulong.MaxValue || frame - _lodRootFrame >= LodRootRefresh || _lodRoot is { IsDestroyed: true })
        {
            _lodRoot = AvatarViewLod.RootOf(Slot);
            _lodRootFrame = frame;
        }
        return _lodRoot;
    }
    private int _rootTurner = -1;
    private int _angleEnd = -1;
    private int[] _ends = Array.Empty<int>();
    private bool _lengthsWritten;
    private bool _frameStretchy;
    private float _frameMaxStretch;
    private float _frameMaxSquish;
    private float _frameStretchMotion;
    private Slot? _travelSlot;
    private ulong _travelCheckedFrame;
    private float3 _travelPos;
    private floatQ _travelRot = floatQ.Identity;
    private bool _hasTravel;

    private SpringChainManager? _manager;
    private int _effector = -1;
    private int _pendingGrabBone = -1;
    private Grabber? _lastKnownHolder;
    private readonly HandMotion _handMotion = new();

    // frames this chain actually stepped, diagnostics only
    public int SimulationCount { get; private set; }

    public bool IsPausedByDistance => _paused;

    public int ParticleCount => _particles?.Length ?? 0;

    public float3 GetParticlePosition(int index)
        => _particles != null && index >= 0 && index < _particles.Length ? _particles[index].Pos : float3.Zero;

    public int HeldBoneIndex => _effector;

    public override void OnAwake()
    {
        base.OnAwake();
        Root.OnChanged += _ => _needsRebuild = true;
        Bones.OnChanged += _ => _needsRebuild = true;
        EndOffset.OnValueChange += _ => _needsRebuild = true;
        RootFork.OnValueChange += _ => _needsRebuild = true;
        SwingRoot.OnValueChange += _ => _needsRebuild = true;
        Action<SyncFieldList<float2>> curves = _ => _curvesDirty = true;
        ElasticityCurve.OnChanged += curves;
        DampingCurve.OnChanged += curves;
        StiffnessCurve.OnChanged += curves;
        GravityCurve.OnChanged += curves;
        InertiaCurve.OnChanged += curves;
        RadiusCurve.OnChanged += curves;
        LimitCurve.OnChanged += curves;
        StretchCurve.OnChanged += curves;
        SquishCurve.OnChanged += curves;
        StretchMotionCurve.OnChanged += curves;
        CurlCurve.OnChanged += curves;
        LimitSideCurve.OnChanged += curves;
        LimitRotationCurve.OnChanged += curves;
        // manager keeps chains sorted by update order so the batched pass matches normal dispatch order
        // changing the order has to re-sort or the pass runs in creation order
        updateOrder.OnValueChange += _ => _manager?.NoteUpdateOrderChanged();
        // runs on every instance including network-decoded ones unlike OnInit. peers pick up grab steal and release here
        GrabberRef.OnTargetChange += OnHolderChanged;
        // the slots a step reads changed, the split pass reorders its chains before the next step
        Colliders.OnChanged += _ => _manager?.NoteSlotsChanged();
        // the rest arriving from the machine that stored it, or cleared in the inspector to be taken again -xlinka
        _restBones.OnChanged += _ => RestChanged();
        _restParents.OnChanged += _ => RestChanged();
        _restPositions.ArrayChanged += _ => RestChanged();
        _restRotations.ArrayChanged += _ => RestChanged();
    }

    private void RestChanged()
    {
        if (!_storingRest)
            _needsRebuild = true;
    }

    public override void OnStart()
    {
        base.OnStart();
        if (UpdateOrder == -4000)
            UpdateOrder = 2000;
        _manager = SpringChainManager.For(World);
        _manager?.Register(this);

    }

    public override void OnDisabled()
    {
        base.OnDisabled();
        RestoreLengths();
    }

    public override void OnDestroy()
    {
        RestoreLengths();
        _manager?.Unregister(this);
        _manager = null;
        base.OnDestroy();
    }

    public override void OnUpdate(float delta)
    {
        base.OnUpdate(delta);
        if (IsDestroyed)
            return;
        using var bypass = World?.DataModelPermissions?.EnterSystemBypass();
        _manager ??= SpringChainManager.For(World);
        _manager?.Tick(this);
    }

    // one chain start to finish on the world thread. this is the single-thread pass and the split pass has to match it
    internal bool RunManagedSimulation(SpringChainManager manager, float delta)
    {
        if (!BeginStep(manager, delta))
            return false;
        SolveStep();
        FinishStep();
        return true;
    }

    // a step in three parts so the middle can run on a worker, only Begin and Finish touch a slot, a sync field or the
    // manager and Solve reads what Begin left in the chains own fields - xlinka
    internal bool BeginStep(SpringChainManager manager, float delta)
    {
        // the batch hits every registered chain so skip switched-off avatars and accessories here
        // hidden is a gap like any other, reseeds from the skeleton when it comes back -xlinka
        if (!Enabled.Value || IsDestroyed || Slot?.IsActive != true)
        {
            _wasSimulating = false;
            return false;
        }

        // already still and staying still behind the viewer or under a picture, skip it ffs, a crowd has hundreds of these
        // rebuilds and dead bones get caught when it wakes - xlinka
        if (_paused && !_settling && _lodRootFrame != ulong.MaxValue)
        {
            var level = AvatarViewLod.For(LodRoot(World?.Time.UpdateIndex ?? 0));
            if (level is AvatarViewLod.Level.Hidden or AvatarViewLod.Level.StandIn)
                return false;
        }

        if (_needsRebuild)
            BuildParticles();
        else if (_curvesDirty)
            ApplyCurves();
        // a stray bone gets taken in once it hangs from the chain, one arriving from another machine sits under the
        // wrong slot for a frame or two -xlinka
        foreach (var (bone, parent) in _strays)
        {
            if (!bone.IsDestroyed && !ReferenceEquals(bone.Parent, parent))
            {
                _needsRebuild = true;
                return false;
            }
        }
        if (_particles == null || _particles.Length < 2)
            return false;

        // dead bone from a re-equip or deleted slot, rebuild next frame dont throw
        // a bone reparented since capture gets captured again -xlinka
        for (int i = 0; i < _particles.Length; i++)
        {
            var bone = _particles[i].Bone;
            if (bone != null && (bone.IsDestroyed || !ReferenceEquals(bone.Parent, _particles[i].CaptureParent)))
            {
                _needsRebuild = true;
                return false;
            }
        }

        ulong frame = World?.Time.UpdateIndex ?? 0;
        var view = AvatarViewLod.Look(LodRoot(frame));
        bool still = IsBeyondViewDistance(manager) || view.Level is AvatarViewLod.Level.Hidden or AvatarViewLod.Level.StandIn;
        if (still && !_settling)
        {
            if (_paused || !_hasStepped || !_wasSimulating)
            {
                Pause();
                return false;
            }
            _settling = true;
            _settleLeft = SettleSeconds;
        }
        else if (!still)
        {
            _settling = false;
        }
        _lodDelta += delta;
        if (!view.PoseFrame(frame))
            return false;
        delta = _lodDelta;
        _lodDelta = 0f;
        if (_settling)
        {
            _settleLeft -= delta;
            if (_settleLeft <= 0f)
            {
                _settling = false;
                Pause();
                return false;
            }
        }
        _settleDamping = _settling ? SettleDamping : 0f;
        ulong allowedGap = ResumeGapFrames + (ulong)AvatarViewLod.PoseInterval(view.Level) - 1;

        if (_paused || !_hasStepped || frame - _lastSteppedFrame > allowedGap)
        {
            _paused = false;
            SeedParticlePositions();
            _wasSimulating = false;
        }
        _hasStepped = true;
        _lastSteppedFrame = frame;

        UpdateEffector();
        SampleHandMotion();
        _step.SwingRoot = SwingRoot.Value;
        _step.Outputs = Outputs.Value;
        GatherStep(manager, delta);
        return true;
    }

    // any thread, maths on the chains own arrays only. a held chains turns get redone from where the hand left it
    internal void SolveStep()
    {
        if (_step.Solve)
            Simulate();
        if (_effector > 0)
            Resettle();
        if (_step.Outputs)
            MeasureOutputs();
    }

    internal void FinishStep()
    {
        WriteBones();
        HandleGrabbing();
        if (_step.Outputs)
            WriteOutputs();
        SimulationCount++;
    }

    // a solve that threw on a worker, reported and switched off back on the world thread
    internal Exception? StepFailure;

    // place in the split pass's ordering, -1 until placed
    internal int OrderId = -1;

    // rough size of the gathered solve in particles, each eight static shapes about one more
    internal int StepWork { get; private set; }

    // what a step writes and reads in slots, a chain whose bones hang under anothers still sees that ones writes first
    internal int StepParticleCount => _particles?.Length ?? 0;

    internal Slot? StepBone(int index) => _particles![index].Bone;

    internal bool StepWritesRoot => SwingRoot.Value;

    // steps on its own after every chain before it and before every chain after
    // one about to rebuild captures its rest pose from the slots, a switched off one never gets that far, and a held
    // one reads the hand which the ordering doesnt track
    internal bool StepAlone => _needsRebuild && Enabled.Value && !IsDestroyed && Slot?.IsActive == true
        || GrabberRef.Target != null;

    // the chains own slot stands for everything above it a step looks at, its travel frame its wearer its avatar
    internal void ReportStepReads(SpringChainOrder order, int id)
    {
        order.Read(Slot, id);
        var particles = _particles;
        if (particles != null && particles.Length > 0)
        {
            // the root's read covers everything above it, below it each bone only adds the slots up to its parent bone
            order.Read(particles[0].Bone, id);
            for (int i = 1; i < particles.Length; i++)
            {
                var bone = particles[i].Bone;
                if (bone == null)
                    continue;
                var above = particles[particles[i].ParentIndex].Bone;
                for (var between = bone.Parent; between != null && !ReferenceEquals(between, above); between = between.Parent)
                    order.ReadBetween(between, id);
            }
        }
        for (int i = 0; i < Colliders.Count; i++)
        {
            var collider = Colliders[i];
            if (collider is Component component)
                order.Read(component.Slot, id);
            else if (collider != null)
                order.Unknown(id);
        }
    }

    private void Pause()
    {
        _paused = true;
        _wasSimulating = false;
        _lodDelta = 0f;
        _settleDamping = 0f;
        RestoreLengths();
    }

    // silent writes, every peer computes these itself
    // stretch and squish come from the furthest-gone end, its path length from the root against the longest and
    // shortest that path can get
    // measured with the solve, written with the bones
    private float _outStretch, _outSquish, _outAngle;

    private void MeasureOutputs()
    {
        var particles = _particles!;
        float stretch = 0f, squish = 0f;
        if (_frameStretchy)
        {
            foreach (int tip in _ends)
            {
                float length = 0f, rest = 0f, longest = 0f, shortest = 0f;
                for (int i = tip; i > 0; i = particles[i].ParentIndex)
                {
                    ref var p = ref particles[i];
                    length += (p.Pos - particles[p.ParentIndex].Pos).Length;
                    rest += p.RestLength;
                    // pinned bones keep their length, no stretch or squish range
                    longest += p.Pinned ? p.RestLength : p.RestLength * (1f + _frameMaxStretch * p.StretchScale);
                    shortest += p.Pinned ? p.RestLength : p.RestLength * (1f - MathF.Min(_frameMaxSquish * p.SquishScale, MaxSquishShare));
                }
                if (length > rest && longest > rest)
                    stretch = MathF.Max(stretch, MathF.Min((length - rest) / (longest - rest), 1f));
                else if (length < rest && shortest < rest)
                    squish = MathF.Max(squish, MathF.Min((rest - length) / (rest - shortest), 1f));
            }
        }
        _outStretch = stretch;
        _outSquish = squish;
        float angle = 0f;
        int end = _angleEnd;
        if (end > 0 && end < particles.Length)
        {
            float3 rest = float3.Zero;
            for (int i = end; i > 0; i = particles[i].ParentIndex)
                rest += particles[i].RestNow;
            float3 now = particles[end].Pos - particles[0].Pos;
            if (rest.LengthSquared > 1e-12f && now.LengthSquared > 1e-12f)
                angle = MathF.Acos(System.Math.Clamp(float3.Dot(rest.Normalized, now.Normalized), -1f, 1f)) / MathF.PI;
        }
        _outAngle = angle;
    }

    private void WriteOutputs()
    {
        OutputGrabbed.SetValueSilently(GrabberRef.Target != null);
        SetOutput(OutputStretch, _outStretch);
        SetOutput(OutputSquish, _outSquish);
        SetOutput(OutputAngle, _outAngle);
    }

    // settled chain jitters in the last digits, an animator reading these sees a parameter change every bloody frame
    // 0.2% isnt meaningful motion. range ends always land exactly -xlinka
    private const float OutputDeadband = 0.002f;

    private static void SetOutput(Sync<float> output, float value)
    {
        float was = output.Value;
        if (MathF.Abs(was - value) >= OutputDeadband || (value != was && (value == 0f || value == 1f)))
            output.SetValueSilently(value);
    }

    // frames a chain can miss and still resume, longer is a gap and gets reseeded
    private const ulong ResumeGapFrames = 3;

    private bool IsBeyondViewDistance(SpringChainManager manager)
    {
        float distance = MaxViewDistance.Value;
        if (distance <= 0f || !manager.HasLocalHead)
            return false;

        if (GrabberRef.Target != null)
            return false;

        var root = _particles![0].Bone;
        if (root == null || root.IsDestroyed)
            return false;

        // tighter to come back than to leave so a chain right on the line doesnt pause and reseed every other frame
        float cutoff = (distance + ViewDistanceFadeMargin) * (_paused ? 0.95f : 1f);
        return (root.GlobalPosition - manager.LocalHeadPosition).LengthSquared > cutoff * cutoff;
    }

    // simulate a bit past the set distance, the renderers visibility range has its own fade band and a chain stopped
    // inside it looks frozen
    private const float ViewDistanceFadeMargin = 3f;

    public void SetupFromChildren()
    {
        var root = Root.Target;
        if (root == null)
            return;
        Bones.Clear();
        AddRecursive(root);
        _needsRebuild = true;
    }

    private void AddRecursive(Slot bone)
    {
        Bones.Add(bone);
        foreach (var child in bone.Children)
        {
            if (!OwnParts.IsBody(child))
                AddRecursive(child);
        }
    }

    // end bone beside a continuing sibling rides its parent. simulated, its parent is a fork and a fork holds still
    // so the strand goes rigid as fuck. a fork of two strands that both carry on still holds -xlinka
    private static void DropRiders(List<Slot> bones)
    {
        if (bones.Count < 3)
            return;
        var inChain = new HashSet<Slot>(bones);
        var parentOf = new Dictionary<Slot, Slot>(bones.Count);
        var hasChildren = new HashSet<Slot>();
        foreach (var bone in bones)
        {
            for (var p = bone.Parent; p != null; p = p.Parent)
            {
                if (!inChain.Contains(p))
                    continue;
                parentOf[bone] = p;
                hasChildren.Add(p);
                break;
            }
        }
        var carried = new HashSet<Slot>();
        foreach (var bone in bones)
        {
            if (hasChildren.Contains(bone) && parentOf.TryGetValue(bone, out var parent))
                carried.Add(parent);
        }
        if (carried.Count == 0)
            return;
        var root = bones[0];
        bones.RemoveAll(bone => bone != root && !hasChildren.Contains(bone) && parentOf.TryGetValue(bone, out var parent)
            && carried.Contains(parent));
    }

    private void BuildParticles()
    {
        _needsRebuild = false;
        _manager?.NoteSlotsChanged();
        RestoreLengths();
        RestoreTurns();
        _particles = null;
        _effector = -1;
        _strays = Array.Empty<(Slot, Slot?)>();

        if (Bones.Count == 0 && Root.Target != null)
            SetupFromChildren();
        if (Bones.Count < 2 && !(Bones.Count == 1 && SimulateTips.Value))
            return;

        var bones = new List<Slot>();
        foreach (var bone in Bones)
        {
            if (bone != null && !bone.IsDestroyed)
                bones.Add(bone);
        }
        if (bones.Count == 0)
            return;
        DropRiders(bones);
        var restSlots = RestSlots(bones);
        StoreRest(bones, restSlots);
        PlaceRest(restSlots);

        var rootBone = bones[0];
        floatQ rootRot = rootBone.GlobalRotation;
        _captureRootRotInverse = rootRot.Inverse;
        // the sim writes the root bones rotation every frame so derive the base from the CAPTURED rest local rotation
        // under the animated parent
        // reading the live rotation back compounds the fucking swing every frame
        _rootRestLocalRot = rootBone.LocalRotation.Value;
        _rootWritten = false;
        var gs = rootBone.GlobalScale;
        _captureRootScale = MathF.Max((MathF.Abs(gs.x) + MathF.Abs(gs.y) + MathF.Abs(gs.z)) / 3f, 1e-4f);

        var list = new List<Particle>(bones.Count + 4);
        var indexOf = new Dictionary<Slot, int>(bones.Count);
        List<(Slot, Slot?)>? strays = null;

        for (int i = 0; i < bones.Count; i++)
        {
            var bone = bones[i];
            int parentIndex = -1;
            if (i > 0)
            {
                // parent particle = nearest ancestor in the chain
                for (var p = bone.Parent; p != null; p = p.Parent)
                {
                    if (indexOf.TryGetValue(p, out int pi)) { parentIndex = pi; break; }
                }
                if (parentIndex < 0)
                {
                    (strays ??= new List<(Slot, Slot?)>()).Add((bone, bone.Parent));
                    continue;
                }
            }

            var particle = new Particle
            {
                Bone = bone,
                ParentIndex = parentIndex,
                Pos = bone.GlobalPosition,
                PrevPos = bone.GlobalPosition,
                Rot = bone.GlobalRotation,
                Frame = bone.GlobalRotation,
                RotOffset = floatQ.Identity,
                RestLocalPos = bone.LocalPosition.Value,
                RestLocalRot = bone.LocalRotation.Value,
                RestTurnNow = bone.LocalRotation.Value,
                CaptureParent = bone.Parent,
                CaptureLocalLength = bone.LocalPosition.Value.Length,
                LengthScale = 1f,
            };

            if (parentIndex >= 0)
            {
                var parentBone = list[parentIndex].Bone!;
                float3 offset = bone.GlobalPosition - parentBone.GlobalPosition;
                particle.RestOffsetRootSpace = _captureRootRotInverse * offset;
                particle.Length = offset.Length;
                float3 dir = offset.LengthSquared > 1e-10f ? offset.Normalized : float3.Down;
                particle.RestDirParentSpace = parentBone.GlobalRotation.Inverse * dir;
                particle.RestRotParentSpace = parentBone.GlobalRotation.Inverse * bone.GlobalRotation;
                particle.AnimLocal = particle.RestRotParentSpace;
                particle.HelperTurn = bone.Parent != null && !ReferenceEquals(bone.Parent, parentBone)
                    ? parentBone.GlobalRotation.Inverse * bone.Parent.GlobalRotation
                    : floatQ.Identity;
            }

            indexOf[bone] = list.Count;
            list.Add(particle);
        }
        if (strays != null)
            _strays = strays.ToArray();

        if (list.Count == 0)
            return;

        // leaves get a virtual end particle so the last real bone swings
        var childCount = new int[list.Count];
        for (int i = 1; i < list.Count; i++)
            childCount[list[i].ParentIndex]++;

        if (SimulateTips.Value)
        {
            int realCount = list.Count;
            for (int i = 0; i < realCount; i++)
            {
                if (childCount[i] > 0)
                    continue;
                var leaf = list[i];
                var leafBone = leaf.Bone!;
                // at the leafs EndOffset, else along its rest direction by its segment length or a nub
                float length = leaf.ParentIndex >= 0 ? MathF.Max(leaf.Length, 0.01f) : 0.05f;
                float3 dirWorld = leaf.ParentIndex >= 0
                    ? leafBone.GlobalRotation * leaf.RestDirParentSpace
                    : leafBone.GlobalRotation * float3.Down;
                var end = EndOffset.Value;
                if (end.LengthSquared > 1e-12f)
                {
                    float3 offset = leafBone.LocalPointToGlobal(end) - leafBone.GlobalPosition;
                    if (offset.LengthSquared > 1e-10f)
                    {
                        length = offset.Length;
                        dirWorld = offset / length;
                    }
                }
                float3 endPos = leafBone.GlobalPosition + dirWorld * length;
                list.Add(new Particle
                {
                    Bone = null,
                    ParentIndex = i,
                    RestOffsetRootSpace = _captureRootRotInverse * (dirWorld * length),
                    RestDirParentSpace = leafBone.GlobalRotation.Inverse * dirWorld,
                    RestRotParentSpace = floatQ.Identity,
                    AnimLocal = floatQ.Identity,
                    HelperTurn = floatQ.Identity,
                    Length = length,
                    Pos = endPos,
                    PrevPos = endPos,
                    Rot = leafBone.GlobalRotation,
                    Frame = leafBone.GlobalRotation,
                    RotOffset = floatQ.Identity,
                });
            }
        }

        // a root following the middle of its children aims at one virtual point there
        // indexed right after the root so its placed before any child riding the roots turn
        _rootTurner = -1;
        int rootChildren = 0;
        int firstChild = -1;
        float3 middle = float3.Zero;
        float middleLength = 0f;
        for (int i = 1; i < list.Count; i++)
        {
            if (list[i].ParentIndex != 0)
                continue;
            rootChildren++;
            if (firstChild < 0)
                firstChild = i;
            middle += list[i].RestOffsetRootSpace;
            middleLength += list[i].Length;
        }
        if (SwingRoot.Value && rootChildren > 1 && RootFork.Value != SpringChainFork.Hold)
        {
            middle /= rootChildren;
            middleLength /= rootChildren;
            if (RootFork.Value == SpringChainFork.Average && middle.Length > middleLength * 0.1f)
            {
                for (int i = 1; i < list.Count; i++)
                {
                    var moved = list[i];
                    if (moved.ParentIndex > 0)
                        moved.ParentIndex++;
                    list[i] = moved;
                }
                float3 world = rootRot * middle;
                list.Insert(1, new Particle
                {
                    Bone = null,
                    ParentIndex = 0,
                    RestOffsetRootSpace = middle,
                    RestDirParentSpace = rootRot.Inverse * world.Normalized,
                    RestRotParentSpace = floatQ.Identity,
                    AnimLocal = floatQ.Identity,
                    HelperTurn = floatQ.Identity,
                    Length = middle.Length,
                    Pos = rootBone.GlobalPosition + world,
                    PrevPos = rootBone.GlobalPosition + world,
                    Rot = rootRot,
                    Frame = rootRot,
                    RotOffset = floatQ.Identity,
                    Middle = true,
                });
                _rootTurner = 1;
            }
            else
            {
                _rootTurner = firstChild;
            }
        }

        _particles = list.ToArray();
        _childCounts = new int[_particles.Length];
        for (int i = 1; i < _particles.Length; i++)
            _childCounts[_particles[i].ParentIndex]++;

        // depth along the chain for the curves, in steps from the root, deepest end = 1
        var depth = new int[_particles.Length];
        int deepest = 0;
        for (int i = 1; i < _particles.Length; i++)
        {
            depth[i] = depth[_particles[i].ParentIndex] + 1;
            deepest = System.Math.Max(deepest, depth[i]);
        }
        for (int i = 0; i < _particles.Length; i++)
            _particles[i].Along = deepest > 0 ? depth[i] / (float)deepest : 0f;
        // reported angle is the deepest end's, first found on a tie
        _angleEnd = -1;
        for (int i = 1; i < _particles.Length; i++)
            if (!_particles[i].Middle && (_angleEnd < 0 || depth[i] > depth[_angleEnd]))
                _angleEnd = i;
        var ends = new List<int>();
        for (int i = 1; i < _particles.Length; i++)
        {
            _particles[i].LengthScale = 1f;
            if (_childCounts[i] == 0 && !_particles[i].Middle)
                ends.Add(i);
        }
        _ends = ends.ToArray();
        ApplyCurves();

        _wasSimulating = false;
        _effector = -1;
    }

    private void ApplyCurves()
    {
        _curvesDirty = false;
        var particles = _particles;
        if (particles == null)
            return;
        for (int i = 0; i < particles.Length; i++)
        {
            ref var p = ref particles[i];
            float t = p.Along;
            p.ElasticityScale = MathF.Max(Sample(ElasticityCurve, t), 0f);
            p.DampingScale = MathF.Max(Sample(DampingCurve, t), 0f);
            p.StiffnessScale = MathF.Max(Sample(StiffnessCurve, t), 0f);
            p.GravityScale = Sample(GravityCurve, t);
            p.InertiaScale = MathF.Max(Sample(InertiaCurve, t), 0f);
            p.RadiusScale = MathF.Max(Sample(RadiusCurve, t), 0f);
            p.LimitScale = MathF.Max(Sample(LimitCurve, t), 0f);
            p.LimitSideScale = LimitSideCurve.Count > 0 ? MathF.Max(Sample(LimitSideCurve, t), 0f) : p.LimitScale;
            p.LimitTurnScale = Sample(LimitRotationCurve, t);
            p.StretchScale = MathF.Max(Sample(StretchCurve, t), 0f);
            p.SquishScale = MathF.Max(Sample(SquishCurve, t), 0f);
            p.MotionScale = MathF.Max(Sample(StretchMotionCurve, t), 0f);
            p.CurlShare = i > 0 ? Sample(CurlCurve, t) : 0f;
            p.CurlTurns = i > 0 && p.ParentIndex >= 0 ? particles[p.ParentIndex].CurlTurns + p.CurlShare : 0f;
        }
    }

    // linear between points, flat past either end
    private static float Sample(SyncFieldList<float2> curve, float t)
    {
        int count = curve.Count;
        if (count == 0)
            return 1f;
        var previous = curve[0];
        if (count == 1 || t <= previous.x)
            return previous.y;
        for (int i = 1; i < count; i++)
        {
            var point = curve[i];
            if (t <= point.x)
            {
                float span = point.x - previous.x;
                return span > 1e-6f ? previous.y + (point.y - previous.y) * (t - previous.x) / span : point.y;
            }
            previous = point;
        }
        return previous.y;
    }

    // every particle back on the skeleton at rest, zero velocity
    // used when resuming after a gap, carrying on from the stored pose would teleport
    private void SeedParticlePositions()
    {
        var particles = _particles;
        if (particles == null)
            return;

        for (int i = 0; i < particles.Length; i++)
        {
            ref var p = ref particles[i];
            float3 position;
            if (p.Bone != null && !p.Bone.IsDestroyed)
            {
                position = p.Bone.GlobalPosition;
            }
            else if (p.ParentIndex >= 0)
            {
                var parentBone = particles[p.ParentIndex].Bone;
                float3 dir = parentBone != null && !parentBone.IsDestroyed
                    ? parentBone.GlobalRotation * p.RestDirParentSpace
                    : float3.Down;
                position = particles[p.ParentIndex].Pos + dir * p.Length;
            }
            else
            {
                position = p.Pos;
            }

            p.Pos = position;
            p.PrevPos = position;
            p.Vel = float3.Zero;
            p.RestVel = float3.Zero;
            p.TravelVel = float3.Zero;
            p.RotOffset = floatQ.Identity;
            p.Deviation = 0f;
        }
        _hasTravel = false;
    }

    private const float DegreesToRadians = MathF.PI / 180f;

    // further than this in one frame is a teleport, 30 m/s at 60 Hz
    private const float TeleportDistance = 0.5f;

    // any other chain jumps past this speed, a remote copy plays a teleport as a glide of a few frames, never under
    // MinJump in one frame so a stream hiccup at a high frame rate stays physics
    private const float TeleportSpeed = 30f;
    private const float MinJump = 0.1f;

    // a root scaling faster than this share a second takes the chain along at its new size
    private const float RescaleRate = 0.5f;

    // the longest frame a step covers, in pieces of about 1/60 s
    // the clock stops a world step at 0.1 s but a tracked head or a stream keeps moving through a long frame, and 40
    // pieces keep the stiffest springs on pieces at most as long as that 0.1 s ceiling gives them - xlinka
    internal const float MaxStepTime = 0.25f;
    private const int MaxSteps = 40;
    private float _lastScale;
    private bool _carried;

    // everything one step reads, gathered on the world thread so the solve never reaches a slot, a sync field or the manager
    private struct StepInput
    {
        public bool Solve, SwingRoot, Outputs, Relative, Animated, Fresh, TravelOnly, Holding;
        public float FrameDelta, Inertia, Damping, Elasticity, Stiffness, InertiaPull, Sag, SagFalloff, Curl;
        public float3 CurlAxis;
        public SpringChainLimit Limit;
        public float LimitAngle, LimitSide, StretchScale, ParticleRadius, GrabFollow;
        public floatQ LimitTurn, LiveRootRot, TravelTurn, PersonFrame;
        public float3 BaseDelta, TravelFrom, TravelTo, ExternalForce, Hold;
        public int PlayerCount;
        public SpringColliderShape[]? Players;
    }

    private StepInput _step;

    private void GatherStep(SpringChainManager manager, float frameDelta)
    {
        _step.Solve = false;
        StepWork = 1;
        var particles = _particles!;
        var rootBone = particles[0].Bone!;
        var rootParent = rootBone.Parent;
        if (rootParent == null)
            return;
        ref var s = ref _step;
        s.FrameDelta = frameDelta;

        _frameCollidePlayers = CollideWithPlayers.Value;
        _frameCollideOwn = HitsOwnBody.Value;
        _frameCollideOwnHands = CollideWithOwnHands.Value;
        _frameWearer = (_frameCollidePlayers || _frameCollideOwn || _frameCollideOwnHands) ? Slot?.ActiveUser : null;

        s.Inertia = System.Math.Clamp(Inertia.Value, 0f, 1f);
        s.Damping = MathF.Max(Damping.Value, 0f) + _settleDamping;
        s.Elasticity = MathF.Max(Elasticity.Value, 0f);
        s.Stiffness = System.Math.Clamp(Stiffness.Value, 0f, 1f);
        s.InertiaPull = InertiaPull.Value;
        bool swingRoot = s.SwingRoot;
        bool relative = s.Relative = RelativeMotion.Value;
        s.Sag = Sag.Value;
        s.SagFalloff = System.Math.Clamp(SagFalloff.Value, 0f, 1f);
        s.Curl = float.IsFinite(Curl.Value) ? Curl.Value * DegreesToRadians : 0f;
        var curlAxis = CurlAxis.Value;
        s.CurlAxis = curlAxis.LengthSquared > 1e-12f && float.IsFinite(curlAxis.LengthSquared) ? curlAxis.Normalized : float3.Right;
        s.Limit = Limit.Value;
        s.LimitAngle = MathF.Max(LimitAngle.Value, 0f) * DegreesToRadians;
        s.LimitSide = MathF.Max(LimitAngleSide.Value, 0f) * DegreesToRadians;
        s.LimitTurn = LimitRotation.Value;
        _frameMaxStretch = MathF.Max(MaxStretch.Value, 0f);
        _frameMaxSquish = System.Math.Clamp(MaxSquish.Value, 0f, 1f);
        _frameStretchMotion = System.Math.Clamp(StretchMotion.Value, 0f, 1f);
        bool stretchy = _frameStretchy = _frameMaxStretch > 0f || _frameMaxSquish > 0f;

        // root particle pinned to the ANIMATED pose, orientation from the captured rest local under the live parent
        // the sim writes the roots rotation so it cant be read back. a driven root hangs from its drivers last write -xlinka
        particles[0].PrevPos = particles[0].Pos;
        particles[0].Pos = rootBone.GlobalPosition;
        floatQ liveRootRot;
        if (swingRoot)
        {
            var rootLocal = rootBone.LocalRotation;
            // root differing from the sims last write was rewritten by animation or IK, that rotation is the new base
            // drivers can skip frames and reading the sims own swing back as base piles it up like shit -xlinka
            if (_rootWritten ? rootLocal.Value != _rootWrittenLocalRot : rootLocal.IsDriven)
                _rootRestLocalRot = rootLocal.Value;
            liveRootRot = rootParent.GlobalRotation * _rootRestLocalRot;
        }
        else
        {
            liveRootRot = rootBone.GlobalRotation;
        }
        s.LiveRootRot = liveRootRot;
        particles[0].Rot = liveRootRot;
        particles[0].Frame = liveRootRot;
        particles[0].AnimFrame = liveRootRot;
        s.Animated = ReadAnimatedRest(particles);
        if (stretchy)
            ReadRestPositions(particles);
        else if (_lengthsWritten)
            RestoreLengths();

        var gsNow = rootBone.GlobalScale;
        float scaleNow = MathF.Max((MathF.Abs(gsNow.x) + MathF.Abs(gsNow.y) + MathF.Abs(gsNow.z)) / 3f, 1e-4f);
        s.StretchScale = scaleNow / _captureRootScale * MathF.Max(StretchScale.Value, 0.01f);

        float3 baseDelta = particles[0].Pos - particles[0].PrevPos;
        // first frame after a rebuild, dont slam the chain with a giant base delta
        // a RelativeMotion chain reseeds when the body jumps further in a frame than a body can move, any other chain when
        // it jumps faster than that, or a teleport or respawn leaves it whipping metres behind
        // still past that speed the frame after a jump stays carried, otherwise frames either side of MinJump flip a fast
        // flight between carried and swinging every frame - xlinka
        float jump = relative ? TeleportDistance : _carried ? TeleportSpeed * frameDelta : MathF.Max(TeleportSpeed * frameDelta, MinJump);
        // a body scaled in a frame takes its chain along at the new size, left at the old one the lengths snap and the
        // ends whip round - xlinka
        bool rescaled = _wasSimulating
            && MathF.Abs(scaleNow - _lastScale) > _lastScale * RescaleRate * MathF.Max(frameDelta, 1e-3f);
        _lastScale = scaleNow;
        // a frame longer than a step covers, a collector pause or a load, carries the chain across it as it hung
        // a remote wearer's teleport lands in one frame, its stream says so on that frame - xlinka
        bool landed = _wasSimulating && Slot?.ActiveUser is { IsLocal: false } wearer
            && Networking.Streams.StreamPlayout.JumpedOn(wearer, World?.Time.UpdateIndex ?? 0);
        bool jumped = _wasSimulating && (rescaled || landed || manager.Hitched || baseDelta.LengthSquared > jump * jump);
        _carried = jumped;
        if (jumped)
            SeedParticlePositions();
        bool fresh = !_wasSimulating || jumped;
        if (fresh)
        {
            baseDelta = float3.Zero;
            _wasSimulating = true;
        }
        s.BaseDelta = baseDelta;
        s.Fresh = fresh;

        // the bodys travel this frame, where the travel frame went and how it turned
        // what that alone carries a rest point is travel, the remainder is the bodys own motion
        bool travelOnly = relative && InertiaTravelOnly.Value;
        float3 travelFrom = float3.Zero, travelTo = float3.Zero;
        floatQ travelTurn = floatQ.Identity;
        if (travelOnly)
        {
            var travel = TravelFrame();
            if (travel == null)
            {
                travelOnly = false;
                _hasTravel = false;
            }
            else
            {
                var at = travel.GlobalPosition;
                var turn = travel.GlobalRotation;
                travelTo = at;
                travelFrom = _hasTravel && !fresh ? _travelPos : at;
                if (_hasTravel && !fresh)
                    travelTurn = turn * _travelRot.Inverse;
                _travelPos = at;
                _travelRot = turn;
                _hasTravel = true;
            }
        }
        s.TravelOnly = travelOnly;
        s.TravelFrom = travelFrom;
        s.TravelTo = travelTo;
        s.TravelTurn = travelTurn;

        // worn chains use the wearers down, Gravity is the hang direction when the wearer stands on world up
        floatQ personFrame = Slot.ActiveUserRoot?.PersonFrame ?? floatQ.Identity;
        s.PersonFrame = personFrame;
        s.ExternalForce = rootParent.LocalVectorToGlobal(SelfForce.Value) + personFrame * Gravity.Value;
        s.ParticleRadius = BoneRadius.Value * scaleNow;

        GatherCollisionShapes(manager);
        // players left out, the bounds cull drops nearly all of them before the per particle loop
        StepWork = particles.Length * (8 + _staticShapeCount) / 8;

        s.Hold = float3.Zero;
        var holdSlot = _effector > 0 ? GrabberRef.Target?.Slot : null;
        s.Holding = holdSlot != null && !holdSlot.IsRemoved;
        if (s.Holding)
            s.Hold = holdSlot!.LocalPointToGlobal(GrabAnchor.Value);
        s.GrabFollow = System.Math.Clamp(GrabFollow.Value, 0f, 1f);
        s.Solve = true;
    }

    private void Simulate()
    {
        var particles = _particles!;
        var childCount = _childCounts!;
        float frameDelta = _step.FrameDelta;
        float dt = System.Math.Clamp(frameDelta, 1e-4f, MaxStepTime);
        float invDt = 1f / dt;
        // real frame time for pose velocity, a long frame is stepped short but the pose moved over all of it
        float invFrame = 1f / MathF.Max(frameDelta, 1e-4f);

        float inertia = _step.Inertia;
        float damping = _step.Damping;
        float elasticity = _step.Elasticity;
        float stiffness = _step.Stiffness;
        float inertiaForce = _step.InertiaPull;
        bool swingRoot = _step.SwingRoot;
        bool relative = _step.Relative;
        float sag = _step.Sag;
        float sagFalloff = _step.SagFalloff;
        var limit = _step.Limit;
        float limitAngle = _step.LimitAngle;
        float limitSide = _step.LimitSide;
        floatQ limitTurn = _step.LimitTurn;
        float curl = _step.Curl;
        bool stretchy = _frameStretchy;
        floatQ liveRootRot = _step.LiveRootRot;
        float3 curlAxis = liveRootRot * _step.CurlAxis;
        bool animated = _step.Animated;
        float stretchScale = _step.StretchScale;
        float3 baseDelta = _step.BaseDelta;
        bool fresh = _step.Fresh;
        bool travelOnly = _step.TravelOnly;
        float3 travelFrom = _step.TravelFrom, travelTo = _step.TravelTo;
        floatQ travelTurn = _step.TravelTurn;
        floatQ personFrame = _step.PersonFrame;
        float3 externalForce = _step.ExternalForce;
        float particleRadius = _step.ParticleRadius;

        // carry base motion through the chain, inertia = how rigidly world motion is followed
        // RelativeMotion chains ride their rest pose instead, below
        float3 carried = relative ? float3.Zero : baseDelta * inertia;
        float maxSegment = 0f;
        float maxRadius = particleRadius;
        for (int i = 1; i < particles.Length; i++)
        {
            ref var p = ref particles[i];
            float3 share = carried * p.InertiaScale;
            p.PrevPos = p.Pos + share;
            p.Pos += share;
            maxSegment = MathF.Max(maxSegment, p.Length);
            maxRadius = MathF.Max(maxRadius, particleRadius * p.RadiusScale);
        }

        PrepareCollisionShapes(maxRadius, maxSegment * stretchScale * (stretchy ? MathF.Min(1f + _frameMaxStretch, 3f) : 1f));

        float3 hold = _step.Hold;
        bool holding = _step.Holding;

        for (int i = 1; i < particles.Length; i++)
        {
            ref var p = ref particles[i];
            int parent = p.ParentIndex;
            float segLength = p.Length * stretchScale;
            if (stretchy)
            {
                segLength *= p.LengthScale;
                p.RestLength = segLength;
            }
            bool parentTurns = Turns(i, parent, childCount, swingRoot);
            if (animated)
                p.AnimFrame = particles[parent].AnimFrame * p.AnimLocal;

            p.Pinned = !parentTurns;
            if (!parentTurns)
            {
                p.RestNow = particles[parent].Frame * p.RestDirParentSpace * segLength;
                var carry = parent == 0 && _rootTurner > 0 ? particles[0].Rot : particles[parent].Frame;
                p.Pos = particles[parent].Pos + carry * p.RestDirParentSpace * segLength;
                p.Vel = relative ? float3.Zero : (p.Pos - p.PrevPos) * invDt;
                p.RestVel = fresh ? float3.Zero : (p.Pos - p.PrevRest) * invFrame;
                p.TravelVel = float3.Zero;
                p.PrevRest = p.Pos;
                p.SolvedLength = segLength;
                Settle(particles, i, false);
                continue;
            }

            float3 restOffset;
            if (animated)
            {
                // rest pose as animated this frame, built down from the root
                restOffset = particles[parent].AnimFrame * p.RestDirParentSpace * segLength;
                if (p.RotationRoot > 0)
                    restOffset = particles[p.RotationRoot].RotOffset * restOffset;
            }
            else
            {
                floatQ restFrame = p.RotationRoot > 0
                    ? particles[p.RotationRoot].RotOffset * liveRootRot
                    : liveRootRot;
                restOffset = restFrame * p.RestOffsetRootSpace * stretchScale;
            }

            if (curl != 0f && p.CurlTurns != 0f)
                restOffset = floatQ.AxisAngle(curlAxis, curl * p.CurlTurns) * restOffset;

            p.RestNow = restOffset;
            if (p.Held)
                p.RotOffset = Lumora.Core.Components.Avatar.IK.FabrikSolver.FromToRotation(restOffset, p.Pos - particles[parent].Pos);

            if (sag != 0f && p.GravityScale != 0f)
                restOffset = Lean(restOffset, p.Pos - particles[parent].Pos, sag * p.GravityScale, sagFalloff, personFrame * float3.Down);
            float3 restTarget = particles[parent].Pos + restOffset;
            if (fresh)
            {
                p.PrevRest = restTarget;
                p.RestVel = float3.Zero;
                p.TravelVel = float3.Zero;
            }

            if (relative)
            {
                float3 ride = restTarget - p.PrevRest;
                float3 restVel = ride * invFrame;
                p.Pos += ride;
                p.PrevPos = p.Pos;
                float kept = 1f - System.Math.Clamp(inertia * p.InertiaScale, 0f, 1f);
                if (travelOnly)
                {
                    // Inertia only scales the travels change of speed, the bodys own motion counts in full
                    float3 travelled = travelTo + travelTurn * (p.PrevRest - travelFrom);
                    float3 travelVel = (travelled - p.PrevRest) * invFrame;
                    p.Vel -= (travelVel - p.TravelVel) * kept + (restVel - travelVel) - (p.RestVel - p.TravelVel);
                    p.TravelVel = travelVel;
                }
                else
                {
                    p.Vel -= (restVel - p.RestVel) * kept;
                }
                p.PrevRest = restTarget;
                p.RestVel = restVel;
            }

            // damping is e^(-damping x time), frame-rate independent. a long frame steps in pieces of about 1/60 s
            // one long step overshoots rest and the chain whips like mad. frames at 48 fps and up take a single step -xlinka
            float pull = elasticity * p.ElasticityScale;
            float3 baseForce = baseDelta * invDt * inertiaForce;
            float3 outerForce = externalForce * p.GravityScale;
            int steps = System.Math.Clamp((int)MathF.Ceiling(MathF.Max(dt * 60f - 0.25f, dt * MathF.Sqrt(pull) / 1.2f)), 1, MaxSteps);
            float step = dt / steps;
            float keep = MathF.Exp(-damping * p.DampingScale * step);
            // caught bone pulls toward the hand, GrabFollow closes its share of the gap on top
            float3 aim = i == _effector && holding ? hold : restTarget;
            for (int s = 0; s < steps; s++)
            {
                float3 force = (aim - p.Pos) * pull + baseForce + outerForce;
                p.Vel *= keep;
                p.Vel += force * step;
                p.Pos += p.Vel * step;
            }
            float3 integrated = p.Pos;

            if (!p.Held)
            {
                // stiffness = hard clamp on deviation from the rest target
                float stiffnessRange = 1f - System.Math.Clamp(stiffness * p.StiffnessScale, 0f, 1f);
                if (stiffnessRange < 1f)
                {
                    float3 toRest = restTarget - p.Pos;
                    float dist = toRest.Length;
                    float allowed = segLength * stiffnessRange * 2f;
                    if (dist > allowed && dist > 1e-6f)
                        p.Pos += toRest / dist * (dist - allowed);
                }

                // limit belongs to the parent bone, this particle is where that bone points
                if (limit != SpringChainLimit.None)
                {
                    ref var owner = ref particles[parent];
                    float scale = owner.LimitScale;
                    floatQ turn = owner.LimitTurnScale == 1f ? limitTurn : floatQ.Slerp(floatQ.Identity, limitTurn, owner.LimitTurnScale);
                    floatQ limitFrame = owner.Frame * turn;
                    // the limit sits round the curled rest, this joints own share of the curl turned into its frame
                    float3 limitAxis = p.RestDirParentSpace;
                    if (curl != 0f && p.CurlShare != 0f)
                        limitAxis = limitFrame.Inverse * (floatQ.AxisAngle(curlAxis, curl * p.CurlShare) * (limitFrame * limitAxis));
                    ApplyLimit(ref p.Pos, particles[parent].Pos, limitFrame, limitAxis,
                        limit, limitAngle * scale, limitSide * owner.LimitSideScale);
                }

                if (stretchy)
                {
                    float most = segLength * _frameMaxStretch * p.StretchScale;
                    float least = segLength * MathF.Min(_frameMaxSquish * p.SquishScale, MaxSquishShare);
                    float was = p.Deviation;
                    float now = (p.Pos - particles[parent].Pos).Length - segLength;
                    float back = was >= 0f ? System.Math.Clamp(now, 0f, was) : System.Math.Clamp(now, was, 0f);
                    float motion = System.Math.Clamp(_frameStretchMotion * p.MotionScale, 0f, 1f);
                    float length = segLength + System.Math.Clamp(back + (now - back) * motion, -least, most);

                    float3 free = p.Pos;
                    ResolveCollisions(ref p.Pos, particles[parent].Pos, particleRadius * p.RadiusScale);
                    if (p.Pos != free && MathF.Abs(was) > segLength * LengthTolerance)
                    {
                        length = System.Math.Clamp((p.Pos - particles[parent].Pos).Length, segLength - least, segLength + most);
                        FixLength(particles, i, parent, length);
                    }
                    else
                    {
                        FixLength(particles, i, parent, length);
                    }
                    if (_frameShapeCount > 0)
                    {
                        float3 turned = p.Pos;
                        ResolveCollisions(ref p.Pos, particles[parent].Pos, particleRadius * p.RadiusScale);
                        if (p.Pos != turned)
                        {
                            length = System.Math.Clamp((p.Pos - particles[parent].Pos).Length, segLength - least, segLength + most);
                            FixLength(particles, i, parent, length);
                        }
                    }
                    if (_frameInside)
                        KeepInside(ref p.Pos, particles[parent].Pos, length, particleRadius * p.RadiusScale);
                    p.SolvedLength = length;
                }
                else
                {
                    ResolveCollisions(ref p.Pos, particles[parent].Pos, particleRadius * p.RadiusScale);

                    FixLength(particles, i, parent, segLength);
                    if (_frameInside)
                        KeepInside(ref p.Pos, particles[parent].Pos, segLength, particleRadius * p.RadiusScale);
                }
            }

            // corrections come out of the velocity too or a chain held at its limit shakes like hell at the frame rate
            // only the part heading into the correction goes, sliding along it stays - xlinka
            float3 pushed = p.Pos - integrated;
            float pushedLength = pushed.Length;
            if (pushedLength > 1e-6f)
            {
                float3 normal = pushed / pushedLength;
                float into = float3.Dot(p.Vel, normal);
                if (into < 0f)
                    p.Vel -= normal * into;
            }

            // clamp velocity to actual travel so corrections can't inject energy
            float travel = (p.Pos - p.PrevPos).Length * invDt;
            if (p.Vel.Length > travel * 2f)
                p.Vel = p.Vel.LengthSquared > 1e-12f ? p.Vel.Normalized * (travel * 2f) : float3.Zero;

            Settle(particles, i, parentTurns);
        }

        if (_effector > 0)
            SolveHeld(particles, stretchScale, particleRadius, dt);

        if (stretchy)
        {
            for (int i = 1; i < particles.Length; i++)
                particles[i].Deviation = (particles[i].Pos - particles[particles[i].ParentIndex].Pos).Length - particles[i].RestLength;
        }
    }

    // squish floor as a share of rest length, a zero-length bone points nowhere
    private const float MaxSquishShare = 0.99f;

    // held pass rounds on a stretchy chain
    private const int HeldRounds = 4;

    // whether the parent bone turns toward this particle. a single-child parent does unless its a holding root
    // a root following its first child or the middle of its children turns toward that one only
    private bool Turns(int index, int parent, int[] childCount, bool swingRoot)
    {
        if (parent == 0 && _rootTurner > 0)
            return index == _rootTurner;
        return childCount[parent] == 1 && (parent > 0 || swingRoot);
    }

    // travel frame = the wearing user, else the object its part of
    private Slot? TravelFrame()
    {
        ulong frame = World?.Time.UpdateIndex ?? 0;
        if (_travelSlot != null && !_travelSlot.IsDestroyed && frame - _travelCheckedFrame < 60)
            return _travelSlot;
        _travelCheckedFrame = frame;
        var slot = Slot;
        if (slot == null)
            return _travelSlot = null;
        var user = slot.ActiveUserRoot?.Slot;
        if (user != null)
            return _travelSlot = user;
        for (var s = slot; s != null; s = s.Parent)
            if (s.GetComponent<ObjectRoot>() != null)
                return _travelSlot = s;
        return _travelSlot = null;
    }

    // once a parents only child is placed aim its rest child direction at it and carry the turn down as the childs
    // frame, a parent that doesnt turn keeps its frame
    private static void Settle(Particle[] particles, int index, bool parentTurns)
    {
        ref var p = ref particles[index];
        int parent = p.ParentIndex;
        if (parentTurns)
        {
            var frame = particles[parent].Frame;
            float3 restDir = frame * p.RestDirParentSpace;
            float3 simDir = p.Pos - particles[parent].Pos;
            particles[parent].Rot = simDir.LengthSquared > 1e-10f && restDir.LengthSquared > 1e-10f
                ? Lumora.Core.Components.Avatar.IK.FabrikSolver.FromToRotation(restDir, simDir.Normalized) * frame
                : frame;
        }
        p.Frame = particles[parent].Rot * p.AnimLocal;
        p.Rot = p.Frame;
    }

    // bone still holding the chains own write keeps its old rest or the swing piles up frame on frame
    private bool ReadAnimatedRest(Particle[] particles)
    {
        bool follow = FollowAnimation.Value;
        bool any = false;
        for (int i = 1; i < particles.Length; i++)
        {
            ref var p = ref particles[i];
            var bone = p.Bone;
            if (bone == null)
                continue;
            var local = bone.LocalRotation;
            if (!follow && !local.IsDriven)
            {
                p.AnimLocal = p.RestRotParentSpace;
                p.RestTurnNow = p.RestLocalRot;
                continue;
            }
            any = true;
            if (!p.HasWritten || local.Value != p.WrittenLocal)
            {
                p.AnimLocal = p.HelperTurn * local.Value;
                p.RestTurnNow = local.Value;
            }
        }
        return any;
    }

    private static float3 Lean(float3 offset, float3 current, float amount, float falloff, in float3 down)
    {
        float length = offset.Length;
        if (length < 1e-8f)
            return offset;
        float3 dir = offset / length;
        if (falloff > 0f && current.LengthSquared > 1e-12f)
            amount *= 1f - falloff * MathF.Max(0f, float3.Dot(current.Normalized, dir));
        float share = MathF.Min(MathF.Abs(amount), 1f);
        float3 toward = amount >= 0f ? down : -down;
        float cos = System.Math.Clamp(float3.Dot(dir, toward), -1f, 1f);
        if (share < 1e-5f || cos > 0.99999f)
            return offset;
        float3 axis = float3.Cross(dir, toward);
        if (axis.LengthSquared < 1e-10f)
            axis = float3.Cross(dir, float3.Right);
        if (axis.LengthSquared < 1e-10f)
            axis = float3.Cross(dir, float3.Forward);
        return floatQ.AxisAngle(axis, MathF.Acos(cos) * share) * offset;
    }

    // worked in the limits frame, rest direction is the axis and the frames X and Z perpendicular to it are the hinge
    // and polar axes
    private static void ApplyLimit(ref float3 position, float3 anchor, floatQ frame, float3 axis,
        SpringChainLimit shape, float angle, float side)
    {
        float3 delta = position - anchor;
        float length = delta.Length;
        if (length < 1e-7f || axis.LengthSquared < 1e-10f)
            return;
        float3 local = frame.Inverse * (delta / length);
        float3 b = axis.Normalized;
        float3 x = float3.Right - b * float3.Dot(float3.Right, b);
        if (x.LengthSquared < 1e-6f)
            x = float3.Forward - b * float3.Dot(float3.Forward, b);
        x = x.Normalized;
        float3 z = float3.Cross(x, b);
        float along = float3.Dot(local, b);
        float px = float3.Dot(local, x);
        float pz = float3.Dot(local, z);

        float3 limited;
        switch (shape)
        {
            case SpringChainLimit.Cone:
                {
                    float sideways = MathF.Sqrt(px * px + pz * pz);
                    if (MathF.Atan2(sideways, along) <= angle)
                        return;
                    float3 away = sideways > 1e-6f ? (x * px + z * pz) / sideways : z;
                    limited = b * MathF.Cos(angle) + away * MathF.Sin(angle);
                    break;
                }
            case SpringChainLimit.Hinge:
                {
                    float turn = System.Math.Clamp(MathF.Atan2(pz, along), -angle, angle);
                    limited = b * MathF.Cos(turn) + z * MathF.Sin(turn);
                    break;
                }
            default:
                {
                    float pitch = MathF.Atan2(pz, along);
                    float yaw = MathF.Asin(System.Math.Clamp(px, -1f, 1f));
                    if (MathF.Abs(pitch) <= angle && MathF.Abs(yaw) <= side)
                        return;
                    pitch = System.Math.Clamp(pitch, -angle, angle);
                    yaw = System.Math.Clamp(yaw, -side, side);
                    limited = (b * MathF.Cos(pitch) + z * MathF.Sin(pitch)) * MathF.Cos(yaw) + x * MathF.Sin(yaw);
                    break;
                }
        }
        position = anchor + frame * limited * length;
    }

    private void SolveHeld(Particle[] particles, float stretchScale, float particleRadius, float dt)
    {
        if (!_step.Holding || particles[_effector].Pinned)
            return;

        float3 hold = _step.Hold;
        float follow = _step.GrabFollow;
        particles[_effector].Pos = follow >= 1f
            ? hold
            : hold + (particles[_effector].Pos - hold) * MathF.Pow(1f - follow, dt * 60f);

        if (_frameStretchy)
        {
            SolveHeldStretching(particles, particleRadius);
            return;
        }

        for (int i = _effector; i > 0; i--)
        {
            if (!particles[i].Held)
                continue;
            int parent = particles[i].ParentIndex;
            if (parent <= 0 || particles[parent].Pinned)
                continue; // root and pinned particles stay where the skeleton put them
            FixLength(particles, parent, i, particles[i].Length * stretchScale);
        }

        for (int i = 1; i < particles.Length; i++)
        {
            if (particles[i].Pinned)
                continue;
            ResolveCollisions(ref particles[i].Pos, particles[particles[i].ParentIndex].Pos, particleRadius * particles[i].RadiusScale);
            FixLength(particles, i, particles[i].ParentIndex, particles[i].Length * stretchScale);
            if (_frameInside)
                KeepInside(ref particles[i].Pos, particles[particles[i].ParentIndex].Pos, particles[i].Length * stretchScale, particleRadius * particles[i].RadiusScale);
        }
    }

    private void SolveHeldStretching(Particle[] particles, float particleRadius)
    {
        float3 target = particles[_effector].Pos;
        int anchor = _effector;
        while (anchor > 0 && !particles[anchor].Pinned)
            anchor = particles[anchor].ParentIndex;
        float rest = 0f;
        for (int i = _effector; i != anchor; i = particles[i].ParentIndex)
            rest += particles[i].RestLength;
        float reach = (target - particles[anchor].Pos).Length;
        float share = 1f;
        if (reach > rest && rest > 1e-7f)
        {
            share = reach / rest;
            for (int pass = 0; pass < 8; pass++)
            {
                float capped = 0f, free = 0f;
                for (int i = _effector; i != anchor; i = particles[i].ParentIndex)
                {
                    float most = 1f + _frameMaxStretch * particles[i].StretchScale;
                    if (most <= share)
                        capped += particles[i].RestLength * most;
                    else
                        free += particles[i].RestLength;
                }
                if (free <= 1e-7f)
                    break;
                float next = (reach - capped) / free;
                if (MathF.Abs(next - share) < 1e-5f)
                    break;
                share = next;
            }
        }
        for (int i = _effector; i != anchor; i = particles[i].ParentIndex)
            particles[i].SolvedLength = particles[i].RestLength * MathF.Min(share, 1f + _frameMaxStretch * particles[i].StretchScale);

        for (int round = 0; round < HeldRounds; round++)
        {
            particles[_effector].Pos = target;
            for (int i = _effector; i > 0; i--)
            {
                if (!particles[i].Held)
                    continue;
                int parent = particles[i].ParentIndex;
                if (parent <= 0 || particles[parent].Pinned)
                    continue;
                FixLength(particles, parent, i, particles[i].SolvedLength);
            }
            if (round == HeldRounds - 1)
                break;
            for (int i = 1; i <= _effector; i++)
                if (particles[i].Held && !particles[i].Pinned)
                    FixLength(particles, i, particles[i].ParentIndex, particles[i].SolvedLength);
        }

        for (int i = 1; i < particles.Length; i++)
        {
            if (particles[i].Pinned)
                continue;
            int parent = particles[i].ParentIndex;
            ResolveCollisions(ref particles[i].Pos, particles[parent].Pos, particleRadius * particles[i].RadiusScale);
            FixLength(particles, i, parent, particles[i].SolvedLength);
            if (_frameInside)
                KeepInside(ref particles[i].Pos, particles[parent].Pos, particles[i].SolvedLength, particleRadius * particles[i].RadiusScale);
        }
    }

    // moves index to exactly length from anchor, anchor untouched
    private static void FixLength(Particle[] particles, int index, int anchor, float length)
    {
        float3 delta = particles[index].Pos - particles[anchor].Pos;
        float distance = delta.Length;
        if (distance > 1e-6f)
            particles[index].Pos += delta / distance * (length - distance);
    }

    // COLLISION SNAPSHOT
    // once per frame into a flat array so the per-particle pass never touches a slot, sync field or interface call -xlinka
    private User? _frameWearer;
    private bool _frameCollidePlayers;
    private bool _frameCollideOwn;
    private bool _frameCollideOwnHands;
    private bool _frameInside;

    private SpringColliderShape[] _frameShapes = Array.Empty<SpringColliderShape>();
    private int _frameShapeCount;

    // cull slack on the chains bounds. a particle cant move much more than a segment per step, the length constraint
    // yanks it back, and a collider is a hand at arm speed
    // 0.25 m on top of both is 15 m/s closing speed at 60Hz, nothing on a body does that
    private const float BroadphaseMotionMargin = 0.25f;

    // shapes come out of their slots here on the world thread, which ones are near enough to test is only known once
    // the solve has moved the particles so the cull waits for it
    private SpringColliderShape[] _staticShapes = Array.Empty<SpringColliderShape>();
    private int _staticShapeCount;

    private void GatherCollisionShapes(SpringChainManager manager)
    {
        _staticShapeCount = 0;
        int staticCount = Colliders.Count;
        int playerCount = (_frameCollidePlayers || _frameCollideOwn || _frameCollideOwnHands) ? manager.PlayerColliderCount : 0;
        _step.PlayerCount = playerCount;
        _step.Players = playerCount > 0 ? manager.PlayerColliders : null;
        int capacity = staticCount + playerCount;
        if (capacity == 0)
            return;
        if (_frameShapes.Length < capacity)
            Array.Resize(ref _frameShapes, System.Math.Max(capacity, 8));
        if (staticCount == 0)
            return;
        if (_staticShapes.Length < staticCount)
            Array.Resize(ref _staticShapes, System.Math.Max(staticCount, 4));
        for (int i = 0; i < staticCount; i++)
        {
            var collider = Colliders[i];
            if (collider == null || !manager.TryGetShape(collider, out var shape))
                continue;
            _staticShapes[_staticShapeCount++] = shape;
        }
    }

    private void PrepareCollisionShapes(float particleRadius, float maxSegment)
    {
        _frameShapeCount = 0;
        _frameInside = false;

        int staticCount = _staticShapeCount;
        int playerCount = _step.PlayerCount;
        if (staticCount + playerCount == 0)
            return;

        var particles = _particles!;
        var min = particles[0].Pos;
        var max = min;
        for (int i = 1; i < particles.Length; i++)
        {
            var p = particles[i].Pos;
            min.x = MathF.Min(min.x, p.x); min.y = MathF.Min(min.y, p.y); min.z = MathF.Min(min.z, p.z);
            max.x = MathF.Max(max.x, p.x); max.y = MathF.Max(max.y, p.y); max.z = MathF.Max(max.z, p.z);
        }
        float margin = particleRadius + maxSegment + BroadphaseMotionMargin;

        for (int i = 0; i < staticCount; i++)
        {
            ref var shape = ref _staticShapes[i];
            // Inside shapes skip the cull, they have to reach bones wherever they strayed
            if (!shape.Inside && !shape.BoundsOverlap(in min, in max, margin))
                continue;
            _frameInside |= shape.Inside;
            _frameShapes[_frameShapeCount++] = shape;
        }

        if (playerCount == 0)
            return;

        var players = _step.Players!;
        for (int i = 0; i < playerCount; i++)
        {
            ref var shape = ref players[i];
            if (shape.SoftBodyOnly)
                continue;
            bool mine = _frameWearer != null && ReferenceEquals(shape.Owner, _frameWearer);
            if (mine ? !(_frameCollideOwn || _frameCollideOwnHands && !shape.Head) : !_frameCollidePlayers)
                continue;
            if (!shape.BoundsOverlap(in min, in max, margin))
                continue;
            _frameShapes[_frameShapeCount++] = shape;
        }
    }

    private void ResolveCollisions(ref float3 position, in float3 anchor, float particleRadius)
    {
        var shapes = _frameShapes;
        for (int i = 0; i < _frameShapeCount; i++)
            shapes[i].Resolve(ref position, in anchor, particleRadius);
    }

    private void KeepInside(ref float3 position, in float3 anchor, float length, float particleRadius)
    {
        var shapes = _frameShapes;
        for (int i = 0; i < _frameShapeCount; i++)
            if (shapes[i].Inside)
                shapes[i].KeepInside(ref position, in anchor, length, particleRadius);
    }

    // the solve settles every turn as it goes but a held chain gets moved again after so its turns get redone from
    // where it ended up
    private void Resettle()
    {
        var particles = _particles!;
        var childCount = _childCounts!;
        bool swingRoot = _step.SwingRoot;
        particles[0].Rot = particles[0].Frame;
        for (int i = 1; i < particles.Length; i++)
        {
            int parent = particles[i].ParentIndex;
            Settle(particles, i, Turns(i, parent, childCount, swingRoot));
        }
    }

    private void WriteBones()
    {
        var particles = _particles!;
        bool swingRoot = _step.SwingRoot;

        for (int i = swingRoot ? 0 : 1; i < particles.Length; i++)
        {
            var bone = particles[i].Bone;
            if (bone != null && !bone.IsDestroyed)
            {
                bone.SetGlobalRotationSilently(particles[i].Rot);
                particles[i].WrittenLocal = bone.LocalRotation.Value;
                particles[i].HasWritten = true;
            }
        }

        var root = particles[0].Bone;
        _rootWritten = swingRoot && root != null && !root.IsDestroyed;
        if (_rootWritten)
            _rootWrittenLocalRot = root!.LocalRotation.Value;

        if (_frameStretchy)
            WriteLengths(particles);
    }

    // a stretched or squished bone moves its child along the childs rest offset by the same share, silently like the
    // turns, and a bone back at rest length gets its position restored once then left alone so a chain at rest
    // writes no positions - xlinka
    private void WriteLengths(Particle[] particles)
    {
        bool any = false;
        for (int i = 1; i < particles.Length; i++)
        {
            ref var p = ref particles[i];
            var bone = p.Bone;
            if (bone == null || bone.IsDestroyed)
                continue;
            float rest = p.RestLength;
            float share = rest > 1e-7f ? (p.Pos - particles[p.ParentIndex].Pos).Length / rest : 1f;
            if (MathF.Abs(share - 1f) < LengthTolerance)
            {
                if (p.PosWritten)
                {
                    bone.LocalPosition.SetValueSilently(p.RestLocalPos, change: true);
                    p.PosWritten = false;
                }
                continue;
            }
            bone.LocalPosition.SetValueSilently(p.RestLocalPos * share, change: true);
            p.WrittenLocalPos = bone.LocalPosition.Value;
            p.PosWritten = true;
            any = true;
        }
        _lengthsWritten = any;
    }

    // within this share of rest length counts as at rest
    private const float LengthTolerance = 1e-4f;

    // each bones rest offset from its parent this frame, as captured or whatever an animation or constraint last
    // wrote, never the chains own write
    // rest length follows it
    private static void ReadRestPositions(Particle[] particles)
    {
        for (int i = 1; i < particles.Length; i++)
        {
            ref var p = ref particles[i];
            var bone = p.Bone;
            if (bone == null || bone.IsDestroyed)
            {
                p.LengthScale = 1f;
                continue;
            }
            var local = bone.LocalPosition.Value;
            if (!p.PosWritten || local != p.WrittenLocalPos)
            {
                p.RestLocalPos = local;
                p.PosWritten = false;
            }
            p.LengthScale = p.CaptureLocalLength > 1e-7f ? p.RestLocalPos.Length / p.CaptureLocalLength : 1f;
        }
    }

    // dont bake the fucking swing into rest on every rebuild
    // undo only turns this chain last wrote and leave external edits alone
    // animated bones need their drivers latest pose - xlinka
    private void RestoreTurns()
    {
        var particles = _particles;
        if (particles == null)
            return;
        for (int i = 0; i < particles.Length; i++)
        {
            ref var p = ref particles[i];
            if (!p.HasWritten)
                continue;
            p.HasWritten = false;
            var bone = p.Bone;
            if (bone != null && !bone.IsDestroyed && bone.LocalRotation.Value == p.WrittenLocal)
                bone.LocalRotation.SetValueSilently(i == 0 ? _rootRestLocalRot : p.RestTurnNow, change: true);
        }
    }

    // puts back positions on bones the chain stretched or squished, for a chain that stops, goes off, pauses at range,
    // rebuilds or goes away, or has stretch and squish turned off
    // positions something else wrote since are left alone
    private void RestoreLengths()
    {
        if (!_lengthsWritten)
            return;
        _lengthsWritten = false;
        var particles = _particles;
        if (particles == null)
            return;
        for (int i = 1; i < particles.Length; i++)
        {
            ref var p = ref particles[i];
            if (!p.PosWritten)
                continue;
            p.PosWritten = false;
            var bone = p.Bone;
            if (bone != null && !bone.IsDestroyed && bone.LocalPosition.Value == p.WrittenLocalPos)
                bone.LocalPosition.SetValueSilently(p.RestLocalPos, change: true);
        }
    }

    // REST POSE
    // what a capture reads below the root, each bone and the slots between it and the chain bone above it
    // a held root is the skeletons and the shape is read against it so it only counts when the chain turns it - xlinka
    private List<Slot> RestSlots(List<Slot> bones)
    {
        var inChain = new HashSet<Slot>(bones);
        var slots = new List<Slot>(bones.Count);
        var seen = new HashSet<Slot>();
        if (SwingRoot.Value)
        {
            slots.Add(bones[0]);
            seen.Add(bones[0]);
        }
        for (int i = 1; i < bones.Count; i++)
        {
            int mark = slots.Count;
            var at = bones[i].Parent;
            for (int depth = 0; at != null && !inChain.Contains(at) && depth < MaxHelperDepth; depth++, at = at.Parent)
            {
                if (seen.Add(at))
                    slots.Add(at);
            }
            if (at == null || !inChain.Contains(at))
            {
                for (int k = mark; k < slots.Count; k++)
                    seen.Remove(slots[k]);
                slots.RemoveRange(mark, slots.Count - mark);
            }
            if (seen.Add(bones[i]))
                slots.Add(bones[i]);
        }
        return slots;
    }

    // slots a bone can hang below the chain bone above it and still be part of the chains shape
    private const int MaxHelperDepth = 8;

    private bool RestComplete
    {
        get
        {
            int count = _restBones.Count;
            return _restParents.Count == count && _restPositions.Count == count && _restRotations.Count == count;
        }
    }

    // where each slots kept rest sits in the lists, the first for a slot named twice
    private Dictionary<Slot, int> RestLookup()
    {
        var lookup = new Dictionary<Slot, int>(_restBones.Count);
        for (int i = 0; i < _restBones.Count; i++)
        {
            if (_restBones[i] is { } slot)
                lookup.TryAdd(slot, i);
        }
        return lookup;
    }

    // made or loaded here, a machine still receiving the chain can have its bones half there and a users own
    // machine keeps the rest for what they wear -xlinka
    private bool MayStoreRest()
    {
        var world = World;
        if (world == null || Slot == null)
            return false;
        var wearer = Slot.ActiveUserRoot?.ActiveUser;
        if (wearer != null && wearer != world.LocalUser)
            return false;
        return IsMintedHere || Slot.IsUnderLocalUser;
    }

    // stored on first build on the machine allowed to, see MayStoreRest, before any swing
    // old saves without a stored rest carry that saves bloody swing in the bones
    // a bone still at the skeletons import pose takes the import turn
    // animated bones keep their place too, a capture reads lengths from them - xlinka
    private void StoreRest(List<Slot> bones, List<Slot> restSlots)
    {
        if (!MayStoreRest())
            return;
        bool complete = RestComplete;
        bool beforeKept = Root.ValueCameFromData && !_restBones.ValueCameFromData;
        bool changed = !complete && _restBones.Count > 0;
        Dictionary<Slot, float4x4>? imported = null;
        var lookup = complete ? RestLookup() : null;
        var entries = new List<(Slot Slot, Slot Parent, float3 Position, floatQ Rotation)>();
        foreach (var slot in restSlots)
        {
            var parent = slot.Parent;
            if (parent == null)
                continue;
            if (lookup != null && lookup.TryGetValue(slot, out int at) && ReferenceEquals(_restParents[at], parent))
            {
                entries.Add((slot, parent, _restPositions[at], _restRotations[at]));
                continue;
            }
            changed = true;
            var position = slot.LocalPosition.Value;
            var rotation = slot.LocalRotation.Value;
            if (beforeKept)
            {
                imported ??= ImportPoses(bones[0]);
                if (imported.TryGetValue(slot, out var pose))
                {
                    pose.Decompose(out var importPosition, out var importRotation, out _);
                    if ((importPosition - position).Length <= 1e-4f * MathF.Max(position.Length, importPosition.Length) + 1e-6f)
                        rotation = importRotation.Normalized;
                }
            }
            entries.Add((slot, parent, position, rotation));
        }
        if (!changed && entries.Count == _restBones.Count)
            return;
        _storingRest = true;
        try
        {
            _restBones.Clear();
            _restParents.Clear();
            _restPositions.Clear();
            _restRotations.Clear();
            foreach (var (slot, parent, position, rotation) in entries)
            {
                _restBones.Add(slot);
                _restParents.Add(parent);
                _restPositions.Add(position);
                _restRotations.Add(rotation);
            }
        }
        finally
        {
            _storingRest = false;
        }
    }

    // each skin bones pose as imported, from the skeletons the chain hangs under
    private static Dictionary<Slot, float4x4> ImportPoses(Slot rootBone)
    {
        var poses = new Dictionary<Slot, float4x4>();
        for (var at = rootBone; at != null; at = at.Parent)
        {
            foreach (var skeleton in at.GetComponents<SkeletonBuilder>())
            {
                int count = System.Math.Min(skeleton.BoneSlots.Count, skeleton.RestPoseTransforms.Count);
                for (int i = 0; i < count; i++)
                {
                    if (skeleton.BoneSlots[i] is { IsDestroyed: false } bone)
                        poses.TryAdd(bone, skeleton.RestPoseTransforms[i]);
                }
            }
        }
        return poses;
    }

    // puts the stored rest back on every slot that has one under its stored parent before a capture
    // the bones might hold this machines swing, a saves or copys, or the empty pose of a load still arriving
    // silent, each machine does it itself. driven values belong to the driver, animated turns get read from the bone anyway -xlinka
    private void PlaceRest(List<Slot> restSlots)
    {
        if (_restBones.Count == 0 || !RestComplete)
            return;
        var lookup = RestLookup();
        foreach (var slot in restSlots)
        {
            if (!lookup.TryGetValue(slot, out int at) || slot.Parent == null || !ReferenceEquals(_restParents[at], slot.Parent))
                continue;
            if (!slot.LocalPosition.IsDriven)
                slot.LocalPosition.SetValueSilently(_restPositions[at], change: true);
            if (!slot.LocalRotation.IsDriven)
                slot.LocalRotation.SetValueSilently(_restRotations[at], change: true);
        }
    }

    // SAVING
    // a save writes swung bones with their rest never the swing, the swing is this machines own and a load would
    // read it as rest. Slot.Save writes these in place -xlinka
    internal static Dictionary<Slot, (floatQ? Turn, float3? Position)>? RestForSave(World? world)
    {
        var chains = SpringChainManager.Existing(world)?.Chains;
        if (chains == null)
            return null;
        Dictionary<Slot, (floatQ? Turn, float3? Position)>? rest = null;
        for (int c = 0; c < chains.Count; c++)
        {
            var chain = chains[c];
            if (chain == null || chain.IsDestroyed || chain._particles is not { } particles)
                continue;
            for (int i = 0; i < particles.Length; i++)
            {
                var bone = particles[i].Bone;
                if (bone == null || bone.IsDestroyed)
                    continue;
                floatQ? turn = null;
                float3? position = null;
                if (particles[i].HasWritten && !bone.LocalRotation.IsDriven && bone.LocalRotation.Value == particles[i].WrittenLocal)
                    turn = i == 0 ? chain._rootRestLocalRot : particles[i].RestTurnNow;
                if (particles[i].PosWritten && !bone.LocalPosition.IsDriven && bone.LocalPosition.Value == particles[i].WrittenLocalPos)
                    position = particles[i].RestLocalPos;
                if (turn != null || position != null)
                    (rest ??= new Dictionary<Slot, (floatQ? Turn, float3? Position)>())[bone] = (turn, position);
            }
        }
        return rest;
    }

    // GRAB
    // a constraint not a reparent, caught particle pinned to a point in the hand each frame

    public bool IsGrabbed => GrabberRef.Target != null;

    public Grabber? Grabber => GrabberRef.Target;

    bool IGrabbable.Scalable => false;
    bool IGrabbable.Droppable => false;

    // hand only, nothing for a laser to hold at range
    bool IGrabbable.HandGrabOnly => true;

    int IGrabbable.GrabPriority => GrabPriority.Value;
    bool IGrabbable.CanBeStolen => AllowSnatch.Value;

    public int InteractionTargetPriority => InteractionPriority.Value;

    public event Action<IGrabbable>? OnLocalGrabbed;
    public event Action<IGrabbable>? OnLocalReleased;

    public InteractionDescription GetInteractionDescription(InteractionBeam laser)
    {
        bool grabbable = AllowGrab.Value && (!IsGrabbed || AllowSnatch.Value);
        return new InteractionDescription
        {
            Name = Slot?.SlotName.Value,
            Cursor = grabbable ? LaserCursor.Grab : LaserCursor.Disabled,
            ForceActivate = false,
        };
    }

    // PERMISSION GATE VIEW
    // no Transform kind, a bone grab never reparents and solved rotations are local writes that never hit the wire -xlinka

    bool IPermissionGrabSurface.AllowsGrab => !IsDestroyed && Enabled.Value && AllowGrab.Value;

    bool IPermissionGrabSurface.AllowsSteal => AllowSnatch.Value;

    IPermissionActor? IPermissionGrabSurface.CurrentHolder => GrabberRef.Target?.OwningUser;

    RefID IGrabHolderSurface.GrabHolderRefId => GrabberRef.ReferenceID;

    GrabWriteKind IPermissionGrabSurface.ClassifyGrabWrite(IPermissionTarget? member)
    {
        if (ReferenceEquals(member, GrabberRef))
            return GrabWriteKind.HolderRef;
        if (ReferenceEquals(member, GrabbedBone) || ReferenceEquals(member, GrabAnchor))
            return GrabWriteKind.GrabState;
        return GrabWriteKind.None;
    }

    public bool CanGrab(Grabber grabber)
    {
        if (IsDestroyed || !Enabled.Value || !AllowGrab.Value)
            return false;
        if (_particles == null || _particles.Length < 2)
            return false;

        var current = GrabberRef.Target;
        if (current != null)
        {
            // already held, takeable only if AllowSnatch, not already the holder and not nicking it from your own other hand
            if (!AllowSnatch.Value) return false;
            if (ReferenceEquals(current, grabber)) return false;
            var holdingUser = current.OwningUser;
            if (holdingUser != null && ReferenceEquals(holdingUser, World?.LocalUser)) return false;
        }
        return true;
    }

    // -1 when nothing is in reach. reach = particle collision radius + GrabRadius, both scaled by the avatar
    public int FindGrabbableBone(float3 point, out float distance)
    {
        distance = float.MaxValue;
        var particles = _particles;
        if (particles == null || particles.Length < 2)
            return -1;

        float scale = 1f;
        var rootBone = particles[0].Bone;
        if (rootBone != null && !rootBone.IsDestroyed)
        {
            var gs = rootBone.GlobalScale;
            scale = MathF.Max((MathF.Abs(gs.x) + MathF.Abs(gs.y) + MathF.Abs(gs.z)) / 3f, 1e-4f);
        }
        float reach = (GrabRadius.Value + BoneRadius.Value) * scale;

        int best = -1;
        float bestDistance = float.MaxValue;
        int first = GrabFirstBone.Value ? 0 : 1;
        for (int i = first; i < particles.Length; i++)
        {
            if (particles[i].Middle || particles[i].Bone == null && !GrabTips.Value)
                continue;
            if (IsBoneUngrabbable(particles[i].Bone))
                continue;

            float d = (point - particles[i].Pos).Length;
            if (d < bestDistance)
            {
                bestDistance = d;
                best = i;
            }
        }

        if (best < 0 || bestDistance > reach)
            return -1;
        distance = bestDistance;
        return best;
    }

    private bool IsBoneUngrabbable(Slot? bone)
    {
        if (bone == null || UngrabbableBones.Count == 0)
            return false;
        return UngrabbableBones.IndexOf(bone) >= 0;
    }

    // for the managers hand poll. goes through the hands Grabber so the hold is recorded there and grip release lets go
    internal bool BeginHandGrab(Grabber grabber, int bone)
    {
        _pendingGrabBone = bone;
        bool grabbed = grabber.TryGrab(this);
        _pendingGrabBone = -1;
        return grabbed;
    }

    public IGrabbable Grab(Grabber grabber, Slot holdSlot, bool suppressEvents = false)
    {
        if (!CanGrab(grabber))
            return this;

        var hand = grabber.Slot;
        if (hand == null || hand.IsRemoved)
            return this;

        int bone = _pendingGrabBone >= 0 ? _pendingGrabBone : FindGrabbableBone(hand.GlobalPosition, out _);
        if (bone <= 0 && !(bone == 0 && GrabFirstBone.Value))
            return this;
        if (_particles == null || bone >= _particles.Length)
            return this;

        var prior = GrabberRef.Target;
        if (prior != null && !ReferenceEquals(prior, grabber))
            prior.NotifyStolen(this);

        // optimistic on a client, authoritative on the host, same as a prop
        // the bypass lets a guest write the holder of a chain it doesnt own, the host still arbitrates
        using (World?.DataModelPermissions?.EnterSystemBypass())
        {
            GrabberRef.Target = grabber;
            GrabbedBone.Value = bone;
            GrabAnchor.Value = GrabSnapToHand.Value ? float3.Zero : hand.GlobalPointToLocal(_particles[bone].Pos);
        }
        _lastKnownHolder = grabber;
        _handMotion.Reset();

        UpdateEffector();
        if (!suppressEvents)
            OnLocalGrabbed?.Invoke(this);
        return this;
    }

    public void Release(Grabber grabber, bool suppressEvents = false)
    {
        // only the recorded holder can release, a stale release from a client already stolen from mustnt yank it off
        // the new holder
        if (!ReferenceEquals(GrabberRef.Target, grabber))
            return;

        using (World?.DataModelPermissions?.EnterSystemBypass())
        {
            GrabberRef.Target = null!;
            GrabbedBone.Value = -1;
        }
        _lastKnownHolder = null;

        if (!suppressEvents)
            OnLocalReleased?.Invoke(this);
    }

    // only skip during setup. a grab from another peer arrives while the ref reads as loading, of course
    // skipping those loses the release fling and the steal on every other peer -xlinka
    private void OnHolderChanged(SyncRef<Grabber> reference)
    {
        if (reference.IsInInitPhase)
            return;

        var newHolder = reference.Target;
        var oldHolder = _lastKnownHolder;
        _lastKnownHolder = newHolder;
        if (ReferenceEquals(oldHolder, newHolder))
            return;

        if (newHolder == null)
        {
            // each peer uses its own sampled hand motion, no replicated velocity, the wiggle was never synced -xlinka
            ApplyReleaseVelocity();
            _effector = -1;
            MarkHeldPath(-1);
            _handMotion.Reset();
            return;
        }

        _handMotion.Reset();

        // holder flipped while held here so the host handed it off. drop the local hold so the hand stops claiming it
        // normal release nulls the ref, handled above, so this only fires on a real steal
        if (oldHolder != null && IsLocalGrabber(oldHolder))
        {
            oldHolder.NotifyStolen(this);
            OnLocalReleased?.Invoke(this);
        }
    }

    private bool IsLocalGrabber(Grabber grabber)
    {
        var owner = grabber.OwningUser;
        return owner != null && ReferenceEquals(owner, World?.LocalUser);
    }

    private void UpdateEffector()
    {
        int wanted = GrabberRef.Target == null ? -1 : GrabbedBone.Value;
        if (_particles == null || wanted >= _particles.Length)
            wanted = -1;
        if (wanted == _effector)
            return;
        _effector = wanted;
        MarkHeldPath(wanted);
    }

    private void MarkHeldPath(int effector)
    {
        var particles = _particles;
        if (particles == null)
            return;

        for (int i = 0; i < particles.Length; i++)
        {
            particles[i].Held = false;
            particles[i].RotationRoot = 0;
            particles[i].RotOffset = floatQ.Identity;
        }
        if (effector < 0)
            return;

        for (int i = effector; i >= 0; i = particles[i].ParentIndex)
        {
            particles[i].Held = true;
            if (particles[i].ParentIndex < 0)
                break;
        }

        // off-path particles inherit the nearest held ancestor so side branches and the tail past the hand swing
        // with whatever is holding them
        for (int i = 1; i < particles.Length; i++)
        {
            if (particles[i].Held)
                continue;
            int parent = particles[i].ParentIndex;
            if (parent < 0)
                continue;
            particles[i].RotationRoot = particles[parent].Held ? parent : particles[parent].RotationRoot;
        }
    }

    private void SampleHandMotion()
    {
        if (_effector < 0)
            return;
        var hand = GrabberRef.Target?.Slot;
        if (hand == null || hand.IsRemoved)
            return;
        _handMotion.Sample(World?.Time.TotalTime ?? 0d, hand.GlobalPosition);
    }

    private void ApplyReleaseVelocity()
    {
        if (_particles == null || _effector < 0 || _effector >= _particles.Length)
            return;
        if (!_handMotion.Evaluate(out float3 velocity))
            return;

        velocity *= ReleaseVelocityScale.Value;
        if (velocity.LengthSquared < 1e-8f)
            return;

        // seeded onto the path the hand was dragging, the rest of the chain picks it up through the segment
        // constraints over the next few frames, like a rope
        bool relative = RelativeMotion.Value;
        for (int i = 0; i <= _effector && i < _particles.Length; i++)
        {
            if (_particles[i].Held && i > 0)
                _particles[i].Vel = relative ? velocity - _particles[i].RestVel : velocity;
        }
    }

    // slipping and release distance, runs after the solve so it sees final positions
    private void HandleGrabbing()
    {
        var grabber = GrabberRef.Target;
        if (grabber == null || _effector <= 0 || _particles == null)
            return;
        if (!IsLocalGrabber(grabber))
            return; // the holding peer owns these decisions

        var hand = grabber.Slot;
        if (hand == null || hand.IsRemoved)
            return;

        float3 anchor = hand.LocalPointToGlobal(GrabAnchor.Value);
        float distance = (_particles[_effector].Pos - anchor).Length;

        if (GrabSlides.Value)
        {
            int next = System.Math.Min(_effector + 1, _particles.Length - 1);
            int previous = System.Math.Max(_effector - 1, 1);
            int slipTo = _effector;
            float nextDistance = (_particles[next].Pos - anchor).Length;
            float previousDistance = (_particles[previous].Pos - anchor).Length;
            if (nextDistance < distance && !_particles[next].Middle && !IsBoneUngrabbable(_particles[next].Bone))
            {
                slipTo = next;
                distance = nextDistance;
            }
            if (previousDistance < distance && !_particles[previous].Middle && !IsBoneUngrabbable(_particles[previous].Bone))
            {
                slipTo = previous;
                distance = previousDistance;
            }
            if (slipTo != _effector)
            {
                using (World?.DataModelPermissions?.EnterSystemBypass())
                    GrabbedBone.Value = slipTo;
                UpdateEffector();
            }
        }

        float scale = 1f;
        var rootBone = _particles[0].Bone;
        if (rootBone != null && !rootBone.IsDestroyed)
        {
            var gs = rootBone.GlobalScale;
            scale = MathF.Max((MathF.Abs(gs.x) + MathF.Abs(gs.y) + MathF.Abs(gs.z)) / 3f, 1e-4f);
        }

        if (distance > GrabBreakDistance.Value * scale)
            grabber.Release(this);
    }

    // release velocity isnt the last frames delta, the button press comes with a hand jerk -xlinka
    private sealed class HandMotion
    {
        private const int Capacity = 8;
        private const float WindowSeconds = 0.12f;
        private const float MinStep = 1e-5f;

        private readonly double[] _time = new double[Capacity];
        private readonly float3[] _position = new float3[Capacity];
        private int _count;
        private int _next;

        public void Reset()
        {
            _count = 0;
            _next = 0;
        }

        public void Sample(double time, in float3 position)
        {
            if (_count > 0 && time - _time[(_next - 1 + Capacity) % Capacity] < MinStep)
                return;
            _time[_next] = time;
            _position[_next] = position;
            _next = (_next + 1) % Capacity;
            if (_count < Capacity)
                _count++;
        }

        public bool Evaluate(out float3 velocity)
        {
            velocity = float3.Zero;
            if (_count < 2)
                return false;

            int oldest = (_next - _count + Capacity) % Capacity;
            double newest = _time[(_next - 1 + Capacity) % Capacity];

            float3 sum = float3.Zero;
            float total = 0f;
            for (int i = 0; i < _count - 1; i++)
            {
                int a = (oldest + i) % Capacity;
                int b = (oldest + i + 1) % Capacity;
                if (newest - _time[a] > WindowSeconds)
                    continue;
                float dt = (float)(_time[b] - _time[a]);
                if (dt < MinStep)
                    continue;
                sum += _position[b] - _position[a];
                total += dt;
            }

            if (total <= 0f)
                return false;
            velocity = sum / total;
            return true;
        }
    }
}
