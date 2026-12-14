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

    internal float2 Read(object? controller, object? target, string? profile, bool touching, float2 position)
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
            return float2.Zero;
        }

        // keep small movements until they add up, or slow swipes disappear at high frame rates - xlinka
        return new float2(Motion(position.x, ref _position.x), Motion(position.y, ref _position.y)) * NotchesPerUnit;
    }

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
    }
}
