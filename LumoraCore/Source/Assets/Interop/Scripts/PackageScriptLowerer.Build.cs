// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using System.Linq;
using Lumora.Script;
using Lumora.Script.LoomSharp;

namespace Lumora.Core.Assets.Interop.Scripts;

public sealed partial class PackageScriptLowerer
{
    // null Expr means an unwired null handle and type-name receivers are static - xlinka
    private sealed class Val
    {
        public LoomExpression? Expr;
        public PackageScriptType Type;
        public bool IsThis;
        public PackageScriptApiType? StaticApi;
        public PackageScriptClass? StaticClass;
        public IReadOnlyDictionary<string, int>? StaticEnum;

        // a struct held as several values, one expression per part
        public Dictionary<string, LoomExpression?>? Parts;

        // a new object of a type nothing here can make, a placeholder's result that reads as null
        public bool MadeByPlaceholder;

        public Val(LoomExpression? expr, PackageScriptType type)
        {
            Expr = expr;
            Type = type;
        }

        public bool IsStatic => StaticApi != null || StaticClass != null || StaticEnum != null;

        public static Val Static(PackageScriptApiType api) => new(null, PackageScriptType.OfStatic(api)) { StaticApi = api };
    }

    private static LoomLiteral Lit(bool value) => new() { Kind = LoomLiteralKind.Bool, Bool = value };
    private static LoomLiteral Lit(int value) => new() { Kind = LoomLiteralKind.Number, Number = value, NumberType = "int" };
    private static LoomLiteral Lit(float value) => new() { Kind = LoomLiteralKind.Number, Number = value, NumberType = "float" };
    private static LoomLiteral LitDouble(double value) => new() { Kind = LoomLiteralKind.Number, Number = value, NumberType = "double" };
    private static LoomLiteral Lit(string value) => new() { Kind = LoomLiteralKind.String, Text = value };
    private static LoomLiteral Lanes(params double[] lanes) => new() { Kind = LoomLiteralKind.Numbers, Numbers = lanes };

    private static LoomMemberExpression Port(LoomExpression target, string port) => new() { Target = target, Port = port };

    private static LoomAssignStatement Write(string name, LoomExpression value) => new() { Name = name, Kind = LoomAssignKind.Write, Value = value };

    private static LoomCall KeywordCall(string keyword, params (string Port, LoomExpression? Value)[] values)
    {
        var call = new LoomCall { Name = keyword };
        foreach (var (port, value) in values)
        {
            if (value != null)
                call.Arguments.Add(new LoomArgument { Name = port, Value = value });
        }
        return call;
    }

    // a node by class and signature with named inputs, an input left out when its value is the unset handle. the
    // signature drops away when it is the overload a card takes with none, so the text reads like a card would
    private LoomCall Node(string type, string? signature, params (string Port, LoomExpression? Value)[] values)
    {
        var call = new LoomCall { Name = type, Signature = NormalSignature(type, signature) };
        foreach (var (port, value) in values)
        {
            if (value != null)
                call.Arguments.Add(new LoomArgument { Name = port, Value = value });
        }
        return call;
    }

    private readonly Dictionary<(string, string?), string?> _signatures = new();

    private string? NormalSignature(string type, string? signature)
    {
        if (signature == null)
            return null;
        if (_signatures.TryGetValue((type, signature), out var known))
            return known;
        string? result = signature;
        // the overload a card with no sig takes, the one the registry falls back to
        if (_registry.TryGetDefinition(type, out var definition) && !definition.IsGeneric && !definition.HasPorts && !definition.GrowsExits
            && _registry.TryResolve(definition, null, out var first, out _) && string.Join(",", first.Inputs.Select(p => p.Type.Name)) == signature)
            result = null;
        _signatures[(type, signature)] = result;
        return result;
    }

    private LoomExpression NewList(PackageScriptType element)
        => Node("NewList", element.Loom ?? throw new PackageScriptException(0, $"a list of {element.Name} has no Loom type"));

    private string LoomTypeOf(PackageScriptType type, int line)
        => type.Loom ?? throw Fail(line, $"{type.Name} has no Loom type");

    private static LoomExpression? DefaultLiteral(PackageScriptType type) => type.Loom switch
    {
        "bool" => Lit(false),
        "int" => Lit(0),
        "float" => Lit(0f),
        "double" => LitDouble(0),
        "long" => new LoomLiteral { Kind = LoomLiteralKind.Number, Number = 0, NumberType = "long" },
        "string" => Lit(string.Empty),
        "float2" => Lanes(0, 0),
        "float3" => Lanes(0, 0, 0),
        "float4" => Lanes(0, 0, 0, 0),
        "floatQ" => Lanes(0, 0, 0, 1),
        "color" or "colorHDR" => Lanes(0, 0, 0, 0),
        _ => null,
    };

    private static PackageScriptType TypeOfConstant(LoomExpression constant) => constant is LoomLiteral literal ? literal.Kind switch
    {
        LoomLiteralKind.Bool => PackageScriptType.Bool,
        LoomLiteralKind.String => PackageScriptType.String,
        LoomLiteralKind.Number => literal.NumberType switch
        {
            "int" => PackageScriptType.Int,
            "float" => PackageScriptType.Float,
            "long" => PackageScriptType.Long,
            _ => PackageScriptType.Double,
        },
        _ => PackageScriptType.Unknown,
    } : PackageScriptType.Unknown;

    // a hoisted step: var t = Node(...), and what reads its output
    private LoomExpression Hoist(LoomCall call, string port, Context c, string hint)
    {
        var alias = Temp(hint);
        c.Emit(new LoomNodeStatement { Call = call, Alias = alias, UsesVar = true });
        return Port(new LoomNameExpression { Name = alias }, port);
    }

    private NodeKind? KindOf(string type) => _registry.TryGetDefinition(type, out var definition) ? definition.Kind : null;

    // the first output of a node call as the registry has it, for a step hoisted out of an expression
    private string? FirstOutput(LoomCall call)
    {
        if (!_registry.TryGetDefinition(call.Name, out var definition))
            return null;
        if (!_registry.TryResolve(definition, call.Signature, out var overload, out _))
            return null;
        return overload.Outputs.Count > 0 ? overload.Outputs[0].Name : null;
    }
}
