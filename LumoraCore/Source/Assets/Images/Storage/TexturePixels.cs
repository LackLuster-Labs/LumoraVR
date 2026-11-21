// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

namespace Lumora.Core.Assets;

public sealed class TexturePixels
{
    public TexturePixels(byte[][] levels, int width, int height, TextureFormatKind format, int version)
    {
        Levels = levels;
        Width = width;
        Height = height;
        Format = format;
        Version = version;
        long total = 0;
        foreach (var level in levels)
            total += level?.LongLength ?? 0;
        Bytes = total;
    }

    public byte[][] Levels { get; }

    public int Width { get; }

    public int Height { get; }

    public TextureFormatKind Format { get; }

    // 8 bytes per texel for half floats, not 4
    public bool IsHalf => Format == TextureFormatKind.RGBA16F;

    public int Version { get; }

    public long Bytes { get; }
}
