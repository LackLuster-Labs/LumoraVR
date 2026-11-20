// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;

namespace Lumora.Core.Input;

public enum HeadsetFamily
{
    Unknown,
    PimaxCrystal,
    PimaxCrystalLight,
    PimaxCrystalSuper,
    // pimax with no model in the name, SteamVR only reports the driver "aapvr"
    Pimax,
}

public static class HeadsetIdentity
{
    private const long PimaxVendorId = 0x34A4;

    public static HeadsetFamily Classify(string? systemName, long vendorId)
    {
        string name = systemName ?? string.Empty;
        bool pimax = vendorId == PimaxVendorId || Has(name, "pimax") || Has(name, "aapvr");
        if (!pimax)
            return HeadsetFamily.Unknown;
        if (!Has(name, "crystal"))
            return HeadsetFamily.Pimax;
        if (Has(name, "light"))
            return HeadsetFamily.PimaxCrystalLight;
        return Has(name, "super") ? HeadsetFamily.PimaxCrystalSuper : HeadsetFamily.PimaxCrystal;
    }

    // hint for a runtime reporting no gaze. pimax's eye tracker is off until the user turns it on
    public static string NoGazeHint(HeadsetFamily family, string? runtimeName)
    {
        if (family == HeadsetFamily.Unknown)
            return string.Empty;
        if (family == HeadsetFamily.PimaxCrystalLight)
            return "The Crystal Light has no eye tracker.";

        string runtime = runtimeName ?? string.Empty;
        if (Has(runtime, "pimaxxr"))
            return "In the PimaxXR Control Center turn on Allow use of the eye tracker, and enable and calibrate eye tracking in Pimax Play.";
        if (Has(runtime, "steamvr"))
            return "SteamVR does not pass Pimax's eye tracker to OpenXR games: set Pimax OpenXR as the runtime in Pimax Play, and enable and calibrate eye tracking there.";
        return "Enable and calibrate eye tracking in Pimax Play's settings.";
    }

    private static bool Has(string text, string part) => text.Contains(part, StringComparison.OrdinalIgnoreCase);
}
