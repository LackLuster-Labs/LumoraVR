// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;

namespace Lumora.Audio;

// gain matrix one row per speaker, gains[speaker * channels + channel]
// a missing speakers share goes to whats left at -3 dB like a home cinema downmix, so 5.1 on stereo is L = FL + 0.707
// C + 0.707 BL
// sub gets left out unless asked for, nowhere to put it without one -xlinka
public static class AudioChannelMap
{
    public const float MinusThreeDb = 0.70710677f;

    // where an unpositioned signal plays
    public static void Static(AudioSpeakerLayout signal, AudioSpeakerTarget target, AudioSpeakerLayout bus, Span<float> gains)
    {
        int k = signal.ChannelCount;
        gains.Slice(0, bus.ChannelCount * k).Clear();
        if (target == AudioSpeakerTarget.Auto)
        {
            if (k == 1)
            {
                // mono at full on the front pair, the way a stereo device plays it
                Put(bus, gains, k, AudioSpeaker.FrontLeft, 0, 1f);
                Put(bus, gains, k, AudioSpeaker.FrontRight, 0, 1f);
                return;
            }
            bool bothSurrounds = (signal.Has(AudioSpeaker.BackLeft) || signal.Has(AudioSpeaker.BackRight))
                                 && (signal.Has(AudioSpeaker.SideLeft) || signal.Has(AudioSpeaker.SideRight));
            // 5.1 surrounds sit at 110 degrees which on 7.1 is the side pair not the back one
            bool surroundsToSides = !bothSurrounds && signal.Has(AudioSpeaker.FrontCenter)
                                    && (signal.Has(AudioSpeaker.BackLeft) || signal.Has(AudioSpeaker.BackRight))
                                    && bus.Has(AudioSpeaker.SideLeft) && bus.Has(AudioSpeaker.BackLeft);
            for (int c = 0; c < k; c++)
                Place(signal, bus, gains, k, c, bothSurrounds, surroundsToSides);
            return;
        }

        Span<float> stereo = stackalloc float[2 * WideSample.MaxChannels];
        Span<float> mono = stackalloc float[WideSample.MaxChannels];
        FoldToStereo(signal, stereo);
        FoldToMono(signal, mono);
        switch (target)
        {
            case AudioSpeakerTarget.Front:
                PairTo(bus, gains, k, stereo, AudioSpeaker.FrontLeft, AudioSpeaker.FrontRight, 1f);
                break;
            case AudioSpeakerTarget.FrontLeft:
                MonoTo(bus, gains, k, mono, AudioSpeaker.FrontLeft);
                break;
            case AudioSpeakerTarget.FrontRight:
                MonoTo(bus, gains, k, mono, AudioSpeaker.FrontRight);
                break;
            case AudioSpeakerTarget.Center:
                MonoTo(bus, gains, k, mono, AudioSpeaker.FrontCenter);
                break;
            case AudioSpeakerTarget.LowFrequency:
                MonoTo(bus, gains, k, mono, AudioSpeaker.LowFrequency);
                break;
            case AudioSpeakerTarget.Back:
                SurroundPairTo(bus, gains, k, stereo, AudioSpeaker.BackLeft, AudioSpeaker.BackRight, AudioSpeaker.SideLeft, AudioSpeaker.SideRight);
                break;
            case AudioSpeakerTarget.BackLeft:
                MonoTo(bus, gains, k, mono, AudioSpeaker.BackLeft);
                break;
            case AudioSpeakerTarget.BackRight:
                MonoTo(bus, gains, k, mono, AudioSpeaker.BackRight);
                break;
            case AudioSpeakerTarget.Side:
                SurroundPairTo(bus, gains, k, stereo, AudioSpeaker.SideLeft, AudioSpeaker.SideRight, AudioSpeaker.BackLeft, AudioSpeaker.BackRight);
                break;
            case AudioSpeakerTarget.SideLeft:
                MonoTo(bus, gains, k, mono, AudioSpeaker.SideLeft);
                break;
            case AudioSpeakerTarget.SideRight:
                MonoTo(bus, gains, k, mono, AudioSpeaker.SideRight);
                break;
            case AudioSpeakerTarget.Everywhere:
                PairTo(bus, gains, k, stereo, AudioSpeaker.FrontLeft, AudioSpeaker.FrontRight, 1f);
                if (bus.Has(AudioSpeaker.BackLeft))
                    PairTo(bus, gains, k, stereo, AudioSpeaker.BackLeft, AudioSpeaker.BackRight, 1f);
                if (bus.Has(AudioSpeaker.SideLeft))
                    PairTo(bus, gains, k, stereo, AudioSpeaker.SideLeft, AudioSpeaker.SideRight, 1f);
                if (bus.Has(AudioSpeaker.FrontCenter))
                    AddMono(bus, gains, k, mono, bus.IndexOf(AudioSpeaker.FrontCenter), 1f);
                break;
        }
    }

    // 2 x channels, left row then right row
    public static void FoldToStereo(AudioSpeakerLayout signal, Span<float> gains)
        => Static(signal, AudioSpeakerTarget.Auto, AudioSpeakerLayout.Stereo, gains);

    // 1 x channels, half of left plus half of right like a stereo frame's own fold
    public static void FoldToMono(AudioSpeakerLayout signal, Span<float> gains)
    {
        int k = signal.ChannelCount;
        if (k == 1)
        {
            gains[0] = 1f;
            return;
        }
        Span<float> stereo = stackalloc float[2 * WideSample.MaxChannels];
        FoldToStereo(signal, stereo);
        for (int c = 0; c < k; c++)
            gains[c] = 0.5f * (stereo[c] + stereo[k + c]);
    }

    // which source channels an output carries, count from first, 0 = through the last
    // one channel plays mono, two as a stereo pair, whatever speakers they were
    public static AudioSpeakerLayout Carried(int channels, uint mask, int first, int count, out int start, out int carried)
    {
        channels = Math.Clamp(channels, 1, WideSample.MaxChannels);
        start = Math.Clamp(first, 0, channels - 1);
        carried = count > 0 ? Math.Min(count, channels - start) : channels - start;
        var source = AudioSpeakerLayout.For(channels, mask);
        if (start == 0 && carried == channels)
            return source;
        if (carried == 1)
            return AudioSpeakerLayout.Mono;
        if (carried == 2)
            return AudioSpeakerLayout.Stereo;
        uint picked = 0;
        for (int c = start; c < start + carried; c++)
        {
            var speaker = source.Speakers[c];
            if (speaker == AudioSpeaker.None)
                return AudioSpeakerLayout.For(carried);
            picked |= (uint)speaker;
        }
        return AudioSpeakerLayout.For(carried, picked);
    }

    private static void Place(AudioSpeakerLayout signal, AudioSpeakerLayout bus, Span<float> gains, int k, int c, bool bothSurrounds, bool surroundsToSides)
    {
        var speaker = Floor(signal.Speakers[c]);
        // two surround pairs folding into one share it at -3 dB each
        float surround = bothSurrounds ? MinusThreeDb : 1f;
        switch (speaker)
        {
            case AudioSpeaker.BackLeft when surroundsToSides:
                Put(bus, gains, k, AudioSpeaker.SideLeft, c, 1f);
                return;
            case AudioSpeaker.BackRight when surroundsToSides:
                Put(bus, gains, k, AudioSpeaker.SideRight, c, 1f);
                return;
        }
        if (speaker != AudioSpeaker.None && bus.Has(speaker))
        {
            Put(bus, gains, k, speaker, c, 1f);
            return;
        }
        switch (speaker)
        {
            case AudioSpeaker.FrontCenter:
                Put(bus, gains, k, AudioSpeaker.FrontLeft, c, MinusThreeDb);
                Put(bus, gains, k, AudioSpeaker.FrontRight, c, MinusThreeDb);
                break;
            case AudioSpeaker.LowFrequency:
                break;
            case AudioSpeaker.FrontLeftOfCenter:
                SplitOrOne(bus, gains, k, c, AudioSpeaker.FrontLeft);
                break;
            case AudioSpeaker.FrontRightOfCenter:
                SplitOrOne(bus, gains, k, c, AudioSpeaker.FrontRight);
                break;
            case AudioSpeaker.BackCenter:
                if (bus.Has(AudioSpeaker.BackLeft))
                {
                    Put(bus, gains, k, AudioSpeaker.BackLeft, c, MinusThreeDb);
                    Put(bus, gains, k, AudioSpeaker.BackRight, c, MinusThreeDb);
                }
                else if (bus.Has(AudioSpeaker.SideLeft))
                {
                    Put(bus, gains, k, AudioSpeaker.SideLeft, c, MinusThreeDb);
                    Put(bus, gains, k, AudioSpeaker.SideRight, c, MinusThreeDb);
                }
                else
                {
                    Put(bus, gains, k, AudioSpeaker.FrontLeft, c, 0.5f);
                    Put(bus, gains, k, AudioSpeaker.FrontRight, c, 0.5f);
                }
                break;
            case AudioSpeaker.BackLeft:
                Surround(bus, gains, k, c, AudioSpeaker.SideLeft, AudioSpeaker.FrontLeft, surround);
                break;
            case AudioSpeaker.BackRight:
                Surround(bus, gains, k, c, AudioSpeaker.SideRight, AudioSpeaker.FrontRight, surround);
                break;
            case AudioSpeaker.SideLeft:
                Surround(bus, gains, k, c, AudioSpeaker.BackLeft, AudioSpeaker.FrontLeft, surround);
                break;
            case AudioSpeaker.SideRight:
                Surround(bus, gains, k, c, AudioSpeaker.BackRight, AudioSpeaker.FrontRight, surround);
                break;
            default:
                Put(bus, gains, k, AudioSpeaker.FrontLeft, c, MinusThreeDb);
                Put(bus, gains, k, AudioSpeaker.FrontRight, c, MinusThreeDb);
                break;
        }
    }

    // the ceiling folds to the floor under it
    private static AudioSpeaker Floor(AudioSpeaker speaker) => speaker switch
    {
        AudioSpeaker.TopFrontLeft => AudioSpeaker.FrontLeft,
        AudioSpeaker.TopFrontRight => AudioSpeaker.FrontRight,
        AudioSpeaker.TopFrontCenter or AudioSpeaker.TopCenter => AudioSpeaker.FrontCenter,
        AudioSpeaker.TopBackLeft => AudioSpeaker.BackLeft,
        AudioSpeaker.TopBackRight => AudioSpeaker.BackRight,
        AudioSpeaker.TopBackCenter => AudioSpeaker.BackCenter,
        _ => speaker,
    };

    private static void SplitOrOne(AudioSpeakerLayout bus, Span<float> gains, int k, int c, AudioSpeaker side)
    {
        if (bus.Has(AudioSpeaker.FrontCenter))
        {
            Put(bus, gains, k, side, c, MinusThreeDb);
            Put(bus, gains, k, AudioSpeaker.FrontCenter, c, MinusThreeDb);
        }
        else
        {
            Put(bus, gains, k, side, c, 1f);
        }
    }

    private static void Surround(AudioSpeakerLayout bus, Span<float> gains, int k, int c, AudioSpeaker other, AudioSpeaker front, float share)
    {
        if (bus.Has(other))
            Put(bus, gains, k, other, c, share);
        else
            Put(bus, gains, k, front, c, MinusThreeDb);
    }

    private static void PairTo(AudioSpeakerLayout bus, Span<float> gains, int k, ReadOnlySpan<float> stereo, AudioSpeaker left, AudioSpeaker right, float scale)
    {
        int l = bus.IndexOf(left);
        int r = bus.IndexOf(right);
        for (int c = 0; c < k; c++)
        {
            if (l >= 0) gains[l * k + c] += stereo[c] * scale;
            if (r >= 0) gains[r * k + c] += stereo[k + c] * scale;
        }
    }

    private static void SurroundPairTo(AudioSpeakerLayout bus, Span<float> gains, int k, ReadOnlySpan<float> stereo,
        AudioSpeaker left, AudioSpeaker right, AudioSpeaker otherLeft, AudioSpeaker otherRight)
    {
        if (bus.Has(left) || bus.Has(right))
            PairTo(bus, gains, k, stereo, left, right, 1f);
        else if (bus.Has(otherLeft) || bus.Has(otherRight))
            PairTo(bus, gains, k, stereo, otherLeft, otherRight, 1f);
        else
            PairTo(bus, gains, k, stereo, AudioSpeaker.FrontLeft, AudioSpeaker.FrontRight, MinusThreeDb);
    }

    // one named speaker, if the bus doesn't have it the nearest ones share it
    private static void MonoTo(AudioSpeakerLayout bus, Span<float> gains, int k, ReadOnlySpan<float> mono, AudioSpeaker speaker)
    {
        int at = bus.IndexOf(speaker);
        if (at >= 0)
        {
            AddMono(bus, gains, k, mono, at, 1f);
            return;
        }
        var fallback = speaker switch
        {
            AudioSpeaker.BackLeft => AudioSpeaker.SideLeft,
            AudioSpeaker.BackRight => AudioSpeaker.SideRight,
            AudioSpeaker.SideLeft => AudioSpeaker.BackLeft,
            AudioSpeaker.SideRight => AudioSpeaker.BackRight,
            _ => AudioSpeaker.None,
        };
        at = fallback == AudioSpeaker.None ? -1 : bus.IndexOf(fallback);
        if (at >= 0)
        {
            AddMono(bus, gains, k, mono, at, 1f);
            return;
        }
        bool left = speaker is AudioSpeaker.BackLeft or AudioSpeaker.SideLeft;
        bool right = speaker is AudioSpeaker.BackRight or AudioSpeaker.SideRight;
        if (!right)
            AddMono(bus, gains, k, mono, bus.IndexOf(AudioSpeaker.FrontLeft), MinusThreeDb);
        if (!left)
            AddMono(bus, gains, k, mono, bus.IndexOf(AudioSpeaker.FrontRight), MinusThreeDb);
    }

    private static void AddMono(AudioSpeakerLayout bus, Span<float> gains, int k, ReadOnlySpan<float> mono, int at, float scale)
    {
        if (at < 0)
            return;
        for (int c = 0; c < k; c++)
            gains[at * k + c] += mono[c] * scale;
    }

    private static void Put(AudioSpeakerLayout bus, Span<float> gains, int k, AudioSpeaker speaker, int c, float gain)
    {
        int at = bus.IndexOf(speaker);
        if (at >= 0)
            gains[at * k + c] += gain;
    }
}
