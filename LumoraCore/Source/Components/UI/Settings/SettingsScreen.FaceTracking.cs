// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using Helio.UI.Listing;
using Lumora.Core.Input;
using Lumora.Core.Localization;

namespace Lumora.Core.Components.UI;

public sealed partial class SettingsScreen
{
    private static readonly LocaleText InstantLabel = "Settings.General.EyeSpeed.Instant".AsLocale("Instant");

    private SettingsOpener? _babbleSource, _steamLinkSource, _vrcftSource, _pimaxSource;
    private ListingItem? _headsetSource, _viveSource, _virtualDesktopSource;

    private void BuildFaceTracking(string path)
    {
        if (Engine.IsHandheld)
            return;

        _entries.Add(path, new ListingCustom("eyepreview", KindEyePreview, "Settings.General.EyePreview".AsLocale("Eye Preview"))
        {
            DetailText = "Settings.General.EyePreview.Hint".AsLocale("What your tracker is sending right now. Still pupils and no numbers mean nothing is coming in"),
        });

        Header(path, "FaceTracking", "Settings.Devices.Section.FaceSources".AsLocale("Where it comes from"));
        // every headset build, on some headsets the tracker only shows up because foveated rendering uses it, ffs -xlinka
        _headsetSource = Toggle(path, "headseteyetracking", "Settings.General.HeadsetEyeTracking".AsLocale("Headset Eye Tracking"),
            () => EngineSettings.HeadsetEyeTracking, v => EngineSettings.HeadsetEyeTracking = v);
        if (OperatingSystem.IsWindows() && !Engine.IsWine)
            _virtualDesktopSource = Toggle(path, "virtualdesktopface", "Settings.General.VirtualDesktopFace".AsLocale("Virtual Desktop"),
                () => EngineSettings.VirtualDesktopFace, v => EngineSettings.VirtualDesktopFace = v);
        if (HasDesktopWindow)
        {
            _babbleSource = SwitchOpens(path, "babbletracking", "Settings.General.BabbleTracking".AsLocale("Babble"), default,
                () => EngineSettings.BabbleTracking, v => EngineSettings.BabbleTracking = v, null, inside =>
                _entries.Add(inside, new ListingTextField("babbleport", "Settings.General.BabblePort".AsLocale("Babble Port"))
                {
                    DetailText = "Settings.General.BabblePort.Hint".AsLocale("Match the port set in the Babble app"),
                    Placeholder = SettingsCatalog.DefaultBabblePort.ToString(),
                    MaxLength = 5,
                    Read = () => EngineSettings.BabblePort.ToString(),
                    Write = text => WritePort(text, SettingsCatalog.DefaultBabblePort, port => EngineSettings.BabblePort = port),
                }));
            _steamLinkSource = SwitchOpens(path, "steamlinkface", "Settings.General.SteamLinkFace".AsLocale("Steam Link"), default,
                () => EngineSettings.SteamLinkFace, v => EngineSettings.SteamLinkFace = v, null, inside =>
                _entries.Add(inside, new ListingTextField("steamlinkport", "Settings.General.SteamLinkPort".AsLocale("Steam Link Port"))
                {
                    DetailText = "Settings.General.SteamLinkPort.Hint".AsLocale("Match the Custom OSC port in SteamVR's Steam Link settings"),
                    Placeholder = SettingsCatalog.DefaultSteamLinkPort.ToString(),
                    MaxLength = 5,
                    Read = () => EngineSettings.SteamLinkPort.ToString(),
                    Write = text => WritePort(text, SettingsCatalog.DefaultSteamLinkPort, port => EngineSettings.SteamLinkPort = port),
                }));
            _vrcftSource = SwitchOpens(path, "vrcfacetracking", "Settings.General.VrcFaceTracking".AsLocale("VRCFaceTracking"), default,
                () => EngineSettings.VrcFaceTracking, v => EngineSettings.VrcFaceTracking = v, null, inside =>
                _entries.Add(inside, new ListingTextField("vrcfacetrackingport", "Settings.General.VrcFaceTrackingPort".AsLocale("VRCFaceTracking Port"))
                {
                    DetailText = "Settings.General.VrcFaceTrackingPort.Hint".AsLocale("Match the destination port in VRCFaceTracking"),
                    Placeholder = SettingsCatalog.DefaultVrcFaceTrackingPort.ToString(),
                    MaxLength = 5,
                    Read = () => EngineSettings.VrcFaceTrackingPort.ToString(),
                    Write = text => WritePort(text, SettingsCatalog.DefaultVrcFaceTrackingPort, port => EngineSettings.VrcFaceTrackingPort = port),
                }));
        }
        if (OperatingSystem.IsWindows() && !Engine.IsWine)
        {
            _pimaxSource = SwitchOpens(path, "pimaxeyes", "Settings.General.PimaxEyes".AsLocale("Pimax Dream Air Eyes"), default,
                () => EngineSettings.PimaxEyes != EngineSettings.PimaxEyeSource.Off,
                on => EngineSettings.PimaxEyes = on ? EngineSettings.PimaxEyeSource.PimaxPlay : EngineSettings.PimaxEyeSource.Off, null, BuildPimaxSource);
            _viveSource = Toggle(path, "sranipaltracking", "Settings.General.SRanipalTracking".AsLocale("VIVE Eye and Lip"),
                () => EngineSettings.SRanipalTracking, v => EngineSettings.SRanipalTracking = v);
        }

        Header(path, "Feel", "Settings.Devices.Section.Feel".AsLocale("How it feels"));
        // applied before eye data goes out, so other users see it too
        Slider(path, "eyespeed", "Settings.General.EyeSpeed".AsLocale("Eye Speed"), SettingsCatalog.EyeSpeed,
            () => EngineSettings.EyeSpeed, v => EngineSettings.EyeSpeed = v, DescribeSpeed).DetailText =
            "Settings.General.EyeSpeed.Hint".AsLocale("How quickly your avatar's eyes follow your tracker, for everyone who sees you. Lower calms a jittery tracker");
        Slider(path, "blinkspeed", "Settings.General.BlinkSpeed".AsLocale("Blink Speed"), SettingsCatalog.BlinkSpeed,
            () => EngineSettings.BlinkSpeed, v => EngineSettings.BlinkSpeed = v, DescribeSpeed).DetailText =
            "Settings.General.BlinkSpeed.Hint".AsLocale("How quickly your eyelids follow. Lower smooths fluttering lids, too low and quick blinks stop closing all the way");
        RefreshFaceSources();
    }

    private void BuildPimaxSource(string inside)
    {
        // which of the two sources to use, the switch above turns both off
        _entries.Add(inside, new ListingChoice("pimaxeyesfrom", "Settings.Devices.Face.PimaxFrom".AsLocale("Take them from"))
        {
            Options = new[] { "Pimax Play (OSC)", "DreamAirTracking" },
            Read = () => (int)EngineSettings.PimaxEyes - 1,
            Write = index => EngineSettings.PimaxEyes = (EngineSettings.PimaxEyeSource)(index + 1),
        });
        _entries.Add(inside, new ListingTextField("pimaxeyeport", "Settings.General.PimaxEyePort".AsLocale("Pimax Eye Port"))
        {
            DetailText = "Settings.General.PimaxEyePort.Hint".AsLocale("Leave blank for Pimax Play on 9000 or DreamAirTracking on 9400. Only accepts data from this PC"),
            Placeholder = "Settings.Interface.FontAuto".AsLocale("Automatic").Resolve(),
            MaxLength = 5,
            Read = () => EngineSettings.PimaxEyePort == 0 ? string.Empty : EngineSettings.PimaxEyePort.ToString(),
            Write = text => WritePort(text, 0, port => EngineSettings.PimaxEyePort = port),
        });
    }

    private readonly Dictionary<FaceSourceKind, (FaceSourceState State, int Port, object? Eyes, object? Mouth, string Language)> _faceSaid = new();

    private void RefreshFaceSources()
    {
        Say(_headsetSource, FaceSourceKind.Headset);
        Say(_virtualDesktopSource, FaceSourceKind.VirtualDesktop);
        Say(_babbleSource, FaceSourceKind.Babble);
        Say(_steamLinkSource, FaceSourceKind.SteamLink);
        Say(_vrcftSource, FaceSourceKind.VrcFaceTracking);
        Say(_pimaxSource, FaceSourceKind.Pimax);
        Say(_viveSource, FaceSourceKind.Vive);
    }

    private static LocaleText WhatIs(FaceSourceKind kind) => kind switch
    {
        FaceSourceKind.VirtualDesktop => "Settings.General.VirtualDesktopFace.Hint".AsLocale("Face and eyes from your headset through Virtual Desktop. In its Streaming tab turn on Forward tracking data to PC"),
        FaceSourceKind.Babble => "Settings.General.BabbleTracking.Hint".AsLocale("From the Babble app, or its runtime on a Steam Frame"),
        FaceSourceKind.SteamLink => "Settings.General.SteamLinkFace.Hint".AsLocale("From Steam Link in VR. Needs OSC port Custom in SteamVR"),
        FaceSourceKind.VrcFaceTracking => "Settings.General.VrcFaceTracking.Hint".AsLocale("Enable this before starting VRCFaceTracking. Restart VRCFaceTracking if no tracking appears"),
        FaceSourceKind.Pimax => "Settings.General.PimaxEyes.Hint".AsLocale("For Pimax Play, enable Eye Tracking Data OSC Transmission. Leave off for OpenXR or the VRCFaceTracking module"),
        FaceSourceKind.Vive when FaceTrackingHolder.SRanipal != null => "Settings.General.SRanipalTracking.HeldByLayer".AsLocale("Eye and lip come through HTC's facial tracking OpenXR layer, which runs SRanipal inside every VR game"),
        FaceSourceKind.Vive => "Settings.General.SRanipalTracking.Hint".AsLocale("Through the SRanipal runtime, which may ask for admin rights on start"),
        _ => "Settings.General.HeadsetEyeTracking.Hint".AsLocale("Your avatar's eyes follow your headset's eye tracker, the one foveated rendering uses. Off, they move on their own"),
    };

    // off shows what it is, on shows how its doing, on with nothing coming in shows both
    private void Say(ListingItem? row, FaceSourceKind kind)
    {
        if (row == null)
            return;
        var input = Engine.Current?.InputInterface;
        var source = input?.FaceSource(kind);
        var state = source?.State ?? FaceSourceState.Off;
        int port = source?.Port ?? 0;
        var now = (state, port, input?.HeadDevice?.EyeOwner, input?.MouthDevice?.Owner, LocaleManager.CurrentLocale);
        if (_faceSaid.TryGetValue(kind, out var said) && said == now)
            return;
        _faceSaid[kind] = now;
        row.Detail = state switch
        {
            FaceSourceState.Receiving => FaceWords.Receiving(source!, port),
            FaceSourceState.PortTaken => "Settings.Devices.Face.PortTaken".AsLocale("Another program holds port {0}", port).Resolve(),
            FaceSourceState.Unavailable => "Settings.Devices.Face.Unavailable".AsLocale("Your headset or its software doesn't offer it").Resolve(),
            FaceSourceState.Waiting when port > 0 => "Settings.Devices.Face.Waiting".AsLocale("Listening on port {0}, nothing has come in yet. {1}", port, WhatIs(kind).Resolve()).Resolve(),
            _ => WhatIs(kind).Resolve(),
        };
    }

    private static string DescribeSpeed(float value) => value >= 0.995f ? InstantLabel.Resolve() : $"{value * 100f:0}%";
}
