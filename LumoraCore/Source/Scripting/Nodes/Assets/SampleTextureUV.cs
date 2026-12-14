// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Lumora.Core.Assets;
using Lumora.Core.Math;
using Lumora.Script;

namespace Lumora.Core.Scripting;

[Node("Assets/Textures/Sample Texture", Capability.WorldRead, Description = "The texture's colour at uv, blended from the four nearest texels of mip level mip: 0,0 is the top left corner and 1,1 the bottom right, the way meshes lay pictures on. A volume texture is read at uvw, 0 to 1 across each axis with texel centres at half steps: blended from the eight nearest texels, or the nearest one when filter is Point.",
    Keywords = "sample texture, color at uv, texture lookup, image color, 3d texture, sample 3d texture, volume lookup, voxel, trilinear, density")]
[FormerName("SampleVolumeUVW", Signature = "volumeTexture,float3,textureWrapMode,textureFilter,int")]
public sealed class SampleTextureUV : ReadNode
{
    [return: Port("color")]
    public static color Run(ScriptContext ctx, IAssetProvider<TextureAsset>? texture, float2 uv, out bool ok,
        TextureWrapMode wrap = TextureWrapMode.Repeat, int mip = 0)
    {
        ok = false;
        if (!float.IsFinite(uv.x) || !float.IsFinite(uv.y) || !ScriptAssets.TryLevel(ScriptAssets.Texture(ctx, texture), mip, out var level))
            return default;
        ok = true;
        return level.Sample(uv, wrap);
    }

    [return: Port("color")]
    public static color Run(ScriptContext ctx, IAssetProvider<VolumeTextureAsset>? texture, float3 uvw, out bool ok,
        TextureWrapMode wrap = TextureWrapMode.Repeat, TextureFilter filter = TextureFilter.Linear, int mip = 0)
    {
        ok = false;
        var texels = ScriptVolumes.Texels(ctx, texture);
        if (texels == null || !float.IsFinite(uvw.x) || !float.IsFinite(uvw.y) || !float.IsFinite(uvw.z) || mip < 0 || mip >= texels.Levels)
            return default;
        ok = true;
        var sampled = texels.Sample(uvw, filter == TextureFilter.Point ? VolumeFilter.Nearest : VolumeFilter.Trilinear, ScriptVolumes.WrapOf(wrap), mip);
        return ScriptVolumes.ToColor(sampled);
    }
}
