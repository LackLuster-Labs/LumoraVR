// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

namespace Lumora.Core.Input;

// Rgba = row 0 at the top, 4 bytes a pixel, straight alpha. Png = same pixels
// AnimatedFile = a .gif on disk with the original bytes, only for animated pictures
public sealed class ClipboardPicture
{
    public ClipboardPicture(byte[] rgba, int width, int height, byte[] png, string? animatedFile)
    {
        Rgba = rgba;
        Width = width;
        Height = height;
        Png = png;
        AnimatedFile = animatedFile;
    }

    public byte[] Rgba { get; }
    public int Width { get; }
    public int Height { get; }
    public byte[] Png { get; }
    public string? AnimatedFile { get; }
}
