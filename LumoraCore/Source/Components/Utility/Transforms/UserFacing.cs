// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using Lumora.Core.Math;

namespace Lumora.Core.Components.Utility;

public static class UserFacing
{
    // not floatQ.LookRotation, composes from basis rows and returns the fucking inverse. headings negate, planes go
    // edge-on -xlinka
    public static bool TryLookRotation(in float3 from, in float3 target, in float3 up, bool yawOnly, out floatQ rotation)
    {
        var forward = target - from;
        if (yawOnly)
            forward.y = 0f;

        if (forward.LengthSquared < 1e-8f)
        {
            rotation = floatQ.Identity;
            return false;
        }

        if (yawOnly)
        {
            rotation = floatQ.AxisAngle(float3.Up, MathF.Atan2(forward.x, forward.z));
            return true;
        }

        forward = forward.Normalized;
        var reference = up.LengthSquared < 1e-8f ? float3.Up : up.Normalized;
        var right = float3.Cross(reference, forward);
        if (right.LengthSquared < 1e-8f)
        {
            // looking straight along up has no unique roll, pick any perpendicular instead of a degenerate basis
            reference = MathF.Abs(forward.y) > 0.9f ? float3.Forward : float3.Up;
            right = float3.Cross(reference, forward);
        }
        right = right.Normalized;
        var realUp = float3.Cross(forward, right);

        rotation = FromBasis(right, realUp, forward);
        return true;
    }

    public static UserRoot? FindNearestUserRoot(World? world, in float3 from)
    {
        if (world == null)
            return null;

        UserRoot? best = null;
        float bestDistance = float.MaxValue;
        foreach (var user in world.GetAllUsers())
        {
            var root = user?.Root;
            var head = root?.HeadSlot;
            if (head == null || head.IsDestroyed)
                continue;
            float distance = (head.GlobalPosition - from).LengthSquared;
            if (distance < bestDistance)
            {
                bestDistance = distance;
                best = root;
            }
        }
        return best;
    }

    // each axis is a COLUMN, rows like the floatQ.LookRotation balls-up dont map local axes onto these
    private static floatQ FromBasis(in float3 right, in float3 up, in float3 forward)
    {
        float trace = right.x + up.y + forward.z;
        if (trace > 0f)
        {
            float s = MathF.Sqrt(trace + 1f) * 2f;
            return new floatQ(
                (up.z - forward.y) / s,
                (forward.x - right.z) / s,
                (right.y - up.x) / s,
                0.25f * s).Normalized;
        }
        if (right.x > up.y && right.x > forward.z)
        {
            float s = MathF.Sqrt(1f + right.x - up.y - forward.z) * 2f;
            return new floatQ(
                0.25f * s,
                (up.x + right.y) / s,
                (forward.x + right.z) / s,
                (up.z - forward.y) / s).Normalized;
        }
        if (up.y > forward.z)
        {
            float s = MathF.Sqrt(1f + up.y - right.x - forward.z) * 2f;
            return new floatQ(
                (up.x + right.y) / s,
                0.25f * s,
                (forward.y + up.z) / s,
                (forward.x - right.z) / s).Normalized;
        }
        else
        {
            float s = MathF.Sqrt(1f + forward.z - right.x - up.y) * 2f;
            return new floatQ(
                (forward.x + right.z) / s,
                (forward.y + up.z) / s,
                0.25f * s,
                (right.y - up.x) / s).Normalized;
        }
    }
}

public enum FacingUserMode
{
    LocalUser,
    NearestUser,
    // one named user
    SpecificUser,
}

public sealed class NearestUserTracker
{
    private const float RescanInterval = 0.25f;

    private UserRoot? _root;
    private float _countdown;

    public UserRoot? Resolve(World? world, in float3 from, float delta, FacingUserMode mode, User? explicitUser)
    {
        switch (mode)
        {
            case FacingUserMode.SpecificUser:
                return explicitUser?.Root;
            case FacingUserMode.NearestUser:
                _countdown -= delta;
                if (_countdown <= 0f || _root == null || _root.IsDestroyed)
                {
                    _countdown = RescanInterval;
                    _root = UserFacing.FindNearestUserRoot(world, in from);
                }
                return _root;
            default:
                return world?.LocalUser?.Root;
        }
    }
}
