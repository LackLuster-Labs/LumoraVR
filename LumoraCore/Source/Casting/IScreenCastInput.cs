// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using Lumora.Core.Localization;

namespace Lumora.Core.Casting;

// what a cast sends. ENCODE THREAD, once a tick
public interface IScreenCastInput : IDisposable
{
    // the newest picture into rgba, packed RGBA8 width * 4 a row, grown as needed. changed false when it is the same
    // picture as the last grab. false while there is none yet
    bool TryGrab(ref byte[] rgba, out int width, out int height, out bool changed);

    // why there is no picture, empty while it works
    LocaleText Problem { get; }
}
