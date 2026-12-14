// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Lumora.Core.Components.Avatar;
using Lumora.Core.Input;
using Lumora.Core.Math;
using Lumora.Script;

namespace Lumora.Core.Scripting;

[Node("Avatars/Finger Pose", Capability.UsersRead, Description = "Reads the pose of a finger bone relative to the wrist, from a user's avatar or from a hand pose source.",
    Keywords = "finger tracking, finger rotation, hand tracking, finger bone, hand pose source")]
public sealed class FingerPose : ReadNode
{
    [return: Port("rotation")]
    public static floatQ Run(ScriptContext ctx, Component? source, BodyNode node, out float3 position, out bool tracked)
    {
        position = default;
        tracked = false;
        return ScriptReads.Visible(ctx, source) && source is IHandPoseSource hand ? Read(hand, node, out position, out tracked) : floatQ.Identity;
    }

    [return: Port("rotation")]
    public static floatQ Run(ScriptContext ctx, User? user, BodyNode node, out float3 position, out bool tracked)
    {
        position = default;
        tracked = false;
        return Find(ctx, user) is IHandPoseSource hand ? Read(hand, node, out position, out tracked) : floatQ.Identity;
    }

    // the pose source a user's avatar publishes finger data through -xlinka
    internal static Component? Find(ScriptContext ctx, User? user)
    {
        if (!ScriptReads.Visible(ctx, user))
            return null;
        var published = ScriptReads.RootOf(user)?.GetRegisteredComponent<UserHandPoseInfo>()?.HandPoseSource.Target;
        return published is Component source && ScriptReads.Visible(ctx, source) ? source : null;
    }

    private static floatQ Read(IHandPoseSource source, BodyNode node, out float3 position, out bool tracked)
    {
        position = default;
        tracked = false;
        if (!node.IsFinger() || !source.IsHandTracked(node.GetChirality()) || !source.TryGetFingerRotation(node, out var rotation))
            return floatQ.Identity;
        tracked = true;
        if (!source.TryGetFingerPosition(node, out position))
            position = default;
        return rotation;
    }
}
