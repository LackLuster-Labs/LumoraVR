// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using System.Linq;
using Lumora.Script.LoomSharp;

namespace Lumora.Core.Assets.Interop.Scripts;

public sealed partial class PackageScriptLowerer
{
    // ---------------------------------------------------------------- writes

    private void Assign(PackageScriptExpression e, Context c)
    {
        var target = e.Left!;
        var op = e.Text;
        var type = TargetType(target, c);
        if (op == "=")
        {
            var value = Expression(e.Right!, c, type);
            Store(target, value, c, e.Line);
            return;
        }
        var binary = op[..^1];
        if (binary == "??")
            throw Fail(e.Line, "??= is not converted");
        var rhs = Expression(e.Right!, c, type != null && type.IsNumeric ? type : null);
        // x += n on a number variable is one Increment Value
        if (binary is "+" or "-" && VariableAlias(target, c) is { } alias && type != null
            && type.Kind is PackageScriptTypeKind.Int or PackageScriptTypeKind.Float or PackageScriptTypeKind.Double or PackageScriptTypeKind.Long)
        {
            var by = Convert(rhs, type, c, e.Line);
            c.Emit(new LoomAssignStatement { Name = alias, Kind = binary == "+" ? LoomAssignKind.Add : LoomAssignKind.Subtract, Value = by.Expr });
            return;
        }
        var current = Expression(target, c, type);
        var result = BinaryValues(binary, current, rhs, c, e.Line);
        Store(target, result, c, e.Line);
    }

    // the type a write lands as, so the value is lowered to it
    private PackageScriptType? TargetType(PackageScriptExpression target, Context c)
    {
        switch (target.Kind)
        {
            case PackageScriptExpressionKind.Name:
                if (c.Lookup(target.Text) is { } local)
                    return local.Type;
                if (_fields.TryGetValue(target.Text, out var field))
                    return field.Type;
                if (_class.Property(target.Text) is { } property)
                    return ResolveType(property.Type, property.Owner);
                return null;
            case PackageScriptExpressionKind.Member when target.Target?.Kind is PackageScriptExpressionKind.This or PackageScriptExpressionKind.Base:
                return _fields.TryGetValue(target.Text, out var own) ? own.Type : null;
        }
        return TypeOnly(target, c);
    }

    // a Stored or Local Value a write can go to straight
    private string? VariableAlias(PackageScriptExpression target, Context c)
    {
        string? name = target.Kind switch
        {
            PackageScriptExpressionKind.Name => target.Text,
            PackageScriptExpressionKind.Member when target.Target?.Kind is PackageScriptExpressionKind.This or PackageScriptExpressionKind.Base => target.Text,
            _ => null,
        };
        if (name == null)
            return null;
        if (target.Kind == PackageScriptExpressionKind.Name && c.Lookup(name) is { } local)
            return local.Alias;
        if (_fields.TryGetValue(name, out var field))
            return field.Stored;
        return null;
    }

    private void Store(PackageScriptExpression target, Val value, Context c, int line)
    {
        switch (target.Kind)
        {
            case PackageScriptExpressionKind.Name:
                {
                    if (c.Lookup(target.Text) is { } local)
                    {
                        if (local.Parts != null)
                        {
                            Store(local, value, c, line);
                            return;
                        }
                        if (local.Alias == null)
                        {
                            // a name that reads a placeholder, written: the write has nothing to land in
                            if (local.Type.Kind == PackageScriptTypeKind.Unknown)
                            {
                                Unknowable("Write " + target.Text, new List<(string, LoomExpression?)> { ("value", value.Expr) }, c);
                                return;
                            }
                            throw Fail(line, $"'{target.Text}' cannot be written here");
                        }
                        Store(local, Convert(value, local.Type, c, line), c, line);
                        return;
                    }
                    StoreMember(target.Text, value, c, line);
                    return;
                }
            case PackageScriptExpressionKind.Member:
                {
                    var owner = target.Target!;
                    if (owner.Kind is PackageScriptExpressionKind.This or PackageScriptExpressionKind.Base)
                    {
                        StoreMember(target.Text, value, c, line);
                        return;
                    }
                    // one part of a struct a local holds part by part, colors.normalColor, written to that part alone
                    if (owner.Kind == PackageScriptExpressionKind.Name && c.Lookup(owner.Text) is { Parts: { } held } heldLocal && held.TryGetValue(target.Text, out var partAlias)
                        && heldLocal.Type.Parts?.FirstOrDefault(p => p.Name == target.Text).Type is { } partLoom)
                    {
                        var partValue = Convert(value, PartType(partLoom), c, line);
                        c.Emit(Write(partAlias, partValue.Expr ?? DefaultLiteral(partValue.Type) ?? new LoomLiteral { Kind = LoomLiteralKind.Null }));
                        return;
                    }
                    var container = Expression(owner, c, null);
                    if (container.Type.Kind is PackageScriptTypeKind.Unknown or PackageScriptTypeKind.Object)
                    {
                        _topPlaceholder = true;
                        Unknowable(container.Type.Name + "." + target.Text + " set", new List<(string, LoomExpression?)> { ("target", container.Expr), ("value", value.Expr) }, c);
                        return;
                    }
                    if (container.StaticApi != null)
                    {
                        ApiSet(container.StaticApi, null, target.Text, value, c, line, isStatic: true);
                        return;
                    }
                    switch (container.Type.Kind)
                    {
                        case PackageScriptTypeKind.Behaviour when !container.IsThis:
                            OtherBehaviourWrite(container, target.Text, value, c, line);
                            return;
                        case PackageScriptTypeKind.Api when !container.Type.IsHandle:
                            {
                                // a part of a vector or colour: the whole value again with that part changed, written back
                                var rebuilt = ApiSet(container.Type.Api!, container, target.Text, value, c, line, isStatic: false);
                                if (rebuilt != null)
                                    Store(owner, rebuilt, c, line);
                                return;
                            }
                        case PackageScriptTypeKind.Api:
                            ApiSet(container.Type.Api!, container, target.Text, value, c, line, isStatic: false);
                            return;
                    }
                    if (container.IsThis)
                    {
                        StoreMember(target.Text, value, c, line);
                        return;
                    }
                    throw Fail(line, $"{container.Type.Name}.{target.Text} cannot be written");
                }
            case PackageScriptExpressionKind.Index:
                {
                    var list = Expression(target.Target!, c, null);
                    if (list.Type.Kind == PackageScriptTypeKind.Unknown)
                    {
                        _topPlaceholder = true;
                        Unknowable("Unknown item set", new List<(string, LoomExpression?)> { ("target", list.Expr), ("value", value.Expr) }, c);
                        return;
                    }
                    if (list.Type.Kind == PackageScriptTypeKind.Dictionary)
                    {
                        var key = Convert(Expression(target.Arguments[0].Value, c, list.Type.Key), list.Type.Key!, c, line);
                        c.Emit(new LoomNodeStatement
                        {
                            Call = Node("DictSetKey", list.Type.Key!.Loom + "," + list.Type.Element!.Loom, ("dictionary", list.Expr), ("key", key.Expr),
                            ("value", Convert(value, list.Type.Element, c, line).Expr ?? DefaultLiteral(list.Type.Element)))
                        });
                        return;
                    }
                    if (list.Type.Kind != PackageScriptTypeKind.Array || list.Type.Element!.Loom == null)
                        throw Fail(line, $"{list.Type.Name} items cannot be written");
                    var index = Convert(Expression(target.Arguments[0].Value, c, PackageScriptType.Int), PackageScriptType.Int, c, line);
                    var item = Convert(value, list.Type.Element, c, line);
                    c.Emit(new LoomNodeStatement { Call = Node("ListSetAt", list.Type.Element.Loom, ("list", list.Expr), ("index", index.Expr), ("item", item.Expr ?? DefaultLiteral(list.Type.Element))) });
                    return;
                }
        }
        throw Fail(line, "this cannot be written");
    }

    private void StoreMember(string name, Val value, Context c, int line)
    {
        if (_fields.TryGetValue(name, out var field))
        {
            if (field.Parts != null)
            {
                foreach (var (part, alias) in field.Parts)
                {
                    if (value.Parts != null && value.Parts.TryGetValue(part, out var partValue) && partValue != null)
                        c.Emit(Write(alias, partValue));
                }
                return;
            }
            if (field.Stored == null)
            {
                if (field.Constant != null)
                    throw Fail(line, $"{name} is a constant");
                _report.Placeholder(PackageScriptReason.Language, "write to " + field.Type.Name + " field");
                _topPlaceholder = true;
                Placeholder("Write " + name, new List<(string, LoomExpression?)> { ("value", value.Expr) }, c);
                return;
            }
            var converted = Convert(value, field.Type, c, line);
            c.Emit(Write(field.Stored, converted.Expr ?? DefaultLiteral(field.Type) ?? new LoomLiteral { Kind = LoomLiteralKind.Null }));
            if (field.Made != null)
                c.Emit(Write(field.Made, Lit(value.MadeByPlaceholder)));
            return;
        }
        if (_class.Property(name) is { } property)
        {
            var setter = FunctionOf(property, "set") ?? throw Fail(line, $"{name} has no setter");
            var argument = new PackageScriptArgument { Value = Literalised(value) };
            CallUser(setter, new List<PackageScriptArgument> { argument }, c, line, wantValue: false);
            return;
        }
        throw Fail(line, $"'{name}' cannot be written");
    }

    // an already lowered value passed on as an argument, read back through a scratch name
    private readonly Dictionary<string, Val> _lowered = new(StringComparer.Ordinal);

    private PackageScriptExpression Literalised(Val value)
    {
        var key = "\u0001" + _lowered.Count.ToString(System.Globalization.CultureInfo.InvariantCulture);
        _lowered[key] = value;
        return new PackageScriptExpression { Kind = PackageScriptExpressionKind.Name, Text = key };
    }

    // a set_ member of the table. on a value type it gives the new whole value back, on an object it is a step
    private Val? ApiSet(PackageScriptApiType api, Val? target, string name, Val value, Context c, int line, bool isStatic)
    {
        if (!isStatic && target != null && BehaviourBuiltinWrite(target, name, value, c))
            return null;
        target = OnObject(target);
        var members = _api.Members(api, "set_" + name).Where(m => m.IsStatic == isStatic && m.Parameters.Count == 1).ToList();
        if (members.Count == 0)
        {
            _report.Calls++;
            var display = api.Display + "." + name;
            _report.Placeholder(PackageScriptReason.NoNode, display);
            _topPlaceholder = true;
            var inputs = new List<(string, LoomExpression?)> { ("value", value.Expr) };
            if (target?.Expr != null)
                inputs.Insert(0, ("target", target.Expr));
            Placeholder(display + " set", inputs, c);
            return null;
        }
        var member = members.Count == 1 ? members[0] : Choose(members, new List<Val> { value }, line, name) ?? members[0];
        var result = ApiCall(member, target, new List<Val> { value }, c, line, wantValue: !api.IsObject);
        return api.IsObject || result.Expr == null ? null : new Val(result.Expr, target?.Type ?? PackageScriptType.Unknown);
    }

    // ++ and -- on anything that can be written. a number variable takes one Increment or Decrement Value
    private Val Step(PackageScriptExpression e, Context c, bool prefix, bool wantValue)
    {
        var target = e.Left!;
        bool up = e.Text == "++";
        var type = TargetType(target, c) ?? PackageScriptType.Unknown;
        Val? before = null;
        if (wantValue && !prefix)
        {
            var old = Expression(target, c, type);
            var held = c.Declare("old", type, e.Line);
            c.Emit(Write(held.Alias!, old.Expr!));
            before = new Val(new LoomNameExpression { Name = held.Alias! }, type);
        }
        if (VariableAlias(target, c) is { } alias && type.Kind is PackageScriptTypeKind.Int or PackageScriptTypeKind.Float or PackageScriptTypeKind.Double or PackageScriptTypeKind.Long)
        {
            c.Emit(new LoomAssignStatement { Name = alias, Kind = up ? LoomAssignKind.Increment : LoomAssignKind.Decrement });
        }
        else
        {
            var current = Expression(target, c, type);
            var one = new Val(Lit(1), PackageScriptType.Int);
            Store(target, BinaryValues(up ? "+" : "-", current, one, c, e.Line), c, e.Line);
        }
        if (!wantValue)
            return new Val(null, PackageScriptType.Void);
        return before ?? Expression(target, c, type);
    }
}
