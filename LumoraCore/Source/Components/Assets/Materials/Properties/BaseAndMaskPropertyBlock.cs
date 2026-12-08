// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

namespace Lumora.Core.Assets;

// an empty override clears the shared material texture for this renderer, it doesnt fall through
[ComponentCategory("Assets/Material Overrides")]
public class BaseAndMaskPropertyBlock : MaterialPropertyBlockProvider
{
    [OldName("Texture")]
    public readonly AssetRef<TextureAsset> BaseTexture;
    public readonly AssetRef<TextureAsset> MaskTexture;

    public BaseAndMaskPropertyBlock()
    {
        BaseTexture = new AssetRef<TextureAsset>(this);
        MaskTexture = new AssetRef<TextureAsset>(this);
    }

    protected override void UpdateBlock(MaterialPropertyBlockAsset asset)
    {
        asset.SetTexture("Texture", BaseTexture.Asset);
        asset.SetTexture("MaskTexture", MaskTexture.Asset);
    }
}
