// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;

namespace Lumora.Core.Assets.Interop.Unity;

// retain numeric arrays as slices of the input bytes and decode them on demand - xlinka
internal sealed class UnityBlob : UnityNode
{
    public readonly byte[] Data;
    public readonly int Offset;
    public readonly int Count;
    public readonly int ElementSize;
    // read as the text form writes whole number lists, one hex run of the stored bytes
    private readonly bool _hex;
    private string? _text;

    public UnityBlob(byte[] data, int offset, int count, int elementSize, bool hex = false)
    {
        Data = data;
        Offset = offset;
        Count = count;
        ElementSize = elementSize;
        _hex = hex;
    }

    public ReadOnlySpan<byte> Bytes => Data.AsSpan(Offset, Count * ElementSize);

    public override string? Text => _hex ? _text ??= Convert.ToHexStringLower(Bytes) : null;
}

// untrusted file, every length checked against bytes left, depth-limited walk, list counts bounded by bytes left -xlinka
internal sealed class UnitySerializedFile
{
    private readonly record struct LayoutNode(string Type, string Name, int Level, int ByteSize, bool IsArray, bool Align);

    private sealed class TypeEntry
    {
        public int ClassId;
        public LayoutNode[] Nodes = Array.Empty<LayoutNode>();
        // end of each node's children, to step over the subtree
        public int[] Next = Array.Empty<int>();
    }

    public readonly record struct Entry(long PathId, int ClassId, long Start, uint Size, int TypeIndex);

    public const int MaxBytes = 1024 * 1024 * 1024;
    private const int MaxDepth = 32;

    private readonly byte[] _data;
    private bool _little;
    private readonly List<TypeEntry> _types = new();
    public readonly List<Entry> Objects = new();
    // lowercase GUIDs, a reference's file index 1 is the first entry
    public readonly List<string> Externals = new();
    // the pointer type each external carries, 2 a saved asset file and 3 a file an importer reads, as the text form writes it
    public readonly List<int> ExternalTypes = new();

    private UnitySerializedFile(byte[] data) => _data = data;

    public static bool LooksBinary(string? path)
    {
        if (path == null || !File.Exists(path))
            return false;
        using var stream = File.OpenRead(path);
        Span<byte> head = stackalloc byte[5];
        return stream.Read(head) == 5 && !(head[0] == (byte)'%' && head[1] == (byte)'Y');
    }

    public static UnitySerializedFile? Read(string path)
    {
        var info = new FileInfo(path);
        if (!info.Exists || info.Length < 40 || info.Length > MaxBytes)
            return null;
        var file = new UnitySerializedFile(File.ReadAllBytes(path));
        try
        {
            return file.ReadHeader() ? file : null;
        }
        catch (Exception ex) when (ex is IndexOutOfRangeException or ArgumentOutOfRangeException or ArgumentException or InvalidDataException or OverflowException)
        {
            return null;
        }
    }

    // the type and object tables without the object data, enough to index a big file
    public static UnitySerializedFile? ReadTable(string path)
    {
        var info = new FileInfo(path);
        if (!info.Exists || info.Length < 48 || info.Length > MaxBytes)
            return null;
        try
        {
            using var stream = File.OpenRead(path);
            Span<byte> head = stackalloc byte[48];
            stream.ReadExactly(head);
            uint version = BinaryPrimitives.ReadUInt32BigEndian(head[8..]);
            long dataOffset = version >= 22 ? BinaryPrimitives.ReadInt64BigEndian(head[32..]) : BinaryPrimitives.ReadUInt32BigEndian(head[12..]);
            if (version < 19 || version > 30 || dataOffset < 48 || dataOffset > info.Length || dataOffset > 256 * 1024 * 1024)
                return null;
            var bytes = new byte[dataOffset];
            stream.Position = 0;
            stream.ReadExactly(bytes);
            var file = new UnitySerializedFile(bytes);
            return file.ReadHeader() ? file : null;
        }
        catch (Exception ex) when (ex is IOException or IndexOutOfRangeException or ArgumentOutOfRangeException or ArgumentException or InvalidDataException or OverflowException)
        {
            return null;
        }
    }

    public IEnumerable<Entry> OfClass(int classId)
    {
        foreach (var entry in Objects)
            if (entry.ClassId == classId)
                yield return entry;
    }

    public Entry? Find(long pathId)
    {
        foreach (var entry in Objects)
            if (entry.PathId == pathId)
                return entry;
        return null;
    }

    public string? ExternalGuid(int fileIndex) => fileIndex >= 1 && fileIndex <= Externals.Count ? Externals[fileIndex - 1] : null;

    // ---- the header and object table ----

    private bool ReadHeader()
    {
        var c = new Cursor(_data, 0, false);
        c.Skip(8);
        uint version = c.U32();
        long dataOffset = c.U32();
        if (version < 19 || version > 30)
            return false;
        _little = c.U8() == 0;
        c.Skip(3);
        if (version >= 22)
        {
            c.U32();
            c.I64();
            dataOffset = c.I64();
            c.I64();
        }
        c.Little = _little;
        c.Text();
        c.U32();
        bool layout = c.U8() != 0;
        if (!layout)
            return false;
        int typeCount = c.I32();
        if (typeCount < 0 || typeCount > 65536)
            return false;
        for (int i = 0; i < typeCount; i++)
            _types.Add(ReadType(ref c, version));

        int objectCount = c.I32();
        if (objectCount < 0 || objectCount > 16_000_000)
            return false;
        for (int i = 0; i < objectCount; i++)
        {
            c.Align(4);
            long pathId = c.I64();
            long start = version >= 22 ? c.I64() : c.U32();
            uint size = c.U32();
            int type = c.I32();
            if (type < 0 || type >= _types.Count)
                continue;
            Objects.Add(new Entry(pathId, _types[type].ClassId, start + dataOffset, size, type));
        }

        int scripts = c.I32();
        for (int i = 0; i < scripts; i++)
        {
            c.I32();
            c.Align(4);
            c.I64();
        }
        int externals = c.I32();
        if (externals < 0 || externals > 1_000_000)
            return false;
        for (int i = 0; i < externals; i++)
        {
            c.Text();
            var guid = c.Span(16);
            int type = c.I32();
            c.Text();
            Externals.Add(GuidText(guid));
            ExternalTypes.Add(type);
        }
        return true;
    }

    // 16 stored bytes, two hex digits per byte, low digit first
    private static string GuidText(ReadOnlySpan<byte> bytes)
    {
        const string hex = "0123456789abcdef";
        var sb = new StringBuilder(32);
        foreach (byte b in bytes)
        {
            sb.Append(hex[b & 15]);
            sb.Append(hex[b >> 4]);
        }
        return sb.ToString();
    }

    private static TypeEntry ReadType(ref Cursor c, uint version)
    {
        var entry = new TypeEntry { ClassId = c.I32() };
        c.U8();
        short script = c.I16();
        if (entry.ClassId == 114 || script >= 0)
            c.Skip(16);
        c.Skip(16);

        int nodes = c.I32();
        int strings = c.I32();
        if (nodes < 0 || nodes > 1_000_000 || strings < 0 || strings > 64 * 1024 * 1024)
            throw new InvalidDataException("A field layout is larger than any real one.");
        int nodeSize = version >= 19 ? 32 : 24;
        var raw = c.Span(nodes * nodeSize);
        var table = c.Span(strings);
        var list = new LayoutNode[nodes];
        for (int i = 0; i < nodes; i++)
        {
            var n = raw.Slice(i * nodeSize, nodeSize);
            bool little = c.Little;
            int level = n[2];
            int flags = n[3];
            uint typeOffset = little ? BinaryPrimitives.ReadUInt32LittleEndian(n[4..]) : BinaryPrimitives.ReadUInt32BigEndian(n[4..]);
            uint nameOffset = little ? BinaryPrimitives.ReadUInt32LittleEndian(n[8..]) : BinaryPrimitives.ReadUInt32BigEndian(n[8..]);
            int byteSize = little ? BinaryPrimitives.ReadInt32LittleEndian(n[12..]) : BinaryPrimitives.ReadInt32BigEndian(n[12..]);
            int meta = little ? BinaryPrimitives.ReadInt32LittleEndian(n[20..]) : BinaryPrimitives.ReadInt32BigEndian(n[20..]);
            list[i] = new LayoutNode(StringAt(table, typeOffset), StringAt(table, nameOffset), level, byteSize, (flags & 1) != 0, (meta & 0x4000) != 0);
        }
        entry.Nodes = list;
        entry.Next = new int[nodes];
        for (int i = nodes - 1; i >= 0; i--)
        {
            int j = i + 1;
            while (j < nodes && list[j].Level > list[i].Level)
                j = entry.Next[j];
            entry.Next[i] = j;
        }
        if (version >= 21)
        {
            int dependencies = c.I32();
            if (dependencies < 0 || dependencies > 1_000_000)
                throw new InvalidDataException("A field layout is larger than any real one.");
            c.Skip(dependencies * 4);
        }
        return entry;
    }

    private static string StringAt(ReadOnlySpan<byte> table, uint offset)
    {
        if ((offset & 0x80000000u) != 0)
            return CommonStrings.TryGetValue((int)(offset & 0x7fffffff), out var known) ? known : "common" + (offset & 0x7fffffff);
        int at = (int)offset;
        if (at >= table.Length)
            return "";
        int end = table[at..].IndexOf((byte)0);
        return Encoding.UTF8.GetString(end < 0 ? table[at..] : table.Slice(at, end));
    }

    // fixed string table that layout names can point into, keyed by byte offset
    private static readonly Dictionary<int, string> CommonStrings = BuildCommonStrings();

    private static Dictionary<int, string> BuildCommonStrings()
    {
        var names = new[]
        {
            "AABB", "AnimationClip", "AnimationCurve", "AnimationState", "Array", "Base", "BitField", "bitset", "bool", "char", "ColorRGBA",
            "Component", "data", "deque", "double", "dynamic_array", "FastPropertyName", "first", "float", "Font", "GameObject", "Generic Mono",
            "GradientNEW", "GUID", "GUIStyle", "int", "list", "long long", "map", "Matrix4x4f", "MdFour", "MonoBehaviour", "MonoScript",
            "m_ByteSize", "m_Curve", "m_EditorClassIdentifier", "m_EditorHideFlags", "m_Enabled", "m_ExtensionPtr", "m_GameObject", "m_Index",
            "m_IsArray", "m_IsStatic", "m_MetaFlag", "m_Name", "m_ObjectHideFlags", "m_PrefabInternal", "m_PrefabParentObject", "m_Script",
            "m_StaticEditorFlags", "m_Type", "m_Version", "Object", "pair", "PPtr<Component>", "PPtr<GameObject>", "PPtr<Material>",
            "PPtr<MonoBehaviour>", "PPtr<MonoScript>", "PPtr<Object>", "PPtr<Prefab>", "PPtr<Sprite>", "PPtr<TextAsset>", "PPtr<Texture>",
            "PPtr<Texture2D>", "PPtr<Transform>", "Prefab", "Quaternionf", "Rectf", "RectInt", "RectOffset", "second", "set", "short", "size",
            "SInt16", "SInt32", "SInt64", "SInt8", "staticvector", "string", "TextAsset", "TextMesh", "Texture", "Texture2D", "Transform",
            "TypelessData", "UInt16", "UInt32", "UInt64", "UInt8", "unsigned int", "unsigned long long", "unsigned short", "vector", "Vector2f",
            "Vector3f", "Vector4f", "m_ScriptingClassIdentifier", "Gradient", "Type*", "int2_storage", "int3_storage", "BoundsInt",
            "m_CorrespondingSourceObject", "m_PrefabInstance", "m_PrefabAsset", "FileSize", "Hash128", "RenderingLayerMask",
        };
        var table = new Dictionary<int, string>(names.Length);
        int at = 0;
        foreach (var name in names)
        {
            table[at] = name;
            at += name.Length + 1;
        }
        return table;
    }

    // ---- reading an object ----

    public UnityMap? ReadObject(in Entry entry)
    {
        if (entry.Start < 0 || entry.Start + entry.Size > _data.Length)
            return null;
        var type = _types[entry.TypeIndex];
        var c = new Cursor(_data, (int)entry.Start, _little) { End = (int)(entry.Start + entry.Size) };
        return ReadNode(ref c, type, 0, 0, false) as UnityMap;
    }

    // one object shaped as the text parser reads it, so every text reader takes it unchanged - xlinka
    public UnityDocument? ReadDocument(in Entry entry)
    {
        if (entry.Start < 0 || entry.Start + entry.Size > _data.Length)
            return null;
        var type = _types[entry.TypeIndex];
        var c = new Cursor(_data, (int)entry.Start, _little) { End = (int)(entry.Start + entry.Size) };
        if (ReadNode(ref c, type, 0, 0, true) is not UnityMap body)
            return null;
        return new UnityDocument { ClassId = entry.ClassId, FileId = entry.PathId, TypeName = type.Nodes[0].Type, Body = body };
    }

    private UnityNode ReadNode(ref Cursor c, TypeEntry type, int index, int depth, bool text)
    {
        if (depth > MaxDepth)
            throw new InvalidDataException("A field layout is deeper than any real one.");
        var node = type.Nodes[index];
        int firstChild = index + 1;
        bool leaf = firstChild >= type.Next[index];
        UnityNode result;
        if (node.IsArray)
        {
            result = ReadArray(ref c, type, index, depth, text);
        }
        else if (leaf)
        {
            result = text ? UnityScalar.Of(ReadLeaf(ref c, node)) : new UnityScalar(ReadLeaf(ref c, node));
        }
        else if (node.Type == "string")
        {
            int length = c.I32();
            result = new UnityScalar(Encoding.UTF8.GetString(c.Span(length)));
            // the child array carries the align flag
            if (type.Nodes[firstChild].Align)
                c.Align(4);
        }
        else
        {
            var map = new UnityMap();
            for (int child = firstChild; child < type.Next[index]; child = type.Next[child])
            {
                var value = ReadNode(ref c, type, child, depth + 1, text);
                if (text && type.Nodes[child].Type == "TypelessData" && value is UnityBlob raw)
                {
                    map.Entries.Add(new KeyValuePair<string, UnityNode>(type.Nodes[child].Name, UnityScalar.Of(raw.Count.ToString(CultureInfo.InvariantCulture))));
                    map.Entries.Add(new KeyValuePair<string, UnityNode>("_typelessdata", raw));
                    continue;
                }
                map.Entries.Add(new KeyValuePair<string, UnityNode>(type.Nodes[child].Name, value));
            }
            // a wrapper whose only child is "Array" reads as that array
            if (map.Entries.Count == 1 && map.Entries[0].Key == "Array")
                result = text ? Container(node, type, firstChild, map.Entries[0].Value) : map.Entries[0].Value;
            else if (text && node.Type.StartsWith("PPtr<", StringComparison.Ordinal))
                result = Pointer(map);
            else if (text && node.Type == "GUID")
                result = GuidOf(map);
            else
                result = map;
        }
        if (node.Align)
            c.Align(4);
        return result;
    }

    private UnityNode ReadArray(ref Cursor c, TypeEntry type, int index, int depth, bool text)
    {
        int size = index + 1;
        if (size >= type.Next[index])
            return new UnitySeq();
        int element = type.Next[size];
        int count = c.I32();
        if (count < 0 || count > c.End - c.Position)
            throw new InvalidDataException("A list claims more items than the file holds.");
        if (element >= type.Next[index])
            return new UnitySeq();
        var elementNode = type.Nodes[element];
        bool plain = element + 1 >= type.Next[element];
        int width = plain ? PlainWidth(elementNode.Type) : 0;
        if (width > 0 && (long)count * width > c.End - c.Position)
            throw new InvalidDataException("A list claims more items than the file holds.");
        UnityNode result;
        if (width > 0 && !(text && elementNode.Type is "float" or "double"))
        {
            var blob = new UnityBlob(_data, c.Position, count, width, text);
            c.Skip(count * width);
            result = blob;
        }
        else
        {
            var seq = new UnitySeq();
            for (int i = 0; i < count; i++)
                seq.Items.Add(ReadNode(ref c, type, element, depth + 1, text));
            result = seq;
        }
        if (elementNode.Align)
            c.Align(4);
        return result;
    }

    // keyed by name as the text form writes it, string to string as one mapping, else "- key: value" items
    private static UnityNode Container(in LayoutNode node, TypeEntry type, int arrayIndex, UnityNode items)
    {
        if (items is not UnitySeq seq || seq.Items.Count == 0 && node.Type != "map")
            return items;
        int element = type.Next[arrayIndex + 1];
        if (element >= type.Next[arrayIndex] || type.Nodes[element].Type != "pair")
            return items;
        int first = element + 1;
        if (first >= type.Next[element])
            return items;
        int second = type.Next[first];
        bool named = type.Nodes[first].Type == "string" || type.Nodes[first].Type == "FastPropertyName";
        if (!named)
            return seq.Items.Count == 0 ? new UnityMap() : items;
        bool flat = node.Type == "map" && second < type.Next[element] && type.Nodes[second].Type == "string";
        var map = flat ? new UnityMap() : null;
        var list = flat ? null : new UnitySeq();
        foreach (var item in seq.Items)
        {
            string? key = item["first"] is UnityScalar plainKey ? plainKey.Value : item["first"]?["name"]?.Text;
            if (key == null || item["second"] is not { } value)
                continue;
            var entry = new KeyValuePair<string, UnityNode>(key, value);
            if (map != null)
                map.Entries.Add(entry);
            else
            {
                var one = new UnityMap();
                one.Entries.Add(entry);
                list!.Items.Add(one);
            }
        }
        return (UnityNode?)map ?? list!;
    }

    private UnityNode Pointer(UnityMap stored)
    {
        int file = stored["m_FileID"]?.Int() ?? 0;
        long path = stored["m_PathID"]?.Long() ?? 0;
        var map = new UnityMap();
        map.Entries.Add(new KeyValuePair<string, UnityNode>("fileID", UnityScalar.Of(path.ToString(CultureInfo.InvariantCulture))));
        if (file > 0 && ExternalGuid(file) is { } guid)
        {
            map.Entries.Add(new KeyValuePair<string, UnityNode>("guid", new UnityScalar(guid)));
            map.Entries.Add(new KeyValuePair<string, UnityNode>("type", UnityScalar.Of(ExternalTypes[file - 1].ToString(CultureInfo.InvariantCulture))));
        }
        return map;
    }

    // four stored words, each word's hex digits lowest first like GuidText
    private static UnityNode GuidOf(UnityMap stored)
    {
        const string hex = "0123456789abcdef";
        var sb = new StringBuilder(32);
        foreach (var (_, value) in stored.Entries)
        {
            uint word = (uint)(value.Long() & 0xffffffff);
            for (int i = 0; i < 8; i++)
                sb.Append(hex[(int)((word >> (i * 4)) & 15)]);
        }
        return new UnityScalar(sb.ToString());
    }

    private static int PlainWidth(string type) => type switch
    {
        "UInt8" or "SInt8" or "char" or "bool" => 1,
        "UInt16" or "SInt16" or "unsigned short" or "short" => 2,
        "UInt32" or "SInt32" or "unsigned int" or "int" or "float" => 4,
        "UInt64" or "SInt64" or "unsigned long long" or "long long" or "double" => 8,
        _ => 0,
    };

    private static string ReadLeaf(ref Cursor c, in LayoutNode node)
    {
        switch (node.Type)
        {
            case "bool":
            case "UInt8":
            case "char":
                return c.U8().ToString(CultureInfo.InvariantCulture);
            case "SInt8":
                return ((sbyte)c.U8()).ToString(CultureInfo.InvariantCulture);
            case "SInt16":
            case "short":
                return c.I16().ToString(CultureInfo.InvariantCulture);
            case "UInt16":
            case "unsigned short":
                return ((ushort)c.I16()).ToString(CultureInfo.InvariantCulture);
            case "SInt32":
            case "int":
                return c.I32().ToString(CultureInfo.InvariantCulture);
            case "UInt32":
            case "unsigned int":
            case "Type*":
                return c.U32().ToString(CultureInfo.InvariantCulture);
            case "SInt64":
            case "long long":
                return c.I64().ToString(CultureInfo.InvariantCulture);
            case "UInt64":
            case "unsigned long long":
            case "FileSize":
                return ((ulong)c.I64()).ToString(CultureInfo.InvariantCulture);
            case "float":
                return c.F32().ToString("R", CultureInfo.InvariantCulture);
            case "double":
                return c.F64().ToString("R", CultureInfo.InvariantCulture);
            default:
                if (node.ByteSize > 0)
                    c.Skip(node.ByteSize);
                return "";
        }
    }

    private ref struct Cursor
    {
        private readonly byte[] _bytes;
        public int Position;
        public bool Little;
        public int End;

        public Cursor(byte[] bytes, int position, bool little)
        {
            _bytes = bytes;
            Position = position;
            Little = little;
            End = bytes.Length;
        }

        public void Skip(int count)
        {
            if (count < 0 || count > End - Position)
                throw new InvalidDataException("A field runs past the end of the file.");
            Position += count;
        }

        public ReadOnlySpan<byte> Span(int count)
        {
            int at = Position;
            Skip(count);
            return _bytes.AsSpan(at, count);
        }

        public void Align(int to) => Position = System.Math.Min(End, (Position + to - 1) & ~(to - 1));

        public byte U8() => Span(1)[0];

        public short I16() => Little ? BinaryPrimitives.ReadInt16LittleEndian(Span(2)) : BinaryPrimitives.ReadInt16BigEndian(Span(2));

        public uint U32() => Little ? BinaryPrimitives.ReadUInt32LittleEndian(Span(4)) : BinaryPrimitives.ReadUInt32BigEndian(Span(4));

        public int I32() => Little ? BinaryPrimitives.ReadInt32LittleEndian(Span(4)) : BinaryPrimitives.ReadInt32BigEndian(Span(4));

        public long I64() => Little ? BinaryPrimitives.ReadInt64LittleEndian(Span(8)) : BinaryPrimitives.ReadInt64BigEndian(Span(8));

        public float F32() => Little ? BinaryPrimitives.ReadSingleLittleEndian(Span(4)) : BinaryPrimitives.ReadSingleBigEndian(Span(4));

        public double F64() => Little ? BinaryPrimitives.ReadDoubleLittleEndian(Span(8)) : BinaryPrimitives.ReadDoubleBigEndian(Span(8));

        public string Text()
        {
            int start = Position;
            while (Position < End && _bytes[Position] != 0)
                Position++;
            var text = Encoding.UTF8.GetString(_bytes, start, Position - start);
            Position++;
            return text;
        }
    }
}
