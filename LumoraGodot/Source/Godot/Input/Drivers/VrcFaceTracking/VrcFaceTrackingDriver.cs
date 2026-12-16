// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using Lumora.Core;
using Lumora.Core.Input;
using LumoraLogger = Lumora.Core.Logging.Logger;

namespace Lumora.Source.Godot.Input.Drivers;

public sealed class VrcFaceTrackingDriver : IInputDriver, IFaceSource
{
    private readonly object _gate = new();
    private readonly VrcFaceTrackingData _incoming = new();
    private readonly VrcFaceTrackingData _frame = new();
    private InputInterface? _input;
    private OscListener? _listener;
    private VrcFaceTrackingQuery? _query;
    private int _port;
    private int _generation;
    private float _retry;
    private bool _toldBusy;
    private bool _eyesLive;
    private bool _mouthLive;
    private bool _enabled;
    private int _senderGeneration;

    public int UpdateOrder => 110;

    public FaceSourceKind Kind => FaceSourceKind.VrcFaceTracking;
    public int Port => EngineSettings.VrcFaceTrackingPort;
    public FaceSourceState State => !EngineSettings.VrcFaceTracking ? FaceSourceState.Off
        : _toldBusy && _listener == null ? FaceSourceState.PortTaken
        : _eyesLive || _mouthLive ? FaceSourceState.Receiving : FaceSourceState.Waiting;

    public static bool ShouldRegister() => !global::Godot.OS.HasFeature("android");
    public void RegisterInputs(InputInterface inputInterface) => _input = inputInterface;

    public void UpdateInputs(float deltaTime)
    {
        var input = _input;
        if (input == null)
            return;
        if (!EngineSettings.VrcFaceTracking)
        {
            if (_enabled)
                Shutdown();
            _enabled = false;
            return;
        }
        _enabled = true;
        if (_port != EngineSettings.VrcFaceTrackingPort)
        {
            Shutdown();
            _port = EngineSettings.VrcFaceTrackingPort;
        }
        if (_listener == null)
        {
            _retry -= deltaTime;
            if (_retry <= 0f)
                Start();
            if (_listener == null)
                return;
        }

        bool senderAlive = _query?.SenderAlive == true;
        lock (_gate)
        {
            CheckSender();
            _incoming.CopyTo(_frame);
        }

        long now = Environment.TickCount64;
        var head = input.HeadDevice;
        bool eyes = _frame.TryReadEyes(now, senderAlive, out var reading)
            && head != null && head.TakeEyes(this, HeadDevice.RankExternalTracker);
        if (eyes)
            head!.WriteEyes(this, in reading);
        else
            head?.ReleaseEyes(this);
        if (eyes != _eyesLive)
        {
            _eyesLive = eyes;
            LumoraLogger.Log(eyes ? "VRCFaceTracking: eyes live" : "VRCFaceTracking: eye tracking stopped");
        }

        var mouth = input.MouthDevice;
        bool lips = _frame.MouthLive(now, senderAlive)
            && mouth != null && mouth.TakeMouth(this, MouthDevice.RankExternalTracker);
        if (lips)
            _frame.WriteMouth(mouth!);
        else
            mouth?.ReleaseMouth(this);
        if (lips != _mouthLive)
        {
            _mouthLive = lips;
            LumoraLogger.Log(lips ? "VRCFaceTracking: face live" : "VRCFaceTracking: face tracking stopped");
        }
    }

    private void Start()
    {
        _retry = 5f;
        int generation = _generation;
        var listener = new OscListener("VRCFaceTracking", _port, (address, values) =>
        {
            lock (_gate)
            {
                if (generation == _generation)
                {
                    CheckSender();
                    _incoming.Receive(address, values, Environment.TickCount64);
                }
            }
        });
        if (!listener.TryStart(out string? error))
        {
            listener.Close();
            if (!_toldBusy)
            {
                _toldBusy = true;
                LumoraLogger.Log($"VRCFaceTracking: {error}; retrying while enabled");
            }
            return;
        }
        _listener = listener;
        _toldBusy = false;
        _query = new VrcFaceTrackingQuery(_port, VrcFaceTrackingData.Parameters);
        _query.Start();
        LumoraLogger.Log($"VRCFaceTracking: listening on port {_port}, this machine only");
    }

    private void CheckSender()
    {
        int generation = _query?.SenderGeneration ?? 0;
        if (generation == _senderGeneration)
            return;
        // counts disconnects not recoveries, new samples can beat the discovery reply - xlinka
        _incoming.Clear();
        _senderGeneration = generation;
    }

    public void Shutdown()
    {
        lock (_gate)
        {
            _generation++;
            _incoming.Clear();
            _senderGeneration = 0;
        }
        _listener?.Close();
        _listener = null;
        _query?.Dispose();
        _query = null;
        _input?.HeadDevice?.ReleaseEyes(this);
        _input?.MouthDevice?.ReleaseMouth(this);
        _frame.Clear();
        _eyesLive = _mouthLive = false;
        _retry = 0f;
        _toldBusy = false;
    }
}
