// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System.Collections.Generic;
using Godot;
using Lumora.Core;
using Lumora.Core.Components;
using Lumora.Core.Components.Interaction;
using Lumora.Core.Math;
using Lumora.Core.Physics;

namespace Lumora.Godot.Hooks;

// HELD BY ITS PHYSICS. the body stays free and the hands push it once a physics step, PhysicsGrab says how hard
// this part only keeps it awake, feeds it and lets it pass through the users carrying it - xlinka
public partial class RigidBodyHook : IBodyStep
{
    private GripDrive? _drive;
    private bool _gripping;
    private bool _carried;

    // everyone with a hand on it, on every machine. people dont bump into what they carry
    private List<(User Person, Rid Capsule, GodotObject? Node)>? _carriers;

    // shared scratch, only good inside PassThroughCarriers
    private static readonly List<(User Person, Rid Capsule, GodotObject? Node)> _carriersNow = new();

    internal bool CarriedBy(User? person)
    {
        if (_carriers == null)
            return false;
        foreach (var carrier in _carriers)
        {
            if (ReferenceEquals(carrier.Person, person))
                return true;
        }
        return false;
    }

    // runs = this machine simulates it and its free right now
    private void Grip(bool runs)
    {
        var item = Owner is { IsDestroyed: false } body ? body.Gripped : null;
        PassThroughCarriers(item);
        if (!runs || item == null)
        {
            EndGrip();
            return;
        }
        _drive ??= new GripDrive();
        _drive.Refresh(Owner, item, 1f / global::Godot.Engine.PhysicsTicksPerSecond);
        if (_gripping)
            return;
        _gripping = true;
        PhysicsServer3D.BodySetState(_body, PhysicsServer3D.BodyState.CanSleep, false);
        PhysicsServer3D.BodySetState(_body, PhysicsServer3D.BodyState.Sleeping, false);
        JointLinks.StepOn(_body, this);
    }

    private void EndGrip()
    {
        if (!_gripping)
            return;
        _gripping = false;
        _drive = null;
        if (!_body.IsValid)
            return;
        JointLinks.StepOff(_body, this);
        PhysicsServer3D.BodySetState(_body, PhysicsServer3D.BodyState.CanSleep, true);
    }

    void IBodyStep.Step()
    {
        if (!_gripping || _frozen || _remote || _drive == null || Owner == null || Owner.IsDestroyed)
            return;
        var members = _drive.Members;
        var bodies = _drive.Bodies;
        for (int i = 0; i < members.Length; i++)
        {
            bodies[i].Moves = false;
            (members[i].Hook as RigidBodyHook)?.ReadGrip(ref bodies[i]);
        }
        _drive.Step(1f / global::Godot.Engine.PhysicsTicksPerSecond);
        for (int i = 0; i < members.Length; i++)
        {
            if (bodies[i].Moves)
                (members[i].Hook as RigidBodyHook)?.PushGrip(bodies[i]);
        }
    }

    private void ReadGrip(ref GripBody body)
    {
        if (!_body.IsValid || State is not { } state)
            return;
        var pose = state.Transform;
        var turn = pose.Basis.GetRotationQuaternion();
        var inertia = state.InverseInertiaTensor;
        float inverseMass = state.InverseMass;
        body.Position = ToCore(pose.Origin);
        body.Turn = new floatQ(turn.X, turn.Y, turn.Z, turn.W);
        body.Motion = new RigidBodyMotion
        {
            InverseMass = inverseMass,
            CenterOfMass = ToCore(pose.Origin + state.CenterOfMass),
            LinearVelocity = ToCore(state.LinearVelocity),
            AngularVelocity = ToCore(state.AngularVelocity),
            InverseInertia0 = ToCore(inertia.Column0),
            InverseInertia1 = ToCore(inertia.Column1),
            InverseInertia2 = ToCore(inertia.Column2),
        };
        body.Moves = _mode == PhysicsServer3D.BodyMode.Rigid && inverseMass > 0f && float.IsFinite(inverseMass);
    }

    private void PushGrip(in GripBody body)
    {
        if (body.Impulse == float3.Zero && body.Twist == float3.Zero)
            return;
        // a sleeping body just eats the impulse, wake it first
        if (State is { Sleeping: true })
            PhysicsServer3D.BodySetState(_body, PhysicsServer3D.BodyState.Sleeping, false);
        PhysicsServer3D.BodyApplyCentralImpulse(_body, new Vector3(body.Impulse.x, body.Impulse.y, body.Impulse.z));
        PhysicsServer3D.BodyApplyTorqueImpulse(_body, new Vector3(body.Twist.x, body.Twist.y, body.Twist.z));
    }

    // one way is enough for the engine, the characters own casts ask CarriedBy
    private void PassThroughCarriers(Grabbable? item)
    {
        _carriersNow.Clear();
        if (item != null && Owner.World?.Hook is WorldHook world)
        {
            var pulls = item.Pulls;
            for (int i = 0; i < pulls.Count; i++)
            {
                if (pulls[i].Counts && pulls[i].Puller is { } person && world.CapsuleOf(person, out var capsule, out var node)
                    && !_carriersNow.Exists(c => c.Capsule == capsule))
                    _carriersNow.Add((person, capsule, node));
            }
        }
        if ((_carriers == null || _carriers.Count == 0) && _carriersNow.Count == 0 && item != null == _carried)
            return;
        _carriers ??= new();
        bool changed = item != null != _carried;
        _carried = item != null;
        for (int i = _carriers.Count - 1; i >= 0; i--)
        {
            var was = _carriers[i];
            if (_carriersNow.Exists(c => c.Capsule == was.Capsule))
                continue;
            JointLinks.LetMeet(_body, was.Capsule, StillThere(was));
            _carriers.RemoveAt(i);
            changed = true;
        }
        foreach (var now in _carriersNow)
        {
            if (_carriers.Exists(c => c.Capsule == now.Capsule))
                continue;
            JointLinks.KeepApart(_body, now.Capsule);
            _carriers.Add(now);
            changed = true;
        }
        _carriersNow.Clear();
        if (changed)
            _pump?.CarriedChanged(this, _carried);
    }

    private void LeaveCarriers()
    {
        if (_carriers == null)
            return;
        foreach (var was in _carriers)
            JointLinks.LetMeet(_body, was.Capsule, StillThere(was));
        _carriers.Clear();
    }

    private bool StillThere((User Person, Rid Capsule, GodotObject? Node) carrier)
        => carrier.Node != null ? GodotObject.IsInstanceValid(carrier.Node) : (Owner?.World?.Hook as WorldHook)?.IsStandIn(carrier.Capsule) == true;

    // runs now and then while its held, a helper can lose the right to hold it or only just get a body here
    internal void LookAtGrip() => Grip(_gripping);

    public bool TryShownPose(out float3 position, out floatQ rotation)
    {
        position = _drawnPos;
        rotation = _drawnRot;
        return _driving && float.IsFinite(position.x);
    }
}
