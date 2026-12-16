// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System.Collections.Generic;
using Godot;
using Lumora.Core;
using Lumora.Core.Components;

namespace Lumora.Godot.Hooks;

// Remote characters have no local collision shapes. World-layer kinematic capsules let simulated bodies collide with them without blocking local walking or slot casts. - xlinka
public partial class WorldHook
{
    private sealed class StandIn
    {
        public Rid Body;
        public Rid Shape;
        public float Radius = -1f;
        public float Height = -1f;
        public Vector3 Offset;
        public Vector3 Last;
        public bool Placed;
        public ulong Seen;
    }

    private readonly Dictionary<User, StandIn> _standIns = new();
    private readonly List<User> _standInUsers = new();
    private readonly List<User> _standInGone = new();
    private readonly HashSet<Rid> _standInBodies = new();
    private PhysicsShapeQueryParameters3D? _touchQuery;
    private CapsuleShape3D? _touchShape;
    private global::Godot.Collections.Array<Rid>? _touchExclude;
    private PhysicsIntersectShapeResult3D? _touchHits;
    private ulong _standInFrame;
    private double _standInTime = double.NaN;

    // how far past a capsule a body still counts as touched, a walk stops a hair off the surface
    private const float TouchReach = 0.04f;

    public void StepBodies()
    {
        PollTouches();
        if (_bodies == null)
            return;
        StepStandIns();
        _bodies.Step();
    }

    private void StepStandIns()
    {
        var world = Owner;
        if (world == null || world.IsDisposed || WorldRoot == null || !GodotObject.IsInstanceValid(WorldRoot) || !WorldRoot.IsInsideTree())
            return;
        _standInFrame++;
        double now = world.Time.TotalTime;
        float dt = double.IsNaN(_standInTime) ? 0f : (float)(now - _standInTime);
        _standInTime = now;
        var local = world.LocalUser;
        Rid ownBody = default;
        if (local?.Root?.Slot?.GetComponent<CharacterController>()?.Hook is CharacterControllerHook ownHook && ownHook.GodotCharacterBody != null
            && GodotObject.IsInstanceValid(ownHook.GodotCharacterBody))
            ownBody = ownHook.GodotCharacterBody.GetRid();

        world.GetAllUsers(_standInUsers);
        foreach (var user in _standInUsers)
        {
            if (user == null || user.IsDestroyed)
                continue;
            var root = user.Root?.Slot;
            if (root == null || root.IsDestroyed || !root.IsActive)
                continue;
            var capsule = CapsuleOf(root);
            if (capsule == null)
                continue;
            float scale = System.MathF.Abs(root.GlobalScale.y);
            float radius = capsule.Radius.Value * scale;
            float height = System.MathF.Max(capsule.Height.Value * scale, radius * 2f);
            var offset = capsule.Offset.Value * scale;
            var at = root.GlobalPosition;
            var turn = root.GlobalRotation;
            var pose = new Transform3D(new Basis(new Quaternion(turn.x, turn.y, turn.z, turn.w)), new Vector3(at.x, at.y, at.z));

            Rid self = default;
            if (!ReferenceEquals(user, local))
            {
                self = PlaceStandIn(user, radius, height, new Vector3(offset.x, offset.y, offset.z), pose, dt).Body;
            }
            else
            {
                self = ownBody;
            }
            NoteTouches(user, pose * new Transform3D(Basis.Identity, new Vector3(offset.x, offset.y, offset.z)), radius, height, self);
        }

        _standInGone.Clear();
        foreach (var (user, standIn) in _standIns)
        {
            if (standIn.Seen != _standInFrame)
                _standInGone.Add(user);
        }
        foreach (var user in _standInGone)
            FreeStandIn(user);
    }

    internal bool CapsuleOf(User person, out Rid capsule, out GodotObject? node)
    {
        capsule = default;
        node = null;
        if (ReferenceEquals(person, Owner?.LocalUser))
        {
            node = (person.Root?.Slot?.GetComponent<CharacterController>()?.Hook as CharacterControllerHook)?.GodotCharacterBody;
            if (node is not CharacterBody3D body || !GodotObject.IsInstanceValid(body))
                return false;
            capsule = body.GetRid();
            return true;
        }
        if (!_standIns.TryGetValue(person, out var standIn))
            return false;
        capsule = standIn.Body;
        return true;
    }

    internal bool IsStandIn(Rid body) => _standInBodies.Contains(body);

    private static CapsuleCollider? CapsuleOf(Lumora.Core.Slot root)
    {
        foreach (var component in root.Components)
        {
            if (component is CapsuleCollider { IsDestroyed: false } capsule && capsule.Enabled && capsule.Type.Value == Lumora.Core.Physics.ColliderType.CharacterOnly)
                return capsule;
        }
        return null;
    }

    private StandIn PlaceStandIn(User user, float radius, float height, Vector3 offset, Transform3D pose, float dt)
    {
        if (!_standIns.TryGetValue(user, out var standIn))
        {
            standIn = new StandIn { Body = PhysicsServer3D.BodyCreate() };
            PhysicsServer3D.BodySetMode(standIn.Body, PhysicsServer3D.BodyMode.Kinematic);
            PhysicsServer3D.BodySetCollisionLayer(standIn.Body, CollisionBit);
            PhysicsServer3D.BodySetCollisionMask(standIn.Body, 0u);
            PhysicsServer3D.BodySetRayPickable(standIn.Body, false);
            PhysicsServer3D.BodySetSpace(standIn.Body, WorldRoot.GetWorld3D().Space);
            standIn.Shape = PhysicsServer3D.CapsuleShapeCreate();
            _standIns[user] = standIn;
            _standInBodies.Add(standIn.Body);
        }
        standIn.Seen = _standInFrame;
        if (standIn.Radius != radius || standIn.Height != height || standIn.Offset != offset)
        {
            PhysicsServer3D.ShapeSetData(standIn.Shape, new global::Godot.Collections.Dictionary { { "radius", radius }, { "height", height } });
            if (standIn.Radius < 0f)
                PhysicsServer3D.BodyAddShape(standIn.Body, standIn.Shape, new Transform3D(Basis.Identity, offset));
            else
                PhysicsServer3D.BodySetShapeTransform(standIn.Body, 0, new Transform3D(Basis.Identity, offset));
            standIn.Radius = radius;
            standIn.Height = height;
            standIn.Offset = offset;
        }

        // moved at the speed it actually moves so whatever it walks into gets shoved not teleported through
        var velocity = standIn.Placed && dt > 1e-4f ? (pose.Origin - standIn.Last) / dt : Vector3.Zero;
        if (!standIn.Placed || velocity.LengthSquared() > 400f)
            velocity = Vector3.Zero;
        PhysicsServer3D.BodySetState(standIn.Body, PhysicsServer3D.BodyState.Transform, pose);
        PhysicsServer3D.BodySetState(standIn.Body, PhysicsServer3D.BodyState.LinearVelocity, velocity);
        standIn.Last = pose.Origin;
        standIn.Placed = true;
        return standIn;
    }

    private void FreeStandIn(User user)
    {
        if (!_standIns.Remove(user, out var standIn))
            return;
        _standInBodies.Remove(standIn.Body);
        PhysicsServer3D.FreeRid(standIn.Body);
        PhysicsServer3D.FreeRid(standIn.Shape);
    }

    private void FreeStandIns()
    {
        _standInGone.Clear();
        _standInGone.AddRange(_standIns.Keys);
        foreach (var user in _standInGone)
            FreeStandIn(user);
    }

    // notes the rigid bodies a capsule touches and which user, its own body excluded
    private void NoteTouches(User user, Transform3D pose, float radius, float height, Rid self)
    {
        var space = GetSpace();
        if (space == null)
            return;
        _touchShape ??= new CapsuleShape3D();
        _touchShape.Radius = radius + TouchReach;
        _touchShape.Height = height + TouchReach * 2f;
        var query = _touchQuery ??= new PhysicsShapeQueryParameters3D();
        query.Shape = _touchShape;
        query.CollideWithBodies = true;
        query.CollideWithAreas = false;
        query.CollisionMask = CollisionBit;
        var exclude = _touchExclude ??= new global::Godot.Collections.Array<Rid>();
        exclude.Clear();
        if (self.IsValid)
            exclude.Add(self);
        query.Exclude = exclude;
        query.Transform = pose;
        var hits = _touchHits ??= new PhysicsIntersectShapeResult3D { MaxIntersections = 16 };
        space.IntersectShapeInto(query, hits);
        int count = hits.GetIntersectionCount();
        for (int i = 0; i < count; i++)
        {
            var rid = hits.GetColliderRid(i);
            if (_standInBodies.Contains(rid) || !_slotsByBody.TryGetValue(rid, out var slot) || !InThisWorld(slot))
                continue;
            slot.GetComponent<RigidBody>()?.Touched(user);
        }
    }
}
