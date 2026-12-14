// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using System.Text.RegularExpressions;
using Lumora.Core.Assets.Poiyomi;

namespace Lumora.Core.Assets.Interop.Unity;

// locked animated properties use <name>_<suffix> while material files retain both names
// resolve renamed animation targets back to the original property - xlinka
public static class PoiyomiLockedNames
{
    private static readonly ConditionalWeakTable<MaterialProvider, Dictionary<string, string>> _byMaterial = new();
    private static readonly ConditionalWeakTable<MaterialProvider, string> _suffixes = new();
    private static readonly Regex NotSuffix = new("[^0-9a-zA-Z_]", RegexOptions.Compiled);

    // renamed -> original for one .mat, empty if it was never locked with renames
    public static Dictionary<string, string> Renames(UnityMaterialData data)
    {
        var renames = new Dictionary<string, string>(StringComparer.Ordinal);
        string? suffix = null;
        foreach (var (tag, value) in data.Tags)
        {
            if (value != "2" || !tag.EndsWith("Animated", StringComparison.Ordinal) || tag.Length <= "Animated".Length)
                continue;
            suffix ??= Suffix(data);
            if (suffix.Length == 0)
                break;
            string original = tag[..^"Animated".Length];
            renames[original + "_" + suffix] = original;
        }
        return renames;
    }

    public static string Suffix(UnityMaterialData data)
        => data.Tags.TryGetValue("thry_rename_suffix", out var tagged) && !string.IsNullOrEmpty(tagged)
            ? tagged
            : NotSuffix.Replace(data.Name.Trim(), "");

    public static string Original(MaterialProvider? material, string property)
    {
        if (material != null && _byMaterial.TryGetValue(material, out var renames) && renames.TryGetValue(property, out var original))
            return original;
        if (material is not PoiyomiMaterial || PoiyomiProperties.IsKnown(property))
            return property;
        for (int at = property.LastIndexOf('_'); at > 1; at = property.LastIndexOf('_', at - 1))
        {
            var head = property[..at];
            if (PoiyomiProperties.IsKnown(head))
                return head;
        }
        return property;
    }

    // a clip on a multi-material renderer hits all of them, a locked name only applies to the material whose shader
    // has it
    // read as the plain property it would hide another materials clothes or skin
    public static bool NamesAnother(MaterialProvider? material, string property)
    {
        if (material is not PoiyomiMaterial || PoiyomiProperties.IsKnown(property) || !_suffixes.TryGetValue(material, out var own))
            return false;
        if (_byMaterial.TryGetValue(material, out var renames) && renames.ContainsKey(property))
            return false;
        for (int at = property.LastIndexOf('_'); at > 1; at = property.LastIndexOf('_', at - 1))
        {
            if (PoiyomiProperties.IsKnown(property[..at]))
                return !string.Equals(property[(at + 1)..], own, StringComparison.Ordinal);
        }
        return false;
    }

    internal static void Remember(MaterialProvider material, Dictionary<string, string> renames, string suffix)
    {
        if (renames.Count > 0)
            _byMaterial.AddOrUpdate(material, renames);
        if (suffix.Length > 0)
            _suffixes.AddOrUpdate(material, suffix);
    }

    internal static void Share(MaterialProvider copy, MaterialProvider source)
    {
        if (_byMaterial.TryGetValue(source, out var renames))
            _byMaterial.AddOrUpdate(copy, renames);
        if (_suffixes.TryGetValue(source, out var suffix))
            _suffixes.AddOrUpdate(copy, suffix);
    }
}
