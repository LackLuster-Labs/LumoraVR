// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using Lumora.Core.Math;

namespace Lumora.Audio;

public enum AudioShapeKind
{
    // same volume everywhere, no panning
    Global,
    // rolloff from MinDistance to MaxDistance around the output
    Sphere,
}
