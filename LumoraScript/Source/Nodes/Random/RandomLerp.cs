// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Lumora.Core.Math;

namespace Lumora.Script;

// for an even mix of light, To Linear both colour ends first and To sRGB the result
// a zero quat counts as identity -xlinka
[FormerName("RandomLerpColor", Signature = "color,color")]
[FormerName("RandomSlerp", Signature = "floatQ,floatQ")]
[Node("Math/Random/Random Lerp", Description = "A random point on the straight line from a to b, every point of it as likely: one draw shared by all lanes, where Random Value draws each lane on its own. Colours mix every channel by that one amount; rotations take the shorter turn, every angle along it as likely.",
    Keywords = "random between, random point on line, random rotation between, random gray, random grey")]
public sealed class RandomLerp : ReadNode
{
    public static float2 Run(ScriptContextBase ctx, [Default(0)] float2 a, [Default(1)] float2 b) => a + (b - a) * ctx.Random.NextSingle();
    public static float3 Run(ScriptContextBase ctx, [Default(0)] float3 a, [Default(1)] float3 b) => a + (b - a) * ctx.Random.NextSingle();
    public static float4 Run(ScriptContextBase ctx, [Default(0)] float4 a, [Default(1)] float4 b) => a + (b - a) * ctx.Random.NextSingle();

    [return: Port("color")]
    public static color Run(ScriptContextBase ctx, [Default(0, 0, 0, 1)] color a, [Default(1)] color b) => color.Lerp(a, b, ctx.Random.NextSingle());

    [return: Port("color")]
    public static colorHDR Run(ScriptContextBase ctx, [Default(0, 0, 0, 1)] colorHDR a, [Default(1)] colorHDR b)
        => colorHDR.Lerp(a, b, ctx.Random.NextSingle());

    [return: Port("rotation")]
    public static floatQ Run(ScriptContextBase ctx, [Default(0, 0, 0, 1)] floatQ a, [Default(0, 0, 0, 1)] floatQ b)
        => SphericalBlend.Rotations(a, b, ctx.Random.NextSingle());
}
