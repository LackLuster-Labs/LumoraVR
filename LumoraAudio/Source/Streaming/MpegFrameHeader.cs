// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using NLayer;

namespace Lumora.Audio;

// accepts exactly what the frame decoder accepts, so counting here and decoding whole agree on where every frame starts -xlinka
internal readonly struct MpegFrameHeader
{
    private static readonly int[][][] BitRates =
    {
        new[]
        {
            new[] { 0, 32, 64, 96, 128, 160, 192, 224, 256, 288, 320, 352, 384, 416, 448 },
            new[] { 0, 32, 48, 56, 64, 80, 96, 112, 128, 160, 192, 224, 256, 320, 384 },
            new[] { 0, 32, 40, 48, 56, 64, 80, 96, 112, 128, 160, 192, 224, 256, 320 },
        },
        new[]
        {
            new[] { 0, 32, 48, 56, 64, 80, 96, 112, 128, 144, 160, 176, 192, 224, 256 },
            new[] { 0, 8, 16, 24, 32, 40, 48, 56, 64, 80, 96, 112, 128, 144, 160 },
            new[] { 0, 8, 16, 24, 32, 40, 48, 56, 64, 80, 96, 112, 128, 144, 160 },
        },
    };

    public readonly uint Bits;

    private MpegFrameHeader(uint bits)
    {
        Bits = bits;
    }

    public MpegVersion Version => ((Bits >> 19) & 3) switch
    {
        0 => MpegVersion.Version25,
        2 => MpegVersion.Version2,
        3 => MpegVersion.Version1,
        _ => MpegVersion.Unknown,
    };

    public MpegLayer Layer => (MpegLayer)((4 - (int)((Bits >> 17) & 3)) % 4);
    public bool HasCrc => (Bits & 0x10000) == 0;
    public int BitRateIndex => (int)((Bits >> 12) & 0xF);
    public int SampleRateIndex => (int)((Bits >> 10) & 3);
    public int Padding => (int)((Bits >> 9) & 1);
    public MpegChannelMode ChannelMode => (MpegChannelMode)((Bits >> 6) & 3);
    public int ChannelModeExtension => (int)((Bits >> 4) & 3);
    public bool IsCopyrighted => (Bits & 8) == 8;
    public int Channels => ChannelMode == MpegChannelMode.Mono ? 1 : 2;

    public int SampleRate
    {
        get
        {
            int rate = SampleRateIndex switch { 0 => 44100, 1 => 48000, 2 => 32000, _ => 0 };
            return Version switch
            {
                MpegVersion.Version2 => rate / 2,
                MpegVersion.Version25 => rate / 4,
                _ => rate,
            };
        }
    }

    public int BitRate => BitRates[Version == MpegVersion.Version1 ? 0 : 1][(int)Layer - 1][BitRateIndex] * 1000;

    public int SampleCount => Layer == MpegLayer.LayerI ? 384
        : Layer == MpegLayer.LayerIII && Version != MpegVersion.Version1 ? 576
        : 1152;

    public int FrameLength => Layer == MpegLayer.LayerI
        ? (12 * BitRate / SampleRate + Padding) * 4
        : SampleCount / 8 * BitRate / SampleRate + Padding;

    // side info bytes between the header plus check word and the main data
    public int SideInfoLength => Layer != MpegLayer.LayerIII ? 0
        : Version == MpegVersion.Version1 ? (ChannelMode == MpegChannelMode.Mono ? 17 : 32)
        : (ChannelMode == MpegChannelMode.Mono ? 9 : 17);

    // free format, bitrate index 0, gets refused since a frames length is only known by finding the next one, stupid format
    public static bool TryParse(uint bits, out MpegFrameHeader header)
    {
        header = new MpegFrameHeader(bits);
        if ((bits & 0xFFE00000u) != 0xFFE00000u || (bits & 0x180000) == 0x080000 || (bits & 0x60000) == 0
            || (bits & 0xF000) == 0xF000 || (bits & 0xC00) == 0xC00)
            return false;
        switch ((bits >> 4) & 0xF)
        {
            case 0:
            case 4:
            case 5:
            case 6:
            case 7:
            case 8:
            case 12:
                break;
            default:
                return false;
        }
        if (header.BitRateIndex == 0)
            return false;
        if (header.Layer == MpegLayer.LayerII)
        {
            int rate = header.BitRate;
            bool mono = header.ChannelMode == MpegChannelMode.Mono;
            if (rate is 32000 or 48000 or 56000 or 80000 && !mono)
                return false;
            if (rate is 224000 or 256000 or 320000 or 384000 && mono)
                return false;
        }
        return header.FrameLength > 4;
    }
}
