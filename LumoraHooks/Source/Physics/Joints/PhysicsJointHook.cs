// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using Godot;
using Lumora.Core;
using Lumora.Core.Components;
using Lumora.Core.Math;
using LumoraHingeJoint = Lumora.Core.Components.HingeJoint;
using LumoraRigidBody = Lumora.Core.Components.RigidBody;
using LumoraSliderJoint = Lumora.Core.Components.SliderJoint;

namespace Lumora.Godot.Hooks;

// one engine joint per joint component, made only where this machine simulates every body it links, cleared
// everywhere else so the bodies just follow the machine that does
// the engine measures the joint bodys frame against the connected frame, so the connected body goes first, or the
// world, which the engine puts first itself when the second body is left empty
// the engine counts hinge and six axis turns the other way round to ours, so those angles go in negated
// a distance joint is no engine joint, it pushes its two bodies apart or together once a physics step
// springs are swings a second and a damping ratio, the strength comes from what the bodies weigh, see SPRING STRENGTH - xlinka
[ImplementableHook(typeof(PhysicsJoint))]
public sealed class PhysicsJointHook : ComponentHook<PhysicsJoint>, IBodyStep
{
    protected override bool ReadsNodePose => false;

    private const float Radians = MathF.PI / 180f;

    private Rid _joint;
    private Rid _a;
    private Rid _b;
    private bool _made;
    private bool _apart;
    private bool _stepping;
    private Type? _madeAs;
    private Transform3D _frameA;
    private Transform3D _frameB;
    private readonly float[] _sent = new float[80];
    private readonly bool[] _known = new bool[80];

    public override void Initialize()
    {
        base.Initialize();
        _joint = PhysicsServer3D.JointCreate();
    }

    public override void ApplyChanges()
    {
        var joint = Owner;
        if (joint == null || joint.IsDestroyed || !_joint.IsValid)
            return;
        joint.HookWaiting = false;
        if (!joint.WorksHereNow())
        {
            Release();
            return;
        }
        var body = joint.Body!;
        var other = joint.Connected;
        var character = other == null ? joint.Character : null;
        var a = (body.Hook as RigidBodyHook)?.BodyRid ?? default;
        var b = other != null ? (other.Hook as RigidBodyHook)?.BodyRid ?? default
            : character != null && a.IsValid ? Follow(a, character.Slot) : default;
        if (character == null)
            DropFollower();
        if (!a.IsValid || (other != null && !b.IsValid))
        {
            Release();
            joint.HookWaiting = true;
            return;
        }

        Frames(joint, body, other?.Slot ?? character?.Slot, out var frameA, out var frameB);
        if (joint is DistanceJoint)
        {
            HoldDistance(a, b, frameA, frameB);
            ApartFromCapsule(character, !joint.CollideConnected.Value);
            return;
        }
        if (_stepping && !_tuning)
            Release();

        var turn = joint switch
        {
            LumoraHingeJoint or FixedJoint => floatQ.AxisAngle(float3.Right, -MathF.PI / 2f),
            BallJoint => floatQ.AxisAngle(float3.Forward, MathF.PI / 2f),
            _ => floatQ.Identity,
        };
        var mineA = Pose(frameA.Origin, ToCore(frameA.Basis.GetRotationQuaternion()) * turn);
        var mineB = Pose(frameB.Origin, ToCore(frameB.Basis.GetRotationQuaternion()) * turn);

        bool remake = !_made || a != _a || b != _b || _madeAs != joint.GetType()
            || !Near(mineA, _frameA) || !Near(mineB, _frameB);
        if (remake)
        {
            Release();
            Make(joint, a, b, mineA, mineB);
            _a = a;
            _b = b;
            _frameA = mineA;
            _frameB = mineB;
            _madeAs = joint.GetType();
            _made = true;
            Array.Clear(_known);
            JointLinks.Hold(a, this);
            if (b.IsValid)
                JointLinks.Hold(b, this);
        }
        Settings(joint);
        Apart(b.IsValid && !joint.CollideConnected.Value);
        ApartFromCapsule(character, !joint.CollideConnected.Value);
    }

    // the joint frame in the bodys own space, and the connected frame in the other bodys space or the world. both
    // from the slots as they are now, which is where the engine bodies were placed - xlinka
    private static void Frames(PhysicsJoint joint, LumoraRigidBody body, Slot? other, out Transform3D frameA, out Transform3D frameB)
    {
        joint.JointPose(out var position, out var rotation);
        var back = body.Slot.GlobalRotation.Inverse;
        frameA = Pose(back * (position - body.Slot.GlobalPosition), back * rotation);
        joint.ConnectedPose(out var home, out var homeRotation);
        if (other != null)
        {
            var otherBack = other.GlobalRotation.Inverse;
            frameB = Pose(otherBack * (home - other.GlobalPosition), otherBack * homeRotation);
        }
        else
            frameB = Pose(home, homeRotation);
    }

    // CHARACTER. a persons character moves itself and is only where they are on their own machine, so the joint holds
    // a body of its own instead: kinematic, no shape, put where their root is every frame. the engine gives it the
    // speed of that move, so what it holds is dragged along smoothly and never pushes back - xlinka
    private Rid _follower;
    private Transform3D _followed;

    private Rid Follow(Rid a, Slot root)
    {
        var pose = Pose(root.GlobalPosition, root.GlobalRotation);
        var space = PhysicsServer3D.BodyGetSpace(a);
        if (!_follower.IsValid)
        {
            _follower = PhysicsServer3D.BodyCreate();
            PhysicsServer3D.BodySetMode(_follower, PhysicsServer3D.BodyMode.Kinematic);
            PhysicsServer3D.BodySetCollisionLayer(_follower, 0);
            PhysicsServer3D.BodySetCollisionMask(_follower, 0);
        }
        if (PhysicsServer3D.BodyGetSpace(_follower) != space)
        {
            // placed before it goes in, so it starts there instead of travelling from the origin
            PhysicsServer3D.BodySetSpace(_follower, default);
            PhysicsServer3D.BodySetState(_follower, PhysicsServer3D.BodyState.Transform, pose);
            PhysicsServer3D.BodySetSpace(_follower, space);
            _followed = pose;
        }
        else if (!Near(pose, _followed))
        {
            PhysicsServer3D.BodySetState(_follower, PhysicsServer3D.BodyState.Transform, pose);
            _followed = pose;
        }
        return _follower;
    }

    private void DropFollower()
    {
        if (!_follower.IsValid)
            return;
        if (_b == _follower)
            Release();
        PhysicsServer3D.FreeRid(_follower);
        _follower = default;
    }

    private void Make(PhysicsJoint joint, Rid a, Rid b, Transform3D frameA, Transform3D frameB)
    {
        // connected first, the world goes first by itself when its side is left empty
        Rid first = b.IsValid ? b : a, second = b.IsValid ? a : default;
        var firstFrame = b.IsValid ? frameB : frameA;
        var secondFrame = b.IsValid ? frameA : frameB;
        switch (joint)
        {
            case LumoraHingeJoint or FixedJoint:
                PhysicsServer3D.JointMakeHinge(_joint, first, firstFrame, second, secondFrame);
                break;
            case BallJoint:
                PhysicsServer3D.JointMakeConeTwist(_joint, first, firstFrame, second, secondFrame);
                break;
            default:
                PhysicsServer3D.JointMakeGeneric6Dof(_joint, first, firstFrame, second, secondFrame);
                break;
        }
    }

    private void Settings(PhysicsJoint joint)
    {
        switch (joint)
        {
            case LumoraHingeJoint hinge:
                {
                    bool limited = hinge.UseLimits.Value && hinge.LowerAngle.Value <= hinge.UpperAngle.Value;
                    Hinge(0, PhysicsServer3D.HingeJointParam.LimitLower, limited ? -hinge.UpperAngle.Value * Radians : -MathF.PI);
                    Hinge(1, PhysicsServer3D.HingeJointParam.LimitUpper, limited ? -hinge.LowerAngle.Value * Radians : MathF.PI);
                    HingeFlag(2, PhysicsServer3D.HingeJointFlag.UseLimit, limited);
                    Hinge(3, PhysicsServer3D.HingeJointParam.MotorTargetVelocity, -hinge.MotorSpeed.Value * Radians);
                    // the engine takes the most torque as an impulse over one step
                    Hinge(4, PhysicsServer3D.HingeJointParam.MotorMaxImpulse, MathF.Max(0f, hinge.MotorTorque.Value) / global::Godot.Engine.PhysicsTicksPerSecond);
                    HingeFlag(5, PhysicsServer3D.HingeJointFlag.EnableMotor, hinge.UseMotor.Value);
                    break;
                }
            case FixedJoint:
                Hinge(0, PhysicsServer3D.HingeJointParam.LimitLower, 0f);
                Hinge(1, PhysicsServer3D.HingeJointParam.LimitUpper, 0f);
                HingeFlag(2, PhysicsServer3D.HingeJointFlag.UseLimit, true);
                break;
            case BallJoint ball:
                Cone(0, PhysicsServer3D.ConeTwistJointParam.SwingSpan, Math.Clamp(ball.SwingLimit.Value, 0f, 180f) * Radians);
                Cone(1, PhysicsServer3D.ConeTwistJointParam.TwistSpan, Math.Clamp(ball.TwistLimit.Value, 0f, 180f) * Radians);
                break;
            case LumoraSliderJoint slider:
                for (int axis = 0; axis < 3; axis++)
                {
                    bool along = axis == 1;
                    Axis(axis, false, along ? (slider.UseLimits.Value ? JointAxisMode.Limited : JointAxisMode.Free) : JointAxisMode.Locked,
                        slider.LowerLimit.Value, slider.UpperLimit.Value);
                    Axis(axis, true, JointAxisMode.Locked, 0f, 0f);
                    Motor(axis, false, along ? slider.MotorSpeed.Value : 0f, along && slider.UseMotor.Value ? slider.MotorForce.Value : 0f);
                    Motor(axis, true, 0f, 0f);
                    AxisSpring(axis, false, 0f, 0f, 0f);
                    AxisSpring(axis, true, 0f, 0f, 0f);
                }
                break;
            case SixAxisJoint six:
                for (int axis = 0; axis < 3; axis++)
                {
                    Axis(axis, false, six.Mode(axis, false).Value, Lane(six.MoveLower.Value, axis), Lane(six.MoveUpper.Value, axis));
                    Axis(axis, true, six.Mode(axis, true).Value, Lane(six.TurnLower.Value, axis), Lane(six.TurnUpper.Value, axis));
                    Motor(axis, false, Lane(six.MoveMotorSpeed.Value, axis), Lane(six.MoveMotorForce.Value, axis));
                    Motor(axis, true, Lane(six.TurnMotorSpeed.Value, axis), Lane(six.TurnMotorTorque.Value, axis));
                    for (int pass = 0; pass < 2; pass++)
                    {
                        bool about = pass == 1;
                        int lane = axis + (about ? 3 : 0);
                        _hz[lane] = Lane((about ? six.TurnSpringFrequency : six.MoveSpringFrequency).Value, axis);
                        _zeta[lane] = Lane((about ? six.TurnSpringDampingRatio : six.MoveSpringDampingRatio).Value, axis);
                        _target[lane] = Lane((about ? six.TurnSpringTarget : six.MoveSpringTarget).Value, axis);
                        _oldK[lane] = Lane((about ? six.TurnSpringStiffness : six.MoveSpringStiffness).Value, axis);
                        _oldC[lane] = Lane((about ? six.TurnSpringDamping : six.MoveSpringDamping).Value, axis);
                    }
                }
                Strengths(PhysicsServer3D.BodyGetDirectState(_a), _b.IsValid ? PhysicsServer3D.BodyGetDirectState(_b) : null, six);
                Tune(Array.Exists(_hz, static hz => hz > 0f));
                break;
        }
    }

    // SPRING STRENGTH. a frequency spring pushes with what moves along or about each axis now, worked out again every
    // physics step from the bodies' own mass and inertia, so a heavier or longer body keeps its swing. along takes
    // the masses only, about the inertia only. an old save's axis not turned over yet keeps its old strength, and
    // the inertia about each axis goes back to the joint so it can be turned over - xlinka
    private readonly float[] _hz = new float[6];
    private readonly float[] _zeta = new float[6];
    private readonly float[] _target = new float[6];
    private readonly float[] _oldK = new float[6];
    private readonly float[] _oldC = new float[6];
    private readonly float[] _give = new float[6];
    private readonly float[] _strength = new float[6];
    private readonly float[] _damping = new float[6];
    private bool _tuning;

    // inverse mass along and inverse inertia about each axis of the joint frame as it sits now, 0 where nothing moves
    private bool Gives(PhysicsDirectBodyState3D? stateA, PhysicsDirectBodyState3D? stateB)
    {
        Array.Clear(_give);
        if (stateA == null || (_b.IsValid && stateB == null))
            return false;
        bool movesA = PhysicsServer3D.BodyGetMode(_a) == PhysicsServer3D.BodyMode.Rigid;
        bool movesB = stateB != null && PhysicsServer3D.BodyGetMode(_b) == PhysicsServer3D.BodyMode.Rigid;
        var frame = stateA.Transform.Basis * _frameA.Basis;
        for (int axis = 0; axis < 3; axis++)
        {
            var n = (axis == 0 ? frame.X : axis == 1 ? frame.Y : frame.Z).Normalized();
            if (movesA)
            {
                _give[axis] += stateA.InverseMass;
                _give[axis + 3] += n.Dot(stateA.InverseInertiaTensor * n);
            }
            if (movesB)
            {
                _give[axis] += stateB!.InverseMass;
                _give[axis + 3] += n.Dot(stateB.InverseInertiaTensor * n);
            }
        }
        return true;
    }

    private void Strengths(PhysicsDirectBodyState3D? stateA, PhysicsDirectBodyState3D? stateB, SixAxisJoint? report)
    {
        bool known = Gives(stateA, stateB);
        for (int lane = 0; lane < 6; lane++)
        {
            float stiffness, damping;
            if (_hz[lane] > 0f)
            {
                float give = _give[lane];
                PhysicsJoint.Gains(_hz[lane], _zeta[lane], give > 0f ? 1f / give : 0f, out stiffness, out damping);
            }
            else
            {
                stiffness = _oldK[lane];
                damping = _oldC[lane];
            }
            // within a thousandth of what was sent it stays as sent, a turning body shouldnt resend every step
            if (Close(stiffness, _strength[lane]))
                stiffness = _strength[lane];
            if (Close(damping, _damping[lane]))
                damping = _damping[lane];
            _strength[lane] = stiffness;
            _damping[lane] = damping;
            AxisSpring(lane % 3, lane >= 3, stiffness, damping, _target[lane]);
        }
        if (known && report != null)
            report.MeasuredTurnInertia(new float3(Inertia(_give[3]), Inertia(_give[4]), Inertia(_give[5])));
    }

    private static float Inertia(float give) => give > 0f && float.IsFinite(give) ? 1f / give : 0f;

    private static bool Close(float now, float sent) => MathF.Abs(now - sent) <= 1e-3f * MathF.Max(MathF.Abs(now), MathF.Abs(sent));

    // frequency springs ride the step callbacks of their bodies to follow mass and inertia, old ones dont need to
    private void Tune(bool on)
    {
        if (on == _tuning && (!on || _stepping))
            return;
        if (on)
        {
            _stateA = _stateB = null;
            JointLinks.StepOn(_a, this);
            if (_b.IsValid)
                JointLinks.StepOn(_b, this);
            _stepping = _tuning = true;
            return;
        }
        JointLinks.StepOff(_a, this);
        if (_b.IsValid)
            JointLinks.StepOff(_b, this);
        _stepping = _tuning = false;
        _stateA = _stateB = null;
    }

    // SIX AXIS. limits, motors and springs per axis, angles in degrees, turns negated for the engine
    // the engine numbers the springs past what its named list carries, so they go by number - xlinka
    private const int LinearSpringStiffness = 7, LinearSpringDamping = 8, LinearSpringTarget = 9;
    private const int AngularSpringStiffness = 19, AngularSpringDamping = 20, AngularSpringTarget = 21;
    private const int AngularSpringFlag = 2, LinearSpringFlag = 3;

    // ten remembered values per axis and direction, after the first eight the hinge and cone use
    private static int Block(int axis, bool turn) => 8 + (axis * 2 + (turn ? 1 : 0)) * 10;

    private void Axis(int axis, bool turn, JointAxisMode mode, float lower, float upper)
    {
        float scale = turn ? Radians : 1f;
        if (turn)
        {
            lower = Math.Clamp(lower, -180f, 180f);
            upper = Math.Clamp(upper, -180f, 180f);
        }
        bool limited = mode == JointAxisMode.Locked || (mode == JointAxisMode.Limited && lower <= upper);
        float low = mode == JointAxisMode.Limited ? lower * scale : 0f;
        float high = mode == JointAxisMode.Limited ? upper * scale : 0f;
        if (turn)
            (low, high) = (-high, -low);
        int at = Block(axis, turn);
        Six(at, axis, turn ? PhysicsServer3D.G6DofJointAxisParam.AngularLowerLimit : PhysicsServer3D.G6DofJointAxisParam.LinearLowerLimit, low);
        Six(at + 1, axis, turn ? PhysicsServer3D.G6DofJointAxisParam.AngularUpperLimit : PhysicsServer3D.G6DofJointAxisParam.LinearUpperLimit, high);
        SixFlag(at + 2, axis, turn ? PhysicsServer3D.G6DofJointAxisFlag.EnableAngularLimit : PhysicsServer3D.G6DofJointAxisFlag.EnableLinearLimit, limited);
    }

    private void Motor(int axis, bool turn, float speed, float force)
    {
        int at = Block(axis, turn) + 3;
        bool on = force > 0f && float.IsFinite(force);
        Six(at, axis, turn ? PhysicsServer3D.G6DofJointAxisParam.AngularMotorTargetVelocity : PhysicsServer3D.G6DofJointAxisParam.LinearMotorTargetVelocity,
            turn ? -speed * Radians : speed);
        // the drive limit caps a spring on the same axis too, so with the motor off it is left unlimited
        Six(at + 1, axis, turn ? PhysicsServer3D.G6DofJointAxisParam.AngularDriveTorqueLimit : PhysicsServer3D.G6DofJointAxisParam.LinearDriveForceLimit,
            on ? force : float.MaxValue);
        SixFlag(at + 2, axis, turn ? PhysicsServer3D.G6DofJointAxisFlag.EnableAngularMotor : PhysicsServer3D.G6DofJointAxisFlag.EnableLinearMotor, on);
    }

    private void AxisSpring(int axis, bool turn, float stiffness, float damping, float target)
    {
        int at = Block(axis, turn) + 6;
        bool on = stiffness > 0f && float.IsFinite(stiffness);
        if (on)
        {
            Six(at, axis, (PhysicsServer3D.G6DofJointAxisParam)(turn ? AngularSpringStiffness : LinearSpringStiffness), stiffness);
            Six(at + 1, axis, (PhysicsServer3D.G6DofJointAxisParam)(turn ? AngularSpringDamping : LinearSpringDamping), MathF.Max(0f, damping));
            Six(at + 2, axis, (PhysicsServer3D.G6DofJointAxisParam)(turn ? AngularSpringTarget : LinearSpringTarget), turn ? -target * Radians : target);
        }
        SixFlag(at + 3, axis, (PhysicsServer3D.G6DofJointAxisFlag)(turn ? AngularSpringFlag : LinearSpringFlag), on);
    }

    // only what changed goes to the engine, a limit change rebuilds the engine joint - xlinka
    private bool Changed(int slot, float value)
    {
        if (_known[slot] && _sent[slot] == value)
            return false;
        _known[slot] = true;
        _sent[slot] = value;
        return true;
    }

    private void Hinge(int slot, PhysicsServer3D.HingeJointParam param, float value)
    {
        if (Changed(slot, value))
            PhysicsServer3D.HingeJointSetParam(_joint, param, value);
    }

    private void HingeFlag(int slot, PhysicsServer3D.HingeJointFlag flag, bool on)
    {
        if (Changed(slot, on ? 1f : 0f))
            PhysicsServer3D.HingeJointSetFlag(_joint, flag, on);
    }

    private void Cone(int slot, PhysicsServer3D.ConeTwistJointParam param, float value)
    {
        if (Changed(slot, value))
            PhysicsServer3D.ConeTwistJointSetParam(_joint, param, value);
    }

    private void Six(int slot, int axis, PhysicsServer3D.G6DofJointAxisParam param, float value)
    {
        if (Changed(slot, value))
            PhysicsServer3D.Generic6DofJointSetParam(_joint, (Vector3.Axis)axis, param, value);
    }

    private void SixFlag(int slot, int axis, PhysicsServer3D.G6DofJointAxisFlag flag, bool on)
    {
        if (Changed(slot, on ? 1f : 0f))
            PhysicsServer3D.Generic6DofJointSetFlag(_joint, (Vector3.Axis)axis, flag, on);
    }

    private static float Lane(in float3 value, int axis) => axis == 0 ? value.x : axis == 1 ? value.y : value.z;

    private void Apart(bool apart)
    {
        if (apart == _apart)
            return;
        _apart = apart;
        if (apart)
            JointLinks.KeepApart(_a, _b);
        else
            JointLinks.LetMeet(_a, _b);
    }

    // against a character, not colliding means not with their capsule, the stand-in has no shape to collide with
    private Rid _capsule;
    private GodotObject? _capsuleNode;

    private void ApartFromCapsule(CharacterController? character, bool apart)
    {
        var node = apart && _a.IsValid ? (character?.Hook as CharacterControllerHook)?.GodotCharacterBody : null;
        var capsule = node != null && GodotObject.IsInstanceValid(node) ? node.GetRid() : default;
        if (capsule == _capsule)
            return;
        LetCapsuleMeet();
        if (!capsule.IsValid)
            return;
        JointLinks.KeepApart(_a, capsule);
        _capsule = capsule;
        _capsuleNode = node;
    }

    private void LetCapsuleMeet()
    {
        if (!_capsule.IsValid)
            return;
        // a capsule freed first only has this sides exception left to take back
        JointLinks.LetMeet(_a, _capsule, GodotObject.IsInstanceValid(_capsuleNode));
        _capsule = default;
        _capsuleNode = null;
    }

    // DISTANCE. once a physics step on whichever of its bodies is awake, after the step and before the next, the
    // speed apart along the line between the anchors is set so the length comes back inside its limits. a stiffness
    // makes that a spring solved implicitly so any stiffness stays stable - xlinka
    private Vector3 _anchorA;
    private Vector3 _anchorB;
    private float _min;
    private float _max;
    private float _frequency;
    private float _ratio;
    private float _oldStiffness;
    private float _oldDamping;
    private ulong _steppedFrame = ulong.MaxValue;
    private PhysicsDirectBodyState3D? _stateA;
    private PhysicsDirectBodyState3D? _stateB;

    private void HoldDistance(Rid a, Rid b, Transform3D frameA, Transform3D frameB)
    {
        var distance = (DistanceJoint)Owner;
        if (_made || (_stepping && (a != _a || b != _b)))
            Release();
        float min = MathF.Max(0f, distance.MinDistance.Value);
        float max = MathF.Max(min, distance.MaxDistance.Value);
        float frequency = MathF.Max(0f, distance.SpringFrequency.Value);
        float ratio = MathF.Max(0f, distance.SpringDampingRatio.Value);
        // an old save's spring not turned over yet keeps its newtons per metre as it always had
        float oldStiffness = frequency > 0f ? 0f : MathF.Max(0f, distance.Stiffness.Value);
        float oldDamping = frequency > 0f ? 0f : MathF.Max(0f, distance.Damping.Value);
        // a joint held to a character comes here every frame, nothing changed leaves its bodies to sleep
        bool same = _stepping && _anchorA == frameA.Origin && _anchorB == frameB.Origin && _min == min && _max == max
            && _frequency == frequency && _ratio == ratio && _oldStiffness == oldStiffness && _oldDamping == oldDamping;
        _anchorA = frameA.Origin;
        _anchorB = frameB.Origin;
        _min = min;
        _max = max;
        _frequency = frequency;
        _ratio = ratio;
        _oldStiffness = oldStiffness;
        _oldDamping = oldDamping;
        if (!_stepping)
        {
            _a = a;
            _b = b;
            _stateA = _stateB = null;
            JointLinks.Hold(a, this);
            JointLinks.StepOn(a, this);
            if (b.IsValid)
            {
                JointLinks.Hold(b, this);
                JointLinks.StepOn(b, this);
            }
            _stepping = true;
        }
        Apart(b.IsValid && !distance.CollideConnected.Value);
        if (same)
            return;
        // a body at rest gets no step, a change of length has to wake it
        PhysicsServer3D.BodySetState(a, PhysicsServer3D.BodyState.Sleeping, false);
        if (b.IsValid)
            PhysicsServer3D.BodySetState(b, PhysicsServer3D.BodyState.Sleeping, false);
    }

    private PhysicsDirectBodyState3D? State(Rid body, ref PhysicsDirectBodyState3D? cached)
    {
        if (cached != null && GodotObject.IsInstanceValid(cached))
            return cached;
        cached = PhysicsServer3D.BodyGetDirectState(body);
        return cached;
    }

    void IBodyStep.Step() => Step();

    internal void Step()
    {
        if (!_stepping)
            return;
        ulong frame = global::Godot.Engine.GetPhysicsFrames();
        if (frame == _steppedFrame)
            return;
        _steppedFrame = frame;
        var stateA = State(_a, ref _stateA);
        if (stateA == null)
            return;
        var stateB = _b.IsValid ? State(_b, ref _stateB) : null;
        if (_b.IsValid && stateB == null)
            return;
        if (_tuning)
        {
            Strengths(stateA, stateB, Owner as SixAxisJoint);
            return;
        }

        var placeA = stateA.Transform;
        var at = placeA * _anchorA;
        var there = stateB != null ? stateB.Transform * _anchorB : _anchorB;
        var line = there - at;
        float length = line.Length();
        if (length < 1e-6f)
            return;
        var along = line / length;

        float error = length > _max ? length - _max : length < _min ? length - _min : 0f;
        if (error == 0f)
            return;

        bool movesA = PhysicsServer3D.BodyGetMode(_a) == PhysicsServer3D.BodyMode.Rigid;
        bool movesB = stateB != null && PhysicsServer3D.BodyGetMode(_b) == PhysicsServer3D.BodyMode.Rigid;
        if (!movesA && !movesB)
            return;

        var armA = at - (placeA.Origin + stateA.CenterOfMass);
        var velocityA = stateA.LinearVelocity + stateA.AngularVelocity.Cross(armA);
        var armB = Vector3.Zero;
        var velocityB = Vector3.Zero;
        if (stateB != null)
        {
            armB = there - (stateB.Transform.Origin + stateB.CenterOfMass);
            velocityB = stateB.LinearVelocity + stateB.AngularVelocity.Cross(armB);
        }
        float apart = (velocityB - velocityA).Dot(along);

        float give = 0f;
        if (movesA)
            give += stateA.InverseMass + (stateA.InverseInertiaTensor * armA.Cross(along)).Cross(armA).Dot(along);
        if (movesB)
            give += stateB!.InverseMass + (stateB.InverseInertiaTensor * armB.Cross(along)).Cross(armB).Dot(along);
        if (!(give > 1e-9f))
            return;
        float mass = 1f / give;
        float step = 1f / global::Godot.Engine.PhysicsTicksPerSecond;
        // gravity still goes on in the step right after this. leave it out and the damping takes part of the pull for a swing,
        // so a hanging thing hangs lower the more its damped, absolute pain - xlinka
        if (movesB)
            apart += (stateB!.GetConstantForce() * stateB.InverseMass).Dot(along) * step;
        if (movesA)
            apart -= (stateA.GetConstantForce() * stateA.InverseMass).Dot(along) * step;

        // the strength for the mass that moves along the line now, so the swing keeps its frequency whatever they weigh
        float stiffness = _oldStiffness, damping = _oldDamping;
        if (_frequency > 0f)
        {
            float moving = (movesA ? stateA.InverseMass : 0f) + (movesB ? stateB!.InverseMass : 0f);
            PhysicsJoint.Gains(_frequency, _ratio, moving > 0f ? 1f / moving : 0f, out stiffness, out damping);
        }

        float push = DistanceSolve.Push(error, apart, mass, stiffness, damping, step, rod: _max <= _min);
        if (push == 0f)
            return;

        var impulse = along * push;
        if (movesB)
            PhysicsServer3D.BodyApplyImpulse(_b, impulse, there - stateB!.Transform.Origin);
        if (movesA)
            PhysicsServer3D.BodyApplyImpulse(_a, -impulse, at - placeA.Origin);
    }

    private void Release()
    {
        if (_made && _joint.IsValid)
            PhysicsServer3D.JointClear(_joint);
        _made = false;
        _madeAs = null;
        if (_apart)
        {
            JointLinks.LetMeet(_a, _b);
            _apart = false;
        }
        LetCapsuleMeet();
        if (_stepping)
        {
            JointLinks.StepOff(_a, this);
            if (_b.IsValid)
                JointLinks.StepOff(_b, this);
            _stepping = false;
            _tuning = false;
            _stateA = _stateB = null;
        }
        Array.Clear(_strength);
        Array.Clear(_damping);
        if (_a.IsValid)
            JointLinks.Drop(_a, this);
        if (_b.IsValid)
            JointLinks.Drop(_b, this);
        _a = _b = default;
    }

    // one of its bodies is about to be freed
    internal void BodyGone()
    {
        Release();
        if (Owner is { IsDestroyed: false } joint)
            joint.HookWaiting = true;
    }

    public override void Destroy(bool destroyingWorld)
    {
        Release();
        DropFollower();
        if (_joint.IsValid)
        {
            PhysicsServer3D.FreeRid(_joint);
            _joint = default;
        }
        base.Destroy(destroyingWorld);
    }

    private static Transform3D Pose(in float3 position, in floatQ rotation)
    {
        var q = rotation.Normalized;
        return new Transform3D(new Basis(new Quaternion(q.x, q.y, q.z, q.w)), new Vector3(position.x, position.y, position.z));
    }

    private static Transform3D Pose(in Vector3 position, in floatQ rotation)
        => Pose(new float3(position.X, position.Y, position.Z), rotation);

    private static floatQ ToCore(in Quaternion q) => new(q.X, q.Y, q.Z, q.W);

    private static bool Near(in Transform3D x, in Transform3D y)
        => x.Origin.DistanceSquaredTo(y.Origin) < 1e-10f
            && MathF.Abs(x.Basis.GetRotationQuaternion().Dot(y.Basis.GetRotationQuaternion())) > 0.9999999f;
}
