// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using Lumora.Script;

namespace Lumora.Core.Assets.Interop;

// small integer lanes wrap after arithmetic and unsigned lanes need unsigned ordering
// integer clamps exclude max and color32 arithmetic clamps each byte to 0..255 - xlinka
internal static partial class PackageNodeTable
{
    private static void LanesGeneric()
    {
        Carried("ValueLerp", (s, k) => k is { Small: true } ? Snap(s) : s.Node.Args[0] == "color32" && Blend32(s, true));
        Carried("ValueLerpUnclamped", (s, k) => k is { Small: true } ? Snap(s) : s.Node.Args[0] == "color32" && Blend32(s, false));
        Carried("ValueDiv", (s, k) => Quotient(s, k, false));
        Carried("ValueMod", (s, k) => Quotient(s, k, true));
        Carried("ValueMin", (s, k) => k is { High: true, Vector: true } kind && Least(s, kind, false));
        Carried("ValueMax", (s, k) => k is { High: true, Vector: true } kind && Least(s, kind, true));
        Carried("ValueMinMulti", (s, k) => k is { High: true, Vector: true } kind && LeastOfMany(s, kind, false));
        Carried("ValueMaxMulti", (s, k) => k is { High: true, Vector: true } kind && LeastOfMany(s, kind, true));
        // on purpose for every whole number type, carried or not. the packages clamp gives max - 1 at or past max
        // fuck knows why, ours gives max
        if (TryGet("ValueClamp", out var clamp))
        {
            On("ValueClamp", s =>
            {
                string? their = s.Node.Args.Count > 0 ? s.Node.Args[0] : null;
                if (their == "color32")
                    Clamp32(s);
                else if (their != null && Carry.Of(their) is { } whole)
                    WholeClamp(s, whole);
                else
                    clamp(s);
            });
        }
        Carried("ValueRepeat", (s, k) => k is { High: true, Vector: true } kind && UnsignedRepeat(s, kind));
        foreach (var (cls, op) in new[] { ("ValueAdd", "Add"), ("ValueSub", "Subtract"), ("ValueMul", "Multiply") })
        {
            string o = op;
            Carried(cls, (s, _) => s.Node.Args[0] == "color32" && Bytewise(s, o));
        }
        foreach (var (cls, op) in new[] { ("ValueAddMulti", "Add"), ("ValueSubMulti", "Subtract"), ("ValueMulMulti", "Multiply") })
        {
            string o = op;
            Carried(cls, (s, _) => s.Node.Args[0] == "color32" && BytewiseMany(s, o));
        }
        // on purpose for every float and int vector, carried or not, a plain 1 fits no vector port and the script wont compile
        VectorOne("ValueDec", "N", "Subtract", oneFirst: false);
        VectorOne("ValueOneMinus", "X", "Subtract", oneFirst: true);
        VectorOne("ValueReciprocal", "N", "Divide", oneFirst: true);
        foreach (var cls in new[] { "ValueAdd", "ValueSub", "ValueMul", "ValueNegate", "ValueInc", "ValueSquare", "ValueCube",
            "ValueAddMulti", "ValueSubMulti", "ValueMulMulti" })
            WrapSmall(cls);
        // work byte sbyte short and ushort values as ints then wrap to the original width - xlinka
        foreach (var (cls, node, unit, wraps) in new[]
        {
            ("ValueAdd", "Add", 0d, true), ("ValueSub", "Subtract", 0d, true), ("ValueMul", "Multiply", 1d, true),
            ("ValueDiv", "Divide", 1d, true), ("ValueMod", "Remainder", 0d, true),
            ("ValueMin", "Min", 0d, false), ("ValueMax", "Max", 0d, false),
            ("ValueLessThan", "LessThan", 0d, false), ("ValueLessOrEqual", "LessOrEqual", 0d, false),
            ("ValueGreaterThan", "GreaterThan", 0d, false), ("ValueGreaterOrEqual", "GreaterOrEqual", 0d, false),
        })
        {
            string n = node;
            double u = unit;
            bool w = wraps;
            SmallNumber(cls, s =>
            {
                string ours = s.Add(n, "int,int");
                s.In("A", ours, "a", u);
                s.In("B", ours, "b", u);
                if (w)
                    return (ours, "result");
                s.Out("", ours, "result");
                return null;
            });
        }
        // lerp stays between the ends so never out of range. halves round to even here, away from zero in the package
        SmallNumber("ValueLerp", s =>
        {
            string lerp = s.Add("Lerp", "int,int,float");
            s.In("From", lerp, "a", 0d);
            s.In("To", lerp, "b", 0d);
            string held = s.Add("Clamp", "float,float,float");
            s.In("Lerp", held, "value", 0d);
            s.Set(held, "min", 0d);
            s.Set(held, "max", 1d);
            s.Wire(held, "result", lerp, "t");
            s.Out("", lerp, "result");
            return null;
        });
        foreach (var (cls, node, step) in new[] { ("ValueNegate", "Negate", 0d), ("ValueInc", "Add", 1d), ("ValueDec", "Subtract", 1d) })
        {
            string n = node;
            double d = step;
            SmallNumber(cls, s =>
            {
                string ours = s.Add(n, n == "Negate" ? "int" : "int,int");
                s.In("N", ours, n == "Negate" ? "value" : "a", 0d);
                if (n != "Negate")
                    s.Set(ours, "b", d);
                return (ours, "result");
            });
        }
    }

    // runs before the existing handler, for single small int types. build returns the int to wrap back, or null when
    // it set the output itself like a flag
    private static void SmallNumber(string cls, Func<PackageNodeScope, (string Node, string Port)?> build)
    {
        TryGet(cls, out var before);
        On(cls, s =>
        {
            if (s.Node.Args.Count == 0 || Carry.Of(s.Node.Args[0]) is not { Small: true, Vector: false } k)
            {
                if (before != null)
                    before(s);
                else
                    s.Fail("its type has no counterpart here");
                return;
            }
            var result = build(s);
            if (result is { } value)
            {
                var (node, port) = Carry.Wrap(s, value, k);
                s.Out("", node, port);
            }
        });
    }

    // value with a 1 in every lane, oneFirst puts the 1 first. small lanes wrapped back after
    private static void VectorOne(string cls, string input, string node, bool oneFirst)
    {
        TryGet(cls, out var before);
        On(cls, s =>
        {
            if (s.Arg(0) is not ("float2" or "float3" or "float4" or "int2" or "int3" or "int4") || s.Arg(0) is not { } type)
            {
                if (before != null)
                    before(s);
                else
                    s.Fail("its type has no counterpart here");
                return;
            }
            string ours = s.Add(node, $"{type},{type}");
            s.In(input, ours, oneFirst ? "b" : "a", RawColor.Zero(type));
            s.Set(ours, oneFirst ? "a" : "b", Fill(type, 1d));
            var result = (ours, "result");
            if (Carry.Of(s.Node.Args[0]) is { Small: true } k)
                result = Carry.Wrap(s, result, k);
            s.Out("", result.Item1, result.Item2);
        });
    }

    // the package has no sums or products of small int vectors, so no package holds one. a node made anyway gets the
    // answer wrapped into the lane type's range, like its casts
    private static void WrapSmall(string cls)
    {
        if (!TryGet(cls, out var before))
            return;
        On(cls, s =>
        {
            before(s);
            if (s.Failed || s.Node.Args.Count == 0 || Carry.Of(s.Node.Args[0]) is not { Small: true, Vector: true } k)
                return;
            if (s.Writer.OutputOf(s.Node, "") is PackageGraphWriter.Port port)
            {
                var (node, output) = Carry.Wrap(s, (port.Node, port.Name), k);
                s.Out("", node, output);
            }
        });
    }

    // build runs before the existing handler and returns true if it took the node
    // k is the carried int kind of the nodes type, null for anything else, color32 included
    private static void Carried(string cls, Func<PackageNodeScope, Carry.Kind?, bool> build)
    {
        TryGet(cls, out var before);
        On(cls, s =>
        {
            if (s.Node.Args.Count > 0)
            {
                var k = Carry.Of(s.Node.Args[0]);
                if (k is { Vector: false } || k is { Elem: "int" })
                    k = null;
                if ((k != null || s.Node.Args[0] == "color32") && build(s, k))
                    return;
            }
            if (before != null)
                before(s);
            else
                s.Fail("its type has no counterpart here");
        });
    }

    // small int vectors snap from one end to the other at halfway
    private static bool Snap(PackageNodeScope s)
    {
        string type = s.Arg(0)!;
        string half = s.Add("LessThan", "float,float");
        s.In("Lerp", half, "a", 0d);
        s.Set(half, "b", 0.5d);
        string pick = s.Add("Conditional", type);
        s.Wire(half, "result", pick, "condition");
        s.In("From", pick, "whenTrue", GraphValue.Null);
        s.In("To", pick, "whenFalse", GraphValue.Null);
        s.Out("", pick, "result");
        return true;
    }

    // each byte blended as float, halves round away from zero, clamped 0..255
    // clamped variant sticks to its ends at or past 0 and 1
    private static bool Blend32(PackageNodeScope s, bool clamped)
    {
        var from = Carry.Bytes(s, Carry.Input(s, "From", Zero32));
        var to = Carry.Bytes(s, Carry.Input(s, "To", Zero32));
        string a = s.Add("ToFloat", "int4"), b = s.Add("ToFloat", "int4");
        s.Wire(from.Node, from.Port, a, "value");
        s.Wire(to.Node, to.Port, b, "value");
        string rest = s.Add("Subtract", "float,float");
        s.Set(rest, "a", 1d);
        s.In("Lerp", rest, "b", 0d);
        string first = s.Add("Multiply", "float4,float");
        s.Wire(a, "result", first, "a");
        s.Wire(rest, "result", first, "b");
        string second = s.Add("Multiply", "float4,float");
        s.Wire(b, "result", second, "a");
        s.In("Lerp", second, "b", 0d);
        string sum = s.Add("Add", "float4,float4");
        s.Wire(first, "result", sum, "a");
        s.Wire(second, "result", sum, "b");
        string half = s.Add("Add", "float4,float4");
        s.Wire(sum, "result", half, "a");
        s.Set(half, "b", new[] { 0.5d, 0.5d, 0.5d, 0.5d });
        string whole = s.Add("FloorToInt", "float4");
        s.Wire(half, "result", whole, "value");
        var held = HeldBytes(s, (whole, "result"));
        var color = Carry.FromBytes(s, Carry.From(s, held));
        if (!clamped)
        {
            s.Out("", color.Node, color.Port);
            return true;
        }
        string atEnd = s.Add("GreaterOrEqual", "float,float");
        s.In("Lerp", atEnd, "a", 0d);
        s.Set(atEnd, "b", 1d);
        string toEnd = s.Add("Conditional", "color");
        s.Wire(atEnd, "result", toEnd, "condition");
        s.In("To", toEnd, "whenTrue", Zero32);
        s.Wire(color.Node, color.Port, toEnd, "whenFalse");
        string atStart = s.Add("LessOrEqual", "float,float");
        s.In("Lerp", atStart, "a", 0d);
        s.Set(atStart, "b", 0d);
        string toStart = s.Add("Conditional", "color");
        s.Wire(atStart, "result", toStart, "condition");
        s.In("From", toStart, "whenTrue", Zero32);
        s.Wire(toEnd, "result", toStart, "whenFalse");
        s.Out("", toStart, "result");
        return true;
    }

    private static (string Node, string Port) HeldBytes(PackageNodeScope s, (string Node, string Port) bytes)
    {
        string held = s.Add("Clamp", "int4,int4,int4");
        s.Wire(bytes.Node, bytes.Port, held, "value");
        s.Set(held, "min", new[] { 0d, 0d, 0d, 0d });
        s.Set(held, "max", new[] { 255d, 255d, 255d, 255d });
        return (held, "result");
    }

    // any zero divisor returns a zero vector
    // unsigned lanes divide unsigned and color32 divides as bytes
    // unwired quotient is 1 / 1 and remainder is 0 by 0 - xlinka
    private static bool Quotient(PackageNodeScope s, Carry.Kind? k, bool rest)
    {
        string node = rest ? "Remainder" : "Divide";
        if (s.Node.Args[0] == "color32")
        {
            var bytesUnwired = rest ? Zero32 : White32;
            var a = Carry.Bytes(s, Carry.Input(s, "A", bytesUnwired));
            var b = Carry.Bytes(s, Carry.Input(s, "B", bytesUnwired));
            string op = s.Add(node, "int4,int4");
            s.Wire(a.Node, a.Port, op, "a");
            s.Wire(b.Node, b.Port, op, "b");
            var answer = Carry.FromBytes(s, Carry.From(s, op, "result"));
            string zero = s.Add("EqualPerLane", "int4,int4");
            s.Wire(b.Node, b.Port, zero, "a");
            s.Set(zero, "b", Zero32);
            return Guard(s, "color", (zero, "result"), 4, answer, Zero32);
        }
        if (k is not { Wide: true, Vector: true } kind)
            return false;
        object unwired = Carry.Fill(kind, rest ? 0d : 1d);
        (string Node, string Port) result;
        if (kind.High)
        {
            var operands = new List<(Action<string, string>, bool)> { (Carry.Input(s, "A", unwired), true), (Carry.Input(s, "B", unwired), true) };
            result = Carry.PerLane(s, kind, operands, f =>
            {
                string op = s.Add(node, $"{kind.Elem},{kind.Elem}");
                f[0](op, "a");
                f[1](op, "b");
                return (op, "result");
            });
        }
        else
        {
            string op = s.Add(node, $"{kind.Ours},{kind.Ours}");
            s.In("A", op, "a", unwired);
            s.In("B", op, "b", unwired);
            result = (op, "result");
        }
        string lanes = s.Add("EqualPerLane", $"{kind.Ours},{kind.Ours}");
        s.In("B", lanes, "a", unwired);
        s.Set(lanes, "b", Carry.Fill(kind, 0d));
        return Guard(s, kind.Ours, (lanes, "result"), kind.Count, result, Carry.Fill(kind, 0d));
    }

    private static readonly double[] White32 = { Carry.Channel(255), Carry.Channel(255), Carry.Channel(255), Carry.Channel(255) };

    // zero value when any lane flag is set
    private static bool Guard(PackageNodeScope s, string type, (string Node, string Port) flags, int count, (string Node, string Port) result, object zero)
    {
        string any = s.Add("Any", "bool" + count);
        s.Wire(flags.Node, flags.Port, any, "value");
        string pick = s.Add("Conditional", type);
        s.Wire(any, "result", pick, "condition");
        s.Set(pick, "whenTrue", zero);
        s.Wire(result.Node, result.Port, pick, "whenFalse");
        s.Out("", pick, "result");
        return true;
    }

    // per lane min or max of two uint/ulong vectors in unsigned order
    private static bool Least(PackageNodeScope s, Carry.Kind k, bool most)
    {
        object zero = Carry.Fill(k, 0d);
        var (node, port) = LeastOf(s, k, Carry.Input(s, "A", zero), Carry.Input(s, "B", zero), most);
        s.Out("", node, port);
        return true;
    }

    private static (string Node, string Port) LeastOf(PackageNodeScope s, Carry.Kind k, Action<string, string> a, Action<string, string> b, bool most)
    {
        string less = s.Add("LessThanPerLane", $"{k.Ours},{k.Ours}");
        Carry.Order(s, a, k)(less, "a");
        Carry.Order(s, b, k)(less, "b");
        string mask = s.Add("Mask", $"bool{k.Count},{k.Ours},{k.Ours}");
        s.Wire(less, "result", mask, "mask");
        (most ? b : a)(mask, "whenTrue");
        (most ? a : b)(mask, "whenFalse");
        return (mask, "result");
    }

    // operands left to right, none gives zero
    private static bool LeastOfMany(PackageNodeScope s, Carry.Kind k, bool most)
    {
        int count = s.Node.Refs("Operands").Count;
        if (count == 0)
        {
            s.OutConstant("", GraphValue.Of((double[])Carry.Fill(k, 0d)));
            return true;
        }
        object zero = Carry.Fill(k, 0d);
        Action<string, string> Entry(int at) => (n, p) => s.InAt("Operands", at, n, p, zero);
        var last = Carry.Relay(s, k.Ours, Entry(0));
        for (int i = 1; i < count; i++)
            last = LeastOf(s, k, Carry.From(s, last), Entry(i), most);
        s.Out("", last.Node, last.Port);
        return true;
    }

    // integer clamp excludes max and uses unsigned ordering where needed
    // small lanes wrap afterwards so max 0 produces the largest value - xlinka
    private static bool WholeClamp(PackageNodeScope s, Carry.Kind k)
    {
        if (!k.Vector)
        {
            string w = k.Small ? "int" : k.Elem;
            string below1 = s.Add("LessThan", $"{w},{w}");
            s.In("Value", below1, "a", 0d);
            s.In("Min", below1, "b", 0d);
            string atTop1 = s.Add("GreaterOrEqual", $"{w},{w}");
            s.In("Value", atTop1, "a", 0d);
            s.In("Max", atTop1, "b", 0d);
            string top1 = s.Add("Subtract", $"{w},{w}");
            s.In("Max", top1, "a", 0d);
            s.Set(top1, "b", 1d);
            string kept1 = s.Add("Conditional", w);
            s.Wire(atTop1, "result", kept1, "condition");
            s.Wire(top1, "result", kept1, "whenTrue");
            s.In("Value", kept1, "whenFalse", 0d);
            string held1 = s.Add("Conditional", w);
            s.Wire(below1, "result", held1, "condition");
            s.In("Min", held1, "whenTrue", 0d);
            s.Wire(kept1, "result", held1, "whenFalse");
            var (node1, port1) = Carry.Wrap(s, (held1, "result"), k);
            s.Out("", node1, port1);
            return true;
        }
        object zero = Carry.Fill(k, 0d);
        string t = k.Ours;
        var value = Carry.Input(s, "Value", zero);
        var min = Carry.Input(s, "Min", zero);
        var max = Carry.Input(s, "Max", zero);
        string below = s.Add("LessThanPerLane", $"{t},{t}");
        Carry.Order(s, value, k)(below, "a");
        Carry.Order(s, min, k)(below, "b");
        string atTop = s.Add("GreaterOrEqualPerLane", $"{t},{t}");
        Carry.Order(s, value, k)(atTop, "a");
        Carry.Order(s, max, k)(atTop, "b");
        string top = s.Add("Subtract", $"{t},{t}");
        max(top, "a");
        s.Set(top, "b", Carry.Fill(k, 1d));
        string kept = s.Add("Mask", $"bool{k.Count},{t},{t}");
        s.Wire(atTop, "result", kept, "mask");
        s.Wire(top, "result", kept, "whenTrue");
        value(kept, "whenFalse");
        string held = s.Add("Mask", $"bool{k.Count},{t},{t}");
        s.Wire(below, "result", held, "mask");
        min(held, "whenTrue");
        s.Wire(kept, "result", held, "whenFalse");
        var (node, port) = Carry.Wrap(s, (held, "result"), k);
        s.Out("", node, port);
        return true;
    }

    // color32, each byte by the same clamp rule
    private static bool Clamp32(PackageNodeScope s)
    {
        var value = Carry.Bytes(s, Carry.Input(s, "Value", Zero32));
        var min = Carry.Bytes(s, Carry.Input(s, "Min", Zero32));
        var max = Carry.Bytes(s, Carry.Input(s, "Max", Zero32));
        string below = s.Add("LessThanPerLane", "int4,int4");
        s.Wire(value.Node, value.Port, below, "a");
        s.Wire(min.Node, min.Port, below, "b");
        string atTop = s.Add("GreaterOrEqualPerLane", "int4,int4");
        s.Wire(value.Node, value.Port, atTop, "a");
        s.Wire(max.Node, max.Port, atTop, "b");
        string top = s.Add("Subtract", "int4,int4");
        s.Wire(max.Node, max.Port, top, "a");
        s.Set(top, "b", new[] { 1d, 1d, 1d, 1d });
        string kept = s.Add("Mask", "bool4,int4,int4");
        s.Wire(atTop, "result", kept, "mask");
        s.Wire(top, "result", kept, "whenTrue");
        s.Wire(value.Node, value.Port, kept, "whenFalse");
        string held = s.Add("Mask", "bool4,int4,int4");
        s.Wire(below, "result", held, "mask");
        s.Wire(min.Node, min.Port, held, "whenTrue");
        s.Wire(kept, "result", held, "whenFalse");
        // a max of 0 gives -1, which the package's byte cast turns into 255
        string wrapped = s.Add("Repeat", "int4,int");
        s.Wire(held, "result", wrapped, "value");
        s.Set(wrapped, "length", 256d);
        var color = Carry.FromBytes(s, Carry.From(s, wrapped, "result"));
        s.Out("", color.Node, color.Port);
        return true;
    }

    // wraps each lane into 0..length, length included. length 0 gives 0, uint max leaves the value as is
    private static bool UnsignedRepeat(PackageNodeScope s, Carry.Kind k)
    {
        object zero = Carry.Fill(k, 0d);
        string d = k.Elem;
        var operands = new List<(Action<string, string>, bool)> { (Carry.Input(s, "N", zero), true), (Carry.Input(s, "Length", zero), true) };
        var result = Carry.PerLane(s, k, operands, f =>
        {
            string wider = s.Add("Add", $"{d},{d}");
            f[1](wider, "a");
            s.Set(wider, "b", 1d);
            string rest = s.Add("Remainder", $"{d},{d}");
            f[0](rest, "a");
            s.Wire(wider, "result", rest, "b");
            if (d != "uint")
                return (rest, "result");
            string largest = s.Add("IsEqual", "uint,uint");
            f[1](largest, "a");
            s.Set(largest, "b", 4294967295d);
            string pick = s.Add("Conditional", "uint");
            s.Wire(largest, "result", pick, "condition");
            f[0](pick, "whenTrue");
            s.Wire(rest, "result", pick, "whenFalse");
            return (pick, "result");
        });
        s.Out("", result.Node, result.Port);
        return true;
    }

    // color32 sums, differences and products per byte, clamped to 0..255
    private static bool Bytewise(PackageNodeScope s, string op)
    {
        object unwired = op == "Multiply" ? White32 : Zero32;
        var a = Carry.Bytes(s, Carry.Input(s, "A", unwired));
        var b = Carry.Bytes(s, Carry.Input(s, "B", unwired));
        var color = Carry.FromBytes(s, Carry.From(s, ByteOp(s, op, a, b)));
        s.Out("", color.Node, color.Port);
        return true;
    }

    private static (string Node, string Port) ByteOp(PackageNodeScope s, string op, (string Node, string Port) a, (string Node, string Port) b)
    {
        string node = s.Add(op, "int4,int4");
        s.Wire(a.Node, a.Port, node, "a");
        s.Wire(b.Node, b.Port, node, "b");
        return HeldBytes(s, (node, "result"));
    }

    // left to right, each step clamped to 0..255. no inputs = clear black, zero
    private static bool BytewiseMany(PackageNodeScope s, string op)
    {
        int count = s.Node.Refs("Inputs").Count;
        if (count == 0)
        {
            s.OutConstant("", GraphValue.Of(Zero32));
            return true;
        }
        object unwired = op == "Multiply" ? White32 : Zero32;
        (string Node, string Port) Entry(int at) => Carry.Bytes(s, (n, p) => s.InAt("Inputs", at, n, p, unwired));
        var last = Entry(0);
        for (int i = 1; i < count; i++)
            last = ByteOp(s, op, last, Entry(i));
        var color = Carry.FromBytes(s, Carry.From(s, last));
        s.Out("", color.Node, color.Port);
        return true;
    }
}
