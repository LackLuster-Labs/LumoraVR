// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Threading;

namespace Lumora.Audio.Pulse;

// a copy of the game's sound into one sink of the sound server, for a streaming program to pick up from its monitor.
// its own thread and connection like a capture. the mixer writes into a short ring and the thread hands the server
// what it asks for, so the mixer never waits on the server and a stuck server only loses this copy
// Start/Stop on the main thread, FramesWritable and Write on the mixer's -xlinka
internal sealed unsafe class PulsePlaybackOutput : IAudioDeviceOutput, IDisposable
{
    // frames kept queued here for the server, 40 ms at 48 kHz. the ring holds four times that before it drops
    private const int Target = 2048;
    private const int Capacity = Target * 4;
    // what the server itself holds, asked for in bytes
    private const uint ServerBytes = PulseConstants.Rate / 50 * PulseConstants.FrameBytes;
    private const int SeekRelative = 0;

    private readonly PulseApi _api;
    private readonly string _sink;
    private readonly object _control = new();
    private readonly object _gate = new();
    private readonly StereoSample[] _ring = new StereoSample[Capacity];
    private int _read;
    private int _count;
    private PulseRun? _run;
    // the server has the stream open and takes data, the mixer writes nothing before or after
    private volatile bool _playing;

    public string Name { get; }
    public int SampleRate => PulseConstants.Rate;

    public int FramesWritable
    {
        get
        {
            lock (_gate)
                return _playing ? Math.Max(0, Target - _count) : 0;
        }
    }

    public int FramesQueued
    {
        get
        {
            lock (_gate)
                return _count;
        }
    }

    public double LatencySeconds => (double)FramesQueued / PulseConstants.Rate + (double)ServerBytes / PulseConstants.FrameBytes / PulseConstants.Rate;

    internal PulsePlaybackOutput(PulseApi api, string sink, string name)
    {
        _api = api;
        _sink = sink;
        Name = string.IsNullOrEmpty(name) ? sink : name;
    }

    public void Write(ReadOnlySpan<StereoSample> frames)
    {
        if (frames.IsEmpty || !_playing)
            return;
        lock (_gate)
        {
            int count = Math.Min(frames.Length, Capacity - _count);
            int at = (_read + _count) % Capacity;
            int first = Math.Min(count, Capacity - at);
            frames.Slice(0, first).CopyTo(_ring.AsSpan(at, first));
            frames.Slice(first, count - first).CopyTo(_ring.AsSpan(0, count - first));
            _count += count;
        }
    }

    public void Start()
    {
        lock (_control)
        {
            if (_run is { Finished: false })
                return;
            lock (_gate)
            {
                _read = 0;
                _count = 0;
            }
            var run = new PulseRun();
            _run = run;
            run.Begin(() => Play(run), "Stream sound: " + Name);
        }
    }

    public void Stop()
    {
        PulseRun? run;
        lock (_control)
        {
            run = _run;
            _run = null;
        }
        _playing = false;
        run?.End();
    }

    public void Dispose() => Stop();

    private int Take(Span<StereoSample> into)
    {
        lock (_gate)
        {
            int count = Math.Min(into.Length, _count);
            int first = Math.Min(count, Capacity - _read);
            _ring.AsSpan(_read, first).CopyTo(into);
            _ring.AsSpan(0, count - first).CopyTo(into.Slice(first));
            _read = (_read + count) % Capacity;
            _count -= count;
            return count;
        }
    }

    private void Play(PulseRun run)
    {
        PulseConnection? connection = null;
        IntPtr stream = IntPtr.Zero;
        try
        {
            connection = PulseConnection.Open(_api, PulseEndpoints.ApplicationName, 3000, run.StopRequested, out string? error);
            if (connection == null)
            {
                if (!run.Stopping)
                    PulseEndpoints.Report($"{Name}: no sound server: {error}");
                return;
            }
            stream = Connect(connection, out error);
            if (stream == IntPtr.Zero)
            {
                PulseEndpoints.Report($"{Name}: could not play into it: {error}");
                return;
            }

            var chunk = new StereoSample[Target];
            bool opened = false;
            while (!run.Stopping)
            {
                if (!connection.Iterate(5_000) || connection.Broken)
                {
                    PulseEndpoints.Report($"{Name}: the sound server went away: {connection.LastError}");
                    break;
                }
                int state = _api.StreamGetState(stream);
                if (state is PulseConstants.StreamFailed or PulseConstants.StreamTerminated)
                {
                    PulseEndpoints.Report(opened ? $"{Name}: the device went away" : $"{Name}: the server would not open it: {connection.LastError}");
                    break;
                }
                if (state != PulseConstants.StreamReady)
                    continue;
                if (!opened)
                {
                    opened = true;
                    _playing = true;
                }

                nuint writable = _api.StreamWritableSize(stream);
                if (writable == 0 || writable == nuint.MaxValue)
                    continue;
                int frames = Take(chunk.AsSpan(0, (int)Math.Min((ulong)writable / PulseConstants.FrameBytes, (ulong)chunk.Length)));
                if (frames == 0)
                    continue;
                // libpulse copies the data when it gets no free callback
                fixed (StereoSample* data = chunk)
                {
                    if (_api.StreamWrite(stream, data, (nuint)(frames * PulseConstants.FrameBytes), IntPtr.Zero, 0, SeekRelative) < 0)
                    {
                        PulseEndpoints.Report($"{Name}: playback stopped: {connection.LastError}");
                        break;
                    }
                }
            }
        }
        catch (Exception ex)
        {
            PulseEndpoints.Report($"{Name}: playback stopped: {ex.Message}");
        }
        finally
        {
            _playing = false;
            if (stream != IntPtr.Zero)
            {
                int state = _api.StreamGetState(stream);
                if (state != PulseConstants.StreamTerminated && state != PulseConstants.StreamFailed && state != 0)
                    _api.StreamDisconnect(stream);
                _api.StreamUnref(stream);
            }
            connection?.Dispose();
        }
    }

    // 48 kHz float stereo like every stream here, the server converts to whatever the sink runs at. a sink that goes
    // away ends the stream instead of moving it to the default, the copy turning up in the speakers would play
    // everything twice -xlinka
    private IntPtr Connect(PulseConnection connection, out string? error)
    {
        error = null;
        var spec = new PaSampleSpec
        {
            Format = PulseConstants.SampleFloat32Le,
            Rate = PulseConstants.Rate,
            Channels = PulseConstants.Channels,
        };
        IntPtr stream;
        using (var title = new Utf8(PulseEndpoints.StreamOutName))
            stream = _api.StreamNew(connection.Context, title.Pointer, &spec, IntPtr.Zero);
        if (stream == IntPtr.Zero)
        {
            error = connection.LastError;
            return IntPtr.Zero;
        }
        var attr = new PaBufferAttr
        {
            MaxLength = uint.MaxValue,
            TargetLength = ServerBytes,
            PreBuffer = uint.MaxValue,
            MinimumRequest = uint.MaxValue,
            FragmentSize = uint.MaxValue,
        };
        int result;
        using (var sink = new Utf8(_sink))
            result = _api.StreamConnectPlayback(stream, sink.Pointer, &attr, PulseConstants.StreamDontMove | PulseConstants.StreamAdjustLatency, IntPtr.Zero, IntPtr.Zero);
        if (result < 0)
        {
            error = connection.LastError;
            _api.StreamUnref(stream);
            return IntPtr.Zero;
        }
        return stream;
    }
}
