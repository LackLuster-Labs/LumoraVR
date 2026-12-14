// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;

namespace Lumora.Core.Assets.Interop;

// tangent points have no runtime type so trace value and tangent separately through graph links - xlinka
internal static partial class PackageNodeTable
{
    private const string TangentTokens = "Float Float2 Float3 Float4 Double Double2 Double3 Double4 Color ColorX";

    private static void MathCurves()
    {
        foreach (var token in TangentTokens.Split(' '))
        {
            if (!Has("PackTangentPoint" + token))
                On("PackTangentPoint" + token, TangentCarrier);
        }
        foreach (var cls in new[] { "ValueMultiplex", "ValueConditional" })
        {
            if (!TryGet(cls, out var general))
                continue;
            On(cls, s =>
            {
                if (s.Node.Args.Count > 0 && IsTangentPoint(s.Node.Args[0]))
                    TangentCarrier(s);
                else
                    general(s);
            });
        }

        Family("CubicLerp", TangentTokens, (s, t) =>
        {
            bool lin = InLinear(s);
            string node = s.Add("CubicLerp", CurveSignature(t[0]));
            if (!Split(s, s.Node, s.Node.Ref("From"), t[0], lin, (node, "from"), (node, "fromTangent"))
                || !Split(s, s.Node, s.Node.Ref("To"), t[0], lin, (node, "to"), (node, "toTangent")))
                return;
            s.In("Lerp", node, "t", Zero);
            OutColor(s, lin, "", node, "result");
        });
        // a tangent point's tangent is the control point next to it
        Family("BezierCurve", TangentTokens, (s, t) =>
        {
            bool lin = InLinear(s);
            string node = s.Add("BezierCurve", CurveSignature(t[0]));
            if (!Split(s, s.Node, s.Node.Ref("From"), t[0], lin, (node, "from"), (node, "fromControl"))
                || !Split(s, s.Node, s.Node.Ref("To"), t[0], lin, (node, "to"), (node, "toControl")))
                return;
            s.In("Lerp", node, "t", Zero);
            OutColor(s, lin, "Interpolated", node, "result");
            OutColor(s, lin, "Tangent", node, "tangent");
        });
        Family("MultiCubicLerp", TangentTokens, (s, t) => TangentWalk(s, t[0], "CubicLerp", "fromTangent", "toTangent", ("", "result")));
        Family("MultiBezierCurve", TangentTokens, (s, t) => TangentWalk(s, t[0], "BezierCurve", "fromControl", "toControl",
            ("Interpolated", "result"), ("Tangent", "tangent")));

        Family("CosineLerp", "Color ColorX Double Double2 Double3 Double4 Float2 Float3 Float4", (s, t) =>
        {
            string node = s.Add("CosineLerp", BlendSignature(t[0]));
            s.In("A", node, "a", Zero);
            s.In("B", node, "b", Zero);
            s.In("Lerp", node, "t", Zero);
            s.Out("", node, "result");
        });
        Family("MultiCosineLerp", Reals, (s, t) => ValueWalk(s, t[0], false, "CosineLerp", "a", "b", "t", "result"));

        // vectors slerp between directions, a colour as a four lane vector
        foreach (var family in new[] { "Slerp", "SlerpWithMagnitude" })
        {
            Family(family, "Color ColorX Double2 Double3 Double4 Float2 Float3 Float4", (s, t) =>
            {
                bool lin = InLinear(s);
                string node = s.Add("Slerp", $"{t[0]},{t[0]},float");
                InColor(s, lin, "From", node, "a", Zero);
                InColor(s, lin, "To", node, "b", Zero);
                s.In("Lerp", node, "t", Zero);
                OutColor(s, lin, "", node, "result");
            });
        }
        Family("MultiSlerp", "Color ColorX Double2 Double3 Double4 Float2 Float3 Float4",
            (s, t) => ValueWalk(s, t[0], InLinear(s), "Slerp", "a", "b", "t", "result"));
        Family("MultiSlerpWithMagnitude", "Color ColorX Double2 Double3 Double4 Float2 Float3 Float4",
            (s, t) => ValueWalk(s, t[0], InLinear(s), "Slerp", "a", "b", "t", "result"));

        // rotations, the package clamps the amount to 0..1 except the Unclamped classes
        Family("Slerp", "floatQ doubleQ", (s, _) => Turn(s, "Slerp", "rotation", true));
        Family("SlerpUnclamped", "floatQ doubleQ", (s, _) => Turn(s, "Slerp", "rotation", false));
        Family("Lerp", "floatQ doubleQ", (s, _) => Turn(s, "Lerp", "result", true));
        Family("MultiLerp", "floatQ doubleQ", (s, _) => ValueWalk(s, "floatQ", false, "Lerp", "a", "b", "t", "result"));

        Family("InverseLerp", "Color ColorX Double2 Double3 Double4 Float2 Float3 Float4", (s, t) =>
        {
            string node = s.Add("InverseLerp", $"{t[0]},{t[0]},{t[0]}");
            s.In("From", node, "a", Zero);
            s.In("To", node, "b", Zero);
            s.In("Value", node, "value", Zero);
            s.Out("", node, "t");
        });
        // whole numbers come in through To Float, put in by the writer where the types meet
        On("ValueInverseLerp", s =>
        {
            string? type = s.Arg(0);
            if (type is not ("float" or "double" or "int" or "long" or "uint" or "ulong" or "byte" or "sbyte" or "short" or "ushort"))
            {
                s.Fail("its type has no counterpart here");
                return;
            }
            string number = type == "double" ? "double" : "float";
            string node = s.Add("InverseLerp", $"{number},{number},{number}");
            s.In("From", node, "a", Zero);
            s.In("To", node, "b", Zero);
            s.In("Value", node, "value", Zero);
            s.Out("", node, "t");
        });
        On("ValueLerpUnclamped", s =>
        {
            if (s.Arg(0) is not { } type || !Lerps(type))
            {
                s.Fail("its type has no counterpart here");
                return;
            }
            string node = s.Add("Lerp", $"{type},{type},float");
            s.In("From", node, "a", type == "floatQ" ? new[] { 0d, 0d, 0d, 1d } : Zero);
            s.In("To", node, "b", type == "floatQ" ? new[] { 0d, 0d, 0d, 1d } : Zero);
            s.In("Lerp", node, "t", Zero);
            s.Out("", node, "result");
        });
        On("ValueMultiLerp", s =>
        {
            if (s.Arg(0) is not { } type || !Lerps(type))
            {
                s.Fail("its type has no counterpart here");
                return;
            }
            ValueWalk(s, type, false, "Lerp", "a", "b", "t", "result");
        });

        Family("AvgMulti", Reals, Average);

        Family("ConstantSlerp", "floatQ doubleQ", (s, _) =>
        {
            string node = s.Add("SteadyFollow", "floatQ");
            s.In("Input", node, "value", new[] { 0d, 0d, 0d, 1d });
            s.In("Speed", node, "speed", Zero);
            s.Out("", node, "result");
        });
        Family("AngularVelocityDelta", "floatQ doubleQ", (s, _) =>
        {
            string node = s.Add("SpinRotation");
            s.In("AngularVelocity", node, "angularVelocity", Zero);
            s.Set(node, "drag", 0d);
            s.In("DeltaTime", node, "seconds", Zero);
            s.Out("", node, "rotation");
        });
        // double rotations run as the float ones the tables already have
        foreach (var family in new[] { "AxisAngle", "EulerAngles", "FromEuler", "FromToRotation", "InverseRotation", "LookRotation",
            "MultiSlerp", "ToAxisAngle", "SmoothSlerp" })
        {
            if (!Has(family + "_doubleQ") && TryGet(family + "_floatQ", out var single))
                On(family + "_doubleQ", single);
        }
    }

    private static bool Lerps(string type) => type is "float" or "double" or "float2" or "float3" or "float4" or "color" or "colorHDR"
        or "int" or "long" or "int2" or "int3" or "int4" or "datetime" or "timespan" or "rect" or "float2x2" or "float3x3" or "float4x4"
        or "floatQ";

    private static bool IsTangentPoint(string? arg) => arg != null && arg.StartsWith("TangentPoint", StringComparison.Ordinal);

    private static string CurveSignature(string type)
        => type is "float" or "double" ? $"{type},{type},{type},{type},{type}" : $"{type},{type},{type},{type},float";

    private static string BlendSignature(string type) => type is "float" or "double" ? $"{type},{type},{type}" : $"{type},{type},float";

    private static string PickSignature(string type, int count) => count == 4 ? type : $"{type}*{count}";

    private static void Turn(PackageNodeScope s, string ours, string output, bool held)
    {
        var none = new[] { 0d, 0d, 0d, 1d };
        string node = s.Add(ours, "floatQ,floatQ,float");
        s.In("From", node, "a", none);
        s.In("To", node, "b", none);
        if (held)
        {
            string amount = s.Add("Clamp", "float,float,float");
            s.In("Lerp", amount, "value", Zero);
            s.Set(amount, "min", 0d);
            s.Set(amount, "max", 1d);
            s.Wire(amount, "result", node, "t");
        }
        else
        {
            s.In("Lerp", node, "t", Zero);
        }
        s.Out("", node, output);
    }

    // every reader of a pack, or a pick or choice of packs, splits the point where it reads it so the carrier maps
    // to no node of ours. a point wired anywhere else has no target here
    private static void TangentCarrier(PackageNodeScope s)
    {
        if (!TangentTaken(s, s.Node, new HashSet<PackageNode>(), out string why))
            s.Fail(why);
    }

    private static bool TangentTaken(PackageNodeScope s, PackageNode node, HashSet<PackageNode> seen, out string why)
    {
        why = string.Empty;
        if (!seen.Add(node))
            return true;
        foreach (var (reader, _) in s.Index.Readers(node))
        {
            if (reader.Class is "ValueDisplay" or "ObjectDisplay" || TakesTangents(reader.Class))
                continue;
            if (CarriesTangents(reader))
            {
                if (!TangentTaken(s, reader, seen, out why))
                    return false;
                continue;
            }
            why = $"its tangent point goes on to {reader.Class}; only Cubic Lerp and Bezier Curve take one here, as a value and a tangent";
            return false;
        }
        return true;
    }

    private static bool TakesTangents(string cls) => cls.StartsWith("CubicLerp_", StringComparison.Ordinal)
        || cls.StartsWith("BezierCurve_", StringComparison.Ordinal) || cls.StartsWith("MultiCubicLerp_", StringComparison.Ordinal)
        || cls.StartsWith("MultiBezierCurve_", StringComparison.Ordinal);

    private static bool CarriesTangents(PackageNode node) => node.Class.StartsWith("PackTangentPoint", StringComparison.Ordinal)
        || (node.Class is "ValueRelay" or "ContinuouslyChangingValueRelay" or "ValueMultiplex" or "ValueConditional"
            && node.Args.Count > 0 && IsTangentPoint(node.Args[0]));

    // tangent point as two of our ports, unwired = zero point with a zero tangent
    private static bool Split(PackageNodeScope s, PackageNode from, string? id, string type, bool linear,
        (string Node, string Port) value, (string Node, string Port) tangent, int depth = 0)
    {
        if (id == null)
        {
            s.Set(value.Node, value.Port, Zero);
            s.Set(tangent.Node, tangent.Port, Zero);
            return true;
        }
        if (depth > 32 || !s.Index.TryNode(id, out var node, out var member))
        {
            s.Fail("its tangent point comes from something that is no node of the package");
            return false;
        }
        if (node.Class is "ValueRelay" or "ContinuouslyChangingValueRelay")
            return Split(s, node, node.Ref("Input"), type, linear, value, tangent, depth + 1);
        if (node.Class.StartsWith("PackTangentPoint", StringComparison.Ordinal) && member.Length == 0)
        {
            Into(s, node, node.Ref("Value"), value, linear);
            Into(s, node, node.Ref("Tangent"), tangent, linear);
            return true;
        }
        if (node.Class == "ValueMultiplex" && member == "Output")
        {
            var entries = node.Refs("Inputs");
            int count = System.Math.Max(entries.Count, 2);
            if (count > 16)
            {
                s.Fail("its tangent points are picked from more than 16");
                return false;
            }
            string pickValue = s.Add("Select", PickSignature(type, count));
            string pickTangent = s.Add("Select", PickSignature(type, count));
            s.InRef(node, node.Ref("Index"), pickValue, "index", Zero);
            s.InRef(node, node.Ref("Index"), pickTangent, "index", Zero);
            for (int i = 0; i < count; i++)
            {
                if (!Split(s, node, i < entries.Count ? entries[i] : null, type, linear, (pickValue, Lettered(i)), (pickTangent, Lettered(i)), depth + 1))
                    return false;
            }
            s.Wire(pickValue, "result", value.Node, value.Port);
            s.Wire(pickTangent, "result", tangent.Node, tangent.Port);
            return true;
        }
        if (node.Class == "ValueConditional" && member.Length == 0)
        {
            string chooseValue = s.Add("Conditional", type);
            string chooseTangent = s.Add("Conditional", type);
            s.InRef(node, node.Ref("Condition"), chooseValue, "condition", Zero);
            s.InRef(node, node.Ref("Condition"), chooseTangent, "condition", Zero);
            if (!Split(s, node, node.Ref("OnTrue"), type, linear, (chooseValue, "whenTrue"), (chooseTangent, "whenTrue"), depth + 1)
                || !Split(s, node, node.Ref("OnFalse"), type, linear, (chooseValue, "whenFalse"), (chooseTangent, "whenFalse"), depth + 1))
                return false;
            s.Wire(chooseValue, "result", value.Node, value.Port);
            s.Wire(chooseTangent, "result", tangent.Node, tangent.Port);
            return true;
        }
        s.Fail($"its tangent point comes from {node.Class}, which carries none here");
        return false;
    }

    private static void Into(PackageNodeScope s, PackageNode from, string? id, (string Node, string Port) to, bool linear)
    {
        if (!linear)
        {
            s.InRef(from, id, to.Node, to.Port, Zero);
            return;
        }
        string lin = s.Add("ColorToLinear", "colorHDR");
        s.InRef(from, id, lin, "value", Zero);
        s.Wire(lin, "color", to.Node, to.Port);
    }

    // clamp at the end entries and interpolate adjacent entries by the fractional index - xlinka
    private static List<(string Node, string Port)>? Spans(PackageNodeScope s, int count, (string Port, string Type)[] outputs,
        Func<int, (string Node, string Port), string?> make)
    {
        var spans = new List<string>();
        for (int k = 0; k < count - 1; k++)
        {
            string past = s.Add("Subtract", "float,float");
            s.In("Lerp", past, "a", Zero);
            s.Set(past, "b", (double)k);
            string within = s.Add("Clamp", "float,float,float");
            s.Wire(past, "result", within, "value");
            s.Set(within, "min", 0d);
            s.Set(within, "max", 1d);
            if (make(k, (within, "result")) is not { } span)
                return null;
            spans.Add(span);
        }
        var results = new List<(string Node, string Port)>();
        if (spans.Count == 1)
        {
            foreach (var (port, _) in outputs)
                results.Add((spans[0], port));
            return results;
        }
        if (spans.Count > 16)
        {
            s.Fail("it walks a list of more than 17 entries");
            return null;
        }
        string down = s.Add("FloorToInt", "float");
        s.In("Lerp", down, "value", Zero);
        string which = s.Add("Clamp", "int,int,int");
        s.Wire(down, "result", which, "value");
        s.Set(which, "min", 0d);
        s.Set(which, "max", (double)(spans.Count - 1));
        foreach (var (port, type) in outputs)
        {
            string pick = s.Add("Select", PickSignature(type, spans.Count));
            s.Wire(which, "result", pick, "index");
            for (int k = 0; k < spans.Count; k++)
                s.Wire(spans[k], port, pick, Lettered(k));
            results.Add((pick, "result"));
        }
        return results;
    }

    // a pick of 2 with the index held at 0
    private static string First(PackageNodeScope s, string type)
    {
        string pick = s.Add("Select", PickSignature(type, 2));
        s.Set(pick, "index", 0d);
        s.Set(pick, "b", Zero);
        return pick;
    }

    private static void ValueWalk(PackageNodeScope s, string type, bool linear, string blend, string a, string b, string amount, string output)
    {
        var entries = s.Node.Refs("Operands");
        if (entries.Count == 0)
        {
            s.OutConstant("", type == "floatQ" ? new[] { 0d, 0d, 0d, 0d } : Fill(type, 0d));
            return;
        }
        var none = type == "floatQ" ? new[] { 0d, 0d, 0d, 1d } : (object)Zero;
        if (entries.Count == 1)
        {
            string only = First(s, type);
            InEntry(s, linear, 0, only, "a", none);
            OutColor(s, linear, "", only, "result");
            return;
        }
        string signature = blend == "Slerp" || type == "floatQ" ? $"{type},{type},float" : BlendSignature(type);
        var results = Spans(s, entries.Count, new[] { (output, type) }, (k, t) =>
        {
            string node = s.Add(blend, signature);
            InEntry(s, linear, k, node, a, none);
            InEntry(s, linear, k + 1, node, b, none);
            s.Wire(t.Node, t.Port, node, amount);
            return node;
        });
        if (results != null)
            OutColor(s, linear, "", results[0].Node, results[0].Port);
    }

    private static void InEntry(PackageNodeScope s, bool linear, int entry, string node, string port, object unwired)
    {
        if (!linear)
        {
            s.InAt("Operands", entry, node, port, unwired);
            return;
        }
        string lin = s.Add("ColorToLinear", "colorHDR");
        s.InAt("Operands", entry, lin, "value", unwired);
        s.Wire(lin, "color", node, port);
    }

    private static void TangentWalk(PackageNodeScope s, string type, string blend, string fromTangent, string toTangent,
        params (string Theirs, string Ours)[] outputs)
    {
        bool lin = InLinear(s);
        var entries = s.Node.Refs("Operands");
        if (entries.Count == 0)
        {
            foreach (var (theirs, _) in outputs)
                s.OutConstant(theirs, Fill(type, 0d));
            return;
        }
        if (entries.Count == 1)
        {
            // one point, its value, and the curve holds still on it
            string value = First(s, type);
            string unused = First(s, type);
            if (!Split(s, s.Node, entries[0], type, lin, (value, "a"), (unused, "a")))
                return;
            OutColor(s, lin, outputs[0].Theirs, value, "result");
            for (int i = 1; i < outputs.Length; i++)
                s.OutConstant(outputs[i].Theirs, Fill(type, 0d));
            return;
        }
        var ports = new (string Port, string Type)[outputs.Length];
        for (int i = 0; i < outputs.Length; i++)
            ports[i] = (outputs[i].Ours, type);
        var results = Spans(s, entries.Count, ports, (k, t) =>
        {
            string node = s.Add(blend, CurveSignature(type));
            if (!Split(s, s.Node, entries[k], type, lin, (node, "from"), (node, fromTangent))
                || !Split(s, s.Node, entries[k + 1], type, lin, (node, "to"), (node, toTangent)))
                return null;
            s.Wire(t.Node, t.Port, node, "t");
            return node;
        });
        if (results == null)
            return;
        for (int i = 0; i < outputs.Length; i++)
            OutColor(s, lin, outputs[i].Theirs, results[i].Node, results[i].Port);
    }

    // sum over count, none gives zero. ColorX sums in linear from the zero colour
    private static void Average(PackageNodeScope s, string[] t)
    {
        string type = t[0];
        bool lin = InLinear(s);
        var entries = s.Node.Refs("Operands");
        if (entries.Count == 0)
        {
            s.OutConstant("", Fill(type, 0d));
            return;
        }
        string? sum = null;
        if (entries.Count == 1)
        {
            sum = First(s, type);
            InEntry(s, lin, 0, sum, "a", Zero);
        }
        // an Add takes 16 at most, so a longer list runs on from the sum so far
        for (int at = 0; at < entries.Count && entries.Count > 1;)
        {
            int take = System.Math.Min(entries.Count - at, sum == null ? 16 : 15);
            string add = s.Add("Add", string.Join(",", Repeat(type, take + (sum == null ? 0 : 1))));
            int port = 0;
            if (sum != null)
                s.Wire(sum, "result", add, Lettered(port++));
            for (int i = 0; i < take; i++)
                InEntry(s, lin, at + i, add, Lettered(port++), Zero);
            at += take;
            sum = add;
        }
        string mean = s.Add("Divide", Scalar(type) ? $"{type},{type}" : $"{type},float");
        s.Wire(sum!, "result", mean, "a");
        s.Set(mean, "b", (double)entries.Count);
        OutColor(s, lin, "", mean, "result");
    }
}
