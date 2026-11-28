// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Linq;
using Lumora.Script;

namespace Lumora.Core.Assets.Interop;

// wide integer vectors retain low 32 bits and double vectors use float lanes
// fractional casts truncate and clamp before narrowing to the target width - xlinka
internal static partial class PackageNodeTable
{
    private static void TailCasts()
    {
        CastLanes.Vectors();
        CastLanes.FractionsToSmall();
        CastLanes.Decimals();
        CastLanes.Writers();
        CastLanes.Readers();
    }

    private static partial class CastLanes
    {
        public readonly record struct Elem(string Name, int Bits, bool Signed, bool Fraction)
        {
            public string Ours => Fraction ? "float" : "int";

            // uint and ulong, the int they ride on is read unsigned
            public bool Unsigned32 => !Fraction && !Signed && Bits >= 32;

            public bool Small => !Fraction && Bits < 32;
        }

        public static Elem? ElemOf(string name) => name switch
        {
            "byte" => new Elem(name, 8, false, false),
            "sbyte" => new Elem(name, 8, true, false),
            "short" => new Elem(name, 16, true, false),
            "ushort" => new Elem(name, 16, false, false),
            "int" => new Elem(name, 32, true, false),
            "uint" => new Elem(name, 32, false, false),
            "long" => new Elem(name, 64, true, false),
            "ulong" => new Elem(name, 64, false, false),
            "float" or "double" => new Elem(name, 64, true, true),
            _ => null,
        };

        private static readonly string[] Elems = { "byte", "sbyte", "short", "ushort", "int", "uint", "long", "ulong", "float", "double" };

        // lane types with no vector of their own here
        private static readonly string[] Riding = { "byte", "sbyte", "short", "ushort", "uint", "long", "ulong" };

        public static readonly string[] Xyzw = { "x", "y", "z", "w" };

        public static string Repeat(string type, int count) => string.Join(",", Enumerable.Repeat(type, count));

        // registers only if the class has no handler yet
        public static void Claim(string cls, Action<PackageNodeScope> handler)
        {
            if (!Has(cls))
                On(cls, handler);
        }

        public static void Vectors()
        {
            foreach (var from in Elems)
            {
                foreach (var to in Elems)
                {
                    if (!Riding.Contains(from) && !Riding.Contains(to))
                        continue;
                    var a = ElemOf(from)!.Value;
                    var b = ElemOf(to)!.Value;
                    for (int n = 2; n <= 4; n++)
                    {
                        for (int m = 2; m <= 4; m++)
                        {
                            // the package casts across types lane for lane, and across sizes within one type
                            if ((from == to) == (n == m))
                                continue;
                            int lanes = n, wanted = m;
                            Claim($"Cast_{from}{n}_To_{to}{m}", s => Vector(s, a, lanes, b, wanted));
                        }
                    }
                }
            }
        }

        // lanes kept in order, new ones zero, each converted as a single number of its type would be
        private static void Vector(PackageNodeScope s, Elem from, int n, Elem to, int m)
        {
            if (!s.Wired("Input"))
            {
                s.OutConstant("", GraphValue.Null);
                return;
            }
            if (n == m && Passes(from, to))
            {
                s.OutThrough("", "Input");
                return;
            }
            if (n == m && !from.Fraction && to.Fraction && !from.Unsigned32)
            {
                string floats = s.Add("ToFloat", "int" + n);
                s.In("Input", floats, "value");
                s.Out("", floats, "result");
                return;
            }
            string split = s.Add("SplitVector", from.Ours + n);
            s.In("Input", split, "vector");
            string make = s.Add("MakeVector", Repeat(to.Ours, m));
            for (int i = 0; i < m; i++)
            {
                if (i >= n)
                {
                    s.Set(make, Xyzw[i], 0d);
                    continue;
                }
                var (node, port) = Lane(s, (split, Xyzw[i]), from, to);
                s.Wire(node, port, make, Xyzw[i]);
            }
            s.Out("", make, "vector");
        }

        // true when a lane passes unchanged, fraction to fraction, whole onto a 32-bit or wider whole type where the
        // low
        // 32 bits ride, or whole into a narrow type that holds all of it
        public static bool Passes(Elem from, Elem to)
        {
            if (from.Fraction || to.Fraction)
                return from.Fraction && to.Fraction;
            if (to.Bits >= 32)
                return true;
            int fw = from.Bits, tw = to.Bits;
            return from.Signed ? to.Signed && tw >= fw : tw > fw || (tw == fw && !to.Signed);
        }

        // one lane on our int or float, converted the package's way
        public static (string Node, string Port) Lane(PackageNodeScope s, (string Node, string Port) lane, Elem from, Elem to)
        {
            if (Passes(from, to))
                return lane;
            if (!from.Fraction && to.Fraction)
            {
                string floating = s.Add("ToFloat", from.Unsigned32 ? "long" : "int");
                var source = from.Unsigned32 ? Unsigned(s, lane) : lane;
                s.Wire(source.Node, source.Port, floating, "value");
                return (floating, "result");
            }
            if (from.Fraction)
                return FromFraction(s, lane, "float", to);
            return Narrow(s, lane, to);
        }

        // fraction to whole, int and narrower go through the int cast then the low bits
        // uint, long and ulong clamp at their own ends then take their low 32 bits
        public static (string Node, string Port) FromFraction(PackageNodeScope s, (string Node, string Port) lane, string type, Elem to)
        {
            if (to.Bits <= 32 && (to.Signed || to.Small))
            {
                string whole = s.Add("ToInt", type);
                s.Wire(lane.Node, lane.Port, whole, "value");
                return to.Small ? Narrow(s, (whole, "result"), to) : (whole, "result");
            }
            if (to.Name == "uint")
            {
                string held = s.Add("ToUInt", type);
                s.Wire(lane.Node, lane.Port, held, "value");
                string wide = s.Add("ToLong", "uint");
                s.Wire(held, "result", wide, "value");
                return LowWord(s, (wide, "result"));
            }
            if (to.Name == "long")
            {
                string held = s.Add("ToLong", type);
                s.Wire(lane.Node, lane.Port, held, "value");
                return LowWord(s, (held, "result"));
            }
            string top = s.Add("ToULong", type);
            s.Wire(lane.Node, lane.Port, top, "value");
            string low = s.Add("And", "ulong,ulong");
            s.Wire(top, "result", low, "a");
            s.Set(low, "b", 4294967295d);
            string signedLow = s.Add("ToLong", "ulong");
            s.Wire(low, "result", signedLow, "value");
            return LowWord(s, (signedLow, "result"));
        }

        // int cut to a narrow type's bits, read with that type's sign
        public static (string Node, string Port) Narrow(PackageNodeScope s, (string Node, string Port) lane, Elem to)
        {
            if (!to.Signed)
            {
                string mask = s.Add("And", "int,int");
                s.Wire(lane.Node, lane.Port, mask, "a");
                s.Set(mask, "b", (double)((1 << to.Bits) - 1));
                return (mask, "result");
            }
            string up = s.Add("ShiftLeft", "int,int");
            s.Wire(lane.Node, lane.Port, up, "value");
            s.Set(up, "count", (double)(32 - to.Bits));
            string down = s.Add("ShiftRight", "int,int");
            s.Wire(up, "result", down, "value");
            s.Set(down, "count", (double)(32 - to.Bits));
            return (down, "result");
        }

        // low 32 bits of a long as an int
        public static (string Node, string Port) LowWord(PackageNodeScope s, (string Node, string Port) lane)
        {
            string up = s.Add("ShiftLeft", "long,int");
            s.Wire(lane.Node, lane.Port, up, "value");
            s.Set(up, "count", 32d);
            string down = s.Add("ShiftRight", "long,int");
            s.Wire(up, "result", down, "value");
            s.Set(down, "count", 32d);
            string word = s.Add("ToInt", "long");
            s.Wire(down, "result", word, "value");
            return (word, "result");
        }

        // int read unsigned, as a long in 0..2^32 - 1
        public static (string Node, string Port) Unsigned(PackageNodeScope s, (string Node, string Port) lane)
        {
            string wide = s.Add("ToLong", "int");
            s.Wire(lane.Node, lane.Port, wide, "value");
            string low = s.Add("And", "long,long");
            s.Wire(wide, "result", low, "a");
            s.Set(low, "b", 4294967295d);
            return (low, "result");
        }

        // numeric casts need the original lane type before the generic operator mapping runs - xlinka
        public static void FractionsToSmall()
        {
            foreach (var from in new[] { "float", "double" })
            {
                foreach (var to in new[] { "byte", "sbyte", "short", "ushort", "char" })
                {
                    string type = from;
                    var elem = ElemOf(to == "char" ? "ushort" : to)!.Value;
                    string target = to;
                    On($"Cast_{from}_To_{to}", s =>
                    {
                        string whole = s.Add("ToInt", type);
                        s.In("Input", whole, "value", GraphValue.Null);
                        var (node, port) = Narrow(s, (whole, "result"), elem);
                        if (target == "char")
                        {
                            string character = s.Add("CodeToChar");
                            s.Wire(node, port, character, "code");
                            s.Out("", character, "character");
                            return;
                        }
                        string small = s.Add(target switch
                        {
                            "byte" => "ToByte",
                            "sbyte" => "ToSByte",
                            "short" => "ToShort",
                            _ => "ToUShort",
                        }, "int");
                        s.Wire(node, port, small, "value");
                        s.Out("", small, "result");
                    });
                }
            }
        }
    }
}
