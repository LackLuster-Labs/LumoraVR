// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System.Collections.Generic;
using Lumora.Core.Components.Scripting;
using Lumora.Script;

namespace Lumora.Core.Scripting;

// this machine's copy only
// first script with that Function name and exact ports runs it in its own turn, never inside the caller -xlinka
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
            ticket.Fail("there is no target slot to call on");
            return;
        }
        // the groups at home on the slot come first in On, so a match among them is the one the whole search finds
        if (caller.World.Scripts.Groups.HomedOn(slot) is { } homed && First(homed, function, signature, out _) is { } first)
        {
            first.EnqueueFunctionCall(caller, ticket, function, arguments, Where(slot));
            return;
        }
        string where = Where(slot);
        string? ports = null;
        bool running = false;
        foreach (var group in caller.World.Scripts.Groups.On(slot))
        {
            if (group.Runtime is not { CanRun: true } runtime)
                continue;
            running = true;
            foreach (var entry in runtime.Runner.Compiled.Functions)
            {
                if (entry.Name != function)
                    continue;
                if (entry.Signature.Canonical == signature.Canonical)
                {
                    runtime.EnqueueFunctionCall(caller, ticket, function, arguments, where);
                    return;
                }
                ports ??= entry.Signature.Canonical;
            }
        }
        if (ports != null)
            ticket.Fail($"{function} on {where} takes {ports}, not {signature.Canonical}");
        else if (!running)
            ticket.Fail($"no nodes are running on {where}");
        else
            ticket.Fail($"no nodes on {where} have a function {function}");
    }

    // sync Functions keep the caller's user cause but run under the callee group's permissions, nesting into a call
    // already going on that group. waiting Functions get refused up front, they cant answer synchronously - xlinka
    public static object?[]? Run(ScriptContext caller, object? target, string? function, FunctionSignature signature, object?[] arguments)
    {
        if (target is not Slot slot || slot.IsDestroyed || !ScriptReads.Visible(caller, slot))
        {
            caller.Fail("there is no target slot to run a function on");
            return null;
        }
        if (string.IsNullOrEmpty(function))
        {
            caller.Fail("no function named");
            return null;
        }
        if (_depth >= MaxDepth)
        {
            caller.Fail($"scripts ran each other's functions {MaxDepth} deep; this one would go deeper");
            return null;
        }
        // home groups first before walking descendants, this can run every frame - xlinka
        if (caller.World.Scripts.Groups.HomedOn(slot) is { } homed && First(homed, function, signature, out bool waits) is { } first)
        {
            if (waits)
            {
                caller.Fail($"{function} on {Where(slot)} waits, so it cannot answer now; use Call Script Function");
                return null;
            }
            return RunOn(caller, first, function, arguments, slot);
        }
        string? ports = null;
        bool running = false;
        foreach (var group in caller.World.Scripts.Groups.On(slot))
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
                if (entry.Signature.Canonical != signature.Canonical)
                {
                    ports ??= entry.Signature.Canonical;
                    continue;
                }
                if (entry.Async)
                {
                    caller.Fail($"{function} on {Where(slot)} waits, so it cannot answer now; use Call Script Function");
                    return null;
                }
                return RunOn(caller, runtime, function, arguments, slot);
            }
        }
        string where = Where(slot);
        if (ports != null)
            caller.Fail($"{function} on {where} takes {ports}, not {signature.Canonical}");
        else if (!running && StillStarting(caller, slot))
        {
            // the graphs under a Start Together hold their own flows until all of them run, so only a flow from
            // outside the set gets here, and it is told, never just stopped - xlinka
            caller.Warn(ScriptWarning.Fault, $"{function} on {where} was called before the graphs it starts with were all running");
            caller.Fail($"the nodes on {where} are still starting with the graphs around them");
        }
        else if (!running)
            caller.Fail($"no nodes are running on {where}");
        else
            caller.Fail($"no nodes on {where} have a function {function}");
        return null;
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

    private static object?[]? RunOn(ScriptContext caller, ScriptGroupRuntime runtime, string function, object?[] arguments, Slot target)
    {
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
            caller.Fail($"{function} on {Where(target)} stopped: {result.Message ?? result.Status.ToString()}");
            return null;
        }
        return outputs;
    }

    private static string Where(Slot slot) => $"'{(string.IsNullOrEmpty(slot.Name.Value) ? "(slot)" : slot.Name.Value)}'";
}
