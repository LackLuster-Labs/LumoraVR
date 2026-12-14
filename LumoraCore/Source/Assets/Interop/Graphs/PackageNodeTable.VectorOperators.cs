// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using Lumora.Script;

namespace Lumora.Core.Assets.Interop;

// wide integer lanes retain only the low 32 bits
// division ordering and float conversion must use each lanes signedness - xlinka
internal static partial class PackageNodeTable
{
    private static readonly string[] WideTokens = { "Long", "Uint", "Ulong" };

    // a foreach, so each handler keeps its own count
    private static readonly int[] LaneCounts = { 2, 3, 4 };

    private static void TailLanes()
    {
        LanesArithmetic();
        LanesBits();
        LanesOrder();
        LanesVectors();
        LanesMath();
        LanesColor32();
        LanesGeneric();
    }

    private static void Lane(string cls, Action<PackageNodeScope> handler)
    {
        if (!Has(cls))
            On(cls, handler);
    }

    private static Carry.Kind LaneKind(string token) => Carry.Of(token) ?? throw new ArgumentException(token);

    private static void LanesArithmetic()
    {
        foreach (var op in new[] { "Add", "Sub", "Mul", "Div" })
        {
            foreach (var w in WideTokens)
            {
                foreach (int n in LaneCounts)
                {
                    var k = LaneKind(w + n);
                    string o = op;
                    Lane($"{op}_{w}{n}_{w}", s => LaneMixed(s, o, k, false));
                    Lane($"{op}_{w}_{w}{n}", s => LaneMixed(s, o, k, true));
                }
            }
        }
    }

    // sums and products wrap to 32 bits and any zero divisor returns a zero vector - xlinka
    private static void LaneMixed(PackageNodeScope s, string op, Carry.Kind k, bool numberFirst)
    {
        string t = k.Ours;
        string wideIn = numberFirst ? "B" : "A", numberIn = numberFirst ? "A" : "B";
        double unit = op is "Mul" or "Div" ? 1d : 0d;
        object wideUnwired = Carry.Fill(k, unit);
        if (op == "Div")
        {
            var operands = new List<(Action<string, string>, bool)>
            {
                (Carry.Input(s, "A", numberFirst ? unit : wideUnwired), !numberFirst),
                (Carry.Input(s, "B", numberFirst ? wideUnwired : unit), numberFirst),
            };
            var quotient = Carry.PerLane(s, k, operands, f =>
            {
                string divide = s.Add("Divide", $"{k.Elem},{k.Elem}");
                f[0](divide, "a");
                f[1](divide, "b");
                return (divide, "result");
            });
            var (node, port) = ZeroWhereNoDivisor(s, k, quotient, "B", numberFirst, numberFirst ? wideUnwired : unit);
            s.Out("", node, port);
            return;
        }
        var lane = Carry.LaneOf(s, numberIn, k.Elem, unit);
        string ours;
        if (op == "Mul")
        {
            ours = s.Add("Multiply", numberFirst ? $"int,{t}" : $"{t},int");
            lane(ours, numberFirst ? "a" : "b");
        }
        else
        {
            ours = s.Add(op == "Add" ? "Add" : "Subtract", $"{t},{t}");
            string spread = s.Add("MakeVector", string.Join(",", Repeat("int", k.Count)));
            for (int i = 0; i < k.Count; i++)
                lane(spread, Carry.Xyzw[i]);
            s.Wire(spread, "vector", ours, numberFirst ? "a" : "b");
        }
        s.In(wideIn, ours, numberFirst ? "b" : "a", wideUnwired);
        s.Out("", ours, "result");
    }

    // a zero divisor in any lane returns the zero vector - xlinka
    private static (string Node, string Port) ZeroWhereNoDivisor(PackageNodeScope s, Carry.Kind k, (string Node, string Port) quotient,
        string divisor, bool vector, object unwired)
    {
        string zero;
        if (vector)
        {
            string lanes = s.Add("EqualPerLane", $"{k.Ours},{k.Ours}");
            s.In(divisor, lanes, "a", unwired);
            s.Set(lanes, "b", Carry.Fill(k, 0d));
            zero = s.Add("Any", "bool" + k.Count);
            s.Wire(lanes, "result", zero, "value");
        }
        else
        {
            zero = s.Add("IsEqual", $"{k.Elem},{k.Elem}");
            s.In(divisor, zero, "a", unwired);
            s.Set(zero, "b", 0d);
        }
        string pick = s.Add("Conditional", k.Ours);
        s.Wire(zero, "result", pick, "condition");
        s.Set(pick, "whenTrue", Carry.Fill(k, 0d));
        s.Wire(quotient.Node, quotient.Port, pick, "whenFalse");
        return (pick, "result");
    }

    private static void LanesBits()
    {
        foreach (var w in WideTokens)
        {
            foreach (int n in LaneCounts)
            {
                var k = LaneKind(w + n);
                foreach (var op in new[] { "AND", "OR", "XOR", "NAND", "NOR", "XNOR" })
                {
                    string o = op;
                    Lane($"{op}_{w}{n}", s => BitPair(s, o, k));
                    Lane($"{op}_Multi_{w}{n}", s => BitMany(s, o, k));
                }
                Lane($"NOT_{w}{n}", s =>
                {
                    var (node, port) = LaneComplement(s, Carry.Input(s, "A", Carry.Fill(k, 0d)), k);
                    s.Out("", node, port);
                });
            }
        }
    }

    private static string BitNode(string op) => op switch
    {
        "AND" or "NAND" => "And",
        "OR" or "NOR" => "Or",
        _ => "Xor",
    };

    // complement in one step, -1 minus the lane
    private static (string Node, string Port) LaneComplement(PackageNodeScope s, Action<string, string> value, Carry.Kind k)
    {
        string flip = s.Add("Subtract", $"{k.Ours},{k.Ours}");
        s.Set(flip, "a", Carry.Fill(k, -1d));
        value(flip, "b");
        return (flip, "result");
    }

    // per lane on the low 32 bits, the packages bit ops keep them as is
    // unwired = all bits set for AND and NAND, zero for the rest
    private static void BitPair(PackageNodeScope s, string op, Carry.Kind k)
    {
        object unwired = Carry.Fill(k, op is "AND" or "NAND" ? -1d : 0d);
        string a = s.Add("SplitVector", k.Ours), b = s.Add("SplitVector", k.Ours);
        s.In("A", a, "vector", unwired);
        s.In("B", b, "vector", unwired);
        string make = s.Add("MakeVector", string.Join(",", Repeat("int", k.Count)));
        for (int i = 0; i < k.Count; i++)
        {
            string lane = s.Add(BitNode(op), "int,int");
            s.Wire(a, Carry.Xyzw[i], lane, "a");
            s.Wire(b, Carry.Xyzw[i], lane, "b");
            s.Wire(lane, "result", make, Carry.Xyzw[i]);
        }
        var result = (make, "vector");
        if (op is "NAND" or "NOR" or "XNOR")
            result = LaneComplement(s, Carry.From(s, make, "vector"), k);
        s.Out("", result.Item1, result.Item2);
    }

    // operands left to right. no operands = zero, or all bits set for the negated ops
    // unwired entry = all bits set for AND, zero for the rest
    private static void BitMany(PackageNodeScope s, string op, Carry.Kind k)
    {
        bool negate = op is "NAND" or "NOR" or "XNOR";
        int count = s.Node.Refs("Operands").Count;
        if (count == 0)
        {
            s.OutConstant("", GraphValue.Of((double[])Carry.Fill(k, negate ? -1d : 0d)));
            return;
        }
        object unwired = Carry.Fill(k, op == "AND" ? -1d : 0d);
        var splits = new string[count];
        for (int i = 0; i < count; i++)
        {
            splits[i] = s.Add("SplitVector", k.Ours);
            s.InAt("Operands", i, splits[i], "vector", unwired);
        }
        string make = s.Add("MakeVector", string.Join(",", Repeat("int", k.Count)));
        for (int lane = 0; lane < k.Count; lane++)
        {
            string from = Carry.Xyzw[lane];
            var (node, port) = (splits[0], from);
            for (int i = 1; i < count; i++)
            {
                string step = s.Add(BitNode(op), "int,int");
                s.Wire(node, port, step, "a");
                s.Wire(splits[i], from, step, "b");
                (node, port) = (step, "result");
            }
            s.Wire(node, port, make, from);
        }
        var result = (make, "vector");
        if (negate)
            result = LaneComplement(s, Carry.From(s, make, "vector"), k);
        s.Out("", result.Item1, result.Item2);
    }

    private static void LanesOrder()
    {
        foreach (var op in new[] { "LessThan", "LessOrEqual", "GreaterThan", "GreaterOrEqual" })
        {
            foreach (var w in WideTokens)
            {
                foreach (int n in LaneCounts)
                {
                    var k = LaneKind(w + n);
                    string node = op + "PerLane";
                    Lane($"{op}_{w}{n}", s =>
                    {
                        string compare = s.Add(node, $"{k.Ours},{k.Ours}");
                        Carry.Order(s, Carry.Input(s, "A", Carry.Fill(k, 0d)), k)(compare, "a");
                        Carry.Order(s, Carry.Input(s, "B", Carry.Fill(k, 0d)), k)(compare, "b");
                        s.Out("", compare, "result");
                    });
                }
            }
            string per = op + "PerLane";
            // b / 255 keeps the byte order, so the carried channels compare directly
            Lane($"{op}_Color32", s =>
            {
                string compare = s.Add(per, "float4,float4");
                var a = Carry.Channels(s, Carry.Input(s, "A", Zero32));
                s.Wire(a.Node, a.Port, compare, "a");
                var b = Carry.Channels(s, Carry.Input(s, "B", Zero32));
                s.Wire(b.Node, b.Port, compare, "b");
                s.Out("", compare, "result");
            });
        }
    }

    private static readonly double[] Zero32 = { 0d, 0d, 0d, 0d };

    private static void LanesVectors()
    {
        foreach (var w in WideTokens)
        {
            foreach (int n in LaneCounts)
            {
                var k = LaneKind(w + n);
                object zero = Carry.Fill(k, 0d);
                string f = "float" + n;
                Lane($"Dot_{w}{n}", s =>
                {
                    string dot = s.Add("Dot", $"{f},{f}");
                    var a = Carry.Floats(s, Carry.Input(s, "A", zero), k);
                    s.Wire(a.Node, a.Port, dot, "a");
                    var b = Carry.Floats(s, Carry.Input(s, "B", zero), k);
                    s.Wire(b.Node, b.Port, dot, "b");
                    s.Out("", dot, "result");
                });
                Lane($"SqrMagnitude_{w}{n}", s =>
                {
                    string dot = s.Add("Dot", $"{f},{f}");
                    var a = Carry.Floats(s, Carry.Input(s, "A", zero), k);
                    s.Wire(a.Node, a.Port, dot, "a");
                    s.Wire(a.Node, a.Port, dot, "b");
                    s.Out("", dot, "result");
                });
                Lane($"Magnitude_{w}{n}", s =>
                {
                    string length = s.Add("VectorLength", f);
                    var a = Carry.Floats(s, Carry.Input(s, "A", zero), k);
                    s.Wire(a.Node, a.Port, length, "vector");
                    s.Out("", length, "length");
                });
                Lane($"Angle_{w}{n}", s => LaneAngle(s, k));
                Lane($"Mask_{w}{n}", s =>
                {
                    string mask = s.Add("Mask", $"bool{n},{k.Ours},{k.Ours}");
                    s.In("Mask", mask, "mask");
                    s.In("OnTrue", mask, "whenTrue", zero);
                    s.In("OnFalse", mask, "whenFalse", zero);
                    s.Out("", mask, "result");
                });
            }
        }
        foreach (var t in new[] { "Byte", "Sbyte", "Short", "Ushort", "Long", "Uint", "Ulong" })
        {
            foreach (int n in LaneCounts)
            {
                var k = LaneKind(t + n);
                Lane($"Pack_{t}{n}", s =>
                {
                    string make = s.Add("MakeVector", string.Join(",", Repeat("int", k.Count)));
                    for (int i = 0; i < k.Count; i++)
                        Carry.LaneOf(s, Carry.Xyzw[i].ToUpperInvariant(), k.Elem)(make, Carry.Xyzw[i]);
                    s.Out("", make, "vector");
                });
                Lane($"Unpack_{t}{n}", s =>
                {
                    string split = s.Add("SplitVector", k.Ours);
                    s.In("V", split, "vector", Carry.Fill(k, 0d));
                    for (int i = 0; i < k.Count; i++)
                    {
                        string output = Carry.Xyzw[i].ToUpperInvariant();
                        if (!s.IsRead(output))
                            continue;
                        var lane = Carry.Scalar(s, Carry.From(s, split, Carry.Xyzw[i]), k.Elem);
                        s.Out(output, lane.Node, lane.Port);
                    }
                });
            }
        }
    }

    // four lane angles need normalized inputs and a clamped dot product before acos in degrees - xlinka
    private static void LaneAngle(PackageNodeScope s, Carry.Kind k)
    {
        object zero = Carry.Fill(k, 0d);
        string f = "float" + k.Count;
        var a = Carry.Floats(s, Carry.Input(s, "A", zero), k);
        var b = Carry.Floats(s, Carry.Input(s, "B", zero), k);
        if (k.Count < 4)
        {
            string angle = s.Add("AngleBetween", $"{f},{f}");
            s.Wire(a.Node, a.Port, angle, "a");
            s.Wire(b.Node, b.Port, angle, "b");
            s.Out("", angle, "degrees");
            return;
        }
        string dot = s.Add("Dot", "float4,float4");
        foreach (var (side, port) in new[] { (a, "a"), (b, "b") })
        {
            string unit = s.Add("Normalize", "float4");
            s.Wire(side.Node, side.Port, unit, "vector");
            s.Wire(unit, "result", dot, port);
        }
        string held = s.Add("Clamp", "float,float,float");
        s.Wire(dot, "result", held, "value");
        s.Set(held, "min", -1d);
        s.Set(held, "max", 1d);
        string arc = s.Add("Acos", "float");
        s.Wire(held, "result", arc, "value");
        string degrees = s.Add("Multiply", "float,float");
        s.Wire(arc, "radians", degrees, "a");
        s.Set(degrees, "b", 57.29578d);
        s.Out("", degrees, "result");
    }

    private static void LanesMath()
    {
        foreach (var w in WideTokens)
        {
            foreach (int n in LaneCounts)
            {
                var k = LaneKind(w + n);
                object zero = Carry.Fill(k, 0d);
                // the package casts all three to floats and checks min <= value <= max per lane, ours alone would
                // swap a min above its max
                Lane($"IsBetween_{w}{n}", s =>
                {
                    string f = "float" + n;
                    var value = Carry.Floats(s, Carry.Input(s, "Value", zero), k);
                    var min = Carry.Floats(s, Carry.Input(s, "Min", zero), k);
                    var max = Carry.Floats(s, Carry.Input(s, "Max", zero), k);
                    string between = s.Add("IsBetween", $"{f},{f},{f}");
                    s.Wire(value.Node, value.Port, between, "value");
                    s.Wire(min.Node, min.Port, between, "min");
                    s.Wire(max.Node, max.Port, between, "max");
                    string ordered = s.Add("IsBetween", $"{f},{f},{f}");
                    s.Wire(min.Node, min.Port, ordered, "value");
                    s.Set(ordered, "min", Carry.Fill(new Carry.Kind("float", n), float.MinValue));
                    s.Wire(max.Node, max.Port, ordered, "max");
                    string both = s.Add("And", "bool,bool");
                    s.Wire(between, "result", both, "a");
                    s.Wire(ordered, "result", both, "b");
                    s.Out("", both, "result");
                });
                Lane($"PingPong_{w}{n}", s => LanePingPong(s, k, true, true));
                Lane($"PingPong_{w}{n}_{w}", s => LanePingPong(s, k, true, false));
                Lane($"PingPong_{w}_{w}{n}", s => LanePingPong(s, k, false, true));
            }
        }
        // the low 32 bits of a long in range keep its sign
        foreach (int n in LaneCounts)
        {
            string t = "int" + n;
            Lane($"Sign_Long{n}", s =>
            {
                string sign = s.Add("Sign", t);
                s.In("N", sign, "value", Carry.Fill(new Carry.Kind("long", n), 0d));
                s.Out("", sign, "result");
            });
        }
    }

    // negative long values below -length use remainder semantics and can pass zero - xlinka
    private static void LanePingPong(PackageNodeScope s, Carry.Kind k, bool valueVector, bool lengthVector)
    {
        string d = k.Elem;
        object zero = Carry.Fill(k, 0d);
        var operands = new List<(Action<string, string>, bool)>
        {
            (Carry.Input(s, "N", valueVector ? zero : 0d), valueVector),
            (Carry.Input(s, "Length", lengthVector ? zero : 0d), lengthVector),
        };
        var result = Carry.PerLane(s, k, operands, f =>
        {
            string bounce;
            if (d == "long")
            {
                string sum = s.Add("Add", "long,long");
                f[0](sum, "a");
                f[1](sum, "b");
                string twice = s.Add("Multiply", "long,long");
                f[1](twice, "a");
                s.Set(twice, "b", 2d);
                string rest = s.Add("Remainder", "long,long");
                s.Wire(sum, "result", rest, "a");
                s.Wire(twice, "result", rest, "b");
                string less = s.Add("Subtract", "long,long");
                s.Wire(rest, "result", less, "a");
                f[1](less, "b");
                bounce = s.Add("Abs", "long");
                s.Wire(less, "result", bounce, "value");
            }
            else
            {
                bounce = s.Add("PingPong", $"{d},{d}");
                f[0](bounce, "value");
                f[1](bounce, "length");
            }
            string tooShort = s.Add("LessOrEqual", $"{d},{d}");
            f[1](tooShort, "a");
            s.Set(tooShort, "b", 1d);
            string pick = s.Add("Conditional", d);
            s.Wire(tooShort, "result", pick, "condition");
            s.Set(pick, "whenTrue", 0d);
            s.Wire(bounce, "result", pick, "whenFalse");
            return (pick, "result");
        });
        s.Out("", result.Node, result.Port);
    }

    private static void LanesColor32()
    {
        double white = Carry.Channel(255);
        var whites = new[] { white, white, white, white };
        foreach (var op in new[] { "Add", "Sub", "Mul", "Div" })
        {
            string o = op;
            Lane($"{op}_Color32_Byte", s => Color32Byte(s, o, false, whites));
            Lane($"{op}_Byte_Color32", s => Color32Byte(s, o, true, whites));
        }
        Lane("Mask_Color32", s =>
        {
            string mask = s.Add("Mask", "bool4,float4,float4");
            s.In("Mask", mask, "mask");
            var onTrue = Carry.Channels(s, Carry.Input(s, "OnTrue", Zero32));
            s.Wire(onTrue.Node, onTrue.Port, mask, "whenTrue");
            var onFalse = Carry.Channels(s, Carry.Input(s, "OnFalse", Zero32));
            s.Wire(onFalse.Node, onFalse.Port, mask, "whenFalse");
            var color = Carry.ChannelsColor(s, (mask, "result"));
            s.Out("", color.Node, color.Port);
        });
        Lane("Pack_Color32", s =>
        {
            string bytes = s.Add("MakeVector", "int,int,int,int");
            var names = new[] { "R", "G", "B", "A" };
            for (int i = 0; i < 4; i++)
                Carry.LaneOf(s, names[i], "byte")(bytes, Carry.Xyzw[i]);
            var color = Carry.FromBytes(s, Carry.From(s, bytes, "vector"));
            s.Out("", color.Node, color.Port);
        });
        Lane("Unpack_Color32", s =>
        {
            var bytes = Carry.Bytes(s, Carry.Input(s, "V", Zero32));
            string split = s.Add("SplitVector", "int4");
            s.Wire(bytes.Node, bytes.Port, split, "vector");
            var names = new[] { "R", "G", "B", "A" };
            for (int i = 0; i < 4; i++)
            {
                var channel = Carry.Scalar(s, Carry.From(s, split, Carry.Xyzw[i]), "byte");
                s.Out(names[i], channel.Node, channel.Port);
            }
        });
    }

    // byte channels clamp to 0..255 and division by zero returns zero - xlinka
    private static void Color32Byte(PackageNodeScope s, string op, bool numberFirst, double[] whites)
    {
        string colorIn = numberFirst ? "B" : "A", numberIn = numberFirst ? "A" : "B";
        bool scaled = op is "Mul" or "Div";
        var bytes = Carry.Bytes(s, Carry.Input(s, colorIn, scaled ? whites : Zero32));
        var number = Carry.LaneOf(s, numberIn, "byte", scaled ? 1d : 0d);
        string node = op switch { "Add" => "Add", "Sub" => "Subtract", "Mul" => "Multiply", _ => "Divide" };
        string ours;
        if (op is "Mul" or "Div")
        {
            ours = s.Add(node, numberFirst ? "int,int4" : "int4,int");
            number(ours, numberFirst ? "a" : "b");
        }
        else
        {
            ours = s.Add(node, "int4,int4");
            string spread = s.Add("MakeVector", "int,int,int,int");
            for (int i = 0; i < 4; i++)
                number(spread, Carry.Xyzw[i]);
            s.Wire(spread, "vector", ours, numberFirst ? "a" : "b");
        }
        s.Wire(bytes.Node, bytes.Port, ours, numberFirst ? "b" : "a");
        string held = s.Add("Clamp", "int4,int4,int4");
        s.Wire(ours, "result", held, "value");
        s.Set(held, "min", new[] { 0d, 0d, 0d, 0d });
        s.Set(held, "max", new[] { 255d, 255d, 255d, 255d });
        var color = Carry.FromBytes(s, Carry.From(s, held, "result"));
        s.Out("", color.Node, color.Port);
    }
}
