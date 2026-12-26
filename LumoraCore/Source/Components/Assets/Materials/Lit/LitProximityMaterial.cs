// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

namespace Lumora.Core.Assets;

// metallic workflow, MetallicTexture red = metallic, alpha = smoothness
[ComponentCategory("Assets/Materials/PBS")]
public class LitProximityMaterial : LitProximityBase
{
    [Range(0f, 1f, "0.00", soft: true)]
    public readonly Sync<float> Metallic;
    [Range(0f, 1f, "0.00", soft: true)]
    public readonly Sync<float> Smoothness;
    [OldName("MetallicMap")]
    public readonly AssetRef<TextureAsset> MetallicTexture;

    protected override bool Specular => false;

    public LitProximityMaterial()
    {
        Metallic = new Sync<float>(this, 0f);
        Smoothness = new Sync<float>(this, 0.25f);
        MetallicTexture = new AssetRef<TextureAsset>(this);
    }

    protected override void UpdateWorkflow(MaterialAsset asset)
    {
        asset.SetFloat("Metallic", Metallic.Value);
        asset.SetFloat("Smoothness", Smoothness.Value);
        asset.SetTexture("MetallicMap", MetallicTexture.Asset);
    }
}
