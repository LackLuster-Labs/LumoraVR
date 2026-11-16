// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using Lumora.Core.Components;
using Lumora.Core.Math;
using Lumora.Core.Physics;

namespace Lumora.Core.Scripting;

// push only on the simulating peer and validate the velocity write through ScriptWrites
// ray, sweep and search count once; each retry past a hidden hit counts again
// user-only casts use upright head-to-feet bounds; ordinary collider casts do not report those bounds - xlinka
internal static class ScriptPhysics
{
    // next cast starts this far past the surface, inside what was hit, since a cast never hits from inside
    private const float StepPast = 0.001f;

    // max casts per ray or sweep when passing through ignored or hidden colliders
    private const int MaxPasses = 8;

    public static RigidBody? Body(ScriptContext ctx, Slot? slot)
    {
        if (!ScriptReads.Reached(ctx, slot))
            return null;
        if (BodyAt(slot!) is not { } body || !ScriptReads.Visible(ctx, body))
        {
            ctx.Fail($"{ScriptReads.Named(slot)} is not part of a rigid body");
            return null;
        }
        // only the simulating machine applies it, the others run the same flow and skip
        if (!body.IsSimulationOwner)
            return null;
        ScriptWrites.Check(ctx, body.LinearVelocity);
        return body;
    }

    private static RigidBody? BodyAt(Slot slot)
    {
        for (var current = slot; current != null && !current.IsRootSlot; current = current.Parent)
        {
            if (current.GetComponent<RigidBody>() is { IsDestroyed: false } body)
                return body;
        }
        return null;
    }

    public static bool IsFinite(float3 value) => float.IsFinite(value.x) && float.IsFinite(value.y) && float.IsFinite(value.z);

    // needs a finite origin, a nonzero direction and range > 0
    public static bool CanCast(float3 origin, float3 direction, float range)
        => IsFinite(origin) && IsFinite(direction) && direction.LengthSquared >= 1e-12f && range > 0f;

    public static bool Report(ScriptContext ctx, bool struck, in PhysicsRaycastHit hit, out Slot? slot, out float3 point, out float3 normal,
        out float distance)
    {
        slot = null;
        point = default;
        normal = default;
        distance = 0f;
        if (!struck || (hit.Slot != null && !ScriptReads.Visible(ctx, hit.Slot)))
            return false;
        slot = hit.Slot;
        point = hit.Point;
        normal = hit.Normal;
        distance = hit.Distance;
        return true;
    }

    public static Slot[]? Ignoring(ScriptContext ctx, Slot? ignore)
        => ScriptReads.Visible(ctx, ignore) ? new[] { ignore! } : null;

    private static bool Ignored(Slot? slot, Slot[]? ignoring)
        => slot != null && ignoring != null && (ReferenceEquals(slot, ignoring[0]) || slot.IsDescendantOf(ignoring[0]));

    // first collider along the ray the script can see. hidden ones are passed through like StrikeAll does, every ray
    // after the first counted
    public static bool StrikeFirst(ScriptContext ctx, float3 origin, float3 direction, float reach, bool triggers,
        IReadOnlyList<Slot>? ignoring, out PhysicsRaycastHit hit)
    {
        float travelled = 0f;
        for (int ray = 0; ray < MaxPasses && travelled < reach; ray++)
        {
            if (ray > 0)
                ctx.CountCast();
            if (!ctx.World.Physics.Raycast(origin + direction * travelled, direction, reach - travelled, ignoring, out hit, triggers))
                return false;
            hit.Distance += travelled;
            if (hit.Slot == null || ScriptReads.Visible(ctx, hit.Slot))
                return true;
            float next = hit.Distance + StepPast;
            if (!(next > travelled))
                break;
            travelled = next;
        }
        hit = default;
        return false;
    }

    // sweep leaves nothing out, on an ignored hit carry on from just inside it which a sweep passes through
    // a collider touching at that spot gets passed over with it. each sweep after the first counts as a ray
    public static bool Sweep(ScriptContext ctx, float3 origin, float3 direction, float radius, float reach, bool triggers,
        Slot[]? ignoring, out PhysicsRaycastHit hit)
    {
        float travelled = 0f;
        for (int sweep = 0; sweep < MaxPasses && travelled < reach; sweep++)
        {
            if (sweep > 0)
                ctx.CountCast();
            if (!ctx.World.Physics.SphereCast(origin + direction * travelled, direction, radius, reach - travelled, out hit, triggers))
                return false;
            if (!Ignored(hit.Slot, ignoring) && (hit.Slot == null || ScriptReads.Visible(ctx, hit.Slot)))
            {
                hit.Distance += travelled;
                return true;
            }
            float next = travelled + hit.Distance + StepPast;
            if (!(next > travelled))
                break;
            travelled = next;
        }
        hit = default;
        return false;
    }

    // every collider within reach, nearest first. a ray stops at its first hit so each one after is a new ray from
    // just behind the last, counted like any other
    // what the script can't see is passed through and left out
    public static void StrikeAll(ScriptContext ctx, float3 origin, float3 direction, float reach, bool triggers, Slot[]? ignoring,
        List<PhysicsRaycastHit> into)
    {
        float travelled = 0f;
        for (int ray = 0; travelled < reach; ray++)
        {
            if (ray > 0)
                ctx.CountCast();
            if (!ctx.World.Physics.Raycast(origin + direction * travelled, direction, reach - travelled, ignoring, out var hit, triggers))
                return;
            hit.Distance += travelled;
            if (ScriptReads.Visible(ctx, hit.Slot))
                into.Add(hit);
            // far out a millimetre can vanish in float rounding and the ray hits the same bloody surface forever -xlinka
            float next = hit.Distance + StepPast;
            if (!(next > travelled))
                return;
            travelled = next;
        }
    }

    public static bool StrikePerson(ScriptContext ctx, float3 origin, float3 direction, float radius, float reach, Slot[]? ignoring,
        out PhysicsRaycastHit hit)
    {
        hit = default;
        bool struck = false;
        foreach (var user in ScriptReads.Users(ctx))
        {
            if (Person(ctx, user, origin, direction, radius, ignoring, out var candidate) && candidate.Distance <= reach
                && (!struck || candidate.Distance < hit.Distance))
            {
                hit = candidate;
                struck = true;
            }
        }
        return struck;
    }

    public static void StrikePeople(ScriptContext ctx, float3 origin, float3 direction, float reach, Slot[]? ignoring,
        List<PhysicsRaycastHit> into)
    {
        foreach (var user in ScriptReads.Users(ctx))
        {
            if (Person(ctx, user, origin, direction, 0f, ignoring, out var hit) && hit.Distance <= reach)
                into.Add(hit);
        }
        into.Sort(static (x, y) => x.Distance.CompareTo(y.Distance));
    }

    private static bool Person(ScriptContext ctx, User user, float3 origin, float3 direction, float radius, Slot[]? ignoring,
        out PhysicsRaycastHit hit)
    {
        hit = default;
        var body = ScriptReads.RootOf(user)?.Slot;
        if (!ScriptReads.Visible(ctx, body) || Ignored(body, ignoring)
            || !WorldPhysics.TryGetBody(user, out var bottom, out var top, out float girth))
            return false;
        float reachOut = girth + radius;
        if (!(reachOut > 0f))
            return false;
        float distance = RayCapsule(origin, direction, bottom, top, reachOut);
        if (distance < 0f)
            return false;
        var centre = origin + direction * distance;
        var normal = (centre - Closest(bottom, top, centre)).Normalized;
        hit.Slot = body;
        hit.Distance = distance;
        hit.Normal = normal;
        hit.Point = centre - normal * radius;
        return true;
    }

    // distance along the ray, unit direction, to the capsule round a..b, -1 for no hit or when starting inside
    // nearest of the side between the ends and the two end spheres
    private static float RayCapsule(float3 origin, float3 direction, float3 a, float3 b, float radius)
    {
        if ((Closest(a, b, origin) - origin).LengthSquared <= radius * radius)
            return -1f;
        float best = float.MaxValue;
        var axis = b - a;
        float axisSquared = float3.Dot(axis, axis);
        if (axisSquared > 1e-10f)
        {
            var fromA = origin - a;
            float along = float3.Dot(axis, direction);
            float startAlong = float3.Dot(axis, fromA);
            float qa = axisSquared - along * along;
            if (qa > 1e-10f)
            {
                float qb = axisSquared * float3.Dot(fromA, direction) - startAlong * along;
                float qc = axisSquared * float3.Dot(fromA, fromA) - startAlong * startAlong - radius * radius * axisSquared;
                float h = qb * qb - qa * qc;
                if (h >= 0f)
                {
                    float t = (-qb - MathF.Sqrt(h)) / qa;
                    float height = startAlong + t * along;
                    if (t >= 0f && height > 0f && height < axisSquared)
                        best = t;
                }
            }
        }
        best = MathF.Min(best, RaySphere(origin, direction, a, radius));
        best = MathF.Min(best, RaySphere(origin, direction, b, radius));
        return best < float.MaxValue ? best : -1f;
    }

    private static float RaySphere(float3 origin, float3 direction, float3 centre, float radius)
    {
        var offset = origin - centre;
        float b = float3.Dot(offset, direction);
        float h = b * b - (float3.Dot(offset, offset) - radius * radius);
        if (h < 0f)
            return float.MaxValue;
        float t = -b - MathF.Sqrt(h);
        return t >= 0f ? t : float.MaxValue;
    }

    private static float3 Closest(float3 a, float3 b, float3 point)
    {
        var axis = b - a;
        float axisSquared = float3.Dot(axis, axis);
        float t = axisSquared > 1e-10f ? System.Math.Clamp(float3.Dot(point - a, axis) / axisSquared, 0f, 1f) : 0f;
        return a + axis * t;
    }

    public static void SearchSphere(ScriptContext ctx, float3 center, float radius, List<Slot> into)
    {
        if (!IsFinite(center) || !float.IsFinite(radius) || radius <= 0f)
            return;
        ctx.CountCast();
        var hits = ctx.HitScratch;
        ctx.World.Physics.OverlapSphere(center, radius, hits, hitTriggers: true);
        Keep(ctx, hits, into);
        ctx.World.Physics.OverlapPeople(center, radius, ctx.PeopleScratch);
        KeepPeople(ctx, ctx.PeopleScratch, into);
    }

    // box version, size is full extents. a zero rotation counts as identity
    public static void SearchBox(ScriptContext ctx, float3 center, float3 size, floatQ rotation, List<Slot> into)
    {
        if (!IsFinite(center) || !IsFinite(size) || size.x <= 0f || size.y <= 0f || size.z <= 0f)
            return;
        float lengthSquared = rotation.x * rotation.x + rotation.y * rotation.y + rotation.z * rotation.z + rotation.w * rotation.w;
        rotation = float.IsFinite(lengthSquared) && lengthSquared >= 1e-12f ? ScriptWrites.Unit(rotation) : floatQ.Identity;
        ctx.CountCast();
        var hits = ctx.HitScratch;
        ctx.World.Physics.OverlapBox(center, size, rotation, hits, hitTriggers: true);
        Keep(ctx, hits, into);
        ctx.World.Physics.OverlapPeople(center, size, rotation, ctx.PeopleScratch);
        KeepPeople(ctx, ctx.PeopleScratch, into);
    }

    private static void Keep(ScriptContext ctx, List<Slot> hits, List<Slot> into)
    {
        foreach (var slot in hits)
        {
            if (ScriptReads.Visible(ctx, slot) && !ScriptReads.IsWornPart(slot) && !into.Contains(slot))
                into.Add(slot);
        }
        hits.Clear();
    }

    private static void KeepPeople(ScriptContext ctx, List<User> people, List<Slot> into)
    {
        foreach (var user in people)
        {
            var body = ScriptReads.RootOf(user)?.Slot;
            if (ScriptReads.Visible(ctx, body) && !into.Contains(body!))
                into.Add(body!);
        }
        people.Clear();
    }
}
