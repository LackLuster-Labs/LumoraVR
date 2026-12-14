// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.IO;

namespace Lumora.Audio;

// one channels individual_channel_stream per ISO/IEC 14496-3 4.4.2.7, window info, sections, scalefactors, pulses,
// TNS, spectral data, read into a dequantised spectrum then noise substitution and TNS on request
// holds the channels overlap and last window shape between blocks, everything else is per block
// a short windows coefficients sit at window * FrameLength / 8, grouped windows already pulled apart
internal sealed class AacChannel
{
    public const int ZeroBook = 0;
    public const int NoiseBook = 13;
    public const int IntensityOutOfPhase = 14;
    public const int IntensityInPhase = 15;

    // band entries per window group, past the 51 bands of the largest long table
    public const int Stride = 64;

    private const int Pow43Size = 8192 + 16;
    private const int QuarterBias = 155;

    // |q|^(4/3) for every value an escape plus a pulse on top of it can reach
    private static readonly float[] Pow43 = BuildPow43();

    // 2^(x/4) for x from -155 to 155, scalefactor gains, noise energies, intensity positions
    private static readonly float[] Pow2Quarter = BuildPow2Quarter();

    private readonly int _frameLength;
    private readonly int _shortLength;
    private readonly short[] _longOffsets;
    private readonly short[] _shortOffsets;
    private readonly int _tnsLong;
    private readonly int _tnsShort;

    private readonly int[] _quant;
    private readonly int[] _pulsePosition = new int[4];
    private readonly int[] _pulseAmp = new int[4];
    private int _pulseCount;

    private bool _tns;
    private readonly int[] _tnsFilters = new int[8];
    private readonly int[] _tnsResolution = new int[8];
    private readonly int[] _tnsLength = new int[8 * 4];
    private readonly int[] _tnsOrder = new int[8 * 4];
    private readonly bool[] _tnsDown = new bool[8 * 4];
    private readonly int[] _tnsCoef = new int[8 * 4 * 32];
    private readonly float[] _lpc = new float[32];
    private readonly double[] _parcor = new double[32];
    private readonly double[] _a = new double[33];
    private readonly double[] _b = new double[33];

    public AacChannel(int frameLength, int rateIndex)
    {
        _frameLength = frameLength;
        _shortLength = frameLength / 8;
        bool frame960 = frameLength == 960;
        _longOffsets = AacBands.Long(rateIndex, frame960);
        _shortOffsets = AacBands.Short(rateIndex, frame960);
        _tnsLong = AacBands.TnsMaxBandsLong(rateIndex);
        _tnsShort = AacBands.TnsMaxBandsShort(rateIndex);
        Overlap = new float[frameLength];
        Spectrum = new float[frameLength];
        Output = new float[frameLength];
        _quant = new int[frameLength];
        Offsets = _longOffsets;
        GroupLength[0] = 1;
        Groups = 1;
    }

    // kept between blocks
    public float[] Overlap { get; }
    public int PreviousShape { get; set; }

    // this block's
    public float[] Spectrum { get; }
    public float[] Output { get; }
    public bool Present { get; set; }

    // the channel this one repeats this block, -1 for none
    public int CopyOf { get; set; } = -1;

    // as the right channel of a pair, which bands mid/side marks, per group * Stride + band
    public bool[] MidSideUsed { get; } = new bool[8 * Stride];

    public int Sequence { get; private set; }
    public int Shape { get; private set; }
    public int MaxSfb { get; private set; }
    public int Groups { get; private set; }
    public int[] GroupLength { get; } = new int[8];
    public short[] Offsets { get; private set; }

    // bands the window type has at this rate
    public int BandCount { get; private set; }

    public int WindowLength => Sequence == AacFilterbank.EightShort ? _shortLength : _frameLength;

    // per group * Stride + band, the codebook then the scalefactor, intensity position or noise energy
    public byte[] BandType { get; } = new byte[8 * Stride];
    public int[] Scale { get; } = new int[8 * Stride];

    public void ReadInfo(ref ClipBits bits)
    {
        bits.Skip(1);
        int sequence = (int)bits.Read(2);
        Shape = (int)bits.Read(1);
        Sequence = sequence;
        if (sequence == AacFilterbank.EightShort)
        {
            MaxSfb = (int)bits.Read(4);
            int grouping = (int)bits.Read(7);
            int groups = 1;
            GroupLength[0] = 1;
            for (int i = 0; i < 7; i++)
            {
                if ((grouping & (1 << (6 - i))) != 0)
                {
                    GroupLength[groups - 1]++;
                }
                else
                {
                    GroupLength[groups] = 1;
                    groups++;
                }
            }
            Groups = groups;
            Offsets = _shortOffsets;
            BandCount = _shortOffsets.Length - 1;
        }
        else
        {
            MaxSfb = (int)bits.Read(6);
            if (bits.ReadBit())
                throw Damaged("prediction in a low complexity stream");
            Groups = 1;
            GroupLength[0] = 1;
            Offsets = _longOffsets;
            BandCount = _longOffsets.Length - 1;
        }
        if (MaxSfb > BandCount)
            throw Damaged("more bands than the window has");
    }

    // a channel pairs common window, the right channel takes the lefts info
    public void CopyInfo(AacChannel from)
    {
        Sequence = from.Sequence;
        Shape = from.Shape;
        MaxSfb = from.MaxSfb;
        Groups = from.Groups;
        Array.Copy(from.GroupLength, GroupLength, 8);
        Offsets = from.Offsets;
        BandCount = from.BandCount;
    }

    public void ReadStream(ref ClipBits bits, bool commonWindow)
    {
        int globalGain = (int)bits.Read(8);
        if (!commonWindow)
            ReadInfo(ref bits);
        ReadSections(ref bits);
        ReadScalefactors(ref bits, globalGain);
        _pulseCount = 0;
        if (bits.ReadBit())
            ReadPulses(ref bits);
        _tns = false;
        if (bits.ReadBit())
            ReadTns(ref bits);
        if (bits.ReadBit())
            throw Damaged("gain control in a low complexity stream");
        if (bits.Overrun)
            throw Damaged("cut short");
        ReadSpectrum(ref bits);
        if (bits.Overrun)
            throw Damaged("cut short");
        Dequantise();
    }

    private void ReadSections(ref ClipBits bits)
    {
        int lengthBits = Sequence == AacFilterbank.EightShort ? 3 : 5;
        int escape = (1 << lengthBits) - 1;
        var bandType = BandType;
        for (int g = 0; g < Groups; g++)
        {
            int k = 0;
            int row = g * Stride;
            while (k < MaxSfb)
            {
                int book = (int)bits.Read(4);
                if (book == 12)
                    throw Damaged("reserved codebook");
                int length = 0;
                int step;
                do
                {
                    step = (int)bits.Read(lengthBits);
                    length += step;
                    if (bits.Overrun)
                        throw Damaged("cut short");
                } while (step == escape);
                if (k + length > MaxSfb)
                    throw Damaged("a section past the last band");
                for (int sfb = k; sfb < k + length; sfb++)
                    bandType[row + sfb] = (byte)book;
                k += length;
            }
            for (int sfb = MaxSfb; sfb < Stride; sfb++)
                bandType[row + sfb] = ZeroBook;
        }
    }

    private void ReadScalefactors(ref ClipBits bits, int globalGain)
    {
        int scalefactor = globalGain;
        int position = 0;
        int noise = globalGain - 90;
        bool firstNoise = true;
        var book = AacCodebook.Scalefactor;
        var bandType = BandType;
        var scale = Scale;
        for (int g = 0; g < Groups; g++)
        {
            int row = g * Stride;
            for (int sfb = 0; sfb < MaxSfb; sfb++)
            {
                switch (bandType[row + sfb])
                {
                    case ZeroBook:
                        scale[row + sfb] = 0;
                        break;
                    case IntensityOutOfPhase:
                    case IntensityInPhase:
                        position += book.Decode(ref bits) - 60;
                        scale[row + sfb] = Math.Clamp(position, -155, 100);
                        break;
                    case NoiseBook:
                        if (firstNoise)
                        {
                            noise += (int)bits.Read(9) - 256;
                            firstNoise = false;
                        }
                        else
                        {
                            noise += book.Decode(ref bits) - 60;
                        }
                        scale[row + sfb] = Math.Clamp(noise, -155, 100);
                        break;
                    default:
                        scalefactor += book.Decode(ref bits) - 60;
                        if ((uint)scalefactor > 255)
                            throw Damaged("scalefactor out of range");
                        scale[row + sfb] = scalefactor;
                        break;
                }
            }
        }
    }

    private void ReadPulses(ref ClipBits bits)
    {
        if (Sequence == AacFilterbank.EightShort)
            throw Damaged("pulses in short windows");
        int count = (int)bits.Read(2) + 1;
        int startBand = (int)bits.Read(6);
        if (startBand >= BandCount)
            throw Damaged("pulses past the last band");
        int position = Offsets[startBand];
        int end = Offsets[BandCount];
        for (int i = 0; i < count; i++)
        {
            position += (int)bits.Read(5);
            if (position >= end)
                throw Damaged("pulses past the last band");
            _pulsePosition[i] = position;
            _pulseAmp[i] = (int)bits.Read(4);
        }
        _pulseCount = count;
    }

    private void ReadTns(ref ClipBits bits)
    {
        bool isShort = Sequence == AacFilterbank.EightShort;
        int windows = isShort ? 8 : 1;
        int filterBits = isShort ? 1 : 2;
        int lengthBits = isShort ? 4 : 6;
        int orderBits = isShort ? 3 : 5;
        int maxOrder = isShort ? 7 : 12;
        for (int w = 0; w < windows; w++)
        {
            int filters = (int)bits.Read(filterBits);
            _tnsFilters[w] = filters;
            if (filters == 0)
                continue;
            int resolution = (int)bits.Read(1);
            _tnsResolution[w] = resolution;
            for (int f = 0; f < filters; f++)
            {
                int at = w * 4 + f;
                _tnsLength[at] = (int)bits.Read(lengthBits);
                int order = (int)bits.Read(orderBits);
                if (order > maxOrder)
                    throw Damaged("TNS order past the profile's limit");
                _tnsOrder[at] = order;
                if (order == 0)
                    continue;
                _tnsDown[at] = bits.ReadBit();
                int coefBits = resolution + 3 - (bits.ReadBit() ? 1 : 0);
                for (int i = 0; i < order; i++)
                    _tnsCoef[at * 32 + i] = bits.ReadSigned(coefBits);
            }
        }
        _tns = true;
    }

    private void ReadSpectrum(ref ClipBits bits)
    {
        var quant = _quant;
        Array.Clear(quant);
        var offsets = Offsets;
        var bandType = BandType;
        int stride = Sequence == AacFilterbank.EightShort ? _shortLength : 0;
        int window = 0;
        for (int g = 0; g < Groups; g++)
        {
            int length = GroupLength[g];
            int row = g * Stride;
            for (int sfb = 0; sfb < MaxSfb; sfb++)
            {
                int number = bandType[row + sfb];
                if (number == ZeroBook || number >= NoiseBook)
                    continue;
                var book = AacCodebook.Spectral[number];
                var values = book.Values;
                int start = offsets[sfb];
                int end = offsets[sfb + 1];
                for (int w = 0; w < length; w++)
                {
                    int at = (window + w) * stride;
                    if (book.Dimension == 4)
                    {
                        for (int k = start; k < end; k += 4)
                        {
                            int index = book.Decode(ref bits) * 4;
                            int a = values[index];
                            int b = values[index + 1];
                            int c = values[index + 2];
                            int d = values[index + 3];
                            if (book.Unsigned)
                            {
                                if (a != 0 && bits.ReadBit())
                                    a = -a;
                                if (b != 0 && bits.ReadBit())
                                    b = -b;
                                if (c != 0 && bits.ReadBit())
                                    c = -c;
                                if (d != 0 && bits.ReadBit())
                                    d = -d;
                            }
                            quant[at + k] = a;
                            quant[at + k + 1] = b;
                            quant[at + k + 2] = c;
                            quant[at + k + 3] = d;
                        }
                    }
                    else
                    {
                        bool escapes = number == 11;
                        for (int k = start; k < end; k += 2)
                        {
                            int index = book.Decode(ref bits) * 2;
                            int y = values[index];
                            int z = values[index + 1];
                            if (book.Unsigned)
                            {
                                if (y != 0 && bits.ReadBit())
                                    y = -y;
                                if (z != 0 && bits.ReadBit())
                                    z = -z;
                            }
                            if (escapes)
                            {
                                if (y == 16 || y == -16)
                                    y = y > 0 ? Escape(ref bits) : -Escape(ref bits);
                                if (z == 16 || z == -16)
                                    z = z > 0 ? Escape(ref bits) : -Escape(ref bits);
                            }
                            quant[at + k] = y;
                            quant[at + k + 1] = z;
                        }
                    }
                    if (bits.Overrun)
                        throw Damaged("cut short");
                }
            }
            window += length;
        }
        for (int i = 0; i < _pulseCount; i++)
        {
            int k = _pulsePosition[i];
            if (quant[k] > 0)
                quant[k] += _pulseAmp[i];
            else
                quant[k] -= _pulseAmp[i];
        }
    }

    // a run of ones, a zero, then that many plus four bits, 16 to 8191
    private static int Escape(ref ClipBits bits)
    {
        int ones = 0;
        while (bits.ReadBit())
        {
            if (++ones > 8)
                throw Damaged("escape past 8191");
        }
        return (1 << (ones + 4)) + (int)bits.Read(ones + 4);
    }

    private void Dequantise()
    {
        var spectrum = Spectrum;
        var quant = _quant;
        Array.Clear(spectrum);
        var offsets = Offsets;
        int stride = Sequence == AacFilterbank.EightShort ? _shortLength : 0;
        int window = 0;
        for (int g = 0; g < Groups; g++)
        {
            int length = GroupLength[g];
            int row = g * Stride;
            for (int sfb = 0; sfb < MaxSfb; sfb++)
            {
                int number = BandType[row + sfb];
                if (number == ZeroBook || number >= NoiseBook)
                    continue;
                float gain = Pow2Quarter[Scale[row + sfb] - 100 + QuarterBias];
                int start = offsets[sfb];
                int end = offsets[sfb + 1];
                for (int w = 0; w < length; w++)
                {
                    int at = (window + w) * stride;
                    for (int k = at + start; k < at + end; k++)
                    {
                        int q = quant[k];
                        if (q > 0)
                            spectrum[k] = Pow43[q] * gain;
                        else if (q < 0)
                            spectrum[k] = -(Pow43[-q] * gain);
                    }
                }
            }
            window += length;
        }
    }

    // noise substitution, each noise band of each window gets its own random run scaled to the bands energy
    // with a partner, bands noisy in both channels and marked in partnerMask take the partners run instead
    public void FillNoise(ref uint state, AacChannel? partner, ReadOnlySpan<bool> partnerMask)
    {
        var spectrum = Spectrum;
        var offsets = Offsets;
        int stride = Sequence == AacFilterbank.EightShort ? _shortLength : 0;
        int window = 0;
        for (int g = 0; g < Groups; g++)
        {
            int length = GroupLength[g];
            int row = g * Stride;
            for (int sfb = 0; sfb < MaxSfb; sfb++)
            {
                if (BandType[row + sfb] != NoiseBook)
                    continue;
                int start = offsets[sfb];
                int end = offsets[sfb + 1];
                if (partner != null && partnerMask[row + sfb] && partner.BandType[row + sfb] == NoiseBook)
                {
                    int step = Math.Clamp(Scale[row + sfb] - partner.Scale[row + sfb], -QuarterBias, QuarterBias);
                    float ratio = Pow2Quarter[step + QuarterBias];
                    var source = partner.Spectrum;
                    for (int w = 0; w < length; w++)
                    {
                        int at = (window + w) * stride;
                        for (int k = at + start; k < at + end; k++)
                            spectrum[k] = source[k] * ratio;
                    }
                    continue;
                }
                float gain = Pow2Quarter[Scale[row + sfb] + QuarterBias];
                for (int w = 0; w < length; w++)
                {
                    int at = (window + w) * stride;
                    double energy = 0;
                    uint s = state;
                    for (int k = at + start; k < at + end; k++)
                    {
                        s ^= s << 13;
                        s ^= s >> 17;
                        s ^= s << 5;
                        float r = (int)s * (1f / 2147483648f);
                        spectrum[k] = r;
                        energy += (double)r * r;
                    }
                    state = s;
                    float scale = energy > 0 ? (float)(gain / Math.Sqrt(energy)) : 0f;
                    for (int k = at + start; k < at + end; k++)
                        spectrum[k] *= scale;
                }
            }
            window += length;
        }
    }

    // 2^(x/4), x within 155 of zero
    public static float Quarter(int x) => Pow2Quarter[Math.Clamp(x, -QuarterBias, QuarterBias) + QuarterBias];

    // the all pole TNS filters of ISO/IEC 14496-3 4.6.9.3 over the bands each one covers
    public void ApplyTns()
    {
        if (!_tns)
            return;
        bool isShort = Sequence == AacFilterbank.EightShort;
        int windows = isShort ? 8 : 1;
        int windowLength = isShort ? _shortLength : _frameLength;
        int limit = Math.Min(isShort ? _tnsShort : _tnsLong, MaxSfb);
        var offsets = Offsets;
        var spectrum = Spectrum;
        for (int w = 0; w < windows; w++)
        {
            int bottom = BandCount;
            for (int f = 0; f < _tnsFilters[w]; f++)
            {
                int at = w * 4 + f;
                int top = bottom;
                bottom = Math.Max(top - _tnsLength[at], 0);
                int order = _tnsOrder[at];
                if (order == 0)
                    continue;
                Coefficients(at, order, _tnsResolution[w] + 3);
                int start = offsets[Math.Min(bottom, limit)];
                int end = offsets[Math.Min(top, limit)];
                int size = end - start;
                if (size <= 0)
                    continue;
                var lpc = _lpc;
                int origin = w * windowLength;
                if (_tnsDown[at])
                {
                    int first = origin + end - 1;
                    for (int m = 0; m < size; m++)
                    {
                        int k = first - m;
                        float y = spectrum[k];
                        int taps = Math.Min(m, order);
                        for (int i = 1; i <= taps; i++)
                            y -= lpc[i] * spectrum[k + i];
                        spectrum[k] = y;
                    }
                }
                else
                {
                    int first = origin + start;
                    for (int m = 0; m < size; m++)
                    {
                        int k = first + m;
                        float y = spectrum[k];
                        int taps = Math.Min(m, order);
                        for (int i = 1; i <= taps; i++)
                            y -= lpc[i] * spectrum[k - i];
                        spectrum[k] = y;
                    }
                }
            }
        }
    }

    // sign extended indices to reflection coefficients, then the step-up recursion to direct form lpc[1..order]
    private void Coefficients(int at, int order, int resolution)
    {
        double positive = ((1 << (resolution - 1)) - 0.5) / (Math.PI / 2.0);
        double negative = ((1 << (resolution - 1)) + 0.5) / (Math.PI / 2.0);
        var parcor = _parcor;
        for (int i = 0; i < order; i++)
        {
            int c = _tnsCoef[at * 32 + i];
            parcor[i] = Math.Sin(c / (c >= 0 ? positive : negative));
        }
        var a = _a;
        var b = _b;
        a[0] = 1.0;
        for (int m = 1; m <= order; m++)
        {
            double k = parcor[m - 1];
            for (int i = 1; i < m; i++)
                b[i] = a[i] + k * a[m - i];
            for (int i = 1; i < m; i++)
                a[i] = b[i];
            a[m] = k;
        }
        for (int i = 1; i <= order; i++)
            _lpc[i] = (float)a[i];
    }

    private static float[] BuildPow43()
    {
        var table = new float[Pow43Size];
        for (int i = 0; i < table.Length; i++)
            table[i] = (float)Math.Pow(i, 4.0 / 3.0);
        return table;
    }

    private static float[] BuildPow2Quarter()
    {
        var table = new float[2 * QuarterBias + 1];
        for (int i = 0; i < table.Length; i++)
            table[i] = (float)Math.Pow(2.0, (i - QuarterBias) / 4.0);
        return table;
    }

    internal static InvalidDataException Damaged(string what) => new("this AAC block can't be read: " + what + ".");
}
