// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Lumora.Core.Assets;

namespace Lumora.Core.Photos;

public static class PictureBytes
{
    // GIF or animated WebP gives its first frame. row 0 at the top, RGBA8, null when unreadable
    public static byte[]? Still(byte[] source, out int width, out int height)
    {
        width = 0;
        height = 0;
        if (source == null || source.Length == 0)
            return null;
        if (GifDecoder.IsGif(source) && GifDecoder.DecodeFirstFrame(source, out width, out height) is { } frame)
            return frame;
        if (WebpStill.IsAnimated(source) && WebpStill.TryExtractFirstFrame(source, out var still))
            source = still;
        return TextureVariantStore.DecodeRgba(source, out width, out height);
    }

    public static bool HasClear(byte[] rgba)
    {
        for (int i = 3; i < rgba.Length; i += 4)
        {
            if (rgba[i] != 255)
                return true;
        }
        return false;
    }

    // over white, the page most programs that drop alpha paste a picture onto -xlinka
    public static byte[] OnWhite(byte[] rgba)
    {
        var flat = new byte[rgba.Length];
        for (int i = 0; i + 3 < rgba.Length; i += 4)
        {
            int a = rgba[i + 3];
            int clear = 255 - a;
            flat[i] = (byte)((rgba[i] * a + 255 * clear + 127) / 255);
            flat[i + 1] = (byte)((rgba[i + 1] * a + 255 * clear + 127) / 255);
            flat[i + 2] = (byte)((rgba[i + 2] * a + 255 * clear + 127) / 255);
            flat[i + 3] = 255;
        }
        return flat;
    }

    public static bool IsPng(byte[] data) => data.Length >= 8 && data[0] == 0x89 && data[1] == 0x50 && data[2] == 0x4E && data[3] == 0x47;

    public static bool IsJpeg(byte[] data) => data.Length >= 3 && data[0] == 0xFF && data[1] == 0xD8 && data[2] == 0xFF;

    public static bool IsWebp(byte[] data)
        => data.Length >= 12 && data[0] == 'R' && data[1] == 'I' && data[2] == 'F' && data[3] == 'F'
           && data[8] == 'W' && data[9] == 'E' && data[10] == 'B' && data[11] == 'P';
}
