// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Diagnostics;
using System.Threading.Tasks;
using Godot;
using Lumora.Core;
using Lumora.Core.Input;
using LumoraLogger = Lumora.Core.Logging.Logger;

namespace Lumora.Source.Godot.Input.Drivers;

// detects from runtime headset names and running processes till the user picks. never starts a runtime and with
// no hardware found tracking stays off - xlinka
public sealed class FaceTrackerDetect : IInputDriver
{
    private const float LookEverySeconds = 5f;
    private const string LeftHandTracker = "left_hand";

    private InputInterface? _input;
    private float _wait;
    private Task? _scan;
    private volatile bool _sawVive;
    private volatile bool _sawBabble;

    public int UpdateOrder => 99;

    public static bool ShouldRegister() => !OS.HasFeature("android");

    public void RegisterInputs(InputInterface inputInterface) => _input = inputInterface;

    public void UpdateInputs(float deltaTime)
    {
        _wait -= deltaTime;
        if (_wait > 0f)
            return;
        _wait = LookEverySeconds;

        if (_input?.IsVRActive == true)
            LookAtHeadset();

        // with HTC's facial layer in the game the face comes through the layer, the same switch covers both
        if (_sawVive && EngineSettings.SRanipalSeen())
            LumoraLogger.Log("Face tracking: VIVE Eye and Lip on, its runtime is running");
        if (_sawBabble && EngineSettings.BabbleSeen())
            LumoraLogger.Log("Face tracking: Babble on, its app is running");

        if (EngineSettings.FaceTrackersUndecided && _scan is not { IsCompleted: false })
            _scan = Task.Run(ScanPrograms);
    }

    private static void LookAtHeadset()
    {
        var xr = XRServer.FindInterface("OpenXR");
        if (xr == null || !xr.IsInitialized())
            return;
        string system = GodotVRDriver.ReadSystemInfo(xr, "OpenXRSystemName");
        string profile = (XRServer.GetTracker(LeftHandTracker) as XRPositionalTracker)?.Profile ?? string.Empty;
        if (FaceTrackerSigns.IsSteamFrame(system, profile))
        {
            // either may carry eye data, no way to tell until values arrive
            if (EngineSettings.BabbleSeen())
                LumoraLogger.Log("Face tracking: Babble on, this headset is a Steam Frame");
            if (EngineSettings.SteamLinkFaceSeen())
                LumoraLogger.Log("Face tracking: Steam Link on, this headset is a Steam Frame");
        }
        else if (FaceTrackerSigns.OverSteamLink(system) && EngineSettings.SteamLinkFaceSeen())
        {
            LumoraLogger.Log("Face tracking: Steam Link on, this headset streams over it");
        }
    }

    private void ScanPrograms()
    {
        Process[] running;
        try
        {
            running = Process.GetProcesses();
        }
        catch (Exception ex)
        {
            LumoraLogger.Warn($"FaceTrackerDetect: could not list programs ({ex.GetType().Name})");
            return;
        }
        foreach (var process in running)
        {
            try
            {
                string name = process.ProcessName;
                _sawVive |= OperatingSystem.IsWindows() && !Lumora.Core.Engine.IsWine && FaceTrackerSigns.IsViveRuntime(name);
                _sawBabble |= FaceTrackerSigns.IsBabbleApp(name);
            }
            catch (InvalidOperationException)
            {
                // process exited between the listing and the name read
            }
            finally
            {
                process.Dispose();
            }
        }
    }
}
