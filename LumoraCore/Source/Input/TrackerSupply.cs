// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;

namespace Lumora.Core.Input;

// what the vr runtime says about trackers it knows but isnt handing over, filled by the platform driver. a tracker
// with no role never shows up, a runtime without tracker roles shows none, and the calibration says which -xlinka
public static class TrackerSupply
{
    // null = not asked yet or no runtime to ask
    public static bool? Offered { get; set; }

    // trackers the runtime knows that have no role yet
    public static int WithoutRole { get; set; }

    // asks the runtime again, set by the platform driver
    public static Action? Refresh { get; set; }
}
