// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using Lumora.Core.Localization;
using Lumora.Core.Math;

namespace Lumora.Core.Components.Interaction;

// HELD BY ITS PHYSICS. the item stays simulated in the world and the hand pulls on it. GripPull is the hands side,
// GripSolve works out the push - xlinka
public static class PhysicsGrab
{
    // newtons, about what a strong person lifts with one arm and their back
    public const float PersonStrength = 1000f;
    public const float PersonReach = 1f;

    // seconds past the limit before it lets go. an item that moved ComingAlong metres after the hand in that time is
    // still coming and stays held, up to FarTooFar times the limit
    private const double StuckFor = 0.35;
    private const float ComingAlong = 0.05f;
    private const float FarTooFar = 3f;

    // extra let go distance per metre of beam, an item far out on the beam lags more
    private const float BeamSlack = 0.25f;

    // why a grab cant use the body, null when it can
    public static LocaleText? Missing(Grabbable? item)
    {
        if (item?.Slot is not { IsDestroyed: false } slot)
            return PhysicsGrabLocale.NoBody;
        var body = BodyOf(item);
        if (body == null)
            return OwnParts.Component<RigidBody>(slot) != null ? PhysicsGrabLocale.BodyElsewhere : PhysicsGrabLocale.NoBody;
        if (!body.Enabled.Value)
            return PhysicsGrabLocale.BodyOff;
        if (body.IsKinematic.Value)
            return PhysicsGrabLocale.Kinematic;
        return null;
    }

    public static RigidBody? BodyOf(Grabbable? item)
        => item?.Slot?.GetComponent<RigidBody>() is { IsDestroyed: false } body ? body : null;

    // user pulling on the body this slot belongs to. a normally grabbed item already sits under its users slot
    public static User? HolderOf(Slot? slot)
    {
        for (var at = slot; at != null; at = at.Parent)
        {
            if (at.GetComponent<RigidBody>() is { Gripped: { } item })
                return item.PullingUser;
        }
        return null;
    }

    internal static bool OnJoint(RigidBody body)
    {
        var joints = _joints ??= new List<PhysicsJoint>();
        JointGraph.On(body, joints);
        bool held = false;
        foreach (var joint in joints)
            held |= joint.Enabled.Value && !joint.Dangling;
        joints.Clear();
        return held;
    }

    [ThreadStatic] private static List<PhysicsJoint>? _joints;

    // lets go of an item that doesnt follow the hand, one per hold
    internal struct Stuck
    {
        private double _since;
        private float3 _spot;

        // true once its been past the limit for StuckFor seconds without coming closer
        public bool Check(double now, in float3 spot, in float3 hand, float limit)
        {
            var way = hand - spot;
            float gap = way.Length;
            if (!(limit > 0f) || !(gap > limit))
            {
                _since = 0;
                return false;
            }
            bool comes = gap < limit * FarTooFar && float3.Dot(spot - _spot, way) > ComingAlong * gap;
            if (_since == 0 || comes)
            {
                _spot = spot;
                _since = now;
                return false;
            }
            return now - _since > StuckFor;
        }
    }

    // metres it may trail behind, scaled by user size and beam length. 0 = never lets go
    internal static float Limit(Grabbable item, float size, float beam)
    {
        float set = item.LetGoDistance.Value;
        if (!(set > 0f) || !float.IsFinite(set))
            return 0f;
        return set * MathF.Max(size, 0.01f) + MathF.Max(0f, beam) * BeamSlack;
    }
}
