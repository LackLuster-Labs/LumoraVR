// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

namespace Lumora.Core.Components.UI;

// render priority sorts first and offsets only break ties
// world content reaches 111; userspace panels share 111 with larger offsets, overlays use 112..123 and keyboard/lifted UI use 124..127 - xlinka
public static class UserspaceRenderBands
{
    // RenderQueue of the dash and panel composites, the hooks fold it to priority 111 which tops every world band
    public const int SurfaceQueue = 4011;
    public const int DashSurfaceSortingOrder = 20000;
    // userspace panels beside the dash sort above it
    public const int PanelSortingOrder = 20050;
    public const int DashSurface = SurfaceQueue + DashSurfaceSortingOrder;
    // keyboard canvas wins ties with anything else in the top four priorities, its last row keys still stay under the
    // loading card's offset
    public const int KeyboardSortingOrder = 20100;
    // folds to priority 127 for a laser cursor or tip that has to stay over every overlay, unlifted too
    public const int TopQueue = 4027;
    // world loading card, over the dash and under hands and lasers
    public const int LoadingCard = 24200;
    // a tool's notice after a press, over everything else up there including the keyboard, under hands and lasers
    public const int Notice = 24300;
    public const int Hands = 24500;
    public const int DirectLine = 24800;
    public const int DirectCursor = 24900;
    public const int Beam = 24950;
    public const int Cursor = 25005;
}
