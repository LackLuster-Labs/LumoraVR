// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

namespace Lumora.Core.Desktop;

// pulled on the renderers thread, latest frame only. horizontal strips, layer -1 is the mouse pointer -xlinka
public interface IDesktopFrameSource
{
    public const int PointerLayer = -1;

    // copies a layer into pixels, RGBA8 grown as needed, if it changed since version and bumps version
    // false when nothing changed or the layer doesnt exist yet
    bool TryCopy(int layer, ref int version, ref byte[] pixels, out int width, out int height);

    // true when the layer's pixels carry the full mip chain after the picture, each level half the last down to 1x1
    bool HasMipmaps(int layer) => false;
}
