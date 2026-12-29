// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using Lumora.Core.Components;
using Lumora.Core.Math;
using LumoraLogger = Lumora.Core.Logging.Logger;

namespace Lumora.Core.Physics;

public sealed class WorldPhysics
{
    private const float DefaultMaxDistance = 1000f;

    private readonly World _world;

    public WorldPhysics(World world) => _world = world;

    // m/s^2, what this world's rigid bodies fall with on both the CPU and the GPU solver
    public float3 Gravity
    {
        get => _gravity;
        set
        {
            if (value == _gravity)
                return;
            _gravity = value;
            GravityVersion++;
        }
    }

    private float3 _gravity = new float3(0f, -9.81f, 0f);

    // bumped on every change so bodies already falling pick the new pull up
    public int GravityVersion { get; private set; }

    // every cast and overlap comes through here
    private IPhysicsQueryHook? QueryHook
    {
        get
        {
            var hook = _world.Hook as IPhysicsQueryHook;
            if (hook != null)
                PlaceMoved();
            return hook;
        }
    }

    // colliders moved this frame get refreshed before casting or attached objects lag behind the user root
    // only world thread update casts can refresh them, anything else uses the last placed poses - xlinka
    private readonly List<Slot> _movedColliders = new();

    private void PlaceMoved()
    {
        var updates = _world.UpdateManager;
        if (updates == null || !updates.HasMovedColliders || !_world.IsInsideWorldHold)
            return;
        _movedColliders.Clear();
        if (!updates.TakeMovedColliderSlots(_movedColliders))
            return;
        for (int i = 0; i < _movedColliders.Count; i++)
        {
            var slot = _movedColliders[i];
            if (slot == null || slot.IsDestroyed)
                continue;
            var components = slot.Components;
            for (int c = 0; c < components.Count; c++)
            {
                if (components[c] is Collider collider)
                    collider.PlaceForQueries();
            }
        }
        _movedColliders.Clear();
    }

    // seconds till the last step done is the one on screen, set each Step
    public float StepRest { get; set; }

    internal List<BodySpace>? Spaces;

    // once a frame from the world update, before scripts and components read poses
    public void Step()
    {
        if (Spaces == null)
        {
            (_world.Hook as IPhysicsStepHook)?.StepBodies();
            return;
        }
        BodySpace.SettleAll(Spaces);
        (_world.Hook as IPhysicsStepHook)?.StepBodies();
        BodySpace.SettleAll(Spaces);
    }

    // RAYCAST

    // false and a default hit if the query hook is missing
    public bool Raycast(in float3 origin, in float3 direction, float maxDistance, out PhysicsRaycastHit hit, bool hitTriggers = false)
        => RaycastInternal(in origin, in direction, maxDistance, hitTriggers, null, out hit);

    // skip covers slots and descendants, like the casters avatar root so a ground probe doesnt hit itself
    public bool Raycast(in float3 origin, in float3 direction, float maxDistance, IReadOnlyList<Slot>? exclude, out PhysicsRaycastHit hit, bool hitTriggers = false)
        => RaycastInternal(in origin, in direction, maxDistance, hitTriggers, exclude, out hit);

    public PhysicsRaycastHit? Raycast(float3 origin, float3 direction, float maxDistance = DefaultMaxDistance, bool hitTriggers = false)
        => RaycastInternal(in origin, in direction, maxDistance, hitTriggers, null, out var hit) ? hit : null;

    public PhysicsRaycastHit? Raycast(float3 origin, float3 direction, IReadOnlyList<Slot>? exclude, float maxDistance = DefaultMaxDistance, bool hitTriggers = false)
        => RaycastInternal(in origin, in direction, maxDistance, hitTriggers, exclude, out var hit) ? hit : null;

    private bool RaycastInternal(in float3 origin, in float3 direction, float maxDistance, bool hitTriggers, IReadOnlyList<Slot>? exclude, out PhysicsRaycastHit hit)
    {
        var hook = QueryHook;
        if (hook == null)
        {
            hit = default;
            return false;
        }
        return hook.Raycast(in origin, in direction, maxDistance, hitTriggers, exclude, out hit);
    }

    // SPHERE SWEEP

    public bool SphereCast(in float3 origin, in float3 direction, float radius, float maxDistance, out PhysicsRaycastHit hit, bool hitTriggers = false)
    {
        var hook = QueryHook;
        if (hook == null)
        {
            hit = default;
            return false;
        }
        return hook.SphereCast(in origin, in direction, radius, maxDistance, hitTriggers, out hit);
    }

    public PhysicsRaycastHit? SphereCast(float3 origin, float3 direction, float radius, float maxDistance = DefaultMaxDistance, bool hitTriggers = false)
        => SphereCast(in origin, in direction, radius, maxDistance, out var hit, hitTriggers) ? hit : null;

    // size is full extents
    public bool BoxCast(in float3 origin, in float3 size, in floatQ orientation, in float3 direction, float maxDistance, out PhysicsRaycastHit hit, bool hitTriggers = false)
    {
        var hook = QueryHook;
        if (hook == null)
        {
            hit = default;
            return false;
        }
        return hook.BoxCast(in origin, in size, in orientation, in direction, maxDistance, hitTriggers, out hit);
    }

    // height is full height
    public bool CapsuleCast(in float3 origin, float radius, float height, in floatQ orientation, in float3 direction, float maxDistance, out PhysicsRaycastHit hit, bool hitTriggers = false)
    {
        var hook = QueryHook;
        if (hook == null)
        {
            hit = default;
            return false;
        }
        return hook.CapsuleCast(in origin, radius, height, in orientation, in direction, maxDistance, hitTriggers, out hit);
    }

    // OVERLAP

    public int OverlapSphere(float3 origin, float radius, List<Slot> results, bool hitTriggers = false)
    {
        results.Clear();
        return QueryHook?.OverlapSphere(in origin, radius, hitTriggers, results) ?? 0;
    }

    // size is full extents
    public int OverlapBox(float3 origin, float3 size, floatQ orientation, List<Slot> results, bool hitTriggers = false)
    {
        results.Clear();
        return QueryHook?.OverlapBox(in origin, in size, in orientation, hitTriggers, results) ?? 0;
    }

    // WHAT A TRIGGER TAKES IN
    // moving solids, held kinematic or rigid, overlapping the triggers own shape. the floor, walls and other triggers
    // it sits in dont count. users go through OverlapPeople -xlinka

    public int OverlapEntering(Collider trigger, List<Slot> results)
    {
        results.Clear();
        var slot = trigger?.Slot;
        if (trigger == null || trigger.IsDestroyed || slot == null || slot.IsDestroyed)
            return 0;
        if (_world.Hook is IPhysicsShapeQueryHook shapes)
        {
            PlaceMoved();
            return shapes.OverlapMoving(trigger, results);
        }
        if (QueryHook is not { } hook)
            return 0;
        var scale = slot.GlobalScale;
        var bounds = trigger.GetLocalBounds();
        var span = bounds.Max - bounds.Min;
        var across = new float3(MathF.Abs(span.x * scale.x), MathF.Abs(span.y * scale.y), MathF.Abs(span.z * scale.z));
        if (!(across.x > 1e-5f && across.y > 1e-5f && across.z > 1e-5f))
            return 0;
        var middle = slot.LocalPointToGlobal((bounds.Min + bounds.Max) * 0.5f);
        hook.OverlapBox(in middle, in across, slot.GlobalRotation, false, results);
        results.RemoveAll(hit => !Moves(hit));
        return results.Count;
    }

    // matches how the hook builds the body. under a rigid body, a grabbable or a picture, or Active with a mass
    // never a static, a trigger or a users own capsule
    public static bool Moves(Slot? slot)
    {
        if (slot == null || slot.IsDestroyed)
            return false;
        bool picked = slot.GetComponent<Grabbable>() != null || slot.GetComponent<Assets.ImageProvider>() != null;
        foreach (var collider in slot.GetComponents<Collider>())
        {
            if (collider.IsDestroyed || !collider.IsSolid)
                continue;
            if (picked || collider.Body != null || (collider.Type.Value == ColliderType.Active && collider.Mass.Value > 0.0001f))
                return true;
        }
        return slot.GetComponent<RigidBody>() is { IsDestroyed: false };
    }

    // boxes, spheres, capsules and cylinders get tested here so every machine gets the same users
    // other shapes go to the physics engine, or use their bounds if theres none
    public int OverlapPeople(Collider trigger, List<User> results)
    {
        results.Clear();
        var slot = trigger?.Slot;
        if (trigger == null || trigger.IsDestroyed || slot == null || slot.IsDestroyed)
            return 0;
        var scale = slot.GlobalScale;
        var size = new float3(MathF.Abs(scale.x), MathF.Abs(scale.y), MathF.Abs(scale.z));
        switch (trigger)
        {
            case BoxCollider box:
                {
                    var edge = box.Size.Value;
                    return OverlapPeople(slot.LocalPointToGlobal(box.Offset.Value), new float3(edge.x * scale.x, edge.y * scale.y, edge.z * scale.z),
                        slot.GlobalRotation, results);
                }
            case SphereCollider sphere:
                return OverlapPeople(slot.LocalPointToGlobal(sphere.Offset.Value), sphere.Radius.Value * MathF.Max(size.x, MathF.Max(size.y, size.z)), results);
            case CapsuleCollider capsule:
                {
                    float radius = MathF.Abs(capsule.Radius.Value) * MathF.Max(size.x, size.z);
                    float half = MathF.Max(MathF.Abs(capsule.Height.Value) * size.y * 0.5f - radius, 0f);
                    var middle = slot.LocalPointToGlobal(capsule.Offset.Value);
                    var axis = (slot.GlobalRotation * float3.Up).Normalized;
                    var a = middle - axis * half;
                    var b = middle + axis * half;
                    _world.GetAllUsers(_people);
                    foreach (var user in _people)
                    {
                        if (TryGetBody(user, out var bottom, out var top, out float body) && SegmentSegmentDistance(a, b, bottom, top) <= radius + body)
                            results.Add(user);
                    }
                    return results.Count;
                }
            case CylinderCollider cylinder:
                {
                    float radius = MathF.Abs(cylinder.Radius.Value) * MathF.Max(size.x, size.z);
                    float half = MathF.Abs(cylinder.Height.Value) * size.y * 0.5f;
                    var middle = slot.LocalPointToGlobal(cylinder.Offset.Value);
                    var axis = (slot.GlobalRotation * float3.Up).Normalized;
                    _world.GetAllUsers(_people);
                    foreach (var user in _people)
                    {
                        if (TryGetBody(user, out var bottom, out var top, out float body)
                            && SegmentConvexDistance(bottom, top, p => PointCylinderDistance(p, middle, axis, half, radius)) <= body)
                            results.Add(user);
                    }
                    return results.Count;
                }
        }
        var shapes = _world.Hook as IPhysicsShapeQueryHook;
        if (shapes != null)
        {
            PlaceMoved();
            _world.GetAllUsers(_people);
            foreach (var user in _people)
            {
                if (TryGetBody(user, out var bottom, out var top, out float body) && shapes.OverlapsCapsule(trigger, bottom, top, body))
                    results.Add(user);
            }
            return results.Count;
        }
        var bounds = trigger.GetLocalBounds();
        var span = bounds.Max - bounds.Min;
        var across = new float3(MathF.Abs(span.x * scale.x), MathF.Abs(span.y * scale.y), MathF.Abs(span.z * scale.z));
        if (!(across.x > 1e-5f && across.y > 1e-5f && across.z > 1e-5f))
            return 0;
        return OverlapPeople(slot.LocalPointToGlobal((bounds.Min + bounds.Max) * 0.5f), across, slot.GlobalRotation, results);
    }

    // RESTING CONTACT

    // handles a stationary overlap, a movement raycast can't
    public bool ResolveSphere(in float3 center, float radius, IReadOnlyList<Slot>? exclude, out float3 correctedCenter, out float3 normal)
    {
        var hook = QueryHook;
        if (hook == null)
        {
            correctedCenter = center;
            normal = new float3(0f, 1f, 0f);
            return false;
        }
        return hook.ResolveSphere(in center, radius, exclude, out correctedCenter, out normal);
    }

    // world thread contacts report locally simulated bodies and tell watchers on the other side with flipped normals
    // ReportTouch is one sided, the other watched side runs its own query - xlinka

    private sealed class ContactWatch
    {
        public Action<PhysicsContact>? Began;
        public Action<PhysicsContact>? Ended;
    }

    private readonly Dictionary<Slot, List<ContactWatch>> _contactWatches = new();

    // contacts only tracked while something watches, tracking the lot doubles a physics steps cost, sod that
    public bool WatchesContacts => _contactWatches.Count > 0;

    public event Action? ContactWatchingChanged;

    // returns the unsubscribe action
    public Action WatchContacts(Slot slot, Action<PhysicsContact>? began, Action<PhysicsContact>? ended)
    {
        var watch = new ContactWatch { Began = began, Ended = ended };
        bool first = _contactWatches.Count == 0;
        if (!_contactWatches.TryGetValue(slot, out var watches))
        {
            watches = new List<ContactWatch>(1);
            _contactWatches[slot] = watches;
        }
        watches.Add(watch);
        if (first)
            ContactWatchingChanged?.Invoke();
        return () =>
        {
            if (_contactWatches.TryGetValue(slot, out var list) && list.Remove(watch) && list.Count == 0)
            {
                _contactWatches.Remove(slot);
                if (_contactWatches.Count == 0)
                    ContactWatchingChanged?.Invoke();
            }
        };
    }

    public bool HasContactWatchers(Slot? slot) => slot != null && _contactWatches.ContainsKey(slot);

    public void CopyWatchedSlots(List<Slot> into)
    {
        into.Clear();
        into.AddRange(_contactWatches.Keys);
    }

    // one side only. a touch found from a watched slot goes to that slot alone, the other side finds it from its own
    // query if its watched -xlinka
    public void ReportTouch(Slot self, Slot? other, bool began, in float3 point, in float3 normal)
        => Tell(self, new PhysicsContact(self, other, began ? point : float3.Zero, began ? normal : float3.Zero, 0f), began);

    public void ReportContactBegan(Slot self, Slot? other, in float3 point, in float3 normal, float impulse)
    {
        Tell(self, new PhysicsContact(self, other, point, normal, impulse), began: true);
        if (other != null && !ReferenceEquals(other, self))
            Tell(other, new PhysicsContact(other, self, point, -normal, impulse), began: true);
    }

    public void ReportContactEnded(Slot self, Slot? other)
    {
        Tell(self, new PhysicsContact(self, other, float3.Zero, float3.Zero, 0f), began: false);
        if (other != null && !ReferenceEquals(other, self))
            Tell(other, new PhysicsContact(other, self, float3.Zero, float3.Zero, 0f), began: false);
    }

    private void Tell(Slot slot, PhysicsContact contact, bool began)
    {
        if (!_contactWatches.TryGetValue(slot, out var watches))
            return;
        foreach (var watch in watches.ToArray())
        {
            try
            {
                (began ? watch.Began : watch.Ended)?.Invoke(contact);
            }
            catch (Exception ex)
            {
                LumoraLogger.Error($"WorldPhysics: a contact watcher threw: {ex.Message}");
            }
        }
    }

    // USERS
    // upright capsule from head and foot positions every machine has so it covers users with no local physics body -xlinka

    public const float DefaultBodyRadius = 0.3f;

    private readonly List<User> _people = new();

    public static bool TryGetBody(User? user, out float3 bottom, out float3 top, out float radius)
    {
        bottom = float3.Zero;
        top = float3.Zero;
        radius = 0f;
        // User.Root only gets set on the host and the local user ffs, UserRootRef is set everywhere
        var root = user?.Root ?? user?.UserRootRef.Target;
        var slot = root?.Slot;
        if (user == null || user.IsDestroyed || root == null || root.IsDestroyed || slot == null || slot.IsDestroyed)
            return false;

        var scale = slot.GlobalScale;
        float size = System.Math.Max(System.Math.Abs(scale.x), System.Math.Abs(scale.z));
        radius = DefaultBodyRadius * size;
        foreach (var capsule in slot.GetComponents<CapsuleCollider>())
        {
            if (capsule.Type.Value == ColliderType.CharacterOnly && capsule.Radius.Value > 0f)
            {
                radius = capsule.Radius.Value * size;
                break;
            }
        }
        var head = root.HeadPosition;
        float feet = slot.GlobalPosition.y;
        bottom = new float3(head.x, feet + radius, head.z);
        top = new float3(head.x, System.Math.Max(feet + radius, head.y), head.z);
        return float.IsFinite(bottom.x) && float.IsFinite(bottom.y) && float.IsFinite(bottom.z) && float.IsFinite(top.y) && float.IsFinite(radius);
    }

    public int OverlapPeople(in float3 center, float radius, List<User> results)
    {
        results.Clear();
        _world.GetAllUsers(_people);
        foreach (var user in _people)
        {
            if (TryGetBody(user, out var bottom, out var top, out float body)
                && SegmentPointDistance(bottom, top, center) <= radius + body)
                results.Add(user);
        }
        return results.Count;
    }

    // size is full extents, like OverlapBox
    public int OverlapPeople(in float3 center, in float3 size, in floatQ orientation, List<User> results)
    {
        results.Clear();
        var inverse = orientation.Inverse;
        var half = size * 0.5f;
        _world.GetAllUsers(_people);
        foreach (var user in _people)
        {
            if (TryGetBody(user, out var bottom, out var top, out float body)
                && SegmentBoxDistance(inverse * (bottom - center), inverse * (top - center), half) <= body)
                results.Add(user);
        }
        return results.Count;
    }

    private static float SegmentPointDistance(float3 a, float3 b, float3 point)
    {
        var ab = b - a;
        float lengthSquared = ab.LengthSquared;
        float t = lengthSquared > 1e-12f ? System.Math.Clamp(float3.Dot(point - a, ab) / lengthSquared, 0f, 1f) : 0f;
        return (a + ab * t - point).Length;
    }

    private static float SegmentSegmentDistance(float3 p1, float3 q1, float3 p2, float3 q2)
    {
        var d1 = q1 - p1;
        var d2 = q2 - p2;
        var r = p1 - p2;
        float a = float3.Dot(d1, d1), e = float3.Dot(d2, d2), f = float3.Dot(d2, r);
        float s, t;
        if (a <= 1e-12f && e <= 1e-12f)
            return r.Length;
        if (a <= 1e-12f)
        {
            s = 0f;
            t = System.Math.Clamp(f / e, 0f, 1f);
        }
        else
        {
            float c = float3.Dot(d1, r);
            if (e <= 1e-12f)
            {
                t = 0f;
                s = System.Math.Clamp(-c / a, 0f, 1f);
            }
            else
            {
                float b = float3.Dot(d1, d2);
                float denom = a * e - b * b;
                s = denom > 1e-12f ? System.Math.Clamp((b * f - c * e) / denom, 0f, 1f) : 0f;
                t = (b * s + f) / e;
                if (t < 0f)
                {
                    t = 0f;
                    s = System.Math.Clamp(-c / a, 0f, 1f);
                }
                else if (t > 1f)
                {
                    t = 1f;
                    s = System.Math.Clamp((b - c) / a, 0f, 1f);
                }
            }
        }
        return (p1 + d1 * s - (p2 + d2 * t)).Length;
    }

    // solid cylinder, half is half its height each way along axis
    private static float PointCylinderDistance(float3 point, float3 middle, float3 axis, float half, float radius)
    {
        var d = point - middle;
        float along = float3.Dot(d, axis);
        float out1 = MathF.Abs(along) - half;
        float out2 = (d - axis * along).Length - radius;
        if (out1 <= 0f && out2 <= 0f)
            return 0f;
        if (out1 <= 0f)
            return out2;
        if (out2 <= 0f)
            return out1;
        return MathF.Sqrt(out1 * out1 + out2 * out2);
    }

    // ternary search along the segment, only valid for a convex solid
    private static float SegmentConvexDistance(float3 a, float3 b, Func<float3, float> distance)
    {
        float low = 0f, high = 1f;
        for (int i = 0; i < 40; i++)
        {
            float m1 = low + (high - low) / 3f;
            float m2 = high - (high - low) / 3f;
            if (distance(a + (b - a) * m1) <= distance(a + (b - a) * m2))
                high = m2;
            else
                low = m1;
        }
        return distance(a + (b - a) * ((low + high) * 0.5f));
    }

    // box centred on the origin. distance to a box is convex along the segment so ternary search finds the minimum
    private static float SegmentBoxDistance(float3 a, float3 b, float3 half)
    {
        float low = 0f, high = 1f;
        for (int i = 0; i < 40; i++)
        {
            float m1 = low + (high - low) / 3f;
            float m2 = high - (high - low) / 3f;
            if (PointBoxDistance(a + (b - a) * m1, half) <= PointBoxDistance(a + (b - a) * m2, half))
                high = m2;
            else
                low = m1;
        }
        return PointBoxDistance(a + (b - a) * ((low + high) * 0.5f), half);
    }

    private static float PointBoxDistance(float3 point, float3 half)
    {
        float dx = System.Math.Max(System.Math.Abs(point.x) - half.x, 0f);
        float dy = System.Math.Max(System.Math.Abs(point.y) - half.y, 0f);
        float dz = System.Math.Max(System.Math.Abs(point.z) - half.z, 0f);
        return MathF.Sqrt(dx * dx + dy * dy + dz * dz);
    }
}
