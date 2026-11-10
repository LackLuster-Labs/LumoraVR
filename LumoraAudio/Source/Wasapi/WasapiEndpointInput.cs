// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using System.Threading;

namespace Lumora.Audio.Wasapi;

// Start/Stop drive the stereo fold, channel readers keep the same thread alive on their own count -xlinka
[SupportedOSPlatform("windows")]
public sealed class WasapiEndpointInput : IAudioEndpointInput, IAudioChannelCapture, IDisposable
{
    // 100 ns units so 200 ms, big enough that a capture thread hitch costs latency not a gap
    private const long BufferDuration = 2_000_000;

    private readonly string _endpointId;
    private readonly object _gate = new();
    private Thread? _thread;
    private volatile bool _stopRequested;
    private volatile bool _running;
    private volatile bool _stereoWanted;
    private int _readers;
    private StereoSample[] _buffer = Array.Empty<StereoSample>();
    private float[] _channels = Array.Empty<float>();

    public string Name { get; }
    public string DeviceId { get; }
    public int SampleRate { get; }
    public bool IsSystemDefault => false;
    public bool IsCapturing => _running && _stereoWanted;
    public AudioEndpointKind Kind { get; }
    public int ChannelCount { get; }
    public uint ChannelMask { get; }

    public event AudioSamplesHandler? SamplesCaptured;
    public event ChannelSamplesHandler? ChannelsCaptured;

    internal WasapiEndpointInput(string endpointId, string name, AudioEndpointKind kind, int sampleRate, int channels = 2, uint channelMask = 0)
    {
        _endpointId = endpointId;
        Name = name;
        Kind = kind;
        SampleRate = sampleRate;
        ChannelCount = Math.Max(1, channels);
        ChannelMask = channelMask;
        DeviceId = kind == AudioEndpointKind.SystemLoopback ? "wasapi:system" : "wasapi:" + endpointId;
    }

    public void Start()
    {
        lock (_gate)
        {
            _stereoWanted = true;
            EnsureLocked();
        }
    }

    public void Stop()
    {
        Thread? thread;
        lock (_gate)
        {
            _stereoWanted = false;
            thread = EnsureLocked();
        }
        Finish(thread);
    }

    public void AddChannelReader()
    {
        lock (_gate)
        {
            _readers++;
            EnsureLocked();
        }
    }

    public void RemoveChannelReader()
    {
        Thread? thread;
        lock (_gate)
        {
            if (_readers > 0)
                _readers--;
            thread = EnsureLocked();
        }
        Finish(thread);
    }

    public void Dispose()
    {
        Thread? thread;
        lock (_gate)
        {
            _stereoWanted = false;
            _readers = 0;
            thread = EnsureLocked();
        }
        Finish(thread);
    }

    // returns the thread to stop when neither stereo nor any reader needs the device, else null
    // a thread that died with its device gets restarted by the next request
    private Thread? EnsureLocked()
    {
        bool wanted = _stereoWanted || _readers > 0;
        if (wanted && (_thread == null || !_thread.IsAlive))
        {
            _stopRequested = false;
            _running = true;
            _thread = new Thread(Run) { IsBackground = true, Name = "Capture: " + Name };
            _thread.Start();
            return null;
        }
        if (!wanted && _thread != null)
        {
            Thread stopping = _thread;
            _thread = null;
            _stopRequested = true;
            return stopping;
        }
        return null;
    }

    private void Finish(Thread? thread)
    {
        if (thread == null)
            return;
        thread.Join(1000);
        _running = false;
    }

    private void Run()
    {
        IAudioClient? client = null;
        IAudioCaptureClient? capture = null;
        IntPtr format = IntPtr.Zero;
        bool formatIsOurs = false;
        AutoResetEvent? ready = null;
        try
        {
            uint flags;
            if (Kind == AudioEndpointKind.SystemLoopback)
            {
                client = WasapiEndpoints.ActivateSystemLoopback();
                if (client == null)
                    return;
                // process loopback has no mix format so its ours to name and the engine converts. delivers through
                // the event only
                format = WasapiEndpoints.AllocateFloatStereo(SampleRate);
                formatIsOurs = true;
                flags = WasapiConstants.StreamFlagsLoopback | WasapiConstants.StreamFlagsEventCallback
                        | WasapiConstants.StreamFlagsAutoConvertPcm | WasapiConstants.StreamFlagsSrcDefaultQuality;
                ready = new AutoResetEvent(false);
            }
            else
            {
                client = WasapiEndpoints.ActivateEndpoint(_endpointId);
                if (client == null)
                    return;
                client.GetMixFormat(out format);
                flags = Kind == AudioEndpointKind.OutputLoopback ? WasapiConstants.StreamFlagsLoopback : 0u;
            }

            var layout = WasapiSampleLayout.From(format);
            if (!layout.IsReadable)
            {
                WasapiEndpoints.Report($"{Name}: a sample format this cannot read ({layout.Channels} channels, {layout.BytesPerSample * 8} bit)");
                return;
            }

            client.Initialize(WasapiConstants.ShareModeShared, flags, BufferDuration, 0, format, IntPtr.Zero);
            if (ready != null)
                client.SetEventHandle(ready.SafeWaitHandle.DangerousGetHandle());
            var iid = WasapiConstants.IidAudioCaptureClient;
            client.GetService(ref iid, out object service);
            capture = (IAudioCaptureClient)service;
            client.Start();

            while (!_stopRequested)
            {
                if (ready != null)
                    ready.WaitOne(20);
                else
                    Thread.Sleep(5);
                if (!Drain(capture, layout))
                    break;
            }

            client.Stop();
        }
        catch (Exception ex)
        {
            WasapiEndpoints.Report($"{Name}: capture stopped: {ex.Message}");
        }
        finally
        {
            WasapiEndpoints.Release(capture);
            WasapiEndpoints.Release(client);
            if (format != IntPtr.Zero)
            {
                if (formatIsOurs)
                    Marshal.FreeHGlobal(format);
                else
                    Marshal.FreeCoTaskMem(format);
            }
            ready?.Dispose();
            _running = false;
        }
    }

    // drains every waiting packet. false when the device is gone, unplugged headset or default changed, ends capture
    // instead of spinning on errors
    private bool Drain(IAudioCaptureClient capture, in WasapiSampleLayout layout)
    {
        while (!_stopRequested)
        {
            int result = capture.GetNextPacketSize(out uint packet);
            if (result < 0)
            {
                WasapiEndpoints.Report($"{Name}: the device went away (0x{result:X8})");
                return false;
            }
            if (packet == 0)
                return true;

            result = capture.GetBuffer(out IntPtr data, out uint frames, out uint bufferFlags, out _, out _);
            if (result == WasapiConstants.BufferEmpty)
                return true;
            if (result < 0)
            {
                WasapiEndpoints.Report($"{Name}: could not read a packet (0x{result:X8})");
                return false;
            }

            if (frames > 0)
                Deliver(data, (int)frames, (bufferFlags & WasapiConstants.BufferFlagsSilent) != 0, layout);
            capture.ReleaseBuffer(frames);
        }
        return true;
    }

    private unsafe void Deliver(IntPtr data, int frames, bool silent, in WasapiSampleLayout layout)
    {
        if (_stereoWanted)
        {
            if (_buffer.Length < frames)
                _buffer = new StereoSample[Math.Max(frames, _buffer.Length * 2)];
            var target = _buffer.AsSpan(0, frames);
            if (silent || data == IntPtr.Zero)
                target.Clear();
            else
                layout.Convert((byte*)data, frames, target);
            SamplesCaptured?.Invoke(target);
        }

        var readers = ChannelsCaptured;
        if (readers == null)
            return;
        int values = frames * layout.Channels;
        if (_channels.Length < values)
            _channels = new float[Math.Max(values, _channels.Length * 2)];
        var all = _channels.AsSpan(0, values);
        if (silent || data == IntPtr.Zero)
            all.Clear();
        else
            layout.ConvertAll((byte*)data, frames, all);
        readers(all, layout.Channels);
    }
}
