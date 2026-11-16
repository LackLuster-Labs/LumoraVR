// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;

namespace Lumora.Core.Scripting;

// resolve exact member names before case-insensitive names and material aliases with first match winning - xlinka
internal static class MaterialFieldNames
{
    private static readonly string[] Main = { "AlbedoColor", "TintColor", "Color" };
    private static readonly string[] Glow = { "EmissiveColor", "EmissionColor" };
    private static readonly string[] Picture = { "AlbedoTexture", "Texture" };
    private static readonly string[] Normal = { "NormalMap" };
    private static readonly string[] GlowMap = { "EmissiveMap", "EmissionMap" };
    private static readonly string[] Smooth = { "Smoothness", "Glossiness" };
    private static readonly string[] Cutoff = { "AlphaCutoff", "AlphaClip" };

    private static readonly Dictionary<string, string[]> FileNames = new(StringComparer.OrdinalIgnoreCase)
    {
        ["_Color"] = Main,
        ["_BaseColor"] = Main,
        ["_MainColor"] = Main,
        ["_TintColor"] = Main,
        ["_EmissionColor"] = Glow,
        ["_EmissiveColor"] = Glow,
        ["_MainTex"] = Picture,
        ["_BaseMap"] = Picture,
        ["_BaseColorMap"] = Picture,
        ["_BumpMap"] = Normal,
        ["_NormalMap"] = Normal,
        ["_EmissionMap"] = GlowMap,
        ["_Glossiness"] = Smooth,
        ["_Smoothness"] = Smooth,
        ["_Metallic"] = new[] { "Metallic" },
        ["_Cutoff"] = Cutoff,
        ["_BumpScale"] = new[] { "NormalScale" },
        ["_MetallicGlossMap"] = new[] { "MetallicMap", "MetallicGlossMap" },
        ["_OcclusionMap"] = new[] { "OcclusionMap" },
    };

    // the member's index on the material, -1 when it has none by that name
    public static int Find(Lumora.Core.Component material, string? name)
    {
        if (string.IsNullOrWhiteSpace(name))
            return -1;
        int index = ScriptComponents.Find(material, name);
        if (index >= 0)
            return index;
        for (int i = 0; i < material.SyncMemberCount; i++)
        {
            if (string.Equals(material.GetSyncMemberName(i), name, StringComparison.OrdinalIgnoreCase))
                return i;
        }
        if (!FileNames.TryGetValue(name, out var members))
            return -1;
        foreach (var member in members)
        {
            index = ScriptComponents.Find(material, member);
            if (index >= 0)
                return index;
        }
        return -1;
    }
}
