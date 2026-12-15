// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using Lumora.Core.Components.Avatar.IK;
using Lumora.Core.Input;
using Lumora.Core.Math;
using Lumora.Script;
using LumoraLogger = Lumora.Core.Logging.Logger;

namespace Lumora.Core.Components.Avatar;

// replaces AvatarIK on this slot, never both. same bones, phase and order, unstable sort, pose flickers like shit
// the branch lives at the three ATTACH sites, a sweep in here is an attach/destroy race once per equip -xlinka
[ComponentCategory("Users/Avatar")]
[DefaultUpdateOrder(1000)]
public class QuadrupedIK : Component, IAvatarEquipReceiver
{
    private readonly QuadrupedIKSolver _solver = new();
    private readonly QuadrupedGait _gait = new();
    private readonly ProceduralGrounding _grounding = new();
    private readonly BodyCarrier _carrier = new();

    public readonly SyncRef<SkeletonBuilder> Skeleton = new();
    public readonly SyncRef<QuadrupedRig> Rig = new();
    public readonly SyncRef<UserRoot> UserRoot = new();

    [Group("General")]
    public readonly Sync<bool> IKEnabled = new();
    public readonly Sync<bool> UseProceduralGait = new();
    public readonly Sync<float> PawIKWeight = new();
    [Quantity(typeof(DistanceKind))]
    public readonly Sync<float> BodyLength = new();

    // how much the wearer's crouch lowers the animal, and how far down it may go
    public readonly Sync<float> CrouchFollow = new();

    // lowest paw bone to the bottom of the mesh. the solver plants bones not pads, so fur or pads below the bone
    // float by this much
    // measured from the mesh at rest capture, non-zero overrides
    [Quantity(typeof(DistanceKind))]
    public readonly Sync<float> SoleOffset = new();
    public readonly Sync<float> MinCrouchScale = new();
    public readonly Sync<float> HeightCompensation = new();

    [Group("Gait")]
    public readonly Sync<QuadGaitMode> GaitMode = new();
    public readonly Sync<float> StrideLength = new();
    public readonly Sync<float> DutyFactor = new();
    public readonly Sync<float> StepHeight = new();
    public readonly Sync<float> StepThreshold = new();
    [Quantity(typeof(AngleKind), "°", Stored = "deg")]
    public readonly Sync<float> StepAngleThreshold = new();
    // seconds of velocity lookahead, caps how far ahead of home a paw touches down, 0 = only the legs reach caps it -xlinka
    [Quantity(typeof(TimeKind))]
    public readonly Sync<float> StepPrediction = new();
    // longest a swing may take. swings run on their own clock so they always finish, even when the body stops. at
    // speed the gait shortens it
    [Quantity(typeof(TimeKind))]
    public readonly Sync<float> StepDuration = new();
    // stride and landing lead sideways and backwards, as a fraction of the forward stride, blended by how lateral or
    // backward the travel is
    public readonly Sync<float> SidewaysStrideRatio = new();
    public readonly Sync<float> BackwardsStrideRatio = new();
    public readonly Sync<float> MaxLegStretch = new();
    [Quantity(typeof(SpeedKind))]
    public readonly Sync<float> MaxStepVelocity = new();
    public readonly Sync<float> BodyBob = new();
    public readonly Sync<float> StanceWidth = new();
    public readonly Sync<float> GroundConformScale = new();

    [Group("Body")]
    public readonly Sync<float> RollGain = new();
    [Quantity(typeof(AngleKind), "°")]
    public readonly Sync<float> MaxBodyRoll = new();
    public readonly Sync<float> SpineStiffness = new();
    public readonly Sync<float> NeckStiffness = new();
    [Quantity(typeof(AngleKind), "°")]
    public readonly Sync<float> MaxHeadYaw = new();
    public readonly Sync<float> LimbStretch = new();
    public readonly Sync<float> BendGoalWeight = new();

    private readonly SyncRef<Slot> _headProxy = new();
    private float3 _viewLocalOffset;
    private readonly SyncRef<AvatarPoseDriver> _headNode = new();
    private readonly SyncRef<AvatarPoseDriver> _frontLeftPawNode = new();
    private readonly SyncRef<AvatarPoseDriver> _frontRightPawNode = new();
    private readonly SyncRef<AvatarPoseDriver> _rearLeftPawNode = new();
    private readonly SyncRef<AvatarPoseDriver> _rearRightPawNode = new();
    private readonly SyncRef<Slot> _chestProxy = new();
    private readonly SyncRef<Slot> _pelvisProxy = new();
    private readonly SyncRef<Slot> _frontLeftPawProxy = new();
    private readonly SyncRef<Slot> _frontRightPawProxy = new();
    private readonly SyncRef<Slot> _rearLeftPawProxy = new();
    private readonly SyncRef<Slot> _rearRightPawProxy = new();

    // bumped by the wearer's machine each time its equip writes a rest pose to the bones, other machines re-capture
    // their rest when it changes
    private readonly Sync<int> _restRevision = new();

    private readonly SyncRefList<Slot> _restBones = new();
    private readonly SyncArray<float3> _restPositions = null!;
    private readonly SyncArray<floatQ> _restRotations = null!;

    // wearers crouch depth, only its machine has the calibrated height and other peers would each pose a different
    // one
    // sent on step changes only, a still wearer sends nothing -xlinka
    private readonly Sync<float> _wearerCrouch = new();
    private float _shownCrouch = 1f;
    private const float CrouchSendStep = 0.02f;

    private bool _isInitialized;
    private bool _suspendSolve;
    private bool _wasWorn;
    private bool _setUpHere;
    private AvatarForm? _form;

    private readonly QuadrupedIKSolver.LimbTarget[] _pawTargets = new QuadrupedIKSolver.LimbTarget[QuadLimb.Count];
    private readonly float3[] _homePoints = new float3[QuadLimb.Count];
    private readonly float3[] _homeDelta = new float3[QuadLimb.Count];
    private readonly float3[] _lastHome = new float3[QuadLimb.Count];
    private bool _hasLastHome;
    private readonly float3[] _limbRoots = new float3[QuadLimb.Count];
    private readonly float[] _limbReach = new float[QuadLimb.Count];
    private readonly Slot?[] _pawProxies = new Slot?[QuadLimb.Count];
    private readonly AvatarPoseDriver?[] _pawNodes = new AvatarPoseDriver?[QuadLimb.Count];

    // homes hang off chest or pelvis not the live girdle, a solver-swung scapula moves next frames home
    // forward/lateral metres, measured once at rest, rescaled by live body length to survive an equip rescale -xlinka
    private readonly float2[] _restPawOffset = new float2[QuadLimb.Count];
    private readonly float[] _restReachRatio = new float[QuadLimb.Count];
    private readonly bool[] _hasRestStance = new bool[QuadLimb.Count];
    private float3 _restChestLocal;
    private float3 _restPelvisLocal;
    private float _restStanceBodyLength;
    private const float StretchMargin = 0.04f;

    // how far ahead/behind its root a neutral paw can sit, fraction of the legs straight length
    // keeps some authored bias since forepaws a little forward is real, but only as a bias
    private const float StanceForwardBias = 0.2f;

    // wearer's tracked node per leg
    // hands never take a front leg, they get their own unseen hands below. a hand on a leg rears the animal up and
    // poses it differently on every machine -xlinka
    private static readonly BodyNode[] PawBodyNodes =
    {
        BodyNode.NONE,       // FrontLeft
        BodyNode.NONE,       // FrontRight
        BodyNode.LeftFoot,   // RearLeft
        BodyNode.RightFoot,  // RearRight
    };

    // the wearer's hands on four legs, a proxy each that follows its controller and moves no bone. found by name on
    // the avatar so saved animals keep theirs
    private readonly AvatarPoseDriver?[] _handNodes = new AvatarPoseDriver?[2];
    private const string LeftHandProxyName = "LeftHandProxy";
    private const string RightHandProxyName = "RightHandProxy";

    private float3 _bodyBobOffset;
    private float _lastGroundY;

    // tracker driving this leg this frame, only for the diagnostics line
    private readonly bool[] _limbTracked = new bool[QuadLimb.Count];

    // diagnostics log on solve state changes only, a leg flips tracked/procedural, gait init, chassis valid, never
    // per frame and never faster than the interval below even if something flaps -xlinka
    private string? _lastDiagnosticSignature;
    private double _lastDiagnosticTime = double.NegativeInfinity;
    private bool _gaitBlockedLogged;
    private const double DiagnosticMinInterval = 2.0;

    public override void OnInit()
    {
        base.OnInit();

        IKEnabled.Value = true;
        _wearerCrouch.Value = 1f;
        UseProceduralGait.Value = true;
        PawIKWeight.Value = 1f;
        BodyLength.Value = 0f;
        CrouchFollow.Value = 1f;
        SoleOffset.Value = 0f;
        MinCrouchScale.Value = 0.35f;
        HeightCompensation.Value = 1f;

        GaitMode.Value = QuadGaitMode.Trot;
        StrideLength.Value = 0.55f;
        DutyFactor.Value = 0.42f;
        StepHeight.Value = 0.08f;
        StepThreshold.Value = 0.22f;
        StepAngleThreshold.Value = 28f;
        StepPrediction.Value = 0f;
        StepDuration.Value = 0.25f;
        SidewaysStrideRatio.Value = 0.5f;
        BackwardsStrideRatio.Value = 0.75f;
        MaxLegStretch.Value = 0.92f;
        MaxStepVelocity.Value = 12f;
        BodyBob.Value = 0f;
        StanceWidth.Value = 1f;
        GroundConformScale.Value = 1f;

        RollGain.Value = 0.7f;
        MaxBodyRoll.Value = 0.3f;
        SpineStiffness.Value = 0.6f;
        NeckStiffness.Value = 0.5f;
        MaxHeadYaw.Value = 1.4f;
        LimbStretch.Value = 1.06f;
        BendGoalWeight.Value = 1f;
    }


    // SETUP

    public override void OnStart()
    {
        base.OnStart();
        if (UpdateOrder == -5000)
            UpdateOrder = 1000;
        if (MathF.Abs(BodyBob.Value - 0.02f) < 1e-6f)
            BodyBob.Value = 0f;
        if (MathF.Abs(StepPrediction.Value - 0.12f) < 1e-6f)
            StepPrediction.Value = 0f;
        // desktop walk is 5 m/s at the wearers size, a saved cap of 6 reads anything faster as 6 so paws land short
        // of the body and get dragged a metre a stride -xlinka
        if (MathF.Abs(MaxStepVelocity.Value - 6f) < 1e-6f)
            MaxStepVelocity.Value = 12f;
    }

    public bool SetupFromAvatar(UserRoot userRoot, bool equipTracking = true)
    {
        var rig = Rig.Target ?? OwnParts.Component<QuadrupedRig>(Slot);
        var skeleton = Skeleton.Target
            ?? SkeletonHolding(rig)
            ?? OwnParts.Component<SkeletonBuilder>(Slot);

        if (skeleton == null || rig == null)
        {
            LumoraLogger.Warn("QuadrupedIK: avatar tree has no skeleton or quadruped rig");
            return false;
        }

        Setup(skeleton, rig, userRoot);
        CaptureViewOffset();
        if (equipTracking)
            SetupTracking(userRoot);
        else
            SweepForeignPoseDrivers();
        return _solver.IsReady;
    }

    private SkeletonBuilder? SkeletonHolding(QuadrupedRig? rig)
    {
        var pelvis = rig?.TryGetBone(QuadNode.Pelvis);
        if (pelvis == null)
            return null;

        foreach (var candidate in OwnParts.Components<SkeletonBuilder>(Slot))
        {
            for (int i = 0; i < candidate.BoneCount && i < candidate.BoneSlots.Count; i++)
            {
                if (ReferenceEquals(candidate.BoneSlots[i], pelvis))
                    return candidate;
            }
        }
        return null;
    }

    public void Setup(SkeletonBuilder skeleton, QuadrupedRig rig, UserRoot userRoot)
    {
        Skeleton.Target = skeleton;
        Rig.Target = rig;
        UserRoot.Target = userRoot;
        _setUpHere = true;

        EnsureProxies();
        EnsureSolver();

        // BodyLength isnt baked at first setup, armature scale settles a frame after import and equip rescales
        // a stale value breaks every bloody gait threshold. 0 measures live, non-zero is an author override
        _isInitialized = _solver.IsReady;
        if (!_isInitialized)
            LumoraLogger.Warn("QuadrupedIK: solver did not capture a usable rig");
    }

    public virtual bool TryGetBodyMetrics(out float standHeight, out float bodyLength, out float width)
    {
        standHeight = 0f;
        bodyLength = 0f;
        width = 0f;

        var rig = Rig.Target;
        if (rig == null || rig.IsDestroyed || !_solver.IsReady)
            return false;

        standHeight = _solver.RestChestStandHeight;
        bodyLength = EffectiveBodyLength();

        if (rig.TryGetGirdle(front: true, out _, out float frontTrack, out _, out _))
            width = frontTrack;
        if (rig.TryGetGirdle(front: false, out _, out float rearTrack, out _, out _))
            width = MathF.Max(width, rearTrack);

        return standHeight > 0.01f;
    }

    // the animal's head bone, for things that sit ON the animal, not the wearer
    public virtual Slot? HeadBone => Rig.Target is { IsDestroyed: false } rig ? rig.TryGetBone(QuadNode.Head) : null;

    private void CaptureViewOffset()
    {
        _viewLocalOffset = float3.Zero;
        var head = HeadBone;
        if (head == null)
            return;
        foreach (var point in OwnParts.Components<AvatarReferencePoint>(Slot))
        {
            if (point.Kind.Value != AvatarReferenceKind.View)
                continue;
            _viewLocalOffset = head.GlobalPointToLocal(point.Slot.GlobalPosition);
            _viewReference = point.Slot;
            _viewSeenInRoot = Slot.GlobalPointToLocal(point.Slot.GlobalPosition);
            _headRestInRoot = Slot.GlobalRotationToLocal(head.GlobalRotation);
            break;
        }
    }

    // view reference moved while worn, slide the head under the view by the same amount in the heads rest frame
    private Slot? _viewReference;
    private float3 _viewSeenInRoot;
    private floatQ _headRestInRoot = floatQ.Identity;

    public bool TryGetEyePoint(out float3 point)
    {
        point = default;
        var head = HeadBone;
        if (_viewReference == null || UserRoot.Target == null || head == null)
            return false;
        point = head.LocalPointToGlobal(_viewLocalOffset);
        return true;
    }

    private void FollowViewReference()
    {
        var view = _viewReference;
        var head = HeadBone;
        if (view == null || view.IsDestroyed || head == null)
            return;
        float3 now = Slot.GlobalPointToLocal(view.GlobalPosition);
        float3 moved = now - _viewSeenInRoot;
        if (moved.LengthSquared < 1e-12f)
            return;
        _viewSeenInRoot = now;
        float headScale = MathF.Max(MathF.Abs(head.GlobalScale.x), 1e-6f);
        _viewLocalOffset += _headRestInRoot.Inverse * moved * (MathF.Abs(Slot.GlobalScale.x) / headScale);
    }

    public void FitTrackingSpace()
    {
        var userRoot = UserRoot.Target;
        var rig = Rig.Target;
        var head = HeadBone;
        if (userRoot == null || rig == null || head == null || !_solver.IsReady)
            return;

        // measure the neutral standing view after the avatar enters the user's frame
        // the offset stays fixed so the solved head never feeds back into its own tracking target
        if (!TryMeasureStandingView(userRoot, out float3 view))
            return;
        float height = Engine.Current?.InputInterface?.UserHeight ?? InputInterface.DEFAULT_USER_HEIGHT;
        if (!float.IsFinite(height) || height < 0.5f)
            height = InputInterface.DEFAULT_USER_HEIGHT;
        userRoot.SetAvatarTrackingOffset(view - float3.Up * StandingEyeHeight(height));
        _fitted = true;
        _fitHeight = height;
        _fitScale = WornScale(userRoot);
        _fitTracked = HeadsetTracked;
    }

    // what the fit was measured with. a new height or a resized avatar has to refit, else the view stays at the old
    // eye height and the neck folds flat to reach it - xlinka
    private float _fitHeight, _fitScale;
    private bool _fitTracked;

    private static bool HeadsetTracked => Engine.Current?.InputInterface?.HeadDevice?.IsTracked == true;

    private float WornScale(UserRoot userRoot)
        => MathF.Abs(Slot.GlobalScale.y) / MathF.Max(MathF.Abs(userRoot.Slot.GlobalScale.y), 1e-6f);

    private bool FitIsStale()
    {
        if (!_fitted || !_setUpHere || UserRoot.Target is not { IsDestroyed: false, IsLocalUserRoot: true } userRoot)
            return false;
        float height = Engine.Current?.InputInterface?.UserHeight ?? _fitHeight;
        return (float.IsFinite(height) && height >= 0.5f && MathF.Abs(height - _fitHeight) > 0.002f)
               || MathF.Abs(WornScale(userRoot) - _fitScale) > _fitScale * 0.002f
               || (HeadsetTracked != _fitTracked && (HeadsetTracked || Engine.Current?.InputInterface?.IsVRActive != true));
    }

    // the eyes of the body standing idle on its own feet, in the user root's frame. the same settings and the same
    // planted paws a still frame solves with, a fit off a half set up solve stood the view 6 cm under the eyes and
    // the neck stuck out flat trying to get the head down to it -xlinka
    private bool TryMeasureStandingView(UserRoot userRoot, out float3 view)
    {
        view = default;
        var rig = Rig.Target;
        var head = HeadBone;
        if (userRoot?.Slot == null || rig == null || head == null || !_solver.IsReady)
            return false;
        _upright.Enter(userRoot.Slot);
        try
        {
            _lastGroundY = userRoot.Slot.GlobalPosition.y;
            _carrier.Rest();
            // twice, the pads are scaled by the body length the first one reads
            _solver.BeginFrame();
            PushSolverSettings(rig);
            _solver.BeginFrame();
            OnFrameBegun();
            StandingPawTargets(rig);
            _solver.LocomotionOffset = float3.Zero;
            // keep the head level like a level view does. hung off the body it follows the slope of the back and puts
            // the view a centimetre under the eyes
            var level = new QuadrupedIKSolver.HeadTarget
            {
                Valid = true,
                Rotation = FabrikSolver.FromToRotation(float3.Backward, rig.BodyForward, float3.Up),
                RotationWeight = 1f,
            };
            _solver.Solve(_pawTargets, in level, BuildChassisTargetCore(rig, standing: true));
            float3 eye = head.LocalPointToGlobal(_viewLocalOffset);
            view = userRoot.Slot.GlobalPointToLocal(eye);
            _standingEye = (eye.y - _lastGroundY) / MathF.Max(MathF.Abs(Slot.GlobalScale.y), 1e-6f);
            ResetPoseToRest();
            Array.Clear(_pawTargets);
            return float.IsFinite(view.x) && float.IsFinite(view.y) && float.IsFinite(view.z);
        }
        finally
        {
            _upright.Leave();
        }
    }

    // each paw planted on the floor under where it stands at rest, what the gait settles to standing still
    private void StandingPawTargets(QuadrupedRig rig)
    {
        Array.Clear(_pawTargets);
        float weight = System.Math.Clamp(PawIKWeight.Value, 0f, 1f);
        for (int i = 0; i < QuadLimb.Count; i++)
        {
            var paw = rig.TryGetLimbBone((QuadLimbId)i, QuadLimb.SegPaw);
            if (paw == null || paw.IsDestroyed)
                continue;
            ref var target = ref _pawTargets[i];
            float3 at = paw.GlobalPosition;
            at.y = _lastGroundY + _solver.PawGroundClearance[i];
            target.Valid = true;
            target.Position = at;
            target.Rotation = paw.GlobalRotation;
            target.PositionWeight = weight;
            target.RotationWeight = weight;
            target.GroundAlign = true;
            target.GroundNormal = float3.Up;
            target.GroundForward = rig.BodyForward;
            target.HasSupportPosition = true;
            target.SupportPosition = at;
        }
    }

    private bool _fitted;
    // eyes over the floor standing idle, in this slot's units, so the plate can stand at the animal's height on
    // every machine. 0 until measured
    private float _standingEye;

    // the standing eye height in the given root's units, once this machine has measured it
    public bool TryGetStandingEye(Slot root, out float height)
    {
        height = 0f;
        if (root == null || root.IsDestroyed || _standingEye <= 1e-4f || !float.IsFinite(_standingEye) || Slot == null)
            return false;
        height = Slot.LocalScaleToSpace(_standingEye, root);
        return float.IsFinite(height) && height > 0f;
    }

    // the body it was measured on changed, a late mesh or a recapture. done at the top of the next solve while the
    // bones are back at rest, the wearer's machine fits its view again -xlinka
    private bool _remeasure;

    private void Remeasure()
    {
        _remeasure = false;
        var userRoot = UserRoot.Target;
        if (userRoot == null || userRoot.IsDestroyed)
            return;
        if (_fitted && _setUpHere && userRoot.IsLocalUserRoot)
            FitTrackingSpace();
        else
            TryMeasureStandingView(userRoot, out _);
    }

    internal bool IsProceduralPawProxy(AvatarPoseDriver driver)
    {
        if (Engine.Current?.InputInterface?.IsVRActive == true)
            return false;
        for (int i = 0; i < QuadLimb.Count; i++)
            if (_pawNodes[i] == driver)
                return true;
        return false;
    }

    // head, four paws and the two unseen hands, the only drivers on four legs that belong in a socket
    internal virtual bool OwnsPoseDriver(AvatarPoseDriver driver)
        => driver != null
           && (ReferenceEquals(_headNode.Target, driver)
               || ReferenceEquals(_frontLeftPawNode.Target, driver) || ReferenceEquals(_frontRightPawNode.Target, driver)
               || ReferenceEquals(_rearLeftPawNode.Target, driver) || ReferenceEquals(_rearRightPawNode.Target, driver)
               || ReferenceEquals(InvisibleHand(BodyNode.LeftHand), driver)
               || ReferenceEquals(InvisibleHand(BodyNode.RightHand), driver));

    // a leg nothing tracks has a NONE driver, no socket for it
    internal virtual bool KeepsOutOfSockets(AvatarPoseDriver driver)
        => IsProceduralPawProxy(driver) || driver.Node.Value == BodyNode.NONE || IsScreenHand(driver)
           || (_headNode.Target != null && !OwnsPoseDriver(driver));

    // on a screen the hand sockets stay empty like they always were on four legs, the held tool reads what sits there
    private bool IsScreenHand(AvatarPoseDriver driver)
        => Engine.Current?.InputInterface?.IsVRActive != true
           && (ReferenceEquals(driver, InvisibleHand(BodyNode.LeftHand)) || ReferenceEquals(driver, InvisibleHand(BodyNode.RightHand)));

    // the unseen hand for a hand socket, null for a body with hands of its own or before any was made
    internal AvatarPoseDriver? InvisibleHand(BodyNode node)
    {
        int side = node == BodyNode.LeftHand ? 0 : node == BodyNode.RightHand ? 1 : -1;
        if (side < 0 || WearsHands)
            return null;
        var cached = _handNodes[side];
        if (cached is { IsDestroyed: false } && cached.Node.Value == node)
            return cached;
        _handNodes[side] = null;
        var slot = Slot?.FindChild(side == 0 ? LeftHandProxyName : RightHandProxyName, recursive: false);
        foreach (var driver in slot?.GetComponents<AvatarPoseDriver>() ?? System.Linq.Enumerable.Empty<AvatarPoseDriver>())
        {
            if (driver.IsDestroyed || driver.Node.Value != node)
                continue;
            _handNodes[side] = driver;
            break;
        }
        return _handNodes[side];
    }

    private void EnsureInvisibleHands()
    {
        EnsureInvisibleHand(BodyNode.LeftHand, LeftHandProxyName);
        EnsureInvisibleHand(BodyNode.RightHand, RightHandProxyName);
    }

    private void EnsureInvisibleHand(BodyNode node, string name)
    {
        if (InvisibleHand(node) != null || Slot == null || Slot.IsDestroyed)
            return;
        var slot = Slot.FindChild(name, recursive: false) ?? Slot.AddSlot(name);
        slot.AttachComponent<AvatarPoseDriver>().Node.Value = node;
    }

    private float EffectiveBodyLength()
        => BodyLength.Value > 0f ? BodyLength.Value : MathF.Max(_solver.RestBodyLength, 0.1f);

    private void EnsureSolver()
    {
        var rig = Rig.Target;
        if (rig == null || rig.IsDestroyed)
            return;
        _upright.Enter(UserRoot.Target?.Slot);
        try
        {
            _carrier.Rest();
            _solver.Initialize(rig);
            CaptureRestStance(rig);
            OnSolverCaptured(rig);
            CapturePlacement();
            _carrier.Bind(Slot, _solver.BodyRoot);
        }
        finally
        {
            _upright.Leave();
        }
        _gait.Bind(World, UserRoot.Target?.Slot);
        _gait.Upright = _upright;
        _gait.Reset();
        _hasLastHome = false;
        _hasBodyCentre = false;
        _bodySpeed = 0f;
        _gaitUserSize = 0f;
    }

    // run right after the solver's Initialize while the bones still sit in the stored rest pose, so these are exactly
    // the solver's rest paws
    // re-run on every recapture at equip, the last capture is the settled one -xlinka
    private void CaptureRestStance(QuadrupedRig rig)
    {
        _restStanceBodyLength = 0f;
        _rootAboveAnchor[0] = _rootAboveAnchor[1] = 0f;
        _rootAboveAnchorCount[0] = _rootAboveAnchorCount[1] = 0;
        for (int i = 0; i < QuadLimb.Count; i++)
            _hasRestStance[i] = false;

        var bodySlot = rig.Slot;
        if (bodySlot == null || bodySlot.IsDestroyed || !_solver.IsReady)
            return;

        float3 forward = rig.BodyForward;
        forward.y = 0f;
        if (forward.LengthSquared < 1e-8f)
            return;
        forward = forward.Normalized;
        float3 right = float3.Cross(forward, float3.Up);
        if (right.LengthSquared < 1e-8f)
            return;
        right = right.Normalized;

        _restChestLocal = bodySlot.GlobalPointToLocal(_solver.RestChestPosition);
        _restPelvisLocal = bodySlot.GlobalPointToLocal(_solver.RestPelvisPosition);
        _restStanceBodyLength = MathF.Max(_solver.RestBodyLength, 0.05f);

        int captured = 0;
        for (int i = 0; i < QuadLimb.Count; i++)
        {
            var id = (QuadLimbId)i;
            var paw = rig.TryGetLimbBone(id, QuadLimb.SegPaw);
            if (paw == null || paw.IsDestroyed)
                continue;

            bool front = QuadLimb.IsFront(id);
            float3 pawPos = paw.GlobalPosition;
            float3 reference = front ? _solver.RestChestPosition : _solver.RestPelvisPosition;
            float3 offset = pawPos - reference;

            // stretch trigger must sit above this or a straight-legged rig steps every frame
            _restReachRatio[i] = 0f;
            float limbLength = 0f;
            if (_solver.TryGetLimbReach(id, out float3 root, out _)
                && _solver.TryGetLimbInfo(id, out _, out float length, out _)
                && length > 1e-4f)
            {
                _restReachRatio[i] = float3.Distance(root, pawPos) / length;
                limbLength = length;
            }

            if (rig.TryGetGirdle(front, out float3 girdleCentre, out float track, out _, out _)
                && track > 1e-4f)
            {
                float3 girdleOffset = girdleCentre - reference;
                float bias = float3.Dot(pawPos - girdleCentre, forward);
                if (limbLength > 1e-4f)
                {
                    float limit = limbLength * StanceForwardBias;
                    bias = System.Math.Clamp(bias, -limit, limit);
                }
                float side = QuadLimb.IsLeft(id) ? -1f : 1f;
                _restPawOffset[i] = new float2(
                    float3.Dot(girdleOffset, forward) + bias,
                    float3.Dot(girdleOffset, right) + side * track * 0.5f);
            }
            else
            {
                // no girdle for this pair, no root track, use the authored paw
                _restPawOffset[i] = new float2(float3.Dot(offset, forward), float3.Dot(offset, right));
            }

            _hasRestStance[i] = true;
            captured++;

            // leg ROOT height above the spine bone the chassis drives
            // the stand cap limits root height since the leg reaches from there, capping the spine bone leaves roots
            // 6-10 cm high and every leg near straight
            if (_solver.TryGetLimbReach(id, out float3 rootPos, out _))
            {
                int g = QuadLimb.IsFront(id) ? 0 : 1;
                _rootAboveAnchor[g] += (rootPos.y - reference.y);
                _rootAboveAnchorCount[g]++;
            }
        }
        for (int g = 0; g < 2; g++)
        {
            _rootAboveAnchor[g] = _rootAboveAnchorCount[g] > 0 ? _rootAboveAnchor[g] / _rootAboveAnchorCount[g] : 0f;
            _rootAboveAnchorCount[g] = 0;
        }

        if (captured < QuadLimb.Count)
        {
            LumoraLogger.Warn($"QuadrupedIK: rest stance captured for {captured}/{QuadLimb.Count} limbs; "
                            + "the rest fall back to girdle-relative home points");
        }

        SymmetriseRestStance(rig);
    }

    // homes stay inside leg reach, unreachable = a straight-locked leg at best and a looping settle step at worst -xlinka
    private void SymmetriseRestStance(QuadrupedRig rig)
    {
        Pair(QuadLimbId.FrontLeft, QuadLimbId.FrontRight);
        Pair(QuadLimbId.RearLeft, QuadLimbId.RearRight);

        void Pair(QuadLimbId left, QuadLimbId right)
        {
            int l = (int)left, r = (int)right;
            if (!_hasRestStance[l] || !_hasRestStance[r])
                return;

            float forward = (_restPawOffset[l].x + _restPawOffset[r].x) * 0.5f;
            float lateral = (MathF.Abs(_restPawOffset[l].y) + MathF.Abs(_restPawOffset[r].y)) * 0.5f;
            var leftUpper = rig.TryGetLimbBone(left, QuadLimb.SegUpper);
            var rightUpper = rig.TryGetLimbBone(right, QuadLimb.SegUpper);
            if (leftUpper != null && rightUpper != null)
            {
                float3 axis = rig.BodyForward;
                float3 side = float3.Cross(axis, float3.Up).Normalized;
                float3 reference = QuadLimb.IsFront(left) ? _solver.RestChestPosition : _solver.RestPelvisPosition;
                float3 midpoint = (leftUpper.GlobalPosition + rightUpper.GlobalPosition) * 0.5f;
                lateral = MathF.Abs(float3.Dot(rightUpper.GlobalPosition - leftUpper.GlobalPosition, side)) * 0.5f;
                float rootForward = float3.Dot(midpoint - reference, axis);
                float allowance = _restStanceBodyLength * 0.12f;
                forward = rootForward + System.Math.Clamp(forward - rootForward, -allowance, allowance);
            }
            float reach = MathF.Min(_restReachRatio[l], _restReachRatio[r]);
            if (reach <= 1e-4f)
                reach = MathF.Max(_restReachRatio[l], _restReachRatio[r]);

            _restPawOffset[l] = new float2(forward, -lateral);
            _restPawOffset[r] = new float2(forward, lateral);
            _restReachRatio[l] = _restReachRatio[r] = reach;
        }

        LumoraLogger.Debug("QuadrupedIK: rest stance symmetrised - "
            + $"front fwd={_restPawOffset[0].x:F3} lat={MathF.Abs(_restPawOffset[0].y):F3} reach={_restReachRatio[0]:F2}, "
            + $"rear fwd={_restPawOffset[2].x:F3} lat={MathF.Abs(_restPawOffset[2].y):F3} reach={_restReachRatio[2]:F2}");
    }

    private void EnsureProxies()
    {
        EnsureProxy(_chestProxy, "Chest");
        EnsureProxy(_pelvisProxy, "Pelvis");
        EnsureProxy(_frontLeftPawProxy, "FrontLeftPaw");
        EnsureProxy(_frontRightPawProxy, "FrontRightPaw");
        EnsureProxy(_rearLeftPawProxy, "RearLeftPaw");
        EnsureProxy(_rearRightPawProxy, "RearRightPaw");

        _pawProxies[(int)QuadLimbId.FrontLeft] = _frontLeftPawProxy.Target;
        _pawProxies[(int)QuadLimbId.FrontRight] = _frontRightPawProxy.Target;
        _pawProxies[(int)QuadLimbId.RearLeft] = _rearLeftPawProxy.Target;
        _pawProxies[(int)QuadLimbId.RearRight] = _rearRightPawProxy.Target;

        EnsurePawNode(QuadLimbId.FrontLeft, _frontLeftPawProxy, _frontLeftPawNode);
        EnsurePawNode(QuadLimbId.FrontRight, _frontRightPawProxy, _frontRightPawNode);
        EnsurePawNode(QuadLimbId.RearLeft, _rearLeftPawProxy, _rearLeftPawNode);
        EnsurePawNode(QuadLimbId.RearRight, _rearRightPawProxy, _rearRightPawNode);

        if (_headProxy.Target == null)
            _headProxy.Target = Slot.AddSlot("HeadProxy");
        if (_headNode.Target == null)
            _headNode.Target = _headProxy.Target.AttachComponent<AvatarPoseDriver>();
        _headNode.Target.Node.Value = BodyNode.Head;
        OnEnsureProxies();
    }

    private void EnsurePawNode(QuadLimbId id, SyncRef<Slot> proxy, SyncRef<AvatarPoseDriver> node)
    {
        if (proxy.Target == null || proxy.Target.IsDestroyed)
            return;
        if (node.Target == null || node.Target.IsDestroyed)
            node.Target = proxy.Target.AttachComponent<AvatarPoseDriver>();
        node.Target.Node.Value = PawBodyNode(id);
        _pawNodes[(int)id] = node.Target;
    }

    private void EnsureProxy(SyncRef<Slot> proxy, string name)
    {
        if (proxy.Target == null)
            proxy.Target = Slot.AddSlot($"{name}Proxy");
    }

    public void SetupTracking(UserRoot userRoot)
    {
        UserRoot.Target = userRoot;
        if (userRoot == null)
            return;

        EnsureProxies();
        SweepForeignPoseDrivers();

        var headSlot = userRoot.HeadSlot;
        var node = _headNode.Target;
        if (headSlot != null && node != null)
            EquipPoseNodeToBodySlot(headSlot, node);

        // VR only, an equipped AvatarPoseDriver drives its proxy and the gait refuses driven proxies so desktop legs
        // bunch up -xlinka
        if (Engine.Current?.InputInterface?.IsVRActive == true)
        {
            for (int i = 0; i < QuadLimb.Count; i++)
            {
                if (BodySlotFor(userRoot, PawBodyNode((QuadLimbId)i)) is { } bodySlot && _pawNodes[i] != null)
                    EquipPoseNodeToBodySlot(bodySlot, _pawNodes[i]!);
            }
        }
        else
        {
            LumoraLogger.Debug("QuadrupedIK: desktop wearer, paw proxies left to the gait");
        }
        OnSetupTracking(userRoot);

        DumpWearerFrame(userRoot);
    }

    private const char NL = (char)10;
    private const char QT = (char)39;

    private void DumpWearerFrame(UserRoot userRoot)
    {
        if (!LumoraLogger.EnableDebug)
            return;
        var sb = new System.Text.StringBuilder();
        sb.Append("QuadrupedIK WEARER DUMP");

        void Line(string label, Slot? slot, string extra = "")
        {
            sb.Append(NL).Append("  ").Append(label.PadRight(20));
            if (slot == null || slot.IsDestroyed)
            {
                sb.Append("(none)");
                return;
            }
            var g = slot.GlobalPosition;
            var l = slot.LocalPosition.Value;
            sb.Append(QT).Append(slot.SlotName.Value).Append(QT)
              .Append(" world=(").Append(g.x.ToString("F3")).Append(", ").Append(g.y.ToString("F3")).Append(", ").Append(g.z.ToString("F3")).Append(')')
              .Append(" local=(").Append(l.x.ToString("F3")).Append(", ").Append(l.y.ToString("F3")).Append(", ").Append(l.z.ToString("F3")).Append(')');
            if (extra.Length > 0)
                sb.Append(' ').Append(extra);
        }

        var input = Engine.Current?.InputInterface;
        string Tracked(BodyNode node)
        {
            var device = input?.GetBodyNode(node);
            return device == null ? "[no device]" : (device.IsTracking ? "[TRACKING]" : "[not tracking]");
        }

        sb.Append(NL).Append(" WEARER");
        Line("UserRoot", userRoot.Slot, "scale=" + userRoot.GlobalScale.ToString("F3"));
        Line("Head", userRoot.HeadSlot, Tracked(BodyNode.Head));
        Line("LeftHand", userRoot.LeftHandSlot, Tracked(BodyNode.LeftHand));
        Line("RightHand", userRoot.RightHandSlot, Tracked(BodyNode.RightHand));
        Line("LeftFoot", userRoot.LeftFootSlot, Tracked(BodyNode.LeftFoot));
        Line("RightFoot", userRoot.RightFootSlot, Tracked(BodyNode.RightFoot));
        sb.Append(NL).Append("  ").Append("UserHeight".PadRight(20))
          .Append((input?.UserHeight ?? 0f).ToString("F3"))
          .Append("   VR=").Append(input?.IsVRActive == true);

        sb.Append(NL).Append(" SOLVER PROXIES");
        Line("HeadProxy", _headProxy.Target);
        Line("ChestProxy", _chestProxy.Target);
        Line("PelvisProxy", _pelvisProxy.Target);
        Line("FrontLeftPaw", _frontLeftPawProxy.Target);
        Line("FrontRightPaw", _frontRightPawProxy.Target);
        Line("RearLeftPaw", _rearLeftPawProxy.Target);
        Line("RearRightPaw", _rearRightPawProxy.Target);

        sb.Append(NL).Append(" CAMERA / PLATE / COLLIDER");
        var headOut = OwnParts.Component<HeadOutput>(userRoot.Slot);
        Line("HeadOutput slot", headOut?.Slot);

        var plateRoot = OwnParts.Component<NameplateManager>(userRoot.Slot)?.Slot;
        Line("Nameplate root", plateRoot);
        var positioner = plateRoot?.GetComponentInChildren<AboveUserHead>();
        if (positioner != null && !positioner.IsDestroyed)
        {
            Line("Plate slot", positioner.Slot);
            Line("Plate anchor", positioner.Anchor.Target,
                positioner.Anchor.Target == null ? "(falling back to the wearer's head node)" : "(avatar bone)");
        }
        else
        {
            sb.Append(NL).Append("  ").Append("Plate".PadRight(20)).Append("(no positioner)");
        }

        foreach (var capsule in userRoot.Slot?.GetComponents<CapsuleCollider>()
                                ?? System.Linq.Enumerable.Empty<CapsuleCollider>())
        {
            sb.Append(NL).Append("  ").Append("Capsule".PadRight(20))
              .Append("type=").Append(capsule.Type.Value)
              .Append(" height=").Append(capsule.Height.Value.ToString("F3"))
              .Append(" radius=").Append(capsule.Radius.Value.ToString("F3"))
              .Append(" offset=").Append(capsule.Offset.Value.ToString());
        }

        sb.Append(NL).Append(" AVATAR");
        Line("QuadrupedIK slot", Slot, Slot != null && !Slot.IsDestroyed
            ? "scale=" + Slot.GlobalScale.x.ToString("F3")
            : "");
        var rig = Rig.Target;
        Line("Rig slot", rig?.Slot);
        if (rig != null && !rig.IsDestroyed)
        {
            sb.Append(NL).Append("  ").Append("BodyForward".PadRight(20)).Append(rig.BodyForward.ToString());
            Line("Head bone", rig.TryGetBone(QuadNode.Head));
            Line("Chest bone", rig.TryGetBone(QuadNode.Chest));
            Line("Pelvis bone", rig.TryGetBone(QuadNode.Pelvis));
        }

        LumoraLogger.Debug(sb.ToString());
    }

    // biped pose drivers equip later and win the Head and hand sockets, animal head pinned at the wearers height,
    // great
    // run before the equip manager collects equippables. keep set = the solvers five drivers. AvatarForm is untouched -xlinka
    private void SweepForeignPoseDrivers()
    {
        var avatarSlot = Slot;
        if (avatarSlot == null || avatarSlot.IsDestroyed)
            return;

        var keep = new System.Collections.Generic.HashSet<AvatarPoseDriver>();
        if (_headNode.Target != null) keep.Add(_headNode.Target);
        for (int i = 0; i < QuadLimb.Count; i++)
        {
            if (_pawNodes[i] != null)
                keep.Add(_pawNodes[i]!);
        }

        int swept = 0;
        foreach (var driver in new System.Collections.Generic.List<AvatarPoseDriver>(
                     OwnParts.Components<AvatarPoseDriver>(avatarSlot)))
        {
            if (driver == null || driver.IsDestroyed || keep.Contains(driver) || OwnsPoseDriver(driver))
                continue;
            if (driver.Slot?.MayRemoveComponentQuietly(driver) != true)
                continue;
            driver.Destroy();
            swept++;
        }

        if (swept > 0)
            LumoraLogger.Debug($"QuadrupedIK: swept {swept} humanoid pose driver(s) off this avatar; "
                           + "the quadruped solver owns the body nodes");

        // CopyWorldTransform on a rig bone overwrites the solver from the unsolved humanoid legs so remove the
        // bloody thing
        // only copiers targeting a bone this rig owns. if this machine cant delete one every channel goes off -xlinka
        var rig = Rig.Target;
        if (rig == null || rig.IsDestroyed)
            return;

        int copiers = 0;
        foreach (var bone in PoseBones(rig))
        {
            foreach (var copier in new System.Collections.Generic.List<Lumora.Core.Components.Utility.CopyWorldTransform>(
                         bone.GetComponents<Lumora.Core.Components.Utility.CopyWorldTransform>()))
            {
                if (copier == null || copier.IsDestroyed)
                    continue;
                if (copier.Slot?.MayRemoveComponentQuietly(copier) == true)
                    copier.Destroy();
                else if (copier.HoldsAnyChannel)
                    copier.LetGo();
                else
                    continue;
                copiers++;
            }
        }

        if (copiers > 0)
            LumoraLogger.Debug($"QuadrupedIK: took {copiers} CopyWorldTransform(s) off rig bones; "
                           + "they were re-posing bones the solver had just placed");
    }

    protected static void EquipPoseNodeToBodySlot(Slot bodySlot, AvatarPoseDriver poseNode)
    {
        if (bodySlot == null || poseNode == null)
            return;

        var socket = bodySlot.GetComponent<AvatarSocket>()
                     ?? bodySlot.GetComponent<TrackedDeviceDriver>()?.Socket.Target
                     ?? OwnParts.Component<AvatarSocket>(bodySlot);
        if (socket == null)
            return;

        // PreEquip first, ALWAYS. AvatarSocket.Equip only assigns, PreEquip unequips the sockets holder
        // Equip alone skips OnUnequip so DiscardOnUnequip never runs and the default placeholder hands stay in the
        // bloody world -xlinka
        var unequipped = new System.Collections.Generic.HashSet<IAvatarEquippable>();
        if (!socket.PreEquip(poseNode, unequipped))
            return;

        socket.Equip(poseNode);
    }

    // PER-FRAME

    public BodyNode Node => BodyNode.Root;
    private int _equipRevision;

    public void OnPreEquip(AvatarSocket slot) { }

    public void OnEquip(AvatarSocket slot)
    {
        _grounding.Reset();
        // equip reparents and rescales the avatar so every captured length goes stale, suspend and re-capture once
        // transforms settle
        Rig.Target?.LogGirdleSpan("equip-entry");
        _suspendSolve = true;
        RecaptureUntilSane(0, ++_equipRevision);
        LumoraLogger.Debug($"QuadrupedIK: equipped to {slot.Node.Value}");
    }

    // remote wearers retain write authority over their body - xlinka
    private bool UnderAnotherPerson()
    {
        var wearer = Slot?.ActiveUserRoot?.ActiveUser;
        return wearer != null && wearer != World?.LocalUser;
    }

    private bool ReleaseBoneDrives(bool mayWait)
    {
        var rig = Rig.Target;
        if (rig == null || rig.IsDestroyed)
            return true;

        ReleaseDriveLinks(PoseBones(rig));

        if (ApplyRestPose())
        {
            LumoraLogger.Debug($"QuadrupedIK: stored rest put back on {_restBones.Count} bone(s)");
        }
        else if (ApplyBindPose(rig, out bool meshPending) is int bound && bound > 0)
        {
            LumoraLogger.Debug($"QuadrupedIK: rest taken from the mesh bind pose on {bound} bone(s)");
        }
        else if (meshPending && mayWait)
        {
            return false;
        }
        else
        {
            // releasing a link doesnt undo past writes so restore the authored stance before the rest capture
            int restored = rig.RestoreAuthoredPose();
            if (restored > 0)
                LumoraLogger.Debug($"QuadrupedIK: restored the authored pose on {restored} bone(s)");

            SymmetriseGirdles(rig);
        }

        // real writes for the whole rig, local-only driver values only exist here and a no-op set is never sent
        // every machine then captures the same rest. only the wearers machine sends them, from anywhere else they hit
        // someone elses body and get refused -xlinka
        foreach (var bone in UnderAnotherPerson() ? System.Linq.Enumerable.Empty<Slot>() : PoseBones(rig))
        {
            if (bone == null || bone.IsDestroyed || bone.LocalPosition.IsDriven || bone.LocalRotation.IsDriven)
                continue;
            bone.LocalPosition.ForceSet(bone.LocalPosition.Value);
            bone.LocalRotation.ForceSet(bone.LocalRotation.Value);
        }
        return true;
    }

    private int ApplyBindPose(QuadrupedRig rig, out bool meshPending)
    {
        meshPending = false;
        var bindWorld = new System.Collections.Generic.Dictionary<Slot, float4x4>();
        foreach (var renderer in OwnParts.Components<SkinnedMeshRenderer>(Slot))
        {
            if (renderer == null || renderer.IsDestroyed || renderer.Slot == null || renderer.MeshAsset.Target == null)
                continue;
            var mesh = renderer.MeshAsset.Asset;
            if (mesh == null)
            {
                meshPending = true;
                continue;
            }
            var data = mesh.MeshData;
            if (data == null)
                continue;
            int count = mesh.BoneCount;
            var toWorld = renderer.Slot.LocalToWorld;
            for (int i = 0; i < count; i++)
            {
                var bone = renderer.ResolveBone(data, i);
                if (bone != null && !bone.IsDestroyed && !bindWorld.ContainsKey(bone))
                    bindWorld[bone] = toWorld * renderer.BoneBindPose(data, i).Inverse;
            }
        }
        if (bindWorld.Count == 0)
            return 0;

        float lowest = float.MaxValue, highest = float.MinValue, longest = 0f;
        for (int i = 0; i < QuadLimb.Count; i++)
        {
            var id = (QuadLimbId)i;
            float sole = float.MaxValue;
            for (int seg = QuadLimb.SegPaw; seg <= QuadLimb.SegToe; seg++)
            {
                var bone = rig.TryGetLimbBone(id, seg);
                if (bone != null && bindWorld.TryGetValue(bone, out var m))
                    sole = MathF.Min(sole, m.MultiplyPoint(float3.Zero).y);
            }
            var top = rig.TryGetLimbBone(id, QuadLimb.SegUpper);
            if (sole == float.MaxValue || top == null || !bindWorld.TryGetValue(top, out var topBind))
                return 0;
            longest = MathF.Max(longest, topBind.MultiplyPoint(float3.Zero).y - sole);
            lowest = MathF.Min(lowest, sole);
            highest = MathF.Max(highest, sole);
        }
        if (longest <= 1e-4f || highest - lowest > longest * 0.1f)
            return 0;

        int applied = 0;
        foreach (var bone in PoseBones(rig))
        {
            var parent = bone.Parent;
            if (parent == null || bone.LocalRotation.IsDriven
                || !bindWorld.TryGetValue(bone, out var world) || !bindWorld.TryGetValue(parent, out var parentWorld))
                continue;
            (parentWorld.Inverse * world).Decompose(out _, out floatQ local, out _);
            if (!UnderAnotherPerson())
                bone.LocalRotation.Value = local.Normalized;
            applied++;
        }
        return applied;
    }

    private bool HasRestPose
    {
        get
        {
            int count = _restBones.Count;
            return count > 0 && _restPositions.Count == count && _restRotations.Count == count;
        }
    }

    // stored rest back onto the bones, this machine only. false when none stored
    private bool ApplyRestPose()
    {
        if (!HasRestPose)
            return false;
        for (int i = 0; i < _restBones.Count; i++)
        {
            var bone = _restBones[i];
            if (bone == null || bone.IsDestroyed || bone.LocalPosition.IsDriven || bone.LocalRotation.IsDriven)
                continue;
            bone.LocalPosition.SetValueSilently(_restPositions[i], change: true);
            bone.LocalRotation.SetValueSilently(_restRotations[i], change: true);
        }
        return true;
    }

    // only the avatars maker or the session authority writes, an in-place wearer can move bones but not write arrays
    // a refusal half way leaves the arrays uneven which HasRestPose reads as none stored
    private void StoreRestPose()
    {
        if (HasRestPose || !_solver.IsReady || World == null || !(Slot.HostSetsUp || Slot.IsMintedHere))
            return;
        var bones = AllDrivenBones;
        try
        {
            // only an uneven leftover, a clear is a destroy and wearing another users avatar in place allows add only
            if (_restBones.Count > 0)
                _restBones.Clear();
            if (_restPositions.Count > 0)
                _restPositions.Clear();
            if (_restRotations.Count > 0)
                _restRotations.Clear();
            for (int i = 0; i < bones.Count; i++)
            {
                var bone = bones[i];
                if (bone == null || bone.IsDestroyed)
                    continue;
                _restBones.Add(bone);
                _restPositions.Add(bone.LocalPosition.Value);
                _restRotations.Add(bone.LocalRotation.Value);
            }
        }
        catch (UnauthorizedAccessException)
        {
        }
    }

    private static void ReleaseDriveLinks(System.Collections.Generic.IEnumerable<Slot> bones)
    {
        int freed = 0;
        foreach (var bone in bones)
        {
            if (bone.LocalPosition.IsDriven && bone.LocalPosition.ActiveLink is { } localpositionLink)
            {
                bone.LocalPosition.ReleaseLink(localpositionLink);
                freed++;
            }
            if (bone.LocalRotation.IsDriven && bone.LocalRotation.ActiveLink is { } localrotationLink)
            {
                bone.LocalRotation.ReleaseLink(localrotationLink);
                freed++;
            }
            if (bone.LocalScale.IsDriven && bone.LocalScale.ActiveLink is { } localscaleLink)
            {
                bone.LocalScale.ReleaseLink(localscaleLink);
                freed++;
            }
        }

        if (freed > 0)
            LumoraLogger.Debug($"QuadrupedIK: released {freed} drive link(s) off the rig's bones; "
                           + "the solver owns them now");
    }

    // other wearers legs solved locally, equip only runs on the wearers machine and bone writes stay on its own copy
    // equip writes rest once and bumps the revision. wait a few frames past it so same-batch bones land, then capture
    // no bump, capture after OtherWearerMaxWait. writes no synced value -xlinka
    private int _otherWearerWait = -1;
    private int _otherWearerQuiet;
    private int _otherWearerRevision;
    private int _seenRestRevision = int.MinValue;
    private const int OtherWearerQuietFrames = 10;
    private const int OtherWearerMaxWait = 180;

    private void StartForOtherWearer()
    {
        if (_setUpHere)
            return;
        var userRoot = UserRoot.Target;
        var rig = Rig.Target;
        if (userRoot == null || userRoot.IsDestroyed || rig == null || rig.IsDestroyed || Slot.ActiveUserRoot != userRoot)
            return;
        int revision = _restRevision.Value;
        if (_isInitialized && revision == _seenRestRevision)
            return;
        var skeleton = Skeleton.Target;
        if (skeleton == null || !skeleton.IsBuilt.Value || !rig.IsQuadruped)
            return;

        if (_otherWearerWait < 0)
        {
            // rest moved under a running solve, bones the solve wrote go back to their old rest, ones the wearers
            // machine rewrote since stay as sent
            if (_isInitialized)
                ReturnPoseUntouched();
            _isInitialized = false;
            _otherWearerWait = 0;
            _otherWearerQuiet = 0;
            _otherWearerRevision = revision;
        }

        _otherWearerWait++;
        _otherWearerQuiet = revision == _otherWearerRevision ? _otherWearerQuiet + 1 : 0;
        _otherWearerRevision = revision;
        bool said = revision > 0 && _otherWearerQuiet >= OtherWearerQuietFrames;
        if (!said && _otherWearerWait < OtherWearerMaxWait)
            return;

        _seenRestRevision = revision;
        _otherWearerWait = -1;
        ReleaseDriveLinks(PoseBones(rig));
        ApplyRestPose();
        _grounding.Reset();
        EnsureSolver();
        CaptureViewOffset();
        MeasureSoleOffset();
        _remeasure = true;
        _isInitialized = _solver.IsReady;
        StoreRestPose();
        LumoraLogger.Debug($"QuadrupedIK: solving another wearer's copy here at rest revision {revision}, "
                       + $"bodyLength={_solver.RestBodyLength:F3}");
    }

    private float _measuredSoleOffset;
    private readonly float[] _measuredPawSole = new float[QuadLimb.Count];
    private readonly float[] _rootAboveAnchor = new float[2];
    private readonly int[] _rootAboveAnchorCount = new int[2];
    private bool _constraintsLogged;

    // bind pose equals rest pose right now so mesh-local through the renderers transform is the posed vertex
    // capped at 15% of stand height so a stray tail vertex cant sink the animal -xlinka
    private void MeasureSoleOffset()
    {
        _measuredSoleOffset = 0f;
        Array.Clear(_measuredPawSole);
        var rig = Rig.Target;
        if (rig == null || rig.IsDestroyed || !_solver.IsReady)
            return;
        if (MeasurePawSoles(rig))
            return;

        float lowestBone = float.MaxValue;
        for (int i = 0; i < QuadLimb.Count; i++)
        {
            var paw = rig.TryGetLimbBone((QuadLimbId)i, QuadLimb.SegPaw)
                      ?? rig.TryGetLimbBone((QuadLimbId)i, QuadLimb.SegToe);
            if (paw != null && !paw.IsDestroyed)
                lowestBone = MathF.Min(lowestBone, paw.GlobalPosition.y);
        }
        if (lowestBone == float.MaxValue)
            return;

        float lowestVertex = float.MaxValue;
        int scanned = 0;
        foreach (var renderer in OwnParts.Components<SkinnedMeshRenderer>(Slot))
        {
            if (renderer == null || renderer.IsDestroyed || renderer.Slot == null)
                continue;
            var verts = renderer.Vertices;
            int count = verts.Count;
            if (count == 0)
                continue;
            var slot = renderer.Slot;
            for (int v = 0; v < count; v++)
            {
                float y = slot.LocalPointToGlobal(verts[v]).y;
                if (y < lowestVertex)
                    lowestVertex = y;
            }
            scanned += count;
        }
        if (scanned == 0 || lowestVertex == float.MaxValue)
        {
            MeasureSoleOffsetFromBind(rig);
            return;
        }

        float offset = lowestBone - lowestVertex;
        float cap = MathF.Max(_solver.RestPelvisStandHeight, _solver.RestChestStandHeight) * 0.15f;
        _measuredSoleOffset = System.Math.Clamp(offset, 0f, MathF.Max(cap, 0f));
        LumoraLogger.Debug($"QuadrupedIK: sole offset measured {offset:F3} from {scanned} vertices "
                       + $"(lowest bone {lowestBone:F3}, lowest vertex {lowestVertex:F3}), using {_measuredSoleOffset:F3}");
    }

    // asset mesh has no vertex list on the renderer so the scan above finds fuck all. pad = bounds bottom to toe bind
    // pose
    // re-measured every half second till the asset loads -xlinka
    private bool _solePending;
    private int _soleRetryAt;

    private void MeasureSoleOffsetFromBind(QuadrupedRig rig)
    {
        _solePending = false;
        float best = 0f;
        bool any = false;
        foreach (var renderer in OwnParts.Components<SkinnedMeshRenderer>(Slot))
        {
            // hidden ones dont count, each machine puts them to sleep on its own clock so a hidden shoe measured here and
            // not there stands the paws at a different height on every screen -xlinka
            if (renderer == null || renderer.IsDestroyed || renderer.Slot == null || !renderer.Enabled.Value || !renderer.Slot.IsActive)
                continue;
            var mesh = renderer.MeshAsset.Target != null ? renderer.MeshAsset.Asset : null;
            if (renderer.MeshAsset.Target != null && mesh == null)
            {
                _solePending = true;
                continue;
            }
            if (mesh == null || mesh.BoneCount == 0 || mesh.VertexCount == 0 || mesh.MeshData is not { } data)
                continue;

            float lowestBind = float.MaxValue;
            for (int i = 0; i < QuadLimb.Count; i++)
            {
                for (int seg = QuadLimb.SegPaw; seg <= QuadLimb.SegToe; seg++)
                {
                    var bone = rig.TryGetLimbBone((QuadLimbId)i, seg);
                    if (bone == null)
                        continue;
                    for (int index = 0; index < mesh.BoneCount; index++)
                    {
                        if (!ReferenceEquals(renderer.ResolveBone(data, index), bone))
                            continue;
                        float y = renderer.BoneBindPose(data, index).Inverse.MultiplyPoint(float3.Zero).y;
                        lowestBind = MathF.Min(lowestBind, y);
                    }
                }
            }
            if (lowestBind == float.MaxValue)
                continue;
            float pad = (lowestBind - mesh.Bounds.Min.y) * renderer.Slot.GlobalScale.y;
            if (!float.IsFinite(pad))
                continue;
            best = any ? MathF.Max(best, pad) : pad;
            any = true;
        }
        if (!any)
            return;

        // stored at capture scale like every other captured length, StanceScale scales it
        float cap = MathF.Max(_solver.RestPelvisStandHeight, _solver.RestChestStandHeight) * 0.15f;
        float live = System.Math.Clamp(best, 0f, MathF.Max(cap, 0f));
        _measuredSoleOffset = live / MathF.Max(StanceScale, 1e-3f);
        LumoraLogger.Debug($"QuadrupedIK: sole offset {best:F3} from the mesh bind pose, using {live:F3}");
    }

    // bones at rest when this runs, the skin is measured as it stands. true when it measured
    private bool RetrySoleOffset()
    {
        if (!_solePending || World == null)
            return false;
        int frame = (int)(World.Time.UpdateIndex & 0x7fffffff);
        if (frame < _soleRetryAt)
            return false;
        _soleRetryAt = frame + 36;
        if (Rig.Target is not { IsDestroyed: false })
            return false;
        MeasureSoleOffset();
        return true;
    }

    // each paw's own pad, the lowest skinned vertex hanging mostly off it against its bone, posed on the cpu once.
    // a mesh bound through its skeleton lists no bones of its own, the bone list lookup found no paw on an imported
    // deer and stood every hoof 8 cm into the floor, so bones go by name there -xlinka
    private bool MeasurePawSoles(QuadrupedRig rig)
    {
        var paws = new Slot?[QuadLimb.Count];
        var low = new float[QuadLimb.Count];
        for (int i = 0; i < QuadLimb.Count; i++)
        {
            paws[i] = rig.TryGetLimbBone((QuadLimbId)i, QuadLimb.SegPaw);
            low[i] = float.MaxValue;
        }
        bool pending = false, any = false;
        Span<float> share = stackalloc float[QuadLimb.Count];
        foreach (var renderer in OwnParts.Components<SkinnedMeshRenderer>(Slot))
        {
            // hidden ones dont count, each machine puts them to sleep on its own clock
            if (renderer == null || renderer.IsDestroyed || renderer.Slot == null || !renderer.Enabled.Value
                || !renderer.Slot.IsActive || renderer.MeshAsset.Target == null)
                continue;
            var mesh = renderer.MeshAsset.Asset?.MeshData;
            if (mesh == null)
            {
                pending = true;
                continue;
            }
            int count = mesh.BoneCount;
            if (!mesh.HasBoneBindings || count == 0)
                continue;
            var toWorld = new float4x4[count];
            var limbOf = new int[count];
            var known = new bool[count];
            bool touches = false;
            for (int b = 0; b < count; b++)
            {
                limbOf[b] = -1;
                var bone = renderer.ResolveBone(mesh, b);
                if (bone == null || bone.IsDestroyed)
                    continue;
                known[b] = true;
                toWorld[b] = bone.LocalToWorld * renderer.BoneBindPose(mesh, b);
                for (int k = 0; k < QuadLimb.Count; k++)
                {
                    if (paws[k] != null && (bone == paws[k] || bone.IsDescendantOf(paws[k]!)))
                    {
                        limbOf[b] = k;
                        touches = true;
                        break;
                    }
                }
            }
            if (!touches)
                continue;
            var positions = mesh.RawPositions;
            var bindings = mesh.RawBoneBindings;
            int vertices = System.Math.Min(mesh.VertexCount, System.Math.Min(positions.Length, bindings.Length));
            for (int v = 0; v < vertices; v++)
            {
                var bind = bindings[v];
                share.Clear();
                float total = 0f;
                for (int j = 0; j < 4; j++)
                {
                    int bi = (int)bind.boneIndices[j];
                    float w = bind.boneWeights[j];
                    if (w <= 0f || bi < 0 || bi >= count || !known[bi])
                        continue;
                    total += w;
                    if (limbOf[bi] >= 0)
                        share[limbOf[bi]] += w;
                }
                if (total <= 0f)
                    continue;
                int limb = -1;
                for (int k = 0; k < QuadLimb.Count; k++)
                    if (share[k] >= total * 0.5f)
                        limb = k;
                if (limb < 0)
                    continue;
                float3 p = float3.Zero;
                for (int j = 0; j < 4; j++)
                {
                    int bi = (int)bind.boneIndices[j];
                    float w = bind.boneWeights[j];
                    if (w <= 0f || bi < 0 || bi >= count || !known[bi])
                        continue;
                    p += toWorld[bi].MultiplyPoint(positions[v]) * w;
                }
                float y = p.y / total;
                if (float.IsFinite(y) && y < low[limb])
                    low[limb] = y;
                any = true;
            }
        }
        _solePending = pending;
        if (!any)
            return false;

        // capped at 15% of stand height so a stray vertex cant sink the animal, kept at capture scale like every
        // other captured length
        float cap = MathF.Max(_solver.RestPelvisHeight, _solver.RestChestHeight) - _solver.RestSoleY;
        cap = MathF.Max(cap * 0.15f, 0f);
        float scale = MathF.Max(StanceScale, 1e-3f);
        float most = 0f;
        for (int k = 0; k < QuadLimb.Count; k++)
        {
            if (paws[k] == null || low[k] == float.MaxValue)
                continue;
            // from the lower of paw and toe bone, the solver already stands the paw that far over its toe
            float sole = paws[k]!.GlobalPosition.y;
            if (rig.TryGetLimbBone((QuadLimbId)k, QuadLimb.SegToe) is { IsDestroyed: false } toe)
                sole = MathF.Min(sole, toe.GlobalPosition.y);
            float pad = System.Math.Clamp(sole - low[k], 0f, cap);
            _measuredPawSole[k] = pad / scale;
            most = MathF.Max(most, pad);
        }
        _measuredSoleOffset = most / scale;
        LumoraLogger.Debug($"QuadrupedIK: paw pads off the skin {_measuredPawSole[0] * scale:F3} {_measuredPawSole[1] * scale:F3} "
                       + $"{_measuredPawSole[2] * scale:F3} {_measuredPawSole[3] * scale:F3}{(pending ? ", a mesh still loading" : "")}");
        return true;
    }

    private double _postSolveLogAt;

    private void LogPostSolve(QuadrupedRig rig)
    {
        if (!LumoraLogger.EnableDebug)
            return;
        double now = World.Time.TotalTime;
        if (now - _postSolveLogAt < 2.0)
            return;
        _postSolveLogAt = now;

        var pelvis = rig.TryGetBone(QuadNode.Pelvis);
        var chest = rig.TryGetBone(QuadNode.Chest);
        var thighL = rig.TryGetLimbBone(QuadLimbId.RearLeft, QuadLimb.SegUpper);
        var thighR = rig.TryGetLimbBone(QuadLimbId.RearRight, QuadLimb.SegUpper);
        var hipL = thighL?.Parent;
        var hipR = thighR?.Parent;
        if (pelvis == null || chest == null || thighL == null || thighR == null)
            return;

        static float RollDeg(Slot b)
        {
            var r = b.GlobalRotation * float3.Right;
            return MathF.Asin(System.Math.Clamp(r.y, -1f, 1f)) * (180f / MathF.PI);
        }
        static float PitchDeg(Slot b)
        {
            var f = b.GlobalRotation * float3.Backward;
            return MathF.Asin(System.Math.Clamp(f.y, -1f, 1f)) * (180f / MathF.PI);
        }

        LumoraLogger.Debug($"POSTSOLVE pelvisRoll={RollDeg(pelvis):F1} pelvisPitch={PitchDeg(pelvis):F1} "
                       + $"chestRoll={RollDeg(chest):F1} chestPitch={PitchDeg(chest):F1} "
                       + $"pelvisY={pelvis.GlobalPosition.y:F3} chestY={chest.GlobalPosition.y:F3} "
                       + $"hipY={hipL?.GlobalPosition.y ?? float.NaN:F3}/{hipR?.GlobalPosition.y ?? float.NaN:F3} "
                       + $"thighY={thighL.GlobalPosition.y:F3}/{thighR.GlobalPosition.y:F3}");
    }

    private void LogLimbConstraintsOnce()
    {
        if (_constraintsLogged || !LumoraLogger.EnableDebug)
            return;
        _constraintsLogged = true;

        var rig = Rig.Target;
        if (rig != null && !rig.IsDestroyed)
        {
            foreach (var id in new[] { QuadLimbId.RearLeft, QuadLimbId.RearRight })
            {
                var upper = rig.TryGetLimbBone(id, QuadLimb.SegUpper);
                for (var s = upper; s != null && !s.IsDestroyed; s = s.Parent)
                {
                    var names = new System.Text.StringBuilder();
                    foreach (var c in s.Components)
                    {
                        if (c == null || c.IsDestroyed)
                            continue;
                        if (names.Length > 0) names.Append(", ");
                        names.Append(c.GetType().Name);
                    }
                    LumoraLogger.Debug($"REARWRITERS {id} '{s.SlotName.Value}' drivenP={s.LocalPosition.IsDriven} drivenR={s.LocalRotation.IsDriven} components=[{names}]");
                    if (ReferenceEquals(s, rig.TryGetBone(QuadNode.Pelvis)))
                        break;
                }
            }
        }
        for (int i = 0; i < QuadLimb.Count; i++)
            LumoraLogger.Debug($"QuadrupedIK: {QuadLimb.Name((QuadLimbId)i)} {_solver.DescribeLimbConstraints((QuadLimbId)i)}");
    }

    // levels each limb root pair and balances its lateral spread, bone lengths untouched
    private void SymmetriseGirdles(QuadrupedRig rig)
    {
        if (UnderAnotherPerson())
            return;
        Pair(QuadLimbId.FrontLeft, QuadLimbId.FrontRight, "front");
        Pair(QuadLimbId.RearLeft, QuadLimbId.RearRight, "rear");

        void Pair(QuadLimbId left, QuadLimbId right, string label)
        {
            var rl = rig.TryGetLimbBone(left, QuadLimb.SegUpper);
            var rr = rig.TryGetLimbBone(right, QuadLimb.SegUpper);
            // rear legs have no scapula segment on purpose, hip is the thighs parent
            var gl = rig.TryGetLimbBone(left, QuadLimb.SegScapula) ?? rl?.Parent;
            var gr = rig.TryGetLimbBone(right, QuadLimb.SegScapula) ?? rr?.Parent;
            if (gl == null || gr == null || rl == null || rr == null
                || gl.IsDestroyed || gr.IsDestroyed || rl.IsDestroyed || rr.IsDestroyed)
                return;
            if (gl == gr)
                return;
            if (gl.LocalRotation.IsDriven || gr.LocalRotation.IsDriven)
                return;

            float3 axis = gl.GlobalPosition - gr.GlobalPosition;
            axis.y = 0f;
            if (axis.LengthSquared < 1e-6f)
                return;
            axis = axis.Normalized;
            float3 mid = (gl.GlobalPosition + gr.GlobalPosition) * 0.5f;

            float sideL = float3.Dot(rl.GlobalPosition - mid, axis);
            float sideR = float3.Dot(rr.GlobalPosition - mid, axis);
            float target = (MathF.Abs(sideL) + MathF.Abs(sideR)) * 0.5f;
            if (target < 1e-4f)
                return;

            float before = MathF.Abs(MathF.Abs(sideL) - MathF.Abs(sideR));
            float lengthL = float3.Distance(gl.GlobalPosition, rl.GlobalPosition);
            float lengthR = float3.Distance(gr.GlobalPosition, rr.GlobalPosition);
            float lowest = MathF.Max(gl.GlobalPosition.y - lengthL, gr.GlobalPosition.y - lengthR);
            float highest = MathF.Min(gl.GlobalPosition.y + lengthL, gr.GlobalPosition.y + lengthR);
            if (lowest > highest)
                return;
            float level = System.Math.Clamp((rl.GlobalPosition.y + rr.GlobalPosition.y) * 0.5f, lowest, highest);
            Swing(gl, rl, mid, axis, target, level);
            Swing(gr, rr, mid, axis, -target, level);

            float afterL = float3.Dot(rl.GlobalPosition - mid, axis);
            float afterR = float3.Dot(rr.GlobalPosition - mid, axis);
            LumoraLogger.Debug($"QuadrupedIK: {label} girdles symmetrised - lateral roots were "
                           + $"{sideL:F3}/{sideR:F3} (asymmetry {before:F3}), now {afterL:F3}/{afterR:F3}");
        }

        static void Swing(Slot girdle, Slot root, float3 mid, float3 axis, float targetSide, float level)
        {
            float3 current = root.GlobalPosition - girdle.GlobalPosition;
            if (current.LengthSquared < 1e-8f)
                return;

            float3 rootPos = root.GlobalPosition;
            float side = float3.Dot(rootPos - mid, axis);
            float3 desiredRoot = rootPos + axis * (targetSide - side);
            float3 desired = desiredRoot - girdle.GlobalPosition;
            float height = level - girdle.GlobalPosition.y;
            float radius = MathF.Sqrt(MathF.Max(current.LengthSquared - height * height, 0f));
            desired.y = 0f;
            if (desired.LengthSquared < 1e-8f)
                desired = axis * (targetSide < 0f ? -1f : 1f);
            desired = desired.Normalized * radius + float3.Up * height;

            var swing = FabrikSolver.FromToRotation(current.Normalized, desired.Normalized, float3.Up);
            girdle.GlobalRotation = (swing * girdle.GlobalRotation).Normalized;
        }
    }

    // skeleton still settling at equip with mesh rebuild, skeleton rebind, root rescale, and a bad capture becomes
    // the permanent pose. retry on RestLooksCollapsed not a fixed wait -xlinka
    private const int MaxRestCaptureAttempts = 90;
    private const int MaxBindWait = 60;
    private bool _restPlaced;

    private void RecaptureUntilSane(int attempt, int revision)
    {
        if (IsDestroyed || revision != _equipRevision || UserRoot.Target == null)
            return;

        if (attempt == 0 || !_restPlaced)
        {
            // waits a while for a loading mesh, its bind pose is the rest
            _restPlaced = ReleaseBoneDrives(mayWait: attempt < MaxBindWait);
            if (!_restPlaced)
            {
                Slot.RunInUpdates(1, () => RecaptureUntilSane(attempt + 1, revision));
                return;
            }
        }
        if (attempt == 0 || attempt == 1 || attempt == 10)
            Rig.Target?.LogGirdleSpan($"capture-attempt-{attempt}");

        EnsureSolver();
        _isInitialized = _solver.IsReady;

        if (_solver.IsReady && !_solver.RestLooksCollapsed)
        {
            StoreRestPose();
            _restRevision.Value++;
            ResumeOnceSent(revision, 0);
            MeasureSoleOffset();
            _remeasure = true;
            LogLimbConstraintsOnce();
            if (attempt > 0)
                LumoraLogger.Debug($"QuadrupedIK: rest pose settled after {attempt} extra capture(s), "
                               + $"bodyLength={_solver.RestBodyLength:F3}");
            return;
        }

        if (attempt >= MaxRestCaptureAttempts)
        {
            StoreRestPose();
            _restRevision.Value++;
            ResumeOnceSent(revision, 0);
            LumoraLogger.Warn($"QuadrupedIK: rest pose still looks collapsed after {attempt} captures "
                            + $"(bodyLength={_solver.RestBodyLength:F3}); solving on it anyway");
            return;
        }

        Slot.RunInUpdates(1, () => RecaptureUntilSane(attempt + 1, revision));
    }

    // sync sends the fields value at send time so a solve before the send ships its pose as the bloody rest
    // solve waits till the bones have gone out -xlinka
    private const int MaxSendWait = 20;

    private void ResumeOnceSent(int revision, int waited)
    {
        if (IsDestroyed || revision != _equipRevision)
            return;
        if (waited < MaxSendWait && RestStillUnsent())
        {
            Slot.RunInUpdates(1, () => ResumeOnceSent(revision, waited + 1));
            return;
        }
        _suspendSolve = false;
    }

    private bool RestStillUnsent()
    {
        var bones = AllDrivenBones;
        for (int i = 0; i < bones.Count; i++)
        {
            var bone = bones[i];
            if (bone != null && !bone.IsDestroyed && (bone.LocalPosition.IsSyncDirty || bone.LocalRotation.IsSyncDirty))
                return true;
        }
        return false;
    }

    public void OnUnequip(AvatarSocket slot)
    {
        _equipRevision++;
        _suspendSolve = true;
        ResetPoseToRest();
        CommitBonePose();
        _gait.Reset();
        _setUpHere = false;
        UserRoot.Target = null!;
        LumoraLogger.Debug($"QuadrupedIK: unequipped from {slot.Node.Value}");
    }

    // solve writes are machine-local so commit the rest pose as real writes while the wearer still owns it
    // every machine, later joiner and save then hold the same rest -xlinka
    private void CommitBonePose()
    {
        if (UnderAnotherPerson())
            return;
        foreach (var bone in AllDrivenBones)
        {
            if (bone == null || bone.IsDestroyed)
                continue;
            bone.LocalPosition.ForceSet(bone.LocalPosition.Value);
            bone.LocalRotation.ForceSet(bone.LocalRotation.Value);
        }
    }

    // taken off, every machine puts the animal back in its captured rest
    // four legs keep no stored rest, so a held pose would become the next capture's rest -xlinka
    private void TrackWearer()
    {
        if (_form == null || _form.IsDestroyed)
            _form = OwnParts.Above<AvatarForm>(Slot);
        bool worn = _form is { IsDestroyed: false } form && form.Wearer != null;
        if (worn == _wasWorn)
            return;
        _wasWorn = worn;
        if (!worn && _solver.IsReady)
        {
            using (World?.DataModelPermissions?.EnterSystemBypass())
                ResetPoseToRest();
        }
        if (!worn && !_setUpHere)
        {
            _isInitialized = false;
            _otherWearerWait = -1;
        }
    }

    // mandatory gate, input receivers live on the global input interface and dispatch ignores Enabled and world
    // updates
    // background-world throttle misses this phase. an unworn avatar has to keep its pose since import attaches this
    // solver too
    // UserRoot.Target is set by SetupTracking, equip only, so its the worn test -xlinka
    private bool CanRun()
        => IKEnabled.Value
           && Enabled.Value
           && _isInitialized
           && !IsDestroyed
           && Slot.IsActive
           && World != null
           && World.IsFocused
           && UserRoot.Target != null
           && !UserRoot.Target.IsDestroyed
           && Slot.ActiveUserRoot == UserRoot.Target;

    public override void OnUpdate(float delta)
    {
        base.OnUpdate(delta);
        TrackWearer();
        FollowViewReference();
        using (World?.DataModelPermissions?.EnterSystemBypass())
            StartForOtherWearer();
        float frameDelta = MathF.Max(World?.Time.Delta ?? 0f, 0f);
        if (!CanRun() || _suspendSolve || SolveWaits())
        {
            _heldDelta += frameDelta;
            return;
        }
        ulong solveFrame = World?.Time.UpdateIndex ?? 0;
        _solveDelta = solveFrame - _lastSolveFrame <= 16 ? _heldDelta + frameDelta : frameDelta;
        _heldDelta = 0f;
        _lastSolveFrame = solveFrame;

        using var bypass = World?.DataModelPermissions?.EnterSystemBypass();
        _upright.Enter(UserRoot.Target?.Slot);
        try
        {
            UpdatePlacement(_solveDelta);
            if (UseProceduralGait.Value && Rig.Target is { IsDestroyed: false } rig)
                TickGait(rig);
            SolveBody();
        }
        finally
        {
            _upright.Leave();
        }
    }

    private readonly UprightFrame _upright = new();

    private Slot? _lodRoot;
    private ulong _lodRootAt = ulong.MaxValue;
    private float _solveDelta = 1f / 60f;
    private float _heldDelta;
    private ulong _lastSolveFrame;

    private bool SolveWaits()
    {
        if (IsUnderLocalUser)
            return false;
        ulong frame = World?.Time.UpdateIndex ?? 0;
        if (_lodRootAt == ulong.MaxValue || frame - _lodRootAt > 60 || frame < _lodRootAt)
        {
            _lodRoot = AvatarViewLod.RootOf(Slot);
            _lodRootAt = frame;
        }
        return !AvatarViewLod.Look(_lodRoot).PoseFrame(frame);
    }

    private void TickGait(QuadrupedRig rig)
    {
        float dt = _solveDelta;
        if (dt <= 0f)
            return;
        RefreshPawProxies();

        if (!rig.TryGetGirdle(front: true, out float3 frontCentre, out float frontTrack, out _, out _)
            || !rig.TryGetGirdle(front: false, out float3 rearCentre, out float rearTrack, out _, out _))
        {
            if (!_gaitBlockedLogged)
            {
                _gaitBlockedLogged = true;
                LumoraLogger.Warn("QuadrupedIK: gait cannot tick, a girdle has no limb root mapped; no paw will ever plant");
            }
            return;
        }

        float3 forward = PlaceDirection(rig.BodyForward);
        float3 right = float3.Cross(forward, float3.Up);
        if (right.LengthSquared < 1e-8f)
        {
            if (!_gaitBlockedLogged)
            {
                _gaitBlockedLogged = true;
                LumoraLogger.Warn($"QuadrupedIK: gait cannot tick, body forward {forward} is vertical; no paw will ever plant");
            }
            return;
        }
        right = right.Normalized;

        float bodyLength = EffectiveBodyLength();
        float groundY = ResolveGroundY(rig);
        _lastGroundY = groundY;
        _grounding.Update(UserRoot.Target, dt, _upright);
        float3 rootDelta = FollowUserSize() ? float3.Zero : _grounding.RootDelta;

        var bodySlot = rig.Slot;
        bool restStance = _restStanceBodyLength > 0f && bodySlot != null && !bodySlot.IsDestroyed;
        float3 chestRef = restStance ? PlacePoint(bodySlot!.LocalPointToGlobal(_restChestLocal)) : frontCentre;
        float3 pelvisRef = restStance ? PlacePoint(bodySlot!.LocalPointToGlobal(_restPelvisLocal)) : rearCentre;
        // live measured length over captured, NOT EffectiveBodyLength. a BodyLength override scales gait thresholds
        // and mustnt stretch the authored stance
        float stanceScale = restStance ? StanceScale : 1f;
        float width = MathF.Max(StanceWidth.Value, 0.1f);
        float stretchLimit = MathF.Max(MaxLegStretch.Value, 0.5f);

        for (int i = 0; i < QuadLimb.Count; i++)
        {
            var id = (QuadLimbId)i;
            bool front = QuadLimb.IsFront(id);

            float3 home;
            if (restStance && _hasRestStance[i])
            {
                var offset = _restPawOffset[i];
                home = (front ? chestRef : pelvisRef)
                       + forward * (offset.x * stanceScale)
                       + right * (offset.y * stanceScale * width);
            }
            else
            {
                float track = front ? frontTrack : rearTrack;
                float side = QuadLimb.IsLeft(id) ? -1f : 1f;
                home = (front ? frontCentre : rearCentre) + right * (side * track * 0.5f * width);
            }
            home.y = groundY;

            // stretch test from the LIVE limb root, last frames solve, against the legs straight length, off when the
            // rig has no chain
            _limbReach[i] = 0f;
            _limbRoots[i] = home;
            if (_solver.TryGetLimbReach(id, out float3 root, out _)
                && _solver.TryGetLimbInfo(id, out _, out float length, out _)
                && length > 1e-4f)
            {
                float limit = MathF.Max(stretchLimit, _restReachRatio[i] + StretchMargin);
                _limbRoots[i] = root;
                _limbReach[i] = length * limit;

            }
            _homePoints[i] = home;
            float3 moved = _hasLastHome ? home - _lastHome[i] : float3.Zero;
            moved.y = 0f;
            _homeDelta[i] = moved;
            _lastHome[i] = home;
        }
        _hasLastHome = true;

        // velocity from the body-fixed references too, so a swinging scapula doesn't read as movement
        float3 bodyCentre = restStance ? (chestRef + pelvisRef) * 0.5f : (frontCentre + rearCentre) * 0.5f;
        float3 travelled = _hasBodyCentre ? bodyCentre - _lastBodyCentre : float3.Zero;
        travelled.y = 0f;
        _lastBodyCentre = bodyCentre;
        _hasBodyCentre = true;
        float instantSpeed = MathF.Min(travelled.Length / dt, 100f);
        _bodySpeed += (instantSpeed - _bodySpeed) * (1f - MathF.Exp(-dt * 8f));

        var input = new QuadGaitInput
        {
            Dt = dt,
            BodyCentre = bodyCentre,
            BodyForward = forward,
            BodyLength = bodyLength,
            StrideLength = MathF.Max(StrideLength.Value, 0.05f) * bodyLength,
            DutyFactor = DutyFactor.Value,
            StepHeight = StepHeight.Value * bodyLength,
            StepThreshold = StepThreshold.Value * bodyLength,
            StepAngleThresholdDeg = StepAngleThreshold.Value,
            StepPrediction = MathF.Max(StepPrediction.Value, 0f),
            StepDuration = StepDuration.Value > 0f ? StepDuration.Value : 0.25f,
            // older saves load these as 0 so biped default, not zero stride
            SidewaysRatio = SidewaysStrideRatio.Value > 0f ? System.Math.Clamp(SidewaysStrideRatio.Value, 0.1f, 1f) : 0.5f,
            BackwardsRatio = BackwardsStrideRatio.Value > 0f ? System.Math.Clamp(BackwardsStrideRatio.Value, 0.1f, 1f) : 0.75f,
            // m/s at the wearer's size, same as the walk it keeps up with
            MaxStepVelocity = MathF.Max(MaxStepVelocity.Value, 0.1f) * MathF.Max(UserRoot.Target?.GlobalScale ?? 1f, 0.01f),
            GroundY = groundY,
            Grounded = _grounding.Grounded,
            RootDelta = rootDelta,
            Mode = GaitMode.Value,
            Home = _homePoints,
            HomeDelta = _homeDelta,
            LimbRoots = _limbRoots,
            LimbReach = _limbReach,
            Proxies = _pawProxies,
            PawClearance = _solver.PawGroundClearance,
            ConformScale = MathF.Max(GroundConformScale.Value, 0.01f),
        };

        _gait.Tick(in input);
    }

    private float _gaitUserSize;

    private bool FollowUserSize()
    {
        var root = UserRoot.Target?.Slot;
        if (root == null || root.IsDestroyed)
            return false;
        float size = MathF.Abs(root.GlobalScale.x);
        if (size <= 1e-6f || !float.IsFinite(size))
            return false;
        float seen = _gaitUserSize;
        _gaitUserSize = size;
        if (seen <= 0f || MathF.Abs(size - seen) <= seen * 1e-6f)
            return false;

        float ratio = size / seen;
        float3 to = root.GlobalPosition;
        float3 from = to - _grounding.RootDelta;
        _gait.Resize(from, to, ratio);
        for (int i = 0; i < _lastHome.Length; i++)
            _lastHome[i] = to + (_lastHome[i] - from) * ratio;
        _lastBodyCentre = to + (_lastBodyCentre - from) * ratio;
        _bodySpeed *= ratio;
        return true;
    }

    protected static bool IsNodeTracked(Lumora.Core.Input.InputInterface? input, BodyNode node)
    {
        var device = input?.GetBodyNode(node);
        return device != null && device.IsTracking;
    }

    private float ResolveGroundY(QuadrupedRig rig)
    {
        var userSlot = UserRoot.Target?.Slot;
        if (userSlot != null && !userSlot.IsDestroyed)
            return userSlot.GlobalPosition.y;

        // no user root on a standalone prop or preview, use the lowest paw so it stands on its own feet
        float lowest = float.MaxValue;
        for (int i = 0; i < QuadLimb.Count; i++)
        {
            var paw = rig.TryGetLimbBone((QuadLimbId)i, QuadLimb.SegPaw);
            if (paw != null && !paw.IsDestroyed)
                lowest = MathF.Min(lowest, paw.GlobalPosition.y);
        }
        return lowest == float.MaxValue ? Slot.GlobalPosition.y : lowest;
    }

    private void SolveBody()
    {
        var rig = Rig.Target;
        if (rig == null || rig.IsDestroyed || !_solver.IsReady)
            return;

        if (_remeasure || _standingEye <= 1e-4f || FitIsStale())
            Remeasure();

        // rest pose first then targets, the chassis needs this frames stand heights and the paw gate this frames limb
        // roots and reaches, both from the rest measurement
        // targets built off last frames solved pose feed the solve its own output
        PushSolverSettings(rig);
        _carrier.Rest();
        _solver.BeginFrame();
        if (RetrySoleOffset())
        {
            PushSolverSettings(rig);
            _solver.BeginFrame();
            _remeasure = true;
        }
        OnFrameBegun();

        BuildPawTargets(rig);
        var chassis = BuildChassisTarget(rig);
        var head = BuildHeadTarget();

        LogSolveDiagnostics(in chassis, in head);

        float lift = 0f;
        int swinging = 0;
        for (int i = 0; i < QuadLimb.Count; i++)
        {
            if (_limbTracked[i] || !_gait.Limbs[i].Init)
                continue;
            lift += _gait.Limbs[i].StepLift;
            swinging++;
        }
        float bob = swinging > 0 ? MathF.Min(BodyBob.Value, 0.01f) * EffectiveBodyLength() * (lift / swinging) : 0f;
        _bodyBobOffset = float3.Lerp(_bodyBobOffset, float3.Up * bob, 1f - MathF.Exp(-_solveDelta * 8f));

        _solver.LocomotionOffset = _bodyBobOffset;
        _solver.Solve(_pawTargets, in head, in chassis);
        float stoop = head.Valid && _setUpHere ? _solver.StoopReach(head.Position) : 0f;
        _stoop += (stoop - _stoop) * (1f - MathF.Exp(-_solveDelta * 3f));
        OnBodySolved(in head);
        if (_placed)
            _carrier.Carry(_pivot, _shiftWorld, _turn);
        LogPostSolve(rig);
    }

    // what a live frame and the standing fit both solve with
    private void PushSolverSettings(QuadrupedRig rig)
    {
        // cone must fold as far as the crouch or the legs straighten and stretch instead of bending
        _solver.MinLimbFoldScale = System.Math.Clamp(MinCrouchScale.Value, 0.05f, 1f) * StandExtension;
        bool authored = SoleOffset.Value > 1e-4f;
        _solver.SoleOffset = authored ? SoleOffset.Value : _measuredSoleOffset * StanceScale;
        for (int i = 0; i < QuadLimb.Count; i++)
            _solver.PawSoleOffset[i] = authored ? 0f : _measuredPawSole[i] * StanceScale;
        _solver.MaxStretch = MathF.Max(LimbStretch.Value, 1f);
        _solver.BendGoalWeight = BendGoalWeight.Value;
        _solver.SpineStiffness = SpineStiffness.Value;
        _solver.NeckStiffness = NeckStiffness.Value;
        _solver.MaxHeadYaw = MaxHeadYaw.Value;
        _solver.MaxBodyRoll = MaxBodyRoll.Value;
        _solver.BodyForward = PlaceDirection(rig.BodyForward);
        _solver.GroundY = _lastGroundY;
        _solver.TimeSeconds = World != null ? (float)World.Time.TotalTime : 0f;
    }

    // the synced refs, not a list only the machine that set this up ever filled
    private void RefreshPawProxies()
    {
        _pawProxies[(int)QuadLimbId.FrontLeft] = _frontLeftPawProxy.Target;
        _pawProxies[(int)QuadLimbId.FrontRight] = _frontRightPawProxy.Target;
        _pawProxies[(int)QuadLimbId.RearLeft] = _rearLeftPawProxy.Target;
        _pawProxies[(int)QuadLimbId.RearRight] = _rearRightPawProxy.Target;
    }

    private AvatarPoseDriver? PawDriver(int limb) => (QuadLimbId)limb switch
    {
        QuadLimbId.FrontLeft => _frontLeftPawNode.Target,
        QuadLimbId.FrontRight => _frontRightPawNode.Target,
        QuadLimbId.RearLeft => _rearLeftPawNode.Target,
        _ => _rearRightPawNode.Target,
    };

    // leg ownership requires both the equipped driver and the wearers replicated tracking state - xlinka
    private bool PawDriven(int limb)
    {
        var driver = PawDriver(limb);
        if (driver == null || driver.IsDestroyed || driver.Node.Value == BodyNode.NONE)
            return false;
        return UserRoot.Target?.IsLocalUserRoot == true
            ? driver.IsEquipped && driver.IsTrackingAndActive
            : driver.IsTrackingAndActive;
    }

    private void BuildPawTargets(QuadrupedRig rig)
    {
        float weight = System.Math.Clamp(PawIKWeight.Value, 0f, 1f);
        bool procedural = UseProceduralGait.Value;
        RefreshPawProxies();

        for (int i = 0; i < QuadLimb.Count; i++)
        {
            ref var target = ref _pawTargets[i];

            // tracker only owns a leg within the limbs reach of its root and not above it, else the bloody animal
            // rears up -xlinka
            bool tracked = false;
            if (PawBodyNode((QuadLimbId)i) is var pawNode && pawNode != BodyNode.NONE
                && PawDriven(i)
                && _pawProxies[i] is { IsDestroyed: false } proxySlot
                && _solver.TryGetLimbReach((QuadLimbId)i, out float3 limbRoot, out float reach))
            {
                float3 candidate = proxySlot.GlobalPosition;
                tracked = candidate.y <= limbRoot.y
                          && float3.Distance(limbRoot, candidate) <= reach;
            }
            _limbTracked[i] = tracked;

            if (tracked && _pawProxies[i] is { IsDestroyed: false } trackedProxy)
            {
                float3 trackedPos = trackedProxy.GlobalPosition;
                trackedPos.y += _solver.PawGroundClearance[i];

                target.Valid = true;
                target.Position = trackedPos;
                target.Rotation = AvatarPoseDriver.RotationInOwnFrame(trackedProxy);
                target.PositionWeight = weight;
                target.RotationWeight = weight;
                target.HasBendGoal = false;
                // tracked paws go where the wearer put them, off the floor too. ground conform would drag a lifted
                // paw back down
                target.GroundAlign = false;
                target.HasGroundRotation = false;
                target.StepLift = 0f;
                target.HasSupportPosition = false;
                continue;
            }

            if (!procedural)
            {
                target.Valid = false;
                continue;
            }

            ref var limb = ref _gait.Limbs[i];

            // until the gait first plants this limb the target is invalid and the leg holds bind pose
            // never read the proxy here, with a pose driver on it it sits at the wearer's hand
            float3 position = limb.CurrentPos;

            // lift by the paw bone's authored height above the sole plane, or a paw bone inside the foot buries it in the floor
            position.y += _solver.PawGroundClearance[i];

            target.Valid = limb.Init;
            target.Position = position;
            target.Rotation = limb.CurrentRot;
            target.PositionWeight = weight;
            target.RotationWeight = weight;
            target.HasBendGoal = false;
            target.GroundAlign = true;
            target.GroundNormal = limb.GroundNormal.LengthSquared > 1e-8f ? limb.GroundNormal : float3.Up;
            target.GroundForward = PlaceDirection(rig.BodyForward);
            target.HasGroundRotation = true;
            target.GroundRotation = limb.CurrentRot;
            target.StepLift = limb.StepLift;
            target.HasSupportPosition = limb.Init;
            target.SupportPosition = limb.Planted + float3.Up * _solver.PawGroundClearance[i];
        }
    }

    private QuadrupedIKSolver.ChassisTarget BuildChassisTarget(QuadrupedRig rig)
        => BuildChassisTargetCore(rig, standing: false);

    private QuadrupedIKSolver.ChassisTarget BuildChassisTargetCore(QuadrupedRig rig, bool standing)
    {
        var chassis = default(QuadrupedIKSolver.ChassisTarget);
        if (!UseProceduralGait.Value)
            return chassis;

        if (!rig.TryGetGirdle(front: true, out float3 frontCentre, out float frontTrack, out _, out _)
            || !rig.TryGetGirdle(front: false, out float3 rearCentre, out float rearTrack, out _, out _))
            return chassis;

        if (_solver.SpineCount < 2)
            return chassis;

        // each girdle rides its own paw pair, pitch comes from the pairs sitting at different heights
        // contact heights, not swing heights, root ground plane until a pair has planted
        float frontGround = !standing && _grounding.Grounded && _gait.TryGirdleGroundHeight(front: true, out float fg) ? fg : _lastGroundY;
        float rearGround = !standing && _grounding.Grounded && _gait.TryGirdleGroundHeight(front: false, out float rg) ? rg : _lastGroundY;

        // uses CALIBRATED user height not an equip-time pose, equipping while crouched would bake the crouch in -xlinka
        float crouch = standing ? 1f : CrouchHere();
        float move = standing ? 0f : MoveBlend;
        float chestStand = MathF.Min(_solver.RestChestStandHeight, StandCapFor(QuadLimbId.FrontLeft, QuadLimbId.FrontRight, move)) * crouch;
        float pelvisStand = MathF.Min(_solver.RestPelvisStandHeight, StandCapFor(QuadLimbId.RearLeft, QuadLimbId.RearRight, move)) * crouch;

        float comp = System.Math.Clamp(HeightCompensation.Value, 0f, 1f);
        // BeginFrame remeasures these anchors in the current root frame, limb-root midpoints can sit ahead of them
        // and must not shorten or shift the spine targets
        var chestTarget = PlacePoint(_solver.RestChestPosition);
        var pelvisTarget = PlacePoint(_solver.RestPelvisPosition);
        chestTarget.y = chestTarget.y + (frontGround + chestStand - chestTarget.y) * comp;
        pelvisTarget.y = pelvisTarget.y + (rearGround + pelvisStand - pelvisTarget.y) * comp;

        float gain = RollGain.Value;
        chassis.Valid = true;
        chassis.ChestPosition = chestTarget;
        chassis.PelvisPosition = pelvisTarget;
        chassis.FrontRoll = _grounding.Grounded ? _gait.GirdleRoll(front: true, frontTrack) * gain : 0f;
        chassis.RearRoll = _grounding.Grounded ? _gait.GirdleRoll(front: false, rearTrack) * gain : 0f;
        return chassis;
    }

    private float CrouchHere()
    {
        if (_setUpHere)
        {
            float measured = ResolveCrouchScale();
            float said = _wearerCrouch.Value;
            if (MathF.Abs(measured - said) >= CrouchSendStep || (measured >= 1f && said < 1f))
                _wearerCrouch.Value = measured;
            _shownCrouch = measured;
            return measured;
        }
        float target = System.Math.Clamp(_wearerCrouch.Value > 0f ? _wearerCrouch.Value : 1f, 0.05f, 1f);
        _shownCrouch += (target - _shownCrouch) * (1f - MathF.Exp(-_solveDelta * 10f));
        return _shownCrouch;
    }

    private float ResolveCrouchScale()
    {
        if (CrouchFollow.Value <= 1e-3f)
            return 1f;

        var userRoot = UserRoot.Target;
        var headSlot = userRoot?.HeadSlot;
        if (userRoot?.Slot == null || headSlot == null || headSlot.IsDestroyed)
            return 1f;

        float userHeight = Engine.Current?.InputInterface?.UserHeight ?? 0f;
        if (userHeight < 0.5f)
            return 1f;

        // seated lift lives in the space's own offset, which this frame leaves out
        float headAboveRoot = userRoot.TrackingSpaceSlot.GlobalPointToLocal(headSlot.GlobalPosition).y + userRoot.SeatedLift.Value;

        // a nod takes a headset down a few cm about the neck with nobody crouching, read it as if the head were level.
        // a screen camera turns in place so there it stays as it is -xlinka
        if (Engine.Current?.InputInterface?.IsVRActive == true)
        {
            floatQ turn = userRoot.TrackingSpaceSlot.GlobalRotationToLocal(headSlot.GlobalRotation);
            headAboveRoot += NeckToEyes.y - (turn * NeckToEyes).y;
        }

        // compared with the avatars real standing eye height, a view above or below that is for the legs to follow
        float standingEye = TryGetStandingEye(userRoot.Slot, out float eyes)
            ? userRoot.TrackingSpaceSlot.GlobalPointToLocal(userRoot.Slot.LocalPointToGlobal(float3.Up * eyes)).y + userRoot.SeatedLift.Value
            : StandingEyeHeight(userHeight);
        float raw = System.Math.Clamp(CrouchRatio(headAboveRoot, standingEye), 0f, 1f);
        float floor = System.Math.Clamp(MinCrouchScale.Value, 0.05f, 1f);
        float follow = System.Math.Clamp(CrouchFollow.Value, 0f, 1f);

        // blend toward the crouch, don't snap, so the knob is a real dial. 0 = fixed height
        return 1f + (System.Math.Clamp(raw, floor, 1f) - 1f) * follow;
    }

    // where a person's eyes sit off the pivot their head nods about, metres in the head's own frame
    private static readonly float3 NeckToEyes = float3.Up * 0.10f + float3.Backward * 0.08f;

    // 0.82 measured, 0.85 stands stiff-legged and 0.78 sinks into a crouch -xlinka
    private const float StandExtension = 0.82f;

    // standing still the animal stands as modelled up to this extension, moving it drops to StandExtension for stride
    // reach
    // capping a standing dog at 0.82 crouches it a third of a metre below its modelled pose, legs folded like a cat
    // about to pounce
    private const float IdleExtensionMax = 0.95f;

    // 0 standing, 1 from a body length a second (a walk)
    private float MoveBlend
    {
        get
        {
            float length = EffectiveBodyLength();
            return length > 1e-4f ? System.Math.Clamp(_bodySpeed / length, 0f, 1f) : 0f;
        }
    }

    private float _bodySpeed;
    private float3 _lastBodyCentre;
    private bool _hasBodyCentre;

    private float StandCapFor(QuadLimbId a, QuadLimbId b, float move)
    {
        float shortest = float.MaxValue;
        if (_solver.TryGetLimbInfo(a, out _, out float la, out _) && la > 1e-4f)
            shortest = MathF.Min(shortest, la);
        if (_solver.TryGetLimbInfo(b, out _, out float lb, out _) && lb > 1e-4f)
            shortest = MathF.Min(shortest, lb);
        if (shortest == float.MaxValue)
            return float.MaxValue;

        // cap is on the root and the chassis drives the spine bone under it so subtract the rest gap
        // leg ends at the paw bone, its clearance above the sole. leave that out and the animal stands low -xlinka
        int g = QuadLimb.IsFront(a) ? 0 : 1;
        float rest = MathF.Min(_restReachRatio[(int)a], _restReachRatio[(int)b]);
        float idle = System.Math.Clamp(rest, StandExtension, IdleExtensionMax);
        float clearance = (_solver.PawGroundClearance[(int)a] + _solver.PawGroundClearance[(int)b]) * 0.5f;
        // the view stays up when the body sinks, so a walk only sinks as far as the neck can lift the head back. a deer
        // with its neck straight up would sink 10 cm under its own eyes
        // limit the sink before scaling by speed, the other way round all of it lands in the first frame of a step and an
        // upright neck snaps straight every bloody time - xlinka
        float sink = MathF.Min(shortest * MathF.Max(idle - MovingStandExtension(idle), 0f), _solver.RestNeckLift)
                     * System.Math.Clamp(move, 0f, 1f);
        return MathF.Max(shortest * idle - sink + clearance - _rootAboveAnchor[g] * StanceScale, 0.05f);
    }

    // capture runs inside the equip before the user scale and any later rescale, so captured lengths go through this -xlinka
    private float StanceScale
        => _restStanceBodyLength > 0f ? MathF.Max(_solver.RestBodyLength, 0.05f) / _restStanceBodyLength : 1f;

    protected QuadrupedIKSolver.HeadTarget BuildHeadTarget()
    {
        var head = default(QuadrupedIKSolver.HeadTarget);
        var proxy = _headProxy.Target;
        if (proxy == null || proxy.IsDestroyed)
            return head;

        // the solver limits reach from the live neck anchor after the body moves
        head.Valid = true;
        head.Position = proxy.GlobalPosition;
        var bone = HeadBone;
        if (bone != null && Rig.Target != null)
        {
            float3 eyeOffset = bone.LocalPointToGlobal(_viewLocalOffset) - bone.GlobalPosition;
            head.Position -= EyeTurn(Rig.Target.BodyForward, AvatarPoseDriver.RotationInOwnFrame(proxy)) * eyeOffset;
        }
        head.Rotation = AvatarPoseDriver.RotationInOwnFrame(proxy);
        head.PositionWeight = 1f;
        head.RotationWeight = 1f;
        return head;
    }

    // how the eyes swing round the head bone with the view. a headset is the eyes so they turn about it fully. a screen
    // camera turns in place, there the head nods about its own bone and only the heading carries the eyes, pinning
    // them to the camera stood the neck bolt upright with the head hauled up and back to look down -xlinka
    private floatQ EyeTurn(float3 forward, floatQ view)
    {
        if (UserRoot.Target?.ActiveUser?.VRActive.Value == true)
            return FabrikSolver.ViewRotationDelta(forward, view);
        float3 look = view * float3.Backward;
        look.y = 0f;
        forward.y = 0f;
        if (look.LengthSquared < 1e-8f || forward.LengthSquared < 1e-8f)
            return floatQ.Identity;
        return FabrikSolver.FromToRotation(forward.Normalized, look.Normalized, float3.Up);
    }

    // SOMETHING ON TOP
    // a taur stands a person on this body, these let it solve the top half after the body -xlinka

    protected QuadrupedIKSolver Solver => _solver;
    protected float SolveDelta => _solveDelta;
    protected Slot? HeadProxySlot => _headProxy.Target;
    protected AvatarPoseDriver? HeadPoseDriver => _headNode.Target;

    // the wearer's node a leg follows when tracked, NONE for a leg nothing tracks
    protected virtual BodyNode PawBodyNode(QuadLimbId id) => PawBodyNodes[(int)id];

    // taur hands belong to the upper body, not front paws
    public virtual bool WearsHands => false;

    protected virtual void OnSolverCaptured(QuadrupedRig rig) { }
    // four legs get unseen hands, a body with hands of its own makes those instead
    protected virtual void OnEnsureProxies() => EnsureInvisibleHands();
    protected virtual void OnSetupTracking(UserRoot userRoot)
    {
        if (Engine.Current?.InputInterface?.IsVRActive != true)
            return;
        if (userRoot.LeftHandSlot != null && InvisibleHand(BodyNode.LeftHand) is { } left)
            EquipPoseNodeToBodySlot(userRoot.LeftHandSlot, left);
        if (userRoot.RightHandSlot != null && InvisibleHand(BodyNode.RightHand) is { } right)
            EquipPoseNodeToBodySlot(userRoot.RightHandSlot, right);
    }
    // the body is back at rest, nothing solved yet
    protected virtual void OnFrameBegun() { }
    protected virtual void OnBodySolved(in QuadrupedIKSolver.HeadTarget head) { }

    // placement follows the tracked user rather than the playspace origin
    // yaw and local shift apply around the rest pivot relative to the avatar root - xlinka
    private bool _placed;
    private bool _turning;
    private float _yaw;
    private float3 _shiftLocal;
    private float3 _pivot;
    private float3 _shiftWorld;
    // how far the body stands back for a lowered neck, see QuadrupedIKSolver.StoopReach
    private float _stoop;
    private floatQ _turn = floatQ.Identity;
    private float3 _restPivotLocal, _restHeadLocal, _restEyeLocal;
    private bool _hasPlaceRest, _hasPlaceEye;

    // where the rest body stands this frame
    protected float3 PlacePoint(float3 point) => _placed ? _pivot + _shiftWorld + _turn * (point - _pivot) : point;
    protected float3 PlaceDirection(float3 direction) => _placed ? _turn * direction : direction;

    // how far the head may lean off where the body stands before the body steps under it. a neck reaches little past
    // its rest so four legs follow early
    protected virtual float PlacementReach => MathF.Max(_solver.RestNeckReach * 0.3f, 0.02f);
    // 0..1, how much of a lean past that the body follows
    protected virtual float PlacementFollow => 1f;
    // turn threshold in radians and maximum turn rate in radians per second - xlinka
    protected virtual float PlacementTurnAngle => 0.9f;
    protected virtual float PlacementTurnSpeed => 3f;
    protected virtual bool PlacementReady => true;
    // a tracker that places the pivot itself
    protected virtual bool TryGetPlacementTracker(out float3 position)
    {
        position = default;
        return false;
    }

    // rest-space pivot and head position with the eyes as the quadruped turn pivot - xlinka
    protected virtual bool TryGetPlacementRest(out float3 pivot, out float3 head)
    {
        pivot = head = default;
        var bone = HeadBone;
        if (bone == null || bone.IsDestroyed)
            return false;
        head = bone.GlobalPosition;
        pivot = ViewPoint() is { } view ? view.GlobalPosition : head;
        return true;
    }

    private Slot? ViewPoint()
    {
        foreach (var point in OwnParts.Components<AvatarReferencePoint>(Slot))
        {
            if (point.Kind.Value == AvatarReferenceKind.View && point.Slot is { IsDestroyed: false } view)
                return view;
        }
        return null;
    }

    // inside the capture's upright frame, bones at rest
    private void CapturePlacement()
    {
        _placed = false;
        _turning = false;
        _yaw = 0f;
        _shiftLocal = float3.Zero;
        _shiftWorld = float3.Zero;
        _stoop = 0f;
        _turn = floatQ.Identity;
        _hasPlaceRest = false;
        _hasPlaceEye = false;
        if (!_solver.IsReady || Slot == null || !TryGetPlacementRest(out float3 restPivot, out float3 restHead))
            return;
        _hasPlaceRest = true;
        _restPivotLocal = Slot.GlobalPointToLocal(restPivot);
        _restHeadLocal = Slot.GlobalPointToLocal(restHead);
        if (ViewPoint() is { } eye)
        {
            _restEyeLocal = Slot.GlobalPointToLocal(eye.GlobalPosition);
            _hasPlaceEye = true;
        }
    }

    // before the gait reads where the body stands this frame
    private void UpdatePlacement(float dt)
    {
        var rig = Rig.Target;
        var root = Slot;
        if (!_hasPlaceRest || !PlacementReady || rig == null || rig.IsDestroyed || root == null)
        {
            _placed = false;
            return;
        }
        _pivot = root.LocalPointToGlobal(_restPivotLocal);
        float3 rootForward = FlatDirection(rig.BodyForward, float3.Backward);

        // another machine takes where the wearer's machine put the body. worked out here from the head it was sent,
        // the turn only starting past an angle, where a body ended up came down to what each machine had seen of the
        // head and a guest saw the deer half a metre round from where its wearer had it -xlinka
        if (!_setUpHere && UserRoot.Target is not { IsLocalUserRoot: true })
        {
            float follow = dt > 0f ? 1f - MathF.Exp(-dt * 12f) : 0f;
            _yaw = WrapAngle(_yaw + WrapAngle(_wearerYaw.Value - _yaw) * follow);
            _turn = floatQ.AxisAngle(float3.Up, _yaw);
            float3 sent = _wearerShift.Value;
            _shiftLocal = float.IsFinite(sent.x) && float.IsFinite(sent.z) ? float3.Lerp(_shiftLocal, sent, follow) : float3.Zero;
            _shiftWorld = root.GlobalRotation * _shiftLocal;
            _placed = true;
            return;
        }

        bool settled = !_turning;
        // walking and desktop heading realign immediately while tracked standing uses the turn threshold - xlinka
        if (HeadProxySlot is { IsDestroyed: false } headProxy && HeadPoseDriver?.IsEquippedAndActive == true && dt > 0f)
        {
            float3 look = headProxy.GlobalRotation * float3.Backward;
            look.y = 0f;
            if (look.LengthSquared > 1e-6f)
            {
                float off = WrapAngle(SignedYaw(rootForward, look.Normalized) - _yaw);
                bool headset = UserRoot.Target?.ActiveUser?.VRActive.Value == true;
                float start = headset && MoveBlend < 0.2f ? MathF.Max(PlacementTurnAngle, 0.05f) : 0.06f;
                if (!_turning && MathF.Abs(off) > start)
                    _turning = true;
                if (_turning)
                {
                    float most = MathF.Max(PlacementTurnSpeed, 0.1f) * dt;
                    _yaw = WrapAngle(_yaw + System.Math.Clamp(off * (1f - MathF.Exp(-dt * 6f)), -most, most));
                    if (MathF.Abs(off) < 0.06f)
                        _turning = false;
                }
            }
        }
        _turn = floatQ.AxisAngle(float3.Up, _yaw);

        // without a pivot tracker move the body under an overextended head without a distance cap - xlinka
        float3 shift = root.GlobalRotation * _shiftLocal;
        float3 restPivot = _pivot + shift;
        float3 off3;
        float inner, reach;
        if (TryGetPlacementTracker(out float3 tracked))
        {
            off3 = tracked - restPivot;
            inner = 0.01f;
            reach = 0.02f;
        }
        else
        {
            if (HeadProxySlot is not { IsDestroyed: false } view || HeadPoseDriver?.IsEquippedAndActive != true)
            {
                _shiftWorld = shift;
                _placed = true;
                return;
            }
            // the head under the view, the eyes rest offset turned with the view. the head bone still holds last
            // frames solve here and turning just the head mustnt slide the body
            float3 restHead = root.LocalPointToGlobal(_restHeadLocal);
            float3 eyes = (_hasPlaceEye ? root.LocalPointToGlobal(_restEyeLocal) : restHead) - restHead;
            float3 headNow = view.GlobalPosition - EyeTurn(rootForward, view.GlobalRotation) * eyes;
            off3 = headNow - (restPivot + _turn * (restHead + rootForward * _stoop - _pivot));
            reach = MathF.Max(PlacementReach, 1e-3f);
            inner = reach * 0.3f;
        }
        off3.y = 0f;
        float distance = off3.Length;
        if (distance > inner && dt > 0f)
        {
            float rate = distance > reach ? 6f : 1f;
            float3 wanted = shift + off3 * ((distance - inner) / distance) * System.Math.Clamp(PlacementFollow, 0f, 1f);
            shift = float3.Lerp(shift, wanted, 1f - MathF.Exp(-dt * rate));
            settled &= distance <= inner * 1.5f;
        }
        if (!float.IsFinite(shift.x) || !float.IsFinite(shift.z))
            shift = float3.Zero;
        _shiftLocal = root.GlobalRotation.Inverse * shift;
        _shiftWorld = shift;
        _placed = true;
        SendPlacement(settled);
    }

    // a step at a time while it moves, then once more where it came to rest so every copy ends up on the same spot
    private void SendPlacement(bool settled)
    {
        float yawOff = MathF.Abs(WrapAngle(_yaw - _wearerYaw.Value));
        if (yawOff >= YawSendStep || (settled && yawOff > 1e-4f))
            _wearerYaw.Value = _yaw;
        float shiftOff = (_shiftLocal - _wearerShift.Value).Length;
        if (shiftOff >= ShiftSendStep || (settled && shiftOff > 1e-4f))
            _wearerShift.Value = _shiftLocal;
    }

    private readonly Sync<float> _wearerYaw = new();
    private readonly Sync<float3> _wearerShift = new();
    private const float YawSendStep = 0.01f;
    private const float ShiftSendStep = 0.005f;

    private static float3 FlatDirection(float3 v, float3 fallback)
    {
        v.y = 0f;
        return v.LengthSquared > 1e-8f ? v.Normalized : fallback;
    }

    private static float SignedYaw(float3 from, float3 to)
        => WrapAngle(MathF.Atan2(to.x, to.z) - MathF.Atan2(from.x, from.z));

    private static float WrapAngle(float angle)
    {
        while (angle > MathF.PI) angle -= 2f * MathF.PI;
        while (angle <= -MathF.PI) angle += 2f * MathF.PI;
        return angle;
    }

    protected virtual System.Collections.Generic.IReadOnlyList<Slot> AllDrivenBones => _solver.DrivenBones;
    protected virtual System.Collections.Generic.IEnumerable<Slot> PoseBones(QuadrupedRig rig) => rig.GetPoseBones();
    protected virtual void ResetPoseToRest()
    {
        _carrier.Rest();
        _solver.ResetToDefaultPose();
    }

    // where the wearers eyes sit standing tall, the view the fit lines up and the crouch measures against
    // the full height read as eye height stands every animal at 93% on a screen with its view fitted 12.5 cm over the
    // camera. a headset is the eyes the height was measured from, a screen puts its view a heads top under it -xlinka
    protected float StandingEyeHeight(float userHeight)
    {
        float eyes = Engine.Current?.InputInterface?.HeadDevice?.IsTracked == true
            ? userHeight * BodyHeight.EyeShare
            : userHeight - InputInterface.EYE_HEAD_OFFSET;
        return MathF.Max(eyes, 0.5f);
    }
    // body height as a share of standing, from how far the wearer's head went down. the eyes go down with the view,
    // a share of the wearer's own height sank a deer 15 cm for a view that went down 36 -xlinka
    protected virtual float CrouchRatio(float headAboveRoot, float standingEye)
    {
        float space = MathF.Abs(UserRoot.Target?.TrackingSpaceSlot?.GlobalScale.y ?? 1f);
        float drop = (standingEye - headAboveRoot) * (space > 1e-6f ? space : 1f);
        return 1f - drop / MathF.Max(_solver.RestChestStandHeight, 0.05f);
    }
    // how straight the legs stand on the move, against how straight they stand still
    protected virtual float MovingStandExtension(float idle) => StandExtension;
    protected virtual void ReturnPoseUntouched()
    {
        _carrier.Rest();
        _solver.ReturnUntouchedToRest();
    }

    protected static Slot? BodySlotFor(UserRoot userRoot, BodyNode node) => node switch
    {
        BodyNode.LeftHand => userRoot.LeftHandSlot,
        BodyNode.RightHand => userRoot.RightHandSlot,
        BodyNode.LeftFoot => userRoot.LeftFootSlot,
        BodyNode.RightFoot => userRoot.RightFootSlot,
        _ => null,
    };

    // ATTACH BRANCH
    // the one biped, quadruped or taur decision for every attach site, disagreement = two solvers and flicker
    // null = none of the four-legged ones, caller runs the biped path -xlinka
    public static QuadrupedIK? TryAttachFor(Slot avatarSlot, SkeletonBuilder skeleton, HumanoidRig? bipedRig)
    {
        if (avatarSlot == null || avatarSlot.IsDestroyed || skeleton == null || !skeleton.IsBuilt.Value)
            return null;

        // the form keeps the answer so the guess runs once per avatar and never again on equip -xlinka
        var form = avatarSlot.GetComponent<AvatarForm>();
        var chosen = form?.BodyType.Value ?? AvatarBodyType.Unknown;
        if (chosen == AvatarBodyType.Biped)
        {
            // two legs was picked over an earlier guess, its four-legged solver stands down and nothing gets deleted
            foreach (var quad in OwnParts.Components<QuadrupedIK>(avatarSlot))
                if (quad.Enabled.Value)
                    quad.Enabled.Value = false;
            return null;
        }

        // before the four-legged guess, which reads humanoid arms as forelegs
        if (chosen == AvatarBodyType.Taur || (chosen == AvatarBodyType.Unknown && TaurIK.LooksTaur(avatarSlot, skeleton, bipedRig)))
        {
            var taur = TaurIK.AttachFor(avatarSlot, skeleton, bipedRig, form);
            if (taur != null || chosen == AvatarBodyType.Taur)
                return taur;
        }

        var rig = OwnParts.Component<QuadrupedRig>(avatarSlot);
        bool preexisting = rig != null;
        // picked four legs over a taur, the taur map has no head so the animal gets mapped again
        if (rig != null && chosen == AvatarBodyType.Quadruped && TaurBody.IsTaurMap(rig, bipedRig))
        {
            rig.Bones.Clear();
            rig.PopulateFromSkeleton(skeleton);
        }

        if (rig == null)
        {
            if (chosen != AvatarBodyType.Quadruped && !QuadrupedRig.LooksQuadruped(skeleton, bipedRig))
            {
                Settle(form, AvatarBodyType.Biped);
                return null;
            }
            rig = avatarSlot.AttachComponent<QuadrupedRig>();
            rig.PopulateFromSkeleton(skeleton);
        }

        // scored quadruped but the bones dont resolve into four legs so back out fully, a half-populated rig sends
        // every later site down the quadruped branch with nothing to solve
        if (!rig.IsQuadruped)
        {
            LumoraLogger.Warn(
                $"QuadrupedIK: skeleton scored quadruped but only {rig.Bones.Count} bones mapped and the four "
                + "legs did not resolve - falling back to the biped path");
            if (!preexisting)
                rig.Destroy();
            Settle(form, AvatarBodyType.Biped);
            return null;
        }
        Settle(form, AvatarBodyType.Quadruped);

        // switched off, never deleted, so a wrong guess fixed in the studio gets the builder's own IK back
        foreach (var stray in OwnParts.Components<AvatarIK>(avatarSlot))
            if (stray.Enabled.Value)
                stray.Enabled.Value = false;

        foreach (var taurIk in OwnParts.Components<TaurIK>(avatarSlot))
            if (taurIk.Enabled.Value)
                taurIk.Enabled.Value = false;

        var ik = FourLeggedOn(avatarSlot) ?? avatarSlot.AttachComponent<QuadrupedIK>();
        if (!ik.Enabled.Value)
            ik.Enabled.Value = true;
        ik.Skeleton.Target = skeleton;
        ik.Rig.Target = rig;

        rig.AlignAvatarFacing();

        bool hasView = false;
        foreach (var point in OwnParts.Components<AvatarReferencePoint>(avatarSlot))
            hasView |= point.Kind.Value == AvatarReferenceKind.View;
        if (!hasView)
            AvatarCalibration.AutoPlaceQuadReferences(avatarSlot, rig, bipedRig);

        LumoraLogger.Debug(
            $"QuadrupedIK: attached ({rig.Bones.Count} bones, {rig.TailBoneCount.Value} tail); AvatarIK suppressed on this avatar");
        return ik;
    }

    // the plain four-legged solver only, a taur's is a different body
    private static QuadrupedIK? FourLeggedOn(Slot slot)
    {
        foreach (var component in slot.GetComponents<QuadrupedIK>())
            if (component.GetType() == typeof(QuadrupedIK))
                return component;
        return null;
    }

    protected static void Settle(AvatarForm? form, AvatarBodyType type)
    {
        if (form != null && !form.IsDestroyed && form.BodyType.Value == AvatarBodyType.Unknown)
            form.BodyType.Value = type;
    }

    // a solver stood down for two legs doesn't count
    public static QuadrupedIK? ActiveOn(Slot? avatarSlot)
    {
        if (avatarSlot == null || avatarSlot.IsDestroyed)
            return null;
        foreach (var quad in OwnParts.Components<QuadrupedIK>(avatarSlot))
            if (quad.Enabled.Value && !quad.IsDestroyed)
                return quad;
        return null;
    }

    public static bool IsQuadrupedAvatar(Slot? avatarSlot)
        => avatarSlot != null
           && !avatarSlot.IsDestroyed
           && (OwnParts.Component<QuadrupedRig>(avatarSlot)) != null;

    // COLLIDERS

    // trigger never solid, a worn avatars bone capsules collide with the wearers character controller
    public virtual void GenerateBodyColliders()
    {
        var rig = Rig.Target;
        if (rig == null || rig.IsDestroyed)
            return;

        var head = rig.TryGetBone(QuadNode.Head);
        if (head != null && !head.IsDestroyed && RemoveBodyCollider(head))
        {
            float radius = 0.08f;
            var neck = rig.TryGetBone(QuadNode.Neck0) ?? rig.TryGetBone(QuadNode.Chest);
            if (neck != null && !neck.IsDestroyed)
            {
                float len = float3.Distance(head.GlobalPosition, neck.GlobalPosition);
                if (len > 1e-4f)
                    radius = System.Math.Clamp(len * 0.5f, 0.04f, 0.1f);
            }
            // local bone units, physics multiplies by the bones global scale which settles a frame after import and
            // changes again on equip
            float scale = head.GlobalScale.x;
            if (scale < 1e-4f) scale = 1f;
            var slot = head.AddSlot("BodyCollider");
            var sphere = slot.AttachComponent<SphereCollider>();
            sphere.Type.Value = Lumora.Core.Physics.ColliderType.Trigger;
            sphere.Radius.Value = radius / scale;
        }

        for (int i = 0; i < QuadLimb.Count; i++)
        {
            var id = (QuadLimbId)i;
            AddCapsule(rig.TryGetLimbBone(id, QuadLimb.SegUpper), rig.TryGetLimbBone(id, QuadLimb.SegLower), 0.14f);
            AddCapsule(rig.TryGetLimbBone(id, QuadLimb.SegLower), rig.TryGetLimbBone(id, QuadLimb.SegCannon)
                                                                  ?? rig.TryGetLimbBone(id, QuadLimb.SegPaw), 0.12f);
            var cannon = rig.TryGetLimbBone(id, QuadLimb.SegCannon);
            if (cannon != null)
                AddCapsule(cannon, rig.TryGetLimbBone(id, QuadLimb.SegPaw), 0.11f);
        }

        // body = pelvis to chest, the horizontal barrel on a quadruped
        AddCapsule(rig.TryGetBone(QuadNode.Pelvis), rig.TryGetBone(QuadNode.Chest), 0.22f);
        AddCapsule(rig.TryGetBone(QuadNode.Chest), rig.TryGetBone(QuadNode.Neck0) ?? rig.TryGetBone(QuadNode.Head), 0.18f);
    }

    protected static void AddCapsule(Slot? proximal, Slot? distal, float radiusRatio)
    {
        if (proximal == null || proximal.IsDestroyed || distal == null || distal.IsDestroyed)
            return;
        if (!RemoveBodyCollider(proximal))
            return;

        var pg = proximal.GlobalPosition;
        var cg = distal.GlobalPosition;
        var dir = cg - pg;
        float worldLen = dir.Length;
        if (worldLen < 1e-4f)
            return;

        float scale = proximal.GlobalScale.x;
        if (scale < 1e-4f) scale = 1f;

        var slot = proximal.AddSlot("BodyCollider");
        slot.GlobalPosition = (pg + cg) * 0.5f;
        slot.GlobalRotation = RotateUpTo(dir.Normalized);

        var capsule = slot.AttachComponent<CapsuleCollider>();
        capsule.Type.Value = Lumora.Core.Physics.ColliderType.Trigger;
        capsule.Radius.Value = System.Math.Clamp(worldLen * radiusRatio, 0.02f, 0.12f) / scale;
        capsule.Height.Value = worldLen / scale;
    }

    protected static bool RemoveBodyCollider(Slot bone)
    {
        System.Collections.Generic.List<Slot>? toRemove = null;
        foreach (var child in bone.Children)
        {
            if (child.SlotName.Value == "BodyCollider")
                (toRemove ??= new System.Collections.Generic.List<Slot>()).Add(child);
        }
        if (toRemove == null)
            return true;

        bool cleared = true;
        foreach (var c in toRemove)
        {
            if (MayDestroyHere(c))
                c.Destroy();
            else
                cleared = false;
        }
        return cleared;
    }

    private static bool MayDestroyHere(Slot slot)
    {
        var world = slot.World;
        return world == null || slot.HostSetsUp || slot.IsMintedHere;
    }

    private static floatQ RotateUpTo(float3 to)
    {
        float3 from = float3.Up;
        float d = float3.Dot(from, to);
        if (d >= 0.99999f) return floatQ.Identity;
        if (d <= -0.99999f) return floatQ.AxisAngle(float3.Right, MathF.PI);
        float3 axis = float3.Cross(from, to).Normalized;
        float ang = MathF.Acos(System.Math.Clamp(d, -1f, 1f));
        return floatQ.AxisAngleRad(axis, ang);
    }

    // DIAGNOSTICS

    private void LogSolveDiagnostics(in QuadrupedIKSolver.ChassisTarget chassis, in QuadrupedIKSolver.HeadTarget head)
    {
        if (!LumoraLogger.EnableDebug)
            return;
        var sig = new System.Text.StringBuilder(64);
        for (int i = 0; i < QuadLimb.Count; i++)
        {
            sig.Append(_limbTracked[i] ? 'T' : 'P');
            sig.Append(_gait.Limbs[i].Init ? 'i' : '-');
            sig.Append(_pawTargets[i].Valid ? 'v' : '-');
        }
        sig.Append(chassis.Valid ? 'C' : 'c');
        sig.Append(head.Valid ? 'H' : 'h');
        string signature = sig.ToString();

        if (signature == _lastDiagnosticSignature)
            return;
        double now = World?.Time.TotalTime ?? 0.0;
        if (now - _lastDiagnosticTime < DiagnosticMinInterval)
            return;
        _lastDiagnosticSignature = signature;
        _lastDiagnosticTime = now;

        var line = new System.Text.StringBuilder(384);
        line.Append("QuadrupedIK: solve state groundY=").Append(_lastGroundY.ToString("F3"));
        line.Append(" chassis=").Append(chassis.Valid ? "valid" : "INVALID");
        if (chassis.Valid)
        {
            line.Append(" pelvisY=").Append(chassis.PelvisPosition.y.ToString("F3"));
            line.Append(" chestY=").Append(chassis.ChestPosition.y.ToString("F3"));
        }
        line.Append(" restStand(pelvis=").Append(_solver.RestPelvisStandHeight.ToString("F3"));
        line.Append(" chest=").Append(_solver.RestChestStandHeight.ToString("F3"));
        line.Append(") soleY=").Append(_solver.RestSoleY.ToString("F3"));
        line.Append(" head=").Append(head.Valid ? "valid" : "INVALID");
        if (head.Valid)
            line.Append(" headY=").Append(head.Position.y.ToString("F3"));
        line.Append(" spine=").Append(_solver.SpineCount).Append(" neck=").Append(_solver.NeckCount);
        line.Append(" gaitPhase=").Append(_gait.Phase.ToString("F2"));
        line.Append(" reachClampBites=").Append(_gait.ReachClampBites);
        line.Append(" bodyLength=").Append(EffectiveBodyLength().ToString("F3"));

        var rigForRoll = Rig.Target;
        var pelvisBone = rigForRoll?.TryGetBone(QuadNode.Pelvis);
        if (pelvisBone != null && !pelvisBone.IsDestroyed)
        {
            var pr = pelvisBone.GlobalRotation * float3.Right;
            float pelvisRollDeg = MathF.Asin(System.Math.Clamp(pr.y, -1f, 1f)) * (180f / MathF.PI);
            line.Append(" pelvisRoll=").Append(pelvisRollDeg.ToString("F1")).Append("deg");
            line.Append(" askedRearRoll=").Append((chassis.RearRoll * 180f / MathF.PI).ToString("F1")).Append("deg");
            line.Append(" askedFrontRoll=").Append((chassis.FrontRoll * 180f / MathF.PI).ToString("F1")).Append("deg");
        }
        var thighL = rigForRoll?.TryGetLimbBone(QuadLimbId.RearLeft, QuadLimb.SegUpper);
        var thighR = rigForRoll?.TryGetLimbBone(QuadLimbId.RearRight, QuadLimb.SegUpper);
        if (thighL != null && thighR != null)
            line.Append(" rearRootY=").Append(thighL.GlobalPosition.y.ToString("F3")).Append('/').Append(thighR.GlobalPosition.y.ToString("F3"));

        var rigNow = Rig.Target;
        if (rigNow != null && !rigNow.IsDestroyed
            && rigNow.TryGetGirdle(front: true, out float3 fCentre, out float fTrack, out _, out _)
            && rigNow.TryGetGirdle(front: false, out float3 rCentre, out float rTrack, out _, out _))
        {
            float3 gap = fCentre - rCentre;
            gap.y = 0f;
            line.Append(" girdleFront=").Append(fCentre.ToString())
                .Append(" girdleRear=").Append(rCentre.ToString())
                .Append(" girdleGap=").Append(gap.Length.ToString("F3"))
                .Append(" tracks=").Append(fTrack.ToString("F3")).Append('/').Append(rTrack.ToString("F3"));
        }
        else
        {
            line.Append(" girdles=UNRESOLVED");
        }
        line.Append(" procedural=").Append(UseProceduralGait.Value);

        int stanceCaptured = 0;
        for (int i = 0; i < QuadLimb.Count; i++)
        {
            if (_hasRestStance[i])
                stanceCaptured++;
        }
        line.Append(" restStance=").Append(stanceCaptured).Append('/').Append(QuadLimb.Count)
            .Append(" stanceBodyLen=").Append(_restStanceBodyLength.ToString("F3"));

        for (int i = 0; i < QuadLimb.Count; i++)
        {
            var id = (QuadLimbId)i;
            bool restValid = _solver.TryGetLimbInfo(id, out int bones, out float length, out _);
            ref var limb = ref _gait.Limbs[i];
            line.Append(" | ").Append(QuadLimb.Name(id));
            line.Append(_limbTracked[i] ? "=tracked" : "=procedural");
            line.Append(" init=").Append(limb.Init);
            line.Append(" target=").Append(_pawTargets[i].Valid ? "valid" : "INVALID");
            line.Append(" rest=").Append(restValid).Append(" bones=").Append(bones);
            line.Append(" len=").Append(length.ToString("F3"));
            if (limb.Init)
                line.Append(" plantedY=").Append(limb.Planted.y.ToString("F3"));
        }

        LumoraLogger.Debug(line.ToString());
    }

    public void LogDiagnosticInfo()
    {
        var rig = Rig.Target;
        if (rig == null)
        {
            LumoraLogger.Log("QuadrupedIK: no rig");
            return;
        }

        LumoraLogger.Log(
            $"QuadrupedIK: init={_isInitialized} ready={_solver.IsReady} mode={GaitMode.Value} "
            + $"phase={_gait.Phase:F3} bodyLength={BodyLength.Value:F3} forward={rig.BodyForward}");

        for (int i = 0; i < QuadLimb.Count; i++)
        {
            var id = (QuadLimbId)i;
            _solver.TryGetLimbInfo(id, out int bones, out float length, out float bendDeg);
            ref var gait = ref _gait.Limbs[i];
            LumoraLogger.Log(
                $"  {QuadLimb.Name(id),-11} bones={bones} len={length:F3} maxBend={bendDeg:F0}deg "
                + $"phase={_gait.LocalPhase(id, GaitMode.Value):F2} stepping={gait.Stepping} swingT={gait.SwingT:F2} "
                + $"lift={gait.StepLift:F2} distFromHome={gait.DistFromHome:F3} stretch={gait.Stretch:F2} "
                + $"restOffset=({_restPawOffset[i].x:F3}, {_restPawOffset[i].y:F3}) pos={gait.CurrentPos}");
        }
    }
}
