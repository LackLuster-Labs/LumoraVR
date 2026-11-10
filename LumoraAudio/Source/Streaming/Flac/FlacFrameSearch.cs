// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;

namespace Lumora.Audio;

// frames found by sync code. compressed audio is full of bloody bytes that look like one
// a candidate only counts once its header CRC-8 holds, it agrees with STREAMINFO, and the whole frame decodes with
// CRC-16 holding
// a false frame would play as noise and put the timeline anywhere -xlinka
internal static class FlacFrameSearch
{
    private const int ScanBytes = 1 << 14;
    private const int BackChunk = 1 << 16;

    // the frame starting exactly at offset, decoded into decoder
    public static bool DecodeAt(FlacByteWindow window, FlacFrameDecoder decoder, long offset)
    {
        int want = decoder.ExpectedBytes;
        while (true)
        {
            var data = window.At(offset, want);
            var status = decoder.Decode(data);
            if (status == FlacFrameStatus.Decoded)
                return true;
            if (status == FlacFrameStatus.Damaged || data.Length < want || want >= decoder.MostBytes)
                return false;
            want = (int)Math.Min(Math.Max((long)want * 2, data.Length + 1L), decoder.MostBytes);
        }
    }

    // first frame that decodes starting in from..limit, of either blocking strategy when variable is null or the streams own
    public static bool FindNext(FlacByteWindow window, FlacFrameDecoder decoder, long from, long limit, bool? variable,
        out long offset)
    {
        offset = -1;
        limit = Math.Min(limit, window.End);
        long at = Math.Max(0, from);
        while (at < limit)
        {
            var data = window.At(at, ScanBytes);
            if (data.Length < 2)
                return false;
            int length = (int)Math.Min(data.Length - 1, limit - at);
            int found = data[..length].IndexOf((byte)0xFF);
            if (found < 0)
            {
                at += length;
                continue;
            }
            long candidate = at + found;
            if (IsSync(data[found + 1], variable) && DecodeAt(window, decoder, candidate))
            {
                offset = candidate;
                return true;
            }
            at = candidate + 1;
        }
        return false;
    }

    // last frame that decodes, searched back from the end a chunk at a time, none before floor
    // normally in the last chunk, so length comes from a few KB, not a walk over the file
    public static bool FindLast(FlacByteWindow window, FlacFrameDecoder decoder, long floor, bool variable, out long offset)
    {
        offset = -1;
        var chunk = new byte[BackChunk + 1];
        long top = window.End;
        while (top > floor)
        {
            long bottom = Math.Max(floor, top - BackChunk);
            int span = (int)(top - bottom);
            int got = window.Copy(bottom, chunk.AsSpan(0, span + 1));
            int i = Math.Min(span, got) - 1;
            while (i >= 0)
            {
                i = chunk.AsSpan(0, i + 1).LastIndexOf((byte)0xFF);
                if (i < 0)
                    break;
                if (i + 1 < got && IsSync(chunk[i + 1], variable) && DecodeAt(window, decoder, bottom + i))
                {
                    offset = bottom + i;
                    return true;
                }
                i--;
            }
            top = bottom;
        }
        return false;
    }

    private static bool IsSync(byte second, bool? variable)
        => variable switch
        {
            null => (second & 0xFE) == 0xF8,
            true => second == 0xF9,
            false => second == 0xF8,
        };
}
