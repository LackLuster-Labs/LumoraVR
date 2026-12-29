// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using Lumora.Core.Components;
using Lumora.Core.Math;

namespace Lumora.Core.Assets.Interop.Unity;

internal static class UnityWorldMaterials
{
    // HiddenUnlessOwn stays transparent unless its own shader converts - xlinka
    private enum Look { TopCover, Foliage, Triplanar, Water, Glass, Unlit, UnlitBlend, Hidden, HiddenUnlessOwn }

    private static Look? LookOf(string? shader)
    {
        var name = (shader ?? "").ToLowerInvariant();
        if (name.Length == 0)
            return null;
        if (name.Contains("triplanar"))
            return Look.Triplanar;
        if (name.Contains("/water"))
            return Look.Water;
        if (name.Contains("/glass"))
            return Look.Glass;
        if (name.Contains("coverage"))
            return Look.TopCover;
        if (name.Contains("foliage"))
            return Look.Foliage;
        if (name.Contains("ghost balls") || name.Contains("scrolling"))
            return Look.UnlitBlend;
        if (name.Contains("mirror") || name.Contains("screenspace") || name.Contains("vignette") || name.Contains("fog sheet"))
            return Look.Hidden;
        if (name.Contains("sunshaft"))
            return Look.HiddenUnlessOwn;
        if (name.Contains("switchshader"))
            return Look.Unlit;
        return null;
    }

    // a world shader one of our own looks stands for, so its own shader is never tried
    public static bool HasLook(string? shader) => LookOf(shader) is { } look && look != Look.HiddenUnlessOwn;

    // only a shader with an unknown name or none falls back on what its saved values look like
    public static UnityShaderFamily Family(UnityMaterialData mat, string? shader, UnityShaderFamily identified)
    {
        if (string.IsNullOrEmpty(shader))
            return identified;
        var name = shader.ToLowerInvariant();
        if (name.Contains("poiyomi"))
            return UnityShaderFamily.Poiyomi;
        if (name.Contains("/unlit") || name.StartsWith("unlit/", StringComparison.Ordinal) || name.StartsWith("particles/", StringComparison.Ordinal))
            return UnityShaderFamily.Unlit;
        if (name.StartsWith("standard (specular", StringComparison.Ordinal))
            return UnityShaderFamily.StandardSpecular;
        if (identified is UnityShaderFamily.Poiyomi or UnityShaderFamily.LilToon or UnityShaderFamily.MToon or UnityShaderFamily.UnityChanToon
            or UnityShaderFamily.Unknown or UnityShaderFamily.StandardSpecular)
            return UnityShaderFamily.Standard;
        return identified;
    }

    public static IEnumerable<(string Guid, bool Normal)> ExtraTextures(UnityMaterialData mat, string? shader)
    {
        var look = LookOf(shader);
        if (look == Look.Water && mat.Texture("_NormalMap0", "_NormalMap", "_WaveNormalMap") is { Guid: { } normal })
            yield return (normal, true);
        if (look == Look.TopCover)
        {
            if (mat.Texture("_Objectalbedo") is { Guid: { } albedo })
                yield return (albedo, false);
            if (mat.Texture("_Objectnormals") is { Guid: { } objectNormal })
                yield return (objectNormal, true);
            if (mat.Texture("_CoverageAlbedo") is { Guid: { } cover })
                yield return (cover, false);
            if (mat.Texture("_CoverageNormals") is { Guid: { } coverNormal })
                yield return (coverNormal, true);
            if (mat.Texture("_Globalalbedo") is { Guid: { } grain })
                yield return (grain, false);
        }
    }

    // everything a build reads except the name, that only labels the slot
    // textures count by content and sampling, so two files pointing at copies of one image still match
    public static string SameLookKey(UnityMaterialData mat, UnityShaderFamily family, string? shader, IReadOnlyDictionary<string, UnityTextureRef> textures)
    {
        var key = new StringBuilder();
        key.Append(family).Append('|').Append(shader).Append('|').Append(mat.Shader.Guid).Append('|').Append(mat.Shader.FileId).Append('|').Append(mat.RenderQueue);
        void Words(string label, IEnumerable<string> words)
        {
            key.Append('|').Append(label);
            foreach (var word in words.OrderBy(w => w, StringComparer.Ordinal))
                key.Append(' ').Append(word);
        }
        Words("keywords", mat.Keywords);
        Words("valid", mat.ValidKeywords);
        Words("off", mat.DisabledPasses);
        foreach (var (name, value) in mat.Tags.OrderBy(p => p.Key, StringComparer.Ordinal))
            key.Append("|tag ").Append(name).Append('=').Append(value);
        foreach (var (name, value) in mat.Floats.OrderBy(p => p.Key, StringComparer.Ordinal))
            key.Append("|float ").Append(name).Append('=').Append(Number(value));
        foreach (var (name, value) in mat.Colors.OrderBy(p => p.Key, StringComparer.Ordinal))
            key.Append("|color ").Append(name).Append('=').Append(Number(value.r)).Append(',').Append(Number(value.g)).Append(',').Append(Number(value.b)).Append(',').Append(Number(value.a));
        foreach (var (name, slot) in mat.Textures.OrderBy(p => p.Key, StringComparer.Ordinal))
        {
            key.Append("|texture ").Append(name).Append('=').Append(Number(slot.Scale.x)).Append(',').Append(Number(slot.Scale.y)).Append(',').Append(Number(slot.Offset.x)).Append(',').Append(Number(slot.Offset.y)).Append(',');
            if (slot.Guid != null && textures.TryGetValue(slot.Guid, out var image))
                key.Append(image.Uri.OriginalString).Append(',').Append(image.NormalMap).Append(',').Append(image.Linear).Append(',').Append(image.WrapU).Append(',').Append(image.WrapV).Append(',').Append(image.Mipmaps);
            else
                key.Append(slot.Guid);
        }
        return key.ToString();
    }

    private static string Number(float value) => value.ToString("R", CultureInfo.InvariantCulture);

    public static MaterialProvider Build(Slot holder, UnityMaterialData mat, UnityShaderFamily family, IReadOnlyDictionary<string, UnityTextureRef> textures,
        IReadOnlyDictionary<string, Uri>? cubemaps, string? shader, ISet<string> approximated)
    {
        var look = LookOf(shader);
        if (look == Look.HiddenUnlessOwn && mat.OwnShader is { Converted: true })
            look = null;
        if (look == null)
        {
            if (!IsFaithful(shader) && mat.OwnShader is not { Converted: true })
                approximated.Add(string.IsNullOrEmpty(shader) ? mat.Name : shader!);
            return UnityMaterialBuilder.Build(holder, mat, family, textures, cubemaps, shader);
        }
        approximated.Add(shader!);
        var slot = holder.AddSlot(string.IsNullOrEmpty(mat.Name) ? "Material" : mat.Name);
        ImageProvider? Texture(UnityTextureSlot? source)
        {
            if (source?.Guid is not { } guid || !textures.TryGetValue(guid, out var tex))
                return null;
            var provider = slot.AttachComponent<ImageProvider>();
            provider.URL.Value = tex.Uri;
            if (tex.NormalMap)
                provider.TreatAsNormalMap.Value = true;
            provider.WrapModeU.Value = tex.WrapU;
            provider.WrapModeV.Value = tex.WrapV;
            UnityMaterialBuilder.Label(provider, tex);
            return provider;
        }
        var main = mat.Texture("_MainTex", "_BaseMap", "_BaseColorMap");
        var tint = mat.FirstColor("_Color", "_BaseColor", "_TintColor") ?? new color(1f, 1f, 1f, 1f);
        switch (look.Value)
        {
            case Look.Foliage:
                {
                    // opaque trunks share the shader, only real cutouts get the two sided cut
                    if (!UnityMaterialBuilder.IsCutout(mat, family, shader))
                        break;
                    var leaf = slot.AttachComponent<LitFoliageMaterial>();
                    leaf.BaseColor.Value = new colorHDR(tint.r, tint.g, tint.b, 1f);
                    leaf.BaseTexture.Target = Texture(main)!;
                    if (main is { } a)
                    {
                        leaf.Tiling.Value = a.Scale;
                        leaf.TilingOffset.Value = a.Offset;
                    }
                    leaf.NormalTexture.Target = Texture(mat.Texture("_BumpMap", "_NormalMap"))!;
                    leaf.NormalStrength.Value = mat.FirstFloat("_BumpScale", "_NormalScale") ?? 1f;
                    leaf.Smoothness.Value = System.Math.Clamp(mat.Float("_Glossiness", 0.1f), 0f, 1f);
                    leaf.AlphaCutoff.Value = mat.Float("_Cutoff", 0.5f);
                    leaf.FlipBackNormals.Value = mat.Float("_BackfaceNormals", 0f) != 0f;
                    return leaf;
                }
            case Look.TopCover:
                {
                    var cover = slot.AttachComponent<LitTopCoverMaterial>();
                    var objectColor = mat.FirstColor("_ObjectColor", "_Color") ?? new color(1f, 1f, 1f, 1f);
                    cover.BaseColor.Value = new colorHDR(objectColor.r, objectColor.g, objectColor.b, 1f);
                    cover.BaseTexture.Target = Texture(mat.Texture("_Objectalbedo", "_MainTex"))!;
                    cover.NormalTexture.Target = Texture(mat.Texture("_Objectnormals", "_BumpMap"))!;
                    // called roughness but its fucking smoothness, the shader multiplies its gloss by it
                    cover.Smoothness.Value = System.Math.Clamp(mat.Float("_Roughness", 0.25f), 0f, 1f);
                    cover.CoverTexture.Target = Texture(mat.Texture("_CoverageAlbedo"))!;
                    cover.CoverNormalTexture.Target = Texture(mat.Texture("_CoverageNormals"))!;
                    cover.CoverTiling.Value = mat.Float("_CoverageTiling", 8f);
                    cover.CoverAmount.Value = System.Math.Clamp(mat.Float("_CoverageAmount", 1f), 0f, 1f);
                    cover.GrainTexture.Target = Texture(mat.Texture("_Globalalbedo"))!;
                    cover.GrainTiling.Value = mat.Float("_Globaltiling", 0.2f);
                    return cover;
                }
            case Look.Triplanar:
                {
                    var tri = slot.AttachComponent<LitTriplanarSurfaceMaterial>();
                    tri.BaseColor.Value = new colorHDR(tint.r, tint.g, tint.b, 1f);
                    tri.BaseTexture.Target = Texture(main)!;
                    // tiles per metre, per axis in the project, one scale here
                    float tiles = mat.Float("_tiles0x", 0f);
                    var scale = main?.Scale ?? float2.One;
                    if (tiles > 0f)
                        scale = new float2(tiles * scale.x, tiles * scale.y);
                    tri.Tiling.Value = scale;
                    tri.NormalTexture.Target = Texture(mat.Texture("_BumpMap", "_NormalMap"))!;
                    tri.NormalStrength.Value = mat.FirstFloat("_BumpScale", "_NormalScale") ?? 1f;
                    tri.OcclusionTexture.Target = Texture(mat.Texture("_OcclusionMap"))!;
                    tri.MetallicTexture.Target = Texture(mat.Texture("_MetallicGlossMap"))!;
                    tri.Metallic.Value = System.Math.Clamp(mat.Float("_Metallic", 0f), 0f, 1f);
                    tri.Smoothness.Value = System.Math.Clamp(mat.Float("_Glossiness", 0.5f), 0f, 1f);
                    return tri;
                }
            case Look.Water:
                {
                    var water = slot.AttachComponent<LitMaterial>();
                    var deep = mat.FirstColor("_FogTint", "_BaseColor", "_Color") ?? new color(0.1f, 0.3f, 0.4f, 1f);
                    water.BaseColor.Value = new colorHDR(deep.r, deep.g, deep.b, 0.85f);
                    water.Metallic.Value = 0f;
                    water.Smoothness.Value = 0.92f;
                    water.NormalTexture.Target = Texture(mat.Texture("_NormalMap0", "_NormalMap", "_WaveNormalMap"))!;
                    water.NormalStrength.Value = 0.35f;
                    var waveScale = mat.Texture("_NormalMap0", "_NormalMap", "_WaveNormalMap")?.Scale ?? float2.One;
                    water.Tiling.Value = new float2(waveScale.x * 8f, waveScale.y * 8f);
                    water.BlendMode.Value = BlendMode.Alpha;
                    water.Culling.Value = Culling.None;
                    return water;
                }
            case Look.Glass:
                {
                    var glass = slot.AttachComponent<LitMaterial>();
                    glass.BaseColor.Value = new colorHDR(tint.r, tint.g, tint.b, 0.18f);
                    glass.Smoothness.Value = 0.95f;
                    glass.BlendMode.Value = BlendMode.Transparent;
                    return glass;
                }
            case Look.Hidden:
            case Look.HiddenUnlessOwn:
                {
                    // drawn by a script or screen effect that's gone, a clear surface is the honest stand-in
                    var clear = slot.AttachComponent<UnlitMaterial>();
                    clear.BaseColor.Value = new colorHDR(1f, 1f, 1f, 0f);
                    clear.BlendMode.Value = BlendMode.Alpha;
                    return clear;
                }
            case Look.Unlit:
            case Look.UnlitBlend:
                {
                    var unlit = slot.AttachComponent<UnlitMaterial>();
                    float alpha = look == Look.UnlitBlend ? System.Math.Clamp(tint.a, 0.05f, 0.5f) : tint.a;
                    unlit.BaseColor.Value = new colorHDR(tint.r, tint.g, tint.b, alpha);
                    unlit.BaseTexture.Target = Texture(main)!;
                    unlit.BlendMode.Value = look == Look.UnlitBlend ? BlendMode.Alpha : BlendMode.Opaque;
                    return unlit;
                }
        }
        slot.Destroy();
        return UnityMaterialBuilder.Build(holder, mat, family, textures, cubemaps, shader);
    }

    // shaders that read the same maps as our PBS, extras don't change what the surface is
    private static bool IsFaithful(string? shader)
    {
        var name = (shader ?? "").ToLowerInvariant();
        return name is "standard" or "standard (specular setup)" or "autodesk interactive" || name.StartsWith("unlit/", StringComparison.Ordinal)
            || name.StartsWith("particles/", StringComparison.Ordinal) || name.Contains("/particles/") || name.Contains("standard lite") || name.Contains("poiyomi");
    }
}
