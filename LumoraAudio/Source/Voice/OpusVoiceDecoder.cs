// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using Concentus;
using Concentus.Enums;

namespace Lumora.Audio;

public sealed class OpusVoiceDecoder : IDisposable
{
    public const int SampleRate = 48000;

    // 120 ms at 48 kHz, longest a single packet carries
    public const int MaxFrameSize = 5760;

    private IOpusDecoder? _decoder;

    public OpusVoiceDecoder(int channels)
    {
        if (channels != 1 && channels != 2)
            throw new ArgumentOutOfRangeException(nameof(channels), "Opus decodes 1 or 2 channels.");

        Channels = channels;
        _decoder = OpusCodecFactory.CreateDecoder(SampleRate, channels, null);
    }

    public int Channels { get; }

    // returns frames decoded per channel, pcm needs at least MaxFrameSize * Channels floats
    public int Decode(ReadOnlySpan<byte> packet, Span<float> pcm)
    {
        var decoder = _decoder;
        if (decoder == null || pcm.IsEmpty)
            return 0;

        int room = pcm.Length / Channels;
        if (room > MaxFrameSize)
            room = MaxFrameSize;
        if (room <= 0)
            return 0;

        return decoder.Decode(packet, pcm, room, false);
    }

    // pass the exact duration of the missing frame not the free space or the codec gets out of step for the next
    // packet, piss easy to get wrong
    public int DecodeLost(int frameSize, Span<float> pcm)
    {
        var decoder = _decoder;
        if (decoder == null || frameSize <= 0 || pcm.Length < frameSize * Channels)
            return 0;

        return decoder.Decode(ReadOnlySpan<byte>.Empty, pcm, frameSize, false);
    }

    public void Dispose()
    {
        var decoder = _decoder;
        _decoder = null;
        if (decoder is IDisposable disposable)
            disposable.Dispose();
    }
}
