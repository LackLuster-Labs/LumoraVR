// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using System.Linq;
using Lumora.Core.Math;

namespace Lumora.Script.LoomSharp;

// Use the simplest syntax that round-trips each node exactly; shared flow targets become goto chains. LoomText verifies the result and falls back to explicit nodes when needed. - xlinka
internal sealed class LoomRaiser
{
    private enum Form : byte
    {
        Flow,
        Declared,
        Inline,
        Let,
        Top,
        Raw
    }

    private enum Root : byte
    {
        None,
        On,
        Func,
        Chain,
        Unreached
    }

    private sealed class Info
    {
        public int Index;
        public GraphNode Node = null!;
        public LoomShape? Shape;
        public Form Form;
        public int Parent = -1;
        public bool Referenced;
        public bool Placed;
        public Root Root;
        public LoomDeclarationKind Declared;
        public string? FixedName;
        public string? Symbol;
        public readonly List<int> DataIn = new();
        public readonly List<int> DataOut = new();
        public readonly List<int> FlowIn = new();
        public readonly List<int> FlowOut = new();
    }

    private abstract class Step
    {
    }

    private sealed class NodeStep : Step
    {
        public int Node;
        public readonly Dictionary<string, Block> Exits = new(StringComparer.Ordinal);
    }

    private sealed class JumpStep : Step
    {
        public int Node = -1;
        public string? Ghost;
        public string Port = string.Empty;
    }

    private sealed class Block
    {
        public readonly List<Step> Steps = new();
    }

    private sealed class Tree
    {
        public Root Kind;
        public int Head;
        public Block Body = new();
        public bool Gone;
    }

    private readonly ScriptGraph _graph;
    private readonly NodeRegistry _registry;
    private readonly LoomLimits _limits;
    private readonly ISet<string> _forceRaw;
    private readonly bool _allRaw;
    private readonly Func<int, string?>? _refPath;
    private readonly Info[] _info;
    private readonly Dictionary<string, int> _byId = new(StringComparer.Ordinal);
    private readonly List<int> _looseData = new();
    private readonly List<int> _looseFlow = new();
    private readonly List<Tree> _trees = new();
    private readonly Dictionary<int, Tree> _treeOf = new();
    private readonly HashSet<string> _taken = new(StringComparer.Ordinal);
    private readonly string?[] _bindingSymbols;
    private readonly Dictionary<LoomSyntax, int> _tags = new(ReferenceEqualityComparer.Instance);

    private LoomRaiser(ScriptGraph graph, NodeRegistry registry, LoomLimits limits, ISet<string> forceRaw, bool allRaw,
        Func<int, string?>? refPath)
    {
        _graph = graph;
        _registry = registry;
        _limits = limits;
        _forceRaw = forceRaw;
        _allRaw = allRaw;
        _refPath = refPath;
        _info = new Info[graph.Nodes.Count];
        _bindingSymbols = new string?[graph.Bindings.Count];
    }

    public static LoomUnit Raise(ScriptGraph graph, NodeRegistry registry, LoomLimits limits, ISet<string> forceRaw, bool allRaw,
        Func<int, string?>? refPath)
    {
        var raiser = new LoomRaiser(graph, registry, limits, forceRaw, allRaw, refPath);
        return raiser.Run();
    }

    // node id -> the symbol the printer gives it, for the nodes it names
    public static Dictionary<string, string> Names(ScriptGraph graph, NodeRegistry registry, LoomLimits limits, Func<int, string?>? refPath)
    {
        var raiser = new LoomRaiser(graph, registry, limits, new HashSet<string>(StringComparer.Ordinal), false, refPath);
        raiser.Run();
        return raiser.Symbols();
    }

    private LoomUnit Run()
    {
        Index();
        Resolve();
        Classify();
        if (!_allRaw)
        {
            Grow();
            Join();
        }
        Reference();
        return Emit();
    }

    // ---------------------------------------------------------------- reading the graph

    private void Index()
    {
        for (int i = 0; i < _info.Length; i++)
        {
            var node = _graph.Nodes[i];
            if (!_byId.TryAdd(node.Id, i))
                throw new ArgumentException($"node id '{node.Id}' is used twice");
            _info[i] = new Info { Index = i, Node = node };
        }
        for (int w = 0; w < _graph.Data.Count; w++)
        {
            var wire = _graph.Data[w];
            if (_byId.TryGetValue(wire.ToNode, out int to))
                _info[to].DataIn.Add(w);
            else
                _looseData.Add(w);
            if (_byId.TryGetValue(wire.FromNode, out int from))
                _info[from].DataOut.Add(w);
        }
        for (int w = 0; w < _graph.Flow.Count; w++)
        {
            var wire = _graph.Flow[w];
            if (_byId.TryGetValue(wire.FromNode, out int from))
                _info[from].FlowOut.Add(w);
            else
                _looseFlow.Add(w);
            if (_byId.TryGetValue(wire.ToNode, out int to))
                _info[to].FlowIn.Add(w);
        }
    }

    private void Resolve()
    {
        foreach (var info in _info)
        {
            var node = info.Node;
            if (_allRaw || _forceRaw.Contains(node.Id) || LoomSpelling.IsKeyword(node.Type))
            {
                info.Form = Form.Raw;
                continue;
            }
            info.Shape = LoomShape.Resolve(_registry, node.Type, node.Signature, node.Version);
            if (info.Shape == null)
            {
                info.Form = Form.Raw;
                continue;
            }
            // an exit wired twice or one the node doesnt have only the whole form can carry
            var seen = new HashSet<string>(StringComparer.Ordinal);
            foreach (int w in info.FlowOut)
            {
                var exit = _graph.Flow[w].FromPort;
                if (!seen.Add(exit) || !info.Shape.HasExit(exit))
                {
                    info.Form = Form.Raw;
                    break;
                }
            }
        }
    }

    private Info? At(string id) => _byId.TryGetValue(id, out int i) ? _info[i] : null;

    private GraphWire? ExitWire(Info info, string exit)
    {
        foreach (int w in info.FlowOut)
        {
            if (_graph.Flow[w].FromPort == exit)
                return _graph.Flow[w];
        }
        return null;
    }

    private bool KeysWithin(Info info, params string[] keys)
    {
        foreach (var key in info.Node.Values.Keys)
        {
            if (Array.IndexOf(keys, key) < 0)
                return false;
        }
        return true;
    }

    // the pointer plus values on the node's own inputs, which a call or a return carries as its arguments
    private bool KeysWithinInputs(Info info, string pointer)
    {
        foreach (var key in info.Node.Values.Keys)
        {
            if (key != pointer && info.Shape!.InputIndex(key) < 0)
                return false;
        }
        return true;
    }

    private bool IsClass(Info info, string name) => info.Node.Type == name && info.Shape?.Definition.Name == name;

    private void Classify()
    {
        foreach (var info in _info)
        {
            if (info.Form == Form.Raw)
                continue;
            var shape = info.Shape!;
            if (shape.HasFlow)
            {
                info.Form = Form.Flow;
                if (shape.Kind == NodeKind.Event && shape.Exits.Count == 1 && info.FlowIn.Count == 0)
                    info.Root = Root.On;
                else if (FuncSugar(info))
                    info.Root = Root.Func;
                continue;
            }
            if (Declares(info, out var kind))
            {
                info.Form = Form.Declared;
                info.Declared = kind;
                continue;
            }
            info.Form = Form.Top;
        }

        // names a node keeps from its own values, reserved before any made up name. a stored value or Function the
        // text renamed keeps the text's name instead
        foreach (var info in _info)
        {
            bool named = info.Form == Form.Declared && info.Declared != LoomDeclarationKind.Const || info.Root == Root.Func;
            if (named && Usable(info.Node.Name, callable: true))
                info.FixedName = Reserve(info.Node.Name!);
            else if (info.Form == Form.Declared && info.Declared != LoomDeclarationKind.Const
                && info.Node.Values.TryGetValue("name", out var name) && Usable(name.String, callable: false))
                info.FixedName = Reserve(name.String!);
            else if (info.Root == Root.Func && info.Node.Values.TryGetValue("name", out var called) && Usable(called.String, callable: true))
                info.FixedName = Reserve(called.String!);
        }
        for (int i = 0; i < _graph.Bindings.Count; i++)
        {
            var name = _graph.Bindings[i].Name;
            if (Usable(name, callable: false))
                _bindingSymbols[i] = Reserve(name);
        }
        // then the names the text gave the rest on an earlier apply, so editing round one name never renames the others
        foreach (var info in _info)
        {
            if (info.FixedName == null && Usable(info.Node.Name, callable: true))
                info.FixedName = Reserve(info.Node.Name!);
        }

        // flow wired into a node with no flow of its own is a goto, that node needs a name to be gone to
        foreach (var wire in _graph.Flow)
        {
            if (At(wire.ToNode) is { } target && target.Shape is not { HasFlow: true })
                target.Referenced = true;
        }

        // a pointer names the node it points at, which then needs a symbol of its own
        foreach (var info in _info)
        {
            if (info.Shape?.PointerKey is { } key && info.Node.Values.TryGetValue(key, out var value)
                && value.Kind == GraphValueKind.String && At(value.String!) is { } target)
                target.Referenced = true;
        }

        if (!_allRaw)
        {
            Inline();
            Operators();
        }
    }

    private bool[] _operator = Array.Empty<bool>();

    // which flowless nodes go out as operators. the reader types an operator once the operators it reads are
    // typed, so one reading round a loop never gets there: the same peel here leaves those as calls -xlinka
    private void Operators()
    {
        _operator = new bool[_info.Length];
        var waiting = new int[_info.Length];
        var readers = new Dictionary<int, List<int>>();
        var ready = new Queue<int>();
        for (int i = 0; i < _info.Length; i++)
            _operator[i] = Fits(_info[i]);
        for (int i = 0; i < _info.Length; i++)
        {
            if (!_operator[i])
                continue;
            foreach (int w in _info[i].DataIn)
            {
                if (At(_graph.Data[w].FromNode) is { } from && _operator[from.Index])
                {
                    waiting[i]++;
                    if (!readers.TryGetValue(from.Index, out var list))
                        readers[from.Index] = list = new List<int>();
                    list.Add(i);
                }
            }
            if (waiting[i] == 0)
                ready.Enqueue(i);
        }
        var typed = new bool[_info.Length];
        while (ready.Count > 0)
        {
            int at = ready.Dequeue();
            typed[at] = true;
            if (!readers.TryGetValue(at, out var list))
                continue;
            foreach (int reader in list)
            {
                if (--waiting[reader] == 0)
                    ready.Enqueue(reader);
            }
        }
        for (int i = 0; i < _info.Length; i++)
            _operator[i] &= typed[i];
    }

    private bool Usable(string? name, bool callable)
    {
        if (!LoomSpelling.IsSymbol(name) || _taken.Contains(name!))
            return false;
        return !callable || !_registry.TryGetDefinition(name!, out _);
    }

    private string Reserve(string name)
    {
        _taken.Add(name);
        return name;
    }

    private bool Declares(Info info, out LoomDeclarationKind kind)
    {
        kind = LoomDeclarationKind.Stored;
        var node = info.Node;
        if (info.DataIn.Count > 0 || string.IsNullOrEmpty(node.Signature))
            return false;
        if (IsClass(info, "StoredValue") || IsClass(info, "LocalValue"))
        {
            kind = node.Type == "StoredValue" ? LoomDeclarationKind.Stored : LoomDeclarationKind.Local;
            return KeysWithin(info, "name", "initial")
                && (!node.Values.TryGetValue("name", out var name) || name.Kind == GraphValueKind.String);
        }
        if (IsClass(info, "Constant"))
        {
            kind = LoomDeclarationKind.Const;
            return KeysWithin(info, "value");
        }
        return false;
    }

    private bool FuncSugar(Info info)
    {
        if (!IsClass(info, "Function") || info.DataIn.Count > 0 || !KeysWithin(info, "name"))
            return false;
        if (info.Node.Values.TryGetValue("name", out var name) && name.Kind != GraphValueKind.String)
            return false;
        var signature = info.Node.Signature;
        if (string.IsNullOrEmpty(signature))
            return true;
        return FunctionSignature.TryParse(signature, out var parsed, out _) && parsed!.Canonical == signature;
    }

    // a flowless node read by exactly one input goes inline there. a chain of them deeper than the cap, or one
    // reading itself round a loop, breaks into lets -xlinka
    private void Inline()
    {
        var children = new Dictionary<int, List<int>>();
        foreach (var info in _info)
        {
            if (info.Form != Form.Top)
                continue;
            int references = info.DataOut.Count + (info.Referenced ? 1 : 0);
            if (references == 0)
                continue;
            info.Form = Form.Let;
            if (references != 1 || info.Referenced)
                continue;
            var wire = _graph.Data[info.DataOut[0]];
            var consumer = At(wire.ToNode);
            if (consumer == null)
                continue;
            // a comment needs a line of its own to sit on
            if (info.Node.Note != null || info.Node.EndNote != null)
                continue;
            info.Form = Form.Inline;
            info.Parent = consumer.Index;
            if (!children.TryGetValue(consumer.Index, out var list))
                children[consumer.Index] = list = new List<int>();
            list.Add(info.Index);
        }

        var depth = new Dictionary<int, int>();
        var queue = new Queue<int>();
        foreach (var info in _info)
        {
            if (info.Form != Form.Inline && children.ContainsKey(info.Index))
            {
                depth[info.Index] = 0;
                queue.Enqueue(info.Index);
            }
        }
        while (true)
        {
            while (queue.Count > 0)
            {
                int at = queue.Dequeue();
                if (!children.TryGetValue(at, out var list))
                    continue;
                foreach (int child in list)
                {
                    if (depth.ContainsKey(child))
                        continue;
                    int d = depth[at] + 1;
                    if (d > _limits.MaxExpressionDepth)
                    {
                        _info[child].Form = Form.Let;
                        d = 0;
                    }
                    depth[child] = d;
                    queue.Enqueue(child);
                }
            }
            // what is left reads itself round a loop, the lowest one turns into a let
            int loop = -1;
            foreach (var info in _info)
            {
                if (info.Form == Form.Inline && !depth.ContainsKey(info.Index))
                {
                    loop = info.Index;
                    break;
                }
            }
            if (loop < 0)
                break;
            _info[loop].Form = Form.Let;
            depth[loop] = 0;
            queue.Enqueue(loop);
        }
    }

    // ---------------------------------------------------------------- flow

    private bool Inlineable(Info info)
    {
        if (info.Form != Form.Flow || info.Root != Root.None || info.FlowIn.Count != 1)
            return false;
        var wire = _graph.Flow[info.FlowIn[0]];
        return wire.ToPort == info.Shape!.Entry && At(wire.FromNode) is { Form: Form.Flow };
    }

    private void Grow()
    {
        foreach (var info in _info)
        {
            if (info.Form != Form.Flow)
                continue;
            if (info.Root is Root.On or Root.Func)
                AddTree(info.Index, info.Root);
            else if (info.FlowIn.Count == 0)
                AddTree(info.Index, Root.Unreached);
            else if (!Inlineable(info))
                AddTree(info.Index, Root.Chain);
        }
        int done = 0;
        while (true)
        {
            for (; done < _trees.Count; done++)
                Fill(_trees[done]);
            int left = -1;
            foreach (var info in _info)
            {
                if (info.Form == Form.Flow && !info.Placed && !_treeOf.ContainsKey(info.Index))
                {
                    left = info.Index;
                    break;
                }
            }
            if (left < 0)
                break;
            AddTree(left, Root.Chain);
        }
    }

    private Tree AddTree(int head, Root kind)
    {
        if (_treeOf.TryGetValue(head, out var existing))
            return existing;
        var tree = new Tree { Kind = kind, Head = head };
        _info[head].Root = kind;
        _trees.Add(tree);
        _treeOf[head] = tree;
        return tree;
    }

    private void Fill(Tree tree)
    {
        var head = _info[tree.Head];
        head.Placed = true;
        if (tree.Kind is Root.On or Root.Func)
        {
            var exit = head.Shape!.Exits[0];
            if (ExitWire(head, exit) is { } wire)
                tree.Body = Follow(wire, 1);
            return;
        }
        var step = Statement(head, 1);
        tree.Body.Steps.Add(step);
        if (head.Shape!.Continuation is { } next && ExitWire(head, next) is { } after)
            tree.Body.Steps.AddRange(Follow(after, 1).Steps);
    }

    private NodeStep Statement(Info info, int depth)
    {
        System.Runtime.CompilerServices.RuntimeHelpers.EnsureSufficientExecutionStack();
        var step = new NodeStep { Node = info.Index };
        foreach (var exit in info.Shape!.Exits)
        {
            if (exit == info.Shape.Continuation)
                continue;
            if (ExitWire(info, exit) is { } wire)
                step.Exits[exit] = Follow(wire, depth + 1);
        }
        return step;
    }

    // statements down one wire and on through each one's continuation, till a node that has to be jumped to
    private Block Follow(GraphWire wire, int depth)
    {
        var block = new Block();
        var current = wire;
        while (true)
        {
            var target = At(current.ToNode);
            if (target == null)
            {
                block.Steps.Add(new JumpStep { Ghost = current.ToNode, Port = current.ToPort });
                return block;
            }
            if (!target.Placed && Inlineable(target) && depth <= _limits.MaxBlockDepth)
            {
                target.Placed = true;
                block.Steps.Add(Statement(target, depth));
                if (target.Shape!.Continuation is { } next && ExitWire(target, next) is { } after)
                {
                    current = after;
                    continue;
                }
                return block;
            }
            if (target.Form == Form.Flow && !target.Placed && !_treeOf.ContainsKey(target.Index))
                AddTree(target.Index, Root.Chain);
            block.Steps.Add(new JumpStep { Node = target.Index, Port = current.ToPort });
            return block;
        }
    }

    // a chain only gotos from the ends of one if lands after that if instead, how code after an if reads -xlinka
    private void Join()
    {
        bool changed = true;
        while (changed)
        {
            changed = false;
            foreach (var tree in _trees.ToArray())
            {
                if (!tree.Gone && JoinIn(tree.Body, tree, 1))
                    changed = true;
            }
        }
    }

    private bool JoinIn(Block block, Tree owner, int depth)
    {
        bool changed = false;
        foreach (var step in block.Steps)
        {
            if (step is NodeStep node)
            {
                foreach (var exit in node.Exits.Values)
                {
                    if (JoinIn(exit, owner, depth + 1))
                        changed = true;
                }
            }
        }
        while (block.Steps.Count > 0 && block.Steps[^1] is NodeStep last && IsIf(last))
        {
            var tails = new List<(Block Block, JumpStep Jump)>();
            if (!Tails(last, tails, 0) || tails.Count < 2)
                break;
            var jump = tails[0].Jump;
            if (jump.Node < 0 || !_treeOf.TryGetValue(jump.Node, out var joined) || joined.Gone || joined.Kind != Root.Chain
                || ReferenceEquals(joined, owner) || Holds(joined.Body, owner.Head))
                break;
            var head = _info[jump.Node];
            if (head.FlowIn.Count != tails.Count || jump.Port != head.Shape!.Entry)
                break;
            bool same = true;
            foreach (var (_, other) in tails)
                same &= other.Node == jump.Node && other.Port == jump.Port;
            if (!same || depth + Depth(joined.Body) > _limits.MaxBlockDepth)
                break;
            foreach (var (from, other) in tails)
                from.Steps.Remove(other);
            block.Steps.AddRange(joined.Body.Steps);
            joined.Gone = true;
            _treeOf.Remove(jump.Node);
            head.Root = Root.None;
            changed = true;
        }
        return changed;
    }

    private bool IsIf(NodeStep step)
    {
        var info = _info[step.Node];
        return IsClass(info, "If") && info.Shape!.FitsKeyword("if");
    }

    private bool Tails(NodeStep step, List<(Block, JumpStep)> tails, int depth)
    {
        if (depth > _limits.MaxBlockDepth)
            return false;
        foreach (var exit in new[] { "true", "false" })
        {
            if (!step.Exits.TryGetValue(exit, out var block) || block.Steps.Count == 0)
                return false;
            switch (block.Steps[^1])
            {
                case JumpStep jump:
                    tails.Add((block, jump));
                    break;
                case NodeStep inner when IsIf(inner):
                    if (!Tails(inner, tails, depth + 1))
                        return false;
                    break;
                default:
                    return false;
            }
        }
        return true;
    }

    private static bool Holds(Block block, int node)
    {
        var stack = new Stack<Block>();
        stack.Push(block);
        while (stack.Count > 0)
        {
            foreach (var step in stack.Pop().Steps)
            {
                if (step is NodeStep inner)
                {
                    if (inner.Node == node)
                        return true;
                    foreach (var exit in inner.Exits.Values)
                        stack.Push(exit);
                }
            }
        }
        return false;
    }

    private static int Depth(Block block)
    {
        int deepest = 0;
        var stack = new Stack<(Block, int)>();
        stack.Push((block, 1));
        while (stack.Count > 0)
        {
            var (at, depth) = stack.Pop();
            deepest = Math.Max(deepest, depth);
            foreach (var step in at.Steps)
            {
                if (step is NodeStep inner)
                {
                    foreach (var exit in inner.Exits.Values)
                        stack.Push((exit, depth + 1));
                }
            }
        }
        return deepest;
    }

    // ---------------------------------------------------------------- what needs a name

    private void Reference()
    {
        foreach (var info in _info)
        {
            if (info.Form is Form.Declared or Form.Let or Form.Raw || info.Root == Root.Func)
                info.Referenced = true;
            if (info.Form is Form.Flow && info.DataOut.Count > 0)
                info.Referenced = true;
        }
        foreach (var tree in _trees)
        {
            if (!tree.Gone)
                Jumps(tree.Body);
        }
        foreach (int w in _looseData)
        {
            if (At(_graph.Data[w].FromNode) is { } from)
                from.Referenced = true;
        }
        foreach (int w in _looseFlow)
        {
            if (At(_graph.Flow[w].ToNode) is { } to)
                to.Referenced = true;
        }
        foreach (var info in _info)
        {
            if (info.Form != Form.Raw)
                continue;
            foreach (int w in info.FlowOut)
            {
                if (At(_graph.Flow[w].ToNode) is { } to)
                    to.Referenced = true;
            }
        }
    }

    private void Jumps(Block block)
    {
        var stack = new Stack<Block>();
        stack.Push(block);
        while (stack.Count > 0)
        {
            foreach (var step in stack.Pop().Steps)
            {
                if (step is JumpStep { Node: >= 0 } jump)
                    _info[jump.Node].Referenced = true;
                else if (step is NodeStep inner)
                {
                    foreach (var exit in inner.Exits.Values)
                        stack.Push(exit);
                }
            }
        }
    }

    private string SymbolOf(Info info)
    {
        if (info.Symbol != null)
            return info.Symbol;
        if (info.FixedName != null)
            return info.Symbol = info.FixedName;
        return info.Symbol = Fresh(StemOf(info));
    }

    // Derive names from graph contents for deterministic output; add numbered suffixes only for collisions. - xlinka

    private const int MaxStem = 24;
    private readonly HashSet<int> _naming = new();
    private Dictionary<int, (int Parent, int Height)>? _loops;

    private string StemOf(Info info)
    {
        if (!_naming.Add(info.Index))
            return Plain(info);
        try
        {
            var stem = Meaningful(info);
            return stem != null && LoomSpelling.IsSymbol(stem) && stem.Length <= MaxStem ? stem : Plain(info);
        }
        finally
        {
            _naming.Remove(info.Index);
        }
    }

    private static string Plain(Info info) => info.Form switch
    {
        Form.Declared => info.Declared switch
        {
            LoomDeclarationKind.Const => "constant",
            LoomDeclarationKind.Local => "localValue",
            _ => "storedValue",
        },
        _ when info.Root == Root.Func => "function",
        _ => KeywordSafe(LoomSpelling.Lowered(info.Node.Type)),
    };

    private static string KeywordSafe(string stem) => !LoomSpelling.IsKeyword(stem) ? stem : stem switch
    {
        "if" => "branch",
        "for" or "while" or "repeat" => "loop",
        "sequence" or "waiting" => "steps",
        "display" => "shown",
        "switch" => "choice",
        _ => stem + "Node",
    };

    private string? Meaningful(Info info)
    {
        var node = info.Node;
        if (info.Form == Form.Declared)
        {
            if (info.Declared == LoomDeclarationKind.Const)
                return node.Values.TryGetValue("value", out var value) && value.Kind == GraphValueKind.Binding
                       && value.Binding < _graph.Bindings.Count ? BindingSymbol(value.Binding) + "Const" : null;
            return TypeWord(node.Signature) is { } type ? (info.Declared == LoomDeclarationKind.Local ? "local" : "stored") + Upper(type) : null;
        }
        if (info.Root == Root.Func || info.Shape == null)
            return null;
        if (info.Root == Root.On)
            return EventStem(info);
        switch (node.Type)
        {
            case "For":
            case "RangeLoop":
                return LoopStem(info);
            case "ForEachItem":
                return SourceName(info, 0) is { } list ? Singular(list) : "item";
            case "While":
                return "loop";
            case "Relay":
                return SourceName(info, 0) is { } carried ? carried + "Relay" : null;
            case "Add":
            case "Subtract":
            case "Multiply":
            case "Divide":
                return Sum(info);
        }
        if (node.Type.EndsWith("GetAt", StringComparison.Ordinal))
            return SourceName(info, 0) is { } from ? Singular(from) : null;
        if (node.Type.Contains("Variable", StringComparison.Ordinal))
        {
            foreach (var key in new[] { "path", "name", "key", "variable" })
            {
                if (node.Values.TryGetValue(key, out var path) && path.Kind == GraphValueKind.String && PathStem(path.String) is { } stem)
                    return stem;
            }
        }
        return null;
    }

    // a named event by its name, "Populate" reads as populate, else the event without its On
    private string? EventStem(Info info)
    {
        foreach (var port in info.Shape!.Positional)
        {
            if (info.Node.Values.TryGetValue(port.Name, out var value) && value.Kind == GraphValueKind.String && PathStem(value.String) is { } stem)
                return stem;
        }
        var type = info.Node.Type;
        return type.Length > 2 && type.StartsWith("On", StringComparison.Ordinal) && char.IsAsciiLetterUpper(type[2])
            ? LoomSpelling.Lowered(type[2..]) : null;
    }

    // what a loop counts. one standing alone counts i, nested ones read as rows and columns and the layers round them
    private string LoopStem(Info info)
    {
        var (parent, height) = LoopShape(info.Index);
        if (SourceName(info, 0, declaredOnly: true) is { } count && Singular(count) is var one && one != count + "Item")
            return one;
        if (parent < 0 && height == 0)
            return "i";
        return height switch
        {
            0 => "col",
            1 => "row",
            2 => "layer",
            _ => "loop",
        };
    }

    private (int Parent, int Height) LoopShape(int index)
    {
        if (_loops == null)
        {
            _loops = new Dictionary<int, (int, int)>();
            foreach (var tree in _trees)
            {
                if (!tree.Gone)
                    WalkLoops(tree.Body, -1);
            }
        }
        return _loops.TryGetValue(index, out var shape) ? shape : (-1, 0);
    }

    private void WalkLoops(Block block, int parent)
    {
        var stack = new Stack<(Block Block, int Parent)>();
        stack.Push((block, parent));
        while (stack.Count > 0)
        {
            var (at, outer) = stack.Pop();
            foreach (var step in at.Steps)
            {
                if (step is not NodeStep inner)
                    continue;
                bool loop = _info[inner.Node].Node.Type is "For" or "RangeLoop" or "ForEachItem" or "While";
                if (loop)
                {
                    _loops![inner.Node] = (outer, 0);
                    for (int up = outer, height = 1; up >= 0; up = _loops[up].Parent, height++)
                    {
                        var shape = _loops[up];
                        if (shape.Height >= height)
                            break;
                        _loops[up] = (shape.Parent, height);
                    }
                }
                foreach (var (exit, exitBlock) in inner.Exits)
                    stack.Push((exitBlock, loop && exit == "body" ? inner.Node : outer));
            }
        }
    }

    // a + b as aPlusB when both sides have a short name, a number or a unit axis
    private string? Sum(Info info)
    {
        var ports = info.Shape!.Positional;
        if (ports.Count != 2 || info.DataIn.Count + info.Node.Values.Count != 2)
            return null;
        var left = Short(info, ports[0].Name);
        var right = Short(info, ports[1].Name);
        if (left == null || right == null || char.IsAsciiDigit(left[0]))
            return null;
        string join = info.Node.Type switch
        {
            "Add" => "Plus",
            "Subtract" => "Minus",
            "Multiply" => "Times",
            _ => "Over",
        };
        return left + join + Upper(right);
    }

    private string? Short(Info info, string port)
    {
        foreach (int w in info.DataIn)
        {
            if (_graph.Data[w].ToPort == port)
                return NameOf(_graph.Data[w]);
        }
        if (!info.Node.Values.TryGetValue(port, out var value))
            return null;
        switch (value.Kind)
        {
            case GraphValueKind.Number when Math.Floor(value.Number) == value.Number && Math.Abs(value.Number) < 1000 && value.Number >= 0:
                return ((long)value.Number).ToString(System.Globalization.CultureInfo.InvariantCulture);
            case GraphValueKind.Numbers:
                {
                    int axis = -1;
                    for (int i = 0; i < value.Numbers.Length; i++)
                    {
                        if (value.Numbers[i] == 0)
                            continue;
                        if (value.Numbers[i] != 1 || axis >= 0 || i > 3)
                            return null;
                        axis = i;
                    }
                    return axis < 0 ? null : "xyzw"[axis].ToString();
                }
            case GraphValueKind.Binding when value.Binding < _graph.Bindings.Count:
                return BindingSymbol(value.Binding);
        }
        return null;
    }

    // the name of what wires into input n, through any relays, null when it reads something with no name
    private string? SourceName(Info info, int input, bool declaredOnly = false)
    {
        var ports = info.Shape?.Positional;
        if (ports == null || input >= ports.Count)
            return null;
        foreach (int w in info.DataIn)
        {
            var wire = _graph.Data[w];
            if (wire.ToPort != ports[input].Name)
                continue;
            if (declaredOnly)
                return At(wire.FromNode) is { Form: Form.Declared, FixedName: { } fixedName } ? fixedName : null;
            return NameOf(wire);
        }
        if (!declaredOnly && info.Node.Values.TryGetValue(ports[input].Name, out var value) && value.Kind == GraphValueKind.Binding
            && value.Binding < _graph.Bindings.Count)
            return BindingSymbol(value.Binding);
        return null;
    }

    private string? NameOf(GraphWire wire)
    {
        if (At(wire.FromNode) is not { } producer || producer.Form == Form.Raw)
            return null;
        if (producer.Form == Form.Inline)
            return producer.Node.Type == "Relay" ? SourceName(producer, 0) : null;
        if (!producer.Referenced && producer.Form is not (Form.Declared or Form.Let))
            return null;
        var name = SymbolOf(producer);
        var outputs = producer.Shape?.Overload.Outputs;
        if (outputs != null && outputs.Count > 1 && outputs[0].Name != wire.FromPort)
            name += Upper(wire.FromPort);
        return name;
    }

    private static string? TypeWord(string? type)
    {
        if (string.IsNullOrEmpty(type))
            return null;
        int open = type.IndexOf('<');
        var word = open < 0 ? type : type[..open];
        return LoomSpelling.IsSymbol(word) ? word : null;
    }

    // "Cell/Points" reads as cellPoints, "Chunx/CellSize" as cellSize, a path whose last part is one word keeps the
    // part before it
    internal static string? PathStem(string? path)
    {
        if (string.IsNullOrWhiteSpace(path))
            return null;
        var parts = new List<string>();
        foreach (var segment in path.Split('/', '\\'))
        {
            var cut = segment;
            int dot = cut.IndexOf('.');
            if (dot > 0)
                cut = cut[..dot];
            var word = Word(cut);
            if (word.Length > 0)
                parts.Add(word);
        }
        if (parts.Count == 0)
            return null;
        var last = parts[^1];
        var stem = parts.Count > 1 && !HasInnerCapital(last) ? parts[^2] + Upper(last) : last;
        stem = LoomSpelling.Lowered(stem);
        return LoomSpelling.IsSymbol(stem) ? stem : null;
    }

    private static string Word(string text)
    {
        var word = new System.Text.StringBuilder(text.Length);
        bool up = false;
        foreach (char c in text)
        {
            if (char.IsAsciiLetterOrDigit(c))
            {
                word.Append(up && word.Length > 0 ? char.ToUpperInvariant(c) : c);
                up = false;
            }
            else
                up = true;
        }
        while (word.Length > 0 && !char.IsAsciiLetter(word[0]))
            word.Remove(0, 1);
        return word.ToString();
    }

    private static bool HasInnerCapital(string word)
    {
        for (int i = 1; i < word.Length; i++)
        {
            if (char.IsAsciiLetterUpper(word[i]))
                return true;
        }
        return false;
    }

    private static string Upper(string word) => word.Length == 0 ? word : char.ToUpperInvariant(word[0]) + word[1..];

    // cellPoints2 is one of cellPoints, one of those is a cellPoint
    private static string Singular(string name)
    {
        var stem = name.TrimEnd('0', '1', '2', '3', '4', '5', '6', '7', '8', '9');
        if (stem.Length == 0)
            stem = name;
        if (stem.Length > 4 && stem.EndsWith("ies", StringComparison.Ordinal))
            return stem[..^3] + "y";
        if (stem.Length > 3 && stem.EndsWith('s') && !stem.EndsWith("ss", StringComparison.Ordinal))
            return stem[..^1];
        return stem + "Item";
    }

    private string Fresh(string stem)
    {
        if (!LoomSpelling.IsSymbol(stem))
            stem = "node";
        if (!_taken.Contains(stem) && !LoomSpelling.IsKeyword(stem) && !_registry.TryGetDefinition(stem, out _))
            return Reserve(stem);
        for (int i = 2; ; i++)
        {
            var name = stem + i.ToString(System.Globalization.CultureInfo.InvariantCulture);
            if (!_taken.Contains(name) && !_registry.TryGetDefinition(name, out _))
                return Reserve(name);
        }
    }

    public Dictionary<string, string> Symbols()
    {
        var symbols = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var info in _info)
        {
            if (info.Symbol != null)
                symbols[info.Node.Id] = info.Symbol;
        }
        return symbols;
    }

    private string BindingSymbol(int binding)
    {
        if (_bindingSymbols[binding] is { } symbol)
            return symbol;
        return _bindingSymbols[binding] = Fresh("binding");
    }

    // ---------------------------------------------------------------- syntax

    private LoomUnit Emit()
    {
        var unit = new LoomUnit { HasLayout = true, Header = LoomNotes.Clean(_graph.Header), Footer = LoomNotes.Clean(_graph.Footer) };
        for (int i = 0; i < _graph.Bindings.Count; i++)
        {
            var binding = _graph.Bindings[i];
            var symbol = BindingSymbol(i);
            unit.Items.Add(new LoomRefItem
            {
                Type = binding.Type,
                Name = binding.Name,
                Alias = symbol == binding.Name ? null : symbol,
                Path = _refPath?.Invoke(i),
            });
        }

        // declarations, then lets, then everything else by the place of its first node. each made in that order so
        // the names it makes up count up down the page
        var makers = new List<(int Group, int Order, Func<LoomItem> Make)>();
        foreach (var info in _info)
        {
            var at = info;
            switch (info.Form)
            {
                case Form.Declared:
                    makers.Add((0, info.Index, () => Declaration(at)));
                    break;
                case Form.Let:
                    makers.Add((1, info.Index, () => Noted(new LoomLetItem { Name = SymbolOf(at), Value = Expression(at) }, at)));
                    break;
                case Form.Raw:
                    makers.Add((2, info.Index, () => RawItem(at)));
                    break;
                case Form.Top:
                    makers.Add((2, info.Index, () => TopItem(at)));
                    break;
            }
        }
        foreach (var tree in _trees)
        {
            var at = tree;
            if (!tree.Gone)
                makers.Add((2, tree.Head, () => TreeItem(at)));
        }
        makers.Sort((a, b) => a.Group != b.Group ? a.Group.CompareTo(b.Group) : a.Order.CompareTo(b.Order));
        foreach (var (_, _, make) in makers)
            unit.Items.Add(make());

        foreach (int w in _looseData)
        {
            var wire = _graph.Data[w];
            unit.Items.Add(new LoomWireItem { IsFlow = false, From = Endpoint(wire.FromNode, wire.FromPort), To = Endpoint(wire.ToNode, wire.ToPort) });
        }
        foreach (int w in _looseFlow)
        {
            var wire = _graph.Flow[w];
            unit.Items.Add(new LoomWireItem { IsFlow = true, From = Endpoint(wire.FromNode, wire.FromPort), To = Endpoint(wire.ToNode, wire.ToPort) });
        }

        Layout(unit);
        return unit;
    }

    private void Layout(LoomUnit unit)
    {
        var placed = new bool[_info.Length];
        foreach (var site in LoomSites.Of(unit))
        {
            if (!_tags.TryGetValue(site.Syntax, out int index) || placed[index])
                throw new InvalidOperationException("a printed node site does not map back to one node");
            placed[index] = true;
            var node = _info[index].Node;
            var line = new LoomLayoutLine { Id = node.Id, Type = node.Type };
            var p = node.Position;
            if (BitConverter.SingleToInt32Bits(p.x) != 0 || BitConverter.SingleToInt32Bits(p.y) != 0 || BitConverter.SingleToInt32Bits(p.z) != 0)
                line.Position = p;
            if (!IsSquare(node.Rotation))
                line.Rotation = node.Rotation;
            unit.Layout.Add(line);
        }
        for (int i = 0; i < placed.Length; i++)
        {
            if (!placed[i])
                throw new InvalidOperationException($"node {_info[i].Node.Id} was not printed");
        }
    }

    // the canonical writer leaves an identity rotation out, within its rounding
    internal static bool IsSquare(floatQ rotation) => Math.Abs(floatQ.Dot(rotation, floatQ.Identity)) > 1f - 1e-6f;

    private T Tag<T>(T syntax, Info info) where T : LoomSyntax
    {
        _tags[syntax] = info.Index;
        return syntax;
    }

    // the node's comments on the statement or item that makes it
    private static T Noted<T>(T syntax, Info info) where T : LoomSyntax
    {
        syntax.Note = LoomNotes.Clean(info.Node.Note);
        syntax.EndNote = LoomNotes.CleanEnd(info.Node.EndNote);
        return syntax;
    }

    private LoomTarget Endpoint(string id, string port)
    {
        var info = At(id);
        if (info == null)
            return new LoomTarget { Name = id, IsNodeId = true, Port = port };
        return new LoomTarget { Name = SymbolOf(info), Port = port };
    }

    private LoomTarget JumpTarget(JumpStep jump)
    {
        if (jump.Node < 0)
            return new LoomTarget { Name = jump.Ghost!, IsNodeId = true, Port = jump.Port };
        var info = _info[jump.Node];
        var target = new LoomTarget { Name = SymbolOf(info) };
        if (info.Form == Form.Raw || info.Shape?.Entry != jump.Port)
            target.Port = jump.Port;
        return target;
    }

    private LoomDeclarationItem Declaration(Info info)
    {
        var node = info.Node;
        var item = Noted(Tag(new LoomDeclarationItem { Kind = info.Declared, Type = node.Signature! }, info), info);
        var symbol = SymbolOf(info);
        if (info.Declared == LoomDeclarationKind.Const)
        {
            item.Alias = symbol;
            if (node.Values.TryGetValue("value", out var value))
                item.Initial = Literal(value, null);
            return item;
        }
        if (node.Values.TryGetValue("name", out var name))
        {
            item.Name = name.String;
            item.Alias = symbol == name.String ? null : symbol;
        }
        else
        {
            item.Alias = symbol;
        }
        if (node.Values.TryGetValue("initial", out var initial))
            item.Initial = Literal(initial, null);
        return item;
    }

    private LoomItem RawItem(Info info)
    {
        var node = info.Node;
        var item = Noted(Tag(new LoomRawItem
        {
            Alias = SymbolOf(info),
            Type = node.Type,
            Signature = string.IsNullOrEmpty(node.Signature) ? null : node.Signature,
            Version = node.Version == 1 ? null : node.Version,
        }, info), info);
        foreach (var (key, value) in node.Values.OrderBy(p => p.Key, StringComparer.Ordinal))
            item.Arguments.Add(new LoomArgument { Name = key, Value = Literal(value, null) });
        foreach (int w in info.DataIn)
        {
            var wire = _graph.Data[w];
            item.Arguments.Add(new LoomArgument { Name = wire.ToPort, Value = Read(wire, info) });
        }
        foreach (int w in info.FlowOut)
        {
            var wire = _graph.Flow[w];
            item.Exits.Add(new LoomRawExit { Exit = wire.FromPort, Target = Endpoint(wire.ToNode, wire.ToPort) });
        }
        return item;
    }

    private LoomItem TopItem(Info info)
    {
        var value = Expression(info);
        if (value is LoomCall call && info.Shape!.Kind == NodeKind.Display && IsClass(info, "Display"))
            call.Name = "display";
        return Noted(new LoomTopItem { Value = value, IsDrive = info.Shape!.Kind == NodeKind.Drive }, info);
    }

    private LoomItem TreeItem(Tree tree)
    {
        var head = _info[tree.Head];
        switch (tree.Kind)
        {
            case Root.On:
                {
                    var call = Tag(new LoomCall { Name = head.Node.Type, Signature = Signature(head) }, head);
                    Arguments(head, call.Arguments, null);
                    return Noted(new LoomEventItem { Call = call, Alias = head.Referenced ? SymbolOf(head) : null, Body = Body(tree.Body, null, null) }, head);
                }
            case Root.Func:
                {
                    var item = Noted(Tag(new LoomFunctionItem(), head), head);
                    var symbol = SymbolOf(head);
                    if (head.Node.Values.TryGetValue("name", out var name))
                    {
                        item.Name = name.String;
                        item.Alias = symbol == name.String ? null : symbol;
                    }
                    else
                    {
                        item.Alias = symbol;
                    }
                    if (!string.IsNullOrEmpty(head.Node.Signature) && FunctionSignature.TryParse(head.Node.Signature, out var signature, out _))
                    {
                        item.Parameters = signature!.Inputs.Select(p => new LoomParameter { Type = p.Type.Name, Name = p.Name }).ToList();
                        item.Results.AddRange(signature.Outputs.Select(p => new LoomParameter { Type = p.Type.Name, Name = p.Name }));
                    }
                    item.Body = Body(tree.Body, item, head);
                    return item;
                }
            default:
                {
                    // nothing flows into an unreached one, so its head is named like any statement if anything reads it
                    var chain = Noted(new LoomChainItem(), head);
                    if (tree.Kind == Root.Chain)
                        chain.Label = SymbolOf(head);
                    _chainHead = head.Index;
                    chain.Body = Body(tree.Body, null, null, chain.Label != null ? head.Index : -1);
                    _chainHead = -1;
                    return chain;
                }
        }
    }

    private LoomBlock Body(Block block, LoomFunctionItem? function, Info? functionNode, int labelled = -1)
    {
        var body = new LoomBlock();
        foreach (var step in block.Steps)
            body.Statements.Add(StatementOf(step, function, functionNode, labelled));
        return body;
    }

    // a chain's head statement leaves its comments to the chain line above it, both pair with the same node
    private int _chainHead = -1;

    private LoomStatement StatementOf(Step step, LoomFunctionItem? function, Info? functionNode, int labelled)
    {
        System.Runtime.CompilerServices.RuntimeHelpers.EnsureSufficientExecutionStack();
        if (step is JumpStep jump)
            return new LoomGotoStatement { Target = JumpTarget(jump) };
        var node = (NodeStep)step;
        var info = _info[node.Node];
        var statement = StatementBody(node, info, function, functionNode, labelled);
        if (info.Index != _chainHead)
            Noted(statement, info);
        else
            _chainHead = -1;
        return statement;
    }

    private LoomStatement StatementBody(NodeStep node, Info info, LoomFunctionItem? function, Info? functionNode, int labelled)
    {
        bool named = info.Referenced && info.Index != labelled;

        if (!named && Assign(info) is { } assign)
            return assign;
        if (!named && functionNode != null && Returns(info, functionNode) is { } back)
            return back;

        var keyword = LoomShape.KeywordOf(info.Node.Type);
        if (keyword != null && IsClass(info, info.Node.Type) && info.Shape!.FitsKeyword(keyword)
            && (keyword != "sequence" && keyword != "waiting"
                || Signature(info) == LoomShape.StepsSignature(_registry, info.Node.Type, info.Shape.Exits.Count))
            && (keyword != "pulse" || (info.Node.Values.Count == 0 && info.DataIn.Count == 0 && Signature(info) == null && !named)))
            return Keyword(keyword, node, info, function, functionNode, named);

        var call = Call(info);
        var statement = new LoomNodeStatement { Call = call, Alias = named ? SymbolOf(info) : null };
        foreach (var exit in info.Shape!.Exits)
        {
            if (node.Exits.TryGetValue(exit, out var block))
                statement.Exits.Add(new LoomExitBlock { Exit = exit, Block = Body(block, function, functionNode) });
        }
        statement.UsesVar = named && statement.Exits.Count == 0;
        return statement;
    }

    private LoomNodeStatement Keyword(string keyword, NodeStep node, Info info, LoomFunctionItem? function, Info? functionNode, bool named)
    {
        var statement = Tag(new LoomNodeStatement { Keyword = keyword, Alias = named ? SymbolOf(info) : null }, info);
        if (keyword == "pulse")
            return statement;
        var call = new LoomCall { Name = keyword };
        if (keyword is not ("sequence" or "waiting"))
            call.Signature = Signature(info);
        Arguments(info, call.Arguments, null);
        statement.Call = call;
        LoomBlock BlockOf(string exit) => node.Exits.TryGetValue(exit, out var block) ? Body(block, function, functionNode) : new LoomBlock();
        switch (keyword)
        {
            case "if":
                statement.Main = BlockOf("true");
                if (node.Exits.TryGetValue("false", out var otherwise) && otherwise.Steps.Count > 0)
                    statement.Else = BlockOf("false");
                break;
            case "sequence":
            case "waiting":
                foreach (var exit in info.Shape!.Exits)
                    statement.Steps.Add(BlockOf(exit));
                break;
            default:
                statement.Main = BlockOf("body");
                break;
        }
        return statement;
    }

    private LoomAssignStatement? Assign(Info info)
    {
        var node = info.Node;
        var kind = node.Type switch
        {
            "WriteValue" => LoomAssignKind.Write,
            "IncrementValue" => LoomAssignKind.Add,
            "DecrementValue" => LoomAssignKind.Subtract,
            _ => (LoomAssignKind?)null,
        };
        if (kind == null || !IsClass(info, node.Type) || info.Shape!.Continuation != "next" || info.Shape.Entry != "in")
            return null;
        string port = kind == LoomAssignKind.Write ? "value" : "by";
        if (!KeysWithin(info, "var", port) || !node.Values.TryGetValue("var", out var pointer) || pointer.Kind != GraphValueKind.String)
            return null;
        if (At(pointer.String!) is not { Form: Form.Declared, Declared: LoomDeclarationKind.Stored or LoomDeclarationKind.Local } variable
            || Signature(variable) != Signature(info))
            return null;
        if (info.DataIn.Count > 1 || info.DataIn.Count == 1 && _graph.Data[info.DataIn[0]].ToPort != port)
            return null;
        bool wired = info.DataIn.Count == 1;
        bool valued = node.Values.TryGetValue(port, out var value);
        if (wired && valued || kind == LoomAssignKind.Write && !wired && !valued)
            return null;
        var assign = Tag(new LoomAssignStatement { Name = SymbolOf(variable), Kind = kind.Value }, info);
        if (wired)
            assign.Value = Read(_graph.Data[info.DataIn[0]], info);
        else if (valued)
            assign.Value = Literal(value!, null);
        else
            assign.Kind = kind == LoomAssignKind.Add ? LoomAssignKind.Increment : LoomAssignKind.Decrement;
        return assign;
    }

    private LoomReturnStatement? Returns(Info info, Info function)
    {
        if (!IsClass(info, "Return") || !KeysWithinInputs(info, "fn") || !info.Node.Values.TryGetValue("fn", out var pointer)
            || pointer.Kind != GraphValueKind.String || pointer.String != function.Node.Id
            || (info.Node.Signature ?? string.Empty) != (function.Node.Signature ?? string.Empty))
            return null;
        var back = Tag(new LoomReturnStatement(), info);
        Arguments(info, back.Arguments, "fn");
        return back;
    }

    // an empty signature writes the same document as none, so it prints the same
    private static string? Signature(Info info) => string.IsNullOrEmpty(info.Node.Signature) ? null : info.Node.Signature;

    // a flowless node as an operator when its operands spell its types, else as a call
    private LoomExpression Expression(Info info) => (LoomExpression?)Operator(info) ?? Call(info);

    private LoomOperator? Operator(Info info)
    {
        if (info.Index >= _operator.Length || !_operator[info.Index])
            return null;
        var shape = info.Shape!;
        var ports = shape.Positional;
        var made = Tag(new LoomOperator { Op = LoomOperator.OpOf(info.Node.Type)! }, info);
        for (int i = 0; i < ports.Count; i++)
        {
            GraphWire? wire = null;
            foreach (int w in info.DataIn)
            {
                if (_graph.Data[w].ToPort == ports[i].Name)
                    wire = _graph.Data[w];
            }
            if (wire is { } wired)
                made.Operands.Add(Read(wired, info));
            else
                made.Operands.Add(TypedLiteral(info.Node.Values[ports[i].Name], ports[i].Type.Name));
        }
        return made;
    }

    // + - * / % comparisons and logic, when every input has exactly one thing in it and the node's "sig" is just
    // what those things are typed as in text -xlinka
    private bool Fits(Info info)
    {
        var type = info.Node.Type;
        if (info.Form is not (Form.Inline or Form.Let or Form.Top) || LoomOperator.OpOf(type) == null || !IsClass(info, type))
            return false;
        var shape = info.Shape!;
        var ports = shape.Positional;
        bool unary = LoomOperator.IsUnaryClass(type);
        if (unary ? ports.Count != 1 : ports.Count < 2)
            return false;
        foreach (var key in info.Node.Values.Keys)
        {
            if (!ports.Any(p => p.Name == key))
                return false;
        }
        var wires = new GraphWire?[ports.Count];
        foreach (int w in info.DataIn)
        {
            var wire = _graph.Data[w];
            int at = -1;
            for (int i = 0; i < ports.Count; i++)
            {
                if (ports[i].Name == wire.ToPort)
                    at = i;
            }
            if (at < 0 || wires[at] != null)
                return false;
            wires[at] = wire;
        }
        var types = new string[ports.Count];
        for (int i = 0; i < ports.Count; i++)
        {
            bool valued = info.Node.Values.TryGetValue(ports[i].Name, out var value);
            if (wires[i] is { } wire)
            {
                if (valued || At(wire.FromNode) is not { Form: not Form.Raw, Shape: { } from } || from.Overload.OutputIndex(wire.FromPort) is var output && output < 0)
                    return false;
                types[i] = from.Overload.Outputs[from.Overload.OutputIndex(wire.FromPort)].Type.Name;
            }
            else if (!valued || TypedType(value!, ports[i].Type.Name) is not { } typed)
                return false;
            else
                types[i] = typed;
        }
        return Signature(info) == string.Join(",", types);
    }

    // the type a value set on an operand reads as in text, null when no literal spells it
    private string? TypedType(GraphValue value, string port) => value.Kind switch
    {
        GraphValueKind.Number when LoomSpelling.Typed(value.Number, port) != null => port,
        GraphValueKind.Bool when port == "bool" => "bool",
        GraphValueKind.String when port == "string" => "string",
        GraphValueKind.Binding when value.Binding < _graph.Bindings.Count => _graph.Bindings[value.Binding].Type,
        _ => null,
    };

    private LoomExpression TypedLiteral(GraphValue value, string port)
    {
        if (value.Kind == GraphValueKind.Number)
            return new LoomLiteral { Kind = LoomLiteralKind.Number, Number = value.Number, NumberType = port };
        return Literal(value, null);
    }

    // the call form of a flowless node, with Evaluate Function on a func read by its name
    private LoomCall Call(Info info)
    {
        if (FunctionCall(info) is { } named)
        {
            var sugar = Tag(new LoomCall { Name = named }, info);
            Arguments(info, sugar.Arguments, "fn");
            return sugar;
        }
        var call = Tag(new LoomCall { Name = info.Node.Type, Signature = Signature(info) }, info);
        Arguments(info, call.Arguments, null);
        return call;
    }

    // Call Function and Evaluate Function aimed at a func written as one read as a call by its name
    private string? FunctionCall(Info info)
    {
        if (!(IsClass(info, "CallFunction") || IsClass(info, "EvaluateFunction")) || !KeysWithinInputs(info, "fn")
            || !info.Node.Values.TryGetValue("fn", out var pointer) || pointer.Kind != GraphValueKind.String)
            return null;
        if (At(pointer.String!) is not { Root: Root.Func } function
            || (function.Node.Signature ?? string.Empty) != (info.Node.Signature ?? string.Empty))
            return null;
        return SymbolOf(function);
    }

    // inputs by position as far as the last one given, gaps as _, then by name: a second wire into one input, a value
    // under a wire, settings, inputs the node doesnt have, and values for anything else, by name
    private void Arguments(Info info, List<LoomArgument> into, string? implied)
    {
        var node = info.Node;
        var shape = info.Shape!;
        var wires = new Dictionary<string, List<GraphWire>>(StringComparer.Ordinal);
        var order = new List<string>();
        foreach (int w in info.DataIn)
        {
            var wire = _graph.Data[w];
            if (!wires.TryGetValue(wire.ToPort, out var list))
            {
                wires[wire.ToPort] = list = new List<GraphWire>();
                order.Add(wire.ToPort);
            }
            list.Add(wire);
        }

        var slots = new LoomExpression?[shape.Positional.Count];
        int last = -1;
        for (int i = 0; i < slots.Length; i++)
        {
            var port = shape.Positional[i].Name;
            if (wires.TryGetValue(port, out var list))
                slots[i] = Read(list[0], info);
            else if (node.Values.TryGetValue(port, out var value))
                slots[i] = Literal(value, shape.PointerKey == port ? info : null);
            if (slots[i] != null)
                last = i;
        }
        for (int i = 0; i <= last; i++)
            into.Add(new LoomArgument { Value = slots[i] });

        var named = new HashSet<string>(StringComparer.Ordinal);
        foreach (var port in shape.Positional)
        {
            named.Add(port.Name);
            if (!wires.TryGetValue(port.Name, out var list))
                continue;
            for (int i = 1; i < list.Count; i++)
                into.Add(new LoomArgument { Name = port.Name, Value = Read(list[i], info) });
            if (node.Values.TryGetValue(port.Name, out var value))
                into.Add(new LoomArgument { Name = port.Name, Value = Literal(value, shape.PointerKey == port.Name ? info : null) });
        }
        foreach (var port in shape.Overload.Inputs)
        {
            if (!named.Add(port.Name))
                continue;
            if (wires.TryGetValue(port.Name, out var list))
            {
                foreach (var wire in list)
                    into.Add(new LoomArgument { Name = port.Name, Value = Read(wire, info) });
            }
            if (node.Values.TryGetValue(port.Name, out var value))
                into.Add(new LoomArgument { Name = port.Name, Value = Literal(value, shape.PointerKey == port.Name ? info : null) });
        }
        foreach (var port in order)
        {
            if (named.Contains(port))
                continue;
            foreach (var wire in wires[port])
                into.Add(new LoomArgument { Name = port, Value = Read(wire, info) });
        }
        foreach (var (key, value) in node.Values.OrderBy(p => p.Key, StringComparer.Ordinal))
        {
            if (named.Contains(key) || key == implied)
                continue;
            into.Add(new LoomArgument { Name = key, Value = Literal(value, shape.PointerKey == key ? info : null) });
        }
    }

    // a value as text: a binding by its ref, a pointer by the name of the node it points at
    private LoomExpression Literal(GraphValue value, Info? pointing)
    {
        if (value.Kind == GraphValueKind.Binding && value.Binding < _graph.Bindings.Count)
            return new LoomNameExpression { Name = BindingSymbol(value.Binding) };
        if (pointing != null && value.Kind == GraphValueKind.String && At(value.String!) is { } target)
            return new LoomPointer { Name = SymbolOf(target) };
        return LoomLiteral.Of(value);
    }

    // what a data wire reads: the producer inline when this is its only reader, else its name and the output
    private LoomExpression Read(GraphWire wire, Info consumer)
    {
        System.Runtime.CompilerServices.RuntimeHelpers.EnsureSufficientExecutionStack();
        var producer = At(wire.FromNode);
        if (producer == null)
            return new LoomMemberExpression { Target = new LoomNameExpression { Name = wire.FromNode, IsNodeId = true }, Port = wire.FromPort };
        // a node written out whole reads as having no ports, so its outputs are always named
        bool single = producer.Form != Form.Raw && producer.Shape != null && producer.Shape.Overload.Outputs.Count >= 1
            && producer.Shape.Overload.Outputs[0].Name == wire.FromPort;
        if (producer.Form == Form.Inline && producer.Parent == consumer.Index)
        {
            var inline = Expression(producer);
            return single ? inline : new LoomMemberExpression { Target = inline, Port = wire.FromPort };
        }
        var name = new LoomNameExpression { Name = SymbolOf(producer) };
        if (single && producer.Shape!.Overload.Outputs.Count == 1)
            return name;
        return new LoomMemberExpression { Target = name, Port = wire.FromPort };
    }
}
