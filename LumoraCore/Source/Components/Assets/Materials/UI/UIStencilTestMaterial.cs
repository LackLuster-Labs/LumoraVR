// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

namespace Lumora.Core.Assets;

// Draws after UIStencilWriteMaterial via render priority, only where the stencil equals its reference.
[ComponentCategory("Assets/Materials/UI")]
public sealed class UIStencilTestMaterial : UIUnlitMaterial
{
    protected override MaterialType MaterialType => MaterialType.UI_StencilTest;
}
