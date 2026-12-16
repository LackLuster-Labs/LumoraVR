// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System.Collections.Generic;
using Godot;

namespace Lumora.Godot.Hooks;

// engine joints by the engine bodies they hold. the engine keeps a pointer to every body a joint holds, so a body
// about to be freed has each of its joints let go first
// two linked bodies that may not collide get one exception per pair however many joints link them, counted
// a body has one force callback, everything that steps with it shares that, distance joints and hands that pull on it - xlinka
internal static class JointLinks
{
    private static readonly object Gate = new();
    private static readonly Dictionary<Rid, List<PhysicsJointHook>> ByBody = new();
    private static readonly Dictionary<(Rid, Rid), int> Apart = new();
    private static readonly Dictionary<Rid, Steps> Stepped = new();

    private sealed class Steps
    {
        public readonly List<IBodyStep> Each = new(1);
        public IBodyStep[] Running = System.Array.Empty<IBodyStep>();
        public Callable Call;
    }

    public static void Hold(Rid body, PhysicsJointHook joint)
    {
        lock (Gate)
        {
            if (!ByBody.TryGetValue(body, out var list))
                ByBody[body] = list = new List<PhysicsJointHook>(1);
            if (!list.Contains(joint))
                list.Add(joint);
        }
    }

    public static void Drop(Rid body, PhysicsJointHook joint)
    {
        lock (Gate)
        {
            if (ByBody.TryGetValue(body, out var list) && list.Remove(joint) && list.Count == 0)
                ByBody.Remove(body);
        }
    }

    public static bool Holds(Rid body)
    {
        lock (Gate)
            return ByBody.ContainsKey(body);
    }

    // RigidBodyHook calls this right before freeing its engine body
    public static void BodyGoing(Rid body)
    {
        PhysicsJointHook[]? joints = null;
        lock (Gate)
        {
            if (ByBody.Remove(body, out var list))
                joints = list.ToArray();
        }
        if (joints != null)
        {
            foreach (var joint in joints)
                joint.BodyGone();
        }
        Forget(body);
    }

    // pairs kept apart without a joint between them, like in a ragdoll, end with the body. the other one keeps an exception
    // for a body thats never coming back, which costs nothing
    private static readonly HashSet<Rid> Paired = new();

    private static void Forget(Rid body)
    {
        lock (Gate)
        {
            if (!Paired.Remove(body))
                return;
            List<(Rid, Rid)>? gone = null;
            foreach (var key in Apart.Keys)
            {
                if (key.Item1 == body || key.Item2 == body)
                    (gone ??= new List<(Rid, Rid)>()).Add(key);
            }
            if (gone == null)
                return;
            foreach (var key in gone)
                Apart.Remove(key);
        }
    }

    private static (Rid, Rid) Pair(Rid a, Rid b) => a.Id <= b.Id ? (a, b) : (b, a);

    public static void KeepApart(Rid a, Rid b)
    {
        lock (Gate)
        {
            var key = Pair(a, b);
            Apart.TryGetValue(key, out int count);
            Apart[key] = count + 1;
            Paired.Add(a);
            Paired.Add(b);
            if (count > 0)
                return;
        }
        PhysicsServer3D.BodyAddCollisionException(a, b);
        PhysicsServer3D.BodyAddCollisionException(b, a);
    }

    // stillThere false = b was freed already, only a's exception is taken back
    public static void LetMeet(Rid a, Rid b, bool stillThere = true)
    {
        lock (Gate)
        {
            var key = Pair(a, b);
            if (!Apart.TryGetValue(key, out int count))
                return;
            if (count > 1)
            {
                Apart[key] = count - 1;
                return;
            }
            Apart.Remove(key);
        }
        PhysicsServer3D.BodyRemoveCollisionException(a, b);
        if (stillThere)
            PhysicsServer3D.BodyRemoveCollisionException(b, a);
    }

    public static void StepOn(Rid body, IBodyStep step)
    {
        bool first;
        Steps steps;
        lock (Gate)
        {
            first = !Stepped.TryGetValue(body, out steps!);
            if (first)
                Stepped[body] = steps = new Steps();
            if (steps.Each.Contains(step))
                return;
            steps.Each.Add(step);
            steps.Running = steps.Each.ToArray();
        }
        if (!first)
            return;
        var held = steps;
        steps.Call = Callable.From<PhysicsDirectBodyState3D>(_ =>
        {
            foreach (var each in held.Running)
                each.Step();
        });
        PhysicsServer3D.BodySetForceIntegrationCallback(body, steps.Call);
    }

    public static void StepOff(Rid body, IBodyStep step)
    {
        lock (Gate)
        {
            if (!Stepped.TryGetValue(body, out var steps) || !steps.Each.Remove(step))
                return;
            steps.Running = steps.Each.ToArray();
            if (steps.Each.Count > 0)
                return;
            Stepped.Remove(body);
        }
        PhysicsServer3D.BodySetForceIntegrationCallback(body, default);
    }
}
