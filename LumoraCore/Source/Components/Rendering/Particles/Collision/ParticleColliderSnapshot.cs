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

    private ParticleColliderSnapshot(World world)
    {
        _world = world;
        _slotChanged = MarkSlot;
        _slotComponents = (slot, _) => MarkSlot(slot);
    }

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

    // a collider whose inputs all read the same reuses its last entry, only what changed or moved gets redone
    // a world of thousands of still colliders was rebuilding every one of them every bloody frame - xlinka
    private struct Seen
    {
        public Collider? Collider;
        public int Entry;
        public bool Enabled, Ignore, Active, Carried;
        public ColliderType Type;
        public float3 Position, Scale, Offset, A, B, C;
        public floatQ Rotation;
        public object? Shape;
        public int Version;
        // not part of the entry, what the change watch compares
        public int Applied;
        public RigidBody? Body;
    }

    private Seen[] _seen = Array.Empty<Seen>();
    private int _seenCount;
    // the set the seen entries point into
    private ParticleColliderSet? _seenIn;

    // a collider is read again only when its own fields or mesh changed (a change waiting for its pass, or
    // ApplyRequests, which counts both), its body changed, or its slot moved, turned on or off, or gained or lost a
    // component. reading all of them every frame was 0.3 ms of the world frame in a big static world. the watch lists
    // are world thread only, the dirty slots take a lock as a loader thread can add components - xlinka
    private readonly object _watchGate = new();
    private HashSet<Slot> _dirtySlots = new();
    private HashSet<Slot> _readingSlots = new();
    private readonly Dictionary<Collider, Slot> _watched = new();
    private readonly Dictionary<Slot, int> _watchedSlots = new();
    private readonly HashSet<Collider> _present = new();
    private readonly List<Collider> _gone = new();
    private readonly Action<Slot> _slotChanged;
    private readonly Action<Slot, Component> _slotComponents;

    private void MarkSlot(Slot slot)
    {
        lock (_watchGate)
            _dirtySlots.Add(slot);
    }

    private void Watch(Collider collider)
    {
        var slot = collider.Slot;
        if (slot == null || _watched.ContainsKey(collider))
            return;
        _watched[collider] = slot;
        _watchedSlots.TryGetValue(slot, out int colliders);
        _watchedSlots[slot] = colliders + 1;
        if (colliders > 0)
            return;
        slot.WorldTransformChanged += _slotChanged;
        slot.ActiveChanged += _slotChanged;
        slot.OnComponentAdded += _slotComponents;
        slot.OnComponentRemoved += _slotComponents;
    }

    private void Unwatch(Collider collider)
    {
        if (!_watched.Remove(collider, out var slot))
            return;
        _watchedSlots.TryGetValue(slot, out int colliders);
        if (colliders > 1)
        {
            _watchedSlots[slot] = colliders - 1;
            return;
        }
        _watchedSlots.Remove(slot);
        slot.WorldTransformChanged -= _slotChanged;
        slot.ActiveChanged -= _slotChanged;
        slot.OnComponentAdded -= _slotComponents;
        slot.OnComponentRemoved -= _slotComponents;
    }

    private bool NeedsRead(Collider collider, in Seen seen)
    {
        if (seen.Type == ColliderType.CharacterOnly || collider.IsDestroyed || collider.IsChangeDirty
            || collider.ApplyRequests != seen.Applied || !ReferenceEquals(collider.Body, seen.Body))
            return true;
        var slot = collider.Slot;
        if (slot == null || slot.IsDestroyed || _readingSlots.Contains(slot))
            return true;
        // a tree or hull a worker is still building lands on a later read
        return collider is MeshCollider && seen.Active && seen.Enabled && !seen.Ignore && (seen.Shape == null || ParticleMeshShapes.Building > 0);
    }

    private void Fill(ParticleColliderSet set, ParticleColliderSet? previous)
    {
        _world.CopyCollidersTo(_colliders);
        set.Begin(_world.Time.TotalTime);
        lock (_watchGate)
            (_readingSlots, _dirtySlots) = (_dirtySlots, _readingSlots);
        _world.UpdateManager?.CopyPendingMovedSlots(_readingSlots);
        int count = _colliders.Count;
        bool reuse = previous != null && ReferenceEquals(_seenIn, previous) && _seenCount == count;
        bool membership = !reuse;
        if (_seen.Length < count)
            System.Array.Resize(ref _seen, System.Math.Max(count, _seen.Length * 2));
        for (int i = 0; i < count; i++)
        {
            var collider = _colliders[i];
            ref var seen = ref _seen[i];
            bool known = reuse && ReferenceEquals(seen.Collider, collider);
            if (known && !NeedsRead(collider, in seen))
            {
                seen.Entry = seen.Entry >= 0 ? set.AddSame(previous!, seen.Entry) : -1;
                continue;
            }
            if (!known)
            {
                membership = true;
                Watch(collider);
            }
            var now = Read(collider);
            if (known && now.Type != ColliderType.CharacterOnly && Same(in seen, in now))
            {
                seen.Entry = seen.Entry >= 0 ? set.AddSame(previous!, seen.Entry) : -1;
                seen.Applied = now.Applied;
                seen.Body = now.Body;
                continue;
            }
            int before = set.Count;
            bool added = Add(set, collider);
            now.Entry = added && set.Count > before ? before : -1;
            seen = now;
        }
        if (_seenCount > count)
            System.Array.Clear(_seen, count, _seenCount - count);
        _seenCount = count;
        _seenIn = set;
        _readingSlots.Clear();
        if (membership)
            ForgetGone(count);
        set.End(previous);
        // nothing held past the fill, a destroyed collider mustnt wait a frame to be let go
        _colliders.Clear();
    }

    // colliders the world no longer has stop being watched
    private void ForgetGone(int count)
    {
        _present.Clear();
        for (int i = 0; i < count; i++)
            _present.Add(_colliders[i]);
        _gone.Clear();
        foreach (var watched in _watched.Keys)
        {
            if (!_present.Contains(watched))
                _gone.Add(watched);
        }
        foreach (var collider in _gone)
            Unwatch(collider);
        _gone.Clear();
        _present.Clear();
    }

    // everything Add reads off the collider, its slot and its shape
    private static Seen Read(Collider collider)
    {
        var seen = new Seen { Collider = collider, Entry = -1, Applied = collider.ApplyRequests, Body = collider.Body };
        if (collider.IsDestroyed)
            return seen;
        seen.Enabled = collider.Enabled.Value;
        seen.Ignore = collider.SkipRaycasts.Value;
        seen.Type = collider.Type.Value;
        seen.Offset = collider.Offset.Value;
        var slot = collider.Slot;
        seen.Active = slot != null && !slot.IsDestroyed && slot.IsActive;
        if (!seen.Active || !seen.Enabled || seen.Ignore)
            return seen;
        seen.Position = slot!.GlobalPosition;
        seen.Rotation = slot.GlobalRotation;
        seen.Scale = slot.GlobalScale;
        switch (collider)
        {
            case BoxCollider box:
                seen.A = box.Size.Value;
                break;
            case SphereCollider sphere:
                seen.A = new float3(sphere.Radius.Value, 0f, 0f);
                break;
            case CapsuleCollider capsule:
                seen.A = new float3(capsule.Radius.Value, capsule.Height.Value, 0f);
                break;
            case CylinderCollider cylinder:
                seen.A = new float3(cylinder.Radius.Value, cylinder.Height.Value, 0f);
                break;
            case ConeCollider cone:
                seen.A = new float3(cone.Radius.Value, cone.Height.Value, 0f);
                break;
            case TriangleCollider triangle:
                seen.A = triangle.A.Value;
                seen.B = triangle.B.Value;
                seen.C = triangle.C.Value;
                seen.Carried = IsCarried(collider, slot);
                break;
            case MeshCollider mesh:
                {
                    // the tree or hull itself, a big one builds on the pool and a changed mesh gets a new one, both land here
                    var data = ConvexHullPointSource.GetMesh(mesh.Mesh.Target);
                    seen.Carried = mesh.Convex.Value || IsCarried(collider, slot);
                    seen.Version = data?.VertexCount ?? -1;
                    if (data != null && data.VertexCount > 0)
                    {
                        var shapes = ParticleMeshShapes.Of(data);
                        seen.Shape = seen.Carried ? shapes.Hull(data) : shapes.Tree(data);
                    }
                    break;
                }
            case ConvexHullCollider hull:
                {
                    var points = hull.GetHullPoints();
                    seen.Version = hull.HullVersion;
                    seen.A = new float3(points.Count, 0f, 0f);
                    seen.B = points.Count > 0 ? points[0] : float3.Zero;
                    break;
                }
        }
        return seen;
    }

    // equal as stored, a NaN that stays a NaN counts as unchanged since it made the same entry
    private static bool Same(in Seen a, in Seen b)
        => a.Enabled == b.Enabled && a.Ignore == b.Ignore && a.Active == b.Active && a.Carried == b.Carried && a.Type == b.Type
           && a.Version == b.Version && ReferenceEquals(a.Shape, b.Shape)
           && Bits(a.Position, b.Position) && Bits(a.Scale, b.Scale) && Bits(a.Offset, b.Offset)
           && Bits(a.A, b.A) && Bits(a.B, b.B) && Bits(a.C, b.C)
           && a.Rotation.x.Equals(b.Rotation.x) && a.Rotation.y.Equals(b.Rotation.y) && a.Rotation.z.Equals(b.Rotation.z)
           && a.Rotation.w.Equals(b.Rotation.w);

    private static bool Bits(in float3 a, in float3 b) => a.x.Equals(b.x) && a.y.Equals(b.y) && a.z.Equals(b.z);

    private bool Add(ParticleColliderSet set, Collider collider)
    {
        if (collider.IsDestroyed || !collider.Enabled.Value || collider.SkipRaycasts.Value)
            return false;
        var slot = collider.Slot;
        if (slot == null || slot.IsDestroyed || !slot.IsActive)
            return false;
        var type = collider.Type.Value;
        if (type == ColliderType.CharacterOnly)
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

    // capsule under the head on the roots ground plane, sized by root scale and lowered for a crouch like the body
    // the lean a push gives the body isnt in here - xlinka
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
        var head = controller.HeadSlot.Target;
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
