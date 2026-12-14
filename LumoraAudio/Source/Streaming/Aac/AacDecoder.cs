// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.IO;

namespace Lumora.Audio;

// one AAC stream's blocks, in order, to interleaved floats. not thread safe, one reader drives it
// a block is read whole before any channel's overlap moves, so a damaged one throws and the decoder drops its
// overlap, never holding half a frame
// coupling channels are read past, not mixed in
// noise substitution is seeded from the block's own bytes so a block decodes the same however it was reached, a seek
// with one block of pre-roll matches a straight read bit for bit -xlinka
internal sealed class AacDecoder
{
    private const int IdSingle = 0;
    private const int IdPair = 1;
    private const int IdCoupling = 2;
    private const int IdLfe = 3;
    private const int IdData = 4;
    private const int IdProgram = 5;
    private const int IdFill = 6;
    private const int IdEnd = 7;

    // a damaged block can dequantise to any old shit and a TNS filter on top of that to infinity, no real stream
    // comes near this and nothing past it may reach a mixer or the overlap of the next block
    private const float Loudest = 64f;

    private readonly AacLayout _layout;
    private readonly AacChannel[] _channels;
    private readonly AacChannel _coupling;
    private readonly AacFilterbank _filterbank;
    private readonly float[] _silence;
    private readonly int[] _ordinal = new int[3];
    private uint _noise;

    public AacDecoder(AacConfig config)
    {
        Config = config ?? throw new ArgumentNullException(nameof(config));
        _layout = config.Layout;
        _channels = new AacChannel[config.Channels];
        for (int c = 0; c < _channels.Length; c++)
            _channels[c] = new AacChannel(config.FrameLength, config.RateIndex);
        _coupling = new AacChannel(config.FrameLength, config.RateIndex);
        _filterbank = new AacFilterbank(config.FrameLength);
        _silence = new float[config.FrameLength];
    }

    public AacConfig Config { get; }

    // bytes the last Decode read rounded up to a byte, the next block of a frame holding several starts there
    public int LastBlockBytes { get; private set; }

    // one raw data block, an MP4 sample or an ADTS frame past its header and checksum, to Config.FrameLength frames
    // at Config.Channels. returns the frames written, throws InvalidDataException on a block it cant read
    public int Decode(ReadOnlySpan<byte> block, Span<float> interleaved)
    {
        int frames = Config.FrameLength;
        int channels = _channels.Length;
        if (interleaved.Length < frames * channels)
            throw new ArgumentException($"an AAC block needs room for {frames * channels} samples", nameof(interleaved));

        foreach (var channel in _channels)
        {
            channel.Present = false;
            channel.CopyOf = -1;
        }
        _ordinal[0] = _ordinal[1] = _ordinal[2] = 0;
        _noise = Seed(block);

        var bits = new ClipBits(block);
        try
        {
            while (true)
            {
                int id = (int)bits.Read(3);
                if (bits.Overrun)
                    throw AacChannel.Damaged("cut short");
                if (id == IdEnd)
                    break;
                switch (id)
                {
                    case IdSingle:
                        ReadSingle(ref bits, AacLayout.Single);
                        break;
                    case IdLfe:
                        ReadSingle(ref bits, AacLayout.Lfe);
                        break;
                    case IdPair:
                        ReadPair(ref bits);
                        break;
                    case IdCoupling:
                        ReadCoupling(ref bits);
                        break;
                    case IdData:
                        SkipData(ref bits);
                        break;
                    case IdProgram:
                        if (!AacProgram.Skip(ref bits))
                            throw AacChannel.Damaged("cut short");
                        break;
                    default:
                        SkipFill(ref bits);
                        break;
                }
                if (bits.Overrun)
                    throw AacChannel.Damaged("cut short");
            }
            bits.Align();
            LastBlockBytes = bits.BytePosition;
        }
        catch (InvalidDataException)
        {
            Reset();
            throw;
        }

        for (int c = 0; c < channels; c++)
        {
            var channel = _channels[c];
            if (channel.Present)
            {
                channel.ApplyTns();
                _filterbank.Run(channel.Spectrum, channel.Sequence, channel.Shape, channel.PreviousShape, channel.Overlap, channel.Output);
                channel.PreviousShape = channel.Shape;
            }
        }
        for (int c = 0; c < channels; c++)
        {
            var channel = _channels[c];
            if (channel.Present)
                continue;
            if (channel.CopyOf >= 0)
            {
                var source = _channels[channel.CopyOf];
                source.Output.AsSpan().CopyTo(channel.Output);
                source.Overlap.AsSpan().CopyTo(channel.Overlap);
                channel.PreviousShape = source.PreviousShape;
            }
            else
            {
                // no element this block so the tail of the last one plays out
                _filterbank.Run(_silence, AacFilterbank.OnlyLong, channel.PreviousShape, channel.PreviousShape, channel.Overlap, channel.Output);
            }
        }

        for (int c = 0; c < channels; c++)
        {
            var output = _channels[c].Output;
            for (int f = 0, at = c; f < frames; f++, at += channels)
            {
                float sample = output[f];
                if (!(MathF.Abs(sample) <= Loudest))
                {
                    Reset();
                    throw AacChannel.Damaged("decoded far past full scale");
                }
                interleaved[at] = sample;
            }
        }
        return frames;
    }

    // forget the overlap and window state, the next block decodes as the first of a stream
    public void Reset()
    {
        foreach (var channel in _channels)
        {
            Array.Clear(channel.Overlap);
            channel.PreviousShape = 0;
        }
    }

    private int Target(int kind, int tag, out int copy)
    {
        int key = _layout.ByTag ? tag : _ordinal[kind]++;
        if (key > 15)
            throw AacChannel.Damaged("more elements than the layout has");
        int first = _layout.First(kind, key);
        if (first < 0)
            throw AacChannel.Damaged("an element the layout has no place for");
        copy = _layout.Second(kind, key);
        if (_channels[first].Present)
            throw AacChannel.Damaged("one channel twice in a block");
        return first;
    }

    private void ReadSingle(ref ClipBits bits, int kind)
    {
        int tag = (int)bits.Read(4);
        int index = Target(kind, tag, out int copy);
        var channel = _channels[index];
        channel.ReadStream(ref bits, false);
        channel.FillNoise(ref _noise, null, default);
        channel.Present = true;
        if (copy >= 0)
        {
            var twin = _channels[copy];
            if (twin.Present)
                throw AacChannel.Damaged("one channel twice in a block");
            twin.CopyOf = index;
        }
    }

    private void ReadPair(ref ClipBits bits)
    {
        int tag = (int)bits.Read(4);
        int key = _layout.ByTag ? tag : _ordinal[AacLayout.Pair]++;
        if (key > 15)
            throw AacChannel.Damaged("more elements than the layout has");
        int a = _layout.First(AacLayout.Pair, key);
        int b = _layout.Second(AacLayout.Pair, key);
        if (a < 0 || b < 0)
            throw AacChannel.Damaged("an element the layout has no place for");
        var left = _channels[a];
        var right = _channels[b];
        if (left.Present || right.Present)
            throw AacChannel.Damaged("one channel twice in a block");

        bool common = bits.ReadBit();
        int mode = 0;
        var used = right.MidSideUsed;
        if (common)
        {
            left.ReadInfo(ref bits);
            right.CopyInfo(left);
            mode = (int)bits.Read(2);
            if (mode == 3)
                throw AacChannel.Damaged("reserved mid/side mode");
            if (mode == 1)
            {
                for (int g = 0; g < left.Groups; g++)
                {
                    int row = g * AacChannel.Stride;
                    for (int sfb = 0; sfb < left.MaxSfb; sfb++)
                        used[row + sfb] = bits.ReadBit();
                }
            }
            else
            {
                Array.Fill(used, mode == 2);
            }
        }
        left.ReadStream(ref bits, common);
        right.ReadStream(ref bits, common);
        left.Present = right.Present = true;

        left.FillNoise(ref _noise, null, default);
        if (mode != 0)
            right.FillNoise(ref _noise, left, used);
        else
            right.FillNoise(ref _noise, null, default);
        if (!common)
            return;
        if (mode != 0)
            MidSide(left, right, used);
        Intensity(left, right, mode, used);
    }

    // L = M + S, R = M - S, where both channels code the band normally
    private static void MidSide(AacChannel left, AacChannel right, bool[] used)
    {
        var l = left.Spectrum;
        var r = right.Spectrum;
        var offsets = left.Offsets;
        int stride = left.Sequence == AacFilterbank.EightShort ? left.WindowLength : 0;
        int window = 0;
        for (int g = 0; g < left.Groups; g++)
        {
            int length = left.GroupLength[g];
            int row = g * AacChannel.Stride;
            for (int sfb = 0; sfb < left.MaxSfb; sfb++)
            {
                if (!used[row + sfb] || left.BandType[row + sfb] >= AacChannel.NoiseBook || right.BandType[row + sfb] >= AacChannel.NoiseBook)
                    continue;
                for (int w = 0; w < length; w++)
                {
                    int at = (window + w) * stride;
                    for (int k = at + offsets[sfb]; k < at + offsets[sfb + 1]; k++)
                    {
                        float m = l[k];
                        float s = r[k];
                        l[k] = m + s;
                        r[k] = m - s;
                    }
                }
            }
            window += length;
        }
    }

    // a right channel band coded as an intensity position is the left channels band scaled by 2^(-position/4), sign
    // flipped for the out of phase book and again where mid/side is marked. MID/SIDE ON EVERY BAND MARKS EVERY BAND,
    // mode 2 stands for every ms_used bit set so its intensity bands flip like marked ones, piss easy to get wrong -xlinka
    private static void Intensity(AacChannel left, AacChannel right, int mode, bool[] used)
    {
        var l = left.Spectrum;
        var r = right.Spectrum;
        var offsets = right.Offsets;
        int stride = right.Sequence == AacFilterbank.EightShort ? right.WindowLength : 0;
        int window = 0;
        for (int g = 0; g < right.Groups; g++)
        {
            int length = right.GroupLength[g];
            int row = g * AacChannel.Stride;
            for (int sfb = 0; sfb < right.MaxSfb; sfb++)
            {
                int book = right.BandType[row + sfb];
                if (book != AacChannel.IntensityInPhase && book != AacChannel.IntensityOutOfPhase)
                    continue;
                bool flip = book == AacChannel.IntensityOutOfPhase;
                if (mode != 0 && used[row + sfb])
                    flip = !flip;
                float scale = AacChannel.Quarter(-right.Scale[row + sfb]);
                if (flip)
                    scale = -scale;
                for (int w = 0; w < length; w++)
                {
                    int at = (window + w) * stride;
                    for (int k = at + offsets[sfb]; k < at + offsets[sfb + 1]; k++)
                        r[k] = l[k] * scale;
                }
            }
            window += length;
        }
    }

    // coupling_channel_element, read past, its own channel stream and gain lists mixed into nothing
    private void ReadCoupling(ref ClipBits bits)
    {
        bits.Skip(4);
        bool independent = bits.ReadBit();
        int coupled = (int)bits.Read(3) + 1;
        int lists = 0;
        for (int c = 0; c < coupled; c++)
        {
            lists++;
            bool pair = bits.ReadBit();
            bits.Skip(4);
            if (pair)
            {
                bool l = bits.ReadBit();
                bool r = bits.ReadBit();
                if (l && r)
                    lists++;
            }
        }
        bits.Skip(4);
        var channel = _coupling;
        channel.ReadStream(ref bits, false);
        var book = AacCodebook.Scalefactor;
        for (int c = 1; c < lists; c++)
        {
            bool shared = independent || bits.ReadBit();
            if (shared)
            {
                book.Decode(ref bits);
                continue;
            }
            for (int g = 0; g < channel.Groups; g++)
            {
                int row = g * AacChannel.Stride;
                for (int sfb = 0; sfb < channel.MaxSfb; sfb++)
                {
                    if (channel.BandType[row + sfb] != AacChannel.ZeroBook)
                        book.Decode(ref bits);
                }
            }
        }
    }

    private static void SkipData(ref ClipBits bits)
    {
        bits.Skip(4);
        bool align = bits.ReadBit();
        int count = (int)bits.Read(8);
        if (count == 255)
            count += (int)bits.Read(8);
        if (align)
            bits.Align();
        bits.Skip(8 * count);
    }

    // band replication data rides in here too and goes unread with the rest
    private static void SkipFill(ref ClipBits bits)
    {
        int count = (int)bits.Read(4);
        if (count == 15)
            count += (int)bits.Read(8) - 1;
        bits.Skip(8 * count);
    }

    private static uint Seed(ReadOnlySpan<byte> block)
    {
        uint hash = 2166136261;
        foreach (byte b in block)
            hash = (hash ^ b) * 16777619;
        return hash == 0 ? 1u : hash;
    }
}
