// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Globalization;

namespace Lumora.Core.Assets.Interop;

// untagged colours are sRGB and explicit linear inputs stay linear
// imported curves above 1 are approximated by the supported colour transform - xlinka
internal static partial class PackageNodeTable
{
    private static void WorldE()
    {
        On("SqrMagnitude_Float3", s =>
        {
            string dot = s.Add("Dot", "float3,float3");
            s.In("A", dot, "a");
            s.In("A", dot, "b");
            s.Out("", dot, "result");
        });

        // reversed bounds hold nothing in the package and ours swaps them, so only constant ordered bounds map to ours
        On("IsBetween_Float", s =>
        {
            if (RawColor.Number(s, "Min") is { } min && RawColor.Number(s, "Max") is { } max && min <= max)
            {
                string between = s.Add("IsBetween", "float,float,float");
                s.In("Value", between, "value");
                s.In("Min", between, "min");
                s.In("Max", between, "max");
                s.Out("", between, "result");
                return;
            }
            string above = s.Add("GreaterOrEqual", "float,float");
            s.In("Value", above, "a");
            s.In("Min", above, "b");
            string below = s.Add("LessOrEqual", "float,float");
            s.In("Value", below, "a");
            s.In("Max", below, "b");
            string both = s.Add("And", "bool,bool");
            s.Wire(above, "result", both, "a");
            s.Wire(below, "result", both, "b");
            s.Out("", both, "result");
        });

        // one operand returns itself, none gives the type's zero
        On("ValueMinMulti", s =>
        {
            if (s.Arg(0) is not { } type)
            {
                s.Fail("its type has no counterpart here");
                return;
            }
            int count = s.Node.Refs("Operands").Count;
            if (count == 0)
            {
                s.OutConstant("", RawColor.Zero(type));
                return;
            }
            var parts = new string[System.Math.Max(count, 2)];
            Array.Fill(parts, type);
            string min = s.Add("Min", string.Join(",", parts));
            if (count == 1)
            {
                s.InAt("Operands", 0, min, "a");
                s.InAt("Operands", 0, min, "b");
            }
            else
            {
                s.InList("Operands", min, Lettered);
            }
            s.Out("", min, "result");
        });

        // true when an even number of operands are true, true with none
        On("XNOR_Multi_Bool", s =>
        {
            int count = s.Node.Refs("Operands").Count;
            if (count == 0)
            {
                s.OutConstant("", true);
                return;
            }
            var parts = new string[System.Math.Max(count, 2)];
            Array.Fill(parts, "bool");
            string odd = s.Add("Xor", string.Join(",", parts));
            s.InList("Operands", odd, Lettered);
            string not = s.Add("Not", "bool");
            s.Wire(odd, "result", not, "value");
            s.Out("", not, "result");
        });

        On("ValueInc", s =>
        {
            if (s.Arg(0) is not { } type)
            {
                s.Fail("its type has no counterpart here");
                return;
            }
            string add = s.Add("Add", $"{type},{type}");
            s.In("N", add, "a");
            if (Identity(type) is { } one)
                s.Set(add, "b", one);
            s.Out("", add, "result");
        });

        // ours clamps alpha to 0..1 and rgb and brightness to >= 0, the package takes any number. same result for the
        // colours and amounts worlds use
        // alpha is the same in either profile
        RawColor.Channel("ColorXSetRed", "SetColorChannel", "Red");
        RawColor.Channel("ColorXSetGreen", "SetColorChannel", "Green");
        RawColor.Channel("ColorXSetBlue", "SetColorChannel", "Blue");
        RawColor.Channel("ColorXSetAlpha", "SetColorChannel", "Alpha");
        RawColor.Channel("ColorXMulRGB", "MultiplyColorChannel", "RGB");
        RawColor.Channel("ColorXMulValue", "MultiplyColorChannel", "Brightness");
        RawColor.Channel("ColorXSetValue", "SetColorChannel", "Brightness");

        // HSV saturation scales by an unclamped lerp from gray at the same brightness - xlinka
        On("ColorXMulSaturation", s =>
        {
            string profile = RawColor.Profile(s, s.Node, "Color");
            string hsv = s.Add("ColorToHsv", "colorHDR");
            string gray = s.Add("MakeHdrColor", "float,float,float,float");
            s.Wire(hsv, "brightness", gray, "r");
            s.Wire(hsv, "brightness", gray, "g");
            s.Wire(hsv, "brightness", gray, "b");
            s.Wire(hsv, "alpha", gray, "a");
            string blend = s.Add("Lerp", "colorHDR,colorHDR,float");
            s.Wire(gray, "color", blend, "a");
            RawColor.Into(s, "Color", profile, null, (hsv, "value"), (blend, "b"));
            s.In("Value", blend, "t");
            RawColor.Out(s, "", profile, blend, "result");
        });

        Same(s =>
        {
            string profile = RawColor.Profile(s, s.Node, "A");
            string op = s.Add(s.Node.Class == "Mul_ColorX_Float" ? "Multiply" : "Divide", "colorHDR,float");
            RawColor.Into(s, "A", profile, new[] { 1d, 1d, 1d, 1d }, (op, "a"));
            s.In("B", op, "b", 1d);
            RawColor.Out(s, "", profile, op, "result");
        }, "Mul_ColorX_Float", "Div_ColorX_Float");

        On("ColorXToHSV", s =>
        {
            string profile = RawColor.Profile(s, s.Node, "C");
            string hsv = s.Add("ColorToHsv", "colorHDR");
            RawColor.Into(s, "C", profile, null, (hsv, "value"));
            s.Out("H", hsv, "hue");
            s.Out("S", hsv, "saturation");
            s.Out("V", hsv, "brightness");
        });

        // profile comes out as its name for a port of that type, ours has no profile type
        On("Unpack_ColorX", s =>
        {
            string profile = RawColor.Profile(s, s.Node, "V");
            string split = s.Add("SplitColor", "colorHDR");
            RawColor.Into(s, "V", profile, null, (split, "value"));
            s.Out("R", split, "r");
            s.Out("G", split, "g");
            s.Out("B", split, "b");
            s.Out("A", split, "a");
            s.OutConstant("Profile", profile);
        });

        // ours clamps saturation to 0..1 and brightness to >= 0, the package clamps neither
        On("HSV_ToColorX", s =>
        {
            string profile = RawColor.Setting(s, s.Node, "TargetProfile", "sRGB");
            string make = s.Add("FromHsvHdr");
            s.In("H", make, "hue");
            s.In("S", make, "saturation");
            s.In("V", make, "brightness");
            RawColor.Out(s, "", profile, make, "color");
        });

        // the package parses a hex code into the linear profile, so the numbers are a linear colour
        // on a bad digit it keeps what it read so far, ours gives clear black
        On("ColorXFromHexCode", s =>
        {
            string parse = s.Add("ColorFromHex");
            s.In("HexCode", parse, "hex");
            s.Out("Parsed", parse, "parsed");
            string shown = s.Add("ColorToSrgb", "color");
            s.Wire(parse, "color", shown, "value");
            s.Out("Color", shown, "color");
        });

        On("ConvertColorProfile", s => s.OutThrough("", "Color"));

        On("ColorXSetProfile", s =>
        {
            bool fromLinear = RawColor.Profile(s, s.Node, "Color") == "Linear";
            bool toLinear = RawColor.Setting(s, s.Node, "Profile", "Linear") == "Linear";
            if (fromLinear == toLinear)
            {
                s.OutThrough("", "Color");
                return;
            }
            string curve = s.Add(toLinear ? "ColorToSrgb" : "ColorToLinear", "colorHDR");
            s.In("Color", curve, "value");
            s.Out("", curve, "color");
        });
    }

    private static class RawColor
    {
        public static void Channel(string cls, string node, string channel)
        {
            On(cls, s =>
            {
                string profile = channel == "Alpha" ? "sRGB" : Profile(s, s.Node, "Color");
                string edit = s.Add(node, "colorHDR,colorchannel,float");
                s.Set(edit, "channel", channel);
                Into(s, "Color", profile, null, (edit, "value"));
                s.In("Value", edit, "amount");
                Out(s, "", profile, edit, "color");
            });
        }

        // profile of a colour input as far as the graph shows, Linear, sRGB or sRGBAlpha
        public static string Profile(PackageNodeScope s, PackageNode node, string input, int depth = 0)
        {
            var feeder = Feeder(s.Index, node, input);
            if (feeder == null || depth > 32)
                return "sRGB";
            return feeder.Class switch
            {
                "ValueInput" or "GlobalValue" => feeder.Stored("Value") is Lumora.Core.Persistence.DataTreeList stored && PackageGraphWriter.IsLinearProfile(stored) ? "Linear" : "sRGB",
                "ColorXFromHexCode" => "Linear",
                "ConvertColorProfile" => Setting(s, feeder, "TargetProfile", "Linear"),
                "ColorXSetProfile" => Setting(s, feeder, "Profile", "Linear"),
                "HSV_ToColorX" => Setting(s, feeder, "TargetProfile", "sRGB"),
                "Mul_ColorX_Float" or "Div_ColorX_Float" => Profile(s, feeder, "A", depth + 1),
                "ColorXSetRed" or "ColorXSetGreen" or "ColorXSetBlue" or "ColorXSetAlpha" or "ColorXMulRGB" or "ColorXMulValue"
                    or "ColorXSetValue" or "ColorXMulSaturation" or "ColorXMulAlpha" => Profile(s, feeder, "Color", depth + 1),
                _ => "sRGB",
            };
        }

        // profile input = the constant, the default when unwired, sRGB when computed at runtime since we have no
        // profile type to carry it
        public static string Setting(PackageNodeScope s, PackageNode node, string input, string unwired)
        {
            if (node.Ref(input) == null || Feeder(s.Index, node, input) is not { } feeder)
                return unwired;
            if (feeder.Class is "ValueInput" or "GlobalValue" && Name(feeder.Value("Value")) is { } name)
                return name;
            return "sRGB";
        }

        private static string? Name(object? stored) => stored switch
        {
            string text => text is "Linear" or "sRGB" or "sRGBAlpha" ? text : null,
            IConvertible number => Convert.ToInt32(number, CultureInfo.InvariantCulture) switch
            {
                0 => "Linear",
                1 => "sRGB",
                2 => "sRGBAlpha",
                _ => null,
            },
            _ => null,
        };

        private static PackageNode? Feeder(PackageNodeIndex index, PackageNode node, string input)
        {
            string? id = node.Ref(input);
            for (int depth = 0; depth < 32 && id != null; depth++)
            {
                if (!index.TryNode(id, out var feeder, out _))
                    return null;
                if (feeder.Class is not ("ValueRelay" or "ObjectRelay" or "ContinuouslyChangingValueRelay" or "ContinuouslyChangingObjectRelay"))
                    return feeder;
                id = feeder.Ref("Input");
            }
            return null;
        }

        public static void Into(PackageNodeScope s, string input, string profile, object? unwired,
            params (string Node, string Port)[] ports)
        {
            if (profile != "Linear")
            {
                foreach (var (node, port) in ports)
                    s.In(input, node, port, unwired);
                return;
            }
            string linear = s.Add("ColorToLinear", "colorHDR");
            s.In(input, linear, "value", unwired);
            foreach (var (node, port) in ports)
                s.Wire(linear, "color", node, port);
        }

        public static void Out(PackageNodeScope s, string output, string profile, string node, string port)
        {
            if (profile != "Linear")
            {
                s.Out(output, node, port);
                return;
            }
            string srgb = s.Add("ColorToSrgb", "colorHDR");
            s.Wire(node, port, srgb, "value");
            s.Out(output, srgb, "color");
        }

        // 0 when unwired, null when computed at runtime
        public static double? Number(PackageNodeScope s, string input)
        {
            if (!s.Wired(input))
                return 0d;
            if (s.Feeder(input) is not { Class: "ValueInput" or "GlobalValue" } constant)
                return null;
            return constant.Value("Value") is IConvertible n and not string and not bool ? Convert.ToDouble(n, CultureInfo.InvariantCulture) : null;
        }

        public static object Zero(string type) => type switch
        {
            "float2" or "int2" => new[] { 0d, 0d },
            "float3" or "int3" => new[] { 0d, 0d, 0d },
            "float4" or "int4" or "colorHDR" or "color" or "floatQ" => new[] { 0d, 0d, 0d, 0d },
            _ => 0d,
        };
    }
}
