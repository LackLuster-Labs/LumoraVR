// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;

namespace Lumora.Core.Input;

// detects face trackers from outside, never starts or opens anything
public static class FaceTrackerSigns
{
    public static bool IsViveRuntime(string process)
        => process.Equals("sr_runtime", StringComparison.OrdinalIgnoreCase);

    public static bool IsBabbleApp(string process)
        => process.Contains("baballonia", StringComparison.OrdinalIgnoreCase)
           || process.StartsWith("babble", StringComparison.OrdinalIgnoreCase);

    // SteamVR names the system after its driver like "SteamVR/OpenXR : cv". cv = Steam Frame streaming to a PC
    public static bool IsSteamFrame(string? system, string? controllerProfile)
        => Driver(system).Equals("cv", StringComparison.OrdinalIgnoreCase)
           || (controllerProfile ?? string.Empty).Contains("frame_controller", StringComparison.OrdinalIgnoreCase);

    public static bool OverSteamLink(string? system)
        => Driver(system).Equals("vrlink", StringComparison.OrdinalIgnoreCase);

    private static string Driver(string? system)
    {
        string name = system ?? string.Empty;
        return name.Substring(name.LastIndexOf(':') + 1).Trim();
    }
}
