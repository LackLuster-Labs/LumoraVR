// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

namespace Lumora.Core.Assets;

// Channel 0 = R, 1 = G, 2 = B, 3 = A, anything else shows the full texture
[ComponentCategory("Assets/Materials/Unlit")]
public class TextureChannelMaterial : MaterialProvider
{
    [OldName("Texture")]
    public readonly AssetRef<TextureAsset> BaseTexture;
    [OldName("TextureChannel")]
    public readonly Sync<float> Channel;

    public override bool UseLoadingPlaceholder => false;

    protected override MaterialType MaterialType => MaterialType.NamedShader;

    public TextureChannelMaterial()
    {
        BaseTexture = new AssetRef<TextureAsset>(this);
        Channel = new Sync<float>(this, 0f);
    }

    protected override void UpdateMaterial(MaterialAsset asset)
    {
        asset.SetCustomShader("res://Shaders/Mat_TextureChannel.gdshader");
        asset.SetTexture("ChannelTexture", BaseTexture.Asset);
        asset.SetFloat("TextureChannel", Channel.Value);
    }
}
