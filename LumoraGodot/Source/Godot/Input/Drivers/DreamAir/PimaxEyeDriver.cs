// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Net;
using System.Net.Sockets;
using System.Threading.Tasks;
using Lumora.Core;
using Lumora.Core.Input;
using Lumora.Core.Networking.Udp;
using LumoraLogger = Lumora.Core.Logging.Logger;
using PimaxEyeSource = Lumora.Core.EngineSettings.PimaxEyeSource;

namespace Lumora.Source.Godot.Input.Drivers;

internal sealed class PimaxEyeDriver : IInputDriver, IFaceSource
{
    private const int StaleMs = 300;
    private readonly object _gate = new();
    private InputInterface? _input;
    private PimaxEyeSource _source;
    private OscListener? _osc;
    private Socket? _socket;
    private Task? _reader;
    private int _port;
    private long _retryAt;
    private long _lastGaze;
    private long _lastLids;
    private float _openness;
    private EyeReading _reading;
    private bool _live;

    public int UpdateOrder => 111;

    public FaceSourceKind Kind => FaceSourceKind.Pimax;

    // automatic uses one of two ports, this is the one it picked
    public int Port => _port;

    public FaceSourceState State => EngineSettings.PimaxEyes == PimaxEyeSource.Off ? FaceSourceState.Off
        : _live ? FaceSourceState.Receiving
        : _osc == null && _socket == null && _retryAt != 0 ? FaceSourceState.PortTaken : FaceSourceState.Waiting;

    public void RegisterInputs(InputInterface inputInterface) => _input = inputInterface;

    public void UpdateInputs(float deltaTime)
    {
        var source = EngineSettings.PimaxEyes;
        if (source == PimaxEyeSource.Off)
        {
            if (_port != 0)
                Shutdown();
            return;
        }

        int port = EngineSettings.PimaxEyePort;
        if (port == 0)
            port = source == PimaxEyeSource.PimaxPlay ? SettingsCatalog.DefaultPimaxPlayPort : SettingsCatalog.DefaultDreamAirTrackingPort;
        if (_source != source || _port != port)
        {
            Shutdown();
            _source = source;
            _port = port;
        }
        else if (_reader is { IsCompleted: true })
        {
            var error = _reader.Exception?.GetBaseException();
            LumoraLogger.Warn($"DreamAirTracking: eye stream stopped ({error?.Message ?? "disconnected"}), retrying");
            _socket?.Dispose();
            _socket = null;
            _reader = null;
            _retryAt = Environment.TickCount64 + 5000;
        }
        if (_socket == null && _osc == null && Environment.TickCount64 >= _retryAt)
        {
            if (source == PimaxEyeSource.PimaxPlay)
                StartOsc(port);
            else
                StartDreamAirTracking(port);
        }

        var head = _input?.HeadDevice;
        if (head == null)
            return;

        EyeReading reading;
        bool fresh;
        lock (_gate)
        {
            long now = Environment.TickCount64;
            fresh = _lastGaze != 0 && now - _lastGaze <= StaleMs;
            reading = _reading;
            if (source == PimaxEyeSource.PimaxPlay && _lastLids != 0 && now - _lastLids <= StaleMs)
                reading.LeftOpenness = reading.RightOpenness = _openness;
        }
        bool live = fresh && head.TakeEyes(this, HeadDevice.RankExternalTracker);
        if (live)
            head.WriteEyes(this, in reading);
        else
            head.ReleaseEyes(this);
        if (_live != live)
        {
            _live = live;
            LumoraLogger.Log(live ? $"{source}: eyes live" : $"{source}: eyes released");
        }
    }

    private void StartOsc(int port)
    {
        OscListener? listener = null;
        listener = new OscListener("Pimax Play", port, (IPAddress _, string address, ReadOnlySpan<float> values) =>
        {
            if (!address.StartsWith("/tracking/eye/", StringComparison.Ordinal))
                return;
            lock (_gate)
            {
                if (_osc != listener)
                    return;
                if (address == "/tracking/eye/EyesClosedAmount" && values.Length == 1 && float.IsFinite(values[0]))
                {
                    _openness = 1f - Math.Clamp(values[0], 0f, 1f);
                    _lastLids = Environment.TickCount64;
                }
                else if (PimaxPlayGaze.TryRead(address, values, out var reading))
                {
                    _reading = reading;
                    _lastGaze = Environment.TickCount64;
                }
            }
        });
        if (!listener.TryStart(out var error))
        {
            listener.Close();
            if (_retryAt == 0)
                LumoraLogger.Warn($"Pimax Play: {error}");
            _retryAt = Environment.TickCount64 + 5000;
            return;
        }
        lock (_gate)
            _osc = listener;
    }

    private void StartDreamAirTracking(int port)
    {
        // keep the raw eye stream on loopback, separate from the UDP ports shared with worlds
        Socket? socket = null;
        try
        {
            socket = new Socket(AddressFamily.InterNetwork, SocketType.Dgram, ProtocolType.Udp);
            socket.ExclusiveAddressUse = true;
            socket.Bind(new IPEndPoint(IPAddress.Loopback, port));
        }
        catch (SocketException ex)
        {
            socket?.Dispose();
            if (_retryAt == 0)
                LumoraLogger.Warn($"DreamAirTracking: can't listen on 127.0.0.1:{port} ({ex.SocketErrorCode}). Check whether the VRCFT module is using this port.");
            _retryAt = Environment.TickCount64 + 5000;
            return;
        }

        _socket = socket;
        _reader = Task.Run(() => ReadAsync(socket));
        LumoraLogger.Log($"DreamAirTracking: listening on 127.0.0.1:{port}");
    }

    private async Task ReadAsync(Socket socket)
    {
        var buffer = new byte[UdpLimits.MaxDatagramBytes];
        try
        {
            while (true)
            {
                int bytes = await socket.ReceiveAsync(buffer.AsMemory(), SocketFlags.None).ConfigureAwait(false);
                if (bytes > 16384 || !DreamAirFrame.TryParse(buffer.AsSpan(0, bytes), out var frame))
                    continue;
                lock (_gate)
                {
                    if (_socket != socket)
                        return;
                    if (!frame.EyeTrackingEnabled)
                    {
                        _reading = default;
                        _lastGaze = 0;
                        continue;
                    }
                    long now = Environment.TickCount64;
                    if (now - _lastGaze > StaleMs)
                        _reading = default;
                    frame.Apply(ref _reading);
                    if (frame.Left.HasGaze || frame.Right.HasGaze)
                        _lastGaze = now;
                }
            }
        }
        catch (ObjectDisposedException) { }
        catch (SocketException) when (_socket != socket) { }
    }

    public void Shutdown()
    {
        Socket? socket;
        OscListener? osc;
        lock (_gate)
        {
            osc = _osc;
            _osc = null;
            socket = _socket;
            _socket = null;
            _reading = default;
            _lastGaze = 0;
            _lastLids = 0;
        }
        osc?.Close();
        socket?.Dispose();
        _reader = null;
        _source = PimaxEyeSource.Off;
        _retryAt = 0;
        _port = 0;
        _live = false;
        _input?.HeadDevice?.ReleaseEyes(this);
    }
}
