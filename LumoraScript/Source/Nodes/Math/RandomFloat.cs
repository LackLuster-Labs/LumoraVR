// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using Lumora.Core.Math;

namespace Lumora.Script;

// done in double, max - min can overflow a float and rounding back to float can land on the excluded max
// vectors and colours draw each lane on its own the way one number draws, a random point in the box between min and max -xlinka
[FormerName("RandomVector", Signature = "float2,float2")]
[FormerName("RandomInt", Signature = "int,int")]
[Node("Math/Random/Random Value", Description = "From min up to but not including max. Vectors and colours draw each lane on its own: a random point in the box between them. Whole numbers swap min and max when min is the larger, and give min when they are equal.",
    Keywords = "random float, random number, random integer, dice, random whole number, random float2, random float3, random float4, random position, random color, random colour")]
public sealed class RandomFloat : ReadNode
{
    public static float Run(ScriptContextBase ctx, float min = 0f, float max = 1f)
    {
        float value = (float)(min + ((double)max - min) * ctx.Random.NextSingle());
        return value >= max && min < max ? MathF.BitDecrement(max) : value;
    }

    public static float2 Run(ScriptContextBase ctx, [Default(0)] float2 min, [Default(1)] float2 max)
        => new(Run(ctx, min.x, max.x), Run(ctx, min.y, max.y));

    public static float3 Run(ScriptContextBase ctx, [Default(0)] float3 min, [Default(1)] float3 max)
        => new(Run(ctx, min.x, max.x), Run(ctx, min.y, max.y), Run(ctx, min.z, max.z));

    public static float4 Run(ScriptContextBase ctx, [Default(0)] float4 min, [Default(1)] float4 max)
        => new(Run(ctx, min.x, max.x), Run(ctx, min.y, max.y), Run(ctx, min.z, max.z), Run(ctx, min.w, max.w));

    public static int Run(ScriptContextBase ctx, int min = 0, int max = 100)
    {
        if (max < min)
            (min, max) = (max, min);
        return max == min ? min : ctx.Random.Next(min, max);
    }

    // alpha starts at 1 both ends, so an unset alpha stays opaque
    public static color Run(ScriptContextBase ctx, [Default(0, 0, 0, 1)] color min, [Default(1)] color max)
        => new(Run(ctx, min.r, max.r), Run(ctx, min.g, max.g), Run(ctx, min.b, max.b), Run(ctx, min.a, max.a));

    public static colorHDR Run(ScriptContextBase ctx, [Default(0, 0, 0, 1)] colorHDR min, [Default(1)] colorHDR max)
        => new(Run(ctx, min.r, max.r), Run(ctx, min.g, max.g), Run(ctx, min.b, max.b), Run(ctx, min.a, max.a));
}
