// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Runtime.CompilerServices;
using Lumora.Core.Components.Meshes;
using Lumora.Core.Math;
using Lumora.Core.Physics;
using Lumora.Simulation.Particles.Collision;

namespace Lumora.Core.Components;

// double-buffer collider snapshots so particle workers can read while the next world frame fills
// preserve physics-hook shape scale and offset conventions - xlinka
internal sealed class ParticleColliderSnapshot
{
    private static readonly ConditionalWeakTable<World, ParticleColliderSnapshot> Snapshots = new();

    // scale under this on an axis flattens the shape onto it, two such axes leave nothing to hit
    private const float FlatScale = 1e-6f;

    private sealed class HullEntry
    {
        public int Version = -1;
        public int Count = -1;
        public float3 First;
        public ParticleConvexShape? Shape;
    }

    private static readonly ConditionalWeakTable<ConvexHullCollider, HullEntry> Hulls = new();

    private readonly World _world;
    private readonly ParticleColliderSet[] _sets = { new(), new() };
    private readonly List<Collider> _colliders = new();
    private readonly List<float3> _hullPoints = new();
    private int _current;
    private ulong _frame;
    private bool _filled;

    // what the last fill cost the world thread
    public long FillTicks { get; private set; }

    private ParticleColliderSnapshot(World world) => _world = world;

    public static ParticleColliderSnapshot For(World world) => Snapshots.GetValue(world, static w => new ParticleColliderSnapshot(w));

    // this frame's set, filled on the first ask of the frame. world thread
    public ParticleColliderSet Take()
    {
        ulong frame = _world.Time.UpdateIndex;
        if (_filled && frame == _frame)
            return _sets[_current];
        long start = Stopwatch.GetTimestamp();
        var previous = _filled ? _sets[_current] : null;
        _current ^= 1;
        var set = _sets[_current];
        Fill(set, previous);
        _frame = frame;
        _filled = true;
        FillTicks = Stopwatch.GetTimestamp() - start;
        return set;
    }

    private void Fill(ParticleColliderSet set, ParticleColliderSet? previous)
    {
        _world.CopyCollidersTo(_colliders);
        set.Begin(_world.Time.TotalTime);
        for (int i = 0; i < _colliders.Count; i++)
            Add(set, _colliders[i]);
        set.End(previous);
        // nothing held past the fill, a destroyed collider mustnt wait a frame to be let go
        _colliders.Clear();
    }

    private bool Add(ParticleColliderSet set, Collider collider)
    {
        if (collider.IsDestroyed || !collider.Enabled.Value || collider.IgnoreRaycasts.Value)
            return false;
        var slot = collider.Slot;
        if (slot == null || slot.IsDestroyed || !slot.IsActive)
            return false;
        var type = collider.Type.Value;
        if (type == ColliderType.CharacterController)
            return AddCharacter(set, collider);
        bool trigger = type == ColliderType.Trigger;

        var position = slot.GlobalPosition;
        var rotation = slot.GlobalRotation.Normalized;
        var scale = slot.GlobalScale;
        var offset = collider.Offset.Value;
        var absolute = new float3(MathF.Abs(scale.x), MathF.Abs(scale.y), MathF.Abs(scale.z));

        switch (collider)
        {
            case BoxCollider box:
            {
                var size = box.Size.Value;
                var half = new float3(
                    MathF.Max(MathF.Abs(size.x) * absolute.x, 1e-4f),
                    MathF.Max(MathF.Abs(size.y) * absolute.y, 1e-4f),
                    MathF.Max(MathF.Abs(size.z) * absolute.z, 1e-4f)) * 0.5f;
                return set.AddBox(collider, position, rotation, offset * scale, half, trigger);
            }
            case SphereCollider sphere:
            {
                float radius = MathF.Max(1e-4f, MathF.Abs(sphere.Radius.Value) * MathF.Max(absolute.x, MathF.Max(absolute.y, absolute.z)));
                return set.AddSphere(collider, position + rotation * (offset * scale), radius, trigger);
            }
            case CapsuleCollider capsule:
            {
                float radius = MathF.Max(1e-4f, MathF.Abs(capsule.Radius.Value) * MathF.Max(absolute.x, absolute.z));
                float height = MathF.Max(2f * radius, MathF.Abs(capsule.Height.Value) * absolute.y);
                return set.AddCapsule(collider, position, rotation, offset * scale, radius, height * 0.5f - radius, trigger);
            }
            case CylinderCollider cylinder:
            {
                float radius = MathF.Max(1e-4f, MathF.Abs(cylinder.Radius.Value) * MathF.Max(absolute.x, absolute.z));
                float height = MathF.Max(1e-4f, MathF.Abs(cylinder.Height.Value) * absolute.y);
                return set.AddCylinder(collider, position, rotation, offset * scale, radius, height * 0.5f, trigger);
            }
            case ConeCollider cone:
            {
                if (!Scaled(ref scale))
                    return false;
                float height = cone.Height.Value;
                // a negative height puts the point at the bottom, same cone with its own y turned over
                if (height < 0f)
                {
                    scale = new float3(scale.x, -scale.y, scale.z);
                    offset = new float3(offset.x, -offset.y, offset.z);
                }
                return set.AddCone(collider, position, rotation, scale, offset, MathF.Abs(cone.Radius.Value), MathF.Abs(height) * 0.5f, trigger);
            }
            case TriangleCollider triangle:
            {
                // a body that simulates carries no lone triangle
                if (IsCarried(collider, slot) || !Scaled(ref scale))
                    return false;
                return set.AddTriangle(collider, position, rotation, scale, offset, triangle.A.Value, triangle.B.Value, triangle.C.Value, trigger);
            }
            case MeshCollider mesh:
            {
                var data = ConvexHullPointSource.GetMesh(mesh.Mesh.Target);
                if (data == null || data.VertexCount == 0 || !Scaled(ref scale))
                    return false;
                var shapes = ParticleMeshShapes.Of(data);
                // a simulated body only carries convex shapes, so there a mesh is its hull
                if (mesh.Convex.Value || IsCarried(collider, slot))
                {
                    var hull = shapes.Hull(data);
                    return hull != null && set.AddConvex(collider, position, rotation, scale, offset, hull, trigger);
                }
                var tree = shapes.Tree(data);
                return tree != null && set.AddMesh(collider, position, rotation, scale, offset, tree, trigger);
            }
            case ConvexHullCollider hullCollider:
            {
                if (!Scaled(ref scale))
                    return false;
                var hull = HullOf(hullCollider);
                return hull != null && set.AddConvex(collider, position, rotation, scale, offset, hull, trigger);
            }
            default:
                return false;
        }
    }

    // a walking users capsule where its body stands, under the head on the roots ground plane, turned to its standing
    // up, sized by the roots scale and lowered for a crouch like the body itself
    // the lean a push gives the body isnt seen here
    private static bool AddCharacter(ParticleColliderSet set, Collider collider)
    {
        // the body is the controller's, built from the character colliders on its slot, owner found or not
        var controller = collider.ColliderOwner as CharacterController ?? collider.Slot.GetComponent<CharacterController>();
        if (controller == null || controller.IsDestroyed || !controller.Enabled.Value)
            return false;
        var root = collider.Slot;
        float scale = MathF.Abs(root.GlobalScale.y);
        scale = float.IsFinite(scale) ? System.Math.Clamp(scale, 0.01f, 100f) : 1f;
        var position = root.GlobalPosition;
        var head = controller.HeadReference.Target;
        if (head != null && !head.IsDestroyed)
        {
            var local = root.GlobalPointToLocal(head.GlobalPosition);
            position = root.LocalPointToGlobal(new float3(local.x, 0f, local.z));
        }
        var rotation = controller.Stand.Normalized;
        var offset = collider.Offset.Value;
        switch (collider)
        {
            case CapsuleCollider capsule:
            {
                float standing = MathF.Max(controller.StandingHeight, 0.01f);
                float target = controller.IsCrouching ? controller.CrouchHeight : controller.StandingHeight;
                float share = System.Math.Clamp(target / standing, 0.05f, 1f);
                float full = MathF.Max(capsule.Height.Value, 0.01f);
                float height = full * share;
                float radius = MathF.Min(MathF.Max(capsule.Radius.Value, 0.001f), height * 0.5f);
                var centre = new float3(offset.x, offset.y - (full - height) * 0.5f, offset.z) * scale;
                return set.AddCapsule(collider, position, rotation, centre, radius * scale, (height * 0.5f - radius) * scale, false);
            }
            case BoxCollider box:
            {
                var size = box.Size.Value * scale;
                var half = new float3(MathF.Max(MathF.Abs(size.x), 1e-4f), MathF.Max(MathF.Abs(size.y), 1e-4f), MathF.Max(MathF.Abs(size.z), 1e-4f)) * 0.5f;
                return set.AddBox(collider, position, rotation, offset * scale, half, false);
            }
            case SphereCollider sphere:
                return set.AddSphere(collider, position + rotation * (offset * scale), MathF.Max(1e-4f, MathF.Abs(sphere.Radius.Value) * scale), false);
            default:
                return false;
        }
    }

    // solid shapes on a slot with a rigid body ride that body
    private static bool IsCarried(Collider collider, Slot slot)
        => collider.IsSolid && (collider.Body != null || slot.GetComponent<RigidBody>() is { IsDestroyed: false });

    // keeps the sign, lifts a zero axis off zero so the frame can be inverted. false when two axes are flat, thats a line
    private static bool Scaled(ref float3 scale)
    {
        int flat = 0;
        if (MathF.Abs(scale.x) < FlatScale) { scale.x = scale.x < 0f ? -FlatScale : FlatScale; flat++; }
        if (MathF.Abs(scale.y) < FlatScale) { scale.y = scale.y < 0f ? -FlatScale : FlatScale; flat++; }
        if (MathF.Abs(scale.z) < FlatScale) { scale.z = scale.z < 0f ? -FlatScale : FlatScale; flat++; }
        return flat < 2 && float.IsFinite(scale.x + scale.y + scale.z);
    }

    private ParticleConvexShape? HullOf(ConvexHullCollider collider)
    {
        var points = collider.GetHullPoints();
        if (points.Count < 4)
            return null;
        var entry = Hulls.GetValue(collider, static _ => new HullEntry());
        if (entry.Version == collider.HullVersion && entry.Count == points.Count && entry.First == points[0])
            return entry.Shape;
        _hullPoints.Clear();
        for (int i = 0; i < points.Count; i++)
            _hullPoints.Add(points[i]);
        entry.Shape = ParticleConvexShape.FromPoints(_hullPoints);
        entry.Version = collider.HullVersion;
        entry.Count = points.Count;
        entry.First = points[0];
        return entry.Shape;
    }
}
