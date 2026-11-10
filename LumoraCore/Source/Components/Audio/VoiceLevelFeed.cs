// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using Lumora.Audio;
using Lumora.Core.Networking.Streams;
using AudioInput = Lumora.Core.Audio.AudioInput;

namespace Lumora.Core.Components.Audio;

// voice level read where lip sync reads it. mic after its high pass on the speakers machine, only while the voice is
// sending, decoded stream everywhere else, counted once played
// both are pre volume and distance, neither takes samples from playback -xlinka
internal sealed class VoiceLevelFeed : IDisposable
{
    private const int MaxPending = 64;

    private readonly object _lock = new();
    private readonly Queue<Chunk> _decoded = new();
    private AudioInput? _input;
    private AudioStream? _stream;
    private bool _change;
    private float _lastSample;
    private double _sum;
    private int _count;

    private readonly record struct Chunk(long End, double Sum, int Count);

    // picks the feed this voice needs on this machine, false when there's nothing to read right now
    public bool Follow(UserAudioStream voice, World world, bool change)
    {
        _change = change;
        var user = voice.TargetUser;
        if (user != null && ReferenceEquals(user, world.LocalUser))
        {
            Unlisten();
            if (!AudioInput.IsVoiceSending(user, world))
            {
                Untap();
                return false;
            }
            Tap(voice.CaptureInput);
            return _input != null;
        }
        Untap();
        var stream = voice.Stream.Target;
        Listen(stream is { IsDestroyed: false } ? stream : null);
        return _stream != null;
    }

    // mean since the last take, a streams only once its played, false when nothing new came
    public bool Take(out float mean)
    {
        lock (_lock)
        {
            if (_stream != null)
            {
                long played = _stream.PlaybackIndex;
                while (_decoded.Count > 0 && _decoded.Peek().End <= played)
                {
                    var chunk = _decoded.Dequeue();
                    _sum += chunk.Sum;
                    _count += chunk.Count;
                }
            }
            if (_count == 0)
            {
                mean = 0f;
                return false;
            }
            mean = (float)(_sum / _count);
            _sum = 0;
            _count = 0;
            return true;
        }
    }

    public void Dispose()
    {
        Untap();
        Unlisten();
    }

    private void Tap(AudioInput? input)
    {
        if (ReferenceEquals(input, _input))
            return;
        Untap();
        if (input == null)
            return;
        lock (_lock)
        {
            _input = input;
            _sum = 0;
            _count = 0;
        }
        input.HighPassedSamples += OnCaptured;
    }

    private void Untap()
    {
        var input = _input;
        if (input == null)
            return;
        input.HighPassedSamples -= OnCaptured;
        lock (_lock)
            _input = null;
    }

    private void Listen(AudioStream? stream)
    {
        if (ReferenceEquals(stream, _stream))
            return;
        Unlisten();
        if (stream == null)
            return;
        lock (_lock)
        {
            _stream = stream;
            _decoded.Clear();
            _sum = 0;
            _count = 0;
        }
        stream.SamplesDecoded += OnDecoded;
    }

    private void Unlisten()
    {
        var stream = _stream;
        if (stream == null)
            return;
        stream.SamplesDecoded -= OnDecoded;
        lock (_lock)
        {
            _stream = null;
            _decoded.Clear();
        }
    }

    // VOICE CHAIN THREAD. buffer is the chain's scratch, read here, never kept
    private void OnCaptured(AudioInput input, StereoSample[] buffer, int count)
    {
        if (buffer == null || count <= 0)
            return;
        lock (_lock)
        {
            if (!ReferenceEquals(input, _input))
                return;
            var (sum, n) = Measure(buffer.AsSpan(0, System.Math.Min(count, buffer.Length)));
            _sum += sum;
            _count += n;
        }
    }

    // SYNC THREAD, per decoded packet. a ring that jumped back leaves chunks never played, the cap drops them
    private void OnDecoded(AudioStream stream, ReadOnlySpan<StereoSample> samples, long firstIndex)
    {
        lock (_lock)
        {
            if (!ReferenceEquals(stream, _stream) || samples.IsEmpty)
                return;
            var (sum, n) = Measure(samples);
            if (_decoded.Count >= MaxPending)
                _decoded.Dequeue();
            _decoded.Enqueue(new Chunk(firstIndex + samples.Length, sum, n));
        }
    }

    private (double Sum, int Count) Measure(ReadOnlySpan<StereoSample> samples)
    {
        double sum = 0.0;
        foreach (var sample in samples)
        {
            float mono = (sample.left + sample.right) * 0.5f;
            sum += _change ? MathF.Abs(mono - _lastSample) : MathF.Abs(mono);
            _lastSample = mono;
        }
        return (sum, samples.Length);
    }
}
