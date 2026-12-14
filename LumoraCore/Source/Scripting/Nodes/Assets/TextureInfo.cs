// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Lumora.Core.Assets;
using Lumora.Core.Math;
using Lumora.Script;

namespace Lumora.Core.Scripting;

[Node("Assets/Textures/Texture Info", Capability.WorldRead, Description = "What a texture is on this machine: its size in pixels, how many mip levels a pixel read gives here, whether it holds values past 1 (a half-float picture), and how many frames a strip stacks down it. A volume texture gives its size in texels on each axis, its mip levels, whether it holds half floats, and its texel format.",
    Keywords = "texture size, resolution, width, height, dimensions, 3d texture size, volume size, depth, texel format")]
[FormerName("VolumeTextureInfo", Signature = "volumeTexture")]
public sealed class TextureInfo : ReadNode
{
    [return: Port("width")]
    public static int Run(ScriptContext ctx, IAssetProvider<TextureAsset>? texture, out int height, out int mips, out bool hdr,
        out int frames, out bool readable, out TextureFormatKind format)
    {
        height = 0;
        mips = 0;
        hdr = false;
        frames = 0;
        readable = false;
        format = TextureFormatKind.Unknown;
        switch (ScriptAssets.Texture(ctx, texture))
        {
            case RenderTexture render:
                height = render.RenderHeight;
                frames = 1;
                return render.RenderWidth;
            case VideoTexture video:
                height = video.VideoHeight;
                frames = video.VideoWidth > 0 ? 1 : 0;
                return video.VideoWidth;
            case { } picture when picture.CanReadPixels && picture.Width > 0:
                height = picture.Height;
                mips = picture.ReadableLevels;
                hdr = picture.PixelFormat == TextureFormatKind.RGBA16F;
                frames = System.Math.Max(1, picture.AnimationFrames);
                readable = true;
                format = picture.Metadata?.GpuFormat is { } stored and not TextureFormatKind.Unknown ? stored
                    : picture.Metadata?.ContentFormat is { } content and not TextureFormatKind.Unknown ? content
                    : picture.PixelFormat;
                return picture.Width;
            default:
                return 0;
        }
    }

    [return: Port("size")]
    public static int3 Run(ScriptContext ctx, IAssetProvider<VolumeTextureAsset>? texture, out int mips, out bool hdr, out bool readable,
        out TextureFormatKind format)
    {
        var texels = ScriptVolumes.Texels(ctx, texture);
        if (texels == null)
        {
            mips = 0;
            hdr = false;
            readable = false;
            format = TextureFormatKind.Unknown;
            return default;
        }
        mips = texels.Levels;
        hdr = texels.Format == VolumeTexelFormat.RgbaHalf;
        readable = true;
        format = hdr ? TextureFormatKind.RGBA16F : TextureFormatKind.RGBA8;
        return texels.Size;
    }
}
