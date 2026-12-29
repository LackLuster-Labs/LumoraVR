// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Lumora.Script.LoomSharp;

namespace Lumora.Core.Assets.Interop.Scripts;

public sealed partial class PackageScriptLowerer
{
    // ---------------------------------------------------------------- types

    private PackageScriptType ResolveType(PackageScriptTypeName name, PackageScriptTypeDeclaration? owner)
    {
        if (name.Rank > 0)
        {
            var element = ResolveType(name.Element(), owner);
            return element.Kind == PackageScriptTypeKind.Unknown ? PackageScriptType.Unknown : PackageScriptType.ArrayOf(element);
        }
        switch (name.Name)
        {
            case "void" or "System.Void":
                return PackageScriptType.Void;
            case "bool" or "Boolean" or "System.Boolean":
                return PackageScriptType.Bool;
            case "int" or "uint" or "short" or "ushort" or "byte" or "sbyte" or "Int32" or "UInt32" or "Int16" or "UInt16" or "Byte" or "System.Int32" or "System.UInt32" or "System.Byte":
                return PackageScriptType.Int;
            case "long" or "ulong" or "Int64" or "System.Int64":
                return PackageScriptType.Long;
            case "float" or "Single" or "System.Single":
                return PackageScriptType.Float;
            case "double" or "Double" or "System.Double":
                return PackageScriptType.Double;
            case "string" or "String" or "System.String":
                return PackageScriptType.String;
            case "char" or "Char" or "System.Char":
                return PackageScriptType.Char;
            case "object" or "System.Object":
                return PackageScriptType.Object;
        }
        var usings = owner?.Source?.Usings;
        if (_program.Enum(name.Name, out var enumName) is { } values)
            return PackageScriptType.OfEnum(enumName, values);
        var user = _program.Find(name.Name, owner?.Namespace ?? string.Empty, owner?.Source);
        if (user != null && (user.Name == name.Last))
            return user.IsBehaviour ? PackageScriptType.OfBehaviour(user) : PackageScriptType.Unknown;
        if (_api.Find(name.Name, usings) is { } api)
            return PackageScriptType.OfApi(api);
        return PackageScriptType.Unknown;
    }

    // ---------------------------------------------------------------- expressions

    private Val Expression(PackageScriptExpression e, Context c, PackageScriptType? expected)
    {
        switch (e.Kind)
        {
            case PackageScriptExpressionKind.Literal:
                return Literal(e, expected);
            case PackageScriptExpressionKind.Name:
                return Name(e, c);
            case PackageScriptExpressionKind.This:
            case PackageScriptExpressionKind.Base:
                return new Val(new LoomNameExpression { Name = SelfBinding() }, PackageScriptType.OfBehaviour(_class)) { IsThis = true };
            case PackageScriptExpressionKind.PredefinedType:
                return PredefinedStatic(e.Text);
            case PackageScriptExpressionKind.Member:
                return Member(e, c);
            case PackageScriptExpressionKind.Invoke:
                return Invoke(e, c, wantValue: true);
            case PackageScriptExpressionKind.Index:
                return Index(e, c);
            case PackageScriptExpressionKind.Unary:
                return Unary(e, c, expected);
            case PackageScriptExpressionKind.Postfix:
                return Step(e, c, prefix: false, wantValue: true);
            case PackageScriptExpressionKind.Binary:
                return Binary(e, c, expected);
            case PackageScriptExpressionKind.Assign:
                Assign(e, c);
                return Expression(e.Left!, c, expected);
            case PackageScriptExpressionKind.Conditional:
                return Ternary(e, c, expected);
            case PackageScriptExpressionKind.Cast:
                {
                    var target = ResolveType(e.Type!, Owner(c));
                    // the surrounding cast supplies the type of this by-name read - xlinka
                    var outer = _castTo;
                    _castTo = e.Left!.Kind == PackageScriptExpressionKind.Invoke && e.Left.Target?.Text == "GetProgramVariable" ? target : null;
                    Val value;
                    try
                    {
                        value = Expression(e.Left!, c, target);
                    }
                    finally
                    {
                        _castTo = outer;
                    }
                    return Convert(value, target, c, e.Line, explicitly: true);
                }
            case PackageScriptExpressionKind.New:
                if (expected?.Kind is PackageScriptTypeKind.Array or PackageScriptTypeKind.Dictionary && ResolveType(e.Type!, Owner(c)) is { } made
                    && (IsDataList(made) || IsDataDictionary(made)))
                    return NewCollection(expected, c);
                return New(e, c);
            case PackageScriptExpressionKind.NewArray:
            case PackageScriptExpressionKind.ArrayInitializer:
                return NewArray(e, c, expected);
            case PackageScriptExpressionKind.TypeOf:
                {
                    var type = ResolveType(e.Type!, Owner(c));
                    return new Val(null, type) { StaticApi = type.Api, StaticClass = type.Class };
                }
            case PackageScriptExpressionKind.NameOf:
                return new Val(Lit(LastName(e.Left!)), PackageScriptType.String);
            case PackageScriptExpressionKind.Default:
                {
                    var type = e.Type != null ? ResolveType(e.Type, Owner(c)) : expected ?? PackageScriptType.Unknown;
                    return new Val(DefaultLiteral(type), type);
                }
            case PackageScriptExpressionKind.Interpolated:
                return Interpolated(e, c);
            case PackageScriptExpressionKind.Declaration:
                throw Fail(e.Line, "out var stands only as an argument");
        }
        throw Fail(e.Line, $"{e.Kind} expressions are outside the subset");
    }

    private static string LastName(PackageScriptExpression e) => e.Kind switch
    {
        PackageScriptExpressionKind.Name => e.Text,
        PackageScriptExpressionKind.Member => e.Text,
        PackageScriptExpressionKind.Invoke => LastName(e.Target!),
        _ => e.Text,
    };

    private Val Literal(PackageScriptExpression e, PackageScriptType? expected)
    {
        switch (e.LiteralKind)
        {
            case PackageScriptTokenKind.Integer:
                {
                    bool isLong = e.Text.EndsWith("L", StringComparison.OrdinalIgnoreCase) || e.Text.EndsWith("UL", StringComparison.OrdinalIgnoreCase);
                    // a long a document can state exactly, past that the way it always read
                    if (isLong && long.TryParse(e.Text.TrimEnd('u', 'U', 'l', 'L'), System.Globalization.NumberStyles.Integer, System.Globalization.CultureInfo.InvariantCulture, out long wide)
                        && System.Math.Abs((double)wide) <= 9007199254740992d)
                        return new Val(new LoomLiteral { Kind = LoomLiteralKind.Number, Number = wide, NumberType = "long" }, PackageScriptType.Long);
                    var value = PackageScriptProgram.ParseInt(e.Text) ?? throw Fail(e.Line, $"'{e.Text}' is not a whole number");
                    if (isLong)
                        return new Val(new LoomLiteral { Kind = LoomLiteralKind.Number, Number = value, NumberType = "long" }, PackageScriptType.Long);
                    if (expected?.Kind == PackageScriptTypeKind.Float)
                        return new Val(Lit((float)value), PackageScriptType.Float);
                    if (expected?.Kind == PackageScriptTypeKind.Double)
                        return new Val(LitDouble(value), PackageScriptType.Double);
                    return new Val(Lit(value), PackageScriptType.Int);
                }
            case PackageScriptTokenKind.Real:
                {
                    var text = e.Text;
                    char suffix = char.ToLowerInvariant(text[^1]);
                    if (suffix is 'f' or 'd' or 'm')
                        text = text[..^1];
                    if (!double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out double value))
                        throw Fail(e.Line, $"'{e.Text}' is not a number");
                    if (suffix == 'f')
                        return new Val(Lit((float)value), PackageScriptType.Float);
                    return new Val(LitDouble(value), PackageScriptType.Double);
                }
            case PackageScriptTokenKind.String:
            case PackageScriptTokenKind.Char:
                return new Val(Lit(e.Text), PackageScriptType.String);
        }
        return e.Text switch
        {
            "true" => new Val(Lit(true), PackageScriptType.Bool),
            "false" => new Val(Lit(false), PackageScriptType.Bool),
            _ => new Val(null, PackageScriptType.Null),
        };
    }

    private Val PredefinedStatic(string keyword)
    {
        var name = keyword switch
        {
            "float" => "System.Single",
            "int" => "System.Int32",
            "string" => "System.String",
            "bool" => "System.Boolean",
            "double" => "System.Double",
            "long" => "System.Int64",
            "uint" => "System.UInt32",
            "char" => "System.Char",
            "byte" => "System.Byte",
            _ => "System." + keyword,
        };
        var api = _api.Find(name) ?? throw new PackageScriptException(0, $"{keyword} has no members in the table");
        return Val.Static(api);
    }

    private Val Name(PackageScriptExpression e, Context c)
    {
        var name = e.Text;
        if (_lowered.TryGetValue(name, out var already))
            return already;
        if (c.Lookup(name) is { } local)
        {
            if (local.Parts != null)
                return new Val(null, local.Type) { Parts = local.Parts.ToDictionary(p => p.Key, p => (LoomExpression?)new LoomNameExpression { Name = p.Value }) };
            return new Val(local.Read ?? new LoomNameExpression { Name = local.Alias! }, local.Type);
        }
        var owner = c.Function?.Member.Owner;
        if (owner != null && owner.Name != _class.Name && _program.Find(owner.FullName) is { } foreign && !_class.DerivesFrom(foreign))
        {
            // a static helper from another class reads that class's statics
            if (StaticMember(foreign, name, c, e.Line) is { } own)
                return own;
        }
        if (_fields.ContainsKey(name))
            return FieldRead(name, c, e.Line);
        if (_class.Property(name) is { } property)
            return PropertyRead(property, c, e.Line);
        if (TypeName(name, e, c) is { } type)
            return type;
        // transform, gameObject and the rest of the behaviour's own members, read bare
        if (_api.HasAnyMember(BehaviourApi(), "get_" + name))
            return ApiGet(BehaviourApi(), new Val(new LoomNameExpression { Name = SelfBinding() }, PackageScriptType.OfBehaviour(_class)) { IsThis = true }, name, c, e.Line, isStatic: false);
        throw Fail(e.Line, $"nothing is called '{name}' here");
    }

    // a bare name read as a type: an enum, a script class, an engine type
    private Val? TypeName(string name, PackageScriptExpression e, Context c)
    {
        var owner = Owner(c);
        if (_program.Enum(name, out _) is { } values)
            return new Val(null, PackageScriptType.Int) { StaticEnum = values };
        var user = _program.Find(name, owner?.Namespace ?? string.Empty, owner?.Source);
        if (user != null && user.Name == name)
            return new Val(null, PackageScriptType.OfStaticClass(user)) { StaticClass = user };
        if (owner?.Source?.Aliases.TryGetValue(name, out var aliased) == true && _api.Find(aliased) is { } aliasApi)
            return Val.Static(aliasApi);
        if (_api.Find(name, owner?.Source?.Usings) is { } api)
            return Val.Static(api);
        return null;
    }

    private Val? StaticMember(PackageScriptClass owner, string name, Context c, int line)
    {
        foreach (var member in owner.OwnMembers)
        {
            if (member.Name != name || member.Kind is not (PackageScriptMemberKind.Const or PackageScriptMemberKind.Field) || !(member.Is("static") || member.Is("const")))
                continue;
            var type = ResolveType(member.Type, member.Owner);
            if (member.Initializer != null && ConstantOf(member.Initializer, type) is { } constant)
                return new Val(constant, type);
        }
        return null;
    }

    private Val FieldRead(string name, Context c, int line)
    {
        var slot = _fields[name];
        if (slot.Parts != null)
            return new Val(null, slot.Type) { Parts = slot.Parts.ToDictionary(p => p.Key, p => (LoomExpression?)new LoomNameExpression { Name = p.Value }) };
        if (slot.Constant != null)
            return new Val(slot.Constant, slot.Type);
        if (slot.Stored != null)
            return new Val(new LoomNameExpression { Name = slot.Stored }, slot.Type);
        if (slot.Binding != null)
            return new Val(new LoomNameExpression { Name = slot.Binding }, slot.Type);
        if (slot.Type.IsHandle && !slot.Unsupported)
            return new Val(null, slot.Type);
        var placeholder = Placeholder("Field " + slot.Type.Name, new List<(string, LoomExpression?)>(), c);
        _report.Placeholder(PackageScriptReason.Language, "field of type " + slot.Type.Name);
        return new Val(Port(new LoomNameExpression { Name = placeholder }, "result"), slot.Type);
    }

    private Val PropertyRead(PackageScriptMember property, Context c, int line)
    {
        var getter = FunctionOf(property, "get") ?? throw Fail(line, $"{property.Name} has no getter");
        return CallUser(getter, new List<PackageScriptArgument>(), c, line, wantValue: true);
    }

    // ---------------------------------------------------------------- members

    // a dotted name that is a type, System.Math or a fully named random, read before its first part is taken
    // for a variable
    private Val? QualifiedType(PackageScriptExpression e, Context c)
    {
        var parts = new List<string>();
        var at = e;
        while (at.Kind == PackageScriptExpressionKind.Member)
        {
            parts.Insert(0, at.Text);
            at = at.Target!;
        }
        if (at.Kind != PackageScriptExpressionKind.Name || parts.Count == 0)
            return null;
        if (c.Lookup(at.Text) != null || _fields.ContainsKey(at.Text) || _class.Property(at.Text) != null)
            return null;
        parts.Insert(0, at.Text);
        var dotted = string.Join(".", parts);
        // a nested type named by its outer one, SceneDescriptor.SpawnOrientation, reads as the whole name
        if (_api.Find(dotted) is { } api && (api.Name == dotted || api.Name.EndsWith("." + dotted, StringComparison.Ordinal)))
            return Val.Static(api);
        if (_program.Enum(dotted, out var full) is { } values && full.EndsWith(dotted, StringComparison.Ordinal))
            return new Val(null, PackageScriptType.Int) { StaticEnum = values };
        if (_program.Find(dotted) is { } user && user.FullName == dotted)
            return new Val(null, PackageScriptType.OfStaticClass(user)) { StaticClass = user };
        return null;
    }

    private Val Member(PackageScriptExpression e, Context c)
    {
        if (QualifiedType(e, c) is { } qualified)
            return qualified;
        var target = QualifiedType(e.Target!, c) ?? Expression(e.Target!, c, null);
        var name = e.Text;
        if (target.StaticEnum != null)
        {
            if (target.StaticEnum.TryGetValue(name, out int value))
                return new Val(Lit(value), PackageScriptType.Int);
            throw Fail(e.Line, $"the enum has no member {name}");
        }
        if (target.StaticClass != null)
        {
            var owner = target.StaticClass;
            if (StaticMember(owner, name, c, e.Line) is { } constant)
                return constant;
            if (_program.Enum(owner.FullName + "." + name, out _) is { } nested)
                return new Val(null, PackageScriptType.Int) { StaticEnum = nested };
            if (owner == _class || _class.DerivesFrom(owner))
                return Name(new PackageScriptExpression { Kind = PackageScriptExpressionKind.Name, Text = name, Line = e.Line }, c);
            throw Fail(e.Line, $"{owner.Name}.{name} is not a constant this converts");
        }
        if (target.StaticApi != null)
        {
            var api = target.StaticApi;
            if (api.EnumValues != null)
            {
                if (api.EnumValues.TryGetValue(name, out int value))
                    return new Val(Lit(value), PackageScriptType.OfApi(api));
                throw Fail(e.Line, $"{api.Display} has no member {name}");
            }
            if (_api.Find(api.Name + "." + name) is { } nestedType)
                return Val.Static(nestedType);
            return ApiGet(api, null, name, c, e.Line, isStatic: true);
        }
        if (target.IsThis)
        {
            if (_fields.ContainsKey(name))
                return FieldRead(name, c, e.Line);
            if (_class.Property(name) is { } property)
                return PropertyRead(property, c, e.Line);
            return ApiGet(BehaviourApi(), target, name, c, e.Line, isStatic: false);
        }
        var type = target.Type;
        if (type.Kind is PackageScriptTypeKind.Unknown or PackageScriptTypeKind.Object)
            return Unknowable(type.Name + "." + name, new List<(string, LoomExpression?)> { ("target", target.Expr) }, c);
        switch (type.Kind)
        {
            case PackageScriptTypeKind.Array when type.Element?.IsComposite == true && name is "Length" or "Count" && target.Parts?.Values.FirstOrDefault() is { } firstPart:
                return new Val(Node("ListCount", type.Element.Api!.Parts![0].Type, ("list", firstPart)), PackageScriptType.Int);
            case PackageScriptTypeKind.Array when name is "Length" or "Count" && type.Element?.Loom == null:
                return Unknowable(type.Name + "." + name, new List<(string, LoomExpression?)> { ("target", target.Expr) }, c);
            case PackageScriptTypeKind.Array when name is "Length" or "Count":
                return new Val(Node("ListCount", type.Element!.Loom!, ("list", target.Expr)), PackageScriptType.Int);
            case PackageScriptTypeKind.Dictionary when name == "Count":
                return new Val(Port(Node("DictCount", type.Key!.Loom + "," + type.Element!.Loom, ("dictionary", target.Expr)), "count"), PackageScriptType.Int);
            case PackageScriptTypeKind.String when name == "Length":
                return new Val(Node("TextLength", "string", ("text", target.Expr)), PackageScriptType.Int);
            case PackageScriptTypeKind.Behaviour:
                return OtherBehaviourMember(target, name, null, c, e.Line, wantValue: true);
            case PackageScriptTypeKind.Api when type.IsComposite:
                {
                    var parts = type.Api!.Parts!;
                    if (target.Parts == null || !parts.Any(p => p.Name == name))
                        throw Fail(e.Line, $"{type.Name}.{name} is not converted");
                    if (type.Api.PartTypes?.GetValueOrDefault(name) is { } named && _api.Find(named) is { } partApi)
                        return new Val(target.Parts.GetValueOrDefault(name), PackageScriptType.OfApi(partApi));
                    return new Val(target.Parts.GetValueOrDefault(name), PartType(parts.First(p => p.Name == name).Type));
                }
            case PackageScriptTypeKind.Api:
                return ApiGet(type.Api!, target, name, c, e.Line, isStatic: false);
            case PackageScriptTypeKind.Float or PackageScriptTypeKind.Int or PackageScriptTypeKind.Double or PackageScriptTypeKind.Bool or PackageScriptTypeKind.String:
                return ApiGet(PrimitiveApi(type), target, name, c, e.Line, isStatic: false);
        }
        throw Fail(e.Line, $"{type.Name}.{name} is not converted");
    }

    // a struct part's Loom type as the script type it reads as
    private PackageScriptType PartType(string loom) => loom switch
    {
        "float3" => PackageScriptType.OfApi(_api.Find("UnityEngine.Vector3")!),
        "floatQ" => PackageScriptType.OfApi(_api.Find("UnityEngine.Quaternion")!),
        "color" => PackageScriptType.OfApi(_api.Find("UnityEngine.Color")!),
        "float2" => PackageScriptType.OfApi(_api.Find("UnityEngine.Vector2")!),
        "slot" => PackageScriptType.OfApi(_api.Find("UnityEngine.Transform")!),
        "user" => PackageScriptType.OfApi(_api.Find("VRC.SDKBase.VRCPlayerApi")!),
        "string" => PackageScriptType.String,
        "double" => PackageScriptType.Double,
        "float" => PackageScriptType.Float,
        "int" => PackageScriptType.Int,
        "bool" => PackageScriptType.Bool,
        _ => PackageScriptType.Unknown,
    };

    private PackageScriptApiType BehaviourApi()
        => _api.Find("UdonSharp.UdonSharpBehaviour") ?? throw new PackageScriptException(0, "the table has no behaviour type");

    private PackageScriptApiType PrimitiveApi(PackageScriptType type) => _api.Find(type.Kind switch
    {
        PackageScriptTypeKind.Float => "System.Single",
        PackageScriptTypeKind.Int => "System.Int32",
        PackageScriptTypeKind.Double => "System.Double",
        PackageScriptTypeKind.Bool => "System.Boolean",
        PackageScriptTypeKind.Long => "System.Int64",
        _ => "System.String",
    }) ?? throw new PackageScriptException(0, $"the table has no {type.Name}");

    // a property or field read on an engine type: a get_ member of the table, or a part of a vector
    private Val ApiGet(PackageScriptApiType api, Val? target, string name, Context c, int line, bool isStatic)
    {
        if (!isStatic && target != null && BehaviourBuiltinRead(target, name) is { } builtin)
            return builtin;
        target = OnObject(target);
        var members = _api.Members(api, "get_" + name).Where(m => m.IsStatic == isStatic && m.Parameters.Count == 0).ToList();
        if (members.Count == 0)
            members = _api.Members(api, name).Where(m => m.IsStatic == isStatic && m.Parameters.Count == 0).ToList();
        if (members.Count == 0)
        {
            _report.Calls++;
            var display = api.Display + "." + name;
            _report.Placeholder(PackageScriptReason.NoNode, display);
            var ph = Placeholder(display, target?.Expr != null ? new List<(string, LoomExpression?)> { ("target", target.Expr) } : new List<(string, LoomExpression?)>(), c);
            return new Val(Port(new LoomNameExpression { Name = ph }, "result"), PackageScriptType.Unknown);
        }
        return ApiCall(members[0], target, new List<Val>(), c, line, wantValue: true);
    }

    // ---------------------------------------------------------------- indexing

    private Val Index(PackageScriptExpression e, Context c)
    {
        var target = Expression(e.Target!, c, null);
        if (e.Arguments.Count != 1)
            throw Fail(e.Line, "only one index converts");
        if (target.Type.Kind == PackageScriptTypeKind.Dictionary)
            return DictionaryGet(target, Expression(e.Arguments[0].Value, c, target.Type.Key), c, e.Line);
        var index = Convert(Expression(e.Arguments[0].Value, c, PackageScriptType.Int), PackageScriptType.Int, c, e.Line);
        if (target.Type.Kind == PackageScriptTypeKind.Array && target.Type.Element!.Loom != null)
            return new Val(Node("ListGetAt", target.Type.Element.Loom, ("list", target.Expr), ("index", index.Expr)), target.Type.Element);
        // one struct out of lists lined up part by part
        if (target.Type.Kind == PackageScriptTypeKind.Array && target.Type.Element?.Api?.Parts is { } partTypes && target.Parts != null)
        {
            var at = Share(index.Expr ?? Lit(0), "index");
            var parts = new Dictionary<string, LoomExpression?>(StringComparer.Ordinal);
            foreach (var (part, loom) in partTypes)
                parts[part] = target.Parts.GetValueOrDefault(part) is { } list ? Node("ListGetAt", loom, ("list", list), ("index", at)) : null;
            return new Val(null, target.Type.Element) { Parts = parts };
        }
        if (target.Type.Kind == PackageScriptTypeKind.String)
            return new Val(Node("Substring", "string,int,int", ("text", target.Expr), ("start", index.Expr), ("length", Lit(1))), PackageScriptType.String);
        if (target.Type.Kind is PackageScriptTypeKind.Unknown or PackageScriptTypeKind.Object || target.Type.Kind == PackageScriptTypeKind.Array)
            return Unknowable("Unknown item", new List<(string, LoomExpression?)> { ("target", target.Expr), ("index", index.Expr) }, c);
        throw Fail(e.Line, $"{target.Type.Name} cannot be indexed here");
    }

    // ---------------------------------------------------------------- operators

    private Val Unary(PackageScriptExpression e, Context c, PackageScriptType? expected)
    {
        if (e.Text is "++" or "--")
            return Step(e, c, prefix: true, wantValue: true);
        if (e.Text == "-" && e.Left!.Kind == PackageScriptExpressionKind.Literal && e.Left.LiteralKind is PackageScriptTokenKind.Integer or PackageScriptTokenKind.Real)
        {
            var literal = Literal(e.Left, expected);
            if (literal.Expr is LoomLiteral number)
                return new Val(new LoomLiteral { Kind = number.Kind, Number = -number.Number, NumberType = number.NumberType }, literal.Type);
        }
        var operand = Expression(e.Left!, c, expected);
        switch (e.Text)
        {
            case "+":
                return operand;
            case "!":
                {
                    var value = Truth(operand, c, e.Line);
                    return new Val(Node("Not", "bool", ("value", value.Expr)), PackageScriptType.Bool);
                }
            case "~":
                {
                    var value = Convert(operand, Integral(operand.Type), c, e.Line);
                    return new Val(Node("Not", value.Type.Loom, ("value", value.Expr)), value.Type);
                }
            case "-":
                {
                    if (operand.Type.Kind == PackageScriptTypeKind.Api)
                        return Operator("op_UnaryNegation", operand, null, c, e.Line) ?? throw Fail(e.Line, $"-{operand.Type.Name} is not converted");
                    var type = operand.Type.Kind == PackageScriptTypeKind.Enum ? PackageScriptType.Int : operand.Type;
                    return new Val(Node("Negate", type.Loom, ("value", operand.Expr)), type);
                }
        }
        throw Fail(e.Line, $"'{e.Text}' is not converted");
    }

    private static PackageScriptType Integral(PackageScriptType type) => type.Kind == PackageScriptTypeKind.Long ? PackageScriptType.Long : PackageScriptType.Int;

    // the wider of two number types, the way C# promotes them
    private static PackageScriptType Promote(PackageScriptType a, PackageScriptType b)
    {
        static int Rank(PackageScriptType t) => t.Kind switch
        {
            PackageScriptTypeKind.Double => 4,
            PackageScriptTypeKind.Float => 3,
            PackageScriptTypeKind.Long => 2,
            _ => 1,
        };
        int rank = System.Math.Max(Rank(a), Rank(b));
        return rank switch
        {
            4 => PackageScriptType.Double,
            3 => PackageScriptType.Float,
            2 => PackageScriptType.Long,
            _ => PackageScriptType.Int,
        };
    }

    private static bool IsNumberLike(PackageScriptType t) => t.IsNumeric || t.Kind == PackageScriptTypeKind.Enum;

    private Val Binary(PackageScriptExpression e, Context c, PackageScriptType? expected)
    {
        var op = e.Text;
        if (op is "&&" or "||")
            return Logical(e, c);
        if (op == "??")
        {
            var left = Expression(e.Left!, c, expected);
            var right = Convert(Expression(e.Right!, c, left.Type), left.Type, c, e.Line);
            var isNull = Node("IsNull", left.Type.Loom, ("value", left.Expr));
            return new Val(Node("Conditional", left.Type.Loom, ("condition", isNull), ("whenTrue", right.Expr), ("whenFalse", left.Expr)), left.Type);
        }
        var a = Expression(e.Left!, c, null);
        var b = Expression(e.Right!, c, IsNumberLike(a.Type) ? a.Type : null);
        if (a.Type.Kind == PackageScriptTypeKind.Int && b.Type.Kind is PackageScriptTypeKind.Float or PackageScriptTypeKind.Double && e.Left!.Kind == PackageScriptExpressionKind.Literal)
            a = Literal(e.Left, b.Type);
        return BinaryValues(op, a, b, c, e.Line);
    }

    // something done to a value whose type has no Loom form, a placeholder card with what it was given
    private Val Unknowable(string what, List<(string Port, LoomExpression? Value)> inputs, Context c, PackageScriptType? type = null)
    {
        _report.Calls++;
        _report.Placeholder(PackageScriptReason.NoNode, what.Replace("?.", "unknown.", StringComparison.Ordinal));
        var ph = Placeholder(what.Replace("?", "Unknown", StringComparison.Ordinal), inputs, c);
        return new Val(Port(new LoomNameExpression { Name = ph }, "result"), type ?? PackageScriptType.Unknown);
    }

    private Val BinaryValues(string op, Val a, Val b, Context c, int line)
    {
        if (op == "+" && (a.Type.Kind == PackageScriptTypeKind.String || b.Type.Kind == PackageScriptTypeKind.String))
            return new Val(Concat(new List<LoomExpression> { ToText(a, null, c, line) ?? Lit(string.Empty), ToText(b, null, c, line) ?? Lit(string.Empty) }), PackageScriptType.String);
        if (a.Type.Kind is PackageScriptTypeKind.Unknown || b.Type.Kind is PackageScriptTypeKind.Unknown)
        {
            var known = a.Type.Kind == PackageScriptTypeKind.Unknown ? b.Type : a.Type;
            var result = op is "==" or "!=" or "<" or ">" or "<=" or ">=" ? PackageScriptType.Bool : known.Kind == PackageScriptTypeKind.Unknown ? PackageScriptType.Unknown : known;
            return Unknowable("Operator " + op, new List<(string, LoomExpression?)> { ("a", a.Expr), ("b", b.Expr) }, c, result);
        }
        if (op is "==" or "!=")
            return Compare(op, a, b, c, line);
        if (op == "+" && (a.Type.Kind == PackageScriptTypeKind.String || b.Type.Kind == PackageScriptTypeKind.String))
            return new Val(Concat(new List<LoomExpression> { ToText(a, null, c, line), ToText(b, null, c, line) }), PackageScriptType.String);
        if (a.Type.Kind == PackageScriptTypeKind.Api || b.Type.Kind == PackageScriptTypeKind.Api)
        {
            var name = op switch
            {
                "+" => "op_Addition",
                "-" => "op_Subtraction",
                "*" => "op_Multiply",
                "/" => "op_Division",
                "%" => "op_Modulus",
                _ => null,
            };
            if (name != null && Operator(name, a, b, c, line) is { } applied)
                return applied;
            throw Fail(line, $"{a.Type.Name} {op} {b.Type.Name} is not converted");
        }
        if (op is "&" or "|" or "^" && a.Type.Kind == PackageScriptTypeKind.Bool && b.Type.Kind == PackageScriptTypeKind.Bool)
        {
            var type = op switch { "&" => "And", "|" => "Or", _ => "Xor" };
            return new Val(Node(type, "bool,bool", ("a", a.Expr), ("b", b.Expr)), PackageScriptType.Bool);
        }
        if (!IsNumberLike(a.Type) || !IsNumberLike(b.Type))
            throw Fail(line, $"{a.Type.Name} {op} {b.Type.Name} is not converted");
        if (op is "<<" or ">>")
        {
            var value = Convert(a, Integral(a.Type), c, line);
            var count = Convert(b, PackageScriptType.Int, c, line);
            var sig = value.Type.Loom + "," + (value.Type.Kind == PackageScriptTypeKind.Long ? "int" : "int");
            return new Val(Node(op == "<<" ? "ShiftLeft" : "ShiftRight", sig, ("value", value.Expr), ("count", count.Expr)), value.Type);
        }
        var promoted = Promote(a.Type, b.Type);
        if (op is "&" or "|" or "^")
            promoted = Integral(promoted);
        var x = Convert(a, promoted, c, line);
        var y = Convert(b, promoted, c, line);
        var pair = promoted.Loom + "," + promoted.Loom;
        switch (op)
        {
            case "+": return new Val(Node("Add", pair, ("a", x.Expr), ("b", y.Expr)), promoted);
            case "-": return new Val(Node("Subtract", pair, ("a", x.Expr), ("b", y.Expr)), promoted);
            case "*": return new Val(Node("Multiply", pair, ("a", x.Expr), ("b", y.Expr)), promoted);
            case "/": return new Val(Node("Divide", pair, ("a", x.Expr), ("b", y.Expr)), promoted);
            case "%": return new Val(Node("Remainder", pair, ("a", x.Expr), ("b", y.Expr)), promoted);
            case "&": return new Val(Node("And", pair, ("a", x.Expr), ("b", y.Expr)), promoted);
            case "|": return new Val(Node("Or", pair, ("a", x.Expr), ("b", y.Expr)), promoted);
            case "^": return new Val(Node("Xor", pair, ("a", x.Expr), ("b", y.Expr)), promoted);
            case "<": return new Val(Node("LessThan", pair, ("a", x.Expr), ("b", y.Expr)), PackageScriptType.Bool);
            case ">": return new Val(Node("GreaterThan", pair, ("a", x.Expr), ("b", y.Expr)), PackageScriptType.Bool);
            case "<=": return new Val(Node("LessOrEqual", pair, ("a", x.Expr), ("b", y.Expr)), PackageScriptType.Bool);
            case ">=": return new Val(Node("GreaterOrEqual", pair, ("a", x.Expr), ("b", y.Expr)), PackageScriptType.Bool);
        }
        throw Fail(line, $"'{op}' is not converted");
    }

    private Val Compare(string op, Val a, Val b, Context c, int line)
    {
        bool equal = op == "==";
        Val result;
        if (a.Type.Kind == PackageScriptTypeKind.Unknown || b.Type.Kind == PackageScriptTypeKind.Unknown)
            return Unknowable("Compare " + (equal ? "Equal" : "NotEqual"), new List<(string, LoomExpression?)> { ("a", a.Expr), ("b", b.Expr) }, c, PackageScriptType.Bool);
        if (a.Type.Kind == PackageScriptTypeKind.Null || b.Type.Kind == PackageScriptTypeKind.Null || a.Expr == null || b.Expr == null)
        {
            var other = a.Type.Kind == PackageScriptTypeKind.Null || a.Expr == null ? b : a;
            if (other.Expr == null)
                return new Val(Lit(equal), PackageScriptType.Bool);
            if (other.Type.Loom == null)
                throw Fail(line, $"{other.Type.Name} cannot be compared with null here");
            result = new Val(Port(Node("IsNull", other.Type.Loom, ("value", other.Expr)), "null"), PackageScriptType.Bool);
            if (MadeFlag(other) is { } made)
                result = new Val(Node("And", "bool,bool", ("a", result.Expr), ("b", Node("Not", "bool", ("value", made)))), PackageScriptType.Bool);
        }
        else if (IsNumberLike(a.Type) && IsNumberLike(b.Type))
        {
            var promoted = Promote(a.Type, b.Type);
            var x = Convert(a, promoted, c, line);
            var y = Convert(b, promoted, c, line);
            return new Val(Node(equal ? "IsEqual" : "NotEqual", promoted.Loom + "," + promoted.Loom, ("a", x.Expr), ("b", y.Expr)), PackageScriptType.Bool);
        }
        else if (a.Type.Kind == PackageScriptTypeKind.Bool && b.Type.Kind == PackageScriptTypeKind.Bool || a.Type.Loom == "string" && b.Type.Loom == "string")
        {
            return new Val(Node(equal ? "IsEqual" : "NotEqual", a.Type.Loom + "," + b.Type.Loom, ("a", a.Expr), ("b", b.Expr)), PackageScriptType.Bool);
        }
        else if (a.Type.IsHandle && b.Type.IsHandle && a.Type.Loom == b.Type.Loom)
        {
            result = new Val(Port(Node("IsSame", a.Type.Loom, ("a", a.Expr), ("b", b.Expr)), "same"), PackageScriptType.Bool);
        }
        else if (a.Type.Kind == PackageScriptTypeKind.Api || b.Type.Kind == PackageScriptTypeKind.Api)
        {
            return Operator(equal ? "op_Equality" : "op_Inequality", a, b, c, line) ?? throw Fail(line, $"{a.Type.Name} {op} {b.Type.Name} is not converted");
        }
        else
        {
            throw Fail(line, $"{a.Type.Name} {op} {b.Type.Name} is not converted");
        }
        if (!equal)
            result = new Val(Node("Not", "bool", ("value", result.Expr)), PackageScriptType.Bool);
        return result;
    }

    // a value as a condition: a bool, or an engine object that stands for true while it is there
    private Val Truth(Val value, Context c, int line)
    {
        if (value.Type.Kind == PackageScriptTypeKind.Bool)
            return value;
        if (value.Type.Kind == PackageScriptTypeKind.Unknown)
            return new Val(value.Expr, PackageScriptType.Bool);
        if (value.Type.IsHandle && value.Type.Loom != null)
        {
            if (value.Expr == null)
                return new Val(Lit(false), PackageScriptType.Bool);
            var isNull = Port(Node("IsNull", value.Type.Loom, ("value", value.Expr)), "null");
            var there = Node("Not", "bool", ("value", isNull));
            if (MadeFlag(value) is { } made)
                return new Val(Node("Or", "bool,bool", ("a", there), ("b", made)), PackageScriptType.Bool);
            return new Val(there, PackageScriptType.Bool);
        }
        throw Fail(line, $"{value.Type.Name} is not a condition");
    }

    // a read of a field that may hold an object a placeholder made, its bool saying so
    private LoomExpression? MadeFlag(Val value)
        => value.Expr is LoomNameExpression { Name: var name } && _madeOf.TryGetValue(name, out var made) ? new LoomNameExpression { Name = made } : null;

    private LoomExpression Condition(PackageScriptExpression e, Context c)
        => Truth(Expression(e, c, PackageScriptType.Bool), c, e.Line).Expr!;

    // && and || without anything that runs flow on the right are one node, else the right side waits in an If
    private Val Logical(PackageScriptExpression e, Context c)
    {
        bool and = e.Text == "&&";
        var left = Truth(Expression(e.Left!, c, PackageScriptType.Bool), c, e.Line);
        if (!NeedsFlow(e.Right!, c))
        {
            var right = Truth(Expression(e.Right!, c, PackageScriptType.Bool), c, e.Line);
            if (and && left.Expr is LoomCall { Name: "And" } chain && chain.Arguments.Count < 32)
            {
                // a && b && c folds into one And, the way the printer spells it
                var folded = Node("And", string.Join(",", Enumerable.Repeat("bool", chain.Arguments.Count + 1)));
                folded.Arguments.AddRange(chain.Arguments);
                folded.Arguments.Add(new LoomArgument { Name = ((char)('a' + chain.Arguments.Count)).ToString(), Value = right.Expr });
                if (ValidSignature(folded))
                    return new Val(folded, PackageScriptType.Bool);
            }
            return new Val(Node(and ? "And" : "Or", "bool,bool", ("a", left.Expr), ("b", right.Expr)), PackageScriptType.Bool);
        }
        var held = c.Declare("logic", PackageScriptType.Bool, e.Line);
        c.Emit(Write(held.Alias!, left.Expr!));
        var test = and ? (LoomExpression)new LoomNameExpression { Name = held.Alias! } : Node("Not", "bool", ("value", new LoomNameExpression { Name = held.Alias! }));
        var branch = new LoomNodeStatement { Keyword = "if", Call = KeywordCall("if", ("condition", test)), Main = new LoomBlock() };
        c.Emit(branch);
        Inside(c, branch.Main, () =>
        {
            var right = Truth(Expression(e.Right!, c, PackageScriptType.Bool), c, e.Line);
            c.Emit(Write(held.Alias!, right.Expr!));
        });
        return new Val(new LoomNameExpression { Name = held.Alias! }, PackageScriptType.Bool);
    }

    private bool ValidSignature(LoomCall call)
        => _registry.TryGetDefinition(call.Name, out var definition) && _registry.TryResolve(definition, call.Signature, out _, out _);

    private Val Ternary(PackageScriptExpression e, Context c, PackageScriptType? expected)
    {
        var condition = Condition(e.Target!, c);
        if (!NeedsFlow(e.Left!, c) && !NeedsFlow(e.Right!, c))
        {
            var whenTrue = Expression(e.Left!, c, expected);
            var whenFalse = Expression(e.Right!, c, expected ?? whenTrue.Type);
            var type = Common(whenTrue.Type, whenFalse.Type, expected);
            whenTrue = Convert(whenTrue, type, c, e.Line);
            whenFalse = Convert(whenFalse, type, c, e.Line);
            if (whenTrue.Expr is LoomLiteral t && whenFalse.Expr is LoomLiteral f && type.Kind == PackageScriptTypeKind.Bool && t.Bool && !f.Bool)
                return new Val(condition, PackageScriptType.Bool);
            return new Val(Node("Conditional", LoomTypeOf(type, e.Line), ("condition", condition), ("whenTrue", whenTrue.Expr ?? DefaultLiteral(type)),
                ("whenFalse", whenFalse.Expr ?? DefaultLiteral(type))), type);
        }
        var resultType = expected ?? PackageScriptType.Unknown;
        Local? held = null;
        var branch = new LoomNodeStatement { Keyword = "if", Call = KeywordCall("if", ("condition", condition)), Main = new LoomBlock(), Else = new LoomBlock() };
        var values = new List<(LoomBlock Block, Val Value)>();
        Inside(c, branch.Main, () => values.Add((branch.Main, Expression(e.Left!, c, expected))));
        Inside(c, branch.Else, () => values.Add((branch.Else, Expression(e.Right!, c, expected ?? values[0].Value.Type))));
        resultType = Common(values[0].Value.Type, values[1].Value.Type, expected);
        held = c.Declare("pick", resultType, e.Line);
        c.Emit(branch);
        foreach (var (block, value) in values)
            Inside(c, block, () => Store(held, Convert(value, resultType, c, e.Line), c, e.Line));
        return new Val(new LoomNameExpression { Name = held.Alias! }, resultType);
    }

    private static PackageScriptType Common(PackageScriptType a, PackageScriptType b, PackageScriptType? expected)
    {
        if (expected != null && expected.Kind != PackageScriptTypeKind.Unknown)
            return expected;
        if (a.Kind == PackageScriptTypeKind.Null)
            return b;
        if (b.Kind == PackageScriptTypeKind.Null)
            return a;
        if (IsNumberLike(a) && IsNumberLike(b) && !a.Same(b))
            return Promote(a, b);
        return a;
    }

    // ---------------------------------------------------------------- conversions

    private Val Convert(Val value, PackageScriptType to, Context c, int line, bool explicitly = false)
    {
        // this behaviour handed on as a behaviour is its graph slot, not its object
        if (value.IsThis && IsBehaviourType(to))
            return new Val(Node("SelfSlot", null), to);
        var from = value.Type;
        if (to.Kind is PackageScriptTypeKind.Unknown or PackageScriptTypeKind.Void || from.Same(to))
            return value;
        // a placeholder's output reads as whatever it is wired into, its default
        if (from.Kind == PackageScriptTypeKind.Unknown)
            return new Val(value.Expr, to) { Parts = value.Parts };
        if (value.Parts != null || to.IsComposite)
            throw Fail(line, $"{from.Name} does not convert to {to.Name}");
        if (from.Kind == PackageScriptTypeKind.Null || value.Expr == null)
            return new Val(null, to);
        if (from.Kind == PackageScriptTypeKind.Enum && to.Kind is PackageScriptTypeKind.Int or PackageScriptTypeKind.Enum
            || from.Kind == PackageScriptTypeKind.Int && to.Kind == PackageScriptTypeKind.Enum)
            return new Val(value.Expr, to);
        if (IsNumberLike(from) && to.IsNumeric)
        {
            var source = from.Kind == PackageScriptTypeKind.Enum ? PackageScriptType.Int : from;
            if (source.Same(to))
                return new Val(value.Expr, to);
            if (value.Expr is LoomLiteral literal && literal.Kind == LoomLiteralKind.Number)
            {
                double number = literal.Number;
                return to.Kind switch
                {
                    PackageScriptTypeKind.Float => new Val(Lit((float)number), to),
                    PackageScriptTypeKind.Double => new Val(LitDouble(number), to),
                    PackageScriptTypeKind.Int => new Val(Lit((int)System.Math.Truncate(number)), to),
                    PackageScriptTypeKind.Long => new Val(new LoomLiteral { Kind = LoomLiteralKind.Number, Number = System.Math.Truncate(number), NumberType = "long" }, to),
                    _ => new Val(value.Expr, to),
                };
            }
            var node = to.Kind switch
            {
                PackageScriptTypeKind.Float => "ToFloat",
                PackageScriptTypeKind.Double => "ToDouble",
                PackageScriptTypeKind.Int => "ToInt",
                PackageScriptTypeKind.Long => "ToLong",
                _ => null,
            };
            if (node == null)
                throw Fail(line, $"{from.Name} to {to.Name} is not converted");
            return new Val(Node(node, source.Loom, ("value", value.Expr)), to);
        }
        if (from.Loom != null && from.Loom == to.Loom && (from.IsHandle || to.IsHandle))
            return new Val(value.Expr, to);
        // an engine type held as text, a web address, is its text
        if (from.Kind == PackageScriptTypeKind.Api && from.Loom == "string" && to.Kind == PackageScriptTypeKind.String
            || from.Kind == PackageScriptTypeKind.String && to.Kind == PackageScriptTypeKind.Api && to.Loom == "string")
            return new Val(value.Expr, to);
        // a layer mask, or an engine enum, is its whole number
        if (from.Kind == PackageScriptTypeKind.Api && from.Loom == "int" && to.Kind == PackageScriptTypeKind.Int)
            return new Val(value.Expr, to);
        if (from.Kind == PackageScriptTypeKind.Api && to.Kind == PackageScriptTypeKind.Api)
        {
            if (Operator(explicitly ? "op_Explicit" : "op_Implicit", value, null, c, line, to) is { } converted)
                return converted;
            if (from.Loom == to.Loom)
                return new Val(value.Expr, to);
        }
        if (to.Kind == PackageScriptTypeKind.String && explicitly)
            return new Val(ToText(value, null, c, line), to);
        if (to.Kind == PackageScriptTypeKind.Object)
            return value;
        if (from.Kind == PackageScriptTypeKind.Object)
            return new Val(value.Expr, to);
        throw Fail(line, $"{from.Name} does not convert to {to.Name}");
    }

    // ---------------------------------------------------------------- text

    private LoomExpression ToText(Val value, string? format, Context c, int line)
    {
        if (value.Type.Kind == PackageScriptTypeKind.String)
            return value.Expr ?? Lit(string.Empty);
        if (value.Expr is LoomLiteral literal && format == null)
        {
            switch (literal.Kind)
            {
                case LoomLiteralKind.String:
                    return literal;
                case LoomLiteralKind.Bool:
                    return Lit(literal.Bool ? "True" : "False");
                case LoomLiteralKind.Number when value.Type.Kind is PackageScriptTypeKind.Int or PackageScriptTypeKind.Enum:
                    return Lit(((int)literal.Number).ToString(CultureInfo.InvariantCulture));
            }
        }
        if (value.Expr == null)
            return Lit(string.Empty);
        if (format != null && value.Type.Kind is PackageScriptTypeKind.Float or PackageScriptTypeKind.Double)
        {
            var decimals = Decimals(format);
            if (decimals != null)
                return Node("FormatNumber", value.Type.Loom + ",int", ("value", value.Expr), ("decimals", Lit(decimals.Value)));
        }
        if (format != null && value.Type.Kind == PackageScriptTypeKind.Int && Decimals(format) is { } places && format.StartsWith('F'))
        {
            var asFloat = Convert(value, PackageScriptType.Float, c, line);
            return Node("FormatNumber", "float,int", ("value", asFloat.Expr), ("decimals", Lit(places)));
        }
        // a vector to so many places is each lane to them, in brackets with commas the way the engine writes one
        if (format != null && value.Type.Loom is "float2" or "float3" or "float4" && Decimals(format) is { } lanePlaces)
        {
            var split = Share(Node("SplitVector", value.Type.Loom, ("vector", value.Expr)), "vector");
            var parts = new List<LoomExpression> { Lit("(") };
            var lanes = value.Type.Loom == "float2" ? new[] { "x", "y" } : value.Type.Loom == "float3" ? new[] { "x", "y", "z" } : new[] { "x", "y", "z", "w" };
            for (int i = 0; i < lanes.Length; i++)
            {
                if (i > 0)
                    parts.Add(Lit(", "));
                parts.Add(Node("FormatNumber", "float,int", ("value", Port(split, lanes[i])), ("decimals", Lit(lanePlaces))));
            }
            parts.Add(Lit(")"));
            return Concat(parts);
        }
        var type = value.Type.Kind == PackageScriptTypeKind.Enum ? PackageScriptType.Int : value.Type;
        if (type.Kind == PackageScriptTypeKind.Unknown)
            return value.Expr ?? Lit(string.Empty);
        if (type.Loom == "slot")
            return Node("SlotName", "slot", ("slot", value.Expr));
        if (type.Loom == "user")
            return Node("UserName", "user", ("user", value.Expr));
        if (type.Loom == null || type.IsHandle)
            throw Fail(line, $"{value.Type.Name} as text is not converted");
        // a value already held as text, a web address among them, is its own text
        if (type.Loom == "string")
            return value.Expr ?? Lit(string.Empty);
        return Node("ToText", type.Loom, ("value", value.Expr));
    }

    // F2, N2, 0.00 and friends as a count of decimals
    private static int? Decimals(string format)
    {
        if (format.Length >= 1 && format[0] is 'F' or 'f' or 'N' or 'n')
            return format.Length == 1 ? 2 : int.TryParse(format[1..], NumberStyles.None, CultureInfo.InvariantCulture, out int n) && n <= 10 ? n : null;
        if (format.StartsWith("0.", StringComparison.Ordinal) && format[2..].All(ch => ch is '0' or '#'))
            return format.Length - 2;
        if (format == "0")
            return 0;
        return null;
    }

    private Val Interpolated(PackageScriptExpression e, Context c)
    {
        var parts = new List<LoomExpression>();
        foreach (var part in e.Parts)
        {
            if (part.Text != null)
                parts.Add(Lit(part.Text));
            else if (part.Value != null)
                parts.Add(ToText(Expression(part.Value, c, null), part.Format, c, e.Line));
        }
        if (parts.Count == 0)
            return new Val(Lit(string.Empty), PackageScriptType.String);
        if (parts.Count == 1)
            return new Val(parts[0], PackageScriptType.String);
        return new Val(Concat(parts), PackageScriptType.String);
    }

    // joined texts, folded into as few Concat nodes as their inputs allow
    private LoomExpression Concat(List<LoomExpression> parts)
    {
        var flat = new List<LoomExpression>();
        foreach (var part in parts)
        {
            if (part is LoomCall { Name: "Concat" } inner)
                flat.AddRange(inner.Arguments.Select(a => a.Value!));
            else
                flat.Add(part);
        }
        // neighbouring literals join on the spot
        var merged = new List<LoomExpression>();
        foreach (var part in flat)
        {
            if (part is LoomLiteral { Kind: LoomLiteralKind.String } next && merged.Count > 0 && merged[^1] is LoomLiteral { Kind: LoomLiteralKind.String } before)
                merged[^1] = Lit(before.Text + next.Text);
            else
                merged.Add(part);
        }
        if (merged.Count == 1)
            return merged[0];
        int max = _registry.TryGetDefinition("Concat", out var definition) ? System.Math.Max(2, definition.MaxInputs) : 2;
        while (merged.Count > 1)
        {
            int take = System.Math.Min(max, merged.Count);
            var call = Node("Concat", string.Join(",", Enumerable.Repeat("string", take)));
            for (int i = 0; i < take; i++)
                call.Arguments.Add(new LoomArgument { Name = ((char)('a' + i)).ToString(), Value = merged[i] });
            merged.RemoveRange(0, take);
            if (merged.Count == 0)
                return call;
            merged.Insert(0, call);
        }
        return merged[0];
    }

    // ---------------------------------------------------------------- creation

    private Val New(PackageScriptExpression e, Context c)
    {
        var type = ResolveType(e.Type!, Owner(c));
        if (type.Kind != PackageScriptTypeKind.Api)
        {
            _report.Calls++;
            _report.Placeholder(PackageScriptReason.NoNode, e.Type!.Last + ".ctor");
            var made = Placeholder(e.Type.Last + "New", e.Arguments.Select((a, i) => ("a" + i.ToString(CultureInfo.InvariantCulture), Expression(a.Value, c, null).Expr)).ToList(), c);
            return new Val(Port(new LoomNameExpression { Name = made }, "result"), type) { MadeByPlaceholder = true };
        }
        var args = e.Arguments.Select(a => Expression(a.Value, c, null)).ToList();
        if (args.Count == 0 && DefaultLiteral(type) is { } zero)
            return new Val(zero, type);
        var candidates = _api.Members(type.Api!, "ctor").ToList();
        var chosen = Choose(candidates, args, e.Line, type.Api!.Display + " constructor");
        if (chosen == null)
        {
            _report.Calls++;
            _report.Placeholder(PackageScriptReason.NoNode, type.Api.Display + ".ctor");
            var ph = Placeholder(type.Api.Display + "New", args.Select((a, i) => ("a" + i, a.Expr)).ToList(), c);
            return new Val(Port(new LoomNameExpression { Name = ph }, "result"), type) { MadeByPlaceholder = true };
        }
        return ApiCall(chosen, null, args, c, e.Line, wantValue: true);
    }

    private Val NewArray(PackageScriptExpression e, Context c, PackageScriptType? expected)
    {
        var type = e.Type != null ? ResolveType(e.Type, Owner(c)) : expected;
        if (type == null || type.Kind != PackageScriptTypeKind.Array || type.Element!.Loom == null || type.Element.Kind == PackageScriptTypeKind.Array)
            throw Fail(e.Line, $"this array is not converted");
        var element = type.Element;
        if (e.Items.Count == 0 && e.Arguments.Count == 1)
        {
            var count = Convert(Expression(e.Arguments[0].Value, c, PackageScriptType.Int), PackageScriptType.Int, c, e.Line);
            // a fresh list each time it is read, the step that stores it reads it once
            return new Val(Node("ListFill", element.Loom, ("count", count.Expr), ("value", DefaultLiteral(element))), type);
        }
        var made = Hoist((LoomCall)NewList(element), "list", c, "array");
        foreach (var item in e.Items)
        {
            var value = Convert(Expression(item, c, element), element, c, e.Line);
            c.Emit(new LoomNodeStatement { Call = Node("ListAdd", element.Loom, ("list", made), ("item", value.Expr)) });
        }
        return new Val(made, type);
    }

    // ---------------------------------------------------------------- constants

    // a value known before the script runs, as a literal, or null when it needs the script running
    private LoomExpression? ConstantOf(PackageScriptExpression e, PackageScriptType type)
    {
        try
        {
            var scratch = new Context(this, null, new LoomBlock());
            scratch.Push();
            int placeholders = _report.CallsPlaceholder;
            int raws = _raws.Count, lets = _lets.Count, declarations = _declarations.Count;
            var reportCalls = _report.Calls;
            var real = _report.CallsReal;
            Val value;
            try
            {
                value = Expression(e, scratch, type);
                value = Convert(value, type, scratch, e.Line);
            }
            finally
            {
                _report.CallsPlaceholder = placeholders;
                _report.Calls = reportCalls;
                _report.CallsReal = real;
            }
            if (scratch.Block.Statements.Count > 0 || _raws.Count != raws || value.Expr is not LoomLiteral literal)
            {
                _raws.RemoveRange(raws, _raws.Count - raws);
                _lets.RemoveRange(lets, _lets.Count - lets);
                _declarations.RemoveRange(declarations, _declarations.Count - declarations);
                return FoldArithmetic(value.Expr, type);
            }
            return literal;
        }
        catch (PackageScriptException)
        {
            return null;
        }
    }

    // a node over literals worked out here, 2f / 5f * 0.165f
    private static LoomExpression? FoldArithmetic(LoomExpression? expression, PackageScriptType type)
    {
        if (expression is LoomLiteral literal)
            return literal;
        if (expression is not LoomCall call || call.Arguments.Count is < 1 or > 2)
            return null;
        var values = new List<double>();
        foreach (var argument in call.Arguments)
        {
            if (FoldArithmetic(argument.Value, type) is not LoomLiteral { Kind: LoomLiteralKind.Number } number)
                return null;
            values.Add(number.Number);
        }
        bool isFloat = call.Signature?.StartsWith("float", StringComparison.Ordinal) == true;
        bool isInt = call.Signature?.StartsWith("int", StringComparison.Ordinal) == true;
        double? result = call.Name switch
        {
            "Negate" when values.Count == 1 => -values[0],
            "Add" when values.Count == 2 => isFloat ? (float)values[0] + (float)values[1] : values[0] + values[1],
            "Subtract" when values.Count == 2 => isFloat ? (float)values[0] - (float)values[1] : values[0] - values[1],
            "Multiply" when values.Count == 2 => isFloat ? (float)values[0] * (float)values[1] : values[0] * values[1],
            "Divide" when values.Count == 2 && values[1] != 0 => isFloat ? (float)values[0] / (float)values[1] : isInt ? System.Math.Truncate(values[0] / values[1]) : values[0] / values[1],
            _ => null,
        };
        if (result == null)
            return null;
        return isFloat ? Lit((float)result.Value) : isInt ? Lit((int)result.Value) : LitDouble(result.Value);
    }
}
