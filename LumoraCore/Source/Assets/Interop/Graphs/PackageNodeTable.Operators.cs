// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Lumora.Core.Scripting;
using Lumora.Script;

namespace Lumora.Core.Assets.Interop;

// operator class names encode operand types
// double vectors rotations and matrices use float storage - xlinka
internal static partial class PackageNodeTable
{
    private static void TailOps()
    {
        Ops.Arithmetic();
        Ops.Bitwise();
        Ops.Shifts();
        Ops.Comparisons();
        Ops.Vectors();
        Ops.Matrices();
        Ops.Shapes();
        Ops.Generic();
        Ops.Binary();
        Ops.Casts();
        Ops.Colors();
        Ops.Enums();
        Ops.RotationLanes();
    }

    private static class Ops
    {
        // Lanes = numbers in a value, Elem = one lane's type, Tagged = a colour with a profile in the package
        public readonly record struct Kind(string Name, string Elem, int Lanes, bool Tagged)
        {
            public bool Scalar => Lanes == 1;
            public bool Color => Name == "colorHDR";
            public bool Rotation => Name == "floatQ";
            public bool Matrix => Name.Length == 8 && Name[6] == 'x';
            public bool Vector => !Scalar && !Color && !Rotation && !Matrix;

            // matrix rows, lanes for anything else
            public int Size => Matrix ? Name[^1] - '0' : Lanes;
        }

        private static readonly (string Prefix, string Elem)[] Prefixes =
            { ("float", "float"), ("double", "float"), ("int", "int"), ("bool", "bool") };

        public static Kind? KindOf(string token)
        {
            string t = token.ToLowerInvariant();
            switch (t)
            {
                case "bool" or "int" or "long" or "uint" or "ulong" or "float" or "double" or "byte" or "sbyte" or "short" or "ushort" or "char":
                    return new Kind(t, t, 1, false);
                case "color":
                    return new Kind("colorHDR", "float", 4, false);
                case "colorx":
                    return new Kind("colorHDR", "float", 4, true);
                case "floatq" or "doubleq":
                    return new Kind("floatQ", "float", 4, false);
            }
            foreach (var (prefix, elem) in Prefixes)
            {
                if (!t.StartsWith(prefix, StringComparison.Ordinal))
                    continue;
                string rest = t[prefix.Length..];
                if (rest is "2" or "3" or "4")
                    return new Kind(elem + rest, elem, rest[0] - '0', false);
                if (elem == "float" && rest is "2x2" or "3x3" or "4x4")
                    return new Kind("float" + rest, "float", (rest[0] - '0') * (rest[0] - '0'), false);
            }
            return null;
        }

        private static readonly string[] Xyzw = { "x", "y", "z", "w" };
        private static readonly string[] Rgba = { "r", "g", "b", "a" };

        private static string Repeat(string type, int count) => string.Join(",", Enumerable.Repeat(type, count));

        private static object Fill(Kind k, double value)
        {
            if (k.Scalar)
                return k.Elem == "bool" ? value != 0 : value;
            var lanes = new double[k.Lanes];
            Array.Fill(lanes, value);
            return lanes;
        }

        private static bool Resolves(string node, string? signature)
            => ScriptEnvironment.Registry.TryResolveSaved(node, signature, out _, out _);

        private static void Claim(string cls, Action<PackageNodeScope> handler)
        {
            if (!Has(cls))
                On(cls, handler);
        }

        // only registers when every type token of the class has a type here
        private static void Claim(string cls, Action<PackageNodeScope, Kind[]> handler, params string[] tokens)
        {
            var kinds = new Kind[tokens.Length];
            for (int i = 0; i < tokens.Length; i++)
            {
                if (KindOf(tokens[i]) is not { } kind)
                    return;
                kinds[i] = kind;
            }
            Claim(cls, s => handler(s, kinds));
        }

        // unwired uses what make builds
        private static void InOr(PackageNodeScope s, string input, string node, string port, Func<(string Node, string Port)> make)
        {
            if (s.Wired(input))
            {
                s.In(input, node, port);
                return;
            }
            var (from, output) = make();
            s.Wire(from, output, node, port);
        }

        private static string Split(PackageNodeScope s, string input, Kind k, object? unwired = null)
        {
            string split = s.Add("SplitVector", k.Name);
            s.In(input, split, "vector", unwired);
            return split;
        }

        private static string Make(PackageNodeScope s, Kind k) => s.Add("MakeVector", Repeat(k.Elem, k.Lanes));

        private static (string Node, string Port) Flip(PackageNodeScope s, string type, string node, string port)
        {
            string not = s.Add("Not", type);
            s.Wire(node, port, not, "value");
            return (not, "result");
        }

        // chains a variadic node past its 16 inputs
        // a single operand meets the node's other default, which leaves it unchanged for every node folded here
        private static (string Node, string Port) Fold(PackageNodeScope s, string node, string type, IReadOnlyList<Action<string, string>> feeds)
        {
            string? last = null;
            int at = 0;
            do
            {
                int room = last == null ? VariadicAttribute.Limit : VariadicAttribute.Limit - 1;
                int take = System.Math.Min(room, feeds.Count - at);
                int inputs = take + (last == null ? 0 : 1);
                string step = s.Add(node, Repeat(type, System.Math.Max(inputs, 2)));
                int port = 0;
                if (last != null)
                    s.Wire(last, "result", step, Lettered(port++));
                for (int k = 0; k < take; k++)
                    feeds[at + k](step, Lettered(port++));
                at += take;
                last = step;
            }
            while (at < feeds.Count);
            return (last, "result");
        }

        // longs past 2^53 cant be a graph number so read the digits on a ulong. a negative one is the complement of
        // its complement, horrible
        private static (string Node, string Port) LongConstant(PackageNodeScope s, long value)
        {
            string digits = s.Add("ToLong", "ulong");
            s.Set(digits, "value", (value < 0 ? ~value : value).ToString(CultureInfo.InvariantCulture));
            return value >= 0 ? (digits, "result") : Flip(s, "long", digits, "result");
        }

        private static void ColorNumbers(PackageNodeScope s, string input, string profile, object? unwired, string node, string port)
        {
            string split = s.Add("SplitColor", "colorHDR");
            RawColor.Into(s, input, profile, unwired, (split, "value"));
            string make = s.Add("MakeVector", "float,float,float,float");
            for (int i = 0; i < 4; i++)
                s.Wire(split, Rgba[i], make, Xyzw[i]);
            s.Wire(make, "vector", node, port);
        }

        // linear numbers go back to our sRGB
        private static void ColorOut(PackageNodeScope s, string output, string node, string port, bool linear)
        {
            string split = s.Add("SplitVector", "float4");
            s.Wire(node, port, split, "vector");
            string make = s.Add("MakeHdrColor");
            for (int i = 0; i < 4; i++)
                s.Wire(split, Xyzw[i], make, Rgba[i]);
            RawColor.Out(s, output, linear ? "Linear" : "sRGB", make, "color");
        }

        public static void Arithmetic()
        {
            foreach (var op in new[] { "Add", "Sub", "Mul", "Div" })
            {
                foreach (var wide in new[] { "Float2", "Float3", "Float4", "Int2", "Int3", "Int4", "Double2", "Double3", "Double4", "Color", "ColorX" })
                {
                    string number = wide.StartsWith("Color", StringComparison.Ordinal) ? "Float" : wide[..^1];
                    Claim($"{op}_{wide}_{number}", (s, k) => Mixed(s, op, k[0], k[1]), wide, number);
                    Claim($"{op}_{number}_{wide}", (s, k) => Mixed(s, op, k[0], k[1]), number, wide);
                }
            }
            foreach (var p in new[] { "Float", "Double" })
            {
                Claim($"Mul_{p}3x3_{p}3", s => Transform(s, "MatrixTransformDirection", "float3x3,float3", "direction"));
                Claim($"Mul_{p}4x4_{p}3", s => Transform(s, "MatrixTransformPoint", "float4x4,float3", "point"));
                Claim($"Mul_{p}4x4_{p}4", RowsTimes);
            }
            if (TryGet("Mul_FloatQ_Float3", out var rotate))
                Claim("Mul_DoubleQ_Double3", rotate);
        }

        // scalar operands fill every lane including alpha
        // integer vector division returns zero for any zero divisor or int.MinValue / -1 lane - xlinka
        private static void Mixed(PackageNodeScope s, string op, Kind a, Kind b)
        {
            string node = op switch { "Add" => "Add", "Sub" => "Subtract", "Mul" => "Multiply", _ => "Divide" };
            bool first = a.Scalar;
            Kind wide = first ? b : a;
            double unit = op is "Mul" or "Div" ? 1d : 0d;
            string wideIn = first ? "B" : "A", numberIn = first ? "A" : "B";
            string wideTo = first ? "b" : "a", numberTo = first ? "a" : "b";
            string profile = wide.Tagged ? RawColor.Profile(s, s.Node, wideIn) : "sRGB";
            string mixed = first ? $"{wide.Elem},{wide.Name}" : $"{wide.Name},{wide.Elem}";
            string result;
            if (Resolves(node, mixed))
            {
                result = s.Add(node, mixed);
                s.In(numberIn, result, numberTo, unit);
            }
            else
            {
                result = s.Add(node, $"{wide.Name},{wide.Name}");
                var (spread, port) = Spread(s, numberIn, wide, unit);
                s.Wire(spread, port, result, numberTo);
            }
            RawColor.Into(s, wideIn, profile, Fill(wide, unit), (result, wideTo));
            if (op == "Div" && first && wide.Elem == "int")
            {
                string zero = s.Add("EqualPerLane", $"{wide.Name},{wide.Name}");
                s.In(wideIn, zero, "a", Fill(wide, 1));
                s.Set(zero, "b", Fill(wide, 0));
                string any = s.Add("Any", "bool" + wide.Lanes);
                s.Wire(zero, "result", any, "value");
                string pick = s.Add("Conditional", wide.Name);
                s.Wire(any, "result", pick, "condition");
                s.Set(pick, "whenTrue", Fill(wide, 0));
                s.Wire(result, "result", pick, "whenFalse");
                result = pick;
            }
            RawColor.Out(s, "", profile, result, "result");
        }

        private static (string Node, string Port) Spread(PackageNodeScope s, string input, Kind to, object? unwired)
        {
            if (to.Color)
            {
                string make = s.Add("MakeHdrColor");
                foreach (var lane in Rgba)
                    s.In(input, make, lane, unwired);
                return (make, "color");
            }
            string vector = Make(s, to);
            for (int i = 0; i < to.Lanes; i++)
                s.In(input, vector, Xyzw[i], unwired);
            return (vector, "vector");
        }

        // unwired matrix = all zero in the package, identity in ours
        // a point whose w comes out zero is left undivided here, the package divides by it, cheers
        private static void Transform(PackageNodeScope s, string node, string signature, string port)
        {
            string transform = s.Add(node, signature);
            s.In("A", transform, "matrix", GraphValue.Null);
            s.In("B", transform, port);
            s.Out("", transform, "transformed");
        }

        // each matrix row dot the vector
        private static void RowsTimes(PackageNodeScope s)
        {
            string rows = s.Add("UnpackRows", "float4x4");
            s.In("A", rows, "matrix", GraphValue.Null);
            string make = s.Add("MakeVector", "float,float,float,float");
            for (int i = 0; i < 4; i++)
            {
                string dot = s.Add("Dot", "float4,float4");
                s.Wire(rows, "row" + i, dot, "a");
                s.In("B", dot, "b");
                s.Wire(dot, "result", make, Xyzw[i]);
            }
            s.Out("", make, "vector");
        }

        private static readonly string[] BitTypes = { "Bool", "Bool2", "Bool3", "Bool4", "Int", "Int2", "Int3", "Int4", "Long", "Uint", "Ulong" };

        public static void Bitwise()
        {
            foreach (var op in new[] { "AND", "OR", "XOR", "NAND", "NOR", "XNOR" })
            {
                foreach (var t in BitTypes)
                {
                    Claim($"{op}_{t}", (s, k) => Pair(s, op, k[0]), t);
                    Claim($"{op}_Multi_{t}", (s, k) => Many(s, op, k[0]), t);
                }
            }
            foreach (var t in BitTypes)
                Claim($"NOT_{t}", (s, k) => Complement(s, k[0]), t);
            // on purpose, Maps.cs maps an empty list to our And of two unwired trues which is true. the packages
            // AND of no operands is false
            On("AND_Multi_Bool", s => Many(s, "AND", KindOf("bool")!.Value));
        }

        private static string Ours(string op) => op switch
        {
            "AND" => "And",
            "OR" => "Or",
            "XOR" => "Xor",
            "NAND" => "Nand",
            "NOR" => "Nor",
            _ => "Xnor",
        };

        // AND and NAND read an unwired int as all bits but the sign, int.MaxValue or long.MaxValue, ours sets the
        // sign
        // too so the packages value gets set explicitly
        // no int vector overload of ours, those go per lane
        private static void Pair(PackageNodeScope s, string op, Kind t)
        {
            bool full = op is "AND" or "NAND";
            if (t.Vector && t.Elem == "int")
            {
                object unwired = full ? Fill(t, int.MaxValue) : GraphValue.Null;
                string a = Split(s, "A", t, unwired), b = Split(s, "B", t, unwired);
                string make = Make(s, t);
                for (int i = 0; i < t.Lanes; i++)
                {
                    string lane = s.Add(Ours(op), "int,int");
                    s.Wire(a, Xyzw[i], lane, "a");
                    s.Wire(b, Xyzw[i], lane, "b");
                    s.Wire(lane, "result", make, Xyzw[i]);
                }
                s.Out("", make, "vector");
                return;
            }
            string node = s.Add(Ours(op), $"{t.Name},{t.Name}");
            Operand(s, "A", node, "a", t, full);
            Operand(s, "B", node, "b", t, full);
            s.Out("", node, "result");
        }

        private static void Operand(PackageNodeScope s, string input, string node, string port, Kind t, bool full)
        {
            if (!full)
                s.In(input, node, port, GraphValue.Null);
            else if (t.Name == "int")
                s.In(input, node, port, (double)int.MaxValue);
            else if (t.Name == "long")
                InOr(s, input, node, port, () => LongConstant(s, long.MaxValue));
            else if (t.Name is "uint" or "ulong")
                s.In(input, node, port);
            else
                s.In(input, node, port, Fill(t, 1));
        }

        // no operands gives the types zero, or all bits set for NAND, NOR and XNOR
        // unwired entry = all bits but the sign for AND, zero for the rest
        private static void Many(PackageNodeScope s, string op, Kind t)
        {
            bool negate = op is "NAND" or "NOR" or "XNOR";
            string fold = op switch { "AND" or "NAND" => "And", "OR" or "NOR" => "Or", _ => "Xor" };
            int count = s.Node.Refs("Operands").Count;
            if (count == 0)
            {
                s.OutConstant("", negate ? AllSet(t) : GraphValue.Null);
                return;
            }
            bool full = op == "AND";
            if (t.Vector && t.Elem == "int")
            {
                object unwired = full ? Fill(t, int.MaxValue) : GraphValue.Null;
                var splits = new string[count];
                for (int i = 0; i < count; i++)
                {
                    splits[i] = s.Add("SplitVector", t.Name);
                    s.InAt("Operands", i, splits[i], "vector", unwired);
                }
                string make = Make(s, t);
                for (int lane = 0; lane < t.Lanes; lane++)
                {
                    string from = Xyzw[lane];
                    var feeds = splits.Select(split => (Action<string, string>)((n, p) => s.Wire(split, from, n, p))).ToList();
                    var (node, port) = Fold(s, fold, "int", feeds);
                    if (negate)
                        (node, port) = Flip(s, "int", node, port);
                    s.Wire(node, port, make, from);
                }
                s.Out("", make, "vector");
                return;
            }
            var entries = new List<Action<string, string>>();
            for (int i = 0; i < count; i++)
            {
                int at = i;
                entries.Add((n, p) => Entry(s, at, n, p, t, full));
            }
            var (result, output) = Fold(s, fold, t.Name, entries);
            if (negate)
                (result, output) = Flip(s, t.Name, result, output);
            s.Out("", result, output);
        }

        private static void Entry(PackageNodeScope s, int at, string node, string port, Kind t, bool full)
        {
            if (full && t.Name == "long" && s.Node.Refs("Operands")[at] == null)
            {
                var (from, output) = LongConstant(s, long.MaxValue);
                s.Wire(from, output, node, port);
                return;
            }
            object? unwired = !full ? GraphValue.Null : t.Name == "int" ? (double)int.MaxValue : t.Name is "uint" or "ulong" ? null : Fill(t, 1);
            s.InAt("Operands", at, node, port, unwired);
        }

        private static object AllSet(Kind t) => t.Name switch
        {
            "uint" => (double)uint.MaxValue,
            "ulong" => ulong.MaxValue.ToString(CultureInfo.InvariantCulture),
            _ => t.Elem == "bool" ? Fill(t, 1) : Fill(t, -1),
        };

        private static void Complement(PackageNodeScope s, Kind t)
        {
            if (t.Vector && t.Elem == "int")
            {
                string split = Split(s, "A", t);
                string make = Make(s, t);
                for (int i = 0; i < t.Lanes; i++)
                {
                    var (not, port) = Flip(s, "int", split, Xyzw[i]);
                    s.Wire(not, port, make, Xyzw[i]);
                }
                s.Out("", make, "vector");
                return;
            }
            string node = s.Add("Not", t.Name);
            s.In("A", node, "value");
            s.Out("", node, "result");
        }

        public static void Shifts()
        {
            foreach (var op in new[] { "ShiftLeft", "ShiftRight", "RotateLeft", "RotateRight" })
            {
                foreach (var t in new[] { "Int", "Long", "Uint", "Ulong", "Bool2", "Bool3", "Bool4" })
                    Claim($"{op}_{t}", (s, k) => Shift(s, op, k[0]), t);
            }
        }

        // mask the shift count to the integer width
        // signed rotations need arithmetic shifts so a negative value keeps its sign bits - xlinka
        private static void Shift(PackageNodeScope s, string op, Kind t)
        {
            bool rotate = op.StartsWith("Rotate", StringComparison.Ordinal);
            string count = rotate ? "Rotate" : "Shift";
            if (t.Elem == "bool")
            {
                MoveLanes(s, op, t, count);
                return;
            }
            int mask = t.Name is "long" or "ulong" ? 63 : 31;
            if (!rotate || t.Name is "uint" or "ulong")
            {
                string node = s.Add(op, $"{t.Name},int");
                s.In("A", node, "value");
                if (rotate)
                    s.In(count, node, "count");
                else
                    Count(s, count, mask, false, node, "count");
                s.Out("", node, "result");
                return;
            }
            bool left = op == "RotateLeft";
            string up = s.Add(left ? "ShiftLeft" : "ShiftRight", $"{t.Name},int");
            s.In("A", up, "value");
            Count(s, count, mask, false, up, "count");
            string down = s.Add(left ? "ShiftRight" : "ShiftLeft", $"{t.Name},int");
            s.In("A", down, "value");
            Count(s, count, mask, true, down, "count");
            string both = s.Add("Or", $"{t.Name},{t.Name}");
            s.Wire(up, "result", both, "a");
            s.Wire(down, "result", both, "b");
            s.Out("", both, "result");
        }

        private static int Whole(double value) => value is >= int.MinValue and <= int.MaxValue ? (int)value : 0;

        // count or its negation masked to the widths low bits
        private static void Count(PackageNodeScope s, string input, int mask, bool negate, string node, string port)
        {
            if (RawColor.Number(s, input) is { } constant)
            {
                int c = Whole(constant);
                s.Set(node, port, (double)((negate ? unchecked(-c) : c) & mask));
                return;
            }
            string masked = s.Add("And", "int,int");
            if (negate)
            {
                string minus = s.Add("Negate", "int");
                s.In(input, minus, "value");
                s.Wire(minus, "result", masked, "a");
            }
            else
            {
                s.In(input, masked, "a");
            }
            s.Set(masked, "b", (double)mask);
            s.Wire(masked, "result", node, port);
        }

        // bool vector lane i is bit i and shifting right moves x toward w
        // out of range lane indices read false - xlinka
        private static void MoveLanes(PackageNodeScope s, string op, Kind t, string count)
        {
            int n = t.Lanes;
            string split = Split(s, "A", t);
            string make = Make(s, t);
            if (RawColor.Number(s, count) is { } constant)
            {
                int c = Whole(constant);
                for (int i = 0; i < n; i++)
                {
                    int from = LaneFrom(op, i, c, n);
                    if (from >= 0)
                        s.Wire(split, Xyzw[from], make, Xyzw[i]);
                }
                s.Out("", make, "vector");
                return;
            }
            bool rotate = op.StartsWith("Rotate", StringComparison.Ordinal);
            string amount = s.Add(rotate ? "Repeat" : "And", "int,int");
            s.In(count, amount, rotate ? "value" : "a");
            s.Set(amount, rotate ? "length" : "b", rotate ? n : 31d);
            for (int i = 0; i < n; i++)
            {
                string index;
                switch (op)
                {
                    case "ShiftRight":
                        index = s.Add("Subtract", "int,int");
                        s.Set(index, "a", (double)i);
                        s.Wire(amount, "result", index, "b");
                        break;
                    case "ShiftLeft":
                        index = s.Add("Add", "int,int");
                        s.Wire(amount, "result", index, "a");
                        s.Set(index, "b", (double)i);
                        break;
                    default:
                        string step = s.Add(op == "RotateLeft" ? "Add" : "Subtract", "int,int");
                        if (op == "RotateLeft")
                        {
                            s.Wire(amount, "result", step, "a");
                            s.Set(step, "b", (double)i);
                        }
                        else
                        {
                            s.Set(step, "a", (double)i);
                            s.Wire(amount, "result", step, "b");
                        }
                        index = s.Add("Repeat", "int,int");
                        s.Wire(step, "result", index, "value");
                        s.Set(index, "length", (double)n);
                        break;
                }
                string pick = s.Add("Select", "bool");
                s.Wire(index, "result", pick, "index");
                for (int k = 0; k < n; k++)
                    s.Wire(split, Xyzw[k], pick, Lettered(k));
                s.Wire(pick, "result", make, Xyzw[i]);
            }
            s.Out("", make, "vector");
        }

        // source lane that lands in lane i, -1 for none
        private static int LaneFrom(string op, int lane, int count, int lanes)
        {
            int r = ((count % lanes) + lanes) % lanes;
            return op switch
            {
                "ShiftRight" => lane - (count & 31),
                "ShiftLeft" => lane + (count & 31) < lanes ? lane + (count & 31) : -1,
                "RotateLeft" => (lane + r) % lanes,
                _ => (lane - r + lanes) % lanes,
            };
        }

        public static void Comparisons()
        {
            foreach (var op in new[] { "LessThan", "LessOrEqual", "GreaterThan", "GreaterOrEqual" })
            {
                foreach (var t in new[] { "Float2", "Float3", "Float4", "Int2", "Int3", "Int4", "Double2", "Double3", "Double4", "Color", "ColorX" })
                    Claim($"{op}_{t}", (s, k) => PerLane(s, op + "PerLane", k[0]), t);
            }
            foreach (var t in new[] { "Float", "Float2", "Float3", "Float4", "FloatQ", "Double", "Double2", "Double3", "Double4", "DoubleQ",
                "Float2x2", "Float3x3", "Float4x4", "Double2x2", "Double3x3", "Double4x4" })
            {
                Claim($"Approximately_{t}", (s, k) => Near(s, k[0], false), t);
                Claim($"ApproximatelyNot_{t}", (s, k) => Near(s, k[0], true), t);
            }
            // on purpose, not our Approximately, that one compares the turn between unit rotations
            On("Approximately_FloatQ", s => Near(s, KindOf("floatQ")!.Value, false));
            foreach (var t in new[] { "Float", "Float2", "Float3", "Float4", "FloatQ", "Double", "Double2", "Double3", "Double4", "DoubleQ" })
                Claim($"IsNaN_{t}", (s, k) => NaN(s, k[0]), t);
            foreach (var t in new[] { "Float", "Float2", "Float3", "Float4", "Double", "Double2", "Double3", "Double4" })
                Claim($"IsInfinity_{t}", (s, k) => Infinite(s, k[0]), t);
        }

        // one flag per lane. colours compare as four numbers, converting between profiles keeps each channel's order,
        // so the package's convert to linear for mismatched profiles gives the same flags
        private static void PerLane(PackageNodeScope s, string node, Kind t)
        {
            string compare = s.Add(node, t.Color ? "float4,float4" : $"{t.Name},{t.Name}");
            if (t.Color)
            {
                ColorNumbers(s, "A", "sRGB", null, compare, "a");
                ColorNumbers(s, "B", "sRGB", null, compare, "b");
            }
            else
            {
                s.In("A", compare, "a");
                s.In("B", compare, "b");
            }
            s.Out("", compare, "result");
        }

        // rotation equality uses the raw dot against 1 - epsilon
        // do not normalize or make q and -q equivalent here - xlinka
        private static void Near(PackageNodeScope s, Kind t, bool not)
        {
            bool wide = t.Name == "double";
            double epsilon = wide ? 9.999999974752427E-07 : 1e-6;
            string result;
            if (t.Rotation)
            {
                string dot = s.Add("Dot", "float4,float4");
                RotationNumbers(s, "A", dot, "a");
                RotationNumbers(s, "B", dot, "b");
                string least = s.Add("Subtract", "float,float");
                s.Set(least, "a", 1d);
                s.In("Epsilon", least, "b", epsilon);
                result = s.Add("GreaterOrEqual", "float,float");
                s.Wire(dot, "result", result, "a");
                s.Wire(least, "result", result, "b");
            }
            else if (t.Matrix)
            {
                int n = t.Size;
                string a = s.Add("UnpackRows", t.Name), b = s.Add("UnpackRows", t.Name);
                s.In("A", a, "matrix", GraphValue.Null);
                s.In("B", b, "matrix", GraphValue.Null);
                result = s.Add("And", Repeat("bool", n));
                for (int i = 0; i < n; i++)
                {
                    string row = s.Add("Approximately", $"float{n},float{n},float");
                    s.Wire(a, "row" + i, row, "a");
                    s.Wire(b, "row" + i, row, "b");
                    s.In("Epsilon", row, "epsilon", epsilon);
                    s.Wire(row, "result", result, Lettered(i));
                }
            }
            else
            {
                result = s.Add("Approximately", $"{t.Name},{t.Name},{(wide ? "double" : "float")}");
                s.In("A", result, "a", GraphValue.Null);
                s.In("B", result, "b", GraphValue.Null);
                s.In("Epsilon", result, "epsilon", epsilon);
            }
            var (node, port) = not ? Flip(s, "bool", result, "result") : (result, "result");
            s.Out("", node, port);
        }

        // only NaN != itself, so a vector or rotation with a NaN lane is not equal to itself
        private static void NaN(PackageNodeScope s, Kind t)
        {
            string differs = s.Add("NotEqual", $"{t.Name},{t.Name}");
            s.In("Value", differs, "a");
            s.In("Value", differs, "b");
            s.Out("", differs, "result");
        }

        // any lane with abs above max finite, NaN doesn't count
        private static void Infinite(PackageNodeScope s, Kind t)
        {
            double max = t.Name == "double" ? double.MaxValue : float.MaxValue;
            string size = s.Add("Abs", t.Name);
            s.In("Value", size, "value");
            if (t.Scalar)
            {
                string past = s.Add("GreaterThan", $"{t.Name},{t.Name}");
                s.Wire(size, "result", past, "a");
                s.Set(past, "b", max);
                s.Out("", past, "result");
                return;
            }
            string lanes = s.Add("GreaterThanPerLane", $"{t.Name},{t.Name}");
            s.Wire(size, "result", lanes, "a");
            s.Set(lanes, "b", Fill(t, max));
            string any = s.Add("Any", "bool" + t.Lanes);
            s.Wire(lanes, "result", any, "value");
            s.Out("", any, "result");
        }

        private static readonly string[] Reals = { "Float2", "Float3", "Float4", "Double2", "Double3", "Double4" };
        private static readonly string[] Wholes = { "Int2", "Int3", "Int4" };

        public static void Vectors()
        {
            foreach (var t in Reals.Concat(Wholes))
            {
                Claim($"Dot_{t}", (s, k) => Dot(s, k[0], "A", "B"), t);
                Claim($"SqrMagnitude_{t}", (s, k) => Dot(s, k[0], "A", "A"), t);
                Claim($"Magnitude_{t}", (s, k) => Magnitude(s, k[0]), t);
                Claim($"Angle_{t}", (s, k) => Angle(s, k[0]), t);
                Claim($"Mask_{t}", (s, k) => Mask(s, k[0]), t);
                Claim($"Pack_{t}", (s, k) => Pack(s, k[0]), t);
                Claim($"Unpack_{t}", (s, k) => Unpack(s, k[0]), t);
            }
            foreach (var t in Reals)
            {
                Claim($"Distance_{t}", (s, k) => Two(s, "Distance", $"{k[0].Name},{k[0].Name}", "distance"), t);
                Claim($"Normalized_{t}", (s, k) => One(s, "Normalize", k[0].Name, "A", "vector", "result"), t);
                Claim($"Project_{t}", (s, k) => Project(s, k[0]), t);
            }
            foreach (var t in new[] { "Bool2", "Bool3", "Bool4" })
            {
                Claim($"Pack_{t}", (s, k) => Pack(s, k[0]), t);
                Claim($"Unpack_{t}", (s, k) => Unpack(s, k[0]), t);
                Claim($"All_{t}", (s, k) => One(s, "All", k[0].Name, "V", "value", "result"), t);
                Claim($"Any_{t}", (s, k) => One(s, "Any", k[0].Name, "V", "value", "result"), t);
                Claim($"None_{t}", (s, k) => One(s, "None", k[0].Name, "V", "value", "result"), t);
                Claim($"XorElements_{t}", (s, k) => XorElements(s, k[0]), t);
            }
            Claim("Distance_Double", s => Two(s, "Distance", "double,double", "distance"));
            foreach (var p in new[] { "Float3", "Double3" })
                Claim($"Cross_{p}", s => Two(s, "Cross", "float3,float3", "result"));
            foreach (var q in new[] { "floatQ", "doubleQ" })
                Claim($"Angle_{q}", s => Two(s, "AngleBetween", "floatQ,floatQ", "degrees"));
            if (TryGet("Reflect_Float3", out var reflect))
                Claim("Reflect_Double3", reflect);
            foreach (var c in new[] { "Color", "ColorX" })
                Claim($"Mask_{c}", MaskColor);
            Claim("Pack_Color", PackColor);
            Claim("Unpack_Color", UnpackColor);
            foreach (var t in new[] { "Float2", "Float3", "Float4", "Int2", "Int3", "Int4" })
            {
                Claim($"ZeroOne{t}", (s, k) =>
                {
                    string pick = s.Add("Conditional", k[0].Name);
                    s.In("Boolean", pick, "condition");
                    s.Set(pick, "whenTrue", Fill(k[0], 1));
                    s.Set(pick, "whenFalse", Fill(k[0], 0));
                    s.Out("", pick, "result");
                }, t);
            }
        }

        private static void One(PackageNodeScope s, string node, string? signature, string input, string port, string output)
        {
            string ours = s.Add(node, signature);
            s.In(input, ours, port);
            s.Out("", ours, output);
        }

        private static void Two(PackageNodeScope s, string node, string signature, string output)
        {
            string ours = s.Add(node, signature);
            s.In("A", ours, "a");
            s.In("B", ours, "b");
            s.Out("", ours, output);
        }

        // integer dot length and angle operate on float lanes - xlinka
        private static Action<string, string> Floats(PackageNodeScope s, string input, Kind t)
        {
            if (t.Elem != "int")
                return (node, port) => s.In(input, node, port);
            string floats = s.Add("ToFloat", t.Name);
            s.In(input, floats, "value");
            return (node, port) => s.Wire(floats, "result", node, port);
        }

        private static string FloatName(Kind t) => t.Elem == "int" ? "float" + t.Lanes : t.Name;

        // the package's int dot product runs on floats, so it never wraps past int range
        private static void Dot(PackageNodeScope s, Kind t, string a, string b)
        {
            string f = FloatName(t);
            string dot = s.Add("Dot", $"{f},{f}");
            var first = Floats(s, a, t);
            first(dot, "a");
            if (a == b)
                first(dot, "b");
            else
                Floats(s, b, t)(dot, "b");
            s.Out("", dot, "result");
        }

        private static void Magnitude(PackageNodeScope s, Kind t)
        {
            string length = s.Add("VectorLength", FloatName(t));
            Floats(s, "A", t)(length, "vector");
            s.Out("", length, "length");
        }

        // four lane angles need normalized inputs and a clamped dot product before acos in degrees - xlinka
        private static void Angle(PackageNodeScope s, Kind t)
        {
            string f = FloatName(t);
            if (t.Lanes < 4)
            {
                string angle = s.Add("AngleBetween", $"{f},{f}");
                Floats(s, "A", t)(angle, "a");
                Floats(s, "B", t)(angle, "b");
                s.Out("", angle, "degrees");
                return;
            }
            string dot = s.Add("Dot", "float4,float4");
            foreach (var (input, port) in new[] { ("A", "a"), ("B", "b") })
            {
                string unit = s.Add("Normalize", "float4");
                Floats(s, input, t)(unit, "vector");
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

        // a projected on b, normalize b, times a's share along it. zero b gives zero in both
        private static void Project(PackageNodeScope s, Kind t)
        {
            string unit = s.Add("Normalize", t.Name);
            s.In("B", unit, "vector");
            string along = s.Add("Dot", $"{t.Name},{t.Name}");
            s.In("A", along, "a");
            s.Wire(unit, "result", along, "b");
            string scaled = s.Add("Multiply", $"{t.Name},float");
            s.Wire(unit, "result", scaled, "a");
            s.Wire(along, "result", scaled, "b");
            s.Out("", scaled, "result");
        }

        private static void Mask(PackageNodeScope s, Kind t)
        {
            string mask = s.Add("Mask", $"bool{t.Lanes},{t.Name},{t.Name}");
            s.In("Mask", mask, "mask");
            s.In("OnTrue", mask, "whenTrue");
            s.In("OnFalse", mask, "whenFalse");
            s.Out("", mask, "result");
        }

        // per lane so profiles dont matter, picking channels commutes with the transfer curve
        private static void MaskColor(PackageNodeScope s)
        {
            string mask = s.Add("Mask", "bool4,float4,float4");
            s.In("Mask", mask, "mask");
            ColorNumbers(s, "OnTrue", "sRGB", null, mask, "whenTrue");
            ColorNumbers(s, "OnFalse", "sRGB", null, mask, "whenFalse");
            ColorOut(s, "", mask, "result", false);
        }

        private static void Pack(PackageNodeScope s, Kind t)
        {
            string make = Make(s, t);
            for (int i = 0; i < t.Lanes; i++)
                s.In(Xyzw[i].ToUpperInvariant(), make, Xyzw[i]);
            s.Out("", make, "vector");
        }

        private static void Unpack(PackageNodeScope s, Kind t)
        {
            string split = Split(s, "V", t);
            for (int i = 0; i < t.Lanes; i++)
                s.Out(Xyzw[i].ToUpperInvariant(), split, Xyzw[i]);
        }

        // unwired alpha is 0 in the package, 1 here
        private static void PackColor(PackageNodeScope s)
        {
            string make = s.Add("MakeHdrColor");
            for (int i = 0; i < 4; i++)
                s.In(Rgba[i].ToUpperInvariant(), make, Rgba[i], 0d);
            s.Out("", make, "color");
        }

        private static void UnpackColor(PackageNodeScope s)
        {
            string split = s.Add("SplitColor", "colorHDR");
            s.In("V", split, "value");
            for (int i = 0; i < 4; i++)
                s.Out(Rgba[i].ToUpperInvariant(), split, Rgba[i]);
        }

        private static void XorElements(PackageNodeScope s, Kind t)
        {
            string split = Split(s, "V", t);
            string odd = s.Add("Xor", Repeat("bool", t.Lanes));
            for (int i = 0; i < t.Lanes; i++)
                s.Wire(split, Xyzw[i], odd, Lettered(i));
            s.Out("", odd, "result");
        }

        public static void Matrices()
        {
            foreach (var p in new[] { "Float", "Double" })
            {
                foreach (var size in new[] { "2x2", "3x3", "4x4" })
                {
                    string m = p + size;
                    Claim($"MatrixElement_{m}", (s, k) =>
                    {
                        string entry = s.Add("MatrixEntry", $"{k[0].Name},int,int");
                        s.In("Matrix", entry, "matrix", GraphValue.Null);
                        s.In("Row", entry, "row");
                        s.In("Column", entry, "column");
                        s.Out("", entry, "value");
                    }, m);
                    Claim($"Determinant_{m}", (s, k) => One(s, "MatrixDeterminant", k[0].Name, "A", "matrix", "determinant"), m);
                    Claim($"Inverse_{m}", (s, k) => One(s, "MatrixInverse", k[0].Name, "A", "matrix", "inverse"), m);
                    Claim($"Transpose_{m}", (s, k) => One(s, "MatrixTranspose", k[0].Name, "A", "matrix", "transposed"), m);
                    Claim($"PackRows_{m}", (s, k) => PackMatrix(s, k[0], "PackRows", "Row", "row"), m);
                    Claim($"PackColumns_{m}", (s, k) => PackMatrix(s, k[0], "PackColumns", "Column", "column"), m);
                    Claim($"UnpackRows_{m}", (s, k) => UnpackMatrix(s, k[0], "UnpackRows", "Row", "row"), m);
                    Claim($"UnpackColumns_{m}", (s, k) => UnpackMatrix(s, k[0], "UnpackColumns", "Column", "column"), m);
                }
                Claim($"Compose_Rotation_{p}3x3", s => One(s, "ComposeRotation3x3", null, "Rotation", "rotation", "matrix"));
                Claim($"Compose_Rotation_{p}4x4", s => One(s, "ComposeRotation4x4", null, "Rotation", "rotation", "matrix"));
                Claim($"Compose_Scale{p}3x3", s => One(s, "ComposeScale3x3", "float3", "Scale", "scale", "matrix"));
                Claim($"Compose_Scale{p}4x4", s => One(s, "ComposeScale4x4", "float3", "Scale", "scale", "matrix"));
                Claim($"Compose_ScaleRotation_{p}3x3", ScaleRotation3x3);
                Claim($"Compose_ScaleRotation_{p}4x4", s =>
                {
                    string trs = s.Add("ComposeTRS");
                    s.In("Rotation", trs, "rotation");
                    s.In("Scale", trs, "scale");
                    s.Out("", trs, "matrix");
                });
            }
            foreach (var cls in new[] { "ComposeTRS_{0}4x4", "Decomposed_Position_{0}4x4", "Decomposed_Rotation_{0}4x4", "Decomposed_Scale_{0}4x4",
                "Decomposed_Rotation_{0}3x3", "Decomposed_Scale_{0}3x3" })
            {
                if (TryGet(string.Format(CultureInfo.InvariantCulture, cls, "Float"), out var single))
                    Claim(string.Format(CultureInfo.InvariantCulture, cls, "Double"), single);
            }
        }

        private static void PackMatrix(PackageNodeScope s, Kind m, string node, string theirs, string ours)
        {
            string pack = s.Add(node, Repeat("float" + m.Size, m.Size));
            for (int i = 0; i < m.Size; i++)
                s.In(theirs + i, pack, ours + i);
            s.Out("", pack, "matrix");
        }

        private static void UnpackMatrix(PackageNodeScope s, Kind m, string node, string theirs, string ours)
        {
            string unpack = s.Add(node, m.Name);
            s.In("Matrix", unpack, "matrix", GraphValue.Null);
            for (int i = 0; i < m.Size; i++)
                s.Out(theirs + i, unpack, ours + i);
        }

        // rotation matrix times scale matrix, scaled then rotated
        // ours normalizes the rotation first, the package uses its numbers raw
        private static void ScaleRotation3x3(PackageNodeScope s)
        {
            string turn = s.Add("ComposeRotation3x3");
            s.In("Rotation", turn, "rotation");
            string scale = s.Add("ComposeScale3x3", "float3");
            s.In("Scale", scale, "scale");
            string both = s.Add("Multiply", "float3x3,float3x3");
            s.Wire(turn, "matrix", both, "a");
            s.Wire(scale, "matrix", both, "b");
            s.Out("", both, "result");
        }

        public static void Shapes()
        {
            foreach (var (p, type) in new[] { ("Float", "float"), ("Double", "double") })
            {
                Claim($"SmootherStep_{p}", s => Step(s, type, true));
                Claim($"SinShape_{p}", s => SinShape(s, type));
                Claim($"SymmetricPowShape_{p}", s => PowShape(s, type));
            }
            Claim("SmoothStep_Double", s => Step(s, "double", false));
            // on purpose, not our Smooth Step, that one clamps the value to 0..1 first
            On("SmoothStep_Float", s => Step(s, "float", false));
        }

        // the package runs the bare polynomial past 0 and 1 too, ours clamps to 0..1 first
        // when the input is already in 0..1 the two agree and ours is used, else build the polynomial in the
        // package's order of operations
        private static void Step(PackageNodeScope s, string type, bool smoother)
        {
            string two = $"{type},{type}";
            if (UnitRange(s, "Value"))
            {
                string step = s.Add(smoother ? "SmootherStep" : "SmoothStep", $"{type},{type},{type}");
                s.In("Value", step, "value", 0d);
                s.Out("", step, "result");
                return;
            }
            if (!smoother)
            {
                string square = s.Add("Multiply", two);
                s.In("Value", square, "a", 0d);
                s.In("Value", square, "b", 0d);
                string twice = s.Add("Multiply", two);
                s.Set(twice, "a", 2d);
                s.In("Value", twice, "b", 0d);
                string rest = s.Add("Subtract", two);
                s.Set(rest, "a", 3d);
                s.Wire(twice, "result", rest, "b");
                string curve = s.Add("Multiply", two);
                s.Wire(square, "result", curve, "a");
                s.Wire(rest, "result", curve, "b");
                s.Out("", curve, "result");
                return;
            }
            string cube = s.Add("Multiply", $"{type},{type},{type}");
            foreach (var port in new[] { "a", "b", "c" })
                s.In("Value", cube, port, 0d);
            string six = s.Add("Multiply", two);
            s.In("Value", six, "a", 0d);
            s.Set(six, "b", 6d);
            string less = s.Add("Subtract", two);
            s.Wire(six, "result", less, "a");
            s.Set(less, "b", 15d);
            string inner = s.Add("Multiply", two);
            s.In("Value", inner, "a", 0d);
            s.Wire(less, "result", inner, "b");
            string plus = s.Add("Add", two);
            s.Wire(inner, "result", plus, "a");
            s.Set(plus, "b", 10d);
            string result = s.Add("Multiply", two);
            s.Wire(cube, "result", result, "a");
            s.Wire(plus, "result", result, "b");
            s.Out("", result, "result");
        }

        // input already in 0..1 = a constant in range, a clamp to 0..1, a 0 or 1 switch, a sine shape
        private static bool UnitRange(PackageNodeScope s, string input)
        {
            if (RawColor.Number(s, input) is { } constant)
                return constant is >= 0d and <= 1d;
            return s.Feeder(input) is { Class: "Clamp01_Float" or "Clamp01_Double" or "ZeroOneFloat" or "SinShape_Float" or "SinShape_Double" };
        }

        // sin of a quarter turn of the clamped 0..1 value, in the package's order of steps
        private static void SinShape(PackageNodeScope s, string type)
        {
            string held = s.Add("Clamp", $"{type},{type},{type}");
            s.In("Value", held, "value", 0d);
            string turn = s.Add("Multiply", $"{type},{type}");
            s.Wire(held, "result", turn, "a");
            s.Set(turn, "b", (double)((float)System.Math.PI / 2f));
            string sine = s.Add("Sin", type);
            s.Wire(turn, "result", sine, "radians");
            s.Out("", sine, "result");
        }

        // OutIn leaves time and power unclamped and defaults unwired power to 1 - xlinka
        private static void PowShape(PackageNodeScope s, string type)
        {
            string ease = s.Add("EasePower", $"{type},{type},easedirection");
            s.In("Value", ease, "time", 0d);
            s.In("Power", ease, "power", 1d);
            s.Set(ease, "direction", "OutIn");
            s.Out("", ease, "result");
        }

        public static void Generic()
        {
            Claim("ValuePlusMinus", PlusMinus);
            Claim("ValueDivMulti", DivMulti);
            Claim("ValueFilterInvalid", FilterInvalid);
            // on purpose, Maths.cs divides int vectors per lane and lets int.MinValue / -1 wrap. the package gives
            // all zero when any lane cant divide
            if (TryGet("ValueDiv", out var divide))
            {
                On("ValueDiv", s =>
                {
                    if (s.Arg(0) is "int" or "long" or "int2" or "int3" or "int4" && KindOf(s.Arg(0)!) is { } k)
                    {
                        object one = Fill(k, 1);
                        var (node, port) = WholeQuotient(s, k, (n, p) => s.In("A", n, p, one), (n, p) => s.In("B", n, p, one));
                        s.Out("", node, port);
                    }
                    else
                    {
                        divide(s);
                    }
                });
            }
        }

        // any zero divisor or MinValue / -1 lane makes the whole integer vector zero - xlinka
        private static (string Node, string Port) WholeQuotient(PackageNodeScope s, Kind k, Action<string, string> a, Action<string, string> b)
        {
            string compare = k.Scalar ? "IsEqual" : "EqualPerLane";
            string flags = k.Scalar ? "bool" : "bool" + k.Lanes;
            string quotient = s.Add("Divide", $"{k.Name},{k.Name}");
            a(quotient, "a");
            b(quotient, "b");
            string zero = s.Add(compare, $"{k.Name},{k.Name}");
            b(zero, "a");
            s.Set(zero, "b", Fill(k, 0));
            string minus = s.Add(compare, $"{k.Name},{k.Name}");
            b(minus, "a");
            s.Set(minus, "b", Fill(k, -1));
            string least = s.Add(compare, $"{k.Name},{k.Name}");
            a(least, "a");
            if (k.Name == "long")
            {
                var (from, output) = LongConstant(s, long.MinValue);
                s.Wire(from, output, least, "b");
            }
            else
            {
                s.Set(least, "b", Fill(k, int.MinValue));
            }
            string wraps = s.Add("And", $"{flags},{flags}");
            s.Wire(minus, "result", wraps, "a");
            s.Wire(least, "result", wraps, "b");
            string fails = s.Add("Or", $"{flags},{flags}");
            s.Wire(zero, "result", fails, "a");
            s.Wire(wraps, "result", fails, "b");
            if (!k.Scalar)
            {
                string any = s.Add("Any", flags);
                s.Wire(fails, "result", any, "value");
                fails = any;
            }
            string pick = s.Add("Conditional", k.Name);
            s.Wire(fails, "result", pick, "condition");
            s.Set(pick, "whenTrue", Fill(k, 0));
            s.Wire(quotient, "result", pick, "whenFalse");
            return (pick, "result");
        }

        // sum colours in their shared profile or linear when the profiles differ - xlinka
        private static void PlusMinus(PackageNodeScope s)
        {
            if (s.Arg(0) is not { } type)
            {
                s.Fail("its type has no counterpart here");
                return;
            }
            string sig = $"{type},{type}";
            if (!Resolves("Add", sig) || !Resolves("Subtract", sig))
            {
                s.Fail($"there is no sum and difference of {type} here");
                return;
            }
            string profile = "sRGB";
            if (s.Node.Args[0] == "colorX")
            {
                string a = RawColor.Profile(s, s.Node, "Value"), b = RawColor.Profile(s, s.Node, "Offset");
                profile = a == b ? a : "Linear";
            }
            foreach (var (output, node) in new[] { ("Plus", "Add"), ("Minus", "Subtract") })
            {
                string op = s.Add(node, sig);
                RawColor.Into(s, "Value", profile, GraphValue.Null, (op, "a"));
                RawColor.Into(s, "Offset", profile, GraphValue.Null, (op, "b"));
                RawColor.Out(s, output, profile, op, "result");
            }
        }

        // left to right. none gives the type's zero, an unwired entry is 1
        // an int hitting a zero divisor gives 0 and stays 0 in both. an int vector goes all zero in the package, ours
        // zeroes only that lane
        private static void DivMulti(PackageNodeScope s)
        {
            if (s.Arg(0) is not { } type)
            {
                s.Fail("its type has no counterpart here");
                return;
            }
            int count = s.Node.Refs("Inputs").Count;
            if (count == 0)
            {
                s.OutConstant("", GraphValue.Null);
                return;
            }
            if (!Resolves("Divide", $"{type},{type}"))
            {
                s.Fail($"there is no division of {type} here");
                return;
            }
            var feeds = new List<Action<string, string>>();
            for (int i = 0; i < count; i++)
            {
                int at = i;
                feeds.Add((n, p) => s.InAt("Inputs", at, n, p, Identity(type)));
            }
            if (type is "int" or "long" or "int2" or "int3" or "int4" && KindOf(type) is { } whole)
            {
                // a step at a time, so one that cannot divide zeroes the rest as the package's early return does
                var (last, lastPort) = (string.Empty, string.Empty);
                for (int i = 0; i < count; i++)
                {
                    if (i == 0)
                    {
                        last = s.Add("Relay", type);
                        feeds[0](last, "value");
                        lastPort = "result";
                        continue;
                    }
                    var (before, beforePort) = (last, lastPort);
                    (last, lastPort) = WholeQuotient(s, whole, (n, p) => s.Wire(before, beforePort, n, p), feeds[i]);
                }
                s.Out("", last, lastPort);
                return;
            }
            var (node, port) = Fold(s, "Divide", type, feeds);
            s.Out("", node, port);
        }

        // value when every lane is finite, else the fallback. ints always are
        private static void FilterInvalid(PackageNodeScope s)
        {
            if (s.Arg(0) is not { } type)
            {
                s.Fail("its type has no counterpart here");
                return;
            }
            if (type is "int" or "long" or "uint" or "ulong" or "byte" or "sbyte" or "short" or "ushort" or "int2" or "int3" or "int4")
            {
                s.OutThrough("", "Value");
                return;
            }
            string? valid = null;
            if (type is "float" or "double")
            {
                string size = s.Add("Abs", type);
                s.In("Value", size, "value");
                valid = s.Add("LessOrEqual", $"{type},{type}");
                s.Wire(size, "result", valid, "a");
                s.Set(valid, "b", type == "double" ? double.MaxValue : float.MaxValue);
            }
            else if (type is "float2" or "float3" or "float4" or "colorHDR" or "floatQ")
            {
                var k = type is "colorHDR" or "floatQ" ? new Kind("float4", "float", 4, false) : KindOf(type)!.Value;
                string size = s.Add("Abs", k.Name);
                if (type == "colorHDR")
                    ColorNumbers(s, "Value", "sRGB", null, size, "value");
                else if (type == "floatQ")
                    RotationNumbers(s, "Value", size, "value");
                else
                    s.In("Value", size, "value");
                valid = Finite(s, k, size, "result");
            }
            else if (KindOf(type) is { Matrix: true } m)
            {
                string rows = s.Add("UnpackRows", m.Name);
                s.In("Value", rows, "matrix");
                var row = new Kind("float" + m.Size, "float", m.Size, false);
                valid = s.Add("And", Repeat("bool", m.Size));
                for (int i = 0; i < m.Size; i++)
                {
                    string size = s.Add("Abs", row.Name);
                    s.Wire(rows, "row" + i, size, "value");
                    s.Wire(Finite(s, row, size, "result"), "result", valid, Lettered(i));
                }
            }
            if (valid == null)
            {
                s.Fail($"the lanes of {type} cannot be read here");
                return;
            }
            string pick = s.Add("Conditional", type);
            s.Wire(valid, "result", pick, "condition");
            s.In("Value", pick, "whenTrue");
            s.In("Fallback", pick, "whenFalse", GraphValue.Null);
            s.Out("", pick, "result");
        }

        // every lane's abs within max finite float, NaN and infinity fail
        private static string Finite(PackageNodeScope s, Kind k, string node, string port)
        {
            string lanes = s.Add("LessOrEqualPerLane", $"{k.Name},{k.Name}");
            s.Wire(node, port, lanes, "a");
            s.Set(lanes, "b", Fill(k, float.MaxValue));
            string all = s.Add("All", "bool" + k.Lanes);
            s.Wire(lanes, "result", all, "value");
            return all;
        }

        private static readonly string[] Integers = { "byte", "sbyte", "short", "ushort", "int", "uint", "long", "ulong" };

        public static void Binary()
        {
            foreach (var t in Integers)
            {
                Claim($"ExtractBits_{t}", s => ExtractBits(s, t));
                Claim($"ComposeBits_{t}", s => ComposeBits(s, t));
            }
            Claim("Adder", s => Adder(s, true));
            Claim("HalfAdder", s => Adder(s, false));
            Claim("BooleanCounter", BooleanCounter);
            foreach (var (cls, from) in new[] { ("FloatAsUInt", "float"), ("DoubleAsULong", "double"), ("HalfAsUShort", "half") })
                Claim(cls, s => One(s, "FloatBits", from, "Value", "value", "bits"));
            foreach (var (cls, from) in new[] { ("UIntAsFloat", "uint"), ("ULongAsDouble", "ulong"), ("UShortAsHalf", "ushort") })
                Claim(cls, s => One(s, "FloatFromBits", from, "Value", "bits", "value"));
            Claim("CharToString", s => One(s, "CharToText", null, "Input", "character", "result"));
            // the implicit cast the package puts between a nullable value and an object wire, ours has one wire kind
            Claim("NullableToObjectCast", s => s.OutThrough("", "Input"));
        }

        private static int Width(string type) => type switch
        {
            "byte" or "sbyte" => 8,
            "short" or "ushort" => 16,
            "int" or "uint" => 32,
            _ => 64,
        };

        private static void ExtractBits(PackageNodeScope s, string type)
        {
            if (type is "byte" or "sbyte")
            {
                string bits = s.Add("ExtractBits", type);
                s.In("Integer", bits, "value");
                for (int i = 0; i < 8; i++)
                    s.Out($"Bit{i}", bits, $"bit{i}");
                return;
            }
            for (int i = 0; i < Width(type); i++)
            {
                if (!s.IsRead($"Bit{i}"))
                    continue;
                string bit = s.Add("GetBit", $"{type},int");
                s.In("Integer", bit, "value");
                s.Set(bit, "index", (double)i);
                s.Out($"Bit{i}", bit, "bit");
            }
        }

        // bits set one at a time on zero, an unfed bit reads false so stays clear
        private static void ComposeBits(PackageNodeScope s, string type)
        {
            if (type == "sbyte")
            {
                string bits = s.Add("ComposeBits");
                for (int i = 0; i < 8; i++)
                    s.In($"Bit{i}", bits, $"bit{i}");
                s.Out("", bits, "signed");
                return;
            }
            string? last = null;
            for (int i = 0; i < Width(type); i++)
            {
                if (!s.Wired($"Bit{i}"))
                    continue;
                string set = s.Add("SetBit", $"{type},int,bool");
                if (last != null)
                    s.Wire(last, "result", set, "value");
                s.Set(set, "index", (double)i);
                s.In($"Bit{i}", set, "bit", false);
                last = set;
            }
            if (last == null)
                s.OutConstant("", GraphValue.Null);
            else
                s.Out("", last, "result");
        }

        // our And reads unwired as true, the package's inputs read false
        private static void Adder(PackageNodeScope s, bool full)
        {
            string sum = s.Add("Xor", full ? "bool,bool,bool" : "bool,bool");
            s.In("A", sum, "a", false);
            s.In("B", sum, "b", false);
            if (full)
                s.In("CarryIn", sum, "c", false);
            s.Out("Y", sum, "result");
            string both = s.Add("And", "bool,bool");
            s.In("A", both, "a", false);
            s.In("B", both, "b", false);
            if (!full)
            {
                s.Out("CarryOut", both, "result");
                return;
            }
            string half = s.Add("Xor", "bool,bool");
            s.In("A", half, "a", false);
            s.In("B", half, "b", false);
            string carried = s.Add("And", "bool,bool");
            s.In("CarryIn", carried, "a", false);
            s.Wire(half, "result", carried, "b");
            string carry = s.Add("Or", "bool,bool");
            s.Wire(both, "result", carry, "a");
            s.Wire(carried, "result", carry, "b");
            s.Out("CarryOut", carry, "result");
        }

        private static void BooleanCounter(PackageNodeScope s)
        {
            int count = s.Node.Refs("Booleans").Count;
            s.OutConstant("TotalCount", (double)count);
            if (count == 0)
            {
                s.OutConstant("TrueCount", 0d);
                s.OutConstant("FalseCount", 0d);
                return;
            }
            var feeds = new List<Action<string, string>>();
            for (int i = 0; i < count; i++)
            {
                int at = i;
                feeds.Add((n, p) =>
                {
                    string one = s.Add("Conditional", "int");
                    s.InAt("Booleans", at, one, "condition", false);
                    s.Set(one, "whenTrue", 1d);
                    s.Set(one, "whenFalse", 0d);
                    s.Wire(one, "result", n, p);
                });
            }
            var (sum, port) = Fold(s, "Add", "int", feeds);
            s.Out("TrueCount", sum, port);
            string falses = s.Add("Subtract", "int,int");
            s.Set(falses, "a", (double)count);
            s.Wire(sum, port, falses, "b");
            s.Out("FalseCount", falses, "result");
        }

        private static readonly string[] Numbers = { "byte", "sbyte", "short", "ushort", "int", "uint", "long", "ulong", "float", "double", "char" };

        public static void Casts()
        {
            foreach (var from in Numbers)
            {
                foreach (var to in Numbers)
                {
                    if (from != to)
                        Claim($"Cast_{from}_To_{to}", s => NumberCast(s, from, to));
                }
            }
            foreach (var e in new[] { "bool", "int", "float", "double" })
            {
                for (int n = 2; n <= 4; n++)
                {
                    for (int m = 2; m <= 4; m++)
                    {
                        if (m != n)
                            Claim($"Cast_{e}{n}_To_{e}{m}", (s, k) => VectorCast(s, k[0], k[1]), $"{e}{n}", $"{e}{m}");
                    }
                    if (e == "bool")
                        continue;
                    foreach (var other in new[] { "int", "float", "double" })
                    {
                        if (other != e)
                            Claim($"Cast_{e}{n}_To_{other}{n}", (s, k) => VectorCast(s, k[0], k[1]), $"{e}{n}", $"{other}{n}");
                    }
                }
            }
            foreach (var p in new[] { "float", "double" })
            {
                for (int n = 2; n <= 4; n++)
                {
                    for (int m = 2; m <= 4; m++)
                    {
                        if (m != n)
                            Claim($"Cast_{p}{n}x{n}_To_{p}{m}x{m}", (s, k) => MatrixCast(s, k[0], k[1]), $"{p}{n}x{n}", $"{p}{m}x{m}");
                    }
                    string other = p == "float" ? "double" : "float";
                    Claim($"Cast_{p}{n}x{n}_To_{other}{n}x{n}", s => s.OutThrough("", "Input"));
                }
            }
            Claim("Cast_floatQ_To_doubleQ", s => s.OutThrough("", "Input"));
            Claim("Cast_doubleQ_To_floatQ", s => s.OutThrough("", "Input"));
            Claim("Cast_color_To_colorX", s => s.OutThrough("", "Input"));
            Claim("Cast_colorX_To_color", BaseColor);
            Claim("Cast_color_To_float4", s => ColorNumbersOut(s, false));
            Claim("Cast_colorX_To_float4", s => ColorNumbersOut(s, true));
            // a colorX made of four numbers is linear in the package
            Claim("Cast_float4_To_color", s => ColorOutOfInput(s, false));
            Claim("Cast_float4_To_colorX", s => ColorOutOfInput(s, true));
            foreach (var t in new[] { "float", "double" })
            {
                Claim($"Legacy_Cast_{t}_To_int", (s, k) => Legacy(s, k[0], t == "double"), t);
                for (int n = 2; n <= 4; n++)
                    Claim($"Legacy_Cast_{t}{n}_To_int{n}", (s, k) => Legacy(s, k[0], false), $"{t}{n}");
            }
        }

        // colorX numbers in its own profile, as a plain colour
        private static void BaseColor(PackageNodeScope s)
        {
            if (RawColor.Profile(s, s.Node, "Input") != "Linear")
            {
                s.OutThrough("", "Input");
                return;
            }
            string linear = s.Add("ColorToLinear", "colorHDR");
            s.In("Input", linear, "value");
            s.Out("", linear, "color");
        }

        private static void ColorNumbersOut(PackageNodeScope s, bool tagged)
        {
            string relay = s.Add("Relay", "float4");
            ColorNumbers(s, "Input", tagged ? RawColor.Profile(s, s.Node, "Input") : "sRGB", null, relay, "value");
            s.Out("", relay, "result");
        }

        private static void ColorOutOfInput(PackageNodeScope s, bool linear)
        {
            string relay = s.Add("Relay", "float4");
            s.In("Input", relay, "value");
            ColorOut(s, "", relay, "result", linear);
        }

        // number to number like a C# cast, fractions truncate toward zero and saturate at the targets ends like
        // current .NET, older runtimes gave int.MinValue there, cheers .NET. ints keep their low bits
        private static void NumberCast(PackageNodeScope s, string from, string to)
        {
            var (node, port) = Convert(s, (n, p) => s.In("Input", n, p), from, to);
            s.Out("", node, port);
        }

        private static (string Node, string Port) Convert(PackageNodeScope s, Action<string, string> feed, string from, string to)
        {
            if (from == to)
            {
                string relay = s.Add("Relay", from == "code" ? "int" : from);
                feed(relay, "value");
                return (relay, "result");
            }
            if (from == "char")
            {
                string code = s.Add("CharToCode");
                feed(code, "character");
                return to == "int" ? (code, "code") : Convert(s, (n, p) => s.Wire(code, "code", n, p), "code", to);
            }
            if (to == "char")
            {
                var (low, port) = Convert(s, feed, from, "ushort");
                string wide = s.Add("ToInt", "ushort");
                s.Wire(low, port, wide, "value");
                string character = s.Add("CodeToChar");
                s.Wire(wide, "result", character, "code");
                return (character, "character");
            }
            if (to is "float" or "double" || from is "float" or "double")
                return To(s, feed, to, from == "code" ? "int" : from);
            return WholeCast(s, feed, from, to);
        }

        private static (string Node, string Port) To(PackageNodeScope s, Action<string, string> feed, string to, string from)
        {
            string node = s.Add(to switch
            {
                "byte" => "ToByte",
                "sbyte" => "ToSByte",
                "short" => "ToShort",
                "ushort" => "ToUShort",
                "int" => "ToInt",
                "uint" => "ToUInt",
                "long" => "ToLong",
                "ulong" => "ToULong",
                "float" => "ToFloat",
                _ => "ToDouble",
            }, from);
            feed(node, "value");
            return (node, "result");
        }

        private static (int Bits, bool Signed) Bits(string type) => type switch
        {
            "byte" => (8, false),
            "sbyte" => (8, true),
            "short" => (16, true),
            "ushort" or "code" => (16, false),
            "int" => (32, true),
            "uint" => (32, false),
            "long" => (64, true),
            _ => (64, false),
        };

        // int to int unchecked, low bits kept, read with the targets sign. ours saturates so a value that might not
        // fit gets cut to its bits first
        // "code" is a char code, int 0..65535
        private static (string Node, string Port) WholeCast(PackageNodeScope s, Action<string, string> feed, string from, string to)
        {
            var (fw, fs) = Bits(from);
            var (tw, ts) = Bits(to);
            string clr = from == "code" ? "int" : from;
            bool fits = fs ? ts && tw >= fw : tw > fw || (tw == fw && !ts);
            if (fits)
                return To(s, feed, to, clr);
            if (tw < 64)
            {
                var low = AsLong(s, feed, clr);
                string bits;
                if (!ts)
                {
                    bits = s.Add("And", "long,long");
                    low(bits, "a");
                    s.Set(bits, "b", (double)((1L << tw) - 1));
                }
                else
                {
                    string up = s.Add("ShiftLeft", "long,int");
                    low(up, "value");
                    s.Set(up, "count", (double)(64 - tw));
                    bits = s.Add("ShiftRight", "long,int");
                    s.Wire(up, "result", bits, "value");
                    s.Set(bits, "count", (double)(64 - tw));
                }
                return To(s, (n, p) => s.Wire(bits, "result", n, p), to, "long");
            }
            if (to == "long")
            {
                string high = s.Add("ShiftRight", "ulong,int");
                feed(high, "value");
                s.Set(high, "count", 32d);
                string top = s.Add("ToLong", "ulong");
                s.Wire(high, "result", top, "value");
                string lifted = s.Add("ShiftLeft", "long,int");
                s.Wire(top, "result", lifted, "value");
                s.Set(lifted, "count", 32d);
                string lowBits = s.Add("And", "ulong,ulong");
                feed(lowBits, "a");
                s.Set(lowBits, "b", 4294967295d);
                string bottom = s.Add("ToLong", "ulong");
                s.Wire(lowBits, "result", bottom, "value");
                string joined = s.Add("Or", "long,long");
                s.Wire(lifted, "result", joined, "a");
                s.Wire(bottom, "result", joined, "b");
                return (joined, "result");
            }
            var whole = AsLong(s, feed, clr);
            string down = s.Add("ShiftRight", "long,int");
            whole(down, "value");
            s.Set(down, "count", 32d);
            string topBits = s.Add("And", "long,long");
            s.Wire(down, "result", topBits, "a");
            s.Set(topBits, "b", 4294967295d);
            string topUnsigned = s.Add("ToULong", "long");
            s.Wire(topBits, "result", topUnsigned, "value");
            string raised = s.Add("ShiftLeft", "ulong,int");
            s.Wire(topUnsigned, "result", raised, "value");
            s.Set(raised, "count", 32d);
            string lowWord = s.Add("And", "long,long");
            whole(lowWord, "a");
            s.Set(lowWord, "b", 4294967295d);
            string lowUnsigned = s.Add("ToULong", "long");
            s.Wire(lowWord, "result", lowUnsigned, "value");
            string join = s.Add("Or", "ulong,ulong");
            s.Wire(raised, "result", join, "a");
            s.Wire(lowUnsigned, "result", join, "b");
            return (join, "result");
        }

        // long holding the source bits. a ulong keeps only its low 32 here, enough for any target under 64 bits
        private static Action<string, string> AsLong(PackageNodeScope s, Action<string, string> feed, string type)
        {
            if (type == "long")
                return feed;
            string widened;
            if (type == "ulong")
            {
                string low = s.Add("And", "ulong,ulong");
                feed(low, "a");
                s.Set(low, "b", 4294967295d);
                widened = s.Add("ToLong", "ulong");
                s.Wire(low, "result", widened, "value");
            }
            else
            {
                widened = s.Add("ToLong", type);
                feed(widened, "value");
            }
            return (n, p) => s.Wire(widened, "result", n, p);
        }

        // lanes kept in order, extra lanes zero or false, each lane cast like a single number
        private static void VectorCast(PackageNodeScope s, Kind from, Kind to)
        {
            if (from.Name == to.Name)
            {
                s.OutThrough("", "Input");
                return;
            }
            if (from.Lanes == to.Lanes && from.Elem == "int" && to.Elem == "float")
            {
                One(s, "ToFloat", from.Name, "Input", "value", "result");
                return;
            }
            string split = Split(s, "Input", from);
            string make = Make(s, to);
            for (int i = 0; i < System.Math.Min(from.Lanes, to.Lanes); i++)
            {
                if (from.Elem == to.Elem)
                {
                    s.Wire(split, Xyzw[i], make, Xyzw[i]);
                    continue;
                }
                string lane = s.Add(to.Elem == "int" ? "ToInt" : "ToFloat", from.Elem);
                s.Wire(split, Xyzw[i], lane, "value");
                s.Wire(lane, "result", make, Xyzw[i]);
            }
            s.Out("", make, "vector");
        }

        // matrix casts retain the top left and zero the rest including the diagonal - xlinka
        private static void MatrixCast(PackageNodeScope s, Kind from, Kind to)
        {
            int n = from.Size, m = to.Size;
            string rows = s.Add("UnpackRows", from.Name);
            s.In("Input", rows, "matrix", GraphValue.Null);
            string pack = s.Add("PackRows", Repeat("float" + m, m));
            int kept = System.Math.Min(n, m);
            for (int r = 0; r < kept; r++)
            {
                string split = s.Add("SplitVector", "float" + n);
                s.Wire(rows, "row" + r, split, "vector");
                string make = s.Add("MakeVector", Repeat("float", m));
                for (int c = 0; c < kept; c++)
                    s.Wire(split, Xyzw[c], make, Xyzw[c]);
                s.Wire(make, "vector", pack, "row" + r);
            }
            s.Out("", pack, "matrix");
        }

        // the packages legacy cast, int.MaxValue and up gives int.MinValue per lane, cursed
        private static void Legacy(PackageNodeScope s, Kind from, bool wide)
        {
            string type = wide ? "double" : "float";
            double edge = wide ? 2147483647d : 2147483648d;
            if (from.Scalar)
            {
                var (node, port) = LegacyLane(s, type, edge, (n, p) => s.In("Input", n, p));
                s.Out("", node, port);
                return;
            }
            string split = Split(s, "Input", from);
            string make = s.Add("MakeVector", Repeat("int", from.Lanes));
            for (int i = 0; i < from.Lanes; i++)
            {
                string lane = Xyzw[i];
                var (node, port) = LegacyLane(s, "float", edge, (n, p) => s.Wire(split, lane, n, p));
                s.Wire(node, port, make, lane);
            }
            s.Out("", make, "vector");
        }

        private static (string Node, string Port) LegacyLane(PackageNodeScope s, string type, double edge, Action<string, string> feed)
        {
            string past = s.Add("GreaterOrEqual", $"{type},{type}");
            feed(past, "a");
            s.Set(past, "b", edge);
            string cast = s.Add("ToInt", type);
            feed(cast, "value");
            string pick = s.Add("Conditional", "int");
            s.Wire(past, "result", pick, "condition");
            s.Set(pick, "whenTrue", (double)int.MinValue);
            s.Wire(cast, "result", pick, "whenFalse");
            return (pick, "result");
        }

        public static void Colors()
        {
            foreach (var x in new[] { "Color", "ColorX" })
            {
                bool tagged = x == "ColorX";
                foreach (var part in new[] { "Red", "Green", "Blue", "Alpha", "Hue", "Saturation", "Value", "RedHDR", "GreenHDR", "BlueHDR", "ValueHDR" })
                    Claim($"{x}Add{part}", s => ChannelEdit(s, "AddToColorChannel", part, tagged));
                foreach (var part in new[] { "Red", "Green", "Blue", "Alpha", "RGB", "Hue", "Saturation", "Value" })
                    Claim($"{x}Mul{part}", s => ChannelEdit(s, "MultiplyColorChannel", part, tagged));
                foreach (var part in new[] { "Red", "Green", "Blue", "Alpha", "Hue", "Saturation", "Value" })
                    Claim($"{x}Set{part}", s => ChannelEdit(s, "SetColorChannel", part, tagged));
                Claim($"{x}Luminance", s =>
                {
                    string luminance = s.Add("ColorLuminance", "colorHDR");
                    RawColor.Into(s, "Color", Tag(s, "Color", tagged), null, (luminance, "value"));
                    s.Out("", luminance, "luminance");
                });
                Claim($"{x}ToHSL", s => ToHsl(s, tagged));
                Claim($"{x}ToHSV", s =>
                {
                    string hsv = s.Add("ColorToHsv", "colorHDR");
                    RawColor.Into(s, "C", Tag(s, "C", tagged), null, (hsv, "value"));
                    s.Out("H", hsv, "hue");
                    s.Out("S", hsv, "saturation");
                    s.Out("V", hsv, "brightness");
                });
                Claim($"HSL_To{x}", s => FromHsl(s, tagged));
                Claim($"{x}MultiplicativeBlend", s => Blend(s, "Multiply", tagged));
                Claim($"{x}AdditiveBlend", s => Blend(s, "Add", tagged));
                Claim($"{x}SoftAdditiveBlend", s => Blend(s, "Soft", tagged));
                Claim($"{x}AlphaBlend", s => Blend(s, "Alpha", tagged));
                // the package returns these as a linear colorX, the plain ones as the same numbers
                Claim($"Wavelength{x}", s => Spectrum(s, "WavelengthColor", "Wavelength", "nanometers", tagged));
                Claim($"BlackBody{x}", s => Spectrum(s, "BlackBodyColor", "Temperature", "kelvin", tagged));
            }
            // on purpose, the package reads an unwired amount as 0 and our Multiply Channel reads 1
            foreach (var part in new[] { "RGB", "Value", "Alpha" })
                On($"ColorXMul{part}", s => ChannelEdit(s, "MultiplyColorChannel", part, true));
            // on purpose, unwired saturation and value are 0 in the package, 1 in our From HSV HDR
            On("HSV_ToColorX", s =>
            {
                string make = s.Add("FromHsvHdr");
                s.In("H", make, "hue", 0d);
                s.In("S", make, "saturation", 0d);
                s.In("V", make, "brightness", 0d);
                RawColor.Out(s, "", RawColor.Setting(s, s.Node, "TargetProfile", "sRGB"), make, "color");
            });
            Claim("ColorHue", s =>
            {
                string make = s.Add("FromHsvHdr");
                s.In("Hue", make, "hue", 0d);
                s.Set(make, "saturation", 1d);
                s.Set(make, "brightness", 1d);
                s.Out("", make, "color");
            });
            Claim("HSV_ToColor", s =>
            {
                string make = s.Add("FromHsvHdr");
                s.In("H", make, "hue", 0d);
                s.In("S", make, "saturation", 0d);
                s.In("V", make, "brightness", 0d);
                s.Out("", make, "color");
            });
            Claim("InvertColor", s => One(s, "InvertColor", "colorHDR", "Color", "value", "color"));
            Claim("ColorFromHexCode", s =>
            {
                string parse = s.Add("ColorFromHex");
                s.In("HexCode", parse, "hex");
                s.Out("Color", parse, "color");
                s.Out("Parsed", parse, "parsed");
            });
            if (TryGet("ColorXToHexCode", out var hex))
                Claim("ColorToHexCode", hex);
            foreach (var (cls, inverse) in new[] { ("ApplyHDRGammaColorX", false), ("ApplyHDRInverseGammaColorX", true) })
            {
                Claim(cls, s =>
                {
                    string profile = RawColor.Profile(s, s.Node, "Color");
                    string bend = s.Add("HdrGamma");
                    RawColor.Into(s, "Color", profile, null, (bend, "value"));
                    s.In("Gamma", bend, "gamma", 2.2d);
                    s.Set(bend, "inverse", inverse);
                    RawColor.Out(s, "", profile, bend, "color");
                });
            }
            Claim("ComposeColorX", s =>
            {
                if (RawColor.Setting(s, s.Node, "Profile", "sRGB") != "Linear")
                {
                    s.OutThrough("", "BaseColor");
                    return;
                }
                string srgb = s.Add("ColorToSrgb", "colorHDR");
                s.In("BaseColor", srgb, "value");
                s.Out("", srgb, "color");
            });
            Claim("GetColorXBaseColor", s => BaseNumbers(s, "Color", ""));
            Claim("DecomposeColorX", s =>
            {
                BaseNumbers(s, "Color", "BaseColor");
                s.OutConstant("Profile", RawColor.Profile(s, s.Node, "Color"));
            });
            // profile is read off the graph at import, colours here carry no profile at runtime
            Claim("GetColorXProfile", s => s.OutConstant("", RawColor.Profile(s, s.Node, "Color")));
            Claim("ColorXToProfile", s =>
            {
                if (RawColor.Setting(s, s.Node, "Profile", "sRGB") != "Linear")
                {
                    s.OutThrough("", "Color");
                    return;
                }
                string linear = s.Add("ColorToLinear", "colorHDR");
                s.In("Color", linear, "value");
                s.Out("", linear, "color");
            });
        }

        private static string Tag(PackageNodeScope s, string input, bool tagged) => tagged ? RawColor.Profile(s, s.Node, input) : "sRGB";

        // colorX numbers in its own profile, as a plain colour
        private static void BaseNumbers(PackageNodeScope s, string input, string output)
        {
            if (RawColor.Profile(s, s.Node, input) != "Linear")
            {
                s.OutThrough(output, input);
                return;
            }
            string linear = s.Add("ColorToLinear", "colorHDR");
            s.In(input, linear, "value");
            s.Out(output, linear, "color");
        }

        // unwired amount is 0 and non-HDR Value additions cap brightness at 1 - xlinka
        private static void ChannelEdit(PackageNodeScope s, string node, string part, bool tagged)
        {
            bool hdr = part.EndsWith("HDR", StringComparison.Ordinal);
            string name = hdr ? part[..^3] : part;
            string channel = name == "Value" ? "Brightness" : name;
            string profile = channel == "Alpha" ? "sRGB" : Tag(s, "Color", tagged);
            string edit = s.Add(node == "AddToColorChannel" && name == "Value" && !hdr ? "SetColorChannel" : node, "colorHDR,colorchannel,float");
            s.Set(edit, "channel", channel);
            RawColor.Into(s, "Color", profile, null, (edit, "value"));
            if (node == "AddToColorChannel" && name == "Value" && !hdr)
            {
                string hsv = s.Add("ColorToHsv", "colorHDR");
                RawColor.Into(s, "Color", profile, null, (hsv, "value"));
                string sum = s.Add("Add", "float,float");
                s.Wire(hsv, "brightness", sum, "a");
                s.In("Value", sum, "b", 0d);
                string held = s.Add("Clamp", "float,float,float");
                s.Wire(sum, "result", held, "value");
                s.Wire(held, "result", edit, "amount");
            }
            else
            {
                s.In("Value", edit, "amount", 0d);
            }
            RawColor.Out(s, "", profile, edit, "color");
        }

        // ours reads HSL off a colour clamped to 0..1, the package splits an overbright one by its gain
        private static void ToHsl(PackageNodeScope s, bool tagged)
        {
            string held = s.Add("HdrToColor");
            RawColor.Into(s, "C", Tag(s, "C", tagged), null, (held, "value"));
            string hsl = s.Add("ColorToHsl");
            s.Wire(held, "color", hsl, "value");
            s.Out("H", hsl, "hue");
            s.Out("S", hsl, "saturation");
            s.Out("L", hsl, "lightness");
        }

        // unwired all three are 0 in the package
        // ours clamps saturation and lightness to 0..1 and wraps the hue. the package takes the hues remainder so a
        // negative hue gives fuck all colour there
        private static void FromHsl(PackageNodeScope s, bool tagged)
        {
            string hsl = s.Add("FromHsl");
            s.In("H", hsl, "hue", 0d);
            s.In("S", hsl, "saturation", 0d);
            s.In("L", hsl, "lightness", 0d);
            string wide = s.Add("ColorToHdr");
            s.Wire(hsl, "color", wide, "value");
            RawColor.Out(s, "", tagged ? RawColor.Setting(s, s.Node, "TargetProfile", "sRGB") : "sRGB", wide, "color");
        }

        private static void Spectrum(PackageNodeScope s, string node, string input, string port, bool tagged)
        {
            string glow = s.Add(node);
            s.In(input, glow, port, 0d);
            string wide = s.Add("ColorToHdr");
            s.Wire(glow, "color", wide, "value");
            RawColor.Out(s, "", tagged ? "Linear" : "sRGB", wide, "color");
        }

        // Multiply uses the shared colour profile or linear
        // other blends use raw channels and clamp summed alpha at 1
        // Alpha mixes rgb using source alpha alone - xlinka
        private static void Blend(PackageNodeScope s, string mode, bool tagged)
        {
            if (mode == "Multiply")
            {
                string a = Tag(s, "Source", tagged), b = Tag(s, "Destination", tagged);
                string profile = a == b ? a : "Linear";
                string product = s.Add("Multiply", "colorHDR,colorHDR");
                RawColor.Into(s, "Source", profile, GraphValue.Null, (product, "a"));
                RawColor.Into(s, "Destination", profile, GraphValue.Null, (product, "b"));
                RawColor.Out(s, "", profile, product, "result");
                return;
            }
            string srcProfile = Tag(s, "Source", tagged), dstProfile = Tag(s, "Destination", tagged);
            void Src(string node, string port) => RawColor.Into(s, "Source", srcProfile, GraphValue.Null, (node, port));
            void Dst(string node, string port) => RawColor.Into(s, "Destination", dstProfile, GraphValue.Null, (node, port));
            string srcSplit = s.Add("SplitColor", "colorHDR"), dstSplit = s.Add("SplitColor", "colorHDR");
            Src(srcSplit, "value");
            Dst(dstSplit, "value");
            string rgb;
            switch (mode)
            {
                case "Add":
                    rgb = s.Add("Add", "colorHDR,colorHDR");
                    Src(rgb, "a");
                    Dst(rgb, "b");
                    break;
                case "Soft":
                    {
                        string rest = s.Add("Subtract", "colorHDR,colorHDR");
                        s.Set(rest, "a", new[] { 1d, 1d, 1d, 1d });
                        Dst(rest, "b");
                        string scaled = s.Add("Multiply", "colorHDR,colorHDR");
                        Src(scaled, "a");
                        s.Wire(rest, "result", scaled, "b");
                        rgb = s.Add("Add", "colorHDR,colorHDR");
                        s.Wire(scaled, "result", rgb, "a");
                        Dst(rgb, "b");
                        break;
                    }
                default:
                    {
                        string share = s.Add("Clamp", "float,float,float");
                        s.Wire(srcSplit, "a", share, "value");
                        string left = s.Add("Subtract", "float,float");
                        s.Set(left, "a", 1d);
                        s.Wire(share, "result", left, "b");
                        string front = s.Add("Multiply", "colorHDR,float");
                        Src(front, "a");
                        s.Wire(share, "result", front, "b");
                        string back = s.Add("Multiply", "colorHDR,float");
                        Dst(back, "a");
                        s.Wire(left, "result", back, "b");
                        rgb = s.Add("Add", "colorHDR,colorHDR");
                        s.Wire(front, "result", rgb, "a");
                        s.Wire(back, "result", rgb, "b");
                        break;
                    }
            }
            string lanes = s.Add("SplitColor", "colorHDR");
            s.Wire(rgb, "result", lanes, "value");
            string alphas = s.Add("Add", "float,float");
            s.Wire(srcSplit, "a", alphas, "a");
            s.Wire(dstSplit, "a", alphas, "b");
            string alpha = s.Add("Min", "float,float");
            s.Wire(alphas, "result", alpha, "a");
            s.Set(alpha, "b", 1d);
            string make = s.Add("MakeHdrColor");
            for (int i = 0; i < 3; i++)
                s.Wire(lanes, Rgba[i], make, Rgba[i]);
            s.Wire(alpha, "result", make, "a");
            s.Out("", make, "color");
        }

        public static void RotationLanes()
        {
            foreach (var q in new[] { "FloatQ", "DoubleQ" })
            {
                Claim($"Pack_{q}", s =>
                {
                    string make = s.Add("MakeRotation");
                    for (int i = 0; i < 4; i++)
                        s.In(Xyzw[i].ToUpperInvariant(), make, Xyzw[i], 0d);
                    s.Out("", make, "rotation");
                });
                Claim($"Unpack_{q}", s =>
                {
                    string split = s.Add("SplitRotation");
                    s.In("V", split, "rotation", GraphValue.Null);
                    for (int i = 0; i < 4; i++)
                        s.Out(Xyzw[i].ToUpperInvariant(), split, Xyzw[i]);
                });
                Claim($"IsInfinity_{q}", s =>
                {
                    string size = s.Add("Abs", "float4");
                    RotationNumbers(s, "Value", size, "value");
                    string lanes = s.Add("GreaterThanPerLane", "float4,float4");
                    s.Wire(size, "result", lanes, "a");
                    s.Set(lanes, "b", new[] { (double)float.MaxValue, float.MaxValue, float.MaxValue, float.MaxValue });
                    string any = s.Add("Any", "bool4");
                    s.Wire(lanes, "result", any, "value");
                    s.Out("", any, "result");
                });
            }
            foreach (var (vector, rotation) in new[] { ("float4", "floatQ"), ("double4", "doubleQ") })
            {
                Claim($"Cast_{rotation}_To_{vector}", s =>
                {
                    string relay = s.Add("Relay", "float4");
                    RotationNumbers(s, "Input", relay, "value");
                    s.Out("", relay, "result");
                });
                Claim($"Cast_{vector}_To_{rotation}", s =>
                {
                    string split = s.Add("SplitVector", "float4");
                    s.In("Input", split, "vector");
                    string make = s.Add("MakeRotation");
                    for (int i = 0; i < 4; i++)
                        s.Wire(split, Xyzw[i], make, Xyzw[i]);
                    s.Out("", make, "rotation");
                });
            }
        }

        // unwired rotations convert to four zeroes - xlinka
        private static void RotationNumbers(PackageNodeScope s, string input, string node, string port)
        {
            string split = s.Add("SplitRotation");
            s.In(input, split, "rotation", GraphValue.Null);
            string make = s.Add("MakeVector", "float,float,float,float");
            for (int i = 0; i < 4; i++)
                s.Wire(split, Xyzw[i], make, Xyzw[i]);
            s.Wire(make, "vector", node, port);
        }

        public static void Enums()
        {
            foreach (var number in new[] { "Byte", "Sbyte", "Short", "Ushort", "Int", "Uint", "Long", "Ulong" })
            {
                string type = number.ToLowerInvariant();
                Claim($"EnumTo{number}", s => EnumToNumber(s, type, false));
                Claim($"TryEnumTo{number}", s => EnumToNumber(s, type, true));
                Claim($"{number}ToEnum", s => NumberToEnum(s, type, false));
                Claim($"Try{number}ToEnum", s => NumberToEnum(s, type, true));
            }
            Claim("ShiftEnum", s =>
            {
                if (EnumType(s) is not { } type)
                {
                    s.Fail("its type has no counterpart here");
                    return;
                }
                if (type == "chirality")
                {
                    ChiralityStep(s, null);
                    return;
                }
                string shift = s.Add("ShiftEnum", type);
                s.In("Value", shift, "value");
                s.In("Delta", shift, "steps", 0d);
                s.Out("", shift, "shifted");
            });
            // on purpose, WorldC's version only takes FamilyC's enums so Chirality, BodyNode and the rest fail there
            On("TryEnumToInt", s => EnumToNumber(s, "int", true));
            // on purpose, the plain handler steps our Chirality through None and the packages Chirality has no None
            foreach (var (cls, delta) in new[] { ("NextValue", 1), ("PreviousValue", -1) })
            {
                if (!TryGet(cls, out var plain))
                    continue;
                On(cls, s =>
                {
                    if (s.Arg(0) == "chirality")
                        ChiralityStep(s, delta);
                    else
                        plain(s);
                });
            }
        }

        // the package cycles Left and Right only, ours has None before them
        // worked on the packages numbers, Left 0 Right 1, wrapped mod 2
        // unwired is Left in the package, ours would be None
        private static void ChiralityStep(PackageNodeScope s, int? delta)
        {
            string number = s.Add("EnumToNumber", "chirality");
            s.In("Value", number, "value", "Left");
            string sum = s.Add("Add", "int,int,int");
            s.Wire(number, "number", sum, "a");
            if (delta is { } steps)
                s.Set(sum, "b", (double)steps);
            else
                s.In("Delta", sum, "b", 0d);
            s.Set(sum, "c", -1d);
            string wrapped = s.Add("Repeat", "int,int");
            s.Wire(sum, "result", wrapped, "value");
            s.Set(wrapped, "length", 2d);
            string back = s.Add("Add", "int,int");
            s.Wire(wrapped, "result", back, "a");
            s.Set(back, "b", 1d);
            string make = s.Add("NumberToEnum", "chirality");
            s.Wire(back, "result", make, "number");
            s.Out("", make, "value");
        }

        // package enum we have, translated via FamilyC or with the same names and numbers
        private static string? EnumType(PackageNodeScope s)
        {
            if (FamilyC.EnumOf(s.Node.Args.Count > 0 ? s.Node.Args[0] : null) is { } named)
                return named;
            return s.Arg(0) is { } ours && ScriptTypes.TryGet(ours, out var type) && type.ClrType.IsEnum ? ours : null;
        }

        // package number minus ours for enums with matching names. Chirality has no None there, Left is 0 vs our 1
        // null when the numbers don't line up at all
        private static int? Offset(string type) => type switch
        {
            "chirality" => -1,
            "headOutputDevice" or "worldAccessLevel" => null,
            _ => 0,
        };

        private static (string Node, string Port) Shifted(PackageNodeScope s, string node, string port, int offset)
        {
            if (offset == 0)
                return (node, port);
            string move = s.Add("Add", "int,int");
            s.Wire(node, port, move, "a");
            s.Set(move, "b", (double)offset);
            return (move, "result");
        }

        // Try, a number the target cant hold gives the fail value. nothing else fails, every value has a number
        private static void EnumToNumber(PackageNodeScope s, string to, bool fallible)
        {
            if (EnumType(s) is not { } type)
            {
                s.Fail("its type has no counterpart here");
                return;
            }
            if (to == "int" && FamilyC.EnumOf(s.Node.Args[0]) != null)
            {
                FamilyC.EnumToInt(s);
                return;
            }
            if (Offset(type) is not { } offset)
            {
                s.Fail($"{type} is not numbered here as in the package");
                return;
            }
            string raw = s.Add("EnumToNumber", type);
            // unwired, the package reads its first value, Left, where ours would read None
            s.In("Value", raw, "value", type == "chirality" ? "Left" : null);
            var (number, numberPort) = Shifted(s, raw, "number", offset);
            if (to == "int")
            {
                s.Out("", number, numberPort);
                return;
            }
            var (node, port) = Convert(s, (n, p) => s.Wire(number, numberPort, n, p), "int", to);
            var (bits, signed) = Bits(to);
            if (!fallible || bits >= 32 && signed)
            {
                s.Out("", node, port);
                return;
            }
            double min = signed ? -System.Math.Pow(2, bits - 1) : 0d;
            double max = bits >= 32 ? int.MaxValue : System.Math.Pow(2, signed ? bits - 1 : bits) - 1;
            string within = s.Add("IsBetween", "int,int,int");
            s.Wire(number, numberPort, within, "value");
            s.Set(within, "min", min);
            s.Set(within, "max", max);
            string pick = s.Add("Conditional", to);
            s.Wire(within, "result", pick, "condition");
            s.Wire(node, port, pick, "whenTrue");
            s.In("FailValue", pick, "whenFalse", GraphValue.Null);
            s.Out("", pick, "result");
        }

        // unnamed enum values read as zero and Try rejects them - xlinka
        private static void NumberToEnum(PackageNodeScope s, string from, bool fallible)
        {
            if (EnumType(s) is not { } type)
            {
                s.Fail("its type has no counterpart here");
                return;
            }
            if (Offset(type) is not { } offset)
            {
                s.Fail($"{type} is not numbered here as in the package");
                return;
            }
            string make = s.Add("NumberToEnum", type);
            if (from == "int" && offset == 0)
            {
                s.In("Value", make, "number");
            }
            else
            {
                string whole;
                if (from == "int")
                {
                    whole = s.Add("Relay", "int");
                    s.In("Value", whole, "value");
                }
                else
                {
                    whole = To(s, (n, p) => s.In("Value", n, p), "int", from).Node;
                }
                var (node, port) = Shifted(s, whole, "result", -offset);
                s.Wire(node, port, make, "number");
            }
            if (!fallible)
            {
                s.Out("", make, "value");
                return;
            }
            string pick = s.Add("Conditional", type);
            s.Wire(make, "valid", pick, "condition");
            s.Wire(make, "value", pick, "whenTrue");
            s.In("FailValue", pick, "whenFalse", GraphValue.Null);
            s.Out("", pick, "result");
        }
    }
}
