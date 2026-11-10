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

// PUBLIC SURFACE OF THE MIXER
// audio thread calls IAudioDataSource.Read, IAudioDspFilter.Process, IAudioDeviceOutput.Write/FramesWritable,
// RenderStarted, pre-render tasks and nothing else. world-thread updates get staged and copied at the top of a render -xlinka
public sealed class AudioSimulator : IDisposable
{
    public const int DefaultSampleRate = 48000;
    public const int DefaultFrameSize = 512;

    private readonly object _structureLock = new object();
    private readonly List<AudioSpace> _spaces = new List<AudioSpace>();
    private readonly List<AudioSpace> _spaceAdds = new List<AudioSpace>();
    private readonly List<AudioSpace> _spaceRemoves = new List<AudioSpace>();
    private readonly ConcurrentQueue<Action> _preRenderTasks = new ConcurrentQueue<Action>();

    private Thread? _thread;
    private volatile bool _stopRequested;
    // false = no audio thread touching the live lists, so a world-thread call applies its own pending work
    // else it sits queued forever when headless or before Start
    private volatile bool _renderThreadLive;
    private volatile int _stagedFrameSize;
    private int _droppedFrames;
    private int _deviceUnderruns;
    private long _nonFiniteSamples;

    public AudioSimulator(int sampleRate = DefaultSampleRate, int frameSize = DefaultFrameSize)
    {
        if (sampleRate <= 0) throw new ArgumentOutOfRangeException(nameof(sampleRate));
        if (frameSize <= 0) throw new ArgumentOutOfRangeException(nameof(frameSize));
        SampleRate = sampleRate;
        FrameSize = frameSize;
        InvSampleRate = 1.0 / sampleRate;
        _stagedFrameSize = frameSize;
        PrimaryOutput = new AudioDeviceOutput(this);
        StreamOutput = new AudioDeviceOutput(this);
        MaxActiveOutputs = 64;
    }

    public int SampleRate { get; }
    public double InvSampleRate { get; }
    public int FrameSize { get; private set; }

    // voice limit, outputs past it are parked for the frame, lowest priority first
    public int MaxActiveOutputs { get; set; }

    public long AudioFrameIndex { get; private set; }
    public double DspTime { get; private set; }
    public bool IsRunning { get; private set; }
    public AudioDeviceOutput PrimaryOutput { get; }

    // stream mix on its own device, written beside the primary and paced by it
    // a slower stream device loses the end of a frame, a faster one runs short -xlinka
    public AudioDeviceOutput StreamOutput { get; }
    public AudioSimulatorStats Stats { get; private set; }

    // audio thread, top of every render, after pre-render tasks
    public event Action<AudioSimulator>? RenderStarted;

    public AudioSpace AddSpace(bool startActive)
    {
        AudioSpace space = new AudioSpace(this) { IsActive = startActive };
        lock (_structureLock)
        {
            _spaceAdds.Add(space);
            if (!_renderThreadLive) DrainSpacesLocked();
        }
        return space;
    }

    public void RemoveSpace(AudioSpace space)
    {
        if (space == null) return;
        lock (_structureLock)
        {
            _spaceRemoves.Add(space);
            if (!_renderThreadLive) DrainSpacesLocked();
        }
    }

    public void ActivateSpace(AudioSpace space)
    {
        if (space != null) space.IsActive = true;
    }

    public void DeactivateSpace(AudioSpace space)
    {
        if (space != null) space.IsActive = false;
    }

    // applies at the next render, buffers get reallocated on the audio thread
    public void SetFrameSize(int frameSize)
    {
        if (frameSize <= 0) throw new ArgumentOutOfRangeException(nameof(frameSize));
        _stagedFrameSize = frameSize;
        if (!_renderThreadLive && frameSize != FrameSize) ApplyFrameSize(frameSize);
    }

    // runs once on the audio thread before the next render, for anything that cant be touched from two threads like a
    // buffer swap or stream reset
    public void SchedulePreRenderTask(Action task)
    {
        if (task == null) throw new ArgumentNullException(nameof(task));
        _preRenderTasks.Enqueue(task);
    }

    public void Start()
    {
        lock (_structureLock)
        {
            if (IsRunning) return;
            _stopRequested = false;
            IsRunning = true;
            _renderThreadLive = true;
            _thread = new Thread(PumpLoop)
            {
                Name = "Lumora Audio",
                IsBackground = true,
                Priority = ThreadPriority.AboveNormal,
            };
            _thread.Start();
        }
    }

    public void Stop()
    {
        Thread? thread;
        lock (_structureLock)
        {
            if (!IsRunning) return;
            IsRunning = false;
            _stopRequested = true;
            thread = _thread;
            _thread = null;
        }

        if (thread != null) thread.Join(1000);
        _renderThreadLive = false;

        // drain what got queued while the thread was exiting, or a world shut down mid-frame leaves voices registered
        // on a dead simulator
        lock (_structureLock) { DrainSpacesLocked(); }
        for (int i = 0; i < _spaces.Count; i++) _spaces[i].ApplyPending();
    }

    public void Dispose()
    {
        Stop();
        PrimaryOutput.Device = null;
        StreamOutput.Device = null;
        lock (_structureLock)
        {
            _spaceAdds.Clear();
            _spaceRemoves.Clear();
            _spaces.Clear();
        }
        RenderStarted = null;
    }

    private void PumpLoop()
    {
        while (!_stopRequested)
        {
            IAudioDeviceOutput? device = PrimaryOutput.Device;
            if (device == null)
            {
                long started = Stopwatch.GetTimestamp();
                RenderFrame(null);
                double budget = FrameSize * InvSampleRate;
                double spent = (Stopwatch.GetTimestamp() - started) / (double)Stopwatch.Frequency;
                int sleep = (int)((budget - spent) * 1000.0);
                if (sleep > 0) Thread.Sleep(sleep);
                else Thread.Yield();
                continue;
            }

            int writable;
            try { writable = device.FramesWritable; }
            catch { writable = 0; }

            if (writable >= FrameSize)
            {
                RenderFrame(device);
            }
            else
            {
                Thread.Sleep(1);
            }
        }
    }

    private void RenderFrame(IAudioDeviceOutput? device)
    {
        long started = Stopwatch.GetTimestamp();

        while (_preRenderTasks.TryDequeue(out Action? task))
        {
            try { task(); }
            catch { }
        }

        int staged = _stagedFrameSize;
        if (staged != FrameSize) ApplyFrameSize(staged);

        lock (_structureLock) { DrainSpacesLocked(); }

        try { RenderStarted?.Invoke(this); }
        catch { }

        int frame = FrameSize;
        StereoSample[] mix = PrimaryOutput.Mix;
        Array.Clear(mix, 0, frame);
        StereoSample[] streamMix = StreamOutput.Mix;
        Array.Clear(streamMix, 0, frame);
        PrimaryOutput.BeginRender(device, frame);

        int active = 0;
        int culled = 0;
        int listeners = 0;
        for (int i = 0; i < _spaces.Count; i++)
        {
            AudioSpace space = _spaces[i];
            space.ApplyPending();
            if (!space.IsActive) continue;
            space.Render(frame, ref active, ref culled, ref listeners);
        }

        float devicePeak = 0f;
        if (device != null && PrimaryOutput.IsSurround)
        {
            devicePeak = PrimaryOutput.FinishSurround(device, frame, ref _nonFiniteSamples);
        }
        else if (device != null)
        {
            _nonFiniteSamples += SampleBuffers.Sanitize(mix.AsSpan(0, frame));
            PrimaryOutput.Finish(mix.AsSpan(0, frame));
            for (int i = 0; i < frame; i++)
            {
                float a = mix[i].AbsoluteAmplitude;
                if (a > devicePeak) devicePeak = a;
            }
            try { device.Write(new ReadOnlySpan<StereoSample>(mix, 0, frame)); }
            catch { }
        }

        IAudioDeviceOutput? stream = StreamOutput.Device;
        if (stream != null)
        {
            int room;
            try { room = stream.FramesWritable; }
            catch { room = 0; }
            if (room > 0)
            {
                int count = room < frame ? room : frame;
                _nonFiniteSamples += SampleBuffers.Sanitize(streamMix.AsSpan(0, count));
                StreamOutput.Finish(streamMix.AsSpan(0, count));
                try { stream.Write(new ReadOnlySpan<StereoSample>(streamMix, 0, count)); }
                catch { }
            }
        }

        AudioFrameIndex++;
        DspTime += frame * InvSampleRate;

        if (device != null)
        {
            try { _deviceUnderruns = device.Underruns; }
            catch { }
        }

        double elapsedMs = (Stopwatch.GetTimestamp() - started) * 1000.0 / Stopwatch.Frequency;
        if (elapsedMs > frame * 1000.0 * InvSampleRate) _droppedFrames++;

        Stats = new AudioSimulatorStats
        {
            RenderedFrames = AudioFrameIndex,
            DroppedFrames = _droppedFrames,
            ActiveOutputs = active,
            CulledOutputs = culled,
            ActiveListeners = listeners,
            LastRenderMilliseconds = elapsedMs,
            DeviceUnderruns = _deviceUnderruns,
            LastDevicePeak = devicePeak,
            NonFiniteSamples = _nonFiniteSamples,
        };
    }

    private void ApplyFrameSize(int frameSize)
    {
        FrameSize = frameSize;
        PrimaryOutput.EnsureBuffer(frameSize);
        StreamOutput.EnsureBuffer(frameSize);
        for (int i = 0; i < _spaces.Count; i++) _spaces[i].EnsureBuffers(frameSize);
    }

    private void DrainSpacesLocked()
    {
        for (int i = 0; i < _spaceAdds.Count; i++)
        {
            AudioSpace space = _spaceAdds[i];
            if (!_spaces.Contains(space)) _spaces.Add(space);
        }
        _spaceAdds.Clear();

        for (int i = 0; i < _spaceRemoves.Count; i++) _spaces.Remove(_spaceRemoves[i]);
        _spaceRemoves.Clear();
    }

    internal bool RenderThreadLive => _renderThreadLive;
}
