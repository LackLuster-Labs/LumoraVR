// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System.Collections.Generic;
using System.Numerics;

namespace Lumora.Audio;

// which output channel each element of a raw data block feeds, outputs in ascending AudioSpeaker bit order
// a numbered channel configuration goes by arrival order within the block, first SCE, second CPE, since encoders cant
// agree on fucking instance tags. a program config element goes by tag
// CONFIGURATION 7 IS READ AS 7.1 WITH SIDES AND BACKS. the standards table calls its first two pairs centre front and
// outside front but 8 channel AAC files carry the front, side and back pairs there, so each pair lands on the
// speakers it was mixed for -xlinka
internal sealed class AacLayout
{
    public const int Single = 0;
    public const int Pair = 1;
    public const int Lfe = 2;

    private const uint FL = 0x1, FR = 0x2, FC = 0x4, LF = 0x8, BL = 0x10, BR = 0x20, FLC = 0x40, FRC = 0x80;
    private const uint BC = 0x100, SL = 0x200, SR = 0x400, TC = 0x800, TFL = 0x1000, TFC = 0x2000, TFR = 0x4000;
    private const uint TBL = 0x8000, TBC = 0x10000, TBR = 0x20000;

    private static readonly uint[] Spares = { BC, SL, SR, FLC, FRC, TC, TFL, TFC, TFR, TBL, TBC, TBR, FC, FL, FR, BL, BR, LF };

    // kind * 16 + key = the output channel, -1 for none. second holds a pairs right channel or the copy of a single
    // channel sent to both sides of a stereo configuration
    private readonly sbyte[] _first = new sbyte[48];
    private readonly sbyte[] _second = new sbyte[48];

    private AacLayout(List<(int Kind, int Key, uint A, uint B)> elements, bool byTag)
    {
        uint mask = 0;
        foreach (var e in elements)
            mask |= e.A | e.B;
        Mask = mask;
        Channels = BitOperations.PopCount(mask);
        ByTag = byTag;
        for (int i = 0; i < 48; i++)
            _first[i] = _second[i] = -1;
        foreach (var e in elements)
        {
            int at = e.Kind * 16 + e.Key;
            _first[at] = (sbyte)Slot(mask, e.A);
            if (e.B != 0)
                _second[at] = (sbyte)Slot(mask, e.B);
        }
    }

    public int Channels { get; }

    public uint Mask { get; }

    public bool ByTag { get; }

    public int First(int kind, int key) => _first[kind * 16 + key];

    public int Second(int kind, int key) => _second[kind * 16 + key];

    // ISO/IEC 14496-3 Table 1.19 and its later additions 11, 12 and 14. null for 0, the reserved ones and 13 which is 22.2
    public static AacLayout? ForConfiguration(int configuration)
    {
        var e = new List<(int, int, uint, uint)>();
        switch (configuration)
        {
            case 1:
                e.Add((Single, 0, FC, 0));
                break;
            case 2:
                e.Add((Pair, 0, FL, FR));
                e.Add((Single, 0, FL, FR));
                break;
            case 3:
                e.Add((Single, 0, FC, 0));
                e.Add((Pair, 0, FL, FR));
                break;
            case 4:
                e.Add((Single, 0, FC, 0));
                e.Add((Pair, 0, FL, FR));
                e.Add((Single, 1, BC, 0));
                break;
            case 5:
                e.Add((Single, 0, FC, 0));
                e.Add((Pair, 0, FL, FR));
                e.Add((Pair, 1, BL, BR));
                break;
            case 6:
                e.Add((Single, 0, FC, 0));
                e.Add((Pair, 0, FL, FR));
                e.Add((Pair, 1, BL, BR));
                e.Add((Lfe, 0, LF, 0));
                break;
            case 7:
            case 12:
                e.Add((Single, 0, FC, 0));
                e.Add((Pair, 0, FL, FR));
                e.Add((Pair, 1, SL, SR));
                e.Add((Pair, 2, BL, BR));
                e.Add((Lfe, 0, LF, 0));
                break;
            case 11:
                e.Add((Single, 0, FC, 0));
                e.Add((Pair, 0, FL, FR));
                e.Add((Pair, 1, SL, SR));
                e.Add((Single, 1, BC, 0));
                e.Add((Lfe, 0, LF, 0));
                break;
            case 14:
                e.Add((Single, 0, FC, 0));
                e.Add((Pair, 0, FL, FR));
                e.Add((Pair, 1, BL, BR));
                e.Add((Lfe, 0, LF, 0));
                e.Add((Pair, 2, TFL, TFR));
                break;
            default:
                return null;
        }
        return new AacLayout(e, false);
    }

    public static AacLayout? ForProgram(AacProgram program, out string? error)
    {
        var e = new List<(int, int, uint, uint)>();
        uint used = 0;
        bool full = false;

        uint Take(uint wanted)
        {
            if (wanted != 0 && (used & wanted) == 0)
            {
                used |= wanted;
                return wanted;
            }
            foreach (uint spare in Spares)
            {
                if ((used & spare) == 0)
                {
                    used |= spare;
                    return spare;
                }
            }
            full = true;
            return 0;
        }

        void Add(int kind, int tag, uint a, uint b)
        {
            uint first = Take(a);
            uint second = kind == Pair ? Take(b) : 0;
            e.Add((kind, tag, first, second));
        }

        int frontPairs = 0;
        foreach (var f in program.Front)
        {
            if (f.Pair)
                frontPairs++;
        }
        int pairIndex = 0;
        foreach (var f in program.Front)
        {
            if (!f.Pair)
            {
                Add(Single, f.Tag, FC, 0);
                continue;
            }
            if (frontPairs >= 2 && pairIndex == 0)
                Add(Pair, f.Tag, FLC, FRC);
            else
                Add(Pair, f.Tag, FL, FR);
            pairIndex++;
        }
        int sidePairs = 0;
        foreach (var s in program.Side)
        {
            if (s.Pair)
                sidePairs++;
            if (s.Pair)
                Add(Pair, s.Tag, SL, SR);
            else
                Add(Single, s.Tag, 0, 0);
        }
        int backPairs = 0;
        foreach (var b in program.Back)
        {
            if (b.Pair)
                backPairs++;
        }
        pairIndex = 0;
        foreach (var b in program.Back)
        {
            if (!b.Pair)
            {
                Add(Single, b.Tag, BC, 0);
                continue;
            }
            if (sidePairs == 0 && backPairs >= 2 && pairIndex == 0)
                Add(Pair, b.Tag, SL, SR);
            else
                Add(Pair, b.Tag, BL, BR);
            pairIndex++;
        }
        foreach (int tag in program.Lfe)
            Add(Lfe, tag, LF, 0);

        if (full)
        {
            error = "this AAC audio has more channels than there are speakers to put them on.";
            return null;
        }
        if (e.Count == 0)
        {
            error = "this AAC audio's channel layout has no channels in it.";
            return null;
        }
        var seen = new HashSet<int>();
        foreach (var (kind, key, _, _) in e)
        {
            if (!seen.Add(kind * 16 + key))
            {
                error = "this AAC audio's channel layout names one element twice.";
                return null;
            }
        }
        error = null;
        return new AacLayout(e, true);
    }

    private static int Slot(uint mask, uint bit) => BitOperations.PopCount(mask & (bit - 1));
}
