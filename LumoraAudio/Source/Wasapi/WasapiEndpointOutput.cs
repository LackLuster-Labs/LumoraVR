// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using System.Threading;

namespace Lumora.Audio.Wasapi;

// Start/Stop on main thread, Write on audio thread, stream behind one lock
// client opened and closed on an MTA because COM objects stay in the creating apartment and audio cant call an STA
// main, fucking COM
// past stereo WriteChannels takes the speaker layouts order. with a fill target only that much stays queued like the
// main output needs, not the whole device buffer -xlinka
public sealed class WasapiEndpointOutput : IAudioDeviceOutput, IDisposable
{
    private const int MixRate = 48000;

    // 100 ns units, 100 ms. an audio thread hitch costs latency not a gap, and audio stays close to the picture
    private const long BufferDuration = 1_000_000;

    // FILL TARGET, frames at MixRate. raised on a dry device, lowered again after a quiet while
    private const int TargetCeiling = 4096;
    private const int TargetFloor = 1024;
    private const int TargetRaise = 512;
    private const int TargetLower = 256;
    private const long LowerAfterMs = 20_000;
    // the mixer not writing for longer than the ceiling could ever cover is the whole process stopped, a collection
    // or the machine paging. no fill target rides that out, raising for it left every sound 50 ms later for three
    // minutes -xlinka
    private const long FrozenMs = TargetCeiling * 1000L / MixRate;

    private readonly object _control = new();
    private readonly object _gate = new();
    private readonly AudioSpeakerLayout _layout;
    private IAudioClient? _client;
    private IAudioRenderClient? _render;
    private uint _bufferFrames;
    private bool _failed;
    private volatile bool _playing;
    private double _latency = BufferDuration / 10_000_000.0;
    private double _period;
    private int _target;
    private bool _wrote;
    private int _underruns;
    private long _lastDryAt;
    private long _lastWriteAt;

    public string Name { get; }
    public string EndpointId { get; }
    public int SampleRate => MixRate;
    public bool IsPlaying => _playing;
    public double LatencySeconds => Volatile.Read(ref _latency);
    public AudioSpeakerLayout Layout => _layout;
    public int Underruns => Volatile.Read(ref _underruns);

    // playback failed since the last Start, the device went away
    public bool HasFailed
    {
        get
        {
            lock (_gate)
                return _failed;
        }
    }

    public WasapiEndpointOutput(string endpointId, string? name = null, AudioSpeakerLayout? layout = null, int fillTarget = 0)
    {
        EndpointId = endpointId;
        Name = string.IsNullOrEmpty(name) ? endpointId : name;
        _layout = layout is { IsSurround: true } ? layout : AudioSpeakerLayout.Stereo;
        _target = fillTarget;
        _lastDryAt = Environment.TickCount64;
    }

    public int FramesWritable
    {
        get
        {
            lock (_gate)
                return WritableLocked();
        }
    }

    // never writes past the device's free space and never waits, overflow is dropped
    // the calling thread is also the one feeding the headset
    public unsafe void Write(ReadOnlySpan<StereoSample> frames)
    {
        if (frames.IsEmpty)
            return;
        lock (_gate)
        {
            int count = Math.Min(frames.Length, WritableLocked());
            if (count <= 0 || _render == null)
                return;
            int result = _render.GetBuffer((uint)count, out IntPtr data);
            if (result < 0)
            {
                FailLocked(result);
                return;
            }
            // opened as float stereo, same layout as StereoSample[]
            frames.Slice(0, count).CopyTo(new Span<StereoSample>((void*)data, count));
            result = _render.ReleaseBuffer((uint)count, 0);
            if (result < 0)
                FailLocked(result);
            _wrote = true;
            _lastWriteAt = Environment.TickCount64;
        }
    }

    // interleaved in Layout's channel order, which is the order the stream was opened in
    public unsafe void WriteChannels(ReadOnlySpan<float> interleaved)
    {
        int channels = _layout.ChannelCount;
        if (interleaved.IsEmpty || !_layout.IsSurround)
            return;
        lock (_gate)
        {
            int count = Math.Min(interleaved.Length / channels, WritableLocked());
            if (count <= 0 || _render == null)
                return;
            int result = _render.GetBuffer((uint)count, out IntPtr data);
            if (result < 0)
            {
                FailLocked(result);
                return;
            }
            interleaved.Slice(0, count * channels).CopyTo(new Span<float>((void*)data, count * channels));
            result = _render.ReleaseBuffer((uint)count, 0);
            if (result < 0)
                FailLocked(result);
            _wrote = true;
            _lastWriteAt = Environment.TickCount64;
        }
    }

    // opens on first call and again after a failure, so a device that came back gets picked up by calling Start again
    public void Start()
    {
        if (!OperatingSystem.IsWindows())
            return;
        lock (_control)
        {
            if (_playing)
                return;
            Close();
            WasapiEndpoints.OnMtaThread(Open);
        }
    }

    public void Stop()
    {
        if (!OperatingSystem.IsWindows())
            return;
        lock (_control)
            Close();
    }

    public void Dispose() => Stop();

    private int WritableLocked()
    {
        if (_client == null || _failed)
            return 0;
        int result = _client.GetCurrentPadding(out uint padding);
        if (result < 0)
        {
            FailLocked(result);
            return 0;
        }
        int room = padding >= _bufferFrames ? 0 : (int)(_bufferFrames - padding);
        if (_target <= 0)
            return room;

        long now = Environment.TickCount64;
        if (padding == 0 && _wrote)
        {
            // device ran dry since the last check, it played silence
            Interlocked.Increment(ref _underruns);
            if (now - _lastWriteAt <= FrozenMs)
            {
                _target = Math.Min(TargetCeiling, _target + TargetRaise);
                _lastDryAt = now;
            }
            _wrote = false;
        }
        else if (now - _lastDryAt >= LowerAfterMs && _target > TargetFloor)
        {
            _target = Math.Max(TargetFloor, _target - TargetLower);
            _lastDryAt = now;
        }
        Volatile.Write(ref _latency, (double)padding / MixRate + _period);
        return Math.Max(0, Math.Min(room, _target - (int)padding));
    }

    // reported once per failure. dead client stays for Stop or next Start, teardown never on the audio thread
    private void FailLocked(int result)
    {
        if (_failed)
            return;
        _failed = true;
        _playing = false;
        WasapiEndpoints.Report(result == WasapiConstants.DeviceInvalidated
            ? $"{Name}: the device went away (0x{result:X8})"
            : $"{Name}: playback stopped (0x{result:X8})");
    }

    [SupportedOSPlatform("windows")]
    private void Open()
    {
        IAudioClient? client = null;
        IAudioRenderClient? render = null;
        IntPtr format = _layout.IsSurround
            ? WasapiEndpoints.AllocateFloatLayout(MixRate, _layout)
            : WasapiEndpoints.AllocateFloatStereo(MixRate);
        try
        {
            client = WasapiEndpoints.ActivateEndpoint(EndpointId);
            if (client == null)
                return;
            // mixer rate whatever the device runs at, the audio engine resamples on its side
            client.Initialize(WasapiConstants.ShareModeShared,
                WasapiConstants.StreamFlagsAutoConvertPcm | WasapiConstants.StreamFlagsSrcDefaultQuality,
                BufferDuration, 0, format, IntPtr.Zero);
            client.GetBufferSize(out uint bufferFrames);
            client.GetStreamLatency(out long streamLatency);
            // shared streams report 0 here on every device tried, cheers Windows, but the engine still holds each
            // buffer one period so fall back to the device period
            if (streamLatency <= 0)
                client.GetDevicePeriod(out streamLatency, out _);
            var iid = WasapiConstants.IidAudioRenderClient;
            client.GetService(ref iid, out object service);
            render = (IAudioRenderClient)service;
            client.Start();

            lock (_gate)
            {
                _client = client;
                _render = render;
                _bufferFrames = bufferFrames;
                _failed = false;
                _playing = true;
                _wrote = false;
                _period = streamLatency / 10_000_000.0;
            }
            Volatile.Write(ref _latency, (double)(_target > 0 ? 0 : bufferFrames) / MixRate + streamLatency / 10_000_000.0);
            client = null;
            render = null;
        }
        catch (Exception ex)
        {
            WasapiEndpoints.Report($"{Name}: could not open for playback: {ex.Message}");
        }
        finally
        {
            WasapiEndpoints.Release(render);
            WasapiEndpoints.Release(client);
            Marshal.FreeHGlobal(format);
        }
    }

    [SupportedOSPlatform("windows")]
    private void Close()
    {
        IAudioClient? client;
        IAudioRenderClient? render;
        lock (_gate)
        {
            client = _client;
            render = _render;
            _client = null;
            _render = null;
            _bufferFrames = 0;
            _failed = false;
            _playing = false;
        }
        if (client != null)
            WasapiEndpoints.OnMtaThread(() => Shut(client, render));
    }

    // a device that's already gone fails Stop, nothing left to stop anyway
    [SupportedOSPlatform("windows")]
    private static void Shut(IAudioClient client, IAudioRenderClient? render)
    {
        try
        {
            client.Stop();
        }
        catch
        {
        }
        WasapiEndpoints.Release(render);
        WasapiEndpoints.Release(client);
    }
}
