// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using System.Text.RegularExpressions;

namespace Lumora.Core.Assets.Interop.Unity;

// materials keep properties of past shaders, ffs, so only the set shared across materials is this shaders. needs two -xlinka
public static class UnityShaderFingerprint
{
    private static readonly Regex ShaderGuid = new(@"guid:\s*'?([0-9a-fA-F]{32})", RegexOptions.Compiled);

    private sealed class Cache
    {
        // material keys by shader guid
        public Dictionary<string, List<string>>? ByShader;
        public readonly Dictionary<string, UnityMaterialData?> Common = new(StringComparer.OrdinalIgnoreCase);
    }

    private static readonly ConditionalWeakTable<UnityPackageArchive, Cache> _caches = new();

    public static UnityMaterialData? Common(UnityPackageArchive archive, string shaderGuid)
    {
        var cache = _caches.GetValue(archive, _ => new Cache());
        lock (cache)
        {
            if (cache.Common.TryGetValue(shaderGuid, out var known))
                return known;
            cache.ByShader ??= Group(archive);
            UnityMaterialData? common = null;
            if (cache.ByShader.TryGetValue(shaderGuid, out var mats) && mats.Count >= 2)
            {
                var all = new List<UnityMaterialData>();
                foreach (var key in mats)
                    if (UnityMaterialData.Parse(archive.ObjectText(key)) is { } data)
                        all.Add(data);
                if (all.Count >= 2)
                    common = Intersect(all);
            }
            cache.Common[shaderGuid] = common;
            return common;
        }
    }

    private static Dictionary<string, List<string>> Group(UnityPackageArchive archive)
    {
        var groups = new Dictionary<string, List<string>>(StringComparer.OrdinalIgnoreCase);
        void Add(string key, string? text)
        {
            if (text == null)
                return;
            int at = text.IndexOf("m_Shader:", StringComparison.Ordinal);
            if (at < 0)
                return;
            var match = ShaderGuid.Match(text, at, System.Math.Min(240, text.Length - at));
            if (!match.Success)
                return;
            var guid = match.Groups[1].Value;
            if (!groups.TryGetValue(guid, out var list))
                groups[guid] = list = new List<string>();
            list.Add(key);
        }
        foreach (var asset in archive.OfExtension(".mat"))
            Add(asset.Guid, archive.ObjectText(asset, 0));
        // a bake keeps its materials inside asset files
        foreach (var asset in archive.OfExtension(".asset"))
            if (archive.Index(asset) is { CanRead: true } index)
                foreach (var entry in index.Objects)
                    if (entry.ClassId == 21 && UnityRef.KeyOf(asset.Guid, entry.FileId, 2) is { } key)
                        Add(key, archive.ObjectText(key));
        return groups;
    }

    private static UnityMaterialData Intersect(List<UnityMaterialData> all)
    {
        var first = all[0];
        var common = new UnityMaterialData { Name = first.Name, Shader = first.Shader };
        foreach (var (name, value) in first.Floats)
            if (all.TrueForAll(m => m.Floats.ContainsKey(name)))
                common.Floats[name] = value;
        foreach (var (name, value) in first.Colors)
            if (all.TrueForAll(m => m.Colors.ContainsKey(name)))
                common.Colors[name] = value;
        foreach (var (name, value) in first.Textures)
            if (all.TrueForAll(m => m.Textures.ContainsKey(name)))
                common.Textures[name] = value;
        return common;
    }
}
