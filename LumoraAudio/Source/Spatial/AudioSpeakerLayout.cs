// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using System.Numerics;

namespace Lumora.Audio;

// which speaker each interleaved channel feeds, from a channel mask. immutable and shared, so the mixer only ever
// compares references. a mask with fewer bits than channels leaves the rest on no speaker -xlinka
public sealed class AudioSpeakerLayout
{
    public const uint StereoMask = 0x3;
    public const uint QuadMask = 0x33;
    public const uint Surround51Mask = 0x3F;
    public const uint Surround51SideMask = 0x60F;
    public const uint Surround71Mask = 0x63F;

    private static readonly object CacheLock = new();
    private static readonly Dictionary<ulong, AudioSpeakerLayout> Cache = new();

    public static readonly AudioSpeakerLayout Mono = Get(0x4, 1);
    public static readonly AudioSpeakerLayout Stereo = Get(StereoMask, 2);
    public static readonly AudioSpeakerLayout Quad = Get(QuadMask, 4);
    public static readonly AudioSpeakerLayout Surround51 = Get(Surround51Mask, 6);
    public static readonly AudioSpeakerLayout Surround51Side = Get(Surround51SideMask, 6);
    public static readonly AudioSpeakerLayout Surround71 = Get(Surround71Mask, 8);

    private readonly int[] _ring;
    private readonly (int Left, int Right)[] _pairs;

    private AudioSpeakerLayout(uint mask, int channels)
    {
        Mask = mask;
        ChannelCount = channels;
        Speakers = new AudioSpeaker[channels];
        uint rest = mask;
        for (int c = 0; c < channels; c++)
        {
            if (rest == 0)
            {
                Speakers[c] = AudioSpeaker.None;
                continue;
            }
            uint bit = rest & (~rest + 1);
            Speakers[c] = (AudioSpeaker)bit;
            rest &= ~bit;
        }

        Azimuths = new float[channels];
        bool center = Has(AudioSpeaker.FrontCenter);
        bool side = Has(AudioSpeaker.SideLeft) || Has(AudioSpeaker.SideRight);
        bool back = Has(AudioSpeaker.BackLeft) || Has(AudioSpeaker.BackRight);
        float front = !center && !side && back ? 45f : 30f;
        float backAngle = side ? 150f : center ? 110f : 135f;
        float sideAngle = back ? 90f : 110f;
        for (int c = 0; c < channels; c++)
        {
            Azimuths[c] = Speakers[c] switch
            {
                AudioSpeaker.FrontLeft => -front,
                AudioSpeaker.FrontRight => front,
                AudioSpeaker.FrontCenter => 0f,
                AudioSpeaker.FrontLeftOfCenter => -15f,
                AudioSpeaker.FrontRightOfCenter => 15f,
                AudioSpeaker.BackLeft => -backAngle,
                AudioSpeaker.BackRight => backAngle,
                AudioSpeaker.SideLeft => -sideAngle,
                AudioSpeaker.SideRight => sideAngle,
                AudioSpeaker.BackCenter => 180f,
                // sub, height speakers and channels on no speaker are off the ring, nothing pans onto them
                _ => float.NaN,
            };
        }

        var ring = new List<int>(channels);
        for (int c = 0; c < channels; c++)
        {
            if (float.IsFinite(Azimuths[c]))
                ring.Add(c);
        }
        ring.Sort((a, b) => Azimuths[a].CompareTo(Azimuths[b]));
        _ring = ring.ToArray();

        LowFrequencyChannel = IndexOf(AudioSpeaker.LowFrequency);
        _pairs = BuildPairs();
    }

    public uint Mask { get; }
    public int ChannelCount { get; }

    // per channel, in channel order
    public AudioSpeaker[] Speakers { get; }

    // degrees clockwise from straight ahead, NaN for a channel nothing is panned onto
    public float[] Azimuths { get; }

    public int LowFrequencyChannel { get; }

    public bool IsSurround => ChannelCount > 2;

    // floor channels in azimuth order, positioned sounds pan across these
    internal ReadOnlySpan<int> Ring => _ring;

    // how a chain of stereo filters runs over these channels, left and right of one pair or the same channel twice
    // for a lone one. front pair first, sub never in here
    internal ReadOnlySpan<(int Left, int Right)> EffectPairs => _pairs;

    public bool Has(AudioSpeaker speaker) => IndexOf(speaker) >= 0;

    public int IndexOf(AudioSpeaker speaker)
    {
        for (int c = 0; c < Speakers.Length; c++)
        {
            if (Speakers[c] == speaker)
                return c;
        }
        return -1;
    }

    public string Name => Mask switch
    {
        StereoMask when ChannelCount == 2 => "Stereo",
        QuadMask when ChannelCount == 4 => "Quad",
        Surround51Mask or Surround51SideMask when ChannelCount == 6 => "5.1",
        Surround71Mask when ChannelCount == 8 => "7.1",
        _ => ChannelCount == 1 ? "Mono" : $"{ChannelCount} channels",
    };

    public override string ToString() => $"{Name} (0x{Mask:X})";

    public static uint DefaultMask(int channels) => channels switch
    {
        <= 0 => 0,
        1 => 0x4,
        2 => StereoMask,
        3 => 0x7,
        4 => QuadMask,
        5 => 0x37,
        6 => Surround51Mask,
        7 => 0x70F,
        _ => Surround71Mask,
    };

    // the source's own mask if it has enough bits, else DefaultMask for the count
    public static AudioSpeakerLayout For(int channels, uint mask = 0)
    {
        channels = Math.Clamp(channels, 1, WideSample.MaxChannels);
        if (mask == 0)
            mask = DefaultMask(channels);
        // common shapes skip the cache lock, this gets asked on the audio thread
        if (channels == 1)
            return Mono;
        if (channels == 2 && mask == StereoMask)
            return Stereo;
        if (channels == 4 && mask == QuadMask)
            return Quad;
        if (channels == 6 && mask == Surround51Mask)
            return Surround51;
        if (channels == 6 && mask == Surround51SideMask)
            return Surround51Side;
        if (channels == 8 && mask == Surround71Mask)
            return Surround71;
        // more bits than channels, drop the highest ones
        while (BitOperations.PopCount(mask) > channels)
            mask &= ~(1u << (31 - BitOperations.LeadingZeroCount(mask)));
        return Get(mask, channels);
    }

    public static AudioSpeakerLayout FromMask(uint mask)
    {
        int channels = BitOperations.PopCount(mask);
        return channels <= 0 ? Stereo : For(Math.Min(channels, WideSample.MaxChannels), mask);
    }

    public static AudioSpeakerLayout For(AudioSpeakerSetup setup) => setup switch
    {
        AudioSpeakerSetup.Quad => Quad,
        AudioSpeakerSetup.Surround51 => Surround51Side,
        AudioSpeakerSetup.Surround71 => Surround71,
        _ => Stereo,
    };

    private static AudioSpeakerLayout Get(uint mask, int channels)
    {
        ulong key = (ulong)mask | ((ulong)channels << 32);
        lock (CacheLock)
        {
            if (!Cache.TryGetValue(key, out var layout))
            {
                layout = new AudioSpeakerLayout(mask, channels);
                Cache[key] = layout;
            }
            return layout;
        }
    }

    private (int, int)[] BuildPairs()
    {
        var pairs = new List<(int, int)>(ChannelCount);
        var used = new bool[ChannelCount];
        void Pair(AudioSpeaker left, AudioSpeaker right)
        {
            int l = IndexOf(left);
            int r = IndexOf(right);
            if (l >= 0 && r >= 0)
                pairs.Add((l, r));
            else if (l >= 0)
                pairs.Add((l, l));
            else if (r >= 0)
                pairs.Add((r, r));
            if (l >= 0) used[l] = true;
            if (r >= 0) used[r] = true;
        }
        void Single(AudioSpeaker speaker)
        {
            int c = IndexOf(speaker);
            if (c < 0)
                return;
            pairs.Add((c, c));
            used[c] = true;
        }
        Pair(AudioSpeaker.FrontLeft, AudioSpeaker.FrontRight);
        Pair(AudioSpeaker.FrontLeftOfCenter, AudioSpeaker.FrontRightOfCenter);
        Single(AudioSpeaker.FrontCenter);
        Pair(AudioSpeaker.BackLeft, AudioSpeaker.BackRight);
        Pair(AudioSpeaker.SideLeft, AudioSpeaker.SideRight);
        Single(AudioSpeaker.BackCenter);
        Pair(AudioSpeaker.TopFrontLeft, AudioSpeaker.TopFrontRight);
        Pair(AudioSpeaker.TopBackLeft, AudioSpeaker.TopBackRight);
        Single(AudioSpeaker.TopCenter);
        Single(AudioSpeaker.TopFrontCenter);
        Single(AudioSpeaker.TopBackCenter);
        for (int c = 0; c < ChannelCount; c++)
        {
            if (!used[c] && Speakers[c] != AudioSpeaker.LowFrequency)
                pairs.Add((c, c));
        }
        return pairs.ToArray();
    }
}
