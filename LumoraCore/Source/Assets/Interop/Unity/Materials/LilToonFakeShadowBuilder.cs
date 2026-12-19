// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using Lumora.Core.Math;

namespace Lumora.Core.Assets.Interop.Unity;

// lilToon fake shadow onto PoiyomiFakeShadowMaterial, slides on screen keeping depth, multiplies, never clips - xlinka
public static class LilToonFakeShadowBuilder
{
    public const string ShaderGuid = "00795bf598b44dc4e9bd363348e77085";

    // its vector and none of the main shaders shading, a hair material switched over keeps those so it goes by id
    public static bool LooksLike(UnityMaterialData mat)
        => mat.HasProperty("_FakeShadowVector") && mat.HasProperty("_lilToonVersion") && !mat.HasProperty("_UseShadow");

    public static bool Is(UnityMaterialData mat, string? shaderName)
    {
        if (string.IsNullOrEmpty(shaderName))
            return string.Equals(mat.Shader.Guid, ShaderGuid, StringComparison.OrdinalIgnoreCase) || LooksLike(mat);
        var name = shaderName.ToLowerInvariant();
        return name.Contains("liltoonfakeshadow") || (name.Contains("fakeshadow") && name.Contains("lil"));
    }

    public static PoiyomiFakeShadowMaterial Build(Slot slot, UnityMaterialData mat, Func<UnityTextureSlot?, bool, ImageProvider?> texture)
    {
        var material = slot.AttachComponent<PoiyomiFakeShadowMaterial>();
        var c = mat.Color("_Color", new color(0.925f, 0.7f, 0.74f, 1f));
        material.ShadowColor.Value = new colorHDR(c.r, c.g, c.b, c.a);
        if (mat.Textures.TryGetValue("_MainTex", out var main))
        {
            material.Tiling.Value = main.Scale;
            material.TilingOffset.Value = main.Offset;
            if (main.Guid != null && texture(main, false) is { } image)
                material.ShadowTexture.Target = image;
        }
        // xyz tips the light in object space, ours has X flipped, w is the distance
        var vector = mat.Color("_FakeShadowVector", new color(0f, 0f, 0f, 0.05f));
        material.DirectionBias.Value = new float3(-vector.r, vector.g, vector.b);
        material.ShadowDistance.Value = vector.a;
        material.KeepDepth.Value = true;
        material.WeighSunByColour.Value = true;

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
        material.BlendMode.Value = Blend(Whole(mat.Float("_SrcBlend", 2f), 0, 10), Whole(mat.Float("_DstBlend", 0f), 0, 10));
        // a leftover _Cutoff from the main shader means nothing here
        material.AlphaCutoff.Value = 0f;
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
