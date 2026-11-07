// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using Lumora.Core.Math;

namespace Lumora.Nexus.Protocol;

public static class StreamCoder
{
    private static readonly Dictionary<Type, int> Coded = new()
    {
        [typeof(float)] = 1,
        [typeof(double)] = 1,
        [typeof(float2)] = 2,
        [typeof(float3)] = 3,
        [typeof(float4)] = 4,
        [typeof(floatQ)] = 4,
        [typeof(color)] = 4,
    };

    // false = callers fall back to full precision
    public static bool SupportsQuantization(Type type) => Coded.ContainsKey(type);

    public static int ComponentCount(Type type) => Coded.TryGetValue(type, out var n) ? n : 0;

    // no length prefix on the wire
    public static int QuantizedByteCount<T>(int bits) => (ComponentCount(typeof(T)) * bits + 7) / 8;

    public static void EncodeQuantized<T>(BitWriter bw, T value, T min, T max, int bits)
    {
        int n = Components<T>();
        Span<float> v = stackalloc float[4];
        Span<float> lo = stackalloc float[4];
        Span<float> hi = stackalloc float[4];
        Extract(value, v); Extract(min, lo); Extract(max, hi);
        for (int i = 0; i < n; i++)
            bw.WriteBits(Quantization.Quantize(v[i], lo[i], hi[i], bits), bits);
    }

    public static T DecodeQuantized<T>(BitReader br, T min, T max, int bits)
    {
        int n = Components<T>();
        Span<float> v = stackalloc float[4];
        Span<float> lo = stackalloc float[4];
        Span<float> hi = stackalloc float[4];
        Extract(min, lo); Extract(max, hi);
        for (int i = 0; i < n; i++)
            v[i] = Quantization.Dequantize(br.ReadBits(bits), lo[i], hi[i], bits);
        return Compose<T>(v);
    }

    // quantizes (value - previous) per component in the small delta range, decoded as previous + delta
    // slow values spend fewer bits than a full frame. periodic full keyframes bound the drift from a lost frame -xlinka
    public static void EncodeDelta<T>(BitWriter bw, T value, T previous, T deltaMin, T deltaMax, int bits)
    {
        int n = Components<T>();
        Span<float> v = stackalloc float[4];
        Span<float> p = stackalloc float[4];
        Span<float> lo = stackalloc float[4];
        Span<float> hi = stackalloc float[4];
        Extract(value, v); Extract(previous, p); Extract(deltaMin, lo); Extract(deltaMax, hi);
        for (int i = 0; i < n; i++)
            bw.WriteBits(Quantization.Quantize(v[i] - p[i], lo[i], hi[i], bits), bits);
    }

    public static T DecodeDelta<T>(BitReader br, T previous, T deltaMin, T deltaMax, int bits)
    {
        int n = Components<T>();
        Span<float> v = stackalloc float[4];
        Span<float> p = stackalloc float[4];
        Span<float> lo = stackalloc float[4];
        Span<float> hi = stackalloc float[4];
        Extract(previous, p); Extract(deltaMin, lo); Extract(deltaMax, hi);
        for (int i = 0; i < n; i++)
            v[i] = p[i] + Quantization.Dequantize(br.ReadBits(bits), lo[i], hi[i], bits);
        return Compose<T>(v);
    }

    private static int Components<T>()
    {
        if (typeof(T) == typeof(float) || typeof(T) == typeof(double)) return 1;
        if (typeof(T) == typeof(float2)) return 2;
        if (typeof(T) == typeof(float3)) return 3;
        if (typeof(T) == typeof(float4) || typeof(T) == typeof(floatQ) || typeof(T) == typeof(color)) return 4;
        throw new KeyNotFoundException($"No quantized coder for {typeof(T)}.");
    }

    private static void Extract<T>(T value, Span<float> c)
    {
        if (typeof(T) == typeof(float)) { c[0] = Unsafe.As<T, float>(ref value); return; }
        if (typeof(T) == typeof(double)) { c[0] = (float)Unsafe.As<T, double>(ref value); return; }
        if (typeof(T) == typeof(float2)) { var a = Unsafe.As<T, float2>(ref value); c[0] = a.x; c[1] = a.y; return; }
        if (typeof(T) == typeof(float3)) { var a = Unsafe.As<T, float3>(ref value); c[0] = a.x; c[1] = a.y; c[2] = a.z; return; }
        if (typeof(T) == typeof(float4)) { var a = Unsafe.As<T, float4>(ref value); c[0] = a.x; c[1] = a.y; c[2] = a.z; c[3] = a.w; return; }
        if (typeof(T) == typeof(floatQ)) { var a = Unsafe.As<T, floatQ>(ref value); c[0] = a.x; c[1] = a.y; c[2] = a.z; c[3] = a.w; return; }
        if (typeof(T) == typeof(color)) { var a = Unsafe.As<T, color>(ref value); c[0] = a.r; c[1] = a.g; c[2] = a.b; c[3] = a.a; return; }
        throw new KeyNotFoundException($"No quantized coder for {typeof(T)}.");
    }

    private static T Compose<T>(ReadOnlySpan<float> c)
    {
        if (typeof(T) == typeof(float)) { float v = c[0]; return Unsafe.As<float, T>(ref v); }
        if (typeof(T) == typeof(double)) { double v = c[0]; return Unsafe.As<double, T>(ref v); }
        if (typeof(T) == typeof(float2)) { var v = new float2(c[0], c[1]); return Unsafe.As<float2, T>(ref v); }
        if (typeof(T) == typeof(float3)) { var v = new float3(c[0], c[1], c[2]); return Unsafe.As<float3, T>(ref v); }
        if (typeof(T) == typeof(float4)) { var v = new float4(c[0], c[1], c[2], c[3]); return Unsafe.As<float4, T>(ref v); }
        // renormalize so quantization or delta error can't leave the quat non-unit
        if (typeof(T) == typeof(floatQ)) { var v = new floatQ(c[0], c[1], c[2], c[3]).Normalized; return Unsafe.As<floatQ, T>(ref v); }
        if (typeof(T) == typeof(color)) { var v = new color(c[0], c[1], c[2], c[3]); return Unsafe.As<color, T>(ref v); }
        throw new KeyNotFoundException($"No quantized coder for {typeof(T)}.");
    }
}
