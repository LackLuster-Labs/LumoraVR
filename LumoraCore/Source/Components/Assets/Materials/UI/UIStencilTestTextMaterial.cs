// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

namespace Lumora.Core.Assets;

// clips glyphs to the stencil shape, not the mask bounds
[ComponentCategory("Assets/Materials/UI")]
public sealed class UIStencilTestTextMaterial : UITextMaterial
{
    protected override MaterialType MaterialType => MaterialType.UITextStencil;
}
