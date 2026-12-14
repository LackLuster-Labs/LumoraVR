// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System.Collections.Generic;

namespace Lumora.Audio;

// one tracks samples in every movie fragment per ISO/IEC 14496-12 8.8, each track fragment header gives a base offset
// and defaults, each run its samples
// offsets per the standard, explicit base, else the fragments own start when the header says so or for its first
// track fragment, else the end of the previous track fragments data. convoluted as fuck
// a run with no offset of its own starts where the one before ended
internal static class Mp4Fragments
{
    private static readonly uint Traf = Mp4Box.Tag("traf");
    private static readonly uint Tfhd = Mp4Box.Tag("tfhd");
    private static readonly uint Trun = Mp4Box.Tag("trun");

    private const int BaseOffsetPresent = 0x1;
    private const int DescriptionPresent = 0x2;
    private const int DurationPresent = 0x8;
    private const int SizePresent = 0x10;
    private const int FlagsPresent = 0x20;
    private const int BaseIsMoof = 0x20000;

    private const int RunOffsetPresent = 0x1;
    private const int RunFirstFlagsPresent = 0x4;
    private const int RunDurations = 0x100;
    private const int RunSizes = 0x200;
    private const int RunFlags = 0x400;
    private const int RunTimeOffsets = 0x800;

    public static void Add(ClipByteReader reader, List<long> moofs, uint trackId, Dictionary<uint, (uint Duration, uint Size)> trex,
        Mp4SampleTableBuilder builder)
    {
        var table = new Mp4TableReader(reader);
        foreach (long at in moofs)
        {
            if (!Mp4Box.TryRead(reader, at, reader.Length, out var moof))
                continue;
            long dataEnd = moof.Start;
            bool first = true;
            long position = moof.Body;
            for (int guard = 0; guard < Mp4Box.MaxChildren && Mp4Box.TryRead(reader, position, moof.End, out var traf); guard++)
            {
                position = traf.End;
                if (traf.Type != Traf || !traf.TryFind(reader, Tfhd, out var tfhd))
                    continue;
                table.Start(tfhd);
                if (!table.TryReadUInt32(out uint head) || !table.TryReadUInt32(out uint id))
                    continue;
                int flags = (int)(head & 0xFFFFFF);
                long baseOffset;
                if ((flags & BaseOffsetPresent) != 0)
                {
                    if (!table.TryReadUInt64(out ulong explicitBase) || explicitBase > long.MaxValue)
                        continue;
                    baseOffset = (long)explicitBase;
                }
                else
                {
                    baseOffset = (flags & BaseIsMoof) != 0 || first ? moof.Start : dataEnd;
                }
                trex.TryGetValue(id, out var defaults);
                uint duration = defaults.Duration;
                uint size = defaults.Size;
                if ((flags & DescriptionPresent) != 0 && !table.Skip(4))
                    continue;
                if ((flags & DurationPresent) != 0 && !table.TryReadUInt32(out duration))
                    continue;
                if ((flags & SizePresent) != 0 && !table.TryReadUInt32(out size))
                    continue;
                first = false;
                bool ours = id == trackId;
                dataEnd = baseOffset;
                if (!AddRuns(reader, table, traf, ours, baseOffset, duration, size, builder, ref dataEnd))
                    return;
            }
        }
    }

    // false once the table is full
    private static bool AddRuns(ClipByteReader reader, Mp4TableReader table, Mp4Box traf, bool ours, long baseOffset, uint defaultDuration,
        uint defaultSize, Mp4SampleTableBuilder builder, ref long dataEnd)
    {
        long position = traf.Body;
        for (int guard = 0; guard < Mp4Box.MaxChildren && Mp4Box.TryRead(reader, position, traf.End, out var trun); guard++)
        {
            position = trun.End;
            if (trun.Type != Trun)
                continue;
            table.Start(trun);
            if (!table.TryReadUInt32(out uint head) || !table.TryReadUInt32(out uint count))
                continue;
            int flags = (int)(head & 0xFFFFFF);
            long start = dataEnd;
            if ((flags & RunOffsetPresent) != 0)
            {
                if (!table.TryReadUInt32(out uint offset))
                    continue;
                start = baseOffset + (int)offset;
            }
            if ((flags & RunFirstFlagsPresent) != 0 && !table.Skip(4))
                continue;

            bool perSample = (flags & (RunDurations | RunSizes | RunFlags | RunTimeOffsets)) != 0;
            if (!ours && !perSample)
            {
                dataEnd = start + (long)count * defaultSize;
                continue;
            }
            if (ours)
                builder.BeginRun(start);
            long end = start;
            for (uint i = 0; i < count; i++)
            {
                uint duration = defaultDuration;
                uint size = defaultSize;
                if ((flags & RunDurations) != 0 && !table.TryReadUInt32(out duration))
                    break;
                if ((flags & RunSizes) != 0 && !table.TryReadUInt32(out size))
                    break;
                if ((flags & RunFlags) != 0 && !table.Skip(4))
                    break;
                if ((flags & RunTimeOffsets) != 0 && !table.Skip(4))
                    break;
                if (ours)
                {
                    if (size > int.MaxValue || !builder.Add((int)size))
                        return false;
                    builder.AddTicks(duration);
                    builder.AddDuration(duration);
                }
                end += size;
            }
            dataEnd = end;
        }
        return true;
    }
}
