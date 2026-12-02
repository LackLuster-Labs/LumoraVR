// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Text;

namespace Lumora.Core.Assets;

public static class LitSurfaceSource
{
    public static BlendMode BlendFor(AlphaHandling alpha) => alpha switch
    {
        AlphaHandling.AlphaClip => BlendMode.Cutout,
        AlphaHandling.AlphaBlend => BlendMode.Transparent,
        _ => BlendMode.Opaque
    };

    public static bool IsBlended(BlendMode blend) => blend is BlendMode.Alpha or BlendMode.Transparent
        or BlendMode.Additive or BlendMode.Multiply;

    public static string Build(in LitSurfaceVariant variant) => Build(variant, variant.Culling);

    // a double sided blended surface is two passes, back faces then front, so they never sort against each other
    public static string Build(in LitSurfaceVariant variant, Culling culling)
    {
        bool blended = IsBlended(variant.Blend);
        var sb = new StringBuilder(320);
        sb.Append("shader_type spatial;\nrender_mode ");
        sb.Append(variant.Blend switch
        {
            BlendMode.Transparent => "blend_premul_alpha",
            BlendMode.Additive => "blend_add",
            BlendMode.Multiply => "blend_mul",
            _ => "blend_mix",
        });

        // blended surface writes no depth by default, with ZWrite on depth goes first so own faces sort and later
        // draws are hidden
        string depth = variant.ZWrite switch
        {
            ZWrite.On => blended ? "depth_prepass_alpha" : string.Empty,
            ZWrite.Off => "depth_draw_never",
            _ => blended ? "depth_draw_never" : string.Empty,
        };
        if (depth.Length > 0)
            sb.Append(", ").Append(depth);

        // of course godot only does normal, inverted or off for the depth test, Equal and NotEqual have no equivalent so
        // they keep the normal test - xlinka
        string test = variant.ZTest switch
        {
            ZTest.Always or ZTest.Disabled => "depth_test_disabled",
            ZTest.Greater or ZTest.GreaterOrEqual => "depth_test_inverted",
            _ => string.Empty,
        };
        if (test.Length > 0)
            sb.Append(", ").Append(test);
        sb.Append(", ").Append(CullMode(culling)).Append(";\n");

        if (variant.Specular)
            sb.Append("#define PBS_SPECULAR\n");
        if (blended)
            sb.Append("#define TRANSPARENT_PASS\n");
        if (variant.Blend == BlendMode.Transparent)
            sb.Append("#define PREMULTIPLIED\n");
        if (variant.Blend == BlendMode.Cutout)
            sb.Append("#define ALPHA_CLIP\n");
        if (variant.ZTest == ZTest.Never)
            sb.Append("#define ZTEST_NEVER\n");
        if (variant.DepthOffset)
            sb.Append("#define DEPTH_OFFSET\n");

        var features = variant.Features;
        Define(sb, features, LitSurfaceFeatures.Rim, "PBS_RIM");
        Define(sb, features, LitSurfaceFeatures.Intersect, "PBS_INTERSECT");
        Define(sb, features, LitSurfaceFeatures.VertexAlbedo, "PBS_VERTEX_ALBEDO");
        Define(sb, features, LitSurfaceFeatures.VertexEmissive, "PBS_VERTEX_EMISSIVE");
        Define(sb, features, LitSurfaceFeatures.VertexReflectance, "PBS_VERTEX_REFLECTANCE");
        Define(sb, features, LitSurfaceFeatures.Triplanar, "PBS_TRIPLANAR");

        sb.Append("#include \"res://Shaders/").Append(variant.Body).Append(".gdshaderinc\"\n");
        return sb.ToString();
    }

    private static void Define(StringBuilder sb, LitSurfaceFeatures features, LitSurfaceFeatures feature, string name)
    {
        if ((features & feature) != 0)
            sb.Append("#define ").Append(name).Append('\n');
    }

    public static string CullMode(Culling culling) => culling switch
    {
        Culling.Front => "cull_front",
        Culling.None => "cull_disabled",
        _ => "cull_back"
    };
}
