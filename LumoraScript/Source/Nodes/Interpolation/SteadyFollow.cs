// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Lumora.Core.Math;

namespace Lumora.Script;

// keeps its position between frames, starts at the first value. evaluated twice in a frame it still moves once -xlinka
[Node("Math/Interpolation/Steady Follow", Description = "Follows value at a steady rate: where it is moves toward value by speed units a second (degrees a second for a rotation) and stops on it, the way Move Toward steps.",
    Keywords = "linear follow, constant speed, towards")]
public sealed class SteadyFollow<T> : MemoryNode
{
    public static bool IsValidGenericType
        => typeof(T) == typeof(float) || typeof(T) == typeof(float2) || typeof(T) == typeof(float3) || typeof(T) == typeof(float4)
            || typeof(T) == typeof(color) || typeof(T) == typeof(colorHDR) || typeof(T) == typeof(floatQ);

    // rotation speed is in degrees, hence the 90 default, 1 deg/s would barely move -xlinka
    public override void Build(FlowBuilder f)
        => f.Follow(f.Input<T>("value"), f.Input("speed", typeof(T) == typeof(floatQ) ? 90f : 1f), f.Output<T>("result"), nameof(MoveToward));
}
