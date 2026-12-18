// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using Lumora.Core.Math;

namespace Lumora.Core.Assets.Interop.Unity;

// .poiyomi/Extras/Poiyomi Fake Shadow onto PoiyomiFakeShadowMaterial. packages rarely carry the shader, so with no name
// it goes by the shaders id or by its own properties - xlinka
public static class PoiyomiFakeShadowBuilder
{
    public const string ShaderGuid = "5ab467a3a3d657b40836c4493ff3e51d";

    // its two properties and none of the toon shaders markers, a toon material keeps leftovers of every shader it had
    public static bool LooksLike(UnityMaterialData mat)
        => mat.HasProperty("_ShadowDistance") && mat.HasProperty("_ShadowDirectionBias")
            && !mat.HasProperty("shader_master_label") && !mat.HasProperty("_ShadingEnabled") && !mat.HasProperty("_LightingMode");

    public static bool Is(UnityMaterialData mat, string? shaderName)
    {
        if (string.IsNullOrEmpty(shaderName))
            return string.Equals(mat.Shader.Guid, ShaderGuid, StringComparison.OrdinalIgnoreCase) || LooksLike(mat);
        var name = shaderName.ToLowerInvariant();
        return (name.Contains("fake shadow") || name.Contains("fakeshadow")) && (name.Contains("poiyomi") || LooksLike(mat));
    }

    public static PoiyomiFakeShadowMaterial Build(Slot slot, UnityMaterialData mat, Func<UnityTextureSlot?, bool, ImageProvider?> texture)
    {
        var material = slot.AttachComponent<PoiyomiFakeShadowMaterial>();
        var c = mat.Color("_Color", new color(0.85f, 0.65f, 0.7f, 1f));
        material.ShadowColor.Value = new colorHDR(c.r, c.g, c.b, c.a);
        if (mat.Textures.TryGetValue("_MainTex", out var main))
        {
            material.Tiling.Value = main.Scale;
            material.TilingOffset.Value = main.Offset;
            if (main.Guid != null && texture(main, false) is { } image)
                material.ShadowTexture.Target = image;
        }
        var pan = mat.Color("_MainTexPan", new color(0f, 0f, 0f, 0f));
        material.Panning.Value = new float2(pan.r, pan.g);
        material.ShadowDistance.Value = mat.Float("_ShadowDistance", 0.05f);
        // object space as saved, ours has X flipped
        var bias = mat.Color("_ShadowDirectionBias", new color(0f, 0f, 0f, 0f));
        material.DirectionBias.Value = new float3(-bias.r, bias.g, bias.b);

        material.StencilReference.Value = Byte(mat.Float("_StencilRef", 51f));
        material.StencilReadMask.Value = Byte(mat.Float("_StencilReadMask", 255f));
        material.StencilWriteMask.Value = Byte(mat.Float("_StencilWriteMask", 255f));
        material.StencilCompare.Value = (StencilComparison)Whole(mat.Float("_StencilComp", 3f), 0, 8);
        material.StencilPass.Value = (StencilOperation)Whole(mat.Float("_StencilPass", 0f), 0, 7);
        material.StencilFail.Value = (StencilOperation)Whole(mat.Float("_StencilFail", 0f), 0, 7);
        material.StencilDepthFail.Value = (StencilOperation)Whole(mat.Float("_StencilZFail", 0f), 0, 7);

        material.Culling.Value = Whole(mat.Float("_Cull", 2f), 0, 2) switch { 0 => Culling.None, 1 => Culling.Front, _ => Culling.Back };
        material.DepthTest.Value = (ZTest)Whole(mat.Float("_ZTest", 4f), 0, 8);
        material.DepthWrite.Value = mat.Float("_ZWrite", 1f) != 0f;
        material.BlendMode.Value = Blend(Whole(mat.Float("_SrcBlend", 1f), 0, 10), Whole(mat.Float("_DstBlend", 0f), 0, 10));
        material.AlphaCutoff.Value = mat.Float("_Cutoff", 0.5f);
        material.RenderQueue.Value = mat.RenderQueue;
        return material;
    }

    // blend factors: 0 Zero, 1 One, 2 DstColor, 3 SrcColor, 4 OneMinusDstColor, 5 SrcAlpha, 6 OneMinusSrcColor, 10 OneMinusSrcAlpha
    private static BlendMode Blend(int src, int dst) => (src, dst) switch
    {
        (1, 0) => BlendMode.Opaque,
        (1, 10) => BlendMode.Transparent,
        (5, 1) or (1, 1) or (4, 1) or (6, 1) => BlendMode.Additive,
        (2, 0) or (0, 3) or (2, 3) or (3, 2) => BlendMode.Multiply,
        _ => BlendMode.Alpha,
    };

    private static int Whole(float value, int min, int max) => System.Math.Clamp((int)MathF.Round(value), min, max);

    private static byte Byte(float value) => (byte)Whole(value, 0, 255);
}
