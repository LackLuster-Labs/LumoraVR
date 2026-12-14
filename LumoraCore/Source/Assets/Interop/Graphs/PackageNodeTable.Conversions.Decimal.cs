// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Lumora.Script;

namespace Lumora.Core.Assets.Interop;

// decimal values use double storage so precision and trailing zeroes are lost
// float and double inputs round to 7 and 15 significant digits
// invalid decimal values can continue as NaN or an out-of-range number - xlinka
internal static partial class PackageNodeTable
{
    private static partial class CastLanes
    {
        private static readonly string[] Wholes = { "byte", "sbyte", "short", "ushort", "int", "uint", "long", "ulong" };

        public static void Decimals()
        {
            foreach (var t in Wholes)
            {
                string type = t;
                Claim($"Cast_{type}_To_decimal", s => One(s, "ToDouble", type));
                Claim($"Cast_decimal_To_{type}", s => One(s, Into(type), "double"));
            }
            Claim("Cast_decimal_To_double", s => One(s, "Relay", "double"));
            Claim("Cast_decimal_To_float", s => One(s, "ToFloat", "double"));
            Claim("Cast_char_To_decimal", s =>
            {
                string code = s.Add("CharToCode");
                s.In("Input", code, "character", GraphValue.Null);
                string wide = s.Add("ToDouble", "int");
                s.Wire(code, "code", wide, "value");
                s.Out("", wide, "result");
            });
            Claim("Cast_decimal_To_char", s =>
            {
                string held = s.Add("ToUShort", "double");
                s.In("Input", held, "value", GraphValue.Null);
                string code = s.Add("ToInt", "ushort");
                s.Wire(held, "result", code, "value");
                string character = s.Add("CodeToChar");
                s.Wire(code, "result", character, "code");
                s.Out("", character, "character");
            });
            Claim("Cast_float_To_decimal", s =>
            {
                string wide = s.Add("ToDouble", "float");
                s.In("Input", wide, "value", GraphValue.Null);
                var (node, port) = Significant(s, (wide, "result"), 7);
                s.Out("", node, port);
            });
            Claim("Cast_double_To_decimal", s =>
            {
                string relay = s.Add("Relay", "double");
                s.In("Input", relay, "value", GraphValue.Null);
                var (node, port) = Significant(s, (relay, "result"), 15);
                s.Out("", node, port);
            });
        }

        public static string Into(string type) => type switch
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
        };

        // input through one node of ours with value and result ports
        private static void One(PackageNodeScope s, string node, string signature)
        {
            string ours = s.Add(node, signature);
            s.In("Input", ours, "value", GraphValue.Null);
            s.Out("", ours, "result");
        }

        // round to that many significant digits, halves to even, max 28 decimals
        // digits counted from the exact power of ten, scaled up by multiplying and down by dividing, same as the
        // package runtime
        private static (string Node, string Port) Significant(PackageNodeScope s, (string Node, string Port) x, int digits)
        {
            string abs = s.Add("Abs", "double");
            s.Wire(x.Node, x.Port, abs, "value");
            // zero has no power of ten, any tiny one lands on 28 decimals and rounds to zero there
            string floor = s.Add("Max", "double,double");
            s.Wire(abs, "result", floor, "a");
            s.Set(floor, "b", 1e-300);
            string log = s.Add("Logarithm", "double,double");
            s.Wire(floor, "result", log, "value");
            s.Set(log, "base", 10d);
            string exponent = s.Add("FloorToInt", "double");
            s.Wire(log, "result", exponent, "value");
            string wanted = s.Add("Subtract", "int,int");
            s.Set(wanted, "a", (double)(digits - 1));
            s.Wire(exponent, "result", wanted, "b");
            string power = s.Add("Min", "int,int");
            s.Wire(wanted, "result", power, "a");
            s.Set(power, "b", 28d);
            string up = s.Add("GreaterOrEqual", "int,int");
            s.Wire(power, "result", up, "a");
            s.Set(up, "b", 0d);
            string size = s.Add("Abs", "int");
            s.Wire(power, "result", size, "value");
            string sizeWide = s.Add("ToDouble", "int");
            s.Wire(size, "result", sizeWide, "value");
            string ten = s.Add("Pow", "double,double");
            s.Set(ten, "value", 10d);
            s.Wire(sizeWide, "result", ten, "power");
            var scaled = Scale(s, (abs, "result"), (ten, "result"), up, true);
            string round = s.Add("Round", "double");
            s.Wire(scaled.Node, scaled.Port, round, "value");
            var back = Scale(s, (round, "result"), (ten, "result"), up, false);
            string below = s.Add("LessThan", "double,double");
            s.Wire(x.Node, x.Port, below, "a");
            s.Set(below, "b", 0d);
            string negated = s.Add("Negate", "double");
            s.Wire(back.Node, back.Port, negated, "value");
            string signed = s.Add("Conditional", "double");
            s.Wire(below, "result", signed, "condition");
            s.Wire(negated, "result", signed, "whenTrue");
            s.Wire(back.Node, back.Port, signed, "whenFalse");
            return (signed, "result");
        }

        // up = times the power of ten, divide on the way back, else divided by it
        private static (string Node, string Port) Scale(PackageNodeScope s, (string Node, string Port) value, (string Node, string Port) ten,
            string up, bool going)
        {
            string times = s.Add("Multiply", "double,double");
            s.Wire(value.Node, value.Port, times, "a");
            s.Wire(ten.Node, ten.Port, times, "b");
            string over = s.Add("Divide", "double,double");
            s.Wire(value.Node, value.Port, over, "a");
            s.Wire(ten.Node, ten.Port, over, "b");
            string pick = s.Add("Conditional", "double");
            s.Wire(up, "result", pick, "condition");
            s.Wire(going ? times : over, "result", pick, "whenTrue");
            s.Wire(going ? over : times, "result", pick, "whenFalse");
            return (pick, "result");
        }

        // decimal text the packages way, every digit and never an exponent
        // ours writes the shortest round-trip digits so the exponent form like "1E-07" or "1.5E+20" gets expanded here
        public static string DecimalText(PackageNodeScope s, string theirInput)
        {
            string text = s.Add("ToText", "double");
            s.In(theirInput, text, "value", GraphValue.Null);
            string at = s.Add("IndexOf", "string,string");
            s.Wire(text, "result", at, "text");
            s.Set(at, "find", "E");
            string hasExponent = s.Add("GreaterOrEqual", "int,int");
            s.Wire(at, "index", hasExponent, "a");
            s.Set(hasExponent, "b", 0d);
            string mantissa = s.Add("Substring", "string,int,int");
            s.Wire(text, "result", mantissa, "text");
            s.Set(mantissa, "start", 0d);
            s.Wire(at, "index", mantissa, "length");
            string after = s.Add("Add", "int,int");
            s.Wire(at, "index", after, "a");
            s.Set(after, "b", 1d);
            string exponentText = s.Add("Substring", "string,int,int");
            s.Wire(text, "result", exponentText, "text");
            s.Wire(after, "result", exponentText, "start");
            string exponent = s.Add("Parse", "int");
            s.Wire(exponentText, "result", exponent, "text");
            string negative = s.Add("StartsWith");
            s.Wire(mantissa, "result", negative, "text");
            s.Set(negative, "start", "-");
            string skip = s.Add("Conditional", "int");
            s.Wire(negative, "result", skip, "condition");
            s.Set(skip, "whenTrue", 1d);
            s.Set(skip, "whenFalse", 0d);
            string body = s.Add("Substring", "string,int,int");
            s.Wire(mantissa, "result", body, "text");
            s.Wire(skip, "result", body, "start");
            string digits = s.Add("Replace");
            s.Wire(body, "result", digits, "text");
            s.Set(digits, "find", ".");
            s.Set(digits, "with", "");
            string count = s.Add("TextLength");
            s.Wire(digits, "result", count, "text");
            string sign = s.Add("Conditional", "string");
            s.Wire(negative, "result", sign, "condition");
            s.Set(sign, "whenTrue", "-");
            s.Set(sign, "whenFalse", "");

            // below one, "0." and the zeros before the first digit
            string leading = s.Add("Subtract", "int,int");
            s.Set(leading, "a", -1d);
            s.Wire(exponent, "value", leading, "b");
            string small = Joined(s, (sign, "result"), "0.", Zeros(s, (leading, "result")), (digits, "result"));

            // one or more, the point after exponent + 1 digits, or zeros to fill up to it
            string point = s.Add("Add", "int,int");
            s.Wire(exponent, "value", point, "a");
            s.Set(point, "b", 1d);
            string missing = s.Add("Subtract", "int,int");
            s.Wire(point, "result", missing, "a");
            s.Wire(count, "result", missing, "b");
            string filled = Joined(s, (sign, "result"), (digits, "result"), Zeros(s, (missing, "result")));
            string head = s.Add("Substring", "string,int,int");
            s.Wire(digits, "result", head, "text");
            s.Set(head, "start", 0d);
            s.Wire(point, "result", head, "length");
            string tail = s.Add("Substring", "string,int,int");
            s.Wire(digits, "result", tail, "text");
            s.Wire(point, "result", tail, "start");
            string split = Joined(s, (sign, "result"), (head, "result"), ".", (tail, "result"));
            string whole = s.Add("GreaterOrEqual", "int,int");
            s.Wire(point, "result", whole, "a");
            s.Wire(count, "result", whole, "b");
            string large = Pick(s, (whole, "result"), filled, split);

            string tiny = s.Add("LessThan", "int,int");
            s.Wire(exponent, "value", tiny, "a");
            s.Set(tiny, "b", 0d);
            string expanded = Pick(s, (tiny, "result"), small, large);
            return Pick(s, (hasExponent, "result"), expanded, text);
        }

        private static readonly string ZeroRun = new('0', 340);

        private static (string Node, string Port) Zeros(PackageNodeScope s, (string Node, string Port) count)
        {
            string zeros = s.Add("Substring", "string,int,int");
            s.Set(zeros, "text", ZeroRun);
            s.Set(zeros, "start", 0d);
            s.Wire(count.Node, count.Port, zeros, "length");
            return (zeros, "result");
        }

        private static string Pick(PackageNodeScope s, (string Node, string Port) condition, string whenTrue, string whenFalse)
        {
            string pick = s.Add("Conditional", "string");
            s.Wire(condition.Node, condition.Port, pick, "condition");
            s.Wire(whenTrue, "result", pick, "whenTrue");
            s.Wire(whenFalse, "result", pick, "whenFalse");
            return pick;
        }

        // joins text pieces, each a fixed string or a port
        public static string Joined(PackageNodeScope s, params object[] parts)
        {
            string join = s.Add("Concat", Repeat("string", parts.Length));
            for (int i = 0; i < parts.Length; i++)
            {
                if (parts[i] is string fixedText)
                    s.Set(join, Lettered(i), fixedText);
                else
                {
                    var (node, port) = ((string, string))parts[i];
                    s.Wire(node, port, join, Lettered(i));
                }
            }
            return join;
        }

        // decimal.TryParse the way the package calls it, point for decimals, optional exponent
        // fails on NaN, infinity or past 7.9e28, zero below half of the 28th decimal
        public static void DecimalParse(PackageNodeScope s)
        {
            string parse = s.Add("Parse", "double");
            s.In("Str", parse, "text");
            string abs = s.Add("Abs", "double");
            s.Wire(parse, "value", abs, "value");
            string fits = s.Add("LessThan", "double,double");
            s.Wire(abs, "result", fits, "a");
            s.Set(fits, "b", 7.9228162514264338e28);
            string parsed = s.Add("And", "bool,bool");
            s.Wire(parse, "parsed", parsed, "a");
            s.Wire(fits, "result", parsed, "b");
            string shows = s.Add("GreaterOrEqual", "double,double");
            s.Wire(abs, "result", shows, "a");
            s.Set(shows, "b", 5e-29);
            string kept = s.Add("And", "bool,bool");
            s.Wire(parsed, "result", kept, "a");
            s.Wire(shows, "result", kept, "b");
            string value = s.Add("Conditional", "double");
            s.Wire(kept, "result", value, "condition");
            s.Wire(parse, "value", value, "whenTrue");
            s.Set(value, "whenFalse", 0d);
            s.Out("Value", value, "result");
            s.Out("IsParsed", parsed, "result");
        }
    }
}
