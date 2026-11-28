// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;

namespace Lumora.Core.Assets.Interop.Scripts;

// only members explicitly listed in the embedded API table can be lowered - xlinka
public sealed class PackageScriptApi
{
    public const string ResourceName = "Lumora.Interop.PackageScriptApi.tsv";

    private static PackageScriptApi? _shared;
    private static readonly object Lock = new();

    private readonly Dictionary<string, PackageScriptApiType> _byName = new(StringComparer.Ordinal);
    private readonly Dictionary<string, List<PackageScriptApiType>> _byShort = new(StringComparer.Ordinal);
    private readonly Dictionary<string, PackageScriptApiType> _byExtern = new(StringComparer.Ordinal);
    private readonly Dictionary<string, Dictionary<string, List<PackageScriptApiMember>>> _modules = new(StringComparer.Ordinal);

    public List<string> Problems { get; } = new();
    public int MemberCount { get; private set; }

    public static PackageScriptApi Shared
    {
        get
        {
            lock (Lock)
            {
                if (_shared != null)
                    return _shared;
                using var stream = typeof(PackageScriptApi).Assembly.GetManifestResourceStream(ResourceName)
                    ?? throw new InvalidOperationException("the package script table is not built in");
                using var reader = new StreamReader(stream);
                _shared = Parse(reader.ReadToEnd());
                return _shared;
            }
        }
    }

    public IEnumerable<PackageScriptApiType> Types => _byName.Values;

    public static PackageScriptApi Parse(string text)
    {
        var api = new PackageScriptApi();
        int lineNumber = 0;
        var pending = new List<(int Line, string[] Cells)>();
        foreach (var raw in text.Split('\n'))
        {
            lineNumber++;
            var line = raw.TrimEnd('\r');
            if (line.Length == 0 || line.StartsWith('#'))
                continue;
            var cells = line.Split('\t');
            if (cells[0] == "type")
                api.AddType(cells, lineNumber);
            else
                pending.Add((lineNumber, cells));
        }
        foreach (var type in api._byName.Values)
        {
            if (type.BaseName != null)
            {
                if (api._byName.TryGetValue(type.BaseName, out var baseType))
                    type.Base = baseType;
                else
                    api.Problems.Add($"{type.Name}: base {type.BaseName} is not in the table");
            }
        }
        foreach (var (line, cells) in pending)
            api.AddMember(cells, line);
        foreach (var type in api._byName.Values)
        {
            if (api._modules.TryGetValue(type.Extern, out var members))
            {
                foreach (var (name, list) in members)
                    type.Members[name] = list;
            }
        }
        return api;
    }

    private void AddType(string[] cells, int line)
    {
        if (cells.Length < 4)
        {
            Problems.Add($"line {line}: a type line has a name, an extern name and a Loom type");
            return;
        }
        string? baseName = null, display = null, component = null;
        Dictionary<string, int>? values = null;
        List<(string, string)>? parts = null;
        Dictionary<string, string>? partTypes = null;
        foreach (var option in cells.Skip(4))
        {
            int eq = option.IndexOf('=');
            if (eq < 0)
                continue;
            var key = option[..eq];
            var value = option[(eq + 1)..];
            switch (key)
            {
                case "base":
                    baseName = value;
                    break;
                case "display":
                    display = value;
                    break;
                case "component":
                    component = value;
                    break;
                case "enum":
                    values = new Dictionary<string, int>(StringComparer.Ordinal);
                    foreach (var pair in value.Split(',', StringSplitOptions.RemoveEmptyEntries))
                    {
                        var bits = pair.Split(':');
                        if (bits.Length == 2 && int.TryParse(bits[1], NumberStyles.Integer, CultureInfo.InvariantCulture, out int number))
                            values[bits[0]] = number;
                    }
                    break;
                case "parttypes":
                    partTypes = new Dictionary<string, string>(StringComparer.Ordinal);
                    foreach (var pair in value.Split(',', StringSplitOptions.RemoveEmptyEntries))
                    {
                        var bits = pair.Split(':');
                        if (bits.Length == 2)
                            partTypes[bits[0]] = bits[1];
                    }
                    break;
                case "parts":
                    parts = new List<(string, string)>();
                    foreach (var pair in value.Split(',', StringSplitOptions.RemoveEmptyEntries))
                    {
                        var bits = pair.Split(':');
                        if (bits.Length == 2)
                            parts.Add((bits[0], bits[1]));
                    }
                    break;
            }
        }
        var type = new PackageScriptApiType
        {
            Name = cells[1],
            Extern = cells[2],
            Loom = cells[3] == "-" ? null : cells[3],
            BaseName = baseName,
            EnumValues = values,
            Parts = parts,
            PartTypes = partTypes,
            DisplayName = display,
            Component = component,
        };
        if (!_byName.TryAdd(type.Name, type))
        {
            Problems.Add($"line {line}: {type.Name} is in the table twice");
            return;
        }
        _byExtern.TryAdd(type.Extern, type);
        // nested types read by their last two names as well, Outer.Inner
        foreach (var shortName in ShortNames(type.Name))
        {
            if (!_byShort.TryGetValue(shortName, out var list))
                _byShort[shortName] = list = new List<PackageScriptApiType>();
            list.Add(type);
        }
    }

    private static IEnumerable<string> ShortNames(string name)
    {
        var parts = name.Split('.');
        yield return parts[^1];
        if (parts.Length >= 2)
            yield return parts[^2] + "." + parts[^1];
    }

    private void AddMember(string[] cells, int line)
    {
        if (cells.Length < 3)
        {
            Problems.Add($"line {line}: a member line has a signature, a stack count and a mapping");
            return;
        }
        var sig = cells[0];
        int dot = sig.IndexOf(".__", StringComparison.Ordinal);
        if (dot < 0 || !int.TryParse(cells[1], NumberStyles.None, CultureInfo.InvariantCulture, out int stack))
        {
            Problems.Add($"line {line}: '{sig}' is not a member signature");
            return;
        }
        var module = sig[..dot];
        var pieces = sig[(dot + 3)..].Split("__");
        if (pieces.Length is not (2 or 3))
        {
            Problems.Add($"line {line}: '{sig}' is not a member signature");
            return;
        }
        var name = pieces[0];
        // a constructor that takes nothing writes its parameter piece empty, ctor____Type
        var parameters = pieces.Length == 3 && pieces[1].Length > 0 ? SplitParameters(pieces[1]) : Array.Empty<string>();
        var ret = pieces[^1];
        // a struct field's setter leaves the void off, Vector3.__set_x__SystemSingle
        if (pieces.Length == 2 && name.StartsWith("set_", StringComparison.Ordinal))
        {
            parameters = new[] { pieces[1] };
            ret = "SystemVoid";
        }
        bool isCtor = name == "ctor";
        int counted = parameters.Length + (ret == "SystemVoid" ? 0 : 1);
        bool isStatic = isCtor || stack == counted;
        if (!_byExtern.TryGetValue(module, out var owner))
        {
            Problems.Add($"line {line}: {module} has no type line");
            return;
        }
        var mapping = cells[2].Trim();
        var reason = PackageScriptReason.None;
        bool dropped = false;
        if (mapping.StartsWith('!'))
        {
            reason = mapping[1..] switch
            {
                "behaviour" => PackageScriptReason.OtherBehaviour,
                "eventname" => PackageScriptReason.EventByName,
                "network" => PackageScriptReason.NetworkEvent,
                "ownership" => PackageScriptReason.Ownership,
                "sync" => PackageScriptReason.Sync,
                "player" => PackageScriptReason.Player,
                "delayed" => PackageScriptReason.Delayed,
                _ => PackageScriptReason.NoNode,
            };
            mapping = string.Empty;
        }
        else if (mapping == "-")
        {
            dropped = true;
            mapping = string.Empty;
        }
        var member = new PackageScriptApiMember
        {
            Signature = sig,
            Owner = owner,
            Name = name,
            Return = ret,
            IsStatic = isStatic,
            Mapping = mapping.Length > 0 ? mapping : null,
            Reason = reason,
            Dropped = dropped,
        };
        foreach (var p in parameters)
        {
            bool byRef = p.EndsWith("Ref", StringComparison.Ordinal) && !_byExtern.ContainsKey(p) && Primitive(p) == null;
            member.Parameters.Add((byRef ? p[..^3] : p, byRef));
        }
        if (!_modules.TryGetValue(module, out var members))
            _modules[module] = members = new Dictionary<string, List<PackageScriptApiMember>>(StringComparer.Ordinal);
        if (!members.TryGetValue(name, out var list))
            members[name] = list = new List<PackageScriptApiMember>();
        list.Add(member);
        MemberCount++;
    }

    // parameter types are joined by underscores, and a few type names hold one of their own. the longest
    // run of pieces that names a type the table knows is one parameter, an unknown piece stands alone
    private string[] SplitParameters(string joined)
    {
        var bits = joined.Split('_');
        var result = new List<string>();
        for (int i = 0; i < bits.Length;)
        {
            int take = 1;
            for (int length = System.Math.Min(4, bits.Length - i); length > 1; length--)
            {
                if (Known(string.Join("_", bits, i, length)))
                {
                    take = length;
                    break;
                }
            }
            result.Add(string.Join("_", bits, i, take));
            i += take;
        }
        return result.ToArray();
    }

    private bool Known(string name)
    {
        if (name.EndsWith("Ref", StringComparison.Ordinal) && name.Length > 3 && !_byExtern.ContainsKey(name))
            name = name[..^3];
        while (name.EndsWith("Array", StringComparison.Ordinal) && name.Length > 5 && !_byExtern.ContainsKey(name))
            name = name[..^5];
        return Primitive(name) != null || _byExtern.ContainsKey(name);
    }

    // ---------------------------------------------------------------- lookups

    public PackageScriptApiType? Find(string name, IReadOnlyList<string>? usings = null)
    {
        if (_byName.TryGetValue(name, out var exact))
            return exact;
        if (!_byShort.TryGetValue(name, out var candidates))
        {
            // a namespace written out in part, UI.Button for the fully named button
            foreach (var type in _byName.Values)
            {
                if (type.Name.EndsWith("." + name, StringComparison.Ordinal))
                    return type;
            }
            return null;
        }
        if (candidates.Count == 1 || usings == null)
            return candidates[0];
        foreach (var candidate in candidates)
        {
            int dot = candidate.Name.LastIndexOf('.');
            var space = dot > 0 ? candidate.Name[..dot] : string.Empty;
            if (usings.Contains(space))
                return candidate;
        }
        return candidates[0];
    }

    // a type by the name member signatures give it
    public PackageScriptApiType? ByExtern(string externName) => _byExtern.GetValueOrDefault(externName);

    // a signature's parameter types, split the way the table splits them
    public IReadOnlyList<string> ParametersOf(string joined) => joined.Length == 0 ? Array.Empty<string>() : SplitParameters(joined);

    // every member of that name the type or a base has, nearest first
    public IEnumerable<PackageScriptApiMember> Members(PackageScriptApiType type, string name)
    {
        var seen = new HashSet<string>(StringComparer.Ordinal);
        for (var at = type; at != null; at = at.Base)
        {
            if (!at.Members.TryGetValue(name, out var list))
                continue;
            foreach (var member in list)
            {
                if (seen.Add(ParameterKey(member)))
                    yield return member;
            }
        }
    }

    private static string ParameterKey(PackageScriptApiMember member)
        => (member.IsStatic ? "s:" : "i:") + string.Join(",", member.Parameters.Select(p => p.Type + (p.ByRef ? "&" : "")));

    public bool HasAnyMember(PackageScriptApiType type, string name)
    {
        for (var at = type; at != null; at = at.Base)
        {
            if (at.Members.ContainsKey(name))
                return true;
        }
        return false;
    }

    // a signature's type name as a script type: the primitives by name, arrays by their Array ending, the rest
    // from the type lines
    public PackageScriptType TypeOfExtern(string externName)
    {
        if (Primitive(externName) is { } primitive)
            return primitive;
        if (_byExtern.TryGetValue(externName, out var type))
            return PackageScriptType.OfApi(type);
        if (externName.EndsWith("Array", StringComparison.Ordinal) && externName.Length > 5)
        {
            var element = TypeOfExtern(externName[..^5]);
            if (element.Kind != PackageScriptTypeKind.Unknown)
                return PackageScriptType.ArrayOf(element);
        }
        return PackageScriptType.Unknown;
    }

    public static PackageScriptType? Primitive(string externName) => externName switch
    {
        "SystemVoid" => PackageScriptType.Void,
        "SystemBoolean" => PackageScriptType.Bool,
        "SystemInt32" or "SystemUInt32" or "SystemInt16" or "SystemUInt16" or "SystemByte" or "SystemSByte" => PackageScriptType.Int,
        "SystemInt64" or "SystemUInt64" => PackageScriptType.Long,
        "SystemSingle" => PackageScriptType.Float,
        "SystemDouble" => PackageScriptType.Double,
        "SystemString" => PackageScriptType.String,
        "SystemChar" => PackageScriptType.String,
        "SystemObject" => PackageScriptType.Object,
        _ => null,
    };
}
