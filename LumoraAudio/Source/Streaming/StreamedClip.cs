// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.IO;
using System.Threading.Tasks;

namespace Lumora.Audio;

// too long to hold decoded. the file stays where it is, the asset stores sealed copy, a download cache file or the
// bytes already in memory for a source with neither, every reader opens its own stream
// only the file description is shared, length and for MP3 where the frames start -xlinka
public sealed class StreamedClip
{
    private readonly ClipFormat _format;
    private readonly Func<Task<Stream?>> _open;
    private readonly WavLayout _wav;
    private readonly MpegFrameIndex? _mpeg;
    private readonly OggPageIndex? _ogg;
    private readonly ClipLayout? _layout;

    // max frames a script read gets, enough for a 4096-point transform or a drawn waveform, under 0.1 s at 48 kHz
    // so its tap decodes a couple of blocks ahead and no more
    public const int MaxWindowFrames = 4096;
    private const double WindowIdleSeconds = 10.0;
    private readonly object _windowGate = new();
    private StreamedClipTap? _window;

    internal StreamedClip(ClipFormat format, int channels, int sampleRate, int frames, long sourceBytes, Func<Task<Stream?>> open,
        WavLayout wav, MpegFrameIndex? mpeg, OggPageIndex? ogg, ClipLayout? layout = null)
    {
        _format = format;
        _open = open;
        _wav = wav;
        _mpeg = mpeg;
        _ogg = ogg;
        _layout = layout;
        Channels = channels;
        SampleRate = sampleRate;
        FrameCount = frames;
        SourceBytes = sourceBytes;
        // ogg already comes out in the usual order, a wav or a layout can name other speakers
        ChannelMask = format == ClipFormat.Wav ? wav.ChannelMask : layout?.ChannelMask ?? 0;
    }

    public int Channels { get; }
    public uint ChannelMask { get; }
    public int SampleRate { get; }
    public int FrameCount { get; }
    public long SourceBytes { get; }

    public string FormatName => _layout?.FormatName ?? _format switch
    {
        ClipFormat.Wav => "WAV",
        ClipFormat.Ogg => "Ogg Vorbis",
        ClipFormat.Mp3 => "MP3",
        _ => "audio",
    };

    internal Task<Stream?> OpenAsync() => _open();

    internal ClipDecoder CreateDecoder(Stream stream) => _layout?.CreateDecoder(stream) ?? _format switch
    {
        ClipFormat.Wav => new WavClipDecoder(stream, _wav),
        ClipFormat.Ogg => new VorbisClipDecoder(stream, _ogg!),
        ClipFormat.Mp3 => new MpegClipDecoder(stream, _mpeg!),
        _ => throw new InvalidOperationException("a streamed clip of no known format"),
    };

    // stereo frames from start, decoded by the clip stream thread on the clip's own window tap
    // never reads the file on the calling thread, anything not decoded yet is requested and arrives next call, so the
    // count can be short or 0 right after a jump
    // any thread, one at a time. the mixer never uses this tap -xlinka
    public int ReadWindow(long start, Span<StereoSample> into)
    {
        if (start < 0 || start >= FrameCount)
            return 0;
        int first = (int)start;
        int count = Math.Min(Math.Min(into.Length, MaxWindowFrames), FrameCount - first);
        lock (_windowGate)
        {
            if (_window == null || _window.IsClosed)
                _window = new StreamedClipTap(this, WindowIdleSeconds);
            var tap = _window;
            tap.Touch();
            // a script that follows a looping player asks for the top right after the end
            tap.Expect(first, true);
            int got = 0;
            while (got < count)
            {
                int frame = first + got;
                if (!tap.Ready(frame))
                    break;
                int blockEnd = Math.Min(count, ((frame >> StreamedClipTap.BlockShift) + 1 << StreamedClipTap.BlockShift) - first);
                // past stereo the window is the first two channels as they are, not the fold a player hears
                if (Channels > 2)
                {
                    for (; got < blockEnd; got++)
                    {
                        var wide = tap.WideFrameAt(first + got);
                        into[got] = new StereoSample(wide.c0, wide.c1);
                    }
                }
                else
                {
                    for (; got < blockEnd; got++)
                        into[got] = tap.FrameAt(first + got);
                }
            }
            return got;
        }
    }

    // calling-thread reader for one-pass jobs like a shape or an impulse response
    // blocks on the open, never call it from the mixer or the world frame or its fucked
    public ClipReader? OpenReader()
    {
        var stream = _open().GetAwaiter().GetResult();
        if (stream == null)
            return null;
        try
        {
            return new ClipReader(CreateDecoder(stream), Channels);
        }
        catch
        {
            stream.Dispose();
            throw;
        }
    }
}
