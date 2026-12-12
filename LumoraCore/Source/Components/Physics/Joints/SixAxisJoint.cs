// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Lumora.Core.Math;
using Lumora.Core.Networking.Sync;
using Lumora.Script;

namespace Lumora.Core.Components;

// each of the six ways a body can move set on its own, along and about the joint frames x, y (Axis) and z
// a vector field holds one number per axis. a motor runs while its force is above 0, a spring while its frequency is
// a spring pulls to its target, a motor drives at its speed, both on one axis drive to the target at most that fast
// a spring is set by how many times a second it swings and a damping ratio, the same feel whatever the bodies weigh
// angles count counter-clockwise looking down each axis - xlinka
[ComponentCategory("Physics/Joints")]
public class SixAxisJoint : PhysicsJoint
{
    public readonly Sync<JointAxisMode> MoveX;
    public readonly Sync<JointAxisMode> MoveY;
    public readonly Sync<JointAxisMode> MoveZ;
    public readonly Sync<JointAxisMode> TurnX;
    public readonly Sync<JointAxisMode> TurnY;
    public readonly Sync<JointAxisMode> TurnZ;

    [Quantity(typeof(DistanceKind))]
    public readonly Sync<float3> MoveLower;
    [Quantity(typeof(DistanceKind))]
    public readonly Sync<float3> MoveUpper;

    [Quantity(typeof(AngleKind), "°", Stored = "deg")]
    public readonly Sync<float3> TurnLower;
    [Quantity(typeof(AngleKind), "°", Stored = "deg")]
    public readonly Sync<float3> TurnUpper;

    // metres per second, and newtons at most
    [Quantity(typeof(SpeedKind))]
    public readonly Sync<float3> MoveMotorSpeed;
    [Quantity(typeof(ForceKind))]
    public readonly Sync<float3> MoveMotorForce;

    // degrees per second, and newton metres at most
    public readonly Sync<float3> TurnMotorSpeed;
    [Quantity(typeof(TorqueKind))]
    public readonly Sync<float3> TurnMotorTorque;

    // an old saves springs, newtons per metre and newton seconds per metre along, newton metres per radian and
    // newton metre seconds per radian about. each axis turns into frequency and ratio the first time the joint runs
    // with what it moves known, then clears. a write here still lands the same way
    [HideInInspector]
    public readonly Sync<float3> MoveSpringStiffness;
    [HideInInspector]
    public readonly Sync<float3> MoveSpringDamping;
    [Quantity(typeof(DistanceKind))]
    public readonly Sync<float3> MoveSpringTarget;

    [HideInInspector]
    public readonly Sync<float3> TurnSpringStiffness;
    [HideInInspector]
    public readonly Sync<float3> TurnSpringDamping;
    [Quantity(typeof(AngleKind), "°", Stored = "deg")]
    public readonly Sync<float3> TurnSpringTarget;

    // swings a second, 0 is no spring, and the damping ratio, 0 swings on, 1 settles with no overshoot
    [Quantity(typeof(FrequencyKind), "Hz")]
    public readonly Sync<float3> MoveSpringFrequency;
    public readonly Sync<float3> MoveSpringDampingRatio;
    [Quantity(typeof(FrequencyKind), "Hz")]
    public readonly Sync<float3> TurnSpringFrequency;
    public readonly Sync<float3> TurnSpringDampingRatio;

    public SixAxisJoint()
    {
        MoveX = new Sync<JointAxisMode>(this, JointAxisMode.Locked);
        MoveY = new Sync<JointAxisMode>(this, JointAxisMode.Locked);
        MoveZ = new Sync<JointAxisMode>(this, JointAxisMode.Locked);
        TurnX = new Sync<JointAxisMode>(this, JointAxisMode.Free);
        TurnY = new Sync<JointAxisMode>(this, JointAxisMode.Free);
        TurnZ = new Sync<JointAxisMode>(this, JointAxisMode.Free);
        MoveLower = new Sync<float3>(this, new float3(-0.5f, -0.5f, -0.5f));
        MoveUpper = new Sync<float3>(this, new float3(0.5f, 0.5f, 0.5f));
        TurnLower = new Sync<float3>(this, new float3(-45f, -45f, -45f));
        TurnUpper = new Sync<float3>(this, new float3(45f, 45f, 45f));
        MoveMotorSpeed = new Sync<float3>(this, float3.Zero);
        MoveMotorForce = new Sync<float3>(this, float3.Zero);
        TurnMotorSpeed = new Sync<float3>(this, float3.Zero);
        TurnMotorTorque = new Sync<float3>(this, float3.Zero);
        MoveSpringStiffness = new Sync<float3>(this, float3.Zero);
        MoveSpringDamping = new Sync<float3>(this, float3.Zero);
        MoveSpringTarget = new Sync<float3>(this, float3.Zero);
        TurnSpringStiffness = new Sync<float3>(this, float3.Zero);
        TurnSpringDamping = new Sync<float3>(this, float3.Zero);
        TurnSpringTarget = new Sync<float3>(this, float3.Zero);
        MoveSpringFrequency = new Sync<float3>(this, float3.Zero);
        MoveSpringDampingRatio = new Sync<float3>(this, new float3(0.5f, 0.5f, 0.5f));
        TurnSpringFrequency = new Sync<float3>(this, float3.Zero);
        TurnSpringDampingRatio = new Sync<float3>(this, new float3(0.5f, 0.5f, 0.5f));
    }

    public Sync<JointAxisMode> Mode(int axis, bool turn) => axis switch
    {
        0 => turn ? TurnX : MoveX,
        1 => turn ? TurnY : MoveY,
        _ => turn ? TurnZ : MoveZ,
    };

    public static float Lane(in float3 value, int axis) => axis == 0 ? value.x : axis == 1 ? value.y : value.z;

    public static float3 WithLane(in float3 value, int axis, float lane)
        => axis == 0 ? new float3(lane, value.y, value.z) : axis == 1 ? new float3(value.x, lane, value.z) : new float3(value.x, value.y, lane);

    // an old spring on one axis waits while its frequency is 0 and its old stiffness isnt
    public bool OldSpringWaiting(int axis, bool turn)
        => Lane((turn ? TurnSpringFrequency : MoveSpringFrequency).Value, axis) <= 0f
            && Lane((turn ? TurnSpringStiffness : MoveSpringStiffness).Value, axis) > 0f;

    // TURN INERTIA. what a body resists turning with comes from its colliders, which only the engine side works out.
    // the machine running the joint hands it here, kilogram square metres about each axis, 0 where nothing turns
    private readonly object _measured = new();
    private float3 _turnInertia;

    public void MeasuredTurnInertia(in float3 inertia)
    {
        lock (_measured)
            _turnInertia = inertia;
    }

    public float3 TurnInertia
    {
        get
        {
            lock (_measured)
                return _turnInertia;
        }
    }

    // along takes the moving mass, about takes the engine's inertia, an axis with neither known waits
    private float MassFor(int axis, bool turn) => turn ? Lane(TurnInertia, axis) : MovingMass();

    protected override void ConvertOldSprings()
    {
        for (int pass = 0; pass < 2; pass++)
        {
            bool turn = pass == 1;
            var frequency = turn ? TurnSpringFrequency : MoveSpringFrequency;
            var ratio = turn ? TurnSpringDampingRatio : MoveSpringDampingRatio;
            var stiffness = turn ? TurnSpringStiffness : MoveSpringStiffness;
            var damping = turn ? TurnSpringDamping : MoveSpringDamping;
            for (int axis = 0; axis < 3; axis++)
            {
                if (!OldSpringWaiting(axis, turn))
                    continue;
                float mass = MassFor(axis, turn);
                if (!(mass > 0f))
                    continue;
                float k = Lane(stiffness.Value, axis);
                float hz = FrequencyOf(k, mass);
                float zeta = RatioOf(k, Lane(damping.Value, axis), mass);
                stiffness.Value = WithLane(stiffness.Value, axis, 0f);
                damping.Value = WithLane(damping.Value, axis, 0f);
                frequency.Value = WithLane(frequency.Value, axis, hz);
                ratio.Value = WithLane(ratio.Value, axis, zeta);
            }
        }
    }

    // a graph still writing the old fields reopens those axes to be turned over again with what it wrote. a damping
    // written after the turn takes the strength the frequency has now. a frequency set by hand wins over an old
    // spring still waiting on that axis, so an axis never holds both -xlinka
    protected override void OnSyncMemberChanged(IChangeable member)
    {
        base.OnSyncMemberChanged(member);
        if (ReferenceEquals(member, MoveSpringFrequency) || ReferenceEquals(member, TurnSpringFrequency))
        {
            if (WrittenHere(member))
                DropOldUnder((Sync<float3>)member, ReferenceEquals(member, TurnSpringFrequency));
            return;
        }
        bool turn = ReferenceEquals(member, TurnSpringStiffness) || ReferenceEquals(member, TurnSpringDamping);
        bool isStiffness = ReferenceEquals(member, MoveSpringStiffness) || ReferenceEquals(member, TurnSpringStiffness);
        if ((!turn && !isStiffness && !ReferenceEquals(member, MoveSpringDamping)) || !WrittenHere(member))
            return;
        var frequency = turn ? TurnSpringFrequency : MoveSpringFrequency;
        var stiffness = turn ? TurnSpringStiffness : MoveSpringStiffness;
        var damping = turn ? TurnSpringDamping : MoveSpringDamping;
        for (int axis = 0; axis < 3; axis++)
        {
            float hz = Lane(frequency.Value, axis);
            if (!(hz > 0f))
                continue;
            if (isStiffness)
            {
                if (Lane(stiffness.Value, axis) > 0f)
                    frequency.Value = WithLane(frequency.Value, axis, 0f);
            }
            else if (Lane(damping.Value, axis) > 0f && Lane(stiffness.Value, axis) <= 0f && MassFor(axis, turn) is var mass && mass > 0f)
            {
                Gains(hz, 0f, mass, out float strength, out _);
                stiffness.Value = WithLane(stiffness.Value, axis, strength);
                frequency.Value = WithLane(frequency.Value, axis, 0f);
            }
        }
    }

    private void DropOldUnder(Sync<float3> frequency, bool turn)
    {
        var stiffness = turn ? TurnSpringStiffness : MoveSpringStiffness;
        var damping = turn ? TurnSpringDamping : MoveSpringDamping;
        for (int axis = 0; axis < 3; axis++)
        {
            if (!(Lane(frequency.Value, axis) > 0f) || !(Lane(stiffness.Value, axis) > 0f))
                continue;
            stiffness.Value = WithLane(stiffness.Value, axis, 0f);
            damping.Value = WithLane(damping.Value, axis, 0f);
        }
    }
}
