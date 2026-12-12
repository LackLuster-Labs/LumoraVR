// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Lumora.Core.Input;
using Lumora.Core.Math;
using Lumora.Script;

namespace Lumora.Core.Scripting;

[Node("Input/Controllers/Controller Button", Capability.Input,
    Description = "One control on a VR controller, by the name that controller's own profile gives it: dpad_up, shoulder or view on a split-pad left hand, a, b, x and y on its right, a, b, trackpad and system on others. Controller Info lists the names the controller in that hand has, Controller Face Buttons reads all the letters and arrows at once. trigger, squeeze, thumbstick, trackpad, primary, secondary and menu work on every controller. Found is off when the controller has nothing by that name. User unwired reads this machine's, wire User to read that person's from any machine.",
    Keywords = "button by name, raw button, dpad, d-pad, profile button, controller layout, split pad, shoulder, view button")]
public sealed class ControllerButton : ReadNode
{
    [return: Port("pressed")]
    public static bool Run(ScriptContext ctx, out bool touched, out float value, out float2 axis, out bool found,
        string? button = "trigger", bool right = true, [TellsUnwired] User? user = null)
    {
        var seen = ScriptControllers.Read(ctx, user, right);
        if (!seen.Has(ControllerSample.Present)
            || !ControllerLayouts.TryFind(ScriptControllers.Profile(ctx, user, right), right, button, out var source))
        {
            touched = false;
            value = 0f;
            axis = default;
            found = false;
            return false;
        }
        var reading = ControllerLayouts.Read(seen, source);
        touched = reading.Touched;
        value = reading.Value;
        axis = reading.Axis;
        found = true;
        return reading.Pressed;
    }
}
