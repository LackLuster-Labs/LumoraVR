// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Lumora.Core.Assets;
using Lumora.Core.Math;

namespace Lumora.Core.Scripting;

// a volume texture's texels stay on the CPU once loaded, so a read here never waits on a decode -xlinka
internal static class ScriptVolumes
{
    public static VolumeTexels? Texels(ScriptContext ctx, IAssetProvider<VolumeTextureAsset>? provider)
        => provider is Component component && ScriptReads.Visible(ctx, component) ? provider.Asset?.Texels : null;

    public static VolumeWrap WrapOf(TextureWrapMode mode) => mode switch
    {
        TextureWrapMode.Clamp => VolumeWrap.Clamp,
        TextureWrapMode.Mirror => VolumeWrap.Mirror,
        TextureWrapMode.MirrorOnce => VolumeWrap.MirrorOnce,
        TextureWrapMode.ClampToBorder => VolumeWrap.Border,
        _ => VolumeWrap.Repeat,
    };

    public static color ToColor(in colorHDR c) => new color(c.r, c.g, c.b, c.a);
}
