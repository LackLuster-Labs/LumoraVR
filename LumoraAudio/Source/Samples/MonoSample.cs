// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;

namespace Lumora.Audio;

[StructLayout(LayoutKind.Sequential)]
public readonly struct MonoSample : IAudioSample<MonoSample>
{
    public readonly float value;

    public MonoSample(float value) => this.value = value;

    public int ChannelCount => 1;
    public float this[int channel] => channel == 0 ? value : 0f;
    public float AbsoluteAmplitude => MathF.Abs(value);

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public MonoSample Add(MonoSample sample) => new(value + sample.value);
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public MonoSample Multiply(float v) => new(value * v);
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public MonoSample LerpTo(MonoSample next, float lerp) => new(value + (next.value - value) * lerp);
    public MonoSample ToMono() => this;
    public StereoSample ToStereo() => new(value, value);
}
