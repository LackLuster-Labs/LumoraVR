// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using Lumora.Core.Math;

namespace Lumora.Core.Components;

public struct SpringColliderShape
{
    public enum ShapeKind : byte
    {
        Sphere,
        Capsule,
        Box,
        Plane,
        Hull,
    }

    public ShapeKind Kind;

    // Sphere = centre, Capsule = first end, Plane = a point on it, Box = unused
    public float3 A;

    // Capsule = second end, Plane = unit normal, the side particles stay on
    public float3 B;

    // sphere/capsule radius, already scaled by the collider's global scale
    public float Radius;

    // box and hull
    public float4x4 WorldToLocal;
    public float4x4 LocalToWorld;
    public float3 Offset;
    public float3 HalfSize;

    // box and hull, 1 / |global scale| per axis, turns a particle radius in metres into local units
    public float3 InvScale;

    // hull only, unit normal and offset of each face in the colliders local space, shared with the collider and
    // never written here
    public float4[]? Planes;

    // callers grow it by reach before testing
    public float3 BoundsMin;
    public float3 BoundsMax;

    // for the player-collider own-body filter, null for static shapes
    public User? Owner;

    // player body capsule, soft bodies push against it, bone chains never see it
    public bool SoftBodyOnly;

    // wearers own chains skip it, its a generic sphere and the avatars own colliders fit the real skull
    public bool Head;

    // keep particles INSIDE not out, for hair or fluff. every shape but the plane, whose other side is the inside
    public bool Inside;

    // sphere and capsule, keep the whole bone from its parent particle out so a long bone cant pass a small
    // collider between its ends
    public bool Segments;

    public static SpringColliderShape FromSphere(in float3 centre, float radius, User? owner = null)
    {
        var shape = new SpringColliderShape
        {
            Kind = ShapeKind.Sphere,
            A = centre,
            B = centre,
            Radius = radius,
            Owner = owner,
        };
        var pad = new float3(radius, radius, radius);
        shape.BoundsMin = centre - pad;
        shape.BoundsMax = centre + pad;
        return shape;
    }

    public static SpringColliderShape FromCapsule(in float3 a, in float3 b, float radius, User? owner = null)
    {
        var shape = new SpringColliderShape
        {
            Kind = ShapeKind.Capsule,
            A = a,
            B = b,
            Radius = radius,
            Owner = owner,
        };
        shape.BoundsMin = new float3(
            MathF.Min(a.x, b.x) - radius,
            MathF.Min(a.y, b.y) - radius,
            MathF.Min(a.z, b.z) - radius);
        shape.BoundsMax = new float3(
            MathF.Max(a.x, b.x) + radius,
            MathF.Max(a.y, b.y) + radius,
            MathF.Max(a.z, b.z) + radius);
        return shape;
    }

    // finite bounds around the point, broadphase still passes for anything near it and callers watching BoundsMin see
    // the plane move
    public static SpringColliderShape FromPlane(in float3 point, in float3 normal)
    {
        const float reach = 10000f;
        var pad = new float3(reach, reach, reach);
        return new SpringColliderShape
        {
            Kind = ShapeKind.Plane,
            A = point,
            B = normal,
            BoundsMin = point - pad,
            BoundsMax = point + pad,
        };
    }

    public static SpringColliderShape FromBox(in float4x4 localToWorld, in float4x4 worldToLocal,
        in float3 offset, in float3 halfSize, in float3 invScale)
    {
        var shape = new SpringColliderShape
        {
            Kind = ShapeKind.Box,
            LocalToWorld = localToWorld,
            WorldToLocal = worldToLocal,
            Offset = offset,
            HalfSize = halfSize,
            InvScale = invScale,
        };

        // all eight corners through the world matrix, an oriented boxs AABB isnt its local extents
        var min = new float3(float.MaxValue, float.MaxValue, float.MaxValue);
        var max = new float3(float.MinValue, float.MinValue, float.MinValue);
        for (int c = 0; c < 8; c++)
        {
            var corner = new float3(
                offset.x + ((c & 1) == 0 ? -halfSize.x : halfSize.x),
                offset.y + ((c & 2) == 0 ? -halfSize.y : halfSize.y),
                offset.z + ((c & 4) == 0 ? -halfSize.z : halfSize.z));
            var world = localToWorld.MultiplyPoint(in corner);
            min.x = MathF.Min(min.x, world.x); min.y = MathF.Min(min.y, world.y); min.z = MathF.Min(min.z, world.z);
            max.x = MathF.Max(max.x, world.x); max.y = MathF.Max(max.y, world.y); max.z = MathF.Max(max.z, world.z);
        }
        shape.BoundsMin = min;
        shape.BoundsMax = max;
        return shape;
    }

    // halfSize and centre are the hulls local bounds, before offset
    public static SpringColliderShape FromHull(in float4x4 localToWorld, in float4x4 worldToLocal,
        in float3 offset, float4[] planes, in float3 centre, in float3 halfSize, in float3 invScale)
    {
        var shape = FromBox(localToWorld, worldToLocal, offset + centre, halfSize, invScale);
        shape.Kind = ShapeKind.Hull;
        shape.Offset = offset;
        shape.Planes = planes;
        return shape;
    }

    public bool BoundsOverlap(in float3 min, in float3 max, float margin)
    {
        return BoundsMax.x + margin >= min.x && BoundsMin.x - margin <= max.x
            && BoundsMax.y + margin >= min.y && BoundsMin.y - margin <= max.y
            && BoundsMax.z + margin >= min.z && BoundsMin.z - margin <= max.z;
    }

    // true when a correction was applied
    public bool Resolve(ref float3 position, float particleRadius)
    {
        if (Inside && Kind != ShapeKind.Plane)
            return ResolveInside(ref position, particleRadius);
        switch (Kind)
        {
            case ShapeKind.Sphere:
                return ResolveSphere(ref position, particleRadius);
            case ShapeKind.Capsule:
                return ResolveCapsule(ref position, particleRadius);
            case ShapeKind.Plane:
                return ResolvePlane(ref position, particleRadius);
            case ShapeKind.Hull:
                return ResolveHull(ref position, particleRadius);
            default:
                return ResolveBox(ref position, particleRadius);
        }
    }

    public bool Resolve(ref float3 position, in float3 anchor, float particleRadius)
    {
        bool moved = Resolve(ref position, particleRadius);
        if (!Segments || Inside || Kind is not (ShapeKind.Sphere or ShapeKind.Capsule))
            return moved;
        return ResolveSegment(ref position, in anchor, particleRadius) | moved;
    }

    // Inside shapes, puts an escaped particle back in without stretching its bone
    // target is the circle where the bone-length sphere around the anchor meets the shapes inside, nearest point to
    // where the particle was
    // run after the length fix or that shoves it straight back out
    public bool KeepInside(ref float3 position, in float3 anchor, float length, float particleRadius)
    {
        if (!Inside || Kind == ShapeKind.Plane)
            return false;
        if (Kind is ShapeKind.Box or ShapeKind.Hull)
            return KeepInsideFlat(ref position, in anchor, length, particleRadius);
        float3 core = A;
        if (Kind == ShapeKind.Capsule)
        {
            float3 ab = B - A;
            float lengthSquared = ab.LengthSquared;
            if (lengthSquared > 1e-8f)
                core = A + ab * System.Math.Clamp(float3.Dot(position - A, ab) / lengthSquared, 0f, 1f);
        }
        float limit = MathF.Max(Radius - particleRadius, 0f);
        if ((position - core).LengthSquared <= limit * limit)
            return false;
        float3 toCore = core - anchor;
        float d = toCore.Length;
        if (d < 1e-6f || length < 1e-6f)
            return ResolveInside(ref position, particleRadius);
        float3 u = toCore / d;
        float along = (length * length - limit * limit + d * d) / (2f * d);
        float h2 = length * length - along * along;
        if (h2 < 0f)
        {
            // bone can't reach the inside at its length, point it at the middle
            position = anchor + u * length;
            return true;
        }
        float3 side = position - anchor;
        side -= u * float3.Dot(side, u);
        if (side.LengthSquared < 1e-12f)
        {
            side = float3.Cross(u, float3.Up);
            if (side.LengthSquared < 1e-12f)
                side = float3.Cross(u, float3.Right);
        }
        position = anchor + u * along + side.Normalized * MathF.Sqrt(h2);
        return true;
    }

    // flat sided shapes have no circle to aim at, so the particle is put back inside then back out to its bone length,
    // over and over, which slides it along the face to where the two meet. it always ends inside, a bone that cant
    // reach ends a little short and the next frame takes up the rest
    private bool KeepInsideFlat(ref float3 position, in float3 anchor, float length, float particleRadius)
    {
        float3 start = position;
        if (!ResolveInside(ref position, particleRadius))
            return false;
        for (int pass = 0; pass < 12; pass++)
        {
            float3 bone = position - anchor;
            float reach = bone.Length;
            if (reach < 1e-6f || length < 1e-6f)
                break;
            position = anchor + bone * (length / reach);
            if (!ResolveInside(ref position, particleRadius))
                break;
        }
        return position != start;
    }

    private bool ResolveInside(ref float3 position, float particleRadius)
    {
        if (Kind == ShapeKind.Box)
            return ResolveInsideBox(ref position, particleRadius);
        if (Kind == ShapeKind.Hull)
            return ResolveInsideHull(ref position, particleRadius);
        float3 core = A;
        if (Kind == ShapeKind.Capsule)
        {
            float3 ab = B - A;
            float lengthSquared = ab.LengthSquared;
            if (lengthSquared > 1e-8f)
                core = A + ab * System.Math.Clamp(float3.Dot(position - A, ab) / lengthSquared, 0f, 1f);
        }
        float limit = MathF.Max(Radius - particleRadius, 0f);
        float3 delta = position - core;
        float distanceSquared = delta.LengthSquared;
        if (distanceSquared <= limit * limit)
            return false;
        float distance = MathF.Sqrt(distanceSquared);
        position = core + delta / distance * limit;
        return true;
    }

    private bool ResolveSegment(ref float3 position, in float3 anchor, float particleRadius)
    {
        float3 bone = position - anchor;
        float length = bone.Length;
        if (length < 1e-6f)
            return false;
        float3 dir = bone / length;

        // nearest shape centre, a spheres own or the capsule core point closest to the bone
        float3 centre = A;
        if (Kind == ShapeKind.Capsule)
            centre = ClosestOnSegment(A, B, anchor, position);

        float minimum = Radius + particleRadius;
        float3 toCentre = centre - anchor;
        float reach = toCentre.Length;
        if (reach <= minimum || reach < 1e-6f)
            return false;
        float along = float3.Dot(toCentre, dir);
        // past either end the nearest point is an end, the particle tests cover that
        if (along <= 0f || along >= length)
            return false;
        float3 side = toCentre - dir * along;
        if (side.LengthSquared >= minimum * minimum)
            return false;

        // turn the bone in its plane with the centre until it clears the shape by the minimum distance
        float3 axisToCentre = toCentre / reach;
        float clear = MathF.Asin(System.Math.Clamp(minimum / reach, 0f, 1f));
        float3 away = dir - axisToCentre * float3.Dot(dir, axisToCentre);
        if (away.LengthSquared < 1e-10f)
        {
            away = float3.Cross(axisToCentre, float3.Up);
            if (away.LengthSquared < 1e-10f)
                away = float3.Cross(axisToCentre, float3.Right);
        }
        away = away.Normalized;
        position = anchor + (axisToCentre * MathF.Cos(clear) + away * MathF.Sin(clear)) * length;
        return true;
    }

    // point on ab nearest to segment pq
    private static float3 ClosestOnSegment(in float3 a, in float3 b, in float3 p, in float3 q)
    {
        float3 d1 = b - a;
        float3 d2 = q - p;
        float3 r = a - p;
        float aa = float3.Dot(d1, d1);
        float ee = float3.Dot(d2, d2);
        if (aa < 1e-10f)
            return a;
        float f = float3.Dot(d2, r);
        float c = float3.Dot(d1, r);
        float s;
        if (ee < 1e-10f)
        {
            s = System.Math.Clamp(-c / aa, 0f, 1f);
        }
        else
        {
            float bb = float3.Dot(d1, d2);
            float denominator = aa * ee - bb * bb;
            s = denominator > 1e-10f ? System.Math.Clamp((bb * f - c * ee) / denominator, 0f, 1f) : 0f;
            float t = (bb * s + f) / ee;
            if (t < 0f)
                s = System.Math.Clamp(-c / aa, 0f, 1f);
            else if (t > 1f)
                s = System.Math.Clamp((bb - c) / aa, 0f, 1f);
        }
        return a + d1 * s;
    }

    private bool ResolveSphere(ref float3 position, float particleRadius)
    {
        float minimum = Radius + particleRadius;
        float3 delta = position - A;
        float distanceSquared = delta.LengthSquared;
        if (distanceSquared >= minimum * minimum)
            return false;

        float distance = MathF.Sqrt(distanceSquared);
        float3 direction = distance > 1e-6f ? delta / distance : float3.Up;
        position = A + direction * minimum;
        return true;
    }

    private bool ResolveCapsule(ref float3 position, float particleRadius)
    {
        float3 closest = A;
        float3 ab = B - A;
        float lengthSquared = ab.LengthSquared;
        if (lengthSquared > 1e-8f)
        {
            float t = System.Math.Clamp(float3.Dot(position - A, ab) / lengthSquared, 0f, 1f);
            closest = A + ab * t;
        }

        float minimum = Radius + particleRadius;
        float3 delta = position - closest;
        float distanceSquared = delta.LengthSquared;
        if (distanceSquared >= minimum * minimum)
            return false;

        float distance = MathF.Sqrt(distanceSquared);
        float3 direction = distance > 1e-6f ? delta / distance : float3.Up;
        position = closest + direction * minimum;
        return true;
    }

    private bool ResolvePlane(ref float3 position, float particleRadius)
    {
        float depth = float3.Dot(position - A, B) - particleRadius;
        if (depth >= 0f)
            return false;
        position -= B * depth;
        return true;
    }

    // pulled in through the faces it is past, shrunk by the particle, never past the middle
    private bool ResolveInsideBox(ref float3 position, float particleRadius)
    {
        float3 local = WorldToLocal.MultiplyPoint(in position) - Offset;
        float3 half = new float3(
            MathF.Max(HalfSize.x - particleRadius * InvScale.x, 0f),
            MathF.Max(HalfSize.y - particleRadius * InvScale.y, 0f),
            MathF.Max(HalfSize.z - particleRadius * InvScale.z, 0f));
        float3 inside = new float3(
            System.Math.Clamp(local.x, -half.x, half.x),
            System.Math.Clamp(local.y, -half.y, half.y),
            System.Math.Clamp(local.z, -half.z, half.z));
        if (inside == local)
            return false;
        float3 back = inside + Offset;
        position = LocalToWorld.MultiplyPoint(in back);
        return true;
    }

    // the particle radius in local units across one face, a squashed collider is thinner one way than another
    private float LocalRadius(in float4 plane, float particleRadius)
    {
        float x = plane.x * InvScale.x, y = plane.y * InvScale.y, z = plane.z * InvScale.z;
        return particleRadius * MathF.Sqrt(x * x + y * y + z * z);
    }

    // inside every face grown by the particle means touching, out through the face it is least deep behind
    private bool ResolveHull(ref float3 position, float particleRadius)
    {
        var planes = Planes;
        if (planes == null || planes.Length == 0)
            return false;
        float3 local = WorldToLocal.MultiplyPoint(in position) - Offset;
        int nearest = -1;
        float shallowest = float.MinValue;
        for (int i = 0; i < planes.Length; i++)
        {
            var plane = planes[i];
            float depth = plane.x * local.x + plane.y * local.y + plane.z * local.z - plane.w - LocalRadius(in plane, particleRadius);
            if (depth >= 0f)
                return false;
            if (depth > shallowest)
            {
                shallowest = depth;
                nearest = i;
            }
        }
        var face = planes[nearest];
        float3 back = local - new float3(face.x, face.y, face.z) * shallowest + Offset;
        position = LocalToWorld.MultiplyPoint(in back);
        return true;
    }

    // back behind every face it is past, shrunk by the particle. faces meet at corners so a couple of rounds
    private bool ResolveInsideHull(ref float3 position, float particleRadius)
    {
        var planes = Planes;
        if (planes == null || planes.Length == 0)
            return false;
        float3 local = WorldToLocal.MultiplyPoint(in position) - Offset;
        bool moved = false;
        for (int pass = 0; pass < 3; pass++)
        {
            bool any = false;
            for (int i = 0; i < planes.Length; i++)
            {
                var plane = planes[i];
                float past = plane.x * local.x + plane.y * local.y + plane.z * local.z - plane.w + LocalRadius(in plane, particleRadius);
                if (past <= 0f)
                    continue;
                local -= new float3(plane.x, plane.y, plane.z) * past;
                any = true;
            }
            if (!any)
                break;
            moved = true;
        }
        if (!moved)
            return false;
        float3 back = local + Offset;
        position = LocalToWorld.MultiplyPoint(in back);
        return true;
    }

    private bool ResolveBox(ref float3 position, float particleRadius)
    {
        float3 local = WorldToLocal.MultiplyPoint(in position) - Offset;
        float3 half = new float3(
            HalfSize.x + particleRadius * InvScale.x,
            HalfSize.y + particleRadius * InvScale.y,
            HalfSize.z + particleRadius * InvScale.z);

        if (MathF.Abs(local.x) >= half.x || MathF.Abs(local.y) >= half.y || MathF.Abs(local.z) >= half.z)
            return false;

        float px = half.x - MathF.Abs(local.x);
        float py = half.y - MathF.Abs(local.y);
        float pz = half.z - MathF.Abs(local.z);
        if (px <= py && px <= pz)
            local.x = MathF.CopySign(half.x, local.x);
        else if (py <= pz)
            local.y = MathF.CopySign(half.y, local.y);
        else
            local.z = MathF.CopySign(half.z, local.z);

        float3 back = local + Offset;
        position = LocalToWorld.MultiplyPoint(in back);
        return true;
    }
}
