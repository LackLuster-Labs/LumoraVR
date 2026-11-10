// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using Concentus;

namespace Lumora.Audio;

// decodes packets to interleaved floats at 48 kHz, usual channel order, header gain applied
// the container, Ogg pages or MP4 samples, only has to feed packets in order
internal sealed class OpusPacketDecoder : IDisposable
{
    public const int SampleRate = 48000;

    private readonly IOpusDecoder? _single;
    private readonly IOpusMultiStreamDecoder? _multi;
    private readonly float _gain;
    private readonly bool _vorbisOrder;

    public OpusPacketDecoder(OpusHead head)
    {
        Channels = head.Channels;
        if (head.Family == 0)
            _single = OpusCodecFactory.CreateDecoder(SampleRate, head.Channels, null);
        else
            _multi = OpusCodecFactory.CreateMultiStreamDecoder(SampleRate, head.Channels, head.Streams, head.Coupled, head.Mapping, null);
        // the gain is applied here in floats and not inside the codec, where a gain above 0 dB would clip
        _gain = head.GainScale;
        _vorbisOrder = head.Family == 1;
    }

    public int Channels { get; }

    // frames decoded into interleaved, at least OpusPacket.MaxSamples frames long. -1 if the packet wont decode, then
    // the codec starts over
    public int Decode(ReadOnlySpan<byte> packet, Span<float> interleaved)
    {
        int room = Math.Min(interleaved.Length / Channels, OpusPacket.MaxSamples);
        int frames;
        try
        {
            frames = _single != null
                ? _single.Decode(packet, interleaved, room, false)
                : _multi!.DecodeMultistream(packet, interleaved, room, false);
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            // codec chews untrusted file bytes and can fail in any way it likes
            frames = -1;
        }
        if (frames <= 0)
        {
            Reset();
            return -1;
        }
        var decoded = interleaved[..(frames * Channels)];
        if (_vorbisOrder)
            VorbisChannelOrder.ToUsual(decoded, Channels);
        if (_gain != 1f)
        {
            for (int i = 0; i < decoded.Length; i++)
                decoded[i] *= _gain;
        }
        return frames;
    }

    // for a packet that doesn't follow the previous one
    public void Reset()
    {
        if (_single != null)
            _single.ResetState();
        else
            _multi!.ResetState();
    }

    // a codec backed by a native library holds memory outside the heap
    public void Dispose()
    {
        (_single as IDisposable)?.Dispose();
        (_multi as IDisposable)?.Dispose();
    }
}
