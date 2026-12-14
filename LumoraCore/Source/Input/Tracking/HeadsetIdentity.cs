// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Text.RegularExpressions;

namespace Lumora.Core.Input;

public enum HeadsetFamily
{
    Unknown,
    PimaxCrystal,
    PimaxCrystalLight,
    PimaxCrystalSuper,
    // pimax with no model in the name, SteamVR only reports the driver "aapvr"
    Pimax,
    PimaxDreamAir,
    PimaxDreamAirSE,
}

public static class HeadsetIdentity
{
    private const long PimaxVendorId = 0x34A4;

    public static HeadsetFamily Classify(string? systemName, long vendorId)
    {
        string name = systemName ?? string.Empty;
        bool pimax = vendorId == PimaxVendorId || Has(name, "pimax") || Has(name, "aapvr");
        // some runtimes give just the model, with no manufacturer
        if (Has(name, "dream"))
        {
            var model = Regex.Match(name, @"dream[ _-]*air(?:[ _-]*(se))?(?![a-z])",
                RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
            if (model.Success && (pimax || model.Index == 0 || !char.IsLetterOrDigit(name[model.Index - 1])))
                return model.Groups[1].Success ? HeadsetFamily.PimaxDreamAirSE : HeadsetFamily.PimaxDreamAir;
        }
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
            return "Use Pimax OpenXR in Pimax Play and calibrate eye tracking. To stay on SteamVR with Dream Air, enable Eye Tracking Data OSC Transmission and select Pimax Play (OSC) under General > Face Tracking.";
        return "Enable and calibrate eye tracking in Pimax Play's settings.";
    }

    private static bool Has(string text, string part) => text.Contains(part, StringComparison.OrdinalIgnoreCase);
}
