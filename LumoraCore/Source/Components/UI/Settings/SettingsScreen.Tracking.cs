// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using Helio.UI.Listing;
using Lumora.Core.Components.Avatar;
using Lumora.Core.Input;
using Lumora.Core.Localization;

namespace Lumora.Core.Components.UI;

public sealed partial class SettingsScreen
{
    private ListingItem? _trackerCalibration;
    private ListingAction? _trackerReset;
    private SettingsOpener? _picoSource;
    private SettingsOpener? _slimeSource;
    private bool _trackerStored;
    private long _trackerStoreSeen = -1;
    private bool _trackerResetDone;
    private bool _trackerCalibrationActive;
    private bool _trackerCalibrationReady;
    private string _trackerCalibrationReason = string.Empty;
    private string _trackerCalibrationLanguage = string.Empty;
    private bool _trackerOneFoot;
    private World? _trackerCalibrationWorld;
    private int _trackerCalibrationRequest;

    internal string CalibrationWords { get; private set; } = string.Empty;
    internal string CalibrationButton { get; private set; } = string.Empty;
    internal bool CanCalibrate { get; private set; }
    internal void PressCalibrate() => ChangeTrackerCalibration();

    private void BuildBodyTracking(string path)
    {
        // the tracker board stands in for the calibration row, this label is what search finds it by
        _trackerCalibration = _entries.Add(path, new ListingCustom("trackercalibration", KindTrackerBoard,
            "Settings.Tracking.Calibration".AsLocale("Fit trackers to your avatar")));

        Header(path, "BodyTracking", "Settings.Devices.Section.Sources".AsLocale("Where they come from"));
        _slimeSource = SwitchOpens(path, "slimevrtracking", "Settings.Tracking.SlimeVR".AsLocale("SlimeVR OSC"), default,
            () => EngineSettings.SlimeVrTrackingEnabled, v => EngineSettings.SlimeVrTrackingEnabled = v, null, BuildSlimeSource);
        _picoSource = SwitchOpens(path, "picomotiontracking", "Settings.Tracking.Pico".AsLocale("Pico Motion Trackers"), default,
            () => EngineSettings.PicoMotionTrackingEnabled, v => EngineSettings.PicoMotionTrackingEnabled = v, null, BuildPicoSource);

        Header(path, "Calibration", "Settings.Devices.Section.Calibration".AsLocale("Calibration"));
        _trackerReset = _entries.Add(path, new ListingAction("trackercalibrationreset",
            "Settings.Tracking.Reset".AsLocale("Reset calibration"))
        {
            Invoke = ResetTrackerCalibration,
            ButtonLabel = "Settings.Tracking.ResetButton".AsLocale("Reset"),
            Destructive = true,
        });
        RefreshBodyTracking(force: true);
        RefreshSources();
    }

    private void BuildPicoSource(string inside)
        => _entries.Add(inside, new ListingLabel("picomotionstatus", "Settings.Devices.Source.Setup".AsLocale("Setting it up"),
            () => "Settings.Tracking.Pico.Hint".AsLocale("Use the body tracking set up on your Pico headset. Pair and calibrate the trackers in Pico first").Resolve())
        {
            Kind = KindProse,
        });

    private void BuildSlimeSource(string inside)
    {
        _entries.Add(inside, new ListingLabel("slimevrstatus", "Settings.Devices.Source.Setup".AsLocale("Setting it up"),
            () => "Settings.Tracking.SlimeVR.Hint".AsLocale("Enable OSC tracker output in SlimeVR Server and do a full reset there before calibrating your avatar here").Resolve())
        {
            Kind = KindProse,
        });
        _entries.Add(inside, new ListingTextField("slimevrserver", "Settings.Tracking.SlimeVRServer".AsLocale("SlimeVR server IP"))
        {
            DetailText = "Settings.Tracking.SlimeVRServer.Hint".AsLocale("The computer running SlimeVR Server. Use its local IPv4 address on standalone headsets, or 127.0.0.1 on the same PC"),
            Placeholder = SettingsCatalog.DefaultSlimeVrServerAddress,
            MaxLength = 15,
            Read = () => EngineSettings.SlimeVrServerAddress,
            Write = text => EngineSettings.SlimeVrServerAddress = text,
        });
        _entries.Add(inside, new ListingTextField("slimevrlistenport", "Settings.Tracking.SlimeVRListenPort".AsLocale("Lumora receive port"))
        {
            DetailText = "Settings.Tracking.SlimeVRListenPort.Hint".AsLocale("In SlimeVR's OSC settings, send to this device's IP and this port. Default: 9000"),
            Placeholder = SettingsCatalog.DefaultSlimeVrListenPort.ToString(),
            MaxLength = 5,
            Read = () => EngineSettings.SlimeVrListenPort.ToString(),
            Write = text => WritePort(text, SettingsCatalog.DefaultSlimeVrListenPort, port => EngineSettings.SlimeVrListenPort = port),
        });
        _entries.Add(inside, new ListingTextField("slimevrserverport", "Settings.Tracking.SlimeVRServerPort".AsLocale("SlimeVR receive port"))
        {
            DetailText = "Settings.Tracking.SlimeVRServerPort.Hint".AsLocale("Match SlimeVR's OSC input port for head and hand feedback. Default: 9001"),
            Placeholder = SettingsCatalog.DefaultSlimeVrServerPort.ToString(),
            MaxLength = 5,
            Read = () => EngineSettings.SlimeVrServerPort.ToString(),
            Write = text => WritePort(text, SettingsCatalog.DefaultSlimeVrServerPort, port => EngineSettings.SlimeVrServerPort = port),
        });
    }

    private void RefreshSources()
    {
        Say(_slimeSource, BodyTrackingSource.SlimeVR, EngineSettings.SlimeVrTrackingEnabled, ref _slimeSaid);
        Say(_picoSource, BodyTrackingSource.PicoMotionTrackers, EngineSettings.PicoMotionTrackingEnabled, ref _picoSaid);
        RefreshFaceSources();
    }

    private (bool On, BodyTrackingState State, int Count, string? Error, string? Language) _slimeSaid, _picoSaid;

    private static void Say(SettingsOpener? row, BodyTrackingSource source, bool on, ref (bool, BodyTrackingState, int, string?, string?) said)
    {
        if (row == null)
            return;
        var driver = Engine.Current?.InputInterface?.GetBodyTrackingDriver(source);
        var now = (on, driver?.State ?? BodyTrackingState.Unsupported, driver?.TrackedCount ?? 0, driver?.Error, (string?)LocaleManager.CurrentLocale);
        if (said == now)
            return;
        said = now;
        row.Detail = on ? DescribeBodyTracking(source, true)
            : source == BodyTrackingSource.SlimeVR
                ? "Settings.Devices.Source.SlimeVR".AsLocale("Trackers from SlimeVR Server, on this PC or your network").Resolve()
                : "Settings.Devices.Source.Pico".AsLocale("The trackers paired with your Pico headset").Resolve();
    }

    private static string DescribeBodyTracking(BodyTrackingSource source, bool enabled)
    {
        if (!enabled)
            return OffLabel.Resolve();
        var driver = Engine.Current?.InputInterface?.GetBodyTrackingDriver(source);
        var state = driver?.State ?? BodyTrackingState.Unsupported;
        return state switch
        {
            BodyTrackingState.Off => OffLabel.Resolve(),
            BodyTrackingState.WaitingForVR => "Settings.Tracking.WaitingForVR".AsLocale("Waiting for VR").Resolve(),
            BodyTrackingState.Unsupported => "Settings.Tracking.Unsupported".AsLocale("Unavailable on this device or build").Resolve(),
            BodyTrackingState.WaitingForTrackers => "Settings.Tracking.WaitingForTrackers".AsLocale("Waiting for tracking data").Resolve(),
            BodyTrackingState.Tracking when source == BodyTrackingSource.SlimeVR
                => "Settings.Tracking.Receiving".AsLocale("Receiving {0} trackers", driver!.TrackedCount).Resolve(),
            BodyTrackingState.Tracking => "Settings.Tracking.Tracking".AsLocale("Tracking {0} body points", driver!.TrackedCount).Resolve(),
            BodyTrackingState.Error when !string.IsNullOrWhiteSpace(driver?.Error)
                => "Settings.Tracking.ErrorDetail".AsLocale("Tracking error: {0}", driver!.Error!).Resolve(),
            _ => "Settings.Tracking.Error".AsLocale("Tracking could not start").Resolve(),
        };
    }

    private void RefreshBodyTracking(bool force = false)
    {
        RefreshTrackerReset(force);
        if (_trackerCalibration == null)
            return;
        var world = Engine.Current?.WorldManager?.FocusedWorld;
        if (_trackerCalibrationWorld is { } pending && (pending.IsDisposed || pending != world))
        {
            _trackerCalibrationWorld = null;
            _trackerCalibrationRequest++;
            force = true;
        }
        bool active = world is { IsDisposed: false } && TrackerCalibration.FindActive(world) != null;
        string reason = "Settings.Tracking.NeedsWorld".AsLocale("Join a world to calibrate your avatar.").Resolve();
        bool ready = world is { IsDisposed: false } && TrackerCalibration.TrackersReady(out reason);
        string language = LocaleManager.CurrentLocale;
        bool oneFoot = OneFootOnly();
        if (!force && active == _trackerCalibrationActive && ready == _trackerCalibrationReady
            && reason == _trackerCalibrationReason && oneFoot == _trackerOneFoot && language == _trackerCalibrationLanguage)
            return;
        _trackerCalibrationLanguage = language;
        _trackerOneFoot = oneFoot;
        _trackerCalibrationActive = active;
        _trackerCalibrationReady = ready;
        _trackerCalibrationReason = reason;
        CanCalibrate = _trackerCalibrationWorld == null && (active || ready);
        CalibrationButton = (active
            ? "Settings.Tracking.Cancel".AsLocale("Cancel")
            : "Settings.Tracking.Calibrate".AsLocale("Calibrate")).Resolve();
        SayCalibration((active
            ? "Settings.Tracking.Calibration.Active".AsLocale("Follow the guides and press both triggers to finish, or cancel here.")
            : ready && oneFoot ? AvatarLocale.OneFoot
            : ready
                ? "Settings.Tracking.Calibration.Hint".AsLocale("Wear a humanoid avatar, then follow the calibration guides. Use one tracking source at a time")
                : reason).Resolve());
    }

    // the legs follow trackers as a pair, a lone foot looks set up and does nothing
    private static bool OneFootOnly()
    {
        if (Worn is not { } worn)
            return false;
        int feet = 0;
        var all = worn.All;
        for (int i = 0; i < all.Count; i++)
        {
            if (all[i].Place is BodyNode.LeftFoot or BodyNode.RightFoot && !all[i].SwitchedOff && !all[i].NeedsCalibration)
                feet++;
        }
        return feet == 1;
    }

    private void SayCalibration(string words)
    {
        CalibrationWords = words;
        TrackerBoardVersion++;
        _trackerCalibration!.Detail = words;
        _entries.Touch(_trackerCalibration);
    }

    // the stored fit can change under the page, a calibration finishing in the world writes one
    private void RefreshTrackerReset(bool force)
    {
        if (_trackerReset == null)
            return;
        long generation = TrackerMappingStore.Generation;
        if (!force && generation == _trackerStoreSeen)
            return;
        _trackerStoreSeen = generation;
        bool stored = TrackerCalibration.HasStored();
        if (!force && stored == _trackerStored)
            return;
        if (stored)
            _trackerResetDone = false;
        _trackerStored = stored;
        _trackerReset.Interactable = stored;
        _trackerReset.DetailText = stored
            ? "Settings.Tracking.Reset.Hint".AsLocale("Forget where your trackers sit on you, then calibrate again")
            : _trackerResetDone
                ? "Settings.Tracking.Reset.Done".AsLocale("Calibration reset. Your trackers move nothing until you calibrate again.")
                : "Settings.Tracking.Reset.None".AsLocale("Nothing calibrated yet.");
        _entries.Touch(_trackerReset);
    }

    private void ResetTrackerCalibration()
    {
        var world = Engine.Current?.WorldManager?.FocusedWorld;
        var uiWorld = World;
        void Done() => uiWorld?.RunSynchronously(() =>
        {
            if (IsDestroyed)
                return;
            _trackerResetDone = true;
            RefreshBodyTracking(force: true);
        });
        void Reset(World? on)
        {
            try
            {
                TrackerCalibration.ResetStored(on);
            }
            catch (Exception ex)
            {
                Logging.Logger.Warn($"Tracker calibration reset failed: {ex.GetType().Name}");
            }
            finally
            {
                Done();
            }
        }
        // a calibration running in the world is cancelled on its own thread first
        if (world is { IsDisposed: false } && !world.IsUserspace)
            world.RunSynchronously(() => Reset(world));
        else
            Reset(null);
    }

    private void ChangeTrackerCalibration()
    {
        if (_trackerCalibrationWorld != null)
            return;
        var world = Engine.Current?.WorldManager?.FocusedWorld;
        if (world == null || world.IsDisposed)
        {
            RefreshBodyTracking(force: true);
            return;
        }
        _trackerCalibrationWorld = world;
        int request = ++_trackerCalibrationRequest;
        var uiWorld = World;
        RefreshBodyTracking(force: true);
        // the settings live in userspace but calibration writes into the focused worlds avatar - xlinka
        world.RunSynchronously(() =>
        {
            string reason = string.Empty;
            bool started = false;
            try
            {
                if (IsDestroyed || request != _trackerCalibrationRequest)
                    return;
                if (world.IsDisposed || Engine.Current?.WorldManager?.FocusedWorld != world)
                    reason = "Settings.Tracking.WorldChanged".AsLocale("The active world changed. Try again.").Resolve();
                else if (TrackerCalibration.FindActive(world) is { } calibration)
                    calibration.Cancel();
                else
                    started = TrackerCalibration.TryBeginForLocalUser(world, out reason);
            }
            catch (Exception ex)
            {
                Logging.Logger.Warn($"Tracker calibration failed: {ex.GetType().Name}");
                reason = "Settings.Tracking.Calibration.Failed".AsLocale("Calibration could not start. Try again.").Resolve();
            }
            finally
            {
                uiWorld?.RunSynchronously(() =>
                {
                    if (IsDestroyed || request != _trackerCalibrationRequest)
                        return;
                    _trackerCalibrationWorld = null;
                    RefreshBodyTracking(force: true);
                    if (reason.Length > 0 && _trackerCalibration != null)
                        SayCalibration(reason);
                    if (started)
                        UserspaceDashboard.LocalInstance?.Close();
                });
            }
        });
    }
}
