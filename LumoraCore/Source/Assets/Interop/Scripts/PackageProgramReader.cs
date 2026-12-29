// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Text;

namespace Lumora.Core.Assets.Interop.Scripts;

// input is a hex-encoded compressed entry tree
// stored type names must never instantiate runtime objects - xlinka
public static class PackageProgramReader
{
    private const string InstructionSet = "UDON";
    private const int MaxDepth = 96;
    private const int MaxItems = 1 << 22;
    private const int MaxBytes = 64 << 20;

    private sealed class Entry
    {
        public byte Code;
        public string? Name;
        public string? Type;
        public int Id = -1;
        public int Reference = -1;
        public object? Value;
        public List<Entry>? Children;
        public byte[]? Bytes;
        public int Size;

        public bool IsNode => Code is 0x01 or 0x02 or 0x03 or 0x04;
    }

    // the program in an asset's text, or null when the asset holds none or it does not read
    public static PackageProgram? FromAsset(string text, out string? problem)
    {
        problem = null;
        byte[]? raw = null;
        try
        {
            if (Field(text, "serializedProgramCompressedBytes") is { Length: > 0 } hex)
                raw = Unzip(FromHex(hex));
            else if (Field(text, "serializedProgramBytesString") is { Length: > 0 } base64)
                raw = Convert.FromBase64String(base64);
        }
        catch (Exception ex) when (ex is FormatException or InvalidDataException or IOException)
        {
            problem = "the program bytes do not unpack: " + ex.Message;
            return null;
        }
        if (raw == null)
        {
            problem = "the asset holds no program";
            return null;
        }
        return FromBytes(raw, out problem);
    }

    public static PackageProgram? FromBytes(byte[] raw, out string? problem)
    {
        problem = null;
        try
        {
            var reader = new Reader(raw);
            var root = reader.Read(0);
            if (root == null || !root.IsNode)
            {
                problem = "the program has no root";
                return null;
            }
            return Build(reader, root, out problem);
        }
        catch (Exception ex) when (ex is EndOfStreamException or InvalidDataException or IOException or ArgumentException or OverflowException or IndexOutOfRangeException)
        {
            problem = "the program does not read: " + ex.Message;
            return null;
        }
    }

    // ---------------------------------------------------------------- the asset text

    // a top level field of the asset's one document, its value on the key's line and any lines carried on below it
    private static string? Field(string text, string key)
    {
        var marker = key + ":";
        int at = 0;
        while ((at = text.IndexOf(marker, at, StringComparison.Ordinal)) >= 0)
        {
            int lineStart = text.LastIndexOf('\n', System.Math.Max(0, at - 1)) + 1;
            if (text.AsSpan(lineStart, at - lineStart).IsWhiteSpace())
            {
                int end = text.IndexOf('\n', at);
                if (end < 0)
                    end = text.Length;
                var value = new StringBuilder(text.AsSpan(at + marker.Length, end - at - marker.Length).Trim().ToString());
                int indent = at - lineStart;
                // a long scalar the writer folded goes on, further in, on the lines after
                while (end < text.Length)
                {
                    int next = text.IndexOf('\n', end + 1);
                    if (next < 0)
                        next = text.Length;
                    var line = text.AsSpan(end + 1, next - end - 1);
                    int spaces = 0;
                    while (spaces < line.Length && line[spaces] == ' ')
                        spaces++;
                    var rest = line[spaces..].TrimEnd('\r');
                    if (spaces <= indent || rest.Length == 0 || rest.IndexOf(':') >= 0)
                        break;
                    value.Append(rest.Trim().ToString());
                    end = next;
                }
                return value.ToString();
            }
            at += marker.Length;
        }
        return null;
    }

    private static byte[] FromHex(string hex)
    {
        if (hex.Length % 2 != 0 || hex.Length / 2 > MaxBytes)
            throw new FormatException("the hex is cut short");
        var bytes = new byte[hex.Length / 2];
        for (int i = 0; i < bytes.Length; i++)
            bytes[i] = byte.Parse(hex.AsSpan(i * 2, 2), NumberStyles.HexNumber, CultureInfo.InvariantCulture);
        return bytes;
    }

    private static byte[] Unzip(byte[] packed)
    {
        using var input = new GZipStream(new MemoryStream(packed, writable: false), CompressionMode.Decompress);
        using var output = new MemoryStream();
        var buffer = new byte[81920];
        int read;
        while ((read = input.Read(buffer, 0, buffer.Length)) > 0)
        {
            output.Write(buffer, 0, read);
            if (output.Length > MaxBytes)
                throw new InvalidDataException("the program unpacks larger than any program should");
        }
        return output.ToArray();
    }

    // ---------------------------------------------------------------- the entry tree

    private sealed class Reader
    {
        private readonly BinaryReader _reader;
        private readonly long _length;
        private readonly Dictionary<int, string> _types = new();
        public readonly Dictionary<int, Entry> Nodes = new();
        private int _items;

        public Reader(byte[] bytes)
        {
            _reader = new BinaryReader(new MemoryStream(bytes, writable: false), Encoding.Unicode);
            _length = bytes.Length;
        }

        public Entry? Read(int depth)
        {
            if (depth > MaxDepth)
                throw new InvalidDataException("the program nests too deep");
            if (_reader.BaseStream.Position >= _length)
                return null;
            if (++_items > MaxItems)
                throw new InvalidDataException("the program holds more than it should");
            byte code = _reader.ReadByte();
            var entry = new Entry { Code = code };
            bool named = code is 0x01 or 0x03 or 0x09 or 0x0B or 0x0D or 0x32 || code is >= 0x0F and <= 0x2D && (code - 0x0F) % 2 == 0;
            if (named)
                entry.Name = Text();
            switch (code)
            {
                case 0x01:
                case 0x02:
                    entry.Type = TypeEntry();
                    entry.Id = _reader.ReadInt32();
                    Nodes[entry.Id] = entry;
                    entry.Children = Until(depth, 0x05);
                    return entry;
                case 0x03:
                case 0x04:
                    entry.Type = TypeEntry();
                    entry.Children = Until(depth, 0x05);
                    return entry;
                case 0x05:
                case 0x07:
                case 0x31:
                    return entry;
                case 0x06:
                    _reader.ReadInt64();
                    entry.Children = Until(depth, 0x07);
                    return entry;
                case 0x08:
                    {
                        int count = _reader.ReadInt32(), size = _reader.ReadInt32();
                        if (count < 0 || size < 0 || (long)count * size > _length)
                            throw new InvalidDataException("a primitive array runs past the program");
                        entry.Bytes = _reader.ReadBytes(count * size);
                        entry.Size = size;
                        return entry;
                    }
                case 0x09:
                case 0x0A:
                    entry.Reference = _reader.ReadInt32();
                    return entry;
                case 0x0B:
                case 0x0C:
                    entry.Value = _reader.ReadInt32();
                    return entry;
                case 0x0D:
                case 0x0E:
                    _reader.ReadBytes(16);
                    return entry;
                case 0x32:
                case 0x33:
                    entry.Value = Text();
                    return entry;
                case 0x2D:
                case 0x2E:
                    return entry;
                case 0x2F:
                case 0x30:
                    _reader.BaseStream.Position--;
                    entry.Type = TypeEntry();
                    return entry;
            }
            if (code is < 0x0F or > 0x2C)
                throw new InvalidDataException($"entry {code} is not one a program writes");
            entry.Value = ((code - 0x0F) / 2) switch
            {
                0 => (long)_reader.ReadSByte(),
                1 => (long)_reader.ReadByte(),
                2 => (long)_reader.ReadInt16(),
                3 => (long)_reader.ReadUInt16(),
                4 => (long)_reader.ReadInt32(),
                5 => (long)_reader.ReadUInt32(),
                6 => _reader.ReadInt64(),
                7 => unchecked((long)_reader.ReadUInt64()),
                8 => _reader.ReadSingle(),
                9 => _reader.ReadDouble(),
                10 => Skip(16),
                11 => ((char)_reader.ReadUInt16()).ToString(),
                12 => Text(),
                13 => Skip(16),
                _ => _reader.ReadByte() != 0,
            };
            return entry;
        }

        private object? Skip(int bytes)
        {
            _reader.ReadBytes(bytes);
            return null;
        }

        private List<Entry> Until(int depth, byte end)
        {
            var children = new List<Entry>();
            while (true)
            {
                var child = Read(depth + 1);
                if (child == null || child.Code == end || child.Code == 0x31)
                    return children;
                children.Add(child);
            }
        }

        private string? TypeEntry()
        {
            byte code = _reader.ReadByte();
            switch (code)
            {
                case 0x2F:
                    {
                        int id = _reader.ReadInt32();
                        var name = Text();
                        _types[id] = name;
                        return name;
                    }
                case 0x30:
                    return _types.GetValueOrDefault(_reader.ReadInt32());
                case 0x2E:
                    return null;
            }
            throw new InvalidDataException($"a type entry {code} is not one a program writes");
        }

        private string Text()
        {
            byte wide = _reader.ReadByte();
            int length = _reader.ReadInt32();
            if (length < 0 || length > _length)
                throw new InvalidDataException("a text runs past the program");
            return wide == 0 ? Encoding.Latin1.GetString(_reader.ReadBytes(length)) : Encoding.Unicode.GetString(_reader.ReadBytes(length * 2));
        }
    }

    // ---------------------------------------------------------------- the program out of the tree

    private static PackageProgram? Build(Reader reader, Entry root, out string? problem)
    {
        problem = null;
        var top = Members(reader, root);
        if (top.GetValueOrDefault("InstructionSetIdentifier")?.Value is not string set || set != InstructionSet)
        {
            problem = "the program is for another instruction set";
            return null;
        }
        if (top.GetValueOrDefault("InstructionSetVersion")?.Value is long version && version > 1)
        {
            problem = "the program is for a newer version of its instruction set";
            return null;
        }
        var codeNode = Resolve(reader, top.GetValueOrDefault("ByteCode"));
        byte[]? code = null;
        if (codeNode?.Children != null)
        {
            foreach (var child in codeNode.Children)
            {
                if (child.Code == 0x08)
                    code = child.Bytes;
            }
        }
        if (code == null)
        {
            problem = "the program has no code";
            return null;
        }
        var heapMembers = Members(reader, Resolve(reader, top.GetValueOrDefault("Heap")));
        var program = new PackageProgram
        {
            Code = code,
            HeapCapacity = heapMembers.GetValueOrDefault("HeapCapacity")?.Value is long capacity ? (uint)capacity : 0,
            UpdateOrder = top.GetValueOrDefault("UpdateOrder")?.Value is long order ? (int)order : 0,
        };
        foreach (var item in Items(reader, Resolve(reader, heapMembers.GetValueOrDefault("HeapDump"))))
        {
            var parts = Members(reader, item);
            if (parts.GetValueOrDefault("Item1")?.Value is not long address)
                continue;
            var type = TypeOf(reader, parts.GetValueOrDefault("Item3")) ?? string.Empty;
            var box = Members(reader, Resolve(reader, parts.GetValueOrDefault("Item2")));
            var value = ValueOf(reader, box.GetValueOrDefault("Value"), type, 0);
            program.Heap[(uint)address] = new PackageProgramSlot { Address = (uint)address, Type = type, Value = value };
        }
        var entries = Members(reader, Resolve(reader, top.GetValueOrDefault("EntryPoints")));
        foreach (var (name, _, address) in Symbols(reader, entries))
            program.Entries.Add((name, address));
        foreach (var name in Exported(reader, entries))
            program.ExportedEntries.Add(name);
        var symbols = Members(reader, Resolve(reader, top.GetValueOrDefault("SymbolTable")));
        foreach (var (name, type, address) in Symbols(reader, symbols))
        {
            if (!program.Heap.TryGetValue(address, out var slot))
                program.Heap[address] = slot = new PackageProgramSlot { Address = address, Type = type ?? string.Empty };
            slot.Name = name;
            if (type != null)
                slot.Type = type;
            program.ByName.TryAdd(name, slot);
        }
        foreach (var name in Exported(reader, symbols))
        {
            if (program.ByName.TryGetValue(name, out var slot))
                slot.Exported = true;
        }
        var sync = Members(reader, Resolve(reader, top.GetValueOrDefault("SyncMetadataTable")));
        foreach (var item in Items(reader, Resolve(reader, sync.GetValueOrDefault("SyncMetadata"))))
        {
            var meta = Members(reader, Resolve(reader, item));
            if (meta.GetValueOrDefault("Name")?.Value is not string name || !program.ByName.TryGetValue(name, out var slot))
                continue;
            int interpolation = 0;
            foreach (var property in Items(reader, Resolve(reader, meta.GetValueOrDefault("Properties"))))
            {
                if (Members(reader, Resolve(reader, property)).GetValueOrDefault("InterpolationAlgorithm")?.Value is long how)
                    interpolation = (int)how;
            }
            slot.Sync = interpolation;
        }
        return program;
    }

    private static IEnumerable<(string Name, string? Type, uint Address)> Symbols(Reader reader, Dictionary<string, Entry> table)
    {
        foreach (var item in Items(reader, Resolve(reader, table.GetValueOrDefault("Symbols"))))
        {
            var symbol = Members(reader, Resolve(reader, item));
            if (symbol.GetValueOrDefault("Name")?.Value is not string name || symbol.GetValueOrDefault("Address")?.Value is not long address)
                continue;
            yield return (name, TypeOf(reader, symbol.GetValueOrDefault("Type")), (uint)address);
        }
    }

    private static IEnumerable<string> Exported(Reader reader, Dictionary<string, Entry> table)
    {
        foreach (var item in Items(reader, Resolve(reader, table.GetValueOrDefault("ExportedSymbols"))))
        {
            if (item.Value is string name)
                yield return name;
        }
    }

    private static Entry? Resolve(Reader reader, Entry? entry)
    {
        int guard = 0;
        while (entry != null && entry.Code is 0x09 or 0x0A && guard++ < 16)
            entry = reader.Nodes.GetValueOrDefault(entry.Reference);
        return entry;
    }

    // a node's members by name: its own named children, and the pairs of a serialised object, which sit in one
    // array of a type text and the value it is for
    private static Dictionary<string, Entry> Members(Reader reader, Entry? node)
    {
        var members = new Dictionary<string, Entry>(StringComparer.Ordinal);
        node = Resolve(reader, node);
        if (node?.Children == null)
            return members;
        foreach (var child in node.Children)
        {
            if (child.Code == 0x06 && child.Children != null)
            {
                foreach (var pair in child.Children)
                {
                    if (pair.Name != null && !(pair.Name == "type" && pair.Code == 0x27))
                        members[pair.Name] = pair;
                }
            }
            else if (child.Name != null)
            {
                members[child.Name] = child;
            }
        }
        return members;
    }

    // a list or array node's items
    private static IEnumerable<Entry> Items(Reader reader, Entry? node)
    {
        node = Resolve(reader, node);
        if (node?.Children == null)
            yield break;
        foreach (var child in node.Children)
        {
            if (child.Code != 0x06 || child.Children == null)
                continue;
            foreach (var item in child.Children)
                yield return item;
        }
    }

    private static string? TypeOf(Reader reader, Entry? entry)
    {
        var node = Resolve(reader, entry);
        if (node?.Children == null)
            return null;
        foreach (var child in node.Children)
        {
            if (child.Value is string name && child.Name == null)
                return TypeName(name);
        }
        return null;
    }

    // a type's name without its assembly, generic arguments or anything after them: System.Int32[], System.String
    public static string TypeName(string qualified)
    {
        var text = new StringBuilder();
        int depth = 0;
        for (int i = 0; i < qualified.Length; i++)
        {
            char c = qualified[i];
            if (c == '[' && i + 1 < qualified.Length && qualified[i + 1] == '[' || depth > 0 && c == '[')
            {
                depth++;
                continue;
            }
            if (depth > 0)
            {
                if (c == ']')
                    depth--;
                continue;
            }
            if (c == ',')
                break;
            text.Append(c);
        }
        return text.ToString().Trim();
    }

    // ---------------------------------------------------------------- values

    private static PackageProgramValue ValueOf(Reader reader, Entry? entry, string declared, int depth)
    {
        if (entry == null || depth > 24)
            return PackageProgramValue.Unknown;
        if (entry.Code is 0x09 or 0x0A)
            entry = Resolve(reader, entry);
        if (entry == null)
            return PackageProgramValue.Unknown;
        switch (entry.Value)
        {
            case bool flag:
                return new PackageProgramValue { Kind = PackageProgramValueKind.Bool, Bool = flag };
            case long whole:
                return new PackageProgramValue { Kind = PackageProgramValueKind.Integer, Integer = whole };
            case float single:
                return new PackageProgramValue { Kind = PackageProgramValueKind.Float, Number = single };
            case double wide:
                return new PackageProgramValue { Kind = PackageProgramValueKind.Double, Number = wide };
            case string text when !entry.IsNode && entry.Code is 0x27 or 0x28 or 0x25 or 0x26:
                return new PackageProgramValue { Kind = PackageProgramValueKind.String, Text = text };
        }
        if (entry.Code is 0x2D or 0x2E)
            return PackageProgramValue.Null;
        if (!entry.IsNode)
            return PackageProgramValue.Unknown;
        var type = entry.Type != null ? TypeName(entry.Type) : declared;
        if (type is "System.RuntimeType" or "System.MonoType")
            return new PackageProgramValue { Kind = PackageProgramValueKind.Type, Text = TypeOf(reader, entry) };
        if (type == "VRC.Udon.Common.UdonGameObjectComponentHeapReference")
        {
            string? of = null;
            foreach (var child in entry.Children!)
                of ??= TypeOf(reader, child);
            return new PackageProgramValue { Kind = PackageProgramValueKind.Self, Text = of };
        }
        if (type.StartsWith("System.Runtime.CompilerServices.StrongBox`1", StringComparison.Ordinal))
            return ValueOf(reader, Members(reader, entry).GetValueOrDefault("Value"), declared, depth + 1);
        if (type.EndsWith("[]", StringComparison.Ordinal) || type.StartsWith("System.Collections.Generic.List`1", StringComparison.Ordinal))
        {
            var array = new PackageProgramValue { Kind = PackageProgramValueKind.Array, Text = type };
            var element = type.EndsWith("[]", StringComparison.Ordinal) ? type[..^2] : string.Empty;
            foreach (var child in entry.Children!)
            {
                if (child.Code == 0x08 && child.Bytes != null)
                    Primitives(child, element, array.Items);
                else if (child.Code == 0x06 && child.Children != null)
                {
                    foreach (var item in child.Children)
                        array.Items.Add(ValueOf(reader, item, element, depth + 1));
                }
            }
            return array;
        }
        var unnamed = new List<Entry>();
        var members = new Dictionary<string, Entry>(StringComparer.Ordinal);
        foreach (var child in entry.Children!)
        {
            if (child.Name == null && child.Code != 0x06)
                unnamed.Add(child);
            else if (child.Name != null)
                members[child.Name] = child;
        }
        // a vector, rotation or colour is its lanes, unnamed, in order
        if (members.Count == 0 && unnamed.Count is >= 2 and <= 4 && unnamed.TrueForAll(u => u.Value is float or double or long))
        {
            var lanes = new double[unnamed.Count];
            for (int i = 0; i < lanes.Length; i++)
                lanes[i] = unnamed[i].Value switch { float f => f, double d => d, long l => l, _ => 0 };
            return new PackageProgramValue { Kind = PackageProgramValueKind.Lanes, Text = type, Lanes = lanes };
        }
        var made = new PackageProgramValue { Kind = PackageProgramValueKind.Struct, Text = type };
        foreach (var (name, member) in Members(reader, entry))
            made.Members[name] = ValueOf(reader, member, string.Empty, depth + 1);
        foreach (var item in unnamed)
            made.Items.Add(ValueOf(reader, item, string.Empty, depth + 1));
        return made;
    }

    private static void Primitives(Entry array, string element, List<PackageProgramValue> into)
    {
        var bytes = array.Bytes!;
        int size = System.Math.Max(1, array.Size);
        for (int at = 0; at + size <= bytes.Length; at += size)
        {
            var span = bytes.AsSpan(at, size);
            PackageProgramValue value = element switch
            {
                "System.Boolean" => new PackageProgramValue { Kind = PackageProgramValueKind.Bool, Bool = span[0] != 0 },
                "System.Single" => new PackageProgramValue { Kind = PackageProgramValueKind.Float, Number = BitConverter.ToSingle(span) },
                "System.Double" => new PackageProgramValue { Kind = PackageProgramValueKind.Double, Number = BitConverter.ToDouble(span) },
                "System.Char" => new PackageProgramValue { Kind = PackageProgramValueKind.String, Text = ((char)BitConverter.ToUInt16(span)).ToString() },
                "System.SByte" => Whole((sbyte)span[0]),
                "System.Int16" => Whole(BitConverter.ToInt16(span)),
                "System.UInt16" => Whole(BitConverter.ToUInt16(span)),
                "System.UInt32" => Whole(BitConverter.ToUInt32(span)),
                "System.Int64" => Whole(BitConverter.ToInt64(span)),
                "System.UInt64" => Whole(unchecked((long)BitConverter.ToUInt64(span))),
                "System.Int32" => Whole(BitConverter.ToInt32(span)),
                _ => size switch
                {
                    1 => Whole(span[0]),
                    2 => Whole(BitConverter.ToInt16(span)),
                    4 => Whole(BitConverter.ToInt32(span)),
                    8 => Whole(BitConverter.ToInt64(span)),
                    _ => PackageProgramValue.Unknown,
                },
            };
            into.Add(value);
        }
    }

    private static PackageProgramValue Whole(long value) => new() { Kind = PackageProgramValueKind.Integer, Integer = value };
}
