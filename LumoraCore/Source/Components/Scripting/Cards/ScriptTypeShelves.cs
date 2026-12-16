// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using System.Linq;
using Lumora.Core.Localization;
using Lumora.Core.Scripting;
using Lumora.Script;

namespace Lumora.Core.Components.Scripting;

// a family like "list" or "dict" sits among the types and gets its inner types picked after it
// search knows the plain words too, "text" finds string and "person" finds user - xlinka
internal static class ScriptTypeShelves
{
    public static readonly LocaleText[] Names =
    {
        LocaleText.Keyed("Loom.Types.Everyday", "Everyday"),
        LocaleText.Keyed("Loom.Types.Numbers", "Numbers"),
        LocaleText.Keyed("Loom.Types.Vectors", "Vectors"),
        LocaleText.Keyed("Loom.Types.World", "World"),
        LocaleText.Keyed("Loom.Types.Data", "Data"),
        LocaleText.Keyed("Loom.Types.Choices", "Choices"),
    };

    private static readonly string[] Everyday =
    {
        "float", "int", "bool", "string", "float3", "floatQ", "color", "slot", "user", "function", "list", "float2",
    };

    private static readonly string[] DataNames =
    {
        "list", "dict", "jsonobject", "jsonarray", "jsontoken", "jsonkind", "string", "char", "uri", "datetime", "timespan", "guid", "syncList", "function",
    };

    private static readonly Dictionary<string, LocaleText> Plain = new(StringComparer.Ordinal)
    {
        ["float"] = LocaleText.Keyed("Loom.Type.float", "number"),
        ["int"] = LocaleText.Keyed("Loom.Type.int", "whole number"),
        ["bool"] = LocaleText.Keyed("Loom.Type.bool", "yes or no"),
        ["string"] = LocaleText.Keyed("Loom.Type.string", "text"),
        ["float3"] = LocaleText.Keyed("Loom.Type.float3", "position"),
        ["floatQ"] = LocaleText.Keyed("Loom.Type.floatQ", "rotation"),
        ["color"] = LocaleText.Keyed("Loom.Type.color", "colour"),
        ["slot"] = LocaleText.Keyed("Loom.Type.slot", "object"),
        ["user"] = LocaleText.Keyed("Loom.Type.user", "person"),
        ["function"] = LocaleText.Keyed("Loom.Type.function", "to call"),
        ["list"] = LocaleText.Keyed("Loom.Type.list", "several"),
        ["float2"] = LocaleText.Keyed("Loom.Type.float2", "2 numbers"),
        ["float4"] = LocaleText.Keyed("Loom.Type.float4", "4 numbers"),
        ["double"] = LocaleText.Keyed("Loom.Type.double", "fine number"),
        ["long"] = LocaleText.Keyed("Loom.Type.long", "big whole number"),
        ["component"] = LocaleText.Keyed("Loom.Type.component", "object part"),
        ["dict"] = LocaleText.Keyed("Loom.Type.dict", "look up by key"),
        ["datetime"] = LocaleText.Keyed("Loom.Type.datetime", "date and time"),
        ["timespan"] = LocaleText.Keyed("Loom.Type.timespan", "length of time"),
        ["char"] = LocaleText.Keyed("Loom.Type.char", "one character"),
        ["uri"] = LocaleText.Keyed("Loom.Type.uri", "web address"),
    };

    // search words only, never shown on a card
    private static readonly Dictionary<string, string> Also = new(StringComparer.Ordinal)
    {
        ["float"] = "number decimal single real",
        ["int"] = "integer whole number count",
        ["bool"] = "boolean yes no true false switch",
        ["string"] = "text words letters str",
        ["float3"] = "vector3 vec3 position scale direction",
        ["float2"] = "vector2 vec2",
        ["float4"] = "vector4 vec4",
        ["floatQ"] = "quaternion rotation turn",
        ["color"] = "colour rgb rgba",
        ["slot"] = "object thing",
        ["user"] = "person player",
        ["function"] = "callback delegate lambda method",
        ["list"] = "array several many",
        ["dict"] = "dictionary map lookup table",
        ["double"] = "number decimal",
        ["long"] = "integer whole number",
        ["uri"] = "url link address web",
    };

    private static string[][]? _shelves;

    public static IReadOnlyList<string> On(int shelf)
    {
        _shelves ??= Sort();
        return (uint)shelf < (uint)_shelves.Length ? _shelves[shelf] : Array.Empty<string>();
    }

    public static bool IsFamily(string name) => ScriptTypes.Families.Contains(name);

    public static string Words(string name) => Plain.TryGetValue(name, out var words) ? words.Resolve() : string.Empty;

    // best match first, names that start with the query, then names that contain it, then matches on the plain words only
    public static List<string> Find(string query)
    {
        query = query.Trim();
        var found = new List<(string Name, int Rank)>();
        for (int shelf = 0; shelf < Names.Length; shelf++)
        {
            foreach (string name in On(shelf))
            {
                int rank = Rank(name, query);
                if (rank >= 0 && !found.Exists(f => f.Name == name))
                    found.Add((name, rank));
            }
        }
        return found.OrderBy(f => f.Rank).Select(f => f.Name).ToList();
    }

    private static int Rank(string name, string query)
    {
        const StringComparison AnyCase = StringComparison.OrdinalIgnoreCase;
        if (name.Equals(query, AnyCase))
            return 0;
        bool known = Plain.TryGetValue(name, out var plain);
        string also = Also.TryGetValue(name, out var more) ? more : string.Empty;
        if (known && (Starts(plain.Resolve(), query) || Starts(plain.Fallback ?? string.Empty, query)) || Starts(also, query))
            return 1;
        if (name.StartsWith(query, AnyCase))
            return 2;
        return name.Contains(query, AnyCase) ? 3 : -1;
    }

    private static bool Starts(string words, string query)
    {
        foreach (string word in words.Split(' ', StringSplitOptions.RemoveEmptyEntries))
        {
            if (word.StartsWith(query, StringComparison.OrdinalIgnoreCase))
                return true;
        }
        return words.Length > 0 && words.StartsWith(query, StringComparison.OrdinalIgnoreCase);
    }

    private static string[][] Sort()
    {
        // touch the registry first, the worlds own types are only in there once it exists
        _ = ScriptEnvironment.Registry;
        var shelves = new List<string>[Names.Length];
        for (int i = 0; i < shelves.Length; i++)
            shelves[i] = new List<string>();
        var families = ScriptTypes.Families;
        shelves[0].AddRange(Everyday.Where(name => families.Contains(name) || ScriptTypes.TryGet(name, out _)));
        shelves[4].AddRange(DataNames.Where(name => families.Contains(name) || ScriptTypes.TryGet(name, out _)));
        shelves[3].AddRange(families.Where(name => Array.IndexOf(DataNames, name) < 0));
        foreach (var type in ScriptTypes.Known.OrderBy(t => t.Name, StringComparer.OrdinalIgnoreCase))
        {
            if (type.Name.Contains('<') || Array.IndexOf(DataNames, type.Name) >= 0)
                continue;
            int shelf = type.ClrType.IsEnum ? 5
                : type.Kind == ScriptTypeKind.Vector ? 2
                : type.Kind is ScriptTypeKind.Int or ScriptTypeKind.Long or ScriptTypeKind.Float or ScriptTypeKind.Double or ScriptTypeKind.Coded
                    || type.ClrType == typeof(ScriptBigInt) ? 1
                : type.Kind == ScriptTypeKind.Bool ? 0 : 3;
            if (!shelves[shelf].Contains(type.Name))
                shelves[shelf].Add(type.Name);
        }
        // having a plain word marks the common types, those lead their shelf and the rest stay in name order
        foreach (var shelf in shelves.Skip(1))
        {
            var known = shelf.Where(name => Plain.ContainsKey(name)).ToList();
            shelf.RemoveAll(known.Contains);
            shelf.InsertRange(0, known);
        }
        return shelves.Select(shelf => shelf.ToArray()).ToArray();
    }
}
