// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Lumora.Core.Math;

namespace Lumora.Core.Assets;

[ComponentCategory("Assets/Materials/PBS")]
public class LitTwoSidedMaterial : LitSurfaceBase
{
    [Group("Base")]
    public readonly Sync<VertexColorTarget> VertexColors;

    // colour space vertex colours interpolate in across the triangle, see VertexColorSpace.gdshaderinc
    [Group("Base")]
    [OldName("VertexColorInterpolationSpace")]
    public readonly Sync<ColorProfile> VertexColorSpace;

    protected override LitSurfaceFeatures Features => VertexColors.Value switch
    {
        VertexColorTarget.Albedo => LitSurfaceFeatures.VertexAlbedo,
        VertexColorTarget.Emissive => LitSurfaceFeatures.VertexEmissive,
        VertexColorTarget.Reflectance => LitSurfaceFeatures.VertexReflectance,
        _ => LitSurfaceFeatures.None
    };

    protected override bool BlendsInTwoPasses => true;

    public LitTwoSidedMaterial() : base(Assets.Culling.None, Assets.AlphaHandling.Opaque)
    {
        VertexColors = new Sync<VertexColorTarget>(this, VertexColorTarget.None);
        VertexColorSpace = new Sync<ColorProfile>(this, ColorProfile.Linear);
    }

    protected override void UpdateEffect(MaterialAsset asset)
    {
        asset.SetInt("VertexColorInterpolationSpace", (int)VertexColorSpace.Value);
    }
}
