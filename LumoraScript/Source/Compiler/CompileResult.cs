// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using System.Linq;
using Lumora.Wasm;

namespace Lumora.Script;

public sealed class CompileResult
{
    public string GraphHash { get; }
    public byte[]? Module { get; }
    public byte[] Manifest { get; }
    public IReadOnlyList<CompileDiagnostic> Diagnostics { get; }
    public IReadOnlyList<NodeOverload> Imports { get; }
    public IReadOnlyList<ScriptEventEntry> Events { get; }
    public IReadOnlyList<ScriptTimerEntry> Timers { get; }
    public IReadOnlyList<ScriptVariableEntry> Variables { get; }
    public IReadOnlyList<ScriptBindingEntry> Bindings { get; }
    public IReadOnlyList<ScriptDisplayEntry> Displays { get; }

    // source map tag to node id, a trap reports the tag of the node it hit in
    public IReadOnlyList<string> TagNodes { get; }

    // one per flow exit, for the editor's live view
    public IReadOnlyList<ScriptTraceEntry> Traces { get; init; } = Array.Empty<ScriptTraceEntry>();

    // one per Once, Toggle and Cooldown so a live graph swap carries their state over
    public IReadOnlyList<ScriptMemoryEntry> FlowMemory { get; init; } = Array.Empty<ScriptMemoryEntry>();

    public IReadOnlyList<ScriptAwaitEntry> Awaits { get; init; } = Array.Empty<ScriptAwaitEntry>();

    // one per loop or Waiting Sequence whose turns wait, indexed by its number in the module
    public IReadOnlyList<ScriptLoopEntry> Loops { get; init; } = Array.Empty<ScriptLoopEntry>();

    // one per Local Value
    public IReadOnlyList<ScriptLocalEntry> Locals { get; init; } = Array.Empty<ScriptLocalEntry>();

    // one per Function node, with the export it lowers to
    public IReadOnlyList<ScriptFunctionEntry> Functions { get; init; } = Array.Empty<ScriptFunctionEntry>();

    // one per Call Script Function node, with the import that starts its call
    public IReadOnlyList<ScriptCallEntry> ScriptCalls { get; init; } = Array.Empty<ScriptCallEntry>();

    // one per Call Method node, with the import that calls or starts it
    public IReadOnlyList<ScriptMethodEntry> MethodCalls { get; init; } = Array.Empty<ScriptMethodEntry>();

    // one per node that calls a function handed to it, with the import only that node uses
    public IReadOnlyList<ScriptNodeCallEntry> NodeCalls { get; init; } = Array.Empty<ScriptNodeCallEntry>();

    // node ids of every shared Once, Toggle and Latch, indexed by their number in the module
    public IReadOnlyList<string> SharedFlags { get; init; } = Array.Empty<string>();

    // node ids of every Stopwatch, by number in the module
    public IReadOnlyList<string> Stopwatches { get; init; } = Array.Empty<string>();

    public IReadOnlyList<ScriptDriveEntry> Drives { get; init; } = Array.Empty<ScriptDriveEntry>();

    public IReadOnlyList<string>? DriveSources { get; init; }

    public bool DrivesRead { get; init; }

    public IReadOnlyList<string> HandleRoots { get; init; } = Array.Empty<string>();

    // module as the validator decoded it when the compiler checked its own output
    // read-only once decoded, so every instance of this graph shares it from any thread
    internal WasmModule? Decoded { get; init; }

    // builds the modules native code on this thread, compile on a worker, so the first call doesnt wait
    // false where modules run in the interpreter
    public bool PrepareNative()
    {
        foreach (var entry in Events)
            WarmPayload(entry.PayloadType);
        return Decoded?.CompileNative() ?? false;
    }

    // build the payload's lane writer now, not on its first event
    private static void WarmPayload(Type payload)
    {
        if (payload.IsValueType)
            System.Runtime.CompilerServices.RuntimeHelpers.RunClassConstructor(typeof(PayloadLanes<>).MakeGenericType(payload).TypeHandle);
    }

    public bool IsNative => Decoded?.IsNative ?? false;
    public string? NativeRefusal => Decoded?.NativeRefusal;

    internal CompileResult(string graphHash, byte[]? module, byte[] manifest, IReadOnlyList<CompileDiagnostic> diagnostics,
        IReadOnlyList<NodeOverload> imports, IReadOnlyList<ScriptEventEntry> events, IReadOnlyList<ScriptTimerEntry> timers,
        IReadOnlyList<ScriptVariableEntry> variables,
        IReadOnlyList<ScriptBindingEntry> bindings, IReadOnlyList<string> tagNodes,
        IReadOnlyList<ScriptDisplayEntry>? displays = null)
    {
        GraphHash = graphHash;
        Module = module;
        Manifest = manifest;
        Diagnostics = diagnostics;
        Imports = imports;
        Events = events;
        Timers = timers;
        Variables = variables;
        Bindings = bindings;
        TagNodes = tagNodes;
        Displays = displays ?? Array.Empty<ScriptDisplayEntry>();
    }

    public bool Success => Module != null && Diagnostics.All(d => d.Severity != DiagnosticSeverity.Error);

    public IEnumerable<CompileDiagnostic> Errors => Diagnostics.Where(d => d.Severity == DiagnosticSeverity.Error);

    // compile that couldn't run at all, with the reason
    public static CompileResult Unrun(string graphHash, string message)
        => Failed(graphHash, new[] { new CompileDiagnostic(DiagnosticSeverity.Error, null, message) });

    internal static CompileResult Failed(string graphHash, IReadOnlyList<CompileDiagnostic> diagnostics)
        => new(graphHash, null, Array.Empty<byte>(), diagnostics, Array.Empty<NodeOverload>(), Array.Empty<ScriptEventEntry>(),
            Array.Empty<ScriptTimerEntry>(), Array.Empty<ScriptVariableEntry>(), Array.Empty<ScriptBindingEntry>(), Array.Empty<string>());
}
