// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System.IO;

namespace Lumora.Audio;

// FLAC frames can differ in length, so each sample's start comes from the track's durations, not a fixed size
internal sealed class Mp4FlacLayout : ClipLayout
{
    // decoded frames at the start of each sample, and one more entry at the end of the last
    private readonly long[] _starts;

    public Mp4FlacLayout(FlacStreamInfo info, Mp4SampleTable table, long[] starts, long priming, long frames, string formatName)
    {
        Info = info;
        Table = table;
        _starts = starts;
        Priming = priming;
        Frames = frames;
        FormatName = formatName;
        int longest = info.MaxBlock;
        for (int i = 1; i < starts.Length; i++)
        {
            if (starts[i] - starts[i - 1] > longest)
                longest = (int)(starts[i] - starts[i - 1]);
        }
        LongestFrame = longest;
    }

    public FlacStreamInfo Info { get; }

    public Mp4SampleTable Table { get; }

    // decoded frames in front of the first heard one
    public long Priming { get; }

    public int LongestFrame { get; }

    public override int Channels => Info.Channels;
    public override int SampleRate => Info.SampleRate;
    public override long Frames { get; }
    public override string FormatName { get; }

    public long StartOf(long sample) => _starts[sample];

    // the sample a decoded frame falls in
    public long SampleAt(long frame)
    {
        int low = 0, high = _starts.Length - 2;
        while (low < high)
        {
            int mid = (low + high + 1) >> 1;
            if (_starts[mid] <= frame)
                low = mid;
            else
                high = mid - 1;
        }
        return low;
    }

    public override ClipDecoder CreateDecoder(Stream stream) => new Mp4FlacDecoder(stream, this);
}
