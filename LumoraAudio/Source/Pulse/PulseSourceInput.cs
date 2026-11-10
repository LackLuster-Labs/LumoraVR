// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;

namespace Lumora.Audio.Pulse;

// one source recorded on its own thread and connection, a mic or an output's monitor
// each start is a run of its own so a run stuck in a slow server call can only ever end itself, never a later one -xlinka
internal sealed class PulseSourceInput : IAudioEndpointInput, IAudioEndpointDetail, IDisposable
{
    private readonly PulseApi _api;
    private readonly string _source;
    private readonly object _gate = new();
    private PulseRun? _run;

    public string Name { get; }
    public string DeviceId { get; }
    public int SampleRate => PulseConstants.Rate;
    public bool IsSystemDefault => false;
    public bool IsCapturing => _run is { Finished: false };
    public AudioEndpointKind Kind { get; }
    public string? ReadsBackOutput { get; }
    public bool IsPhysicalInput { get; }

    public event AudioSamplesHandler? SamplesCaptured;

    internal PulseSourceInput(PulseApi api, PulseSourceRecord source, AudioEndpointKind kind)
    {
        _api = api;
        _source = source.Name;
        Kind = kind;
        Name = PulsePlanning.DisplayName(source);
        DeviceId = PulsePlanning.DeviceId(source);
        ReadsBackOutput = kind == AudioEndpointKind.OutputLoopback ? source.MonitorOfSinkName : null;
        IsPhysicalInput = kind == AudioEndpointKind.Capture && string.Equals(source.DeviceClass, "sound", StringComparison.Ordinal);
    }

    public void Start()
    {
        lock (_gate)
        {
            if (_run is { Finished: false })
                return;
            var run = new PulseRun();
            _run = run;
            run.Begin(() => Capture(run), "Capture: " + Name);
        }
    }

    public void Stop()
    {
        PulseRun? run;
        lock (_gate)
        {
            run = _run;
            _run = null;
        }
        run?.End();
    }

    public void Dispose() => Stop();

    private void Capture(PulseRun run)
    {
        PulseConnection? connection = null;
        PulseRecordStream? stream = null;
        try
        {
            connection = PulseConnection.Open(_api, PulseEndpoints.ApplicationName, 3000, run.StopRequested, out string? error);
            if (connection == null)
            {
                if (!run.Stopping)
                    PulseEndpoints.Report($"{Name}: no sound server: {error}");
                return;
            }
            stream = PulseRecordStream.Open(connection, PulseEndpoints.StreamName, _source, null, out error);
            if (stream == null)
            {
                PulseEndpoints.Report($"{Name}: could not record: {error}");
                return;
            }

            AudioSamplesHandler deliver = samples =>
            {
                if (!run.Stopping)
                    SamplesCaptured?.Invoke(samples);
            };
            bool opened = false;
            while (!run.Stopping)
            {
                if (!connection.Iterate(10_000) || connection.Broken)
                {
                    PulseEndpoints.Report($"{Name}: the sound server went away: {connection.LastError}");
                    break;
                }
                if (stream.Ended)
                {
                    PulseEndpoints.Report(opened ? $"{Name}: the device went away" : $"{Name}: the server would not open it: {connection.LastError}");
                    break;
                }
                opened |= stream.Ready;
                stream.Drain(deliver);
            }
        }
        catch (Exception ex)
        {
            PulseEndpoints.Report($"{Name}: capture stopped: {ex.Message}");
        }
        finally
        {
            stream?.Dispose();
            connection?.Dispose();
        }
    }
}
