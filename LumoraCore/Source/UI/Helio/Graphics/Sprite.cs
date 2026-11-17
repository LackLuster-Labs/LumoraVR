// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Lumora.Core;
using Lumora.Core.Assets;
using Lumora.Core.Math;

namespace Helio.UI;

[ComponentCategory("UI/Helio")]
public sealed class Sprite : Component
{
    public readonly AssetRef<TextureAsset> Texture;
    public readonly Sync<Rect> UVRect;
    public readonly Sync<float4> Borders;
    // optional own material, an animated strip needs one that picks the frame
    public readonly AssetRef<MaterialAsset> Material;
    public readonly Sync<bool> FractionalBorders;
    public readonly Sync<float> BorderScale;
    public readonly Sync<float> FixedBorderSize;
    // the region's size in texels as it was drawn, so a texel border keeps its size on a smaller copy of the picture.
    // zero reads it off the loaded texture
    public readonly Sync<float2> TexelSize;

    public Sprite()
    {
        Texture = new AssetRef<TextureAsset>(this);
        Material = new AssetRef<MaterialAsset>(this);
        UVRect = new Sync<Rect>(this, Rect.UnitRect);
        Borders = new Sync<float4>(this, float4.Zero);
        FractionalBorders = new Sync<bool>(this, false);
        BorderScale = new Sync<float>(this, 1f);
        FixedBorderSize = new Sync<float>(this, 8f);
        TexelSize = new Sync<float2>(this, float2.Zero);
    }
}
