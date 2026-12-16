// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using System.Net;
using System.Threading;
using System.Threading.Tasks;
using Lumora.Core;
using Lumora.Core.Input;
using Lumora.Core.Input.Worn;
using Lumora.Core.Math;
using Lumora.Core.Networking.Osc;
using Lumora.Core.Networking.Udp;
using LumoraLogger = Lumora.Core.Logging.Logger;

namespace Lumora.Source.Godot.Input.Drivers;

public sealed class SlimeVrDriver : IInputDriver, IBodyTrackingDriver
{
    private readonly object _gate = new();
    private readonly SlimeVrFrame _incoming = new();
    private readonly SlimeVrFrame _frame = new();
    private readonly TrackerDevice?[] _devices = new TrackerDevice?[8];
    private readonly List<OscPacket> _feedback = new(3);
    private readonly SlimeVrAlignment _align = new();
    private readonly SlimeVrBatteryFeed _batteries;
    private InputInterface? _input;
    private OscListener? _listener;
    private UdpSender? _sender;
    private Task? _feedbackDrain;
    private IPAddress? _server;
    private HashSet<IPAddress>? _own;
    private string _address = string.Empty;
    private int _listenPort;
    private int _serverPort;
    private int _generation;
    private long _retryAt;
    private long _feedbackAt;
    private bool _wasVr;
    private int _seenTurns;
    private long _sampledAt = -1;
    private long _headAt = -1;
    private float3 _headWas;
    private floatQ _headTurnWas = floatQ.Identity;

    public SlimeVrDriver() : this(SlimeVrBatteryFeed.ServerPort) { }

    internal SlimeVrDriver(int batteryPort) => _batteries = new SlimeVrBatteryFeed(batteryPort);

    public int UpdateOrder => 120;
    public BodyTrackingSource Source => BodyTrackingSource.SlimeVR;
    public BodyTrackingState State { get; private set; } = BodyTrackingState.Off;
    public int TrackedCount { get; private set; }
    public string? Error { get; private set; }

    public void RegisterInputs(InputInterface inputInterface) => _input = inputInterface;

    public void UpdateInputs(float deltaTime)
    {
        var input = _input;
        if (input == null)
            return;
        if (!EngineSettings.SlimeVrTrackingEnabled)
        {
            if (State != BodyTrackingState.Off)
                Shutdown();
            return;
        }
        string address = EngineSettings.SlimeVrServerAddress;
        int listenPort = EngineSettings.SlimeVrListenPort;
        int serverPort = EngineSettings.SlimeVrServerPort;
        if (_address != address || _listenPort != listenPort || _serverPort != serverPort)
        {
            Stop();
            _address = address;
            _listenPort = listenPort;
            _serverPort = serverPort;
            _server = SlimeVrProtocol.TryServer(address, out var parsed) ? parsed : null;
        }
        if (_server == null || listenPort is < 1 or > 65535 || serverPort is < 1 or > 65535
            || (IPAddress.IsLoopback(_server) && listenPort == serverPort))
        {
            State = BodyTrackingState.Error;
            Error = "Use a local IPv4 server address and valid ports; this-machine send and receive ports must differ.";
            return;
        }
        if (!input.IsVRActive)
        {
            if (_wasVr || _listener != null)
                Stop();
            _wasVr = false;
            State = BodyTrackingState.WaitingForVR;
            return;
        }
        _wasVr = true;
        long now = Environment.TickCount64;
        if (_listener == null && now >= _retryAt)
            Start(now);
        if (_listener == null)
            return;

        lock (_gate)
            _incoming.CopyTo(_frame);
        Align(input.GetBodyNode(BodyNode.Head), now, deltaTime);
        int tracked = 0;
        for (int i = 0; i < _devices.Length; i++)
        {
            var pose = _frame.Poses[i];
            if (!pose.Live(now))
            {
                // a dead sender must not leave a frozen tracker driving the avatar - xlinka
                _devices[i]?.SetOffline();
                continue;
            }
            var device = _devices[i] ??= CreateDevice(input, i);
            device.TrackingSpace = input.GlobalTrackingSpace;
            device.IsDeviceActive = true;
            device.SetPose(_align.Position(pose.Position), _align.Rotation(pose.Rotation), 1f);
            float level = _batteries.Level(i, now);
            if (device.BatteryLevel != level)
                device.Battery = BatteryState.Of(level);
            tracked++;
        }
        TrackedCount = tracked;
        if (tracked > 0)
            _batteries.Run(_server);
        SendFeedback(input, now);
        Error = _sender?.LastError is { Length: > 0 } sendError ? sendError : null;
        State = Error != null ? BodyTrackingState.Error
            : tracked > 0 ? BodyTrackingState.Tracking : BodyTrackingState.WaitingForTrackers;
    }

    // the sender's own head lines its space up with ours, so trackers land right even when the sender takes its
    // headset from somewhere else than this game. a sender that never sends its head is taken as already in our space,
    // a lost headset keeps the last alignment - xlinka
    private void Align(ITrackedDevice? head, long now, float delta)
    {
        bool headLive = head is { IsDeviceActive: true, IsTracking: true }
            && SlimeVrProtocol.Finite(head.RawPosition) && SlimeVrProtocol.ValidRotation(head.RawRotation);
        ref var sent = ref _frame.Head;
        if (_frame.HeadTurns != _seenTurns)
        {
            _seenTurns = _frame.HeadTurns;
            if (headLive && sent.HasRotation)
                _align.HeadTurn(SlimeVrProtocol.Yaw(sent.Rotation), SlimeVrProtocol.Yaw(head!.RawRotation),
                    _frame.HeadTurnGap <= SlimeVrFrame.TurnStreamMilliseconds, now);
        }
        _align.Step(delta, now);
        if (!headLive || !sent.PositionLive(now) || sent.PositionAt == _sampledAt)
            return;
        _sampledAt = sent.PositionAt;
        // a fast head counts for less, the sender's head is a little behind ours
        float weight = 1f;
        if (_headAt >= 0 && now > _headAt)
        {
            float seconds = (now - _headAt) / 1000f;
            float turn = 2f * MathF.Acos(MathF.Min(1f, MathF.Abs(Dot(head!.RawRotation, _headTurnWas)))) / seconds;
            float move = (head.RawPosition - _headWas).Length / seconds;
            weight = 1f / (1f + turn * turn + move * move / 0.09f);
        }
        _headAt = now;
        _headWas = head!.RawPosition;
        _headTurnWas = head.RawRotation;
        _align.Sample(sent.Position, head.RawPosition, head.RawRotation, weight, now);
    }

    private static float Dot(floatQ a, floatQ b) => a.x * b.x + a.y * b.y + a.z * b.z + a.w * b.w;

    private static TrackerDevice CreateDevice(InputInterface input, int index)
    {
        var device = new TrackerDevice
        {
            SuggestedRole = SlimeVrProtocol.Role(index),
            CorrespondingBodyNode = BodyNode.NONE,
            Priority = 80,
        };
        device.SetIdentity(TrackerFamilies.SlimeVrPrefix + (index + 1));
        input.RegisterInputDevice(device, "SlimeVR " + device.SuggestedRole);
        return device;
    }

    private void Start(long now)
    {
        _retryAt = now + 5000;
        int generation = _generation;
        IPAddress server = _server!;
        // own addresses read off the frame, till then loopback on both sides still matches
        Volatile.Write(ref _own, null);
        _ = Task.Run(() =>
        {
            var own = SlimeVrProtocol.OwnAddresses();
            lock (_gate)
            {
                if (generation == _generation)
                    Volatile.Write(ref _own, own);
            }
        });
        // open to the local network, the sender check below is the gate. a server on this machine may send from its
        // network address rather than loopback
        var listener = new OscListener("SlimeVR", _listenPort, (IPAddress sender, string address, ReadOnlySpan<float> values) =>
        {
            if (!SlimeVrProtocol.SameSender(sender, server, Volatile.Read(ref _own)))
                return;
            lock (_gate)
            {
                if (generation == _generation)
                    _incoming.Receive(address, values, Environment.TickCount64);
            }
        }, localNetwork: true);
        if (!listener.TryStart(out var error))
        {
            listener.Close();
            Failed(error);
            return;
        }
        var sender = UdpSender.Open(new IPEndPoint(server, _serverPort), 0, allowBroadcast: false, out error);
        if (sender == null)
        {
            listener.Close();
            lock (_gate)
            {
                _generation++;
                _incoming.Clear();
            }
            Failed(error);
            return;
        }
        _listener = listener;
        _sender = sender;
        Error = null;
        State = BodyTrackingState.WaitingForTrackers;
        LumoraLogger.Log($"SlimeVR: listening on port {_listenPort}, feedback on port {_serverPort}");
    }

    private void Failed(string? error)
    {
        if (Error != error)
            LumoraLogger.Warn($"SlimeVR: {error}; retrying while enabled");
        Error = error ?? "Could not start the tracker connection.";
        State = BodyTrackingState.Error;
    }

    private void SendFeedback(InputInterface input, long now)
    {
        var sender = _sender;
        if (sender == null || now < _feedbackAt || _feedbackDrain is { IsCompleted: false })
            return;
        _feedbackAt = now + 16;
        _feedback.Clear();
        AddFeedback(input.GetBodyNode(BodyNode.Head), "/tracking/vrsystem/head/pose");
        AddFeedback(input.GetBodyNode(BodyNode.LeftController), "/tracking/vrsystem/leftwrist/pose");
        AddFeedback(input.GetBodyNode(BodyNode.RightController), "/tracking/vrsystem/rightwrist/pose");
        if (_feedback.Count != 0 && sender.TrySend(new OscBundle(1, _feedback).ToBytes()))
            _feedbackDrain = sender.WhenSent();
    }

    private void AddFeedback(ITrackedDevice? device, string address)
    {
        if (device is not { IsDeviceActive: true, IsTracking: true }
            || !SlimeVrProtocol.Finite(device.RawPosition) || !SlimeVrProtocol.ValidRotation(device.RawRotation))
            return;
        // these are physical tracking-space poses, using avatar bones here feeds IK back into itself - xlinka
        _feedback.Add(SlimeVrProtocol.Pose(address, device.RawPosition, device.RawRotation));
    }

    private void Stop()
    {
        lock (_gate)
        {
            _generation++;
            _incoming.Clear();
        }
        _batteries.Stop();
        _listener?.Close();
        _listener = null;
        _sender?.Dispose();
        _sender = null;
        _feedbackDrain = null;
        _feedback.Clear();
        _frame.Clear();
        foreach (var device in _devices)
            device?.SetOffline();
        TrackedCount = 0;
        Error = null;
        _retryAt = _feedbackAt = 0;
        _seenTurns = 0;
        _sampledAt = _headAt = -1;
        _align.Reset();
        Volatile.Write(ref _own, null);
    }

    public void Shutdown()
    {
        Stop();
        _wasVr = false;
        State = BodyTrackingState.Off;
    }
}
