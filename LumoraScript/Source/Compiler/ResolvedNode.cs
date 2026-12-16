// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;

namespace Lumora.Script;

// Tag is both the resolved node index and its source-map tag. - xlinka
internal sealed class ResolvedNode
{
    public GraphNode Source { get; }
    public int Tag { get; }
    public NodeOverload Overload { get; }
    public DataSource?[] Inputs { get; }
    public ResolvedNode?[] Exits { get; }

    // stored variables = lane globals, starting value and swap name
    public int[] Globals { get; set; } = Array.Empty<int>();
    public ConstantValue? Initial { get; set; }
    public string? VariableName { get; set; }

    // variable write = its target stored variable
    public ResolvedNode? Variable { get; set; }

    // Return, Call Function or Evaluate Function = the Function it returns from or calls
    public ResolvedNode? Function { get; set; }

    // Function = call/export name, module function index
    // PureReturn is set when the body is one Return of flow-free values, thats what makes it evaluable
    public string? FunctionName { get; set; }
    public int FunctionIndex { get; set; } = -1;
    public ResolvedNode? PureReturn { get; set; }

    public bool IsPure => PureReturn != null;

    // a Call Function of one is an async call, next runs in its own call once the Function returns
    public bool IsAsync { get; set; }
    public string? WaitReason { get; set; }
    public bool IsAsyncCall { get; set; }

    // a loop or Waiting Sequence whose turns can wait. each turn runs in the loops turn function under a word of its
    // own and the next waits for it, what follows runs in its done function
    public bool IsWaitingLoop { get; set; }
    public int LoopIndex { get; set; } = -1;
    public int TurnFunctionIndex { get; set; } = -1;
    public int DoneFunctionIndex { get; set; } = -1;
    public int LoopKeepImport { get; set; } = -1;
    public int LoopOutImport { get; set; } = -1;

    // Local Value = its getter and setter imports, the value lives with the run not the module
    public bool IsLocal => Kind == NodeKind.StoredVariable && Overload.Definition.ClrType == typeof(LocalValue<>);
    public int LocalSetImport { get; set; } = -1;

    // waiting Function imports = its Return value and its args kept for after a wait. -1 for none
    public int DoneImport { get; set; } = -1;
    public int KeepImport { get; set; } = -1;

    // Delay, await or async call = the events and Functions whose flows reach it
    // its continuation carries a waiting Function calls word when any Functions does
    public HashSet<ResolvedNode>? Owners { get; set; }
    public bool CarriesWord { get; set; }

    // per flow exit, the global counting flow through it, -1 on a node left out of the run
    public int[] TraceGlobals { get; set; } = Array.Empty<int>();

    // every action can fail, it leaves by failed and with nothing wired there its chain ends
    public int FailedExit => Kind == NodeKind.Action ? _failed : -1;

    public bool FailsAway => FailedExit >= 0 && Exits[_failed] != null;

    private readonly int _failed = -1;

    public int ImportIndex { get; set; } = -1;

    public NodeOverload[] Helpers { get; set; } = Array.Empty<NodeOverload>();
    public int[] HelperImports { get; set; } = Array.Empty<int>();

    // left out of the run, flow into it ends there and readers get defaults, see CompileDiagnostic.Unfinished
    public bool Dead { get; set; }

    // shared Once, Toggle or Latch = its number in the modules list of host kept flags, -1 for one in a global of its own
    public int FlagKey { get; set; } = -1;

    // Stopwatch = its number in the modules list of host kept stopwatches
    public int WatchKey { get; set; } = -1;

    // Delay = index in the module timer table
    public int TimerIndex { get; set; } = -1;

    // a Delay = outputs read after it that it cant work out again, handed in by each flow through its own import as
    // it arms. empty when it carries nothing
    public List<(ResolvedNode Node, int Output)> Carried { get; set; } = new();
    public int CarryImport { get; set; } = -1;

    public int AwaitIndex { get; set; } = -1;

    // sourced event = binding of the object it listens to, -1 for the scripts own slot
    public int SourceBinding { get; set; } = -1;

    // switched drive = global holding its on state, or -1
    public int SwitchGlobal { get; set; } = -1;

    public int HeardBinding { get; set; } = -1;
    public int HeardCountBinding { get; set; } = -1;

    // timed event = seconds between host raises
    public float IntervalSeconds { get; set; }

    // event with Fires = its import, called first, returns whether the flow runs on this machine
    public int FiresImport { get; set; } = -1;

    // a node with several flow inputs runs as one of these per input, input number in Entry, each leaving only by
    // that inputs exits
    // they share the graph node, inputs, memory and trace counters. first is the node itself, the one wires and data
    // reads find
    // Entries is null for a node with one flow input
    public int Entry { get; }
    public ResolvedNode[]? Entries { get; }

    public ResolvedNode(GraphNode source, int tag, NodeOverload overload)
    {
        Source = source;
        Tag = tag;
        Overload = overload;
        Inputs = new DataSource?[overload.Inputs.Count];
        Exits = new ResolvedNode?[overload.FlowOutputs.Count];
        for (int exit = 0; exit < overload.FlowOutputs.Count; exit++)
        {
            if (overload.FlowOutputs[exit] == ActionNode.FailedExit)
                _failed = exit;
        }
        if (overload.Shape?.EntryExits is { Length: > 1 } entries)
        {
            Entries = new ResolvedNode[entries.Length];
            Entries[0] = this;
            for (int entry = 1; entry < entries.Length; entry++)
                Entries[entry] = new ResolvedNode(this, entry);
        }
    }

    private ResolvedNode(ResolvedNode first, int entry)
    {
        Source = first.Source;
        Tag = first.Tag;
        Overload = first.Overload;
        Inputs = first.Inputs;
        Exits = new ResolvedNode?[first.Exits.Length];
        _failed = first._failed;
        Entry = entry;
        Entries = first.Entries;
    }

    public ResolvedNode First => Entries?[0] ?? this;

    public string Id => Source.Id;

    public NodeKind Kind => Overload.Definition.Kind;

    // loops are the only way a flow may lead back to itself
    public bool IsLoop => Overload.Shape?.Kind is FlowShapeKind.Repeat or FlowShapeKind.While or FlowShapeKind.Each
        or FlowShapeKind.Range or FlowShapeKind.ListEach;

    public bool IsDelay => Overload.Shape?.Kind == FlowShapeKind.Delay;

    public bool IsAwait => Kind == NodeKind.Await;

    // exit runs in the call that reached the node, not a later one
    // every exit except a Delay's, an async call's or a waiting loop's, and for an await only next
    public bool RunsNow(int exit) => !IsDelay && !IsAsyncCall && !IsWaitingLoop && (!IsAwait || exit == 0);

    // a Waiting Sequence that can wait, its turns are its steps but the last which is its done flow
    public bool IsWaitingSequence => IsWaitingLoop && Overload.Shape?.Kind == FlowShapeKind.Sequence;

    public override string ToString() => $"{Id} ({Overload.ImportName})";
}
