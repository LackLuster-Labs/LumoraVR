// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

namespace Lumora.Core.Input;

// a face tracker something else already runs inside the game. the settings row says who holds it rather than offer a
// toggle that does nothing - xlinka
public static class FaceTrackingHolder
{
    // the module that holds SRanipal in this process, null while the game may use it
    public static string? SRanipal { get; set; }
}
