// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

namespace Lumora.Core.Assets;

// maps pack metallic in red, smoothness in alpha. PBS_Triplanar reads the glTF packing as multipliers instead -xlinka
[ComponentCategory("Assets/Materials")]
public class PBS_TriplanarSurface : PBS_SurfaceBase
{
    [Group("Projection")]
    [Range(0f, 16f, "0.00")]
    public readonly Sync<float> TriplanarBlendPower;

    [Group("Projection")]
    public readonly Sync<bool> ObjectSpace;

    protected override PBSSurfaceFeatures Features => PBSSurfaceFeatures.Triplanar;

    public PBS_TriplanarSurface() : base(Assets.Culling.Back, Assets.AlphaHandling.Opaque)
    {
        TriplanarBlendPower = new Sync<float>(this, 4f);
        ObjectSpace = new Sync<bool>(this, false);
    }

    protected override void UpdateEffect(MaterialAsset asset)
    {
        asset.SetFloat("TriplanarBlendPower", TriplanarBlendPower.Value);
        asset.SetBool("ObjectSpace", ObjectSpace.Value);
    }
}
