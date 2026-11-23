// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

namespace Lumora.Core.Components.UI;

public enum ScreenCanvasFit
{
    // window pixels over PixelScale, so a bigger window shows more of the layout at the same size
    Pixels,
    // the reference width or height or a blend of the two, MatchHeight says which
    WidthOrHeight,
    // the whole reference always fits, the long side of the view gets extra room
    Expand,
    // the reference always fills the view, the long side gets cut
    Shrink,
}
