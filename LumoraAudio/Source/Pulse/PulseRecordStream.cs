// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Globalization;

namespace Lumora.Audio.Pulse;

// one record stream, always 48 kHz float stereo. the server converts whatever the source runs at so nothing past
// here ever resamples. read by polling after each loop turn on the connection's own thread -xlinka
internal sealed unsafe class PulseRecordStream : IDisposable
{
    // cap per drain so one stream with a deep backlog cannot starve the others on the thread
    private const int MaxReadsPerDrain = 64;

    private static readonly StereoSample[] Silence = new StereoSample[2048];

    private readonly PulseApi _api;
    private IntPtr _stream;

    private PulseRecordStream(PulseApi api, IntPtr stream)
    {
        _api = api;
        _stream = stream;
    }

    public int State => _stream != IntPtr.Zero ? _api.StreamGetState(_stream) : PulseConstants.StreamTerminated;

    public bool Ended => State is PulseConstants.StreamFailed or PulseConstants.StreamTerminated;

    public bool Ready => State == PulseConstants.StreamReady;

    // device is a source name or a source index as text. monitorOf records one playing stream instead of the whole
    // source, and then device has to be the monitor of the output that stream plays on
    public static PulseRecordStream? Open(PulseConnection connection, string name, string device, uint? monitorOf, out string? error)
    {
        error = null;
        var api = connection.Api;
        var spec = new PaSampleSpec
        {
            Format = PulseConstants.SampleFloat32Le,
            Rate = PulseConstants.Rate,
            Channels = PulseConstants.Channels,
        };
        IntPtr stream;
        using (var title = new Utf8(name))
            stream = api.StreamNew(connection.Context, title.Pointer, &spec, IntPtr.Zero);
        if (stream == IntPtr.Zero)
        {
            error = connection.LastError;
            return null;
        }

        var opened = new PulseRecordStream(api, stream);
        if (monitorOf is uint input && (api.StreamSetMonitorStream == null || api.StreamSetMonitorStream(stream, input) < 0))
        {
            error = api.StreamSetMonitorStream == null ? "this library cannot record one application" : connection.LastError;
            opened.Dispose();
            return null;
        }

        // 10 ms fragments, the server's choice for the rest
        var attr = new PaBufferAttr
        {
            MaxLength = uint.MaxValue,
            TargetLength = uint.MaxValue,
            PreBuffer = uint.MaxValue,
            MinimumRequest = uint.MaxValue,
            FragmentSize = PulseConstants.FragmentBytes,
        };
        int result;
        using (var source = new Utf8(device))
            result = api.StreamConnectRecord(stream, source.Pointer, &attr, PulseConstants.StreamDontMove | PulseConstants.StreamAdjustLatency);
        if (result < 0)
        {
            error = connection.LastError;
            opened.Dispose();
            return null;
        }
        return opened;
    }

    public static string IndexText(uint index) => index.ToString(CultureInfo.InvariantCulture);

    // hands out views into libpulse's own memory, only valid during the call. a hole the server reports, a dropped
    // fragment, goes out as that much silence so time downstream stays whole
    public int Drain(AudioSamplesHandler deliver)
    {
        if (_stream == IntPtr.Zero || !Ready)
            return 0;
        int total = 0;
        for (int reads = 0; reads < MaxReadsPerDrain; reads++)
        {
            nuint readable = _api.StreamReadableSize(_stream);
            if (readable == 0 || readable == nuint.MaxValue)
                break;
            void* data;
            nuint bytes;
            if (_api.StreamPeek(_stream, &data, &bytes) < 0 || bytes == 0)
                break;
            int frames = (int)(bytes / PulseConstants.FrameBytes);
            if (frames > 0)
            {
                if (data != null)
                    deliver(new ReadOnlySpan<StereoSample>(data, frames));
                else
                    DeliverSilence(deliver, frames);
                total += frames;
            }
            _api.StreamDrop(_stream);
        }
        return total;
    }

    private static void DeliverSilence(AudioSamplesHandler deliver, int frames)
    {
        while (frames > 0)
        {
            int part = Math.Min(frames, Silence.Length);
            deliver(Silence.AsSpan(0, part));
            frames -= part;
        }
    }

    public void Dispose()
    {
        if (_stream == IntPtr.Zero)
            return;
        if (State != PulseConstants.StreamTerminated && State != PulseConstants.StreamFailed && State != 0)
            _api.StreamDisconnect(_stream);
        _api.StreamUnref(_stream);
        _stream = IntPtr.Zero;
    }
}
