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
        Collect(target, activeOnly, ReceiverNames(receiver), signature, found);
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

    // nothing local to this machine is ever collected
    private static void Collect(Slot target, bool activeOnly, string[] receivers, string? signature, List<ScriptGraphNode> into)
    {
        var pending = new Stack<Slot>();
        pending.Push(target);
        while (pending.Count > 0)
        {
            var slot = pending.Pop();
            if (slot.IsDestroyed || slot.IsLocalElement || (activeOnly && !slot.IsActive))
                continue;
            foreach (var component in slot.Components)
            {
                if (component is ScriptGraphNode { IsDestroyed: false } node && Array.IndexOf(receivers, node.NodeType.Value) >= 0
                    && (!activeOnly || node.Enabled.Value)
                    && (signature == null || string.Equals(node.Signature.Value, signature, StringComparison.Ordinal)))
                    into.Add(node);
            }
            var children = slot.Children;
            for (int i = children.Count - 1; i >= 0; i--)
                pending.Push(children[i]);
        }
    }
}
