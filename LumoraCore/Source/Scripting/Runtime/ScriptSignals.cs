// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using Lumora.Core.Components.Scripting;
using Lumora.Script;

namespace Lumora.Core.Scripting;

// signals call matching receivers synchronously in slot order, this machine only
// a receiver in another group runs with its own groups permissions, writer and undo state
// a waiting send tracks each receivers delays and awaits before it carries on - xlinka
internal static class ScriptSignals
{
    // signal chain depth before one gets refused, each level is a call nested in a call
    public const int MaxDepth = 16;

    [ThreadStatic]
    private static int _depth;

    [ThreadStatic]
    private static List<ScriptGraphNode>? _found;

    private sealed class Heard
    {
        public string Tag = string.Empty;
        public bool Matched;
    }

    private static readonly System.Runtime.CompilerServices.ConditionalWeakTable<ScriptContext, Heard> Sent = new();

    // wait = the sender waits for the receivers' Delays and awaits, each receiver's flow starts under the sender's word
    // or a word of its own script tied to it
    public static int Send<T>(ScriptContext ctx, Slot? target, string? tag, bool activeOnly, string receiver, string? signature,
        Func<string, User?, T> payload, bool wait = false) where T : struct
    {
        int join = wait ? ctx.TakeWaitWord() : 0;
        if (!ScriptReads.Reached(ctx, target, "target"))
            return 0;
        if (_depth >= MaxDepth)
        {
            ctx.Fail($"signals set off signals {MaxDepth} deep; this one would go deeper");
            return 0;
        }
        string sent = tag ?? string.Empty;
        var found = _found is { Count: 0 } spare ? spare : new List<ScriptGraphNode>();
        _found = null;
        Collect(ctx.World, target, activeOnly, ReceiverNames(receiver), signature, found);
        bool acted = ctx.IsActedFlow;
        var by = ctx.Cause;
        int heard = 0;
        _depth++;
        try
        {
            foreach (var node in found)
            {
                if (node.IsDestroyed || node.Group is not { } group || group.Runtime is not { CanRun: true } runtime)
                    continue;
                string id = node.RunId;
                var value = payload(sent, by);
                var runner = runtime.Runner;
                var into = Sent.GetOrCreateValue(runner.Context);
                string before = into.Tag;
                bool matchedBefore = into.Matched;
                into.Tag = sent;
                into.Matched = false;
                int joined = runner.Context.JoinWith(ctx, join);
                try
                {
                    // a group already mid call, the senders own or one further up the chain, runs nested in it
                    if (runner.Instance.InCall)
                    {
                        var context = runner.Context;
                        var held = context.HoldFlow();
                        bool entered = context.EnterWholeCall(out var mark);
                        try
                        {
                            context.HandActed(acted);
                            context.StartJoinedFlow(joined);
                            runner.Raise(id, value);
                        }
                        finally
                        {
                            ScriptContext.LeaveWholeCall(entered, mark);
                            context.RestoreFlow(held);
                        }
                    }
                    else
                    {
                        RunAsItsOwn(ctx.World, runtime, acted, r =>
                        {
                            r.Context.StartJoinedFlow(joined);
                            return r.Raise(id, value);
                        });
                    }
                    if (into.Matched)
                        heard++;
                }
                finally
                {
                    runner.Context.EndJoinedFlow(joined, join);
                    into.Tag = before;
                    into.Matched = matchedBefore;
                }
            }
        }
        finally
        {
            _depth--;
            found.Clear();
            _found = found;
        }
        return heard;
    }

    // another groups call made now inside the senders the same way the scheduler makes one, own cause, writer and
    // undo, faults marked on its card
    // a slot it asked to destroy goes after this frames calls since it might hold the sender whose flow is still running
    private static void RunAsItsOwn(World world, ScriptGroupRuntime runtime, bool acted, Func<ScriptRunner, ScriptCallResult> call)
    {
        var runner = runtime.Runner;
        var context = runner.Context;
        context.BeginCall();
        bool entered = context.EnterWholeCall(out var mark);
        ScriptCallResult result;
        try
        {
            context.HandActed(acted);
            result = call(runner);
        }
        finally
        {
            ScriptContext.LeaveWholeCall(entered, mark);
        }
        context.EndCall();
        if (context.HasOwnDestroy)
            world.RunSynchronously(context.RunOwnDestroy);
        if (runner.Stopped)
            runtime.Group.RuntimeStopped(runtime, result.Message ?? "stopped");
        else if (result.Status is ScriptCallStatus.Trap or ScriptCallStatus.OutOfFuel or ScriptCallStatus.OutOfTime)
            runtime.RecordFault(world.Time.TotalTime, result);
    }

    public static bool Hears(ScriptContext ctx, string? tag)
    {
        if (!Sent.TryGetValue(ctx, out var heard) || !string.Equals(heard.Tag, tag ?? string.Empty, StringComparison.Ordinal))
            return false;
        heard.Matched = true;
        return true;
    }

    // a receiver card saved under one of the receiver node's former names still hears it -xlinka
    private static readonly Dictionary<string, string[]> Receivers = new(StringComparer.Ordinal);

    private static string[] ReceiverNames(string receiver)
    {
        lock (Receivers)
        {
            if (Receivers.TryGetValue(receiver, out var names))
                return names;
            var all = new List<string> { receiver };
            if (ScriptEnvironment.Registry.TryGetDefinition(receiver, out var definition))
                all.AddRange(definition.FormerNames);
            return Receivers[receiver] = all.ToArray();
        }
    }

    // nothing local to this machine is ever collected. receivers come in tree order under target, a slot's own before
    // anything under it, siblings in child order, a slot's nodes in component order
    // a send to the root walked every slot and component in the world for the few receivers there are, 18.9 ms at a
    // join. past as many slots as the world has nodes the nodes themselves are looked at instead, same ones, same
    // order - xlinka
    private static void Collect(World world, Slot target, bool activeOnly, string[] receivers, string? signature, List<ScriptGraphNode> into)
    {
        var registered = world?.ScriptsIfAny?.Groups.Registered;
        if (registered == null)
        {
            Walk(target, activeOnly, receivers, signature, into, int.MaxValue);
            return;
        }
        if (!target.IsRootSlot && Walk(target, activeOnly, receivers, signature, into, registered.Count))
            return;
        into.Clear();
        Scan(target, activeOnly, receivers, signature, registered, into);
    }

    private static bool Listens(ScriptGraphNode node, bool activeOnly, string[] receivers, string? signature)
        => Array.IndexOf(receivers, node.NodeType.Value) >= 0
           && (!activeOnly || node.Enabled.Value)
           && (signature == null || string.Equals(node.Signature.Value, signature, StringComparison.Ordinal));

    [ThreadStatic]
    private static Stack<Slot>? _pending;

    // false when it gave up past budget slots, into then holds a part
    private static bool Walk(Slot target, bool activeOnly, string[] receivers, string? signature, List<ScriptGraphNode> into, int budget)
    {
        var pending = _pending ??= new Stack<Slot>();
        pending.Clear();
        pending.Push(target);
        int visited = 0;
        try
        {
            while (pending.Count > 0)
            {
                if (++visited > budget)
                    return false;
                var slot = pending.Pop();
                if (slot.IsDestroyed || slot.IsLocalElement || (activeOnly && !slot.IsActive))
                    continue;
                foreach (var component in slot.Components)
                {
                    if (component is ScriptGraphNode { IsDestroyed: false } node && Listens(node, activeOnly, receivers, signature))
                        into.Add(node);
                }
                var children = slot.Children;
                for (int i = children.Count - 1; i >= 0; i--)
                    pending.Push(children[i]);
            }
            return true;
        }
        finally
        {
            pending.Clear();
        }
    }

    private readonly struct Placed
    {
        public readonly ScriptGraphNode Node;
        public readonly int Start;
        public readonly int Length;
        public readonly int Component;

        public Placed(ScriptGraphNode node, int start, int length, int component)
        {
            Node = node;
            Start = start;
            Length = length;
            Component = component;
        }
    }

    // reused between sends, a scan runs no graph so nothing nests inside one. every path in one list, cleared after so
    // it never holds a gone slot or node
    private sealed class ScanScratch : IComparer<Placed>
    {
        public readonly List<Placed> Found = new();
        public readonly List<int> Paths = new();
        public readonly List<int> Steps = new();
        public readonly Dictionary<Slot, int> Indices = new();

        // tree order, a slot's own nodes before anything under it, siblings in child order, a slot's nodes in component
        // order
        public int Compare(Placed a, Placed b)
        {
            int shared = System.Math.Min(a.Length, b.Length);
            for (int i = 0; i < shared; i++)
            {
                int x = Paths[a.Start + i], y = Paths[b.Start + i];
                if (x != y)
                    return x.CompareTo(y);
            }
            if (a.Length != b.Length)
                return a.Length.CompareTo(b.Length);
            return a.Component.CompareTo(b.Component);
        }

        public void Clear()
        {
            Found.Clear();
            Paths.Clear();
            Steps.Clear();
            Indices.Clear();
        }
    }

    [ThreadStatic]
    private static ScanScratch? _scan;

    // the walk's set and order from the world's nodes: a node counts when every slot from its own up to target is there,
    // shared and on, as the walk only goes down through those
    private static void Scan(Slot target, bool activeOnly, string[] receivers, string? signature, IReadOnlyCollection<ScriptGraphNode> registered,
        List<ScriptGraphNode> into)
    {
        var scratch = _scan ??= new ScanScratch();
        scratch.Clear();
        try
        {
            foreach (var node in registered)
            {
                if (node.IsDestroyed || node.Slot is not { } slot || !Listens(node, activeOnly, receivers, signature))
                    continue;
                if (!PathFrom(target, slot, activeOnly, scratch))
                    continue;
                int component = slot.Components.IndexOf(node);
                if (component < 0)
                    continue;
                int start = scratch.Paths.Count;
                for (int i = scratch.Steps.Count - 1; i >= 0; i--)
                    scratch.Paths.Add(scratch.Steps[i]);
                scratch.Found.Add(new Placed(node, start, scratch.Steps.Count, component));
            }
            if (scratch.Found.Count > 1)
                scratch.Found.Sort(scratch);
            foreach (var entry in scratch.Found)
                into.Add(entry.Node);
        }
        finally
        {
            scratch.Clear();
        }
    }

    // child indices from slot up to target into the scratch's steps, leaf first. false when the walk from target would
    // not reach it
    private static bool PathFrom(Slot target, Slot slot, bool activeOnly, ScanScratch scratch)
    {
        var steps = scratch.Steps;
        steps.Clear();
        for (var at = slot; ; at = at.Parent)
        {
            if (at == null || at.IsDestroyed || at.IsLocalElement || (activeOnly && !at.IsActive))
                return false;
            if (ReferenceEquals(at, target))
                return true;
            var parent = at.Parent;
            if (parent == null)
                return false;
            if (!scratch.Indices.TryGetValue(at, out int index))
                scratch.Indices[at] = index = parent.Children.IndexOf(at);
            if (index < 0)
                return false;
            steps.Add(index);
        }
    }
}
