// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Threading;
using Lumora.Audio;
using Lumora.Core.Audio;
using Lumora.Core.Components.Audio;

namespace Lumora.Core.Components.UI;

// a short chime per kind of corner notice, made from a few sine partials so no sound file ships. this machine only,
// through a UI output so master and UI volume set how loud it is -xlinka
[ComponentCategory("Hidden")]
public sealed class NoticeChime : Component, IWorldAudioFeed
{
    public enum Kind { Message, Invite, Join, Leave, Online, Mute, Unmute }

    private sealed class Take
    {
        public readonly float[] Samples;
        public Take(float[] samples) => Samples = samples;
    }

    private static readonly object MadeLock = new();
    private static readonly float[]?[] Made = new float[]?[Enum.GetValues<Kind>().Length];
    private static int _madeRate;

    // set by the world, cleared by the mixer once it has read the last sample -xlinka
    private Take? _take;
    private Take? _reading;
    private int _cursor;

    public int ChannelCount => 1;
    public bool IsActive => Volatile.Read(ref _take) != null;

    public static NoticeChime Make(Slot under)
    {
        var slot = under.AddLocalSlot("Notice Chime");
        slot.Persistent.Value = false;
        var chime = slot.AttachComponent<NoticeChime>();
        var output = slot.AttachComponent<AudioOutput>();
        output.Source.Target = chime;
        output.Global.Value = true;
        output.SpatialBlend.Value = 0f;
        output.Spatialize.Value = false;
        output.SetupAsUI();
        return chime;
    }

    public void Play(Kind kind)
    {
        int rate = Engine.Current?.AudioSystem?.Simulator.SampleRate ?? AudioSimulator.DefaultSampleRate;
        Volatile.Write(ref _take, new Take(Samples(kind, rate)));
    }

    public void Read(Span<StereoSample> buffer, AudioSimulator simulator)
    {
        var take = Volatile.Read(ref _take);
        if (take == null)
        {
            buffer.Clear();
            return;
        }
        if (!ReferenceEquals(take, _reading))
        {
            _reading = take;
            _cursor = 0;
        }
        var samples = take.Samples;
        int count = System.Math.Min(buffer.Length, samples.Length - _cursor);
        for (int i = 0; i < count; i++)
        {
            float sample = samples[_cursor + i];
            buffer[i] = new StereoSample(sample, sample);
        }
        if (count < buffer.Length)
            buffer[count..].Clear();
        _cursor += count;
        if (_cursor >= samples.Length)
            Interlocked.CompareExchange(ref _take, null, take);
    }

    public override void OnDestroy()
    {
        Volatile.Write(ref _take, null);
        base.OnDestroy();
    }

    internal static float[] Samples(Kind kind, int rate)
    {
        lock (MadeLock)
        {
            if (_madeRate != rate)
            {
                Array.Clear(Made);
                _madeRate = rate;
            }
            return Made[(int)kind] ??= Compose(kind, rate);
        }
    }

    // soft mallet notes, quick rise and a short ring. join climbs, leave falls, an invite is three notes so it stands
    // out from a plain message -xlinka
    private static float[] Compose(Kind kind, int rate)
    {
        (float at, float hz)[] notes;
        float ring, peak;
        switch (kind)
        {
            case Kind.Message:
                notes = new[] { (0f, 880f), (0.075f, 1318.5f) };
                ring = 0.09f;
                peak = 0.22f;
                break;
            case Kind.Invite:
                notes = new[] { (0f, 784f), (0.09f, 987.8f), (0.18f, 1174.7f) };
                ring = 0.12f;
                peak = 0.22f;
                break;
            case Kind.Join:
                notes = new[] { (0f, 659.3f), (0.07f, 880f) };
                ring = 0.08f;
                peak = 0.15f;
                break;
            case Kind.Leave:
                notes = new[] { (0f, 880f), (0.07f, 659.3f) };
                ring = 0.08f;
                peak = 0.13f;
                break;
            // the mute key, lower and shorter than the join pair and a fifth apart so neither passes for someone
            // coming or going. muting drops, unmuting lifts -xlinka
            case Kind.Mute:
                notes = new[] { (0f, 523.3f), (0.06f, 349.2f) };
                ring = 0.05f;
                peak = 0.2f;
                break;
            case Kind.Unmute:
                notes = new[] { (0f, 349.2f), (0.06f, 523.3f) };
                ring = 0.05f;
                peak = 0.2f;
                break;
            default:
                notes = new[] { (0f, 1046.5f), (0.06f, 1568f) };
                ring = 0.16f;
                peak = 0.2f;
                break;
        }

        // each note rings about seven times its decay, then a little silence so the mixers last block isnt cut -xlinka
        float last = notes[^1].at;
        int length = (int)((last + ring * 7f + 0.05f) * rate);
        var samples = new float[length];
        const float attack = 0.004f;
        foreach (var (at, hz) in notes)
        {
            int start = (int)(at * rate);
            int end = System.Math.Min(length, start + (int)(ring * 7f * rate));
            double step = 2.0 * System.Math.PI * hz / rate;
            for (int i = start; i < end; i++)
            {
                float t = (i - start) / (float)rate;
                float envelope = MathF.Min(1f, t / attack) * MathF.Exp(-t / ring);
                double phase = step * (i - start);
                float tone = (float)(System.Math.Sin(phase) + 0.25 * System.Math.Sin(phase * 2.0) + 0.06 * System.Math.Sin(phase * 3.0));
                samples[i] += tone * envelope;
            }
        }

        float loudest = 0f;
        foreach (float sample in samples)
            loudest = MathF.Max(loudest, MathF.Abs(sample));
        float scale = loudest > 0f ? peak / loudest : 0f;
        int fade = System.Math.Min(length, (int)(0.01f * rate));
        int silent = (int)(0.05f * rate);
        for (int i = 0; i < length; i++)
        {
            float tail = length - silent - i;
            float edge = tail <= 0 ? 0f : MathF.Min(1f, tail / fade);
            samples[i] *= scale * edge;
        }
        return samples;
    }
}
