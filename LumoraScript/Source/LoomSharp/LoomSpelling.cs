// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;

namespace Lumora.Script.LoomSharp;

// Shared reader/writer spelling must round-trip numeric bits, including negative zero. - xlinka
public static class LoomSpelling
{
    public const int TextVersion = 1;

    private static readonly HashSet<string> Keywords = new(StringComparer.Ordinal)
    {
        "loom", "ref", "stored", "local", "const", "let", "var", "on", "func", "chain", "goto", "unreached", "node",
        "wire", "if", "else", "while", "repeat", "for", "foreach", "sequence", "waiting", "switch", "return", "pulse",
        "display", "drive", "as", "true", "false", "null", "data", "flow", "this",
    };

    public static bool IsKeyword(string word) => Keywords.Contains(word);

    // an identifier text can use bare as a symbol
    public static bool IsSymbol(string? name)
    {
        if (string.IsNullOrEmpty(name) || !char.IsAsciiLetter(name[0]) || IsKeyword(name) || name.Length > NodePort.MaxNameLength)
            return false;
        foreach (char c in name)
        {
            if (!char.IsAsciiLetterOrDigit(c) && c != '_')
                return false;
        }
        return true;
    }

    // a double that is exactly a float widened goes out as that float with f when that is shorter, 0.6f and not
    // 0.6000000238418579. 0.6f reads back as the float widened, never as the double 0.6, so each value keeps one
    // spelling -xlinka
    public static string Number(double value)
    {
        var text = value.ToString("R", CultureInfo.InvariantCulture).Replace('E', 'e');
        float single = (float)value;
        if (float.IsFinite(single) && BitConverter.DoubleToInt64Bits(single) == BitConverter.DoubleToInt64Bits(value))
        {
            var shorter = Float(single);
            if (shorter.Length + 1 < text.Length)
                return shorter + "f";
        }
        return text;
    }

    public static string Float(float value)
    {
        var text = value.ToString("R", CultureInfo.InvariantCulture);
        return text.Replace('E', 'e');
    }

    // a number spelled so the spelling carries its type: int and long whole, float exact as a float, double any
    public static string? Typed(double value, string type)
    {
        var text = value.ToString("R", CultureInfo.InvariantCulture).Replace('E', 'e');
        switch (type)
        {
            case "int":
                return Math.Floor(value) == value && value >= int.MinValue && value <= int.MaxValue && !text.Contains('e') ? text : null;
            case "long":
                return Math.Floor(value) == value ? text + "L" : null;
            case "float":
                float single = (float)value;
                return float.IsFinite(single) && BitConverter.DoubleToInt64Bits(single) == BitConverter.DoubleToInt64Bits(value)
                    ? Float(single) + "f" : null;
            case "double":
                return text.Contains('.') || text.Contains('e') ? text : text + "d";
        }
        return null;
    }

    // what a number token types as when it is an operand
    public static string NumberTypeOf(string token)
    {
        if (token.EndsWith('f') || token.EndsWith('F'))
            return "float";
        if (token.EndsWith('L'))
            return "long";
        if (token.EndsWith('d') || token.EndsWith('D') || token.Contains('.') || token.Contains('e') || token.Contains('E'))
            return "double";
        return "int";
    }

    // f reads the digits as a float and widens it, d and L read them as written
    public static bool TryNumber(string text, out double value)
    {
        value = 0;
        if (text.Length > 1 && text[^1] is 'f' or 'F')
        {
            if (!float.TryParse(text.AsSpan(0, text.Length - 1), NumberStyles.Float, CultureInfo.InvariantCulture, out float single)
                || !float.IsFinite(single))
                return false;
            value = single;
            return true;
        }
        var digits = text.Length > 1 && text[^1] is 'd' or 'D' or 'L' ? text[..^1] : text;
        return double.TryParse(digits, NumberStyles.Float, CultureInfo.InvariantCulture, out value) && double.IsFinite(value);
    }

    public static bool TryFloat(string text, out float value)
        => float.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out value) && float.IsFinite(value);

    public static string Quote(string text)
    {
        var quoted = new StringBuilder(text.Length + 2);
        quoted.Append('"');
        foreach (char c in text)
        {
            switch (c)
            {
                case '\\': quoted.Append("\\\\"); break;
                case '"': quoted.Append("\\\""); break;
                case '\n': quoted.Append("\\n"); break;
                case '\r': quoted.Append("\\r"); break;
                case '\t': quoted.Append("\\t"); break;
                default:
                    if (NeedsEscape(c))
                        quoted.Append("\\u").Append(((int)c).ToString("x4", CultureInfo.InvariantCulture));
                    else
                        quoted.Append(c);
                    break;
            }
        }
        quoted.Append('"');
        return quoted.ToString();
    }

    // controls, lone halves and the invisible ones go out as \u so the text survives any file or clipboard
    private static bool NeedsEscape(char c)
    {
        if (c < ' ' || (c >= '\u007f' && c <= '\u009f') || char.IsSurrogate(c))
            return true;
        var category = char.GetUnicodeCategory(c);
        return category is UnicodeCategory.Format or UnicodeCategory.LineSeparator or UnicodeCategory.ParagraphSeparator
            or UnicodeCategory.OtherNotAssigned or UnicodeCategory.PrivateUse;
    }

    // what a bare <...> may hold: the lexer's characters with the brackets paired
    public static bool IsBareSignature(string? text)
    {
        if (string.IsNullOrEmpty(text))
            return false;
        int depth = 0;
        foreach (char c in text)
        {
            if (!LoomLexer.IsSignatureChar(c))
                return false;
            if (c == '<')
                depth++;
            else if (c == '>' && --depth < 0)
                return false;
        }
        return depth == 0;
    }

    public static string Signature(string signature)
        => IsBareSignature(signature) ? "<" + signature + ">" : "<" + Quote(signature) + ">";

    // a type a declaration names bare: a word, then its arguments in <> when it has some
    public static bool IsBareType(string? text)
    {
        if (string.IsNullOrEmpty(text) || !(char.IsAsciiLetter(text[0]) || text[0] == '_'))
            return false;
        int open = text.IndexOf('<');
        var head = open < 0 ? text : text[..open];
        foreach (char c in head)
        {
            if (!char.IsAsciiLetterOrDigit(c) && c != '_')
                return false;
        }
        if (open < 0)
            return true;
        return text[^1] == '>' && IsBareSignature(text[(open + 1)..^1]) && text[(open + 1)..^1].Length > 0;
    }

    public static string Type(string type) => IsBareType(type) ? type : Quote(type);

    public static string Value(GraphValue value) => value.Kind switch
    {
        GraphValueKind.Null => "null",
        GraphValueKind.Bool => value.Bool ? "true" : "false",
        GraphValueKind.Number => Number(value.Number),
        GraphValueKind.String => Quote(value.String!),
        GraphValueKind.Numbers => "[" + string.Join(", ", Array.ConvertAll(value.Numbers, Number)) + "]",
        GraphValueKind.Binding => $"ref({value.Binding.ToString(CultureInfo.InvariantCulture)})",
        _ => "null",
    };

    // first letter lowered, what a printed symbol is named after
    public static string Lowered(string name)
        => string.IsNullOrEmpty(name) ? "node" : char.ToLowerInvariant(name[0]) + name[1..];
}
