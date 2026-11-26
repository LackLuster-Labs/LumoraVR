// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Lumora.Core.Math;

namespace Lumora.Core.Assets;

[ComponentCategory("Assets/Materials")]
public class PBS_TwoSided : PBS_SurfaceBase
{
    [Group("Albedo")]
    public readonly Sync<VertexColorTarget> VertexColors;

    // colour space vertex colours interpolate in across the triangle, see VertexColorSpace.gdshaderinc
    [Group("Albedo")]
    public readonly Sync<ColorProfile> VertexColorInterpolationSpace;

    protected override PBSSurfaceFeatures Features => VertexColors.Value switch
    {
        VertexColorTarget.Albedo => PBSSurfaceFeatures.VertexAlbedo,
        VertexColorTarget.Emissive => PBSSurfaceFeatures.VertexEmissive,
        VertexColorTarget.Reflectance => PBSSurfaceFeatures.VertexReflectance,
        _ => PBSSurfaceFeatures.None
    };

    protected override bool BlendsInTwoPasses => true;

    public PBS_TwoSided() : base(Assets.Culling.None, Assets.AlphaHandling.Opaque)
    {
        VertexColors = new Sync<VertexColorTarget>(this, VertexColorTarget.None);
        VertexColorInterpolationSpace = new Sync<ColorProfile>(this, ColorProfile.Linear);
    }

    protected override void UpdateEffect(MaterialAsset asset)
    {
        asset.SetInt("VertexColorInterpolationSpace", (int)VertexColorInterpolationSpace.Value);
    }
}
