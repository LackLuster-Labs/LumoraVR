// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using Lumora.Audio;

namespace Lumora.Core.Networking.Streams;

// Channels is a member because streams reconstruct by type name; channel changes rebuild both ends
// lazily create only the owner's encoder or receiver's decoder on the sync thread, using mirrored values rather than sync-member reads - xlinka
public class OpusStream : EncodedAudioStream
{
    public const int DefaultBitRate = 25000;

    public readonly Sync<int> BitRate = new();
    public readonly Sync<OpusFrameDuration> FrameDuration = new();
    public readonly Sync<int> Channels = new();

    public readonly Sync<OpusContent> Content = new();

    private OpusVoiceEncoder? _encoder;
    private OpusVoiceDecoder? _decoder;

    private float[] _pcm = Array.Empty<float>();

    // mirrors so the capture thread and codec builds never read a sync member
    private volatile int _bitRate = DefaultBitRate;
    private OpusFrameDuration _frameDuration = OpusFrameDuration.Ms20;
    private volatile int _channels = 1;
    private OpusContent _content = OpusContent.Voice;

    protected override int MaxPacketBytes => OpusVoiceEncoder.MaxPacketBytes;

    // a voice is one channel, on speakers its panned as one point not as a pair
    public override int ChannelCount => _channels;

    protected override void OnInit()
    {
        base.OnInit();
        BitRate.Value = DefaultBitRate;
        FrameDuration.Value = OpusFrameDuration.Ms20;
        Channels.Value = 1;
        Content.Value = OpusContent.Voice;
    }

    protected override void OnWorldUpdate()
    {
        base.OnWorldUpdate();

        _bitRate = BitRate.Value;
        var duration = FrameDuration.Value;
        if (duration != _frameDuration)
        {
            _frameDuration = duration;
            // frame size is baked into the encoder so a duration change means a rebuild. decoder only needs it for
            // concealment
            // under the codec lock cos the encode worker might be inside the encoder
            lock (CodecLock)
            {
                _encoder?.Dispose();
                _encoder = null;
            }
        }

        int channels = Channels.Value == 2 ? 2 : 1;
        if (channels != _channels)
        {
            _channels = channels;
            // channel count is baked into BOTH codecs, full reset on either side
            lock (CodecLock)
                ResetCodecs();
        }

        var content = Content.Value;
        if (content != _content)
        {
            _content = content;
            // application type and FEC are constructor-time on the encoder, annoyingly. decoder doesnt care
            lock (CodecLock)
            {
                _encoder?.Dispose();
                _encoder = null;
            }
        }

        FrameSizeSamples = _frameDuration.FrameSize();

        // only the owner has an encoder, on a receiver CodecLock is for the decoder and the mixer
        if (_encoder != null)
        {
            lock (CodecLock)
            {
                var encoder = _encoder;
                if (encoder != null)
                    encoder.Bitrate = _bitRate;
            }
        }
    }

    protected override int EncodeFrame(ReadOnlySpan<StereoSample> frame, Span<byte> packet)
    {
        var encoder = EnsureEncoder();
        if (encoder == null)
            return 0;

        int frameSize = encoder.FrameSize;
        if (frame.Length < frameSize)
            return 0;

        int channels = encoder.Channels;
        EnsurePcm(frameSize * channels);
        var pcm = _pcm.AsSpan(0, frameSize * channels);
        if (channels == 2)
        {
            for (int i = 0; i < frameSize; i++)
            {
                pcm[i * 2] = frame[i].left;
                pcm[i * 2 + 1] = frame[i].right;
            }
        }
        else
        {
            for (int i = 0; i < frameSize; i++)
                pcm[i] = frame[i].ToMono().value;
        }

        return encoder.Encode(pcm, packet);
    }

    protected override int DecodeFrame(ReadOnlySpan<byte> packet, Span<StereoSample> samples)
    {
        var decoder = EnsureDecoder();
        if (decoder == null)
            return 0;

        EnsurePcm(OpusVoiceDecoder.MaxFrameSize * decoder.Channels);
        int produced = decoder.Decode(packet, _pcm);
        return Spread(produced, samples, decoder.Channels);
    }

    // never builds a decoder here, a fresh one only conceals silence and this runs on the audio thread too
    protected override int ConcealFrame(int frameSize, Span<StereoSample> samples)
    {
        var decoder = _decoder;
        if (decoder == null || frameSize <= 0)
            return 0;

        int channels = decoder.Channels;
        EnsurePcm(frameSize * channels);
        int produced = decoder.DecodeLost(frameSize, _pcm.AsSpan(0, frameSize * channels));
        return Spread(produced, samples, channels);
    }

    // mono from the codec goes to both channels, the mixer positions it from the avatars head so its the same
    // signal twice not a stereo image
    // a stereo stream de-interleaves, there the two channels ARE the image
    private int Spread(int produced, Span<StereoSample> samples, int channels)
    {
        if (produced <= 0)
            return 0;
        int count = System.Math.Min(produced, samples.Length);
        if (channels == 2)
        {
            for (int i = 0; i < count; i++)
                samples[i] = new StereoSample(_pcm[i * 2], _pcm[i * 2 + 1]);
        }
        else
        {
            for (int i = 0; i < count; i++)
                samples[i] = new StereoSample(_pcm[i]);
        }
        return count;
    }

    private OpusVoiceEncoder? EnsureEncoder()
    {
        if (_encoder != null)
            return _encoder;
        if (!IsLocal)
            return null;

        try
        {
            _encoder = new OpusVoiceEncoder(_channels, _bitRate, _frameDuration, Engine.IsMobilePlatform, _content);
        }
        catch (Exception ex)
        {
            Logging.Logger.Error($"OpusStream: could not build a voice encoder: {ex.Message}");
            _encoder = null;
        }
        return _encoder;
    }

    private OpusVoiceDecoder? EnsureDecoder()
    {
        if (_decoder != null)
            return _decoder;

        try
        {
            _decoder = new OpusVoiceDecoder(_channels);
        }
        catch (Exception ex)
        {
            Logging.Logger.Error($"OpusStream: could not build a voice decoder: {ex.Message}");
            _decoder = null;
        }
        return _decoder;
    }

    private void EnsurePcm(int samples)
    {
        if (_pcm.Length < samples)
            _pcm = new float[samples];
    }

    protected override void ResetCodecs()
    {
        var encoder = _encoder;
        _encoder = null;
        encoder?.Dispose();

        var decoder = _decoder;
        _decoder = null;
        decoder?.Dispose();
    }
}
