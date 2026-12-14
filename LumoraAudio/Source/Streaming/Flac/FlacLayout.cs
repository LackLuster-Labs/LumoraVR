// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.IO;

namespace Lumora.Audio;

// every frame header carries its own timeline position, so a damaged stretch plays as silence of exactly its length
// and a seek lands anywhere without an index
internal sealed class FlacLayout : ClipLayout
{
    private readonly long[] _seekSamples;
    private readonly long[] _seekOffsets;
    private readonly bool _numbersAreSamples;
    private readonly int _nominalBlock;
    private readonly long _origin;
    private readonly uint _channelMask;

    public FlacLayout(in FlacStreamInfo info, long frames, uint channelMask, long firstFrame, long firstSample, long audioEnd,
        bool variable, bool numbersAreSamples, int nominalBlock, long origin, long[] seekSamples, long[] seekOffsets)
    {
        Info = info;
        Frames = frames;
        _channelMask = channelMask;
        FirstFrame = firstFrame;
        FirstSample = firstSample;
        AudioEnd = audioEnd;
        Variable = variable;
        _numbersAreSamples = numbersAreSamples;
        _nominalBlock = nominalBlock;
        _origin = origin;
        _seekSamples = seekSamples;
        _seekOffsets = seekOffsets;
    }

    public FlacStreamInfo Info { get; }

    public override int Channels => Info.Channels;
    public override int SampleRate => Info.SampleRate;
    public override long Frames { get; }
    public override uint ChannelMask => _channelMask;
    public override string FormatName => "FLAC";

    // the first frame that decodes, and its place on the timeline
    public long FirstFrame { get; }
    public long FirstSample { get; }

    public long AudioEnd { get; }

    public bool Variable { get; }

    public int SeekPoints => _seekSamples.Length;

    // a frame's first sample on the clip's timeline
    public long StartOf(in FlacFrameHeader header)
        => (_numbersAreSamples ? header.Number : header.Number * _nominalBlock) - _origin;

    // seek tables last point at or before frame and the point after it, audio end when none
    public bool SeekPoint(long frame, out long offset, out long sample, out long nextOffset, out long nextSample)
    {
        offset = sample = 0;
        nextOffset = AudioEnd;
        nextSample = Frames;
        int low = 0, high = _seekSamples.Length - 1, found = -1;
        while (low <= high)
        {
            int mid = (low + high) >> 1;
            if (_seekSamples[mid] <= frame)
            {
                found = mid;
                low = mid + 1;
            }
            else
            {
                high = mid - 1;
            }
        }
        if (found < 0)
            return false;
        offset = _seekOffsets[found];
        sample = _seekSamples[found];
        if (found + 1 < _seekSamples.Length)
        {
            nextOffset = _seekOffsets[found + 1];
            nextSample = _seekSamples[found + 1];
        }
        return true;
    }

    public override ClipDecoder CreateDecoder(Stream stream) => new FlacClipDecoder(stream, this);
}
