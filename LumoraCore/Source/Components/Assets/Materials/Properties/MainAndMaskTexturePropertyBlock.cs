// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

namespace Lumora.Core.Assets;

// An empty override clears the shared material texture for this renderer; it does not fall through.
[ComponentCategory("Assets/Material Property Blocks")]
public class MainAndMaskTexturePropertyBlock : MaterialPropertyBlockProvider
{
    public readonly AssetRef<TextureAsset> Texture;
    public readonly AssetRef<TextureAsset> MaskTexture;

    public MainAndMaskTexturePropertyBlock()
    {
        Texture = new AssetRef<TextureAsset>(this);
        MaskTexture = new AssetRef<TextureAsset>(this);
    }

    protected override void UpdateBlock(MaterialPropertyBlockAsset asset)
    {
        asset.SetTexture("Texture", Texture.Asset);
        asset.SetTexture("MaskTexture", MaskTexture.Asset);
    }
}
