// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;

namespace Lumora.Audio;

// up to eight channels per frame in the source or device's order. speaker assignment lives beside it as a channel
// mask, never in here
// eight floats end to end, so a span casts to floats with stride 8 -xlinka
[StructLayout(LayoutKind.Sequential)]
public readonly struct WideSample : IAudioSample<WideSample>
{
    public const int MaxChannels = 8;

    public readonly float c0;
    public readonly float c1;
    public readonly float c2;
    public readonly float c3;
    public readonly float c4;
    public readonly float c5;
    public readonly float c6;
    public readonly float c7;

    public WideSample(float c0, float c1, float c2 = 0f, float c3 = 0f, float c4 = 0f, float c5 = 0f, float c6 = 0f, float c7 = 0f)
    {
        this.c0 = c0;
        this.c1 = c1;
        this.c2 = c2;
        this.c3 = c3;
        this.c4 = c4;
        this.c5 = c5;
        this.c6 = c6;
        this.c7 = c7;
    }

    public int ChannelCount => MaxChannels;

    public float this[int channel] => channel switch
    {
        0 => c0,
        1 => c1,
        2 => c2,
        3 => c3,
        4 => c4,
        5 => c5,
        6 => c6,
        7 => c7,
        _ => 0f,
    };

    public float AbsoluteAmplitude
        => MathF.Max(MathF.Max(MathF.Max(MathF.Abs(c0), MathF.Abs(c1)), MathF.Max(MathF.Abs(c2), MathF.Abs(c3))),
            MathF.Max(MathF.Max(MathF.Abs(c4), MathF.Abs(c5)), MathF.Max(MathF.Abs(c6), MathF.Abs(c7))));

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public WideSample Add(WideSample s) => new(c0 + s.c0, c1 + s.c1, c2 + s.c2, c3 + s.c3, c4 + s.c4, c5 + s.c5, c6 + s.c6, c7 + s.c7);

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public WideSample Multiply(float v) => new(c0 * v, c1 * v, c2 * v, c3 * v, c4 * v, c5 * v, c6 * v, c7 * v);

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public WideSample LerpTo(WideSample n, float t) => new(
        c0 + (n.c0 - c0) * t, c1 + (n.c1 - c1) * t, c2 + (n.c2 - c2) * t, c3 + (n.c3 - c3) * t,
        c4 + (n.c4 - c4) * t, c5 + (n.c5 - c5) * t, c6 + (n.c6 - c6) * t, c7 + (n.c7 - c7) * t);

    // no layout in here, so these only know the first two channels. a real fold goes through AudioChannelMap
    public MonoSample ToMono() => new((c0 + c1) * 0.5f);
    public StereoSample ToStereo() => new(c0, c1);

    public static WideSample FromStereo(StereoSample s) => new(s.left, s.right);
}
