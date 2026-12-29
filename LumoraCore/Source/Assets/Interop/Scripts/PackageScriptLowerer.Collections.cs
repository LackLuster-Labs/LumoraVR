// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Lumora.Script.LoomSharp;

namespace Lumora.Core.Assets.Interop.Scripts;

// infer a collection element type from inserted values - xlinka
public sealed partial class PackageScriptLowerer
{
    private static bool IsDataList(PackageScriptType type) => type.Api?.Name == "VRC.SDK3.Data.DataList";

    private static bool IsDataDictionary(PackageScriptType type) => type.Api?.Name == "VRC.SDK3.Data.DataDictionary";

    // a local declared as one of the loose collections, typed by what the method puts in it
    private PackageScriptType? DataCollection(string name, PackageScriptType declared, Context c)
    {
        if (!IsDataList(declared) && !IsDataDictionary(declared))
            return null;
        var body = c.Function?.Member is { } member ? (member.Body ?? member.Getter ?? member.Setter) : null;
        return body == null ? null : Collected(name, declared, new[] { body }, c);
    }

    // a field of one of them, typed by what any method of the class puts in it
    private PackageScriptType? FieldCollection(string name, PackageScriptType declared)
    {
        if (!IsDataList(declared) && !IsDataDictionary(declared))
            return null;
        var bodies = _class.AllMethods().Select(m => m.Body ?? m.Getter ?? m.Setter).Where(b => b != null).Select(b => b!).ToList();
        var scratch = new Context(this, null, new LoomBlock());
        scratch.Push();
        return Collected(name, declared, bodies, scratch);
    }

    private PackageScriptType? Collected(string name, PackageScriptType declared, IEnumerable<PackageScriptStatement> bodies, Context c)
    {
        PackageScriptType? key = null, value = null;
        foreach (var body in bodies)
        {
            foreach (var root in PackageScriptWalk.Expressions(body))
            {
                foreach (var e in Walk(root))
                {
                    if (e.Kind != PackageScriptExpressionKind.Invoke || e.Target is not { Kind: PackageScriptExpressionKind.Member } callee
                        || callee.Target is not { Kind: PackageScriptExpressionKind.Name } holder || holder.Text != name)
                        continue;
                    var given = e.Arguments.Select(a => a.Value).ToList();
                    if (IsDataList(declared))
                    {
                        var item = callee.Text switch
                        {
                            "Add" or "Contains" or "IndexOf" or "Remove" when given.Count >= 1 => given[0],
                            "Insert" or "SetValue" when given.Count >= 2 => given[1],
                            _ => null,
                        };
                        if (item != null)
                            value ??= Guess(item, body, c);
                    }
                    else if (callee.Text is "Add" or "SetValue" && given.Count >= 2)
                    {
                        key ??= Guess(given[0], body, c);
                        value ??= Guess(given[1], body, c);
                    }
                    else if (callee.Text is "ContainsKey" or "Remove" or "TryGetValue" && given.Count >= 1)
                    {
                        key ??= Guess(given[0], body, c);
                    }
                }
            }
        }
        // one that is never filled here, or filled with something of no one kind, stays a type with no Loom form
        if (IsDataList(declared))
            return value?.Loom != null && value.Kind != PackageScriptTypeKind.Array ? PackageScriptType.ArrayOf(value) : PackageScriptType.Unknown;
        if (key?.Loom == null || value?.Loom == null || key.Kind == PackageScriptTypeKind.Array || value.Kind == PackageScriptTypeKind.Array)
            return PackageScriptType.Unknown;
        return PackageScriptType.DictionaryOf(key, value);
    }

    private static IEnumerable<PackageScriptExpression> Walk(PackageScriptExpression root)
    {
        var stack = new Stack<PackageScriptExpression>();
        stack.Push(root);
        while (stack.Count > 0)
        {
            var e = stack.Pop();
            yield return e;
            foreach (var child in PackageScriptWalk.Children(e))
                stack.Push(child);
        }
    }

    // the type of a value by its shape alone, before anything around it is lowered: a literal, a parse, a text, a split
    // and its parts, a local by what it was declared or set from, a field
    private PackageScriptType? Guess(PackageScriptExpression e, PackageScriptStatement body, Context c, int depth = 0)
    {
        if (depth > 8)
            return null;
        switch (e.Kind)
        {
            case PackageScriptExpressionKind.Literal:
                return e.LiteralKind switch
                {
                    PackageScriptTokenKind.String or PackageScriptTokenKind.Char => PackageScriptType.String,
                    PackageScriptTokenKind.Integer => PackageScriptType.Int,
                    PackageScriptTokenKind.Real => e.Text.EndsWith("f", StringComparison.OrdinalIgnoreCase) ? PackageScriptType.Float : PackageScriptType.Double,
                    _ => e.Text is "true" or "false" ? PackageScriptType.Bool : null,
                };
            case PackageScriptExpressionKind.Interpolated:
                return PackageScriptType.String;
            case PackageScriptExpressionKind.Cast:
                return ResolveType(e.Type!, Owner(c));
            case PackageScriptExpressionKind.Binary when e.Text == "+":
                {
                    var a = Guess(e.Left!, body, c, depth + 1);
                    var b = Guess(e.Right!, body, c, depth + 1);
                    return a?.Kind == PackageScriptTypeKind.String || b?.Kind == PackageScriptTypeKind.String ? PackageScriptType.String : a ?? b;
                }
            case PackageScriptExpressionKind.Invoke when e.Target is { Kind: PackageScriptExpressionKind.Member } callee:
                switch (callee.Text)
                {
                    case "ToString" or "Trim" or "Substring" or "Replace" or "ToUpper" or "ToLower":
                        return PackageScriptType.String;
                    case "Split":
                        return PackageScriptType.ArrayOf(PackageScriptType.String);
                    case "Parse":
                        return callee.Target is { } parsed ? PrimitiveNamed(parsed.Text) : null;
                }
                return null;
            case PackageScriptExpressionKind.Index:
                return Guess(e.Target!, body, c, depth + 1) is { Kind: PackageScriptTypeKind.Array } array ? array.Element : null;
            case PackageScriptExpressionKind.Name:
                {
                    if (c.Lookup(e.Text) is { } known && known.Type.Kind != PackageScriptTypeKind.Unknown)
                        return known.Type;
                    foreach (var statement in Every(body))
                    {
                        if (statement.Kind != PackageScriptStatementKind.Local)
                            continue;
                        foreach (var (name, value) in statement.Declarations)
                        {
                            if (name != e.Text)
                                continue;
                            if (statement.Type!.Name != "var")
                                return ResolveType(statement.Type, Owner(c));
                            return value != null ? Guess(value, body, c, depth + 1) : null;
                        }
                        if (statement.Kind == PackageScriptStatementKind.Foreach && statement.Name == e.Text)
                            return null;
                    }
                    foreach (var statement in Every(body))
                    {
                        if (statement.Kind == PackageScriptStatementKind.Foreach && statement.Name == e.Text && statement.Expression != null)
                            return statement.Type?.Name is { } typed && typed != "var" ? ResolveType(statement.Type, Owner(c))
                                : Guess(statement.Expression, body, c, depth + 1) is { Kind: PackageScriptTypeKind.Array } each ? each.Element : null;
                    }
                    if (_fields.TryGetValue(e.Text, out var field))
                        return field.Type;
                    return _class.Field(e.Text) is { } member ? ResolveType(member.Type, member.Owner) : null;
                }
        }
        return null;
    }

    // every statement under root, nested ones too
    private static IEnumerable<PackageScriptStatement> Every(PackageScriptStatement root)
    {
        var stack = new Stack<PackageScriptStatement>();
        stack.Push(root);
        while (stack.Count > 0)
        {
            var s = stack.Pop();
            yield return s;
            foreach (var child in PackageScriptWalk.Statements(s))
                stack.Push(child);
        }
    }

    private static PackageScriptType? PrimitiveNamed(string name) => name switch
    {
        "float" or "Single" => PackageScriptType.Float,
        "int" or "Int32" => PackageScriptType.Int,
        "double" or "Double" => PackageScriptType.Double,
        "long" or "Int64" => PackageScriptType.Long,
        "bool" or "Boolean" => PackageScriptType.Bool,
        _ => null,
    };

    // a new one of the collection a local was typed as
    private Val NewCollection(PackageScriptType type, Context c)
    {
        _report.Calls++;
        _report.CallsReal++;
        if (type.Kind == PackageScriptTypeKind.Dictionary)
            return new Val(Hoist(Node("NewDictionary", type.Key!.Loom + "," + type.Element!.Loom), "dictionary", c, "dictionary"), type);
        return new Val(Hoist((LoomCall)NewList(type.Element!), "list", c, "list"), type);
    }

    // the loose list's methods on the list it became
    private Val? ListCall(Val list, string name, List<PackageScriptArgument> arguments, Context c, int line, bool wantValue)
    {
        var element = list.Type.Element!;
        var loom = element.Loom!;
        Val Arg(int i, PackageScriptType type) => Convert(Expression(arguments[i].Value, c, type), type, c, line);
        LoomExpression Step(LoomCall call, string? port)
        {
            if (port == null || !wantValue)
            {
                c.Emit(new LoomNodeStatement { Call = call });
                return Lit(false);
            }
            return Hoist(call, port, c, call.Name);
        }
        _report.Calls++;
        _report.CallsReal++;
        switch (name)
        {
            case "Add" when arguments.Count == 1:
                Step(Node("ListAdd", loom, ("list", list.Expr), ("item", Arg(0, element).Expr)), null);
                return new Val(null, PackageScriptType.Void);
            case "Insert" when arguments.Count == 2:
                Step(Node("ListInsertAt", loom, ("list", list.Expr), ("index", Arg(0, PackageScriptType.Int).Expr), ("item", Arg(1, element).Expr)), null);
                return new Val(null, PackageScriptType.Void);
            case "RemoveAt" when arguments.Count == 1:
                return new Val(Step(Node("ListRemoveAt", loom, ("list", list.Expr), ("index", Arg(0, PackageScriptType.Int).Expr)), "removed"), PackageScriptType.Bool);
            case "Remove" when arguments.Count == 1:
                return new Val(Step(Node("ListRemove", loom, ("list", list.Expr), ("item", Arg(0, element).Expr)), "removed"), PackageScriptType.Bool);
            case "Clear" when arguments.Count == 0:
                Step(Node("ListClear", loom, ("list", list.Expr)), null);
                return new Val(null, PackageScriptType.Void);
            case "Sort" when arguments.Count == 0:
                Step(Node("ListSort", loom, ("list", list.Expr)), null);
                return new Val(null, PackageScriptType.Void);
            case "IndexOf" when arguments.Count == 1:
                return new Val(Port(Node("ListIndexOf", loom, ("list", list.Expr), ("item", Arg(0, element).Expr)), "index"), PackageScriptType.Int);
            case "Contains" when arguments.Count == 1:
                return new Val(Port(Node("ListContains", loom, ("list", list.Expr), ("item", Arg(0, element).Expr)), "found"), PackageScriptType.Bool);
            case "TryGetValue" when arguments.Count == 2 && arguments[1].Modifier == "out":
                {
                    var index = Share(Arg(0, PackageScriptType.Int).Expr ?? Lit(0), "index");
                    var inside = Node("And", "bool,bool", ("a", Node("GreaterOrEqual", "int,int", ("a", index), ("b", Lit(0)))),
                        ("b", Node("LessThan", "int,int", ("a", index), ("b", Node("ListCount", loom, ("list", list.Expr))))));
                    OutTo(arguments[1].Value, new Val(Port(Node("ListGetAt", loom, ("list", list.Expr), ("index", index)), "item"), element), element, c, line);
                    return new Val(inside, PackageScriptType.Bool);
                }
        }
        _report.Calls--;
        _report.CallsReal--;
        return null;
    }

    // the loose dictionary's methods on the dictionary it became
    private Val? DictionaryCall(Val dictionary, string name, List<PackageScriptArgument> arguments, Context c, int line, bool wantValue)
    {
        var key = dictionary.Type.Key!;
        var value = dictionary.Type.Element!;
        var sig = key.Loom + "," + value.Loom;
        Val Arg(int i, PackageScriptType type) => Convert(Expression(arguments[i].Value, c, type), type, c, line);
        _report.Calls++;
        _report.CallsReal++;
        switch (name)
        {
            // a key already there is written over, where the package's own would stop the script
            case "Add" or "SetValue" when arguments.Count == 2:
                c.Emit(new LoomNodeStatement { Call = Node("DictSetKey", sig, ("dictionary", dictionary.Expr), ("key", Arg(0, key).Expr), ("value", Arg(1, value).Expr)) });
                return new Val(null, PackageScriptType.Void);
            case "Remove" when arguments.Count == 1:
                {
                    var call = Node("DictRemoveKey", sig, ("dictionary", dictionary.Expr), ("key", Arg(0, key).Expr));
                    if (!wantValue)
                    {
                        c.Emit(new LoomNodeStatement { Call = call });
                        return new Val(null, PackageScriptType.Void);
                    }
                    return new Val(Hoist(call, "removed", c, "removed"), PackageScriptType.Bool);
                }
            case "Clear" when arguments.Count == 0:
                c.Emit(new LoomNodeStatement { Call = Node("DictClear", sig, ("dictionary", dictionary.Expr)) });
                return new Val(null, PackageScriptType.Void);
            case "ContainsKey" when arguments.Count == 1:
                return new Val(Port(Node("DictContainsKey", sig, ("dictionary", dictionary.Expr), ("key", Arg(0, key).Expr)), "found"), PackageScriptType.Bool);
            case "TryGetValue" when arguments.Count == 2 && arguments[1].Modifier == "out":
                {
                    var read = Share(Node("DictGetKey", sig, ("dictionary", dictionary.Expr), ("key", Arg(0, key).Expr)), "entry");
                    OutTo(arguments[1].Value, new Val(Port(read, "value"), value), value, c, line);
                    return new Val(Port(read, "found"), PackageScriptType.Bool);
                }
            case "GetKeys" when arguments.Count == 0:
                return new Val(Port(Node("DictKeys", sig, ("dictionary", dictionary.Expr)), "keys"), PackageScriptType.ArrayOf(key));
            case "GetValues" when arguments.Count == 0:
                return new Val(Port(Node("DictValues", sig, ("dictionary", dictionary.Expr)), "values"), PackageScriptType.ArrayOf(value));
        }
        _report.Calls--;
        _report.CallsReal--;
        return null;
    }

    // an out argument: a token declared here takes the value's own type
    private void OutTo(PackageScriptExpression target, Val value, PackageScriptType type, Context c, int line)
    {
        if (target.Kind == PackageScriptExpressionKind.Declaration)
        {
            var declared = target.Type!.Name is "var" or "DataToken" || target.Type.Last == "DataToken" ? type : ResolveType(target.Type, Owner(c));
            DeclareLocal(target.Text, declared, line, c);
            target = new PackageScriptExpression { Kind = PackageScriptExpressionKind.Name, Text = target.Text, Line = line };
        }
        Store(target, value, c, line);
    }

    private Val DictionaryGet(Val dictionary, Val key, Context c, int line)
    {
        var sig = dictionary.Type.Key!.Loom + "," + dictionary.Type.Element!.Loom;
        _report.Calls++;
        _report.CallsReal++;
        return new Val(Port(Node("DictGetKey", sig, ("dictionary", dictionary.Expr), ("key", Convert(key, dictionary.Type.Key, c, line).Expr)), "value"), dictionary.Type.Element);
    }
}
