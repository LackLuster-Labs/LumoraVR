// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using Lumora.Core.Localization;

namespace Lumora.Core.Input.Worn;

public static class WornNames
{
    // a streamed headset gives its bloody driver as the name, "SteamVR/OpenXR : lighthouse"
    public static string Headset(string? system)
    {
        string name = (system ?? string.Empty).Trim();
        int colon = name.LastIndexOf(':');
        bool driver = colon >= 0 || name.Contains("/OpenXR", StringComparison.OrdinalIgnoreCase);
        if (driver)
            name = name[(colon + 1)..].Trim();
        switch (name.ToLowerInvariant())
        {
            case "" or "none" or "openxr" or "vrlink" or "lighthouse" or "oculus" or "oculus_legacy" or "null":
                return "Settings.Devices.Headset".AsLocale("VR headset").Resolve();
            case "cv": return "Steam Frame";
        }
        return HeadsetIdentity.Classify(system, 0) switch
        {
            HeadsetFamily.PimaxCrystal => "Pimax Crystal",
            HeadsetFamily.PimaxCrystalLight => "Pimax Crystal Light",
            HeadsetFamily.PimaxCrystalSuper => "Pimax Crystal Super",
            HeadsetFamily.PimaxDreamAir => "Pimax Dream Air",
            HeadsetFamily.PimaxDreamAirSE => "Pimax Dream Air SE",
            HeadsetFamily.Pimax => "Pimax",
            _ => driver ? "Settings.Devices.Headset".AsLocale("VR headset").Resolve() : name,
        };
    }

    // "SteamVR/OpenXR" shows as SteamVR
    public static string Runtime(string? runtime)
    {
        string name = (runtime ?? string.Empty).Trim();
        int slash = name.IndexOf("/OpenXR", StringComparison.OrdinalIgnoreCase);
        return slash > 0 ? name[..slash] : name;
    }

    // device is the runtimes own tracker name with the serial already cut off
    public static string TrackerModel(string? device)
    {
        string name = (device ?? string.Empty).Trim().Trim('_', '-').Replace('_', ' ');
        if (name.Length == 0 || name == "?")
            return string.Empty;
        if (name.Contains("vive tracker", StringComparison.OrdinalIgnoreCase))
        {
            string rest = name[(name.IndexOf("tracker", StringComparison.OrdinalIgnoreCase) + "tracker".Length)..].Trim();
            return rest is "2.0" or "3.0" ? "VIVE Tracker " + rest : "VIVE Tracker";
        }
        if (name.Contains("tundra", StringComparison.OrdinalIgnoreCase))
            return "Tundra Tracker";
        return name.Contains("slimevr", StringComparison.OrdinalIgnoreCase) ? "SlimeVR" : string.Empty;
    }

    public static string TrackerModel(TrackerFamily family, string? model) => family switch
    {
        TrackerFamily.SlimeVR => "SlimeVR",
        TrackerFamily.Pico => "Pico Motion Tracker",
        _ => string.IsNullOrEmpty(model) ? "Settings.Devices.Tracker".AsLocale("Tracker").Resolve() : model,
    };
}
