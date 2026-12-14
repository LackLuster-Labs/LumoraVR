// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using Lumora.Script;

namespace Lumora.Core.Assets.Interop;

// unwired maths inputs default to zero unless specified otherwise
// double vectors and quaternions use float storage - xlinka
internal static partial class PackageNodeTable
{
    // compiles to the zero of the port it lands on, overriding the ports own default like Pow's 2 and Log's e
    private static readonly GraphValue Zero = GraphValue.Null;

    private const string Reals = "Float Float2 Float3 Float4 Double Double2 Double3 Double4 Color ColorX";

    // vector or colour with a lane-typed number, either order
    private const string Mixes = Reals + " Float2_Float Float3_Float Float4_Float Double2_Double Double3_Double Double4_Double"
        + " Color_Float ColorX_Float Float_Float2 Float_Float3 Float_Float4 Double_Double2 Double_Double3 Double_Double4"
        + " Float_Color Float_ColorX";

    private static void TailMath()
    {
        MathLanes();
        MathCurves();
        MathShapes();
        MathFixes();
    }

    // maths other tables already handle but answer differently from the package, re-registered on purpose
    private static void MathFixes()
    {
        // the average, not the sum
        On("AvgMulti_Float", s => Build(s, "AvgMulti", Average));
        // matrices multiply as matrices, unwired is the identity in both
        if (TryGet("ValueMul", out var multiply))
        {
            On("ValueMul", s =>
            {
                if (s.Arg(0) is not ("float2x2" or "float3x3" or "float4x4") || s.Arg(0) is not { } type)
                {
                    multiply(s);
                    return;
                }
                string product = s.Add("Multiply", $"{type},{type}");
                s.In("A", product, "a");
                s.In("B", product, "b");
                s.Out("", product, "result");
            });
        }
        // an unwired power is 0 in the package, Pow's own default is 2
        On("Pow_Float", s => Build(s, "Pow", Power));
        // halves away from zero
        On("LegacyRoundToInt_Float2", s => HalfAway(s, "float2"));
        // unwired ends are 0 in the package, where Remap's own range is 0 to 1
        On("Remap_Float", s =>
        {
            string node = s.Add("Remap", "float,float,float,float,float");
            s.In("Value", node, "value", Zero);
            s.In("InMin", node, "fromMin", Zero);
            s.In("InMax", node, "fromMax", Zero);
            s.In("OutMin", node, "toMin", Zero);
            s.In("OutMax", node, "toMax", Zero);
            s.Out("", node, "result");
        });
        // only whole numbers wrap into 0..length with both ends included. floats wrap short of length, same as ours
        On("ValueRepeat", s =>
        {
            if (s.Arg(0) is not { } type)
            {
                s.Fail("its type has no counterpart here");
                return;
            }
            string repeat = s.Add("Repeat", $"{type},{type}");
            s.In("N", repeat, "value", Zero);
            if (type is not ("int" or "long" or "uint" or "ulong" or "int2" or "int3" or "int4"))
            {
                s.In("Length", repeat, "length", Zero);
                s.Out("", repeat, "result");
                return;
            }
            string wider = s.Add("Add", $"{type},{type}");
            s.In("Length", wider, "a", Zero);
            s.Set(wider, "b", Fill(type, 1d));
            s.Wire(wider, "result", repeat, "length");
            s.Out("", repeat, "result");
        });
    }

    // type token from a class name, "Float3" in Sin_Float3
    // the packages color is four plain lanes like colorHDR, never clamped like our color
    private static string? LaneType(string token) => token switch
    {
        "Float" => "float",
        "Double" => "double",
        "Float2" or "Double2" => "float2",
        "Float3" or "Double3" => "float3",
        "Float4" or "Double4" => "float4",
        "Int" => "int",
        "Int2" => "int2",
        "Int3" => "int3",
        "Int4" => "int4",
        "Long" => "long",
        "Uint" => "uint",
        "Ulong" => "ulong",
        "Color" or "ColorX" => "colorHDR",
        "floatQ" or "doubleQ" => "floatQ",
        _ => null,
    };

    // types after the family in a class name, Atan2_Float3_Float is float3, float
    // a double next to a double vector runs as float like the vector
    private static string[]? NameTypes(string cls, string family)
    {
        if (cls.Length <= family.Length + 1)
            return null;
        var tokens = cls[(family.Length + 1)..].Split('_');
        bool vector = Array.Exists(tokens, t => t is "Double2" or "Double3" or "Double4");
        var types = new string[tokens.Length];
        for (int i = 0; i < tokens.Length; i++)
        {
            if ((vector && tokens[i] == "Double" ? "float" : LaneType(tokens[i])) is not { } type)
                return null;
            types[i] = type;
        }
        return types;
    }

    // registers every suffix of a family on one handler, skips classes another table already handles
    private static void Family(string family, string suffixes, Action<PackageNodeScope, string[]> build)
    {
        foreach (var suffix in suffixes.Split(' ', StringSplitOptions.RemoveEmptyEntries))
        {
            string cls = family + "_" + suffix;
            if (Has(cls))
                continue;
            On(cls, s => Build(s, family, build));
        }
    }

    private static void Build(PackageNodeScope s, string family, Action<PackageNodeScope, string[]> build)
    {
        if (NameTypes(s.Node.Class, family) is not { } types)
        {
            s.Fail("its type has no counterpart here");
            return;
        }
        build(s, types);
    }

    // the package works these on colorX in linear and returns linear. ours holds sRGB, so convert to linear going in
    // and back to sRGB going out
    private static bool InLinear(PackageNodeScope s) => s.Node.Class.EndsWith("ColorX", StringComparison.Ordinal)
        || s.Node.Class.Contains("ColorX_", StringComparison.Ordinal) || s.Node.Class.Contains("_ColorX", StringComparison.Ordinal);

    private static void InColor(PackageNodeScope s, bool linear, string theirs, string node, string port, object? unwired, bool colour = true)
    {
        if (!linear || !colour)
        {
            s.In(theirs, node, port, unwired);
            return;
        }
        string lin = s.Add("ColorToLinear", "colorHDR");
        s.In(theirs, lin, "value", unwired);
        s.Wire(lin, "color", node, port);
    }

    private static void OutColor(PackageNodeScope s, bool linear, string theirs, string node, string port)
    {
        if (!linear)
        {
            s.Out(theirs, node, port);
            return;
        }
        string srgb = s.Add("ColorToSrgb", "colorHDR");
        s.Wire(node, port, srgb, "value");
        s.Out(theirs, srgb, "color");
    }

    private static void Constant(string cls, string type, object value)
        => On(cls, s =>
        {
            string node = s.Add("Constant", type);
            s.Set(node, "value", value);
            s.Out("", node, "result");
        });
}
