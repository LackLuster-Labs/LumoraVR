// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;

namespace Lumora.Core.Assets.Interop;

// wide integer lanes retain the low 32 bits and small lanes retain their value
// color32 channels use byte / 255 and must wrap or clamp as bytes - xlinka
internal static partial class PackageNodeTable
{
    private static class Carry
    {
        public static readonly string[] Xyzw = { "x", "y", "z", "w" };
        private static readonly string[] Rgba = { "r", "g", "b", "a" };

        // Elem = package lane type, Ours = the type it's carried on here
        public readonly record struct Kind(string Elem, int Count)
        {
            public string Ours => Count == 1 ? Elem : "int" + Count;
            public bool Vector => Count > 1;
            public bool Wide => Elem is "long" or "uint" or "ulong";
            public bool Small => Elem is "byte" or "sbyte" or "short" or "ushort";
            public bool Unsigned => Elem is "uint" or "ulong" or "byte" or "ushort";

            // uint/ulong lanes can pass int max, so they need their own order and division
            public bool High => Elem is "uint" or "ulong";
        }

        private static readonly string[] Elems = { "long", "ulong", "uint", "ushort", "short", "sbyte", "byte", "int" };

        // parses class name or generic arg spellings like Long2, ulong3, Byte, int4, null for anything else
        public static Kind? Of(string token)
        {
            string t = token.ToLowerInvariant();
            foreach (var elem in Elems)
            {
                if (!t.StartsWith(elem, StringComparison.Ordinal))
                    continue;
                string rest = t[elem.Length..];
                if (rest.Length == 0)
                    return new Kind(elem, 1);
                if (rest is "2" or "3" or "4")
                    return new Kind(elem, rest[0] - '0');
            }
            return null;
        }

        public static object Fill(Kind k, double value)
        {
            if (!k.Vector)
                return value;
            var lanes = new double[k.Count];
            Array.Fill(lanes, value);
            return lanes;
        }

        public static Action<string, string> From(PackageNodeScope s, string node, string port) => (n, p) => s.Wire(node, port, n, p);

        public static Action<string, string> From(PackageNodeScope s, (string Node, string Port) value) => From(s, value.Node, value.Port);

        public static Action<string, string> Input(PackageNodeScope s, string input, object? unwired = null) => (n, p) => s.In(input, n, p, unwired);

        public static Action<string, string> Fixed(PackageNodeScope s, object value) => (n, p) => s.Set(n, p, value);

        public static (string Node, string Port) Relay(PackageNodeScope s, string type, Action<string, string> value)
        {
            string relay = s.Add("Relay", type);
            value(relay, "value");
            return (relay, "result");
        }

        private static (string Node, string Port) One(PackageNodeScope s, string node, string signature, Action<string, string> value)
        {
            string one = s.Add(node, signature);
            value(one, "value");
            return (one, "result");
        }

        private static string To(string elem) => elem switch
        {
            "byte" => "ToByte",
            "sbyte" => "ToSByte",
            "short" => "ToShort",
            "ushort" => "ToUShort",
            "int" => "ToInt",
            "uint" => "ToUInt",
            "long" => "ToLong",
            _ => "ToULong",
        };

        // lane back to the packages number, long sign extended, uint/ulong read unsigned, small types as is
        public static (string Node, string Port) Scalar(PackageNodeScope s, Action<string, string> lane, string elem)
        {
            switch (elem)
            {
                case "int":
                    return Relay(s, "int", lane);
                case "long":
                    return One(s, "ToLong", "int", lane);
                case "uint" or "ulong":
                    {
                        var wide = One(s, "ToLong", "int", lane);
                        string low = s.Add("And", "long,long");
                        s.Wire(wide.Node, wide.Port, low, "a");
                        s.Set(low, "b", 4294967295d);
                        return One(s, To(elem), "long", From(s, low, "result"));
                    }
                default:
                    return One(s, To(elem), "int", lane);
            }
        }

        // package number into a lane, long/uint/ulong by the low 32 bits, small types as is
        public static (string Node, string Port) Lane(PackageNodeScope s, Action<string, string> value, string elem)
        {
            switch (elem)
            {
                case "int":
                    return Relay(s, "int", value);
                case "byte" or "sbyte" or "short" or "ushort":
                    return One(s, "ToInt", elem, value);
            }
            var wide = value;
            if (elem == "uint")
            {
                wide = From(s, One(s, "ToLong", "uint", value));
            }
            else if (elem == "ulong")
            {
                string low = s.Add("And", "ulong,ulong");
                value(low, "a");
                s.Set(low, "b", 4294967295d);
                wide = From(s, One(s, "ToLong", "ulong", From(s, low, "result")));
            }
            string up = s.Add("ShiftLeft", "long,int");
            wide(up, "value");
            s.Set(up, "count", 32d);
            string down = s.Add("ShiftRight", "long,int");
            s.Wire(up, "result", down, "value");
            s.Set(down, "count", 32d);
            return One(s, "ToInt", "long", From(s, down, "result"));
        }

        // package input as a lane, unwired uses the given lane value
        public static Action<string, string> LaneOf(PackageNodeScope s, string input, string elem, double unwired = 0d)
            => s.Wired(input) ? From(s, Lane(s, Input(s, input), elem)) : Fixed(s, unwired);

        // keep low bits and sign extend sbyte and short lanes - xlinka
        public static (string Node, string Port) Wrap(PackageNodeScope s, (string Node, string Port) value, Kind k)
        {
            if (!k.Small)
                return value;
            double size = k.Elem is "byte" or "sbyte" ? 256d : 65536d;
            bool signed = k.Elem is "sbyte" or "short";
            // one small number is worked on as an int
            string type = k.Vector ? k.Ours : "int";
            var into = From(s, value);
            if (signed)
            {
                string up = s.Add("Add", $"{type},{type}");
                into(up, "a");
                s.Set(up, "b", Fill(k, size / 2));
                into = From(s, up, "result");
            }
            string wrap = s.Add("Repeat", $"{type},int");
            into(wrap, "value");
            s.Set(wrap, "length", size);
            if (!signed)
                return (wrap, "result");
            string down = s.Add("Subtract", $"{type},{type}");
            s.Wire(wrap, "result", down, "a");
            s.Set(down, "b", Fill(k, size / 2));
            return (down, "result");
        }

        // uint/ulong lanes flip the top bit by adding int.MinValue so a signed compare gives unsigned order, filthy
        // other kinds already sort right
        public static Action<string, string> Order(PackageNodeScope s, Action<string, string> value, Kind k)
        {
            if (!k.High)
                return value;
            string flip = s.Add("Add", $"{k.Ours},{k.Ours}");
            value(flip, "a");
            s.Set(flip, "b", Fill(k, int.MinValue));
            return From(s, flip, "result");
        }

        // assemble unsigned lanes from two 16 bit halves so float conversion only rounds once - xlinka
        public static (string Node, string Port) Floats(PackageNodeScope s, Action<string, string> value, Kind k)
        {
            string ints = k.Ours, floats = "float" + k.Count;
            if (!k.High)
                return One(s, "ToFloat", ints, value);
            string low = s.Add("Repeat", $"{ints},int");
            value(low, "value");
            s.Set(low, "length", 65536d);
            string rest = s.Add("Subtract", $"{ints},{ints}");
            value(rest, "a");
            s.Wire(low, "result", rest, "b");
            string top = s.Add("Divide", $"{ints},int");
            s.Wire(rest, "result", top, "a");
            s.Set(top, "b", 65536d);
            string high = s.Add("Repeat", $"{ints},int");
            s.Wire(top, "result", high, "value");
            s.Set(high, "length", 65536d);
            var highFloats = One(s, "ToFloat", ints, From(s, high, "result"));
            var lowFloats = One(s, "ToFloat", ints, From(s, low, "result"));
            string scaled = s.Add("Multiply", $"{floats},float");
            s.Wire(highFloats.Node, highFloats.Port, scaled, "a");
            s.Set(scaled, "b", 65536d);
            string sum = s.Add("Add", $"{floats},{floats}");
            s.Wire(scaled, "result", sum, "a");
            s.Wire(lowFloats.Node, lowFloats.Port, sum, "b");
            return (sum, "result");
        }

        // long/uint/ulong only. per lane, read each vector operands lane as its real number, a scalar operand goes
        // to every lane, op works one lane, low 32 bits of the result go back in
        public static (string Node, string Port) PerLane(PackageNodeScope s, Kind k, IReadOnlyList<(Action<string, string> Value, bool Vector)> operands,
            Func<IReadOnlyList<Action<string, string>>, (string Node, string Port)> op)
        {
            var splits = new string?[operands.Count];
            for (int j = 0; j < operands.Count; j++)
            {
                if (!operands[j].Vector)
                    continue;
                splits[j] = s.Add("SplitVector", k.Ours);
                operands[j].Value(splits[j]!, "vector");
            }
            string make = s.Add("MakeVector", string.Join(",", Repeat("int", k.Count)));
            for (int i = 0; i < k.Count; i++)
            {
                var feeds = new Action<string, string>[operands.Count];
                for (int j = 0; j < operands.Count; j++)
                    feeds[j] = splits[j] is { } split ? From(s, Scalar(s, From(s, split, Xyzw[i]), k.Elem)) : operands[j].Value;
                var lane = Lane(s, From(s, op(feeds)), k.Elem);
                s.Wire(lane.Node, lane.Port, make, Xyzw[i]);
            }
            return (make, "vector");
        }

        // color32 bytes as int4 (r, g, b, a) from the carrying color
        public static (string Node, string Port) Bytes(PackageNodeScope s, Action<string, string> color)
        {
            string split = s.Add("SplitColor");
            color(split, "value");
            string lanes = s.Add("MakeVector", "float,float,float,float");
            for (int i = 0; i < 4; i++)
                s.Wire(split, Rgba[i], lanes, Xyzw[i]);
            string scaled = s.Add("Multiply", "float4,float");
            s.Wire(lanes, "vector", scaled, "a");
            s.Set(scaled, "b", 255d);
            return One(s, "RoundToInt", "float4", From(s, scaled, "result"));
        }

        // int4 of 0..255 back to the carrying color, each byte / 255
        public static (string Node, string Port) FromBytes(PackageNodeScope s, Action<string, string> bytes)
        {
            var floats = One(s, "ToFloat", "int4", bytes);
            string scaled = s.Add("Multiply", "float4,float");
            s.Wire(floats.Node, floats.Port, scaled, "a");
            s.Set(scaled, "b", ByteStep);
            string split = s.Add("SplitVector", "float4");
            s.Wire(scaled, "result", split, "vector");
            string color = s.Add("MakeColor");
            for (int i = 0; i < 4; i++)
                s.Wire(split, Xyzw[i], color, Rgba[i]);
            return (color, "color");
        }

        // the packages byte to channel step, 1/255 as float
        public static readonly double ByteStep = 0.003921569f;

        public static double Channel(int b) => (double)(float)(b * 0.003921569f);

        // color32 channels as four floats, b / 255 so they sort like the bytes
        public static (string Node, string Port) Channels(PackageNodeScope s, Action<string, string> color)
        {
            string split = s.Add("SplitColor");
            color(split, "value");
            string lanes = s.Add("MakeVector", "float,float,float,float");
            for (int i = 0; i < 4; i++)
                s.Wire(split, Rgba[i], lanes, Xyzw[i]);
            return (lanes, "vector");
        }

        public static (string Node, string Port) ChannelsColor(PackageNodeScope s, (string Node, string Port) lanes)
        {
            string split = s.Add("SplitVector", "float4");
            s.Wire(lanes.Node, lanes.Port, split, "vector");
            string color = s.Add("MakeColor");
            for (int i = 0; i < 4; i++)
                s.Wire(split, Xyzw[i], color, Rgba[i]);
            return (color, "color");
        }
    }
}
