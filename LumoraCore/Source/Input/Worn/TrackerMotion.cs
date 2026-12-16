// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using Lumora.Core.Math;

namespace Lumora.Core.Input.Worn;

// how hard a tracker moves and whether its being shaken
// turning counts because a tracker rolled in the hand hardly travels, and a walking foot is just as quick but
// doesnt go back and forth
internal sealed class TrackerMotion
{
    // metres a second that one radian a second counts as
    private const float TurnWeight = 0.2f;
    private const float Settle = 0.2f;
    // slower than this the direction says nothing
    private const float Counts = 0.5f;
    private const float FlipsFade = 1.5f;
    private const float MostFlips = 3.5f;

    private float3 _position;
    private floatQ _rotation;
    private float3 _travel;
    private float3 _turn;
    private bool _seen;

    public float Speed { get; private set; }

    // count of recent direction reversals, fades over time
    public float Flips { get; private set; }

    public void ForgetFlips() => Flips = 0f;

    public void Step(ITracker tracker, float delta)
    {
        if (!tracker.IsTracking || !(delta > 1e-5f))
        {
            _seen = false;
            Speed = 0f;
            Flips = 0f;
            return;
        }
        var position = tracker.RawPosition;
        var rotation = tracker.RawRotation;
        if (_seen)
        {
            var travel = (position - _position) / delta;
            var by = rotation * _rotation.Inverse;
            // small angle, so twice the vector part of the quaternion is the turn
            var turn = new float3(by.x, by.y, by.z) * ((by.w < 0f ? -2f : 2f) * TurnWeight / delta);
            float now = travel.Length + turn.Length;
            // a jump is tracking coming back, not a hand
            if (float.IsFinite(now) && now < 20f)
            {
                Speed += (now - Speed) * MathF.Min(1f, delta / Settle);
                if (TurnedBack(ref _travel, travel) | TurnedBack(ref _turn, turn))
                    Flips = MathF.Min(MostFlips, Flips + 1f);
            }
        }
        Flips = MathF.Max(0f, Flips - delta * FlipsFade);
        _position = position;
        _rotation = rotation;
        _seen = true;
    }

    private static bool TurnedBack(ref float3 last, in float3 now)
    {
        if (now.Length < Counts)
            return false;
        bool back = float3.Dot(last, now) < 0f;
        last = now;
        return back;
    }
}
