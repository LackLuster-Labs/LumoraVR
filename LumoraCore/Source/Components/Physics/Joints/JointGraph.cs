// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;

namespace Lumora.Core.Components;

// which rigid bodies enabled joints tie together. bodies tied this way are simulated by one machine as one group, so a
// joint never gets solved against a pose another machine is still sending - xlinka
internal static class JointGraph
{
    private static readonly ConditionalWeakTable<RigidBody, List<PhysicsJoint>> Joints = new();

    [ThreadStatic] private static List<RigidBody>? _queue;
    [ThreadStatic] private static HashSet<RigidBody>? _seen;

    public static void Link(PhysicsJoint joint, RigidBody? a, RigidBody? b)
    {
        if (a == null || b == null)
            return;
        Add(a, joint);
        Add(b, joint);
        Changed(a);
        Changed(b);
    }

    public static void Unlink(PhysicsJoint joint, RigidBody? a, RigidBody? b)
    {
        if (a == null || b == null)
            return;
        Remove(a, joint);
        Remove(b, joint);
        Changed(a);
        Changed(b);
    }

    // a joint holding body to a persons character. it groups nothing, the person it ties to asks to simulate the body
    public static void Tie(PhysicsJoint joint, RigidBody? body)
    {
        if (body == null)
            return;
        Add(body, joint);
        Changed(body);
    }

    public static void Untie(PhysicsJoint joint, RigidBody? body)
    {
        if (body == null)
            return;
        Remove(body, joint);
        Changed(body);
    }

    // the person a joint ties this body to, the first one found
    public static User? TiedTo(RigidBody body)
    {
        if (!Joints.TryGetValue(body, out var list))
            return null;
        lock (list)
        {
            foreach (var joint in list)
            {
                if (!joint.IsDestroyed && joint.Rider(body) is { IsDestroyed: false } rider)
                    return rider;
            }
        }
        return null;
    }

    private static void Add(RigidBody body, PhysicsJoint joint)
    {
        var list = Joints.GetValue(body, static _ => new List<PhysicsJoint>(2));
        lock (list)
        {
            if (!list.Contains(joint))
                list.Add(joint);
        }
    }

    private static void Remove(RigidBody body, PhysicsJoint joint)
    {
        if (!Joints.TryGetValue(body, out var list))
            return;
        lock (list)
            list.Remove(joint);
    }

    // the host decides again and both machines re-apply
    private static void Changed(RigidBody body)
    {
        if (body.IsDestroyed)
            return;
        SimulationAuthority.Of(body)?.Look();
        body.MarkPartMoved();
    }

    public static bool Linked(RigidBody body)
    {
        if (!Joints.TryGetValue(body, out var list))
            return false;
        lock (list)
        {
            foreach (var joint in list)
            {
                if (!joint.IsDestroyed && joint.Links(body))
                    return true;
            }
        }
        return false;
    }

    // joints on either end of this body, ones to the world included
    public static void On(RigidBody body, List<PhysicsJoint> into)
    {
        into.Clear();
        if (body.IsDestroyed || body.Slot == null)
            return;
        Own(body.Slot, isRoot: true, into);
        if (!Joints.TryGetValue(body, out var list))
            return;
        lock (list)
        {
            foreach (var joint in list)
            {
                if (!joint.IsDestroyed && !into.Contains(joint))
                    into.Add(joint);
            }
        }
    }

    private static void Own(Slot slot, bool isRoot, List<PhysicsJoint> into)
    {
        if (slot.IsDestroyed || (!isRoot && slot.GetComponent<RigidBody>() is { IsDestroyed: false }))
            return;
        foreach (var component in slot.Components)
        {
            if (component is PhysicsJoint { IsDestroyed: false } joint)
                into.Add(joint);
        }
        foreach (var child in slot.Children)
            Own(child, isRoot: false, into);
    }

    // every body tied to this one through linked joints, itself included, in reference order so every member of a
    // group walks it the same way
    public static void Group(RigidBody body, List<RigidBody> into)
    {
        into.Clear();
        var queue = _queue ??= new List<RigidBody>();
        var seen = _seen ??= new HashSet<RigidBody>();
        queue.Clear();
        seen.Clear();
        queue.Add(body);
        seen.Add(body);
        for (int i = 0; i < queue.Count; i++)
        {
            var at = queue[i];
            into.Add(at);
            if (!Joints.TryGetValue(at, out var list))
                continue;
            lock (list)
            {
                foreach (var joint in list)
                {
                    if (joint.IsDestroyed || joint.OtherEnd(at) is not { IsDestroyed: false } other)
                        continue;
                    if (seen.Add(other))
                        queue.Add(other);
                }
            }
        }
        queue.Clear();
        seen.Clear();
        into.Sort(static (x, y) => x.ReferenceID.CompareTo(y.ReferenceID));
    }
}
