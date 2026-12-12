// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Lumora.Core.Input;
using Lumora.Script;

namespace Lumora.Core.Scripting;

// each output asks the controller's own layout for that name, so a on a two-button left hand is off and its x is on,
// and a split pad's dpad arrows come out as arrows instead of primary and secondary - xlinka
[Node("Input/Controllers/Controller Face Buttons", Capability.Input,
    Description = "The face buttons and d-pad of a VR controller by what is printed on them: a, b, x and y, and the d-pad's up, down, left and right, each pressed and touched. A split-pad left hand has the d-pad and its right hand all four letters, a two-button controller only its own two, and anything the controller in that hand doesn't have stays off. The same names Controller Button takes. User unwired reads this machine's, wire User to read that person's from any machine.",
    Keywords = "a button, b button, x button, y button, abxy, face buttons, dpad, d-pad, arrows, split pad, button touched")]
public sealed class ControllerFaceButtons : ReadNode
{
    [return: Port("a")]
    public static bool Run(ScriptContext ctx, out bool aTouched, out bool b, out bool bTouched, out bool x, out bool xTouched,
        out bool y, out bool yTouched, out bool dpadUp, out bool dpadUpTouched, out bool dpadDown, out bool dpadDownTouched,
        out bool dpadLeft, out bool dpadLeftTouched, out bool dpadRight, out bool dpadRightTouched, bool right = true,
        [TellsUnwired] User? user = null)
    {
        var seen = ScriptControllers.Read(ctx, user, right);
        string? profile = seen.Has(ControllerSample.Present) ? ScriptControllers.Profile(ctx, user, right) : null;
        Read(seen, profile, right, "a", out bool a, out aTouched);
        Read(seen, profile, right, "b", out b, out bTouched);
        Read(seen, profile, right, "x", out x, out xTouched);
        Read(seen, profile, right, "y", out y, out yTouched);
        Read(seen, profile, right, "dpad_up", out dpadUp, out dpadUpTouched);
        Read(seen, profile, right, "dpad_down", out dpadDown, out dpadDownTouched);
        Read(seen, profile, right, "dpad_left", out dpadLeft, out dpadLeftTouched);
        Read(seen, profile, right, "dpad_right", out dpadRight, out dpadRightTouched);
        return a;
    }

    // only the layout's own names count, the shared ones stand for other controls
    private static void Read(in ControllerSample seen, string? profile, bool right, string name, out bool pressed, out bool touched)
    {
        if (profile == null || !ControllerLayouts.TryFindOwn(profile, right, name, out var source))
        {
            pressed = touched = false;
            return;
        }
        var reading = ControllerLayouts.Read(seen, source);
        pressed = reading.Pressed;
        touched = reading.Touched;
    }
}
