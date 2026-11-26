// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

namespace Lumora.Core.Assets;

// Clips glyphs to the stencil shape rather than the mask bounds.
[ComponentCategory("Assets/Materials/UI/Text")]
public sealed class UIStencilTestTextMaterial : UITextMaterial
{
    protected override MaterialType MaterialType => MaterialType.UI_TextStencil;
}
