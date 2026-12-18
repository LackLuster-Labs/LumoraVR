// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.IO;
using System.IO.MemoryMappedFiles;
using Lumora.Core;
using Lumora.Core.Input;
using LumoraLogger = Lumora.Core.Logging.Logger;

namespace Lumora.Source.Godot.Input.Drivers;

// face and eyes of a headset connected through Virtual Desktop, under its own OpenXR runtime and SteamVR alike. only ever
// reads the shared block: no port, no runtime, nothing started. its update event is left alone, a wait would take the
// signal away from VRCFaceTracking
public sealed class VirtualDesktopFaceDriver : IInputDriver, IFaceSource
{
    private const string SharedName = "VirtualDesktop.BodyState";
    private const float RetrySeconds = 3f;
    // a worn headset never sends the same numbers twice, a block that stopped changing was left behind
    private const long LiveForMs = 2000;

    private readonly string _name;
    private readonly byte[] _block = new byte[VirtualDesktopFaceData.Size];
    private readonly byte[] _last = new byte[VirtualDesktopFaceData.Size];
    private readonly VirtualDesktopFaceData _data = new();
    private EyeReading _reading = EyeReading.Open;
    private InputInterface? _input;
    private MemoryMappedFile? _file;
    private MemoryMappedViewAccessor? _view;
    private bool _seen;
    private long _changedAt;
    private float _retry;
    private bool _eyesLive, _mouthLive;

    public VirtualDesktopFaceDriver(string name = SharedName) => _name = name;

    public int UpdateOrder => 105;
    public FaceSourceKind Kind => FaceSourceKind.VirtualDesktop;
    public int Port => 0;

    public FaceSourceState State => !EngineSettings.VirtualDesktopFace ? FaceSourceState.Off
        : _changedAt != 0 && (_data.HasFace || _data.HasEyes) ? FaceSourceState.Receiving : FaceSourceState.Waiting;

    public static bool ShouldRegister() => OperatingSystem.IsWindows() && !WinePlatform.IsWine;

    public void RegisterInputs(InputInterface inputInterface) => _input = inputInterface;

    public void UpdateInputs(float deltaTime)
    {
        var input = _input;
        if (input == null)
            return;
        // without a headset in this game the block can belong to another one the person is playing
        if (!EngineSettings.VirtualDesktopFace || !input.IsVRActive)
        {
            if (_view != null)
                Close(input);
            return;
        }
        if (_view == null)
        {
            _retry -= deltaTime;
            if (_retry > 0f)
                return;
            _retry = RetrySeconds;
            if (!TryOpen())
                return;
        }

        long now = Environment.TickCount64;
        _view!.ReadArray(0, _block, 0, _block.Length);
        if (!_block.AsSpan().SequenceEqual(_last))
        {
            _block.CopyTo(_last, 0);
            if (_seen)
                _changedAt = now;
            _seen = true;
            _data.Read(_block, now);
        }
        if (_changedAt != 0 && now - _changedAt > LiveForMs)
        {
            _changedAt = 0;
            _data.Clear();
        }
        bool live = _changedAt != 0;
        Eyes(input.HeadDevice, live && _data.HasEyes, now);
        Mouth(input.MouthDevice, live && _data.HasFace);
    }

    private void Eyes(HeadDevice? head, bool has, long now)
    {
        bool eyes = has && head != null && head.TakeEyes(this, HeadDevice.RankEyeTracker);
        if (eyes)
        {
            _data.WriteEyes(ref _reading, now);
            head!.WriteEyes(this, in _reading);
        }
        else
        {
            head?.ReleaseEyes(this);
        }
        if (eyes == _eyesLive)
            return;
        _eyesLive = eyes;
        LumoraLogger.Log(eyes ? "VirtualDesktopFace: eyes live" : "VirtualDesktopFace: eye tracking stopped");
    }

    private void Mouth(MouthDevice? mouth, bool has)
    {
        bool lips = has && mouth != null && mouth.TakeMouth(this, MouthDevice.RankHeadsetRuntime);
        if (lips)
            _data.WriteMouth(mouth!);
        else
            mouth?.ReleaseMouth(this);
        if (lips == _mouthLive)
            return;
        _mouthLive = lips;
        LumoraLogger.Log(lips ? "VirtualDesktopFace: face live" : "VirtualDesktopFace: face tracking stopped");
    }

    private bool TryOpen()
    {
        try
        {
            if (!OperatingSystem.IsWindows())
                return false;
            _file = MemoryMappedFile.OpenExisting(_name, MemoryMappedFileRights.Read);
            _view = _file.CreateViewAccessor(0, VirtualDesktopFaceData.Size, MemoryMappedFileAccess.Read);
            LumoraLogger.Log("VirtualDesktopFace: the streamer is running, reading its face and eyes");
            return true;
        }
        catch (Exception ex) when (ex is FileNotFoundException or IOException or UnauthorizedAccessException)
        {
            // not running, or not yet
            _file?.Dispose();
            _file = null;
            return false;
        }
    }

    private void Close(InputInterface input)
    {
        _view?.Dispose();
        _view = null;
        _file?.Dispose();
        _file = null;
        _seen = false;
        _changedAt = 0;
        _retry = 0f;
        _data.Clear();
        Eyes(input.HeadDevice, false, 0);
        Mouth(input.MouthDevice, false);
    }
}
