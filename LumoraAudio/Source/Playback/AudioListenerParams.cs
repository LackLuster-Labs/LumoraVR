// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using Lumora.Core.Math;

namespace Lumora.Audio;

public struct AudioListenerParams
{
    public float3 Position;
    public floatQ Rotation;
    public float3 Velocity;

    public static AudioListenerParams Default => new() { Rotation = floatQ.Identity };
}
