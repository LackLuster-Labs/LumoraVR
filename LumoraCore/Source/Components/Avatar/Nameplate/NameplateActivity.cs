// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Lumora.Core.Components.UI;
using Lumora.Core.Math;

namespace Lumora.Core.Components.Avatar;

public enum NameplatePresence
{
    // here and moving
    Present,

    // here, nothing moved for a while
    Idle,

    // client has this world in the background, dash or another world or alt-tab. replicated User.IsPresent flag, not a guess
    Away,
}

public sealed class NameplateActivityWatcher
{
    private const float SampleInterval = 0.25f;

    // metres. below this its jitter not movement. a seated desktop head is exactly still and a tracked headset
    // never is
    // this stops VR reading as always active while a truly motionless tracker can still go idle
    private const float MoveEpsilonSquared = 0.004f * 0.004f;

    // 1 - |dot| of two quaternions, ~1.6 degrees of turn
    private const float TurnEpsilon = 1e-4f;

    private float _sampleCountdown;
    private float _stillSeconds;
    private bool _primed;

    private float3 _lastHead;
    private floatQ _lastHeadRotation;
    private float3 _lastLeft;
    private float3 _lastRight;

    public NameplatePresence State { get; private set; } = NameplatePresence.Present;

    public float IdleThreshold { get; set; } = 60f;

    public float StillSeconds => _stillSeconds;

    public void Reset()
    {
        _primed = false;
        _stillSeconds = 0f;
        _sampleCountdown = 0f;
        State = NameplatePresence.Present;
    }

    // true when the state changed, caller only retints on a transition
    public bool Tick(UserRoot? root, User? user, float delta)
    {
        var previous = State;

        if (user != null && !user.IsDestroyed && !user.IsPresent.Value)
        {
            _stillSeconds = 0f;
            _primed = false;
            State = NameplatePresence.Away;
            return State != previous;
        }

        _sampleCountdown -= delta;
        if (_sampleCountdown > 0f)
            return false;
        _sampleCountdown = SampleInterval;

        var head = root?.HeadSlot;
        if (root == null || root.IsDestroyed || head == null || head.IsDestroyed)
        {
            // no body yet, don't accrue idle time before the avatar arrives
            _primed = false;
            _stillSeconds = 0f;
            State = NameplatePresence.Present;
            return State != previous;
        }

        var headPosition = head.GlobalPosition;
        var headRotation = head.GlobalRotation;
        var left = root.LeftHandSlot?.GlobalPosition ?? headPosition;
        var right = root.RightHandSlot?.GlobalPosition ?? headPosition;

        bool moved = !_primed
            || (headPosition - _lastHead).LengthSquared > MoveEpsilonSquared
            || (left - _lastLeft).LengthSquared > MoveEpsilonSquared
            || (right - _lastRight).LengthSquared > MoveEpsilonSquared
            || Turned(_lastHeadRotation, headRotation);

        _lastHead = headPosition;
        _lastHeadRotation = headRotation;
        _lastLeft = left;
        _lastRight = right;
        _primed = true;

        if (moved)
            _stillSeconds = 0f;
        else
            _stillSeconds += SampleInterval;

        State = _stillSeconds >= IdleThreshold ? NameplatePresence.Idle : NameplatePresence.Present;
        return State != previous;
    }

    private static bool Turned(in floatQ a, in floatQ b)
    {
        float dot = floatQ.Dot(a, b);
        if (dot < 0f)
            dot = -dot;
        return 1f - dot > TurnEpsilon;
    }
}

public static class NameplatePresenceColors
{
    public static readonly color Present = DashTheme.Positive;
    public static readonly color Idle = DashTheme.Warning;
    public static readonly color Away = DashTheme.TextMuted;

    public static color For(NameplatePresence presence) => presence switch
    {
        NameplatePresence.Idle => Idle,
        NameplatePresence.Away => Away,
        _ => Present,
    };
}
