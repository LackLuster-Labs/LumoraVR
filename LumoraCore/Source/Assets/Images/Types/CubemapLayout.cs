// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

namespace Lumora.Core.Assets;

// Panorama stays bloody first, cubemaps saved before the other layouts read their picture that way and still do. Auto
// picks one from the picture on load -xlinka
public enum CubemapLayout
{
    Panorama,
    Auto,
    HorizontalStrip,
    VerticalStrip,
    HorizontalCross,
    VerticalCross,
    SphereMap,
}
