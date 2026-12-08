// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using Lumora.Core.Math;
using Lumora.Script;

namespace Lumora.Core.Assets;

// field of view and angle offset in degrees
// right-eye frame of the shared material is cleared here or the right eye keeps the materials picture -xlinka
[ComponentCategory("Assets/Material Overrides")]
public class PanoramaPropertyBlock : MaterialPropertyBlockProvider
{
    [OldName("Texture")]
    public readonly AssetRef<TextureAsset> BaseTexture;
    [Quantity(typeof(AngleKind), "°", Stored = "deg")]
    [OldName("PerspectiveFieldOfView")]
    public readonly Sync<float2> CameraFieldOfView;
    [Quantity(typeof(AngleKind), "°", Stored = "deg")]
    [OldName("PerspectiveAngleOffset")]
    public readonly Sync<float2> CameraLookOffset;

    public PanoramaPropertyBlock()
    {
        BaseTexture = new AssetRef<TextureAsset>(this);
        CameraFieldOfView = new Sync<float2>(this, new float2(45f, 45f));
        CameraLookOffset = new Sync<float2>(this, float2.Zero);
    }

    protected override void UpdateBlock(MaterialPropertyBlockAsset asset)
    {
        const float radians = MathF.PI / 180f;
        asset.SetTexture("MainTexture", BaseTexture.Asset);
        asset.SetTexture("MainTextureRight", null!);
        var fov = CameraFieldOfView.Value;
        var angle = CameraLookOffset.Value;
        asset.SetFloat4("PerspectiveFov", new float4(fov.x, fov.y, angle.x, angle.y) * radians);
    }
}
