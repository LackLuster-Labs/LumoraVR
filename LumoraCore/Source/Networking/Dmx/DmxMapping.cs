// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using Lumora.Core.Math;

namespace Lumora.Core.Networking.Dmx;

// byte and ordinary int channels use 0..255; coarse/fine int pairs use 0..65535; float and colour use 0..1
// bool reads true at 128 and writes 255 or 0; clamp ranges, map NaN to zero and apply no gamma - xlinka
public static class DmxMapping
{
    public const int MaxWidth = DmxColorOrder.MaxLength;

    public const int MaxFine = 65535;

    public static bool Supports<T>()
    {
        var type = typeof(T);
        return type == typeof(byte) || type == typeof(int) || type == typeof(float) || type == typeof(bool) || type == typeof(color) || type == typeof(colorHDR);
    }

    public static int Width<T>(DmxLayout layout)
    {
        if (IsColor<T>())
            return layout is DmxLayout.RgbAlpha or DmxLayout.RgbWhite ? 4 : 3;
        return layout is DmxLayout.CoarseFine or DmxLayout.FineCoarse && (typeof(T) == typeof(int) || typeof(T) == typeof(float)) ? 2 : 1;
    }

    public static void Encode<T>(T value, DmxLayout layout, Span<byte> into)
    {
        switch (value)
        {
            case byte number:
                into[0] = number;
                break;
            case int number when layout is DmxLayout.CoarseFine or DmxLayout.FineCoarse:
                WriteFine(number, layout == DmxLayout.FineCoarse, into);
                break;
            case int number:
                into[0] = (byte)System.Math.Clamp(number, 0, 255);
                break;
            case float level when layout is DmxLayout.CoarseFine or DmxLayout.FineCoarse:
                WriteFine(level, layout == DmxLayout.FineCoarse, into);
                break;
            case float level:
                into[0] = (byte)Scaled(level, 255f);
                break;
            case bool on:
                into[0] = on ? (byte)255 : (byte)0;
                break;
            case color shade:
                EncodeColor(shade, layout, into);
                break;
            case colorHDR shade:
                EncodeColor(DmxColorOrder.FromHdr(shade), layout, into);
                break;
        }
    }

    public static T Decode<T>(ReadOnlySpan<byte> bytes, DmxLayout layout)
    {
        if (typeof(T) == typeof(byte))
            return (T)(object)bytes[0];
        if (typeof(T) == typeof(int))
            return (T)(object)(layout is DmxLayout.CoarseFine or DmxLayout.FineCoarse ? ReadFine(bytes, layout == DmxLayout.FineCoarse) : bytes[0]);
        if (typeof(T) == typeof(float))
            return (T)(object)(layout is DmxLayout.CoarseFine or DmxLayout.FineCoarse ? ReadFine(bytes, layout == DmxLayout.FineCoarse) / (float)MaxFine : bytes[0] / 255f);
        if (typeof(T) == typeof(bool))
            return (T)(object)(bytes[0] >= 128);
        if (typeof(T) == typeof(color))
            return (T)(object)DecodeColor(bytes, layout);
        if (typeof(T) == typeof(colorHDR))
        {
            var shade = DecodeColor(bytes, layout);
            return (T)(object)new colorHDR(shade.r, shade.g, shade.b, shade.a);
        }
        return default!;
    }

    // colour by channel order, only for types IsColor accepts
    public static void Encode<T>(T value, string order, Span<byte> into)
    {
        if (value is colorHDR bright)
            DmxColorOrder.Encode(DmxColorOrder.FromHdr(bright), order, into);
        else if (value is color shade)
            DmxColorOrder.Encode(shade, order, into);
    }

    public static T Decode<T>(ReadOnlySpan<byte> bytes, string order)
    {
        var shade = DmxColorOrder.Decode(bytes, order);
        return typeof(T) == typeof(colorHDR) ? (T)(object)new colorHDR(shade.r, shade.g, shade.b, shade.a) : (T)(object)shade;
    }

    public static byte ToByte(float level) => (byte)Scaled(level, 255f);

    public static byte ToByte(int value) => (byte)System.Math.Clamp(value, 0, 255);

    internal static bool IsColor<T>() => typeof(T) == typeof(color) || typeof(T) == typeof(colorHDR);

    public static void WriteFine(int value, bool fineFirst, Span<byte> into)
    {
        int clamped = System.Math.Clamp(value, 0, MaxFine);
        into[fineFirst ? 1 : 0] = (byte)(clamped >> 8);
        into[fineFirst ? 0 : 1] = (byte)clamped;
    }

    public static void WriteFine(float level, bool fineFirst, Span<byte> into) => WriteFine((int)Scaled(level, MaxFine), fineFirst, into);

    public static int ReadFine(ReadOnlySpan<byte> bytes, bool fineFirst)
        => fineFirst ? (bytes[1] << 8) | bytes[0] : (bytes[0] << 8) | bytes[1];

    private static float Scaled(float level, float top)
    {
        if (float.IsNaN(level) || level <= 0f)
            return 0f;
        return level >= 1f ? top : MathF.Round(level * top, MidpointRounding.AwayFromZero);
    }

    // white takes what the three share, so white comes from the white emitter, not mixing
    private static void EncodeColor(in color shade, DmxLayout layout, Span<byte> into)
    {
        byte r = ToByte(shade.r), g = ToByte(shade.g), b = ToByte(shade.b);
        if (layout == DmxLayout.RgbWhite)
        {
            byte white = System.Math.Min(r, System.Math.Min(g, b));
            r -= white;
            g -= white;
            b -= white;
            into[3] = white;
        }
        else if (layout == DmxLayout.RgbAlpha)
            into[3] = ToByte(shade.a);
        into[0] = r;
        into[1] = g;
        into[2] = b;
    }

    private static color DecodeColor(ReadOnlySpan<byte> bytes, DmxLayout layout)
    {
        int white = layout == DmxLayout.RgbWhite ? bytes[3] : 0;
        float alpha = layout == DmxLayout.RgbAlpha ? bytes[3] / 255f : 1f;
        return new color(System.Math.Min(bytes[0] + white, 255) / 255f, System.Math.Min(bytes[1] + white, 255) / 255f,
            System.Math.Min(bytes[2] + white, 255) / 255f, alpha);
    }
}
