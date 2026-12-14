// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System.IO;

namespace Lumora.Audio;

// packet starts on the decoded timeline at 48 kHz come from the track's durations, packets differ in length
internal sealed class Mp4OpusLayout : ClipLayout
{
    // decoded frames at the start of each sample, and one more entry at the end of the last
    private readonly long[] _starts;

    public Mp4OpusLayout(OpusHead head, Mp4SampleTable table, long[] starts, long priming, long frames, string formatName)
    {
        Head = head;
        Table = table;
        _starts = starts;
        Priming = priming;
        Frames = frames;
        FormatName = formatName;
    }

    public OpusHead Head { get; }

    public Mp4SampleTable Table { get; }

    // decoded frames in front of the first heard one, the encoders pre-skip
    public long Priming { get; }

    public override int Channels => Head.Channels;
    public override int SampleRate => OpusPacketDecoder.SampleRate;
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

    public override ClipDecoder CreateDecoder(Stream stream) => new Mp4OpusDecoder(stream, this);
}
