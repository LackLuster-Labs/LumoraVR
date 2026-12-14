// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using Lumora.Core.Math;
using Lumora.Core.Networking.Sync;

namespace Lumora.Core.Components.Utility;

internal static class RandomValue<T>
{
    public static readonly Func<SeededRandom, T, T, T>? Range;

    // upper bound a fresh component starts with so the first roll isnt from the far end of the type
    public static readonly T DefaultMax;

    public static bool CanRange => Range != null;

    static RandomValue()
    {
        DefaultMax = SyncCoder.GetDefault<T>();

        if (typeof(T) == typeof(float))
        {
            Range = Cast<float>((r, lo, hi) => r.Range(lo, hi));
            DefaultMax = Box(1f);
        }
        else if (typeof(T) == typeof(double))
        {
            Range = Cast<double>((r, lo, hi) => lo + (hi - lo) * r.Value);
            DefaultMax = Box(1d);
        }
        else if (typeof(T) == typeof(int))
        {
            Range = Cast<int>((r, lo, hi) => RangeInclusive(r, lo, hi));
            DefaultMax = Box(1);
        }
        else if (typeof(T) == typeof(long))
        {
            Range = Cast<long>((r, lo, hi) => lo + (long)System.Math.Round((hi - lo) * (double)r.Value));
            DefaultMax = Box(1L);
        }
        else if (typeof(T) == typeof(float2))
        {
            Range = Cast<float2>((r, lo, hi) => new float2(r.Range(lo.x, hi.x), r.Range(lo.y, hi.y)));
            DefaultMax = Box(float2.One);
        }
        else if (typeof(T) == typeof(float3))
        {
            Range = Cast<float3>((r, lo, hi) => r.Range(lo, hi));
            DefaultMax = Box(float3.One);
        }
        else if (typeof(T) == typeof(float4))
        {
            Range = Cast<float4>((r, lo, hi) => new float4(
                r.Range(lo.x, hi.x), r.Range(lo.y, hi.y), r.Range(lo.z, hi.z), r.Range(lo.w, hi.w)));
            DefaultMax = Box(new float4(1f, 1f, 1f, 1f));
        }
        else if (typeof(T) == typeof(floatQ))
        {
            Range = Cast<floatQ>((r, lo, hi) => floatQ.Slerp(lo, hi, r.Value));
            DefaultMax = Box(floatQ.Identity);
        }
        else if (typeof(T) == typeof(color))
        {
            Range = Cast<color>((r, lo, hi) => new color(
                r.Range(lo.r, hi.r), r.Range(lo.g, hi.g), r.Range(lo.b, hi.b), r.Range(lo.a, hi.a)));
            DefaultMax = Box(color.White);
        }
        else if (typeof(T) == typeof(colorHDR))
        {
            Range = Cast<colorHDR>((r, lo, hi) => new colorHDR(
                r.Range(lo.r, hi.r), r.Range(lo.g, hi.g), r.Range(lo.b, hi.b), r.Range(lo.a, hi.a)));
            DefaultMax = Box(colorHDR.White);
        }
    }

    // inclusive both ends, a die goes up to six
    private static int RangeInclusive(SeededRandom random, int low, int high)
    {
        if (high <= low)
            return low;
        long span = (long)high - low + 1L;
        return (int)(low + (long)(random.NextUInt() % (ulong)span));
    }

    private static Func<SeededRandom, T, T, T> Cast<TConcrete>(Func<SeededRandom, TConcrete, TConcrete, TConcrete> op)
        => (Func<SeededRandom, T, T, T>)(object)op;

    private static T Box<TConcrete>(TConcrete value) => (T)(object)value!;
}
