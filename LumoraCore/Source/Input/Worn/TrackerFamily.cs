// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;

namespace Lumora.Core.Input.Worn;

public enum TrackerFamily
{
    SlimeVR,
    Pico,
    // a tracker the vr runtime hands over under a role
    Runtime,
    // a device the runtime lists as it is, with a name of its own
    Device,
}

public static class TrackerFamilies
{
    public const string SlimeVrPrefix = "slimevr:osc:";
    public const string PicoPrefix = "/user/pico_body_tracking/role/";
    public const string DevicePrefix = "/user/xdev/";

    public static TrackerFamily Of(string? uniqueId)
    {
        if (uniqueId == null)
            return TrackerFamily.Runtime;
        if (uniqueId.StartsWith(SlimeVrPrefix, StringComparison.Ordinal))
            return TrackerFamily.SlimeVR;
        if (uniqueId.StartsWith(PicoPrefix, StringComparison.Ordinal))
            return TrackerFamily.Pico;
        return uniqueId.StartsWith(DevicePrefix, StringComparison.Ordinal) ? TrackerFamily.Device : TrackerFamily.Runtime;
    }

    // these report points computed on the body and not a piece of hardware, so there is nothing to strap elsewhere - xlinka
    public static bool SendsBodyPoints(TrackerFamily family) => family is TrackerFamily.SlimeVR or TrackerFamily.Pico;
}
