// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using Lumora.Core.Localization;

namespace Lumora.Core.Audio;

// Wine playback uses the Linux host monitor rather than Windows loopback devices - xlinka
public static class MachineAudioHint
{
    public enum Host
    {
        Windows,
        Linux,
        Other,
    }

    public static Host Current
    {
        get
        {
            if (Engine.IsMobilePlatform)
                return Host.Other;
            if (Engine.IsWine || OperatingSystem.IsLinux())
                return Host.Linux;
            return OperatingSystem.IsWindows() ? Host.Windows : Host.Other;
        }
    }

    public static LocaleText PickDevice(Host host) => host switch
    {
        Host.Windows => "Widget.Voice.PickDeviceNoLoopback".AsLocale(
            "Which device should the room hear? To share what this machine plays, turn on Stereo Mix in Windows sound settings or install a virtual audio cable."),
        Host.Linux => "Widget.Voice.PickDeviceNoMonitor".AsLocale(
            "Which device should the room hear? Sharing what this machine plays needs an output monitor from PipeWire or PulseAudio, and none was found."),
        _ => "Widget.Voice.PickDevice".AsLocale("Which device should the room hear?"),
    };

    // windows still goes by the names in the input list. on linux that list never shows a monitor, those live in the
    // stream picker
    // so it goes by whether any machine audio capture was found at all
    public static bool ShowsSettingsHint(Host host, bool listHasLoopback, IReadOnlyList<AudioInput>? inputs) => host switch
    {
        Host.Windows => !listHasLoopback,
        Host.Linux => !AnyMachineAudio(inputs),
        _ => false,
    };

    public static LocaleText SettingsHint(Host host) => host == Host.Linux
        ? "Settings.Audio.NoMonitor.Hint".AsLocale(
            "Streaming what this machine plays needs an output monitor from PipeWire or PulseAudio, and none was found")
        : "Settings.Audio.NoLoopback.Hint".AsLocale(
            "To stream what this machine plays, turn on Stereo Mix in Windows sound settings, or install a virtual audio cable");

    public static bool AnyMachineAudio(IReadOnlyList<AudioInput>? inputs)
    {
        if (inputs == null)
            return false;
        for (int i = 0; i < inputs.Count; i++)
        {
            if (inputs[i] != null && inputs[i].IsConnected && inputs[i].IsLoopback)
                return true;
        }
        return false;
    }
}
