// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

namespace Lumora.Core.Assets;

// maps pack metallic in red and smoothness in alpha, LitTriplanarMaterial reads the glTF packing as multipliers
// instead - xlinka
[ComponentCategory("Assets/Materials/PBS")]
public class LitTriplanarSurfaceMaterial : LitSurfaceBase
{
    [Group("Projection")]
    [Range(0f, 16f, "0.00")]
    [OldName("TriplanarBlendPower")]
    public readonly Sync<float> BlendSharpness;

    [Group("Projection")]
    [OldName("ObjectSpace")]
    public readonly Sync<bool> LocalSpace;

    protected override LitSurfaceFeatures Features => LitSurfaceFeatures.Triplanar;

    public LitTriplanarSurfaceMaterial() : base(Assets.Culling.Back, Assets.AlphaHandling.Opaque)
    {
        BlendSharpness = new Sync<float>(this, 4f);
        LocalSpace = new Sync<bool>(this, false);
    }

    protected override void UpdateEffect(MaterialAsset asset)
    {
        asset.SetFloat("TriplanarBlendPower", BlendSharpness.Value);
        asset.SetBool("ObjectSpace", LocalSpace.Value);
    }
}
