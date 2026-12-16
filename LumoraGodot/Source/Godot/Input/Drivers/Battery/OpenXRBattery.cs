// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Godot;
using Lumora.Core.Input.Worn;

namespace Lumora.Source.Godot.Input.Drivers;

// battery levels through XR_EXT_interaction_profile_battery_state_display. it has to be asked for before the
// runtime starts, an engine build that doesnt has no such call and every level stays unknown
// the levels are there to be shown, never warn off them - xlinka
internal static class OpenXRBattery
{
    private static readonly StringName ReadMethod = new("get_interaction_battery");
    private const int Valid = 1, Charging = 2, NoBattery = 8;

    public static bool Offered(XRInterface? xr) => xr != null && GodotObject.IsInstanceValid(xr) && xr.HasMethod(ReadMethod);

    // x = 0..1, y = the runtimes flags
    public static BatteryState Read(XRInterface xr, string userPath)
    {
        var answer = xr.Call(ReadMethod, userPath).AsVector2();
        int flags = (int)answer.Y;
        return (flags & Valid) != 0 && (flags & NoBattery) == 0
            ? BatteryState.Of(answer.X, (flags & Charging) != 0, showOnly: true)
            : BatteryState.Unknown;
    }
}
