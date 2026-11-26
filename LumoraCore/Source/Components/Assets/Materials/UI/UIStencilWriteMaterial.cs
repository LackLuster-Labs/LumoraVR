// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

namespace Lumora.Core.Assets;

// MaterialProvider calls SetMaterialType once in OnAssetCreated so the variant needs its own fixed-type class
// stencil reference fixed at 1 in the shader, single depth, non-overlapping masks reuse it safely -xlinka
[ComponentCategory("Assets/Materials/UI")]
public sealed class UIStencilWriteMaterial : UIUnlitMaterial
{
    // true draws the mask graphic, false writes stencil only which is the usual
    public readonly Sync<bool> ShowMaskGraphic;

    public UIStencilWriteMaterial()
    {
        ShowMaskGraphic = new Sync<bool>(this, false);
    }

    protected override MaterialType MaterialType => MaterialType.UI_StencilWrite;

    protected override void UpdateMaterial(MaterialAsset asset)
    {
        base.UpdateMaterial(asset);
        asset.SetBool("ShowMaskGraphic", ShowMaskGraphic.Value);
    }
}
