// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Lumora.Core.Assets;

namespace Lumora.Core.Components.Scripting;

[ComponentCategory("Hidden")]
public sealed class ShaderPreviewOrder : MaterialPropertyBlockProvider
{
    protected override void UpdateBlock(MaterialPropertyBlockAsset asset)
    {
        // priority 127 inside the cards sort group, the graphs shared material stays untouched - xlinka
        asset.SetInt("RenderQueue", 4027);
    }
}
