// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using Lumora.Core.Math;

namespace Lumora.Core.Networking.Dmx;

// colour order uses each R/G/B/W/A at most once; W extracts the shared RGB value
// A carries alpha, including when the fixture uses that channel for amber - xlinka
public static class DmxColorOrder
{
    public const int MaxLength = 5;
    public const string Rgb = "RGB";

    public static bool IsValid(string? order)
    {
        if (string.IsNullOrEmpty(order) || order.Length > MaxLength)
            return false;
        int seen = 0;
        foreach (char letter in order)
        {
            int bit = Bit(letter);
            if (bit == 0 || (seen & bit) != 0)
                return false;
            seen |= bit;
        }
        return true;
    }

    private static int Bit(char letter) => char.ToUpperInvariant(letter) switch
    {
        'R' => 1,
        'G' => 2,
        'B' => 4,
        'W' => 8,
        'A' => 16,
        _ => 0,
    };

    public static void Encode(in color shade, string order, Span<byte> into)
    {
        byte r = DmxMapping.ToByte(shade.r), g = DmxMapping.ToByte(shade.g), b = DmxMapping.ToByte(shade.b);
        byte white = 0;
        if (order.Contains('W', StringComparison.OrdinalIgnoreCase))
        {
            white = System.Math.Min(r, System.Math.Min(g, b));
            r -= white;
            g -= white;
            b -= white;
        }
        for (int i = 0; i < order.Length; i++)
        {
            into[i] = char.ToUpperInvariant(order[i]) switch
            {
                'R' => r,
                'G' => g,
                'B' => b,
                'W' => white,
                _ => DmxMapping.ToByte(shade.a),
            };
        }
    }

    public static color Decode(ReadOnlySpan<byte> bytes, string order)
    {
        int r = 0, g = 0, b = 0, white = 0;
        float alpha = 1f;
        for (int i = 0; i < order.Length; i++)
        {
            switch (char.ToUpperInvariant(order[i]))
            {
                case 'R': r = bytes[i]; break;
                case 'G': g = bytes[i]; break;
                case 'B': b = bytes[i]; break;
                case 'W': white = bytes[i]; break;
                default: alpha = bytes[i] / 255f; break;
            }
        }
        return new color(System.Math.Min(r + white, 255) / 255f, System.Math.Min(g + white, 255) / 255f,
            System.Math.Min(b + white, 255) / 255f, alpha);
    }

    // levels past 1 don't fit a channel, scale all down together so the hue stays and the brightest is at full
    public static color FromHdr(in colorHDR shade)
    {
        float most = 1f;
        if (shade.r > most) most = shade.r;
        if (shade.g > most) most = shade.g;
        if (shade.b > most) most = shade.b;
        return new color(Scaled(shade.r, most), Scaled(shade.g, most), Scaled(shade.b, most), shade.a);
    }

    private static float Scaled(float level, float most)
    {
        if (float.IsPositiveInfinity(level))
            return 1f;
        return float.IsInfinity(most) ? 0f : level / most;
    }
}
