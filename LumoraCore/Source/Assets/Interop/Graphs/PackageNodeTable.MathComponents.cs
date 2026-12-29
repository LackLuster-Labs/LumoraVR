// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;

namespace Lumora.Core.Assets.Interop;

internal static partial class PackageNodeTable
{
    private static void MathLanes()
    {
        Map("Pi", "Pi", null, outs: "=pi");
        Map("e", "EulerNumber", null, outs: "=e");
        Constant("Phi", "float", (double)1.618034f);
        Constant("QuarterPi", "float", (double)((float)System.Math.PI / 4f));
        Constant("InvertedPi", "float", (double)(1f / (float)System.Math.PI));
        Constant("InvertedHalfPi", "float", (double)(2f / (float)System.Math.PI));
        Constant("InvertedQuarterPi", "float", (double)(4f / (float)System.Math.PI));
        Constant("InvertedTau", "float", (double)(1f / (2f * (float)System.Math.PI)));
        Constant("OwO", "string", "What's This?");
        Constant("Feven", "ulong", 7d);

        Unary("Acos", "Acos", "value", "radians", linear: true);
        Unary("Asin", "Asin", "value", "radians", linear: true);
        Unary("Ceil", "Ceiling", "value", "result", linear: true);
        Unary("Cos", "Cos", "radians", "result", linear: true);
        Unary("Floor", "Floor", "value", "result", linear: true);
        Unary("Round", "Round", "value", "result", linear: true);
        Unary("Sin", "Sin", "radians", "result", linear: true);
        Unary("Sqrt", "Sqrt", "value", "result", linear: true);
        Unary("Tan", "Tan", "radians", "result", linear: true);
        Unary("Exp", "Exp", "power", "result", linear: true);
        Unary("Sign", "Sign", "value", "result", suffixes: Reals + " Int Int2 Int3 Int4 Long");

        Family("Atan", Reals, (s, t) =>
        {
            bool lin = InLinear(s);
            string node = s.Add("Atan2", Scalar(t[0]) ? $"{t[0]},{t[0]}" : $"{t[0]},float");
            InColor(s, lin, "N", node, "y", Zero);
            s.Set(node, "x", 1d);
            OutColor(s, lin, "", node, "radians");
        });
        Family("Log", Reals, (s, t) => Logarithm(s, t, null));
        Family("Log10", Reals, (s, t) => Logarithm(s, t, 10d));
        Family("LogN", Mixes, (s, t) =>
        {
            bool lin = InLinear(s);
            var (a, b) = Pair(t);
            string node = s.Add("Logarithm", $"{a},{b}");
            InColor(s, lin, "N", node, "value", Zero, a == "colorHDR");
            InColor(s, lin, "Base", node, "base", Zero, b == "colorHDR");
            OutColor(s, lin, "", node, "result");
        });
        Family("Atan2", Mixes, (s, t) =>
        {
            bool lin = InLinear(s);
            var (a, b) = Pair(t);
            string node = s.Add("Atan2", $"{a},{b}");
            InColor(s, lin, "Y", node, "y", Zero, a == "colorHDR");
            InColor(s, lin, "X", node, "x", Zero, b == "colorHDR");
            OutColor(s, lin, "", node, "radians");
        });
        Family("Pow", Mixes, Power);
        // power 0 = identity, power 1 = the rotation itself
        Family("Pow", "floatQ doubleQ", (s, _) =>
        {
            string node = s.Add("Pow", "floatQ,float");
            s.In("Q", node, "value", new[] { 0d, 0d, 0d, 1d });
            s.In("Pow", node, "power", 1d);
            s.Out("", node, "result");
        });
        Family("NthRoot", Reals, (s, t) =>
        {
            bool lin = InLinear(s);
            string node = s.Add("NthRoot", Scalar(t[0]) ? $"{t[0]},{t[0]}" : $"{t[0]},float");
            InColor(s, lin, "Value", node, "value", Zero);
            s.In("N", node, "n", Zero);
            OutColor(s, lin, "", node, "result");
        });
        Family("Avg", "Color Double2 Double3 Double4", (s, t) =>
        {
            string node = s.Add("Average", $"{t[0]},{t[0]}");
            s.In("A", node, "a", Zero);
            s.In("B", node, "b", Zero);
            s.Out("", node, "result");
        });
        foreach (var family in new[] { "GreatestCommonDivisor", "LeastCommonMultiple" })
        {
            string ours = family;
            Family(family, "Int Long Uint Ulong", (s, t) =>
            {
                string node = s.Add(ours, $"{t[0]},{t[0]}");
                s.In("A", node, "a", Zero);
                s.In("B", node, "b", Zero);
                s.Out("", node, "result");
            });
        }

        Family("Clamp01", Reals, (s, t) =>
        {
            string node = s.Add("Clamp", $"{t[0]},{t[0]},{t[0]}");
            s.In("N", node, "value", Zero);
            s.Set(node, "min", Fill(t[0], 0d));
            s.Set(node, "max", Fill(t[0], 1d));
            s.Out("", node, "result");
        });
        Family("Repeat01", Reals, (s, t) =>
        {
            string node = s.Add("Repeat", Scalar(t[0]) ? $"{t[0]},{t[0]}" : $"{t[0]},float");
            s.In("Value", node, "value", Zero);
            s.Set(node, "length", 1d);
            s.Out("", node, "result");
        });
        Family("PingPong", Mixes + " Int Int2 Int3 Int4 Int2_Int Int3_Int Int4_Int Int_Int2 Int_Int3 Int_Int4 Uint Ulong", PingPong);

        // both ends inclusive, a min above max matches nothing
        Family("IsBetween", "Float2 Float3 Float4 Double Double2 Double3 Double4 Color ColorX Int Int2 Int3 Int4 Long Uint Ulong", (s, t) =>
        {
            string type = t[0];
            string between = s.Add("IsBetween", $"{type},{type},{type}");
            s.In("Value", between, "value", Zero);
            s.In("Min", between, "min", Zero);
            s.In("Max", between, "max", Zero);
            string ordered;
            if (Scalar(type))
            {
                ordered = s.Add("LessOrEqual", $"{type},{type}");
                s.In("Min", ordered, "a", Zero);
                s.In("Max", ordered, "b", Zero);
            }
            else
            {
                ordered = s.Add("IsBetween", $"{type},{type},{type}");
                s.In("Min", ordered, "value", Zero);
                s.Set(ordered, "min", Fill(type, type.StartsWith("int", StringComparison.Ordinal) ? int.MinValue : float.MinValue));
                s.In("Max", ordered, "max", Zero);
            }
            string both = s.Add("And", "bool,bool");
            s.Wire(between, "result", both, "a");
            s.Wire(ordered, "result", both, "b");
            s.Out("", both, "result");
        });

        foreach (var family in new[] { "CeilToInt", "LegacyCeilToInt", "FloorToInt", "LegacyFloorToInt" })
        {
            string ours = family.EndsWith("CeilToInt", StringComparison.Ordinal) ? "CeilingToInt" : "FloorToInt";
            Family(family, "Float Float2 Float3 Float4 Double Double2 Double3 Double4", (s, t) =>
            {
                string node = s.Add(ours, t[0]);
                s.In("N", node, "value", Zero);
                s.Out("", node, "result");
            });
        }
        // halves away from zero, where Round To Int goes to the even neighbour
        foreach (var family in new[] { "RoundToInt", "LegacyRoundToInt" })
            Family(family, "Float Float2 Float3 Float4 Double Double2 Double3 Double4", (s, t) => HalfAway(s, t[0]));

        Eases();

        On("FactorialDouble", s =>
        {
            string node = s.Add("Factorial");
            s.In("N", node, "value", Zero);
            s.Out("", node, "result");
        });
        On("FactorialFloat", s =>
        {
            string node = s.Add("Factorial");
            s.In("N", node, "value", Zero);
            string single = s.Add("ToFloat", "double");
            s.Wire(node, "result", single, "value");
            s.Out("", single, "result");
        });
        foreach (var (cls, type) in new[] { ("SigmoidFloat", "float"), ("SigmoidDouble", "double") })
        {
            string t = type;
            On(cls, s =>
            {
                string node = s.Add("Sigmoid", $"{t},{t}");
                s.In("X", node, "value", Zero);
                s.In("E", node, "base", (double)(float)System.Math.E);
                s.Out("", node, "result");
            });
        }
        On("Remap_Double", s =>
        {
            string node = s.Add("Remap", "double,double,double,double,double");
            s.In("Value", node, "value", Zero);
            s.In("InMin", node, "fromMin", Zero);
            s.In("InMax", node, "fromMax", Zero);
            s.In("OutMin", node, "toMin", Zero);
            s.In("OutMax", node, "toMax", Zero);
            s.Out("", node, "result");
        });
        On("Remap11_01_Double", s =>
        {
            string node = s.Add("Remap", "double,double,double,double,double");
            s.In("Value", node, "value", Zero);
            s.Set(node, "fromMin", -1d);
            s.Set(node, "fromMax", 1d);
            s.Set(node, "toMin", 0d);
            s.Set(node, "toMax", 1d);
            s.Out("", node, "result");
        });
        // the package counts the turn the other way round, so the two directions swap
        foreach (var (family, port) in new[] { ("VectorDeltaAngle", "degrees"), ("VectorDeltaAngleRad", "radians") })
        {
            string output = port;
            Family(family, "Float2 Double2", (s, _) =>
            {
                string node = s.Add("DeltaAngle", "float2,float2");
                s.In("To", node, "from", Zero);
                s.In("From", node, "to", Zero);
                s.Out("", node, output);
            });
        }
    }

    private static void Unary(string family, string ours, string port, string output, bool linear = false, string suffixes = Reals)
        => Family(family, suffixes, (s, t) =>
        {
            bool lin = linear && InLinear(s);
            string node = s.Add(ours, t[0]);
            InColor(s, lin, "N", node, port, Zero);
            OutColor(s, lin, "", node, output);
        });

    private static void Power(PackageNodeScope s, string[] t)
    {
        bool lin = InLinear(s);
        var (a, b) = Pair(t);
        string node = s.Add("Pow", $"{a},{b}");
        InColor(s, lin, "N", node, "value", Zero, a == "colorHDR");
        InColor(s, lin, "Power", node, "power", Zero, b == "colorHDR");
        OutColor(s, lin, "", node, "result");
    }

    private static void Logarithm(PackageNodeScope s, string[] t, double? fixedBase)
    {
        bool lin = InLinear(s);
        string node = s.Add("Logarithm", Scalar(t[0]) ? $"{t[0]},{t[0]}" : $"{t[0]},float");
        InColor(s, lin, "N", node, "value", Zero);
        if (fixedBase is { } b)
            s.Set(node, "base", b);
        OutColor(s, lin, "", node, "result");
    }

    // ours has no overload for a number value with a vector length, so the number is spread over the lanes first
    // whole number length <= 1 stays 0 in the package, ours would bounce between 0 and 1
    private static void PingPong(PackageNodeScope s, string[] t)
    {
        var (a, b) = Pair(t);
        string value = a;
        string? spread = null;
        if (Scalar(a) && !Scalar(b))
        {
            spread = Spread(s, "N", b);
            value = b;
        }
        string node = s.Add("PingPong", $"{value},{b}");
        if (spread != null)
            s.Wire(spread, Spread(b), node, "value");
        else
            s.In("N", node, "value", Zero);
        s.In("Length", node, "length", Zero);
        if (a is not ("int" or "uint" or "ulong") || b != a)
        {
            s.Out("", node, "result");
            return;
        }
        string tooShort = s.Add("LessOrEqual", $"{a},{a}");
        s.In("Length", tooShort, "a", Zero);
        s.Set(tooShort, "b", 1d);
        string pick = s.Add("Conditional", a);
        s.Wire(tooShort, "result", pick, "condition");
        s.Set(pick, "whenTrue", 0d);
        s.Wire(node, "result", pick, "whenFalse");
        s.Out("", pick, "result");
    }

    private static string Spread(PackageNodeScope s, string theirs, string type)
    {
        int lanes = Lanes(type);
        string node = type == "colorHDR" ? s.Add("MakeHdrColor", "float,float,float,float")
            : s.Add("MakeVector", string.Join(",", Repeat(type.StartsWith("int", StringComparison.Ordinal) ? "int" : "float", lanes)));
        string[] ports = type == "colorHDR" ? new[] { "r", "g", "b", "a" } : new[] { "x", "y", "z", "w" };
        for (int i = 0; i < lanes; i++)
            s.In(theirs, node, ports[i], Zero);
        return node;
    }

    private static string Spread(string type) => type == "colorHDR" ? "color" : "vector";

    private static void HalfAway(PackageNodeScope s, string type)
    {
        string size = s.Add("Abs", type);
        s.In("N", size, "value", Zero);
        string half = s.Add("Add", $"{type},{type}");
        s.Wire(size, "result", half, "a");
        s.Set(half, "b", Fill(type, 0.5d));
        string down = s.Add("Floor", type);
        s.Wire(half, "result", down, "value");
        string sign = s.Add("Sign", type);
        s.In("N", sign, "value", Zero);
        string back = s.Add("Multiply", $"{type},{type}");
        s.Wire(down, "result", back, "a");
        s.Wire(sign, "result", back, "b");
        string whole = s.Add("RoundToInt", type);
        s.Wire(back, "result", whole, "value");
        s.Out("", whole, "result");
    }

    private static void Eases()
    {
        foreach (var direction in new[] { "In", "Out", "InOut" })
            foreach (var curve in new[] { "Bounce", "Circular", "Cubic", "Elastic", "Exponential", "Quadratic", "Quartic", "Quintic", "Rebound", "Sine" })
                foreach (var (precision, type) in new[] { ("Float", "float"), ("Double", "double") })
                {
                    string cls = $"Ease{direction}{curve}{precision}";
                    if (Has(cls))
                        continue;
                    string d = direction, c = curve, t = type;
                    On(cls, s => Ease(s, c, d, t));
                }
    }

    private static void Ease(PackageNodeScope s, string curve, string direction, string type)
    {
        string node;
        switch (curve)
        {
            case "Elastic":
                node = s.Add("EaseElastic", $"{type},easedirection,{type},{type}");
                s.In("Amplitude", node, "amplitude", 1d);
                s.In("Period", node, "period", (double)0.3f);
                break;
            case "Rebound":
                node = s.Add("EaseRebound", $"{type},easedirection,{type}");
                s.In("ReboundAmplitude", node, "overshoot", 1d);
                break;
            default:
                node = s.Add("Ease", $"{type},easecurve,easedirection");
                s.Set(node, "curve", curve);
                break;
        }
        s.In("Time", node, "time", Zero);
        s.Set(node, "direction", direction);
        s.Out("", node, "result");
    }

    private static bool Scalar(string type) => Lanes(type) == 1;

    private static int Lanes(string type) => type switch
    {
        "float2" or "int2" or "bool2" => 2,
        "float3" or "int3" or "bool3" => 3,
        "float4" or "int4" or "bool4" or "colorHDR" or "color" or "floatQ" => 4,
        _ => 1,
    };

    private static object Fill(string type, double value)
        => Lanes(type) is var n && n == 1 ? (object)value : Repeat(value, n);

    private static T[] Repeat<T>(T value, int count)
    {
        var all = new T[count];
        Array.Fill(all, value);
        return all;
    }

    private static (string A, string B) Pair(string[] t) => t.Length == 1 ? (t[0], t[0]) : (t[0], t[1]);
}
