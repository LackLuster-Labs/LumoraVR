// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using Lumora.Script;

namespace Lumora.Core.Scripting;

[Node("Input/Peripherals/Axis", Capability.Input, Hidden = true,
    Description = "Retired: use Flight Controls or Driving Controls, they give each axis by name. A zero-based hardware axis on this machine, from -1 to 1. Raw keeps the hardware sign. Value applies inversion, a rescaled centre deadzone, then optionally maps to 0..1 for a throttle or pedal. Use zero deadzone for non-centred controls. Missing devices and axes return zero with Valid off.",
    Keywords = "HOTAS, HOSAS, joystick, steering, pitch, roll, yaw, rudder, accelerator, brake, throttle")]
public sealed class PeripheralAxis : ReadNode
{
    [return: Port("value")]
    public static float Run(ScriptContext ctx, out float raw, out bool valid, int device = -1, int axis = 0,
        float deadzone = 0f, bool invert = false, bool unsigned = false)
    {
        raw = 0f;
        valid = ScriptInput.Of(ctx)?.Peripherals.Get(device)?.TryAxis(axis, out raw) == true;
        if (!valid) return 0f;
        float value = invert ? -raw : raw;
        deadzone = float.IsFinite(deadzone) ? System.Math.Clamp(deadzone, 0f, 1f) : 0f;
        value = MathF.Abs(value) <= deadzone ? 0f : MathF.CopySign((MathF.Abs(value) - deadzone) / (1f - deadzone), value);
        return unsigned ? (value + 1f) * .5f : value;
    }
}
