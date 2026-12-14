// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;

namespace Lumora.Audio;

// layout matches float2 / Godot Vector2 so a StereoSample span casts to device buffers with no copy
[StructLayout(LayoutKind.Sequential)]
public readonly struct StereoSample : IAudioSample<StereoSample>
{
    public readonly float left;
    public readonly float right;

    public StereoSample(float left, float right)
    {
        this.left = left;
        this.right = right;
    }

    public StereoSample(float amplitude)
    {
        left = amplitude;
        right = amplitude;
    }

    public int ChannelCount => 2;
    public float this[int channel] => channel switch { 0 => left, 1 => right, _ => 0f };
    public float AbsoluteAmplitude => MathF.Max(MathF.Abs(left), MathF.Abs(right));

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public StereoSample Add(StereoSample sample) => new(left + sample.left, right + sample.right);
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public StereoSample Multiply(float v) => new(left * v, right * v);
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public StereoSample Scale(float leftGain, float rightGain) => new(left * leftGain, right * rightGain);
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public StereoSample LerpTo(StereoSample next, float lerp) => new(left + (next.left - left) * lerp, right + (next.right - right) * lerp);
    public MonoSample ToMono() => new((left + right) * 0.5f);
    public StereoSample ToStereo() => this;
}
