// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System.Collections.Generic;
using Lumora.Core.Components.Scripting;
using Lumora.Core.Localization;
using Lumora.Script;

namespace Lumora.Core.Scripting;

// this machines copy only. takes the first script with that Function name and ports that line up
// a Function run by Call Script Function gets its own turn, never inside the caller - xlinka
internal static class ScriptFunctionCalls
{
    // scripts running each other's Functions now, each a call nested in the one before, before one gets refused
    public const int MaxDepth = 64;

    [System.ThreadStatic]
    private static int _depth;

    public static void Start(ScriptContext caller, CallTicket ticket, object? target, string function, FunctionSignature signature,
        object?[] arguments)
    {
        if (target is not Slot slot || slot.IsDestroyed || !ScriptReads.Visible(caller, slot))
        {
            Refuse(caller, ticket, "there is no target slot to call on", ScriptFunctionWords.NoTarget);
            return;
        }
        if (Find(caller, slot, function, signature, byPlace: false, out var found, out var missed))
        {
            ticket.OutputPlaces = found.Fit.Outputs;
            found.Runtime.EnqueueFunctionCall(caller, ticket, function, found.Fit.Arguments(arguments), Where(slot));
            return;
        }
        Refuse(caller, ticket, missed.Reason(function, slot, signature), missed.Words(function));
    }

    private static void Refuse(ScriptContext caller, CallTicket ticket, string reason, in LocaleText words)
    {
        ticket.Fail(reason);
        caller.Tell(ticket.NodeId, words.Resolve());
    }

    // sync Functions keep the caller's user cause but run under the callee group's permissions, nesting into a call
    // already going on that group. waiting Functions get refused up front, they cant answer synchronously - xlinka
    public static object?[]? Run(ScriptContext caller, object? target, string? function, FunctionSignature signature, object?[] arguments,
        bool byPlace)
    {
        if (!TryOpen(caller, target, function, signature, byPlace, out var found, out var slot))
            return null;
        return RunOn(caller, found, function!, arguments, slot);
    }

    // found and checked once up front so a wrong Function errors before the first item and not halfway down a list - xlinka
    public static ScriptFunctionCall? Open(ScriptContext caller, ScriptFunctionRef? function, FunctionSignature shape)
        => TryOpen(caller, function?.Target, function?.Name, shape, byPlace: true, out var found, out var slot)
            ? new Opened(caller, found, function!.Name, slot) : null;

    private sealed class Opened : ScriptFunctionCall
    {
        private readonly ScriptContext _caller;
        private readonly Found _found;
        private readonly string _function;
        private readonly Slot _target;

        public Opened(ScriptContext caller, in Found found, string function, Slot target)
        {
            _caller = caller;
            _found = found;
            _function = function;
            _target = target;
        }

        public override object?[]? Call(object?[] arguments) => RunOn(_caller, _found, _function, arguments, _target);
    }

    private static bool TryOpen(ScriptContext caller, object? target, string? function, FunctionSignature signature, bool byPlace,
        out Found found, out Slot slot)
    {
        found = default;
        slot = null!;
        if (target is not Slot at || at.IsDestroyed || !ScriptReads.Visible(caller, at))
        {
            if (byPlace && target == null)
                caller.Fail("no function was handed over", ScriptFunctionWords.NoFunction.Resolve());
            else
                caller.Fail("there is no target slot to run a function on", ScriptFunctionWords.NoTarget.Resolve());
            return false;
        }
        slot = at;
        if (string.IsNullOrEmpty(function))
        {
            caller.Fail("no function named", ScriptFunctionWords.NoFunction.Resolve());
            return false;
        }
        if (_depth >= MaxDepth)
        {
            caller.Fail(TooDeep);
            return false;
        }
        if (Find(caller, slot, function, signature, byPlace, out found, out var missed))
        {
            if (!found.Waits)
                return true;
            caller.Fail($"{function} on {Where(slot)} waits, so it cannot answer now; use Call Script Function",
                ScriptFunctionWords.Waits.WithArgs(function).Resolve());
            return false;
        }
        if (missed.Misfit == null && !missed.Running && StillStarting(caller, slot))
        {
            // the graphs under a Start Together hold their own flows until all of them run, so only a flow from
            // outside the set gets here, and it is told, never just stopped - xlinka
            caller.Warn(ScriptWarning.Fault, "a function was called before the graphs it starts with were all running");
            caller.Fail($"the nodes on {Where(slot)} are still starting with the graphs around them", missed.Words(function).Resolve());
            return false;
        }
        caller.Fail(missed.Reason(function, slot, signature), missed.Words(function).Resolve());
        return false;
    }

    private static string TooDeep => $"scripts ran each other's functions {MaxDepth} deep; this one would go deeper";

    private readonly record struct Found(ScriptGroupRuntime Runtime, FunctionFit Fit, bool Waits);

    // Ports and Misfit are from the first Function of that name with other ports
    private readonly record struct Missed(bool Running, string? Ports, FunctionMisfit? Misfit)
    {
        public string Reason(string function, Slot slot, FunctionSignature signature)
            => Misfit != null ? $"{function} on {Where(slot)} takes {Ports}, not {signature.Canonical}"
                : Running ? $"no nodes on {Where(slot)} have a function {function}"
                : $"no nodes are running on {Where(slot)}";

        public LocaleText Words(string function)
            => Misfit != null ? ScriptFunctionWords.Of(function, Misfit)
                : (Running ? ScriptFunctionWords.NotThere : ScriptFunctionWords.NotRunning).WithArgs(function);
    }

    // groups at home on the slot come first in On and get checked before walking descendants, this can run every frame
    // ports spelled the same always win over ones that only line up - xlinka
    private static bool Find(ScriptContext caller, Slot slot, string function, FunctionSignature signature, bool byPlace, out Found found,
        out Missed missed)
    {
        missed = default;
        if (caller.World.Scripts.Groups.HomedOn(slot) is { } homed && First(homed, function, signature, out bool waits) is { } first)
        {
            found = new Found(first, FunctionFit.Of(signature, signature, byPlace), waits);
            return true;
        }
        found = default;
        bool running = false;
        string? ports = null;
        FunctionMisfit? misfit = null;
        foreach (var group in HeldBy(caller, slot))
        {
            if (group.Runtime is not { CanRun: true } runtime)
                continue;
            running = true;
            // by index, a foreach over the list's interface made an enumerator a call, every frame
            var functions = runtime.Runner.Compiled.Functions;
            for (int i = 0; i < functions.Count; i++)
            {
                var entry = functions[i];
                if (entry.Name != function)
                    continue;
                var fit = FunctionFit.Of(entry.Signature, signature, byPlace);
                if (entry.Signature.Canonical == signature.Canonical)
                {
                    found = new Found(runtime, fit, entry.Async);
                    return true;
                }
                if (!fit.Fits)
                {
                    ports ??= entry.Signature.Canonical;
                    misfit ??= fit.Misfit;
                }
                else if (found.Runtime == null)
                {
                    found = new Found(runtime, fit, entry.Async);
                }
            }
        }
        missed = new Missed(running, ports, misfit);
        return found.Runtime != null;
    }

    // a function value may name the slot of the Function's own card, loose cards have no object of their own to name
    private static List<ScriptNodeGroup> HeldBy(ScriptContext caller, Slot slot)
    {
        var groups = caller.World.Scripts.Groups.On(slot);
        if (slot.GetComponent<ScriptGraphNode>() is { IsDestroyed: false, Group: { } own } && !groups.Contains(own))
            groups.Add(own);
        return groups;
    }

    // the first running group holding a function of that name and those exact ports, the order a search goes in
    private static ScriptGroupRuntime? First(List<ScriptNodeGroup> groups, string function, FunctionSignature signature, out bool waits)
    {
        foreach (var group in groups)
        {
            if (group.Runtime is not { CanRun: true } runtime)
                continue;
            var functions = runtime.Runner.Compiled.Functions;
            for (int i = 0; i < functions.Count; i++)
            {
                var entry = functions[i];
                if (entry.Name == function && entry.Signature.Canonical == signature.Canonical)
                {
                    waits = entry.Async;
                    return runtime;
                }
            }
        }
        waits = false;
        return null;
    }

    // a group on the slot is on its way to running under a Start Together that has not let go yet
    private static bool StillStarting(ScriptContext caller, Slot slot)
    {
        if (ScriptStartTogether.Above(slot) is not { Released: false })
            return false;
        foreach (var group in caller.World.Scripts.Groups.On(slot))
        {
            if (group.StartPending)
                return true;
        }
        return false;
    }

    private static object?[]? RunOn(ScriptContext caller, in Found found, string function, object?[] given, Slot target)
    {
        if (_depth >= MaxDepth)
        {
            caller.Fail(TooDeep);
            return null;
        }
        var runtime = found.Runtime;
        var arguments = found.Fit.Arguments(given);
        var runner = runtime.Runner;
        var context = runner.Context;
        var by = caller.Cause;
        bool acted = caller.IsActedFlow;
        ScriptCallResult result;
        object?[] outputs;
        _depth++;
        try
        {
            if (runner.Instance.InCall)
            {
                var held = context.HoldFlow();
                bool entered = context.EnterWholeCall(out var mark);
                try
                {
                    result = runner.CallFunctionNow(function, arguments, by, acted, out outputs);
                }
                finally
                {
                    ScriptContext.LeaveWholeCall(entered, mark);
                    context.RestoreFlow(held);
                }
            }
            else
            {
                context.BeginCall();
                bool entered = context.EnterWholeCall(out var mark);
                try
                {
                    result = runner.CallFunctionNow(function, arguments, by, acted, out outputs);
                }
                finally
                {
                    ScriptContext.LeaveWholeCall(entered, mark);
                }
                context.EndCall();
                if (context.HasOwnDestroy)
                    caller.World.RunSynchronously(context.RunOwnDestroy);
                if (runner.Stopped)
                    runtime.Group.RuntimeStopped(runtime, result.Message ?? "stopped");
                else if (result.Status is ScriptCallStatus.Trap or ScriptCallStatus.OutOfFuel or ScriptCallStatus.OutOfTime)
                    runtime.RecordFault(caller.World.Time.TotalTime, result);
            }
        }
        finally
        {
            _depth--;
        }
        if (!result.Ok)
        {
            string why = result.Message ?? result.Status.ToString();
            caller.Fail($"{function} on {Where(target)} stopped: {why}", ScriptFunctionWords.Stopped.WithArgs(function, why).Resolve());
            return null;
        }
        return found.Fit.Answers(outputs);
    }

    private static string Where(Slot slot) => $"'{(string.IsNullOrEmpty(slot.Name.Value) ? "(slot)" : slot.Name.Value)}'";
}
