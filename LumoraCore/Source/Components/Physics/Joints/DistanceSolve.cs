// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;

namespace Lumora.Core.Components;

// one step of a distance joint along its line, plain math without the physics engine
public static class DistanceSolve
{
    // the share of a hard stops error taken back each step
    private const float Recover = 0.3f;

    // error > 0 = longer than the max, < 0 = shorter than the min. apart = speed the ends separate at, mass =
    // effective mass along the line. returns the impulse for the far end, the near end gets the opposite
    // a rope only pulls and a spacer only pushes. rod = min and max are the same so it does both, else damping only
    // works one way and a ratio of 1 still swings through
    public static float Push(float error, float apart, float mass, float stiffness, float damping, float step, bool rod = false)
    {
        float push;
        if (stiffness > 0f)
        {
            // implicit spring, so any stiffness stays stable. that adds damping of step x stiffness by itself
            // and a 3 Hz spring loses a fifth of every bloody swing, so its taken back off while the spring is
            // slow enough for the step rate - xlinka
            float quick = step * MathF.Sqrt(stiffness / mass);
            float spare = System.Math.Clamp(2f - quick, 0f, 1f) * step * stiffness;
            push = mass * ((mass * apart - step * stiffness * error) / (mass + step * (step * stiffness + damping - spare)) - apart);
        }
        else
            push = mass * (-Recover * error / step - apart);
        if (rod)
            return push;
        return error > 0f ? MathF.Min(push, 0f) : MathF.Max(push, 0f);
    }
}
