// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Threading;

namespace Lumora.Audio;

// weight goes on the way in, (1 - w) * dry + nested(w * dry) so a falling weight lets a reverb tail ring out
// Weight and Nested are lock free from the world thread, weight is packed with a version in one 64-bit word and
// IsIdle only holds for the version the audio thread last saw asleep -xlinka
public sealed class BlendFilter : IAudioDspFilter, IAudioTailFilter
{
    private const int ScratchFrames = 256;
    private const double GlideSeconds = 0.02;
    private const float SnapDistance = 1e-5f;
    private const float SilenceFloor = 1e-6f;

    // grace after a nested filters output goes quiet, for one with no tail report
    private const double QuietSeconds = 0.25;

    private readonly StereoSample[] _scratch = new StereoSample[ScratchFrames];
    private readonly float[] _weights = new float[ScratchFrames];

    private IAudioDspFilter? _nested;
    private long _target;
    private int _idleVersion;
    private volatile bool _enabled = true;
    private volatile bool _resetRequested;

    private IAudioDspFilter? _running;
    private float _weight;
    private bool _asleep = true;
    private int _quietSamples;
    private int _sampleRate;
    private float _coefficient;

    public BlendFilter(IAudioDspFilter? nested = null)
    {
        _nested = ReferenceEquals(nested, this) ? null : nested;
    }

    public bool Enabled
    {
        get => _enabled;
        set => _enabled = value;
    }

    // single writer, the world thread
    public float Weight
    {
        get => Unpack(Interlocked.Read(ref _target), out _);
        set
        {
            float weight = float.IsNaN(value) ? 0f : Math.Clamp(value, 0f, 1f);
            if (weight == 0f)
                weight = 0f;
            long current = Interlocked.Read(ref _target);
            float old = Unpack(current, out int version);
            if (BitConverter.SingleToInt32Bits(old) == BitConverter.SingleToInt32Bits(weight))
                return;
            Interlocked.Exchange(ref _target, Pack(unchecked(version + 1), weight));
        }
    }

    public IAudioDspFilter? Nested
    {
        get => Volatile.Read(ref _nested);
        set => Volatile.Write(ref _nested, ReferenceEquals(value, this) ? null : value);
    }

    // world-thread view, true = safe to drop from a chain without cutting anything off
    public bool IsIdle
    {
        get
        {
            long target = Interlocked.Read(ref _target);
            Unpack(target, out int version);
            return Volatile.Read(ref _idleVersion) == version;
        }
    }

    // audio thread view, for a blend nested in another one
    public bool HasTail => !_asleep;

    public void Reset() => _resetRequested = true;

    public void Process(Span<StereoSample> buffer, int sampleRate)
    {
        if (buffer.IsEmpty)
            return;
        if (sampleRate != _sampleRate && sampleRate > 0)
        {
            _sampleRate = sampleRate;
            _coefficient = (float)(1.0 - Math.Exp(-1.0 / (GlideSeconds * sampleRate)));
        }

        float target = Unpack(Interlocked.Read(ref _target), out int version);
        var nested = Volatile.Read(ref _nested);

        if (_resetRequested)
        {
            _resetRequested = false;
            _weight = target;
            _asleep = target == 0f;
            _quietSamples = 0;
            nested?.Reset();
        }
        if (!ReferenceEquals(nested, _running))
        {
            // it may have run in another chain before, start it from silence
            _running = nested;
            nested?.Reset();
            _quietSamples = 0;
        }

        if (_asleep && target == 0f && _weight == 0f)
        {
            Volatile.Write(ref _idleVersion, version);
            return;
        }
        _asleep = false;

        bool active = nested != null && IsEnabled(nested);
        float weight = _weight;
        float k = _coefficient;

        if (!active)
        {
            weight = Glide(weight, target, k, buffer.Length);
        }
        else
        {
            float nestedPeak = 0f;
            for (int offset = 0; offset < buffer.Length; offset += ScratchFrames)
            {
                int count = Math.Min(ScratchFrames, buffer.Length - offset);
                Span<StereoSample> dry = buffer.Slice(offset, count);
                Span<StereoSample> sent = _scratch.AsSpan(0, count);
                for (int i = 0; i < count; i++)
                {
                    if (weight != target)
                        weight = Approach(weight, target, k);
                    _weights[i] = weight;
                    sent[i] = dry[i].Multiply(weight);
                }

                nested!.Process(sent, sampleRate);

                for (int i = 0; i < count; i++)
                {
                    float keep = 1f - _weights[i];
                    StereoSample x = dry[i];
                    StereoSample n = sent[i];
                    dry[i] = new StereoSample(x.left * keep + n.left, x.right * keep + n.right);
                    float amplitude = n.AbsoluteAmplitude;
                    if (amplitude > nestedPeak)
                        nestedPeak = amplitude;
                }
            }
            _quietSamples = nestedPeak > SilenceFloor ? 0 : Math.Min(int.MaxValue / 2, _quietSamples + buffer.Length);
        }
        _weight = weight;

        if (target == 0f && weight == 0f && !(active && Sounding(nested!)))
        {
            _asleep = true;
            _quietSamples = 0;
            nested?.Reset();
            Volatile.Write(ref _idleVersion, version);
        }
    }

    private bool Sounding(IAudioDspFilter nested)
    {
        if (nested is IAudioTailFilter tail)
            return tail.HasTail;
        return _quietSamples < QuietSeconds * _sampleRate;
    }

    private static float Glide(float weight, float target, float k, int samples)
    {
        for (int i = 0; i < samples && weight != target; i++)
            weight = Approach(weight, target, k);
        return weight;
    }

    // snaps to target, near it a one-pole glide stops moving in float long before the gap closes because floats are
    // shit, so a step that changes nothing takes the target
    // keeps weight 1 exactly nested and weight 0 exactly dry
    private static float Approach(float value, float target, float k)
    {
        float next = value + (target - value) * k;
        return next == value || MathF.Abs(target - next) < SnapDistance ? target : next;
    }

    private static bool IsEnabled(IAudioDspFilter filter)
    {
        try
        {
            return filter.Enabled;
        }
        catch
        {
            return false;
        }
    }

    private static long Pack(int version, float weight)
        => ((long)version << 32) | (uint)BitConverter.SingleToInt32Bits(weight);

    private static float Unpack(long packed, out int version)
    {
        version = (int)(packed >> 32);
        return BitConverter.Int32BitsToSingle(unchecked((int)packed));
    }
}
