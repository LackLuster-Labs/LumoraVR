// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using Lumora.Script;

namespace Lumora.Core.Assets.Interop;

// text comparison is ordinal and characters need Char To Text for their literal value - xlinka
internal static partial class PackageNodeTable
{
    private static void DataText()
    {
        // no value set gives null text, Is Null tells it apart from empty
        On("NullString", s => s.Out("", s.Add("Constant", "string"), "result"));
        On("EmptyString", s =>
        {
            string empty = s.Add("Constant", "string");
            s.Set(empty, "value", string.Empty);
            s.Out("", empty, "result");
        });

        // two classes share the name. char form is LF in both
        // text form is the machine line ending in the package, CR LF on bloody Windows, always LF here
        On("NewLine", s =>
        {
            bool character = s.Node.Namespace.EndsWith(".Characters", StringComparison.Ordinal);
            string line = s.Add("Constant", character ? "char" : "string");
            s.Set(line, "value", character ? "U+000A" : "\n");
            s.Out("", line, "result");
        });

        foreach (var (cls, code) in new[] { ("Backspace", 8), ("Bell", 7), ("CarriageReturn", 13), ("FormFeed", 12), ("Space", 32), ("Tab", 9), ("VerticalTab", 11) })
        {
            // char constants are written as their code point text, a plain number would read as the digit
            On(cls, s =>
            {
                string character = s.Add("Constant", "char");
                s.Set(character, "value", $"U+{code:X4}");
                s.Out("", character, "result");
            });
        }

        // the package never finds empty text or an empty part, ours finds an empty part in anything
        foreach (var (cls, ours, port) in new[] { ("StartsWith", "StartsWith", "start"), ("EndsWith", "EndsWith", "end") })
        {
            On(cls, s =>
            {
                string test = s.Add(ours);
                s.In("Str", test, "text");
                s.In("Substring", test, port);
                string both = s.Add("And", "bool,bool,bool");
                s.Wire(test, "result", both, "a");
                s.Wire(NotEmpty(s, "Str"), "result", both, "b");
                s.Wire(NotEmpty(s, "Substring"), "result", both, "c");
                s.Out("", both, "result");
            });
        }

        On("StringJoin", s =>
        {
            int count = s.Node.Refs("Inputs").Count;
            if (count == 0)
            {
                s.OutConstant("", string.Empty);
                return;
            }
            int ports = System.Math.Max(2, count * 2 - 1);
            string join = s.Add("Concat", string.Join(",", System.Linq.Enumerable.Repeat("string", ports)));
            for (int i = 0; i < count; i++)
            {
                s.InAt("Inputs", i, join, Lettered(i * 2));
                if (i < count - 1)
                    s.In("Separator", join, Lettered(i * 2 + 1), string.Empty);
            }
            if (count == 1)
                s.Set(join, "b", string.Empty);
            s.Out("", join, "result");
        });

        // count non-overlapping matches and return zero for empty text or search - xlinka
        On("CountOccurrences", s =>
        {
            bool blind = ComparisonIgnoresCase(s, "ComparisonMode");
            var text = Lowered(s, "Str", blind);
            var search = Lowered(s, "Search", blind);
            string split = s.Add("SplitText");
            s.Wire(text.Node, text.Port, split, "text");
            s.Wire(search.Node, search.Port, split, "separator");
            string pieces = s.Add("ListCount", "string");
            s.Wire(split, "parts", pieces, "list");
            string less = s.Add("Subtract", "int,int");
            s.Wire(pieces, "result", less, "a");
            s.Set(less, "b", 1d);
            string any = s.Add("And", "bool,bool");
            s.Wire(NotEmpty(s, "Str"), "result", any, "a");
            s.Wire(NotEmpty(s, "Search"), "result", any, "b");
            string pick = s.Add("Conditional", "int");
            s.Wire(any, "result", pick, "condition");
            s.Wire(less, "result", pick, "whenTrue");
            s.Set(pick, "whenFalse", 0d);
            s.Out("", pick, "result");
        });

        // index outside the text gives a null char in both
        Map("GetCharacter", "GetCharacter", null, ins: "Str=text Index=index", outs: "=character");
        Map("ToUTF16", "CharToCode", null, ins: "Character=character", outs: "=code");
        // out of range is the null character here, the package wraps the number into a char
        Map("FromUTF16", "CodeToChar", null, ins: "UTF16=code", outs: "=character");
        // not a code point = empty text here, null in the package
        Map("FromUTF32", "TextFromCodePoint", null, ins: "UTF32=codePoint", outs: "=text");
        // a lone surrogate reads as itself here, 0 in the package
        Map("StringToUTF32", "CodePointAt", null, ins: "Str=text Index=index", outs: "=codePoint");
        Map("SurrogatePairToUTF32", "FromUtf16", null, ins: "HighSurrogate=high LowSurrogate=low", outs: "=codePoint");

        // repeat = a list of the text, joined. count below 1 is empty text in both
        On("MultiplyString", s =>
        {
            string times = s.Add("Max", "int,int");
            s.In("B", times, "a");
            s.Set(times, "b", 0d);
            string fill = s.Add("ListFill", "string");
            s.Wire(times, "result", fill, "count");
            s.In("A", fill, "value");
            string join = s.Add("JoinList");
            s.Wire(fill, "list", join, "list");
            s.Set(join, "separator", string.Empty);
            s.Out("", join, "text");
        });

        // null comes out as empty text here
        Map("TrimString", "Trim", null, ins: "A=text", outs: "=result");

        // text and char forms share the class name, the namespace or input name tells them apart
        Same(s =>
        {
            bool upper = s.Node.Class == "ToUpper";
            if (s.Node.Has("Character") || s.Node.Namespace.EndsWith(".Characters", StringComparison.Ordinal))
            {
                string one = s.Add(upper ? "UpperCase" : "LowerCase", "char");
                s.In("Character", one, "character");
                s.Out("", one, "result");
                return;
            }
            string all = s.Add(upper ? "UpperCase" : "LowerCase");
            s.In("Str", all, "text");
            s.Out("", all, "result");
        }, "ToUpper", "ToLower");

        // first char upper, rest untouched, empty stays empty
        On("Capitalize", s =>
        {
            string first = s.Add("GetCharacter");
            s.In("Str", first, "text");
            s.Set(first, "index", 0d);
            string up = s.Add("UpperCase", "char");
            s.Wire(first, "character", up, "character");
            string head = s.Add("CharToText");
            s.Wire(up, "result", head, "character");
            string rest = s.Add("Substring", "string,int,int");
            s.In("Str", rest, "text");
            s.Set(rest, "start", 1d);
            string join = s.Add("Concat", "string,string");
            s.Wire(head, "result", join, "a");
            s.Wire(rest, "result", join, "b");
            string pick = s.Add("Conditional", "string");
            s.Wire(NotEmpty(s, "Str"), "result", pick, "condition");
            s.Wire(join, "result", pick, "whenTrue");
            s.In("Str", pick, "whenFalse");
            s.Out("", pick, "result");
        });

        foreach (var (cls, charFirst) in new[] { ("ConcatenateCharString", true), ("ConcatenateStringChar", false) })
        {
            On(cls, s =>
            {
                string character = s.Add("CharToText");
                s.In(charFirst ? "A" : "B", character, "character");
                string join = s.Add("Concat", "string,string");
                if (charFirst)
                {
                    s.Wire(character, "result", join, "a");
                    s.In("B", join, "b");
                }
                else
                {
                    s.In("A", join, "a");
                    s.Wire(character, "result", join, "b");
                }
                s.Out("", join, "result");
            });
        }
        On("ConcatenateChars", s =>
        {
            string join = s.Add("Concat", "string,string");
            foreach (var (theirs, port) in new[] { ("A", "a"), ("B", "b") })
            {
                string character = s.Add("CharToText");
                s.In(theirs, character, "character");
                s.Wire(character, "result", join, port);
            }
            s.Out("", join, "result");
        });

        // no list = empty text here, null in the package
        Map("CharsToString", "JoinList", "list<char>,string", ins: "Values=characters", outs: "=text");
        Map("JoinString", "JoinList", null, ins: "Values=list Separator=separator", outs: "=text", values: "Separator=");

        // empty pieces kept and nothing trimmed here, RemoveEmptyEntries and TrimEntries are ignored
        On("SplitString", s =>
        {
            string split = s.Add("SplitText");
            s.In("String", split, "text");
            s.In("Separator", split, "separator");
            s.Out("", split, "parts");
            if (s.Wired("RemoveEmptyEntries") || s.Wired("TrimEntries"))
                s.Problem("its options to drop empty pieces and trim them are not carried; every piece is kept as cut");
        });

        // replaces the first match from StartIndex on, text unchanged when there is none
        On("ReplaceFirstSubstring", s =>
        {
            if (ComparisonIgnoresCase(s, "ComparisonMode"))
                s.Problem("its case-blind search is not carried; the find is exact");
            string start = s.Add("Max", "int,int");
            s.In("StartIndex", start, "a", 0d);
            s.Set(start, "b", 0d);
            string find = s.Add("IndexOf", "string,string,int,bool");
            s.In("Str", find, "text");
            s.In("SearchFor", find, "find");
            s.Wire(start, "result", find, "start");
            s.Set(find, "fromEnd", false);
            string head = s.Add("Substring", "string,int,int");
            s.In("Str", head, "text");
            s.Set(head, "start", 0d);
            s.Wire(find, "index", head, "length");
            string length = s.Add("TextLength");
            s.In("SearchFor", length, "text");
            string after = s.Add("Add", "int,int");
            s.Wire(find, "index", after, "a");
            s.Wire(length, "result", after, "b");
            string tail = s.Add("Substring", "string,int,int");
            s.In("Str", tail, "text");
            s.Wire(after, "result", tail, "start");
            string join = s.Add("Concat", "string,string,string");
            s.Wire(head, "result", join, "a");
            s.In("ReplaceWith", join, "b");
            s.Wire(tail, "result", join, "c");
            string found = s.Add("GreaterOrEqual", "int,int");
            s.Wire(find, "index", found, "a");
            s.Set(found, "b", 0d);
            string any = s.Add("And", "bool,bool,bool");
            s.Wire(found, "result", any, "a");
            s.Wire(NotEmpty(s, "Str"), "result", any, "b");
            s.Wire(NotEmpty(s, "SearchFor"), "result", any, "c");
            string pick = s.Add("Conditional", "string");
            s.Wire(any, "result", pick, "condition");
            s.Wire(join, "result", pick, "whenTrue");
            s.In("Str", pick, "whenFalse");
            s.Out("", pick, "result");
        });

        // StartIndex outside the text = null in the package, unchanged text in ours
        On("StringInsert", s =>
        {
            string head = s.Add("Substring", "string,int,int");
            s.In("Str", head, "text");
            s.Set(head, "start", 0d);
            s.In("StartIndex", head, "length", 0d);
            string tail = s.Add("Substring", "string,int,int");
            s.In("Str", tail, "text");
            s.In("StartIndex", tail, "start", 0d);
            string join = s.Add("Concat", "string,string,string");
            s.Wire(head, "result", join, "a");
            s.In("Value", join, "b");
            s.Wire(tail, "result", join, "c");
            string length = s.Add("TextLength");
            s.In("Str", length, "text");
            string inside = s.Add("IsBetween", "int,int,int");
            s.In("StartIndex", inside, "value", 0d);
            s.Set(inside, "min", 0d);
            s.Wire(length, "result", inside, "max");
            string pick = s.Add("Conditional", "string");
            s.Wire(inside, "result", pick, "condition");
            s.Wire(join, "result", pick, "whenTrue");
            s.In("Str", pick, "whenFalse");
            s.Out("", pick, "result");
        });

        // our twelveHour = not Use24HourClock
        // unwired, the package shows the 24 hour clock with seconds and ms
        On("FormatDateTimeAsTime", s =>
        {
            string show = s.Add("FormatTimeOfDay");
            s.In("Date", show, "date");
            string twelve = s.Add("Not", "bool");
            s.In("Use24HourClock", twelve, "value", true);
            s.Wire(twelve, "result", show, "twelveHour");
            s.In("ShowSeconds", show, "seconds", true);
            s.In("ShowMilliseconds", show, "milliseconds", true);
            s.Out("", show, "text");
            if (OwnCulture(s, "FormatProvider"))
                s.Problem("its culture is not carried; the time reads the same on every machine");
        });

        // short date, machine culture in the package, month/day/year with invariant digits here
        On("FormatDateTimeAsDate", s =>
        {
            string show = s.Add("FormatDate");
            s.In("Date", show, "date");
            s.Set(show, "format", "d");
            s.Out("", show, "text");
            if (OwnCulture(s, "FormatProvider"))
                s.Problem("its culture is not carried; the date reads the same on every machine");
        });
    }

    private static string NotEmpty(PackageNodeScope s, string theirInput)
    {
        string length = s.Add("TextLength");
        s.In(theirInput, length, "text");
        string some = s.Add("GreaterThan", "int,int");
        s.Wire(length, "result", some, "a");
        s.Set(some, "b", 0d);
        return some;
    }

    private static bool ComparisonIgnoresCase(PackageNodeScope s, string theirInput)
        => s.Feeder(theirInput) is { Class: "ValueInput" } mode && mode.Value("Value") is string name
            && name.EndsWith("IgnoreCase", StringComparison.Ordinal);

    private static (string Node, string Port) Lowered(PackageNodeScope s, string theirInput, bool lower)
    {
        string node = s.Add(lower ? "LowerCase" : "Concat", lower ? null : "string,string");
        s.In(theirInput, node, lower ? "text" : "a");
        if (!lower)
            s.Set(node, "b", string.Empty);
        return (node, "result");
    }
}
