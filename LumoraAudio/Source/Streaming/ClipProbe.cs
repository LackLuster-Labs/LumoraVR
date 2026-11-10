// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.IO;
using System.Threading.Tasks;

namespace Lumora.Audio;

// headers only, never decoded, enough to show it, refuse it and stream it without walking it twice
public sealed class ClipProbe
{
    private readonly ClipFormat _format;
    private readonly WavLayout _wav;
    private readonly MpegFrameIndex? _mpeg;
    private readonly OggPageIndex? _ogg;
    private readonly ClipLayout? _layout;

    internal ClipProbe(ClipFormat format, int channels, int sampleRate, long frames, long sourceBytes, WavLayout wav, MpegFrameIndex? mpeg,
        OggPageIndex? ogg = null)
    {
        _format = format;
        _wav = wav;
        _mpeg = mpeg;
        _ogg = ogg;
        Channels = channels;
        SampleRate = sampleRate;
        Frames = frames;
        SourceBytes = sourceBytes;
    }

    internal ClipProbe(ClipFormat format, ClipLayout layout, long sourceBytes)
        : this(format, layout.Channels, layout.SampleRate, layout.Frames, sourceBytes, default, null)
    {
        _layout = layout;
    }

    private uint ChannelMask => _format == ClipFormat.Wav ? _wav.ChannelMask : _layout?.ChannelMask ?? 0;

    public int Channels { get; }
    public int SampleRate { get; }
    public long Frames { get; }
    public long SourceBytes { get; }
    public double Duration => Frames / (double)SampleRate;
    public long Samples => Frames * Channels;

    public bool Streams => Samples > AudioDecoders.StreamAboveSamples;

    // WAV only, bits per sample or 0 for anything else, and float or not
    public int WavBits => _format == ClipFormat.Wav ? _wav.Bits : 0;
    public bool WavFloat => _format == ClipFormat.Wav && _wav.IsFloat;

    // decodes the whole clip from the probed stream into one array of exactly its length
    // no growing buffer and no trimmed copy, at twenty minutes thats a fucking gigabyte of garbage. takes the stream
    public AudioClipData Decode(Stream stream)
    {
        if (Samples > Array.MaxLength)
            throw new InvalidOperationException("the clip is too long to hold decoded");
        stream.Position = 0;
        using var decoder = new ClipReader(Streamed(() => Task.FromResult<Stream?>(stream)).CreateDecoder(stream), Channels);
        var samples = new float[Samples];
        long got = 0;
        while (got < Frames)
        {
            int read = decoder.Read(samples.AsSpan((int)(got * Channels), (int)Math.Min(1L << 16, Frames - got) * Channels));
            if (read <= 0)
                break;
            got += read;
        }
        return new AudioClipData(got == Frames ? samples : samples[..(int)(got * Channels)], Channels, SampleRate, ChannelMask);
    }

    public StreamedClip Streamed(Func<Task<Stream?>> open)
        => new(_format, Channels, SampleRate, (int)Math.Min(Frames, int.MaxValue), SourceBytes, open, _wav, _mpeg, _ogg, _layout);
}
