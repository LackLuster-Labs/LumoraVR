// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using System.Text;
using Lumora.Core.Persistence;
using Lumora.Script;

namespace Lumora.Core.Assets.Interop;

// class with nested part like "FieldDriveBase+Proxy" and no namespace, generic arguments by short name -xlinka
internal sealed class PackageNode
{
    public string Id { get; }
    public string Class { get; }

    // namespace as the package wrote it, for the few class names two namespaces share like NewLine
    public string Namespace { get; }
    public IReadOnlyList<string> Args { get; }
    public DataTreeDictionary Data { get; }
    public string SlotId { get; }

    public PackageNode(string id, string encoded, DataTreeDictionary data, string slotId)
    {
        Id = id;
        Data = data;
        SlotId = slotId;
        (Class, Args) = Parse(encoded);
        Namespace = NamespaceOf(encoded);
    }

    // "[Asm]Name.Space.Class<...>" -> "Name.Space"
    public static string NamespaceOf(string encoded)
    {
        string text = StripAssemblies(encoded);
        int open = text.IndexOf('<');
        int plus = text.IndexOf('+');
        int end = open >= 0 && (plus < 0 || open < plus) ? open : plus >= 0 ? plus : text.Length;
        int dot = text.LastIndexOf('.', System.Math.Max(end - 1, 0));
        return dot > 0 ? text[..dot] : string.Empty;
    }

    public override string ToString() => $"{Class}{(Args.Count > 0 ? "<" + string.Join(",", Args) + ">" : "")} {Id}";

    public bool Has(string member) => Data.TryGetNode(member) is DataTreeDictionary;

    public DataTreeNode? Stored(string member) => (Data.TryGetNode(member) as DataTreeDictionary)?.TryGetNode("Data");

    public object? Value(string member) => (Stored(member) as DataTreeValue)?.Value;

    public string? Ref(string member) => Value(member) as string is { Length: > 0 } id ? id : null;

    // one id per list entry, null for an empty entry
    public IReadOnlyList<string?> Refs(string member)
    {
        var ids = new List<string?>();
        if (Stored(member) is DataTreeList list)
        {
            foreach (var item in list)
                ids.Add(((item as DataTreeDictionary)?.TryGetNode("Data") as DataTreeValue)?.Value as string is { Length: > 0 } id ? id : null);
        }
        return ids;
    }

    // our script type for generic arg i, null when missing or no counterpart
    public string? Arg(int i) => i < Args.Count ? OurType(Args[i]) : null;

    // "[Asm]Name.Space.Class<[Asm]A,[Asm]B<C>>+Nested" -> ("Class+Nested", ["A", "B<C>"])
    public static (string Class, string[] Args) Parse(string encoded)
    {
        string text = StripAssemblies(encoded);
        int open = text.IndexOf('<');
        int plus = text.IndexOf('+');
        int nameEnd = open >= 0 && (plus < 0 || open < plus) ? open : plus >= 0 ? plus : text.Length;
        string name = text[..nameEnd];
        var args = new List<string>();
        int rest = nameEnd;
        if (open == nameEnd && open >= 0)
        {
            int close = Matching(text, open);
            foreach (var arg in SplitTop(text[(open + 1)..close]))
                args.Add(ShortType(arg));
            rest = close + 1;
        }
        string nested = rest < text.Length ? text[rest..] : string.Empty;
        int dot = name.LastIndexOf('.');
        return ((dot >= 0 ? name[(dot + 1)..] : name) + nested, args.ToArray());
    }

    // short name of a type argument keeping its own args, "Name.Space.IValue<Name.Space.float>" -> "IValue<float>"
    public static string ShortType(string encoded)
    {
        string text = StripAssemblies(encoded).Trim();
        int open = text.IndexOf('<');
        string name = open >= 0 ? text[..open] : text;
        int dot = name.LastIndexOf('.');
        name = dot >= 0 ? name[(dot + 1)..] : name;
        if (open < 0)
            return name;
        int close = Matching(text, open);
        var inner = new List<string>();
        foreach (var arg in SplitTop(text[(open + 1)..close]))
            inner.Add(ShortType(arg));
        return name + "<" + string.Join(",", inner) + ">";
    }

    public static string? OurType(string their)
    {
        string? ours = their switch
        {
            "float" or "double" or "int" or "long" or "bool" or "string" or "byte" or "sbyte" or "short" or "ushort" or "uint"
                or "ulong" or "char" or "float2" or "float3" or "float4" or "int2" or "int3" or "int4" or "bool2" or "bool3"
                or "bool4" or "floatQ" or "float2x2" or "float3x3" or "float4x4" => their,
            "colorX" or "color" => "colorHDR",
            "Slot" => "slot",
            "User" => "user",
            "Uri" => "uri",
            "DateTime" => "datetime",
            "TimeSpan" => "timespan",
            "Guid" => "guid",
            "Chirality" => "chirality",
            // a character is its user here, and a seat, a grabbable or a playable its slot, as the field nodes carry them
            "CharacterController" => "user",
            "IAvatarAnchor" or "AvatarAnchor" or "IGrabbable" or "IPlayable" => "slot",
            // a tool is our equippable tool, a type goes about as its name, what printing and comparing it reads
            "ITool" => "tool",
            "SyncPlayback" => "playback",
            "Type" => "string",
            // no double vectors here, they run as the float ones at float precision
            "double2" => "float2",
            "double3" => "float3",
            "double4" => "float4",
            "doubleQ" => "floatQ",
            "double2x2" => "float2x2",
            "double3x3" => "float3x3",
            "double4x4" => "float4x4",
            // wide integer vectors retain only their low 32 bits and unsigned lanes must read back unsigned
            // small lanes wrap to their original width after arithmetic - xlinka
            "long2" or "uint2" or "ulong2" or "byte2" or "sbyte2" or "short2" or "ushort2" => "int2",
            "long3" or "uint3" or "ulong3" or "byte3" or "sbyte3" or "short3" or "ushort3" => "int3",
            "long4" or "uint4" or "ulong4" or "byte4" or "sbyte4" or "short4" or "ushort4" => "int4",
            // a double's 15 to 17 digits where the package keeps 28
            "decimal" => "double",
            // a byte channel as byte / 255, the package's own reading of it as a color
            "color32" => "color",
            // same fields same order, x, y, width, height and min, max
            "Rect" => "rect",
            "BoundingBox" => "bounds",
            // same names and numbers as ours, thumb to pinky, metacarpal to tip
            "FingerType" => "fingerType",
            "FingerSegmentType" => "fingerSegmentType",
            // same names and numbers as ours, NONE through END
            "BodyNode" => "bodyNode",
            "HeadOutputDevice" => "headOutputDevice",
            "BlendMode" => "blendMode",
            "ColorProfile" => "colorProfile",
            "AssetLoadState" => "assetLoadState",
            "JoinRequestHandle" => "joinrequest",
            "ISyncRef" => "reference",
            "AudioClip" or "IAssetProvider<AudioClip>" => "audioclip",
            "ITexture2D" or "IAssetProvider<ITexture2D>" or "Texture2D" or "IAssetProvider<Texture2D>" => "texture",
            "Texture3D" or "IAssetProvider<Texture3D>" or "ITexture3DProvider" => "volumeTexture",
            "Mesh" or "IAssetProvider<Mesh>" => "mesh",
            "Material" or "IAssetProvider<Material>" => "material",
            // quantities by kind, package Velocity is our speed
            "Distance" or "Angle" or "Mass" or "Acceleration" or "Temperature" or "Pressure" or "Time" or "Ratio" or "Current"
                or "Voltage" or "Resistance" or "Density" or "Luminance" or "Torque" => their.ToLowerInvariant(),
            "Velocity" => "speed",
            _ => null,
        };
        if (ours == null && (their.StartsWith("IValue<", StringComparison.Ordinal) || their.StartsWith("IField<", StringComparison.Ordinal))
            && OurType(their[(their.IndexOf('<') + 1)..^1]) is { } inner)
            ours = $"field<{inner}>";
        // RawArray is a list here
        if (ours == null && their.StartsWith("RawArray<", StringComparison.Ordinal) && OurType(their[9..^1]) is { } item)
            ours = $"list<{item}>";
        // a component of a kind the importer brings across goes about as a component, null checks, choices and
        // comparisons treat every kind the same
        if (ours == null && their.Length > 0 && !their.Contains('<')
            && (their is "Component" or "IComponent" or "IButton" or "ICollider"
                || PackageTypeMap.Resolve(their).Target is { } target && typeof(Component).IsAssignableFrom(target)))
            ours = "component";
        return ours != null && ScriptTypes.TryGet(ours, out _) ? ours : null;
    }

    private static string StripAssemblies(string text)
    {
        var sb = new StringBuilder(text.Length);
        int depth = 0;
        foreach (char c in text)
        {
            if (c == '[')
                depth++;
            else if (c == ']')
                depth--;
            else if (depth == 0)
                sb.Append(c);
        }
        return sb.ToString();
    }

    private static int Matching(string text, int open)
    {
        int depth = 0;
        for (int i = open; i < text.Length; i++)
        {
            if (text[i] == '<')
                depth++;
            else if (text[i] == '>' && --depth == 0)
                return i;
        }
        return text.Length - 1;
    }

    private static IEnumerable<string> SplitTop(string text)
    {
        int depth = 0, start = 0;
        for (int i = 0; i < text.Length; i++)
        {
            if (text[i] == '<')
                depth++;
            else if (text[i] == '>')
                depth--;
            else if (text[i] == ',' && depth == 0)
            {
                yield return text[start..i];
                start = i + 1;
            }
        }
        if (start < text.Length)
            yield return text[start..];
    }
}
