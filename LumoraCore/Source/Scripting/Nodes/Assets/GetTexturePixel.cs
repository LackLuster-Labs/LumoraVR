// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Lumora.Core.Assets;
using Lumora.Core.Math;
using Lumora.Script;

namespace Lumora.Core.Scripting;

[Node("Assets/Textures/Get Texel", Capability.WorldRead, Description = "Reads one texel of a texture at whole-number coordinates and a mip level: x and y on a picture, x, y and z on a volume texture. Reports whether the texture is loaded here and the texel is inside it.",
    Keywords = "read pixel, texel, pixel color, image pixel, 3d texture, voxel, volume pixel, read texel, texel color")]
[FormerName("GetVolumeTexel", Signature = "volumeTexture,int3,int")]
public sealed class GetTexturePixel : ReadNode
{
    [return: Port("color")]
    public static color Run(ScriptContext ctx, IAssetProvider<TextureAsset>? texture, int2 pixel, out bool ok, int mip = 0)
    {
        ok = ScriptAssets.TryLevel(ScriptAssets.Texture(ctx, texture), mip, out var level)
            && pixel.x >= 0 && pixel.y >= 0 && pixel.x < level.Width && pixel.y < level.Height;
        return ok ? level.Texel(pixel.x, pixel.y) : default;
    }

    [return: Port("color")]
    public static color Run(ScriptContext ctx, IAssetProvider<VolumeTextureAsset>? texture, int3 texel, out bool ok, int mip = 0)
    {
        var texels = ScriptVolumes.Texels(ctx, texture);
        ok = texels != null && texels.Contains(texel.x, texel.y, texel.z, mip);
        return ok ? ScriptVolumes.ToColor(texels!.Texel(texel.x, texel.y, texel.z, mip)) : default;
    }
}
