// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Lumora.Core.Math;

namespace Lumora.Core.Assets;

// SpecularColor RGB = reflectance, alpha = smoothness, both sides
[ComponentCategory("Assets/Materials/PBS")]
public class LitFrontBackSpecularMaterial : LitFrontBackBase
{
    [Group("Surface")]
    public readonly Sync<colorHDR> SpecularColor;

    protected override MaterialType MaterialType => MaterialType.LitFrontBackSpecular;

    public float Smoothness
    {
        get => SpecularColor.Value.a;
        set
        {
            var c = SpecularColor.Value;
            SpecularColor.Value = new colorHDR(c.r, c.g, c.b, value);
        }
    }

    public LitFrontBackSpecularMaterial()
    {
        SpecularColor = new Sync<colorHDR>(this, new colorHDR(0.2f, 0.2f, 0.2f, 0.25f));
    }

    protected override void UpdateWorkflow(MaterialAsset asset)
    {
        asset.SetColor("SpecularColor", SpecularColor.Value);
    }
}
