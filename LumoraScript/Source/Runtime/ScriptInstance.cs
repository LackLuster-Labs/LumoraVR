// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Text;
using Lumora.Wasm;

namespace Lumora.Script;

// drive from one thread at a time, the thread that owns whatever the nodes touch -xlinka
public sealed class ScriptInstance
{
    private static readonly ConcurrentDictionary<Type, PropertyInfo[]> _payloadProperties = new();

    private readonly WasmStore _store;
    private readonly WasmModule _module;
    private readonly WasmInstance _instance;
    private readonly ScriptInstanceOptions _options;
    private readonly Dictionary<string, (ScriptEventEntry Entry, WasmFunction Function)> _events = new(StringComparer.Ordinal);
    private readonly List<WasmGlobal> _handleRoots = new();
    private readonly Dictionary<string, WasmGlobal[]> _variables = new(StringComparer.Ordinal);
    private readonly WasmFunction[] _timerFunctions;
    private readonly WasmFunction[] _turnFunctions;
    private readonly WasmFunction?[] _doneFunctions;
    private readonly Dictionary<(string NodeId, string Exit), (ScriptAwaitEntry Entry, WasmFunction Function)> _answers = new();
    private readonly Dictionary<string, WasmFunction> _showFunctions = new(StringComparer.Ordinal);
    private readonly Dictionary<string, (ScriptFunctionEntry Entry, WasmFunction Function)> _functions = new(StringComparer.Ordinal);
    // looked up on first use, most runs never have a card open
    private WasmGlobal[][]? _traces;
    private readonly Dictionary<string, (FlowShapeKind Kind, WasmGlobal[] Globals)> _memory = new(StringComparer.Ordinal);
    private readonly PriorityQueue<(int Timer, int Word, object? Mark), (double Due, long Order)> _timers;
    private readonly WasmFunction? _drivesFunction;
    private readonly WasmGlobal[][] _driveGlobals;
    // stored values every drive reads, when that's all they read, and their lanes at the last clean drive run
    private readonly WasmGlobal[]? _driveSources;
    private readonly ulong[]? _driveSeen;
    private bool _drivesRan;
    private readonly WasmGlobal?[] _driveOn;

    public CompileResult Compiled { get; }
    public ScriptContextBase Context { get; }
    public int Faults { get; private set; }
    public ScriptCallResult LastResult { get; private set; }

    private ScriptInstance(CompileResult compiled, ScriptContextBase context, ScriptInstanceOptions options,
        WasmStore store, WasmModule module, WasmInstance instance, PriorityQueue<(int Timer, int Word, object? Mark), (double Due, long Order)> timers)
    {
        _timers = timers;
        Compiled = compiled;
        Context = context;
        _options = options;
        _store = store;
        _module = module;
        _instance = instance;

        foreach (var entry in compiled.Events)
        {
            var function = instance.GetFunction(entry.Export)
                ?? throw new ScriptLinkException($"module has no export {entry.Export}");
            _events.Add(entry.NodeId, (entry, function));
        }

        foreach (var variable in compiled.Variables)
        {
            var globals = new WasmGlobal[variable.Exports.Count];
            for (int i = 0; i < globals.Length; i++)
            {
                globals[i] = instance.GetGlobal(variable.Exports[i])
                    ?? throw new ScriptLinkException($"module has no export {variable.Exports[i]}");
            }
            _variables.Add(variable.NodeId, globals);
            if (variable.Type.IsHandle)
                _handleRoots.Add(globals[0]);
        }

        foreach (var held in compiled.HandleRoots)
        {
            _handleRoots.Add(instance.GetGlobal(held)
                ?? throw new ScriptLinkException($"module has no export {held}"));
        }

        foreach (var entry in compiled.Functions)
        {
            _functions[entry.Name] = (entry, instance.GetFunction(entry.Export)
                ?? throw new ScriptLinkException($"module has no export {entry.Export}"));
        }

        foreach (var display in compiled.Displays)
        {
            if (display.Export == null)
                continue;
            _showFunctions.Add(display.NodeId, instance.GetFunction(display.Export)
                ?? throw new ScriptLinkException($"module has no export {display.Export}"));
        }

        _driveGlobals = new WasmGlobal[compiled.Drives.Count][];
        _driveOn = new WasmGlobal?[compiled.Drives.Count];
        for (int i = 0; i < _driveGlobals.Length; i++)
        {
            _driveGlobals[i] = _variables[compiled.Drives[i].NodeId];
            if (compiled.Drives[i].OnExport is { } on)
                _driveOn[i] = instance.GetGlobal(on) ?? throw new ScriptLinkException($"module has no export {on}");
        }
        if (compiled.Drives.Count > 0)
            _drivesFunction = instance.GetFunction(ScriptCompiler.DrivesExport)
                ?? throw new ScriptLinkException($"module has no export {ScriptCompiler.DrivesExport}");
        if (_drivesFunction != null && compiled.DriveSources is { } sources)
        {
            var lanes = new List<WasmGlobal>();
            foreach (var id in sources)
            {
                if (!_variables.TryGetValue(id, out var held))
                {
                    lanes = null;
                    break;
                }
                lanes.AddRange(held);
            }
            if (lanes != null)
            {
                _driveSources = lanes.ToArray();
                _driveSeen = new ulong[_driveSources.Length];
            }
        }

        foreach (var entry in compiled.FlowMemory)
        {
            var globals = new WasmGlobal[1 + entry.Also.Count];
            for (int g = 0; g < globals.Length; g++)
            {
                string export = g == 0 ? entry.Export : entry.Also[g - 1];
                globals[g] = instance.GetGlobal(export) ?? throw new ScriptLinkException($"module has no export {export}");
            }
            _memory[entry.NodeId] = (entry.Kind, globals);
        }

        _timerFunctions = new WasmFunction[compiled.Timers.Count];
        for (int i = 0; i < _timerFunctions.Length; i++)
        {
            _timerFunctions[i] = instance.GetFunction(compiled.Timers[i].Export)
                ?? throw new ScriptLinkException($"module has no export {compiled.Timers[i].Export}");
        }

        _turnFunctions = new WasmFunction[compiled.Loops.Count];
        _doneFunctions = new WasmFunction?[compiled.Loops.Count];
        for (int i = 0; i < _turnFunctions.Length; i++)
        {
            var loop = compiled.Loops[i];
            string export = loop.TurnExport ?? loop.DoneExport ?? string.Empty;
            var function = instance.GetFunction(export) ?? throw new ScriptLinkException($"module has no export {export}");
            if (loop.TurnExport != null)
                _turnFunctions[i] = function;
            else
                _doneFunctions[i] = function;
        }

        foreach (var entry in compiled.Awaits)
        {
            for (int i = 0; i < entry.Exits.Count; i++)
            {
                _answers[(entry.NodeId, entry.Exits[i])] = (entry, instance.GetFunction(entry.Exports[i])
                    ?? throw new ScriptLinkException($"module has no export {entry.Exports[i]}"));
            }
        }
    }

    public static ScriptInstance Create(CompileResult compiled, ScriptContextBase context, IReadOnlyList<object?> bindings,
        ScriptInstanceOptions? options = null)
    {
        options ??= ScriptInstanceOptions.Default;
        if (!compiled.Success || compiled.Module == null)
            throw new ScriptLinkException("the graph did not compile");
        if (bindings.Count != compiled.Bindings.Count)
            throw new ScriptLinkException($"the graph declares {compiled.Bindings.Count} binding(s), {bindings.Count} given");
        for (int i = 0; i < bindings.Count; i++)
        {
            var value = bindings[i];
            var type = compiled.Bindings[i].Type;
            if (value != null && !type.ClrType.IsInstanceOfType(value))
                throw new ScriptLinkException($"binding '{compiled.Bindings[i].Name}' takes {type.Name}, got {value.GetType().Name}");
        }

        context.PinBindings(bindings);
        context.Awaits = new ScriptAwaits(compiled.Awaits, options.WarnAwaits, context);

        var module = compiled.Decoded ?? WasmModule.Decode(compiled.Module, ScriptCompiler.ModuleLimits);
        var store = new WasmStore();
        var linker = new WasmLinker(store);

        linker.DefineFunction(ScriptCompiler.RuntimeModule, ScriptCompiler.StringImport,
            new WasmFuncType(new[] { WasmValueType.I32, WasmValueType.I32 }, new[] { WasmValueType.I32 }),
            call => MakeString(call, context));
        linker.DefineFunction(ScriptCompiler.RuntimeModule, ScriptCompiler.UrlImport,
            new WasmFuncType(new[] { WasmValueType.I32, WasmValueType.I32 }, new[] { WasmValueType.I32 }),
            call => MakeUrl(call, context));
        linker.DefineFunction(ScriptCompiler.RuntimeModule, ScriptCompiler.BigIntImport,
            new WasmFuncType(new[] { WasmValueType.I32, WasmValueType.I32 }, new[] { WasmValueType.I32 }),
            call => MakeBigInt(call, context));

        // the queue exists before the instance because the timer import is bound at link time
        var timers = new PriorityQueue<(int Timer, int Word, object? Mark), (double Due, long Order)>();
        long order = 0;
        int timerCount = compiled.Timers.Count;
        if (timerCount > 0)
        {
            linker.DefineFunction(ScriptCompiler.RuntimeModule, ScriptCompiler.TimerImport,
                new WasmFuncType(new[] { WasmValueType.I32, WasmValueType.F32 }, Array.Empty<WasmValueType>()),
                call => ArmTimer(call, context, options, timers, compiled.Timers, ref order));
        }
        // frame counted Delays wait in a queue of their own, keyed by the host's frame
        var frameTimers = new PriorityQueue<(int Timer, int Word, object? Mark), (ulong Frame, long Order)>();
        if (timerCount > 0)
        {
            linker.DefineFunction(ScriptCompiler.RuntimeModule, ScriptCompiler.TimerFramesImport,
                new WasmFuncType(new[] { WasmValueType.I32, WasmValueType.I32 }, Array.Empty<WasmValueType>()),
                call => ArmFrameTimer(call, context, options, frameTimers, timers, compiled.Timers, ref order));
        }
        linker.DefineFunction(ScriptCompiler.RuntimeModule, ScriptCompiler.RandomBelowImport,
            new WasmFuncType(new[] { WasmValueType.I32 }, new[] { WasmValueType.I32 }),
            call => call.SetI32(0, call.GetI32(0) > 1 ? context.Random.Next(call.GetI32(0)) : 0));
        // what a flow hands a Delay just before arming it, its carried values, read into things here so the handles
        // of the call that armed it can go - xlinka
        foreach (var timer in compiled.Timers)
        {
            if (timer.CarryImport is not { } carryImport)
                continue;
            var ports = timer.Carried;
            var owner = timer;
            linker.DefineFunction(ScriptCompiler.RuntimeModule, carryImport,
                new WasmFuncType(ports.SelectMany(p => p.Type.Lanes).ToArray(), Array.Empty<WasmValueType>()),
                host => context.KeepCarry(ReadCarried(host, ports, context), owner));
        }
        foreach (var answer in compiled.Awaits)
        {
            if (answer.CarryImport is not { } carryImport)
                continue;
            var ports = answer.Carried;
            var owner = answer;
            linker.DefineFunction(ScriptCompiler.RuntimeModule, carryImport,
                new WasmFuncType(ports.SelectMany(p => p.Type.Lanes).ToArray(), Array.Empty<WasmValueType>()),
                host => context.KeepCarry(ReadCarried(host, ports, context), owner));
        }
        DefineLocals(linker, compiled, context);

        if (compiled.SharedFlags.Count > 0)
        {
            var flags = compiled.SharedFlags;
            linker.DefineFunction(ScriptCompiler.RuntimeModule, ScriptCompiler.FlagGetImport,
                new WasmFuncType(new[] { WasmValueType.I32 }, new[] { WasmValueType.I32 }),
                call => call.SetI32(0, (uint)call.GetI32(0) < (uint)flags.Count && context.ReadSharedFlag(flags[call.GetI32(0)]) ? 1 : 0));
            linker.DefineFunction(ScriptCompiler.RuntimeModule, ScriptCompiler.FlagSetImport,
                new WasmFuncType(new[] { WasmValueType.I32, WasmValueType.I32 }, Array.Empty<WasmValueType>()),
                call =>
                {
                    if ((uint)call.GetI32(0) < (uint)flags.Count)
                        context.WriteSharedFlag(flags[call.GetI32(0)], call.GetI32(1) != 0);
                });
        }
        if (compiled.Stopwatches.Count > 0)
        {
            var watches = compiled.Stopwatches;
            linker.DefineFunction(ScriptCompiler.RuntimeModule, ScriptCompiler.WatchDoImport,
                new WasmFuncType(new[] { WasmValueType.I32, WasmValueType.I32 }, Array.Empty<WasmValueType>()),
                call =>
                {
                    if ((uint)call.GetI32(0) < (uint)watches.Count)
                        context.StopwatchDo(watches[call.GetI32(0)], call.GetI32(1));
                });
            linker.DefineFunction(ScriptCompiler.RuntimeModule, ScriptCompiler.WatchTimeImport,
                new WasmFuncType(new[] { WasmValueType.I32 }, new[] { WasmValueType.F64 }),
                call => call.SetF64(0, (uint)call.GetI32(0) < (uint)watches.Count ? context.StopwatchTime(watches[call.GetI32(0)]) : 0.0));
            linker.DefineFunction(ScriptCompiler.RuntimeModule, ScriptCompiler.WatchRunningImport,
                new WasmFuncType(new[] { WasmValueType.I32 }, new[] { WasmValueType.I32 }),
                call => call.SetI32(0, (uint)call.GetI32(0) < (uint)watches.Count && context.StopwatchRunning(watches[call.GetI32(0)]) ? 1 : 0));
        }
        linker.DefineFunction(ScriptCompiler.RuntimeModule, ScriptCompiler.NowImport,
            new WasmFuncType(Array.Empty<WasmValueType>(), new[] { WasmValueType.F64 }),
            call => call.SetF64(0, context.Now));
        linker.DefineFunction(ScriptCompiler.RuntimeModule, ScriptCompiler.LiveImport,
            new WasmFuncType(new[] { WasmValueType.I32 }, new[] { WasmValueType.I32 }),
            call => call.SetI32(0, context.GetLive(call.GetI32(0)) != null ? call.GetI32(0) : 0));
        linker.DefineFunction(ScriptCompiler.RuntimeModule, ScriptCompiler.EachCountImport,
            new WasmFuncType(new[] { WasmValueType.I32, WasmValueType.I32 }, new[] { WasmValueType.I32 }),
            call => call.SetI32(0, Math.Max(0, context.EachCount((EachSource)call.GetI32(0), context.GetHandle(call.GetI32(1))))));
        linker.DefineFunction(ScriptCompiler.RuntimeModule, ScriptCompiler.EachItemImport,
            new WasmFuncType(new[] { WasmValueType.I32, WasmValueType.I32, WasmValueType.I32 }, new[] { WasmValueType.I32 }),
            call => call.SetI32(0, context.AddHandle(context.EachItem((EachSource)call.GetI32(0), context.GetHandle(call.GetI32(1)), call.GetI32(2)))));
        linker.DefineFunction(ScriptCompiler.RuntimeModule, ScriptCompiler.EachQueryImport, ScriptCompiler.EachQueryType,
            call =>
            {
                Span<float> query = stackalloc float[FlowBuilder.MaxQueryLanes];
                for (int i = 0; i < query.Length; i++)
                    query[i] = call.GetF32(i + 1);
                call.SetI32(0, context.AddHandle(context.EachQuery((EachSource)call.GetI32(0), query)));
            });

        foreach (var overload in compiled.Imports)
        {
            if (!context.AllowsCapability(overload.Definition.Capability))
            {
                if (overload.Definition.Capability != Capability.Input)
                    throw new ScriptLinkException($"{overload.ImportName} needs {overload.Definition.Capability}, which this script may not use");
                // judged per flow, every flow holding it was placed on a machine so only a Display or another scripts
                // call can reach it here, and they get nothing - xlinka
                var refused = overload;
                linker.DefineFunction(ScriptCompiler.NodeModule, overload.ImportName, overload.ImportType!, call => RefuseCall(call, context, refused),
                    NodeOverload.HostFuel);
                continue;
            }
            linker.DefineFunction(ScriptCompiler.NodeModule, overload.ImportName, overload.ImportType!, overload.Invoker.Bind(context),
                NodeOverload.HostFuel);
        }

        foreach (var entry in compiled.NodeCalls)
        {
            var definition = entry.Overload.Definition;
            if (!context.AllowsCapability(definition.Capability))
                throw new ScriptLinkException($"{definition.Name} needs {definition.Capability}, which this script may not use");
            var run = entry.Overload.Invoker.Bind(context);
            string node = entry.NodeId;
            linker.DefineFunction(ScriptCompiler.NodeModule, entry.Import, entry.Overload.ImportType!, call =>
            {
                context.CallingNode = node;
                try
                {
                    run(call);
                }
                finally
                {
                    context.CallingNode = null;
                }
            }, NodeOverload.HostFuel);
        }

        foreach (var entry in compiled.MethodCalls)
        {
            var capability = entry.Overload.Definition.Capability;
            if (!context.AllowsCapability(capability))
                throw new ScriptLinkException($"calling a method needs {capability}, which this script may not use");
            var method = entry;
            if (method.Waits)
                linker.DefineFunction(ScriptCompiler.RuntimeModule, method.Import, method.ImportType, host => StartMethod(host, context, method));
            else
                linker.DefineFunction(ScriptCompiler.RuntimeModule, method.Import, method.ImportType, host => CallMethodNow(host, context, method));
        }

        foreach (var entry in compiled.ScriptCalls)
        {
            var capability = entry.Overload.Definition.Capability;
            if (!context.AllowsCapability(capability))
                throw new ScriptLinkException($"calling another script needs {capability}, which this script may not use");
            var call = entry;
            linker.DefineFunction(ScriptCompiler.RuntimeModule, call.Import, call.ImportType, host => StartScriptCall(host, context, call));
        }

        // waiting Function imports = a word for the next Delay or await, call begun and first stretch run out, an
        // argument read after a wait, and per Function its kept arguments and Return values - xlinka
        var begun = new List<int>();
        DefineLoops(linker, compiled, context, begun);
        linker.DefineFunction(ScriptCompiler.RuntimeModule, ScriptCompiler.WordImport,
            new WasmFuncType(new[] { WasmValueType.I32 }, Array.Empty<WasmValueType>()), host => context.SetWord(host.GetI32(0)));
        linker.DefineFunction(ScriptCompiler.RuntimeModule, ScriptCompiler.CallOpenImport,
            new WasmFuncType(new[] { WasmValueType.I32, WasmValueType.I32 }, new[] { WasmValueType.I32 }),
            host => host.SetI32(0, OpenCall(host, context, begun)));
        linker.DefineFunction(ScriptCompiler.RuntimeModule, ScriptCompiler.CallEndImport,
            new WasmFuncType(new[] { WasmValueType.I32 }, Array.Empty<WasmValueType>()), host => context.Awaits?.Settle(host.GetI32(0)));
        linker.DefineFunction(ScriptCompiler.RuntimeModule, ScriptCompiler.ArgumentImport,
            new WasmFuncType(new[] { WasmValueType.I32, WasmValueType.I32, WasmValueType.I32 }, new[] { WasmValueType.I64 }),
            host => ReadArgument(host, context));
        foreach (var function in compiled.Functions)
        {
            if (!function.Async)
                continue;
            var signature = function.Signature;
            linker.DefineFunction(ScriptCompiler.RuntimeModule, ScriptCompiler.FunctionDoneImportPrefix + function.Name,
                new WasmFuncType(new[] { WasmValueType.I32 }.Concat(signature.Outputs.SelectMany(p => p.Type.Lanes)).ToArray(), Array.Empty<WasmValueType>()),
                host => context.Awaits?.Finish(host.GetI32(0), ReadPorts(host, signature.Outputs, context)));
            linker.DefineFunction(ScriptCompiler.RuntimeModule, ScriptCompiler.FunctionKeepImportPrefix + function.Name,
                new WasmFuncType(new[] { WasmValueType.I32 }.Concat(signature.Inputs.SelectMany(p => p.Type.Lanes)).ToArray(), Array.Empty<WasmValueType>()),
                host => context.Awaits?.Keep(host.GetI32(0), ReadPorts(host, signature.Inputs, context)));
        }

        var instance = linker.Instantiate(module, new WasmInstanceLimits
        {
            MaxMemoryPages = options.MaxMemoryPages,
            MaxCallDepth = options.MaxCallDepth,
        });
        context.EndPinning();
        context.FailedFlag = instance.GetGlobal(ScriptCompiler.FailedExport);

        return new ScriptInstance(compiled, context, options, store, module, instance, timers) { _begun = begun, _frameTimers = frameTimers };
    }

    // a waiting loop opens a word under the flow's, keeps what its turns carry, hands out turn numbers and parks or
    // closes. the word goes in begun so a trap before it parks ends it -xlinka
    private static void DefineLoops(WasmLinker linker, CompileResult compiled, ScriptContextBase context, List<int> begun)
    {
        var i32 = WasmValueType.I32;
        linker.DefineFunction(ScriptCompiler.RuntimeModule, ScriptCompiler.LoopOpenImport,
            new WasmFuncType(new[] { i32, i32, i32, i32, i32, i32 }, new[] { i32 }),
            call =>
            {
                var awaits = context.Awaits ?? throw new ScriptLimitException("this script cannot wait on anything");
                int index = call.GetI32(0);
                if ((uint)index >= (uint)compiled.Loops.Count)
                    throw new ScriptLimitException($"no loop {index}");
                int handle = call.GetI32(5);
                object? of = handle != 0 ? context.GetHandle(handle) : null;
                if (context.Run != null)
                    context.Run.Kept = true;
                int word = awaits.OpenLoop(index, call.GetI32(1), call.GetI32(2), call.GetI32(3), call.GetI32(4), of, context.FlowMark, context.Run);
                begun.Add(word);
                call.SetI32(0, word);
            });
        linker.DefineFunction(ScriptCompiler.RuntimeModule, ScriptCompiler.LoopTurnImport, new WasmFuncType(new[] { i32 }, new[] { i32 }),
            call => call.SetI32(0, context.Awaits?.LoopTurn(call.GetI32(0)) ?? -2));
        linker.DefineFunction(ScriptCompiler.RuntimeModule, ScriptCompiler.LoopParkImport, new WasmFuncType(new[] { i32 }, new[] { i32 }),
            call => call.SetI32(0, context.Awaits?.LoopPark(call.GetI32(0)) != false ? 1 : 0));
        linker.DefineFunction(ScriptCompiler.RuntimeModule, ScriptCompiler.LoopCloseImport, new WasmFuncType(new[] { i32 }, Array.Empty<WasmValueType>()),
            call => context.Awaits?.CloseLoop(call.GetI32(0)));
        linker.DefineFunction(ScriptCompiler.RuntimeModule, ScriptCompiler.LoopIntImport, new WasmFuncType(new[] { i32, i32 }, new[] { i32 }),
            call => call.SetI32(0, context.Awaits?.LoopInt(call.GetI32(0), call.GetI32(1)) ?? 0));
        linker.DefineFunction(ScriptCompiler.RuntimeModule, ScriptCompiler.LoopOfImport, new WasmFuncType(new[] { i32 }, new[] { i32 }),
            call => call.SetI32(0, context.Awaits?.LoopOf(call.GetI32(0)) is { } of ? context.AddHandle(of) : 0));
        linker.DefineFunction(ScriptCompiler.RuntimeModule, ScriptCompiler.LoopParentImport, new WasmFuncType(new[] { i32 }, new[] { i32 }),
            call => call.SetI32(0, context.Awaits?.LoopParent(call.GetI32(0)) ?? 0));
        foreach (var loop in compiled.Loops)
        {
            if (loop.OutImport is { } output)
            {
                var gives = loop.Outputs;
                int lanes = 1;
                foreach (var port in gives)
                    lanes += port.Type.LaneCount;
                int failedLane = lanes;
                linker.DefineFunction(ScriptCompiler.RuntimeModule, output,
                    new WasmFuncType(new[] { i32 }.Concat(gives.SelectMany(p => p.Type.Lanes)).Append(i32).ToArray(), Array.Empty<WasmValueType>()),
                    call => context.Awaits?.KeepOut(call.GetI32(0), ReadPorts(call, gives, context), call.GetI32(failedLane) != 0));
            }
            if (loop.KeepImport is not { } keep)
                continue;
            var ports = loop.Carried;
            linker.DefineFunction(ScriptCompiler.RuntimeModule, keep,
                new WasmFuncType(new[] { i32 }.Concat(ports.SelectMany(p => p.Type.Lanes)).ToArray(), Array.Empty<WasmValueType>()),
                call => context.Awaits?.KeepLoop(call.GetI32(0), ReadCarried(call, ports, context, from: 1)));
        }
        linker.DefineFunction(ScriptCompiler.RuntimeModule, ScriptCompiler.AmbientImport, new WasmFuncType(Array.Empty<WasmValueType>(), new[] { i32 }),
            call => call.SetI32(0, context.TakeAmbient()));
    }

    // a Local Value read and written in the running flow's run. with no run, a Display outside any flow, it reads what
    // a run starts from and a write goes nowhere - xlinka
    private static void DefineLocals(WasmLinker linker, CompileResult compiled, ScriptContextBase context)
    {
        var locals = compiled.Locals;
        for (int i = 0; i < locals.Count; i++)
        {
            int slot = i;
            var local = locals[i];
            var type = local.Type;
            var lanes = type.Lanes.ToArray();
            if (type.IsHandle)
            {
                linker.DefineFunction(ScriptCompiler.RuntimeModule, local.GetImport, new WasmFuncType(Array.Empty<WasmValueType>(), lanes),
                    call =>
                    {
                        object? thing = context.Run is { } run ? run.ReadThing(slot)
                            : local.InitialBinding >= 0 ? context.GetHandle(local.InitialBinding + 1) : local.InitialThing;
                        call.SetI32(0, thing != null ? context.AddHandle(thing) : 0);
                    });
                linker.DefineFunction(ScriptCompiler.RuntimeModule, local.SetImport, new WasmFuncType(lanes, Array.Empty<WasmValueType>()),
                    call =>
                    {
                        if (context.Run is { } run)
                            run.WriteThing(slot, call.GetI32(0) != 0 ? context.GetHandle(call.GetI32(0)) : null);
                    });
                continue;
            }
            linker.DefineFunction(ScriptCompiler.RuntimeModule, local.GetImport, new WasmFuncType(Array.Empty<WasmValueType>(), lanes),
                call =>
                {
                    var held = context.Run is { } run ? run.ReadLanes(slot) : local.InitialLanes;
                    for (int lane = 0; lane < held.Length; lane++)
                        call.SetRaw(lane, held[lane]);
                });
            linker.DefineFunction(ScriptCompiler.RuntimeModule, local.SetImport, new WasmFuncType(lanes, Array.Empty<WasmValueType>()),
                call =>
                {
                    if (context.Run is not { } run)
                        return;
                    var held = run.WriteLanes(slot);
                    for (int lane = 0; lane < held.Length; lane++)
                        held[lane] = call.GetRaw(lane);
                });
        }
    }

    // a fresh run for a flow an event or another script starts, null when the graph has no Local Value
    private ScriptRun? NewRun()
    {
        if (Compiled.Locals.Count == 0)
            return null;
        var spare = _spareRun;
        if (spare == null)
            return new ScriptRun(Compiled.Locals, Context);
        _spareRun = null;
        spare.Reset();
        return spare;
    }

    // one kept back is all back to back flows need, a run a wait kept stays with that wait
    private ScriptRun? _spareRun;

    private void Done(ScriptRun? run)
    {
        if (run != null && !run.Kept)
            _spareRun = run;
    }

    private static void RefuseCall(WasmHostCall call, ScriptContextBase context, NodeOverload overload)
    {
        bool action = overload.Definition.Kind == NodeKind.Action;
        if (action)
            context.BeginAction();
        context.Fail($"{overload.Definition.Name} only answers on a person's own machine");
        if (action)
            context.EndAction();
        for (int i = 0; i < overload.ImportType!.Results.Length; i++)
            call.SetRaw(i, 0);
    }

    // fixed at start, a graph's module never grows its memory
    public long MemorySize => _instance.MemorySize;

    public IEnumerable<ScriptEventEntry> Events
    {
        get
        {
            foreach (var (entry, _) in _events.Values)
                yield return entry;
        }
    }

    public bool IsActed(string nodeId) => _events.TryGetValue(nodeId, out var target) && target.Entry.Overload.Definition.IsActed;

    public bool IsChosen(string nodeId) => _events.TryGetValue(nodeId, out var target) && target.Entry.Overload.Definition.IsChosen;

    public ScriptCallResult Raise(string nodeId, ReadOnlySpan<ulong> payload)
    {
        if (!_events.TryGetValue(nodeId, out var target))
            return LastResult = new ScriptCallResult(ScriptCallStatus.NoSuchEvent, nodeId, "no such event node", 0);
        var run = NewRun();
        LastResult = Invoke(target.Function, payload, run: run);
        Done(run);
        return LastResult;
    }

    // payload struct turned into lanes in its declared order
    public ScriptCallResult Raise<T>(string nodeId, in T payload) where T : struct
    {
        if (!_events.TryGetValue(nodeId, out var target))
            return LastResult = new ScriptCallResult(ScriptCallStatus.NoSuchEvent, nodeId, "no such event node", 0);
        if (target.Entry.PayloadType != typeof(T))
            return LastResult = new ScriptCallResult(ScriptCallStatus.NoSuchEvent, nodeId, $"{nodeId} takes {target.Entry.PayloadType.Name}", 0);
        var run = NewRun();
        LastResult = Invoke(target.Function, Encode(target.Entry, payload), run: run);
        Done(run);
        return LastResult;
    }

    // event nodes per payload type in graph order, cached per type, the update event is raised on every script every frame
    private readonly Dictionary<Type, (ScriptEventEntry Entry, WasmFunction Function)[]> _eventsByType = new();

    private (ScriptEventEntry Entry, WasmFunction Function)[] EventsOf(Type payloadType)
    {
        if (_eventsByType.TryGetValue(payloadType, out var found))
            return found;
        var list = new List<(ScriptEventEntry, WasmFunction)>();
        foreach (var pair in _events.Values)
        {
            if (pair.Entry.PayloadType == payloadType)
                list.Add(pair);
        }
        found = list.ToArray();
        _eventsByType[payloadType] = found;
        return found;
    }

    // payload re-lowered per node since a call releases handles it didnt keep. stops at the first unclean run
    public ScriptCallResult RaiseEach<T>(in T payload, ScriptCallResult none) where T : struct
    {
        var last = none;
        long fuel = 0;
        foreach (var (entry, function) in EventsOf(typeof(T)))
        {
            var run = NewRun();
            last = LastResult = Invoke(function, Encode(entry, payload), run: run);
            Done(run);
            fuel += last.FuelUsed;
            if (!last.Ok)
                break;
        }
        return fuel == last.FuelUsed ? last : last with { FuelUsed = fuel };
    }

    // returns how many ran without a fault
    public int RaiseAll<T>(in T payload) where T : struct
    {
        int ok = 0;
        foreach (var (entry, function) in _events.Values)
        {
            if (entry.PayloadType != typeof(T))
                continue;
            var run = NewRun();
            LastResult = Invoke(function, Encode(entry, payload), run: run);
            Done(run);
            if (LastResult.Ok)
                ok++;
        }
        return ok;
    }

    private PriorityQueue<(int Timer, int Word, object? Mark), (ulong Frame, long Order)> _frameTimers = new();

    public int PendingTimers => _timers.Count + _frameTimers.Count;

    // timers armed during the run wait for the next take so Delay 0 is one frame, never a loop inside one. frame counted
    // ones come due by the host's frame - xlinka
    public void TakeDueTimers(double now, List<(int Timer, int Word, object? Mark)> due)
    {
        while (_timers.TryPeek(out _, out var when) && when.Due <= now)
            due.Add(_timers.Dequeue());
        if (_frameTimers.Count == 0)
            return;
        ulong frame = Context.Frame;
        while (_frameTimers.TryPeek(out _, out var at) && at.Frame <= frame)
            due.Add(_frameTimers.Dequeue());
    }

    // runs what follows the timer's Delay, in the call it was armed in, with what its flow carried, which the host
    // handed back through Context.Resume just before. one armed in a call that is gone runs nothing - xlinka
    public ScriptCallResult RunTimer(int timer, int word = 0)
    {
        var carry = Context.TakeResumed();
        if ((uint)timer >= (uint)_timerFunctions.Length)
            return LastResult = new ScriptCallResult(ScriptCallStatus.NoSuchEvent, null, $"no timer {timer}", 0);
        var entry = Compiled.Timers[timer];
        if (Context.Awaits is { } awaits && !awaits.Resume(word))
            return LastResult = new ScriptCallResult(ScriptCallStatus.NoSuchEvent, entry.NodeId, "its call is over", 0);
        int carried = 0;
        foreach (var port in entry.Carried)
            carried += port.Type.LaneCount;
        var lanes = carried == 0 && !entry.CarriesWord ? Array.Empty<ulong>() : new ulong[carried + (entry.CarriesWord ? 1 : 0)];
        int lane = 0;
        foreach (var port in entry.Carried)
        {
            LaneCodec.Write(port.Type, carry?.ValueFor(port), lanes.AsSpan(lane, port.Type.LaneCount), Context);
            lane += port.Type.LaneCount;
        }
        if (entry.CarriesWord)
            lanes[^1] = LaneCodec.FromInt(word);
        return LastResult = Invoke(_timerFunctions[timer], lanes, word, carry?.Run ?? NewRun(), settles: true);
    }

    // after a flow of a waiting Function call, the call ends if that was its last flow or it trapped. a loop's word gets
    // looked at again - xlinka
    private ScriptCallResult RunOn(int word, ScriptCallResult result)
    {
        if (word != 0 && Context.Awaits is { } awaits)
        {
            if (result.Status is ScriptCallStatus.Trap or ScriptCallStatus.OutOfFuel or ScriptCallStatus.OutOfTime)
                awaits.Fault(word, result.Message ?? result.Status.ToString());
            else
                awaits.Settle(word);
        }
        return result;
    }

    public void TakeAnswers(List<ScriptAnswer> into) => Context.Awaits?.Take(into);

    // take only when about to run, one still waiting at a live graph swap goes to the new instance
    public bool TryTakeAnswer(out ScriptAnswer answer)
    {
        answer = default;
        return Context.Awaits?.TryTake(out answer) == true;
    }

    public int WaitingAnswers => Context.Awaits?.Waiting ?? 0;

    public int PendingAwaits => Context.Awaits is { } awaits ? awaits.Out + awaits.Waiting : 0;

    public ScriptCallResult RunAnswer(in ScriptAnswer answer)
    {
        if (!_answers.TryGetValue((answer.NodeId, answer.Exit), out var target))
            return LastResult = new ScriptCallResult(ScriptCallStatus.NoSuchEvent, answer.NodeId, $"no answer {answer.Exit} on {answer.NodeId}", 0);
        if (answer.Payload.GetType() != target.Entry.PayloadType)
            return LastResult = new ScriptCallResult(ScriptCallStatus.NoSuchEvent, answer.NodeId, $"{answer.NodeId} answers with {target.Entry.PayloadType.Name}", 0);
        // a graph swapped in since the call may give this node other ports
        if (answer.Payload is CallAnswer values && target.Entry.Overload.FunctionSignature?.Canonical != values.Signature)
            return LastResult = new ScriptCallResult(ScriptCallStatus.NoSuchEvent, answer.NodeId, $"{answer.NodeId} was called with other ports", 0);
        var carry = Context.TakeResumed();
        if (Context.Awaits is { } awaits && !awaits.Resume(answer.Word))
            return LastResult = new ScriptCallResult(ScriptCallStatus.NoSuchEvent, answer.NodeId, "its call is over", 0);
        var ports = target.Entry.Carried;
        int carriedLanes = 0;
        foreach (var port in ports)
            carriedLanes += port.Type.LaneCount;
        int extra = carriedLanes + (target.Entry.CarriesWord ? 1 : 0);
        var lanes = answer.Payload is CallAnswer called
            ? EncodeValues(target.Entry.Overload.Outputs, called.Values, extra)
            : Encode(target.Entry.Overload, target.Entry.PayloadType, answer.Payload, extra);
        int lane = lanes.Length - extra;
        foreach (var port in ports)
        {
            LaneCodec.Write(port.Type, carry?.ValueFor(port), lanes.AsSpan(lane, port.Type.LaneCount), Context);
            lane += port.Type.LaneCount;
        }
        if (target.Entry.CarriesWord)
            lanes[^1] = LaneCodec.FromInt(answer.Word);
        return LastResult = Invoke(target.Function, lanes, answer.Word, carry?.Run ?? NewRun(), settles: true);
    }

    public ScriptCallResult CallFunction(string name, IReadOnlyList<object?> arguments, CallTicket answer, string described)
    {
        if (!_functions.TryGetValue(name, out var target))
        {
            answer.Fail($"no function {name}");
            return LastResult = new ScriptCallResult(ScriptCallStatus.NoSuchEvent, null, $"no function {name}", 0);
        }
        if (!target.Entry.Async)
        {
            var result = CallFunction(name, arguments, out var outputs);
            if (result.Ok)
                answer.Return(outputs);
            else
                answer.Fail($"{described} failed: {result.Message ?? result.Status.ToString()}");
            return result;
        }
        var signature = target.Entry.Signature;
        if (arguments.Count != signature.Inputs.Count || Context.Awaits is not { } awaits)
        {
            answer.Fail($"{described} could not be called");
            return LastResult = new ScriptCallResult(ScriptCallStatus.NoSuchEvent, target.Entry.NodeId, $"{name} could not be called", 0);
        }
        int word = awaits.Begin(answer, signature, described);
        var lanes = EncodeValues(signature.Inputs, arguments, extra: 2);
        lanes[^1] = LaneCodec.FromInt(word);
        return LastResult = Invoke(target.Function, lanes, word, NewRun(), settles: true);
    }

    // objects cross as themselves with a handle in each table so lists and dictionaries end up shared by reference
    // outputs read before this calls handles release - xlinka
    public ScriptCallResult CallFunction(string name, IReadOnlyList<object?> arguments, out object?[] outputs)
    {
        outputs = Array.Empty<object?>();
        if (!_functions.TryGetValue(name, out var target))
            return LastResult = new ScriptCallResult(ScriptCallStatus.NoSuchEvent, null, $"no function {name}", 0);
        if (target.Entry.Async)
            return LastResult = new ScriptCallResult(ScriptCallStatus.NoSuchEvent, target.Entry.NodeId, $"{name} waits, so it answers a ticket later", 0);
        var signature = target.Entry.Signature;
        if (arguments.Count != signature.Inputs.Count)
            return LastResult = new ScriptCallResult(ScriptCallStatus.NoSuchEvent, target.Entry.NodeId,
                $"{name} takes {signature.Inputs.Count} argument(s), {arguments.Count} given", 0);
        if (_running > 0)
            return LastResult = CallFunctionInside(target.Function, EncodeValues(signature.Inputs, arguments, extra: 1),
                new ulong[LaneCount(signature.Outputs)], signature, out outputs);
        // an outermost call reuses its function's lane arrays, the wasm call copies its arguments in as it starts and the
        // results are read before this returns, so nothing holds them after - xlinka
        if (!_callLanes.TryGetValue(name, out var held))
            _callLanes[name] = held = (new ulong[LaneCount(signature.Inputs) + 1], new ulong[LaneCount(signature.Outputs)]);
        var lanes = held.Lanes;
        var results = held.Results;
        Array.Clear(lanes);
        Array.Clear(results);
        EncodeInto(signature.Inputs, arguments, lanes);
        long fuel = _options.FuelPerCall;
        Context.ResetFailures();
        var outside = Context.Run;
        var run = NewRun();
        Context.Run = run;
        _running++;
        try
        {
            long deadline = Environment.TickCount64 + _options.MaxCallMilliseconds;
            long left = _store.Invoke(target.Function, lanes, results, fuel, _options.MaxCallDepth, deadline);
            outputs = DecodeValues(signature.Outputs, results);
            return LastResult = new ScriptCallResult(ScriptCallStatus.Ok, null, null, fuel - left);
        }
        catch (WasmTrapException trap)
        {
            return LastResult = Faulted(trap, fuel);
        }
        finally
        {
            _running--;
            Context.Run = outside;
            CollectHandles();
            Done(run);
        }
    }

    // Reentrant function calls share the outer budget, restore its state and release only their own handles after reading outputs. - xlinka
    private ScriptCallResult CallFunctionInside(WasmFunction function, ulong[] lanes, ulong[] results, FunctionSignature signature, out object?[] outputs)
    {
        outputs = Array.Empty<object?>();
        var state = Context.SaveCallState();
        int made = Context.LiveCount;
        int[]? begunOutside = _begun.Count > 0 ? _begun.ToArray() : null;
        _begun.Clear();
        Context.TakeWord();
        Context.TakeCarry();
        Context.ResetFailures();
        var run = NewRun();
        Context.Run = run;
        long fuel = _options.FuelPerCall;
        _running++;
        try
        {
            long left = _store.Invoke(function, lanes, results, fuel, _options.MaxCallDepth);
            outputs = DecodeValues(signature.Outputs, results);
            return new ScriptCallResult(ScriptCallStatus.Ok, null, null, Math.Max(0, fuel - left));
        }
        catch (WasmTrapException trap)
        {
            return Faulted(trap, fuel);
        }
        finally
        {
            _running--;
            _begun.Clear();
            if (begunOutside != null)
                _begun.AddRange(begunOutside);
            CollectHandles(made);
            Context.RestoreCallState(state);
            Done(run);
        }
    }

    // stopping for good, outstanding awaits get cancelled and returned results dropped
    public void StopAwaits() => Context.Awaits?.Stop();

    // one no-flow Display, results go into its globals
    public ScriptCallResult RunDisplay(string nodeId)
    {
        if (!_showFunctions.TryGetValue(nodeId, out var function))
            return LastResult = new ScriptCallResult(ScriptCallStatus.NoSuchEvent, nodeId, $"no display {nodeId}", 0);
        return LastResult = Invoke(function, ReadOnlySpan<ulong>.Empty);
    }

    public bool HasDrives => _drivesFunction != null;

    // computes every drive's value into its globals
    public ScriptCallResult RunDrives()
    {
        if (_drivesFunction == null)
            return LastResult = new ScriptCallResult(ScriptCallStatus.NoSuchEvent, null, "no drives", 0);
        if (_driveSources != null)
        {
            for (int i = 0; i < _driveSources.Length; i++)
                _driveSeen![i] = _driveSources[i].RawValue;
        }
        bool record = _driveSources != null && Compiled.DrivesRead;
        if (record)
            Context.BeginRecording();
        ScriptCallResult result;
        bool settled;
        try
        {
            result = LastResult = Invoke(_drivesFunction, ReadOnlySpan<ulong>.Empty);
        }
        finally
        {
            settled = !record || Context.EndRecording();
        }
        _drivesRan = result.Ok && settled;
        return result;
    }

    public bool DrivesCurrent
    {
        get
        {
            if (_driveSources == null || !_drivesRan)
                return false;
            for (int i = 0; i < _driveSources.Length; i++)
            {
                if (_driveSources[i].RawValue != _driveSeen![i])
                    return false;
            }
            return !Compiled.DrivesRead || Context.ReadsCurrent();
        }
    }

    public bool DriveOn(int index) => _driveOn[index] is not { } on || LaneCodec.ToInt(on.RawValue) != 0;

    public void ReadDriveLanes(int index, Span<ulong> into)
    {
        var globals = _driveGlobals[index];
        for (int i = 0; i < globals.Length && i < into.Length; i++)
            into[i] = globals[i].RawValue;
    }

    public object? DecodeDrive(int index, ReadOnlySpan<ulong> lanes) => LaneCodec.Read(Compiled.Drives[index].ValueType, lanes, Context);

    // the boxed read made a box plus one per number for every drive whose value moved, every frame. music bars
    // wobble every frame so a few hundred drives was a steady pile of garbage -xlinka
    private readonly ulong[] _driveLanes = new ulong[16];

    // a drive's value as the field's own type, no box. false when the field takes another type than the drive gives
    public bool TryDecodeDrive<T>(int index, ReadOnlySpan<ulong> lanes, out T value)
    {
        if (Compiled.Drives[index].ValueType.ClrType != typeof(T) || lanes.Length > _driveLanes.Length || TypedLanes<T>.Read is not { } read)
        {
            value = default!;
            return false;
        }
        lanes.CopyTo(_driveLanes);
        value = read(_driveLanes, Context);
        return true;
    }

    // built once per value type, same conversions the node calls use so the bits match
    private static class TypedLanes<T>
    {
        public static readonly Func<ulong[], ScriptContextBase, T>? Read = Build();

        private static Func<ulong[], ScriptContextBase, T>? Build()
        {
            try
            {
                var type = ScriptTypes.Get(typeof(T));
                if (type.IsHandle)
                    return null;
                var lanes = System.Linq.Expressions.Expression.Parameter(typeof(ulong[]), "lanes");
                var context = System.Linq.Expressions.Expression.Parameter(typeof(ScriptContextBase), "context");
                var body = NodeInvoker.Decode(type, lanes, 0, context);
                if (body.Type != typeof(T))
                    body = System.Linq.Expressions.Expression.Convert(body, typeof(T));
                return System.Linq.Expressions.Expression.Lambda<Func<ulong[], ScriptContextBase, T>>(body, lanes, context).Compile();
            }
            catch (Exception)
            {
                return null;
            }
        }
    }

    // times flow has left by the exit Compiled.Traces[index] names, since this instance began
    public int ReadTrace(int index)
    {
        var traces = _traces ??= FindTraces();
        if ((uint)index >= (uint)traces.Length)
            return 0;
        int count = 0;
        foreach (var counter in traces[index])
            count += LaneCodec.ToInt(counter.RawValue);
        return count;
    }

    private WasmGlobal[][] FindTraces()
    {
        var traces = new WasmGlobal[Compiled.Traces.Count][];
        for (int i = 0; i < traces.Length; i++)
        {
            var entry = Compiled.Traces[i];
            var counters = new WasmGlobal[1 + entry.Also.Count];
            for (int c = 0; c < counters.Length; c++)
            {
                int global = c == 0 ? entry.Global : entry.Also[c - 1];
                counters[c] = _instance.GetGlobal(global) ?? throw new ScriptLinkException($"module has no global {global}");
            }
            traces[i] = counters;
        }
        return traces;
    }

    // read straight from the variable's globals
    public object? ReadVariable(string nodeId)
    {
        if (!_variables.TryGetValue(nodeId, out var globals))
            return null;
        var type = Compiled.Variables.First(v => v.NodeId == nodeId).Type;
        var lanes = new ulong[globals.Length];
        for (int i = 0; i < lanes.Length; i++)
            lanes[i] = globals[i].RawValue;
        return LaneCodec.Read(type, lanes, Context);
    }

    public bool WriteVariable(string nodeId, object? value)
    {
        if (!_variables.TryGetValue(nodeId, out var globals))
            return false;
        var type = Compiled.Variables.First(v => v.NodeId == nodeId).Type;
        var lanes = new ulong[globals.Length];
        LaneCodec.Write(type, value, lanes, Context);
        for (int i = 0; i < lanes.Length; i++)
            globals[i].SetRawValue(lanes[i]);
        return true;
    }

    // handles carry as the underlying objects, each instance numbers its own
    public int AdoptStoredValues(ScriptInstance previous)
    {
        int adopted = 0;
        foreach (var variable in Compiled.Variables)
        {
            ScriptVariableEntry? match = null;
            foreach (var old in previous.Compiled.Variables)
            {
                if (old.Name == variable.Name && old.Type == variable.Type)
                {
                    match = old;
                    break;
                }
            }
            if (match != null && WriteVariable(variable.NodeId, previous.ReadVariable(match.NodeId)))
                adopted++;
        }
        return adopted;
    }

    // outstanding awaits only, for a group merged into this one whose other flow state means nothing here
    public void AdoptAwaits(ScriptInstance previous)
    {
        if (Context.Awaits is { } awaits && previous.Context.Awaits is { } before)
            awaits.Absorb(before);
    }

    // Once, Toggle, Cooldown state moves to the node of the same id and kind. waiting Delays keep the due time
    // outstanding awaits resolve here. returns how many carried over - xlinka
    public int AdoptFlowState(ScriptInstance previous)
    {
        int adopted = 0;
        if (Context.Awaits is { } awaits && previous.Context.Awaits is { } before)
        {
            adopted += before.Out + before.Waiting;
            awaits.Absorb(before);
        }
        foreach (var (nodeId, (kind, globals)) in _memory)
        {
            if (previous._memory.TryGetValue(nodeId, out var old) && old.Kind == kind && old.Globals.Length == globals.Length)
            {
                for (int g = 0; g < globals.Length; g++)
                    globals[g].SetRawValue(old.Globals[g].RawValue);
                adopted++;
            }
        }

        if ((previous._timers.Count == 0 && previous._frameTimers.Count == 0) || Compiled.Timers.Count == 0)
            return adopted;
        var byNode = new Dictionary<string, int>(StringComparer.Ordinal);
        for (int i = 0; i < Compiled.Timers.Count; i++)
            byNode[Compiled.Timers[i].NodeId] = i;
        foreach (var ((timer, word, mark), at) in previous._frameTimers.UnorderedItems)
        {
            if ((uint)timer < (uint)previous.Compiled.Timers.Count && byNode.TryGetValue(previous.Compiled.Timers[timer].NodeId, out int mine))
            {
                _frameTimers.Enqueue((mine, word, mark), at);
                adopted++;
            }
        }
        var waiting = new List<(int Timer, int Word, object? Mark, double Due, long Order)>();
        foreach (var ((timer, word, mark), when) in previous._timers.UnorderedItems)
        {
            if ((uint)timer < (uint)previous.Compiled.Timers.Count && byNode.TryGetValue(previous.Compiled.Timers[timer].NodeId, out int mine))
                waiting.Add((mine, word, mark, when.Due, when.Order));
        }
        waiting.Sort((a, b) => a.Due != b.Due ? a.Due.CompareTo(b.Due) : a.Order.CompareTo(b.Order));
        long order = long.MinValue;
        foreach (var (timer, word, mark, due, _) in waiting)
        {
            _timers.Enqueue((timer, word, mark), (due, order++));
            adopted++;
        }
        return adopted;
    }

    public bool Handles(Type payloadType)
    {
        foreach (var (entry, _) in _events.Values)
        {
            if (entry.PayloadType == payloadType)
                return true;
        }
        return false;
    }

    // Nested calls save outer state, share fuel/time and release only their own handles. A trap ends the waiting Function before its child work. - xlinka
    private int _running;

    public bool InCall => _running > 0;

    // settles = the flow ran in a waiting call or loop, looked at once its done. a loop that came ready runs its
    // next turn after the outermost call, each its own call so a loop waiting every turn never builds up depth - xlinka
    private ScriptCallResult Invoke(WasmFunction function, ReadOnlySpan<ulong> payload, int word = 0, ScriptRun? run = null, bool settles = false)
    {
        if (_running > 0)
        {
            var inside = InvokeInside(function, payload, word, run);
            return settles ? RunOn(word, inside) : inside;
        }
        _running++;
        try
        {
            var result = InvokeOutermost(function, payload, word, run);
            if (settles)
                result = RunOn(word, result);
            return Context.Awaits is { HasReady: true } ? NextTurns(result) : result;
        }
        finally
        {
            _running--;
        }
    }

    // the first fault wins the result, fuel adds up
    private ScriptCallResult NextTurns(ScriptCallResult result)
    {
        long fuel = result.FuelUsed;
        while (Context.Awaits is { } awaits && awaits.TakeReady(out int word, out var loop))
        {
            if (loop == null || (uint)loop.Index >= (uint)_turnFunctions.Length)
            {
                awaits.CloseLoop(word);
                continue;
            }
            var entry = Compiled.Loops[loop.Index];
            var ports = entry.Carried;
            bool after = entry.TurnExport == null;
            int count = 2;
            if (after)
                count += LaneCount(entry.Outputs) + 1;
            foreach (var port in ports)
                count += port.Type.LaneCount;
            var lanes = new ulong[count];
            int lane = 0;
            if (after)
            {
                for (int i = 0; i < entry.Outputs.Count; i++)
                {
                    var type = entry.Outputs[i].Type;
                    LaneCodec.Write(type, i < loop.Out.Length ? loop.Out[i] : null, lanes.AsSpan(lane, type.LaneCount), Context);
                    lane += type.LaneCount;
                }
                lanes[lane++] = loop.Failed ? 1UL : 0UL;
            }
            for (int i = 0; i < ports.Count; i++)
            {
                LaneCodec.Write(ports[i].Type, i < loop.Carried.Length ? loop.Carried[i] : null, lanes.AsSpan(lane, ports[i].Type.LaneCount), Context);
                lane += ports[i].Type.LaneCount;
            }
            lanes[^1] = LaneCodec.FromInt(after ? awaits.LoopParent(word) : word);
            Context.RestoreFlowMark(loop.Mark);
            var turned = InvokeOutermost(after ? _doneFunctions[loop.Index]! : _turnFunctions[loop.Index], lanes, word, loop.Run);
            if (after)
                awaits.CloseLoop(word);
            fuel += turned.FuelUsed;
            if (result.Ok && !turned.Ok)
                result = turned;
        }
        return fuel == result.FuelUsed ? result : result with { FuelUsed = fuel };
    }

    // a waiting loop that came ready with no call to run it after, an answer given up on another thread
    public bool HasReadyTurns => Context.Awaits?.HasReady == true;

    public ScriptCallResult RunReadyTurns()
    {
        if (_running > 0 || !HasReadyTurns)
            return new ScriptCallResult(ScriptCallStatus.Ok, null, null, 0);
        _running++;
        try
        {
            return LastResult = NextTurns(new ScriptCallResult(ScriptCallStatus.Ok, null, null, 0));
        }
        finally
        {
            _running--;
        }
    }

    private ScriptCallResult InvokeInside(WasmFunction function, ReadOnlySpan<ulong> payload, int word, ScriptRun? run)
    {
        var state = Context.SaveCallState();
        int made = Context.LiveCount;
        int[]? begunOutside = _begun.Count > 0 ? _begun.ToArray() : null;
        _begun.Clear();
        Context.TakeWord();
        Context.TakeCarry();
        Context.ResetFailures();
        Context.Run = run;
        long fuel = _options.FuelPerCall;
        _running++;
        try
        {
            long left = _store.Invoke(function, payload, Span<ulong>.Empty, fuel, _options.MaxCallDepth);
            return new ScriptCallResult(ScriptCallStatus.Ok, null, null, Math.Max(0, fuel - left));
        }
        catch (WasmTrapException trap)
        {
            var result = Faulted(trap, fuel);
            string reason = result.Message ?? result.Status.ToString();
            Context.Awaits?.Fault(word, reason);
            foreach (int begun in _begun)
                Context.Awaits?.Fault(begun, reason, onlyIfIdle: true);
            return result;
        }
        finally
        {
            _running--;
            _begun.Clear();
            if (begunOutside != null)
                _begun.AddRange(begunOutside);
            CollectHandles(made);
            Context.RestoreCallState(state);
        }
    }

    private ScriptCallResult InvokeOutermost(WasmFunction function, ReadOnlySpan<ulong> payload, int word, ScriptRun? run)
    {
        long fuel = _options.FuelPerCall;
        _begun.Clear();
        Context.TakeWord();
        Context.TakeCarry();
        Context.ResetFailures();
        Context.Run = run;
        try
        {
            long deadline = Environment.TickCount64 + _options.MaxCallMilliseconds;
            long left = _store.Invoke(function, payload, Span<ulong>.Empty, fuel, _options.MaxCallDepth, deadline);
            return new ScriptCallResult(ScriptCallStatus.Ok, null, null, fuel - left);
        }
        catch (WasmTrapException trap)
        {
            var result = Faulted(trap, fuel);
            string reason = result.Message ?? result.Status.ToString();
            Context.Awaits?.Fault(word, reason);
            // a waiting Function call begun in a call that trapped, with nothing under way, never returns
            foreach (int begun in _begun)
                Context.Awaits?.Fault(begun, reason, onlyIfIdle: true);
            return result;
        }
        finally
        {
            _begun.Clear();
            CollectHandles();
        }
    }

    private List<int> _begun = new();

    private static int OpenCall(WasmHostCall call, ScriptContextBase context, List<int> begun)
    {
        var awaits = context.Awaits ?? throw new ScriptLimitException("this script cannot wait on anything");
        var ticket = (CallTicket)awaits.Open(call.GetI32(0), call.GetI32(1));
        int word = awaits.Begin(ticket, ticket.Signature, ticket.NodeId);
        begun.Add(word);
        return word;
    }

    private static void ReadArgument(WasmHostCall call, ScriptContextBase context)
    {
        ScriptType? type = null;
        var value = context.Awaits?.Argument(call.GetI32(0), call.GetI32(1), out type);
        ulong raw = 0;
        if (type != null)
        {
            Span<ulong> lanes = stackalloc ulong[16];
            int lane = call.GetI32(2);
            LaneCodec.Write(type, value, lanes[..type.LaneCount], context);
            raw = (uint)lane < (uint)type.LaneCount ? lanes[lane] : 0;
        }
        call.SetRaw(0, raw);
    }

    private static object?[] ReadCarried(WasmHostCall call, IReadOnlyList<ScriptCarried> ports, ScriptContextBase context, int from = 0)
    {
        var values = new object?[ports.Count];
        Span<ulong> raw = stackalloc ulong[16];
        int lane = from;
        for (int i = 0; i < ports.Count; i++)
        {
            var type = ports[i].Type;
            for (int l = 0; l < type.LaneCount; l++)
                raw[l] = call.GetRaw(lane + l);
            values[i] = LaneCodec.Read(type, raw[..type.LaneCount], context);
            lane += type.LaneCount;
        }
        return values;
    }

    // port values from an import's lanes after its word, resolved in this instance's table
    private static object?[] ReadPorts(WasmHostCall call, IReadOnlyList<NodePort> ports, ScriptContextBase context)
    {
        var values = new object?[ports.Count];
        Span<ulong> raw = stackalloc ulong[16];
        int lane = 1;
        for (int i = 0; i < ports.Count; i++)
        {
            var type = ports[i].Type;
            for (int l = 0; l < type.LaneCount; l++)
                raw[l] = call.GetRaw(lane + l);
            values[i] = LaneCodec.Read(type, raw[..type.LaneCount], context);
            lane += type.LaneCount;
        }
        return values;
    }

    // trap as a call result, pinned to the node the source map puts it in
    private ScriptCallResult Faulted(WasmTrapException trap, long fuel)
    {
        Faults++;
        string? node = null;
        if (trap.ByteOffset >= 0 && WasmSourceMap.TryFindTag(_module, trap.ByteOffset, out int tag)
            && tag >= 0 && tag < Compiled.TagNodes.Count)
            node = Compiled.TagNodes[tag];
        long used = fuel - trap.FuelLeft;
        if (trap.Code == WasmTrapCode.OutOfTime)
            return new ScriptCallResult(ScriptCallStatus.OutOfTime, node, $"stopped after {_options.MaxCallMilliseconds / 1000.0:0.#} s in one call", used);
        var status = trap.Code == WasmTrapCode.OutOfFuel ? ScriptCallStatus.OutOfFuel : ScriptCallStatus.Trap;
        return new ScriptCallResult(status, node, trap.Message, used);
    }

    private static int LaneCount(IReadOnlyList<NodePort> ports)
    {
        int lanes = 0;
        for (int i = 0; i < ports.Count; i++)
            lanes += ports[i].Type.LaneCount;
        return lanes;
    }

    private ulong[] EncodeValues(IReadOnlyList<NodePort> ports, IReadOnlyList<object?> values, int extra = 0)
    {
        var lanes = new ulong[LaneCount(ports) + extra];
        EncodeInto(ports, values, lanes);
        return lanes;
    }

    private void EncodeInto(IReadOnlyList<NodePort> ports, IReadOnlyList<object?> values, ulong[] lanes)
    {
        int lane = 0;
        for (int i = 0; i < ports.Count; i++)
        {
            var type = ports[i].Type;
            LaneCodec.Write(type, i < values.Count ? values[i] : null, lanes.AsSpan(lane, type.LaneCount), Context);
            lane += type.LaneCount;
        }
    }

    private readonly Dictionary<string, (ulong[] Lanes, ulong[] Results)> _callLanes = new(StringComparer.Ordinal);

    private object?[] DecodeValues(IReadOnlyList<NodePort> ports, ReadOnlySpan<ulong> lanes)
    {
        var values = new object?[ports.Count];
        int lane = 0;
        for (int i = 0; i < ports.Count; i++)
        {
            var type = ports[i].Type;
            values[i] = LaneCodec.Read(type, lanes.Slice(lane, type.LaneCount), Context);
            lane += type.LaneCount;
        }
        return values;
    }

    // arguments read from this script's handle table before the creating call ends
    private static void StartScriptCall(WasmHostCall call, ScriptContextBase context, ScriptCallEntry entry)
    {
        var awaits = context.Awaits ?? throw new ScriptLimitException("this script cannot wait on anything");
        var ticket = (CallTicket)awaits.Open(call.GetI32(0), call.GetI32(1));
        var inputs = entry.Overload.Inputs;
        var arguments = new object?[inputs.Count - 1];
        object? target = null;
        Span<ulong> raw = stackalloc ulong[16];
        int lane = 2;
        for (int i = 0; i < inputs.Count; i++)
        {
            var type = inputs[i].Type;
            for (int l = 0; l < type.LaneCount; l++)
                raw[l] = call.GetRaw(lane + l);
            var value = LaneCodec.Read(type, raw[..type.LaneCount], context);
            lane += type.LaneCount;
            if (i == 0)
                target = value;
            else
                arguments[i - 1] = value;
        }
        context.CallScriptFunction(ticket, target, entry.Function, entry.Signature, arguments);
    }

    // component, method name then the arguments, read in this script's table. lane is where they start
    private static (object? Target, string? Method, object?[] Arguments) MethodInputs(WasmHostCall call, ScriptContextBase context,
        ScriptMethodEntry entry, int lane)
    {
        var inputs = entry.Overload.Inputs;
        // a function value carries the target and the name in its one port
        int own = entry.Overload.Definition.IsValueCall ? 1 : 2;
        var arguments = new object?[inputs.Count - own];
        object? target = null;
        string? method = null;
        Span<ulong> raw = stackalloc ulong[16];
        for (int i = 0; i < inputs.Count; i++)
        {
            var type = inputs[i].Type;
            for (int l = 0; l < type.LaneCount; l++)
                raw[l] = call.GetRaw(lane + l);
            var value = LaneCodec.Read(type, raw[..type.LaneCount], context);
            lane += type.LaneCount;
            if (i == 0 && own == 1)
            {
                target = (value as ScriptFunctionRef)?.Target;
                method = (value as ScriptFunctionRef)?.Name;
            }
            else if (i == 0)
                target = value;
            else if (i == 1 && own == 2)
                method = value as string;
            else
                arguments[i - own] = value;
        }
        return (target, method, arguments);
    }

    // an action like any other, refused writes and bad input leave by failed and the call goes on
    private static void CallMethodNow(WasmHostCall call, ScriptContextBase context, ScriptMethodEntry entry)
    {
        var (target, method, arguments) = MethodInputs(call, context, entry, 0);
        object?[]? outputs = null;
        bool byValue = entry.Overload.Definition.IsValueCall;
        bool runs = byValue || entry.Overload.Definition.IsScriptRun;
        context.BeginAction();
        context.CallingNode = runs ? entry.NodeId : null;
        try
        {
            context.TakeTurnedDown();
            context.BeginNodeInputs(entry.Overload);
            using (context.EnterCall(entry.Overload))
            {
                outputs = runs
                    ? context.RunScriptFunction(target, method, entry.Signature, arguments, byValue)
                    : context.CallMethod(target, method, entry.Signature, arguments);
            }
            if (context.TakeTurnedDown() is { } reason)
            {
                outputs = null;
                context.Fail(reason);
                context.OnRefused(entry.Overload, new UnauthorizedAccessException(reason));
            }
        }
        catch (UnauthorizedAccessException refusal)
        {
            outputs = null;
            context.Fail(refusal.Message);
            context.OnRefused(entry.Overload, refusal);
        }
        catch (Exception bad) when (bad is ArgumentException or InvalidOperationException)
        {
            outputs = null;
            context.Fail(bad.Message);
        }
        context.EndAction();
        context.CallingNode = null;
        var ports = entry.Overload.Outputs;
        Span<ulong> lanes = stackalloc ulong[16];
        int at = 0;
        for (int i = 0; i < ports.Count; i++)
        {
            var type = ports[i].Type;
            lanes[..type.LaneCount].Clear();
            LaneCodec.Write(type, outputs != null && i < outputs.Length ? outputs[i] : null, lanes[..type.LaneCount], context);
            for (int l = 0; l < type.LaneCount; l++)
                call.SetRaw(at + l, lanes[l]);
            at += type.LaneCount;
        }
    }

    // arguments read from this script's table before the starting call ends, the answer comes back on the ticket
    private static void StartMethod(WasmHostCall call, ScriptContextBase context, ScriptMethodEntry entry)
    {
        var awaits = context.Awaits ?? throw new ScriptLimitException("this script cannot wait on anything");
        var ticket = (CallTicket)awaits.Open(call.GetI32(0), call.GetI32(1));
        var (target, method, arguments) = MethodInputs(call, context, entry, 2);
        context.BeginNodeInputs(entry.Overload);
        using (context.EnterCall(entry.Overload))
            context.StartMethod(ticket, target, method, entry.Signature, arguments);
    }

    // from = only handles made since the live list was that long, for a nested call
    private void CollectHandles(int from = 0)
    {
        if (Context.LiveCount <= from)
            return;
        Span<int> roots = _handleRoots.Count <= 64 ? stackalloc int[_handleRoots.Count] : new int[_handleRoots.Count];
        for (int i = 0; i < _handleRoots.Count; i++)
            roots[i] = LaneCodec.ToInt(_handleRoots[i].RawValue);
        Context.Collect(roots, from);
    }

    private ulong[] _payload = new ulong[8];

    private ReadOnlySpan<ulong> Encode<T>(ScriptEventEntry entry, in T payload) where T : struct
    {
        if (PayloadLanes<T>.Write is not { } write)
            return Encode(entry.Overload, typeof(T), payload);
        int count = PayloadLanes<T>.Count;
        if (_payload.Length < count)
            _payload = new ulong[count];
        write(payload, _payload, Context);
        return _payload.AsSpan(0, count);
    }

    private ulong[] Encode(NodeOverload overload, Type payloadType, object boxed, int extra = 0)
    {
        var properties = _payloadProperties.GetOrAdd(payloadType, NodeRegistry.PayloadProperties);
        var outputs = overload.Outputs;
        int laneCount = 0;
        foreach (var port in outputs)
            laneCount += port.Type.LaneCount;

        var lanes = new ulong[laneCount + extra];
        int lane = 0;
        for (int i = 0; i < outputs.Count; i++)
        {
            var type = outputs[i].Type;
            LaneCodec.Write(type, properties[i].GetValue(boxed), lanes.AsSpan(lane, type.LaneCount), Context);
            lane += type.LaneCount;
        }
        return lanes;
    }

    private static void ArmTimer(WasmHostCall call, ScriptContextBase context, ScriptInstanceOptions options,
        PriorityQueue<(int Timer, int Word, object? Mark), (double Due, long Order)> timers, IReadOnlyList<ScriptTimerEntry> entries, ref long order)
    {
        int timer = call.GetI32(0);
        float seconds = call.GetF32(1);
        if ((uint)timer >= (uint)entries.Count)
            throw new ScriptLimitException($"no timer {timer}");
        var carried = context.TakeCarry(entries[timer]);
        if (timers.Count == options.WarnDelays)
            context.Warn(ScriptWarning.Delays, $"more than {options.WarnDelays:N0} delays waiting");
        if (!(seconds > 0f))
            seconds = 0f;
        // armed in a waiting Function call, it's one more wait under way there
        int word = context.TakeWord();
        context.Awaits?.Wait(word);
        var mark = context.KeptMark(entries[timer].Carried, carried);
        timers.Enqueue((timer, word, mark), (context.Now + seconds, order++));
    }

    // due a number of frames on, never this one. second and frame waits share one order so two armed in one call run in
    // arming order when they come due together - xlinka
    private static void ArmFrameTimer(WasmHostCall call, ScriptContextBase context, ScriptInstanceOptions options,
        PriorityQueue<(int Timer, int Word, object? Mark), (ulong Frame, long Order)> frameTimers,
        PriorityQueue<(int Timer, int Word, object? Mark), (double Due, long Order)> timers, IReadOnlyList<ScriptTimerEntry> entries, ref long order)
    {
        int timer = call.GetI32(0);
        int frames = Math.Max(1, call.GetI32(1));
        if ((uint)timer >= (uint)entries.Count)
            throw new ScriptLimitException($"no timer {timer}");
        var carried = context.TakeCarry(entries[timer]);
        if (timers.Count + frameTimers.Count == options.WarnDelays)
            context.Warn(ScriptWarning.Delays, $"more than {options.WarnDelays:N0} delays waiting");
        int word = context.TakeWord();
        context.Awaits?.Wait(word);
        var mark = context.KeptMark(entries[timer].Carried, carried);
        frameTimers.Enqueue((timer, word, mark), (context.Frame + (ulong)frames, order++));
    }

    private static void MakeString(WasmHostCall call, ScriptContextBase context)
        => call.SetI32(0, context.AddHandle(ReadText(call)));

    // the compiler only writes absolute urls, read back by the same rule so anything else is null
    private static void MakeUrl(WasmHostCall call, ScriptContextBase context)
        => call.SetI32(0, TextToUrl.Run(ReadText(call), out _) is { } url ? context.AddHandle(url) : 0);

    private static void MakeBigInt(WasmHostCall call, ScriptContextBase context)
        => call.SetI32(0, ScriptBigInt.TryParse(ReadText(call), out var number) ? context.AddHandle(number) : 0);

    private static string ReadText(WasmHostCall call)
    {
        int pointer = call.GetI32(0);
        int length = call.GetI32(1);
        var memory = call.Memory;
        if (pointer < 0 || length < 0 || (long)pointer + length > memory.Length)
            throw new ScriptLimitException("string out of bounds");
        return Encoding.UTF8.GetString(memory.Slice(pointer, length));
    }
}
