// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using Godot;
using Lumora.Core.Assets;
using Lumora.Core.Assets.Poiyomi;

namespace Lumora.Godot.Hooks;

// Only the supported PBS, unlit and Poiyomi bindings with plain UV0 and automatic mip selection may stream. Return the smaller tiling axis to preserve the finer stretched-axis demand. - xlinka
// Whole covers custom LOD, size queries, other UV sets, generated geometry and unsupported materials. - xlinka
internal static class TextureStreamRules
{
    public const float Whole = -1f;

    // the toons own explicit level and size reads from its bloody shader includes. masks the vertex stage samples at
    // level 0, ramps, LUTs, glyph atlases, the path map it fetches by level, decals at their own scale
    private static readonly HashSet<string> ToonKeepsWhole = new(StringComparer.Ordinal)
    {
        "_PathingMap", "_VertexManipulationHeightMask", "_VertexGlitchingMask", "_UzumoreMask", "_ParallaxInternalMap",
        "_OutlineMask", "_LookAtMask", "_DissolveNoiseTexture", "_DissolveDetailNoise", "_DepthBulgeMask",
        "_DecalTexture", "_DecalTexture1", "_DecalTexture2", "_DecalTexture3", "_GlitterTexture", "_TextGlyphs",
        "_MainGradationTex", "_PoiSkinLUT", "_SkinLUT", "_ToonRamp", "_ClothDFG", "_VideoGameboyRamp",
        "_VertexBasicsMask", "_VertexGlitchMap",
    };

    private static readonly string[] ToonMovesVertices =
    {
        "_VertexManipulationsEnabled", "_VertexLookAtEnabled", "_VertexGlitchingEnabled", "_EnableDepthBulge",
    };

    private static readonly string[] KeepsWholeWords = { "ramp", "cube", "lut", "sphere", "sky", "reflect", "pano" };

    public static float Tiling(MaterialType type, string? customSource, string property, IReadOnlyDictionary<string, object> staged)
    {
        if (KeepsWholeByName(property))
            return Whole;
        switch (type)
        {
            case MaterialType.PBS_Metallic:
            case MaterialType.PBS_Specular:
            case MaterialType.PBS_DualSided:
            case MaterialType.PBS_DualSidedSpecular:
            case MaterialType.PBS_VertexColor:
            case MaterialType.PBS_ColorMask:
                if (property == "AlbedoTexture" && Number(staged, "albedo_uv") != 0.0)
                    return Whole;
                if (property == "EmissiveMap" && Number(staged, "emissive_uv") != 0.0)
                    return Whole;
                return Pair(staged, property + "Scale")
                    ?? (property.StartsWith("Detail", StringComparison.Ordinal) ? Pair(staged, "DetailTextureScale") : null)
                    ?? Pair(staged, "TextureScale")
                    ?? 1f;

            case MaterialType.Unlit:
                // billboards make up their own quads and UVs in the vertex stage
                if (customSource != null && customSource.Contains("skip_vertex_transform", StringComparison.Ordinal))
                    return Whole;
                if (Number(staged, "PolarMapping") != 0.0 || Number(staged, "StereoTextureTransform") != 0.0)
                    return Whole;
                // a distorting offset map bends the lookup by more than the mesh says
                if (staged.TryGetValue("OffsetTexture", out var offset) && offset is Texture2D
                    && staged.TryGetValue("OffsetMagnitude", out var magnitude) && magnitude is Vector2 bend && bend != Vector2.Zero)
                    return Whole;
                if (property == "Texture" && Number(staged, "texture_uv") != 0.0)
                    return Whole;
                return Pair(staged, property + "Scale")
                    ?? (property.EndsWith("Texture", StringComparison.Ordinal) && property.Length > 7
                        ? Pair(staged, property.Substring(0, property.Length - 7) + "Scale") : null)
                    ?? Pair(staged, "TextureScale")
                    ?? 1f;

            case MaterialType.Poiyomi:
                // no UV selector of its own so its a ramp, a curve, a vertex mask, something read some other way
                if (!PoiyomiProperties.IsKnown(property + "UV") || ToonKeepsWhole.Contains(property))
                    return Whole;
                // Vertex displacement makes the mesh bounds unreliable for projected texture size. - xlinka
                foreach (var toggle in ToonMovesVertices)
                {
                    if (ToonNumber(staged, toggle) != 0.0)
                        return Whole;
                }
                if (ToonNumber(staged, property + "UV") != 0.0)
                    return Whole;
                // pixel mode snaps to its texel grid and alpha to coverage scales by its mip, both read its size
                if (property == "_MainTex" && (ToonNumber(staged, "_MainPixelMode") >= 0.5 || ToonNumber(staged, "_AlphaToCoverage") >= 0.5))
                    return Whole;
                return Quad(staged, property + "_ST") ?? ToonDefaultTiling(property + "_ST");

            default:
                return Whole;
        }
    }

    // matcaps are view lookups, their masks are plain maps
    private static bool KeepsWholeByName(string property)
    {
        var name = property.ToLowerInvariant();
        if (name.Contains("matcap", StringComparison.Ordinal) && !name.Contains("mask", StringComparison.Ordinal))
            return true;
        foreach (var word in KeepsWholeWords)
        {
            if (name.Contains(word, StringComparison.Ordinal))
                return true;
        }
        return false;
    }

    private static double Number(IReadOnlyDictionary<string, object> staged, string name)
        => staged.TryGetValue(name, out var value) ? AsNumber(value) : 0.0;

    // a toon value the material leaves alone is the shader's own default
    private static double ToonNumber(IReadOnlyDictionary<string, object> staged, string name)
    {
        if (staged.TryGetValue(name, out var value))
            return AsNumber(value);
        return PoiyomiProperties.TryGet(name, out var property) ? property.Default.x : 0.0;
    }

    private static double AsNumber(object? value) => value switch
    {
        float f => f,
        double d => d,
        int i => i,
        bool b => b ? 1.0 : 0.0,
        _ => 0.0,
    };

    private static float? Pair(IReadOnlyDictionary<string, object> staged, string name)
        => staged.TryGetValue(name, out var value) && value is Vector2 v ? Smaller(v.X, v.Y) : null;

    private static float? Quad(IReadOnlyDictionary<string, object> staged, string name)
        => staged.TryGetValue(name, out var value) && value is Vector4 v ? Smaller(v.X, v.Y) : null;

    private static float ToonDefaultTiling(string name)
        => PoiyomiProperties.TryGet(name, out var property) ? Smaller(property.Default.x, property.Default.y) : 1f;

    private static float Smaller(float x, float y)
    {
        float a = MathF.Min(MathF.Abs(x), MathF.Abs(y));
        return float.IsFinite(a) ? a : Whole;
    }
}
