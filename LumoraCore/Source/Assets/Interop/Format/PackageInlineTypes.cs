// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using System.Text;
using Lumora.Core.Persistence;

namespace Lumora.Core.Assets.Interop;

// saves from before the type table name every component inline, in the runtimes own spelling with a version
// and key on each argument, the reader gathers those into a table in the later spelling so old and new saves
// import alike - xlinka
internal static class PackageInlineTypes
{
    // the runtime names of the primitives, written by the short names in a table
    private static readonly Dictionary<string, string> Primitives = new(StringComparer.Ordinal)
    {
        ["System.Boolean"] = "bool",
        ["System.Byte"] = "byte",
        ["System.SByte"] = "sbyte",
        ["System.Int16"] = "short",
        ["System.UInt16"] = "ushort",
        ["System.Int32"] = "int",
        ["System.UInt32"] = "uint",
        ["System.Int64"] = "long",
        ["System.UInt64"] = "ulong",
        ["System.Single"] = "float",
        ["System.Double"] = "double",
        ["System.Decimal"] = "decimal",
        ["System.String"] = "string",
        ["System.Char"] = "char",
        ["System.Object"] = "object",
    };

    public static void Gather(DataTreeDictionary root)
    {
        if (root.TryGetNode("Types") is DataTreeList || root.TryGetNode("Object") is not DataTreeDictionary)
            return;
        var workers = new List<(DataTreeDictionary Worker, string Written)>();
        foreach (var node in root.EnumerateTree())
        {
            if (node is DataTreeDictionary worker && worker.ContainsKey("Data")
                && worker.TryGetNode("Type") is DataTreeValue { Value: string written })
                workers.Add((worker, written));
        }
        if (workers.Count == 0)
            return;
        var table = new DataTreeList();
        var index = new Dictionary<string, int>(StringComparer.Ordinal);
        foreach (var (worker, written) in workers)
        {
            string name = Spelled(written);
            if (!index.TryGetValue(name, out int at))
            {
                index[name] = at = table.Count;
                table.Add(new DataTreeValue(name));
            }
            worker.Children["Type"] = new DataTreeValue(at);
        }
        root.Add("Types", table);
    }

    // Ns.Outer`1+Inner[[System.Single, lib, Version=1]] -> Ns.Outer<float>+Inner
    // a nested chain lists every argument at the end and each part takes as many as its own count
    internal static string Spelled(string written)
    {
        int open = written.IndexOf('[');
        string head = open < 0 ? written : written[..open];
        var arguments = open < 0 ? new List<string>() : Arguments(written, open);
        var spelled = new StringBuilder(written.Length);
        int next = 0;
        foreach (var part in head.Split('+'))
        {
            if (spelled.Length > 0)
                spelled.Append('+');
            int tick = part.IndexOf('`');
            if (tick < 0 || !int.TryParse(part.AsSpan(tick + 1), out int count))
            {
                spelled.Append(part);
                continue;
            }
            spelled.Append(part, 0, tick);
            if (count > 0 && next + count <= arguments.Count)
                spelled.Append('<').Append(string.Join(",", arguments.GetRange(next, count))).Append('>');
            next += count;
        }
        return spelled.ToString();
    }

    private static List<string> Arguments(string written, int open)
    {
        var arguments = new List<string>();
        int depth = 0, start = -1;
        for (int i = open; i < written.Length; i++)
        {
            if (written[i] == '[')
            {
                if (++depth == 2)
                    start = i + 1;
            }
            else if (written[i] == ']')
            {
                if (depth-- == 2 && start >= 0)
                {
                    arguments.Add(Argument(written[start..i]));
                    start = -1;
                }
            }
        }
        return arguments;
    }

    // "Ns.Name, lib, Version=1, Culture=neutral" -> "[lib]Ns.Name", a primitive by its short name
    private static string Argument(string text)
    {
        int depth = 0, cut = text.Length;
        for (int i = 0; i < text.Length; i++)
        {
            if (text[i] == '[')
                depth++;
            else if (text[i] == ']')
                depth--;
            else if (text[i] == ',' && depth == 0)
            {
                cut = i;
                break;
            }
        }
        string name = text[..cut].Trim();
        if (Primitives.TryGetValue(name, out var primitive))
            return primitive;
        string library = cut < text.Length ? text[(cut + 1)..].Split(',')[0].Trim() : string.Empty;
        string spelled = Spelled(name);
        return library.Length > 0 ? "[" + library + "]" + spelled : spelled;
    }
}
