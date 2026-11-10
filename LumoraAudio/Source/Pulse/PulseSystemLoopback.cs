// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Threading;

namespace Lumora.Audio.Pulse;

// "System audio" = every apps playing stream recorded on its own and summed with ours left out so the room never
// hears itself back. an outputs monitor carries LumoraVR too and the server has no bloody way to drop one client from
// a monitor, so the streams get listed and followed instead. a new player joins within a second and a stream moved to
// other speakers gets picked up again on that output -xlinka
internal sealed class PulseSystemLoopback : IAudioEndpointInput, IAudioEndpointDetail, IDisposable
{
    private readonly PulseApi _api;
    private readonly object _gate = new();
    private PulseRun? _run;
    private volatile int _streams;

    public string Name { get; }
    public string DeviceId => PulsePlanning.SystemDeviceId;
    public int SampleRate => PulseConstants.Rate;
    public bool IsSystemDefault => false;
    public bool IsCapturing => _run is { Finished: false };
    public AudioEndpointKind Kind => AudioEndpointKind.SystemLoopback;
    public string? ReadsBackOutput => null;
    public bool IsPhysicalInput => false;

    public int Streams => _streams;

    public event AudioSamplesHandler? SamplesCaptured;

    internal PulseSystemLoopback(PulseApi api, string name)
    {
        _api = api;
        Name = name;
    }

    public void Start()
    {
        lock (_gate)
        {
            if (_run is { Finished: false })
                return;
            var run = new PulseRun();
            _run = run;
            run.Begin(() => new Session(this, run).Run(), "Capture: " + Name);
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

    private void Deliver(PulseRun run, StereoSample[] block)
    {
        if (!run.Stopping)
            SamplesCaptured?.Invoke(block);
    }

    // only ever touched on the run's thread
    private sealed class Session
    {
        private const int RefreshMs = 1000;
        private const int RetryMs = 3000;
        private const int ReconnectMs = 2000;
        private const int ListMs = 300;
        private const int BlockFrames = PulseConstants.Rate / 100;
        // streams ending unheard while their app still plays means the server will not record per app
        // warn after this many
        private const int RefusalsToWarn = 3;

        private sealed class Lane
        {
            public PulseRecordStream Stream = null!;
            public uint Sink;
            public bool Heard;
        }

        private readonly PulseSystemLoopback _owner;
        private readonly PulseRun _run;
        private readonly Dictionary<uint, Lane> _lanes = new();
        private readonly Dictionary<uint, long> _retry = new();
        private readonly HashSet<uint> _unheard = new();
        private readonly List<uint> _scratch = new();
        private readonly LoopbackMixer _mixer = new(PulseConstants.Rate);
        private readonly StereoSample[] _block = new StereoSample[BlockFrames];
        private readonly Stopwatch _clock = Stopwatch.StartNew();
        private readonly int _ownProcess = Environment.ProcessId;
        private readonly AudioSamplesHandler _write;
        private PulseConnection? _connection;
        private long _produced;
        private long _nextRefresh;
        private long _nextConnect;
        private int _refusals;
        private bool _warned;
        private bool _toldNoServer;
        private uint _draining;

        public Session(PulseSystemLoopback owner, PulseRun run)
        {
            _owner = owner;
            _run = run;
            _write = samples => _mixer.Write(_draining, samples);
        }

        private long Now => _clock.ElapsedMilliseconds;

        public void Run()
        {
            try
            {
                while (!_run.Stopping)
                {
                    Connect();
                    if (_connection != null)
                        Turn(_connection);
                    else
                        Thread.Sleep(10);
                    Pace();
                }
            }
            catch (Exception ex)
            {
                PulseEndpoints.Report($"{_owner.Name}: capture stopped: {ex.Message}");
            }
            finally
            {
                Disconnect();
            }
        }

        private void Connect()
        {
            if (_connection != null && _connection.Broken)
            {
                PulseEndpoints.Report($"{_owner.Name}: the sound server went away: {_connection.LastError}");
                Disconnect();
            }
            if (_connection != null || Now < _nextConnect)
                return;
            _connection = PulseConnection.Open(_owner._api, PulseEndpoints.ApplicationName, 3000, _run.StopRequested, out string? error);
            _nextConnect = Now + ReconnectMs;
            _nextRefresh = 0;
            if (_connection != null)
                _toldNoServer = false;
            else if (!_run.Stopping && !_toldNoServer)
            {
                _toldNoServer = true;
                PulseEndpoints.Report($"{_owner.Name}: no sound server: {error}");
            }
        }

        private void Disconnect()
        {
            foreach (var lane in _lanes.Values)
                lane.Stream.Dispose();
            _lanes.Clear();
            _retry.Clear();
            _unheard.Clear();
            _mixer.Clear();
            _owner._streams = 0;
            _connection?.Dispose();
            _connection = null;
            _nextConnect = Now + ReconnectMs;
        }

        private void Turn(PulseConnection connection)
        {
            if (Now >= _nextRefresh)
            {
                _nextRefresh = Now + RefreshMs;
                Refresh(connection);
            }
            if (!connection.Iterate(5_000))
            {
                Disconnect();
                return;
            }

            _scratch.Clear();
            foreach (var pair in _lanes)
            {
                var lane = pair.Value;
                if (lane.Stream.Ended)
                {
                    _scratch.Add(pair.Key);
                    continue;
                }
                _draining = pair.Key;
                if (lane.Stream.Drain(_write) > 0)
                    lane.Heard = true;
            }
            foreach (uint input in _scratch)
            {
                if (_lanes.TryGetValue(input, out var lane) && !lane.Heard)
                    _unheard.Add(input);
                Drop(input, backOff: true);
            }
            _owner._streams = _lanes.Count;
        }

        // the clock sets the pace, not the arrivals, and silence goes out while nothing plays like a real device
        private void Pace()
        {
            long due = (long)(_clock.Elapsed.TotalSeconds * PulseConstants.Rate) - _produced;
            if (due > PulseConstants.Rate / 5)
            {
                _produced += due - BlockFrames;
                due = BlockFrames;
            }
            while (due >= BlockFrames && !_run.Stopping)
            {
                _mixer.Mix(_block);
                _owner.Deliver(_run, _block);
                _produced += BlockFrames;
                due -= BlockFrames;
            }
        }

        private void Drop(uint input, bool backOff)
        {
            if (_lanes.Remove(input, out var lane))
                lane.Stream.Dispose();
            _mixer.Remove(input);
            if (backOff)
                _retry[input] = Now + RetryMs;
        }

        private void Refresh(PulseConnection connection)
        {
            var sources = connection.ListSources(ListMs, _run.StopRequested);
            var inputs = sources != null ? connection.ListSinkInputs(ListMs, _run.StopRequested) : null;
            if (sources == null || inputs == null)
                return;

            var targets = PulsePlanning.Targets(sources, inputs, _ownProcess);
            var wanted = new Dictionary<uint, PulseCaptureTarget>(targets.Count);
            foreach (var target in targets)
                wanted[target.SinkInput] = target;

            foreach (uint input in _unheard)
            {
                if (wanted.ContainsKey(input))
                    _refusals++;
            }
            _unheard.Clear();
            if (_refusals >= RefusalsToWarn && !_warned)
            {
                _warned = true;
                PulseEndpoints.Report($"{_owner.Name}: the sound server will not record one application at a time; an output's monitor still works");
            }

            _scratch.Clear();
            foreach (var pair in _lanes)
            {
                if (!wanted.TryGetValue(pair.Key, out var target) || target.Sink != pair.Value.Sink)
                    _scratch.Add(pair.Key);
            }
            foreach (uint input in _scratch)
                Drop(input, backOff: false);

            _scratch.Clear();
            foreach (var pair in _retry)
            {
                if (!wanted.ContainsKey(pair.Key))
                    _scratch.Add(pair.Key);
            }
            foreach (uint input in _scratch)
                _retry.Remove(input);

            long now = Now;
            foreach (var target in targets)
            {
                if (_lanes.ContainsKey(target.SinkInput))
                    continue;
                if (_retry.TryGetValue(target.SinkInput, out long at) && now < at)
                    continue;
                var stream = PulseRecordStream.Open(connection, PulseEndpoints.StreamName,
                    PulseRecordStream.IndexText(target.MonitorSource), target.SinkInput, out _);
                if (stream == null)
                {
                    _retry[target.SinkInput] = now + RetryMs;
                    _refusals++;
                    continue;
                }
                _retry.Remove(target.SinkInput);
                _lanes[target.SinkInput] = new Lane { Stream = stream, Sink = target.Sink };
                _mixer.Add(target.SinkInput);
            }
            _owner._streams = _lanes.Count;
        }
    }
}
