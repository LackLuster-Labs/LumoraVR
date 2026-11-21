// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Lumora.Core.Math;

namespace Lumora.Core.Assets;

public interface ICommonMaterial
{
    colorHDR Color { get; set; }

    IAssetProvider<TextureAsset> MainTexture { get; set; }
}
