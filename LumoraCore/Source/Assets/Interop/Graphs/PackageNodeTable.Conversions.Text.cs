// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System.Collections.Generic;
using Lumora.Script;

namespace Lumora.Core.Assets.Interop;

// vector parsing requires brackets and semicolon-separated lanes of the exact count
// color32 formats with commas and therefore cannot parse its own output - xlinka
internal static partial class PackageNodeTable
{
    private static partial class CastLanes
    {
        private static readonly string[] VectorTokens = { "Byte", "Sbyte", "Short", "Ushort", "Uint", "Long", "Ulong" };

        public static void Writers()
        {
            foreach (var token in VectorTokens)
            {
                var elem = ElemOf(token.ToLowerInvariant())!.Value;
                for (int n = 2; n <= 4; n++)
                {
                    int lanes = n;
                    Claim($"ToString_{token}{n}", s =>
                    {
                        Unformatted(s);
                        string split = s.Add("SplitVector", "int" + lanes);
                        s.In("V", split, "vector", GraphValue.Null);
                        var parts = new List<object> { "[" };
                        for (int i = 0; i < lanes; i++)
                        {
                            if (i > 0)
                                parts.Add("; ");
                            parts.Add(WholeText(s, (split, Xyzw[i]), elem));
                        }
                        parts.Add("]");
                        s.Out("", Joined(s, parts.ToArray()), "result");
                    });
                }
            }
            Claim("ToString_Color32", s =>
            {
                Unformatted(s);
                string split = s.Add("SplitColor");
                s.In("V", split, "value", GraphValue.Null);
                var parts = new List<object> { "[" };
                for (int i = 0; i < 4; i++)
                {
                    if (i > 0)
                        parts.Add(", ");
                    string text = s.Add("ToText", "byte");
                    var (node, port) = ChannelByte(s, (split, "rgba"[i].ToString()));
                    s.Wire(node, port, text, "value");
                    parts.Add((text, "result"));
                }
                parts.Add("]");
                s.Out("", Joined(s, parts.ToArray()), "result");
            });
            Claim("ToString_Decimal", s =>
            {
                Unformatted(s);
                s.Out("", DecimalText(s, "V"), "result");
            });
        }

        private static void Unformatted(PackageNodeScope s)
        {
            if (s.Wired("Format") || OwnCulture(s, "FormatProvider"))
                s.Problem("its format and culture are not carried; the value is written in its plain form");
        }

        // whole lane as text, uint and ulong without the sign of their int
        private static (string Node, string Port) WholeText(PackageNodeScope s, (string Node, string Port) lane, Elem elem)
        {
            var source = elem.Unsigned32 ? Unsigned(s, lane) : lane;
            string text = s.Add("ToText", elem.Unsigned32 ? "long" : "int");
            s.Wire(source.Node, source.Port, text, "value");
            return (text, "result");
        }

        // colour channel back to a package byte = * 255 + 0.5, clamped to 0..255, truncated
        private static (string Node, string Port) ChannelByte(PackageNodeScope s, (string Node, string Port) channel)
        {
            string times = s.Add("Multiply", "float,float");
            s.Wire(channel.Node, channel.Port, times, "a");
            s.Set(times, "b", 255d);
            string half = s.Add("Add", "float,float");
            s.Wire(times, "result", half, "a");
            s.Set(half, "b", 0.5d);
            string held = s.Add("ToByte", "float");
            s.Wire(half, "result", held, "value");
            return (held, "result");
        }

        public static void Readers()
        {
            foreach (var token in VectorTokens)
            {
                var elem = ElemOf(token.ToLowerInvariant())!.Value;
                for (int n = 2; n <= 4; n++)
                {
                    int lanes = n;
                    Claim($"Parse_{token}{n}", s => WholeVector(s, elem, lanes));
                }
            }
            // overrides TailDataParse on purpose, our looser Parse takes "1 2" or "(1, 2)" and refuses "x[1; 2]"
            // the packages reader is the one above, a double lane read as the float it rides on
            for (int n = 2; n <= 4; n++)
            {
                int lanes = n;
                On($"Parse_Int{n}", s => WholeVector(s, ElemOf("int")!.Value, lanes));
                On($"Parse_Float{n}", s => FloatVector(s, lanes));
                On($"Parse_Double{n}", s => FloatVector(s, lanes));
            }
            Claim("Parse_Color32", s =>
            {
                Styled(s, true);
                var (all, values) = Bracketed(s, "byte", 4);
                string make = s.Add("MakeColor");
                for (int i = 0; i < 4; i++)
                {
                    var (node, port) = Channel(s, values[i]);
                    s.Wire(node, port, make, "rgba"[i].ToString());
                }
                Parsed(s, all, (make, "color"), "color");
            });
            Claim("Parse_Decimal", DecimalParse);
        }

        private static void WholeVector(PackageNodeScope s, Elem elem, int lanes)
        {
            Styled(s, true);
            var (all, values) = Bracketed(s, elem.Name, lanes);
            string make = s.Add("MakeVector", Repeat("int", lanes));
            for (int i = 0; i < lanes; i++)
            {
                var (node, port) = elem.Name == "int" ? values[i] : Carry.Lane(s, Carry.From(s, values[i]), elem.Name);
                s.Wire(node, port, make, Xyzw[i]);
            }
            Parsed(s, all, (make, "vector"), "int" + lanes);
        }

        private static void FloatVector(PackageNodeScope s, int lanes)
        {
            Styled(s, false);
            var (all, values) = Bracketed(s, "float", lanes);
            string make = s.Add("MakeVector", Repeat("float", lanes));
            for (int i = 0; i < lanes; i++)
                s.Wire(values[i].Node, values[i].Port, make, Xyzw[i]);
            Parsed(s, all, (make, "vector"), "float" + lanes);
        }

        // the value when everything parsed, else the type's zero, same as the package
        private static void Parsed(PackageNodeScope s, string all, (string Node, string Port) made, string type)
        {
            string value = s.Add("Conditional", type);
            s.Wire(all, "result", value, "condition");
            s.Wire(made.Node, made.Port, value, "whenTrue");
            s.Set(value, "whenFalse", GraphValue.Null);
            s.Out("Value", value, "result");
            s.Out("IsParsed", all, "result");
        }

        private static void Styled(PackageNodeScope s, bool whole)
        {
            if (s.Wired("NumberStyle") || OwnCulture(s, "FormatProvider"))
                s.Problem(whole ? "its number style and culture are not carried; it reads whole numbers with a sign and spaces only"
                    : "its number style and culture are not carried; it reads numbers with a point for decimals");
        }

        // color32 channel as the packages colour, byte * 1/255
        private static (string Node, string Port) Channel(PackageNodeScope s, (string Node, string Port) value)
        {
            string number = s.Add("ToFloat", "byte");
            s.Wire(value.Node, value.Port, number, "value");
            string scaled = s.Add("Multiply", "float,float");
            s.Wire(number, "result", scaled, "a");
            s.Set(scaled, "b", Carry.ByteStep);
            return (scaled, "result");
        }

        // package reader on Str, text between the first '[' and the next ']' split on ';' into exactly count parts,
        // each read as one number of the lane type
        // our byte to ulong readers take "0x" as hex and the packages dont, so a part like that is refused
        // returns whether everything parsed and each parts value
        private static (string All, (string Node, string Port)[] Values) Bracketed(PackageNodeScope s, string type, int count)
        {
            var checks = new List<(string Node, string Port)>();
            string open = s.Add("IndexOf", "string,string");
            s.In("Str", open, "text");
            s.Set(open, "find", "[");
            string close = s.Add("IndexOf", "string,string");
            s.In("Str", close, "text");
            s.Set(close, "find", "]");
            string opened = s.Add("GreaterOrEqual", "int,int");
            s.Wire(open, "index", opened, "a");
            s.Set(opened, "b", 0d);
            checks.Add((opened, "result"));
            string closed = s.Add("GreaterThan", "int,int");
            s.Wire(close, "index", closed, "a");
            s.Wire(open, "index", closed, "b");
            checks.Add((closed, "result"));
            string start = s.Add("Add", "int,int");
            s.Wire(open, "index", start, "a");
            s.Set(start, "b", 1d);
            string length = s.Add("Subtract", "int,int");
            s.Wire(close, "index", length, "a");
            s.Wire(start, "result", length, "b");
            string inner = s.Add("Substring", "string,int,int");
            s.In("Str", inner, "text");
            s.Wire(start, "result", inner, "start");
            s.Wire(length, "result", inner, "length");

            // where each part begins, and the ';' after each part but the last
            var begins = new (string Node, string Port)?[count];
            var ends = new (string Node, string Port)[count];
            for (int i = 0; i < count; i++)
            {
                string mark = s.Add("IndexOf", "string,string,int,bool");
                s.Wire(inner, "result", mark, "text");
                s.Set(mark, "find", ";");
                s.Set(mark, "fromEnd", false);
                if (begins[i] is { } begin)
                    s.Wire(begin.Node, begin.Port, mark, "start");
                else
                    s.Set(mark, "start", 0d);
                ends[i] = (mark, "index");
                if (i < count - 1)
                {
                    string found = s.Add("GreaterOrEqual", "int,int");
                    s.Wire(mark, "index", found, "a");
                    s.Set(found, "b", 0d);
                    checks.Add((found, "result"));
                    string next = s.Add("Add", "int,int");
                    s.Wire(mark, "index", next, "a");
                    s.Set(next, "b", 1d);
                    begins[i + 1] = (next, "result");
                }
                else
                {
                    string none = s.Add("LessThan", "int,int");
                    s.Wire(mark, "index", none, "a");
                    s.Set(none, "b", 0d);
                    checks.Add((none, "result"));
                }
            }

            var values = new (string Node, string Port)[count];
            for (int i = 0; i < count; i++)
            {
                string part = s.Add("Substring", "string,int,int");
                s.Wire(inner, "result", part, "text");
                if (begins[i] is { } begin)
                    s.Wire(begin.Node, begin.Port, part, "start");
                else
                    s.Set(part, "start", 0d);
                if (i < count - 1)
                {
                    string size = s.Add("Subtract", "int,int");
                    s.Wire(ends[i].Node, ends[i].Port, size, "a");
                    if (begins[i] is { } from)
                        s.Wire(from.Node, from.Port, size, "b");
                    else
                        s.Set(size, "b", 0d);
                    s.Wire(size, "result", part, "length");
                }
                string parse = s.Add("Parse", type);
                s.Wire(part, "result", parse, "text");
                checks.Add((parse, "parsed"));
                values[i] = (parse, "value");
                if (type is not ("int" or "long" or "float"))
                {
                    string lower = s.Add("LowerCase");
                    s.Wire(part, "result", lower, "text");
                    string hex = s.Add("StartsWith");
                    s.Wire(lower, "result", hex, "text");
                    s.Set(hex, "start", "0x");
                    string plain = s.Add("Not", "bool");
                    s.Wire(hex, "result", plain, "value");
                    checks.Add((plain, "result"));
                }
            }

            string all = s.Add("And", Repeat("bool", checks.Count));
            for (int i = 0; i < checks.Count; i++)
                s.Wire(checks[i].Node, checks[i].Port, all, Lettered(i));
            return (all, values);
        }
    }
}
