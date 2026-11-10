// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using System.IO;

namespace Lumora.Audio;

// MP4/M4A sound from the box tree, one sound track of AAC, ALAC, FLAC or Opus, its decoder setup, where every sample
// lies across movie tables and every fragment, and how much of the decoded sound is heard. MP4 is a right mess
internal static class Mp4Format
{
    private static readonly uint Ftyp = Mp4Box.Tag("ftyp");
    private static readonly uint Moov = Mp4Box.Tag("moov");
    private static readonly uint Moof = Mp4Box.Tag("moof");
    private static readonly uint Mvhd = Mp4Box.Tag("mvhd");
    private static readonly uint Mvex = Mp4Box.Tag("mvex");
    private static readonly uint Trex = Mp4Box.Tag("trex");
    private static readonly uint Trak = Mp4Box.Tag("trak");
    private static readonly uint Tkhd = Mp4Box.Tag("tkhd");
    private static readonly uint Mdia = Mp4Box.Tag("mdia");
    private static readonly uint Mdhd = Mp4Box.Tag("mdhd");
    private static readonly uint Hdlr = Mp4Box.Tag("hdlr");
    private static readonly uint Minf = Mp4Box.Tag("minf");
    private static readonly uint Stbl = Mp4Box.Tag("stbl");
    private static readonly uint Stsd = Mp4Box.Tag("stsd");
    private static readonly uint Stts = Mp4Box.Tag("stts");
    private static readonly uint Stsc = Mp4Box.Tag("stsc");
    private static readonly uint Stsz = Mp4Box.Tag("stsz");
    private static readonly uint Stz2 = Mp4Box.Tag("stz2");
    private static readonly uint Stco = Mp4Box.Tag("stco");
    private static readonly uint Co64 = Mp4Box.Tag("co64");
    private static readonly uint Soun = Mp4Box.Tag("soun");

    // the first sound track of an MP4 or M4A file
    public static ClipLayout? TryRead(ClipByteReader reader, out string? error)
    {
        try
        {
            return Read(reader, out error);
        }
        catch (Exception ex) when (ex is IOException or InvalidDataException or ArgumentException or IndexOutOfRangeException
                                       or OverflowException or NotSupportedException)
        {
            error = "this MP4 file is damaged and could not be read.";
            return null;
        }
    }

    private static ClipLayout? Read(ClipByteReader reader, out string? error)
    {
        error = null;
        long length = reader.Length;
        string name = "MP4";
        Mp4Box moov = default;
        bool haveMoov = false;
        var moofs = new List<long>();
        long position = 0;
        for (int guard = 0; guard < Mp4Box.MaxChildren && Mp4Box.TryRead(reader, position, length, out var box); guard++)
        {
            if (box.Type == Ftyp)
                name = BrandName(reader, box);
            else if (box.Type == Moov && !haveMoov)
            {
                moov = box;
                haveMoov = true;
            }
            else if (box.Type == Moof)
                moofs.Add(box.Start);
            position = box.End;
        }
        if (!haveMoov)
        {
            error = $"this {name} file is incomplete: the index of its contents is missing.";
            return null;
        }

        long movieScale = Timescale(reader, moov, Mvhd);

        // the first enabled sound track this can read, else the first it can read, else why the first cant be. a film
        // with a surround track this cant read and a stereo one it can plays the stereo one -xlinka
        Mp4Box track = default;
        AacConfig? config = null;
        AlacConfig? lossless = null;
        FlacStreamInfo? flac = null;
        OpusHead? opus = null;
        string? refusal = null;
        bool refusalEnabled = false;
        bool anySound = false;
        bool chosenEnabled = false;
        position = moov.Body;
        for (int guard = 0; guard < Mp4Box.MaxChildren && Mp4Box.TryRead(reader, position, moov.End, out var box); guard++)
        {
            position = box.End;
            if (box.Type != Trak || !IsSound(reader, box, out bool enabled))
                continue;
            anySound = true;
            if ((config != null || lossless != null || flac != null || opus != null) && (chosenEnabled || !enabled))
                continue;
            if (!box.TryFindPath(reader, out var stsd, Mdia, Minf, Stbl, Stsd))
                continue;
            if (Mp4SoundEntry.TryRead(reader, stsd, name, out var aac, out var alac, out var streamInfo, out var head, out string? why))
            {
                track = box;
                config = aac;
                lossless = alac;
                flac = streamInfo;
                opus = head;
                chosenEnabled = enabled;
                if (enabled)
                    break;
            }
            else if (refusal == null || (enabled && !refusalEnabled))
            {
                refusal = why;
                refusalEnabled = enabled;
            }
        }
        if (config == null && lossless == null && flac == null && opus == null)
        {
            error = !anySound ? $"this {name} file has no sound track." : refusal ?? $"this {name} file's sound can't be read here.";
            return null;
        }

        uint trackId = TrackId(reader, track);
        long mediaScale = Timescale(reader, track, Mdia, Mdhd);
        if (mediaScale <= 0)
        {
            error = $"this {name} file's sound track has no time base.";
            return null;
        }

        var builder = new Mp4SampleTableBuilder();
        if (flac != null || opus != null)
            builder.KeepDurations();
        if (track.TryFindPath(reader, out var stbl, Mdia, Minf, Stbl))
            ReadSampleTables(reader, stbl, builder);
        if (moofs.Count > 0)
            Mp4Fragments.Add(reader, moofs, trackId, ReadTrex(reader, moov), builder);
        var table = builder.Build(length);
        if (table == null)
        {
            error = $"this {name} file has no sound in it.";
            return null;
        }

        int rate = config?.SampleRate ?? lossless?.SampleRate ?? flac?.SampleRate ?? OpusPacketDecoder.SampleRate;
        long decoded;
        long[]? starts = null;
        if (config != null)
        {
            decoded = (long)table.Count * config.FrameLength;
        }
        else if (flac != null || opus != null)
        {
            // each FLAC frame's or Opus packet's start from the durations, rounded once from the running total so no
            // error builds up
            var durations = builder.Durations;
            starts = new long[table.Count + 1];
            long ticks = 0;
            uint usual = flac != null ? (uint)flac.Value.MaxBlock : (uint)(mediaScale / 50);
            for (int i = 0; i < table.Count; i++)
            {
                starts[i] = Frames(ticks, mediaScale, rate);
                ticks += i < durations.Length ? durations[i] : usual;
            }
            starts[table.Count] = Frames(ticks, mediaScale, rate);
            decoded = starts[table.Count];
        }
        else
        {
            // every ALAC packet holds a full frame but the last, which says how many it holds
            int size = table.Size(table.Count - 1);
            var last = new byte[Math.Min(size, 1024)];
            int got = reader.ReadAt(table.Offset(table.Count - 1), last);
            int lastFrames = AlacDecoder.FramesOf(last.AsSpan(0, got), lossless!.FrameLength);
            decoded = (long)(table.Count - 1) * lossless.FrameLength + (lastFrames > 0 ? lastFrames : lossless.FrameLength);
        }

        long priming = 0;
        long heard = decoded;
        bool edited = Mp4Gapless.TryReadEdit(reader, track, out long mediaTime, out long segment);
        bool tagged = Mp4Gapless.TryReadTag(reader, track, moov, out long delay, out long padding, out long original);
        // an edit list that cuts nothing from the front, as remuxing writes, says less than the encoder's own tag -xlinka
        if (edited && !(mediaTime == 0 && tagged))
        {
            priming = Frames(mediaTime, mediaScale, rate);
            heard = segment > 0 && movieScale > 0 ? Frames(segment, movieScale, rate) : decoded - priming;
        }
        else if (tagged)
        {
            // the tag counts frames as a full decoder hands them out, at twice the core rate under band replication
            long tagRate = config != null && (config.Sbr || mediaScale == 2L * rate) ? 2L * rate : rate;
            priming = Frames(delay, tagRate, rate);
            heard = original > 0 ? Frames(original, tagRate, rate) : decoded - priming - Frames(padding, tagRate, rate);
        }
        else if (opus != null)
        {
            // with no edit list the header's pre-skip is what to cut
            priming = opus.PreSkip;
            heard = decoded - priming;
        }
        else if (builder.Ticks > 0 && flac == null)
        {
            heard = Frames(builder.Ticks, mediaScale, rate);
        }
        priming = Math.Clamp(priming, 0, decoded);
        long frames = Math.Clamp(heard, 0, decoded - priming);
        if (frames <= 0)
        {
            error = $"this {name} file has no sound in it.";
            return null;
        }
        if (config != null)
            return new Mp4AacLayout(config, table, priming, frames, name);
        if (lossless != null)
            return new AlacLayout(lossless, table, priming, frames, name);
        if (flac != null)
            return new Mp4FlacLayout(flac.Value, table, starts!, priming, frames, name);
        return new Mp4OpusLayout(opus!, table, starts!, priming, frames, name);
    }

    // ticks of one time base as frames of the decoded sound, to the nearest frame
    private static long Frames(long ticks, long scale, int rate)
    {
        if (ticks <= 0 || scale <= 0)
            return 0;
        Int128 frames = ((Int128)ticks * rate + scale / 2) / scale;
        return frames > long.MaxValue / 2 ? long.MaxValue / 2 : (long)frames;
    }

    private static string BrandName(ClipByteReader reader, Mp4Box ftyp)
    {
        if (!reader.TryReadUInt32(ftyp.Body, out uint brand))
            return "MP4";
        string major = Mp4Box.Name(brand);
        return major switch
        {
            "M4A " or "M4B " or "M4P " => "M4A",
            "qt  " => "MOV",
            _ => "MP4",
        };
    }

    // a track whose media is sound, enabled as its header says
    private static bool IsSound(ClipByteReader reader, Mp4Box trak, out bool enabled)
    {
        enabled = false;
        if (!trak.TryFindPath(reader, out var hdlr, Mdia, Hdlr) || !reader.TryReadUInt32(hdlr.Body + 8, out uint handler) || handler != Soun)
            return false;
        enabled = !trak.TryFind(reader, Tkhd, out var tkhd) || !tkhd.TryReadVersion(reader, out _, out int flags) || (flags & 1) != 0;
        return true;
    }

    private static uint TrackId(ClipByteReader reader, Mp4Box trak)
    {
        if (!trak.TryFind(reader, Tkhd, out var tkhd) || !tkhd.TryReadVersion(reader, out int version, out _))
            return 0;
        return reader.TryReadUInt32(tkhd.Body + (version == 1 ? 20 : 12), out uint id) ? id : 0;
    }

    // a movie or media header's time base
    private static long Timescale(ClipByteReader reader, Mp4Box holder, params uint[] path)
    {
        if (!holder.TryFindPath(reader, out var header, path) || !header.TryReadVersion(reader, out int version, out _))
            return 0;
        return reader.TryReadUInt32(header.Body + (version == 1 ? 20 : 12), out uint scale) ? scale : 0;
    }

    // track id -> default sample duration and size, for fragments that leave them out
    private static Dictionary<uint, (uint Duration, uint Size)> ReadTrex(ClipByteReader reader, Mp4Box moov)
    {
        var defaults = new Dictionary<uint, (uint, uint)>();
        if (!moov.TryFind(reader, Mvex, out var mvex))
            return defaults;
        Span<byte> body = stackalloc byte[24];
        long position = mvex.Body;
        for (int guard = 0; guard < Mp4Box.MaxChildren && Mp4Box.TryRead(reader, position, mvex.End, out var box); guard++)
        {
            position = box.End;
            if (box.Type != Trex || box.Length < 24 || reader.ReadAt(box.Body, body) != 24)
                continue;
            uint id = Be32(body[4..]);
            defaults[id] = (Be32(body[12..]), Be32(body[16..]));
        }
        return defaults;
    }

    // the movies own sample tables, sizes, the chunks they sit in, durations
    private static void ReadSampleTables(ClipByteReader reader, Mp4Box stbl, Mp4SampleTableBuilder builder)
    {
        var table = new Mp4TableReader(reader);

        long[] chunks;
        if (stbl.TryFind(reader, Stco, out var stco))
            chunks = ReadChunkOffsets(table, stco, false);
        else if (stbl.TryFind(reader, Co64, out var co64))
            chunks = ReadChunkOffsets(table, co64, true);
        else
            return;
        if (chunks.Length == 0)
            return;

        // runs of chunks with the same sample count, first chunk counted from 1 and samples in each
        uint[] runFirst = Array.Empty<uint>();
        uint[] runSamples = Array.Empty<uint>();
        if (stbl.TryFind(reader, Stsc, out var stsc))
        {
            table.Start(stsc, 4);
            if (table.TryReadUInt32(out uint entries))
            {
                int count = (int)Math.Min(Math.Min(entries, (ulong)Math.Max(0, stsc.Length - 8) / 12), Mp4SampleTableBuilder.MaxSamples);
                runFirst = new uint[count];
                runSamples = new uint[count];
                for (int i = 0; i < count; i++)
                {
                    if (!table.TryReadUInt32(out runFirst[i]) || !table.TryReadUInt32(out runSamples[i]) || !table.Skip(4))
                    {
                        Array.Resize(ref runFirst, i);
                        Array.Resize(ref runSamples, i);
                        break;
                    }
                }
            }
        }
        if (runFirst.Length == 0)
            return;

        // sizes read in step with the chunk walk, the only table read from the file while it runs
        uint fixedSize = 0;
        uint total = 0;
        int fieldBits = 32;
        if (stbl.TryFind(reader, Stsz, out var stsz))
        {
            table.Start(stsz, 4);
            if (!table.TryReadUInt32(out fixedSize) || !table.TryReadUInt32(out total))
                return;
            if (fixedSize == 0)
                total = (uint)Math.Min(total, (ulong)Math.Max(0, stsz.Length - 12) / 4);
        }
        else if (stbl.TryFind(reader, Stz2, out var stz2))
        {
            table.Start(stz2, 4);
            if (!table.TryReadUInt32(out uint field) || !table.TryReadUInt32(out total))
                return;
            fieldBits = (int)(field & 0xFF);
            if (fieldBits != 4 && fieldBits != 8 && fieldBits != 16)
                return;
            total = (uint)Math.Min(total, (ulong)Math.Max(0, stz2.Length - 12) * 8 / (uint)fieldBits);
        }
        else
        {
            return;
        }

        long sample = 0;
        int run = 0;
        int pendingNibble = -1;
        for (long chunk = 1; chunk <= chunks.Length && sample < total; chunk++)
        {
            while (run + 1 < runFirst.Length && runFirst[run + 1] <= chunk)
                run++;
            if (runFirst[run] > chunk)
                continue;
            builder.BeginRun(chunks[chunk - 1]);
            for (uint i = 0; i < runSamples[run] && sample < total; i++, sample++)
            {
                uint size;
                if (fixedSize != 0)
                {
                    size = fixedSize;
                }
                else if (fieldBits == 32)
                {
                    if (!table.TryReadUInt32(out size))
                        return;
                }
                else if (fieldBits == 16)
                {
                    if (!table.TryReadUInt16(out int value))
                        return;
                    size = (uint)value;
                }
                else if (fieldBits == 8)
                {
                    if (!table.TryReadUInt8(out int value))
                        return;
                    size = (uint)value;
                }
                else
                {
                    if (pendingNibble >= 0)
                    {
                        size = (uint)pendingNibble;
                        pendingNibble = -1;
                    }
                    else
                    {
                        if (!table.TryReadUInt8(out int pair))
                            return;
                        size = (uint)(pair >> 4);
                        pendingNibble = pair & 0xF;
                    }
                }
                if (size > int.MaxValue || !builder.Add((int)size))
                    return;
            }
        }

        if (stbl.TryFind(reader, Stts, out var stts))
        {
            table.Start(stts, 4);
            if (table.TryReadUInt32(out uint entries))
            {
                long timed = 0;
                for (uint i = 0; i < entries; i++)
                {
                    if (!table.TryReadUInt32(out uint count) || !table.TryReadUInt32(out uint delta))
                        break;
                    builder.AddTicks((long)count * delta);
                    for (uint j = 0; j < count && timed < builder.Count; j++, timed++)
                        builder.AddDuration(delta);
                }
            }
        }
    }

    private static long[] ReadChunkOffsets(Mp4TableReader table, Mp4Box box, bool wide)
    {
        table.Start(box, 4);
        if (!table.TryReadUInt32(out uint entries))
            return Array.Empty<long>();
        int count = (int)Math.Min(Math.Min(entries, (ulong)Math.Max(0, box.Length - 8) / (wide ? 8u : 4u)), Mp4SampleTableBuilder.MaxSamples);
        var offsets = new long[count];
        for (int i = 0; i < count; i++)
        {
            if (wide)
            {
                if (!table.TryReadUInt64(out ulong offset))
                    return offsets[..i];
                offsets[i] = offset > long.MaxValue ? -1 : (long)offset;
            }
            else
            {
                if (!table.TryReadUInt32(out uint offset))
                    return offsets[..i];
                offsets[i] = offset;
            }
        }
        return offsets;
    }

    private static uint Be32(ReadOnlySpan<byte> b) => (uint)(b[0] << 24 | b[1] << 16 | b[2] << 8 | b[3]);
}
