// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using Lumora.Script.LoomSharp;

namespace Lumora.Core.Assets.Interop.Scripts;

public sealed partial class PackageScriptLowerer
{
    // ---------------------------------------------------------------- text formats

    // a format written out, or held in a field nothing writes, is cut where its holes are and each hole filled with
    // its value as text, {0:F2} to that many places. one worked out as it runs has each {n} swapped in turn
    private Val FormatText(List<PackageScriptArgument> arguments, Context c, int line)
    {
        _report.Calls++;
        _report.CallsReal++;
        var format = Expression(arguments[0].Value, c, PackageScriptType.String);
        var values = arguments.Skip(1).Select(a => Expression(a.Value, c, null)).ToList();
        if (format.Expr is LoomLiteral { Kind: LoomLiteralKind.String } written && Holes(written.Text ?? string.Empty, values.Count) is { } pieces)
        {
            var parts = new List<LoomExpression>();
            foreach (var (text, index, spec) in pieces)
                parts.Add(index < 0 ? Lit(text) : ToText(values[index], spec, c, line));
            return new Val(parts.Count == 0 ? Lit(string.Empty) : Concat(parts), PackageScriptType.String);
        }
        LoomExpression result = Convert(format, PackageScriptType.String, c, line).Expr ?? Lit(string.Empty);
        for (int i = 0; i < values.Count; i++)
        {
            var hole = "{" + i.ToString(CultureInfo.InvariantCulture) + "}";
            result = Node("Replace", "string,string,string", ("text", result), ("find", Lit(hole)), ("with", ToText(values[i], null, c, line)));
        }
        result = Node("Replace", "string,string,string", ("text", result), ("find", Lit("{{")), ("with", Lit("{")));
        result = Node("Replace", "string,string,string", ("text", result), ("find", Lit("}}")), ("with", Lit("}")));
        return new Val(result, PackageScriptType.String);
    }

    // the pieces of a format: plain text (index -1) and holes with the format after their colon. null when it does
    // not read, or names a value it was not given
    private static List<(string Text, int Index, string? Spec)>? Holes(string format, int count)
    {
        var pieces = new List<(string, int, string?)>();
        var plain = new StringBuilder();
        for (int i = 0; i < format.Length; i++)
        {
            char ch = format[i];
            if ((ch == '{' || ch == '}') && i + 1 < format.Length && format[i + 1] == ch)
            {
                plain.Append(ch);
                i++;
                continue;
            }
            if (ch == '}')
                return null;
            if (ch != '{')
            {
                plain.Append(ch);
                continue;
            }
            int close = format.IndexOf('}', i + 1);
            if (close < 0)
                return null;
            var inside = format[(i + 1)..close];
            string? spec = null;
            int colon = inside.IndexOf(':');
            if (colon >= 0)
            {
                spec = inside[(colon + 1)..];
                inside = inside[..colon];
            }
            // an alignment is left out, the value is written as it is
            int comma = inside.IndexOf(',');
            if (comma >= 0)
                inside = inside[..comma];
            if (!int.TryParse(inside.Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out int index) || index >= count)
                return null;
            if (plain.Length > 0)
            {
                pieces.Add((plain.ToString(), -1, null));
                plain.Clear();
            }
            pieces.Add((string.Empty, index, spec));
            i = close;
        }
        if (plain.Length > 0)
            pieces.Add((plain.ToString(), -1, null));
        return pieces;
    }

    // ---------------------------------------------------------------- engine components by type

    // GetComponentInChildren, InParent and GetComponentsInChildren asked for an engine type the import builds a
    // component for: the object holding one, found by that component, the object itself first. GetComponent stays
    // the object, as the table has it
    private Val? EngineLookup(Val target, string name, List<PackageScriptArgument> arguments, List<PackageScriptTypeName> typeArguments, Context c, int line)
    {
        if (name is "GetComponent" or "GetComponents")
            return null;
        PackageScriptType? wanted = null;
        if (typeArguments.Count == 1)
            wanted = ResolveType(typeArguments[0], Owner(c));
        else if (arguments.Count >= 1 && arguments[0].Value.Kind == PackageScriptExpressionKind.TypeOf)
            wanted = ResolveType(arguments[0].Value.Type!, Owner(c));
        if (wanted?.Kind != PackageScriptTypeKind.Api || IsBehaviourType(wanted) || wanted.Api!.ComponentHere is not { } component)
            return null;
        var holder = ObjectOf(target);
        if (holder == null)
            return null;
        _report.Calls++;
        _report.CallsReal++;
        LoomExpression Has(LoomExpression slot) => Node("Not", "bool", ("value", Port(Node("IsNull", "component", ("value", Node("FindComponent", "slot,string,bool",
            ("slot", slot), ("type", Lit(component))))), "null")));
        switch (name)
        {
            case "GetComponentInChildren":
                return new Val(Port(Node("ComponentSlot", "component", ("component", Node("FindComponent", "slot,string,bool", ("slot", holder), ("type", Lit(component)),
                    ("children", Lit(true))))), "slot"), wanted);
            case "GetComponentInParent":
                {
                    var slotType = PackageScriptType.OfApi(_api.Find("UnityEngine.Transform")!);
                    var at = c.Declare("lookup_at", slotType, line);
                    c.Emit(Write(at.Alias!, holder));
                    var atName = new LoomNameExpression { Name = at.Alias! };
                    var test = Node("And", "bool,bool", ("a", Node("Not", "bool", ("value", Port(Node("IsNull", "slot", ("value", atName)), "null")))),
                        ("b", Node("Not", "bool", ("value", Has(atName)))));
                    var loop = new LoomNodeStatement { Keyword = "while", Call = KeywordCall("while", ("condition", test)), Main = new LoomBlock() };
                    loop.Main.Statements.Add(Write(at.Alias!, Node("ParentSlot", "slot", ("slot", atName))));
                    c.Emit(loop);
                    return new Val(atName, wanted);
                }
            case "GetComponentsInChildren":
                {
                    var found = Hoist(Node("NewList", "slot"), "list", c, "lookup_found");
                    var todo = Hoist(Node("NewList", "slot"), "list", c, "lookup_todo");
                    var index = c.Declare("lookup_index", PackageScriptType.Int, line);
                    var indexName = new LoomNameExpression { Name = index.Alias! };
                    c.Emit(new LoomNodeStatement { Call = Node("ListAdd", "slot", ("list", todo), ("item", holder)) });
                    c.Emit(Write(index.Alias!, Lit(0)));
                    var loop = new LoomNodeStatement
                    {
                        Keyword = "while",
                        Call = KeywordCall("while", ("condition", Node("LessThan", "int,int", ("a", indexName), ("b", Node("ListCount", "slot", ("list", todo)))))),
                        Main = new LoomBlock(),
                    };
                    var at = Node("ListGetAt", "slot", ("list", todo), ("index", indexName));
                    loop.Main.Statements.Add(new LoomNodeStatement
                    {
                        Keyword = "if",
                        Call = KeywordCall("if", ("condition", Has(at))),
                        Main = Block(new LoomNodeStatement { Call = Node("ListAdd", "slot", ("list", found), ("item", at)) }),
                    });
                    var alias = Temp("child");
                    var each = new LoomNodeStatement { Keyword = "foreach", Call = KeywordCall("foreach", ("list", Node("ListChildren", "slot", ("slot", at)))), Alias = alias, Main = new LoomBlock() };
                    each.Call.Signature = "slot";
                    each.Main.Statements.Add(new LoomNodeStatement { Call = Node("ListAdd", "slot", ("list", todo), ("item", Port(new LoomNameExpression { Name = alias }, "item"))) });
                    loop.Main.Statements.Add(each);
                    loop.Main.Statements.Add(new LoomAssignStatement { Name = index.Alias!, Kind = LoomAssignKind.Increment });
                    c.Emit(loop);
                    return new Val(found, PackageScriptType.ArrayOf(wanted));
                }
        }
        _report.Calls--;
        _report.CallsReal--;
        return null;
    }
}
