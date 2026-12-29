// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Numerics;

namespace Lumora.Audio;

// one FLAC frame at a time per RFC 9639 9, subframes, residuals, stereo decorrelation
// samples are held 64 bit so a 32 bit streams 33 bit side channel and wide predictions need no separate path
// a frame is only taken once its CRC-16 holds, else its damaged and the caller plays its stretch as silence -xlinka
internal sealed class FlacFrameDecoder
{
    private const int MaxBlock = 65535;

    private readonly FlacStreamInfo _info;
    private readonly long[][] _samples;
    private readonly long[] _coefficients = new long[32];
    private readonly float _scale;
    private int _capacity;

    public FlacFrameDecoder(in FlacStreamInfo info)
    {
        _info = info;
        _scale = 1f / (1L << (Math.Clamp(info.Bits, 1, 32) - 1));
        _capacity = info.MaxBlock >= 16 ? info.MaxBlock : 4608;
        _samples = new long[info.Channels][];
        for (int c = 0; c < _samples.Length; c++)
            _samples[c] = new long[_capacity];
        ExpectedBytes = info.MaxFrameBytes > 0 ? info.MaxFrameBytes + FlacFrameHeader.MaxLength : Bound(_capacity);
        MostBytes = (int)Math.Min(2L * Bound(MaxBlock), 64L << 20);
    }

    public FlacFrameHeader Header { get; private set; }

    // bytes of the frame last decoded, its CRC-16 counted
    public int FrameBytes { get; private set; }

    // what a frame is first decoded from and the most it may take, a frame stored as plain samples with room
    public int ExpectedBytes { get; }
    public int MostBytes { get; }

    // frame at the top of data, held until the next one. short when data ended inside it
    public FlacFrameStatus Decode(ReadOnlySpan<byte> data)
    {
        FrameBytes = 0;
        if (!FlacFrameHeader.TryParse(data, _info, out var header) || !header.Fits(_info))
            return FlacFrameStatus.Damaged;
        int count = header.BlockSize;
        if (count > _capacity)
            Grow(count);
        var bits = new ClipBits(data);
        bits.Position = header.Length * 8;
        int side = header.SideChannel;
        for (int c = 0; c < header.Channels; c++)
        {
            if (!Subframe(ref bits, header.Bits + (c == side ? 1 : 0), _samples[c].AsSpan(0, count)))
                return bits.Overrun ? FlacFrameStatus.Short : FlacFrameStatus.Damaged;
        }
        bits.Align();
        int end = bits.Position >> 3;
        if (end + 2 > data.Length)
            return FlacFrameStatus.Short;
        if (FlacCrc.Crc16(data[..end]) != (data[end] << 8 | data[end + 1]))
            return FlacFrameStatus.Damaged;
        Decorrelate(header.Assignment, count);
        Header = header;
        FrameBytes = end + 2;
        return FlacFrameStatus.Decoded;
    }

    // frames from..from + count of the held frame, interleaved, full scale 1 like a WAV of the same width
    public void CopyTo(int from, int count, Span<float> interleaved)
    {
        int channels = _samples.Length;
        float scale = _scale;
        interleaved = interleaved[..(count * channels)];
        if (channels == 2)
        {
            var left = _samples[0].AsSpan(from, count);
            var right = _samples[1].AsSpan(from, count);
            for (int i = 0; i < left.Length; i++)
            {
                interleaved[2 * i] = left[i] * scale;
                interleaved[2 * i + 1] = right[i] * scale;
            }
            return;
        }
        for (int c = 0; c < channels; c++)
        {
            var source = _samples[c].AsSpan(from, count);
            for (int i = 0, at = c; i < source.Length; i++, at += channels)
                interleaved[at] = source[i] * scale;
        }
    }

    // one standalone frame like an MP4 track stores them, returns samples per channel, 0 if it didn't decode
    public int DecodeFrame(ReadOnlySpan<byte> frame, Span<float> interleaved)
    {
        if (Decode(frame) != FlacFrameStatus.Decoded)
            return 0;
        int count = Math.Min(Header.BlockSize, interleaved.Length / _samples.Length);
        CopyTo(0, count, interleaved);
        return count;
    }

    // a frame of plain samples = header, a subframe header with wasted bits per channel, one more bit for a side
    private int Bound(int blockSize)
        => (int)Math.Min(FlacFrameHeader.MaxLength + 2 + _info.Channels * (6 + ((long)blockSize * (_info.Bits + 1) + 7) / 8), int.MaxValue);

    private void Grow(int count)
    {
        _capacity = Math.Min(MaxBlock, (int)BitOperations.RoundUpToPowerOf2((uint)count));
        for (int c = 0; c < _samples.Length; c++)
            _samples[c] = new long[_capacity];
    }

    private bool Subframe(ref ClipBits bits, int width, Span<long> samples)
    {
        uint head = bits.Read(8);
        if ((head & 0x80) != 0)
            return false;
        int type = (int)(head >> 1);
        int wasted = 0;
        if ((head & 1) != 0)
        {
            // k wasted bits are k - 1 zeros and a one
            while (!bits.ReadBit())
            {
                if (++wasted >= width || bits.Overrun)
                    return false;
            }
            wasted++;
            if (wasted >= width)
                return false;
            width -= wasted;
        }

        int n = samples.Length;
        switch (type)
        {
            case 0:
                samples.Fill(Signed(ref bits, width));
                break;
            case 1:
                for (int i = 0; i < n; i++)
                    samples[i] = Signed(ref bits, width);
                break;
            case >= 8 and <= 12:
                {
                    int order = type - 8;
                    if (order >= n)
                        return false;
                    for (int i = 0; i < order; i++)
                        samples[i] = Signed(ref bits, width);
                    if (!Residual(ref bits, order, samples))
                        return false;
                    RestoreFixed(samples, order);
                    break;
                }
            case >= 32:
                {
                    int order = type - 31;
                    if (order >= n)
                        return false;
                    for (int i = 0; i < order; i++)
                        samples[i] = Signed(ref bits, width);
                    int precision = (int)bits.Read(4) + 1;
                    int shift = bits.ReadSigned(5);
                    if (precision == 16 || shift < 0)
                        return false;
                    var coefficients = _coefficients.AsSpan(0, order);
                    for (int i = 0; i < order; i++)
                        coefficients[i] = bits.ReadSigned(precision);
                    if (!Residual(ref bits, order, samples))
                        return false;
                    RestoreLpc(samples, coefficients, shift);
                    break;
                }
            default:
                return false;
        }
        if (bits.Overrun)
            return false;
        if (wasted > 0)
        {
            for (int i = 0; i < n; i++)
                samples[i] <<= wasted;
        }
        return true;
    }

    // up to 33 bits, two's complement
    private static long Signed(ref ClipBits bits, int width)
        => width <= 32 ? bits.ReadSigned(width) : (long)bits.ReadSigned(width - 32) << 32 | bits.Read(32);

    // the residual after the warm-up samples, partitioned Rice codes with 4 or 5 bit parameters
    private static bool Residual(ref ClipBits bits, int order, Span<long> samples)
    {
        uint method = bits.Read(2);
        if (method > 1)
            return false;
        int parameterBits = 4 + (int)method;
        uint escape = (1u << parameterBits) - 1;
        int partitionOrder = (int)bits.Read(4);
        int n = samples.Length;
        int perPartition = n >> partitionOrder;
        if (perPartition << partitionOrder != n || perPartition < order)
            return false;
        int at = order;
        int partitions = 1 << partitionOrder;
        for (int p = 0; p < partitions; p++)
        {
            int end = (p + 1) * perPartition;
            uint parameter = bits.Read(parameterBits);
            if (parameter == escape)
            {
                int width = (int)bits.Read(5);
                for (; at < end; at++)
                    samples[at] = bits.ReadSigned(width);
            }
            else
            {
                if (!Rice(ref bits, (int)parameter, samples[at..end]))
                    return false;
                at = end;
            }
            if (bits.Overrun)
                return false;
        }
        return true;
    }

    private static bool Rice(ref ClipBits bits, int parameter, Span<long> into)
    {
        // a copy the loop keeps in registers
        var reader = bits;
        uint mask = (1u << parameter) - 1;
        for (int i = 0; i < into.Length; i++)
        {
            uint word = reader.Peek(32);
            ulong value;
            if (word != 0)
            {
                int zeros = BitOperations.LeadingZeroCount(word);
                int used = zeros + 1 + parameter;
                if (used <= 32)
                {
                    value = (ulong)zeros << parameter | ((word >> (32 - used)) & mask);
                    reader.Skip(used);
                }
                else
                {
                    reader.Skip(zeros + 1);
                    value = (ulong)zeros << parameter | reader.Read(parameter);
                }
            }
            else
            {
                long zeros = 0;
                do
                {
                    reader.Skip(32);
                    zeros += 32;
                    if (reader.Overrun)
                    {
                        bits = reader;
                        return false;
                    }
                    word = reader.Peek(32);
                }
                while (word == 0);
                int last = BitOperations.LeadingZeroCount(word);
                zeros += last;
                reader.Skip(last + 1);
                value = (ulong)zeros << parameter | reader.Read(parameter);
            }
            into[i] = (long)(value >> 1) ^ -(long)(value & 1);
        }
        bits = reader;
        return !reader.Overrun;
    }

    // RFC 9639 9.2.5, the fixed predictors of orders 0 to 4
    private static void RestoreFixed(Span<long> s, int order)
    {
        switch (order)
        {
            case 1:
                for (int i = 1; i < s.Length; i++)
                    s[i] += s[i - 1];
                break;
            case 2:
                for (int i = 2; i < s.Length; i++)
                    s[i] += 2 * s[i - 1] - s[i - 2];
                break;
            case 3:
                for (int i = 3; i < s.Length; i++)
                    s[i] += 3 * (s[i - 1] - s[i - 2]) + s[i - 3];
                break;
            case 4:
                for (int i = 4; i < s.Length; i++)
                    s[i] += 4 * (s[i - 1] + s[i - 3]) - 6 * s[i - 2] - s[i - 4];
                break;
        }
    }

    private static void RestoreLpc(Span<long> s, ReadOnlySpan<long> coefficients, int shift)
    {
        int order = coefficients.Length;
        for (int i = order; i < s.Length; i++)
        {
            long sum = 0;
            var history = s.Slice(i - order, order);
            for (int j = 0; j < order; j++)
                sum += coefficients[j] * history[order - 1 - j];
            s[i] += sum >> shift;
        }
    }

    private void Decorrelate(int assignment, int count)
    {
        if (assignment < 8)
            return;
        var a = _samples[0].AsSpan(0, count);
        var b = _samples[1].AsSpan(0, count);
        switch (assignment)
        {
            case 8:
                for (int i = 0; i < a.Length; i++)
                    b[i] = a[i] - b[i];
                break;
            case 9:
                for (int i = 0; i < a.Length; i++)
                    a[i] += b[i];
                break;
            default:
                for (int i = 0; i < a.Length; i++)
                {
                    long side = b[i];
                    long mid = a[i] << 1 | (side & 1);
                    a[i] = (mid + side) >> 1;
                    b[i] = (mid - side) >> 1;
                }
                break;
        }
    }
}
