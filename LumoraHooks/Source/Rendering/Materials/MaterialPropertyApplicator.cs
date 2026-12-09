// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using System;
using Godot;
using Lumora.Core.Assets;

namespace Lumora.Godot.Hooks;

internal static class MaterialPropertyApplicator
{
    private static readonly ConcurrentDictionary<string, StringName> _names = new(StringComparer.Ordinal);
    private static readonly ConcurrentDictionary<(MaterialType Type, string Property), (StringName Param, StringName Use)> _mapped = new();
    private static readonly StringName UseAlbedoTexture = Name("use_albedo_texture");
    private static readonly ConditionalWeakTable<Shader, StringName[]> _uniformNames = new();

    private static StringName Name(string name) => _names.GetOrAdd(name, static n => new StringName(n));

    private static (StringName Param, StringName Use) Mapped(MaterialType materialType, string property)
        => _mapped.GetOrAdd((materialType, property), static key =>
        {
            string param = MapShaderProperty(key.Type, key.Property);
            return (Name(param), Name("use_" + param));
        });
    public static void Apply(Material? material, MaterialType materialType, string property, object value)
    {
        if (material is StandardMaterial3D standardMaterial)
        {
            ApplyStandard(standardMaterial, property, value);
        }
        else if (material is ShaderMaterial shaderMaterial)
        {
            ApplyShader(shaderMaterial, materialType, property, value);
        }
    }

    public static Material CloneWithBlock(Material material, MaterialType materialType, IReadOnlyDictionary<string, object> properties)
    {
        if (material == null)
        {
            return null!;
        }

        if (material is ShaderMaterial shaderMaterial)
        {
            if (shaderMaterial.Shader == null)
            {
                return material;
            }

            // fresh ShaderMaterial not Resource.Duplicate(false), godots duplicate calls material_set_param on the
            // clones RID which errors when that RID isnt bound yet, a canvas material assignment, common on
            // first-frame rebuilds ffs -xlinka
            var fresh = new ShaderMaterial
            {
                Shader = shaderMaterial.Shader,
                RenderPriority = shaderMaterial.RenderPriority,
                // carried over by hand since this clone is built from scratch not duplicated, without it a chained
                // pass like the toon outline gets lost when a property block clones the material -xlinka
                NextPass = shaderMaterial.NextPass,
            };
            CopyShaderParameters(shaderMaterial, fresh);
            foreach (var (property, value) in properties)
            {
                string mapped = property == "Texture" && materialType == MaterialType.Poiyomi ? "_MainTex" : property;
                Apply(fresh, materialType, mapped, value);
            }
            return fresh;
        }

        Material clone;
        try
        {
            clone = (material.Duplicate(false) as Material)!;
        }
        catch
        {
            return material;
        }

        if (clone == null)
        {
            return material;
        }

        foreach (var (property, value) in properties)
        {
            Apply(clone, materialType, property, value);
        }

        return clone;
    }

    private static void CopyShaderParameters(ShaderMaterial source, ShaderMaterial dest)
    {
        var shader = source.Shader;
        if (shader == null) return;

        foreach (var name in UniformNames(shader))
        {
            var value = source.GetShaderParameter(name);
            if (value.VariantType == Variant.Type.Nil) continue;
            dest.SetShaderParameter(name, value);
        }
    }

    // uniform names cached per shader, not per clone
    private static StringName[] UniformNames(Shader shader)
        => _uniformNames.GetValue(shader, static s =>
        {
            var names = new List<StringName>();
            using var uniforms = s.GetShaderUniformList();
            foreach (var entry in uniforms)
            {
                if (entry.VariantType != Variant.Type.Dictionary) continue;
                using var dict = entry.AsGodotDictionary();
                if (!dict.TryGetValue("name", out var nameVar)) continue;
                string name = nameVar.AsString();
                if (!string.IsNullOrEmpty(name))
                    names.Add(Name(name));
            }
            return names.ToArray();
        });

    public static void ApplyRenderPriority(Material material, int renderQueue)
    {
        if (material == null)
        {
            return;
        }

        // fallback for direct material use, Helio sets per-surface priorities from its own queue in
        // MeshRendererHookBase
        ApplyGodotRenderPriority(material, PriorityFor(renderQueue));
    }

    // godot pass priority is -128..127 so the queue bands fold onto it in order. below 1000 as is, up to 2500 opaque
    // draws first, 2500..3000 before the transparent default, 3000..4000 ten queues a step, 4000 up one a step so
    // overlays like laser cursor and tooltip stay apart
    // the shader picks the pass, past 2500 an opaque material gets a transparent copy in MaterialAssetHook -xlinka
    public static int PriorityFor(int renderQueue)
    {
        if (renderQueue < 0)
            return 0;
        if (renderQueue < 1000)
            return System.Math.Min(renderQueue, 127);
        if (renderQueue <= 2500)
            return -128;
        if (renderQueue < 3000)
            return -128 + (renderQueue - 2500) * 127 / 500;
        if (renderQueue < 4000)
            return (renderQueue - 3000) / 10;
        return System.Math.Min(100 + (renderQueue - 4000), 127);
    }

    public static bool WantsTransparentPass(int renderQueue) => renderQueue > 2500;

    // ONLY WHEN IT CHANGES. any render-priority write, same value too, re-files every instance using the material and
    // makes point and spot lights around those re-render shadows, christ -xlinka
    public static void ApplyGodotRenderPriority(Material material, int priority)
    {
        if (material == null)
        {
            return;
        }

        int clamped = System.Math.Clamp(priority, -128, 127);
        if (material.RenderPriority != clamped)
            material.RenderPriority = clamped;
    }

    public static Variant ToVariant(object value)
    {
        return value switch
        {
            float f => Variant.From(f),
            double d => Variant.From((float)d),
            int i => Variant.From(i),
            byte byteValue => Variant.From((int)byteValue),
            bool boolValue => Variant.From(boolValue),
            string s => Variant.From(s),
            Vector2 v2 => Variant.From(v2),
            Vector3 v3 => Variant.From(v3),
            Vector4 v4 => Variant.From(v4),
            Color c => Variant.From(c),
            Texture2D tex => Variant.From(tex),
            Texture layered => Variant.From(layered),
            Lumora.Core.Math.float2 f2 => Variant.From(new Vector2(f2.x, f2.y)),
            Lumora.Core.Math.float3 f3 => Variant.From(new Vector3(f3.x, f3.y, f3.z)),
            Lumora.Core.Math.float4 f4 => Variant.From(new Vector4(f4.x, f4.y, f4.z, f4.w)),
            Lumora.Core.Math.colorHDR hdr => Variant.From(new Color(hdr.r, hdr.g, hdr.b, hdr.a)),
            Lumora.Core.Math.int2 i2 => Variant.From(new Vector2I(i2.x, i2.y)),
            Lumora.Core.Math.int3 i3 => Variant.From(new Vector3I(i3.x, i3.y, i3.z)),
            Lumora.Core.Math.int4 i4 => Variant.From(new Vector4I(i4.x, i4.y, i4.z, i4.w)),
            // the renderer reads a mat2 off a Transform2D's two axes, a mat3 off a Basis and a mat4 off a Projection,
            // each column by column like ours
            Lumora.Core.Math.float2x2 m2 => Variant.From(new Transform2D(new Vector2(m2.c0.x, m2.c0.y), new Vector2(m2.c1.x, m2.c1.y), Vector2.Zero)),
            Lumora.Core.Math.float3x3 m3 => Variant.From(new Basis(new Vector3(m3.c0.x, m3.c0.y, m3.c0.z),
                new Vector3(m3.c1.x, m3.c1.y, m3.c1.z), new Vector3(m3.c2.x, m3.c2.y, m3.c2.z))),
            Lumora.Core.Math.float4x4 m4 => Variant.From(new Projection(new Vector4(m4.c0.x, m4.c0.y, m4.c0.z, m4.c0.w),
                new Vector4(m4.c1.x, m4.c1.y, m4.c1.z, m4.c1.w), new Vector4(m4.c2.x, m4.c2.y, m4.c2.z, m4.c2.w),
                new Vector4(m4.c3.x, m4.c3.y, m4.c3.z, m4.c3.w))),
            // uniform arrays, flat runs of numbers, colours kept as colours so they still get taken out of sRGB
            float[] numbers => Variant.From(numbers),
            int[] whole => Variant.From(whole),
            Lumora.Core.Math.colorHDR[] colours => Variant.From(Colours(colours)),
            global::Godot.Collections.Array pictures => Variant.From(pictures),
            _ => default
        };
    }

    private static Color[] Colours(Lumora.Core.Math.colorHDR[] colours)
    {
        var made = new Color[colours.Length];
        for (int i = 0; i < colours.Length; i++)
            made[i] = new Color(colours[i].r, colours[i].g, colours[i].b, colours[i].a);
        return made;
    }

    private static void ApplyStandard(StandardMaterial3D material, string property, object value)
    {
        switch (property)
        {
            case "TintColor":
            case "AlbedoColor":
                if (value is Color c) material.AlbedoColor = c;
                break;
            case "Texture":
            case "AlbedoTexture":
                material.AlbedoTexture = value as Texture2D;
                break;
            case "Metallic":
                // godot multiplies the scalar into the metallic map channel so a 0 scalar zeroes the whole bloody map
                // with a map present the map drives it alone, see MetallicMap, the scalar only applies without one -xlinka
                if (value is float metallic && material.MetallicTexture == null) material.Metallic = metallic;
                break;
            case "Smoothness":
                if (value is float smoothness && material.RoughnessTexture == null) material.Roughness = 1.0f - smoothness;
                break;
            case "MetallicMap":
                material.MetallicTexture = value as Texture2D;
                if (material.MetallicTexture != null)
                {
                    // glTF map is Occlusion(R)/Roughness(G)/Metallic(B), red picks up occlusion ~1.0 and goes fully
                    // metallic
                    // scalar factors set to 1 because Godot does scalar*channel. blue also fits a plain grayscale
                    // metalness map -xlinka
                    material.MetallicTextureChannel = BaseMaterial3D.TextureChannel.Blue;
                    material.Metallic = 1.0f;
                    material.RoughnessTexture = material.MetallicTexture;
                    material.RoughnessTextureChannel = BaseMaterial3D.TextureChannel.Green;
                    material.Roughness = 1.0f;
                }
                break;
            case "NormalMap":
                material.NormalEnabled = value != null;
                material.NormalTexture = value as Texture2D;
                break;
            case "NormalScale":
                if (value is float normalScale) material.NormalScale = normalScale;
                break;
            case "EmissiveColor":
                if (value is Color emission)
                {
                    bool hasEmission = emission.R > 0 || emission.G > 0 || emission.B > 0;
                    material.EmissionEnabled = hasEmission;
                    if (hasEmission)
                    {
                        // EmissiveColor is HDR so intensity above 1 goes in the energy multiplier, not clamped into
                        // LDR Emission -xlinka
                        float maxc = System.Math.Max(emission.R, System.Math.Max(emission.G, emission.B));
                        if (maxc > 1.0f)
                        {
                            material.Emission = new Color(emission.R / maxc, emission.G / maxc, emission.B / maxc);
                            material.EmissionEnergyMultiplier = maxc;
                        }
                        else
                        {
                            material.Emission = emission;
                            material.EmissionEnergyMultiplier = 1.0f;
                        }
                    }
                }
                break;
            case "EmissiveMap":
                material.EmissionTexture = value as Texture2D;
                material.EmissionEnabled = material.EmissionTexture != null;
                break;
            case "OcclusionMap":
                material.AOTexture = value as Texture2D;
                material.AOEnabled = material.AOTexture != null;
                break;
            case "AlphaCutoff":
                if (value is float alphaCutoff) material.AlphaScissorThreshold = alphaCutoff;
                break;
            case "TextureScale":
                if (value is Vector2 scale) material.Uv1Scale = new Vector3(scale.X, scale.Y, 1);
                break;
            case "TextureOffset":
                if (value is Vector2 offset) material.Uv1Offset = new Vector3(offset.X, offset.Y, 0);
                break;
            case "RenderQueue":
                if (value is int renderQueue) ApplyRenderPriority(material, renderQueue);
                if (value is float renderQueueFloat) ApplyRenderPriority(material, (int)renderQueueFloat);
                break;
        }
    }

    private static void ApplyShader(ShaderMaterial material, MaterialType materialType, string property, object value)
    {
        if (property == "RenderQueue")
        {
            if (value is int renderQueue) ApplyRenderPriority(material, renderQueue);
            if (value is float renderQueueFloat) ApplyRenderPriority(material, (int)renderQueueFloat);
            return;
        }

        // uniforms go by the shaders names verbatim, the name map would turn MyColor into a missing my_color
        // RenderQueue stays reserved as the render-priority channel
        if (materialType is MaterialType.Custom or MaterialType.Poiyomi)
        {
            // null texture clears its uniform so the shader falls back to its own default like hint_default_white
            // skipping the write leaves the last texture bound -xlinka
            if (value == null)
            {
                material.SetShaderParameter(Name(property), default(Variant));
                return;
            }
            Variant customValue = ToVariant(value);
            if (customValue.VariantType != Variant.Type.Nil)
                material.SetShaderParameter(Name(property), customValue);
            return;
        }

        var mapped = Mapped(materialType, property);

        if (value == null)
        {
            if (property is "Texture" or "AlbedoTexture")
            {
                material.SetShaderParameter(UseAlbedoTexture, false);
            }
            // a texture member gone null has to be pushed too or the shader keeps sampling the last one
            if (IsTextureMember(property))
                material.SetShaderParameter(mapped.Use, false);
            return;
        }

        Variant variantValue = ToVariant(value);
        if (variantValue.VariantType == Variant.Type.Nil)
        {
            return;
        }

        material.SetShaderParameter(mapped.Param, variantValue);
        if (property is "Texture" or "AlbedoTexture")
        {
            material.SetShaderParameter(UseAlbedoTexture, value is Texture2D);
        }

        // shader materials gate each map on a `use_<name>` bool, setting one a shader doesnt declare is harmless
        // keyed on the VALUE being a texture, ColorMask is a TEXTURE on four-way tint and an enum on channel-matrix, lovely -xlinka
        if (value is Texture2D)
            material.SetShaderParameter(mapped.Use, true);
    }

    private static bool IsTextureMember(string property)
        => property.EndsWith("Texture", StringComparison.Ordinal)
        || property.EndsWith("Map", StringComparison.Ordinal)
        || property.EndsWith("TextureRight", StringComparison.Ordinal)
        || property == "ColorMask";

    private static readonly ConcurrentDictionary<(MaterialType Type, string Property), string> _uniforms = new();

    internal static string UniformName(MaterialType materialType, string property)
        => materialType is MaterialType.Custom or MaterialType.Poiyomi ? property
            : _uniforms.GetOrAdd((materialType, property), static key => MapShaderProperty(key.Type, key.Property));

    private static string MapShaderProperty(MaterialType materialType, string property)
    {
        bool isUnlit = materialType is MaterialType.Unlit or MaterialType.UIUnlit or MaterialType.UIStencilWrite or MaterialType.UIStencilTest or MaterialType.UIText or MaterialType.UITextStencil or MaterialType.Text;
        bool isOverlay = materialType == MaterialType.UnlitOverlay;
        bool isMetaball = materialType == MaterialType.Metaball;
        bool isOverlayFresnel = materialType == MaterialType.FresnelOverlay;
        bool isFresnelLerp = materialType == MaterialType.FresnelBlend;

        return property switch
        {
            // overlay fresnel uses the overlay unlit's uv uniform names so both match on one slot
            "Texture" when isOverlayFresnel => "albedo_texture",
            "FrontTextureScale" when isOverlayFresnel => "front_uv_scale",
            "FrontTextureOffset" when isOverlayFresnel => "front_uv_offset",
            "BehindTextureScale" when isOverlayFresnel => "behind_uv_scale",
            "BehindTextureOffset" when isOverlayFresnel => "behind_uv_offset",
            // plain lerp reads as the operation, not the amount
            "Lerp" when isFresnelLerp => "lerp_amount",
            "FrontTintColor" when isOverlay => "front_color",
            "BehindTintColor" when isOverlay => "behind_color",
            "Texture" when isOverlay => "albedo_texture",
            "AlbedoTexture" when isOverlay => "albedo_texture",
            "FrontTextureScale" when isOverlay => "front_uv_scale",
            "FrontTextureOffset" when isOverlay => "front_uv_offset",
            "BehindTextureScale" when isOverlay => "behind_uv_scale",
            "BehindTextureOffset" when isOverlay => "behind_uv_offset",
            "UseVertexColor" when isOverlay => "use_vertex_color",
            "TintColor" when isUnlit => "albedo_color",
            "Texture" when materialType is MaterialType.ToonExtended or MaterialType.Panorama => "main_texture",
            "Texture" when materialType is MaterialType.LitFrontBack or MaterialType.LitFrontBackSpecular => "front_albedo_texture",
            "Texture" => "albedo_texture",
            "AlbedoColor" => "albedo_color",
            "AlbedoTexture" => "albedo_texture",
            "TextureScale" when isUnlit => "uv_scale",
            "TextureOffset" when isUnlit => "uv_offset",
            "AlphaCutoff" when isUnlit => "alpha_cutoff",
            "AlphaClip" when isUnlit => "alpha_clip",
            "UseVertexColor" when isUnlit => "use_vertex_color",
            "PixelRange" => "pixel_range",
            "UseMSDF" => "use_msdf",
            "RectClip" => "rect_clip",
            "ColorMask" => "color_mask",
            "StencilComparison" => "stencil_comparison",
            "StencilOperation" => "stencil_operation",
            "StencilID" => "stencil_id",
            "StencilWriteMask" => "stencil_write_mask",
            "StencilReadMask" => "stencil_read_mask",
            "ZWrite" => "z_write",
            "ZTest" => "z_test",
            "TintA" when isMetaball => "tint_a",
            "TintB" when isMetaball => "tint_b",
            "BlobRadius" when isMetaball => "blob_radius",
            "BlobSmoothness" when isMetaball => "blob_smoothness",
            "BlobCount" when isMetaball => "blob_count",
            "RiseSpeed" when isMetaball => "rise_speed",
            "VolumeExtents" when isMetaball => "volume_extents",
            "VolumeHeight" when isMetaball => "volume_height",
            "VolumeOffset" when isMetaball => "volume_offset",
            "RimStrength" when isMetaball => "rim_strength",
            "RimFalloff" when isMetaball => "rim_falloff",
            "FresnelPower" when isMetaball => "fresnel_power",
            "AlphaScale" when isMetaball => "alpha_scale",
            "EmissionStrength" when isMetaball => "emission_strength",
            "TimeScale" when isMetaball => "time_scale",
            _ => ToSnakeCase(property)
        };
    }

    private static string ToSnakeCase(string text)
    {
        if (string.IsNullOrEmpty(text))
        {
            return text;
        }

        var result = new System.Text.StringBuilder();
        result.Append(char.ToLowerInvariant(text[0]));

        for (int i = 1; i < text.Length; i++)
        {
            if (char.IsUpper(text[i]))
            {
                result.Append('_');
                result.Append(char.ToLowerInvariant(text[i]));
            }
            else
            {
                result.Append(text[i]);
            }
        }

        return result.ToString();
    }
}
