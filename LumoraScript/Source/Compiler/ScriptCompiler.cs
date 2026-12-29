// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using Lumora.Wasm;

namespace Lumora.Script;

// MODULE LAYOUT
// memory: [0, StackBytes) continuation stack shared by a call and its Functions, then constant bytes
// exports: on.<node id> after.<node id> await.<node id>.<exit> var.<node id>.<lane> show.<node id> fn.<name>
// mem.<node id> drives (every frame, every machine running the script) -xlinka
public sealed class ScriptCompiler
{
    // limits a script module is checked against. the engine caps are for outside modules
    // a script module is always one this compiler just wrote, as big as its graph
    public static readonly WasmLimits ModuleLimits = new()
    {
        MaxModuleBytes = int.MaxValue,
        MaxTypes = int.MaxValue,
        MaxFunctions = int.MaxValue,
        MaxImports = int.MaxValue,
        MaxExports = int.MaxValue,
        MaxGlobals = int.MaxValue,
        MaxElementSegments = int.MaxValue,
        MaxElementItems = int.MaxValue,
        MaxDataSegments = int.MaxValue,
        MaxTypeArity = int.MaxValue,
        MaxLocalsPerFunction = int.MaxValue,
        MaxFunctionBodyBytes = int.MaxValue,
        MaxBlockDepth = int.MaxValue,
        MaxBranchTableEntries = int.MaxValue,
        MaxOperandStack = int.MaxValue,
    };

    public const string NodeModule = "lumora";
    public const string RuntimeModule = "lumora:rt";
    public const string StringImport = "str_utf8";
    public const string UrlImport = "url_utf8";
    public const string BigIntImport = "bigint_utf8";
    public const string TimerImport = "delay";
    public const string NowImport = "now";
    public const string LiveImport = "live";
    public const string EachCountImport = "each_count";
    public const string EachItemImport = "each_item";
    public const string EachQueryImport = "each_query";
    public const float MinIntervalSeconds = 0.05f;
    public const string ManifestSection = "lumora.manifest";
    public const string EventExportPrefix = "on.";
    public const string VariableExportPrefix = "var.";
    public const string TimerExportPrefix = "after.";
    public const string AwaitExportPrefix = "await.";
    public const string DisplayExportPrefix = "show.";
    public const string MemoryExportPrefix = "mem.";
    public const string HandleRootPrefix = "held.";
    public const string FunctionExportPrefix = "fn.";
    public const string ScriptCallImportPrefix = "call_script.";
    public const string MethodImportPrefix = "method.";
    public const string WordImport = "word";
    public const string CallOpenImport = "call_open";
    public const string CallEndImport = "call_end";
    public const string ArgumentImport = "fn_arg";
    public const string FunctionDoneImportPrefix = "fn_done.";
    public const string FunctionKeepImportPrefix = "fn_keep.";
    public const string CarryImportPrefix = "carry.";
    public const string FlagGetImport = "flag_get";
    public const string TimerFramesImport = "delay_frames";
    public const string RandomBelowImport = "random_below";
    public const string FlagSetImport = "flag_set";
    public const string WatchDoImport = "watch_do";
    public const string WatchTimeImport = "watch_time";
    public const string WatchRunningImport = "watch_running";
    public const string FailedExport = "failed";
    public const string DrivesExport = "drives";
    public const string TurnExportPrefix = "turn.";
    public const string LoopOpenImport = "loop_open";
    public const string LoopTurnImport = "loop_turn";
    public const string LoopParkImport = "loop_park";
    public const string LoopCloseImport = "loop_close";
    public const string LoopIntImport = "loop_int";
    public const string LoopOfImport = "loop_of";
    public const string LoopParentImport = "loop_parent";
    public const string LoopKeepImportPrefix = "loop_keep.";
    public const string DoneExportPrefix = "done.";
    public const string LoopOutImportPrefix = "loop_out.";
    public const string AmbientImport = "ambient_word";
    public const string LocalImportPrefix = "local.";
    public const string LocalSetImportPrefix = "local_set.";

    // event node value that pinned its flow to machines. old saves can still carry it, it's ignored
    private const string RetiredSiteValue = "site";

    // deep enough for calls nested as deep as a script may go, leaves half the first 64 KiB page for constant texts
    internal const int StackBytes = 32768;

    // search source, then every float lane it can carry, unused ones zero
    internal static readonly WasmFuncType EachQueryType = new(
        new[] { WasmValueType.I32 }.Concat(Enumerable.Repeat(WasmValueType.F32, FlowBuilder.MaxQueryLanes)).ToArray(),
        new[] { WasmValueType.I32 });

    private readonly ScriptGraph _graph;
    private readonly NodeRegistry _registry;
    private readonly List<CompileDiagnostic> _diagnostics = new();
    private readonly List<ResolvedNode> _nodes = new();
    private readonly List<string> _handleRoots = new();
    private readonly Dictionary<string, ResolvedNode> _byId = new(StringComparer.Ordinal);
    private readonly List<ScriptBindingEntry> _bindings = new();

    // each exit that hit a flow relay, and the relays passed before reaching a real node
    private readonly List<(ResolvedNode Node, int Exit, List<ResolvedNode> Relays)> _relayed = new();

    private ScriptCompiler(ScriptGraph graph, NodeRegistry registry)
    {
        _graph = graph;
        _registry = registry;
    }

    // never throws, a compiler fault returns a failed compile. safe on any thread, only writes its own state
    public static CompileResult Compile(ScriptGraph graph, NodeRegistry registry)
    {
        var compiler = new ScriptCompiler(graph, registry);
        try
        {
            return compiler.Run();
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            compiler.Error(null, "internal: the compiler failed: " + ex.Message);
            string hash;
            try
            {
                hash = graph.ComputeHash();
            }
            catch (Exception)
            {
                hash = string.Empty;
            }
            return CompileResult.Failed(hash, compiler._diagnostics);
        }
    }

    private CompileResult Run()
    {
        var hash = _graph.ComputeHash();

        ResolveBindings();
        ResolveNodes();
        if (HasErrors)
            return CompileResult.Failed(hash, _diagnostics);

        ResolveWires();
        ResolveConstants();
        ResolveCalls();
        DropDeadEnds();
        ResolveSteps();
        SpliceRelays();
        if (HasErrors)
            return CompileResult.Failed(hash, _diagnostics);

        SplitEntries();
        MarkWaits();

        CheckFlowCycles();
        CheckDataCycles();
        if (HasErrors)
            return CompileResult.Failed(hash, _diagnostics);

        FoldConstants();

        CheckFunctions();
        if (HasErrors)
            return CompileResult.Failed(hash, _diagnostics);

        MarkWords();
        ComputeCarries();
        return Emit(hash);
    }

    private bool HasErrors => _diagnostics.Any(d => d.Severity == DiagnosticSeverity.Error);

    // a node shared by several flows is lowered once per flow, so the same error can come up twice
    private void Error(string? node, string message)
    {
        var diagnostic = new CompileDiagnostic(DiagnosticSeverity.Error, node, message);
        if (!_diagnostics.Contains(diagnostic))
            _diagnostics.Add(diagnostic);
    }

    // node missing from this build or only in an older version, graph is fine and this machine is behind
    private void Behind(string node, string message)
        => _diagnostics.Add(new CompileDiagnostic(DiagnosticSeverity.Error, node, message) { NeedsNewerBuild = true });

    private void Warn(string? node, string message) => _diagnostics.Add(new CompileDiagnostic(DiagnosticSeverity.Warning, node, message));

    // a node not finished yet or no longer aimed at anything is left out of the run, so the rest of its group runs as it
    // stands instead of the whole group stopping on its last good nodes -xlinka
    private void Unfinished(ResolvedNode node, string message)
    {
        node.Dead = true;
        _diagnostics.Add(new CompileDiagnostic(DiagnosticSeverity.Warning, node.Id, message + "; it does nothing until then") { Unfinished = true });
    }

    // node types taken out of the build. a saved graph holding one runs without it, the node a dead end, instead of reading
    // as one this machine is too old for. add the class name here when a node goes -xlinka
    internal static readonly HashSet<string> Retired = new(StringComparer.Ordinal)
    {
        "PackGraph", "UnpackGraph", "OnMessage", "SendToEveryMachine", "SendToHost", "Log",
    };

    // removed nodes that flow just passed through. what was wired after one still runs, or every graph with a Log in the
    // middle would stop dead there
    private static readonly HashSet<string> RetiredSteps = new(StringComparer.Ordinal) { "Log" };

    private readonly HashSet<string> _retired = new(StringComparer.Ordinal);

    // retired step to the wire out of its next, null when nothing follows
    private readonly Dictionary<string, GraphWire?> _steps = new(StringComparer.Ordinal);

    // a card saved under a former name and the view holding its port names, same order as its real overload -xlinka
    private readonly Dictionary<ResolvedNode, NodeOverload> _shown = new();

    private NodeOverload Shown(ResolvedNode node) => _shown.TryGetValue(node, out var view) ? view : node.Overload;

    // exits into a left out node, a body ending there is that nodes warning not a missing Return
    private readonly HashSet<(ResolvedNode Node, int Exit)> _deadEnds = new();

    private void ResolveBindings()
    {
        foreach (var binding in _graph.Bindings)
        {
            if (!ScriptTypes.TryGet(binding.Type, out var type))
            {
                Error(null, $"binding '{binding.Name}' has unknown type '{binding.Type}'");
                continue;
            }
            if (!type.IsHandle || type == ScriptTypes.String)
            {
                Error(null, $"binding '{binding.Name}' is a {type.Name}; a binding holds a world object");
                continue;
            }
            _bindings.Add(new ScriptBindingEntry(binding.Name, type));
        }
    }

    private void ResolveNodes()
    {
        for (int i = 0; i < _graph.Nodes.Count; i++)
        {
            var node = _graph.Nodes[i];
            if (!_registry.TryGetDefinition(node.Type, out var definition))
            {
                if (Retired.Contains(node.Type))
                {
                    _retired.Add(node.Id);
                    if (RetiredSteps.Contains(node.Type))
                        _steps[node.Id] = null;
                    _diagnostics.Add(new CompileDiagnostic(DiagnosticSeverity.Warning, node.Id,
                        $"'{node.Type}' was taken out of Lumora; this node does nothing, and the nodes around it run without it")
                    { Unfinished = true });
                    continue;
                }
                // a converter's stand-in for a node it could not make, a dead end like a retired one
                if (NodePlaceholder.Is(node.Type))
                {
                    _retired.Add(node.Id);
                    _diagnostics.Add(new CompileDiagnostic(DiagnosticSeverity.Warning, node.Id,
                        $"'{NodePlaceholder.Original(node.Type)}' was not converted; this node does nothing, and the nodes around it run without it")
                    { Unfinished = true });
                    continue;
                }
                Behind(node.Id, $"unknown node type '{node.Type}'");
                continue;
            }
            if (node.Version > definition.Version)
            {
                Behind(node.Id, $"was saved by a newer {definition.Name} (v{node.Version}, this build has v{definition.Version})");
                continue;
            }
            if (node.Version < definition.Version)
            {
                Error(node.Id, $"is {definition.Name} v{node.Version} and needs migrating to v{definition.Version}");
                continue;
            }
            if (!_registry.TryResolveSaved(definition, node.Type, node.Signature, out var overload, out var error))
            {
                Error(node.Id, error);
                continue;
            }

            // everything past the names runs on the real overload: an action's failed exit and an await's answers go
            // by the node's own exit names. only wires, values and traces read the old card's names -xlinka
            var resolved = new ResolvedNode(node, i, overload.Real);
            if (overload.ViewOf != null)
                _shown[resolved] = overload;
            if (overload.Shape?.Kind == FlowShapeKind.ListEach && !ResolveListHelpers(resolved))
                continue;
            if (overload.Shape?.Kind == FlowShapeKind.Scope && !ResolveScopeHelpers(resolved))
                continue;
            if (overload.Shape?.Kind is FlowShapeKind.Change or FlowShapeKind.FrameDelta && !ResolveChangeHelper(resolved))
                continue;
            if (overload.Shape?.Kind == FlowShapeKind.Follow && !ResolveFollowHelper(resolved))
                continue;
            _nodes.Add(resolved);
            _byId.Add(node.Id, resolved);
        }
    }

    // list For Each counts and reads through the Count and Get At nodes for its item type
    private bool ResolveListHelpers(ResolvedNode node)
    {
        var item = node.Overload.TypeArguments.Count == 1 ? node.Overload.TypeArguments[0].Name : null;
        var helpers = new NodeOverload[2];
        string[] names = { "ListCount", "ListGetAt" };
        for (int i = 0; i < names.Length; i++)
        {
            if (item == null || !_registry.TryGetDefinition(names[i], out var definition)
                || !_registry.TryResolve(definition, item, out helpers[i], out _) || !helpers[i].IsHostCall)
            {
                Error(node.Id, $"cannot walk a list of {item ?? "nothing"} on this build");
                return false;
            }
        }
        node.Helpers = helpers;
        return true;
    }

    // scope opens and closes through two action nodes, enter takes the scopes inputs in order, leave takes none,
    // neither returns anything
    private bool ResolveScopeHelpers(ResolvedNode node)
    {
        var shape = node.Overload.Shape!;
        string[] names = { shape.Enter ?? string.Empty, shape.Leave ?? string.Empty };
        var helpers = new NodeOverload[2];
        for (int i = 0; i < names.Length; i++)
        {
            if (!_registry.TryGetDefinition(names[i], out var definition) || definition.Kind != NodeKind.Action
                || !_registry.TryResolve(definition, null, out helpers[i], out _) || !helpers[i].IsHostCall || helpers[i].Outputs.Count > 0)
            {
                Error(node.Id, $"cannot open or close {node.Overload.Definition.Name} on this build");
                return false;
            }
        }
        var inputs = node.Overload.Inputs;
        var takes = helpers[0].Inputs;
        bool fits = takes.Count == inputs.Count && helpers[1].Inputs.Count == 0;
        for (int i = 0; fits && i < inputs.Count; i++)
            fits = takes[i].Type == inputs[i].Type;
        if (!fits)
        {
            Error(node.Id, $"{names[0]} does not take what {node.Overload.Definition.Name} is given");
            return false;
        }
        node.Helpers = helpers;
        return true;
    }

    // Change computes its difference through a value node (T, T) -> T, a host call or one instruction per lane
    private bool ResolveChangeHelper(ResolvedNode node)
    {
        var shape = node.Overload.Shape!;
        var type = node.Overload.Inputs[shape.Input].Type;
        if (!_registry.TryGetDefinition(shape.Helper ?? string.Empty, out var definition) || definition.Kind != NodeKind.Value
            || !_registry.TryResolve(definition, $"{type.Name},{type.Name}", out var helper, out _)
            || helper.Outputs.Count != 1 || helper.Outputs[0].Type != type || helper.Method == null || helper.InlineBody != null)
        {
            Error(node.Id, $"cannot work out a change of {type.Name} on this build");
            return false;
        }
        node.Helpers = new[] { helper };
        return true;
    }

    private bool ResolveFollowHelper(ResolvedNode node)
    {
        var shape = node.Overload.Shape!;
        var type = node.Overload.Inputs[shape.Input].Type;
        if (!_registry.TryGetDefinition(shape.Helper ?? string.Empty, out var definition) || definition.Kind != NodeKind.Value
            || !_registry.TryResolve(definition, $"{type.Name},{type.Name},float,float", out var helper, out _)
            || helper.Outputs.Count == 0 || helper.Outputs[0].Type != type || helper.Method == null || helper.InlineOpcode != null
            || helper.InlineBody != null)
        {
            Error(node.Id, $"cannot follow a {type.Name} on this build");
            return false;
        }
        node.Helpers = new[] { helper };
        return true;
    }

    private void ResolveWires()
    {
        if (_steps.Count > 0)
        {
            foreach (var wire in _graph.Flow)
            {
                if (wire.FromPort == ActionNode.NextExit && _steps.TryGetValue(wire.FromNode, out var after) && after == null)
                    _steps[wire.FromNode] = wire;
            }
        }

        foreach (var drawn in _graph.Flow)
        {
            var wire = PastSteps(drawn);
            if (!Ends(wire, out var from, out var to))
                continue;
            int exit = IndexOf(Shown(from).FlowOutputs, wire.FromPort);
            if (exit < 0)
            {
                Error(from.Id, $"has no flow output '{wire.FromPort}'");
                continue;
            }
            int entry = IndexOf(Shown(to).FlowInputs, wire.ToPort);
            if (entry < 0)
            {
                Error(to.Id, $"has no flow input '{wire.ToPort}'");
                continue;
            }
            if (from.Exits[exit] != null)
            {
                Error(from.Id, $"flow output '{wire.FromPort}' is wired twice; a Sequence runs several chains");
                continue;
            }
            from.Exits[exit] = to.Entries?[entry] ?? to;
        }

        foreach (var wire in _graph.Data)
        {
            if (!Ends(wire, out var from, out var to))
                continue;
            int output = Shown(from).OutputIndex(wire.FromPort);
            if (output < 0)
            {
                Error(from.Id, $"has no output '{wire.FromPort}'");
                continue;
            }
            int input = Shown(to).InputIndex(wire.ToPort);
            if (input < 0 || Shown(to).Inputs[input].IsFixed)
            {
                Error(to.Id, $"has no input '{wire.ToPort}'");
                continue;
            }
            if (to.Overload.Inputs[input].IsSetting)
            {
                Error(to.Id, $"'{wire.ToPort}' is a setting: set it on the node instead of wiring it");
                continue;
            }
            var produced = from.Overload.Outputs[output].Type;
            var wanted = to.Overload.Inputs[input].Type;
            if (!ScriptTypes.Accepts(wanted, produced))
            {
                Error(to.Id, $"input '{wire.ToPort}' takes {wanted.Name}, {from.Id}.{wire.FromPort} gives {produced.Name}");
                continue;
            }
            if (to.Inputs[input] != null)
            {
                Error(to.Id, $"input '{wire.ToPort}' is wired twice");
                continue;
            }
            to.Inputs[input] = DataSource.Wired(from, output);
        }
    }

    // moves a wire past retired steps to whatever comes after them
    // a loop of nothing but retired steps ends on one of them and goes nowhere
    private GraphWire PastSteps(GraphWire wire)
    {
        if (!_steps.ContainsKey(wire.ToNode))
            return wire;
        var passed = new List<string>();
        var end = wire;
        while (_steps.TryGetValue(end.ToNode, out var after) && after is { } next)
        {
            passed.Add(end.ToNode);
            _steps[end.ToNode] = null;
            end = next;
        }
        foreach (var id in passed)
            _steps[id] = end;
        return wire with { ToNode = end.ToNode, ToPort = end.ToPort };
    }

    // a wire to or from a retired node goes nowhere, flow into it ends there and readers get the default
    private bool Ends(GraphWire wire, out ResolvedNode from, out ResolvedNode to)
    {
        to = null!;
        from = null!;
        if (_retired.Contains(wire.FromNode) || _retired.Contains(wire.ToNode))
            return false;
        if (!_byId.TryGetValue(wire.FromNode, out from!))
        {
            Error(wire.FromNode, $"wire {wire} starts at a node that does not exist");
            return false;
        }
        if (!_byId.TryGetValue(wire.ToNode, out to!))
        {
            Error(wire.ToNode, $"wire {wire} ends at a node that does not exist");
            return false;
        }
        return true;
    }

    private static int IndexOf(IReadOnlyList<string> names, string name)
    {
        for (int i = 0; i < names.Count; i++)
        {
            if (names[i] == name)
                return i;
        }
        return -1;
    }

    private void ResolveConstants()
    {
        foreach (var node in _nodes)
        {
            var used = new HashSet<string>(StringComparer.Ordinal);
            if (node.Kind == NodeKind.Event)
                used.Add(RetiredSiteValue);
            var inputs = Shown(node).Inputs;
            for (int i = 0; i < inputs.Count; i++)
            {
                var port = inputs[i];
                // an input the old card never had, a saved value under that name counts as one it has no input for -xlinka
                if (port.IsFixed)
                {
                    node.Inputs[i] ??= DataSource.Of(ConstantValue.OfBoxed(port.Type, port.Default));
                    continue;
                }
                bool given = node.Source.Values.TryGetValue(port.Name, out var value);
                if (given)
                    used.Add(port.Name);

                if (node.Inputs[i] != null)
                {
                    if (given)
                        Warn(node.Id, $"input '{port.Name}' is wired, so its value is ignored");
                    continue;
                }

                if (given)
                {
                    if (TryConstant(node, port.Name, value!, port.Type, out var constant))
                        node.Inputs[i] = DataSource.Of(constant);
                }
                else if (port.TellsUnwired)
                {
                    node.Inputs[i] = DataSource.Of(ConstantValue.Unwired(port.Type, port.HasDefault ? port.Default : null));
                }
                else if (port.HasDefault)
                {
                    node.Inputs[i] = DataSource.Of(ConstantValue.OfBoxed(port.Type, port.Default));
                }
                else
                {
                    node.Inputs[i] = DataSource.Of(ConstantValue.Default(port.Type));
                }
            }

            switch (node.Kind)
            {
                case NodeKind.StoredVariable:
                    ResolveStored(node, used);
                    break;
                case NodeKind.WriteVariable:
                    ResolveWrite(node, used);
                    break;
                case NodeKind.Event when node.Overload.Definition.TakesSource:
                    ResolveSource(node, used);
                    break;
                case NodeKind.Event when node.Overload.Definition.TakesInterval:
                    ResolveInterval(node, used);
                    break;
                case NodeKind.Drive:
                    ResolveDriveTarget(node);
                    break;
                case NodeKind.Function:
                    ResolveFunctionName(node, used);
                    break;
                case NodeKind.Return:
                case NodeKind.CallFunction:
                case NodeKind.EvaluateFunction:
                    // its Function is resolved once every Function has a name
                    used.Add("fn");
                    break;
                case NodeKind.Await when node.Overload.Definition.IsScriptCall:
                    ResolveCalledName(node, used);
                    break;
            }

            foreach (var key in node.Source.Values.Keys)
            {
                if (!used.Contains(key))
                    Error(node.Id, $"has no input or setting called '{key}'");
            }
        }
    }

    private bool TryConstant(ResolvedNode node, string port, GraphValue value, ScriptType type, out ConstantValue constant)
    {
        if (!ConstantValue.TryConvert(value, type, out constant, out var error))
        {
            Error(node.Id, $"'{port}': {error}");
            return false;
        }
        if (constant.Binding >= 0)
        {
            if (constant.Binding >= _bindings.Count)
            {
                Error(node.Id, $"'{port}' uses binding {constant.Binding}, the graph declares {_bindings.Count}");
                return false;
            }
            if (_bindings[constant.Binding].Type != type)
            {
                Error(node.Id, $"'{port}' takes {type.Name}, binding {constant.Binding} holds {_bindings[constant.Binding].Type.Name}");
                return false;
            }
        }
        return true;
    }

    private void ResolveStored(ResolvedNode node, HashSet<string> used)
    {
        var type = node.Overload.Outputs[0].Type;
        node.VariableName = node.Id;
        if (node.Source.Values.TryGetValue("name", out var name))
        {
            used.Add("name");
            if (name.Kind != GraphValueKind.String || !NodePort.IsValidName(name.String))
                Error(node.Id, "'name' is a plain identifier");
            else
                node.VariableName = name.String;
        }

        node.Initial = ConstantValue.Default(type);
        if (node.Source.Values.TryGetValue("initial", out var initial))
        {
            used.Add("initial");
            if (TryConstant(node, "initial", initial, type, out var constant))
                node.Initial = constant;
        }
    }

    private void ResolveWrite(ResolvedNode node, HashSet<string> used)
    {
        if (!node.Source.Values.TryGetValue("var", out var target) || target.Kind != GraphValueKind.String)
        {
            used.Add("var");
            Unfinished(node, "needs a Stored Value to write");
            return;
        }
        used.Add("var");
        if (!_byId.TryGetValue(target.String!, out var variable) || variable.Kind != NodeKind.StoredVariable)
        {
            Unfinished(node, $"'var' is '{target.String}', which is not a Stored Value or Local Value node; point it at one");
            return;
        }
        if (variable.Overload.Outputs[0].Type != node.Overload.Inputs[0].Type)
        {
            Unfinished(node, $"writes {node.Overload.Inputs[0].Type.Name} into {variable.Id}, which holds {variable.Overload.Outputs[0].Type.Name}");
            return;
        }
        node.Variable = variable;
    }

    // Functions "name" value, the node id if unset, what its called and exported as
    private void ResolveFunctionName(ResolvedNode node, HashSet<string> used)
    {
        node.FunctionName = node.Id;
        if (!node.Source.Values.TryGetValue("name", out var name))
            return;
        used.Add("name");
        if (name.Kind == GraphValueKind.String && name.String!.Length == 0)
            return;
        if (name.Kind != GraphValueKind.String || !NodePort.IsValidName(name.String))
            Error(node.Id, "'name' is a plain identifier");
        else
            node.FunctionName = name.String;
    }

    private void ResolveCalledName(ResolvedNode node, HashSet<string> used)
    {
        if (!node.Source.Values.TryGetValue("function", out var name) || name.Kind != GraphValueKind.String
            || string.IsNullOrEmpty(name.String))
        {
            Unfinished(node, "calls no Function yet; type its name in 'function'");
            used.Add("function");
            return;
        }
        used.Add("function");
        if (!NodePort.IsValidName(name.String))
            Error(node.Id, "'function' is a plain identifier, the name of a Function in the other script");
        else
            node.FunctionName = name.String;
    }

    // Calls and returns identify Functions by node id in fn and retain a port snapshot. Reject mismatched snapshots because Function edits invalidate old wires. - xlinka
    private void ResolveCalls()
    {
        foreach (var node in _nodes)
        {
            if (!FunctionSignature.FollowsFunction(node.Kind))
                continue;
            string does = node.Kind == NodeKind.Return ? "returns from" : "calls";
            if (!node.Source.Values.TryGetValue("fn", out var target) || target.Kind != GraphValueKind.String)
            {
                Unfinished(node, $"{does} no Function yet; pick one on its card");
                continue;
            }
            if (!_byId.TryGetValue(target.String!, out var function) || function.Kind != NodeKind.Function)
            {
                Unfinished(node, $"'fn' is '{target.String}', which is not a Function node; drag its fn onto one");
                continue;
            }
            if (function.Overload.Signature != node.Overload.Signature)
            {
                Unfinished(node, $"is out of date with {function.FunctionName}; drag its fn onto {function.FunctionName} again");
                continue;
            }
            node.Function = function;
        }
    }

    private void DropDeadEnds()
    {
        if (!_nodes.Any(n => n.Dead))
            return;
        foreach (var node in _nodes)
        {
            if (node.Dead)
                continue;
            foreach (var each in node.Entries ?? new[] { node })
            {
                for (int exit = 0; exit < each.Exits.Length; exit++)
                {
                    if (each.Exits[exit]?.First.Dead == true)
                    {
                        each.Exits[exit] = null;
                        _deadEnds.Add((each, exit));
                    }
                }
            }
            for (int i = 0; i < node.Inputs.Length; i++)
            {
                if (node.Inputs[i]?.Node is { Dead: true })
                    node.Inputs[i] = DataSource.Of(ConstantValue.Default(node.Overload.Inputs[i].Type));
            }
        }
        _nodes.RemoveAll(n => n.Dead);
    }

    // variable is read as the write runs, so steps in a loop accumulate
    private void ResolveSteps()
    {
        foreach (var node in _nodes.ToArray())
        {
            if (node.Kind != NodeKind.WriteVariable || !NodeRegistry.IsStep(node.Overload.Definition) || node.Variable == null)
                continue;
            bool up = node.Overload.Definition.ClrType == typeof(IncrementValue<>);
            var type = node.Overload.Inputs[0].Type;
            if (!_registry.TryGetDefinition(up ? "Add" : "Subtract", out var math)
                || !_registry.TryResolve(math, type.Name + "," + type.Name, out var step, out _) || step.Outputs.Count != 1 || step.Outputs[0].Type != type)
            {
                Error(node.Id, $"cannot step a {type.Name} on this build");
                continue;
            }
            string id = (node.Id.Length > GraphNode.MaxIdLength - 5 ? node.Id[..(GraphNode.MaxIdLength - 5)] : node.Id) + "-step";
            var stepped = new ResolvedNode(new GraphNode(id, math.Name), node.Tag, step);
            stepped.Inputs[0] = DataSource.Wired(node.Variable, 0);
            stepped.Inputs[1] = node.Inputs[0];
            node.Inputs[0] = DataSource.Wired(stepped, 0);
            _nodes.Add(stepped);
        }
    }

    // plain numbers and vectors only, never a fucking NaN, a sign flip keeps a NaN's payload in the module where the
    // C# body makes it canonical. whatever would trap at run time is left to trap there -xlinka
    private void FoldConstants()
    {
        var folded = new HashSet<ResolvedNode>();
        bool changed = true;
        while (changed)
        {
            changed = false;
            foreach (var node in _nodes)
            {
                if (folded.Contains(node) || !Foldable(node) || !TryFold(node, out var answers))
                    continue;
                folded.Add(node);
                foreach (var reader in _nodes)
                {
                    for (int i = 0; i < reader.Inputs.Length; i++)
                    {
                        if (reader.Inputs[i] is { Node: { } from, Output: int output } && ReferenceEquals(from, node))
                        {
                            reader.Inputs[i] = DataSource.Of(answers[output]);
                            changed = true;
                        }
                    }
                }
            }
        }
    }

    private static bool Foldable(ResolvedNode node)
    {
        if (node.Kind != NodeKind.Value || node.Overload.Method == null || node.Overload.TakesContext || node.Overload.Folds != null)
            return false;
        foreach (var port in node.Overload.Inputs.Concat(node.Overload.Outputs))
        {
            if (port.Type.Kind is not (ScriptTypeKind.Bool or ScriptTypeKind.Int or ScriptTypeKind.Long or ScriptTypeKind.Float
                or ScriptTypeKind.Double or ScriptTypeKind.Vector))
                return false;
        }
        foreach (var input in node.Inputs)
        {
            if (input?.Constant is not { Binding: < 0, Value: { } value } || HasNaN(value))
                return false;
        }
        return true;
    }

    private static bool TryFold(ResolvedNode node, out ConstantValue[] answers)
    {
        answers = Array.Empty<ConstantValue>();
        var method = node.Overload.Method!;
        var parameters = method.GetParameters();
        var arguments = new object?[parameters.Length];
        int input = 0;
        for (int i = 0; i < parameters.Length; i++)
        {
            if (!parameters[i].IsOut)
                arguments[i] = node.Inputs[input++]!.Constant!.Value;
        }
        object? returned;
        try
        {
            returned = method.Invoke(null, arguments);
        }
        catch (System.Reflection.TargetInvocationException)
        {
            return false;
        }
        var values = new List<object?>();
        if (method.ReturnType != typeof(void))
            values.Add(returned);
        for (int i = 0; i < parameters.Length; i++)
        {
            if (parameters[i].IsOut)
                values.Add(arguments[i]);
        }
        var outputs = node.Overload.Outputs;
        if (values.Count != outputs.Count)
            return false;
        answers = new ConstantValue[outputs.Count];
        for (int i = 0; i < outputs.Count; i++)
        {
            if (values[i] is not { } value || HasNaN(value))
                return false;
            answers[i] = ConstantValue.OfBoxed(outputs[i].Type, value);
        }
        return true;
    }

    private static bool HasNaN(object value) => value switch
    {
        float single => float.IsNaN(single),
        double precise => double.IsNaN(precise),
        _ => ScriptTypes.Get(value.GetType()) is { Kind: ScriptTypeKind.Vector } type
            && type.Leaves.Any(leaf => leaf.Get(value) is float f && float.IsNaN(f) || leaf.Get(value) is double v && double.IsNaN(v)),
    };

    private void SpliceRelays()
    {
        if (!_nodes.Any(n => n.Kind == NodeKind.Relay))
            return;
        foreach (var node in _nodes)
        {
            if (node.Kind == NodeKind.Relay)
                continue;
            for (int i = 0; i < node.Inputs.Length; i++)
            {
                if (node.Inputs[i]?.Node is { Kind: NodeKind.Relay } relay)
                    node.Inputs[i] = Through(relay);
            }
            for (int exit = 0; exit < node.Exits.Length; exit++)
            {
                if (node.Exits[exit] is not { Kind: NodeKind.Relay } relay)
                    continue;
                var passed = new List<ResolvedNode>();
                node.Exits[exit] = Onward(relay, passed);
                _relayed.Add((node, exit, passed));
            }
        }
        _nodes.RemoveAll(n => n.Kind == NodeKind.Relay);
    }

    // what a data relay passes on, the source feeding the first relay in the chain that no relay feeds
    private DataSource? Through(ResolvedNode relay)
    {
        var seen = new HashSet<ResolvedNode> { relay };
        var source = relay.Inputs[0];
        while (source?.Node is { Kind: NodeKind.Relay } next)
        {
            if (!seen.Add(next))
            {
                Error(next.Id, $"is part of a data cycle through {relay.Id}");
                return null;
            }
            source = next.Inputs[0];
        }
        return source;
    }

    // first real node past a flow relay or null, relays passed go into passed
    private ResolvedNode? Onward(ResolvedNode relay, List<ResolvedNode> passed)
    {
        ResolvedNode? next = relay;
        while (next is { Kind: NodeKind.Relay })
        {
            if (passed.Contains(next))
            {
                Error(next.Id, "is on a flow cycle of relays alone, which never ends");
                return null;
            }
            passed.Add(next);
            next = next.Exits.Length > 0 ? next.Exits[0] : null;
        }
        return next;
    }

    // wires leave a multi-input node from the node itself. each input's entry keeps only that input's exits
    // so flow through one input never looks like it could leave by another's
    private void SplitEntries()
    {
        foreach (var node in _nodes)
        {
            if (node.Entries is not { } entries)
                continue;
            var wired = (ResolvedNode?[])node.Exits.Clone();
            var leads = node.Overload.Shape!.EntryExits!;
            for (int entry = 0; entry < entries.Length; entry++)
            {
                var exits = entries[entry].Exits;
                for (int exit = 0; exit < exits.Length; exit++)
                    exits[exit] = Array.IndexOf(leads[entry], exit) >= 0 ? wired[exit] : null;
            }
        }
    }

    // sourced events "source" is a bound object, never a constant, never compiled in
    private void ResolveSource(ResolvedNode node, HashSet<string> used)
    {
        if (!node.Source.Values.TryGetValue("source", out var source))
        {
            if (node.Overload.Definition.SourceType != "slot")
                Unfinished(node, $"listens to no {node.Overload.Definition.SourceType} yet; point 'source' at one");
            return;
        }
        used.Add("source");
        if (source.Kind == GraphValueKind.Null)
        {
            node.SourceBinding = ScriptEventEntry.NoSource;
            return;
        }
        if (source.Kind != GraphValueKind.Binding)
        {
            Error(node.Id, "'source' is an object bound to the script");
            return;
        }
        if (source.Binding >= _bindings.Count)
        {
            Error(node.Id, $"'source' uses binding {source.Binding}, the graph declares {_bindings.Count}");
            return;
        }
        node.SourceBinding = source.Binding;
    }

    // drive target field, bound to the script and set on the node, never wired, so every machine finds it in its bindings
    private void ResolveDriveTarget(ResolvedNode node)
    {
        int target = node.Overload.Shape!.Target;
        var source = node.Inputs[target];
        if (source == null || source.Node != null || source.Constant is not { Binding: >= 0 } bound)
        {
            if (source?.Node != null)
                Error(node.Id, $"'{node.Overload.Inputs[target].Name}' is the field it holds, bound to the script, not wired");
            else
                Unfinished(node, $"holds no field yet; point '{node.Overload.Inputs[target].Name}' at the field it holds");
            return;
        }
        node.SourceBinding = bound.Binding;
        node.HeardBinding = OptionalBinding(node, node.Overload.Shape.Heard);
        node.HeardCountBinding = OptionalBinding(node, node.Overload.Shape.HeardCount);
    }

    // optional drive field input, when set it's a field bound to the script
    private int OptionalBinding(ResolvedNode node, int input)
    {
        if (input < 0 || node.Inputs[input] is not { } source)
            return -1;
        if (source.Node == null && source.Constant is { Binding: >= 0 } bound)
            return bound.Binding;
        if (source.Node == null && source.Constant is { Binding: < 0 })
            return -1;
        Error(node.Id, $"'{node.Overload.Inputs[input].Name}' is a field bound to the script, or nothing");
        return -1;
    }

    // timed event "seconds" = a number, 1 if unset, clamped to MinIntervalSeconds
    private void ResolveInterval(ResolvedNode node, HashSet<string> used)
    {
        node.IntervalSeconds = 1f;
        if (!node.Source.Values.TryGetValue("seconds", out var seconds))
            return;
        used.Add("seconds");
        if (seconds.Kind != GraphValueKind.Number || !double.IsFinite(seconds.Number) || seconds.Number <= 0d)
        {
            Error(node.Id, "'seconds' is a number of seconds above zero");
            return;
        }
        node.IntervalSeconds = (float)Math.Max(seconds.Number, MinIntervalSeconds);
    }

    // a Delays exit and an awaits answer exits arent edges, what follows runs in a later call
    private void CheckFlowCycles()
    {
        var index = new Dictionary<ResolvedNode, int>();
        var low = new Dictionary<ResolvedNode, int>();
        var onStack = new HashSet<ResolvedNode>();
        var stack = new Stack<ResolvedNode>();
        int counter = 0;

        foreach (var root in _nodes)
        {
            if (index.ContainsKey(root))
                continue;

            var work = new Stack<(ResolvedNode Node, int Exit)>();
            work.Push((root, 0));
            index[root] = low[root] = counter++;
            stack.Push(root);
            onStack.Add(root);

            while (work.Count > 0)
            {
                var (node, exit) = work.Pop();
                if (exit < node.Exits.Length)
                {
                    work.Push((node, exit + 1));
                    var next = node.Exits[exit];
                    if (next == null || !node.RunsNow(exit))
                        continue;
                    if (!index.ContainsKey(next))
                    {
                        index[next] = low[next] = counter++;
                        stack.Push(next);
                        onStack.Add(next);
                        work.Push((next, 0));
                    }
                    else if (onStack.Contains(next))
                    {
                        low[node] = Math.Min(low[node], index[next]);
                    }
                    continue;
                }

                if (work.Count > 0)
                {
                    var parent = work.Peek().Node;
                    low[parent] = Math.Min(low[parent], low[node]);
                }

                if (low[node] != index[node])
                    continue;

                var component = new List<ResolvedNode>();
                ResolvedNode member;
                do
                {
                    member = stack.Pop();
                    onStack.Remove(member);
                    component.Add(member);
                } while (member != node);

                bool cyclic = component.Count > 1 || node.Exits.Where((_, exit) => node.RunsNow(exit)).Contains(node);
                if (cyclic && !component.Any(n => n.IsLoop))
                {
                    var ids = string.Join(", ", component.Select(n => n.Id).Distinct().OrderBy(id => id, StringComparer.Ordinal));
                    foreach (var n in component)
                        Error(n.Id, $"is on a flow cycle ({ids}) that passes through no loop node");
                }
            }
        }
    }

    private void CheckDataCycles()
    {
        var state = new Dictionary<ResolvedNode, int>();
        foreach (var node in _nodes)
        {
            if (IsComputed(node))
                Visit(node);
        }

        void Visit(ResolvedNode node)
        {
            var path = new Stack<(ResolvedNode Node, int Input)>();
            if (state.GetValueOrDefault(node) != 0)
                return;
            state[node] = 1;
            path.Push((node, 0));
            while (path.Count > 0)
            {
                var (current, input) = path.Pop();
                if (input < current.Inputs.Length)
                {
                    path.Push((current, input + 1));
                    var source = current.Inputs[input]?.Node;
                    if (source == null || !IsComputed(source))
                        continue;
                    int seen = state.GetValueOrDefault(source);
                    if (seen == 1)
                        Error(source.Id, $"is part of a data cycle through {current.Id}");
                    else if (seen == 0)
                    {
                        state[source] = 1;
                        path.Push((source, 0));
                    }
                    continue;
                }
                state[current] = 2;
            }
        }

        static bool IsComputed(ResolvedNode node)
            => node.Kind is NodeKind.Value or NodeKind.Read or NodeKind.Constant or NodeKind.Memory or NodeKind.EvaluateFunction;
    }

    // a Function waits when its body can, a loop or Waiting Sequence when a turn can. each makes the other wait so
    // it runs till nothing changes
    // a wait = a Delay, an await, a call to a waiting Function, a loop or sequence that waits
    private void MarkWaits()
    {
        // an action that waits for what it set off, its setting on or wired. off it runs like any action
        foreach (var node in _nodes)
        {
            if (node.Kind != NodeKind.Action || node.Overload.Definition.WaitsFor is not { } setting)
                continue;
            int input = node.Overload.InputIndex(setting);
            if (input >= 0 && node.Inputs[input] is { } source && (source.Node != null || source.Constant?.Value is true))
                node.IsWaitingLoop = true;
        }
        var functions = _nodes.Where(n => n.Kind == NodeKind.Function).ToList();
        var loops = _nodes.Where(n => n.IsLoop && SettingOn(n, n.Overload.Shape!.WaitInput)
            || n.Overload.Shape is { Kind: FlowShapeKind.Sequence, Waits: true }).ToList();
        if (functions.Count == 0 && loops.Count == 0)
            return;
        var bodies = new Dictionary<ResolvedNode, List<ResolvedNode>>();
        foreach (var function in functions)
            bodies[function] = LogicalFlow(function);
        foreach (var loop in loops)
            bodies[loop] = LogicalFlow(TurnEntries(loop));
        bool changed = true;
        while (changed)
        {
            changed = false;
            foreach (var loop in loops)
            {
                if (loop.IsWaitingLoop || !bodies[loop].Any(Waits))
                    continue;
                loop.IsWaitingLoop = true;
                changed = true;
            }
            foreach (var function in functions)
            {
                if (function.IsAsync)
                    continue;
                foreach (var node in bodies[function])
                {
                    string? reason = node.IsDelay || node.IsAwait ? TitleOf(node)
                        : node.Kind == NodeKind.CallFunction && node.Function is { IsAsync: true } called ? $"it calls {called.FunctionName}, which waits"
                        : node.IsWaitingLoop ? $"its {TitleOf(node)} waits"
                        : null;
                    if (reason == null)
                        continue;
                    function.IsAsync = true;
                    function.WaitReason = reason;
                    changed = true;
                    break;
                }
            }
        }
        foreach (var node in _nodes)
        {
            if (node.Kind == NodeKind.CallFunction && node.Function is { IsAsync: true })
                node.IsAsyncCall = true;
        }

        static bool Waits(ResolvedNode node)
            => node.IsDelay || node.IsAwait || node.IsWaitingLoop || node.Kind == NodeKind.CallFunction && node.Function is { IsAsync: true };
    }

    // a bool setting a card set true. unset reads false, what a card saved before the setting existed did
    private static bool SettingOn(ResolvedNode node, int input)
        => input >= 0 && input < node.Inputs.Length && node.Inputs[input]?.Constant?.Value is true;

    // where a loops turns start, its body, or every step of a Waiting Sequence but the last which is what follows it
    internal static IEnumerable<ResolvedNode?> TurnEntries(ResolvedNode loop)
    {
        if (loop.Overload.Shape == null)
            yield break;
        var exits = loop.Overload.Shape.Exits;
        if (loop.Overload.Shape.Kind == FlowShapeKind.Sequence)
        {
            for (int step = 0; step < exits.Length - 1; step++)
                yield return loop.Exits[exits[step]];
            yield break;
        }
        yield return loop.Exits[exits[0]];
    }

    // where a waiting loops flow carries on once it is done, completed or a Waiting Sequence's last step
    internal static int DoneExit(ResolvedNode loop)
    {
        var exits = loop.Overload.Shape!.Exits;
        return loop.Overload.Shape.Kind == FlowShapeKind.Sequence ? exits[^1] : exits[1];
    }

    // every flow run after a wait inside a waiting loop names the word of the turn it runs in, so its waits count there.
    // same for whatever a waited on event's flow and an action that waits run
    private void MarkWords()
    {
        foreach (var root in _nodes.Where(n => n.IsWaitingLoop || n.Kind == NodeKind.Event && n.Overload.Definition.IsWaitedOn))
        {
            var entries = root.Kind == NodeKind.Event || root.Kind == NodeKind.Action ? root.Exits
                : TurnEntries(root).Append(root.Exits[DoneExit(root)]);
            foreach (var node in LogicalFlow(entries))
            {
                if (node.IsDelay || node.IsAwait || node.IsAsyncCall)
                    node.CarriesWord = true;
            }
        }
    }

    private static List<ResolvedNode> LogicalFlow(ResolvedNode root) => LogicalFlow(root.Exits);

    private static List<ResolvedNode> LogicalFlow(IEnumerable<ResolvedNode?> entries)
    {
        var seen = new HashSet<ResolvedNode>();
        var order = new List<ResolvedNode>();
        var pending = new Stack<ResolvedNode>();
        foreach (var exit in entries)
        {
            if (exit != null)
                pending.Push(exit);
        }
        while (pending.Count > 0)
        {
            var node = pending.Pop();
            if (!seen.Add(node))
                continue;
            order.Add(node);
            foreach (var next in node.Exits)
            {
                if (next != null)
                    pending.Push(next);
            }
        }
        return order;
    }

    private static string TitleOf(ResolvedNode node)
    {
        var path = node.Overload.Definition.Path;
        int slash = path.LastIndexOf('/');
        return slash >= 0 ? path[(slash + 1)..] : path;
    }

    // where a chain goes when it runs out, matching how the body is lowered. next Sequence step, a scopes leave and
    // what follows
    // or back to a loop whose own exit is followed separately. null is the end of the body
    private enum ResumeKind : byte { Step, Then, Loop }

    private sealed record Resume(ResumeKind Kind, ResolvedNode Node, int Index, Resume? Next)
    {
        public string Key => Next == null ? $"{(int)Kind}{Node.Tag}:{Index}" : $"{(int)Kind}{Node.Tag}:{Index}|{Next.Key}";
    }

    private const int EndsAtReturnBudget = 20000;

    // unknown shape or past the work bound = no refusal, a graph this cant read passes -xlinka
    private void CheckEndsAtReturn(ResolvedNode function)
    {
        var ends = new List<(ResolvedNode Node, int Exit)>();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        var pending = new Stack<(ResolvedNode? Node, Resume? Resume, ResolvedNode From, int Exit)>();
        pending.Push((function.Exits.Length > 0 ? function.Exits[0] : null, null, function, 0));
        int work = 0;
        while (pending.Count > 0)
        {
            if (++work > EndsAtReturnBudget)
                return;
            var (node, resume, from, exit) = pending.Pop();
            if (!seen.Add($"{node?.Tag ?? -1}/{from.Tag}:{exit}/{resume?.Key}"))
                continue;

            if (node == null)
            {
                if (resume == null)
                {
                    ends.Add((from, exit));
                    continue;
                }
                var back = resume.Node;
                var steps = back.Overload.Shape!.Exits;
                switch (resume.Kind)
                {
                    case ResumeKind.Step:
                        int at = steps[resume.Index];
                        pending.Push((back.Exits[at], resume.Index + 1 < steps.Length ? resume with { Index = resume.Index + 1 } : resume.Next, back, at));
                        break;
                    case ResumeKind.Then:
                        pending.Push((back.Exits[resume.Index], resume.Next, back, resume.Index));
                        break;
                }
                continue;
            }

            switch (node.Kind)
            {
                case NodeKind.Return:
                    continue;
                // a failure with nothing on failed ends the body and the Function returns its defaults
                // not a missing Return
                case NodeKind.Action when node.FailsAway:
                    pending.Push((node.Exits[0], resume, node, 0));
                    pending.Push((node.Exits[node.FailedExit], resume, node, node.FailedExit));
                    continue;
                case NodeKind.Action:
                case NodeKind.WriteVariable:
                case NodeKind.Pulse:
                case NodeKind.CallFunction when !node.IsAsyncCall:
                    pending.Push((node.Exits.Length > 0 ? node.Exits[0] : null, resume, node, 0));
                    continue;
            }

            var shape = node.Overload.Shape;
            if (shape == null || node.IsDelay || node.IsAwait || node.IsAsyncCall)
                return;
            var exits = shape.Exits;
            switch (shape.Kind)
            {
                case FlowShapeKind.Branch:
                case FlowShapeKind.Toggle:
                case FlowShapeKind.Watch:
                case FlowShapeKind.Cooldown when exits.Length > 1:
                    pending.Push((node.Exits[exits[0]], resume, node, exits[0]));
                    pending.Push((node.Exits[exits[1]], resume, node, exits[1]));
                    break;
                // a second arrival in a frame ends the body and the Function returns its defaults
                case FlowShapeKind.Cooldown:
                    pending.Push((node.Exits[exits[0]], resume, node, exits[0]));
                    break;
                case FlowShapeKind.Stopwatch:
                    pending.Push((node.Exits[exits[node.Entry]], resume, node, exits[node.Entry]));
                    break;
                case FlowShapeKind.Once:
                    if (node.Entry == 0)
                        pending.Push((node.Exits[exits[0]], resume, node, exits[0]));
                    pending.Push((null, resume, node, -1));
                    break;
                case FlowShapeKind.Latch:
                    pending.Push((node.Exits[exits[node.Entry]], resume, node, exits[node.Entry]));
                    break;
                // an index past its exits ends the body and the Function returns its defaults
                case FlowShapeKind.Switch:
                    foreach (int each in exits)
                        pending.Push((node.Exits[each], resume, node, each));
                    break;
                case FlowShapeKind.Change:
                    pending.Push((node.Exits[exits[0]], resume, node, exits[0]));
                    break;
                case FlowShapeKind.Scope:
                    pending.Push((node.Exits[exits[0]], new Resume(ResumeKind.Then, node, exits[1], resume), node, exits[0]));
                    break;
                case FlowShapeKind.Sequence:
                    if (exits.Length == 0)
                        pending.Push((null, resume, node, -1));
                    else
                        pending.Push((node.Exits[exits[0]], exits.Length > 1 ? new Resume(ResumeKind.Step, node, 1, resume) : resume, node, exits[0]));
                    break;
                case FlowShapeKind.Repeat:
                case FlowShapeKind.While:
                case FlowShapeKind.Each:
                case FlowShapeKind.Range:
                case FlowShapeKind.ListEach:
                    pending.Push((node.Exits[exits[0]], new Resume(ResumeKind.Loop, node, 0, null), node, exits[0]));
                    pending.Push((node.Exits[exits[1]], resume, node, exits[1]));
                    break;
                default:
                    return;
            }
        }

        string name = function.FunctionName ?? function.Id;
        foreach (var (node, exit) in ends)
        {
            if (_deadEnds.Contains((node, exit)))
                continue;
            if (node == function)
                Error(node.Id, "gives values back but its body never reaches a Return; run next to a Return, or have it give nothing back");
            else if (exit < 0)
                Error(node.Id, $"ends {name} without a Return after its first run, while {name} gives values back; wire it to a Return, or have {name} give nothing back");
            else
                Error(node.Id, $"'{Shown(node).FlowOutputs[exit]}' ends {name} without a Return, while {name} gives values back; wire it to a Return, or have {name} give nothing back");
        }
    }

    private void CheckFunctions()
    {
        var functions = _nodes.Where(n => n.Kind == NodeKind.Function).ToList();
        if (functions.Count == 0 && !_nodes.Any(n => n.Kind == NodeKind.Return))
            return;

        var named = new Dictionary<string, ResolvedNode>(StringComparer.Ordinal);
        foreach (var function in functions)
        {
            string name = function.FunctionName ?? function.Id;
            if (!named.TryAdd(name, function))
            {
                Error(function.Id, $"is called '{name}' like {named[name].Id}; two Functions never share a name");
                Error(named[name].Id, $"is called '{name}' like {function.Id}; two Functions never share a name");
            }
        }

        // walk every flow from its event or Function root through every exit
        // only reached nodes get lowered, so an unreached Return has to be caught here
        var reachedBy = new Dictionary<ResolvedNode, List<ResolvedNode>>();
        foreach (var root in _nodes)
        {
            if (root.Kind is not (NodeKind.Event or NodeKind.Function))
                continue;
            foreach (var node in LogicalFlow(root))
            {
                if (node.IsDelay || node.IsAwait || node.IsAsyncCall || node.IsWaitingLoop)
                    (node.Owners ??= new HashSet<ResolvedNode>()).Add(root);
                if (node.Kind != NodeKind.Return || node.Function is not { } owner)
                    continue;
                if (!reachedBy.TryGetValue(node, out var roots))
                    reachedBy[node] = roots = new List<ResolvedNode>();
                roots.Add(root);
                if (root != owner)
                {
                    Error(node.Id, root.Kind == NodeKind.Function
                        ? $"returns from {owner.FunctionName}, but runs in the body of {root.FunctionName}"
                        : $"returns from {owner.FunctionName}, but runs in {root.Id}'s flow; a Return only ends its own Function's body");
                }
            }
        }
        foreach (var node in _nodes)
        {
            if (node.Kind == NodeKind.Return && node.Function is { } owner && !reachedBy.ContainsKey(node))
                Error(node.Id, $"is never reached; run it from the body of {owner.FunctionName}");
            if (node.IsDelay || node.IsAwait || node.IsAsyncCall || node.IsWaitingLoop)
                node.CarriesWord = node.Owners?.Any(o => o.Kind == NodeKind.Function) == true;
        }

        foreach (var function in functions)
        {
            if (!function.IsAsync && function.Overload.FunctionSignature is { Outputs.Count: > 0 })
                CheckEndsAtReturn(function);
        }

        // pure = next goes straight to this Functions Return, fed only by its arguments and flow-free values
        foreach (var function in functions)
        {
            if (function.Exits.Length > 0 && function.Exits[0] is { Kind: NodeKind.Return } only && only.Function == function
                && NeedsNoFlow(only, new HashSet<ResolvedNode>(), function))
                function.PureReturn = only;
        }

        var evaluates = new Dictionary<ResolvedNode, List<ResolvedNode>>();
        foreach (var node in _nodes)
        {
            if (node.Kind != NodeKind.EvaluateFunction || node.Function is not { } target)
                continue;
            if (target.IsAsync)
                Error(node.Id, $"{target.FunctionName} waits ({target.WaitReason}), so it cannot be evaluated as a value; use Call Function");
            else if (!target.IsPure)
                Error(node.Id, $"evaluates {target.FunctionName}, whose body runs flow; use Call Function, or have its next go straight to a Return");
        }
        foreach (var function in functions)
        {
            if (function.IsPure)
                evaluates[function] = EvaluatedIn(function.PureReturn!);
        }
        foreach (var (function, inside) in evaluates)
        {
            foreach (var evaluate in inside)
            {
                if (evaluate.Function is { IsPure: true } target && Reaches(target, function))
                    Error(evaluate.Id, $"makes {function.FunctionName} evaluate itself, which never ends; recurse with Call Function and an If");
            }
        }

        // Evaluate Function nodes a Return's values are computed through
        static List<ResolvedNode> EvaluatedIn(ResolvedNode body)
        {
            var found = new List<ResolvedNode>();
            var seen = new HashSet<ResolvedNode>();
            var pending = new Stack<ResolvedNode>();
            foreach (var input in body.Inputs)
            {
                if (input?.Node is { } source)
                    pending.Push(source);
            }
            while (pending.Count > 0)
            {
                var node = pending.Pop();
                if (!seen.Add(node) || node.Kind is not (NodeKind.Value or NodeKind.Read or NodeKind.Constant or NodeKind.Memory
                        or NodeKind.EvaluateFunction))
                    continue;
                if (node.Kind == NodeKind.EvaluateFunction)
                    found.Add(node);
                foreach (var input in node.Inputs)
                {
                    if (input?.Node is { } source)
                        pending.Push(source);
                }
            }
            return found;
        }

        // true if evaluating from reaches to through the pure Functions it evaluates
        bool Reaches(ResolvedNode from, ResolvedNode to)
        {
            var seen = new HashSet<ResolvedNode>();
            var pending = new Stack<ResolvedNode>();
            pending.Push(from);
            while (pending.Count > 0)
            {
                var function = pending.Pop();
                if (function == to)
                    return true;
                if (!seen.Add(function) || !evaluates.TryGetValue(function, out var inside))
                    continue;
                foreach (var evaluate in inside)
                {
                    if (evaluate.Function is { IsPure: true } next)
                        pending.Push(next);
                }
            }
            return false;
        }
    }

    // outputs read after a wait get carried unless theyre worked out again there, carry sets spread through delay
    // chains and loops till nothing changes
    // held reads rerun, stored values and latches stay live and Function arguments come from the call. await
    // answers, async continuations and waiting loops follow the same rule minus their own payload - xlinka
    private void ComputeCarries()
    {
        var delays = _nodes.Where(Continues).ToList();
        if (delays.Count == 0)
            return;
        // per node what it never carries, what its own later calls work out, itself, and for an await what its next makes,
        // which doesnt exist yet when the answer's values are kept
        var runs = new Dictionary<ResolvedNode, HashSet<ResolvedNode>>();
        var carries = new Dictionary<ResolvedNode, HashSet<(ResolvedNode Node, int Output)>>();
        var armed = new Dictionary<ResolvedNode, List<ResolvedNode>>();
        foreach (var delay in delays)
        {
            var flow = ContinuedFlow(delay);
            var barred = new HashSet<ResolvedNode>(flow.Select(n => n.First)) { delay.First };
            if (delay.IsAwait && delay.Exits.Length > 0)
                barred.UnionWith(FlowFrom(delay.Exits[0]).Select(n => n.First));
            runs[delay] = barred;
            var reads = new HashSet<(ResolvedNode Node, int Output)>();
            var seen = new HashSet<ResolvedNode>();
            foreach (var node in flow)
                ReadsBefore(node, seen, reads);
            reads.RemoveWhere(read => barred.Contains(read.Node));
            carries[delay] = reads;
            armed[delay] = flow.Where(Continues).Select(n => n.First).Distinct().ToList();
        }
        bool grew = true;
        while (grew)
        {
            grew = false;
            foreach (var delay in delays)
            {
                foreach (var next in armed[delay])
                {
                    foreach (var read in carries[next].ToList())
                    {
                        if (!runs[delay].Contains(read.Node) && carries[delay].Add(read))
                            grew = true;
                    }
                }
            }
        }
        foreach (var delay in delays)
            delay.Carried = carries[delay].OrderBy(c => c.Node.Tag).ThenBy(c => c.Output).ToList();
    }

    private static bool Continues(ResolvedNode node) => node.IsDelay || node.IsAwait || node.IsAsyncCall || node.IsWaitingLoop;

    // flow nodes the calls that carry on from node run, each to where it waits again
    private static List<ResolvedNode> ContinuedFlow(ResolvedNode node)
    {
        IEnumerable<ResolvedNode?> entries;
        if (node.IsDelay)
            entries = new[] { node.Exits[node.Overload.Shape!.Exits[0]] };
        else if (node.IsWaitingLoop && node.Kind == NodeKind.Action)
            entries = node.Exits;
        else if (node.IsWaitingLoop)
            entries = TurnEntries(node).Append(node.Exits[DoneExit(node)]);
        else if (node.IsAsyncCall)
            entries = new[] { node.Exits.Length > 0 ? node.Exits[0] : null };
        else
            entries = node.Exits.Skip(1);
        var flow = new List<ResolvedNode>();
        var seen = new HashSet<ResolvedNode>();
        foreach (var entry in entries)
        {
            foreach (var each in FlowFrom(entry))
            {
                if (seen.Add(each))
                    flow.Add(each);
            }
        }
        return flow;
    }

    // flow nodes one call runs from entry, every exit except a Delays then, an awaits answers and what follows a
    // waiting call, which all run in calls of their own
    private static List<ResolvedNode> FlowFrom(ResolvedNode? entry)
    {
        var order = new List<ResolvedNode>();
        var seen = new HashSet<ResolvedNode>();
        var pending = new Stack<ResolvedNode>();
        if (entry != null)
            pending.Push(entry);
        while (pending.Count > 0)
        {
            var node = pending.Pop();
            if (!seen.Add(node))
                continue;
            order.Add(node);
            for (int exit = 0; exit < node.Exits.Length; exit++)
            {
                if (node.Exits[exit] is { } next && node.RunsNow(exit))
                    pending.Push(next);
            }
        }
        return order;
    }

    private static void ReadsBefore(ResolvedNode node, HashSet<ResolvedNode> seen, HashSet<(ResolvedNode Node, int Output)> reads)
    {
        var pending = new Stack<ResolvedNode>();
        pending.Push(node);
        while (pending.Count > 0)
        {
            var at = pending.Pop();
            foreach (var input in at.Inputs)
            {
                if (input?.Node is not { } from)
                    continue;
                switch (from.Kind)
                {
                    case NodeKind.Event:
                    case NodeKind.Action:
                    case NodeKind.CallFunction:
                    case NodeKind.Await:
                    case NodeKind.Flow when from.Overload.Shape?.Kind is not (FlowShapeKind.Latch or FlowShapeKind.Stopwatch):
                        reads.Add((from.First, input.Output));
                        break;
                    case NodeKind.Value:
                    case NodeKind.Read:
                    case NodeKind.Constant:
                    case NodeKind.Memory:
                    case NodeKind.EvaluateFunction:
                        if (seen.Add(from))
                            pending.Push(from);
                        break;
                }
            }
        }
    }

    private CompileResult Emit(string hash)
    {
        var module = new WasmModuleBuilder();

        int stringImport = module.ImportFunction(RuntimeModule, StringImport,
            new WasmFuncType(new[] { WasmValueType.I32, WasmValueType.I32 }, new[] { WasmValueType.I32 }));
        int urlImport = AllConstants().Any(c => c.Value is Uri)
            ? module.ImportFunction(RuntimeModule, UrlImport, new WasmFuncType(new[] { WasmValueType.I32, WasmValueType.I32 }, new[] { WasmValueType.I32 }))
            : -1;
        int bigImport = AllConstants().Any(c => c.Value is ScriptBigInt)
            ? module.ImportFunction(RuntimeModule, BigIntImport, new WasmFuncType(new[] { WasmValueType.I32, WasmValueType.I32 }, new[] { WasmValueType.I32 }))
            : -1;

        var imports = new List<NodeOverload>();
        var importIndex = new Dictionary<string, int>(StringComparer.Ordinal);
        int Import(NodeOverload overload)
        {
            // a former name's view calls its real overload, one import with the new node's cards -xlinka
            var linked = overload.Folds ?? overload.Real;
            if (!importIndex.TryGetValue(linked.ImportName, out int function))
            {
                function = module.ImportFunction(NodeModule, linked.ImportName, linked.ImportType!);
                importIndex.Add(linked.ImportName, function);
                imports.Add(linked);
            }
            return function;
        }
        // one import per node so whatever goes wrong in the handed function lands on the right card
        var nodeCalls = new List<ScriptNodeCallEntry>();
        foreach (var node in _nodes)
        {
            // picks work their picked input out in place and call nothing
            if (node.Overload.Definition.TakesFunction != null && node.Overload.IsHostCall)
            {
                var own = node.Overload.Real;
                var name = own.ImportName + "@" + node.Id;
                node.ImportIndex = module.ImportFunction(NodeModule, name, own.ImportType!);
                nodeCalls.Add(new ScriptNodeCallEntry(node.Id, name, own));
            }
            else if (node.Overload.IsHostCall && node.Overload.Pick == PickKind.None)
                node.ImportIndex = Import(node.Overload);
            if (node.Overload.Fires is { } fires)
                node.FiresImport = Import(fires);
            if (node.Helpers.Length > 0)
                node.HelperImports = node.Helpers.Select(h => h.IsHostCall ? Import(h) : -1).ToArray();
        }

        // each Call Script Function gets its own import, typed for its ports
        var scriptCalls = new List<ScriptCallEntry>();
        foreach (var node in _nodes.Where(n => n.Overload.Definition.IsScriptCall))
        {
            var type = new WasmFuncType(new[] { WasmValueType.I32, WasmValueType.I32 }.Concat(node.Overload.Inputs.SelectMany(p => p.Type.Lanes)).ToArray(),
                Array.Empty<WasmValueType>());
            var name = ScriptCallImportPrefix + node.Id;
            node.ImportIndex = module.ImportFunction(RuntimeModule, name, type);
            scriptCalls.Add(new ScriptCallEntry(node.Id, name, type, node.FunctionName!, node.Overload.FunctionSignature!, node.Overload));
        }

        // each Call Method gets its own import typed for its ports, one that waits starts like a script call. Run Script
        // Function is called the same way, the host tells the two apart by the node
        var methodCalls = new List<ScriptMethodEntry>();
        foreach (var node in _nodes.Where(n => n.Overload.Definition.IsMethodCall || n.Overload.Definition.IsScriptRun
            || n.Overload.Definition.IsValueCall))
        {
            bool waits = node.Kind == NodeKind.Await;
            var lanes = node.Overload.Inputs.SelectMany(p => p.Type.Lanes);
            var type = waits
                ? new WasmFuncType(new[] { WasmValueType.I32, WasmValueType.I32 }.Concat(lanes).ToArray(), Array.Empty<WasmValueType>())
                : new WasmFuncType(lanes.ToArray(), node.Overload.Outputs.SelectMany(p => p.Type.Lanes).ToArray());
            var name = MethodImportPrefix + node.Id;
            node.ImportIndex = module.ImportFunction(RuntimeModule, name, type);
            methodCalls.Add(new ScriptMethodEntry(node.Id, name, type, node.Overload.FunctionSignature!, node.Overload, waits));
        }

        int timerImport = -1;
        var delays = _nodes.Where(n => n.IsDelay).ToList();
        for (int i = 0; i < delays.Count; i++)
            delays[i].TimerIndex = i;
        int framesImport = -1;
        if (delays.Count > 0)
        {
            timerImport = module.ImportFunction(RuntimeModule, TimerImport,
                new WasmFuncType(new[] { WasmValueType.I32, WasmValueType.F32 }, Array.Empty<WasmValueType>()));
        }
        if (delays.Any(n => n.Overload.Shape!.InFrames))
            framesImport = module.ImportFunction(RuntimeModule, TimerFramesImport,
                new WasmFuncType(new[] { WasmValueType.I32, WasmValueType.I32 }, Array.Empty<WasmValueType>()));
        int randomImport = -1;
        if (_nodes.Any(n => n.Overload.Shape is { Random: true }))
            randomImport = module.ImportFunction(RuntimeModule, RandomBelowImport, new WasmFuncType(new[] { WasmValueType.I32 }, new[] { WasmValueType.I32 }));
        foreach (var delay in delays)
        {
            if (delay.Carried.Count > 0)
                delay.CarryImport = module.ImportFunction(RuntimeModule, CarryImportPrefix + delay.Id,
                    new WasmFuncType(delay.Carried.SelectMany(c => c.Node.Overload.Outputs[c.Output].Type.Lanes).ToArray(), Array.Empty<WasmValueType>()));
        }

        var awaits = _nodes.Where(n => n.IsAwait || n.IsAsyncCall).ToList();
        for (int i = 0; i < awaits.Count; i++)
            awaits[i].AwaitIndex = i;

        int nowImport = -1;
        if (_nodes.Any(n => n.Overload.Shape?.Kind is FlowShapeKind.Cooldown or FlowShapeKind.Follow or FlowShapeKind.FrameDelta or FlowShapeKind.Stopwatch))
            nowImport = module.ImportFunction(RuntimeModule, NowImport, new WasmFuncType(Array.Empty<WasmValueType>(), new[] { WasmValueType.F64 }));
        int eachCount = -1, eachItem = -1;
        if (_nodes.Any(n => n.Overload.Shape?.Kind == FlowShapeKind.Each))
        {
            eachCount = module.ImportFunction(RuntimeModule, EachCountImport,
                new WasmFuncType(new[] { WasmValueType.I32, WasmValueType.I32 }, new[] { WasmValueType.I32 }));
            eachItem = module.ImportFunction(RuntimeModule, EachItemImport,
                new WasmFuncType(new[] { WasmValueType.I32, WasmValueType.I32, WasmValueType.I32 }, new[] { WasmValueType.I32 }));
        }
        int eachQuery = -1;
        if (_nodes.Any(n => n.Overload.Shape is { Kind: FlowShapeKind.Each, Query.Length: > 0 }))
            eachQuery = module.ImportFunction(RuntimeModule, EachQueryImport, EachQueryType);
        int liveImport = -1;
        if (_nodes.Any(n => n.Overload.Shape is { Kind: FlowShapeKind.Watch } watch && n.Overload.Inputs[watch.Input].Type.IsHandle
                || n.Kind == NodeKind.Event && n.Overload is { BecomesAny: true, Becomes: >= 0 } any && any.Inputs[any.Becomes].Type.IsHandle))
            liveImport = module.ImportFunction(RuntimeModule, LiveImport, new WasmFuncType(new[] { WasmValueType.I32 }, new[] { WasmValueType.I32 }));

        // waiting Function imports = word of the call the next Delay or await starts in, async call ticket callOpen
        // and end of its first stretch callEnd
        // argument read after a wait, and per Function its kept args and Return value
        int wordImport = -1, callOpen = -1, callEnd = -1, argument = -1;
        var waiting = _nodes.Where(n => n.Kind == NodeKind.Function && n.IsAsync).ToList();
        if (waiting.Count > 0 || _nodes.Any(n => n.IsWaitingLoop || n.CarriesWord || n.Kind == NodeKind.Event && n.Overload.Definition.IsWaitedOn))
            wordImport = module.ImportFunction(RuntimeModule, WordImport, new WasmFuncType(new[] { WasmValueType.I32 }, Array.Empty<WasmValueType>()));
        if (_nodes.Any(n => n.IsAsyncCall))
        {
            callOpen = module.ImportFunction(RuntimeModule, CallOpenImport,
                new WasmFuncType(new[] { WasmValueType.I32, WasmValueType.I32 }, new[] { WasmValueType.I32 }));
            callEnd = module.ImportFunction(RuntimeModule, CallEndImport, new WasmFuncType(new[] { WasmValueType.I32 }, Array.Empty<WasmValueType>()));
        }
        if (waiting.Any(n => n.Overload.FunctionSignature!.Inputs.Count > 0))
        {
            argument = module.ImportFunction(RuntimeModule, ArgumentImport,
                new WasmFuncType(new[] { WasmValueType.I32, WasmValueType.I32, WasmValueType.I32 }, new[] { WasmValueType.I64 }));
        }
        foreach (var node in waiting)
        {
            var signature = node.Overload.FunctionSignature!;
            node.DoneImport = module.ImportFunction(RuntimeModule, FunctionDoneImportPrefix + node.FunctionName,
                new WasmFuncType(new[] { WasmValueType.I32 }.Concat(signature.Outputs.SelectMany(p => p.Type.Lanes)).ToArray(), Array.Empty<WasmValueType>()));
            if (signature.Inputs.Count > 0)
                node.KeepImport = module.ImportFunction(RuntimeModule, FunctionKeepImportPrefix + node.FunctionName,
                    new WasmFuncType(new[] { WasmValueType.I32 }.Concat(signature.Inputs.SelectMany(p => p.Type.Lanes)).ToArray(), Array.Empty<WasmValueType>()));
        }
        // what awaits and async calls carry into the answers, handed over just before each starts
        foreach (var node in awaits)
        {
            if (node.Carried.Count > 0)
                node.CarryImport = module.ImportFunction(RuntimeModule, CarryImportPrefix + node.Id,
                    new WasmFuncType(node.Carried.SelectMany(c => c.Node.Overload.Outputs[c.Output].Type.Lanes).ToArray(), Array.Empty<WasmValueType>()));
        }

        // Local Values live with the run, each read and write is a host call on the running flow's run
        var locals = new List<ScriptLocalEntry>();
        foreach (var node in _nodes.Where(n => n.IsLocal))
        {
            var type = node.Overload.Outputs[0].Type;
            string get = LocalImportPrefix + node.Id, set = LocalSetImportPrefix + node.Id;
            node.ImportIndex = module.ImportFunction(RuntimeModule, get, new WasmFuncType(Array.Empty<WasmValueType>(), type.Lanes.ToArray()));
            node.LocalSetImport = module.ImportFunction(RuntimeModule, set, new WasmFuncType(type.Lanes.ToArray(), Array.Empty<WasmValueType>()));
            var initial = node.Initial ?? ConstantValue.Default(type);
            var lanes = new ulong[type.LaneCount];
            if (!type.IsHandle)
                LaneCodec.Write(type, initial.Value, lanes, null);
            locals.Add(new ScriptLocalEntry(node.Id, type, get, set)
            {
                InitialLanes = lanes,
                InitialThing = type.IsHandle && initial.Binding < 0 ? initial.Value : null,
                InitialBinding = type.IsHandle ? initial.Binding : -1,
            });
        }

        // waiting loops = opened under the flow's word, a turn number and a park check per turn, closed when done
        var waitingLoops = _nodes.Where(n => n.IsWaitingLoop).ToList();
        int loopOpen = -1, loopTurn = -1, loopPark = -1, loopClose = -1, loopInt = -1, loopOf = -1, loopParent = -1;
        if (waitingLoops.Count > 0)
        {
            var i32 = WasmValueType.I32;
            loopOpen = module.ImportFunction(RuntimeModule, LoopOpenImport, new WasmFuncType(new[] { i32, i32, i32, i32, i32, i32 }, new[] { i32 }));
            loopTurn = module.ImportFunction(RuntimeModule, LoopTurnImport, new WasmFuncType(new[] { i32 }, new[] { i32 }));
            loopPark = module.ImportFunction(RuntimeModule, LoopParkImport, new WasmFuncType(new[] { i32 }, new[] { i32 }));
            loopClose = module.ImportFunction(RuntimeModule, LoopCloseImport, new WasmFuncType(new[] { i32 }, Array.Empty<WasmValueType>()));
            loopInt = module.ImportFunction(RuntimeModule, LoopIntImport, new WasmFuncType(new[] { i32, i32 }, new[] { i32 }));
            loopOf = module.ImportFunction(RuntimeModule, LoopOfImport, new WasmFuncType(new[] { i32 }, new[] { i32 }));
            loopParent = module.ImportFunction(RuntimeModule, LoopParentImport, new WasmFuncType(new[] { i32 }, new[] { i32 }));
        }
        for (int i = 0; i < waitingLoops.Count; i++)
        {
            var node = waitingLoops[i];
            node.LoopIndex = i;
            if (node.Carried.Count > 0)
                node.LoopKeepImport = module.ImportFunction(RuntimeModule, LoopKeepImportPrefix + node.Id,
                    new WasmFuncType(new[] { WasmValueType.I32 }.Concat(node.Carried.SelectMany(c => c.Node.Overload.Outputs[c.Output].Type.Lanes)).ToArray(),
                        Array.Empty<WasmValueType>()));
            // an action that waits keeps what it gave and whether it failed for what follows it
            if (node.Kind == NodeKind.Action)
                node.LoopOutImport = module.ImportFunction(RuntimeModule, LoopOutImportPrefix + node.Id,
                    new WasmFuncType(new[] { WasmValueType.I32 }.Concat(node.Overload.Outputs.SelectMany(o => o.Type.Lanes)).Append(WasmValueType.I32).ToArray(),
                        Array.Empty<WasmValueType>()));
        }
        int ambient = _nodes.Any(n => n.Kind == NodeKind.Event && n.Overload.Definition.IsWaitedOn)
            ? module.ImportFunction(RuntimeModule, AmbientImport, new WasmFuncType(Array.Empty<WasmValueType>(), new[] { WasmValueType.I32 }))
            : -1;

        // whether the last action call failed, host sets it on every action call and its read right after. a global
        // read costs nothing next to a host call -xlinka
        int failed = -1;
        if (_nodes.Any(n => n.FailedExit >= 0))
        {
            failed = module.AddGlobal(new WasmGlobalType(WasmValueType.I32, true), WasmConstInit.I32(0));
            module.Export(FailedExport, WasmExternKind.Global, failed);
        }
        // shared Once, Toggle and Latch keep their bool wherever the host puts it so every machine reads the one value
        var sharedFlags = new List<string>();
        int flagGet = -1, flagSet = -1;
        foreach (var node in _nodes.Where(n => n.Overload.Shape is { Shared: true }))
        {
            node.FlagKey = sharedFlags.Count;
            sharedFlags.Add(node.Id);
        }
        if (sharedFlags.Count > 0)
        {
            flagGet = module.ImportFunction(RuntimeModule, FlagGetImport, new WasmFuncType(new[] { WasmValueType.I32 }, new[] { WasmValueType.I32 }));
            flagSet = module.ImportFunction(RuntimeModule, FlagSetImport,
                new WasmFuncType(new[] { WasmValueType.I32, WasmValueType.I32 }, Array.Empty<WasmValueType>()));
        }
        // a Stopwatch is kept by the host where every machine reads the same one and it saves with the nodes
        var stopwatches = new List<string>();
        int watchDo = -1, watchTime = -1, watchRunning = -1;
        foreach (var node in _nodes.Where(n => n.Overload.Shape?.Kind == FlowShapeKind.Stopwatch && SettingOn(n, n.Overload.Shape.ShareInput)))
        {
            node.WatchKey = stopwatches.Count;
            stopwatches.Add(node.Id);
        }
        if (stopwatches.Count > 0)
        {
            watchDo = module.ImportFunction(RuntimeModule, WatchDoImport, new WasmFuncType(new[] { WasmValueType.I32, WasmValueType.I32 }, Array.Empty<WasmValueType>()));
            watchTime = module.ImportFunction(RuntimeModule, WatchTimeImport, new WasmFuncType(new[] { WasmValueType.I32 }, new[] { WasmValueType.F64 }));
            watchRunning = module.ImportFunction(RuntimeModule, WatchRunningImport, new WasmFuncType(new[] { WasmValueType.I32 }, new[] { WasmValueType.I32 }));
        }
        var runtime = new RuntimeImports(timerImport, nowImport, eachCount, eachItem, eachQuery, liveImport, wordImport, callOpen, callEnd, argument,
            failed, flagGet, flagSet, framesImport, randomImport, loopOpen, loopTurn, loopPark, loopClose, loopInt, loopOf, loopParent, ambient,
            watchDo, watchTime, watchRunning);

        // every constant string, deduped, laid out after the continuation stack
        var strings = new Dictionary<string, (int Offset, int Length, int Global)>(StringComparer.Ordinal);
        var data = new List<byte>();
        foreach (var constant in AllConstants())
        {
            if (constant.Value is not string text || constant.Type.Kind != ScriptTypeKind.Handle || strings.ContainsKey(text))
                continue;
            var utf8 = Encoding.UTF8.GetBytes(text);
            int global = module.AddGlobal(new WasmGlobalType(WasmValueType.I32, true), WasmConstInit.I32(0));
            strings.Add(text, (StackBytes + data.Count, utf8.Length, global));
            data.AddRange(utf8);
        }
        var urls = new Dictionary<string, (int Offset, int Length, int Global)>(StringComparer.Ordinal);
        foreach (var constant in AllConstants())
        {
            if (constant.Value is not Uri url)
                continue;
            if (!urls.TryGetValue(url.OriginalString, out var made))
            {
                var utf8 = Encoding.UTF8.GetBytes(url.OriginalString);
                made = (StackBytes + data.Count, utf8.Length, module.AddGlobal(new WasmGlobalType(WasmValueType.I32, true), WasmConstInit.I32(0)));
                urls.Add(url.OriginalString, made);
                data.AddRange(utf8);
            }
            constant.Global = made.Global;
        }
        // same for constant big integers, keyed by their digits
        var bigs = new Dictionary<string, (int Offset, int Length, int Global)>(StringComparer.Ordinal);
        foreach (var constant in AllConstants())
        {
            if (constant.Value is not ScriptBigInt big)
                continue;
            string digits = big.ToString();
            if (!bigs.TryGetValue(digits, out var made))
            {
                var utf8 = Encoding.UTF8.GetBytes(digits);
                made = (StackBytes + data.Count, utf8.Length, module.AddGlobal(new WasmGlobalType(WasmValueType.I32, true), WasmConstInit.I32(0)));
                bigs.Add(digits, made);
                data.AddRange(utf8);
            }
            constant.Global = made.Global;
        }

        uint pages = (uint)((StackBytes + data.Count + 65535) / 65536);
        module.AddMemory(pages, pages);
        if (data.Count > 0)
            module.AddActiveData(WasmConstInit.I32(StackBytes), data.ToArray());

        var variables = new List<ScriptVariableEntry>();
        var stringVariables = new List<(int Global, string Text)>();
        var urlVariables = new List<(int Global, int From)>();
        var bigVariables = new List<(int Global, int From)>();
        foreach (var node in _nodes.Where(n => n.Kind == NodeKind.StoredVariable && !n.IsLocal))
        {
            var type = node.Overload.Outputs[0].Type;
            var initial = node.Initial ?? ConstantValue.Default(type);
            var raw = new ulong[type.LaneCount];
            if (initial.Binding >= 0)
                raw[0] = LaneCodec.FromInt(initial.Binding + 1);
            else if (initial.Value is not string)
                LaneCodec.Write(type, initial.Value, raw, null);

            node.Globals = new int[type.LaneCount];
            var exports = new string[type.LaneCount];
            for (int lane = 0; lane < type.LaneCount; lane++)
            {
                node.Globals[lane] = module.AddGlobal(new WasmGlobalType(type.Lanes[lane], true), ConstOf(type.Lanes[lane], raw[lane]));
                exports[lane] = $"{VariableExportPrefix}{node.Id}.{lane}";
                module.Export(exports[lane], WasmExternKind.Global, node.Globals[lane]);
            }
            if (initial.Value is string text)
                stringVariables.Add((node.Globals[0], text));
            else if (initial.Value is Uri)
                urlVariables.Add((node.Globals[0], initial.Global));
            else if (initial.Value is ScriptBigInt)
                bigVariables.Add((node.Globals[0], initial.Global));
            variables.Add(new ScriptVariableEntry(node.Id, node.VariableName ?? node.Id, type, exports));
        }

        var memory = new List<ScriptMemoryEntry>();
        foreach (var node in _nodes)
        {
            // events waiting for an input to turn, whether theyve looked yet and the lanes seen last
            // not carried in a swap same as Watch. a kept thing stays held between calls or its number goes to another
            if (node.Kind == NodeKind.Event && node.Overload.Becomes >= 0)
            {
                var looked = node.Overload.BecomesAny ? node.Overload.Inputs[node.Overload.Becomes].Type : ScriptTypes.Bool;
                node.Globals = new int[looked.LaneCount + 1];
                node.Globals[0] = module.AddGlobal(new WasmGlobalType(WasmValueType.I32, true), WasmConstInit.I32(0));
                for (int lane = 0; lane < looked.LaneCount; lane++)
                    node.Globals[lane + 1] = module.AddGlobal(new WasmGlobalType(looked.Lanes[lane], true), ConstOf(looked.Lanes[lane], 0ul));
                if (looked.IsHandle)
                {
                    string held = HandleRootPrefix + node.Id;
                    module.Export(held, WasmExternKind.Global, node.Globals[1]);
                    _handleRoots.Add(held);
                }
                continue;
            }
            var kind = node.Overload.Shape?.Kind;
            if (node.FlagKey >= 0)
                continue;
            switch (kind)
            {
                case FlowShapeKind.Once:
                case FlowShapeKind.Toggle:
                case FlowShapeKind.Latch:
                    node.Globals = new[] { module.AddGlobal(new WasmGlobalType(WasmValueType.I32, true), WasmConstInit.I32(0)) };
                    break;
                case FlowShapeKind.Cooldown:
                    node.Globals = new[] { module.AddGlobal(new WasmGlobalType(WasmValueType.F64, true), WasmConstInit.F64(double.NegativeInfinity)) };
                    break;
                case FlowShapeKind.Stopwatch when node.WatchKey >= 0:
                    continue;
                case FlowShapeKind.Stopwatch:
                    {
                        // this machine's own, running, clock at last start, time held at last stop
                        node.Globals = new[]
                        {
                        module.AddGlobal(new WasmGlobalType(WasmValueType.I32, true), WasmConstInit.I32(0)),
                        module.AddGlobal(new WasmGlobalType(WasmValueType.F64, true), WasmConstInit.F64(0)),
                        module.AddGlobal(new WasmGlobalType(WasmValueType.F64, true), WasmConstInit.F64(0)),
                    };
                        var also = new[] { MemoryExportPrefix + node.Id + ".since", MemoryExportPrefix + node.Id + ".held" };
                        module.Export(MemoryExportPrefix + node.Id, WasmExternKind.Global, node.Globals[0]);
                        module.Export(also[0], WasmExternKind.Global, node.Globals[1]);
                        module.Export(also[1], WasmExternKind.Global, node.Globals[2]);
                        memory.Add(new ScriptMemoryEntry(node.Id, FlowShapeKind.Stopwatch, MemoryExportPrefix + node.Id) { Also = also });
                        continue;
                    }
                case FlowShapeKind.Change:
                case FlowShapeKind.Watch:
                    {
                        // has-run flag, then the lanes of the last value
                        // not carried across a swap, an edited graph's Change or Watch starts over
                        var watched = node.Overload.Inputs[node.Overload.Shape!.Input].Type;
                        var lanes = watched.Lanes;
                        node.Globals = new int[lanes.Length + 1];
                        node.Globals[0] = module.AddGlobal(new WasmGlobalType(WasmValueType.I32, true), WasmConstInit.I32(0));
                        for (int lane = 0; lane < lanes.Length; lane++)
                            node.Globals[lane + 1] = module.AddGlobal(new WasmGlobalType(lanes[lane], true), ConstOf(lanes[lane], 0ul));
                        // a held handle must stay rooted between calls or its number gets reused
                        if (watched.IsHandle)
                        {
                            string held = HandleRootPrefix + node.Id;
                            module.Export(held, WasmExternKind.Global, node.Globals[1]);
                            _handleRoots.Add(held);
                        }
                        continue;
                    }
                case FlowShapeKind.Follow:
                case FlowShapeKind.FrameDelta:
                    {
                        // has-run flag, lanes of the position for Follow or last frames value for Frame Delta, clock at
                        // that time
                        // then the change it gave for Frame Delta or the middle position for two-stage Follow
                        bool delta = kind == FlowShapeKind.FrameDelta || node.Overload.Shape!.Stages == 2;
                        var lanes = node.Overload.Inputs[node.Overload.Shape!.Input].Type.Lanes;
                        node.Globals = new int[2 + lanes.Length * (delta ? 2 : 1)];
                        node.Globals[0] = module.AddGlobal(new WasmGlobalType(WasmValueType.I32, true), WasmConstInit.I32(0));
                        for (int lane = 0; lane < lanes.Length; lane++)
                            node.Globals[lane + 1] = module.AddGlobal(new WasmGlobalType(lanes[lane], true), ConstOf(lanes[lane], 0ul));
                        node.Globals[lanes.Length + 1] = module.AddGlobal(new WasmGlobalType(WasmValueType.F64, true), WasmConstInit.F64(-1e300));
                        for (int lane = 0; delta && lane < lanes.Length; lane++)
                            node.Globals[lanes.Length + 2 + lane] = module.AddGlobal(new WasmGlobalType(lanes[lane], true), ConstOf(lanes[lane], 0ul));
                        continue;
                    }
                default:
                    continue;
            }
            string export = MemoryExportPrefix + node.Id;
            module.Export(export, WasmExternKind.Global, node.Globals[0]);
            memory.Add(new ScriptMemoryEntry(node.Id, kind!.Value, export));
        }

        // counter on every flow exit for the editor's live view, wired or not since a failure nobody wired is the one
        // worth seeing. four instructions per step whichever way the flow goes -xlinka
        var traces = new List<ScriptTraceEntry>();
        foreach (var node in _nodes)
        {
            if (node.Exits.Length == 0)
                continue;
            node.TraceGlobals = new int[node.Exits.Length];
            for (int exit = 0; exit < node.Exits.Length; exit++)
            {
                if (node.Dead)
                {
                    node.TraceGlobals[exit] = -1;
                    continue;
                }
                int global = module.AddGlobal(new WasmGlobalType(WasmValueType.I32, true), WasmConstInit.I32(0));
                node.TraceGlobals[exit] = global;
                traces.Add(new ScriptTraceEntry(node.Id, Shown(node).FlowOutputs[exit], global));
            }
        }
        foreach (var node in _nodes)
        {
            if (node.Entries is not { } entries)
                continue;
            for (int entry = 1; entry < entries.Length; entry++)
            {
                entries[entry].Globals = node.Globals;
                entries[entry].TraceGlobals = node.TraceGlobals;
                entries[entry].FlagKey = node.FlagKey;
                entries[entry].WatchKey = node.WatchKey;
            }
        }
        // a flow relay's exit count is summed from the counters of the exits that feed it, it has no counter of its own
        var relayed = new Dictionary<ResolvedNode, List<int>>();
        foreach (var (node, exit, passed) in _relayed)
        {
            if (exit >= node.TraceGlobals.Length || node.TraceGlobals[exit] < 0)
                continue;
            foreach (var relay in passed)
            {
                if (!relayed.TryGetValue(relay, out var counters))
                    relayed[relay] = counters = new List<int>();
                counters.Add(node.TraceGlobals[exit]);
            }
        }
        foreach (var (relay, counters) in relayed)
            traces.Add(new ScriptTraceEntry(relay.Id, relay.Overload.FlowOutputs[0], counters[0]) { Also = counters.Skip(1).ToArray() });

        var displays = new List<ScriptDisplayEntry>();
        var free = new List<ResolvedNode>();
        var direct = new List<ResolvedNode>();
        var shown = new Dictionary<ResolvedNode, int>();
        foreach (var node in _nodes.Where(n => n.Kind is NodeKind.Display or NodeKind.Pulse))
        {
            bool counts = node.Kind == NodeKind.Pulse;
            var type = counts ? ScriptTypes.Int : node.Overload.Inputs[0].Type;
            node.Globals = new int[type.LaneCount];
            var exports = new string[type.LaneCount];
            for (int lane = 0; lane < type.LaneCount; lane++)
            {
                node.Globals[lane] = module.AddGlobal(new WasmGlobalType(type.Lanes[lane], true), ConstOf(type.Lanes[lane], 0));
                exports[lane] = $"{VariableExportPrefix}{node.Id}.{lane}";
                module.Export(exports[lane], WasmExternKind.Global, node.Globals[lane]);
            }
            variables.Add(new ScriptVariableEntry(node.Id, (counts ? "pulse." : "display.") + node.Id, type, exports));
            bool refreshed = !counts && NeedsNoFlow(node, new HashSet<ResolvedNode>());
            bool captured = !counts && !refreshed && FedByFlow(node);
            shown[node] = displays.Count;
            displays.Add(new ScriptDisplayEntry(node.Id, counts, refreshed ? DisplayExportPrefix + node.Id : null, captured));
            if (refreshed)
                free.Add(node);
            else if (captured)
                direct.Add(node);
            else if (!counts)
                Warn(node.Id, "shows a value worked out from a flow's data after that flow is done; wire it straight to the output to show");
        }

        // each drive's value, read like a stored variable so a handle it holds stays alive until the next frame's
        // drives replace it
        var drives = new List<ScriptDriveEntry>();
        var driven = new List<ResolvedNode>();
        foreach (var node in _nodes.Where(n => n.Kind == NodeKind.Drive))
        {
            var shape = node.Overload.Shape!;
            var type = node.Overload.Inputs[shape.Input].Type;
            if (!NeedsNoFlow(node, new HashSet<ResolvedNode>(), drives: true))
            {
                Error(node.Id, "is worked out every frame on every machine, so its value can only come from what needs no event");
                continue;
            }
            node.Globals = new int[type.LaneCount];
            var exports = new string[type.LaneCount];
            for (int lane = 0; lane < type.LaneCount; lane++)
            {
                node.Globals[lane] = module.AddGlobal(new WasmGlobalType(type.Lanes[lane], true), ConstOf(type.Lanes[lane], 0));
                exports[lane] = $"{VariableExportPrefix}{node.Id}.{lane}";
                module.Export(exports[lane], WasmExternKind.Global, node.Globals[lane]);
            }
            variables.Add(new ScriptVariableEntry(node.Id, "drive." + node.Id, type, exports));
            string? onExport = null;
            if (shape.Switch >= 0)
            {
                node.SwitchGlobal = module.AddGlobal(new WasmGlobalType(WasmValueType.I32, true), WasmConstInit.I32(1));
                onExport = $"{VariableExportPrefix}{node.Id}.on";
                module.Export(onExport, WasmExternKind.Global, node.SwitchGlobal);
            }
            drives.Add(new ScriptDriveEntry(node.Id, node.SourceBinding, node.Overload.Inputs[shape.Target].Type, type, exports, onExport,
                node.HeardBinding, node.HeardCountBinding));
            driven.Add(node);
        }

        List<string>? driveSources = driven.Count > 0 ? new List<string>() : null;
        bool drivesRead = false;
        foreach (var node in driven)
        {
            var shape = node.Overload.Shape!;
            var stored = new List<ResolvedNode>();
            var seen = new HashSet<ResolvedNode>();
            if (!SettlesOn(node.Inputs[shape.Input], seen, stored, ref drivesRead)
                || (shape.Switch >= 0 && !SettlesOn(node.Inputs[shape.Switch], seen, stored, ref drivesRead)))
            {
                driveSources = null;
                drivesRead = false;
                break;
            }
            foreach (var variable in stored)
            {
                if (!driveSources!.Contains(variable.Id))
                    driveSources.Add(variable.Id);
            }
        }

        if (strings.Count > 0 || urls.Count > 0 || bigs.Count > 0)
        {
            var start = module.AddFunction(WasmFuncType.Empty);
            foreach (var (_, (offset, length, global)) in strings)
                start.I32Const(offset).I32Const(length).Call(stringImport).GlobalSet(global);
            foreach (var (_, (offset, length, global)) in urls)
                start.I32Const(offset).I32Const(length).Call(urlImport).GlobalSet(global);
            foreach (var (global, text) in stringVariables)
                start.GlobalGet(strings[text].Global).GlobalSet(global);
            foreach (var (_, (offset, length, global)) in bigs)
                start.I32Const(offset).I32Const(length).Call(bigImport).GlobalSet(global);
            foreach (var (global, from) in urlVariables)
                start.GlobalGet(from).GlobalSet(global);
            foreach (var (global, from) in bigVariables)
                start.GlobalGet(from).GlobalSet(global);
            module.SetStart(start.Index);
        }

        // place every Function before any body so any call, self-calls included, resolves
        // a waiting Function takes its call word last and returns nothing, Return goes to the calls ticket
        var functions = new List<ScriptFunctionEntry>();
        var bodies = new List<(ResolvedNode Node, WasmFunctionBuilder Function)>();
        foreach (var node in _nodes.Where(n => n.Kind == NodeKind.Function))
        {
            var signature = node.Overload.FunctionSignature!;
            var parameters = signature.Inputs.SelectMany(p => p.Type.Lanes).Append(WasmValueType.I32);
            if (node.IsAsync)
                parameters = parameters.Append(WasmValueType.I32);
            var results = node.IsAsync ? Array.Empty<WasmValueType>() : signature.Outputs.SelectMany(p => p.Type.Lanes).ToArray();
            var function = module.AddFunction(new WasmFuncType(parameters.ToArray(), results));
            node.FunctionIndex = function.Index;
            bodies.Add((node, function));
            var export = FunctionExportPrefix + node.FunctionName;
            module.Export(export, WasmExternKind.Function, function.Index);
            functions.Add(new ScriptFunctionEntry(node.Id, node.FunctionName!, export, signature, node.IsPure, node.IsAsync));
        }

        // every waiting loop's turn and done function placed before any flow that reaches one is written
        var loops = new List<ScriptLoopEntry>();
        var loopBodies = new List<(ResolvedNode Node, WasmFunctionBuilder Turn, WasmFunctionBuilder Done)>();
        foreach (var node in waitingLoops)
        {
            var carried = node.Carried.Select(c => c.Node.Overload.Outputs[c.Output]).ToList();
            var carriedLanes = carried.SelectMany(p => p.Type.Lanes).ToArray();
            var tail = new[] { WasmValueType.I32, WasmValueType.I32 };
            var keptCarried = node.Carried.Select((c, i) => new ScriptCarried($"{c.Node.Id}.{carried[i].Name}", carried[i].Type)).ToArray();
            if (node.Kind == NodeKind.Action)
            {
                var after = module.AddFunction(new WasmFuncType(node.Overload.Outputs.SelectMany(o => o.Type.Lanes).Append(WasmValueType.I32)
                    .Concat(carriedLanes).Concat(tail).ToArray(), Array.Empty<WasmValueType>()));
                node.DoneFunctionIndex = after.Index;
                var doneExport = DoneExportPrefix + node.Id;
                module.Export(doneExport, WasmExternKind.Function, after.Index);
                loops.Add(new ScriptLoopEntry(node.Id, null)
                {
                    Carried = keptCarried,
                    KeepImport = node.Carried.Count > 0 ? LoopKeepImportPrefix + node.Id : null,
                    DoneExport = doneExport,
                    Outputs = node.Overload.Outputs,
                    OutImport = LoopOutImportPrefix + node.Id,
                });
                loopBodies.Add((node, null!, after));
                continue;
            }
            var turn = module.AddFunction(new WasmFuncType(carriedLanes.Concat(tail).ToArray(), Array.Empty<WasmValueType>()));
            var done = module.AddFunction(new WasmFuncType(node.Overload.Outputs.SelectMany(o => o.Type.Lanes).Concat(carriedLanes).Concat(tail).ToArray(),
                Array.Empty<WasmValueType>()));
            node.TurnFunctionIndex = turn.Index;
            node.DoneFunctionIndex = done.Index;
            var export = TurnExportPrefix + node.Id;
            module.Export(export, WasmExternKind.Function, turn.Index);
            loops.Add(new ScriptLoopEntry(node.Id, export)
            {
                Carried = keptCarried,
                KeepImport = node.Carried.Count > 0 ? LoopKeepImportPrefix + node.Id : null,
            });
            loopBodies.Add((node, turn, done));
        }

        var events = new List<ScriptEventEntry>();
        foreach (var node in _nodes.Where(n => n.Kind == NodeKind.Event))
        {
            var parameters = node.Overload.Outputs.SelectMany(o => o.Type.Lanes).ToArray();
            var function = module.AddFunction(new WasmFuncType(parameters, Array.Empty<WasmValueType>()));
            new EventFunctionEmitter(function, node, text => strings[text].Global, runtime, Error, direct).Emit();
            var export = EventExportPrefix + node.Id;
            module.Export(export, WasmExternKind.Function, function.Index);
            events.Add(new ScriptEventEntry(node.Id, node.Overload.Definition.Name, export, node.Overload.PayloadType!, node.Overload,
                node.SourceBinding, node.IntervalSeconds));
        }

        // what follows a Delay takes what its flow carried, then the word of the call it waits in
        var timers = new List<ScriptTimerEntry>();
        foreach (var node in delays)
        {
            var carried = node.Carried.Select(c => c.Node.Overload.Outputs[c.Output]).ToList();
            var parameters = carried.SelectMany(p => p.Type.Lanes);
            if (node.CarriesWord)
                parameters = parameters.Append(WasmValueType.I32);
            var function = module.AddFunction(new WasmFuncType(parameters.ToArray(), Array.Empty<WasmValueType>()));
            new EventFunctionEmitter(function, node, text => strings[text].Global, runtime, Error, direct).Emit();
            var export = TimerExportPrefix + node.Id;
            module.Export(export, WasmExternKind.Function, function.Index);
            timers.Add(new ScriptTimerEntry(node.Id, export, node.CarriesWord)
            {
                InFrames = node.Overload.Shape!.InFrames,
                Carried = node.Carried.Select((c, i) => new ScriptCarried($"{c.Node.Id}.{carried[i].Name}", carried[i].Type)).ToArray(),
                CarryImport = node.Carried.Count > 0 ? CarryImportPrefix + node.Id : null,
            });
        }

        // each exit of an awaits answer is its own function, payload as parameters. same for an async calls next
        // inside a Functions flows the call word follows the parameters
        var answered = new List<ScriptAwaitEntry>();
        foreach (var node in awaits)
        {
            var carried = node.Carried.Select(c => c.Node.Overload.Outputs[c.Output]).ToList();
            var parameters = node.Overload.Outputs.SelectMany(o => o.Type.Lanes).Concat(carried.SelectMany(p => p.Type.Lanes));
            if (node.CarriesWord)
                parameters = parameters.Append(WasmValueType.I32);
            var exits = new List<string>();
            var exports = new List<string>();
            for (int exit = node.IsAsyncCall ? 0 : 1; exit < (node.IsAsyncCall ? 1 : node.Exits.Length); exit++)
            {
                var function = module.AddFunction(new WasmFuncType(parameters.ToArray(), Array.Empty<WasmValueType>()));
                new EventFunctionEmitter(function, node, text => strings[text].Global, runtime, Error, direct, exit).Emit();
                var name = node.Overload.FlowOutputs[exit];
                var export = $"{AwaitExportPrefix}{node.Id}.{name}";
                module.Export(export, WasmExternKind.Function, function.Index);
                exits.Add(name);
                exports.Add(export);
            }
            answered.Add(new ScriptAwaitEntry(node.Id, exits, exports, node.IsAsyncCall ? typeof(CallAnswer) : node.Overload.PayloadType!,
                node.Overload, node.CarriesWord)
            {
                Carried = node.Carried.Select((c, i) => new ScriptCarried($"{c.Node.Id}.{carried[i].Name}", carried[i].Type)).ToArray(),
                CarryImport = node.Carried.Count > 0 ? CarryImportPrefix + node.Id : null,
            });
        }

        // Function bodies lower like event flows, arguments in place of a payload
        foreach (var (node, function) in bodies)
            new EventFunctionEmitter(function, node, text => strings[text].Global, runtime, Error, direct).Emit();

        foreach (var (node, turn, done) in loopBodies)
        {
            if (node.Kind != NodeKind.Action)
                new EventFunctionEmitter(turn, node, text => strings[text].Global, runtime, Error, direct, role: EventFunctionEmitter.Role.Turn).Emit();
            new EventFunctionEmitter(done, node, text => strings[text].Global, runtime, Error, direct, role: EventFunctionEmitter.Role.Done).Emit();
        }

        foreach (var node in free)
        {
            var function = module.AddFunction(WasmFuncType.Empty);
            EventFunctionEmitter.EmitDisplays(function, new[] { node }, text => strings[text].Global, runtime, Error);
            module.Export(displays[shown[node]].Export!, WasmExternKind.Function, function.Index);
        }

        // all drives in one function so shared inputs get computed once a frame
        if (driven.Count > 0)
        {
            var function = module.AddFunction(WasmFuncType.Empty);
            EventFunctionEmitter.EmitDisplays(function, driven, text => strings[text].Global, runtime, Error);
            module.Export(DrivesExport, WasmExternKind.Function, function.Index);
        }

        if (HasErrors)
            return CompileResult.Failed(hash, _diagnostics);

        var manifest = ManifestWriter.Write(hash, events, timers, answered, imports, _bindings, variables, displays, functions, scriptCalls);
        module.AddCustomSection(ManifestSection, manifest);
        var bytes = module.ToBytes();

        WasmModule decoded;
        try
        {
            decoded = WasmModule.Decode(bytes, ModuleLimits);
        }
        catch (WasmException ex)
        {
            Error(null, $"internal: the compiler produced a module the engine rejects ({ex.Message})");
            return CompileResult.Failed(hash, _diagnostics);
        }
        decoded.DirectImports = DirectImports(imports);

        var tags = _graph.Nodes.Select(n => n.Id).ToArray();
        return new CompileResult(hash, bytes, manifest, _diagnostics, imports, events, timers, variables, _bindings, tags,
            displays)
        { Decoded = decoded, Traces = traces, FlowMemory = memory, Awaits = answered, Drives = drives, HandleRoots = _handleRoots.ToArray(), DriveSources = driveSources, DrivesRead = drivesRead, Functions = functions, ScriptCalls = scriptCalls, SharedFlags = sharedFlags, Loops = loops, Locals = locals, Stopwatches = stopwatches, MethodCalls = methodCalls, NodeCalls = nodeCalls };
    }

    // imports native code can call directly, a node import for a pure overload over plain numbers
    // linker binds it to that overloads adapter only so a direct call is the same work minus the host call
    private static Func<WasmImport, WasmFuncType, WasmDirectImport?> DirectImports(IReadOnlyList<NodeOverload> imports)
    {
        var byName = new Dictionary<string, NodeOverload>(StringComparer.Ordinal);
        foreach (var overload in imports)
            byName[overload.ImportName] = overload;
        return (import, _) => import.Module == NodeModule && byName.TryGetValue(import.Name, out var overload)
            && (overload.Folds ?? overload).DirectLanes is { } call
                ? new WasmDirectImport(call, NodeOverload.HostFuel)
                : null;
    }

    // drives = a Local Value reads what a run starts from, outside any run, the way a value with no flow behind it does
    private static bool NeedsNoFlow(ResolvedNode node, HashSet<ResolvedNode> seen, ResolvedNode? within = null, bool drives = false)
    {
        foreach (var source in node.Inputs)
        {
            if (source?.Node is not { } from || !seen.Add(from))
                continue;
            switch (from.Kind)
            {
                case NodeKind.Function when from == within:
                    break;
                // a Local Value only has a value inside a run
                case NodeKind.StoredVariable when from.IsLocal && !drives:
                    return false;
                // Latch, Toggle and Stopwatch state is read from memory like a stored value
                case NodeKind.Flow when from.Overload.Shape?.Kind is FlowShapeKind.Latch or FlowShapeKind.Toggle or FlowShapeKind.Stopwatch:
                    break;
                case NodeKind.Event:
                case NodeKind.Action:
                case NodeKind.Flow:
                case NodeKind.Await:
                case NodeKind.Function:
                case NodeKind.CallFunction:
                    return false;
                case NodeKind.Value:
                case NodeKind.Read:
                case NodeKind.Constant:
                case NodeKind.Memory:
                case NodeKind.EvaluateFunction:
                    if (!NeedsNoFlow(from, seen, within, drives))
                        return false;
                    break;
            }
        }
        return true;
    }

    // a pure node with a handle in or out doesnt count, what a handle names can vanish while the lanes stay the same
    private static bool SettlesOn(DataSource? source, HashSet<ResolvedNode> seen, List<ResolvedNode> stored, ref bool reads)
    {
        if (source?.Node is not { } from || !seen.Add(from))
            return true;
        switch (from.Kind)
        {
            case NodeKind.Constant:
                break;
            case NodeKind.StoredVariable when from.IsLocal:
                return false;
            case NodeKind.StoredVariable:
                stored.Add(from);
                return true;
            case NodeKind.Function:
                return true;
            case NodeKind.EvaluateFunction:
                if (from.Function?.PureReturn is not { } body)
                    return false;
                foreach (var input in body.Inputs)
                {
                    if (!SettlesOn(input, seen, stored, ref reads))
                        return false;
                }
                goto case NodeKind.Value;
            case NodeKind.Value:
                foreach (var port in from.Overload.Inputs.Concat(from.Overload.Outputs))
                {
                    if (!port.Type.IsHandle)
                        continue;
                    if (!HoldsStill(port.Type))
                        return false;
                    // whether it's gone or what it's named changes with the tree
                    if (port.Type.Name is not ("string" or "uri" or "bigint" or "jsontoken" or "jsonobject" or "jsonarray"))
                        reads = true;
                }
                break;
            case NodeKind.Read when from.Overload.Definition.Evaluation is Evaluation.Fixed or Evaluation.Tree or Evaluation.Field:
                reads = true;
                break;
            default:
                return false;
        }
        foreach (var input in from.Inputs)
        {
            if (!SettlesOn(input, seen, stored, ref reads))
                return false;
        }
        return true;
    }

    // lists and dictionaries change in place, same handle different result
    // world objects only move with the tree, which the drives check
    private static bool HoldsStill(ScriptType type)
        => type.Name is "string" or "uri" or "bigint" or "slot" or "user" or "component" or "anyfield" or "reference"
            or "jsontoken" or "jsonobject" or "jsonarray"
            || type.Name.StartsWith("field<", StringComparison.Ordinal);

    // Display reads an event payload, Function argument, action or call output or a Local Value directly, through any Constants
    private static bool FedByFlow(ResolvedNode display)
    {
        var source = display.Inputs[0];
        while (source?.Node is { Kind: NodeKind.Constant } pass)
            source = pass.Inputs[0];
        return source?.Node?.Kind is NodeKind.Event or NodeKind.Action or NodeKind.Flow or NodeKind.Await or NodeKind.Function
            or NodeKind.CallFunction || source?.Node is { IsLocal: true };
    }

    private IEnumerable<ConstantValue> AllConstants()
    {
        foreach (var node in _nodes)
        {
            foreach (var input in node.Inputs)
            {
                if (input?.Constant != null)
                    yield return input.Constant;
            }
            if (node.Initial != null)
                yield return node.Initial;
        }
    }

    private static WasmConstInit ConstOf(WasmValueType lane, ulong raw) => lane switch
    {
        WasmValueType.I64 => WasmConstInit.I64(LaneCodec.ToLong(raw)),
        WasmValueType.F32 => WasmConstInit.F32(LaneCodec.ToFloat(raw)),
        WasmValueType.F64 => WasmConstInit.F64(LaneCodec.ToDouble(raw)),
        _ => WasmConstInit.I32(LaneCodec.ToInt(raw)),
    };
}
