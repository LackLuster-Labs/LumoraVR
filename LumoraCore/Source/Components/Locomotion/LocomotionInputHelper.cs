// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using Lumora.Core.Input;
using Lumora.Core.Math;

namespace Lumora.Core.Components;

// the open dash takes the keyboard, mouse and its own pad controls from these, headset sticks keep walking -xlinka
public static class LocomotionInputHelper
{
    public static float2 ReadMovementAxis(InputInterface input)
        => input?.Actions?.Locomotion.Move.Value ?? float2.Zero;

    // zero on desktop, mouse look drives yaw on the controller directly
    public static float ReadTurnAxis(InputInterface input)
        => input?.Actions?.Locomotion.Turn.Value ?? 0f;

    // vertical fly axis for 3-axis modes (noclip), +1 up, -1 down
    public static float ReadVerticalAxis(InputInterface input)
        => input?.Actions?.Locomotion.Fly.Value ?? 0f;

    // off during a laser carry, stick click is also that hands scale modifier. seat release paths share this read
    // both hands clicks feed one action so the other sticks jump is off too -xlinka
    public static bool ReadJump(InputInterface input)
        => input?.Actions?.Locomotion.Jump.Held == true && !UserInputState.FocusedStickPressCaptured;

    public static bool ReadCrouch(InputInterface input)
        => input?.Actions?.Locomotion.Crouch.Held == true;

    public static bool ReadSprint(InputInterface input)
        => input?.Actions?.Locomotion.Sprint.Held == true || _sprintLatched;

    private const float SprintRestSeconds = 0.3f;
    private const float SprintRestMagnitude = 0.2f;
    private static bool _sprintLatched;
    private static bool _sprintMoved;
    private static bool _sprintClickHeld;
    private static float _sprintRest;

    public static bool SprintLatched => _sprintLatched;

    // once a frame, from the controller moving the local user
    public static void UpdateSprintToggle(InputInterface input, float delta)
    {
        var loco = input?.Actions?.Locomotion;
        if (loco == null)
        {
            _sprintLatched = false;
            return;
        }

        bool click = loco.SprintToggle.Held;
        if (click && !_sprintClickHeld)
        {
            _sprintLatched = !_sprintLatched;
            _sprintMoved = false;
            _sprintRest = 0f;
        }
        _sprintClickHeld = click;
        if (!_sprintLatched)
            return;

        if (loco.Crouch.Held)
        {
            _sprintLatched = false;
            return;
        }
        if (loco.Move.Value.Length >= SprintRestMagnitude)
        {
            _sprintMoved = true;
            _sprintRest = 0f;
            return;
        }
        if (!_sprintMoved)
            return;
        _sprintRest += delta;
        if (_sprintRest >= SprintRestSeconds)
            _sprintLatched = false;
    }

    public static bool ReadSlowWalk(InputInterface input)
        => input?.Actions?.Locomotion.SlowWalk.Held == true;

    // first 10% of stick travel is noise, pace goes with the square of the rest
    public const float DefaultDeadzone = 0.1f;
    public const float DefaultExponent = 2f;

    // deadzone cut out, the rest rescaled to 0..1 and raised to exponent, so a light push is a slow walk and only the
    // end of the travel is full speed
    // never longer than 1, a key is always a full push
    public static float2 ShapeMovement(float2 axis, float deadzone = DefaultDeadzone, float exponent = DefaultExponent)
    {
        float magnitude = axis.Length;
        if (magnitude <= deadzone || magnitude < 1e-6f)
            return float2.Zero;
        float span = 1f - deadzone;
        float shaped = span > 1e-4f ? MathF.Min(1f, (magnitude - deadzone) / span) : 1f;
        if (exponent > 0f && exponent != 1f)
            shaped = MathF.Pow(shaped, exponent);
        return axis * (shaped / magnitude);
    }

    // exclusive axis mode stops diagonal drift on cheap shit thumbsticks -xlinka
    public static float2 SnapToDominantAxis(float2 axis)
    {
        float absX = axis.x < 0 ? -axis.x : axis.x;
        float absY = axis.y < 0 ? -axis.y : axis.y;
        return absY > absX ? new float2(0f, axis.y) : new float2(axis.x, 0f);
    }

}
