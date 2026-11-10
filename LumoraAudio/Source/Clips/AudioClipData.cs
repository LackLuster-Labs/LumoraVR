// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;

namespace Lumora.Audio;

// interleaved float PCM decoded whole at the files own channels and rate, or a long clip decoded as it plays with
// Stream set and Samples empty
// players read through a tap. data never gets touched after load so any number of players share one clip -xlinka
public sealed class AudioClipData
{
    private ClipTap? _shared;

    // 2 x channels stereo fold for frames past two channels, null at two or fewer
    private readonly float[]? _fold;

    public AudioClipData(float[] samples, int channels, int sampleRate, uint channelMask = 0)
    {
        if (channels <= 0) throw new ArgumentOutOfRangeException(nameof(channels));
        if (sampleRate <= 0) throw new ArgumentOutOfRangeException(nameof(sampleRate));
        Samples = samples ?? throw new ArgumentNullException(nameof(samples));
        Channels = channels;
        SampleRate = sampleRate;
        FrameCount = samples.Length / channels;
        ChannelMask = channelMask;
        _fold = StereoFold(channels, channelMask);
    }

    public AudioClipData(StreamedClip stream)
    {
        Stream = stream ?? throw new ArgumentNullException(nameof(stream));
        Samples = Array.Empty<float>();
        Channels = stream.Channels;
        SampleRate = stream.SampleRate;
        FrameCount = stream.FrameCount;
        ChannelMask = stream.ChannelMask;
        _fold = StereoFold(Channels, ChannelMask);
    }

    // empty for a streamed clip
    public float[] Samples { get; }
    public StreamedClip? Stream { get; }
    public bool IsStreamed => Stream != null;
    public int Channels { get; }
    public int SampleRate { get; }
    public int FrameCount { get; }
    public double Duration => (double)FrameCount / SampleRate;

    // which speakers the channels are, AudioSpeaker bits in channel order, 0 for the usual ones for the count
    public uint ChannelMask { get; }

    // the channels a mixer plays, at most eight
    public int PlayedChannels => Math.Min(Channels, WideSample.MaxChannels);

    public AudioSpeakerLayout Layout => AudioSpeakerLayout.For(PlayedChannels, ChannelMask);

    // frame up or downmixed to stereo. out of range is silence and so is every frame of a streamed clip, read those
    // through a tap
    public StereoSample FrameAt(int frame)
    {
        if (frame < 0 || frame >= FrameCount || Stream != null) return default;
        int i = frame * Channels;
        return Channels switch
        {
            1 => new StereoSample(Samples[i]),
            2 => new StereoSample(Samples[i], Samples[i + 1]),
            _ => Fold(Samples, i, PlayedChannels, _fold!),
        };
    }

    // every played channel of a frame, the rest zero. a mono clip is one channel here, not two
    public WideSample WideFrameAt(int frame)
    {
        if (frame < 0 || frame >= FrameCount || Stream != null) return default;
        return Wide(Samples, frame * Channels, PlayedChannels);
    }

    internal static float[]? StereoFold(int channels, uint mask)
    {
        if (channels <= 2)
            return null;
        var layout = AudioSpeakerLayout.For(Math.Min(channels, WideSample.MaxChannels), mask);
        var fold = new float[2 * layout.ChannelCount];
        AudioChannelMap.FoldToStereo(layout, fold);
        return fold;
    }

    internal static StereoSample Fold(float[] samples, int at, int channels, float[] fold)
    {
        float left = 0f;
        float right = 0f;
        for (int c = 0; c < channels; c++)
        {
            float s = samples[at + c];
            left += s * fold[c];
            right += s * fold[channels + c];
        }
        return new StereoSample(left, right);
    }

    internal static WideSample Wide(float[] samples, int at, int channels) => channels switch
    {
        1 => new WideSample(samples[at], 0f),
        2 => new WideSample(samples[at], samples[at + 1]),
        3 => new WideSample(samples[at], samples[at + 1], samples[at + 2]),
        4 => new WideSample(samples[at], samples[at + 1], samples[at + 2], samples[at + 3]),
        5 => new WideSample(samples[at], samples[at + 1], samples[at + 2], samples[at + 3], samples[at + 4]),
        6 => new WideSample(samples[at], samples[at + 1], samples[at + 2], samples[at + 3], samples[at + 4], samples[at + 5]),
        7 => new WideSample(samples[at], samples[at + 1], samples[at + 2], samples[at + 3], samples[at + 4], samples[at + 5], samples[at + 6]),
        _ => new WideSample(samples[at], samples[at + 1], samples[at + 2], samples[at + 3], samples[at + 4], samples[at + 5], samples[at + 6], samples[at + 7]),
    };

    // decoded clip = one shared tap, streamed = a new tap the caller disposes
    public ClipTap OpenTap() => Stream != null ? new StreamedClipTap(Stream) : _shared ??= new DecodedClipTap(this);
}
