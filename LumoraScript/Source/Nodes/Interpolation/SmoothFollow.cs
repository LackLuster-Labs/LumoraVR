// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Lumora.Core.Math;

namespace Lumora.Script;

[Node("Math/Interpolation/Smooth Follow", Description = "Follows a changing value smoothly over time, easing both the start and the end of the movement.",
    Keywords = "damping, ease toward, follow, towards, smoothing")]
public sealed class SmoothFollow<T> : MemoryNode
{
    public static bool IsValidGenericType
        => typeof(T) == typeof(float) || typeof(T) == typeof(float2) || typeof(T) == typeof(float3) || typeof(T) == typeof(float4)
            || typeof(T) == typeof(color) || typeof(T) == typeof(colorHDR) || typeof(T) == typeof(floatQ);

    public override void Build(FlowBuilder f)
        => f.Follow(f.Input<T>("value"), f.Input("speed", 4f), f.Output<T>("result"), nameof(SmoothToward), stages: 2, speedScale: 2f);
}
