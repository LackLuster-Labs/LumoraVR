// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Globalization;
using Lumora.Core.Math;

namespace Lumora.Core.Assets;

// a colour grade table as text, LUT_3D_SIZE n then n cubed lines of red green blue, red changing fastest then green
// then blue, the same order a volume keeps its texels in. DOMAIN_MIN and DOMAIN_MAX or LUT_3D_INPUT_RANGE stretch the
// stored numbers back to 0..1. a 1D table is no volume and gets refused -xlinka
public static class CubeLutFile
{
    public const string Extension = ".cube";

    // 256 cubed is 64 MB of texels, past that its not a grade anyone made by hand
    public const int MaxSize = 256;

    public static bool TryRead(string text, out VolumeTexels? texels, out string problem)
    {
        texels = null;
        if (string.IsNullOrEmpty(text))
        {
            problem = "the file is empty";
            return false;
        }
        int size = 0;
        var low = new float3(0f, 0f, 0f);
        var high = new float3(1f, 1f, 1f);
        byte[]? level = null;
        int count = 0, total = 0;
        var parts = new float[3];
        foreach (var raw in text.Split('\n'))
        {
            var line = raw.Trim();
            if (line.Length == 0 || line[0] == '#')
                continue;
            if (char.IsLetter(line[0]))
            {
                var words = line.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
                switch (words[0].ToUpperInvariant())
                {
                    case "LUT_1D_SIZE":
                        problem = "a 1D table holds no volume";
                        return false;
                    case "LUT_3D_SIZE":
                        if (words.Length < 2 || !int.TryParse(words[1], NumberStyles.Integer, CultureInfo.InvariantCulture, out size)
                            || size < 2 || size > MaxSize)
                        {
                            problem = $"the table size '{(words.Length > 1 ? words[1] : "")}' is not between 2 and {MaxSize}";
                            return false;
                        }
                        total = size * size * size;
                        level = new byte[total * 4];
                        break;
                    case "DOMAIN_MIN":
                        if (Three(words, 1, parts))
                            low = new float3(parts[0], parts[1], parts[2]);
                        break;
                    case "DOMAIN_MAX":
                        if (Three(words, 1, parts))
                            high = new float3(parts[0], parts[1], parts[2]);
                        break;
                    case "LUT_3D_INPUT_RANGE":
                        if (words.Length >= 3 && Number(words[1], out float from) && Number(words[2], out float to))
                        {
                            low = new float3(from, from, from);
                            high = new float3(to, to, to);
                        }
                        break;
                }
                continue;
            }
            if (level == null)
            {
                problem = "values come before LUT_3D_SIZE";
                return false;
            }
            var numbers = line.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
            if (!Three(numbers, 0, parts))
            {
                problem = $"line '{(line.Length > 40 ? line.Substring(0, 40) : line)}' is not three numbers";
                return false;
            }
            if (count >= total)
            {
                problem = $"more than the {total} values a {size} table holds";
                return false;
            }
            int at = count * 4;
            level[at] = Byte(parts[0], low.x, high.x);
            level[at + 1] = Byte(parts[1], low.y, high.y);
            level[at + 2] = Byte(parts[2], low.z, high.z);
            level[at + 3] = 255;
            count++;
        }
        if (level == null)
        {
            problem = "no LUT_3D_SIZE line";
            return false;
        }
        if (count != total)
        {
            problem = $"{count} values where a {size} table holds {total}";
            return false;
        }
        texels = VolumeTexels.Create(size, size, size, VolumeTexelFormat.Rgba8, level);
        problem = string.Empty;
        return true;
    }

    // slice z beside slice z - 1 in one row, the strip the grade and volume materials both read
    public static byte[] Strip(VolumeTexels texels, out int width, out int height)
    {
        int w = texels.Width, h = texels.Height, d = texels.Depth;
        width = w * d;
        height = h;
        var level = texels.LevelBytes(0);
        var strip = new byte[(long)width * height * 4];
        for (int z = 0; z < d; z++)
        {
            for (int y = 0; y < h; y++)
            {
                var row = level.Slice(((z * h + y) * w) * 4, w * 4);
                row.CopyTo(strip.AsSpan((y * width + z * w) * 4, w * 4));
            }
        }
        return strip;
    }

    private static bool Three(string[] words, int from, float[] into)
    {
        if (words.Length < from + 3)
            return false;
        for (int i = 0; i < 3; i++)
        {
            if (!Number(words[from + i], out into[i]))
                return false;
        }
        return true;
    }

    private static bool Number(string word, out float value)
        => float.TryParse(word, NumberStyles.Float, CultureInfo.InvariantCulture, out value) && float.IsFinite(value);

    private static byte Byte(float value, float low, float high)
    {
        float span = high - low;
        float t = span > 1e-6f ? (value - low) / span : value;
        return (byte)System.Math.Clamp((int)MathF.Round(t * 255f), 0, 255);
    }
}
