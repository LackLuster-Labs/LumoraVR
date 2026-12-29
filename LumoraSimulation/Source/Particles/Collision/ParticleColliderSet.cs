// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using Lumora.Core.Math;

namespace Lumora.Simulation.Particles.Collision;

public enum ParticleColliderKind : byte
{
    Box,
    Sphere,
    Capsule,
    Cylinder,
    Cone,
    Triangle,
    Mesh,
    Convex,
}

// affine map as three columns and a translation
public struct ParticleAffine
{
    public float3 C0;
    public float3 C1;
    public float3 C2;
    public float3 T;

    public static ParticleAffine From(in float3 position, in floatQ rotation, in float3 scale, in float3 offset)
    {
        var q = rotation;
        var x = q * float3.Right;
        var y = q * float3.Up;
        var z = q * float3.Forward;
        return new ParticleAffine
        {
            C0 = x * scale.x,
            C1 = y * scale.y,
            C2 = z * scale.z,
            T = position + x * (scale.x * offset.x) + y * (scale.y * offset.y) + z * (scale.z * offset.z),
        };
    }

    public readonly float3 Point(in float3 p)
        => new(C0.x * p.x + C1.x * p.y + C2.x * p.z + T.x,
            C0.y * p.x + C1.y * p.y + C2.y * p.z + T.y,
            C0.z * p.x + C1.z * p.y + C2.z * p.z + T.z);

    public readonly float3 Vector(in float3 v)
        => new(C0.x * v.x + C1.x * v.y + C2.x * v.z,
            C0.y * v.x + C1.y * v.y + C2.y * v.z,
            C0.z * v.x + C1.z * v.y + C2.z * v.z);

    // a normal goes back through the transpose of the inverse map
    public readonly float3 TransposeVector(in float3 n)
        => new(C0.x * n.x + C0.y * n.y + C0.z * n.z,
            C1.x * n.x + C1.y * n.y + C1.z * n.z,
            C2.x * n.x + C2.y * n.y + C2.z * n.z);

    public readonly bool TryInverse(out ParticleAffine inverse)
    {
        float a = C0.x, b = C1.x, c = C2.x;
        float d = C0.y, e = C1.y, f = C2.y;
        float g = C0.z, h = C1.z, i = C2.z;
        float co0 = e * i - f * h;
        float co1 = f * g - d * i;
        float co2 = d * h - e * g;
        float det = a * co0 + b * co1 + c * co2;
        inverse = default;
        if (!(MathF.Abs(det) > 1e-18f) || !float.IsFinite(det))
            return false;
        float k = 1f / det;
        // rows of the inverse are the cofactor columns
        inverse.C0 = new float3(co0 * k, co1 * k, co2 * k);
        inverse.C1 = new float3((c * h - b * i) * k, (a * i - c * g) * k, (b * g - a * h) * k);
        inverse.C2 = new float3((b * f - c * e) * k, (c * d - a * f) * k, (a * e - b * d) * k);
        inverse.T = -inverse.Vector(T);
        return true;
    }

    public readonly bool SameAs(in ParticleAffine other)
        => C0 == other.C0 && C1 == other.C1 && C2 == other.C2 && T == other.T;
}

// double-buffered, filled on the world thread and read immutably from the stepping threads. moved colliders sweep
// between previous and current poses in their own frame so moving surfaces push particles and pass on velocity - xlinka
public sealed class ParticleColliderSet
{
    // past these a pose change is a teleport like a respawn or a drop from the inventory, not a sweep
    public const float MaxSweepDistance = 2f;
    private const float MaxSweepCos = 0.866f;

    // fills further apart than this count a mover as still, a stall or a world back from the background
    private const double MaxSweepSeconds = 0.25;

    // rebuild the tree after this many refits even with nothing added or removed, movers loosen it. a rebuild of 2000
    // colliders is about a millisecond, a refit a twentieth of that - xlinka
    private const int MaxRefits = 120;

    // metres, a probe starting no deeper than this inside a solid starts on its nearest face. covers bounces, float
    // error and colliders rising into resting ones, deeper is born inside and leaves unhit like a physics cast - xlinka
    public const float Skin = 1e-3f;

    private struct Entry
    {
        public ParticleAffine ToLocal;
        public ParticleAffine ToLocalBefore;
        public ParticleAffine ToWorld;
        public ParticleAffine Velocity;
        public float3 Extents;
        public float3 A, B, C;
        public float SkinLocal;
        public object? Shape;
        public floatQ Rotation;
        public ParticleColliderKind Kind;
        public bool Trigger;
        public bool Moving;
    }

    private Entry[] _entries = Array.Empty<Entry>();
    private object?[] _owners = Array.Empty<object?>();
    private float3[] _mins = Array.Empty<float3>();
    private float3[] _maxs = Array.Empty<float3>();
    // each entry's own box before a mover's sweep widened it, what AddSame carries over
    private float3[] _tightMins = Array.Empty<float3>();
    private float3[] _tightMaxs = Array.Empty<float3>();
    private int _count;
    private int _filled;
    private double _time;
    private int _refits;
    // entries made fresh this fill, not taken whole from the last set by AddSame
    private int _fresh;
    private readonly ParticleBoundsTree _tree = new();

    public int Count => _count;

    public int MovingCount { get; private set; }

    // bumped when the colliders differ from the previous set's, or their order does
    public int Generation { get; private set; }

    public object? OwnerOf(int index) => (uint)index < (uint)_count ? _owners[index] : null;

    // FILLING, world thread

    public void Begin(double time)
    {
        _filled = _count;
        _count = 0;
        _fresh = 0;
        _time = time;
        MovingCount = 0;
    }

    // frame = position and rotation, box centred at centre in the turned frame, half sizes half
    public bool AddBox(object? owner, in float3 position, in floatQ rotation, in float3 centre, in float3 half, bool trigger)
        => Add(ParticleColliderKind.Box, owner, ParticleAffine.From(position, rotation, float3.One, centre), rotation, half, -half, half, null, trigger);

    public bool AddSphere(object? owner, in float3 centre, float radius, bool trigger)
    {
        var r = new float3(radius);
        return Add(ParticleColliderKind.Sphere, owner, ParticleAffine.From(centre, floatQ.Identity, float3.One, float3.Zero), floatQ.Identity, r, -r, r, null, trigger);
    }

    // upright along the turned frames y, halfSegment is the straight part, caps added on top
    public bool AddCapsule(object? owner, in float3 position, in floatQ rotation, in float3 centre, float radius, float halfSegment, bool trigger)
    {
        var reach = new float3(radius, halfSegment + radius, radius);
        return Add(ParticleColliderKind.Capsule, owner, ParticleAffine.From(position, rotation, float3.One, centre), rotation,
            new float3(radius, halfSegment, 0f), -reach, reach, null, trigger);
    }

    public bool AddCylinder(object? owner, in float3 position, in floatQ rotation, in float3 centre, float radius, float halfHeight, bool trigger)
    {
        var reach = new float3(radius, halfHeight, radius);
        return Add(ParticleColliderKind.Cylinder, owner, ParticleAffine.From(position, rotation, float3.One, centre), rotation,
            new float3(radius, halfHeight, 0f), -reach, reach, null, trigger);
    }

    // in the frames own scaled space, offset first then scale, turn and place. base at -halfHeight, point at +halfHeight
    public bool AddCone(object? owner, in float3 position, in floatQ rotation, in float3 scale, in float3 offset, float radius, float halfHeight, bool trigger)
    {
        var reach = new float3(radius, halfHeight, radius);
        return Add(ParticleColliderKind.Cone, owner, ParticleAffine.From(position, rotation, scale, offset), rotation,
            new float3(radius, halfHeight, 0f), -reach, reach, null, trigger);
    }

    public bool AddTriangle(object? owner, in float3 position, in floatQ rotation, in float3 scale, in float3 offset, in float3 a, in float3 b, in float3 c, bool trigger)
    {
        var min = ParticleBoundsTree.Min(a, ParticleBoundsTree.Min(b, c));
        var max = ParticleBoundsTree.Max(a, ParticleBoundsTree.Max(b, c));
        if (!Add(ParticleColliderKind.Triangle, owner, ParticleAffine.From(position, rotation, scale, offset), rotation, float3.Zero, min, max, null, trigger))
            return false;
        ref var entry = ref _entries[_count - 1];
        entry.A = a;
        entry.B = b;
        entry.C = c;
        return true;
    }

    public bool AddMesh(object? owner, in float3 position, in floatQ rotation, in float3 scale, in float3 offset, ParticleTriangleTree tree, bool trigger)
        => Add(ParticleColliderKind.Mesh, owner, ParticleAffine.From(position, rotation, scale, offset), rotation, float3.Zero, tree.Min, tree.Max, tree, trigger);

    public bool AddConvex(object? owner, in float3 position, in floatQ rotation, in float3 scale, in float3 offset, ParticleConvexShape hull, bool trigger)
        => Add(ParticleColliderKind.Convex, owner, ParticleAffine.From(position, rotation, scale, offset), rotation, float3.Zero, hull.Min, hull.Max, hull, trigger);

    private bool Add(ParticleColliderKind kind, object? owner, in ParticleAffine toWorld, in floatQ rotation, in float3 extents,
        in float3 localMin, in float3 localMax, object? shape, bool trigger)
    {
        if (!toWorld.TryInverse(out var toLocal))
            return false;
        // the world box round the local one, centre through the map, half size through its absolute value
        var centre = toWorld.Point((localMin + localMax) * 0.5f);
        var e = (localMax - localMin) * 0.5f;
        var reach = new float3(
            MathF.Abs(toWorld.C0.x) * e.x + MathF.Abs(toWorld.C1.x) * e.y + MathF.Abs(toWorld.C2.x) * e.z,
            MathF.Abs(toWorld.C0.y) * e.x + MathF.Abs(toWorld.C1.y) * e.y + MathF.Abs(toWorld.C2.y) * e.z,
            MathF.Abs(toWorld.C0.z) * e.x + MathF.Abs(toWorld.C1.z) * e.y + MathF.Abs(toWorld.C2.z) * e.z);
        if (!float.IsFinite(centre.x + centre.y + centre.z + reach.x + reach.y + reach.z))
            return false;

        if (_count == _entries.Length)
        {
            int size = System.Math.Max(16, _entries.Length * 2);
            Array.Resize(ref _entries, size);
            Array.Resize(ref _owners, size);
            Array.Resize(ref _mins, size);
            Array.Resize(ref _maxs, size);
            Array.Resize(ref _tightMins, size);
            Array.Resize(ref _tightMaxs, size);
        }
        int index = _count++;
        _fresh++;
        ref var entry = ref _entries[index];
        entry.ToLocal = toLocal;
        entry.ToLocalBefore = toLocal;
        entry.ToWorld = toWorld;
        entry.Velocity = default;
        entry.Extents = extents;
        entry.A = entry.B = entry.C = float3.Zero;
        // a stretched shape's local frame is in its own units, so the skin goes through its largest stretch
        float stretch = MathF.Max(toWorld.C0.Length, MathF.Max(toWorld.C1.Length, toWorld.C2.Length));
        entry.SkinLocal = stretch > 0f ? Skin / stretch : 0f;
        entry.Shape = shape;
        entry.Rotation = rotation;
        entry.Kind = kind;
        entry.Trigger = trigger;
        entry.Moving = false;
        _owners[index] = owner;
        _mins[index] = _tightMins[index] = centre - reach;
        _maxs[index] = _tightMaxs[index] = centre + reach;
        return true;
    }

    // copies previous's entry for an owner whose inputs all match, same as adding it again without the work - xlinka
    public int AddSame(ParticleColliderSet previous, int index)
    {
        if (_count == _entries.Length)
        {
            int size = System.Math.Max(16, _entries.Length * 2);
            Array.Resize(ref _entries, size);
            Array.Resize(ref _owners, size);
            Array.Resize(ref _mins, size);
            Array.Resize(ref _maxs, size);
            Array.Resize(ref _tightMins, size);
            Array.Resize(ref _tightMaxs, size);
        }
        int at = _count++;
        ref var entry = ref _entries[at];
        entry = previous._entries[index];
        entry.ToLocalBefore = entry.ToLocal;
        entry.Velocity = default;
        entry.Moving = false;
        _owners[at] = previous._owners[index];
        _mins[at] = _tightMins[at] = previous._tightMins[index];
        _maxs[at] = _tightMaxs[at] = previous._tightMaxs[index];
        return at;
    }

    // previous = last frames set, for sweeping movers and reusing its tree when nothing was added or removed
    public void End(ParticleColliderSet? previous)
    {
        if (_filled > _count)
        {
            Array.Clear(_owners, _count, _filled - _count);
            Array.Clear(_entries, _count, _filled - _count);
        }
        bool same = previous != null && previous._count == _count;
        if (same)
        {
            var theirs = previous!._owners;
            for (int i = 0; i < _count; i++)
            {
                if (!ReferenceEquals(theirs[i], _owners[i]) || _owners[i] == null)
                {
                    same = false;
                    break;
                }
            }
        }
        Generation = same ? previous!.Generation : (previous?.Generation ?? Generation) + 1;

        // every entry taken whole from the last set has nothing to sweep and nothing to loosen the tree with
        if (same && _fresh > 0)
            MarkMovers(previous!);

        bool rebuild = !(same && previous!._refits < MaxRefits && previous._tree.ItemCount == _count && _count > 0);
        if (rebuild)
        {
            _tree.Build(_mins, _maxs, _count, 2);
            _refits = 0;
        }
        else
        {
            var from = previous!._tree;
            if (_tree.Nodes.Length < from.NodeCount)
                _tree.Nodes = new ParticleBoundsNode[from.Nodes.Length];
            if (_tree.Order.Length < from.ItemCount)
                _tree.Order = new int[from.Order.Length];
            Array.Copy(from.Nodes, _tree.Nodes, from.NodeCount);
            Array.Copy(from.Order, _tree.Order, from.ItemCount);
            _tree.NodeCount = from.NodeCount;
            _tree.ItemCount = from.ItemCount;
            // a mover last fill widened its box in the tree, it narrows again here like a fresh fill would
            if (_fresh > 0 || previous.MovingCount > 0)
            {
                _tree.Refit(_mins, _maxs);
                _refits = previous._refits + 1;
            }
            else
            {
                _refits = previous._refits;
            }
        }
    }

    private void MarkMovers(ParticleColliderSet previous)
    {
        double seconds = _time - previous._time;
        if (!(seconds > 0.0) || seconds > MaxSweepSeconds)
            return;
        float rate = (float)(1.0 / seconds);
        var before = previous._entries;
        for (int i = 0; i < _count; i++)
        {
            ref var entry = ref _entries[i];
            ref readonly var last = ref before[i];
            if (last.Kind != entry.Kind || entry.ToWorld.SameAs(last.ToWorld))
                continue;
            var jump = entry.ToWorld.T - last.ToWorld.T;
            if (jump.LengthSquared > MaxSweepDistance * MaxSweepDistance)
                continue;
            float cos = MathF.Abs(entry.Rotation.x * last.Rotation.x + entry.Rotation.y * last.Rotation.y
                + entry.Rotation.z * last.Rotation.z + entry.Rotation.w * last.Rotation.w);
            // |dot| of unit quaternions is the cosine of half the turn so 0.866 is 60 degrees
            if (cos < MaxSweepCos)
                continue;
            entry.Moving = true;
            entry.ToLocalBefore = last.ToLocal;
            entry.Velocity = new ParticleAffine
            {
                C0 = (entry.ToWorld.C0 - last.ToWorld.C0) * rate,
                C1 = (entry.ToWorld.C1 - last.ToWorld.C1) * rate,
                C2 = (entry.ToWorld.C2 - last.ToWorld.C2) * rate,
                T = (entry.ToWorld.T - last.ToWorld.T) * rate,
            };
            // both poses, and some room for the arc a turn sweeps between them
            var lo = ParticleBoundsTree.Min(_mins[i], previous._mins[i]);
            var hi = ParticleBoundsTree.Max(_maxs[i], previous._maxs[i]);
            var size = hi - lo;
            float pad = 0.15f * MathF.Max(size.x, MathF.Max(size.y, size.z)) + 1e-3f;
            _mins[i] = lo - new float3(pad);
            _maxs[i] = hi + new float3(pad);
            MovingCount++;
        }
    }

    // CASTING, any thread

    // world space, direction unit length. excluded = one byte per collider, nonzero skips it, null skips none
    public bool Raycast(in float3 origin, in float3 direction, float maxDistance, bool hitTriggers, byte[]? excluded, out ParticleRayHit hit)
    {
        hit = ParticleRayHit.NoHit;
        if (_count == 0 || !(maxDistance > 0f))
            return false;
        var nodes = _tree.Nodes;
        var order = _tree.Order;
        var inverse = ParticleBoundsTree.Inverse(direction);
        float rootT = ParticleBoundsTree.Enter(origin, inverse, nodes[0].Min, nodes[0].Max, maxDistance);
        if (rootT < 0f)
            return false;

        Span<int> stack = stackalloc int[128];
        Span<float> near = stackalloc float[128];
        stack[0] = 0;
        near[0] = rootT;
        int top = 1;
        float best = maxDistance;
        int found = -1;
        float3 foundNormal = float3.Up;
        float3 foundLocal = float3.Zero;
        bool foundPushed = false;
        var entries = _entries;
        var mins = _mins;
        var maxs = _maxs;
        var end = origin + direction * maxDistance;

        while (top > 0)
        {
            top--;
            if (near[top] > best)
                continue;
            ref var node = ref nodes[stack[top]];
            if (node.Count > 0)
            {
                int last = node.Index + node.Count;
                for (int s = node.Index; s < last; s++)
                {
                    int i = order[s];
                    ref readonly var entry = ref entries[i];
                    if (entry.Trigger && !hitTriggers)
                        continue;
                    if (excluded != null && i < excluded.Length && excluded[i] != 0)
                        continue;
                    if (node.Count > 1 && ParticleBoundsTree.Enter(origin, inverse, mins[i], maxs[i], best) < 0f)
                        continue;
                    float3 o, d;
                    if (entry.Moving)
                    {
                        o = entry.ToLocalBefore.Point(origin);
                        d = (entry.ToLocal.Point(end) - o) * (1f / maxDistance);
                    }
                    else
                    {
                        o = entry.ToLocal.Point(origin);
                        d = entry.ToLocal.Vector(direction);
                    }
                    if (TestEntry(in entry, o, d, best, out float t, out var normal, out bool pushed, out var surfacePoint))
                    {
                        best = t;
                        found = i;
                        foundNormal = normal;
                        foundLocal = pushed ? surfacePoint : o + d * t;
                        foundPushed = pushed;
                    }
                }
                continue;
            }

            int left = stack[top] + 1;
            int right = node.Index;
            float tl = ParticleBoundsTree.Enter(origin, inverse, nodes[left].Min, nodes[left].Max, best);
            float tr = ParticleBoundsTree.Enter(origin, inverse, nodes[right].Min, nodes[right].Max, best);
            if (tl >= 0f && tr >= 0f)
            {
                if (top + 2 > stack.Length)
                    continue;
                bool leftFirst = tl <= tr;
                stack[top] = leftFirst ? right : left;
                near[top] = leftFirst ? tr : tl;
                top++;
                stack[top] = leftFirst ? left : right;
                near[top] = leftFirst ? tl : tr;
                top++;
            }
            else if (tl >= 0f || tr >= 0f)
            {
                if (top + 1 > stack.Length)
                    continue;
                stack[top] = tl >= 0f ? left : right;
                near[top] = tl >= 0f ? tl : tr;
                top++;
            }
        }

        if (found < 0)
            return false;
        ref readonly var hitEntry = ref entries[found];
        var worldNormal = hitEntry.ToLocal.TransposeVector(foundNormal);
        float length = worldNormal.Length;
        worldNormal = length > 1e-20f ? worldNormal / length : float3.Up;
        bool sheet = hitEntry.Kind is ParticleColliderKind.Triangle or ParticleColliderKind.Mesh;
        if (hitEntry.Moving)
            hit = new ParticleRayHit(hitEntry.ToWorld.Point(foundLocal), worldNormal, best, found, hitEntry.Velocity.Point(foundLocal), sheet);
        else
            hit = new ParticleRayHit(foundPushed ? hitEntry.ToWorld.Point(foundLocal) : origin + direction * best, worldNormal, best, found, float3.Zero, sheet);
        return true;
    }

    // pushed = the probe started inside within the skin, t is 0 and point is on the face its pushed out through
    private static bool TestEntry(in Entry entry, in float3 o, in float3 d, float maxT, out float t, out float3 normal, out bool pushed, out float3 point)
    {
        pushed = false;
        point = o;
        switch (entry.Kind)
        {
            case ParticleColliderKind.Box:
                if (ParticleColliderShapes.Box(o, d, entry.Extents, maxT, out t, out normal))
                    return true;
                return pushed = ParticleColliderShapes.BoxSkin(o, entry.Extents, entry.SkinLocal, out normal, out point);
            case ParticleColliderKind.Sphere:
                if (ParticleColliderShapes.Sphere(o, d, entry.Extents.x, maxT, out t, out normal))
                    return true;
                return pushed = ParticleColliderShapes.SphereSkin(o, entry.Extents.x, entry.SkinLocal, out normal, out point);
            case ParticleColliderKind.Capsule:
                if (ParticleColliderShapes.Capsule(o, d, entry.Extents.x, entry.Extents.y, maxT, out t, out normal))
                    return true;
                return pushed = ParticleColliderShapes.CapsuleSkin(o, entry.Extents.x, entry.Extents.y, entry.SkinLocal, out normal, out point);
            case ParticleColliderKind.Cylinder:
                if (ParticleColliderShapes.Cylinder(o, d, entry.Extents.x, entry.Extents.y, maxT, out t, out normal))
                    return true;
                return pushed = ParticleColliderShapes.CylinderSkin(o, entry.Extents.x, entry.Extents.y, entry.SkinLocal, out normal, out point);
            case ParticleColliderKind.Cone:
                return ParticleColliderShapes.Cone(o, d, entry.Extents.x, entry.Extents.y, maxT, out t, out normal);
            case ParticleColliderKind.Triangle:
                return ParticleColliderShapes.Triangle(o, d, entry.A, entry.B, entry.C, maxT, out t, out normal);
            case ParticleColliderKind.Mesh:
                return ((ParticleTriangleTree)entry.Shape!).Raycast(o, d, maxT, out t, out normal);
            case ParticleColliderKind.Convex:
                {
                    var hull = (ParticleConvexShape)entry.Shape!;
                    if (hull.Raycast(o, d, maxT, out t, out normal))
                        return true;
                    return pushed = hull.Skin(o, entry.SkinLocal, out normal, out point);
                }
            default:
                t = 0f;
                normal = float3.Up;
                return false;
        }
    }
}
