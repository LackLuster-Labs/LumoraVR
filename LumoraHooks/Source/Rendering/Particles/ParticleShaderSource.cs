// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Lumora.Core.Components;

namespace Lumora.Godot.Hooks.Particles;

public readonly record struct ParticleShaderVariant(ParticleDrawShape Shape, ParticleBlendMode Blend, bool Lit, bool Soft, bool DoubleSided)
{
    // blend mode, lighting and depth are pipeline state Godot fixes at compile time, everything else is a uniform -xlinka
    public int Key => (int)Shape | ((int)Blend << 1) | (Lit ? 1 << 4 : 0) | (Soft ? 1 << 5 : 0) | (DoubleSided ? 1 << 6 : 0);

    public bool Transparent => Blend is not (ParticleBlendMode.Opaque or ParticleBlendMode.Cutout);

    // soft edges only for blended quads. every renderer has the depth texture, mobile and compatibility copy it out
    // for the frames a soft quad is on screen, so only systems asking for SoftEdge pay -xlinka
    public static ParticleShaderVariant For(ParticleDrawShape shape, ParticleBlendMode blend, bool lit, bool softWanted, bool doubleSided)
    {
        bool quad = shape == ParticleDrawShape.Quad;
        bool blended = blend is not (ParticleBlendMode.Opaque or ParticleBlendMode.Cutout);
        return new ParticleShaderVariant(shape, blend, lit, quad && blended && softWanted, !quad && doubleSided);
    }
}

public static class ParticleShaderSource
{
    public const string Include = "res://Shaders/EngineParticleRenderer.gdshaderinc";

    public static string Compose(in ParticleShaderVariant variant)
    {
        bool quad = variant.Shape == ParticleDrawShape.Quad;
        string blend = variant.Blend switch
        {
            ParticleBlendMode.Additive => "blend_add",
            ParticleBlendMode.Multiply => "blend_mul",
            ParticleBlendMode.Premultiplied => "blend_premul_alpha",
            _ => "blend_mix",
        };
        string depth = variant.Transparent ? "depth_draw_never" : "depth_draw_opaque";
        string cull = quad || variant.DoubleSided ? "cull_disabled" : "cull_back";
        string lighting = !variant.Lit ? ", unshaded" : quad ? ", diffuse_lambert_wrap, specular_disabled" : string.Empty;

        string defines = string.Empty;
        if (!quad)
            defines += "#define PR_MESH\n";
        if (variant.Lit)
            defines += "#define PR_LIT\n";
        if (variant.Soft)
            defines += "#define PR_SOFT\n";
        defines += variant.Blend switch
        {
            ParticleBlendMode.Opaque => "#define PR_OPAQUE\n",
            ParticleBlendMode.Cutout => "#define PR_CUTOUT\n",
            ParticleBlendMode.Multiply => "#define PR_MULTIPLY\n",
            ParticleBlendMode.Premultiplied => "#define PR_PREMUL\n",
            _ => string.Empty,
        };

        return $"shader_type spatial;\nrender_mode {blend}, {depth}, {cull}{lighting};\n{defines}#include \"{Include}\"\n";
    }

    public const string PointsInclude = "res://Shaders/EngineParticlePoints.gdshaderinc";

    // points are never lit, no faces to cull, blend is the only pipeline state that varies
    public static string ComposePoints(ParticleBlendMode blendMode)
    {
        string blend = blendMode switch
        {
            ParticleBlendMode.Additive => "blend_add",
            ParticleBlendMode.Multiply => "blend_mul",
            ParticleBlendMode.Premultiplied => "blend_premul_alpha",
            _ => "blend_mix",
        };
        bool transparent = blendMode is not (ParticleBlendMode.Opaque or ParticleBlendMode.Cutout);
        string depth = transparent ? "depth_draw_never" : "depth_draw_opaque";
        string defines = blendMode switch
        {
            ParticleBlendMode.Opaque => "#define PR_OPAQUE\n",
            ParticleBlendMode.Cutout => "#define PR_CUTOUT\n",
            ParticleBlendMode.Multiply => "#define PR_MULTIPLY\n",
            ParticleBlendMode.Premultiplied => "#define PR_PREMUL\n",
            _ => string.Empty,
        };
        return $"shader_type spatial;\nrender_mode {blend}, {depth}, cull_disabled, unshaded;\n{defines}#include \"{PointsInclude}\"\n";
    }
}
