// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using Lumora.Core.Math;

namespace Lumora.Script;

// filed as Delta Since Last Run, Delta Per Frame is the FrameChange class, the no-flow one
// class name is what graphs call it so saved graphs keep this one -xlinka
[Node("Math/Delta Since Last Run", Description = "Returns how much a value changed since flow last reached this node. For rotations, returns the turn between them. Delta Per Frame gives the change since last frame with no flow.",
    Keywords = "difference, change since last run")]
public sealed class Delta<T> : FlowNode
{
    public static bool IsValidGenericType
        => typeof(T) == typeof(float) || typeof(T) == typeof(double) || typeof(T) == typeof(int) || typeof(T) == typeof(long)
            || typeof(T) == typeof(uint) || typeof(T) == typeof(ulong) || typeof(T) == typeof(float2) || typeof(T) == typeof(float3)
            || typeof(T) == typeof(float4) || typeof(T) == typeof(int2) || typeof(T) == typeof(int3) || typeof(T) == typeof(int4)
            || typeof(T) == typeof(color) || typeof(T) == typeof(colorHDR) || typeof(T) == typeof(TimeSpan) || typeof(T) == typeof(floatQ);

    public override void Build(FlowBuilder f)
    {
        bool rotation = typeof(T) == typeof(floatQ);
        f.Change(f.Input<T>("value"), f.Output<T>("delta"), f.Out("next"), rotation ? nameof(FromToRotation) : nameof(Subtract),
            previousFirst: rotation);
    }
}
