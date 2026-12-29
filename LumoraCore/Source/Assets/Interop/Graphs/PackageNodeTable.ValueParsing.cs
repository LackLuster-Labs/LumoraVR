// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using System.Linq;
using Lumora.Script;

namespace Lumora.Core.Assets.Interop;

// vectors and colours use [1; 2; 3] text and bools use True or False
// matrices and rotations use the normal parser format - xlinka
internal static partial class PackageNodeTable
{
    private static void DataParse()
    {
        foreach (var token in new[]
                 {
                     "Bool", "Bool2", "Bool3", "Bool4", "Byte", "Sbyte", "Short", "Ushort", "Uint", "Long", "Ulong", "Char",
                     "Double", "Double2", "Double3", "Double4", "DoubleQ", "Double2x2", "Double3x3", "Double4x4",
                     "Float3", "Float4", "FloatQ", "Float2x2", "Float3x3", "Float4x4", "Int2", "Int3", "Int4",
                     "Color", "ColorX", "DateTime", "TimeSpan",
                 })
        {
            if (TextType(token) is not { } ours)
                continue;
            On("Parse_" + token, s =>
            {
                string parse = s.Add("Parse", ours);
                s.In("Str", parse, "text");
                s.Out("Value", parse, "value");
                s.Out("IsParsed", parse, "parsed");
                if (s.Wired("NumberStyle") || OwnCulture(s, "FormatProvider"))
                    s.Problem("its number style and culture are not carried; it reads numbers with a point for decimals");
            });
        }

        foreach (var token in new[]
                 {
                     "Bool", "Bool2", "Bool3", "Bool4", "Sbyte", "Short", "Ushort", "Uint", "Long", "Ulong", "Char",
                     "Double", "Double2", "Double3", "Double4", "DoubleQ", "Double2x2", "Double3x3", "Double4x4",
                     "Float2", "Float3", "Float4", "FloatQ", "Float2x2", "Float3x3", "Float4x4", "Int2", "Int3", "Int4",
                     "Color", "ColorX", "TimeSpan",
                 })
        {
            if (TextType(token) is not { } ours)
                continue;
            string theirToken = token;
            On("ToString_" + token, s =>
            {
                if (s.Wired("Format") || OwnCulture(s, "FormatProvider"))
                    s.Problem("its format and culture are not carried; the value is written in its plain form");
                s.Out("", PackageText(s, "V", ours, theirToken), "result");
            });
        }
    }

    // true when a culture other than invariant is wired in, text is only read and written invariant here
    private static bool OwnCulture(PackageNodeScope s, string theirInput)
        => s.Wired(theirInput) && s.Feeder(theirInput) is not { Class: "InvariantCulture" };

    // double vectors and doubleQ run as float ones, we have no double vectors
    // no type for byte/short/long/uint/ulong vectors, color32 or decimal
    private static string? TextType(string token) => token switch
    {
        "Bool" => "bool",
        "Bool2" => "bool2",
        "Bool3" => "bool3",
        "Bool4" => "bool4",
        "Byte" => "byte",
        "Sbyte" => "sbyte",
        "Short" => "short",
        "Ushort" => "ushort",
        "Int" => "int",
        "Uint" => "uint",
        "Long" => "long",
        "Ulong" => "ulong",
        "Char" => "char",
        "Float" => "float",
        "Double" => "double",
        "Float2" or "Double2" => "float2",
        "Float3" or "Double3" => "float3",
        "Float4" or "Double4" => "float4",
        "Int2" => "int2",
        "Int3" => "int3",
        "Int4" => "int4",
        "FloatQ" or "DoubleQ" => "floatQ",
        "Float2x2" or "Double2x2" => "float2x2",
        "Float3x3" or "Double3x3" => "float3x3",
        "Float4x4" or "Double4x4" => "float4x4",
        "Color" or "ColorX" => "colorHDR",
        "DateTime" => "datetime",
        "TimeSpan" => "timespan",
        _ => null,
    };

    // package-format text for the value on theirInput, returns node and port
    private static string PackageText(PackageNodeScope s, string theirInput, string type, string token)
    {
        switch (type)
        {
            case "bool":
                {
                    string pick = s.Add("Conditional", "string");
                    s.In(theirInput, pick, "condition");
                    s.Set(pick, "whenTrue", "True");
                    s.Set(pick, "whenFalse", "False");
                    return pick;
                }
            case "char":
                {
                    string text = s.Add("CharToText");
                    s.In(theirInput, text, "character");
                    return text;
                }
            case "float2" or "float3" or "float4" or "int2" or "int3" or "int4" or "bool2" or "bool3" or "bool4" or "colorHDR":
                {
                    bool color = type == "colorHDR";
                    int count = color ? 4 : type[^1] - '0';
                    string lane = color ? "float" : type[..^1];
                    string split = color ? s.Add("SplitColor", "colorHDR") : s.Add("SplitVector", type);
                    s.In(theirInput, split, color ? "value" : "vector");
                    var parts = new List<(string? Node, string? Port, string? Text)> { (null, null, "[") };
                    for (int i = 0; i < count; i++)
                    {
                        if (i > 0)
                            parts.Add((null, null, "; "));
                        string port = color ? "rgba"[i].ToString() : "xyzw"[i].ToString();
                        if (lane == "bool")
                        {
                            string pick = s.Add("Conditional", "string");
                            s.Wire(split, port, pick, "condition");
                            s.Set(pick, "whenTrue", "True");
                            s.Set(pick, "whenFalse", "False");
                            parts.Add((pick, "result", null));
                        }
                        else
                        {
                            string number = s.Add("ToText", lane);
                            s.Wire(split, port, number, "value");
                            parts.Add((number, "result", null));
                        }
                    }
                    // our colours are sRGB so ColorX text writes the sRGB profile
                    parts.Add((null, null, token == "ColorX" ? "; sRGB]" : "]"));
                    string join = s.Add("Concat", string.Join(",", Enumerable.Repeat("string", parts.Count)));
                    for (int i = 0; i < parts.Count; i++)
                    {
                        if (parts[i].Text != null)
                            s.Set(join, Lettered(i), parts[i].Text!);
                        else
                            s.Wire(parts[i].Node!, parts[i].Port!, join, Lettered(i));
                    }
                    return join;
                }
            default:
                {
                    string text = s.Add("ToText", type);
                    s.In(theirInput, text, "value");
                    return text;
                }
        }
    }
}
