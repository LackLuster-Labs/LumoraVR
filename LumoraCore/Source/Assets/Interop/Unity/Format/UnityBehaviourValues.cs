// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using System.IO;
using System.Text;

namespace Lumora.Core.Assets.Interop.Unity;

// saved behaviour values use a binary name-value table with object-list indices
// malformed tables do not abort import - xlinka
internal static class UnityBehaviourValues
{
    public readonly record struct ObjectIndex(int Index);

    private const int MaxDepth = 64;
    private const int MaxItems = 1 << 16;

    private sealed class Entry
    {
        public byte Code;
        public string? Name;
        public object? Value;
        public List<Entry>? Children;
    }

    // name and value pairs in the order the table holds them. a value is a bool, long, double, string, double[] of
    // lanes, ObjectIndex, a List<object?> of those, or null
    public static List<(string Name, object? Value)> Read(string? base64)
    {
        var result = new List<(string, object?)>();
        if (string.IsNullOrWhiteSpace(base64))
            return result;
        byte[] bytes;
        try
        {
            bytes = Convert.FromBase64String(base64.Trim());
        }
        catch (FormatException)
        {
            return result;
        }
        try
        {
            using var reader = new BinaryReader(new MemoryStream(bytes, writable: false), Encoding.Unicode);
            var types = new Dictionary<int, string>();
            var root = ReadEntry(reader, types, 0);
            if (root != null)
                Collect(root, result);
        }
        catch (Exception ex) when (ex is EndOfStreamException or InvalidDataException or IOException or ArgumentException or OverflowException)
        {
            // a table cut short gives what read before the cut
        }
        return result;
    }

    // a node holding a SymbolName text and a Value is one entry, wherever it sits
    private static void Collect(Entry node, List<(string, object?)> into)
    {
        if (node.Children == null)
            return;
        var flat = Flatten(node.Children);
        string? name = null;
        Entry? value = null;
        foreach (var child in flat)
        {
            if (child.Name == "SymbolName" && child.Value is string text)
                name = text;
            else if (child.Name == "Value")
                value = child;
        }
        if (name != null && value != null)
        {
            into.Add((name, ValueOf(value)));
            return;
        }
        foreach (var child in flat)
            Collect(child, into);
    }

    // an array's items sit in the node's own list
    private static List<Entry> Flatten(List<Entry> children)
    {
        var flat = new List<Entry>();
        foreach (var child in children)
        {
            if (child.Code == 0x06 && child.Children != null)
                flat.AddRange(child.Children);
            else
                flat.Add(child);
        }
        return flat;
    }

    private static object? ValueOf(Entry entry)
    {
        if (entry.Children == null)
            return entry.Value;
        var items = Flatten(entry.Children);
        // a struct of numbers is its lanes, a vector or a colour
        if (entry.Code is 0x03 or 0x04 && items.Count is >= 2 and <= 4 && items.TrueForAll(i => i.Value is double))
            return items.ConvertAll(i => (double)i.Value!).ToArray();
        var list = new List<object?>();
        foreach (var item in items)
        {
            if (item.Name == null)
                list.Add(ValueOf(item));
        }
        return list;
    }

    private static Entry? ReadEntry(BinaryReader reader, Dictionary<int, string> types, int depth)
    {
        if (depth > MaxDepth)
            throw new InvalidDataException("the table nests too deep");
        if (reader.BaseStream.Position >= reader.BaseStream.Length)
            return null;
        byte code = reader.ReadByte();
        var entry = new Entry { Code = code };
        bool named = code is 0x01 or 0x03 or 0x09 or 0x0B or 0x0D or 0x32 || code is >= 0x0F and <= 0x2D && (code - 0x0F) % 2 == 0;
        if (named)
            entry.Name = ReadText(reader);
        switch (code)
        {
            case 0x01:
            case 0x02:
                ReadType(reader, types);
                reader.ReadInt32();
                entry.Children = ReadUntil(reader, types, depth, 0x05);
                return entry;
            case 0x03:
            case 0x04:
                ReadType(reader, types);
                entry.Children = ReadUntil(reader, types, depth, 0x05);
                // a struct's own number lanes come back as an array entry so its items read alike
                entry.Children = new List<Entry> { new() { Code = 0x06, Children = entry.Children } };
                return entry;
            case 0x05:
            case 0x07:
            case 0x31:
                return entry;
            case 0x06:
                reader.ReadInt64();
                entry.Children = ReadUntil(reader, types, depth, 0x07);
                return entry;
            case 0x08:
                {
                    int count = reader.ReadInt32(), size = reader.ReadInt32();
                    if (count < 0 || size < 0 || (long)count * size > reader.BaseStream.Length)
                        throw new InvalidDataException("a primitive array runs past the table");
                    reader.ReadBytes(count * size);
                    return entry;
                }
            case 0x09:
            case 0x0A:
                reader.ReadInt32();
                return entry;
            case 0x0B:
            case 0x0C:
                entry.Value = new ObjectIndex(reader.ReadInt32());
                return entry;
            case 0x0D:
            case 0x0E:
                reader.ReadBytes(16);
                return entry;
            case 0x32:
            case 0x33:
                ReadText(reader);
                return entry;
            case 0x2D:
            case 0x2E:
                return entry;
            case 0x2F:
            case 0x30:
                // a stray type entry where a value goes
                reader.BaseStream.Position--;
                ReadType(reader, types);
                return entry;
        }
        if (code is < 0x0F or > 0x2C)
            throw new InvalidDataException($"entry {code} is not one the table writes");
        switch ((code - 0x0F) / 2)
        {
            case 0: entry.Value = (double)reader.ReadSByte(); break;
            case 1: entry.Value = (double)reader.ReadByte(); break;
            case 2: entry.Value = (double)reader.ReadInt16(); break;
            case 3: entry.Value = (double)reader.ReadUInt16(); break;
            case 4: entry.Value = (double)reader.ReadInt32(); break;
            case 5: entry.Value = (double)reader.ReadUInt32(); break;
            case 6: entry.Value = (double)reader.ReadInt64(); break;
            case 7: entry.Value = (double)reader.ReadUInt64(); break;
            case 8: entry.Value = (double)reader.ReadSingle(); break;
            case 9: entry.Value = reader.ReadDouble(); break;
            case 10: reader.ReadBytes(16); break;
            case 11: entry.Value = ((char)reader.ReadUInt16()).ToString(); break;
            case 12: entry.Value = ReadText(reader); break;
            case 13: reader.ReadBytes(16); break;
            case 14: entry.Value = reader.ReadByte() != 0; break;
        }
        return entry;
    }

    private static List<Entry> ReadUntil(BinaryReader reader, Dictionary<int, string> types, int depth, byte end)
    {
        var children = new List<Entry>();
        while (children.Count < MaxItems)
        {
            var child = ReadEntry(reader, types, depth + 1);
            if (child == null || child.Code == end || child.Code == 0x31)
                return children;
            children.Add(child);
        }
        throw new InvalidDataException("the table holds more than it should");
    }

    private static void ReadType(BinaryReader reader, Dictionary<int, string> types)
    {
        byte code = reader.ReadByte();
        switch (code)
        {
            case 0x2F:
                {
                    int id = reader.ReadInt32();
                    types[id] = ReadText(reader);
                    return;
                }
            case 0x30:
                reader.ReadInt32();
                return;
            case 0x2E:
                return;
        }
        throw new InvalidDataException($"a type entry {code} is not one the table writes");
    }

    // one byte saying narrow or wide, then the length in characters
    private static string ReadText(BinaryReader reader)
    {
        byte wide = reader.ReadByte();
        int length = reader.ReadInt32();
        if (length < 0 || length > reader.BaseStream.Length)
            throw new InvalidDataException("a text runs past the table");
        if (wide == 0)
        {
            var narrow = reader.ReadBytes(length);
            return Encoding.Latin1.GetString(narrow);
        }
        var bytes = reader.ReadBytes(length * 2);
        return Encoding.Unicode.GetString(bytes);
    }
}
