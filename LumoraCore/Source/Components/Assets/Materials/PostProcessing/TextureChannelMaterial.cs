// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

namespace Lumora.Core.Assets;

// TextureChannel: 0=R, 1=G, 2=B, 3=A; other values show the full texture.
[ComponentCategory("Assets/Materials")]
public class TextureChannelMaterial : MaterialProvider
{
    public readonly AssetRef<TextureAsset> Texture;
    public readonly Sync<float> TextureChannel;

    public override bool UseLoadingPlaceholder => false;

    protected override MaterialType MaterialType => MaterialType.NamedShader;

    public TextureChannelMaterial()
    {
        Texture = new AssetRef<TextureAsset>(this);
        TextureChannel = new Sync<float>(this, 0f);
    }

    protected override void UpdateMaterial(MaterialAsset asset)
    {
        asset.SetCustomShader("res://Shaders/Mat_TextureChannel.gdshader");
        asset.SetTexture("ChannelTexture", Texture.Asset);
        asset.SetFloat("TextureChannel", TextureChannel.Value);
    }
}
