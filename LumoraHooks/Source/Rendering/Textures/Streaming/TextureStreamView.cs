// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Godot;

namespace Lumora.Godot.Hooks;

// Orthographic views set MetresPerPixel and leave PixelsPerRadian at zero; their pixel size is independent of distance. - xlinka
internal readonly record struct TextureStreamView(Vector3 At, float PixelsPerRadian, float MetresPerPixel)
{
    public double MetresPerPixelAt(double distance)
        => MetresPerPixel > 0f ? MetresPerPixel : distance / PixelsPerRadian;
}
