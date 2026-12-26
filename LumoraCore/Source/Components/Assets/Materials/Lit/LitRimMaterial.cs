// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Lumora.Core.Math;

namespace Lumora.Core.Assets;

[ComponentCategory("Assets/Materials/PBS")]
public class LitRimMaterial : LitSurfaceBase
{
    [Group("Rim")]
    public readonly Sync<colorHDR> RimColor;

    [Group("Rim")]
    [Range(0f, 10f, "0.00")]
    public readonly Sync<float> RimPower;

    protected override LitSurfaceFeatures Features => LitSurfaceFeatures.Rim;

    public LitRimMaterial() : base(Assets.Culling.Back, Assets.AlphaHandling.Opaque)
    {
        RimColor = new Sync<colorHDR>(this, new colorHDR(1f, 0f, 0f, 1f));
        RimPower = new Sync<float>(this, 3f);
    }

    protected override void UpdateEffect(MaterialAsset asset)
    {
        asset.SetColor("RimColor", RimColor.Value);
        asset.SetFloat("RimPower", RimPower.Value);
    }
}
