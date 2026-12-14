// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;

namespace Lumora.Audio.Pulse;

// every playing stream recorded on its own and summed back into one on a steady clock
// each lane prebuffers a bit before it plays so a burst from the servers shitty scheduler doesnt come out as a gap
// a lane that runs dry waits again, one that piles up from the sound card clock vs ours drops back to the prebuffer
// a paused stream sends nothing and adds nothing. one thread only -xlinka
internal sealed class LoopbackMixer
{
    private sealed class Lane
    {
        public readonly StereoSample[] Ring;
        public int Start;
        public int Count;
        public bool Playing;

        public Lane(int capacity) => Ring = new StereoSample[capacity];
    }

    private readonly Dictionary<uint, Lane> _lanes = new();
    private readonly int _capacity;

    public LoopbackMixer(int sampleRate)
    {
        SampleRate = sampleRate;
        Prebuffer = sampleRate * 60 / 1000;
        Slack = sampleRate * 120 / 1000;
        _capacity = sampleRate;
    }

    public int SampleRate { get; }

    // frames a lane holds before it plays, also how far past that it can run before the excess gets dropped
    public int Prebuffer { get; }

    public int Slack { get; }

    public int LaneCount => _lanes.Count;

    public bool Has(uint lane) => _lanes.ContainsKey(lane);

    public int Buffered(uint lane) => _lanes.TryGetValue(lane, out var found) ? found.Count : 0;

    public bool IsPlaying(uint lane) => _lanes.TryGetValue(lane, out var found) && found.Playing;

    public void Add(uint lane)
    {
        if (!_lanes.ContainsKey(lane))
            _lanes[lane] = new Lane(_capacity);
    }

    public void Remove(uint lane) => _lanes.Remove(lane);

    public void Clear() => _lanes.Clear();

    // unknown lane is ignored, its stream got dropped between the read and this write
    public void Write(uint lane, ReadOnlySpan<StereoSample> samples)
    {
        if (samples.IsEmpty || !_lanes.TryGetValue(lane, out var found))
            return;
        var ring = found.Ring;
        if (samples.Length >= ring.Length)
        {
            samples.Slice(samples.Length - ring.Length).CopyTo(ring);
            found.Start = 0;
            found.Count = ring.Length;
            return;
        }
        int overflow = found.Count + samples.Length - ring.Length;
        if (overflow > 0)
            Skip(found, overflow);
        int write = (found.Start + found.Count) % ring.Length;
        int first = Math.Min(samples.Length, ring.Length - write);
        samples.Slice(0, first).CopyTo(ring.AsSpan(write));
        if (first < samples.Length)
            samples.Slice(first).CopyTo(ring);
        found.Count += samples.Length;
    }

    public void Mix(Span<StereoSample> into)
    {
        into.Clear();
        int want = into.Length;
        foreach (var lane in _lanes.Values)
        {
            if (!lane.Playing)
            {
                if (lane.Count < Prebuffer)
                    continue;
                lane.Playing = true;
            }
            if (lane.Count > Prebuffer + Slack)
                Skip(lane, lane.Count - Prebuffer);

            int take = Math.Min(lane.Count, want);
            var ring = lane.Ring;
            int first = Math.Min(take, ring.Length - lane.Start);
            Add(into, ring.AsSpan(lane.Start, first));
            if (first < take)
                Add(into.Slice(first), ring.AsSpan(0, take - first));
            Skip(lane, take);
            if (take < want)
                lane.Playing = false;
        }
    }

    private static void Add(Span<StereoSample> into, ReadOnlySpan<StereoSample> from)
    {
        for (int i = 0; i < from.Length; i++)
            into[i] = new StereoSample(into[i].left + from[i].left, into[i].right + from[i].right);
    }

    private static void Skip(Lane lane, int frames)
    {
        frames = Math.Min(frames, lane.Count);
        lane.Start = (lane.Start + frames) % lane.Ring.Length;
        lane.Count -= frames;
        if (lane.Count == 0)
            lane.Start = 0;
    }
}
