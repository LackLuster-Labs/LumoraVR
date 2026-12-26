// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Lumora.Core.Math;

namespace Lumora.Core.Assets;

// specular workflow, SpecularColor RGB = reflectance, alpha = smoothness
// SpecularTexture carries the same pair and replaces the colour when set
[ComponentCategory("Assets/Materials/PBS")]
public class LitProximitySpecularMaterial : LitProximityBase
{
    public readonly Sync<colorHDR> SpecularColor;
    [OldName("SpecularMap")]
    public readonly AssetRef<TextureAsset> SpecularTexture;

    protected override bool Specular => true;

    public float Smoothness
    {
        get => SpecularColor.Value.a;
        set
        {
            var c = SpecularColor.Value;
            SpecularColor.Value = new colorHDR(c.r, c.g, c.b, value);
        }
    }

    public LitProximitySpecularMaterial()
    {
        SpecularColor = new Sync<colorHDR>(this, colorHDR.Transparent);
        SpecularTexture = new AssetRef<TextureAsset>(this);
    }

    protected override void UpdateWorkflow(MaterialAsset asset)
    {
        asset.SetColor("SpecularColor", SpecularColor.Value);
        asset.SetTexture("SpecularMap", SpecularTexture.Asset);
    }
}
