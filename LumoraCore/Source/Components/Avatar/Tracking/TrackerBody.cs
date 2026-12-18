// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using Lumora.Core.Input;
using Lumora.Core.Math;

namespace Lumora.Core.Components.Avatar;

// T-pose joints of the last worn avatar, static so tracker places can be changed with no world open - xlinka
public static class TrackerBody
{
    // metres a tracker may be from a joint and still get matched to it
    public const float Reach = 0.4f;

    private static volatile TrackerFit.Joint[]? _joints;

    // null until a body was measured
    public static IReadOnlyList<TrackerFit.Joint>? Measured => _joints;

    internal static void Note(List<TrackerFit.Joint> joints)
    {
        if (joints.Count > 0)
            _joints = joints.ToArray();
    }

    public static bool TryJoint(BodyNode node, out TrackerFit.Joint joint)
    {
        var joints = _joints;
        if (joints != null)
        {
            foreach (var one in joints)
            {
                if (one.Node == node)
                {
                    joint = one;
                    return true;
                }
            }
        }
        joint = default;
        return false;
    }

    // joint position on the last worn avatar, else on an average body of the users height. origin on the floor under
    // the eyes, body facing +Z so left is +X
    public static float3 Where(BodyNode node)
    {
        if (TryJoint(node, out var joint))
            return joint.Position;
        float tall = EngineSettings.UserHeight;
        return node switch
        {
            BodyNode.Hips => new float3(0f, 0.53f * tall, -0.04f * tall),
            BodyNode.Chest => new float3(0f, 0.7f * tall, -0.03f * tall),
            BodyNode.LeftFoot => new float3(0.055f * tall, 0.045f * tall, -0.04f * tall),
            BodyNode.RightFoot => new float3(-0.055f * tall, 0.045f * tall, -0.04f * tall),
            BodyNode.LeftLowerLeg => new float3(0.055f * tall, 0.28f * tall, -0.03f * tall),
            BodyNode.RightLowerLeg => new float3(-0.055f * tall, 0.28f * tall, -0.03f * tall),
            BodyNode.LeftLowerArm => new float3(0.28f * tall, 0.81f * tall, -0.04f * tall),
            BodyNode.RightLowerArm => new float3(-0.28f * tall, 0.81f * tall, -0.04f * tall),
            _ => float3.Zero,
        };
    }

    public static BodyNode Mirror(BodyNode node) => node switch
    {
        BodyNode.LeftFoot => BodyNode.RightFoot,
        BodyNode.RightFoot => BodyNode.LeftFoot,
        BodyNode.LeftLowerLeg => BodyNode.RightLowerLeg,
        BodyNode.RightLowerLeg => BodyNode.LeftLowerLeg,
        BodyNode.LeftLowerArm => BodyNode.RightLowerArm,
        BodyNode.RightLowerArm => BodyNode.LeftLowerArm,
        _ => BodyNode.NONE,
    };
}
