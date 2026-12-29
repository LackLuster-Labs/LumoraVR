// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Threading;
using Lumora.Core.Math;

namespace Lumora.Audio;

// null Device renders into nothing when headless but still advances time so clip positions stay valid
public sealed class AudioDeviceOutput
{
    internal AudioDeviceOutput(AudioSimulator simulator)
    {
        Simulator = simulator;
        Mix = new StereoSample[System.Math.Max(1, simulator.FrameSize)];
        _limiter = new LimiterFilter(simulator.SampleRate, new LimiterSettings { Ceiling = -1f, Release = 80f, InputGain = 0f });
    }

    public AudioSimulator Simulator { get; }

    // master gain, applied last before the limiter
    public float Volume { get; set; } = 1f;

    // summed mix gets pulled under -1 dBFS, not clipped, so a voice pushed past full scale doesn't crunch
    // audio thread only -xlinka
    private readonly LimiterFilter _limiter;

    // seconds from mixer read to ear = limiter lookahead + device queue + platform latency, 0 with no device
    public double LatencySeconds
    {
        get
        {
            IAudioDeviceOutput? device = Device;
            if (device == null) return 0.0;
            double latency;
            try { latency = device.LatencySeconds; }
            catch { latency = 0.0; }
            if (!double.IsFinite(latency) || latency < 0.0) latency = 0.0;
            return latency + (double)_limiter.LatencySamples / Simulator.SampleRate;
        }
    }

    // Local stereo listening preferences. Leave the separate stream mix untouched.
    public bool MonoAudio { get; set; }
    public float Balance { get; set; }

    internal static void ApplyListeningPreferences(Span<StereoSample> buffer, bool mono, float balance)
    {
        if (!mono && balance == 0f) return;
        float left = System.Math.Clamp(1f - balance, 0f, 1f);
        float right = System.Math.Clamp(1f + balance, 0f, 1f);
        for (int i = 0; i < buffer.Length; i++)
        {
            var sample = buffer[i];
            if (mono) sample = new StereoSample((sample.left + sample.right) * 0.5f);
            buffer[i] = new StereoSample(sample.left * left, sample.right * right);
        }
    }

    internal void Finish(Span<StereoSample> buffer)
    {
        ApplyListeningPreferences(buffer, MonoAudio, Balance);
        Spatializer.ApplyVolume(buffer, Volume);
        _limiter.Process(buffer, Simulator.SampleRate);
        Spatializer.ClampFullScale(buffer);
    }

    // SPEAKERS
    // read from the device at the top of every render so a device swap lands between renders
    // a stereo device never touches anything below, its mix is Mix -xlinka

    private volatile AudioSpeakerLayout _layout = AudioSpeakerLayout.Stereo;
    private bool _surround;
    internal float[] SurroundMix = Array.Empty<float>();

    // what the last render mixed for. any thread
    public AudioSpeakerLayout Layout => _layout;

    internal bool IsSurround => _surround;

    internal void BeginRender(IAudioDeviceOutput? device, int frame)
    {
        AudioSpeakerLayout layout = AudioSpeakerLayout.Stereo;
        if (device != null)
        {
            try { layout = device.Layout ?? AudioSpeakerLayout.Stereo; }
            catch { layout = AudioSpeakerLayout.Stereo; }
        }
        if (!ReferenceEquals(layout, _layout))
        {
            _layout = layout;
            // the limiter's lookahead holds samples of the old shape
            _limiter.Reset();
        }
        _surround = layout.IsSurround;
        if (!_surround)
            return;
        int size = frame * layout.ChannelCount;
        if (SurroundMix.Length < size)
            SurroundMix = new float[size];
        Array.Clear(SurroundMix, 0, size);
    }

    internal float FinishSurround(IAudioDeviceOutput device, int frame, ref long nonFinite)
    {
        int channels = _layout.ChannelCount;
        Span<float> mix = SurroundMix.AsSpan(0, frame * channels);
        nonFinite += SampleBuffers.Sanitize(mix);
        float volume = Volume;
        if (!float.IsFinite(volume))
            volume = 0f;
        for (int i = 0; i < mix.Length; i++)
            mix[i] *= volume;
        _limiter.ProcessChannels(mix, channels, Simulator.SampleRate);
        float peak = 0f;
        for (int i = 0; i < mix.Length; i++)
        {
            float s = mix[i];
            s = s > 1f ? 1f : s < -1f ? -1f : float.IsNaN(s) ? 0f : s;
            mix[i] = s;
            float a = MathF.Abs(s);
            if (a > peak) peak = a;
        }
        try { device.WriteChannels(mix); }
        catch { }
        return peak;
    }

    // swap Stops the old device and Starts the new one on the caller's thread, audio thread picks it up next render
    public IAudioDeviceOutput? Device
    {
        get => Volatile.Read(ref _device);
        set
        {
            lock (_deviceLock)
            {
                IAudioDeviceOutput? previous = _device;
                if (ReferenceEquals(previous, value)) return;
                if (previous != null)
                {
                    try { previous.Stop(); }
                    catch { }
                }
                if (value != null)
                {
                    try { value.Start(); }
                    catch { }
                }
                // published last so the audio thread never writes to an unstarted device
                Volatile.Write(ref _device, value);
            }
        }
    }

    private IAudioDeviceOutput? _device;
    private readonly object _deviceLock = new object();

    internal StereoSample[] Mix;

    internal void EnsureBuffer(int frameSize)
    {
        if (Mix.Length != frameSize) Mix = new StereoSample[System.Math.Max(1, frameSize)];
    }
}
