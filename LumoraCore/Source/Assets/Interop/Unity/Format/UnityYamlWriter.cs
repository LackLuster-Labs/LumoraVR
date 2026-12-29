// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Globalization;
using System.Text;

namespace Lumora.Core.Assets.Interop.Unity;

// writes a parsed object back as text UnityYaml reads the same, pointers as flow maps and the rest as blocks - xlinka
internal static class UnityYamlWriter
{
    private const int MaxDepth = 64;

    public static string Write(UnityDocument doc, Func<UnityMap, string?> replace)
    {
        var sb = new StringBuilder();
        sb.Append("--- !u!").Append(doc.ClassId.ToString(CultureInfo.InvariantCulture)).Append(" &").Append(doc.FileId.ToString(CultureInfo.InvariantCulture));
        if (doc.Stripped)
            sb.Append(" stripped");
        sb.Append('\n').Append(doc.TypeName).Append(":\n");
        Entries(sb, doc.Body, 2, replace, 0);
        return sb.ToString();
    }

    public static bool IsRef(UnityMap map)
    {
        if (map.Entries.Count == 0 || map["fileID"] == null)
            return false;
        foreach (var (key, value) in map.Entries)
            if (key is not ("fileID" or "guid" or "type") || value is not UnityScalar)
                return false;
        return true;
    }

    private static void Entries(StringBuilder sb, UnityMap map, int indent, Func<UnityMap, string?> replace, int depth)
    {
        foreach (var (key, value) in map.Entries)
        {
            sb.Append(' ', indent).Append(Key(key)).Append(':');
            Value(sb, value, indent, replace, depth + 1, item: false);
        }
    }

    // after "key:" or a list dash, the owner at indent
    private static void Value(StringBuilder sb, UnityNode value, int indent, Func<UnityMap, string?> replace, int depth, bool item)
    {
        if (depth > MaxDepth)
            throw new InvalidOperationException("A document is nested deeper than any real one.");
        switch (value)
        {
            case UnityMap map when IsRef(map):
                sb.Append(' ').Append(replace(map) ?? Flow(map)).Append('\n');
                break;
            case UnityMap { Entries.Count: 0 }:
                sb.Append(" {}\n");
                break;
            case UnityMap map:
                sb.Append('\n');
                Entries(sb, map, indent + 2, replace, depth);
                break;
            case UnitySeq { Items.Count: 0 }:
                sb.Append(" []\n");
                break;
            case UnitySeq seq:
                {
                    sb.Append('\n');
                    // a list under a key sits at the key's own indent, a list in a list one level in
                    int at = item ? indent + 2 : indent;
                    foreach (var entry in seq.Items)
                    {
                        sb.Append(' ', at).Append('-');
                        Value(sb, entry, at, replace, depth + 1, item: true);
                    }
                    break;
                }
            default:
                sb.Append(' ').Append(Scalar(value.Text ?? "")).Append('\n');
                break;
        }
    }

    private static string Flow(UnityMap map)
    {
        var sb = new StringBuilder("{");
        for (int i = 0; i < map.Entries.Count; i++)
        {
            if (i > 0)
                sb.Append(", ");
            var text = map.Entries[i].Value.Text ?? "";
            sb.Append(map.Entries[i].Key).Append(": ").Append(IsWord(text) ? text : "'" + text.Replace("'", "''") + "'");
        }
        return sb.Append('}').ToString();
    }

    private static bool IsWord(string s)
    {
        if (s.Length == 0)
            return false;
        foreach (char c in s)
            if (!char.IsAsciiLetterOrDigit(c) && c != '-')
                return false;
        return true;
    }

    private static string Key(string key)
    {
        bool plain = key.Length > 0 && !char.IsWhiteSpace(key[0]) && !char.IsWhiteSpace(key[^1]) && key[0] is not ('\'' or '"' or '-')
            && key.IndexOfAny(new[] { ':', '{', '[', '\n', '\r', '\t' }) < 0;
        return plain ? key : "'" + key.Replace("'", "''") + "'";
    }

    private static string Scalar(string s)
    {
        if (s.Length == 0)
            return "''";
        bool plain = !char.IsWhiteSpace(s[0]) && !char.IsWhiteSpace(s[^1]) && s[0] is not ('\'' or '"' or '{' or '[')
            && !s.Contains(": ", StringComparison.Ordinal) && s[^1] != ':' && s.IndexOfAny(new[] { '\n', '\r', '\t', '\0' }) < 0;
        if (plain)
            return s;
        var sb = new StringBuilder(s.Length + 2).Append('"');
        foreach (char c in s)
        {
            switch (c)
            {
                case '\\': sb.Append("\\\\"); break;
                case '"': sb.Append("\\\""); break;
                case '\n': sb.Append("\\n"); break;
                case '\r': sb.Append("\\r"); break;
                case '\t': sb.Append("\\t"); break;
                case '\0': sb.Append("\\0"); break;
                default: sb.Append(c); break;
            }
        }
        return sb.Append('"').ToString();
    }
}
