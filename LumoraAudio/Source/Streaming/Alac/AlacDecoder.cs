// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.IO;

namespace Lumora.Audio;

// one ALAC packet at a time to integer samples, or floats in AudioSpeaker order
// a packet is a run of elements, one channel, a pair or the LFE, ended by an end element, each stored whole or
// predicted and coded via AlacRice and AlacPredictor
// a pair is mixed back from its two coded channels, and the low bytes of wide samples can ride uncoded beside the
// rest
// packets stand alone, nothing carries over, any packet can decode first. not thread safe, one reader drives it -xlinka
internal sealed class AlacDecoder
{
    private const int IdSingle = 0;
    private const int IdPair = 1;
    private const int IdCoupling = 2;
    private const int IdLfe = 3;
    private const int IdData = 4;
    private const int IdProgram = 5;
    private const int IdFill = 6;
    private const int IdEnd = 7;
    private const int MaxOrder = 32;

    private readonly AlacConfig _config;
    private readonly int[] _residuals;
    private readonly int[] _first;
    private readonly int[] _second;
    private readonly ushort[] _low;
    private readonly short[] _coefsFirst = new short[MaxOrder];
    private readonly short[] _coefsSecond = new short[MaxOrder];
    private readonly int[] _ints;
    private readonly float _scale;

    public AlacDecoder(AlacConfig config)
    {
        _config = config;
        int frames = config.FrameLength;
        _residuals = new int[frames];
        _first = new int[frames];
        _second = new int[frames];
        _low = new ushort[2 * frames];
        _ints = new int[frames * config.Channels];
        _scale = 1f / (1L << (config.BitDepth - 1));
    }

    public AlacConfig Config => _config;

    // one packet to interleaved floats at Config.Channels in AudioSpeaker order, returns the frames it holds
    public int Decode(ReadOnlySpan<byte> packet, Span<float> interleaved)
    {
        int frames = DecodeInts(packet, _ints);
        int channels = _config.Channels;
        var order = _config.Order;
        for (int c = 0; c < channels; c++)
        {
            int to = order[c];
            for (int i = 0; i < frames; i++)
                interleaved[i * channels + to] = _ints[i * channels + c] * _scale;
        }
        return frames;
    }

    // one packet to interleaved integers of Config.BitDepth bits, channels in the packets own order. throws
    // InvalidDataException on a packet it cant read
    public int DecodeInts(ReadOnlySpan<byte> packet, Span<int> interleaved)
    {
        var bits = new ClipBits(packet);
        int channels = _config.Channels;
        int channel = 0;
        int frames = -1;
        while (true)
        {
            if (bits.Left < 3)
                throw new InvalidDataException("an ALAC packet ends before its end element");
            int id = (int)bits.Read(3);
            switch (id)
            {
                case IdSingle:
                case IdLfe:
                case IdPair:
                    {
                        bool pair = id == IdPair;
                        if (channel + (pair ? 2 : 1) > channels)
                            throw new InvalidDataException("an ALAC packet holds more channels than its setup");
                        bits.Skip(4);
                        int got = Element(ref bits, pair, channel, interleaved);
                        if (frames >= 0 && got != frames)
                            throw new InvalidDataException("the channels of an ALAC packet disagree on its length");
                        frames = got;
                        channel += pair ? 2 : 1;
                        break;
                    }
                case IdData:
                    {
                        bits.Skip(4);
                        bool align = bits.ReadBit();
                        int count = (int)bits.Read(8);
                        if (count == 255)
                            count += (int)bits.Read(8);
                        if (align)
                            bits.Align();
                        bits.Skip(8 * count);
                        break;
                    }
                case IdFill:
                    {
                        int count = (int)bits.Read(4);
                        if (count == 15)
                            count += (int)bits.Read(8) - 1;
                        bits.Skip(8 * count);
                        break;
                    }
                case IdEnd:
                    if (channel != channels || frames < 0)
                        throw new InvalidDataException("an ALAC packet holds fewer channels than its setup");
                    return frames;
                case IdCoupling:
                case IdProgram:
                default:
                    throw new InvalidDataException("an ALAC packet holds an element that can't be read");
            }
            if (bits.Overrun)
                throw new InvalidDataException("an ALAC packet is cut short");
        }
    }

    // the frames a packet holds from its first channel elements header, -1 when it has none
    public static int FramesOf(ReadOnlySpan<byte> packet, int frameLength)
    {
        var bits = new ClipBits(packet);
        while (bits.Left >= 3 && !bits.Overrun)
        {
            int id = (int)bits.Read(3);
            if (id is IdSingle or IdLfe or IdPair)
            {
                bits.Skip(4 + 12);
                bool partial = bits.ReadBit();
                bits.Skip(3);
                if (!partial)
                    return bits.Overrun ? -1 : frameLength;
                uint count = bits.Read(32);
                return bits.Overrun || count == 0 || count > (uint)frameLength ? -1 : (int)count;
            }
            if (id == IdFill)
            {
                int count = (int)bits.Read(4);
                if (count == 15)
                    count += (int)bits.Read(8) - 1;
                bits.Skip(8 * count);
                continue;
            }
            if (id == IdData)
            {
                bits.Skip(4);
                bool align = bits.ReadBit();
                int count = (int)bits.Read(8);
                if (count == 255)
                    count += (int)bits.Read(8);
                if (align)
                    bits.Align();
                bits.Skip(8 * count);
                continue;
            }
            return -1;
        }
        return -1;
    }

    // one channel or one pair at channel, returns its frames
    private int Element(ref ClipBits bits, bool pair, int channel, Span<int> interleaved)
    {
        int depth = _config.BitDepth;
        if (bits.Read(12) != 0)
            throw new InvalidDataException("an ALAC element's header is damaged");
        bool partial = bits.ReadBit();
        int shiftBytes = (int)bits.Read(2);
        bool stored = bits.ReadBit();
        if (shiftBytes == 3)
            throw new InvalidDataException("an ALAC element's header is damaged");
        int frames = _config.FrameLength;
        if (partial)
        {
            uint count = bits.Read(32);
            if (count == 0 || count > (uint)_config.FrameLength)
                throw new InvalidDataException("an ALAC element claims more frames than a packet holds");
            frames = (int)count;
        }
        int shift = shiftBytes * 8;
        int width = depth - shift + (pair ? 1 : 0);
        int mixBits = 0, mixRes = 0;

        if (stored)
        {
            // samples written whole, pairs interleaved, at the full depth and never with low bytes apart
            for (int i = 0; i < frames; i++)
            {
                _first[i] = bits.ReadSigned(depth);
                if (pair)
                    _second[i] = bits.ReadSigned(depth);
            }
            shift = 0;
        }
        else
        {
            mixBits = (int)bits.Read(8);
            mixRes = (sbyte)bits.Read(8);
            ReadPredictor(ref bits, _coefsFirst, out int modeFirst, out int denFirst, out int factorFirst, out int orderFirst);
            int modeSecond = 0, denSecond = 0, factorSecond = 0, orderSecond = 0;
            if (pair)
                ReadPredictor(ref bits, _coefsSecond, out modeSecond, out denSecond, out factorSecond, out orderSecond);

            // the uncoded low bytes come first, interleaved for a pair, and get read once the channels are
            int lowAt = bits.Position;
            if (shift != 0)
                bits.Skip(shift * frames * (pair ? 2 : 1));

            Channel(ref bits, _first, frames, width, modeFirst, denFirst, factorFirst, orderFirst, _coefsFirst);
            if (pair)
                Channel(ref bits, _second, frames, width, modeSecond, denSecond, factorSecond, orderSecond, _coefsSecond);

            if (shift != 0)
            {
                int end = bits.Position;
                bits.Position = lowAt;
                int count = frames * (pair ? 2 : 1);
                for (int i = 0; i < count; i++)
                    _low[i] = (ushort)bits.Read(shift);
                bits.Position = end;
            }
        }

        int channels = _config.Channels;
        if (!pair)
        {
            for (int i = 0; i < frames; i++)
                interleaved[i * channels + channel] = shift != 0 ? _first[i] << shift | _low[i] : _first[i];
            return frames;
        }
        for (int i = 0; i < frames; i++)
        {
            int u = _first[i], v = _second[i];
            int left, right;
            if (mixRes != 0)
            {
                left = u + v - ((mixRes * v) >> mixBits);
                right = left - v;
            }
            else
            {
                left = u;
                right = v;
            }
            if (shift != 0)
            {
                left = left << shift | _low[2 * i];
                right = right << shift | _low[2 * i + 1];
            }
            interleaved[i * channels + channel] = left;
            interleaved[i * channels + channel + 1] = right;
        }
        return frames;
    }

    private static void ReadPredictor(ref ClipBits bits, short[] coefs, out int mode, out int denShift, out int factor, out int order)
    {
        int head = (int)bits.Read(8);
        mode = head >> 4;
        denShift = head & 0xF;
        head = (int)bits.Read(8);
        factor = head >> 5;
        order = head & 0x1F;
        for (int i = 0; i < order; i++)
            coefs[i] = (short)bits.Read(16);
    }

    // one coded channel, residuals then the prediction undone, integrated first when its mode says so
    private void Channel(ref ClipBits bits, int[] into, int frames, int width, int mode, int denShift, int factor, int order, short[] coefs)
    {
        uint historyMult = (uint)(_config.HistoryMult * factor / 4);
        AlacRice.Decode(ref bits, _residuals, frames, historyMult, (uint)_config.InitialHistory, _config.RiceLimit, width);
        if (bits.Overrun)
            throw new InvalidDataException("an ALAC channel is cut short");
        if (mode != 0)
            AlacPredictor.Restore(_residuals, _residuals, frames, coefs, AlacPredictor.FirstDifference, width, 0);
        AlacPredictor.Restore(_residuals, into, frames, coefs, order, width, denShift);
    }
}
