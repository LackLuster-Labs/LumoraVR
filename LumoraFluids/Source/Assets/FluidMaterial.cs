// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Lumora.Core;
using Lumora.Core.Assets;
using Lumora.Core.Math;

namespace Lumora.Fluids;

// Mobile Liquid has its own file, no screen or depth read. strands and spray get the edge material from these values
// absorption and gloss at default mean each looks own, goo shorter, liquid near mirror. other values apply to both
// file and refraction gate depend on renderer and tier, from the first fluid hook. updated before that goes through
// PickedForThisMachine and the renderer requests an update once reported -xlinka
[ComponentCategory("Assets/Materials")]
public sealed class FluidMaterial : MaterialProvider
{
    public const string GooShader = "res://Modules/Fluids/Shaders/FluidGoo.gdshader";
    public const string LiquidShader = "res://Modules/Fluids/Shaders/FluidLiquid.gdshader";
    public const string LiquidMobileShader = "res://Modules/Fluids/Shaders/FluidLiquidMobile.gdshader";
    public const string EdgeShader = "res://Modules/Fluids/Shaders/FluidGooEdge.gdshader";
    public const string GooNearShader = "res://Modules/Fluids/Shaders/FluidGooNear.gdshader";
    public const string LiquidNearShader = "res://Modules/Fluids/Shaders/FluidLiquidNear.gdshader";
    public const string LiquidMobileNearShader = "res://Modules/Fluids/Shaders/FluidLiquidMobileNear.gdshader";
    public const string BlobShader = "res://Modules/Fluids/Shaders/FluidBlob.gdshader";

    // saved default = absorption follows the fluid tint -xlinka
    public static readonly colorHDR GooAbsorption = new(0.2f, 0.1f, 0.3f, 1f);
    // goo's gloss. a liquid left at this default gets LiquidGloss, still water is close to a mirror
    public const float GooGloss = 0.85f;
    public const float LiquidGloss = 0.97f;

    public readonly Sync<FluidLook> Look = new(FluidLook.Goo);
    public readonly Sync<colorHDR> Tint = new(new colorHDR(1f, 1f, 1f, 1f));
    // extinction per cm, at its default each looks own, see above
    public readonly Sync<colorHDR> Absorption = new(GooAbsorption);
    // at its default each looks own, GooGloss or LiquidGloss
    public readonly Sync<float> Gloss = new(GooGloss);
    public readonly Sync<float> Clearcoat = new(0.5f);
    public readonly Sync<float> Transmission = new(0.7f);
    // how far the scene behind a liquid shifts in metres per metre of liquid crossed, about 1 - 1/n, water 0.25
    public readonly Sync<float> Refraction = new(0.3f);
    public readonly Sync<float> Foam = new(0f);
    public readonly Sync<colorHDR> Emission = new(new colorHDR(0f, 0f, 0f, 1f));
    public readonly Sync<bool> CastShadows = new(false);

    private bool _pickedReported;
    private bool _pickedMobile;
    private FluidGpuTier _pickedTier = FluidGpuTier.None;

    protected override MaterialType MaterialType => MaterialType.Custom;

    public bool PickedForThisMachine
        => _pickedReported == FluidPlatform.Reported && _pickedMobile == FluidPlatform.IsMobileRenderer
        && _pickedTier == (FluidGpu.Current?.Tier ?? FluidGpuTier.None);

    // same look with the near-eye cut, for the renderer's eyes-only twin. null for a shader without one
    public static string? NearVariantOf(string shaderPath) => shaderPath switch
    {
        GooShader => GooNearShader,
        LiquidShader => LiquidNearShader,
        LiquidMobileShader => LiquidMobileNearShader,
        _ => null,
    };

    // shader file for a look on this machine's renderer
    public static string ShaderFor(FluidLook look, bool mobileRenderer) => look switch
    {
        FluidLook.Liquid => mobileRenderer ? LiquidMobileShader : LiquidShader,
        _ => GooShader,
    };

    // refraction costs one more depth read on top of the screen read every desktop liquid already pays, plus a short
    // march over that depth for scene reflection, so both run from Medium up
    // Low and the light tiers keep the straight view, the absorption and the sky reflection
    public static bool RefractionAllowed(FluidGpuTier tier) => tier >= FluidGpuTier.Medium;

    // shader absorption as set, or zero at the legacy default which means derive it from the fluid colour -xlinka
    public float4 ShaderAbsorption()
    {
        var a = Absorption.Value;
        if (a.Equals(GooAbsorption))
            return float4.Zero;
        return new float4(a.r, a.g, a.b, a.a);
    }

    // shader gloss as set, or the looks own at the default
    public float ShaderGloss()
        => Look.Value == FluidLook.Liquid && Gloss.Value == GooGloss ? LiquidGloss : Gloss.Value;

    protected override void UpdateMaterial(MaterialAsset asset)
    {
        _pickedReported = FluidPlatform.Reported;
        _pickedMobile = FluidPlatform.IsMobileRenderer;
        _pickedTier = FluidGpu.Current?.Tier ?? FluidGpuTier.None;
        var look = Look.Value;
        asset.SetCustomShader(ShaderFor(look, FluidPlatform.IsMobileRenderer));
        asset.SetColor("tint", Tint.Value);
        asset.SetFloat4("absorption", ShaderAbsorption());
        asset.SetFloat("gloss", ShaderGloss());
        asset.SetFloat("foam", Foam.Value);
        asset.SetColor("emission", Emission.Value);
        if (look == FluidLook.Liquid)
        {
            var tier = FluidGpu.Current?.Tier ?? FluidGpuTier.None;
            if (!FluidPlatform.IsMobileRenderer)
            {
                asset.SetFloat("refraction", RefractionAllowed(tier) ? Refraction.Value : 0f);
                asset.SetFloat("scene_reflection", RefractionAllowed(tier) ? 1f : 0f);
            }
        }
        else
        {
            asset.SetFloat("clearcoat", Clearcoat.Value);
            asset.SetFloat("transmission", Transmission.Value);
        }
    }
}
