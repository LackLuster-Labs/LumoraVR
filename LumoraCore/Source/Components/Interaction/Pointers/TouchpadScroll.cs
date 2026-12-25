// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using Lumora.Core.Math;

namespace Lumora.Core.Components.Interaction;

internal sealed class TouchpadScroll
{
    internal const float NotchesPerUnit = 4f;
    private const float MotionThreshold = 0.002f;

    private object? _controller;
    private object? _target;
    private string? _profile;
    private float2 _position;
    private float2 _downAt;

    internal float2 Read(object? controller, object? target, string? profile, bool touching, float2 position, float delta)
    {
        if (!touching || controller == null || target == null
            || !float.IsFinite(position.x) || !float.IsFinite(position.y)
            || MathF.Abs(position.x) > 1f || MathF.Abs(position.y) > 1f)
        {
            Reset();
            return float2.Zero;
        }

        if (!ReferenceEquals(controller, _controller) || !ReferenceEquals(target, _target)
            || !string.Equals(profile, _profile, StringComparison.Ordinal))
        {
            _controller = controller;
            _target = target;
            _profile = profile;
            _position = position;
            _downAt = position;
            return float2.Zero;
        }

        // keep small movements until they add up, or slow swipes disappear at high frame rates - xlinka
        var swipe = new float2(Motion(position.x, ref _position.x), Motion(position.y, ref _position.y)) * NotchesPerUnit;
        // a thumb held away from where it came down keeps scrolling like the stick pushed that far, half the pad is all
        // the way. a thumb just resting where it landed never scrolls - xlinka
        var held = position - _downAt;
        return swipe + new float2(Held(held.x, delta), Held(held.y, delta));
    }

    private static float Held(float offset, float delta)
        => InteractionBeam.StickNotches(System.Math.Clamp(offset, -1f, 1f), delta);

    private static float Motion(float position, ref float previous)
    {
        float movement = position - previous;
        if (MathF.Abs(movement) < MotionThreshold)
            return 0f;
        previous = position;
        return movement;
    }

    internal void Reset()
    {
        _controller = null;
        _target = null;
        _profile = null;
        _position = float2.Zero;
        _downAt = float2.Zero;
    }
}
