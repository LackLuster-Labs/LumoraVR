// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using Lumora.Core;
using Lumora.Core.Components.Avatar.IK;
using Lumora.Core.Input;
using Lumora.Core.Math;
using Lumora.Core.Persistence;
using Lumora.Script;
using LumoraLogger = Lumora.Core.Logging.Logger;

namespace Lumora.Core.Components.Avatar;

[ComponentCategory("Users/Avatar")]
[DefaultUpdateOrder(1000)]
[SaveTypeVersion(2)]
public class AvatarIK : Component, IAvatarEquipReceiver
{
    private readonly FullBodyIKSolver _solver = new();
    private readonly Slot?[] _solverBones = new Slot?[FullBodyIKSolver.DrivenNodes.Length];
    private HumanoidRig? _solverRig;
    private int _restPoseRevision;
    private int _capturedRestPoseRevision = -1;
    private readonly ProceduralGrounding _grounding = new();
    private readonly UprightFrame _upright = new();
    private struct ReferenceOffset
    {
        public bool Valid;
        public float3 LocalPosition;
        public floatQ LocalRotation;
    }

    [Group("References")]
    public readonly SyncRef<SkeletonBuilder> Skeleton = null!;
    public readonly SyncRef<HumanoidRig> Rig = null!;
    public readonly SyncRef<ImportedBodyAnimation> BodyAnimation = new();
    public readonly SyncRef<UserRoot> UserRoot = null!;

    [Group("General")]
    public readonly Sync<float> HeightCompensation = null!;
    [Quantity(typeof(DistanceKind))]
    public readonly Sync<float> AvatarHeight = null!;
    [Quantity(typeof(DistanceKind))]
    public readonly Sync<float> UserResizeThreshold = null!;
    public readonly Sync<bool> UseProceduralFeet = null!;
    public readonly Sync<bool> IKEnabled = null!;
    [OldName("ForceTpose")]
    public readonly Sync<bool> BindInTPose = null!;
    // the avatars own pose proxies taken as goals whatever tracks that part, a posing rig moves them by hand. a proxy
    // with a Target child stands for the bone through it, as an avatar from a package keeps its proxies - xlinka
    public readonly Sync<bool> ForcePelvisProxy = null!;
    public readonly Sync<bool> ForceChestProxy = null!;
    public readonly Sync<bool> ForceElbowProxies = null!;
    public readonly Sync<bool> ForceKneeProxies = null!;
    public readonly Sync<bool> ForceFeetProxies = null!;
    // see LegMode, Auto reads the rig. digitigrade-looking legs get a "Digi Legs" switch in the avatar menu driving
    // this, changes ease over, no pop
    [Group("Legs")]
    public readonly Sync<LegMode> Legs = null!;
    // set once the switch is made, so a wearer's removal from the menu sticks
    protected readonly Sync<bool> _digiLegsSwitchMade = null!;

    // once true a missing body collider was deleted by a person and is not made again
    [HideInInspector]
    protected readonly Sync<bool> _bodyCollidersMade = null!;

    // what the wearer's Arm Reach and Hand Spacing add, sent so everyone sees the same arms. never saved into the avatar
    [NonPersistent, DontCopy, HideInInspector]
    protected readonly Sync<float> _wearerArmReach = null!;
    [NonPersistent, DontCopy, HideInInspector]
    protected readonly Sync<float> _wearerHandSpacing = null!;

    // IK tunables, tweak live in-world, no rebuild
    [Group("Solver")]
    public readonly Sync<float> SpineStiffness = null!;
    [Group("Shoulders")]
    public readonly Sync<float> ShoulderReach = null!;
    [Quantity(typeof(AngleKind), "°", Stored = "deg")]
    public readonly Sync<float> ShoulderYawForward = null!; // deg the clavicle swings forward/across toward a reach
    [Quantity(typeof(AngleKind), "°", Stored = "deg")]
    public readonly Sync<float> ShoulderYawBack = null!;    // deg it swings back
    [Quantity(typeof(AngleKind), "°", Stored = "deg")]
    public readonly Sync<float> ShoulderPitchUp = null!;    // deg it lifts up on a high reach
    [Quantity(typeof(AngleKind), "°", Stored = "deg")]
    public readonly Sync<float> ShoulderPitchDown = null!;  // deg it drops down
    [Quantity(typeof(AngleKind), "°", Stored = "deg")]
    public readonly Sync<float> ArmLift = null!;            // deg the shoulder rolls up at a fully-overhead reach
    // the avatar's own arm stretch and spacing, the wearer's settings come on top
    [Group("Arms")]
    public readonly Sync<float> ArmStretch = null!;
    // untracked arms hang this far out from the body and tracked elbows swing out half again
    [Quantity(typeof(AngleKind), "°", Stored = "deg")]
    public readonly Sync<float> HandSpacing = null!;
    public readonly Sync<float> BendGoalWeight = null!;
    public readonly Sync<float> TwistRelax = null!;
    public readonly Sync<float> ChestFollowHands = null!;   // 0..1 chest yaw toward tracked hands
    // elbow follows the body and the hands own turn via FullBodyIKSolver.ElbowVote, the offset is a per-avatar trim
    // for rigs whose elbows read too tucked or too flared
    [Group("Elbow Swivel")]
    [Quantity(typeof(AngleKind), "°", Stored = "deg")]
    public readonly Sync<float> SwivelOffset = null!;       // deg added to every computed elbow swivel, default 0
    [Group("Idle Motion")]
    public readonly Sync<float> IdleBreathing = null!;      // 0..2 chest breathing amount
    public readonly Sync<float> IdleSway = null!;           // 0..2 standing weight-shift sway amount
    public readonly Sync<float> WalkArmSwing = null!;       // 0..2 arm swing on untracked arms, 1 = natural

    // LOCOMOTION ANIMATION
    // arms swing as a pendulum the legs drive, hips rise, fall, sway and turn with the stride
    // head bone rides the body bob, the view never moves. see HandMotion and FullBodyIKSolver
    [Group("Locomotion Animation")]
    public readonly Sync<float> HandMotion = null!;         // 0..1 the whole arm simulation, 0 = off
    [Quantity(typeof(SpeedKind))]
    public readonly Sync<float> RunSpeed = null!;           // m/s the walk turns into a run, for a 0.9 m leg
    public readonly Sync<float> HeadBobAmount = null!;      // 0..2 how much of the body's bob and sway the head bone rides
    [Quantity(typeof(DistanceKind))]
    public readonly Sync<float> HeadBobVertical = null!;    // m the head bone may ride up and down off the view
    [Quantity(typeof(DistanceKind))]
    public readonly Sync<float> HeadBobHorizontal = null!;  // m it may ride side to side
    [Quantity(typeof(AngleKind), "°", Stored = "deg")]
    public readonly Sync<float> HeadBobRoll = null!;        // degrees the head leans toward the planted foot, 0 keeps it level
    [Quantity(typeof(DistanceKind))]
    public readonly Sync<float> FootAvoidance = null!;      // metres
    [Group("IK Weights")]
    public readonly Sync<float> HandIKWeight = null!;   // per-effector IK weight for both hands
    public readonly Sync<float> FootIKWeight = null!;   // per-effector IK weight for both feet
    [Group("Gait")]
    [Quantity(typeof(DistanceKind))]
    public readonly Sync<float> FootStanceWidth = null!;     // m of extra separation on top of the rig's own stance
    [Quantity(typeof(DistanceKind))]
    public readonly Sync<float> StepThreshold = null!;       // s max per swing, the walk paces it
    [Quantity(typeof(TimeKind))]
    public readonly Sync<float> StepDuration = null!;        // s a swing may take at most, the walk itself paces it
    [Quantity(typeof(DistanceKind))]
    public readonly Sync<float> StepHeight = null!;          // m of arc at lift
    [Quantity(typeof(DistanceKind))]
    public readonly Sync<float> BodyBob = null!;        // vertical hip dip while a foot is airborne
    public readonly Sync<float> CrouchBackShift = null!;// 0..1 lean the hips back as the head dips (anti knees-forward)
    [Quantity(typeof(AngleKind), "°", Stored = "deg")]
    public readonly Sync<float> StepAngleThreshold = null!; // degrees the body turns before a planted foot re-steps
    [Quantity(typeof(SpeedKind))]
    public readonly Sync<float> MaxStepVelocity = null!;    // m/s cap on the speed the gait reads off the body
    // StepLength is one step at GaitReferenceSpeed, live stride scales with sqrt(speed) from there
    // thats how a walk splits length and cadence
    [Group("Stride")]
    [Quantity(typeof(SpeedKind))]
    public readonly Sync<float> GaitReferenceSpeed = null!;  // m/s at which StepLength is taken in full
    [Quantity(typeof(DistanceKind))]
    public readonly Sync<float> StepLength = null!;          // m one step covers at that speed
    public readonly Sync<float> StrafeStepRatio = null!;     // stride scale when moving sideways
    public readonly Sync<float> BackStepRatio = null!;       // stride scale when moving backwards
    public readonly Sync<float> TurnInfluence = null!;       // 0..1 of the expected turn taken out of the step vector
    public readonly Sync<float> MinOpposingProgress = null!; // 0..1 of a running swing before the other foot lifts, a walk keeps both down between
    [Quantity(typeof(TimeKind))]
    public readonly Sync<float> SpeedRiseTime = null!;       // s the gait takes to accept a speed increase
    [Quantity(typeof(TimeKind))]
    public readonly Sync<float> SpeedFallTime = null!;       // s it takes to accept a decrease
    [Quantity(typeof(DistanceKind))]
    public readonly Sync<float> StepDownHeight = null!;      // m of arc at landing
    public readonly Sync<float> StepUpCurve = null!;         // arc sharpness at lift (low = flat topped)
    public readonly Sync<float> StepDownCurve = null!;       // arc sharpness at landing
    public readonly Sync<float> StepLiftOff = null!;         // how hard the foot peels off the ground
    public readonly Sync<float> StepLiftOffVertical = null!; // 0..1 of that peel that goes straight up
    // foot pitch through the stride, planted foot rolls heel to toe, keeps pitching after lift-off at a rate set by
    // body speed, lands heel first
    // degrees, positive = toe down
    [Quantity(typeof(AngleKind), "°", Stored = "deg")]
    public readonly Sync<float> FootGroundAngle = null!;      // deg of heel rise a planted foot reaches as it is left behind
    public readonly Sync<float> FootGroundCurve = null!;      // how late in the stance the heel starts to rise
    public readonly Sync<float> FootLiftAngularSpeed = null!; // deg/s per m/s of body speed the foot keeps pitching after lift-off
    [Quantity(typeof(AngleKind), "°", Stored = "deg")]
    public readonly Sync<float> FootStepDownAngle = null!;    // deg of heel-first pitch the foot lands with
    [Quantity(typeof(AngleKind), "°", Stored = "deg")]
    public readonly Sync<float> FootTiltMinAngle = null!;     // deg, toe-up limit of the lift pitch
    [Quantity(typeof(AngleKind), "°", Stored = "deg")]
    public readonly Sync<float> FootTiltMaxAngle = null!;     // deg, toe-down limit of the lift pitch
    // horizontal body settle, torso eases toward the planted feet centroid biased to the support foot so the hips
    // dont hover dead centre when the feet step out. horizontal counterpart to BodyBob
    [Group("Body Settle")]
    public readonly Sync<float> BodySettle = null!;         // 0..1 fraction of the foot-centroid offset the hips settle toward
    [Quantity(typeof(TimeKind))]
    public readonly Sync<float> BodySettleSmoothTime = null!; // s, SmoothDamp time so the settle never pops on a step
    public readonly Sync<float> SupportLegBias = null!;     // 0..1 how far the settle leans from the foot midpoint toward the support foot

    [Group("Proxies")]
    protected readonly SyncRef<Slot> _headProxy = null!;
    protected readonly SyncRef<Slot> _pelvisProxy = null!;
    protected readonly SyncRef<Slot> _chestProxy = null!;
    protected readonly SyncRef<Slot> _leftHandProxy = null!;
    protected readonly SyncRef<Slot> _rightHandProxy = null!;
    protected readonly SyncRef<Slot> _leftElbowProxy = null!;
    protected readonly SyncRef<Slot> _rightElbowProxy = null!;
    protected readonly SyncRef<Slot> _leftFootProxy = null!;
    protected readonly SyncRef<Slot> _rightFootProxy = null!;
    protected readonly SyncRef<Slot> _leftKneeProxy = null!;
    protected readonly SyncRef<Slot> _rightKneeProxy = null!;

    [Group("Pose Nodes")]
    protected readonly SyncRef<AvatarPoseDriver> _headNode = null!;
    protected readonly SyncRef<AvatarPoseDriver> _pelvisNode = null!;
    protected readonly SyncRef<AvatarPoseDriver> _chestNode = null!;
    protected readonly SyncRef<AvatarPoseDriver> _leftHandNode = null!;
    protected readonly SyncRef<AvatarPoseDriver> _rightHandNode = null!;
    protected readonly SyncRef<AvatarPoseDriver> _leftElbowNode = null!;
    protected readonly SyncRef<AvatarPoseDriver> _rightElbowNode = null!;
    protected readonly SyncRef<AvatarPoseDriver> _leftFootNode = null!;
    protected readonly SyncRef<AvatarPoseDriver> _rightFootNode = null!;
    protected readonly SyncRef<AvatarPoseDriver> _leftKneeNode = null!;
    protected readonly SyncRef<AvatarPoseDriver> _rightKneeNode = null!;

    // restored before capture, the solve writes bones per machine so a capture reads whatever pose got left
    // stored once from the bones before the first solve, by the first machine to wear it -xlinka
    [Group("Rest Pose")]
    protected readonly SyncArray<BodyNode> _restNodes = null!;
    protected readonly SyncArray<float3> _restPositions = null!;
    protected readonly SyncArray<floatQ> _restRotations = null!;

    private bool _isInitialized;
    private bool _suspendSolve;
    private bool _wasWorn;
    private AvatarForm? _form;
    private ReferenceOffset _viewOffset;
    private ReferenceOffset _leftHandOffset;
    private ReferenceOffset _rightHandOffset;
    private float _referenceScale;   // the avatar's world scale when the offsets above were measured

    private readonly BipedGait _gait = new();
    private bool _gaitHooked;

    // FOOTSTEPS. raised once the foot is resolved onto the ground this frame, not at gait landing
    // tracker-driven feet raise none. every machine poses every avatar, so this fires for every avatar -xlinka
    public static event Action<AvatarIK, AvatarFootstep>? Footstep;
    private bool _leftLanded;
    private bool _rightLanded;
    private float _landedSpeed;
    private float _gaitLegLength = 0.9f;
    private float _gaitHalfWidth = 0.1f;
    private float _gaitBackOffset;
    private float _gaitLeftSide = -1f;
    private float _gaitCaptureScale = 1f;
    // sole extents from the rig at capture in world units, ahead of and behind the point under the ankle
    // a pitched foot lifts so its toe or heel stays on the ground not through it
    private float _footFrontDistance = 0.24f;
    private float _footBackDistance = 0.06f;
    private const float DefaultBackOffset = 0.1f;    // feet rest this far behind the head line on a 1.62 m head height
    private const float DefaultHeadHeight = 1.62f;
    private const float ToeToTipRatio = 1.35f;       // sole front beyond the ball the toe bone marks
    private const float FrontPerClearance = 2.3f;    // sole front per ankle height, rigs without toes
    private const float BackPerClearance = 0.575f;   // sole back per ankle height
    private floatQ _leftFootRot = floatQ.Identity;   // full gait foot rotation per foot, fed to the solver
    private floatQ _rightFootRot = floatQ.Identity;
    private const float GroundProbeUp = 0.5f;      // foot ground ray starts this far above the plane
    private const float GroundProbeDown = 1.0f;    // ...and reaches this far below it
    private const float TeleportDistance = 1.5f;   // gait follows a head/hand centre of mass because playspace walking does not move the root
                                                   // exclude hips because their movement already depends on the feet - xlinka
    private const float GaitAnchorFollow = 8f;         // 1/s, smoothing of the centre-of-mass offset
    private const float GaitAnchorHeadWeight = 2f;     // head stands in for pelvis + head
    private const float GaitAnchorHandWeight = 0.2f;   // per tracked hand
    private const float GaitAnchorSlackRatio = 0.75f;  // of the step threshold, before the trailing point moves
    private float3 _gaitAnchorOffset;                  // smoothed centre-of-mass offset from the root, planar
    private float3 _gaitAnchorRope;                    // trailing point the walking velocity is read from
    private bool _gaitAnchorValid;
    private float3 _gaitAnchorRootForward;             // the root's flat facing the two above were last turned to
    // idle state, stillness weight that fades in slow and out fast, how much the gait drives the body
    private float _idleWeight;
    private float3 _bodyVelocityLocal;
    private float3 _bodyAccelLocal;
    private float3 _lastBodyPosition;
    private bool _hasLastBodyPosition;
    private float _runBlend;
    private float _airBlend;
    private bool _suppressLocomotionAnimation;
    private bool _suppressProceduralFeet;
    private float _armSwingWeight;
    // stride state for the upper body, refreshed by the gait each frame. where the legs put each arm, how far and how
    // fast it swings
    // pelvis and chest turn, pelvis list, sideways shift over the planted foot -xlinka
    private float _legDrive;
    private float _armAmplitude;
    private float _armFrequency = 2f;
    private float _pelvisYaw, _pelvisRoll, _chestYaw, _headRoll;
    private float _sway, _swayVelocity;
    private float _crouch;
    private readonly List<Slot> _footRayExclude = new(1);
    private float _leftStepLift;         // 0..1 current step arc height per foot
    private float _rightStepLift;
    private float3 _locomotionOffset;    // hips bob (Y) + horizontal settle (XZ) fed to the solver
    private float3 _bodySettleXZ;
    private float3 _bodySettleVel;
    private float _bob, _bobVelocity;
    private bool _leftIsSupport = true;  // last-elected support foot, the more-planted one, for the settle bias
    // last gait plant in world + whether procedural locomotion owns that foot
    // the foot proxy is ALSO driven by its AvatarPoseDriver so dont trust update order for shit, SolveBody re-asserts
    // the plant right before the solver reads it -xlinka
    private float3 _leftFootPlant;
    private float3 _rightFootPlant;
    private bool _hasLeftPlant;
    private bool _hasRightPlant;
    private float _proceduralGroundY;
    private bool _hasProceduralGroundY;
    private float _lastRescaleHeight = -1f;  // calibrated height the avatar was last scaled to
    private float _lastRescaleCompensation = -1f;
    private float _lastColliderScale = -1f;  // bone global scale the body colliders were last fitted to

    public bool IsEquipped => _headNode?.Target?.IsEquipped ?? false;
    public AvatarPoseDriver? HeadNode => _headNode?.Target;
    public AvatarPoseDriver? PelvisNode => _pelvisNode?.Target;
    public AvatarPoseDriver? LeftHandNode => _leftHandNode?.Target;
    public AvatarPoseDriver? RightHandNode => _rightHandNode?.Target;
    public AvatarPoseDriver? LeftFootNode => _leftFootNode?.Target;
    public AvatarPoseDriver? RightFootNode => _rightFootNode?.Target;
    public Slot? HeadProxy => _headProxy?.Target;
    public Slot? LeftHandProxy => _leftHandProxy?.Target;
    public Slot? RightHandProxy => _rightHandProxy?.Target;

    public BodyNode Node => BodyNode.Root;
    private int _equipRevision;

    public void OnPreEquip(AvatarSocket slot) { }

    public void OnEquip(AvatarSocket slot)
    {
        _lastRescaleHeight = -1f;
        _lastRescaleCompensation = -1f;
        _rescaleWait = null;
        _grounding.Reset();
        _gait.Reset();
        _gaitUserSize = 0f;
        _hasLeftPlant = _hasRightPlant = false;
        _bodySettleXZ = _bodySettleVel = _locomotionOffset = float3.Zero;
        _bob = _bobVelocity = 0f;
        // equip reparents and rescales so the captured world-space rest is stale and arms cant reach the targets
        // suspend then re-capture once the transforms settle -xlinka
        _suspendSolve = true;
        int revision = ++_equipRevision;
        Slot.RunInUpdates(1, () =>
        {
            if (IsDestroyed || revision != _equipRevision || UserRoot.Target == null) return;
            EnsureSolver(storeRest: true);
            RecomputeReferenceOffsets();
            _suspendSolve = false;
        });
        LumoraLogger.Debug($"AvatarIK: Equipped to {slot.Node.Value}");
    }

    public void OnUnequip(AvatarSocket slot)
    {
        _equipRevision++;
        _suspendSolve = true;
        if (!HasRestPose)
        {
            using (World?.DataModelPermissions?.EnterSystemBypass())
                _solver.ResetToDefaultPose();
        }
        CommitBonePose();
        if (UserRoot.Target is { IsLocalUserRoot: true, ActiveUser: { } wearer })
            _sharedFeet.Stop(wearer);
        UserRoot.Target = null!;
        // compensation only fits the view to the wearer's eyes, unworn it stands at their height
        float comp = System.Math.Clamp(HeightCompensation.Value, 0.25f, 2f);
        if (Slot is { IsDestroyed: false } && float.IsFinite(comp))
        {
            using (World?.DataModelPermissions?.EnterSystemBypass())
                Slot.LocalScale.Value = Slot.LocalScale.Value / comp;
        }
        LumoraLogger.Debug($"AvatarIK: Unequipped from {slot.Node.Value}");
    }

    public bool HasRestPose
    {
        get
        {
            int count = _restNodes.Count;
            return count > 0 && _restPositions.Count == count && _restRotations.Count == count;
        }
    }

    // the stored rest of each driven bone as slot-local values, nothing added when none is stored -xlinka
    internal void RestLocalPose(HumanoidRig rig, List<(Slot Bone, float3 Position, floatQ Rotation)> into)
    {
        if (rig == null || rig.IsDestroyed || !HasRestPose)
            return;
        int count = _restNodes.Count;
        for (int i = 0; i < count; i++)
        {
            var bone = rig.TryGetBone(_restNodes[i]);
            if (bone != null && !bone.IsDestroyed)
                into.Add((bone, _restPositions[i], _restRotations[i]));
        }
    }

    // puts the stored rest pose back on the bones, local only. false when none is stored
    public bool ApplyRestPose()
    {
        var rig = Rig.Target ?? OwnParts.Component<HumanoidRig>(Slot);
        if (rig == null || rig.IsDestroyed || !HasRestPose)
            return false;

        using var bypass = World?.DataModelPermissions?.EnterSystemBypass();
        int count = _restNodes.Count;
        for (int i = 0; i < count; i++)
        {
            var bone = rig.TryGetBone(_restNodes[i]);
            if (bone == null || bone.IsDestroyed)
                continue;
            bone.LocalPosition.SetValueSilently(_restPositions[i], change: true);
            bone.LocalRotation.SetValueSilently(_restRotations[i], change: true);
        }
        return true;
    }

    // once, from pre-solve bones, by a machine with write access
    // a refusal leaves uneven arrays, HasRestPose reads that as none stored -xlinka
    private void StoreRestPose(HumanoidRig rig)
    {
        if (_restNodes.Count > 0 || !MayWriteAvatar())
            return;

        var nodes = new List<BodyNode>();
        var positions = new List<float3>();
        var rotations = new List<floatQ>();
        foreach (var node in FullBodyIKSolver.DrivenNodes)
        {
            var bone = rig.TryGetBone(node);
            if (bone == null || bone.IsDestroyed)
                continue;
            nodes.Add(node);
            positions.Add(bone.LocalPosition.Value);
            rotations.Add(bone.LocalRotation.Value);
        }
        if (nodes.Count == 0)
            return;

        try
        {
            _restNodes.AddRange(nodes);
            _restPositions.AddRange(positions);
            _restRotations.AddRange(rotations);
        }
        catch (UnauthorizedAccessException)
        {
        }
    }

    private bool MayWriteAvatar()
    {
        var world = World;
        if (world == null || Slot == null)
            return false;
        return !UnderAnotherPerson() && (Slot.HostSetsUp || Slot.IsUnderLocalUser || Slot.IsMintedHere);
    }

    // user boundary holds for the host too, another users body gets set up on their machine and a write from here is
    // refused
    // without this the hosts startup has a go at UserRoot and AvatarHeight on every joiners avatar -xlinka
    private bool UnderAnotherPerson()
    {
        var wearer = Slot?.ActiveUserRoot?.ActiveUser;
        return wearer != null && wearer != World?.LocalUser;
    }

    // solve writes bones per machine so nothing synced holds the pose. unequip commits real writes while the wearer
    // owns it -xlinka
    private void CommitBonePose()
    {
        var rig = Rig.Target;
        if (rig == null || rig.IsDestroyed || UnderAnotherPerson())
            return;
        foreach (var node in FullBodyIKSolver.DrivenNodes)
        {
            var bone = rig.TryGetBone(node);
            if (bone == null || bone.IsDestroyed)
                continue;
            bone.LocalPosition.ForceSet(bone.LocalPosition.Value);
            bone.LocalRotation.ForceSet(bone.LocalRotation.Value);
        }
    }

    private bool IsWorn
    {
        get
        {
            if (_form == null || _form.IsDestroyed)
                _form = OwnParts.Above<AvatarForm>(Slot);
            return _form is { IsDestroyed: false } form && form.Wearer != null;
        }
    }

    private void TrackWearer()
    {
        bool worn = IsWorn;
        if (worn == _wasWorn)
            return;
        _wasWorn = worn;
        _lastRescaleHeight = -1f;
        _lastRescaleCompensation = -1f;
        _rescaleWait = null;

        if (worn)
        {
            // a machine that first saw this avatar held or mid-solve would capture that pose as rest -xlinka
            if (HasRestPose && _isInitialized)
                EnsureSolver();
            return;
        }

        // unequipped, on every machine. colliders scaled with the worn fit, no refit needed
        // with no stored rest it goes back to its capture, a held pose would be taken for rest by the next capture -xlinka
        TakeColliderScaleBaseline();
        if (!HasRestPose && _solver.IsReady)
        {
            using (World?.DataModelPermissions?.EnterSystemBypass())
                _solver.ResetToDefaultPose();
        }
    }

    private void TakeColliderScaleBaseline()
    {
        var rig = Rig.Target;
        var refBone = rig?.TryGetBone(BodyNode.Hips) ?? rig?.TryGetBone(BodyNode.Spine);
        if (refBone != null && !refBone.IsDestroyed)
            _lastColliderScale = refBone.GlobalScale.x;
    }

    // rest bones for a measurement, stored rest if any else the solvers capture. local only, the caller restores the pose -xlinka
    private bool ResetBonesForMeasure()
    {
        if (ApplyRestPose())
            return true;
        if (!_solver.IsReady)
            return false;
        using (World?.DataModelPermissions?.EnterSystemBypass())
            _solver.ResetToDefaultPose();
        return true;
    }

    private readonly UserRootRegistrationTracker _userRootReg;

    public AvatarIK()
    {
        _userRootReg = new UserRootRegistrationTracker(this);
    }

    public override void OnAwake()
    {
        base.OnAwake();
        _userRootReg.Attach();
    }

    public override void OnInit()
    {
        base.OnInit();
        HeightCompensation.Value = BodyHeight.EyeShare;
        AvatarHeight.Value = 1.7f;
        UserResizeThreshold.Value = 0.2f;
        UseProceduralFeet.Value = true;
        IKEnabled.Value = true;
        BindInTPose.Value = false;
        Legs.Value = LegMode.Auto;

        SpineStiffness.Value = 0.2f;
        ShoulderReach.Value = 1f / 3f;
        ShoulderYawForward.Value = 50f;
        ShoulderYawBack.Value = 20f;
        ShoulderPitchUp.Value = 75f;
        ShoulderPitchDown.Value = 15f;
        ArmLift.Value = 26f;
        ArmStretch.Value = DefaultArmStretch;
        HandSpacing.Value = 0f;
        // 1 = a bend goal is an elbow/knee tracker and decides the swivel
        BendGoalWeight.Value = 1f;
        TwistRelax.Value = 0.5f;
        ChestFollowHands.Value = 0.2f;
        SwivelOffset.Value = 0f;
        IdleBreathing.Value = 1f;
        // off, the standing weight shift looks like a constant bloody wiggle on a worn avatar. still here to turn up per avatar
        IdleSway.Value = 0f;
        WalkArmSwing.Value = 1f;
        HandMotion.Value = 1f;
        RunSpeed.Value = 2.2f;
        HeadBobAmount.Value = 1f;
        HeadBobVertical.Value = 0.08f;
        HeadBobHorizontal.Value = 0.03f;
        HeadBobRoll.Value = 0f;
        FootAvoidance.Value = 0.085f;
        HandIKWeight.Value = 1f;
        FootIKWeight.Value = 1f;
        FootStanceWidth.Value = 0f;
        StepThreshold.Value = 0.14f;
        StepDuration.Value = 0.75f;
        StepHeight.Value = 0.10f;
        BodyBob.Value = 0f;
        CrouchBackShift.Value = 0.35f;
        StepAngleThreshold.Value = 25f;
        MaxStepVelocity.Value = 12.0f;
        GaitReferenceSpeed.Value = 1.4f;
        StepLength.Value = 0.74f;
        StrafeStepRatio.Value = 0.5f;
        BackStepRatio.Value = 0.75f;
        TurnInfluence.Value = 0.2f;
        MinOpposingProgress.Value = 0.72f;
        SpeedRiseTime.Value = 0.22f;
        SpeedFallTime.Value = 0.35f;
        StepDownHeight.Value = 0.05f;
        StepUpCurve.Value = 0.4f;
        StepDownCurve.Value = 0.4f;
        StepLiftOff.Value = 0.25f;
        StepLiftOffVertical.Value = 0.75f;
        FootGroundAngle.Value = 25f;
        FootGroundCurve.Value = 2f;
        FootLiftAngularSpeed.Value = 475f;
        FootStepDownAngle.Value = 20f;
        FootTiltMinAngle.Value = -30f;
        FootTiltMaxAngle.Value = 160f;
        BodySettle.Value = 0f;
        BodySettleSmoothTime.Value = 0.14f;
        SupportLegBias.Value = 0.55f;
    }

    public override void OnStart()
    {
        base.OnStart();
        if (UpdateOrder == -5000)
            UpdateOrder = 1000;
        // old saved defaults move on where the avatar is set up, everyone else gets the new values through sync. a
        // host doing it on a guests loading avatar is refused in social and stomps their fields in builder -xlinka
        bool mine = MayWriteAvatar();
        // HandSpacing is younger than every default moved here. a save that has it already got the new ones, so an old
        // number in it was typed by a person
        if (mine && !HandSpacing.ValueCameFromData)
            MoveOldDefaults();

        if (Skeleton.Target == null && mine)
            Skeleton.Target = OwnParts.Component<SkeletonBuilder>(Slot);

        if (Rig.Target == null && mine)
            Rig.Target = OwnParts.Component<HumanoidRig>(Slot);

        if (UserRoot.Target == null && mine)
        {
            var userRoot = Slot.GetComponent<UserRoot>();
            if (userRoot == null && Slot.Parent != null)
                userRoot = Slot.Parent.GetComponent<UserRoot>();
            if (userRoot != null)
                UserRoot.Target = userRoot;
        }

        _isInitialized = Skeleton.Target != null && Skeleton.Target.IsBuilt.Value;
        RecomputeReferenceOffsets();

        if (_isInitialized)
            LumoraLogger.Debug($"AvatarIK: Started on '{Slot.SlotName.Value}' with skeleton");
        else
            LumoraLogger.Debug($"AvatarIK: No valid skeleton found on '{Slot.SlotName.Value}'");
    }

    private void MoveOldDefaults()
    {
        if (MathF.Abs(BodyBob.Value - 0.035f) < 1e-6f)
            BodyBob.Value = 0f;
        if (MathF.Abs(BodySettle.Value - 0.45f) < 1e-6f)
            BodySettle.Value = 0f;
        // saves from the threshold-and-cooldown stepper hold tunings that mean something different so old defaults
        // move to new ones -xlinka
        if (MathF.Abs(StepDuration.Value - 0.28f) < 1e-6f)
            StepDuration.Value = 0.75f;
        if (MathF.Abs(StepThreshold.Value - 0.16f) < 1e-6f)
            StepThreshold.Value = 0.14f;
        if (MathF.Abs(StepAngleThreshold.Value - 35f) < 1e-6f)
            StepAngleThreshold.Value = 25f;
        // desktop sprint is 8.5 m/s, a gait capped at 6 leaves the feet dragging behind -xlinka
        if (MathF.Abs(MaxStepVelocity.Value - 2f) < 1e-6f || MathF.Abs(MaxStepVelocity.Value - 6f) < 1e-6f)
            MaxStepVelocity.Value = 12f;
        if (MathF.Abs(FootStanceWidth.Value - 0.10f) < 1e-6f)
            FootStanceWidth.Value = 0f;
        // same for the locomotion animation, run starts where a body breaks into one, real walking step length
        // heel rises off the back of the stance, full arm swing, head keeps level and rides the body bob with no roll
        // of its own -xlinka
        if (MathF.Abs(RunSpeed.Value - 3.2f) < 1e-6f)
            RunSpeed.Value = 2.2f;
        if (MathF.Abs(StepLength.Value - 0.62f) < 1e-6f)
            StepLength.Value = 0.74f;
        if (MathF.Abs(FootGroundAngle.Value - 10f) < 1e-6f)
            FootGroundAngle.Value = 25f;
        if (MathF.Abs(FootGroundCurve.Value - 1.2f) < 1e-6f)
            FootGroundCurve.Value = 2f;
        if (MathF.Abs(WalkArmSwing.Value - 0.7f) < 1e-6f)
            WalkArmSwing.Value = 1f;
        if (MathF.Abs(HeadBobVertical.Value - 0.022f) < 1e-6f)
            HeadBobVertical.Value = 0.08f;
        if (MathF.Abs(HeadBobHorizontal.Value - 0.012f) < 1e-6f)
            HeadBobHorizontal.Value = 0.03f;
        if (MathF.Abs(HeadBobRoll.Value - 1.6f) < 1e-6f)
            HeadBobRoll.Value = 0f;
        // defaults saved for a clavicle that clamped its line to the hand read 35% stronger under the aim it takes
        // now, so exact old defaults move to the new ones -xlinka
        if (MathF.Abs(ShoulderReach.Value - 0.45f) < 1e-6f)
            ShoulderReach.Value = 1f / 3f;
        if (MathF.Abs(ShoulderYawForward.Value - 40f) < 1e-6f)
            ShoulderYawForward.Value = 50f;
        if (MathF.Abs(ShoulderYawBack.Value - 17f) < 1e-6f)
            ShoulderYawBack.Value = 20f;
        if (MathF.Abs(ShoulderPitchUp.Value - 46f) < 1e-6f)
            ShoulderPitchUp.Value = 75f;
        if (MathF.Abs(ShoulderPitchDown.Value - 14f) < 1e-6f)
            ShoulderPitchDown.Value = 15f;
    }

    public override void OnDestroy()
    {
        if (_gaitHooked)
        {
            _gaitHooked = false;
            _gait.Landed -= OnGaitLanded;
        }
        _userRootReg.Detach();
        _batch?.Leave(this);
        _batch = null;

        _isInitialized = false;
        base.OnDestroy();
    }

    public override void OnUpdate(float delta)
    {
        base.OnUpdate(delta);
        // the first to update this frame poses every avatar of the world in order and solves them on the pool, the
        // rest are already done
        // one that never updated on its own yet poses itself and joins from the next frame
        if (_batch == null)
        {
            _batch = AvatarPoseBatch.For(World);
            _batch?.Join(this);
        }
        else if (_batch.Took(this))
        {
            return;
        }
        Pose(apart: false);
    }

    private AvatarPoseBatch? _batch;
    private FullBodyIKSolver.Target _heldHead, _heldLeftHand, _heldRightHand, _heldLeftFoot, _heldRightFoot;

    internal UserRoot? PoseUserRoot => UserRoot.Target;

    // the update up to the solve. with apart a solve that can run on plain numbers is left for SolveApart and FinishPose
    // and this returns true
    internal bool Pose(bool apart)
    {
        if (!_isInitialized && Skeleton.Target != null && Skeleton.Target.IsBuilt.Value)
        {
            _isInitialized = true;
            EnsureSolver();
            RecomputeReferenceOffsets();
            LumoraLogger.Debug("AvatarIK: Late-start with skeleton");
        }

        // a replicated rig can be usable before all its limbs and rest-pose records arrive
        // IsReady only means a spine was captured, it must not freeze an incomplete bone binding
        if (_isInitialized && SolverBindingsChanged())
        {
            EnsureSolver();
            RecomputeReferenceOffsets();
        }

        TrackWearer();
        MaybeAddDigiLegsSwitch();

        if (_isInitialized)
        {
            MaybeRescaleAvatar();
            MaybeRefitColliders();
            FollowReferenceScale();
            FollowViewReference();
        }

        float frameDelta = MathF.Max(World?.Time.Delta ?? 0f, 0f);
        if (!CanRun() || _suspendSolve || SolveWaits())
        {
            _heldDelta += frameDelta;
            return false;
        }
        // solve after skipped frames steps by all the skipped time or the walk slows down
        // a gap longer than any pose interval is a pause, restart from one frames time
        ulong solveFrame = World?.Time.UpdateIndex ?? 0;
        _solveDelta = solveFrame - _lastSolveFrame <= 16 ? _heldDelta + frameDelta : frameDelta;
        _heldDelta = 0f;
        _lastSolveFrame = solveFrame;

        if (!_gaitHooked)
        {
            _gaitHooked = true;
            _gait.Landed += OnGaitLanded;
        }

        _suppressLocomotionAnimation = WalkAnimationHold.IsSuppressed(Slot, out bool suppressFeet);
        _suppressProceduralFeet = suppressFeet || BodyAnimation.Target?.ReplacesFeet == true;

        using var bypass = World?.DataModelPermissions?.EnterSystemBypass();
        _upright.Enter(UserRoot.Target?.Slot);
        try
        {
            RefreshBodyDrivers();
            RunGait();
            // a root the upright frame carried somewhere stays there only for the length of one solve on the slots
            return SolveBody(apart && !_upright.Inside);
        }
        finally
        {
            _upright.Leave();
        }
    }

    // any thread
    internal void SolveApart() => _solver.SolveApart();

    // world thread, after SolveApart. writes bones and followers exactly as the solve on the slots would leave them
    internal Exception? FinishPose()
    {
        using var bypass = World?.DataModelPermissions?.EnterSystemBypass();
        var failure = _solver.FinishApart();
        if (failure != null)
            return failure;
        LogPoseDiagnostics(_heldHead, _heldLeftHand, _heldRightHand, _heldLeftFoot, _heldRightFoot);
        return null;
    }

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

    // BODY PARTS SOMETHING ELSE PUTS SOMEWHERE. -xlinka
    private const float BodyDriverEaseRate = 1.6f;  // per second
    private const float KneeGoalRise = 0.5f;        // m above a provided foot, at user scale
    private const float KneeGoalAhead = 0.5f;       // m ahead of it
    private float _pelvisDriveWeight;
    private float _feetDriveWeight;
    private float _chestForceWeight;
    private float _chestDriveWeight;
    private bool _chestCached;
    private float3 _chestCachePos;
    private floatQ _chestCacheRot = floatQ.Identity;
    private bool _pelvisForced;
    private bool _feetForced;
    private bool _pelvisDriven;
    private bool _pelvisProvided;
    private bool _ownSit;
    private bool _feetDriven;
    private bool _bodyProvided;
    private bool _pelvisCached;
    private float3 _pelvisCachePos;
    private floatQ _pelvisCacheRot = floatQ.Identity;
    private bool _pelvisCacheBodyFrame;
    private bool _feetCached;
    private float3 _leftFootCachePos, _rightFootCachePos;
    private floatQ _leftFootCacheRot = floatQ.Identity, _rightFootCacheRot = floatQ.Identity;
    private bool _leftFootCacheProvided, _rightFootCacheProvided;

    private void RefreshBodyDrivers()
    {
        float step = BodyDriverEaseRate * MathF.Max(_solveDelta, 0f);

        // an avatars own sitting layer poses it in a seat, what the seat lays on hips and feet stands down and the
        // seat still holds where the user is. real trackers stay -xlinka
        _ownSit = BodyAnimation.Target is { IsAvailable: true, SitPosed: true };
        bool pelvisTracked = IsBodyNodeDriven(_pelvisNode.Target);
        _pelvisForced = !pelvisTracked && ForcePelvisProxy.Value && ForcedPoint(_pelvisProxy) != null;
        _pelvisDriven = (pelvisTracked || _pelvisForced) && !(_ownSit && IsProvided(_pelvisNode.Target));
        _pelvisProvided = _pelvisDriven && !_pelvisForced && IsProvided(_pelvisNode.Target);
        bool feetTracked = IsBodyNodeDriven(_leftFootNode.Target) && IsBodyNodeDriven(_rightFootNode.Target);
        _feetForced = !feetTracked && ForceFeetProxies.Value && ForcedPoint(_leftFootProxy) != null && ForcedPoint(_rightFootProxy) != null;
        _feetDriven = (feetTracked || _feetForced)
            && !(_ownSit && (IsProvided(_leftFootNode.Target) || IsProvided(_rightFootNode.Target)));
        bool leftProvided = _feetDriven && !_feetForced && IsProvided(_leftFootNode.Target);
        bool rightProvided = _feetDriven && !_feetForced && IsProvided(_rightFootNode.Target);
        // a chest tracker beats a forced chest the way a hips tracker beats a forced pelvis
        bool chestDriven = IsBodyNodeDriven(_chestNode.Target) && !(_ownSit && IsProvided(_chestNode.Target));
        _chestForceWeight = Ease(_chestForceWeight, !chestDriven && ForceChestProxy.Value && ForcedPoint(_chestProxy) != null, step, step);
        _chestDriveWeight = Ease(_chestDriveWeight, chestDriven, step, step);
        _bodyProvided = _pelvisProvided || (leftProvided && rightProvided);

        _pelvisDriveWeight = Ease(_pelvisDriveWeight, _pelvisDriven, step, step);
        _feetDriveWeight = Ease(_feetDriveWeight, _feetDriven, step, step * 2f);

        var userSlot = UserRoot.Target?.Slot;
        if (userSlot == null || userSlot.IsDestroyed)
            return;

        if (_pelvisDriven && (_pelvisForced ? ForcedPoint(_pelvisProxy) : _pelvisProxy.Target) is { IsDestroyed: false } pelvisProxy)
        {
            _pelvisCachePos = userSlot.GlobalPointToLocal(pelvisProxy.GlobalPosition);
            _pelvisCacheRot = userSlot.GlobalRotationToLocal(AvatarPoseDriver.RotationInOwnFrame(pelvisProxy));
            _pelvisCacheBodyFrame = _pelvisProvided;
            _pelvisCached = true;
        }

        if (chestDriven && _chestProxy.Target is { IsDestroyed: false } chestProxy)
        {
            _chestCachePos = userSlot.GlobalPointToLocal(chestProxy.GlobalPosition);
            _chestCacheRot = userSlot.GlobalRotationToLocal(AvatarPoseDriver.RotationInOwnFrame(chestProxy));
            _chestCached = true;
        }

        if (_feetDriven && _solver.IsReady
            && (_feetForced
                ? CacheForcedFoot(userSlot, true, ref _leftFootCachePos, ref _leftFootCacheRot)
                    && CacheForcedFoot(userSlot, false, ref _rightFootCachePos, ref _rightFootCacheRot)
                : CacheDrivenFoot(userSlot, true, _leftFootProxy.Target, leftProvided, ref _leftFootCachePos, ref _leftFootCacheRot)
                    && CacheDrivenFoot(userSlot, false, _rightFootProxy.Target, rightProvided, ref _rightFootCachePos, ref _rightFootCacheRot)))
        {
            _leftFootCacheProvided = leftProvided;
            _rightFootCacheProvided = rightProvided;
            _feetCached = true;
        }
    }

    // a tracked foot proxy already carries the foot BONE's pose since calibration puts the tracker on the bone pivot
    // with its rotation
    // so no reference offset on top, its rotation becomes the foot-frame rotation for that bone. a provided one is a body frame
    private bool CacheDrivenFoot(Slot userSlot, bool left, Slot? proxy, bool provided,
        ref float3 position, ref floatQ frame)
    {
        if (proxy == null || proxy.IsDestroyed)
            return false;
        float3 worldPosition = proxy.GlobalPosition;
        floatQ tracked = AvatarPoseDriver.RotationInOwnFrame(proxy);
        floatQ worldFrame = provided ? tracked : _solver.FootFrameFromBone(left, tracked);
        position = userSlot.GlobalPointToLocal(worldPosition);
        frame = userSlot.GlobalRotationToLocal(worldFrame);
        return true;
    }

    // the point a forced proxy stands for, its Target child where it has one, else the proxy itself
    private static Slot? ForcedPoint(SyncRef<Slot> proxy)
    {
        var slot = proxy.Target;
        if (slot == null || slot.IsDestroyed)
            return null;
        return slot.FindChild("Target", recursive: false) is { IsDestroyed: false } target ? target : slot;
    }

    // a forced foot proxy stands for the toes where the rig has them, the way the stored stance keyed it, so the foot
    // bone goal comes back off the toes through the bones as they stand now - xlinka
    private bool CacheForcedFoot(Slot userSlot, bool left, ref float3 position, ref floatQ frame)
    {
        var point = ForcedPoint(left ? _leftFootProxy : _rightFootProxy);
        var rig = Rig.Target;
        if (point == null || rig == null)
            return false;
        float3 worldPosition = point.GlobalPosition;
        floatQ worldRotation = point.GlobalRotation;
        var foot = rig.TryGetBone(left ? Lumora.Core.Input.BodyNode.LeftFoot : Lumora.Core.Input.BodyNode.RightFoot);
        var toes = rig.TryGetBone(left ? Lumora.Core.Input.BodyNode.LeftToes : Lumora.Core.Input.BodyNode.RightToes);
        if (foot != null && toes != null && !foot.IsDestroyed && !toes.IsDestroyed && toes.IsDescendantOf(foot))
        {
            floatQ footRotation = foot.GlobalRotation;
            floatQ toesInFoot = footRotation.Inverse * toes.GlobalRotation;
            float3 toesOffset = footRotation.Inverse * (toes.GlobalPosition - foot.GlobalPosition);
            worldRotation = (worldRotation * toesInFoot.Inverse).Normalized;
            worldPosition -= worldRotation * toesOffset;
        }
        position = userSlot.GlobalPointToLocal(worldPosition);
        frame = userSlot.GlobalRotationToLocal(_solver.FootFrameFromBone(left, worldRotation));
        return true;
    }

    private static float Ease(float weight, bool on, float riseStep, float fallStep)
        => on ? MathF.Min(1f, weight + riseStep) : MathF.Max(0f, weight - fallStep);

    // tracking from filters, not the socket's own source
    private static bool IsProvided(AvatarPoseDriver? driver)
        => driver != null && driver.IsEquipped && driver.IsTracking.Value && !driver.SourceIsTracking.Value;

    // where the seat sits the user while the avatars own sitting layer poses it, the hips the seat lays else the
    // point it puts the user on -xlinka
    private float3? SitAnchor(Slot? userSlot)
    {
        if (!_ownSit || userSlot == null || userSlot.IsDestroyed)
            return null;
        if (IsProvided(_pelvisNode.Target) && _pelvisProxy.Target is { IsDestroyed: false } pelvis)
            return pelvis.GlobalPosition;
        return userSlot.GlobalPosition;
    }

    private FullBodyIKSolver.Target PelvisTarget(Slot? userSlot)
    {
        if (_pelvisDriveWeight <= 1e-4f || !_pelvisCached || userSlot == null || userSlot.IsDestroyed)
            return default;
        return new FullBodyIKSolver.Target
        {
            Valid = true,
            Position = userSlot.LocalPointToGlobal(_pelvisCachePos),
            Rotation = userSlot.LocalRotationToGlobal(_pelvisCacheRot),
            PositionWeight = _pelvisDriveWeight,
            RotationWeight = _pelvisDriveWeight,
            BodyFrameRotation = _pelvisCacheBodyFrame,
        };
    }

    // eased in and out like the hips, a chest tracker dropping out lets the solver take the chest back over half a
    // second
    private FullBodyIKSolver.Target ChestTarget(Slot? userSlot)
    {
        if (_chestDriveWeight <= 1e-4f || !_chestCached || userSlot == null || userSlot.IsDestroyed)
            return default;
        return new FullBodyIKSolver.Target
        {
            Valid = true,
            Position = userSlot.LocalPointToGlobal(_chestCachePos),
            Rotation = userSlot.LocalRotationToGlobal(_chestCacheRot),
            PositionWeight = _chestDriveWeight,
            RotationWeight = _chestDriveWeight,
        };
    }

    // gait foot, or the rest leg at weight 0 when the gait isnt walking it. the plant with the gait foot rotation as
    // a foot-frame rotation and the step lift for the toe curl, else facing the body-forward reference
    private FullBodyIKSolver.Target BaseFootTarget(Slot? proxy, bool hasPlant, float3 plant, floatQ plantRotation,
        float stepLift, float3 bodyForward, float footWeight)
    {
        var target = ProxyTarget(proxy, default);
        bool walked = _gaitRunning && hasPlant;
        if (walked)
            target.Position = plant;
        target.FootFrameRotation = true;
        target.Rotation = walked ? plantRotation : BuildFootRotation(bodyForward);
        target.StepLift = walked ? stepLift : 0f;
        target.PositionWeight = target.RotationWeight = walked ? footWeight : 0f;
        return target;
    }

    // driven foot blended over the base by the eased weight. a provided foot has no knee to follow
    // so without a knee tracker the knee bends toward a point ahead of and above the foot
    private void BlendDrivenFoot(ref FullBodyIKSolver.Target target, Slot userSlot, float3 localPosition, floatQ localFrame,
        bool provided, float footWeight, float scale)
    {
        float w = _feetDriveWeight;
        float3 position = userSlot.LocalPointToGlobal(localPosition);
        floatQ frame = userSlot.LocalRotationToGlobal(localFrame);
        if (!target.Valid || target.PositionWeight <= 1e-4f)
        {
            target.Valid = true;
            target.Position = position;
            target.Rotation = frame;
            target.PositionWeight = target.RotationWeight = footWeight * w;
        }
        else
        {
            target.Position = float3.Lerp(target.Position, position, w);
            target.Rotation = floatQ.Slerp(target.Rotation, frame, w).Normalized;
        }
        target.FootFrameRotation = true;
        target.StepLift *= 1f - w;
        if (provided && !target.HasBendGoal)
        {
            target.HasBendGoal = true;
            target.BendGoal = position + frame * (new float3(0f, KneeGoalRise, -KneeGoalAhead) * scale);
        }
    }

    private bool _gaitRunning;
    private bool _gaitStopped;

    // where the walk last stood a foot, null while something else holds the legs
    internal float3? WalkedFoot(bool left)
        => _gaitRunning && (left ? _hasLeftPlant : _hasRightPlant) ? (left ? _leftFootPlant : _rightFootPlant) : null;

    // avatar fitting rebases the stance while user scale changes still count as growth - xlinka
    private float _gaitFit;

    private void FollowFit()
    {
        float fit = MathF.Max(MathF.Abs(Slot.GlobalScale.x), 1e-5f) / PersonScale();
        if (_gaitFit <= 0f || !float.IsFinite(fit) || MathF.Abs(fit - _gaitFit) <= _gaitFit * 1e-4f)
            return;
        float ratio = fit / _gaitFit;
        _gaitFit = fit;
        _gaitCaptureScale *= ratio;
        _gaitHalfWidth *= ratio;
        _gaitLegLength *= ratio;
        _gaitBackOffset *= ratio;
        _footFrontDistance *= ratio;
        _footBackDistance *= ratio;
        _sideCrouchBack *= ratio;
    }

    private float PersonScale()
    {
        var person = UserRoot.Target;
        float scale = person != null && !person.IsDestroyed ? MathF.Abs(person.GlobalScale) : 1f;
        return scale > 1e-5f && float.IsFinite(scale) ? scale : 1f;
    }

    private void RunGait()
    {
        FollowFit();
        _gaitRunning = UseProceduralFeet.Value && !_suppressProceduralFeet && !_bodyProvided;
        if (_gaitRunning)
        {
            if (_gaitStopped)
            {
                _gaitStopped = false;
                _gait.Reset();
                _grounding.Reset();
                _gaitAnchorValid = false;
                _hasLastBodyPosition = false;
                _gaitUserSize = 0f;
            }
            UpdateProceduralFeet();
            SendFeet();
            return;
        }
        _gaitStopped = true;
        // imported legs stop the gait but still need live grounded/airborne state
        _grounding.Update(UserRoot.Target, MathF.Max(_solveDelta, 1e-4f), _upright);
        _hasLeftPlant = _hasRightPlant = false;
        _hasProceduralGroundY = false;
        _leftStepLift = _rightStepLift = 0f;
        _armSwingWeight = 0f;
        _legDrive = _pelvisYaw = _pelvisRoll = _chestYaw = _headRoll = 0f;
        _sway = _swayVelocity = _runDip = _runDipVelocity = 0f;
        _bodyAccelLocal = float3.Zero;
        _locomotionOffset = _bodySettleXZ = _bodySettleVel = float3.Zero;
        _bob = _bobVelocity = 0f;
        SendFeet();
    }

    // use the wearers planted foot positions because independent gait clocks and random offsets diverge - xlinka
    private readonly SharedFeet _sharedFeet = new();
    private bool _sharedLeftUp, _sharedRightUp;

    private void SendFeet()
    {
        if (UserRoot.Target is not { IsLocalUserRoot: true, ActiveUser: { } user, Slot: { IsDestroyed: false } root })
            return;
        _sharedFeet.Send(user, root, _gaitRunning && _hasLeftPlant && _hasRightPlant, _leftFootPlant, _leftFootRot,
            _leftStepLift, _rightFootPlant, _rightFootRot, _rightStepLift);
    }

    // on the others right after their own gait put its feet down, so the stride the upper body swings to and the
    // footsteps are the wearers too
    private bool TakeSharedFeet(bool planted, out float leftLift, out float rightLift)
    {
        leftLift = rightLift = 0f;
        if (!planted || UserRoot.Target is not { IsLocalUserRoot: false, ActiveUser: { } user, Slot: { IsDestroyed: false } root }
            || !_sharedFeet.TryRead(user, root, out var left, out var leftTurn, out leftLift, out var right, out var rightTurn,
                out rightLift))
        {
            _sharedLeftUp = _sharedRightUp = false;
            return false;
        }
        _leftFootPlant = left;
        _leftFootRot = leftTurn;
        _rightFootPlant = right;
        _rightFootRot = rightTurn;
        return true;
    }

    // refit body colliders on a real bone scale change. FBX armature scale lands a frame after import, cheers FBX,
    // and again on equip rescale
    // colliders are bone children, a stale fit balloons or shrinks the grab/point hitboxes -xlinka
    private void MaybeRefitColliders()
    {
        var rig = Rig.Target;
        if (rig == null)
            return;

        // refit only the unworn avatar, grabbed or equipped its host-owned and touching collider slots throws every
        // fucking frame
        // equip sizes worn colliders. ActiveUserRoot can be null right after equip so also bail on equipped pose nodes -xlinka
        if (Slot == null || Slot.IsDestroyed || Slot.ActiveUserRoot != null || IsEquipped)
            return;
        // only where the avatar is set up, a refit destroys and re-adds collider slots on an avatar most peers dont own
        // and a guests loading avatar is theirs not the hosts -xlinka
        if (!MayWriteAvatar())
            return;
        var refBone = rig.TryGetBone(BodyNode.Hips) ?? rig.TryGetBone(BodyNode.Spine);
        if (refBone == null || refBone.IsDestroyed)
            return;
        float scale = refBone.GlobalScale.x;
        if (scale < 1e-4f)
            return;
        if (_lastColliderScale < 0f ||
            System.Math.Abs(scale - _lastColliderScale) / System.Math.Max(scale, 1e-4f) > 0.02f)
        {
            FitBodyColliders(makeMissing: !_bodyCollidersMade.Value);
            _lastColliderScale = scale;
        }
    }

    private void MaybeRescaleAvatar()
    {
        if (!IsUnderLocalUser || !IsWorn)
            return;

        // the meshes landed after the bind, the floor under the feet is known now so the eyes are measured again - xlinka
        if (!_heightOnSole && !_suspendSolve && _solver.IsReady && _solver.SolesMeasured && Rig.Target != null)
        {
            RecomputeReferenceOffsets();
            if (!_heightOnSole)
                _heightOnSole = true;
        }

        var input = Engine.Current?.InputInterface;
        if (input == null)
            return;

        // an equip can come before the first valid tracking frame, stay pending and retry next update
        // floor height is NOT a scale input, seated or eye-relative tracking can start at zero -xlinka
        var head = input.HeadDevice;
        if (input.IsVRActive && (head == null || !head.IsTracked
            || !float.IsFinite(head.Position.X) || !float.IsFinite(head.Position.Y) || !float.IsFinite(head.Position.Z)))
        {
            WaitForRescale("tracking", input.UserHeight);
            return;
        }

        float userHeight = input.UserHeight;
        if (!float.IsFinite(userHeight) || userHeight < 0.5f || userHeight > 2.5f
            || !float.IsFinite(HeightCompensation.Value))
        {
            WaitForRescale("calibration", userHeight);
            return;
        }

        float comp = System.Math.Clamp(HeightCompensation.Value, 0.25f, 2f);
        float avatarHeight = AvatarHeight.Value;
        if (!float.IsFinite(avatarHeight) || avatarHeight <= 0.01f)
            return;

        var userSpace = UserRoot.Target?.Slot ?? Slot.ActiveUserRoot?.Slot;
        float currentHeight = userSpace != null && !userSpace.IsDestroyed
            ? Slot.LocalScaleToSpace(avatarHeight, userSpace)
            : Slot.LocalScaleToGlobal(avatarHeight);
        // a tiny saved equip scale is exactly what this fit repairs. reject invalid measurements, not a positive
        // height under a centimetre -xlinka
        if (!float.IsFinite(currentHeight) || currentHeight <= 0f)
            return;

        if (_lastRescaleHeight > 0f
            && System.Math.Abs(userHeight - _lastRescaleHeight) < 0.01f
            && System.Math.Abs(comp - _lastRescaleCompensation) < 0.001f)
            return;

        double scaleFactor = (double)userHeight / currentHeight * comp;
        var before = Slot.LocalScale.Value;
        var s = new float3((float)(before.x * scaleFactor), (float)(before.y * scaleFactor), (float)(before.z * scaleFactor));
        if (!float.IsFinite(s.x) || !float.IsFinite(s.y) || !float.IsFinite(s.z) || s.x <= 0f || s.y <= 0f || s.z <= 0f)
            return;
        _lastRescaleHeight = userHeight;
        _lastRescaleCompensation = comp;
        _rescaleWait = null;

        var root = Slot.GetComponent<AvatarForm>();
        if (root != null)
            root.SetEquipScale(s);         // canonical scale, re-applied on (re)equip
        Slot.LocalScale.Value = s;
        if (_wornByHandHeight > 0f && UserRoot.Target is { } wearer)
        {
            float worn = wearer.GlobalScale * userHeight;
            if (MathF.Abs(worn - _wornByHandHeight) >= UserResizeThreshold.Value && worn > 1e-4f)
                wearer.ScaleTo(wearer.GlobalScale * _wornByHandHeight / worn, 0f);
            _wornByHandHeight = 0f;
        }
        LumoraLogger.Debug($"AvatarIK[scale] applied '{Slot.SlotName.Value}' tracked={head?.IsTracked} headY={head?.Position.Y:F3} seated={EngineSettings.SeatedMode} calibrated={userHeight:F3} avatar={avatarHeight:F4} current={currentHeight:G5} target={userHeight * comp:F3} factor={scaleFactor:G5} scale={s}");

        // bone lengths come fresh from the default local pose every solve, no re-capture on scale change
        // re-capturing here is unsafe as fuck, this callback can run after a solved frame
        // only reference offsets recompute, height reads setup references not the solved pose -xlinka
        _suspendSolve = true;
        int revision = _equipRevision;
        Slot.RunInUpdates(1, () =>
        {
            if (IsDestroyed || revision != _equipRevision || UserRoot.Target == null) return;
            if (!_solver.IsReady)
                EnsureSolver();
            RecomputeReferenceOffsets();
            _suspendSolve = false;
        });
    }

    private string? _rescaleWait;
    private float _wornByHandHeight;

    // worn by hand, an avatar scaled in the world keeps that size and the wearer takes it
    public void NoteWornByHand() => _wornByHandHeight = Slot.LocalScaleToGlobal(AvatarHeight.Value);

    private void WaitForRescale(string reason, float height)
    {
        if (_rescaleWait == reason) return;
        _rescaleWait = reason;
        LumoraLogger.Debug($"AvatarIK[scale] waiting '{Slot.SlotName.Value}' reason={reason} calibrated={height:G5}");
    }

    private bool CanRun()
        => IKEnabled.Value && Enabled.Value && _isInitialized && !IsDestroyed
           && Slot.IsActive && World.IsFocused && UserRoot.Target != null
           && Slot.ActiveUserRoot == UserRoot.Target && IsEquipped;

    private void EnsureSolver(bool storeRest = false)
    {
        _upright.Enter(UserRoot.Target?.Slot);
        try
        {
            CaptureSolver(storeRest);
        }
        finally
        {
            _upright.Leave();
        }
    }

    private void CaptureSolver(bool storeRest)
    {
        var rig = Rig.Target;
        if (rig == null || rig.IsDestroyed)
            return;

        // capture reads the bones so the stored rest goes in first. an unworn avatar holding a pose gets it back
        // after, the capture cant take it and nothing will solve over it -xlinka
        var held = HasRestPose && !IsWorn && !BindInTPose.Value ? CaptureBoneLocalState(rig) : null;
        if (!ApplyRestPose() && storeRest)
            StoreRestPose(rig);
        MendForwardAxis(rig);

        // BindInTPose is an opt-in rig setup fallback, the solver picks the untracked arm pose regardless of a saved A/T pose
        if (BindInTPose.Value)
            rig.MakeTPose();
        _solver.Initialize(rig);
        CaptureGaitStance(rig);

        _solverRig = rig;
        _capturedRestPoseRevision = _restPoseRevision;
        for (int i = 0; i < _solverBones.Length; i++)
            _solverBones[i] = rig.TryGetBone(FullBodyIKSolver.DrivenNodes[i]);

        if (held != null)
        {
            using (World?.DataModelPermissions?.EnterSystemBypass())
                RestoreBoneLocalState(held);
        }
    }

    // an avatar saved before the import measured its own front keeps the package's, a spine-local hint that lands
    // anywhere up to straight behind the body. a stored front more than a right angle off what the bones say is
    // measured again where the avatar is set up, the T-pose and the pelvis markers read it -xlinka
    private void MendForwardAxis(HumanoidRig rig)
    {
        if (!MayWriteAvatar() || rig.WorldForwardAxis is not { } stored || rig.GuessForwardAxis() is not { } measured)
            return;
        stored.y = 0f;
        if (stored.LengthSquared < 1e-8f || float3.Dot(stored.Normalized, measured) >= 0f)
            return;
        LumoraLogger.Log($"AvatarIK: '{Slot.SlotName.Value}' stored front {float3.Angle(stored, measured) * 180f / MathF.PI:F0} deg off its body, measured again");
        rig.StoreForwardAxis(measured);
    }

    protected override void SyncMemberChanged(IChangeable member)
    {
        base.SyncMemberChanged(member);
        if (member == _restNodes || member == _restPositions || member == _restRotations)
            _restPoseRevision++;
    }

    private bool SolverBindingsChanged()
    {
        var rig = Rig.Target;
        if (rig == null || rig.IsDestroyed)
            return false;
        if (!ReferenceEquals(rig, _solverRig) || _capturedRestPoseRevision != _restPoseRevision)
            return true;
        for (int i = 0; i < _solverBones.Length; i++)
        {
            var bone = rig.TryGetBone(FullBodyIKSolver.DrivenNodes[i]);
            if (!ReferenceEquals(bone, _solverBones[i]))
                return true;
        }
        return false;
    }

    // skinned legs beside mapped ones can be shorter, a stride off the mapped legs holds the skinned ones at full
    // reach
    // measured live at the current scale, hence the divide -xlinka
    private float GaitLegLength(float scale)
    {
        float seen = MathF.Max(MathF.Max(SideLength(_solver.LeftSideLeg), SideLength(_solver.RightSideLeg)), _solver.CopiedLegLength);
        return seen > 1e-3f ? seen / MathF.Max(scale, 1e-5f) : _gaitLegLength;

        static float SideLength(SideLeg? leg) => leg == null ? 0f : leg.ThighLength + leg.ShinLength;
    }

    private void CaptureGaitStance(HumanoidRig rig)
    {
        _gaitCaptureScale = MathF.Max(MathF.Abs(Slot.GlobalScale.x), 1e-5f);
        var left = rig.TryGetBone(BodyNode.LeftUpperLeg);
        var right = rig.TryGetBone(BodyNode.RightUpperLeg);
        var knee = rig.TryGetBone(BodyNode.LeftLowerLeg);
        var foot = rig.TryGetBone(BodyNode.LeftFoot);
        var otherFoot = rig.TryGetBone(BodyNode.RightFoot);
        if (left == null || right == null || knee == null || foot == null || otherFoot == null)
            return;
        float3 forward = FlattenDir(rig.GuessForwardAxis() ?? (Slot.GlobalRotation * float3.Backward));
        float3 side = float3.Cross(forward, float3.Up);
        _gaitHalfWidth = float3.Distance(left.GlobalPosition, right.GlobalPosition) * 0.5f;
        _gaitLegLength = float3.Distance(left.GlobalPosition, knee.GlobalPosition)
                         + float3.Distance(knee.GlobalPosition, foot.GlobalPosition);
        _gaitLeftSide = float3.Dot(left.GlobalPosition - right.GlobalPosition, side) < 0f ? -1f : 1f;

        var head = rig.TryGetBone(BodyNode.Head) ?? rig.TryGetBone(BodyNode.Hips);
        float3 origin = head != null && !head.IsDestroyed
            ? head.GlobalPosition
            : (left.GlobalPosition + right.GlobalPosition) * 0.5f;
        float3 feet = (foot.GlobalPosition + otherFoot.GlobalPosition) * 0.5f;
        float measured = -float3.Dot(feet - origin, forward);
        float headHeight = _solver.IsReady && _solver.RestHeadHeight > 1e-3f ? _solver.RestHeadHeight : DefaultHeadHeight;
        float reference = DefaultBackOffset * headHeight / DefaultHeadHeight;
        _gaitBackOffset = System.Math.Clamp(MathF.Max(measured, reference), 0f, _gaitLegLength * 0.25f);

        float clearance = MathF.Max(_solver.IsReady
            ? (_solver.LeftFootGroundClearance + _solver.RightFootGroundClearance) * 0.5f : 0f, 1e-3f);
        float toeReach = 0f;
        int toeCount = 0;
        AccumulateToe(foot, rig.TryGetBone(BodyNode.LeftToes));
        AccumulateToe(otherFoot, rig.TryGetBone(BodyNode.RightToes));
        _footFrontDistance = toeCount > 0 && toeReach > 1e-3f
            ? toeReach / toeCount * ToeToTipRatio
            : clearance * FrontPerClearance;
        _footBackDistance = clearance * BackPerClearance;
        // normalise by user scale so capture timing does not change gait size - xlinka
        float person = PersonScale();
        _gaitCaptureScale /= person;
        _gaitHalfWidth /= person;
        _gaitLegLength /= person;
        _gaitBackOffset /= person;
        _footFrontDistance /= person;
        _footBackDistance /= person;
        _gaitFit = _gaitCaptureScale;
        TakeSoleEdges();
        ApplyGaitStance();

        void AccumulateToe(Slot footBone, Slot? toeBone)
        {
            if (toeBone == null || toeBone.IsDestroyed)
                return;
            float3 d = toeBone.GlobalPosition - footBone.GlobalPosition;
            d.y = 0f;
            toeReach += d.Length;
            toeCount++;
        }
    }

    // crouching leans the chest over the knees and sits the hips back, feet go back under that weight, not under the head -xlinka
    private void ApplyGaitStance()
    {
        float separation = _gaitHalfWidth * 2f + MathF.Max(FootStanceWidth.Value, 0f);
        float back = _gaitBackOffset;
        if (_crouch > 1e-3f && _solver.IsReady)
        {
            float scale = MathF.Max(MathF.Abs(Slot.GlobalScale.x), 1e-5f) / _gaitCaptureScale;
            float spine = MathF.Max(_solver.RestHeadHeight - _solver.RestStandHeight, 0f) / scale;
            back += spine * CrouchFeetBack * _crouch;
        }
        back = MathF.Max(back, _sideCrouchBack);
        _gait.SetRest(separation, back, _gaitLeftSide);
    }

    private const float CrouchFeetBack = 0.35f;   // of the spine's length, feet behind the head at full crouch

    private float _sideCrouchBack;

    private void UpdateSideCrouchBack(in FullBodyIKSolver.Target head, float3 forward, float scale, float dt)
    {
        float target = 0f;
        if (_crouch > 1e-3f && head.Valid && _solver.IsReady)
        {
            float3 headPos = head.Position;
            float setback = 0f;
            int count = 0;
            Add(_solver.LeftSideLeg);
            Add(_solver.RightSideLeg);
            if (count > 0)
            {
                float reach = GaitLegLength(scale) * 1.2f;
                target = MathF.Min(setback / count / MathF.Max(scale, 1e-5f), reach) * _crouch;
            }

            void Add(SideLeg? leg)
            {
                if (leg?.Thigh is not { IsDestroyed: false } thigh)
                    return;
                setback += MathF.Max(float3.Dot(headPos - thigh.GlobalPosition, forward), 0f);
                count++;
            }
        }
        _sideCrouchBack += (target - _sideCrouchBack) * (1f - MathF.Exp(-dt * 4f));
    }

    private const float LegStretchMost = 1.08f;   // Arm Reach is for arms, legs keep the stretch they always had

    private const float DefaultArmStretch = 1.08f;
    private bool _armsFromOldSave;

    // the eye share every avatar had before it matched BodyHeight.EyeShare. at 0.95 the eyes went 1.5% over the
    // height setting, the head came down onto the headset and the knees bent to make up for it - xlinka
    private const float OldEyeShare = 0.95f;

    public override void Load(DataTreeNode node, LoadControl control)
    {
        base.Load(node, control);
        int version = control.GetTypeVersion<AvatarIK>();
        _armsFromOldSave = version < 1;
        // saved before version 2 an untouched default reads 0.95, a share a creator picked themselves stays - xlinka
        if (version < 2 && HeightCompensation.ValueCameFromData && MathF.Abs(HeightCompensation.Value - OldEyeShare) < 1e-4f)
            HeightCompensation.Value = BodyHeight.EyeShare;
    }

    private void ApplyWearerArms()
    {
        if (UserRoot.Target?.IsLocalUserRoot != true)
            return;
        // older saves hold whatever the settings of the last wearer were in these two
        if (_armsFromOldSave)
        {
            _armsFromOldSave = false;
            ArmStretch.Value = DefaultArmStretch;
            HandSpacing.Value = 0f;
        }
        _wearerArmReach.Value = EngineSettings.ArmReach - DefaultArmStretch;
        _wearerHandSpacing.Value = EngineSettings.HandSpacing;
    }

    // reads final proxy poses and runs the FABRIK solve onto the rig bones. true means the solve was left for the batch
    private bool SolveBody(bool apart)
    {
        if (!_solver.IsReady)
        {
            EnsureSolver();
            if (!_solver.IsReady)
                return false;
        }

        _solver.SpineStiffness = SpineStiffness.Value;
        _solver.ShoulderWeight = ShoulderReach.Value;
        const float deg2rad = MathF.PI / 180f;
        _solver.ShoulderYawForward = MathF.Max(ShoulderYawForward.Value, 0f) * deg2rad;
        _solver.ShoulderYawBack = MathF.Max(ShoulderYawBack.Value, 0f) * deg2rad;
        _solver.ShoulderPitchUp = MathF.Max(ShoulderPitchUp.Value, 0f) * deg2rad;
        _solver.ShoulderPitchDown = MathF.Max(ShoulderPitchDown.Value, 0f) * deg2rad;
        _solver.ArmLift = ShoulderReach.Value > 0f ? MathF.Max(ArmLift.Value, 0f) * deg2rad : 0f;
        ApplyWearerArms();
        float armStretch = MathF.Max(ArmStretch.Value + _wearerArmReach.Value, 1f);
        _solver.ArmMaxStretch = armStretch;
        _solver.MaxStretch = MathF.Min(armStretch, LegStretchMost);
        _solver.HandSpread = System.Math.Clamp(HandSpacing.Value + _wearerHandSpacing.Value, 0f, 90f) * deg2rad;
        _solver.BendGoalWeight = BendGoalWeight.Value;
        _solver.TwistRelax = TwistRelax.Value;
        _solver.ChestFollowHands = System.Math.Clamp(ChestFollowHands.Value, 0f, 1f);
        _solver.SwivelOffset = System.Math.Clamp(SwivelOffset.Value, -90f, 90f) * deg2rad;
        _solver.TimeSeconds = (float)(World?.Time.TotalTime ?? 0.0);
        _solver.IdleWeight = _idleWeight;
        _solver.BreathingWeight = System.Math.Clamp(IdleBreathing.Value, 0f, 2f);
        _solver.ArmSwingWeight = _armSwingWeight;
        _solver.LeftArmDrive = -_legDrive;
        _solver.RightArmDrive = _legDrive;
        _solver.ArmSwingAmplitude = _armAmplitude;
        _solver.ArmSwingFrequency = _armFrequency;

        // arm sim needs body acceleration, that's what makes a hand lag on start and carry on at stop
        _solver.DeltaTime = System.Math.Clamp(_solveDelta, 1f / 240f, 0.1f);
        _solver.BodyAcceleration = _bodyAccelLocal;
        _solver.RunBlend = _runBlend;
        _solver.AirBlend = _airBlend;
        _solver.SwayWeight = System.Math.Clamp(IdleSway.Value, 0f, 2f);
        _solver.HandMotionWeight = _suppressLocomotionAnimation
            ? 0f : System.Math.Clamp(HandMotion.Value, 0f, 1f);
        _solver.FootAvoidanceRadius = MathF.Max(FootAvoidance.Value, 0f);

        bool strideBody = !_suppressLocomotionAnimation;
        _solver.HeadFollowBody = strideBody ? System.Math.Clamp(HeadBobAmount.Value, 0f, 2f) : 0f;
        _solver.HeadBobWeight = strideBody ? _armSwingWeight : 0f;
        _solver.LocomotionWeight = _armSwingWeight;
        float bobScale = MathF.Max(MathF.Abs(Slot.GlobalScale.x), 1e-5f) / _gaitCaptureScale;
        _solver.HeadBobVertical = MathF.Max(HeadBobVertical.Value, 0f) * bobScale;
        _solver.HeadBobHorizontal = MathF.Max(HeadBobHorizontal.Value, 0f) * bobScale;
        _solver.HeadHoldsView = WornInHeadset();
        _solver.ArmsHangAlongBody = BodyPoser.Holds(UserRoot.Target);
        _solver.NeckPivot = !_solver.ArmsHangAlongBody;
        _solver.HeadBobRoll = strideBody ? _headRoll : 0f;
        _solver.PelvisYaw = strideBody ? _pelvisYaw : 0f;
        _solver.PelvisRoll = strideBody ? _pelvisRoll : 0f;
        _solver.ChestYaw = strideBody ? _chestYaw : 0f;
        _solver.LocomotionOffset = _locomotionOffset;
        _solver.MoveBodyBackWhenCrouching = System.Math.Clamp(CrouchBackShift.Value, 0f, 2f);

        var input = Engine.Current?.InputInterface;
        var userSlot = UserRoot.Target?.Slot;
        var head = ResolveHeadTarget(userSlot, input);
        // gait body-forward reference. the solver takes its facing from the foot targets
        // so this only reaches it via a foot rotation when nothing else drives the feet
        float3 bodyForwardRef = _gaitRunning && _bodyForwardValid
            ? _bodyForwardRef : UpdateBodyForwardReference(in head, ComputeBodyForward(userSlot, _headProxy.Target));

        // pelvis counts while driven, eased in and out, see BODY PARTS SOMETHING ELSE PUTS SOMEWHERE, else the solver
        // places hips from head and feet
        var pelvis = PelvisTarget(userSlot);
        _solver.HipsTracked = _pelvisDriven && !_pelvisForced && !_pelvisProvided;

        // only pull a limb to its target when its body node is driven. on desktop an idle hand proxy sits at a setup
        // pose and full weight folds the avatar toward a stale controller marker -xlinka
        float handW = System.Math.Clamp(HandIKWeight.Value, 0f, 1f);
        // proxy only valid while our pose node owns the socket, avatar-shipped hand objects displace AvatarPoseDriver
        // a displaced proxy stays at the avatar root so read the sockets filtered pose, controller pose plus grip offset -xlinka
        var leftHandT = HandTargetFor(BodyNode.LeftHand, _leftHandProxy.Target, _leftHandNode.Target, _leftHandOffset);
        var rightHandT = HandTargetFor(BodyNode.RightHand, _rightHandProxy.Target, _rightHandNode.Target, _rightHandOffset);
        // remote wearer's hands read replicated tracking state, not this machine's controllers
        bool leftHandTracked = IsFootTracked(_leftHandNode.Target, BodyNode.LeftHand);
        bool rightHandTracked = IsFootTracked(_rightHandNode.Target, BodyNode.RightHand);
        RefreshHandTools();
        float leftHoldW = HoldWeightOf(_leftHandTool);
        float rightHoldW = HoldWeightOf(_rightHandTool);
        // never weight a hand target nothing writes, an undriven proxy sits at the avatar root on the floor
        // pose node lost the socket so read the socket slot, a child of the controller body node HandTool writes

        // A CONTROLLER THAT DROPS TRACKING KEEPS ITS ARM
        // zero weight snaps the arm to procedural hang so a once-tracked VR hand stays weighted through a gap -xlinka
        float leftKeepW = TrackingKeepWeight(ref _leftHandTrackedOnce, leftHandTracked);
        float rightKeepW = TrackingKeepWeight(ref _rightHandTrackedOnce, rightHandTracked);
        // eased over a few frames both ways so a waking controller or a hand tracker taking over swings the arm
        // across, no one-frame snap
        float handDt = MathF.Max(_solveDelta, 0f);
        _leftHandWeight = EaseHandWeight(_leftHandWeight, MathF.Max(leftKeepW, leftHoldW), handDt);
        _rightHandWeight = EaseHandWeight(_rightHandWeight, MathF.Max(rightKeepW, rightHoldW), handDt);
        leftHandT.PositionWeight = leftHandT.RotationWeight = handW * _leftHandWeight;
        rightHandT.PositionWeight = rightHandT.RotationWeight = handW * _rightHandWeight;
        _leftHandTool?.ReportIKHandWeight(leftHandT.PositionWeight);
        _rightHandTool?.ReportIKHandWeight(rightHandT.PositionWeight);

        ApplyBendGoal(ref leftHandT, _leftElbowProxy, _leftElbowNode, ForceElbowProxies.Value);
        ApplyBendGoal(ref rightHandT, _rightElbowProxy, _rightElbowNode, ForceElbowProxies.Value);

        // logged AFTER the goals are attached so bendGoal= is what the solver sees. swivel fields and bone positions
        // are from the PREVIOUS solve -xlinka
        float holdAny = MathF.Max(leftHoldW, rightHoldW);
        LogArmDiagnostic("Left", in leftHandT, BodyNode.LeftHand, holdAny, leftHoldW, _solver.LeftArmPole);
        LogArmDiagnostic("Right", in rightHandT, BodyNode.RightHand, holdAny, rightHoldW, _solver.RightArmPole);
        LogHandSeparation(holdAny);

        // FEET
        // plant re-asserted on the foot proxy right before the solve, whatever order the pose driver ran in -xlinka
        float footW = System.Math.Clamp(FootIKWeight.Value, 0f, 1f);
        if (_gaitRunning && WritesFootProxies)
        {
            if (_hasLeftPlant && _leftFootProxy.Target != null && !_leftFootProxy.Target.IsDestroyed)
                WriteFoot(_leftFootProxy.Target, _leftFootPlant);
            if (_hasRightPlant && _rightFootProxy.Target != null && !_rightFootProxy.Target.IsDestroyed)
                WriteFoot(_rightFootProxy.Target, _rightFootPlant);
        }
        var leftFootT = BaseFootTarget(_leftFootProxy.Target, _hasLeftPlant, _leftFootPlant, _leftFootRot, _leftStepLift, bodyForwardRef, footW);
        var rightFootT = BaseFootTarget(_rightFootProxy.Target, _hasRightPlant, _rightFootPlant, _rightFootRot, _rightStepLift, bodyForwardRef, footW);
        // forced knees only with the feet on proxies too, a walking leg keeps its own knee
        ApplyBendGoal(ref leftFootT, _leftKneeProxy, _leftKneeNode, ForceKneeProxies.Value && _feetDriven);
        ApplyBendGoal(ref rightFootT, _rightKneeProxy, _rightKneeNode, ForceKneeProxies.Value && _feetDriven);
        if (_feetDriveWeight > 1e-4f && _feetCached && userSlot != null && !userSlot.IsDestroyed)
        {
            float userScale = MathF.Max(MathF.Abs(userSlot.GlobalScale.x), 1e-4f);
            BlendDrivenFoot(ref leftFootT, userSlot, _leftFootCachePos, _leftFootCacheRot, _leftFootCacheProvided, footW, userScale);
            BlendDrivenFoot(ref rightFootT, userSlot, _rightFootCachePos, _rightFootCacheRot, _rightFootCacheProvided, footW, userScale);
        }

        _solver.GroundY = _feetDriveWeight > 1e-4f || _pelvisProvided
            ? null
            : (_hasProceduralGroundY
                ? _proceduralGroundY
                : userSlot != null && !userSlot.IsDestroyed ? userSlot.GlobalPosition.y : (float?)null);

        _solver.BodyAnimation = BodyAnimation.Target is { IsAvailable: true } bodyAnimation ? bodyAnimation : null;
        // desktop look and a remote user's replicated head count as live targets too
        _solver.AnimatedHeadTracked = head.Valid;
        _solver.AnimatedLeftFootTracked = IsBodyNodeDriven(_leftFootNode.Target) && !(_ownSit && IsProvided(_leftFootNode.Target));
        _solver.AnimatedRightFootTracked = IsBodyNodeDriven(_rightFootNode.Target) && !(_ownSit && IsProvided(_rightFootNode.Target));
        _solver.AnimatedPelvisProvided = _pelvisProvided;
        _solver.SitAnchor = SitAnchor(userSlot);
        _solver.AnimatedLeftFootProvided = _feetDriven && _feetCached && _leftFootCacheProvided;
        _solver.AnimatedRightFootProvided = _feetDriven && _feetCached && _rightFootCacheProvided;
        _solver.AnimatedGroundHeight = _grounding.Grounded && !_bodyProvided && UseProceduralFeet.Value
            ? AnimatedGroundHeight : null;
        _solver.ChestGoal = _chestForceWeight > 1e-4f && ForcedPoint(_chestProxy) is { } chestPoint
            ? new FullBodyIKSolver.Target { Valid = true, Position = chestPoint.GlobalPosition, PositionWeight = _chestForceWeight }
            : default;
        _solver.ChestTarget = ChestTarget(userSlot);
        PushLegMode();
        if (apart && _solver.PrepareApart(head, pelvis, leftHandT, rightHandT, leftFootT, rightFootT))
        {
            _heldHead = head;
            _heldLeftHand = leftHandT;
            _heldRightHand = rightHandT;
            _heldLeftFoot = leftFootT;
            _heldRightFoot = rightFootT;
            return true;
        }
        _solver.Solve(head, pelvis, leftHandT, rightHandT, leftFootT, rightFootT);
        LogPoseDiagnostics(head, leftHandT, rightHandT, leftFootT, rightFootT);
        return false;
    }

    // LEGS. -xlinka
    private const float DigiLegsEaseTime = 0.35f;
    private float _digiBlend;
    private bool _digiBlendSet;
    private int _legsLogged = -1;
    private bool _digiLegsSwitchFailed;

    public bool DigitigradeDetected => _solver.IsReady && _solver.DigitigradeDetected;

    // world metres from the head target to where the imported animation alone holds the head, last solve
    public float3? AnimatedHeadOffset => _solver.IsReady ? _solver.AnimatedHeadOffset : null;
    public bool DigitigradeActive => _digiBlend > 0.5f;

    private int _gaitSoleRevision;

    private void TakeSoleEdges()
    {
        _gaitSoleRevision = _solver.SoleRevision;
        if (!_solver.IsReady || _solver.SoleFront <= 1e-4f)
            return;
        float scale = MathF.Max(MathF.Abs(Slot.GlobalScale.x), 1e-5f) / _gaitCaptureScale;
        _footFrontDistance = _solver.SoleFront / scale;
        _footBackDistance = _solver.SoleBack / scale;
    }

    private void PushLegMode()
    {
        // soles are read once the meshes load, after the stance capture
        if (_solver.IsReady && _solver.SoleRevision != _gaitSoleRevision)
            TakeSoleEdges();
        var mode = Legs.Value;
        _solver.LegRequest = mode;
        bool wanted = _solver.HasDigitigradeChain
            && (mode == LegMode.Digitigrade || (mode == LegMode.Auto && _solver.DigitigradeDetected));
        float target = wanted ? 1f : 0f;
        if (!_digiBlendSet)
        {
            _digiBlend = target;
            _digiBlendSet = true;
        }
        else
        {
            float step = MathF.Max(_solveDelta, 0f) / DigiLegsEaseTime;
            _digiBlend = target > _digiBlend ? MathF.Min(target, _digiBlend + step) : MathF.Max(target, _digiBlend - step);
        }
        _solver.DigitigradeBlend = _digiBlend * _digiBlend * (3f - 2f * _digiBlend);

        int state = (_solver.DigitigradeDetected ? 1 : 0) | (_solver.HasDigitigradeChain ? 2 : 0) | ((int)mode << 2);
        if (state != _legsLogged)
        {
            _legsLogged = state;
            LumoraLogger.Debug($"AvatarIK '{Slot.SlotName.Value}': legs {mode}, {_solver.DescribeLegs()}");
        }
    }

    // digitigrade legs get a "Digi Legs" switch in the avatar menu on first wear, an AvatarToggle driving Legs
    // through a value switch like every other avatar switch so the choice saves and replicates with the avatar. made
    // once by the wearer -xlinka
    private void MaybeAddDigiLegsSwitch()
    {
        if (_digiLegsSwitchFailed || _digiLegsSwitchMade.Value || Legs.IsDriven || !DigitigradeDetected)
            return;
        if (!IsUnderLocalUser || !IsWorn || !MayWriteAvatar())
            return;
        try
        {
            var scope = OwnParts.Above<AvatarForm>(Slot)?.Slot ?? Slot;
            var holder = OwnParts.Component<AvatarMenu>(scope)?.Slot;
            if (holder == null)
            {
                holder = Slot.AddSlot("Avatar Menu");
                holder.AttachComponent<AvatarMenu>();
            }
            var slot = holder.AddSlot("Digi Legs");
            var toggle = slot.AttachComponent<AvatarToggle>();
            toggle.Path.Value = "Digi Legs";
            toggle.State.Value = Legs.Value != LegMode.Plantigrade;
            var driver = slot.AttachComponent<Lumora.Core.Components.Utility.ValueSwitchDriver<LegMode>>();
            driver.OffValue.Value = LegMode.Plantigrade;
            driver.OnValue.Value = LegMode.Digitigrade;
            driver.AddSwitch(toggle.State, LegMode.Digitigrade);
            driver.AddDrive(Legs);
            _digiLegsSwitchMade.Value = true;
            LumoraLogger.Debug($"AvatarIK '{Slot.SlotName.Value}': added the Digi Legs switch to the avatar menu");
        }
        catch (UnauthorizedAccessException)
        {
            _digiLegsSwitchFailed = true;
        }
    }

    private bool _poseDiagLogged;

    private void LogPoseDiagnostics(in FullBodyIKSolver.Target head, in FullBodyIKSolver.Target leftHand,
        in FullBodyIKSolver.Target rightHand, in FullBodyIKSolver.Target leftFoot, in FullBodyIKSolver.Target rightFoot)
    {
        if (_poseDiagLogged || !LumoraLogger.EnableDebug)
            return;
        _poseDiagLogged = true;

        var rig = Rig.Target;
        if (rig == null || rig.IsDestroyed || Slot == null)
            return;

        float scale = Slot.GlobalScale.x;
        float userHeight = Engine.Current?.InputInterface?.UserHeight ?? 0f;

        LumoraLogger.Debug(
            $"AvatarIK[pose-diag] '{Slot.SlotName.Value}': avatarHeight={AvatarHeight.Value:F3} "
            + $"userHeight={userHeight:F3} rootScale={scale:F3} bindInTPose={BindInTPose.Value}");

        var hips = rig.TryGetBone(BodyNode.Hips);
        float soleY = TryFootBoneY(rig, out float sy) ? sy : 0f;
        float hipsY = hips != null && !hips.IsDestroyed ? Slot.GlobalPointToLocal(hips.GlobalPosition).y : 0f;
        float footBoneY = FirstBoneLocalY(rig, BodyNode.LeftFoot);
        float toeBoneY = FirstBoneLocalY(rig, BodyNode.LeftToes);
        LumoraLogger.Debug(
            $"AvatarIK[pose-diag]   rest   standHeight={_solver.RestStandHeight:F3} headHeight={_solver.RestHeadHeight:F3} "
            + $"clearance L={_solver.LeftFootGroundClearance:F3} R={_solver.RightFootGroundClearance:F3}");
        LumoraLogger.Debug(
            $"AvatarIK[pose-diag]   local  hipsY={hipsY:F3} footY={footBoneY:F3} toeY={toeBoneY:F3} soleY={soleY:F3} "
            + $"(hips above sole = {hipsY - soleY:F3})");

        LogHand("handL", BodyNode.LeftHand, _leftHandNode.Target, _leftHandProxy.Target, _leftHandOffset);
        LogHand("handR", BodyNode.RightHand, _rightHandNode.Target, _rightHandProxy.Target, _rightHandOffset);

        var rigAxis = rig.ForwardAxis.Value;
        var guess = rig.GuessForwardAxis();
        var rootFwd = Slot.GlobalRotation * float3.Backward;

        // the angle AlignAvatarFacing measures, ~0 root already faces the body, ~180 the frame is backwards and the
        // gait steps the wrong bloody way
        float guessVsRoot = float.NaN;
        if (guess.HasValue)
        {
            var a = guess.Value; a.y = 0f;
            var b = rootFwd; b.y = 0f;
            if (a.LengthSquared > 1e-6f && b.LengthSquared > 1e-6f)
                guessVsRoot = MathF.Acos(System.Math.Clamp(float3.Dot(a.Normalized, b.Normalized), -1f, 1f)) * (180f / MathF.PI);
        }

        LumoraLogger.Debug(
            $"AvatarIK[pose-diag]   fwd    rigAxis={(rigAxis.HasValue ? rigAxis.Value.ToString() : "<unset>")} "
            + $"guessLocal={(guess.HasValue ? Slot.GlobalDirectionToLocal(guess.Value).ToString() : "<null>")} "
            + $"guessVsRoot={guessVsRoot:F1}deg");
        LumoraLogger.Debug(
            $"AvatarIK[pose-diag]   fwd    skeletonBind={Slot.GlobalDirectionToLocal(_solver.SkeletonForward)} "
            + $"solveForward={Slot.GlobalDirectionToLocal(_solver.SolveForward)} solveUp={Slot.GlobalDirectionToLocal(_solver.SolveUp)}");

        LogEveryBone(rig);

        LogChain("spine", BodyNode.Hips, head, new[] { BodyNode.Hips, BodyNode.Spine, BodyNode.Chest, BodyNode.Neck, BodyNode.Head });
        LogChain("armL", BodyNode.LeftUpperArm, leftHand, new[] { BodyNode.LeftUpperArm, BodyNode.LeftLowerArm, BodyNode.LeftHand });
        LogChain("armR", BodyNode.RightUpperArm, rightHand, new[] { BodyNode.RightUpperArm, BodyNode.RightLowerArm, BodyNode.RightHand });
        LogChain("legL", BodyNode.LeftUpperLeg, leftFoot, new[] { BodyNode.LeftUpperLeg, BodyNode.LeftLowerLeg, BodyNode.LeftFoot });
        LogChain("legR", BodyNode.RightUpperLeg, rightFoot, new[] { BodyNode.RightUpperLeg, BodyNode.RightLowerLeg, BodyNode.RightFoot });

        void LogHand(string label, BodyNode handNode, AvatarPoseDriver? node, Slot? proxy, in ReferenceOffset offset)
        {
            var bone = rig.TryGetBone(handNode);
            bool driven = node?.IsEquippedAndActive ?? false;
            string proxyText = proxy != null && !proxy.IsDestroyed
                ? $"{Slot.GlobalPointToLocal(proxy.GlobalPosition)}"
                : "<none>";

            // angle between the DERIVED grip frame and the hand bone's frame. a few degrees = authored wrist, ninety
            // = grip built off a misplaced thumb
            float twist = float.NaN;
            if (bone != null && !bone.IsDestroyed && offset.Valid)
            {
                var relative = offset.LocalRotation;
                twist = 2f * MathF.Acos(System.Math.Clamp(MathF.Abs(relative.w), 0f, 1f)) * (180f / MathF.PI);
            }

            LumoraLogger.Debug(
                $"AvatarIK[pose-diag]   {label,-6} driven={driven} gripTwist={twist:F1}deg proxyLocal={proxyText}");

            var fingerDriver = bone?.GetComponent<HandPoseDriver>();
            if (fingerDriver != null)
                LumoraLogger.Debug($"AvatarIK[pose-diag]   {label,-6} fingerDriver present, poseSource={fingerDriver.PoseSource.Target != null}");
        }

        void LogChain(string label, BodyNode rootNode, in FullBodyIKSolver.Target target, BodyNode[] chain)
        {
            var rootBone = rig.TryGetBone(rootNode);
            if (rootBone == null || rootBone.IsDestroyed)
            {
                LumoraLogger.Debug($"AvatarIK[pose-diag]   {label,-6} no root bone");
                return;
            }

            float reach = 0f;
            Slot? previous = null;
            foreach (var node in chain)
            {
                var bone = rig.TryGetBone(node);
                if (bone == null || bone.IsDestroyed)
                    continue;
                if (previous != null)
                    reach += (bone.GlobalPosition - previous.GlobalPosition).Length;
                previous = bone;
            }

            float distance = (target.Position - rootBone.GlobalPosition).Length;
            LumoraLogger.Debug(
                $"AvatarIK[pose-diag]   {label,-6} reach={reach:F3} targetAt={distance:F3} "
                + $"({(reach > 0.0001f ? distance / reach : 0f):P0} of reach) weight={target.PositionWeight:F2}");
        }
    }

    // BODY FORWARD REFERENCE
    // straight up or down the heads forward has no yaw so blend toward the heads UP or the bloody body spins on noise
    // hysteresis, still below START, turns to within STOP once committed. START = standing 60 degrees, walking 15 -xlinka
    private float3 _bodyForwardRef = float3.Backward;
    private bool _bodyForwardTurning;
    private bool _bodyForwardValid;
    private float _bodyTurnSign = 1f;

    private const float MaxNeckTwist = 80f * (MathF.PI / 180f);
    private const float TurnStartStanding = 60f * (MathF.PI / 180f);
    private const float TurnStartMoving = 15f * (MathF.PI / 180f);
    private const float TurnStopStanding = 2f * (MathF.PI / 180f);
    private const float TurnStopMoving = 0.5f * (MathF.PI / 180f);
    private const float BodyForwardRate = 6f;
    private const float MovingSpeed = 0.5f;
    private const float FullTurnSpeed = 1f;

    private float3 UpdateBodyForwardReference(in FullBodyIKSolver.Target head, float3 fallback)
    {
        if (!head.Valid)
            return _bodyForwardValid ? _bodyForwardRef : fallback;

        // head-up supplies the heading when looking vertically - xlinka
        float3 fwd = head.Rotation * float3.Backward;
        float3 up = head.Rotation * float3.Up;
        float vertical = MathF.Abs(float3.Dot(up, float3.Up));
        float3 reference = FlattenDir(float3.Lerp(float3.Dot(fwd, float3.Up) > 0f ? -up : up, fwd, vertical));
        if (reference.LengthSquared < 1e-6f)
            reference = _bodyForwardValid ? _bodyForwardRef : FlattenDir(fallback);
        if (reference.LengthSquared < 1e-6f)
            return fallback;
        reference = reference.Normalized;

        // a screen user on the free look key turns the head alone, the body keeps the root's heading and only the neck
        // limit below can move it - xlinka
        float3 neck = reference;
        bool bodyHeld = BodyHeadingHeld();
        if (bodyHeld)
        {
            float3 held = FlattenDir(fallback);
            if (held.LengthSquared > 1e-6f)
                reference = held.Normalized;
        }

        if (!_bodyForwardValid)
        {
            _bodyForwardRef = reference;
            _bodyForwardValid = true;
            return _bodyForwardRef;
        }

        // the gait's smoothed velocity keeps torso, stride and arm swing on the same speed - xlinka
        float3 gaitVelocity = _gait.SmoothVelocity;
        float speed = gaitVelocity.Length;
        float3 travel = FlattenDir(gaitVelocity);
        if (speed > 1e-3f && travel.LengthSquared > 1e-6f)
        {
            float3 travelDir = travel.Normalized;
            float align = float3.Dot(travelDir, reference);
            if (align > 0f)
            {
                float blend = System.Math.Clamp(speed / FullTurnSpeed, 0f, 1f) * align;
                float3 mixed = FlattenDir(float3.Lerp(reference, travelDir, blend));
                if (mixed.LengthSquared > 1e-6f)
                    reference = mixed.Normalized;
            }
        }

        // separate start and stop angles prevent turn jitter - xlinka
        bool moving = speed >= MovingSpeed;
        float offBy = float3.Angle(reference, _bodyForwardRef);
        if (offBy > (moving ? TurnStartMoving : TurnStartStanding))
            _bodyForwardTurning = true;
        else if (offBy < (moving ? TurnStopMoving : TurnStopStanding))
            _bodyForwardTurning = false;

        if (_bodyForwardTurning)
        {
            float dt = _solveDelta;
            float t = System.Math.Clamp(BodyForwardRate * dt, 0f, 1f);
            // turn by angle about up, never blend directions: opposite vectors blend through zero and only shorten
            // dead opposite keeps turning the way it last turned -xlinka
            float3 axis = float3.Cross(_bodyForwardRef, reference);
            if (MathF.Abs(axis.y) > 1e-6f)
                _bodyTurnSign = axis.y > 0f ? 1f : -1f;
            float3 stepped = FlattenDir(floatQ.AxisAngleRad(float3.Up, offBy * t * _bodyTurnSign) * _bodyForwardRef);
            if (stepped.LengthSquared > 1e-6f)
                _bodyForwardRef = stepped.Normalized;
        }

        // clamp last so the neck limit survives the heading blend - xlinka
        _bodyForwardRef = float3.LimitSwing(_bodyForwardRef, bodyHeld ? neck : reference, MaxNeckTwist).Normalized;
        return _bodyForwardRef;
    }

    // the wearer's head drive says so on every machine, a headset never holds it
    private bool BodyHeadingHeld()
        => !WornInHeadset() && UserRoot.Target?.GetRegisteredComponent<DesktopHeadDrive>() is { FreeLook.Value: true };

    private static float3 ComputeBodyForward(Slot? userSlot, Slot? headSlot)
    {
        Slot? source = userSlot != null && !userSlot.IsDestroyed ? userSlot
            : headSlot != null && !headSlot.IsDestroyed ? headSlot
            : null;
        return source != null
            ? FlattenDir(AvatarPoseDriver.RotationInOwnFrame(source) * float3.Backward)
            : float3.Zero;
    }

    private FullBodyIKSolver.Target ResolveHeadTarget(Slot? userSlot, InputInterface? input)
    {
        var directHeadSlot = UserRoot.Target?.HeadSlot;
        var direct = ViewProxyTarget(directHeadSlot, _viewOffset);
        bool hardwareHead = UserRoot.Target?.IsLocalUserRoot == true
            ? input?.HeadDevice?.IsTracked == true
            : _headNode.Target?.IsTrackingAndActive == true;

        bool headProxyOwned = _headNode.Target?.IsEquippedAndActive ?? false;
        var proxy = headProxyOwned ? ViewProxyTarget(_headProxy.Target, _viewOffset) : default;

        FullBodyIKSolver.Target chosen = proxy.Valid ? proxy : direct;

        // a valid head can be near the floor (prone, scaled down), only synthesize a standing target when neither the
        // proxy nor the user's head is there
        if (!chosen.Valid && !hardwareHead && userSlot != null && !userSlot.IsDestroyed)
            chosen = DesktopHeadTarget(userSlot, directHeadSlot, input);
        // a posed head lies at whatever angle it was put, levelling it snaps a lying neck -xlinka
        if (!hardwareHead && chosen.Valid && !BodyPoser.HoldsHead(UserRoot.Target))
            chosen = UprightHeadTarget(chosen);

        return chosen;
    }

    private FullBodyIKSolver.Target DesktopHeadTarget(Slot userSlot, Slot? directHeadSlot, InputInterface? input)
    {
        if (userSlot == null || userSlot.IsDestroyed)
            return default;

        float height = input?.UserHeight ?? InputInterface.DEFAULT_USER_HEIGHT;
        float headHeight = MathF.Max(height - InputInterface.EYE_HEAD_OFFSET, 0.5f);
        float3 position = userSlot.LocalPointToGlobal(new float3(0f, headHeight, 0f));
        floatQ rotation = directHeadSlot != null && !directHeadSlot.IsDestroyed
            ? directHeadSlot.GlobalRotation
            : userSlot.GlobalRotation;
        return ViewTargetFromPose(position, rotation, _viewOffset);
    }

    private static FullBodyIKSolver.Target UprightHeadTarget(in FullBodyIKSolver.Target target)
    {
        var upright = target;
        float3 forward = upright.Rotation * float3.Backward;
        upright.Rotation = BuildUprightRotation(forward);
        return upright;
    }

    private static bool IsNodeTracked(Lumora.Core.Input.InputInterface? input, BodyNode node)
    {
        var device = input?.GetBodyNode(node);
        return device != null && device.IsTracking;
    }

    private bool _leftHandTrackedOnce;
    private bool _rightHandTrackedOnce;
    private float _leftHandWeight;
    private float _rightHandWeight;

    private static float EaseHandWeight(float weight, float target, float dt)
    {
        float next = weight + (target - weight) * (1f - MathF.Exp(-dt * (target > weight ? 16f : 8f)));
        return MathF.Abs(next - target) < 0.002f ? target : next;
    }

    private bool WornInHeadset()
    {
        var userRoot = UserRoot.Target;
        return userRoot?.IsLocalUserRoot == true
            ? Engine.Current?.InputInterface?.IsVRActive == true
            : userRoot?.ActiveUser?.VRActive.Value == true;
    }

    private float TrackingKeepWeight(ref bool trackedOnce, bool tracked)
    {
        if (!WornInHeadset())
        {
            trackedOnce = false;
            return tracked ? 1f : 0f;
        }
        if (tracked)
            trackedOnce = true;
        return trackedOnce ? 1f : 0f;
    }

    private Interaction.HandTool? _leftHandTool;
    private Interaction.HandTool? _rightHandTool;
    private double _nextHandToolScan;

    private static float HoldWeightOf(Interaction.HandTool? tool)
        => tool != null && !tool.IsDestroyed ? System.Math.Clamp(tool.HoldWeight, 0f, 1f) : 0f;

    private void RefreshHandTools()
    {
        bool leftOk = _leftHandTool != null && !_leftHandTool.IsDestroyed;
        bool rightOk = _rightHandTool != null && !_rightHandTool.IsDestroyed;
        if (leftOk && rightOk)
            return;

        double now = World?.Time.TotalTime ?? 0.0;
        if (now < _nextHandToolScan)
            return;
        _nextHandToolScan = now + 1.0;

        var rootSlot = UserRoot.Target?.Slot;
        if (rootSlot == null || rootSlot.IsDestroyed)
            return;

        if (!leftOk)
            _leftHandTool = OwnParts.Component<Interaction.HandTool>(rootSlot,
                t => t.Side.Value == Lumora.Core.Input.Chirality.Left);
        if (!rightOk)
            _rightHandTool = OwnParts.Component<Interaction.HandTool>(rootSlot,
                t => t.Side.Value == Lumora.Core.Input.Chirality.Right);
    }

    // a tracked bend-goal pose node (elbow/knee tracker) feeds its proxy position so the limb bends toward it
    private static bool TryTargetFromSocket(ref FullBodyIKSolver.Target target, Slot? socket)
    {
        if (socket == null || socket.IsDestroyed)
            return false;

        target.Position = socket.GlobalPosition;
        target.Rotation = socket.GlobalRotation;
        return true;
    }

    private double _sepLogAt;

    private void LogHandSeparation(float gateWeight)
    {
        if (gateWeight <= 1e-3f || !LumoraLogger.EnableDebug)
            return;
        double now = World != null ? World.Time.TotalTime : 0.0;
        if (now - _sepLogAt < 2.0)
            return;

        var rig = Rig.Target;
        if (rig == null || rig.IsDestroyed)
            return;

        var lUpper = rig.TryGetBone(BodyNode.LeftUpperArm);
        var rUpper = rig.TryGetBone(BodyNode.RightUpperArm);
        var lHand = rig.TryGetBone(BodyNode.LeftHand);
        var rHand = rig.TryGetBone(BodyNode.RightHand);
        if (lUpper == null || rUpper == null || lHand == null || rHand == null)
        {
            LumoraLogger.Debug("HANDSEP: one or more arm bones unmapped "
                           + $"(lUpper={lUpper != null} rUpper={rUpper != null} lHand={lHand != null} rHand={rHand != null})");
            _sepLogAt = now;
            return;
        }

        // shoulder axis RIGHT to LEFT shoulder, on a correct rig the left hand is on the positive side, right on the negative
        float3 axis = lUpper.GlobalPosition - rUpper.GlobalPosition;
        axis.y = 0f;
        float shoulderSpan = axis.Length;
        if (shoulderSpan < 1e-4f)
        {
            LumoraLogger.Debug($"HANDSEP: shoulders coincide, span={shoulderSpan:F4} - the arms ARE mapped to one side");
            _sepLogAt = now;
            return;
        }
        axis = axis.Normalized;

        float3 mid = (lUpper.GlobalPosition + rUpper.GlobalPosition) * 0.5f;
        float lSide = float3.Dot(lHand.GlobalPosition - mid, axis);
        float rSide = float3.Dot(rHand.GlobalPosition - mid, axis);

        LumoraLogger.Debug($"HANDSEP: shoulderSpan={shoulderSpan:F3} leftHandSide={lSide:F3} rightHandSide={rSide:F3} "
                       + $"verdict={(lSide > 0f && rSide < 0f ? "CORRECT" : "MIRRORED-OR-SAME-SIDE")}");
        _sepLogAt = now;
    }

    private string _armDiagLast = string.Empty;
    private double _armDiagAt;

    private void LogArmDiagnostic(string side, in FullBodyIKSolver.Target target, BodyNode handNode,
        float gateWeight, float holdWeight, FullBodyIKSolver.PoleDebug pole)
    {
        if (gateWeight <= 1e-3f || !LumoraLogger.EnableDebug)
            return;

        var rig = Rig.Target;
        if (rig == null || rig.IsDestroyed)
            return;
        var bone = rig.TryGetBone(handNode);
        if (bone == null || bone.IsDestroyed)
            return;

        var bonePos = bone.GlobalPosition;
        float miss = float3.Distance(bonePos, target.Position);
        float scale = Slot != null && !Slot.IsDestroyed ? Slot.GlobalScale.x : 1f;

        float bodySide = 0f;
        var hips = rig.TryGetBone(BodyNode.Hips) ?? rig.TryGetBone(BodyNode.Spine);
        var bodyRoot = Slot;
        if (hips != null && !hips.IsDestroyed && bodyRoot != null && !bodyRoot.IsDestroyed)
        {
            var r = bodyRoot.GlobalRotation * float3.Right;
            r.y = 0f;
            if (r.LengthSquared > 1e-6f)
                bodySide = float3.Dot(bonePos - hips.GlobalPosition, r.Normalized);
        }

        // swivelDeg is the final elbow angle about the shoulder->hand axis, 0 = base direction which is down for a
        // reach in front and back for a hang, positive = outward. handSwivelDeg is the body and hand vote alone so a
        // gap between the two is the rest bend, a goal pulling or the swing limit. poleSource names the biggest voter
        const float rad2deg = 180f / MathF.PI;
        string poleSource = pole.Source switch
        {
            FullBodyIKSolver.PoleSource.Rest => "rest",
            FullBodyIKSolver.PoleSource.Hand => "hand",
            FullBodyIKSolver.PoleSource.Goal => "goal",
            _ => "none",
        };
        string line = $"ARMDIAG {side}: hold={holdWeight:F2} bodySide={bodySide:F3} targetW=({target.Position.x:F3},{target.Position.y:F3},{target.Position.z:F3}) "
                    + $"boneW=({bonePos.x:F3},{bonePos.y:F3},{bonePos.z:F3}) miss={miss:F3} "
                    + $"posW={target.PositionWeight:F2} bendGoal={target.HasBendGoal} avatarScale={scale:F3} "
                    + $"swivelDeg={pole.SwivelRad * rad2deg:F1} handSwivelDeg={pole.HandSwivelRad * rad2deg:F1} "
                    + $"poleSource={poleSource} restW={pole.RestWeight:F2}";

        double now = World != null ? World.Time.TotalTime : 0.0;
        if (line == _armDiagLast || now - _armDiagAt < 2.0)
            return;
        _armDiagLast = line;
        _armDiagAt = now;
        LumoraLogger.Debug(line);
    }

    private static void ApplyBendGoal(ref FullBodyIKSolver.Target target, SyncRef<Slot> proxy, SyncRef<AvatarPoseDriver> node,
        bool forced = false)
    {
        if ((node.Target?.IsTrackingAndActive ?? false) && proxy.Target != null && !proxy.Target.IsDestroyed)
        {
            target.HasBendGoal = true;
            target.BendGoal = proxy.Target.GlobalPosition;
            // calibration turns a tracked knee or elbow to face the way it bends -xlinka
            target.BendSteer = AvatarPoseDriver.RotationInOwnFrame(proxy.Target) * float3.Forward;
        }
        else if (forced && ForcedPoint(proxy) is { } point)
        {
            // a forced one is only a point to bend toward, nothing calibrated its facing - xlinka
            target.HasBendGoal = true;
            target.BendGoal = point.GlobalPosition;
            target.BendSteer = float3.Zero;
        }
    }

    // calibration offsets fold into the TARGET never the proxy, proxies get driven by pose nodes every frame and a
    // second writer fights the drives and churns sync to shit
    private FullBodyIKSolver.Target HandTargetFor(BodyNode node, Slot? proxy, AvatarPoseDriver? poseNode, in ReferenceOffset offset)
    {
        if (poseNode?.IsEquippedAndActive ?? false)
            return ProxyTarget(proxy, offset);

        // filtered pose is in the socket's space (user root), not world
        // socket without a user root returns itself and an empty pose -xlinka
        var socket = FindSocket(node);
        if (socket != null)
        {
            var space = socket.GetFilteredPose(out float3 pos, out floatQ rot, out _);
            if (space != null && !space.IsDestroyed && !ReferenceEquals(space, socket.Slot))
                return TargetFromPose(space.LocalPointToGlobal(pos), space.LocalRotationToGlobal(rot), offset);
        }

        // no socket: raw body-node slot, then the proxy as a last resort
        var slot = node == BodyNode.LeftHand ? UserRoot.Target?.LeftHandSlot : UserRoot.Target?.RightHandSlot;
        if (slot != null && !slot.IsDestroyed)
            return TargetFromPose(slot.GlobalPosition, slot.GlobalRotation, offset);
        return ProxyTarget(proxy, offset);
    }

    private AvatarSocket? _leftSocket, _rightSocket;
    // one clock per hand, a shared one lets the first hands scan starve the second for a second which reads its
    // target off a different slot meanwhile and jumps the arm when the socket turns up -xlinka
    private double _leftSocketScanAt, _rightSocketScanAt;

    private AvatarSocket? FindSocket(BodyNode node)
    {
        ref var cached = ref (node == BodyNode.LeftHand ? ref _leftSocket : ref _rightSocket);
        if (cached != null && !cached.IsDestroyed)
            return cached;

        ref double scanAt = ref (node == BodyNode.LeftHand ? ref _leftSocketScanAt : ref _rightSocketScanAt);
        double now = World?.Time.TotalTime ?? 0.0;
        if (now < scanAt)
            return null;
        scanAt = now + 1.0;

        var root = UserRoot.Target?.Slot;
        if (root == null || root.IsDestroyed)
            return null;
        cached = OwnParts.Component<AvatarSocket>(root, s => s.Node.Value == node);
        return cached;
    }

    private static FullBodyIKSolver.Target ProxyTarget(Slot? proxy, in ReferenceOffset offset)
    {
        if (proxy == null || proxy.IsDestroyed)
            return default;

        return TargetFromPose(proxy.GlobalPosition, AvatarPoseDriver.RotationInOwnFrame(proxy), offset);
    }

    private static FullBodyIKSolver.Target ViewProxyTarget(Slot? proxy, in ReferenceOffset offset)
    {
        if (proxy == null || proxy.IsDestroyed)
            return default;

        return ViewTargetFromPose(proxy.GlobalPosition, AvatarPoseDriver.RotationInOwnFrame(proxy), offset);
    }

    // tracked rotation includes root and tracking space so keep it through a full turn, root forward is no view limit
    // calibration offsets place the head joint, the solver applies the head bones authored axes separately -xlinka
    private static FullBodyIKSolver.Target ViewTargetFromPose(float3 position, floatQ rotation, in ReferenceOffset offset)
    {
        if (offset.Valid)
        {
            var boneRotation = rotation * offset.LocalRotation.Inverse;
            position -= boneRotation * offset.LocalPosition;
        }

        return new FullBodyIKSolver.Target
        {
            Valid = true,
            Position = position,
            Rotation = rotation,
            PositionWeight = 1f,
            RotationWeight = 1f,
        };
    }

    private static FullBodyIKSolver.Target TargetFromPose(float3 position, floatQ rotation, in ReferenceOffset offset)
    {
        if (offset.Valid)
        {
            var adjustedRotation = rotation * offset.LocalRotation.Inverse;
            position -= adjustedRotation * offset.LocalPosition;
            rotation = adjustedRotation;
        }

        return new FullBodyIKSolver.Target
        {
            Valid = true,
            Position = position,
            Rotation = rotation,
            PositionWeight = 1f,
            RotationWeight = 1f,
        };
    }

    private static floatQ BuildUprightRotation(float3 forward)
    {
        if (forward.LengthSquared < 1e-8f)
            forward = float3.Backward;
        forward = forward.Normalized;

        floatQ q1 = FabrikSolver.FromToRotation(float3.Backward, forward);
        float3 curUp = q1 * float3.Up;
        float3 upProj = float3.Up - forward * float3.Dot(float3.Up, forward);
        if (upProj.LengthSquared < 1e-6f)
            return q1.Normalized;
        floatQ q2 = FabrikSolver.FromToRotation(curUp, upProj.Normalized);
        return (q2 * q1).Normalized;
    }

    public void Setup(SkeletonBuilder skeleton, HumanoidRig rig, UserRoot userRoot)
    {
        Skeleton.Target = skeleton;
        Rig.Target = rig;
        UserRoot.Target = userRoot;

        EnsurePoseNodes();
        EnsureSolver(storeRest: true);
        RecomputeReferenceOffsets();

        _isInitialized = true;
        LumoraLogger.Debug($"AvatarIK: Setup complete ({rig?.Bones.Count ?? 0} bones)");
    }

    // an avatar is self-describing, its components ARE the metadata
    public bool SetupFromAvatar(UserRoot userRoot, bool equipTracking = true)
    {
        var rig = Rig.Target ?? OwnParts.Component<HumanoidRig>(Slot);
        var skeleton = Skeleton.Target
            ?? SkeletonHolding(rig)
            ?? OwnParts.Component<SkeletonBuilder>(Slot);
        if (skeleton == null || rig == null)
        {
            LumoraLogger.Warn("AvatarIK: Avatar tree has no skeleton or rig");
            return false;
        }

        Setup(skeleton, rig, userRoot);
        if (equipTracking)
            SetupTracking(userRoot);
        return true;
    }

    // avatar can carry several skeletons and GetComponentInChildren returns the first reached
    // driving a biped off a tail rig fails silently, brilliant. pick the one holding the hips
    private SkeletonBuilder? SkeletonHolding(HumanoidRig? rig)
    {
        var hips = rig?.TryGetBone(BodyNode.Hips);
        if (hips == null)
            return null;

        foreach (var candidate in OwnParts.Components<SkeletonBuilder>(Slot))
        {
            for (int i = 0; i < candidate.BoneCount && i < candidate.BoneSlots.Count; i++)
            {
                if (ReferenceEquals(candidate.BoneSlots[i], hips))
                    return candidate;
            }
        }
        return null;
    }

    public void SetupTracking(UserRoot userRoot)
    {
        if (userRoot == null)
        {
            LumoraLogger.Warn("AvatarIK: Cannot setup tracking - null UserRoot");
            return;
        }

        UserRoot.Target = userRoot;
        EnsurePoseNodes();

        EquipPoseNodeToBodySlot(userRoot.HeadSlot, _headNode.Target);
        EquipPoseNodeToBodySlot(userRoot.LeftHandSlot, _leftHandNode.Target);
        EquipPoseNodeToBodySlot(userRoot.RightHandSlot, _rightHandNode.Target);
        EquipPoseNodeToBodySlot(userRoot.LeftFootSlot, _leftFootNode.Target);
        EquipPoseNodeToBodySlot(userRoot.RightFootSlot, _rightFootNode.Target);

        EnsureSolver();
        RecomputeReferenceOffsets();
        LumoraLogger.Debug($"AvatarIK: Tracking connected for UserRoot '{userRoot.Slot.SlotName.Value}'");
    }

    // again = the bones were set up anew, deleted ones come back too
    public void GenerateBodyColliders(bool again = false)
    {
        if (Rig.Target == null)
            return;
        bool whole = FitBodyColliders(makeMissing: again || !_bodyCollidersMade.Value);
        if (whole && !_bodyCollidersMade.Value && MayWriteAvatar())
            _bodyCollidersMade.Value = true;
    }

    private bool FitBodyColliders(bool makeMissing)
    {
        var rig = Rig.Target;
        if (rig == null)
            return false;

        // sized from neck to head when there is one
        var head = rig.TryGetBone(BodyNode.Head);
        float radius = 0.08f;
        if (head != null && (rig.TryGetBone(BodyNode.Neck) ?? rig.TryGetBone(BodyNode.Chest)) is { } neck)
        {
            float length = (head.GlobalPosition - neck.GlobalPosition).Length;
            if (length > 1e-4f)
                radius = System.Math.Clamp(length * 0.5f, 0.04f, 0.1f);
        }
        bool whole = BodyColliders.FitSphere(head, radius, makeMissing);

        void Limb(BodyNode from, BodyNode to, float thickness)
            => whole &= BodyColliders.FitCapsule(rig.TryGetBone(from), rig.TryGetBone(to), thickness, makeMissing);

        Limb(BodyNode.LeftUpperArm, BodyNode.LeftLowerArm, 0.12f);
        Limb(BodyNode.LeftLowerArm, BodyNode.LeftHand, 0.10f);
        Limb(BodyNode.RightUpperArm, BodyNode.RightLowerArm, 0.12f);
        Limb(BodyNode.RightLowerArm, BodyNode.RightHand, 0.10f);
        Limb(BodyNode.LeftUpperLeg, BodyNode.LeftLowerLeg, 0.14f);
        Limb(BodyNode.LeftLowerLeg, BodyNode.LeftFoot, 0.12f);
        Limb(BodyNode.RightUpperLeg, BodyNode.RightLowerLeg, 0.14f);
        Limb(BodyNode.RightLowerLeg, BodyNode.RightFoot, 0.12f);

        var torsoTop = rig.TryGetBone(BodyNode.Neck) ?? rig.TryGetBone(BodyNode.UpperChest)
            ?? rig.TryGetBone(BodyNode.Chest) ?? rig.TryGetBone(BodyNode.Spine);
        whole &= BodyColliders.FitCapsule(rig.TryGetBone(BodyNode.Hips), torsoTop, 0.16f, makeMissing);
        return whole && head != null;
    }

    private static bool MayDestroyHere(Slot slot)
    {
        var world = slot.World;
        return world == null || slot.HostSetsUp || slot.IsMintedHere;
    }

    private void EnsurePoseNodes()
    {
        var drivers = new List<AvatarPoseDriver>();
        OwnParts.Components(Slot, drivers);
        EnsurePoseNode(_headProxy, _headNode, BodyNode.Head, "Head", drivers);
        EnsurePoseNode(_pelvisProxy, _pelvisNode, BodyNode.Hips, "Hips", drivers);
        EnsurePoseNode(_chestProxy, _chestNode, BodyNode.Chest, "Chest", drivers);
        EnsurePoseNode(_leftHandProxy, _leftHandNode, BodyNode.LeftHand, "LeftHand", drivers);
        EnsurePoseNode(_rightHandProxy, _rightHandNode, BodyNode.RightHand, "RightHand", drivers);
        EnsurePoseNode(_leftElbowProxy, _leftElbowNode, BodyNode.LeftLowerArm, "LeftElbow", drivers);
        EnsurePoseNode(_rightElbowProxy, _rightElbowNode, BodyNode.RightLowerArm, "RightElbow", drivers);
        EnsurePoseNode(_leftFootProxy, _leftFootNode, BodyNode.LeftFoot, "LeftFoot", drivers);
        EnsurePoseNode(_rightFootProxy, _rightFootNode, BodyNode.RightFoot, "RightFoot", drivers);
        EnsurePoseNode(_leftKneeProxy, _leftKneeNode, BodyNode.LeftLowerLeg, "LeftKnee", drivers);
        EnsurePoseNode(_rightKneeProxy, _rightKneeNode, BodyNode.RightLowerLeg, "RightKnee", drivers);
    }

    // ONE DRIVER PER BODY NODE, the one this solver reads
    // a second grown set loses the sockets to the avatars own, never moves and nothing solves
    // read the proxy slot never its "Target" child, grip and view offsets already place the bone -xlinka
    private AvatarPoseDriver EnsurePoseNode(
        SyncRef<Slot> proxy,
        SyncRef<AvatarPoseDriver> poseNode,
        BodyNode node,
        string name,
        List<AvatarPoseDriver> drivers)
    {
        string grownName = $"{name}Proxy";
        var rig = Rig.Target;
        var current = poseNode.Target;
        if (current != null && (current.IsDestroyed || current.Slot == null || current.Slot.IsDestroyed || !InThisAvatar(current.Slot)
                                || (!IsGrownProxy(current, grownName) && !Adoptable(current, rig))))
            current = null;

        AvatarPoseDriver? authored = null, grown = null;
        foreach (var driver in drivers)
        {
            if (driver.IsDestroyed || driver.Node.Value != node || driver.Slot == null || !InThisAvatar(driver.Slot))
                continue;
            if (IsGrownProxy(driver, grownName))
                grown ??= driver;
            // lowest priority, then first in the tree, same pick the equip pairing puts in the socket
            else if (Adoptable(driver, rig) && (authored == null || driver.EquipPriority < authored.EquipPriority))
                authored = driver;
        }

        var keep = current != null && !IsGrownProxy(current, grownName) ? current : authored ?? current ?? grown;
        DropGrownProxies(drivers, node, grownName, keep);

        if (keep != null)
        {
            poseNode.Target = keep;
            proxy.Target = keep.Slot;
        }
        else
        {
            if (proxy.Target == null || proxy.Target.IsDestroyed)
                proxy.Target = Slot.AddSlot(grownName);
            poseNode.Target = proxy.Target.GetComponent<AvatarPoseDriver>() ?? proxy.Target.AttachComponent<AvatarPoseDriver>();
        }

        if (poseNode.Target.Node.Value != node)
            poseNode.Target.Node.Value = node;
        return poseNode.Target;
    }

    // a driver on a bone pins it to the device and the solver cant pose it
    // rig may list proxies as View and controller entries, those arent bones
    private bool Adoptable(AvatarPoseDriver driver, HumanoidRig? rig)
    {
        if (!driver.Enabled.Value || driver.HeldElsewhere || (rig != null && rig.GetBoneType(driver.Slot) > BodyNode.RightController))
            return false;
        for (var at = driver.Slot; at != null && !ReferenceEquals(at, Slot); at = at.Parent)
        {
            if (!at.ActiveSelf.Value)
                return false;
        }
        return true;
    }

    // grown proxy, under the avatar root, named for the part, no Target child
    private bool IsGrownProxy(AvatarPoseDriver driver, string grownName)
    {
        var slot = driver.Slot;
        return slot != null && ReferenceEquals(slot.Parent, Slot) && slot.SlotName.Value == grownName
               && slot.FindChild("Target", recursive: false) == null;
    }

    // under this avatar, not inside a nested avatar it carries
    private bool InThisAvatar(Slot slot)
    {
        for (var at = slot; at != null; at = at.Parent)
        {
            if (ReferenceEquals(at, Slot))
                return true;
            if (at.GetComponent<AvatarForm>() != null)
                return false;
        }
        return false;
    }

    private void DropGrownProxies(List<AvatarPoseDriver> drivers, BodyNode node, string grownName, AvatarPoseDriver? keep)
    {
        foreach (var driver in drivers)
        {
            if (ReferenceEquals(driver, keep) || driver.IsDestroyed || driver.Node.Value != node || !IsGrownProxy(driver, grownName))
                continue;
            if (driver.CurrentSocket is { IsDestroyed: false })
                continue;
            var slot = driver.Slot;
            if (!MayDestroyHere(slot) || !InThisAvatar(slot))
                continue;
            try
            {
                if (slot.ChildCount == 0 && slot.Components.Count == 1)
                    slot.Destroy();
                else
                    driver.Destroy();
            }
            catch (UnauthorizedAccessException)
            {
            }
        }
    }

    // null for a part the solver doesn't read
    internal AvatarPoseDriver? PoseDriverFor(BodyNode node) => node switch
    {
        BodyNode.Head => _headNode.Target,
        BodyNode.Hips => _pelvisNode.Target,
        BodyNode.Chest => _chestNode.Target,
        BodyNode.LeftHand => _leftHandNode.Target,
        BodyNode.RightHand => _rightHandNode.Target,
        BodyNode.LeftLowerArm => _leftElbowNode.Target,
        BodyNode.RightLowerArm => _rightElbowNode.Target,
        BodyNode.LeftFoot => _leftFootNode.Target,
        BodyNode.RightFoot => _rightFootNode.Target,
        BodyNode.LeftLowerLeg => _leftKneeNode.Target,
        BodyNode.RightLowerLeg => _rightKneeNode.Target,
        _ => null,
    };

    private static void EquipPoseNodeToBodySlot(Slot bodySlot, AvatarPoseDriver poseNode)
    {
        if (bodySlot == null || poseNode == null)
            return;

        var avatarSlot = bodySlot.GetComponent<AvatarSocket>();
        if (avatarSlot == null)
            avatarSlot = bodySlot.GetComponent<TrackedDeviceDriver>()?.Socket.Target;
        if (avatarSlot == null)
            avatarSlot = OwnParts.Component<AvatarSocket>(bodySlot);

        if (avatarSlot == null)
        {
            LumoraLogger.Warn($"AvatarIK: No AvatarSocket found for body slot '{bodySlot.SlotName.Value}'");
            return;
        }

        var unequippedObjects = new HashSet<IAvatarEquippable>();
        if (!avatarSlot.PreEquip(poseNode, unequippedObjects))
        {
            LumoraLogger.Warn($"AvatarIK: Failed to prepare {poseNode.Node.Value} for '{bodySlot.SlotName.Value}'");
            return;
        }

        avatarSlot.Equip(poseNode);
        LumoraLogger.Debug($"AvatarIK: Equipped {poseNode.Node.Value} pose node -> '{bodySlot.SlotName.Value}'");
    }

    // calibration comes straight from AvatarReferencePoint components in the avatar tree that the creator flow
    // places, no metadata sidecar
    private void RecomputeReferenceOffsets()
    {
        _upright.Enter(UserRoot.Target?.Slot);
        try
        {
            MeasureReferenceOffsets();
        }
        finally
        {
            _upright.Leave();
        }
    }

    private void MeasureReferenceOffsets()
    {
        _viewOffset = default;
        _leftHandOffset = default;
        _rightHandOffset = default;
        _referenceScale = MathF.Abs(Slot.GlobalScale.x);

        var rig = Rig.Target;
        if (rig == null)
            return;

        var states = CaptureBoneLocalState(rig);
        bool restorePose = ResetBonesForMeasure();
        if (!restorePose && BindInTPose.Value)
        {
            rig.MakeTPose();
            restorePose = true;
        }

        try
        {
            // the upgrade moves synced markers, only where the avatar is set up. everyone else measures what arrives
            if (MayWriteAvatar())
                AvatarCalibration.UpgradeLegacyHandReferences(Slot, rig);
            Slot? view = null, leftHand = null, rightHand = null, leftFoot = null, rightFoot = null;
            foreach (var point in OwnParts.Components<AvatarReferencePoint>(Slot))
            {
                switch (point.Kind.Value)
                {
                    case AvatarReferenceKind.View: view ??= point.Slot; break;
                    case AvatarReferenceKind.LeftHandGrip: leftHand ??= point.Slot; break;
                    case AvatarReferenceKind.RightHandGrip: rightHand ??= point.Slot; break;
                    case AvatarReferenceKind.LeftFoot: leftFoot ??= point.Slot; break;
                    case AvatarReferenceKind.RightFoot: rightFoot ??= point.Slot; break;
                }
            }

            if (view != null && !view.IsDestroyed)
                TryComputeReferenceOffset(rig.TryGetBone(BodyNode.Head), view, ref _viewOffset);
            else
                TryComputeReferenceOffset(rig.TryGetBone(BodyNode.Head), AvatarCalibration.ComputeView(Slot, rig), ref _viewOffset);
            NoteViewReference(view, rig.TryGetBone(BodyNode.Head));
            if (leftHand != null && !leftHand.IsDestroyed)
                TryComputeReferenceOffset(rig.TryGetBone(BodyNode.LeftHand), leftHand, ref _leftHandOffset);
            else
                TryComputeReferenceOffset(rig.TryGetBone(BodyNode.LeftHand), AvatarCalibration.ComputeHandGrip(Slot, rig, false), ref _leftHandOffset);
            if (rightHand != null && !rightHand.IsDestroyed)
                TryComputeReferenceOffset(rig.TryGetBone(BodyNode.RightHand), rightHand, ref _rightHandOffset);
            else
                TryComputeReferenceOffset(rig.TryGetBone(BodyNode.RightHand), AvatarCalibration.ComputeHandGrip(Slot, rig, true), ref _rightHandOffset);

            MeasureAvatarHeight(rig, view, leftFoot, rightFoot);
        }
        finally
        {
            if (restorePose)
            {
                using (World?.DataModelPermissions?.EnterSystemBypass())
                    RestoreBoneLocalState(states);
            }
        }
    }

    // height from the setup references in avatar-local space, never the live solved skeleton
    // crouch/IK/floor pin output feeding back into AvatarHeight oscillates the scale and a mis-measured avatar
    // fucking explodes in size -xlinka
    private void MeasureAvatarHeight(HumanoidRig rig, Slot? view, Slot? leftFoot, Slot? rightFoot)
    {
        if (Slot == null || Slot.IsDestroyed)
            return;

        if (!TryMeasureFromReferences(rig, view, leftFoot, rightFoot, out float measured))
            measured = MeasureFromDefaultBonePose(rig);

        if (!float.IsFinite(measured) || measured <= 0.01f)
            return;

        if (System.Math.Abs(measured - AvatarHeight.Value) > 0.001f && MayWriteAvatar())
        {
            AvatarHeight.Value = measured;
            _lastRescaleHeight = -1f; // force MaybeRescaleAvatar to re-apply with the real measurement
            _lastRescaleCompensation = -1f;
        }
    }

    private void LogEveryBone(HumanoidRig rig)
    {
        LumoraLogger.Debug($"AvatarIK[bones] '{Slot.SlotName.Value}' scale={Slot.GlobalScale.x:F3} - positions AVATAR-LOCAL, rot = local euler degrees");

        foreach (var node in AllBodyNodes)
        {
            var bone = rig.TryGetBone(node);
            if (bone == null || bone.IsDestroyed)
                continue;

            var localPos = Slot.GlobalPointToLocal(bone.GlobalPosition);
            var euler = bone.LocalRotation.Value.ToEuler() * (180f / MathF.PI);

            var child = NextInChain(rig, node);
            string axis = "(  end  )";
            if (child != null && !child.IsDestroyed)
            {
                var d = Slot.GlobalPointToLocal(child.GlobalPosition) - localPos;
                if (d.LengthSquared > 1e-10f)
                {
                    d = d.Normalized;
                    axis = $"({d.x,6:F2},{d.y,6:F2},{d.z,6:F2})";
                }
            }

            LumoraLogger.Debug(
                $"AvatarIK[bones]  {node,-30} {bone.SlotName.Value,-22} "
                + $"pos=({localPos.x,7:F3},{localPos.y,7:F3},{localPos.z,7:F3}) "
                + $"axis={axis} rot=({euler.x,7:F1},{euler.y,7:F1},{euler.z,7:F1})");
        }
    }

    // next bone down this bone's own chain, so the axis means the same for spine, limb and finger segments
    private static Slot? NextInChain(HumanoidRig rig, BodyNode node)
    {
        BodyNode next = node switch
        {
            BodyNode.Hips => BodyNode.Spine,
            BodyNode.Spine => BodyNode.Chest,
            BodyNode.Chest => BodyNode.Neck,
            BodyNode.Neck => BodyNode.Head,
            BodyNode.LeftShoulder => BodyNode.LeftUpperArm,
            BodyNode.LeftUpperArm => BodyNode.LeftLowerArm,
            BodyNode.LeftLowerArm => BodyNode.LeftHand,
            BodyNode.RightShoulder => BodyNode.RightUpperArm,
            BodyNode.RightUpperArm => BodyNode.RightLowerArm,
            BodyNode.RightLowerArm => BodyNode.RightHand,
            BodyNode.LeftUpperLeg => BodyNode.LeftLowerLeg,
            BodyNode.LeftLowerLeg => BodyNode.LeftFoot,
            BodyNode.LeftFoot => BodyNode.LeftToes,
            BodyNode.RightUpperLeg => BodyNode.RightLowerLeg,
            BodyNode.RightLowerLeg => BodyNode.RightFoot,
            BodyNode.RightFoot => BodyNode.RightToes,
            _ => BodyNode.NONE,
        };

        // finger segments are contiguous in the enum (metacarpal -> proximal -> intermediate -> distal -> tip), next
        // segment = next value
        if (next == BodyNode.NONE && node.IsFinger())
        {
            var candidate = node + 1;
            if (candidate.IsFinger() && candidate.GetFingerSegmentType() > node.GetFingerSegmentType())
                next = candidate;
        }

        return next == BodyNode.NONE ? null : rig.TryGetBone(next);
    }

    private static readonly BodyNode[] AllBodyNodes = BuildBodyNodeOrder();

    private static BodyNode[] BuildBodyNodeOrder()
    {
        var all = (BodyNode[])System.Enum.GetValues(typeof(BodyNode));
        var ordered = new List<BodyNode>(all.Length);
        foreach (var node in all)
        {
            // skip the enum's markers and aliases, not real joints
            if (node <= BodyNode.NONE || node >= BodyNode.END)
                continue;
            if (!ordered.Contains(node))
                ordered.Add(node);
        }
        return ordered.ToArray();
    }

    private float FirstBoneLocalY(HumanoidRig rig, BodyNode node)
    {
        var bone = rig.TryGetBone(node);
        return bone != null && !bone.IsDestroyed ? Slot.GlobalPointToLocal(bone.GlobalPosition).y : float.NaN;
    }

    // lowest foot/toe bone, avatar-local. sits a bit above the sole, still a far smaller error than measuring from the hips
    private bool TryFootBoneY(HumanoidRig rig, out float y)
    {
        y = 0f;
        bool found = false;
        foreach (var node in FloorBones)
        {
            var bone = rig.TryGetBone(node);
            if (bone == null || bone.IsDestroyed)
                continue;

            float boneY = Slot.GlobalPointToLocal(bone.GlobalPosition).y;
            if (!found || boneY < y)
                y = boneY;
            found = true;
        }
        return found;
    }

    private static readonly BodyNode[] FloorBones =
    {
        BodyNode.LeftToes, BodyNode.RightToes, BodyNode.LeftFoot, BodyNode.RightFoot,
    };

    private bool TryMeasureFromReferences(HumanoidRig rig, Slot? view, Slot? leftFoot, Slot? rightFoot, out float measured)
    {
        measured = 0f;
        // no marker, use where the view would go
        // the head bone sits below the eyes, measure from it and the avatar comes out a heads width too big standing
        // on bent knees -xlinka
        float viewY;
        if (view != null && !view.IsDestroyed)
        {
            viewY = Slot.GlobalPointToLocal(view.GlobalPosition).y;
        }
        else
        {
            var computed = AvatarCalibration.ComputeView(Slot, rig);
            if (!computed.Valid)
                return false;
            viewY = computed.LocalPosition.y;
        }
        bool hasBase = false;
        float baseY = 0f;

        var rootBone = Skeleton.Target?.RootBone.Target;
        if (rootBone != null && !rootBone.IsDestroyed)
        {
            baseY = Slot.GlobalPointToLocal(rootBone.GlobalPosition).y;
            hasBase = true;
        }

        if (TryFootReferenceY(leftFoot, rightFoot, out float footY))
        {
            if (!hasBase || baseY > footY + 0.25f)
                baseY = footY;
            hasBase = true;
        }
        else if (TryFootBoneY(rig, out float boneFootY) && (!hasBase || baseY > boneFootY + 0.25f))
        {
            // package skeletons root at the hips so a root-bone base gives torso height and the rescale inflates the
            // body
            // foot references need feet calibration, foot bones are always there -xlinka
            baseY = boneFootY;
            hasBase = true;
        }

        // once the solver has felt the skin under the feet, the eyes are measured from the floor it stands the
        // avatar on. from the lowest joint every avatar came out the height of the skin under its toes taller than
        // its wearer, and the knees bent to bring the eyes down onto the headset - xlinka
        _heightOnSole = _solver.IsReady && _solver.SolesMeasured;
        if (_heightOnSole && TrySoleY(rig, out float soleY))
        {
            baseY = soleY;
            hasBase = true;
        }

        if (!hasBase)
        {
            var hips = rig.TryGetBone(BodyNode.Hips);
            if (hips != null && !hips.IsDestroyed)
            {
                baseY = Slot.GlobalPointToLocal(hips.GlobalPosition).y;
                hasBase = true;
            }
        }

        if (!hasBase)
            return false;

        measured = viewY - baseY;
        return measured > 0.01f;
    }

    // the solvers floor at rest, avatar local: its lowest foot joint less the skin it found under the feet - xlinka
    private bool TrySoleY(HumanoidRig rig, out float y)
    {
        y = 0f;
        Slot? lowest = null;
        foreach (var node in FloorBones)
        {
            var bone = rig.TryGetBone(node);
            if (bone == null || bone.IsDestroyed)
                continue;
            if (lowest == null || bone.GlobalPosition.y < lowest.GlobalPosition.y)
                lowest = bone;
        }
        if (lowest == null)
            return false;
        float drop = _solver.SoleDrop;
        if (!float.IsFinite(drop) || drop < 0f)
            return false;
        var sole = lowest.GlobalPosition;
        sole.y -= drop;
        y = Slot.GlobalPointToLocal(sole).y;
        return float.IsFinite(y);
    }

    // the eyes were last measured from the solvers floor, see TryMeasureFromReferences
    private bool _heightOnSole;

    private bool TryFootReferenceY(Slot? leftFoot, Slot? rightFoot, out float footY)
    {
        footY = 0f;
        bool has = false;
        if (leftFoot != null && !leftFoot.IsDestroyed)
        {
            footY = Slot.GlobalPointToLocal(leftFoot.GlobalPosition).y;
            has = true;
        }
        if (rightFoot != null && !rightFoot.IsDestroyed)
        {
            float y = Slot.GlobalPointToLocal(rightFoot.GlobalPosition).y;
            footY = has ? System.Math.Min(footY, y) : y;
            has = true;
        }
        return has;
    }

    private float MeasureFromDefaultBonePose(HumanoidRig rig)
    {
        var states = CaptureBoneLocalState(rig);
        if (!ResetBonesForMeasure() && BindInTPose.Value)
            rig.MakeTPose();

        float measured = 0f;
        try
        {
            var head = rig.TryGetBone(BodyNode.Head) ?? rig.TryGetBone(BodyNode.Neck);
            if (head == null || head.IsDestroyed)
                return 0f;

            var lFoot = rig.TryGetBone(BodyNode.LeftFoot);
            var rFoot = rig.TryGetBone(BodyNode.RightFoot);
            float footY;
            bool hasFoot = false;
            if (lFoot != null && !lFoot.IsDestroyed)
            {
                footY = Slot.GlobalPointToLocal(lFoot.GlobalPosition).y;
                hasFoot = true;
            }
            else
            {
                footY = 0f;
            }
            if (rFoot != null && !rFoot.IsDestroyed)
            {
                float y = Slot.GlobalPointToLocal(rFoot.GlobalPosition).y;
                footY = hasFoot ? System.Math.Min(footY, y) : y;
                hasFoot = true;
            }
            if (!hasFoot)
                footY = 0f;

            measured = Slot.GlobalPointToLocal(head.GlobalPosition).y - footY;
        }
        finally
        {
            using (World?.DataModelPermissions?.EnterSystemBypass())
                RestoreBoneLocalState(states);
        }

        return measured;
    }

    private struct BoneLocalState
    {
        public Slot Bone;
        public float3 LocalPosition;
        public floatQ LocalRotation;
    }

    private List<BoneLocalState> CaptureBoneLocalState(HumanoidRig rig)
    {
        var states = new List<BoneLocalState>();
        var seen = new HashSet<Slot>();
        var skeleton = Skeleton.Target;
        if (skeleton != null)
        {
            for (int i = 0; i < skeleton.BoneSlots.Count; i++)
                AddBoneState(skeleton.BoneSlots[i], states, seen);
        }
        foreach (var entry in rig.Bones)
            AddBoneState(entry.Value.Target, states, seen);
        return states;
    }

    private static void AddBoneState(Slot? bone, List<BoneLocalState> states, HashSet<Slot> seen)
    {
        if (bone == null || bone.IsDestroyed || !seen.Add(bone))
            return;
        states.Add(new BoneLocalState
        {
            Bone = bone,
            LocalPosition = bone.LocalPosition.Value,
            LocalRotation = bone.LocalRotation.Value,
        });
    }

    private static void RestoreBoneLocalState(List<BoneLocalState> states)
    {
        for (int i = 0; i < states.Count; i++)
        {
            var state = states[i];
            if (state.Bone == null || state.Bone.IsDestroyed)
                continue;
            state.Bone.LocalPosition.SetValueSilently(state.LocalPosition, change: true);
            state.Bone.LocalRotation.SetValueSilently(state.LocalRotation, change: true);
        }
    }

    private void FollowReferenceScale()
    {
        if (_referenceScale <= 1e-6f || Slot == null || Slot.IsDestroyed)
            return;
        float scale = MathF.Abs(Slot.GlobalScale.x);
        if (scale <= 1e-6f || !float.IsFinite(scale) || MathF.Abs(scale - _referenceScale) <= _referenceScale * 1e-4f)
            return;
        float ratio = scale / _referenceScale;
        _viewOffset.LocalPosition *= ratio;
        _leftHandOffset.LocalPosition *= ratio;
        _rightHandOffset.LocalPosition *= ratio;
        _referenceScale = scale;
    }

    // eye position follows the view reference while worn, marker, gizmo or inspector edits move the head under the
    // view at once on every peer, no re-equip
    // bones are posed by then so the head rest pose is cached from the measuring pass, not read back -xlinka
    private Slot? _viewReference;
    private float3 _viewSeenPosition;
    private floatQ _viewSeenRotation = floatQ.Identity;
    private float3 _headRestPosition;
    private floatQ _headRestRotation = floatQ.Identity;

    private void NoteViewReference(Slot? view, Slot? head)
    {
        _viewReference = null;
        if (view == null || view.IsDestroyed || head == null || head.IsDestroyed || Slot == null)
            return;
        _viewReference = view;
        _viewSeenPosition = view.LocalPosition.Value;
        _viewSeenRotation = view.LocalRotation.Value;
        _headRestPosition = Slot.GlobalPointToLocal(head.GlobalPosition);
        _headRestRotation = Slot.GlobalRotationToLocal(head.GlobalRotation);
    }

    public bool TryGetEyePoint(out float3 point)
    {
        point = default;
        var head = Rig.Target?.TryGetBone(BodyNode.Head);
        if (!_viewOffset.Valid || UserRoot.Target == null || head == null || head.IsDestroyed)
            return false;
        point = head.GlobalPosition + head.GlobalRotation * _viewOffset.LocalPosition;
        return true;
    }

    // offset of the tracked grip from the wrist bone, HandTargetFor takes it off again
    internal bool TryGetHandOffset(bool right, out float3 position, out floatQ rotation)
    {
        var offset = right ? _rightHandOffset : _leftHandOffset;
        position = offset.Valid ? offset.LocalPosition : float3.Zero;
        rotation = offset.Valid ? offset.LocalRotation : floatQ.Identity;
        return offset.Valid;
    }

    internal bool TryGetHandGripPoint(bool right, out float3 point)
    {
        point = default;
        var offset = right ? _rightHandOffset : _leftHandOffset;
        var hand = Rig.Target?.TryGetBone(right ? BodyNode.RightHand : BodyNode.LeftHand);
        if (!offset.Valid || UserRoot.Target == null || hand == null || hand.IsDestroyed)
            return false;
        point = hand.GlobalPosition + hand.GlobalRotation * offset.LocalPosition;
        return true;
    }

    private void FollowViewReference()
    {
        var view = _viewReference;
        if (view == null || view.IsDestroyed || !_viewOffset.Valid)
            return;
        float3 position = view.LocalPosition.Value;
        floatQ rotation = view.LocalRotation.Value;
        if (float3.DistanceSquared(position, _viewSeenPosition) < 1e-12f
            && MathF.Abs(floatQ.Dot(rotation, _viewSeenRotation)) > 1f - 1e-7f)
            return;
        _viewSeenPosition = position;
        _viewSeenRotation = rotation;
        floatQ inverse = _headRestRotation.Inverse;
        _viewOffset.LocalPosition = inverse * ((Slot.GlobalPointToLocal(view.GlobalPosition) - _headRestPosition) * _referenceScale);
        _viewOffset.LocalRotation = inverse * Slot.GlobalRotationToLocal(view.GlobalRotation);
    }

    private static void TryComputeReferenceOffset(Slot bone, Slot reference, ref ReferenceOffset offset)
    {
        offset = default;
        if (bone == null || reference == null || bone.IsDestroyed || reference.IsDestroyed)
            return;

        TryComputeReferenceOffset(bone, reference.GlobalPosition, reference.GlobalRotation, ref offset);
    }

    private void TryComputeReferenceOffset(Slot bone, in AvatarCalibration.RefPose reference, ref ReferenceOffset offset)
    {
        offset = default;
        if (!reference.Valid || Slot == null || Slot.IsDestroyed)
            return;

        TryComputeReferenceOffset(
            bone,
            Slot.LocalPointToGlobal(reference.LocalPosition),
            Slot.LocalRotationToGlobal(reference.LocalRotation),
            ref offset);
    }

    private static void TryComputeReferenceOffset(Slot bone, in float3 referencePosition, in floatQ referenceRotation, ref ReferenceOffset offset)
    {
        offset = default;
        if (bone == null || bone.IsDestroyed)
            return;

        var boneRotation = bone.GlobalRotation;
        offset.LocalPosition = boneRotation.Inverse * (referencePosition - bone.GlobalPosition);
        offset.LocalRotation = boneRotation.Inverse * referenceRotation;
        offset.Valid = true;
    }

    // every peer derives this from the replicated head and root, writes stay local, broadcasting is just churn
    private void UpdateProceduralFeet()
    {
        var root = UserRoot.Target?.Slot;
        var headSlot = _headProxy.Target;
        if (root == null || headSlot == null)
            return;
        float dt = _solveDelta;
        if (dt <= 0f)
            return;
        _grounding.Update(UserRoot.Target, dt, _upright);

        float scale = MathF.Max(MathF.Abs(Slot.GlobalScale.x), 1e-5f) / _gaitCaptureScale;
        float legLength = MathF.Max(GaitLegLength(scale) * scale, 0.05f);
        float3 body = root.GlobalPosition;
        float3 rootPlanar = new float3(body.x, 0f, body.z);

        var input = Engine.Current?.InputInterface;
        var head = ResolveHeadTarget(root, input);
        float3 forward = UpdateBodyForwardReference(in head, ComputeBodyForward(root, headSlot));

        // root jumped on a teleport or world move, carry the feet along or the gait steps across the gap -xlinka
        float3 rootDelta = _grounding.RootDelta;
        rootDelta.y = 0f;
        if (FollowUserSize(root))
            rootDelta = float3.Zero;
        bool teleported = rootDelta.Length > legLength * TeleportDistance;
        if (teleported)
            _gait.Carry(rootDelta);

        // crouch amount = head drop below standing height / half that height
        // small dead zone so an avatar a touch taller than its wearer doesn't read as squatting -xlinka
        // rest head height is over the lowest foot joint, the floor is the skin under it - xlinka
        float restHead = _solver.IsReady ? _solver.RestHeadHeight + _solver.SoleDrop : 0f;
        if (head.Valid && restHead > 1e-3f)
        {
            float floor = _hasProceduralGroundY ? _proceduralGroundY : body.y;
            float drop = restHead - (head.Position.y - floor);
            float crouchTarget = System.Math.Clamp((drop - restHead * 0.06f) / (restHead * 0.44f), 0f, 1f);
            _crouch += (crouchTarget - _crouch) * (1f - MathF.Exp(-dt * 8f));
        }
        _gait.Crouch = _crouch;
        _gait.HeldFootReach = WornInHeadset() ? _solver.HeldFootReach : 0f;
        UpdateSideCrouchBack(in head, forward, scale, dt);

        ApplyGaitStance();
        PushGaitParameters(scale);

        float3 anchorVelocity = UpdateGaitAnchor(rootPlanar, in head, teleported, dt, out float3 bodyPlanar);

        bool leftTracked = _feetDriven;
        bool rightTracked = _feetDriven;

        if (_grounding.Grounded && _grounding.WasGrounded)
            _gait.Update(bodyPlanar, forward, teleported ? float3.Zero : rootDelta / dt + anchorVelocity, dt);
        else
            _gait.Glide(bodyPlanar, forward, dt);

        float conformScale = MathF.Max(UserRoot.Target!.GlobalScale, 0.01f);
        ResolveFootPose(_gait.Left, body.y, conformScale, _solver.LeftFootGroundClearance, scale, _solver.FootPitchShare(true),
            out _leftFootPlant, out _leftFootRot, out float leftGroundY);
        ResolveFootPose(_gait.Right, body.y, conformScale, _solver.RightFootGroundClearance, scale, _solver.FootPitchShare(false),
            out _rightFootPlant, out _rightFootRot, out float rightGroundY);

        _hasLeftPlant = !leftTracked || _feetDriveWeight < 1f;
        _hasRightPlant = !rightTracked || _feetDriveWeight < 1f;
        bool shared = TakeSharedFeet(_hasLeftPlant && _hasRightPlant, out float sharedLeftLift, out float sharedRightLift);
        _leftStepLift = leftTracked ? 0f : shared ? sharedLeftLift : _gait.Left.StepLift;
        _rightStepLift = rightTracked ? 0f : shared ? sharedRightLift : _gait.Right.StepLift;
        _hasProceduralGroundY = !leftTracked || !rightTracked;
        _proceduralGroundY = leftTracked ? rightGroundY
            : rightTracked ? leftGroundY
            : (leftGroundY + rightGroundY) * 0.5f;

        // on touchdown both feet land at the body's incoming speed
        bool touchedDown = _grounding.Grounded && !_grounding.WasGrounded;
        float fallSpeed = touchedDown ? _grounding.RootDelta.Length / dt : 0f;
        bool leftStepped = shared ? _sharedLeftUp && sharedLeftLift <= 0f : _leftLanded;
        bool rightStepped = shared ? _sharedRightUp && sharedRightLift <= 0f : _rightLanded;
        _sharedLeftUp = shared && sharedLeftLift > 0f;
        _sharedRightUp = shared && sharedRightLift > 0f;
        // a shared plant is the ankle, the step sounds where the sole under it touches down
        TellFootstep(Chirality.Left, shared ? _leftFootPlant - _leftFootRot * new float3(0f, _solver.LeftFootGroundClearance, 0f)
            : _gait.Left.Position, leftGroundY, _leftFootRot, leftTracked, leftStepped, touchedDown, fallSpeed);
        TellFootstep(Chirality.Right, shared ? _rightFootPlant - _rightFootRot * new float3(0f, _solver.RightFootGroundClearance, 0f)
            : _gait.Right.Position, rightGroundY, _rightFootRot, rightTracked, rightStepped, touchedDown, fallSpeed);
        _leftLanded = _rightLanded = false;

        if (_hasLeftPlant && WritesFootProxies && _leftFootProxy.Target != null && !_leftFootProxy.Target.IsDestroyed)
            WriteFoot(_leftFootProxy.Target, _leftFootPlant);
        if (_hasRightPlant && WritesFootProxies && _rightFootProxy.Target != null && !_rightFootProxy.Target.IsDestroyed)
            WriteFoot(_rightFootProxy.Target, _rightFootPlant);

        float speed = _gait.BodySpeed;

        // BODY MOTION IN THE BODY FRAME
        // from where the body was, not the gaits smoothed number, the arm simulation is pushed by the difference
        float3 here = Slot.GlobalPosition;
        if (_hasLastBodyPosition && dt > 1e-5f && !teleported)
        {
            float3 worldVelocity = (here - _lastBodyPosition) / dt;
            float3 right = float3.Cross(forward, float3.Up);
            var local = new float3(
                float3.Dot(worldVelocity, right.LengthSquared > 1e-8f ? right.Normalized : float3.Right),
                worldVelocity.y,
                float3.Dot(worldVelocity, forward));
            // smoothed, or one stuttered frame throws the arms
            float3 previous = _bodyVelocityLocal;
            float k = 1f - MathF.Exp(-dt * 12f);
            _bodyVelocityLocal += (local - _bodyVelocityLocal) * k;
            float3 accel = (_bodyVelocityLocal - previous) / dt;
            float magnitude = accel.Length;
            if (magnitude > MaxArmAcceleration)
                accel *= MaxArmAcceleration / magnitude;
            _bodyAccelLocal += (accel - _bodyAccelLocal) * (1f - MathF.Exp(-dt * 10f));
        }
        else
        {
            _bodyAccelLocal = float3.Zero;
        }
        _lastBodyPosition = here;
        _hasLastBodyPosition = true;

        _runBlend += (_gait.BodyRunBlend - _runBlend) * (1f - MathF.Exp(-dt * 6f));

        // airborne, hands stop swinging and drift, eased so a hop doesnt snap
        float airTarget = _grounding.Grounded ? 0f : 1f;
        _airBlend += (airTarget - _airBlend) * (1f - MathF.Exp(-dt * (airTarget > _airBlend ? 7f : 4f)));

        float idleTarget = _gait.IsStandingStill && _grounding.Grounded ? 1f : 0f;
        _idleWeight += (idleTarget - _idleWeight) * (1f - MathF.Exp(-dt * (idleTarget > _idleWeight ? 1.2f : 8f)));
        float swingTarget = _grounding.Grounded ? System.Math.Clamp((speed / scale - 0.1f) / 0.5f, 0f, 1f) : 0f;
        _armSwingWeight += (swingTarget - _armSwingWeight) * (1f - MathF.Exp(-dt * 6f));
        UpdateStrideBody(bodyPlanar, forward, scale, dt, shared ? _leftFootPlant : _gait.Left.Position,
            shared ? _rightFootPlant : _gait.Right.Position,
            shared ? sharedLeftLift - sharedRightLift : _gait.Left.StepLift - _gait.Right.StepLift);

        float3 centre = bodyPlanar - forward * (_gaitBackOffset * scale);
        UpdateBodySettle(_leftFootPlant, !leftTracked && _grounding.Grounded,
            _rightFootPlant, !rightTracked && _grounding.Grounded, centre, dt);
        // hips sit a little below standing on a walk, lower on a run with bent knees
        // the bob within the stride comes from leg reach in the solver
        // the target jumps whenever a foot plants so it gets the same critically-damped follow as the settle -xlinka
        float carriage = (_solver.IsReady ? _solver.RestStandHeight : legLength)
            * (0.012f + 0.03f * _runBlend) * _armSwingWeight;
        float bobTarget = -carriage - MathF.Min(BodyBob.Value * scale, legLength * 0.012f)
            * MathF.Max(_leftStepLift, _rightStepLift);
        float bob = _bob = SmoothDamp(_bob, bobTarget, ref _bobVelocity,
            MathF.Max(BodySettleSmoothTime.Value, 1e-3f), dt);
        float3 side = float3.Cross(forward, float3.Up);
        side = side.LengthSquared > 1e-8f ? side.Normalized : float3.Right;
        _locomotionOffset = new float3(_bodySettleXZ.x, bob - _runDip, _bodySettleXZ.z) + side * _sway;
    }

    private const float MaxArmAcceleration = 12f;   // m/s^2

    private float _gaitUserSize;

    // scaling about the feet moves the root metres a frame, read as a walk that strides the feet right off and theyre
    // the next frames pivot -xlinka
    private bool FollowUserSize(Slot root)
    {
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
        _gaitAnchorOffset *= ratio;
        _gaitAnchorRope *= ratio;
        _lastBodyPosition = to + (_lastBodyPosition - from) * ratio;
        _bodyVelocityLocal *= ratio;
        _bodySettleXZ *= ratio;
        _bodySettleVel *= ratio;
        _bob *= ratio;
        _bobVelocity *= ratio;
        _sway *= ratio;
        _swayVelocity *= ratio;
        _runDip *= ratio;
        _runDipVelocity *= ratio;
        return true;
    }

    // THE UPPER BODY READS THE STRIDE OFF THE FEET
    // _legDrive = +1 left foot a full step ahead of the right, -1 the other way round -xlinka
    private void UpdateStrideBody(float3 bodyPlanar, float3 forward, float scale, float dt, float3 leftFoot, float3 rightFoot,
        float list)
    {
        float step = MathF.Max(_gait.StepLength, 0.05f * scale);
        float left = float3.Dot(leftFoot - bodyPlanar, forward);
        float right = float3.Dot(rightFoot - bodyPlanar, forward);
        _legDrive = System.Math.Clamp((left - right) / step, -1f, 1f);

        float run = _runBlend;
        float pace = _gait.SmoothSpeed / MathF.Max(scale, 1e-4f);
        float walkAmplitude = 0.3f * MathF.Sqrt(System.Math.Clamp(pace / 1.4f, 0f, 1.6f));
        float runAmplitude = System.Math.Clamp(0.5f + 0.05f * (pace - 3f), 0.45f, 0.8f);
        _armAmplitude = (walkAmplitude + (runAmplitude - walkAmplitude) * run) * System.Math.Clamp(WalkArmSwing.Value, 0f, 2f);
        // arm frequency is 2.5x the stride rate, slower and it lags the legs and swings out of phase
        _armFrequency = MathF.Max(1.6f, _gait.SmoothSpeed / step * 0.5f * 2.5f);

        float moving = _armSwingWeight;
        _pelvisYaw = -_legDrive * (0.06f + 0.04f * run) * moving;
        _chestYaw = _legDrive * (0.09f + 0.07f * run) * moving;
        _pelvisRoll = -list * (0.07f - 0.03f * run) * (1f - 0.5f * _crouch) * moving;
        _headRoll = list * MathF.Max(HeadBobRoll.Value, 0f) * (MathF.PI / 180f) * moving;

        float leg = GaitLegLength(scale) * scale;
        float swayTarget = list * leg * (0.03f - 0.018f * run) * moving;
        _sway = SmoothDamp(_sway, swayTarget, ref _swayVelocity, 0.08f, dt);

        // run = body sinks onto the planted leg, lowest with the foot under it, highest in the air
        // a walk vaults over the leg, the solvers reach already does that
        float reach = MathF.Max(_gait.StepLength * 0.5f, 1e-3f);
        float sink = MathF.Max(Sink(_gait.Left), Sink(_gait.Right));
        // standing still the dip can only ease out as run and stride fade
        // both feet under the body reads as the deepest point of a stride, so a stop would sink the body a hand's
        // width instantly -xlinka
        float dipTarget = sink * run * moving * leg * RunSinkShare;
        if (_gait.IsStandingStill)
            dipTarget = MathF.Min(dipTarget, _runDip);
        _runDip = SmoothDamp(_runDip, dipTarget, ref _runDipVelocity, 0.04f, dt);

        float Sink(GaitFoot foot)
        {
            if (!foot.IsPlanted)
                return 0f;
            float u = System.Math.Clamp(float3.Dot(foot.Position - foot.RestPosition, forward) / reach, -1f, 1f);
            return 1f - u * u;
        }
    }

    private const float RunSinkShare = 0.025f;  // of leg length, how far a running body sinks onto its planted leg
    private float _runDip, _runDipVelocity;

    // stance centre the feet stay under and the walking velocity the gait strides against, see the GaitAnchor constants
    private float3 UpdateGaitAnchor(float3 rootPlanar, in FullBodyIKSolver.Target head, bool teleported, float dt,
        out float3 bodyPlanar)
    {
        float3 centre = float3.Zero;
        float total = 0f;
        if (head.Valid)
        {
            centre += new float3(head.Position.x, 0f, head.Position.z) * GaitAnchorHeadWeight;
            total += GaitAnchorHeadWeight;
        }
        AddHand(UserRoot.Target?.LeftHandSlot, IsFootTracked(_leftHandNode.Target, BodyNode.LeftHand));
        AddHand(UserRoot.Target?.RightHandSlot, IsFootTracked(_rightHandNode.Target, BodyNode.RightHand));
        float3 offset = total > 1e-4f ? centre / total - rootPlanar : float3.Zero;

        // a root turn rotates the stance offset with it
        // the view sits ahead of the pivot so a spin on the spot swings it in a circle that reads as walking, long
        // strides and the body a quarter turn behind the view -xlinka
        var rootSlot = UserRoot.Target?.Slot;
        float3 rootForward = rootSlot != null ? rootSlot.GlobalRotation * float3.Backward : _gaitAnchorRootForward;
        rootForward.y = 0f;
        if (rootForward.LengthSquared > 1e-8f)
        {
            rootForward = rootForward.Normalized;
            if (_gaitAnchorValid && !teleported && _gaitAnchorRootForward.LengthSquared > 1e-8f)
            {
                float yaw = MathF.Atan2(float3.Dot(float3.Cross(_gaitAnchorRootForward, rootForward), float3.Up),
                    System.Math.Clamp(float3.Dot(_gaitAnchorRootForward, rootForward), -1f, 1f));
                floatQ turn = floatQ.AxisAngleRad(float3.Up, yaw);
                _gaitAnchorOffset = turn * _gaitAnchorOffset;
                _gaitAnchorRope = turn * _gaitAnchorRope;
            }
            _gaitAnchorRootForward = rootForward;
        }

        if (!_gaitAnchorValid || teleported)
        {
            _gaitAnchorOffset = offset;
            _gaitAnchorRope = offset;
            _gaitAnchorValid = true;
        }
        else
        {
            _gaitAnchorOffset += (offset - _gaitAnchorOffset) * (1f - MathF.Exp(-GaitAnchorFollow * dt));
        }
        bodyPlanar = rootPlanar + _gaitAnchorOffset;

        float slack = MathF.Max(StepThreshold.Value, 0.01f) * MathF.Max(_gait.Parameters.Scale, 1e-4f) * GaitAnchorSlackRatio;
        float3 toAnchor = _gaitAnchorOffset - _gaitAnchorRope;
        float distance = toAnchor.Length;
        if (distance <= slack || dt <= 0f)
            return float3.Zero;
        float3 moved = toAnchor * ((distance - slack) / distance);
        _gaitAnchorRope += moved;
        return moved / dt;

        void AddHand(Slot? hand, bool tracked)
        {
            if (!tracked || hand == null || hand.IsDestroyed)
                return;
            var p = hand.GlobalPosition;
            centre += new float3(p.x, 0f, p.z) * GaitAnchorHandWeight;
            total += GaitAnchorHandWeight;
        }
    }

    private void PushGaitParameters(float scale)
    {
        var p = _gait.Parameters;
        p.ReferenceSpeed = MathF.Max(GaitReferenceSpeed.Value, 0.1f);
        p.AvoidanceRadius = MathF.Max(FootAvoidance.Value, 0f);
        p.MinOpposingProgress = System.Math.Clamp(MinOpposingProgress.Value, 0f, 1f);
        p.VelocityIncreaseSmoothTime = MathF.Max(SpeedRiseTime.Value, 1e-3f);
        p.VelocityDecreaseSmoothTime = MathF.Max(SpeedFallTime.Value, 1e-3f);
        p.FootTravelDistance = MathF.Max(StepLength.Value, 0.05f);
        p.FootSidewaysDistanceRatio = System.Math.Clamp(StrafeStepRatio.Value, 0.1f, 1f);
        p.FootBackwardsDistanceRatio = System.Math.Clamp(BackStepRatio.Value, 0.1f, 1f);
        p.FootMaxAngle = MathF.Max(StepAngleThreshold.Value, 1f);
        p.FootTurnInfluence = System.Math.Clamp(TurnInfluence.Value, 0f, 1f);
        p.FootStepUpHeight = MathF.Max(StepHeight.Value, 0f);
        p.FootStepDownHeight = MathF.Max(StepDownHeight.Value, 0f);
        p.FootStepUpPow = MathF.Max(StepUpCurve.Value, 0.05f);
        p.FootStepDownPow = MathF.Max(StepDownCurve.Value, 0.05f);
        p.StepUpVelocityMultiplier = MathF.Max(StepLiftOff.Value, 0f);
        p.StepUpVerticalRatio = System.Math.Clamp(StepLiftOffVertical.Value, 0f, 1f);
        p.MaxSwingTime = MathF.Max(StepDuration.Value, 0.1f);
        p.RestAllowance = MathF.Max(StepThreshold.Value, 0.01f);
        p.MaxSpeed = MathF.Max(MaxStepVelocity.Value, 0.5f);
        float leg = GaitLegLength(scale);
        p.MaxStepHeight = leg * 0.5f;
        p.LegLength = MathF.Max(leg, 0.1f);
        p.RunSpeed = MathF.Max(RunSpeed.Value, 0.5f);
        p.FootGroundAngle = System.Math.Clamp(FootGroundAngle.Value, 0f, 90f);
        p.FootGroundPow = System.Math.Clamp(FootGroundCurve.Value, 0.25f, 4f);
        p.FootStepUpAngularVelocityMultiplier = System.Math.Clamp(FootLiftAngularSpeed.Value, 0f, 1000f);
        p.FootStepDownAngle = System.Math.Clamp(FootStepDownAngle.Value, 0f, 60f);
        p.FootTiltMinAngle = System.Math.Clamp(FootTiltMinAngle.Value, -90f, 0f);
        p.FootTiltMaxAngle = System.Math.Clamp(FootTiltMaxAngle.Value, 0f, 180f);
        p.Scale = scale;
        _gait.Parameters = p;
    }

    private void OnGaitLanded(GaitFoot foot, bool left, float speed)
    {
        if (left)
            _leftLanded = true;
        else
            _rightLanded = true;
        _landedSpeed = speed;
    }

    private void TellFootstep(Chirality side, float3 planar, float groundY, floatQ rotation, bool tracked, bool stepped, bool touchedDown,
        float fallSpeed)
    {
        if (tracked || (!stepped && !touchedDown) || Footstep is not { } listeners)
            return;
        var step = new AvatarFootstep(side, _upright.PointOut(new float3(planar.x, groundY, planar.z)),
            _upright.RotationOut(rotation), touchedDown ? fallSpeed : _landedSpeed, touchedDown);
        try
        {
            listeners(this, step);
        }
        catch (Exception ex)
        {
            LumoraLogger.Error($"AvatarIK: a footstep listener threw: {ex.Message}");
        }
    }

    private void ResolveFootPose(GaitFoot foot, float bodyY, float conformScale, float clearance, float scale, float pitchShare,
        out float3 world, out floatQ rotation, out float groundY)
    {
        float3 planar = foot.Position;
        bool hit = TryGroundHeight(planar.x, planar.z, bodyY, out float probed, out float3 probedNormal);
        float conform = _grounding.Grounded && hit ? GroundConformance(probed - bodyY, conformScale) : 0f;
        groundY = bodyY + (probed - bodyY) * conform;
        float3 normal = BlendNormal(probedNormal, conform);

        floatQ flat = TiltOntoSurface(BuildFootRotation(foot.Facing), normal);
        rotation = flat;
        float3 right = rotation * float3.Right;
        if (MathF.Abs(foot.Pitch) * pitchShare > 1e-4f && right.LengthSquared > 1e-8f)
            rotation = (floatQ.AxisAngleRad(right.Normalized, -foot.Pitch * pitchShare * (MathF.PI / 180f)) * rotation).Normalized;

        float3 sole = new float3(planar.x, groundY + foot.ArcHeight, planar.z);
        float3 front = rotation * float3.Backward * (_footFrontDistance * scale);
        float3 back = rotation * float3.Forward * (_footBackDistance * scale);
        if (front.y < 0f)
            sole += flat * float3.Backward * (_footFrontDistance * scale) - front;
        else if (back.y < 0f)
            sole += flat * float3.Forward * (_footBackDistance * scale) - back;
        world = sole + rotation * new float3(0f, clearance, 0f);
    }

    // tilt the foot's up onto the surface normal, capped at 45 degrees so a bad probe can't fold it
    private static floatQ TiltOntoSurface(floatQ rotation, float3 normal)
    {
        if (normal.LengthSquared < 1e-8f)
            return rotation;
        float3 up = rotation * float3.Up;
        float3 limited = float3.LimitSwing(normal.Normalized, up, MathF.PI * 0.25f);
        if (float3.Dot(up, limited.Normalized) > 0.99999f)
            return rotation;
        return (FabrikSolver.FromToRotation(up, limited) * rotation).Normalized;
    }

    private void UpdateBodySettle(float3 leftPlant, bool hasLeft, float3 rightPlant, bool hasRight, float3 center, float dt)
    {
        float settle = System.Math.Clamp(BodySettle.Value, 0f, 1f);
        float smoothTime = MathF.Max(BodySettleSmoothTime.Value, 1e-3f);

        float3 rawTarget;
        if (!hasLeft || !hasRight || settle <= 1e-4f)
        {
            rawTarget = default;
        }
        else
        {
            // support foot = the planted one. on a tie the previous pick in _leftIsSupport stays so the bias doesnt
            // chatter frame to frame
            ElectSupportFoot();

            float3 mid = (leftPlant + rightPlant) * 0.5f;
            float bias = System.Math.Clamp(SupportLegBias.Value, 0f, 1f);
            float3 biased = float3.Lerp(mid, _leftIsSupport ? leftPlant : rightPlant, bias);

            float3 delta = biased - center;
            delta.y = 0f;
            rawTarget = delta * settle;

            // cap cosmetic weight shift near stance width so delayed feet cannot drag the body sideways - xlinka
            float cap = MathF.Max(0.15f, FootStanceWidth.Value * 1.5f) * (UserRoot.Target?.Slot?.GlobalScale.y ?? 1f);
            float mag = rawTarget.Length;
            if (mag > cap)
                rawTarget = rawTarget / mag * cap;
        }

        _bodySettleXZ = SmoothDamp(_bodySettleXZ, rawTarget, ref _bodySettleVel, smoothTime, dt);
        _bodySettleXZ.y = 0f;
    }

    private void ElectSupportFoot()
    {
        bool leftStepping = _gait.Left.IsTravelling;
        bool rightStepping = _gait.Right.IsTravelling;
        if (!leftStepping && rightStepping)
            _leftIsSupport = true;
        else if (!rightStepping && leftStepping)
            _leftIsSupport = false;
        // tie, both planted or both stepping, keep the previous support foot
    }

    // critically-damped SmoothDamp spring, velocity carries between calls so a target jump on a step doesn't pop -xlinka
    private static float SmoothDamp(float current, float target, ref float velocity, float smoothTime, float dt)
    {
        if (dt <= 1e-5f)
            return current;
        float omega = 2f / smoothTime;
        float x = omega * dt;
        float exp = 1f / (1f + x + 0.48f * x * x + 0.235f * x * x * x);
        float change = current - target;
        float temp = (velocity + change * omega) * dt;
        velocity = (velocity - temp * omega) * exp;
        return target + (change + temp) * exp;
    }

    private static float3 SmoothDamp(float3 current, float3 target, ref float3 velocity, float smoothTime, float dt)
    {
        if (dt <= 1e-5f)
            return current;
        float omega = 2f / smoothTime;
        float x = omega * dt;
        float exp = 1f / (1f + x + 0.48f * x * x + 0.235f * x * x * x);
        float3 change = current - target;
        float3 temp = (velocity + change * omega) * dt;
        velocity = (velocity - temp * omega) * exp;
        return target + (change + temp) * exp;
    }

    // 1 conforms, 0 stands on root plane. ASYMMETRIC, floor above root always conforms, only falling away fades
    // fade completes inside probe reach so a probe miss lands at blend 0 and hit/miss alternation changes nothing -xlinka
    private float GroundConformance(float deltaY, float scale)
    {
        if (deltaY >= 0f)
            return 1f;
        // range in world units, AvatarHeight is model-intrinsic so scale the band with the root or big avatars lose
        // their feet and small ones conform to cliffs
        float range = MathF.Max(0.35f, AvatarHeight.Value * 0.3f) * scale;
        float t = -deltaY / range;
        if (t <= 0.5f)
            return 1f;
        if (t >= 1f)
            return 0f;
        float s = (t - 0.5f) * 2f;
        return 1f - s * s * (3f - 2f * s);
    }

    private static float3 BlendNormal(float3 hitNormal, float conform)
    {
        float3 n = hitNormal * conform + float3.Up * (1f - conform);
        return n.LengthSquared > 1e-8f ? n.Normalized : float3.Up;
    }

    private bool IsFootTracked(AvatarPoseDriver? driver, BodyNode node)
        => UserRoot.Target?.IsLocalUserRoot == true
            ? IsNodeTracked(Engine.Current?.InputInterface, node) || driver?.IsTrackingAndActive == true
            : driver?.IsTrackingAndActive == true;

    // wearer side, a tracker whose socket misses the driver parks the proxy at the avatar root so the driver has to
    // be socketed
    // tracking read from that socket, two pucks on one part can report the live one with the driver on the lost one
    // other peers read IsTracking, cleared by the wearer whenever the driver is out
    private bool IsBodyNodeDriven(AvatarPoseDriver? driver)
        => UserRoot.Target?.IsLocalUserRoot == true
            ? driver?.IsEquipped == true && driver.IsTrackingAndActive
            : driver?.IsTrackingAndActive == true;

    // ignores this avatars own colliders, a missed cast is not the same as fallbackY
    // wearer feet always cast, remote feet only recast after they move or every few frames
    private struct GroundProbe
    {
        public bool Valid;
        public ulong Frame;
        public float X, Z, FallbackY;
        public bool Hit;
        public float Height;
        public float3 Normal;
    }

    private readonly GroundProbe[] _groundProbes = new GroundProbe[4];
    private int _groundProbeNext;
    private const float GroundProbeReuse = 0.02f;
    private const ulong GroundProbeFrames = 8;

    private bool TryGroundHeight(float x, float z, float fallbackY, out float height, out float3 normal)
    {
        height = fallbackY;
        normal = float3.Up;
        var world = World;
        var userSlot = UserRoot.Target?.Slot;
        if (world == null || userSlot == null)
            return false;

        bool reuse = !IsUnderLocalUser;
        ulong frame = world.Time?.UpdateIndex ?? 0;
        if (reuse)
        {
            for (int i = 0; i < _groundProbes.Length; i++)
            {
                ref var probe = ref _groundProbes[i];
                if (!probe.Valid || frame < probe.Frame || frame - probe.Frame > GroundProbeFrames
                    || MathF.Abs(probe.X - x) > GroundProbeReuse || MathF.Abs(probe.Z - z) > GroundProbeReuse
                    || MathF.Abs(probe.FallbackY - fallbackY) > GroundProbeReuse)
                    continue;
                if (probe.Hit)
                {
                    height = probe.Height;
                    normal = probe.Normal;
                }
                return probe.Hit;
            }
        }

        _footRayExclude.Clear();
        _footRayExclude.Add(userSlot);

        float scale = MathF.Max(UserRoot.Target?.GlobalScale ?? 1f, 0.01f);
        var origin = new float3(x, fallbackY + GroundProbeUp * scale, z);
        var hit = _upright.Raycast(world, origin, new float3(0f, -1f, 0f), _footRayExclude,
            (GroundProbeUp + GroundProbeDown) * scale);
        if (reuse)
        {
            _groundProbes[_groundProbeNext] = new GroundProbe
            {
                Valid = true,
                Frame = frame,
                X = x,
                Z = z,
                FallbackY = fallbackY,
                Hit = hit.HasValue,
                Height = hit.HasValue ? hit.Value.Point.y : fallbackY,
                Normal = hit.HasValue ? hit.Value.Normal : float3.Up,
            };
            _groundProbeNext = (_groundProbeNext + 1) % _groundProbes.Length;
        }
        if (!hit.HasValue)
            return false;

        normal = hit.Value.Normal;
        height = hit.Value.Point.y;
        return true;
    }

    // probes under the animated foot, not the movement capsule's contact point
    private float? AnimatedGroundHeight(float3 foot)
    {
        var root = UserRoot.Target?.Slot;
        if (root == null || root.IsDestroyed)
            return null;
        float plane = root.GlobalPosition.y;
        if (!TryGroundHeight(foot.x, foot.z, plane, out float height, out float3 normal)
            || normal.y < 0.5f)
            return null;
        float scale = MathF.Max(UserRoot.Target!.GlobalScale, 0.01f);
        return plane + (height - plane) * GroundConformance(height - plane, scale);
    }

    private static floatQ BuildFootRotation(float3 forward)
    {
        forward = FlattenDir(forward);
        floatQ q1 = FabrikSolver.FromToRotation(float3.Backward, forward);
        float3 curUp = q1 * float3.Up;
        float3 upProj = float3.Up - forward * float3.Dot(float3.Up, forward);
        if (upProj.LengthSquared < 1e-6f)
            return q1.Normalized;
        floatQ q2 = FabrikSolver.FromToRotation(curUp, upProj.Normalized);
        return (q2 * q1).Normalized;
    }

    // flattened and normalized, Backward when degenerate
    private static float3 FlattenDir(float3 v)
    {
        v.y = 0f;
        return v.LengthSquared > 1e-8f ? v.Normalized : float3.Backward;
    }

    // the plant goes on the foot proxies on the wearer's machine only, and never on ones a posing rig forces. the write is
    // silent so another machine's copy kept it over the wearer's value for good, a guest saw posed feet on the floor
    // - xlinka
    private bool WritesFootProxies => !_feetForced && UserRoot.Target?.IsLocalUserRoot == true;

    private static void WriteFoot(Slot proxy, float3 worldPos)
    {
        var parent = proxy.Parent;
        var local = parent != null ? parent.GlobalPointToLocal(worldPos) : worldPos;
        if ((proxy.LocalPosition.Value - local).LengthSquared > 1e-10f)
            proxy.LocalPosition.SetValueSilently(local, change: true);
    }

    public void LogDiagnosticInfo()
    {
        LumoraLogger.Log("AvatarIK Diagnostic:");
        LumoraLogger.Log($"  IsInitialized:       {_isInitialized}");
        LumoraLogger.Log($"  IsEquipped:          {IsEquipped}");
        LumoraLogger.Log($"  Skeleton:            {Skeleton.Target?.Slot.SlotName.Value ?? "null"}");
        LumoraLogger.Log($"  Rig bones:           {Rig.Target?.Bones.Count ?? 0}");
        LumoraLogger.Log($"  UserRoot:            {UserRoot.Target?.Slot.SlotName.Value ?? "null"}");
        LumoraLogger.Log($"  HeadProxy:           {_headProxy.Target?.SlotName.Value ?? "null"}");
        LumoraLogger.Log($"  HeadNode equipped:   {_headNode.Target?.IsEquipped ?? false}");
        LumoraLogger.Log($"  LHandNode equipped:  {_leftHandNode.Target?.IsEquipped ?? false}");
        LumoraLogger.Log($"  RHandNode equipped:  {_rightHandNode.Target?.IsEquipped ?? false}");
        LumoraLogger.Log($"  LFootNode equipped:  {_leftFootNode.Target?.IsEquipped ?? false}");
        LumoraLogger.Log($"  RFootNode equipped:  {_rightFootNode.Target?.IsEquipped ?? false}");
    }
}
