// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using Lumora.Core.Math;

namespace Lumora.Simulation.Particles.Collision;

// ray tests against primitives in their own frame, centred on the origin, axis +y. direction any length, t along it,
// so a ray through a stretched frame keeps the callers t
// solids, all but the triangle, dont hit a ray that starts inside, same as the physics casts. the Skin tests give
// depth and face for the callers skin rule. normals unit and outward -xlinka
public static class ParticleColliderShapes
{
    // inside by at most skin, the nearest faces outward normal and the point on it under o

    public static bool BoxSkin(in float3 o, in float3 h, float skin, out float3 normal, out float3 point)
    {
        normal = float3.Up;
        point = o;
        float dx = h.x - MathF.Abs(o.x), dy = h.y - MathF.Abs(o.y), dz = h.z - MathF.Abs(o.z);
        if (!(dx > 0f && dy > 0f && dz > 0f))
            return false;
        if (dx <= dy && dx <= dz)
        {
            if (dx > skin) return false;
            float s = o.x < 0f ? -1f : 1f;
            normal = new float3(s, 0f, 0f);
            point = new float3(s * h.x, o.y, o.z);
        }
        else if (dy <= dz)
        {
            if (dy > skin) return false;
            float s = o.y < 0f ? -1f : 1f;
            normal = new float3(0f, s, 0f);
            point = new float3(o.x, s * h.y, o.z);
        }
        else
        {
            if (dz > skin) return false;
            float s = o.z < 0f ? -1f : 1f;
            normal = new float3(0f, 0f, s);
            point = new float3(o.x, o.y, s * h.z);
        }
        return true;
    }

    public static bool SphereSkin(in float3 o, float r, float skin, out float3 normal, out float3 point)
    {
        float length = o.Length;
        normal = length > 0f ? o / length : float3.Up;
        point = normal * r;
        float depth = r - length;
        return depth > 0f && depth <= skin;
    }

    public static bool CapsuleSkin(in float3 o, float r, float half, float skin, out float3 normal, out float3 point)
    {
        var c = new float3(0f, o.y < -half ? -half : o.y > half ? half : o.y, 0f);
        var v = o - c;
        float length = v.Length;
        normal = length > 0f ? v / length : float3.Up;
        point = c + normal * r;
        float depth = r - length;
        return depth > 0f && depth <= skin;
    }

    public static bool CylinderSkin(in float3 o, float r, float half, float skin, out float3 normal, out float3 point)
    {
        float radial = MathF.Sqrt(o.x * o.x + o.z * o.z);
        float side = r - radial, cap = half - MathF.Abs(o.y);
        normal = float3.Up;
        point = o;
        if (!(side > 0f && cap > 0f) || MathF.Min(side, cap) > skin)
            return false;
        if (side < cap)
        {
            normal = radial > 0f ? new float3(o.x / radial, 0f, o.z / radial) : float3.Right;
            point = new float3(normal.x * r, o.y, normal.z * r);
        }
        else
        {
            float s = o.y < 0f ? -1f : 1f;
            normal = new float3(0f, s, 0f);
            point = new float3(o.x, s * half, o.z);
        }
        return true;
    }

    // half sizes h
    public static bool Box(in float3 o, in float3 d, in float3 h, float maxT, out float t, out float3 normal)
    {
        t = 0f;
        normal = float3.Up;
        if (MathF.Abs(o.x) < h.x && MathF.Abs(o.y) < h.y && MathF.Abs(o.z) < h.z)
            return false;
        float near = float.NegativeInfinity;
        float far = float.PositiveInfinity;
        int axis = -1;
        for (int a = 0; a < 3; a++)
        {
            float oa = a == 0 ? o.x : a == 1 ? o.y : o.z;
            float da = a == 0 ? d.x : a == 1 ? d.y : d.z;
            float ha = a == 0 ? h.x : a == 1 ? h.y : h.z;
            if (da == 0f)
            {
                if (oa < -ha || oa > ha)
                    return false;
                continue;
            }
            float inv = 1f / da;
            float t1 = (-ha - oa) * inv;
            float t2 = (ha - oa) * inv;
            if (t1 > t2)
                (t1, t2) = (t2, t1);
            if (t1 > near)
            {
                near = t1;
                axis = a;
            }
            if (t2 < far)
                far = t2;
            if (near > far)
                return false;
        }
        // edge or corner touch isnt a hit. count it and particles on the seam between two boxes get flipped into the
        // other box, ffs
        if (axis < 0 || near < 0f || near > maxT || !(near < far))
            return false;
        t = near;
        float sign = (axis == 0 ? d.x : axis == 1 ? d.y : d.z) > 0f ? -1f : 1f;
        normal = axis == 0 ? new float3(sign, 0f, 0f) : axis == 1 ? new float3(0f, sign, 0f) : new float3(0f, 0f, sign);
        return true;
    }

    public static bool Sphere(in float3 o, in float3 d, float r, float maxT, out float t, out float3 normal)
    {
        t = 0f;
        normal = float3.Up;
        if (!SphereEntry(o, d, r, out float at))
            return false;
        if (at > maxT)
            return false;
        t = at;
        normal = (o + d * at) / r;
        return true;
    }

    // first entry into a sphere at the origin from outside, any t >= 0. closest approach form stays accurate when the
    // ray passes way off centre
    // where b squared minus ac cancels like shit in float
    private static bool SphereEntry(in float3 o, in float3 d, float r, out float t)
    {
        t = 0f;
        float rr = r * r;
        float oo = o.x * o.x + o.y * o.y + o.z * o.z;
        if (oo < rr)
            return false;
        float a = d.x * d.x + d.y * d.y + d.z * d.z;
        if (!(a > 0f))
            return false;
        float b = o.x * d.x + o.y * d.y + o.z * d.z;
        if (b >= 0f)
            return false;
        float k = b / a;
        var h = o - d * k;
        float gap = rr - (h.x * h.x + h.y * h.y + h.z * h.z);
        if (!(gap > 0f))
            return false;
        t = (-b - MathF.Sqrt(a * gap)) / a;
        if (t < 0f)
            t = 0f;
        return true;
    }

    // segment from y = -half to +half, radius r round it
    public static bool Capsule(in float3 o, in float3 d, float r, float half, float maxT, out float t, out float3 normal)
    {
        t = 0f;
        normal = float3.Up;
        float clampY = o.y < -half ? -half : o.y > half ? half : o.y;
        float dy0 = o.y - clampY;
        if (o.x * o.x + dy0 * dy0 + o.z * o.z < r * r)
            return false;

        float best = float.PositiveInfinity;
        float3 bestNormal = float3.Up;
        if (SideEntry(o, d, r, out float side))
        {
            float y = o.y + d.y * side;
            if (y >= -half && y <= half)
            {
                best = side;
                var p = o + d * side;
                bestNormal = new float3(p.x, 0f, p.z) / r;
            }
        }
        var top = new float3(o.x, o.y - half, o.z);
        if (SphereEntry(top, d, r, out float tt) && tt < best)
        {
            best = tt;
            bestNormal = (top + d * tt) / r;
        }
        var bottom = new float3(o.x, o.y + half, o.z);
        if (SphereEntry(bottom, d, r, out float tb) && tb < best)
        {
            best = tb;
            bestNormal = (bottom + d * tb) / r;
        }
        if (!(best <= maxT))
            return false;
        t = best;
        normal = bestNormal;
        return true;
    }

    // upright cylinder, flat caps at y = -half and +half
    public static bool Cylinder(in float3 o, in float3 d, float r, float half, float maxT, out float t, out float3 normal)
    {
        t = 0f;
        normal = float3.Up;
        bool radialInside = o.x * o.x + o.z * o.z < r * r;
        if (radialInside && o.y > -half && o.y < half)
            return false;

        float best = float.PositiveInfinity;
        float3 bestNormal = float3.Up;
        if (SideEntry(o, d, r, out float side))
        {
            float y = o.y + d.y * side;
            if (y >= -half && y <= half)
            {
                best = side;
                var p = o + d * side;
                bestNormal = new float3(p.x, 0f, p.z) / r;
            }
        }
        if (d.y != 0f)
        {
            float cap = o.y >= half ? half : o.y <= -half ? -half : float.NaN;
            if (!float.IsNaN(cap) && (cap > 0f ? d.y < 0f : d.y > 0f))
            {
                float at = (cap - o.y) / d.y;
                float x = o.x + d.x * at;
                float z = o.z + d.z * at;
                if (at >= 0f && at < best && x * x + z * z <= r * r)
                {
                    best = at;
                    bestNormal = new float3(0f, cap > 0f ? 1f : -1f, 0f);
                }
            }
        }
        if (!(best <= maxT))
            return false;
        t = best;
        normal = bestNormal;
        return true;
    }

    // base of radius r at y = -half, point at +half
    public static bool Cone(in float3 o, in float3 d, float r, float half, float maxT, out float t, out float3 normal)
    {
        t = 0f;
        normal = float3.Up;
        double k = r / (2.0 * half);
        double kk = k * k;
        double ox = o.x, oy = o.y, oz = o.z, dx = d.x, dy = d.y, dz = d.z;
        double reach = half - oy;
        if (oy > -half && oy < half && ox * ox + oz * oz < kk * reach * reach)
            return false;

        double best = double.PositiveInfinity;
        Normal3d bestNormal = default;
        // x^2 + z^2 = k^2 (half - y)^2 along o + t d
        double a = dx * dx + dz * dz - kk * dy * dy;
        double b = 2.0 * (ox * dx + oz * dz + kk * reach * dy);
        double c = ox * ox + oz * oz - kk * reach * reach;
        if (System.Math.Abs(a) > 1e-12 * (dx * dx + dy * dy + dz * dz))
        {
            double disc = b * b - 4.0 * a * c;
            if (disc >= 0.0)
            {
                double root = System.Math.Sqrt(disc);
                // the stable pair, no subtracting two near equal numbers
                double q = b < 0.0 ? -0.5 * (b - root) : -0.5 * (b + root);
                double t0 = q / a;
                double t1 = q != 0.0 ? c / q : t0;
                if (t0 > t1)
                    (t0, t1) = (t1, t0);
                TryLateral(t0);
                TryLateral(t1);
            }
        }
        else if (b != 0.0)
        {
            TryLateral(-c / b);
        }

        if (dy > 0.0 && oy <= -half)
        {
            double at = (-half - oy) / dy;
            double x = ox + dx * at;
            double z = oz + dz * at;
            if (at >= 0.0 && at < best && x * x + z * z <= (double)r * r)
            {
                best = at;
                bestNormal = new Normal3d(0.0, -1.0, 0.0);
            }
        }
        if (!(best <= maxT))
            return false;
        t = (float)best;
        double length = System.Math.Sqrt(bestNormal.X * bestNormal.X + bestNormal.Y * bestNormal.Y + bestNormal.Z * bestNormal.Z);
        normal = length > 0.0
            ? new float3((float)(bestNormal.X / length), (float)(bestNormal.Y / length), (float)(bestNormal.Z / length))
            : float3.Up;
        return true;

        void TryLateral(double at)
        {
            if (!(at >= 0.0) || at >= best)
                return;
            double y = oy + dy * at;
            if (y < -half || y > half)
                return;
            double x = ox + dx * at;
            double z = oz + dz * at;
            best = at;
            bestNormal = new Normal3d(x, kk * (half - y), z);
        }
    }

    private readonly struct Normal3d
    {
        public readonly double X, Y, Z;

        public Normal3d(double x, double y, double z)
        {
            X = x;
            Y = y;
            Z = z;
        }
    }

    // both faces count, normal unit and facing the ray
    public static bool Triangle(in float3 o, in float3 d, in float3 a, in float3 b, in float3 c, float maxT, out float t, out float3 normal)
    {
        t = 0f;
        normal = float3.Up;
        var e1 = b - a;
        var e2 = c - a;
        var p = float3.Cross(d, e2);
        float det = float3.Dot(e1, p);
        if (det == 0f)
            return false;
        float inv = 1f / det;
        var s = o - a;
        float u = float3.Dot(s, p) * inv;
        if (u < -1e-6f || u > 1f + 1e-6f)
            return false;
        var q = float3.Cross(s, e1);
        float v = float3.Dot(d, q) * inv;
        if (v < -1e-6f || u + v > 1f + 1e-6f)
            return false;
        float at = float3.Dot(e2, q) * inv;
        if (at < 0f || at > maxT)
            return false;
        var n = float3.Cross(e1, e2);
        if (float3.Dot(n, d) > 0f)
            n = -n;
        float length = n.Length;
        if (!(length > 0f))
            return false;
        t = at;
        normal = n / length;
        return true;
    }

    // side of the infinite upright cylinder entered from outside, nothing from inside
    private static bool SideEntry(in float3 o, in float3 d, float r, out float t)
    {
        t = 0f;
        if (o.x * o.x + o.z * o.z < r * r)
            return false;
        float a = d.x * d.x + d.z * d.z;
        if (!(a > 0f))
            return false;
        float b = o.x * d.x + o.z * d.z;
        if (b >= 0f)
            return false;
        float k = b / a;
        float hx = o.x - d.x * k;
        float hz = o.z - d.z * k;
        float gap = r * r - (hx * hx + hz * hz);
        if (!(gap > 0f))
            return false;
        t = (-b - MathF.Sqrt(a * gap)) / a;
        if (t < 0f)
            t = 0f;
        return true;
    }
}
