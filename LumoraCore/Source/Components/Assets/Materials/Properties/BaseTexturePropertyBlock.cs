// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

namespace Lumora.Core.Assets;

[ComponentCategory("Assets/Material Overrides")]
public class BaseTexturePropertyBlock : MaterialPropertyBlockProvider
{
    [OldName("Texture")]
    public readonly AssetRef<TextureAsset> BaseTexture;

    public TextureAsset DirectTexture { get; set; } = null!;

    public BaseTexturePropertyBlock()
    {
        BaseTexture = new AssetRef<TextureAsset>(this);
    }

    protected override void UpdateBlock(MaterialPropertyBlockAsset asset)
    {
        asset.SetTexture("Texture", BaseTexture.Asset ?? DirectTexture);
    }
}
