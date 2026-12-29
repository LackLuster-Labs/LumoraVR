// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Lumora.Core.Math;

namespace Lumora.Script.LoomSharp;

// Resolve names only from the document and node registry; the compiler validates the result again. - xlinka
// Collect declarations, allocate nodes in text/layout order, then resolve values and wires after every id exists. - xlinka
internal sealed class LoomLowerer
{
    private sealed class Made
    {
        public string Type = string.Empty;
        public string? Signature;
        public int Version = 1;
        public bool Raw;
        public readonly Dictionary<string, GraphValue> Values = new(StringComparer.Ordinal);
        public LoomSyntax At = null!;
        public LoomShape? Shape;
        public bool Resolved;
        public string Id = string.Empty;
        public float3 Position;
        public floatQ Rotation = floatQ.Identity;
        public int Index;
        public string? Note;
        public string? EndNote;
        public string? Name;
    }

    private sealed class Symbol
    {
        public int Binding = -1;
        public Made? Node;
        public LoomDeclarationItem? Variable;
        public LoomFunctionItem? Function;
        public string? FunctionSignature;
        public LoomSpan Span;
    }

    private readonly record struct End(Made? Node, string? Ghost, string Port)
    {
        public string Id => Node?.Id ?? Ghost!;
    }

    private readonly record struct Wire(End From, End To);

    private readonly NodeRegistry _registry;
    private readonly LoomLimits _limits;
    private readonly LoomUnit _unit;
    private readonly List<LoomDiagnostic> _errors = new();
    private readonly Dictionary<string, Symbol> _symbols = new(StringComparer.Ordinal);
    private readonly List<GraphBinding> _bindings = new();
    private readonly List<Made> _made = new();
    private readonly Dictionary<LoomSyntax, Made> _of = new(ReferenceEqualityComparer.Instance);
    private readonly Dictionary<string, Made> _byId = new(StringComparer.Ordinal);
    private readonly List<Wire> _data = new();
    private readonly List<Wire> _flow = new();
    private readonly List<LoomOperator> _operators = new();
    private readonly HashSet<Made> _untyped = new(ReferenceEqualityComparer.Instance);
    private string? _footer;

    public List<LoomLayoutLine> Unplaced { get; } = new();

    private LoomLowerer(NodeRegistry registry, LoomLimits limits, LoomUnit unit)
    {
        _registry = registry;
        _limits = limits;
        _unit = unit;
    }

    public static ScriptGraph? Lower(LoomUnit unit, NodeRegistry registry, LoomLimits limits, List<LoomDiagnostic> diagnostics,
        out List<string> unmatched, out List<LoomLayoutLine> unplaced)
    {
        var lowerer = new LoomLowerer(registry, limits, unit);
        unmatched = new List<string>();
        unplaced = lowerer.Unplaced;
        ScriptGraph? graph = null;
        try
        {
            graph = lowerer.Run(unmatched);
        }
        catch (LoomSyntaxException ex)
        {
            lowerer._errors.Add(new LoomDiagnostic(ex.Span, ex.Message));
        }
        diagnostics.AddRange(lowerer._errors);
        return lowerer._errors.Any(e => e.IsError) ? null : graph;
    }

    private static LoomSyntaxException Fail(LoomSyntax at, string message) => new(at.Span, message);

    // every name that goes into the document is one the graph reader takes, so what comes out always reads
    private static string Port(string port, LoomSyntax at)
        => NodePort.IsValidName(port) ? port : throw Fail(at, $"'{port}' cannot name a port: a letter, then letters, digits or _");

    private ScriptGraph Run(List<string> unmatched)
    {
        Declare();
        var sites = LoomSites.Of(_unit);
        foreach (var site in sites)
            Make(site);
        foreach (var item in _unit.Items)
            Names(item);
        Place(unmatched);
        Infer();
        foreach (var item in _unit.Items)
            Fill(item);
        Notes();
        return Assemble();
    }

    // ---------------------------------------------------------------- names

    private void Add(string name, Symbol symbol, LoomSyntax at)
    {
        symbol.Span = at.Span;
        if (!_symbols.TryAdd(name, symbol))
            throw Fail(at, $"'{name}' is already a name in this script");
    }

    private void Declare()
    {
        foreach (var item in _unit.Items)
        {
            switch (item)
            {
                case LoomRefItem reference:
                    if (!NodePort.IsValidName(reference.Name))
                        throw Fail(reference, $"'{reference.Name}' cannot name a binding");
                    if (reference.Type.Length == 0 || reference.Type.Length > ScriptTypes.MaxNameLength)
                        throw Fail(reference, $"a binding type is 1 to {ScriptTypes.MaxNameLength} characters");
                    if (_bindings.Any(b => b.Name == reference.Name))
                        throw Fail(reference, $"binding '{reference.Name}' is declared twice");
                    Add(reference.Alias ?? reference.Name, new Symbol { Binding = _bindings.Count }, reference);
                    _bindings.Add(new GraphBinding(reference.Name, reference.Type));
                    break;
                case LoomDeclarationItem declaration:
                    Add(declaration.Alias ?? declaration.Name!, new Symbol { Variable = declaration }, declaration);
                    break;
                case LoomFunctionItem function:
                    Add(function.Alias ?? function.Name!, new Symbol { Function = function, FunctionSignature = SignatureOf(function) }, function);
                    break;
            }
        }
    }

    private static string? SignatureOf(LoomFunctionItem function)
    {
        if (function.Parameters == null)
            return null;
        return string.Join(",", function.Parameters.Select(p => p.Name + ":" + p.Type)) + FunctionSignature.Bar
            + string.Join(",", function.Results.Select(p => p.Name + ":" + p.Type));
    }

    private Symbol Lookup(string name, LoomSyntax at)
        => _symbols.TryGetValue(name, out var symbol) ? symbol : throw Fail(at, $"nothing in this script is called '{name}'");

    private Symbol? FunctionNamed(string name)
        => _symbols.TryGetValue(name, out var symbol) && symbol.Function != null ? symbol : null;

    // ---------------------------------------------------------------- nodes

    private Made New(LoomSyntax at, string type, string? signature)
    {
        if (!NodePort.IsValidName(type))
            throw Fail(at, $"'{type}' cannot name a node type");
        if (signature != null && signature.Length > GraphLimits.Default.MaxSignatureLength)
            throw Fail(at, $"a signature is at most {GraphLimits.Default.MaxSignatureLength} characters");
        var made = new Made { At = at, Type = type, Signature = string.IsNullOrEmpty(signature) ? null : signature, Index = _made.Count };
        if (_registry.TryGetDefinition(type, out var definition))
            made.Version = definition.Version;
        _made.Add(made);
        _of[at] = made;
        return made;
    }

    private void Name(string? alias, Made node, LoomSyntax at)
    {
        if (alias == null)
            return;
        Add(alias, new Symbol { Node = node }, at);
        node.Name ??= alias;
    }

    // comments go on the node their statement makes first, the same node its layout line pairs with
    private void Notes()
    {
        foreach (var placed in LoomNotes.Collect(_unit, out _footer))
        {
            if (!_of.TryGetValue(placed.Site, out var made))
                continue;
            made.Note = LoomNotes.Join(made.Note, placed.Note);
            made.EndNote = LoomNotes.JoinEnd(made.EndNote, placed.EndNote);
        }
    }

    private void Make(LoomSite site)
    {
        switch (site.Syntax)
        {
            case LoomDeclarationItem declaration:
                {
                    var type = declaration.Kind switch
                    {
                        LoomDeclarationKind.Stored => "StoredValue",
                        LoomDeclarationKind.Local => "LocalValue",
                        _ => "Constant",
                    };
                    var made = New(declaration, type, declaration.Type);
                    made.Name = declaration.Alias;
                    _symbols[declaration.Alias ?? declaration.Name!].Node = made;
                    break;
                }
            case LoomFunctionItem function:
                {
                    var made = New(function, "Function", SignatureOf(function));
                    made.Name = function.Alias;
                    _symbols[function.Alias ?? function.Name!].Node = made;
                    break;
                }
            case LoomRawItem raw:
                {
                    var made = New(raw, raw.Type, raw.Signature);
                    made.Raw = true;
                    made.Version = raw.Version ?? 1;
                    break;
                }
            case LoomCall call:
                {
                    var function = FunctionNamed(call.Name);
                    if (function != null)
                    {
                        if (call.Signature != null)
                            throw Fail(call, $"'{call.Name}' is a Function here, its ports come from its declaration");
                        New(call, site.Statement ? "CallFunction" : "EvaluateFunction", function.FunctionSignature);
                    }
                    else
                    {
                        var type = call.Name == "display" ? "Display" : call.Name;
                        if (!NodePort.IsValidName(type))
                            throw Fail(call, $"'{call.Name}' is not a node type");
                        New(call, type, call.Signature);
                    }
                    break;
                }
            case LoomNodeStatement node:
                {
                    var type = LoomShape.KeywordClass(node.Keyword!)!;
                    var signature = node.Call?.Signature;
                    if (signature == null && node.Keyword is "sequence" or "waiting")
                        signature = LoomShape.StepsSignature(_registry, type, node.Steps.Count);
                    New(node, type, signature);
                    break;
                }
            case LoomAssignStatement assign:
                {
                    var symbol = Lookup(assign.Name, assign);
                    if (symbol.Variable is not { Kind: LoomDeclarationKind.Stored or LoomDeclarationKind.Local } variable)
                        throw Fail(assign, $"'{assign.Name}' is not a stored or local value");
                    var type = assign.Kind switch
                    {
                        LoomAssignKind.Write => "WriteValue",
                        LoomAssignKind.Add or LoomAssignKind.Increment => "IncrementValue",
                        _ => "DecrementValue",
                    };
                    New(assign, type, variable.Type);
                    break;
                }
            case LoomReturnStatement back:
                {
                    if (site.Function == null)
                        throw Fail(back, "return stands inside a func");
                    New(back, "Return", SignatureOf(site.Function));
                    break;
                }
            case LoomOperator op:
                {
                    var made = New(op, LoomOperator.ClassOf(op.Op, op.IsUnary) ?? throw Fail(op, $"'{op.Op}' is not an operator"), null);
                    _operators.Add(op);
                    _untyped.Add(made);
                    break;
                }
        }
    }

    // an operator's "sig" is its operands' types: a literal by its spelling, a binding by its ref, a wire by the
    // output it reads. an operator reading another one waits for that one's types first
    private void Infer()
    {
        var operatorOf = new Dictionary<Made, LoomOperator>(ReferenceEqualityComparer.Instance);
        foreach (var op in _operators)
            operatorOf[_of[op]] = op;
        var waiting = new Dictionary<LoomOperator, int>(ReferenceEqualityComparer.Instance);
        var readers = new Dictionary<LoomOperator, List<LoomOperator>>(ReferenceEqualityComparer.Instance);
        var ready = new Queue<LoomOperator>();
        foreach (var op in _operators)
        {
            int count = 0;
            foreach (var operand in op.Operands)
            {
                if (ProducerOf(operand) is { } producer && operatorOf.TryGetValue(producer, out var feeding))
                {
                    count++;
                    if (!readers.TryGetValue(feeding, out var list))
                        readers[feeding] = list = new List<LoomOperator>();
                    list.Add(op);
                }
            }
            waiting[op] = count;
            if (count == 0)
                ready.Enqueue(op);
        }
        int typed = 0;
        while (ready.Count > 0)
        {
            var op = ready.Dequeue();
            var types = new string[op.Operands.Count];
            for (int k = 0; k < types.Length; k++)
                types[k] = TypeOf(op.Operands[k], out _)
                    ?? throw Fail(op.Operands[k], $"the type of this operand of {op.Op} cannot be told; write the node as a call with its signature");
            var made = _of[op];
            made.Signature = string.Join(",", types);
            _untyped.Remove(made);
            typed++;
            if (readers.TryGetValue(op, out var list))
            {
                foreach (var reader in list)
                {
                    if (--waiting[reader] == 0)
                        ready.Enqueue(reader);
                }
            }
        }
        if (typed < _operators.Count)
            throw Fail(_operators.First(o => _untyped.Contains(_of[o])), "these operators read each other round a loop; write one as a call with its signature");
    }

    // the node an operand reads from, whatever form it reads it in
    private Made? ProducerOf(LoomExpression expression) => expression switch
    {
        LoomCall call => _of[call],
        LoomOperator op => _of[op],
        LoomMemberExpression member => member.Target switch
        {
            LoomCall call => _of[call],
            LoomOperator op => _of[op],
            LoomNameExpression { IsNodeId: true } id => _byId.GetValueOrDefault(id.Name),
            LoomNameExpression name => _symbols.TryGetValue(name.Name, out var symbol) ? symbol.Node : null,
            _ => null,
        },
        LoomNameExpression { IsNodeId: false } name => _symbols.TryGetValue(name.Name, out var symbol) ? symbol.Node : null,
        _ => null,
    };

    private string? TypeOf(LoomExpression expression, out bool waiting)
    {
        waiting = false;
        switch (expression)
        {
            case LoomLiteral literal:
                return literal.Kind switch
                {
                    LoomLiteralKind.Number => literal.NumberType,
                    LoomLiteralKind.Bool => "bool",
                    LoomLiteralKind.String => "string",
                    LoomLiteralKind.Binding when literal.Binding < _bindings.Count => _bindings[literal.Binding].Type,
                    _ => null,
                };
            case LoomNameExpression { IsNodeId: false } name:
                {
                    var symbol = Lookup(name.Name, name);
                    if (symbol.Binding >= 0)
                        return _bindings[symbol.Binding].Type;
                    return symbol.Node == null ? null : OutputType(symbol.Node, null, out waiting);
                }
            case LoomMemberExpression member:
                {
                    Made? node = member.Target switch
                    {
                        LoomCall call => _of[call],
                        LoomOperator inner => _of[inner],
                        LoomNameExpression { IsNodeId: true } id => _byId.GetValueOrDefault(id.Name),
                        LoomNameExpression name => Lookup(name.Name, name).Node,
                        _ => null,
                    };
                    return node == null ? null : OutputType(node, member.Port, out waiting);
                }
            case LoomCall call:
                return OutputType(_of[call], null, out waiting);
            case LoomOperator inner:
                return OutputType(_of[inner], null, out waiting);
        }
        return null;
    }

    private string? OutputType(Made made, string? port, out bool waiting)
    {
        waiting = _untyped.Contains(made);
        if (waiting)
            return null;
        var outputs = ShapeOf(made)?.Overload.Outputs;
        if (outputs == null || outputs.Count == 0)
            return null;
        if (port == null)
            return outputs[0].Type.Name;
        foreach (var output in outputs)
        {
            if (output.Name == port)
                return output.Type.Name;
        }
        return null;
    }

    private Made Operator(LoomOperator op)
    {
        var made = _of[op];
        var shape = ShapeOf(made) ?? throw Fail(op, $"{made.Type}<{made.Signature}> is not a node this build has; write it as a call");
        if (op.Operands.Count > shape.Positional.Count)
            throw Fail(op, $"{made.Type}<{made.Signature}> takes {shape.Positional.Count} inputs");
        for (int i = 0; i < op.Operands.Count; i++)
            Argument(made, shape.Positional[i].Name, new LoomArgument { Value = op.Operands[i], Span = op.Operands[i].Span });
        return made;
    }

    private Made NodeOf(LoomExpression expression) => expression switch
    {
        LoomCall call => Arguments(call),
        LoomOperator op => Operator(op),
        _ => throw Fail(expression, "this names a node: a call or an operator"),
    };

    // every name a node carries, before any is read, so text may use a name above where it stands
    private void Names(LoomItem item)
    {
        switch (item)
        {
            case LoomLetItem let:
                Name(let.Name, _of[let.Value], let);
                break;
            case LoomEventItem on:
                Name(on.Alias, _of[on.Call], on);
                Names(on.Body);
                break;
            case LoomFunctionItem function:
                Names(function.Body);
                break;
            case LoomChainItem chain:
                if (chain.Label != null)
                {
                    var head = chain.Body.Statements.Count > 0 ? SiteOf(chain.Body.Statements[0]) : null;
                    if (head == null || !_of.TryGetValue(head, out var made))
                        throw Fail(chain, "a chain starts with a node");
                    Name(chain.Label, made, chain);
                }
                Names(chain.Body);
                break;
            case LoomRawItem raw:
                Name(raw.Alias, _of[raw], raw);
                break;
            case LoomTopItem top:
                Name(top.Alias, _of[top.Value], top);
                break;
        }
    }

    private void Names(LoomBlock block)
    {
        LoomSyntaxException.Room(block.Span);
        foreach (var statement in block.Statements)
        {
            if (statement is not LoomNodeStatement node)
                continue;
            if (node.Alias != null)
                Name(node.Alias, _of[SiteOf(node)!], node);
            foreach (var exit in node.Exits)
                Names(exit.Block);
            if (node.Main != null)
                Names(node.Main);
            if (node.Else != null)
                Names(node.Else);
            foreach (var step in node.Steps)
                Names(step);
        }
    }

    private static LoomSyntax? SiteOf(LoomStatement statement) => statement switch
    {
        LoomNodeStatement { Keyword: null } node => node.Call,
        LoomNodeStatement node => node,
        LoomAssignStatement assign => assign,
        LoomReturnStatement back => back,
        _ => null,
    };

    private LoomShape? ShapeOf(Made made)
    {
        if (!made.Resolved)
        {
            made.Resolved = true;
            made.Shape = made.Raw ? null : LoomShape.Resolve(_registry, made.Type, made.Signature, made.Version);
        }
        return made.Shape;
    }

    // layout lines pair with the nodes in text order when the types line up, after a hand edit by the longest run of
    // types in common. a node left without a line gets a fresh id and no position
    private void Place(List<string> unmatched)
    {
        var lines = _unit.Layout;
        var pairs = new int[_made.Count];
        Array.Fill(pairs, -1);
        bool same = lines.Count == _made.Count;
        for (int i = 0; same && i < lines.Count; i++)
            same = lines[i].Type == _made[i].Type;
        if (same)
        {
            for (int i = 0; i < pairs.Length; i++)
                pairs[i] = i;
        }
        else if (lines.Count > 0)
        {
            Match(lines, pairs);
        }

        var taken = new HashSet<string>(StringComparer.Ordinal);
        var used = new bool[lines.Count];
        for (int i = 0; i < _made.Count; i++)
        {
            if (pairs[i] < 0)
                continue;
            var line = lines[pairs[i]];
            if (!taken.Add(line.Id))
                throw Fail(line, $"node id '{line.Id}' is used twice");
            used[pairs[i]] = true;
            var made = _made[i];
            made.Id = line.Id;
            made.Position = line.Position ?? float3.Zero;
            made.Rotation = line.Rotation ?? floatQ.Identity;
        }
        for (int i = 0; i < lines.Count; i++)
        {
            if (!used[i])
            {
                unmatched.Add(lines[i].Id);
                taken.Add(lines[i].Id);
            }
        }
        int next = 1;
        foreach (var made in _made)
        {
            if (made.Id.Length > 0)
                continue;
            string id;
            do
                id = "t" + (next++).ToString(CultureInfo.InvariantCulture);
            while (!taken.Add(id));
            made.Id = id;
            Unplaced.Add(new LoomLayoutLine { Id = id, Type = made.Type, Span = made.At.Span });
        }
        foreach (var made in _made)
            _byId[made.Id] = made;
    }

    // longest common run of types, bounded so a huge pasted graph pairs in order instead of costing minutes
    private void Match(List<LoomLayoutLine> lines, int[] pairs)
    {
        int n = _made.Count, m = lines.Count;
        if ((long)(n + 1) * (m + 1) > _limits.MaxMatchCells)
        {
            int at = 0;
            for (int i = 0; i < n && at < m; i++)
            {
                int found = -1;
                for (int j = at; j < m && found < 0; j++)
                {
                    if (lines[j].Type == _made[i].Type)
                        found = j;
                }
                if (found >= 0)
                {
                    pairs[i] = found;
                    at = found + 1;
                }
            }
            return;
        }
        var length = new int[n + 1, m + 1];
        for (int i = n - 1; i >= 0; i--)
        {
            for (int j = m - 1; j >= 0; j--)
                length[i, j] = _made[i].Type == lines[j].Type ? length[i + 1, j + 1] + 1 : Math.Max(length[i + 1, j], length[i, j + 1]);
        }
        int a = 0, b = 0;
        while (a < n && b < m)
        {
            if (_made[a].Type == lines[b].Type)
            {
                pairs[a] = b;
                a++;
                b++;
            }
            else if (length[a + 1, b] >= length[a, b + 1])
                a++;
            else
                b++;
        }
    }

    // ---------------------------------------------------------------- values and wires

    private void Fill(LoomItem item)
    {
        switch (item)
        {
            case LoomDeclarationItem declaration:
                {
                    var made = _of[declaration];
                    if (declaration.Name != null)
                        made.Values["name"] = GraphValue.Of(declaration.Name);
                    if (declaration.Initial != null)
                    {
                        var value = ValueOf(declaration.Initial) ?? throw Fail(declaration.Initial, "a declaration starts from a value, not a wire");
                        made.Values[declaration.Kind == LoomDeclarationKind.Const ? "value" : "initial"] = value;
                    }
                    break;
                }
            case LoomLetItem let:
                NodeOf(let.Value);
                break;
            case LoomEventItem on:
                {
                    var made = Arguments(on.Call);
                    var shape = ShapeOf(made) ?? throw Fail(on.Call, $"'{made.Type}' is not an event this build knows; write it as a node");
                    if (shape.Exits.Count == 0)
                        throw Fail(on.Call, $"{made.Type} starts no flow");
                    Run(on.Body, new List<End> { new(made, null, shape.Exits[0]) }, headless: false, null);
                    break;
                }
            case LoomFunctionItem function:
                {
                    var made = _of[function];
                    if (function.Name != null)
                        made.Values["name"] = GraphValue.Of(function.Name);
                    var shape = ShapeOf(made) ?? throw Fail(function, "this Function's ports do not read on this build");
                    Run(function.Body, new List<End> { new(made, null, shape.Exits.Count > 0 ? shape.Exits[0] : "next") }, headless: false, function);
                    break;
                }
            case LoomChainItem chain:
                if (chain.Body.Statements.Count == 0)
                    throw Fail(chain, "a chain holds at least one statement");
                Run(chain.Body, new List<End>(), headless: true, null);
                break;
            case LoomRawItem raw:
                {
                    var made = _of[raw];
                    foreach (var argument in raw.Arguments)
                    {
                        if (argument.Name == null)
                            throw Fail(argument, "a node written out whole names every input");
                        Argument(made, argument.Name, argument);
                    }
                    foreach (var exit in raw.Exits)
                        _flow.Add(new Wire(new End(made, null, Port(exit.Exit, exit)), Target(exit.Target)));
                    break;
                }
            case LoomWireItem wire:
                {
                    var from = Target(wire.From);
                    var to = Target(wire.To);
                    (wire.IsFlow ? _flow : _data).Add(new Wire(from, to));
                    break;
                }
            case LoomTopItem top:
                NodeOf(top.Value);
                break;
        }
    }

    // values a call sets and wires it reads, the node itself made in Make
    private Made Arguments(LoomCall call)
    {
        var made = _of[call];
        if (made.Type is "CallFunction" or "EvaluateFunction" && FunctionNamed(call.Name) is { } function)
            made.Values["fn"] = GraphValue.Of(function.Node!.Id);
        Arguments(made, call.Arguments, call);
        return made;
    }

    private void Arguments(Made made, List<LoomArgument> arguments, LoomSyntax at)
    {
        int position = 0;
        foreach (var argument in arguments)
        {
            string port;
            if (argument.Name != null)
            {
                port = argument.Name;
            }
            else
            {
                var shape = ShapeOf(made) ?? throw Fail(argument, $"'{made.Type}' is not a node this build reads, so name its inputs");
                if (position >= shape.Positional.Count)
                    throw Fail(argument, $"{made.Type} takes {shape.Positional.Count} inputs by position");
                port = shape.Positional[position++].Name;
                if (argument.Value == null)
                    continue;
            }
            if (argument.Value == null)
                continue;
            Argument(made, port, argument);
        }
    }

    private void Argument(Made made, string port, LoomArgument argument)
    {
        if (!NodePort.IsValidName(port))
            throw Fail(argument, $"'{port}' cannot name an input");
        if (argument.Value == null)
            return;
        var value = ValueOf(argument.Value);
        if (value != null)
        {
            if (!made.Values.TryAdd(port, value))
                throw Fail(argument, $"'{port}' is given a value twice");
            return;
        }
        _data.Add(new Wire(Source(argument.Value), new End(made, null, port)));
    }

    // a literal, a ref or &name is a value set on the card, anything else is a wire
    private GraphValue? ValueOf(LoomExpression expression)
    {
        switch (expression)
        {
            case LoomLiteral literal:
                return literal.ToValue();
            case LoomPointer pointer:
                {
                    var symbol = Lookup(pointer.Name, pointer);
                    var node = symbol.Node ?? throw Fail(pointer, $"'{pointer.Name}' is not a node");
                    return GraphValue.Of(node.Id);
                }
            case LoomNameExpression { IsNodeId: false } name when Lookup(name.Name, name).Binding >= 0:
                return GraphValue.OfBinding(_symbols[name.Name].Binding);
        }
        return null;
    }

    private End Source(LoomExpression expression)
    {
        LoomSyntaxException.Room(expression.Span);
        switch (expression)
        {
            case LoomCall call:
                {
                    var made = Arguments(call);
                    return new End(made, null, FirstOutput(made, call));
                }
            case LoomOperator op:
                {
                    var made = Operator(op);
                    return new End(made, null, FirstOutput(made, op));
                }
            case LoomMemberExpression member:
                switch (member.Target)
                {
                    case LoomCall call:
                        return new End(Arguments(call), null, Port(member.Port, member));
                    case LoomOperator op:
                        return new End(Operator(op), null, Port(member.Port, member));
                    case LoomNameExpression { IsNodeId: true } id:
                        if (!GraphNode.IsValidId(id.Name))
                            throw Fail(id, $"'{id.Name}' is not a node id");
                        return _byId.TryGetValue(id.Name, out var byId) ? new End(byId, null, Port(member.Port, member))
                            : new End(null, id.Name, Port(member.Port, member));
                    case LoomNameExpression name:
                        return new End(NodeOf(name.Name, name), null, Port(member.Port, member));
                }
                throw Fail(member, "only a node's output can be read with '.'");
            case LoomNameExpression { IsNodeId: true } bare:
                throw Fail(bare, $"@{bare.Name} needs the output it reads, @{bare.Name}.port");
            case LoomNameExpression name:
                {
                    var node = NodeOf(name.Name, name);
                    return new End(node, null, FirstOutput(node, name));
                }
        }
        throw Fail(expression, "this cannot feed an input");
    }

    private Made NodeOf(string name, LoomSyntax at)
    {
        var symbol = Lookup(name, at);
        return symbol.Node ?? throw Fail(at, $"'{name}' is a binding, not a node");
    }

    private string FirstOutput(Made made, LoomSyntax at)
    {
        var shape = ShapeOf(made);
        if (shape == null || shape.Overload.Outputs.Count == 0)
            throw Fail(at, $"say which output of {made.Type} this reads, with .port");
        return shape.Overload.Outputs[0].Name;
    }

    private End Target(LoomTarget target)
    {
        if (target.IsNodeId)
        {
            if (!GraphNode.IsValidId(target.Name))
                throw Fail(target, $"'{target.Name}' is not a node id");
            return _byId.TryGetValue(target.Name, out var byId) ? new End(byId, null, Port(target.Port!, target))
                : new End(null, target.Name, Port(target.Port!, target));
        }
        var node = NodeOf(target.Name, target);
        if (target.Port != null)
            return new End(node, null, Port(target.Port, target));
        var entry = ShapeOf(node)?.Entry ?? throw Fail(target, $"say which input of {node.Type} flow goes into, {target.Name}.port");
        return new End(node, null, entry);
    }

    // ---------------------------------------------------------------- flow

    // open = the exits flow leaves by and the next statement takes. headless: the first statement is a chain's head
    private List<End> Run(LoomBlock block, List<End> open, bool headless, LoomFunctionItem? function)
    {
        LoomSyntaxException.Room(block.Span);
        bool first = true;
        foreach (var statement in block.Statements)
        {
            if (!(first && headless) && open.Count == 0)
                throw Fail(statement, "no flow reaches this statement; start a chain or use goto");
            first = false;
            switch (statement)
            {
                case LoomNodeStatement node:
                    open = Node(node, open, function);
                    break;
                case LoomAssignStatement assign:
                    {
                        var made = _of[assign];
                        var variable = _symbols[assign.Name];
                        made.Values["var"] = GraphValue.Of(variable.Node!.Id);
                        if (assign.Value != null)
                        {
                            var port = assign.Kind == LoomAssignKind.Write ? "value" : "by";
                            Argument(made, port, new LoomArgument { Value = assign.Value, Span = assign.Value.Span });
                        }
                        open = Step(made, open, statement);
                        break;
                    }
                case LoomGotoStatement jump:
                    {
                        var to = Target(jump.Target);
                        foreach (var end in open)
                            _flow.Add(new Wire(end, to));
                        open = new List<End>();
                        break;
                    }
                case LoomReturnStatement back:
                    {
                        var made = _of[back];
                        var symbol = _symbols[function!.Alias ?? function.Name!];
                        made.Values["fn"] = GraphValue.Of(symbol.Node!.Id);
                        Arguments(made, back.Arguments, back);
                        Enter(made, open, back);
                        open = new List<End>();
                        break;
                    }
            }
        }
        return open;
    }

    private void Enter(Made made, List<End> open, LoomSyntax at)
    {
        if (open.Count == 0)
            return;
        var entry = ShapeOf(made)?.Entry ?? throw Fail(at, $"{made.Type} takes no flow in");
        foreach (var end in open)
            _flow.Add(new Wire(end, new End(made, null, entry)));
    }

    private List<End> Step(Made made, List<End> open, LoomSyntax at)
    {
        Enter(made, open, at);
        var next = ShapeOf(made)?.Continuation;
        return next == null ? new List<End>() : new List<End> { new(made, null, next) };
    }

    private List<End> Node(LoomNodeStatement node, List<End> open, LoomFunctionItem? function)
    {
        if (node.Keyword == null)
        {
            var made = Arguments(node.Call!);
            Enter(made, open, node);
            var shape = ShapeOf(made);
            foreach (var exit in node.Exits)
            {
                if (shape != null && exit.Exit == shape.Continuation)
                    throw Fail(exit, $"{exit.Exit} is where the next statement goes, not a block");
                Run(exit.Block, new List<End> { new(made, null, Port(exit.Exit, exit)) }, headless: false, function);
            }
            var next = shape?.Continuation;
            return next == null ? new List<End>() : new List<End> { new(made, null, next) };
        }

        var keyed = _of[node];
        if (node.Call != null)
            Arguments(keyed, node.Call.Arguments, node);
        var form = ShapeOf(keyed);
        if (form == null || !form.FitsKeyword(node.Keyword))
            throw Fail(node, $"{keyed.Type} does not read as {node.Keyword} on this build; write it as a call");
        Enter(keyed, open, node);
        switch (node.Keyword)
        {
            case "if":
                {
                    var ends = Run(node.Main!, new List<End> { new(keyed, null, "true") }, headless: false, function);
                    var others = node.Else != null
                        ? Run(node.Else, new List<End> { new(keyed, null, "false") }, headless: false, function)
                        : new List<End> { new(keyed, null, "false") };
                    ends.AddRange(others);
                    return ends;
                }
            case "sequence":
            case "waiting":
                if (node.Steps.Count != form.Exits.Count)
                    throw Fail(node, $"this {node.Keyword} has {form.Exits.Count} steps by its signature, the text gives {node.Steps.Count}");
                for (int i = 0; i < node.Steps.Count; i++)
                    Run(node.Steps[i], new List<End> { new(keyed, null, form.Exits[i]) }, headless: false, function);
                return new List<End>();
            case "pulse":
                return new List<End> { new(keyed, null, "next") };
            default:
                Run(node.Main!, new List<End> { new(keyed, null, "body") }, headless: false, function);
                return new List<End> { new(keyed, null, "completed") };
        }
    }

    // ---------------------------------------------------------------- the document

    private ScriptGraph Assemble()
    {
        var graph = new ScriptGraph { Header = _unit.Header, Footer = _footer };
        graph.Bindings.AddRange(_bindings);

        // derived order is by id, the order a world's nodes build in. #order puts back any other
        var sorted = _made.OrderBy(m => m.Id, StringComparer.Ordinal).ToList();
        var nodes = Permute(sorted, _unit.NodeOrder, "nodes");
        foreach (var made in nodes)
        {
            var node = new GraphNode(made.Id, made.Type)
            {
                Version = made.Version,
                Signature = made.Signature,
                Position = made.Position,
                Rotation = made.Rotation,
                Note = made.Note,
                EndNote = made.EndNote,
                Name = made.Name,
            };
            foreach (var (key, value) in made.Values)
                node.Values[key] = value;
            graph.Nodes.Add(node);
        }

        graph.Data.AddRange(Permute(Grouped(_data, sorted, w => w.To), _unit.DataOrder, "data"));
        graph.Flow.AddRange(Permute(Grouped(_flow, sorted, w => w.From), _unit.FlowOrder, "flow"));

        // the same read back a pack does, whatever slipped past the checks above stops here
        try
        {
            ScriptGraph.Parse(graph.ToUtf8Json());
        }
        catch (Exception ex) when (ex is GraphFormatException or ArgumentException or InvalidOperationException)
        {
            throw new LoomSyntaxException(_unit.Span, "the text makes a graph that does not read back: " + ex.Message);
        }
        return graph;
    }

    // wires under the node that owns them, in id order, each node's own in text order. ones owned by no node last
    private static List<GraphWire> Grouped(List<Wire> wires, List<Made> sorted, Func<Wire, End> owner)
    {
        var byNode = new Dictionary<Made, List<Wire>>(ReferenceEqualityComparer.Instance);
        var loose = new List<Wire>();
        foreach (var wire in wires)
        {
            var end = owner(wire);
            if (end.Node == null)
            {
                loose.Add(wire);
                continue;
            }
            if (!byNode.TryGetValue(end.Node, out var list))
                byNode[end.Node] = list = new List<Wire>();
            list.Add(wire);
        }
        var result = new List<GraphWire>(wires.Count);
        foreach (var made in sorted)
        {
            if (byNode.TryGetValue(made, out var list))
            {
                foreach (var wire in list)
                    result.Add(new GraphWire(wire.From.Id, wire.From.Port, wire.To.Id, wire.To.Port));
            }
        }
        foreach (var wire in loose)
            result.Add(new GraphWire(wire.From.Id, wire.From.Port, wire.To.Id, wire.To.Port));
        return result;
    }

    private List<T> Permute<T>(List<T> derived, int[]? order, string what)
    {
        if (order == null)
            return derived;
        if (order.Length != derived.Count)
            throw new LoomSyntaxException(_unit.Span, $"#order {what} lists {order.Length}, the text makes {derived.Count}");
        var seen = new bool[derived.Count];
        var result = new List<T>(derived.Count);
        foreach (int at in order)
        {
            if (at < 0 || at >= derived.Count || seen[at])
                throw new LoomSyntaxException(_unit.Span, $"#order {what} is not a reordering of 0 to {derived.Count - 1}");
            seen[at] = true;
            result.Add(derived[at]);
        }
        return result;
    }
}
