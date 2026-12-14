// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using Lumora.Core.Math;

namespace Lumora.Script;

// filed as Delta Per Frame, class name stays so saved graphs keep it. the Delta class is Delta Since Last Run -xlinka
[Node("Math/Delta Per Frame", Description = "How much a value changed since last frame, with no flow needed: this value minus last frame's, or for a rotation the turn from last frame's to this. None the first time. Delta Since Last Run measures between flow runs instead.",
    Keywords = "frame change, change since last frame, difference")]
public sealed class FrameChange<T> : MemoryNode
{
    public static bool IsValidGenericType
        => typeof(T) == typeof(float) || typeof(T) == typeof(double) || typeof(T) == typeof(int) || typeof(T) == typeof(long)
            || typeof(T) == typeof(float2) || typeof(T) == typeof(float3) || typeof(T) == typeof(float4) || typeof(T) == typeof(int2)
            || typeof(T) == typeof(int3) || typeof(T) == typeof(int4) || typeof(T) == typeof(color) || typeof(T) == typeof(colorHDR)
            || typeof(T) == typeof(TimeSpan) || typeof(T) == typeof(floatQ);

    public override void Build(FlowBuilder f)
    {
        bool rotation = typeof(T) == typeof(floatQ);
        f.FrameDelta(f.Input<T>("value"), f.Output<T>("delta"), rotation ? nameof(FromToRotation) : nameof(Subtract), previousFirst: rotation);
    }
}
