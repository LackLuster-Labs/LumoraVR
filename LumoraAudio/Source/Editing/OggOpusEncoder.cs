// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Buffers.Binary;
using System.IO;
using Concentus;
using Concentus.Enums;

namespace Lumora.Audio;

// a clip as an Ogg Opus file per RFC 7845, one stream, mono or stereo, 20 ms packets
// the heads pre-skip takes the encoders lookahead off the front and the last granule cuts the padding off the end so
// a reader gets back exactly the frames that went in -xlinka
public static class OggOpusEncoder
{
    public const int SampleRate = 48000;
    public const int VoiceBitrate = 32000;
    public const int MusicBitrate = 64000;

    private const int FrameSize = 960;
    private const int MaxPacketBytes = 4000;
    // a page closes after about a second of packets, which is as fine as a reader has to seek -xlinka
    private const int PacketsPerPage = 50;
    private const int MaxLacing = 255;
    private const string Vendor = "Lumora";

    public static byte[] Encode(ReadOnlySpan<float> samples, int channels, int sampleRate, int bitrate, bool music, bool lowComplexity = false)
    {
        if (channels != 1 && channels != 2)
            throw new ArgumentOutOfRangeException(nameof(channels), channels, "Opus files here are mono or stereo");
        if (sampleRate <= 0)
            throw new ArgumentOutOfRangeException(nameof(sampleRate), sampleRate, "not a sample rate");

        float[]? resampled = null;
        if (sampleRate != SampleRate)
        {
            resampled = ClipResampler.Resample(samples, channels, sampleRate, SampleRate);
            samples = resampled;
        }
        long frames = samples.Length / channels;

        var encoder = OpusCodecFactory.CreateEncoder(SampleRate, channels,
            music ? OpusApplication.OPUS_APPLICATION_AUDIO : OpusApplication.OPUS_APPLICATION_VOIP, null);
        try
        {
            encoder.SignalType = music ? OpusSignal.OPUS_SIGNAL_MUSIC : OpusSignal.OPUS_SIGNAL_VOICE;
            // a file loses no packets, so the bits forward error correction would spend go to the sound -xlinka
            encoder.UseInbandFEC = false;
            encoder.UseVBR = true;
            encoder.Complexity = lowComplexity ? 5 : 10;
            encoder.Bitrate = System.Math.Clamp(bitrate, 6000, 510000);
            int preSkip = System.Math.Max(0, encoder.Lookahead);

            var writer = new PageWriter((uint)Random.Shared.Next());
            writer.Single(Head(channels, preSkip, sampleRate), 0, bos: true);
            writer.Single(Tags(), 0, bos: false);

            long wanted = frames + preSkip;
            long packets = (wanted + FrameSize - 1) / FrameSize;
            var pcm = new float[FrameSize * channels];
            var packet = new byte[MaxPacketBytes];
            for (long p = 0; p < packets; p++)
            {
                long from = p * FrameSize;
                int have = (int)System.Math.Clamp(frames - from, 0, FrameSize);
                if (have > 0)
                    samples.Slice((int)(from * channels), have * channels).CopyTo(pcm);
                if (have < FrameSize)
                    Array.Clear(pcm, have * channels, (FrameSize - have) * channels);

                int length = encoder.Encode(pcm, FrameSize, packet, packet.Length);
                if (length < 0)
                    throw new InvalidOperationException($"the Opus encoder refused frame {p} ({length})");
                bool last = p == packets - 1;
                writer.Add(packet.AsSpan(0, length), last ? wanted : (p + 1) * FrameSize, last);
            }
            return writer.ToArray();
        }
        finally
        {
            (encoder as IDisposable)?.Dispose();
        }
    }

    private static byte[] Head(int channels, int preSkip, int inputRate)
    {
        var head = new byte[19];
        "OpusHead"u8.CopyTo(head);
        head[8] = 1;
        head[9] = (byte)channels;
        BinaryPrimitives.WriteUInt16LittleEndian(head.AsSpan(10), (ushort)System.Math.Min(preSkip, ushort.MaxValue));
        BinaryPrimitives.WriteUInt32LittleEndian(head.AsSpan(12), (uint)inputRate);
        BinaryPrimitives.WriteInt16LittleEndian(head.AsSpan(16), 0);
        head[18] = 0;
        return head;
    }

    private static byte[] Tags()
    {
        var vendor = System.Text.Encoding.UTF8.GetBytes(Vendor);
        var tags = new byte[8 + 4 + vendor.Length + 4];
        "OpusTags"u8.CopyTo(tags);
        BinaryPrimitives.WriteUInt32LittleEndian(tags.AsSpan(8), (uint)vendor.Length);
        vendor.CopyTo(tags, 12);
        BinaryPrimitives.WriteUInt32LittleEndian(tags.AsSpan(12 + vendor.Length), 0);
        return tags;
    }

    // packets gathered into pages, a page goes out when its full, a second long or the stream ends -xlinka
    private sealed class PageWriter
    {
        private readonly MemoryStream _out = new();
        private readonly MemoryStream _body = new();
        private readonly byte[] _lacing = new byte[MaxLacing];
        private readonly uint _serial;
        private int _laced;
        private int _packets;
        private long _granule;
        private uint _sequence;

        public PageWriter(uint serial) => _serial = serial;

        public void Single(ReadOnlySpan<byte> packet, long granule, bool bos)
        {
            Lace(packet);
            Flush(granule, bos ? (byte)0x02 : (byte)0x00);
        }

        public void Add(ReadOnlySpan<byte> packet, long granule, bool eos)
        {
            int needed = packet.Length / 255 + 1;
            if (_laced + needed > MaxLacing || _packets >= PacketsPerPage)
                Flush(_granule, 0x00);
            Lace(packet);
            _granule = granule;
            _packets++;
            if (eos)
                Flush(_granule, 0x04);
        }

        private void Lace(ReadOnlySpan<byte> packet)
        {
            int left = packet.Length;
            while (left >= 255)
            {
                _lacing[_laced++] = 255;
                left -= 255;
            }
            _lacing[_laced++] = (byte)left;
            _body.Write(packet);
        }

        private void Flush(long granule, byte type)
        {
            if (_laced == 0)
                return;
            int length = 27 + _laced + (int)_body.Length;
            var page = new byte[length];
            "OggS"u8.CopyTo(page);
            page[4] = 0;
            page[5] = type;
            BinaryPrimitives.WriteInt64LittleEndian(page.AsSpan(6), granule);
            BinaryPrimitives.WriteUInt32LittleEndian(page.AsSpan(14), _serial);
            BinaryPrimitives.WriteUInt32LittleEndian(page.AsSpan(18), _sequence++);
            page[26] = (byte)_laced;
            _lacing.AsSpan(0, _laced).CopyTo(page.AsSpan(27));
            _body.GetBuffer().AsSpan(0, (int)_body.Length).CopyTo(page.AsSpan(27 + _laced));
            BinaryPrimitives.WriteUInt32LittleEndian(page.AsSpan(22), OggCrc.Compute(page));
            _out.Write(page);
            _laced = 0;
            _packets = 0;
            _body.SetLength(0);
        }

        public byte[] ToArray() => _out.ToArray();
    }
}
