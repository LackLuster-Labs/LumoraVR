// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Lumora.Core.Math;
using Lumora.Script;

namespace Lumora.Core.Scripting;

[Node("Input/Peripherals/Hat", Capability.Input, Hidden = true,
    Description = "Retired: use Flight Controls, look is the hat. One zero-based POV hat on this machine. Direction has X right-positive and Y up-positive; diagonals keep both axes at 1 or -1. Mask uses Up=1, Right=2, Down=4, Left=8. Centre or missing input returns zero. Hats are separate from numbered buttons.",
    Keywords = "HOTAS, HOSAS, joystick, POV, hat switch, trim")]
public sealed class PeripheralHat : ReadNode
{
    [return: Port("direction")]
    public static float2 Run(ScriptContext ctx, out int mask, out bool valid, int device = -1, int hat = 0)
    {
        var direction = float2.Zero;
        mask = 0;
        valid = ScriptInput.Of(ctx)?.Peripherals.Get(device)?.TryHat(hat, out direction, out mask) == true;
        return direction;
    }
}
