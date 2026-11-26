// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using Lumora.Core.Math;
using Lumora.Script;

namespace Lumora.Core.Assets;

// field of view and angle offset in degrees
// right-eye frame of the shared material is cleared here or the right eye keeps the materials picture -xlinka
[ComponentCategory("Assets/Material Property Blocks")]
public class Projection360PropertyBlock : MaterialPropertyBlockProvider
{
    public readonly AssetRef<TextureAsset> Texture;
    [Quantity(typeof(AngleKind), "°", Stored = "deg")]
    public readonly Sync<float2> PerspectiveFieldOfView;
    [Quantity(typeof(AngleKind), "°", Stored = "deg")]
    public readonly Sync<float2> PerspectiveAngleOffset;

    public Projection360PropertyBlock()
    {
        Texture = new AssetRef<TextureAsset>(this);
        PerspectiveFieldOfView = new Sync<float2>(this, new float2(45f, 45f));
        PerspectiveAngleOffset = new Sync<float2>(this, float2.Zero);
    }

    protected override void UpdateBlock(MaterialPropertyBlockAsset asset)
    {
        const float radians = MathF.PI / 180f;
        asset.SetTexture("MainTexture", Texture.Asset);
        asset.SetTexture("MainTextureRight", null!);
        var fov = PerspectiveFieldOfView.Value;
        var angle = PerspectiveAngleOffset.Value;
        asset.SetFloat4("PerspectiveFov", new float4(fov.x, fov.y, angle.x, angle.y) * radians);
    }
}
