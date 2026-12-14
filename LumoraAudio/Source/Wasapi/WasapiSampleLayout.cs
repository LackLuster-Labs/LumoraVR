// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Runtime.InteropServices;

namespace Lumora.Audio.Wasapi;

internal readonly struct WasapiSampleLayout
{
    public readonly int Channels;
    public readonly int BytesPerSample;
    public readonly int BlockAlign;
    public readonly int SampleRate;
    public readonly bool IsFloat;

    // device's speaker mask, default for the channel count when it reports none
    public readonly uint ChannelMask;

    // fold weights for the stereo read past two channels, per speaker position
    private readonly float[]? _fold;

    private WasapiSampleLayout(int channels, int bytesPerSample, int blockAlign, int sampleRate, bool isFloat, uint mask)
    {
        Channels = channels;
        BytesPerSample = bytesPerSample;
        BlockAlign = blockAlign;
        SampleRate = sampleRate;
        IsFloat = isFloat;
        ChannelMask = mask != 0 ? mask : AudioSpeakerLayout.DefaultMask(channels);
        _fold = channels > 2 ? AudioClipData.StereoFold(channels, ChannelMask) : null;
    }

    public bool IsReadable => Channels > 0 && BlockAlign >= Channels * BytesPerSample && BytesPerSample is >= 1 and <= 8 && SampleRate > 0;

    public static WasapiSampleLayout From(IntPtr format)
    {
        var header = Marshal.PtrToStructure<WaveFormat>(format);
        bool isFloat = header.FormatTag == WasapiConstants.FormatIeeeFloat;
        uint mask = 0;
        if (header.FormatTag == WasapiConstants.FormatExtensible && header.ExtraSize >= 22)
        {
            var subFormat = new byte[16];
            Marshal.Copy(format + 24, subFormat, 0, 16);
            isFloat = new Guid(subFormat) == WasapiConstants.SubtypeIeeeFloat;
            mask = unchecked((uint)Marshal.ReadInt32(format, 20));
        }
        return new WasapiSampleLayout(header.Channels, header.BitsPerSample / 8, header.BlockAlign, (int)header.SamplesPerSecond, isFloat, mask);
    }

    public unsafe void Convert(byte* source, int frames, Span<StereoSample> target)
    {
        if (Channels > 2)
        {
            int folded = Math.Min(Channels, WideSample.MaxChannels);
            float[] fold = _fold!;
            for (int i = 0; i < frames; i++)
            {
                byte* frame = source + (long)i * BlockAlign;
                float left = 0f;
                float right = 0f;
                for (int c = 0; c < folded; c++)
                {
                    float s = Read(frame, c);
                    left += s * fold[c];
                    right += s * fold[folded + c];
                }
                target[i] = new StereoSample(left, right);
            }
            return;
        }
        for (int i = 0; i < frames; i++)
        {
            byte* frame = source + (long)i * BlockAlign;
            float left = Read(frame, 0);
            float right = Channels > 1 ? Read(frame, 1) : left;
            target[i] = new StereoSample(left, right);
        }
    }

    // all channels to float, interleaved as captured
    public unsafe void ConvertAll(byte* source, int frames, Span<float> target)
    {
        for (int i = 0; i < frames; i++)
        {
            byte* frame = source + (long)i * BlockAlign;
            int at = i * Channels;
            for (int c = 0; c < Channels; c++)
                target[at + c] = Read(frame, c);
        }
    }

    private unsafe float Read(byte* frame, int channel)
    {
        byte* p = frame + channel * BytesPerSample;
        if (IsFloat)
            return BytesPerSample == 8 ? (float)*(double*)p : *(float*)p;
        return BytesPerSample switch
        {
            1 => (*p - 128) / 128f,
            2 => *(short*)p / 32768f,
            3 => ((p[0] << 8) | (p[1] << 16) | (p[2] << 24)) / 2147483648f,
            4 => *(int*)p / 2147483648f,
            _ => 0f,
        };
    }
}
