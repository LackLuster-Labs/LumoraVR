// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using System.Linq;

namespace Lumora.Core.Assets.Interop.Scripts;

// narrow integer types lower to int and lose their original width - xlinka
public sealed class PackageScriptType
{
    public PackageScriptTypeKind Kind { get; }
    public string Name { get; }
    public string? Loom { get; }
    public PackageScriptType? Element { get; }
    public PackageScriptApiType? Api { get; }
    public PackageScriptClass? Class { get; }
    public IReadOnlyDictionary<string, int>? EnumValues { get; }

    // a dictionary's key type, its values are Element
    public PackageScriptType? Key { get; private init; }

    private PackageScriptType(PackageScriptTypeKind kind, string name, string? loom, PackageScriptType? element = null,
        PackageScriptApiType? api = null, PackageScriptClass? owner = null, IReadOnlyDictionary<string, int>? values = null)
    {
        Kind = kind;
        Name = name;
        Loom = loom;
        Element = element;
        Api = api;
        Class = owner;
        EnumValues = values;
    }

    public static readonly PackageScriptType Unknown = new(PackageScriptTypeKind.Unknown, "?", null);
    public static readonly PackageScriptType Void = new(PackageScriptTypeKind.Void, "void", null);
    public static readonly PackageScriptType Null = new(PackageScriptTypeKind.Null, "null", null);
    public static readonly PackageScriptType Bool = new(PackageScriptTypeKind.Bool, "bool", "bool");
    public static readonly PackageScriptType Int = new(PackageScriptTypeKind.Int, "int", "int");
    public static readonly PackageScriptType Float = new(PackageScriptTypeKind.Float, "float", "float");
    public static readonly PackageScriptType Double = new(PackageScriptTypeKind.Double, "double", "double");
    public static readonly PackageScriptType Long = new(PackageScriptTypeKind.Long, "long", "long");
    public static readonly PackageScriptType String = new(PackageScriptTypeKind.String, "string", "string");
    public static readonly PackageScriptType Char = new(PackageScriptTypeKind.Char, "char", "char");
    public static readonly PackageScriptType Object = new(PackageScriptTypeKind.Object, "object", null);

    public static PackageScriptType OfApi(PackageScriptApiType api)
        => api.EnumValues != null ? new(PackageScriptTypeKind.Enum, api.Name, "int", api: api, values: api.EnumValues)
            : new(PackageScriptTypeKind.Api, api.Name, api.Loom, api: api);

    public static PackageScriptType OfStatic(PackageScriptApiType api) => new(PackageScriptTypeKind.Static, api.Name, null, api: api);

    public static PackageScriptType OfStaticClass(PackageScriptClass owner) => new(PackageScriptTypeKind.Static, owner.Name, null, owner: owner);

    public static PackageScriptType OfEnum(string name, IReadOnlyDictionary<string, int> values) => new(PackageScriptTypeKind.Enum, name, "int", values: values);

    public static PackageScriptType OfBehaviour(PackageScriptClass owner) => new(PackageScriptTypeKind.Behaviour, owner.Name, "slot", owner: owner);

    // a dictionary the script fills with one key type and one value type, the way a list is an array
    public static PackageScriptType DictionaryOf(PackageScriptType key, PackageScriptType value)
        => new(PackageScriptTypeKind.Dictionary, "Dictionary<" + key.Name + ", " + value.Name + ">",
            key.Loom != null && value.Loom != null ? "dict<" + key.Loom + "," + value.Loom + ">" : null, value)
        { Key = key };

    public static PackageScriptType ArrayOf(PackageScriptType element)
        => new(PackageScriptTypeKind.Array, element.Name + "[]", element.Loom != null && element.Kind != PackageScriptTypeKind.Array ? "list<" + element.Loom + ">" : null, element);

    public bool IsNumeric => Kind is PackageScriptTypeKind.Int or PackageScriptTypeKind.Float or PackageScriptTypeKind.Double
        or PackageScriptTypeKind.Long or PackageScriptTypeKind.Char;

    public bool IsIntegral => Kind is PackageScriptTypeKind.Int or PackageScriptTypeKind.Long or PackageScriptTypeKind.Char;

    // held as a world handle, compared by sameness, null when unbound
    public bool IsHandle => Loom is "slot" or "user" or "component" or "audioclip" or "material" or "texture" or "mesh"
        || Kind is PackageScriptTypeKind.Behaviour or PackageScriptTypeKind.Array or PackageScriptTypeKind.Dictionary || Loom?.StartsWith("list<", StringComparison.Ordinal) == true;

    public bool IsComposite => Parts != null;

    // a struct's parts with their Loom types. an array of structs is a list per part, lined up, the way a raycast gives
    // its hits
    public IReadOnlyList<(string Name, string Type)>? Parts
        => Api?.Parts ?? (Kind == PackageScriptTypeKind.Array && Element?.Api?.Parts is { } each ? each.Select(p => (p.Name, "list<" + p.Type + ">")).ToList() : null);

    public bool Same(PackageScriptType other)
    {
        if (ReferenceEquals(this, other))
            return true;
        if (Kind != other.Kind)
            return false;
        return Kind switch
        {
            PackageScriptTypeKind.Array => Element!.Same(other.Element!),
            PackageScriptTypeKind.Dictionary => Element!.Same(other.Element!) && Key!.Same(other.Key!),
            PackageScriptTypeKind.Api => ReferenceEquals(Api, other.Api),
            PackageScriptTypeKind.Behaviour => ReferenceEquals(Class, other.Class),
            PackageScriptTypeKind.Enum => Name == other.Name,
            _ => true,
        };
    }

    public override string ToString() => Name;
}
