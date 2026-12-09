// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using Godot;
using Lumora.Core;
using Lumora.Core.Input;
using Lumora.Core.Math;

namespace Lumora.Source.Godot.Input.Drivers;

public sealed class PicoMotionTrackerDriver : IInputDriver, IBodyTrackingDriver
{
    private static readonly StringName EnableMethod = new("set_pico_body_tracking_enabled");
    private static readonly StringName SupportedMethod = new("is_pico_body_tracking_supported");
    private static readonly StringName StatusMethod = new("get_pico_body_tracking_status");
    private static readonly StringName DefaultPose = new("default");
    private static readonly StringName[] Names =
    {
        new("/user/pico_body_tracking/role/waist"),
        new("/user/pico_body_tracking/role/left_foot"),
        new("/user/pico_body_tracking/role/right_foot"),
        new("/user/pico_body_tracking/role/left_knee"),
        new("/user/pico_body_tracking/role/right_knee"),
        new("/user/pico_body_tracking/role/left_elbow"),
        new("/user/pico_body_tracking/role/right_elbow"),
    };

    private readonly TrackerDevice?[] _devices = new TrackerDevice?[Names.Length];
    private InputInterface? _input;
    private XRInterface? _runtime;
    private bool _nativeEnabled;

    public int UpdateOrder => 10;
    public BodyTrackingSource Source => BodyTrackingSource.PicoMotionTrackers;
    public BodyTrackingState State { get; private set; }
    public int TrackedCount { get; private set; }
    public string? Error { get; private set; }

    public void RegisterInputs(InputInterface inputInterface) => _input = inputInterface;

    public void UpdateInputs(float deltaTime)
    {
        if (_input == null)
            return;

        if (!EngineSettings.PicoMotionTrackingEnabled || !_input.IsVRActive)
        {
            DisableNative();
            Offline();
            State = EngineSettings.PicoMotionTrackingEnabled ? BodyTrackingState.WaitingForVR : BodyTrackingState.Off;
            Error = null;
            return;
        }

        var runtime = XRServer.PrimaryInterface;
        if (runtime != _runtime)
        {
            DisableNative();
            Offline();
            _runtime = runtime;
        }

        if (!GodotObject.IsInstanceValid(_runtime) || !_runtime!.IsInitialized()
            || !_runtime.HasMethod(EnableMethod) || !_runtime.HasMethod(SupportedMethod)
            || !_runtime.Call(SupportedMethod).AsBool())
        {
            DisableNative();
            Offline();
            State = BodyTrackingState.Unsupported;
            Error = null;
            return;
        }

        if (!_nativeEnabled)
        {
            _runtime.Call(EnableMethod, true);
            _nativeEnabled = true;
        }

        Error = null;
        TrackedCount = 0;
        for (int i = 0; i < Names.Length; i++)
        {
            var pose = (XRServer.GetTracker(Names[i]) as XRPositionalTracker)?.GetPose(DefaultPose);
            if (pose == null || !pose.HasTrackingData || pose.TrackingConfidence == XRPose.TrackingConfidenceEnum.None)
            {
                _devices[i]?.SetOffline();
                continue;
            }

            var transform = pose.Transform;
            var origin = transform.Origin;
            var rotation = transform.Basis.GetRotationQuaternion();
            var position = new float3(origin.X, origin.Y, origin.Z);
            var orientation = new floatQ(rotation.X, rotation.Y, rotation.Z, rotation.W);
            if (!PicoMotionPose.TryNormalize(position, orientation, out orientation))
            {
                _devices[i]?.SetOffline();
                continue;
            }

            var device = _devices[i] ??= CreateDevice(i);
            device.TrackingSpace = _input.GlobalTrackingSpace;
            device.IsDeviceActive = true;
            device.SetPose(position, orientation, pose.TrackingConfidence == XRPose.TrackingConfidenceEnum.High ? 1f : 0.5f);
            TrackedCount++;
        }

        State = TrackedCount > 0 ? BodyTrackingState.Tracking : BodyTrackingState.WaitingForTrackers;
        if (_runtime.HasMethod(StatusMethod) && _runtime.Call(StatusMethod).AsInt32() == 3)
        {
            Offline();
            State = BodyTrackingState.Error;
            Error = "Pico body tracking could not read the trackers. Check pairing and calibration in the headset.";
        }
    }

    private TrackerDevice CreateDevice(int index)
    {
        string name = Names[index].ToString();
        var device = new TrackerDevice { SuggestedRole = TrackerRoles.FromRolePath(name), Priority = 85 };
        device.SetIdentity(name);
        _input!.RegisterInputDevice(device, "Pico_Tracker_" + device.PublicID[..Math.Min(device.PublicID.Length, 12)]);
        return device;
    }

    internal StringName? TrackerOf(ITrackedDevice device)
    {
        for (int i = 0; i < _devices.Length; i++)
            if (ReferenceEquals(device, _devices[i]) && _devices[i]!.IsDeviceActive && _devices[i]!.IsTracking)
                return Names[i];
        return null;
    }

    private void DisableNative()
    {
        if (_nativeEnabled && GodotObject.IsInstanceValid(_runtime) && _runtime!.HasMethod(EnableMethod))
            _runtime.Call(EnableMethod, false);
        _nativeEnabled = false;
    }

    private void Offline()
    {
        foreach (var device in _devices)
            device?.SetOffline();
        TrackedCount = 0;
    }

    public void Shutdown()
    {
        DisableNative();
        Offline();
        _runtime = null;
        State = BodyTrackingState.Off;
        Error = null;
    }
}
