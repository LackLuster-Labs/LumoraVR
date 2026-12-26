// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using Lumora.Core.Math;
using Lumora.Script;

namespace Lumora.Core.Assets;

// ClipNear and ClipFar cut on the 0..1 depth. FieldOfView in degrees. only the meshs UVs are used
// renderer culls by the flat grids bounds, annoyingly, so size the grid near what it projects into -xlinka
[ComponentCategory("Assets/Materials/Unlit")]
public class UnlitDepthImageMaterial : MaterialProvider
{
    public readonly AssetRef<TextureAsset> ColorTexture;
    [OldName("ColorTextureScale")]
    public readonly Sync<float2> ColorTiling;
    [OldName("ColorTextureOffset")]
    public readonly Sync<float2> ColorTilingOffset;

    public readonly AssetRef<TextureAsset> DepthTexture;
    [OldName("DepthTextureScale")]
    public readonly Sync<float2> DepthTiling;
    [OldName("DepthTextureOffset")]
    public readonly Sync<float2> DepthTilingOffset;
    [OldName("DepthEncoding")]
    public readonly Sync<DepthEncoding> Encoding;

    [Quantity(typeof(DistanceKind))]
    [OldName("DepthFrom")]
    public readonly Sync<float> DepthStart;
    [Quantity(typeof(DistanceKind))]
    [OldName("DepthTo")]
    public readonly Sync<float> DepthEnd;
    [Quantity(typeof(AngleKind), "°", Stored = "deg")]
    public readonly Sync<float2> FieldOfView;
    [Range(0f, 1f, "0.000")]
    [OldName("NearClip")]
    public readonly Sync<float> ClipNear;
    [Range(0f, 1f, "0.000")]
    [OldName("FarClip")]
    public readonly Sync<float> ClipFar;
    [OldName("DiscardThreshold")]
    public readonly Sync<float> EdgeCutThreshold;
    [OldName("DiscardOffset")]
    public readonly Sync<float> EdgeCutSpacing;

    [Group("Rendering")]
    public readonly Sync<BlendMode> BlendMode;
    // Auto writes depth when opaque or cutout
    [OldName("ZWrite")]
    public readonly Sync<ZWrite> DepthWrite;
    public readonly Sync<int> RenderQueue;

    private const string ShippedFile = "res://Shaders/Mat_DepthProjection.gdshader";

    // index (int)blend * 2 + (writes depth ? 1 : 0), empty where the shipped file already is that state
    private static readonly string[] Variants = BuildVariants();

    protected override MaterialType MaterialType => MaterialType.NamedShader;

    public UnlitDepthImageMaterial()
    {
        ColorTexture = new AssetRef<TextureAsset>(this);
        ColorTiling = new Sync<float2>(this, float2.One);
        ColorTilingOffset = new Sync<float2>(this, float2.Zero);

        DepthTexture = new AssetRef<TextureAsset>(this);
        DepthTiling = new Sync<float2>(this, float2.One);
        DepthTilingOffset = new Sync<float2>(this, float2.Zero);
        Encoding = new Sync<DepthEncoding>(this, Assets.DepthEncoding.Grayscale);

        DepthStart = new Sync<float>(this, 0f);
        DepthEnd = new Sync<float>(this, 1f);
        FieldOfView = new Sync<float2>(this, new float2(60f, 33.75f));
        ClipNear = new Sync<float>(this, 0f);
        ClipFar = new Sync<float>(this, 1f);
        EdgeCutThreshold = new Sync<float>(this, 0.01f);
        EdgeCutSpacing = new Sync<float>(this, 0.01f);

        BlendMode = new Sync<BlendMode>(this, Assets.BlendMode.Opaque);
        DepthWrite = new Sync<ZWrite>(this, Assets.ZWrite.Auto);
        RenderQueue = new Sync<int>(this, -1);
    }

    protected override void UpdateMaterial(MaterialAsset asset)
    {
        var blend = BlendMode.Value;
        asset.SetBlendMode(blend);
        bool depth = DepthWrite.Value == Assets.ZWrite.On || (DepthWrite.Value == Assets.ZWrite.Auto && !Blended(blend));
        int index = (int)blend * 2 + (depth ? 1 : 0);
        string source = index >= 0 && index < Variants.Length ? Variants[index] : string.Empty;
        if (source.Length > 0)
            asset.SetCustomShaderSource(source);
        else
            asset.SetCustomShader(ShippedFile);

        asset.SetTexture("ColorTexture", ColorTexture.Asset);
        asset.SetTexture("DepthTexture", DepthTexture.Asset);
        asset.SetFloat4("ColorTextureTransform", Transform(ColorTiling.Value, ColorTilingOffset.Value));
        asset.SetFloat4("DepthTextureTransform", Transform(DepthTiling.Value, DepthTilingOffset.Value));
        asset.SetInt("DepthEncoding", (int)Encoding.Value);
        asset.SetFloat("DepthFrom", DepthStart.Value);
        asset.SetFloat("DepthTo", DepthEnd.Value);
        asset.SetFloat2("FieldOfView", FieldOfView.Value * (MathF.PI / 180f));
        asset.SetFloat("NearClip", ClipNear.Value);
        asset.SetFloat("FarClip", ClipFar.Value);
        asset.SetFloat("DiscardThreshold", EdgeCutThreshold.Value);
        asset.SetFloat("DiscardOffset", EdgeCutSpacing.Value);
        asset.SetFloat("RenderQueue", RenderQueue.Value);
    }

    private static float4 Transform(float2 scale, float2 offset) => new(scale.x, scale.y, offset.x, offset.y);

    private static bool Blended(BlendMode blend) => blend is Assets.BlendMode.Alpha or Assets.BlendMode.Transparent
        or Assets.BlendMode.Additive or Assets.BlendMode.Multiply;

    private static string[] BuildVariants()
    {
        var blends = Enum.GetValues<BlendMode>();
        var variants = new string[blends.Length * 2];
        foreach (var blend in blends)
        {
            for (int depthBit = 0; depthBit < 2; depthBit++)
            {
                bool depth = depthBit == 1;
                bool blended = Blended(blend);
                string text = string.Empty;
                if (blended || !depth)
                {
                    string mode = blend switch
                    {
                        Assets.BlendMode.Transparent => "blend_premul_alpha",
                        Assets.BlendMode.Additive => "blend_add",
                        Assets.BlendMode.Multiply => "blend_mul",
                        _ => "blend_mix",
                    };
                    string depthMode = depth ? (blended ? ", depth_draw_always" : string.Empty) : ", depth_draw_never";
                    string define = blend switch
                    {
                        Assets.BlendMode.Alpha or Assets.BlendMode.Transparent => "#define DEPTH_PROJECTION_ALPHA\n",
                        Assets.BlendMode.Additive or Assets.BlendMode.Multiply => "#define DEPTH_PROJECTION_ALPHA_ONE\n",
                        _ => string.Empty,
                    };
                    text = "shader_type spatial;\nrender_mode unshaded, fog_disabled, " + mode + ", cull_disabled" + depthMode + ";\n"
                        + define + "#include \"res://Shaders/DepthProjection_Core.gdshaderinc\"\n";
                }
                variants[(int)blend * 2 + depthBit] = text;
            }
        }
        return variants;
    }
}
