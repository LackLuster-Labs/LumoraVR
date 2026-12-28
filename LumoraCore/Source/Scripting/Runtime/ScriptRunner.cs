// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using Lumora.Script;
using Lumora.Warden;

namespace Lumora.Core.Scripting;

// no call inside a gate-opening scope like bypass, content scope or config edit, it would get the scopes rights
// world thread only -xlinka
public sealed class ScriptRunner
{
    public World World { get; }
    public ScriptContext Context { get; }
    public ScriptInstance Instance { get; }
    public bool Stopped { get; private set; }

    public CompileResult Compiled => Instance.Compiled;

    // start cost on this machine, the graphs compile whenever it ran and whether this start hit the cache, plus
    // module load so decode, validate, link, instantiate
    public double CompileMs { get; private init; }
    public bool CompileCached { get; private init; }
    public double LoadMs { get; private init; }

    private ScriptRunner(World world, ScriptContext context, ScriptInstance instance)
    {
        World = world;
        Context = context;
        Instance = instance;
    }

    // throws ScriptLinkException if the graph doesn't compile or link, diagnostics are on the named compile result
    // compiles on this thread. a host compiles on a worker first and passes the result to the overload below
    public static ScriptRunner Start(World world, ScriptGraph graph, IReadOnlyList<object?> bindings,
        ScriptInstanceOptions? options = null, Slot? self = null)
    {
        var compiled = ScriptEnvironment.Compile(graph, out var record, out bool cached);
        return Start(world, compiled, record, cached, bindings, options, self);
    }

    public static ScriptRunner Start(World world, CompileResult compiled, ScriptCompileRecord record, bool cached,
        IReadOnlyList<object?> bindings, ScriptInstanceOptions? options = null, Slot? self = null)
    {
        if (!compiled.Success)
            throw new ScriptLinkException("graph does not compile: " + string.Join("; ", compiled.Errors));

        // a host can carry more bindings than the graph declares from blanks left by a pack, the graph only sees as
        // many as it names
        if (bindings.Count != compiled.Bindings.Count)
        {
            var fitted = new object?[compiled.Bindings.Count];
            for (int i = 0; i < fitted.Length && i < bindings.Count; i++)
                fitted[i] = bindings[i];
            bindings = fitted;
        }

        var context = new ScriptContext(world, self);
        long loading = System.Diagnostics.Stopwatch.GetTimestamp();
        var instance = ScriptInstance.Create(compiled, context, bindings, options);
        return new ScriptRunner(world, context, instance)
        {
            CompileMs = record.Milliseconds,
            CompileCached = cached,
            LoadMs = System.Diagnostics.Stopwatch.GetElapsedTime(loading).TotalMilliseconds,
        };
    }

    public ScriptCallResult Raise<T>(in T payload) where T : struct
    {
        if (!CanRun(out var why))
            return new ScriptCallResult(ScriptCallStatus.Trap, null, why, 0);

        Context.SetCause(payload);
        if (Context.Group is { } group && !ScriptLifecycle.RunsWhileOff(typeof(T)))
            return RaiseHeard(group, payload);
        return Instance.RaiseEach(payload, NoEventTakes<T>.Result);
    }

    // raise on one event node, for hosts that route events to listening nodes themselves
    public ScriptCallResult Raise<T>(string nodeId, in T payload) where T : struct
    {
        if (!CanRun(out var why))
            return new ScriptCallResult(ScriptCallStatus.Trap, null, why, 0);
        if (Context.Group is { } group && !group.Hears(nodeId, typeof(T)))
            return new ScriptCallResult(ScriptCallStatus.NoSuchEvent, nodeId, NotHeard, 0);
        Context.SetCause(payload);
        // grabs and tool changes arrive on every machine, a user's own input runs on their machine
        if (Instance.IsActed(nodeId))
        {
            // someone else's grab or tool change heard by the wearer's own graph runs on the wearer's machine like a relayed
            // press, since only its writes to them land. the wearer's own grabs take the normal path below
            if (PermissionEngine.OwnContent && SeenEverywhere<T>() && ScriptEventRules.WearerOf(Context.Group) is { } wearer
                && Context.Cause is { } cause && !ReferenceEquals(cause, wearer))
            {
                if (!ReferenceEquals(wearer, Context.MachineUser))
                    return new ScriptCallResult(ScriptCallStatus.NoSuchEvent, nodeId, "the wearer's machine runs it", 0);
                return Instance.Raise(nodeId, payload);
            }
            if (!ReferenceEquals(Context.Cause, Context.MachineUser))
                return new ScriptCallResult(ScriptCallStatus.NoSuchEvent, nodeId, "someone else did it", 0);
            if (Instance.IsChosen(nodeId))
                Context.MarkActed();
        }
        return Instance.Raise(nodeId, payload);
    }

    private static bool SeenEverywhere<T>() where T : struct
        => typeof(T) == typeof(GrabStarted) || typeof(T) == typeof(GrabEnded) || typeof(T) == typeof(ToolEquipped)
           || typeof(T) == typeof(ToolUnequipped);

    // another user's press on something the wearer made and wears, relayed to the wearer's machine
    // runs here even though another user pressed it, so it never counts as the wearer's own choice
    public ScriptCallResult RaiseWorn<T>(string nodeId, in T payload) where T : struct
    {
        if (!CanRun(out var why))
            return new ScriptCallResult(ScriptCallStatus.Trap, null, why, 0);
        if (Context.Group is { } group && !group.Hears(nodeId, typeof(T)))
            return new ScriptCallResult(ScriptCallStatus.NoSuchEvent, nodeId, NotHeard, 0);
        Context.SetCause(payload);
        return Instance.Raise(nodeId, payload);
    }

    public ScriptCallResult RunTimer(int timer, int word = 0, object? mark = null)
    {
        if (!CanRun(out var why))
            return new ScriptCallResult(ScriptCallStatus.Trap, null, why, 0);
        Context.ResumeFlow(mark);
        return Instance.RunTimer(timer, word);
    }

    public ScriptCallResult RunReadyTurns()
    {
        if (!CanRun(out var why))
            return new ScriptCallResult(ScriptCallStatus.Trap, null, why, 0);
        return Instance.RunReadyTurns();
    }

    public ScriptCallResult RunAnswer(in ScriptAnswer answer)
    {
        if (!CanRun(out var why))
            return new ScriptCallResult(ScriptCallStatus.Trap, null, why, 0);
        Context.ResumeFlow(answer.Mark);
        return Instance.RunAnswer(answer);
    }

    public ScriptCallResult CallFunction(string function, IReadOnlyList<object?> arguments, out object?[] outputs)
    {
        outputs = Array.Empty<object?>();
        if (!CanRun(out var why))
            return new ScriptCallResult(ScriptCallStatus.Trap, null, why, 0);
        Context.Cause = null;
        return Instance.CallFunction(function, arguments, out outputs);
    }

    // nested function calls inherit the callers user cause and deliberate-input flag - xlinka
    internal ScriptCallResult CallFunctionNow(string function, IReadOnlyList<object?> arguments, User? cause, bool acted, out object?[] outputs)
    {
        outputs = Array.Empty<object?>();
        if (!CanRun(out var why))
            return new ScriptCallResult(ScriptCallStatus.Trap, null, why, 0);
        Context.Cause = cause;
        if (acted && cause != null)
            Context.MarkActed();
        return Instance.CallFunction(function, arguments, out outputs);
    }

    public ScriptCallResult CallFunction(string function, IReadOnlyList<object?> arguments, CallTicket answer, string described)
    {
        if (!CanRun(out var why))
        {
            answer.Fail($"{described} could not run: {why}");
            return new ScriptCallResult(ScriptCallStatus.Trap, null, why, 0);
        }
        Context.ResumeFlow(answer.Mark);
        return Instance.CallFunction(function, arguments, answer, described);
    }

    // evaluates one flowless Display
    public ScriptCallResult RefreshDisplay(string nodeId)
    {
        if (!CanRun(out var why))
            return new ScriptCallResult(ScriptCallStatus.Trap, null, why, 0);
        Context.Cause = null;
        return Instance.RunDisplay(nodeId);
    }

    public bool DrivesCurrent => Instance.DrivesCurrent && CanRun(out _);

    // evaluates every drive on whatever machine runs this, no cause
    public ScriptCallResult RunDrives()
    {
        if (!CanRun(out var why))
            return new ScriptCallResult(ScriptCallStatus.Trap, null, why, 0);
        Context.Cause = null;
        return Instance.RunDrives();
    }

    public void Stop() => Stopped = true;

    private const string NotHeard = "its object or its own slot is switched off";

    private readonly Dictionary<Type, string[]> _byPayload = new();

    // RaiseEach but skipping switched off nodes, graph order, stops at the first unclean run
    private ScriptCallResult RaiseHeard<T>(ScriptNodeGroup group, in T payload) where T : struct
    {
        if (!_byPayload.TryGetValue(typeof(T), out var nodes))
        {
            var found = new List<string>();
            foreach (var entry in Instance.Events)
            {
                if (entry.PayloadType == typeof(T))
                    found.Add(entry.NodeId);
            }
            nodes = found.ToArray();
            _byPayload[typeof(T)] = nodes;
        }
        var last = NoEventTakes<T>.Result;
        long fuel = 0;
        foreach (var node in nodes)
        {
            if (!group.Hears(node, typeof(T)))
                continue;
            last = Instance.Raise(node, payload);
            fuel += last.FuelUsed;
            if (!last.Ok)
                break;
        }
        return fuel == last.FuelUsed ? last : last with { FuelUsed = fuel };
    }

    private static class NoEventTakes<T>
    {
        public static readonly ScriptCallResult Result = new(ScriptCallStatus.NoSuchEvent, null, $"no event takes {typeof(T).Name}", 0);
    }

    private bool CanRun(out string why)
    {
        why = string.Empty;
        if (Stopped)
        {
            why = "script is stopped";
            return false;
        }
        if (World.IsDisposed || World.IsDestroyed)
        {
            why = "world is gone";
            return false;
        }
        if (PermissionEngine.IsGateOpenOnThisThread || WorldConfigEdit.IsOpen)
        {
            why = "refused to run inside a scope that opens the gate";
            return false;
        }
        return true;
    }
}
