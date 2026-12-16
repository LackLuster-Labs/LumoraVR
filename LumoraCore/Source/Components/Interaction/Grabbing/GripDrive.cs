// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using Lumora.Core.Math;
using Lumora.Core.Physics;

namespace Lumora.Core.Components.Interaction;

// every hand on one body and the bodies jointed to it, owned by the code that steps the body. that fills in the
// motion before a step and gets the pushes back - xlinka
public sealed class GripDrive
{
    private const int MostHands = 8;

    // body 0 is the held one, the same order in both
    public RigidBody[] Members { get; private set; } = Array.Empty<RigidBody>();
    public GripBody[] Bodies { get; private set; } = Array.Empty<GripBody>();

    private GripPull[] _pulls = Array.Empty<GripPull>();
    private PhysicsJoint[] _joints = Array.Empty<PhysicsJoint>();
    private GripTie[] _ties = Array.Empty<GripTie>();
    private readonly GripTies _solver = new();

    private readonly List<RigidBody> _group = new();
    private readonly List<PhysicsJoint> _on = new();
    private readonly List<PhysicsJoint> _found = new();

    // call after a hand, joint or setting changed, and every so often anyway
    public void Refresh(RigidBody body, Grabbable item, float step)
    {
        Hands(item);
        Group(body);
        for (int i = 0; i < Members.Length; i++)
        {
            var member = Members[i];
            ref var now = ref Bodies[i];
            now.Fall = member.UseGravity.Value && member.World is { } world ? world.Physics.Gravity : float3.Zero;
            now.Keeps = MathF.Max(0f, 1f - member.LinearDamping.Value * step);
            now.KeepsSpin = MathF.Max(0f, 1f - member.AngularDamping.Value * step);
        }
    }

    private void Hands(Grabbable item)
    {
        var pulls = item.Pulls;
        int count = 0;
        bool same = true;
        for (int i = 0; i < pulls.Count && count < MostHands; i++)
        {
            if (!pulls[i].Counts)
                continue;
            same &= count < _pulls.Length && ReferenceEquals(_pulls[count], pulls[i]);
            count++;
        }
        if (same && count == _pulls.Length)
            return;
        _pulls = new GripPull[count];
        for (int i = 0, at = 0; i < pulls.Count && at < count; i++)
        {
            if (pulls[i].Counts)
                _pulls[at++] = pulls[i];
        }
    }

    private void Group(RigidBody body)
    {
        _group.Clear();
        JointGraph.Group(body, _group);
        _group.Remove(body);
        _group.Insert(0, body);
        _found.Clear();
        foreach (var member in _group)
        {
            JointGraph.On(member, _on);
            foreach (var joint in _on)
            {
                if (joint.Enabled.Value && joint.Slot is { IsActive: true } && !joint.Dangling && joint.Character == null && !_found.Contains(joint))
                    _found.Add(joint);
            }
        }
        _on.Clear();
        if (Members.Length != _group.Count || !ReferenceEquals(Members[0], body))
        {
            Members = _group.ToArray();
            Bodies = new GripBody[Members.Length];
        }
        else
        {
            _group.CopyTo(Members);
        }

        var ties = _found.Count == _ties.Length ? _ties : new GripTie[_found.Count];
        for (int i = 0; i < _found.Count; i++)
        {
            bool known = i < _joints.Length && ReferenceEquals(_joints[i], _found[i]);
            Tie(_found[i], ref ties[i], known);
        }
        _ties = ties;
        _joints = _found.ToArray();
        _found.Clear();
        _group.Clear();
    }

    private void Tie(PhysicsJoint joint, ref GripTie tie, bool known)
    {
        if (!known)
            tie = default;
        var body = joint.Body;
        var other = joint.Connected;
        tie.A = Array.IndexOf(Members, body);
        tie.B = other != null ? Array.IndexOf(Members, other) : -1;
        tie.Off = tie.A < 0 || (other != null && tie.B < 0);
        if (tie.Off)
            return;
        joint.JointPose(out var here, out _);
        joint.ConnectedPose(out var there, out var frame);
        tie.SpotA = body!.Slot.GlobalRotation.Inverse * (here - body.Slot.GlobalPosition);
        tie.SpotB = there;
        tie.Frame = frame;
        if (other != null)
        {
            var back = other.Slot.GlobalRotation.Inverse;
            tie.SpotB = back * (there - other.Slot.GlobalPosition);
            tie.Frame = (back * frame).Normalized;
        }
        tie.Rope = 0f;
        // axes of the joint frame, y is the hinge and the slide
        switch (joint)
        {
            case HingeJoint:
                tie.Moves = 7;
                tie.Turns = 5;
                break;
            case FixedJoint:
                tie.Moves = 7;
                tie.Turns = 7;
                break;
            case BallJoint:
                tie.Moves = 7;
                tie.Turns = 0;
                break;
            case SliderJoint:
                tie.Moves = 5;
                tie.Turns = 7;
                break;
            case SixAxisJoint six:
                tie.Moves = tie.Turns = 0;
                for (int axis = 0; axis < 3; axis++)
                {
                    if (six.Mode(axis, false).Value == JointAxisMode.Locked)
                        tie.Moves |= (byte)(1 << axis);
                    if (six.Mode(axis, true).Value == JointAxisMode.Locked)
                        tie.Turns |= (byte)(1 << axis);
                }
                break;
            case DistanceJoint rope:
                // springy ropes give, the physics engine pulls on those itself
                tie.Rope = rope.SpringFrequency.Value > 0f || rope.Stiffness.Value > 0f ? 0f : MathF.Max(1e-4f, rope.MaxDistance.Value);
                tie.Off = tie.Rope <= 0f;
                break;
            default:
                tie.Off = true;
                break;
        }
    }

    // Bodies holds the current motion going in and the pushes coming out
    public void Step(float step)
    {
        if (Bodies.Length == 0)
            return;
        Span<GripAim> aims = stackalloc GripAim[MostHands];
        int count = 0;
        ref var held = ref Bodies[0];
        var scale = Members[0].Slot.GlobalScale;
        for (int i = 0; i < _pulls.Length; i++)
        {
            var pull = _pulls[i];
            if (pull.IsDestroyed || !pull.Feed.Known || pull.Item.Target is not { IsDestroyed: false } item)
                continue;
            pull.Feed.Step(step, out var wanted, out var wantedTurn, out var speed, out var spin);
            var spot = pull.Point.Value;
            var arm = new float3(spot.x * scale.x, spot.y * scale.y, spot.z * scale.z);
            var reach = wantedTurn * arm;
            aims[count++] = new GripAim
            {
                Point = held.Position + held.Turn * arm,
                Target = wanted + reach,
                Turn = held.Turn,
                Wanted = wantedTurn,
                Speed = speed + float3.Cross(spin, reach),
                Spin = spin,
                Ride = pull.Ride,
                Strength = item.GrabForce.Value,
            };
        }

        bool tied = false;
        for (int i = 0; i < _ties.Length; i++)
        {
            ref var tie = ref _ties[i];
            tie.Idle = tie.Off || _joints[i].IsDestroyed || !_joints[i].IsLive;
            tied |= !tie.Idle;
        }
        if (!tied)
        {
            for (int i = 0; i < Bodies.Length; i++)
                Bodies[i].Impulse = Bodies[i].Twist = float3.Zero;
            if (held.Moves)
                GripSolve.Step(held.Motion, new GripLoad { Fall = held.Fall, Keeps = held.Keeps, KeepsSpin = held.KeepsSpin },
                    aims[..count], step, out held.Impulse, out held.Twist);
            return;
        }
        _solver.Step(Bodies, _ties, aims[..count], step);
    }
}
