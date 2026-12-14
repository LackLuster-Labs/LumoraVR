// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections;
using System.IO;

namespace Lumora.Godot.Hooks;

// Read first-face outlines and coverage directly from font tables so lookups do not wait on the font server while glyphs rasterize. - xlinka
internal static class SfntTables
{
    private const uint Collection = 0x74746366; // 'ttcf'
    private const uint Glyf = 0x676C7966, Cff = 0x43464620, Cff2 = 0x43464632, Cmap = 0x636D6170;

    public static bool HasOutlines(string path)
    {
        try
        {
            using var stream = File.OpenRead(path);
            using var reader = new BinaryReader(stream);
            long face = FaceOffset(reader);
            if (face < 0)
                return false;
            return FindTable(reader, face, Glyf) >= 0 || FindTable(reader, face, Cff) >= 0 || FindTable(reader, face, Cff2) >= 0;
        }
        catch (Exception)
        {
            return false;
        }
    }

    // null when the file has no unicode map this can read, the font server takes over then
    public static BitArray? Coverage(string path)
    {
        try
        {
            using var stream = File.OpenRead(path);
            using var reader = new BinaryReader(stream);
            long face = FaceOffset(reader);
            if (face < 0)
                return null;
            long cmap = FindTable(reader, face, Cmap);
            if (cmap < 0)
                return null;
            stream.Position = cmap + 2;
            int records = U16(reader);
            long full = -1, bmp = -1;
            for (int i = 0; i < records; i++)
            {
                int platform = U16(reader), encoding = U16(reader);
                long at = cmap + U32(reader);
                if ((platform == 3 && encoding == 10) || (platform == 0 && encoding is 4 or 6))
                    full = full < 0 ? at : full;
                else if ((platform == 3 && encoding == 1) || (platform == 0 && encoding <= 3))
                    bmp = bmp < 0 ? at : bmp;
            }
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

    private static long FaceOffset(BinaryReader reader)
    {
        reader.BaseStream.Position = 0;
        if (U32(reader) != Collection)
            return 0;
        U32(reader);
        return U32(reader) == 0 ? -1 : U32(reader);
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
