// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Text;

namespace Lumora.Godot.Hooks;

// reads the font tables directly so lookups dont wait on the font server while its busy rasterizing glyphs - xlinka
internal static class SfntTables
{
    private const uint Collection = 0x74746366; // 'ttcf'
    private const uint Glyf = 0x676C7966, Cff = 0x43464620, Cff2 = 0x43464632, Cmap = 0x636D6170;
    private const uint NameTable = 0x6E616D65, Os2 = 0x4F532F32, Fvar = 0x66766172;
    // 'wght' as a number, variable font axes are looked up by tag
    public const int WeightAxis = 0x77676874;
    private const int MostFaces = 64;

    public static bool HasOutlines(string path)
    {
        try
        {
            using var stream = File.OpenRead(path);
            using var reader = new BinaryReader(stream);
            long face = FaceOffset(reader, 0);
            return face >= 0 && Outlines(reader, face);
        }
        catch (Exception)
        {
            return false;
        }
    }

    private static bool Outlines(BinaryReader reader, long face)
        => FindTable(reader, face, Glyf) >= 0 || FindTable(reader, face, Cff) >= 0 || FindTable(reader, face, Cff2) >= 0;

    public static List<FontFace> Faces(string path)
    {
        var faces = new List<FontFace>();
        try
        {
            using var stream = File.OpenRead(path);
            using var reader = new BinaryReader(stream);
            int count = FaceCount(reader);
            for (int i = 0; i < count; i++)
            {
                long face = FaceOffset(reader, i);
                if (face >= 0 && Outlines(reader, face) && Describe(reader, face, path, i) is { } described)
                    faces.Add(described);
            }
        }
        catch (Exception)
        {
        }
        return faces;
    }

    private static FontFace? Describe(BinaryReader reader, long face, string path, int index)
    {
        string family = FamilyOf(reader, face);
        int weight = 400, width = 5;
        bool italic = false, mono = false;
        uint pages = 0;
        long os2 = FindTable(reader, face, Os2);
        if (os2 >= 0)
        {
            var stream = reader.BaseStream;
            stream.Position = os2;
            int version = U16(reader);
            stream.Position = os2 + 4;
            weight = U16(reader);
            width = U16(reader);
            // PANOSE bytes, kind 2 is text and 9 for proportion is fixed width
            stream.Position = os2 + 32;
            int kind = reader.ReadByte();
            stream.Position = os2 + 35;
            mono = kind == 2 && reader.ReadByte() == 9;
            stream.Position = os2 + 62;
            italic = (U16(reader) & 1) != 0;
            if (version >= 1)
            {
                stream.Position = os2 + 78;
                pages = U32(reader);
            }
        }
        if (WeightRange(reader, face) is { } range && range.Min <= 400f && range.Max >= 400f)
            weight = 400;
        return new FontFace(path, index, family, weight, width, italic, mono, pages);
    }

    // null when the weight of the face is fixed. a variable one starts at its thinnest more often than at regular
    public static (float Min, float Default, float Max)? WeightRange(string path, int index)
    {
        try
        {
            using var stream = File.OpenRead(path);
            using var reader = new BinaryReader(stream);
            long face = FaceOffset(reader, index);
            return face < 0 ? null : WeightRange(reader, face);
        }
        catch (Exception)
        {
            return null;
        }
    }

    private static (float Min, float Default, float Max)? WeightRange(BinaryReader reader, long face)
    {
        long fvar = FindTable(reader, face, Fvar);
        if (fvar < 0)
            return null;
        var stream = reader.BaseStream;
        stream.Position = fvar + 4;
        long axes = fvar + U16(reader);
        U16(reader);
        int count = U16(reader), size = U16(reader);
        for (int i = 0; i < count && i < 64; i++)
        {
            stream.Position = axes + (long)i * size;
            if (U32(reader) == WeightAxis)
                return (Fixed(reader), Fixed(reader), Fixed(reader));
        }
        return null;
    }

    private static float Fixed(BinaryReader reader) => (int)U32(reader) / 65536f;

    // the typographic family where there is one, a light or black cut puts its weight in the plain family name
    private static string FamilyOf(BinaryReader reader, long face)
    {
        long name = FindTable(reader, face, NameTable);
        if (name < 0)
            return "";
        var stream = reader.BaseStream;
        stream.Position = name + 2;
        int records = U16(reader);
        long strings = name + U16(reader);
        long best = -1;
        int bestLength = 0, bestScore = 0;
        bool bestWide = true;
        for (int i = 0; i < records && i < 4096; i++)
        {
            stream.Position = name + 6 + (long)i * 12;
            int platform = U16(reader);
            U16(reader);
            int language = U16(reader), id = U16(reader), length = U16(reader), offset = U16(reader);
            if (id is not (1 or 16))
                continue;
            bool english = platform == 3 ? (language & 0x3FF) == 9 : language == 0;
            int score = 1 + (id == 16 ? 1 : 0) + (english ? 4 : 0) + (platform == 3 ? 2 : 0);
            if (score <= bestScore)
                continue;
            (best, bestLength, bestScore, bestWide) = (strings + offset, length, score, platform != 1);
        }
        if (best < 0)
            return "";
        stream.Position = best;
        var bytes = reader.ReadBytes(bestLength);
        return (bestWide ? Encoding.BigEndianUnicode : Encoding.Latin1).GetString(bytes).Trim('\0', ' ');
    }

    public static bool Covers(string path, int index, int codepoint)
    {
        try
        {
            using var stream = File.OpenRead(path);
            using var reader = new BinaryReader(stream);
            long face = FaceOffset(reader, index);
            if (face < 0)
                return false;
            var (full, bmp) = Maps(reader, face);
            return (full >= 0 && Mapped(reader, full, codepoint)) || (bmp >= 0 && Mapped(reader, bmp, codepoint));
        }
        catch (Exception)
        {
            return false;
        }
    }

    private static bool Mapped(BinaryReader reader, long at, int codepoint)
    {
        var stream = reader.BaseStream;
        stream.Position = at;
        int format = U16(reader);
        if (format == 12)
        {
            stream.Position = at + 12;
            long low = 0, high = (long)U32(reader) - 1;
            while (low <= high)
            {
                long middle = (low + high) / 2;
                stream.Position = at + 16 + middle * 12;
                long start = U32(reader), end = U32(reader), glyph = U32(reader);
                if (codepoint < start)
                    high = middle - 1;
                else if (codepoint > end)
                    low = middle + 1;
                else
                    return glyph + (codepoint - start) != 0;
            }
            return false;
        }
        if (format != 4 || codepoint > 0xFFFF)
            return false;
        stream.Position = at + 6;
        int segments = U16(reader) / 2;
        for (int i = 0; i < segments; i++)
        {
            stream.Position = at + 14 + i * 2L;
            if (U16(reader) < codepoint)
                continue;
            long starts = at + 16 + segments * 2L;
            stream.Position = starts + i * 2L;
            int start = U16(reader);
            if (start > codepoint)
                return false;
            stream.Position = starts + segments * 2L + i * 2L;
            int delta = (short)U16(reader);
            long ranges = starts + segments * 4L + i * 2L;
            stream.Position = ranges;
            int range = U16(reader);
            if (range == 0)
                return ((codepoint + delta) & 0xFFFF) != 0;
            stream.Position = ranges + range + (codepoint - start) * 2L;
            int glyph = U16(reader);
            return glyph != 0 && ((glyph + delta) & 0xFFFF) != 0;
        }
        return false;
    }

    private static (long Full, long Bmp) Maps(BinaryReader reader, long face)
    {
        long cmap = FindTable(reader, face, Cmap);
        long full = -1, bmp = -1;
        if (cmap < 0)
            return (full, bmp);
        reader.BaseStream.Position = cmap + 2;
        int records = U16(reader);
        for (int i = 0; i < records; i++)
        {
            int platform = U16(reader), encoding = U16(reader);
            long at = cmap + U32(reader);
            if ((platform == 3 && encoding == 10) || (platform == 0 && encoding is 4 or 6))
                full = full < 0 ? at : full;
            else if ((platform == 3 && encoding == 1) || (platform == 0 && encoding <= 3))
                bmp = bmp < 0 ? at : bmp;
        }
        return (full, bmp);
    }

    // null when the file has no unicode map this can read, the font server takes over then
    public static BitArray? Coverage(string path, int index = 0)
    {
        try
        {
            using var stream = File.OpenRead(path);
            using var reader = new BinaryReader(stream);
            long face = FaceOffset(reader, index);
            if (face < 0)
                return null;
            var (full, bmp) = Maps(reader, face);
            var covered = new BitArray(0x110000);
            bool any = (full >= 0 && Read(reader, full, covered)) | (bmp >= 0 && Read(reader, bmp, covered));
            return any ? covered : null;
        }
        catch (Exception)
        {
            return null;
        }
    }

    private static bool Read(BinaryReader reader, long at, BitArray covered)
    {
        var stream = reader.BaseStream;
        stream.Position = at;
        int format = U16(reader);
        if (format == 12)
        {
            stream.Position = at + 12;
            long groups = U32(reader);
            for (long g = 0; g < groups && g < 1_000_000; g++)
            {
                long start = U32(reader), end = U32(reader), glyph = U32(reader);
                for (long c = start; c <= end && c < 0x110000; c++)
                    if (glyph + (c - start) != 0)
                        covered[(int)c] = true;
            }
            return true;
        }
        if (format != 4)
            return false;
        stream.Position = at + 6;
        int segments = U16(reader) / 2;
        var ends = new int[segments];
        var starts = new int[segments];
        var deltas = new int[segments];
        var ranges = new int[segments];
        stream.Position = at + 14;
        for (int i = 0; i < segments; i++) ends[i] = U16(reader);
        U16(reader);
        for (int i = 0; i < segments; i++) starts[i] = U16(reader);
        for (int i = 0; i < segments; i++) deltas[i] = (short)U16(reader);
        long rangeBase = stream.Position;
        for (int i = 0; i < segments; i++) ranges[i] = U16(reader);
        for (int i = 0; i < segments; i++)
        {
            for (int c = starts[i]; c <= ends[i] && c <= 0xFFFF; c++)
            {
                int glyph;
                if (ranges[i] == 0)
                    glyph = (c + deltas[i]) & 0xFFFF;
                else
                {
                    stream.Position = rangeBase + i * 2 + ranges[i] + (c - starts[i]) * 2;
                    glyph = U16(reader);
                    if (glyph != 0)
                        glyph = (glyph + deltas[i]) & 0xFFFF;
                }
                if (glyph != 0)
                    covered[c] = true;
            }
        }
        return true;
    }

    private static int FaceCount(BinaryReader reader)
    {
        reader.BaseStream.Position = 0;
        if (U32(reader) != Collection)
            return 1;
        U32(reader);
        return (int)System.Math.Min(U32(reader), MostFaces);
    }

    private static long FaceOffset(BinaryReader reader, int index)
    {
        reader.BaseStream.Position = 0;
        if (U32(reader) != Collection)
            return index == 0 ? 0 : -1;
        U32(reader);
        if (index < 0 || index >= U32(reader))
            return -1;
        reader.BaseStream.Position = 12 + index * 4L;
        return U32(reader);
    }

    private static long FindTable(BinaryReader reader, long face, uint tag)
    {
        var stream = reader.BaseStream;
        stream.Position = face + 4;
        int tables = U16(reader);
        stream.Position = face + 12;
        for (int i = 0; i < tables && i < 512; i++)
        {
            uint t = U32(reader);
            U32(reader);
            long offset = U32(reader);
            U32(reader);
            if (t == tag)
                return offset;
        }
        return -1;
    }

    private static int U16(BinaryReader reader)
    {
        int hi = reader.ReadByte();
        return (hi << 8) | reader.ReadByte();
    }

    private static uint U32(BinaryReader reader)
    {
        var b = reader.ReadBytes(4);
        if (b.Length < 4)
            throw new EndOfStreamException();
        return (uint)(b[0] << 24 | b[1] << 16 | b[2] << 8 | b[3]);
    }
}
