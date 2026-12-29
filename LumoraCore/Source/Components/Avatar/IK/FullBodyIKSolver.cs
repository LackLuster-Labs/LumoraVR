// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using Lumora.Core.Input;
using Lumora.Core.Math;

namespace Lumora.Core.Components.Avatar.IK;

public sealed class FullBodyIKSolver
{
    public ImportedBodyAnimation? BodyAnimation;
    public bool AnimatedHeadTracked, AnimatedLeftFootTracked, AnimatedRightFootTracked;
    // a seat holds these parts so they stay where it puts them whatever part a state hands to the animation
    public bool AnimatedPelvisProvided, AnimatedLeftFootProvided, AnimatedRightFootProvided;
    // where a seat sits the user while the avatars own sitting layer poses it. null when it doesnt
    public float3? SitAnchor;
    public Func<float3, float?>? AnimatedGroundHeight;
    // the head bone where the animation alone puts it, from the head target, on the last solve whose hips the animation
    // placed. null otherwise -xlinka
    public float3? AnimatedHeadOffset { get; private set; }
    public struct Target
    {
        public bool Valid;
        public float3 Position;
        public floatQ Rotation;

        // 0..1 blend from the limb's rest hang to full IK on the target
        public float PositionWeight;
        public float RotationWeight;

        // optional elbow/knee steer. arms take only the DIRECTION of BendGoal around the root->target axis, legs use
        // the point itself
        public bool HasBendGoal;
        public float3 BendGoal;
        // tracker facing holds the bend plane near a straight limb where joint positions cant define it, zero = no facing
        // constraint - xlinka
        public float3 BendSteer;

        // Rotation is FOOT-FRAME, identity = flat facing body forward, not a bone rotation
        // the solver carries it through the bind foot pose so any bone axis convention works. the gait sets this,
        // tracked feet leave it false and pass the bone rotation
        public bool FootFrameRotation;

        // pelvis version, Rotation is BODY-FRAME, identity = upright facing body forward, carried onto the hips
        // bone through the bind pose
        // seat references come in this way, a tracker calibrated onto the joint leaves it false and passes the bone
        // rotation
        public bool BodyFrameRotation;

        // 0..1
        public float StepLift;
    }

    // --- tunables, driven from the component's sync values ---
    public float ShoulderWeight = 1f / 3f; // shoulder limits in radians before weighting with mirrored left/right yaw
                                           // forward and upward reach allow more swing than backward or downward reach - xlinka
    public float ShoulderYawForward = 0.873f; // ~50 deg, aimed this far forward/across for a reach
    public float ShoulderYawBack = 0.349f;    // ~20 deg, and only this far back
    public float ShoulderPitchUp = 1.309f;    // ~75 deg, aimed this far up for a high reach
    public float ShoulderPitchDown = 0.262f;  // ~15 deg, and only this far down
    public float ArmLift = 0.45f;             // roll-up gain, shoulder rolls up by this in rad at a fully-overhead reach
    public float MaxStretch = 1.08f;       // max leg over-extension past rest length
    public float ArmMaxStretch = 1.08f;    // how long an arm may grow to keep its hand on the target
    public float HandSpread;               // rad an untracked arm hangs out from the body, a tracked elbow swings out
    public float SpineStiffness = 0.2f;    // base pull toward the straight hips->head line
    public float BendGoalWeight = 1f;      // 0..1 swivel blend from the computed pole toward the bend goal
    public float TwistRelax = 0.5f;        // forearm roll distributed toward the hand

    // per-avatar trim on the elbow vote, see ElbowVote. radians about the shoulder->hand axis, positive OUTWARD
    public float SwivelOffset = 0f;
    // rest bend fades over this band. measured swing walk ~23 deg, crouch ~37 deg which stay authored
    // A-pose hang to a chest-height tool ~59 deg, band mostly gone by then -xlinka
    public float RestPoleSwingKeep = 0.785f;  // ~45 deg, rest bend fully trusted below this swing from rest
    public float RestPoleSwingDrop = 1.134f;  // ~65 deg, and ignored above this
    // Y = vertical bob, X/Z = body settle. gait step-trigger reads the user root NOT this so no feedback into
    // stepping -xlinka
    public float3 LocomotionOffset;        // added to the hips, body bob + horizontal settle / weight shift
    public float? GroundY;                 // floor plane, when set the hips are kept within leg reach of it

    public float MoveBodyBackWhenCrouching = 0.35f; // shift hips back as the head dips so the knees don't shoot forward

    // rotations only, global positions go through the armature scale 54x and fit scale and fucking shear the skinned
    // mesh -xlinka
    public bool WriteBonePositions = false;

    public float TimeSeconds;
    public float IdleWeight;
    public float BreathingWeight = 1f;   // 0 disables, ~1 subtle chest rhythm

    // LOCOMOTION ANIMATION
    public float ArmSwingWeight;         // 0..1 how much the gait drives the arms, speed-faded
    public float LeftArmDrive;           // -1..1 where the legs put each arm in its swing, forward positive
    public float RightArmDrive;
    public float ArmSwingAmplitude;      // radians of shoulder swing at full drive
    public float ArmSwingFrequency = 2f; // Hz the arm settles at
    public float3 BodyAcceleration;      // body frame, m/s^2, right/up/forward
    public float RunBlend;               // 0 walking, 1 running
    public float AirBlend;               // 0 on the ground, 1 airborne or gliding
    public float SwayWeight = 1f;        // scales the standing sway
    public float HandMotionWeight = 1f;  // 0 disables the whole layer, for a seat or a cutscene
    public float DeltaTime = 1f / 60f;   // the simulation step
    public float PelvisYaw;              // radians about up, positive turns the right hip forward
    public float PelvisRoll;             // radians about the body forward, positive drops the right hip
    public float ChestYaw;               // radians about up, the shoulders turning against the pelvis

    public float HeadFollowBody = 1f;       // share of the hips' bob and sway the head bone rides
    public float HeadBobVertical = 0.08f;   // metres the head bone may ride off the view, up and down
    public float HeadBobHorizontal = 0.03f; // and side to side
    public float HeadBobRoll;               // radians the head leans this frame
    public float HeadBobWeight;             // 0..1, speed-faded by the component
    public bool HeadHoldsView;              // worn in a headset the real head is where the head bone goes, the hips give way
    public bool ArmsHangAlongBody;          // a posed body, free arms hang down the torso not down the world -xlinka
    // the neck takes a share of the views pitch about its base, off for a posed body whose head is put by hand
    public bool NeckPivot = true;
    // a tracker puts the hips, not a seat or a posing handle. with the head in a headset they give way along the trunk
    // rather than squeeze the spine, see SolveSpine
    public bool HipsTracked;
    // a point the chest turns to face, a posing rig's chest handle, the spine from the hips up bends to it and the head
    // keeps its facing. left invalid unless something forces it - xlinka
    public Target ChestGoal;
    // a tracker on the chest, Rotation is the bone rotation calibration measured on TrackerFit.BoneOf(Chest). the trunk
    // bends through its point and the ribcage takes its turn about the spine, the head stays on the view. left invalid
    // without one - xlinka
    public Target ChestTarget;
    public float HeldFootReach { get; private set; } // metres a planted foot can stand from under hips that cannot fall
    public float LocomotionWeight;          // 0..1 how much the body is walking, speed-faded by the component

    // metres at avatar scale
    public float FootAvoidanceRadius;

    private float3 _curBodyCentre;
    private float _torsoHalfWidth;

    private HandMotion _leftHand;
    private HandMotion _rightHand;

    // read back by the component for diagnostics
    public float3 LeftHandOffset => _leftHand.Offset;
    public float3 RightHandOffset => _rightHand.Offset;

    // chest yaw toward tracked hands, 0..1. a cross-body or two-handed reach turns the upper torso, not just the
    // shoulder
    // 0 disables, untracked hands add nothing
    public float ChestFollowHands = 0.2f;

    // ARMDIAG source, Rest or Goal when that contribution is over half, else Hand
    public enum PoleSource : byte { None, Rest, Hand, Goal }

    public struct PoleDebug
    {
        public PoleSource Source;
        public float SwivelRad;      // final pole angle in the arms swivel frame after rest/goal
        public float HandSwivelRad;  // the body and hand vote alone
        public float RestWeight;     // how much the authored rest bend voted, 0..1
    }

    public PoleDebug LeftArmPole { get; private set; }
    public PoleDebug RightArmPole { get; private set; }

    public float3 SolveForward { get; private set; } = float3.Backward;
    public float3 SolveUp { get; private set; } = float3.Up;
    public floatQ SolveRotationOffset { get; private set; } = floatQ.Identity;
    public float3 SolveEffectorCenter { get; private set; }
    public float3 SolveSkeletonCenter { get; private set; }
    public float3 SkeletonForward => _skeletonForward;

    private const float ToeCurlAngle = 0.5f;     // radians the toe curls at peak step lift
    private const float StiffnessTaper = 0.6f;   // upper spine is (1, this) as stiff as the base
    private const float MaxChestYaw = 0.6f;      // rad (~34 deg) chest wind-up cap vs the hips
    public float ArmSwivelSpeed = 7f;             // rad/s an elbow may swing about the shoulder to hand line
    private const float ArmStretchStart = 0.95f;  // of the reach, where an arm starts to ease and lengthen
    private const float ArmStraightAt = 1.08f;    // of the reach, where it has no bend left
    private const float RaisedElbowStart = 0.3f;  // arm line against chest up, an elbow starts taking the raised rule
    private const float RaisedElbowFull = 0.8f;   // and takes it in full
    private const float SteerReach = 0.5f;        // of the upper segment, how far off a straight limb the facing steers
    private const float SteerFade = 0.25f;        // of the upper segment, a joint this far off its line steers on its own
    private const float FoldedElbowFull = 0.13f;  // of the reach, a hand this close to its shoulder has its elbow held in full
    private const float FoldedElbowNone = 0.3f;   // and from here out not at all
    private const float FoldedElbowSpeed = 10f;   // rad/s the upper arm may swing with the hand that close
    private const float ElbowCatchUpSpeed = 24f;  // rad/s while it makes up what the fold left it behind by
    private const float ShoulderYawWrapBand = 0.8f;   // rad before straight behind that the clavicle lets go of the yaw
    private const float ShoulderStrainWeight = 0.45f; // share the clavicle takes once the arm is straight and short
    private const float ShoulderNearStart = 0.1f;     // of the reach, a hand this close to the clavicles root doesnt move it
    private const float ShoulderNearFull = 0.4f;      // and this far off counts in full
    private const float ChestYawNearStart = 0.5f;     // of the chests half width, a hand this close to its axis doesnt turn it
    private const float ChestYawNearFull = 1.5f;      // and this far off counts in full

    // kept in the body frame so turning the whole body doesnt read as an elbow swing
    private struct ArmSwivelState
    {
        public float3 Dir, Axis;
        public bool Valid;
        public float3 Upper;
        public bool UpperValid, UpperLagging;
    }

    private ArmSwivelState _leftSwivel, _rightSwivel;
    private float _lArmLength = 1f, _rArmLength = 1f;   // the stretch the arm bones hold this frame
    private const float BreathPeriodSeconds = 4.3f;   // full breath cycle
    private const float BreathPitchRad = 0.021f;      // chest pitch amplitude at BreathingWeight 1, ~1.2 deg
    private const float ArmSwingReachFraction = 0.30f; // walking hand swing amplitude as a fraction of arm reach
    private const float HipFollowFootFraction = 0.1f;
    // share of the hip lines turn toward the feet the hips take. the stride turns the pelvis itself via PelvisYaw
    // taken whole a long step swings the hips twenty bloody degrees -xlinka
    private const float HipLineFollow = 0.1f;
    private const float MaxReachDrop = 0.2f;   // of standing height, the most the legs' reach pulls the hips down
    private const float HipsHoldUnderHead = 0.8f; // share of the way the moving hips are held under the head

    private HumanoidRig _rig = null!;
    private bool _captured;

    // standing metrics from the upright bind pose, live scale
    private float _restStandHeight;                    // hips height above the sole plane in the rest pose
    private float _restHeadHeight;                     // head height above the sole plane in the rest pose

    public float RestStandHeight => _restStandHeight;
    public float RestHeadHeight => _restHeadHeight;
    // foot BONE height above the sole plane at rest, live scale, per foot
    // the gait plants the bone at this height, at the floor it buries the paw -xlinka
    public float LeftFootGroundClearance { get; private set; }
    public float RightFootGroundClearance { get; private set; }
    private const float CrouchHipsMinFraction = 0.28f;
    private const float FoldedFloorMostOfStand = 0.7f;
    private const float CrouchMaxLean = 0.6f;          // radians -xlinka
    // max deviation of one vertebra from the one below, about what a human lumbar/thoracic joint gives
    // loose enough for a deliberate hunch, tight enough the chain cant double back on itself
    private const float SpineMaxBendPerJoint = 0.45f;  // radians, ~26 degrees

    // a back arches backwards far less than it folds forwards, roughly the anatomical lumbar/thoracic ratio
    // only extension uses this, forward and lateral keep SpineMaxBendPerJoint which the crouch is tuned against
    private const float SpineExtensionFraction = 0.45f;
    // flat body frame for the arms and crouch shift, solve forward on the ground plane and its right
    private float3 _curBodyForward = float3.Backward;
    private float3 _curBodyRight = float3.Right;
    private float3 _hangDown = float3.Down;
    private float _crouchLerp;                         // 0 standing .. 1 fully crouched
    private float _armCrouch;                          // the same, eased, for the arms
    private float _reachDrop, _reachDropVelocity;      // the stride's hip drop, eased
    private const float ReachDropSmoothTime = 0.1f;    // s
    private float3 _strideFeetFirst, _strideFeet;      // the feets middle off the head along the body, right up ahead, eased twice
    private bool _strideFeetHeld;
    private const float StrideFeetEase = 0.2f;         // s each stage

    private const float CrouchArmLift = 0.2f;          // rad the shoulder swings forward at full crouch
    private const float CrouchElbowBend = 0.45f;       // rad of extra elbow bend at full crouch
    private const float CrouchSwingDamp = 0.4f;        // share of the swing left at full crouch
    private const float RunElbowBend = 1.3f;           // rad (~75 deg) a running elbow holds
    private const float RunElbowPump = 0.3f;           // rad more bend as the arm comes forward
    private const float RunHandCross = 0.3f;           // rad the forearm turns in toward the midline in front
    private const float RunElbowOut = 0.05f;           // rad the running upper arm rides out from the side
    private const float WalkElbowFollow = 0.7f;        // seconds -xlinka
    private const float WalkForearmLag = 0.12f;       // seconds -xlinka
    private const float AirArmLift = 0.35f;            // rad the arms float forward and up off the ground
    private const float ArmDamping = 0.75f;            // damping ratio of the arm's pendulum

    // bind skeleton frame, upright bind pose in world. up = feet to head, forward = left-right lines of hips, arms,
    // feet and hands crossed with up, sign-fixed against the toes
    // the flat frame inverse maps foot-frame and view rotations onto bones with whatever bloody axes the rig authored
    // -xlinka
    private float3 _skeletonForward = float3.Backward;
    private float3 _skeletonUp = float3.Up;
    private floatQ _skeletonFrameFlatInv = floatQ.Identity;
    private float3 _bindHipsPos;
    private floatQ _bindHipsRot = floatQ.Identity;
    private float3 _bindHeadPos;
    private floatQ _bindHeadRot = floatQ.Identity;
    private float3 _bindLFootPos, _bindRFootPos;
    private floatQ _bindLFootRot = floatQ.Identity, _bindRFootRot = floatQ.Identity;

    // existing bones only, hips..head
    private readonly List<Slot> _spine = new();
    private float[] _spineLengths = null!;
    private float3[] _spineJoints = null!;
    private FabrikSolver.JointLimit[] _spineLimits = null!;

    private Slot _lShoulder = null!, _lUpper = null!, _lLower = null!, _lHand = null!;
    private Slot _rShoulder = null!, _rUpper = null!, _rLower = null!, _rHand = null!;
    private Slot _lHip = null!, _lKnee = null!, _lFoot = null!, _lToe = null!;
    private Slot _rHip = null!, _rKnee = null!, _rFoot = null!, _rToe = null!;
    private Slot? _neck;
    private Slot? _chestBone;

    // where in the spine the bone a chest tracker drives sits, -1 without one it can drive. how much the tracker holds
    // the chest this solve, and the turns and lines the twist pass works from
    private int _trackedChest = -1;
    private float _chestHeld;
    private floatQ[] _twistFrom = Array.Empty<floatQ>();
    private float3[] _twistAxes = Array.Empty<float3>();

    private struct LimbRestPose
    {
        public bool Valid;
        public float3 RootToMid;
        public float3 RootToEnd;
        public float3 PlaneNormal;
        public float BendDistance;
        public float BendTrust;      // 0..1 how far the binds own bend counts, see ArmHinge
    }

    private LimbRestPose _lArmRest, _rArmRest;

    // use the bind hinge only for a clear backward bend otherwise use the body back direction
    // tiny bind offsets are unstable and can fold elbows sideways - xlinka
    private struct ArmHinge
    {
        public bool Valid;
        public float3 NormalLocal;
        public float Trust;
    }

    private ArmHinge _lArmHinge, _rArmHinge;
    private const float HingeTrustStart = 0.02f;  // of the reach, a bind bend this far off the line starts to count
    private const float HingeTrustFull = 0.05f;   // and this far counts in full
    private const float HingeBackKeep = 0.524f;   // ~30 deg off the back of the arm, a bind bend still counts in full
    private const float HingeBackDrop = 0.873f;   // ~50 deg, and not at all

    // finger and thumb directions in the hand bones frame from the bind, the elbow vote reads them off a hand targets
    // rotation
    private struct HandAxes
    {
        public bool Valid;
        public float3 Fingers, Thumb;
    }

    private HandAxes _lHandAxes, _rHandAxes;
    // found once per rig
    private readonly List<Slot> _lFingerRoots = new(), _rFingerRoots = new();
    private Slot? _lThumbRoot, _rThumbRoot;

    // in the chest's own frame
    private float3 _chestBindForward = float3.Backward, _chestBindUp = float3.Up;
    private bool _chestBindValid;

    private float _lUpperArmLen, _lLowerArmLen, _lShoulderLen;
    private float _rUpperArmLen, _rLowerArmLen, _rShoulderLen;
    private float _lUpperLegLen, _lLowerLegLen;
    private float _rUpperLegLen, _rLowerLegLen;
    private float _spineTotalLength;
    // hips to head at bind, the spines reach in its built shape, see SolveSpine
    private float _spineRestChord;
    private float _trunkRestChord;   // hips to the neck base at bind
    private float3[] _spineRestJoints = null!;
    // the trunk below a neck that pivots on its own, see SolveSpine
    private float3[] _trunkJoints = null!, _trunkRest = null!;
    private float[] _trunkLengths = null!;

    private readonly List<Slot> _bones = new();
    private readonly Dictionary<Slot, float3> _bindLocalPos = new();
    private readonly Dictionary<Slot, floatQ> _bindLocalRot = new();

    private floatQ _lToeRel = floatQ.Identity, _rToeRel = floatQ.Identity;

    // solve frame, each solve, after the bind skeleton is turned to face the targets
    private readonly Dictionary<Slot, float3> _restDir = new();
    private readonly Dictionary<Slot, floatQ> _restRot = new();

    public bool IsReady => _captured && _rig != null && !_rig.IsDestroyed;

    // order matches StoreDefaultLocalState -xlinka
    public static readonly BodyNode[] DrivenNodes =
    {
        BodyNode.Hips, BodyNode.Spine, BodyNode.Chest, BodyNode.UpperChest, BodyNode.Neck, BodyNode.Head,
        BodyNode.LeftShoulder, BodyNode.LeftUpperArm, BodyNode.LeftLowerArm, BodyNode.LeftHand,
        BodyNode.RightShoulder, BodyNode.RightUpperArm, BodyNode.RightLowerArm, BodyNode.RightHand,
        BodyNode.LeftUpperLeg, BodyNode.LeftLowerLeg, BodyNode.LeftFoot, BodyNode.LeftToes,
        BodyNode.RightUpperLeg, BodyNode.RightLowerLeg, BodyNode.RightFoot, BodyNode.RightToes,
    };

    // every bone read and write goes through these, onto the slots or onto the pose an off-slot solve runs on
    private SolvePose? _pose;

    private float3 Gp(Slot bone) => _pose != null ? _pose.Position(bone) : bone.GlobalPosition;

    private floatQ Gr(Slot bone) => _pose != null ? _pose.Rotation(bone) : bone.GlobalRotation;

    private float3 Gs(Slot bone) => _pose != null ? _pose.Scale(bone) : bone.GlobalScale;

    private float3 Lp(Slot bone) => _pose != null ? _pose.LocalPosition(bone) : bone.LocalPosition.Value;

    private floatQ Lr(Slot bone) => _pose != null ? _pose.LocalRotation(bone) : bone.LocalRotation.Value;

    private float3 Ls(Slot bone) => _pose != null ? _pose.LocalScale(bone) : bone.LocalScale.Value;

    private float3 PointToLocal(Slot bone, float3 point) => _pose != null ? _pose.PointToLocal(bone, point) : bone.GlobalPointToLocal(point);

    private floatQ RotationToLocal(Slot bone, floatQ rotation) => _pose != null ? _pose.RotationToLocal(bone, rotation) : bone.GlobalRotationToLocal(rotation);

    private float3 DirectionToGlobal(Slot bone, float3 direction) => _pose != null ? _pose.DirectionToGlobal(bone, direction) : bone.LocalDirectionToGlobal(direction);

    private void SetLp(Slot bone, float3 value)
    {
        if (_pose != null)
            _pose.SetLocalPosition(bone, value);
        else
            bone.LocalPosition.SetValueSilently(value, change: true);
    }

    private void SetLr(Slot bone, floatQ value)
    {
        if (_pose != null)
            _pose.SetLocalRotation(bone, value);
        else
            bone.LocalRotation.SetValueSilently(value, change: true);
    }

    // LOCAL, every peer solves from replicated proxy poses, broadcasting makes float-noise-different skeletons fight
    // change events still fire for transform caches and the Godot hooks -xlinka
    private void WriteGlobalPosition(Slot bone, in float3 position)
    {
        var parent = bone.Parent;
        var local = parent != null ? PointToLocal(parent, position) : position;
        if ((Lp(bone) - local).LengthSquared > 1e-12f)
            SetLp(bone, local);
    }

    // every bone EXCEPT the hips root. no-op in the default rotation-first mode where joint position follows parent
    // rotation + rest offset
    // thats what stops the skinned mesh shearing to shit under the armature scale -xlinka
    private void MaybeWritePosition(Slot bone, in float3 position)
    {
        if (WriteBonePositions)
            WriteGlobalPosition(bone, position);
    }

    private void WriteGlobalRotation(Slot bone, in floatQ rotation)
    {
        var parent = bone.Parent;
        var local = parent != null ? RotationToLocal(parent, rotation) : rotation;
        float dot = floatQ.Dot(local, Lr(bone));
        if (1f - (dot < 0 ? -dot : dot) > 1e-9f)
            SetLr(bone, local);
    }

    // view rotation over the head bones authored offset from the bind facing so the bone keeps its axes and looks
    // exactly where the view does
    private void WriteHeadFacing(Slot head, in floatQ lookRotation)
    {
        if (head == null || head.IsDestroyed)
            return;
        WriteGlobalRotation(head, lookRotation * _skeletonFrameFlatInv * _bindHeadRot);
    }

    public void Initialize(HumanoidRig rig)
    {
        _rig = rig;
        _captured = false;
        _strideFeetHeld = false;
        Capture();
    }

    public void ResetToDefaultPose()
    {
        if (IsReady)
            FixTransforms();
    }

    private void Capture()
    {
        if (_rig == null || _rig.IsDestroyed)
            return;

        _spine.Clear();
        _trackedChest = -1;
        _boneSetRevision++;
        AddSpineBone(BodyNode.Hips);
        AddSpineBone(BodyNode.Spine);
        AddSpineBone(BodyNode.Chest);
        AddSpineBone(BodyNode.UpperChest);
        AddSpineBone(BodyNode.Neck);
        AddSpineBone(BodyNode.Head);

        if (_spine.Count < 2)
            return;

        _spineLengths = new float[_spine.Count - 1];
        _spineJoints = new float3[_spine.Count];
        _spineRestJoints = new float3[_spine.Count];
        int trunk = System.Math.Max(_spine.Count - 1, 2);
        _trunkJoints = new float3[trunk];
        _trunkRest = new float3[trunk];
        _trunkLengths = new float[trunk - 1];

        // flex and lateral keep SpineMaxBendPerJoint, crouch depth is measured against it. only extension gets
        // tightened -xlinka
        _spineLimits = new FabrikSolver.JointLimit[_spine.Count - 1];
        for (int i = 0; i < _spineLimits.Length; i++)
        {
            _spineLimits[i] = new FabrikSolver.JointLimit(
                SpineMaxBendPerJoint,
                SpineMaxBendPerJoint * SpineExtensionFraction,
                SpineMaxBendPerJoint);
        }

        _lShoulder = _rig.TryGetBone(BodyNode.LeftShoulder);
        _lUpper = _rig.TryGetBone(BodyNode.LeftUpperArm);
        _lLower = _rig.TryGetBone(BodyNode.LeftLowerArm);
        _lHand = _rig.TryGetBone(BodyNode.LeftHand);

        _rShoulder = _rig.TryGetBone(BodyNode.RightShoulder);
        _rUpper = _rig.TryGetBone(BodyNode.RightUpperArm);
        _rLower = _rig.TryGetBone(BodyNode.RightLowerArm);
        _rHand = _rig.TryGetBone(BodyNode.RightHand);

        _lHip = _rig.TryGetBone(BodyNode.LeftUpperLeg);
        _lKnee = _rig.TryGetBone(BodyNode.LeftLowerLeg);
        _lFoot = _rig.TryGetBone(BodyNode.LeftFoot);
        _lToe = _rig.TryGetBone(BodyNode.LeftToes);

        _rHip = _rig.TryGetBone(BodyNode.RightUpperLeg);
        _rKnee = _rig.TryGetBone(BodyNode.RightLowerLeg);
        _rFoot = _rig.TryGetBone(BodyNode.RightFoot);
        _rToe = _rig.TryGetBone(BodyNode.RightToes);
        _neck = _rig.TryGetBone(BodyNode.Neck) is { IsDestroyed: false } neck && _spine.Contains(neck) ? neck : null;
        // never the hips, the neck or the head, a chest tracker on those would fight what already holds them
        _trackedChest = TrackerFit.BoneOf(_rig, BodyNode.Chest) is { } trackedChest ? _spine.IndexOf(trackedChest) : -1;
        if (_trackedChest < 1 || _trackedChest >= _spine.Count - 1 || ReferenceEquals(_spine[_trackedChest], _neck))
            _trackedChest = -1;
        _twistFrom = new floatQ[_spine.Count];
        _twistAxes = new float3[_spine.Count];

        // snapshot bind locals of every driven bone, then measure once so lengths and standing metrics are valid
        // before the first solve
        StoreDefaultLocalState();
        StoreLegExtras();
        _legsDetected = false;
        FindHandRoots(_lHand, true, _lFingerRoots, out _lThumbRoot);
        FindHandRoots(_rHand, false, _rFingerRoots, out _rThumbRoot);
        MeasureBind();
        CaptureRest();

        _captured = true;
    }

    // bind-pose LOCAL position/rotation per driven bone, scale is never solved so left alone
    // FixTransforms restores these every frame so reads come from the clean rest pose not last frames maybe stretched
    // solve -xlinka
    private void StoreDefaultLocalState()
    {
        _bones.Clear();
        foreach (var node in DrivenNodes)
            AddBone(_rig.TryGetBone(node));

        _bindLocalPos.Clear();
        _bindLocalRot.Clear();
        for (int i = 0; i < _bones.Count; i++)
        {
            var b = _bones[i];
            _bindLocalPos[b] = Lp(b);
            _bindLocalRot[b] = Lr(b);
        }
    }

    private void AddBone(Slot bone)
    {
        if (bone != null && !bone.IsDestroyed && !_bones.Contains(bone))
            _bones.Add(bone);
    }

    private void FixTransforms()
    {
        for (int i = 0; i < _bones.Count; i++)
        {
            var b = _bones[i];
            if (b == null || b.IsDestroyed)
                continue;
            if (_bindLocalPos.TryGetValue(b, out var p))
                SetLp(b, p);
            if (_bindLocalRot.TryGetValue(b, out var r))
                SetLr(b, r);
        }
        SetArmLength(ref _lArmLength, _lUpper, _lLower, _lHand, 1f);
        SetArmLength(ref _rArmLength, _rUpper, _rLower, _rHand, 1f);
        ResetLegExtras(DigitigradeBlend > 1e-4f);
    }

    // lengths, standing heights and the bind skeleton frame from the UPRIGHT bind pose FixTransforms just restored
    // the bones carry the live avatar scale so lengths match the rendered avatar, no stored capture scale to drift
    // -xlinka
    private void MeasureBind()
    {
        _spineTotalLength = 0f;
        for (int i = 0; i < _spine.Count - 1; i++)
        {
            _spineLengths[i] = float3.Distance(Gp(_spine[i]), Gp(_spine[i + 1]));
            _spineTotalLength += _spineLengths[i];
        }

        _lUpperArmLen = BoneLen(_lUpper, _lLower);
        _lLowerArmLen = BoneLen(_lLower, _lHand);
        _rUpperArmLen = BoneLen(_rUpper, _rLower);
        _rLowerArmLen = BoneLen(_rLower, _rHand);
        _lShoulderLen = BoneLen(_lShoulder, _lUpper);
        _rShoulderLen = BoneLen(_rShoulder, _rUpper);
        _lUpperLegLen = BoneLen(_lHip, _lKnee);
        _lLowerLegLen = BoneLen(_lKnee, _lFoot);
        _rUpperLegLen = BoneLen(_rHip, _rKnee);
        _rLowerLegLen = BoneLen(_rKnee, _rFoot);

        // so the toe rides the foot and curls on steps
        _lToeRel = ToeRel(_lFoot, _lToe);
        _rToeRel = ToeRel(_rFoot, _rToe);

        var hipsBone = _spine[0];
        var headBone = _spine[_spine.Count - 1];
        _bindHipsPos = Gp(hipsBone);
        _bindHipsRot = Gr(hipsBone);
        _bindHeadPos = Gp(headBone);
        _bindHeadRot = Gr(headBone);
        _spineRestChord = MathF.Min(float3.Distance(_bindHipsPos, _bindHeadPos), _spineTotalLength);
        _trunkRestChord = NeckPivots() ? float3.Distance(_bindHipsPos, Gp(_spine[^2])) : _spineRestChord;
        Slot? lFootBone = _lFoot != null && !_lFoot.IsDestroyed ? _lFoot : null;
        Slot? rFootBone = _rFoot != null && !_rFoot.IsDestroyed ? _rFoot : null;
        bool hasLFoot = lFootBone != null;
        bool hasRFoot = rFootBone != null;
        _bindLFootPos = (lFootBone != null ? Gp(lFootBone) : _bindHipsPos);
        _bindRFootPos = (rFootBone != null ? Gp(rFootBone) : _bindHipsPos);
        _bindLFootRot = (lFootBone != null ? Gr(lFootBone) : floatQ.Identity);
        _bindRFootRot = (rFootBone != null ? Gr(rFootBone) : floatQ.Identity);

        ComputeSkeletonFrame(hasLFoot && hasRFoot);

        // torso width at bind. centre comes from the solved body below
        // the bind centre after moving the skeleton pushes a resting hand off a stale position
        _torsoHalfWidth = _lUpper != null && _rUpper != null && !_lUpper.IsDestroyed && !_rUpper.IsDestroyed
            ? float3.Distance(Gp(_lUpper), Gp(_rUpper)) * 0.42f
            : 0f;

        _authoredArmsHang = ArmBindIsHang(_lUpper, _lHand, _lUpperArmLen + _lLowerArmLen)
                         && ArmBindIsHang(_rUpper, _rHand, _rUpperArmLen + _rLowerArmLen);
        _lArmHinge = MeasureArmHinge(_lUpper, _lLower, _lHand);
        _rArmHinge = MeasureArmHinge(_rUpper, _rLower, _rHand);
        _lHandAxes = MeasureHandAxes(_lLower, _lHand, _lFingerRoots, _lThumbRoot);
        _rHandAxes = MeasureHandAxes(_rLower, _rHand, _rFingerRoots, _rThumbRoot);
        _chestBone = FindChestBone();
        _chestBindValid = false;
        if (ChestBone() is { } chestAtBind)
        {
            floatQ toChest = Gr(chestAtBind).Inverse;
            _chestBindForward = toChest * _skeletonForward;
            _chestBindUp = toChest * _skeletonUp;
            _chestBindValid = true;
        }

        float hipsRestY = _bindHipsPos.y;
        float soleRestY = hipsRestY;
        bool hasFootRest = false;
        void LowerSole(Slot? bone)
        {
            if (bone == null || bone.IsDestroyed)
                return;
            float y = Gp(bone).y;
            soleRestY = hasFootRest ? System.Math.Min(soleRestY, y) : y;
            hasFootRest = true;
        }
        LowerSole(_lFoot);
        LowerSole(_rFoot);
        LowerSole(_lToe);
        LowerSole(_rToe);
        LowerCopied(_lCopied, _lHip, _lKnee, _lFoot, ref _lCopiedOffset);
        LowerCopied(_rCopied, _rHip, _rKnee, _rFoot, ref _rCopiedOffset);
        void LowerCopied(CopiedLeg? leg, Slot? hip, Slot? knee, Slot? foot, ref float3 offset)
        {
            if (leg == null || !leg.Alive || hip == null || knee == null || foot == null || hip.IsDestroyed || knee.IsDestroyed || foot.IsDestroyed)
                return;
            leg.Measure();
            leg.Bind(Gr(hip), Gr(knee));
            float3 at = leg.FootAt(Gr(hip), Gr(knee));
            offset = at - Gp(foot);
            float y = MathF.Min(at.y, leg.BallAt(at, Gr(foot)).y);
            soleRestY = hasFootRest ? System.Math.Min(soleRestY, y) : y;
            hasFootRest = true;
        }
        _restStandHeight = hasFootRest ? System.Math.Max(hipsRestY - soleRestY, 0f) : 0f;
        _restHeadHeight = hasFootRest ? System.Math.Max(_bindHeadPos.y - soleRestY, 0f) : 0f;
        if (hasFootRest)
            soleRestY -= SoleDrop;

        // foot BONE height above the sole plane at rest
        // the gait plants the bone this far above the floor, planting it AT the floor buries paws/soles by exactly
        // this -xlinka
        LeftFootGroundClearance = hasLFoot && hasFootRest ? System.Math.Max(_bindLFootPos.y - soleRestY, 0f) : 0f;
        RightFootGroundClearance = hasRFoot && hasFootRest ? System.Math.Max(_bindRFootPos.y - soleRestY, 0f) : 0f;

        MeasureLegs();
    }

    // bone positions only, an authored hips or spine rotation points the wrong way on imported anthro rigs
    // toes settle the left-right sign, some rigs label left and right on the swapped physical sides ffs -xlinka
    private void ComputeSkeletonFrame(bool hasFeet)
    {
        float3 up = hasFeet
            ? _bindHeadPos - (_bindLFootPos + _bindRFootPos) * 0.5f
            : _bindHeadPos - _bindHipsPos;
        if (up.LengthSquared < 1e-8f)
            up = float3.Up;
        up = up.Normalized;

        float3 rightLine = float3.Zero;
        AccumulateRight(_lHip, _rHip, ref rightLine);
        AccumulateRight(_lUpper, _rUpper, ref rightLine);
        AccumulateRight(_lFoot, _rFoot, ref rightLine);
        AccumulateRight(_lHand, _rHand, ref rightLine);

        float3 forward = rightLine.LengthSquared > 1e-8f ? float3.Cross(up, rightLine.Normalized) : float3.Zero;
        if (forward.LengthSquared < 1e-8f)
        {
            var guess = _pose != null ? GuessForwardPosed() : _rig.GuessForwardAxis();
            forward = guess.HasValue && guess.Value.LengthSquared > 1e-8f
                ? guess.Value
                : _bindHipsRot * float3.Backward;
        }
        forward -= up * float3.Dot(forward, up);
        if (forward.LengthSquared < 1e-8f)
            forward = float3.Cross(up, float3.Right);
        forward = forward.Normalized;

        if (TryToeDirection(out float3 toes) && float3.Dot(forward, toes) < 0f)
            forward = -forward;

        _skeletonUp = up;
        _skeletonForward = forward;

        float3 flat = forward;
        flat.y = 0f;
        if (flat.LengthSquared < 1e-8f)
            flat = float3.Cross(float3.Up, float3.Cross(forward, float3.Up));
        if (flat.LengthSquared < 1e-8f)
            flat = float3.Backward;
        _skeletonFrameFlatInv = BuildRotation(flat.Normalized, float3.Up).Inverse;
    }

    private void AccumulateRight(Slot? left, Slot? right, ref float3 sum)
    {
        if (left == null || right == null || left.IsDestroyed || right.IsDestroyed)
            return;
        float3 d = Gp(right) - Gp(left);
        if (d.LengthSquared > 1e-8f)
            sum += d.Normalized;
    }

    private bool TryToeDirection(out float3 dir)
    {
        float3 sum = float3.Zero;
        Accumulate(_lFoot, _lToe);
        Accumulate(_rFoot, _rToe);
        dir = sum;
        return sum.LengthSquared > 1e-8f;

        void Accumulate(Slot? foot, Slot? toe)
        {
            if (foot == null || toe == null || foot.IsDestroyed || toe.IsDestroyed)
                return;
            float3 d = Gp(toe) - Gp(foot);
            d.y = 0f;
            if (d.LengthSquared > 1e-8f)
                sum += d.Normalized;
        }
    }

    private void CaptureRest()
    {
        CaptureRestChain(_spine);
        CaptureArmRest();
        CaptureRestChain(_lHip, _lKnee, _lFoot, null!);
        CaptureRestChain(_rHip, _rKnee, _rFoot, null!);
        CaptureLegRest();
    }

    private void CaptureArmRest()
    {
        _lArmRest = CaptureLimbRest(_lUpper, _lLower, _lHand, in _lArmHinge);
        _rArmRest = CaptureLimbRest(_rUpper, _rLower, _rHand, in _rArmHinge);
        CaptureRestChain(_lShoulder, _lUpper, _lLower, _lHand);
        CaptureRestChain(_rShoulder, _rUpper, _rLower, _rHand);
        CaptureBoneRest(_lHand, null!);
        CaptureBoneRest(_rHand, null!);
    }

    private void AddSpineBone(BodyNode node)
    {
        var bone = _rig.TryGetBone(node);
        if (bone != null && !bone.IsDestroyed)
            _spine.Add(bone);
    }

    private float BoneLen(Slot a, Slot b)
        => (a != null && b != null) ? float3.Distance(Gp(a), Gp(b)) : 0f;

    private floatQ ToeRel(Slot foot, Slot toe)
        => (foot != null && toe != null) ? Gr(foot).Inverse * Gr(toe) : floatQ.Identity;

    private LimbRestPose CaptureLimbRest(Slot? root, Slot? mid, Slot? end, in ArmHinge hinge)
    {
        if (root == null || mid == null || end == null
            || root.IsDestroyed || mid.IsDestroyed || end.IsDestroyed)
            return default;

        float3 rootPos = Gp(root);
        float3 rootToEnd = Gp(end) - rootPos;
        float3 rootToMid = Gp(mid) - rootPos;
        if (rootToEnd.LengthSquared < 1e-8f || rootToMid.LengthSquared < 1e-8f)
            return default;

        float3 limbDir = rootToEnd.Normalized;
        float3 bend = rootToMid - limbDir * float3.Dot(rootToMid, limbDir);
        float bendDistance = bend.Length;

        float3 normal = hinge.Valid ? Gr(root) * hinge.NormalLocal : float3.Cross(rootToEnd, rootToMid);
        if (normal.LengthSquared < 1e-8f && bendDistance > 1e-6f)
            normal = float3.Cross(rootToEnd, bend);
        if (normal.LengthSquared < 1e-8f)
            normal = float3.Cross(rootToEnd, float3.Up);
        if (normal.LengthSquared < 1e-8f)
            normal = float3.Cross(rootToEnd, float3.Right);

        return new LimbRestPose
        {
            Valid = true,
            RootToMid = rootToMid,
            RootToEnd = rootToEnd,
            PlaneNormal = normal.LengthSquared > 1e-8f ? normal.Normalized : float3.Up,
            BendDistance = bendDistance,
            BendTrust = hinge.Valid ? hinge.Trust : 1f,
        };
    }

    // measured on the bind the bones hold right now so it carries every rescale
    private ArmHinge MeasureArmHinge(Slot? upper, Slot? lower, Slot? hand)
    {
        if (upper == null || lower == null || hand == null || upper.IsDestroyed || lower.IsDestroyed || hand.IsDestroyed)
            return default;
        float3 rootToEnd = Gp(hand) - Gp(upper);
        float reach = rootToEnd.Length;
        if (reach < 1e-6f)
            return default;
        float3 limb = rootToEnd / reach;
        // the back of the arm is behind it on the body, or below it for an arm the bind holds straight out in front
        if (!TryPerpendicular(-_skeletonForward, limb, out float3 back) && !TryPerpendicular(-_skeletonUp, limb, out back))
            return default;
        float3 normal = float3.Cross(limb, back);
        float3 rootToMid = Gp(lower) - Gp(upper);
        float3 bend = rootToMid - limb * float3.Dot(rootToMid, limb);
        float off = bend.Length;
        float trust = 0f;
        if (off > reach * 1e-4f)
        {
            float3 bendDir = bend / off;
            float fromBack = MathF.Acos(System.Math.Clamp(float3.Dot(bendDir, back), -1f, 1f));
            trust = SmoothStep(HingeTrustStart, HingeTrustFull, off / reach)
                * (1f - SmoothStep(HingeBackKeep, HingeBackDrop, fromBack));
            if (trust > 1e-4f)
                normal = floatQ.AxisAngleRad(limb, SignedAngleAbout(limb, back, bendDir) * trust) * normal;
        }
        return new ArmHinge { Valid = true, NormalLocal = (Gr(upper).Inverse * normal).Normalized, Trust = trust };
    }

    // the hand bones children sit at a fixed offset whatever the fingers do so thats where fingers and thumb start
    private void FindHandRoots(Slot? hand, bool left, List<Slot> fingers, out Slot? thumb)
    {
        fingers.Clear();
        thumb = null;
        if (hand == null || hand.IsDestroyed)
            return;
        foreach (var finger in left ? LeftFingerRoots : RightFingerRoots)
        {
            if ((ChildToward(hand, finger.Metacarpal) ?? ChildToward(hand, finger.Proximal)) is { } child && !fingers.Contains(child))
                fingers.Add(child);
        }
        thumb = left
            ? ChildToward(hand, BodyNode.LeftThumb_Metacarpal) ?? ChildToward(hand, BodyNode.LeftThumb_Proximal)
            : ChildToward(hand, BodyNode.RightThumb_Metacarpal) ?? ChildToward(hand, BodyNode.RightThumb_Proximal);
    }

    // runs on the bind with the rest of MeasureBind. no fingers mapped means the forearms line stands in for the
    // fingers
    // and the bodys forward for the thumb, where a thumb sits on a T or A bind
    private HandAxes MeasureHandAxes(Slot? lower, Slot? hand, List<Slot> fingerRoots, Slot? thumbRoot)
    {
        if (lower == null || hand == null || lower.IsDestroyed || hand.IsDestroyed)
            return default;
        float3 at = Gp(hand);
        float3 fingers = float3.Zero;
        foreach (var child in fingerRoots)
        {
            if (child.IsDestroyed)
                continue;
            float3 d = Gp(child) - at;
            if (d.LengthSquared > 1e-12f)
                fingers += d.Normalized;
        }
        if (fingers.LengthSquared < 1e-8f)
            fingers = at - Gp(lower);
        if (fingers.LengthSquared < 1e-12f)
            return default;
        fingers = fingers.Normalized;
        float3 thumb = thumbRoot is { IsDestroyed: false } ? Gp(thumbRoot) - at : float3.Zero;
        thumb -= fingers * float3.Dot(thumb, fingers);
        if (thumb.LengthSquared < 1e-10f)
            thumb = _skeletonForward - fingers * float3.Dot(_skeletonForward, fingers);
        if (thumb.LengthSquared < 1e-10f)
            return default;
        floatQ toHand = Gr(hand).Inverse;
        return new HandAxes { Valid = true, Fingers = (toHand * fingers).Normalized, Thumb = (toHand * thumb.Normalized).Normalized };
    }

    private static readonly (BodyNode Metacarpal, BodyNode Proximal)[] LeftFingerRoots =
    {
        (BodyNode.LeftIndexFinger_Metacarpal, BodyNode.LeftIndexFinger_Proximal),
        (BodyNode.LeftMiddleFinger_Metacarpal, BodyNode.LeftMiddleFinger_Proximal),
        (BodyNode.LeftRingFinger_Metacarpal, BodyNode.LeftRingFinger_Proximal),
        (BodyNode.LeftPinky_Metacarpal, BodyNode.LeftPinky_Proximal),
    };

    private static readonly (BodyNode Metacarpal, BodyNode Proximal)[] RightFingerRoots =
    {
        (BodyNode.RightIndexFinger_Metacarpal, BodyNode.RightIndexFinger_Proximal),
        (BodyNode.RightMiddleFinger_Metacarpal, BodyNode.RightMiddleFinger_Proximal),
        (BodyNode.RightRingFinger_Metacarpal, BodyNode.RightRingFinger_Proximal),
        (BodyNode.RightPinky_Metacarpal, BodyNode.RightPinky_Proximal),
    };

    private Slot? ChildToward(Slot hand, BodyNode node)
    {
        var bone = _rig.TryGetBone(node);
        for (var cursor = bone; cursor != null && !cursor.IsDestroyed; cursor = cursor.Parent)
        {
            if (ReferenceEquals(cursor.Parent, hand))
                return cursor;
        }
        return null;
    }

    // the chests forward and up as it stands now, an arms defaults lean and turn with it
    private void ChestFrame(out float3 forward, out float3 up)
    {
        forward = SolveForward;
        up = SolveUp;
        if (!_chestBindValid || ChestBone() is not { } chest)
            return;
        floatQ rotation = Gr(chest);
        float3 u = rotation * _chestBindUp;
        if (u.LengthSquared < 1e-8f || !TryPerpendicular(rotation * _chestBindForward, u.Normalized, out float3 f))
            return;
        up = u.Normalized;
        forward = f;
    }

    private void CaptureRestChain(List<Slot> chain)
    {
        for (int i = 0; i < chain.Count; i++)
        {
            var bone = chain[i];
            _restRot[bone] = Gr(bone);
            if (i < chain.Count - 1)
            {
                var dir = Gp(chain[ReferenceEquals(chain, _spine) ? AimJoint(i) : i + 1]) - Gp(bone);
                _restDir[bone] = dir.LengthSquared > 1e-8f ? dir.Normalized : float3.Up;
            }
        }
    }

    private void CaptureRestChain(Slot a, Slot b, Slot c, Slot d)
    {
        CaptureBoneRest(a, b);
        CaptureBoneRest(b, c);
        CaptureBoneRest(c, d);
    }

    private void CaptureBoneRest(Slot bone, Slot child)
    {
        if (bone == null) return;
        _restRot[bone] = Gr(bone);
        if (child != null)
        {
            var dir = Gp(child) - Gp(bone);
            _restDir[bone] = dir.LengthSquared > 1e-8f ? dir.Normalized : float3.Up;
        }
    }

    // headTarget required, the rest optional
    // hands without a valid target use the procedural hang, not the captured rigging pose
    public void Solve(
        in Target headTarget,
        in Target pelvisTarget,
        in Target leftHand,
        in Target rightHand,
        in Target leftFoot,
        in Target rightFoot)
    {
        if (!IsReady || !headTarget.Valid)
            return;
        SolveBones(in headTarget, in pelvisTarget, in leftHand, in rightHand, in leftFoot, in rightFoot);
        RunBoneFollowers();
    }

    // snapshot and writeback run on the world thread with the solve between them on any thread
    // frames needing live rig discovery or animation fall back to solving on slots - xlinka
    private readonly SolvePose _apart = new();
    private readonly List<Slot> _apartSeeds = new();
    private int _boneSetRevision;
    private int _apartRevision = -1;
    private bool _apartBroken;
    private Target _apartHead, _apartPelvis, _apartLeftHand, _apartRightHand, _apartLeftFoot, _apartRightFoot;
    private bool _apartPending, _apartSolved;
    private Exception? _apartFailure;

    private struct PoserState
    {
        public bool Assigned;
        public float3 Forward, Up;
    }

    private PoserState _lPoser, _rPoser;

    // the rigs own forward guess, for a bind too flat to give one, read off the pose
    private static readonly BodyNode[] GuessNodes =
    {
        BodyNode.Hips, BodyNode.Head, BodyNode.LeftUpperArm, BodyNode.RightUpperArm, BodyNode.LeftShoulder,
        BodyNode.RightShoulder, BodyNode.LeftHand, BodyNode.RightHand, BodyNode.LeftFoot, BodyNode.LeftToes,
        BodyNode.RightFoot, BodyNode.RightToes,
    };

    private readonly Slot?[] _guess = new Slot?[GuessNodes.Length];

    // world thread with every solve input already set. true means SolveApart may run on any thread, then FinishApart
    public bool PrepareApart(in Target headTarget, in Target pelvisTarget, in Target leftHand, in Target rightHand,
        in Target leftFoot, in Target rightFoot)
    {
        _apartPending = _apartSolved = false;
        _apartFailure = null;
        if (_apartBroken || !IsReady || !headTarget.Valid || BodyAnimation != null || !_legsDetected || !_solesMeasured
            || (LegRequest == LegMode.Digitigrade) != _legsForced)
            return false;
        if (_apartRevision != _boneSetRevision)
        {
            BuildApart();
            _apartRevision = _boneSetRevision;
        }
        // bones off the rigs own slot would share a pose slot with whatever else hangs there
        if (!_apart.Contained)
            return false;
        if (!_apart.Gather())
        {
            _apartRevision = -1;
            return false;
        }
        TakePoser(_lHand, ref _lPoser);
        TakePoser(_rHand, ref _rPoser);
        for (int i = 0; i < GuessNodes.Length; i++)
            _guess[i] = _rig.TryGetBone(GuessNodes[i]);
        _apartHead = headTarget;
        _apartPelvis = pelvisTarget;
        _apartLeftHand = leftHand;
        _apartRightHand = rightHand;
        _apartLeftFoot = leftFoot;
        _apartRightFoot = rightFoot;
        _apartPending = true;
        return true;
    }

    // any thread, this solvers own fields and its pose, nothing else
    public void SolveApart()
    {
        if (!_apartPending)
            return;
        _apartCopies.Clear();
        _pose = _apart;
        try
        {
            SolveBones(in _apartHead, in _apartPelvis, in _apartLeftHand, in _apartRightHand, in _apartLeftFoot, in _apartRightFoot);
            _apartSolved = true;
        }
        catch (Exception ex)
        {
            _apartFailure = ex;
        }
        finally
        {
            _pose = null;
        }
    }

    // world thread, the bones the solve moved then the followers hanging off them. a failed solve leaves the bones as
    // they were and this solver sticks to the slots from then on
    public Exception? FinishApart()
    {
        if (!_apartPending)
            return null;
        _apartPending = false;
        if (!_apartSolved)
        {
            _apartBroken = true;
            return _apartFailure ?? new InvalidOperationException("solve away from the slots did not run");
        }
        _apart.Apply();
        // copiers a copied leg runs at the end of its solve, now that the bones they copy are on the slots
        // nothing later in the solve reads what they write
        foreach (var leg in _apartCopies)
            leg.Copy();
        _apartCopies.Clear();
        RunBoneFollowers();
        return null;
    }

    private readonly List<CopiedLeg> _apartCopies = new();

    private void BuildApart()
    {
        _apartSeeds.Clear();
        void Add(Slot? bone)
        {
            if (bone != null && !bone.IsDestroyed)
                _apartSeeds.Add(bone);
        }
        foreach (var bone in _bones) Add(bone);
        foreach (var bone in _spine) Add(bone);
        foreach (var bone in _legExtraBones) Add(bone);
        foreach (var bone in _digiExtraBones) Add(bone);
        foreach (var bone in _lFingerRoots) Add(bone);
        foreach (var bone in _rFingerRoots) Add(bone);
        Add(_lThumbRoot); Add(_rThumbRoot); Add(_chestBone); Add(_neck);
        foreach (var digi in new[] { _lDigi, _rDigi })
        {
            if (digi == null)
                continue;
            Add(digi.Thigh); Add(digi.Knee); Add(digi.Hock); Add(digi.Ball); Add(digi.Toe);
            foreach (var bone in digi.OwnBones) Add(bone);
        }
        foreach (var side in new[] { _lSide, _rSide })
        {
            if (side == null)
                continue;
            Add(side.Thigh); Add(side.Knee); Add(side.Foot); Add(side.Toe);
            foreach (var bone in side.OwnBones) Add(bone);
        }
        foreach (var copied in new[] { _lCopied, _rCopied })
        {
            if (copied == null)
                continue;
            foreach (var bone in copied.Bones) Add(bone);
        }
        foreach (var node in GuessNodes) Add(_rig.TryGetBone(node));
        Add(_rig.Slot);
        _apart.Build(_apartSeeds, _rig.Slot);
    }

    private static void TakePoser(Slot? hand, ref PoserState into)
    {
        var poser = hand?.GetComponent<HandPoseDriver>();
        into = poser is { IsAssigned: true }
            ? new PoserState { Assigned = true, Forward = poser.HandForward, Up = poser.HandUp }
            : default;
    }

    private bool PoserOf(Slot? hand, out float3 forward, out float3 up)
    {
        if (_pose != null)
        {
            if (hand == null)
            {
                forward = up = default;
                return false;
            }
            if (!ReferenceEquals(hand, _lHand) && !ReferenceEquals(hand, _rHand))
                throw new InvalidOperationException("a solve away from the slots reached a hand it did not gather");
            var held = ReferenceEquals(hand, _lHand) ? _lPoser : _rPoser;
            forward = held.Forward;
            up = held.Up;
            return held.Assigned;
        }
        var poser = hand?.GetComponent<HandPoseDriver>();
        if (poser is { IsAssigned: true })
        {
            forward = poser.HandForward;
            up = poser.HandUp;
            return true;
        }
        forward = up = default;
        return false;
    }

    private float3? GuessForwardPosed()
    {
        var hips = _guess[0];
        var head = _guess[1];
        if (hips == null || head == null)
            return null;
        if (!RightLinePosed(_guess[2], _guess[3], out float3 right)
            && !RightLinePosed(_guess[4], _guess[5], out right)
            && !RightLinePosed(_guess[6], _guess[7], out right))
            return null;
        float3 up = Gp(head) - Gp(hips);
        if (up.LengthSquared < 1e-8f)
            up = float3.Up;
        up = up.Normalized;
        float3 forward = float3.Cross(up, right);
        forward.y = 0f;
        if (forward.LengthSquared < 1e-8f)
            return null;
        forward = forward.Normalized;
        if (ToeForwardPosed(out float3 toeForward) && float3.Dot(forward, toeForward) < 0f)
            forward = -forward;
        return SnapPosed(forward);
    }

    private bool RightLinePosed(Slot? left, Slot? right, out float3 dir)
    {
        dir = float3.Right;
        if (left == null || right == null)
            return false;
        float3 line = Gp(right) - Gp(left);
        line.y = 0f;
        if (line.LengthSquared < 1e-8f)
            return false;
        dir = line.Normalized;
        return true;
    }

    private bool ToeForwardPosed(out float3 dir)
    {
        dir = float3.Zero;
        float3 sum = float3.Zero;
        Accumulate(_guess[8], _guess[9]);
        Accumulate(_guess[10], _guess[11]);
        sum.y = 0f;
        if (sum.LengthSquared < 1e-8f)
            return false;
        dir = sum.Normalized;
        return true;

        void Accumulate(Slot? foot, Slot? toe)
        {
            if (foot == null || toe == null || foot.IsDestroyed || toe.IsDestroyed)
                return;
            float3 d = Gp(toe) - Gp(foot);
            d.y = 0f;
            if (d.LengthSquared > 1e-8f)
                sum += d.Normalized;
        }
    }

    private float3 SnapPosed(float3 forward)
    {
        var root = _rig.Slot;
        if (root == null || root.IsDestroyed || forward.LengthSquared < 1e-8f)
            return forward;
        float3 best = forward;
        float bestDot = -1f;
        TryAxis(float3.Forward);
        TryAxis(float3.Backward);
        TryAxis(float3.Left);
        TryAxis(float3.Right);
        const float OnAxisDot = 0.9848f;
        return bestDot > OnAxisDot ? best : forward;

        void TryAxis(float3 localAxis)
        {
            float3 axis = DirectionToGlobal(root, localAxis);
            axis.y = 0f;
            if (axis.LengthSquared < 1e-8f)
                return;
            axis = axis.Normalized;
            float dot = float3.Dot(axis, forward);
            if (dot > bestDot)
            {
                bestDot = dot;
                best = axis;
            }
        }
    }

    private void SolveBones(
        in Target headTarget,
        in Target pelvisTarget,
        in Target leftHand,
        in Target rightHand,
        in Target leftFoot,
        in Target rightFoot)
    {

        // bind pose first, measured fresh. the bones carry the current fit scale so lengths and standing metrics
        // match the rendered avatar -xlinka
        FixTransforms();
        MeasureBind();

        ComputeSolveOffset(in headTarget, in pelvisTarget, in leftFoot, in rightFoot);
        TurnSkeletonToSolveFrame();
        CaptureRest();

        _crouchLerp = 0f;
        if (GroundY.HasValue && _restHeadHeight > 1e-4f)
        {
            float standHeadY = GroundY.Value + _restHeadHeight;
            float drop = MathF.Max(0f, standHeadY - headTarget.Position.y);
            _crouchLerp = System.Math.Clamp(drop / (_restHeadHeight * 0.5f), 0f, 1f);
        }
        // arms ease into and out of a crouch over a few frames, not in step with a jumpy view
        _armCrouch += (_crouchLerp - _armCrouch) * (1f - MathF.Exp(-MathF.Max(DeltaTime, 0f) * 8f));

        _chestHeld = ChestHeld();
        SolveSpine(in headTarget, in pelvisTarget, in leftFoot, in rightFoot);
        ApplyChestGoal();
        TurnChestTowardHands(in leftHand, in rightHand, in headTarget);
        ApplyBreathing(in headTarget);

        // after the chest solve so arm axes follow its rotation -xlinka
        CaptureArmRest();

        // hand clearance cylinder follows the solved torso, translation turn crouch and gait settle
        // MeasureBind positions are the unsolved skeletons
        _curBodyCentre = (Gp(_spine[0]) + Gp(_spine[_spine.Count - 1])) * 0.5f;

        // arm side comes from its position not its label cos imports can swap the named sides, bloody things
        // hanging arms use body down for tilted poses and the flat frame is restored after solving
        // left = -1, right = +1 - xlinka
        float3 flatForward = _curBodyForward, flatRight = _curBodyRight;
        _hangDown = float3.Down;
        if (ArmsHangAlongBody && float3.Cross(SolveForward, SolveUp) is var bodyRight && bodyRight.LengthSquared > 1e-8f)
        {
            _curBodyForward = SolveForward;
            _curBodyRight = bodyRight.Normalized;
            _hangDown = -SolveUp;
        }
        float lArmSide = -1f, rArmSide = 1f;
        if (_lUpper != null && !_lUpper.IsDestroyed && _rUpper != null && !_rUpper.IsDestroyed)
        {
            float3 shoulderCentre = (Gp(_lUpper) + Gp(_rUpper)) * 0.5f;
            lArmSide = float3.Dot(Gp(_lUpper) - shoulderCentre, _curBodyRight) >= 0f ? 1f : -1f;
            rArmSide = float3.Dot(Gp(_rUpper) - shoulderCentre, _curBodyRight) >= 0f ? 1f : -1f;
        }
        SolveArm(BodyNode.LeftUpperArm, _lShoulder, _lUpper, _lLower, _lHand, _lUpperArmLen, _lLowerArmLen, _lShoulderLen, in leftHand, lArmSide);
        SolveArm(BodyNode.RightUpperArm, _rShoulder, _rUpper, _rLower, _rHand, _rUpperArmLen, _rLowerArmLen, _rShoulderLen, in rightHand, rArmSide);

        SolveLegsAndApplyAnimation(headTarget, pelvisTarget, leftHand, rightHand, leftFoot, rightFoot, lArmSide, rArmSide);
        _curBodyForward = flatForward;
        _curBodyRight = flatRight;
    }

    private void SolveLegsAndApplyAnimation(in Target head, in Target pelvis, in Target leftHand, in Target rightHand,
        in Target leftFoot, in Target rightFoot, float leftSide, float rightSide)
    {
        var source = BodyAnimation is { IsAvailable: true } active && _rig != null ? active : null;
        AnimatedHeadOffset = null;
        // Leave unkeyed legs until the hips are in their final position. A keyed leg needs the gait to blend over.
        bool solveLeftLast = source is { KeepsTracking: true, HasLeftLegPose: false };
        bool solveRightLast = source is { KeepsTracking: true, HasRightLegPose: false };
        if (!solveLeftLast)
            SolveLeg(_lHip, _lKnee, _lFoot, _lToe, _lToeRel, _lUpperLegLen, _lLowerLegLen, _bindLFootRot, in leftFoot);
        if (!solveRightLast)
            SolveLeg(_rHip, _rKnee, _rFoot, _rToe, _rToeRel, _rUpperLegLen, _rLowerLegLen, _bindRFootRot, in rightFoot);
        if (source == null || _rig == null) return;
        bool tracking = source.KeepsTracking;
        bool hipsPlaced = false;
        foreach (var node in DrivenNodes)
        {
            if (!source.Pose.TryGetValue(node, out var pose) || _rig.TryGetBone(node) is not { } bone) continue;
            if (tracking && node == BodyNode.Hips && PelvisWeight(pelvis) >= .999f && (!source.HipAnimated || AnimatedPelvisProvided)) continue;
            SetLr(bone, floatQ.Slerp(Lr(bone), pose.Rotation, pose.Weight).Normalized);
            if (pose.Position is { } position)
            {
                SetLp(bone, float3.Lerp(Lp(bone), position, pose.PositionWeight));
                hipsPlaced |= node == BodyNode.Hips && pose.PositionWeight >= .999f;
            }
        }
        // a seat puts the user at its sitting point, a sitting clip measures from the floor under it, so the animated
        // hips come to the seats height, the rest of the pose as the clip has it -xlinka
        if (hipsPlaced && source.HipAnimated && SitAnchor is { } anchor && _spine.Count > 0)
        {
            float3 up = DirectionToGlobal(_rig.Slot, float3.Up).Normalized;
            WriteGlobalPosition(_spine[0], Gp(_spine[0]) + up * float3.Dot(anchor - Gp(_spine[0]), up));
        }
        if (hipsPlaced && head.Valid && _spine.Count > 0)
            AnimatedHeadOffset = Gp(_spine[^1]) - head.Position;
        if (!tracking) return;

        // keep the authored stride and knee bend, lowest sole on the actual floor
        // capture BEFORE matching the head or moving the hips to a crouched view drives the animated legs straight
        // through the floor
        var groundedLeft = default(Target);
        var groundedRight = default(Target);
        if (source.ReplacesFeet && AnimatedGroundHeight != null)
        {
            // a foot the state handed to the animation stands where the clip puts it while a pose holds the view on the
            // animated head, floor or not. without one its stance is planted on the real floor like any animated leg -xlinka
            float? leftGround = !AnimatedLeftFootTracked && !(source.LeftFootAnimated && source.PoseHeld) && _lFoot != null
                ? AnimatedGroundHeight(Gp(_lFoot)) : null;
            float? rightGround = !AnimatedRightFootTracked && !(source.RightFootAnimated && source.PoseHeld) && _rFoot != null
                ? AnimatedGroundHeight(Gp(_rFoot)) : null;
            float leftSole = AnimatedSoleY(_lFoot, _lToe, LeftFootGroundClearance);
            float rightSole = AnimatedSoleY(_rFoot, _rToe, RightFootGroundClearance);
            float lowestSole = MathF.Min(leftSole, rightSole);
            groundedLeft = AnimatedFootTarget(_lFoot, _lKnee, leftGround, leftSole, lowestSole);
            groundedRight = AnimatedFootTarget(_rFoot, _rKnee, rightGround, rightSole, lowestSole);
        }
        floatQ leftToeRotation = (_lToe != null ? Gr(_lToe) : floatQ.Identity);
        floatQ rightToeRotation = (_rToe != null ? Gr(_rToe) : floatQ.Identity);

        // hips on tracking follow the head there, hips handed to the animation stay where it holds them
        if (AnimatedHeadTracked && _spine.Count > 0)
        {
            var headBone = _spine[^1];
            if (!source.HipAnimated || AnimatedPelvisProvided)
            {
                if (PelvisWeight(pelvis) < .999f) WriteGlobalPosition(_spine[0], Gp(_spine[0]) + head.Position - Gp(headBone));
                else
                {
                    CaptureRest();
                    SolveSpine(head, pelvis, leftFoot, rightFoot);
                }
            }
            if (!source.HeadAnimated)
                WriteHeadFacing(headBone, head.Rotation);
        }
        CaptureRest();
        if (leftHand.Valid && leftHand.PositionWeight > 0 && !source.LeftHandAnimated)
            SolveArm(BodyNode.LeftUpperArm, _lShoulder, _lUpper, _lLower, _lHand, _lUpperArmLen, _lLowerArmLen, _lShoulderLen, leftHand, leftSide);
        if (rightHand.Valid && rightHand.PositionWeight > 0 && !source.RightHandAnimated)
            SolveArm(BodyNode.RightUpperArm, _rShoulder, _rUpper, _rLower, _rHand, _rUpperArmLen, _rLowerArmLen, _rShoulderLen, rightHand, rightSide);
        if (solveLeftLast || (AnimatedLeftFootTracked && (!source.LeftFootAnimated || AnimatedLeftFootProvided)))
            SolveLeg(_lHip, _lKnee, _lFoot, _lToe, _lToeRel, _lUpperLegLen, _lLowerLegLen, _bindLFootRot, leftFoot);
        else if (groundedLeft.Valid)
        {
            SolveLeg(_lHip, _lKnee, _lFoot, _lToe, _lToeRel, _lUpperLegLen, _lLowerLegLen, _bindLFootRot, groundedLeft);
            if (_lToe != null) WriteGlobalRotation(_lToe, leftToeRotation);
        }
        if (solveRightLast || (AnimatedRightFootTracked && (!source.RightFootAnimated || AnimatedRightFootProvided)))
            SolveLeg(_rHip, _rKnee, _rFoot, _rToe, _rToeRel, _rUpperLegLen, _rLowerLegLen, _bindRFootRot, rightFoot);
        else if (groundedRight.Valid)
        {
            SolveLeg(_rHip, _rKnee, _rFoot, _rToe, _rToeRel, _rUpperLegLen, _rLowerLegLen, _bindRFootRot, groundedRight);
            if (_rToe != null) WriteGlobalRotation(_rToe, rightToeRotation);
        }
    }

    private float AnimatedSoleY(Slot? foot, Slot? toe, float clearance)
    {
        if (foot == null) return float.PositiveInfinity;
        float sole = Gp(foot).y - clearance;
        return toe == null ? sole : MathF.Min(sole, Gp(toe).y);
    }

    private Target AnimatedFootTarget(Slot? foot, Slot? knee, float? floor, float sole, float lowestSole)
    {
        if (foot == null || knee == null || !floor.HasValue || !float.IsFinite(lowestSole))
            return default;
        var position = Gp(foot);
        // keep a swinging foot's lift, only the lower foot is in contact
        float lift = MathF.Max(0f, sole - lowestSole);
        float offset = floor.Value + lift - sole;
        position.y += offset;
        var bend = Gp(knee) + float3.Up * offset;
        bend.y = MathF.Max(bend.y, floor.Value);
        return new Target
        {
            Valid = true,
            Position = position,
            Rotation = Gr(foot),
            PositionWeight = 1f,
            RotationWeight = 1f,
            HasBendGoal = true,
            BendGoal = bend,
        };
    }

    private void ComputeSolveOffset(in Target head, in Target pelvis, in Target lFoot, in Target rFoot)
    {
        float3 headPos = head.Position;
        float3 lFootRef = FootReference(in lFoot, _bindLFootPos - _bindHeadPos, headPos);
        float3 rFootRef = FootReference(in rFoot, _bindRFootPos - _bindHeadPos, headPos);
        float3 feetAvg = StrideFeet((lFootRef + rFootRef) * 0.5f, headPos);

        // pelvis counts by its position weight so easing in or out moves the frame smoothly
        float pelvisWeight = PelvisWeight(in pelvis);
        float3 up = headPos - feetAvg;
        if (pelvisWeight > 0f)
            up = float3.Lerp(up, headPos - pelvis.Position, pelvisWeight);
        if (up.LengthSquared < 1e-8f)
            up = float3.Up;
        up = up.Normalized;

        float3 headFwd = ForwardOf(head.Rotation * float3.Backward, head.Rotation * float3.Up, up);
        float3 lFwd = FootFacing(in lFoot, _bindLFootRot, up, headFwd);
        float3 rFwd = FootFacing(in rFoot, _bindRFootRot, up, headFwd);
        // never flip a foot-frame rotation, only bone rotations face backward by convention
        // on a quick spin the head leads a planted foot past a quarter turn and a flip turns the whole fucking body
        // -xlinka
        if (!lFoot.FootFrameRotation && float3.Dot(lFwd, headFwd) < 0f) lFwd = -lFwd;
        if (!rFoot.FootFrameRotation && float3.Dot(rFwd, headFwd) < 0f) rFwd = -rFwd;

        float3 sum = float3.Zero;
        if (pelvisWeight > 0f)
            sum += PelvisFacing(in pelvis, up) * pelvisWeight;
        // feet facing nearly opposite ways have no stable halfway, a fast turn on the spot gets there with one foot
        // stepped round
        // the head decides in that case
        float disagree = System.Math.Clamp((-float3.Dot(lFwd, rFwd) - 0.5f) / 0.4f, 0f, 1f);
        sum += float3.Lerp(SlerpDirection(lFwd, rFwd, 0.5f), headFwd, disagree);

        float3 forward = RejectUnit(sum, up);
        if (forward.LengthSquared < 1e-8f)
            forward = RejectUnit(headFwd, up);
        if (forward.LengthSquared < 1e-8f)
            forward = RejectUnit(_skeletonForward, up);
        if (forward.LengthSquared < 1e-8f)
            forward = RejectUnit(float3.Backward, up);
        if (forward.LengthSquared < 1e-8f)
            forward = float3.Cross(up, float3.Right).Normalized;

        SolveUp = up;
        SolveForward = forward;
        floatQ solveOrientation = BuildRotation(forward, up);
        floatQ skeletonOrientation = BuildRotation(_skeletonForward, _skeletonUp);
        SolveRotationOffset = (skeletonOrientation * solveOrientation.Inverse).Normalized;
        SolveEffectorCenter = pelvisWeight > 0f
            ? float3.Lerp((headPos + feetAvg) * 0.5f, pelvis.Position, pelvisWeight)
            : (headPos + feetAvg) * 0.5f;
        SolveSkeletonCenter = _bindHipsPos;

        float3 flat = forward;
        flat.y = 0f;
        _curBodyForward = flat.LengthSquared > 1e-8f ? flat.Normalized : _curBodyForward;
        float3 right = float3.Cross(_curBodyForward, float3.Up);
        _curBodyRight = right.LengthSquared > 1e-8f ? right.Normalized : float3.Right;
    }

    // the gaits feet swing their middle ahead of and behind the head every step, a frame on them rocks the body fore
    // and aft
    // walking the frame uses that middle eased over the stride, a run keeps its stance lean and a step loses its
    // swing
    // kept along the body so a turn never lags -xlinka
    private float3 StrideFeet(float3 feet, float3 headPos)
    {
        float3 off = feet - headPos;
        var along = new float3(float3.Dot(off, _curBodyRight), off.y, float3.Dot(off, _curBodyForward));
        float k = 1f - MathF.Exp(-MathF.Max(DeltaTime, 0f) / StrideFeetEase);
        if (!_strideFeetHeld)
            _strideFeetFirst = _strideFeet = along;
        _strideFeetFirst += (along - _strideFeetFirst) * k;
        _strideFeet += (_strideFeetFirst - _strideFeet) * k;
        _strideFeetHeld = true;
        float walking = GroundY.HasValue ? System.Math.Clamp(LocomotionWeight, 0f, 1f) : 0f;
        if (walking <= 0f)
            return feet;
        float3 eased = headPos + _curBodyRight * _strideFeet.x + float3.Up * _strideFeet.y + _curBodyForward * _strideFeet.z;
        return float3.Lerp(feet, eased, walking);
    }

    private static float PelvisWeight(in Target pelvis)
        => pelvis.Valid ? System.Math.Clamp(pelvis.PositionWeight, 0f, 1f) : 0f;

    // body-frame rotation faces its own forward
    // a bone rotation faces the bone-local direction that was skeleton forward at bind, same as a bone-rotation foot
    private float3 PelvisFacing(in Target pelvis, float3 up)
    {
        if (pelvis.BodyFrameRotation)
            return ForwardOf(pelvis.Rotation * float3.Backward, pelvis.Rotation * float3.Up, up);
        floatQ boneToBind = _bindHipsRot.Inverse;
        return ForwardOf(pelvis.Rotation * (boneToBind * _skeletonForward), pelvis.Rotation * (boneToBind * _skeletonUp), up);
    }

    private floatQ PelvisBoneRotation(in Target pelvis)
        => pelvis.BodyFrameRotation ? (pelvis.Rotation * _skeletonFrameFlatInv * _bindHipsRot).Normalized : pelvis.Rotation;

    // bone rotation -> foot-frame rotation so tracked and other feet blend the same way. uses the last solves bind
    // measurement
    public floatQ FootFrameFromBone(bool left, floatQ boneRotation)
        => (boneRotation * (left ? _bindLFootRot : _bindRFootRot).Inverse * _skeletonFrameFlatInv.Inverse).Normalized;

    // foot position for the solve frame, its target when driven else the bind foots offset from the bind head hung
    // under the live head
    // so an undriven pair still gives an upright frame
    private static float3 FootReference(in Target foot, float3 bindOffsetFromHead, float3 headPos)
    {
        if (foot.Valid && foot.PositionWeight > 1e-3f)
            return foot.Position;
        return headPos + bindOffsetFromHead;
    }

    // foot-frame rotation faces its own forward, a bone rotation faces the bone-local bind skeleton forward and only
    // counts with rotation weight
    // anything else faces with the head
    private float3 FootFacing(in Target foot, floatQ bindFootRot, float3 up, float3 headFwd)
    {
        if (!foot.Valid)
            return headFwd;
        if (foot.FootFrameRotation)
            return ForwardOf(foot.Rotation * float3.Backward, foot.Rotation * float3.Up, up);
        if (foot.RotationWeight <= 1e-3f)
            return headFwd;
        floatQ boneToBind = bindFootRot.Inverse;
        float3 f = foot.Rotation * (boneToBind * _skeletonForward);
        float3 u = foot.Rotation * (boneToBind * _skeletonUp);
        return ForwardOf(f, u, up);
    }

    // facing that holds up when the frame pitches vertical
    // forward blended toward the frames up, or -up whichever leans forward, by how far forward already points along
    // up
    private static float3 ForwardOf(float3 forward, float3 frameUp, float3 up)
    {
        if (forward.LengthSquared < 1e-8f)
            return frameUp;
        forward = forward.Normalized;
        if (frameUp.LengthSquared < 1e-8f)
            return forward;
        frameUp = frameUp.Normalized;
        float vertical = float3.Dot(forward, up);
        float3 candidate = vertical > 0f ? -frameUp : frameUp;
        return SlerpDirection(forward, candidate, MathF.Abs(vertical));
    }

    private static float3 SlerpDirection(float3 a, float3 b, float t)
    {
        if (a.LengthSquared < 1e-8f) return b;
        if (b.LengthSquared < 1e-8f) return a;
        a = a.Normalized;
        b = b.Normalized;
        float dot = System.Math.Clamp(float3.Dot(a, b), -1f, 1f);
        if (dot > 0.9995f)
            return float3.Lerp(a, b, t).Normalized;
        if (dot < -0.9995f)
            return t < 0.5f ? a : b;
        float angle = MathF.Acos(dot);
        float3 axis = float3.Cross(a, b).Normalized;
        return floatQ.AxisAngleRad(axis, angle * System.Math.Clamp(t, 0f, 1f)) * a;
    }

    private static float3 RejectUnit(float3 v, float3 axis)
    {
        float3 r = v - axis * float3.Dot(v, axis);
        return r.LengthSquared > 1e-8f ? r.Normalized : float3.Zero;
    }

    // hips take the inverse solve offset and sit at the effector centre, every other bone follows on its bind offset
    // solving in world from here equals solving in the bind frame and turning back, every step below is relative
    // -xlinka
    private void TurnSkeletonToSolveFrame()
    {
        floatQ turn = SolveRotationOffset.Inverse;
        var hips = _spine[0];
        WriteGlobalRotation(hips, (turn * _bindHipsRot).Normalized);
        WriteGlobalPosition(hips, SolveEffectorCenter + turn * (_bindHipsPos - SolveSkeletonCenter));
    }

    // CHEST TRACKER
    // the ribcage takes the trackers turn about the spine, all of it, whatever else holds the body. the trunk bends
    // through the trackers point only while the hips are free: tracked hips and the view already hold the trunk at its
    // own length between them, a point of its own could only pull the head off the view or the hips off their tracker.
    // its lean comes off the bend for the same reason - xlinka
    private const float ChestPinMost = 0.25f;        // of the spines reach, the most a chest tracker moves the chest
    private const int ChestPinPasses = 8;
    private const float ChestTwistNeckShare = 0.5f;  // of the ribcages turn, the neck turns halfway back to the head

    private float ChestHeld()
    {
        var target = ChestTarget;
        if (!target.Valid || _trackedChest < 1 || _trackedChest >= _spine.Count - 1)
            return 0f;
        return System.Math.Clamp(MathF.Max(target.PositionWeight, target.RotationWeight), 0f, 1f);
    }

    // top is the last joint the trunk solve held, the neck base where the neck pivots, else the head. loose is how much
    // the hips are left to the solve, 0 with a tracker turning them
    private void PinChest(int top, float loose)
    {
        int c = _trackedChest;
        var target = ChestTarget;
        float weight = System.Math.Clamp(target.PositionWeight, 0f, 1f) * loose;
        if (_chestHeld <= 0f || weight <= 1e-4f || c < 1 || c >= top)
            return;

        float3 root = _spineJoints[0], end = _spineJoints[top], free = _spineJoints[c];
        float3 pin = float3.Lerp(free, target.Position, weight);
        float3 pull = pin - free;
        float most = SpineReach * ChestPinMost;
        if (pull.Length > most)
            pin = free + pull * (most / pull.Length);

        float below = 0f, above = 0f;
        for (int i = 0; i < c; i++)
            below += _spineLengths[i];
        for (int i = c; i < top; i++)
            above += _spineLengths[i];
        // moved by what lies between the reach of where it is and the reach of where it is asked, so a trunk the solve
        // left a hair off its own lengths never shifts the chest by itself
        bool oneBelow = c == 1, oneAbove = top - c == 1;
        pin = free + Reachable(pin, free, root, below, oneBelow, end, above, oneAbove)
            - Reachable(free, free, root, below, oneBelow, end, above, oneAbove);

        ChestFabrik(0, c, root, pin);
        ChestFabrik(c, top, _spineJoints[c], end);
    }

    // the nearest point the spine can put the chest on. one bone on a side reaches only its own length, more bones
    // anything up to theirs. a trunk already stretched between its ends has nowhere to go and keeps the solves chest
    // - xlinka
    private static float3 Reachable(float3 want, float3 free, float3 root, float below, bool oneBelow, float3 end, float above, bool oneAbove)
    {
        float3 span = end - root;
        float d = span.Length;
        if (d < 1e-6f || d >= below + above - 1e-5f)
            return free;
        float3 along = span / d;
        float3 near = oneBelow ? OnSphere(root, want, below) : Within(root, want, below);
        if (Fits(near, end, above, oneAbove))
            return near;
        near = oneAbove ? OnSphere(end, want, above) : Within(end, want, above);
        if (Fits(near, root, below, oneBelow))
            return near;
        // on the circle where both reaches meet, the closest point of it to where the chest was asked to be. a point
        // asked for near the middle of the circle names no side of it, a jittering puck there would swing the chest
        // round, so it only leaves where the solve had it as far as the ask sits out from the middle
        float a = (below * below - above * above + d * d) / (2f * d);
        float h = below * below - a * a;
        if (h <= 0f)
            return free;
        float radius = MathF.Sqrt(h);
        float3 middle = root + along * a;
        float3 had = free - middle;
        had -= along * float3.Dot(had, along);
        float3 side = want - middle;
        side -= along * float3.Dot(side, along);
        float3 held = had.LengthSquared > 1e-12f ? middle + had.Normalized * radius : free;
        float away = side.Length;
        if (away < 1e-6f)
            return held;
        return float3.Lerp(held, middle + side * (radius / away), System.Math.Clamp(away / radius, 0f, 1f));
    }

    private static bool Fits(float3 point, float3 anchor, float reach, bool exact)
    {
        float distance = float3.Distance(point, anchor);
        return exact ? MathF.Abs(distance - reach) <= 1e-4f : distance <= reach + 1e-4f;
    }

    private static float3 Within(float3 anchor, float3 point, float reach)
    {
        float3 away = point - anchor;
        float length = away.Length;
        return length > reach && length > 1e-6f ? anchor + away * (reach / length) : point;
    }

    private static float3 OnSphere(float3 anchor, float3 point, float reach)
    {
        float3 away = point - anchor;
        float length = away.Length;
        return length > 1e-6f ? anchor + away * (reach / length) : point;
    }

    // plain FABRIK on part of the spine joints, the bend side kept from where the joints already are
    private void ChestFabrik(int from, int to, float3 root, float3 end)
    {
        for (int pass = 0; pass < ChestPinPasses; pass++)
        {
            _spineJoints[to] = end;
            for (int i = to - 1; i > from; i--)
                _spineJoints[i] = Toward(_spineJoints[i + 1], _spineJoints[i], _spineLengths[i]);
            _spineJoints[from] = root;
            for (int i = from; i < to; i++)
                _spineJoints[i + 1] = Toward(_spineJoints[i], _spineJoints[i + 1], _spineLengths[i]);
        }
    }

    private static float3 Toward(float3 anchor, float3 point, float length)
    {
        float3 away = point - anchor;
        float distance = away.Length;
        return distance > 1e-6f ? anchor + away * (length / distance) : point;
    }

    // the turn about the trunk between the ribcage as the spine aimed it and the tracker, given in full to the ribcage,
    // growing up the spine below it and half of it to the neck. each bone turns about its own line so no joint leaves
    // where the spine put it, and every bone is put back on its own turn first since its parent just turned under it
    private void TwistChest()
    {
        int c = _trackedChest;
        var target = ChestTarget;
        float weight = System.Math.Clamp(target.RotationWeight, 0f, 1f);
        if (_chestHeld <= 0f || weight <= 1e-4f || c < 1 || c >= _spine.Count - 1)
            return;
        int n = _spine.Count;
        for (int i = 0; i < n; i++)
        {
            _twistFrom[i] = Gr(_spine[i]);
            _twistAxes[i] = i < n - 1 ? Gp(_spine[i + 1]) - Gp(_spine[i]) : float3.Zero;
        }
        float3 axis = _twistAxes[c];
        if (axis.LengthSquared < 1e-10f)
            return;
        axis = axis.Normalized;
        floatQ delta = (target.Rotation.Normalized * _twistFrom[c].Inverse).Normalized;
        float turn = WrapPi(2f * MathF.Atan2(delta.x * axis.x + delta.y * axis.y + delta.z * axis.z, delta.w)) * weight;
        if (MathF.Abs(turn) < 1e-5f)
            return;
        for (int i = 1; i < n; i++)
        {
            float share = i < c ? (float)i / c
                : i == n - 1 ? 0f
                : ReferenceEquals(_spine[i], _neck) ? ChestTwistNeckShare
                : 1f;
            floatQ rotation = _twistFrom[i];
            float3 own = _twistAxes[i];
            if (share > 0f && own.LengthSquared > 1e-10f)
                rotation = floatQ.AxisAngleRad(own.Normalized, turn * share) * rotation;
            WriteGlobalRotation(_spine[i], rotation.Normalized);
        }
    }

    // the chest turned to face the goal, the share of the turn growing up the spine from the hips to the chest, then the
    // head given its facing back. the turn is the chests forward swung onto the line to the goal - xlinka
    private void ApplyChestGoal()
    {
        var goal = ChestGoal;
        if (!goal.Valid || goal.PositionWeight <= 1e-4f || ChestBone() is not { } chest)
            return;
        int top = _spine.IndexOf(chest);
        if (top < 1)
            return;
        ChestFrame(out float3 forward, out _);
        float3 to = goal.Position - Gp(chest);
        if (to.LengthSquared < 1e-8f || forward.LengthSquared < 1e-8f)
            return;
        var head = _spine[^1];
        floatQ headRotation = Gr(head);
        floatQ turn = FabrikSolver.FromToRotation(forward.Normalized, to.Normalized);
        float weight = System.Math.Clamp(goal.PositionWeight, 0f, 1f);
        float total = top * (top + 1) * 0.5f;
        for (int i = 1; i <= top; i++)
        {
            var bone = _spine[i];
            floatQ share = floatQ.Slerp(floatQ.Identity, turn, weight * i / total);
            WriteGlobalRotation(bone, (share * Gr(bone)).Normalized);
        }
        if (!ReferenceEquals(head, chest))
            WriteGlobalRotation(head, headRotation);
    }

    private void TurnChestTowardHands(in Target leftHand, in Target rightHand, in Target headTarget)
    {
        float follow = ChestFollowHands * (1f - _chestHeld);
        if (follow <= 1e-4f || ChestBone() is not { } chest)
            return;

        float3 chestPos = Gp(chest);
        float3 axis = TrunkAxis(chestPos);

        float yawSum = 0f, totalW = 0f;
        AccumulateHandYaw(in leftHand, chestPos, axis, _lUpper, ref yawSum, ref totalW);
        AccumulateHandYaw(in rightHand, chestPos, axis, _rUpper, ref yawSum, ref totalW);
        if (totalW < 1e-4f)
            return;

        float yaw = System.Math.Clamp(yawSum / totalW * follow, -MaxChestYaw, MaxChestYaw);
        if (MathF.Abs(yaw) < 1e-4f)
            return;

        WriteGlobalRotation(chest, floatQ.AxisAngleRad(axis, yaw) * Gr(chest));
        WriteHeadFacing(_spine[_spine.Count - 1], headTarget.Rotation);
    }

    // a chest turn about the line up to the head bone leaves the head where the spine put it. turn it about world up and
    // the head swings off the view sideways whenever the body isnt upright, 10 cm lying on your back moving your arms
    // -xlinka
    private float3 TrunkAxis(float3 chestPos)
    {
        float3 up = Gp(_spine[^1]) - chestPos;
        return up.LengthSquared > 1e-8f ? up.Normalized : SolveUp;
    }

    private void ApplyBreathing(in Target headTarget)
    {
        // a tracked chest breathes on its own
        float weight = BreathingWeight * (1f - _chestHeld);
        if (weight <= 1e-4f || ChestBone() is not { } chest)
            return;

        float t = TimeSeconds * (MathF.PI * 2f / BreathPeriodSeconds);
        float breath = MathF.Sin(t) + 0.35f * MathF.Sin(t * 2f + 0.8f);
        float angle = breath * BreathPitchRad * weight;
        if (MathF.Abs(angle) < 1e-5f)
            return;

        var head = _spine[^1];
        float3 headPos = Gp(head);
        WriteGlobalRotation(chest, floatQ.AxisAngleRad(_curBodyRight, angle) * Gr(chest));
        // head is under the chest and just inherited the pitch, put it back on the view
        KeepHeadAt(headPos, chest);
        WriteHeadFacing(head, headTarget.Rotation);
    }

    // a pitch at the chest carries the head off the view by the whole chest to head length, 2 cm every breath on a big
    // avatar. the bone under the head swings it back. what that cant reach is the span the bend took off the trunk,
    // a few mm, and the hips give that up like they do for a crouch -xlinka
    private void KeepHeadAt(float3 headPos, Slot turned)
    {
        int n = _spine.Count;
        if (n < 2)
            return;
        if (n >= 3 && !ReferenceEquals(_spine[n - 2], turned))
        {
            var neck = _spine[n - 2];
            float3 pivot = Gp(neck);
            float3 from = Gp(_spine[n - 1]) - pivot, to = headPos - pivot;
            if (from.LengthSquared > 1e-10f && to.LengthSquared > 1e-10f)
                WriteGlobalRotation(neck, (FabrikSolver.FromToRotation(from, to) * Gr(neck)).Normalized);
        }
        float3 left = headPos - Gp(_spine[n - 1]);
        if (left.LengthSquared > 1e-10f)
            WriteGlobalPosition(_spine[0], Gp(_spine[0]) + left);
    }

    // the hands angle round the trunk axis, measured square to it so a body lying down reads the same as one standing
    private void AccumulateHandYaw(in Target hand, float3 chestPos, float3 axis, Slot? upper, ref float yawSum, ref float totalW)
    {
        float w = hand.Valid ? System.Math.Clamp(hand.PositionWeight, 0f, 1f) : 0f;
        if (w < 1e-4f || upper == null || upper.IsDestroyed)
            return;

        float3 toHand = hand.Position - chestPos;
        float3 neutral = Gp(upper) - chestPos;
        toHand -= axis * float3.Dot(toHand, axis);
        neutral -= axis * float3.Dot(neutral, axis);
        if (neutral.LengthSquared < 1e-6f)
            return;

        // on the chests axis the angle is noise and straight across from the hands side it wraps, both would jump the
        // bone
        // fade the yaw out through both
        float near = SmoothStep(ChestYawNearStart, ChestYawNearFull, toHand.Length / neutral.Length);
        float yaw = near > 0f ? MathF.Atan2(float3.Dot(axis, float3.Cross(neutral, toHand)), float3.Dot(neutral, toHand)) : 0f;
        yaw *= near * (1f - SmoothStep(MathF.PI - ShoulderYawWrapBand, MathF.PI, MathF.Abs(yaw)));
        yawSum += yaw * w;
        totalW += w;
    }

    private void HipsFromFeet(in Target lFoot, in Target rFoot, out float3 hipsPos, out floatQ hipTilt)
    {
        var hips = _spine[0];
        hipsPos = Gp(hips);
        hipTilt = floatQ.Identity;
        if (_lHip == null || _rHip == null || _lHip.IsDestroyed || _rHip.IsDestroyed
            || _lFoot == null || _rFoot == null || _lFoot.IsDestroyed || _rFoot.IsDestroyed)
            return;

        float3 lUpper = Gp(_lHip);
        float3 rUpper = Gp(_rHip);
        float3 lApprox = lUpper + FootTravel(in lFoot, Gp(_lFoot)) * HipFollowFootFraction;
        float3 rApprox = rUpper + FootTravel(in rFoot, Gp(_rFoot)) * HipFollowFootFraction;

        hipsPos += (lApprox + rApprox) * 0.5f - (lUpper + rUpper) * 0.5f;
        float3 from = rUpper - lUpper;
        float3 to = rApprox - lApprox;
        if (from.LengthSquared > 1e-8f && to.LengthSquared > 1e-8f)
            hipTilt = FabrikSolver.FromToRotation(from, to);
    }

    private static float3 FootTravel(in Target foot, float3 footBone)
    {
        if (!foot.Valid)
            return float3.Zero;
        float w = System.Math.Clamp(foot.PositionWeight, 0f, 1f);
        return (foot.Position - footBone) * w;
    }

    private void SolveSpine(in Target headTarget, in Target pelvisTarget, in Target leftFoot, in Target rightFoot)
    {
        int n = _spine.Count;
        float3 headPos = headTarget.Position;

        // the neck takes its share of the views pitch about its own base and the trunk solves to that base, a look
        // down bends the neck and leaves the chest where it stood behind the head. the bones still stand at rest
        // here, turned to the solve frame -xlinka
        bool pivots = NeckPivot && NeckPivots();
        float3 restNeck = pivots ? Gp(_spine[n - 1]) - Gp(_spine[n - 2]) : float3.Zero;
        float3 restSpan = Gp(_spine[n - 1]) - Gp(_spine[0]);
        float3 bentNeck = float3.Zero;

        // use the solve's spine length here or the lean limit won't hold -xlinka
        float pelvisWeight = PelvisWeight(in pelvisTarget);
        if (pelvisWeight < 1f && GroundY.HasValue && _restHeadHeight > 1e-4f && _restStandHeight > 1e-4f)
        {
            float minHeadY = GroundY.Value + _restStandHeight * CrouchHipsMinFraction
                + SpineReach * MathF.Cos(CrouchMaxLean);
            headPos.y = MathF.Max(headPos.y, minHeadY);
        }

        float3 hipsPos;
        float3 hipsForward = SolveForward;
        if (pelvisWeight >= 1f)
        {
            hipsPos = pelvisTarget.Position;
            if (pivots)
                BendNeckOver(restNeck, restSpan, hipsPos, headPos, headTarget.Rotation, out bentNeck);
        }
        else
        {
            HipsFromFeet(in leftFoot, in rightFoot, out hipsPos, out floatQ hipTilt);
            hipsForward = floatQ.AxisAngleRad(SolveUp, PelvisYaw)
                * (floatQ.Slerp(floatQ.Identity, hipTilt, HipLineFollow) * SolveForward);

            float hold = System.Math.Clamp(LocomotionWeight, 0f, 1f) * HipsHoldUnderHead;
            if (hold > 1e-4f)
            {
                float3 stand = headPos + SolveRotationOffset.Inverse * (_bindHipsPos - _bindHeadPos) - hipsPos;
                stand.y = 0f;
                hipsPos += stand * hold;
            }

            // head has priority on the spine, hips past the chains reach get pulled toward the head
            // a head close enough to fold the spine past its slack pushes the hips down so the crouch goes to the
            // knees -xlinka
            float reach = SpineReach;
            float3 toHead = headPos - hipsPos;
            float dist = toHead.Length;
            if (dist > reach && dist > 1e-6f)
                hipsPos = headPos - toHead * (reach / dist);
            else if (dist < reach)
            {
                hipsPos = PushAlong(hipsPos, headPos, -SolveUp, reach);
            }
            // hips that hang off the head sit back by what the bent neck moved its base, the body stays under the
            // neck and not under a head that only leaned out over it -xlinka
            if (pivots)
                hipsPos += BendNeckOver(restNeck, restSpan, hipsPos, headPos, headTarget.Rotation, out bentNeck);

            float crouchedY = hipsPos.y;
            hipsPos += LocomotionOffset;

            if (GroundY.HasValue)
            {
                float legLen = System.Math.Max(_lUpperLegLen + _lLowerLegLen, _rUpperLegLen + _rLowerLegLen);
                float stand = _restStandHeight > 1e-4f ? _restStandHeight : legLen * 0.9f;
                if (stand > 1e-4f)
                {
                    float maxHipsY = GroundY.Value + stand + SoleDrop;
                    float minHipsY = GroundY.Value + stand * CrouchHipsMinFraction;
                    // a leg that cant fold, thigh many times its shin or a digitigrade span, would pin the hips at
                    // standing height and kill the crouch dead -xlinka
                    minHipsY = MathF.Min(MathF.Max(minHipsY, FoldedLegHipsFloor(GroundY.Value)), GroundY.Value + stand * FoldedFloorMostOfStand);
                    hipsPos.y = System.Math.Clamp(hipsPos.y, minHipsY, maxHipsY);

                    float placed = PlaceCrouchedHips(ref hipsPos, headPos, crouchedY, minHipsY, maxHipsY);
                    // the crouch placement stands the hips back on the reach and leaves the strides dip behind. it
                    // comes
                    // back as the crouch lets go, else a head riding that dip comes down on hips that never took it
                    // -xlinka
                    if (placed > 0f)
                        hipsPos.y = System.Math.Clamp(hipsPos.y + LocomotionOffset.y * (1f - placed), minHipsY, maxHipsY);
                }
            }

            // stride rise and fall, hips drop as far as the planted feet need
            // the head bone rides that and the sideways shift, the view never does -xlinka
            float reachDrop = EaseReachDrop(LegReachDrop(hipsPos, in leftFoot, in rightFoot));
            hipsPos.y -= reachDrop;
            // spine is at full length so dropping hips take the head down, the heads allowed offset from the view
            // caps the hip drop
            // zero in a headset -xlinka
            float headRoom = HeadHoldsView ? 0f : MathF.Max(HeadBobVertical, 0f) * (HeadBobWalkShare
                + (1f - HeadBobWalkShare) * System.Math.Clamp(RunBlend, 0f, 1f));
            hipsPos.y = MathF.Max(hipsPos.y, headPos.y - reach - headRoom);
            float follow = HeadHoldsView ? 0f : MathF.Max(HeadFollowBody, 0f) * (1f - pelvisWeight);
            if (follow > 1e-4f)
            {
                float before = (headPos - hipsPos).Length;
                float3 ride = new float3(LocomotionOffset.x, 0f, LocomotionOffset.z) * follow;
                float sideways = ride.Length;
                float cap = MathF.Max(HeadBobHorizontal, 0f);
                if (sideways > cap)
                    ride *= cap / sideways;
                ride.y = System.Math.Clamp((LocomotionOffset.y - reachDrop) * follow, -headRoom, headRoom);
                headPos += ride;
                // the head rides only as far as the hips really went. past them it shortens the spine and a spine
                // built near straight folds the neck flat to make up the length, a bit more every bloody step -xlinka
                float keep = MathF.Min(before, reach);
                if ((headPos - hipsPos).Length < keep)
                    headPos = PushAlong(headPos, hipsPos, SolveUp, keep);
            }
            if (pelvisWeight > 0f)
                hipsPos = float3.Lerp(hipsPos, pelvisTarget.Position, pelvisWeight);

            // stop at rest reach, a dead straight chain is singular and a millimetre less span buckles a joint to its
            // limit. a pivoting neck holds the trunk to its own reach below the neck base -xlinka
            float3 spanTop = headPos - bentNeck;
            float spanReach = pivots ? _trunkRestChord : reach;
            float3 spineSpan = spanTop - hipsPos;
            float spanLength = spineSpan.Length;
            if (spanLength > spanReach && spanLength > 1e-6f)
            {
                if (HeadHoldsView)
                    hipsPos = float3.Lerp(hipsPos, spanTop - spineSpan * (spanReach / spanLength), 1f - pelvisWeight);
                else
                    headPos = float3.Lerp(headPos, hipsPos + spineSpan * (spanReach / spanLength) + bentNeck, 1f - pelvisWeight);
            }
        }

        // a tracker on the hips of a body taller or shorter than its wearer squeezes or stretches the spine between it
        // and the head, the neck folds back and the chest buckles and shakes like hell. so the hips give way along the
        // trunk and the legs take it, same as with no tracker - xlinka
        if (HipsTracked && HeadHoldsView && pelvisWeight > 0f)
        {
            float3 top = pivots ? headPos - bentNeck : headPos;
            float length = pivots ? _trunkRestChord : SpineReach;
            float3 down = hipsPos - top;
            if (length > 1e-5f && down.LengthSquared > 1e-10f)
                hipsPos = float3.Lerp(hipsPos, top + down.Normalized * length, pelvisWeight);
        }

        WriteGlobalPosition(_spine[0], hipsPos);
        UpdateHeldFootReach();

        for (int i = 0; i < n; i++)
            _spineJoints[i] = Gp(_spine[i]);
        _spineJoints[0] = hipsPos;

        if (pivots)
        {
            // hips to the neck base solved on their own, the neck then reaches from that base to the head
            int m = n - 1;
            for (int i = 0; i < m; i++)
                _trunkJoints[i] = _spineJoints[i];
            for (int i = 0; i < m - 1; i++)
                _trunkLengths[i] = _spineLengths[i];
            SolveSpineChain(_trunkJoints, _trunkRest, _trunkLengths, m, hipsPos, headPos - bentNeck);
            for (int i = 0; i < m; i++)
                _spineJoints[i] = _trunkJoints[i];
            _spineJoints[n - 1] = headPos;
        }
        else
        {
            SolveSpineChain(_spineJoints, _spineRestJoints, _spineLengths, n, hipsPos, headPos);
        }

        float pelvisTurn = pelvisWeight > 0f ? System.Math.Clamp(pelvisTarget.RotationWeight, 0f, 1f) : 0f;

        if (_chestHeld > 0f)
            PinChest(pivots ? n - 2 : n - 1, 1f - pelvisTurn);
        FabrikSolver.ReconcilePinnedEnds(_spineJoints, _spineLengths, hipsPos, headPos);

        // pelvis turns the hips before the bones above are aimed. turn it last and the upper body swings off the head
        // target. a turned or rolled pelvis has moved the bone above it, so that one aims from where it really is -xlinka
        bool rolled = pelvisTurn < 1f && MathF.Abs(PelvisRoll) > 1e-5f;
        for (int i = 0; i < n - 1; i++)
        {
            var bone = _spine[i];
            MaybeWritePosition(bone, _spineJoints[i]);
            float3 start = i > 0 && (pelvisTurn > 0f || rolled) ? Gp(bone) : _spineJoints[i];
            ApplySpineSwing(bone, _spineJoints[AimJoint(i)] - start, i == 0 ? hipsForward : SolveForward);
            if (i == 0 && pelvisTurn > 0f)
                WriteGlobalRotation(bone, floatQ.Slerp(Gr(bone), PelvisBoneRotation(in pelvisTarget), pelvisTurn).Normalized);
            if (i == 0 && rolled)
                WriteGlobalRotation(bone, (floatQ.AxisAngleRad(_curBodyForward, PelvisRoll * (1f - pelvisTurn)) * Gr(bone)).Normalized);
        }

        TwistChest();

        // a chest tracker says where the shoulders point, the strides wind-up would only fight it
        float windUp = ChestYaw * (1f - pelvisTurn) * (1f - _chestHeld);
        if (MathF.Abs(windUp) > 1e-5f && ChestBone() is { } chestBone)
            WriteGlobalRotation(chestBone, (floatQ.AxisAngleRad(TrunkAxis(Gp(chestBone)), windUp) * Gr(chestBone)).Normalized);

        // view yaw, pitch and roll over the head bones authored offset from the body facing
        var head = _spine[n - 1];
        MaybeWritePosition(head, _spineJoints[n - 1]);

        floatQ headRotation = headTarget.Rotation;
        if (MathF.Abs(HeadBobRoll) > 1e-5f)
        {
            float3 axis = headRotation * float3.Backward;
            if (axis.LengthSquared > 1e-8f)
                headRotation = floatQ.AxisAngleRad(axis.Normalized, HeadBobRoll) * headRotation;
        }

        ShareHeadTurn(head, headRotation, pelvisTurn);
        WriteHeadFacing(head, headRotation);
    }

    // joints come in at rest with the root at its place. the rest chain swung about the root onto the target, so a
    // target at rest reach gets the built shape untouched, FABRIK only works when the span really shortens -xlinka
    private void SolveSpineChain(float3[] joints, float3[] rest, float[] lengths, int count, float3 root, float3 target)
    {
        float3 restChord = joints[count - 1] - root;
        float3 aim = target - root;
        if (restChord.LengthSquared > 1e-10f && aim.LengthSquared > 1e-10f)
        {
            floatQ onto = FabrikSolver.FromToRotation(restChord, aim);
            for (int i = 1; i < count; i++)
                joints[i] = root + onto * (joints[i] - root);
        }
        for (int i = 0; i < count; i++)
            rest[i] = joints[i];

        // cone limit per vertebra, unconstrained FABRIK folds the spine into a fucking hairpin on a crouch
        // the stiffness pull below is a soft bias and cant stop a fold -xlinka
        FabrikSolver.SolveChain(joints, lengths, target, _spineLimits, SolveForward,
            iterations: 12, tolerance: 0.001f);

        // stiffness, pull interior joints toward the rest shape sized to the span so the spine resists over-bending
        // stiffer low for lumbar, looser high for thoracic
        float total = 0f;
        for (int i = 0; i < count - 1; i++)
            total += lengths[i];
        if (SpineStiffness > 0f && count > 2 && total > 1e-5f)
        {
            float restSpan = (rest[count - 1] - root).Length;
            float size = restSpan > 1e-6f ? (target - root).Length / restSpan : 1f;
            float cum = 0f;
            for (int i = 1; i < count - 1; i++)
            {
                cum += lengths[i - 1];
                float frac = cum / total;
                float3 shaped = root + (rest[i] - root) * size;
                float w = System.Math.Clamp(SpineStiffness * (1f - StiffnessTaper * frac), 0f, 1f);
                joints[i] = float3.Lerp(joints[i], shaped, w);
            }
        }

        FabrikSolver.ReconcilePinnedEnds(joints, lengths, root, target);
    }

    // a spine bone built on top of the next, a millimetre of segment, has no direction worth reading. the solve turns
    // it any old way frame to frame and the hips flip half a turn on a crouch, so it aims past to the next joint far
    // enough off to have one - xlinka
    private const float ShortSpineShare = 0.02f;   // of the whole spine

    private int AimJoint(int i)
    {
        int j = i + 1;
        float span = _spineLengths[i];
        float least = _spineTotalLength * ShortSpineShare;
        while (span < least && j < _spine.Count - 1)
        {
            span += _spineLengths[j];
            j++;
        }
        return j;
    }

    private bool NeckPivots()
        => _neck is { IsDestroyed: false } neck && _spine.Count >= 3 && ReferenceEquals(_spine[^2], neck);

    // share of the views pitch the neck takes at its base, the skull takes the rest on top of it
    private const float NeckPitchShare = 0.6f;
    private const float NeckFlexMost = 0.9f;     // rad (~52 deg) forward off its rest
    private const float NeckExtendMost = 0.5f;   // rad (~29 deg) back

    // the rest neck carried by the swing that takes the rest spine from the hips onto the head, then bent. returns
    // how far that moved the neck base, what hips hung off the head sit back by
    private float3 BendNeckOver(float3 restNeck, float3 restSpan, float3 hips, float3 head, floatQ view, out float3 bent)
    {
        float3 span = head - hips;
        float3 aimed = restSpan.LengthSquared > 1e-10f && span.LengthSquared > 1e-10f
            ? FabrikSolver.FromToRotation(restSpan, span) * restNeck
            : restNeck;
        bent = BendNeck(aimed, view);
        return aimed - bent;
    }

    // the rest neck tilted toward where the view looks by a share of its pitch off the bodys level
    private float3 BendNeck(float3 restNeck, floatQ view)
    {
        float3 look = view * float3.Backward;
        if (look.LengthSquared < 1e-8f || restNeck.LengthSquared < 1e-10f)
            return restNeck;
        look = look.Normalized;
        float pitch = MathF.Asin(System.Math.Clamp(-float3.Dot(look, SolveUp), -1f, 1f));
        float bend = System.Math.Clamp(pitch * NeckPitchShare, -NeckExtendMost, NeckFlexMost);
        if (MathF.Abs(bend) < 1e-4f)
            return restNeck;
        float3 ahead = RejectUnit(ForwardOf(look, view * float3.Up, SolveUp), SolveUp);
        if (ahead.LengthSquared < 1e-8f)
            ahead = RejectUnit(SolveForward, SolveUp);
        if (ahead.LengthSquared < 1e-8f)
            return restNeck;
        // turning about up x ahead takes up toward ahead
        float3 axis = float3.Cross(SolveUp, ahead);
        if (axis.LengthSquared < 1e-10f)
            return restNeck;
        return floatQ.AxisAngleRad(axis.Normalized, bend) * restNeck;
    }

    // a head turn on the body is shared down the spine, chest about a fifth, neck half of whats left, head the rest
    // each is a twist about the bones own line so no joint leaves where the spine put it. all of it on the head gives
    // an owl turn on a still neck -xlinka
    private const float HeadTurnChestShare = 0.2f;
    private const float HeadTurnNeckShare = 0.5f;    // of what the chest leaves
    private const float HeadTurnChestMost = 0.35f;   // rad
    private const float HeadTurnNeckMost = 0.6f;     // rad

    private void ShareHeadTurn(Slot head, floatQ lookRotation, float pelvisTurn)
    {
        if (head == null || head.IsDestroyed)
            return;
        floatQ turn = (lookRotation * _skeletonFrameFlatInv * _bindHeadRot * Gr(head).Inverse).Normalized;
        float yaw = WrapPi(2f * MathF.Atan2(turn.x * SolveUp.x + turn.y * SolveUp.y + turn.z * SolveUp.z, turn.w));
        if (MathF.Abs(yaw) < 1e-4f)
            return;
        float left = yaw;
        if (pelvisTurn < 1f && _chestHeld < 1f && ChestBone() is { } chest)
        {
            float share = System.Math.Clamp(yaw * HeadTurnChestShare * (1f - pelvisTurn) * (1f - _chestHeld), -HeadTurnChestMost, HeadTurnChestMost);
            TwistSpineBone(chest, share);
            left -= share;
        }
        if (_neck != null && !_neck.IsDestroyed)
            TwistSpineBone(_neck, System.Math.Clamp(left * HeadTurnNeckShare, -HeadTurnNeckMost, HeadTurnNeckMost));
    }

    // about the line to the head bone, not to the next bone, so the head stays on the view
    private void TwistSpineBone(Slot bone, float angle)
    {
        int i = _spine.IndexOf(bone);
        if (i < 0 || i >= _spine.Count - 1 || MathF.Abs(angle) < 1e-5f)
            return;
        float3 axis = Gp(_spine[^1]) - Gp(bone);
        if (axis.LengthSquared < 1e-10f)
            return;
        WriteGlobalRotation(bone, (floatQ.AxisAngleRad(axis.Normalized, angle) * Gr(bone)).Normalized);
    }

    // a fully folded digitigrade leg is still this long, hips below it put the planted foot through the floor, the
    // spine bends for the difference
    // bones are at rest here so the hip joints height over the hips is its own
    private float FoldedLegHipsFloor(float ground)
    {
        if (_spine.Count == 0)
            return float.MinValue;
        float hipsAt = Gp(_spine[0]).y;
        if (DigitigradeBlend < 0.5f)
        {
            // a thigh far longer than its shin folds past the ankle, low hips put the knee through the floor even on
            // a plain leg
            // assumes the foot under the hip and a knee a fifth of the thigh thick
            float LongThigh(Slot? hip, float thigh, float shin, float drawn, float clearance)
            {
                if (hip == null || drawn <= 0f || thigh <= shin * 1.25f)
                    return float.MinValue;
                float lift = clearance - thigh * drawn * 0.2f;
                float span = (MathF.Sqrt(lift * lift + (2f - drawn) * drawn * (thigh * thigh - shin * shin)) - lift) / (2f - drawn);
                return ground + clearance + span - (Gp(hip).y - hipsAt);
            }
            return MathF.Max(LongThigh(_lHip, _lUpperLegLen, _lLowerLegLen, _lDrawnThigh, LeftFootGroundClearance),
                LongThigh(_rHip, _rUpperLegLen, _rLowerLegLen, _rDrawnThigh, RightFootGroundClearance));
        }
        float Floor(DigitigradeLeg? leg, float clearance)
        {
            if (leg == null || !LegAlive(leg))
                return float.MinValue;
            return ground + clearance + DigitigradeSolver.MinSpan(in leg.Shape) - (Gp(leg.Thigh).y - hipsAt);
        }
        return MathF.Max(Floor(_lDigi, LeftFootGroundClearance), Floor(_rDigi, RightFootGroundClearance));
    }

    private float PlaceCrouchedHips(ref float3 hipsPos, float3 headPos, float crouchedY, float minY, float maxY)
    {
        float length = SpineReach;
        float weight = SmoothStep(CrouchLeanStart, CrouchLeanFull, _crouchLerp);
        if (weight <= 1e-4f || length < 1e-4f)
            return 0f;

        float standY = MathF.Max(maxY - SoleDrop, minY);
        float drop = MathF.Max(0f, standY - System.Math.Clamp(crouchedY, minY, standY));
        float shift = drop * MathF.Max(MoveBodyBackWhenCrouching, 0f) * weight;
        float3 horizontal = new float3(headPos.x - hipsPos.x, 0f, headPos.z - hipsPos.z)
            + _curBodyForward * shift;
        float maxHorizontal = length * MathF.Sin(CrouchMaxLean);
        float distance = horizontal.Length;
        if (distance > maxHorizontal)
            horizontal *= maxHorizontal / distance;

        float height = MathF.Sqrt(MathF.Max(length * length - horizontal.LengthSquared, 0f));
        float y = System.Math.Clamp(headPos.y - height, minY, maxY);
        float vertical = headPos.y - y;
        if (vertical < height)
        {
            float needed = MathF.Sqrt(MathF.Max(length * length - vertical * vertical, 0f));
            float ahead = float3.Dot(horizontal, _curBodyForward);
            float3 lateral = horizontal - _curBodyForward * ahead;
            float forward = MathF.Sqrt(MathF.Max(needed * needed - lateral.LengthSquared, 0f));
            horizontal = lateral + _curBodyForward * MathF.Max(ahead, forward);
            distance = horizontal.Length;
            if (distance > maxHorizontal)
                horizontal *= maxHorizontal / distance;
        }
        hipsPos = new float3(headPos.x - horizontal.x, y, headPos.z - horizontal.z);
        return weight;
    }

    private float SpineReach => _spineRestChord > 1e-5f ? _spineRestChord : _spineTotalLength;

    // read right after the hips are placed, while the leg joints still hang unturned
    // eased, the gait sizes strides from it and a real head never holds still
    private void UpdateHeldFootReach()
    {
        if (!HeadHoldsView || !GroundY.HasValue || _lHip == null || _rHip == null || _lHip.IsDestroyed || _rHip.IsDestroyed)
        {
            HeldFootReach = 0f;
            return;
        }
        float leg = MathF.Max(LegReach(true), LegReach(false)) * MathF.Max(MaxStretch, 1f);
        float rise = MathF.Max(Gp(_lHip).y - LeftFootGroundClearance, Gp(_rHip).y - RightFootGroundClearance)
            - GroundY.Value;
        float reach = MathF.Sqrt(MathF.Max(leg * leg - rise * rise, leg * leg * HeldReachLeast * HeldReachLeast));
        HeldFootReach = HeldFootReach <= 0f
            ? reach
            : HeldFootReach + (reach - HeldFootReach) * (1f - MathF.Exp(-MathF.Max(DeltaTime, 0f) / HeldReachEase));
    }

    private const float HeldReachLeast = 0.15f;   // of the stretched leg, for hips too high to reach the floor at all
    private const float HeldReachEase = 0.25f;    // s

    private const float CrouchLeanStart = 0.08f;   // crouch amount the chest starts leaning out at
    private const float CrouchLeanFull = 0.35f;    // and leans fully by

    private float LegReachDrop(float3 hipsPos, in Target leftFoot, in Target rightFoot)
    {
        if (_spine.Count == 0)
            return 0f;
        float3 hipsNow = Gp(_spine[0]);
        float dip = StrideDip * System.Math.Clamp(LocomotionWeight, 0f, 1f) * (1f - _crouchLerp);
        float drop = MathF.Max(LegDrop(_lHip, _lFoot, LegReach(true), hipsPos, hipsNow, in leftFoot, dip),
            LegDrop(_rHip, _rFoot, LegReach(false), hipsPos, hipsNow, in rightFoot, dip));
        return MathF.Min(drop, _restStandHeight * MaxReachDrop);
    }

    // share of the drop the reach circle gives over the foots spread -xlinka
    private const float StrideDip = 0.45f;
    private const float HeadBobWalkShare = 0.3f;   // share of the full head bob a walk gets, a run gets all of it

    private float LegDrop(Slot? hip, Slot? foot, float length, float3 hipsPos, float3 hipsNow, in Target target, float dip)
    {
        if (hip == null || foot == null || hip.IsDestroyed || foot.IsDestroyed || !target.Valid || length < 1e-4f)
            return 0f;
        // a lifted foot releases the hips within the first few frames of its swing
        float weight = System.Math.Clamp(target.PositionWeight, 0f, 1f) * MathF.Max(1f - 8f * target.StepLift, 0f);
        if (weight < 1e-4f)
            return 0f;
        // measured on the bind leg the skeleton still holds here, a leg at rest keeps its rest reach
        float rest = float3.Distance(Gp(hip), Gp(foot));
        float limit = MathF.Min(rest + (length - rest) * 0.5f, length * 0.995f);
        float3 joint = hipsPos + (Gp(hip) - hipsNow);
        float3 d = target.Position - joint;
        float flat = MathF.Sqrt(d.x * d.x + d.z * d.z);
        float height = MathF.Sqrt(MathF.Max(limit * limit - flat * flat, limit * limit * 0.04f));
        float need = MathF.Min(joint.y - (target.Position.y + height), limit - height);
        need = MathF.Max(need, (limit - height) * dip);
        return need > 0f ? need * weight : 0f;
    }

    // a copied leg reaches as far as its two limbs, not the proxy it copies
    private float LegReach(bool left)
    {
        var copied = left ? _lCopied : _rCopied;
        if (copied != null && copied.Alive)
            return copied.Reach;
        return left ? _lUpperLegLen + _lLowerLegLen : _rUpperLegLen + _rLowerLegLen;
    }

    // a foots pull switches on at landing and off at lift, a frame or two either way at a run
    // unsmoothed that steps the hips 10+ cm in one frame, horrible. eased on the frame clock a planted leg runs a
    // hair
    // long for those frames -xlinka
    private float EaseReachDrop(float target)
    {
        float dt = DeltaTime;
        if (dt <= 1e-6f)
            return _reachDrop;
        float omega = 2f / ReachDropSmoothTime;
        float x = omega * dt;
        float decay = 1f / (1f + x + 0.48f * x * x + 0.235f * x * x * x);
        float change = _reachDrop - target;
        float carry = (_reachDropVelocity + omega * change) * dt;
        _reachDropVelocity = (_reachDropVelocity - omega * carry) * decay;
        _reachDrop = MathF.Max(target + (change + carry) * decay, 0f);
        return _reachDrop;
    }

    private Slot? ChestBone() => _chestBone is { IsDestroyed: false } chest ? chest : null;

    // the spine bone the shoulders hang from, past a neck they might hang off, else the top of the spine below the
    // neck
    // never the neck itself, ChestFollowHands and the breath would turn the neck while the shoulders stood still
    private Slot? FindChestBone()
    {
        if (_spine.Count < 3)
            return null;
        var head = _spine[_spine.Count - 1];
        Slot? anchor = null;
        foreach (var bone in new[] { _lShoulder, _lUpper, _rShoulder, _rUpper })
        {
            if (bone != null && !bone.IsDestroyed)
            {
                anchor = bone;
                break;
            }
        }
        for (var cursor = anchor?.Parent; cursor != null && !ReferenceEquals(cursor, _spine[0]); cursor = cursor.Parent)
        {
            if (!ReferenceEquals(cursor, _neck) && !ReferenceEquals(cursor, head) && _spine.Contains(cursor))
                return cursor;
        }
        for (int i = _spine.Count - 2; i >= 1; i--)
        {
            if (!ReferenceEquals(_spine[i], _neck))
                return _spine[i];
        }
        return null;
    }

    // smallest non-negative move along dir, unit, that puts point exactly `distance` from anchor, unchanged when
    // theres none
    private static float3 PushAlong(float3 point, float3 anchor, float3 dir, float distance)
    {
        if (dir.LengthSquared < 1e-8f)
            return point;
        dir = dir.Normalized;
        float3 v = anchor - point;
        float b = float3.Dot(v, dir);
        float c = v.LengthSquared - distance * distance;
        float disc = b * b - c;
        if (disc < 0f)
            return point;
        float t = b + MathF.Sqrt(disc);
        if (t <= 0f)
            return point;
        return point + dir * t;
    }

    // to (-pi, pi]
    private static float WrapPi(float a)
    {
        while (a > MathF.PI) a -= 2f * MathF.PI;
        while (a < -MathF.PI) a += 2f * MathF.PI;
        return a;
    }

    private const float AuthoredHangMinExtension = 0.7f;
    // cosine of the arms angle from the skeletons down axis, 35 degrees -xlinka
    private const float AuthoredHangMinDrop = 0.82f;

    // pair decision from the bind pose in MeasureBind. per arm mixes two idles, per frame flips with the gait
    // must point down AND be extended, a frozen gesture still reads as downward -xlinka
    private bool _authoredArmsHang;

    private bool ArmBindIsHang(Slot? upper, Slot? hand, float reach)
    {
        if (upper == null || hand == null || upper.IsDestroyed || hand.IsDestroyed || reach <= 1e-4f)
            return false;
        float3 toHand = Gp(hand) - Gp(upper);
        float length = toHand.Length;
        if (length < 1e-4f || length < AuthoredHangMinExtension * reach)
            return false;
        return float3.Dot(toHand / length, _skeletonUp) < -AuthoredHangMinDrop;
    }

    private float3 NaturalArmHang(float3 root, float armReach, float side)
    {
        // relaxed hang, nearly straight, elbow ~20 deg, hand just clear of the thigh and a little forward
        // pulling the hand in to 3/4 reach bends the elbow past 80 deg and sticks it out sideways, the shit arms-out
        // pose -xlinka
        return root
            + _hangDown * (armReach * 0.955f)
            + _curBodyRight * (side * armReach * 0.14f)
            + _curBodyForward * (armReach * 0.12f);
    }

    // hand spacing turns the hang out about the body forward so the whole arm clears a wide body, elbow and all
    private float3 SpreadHang(float3 root, float3 end, float side)
    {
        if (HandSpread <= 1e-4f)
            return end;
        float3 axis = float3.Cross(_hangDown, _curBodyRight * side);
        return axis.LengthSquared > 1e-8f
            ? root + floatQ.AxisAngleRad(axis.Normalized, HandSpread) * (end - root)
            : end;
    }

    private float3 ProceduralArm(bool isLeft, float3 root, float3 hangEnd, float upperLen, float lowerLen, float side,
        out float3 elbow)
    {
        ref var motion = ref (isLeft ? ref _leftHand : ref _rightHand);
        float reach = upperLen + lowerLen;
        float crouch = _armCrouch;
        float air = System.Math.Clamp(AirBlend, 0f, 1f);
        float run = System.Math.Clamp(RunBlend, 0f, 1f) * (1f - crouch);
        float weight = System.Math.Clamp(HandMotionWeight, 0f, 1f);

        float drive = System.Math.Clamp(isLeft ? LeftArmDrive : RightArmDrive, -1f, 1f);
        float amplitude = MathF.Max(ArmSwingAmplitude, 0f) * System.Math.Clamp(ArmSwingWeight, 0f, 1f)
            * (1f - (1f - CrouchSwingDamp) * crouch) * (1f - air);
        float bias = CrouchArmLift * crouch + AirArmLift * air;
        // swings go a little further back than forward
        float target = bias + drive * amplitude * (drive > 0f ? 0.75f : 1f);

        float3 restOffset = float3.Zero;
        if (IdleWeight > 1e-3f && SwayWeight > 1e-3f)
        {
            float t = TimeSeconds;
            float phase = side > 0f ? 0.7f : 0f;
            restOffset = new float3(
                MathF.Sin(t * 0.37f + phase) * 0.020f,
                MathF.Sin(t * 0.53f + phase) * 0.014f,
                MathF.Sin(t * 0.31f + phase) * 0.018f) * (IdleWeight * SwayWeight);
        }
        var accel = new float3(BodyAcceleration.x * side, BodyAcceleration.y, BodyAcceleration.z);
        motion.Step(target, ArmSwingFrequency, ArmDamping, in accel, reach, in restOffset, DeltaTime);

        float swing = bias + (motion.Swing - bias) * weight;
        float swung = amplitude > 1e-3f ? System.Math.Clamp((swing - bias) / amplitude, -1f, 1f) : 0f;

        float3 hang = hangEnd - root;
        float distance = hang.Length;
        if (distance < 1e-5f || upperLen < 1e-5f || lowerLen < 1e-5f)
        {
            elbow = root + _hangDown * upperLen;
            return root + _hangDown * (reach * 0.97f);
        }
        float3 hangDir = hang / distance;
        distance = System.Math.Clamp(distance, MathF.Min(MathF.Abs(upperLen - lowerLen) + reach * 0.02f, reach * 0.995f), reach * 0.995f);
        float shoulderAngle = MathF.Acos(System.Math.Clamp(
            (upperLen * upperLen + distance * distance - lowerLen * lowerLen) / (2f * upperLen * distance), -1f, 1f));
        float restBend = MathF.PI - MathF.Acos(System.Math.Clamp(
            (upperLen * upperLen + lowerLen * lowerLen - distance * distance) / (2f * upperLen * lowerLen), -1f, 1f));

        float followThrough = System.Math.Clamp(-motion.SwingVelocity * WalkForearmLag, -0.2f, 0.3f) * weight;
        float walkBend = restBend + WalkElbowFollow * MathF.Max(swing - bias, 0f) + followThrough;
        float runBend = MathF.Max(restBend, RunElbowBend + RunElbowPump * swung);
        float bend = System.Math.Clamp(walkBend + (runBend - walkBend) * run + CrouchElbowBend * crouch + 0.35f * air,
            0f, 2.4f);

        // down toward forward = turn about down x forward
        float3 swingAxis = float3.Cross(_hangDown, _curBodyForward);
        swingAxis = swingAxis.LengthSquared > 1e-8f ? swingAxis.Normalized : _curBodyRight;
        float3 upperDir = floatQ.AxisAngleRad(swingAxis, swing - shoulderAngle) * hangDir;
        if (run > 1e-3f)
        {
            float3 outAxis = float3.Cross(upperDir, _curBodyRight * side);
            if (outAxis.LengthSquared > 1e-8f)
                upperDir = floatQ.AxisAngleRad(outAxis.Normalized, RunElbowOut * run) * upperDir;
        }
        float3 bendAxis = float3.Cross(upperDir, _curBodyForward);
        bendAxis = bendAxis.LengthSquared > 1e-6f ? bendAxis.Normalized : swingAxis;
        float3 forearmDir = floatQ.AxisAngleRad(bendAxis, bend) * upperDir;
        if (run > 1e-3f)
            forearmDir = floatQ.AxisAngleRad(float3.Up, side * RunHandCross * run * MathF.Max(swung, 0f)) * forearmDir;

        elbow = root + upperDir * upperLen;
        float3 hand = elbow + forearmDir * lowerLen;
        hand += (_curBodyRight * (motion.Offset.x * side) - _hangDown * motion.Offset.y + _curBodyForward * motion.Offset.z)
            * (reach * weight);

        // KEEP THE HAND OUT OF THE BODY. -xlinka
        float lateral = float3.Dot(hand - _curBodyCentre, _curBodyRight) * side;
        if (_torsoHalfWidth > 1e-4f && lateral < _torsoHalfWidth)
            hand += _curBodyRight * ((_torsoHalfWidth - lateral) * side);
        return hand;
    }

    // procedural elbow side, eased toward the computed pole as the hand target takes over the arm
    private static float3 BlendProceduralPole(float3 root, float3 goal, float3 pole, float3 elbow, float handWeight)
    {
        float3 limb = goal - root;
        if (limb.LengthSquared < 1e-8f)
            return pole;
        float3 axis = limb.Normalized;
        if (!TryPerpendicular(elbow - root, axis, out float3 own))
            return pole;
        float distance = MathF.Max((pole - root).Length, 1e-3f);
        if (!TryPerpendicular(pole - root, axis, out float3 solved))
            return root + own * distance;
        return root + SwivelToward(axis, own, solved, System.Math.Clamp(handWeight, 0f, 1f)) * distance;
    }

    private floatQ NaturalHandRotation(Slot? lower, Slot? hand, float3 forearmDir, float side)
    {
        // rigging poses don't define a relaxed wrist orientation -xlinka
        bool posed = PoserOf(hand, out float3 poserForward, out float3 poserUp);
        if (!_authoredArmsHang && posed && forearmDir.LengthSquared > 1e-8f)
            return HandPoseHelper.FrameRotation(forearmDir, _curBodyRight * side)
                * HandPoseHelper.FrameRotation(poserForward, poserUp).Inverse;

        if (lower != null && hand != null
            && _restRot.TryGetValue(lower, out var lowerRest)
            && _restRot.TryGetValue(hand, out var handRest))
        {
            // keep authored wrist pose against the solved forearm, a fresh frame assumes a hand axis imported hands
            // hardly ever share -xlinka
            return Gr(lower) * (lowerRest.Inverse * handRest);
        }

        if (forearmDir.LengthSquared < 1e-8f)
            forearmDir = float3.Down;
        forearmDir = forearmDir.Normalized;

        float3 inward = _curBodyRight * -side;
        if (inward.LengthSquared < 1e-8f)
            inward = float3.Right * -side;

        return BuildRotation(forearmDir, inward.Normalized);
    }

    // local -Z along forward, local +Y rolled toward up
    // not floatQ.LookRotation, its bloody basis convention doesnt match avatar body/proxy slots
    private static floatQ BuildRotation(float3 forward, float3 up)
    {
        if (forward.LengthSquared < 1e-8f)
            return floatQ.Identity;
        forward = forward.Normalized;

        floatQ q1 = FabrikSolver.FromToRotation(float3.Backward, forward);
        float3 curUp = q1 * float3.Up;
        float3 upProj = up - forward * float3.Dot(up, forward);
        if (upProj.LengthSquared < 1e-6f)
            return q1;
        // a half turn needs an axis and only forward keeps forward where q1 put it
        // a world-up fallback flips the whole solve frame end for end when forward is a little off +Z
        floatQ q2 = FabrikSolver.FromToRotation(curUp, upProj.Normalized, forward);
        return q2 * q1;
    }

    private void SolveArm(BodyNode rootNode, Slot? shoulder, Slot? upper, Slot? lower, Slot? hand,
        float upperLen, float lowerLen, float shoulderLen, in Target handTarget, float side)
    {
        if (upper == null || lower == null || hand == null
            || upper.IsDestroyed || lower.IsDestroyed || hand.IsDestroyed)
            return;

        // a missing hand source still needs a solved arm
        // FixTransforms just restored the bind pose, skipping shows it until a target returns
        Target target = handTarget.Valid ? handTarget : new Target { Rotation = floatQ.Identity };
        // a pose with no turn in it, all zeros or a device that reported before it was posed, would write a zero
        // rotation onto the wrist so keep the rest turn instead
        float turnLength = target.Rotation.x * target.Rotation.x + target.Rotation.y * target.Rotation.y
            + target.Rotation.z * target.Rotation.z + target.Rotation.w * target.Rotation.w;
        if (turnLength < 0.25f || !float.IsFinite(turnLength))
        {
            target.Rotation = floatQ.Identity;
            target.RotationWeight = 0f;
        }
        float3 root = Gp(upper);

        // position weight blends the goal from a NATURAL hang, down the body frame not the authored bind, to the
        // full IK target so an untracked arm rests at the side
        // 0 on desktop with no controller = clean hang, 1 = full IK on the tracked hand -xlinka
        float pw = System.Math.Clamp(target.PositionWeight, 0f, 1f);
        LimbRestPose restPose = rootNode == BodyNode.LeftUpperArm ? _lArmRest : _rArmRest;
        float armReach = upperLen + lowerLen;
        float3 restEnd = _authoredArmsHang && restPose.Valid
            ? root + restPose.RootToEnd
            : NaturalArmHang(root, armReach, side);
        restEnd = SpreadHang(root, restEnd, side);

        // an arm not fully on its hand target is the leg-driven pendulum, built from the hang as shoulder and elbow
        // angles
        // its elbow is the bend the tracked arm eases away from -xlinka
        bool procedural = pw < 0.999f && armReach > 1e-4f;
        float3 proceduralElbow = default;
        if (procedural)
            restEnd = ProceduralArm(rootNode == BodyNode.LeftUpperArm, root, restEnd, upperLen, lowerLen, side,
                out proceduralElbow);

        float3 goalPos = float3.Lerp(restEnd, target.Position, pw);

        // gated by ShoulderWeight * pw, an untracked arm at pw=0 keeps its rest shoulder, else both clavicles
        // collapse inward toward the hang goal and stack the hands at the bloody chest -xlinka
        if (shoulder != null && !shoulder.IsDestroyed && shoulderLen > 1e-4f
            && _restDir.TryGetValue(shoulder, out var shoulderRestDir)
            && _restRot.TryGetValue(shoulder, out var shoulderRestRot))
        {
            float3 shoulderPos = Gp(shoulder);
            // an arm straight and still short of its hand takes more of the clavicles swing, turned toward the hand
            // itself like straining for the reach. at the plain aim a hand at 120% overhead falls 1.6 cm further
            // short
            float strain = SmoothStep(ArmStretchStart, ArmStraightAt, float3.Distance(root, goalPos) / MathF.Max(armReach, 1e-4f));
            float share = ShoulderWeight + MathF.Max(ShoulderStrainWeight - ShoulderWeight, 0f) * strain;
            float gate = System.Math.Clamp(share * pw, 0f, 1f);
            // with a tracked elbow only move the clavicle beyond arm reach then allow stretch - xlinka
            if (target.HasBendGoal)
                gate = ReachingShoulder(shoulder, shoulderPos, shoulderRestDir, shoulderRestRot, root, goalPos, shoulderLen + armReach,
                    armReach, side, pw, ref strain);
            if (gate > 1e-4f)
            {
                float3 toGoal = goalPos - shoulderPos;
                if (toGoal.LengthSquared > 1e-6f)
                {
                    // close in, a small hand move is a big turn of the line to it
                    float toHand = toGoal.Length / MathF.Max(armReach, 1e-4f);
                    gate *= SmoothStep(ShoulderNearStart, ShoulderNearFull, toHand);
                    var shoulderSwing = ComputeShoulderSwing(shoulderRestDir, shoulderPos, goalPos, shoulderLen + armReach,
                        side, gate, strain);
                    WriteGlobalRotation(shoulder, shoulderSwing * shoulderRestRot);
                    root = Gp(upper);
                }
            }
        }

        // elbow pole about shoulder->goal, body and hand vote, authored rest bend for small swings, an elbow tracker
        // overrides both
        // the clavicles line after its swing is the shoulders input to the vote
        float3 shoulderAxis = shoulder != null && !shoulder.IsDestroyed ? root - Gp(shoulder) : float3.Zero;
        shoulderAxis = shoulderAxis.LengthSquared > 1e-10f ? shoulderAxis.Normalized : _curBodyRight * side;
        HandAxes handAxes = rootNode == BodyNode.LeftUpperArm ? _lHandAxes : _rHandAxes;
        float3 pole = ComputeArmPole(root, goalPos, in restPose, upperLen + lowerLen, side, shoulderAxis,
            in handAxes, in target, out var poleDebug);
        if (procedural)
            pole = BlendProceduralPole(root, goalPos, pole, proceduralElbow, pw);
        if (rootNode == BodyNode.LeftUpperArm)
            LeftArmPole = poleDebug;
        else
            RightArmPole = poleDebug;

        // a tracked elbow is the real one, the arm only grows past reach and straightens when the real one does
        float stretch = target.HasBendGoal
            ? System.Math.Clamp(float3.Distance(root, goalPos) / MathF.Max(armReach, 1e-4f), 1f, MathF.Max(ArmMaxStretch, 1f))
            : ArmStretchAt(float3.Distance(root, goalPos), armReach);
        upperLen *= stretch;
        lowerLen *= stretch;
        if (rootNode == BodyNode.LeftUpperArm)
            SetArmLength(ref _lArmLength, upper, lower, hand, stretch);
        else
            SetArmLength(ref _rArmLength, upper, lower, hand, stretch);
        FabrikSolver.SolveTwoBone(root, pole, goalPos, upperLen, lowerLen, out var mid, out var end);
        // an elbow tracker gives the real elbow position
        if (target.HasBendGoal)
            (side > 0f ? ref _rightSwivel : ref _leftSwivel).UpperValid = false;
        else
            EaseFoldedElbow(ref (side > 0f ? ref _rightSwivel : ref _leftSwivel), root, goalPos, upperLen, lowerLen, armReach, ref mid, ref end);

        // both arm bones need the same bend plane or the elbow twists -xlinka
        float3 bendNormal = float3.Cross(end - root, mid - root);
        if (bendNormal.LengthSquared < 1e-10f)
            bendNormal = float3.Cross(goalPos - root, pole - root);
        MaybeWritePosition(upper, root);
        ApplyArmSwing(upper, mid - root, restPose.PlaneNormal, bendNormal);
        MaybeWritePosition(lower, mid);
        ApplyArmSwing(lower, end - mid, restPose.PlaneNormal, bendNormal);
        MaybeWritePosition(hand, end);

        // weight 0 uses a natural wrist frame not authored rest, loads of imports store a T/A-pose wrist roll ffs
        float rw = System.Math.Clamp(target.RotationWeight, 0f, 1f);
        floatQ restHandRot = NaturalHandRotation(lower, hand, end - mid, side);
        floatQ handRot = floatQ.Slerp(restHandRot, target.Rotation, rw);

        // relax the parent first then set the wrists world rotation
        // the other way round the forearm roll lands on the solved wrist and shoves it off the tracked target
        ApplyTwistRelax(lower, hand, end - mid, handRot);
        WriteGlobalRotation(hand, handRot);
    }

    // shoulder yaw uses hand bearing in the chest frame and fades toward vertical reaches
    // move the shoulder only enough to bring the hand back within arm reach - xlinka
    private float ReachingShoulder(Slot shoulder, float3 shoulderPos, float3 restDir, floatQ restRot, float3 root, float3 goalPos,
        float span, float armReach, float side, float pw, ref float strain)
    {
        float before = float3.Distance(root, goalPos);
        if (before <= armReach || pw <= 1e-4f)
            return 0f;
        strain = 1f;
        floatQ full = ComputeShoulderSwing(restDir, shoulderPos, goalPos, span, side, 1f, 1f);
        float3 upperLocal = Gr(shoulder).Inverse * (root - shoulderPos);
        float reached = float3.Distance(goalPos, shoulderPos + (full * restRot) * upperLocal);
        if (reached >= armReach || before - reached < 1e-5f)
            return pw;
        return pw * System.Math.Clamp((before - armReach) / (before - reached), 0f, 1f);
    }

    private floatQ ComputeShoulderSwing(float3 restDir, float3 shoulderPos, float3 goalPos, float span, float side, float gate,
        float strain)
    {
        float3 toGoal = goalPos - shoulderPos;
        if (toGoal.LengthSquared < 1e-10f || restDir.LengthSquared < 1e-10f)
            return floatQ.Identity;
        ChestFrame(out float3 forward, out float3 up);
        float3 outward = float3.Cross(forward, up) * side;
        float3 v = toGoal.Normalized;
        float vu = float3.Dot(v, up);
        float bearing = WrapPi(MathF.Atan2(float3.Dot(v, outward), float3.Dot(v, forward)) - QuarterTurn * 0.5f);
        float yaw = bearing * (1f - MathF.Min(MathF.Abs(vu), 1f)) + QuarterTurn * 0.5f;
        float give = ShoulderEase(yaw, QuarterTurn * 0.5f - ShoulderYawForward, QuarterTurn * 0.5f + ShoulderYawBack, true)
            - QuarterTurn * 0.5f;
        // straight behind and in the bearing wraps from one end of the give to the other and a hand crossing that
        // line
        // chucks the shoulder 5.6 cm in a frame, so it lets go to rest through there
        give *= 1f - SmoothStep(MathF.PI - ShoulderYawWrapBand, MathF.PI, MathF.Abs(bearing));
        float3 across = goalPos - (shoulderPos - outward * span);
        float lift = ShoulderEase(MathF.Atan2(float3.Dot(across, up), float3.Dot(across, outward)),
            -ShoulderPitchDown, ShoulderPitchUp, false);

        float rf = float3.Dot(restDir, forward), ro = float3.Dot(restDir, outward), ru = float3.Dot(restDir, up);
        float restYaw = MathF.Atan2(ro, rf);
        float restPitch = MathF.Atan2(ru, MathF.Sqrt(rf * rf + ro * ro));
        float yawNow = restYaw + give;
        float pitchNow = restPitch + lift;
        if (strain > 1e-4f)
        {
            float vf = float3.Dot(v, forward), vo = float3.Dot(v, outward);
            float goalYaw = MathF.Atan2(vo, vf);
            float towardYaw = System.Math.Clamp(goalYaw, restYaw - ShoulderYawForward, restYaw + ShoulderYawBack);
            float towardPitch = System.Math.Clamp(MathF.Atan2(vu, MathF.Sqrt(vf * vf + vo * vo)),
                restPitch - ShoulderPitchDown, restPitch + ShoulderPitchUp);
            yawNow += (towardYaw - yawNow) * strain * (1f - SmoothStep(MathF.PI - ShoulderYawWrapBand, MathF.PI, MathF.Abs(goalYaw)));
            pitchNow += (towardPitch - pitchNow) * strain;
        }
        float cp = MathF.Cos(pitchNow);
        float3 aimed = forward * (cp * MathF.Cos(yawNow)) + outward * (cp * MathF.Sin(yawNow)) + up * MathF.Sin(pitchNow);
        if (aimed.LengthSquared < 1e-8f)
            return floatQ.Identity;

        floatQ swing = FabrikSolver.FromToRotation(restDir, aimed.Normalized);
        float goalPitch = MathF.Asin(System.Math.Clamp(vu, -1f, 1f));

        // arm-lift roll, on a high reach roll the clavicle up about its swung bone axis so the shoulder rolls under
        // the lift and doesnt just pitch
        // grows with how far above the shoulder the goal points, mirrored by side so both roll up -xlinka
        if (ArmLift > 1e-4f)
        {
            float liftFrac = System.Math.Clamp(goalPitch / (MathF.PI * 0.5f), 0f, 1f);
            if (liftFrac > 1e-4f)
            {
                float3 rollAxis = swing * restDir;
                if (rollAxis.LengthSquared > 1e-8f)
                    swing = floatQ.AxisAngleRad(rollAxis.Normalized, ArmLift * liftFrac * side) * swing;
            }
        }

        // swing scaled by the gate, ShoulderWeight * pw, so an untracked arm keeps its rest shoulder
        return floatQ.Slerp(floatQ.Identity, swing, gate);
    }

    private const float QuarterTurn = MathF.PI * 0.5f;

    // into [min, max] along a smootherstep so the aim eases into the ends of its give instead of hitting them. halved
    // moves a value half as far from the middle first, a softer give
    private static float ShoulderEase(float value, float min, float max, bool halved)
    {
        float span = max - min;
        if (span < 1e-6f)
            return min;
        if (halved)
        {
            float middle = max - span * 0.5f;
            value = middle + (value - middle) * 0.5f;
        }
        float t = System.Math.Clamp((value - min) / span, 0f, 1f);
        return min + span * t * t * t * (t * (t * 6f - 15f) + 10f);
    }

    private void ArmSwivelFrame(float3 axis, float side, out float3 u, out float3 v)
    {
        floatQ toAxis = FabrikSolver.FromToRotation(_curBodyForward, axis, float3.Up);
        u = toAxis * float3.Down;
        u -= axis * float3.Dot(u, axis);
        if (u.LengthSquared < 1e-8f)
        {
            u = _curBodyForward * -1f;
            u -= axis * float3.Dot(u, axis);
            if (u.LengthSquared < 1e-8f)
                u = float3.Cross(axis, _curBodyRight);
        }
        u = u.Normalized;
        // side * cross(u, axis) is where the bodys outward axis lands under the same rotation
        v = float3.Cross(u, axis) * side;
        v = v.LengthSquared > 1e-8f ? v.Normalized : float3.Cross(axis, u);
    }

    // blend chest-relative elbow direction with hand orientation so palm rotation steers the elbow - xlinka
    private float3 ElbowVote(float3 axis, float side, float3 shoulderAxis, in HandAxes hand, in Target target, float3 fallback)
    {
        ChestFrame(out float3 chestForward, out float3 chestUp);
        float3 lean = axis + chestForward;
        floatQ drop = lean.LengthSquared > 1e-6f ? FabrikSolver.FromToRotation(-chestUp, lean) : floatQ.Identity;
        float3 vote = FabrikSolver.FromToRotation(shoulderAxis, axis, chestUp) * (drop * -chestForward) + shoulderAxis;
        // past the shoulder line that drop turns on past straight down and throws a raised elbow out the front. up
        // there the elbow sits behind an arm raised out to the side and out from one raised to the front, both ways
        // at once straight up -xlinka
        float raised = SmoothStep(RaisedElbowStart, RaisedElbowFull, float3.Dot(axis, chestUp));
        if (raised > 1e-4f)
        {
            float3 outward = float3.Cross(chestForward, chestUp) * side;
            float3 flat = axis - chestUp * float3.Dot(axis, chestUp);
            float3 high = outward - chestForward;
            float lean2 = SmoothStep(0.05f, 0.25f, flat.Length);
            if (lean2 > 1e-4f)
            {
                float3 along = flat.Normalized;
                float3 rule = outward * float3.Dot(along, chestForward) - chestForward * float3.Dot(along, outward);
                high = float3.Lerp(high.Normalized, rule, lean2);
            }
            if (high.LengthSquared > 1e-8f)
                vote = float3.Lerp(vote, high.Normalized * vote.Length, raised);
        }
        float handShare = target.Valid ? System.Math.Clamp(target.RotationWeight, 0f, 1f) : 0f;
        if (hand.Valid && handShare > 1e-4f)
            vote -= (target.Rotation * hand.Fingers + target.Rotation * hand.Thumb * 0.5f) * handShare;
        if (MathF.Abs(SwivelOffset) > 1e-5f)
            vote = floatQ.AxisAngleRad(axis, -side * SwivelOffset) * vote;
        return TryPerpendicular(vote, axis, out float3 dir) ? dir : fallback;
    }

    // blend directions as angles about the shoulder->goal axis never positions, a position lerp weights
    // the vote by goal distance and a goal at weight 1 misses the fucking goal
    // pole distance is cosmetic, SolveTwoBone only reads the bend plane -xlinka
    private float3 ComputeArmPole(float3 root, float3 goalPos, in LimbRestPose restPose, float reach, float side,
        float3 shoulderAxis, in HandAxes handAxes, in Target target, out PoleDebug debug)
    {
        debug = default;
        float poleDist = MathF.Max(reach * 0.45f, 0.05f);
        float3 limb = goalPos - root;
        ref ArmSwivelState state = ref (side > 0f ? ref _rightSwivel : ref _leftSwivel);
        if (limb.LengthSquared < 1e-8f)
        {
            // goal on the shoulder, no swivel axis, elbow down and back like the hang
            float3 hangDir = float3.Down * 0.8f - _curBodyForward * 0.5f + _curBodyRight * (side * 0.3f);
            return root + hangDir.Normalized * poleDist;
        }
        float3 axis = limb.Normalized;
        ArmSwivelFrame(axis, side, out float3 u, out float3 v);

        float3 dir = ElbowVote(axis, side, shoulderAxis, in handAxes, in target, u);
        debug.HandSwivelRad = MathF.Atan2(float3.Dot(dir, v), float3.Dot(dir, u));
        debug.Source = PoleSource.Hand;

        // rest bend = captured elbow offset carried by the minimal rotation from rest root->end onto the live axis
        // good for small swings like walk counter-swing or idle drift, useless for a big reach, so it fades across
        // [RestPoleSwingKeep, RestPoleSwingDrop]
        // only a bend the bind clearly made votes
        if (restPose.BendTrust > 1e-4f && TryRestBendDirection(axis, in restPose, out float3 restDir, out float swing, out float agree))
        {
            float restW = (1f - SmoothStep(RestPoleSwingKeep, RestPoleSwingDrop, swing)) * agree * restPose.BendTrust;
            if (restW > 1e-4f)
            {
                dir = SwivelToward(axis, dir, restDir, restW);
                debug.RestWeight = restW;
                if (restW >= 0.5f)
                    debug.Source = PoleSource.Rest;
            }
        }

        // hand spacing swings the elbow out about the shoulder to hand line, half as far again as the hang since the
        // elbow is all that moves. the hand stays on its target, and it fades as the arm rises clear of the body
        if (HandSpread > 1e-4f)
        {
            ChestFrame(out _, out float3 chestUp);
            float low = 1f - SmoothStep(RaisedElbowStart, RaisedElbowFull, float3.Dot(axis, chestUp));
            if (low > 1e-4f)
                dir = floatQ.AxisAngleRad(axis, -side * HandSpread * 1.5f * low) * dir;
        }

        if (target.HasBendGoal && TryPerpendicular(SteerBend(root, goalPos, target.BendGoal, target.BendSteer, reach * 0.5f) - root, axis, out float3 goalDir))
        {
            float goalW = System.Math.Clamp(BendGoalWeight, 0f, 1f);
            if (goalW > 1e-4f)
            {
                dir = SwivelToward(axis, dir, goalDir, goalW);
                if (goalW >= 0.5f)
                    debug.Source = PoleSource.Goal;
            }
        }

        dir = LimitSwivel(ref state, axis, dir);

        // reported in the (u, v) frame not right-hand about the axis, that flips with side
        // positive = outward on both arms, same as HandSwivel output
        debug.SwivelRad = MathF.Atan2(float3.Dot(dir, v), float3.Dot(dir, u));
        return root + dir * poleDist;
    }

    private static bool TryRestBendDirection(float3 axis, in LimbRestPose restPose, out float3 bendDir, out float swing, out float agree)
    {
        bendDir = float3.Zero;
        swing = 0f;
        agree = 0f;
        if (!restPose.Valid || restPose.RootToEnd.LengthSquared < 1e-8f)
            return false;

        float3 restAxis = restPose.RootToEnd.Normalized;
        swing = MathF.Acos(System.Math.Clamp(float3.Dot(restAxis, axis), -1f, 1f));

        floatQ carry = FabrikSolver.FromToRotation(restPose.RootToEnd, axis, restPose.PlaneNormal);
        float3 bend = carry * restPose.RootToMid;
        bend -= axis * float3.Dot(bend, axis);
        float minBend = MathF.Max(restPose.RootToEnd.Length * 0.015f, 0.003f);
        if (bend.LengthSquared <= minBend * minBend)
            return false;

        bendDir = bend.Normalized;
        // a rest bend off to the side of the hinge is no bend this arm makes, it votes as far as it agrees
        float3 hingeBend = float3.Cross(carry * restPose.PlaneNormal, axis);
        agree = hingeBend.LengthSquared > 1e-8f
            ? SmoothStep(RestBendAgreeNone, RestBendAgreeFull, float3.Dot(bendDir, hingeBend.Normalized))
            : 0f;
        return agree > 0f;
    }

    private const float RestBendAgreeNone = 0.5f;   // cos 60 deg off the hinge's bend
    private const float RestBendAgreeFull = 0.87f;  // cos 30 deg

    // near straight use tracker facing for the bend plane then blend back to joint position as the limb bends - xlinka
    private static float3 SteerBend(float3 root, float3 end, float3 goal, float3 steer, float length)
    {
        if (steer.LengthSquared < 1e-8f || length < 1e-5f)
            return goal;
        float3 axis = end - root;
        if (axis.LengthSquared < 1e-10f)
            return goal;
        axis = axis.Normalized;
        float3 off = goal - root;
        off -= axis * float3.Dot(off, axis);
        float hold = 1f - SmoothStep(0f, SteerFade, off.Length / length);
        return goal + steer.Normalized * (length * SteerReach * hold);
    }

    // unit part of v perpendicular to axis, false when v is along the axis
    private static bool TryPerpendicular(float3 v, float3 axis, out float3 dir)
    {
        dir = v - axis * float3.Dot(v, axis);
        if (dir.LengthSquared < 1e-8f)
            return false;
        dir = dir.Normalized;
        return true;
    }

    // radians, both directions unit and perpendicular to axis
    private static float SignedAngleAbout(float3 axis, float3 from, float3 to)
        => MathF.Atan2(float3.Dot(float3.Cross(from, to), axis), float3.Dot(from, to));

    // hand right at its shoulder, the line between them turns half a radian per couple of cm of hand and a folded
    // elbow swings 16 cm in a frame
    // held to a swing an arm can make. the forearm still aims at the goal, this close the elbow angle barely changes
    // the miss
    private void EaseFoldedElbow(ref ArmSwivelState state, float3 root, float3 goal, float upperLen, float lowerLen, float reach,
        ref float3 mid, ref float3 end)
    {
        float3 upper = mid - root;
        if (upper.LengthSquared < 1e-10f)
            return;
        upper = upper.Normalized;
        floatQ toBody = SolveRotationOffset;
        float folded = 1f - SmoothStep(FoldedElbowFull, FoldedElbowNone, float3.Distance(root, goal) / MathF.Max(reach, 1e-4f));
        if (state.UpperValid && DeltaTime > 0f)
        {
            float3 last = toBody.Inverse * state.Upper;
            float angle = MathF.Acos(System.Math.Clamp(float3.Dot(last, upper), -1f, 1f));
            // out of the fold it catches up at a limited swing too or the built lag lands in one frame
            // an arm that never fell behind isnt held
            float most = (ElbowCatchUpSpeed + (FoldedElbowSpeed - ElbowCatchUpSpeed) * folded) * DeltaTime;
            state.UpperLagging = angle > most && (folded > 0f || state.UpperLagging);
            if (state.UpperLagging)
            {
                upper = floatQ.Slerp(floatQ.Identity, FabrikSolver.FromToRotation(last, upper), most / angle) * last;
                mid = root + upper * upperLen;
                float3 forearm = goal - mid;
                if (forearm.LengthSquared > 1e-10f)
                    end = mid + forearm.Normalized * lowerLen;
            }
        }
        state.Upper = toBody * upper;
        state.UpperValid = true;
    }

    // rate-limits the elbow so it swings, never jumps, whatever the votes do frame to frame
    // the last direction is carried by the arms own turn first so only swing about the arm counts
    private float3 LimitSwivel(ref ArmSwivelState state, float3 axis, float3 dir)
    {
        floatQ toBody = SolveRotationOffset;
        if (state.Valid && DeltaTime > 0f)
        {
            floatQ toWorld = toBody.Inverse;
            float3 carried = FabrikSolver.FromToRotation(toWorld * state.Axis, axis, float3.Up) * (toWorld * state.Dir);
            if (TryPerpendicular(carried, axis, out float3 last))
            {
                float angle = SignedAngleAbout(axis, last, dir);
                float most = MathF.Max(ArmSwivelSpeed, 0f) * DeltaTime;
                if (MathF.Abs(angle) > most)
                    dir = floatQ.AxisAngleRad(axis, MathF.CopySign(most, angle)) * last;
            }
        }
        state.Axis = toBody * axis;
        state.Dir = toBody * dir;
        state.Valid = true;
        return dir;
    }

    // fraction t of the SHORTER arc about axis
    private static float3 SwivelToward(float3 axis, float3 from, float3 to, float t)
    {
        if (t <= 0f)
            return from;
        if (t >= 1f)
            return to;
        float angle = SignedAngleAbout(axis, from, to);
        if (MathF.Abs(angle) < 1e-5f)
            return from;
        return floatQ.AxisAngleRad(axis, angle * t) * from;
    }

    private static float SmoothStep(float edge0, float edge1, float x)
    {
        if (edge1 - edge0 < 1e-6f)
            return x >= edge1 ? 1f : 0f;
        float t = System.Math.Clamp((x - edge0) / (edge1 - edge0), 0f, 1f);
        return t * t * (3f - 2f * t);
    }

    // LEGS
    // knee goes to cross(hinge, hip->foot), continuous for every reachable foot position. a pole projected
    // off the hip->foot axis collapses and flips sign like shit when a lifted foot puts that axis along forward
    // -xlinka
    public float KneeFootFollow = 0.65f;      // 0..1 of the foot's turn from the body that the knee hinge takes
    private const float MaxKneeFootTurn = 1.22f; // rad ~70 deg cap on that turn so a foot left behind on a spin cant invert it

    // a swinging foot never rises above this far below its hip as a fraction of the leg, eased in over a band
    // a crouch drops the hips enough that a full step arc reaches hip height, no stride does that
    public float SwingFootCeiling = 0.3f;
    private const float SwingFootCeilingBand = 0.15f;

    // DIGITIGRADE. -xlinka
    public LegMode LegRequest = LegMode.Auto;
    public float DigitigradeBlend;
    public float DigitigradeHockShare = 0.9f;  // hock fold per radian of knee fold
    private const float DigiKneeMin = 0.05f, DigiKneeMax = 2.6f;   // rad, knee fold range
    private const float DigiHockMin = 0.14f, DigiHockMax = 2.85f;  // rad, hock fold range
    private const float ForcedKneeRest = 0.44f, ForcedHockRest = 0.87f; // stance for a plantigrade leg on its toes
    private const float DigiStretchStart = 0.95f;

    // both legs detected digitigrade from the rig
    public bool DigitigradeDetected { get; private set; }
    public bool HasDigitigradeChain => _lDigi != null || _rDigi != null;
    public DigitigradeLeg? LeftDigitigrade => _lDigi;
    public DigitigradeLeg? RightDigitigrade => _rDigi;

    private DigitigradeLeg? _lDigi, _rDigi;
    // skinned legs beside the mapped ones, see SideLeg, posed in both leg modes
    private SideLeg? _lSide, _rSide;
    private CopiedLeg? _lCopied, _rCopied;
    // copied foot minus mapped foot at bind, bind frame. the gait plants the mapped foot
    private float3 _lCopiedOffset, _rCopiedOffset;
    public float CopiedLegLength => MathF.Max(CopiedLength(_lCopied), CopiedLength(_rCopied));
    private static float CopiedLength(CopiedLeg? leg) => leg != null && leg.Alive ? leg.Reach : 0f;
    public SideLeg? LeftSideLeg => _lSide;
    public SideLeg? RightSideLeg => _rSide;
    private bool _legsDetected;
    private bool _legsForced;
    private float3 _restHinge = float3.Right;

    // leg bones no BodyNode names, hock between knee and foot and toe past the toes, plus a digitigrade chain beside
    // the mapped legs
    // reset with the rest so a stretch or fold never carries into the next frame. the side chain only while its
    // ours, constraints carry it otherwise
    private readonly List<Slot> _legExtraBones = new();
    private readonly List<Slot> _digiExtraBones = new();
    // not in the stored rest pose, a capture after a solve mustnt read a solved pose as rest
    // from the skeletons import rest when available
    private readonly Dictionary<Slot, (float3 Position, floatQ Rotation)> _extraBind = new();
    private Dictionary<Slot, float4x4>? _skeletonRest;

    private void StoreLegExtras()
    {
        _skeletonRest = null;
        _solesMeasured = false;
        _soleTries = 0;
        _soleDropPerScale = 0f;
        var skeleton = _rig.Slot?.GetComponent<SkeletonBuilder>()
            ?? OwnParts.Component<SkeletonBuilder>(_rig.Slot)
            ?? OwnParts.Above<SkeletonBuilder>(_rig.Slot);
        if (skeleton != null && !skeleton.IsDestroyed)
        {
            _skeletonRest = new Dictionary<Slot, float4x4>();
            int count = System.Math.Min(skeleton.BoneSlots.Count, skeleton.RestPoseTransforms.Count);
            for (int i = 0; i < count; i++)
            {
                var bone = skeleton.BoneSlots[i];
                if (bone != null && !bone.IsDestroyed)
                    _skeletonRest[bone] = skeleton.RestPoseTransforms[i];
            }
        }

        _legExtraBones.Clear();
        AddExtrasBetween(_lFoot, _lHip);
        AddExtrasBetween(_lToe, _lFoot);
        AddExtrasBetween(_rFoot, _rHip);
        AddExtrasBetween(_rToe, _rFoot);
        ResetBones(_legExtraBones);
    }

    private void AddExtrasBetween(Slot? descendant, Slot? ancestor)
    {
        if (descendant == null || ancestor == null || descendant.IsDestroyed || ancestor.IsDestroyed)
            return;
        var path = new List<Slot>();
        var cursor = descendant.Parent;
        int guard = 0;
        while (cursor != null && !ReferenceEquals(cursor, ancestor) && guard++ < 64)
        {
            path.Add(cursor);
            cursor = cursor.Parent;
        }
        if (!ReferenceEquals(cursor, ancestor))
            return;
        foreach (var bone in path)
        {
            if (!_bindLocalPos.ContainsKey(bone) && !_legExtraBones.Contains(bone))
            {
                RestLocal(bone);
                _legExtraBones.Add(bone);
            }
        }
    }

    private (float3 Position, floatQ Rotation) RestLocal(Slot bone)
    {
        if (_bindLocalPos.TryGetValue(bone, out var p) && _bindLocalRot.TryGetValue(bone, out var r))
            return (p, r);
        if (_extraBind.TryGetValue(bone, out var known))
            return known;
        (float3, floatQ) rest = (Lp(bone), Lr(bone));
        if (_skeletonRest != null && _skeletonRest.TryGetValue(bone, out var matrix))
        {
            matrix.Decompose(out var position, out var rotation, out _);
            rest = (position, rotation.Normalized);
        }
        _extraBind[bone] = rest;
        return rest;
    }

    private void ResetBones(List<Slot> bones)
    {
        foreach (var bone in bones)
        {
            if (bone == null || bone.IsDestroyed || !_extraBind.TryGetValue(bone, out var rest))
                continue;
            SetLp(bone, rest.Position);
            SetLr(bone, rest.Rotation);
        }
    }

    private void ResetLegExtras(bool digitigrade)
    {
        ResetBones(_legExtraBones);
        if (digitigrade)
            ResetBones(_digiExtraBones);
    }

    // world position with every bone below the nearest solver-reset bone at its rest local, so a chain posed by
    // constraints or an earlier solve still measures as authored
    // shared by RestPosition and RestRotation, neither calls the other
    private readonly List<Slot> _restPath = new();

    private float3 RestPosition(Slot bone)
    {
        var path = _restPath;
        path.Clear();
        var cursor = bone;
        int guard = 0;
        while (cursor != null && !_bindLocalPos.ContainsKey(cursor) && !ReferenceEquals(cursor, _rig.Slot) && guard++ < 64)
        {
            path.Add(cursor);
            cursor = cursor.Parent;
        }
        if (cursor == null)
            return Gp(bone);
        float3 position = Gp(cursor);
        floatQ rotation = Gr(cursor);
        float3 scale = Gs(cursor);
        for (int i = path.Count - 1; i >= 0; i--)
        {
            var link = path[i];
            var local = RestLocal(link);
            position += rotation * (scale * local.Position);
            rotation = (rotation * local.Rotation).Normalized;
            scale *= Ls(link);
        }
        return position;
    }

    private floatQ RestRotation(Slot bone)
    {
        var path = _restPath;
        path.Clear();
        var cursor = bone;
        int guard = 0;
        while (cursor != null && !_bindLocalPos.ContainsKey(cursor) && !ReferenceEquals(cursor, _rig.Slot) && guard++ < 64)
        {
            path.Add(cursor);
            cursor = cursor.Parent;
        }
        if (cursor == null)
            return Gr(bone);
        floatQ rotation = Gr(cursor);
        for (int i = path.Count - 1; i >= 0; i--)
            rotation = (rotation * RestLocal(path[i]).Rotation).Normalized;
        return rotation;
    }

    private bool IsSkinBone(Slot slot) => _skeletonRest == null || _skeletonRest.ContainsKey(slot);

    private static bool IsHeld(Slot slot) => slot.LocalRotation.IsDriven;

    private SideLeg? DetectSide(Chirality side)
    {
        if (_skeletonRest == null)
            return null;
        var found = SideLeg.Detect(_rig, side, _skeletonRest.Keys, RestPosition, RestRotation, IsSkinBone, IsHeld, _skeletonUp, _skeletonForward);
        if (found == null || _rig.Slot == null)
            return found;
        // a physics chain like a long coat or skirt ending by the ankle isnt a leg. toes can jiggle
        foreach (var chain in OwnParts.Components<SpringChain>(_rig.Slot))
        {
            foreach (var bone in found.OwnBones)
            {
                if (!ReferenceEquals(bone, found.Toe) && Swings(chain, bone))
                    return null;
            }
        }
        return found;
    }

    // the chain root only anchors, everything after it is simulated
    private bool Swings(SpringChain chain, Slot bone)
    {
        if (chain.Bones.Count > 0)
            return chain.Bones.Contains(bone) && !ReferenceEquals(bone, chain.Root.Target ?? chain.Bones[0]);
        if (chain.Root.Target is not { IsDestroyed: false } root || ReferenceEquals(bone, root))
            return false;
        for (var cursor = bone.Parent; cursor != null && !ReferenceEquals(cursor, _rig.Slot); cursor = cursor.Parent)
        {
            if (ReferenceEquals(cursor, root))
                return true;
        }
        return false;
    }

    // bones the rigs constraints turn with a mapped leg that has no solver chain
    // constraints run before the solver, left alone they hang last frames leg off this frames hips and a planted
    // foot slides about
    private readonly List<Lumora.Core.Components.Utility.TransformConstraint> _legFollowers = new();
    // rerun upper-body followers parent-first after solving but keep their early run for solver inputs
    // legs with their own chains keep their own constraints - xlinka
    private readonly List<Component> _boneFollowers = new();
    // share of the mapped thigh actually drawn, below 1 when followers draw a shorter one, 0 on a leg with a chain
    private float _lDrawnThigh, _rDrawnThigh;

    private void FindLegFollowers()
    {
        _legFollowers.Clear();
        _lDrawnThigh = _rDrawnThigh = 0f;
        var legs = new HashSet<Slot>();
        void Side(Slot? hip, Slot? knee, Slot? foot, bool hasChain)
        {
            if (hasChain)
                return;
            foreach (var bone in new[] { hip, knee, foot })
            {
                if (bone != null)
                    legs.Add(bone);
            }
        }
        Side(_lHip, _lKnee, _lFoot, _lDigi != null || _lSide != null || _lCopied != null);
        Side(_rHip, _rKnee, _rFoot, _rDigi != null || _rSide != null || _rCopied != null);
        if (legs.Count == 0 || _rig?.Slot == null)
            return;
        foreach (var constraint in OwnParts.Components<Lumora.Core.Components.Utility.TransformConstraint>(_rig.Slot))
        {
            if (constraint.Slot == null || legs.Contains(constraint.Slot))
                continue;
            for (int i = 0; i < constraint.Sources.Count; i++)
            {
                if (constraint.Sources[i]?.Source.Target is { } source && legs.Contains(source))
                {
                    _legFollowers.Add(constraint);
                    break;
                }
            }
        }
        // parents first, their normal run order
        _legFollowers.Sort((a, b) => a.Slot.Depth.CompareTo(b.Slot.Depth));
        if (_lDigi == null && _lSide == null && _lCopied == null)
            _lDrawnThigh = DrawnThigh(_lHip, _lKnee);
        if (_rDigi == null && _rSide == null && _rCopied == null)
            _rDrawnThigh = DrawnThigh(_rHip, _rKnee);
    }

    private float DrawnThigh(Slot? hip, Slot? knee)
    {
        if (hip == null || knee == null)
            return 0f;
        static bool Follows(Lumora.Core.Components.Utility.TransformConstraint constraint, Slot bone)
        {
            for (int i = 0; i < constraint.Sources.Count; i++)
            {
                if (ReferenceEquals(constraint.Sources[i]?.Source.Target, bone))
                    return true;
            }
            return false;
        }
        float thigh = (Gp(knee) - Gp(hip)).Length;
        foreach (var upper in _legFollowers)
        {
            if (!Follows(upper, hip))
                continue;
            foreach (var lower in _legFollowers)
            {
                if (ReferenceEquals(lower.Slot.Parent, upper.Slot) && Follows(lower, knee) && thigh > 1e-5f)
                    return System.Math.Clamp((Gp(lower.Slot) - Gp(upper.Slot)).Length / thigh, 0.05f, 1f);
            }
        }
        return 1f;
    }

    private void FindBoneFollowers()
    {
        _boneFollowers.Clear();
        var rigSlot = _rig?.Slot;
        if (rigSlot == null || rigSlot.IsDestroyed || _spine.Count == 0)
            return;
        var leg = new HashSet<Slot>();
        void Leg(Slot? bone)
        {
            if (bone != null && !bone.IsDestroyed)
                leg.Add(bone);
        }
        foreach (var bone in new[] { _lHip, _lKnee, _lFoot, _lToe, _rHip, _rKnee, _rFoot, _rToe })
            Leg(bone);
        foreach (var bone in _legExtraBones)
            Leg(bone);
        foreach (var bone in _digiExtraBones)
            Leg(bone);
        foreach (var digi in new[] { _lDigi, _rDigi })
        {
            if (digi == null)
                continue;
            Leg(digi.Thigh); Leg(digi.Knee); Leg(digi.Hock); Leg(digi.Ball); Leg(digi.Toe);
            foreach (var bone in digi.OwnBones)
                Leg(bone);
        }
        foreach (var side in new[] { _lSide, _rSide })
        {
            if (side == null)
                continue;
            Leg(side.Thigh); Leg(side.Knee); Leg(side.Foot); Leg(side.Toe);
            foreach (var bone in side.OwnBones)
                Leg(bone);
        }
        foreach (var copied in new[] { _lCopied, _rCopied })
        {
            if (copied != null)
            {
                Leg(copied.Root); Leg(copied.Foot); Leg(copied.Ball);
            }
        }
        var upper = new HashSet<Slot>();
        foreach (var bone in _bones)
        {
            if (bone != null && !bone.IsDestroyed && !leg.Contains(bone))
                upper.Add(bone);
        }
        // nothing over the hips, a follower there would carry the solved body away with it
        var over = new HashSet<Slot>();
        for (var cursor = _spine[0].Parent; cursor != null; cursor = cursor.Parent)
            over.Add(cursor);

        bool InUpperBody(Slot? slot) => NearestSolved(slot) is { } bone && upper.Contains(bone);
        bool InLeg(Slot? slot) => NearestSolved(slot) is { } bone && leg.Contains(bone);
        Slot? NearestSolved(Slot? slot)
        {
            for (var cursor = slot; cursor != null && !ReferenceEquals(cursor, rigSlot); cursor = cursor.Parent)
            {
                if (leg.Contains(cursor) || upper.Contains(cursor))
                    return cursor;
            }
            return null;
        }
        bool Takes(Slot? slot) => slot != null && !slot.IsDestroyed && !upper.Contains(slot) && !over.Contains(slot) && !InLeg(slot);

        foreach (var constraint in _legFollowers)
            _boneFollowers.Add(constraint);
        foreach (var constraint in OwnParts.Components<Lumora.Core.Components.Utility.TransformConstraint>(rigSlot))
        {
            if (_legFollowers.Contains(constraint) || !Takes(constraint.Slot))
                continue;
            for (int i = 0; i < constraint.Sources.Count; i++)
            {
                if (InUpperBody(constraint.Sources[i]?.Source.Target))
                {
                    _boneFollowers.Add(constraint);
                    break;
                }
            }
        }
        foreach (var copy in OwnParts.Components<Lumora.Core.Components.Utility.CopyWorldTransform>(rigSlot))
        {
            if (Takes(copy.Slot) && InUpperBody(copy.Source.Target))
                _boneFollowers.Add(copy);
        }
        // parents first, their normal run order
        _boneFollowers.Sort((a, b) => a.Slot.Depth.CompareTo(b.Slot.Depth));
    }

    public int BoneFollowerCount => _boneFollowers.Count;

    // found again every FollowersLookAgain so a prop a user holds to a worn hand follows too
    private float _followersFoundAgo;
    private const float FollowersLookAgain = 1f;   // s

    private void RunBoneFollowers()
    {
        _followersFoundAgo += MathF.Max(DeltaTime, 0f);
        if (_followersFoundAgo >= FollowersLookAgain && _legsDetected)
        {
            _followersFoundAgo = 0f;
            FindBoneFollowers();
        }
        foreach (var follower in _boneFollowers)
        {
            if (!follower.IsDestroyed && follower.Enabled.Value && follower.Slot is { IsDestroyed: false, IsActive: true })
                follower.OnUpdate(DeltaTime);
        }
    }

    private void DetectLegs()
    {
        _boneSetRevision++;
        bool force = LegRequest == LegMode.Digitigrade;
        var left = DigitigradeLeg.Detect(_rig, Chirality.Left, RestPosition, IsSkinBone, _skeletonForward, _skeletonUp, false);
        var right = DigitigradeLeg.Detect(_rig, Chirality.Right, RestPosition, IsSkinBone, _skeletonForward, _skeletonUp, false);
        DigitigradeDetected = left != null && right != null;
        var oldLeft = _lSide;
        var oldRight = _rSide;
        _lSide = left == null ? DetectSide(Chirality.Left) : null;
        _rSide = right == null ? DetectSide(Chirality.Right) : null;
        _lCopied = left == null && _lSide == null ? CopiedLeg.Detect(_rig.Slot, _lHip, _lKnee, _lFoot) : null;
        _rCopied = right == null && _rSide == null ? CopiedLeg.Detect(_rig.Slot, _rHip, _rKnee, _rFoot) : null;
        _lCopied?.ReadThrough(Gp, Gs, Lp);
        _rCopied?.ReadThrough(Gp, Gs, Lp);
        // soles are measured once per avatar, a leg found again on a mode switch keeps its reading
        if (oldLeft != null && _lSide != null && ReferenceEquals(oldLeft.Foot, _lSide.Foot))
            _lSide.HeelPerScale = oldLeft.HeelPerScale;
        if (oldRight != null && _rSide != null && ReferenceEquals(oldRight.Foot, _rSide.Foot))
            _rSide.HeelPerScale = oldRight.HeelPerScale;
        if (force)
        {
            left ??= _lSide != null
                ? DigitigradeLeg.Forced(_lSide.Thigh, _lSide.Knee, _lSide.Foot, _lSide.Toe)
                : DigitigradeLeg.Detect(_rig, Chirality.Left, RestPosition, IsSkinBone, _skeletonForward, _skeletonUp, true);
            right ??= _rSide != null
                ? DigitigradeLeg.Forced(_rSide.Thigh, _rSide.Knee, _rSide.Foot, _rSide.Toe)
                : DigitigradeLeg.Detect(_rig, Chirality.Right, RestPosition, IsSkinBone, _skeletonForward, _skeletonUp, true);
        }
        _lDigi = left;
        _rDigi = right;
        _legsForced = force;
        _legsDetected = true;
        FindLegFollowers();

        _digiExtraBones.Clear();
        AddSideExtras(_lSide);
        AddSideExtras(_rSide);
        AddDigiExtras(_lDigi);
        AddDigiExtras(_rDigi);
        FindBoneFollowers();
    }

    private void AddSideExtras(SideLeg? leg)
    {
        if (leg == null)
            return;
        foreach (var bone in leg.OwnBones)
        {
            if (bone == null || bone.IsDestroyed || _bindLocalPos.ContainsKey(bone) || _legExtraBones.Contains(bone))
                continue;
            RestLocal(bone);
            _legExtraBones.Add(bone);
        }
    }

    // the solver poses a side chain in both leg modes, rigid behind the mapped legs or folded, so it resets with the
    // leg extras every frame
    // left to the rigs constraints it trails the mapped legs by a frame and every pelvis turn jerks the visible leg
    // about -xlinka
    private void AddDigiExtras(DigitigradeLeg? leg)
    {
        if (leg == null)
            return;
        var into = leg.Kind == DigitigradeLeg.ChainKind.Parallel ? _legExtraBones : _digiExtraBones;
        foreach (var bone in leg.OwnBones)
        {
            if (bone == null || bone.IsDestroyed || _bindLocalPos.ContainsKey(bone)
                || _legExtraBones.Contains(bone) || _digiExtraBones.Contains(bone))
                continue;
            RestLocal(bone);
            into.Add(bone);
        }
    }

    public string DescribeLegs()
        => $"detected={DigitigradeDetected} left=[{_lDigi?.Describe() ?? "plantigrade"}{(_lSide != null ? "; " + _lSide.Describe() : "")}{(_lCopied != null ? "; " + _lCopied.Describe() : "")}]"
           + $" right=[{_rDigi?.Describe() ?? "plantigrade"}{(_rSide != null ? "; " + _rSide.Describe() : "")}{(_rCopied != null ? "; " + _rCopied.Describe() : "")}]";

    // digitigrade chain bind measurements at live scale
    // fold angles in the bind leg plane, down the skeleton and forward along its facing
    private void MeasureLegs()
    {
        if (!_legsDetected || (LegRequest == LegMode.Digitigrade) != _legsForced)
            DetectLegs();
        MeasureLeg(_lDigi);
        MeasureLeg(_rDigi);
        MeasureSide(_lSide);
        MeasureSide(_rSide);
        MeasureSoles();
    }

    public float SoleDrop => _soleDropPerScale * RigScale();
    // the skin under the feet has been looked at, SoleDrop is what it found, 0 for no skin - xlinka
    public bool SolesMeasured => _solesMeasured;
    private float _soleDropPerScale;
    private bool _solesMeasured;
    private int _soleTries;
    private const int SoleWaitFrames = 900;

    private float RigScale()
    {
        var rigSlot = _rig?.Slot;
        var s = rigSlot != null ? Gs(rigSlot) : float3.One;
        return (MathF.Abs(s.x) + MathF.Abs(s.y) + MathF.Abs(s.z)) / 3f;
    }

    private void MeasureSoles()
    {
        if (_solesMeasured || _rig?.Slot == null || _rig.Slot.IsDestroyed)
            return;
        var renderers = new List<SkinnedMeshRenderer>(OwnParts.Components<SkinnedMeshRenderer>(_rig.Slot));
        bool loading = false;
        foreach (var r in renderers)
        {
            // only what shows gets measured so only what shows is worth the wait. a hidden one sleeps on its own clock
            // on each machine, and one just shown again is still flagged asleep till its wake runs
            if (r.Enabled.Value && r.Slot.IsActive && r.MeshAsset.Target != null && !r.MeshAsset.IsAssetAvailable)
                loading = true;
        }
        if (loading && ++_soleTries < SoleWaitFrames)
            return;
        _solesMeasured = true;

        // side of each foot root, and the mapped ankle its sole is measured from
        var feet = new Dictionary<Slot, int>();
        void Root(Slot? foot, int side)
        {
            if (foot != null && !foot.IsDestroyed)
                feet[foot] = side;
        }
        Root(_lFoot, 0);
        Root(_lSide?.Foot, 0);
        Root(_lCopied?.Foot, 0);
        Root(_rCopied?.Foot, 1);
        Root(_lDigi?.Hock, 0);
        Root(_rFoot, 1);
        Root(_rSide?.Foot, 1);
        Root(_rDigi?.Hock, 1);
        // a proxy foot draws nothing, the visible sole is on the foot the rig constrains to it
        foreach (var held in OwnParts.Components<Lumora.Core.Components.Utility.TransformConstraint>(_rig.Slot))
        {
            if (!held.Enabled.Value || held.Kind.Value is not (Lumora.Core.Components.Utility.ConstraintKind.Parent or Lumora.Core.Components.Utility.ConstraintKind.Rotation))
                continue;
            for (int i = 0; i < held.Sources.Count; i++)
            {
                var source = held.Sources[i]?.Source.Target;
                if (ReferenceEquals(source, _lFoot))
                    Root(held.Slot, 0);
                else if (ReferenceEquals(source, _rFoot))
                    Root(held.Slot, 1);
            }
        }
        static float up(float3 p) => p.y;
        float joints = float.MaxValue;
        foreach (var joint in new[] { _lFoot, _rFoot, _lToe, _rToe })
        {
            if (joint != null && !joint.IsDestroyed)
                joints = MathF.Min(joints, up(Gp(joint)));
        }
        if (feet.Count == 0 || joints == float.MaxValue || _lFoot == null || _rFoot == null)
            return;
        float3 forward = new float3(_skeletonForward.x, 0f, _skeletonForward.z);
        forward = forward.LengthSquared > 1e-8f ? forward.Normalized : float3.Backward;
        float3 lAnkle = Gp(_lFoot), rAnkle = Gp(_rFoot);

        var sideOf = new Dictionary<Slot, int>();
        int SideOf(Slot bone)
        {
            if (sideOf.TryGetValue(bone, out int known))
                return known;
            int found = -1;
            for (var cursor = bone; cursor != null && !ReferenceEquals(cursor, _rig.Slot); cursor = cursor.Parent)
            {
                if (feet.TryGetValue(cursor, out int side))
                {
                    found = side;
                    break;
                }
            }
            sideOf[bone] = found;
            return found;
        }

        var points = new List<(float Height, float Ahead)>();
        float lowL = float.MaxValue, lowR = float.MaxValue;
        foreach (var r in renderers)
        {
            if (!r.Enabled.Value || !r.Slot.IsActive || !r.MeshAsset.IsAssetAvailable || r.MeshAsset.Asset?.MeshData is not { } mesh)
                continue;
            var positions = mesh.RawPositions;
            var bindings = mesh.RawBoneBindings;
            if (!mesh.HasBoneBindings || bindings == null || bindings.Length < mesh.VertexCount)
                continue;
            // bone at rest under the mapped skeleton times its bind pose skins a vertex at rest
            // a mesh whose bind poses dont match its rest draws bent even standing still, cursed, so every weight
            // counts
            var bones = new Slot?[mesh.BoneCount];
            var toRest = new float4x4?[mesh.BoneCount];
            for (int b = 0; b < mesh.BoneCount; b++)
            {
                bones[b] = r.ResolveBone(mesh, b);
            }
            float4x4? ToRest(int b)
            {
                if (b < 0 || b >= bones.Length || bones[b] is not { } bone)
                    return null;
                return toRest[b] ??= float4x4.TRS(RestPosition(bone), RestRotation(bone), Gs(bone)) * r.BoneBindPose(mesh, b);
            }
            int count = System.Math.Min(positions.Length, mesh.VertexCount);
            for (int i = 0; i < count; i++)
            {
                var binding = bindings[i];
                var w = binding.boneWeights;
                var ids = binding.boneIndices;
                float best = w.x;
                int heaviest = (int)ids.x;
                if (w.y > best) { best = w.y; heaviest = (int)ids.y; }
                if (w.z > best) { best = w.z; heaviest = (int)ids.z; }
                if (w.w > best) { best = w.w; heaviest = (int)ids.w; }
                if (best <= 0f || heaviest < 0 || heaviest >= bones.Length || bones[heaviest] is not { } owner)
                    continue;
                int side = SideOf(owner);
                if (side < 0)
                    continue;
                float3 sum = float3.Zero;
                float total = 0f;
                void Add(float id, float weight)
                {
                    if (weight > 0f && ToRest((int)id) is { } matrix)
                    {
                        sum += matrix.MultiplyPoint(positions[i]) * weight;
                        total += weight;
                    }
                }
                Add(ids.x, w.x);
                Add(ids.y, w.y);
                Add(ids.z, w.z);
                Add(ids.w, w.w);
                if (total <= 1e-6f)
                    continue;
                float3 p = sum / total;
                points.Add((up(p), float3.Dot(p - (side == 0 ? lAnkle : rAnkle), forward)));
                if (_lSide != null && ReferenceEquals(owner, _lSide.Foot))
                    lowL = MathF.Min(lowL, up(p));
                if (_rSide != null && ReferenceEquals(owner, _rSide.Foot))
                    lowR = MathF.Min(lowR, up(p));
            }
        }
        float scale = MathF.Max(RigScale(), 1e-6f);
        if (_lSide != null && lowL < float.MaxValue)
            _lSide.HeelPerScale = MathF.Max(up(RestPosition(_lSide.Foot)) - lowL, 0f) / scale;
        if (_rSide != null && lowR < float.MaxValue)
            _rSide.HeelPerScale = MathF.Max(up(RestPosition(_rSide.Foot)) - lowR, 0f) / scale;
        if (points.Count == 0)
            return;
        float lowest = float.MaxValue;
        foreach (var point in points)
            lowest = MathF.Min(lowest, point.Height);
        float drop = joints - lowest;
        float leg = _lHip != null && _lKnee != null
            ? float3.Distance(Gp(_lHip), Gp(_lKnee)) + float3.Distance(Gp(_lKnee), Gp(_lFoot))
            : 0f;
        // a sole far below the leg's reach is bad skin data, not a thick paw
        if (drop <= 0f || (leg > 1e-4f && drop > leg * 0.3f))
            return;
        _soleDropPerScale = drop / scale;

        // floor contact at rest, everything within a band of the lowest point, back edge to front edge relative to
        // the ankle
        // the gait rolls the foot over these two edges
        float band = MathF.Max(leg * 0.02f, 1e-3f);
        float front = float.MinValue, back = float.MaxValue;
        foreach (var point in points)
        {
            if (point.Height > lowest + band)
                continue;
            front = MathF.Max(front, point.Ahead);
            back = MathF.Min(back, point.Ahead);
        }
        if (front > back)
        {
            _soleFrontPerScale = MathF.Max(front, 0f) / scale;
            _soleBackPerScale = MathF.Max(-back, 0f) / scale;
        }
        SoleRevision++;
    }

    // share of the gaits heel-to-toe pitch the visible foot follows
    // a digitigrade chain whose ball is the mapped foot keeps its paw level, a pitched target only swings the paw
    // about an edge it isnt standing on and slides it -xlinka
    public float FootPitchShare(bool left)
    {
        var digi = left ? _lDigi : _rDigi;
        if (digi == null || digi.Kind is not (DigitigradeLeg.ChainKind.SharedFoot or DigitigradeLeg.ChainKind.Parallel))
            return 1f;
        return 1f - System.Math.Clamp(DigitigradeBlend, 0f, 1f);
    }

    public float SoleFront => _soleFrontPerScale * RigScale();
    public float SoleBack => _soleBackPerScale * RigScale();
    public int SoleRevision { get; private set; }
    private float _soleFrontPerScale, _soleBackPerScale;

    private void MeasureSide(SideLeg? leg)
    {
        if (leg == null || !SideAlive(leg))
            return;
        leg.ThighLength = float3.Distance(Gp(leg.Thigh), Gp(leg.Knee));
        leg.ShinLength = float3.Distance(Gp(leg.Knee), Gp(leg.Foot));
    }

    private static bool SideAlive(SideLeg leg)
        => leg.Thigh is { IsDestroyed: false } && leg.Knee is { IsDestroyed: false } && leg.Foot is { IsDestroyed: false };

    private void MeasureLeg(DigitigradeLeg? leg)
    {
        if (leg == null || !LegAlive(leg))
            return;
        bool beside = !_bindLocalPos.ContainsKey(leg.Thigh);
        float3 h = beside ? RestPosition(leg.Thigh) : Gp(leg.Thigh);
        float3 k = beside ? RestPosition(leg.Knee) : Gp(leg.Knee);
        float3 a = beside ? RestPosition(leg.Hock) : Gp(leg.Hock);
        float3 b = beside ? RestPosition(leg.Ball) : Gp(leg.Ball);
        float3 down = -_skeletonUp;
        float3 forward = _skeletonForward;
        ref var shape = ref leg.Shape;
        shape.Thigh = float3.Distance(h, k);
        shape.Shin = float3.Distance(k, a);
        shape.Metatarsal = float3.Distance(a, b);
        float knee, hock;
        if (leg.Kind == DigitigradeLeg.ChainKind.Forced)
        {
            knee = ForcedKneeRest;
            hock = ForcedHockRest;
        }
        else
        {
            DigitigradeSolver.MeasureAngles(k - h, a - k, b - a, down, forward, out knee, out hock);
        }
        shape.KneeMin = MathF.Min(DigiKneeMin, MathF.Max(knee, 0f));
        shape.KneeMax = MathF.Max(DigiKneeMax, knee);
        shape.HockMin = MathF.Min(DigiHockMin, MathF.Max(hock, 0f));
        shape.HockMax = MathF.Max(DigiHockMax, hock);
        shape.KneeRest = System.Math.Clamp(knee, shape.KneeMin, shape.KneeMax);
        shape.HockRest = System.Math.Clamp(hock, shape.HockMin, shape.HockMax);
        shape.HockShare = DigitigradeHockShare;
        leg.BallOffsetFlat = _skeletonFrameFlatInv * (b - a);
        leg.BindBallRotation = beside ? RestRotation(leg.Ball) : Gr(leg.Ball);
        leg.ToeInBall = leg.Toe != null && !leg.Toe.IsDestroyed
            ? Gr(leg.Ball).Inverse * Gr(leg.Toe)
            : floatQ.Identity;
    }

    private static bool LegAlive(DigitigradeLeg leg)
        => leg.Thigh is { IsDestroyed: false } && leg.Knee is { IsDestroyed: false }
           && leg.Hock is { IsDestroyed: false } && leg.Ball is { IsDestroyed: false };

    private void CaptureLegRest()
    {
        float3 right = float3.Cross(SolveForward, SolveUp);
        _restHinge = right.LengthSquared > 1e-8f ? right.Normalized : _curBodyRight;
        CaptureLegRest(_lDigi);
        CaptureLegRest(_rDigi);
        if (_lSide != null && SideAlive(_lSide))
            CaptureRestChain(_lSide.Thigh, _lSide.Knee, _lSide.Foot, null!);
        if (_rSide != null && SideAlive(_rSide))
            CaptureRestChain(_rSide.Thigh, _rSide.Knee, _rSide.Foot, null!);
    }

    private void CaptureLegRest(DigitigradeLeg? leg)
    {
        if (leg == null || !LegAlive(leg))
            return;
        float3 h = Gp(leg.Thigh), k = Gp(leg.Knee), a = Gp(leg.Hock), b = Gp(leg.Ball);
        leg.RestThighDir = Unit(k - h);
        leg.RestShinDir = Unit(a - k);
        leg.RestMetaDir = Unit(b - a);
        leg.RestThighRot = Gr(leg.Thigh);
        leg.RestShinRot = Gr(leg.Knee);
        leg.RestHockRot = Gr(leg.Hock);
        leg.RestKneeToHock = a - k;
        leg.RestKneeToBall = b - k;
    }

    private static float3 Unit(float3 v) => v.LengthSquared > 1e-12f ? v.Normalized : float3.Down;

    // solve right turned about solve up by part of the foot's turn
    private float3 KneeHinge(in Target target, floatQ bindFootRot)
    {
        float3 up = SolveUp;
        float3 bodyForward = RejectUnit(SolveForward, up);
        float3 right = float3.Cross(SolveForward, up);
        right = right.LengthSquared > 1e-8f ? right.Normalized : _curBodyRight;
        if (!target.Valid || KneeFootFollow <= 1e-4f || bodyForward.LengthSquared < 1e-8f)
            return right;
        float3 footForward = RejectUnit(FootFacing(in target, bindFootRot, up, SolveForward), up);
        if (footForward.LengthSquared < 1e-8f)
            return right;
        float turn = System.Math.Clamp(SignedAngleAbout(up, bodyForward, footForward), -MaxKneeFootTurn, MaxKneeFootTurn);
        float follow = System.Math.Clamp(KneeFootFollow, 0f, 1f) * System.Math.Clamp(target.RotationWeight, 0f, 1f);
        return floatQ.AxisAngleRad(up, turn * follow) * right;
    }

    private static float3 LegPlane(float3 root, float3 mid, float3 end, float3 hinge)
    {
        float3 normal = float3.Cross(end - mid, mid - root);
        float3 axis = end - root;
        if (normal.LengthSquared < 1e-10f * MathF.Max(axis.LengthSquared * axis.LengthSquared, 1e-12f))
        {
            float3 a = axis.LengthSquared > 1e-12f ? axis.Normalized : float3.Down;
            normal = hinge - a * float3.Dot(hinge, a);
            if (normal.LengthSquared < 1e-10f)
                normal = hinge;
        }
        normal = normal.Normalized;
        return float3.Dot(normal, hinge) < 0f ? -normal : normal;
    }

    // swing rest dir onto the solved one, then roll so the rest hinge lies on the plane normal
    // kneecap faces the bend, not wherever the shortest swing left it
    private static floatQ HingeSwing(float3 restDir, float3 solvedDir, float3 restHinge, float3 plane)
    {
        floatQ swing = FabrikSolver.FromToRotation(restDir, solvedDir, restHinge);
        if (solvedDir.LengthSquared < 1e-10f)
            return swing;
        float3 axis = solvedDir.Normalized;
        float3 from = swing * restHinge;
        from -= axis * float3.Dot(from, axis);
        float3 to = plane - axis * float3.Dot(plane, axis);
        if (from.LengthSquared < 1e-10f || to.LengthSquared < 1e-10f)
            return swing;
        float angle = SignedAngleAbout(axis, from.Normalized, to.Normalized);
        return MathF.Abs(angle) < 1e-6f ? swing : (floatQ.AxisAngleRad(axis, angle) * swing).Normalized;
    }

    private void WriteHinged(Slot bone, float3 solvedDir, float3 plane)
    {
        if (bone == null || solvedDir.LengthSquared < 1e-10f)
            return;
        if (!_restDir.TryGetValue(bone, out var restDir) || !_restRot.TryGetValue(bone, out var restRot))
            return;
        WriteGlobalRotation(bone, (HingeSwing(restDir, solvedDir, _restHinge, plane) * restRot).Normalized);
    }

    // a low enough hip puts the ceiling under the floor, it never pulls a swinging foot below where it last stood
    private float? _lPlantedY, _rPlantedY;

    private static float3 CapSwingFoot(float3 goal, float3 root, float legLength, in Target target, float ceilingFraction,
        float? plantedY)
    {
        if (!target.FootFrameRotation || target.StepLift <= 1e-4f || ceilingFraction <= 0f || legLength <= 1e-5f)
            return goal;
        float band = SwingFootCeilingBand * legLength;
        float start = root.y - ceilingFraction * legLength - band;
        if (plantedY.HasValue)
            start = MathF.Max(start, plantedY.Value);
        if (goal.y <= start)
            return goal;
        float soft = start + band * (1f - MathF.Exp(-(goal.y - start) / band));
        goal.y += (soft - goal.y) * System.Math.Clamp(target.StepLift * 4f, 0f, 1f);
        return goal;
    }

    private void SolveLeg(Slot? hip, Slot? knee, Slot? foot, Slot? toe, floatQ toeRel,
        float upperLen, float lowerLen, floatQ bindFootRot, in Target target)
    {
        if (hip == null || knee == null || foot == null || !target.Valid)
            return;

        bool left = ReferenceEquals(hip, _lHip);
        if (target.FootFrameRotation && target.StepLift <= 1e-4f)
        {
            if (left)
                _lPlantedY = target.Position.y;
            else
                _rPlantedY = target.Position.y;
        }
        var digi = left ? _lDigi : _rDigi;
        var side = left ? _lSide : _rSide;
        if (side != null && !SideAlive(side))
            side = null;
        float3 hinge = KneeHinge(in target, bindFootRot);
        var copied = left ? _lCopied : _rCopied;
        if (side == null && digi == null && copied != null && copied.Alive)
        {
            SolveCopiedLeg(left, copied, hip, knee, foot, toe, toeRel, bindFootRot, in target, hinge);
            return;
        }
        // with a skinned leg beside the mapped one the mapped leg is a plain proxy, any fold goes to the visible leg
        SolveLegChain(left, hip, knee, foot, toe, toeRel, upperLen, lowerLen, bindFootRot, floatQ.Identity,
            in target, hinge, side == null ? digi : null);
        if (side != null)
            SolveLegChain(left, side.Thigh, side.Knee, side.Foot, side.OwnsToe ? side.Toe : null, side.ToeInFoot,
                side.ThighLength, side.ShinLength, bindFootRot, side.FootInMapped, in target, hinge, digi);
    }

    private void SolveCopiedLeg(bool left, CopiedLeg leg, Slot hip, Slot knee, Slot foot, Slot? toe, floatQ toeRel,
        floatQ bindFootRot, in Target target, float3 hinge)
    {
        if (!_restRot.TryGetValue(hip, out var hipRest) || !_restRot.TryGetValue(knee, out var kneeRest))
            return;
        float3 root = Gp(leg.Root);
        float3 upperRest = hipRest * leg.UpperLocal;
        float3 lowerRest = kneeRest * leg.LowerLocal;
        float upper = upperRest.Length, lower = lowerRest.Length;
        if (upper < 1e-5f || lower < 1e-5f)
            return;

        if (target.FootFrameRotation && target.StepLift <= 1e-4f)
        {
            if (left)
                _lPlantedY = target.Position.y;
            else
                _rPlantedY = target.Position.y;
        }
        float pw = System.Math.Clamp(target.PositionWeight, 0f, 1f);
        float3 offset = SolveRotationOffset.Inverse * (left ? _lCopiedOffset : _rCopiedOffset);
        float3 hang = GroundY.HasValue ? new float3(root.x, GroundY.Value, root.z) : root + upperRest + lowerRest;
        float3 goalPos = float3.Lerp(hang, target.Position + offset, pw);
        goalPos = CapSwingFoot(goalPos, root, upper + lower, in target, SwingFootCeiling, left ? _lPlantedY : _rPlantedY);
        // never straight, a digitigrade leg at full length is a post with no hock
        // past the fold-keeping reach the foot stops short, a trailing foot about to lift never shows it
        float3 toGoal = goalPos - root;
        float most = leg.Reach * 0.999f;
        if (toGoal.LengthSquared > most * most)
            goalPos = root + toGoal * (most / toGoal.Length);

        // bend the way the rest pose folds, whichever side of the hinge
        float3 restAxis = upperRest + lowerRest;
        float3 restAxisDir = restAxis.LengthSquared > 1e-12f ? restAxis.Normalized : float3.Down;
        float3 restFold = upperRest - restAxisDir * float3.Dot(upperRest, restAxisDir);
        float sense = float3.Dot(restFold, float3.Cross(_restHinge, restAxisDir)) < 0f ? -1f : 1f;
        float3 axis = goalPos - root;
        float3 bend = target.HasBendGoal
            ? target.BendGoal
            : float3.Cross(hinge, axis.LengthSquared > 1e-12f ? axis.Normalized : float3.Down) * sense;
        FabrikSolver.SolveTwoBoneBend(root, goalPos, upper, lower, bend, target.HasBendGoal, SolveUp, out var mid, out var end);
        float3 plane = LegPlane(root, mid, end, hinge);
        WriteGlobalRotation(hip, (HingeSwing(upperRest, mid - root, _restHinge, plane) * hipRest).Normalized);
        WriteGlobalRotation(knee, (HingeSwing(lowerRest, end - mid, _restHinge, plane) * kneeRest).Normalized);

        floatQ boneRot = (target.FootFrameRotation
            ? target.Rotation * _skeletonFrameFlatInv * bindFootRot
            : target.Rotation).Normalized;
        float rw = System.Math.Clamp(target.RotationWeight, 0f, 1f);
        floatQ restFootRot = _restRot.TryGetValue(foot, out var rfr) ? rfr : boneRot;
        WriteGlobalRotation(foot, floatQ.Slerp(restFootRot, boneRot, rw).Normalized);
        SolveToe(foot, toe, toeRel, target.StepLift);
        if (_pose != null)
            _apartCopies.Add(leg);
        else
            leg.Copy();
    }

    // footTurn carries the mapped foots rotation onto this chains foot bone
    private void SolveLegChain(bool left, Slot hip, Slot knee, Slot foot, Slot? toe, floatQ toeRel,
        float upperLen, float lowerLen, floatQ bindFootRot, floatQ footTurn, in Target target, float3 hinge,
        DigitigradeLeg? digi)
    {
        float digiWeight = digi != null && LegAlive(digi) ? System.Math.Clamp(DigitigradeBlend, 0f, 1f) : 0f;
        if (digiWeight <= 1e-4f && digi?.Kind != DigitigradeLeg.ChainKind.Parallel)
            digi = null;

        float3 root = Gp(hip);

        // untracked leg rest = straight DOWN to the floor under the hip, not the authored bind offset
        // with procedural feet the foot is a full-weight ground target so this is only the no-driver fallback -xlinka
        float pw = System.Math.Clamp(target.PositionWeight, 0f, 1f);
        float3 restEnd = GroundY.HasValue
            ? new float3(root.x, GroundY.Value, root.z)
            : root + float3.Down * ((upperLen + lowerLen) * 0.95f);
        float3 goalPos = float3.Lerp(restEnd, target.Position, pw);
        goalPos = CapSwingFoot(goalPos, root, upperLen + lowerLen, in target, SwingFootCeiling, left ? _lPlantedY : _rPlantedY);

        float restUpper = upperLen;
        float restLower = lowerLen;
        Stretch(root, goalPos, ref upperLen, ref lowerLen, left ? AnimatedLeftFootTracked : AnimatedRightFootTracked);
        float plantiStretch = upperLen / MathF.Max(restUpper, 1e-6f);
        // a digitigrade chain sharing these bones writes its own lengths and rotations below
        bool writeMapped = digi == null || !digi.SharesMappedChain;
        // visible offsets must match the solve lengths, FixTransforms restores them each frame -xlinka
        if (!WriteBonePositions && writeMapped)
        {
            SetSegmentLength(hip, knee, upperLen / MathF.Max(restUpper, 1e-6f));
            SetSegmentLength(knee, foot, lowerLen / MathF.Max(restLower, 1e-6f));
        }

        float3 axis = goalPos - root;
        float3 bend = target.HasBendGoal
            ? SteerBend(root, goalPos, target.BendGoal, target.BendSteer, upperLen)
            : float3.Cross(hinge, axis.LengthSquared > 1e-12f ? axis.Normalized : float3.Down);
        FabrikSolver.SolveTwoBoneBend(root, goalPos, upperLen, lowerLen, bend, target.HasBendGoal,
            SolveUp, out var mid, out var end);
        float3 plane = LegPlane(root, mid, end, hinge);

        floatQ boneRot = ((target.FootFrameRotation
            ? target.Rotation * _skeletonFrameFlatInv * bindFootRot
            : target.Rotation) * footTurn).Normalized;
        float rw = System.Math.Clamp(target.RotationWeight, 0f, 1f);
        floatQ restFootRot = _restRot.TryGetValue(foot, out var rfr) ? rfr : boneRot;
        floatQ footRot = floatQ.Slerp(restFootRot, boneRot, rw).Normalized;

        if (writeMapped)
        {
            MaybeWritePosition(hip, root);
            WriteHinged(hip, mid - root, plane);
            MaybeWritePosition(knee, mid);
            WriteHinged(knee, end - mid, plane);
            MaybeWritePosition(foot, end);
            WriteGlobalRotation(foot, footRot);
            SolveToe(foot, toe, toeRel, target.StepLift);
        }

        if (digi != null)
            SolveDigitigrade(left, digi, knee, foot, mid, end, goalPos, plane, footRot, plantiStretch, digiWeight, in target);
    }

    private void SolveDigitigrade(bool left, DigitigradeLeg leg, Slot mappedKnee, Slot mappedFoot, float3 plantiKnee,
        float3 plantiEnd, float3 goalPos, float3 plane, floatQ plantiFootRot, float plantiStretch, float weight,
        in Target target)
    {
        bool ballIsFoot = leg.Kind is DigitigradeLeg.ChainKind.SharedFoot or DigitigradeLeg.ChainKind.Parallel;
        float3 hip = Gp(leg.Thigh);
        floatQ frame = FootTargetFrame(in target, left);
        floatQ level = LevelFrame(frame);
        float3 ball = ballIsFoot ? goalPos : goalPos + BallFrame(frame, level) * leg.BallOffsetFlat;

        // leg plane through the hip, normal to the bend plane, containing the ball target
        float3 axis = Unit(ball - hip);
        float3 normal = plane - axis * float3.Dot(plane, axis);
        normal = normal.LengthSquared > 1e-10f ? normal.Normalized : plane;
        float3 down = -SolveUp - normal * float3.Dot(-SolveUp, normal);
        down = down.LengthSquared > 1e-10f ? down.Normalized : axis;
        float3 forward = float3.Cross(normal, down);

        var shape = leg.Shape;
        shape.HockShare = DigitigradeHockShare;
        float digiStretch = 1f;
        float span = DigitigradeSolver.MaxSpan(in shape);
        float distance = float3.Distance(hip, ball);
        if (span > 1e-5f && distance > span * DigiStretchStart)
        {
            float maximum = MathF.Max(MaxStretch, DigiStretchStart + 1e-3f);
            float t = System.Math.Clamp((distance / span - DigiStretchStart) / (maximum - DigiStretchStart), 0f, 1f);
            digiStretch = 1f + (MathF.Max(MaxStretch, 1f) - 1f) * t * t * (3f - 2f * t);
        }
        var stretched = shape;
        stretched.Thigh *= digiStretch;
        stretched.Shin *= digiStretch;
        stretched.Metatarsal *= digiStretch;
        var fold = DigitigradeSolver.Solve(in stretched, hip, ball, down, forward);

        float3 kneePos = fold.Knee, hockPos = fold.Hock, ballPos = fold.Ball;
        float thighLen = stretched.Thigh, shinLen = stretched.Shin, metaLen = stretched.Metatarsal;
        if (weight < 0.999f)
        {
            // rigid two-bone pose, shin and metatarsal turn as one with the mapped knee
            float upperScale = leg.Kind == DigitigradeLeg.ChainKind.Parallel ? 1f : plantiStretch;
            float lowerScale = upperScale;
            float metaScale = leg.Kind is DigitigradeLeg.ChainKind.SharedFoot ? plantiStretch : 1f;
            float3 rigidKnee = hip + Unit(plantiKnee - hip) * (shape.Thigh * upperScale);
            float3 rigidHock, rigidBall;
            if (ballIsFoot)
            {
                floatQ shinTurn = _restDir.TryGetValue(mappedKnee, out var kneeRestDir)
                    ? HingeSwing(kneeRestDir, plantiEnd - plantiKnee, _restHinge, plane)
                    : floatQ.Identity;
                rigidHock = rigidKnee + shinTurn * leg.RestKneeToHock * lowerScale;
                rigidBall = leg.Kind == DigitigradeLeg.ChainKind.SharedFoot
                    ? plantiEnd
                    : rigidKnee + shinTurn * leg.RestKneeToBall;
            }
            else
            {
                rigidHock = plantiEnd;
                floatQ footTurn = _restRot.TryGetValue(mappedFoot, out var footRest) ? plantiFootRot * footRest.Inverse : floatQ.Identity;
                rigidBall = rigidHock + footTurn * leg.RestMetaDir * shape.Metatarsal;
            }

            float3 rigidMeta = Unit(rigidBall - rigidHock);
            float3 foldMeta = Unit(fold.Ball - fold.Hock);
            float3 meta = SlerpDirection(rigidMeta, foldMeta, weight);
            thighLen = shape.Thigh * Lerp(upperScale, digiStretch, weight);
            shinLen = shape.Shin * Lerp(lowerScale, digiStretch, weight);
            metaLen = shape.Metatarsal * Lerp(metaScale, digiStretch, weight);
            ballPos = float3.Lerp(rigidBall, fold.Ball, weight);
            hockPos = ballPos - meta * metaLen;
            float3 toHock = hockPos - hip;
            float3 bend = float3.Cross(normal, toHock.LengthSquared > 1e-12f ? toHock.Normalized : axis);
            FabrikSolver.SolveTwoBoneBend(hip, hockPos, thighLen, shinLen, bend, false, forward,
                out kneePos, out hockPos);
        }

        // the mapped foot is the hock on these legs. the fold dropped a tracked one 7 to 17 cm off its tracker crouched
        // or sitting, through the floor when sitting. its own shape stands while it leaves the hock within a centimetre
        // or so, a straight leg standing takes a few mm of slack there and not a bent knee. past that the tracker takes
        // the hock, the ball goes where the foot points and the thigh and shin take the reach - xlinka
        float heldReach = shape.Thigh + shape.Shin;
        float held = !DigiHockTrack || ballIsFoot || heldReach < 1e-6f ? 0f : HockHeld(left);
        if (held > 1e-4f)
        {
            float slack = heldReach * HockSlackShare;
            float over = System.Math.Clamp((float3.Distance(hockPos, goalPos) - slack) / (heldReach * HockTakeShare - slack), 0f, 1f);
            float take = held * over * over * (3f - 2f * over);
            if (take > 1e-4f)
            {
                float grow = System.Math.Clamp(float3.Distance(hip, goalPos) / heldReach, 1f, MathF.Max(MaxStretch, 1f));
                thighLen = Lerp(thighLen, shape.Thigh * grow, take);
                shinLen = Lerp(shinLen, shape.Shin * grow, take);
                metaLen = Lerp(metaLen, shape.Metatarsal, take);
                float3 heldGoal = float3.Lerp(hockPos, goalPos, take);
                float3 toHeld = heldGoal - hip;
                float3 heldBend = float3.Cross(normal, toHeld.LengthSquared > 1e-12f ? toHeld.Normalized : axis);
                FabrikSolver.SolveTwoBoneBend(hip, heldGoal, thighLen, shinLen, heldBend, false, forward,
                    out kneePos, out hockPos);
                ballPos = float3.Lerp(ballPos, hockPos + (ball - goalPos), take);
            }
        }

        // a hard-folded skinned side leg lays its hock on the floor and sinks the heel around it
        // so the hock stops its skin depth off the floor, the metatarsal turns up about the ball and the knee folds
        // the rest -xlinka
        var beside = left ? _lSide : _rSide;
        float? planted = left ? _lPlantedY : _rPlantedY;
        if (beside != null && ReferenceEquals(leg.Hock, beside.Foot) && beside.HeelPerScale > 0f && planted.HasValue
            && target.FootFrameRotation && metaLen > 1e-5f)
        {
            float floor = planted.Value - (left ? LeftFootGroundClearance : RightFootGroundClearance);
            float lowestHock = floor + beside.HeelPerScale * RigScale();
            if (hockPos.y < lowestHock)
            {
                float3 foldKnee = kneePos, foldHock = hockPos;
                float3 meta = hockPos - ballPos;
                float3 flat = new float3(meta.x, 0f, meta.z);
                float3 back = flat.LengthSquared > 1e-10f ? flat.Normalized : -_curBodyForward;
                float rise = System.Math.Clamp((lowestHock - ballPos.y) / metaLen, -1f, 1f);
                hockPos = ballPos + back * (MathF.Sqrt(MathF.Max(1f - rise * rise, 0f)) * metaLen) + float3.Up * (rise * metaLen);
                float3 toHock = hockPos - hip;
                float3 bend = float3.Cross(normal, toHock.LengthSquared > 1e-12f ? toHock.Normalized : axis);
                FabrikSolver.SolveTwoBoneBend(hip, hockPos, thighLen, shinLen, bend, false, forward,
                    out kneePos, out hockPos);
                // never if it bends the hock the wrong way
                float HockFlex(float3 k, float3 h) => MathF.Atan2(float3.Dot(float3.Cross(h - k, ballPos - h), normal), float3.Dot(h - k, ballPos - h));
                float was = HockFlex(foldKnee, foldHock), now = HockFlex(kneePos, hockPos);
                if (MathF.Sign(now) != MathF.Sign(was) || MathF.Abs(now) < shape.HockMin)
                {
                    kneePos = foldKnee;
                    hockPos = foldHock;
                }
            }
        }

        if (!WriteBonePositions)
        {
            SetSegmentLength(leg.Thigh, leg.Knee, thighLen / MathF.Max(shape.Thigh, 1e-6f));
            SetSegmentLength(leg.Knee, leg.Hock, shinLen / MathF.Max(shape.Shin, 1e-6f));
            SetSegmentLength(leg.Hock, leg.Ball, metaLen / MathF.Max(shape.Metatarsal, 1e-6f));
        }
        else
        {
            MaybeWritePosition(leg.Knee, kneePos);
            MaybeWritePosition(leg.Hock, hockPos);
            MaybeWritePosition(leg.Ball, ballPos);
        }

        WriteGlobalRotation(leg.Thigh, (HingeSwing(leg.RestThighDir, kneePos - hip, _restHinge, normal) * leg.RestThighRot).Normalized);
        WriteGlobalRotation(leg.Knee, (HingeSwing(leg.RestShinDir, hockPos - kneePos, _restHinge, normal) * leg.RestShinRot).Normalized);
        WriteGlobalRotation(leg.Hock, (HingeSwing(leg.RestMetaDir, ballPos - hockPos, _restHinge, normal) * leg.RestHockRot).Normalized);

        // toes flat, the ball bone takes the foot frame over its bind rotation like a foot bone
        // mid switch it turns from where the rigid leg carries it
        float rw = System.Math.Clamp(target.RotationWeight, 0f, 1f);
        floatQ riding = Gr(leg.Ball);
        floatQ ballRot = floatQ.Slerp(riding, (level * _skeletonFrameFlatInv * leg.BindBallRotation).Normalized, rw).Normalized;
        if (weight < 0.999f)
        {
            floatQ rigid = leg.Kind == DigitigradeLeg.ChainKind.SharedFoot ? plantiFootRot : riding;
            ballRot = floatQ.Slerp(rigid, ballRot, weight).Normalized;
        }
        WriteGlobalRotation(leg.Ball, ballRot);
        SolveToe(leg.Ball, leg.Toe, leg.ToeInBall, target.StepLift);
    }

    // how far a tracked foot holds its hock, eased so a tracker waking or dropping out slides the hock across - xlinka
    // off unless LUMORA_DIGI_HOCK_TRACK=1, a look change for digitigrade full body nobody has signed off yet - xlinka
    private static readonly bool DigiHockTrack = Environment.GetEnvironmentVariable("LUMORA_DIGI_HOCK_TRACK") == "1";
    private const float HockHoldEase = 0.2f;
    private const float HockSlackShare = 0.01f;   // of thigh and shin, how far the fold may leave a tracked hock
    private const float HockTakeShare = 0.03f;    // of thigh and shin, where the tracker has the hock outright
    private float _lHockHeld, _rHockHeld;

    private float HockHeld(bool left)
    {
        float goal = (left ? AnimatedLeftFootTracked : AnimatedRightFootTracked) ? 1f : 0f;
        float k = 1f - MathF.Exp(-MathF.Max(DeltaTime, 0f) / HockHoldEase);
        if (left)
            return _lHockHeld += (goal - _lHockHeld) * k;
        return _rHockHeld += (goal - _rHockHeld) * k;
    }

    private floatQ FootTargetFrame(in Target target, bool left)
        => target.FootFrameRotation ? target.Rotation : FootFrameFromBone(left, target.Rotation);

    // foot frame turned level about its own right axis
    // a digitigrade foot stands on its toes and rolls over the ball so the gaits heel-to-toe pitch never reaches
    // the toes
    private static floatQ LevelFrame(floatQ frame)
    {
        float3 forward = frame * float3.Backward;
        float3 right = frame * float3.Right;
        float3 flat = forward - float3.Up * float3.Dot(forward, float3.Up);
        if (flat.LengthSquared < 1e-8f)
            return frame;
        flat = flat.Normalized;
        float3 up = float3.Cross(right, flat);
        return up.LengthSquared < 1e-8f ? frame : BuildRotation(flat, up.Normalized);
    }

    // toes down = pitched frame, ball stays grounded, hock lifts
    // toes up = level frame, a digitigrade foot doesnt land heel first
    private static floatQ BallFrame(floatQ frame, floatQ level)
        => float3.Dot(frame * float3.Backward, float3.Up) < 0f ? frame : level;

    private static float Lerp(float a, float b, float t) => a + (b - a) * t;

    // toe rides the foot at its captured relative rotation, curling about the foots right axis with StepLift
    // tracked or planted feet leave it at rest
    private void SolveToe(Slot foot, Slot? toe, floatQ toeRel, float stepLift)
    {
        if (foot == null || toe == null || toe.IsDestroyed)
            return;

        floatQ footRot = Gr(foot);
        floatQ toeRot = footRot * toeRel;
        if (stepLift > 1e-3f)
        {
            float3 right = footRot * float3.Right;
            toeRot = floatQ.AxisAngle(right, stepLift * ToeCurlAngle) * toeRot;
        }
        WriteGlobalRotation(toe, toeRot);
    }

    // beyond ArmStretchStart reduce elbow height linearly and lengthen bones to hold the hand target - xlinka
    private float ArmStretchAt(float distance, float reach)
    {
        float maximum = MathF.Max(ArmMaxStretch, 1f);
        if (reach < 1e-5f || maximum <= 1f)
            return 1f;
        float ratio = distance / reach;
        if (ratio <= ArmStretchStart)
            return 1f;
        float straight = MathF.Min(maximum, ArmStraightAt);
        float height = MathF.Sqrt(1f - ArmStretchStart * ArmStretchStart)
            * MathF.Max(straight - ratio, 0f) / MathF.Max(straight - ArmStretchStart, 1e-4f);
        return System.Math.Clamp(ratio / MathF.Sqrt(1f - height * height), 1f, maximum);
    }

    private void SetArmLength(ref float held, Slot? upper, Slot? lower, Slot? hand, float scale)
    {
        if (held == scale)
            return;
        held = scale;
        SetSegmentLength(upper, lower, scale);
        SetSegmentLength(lower, hand, scale);
    }

    // A limb can be solved again after animation. Both passes start from the same bind offsets.
    private void SetSegmentLength(Slot? root, Slot? end, float scale)
    {
        if (root == null || end == null || root.IsDestroyed || end.IsDestroyed)
            return;
        Slot? ancestor = end;
        while (ancestor != null && ancestor != root)
            ancestor = ancestor.Parent;
        if (ancestor != root)
            return;
        for (Slot? bone = end; bone != null && bone != root; bone = bone.Parent)
        {
            var offset = RestLocal(bone).Position * scale;
            if (Lp(bone) != offset)
                SetLp(bone, offset);
        }
    }

    // over-extend up to MaxStretch past reach, keeps the foot on target without a rigid snap
    // a tracked foot is where the real foot is, so its leg only grows past reach and straightens when the real one
    // does. the early stretch bends a straight leg a good third of the way and walks the knee off its tracker -xlinka
    private void Stretch(float3 root, float3 targetPos, ref float upperLen, ref float lowerLen, bool tracked)
    {
        float reach = upperLen + lowerLen;
        if (reach < 1e-5f)
            return;
        float dist = float3.Distance(root, targetPos);
        float ratio = dist / reach;

        if (tracked)
        {
            float grow = System.Math.Clamp(ratio, 1f, MathF.Max(MaxStretch, 1f));
            upperLen *= grow;
            lowerLen *= grow;
            return;
        }

        const float kStart = 0.9f;
        if (ratio <= kStart)
            return;
        float maximum = MathF.Max(MaxStretch, 1f);
        float t = System.Math.Clamp((ratio - kStart) / (maximum - kStart), 0f, 1f);
        float ease = t * t * (3f - 2f * t);
        float scale = 1f + (maximum - 1f) * ease;
        upperLen *= scale;
        lowerLen *= scale;
    }

    // rolls the forearm partway toward the hands twist so the roll is shared not all at the wrist
    private void ApplyTwistRelax(Slot forearm, Slot hand, float3 forearmDir, in floatQ handRot)
    {
        if (forearm == null || TwistRelax <= 0f || forearmDir.LengthSquared < 1e-8f)
            return;

        floatQ forearmRot = Gr(forearm);
        // compare in the same anatomical frame, a model can author forearm and wrist with totally different fucking
        // local
        // axes
        // their bind offset isnt physical wrist twist
        if (!_restRot.TryGetValue(forearm, out var forearmRest) || !_restRot.TryGetValue(hand, out var handRest))
            return;
        floatQ wristInForearm = forearmRest.Inverse * handRest;
        floatQ desiredForearm = handRot * wristInForearm.Inverse;
        floatQ delta = desiredForearm * forearmRot.Inverse;
        floatQ twist = TwistAround(delta, forearmDir.Normalized);
        floatQ partial = floatQ.Slerp(floatQ.Identity, twist, System.Math.Clamp(TwistRelax, 0f, 1f));
        WriteGlobalRotation(forearm, partial * forearmRot);
    }

    // swing-twist, the part of q rotating about axis
    private static floatQ TwistAround(in floatQ q, in float3 axis)
    {
        float proj = q.x * axis.x + q.y * axis.y + q.z * axis.z;
        float lenSq = proj * proj + q.w * q.w;
        if (lenSq < 1e-10f)
            return floatQ.Identity;
        return new floatQ(axis.x * proj, axis.y * proj, axis.z * proj, q.w).Normalized;
    }

    private void ApplyArmSwing(Slot bone, float3 direction, float3 restNormal, float3 bendNormal)
    {
        if (direction.LengthSquared < 1e-10f
            || !_restDir.TryGetValue(bone, out var restDir) || !_restRot.TryGetValue(bone, out var restRot))
            return;
        var axis = direction.Normalized;
        var swing = FabrikSolver.FromToRotation(restDir, axis, restNormal);
        if (TryPerpendicular(swing * restNormal, axis, out var from)
            && TryPerpendicular(bendNormal, axis, out var to))
            swing = floatQ.AxisAngleRad(axis, SignedAngleAbout(axis, from, to)) * swing;
        WriteGlobalRotation(bone, swing * restRot);
    }

    private void ApplySwing(Slot bone, float3 solvedDir)
    {
        if (bone == null || solvedDir.LengthSquared < 1e-8f)
            return;
        if (!_restDir.TryGetValue(bone, out var restDir) || !_restRot.TryGetValue(bone, out var restRot))
            return;

        var swing = FabrikSolver.FromToRotation(restDir, solvedDir);
        WriteGlobalRotation(bone, swing * restRot);
    }

    // twist keeps the authored offset from body forward. forcing rendered -Z onto the body assumes belly-on--Z
    // and wrings arbitrary-convention spines sideways. a mess -xlinka
    private void ApplySpineSwing(Slot bone, float3 solvedDir, float3 bodyForward)
    {
        if (bone == null || solvedDir.LengthSquared < 1e-8f)
            return;
        if (!_restDir.TryGetValue(bone, out var restDir) || !_restRot.TryGetValue(bone, out var restRot))
            return;

        floatQ swing = FabrikSolver.FromToRotation(restDir, solvedDir);
        floatQ swung = swing * restRot;

        if (bodyForward.LengthSquared > 1e-6f)
        {
            float3 axis = solvedDir.Normalized;
            float3 transported = swing * SolveForward;
            float3 current = transported - axis * float3.Dot(transported, axis);
            // carry body forward the same way the bone leans, dont project it flat
            // a neck leaning out over a crouch points nearly along forward, a flat projection shrinks to nothing and
            // flips neck and head half a turn in a frame -xlinka
            float3 leaned = FabrikSolver.FromToRotation(SolveUp, axis) * bodyForward;
            float3 target = leaned - axis * float3.Dot(leaned, axis);
            if (current.LengthSquared > 1e-6f && target.LengthSquared > 1e-6f)
            {
                current = current.Normalized;
                target = target.Normalized;
                float angle = MathF.Acos(System.Math.Clamp(float3.Dot(current, target), -1f, 1f));
                if (float3.Dot(float3.Cross(current, target), axis) < 0f)
                    angle = -angle;
                if (MathF.Abs(angle) > 1e-4f)
                    swung = floatQ.AxisAngleRad(axis, angle) * swung;
            }
        }

        WriteGlobalRotation(bone, swung);
    }
}
