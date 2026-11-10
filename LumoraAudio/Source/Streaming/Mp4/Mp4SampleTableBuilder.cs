// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;

namespace Lumora.Audio;

// gathers a tracks samples in file order at probe, runs start where the file says data starts, samples go back to
// back after
// durations summed in the tracks own ticks and kept one by one for codecs with varying sample lengths
internal sealed class Mp4SampleTableBuilder
{
    // past a day of 48 kHz AAC, a table claiming more isnt a sound file
    public const int MaxSamples = 1 << 23;

    // no sound sample comes near this, a bigger one is read as damaged rather than buffered
    public const int MaxSampleBytes = 1 << 20;

    private int[] _sizes = new int[1024];
    private uint[]? _durations;
    private int _timed;
    private int[] _runSamples = new int[64];
    private long[] _runOffsets = new long[64];
    private int _count;
    private int _runs;
    private int _inRun;
    private long _next;

    public int Count => _count;

    // ask before adding, durations one by one, for Durations
    public void KeepDurations() => _durations ??= new uint[1024];

    // each sample's duration in media ticks, as many as were given, up to the table's samples
    public ReadOnlySpan<uint> Durations => _durations == null ? default : _durations.AsSpan(0, Math.Min(_timed, _count));

    // the samples' durations summed, in media ticks
    public long Ticks { get; private set; }

    public void BeginRun(long offset)
    {
        StartRun(offset);
        _inRun = 0;
    }

    public bool Add(int size)
    {
        if (_count >= MaxSamples || size < 0)
            return false;
        if (_runs == 0 || _inRun == Mp4SampleTable.RunStride)
        {
            StartRun(_next);
            _inRun = 0;
        }
        if (_count == _sizes.Length)
            Array.Resize(ref _sizes, Math.Min(MaxSamples, _sizes.Length * 2));
        _sizes[_count++] = size;
        _next += size;
        _inRun++;
        return true;
    }

    public void AddTicks(long ticks)
    {
        if (ticks > 0)
            Ticks += ticks;
    }

    // one sample's duration, in sample order
    public void AddDuration(uint ticks)
    {
        if (_durations == null || _timed >= MaxSamples)
            return;
        if (_timed == _durations.Length)
            Array.Resize(ref _durations, Math.Min(MaxSamples, _durations.Length * 2));
        _durations[_timed++] = ticks;
    }

    // the table over every sample up to the last whose bytes are all inside the file, a file cut short ends where its data does
    public Mp4SampleTable? Build(long fileLength)
    {
        int last = -1;
        int run = 0;
        long offset = 0;
        for (int s = 0; s < _count; s++)
        {
            while (run < _runs && _runSamples[run] <= s)
                offset = _runOffsets[run++];
            int size = _sizes[s];
            if (offset >= 0 && size > 0 && size <= fileLength - offset)
                last = s;
            offset += size;
        }
        if (last < 0)
            return null;
        int count = last + 1;
        int maxSize = 0;
        for (int s = 0; s < count; s++)
        {
            if (_sizes[s] <= MaxSampleBytes && _sizes[s] > maxSize)
                maxSize = _sizes[s];
        }
        int runs = _runs;
        while (runs > 1 && _runSamples[runs - 1] >= count)
            runs--;
        return new Mp4SampleTable(_sizes, count, _runSamples, _runOffsets, runs, maxSize);
    }

    private void StartRun(long offset)
    {
        // a run begun with no sample in it yet is moved, not kept empty
        if (_runs > 0 && _runSamples[_runs - 1] == _count)
            _runs--;
        if (_runs == _runSamples.Length)
        {
            Array.Resize(ref _runSamples, _runs * 2);
            Array.Resize(ref _runOffsets, _runs * 2);
        }
        _runSamples[_runs] = _count;
        _runOffsets[_runs] = offset;
        _runs++;
        _next = offset;
    }
}
