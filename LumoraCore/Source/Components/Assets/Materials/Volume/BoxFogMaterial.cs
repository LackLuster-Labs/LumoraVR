// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Lumora.Core.Math;

namespace Lumora.Core.Assets;

[ComponentCategory("Assets/Materials/Volume")]
public class BoxFogMaterial : MaterialProvider
{
    public readonly Sync<colorHDR> BaseColor;
    [OldName("AccumulationColor")]
    public readonly Sync<colorHDR> BuildupColor;
    [OldName("AccumulationColorBottom")]
    public readonly Sync<colorHDR> BuildupColorBottom;
    [OldName("AccumulationColorTop")]
    public readonly Sync<colorHDR> BuildupColorTop;
    public readonly Sync<float> FogStart;
    public readonly Sync<float> FogEnd;
    public readonly Sync<float> FogDensity;
    [OldName("GammaCurve")]
    public readonly Sync<float> Gamma;
    public readonly Sync<bool> WorldSpace;
    [OldName("ColorMode")]
    public readonly Sync<BoxFogColorSource> ColorSource;
    [OldName("SaturationMode")]
    public readonly Sync<BoxFogSaturation> Saturation;
    [OldName("AccumulationMode")]
    public readonly Sync<BoxFogBuildup> Buildup;

    [Range(0f, 2f, "0.00")]
    [OldName("AccumulationRate")]
    public readonly Sync<float> BuildupRate;

    public readonly Sync<BlendMode> BlendMode;

    // -1 draws at 2540, early in the transparent band so glass and particles in front stay unfogged
    public readonly Sync<int> RenderQueue;

    protected override MaterialType MaterialType => MaterialType.BoxFog;

    public override bool UseLoadingPlaceholder => false;

    public BoxFogMaterial()
    {
        BaseColor = new Sync<colorHDR>(this, colorHDR.Black);
        BuildupColor = new Sync<colorHDR>(this, colorHDR.White);
        BuildupColorBottom = new Sync<colorHDR>(this, colorHDR.Red);
        BuildupColorTop = new Sync<colorHDR>(this, colorHDR.Green);
        FogStart = new Sync<float>(this, 0f);
        FogEnd = new Sync<float>(this, 1000000f);
        FogDensity = new Sync<float>(this, 0f);
        Gamma = new Sync<float>(this, 1f);
        WorldSpace = new Sync<bool>(this, false);
        ColorSource = new Sync<BoxFogColorSource>(this, BoxFogColorSource.Constant);
        Saturation = new Sync<BoxFogSaturation>(this, BoxFogSaturation.SaturateAlpha);
        Buildup = new Sync<BoxFogBuildup>(this, BoxFogBuildup.Linear);
        BuildupRate = new Sync<float>(this, 0.5f);
        BlendMode = new Sync<BlendMode>(this, Assets.BlendMode.Additive);
        RenderQueue = new Sync<int>(this, -1);
    }

    protected override void UpdateMaterial(MaterialAsset asset)
    {
        asset.SetBlendMode(BlendMode.Value);
        asset.SetColor("BaseColor", BaseColor.Value);
        asset.SetColor("AccumulationColor", BuildupColor.Value);
        asset.SetColor("AccumulationColorBottom", BuildupColorBottom.Value);
        asset.SetColor("AccumulationColorTop", BuildupColorTop.Value);
        asset.SetFloat("FogStart", FogStart.Value);
        asset.SetFloat("FogEnd", FogEnd.Value);
        asset.SetFloat("FogDensity", FogDensity.Value);
        asset.SetFloat("GammaCurve", Gamma.Value);
        asset.SetBool("WorldSpace", WorldSpace.Value);
        asset.SetInt("ColorMode", (int)ColorSource.Value);
        asset.SetInt("SaturationMode", (int)Saturation.Value);
        asset.SetInt("AccumulationMode", (int)Buildup.Value);
        asset.SetFloat("AccumulationRate", BuildupRate.Value);
        asset.SetFloat("RenderQueue", RenderQueue.Value < 0 ? 2540 : RenderQueue.Value);
    }
}
