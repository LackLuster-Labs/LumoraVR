// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using Concentus;
using Concentus.Enums;

namespace Lumora.Audio;

public sealed class OpusVoiceEncoder : IDisposable
{
    public const int SampleRate = 48000;

    // a 60 ms stereo frame at max bitrate fits easily, and the encoder gets the real span length as its cap anyway
    public const int MaxPacketBytes = 4000;

    private const int MinBitrate = 6000;
    private const int MaxBitrate = 510000;

    private IOpusEncoder? _encoder;
    private int _bitrate;

    public OpusVoiceEncoder(int channels, int bitrate, OpusFrameDuration frameDuration, bool lowComplexity)
        : this(channels, bitrate, frameDuration, lowComplexity, OpusContent.Voice)
    {
    }

    public OpusVoiceEncoder(int channels, int bitrate, OpusFrameDuration frameDuration, bool lowComplexity, OpusContent content)
    {
        if (channels != 1 && channels != 2)
            throw new ArgumentOutOfRangeException(nameof(channels), "Opus encodes 1 or 2 channels.");

        Channels = channels;
        FrameDuration = frameDuration;
        Content = content;

        bool music = content == OpusContent.Music;
        var encoder = OpusCodecFactory.CreateEncoder(SampleRate, channels,
            music ? OpusApplication.OPUS_APPLICATION_AUDIO : OpusApplication.OPUS_APPLICATION_VOIP, null);
        encoder.SignalType = music ? OpusSignal.OPUS_SIGNAL_MUSIC : OpusSignal.OPUS_SIGNAL_VOICE;
        // FEC spends bitrate re-describing the previous frame so a lost packet is recoverable
        // worth it for speech, wasted on music where a dropped 20 ms is inaudible and the bits buy bandwidth
        encoder.UseInbandFEC = !music;
        // the managed encoder is the most expensive bloody thing on the capture path and complexity is the direct CPU
        // vs quality knob
        // standalone headsets cant afford 10
        encoder.Complexity = lowComplexity ? 2 : 10;
        _encoder = encoder;

        Bitrate = bitrate;
    }

    public int Channels { get; }

    public OpusContent Content { get; }

    public OpusFrameDuration FrameDuration { get; }

    public int FrameSize => FrameDuration.FrameSize();

    public int Bitrate
    {
        get => _bitrate;
        set
        {
            int clamped = value < MinBitrate ? MinBitrate : (value > MaxBitrate ? MaxBitrate : value);
            if (clamped == _bitrate)
                return;
            _bitrate = clamped;
            var encoder = _encoder;
            if (encoder != null)
                encoder.Bitrate = clamped;
        }
    }

    // pcm is exactly FrameSize * Channels interleaved floats, returns packet bytes written
    public int Encode(ReadOnlySpan<float> pcm, Span<byte> packet)
    {
        var encoder = _encoder;
        if (encoder == null || packet.IsEmpty)
            return 0;

        int frameSize = FrameSize;
        if (pcm.Length < frameSize * Channels)
            return 0;

        return encoder.Encode(pcm, frameSize, packet, packet.Length);
    }

    public void Dispose()
    {
        var encoder = _encoder;
        _encoder = null;
        if (encoder is IDisposable disposable)
            disposable.Dispose();
    }
}
