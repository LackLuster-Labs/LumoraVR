// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using Lumora.Core;
using Lumora.Core.Math;
using Lumora.Script;

namespace Lumora.Core.Components.Avatar;

[ComponentCategory("Users/Avatar")]
public class PoseBoxClamp : Component, IPoseFilter
{
    [Quantity(typeof(DistanceKind))]
    public readonly Sync<float3> BoxSize = new(float3.Zero);

    // this slot when empty
    public readonly SyncRef<Slot> FallbackPose = new();

    public void ProcessPose(AvatarSocket socket, Slot space, ref float3 position, ref floatQ rotation, ref bool isTracking)
    {
        var slot = Slot;
        if (!Enabled.Value || slot == null || slot.IsDestroyed || space == null)
            return;

        if (isTracking)
        {
            float3 half = BoxSize.Value * 0.5f;
            float3 local = space.LocalPointToSpace(in position, slot);
            local = new float3(
                System.Math.Clamp(local.x, -MathF.Abs(half.x), MathF.Abs(half.x)),
                System.Math.Clamp(local.y, -MathF.Abs(half.y), MathF.Abs(half.y)),
                System.Math.Clamp(local.z, -MathF.Abs(half.z), MathF.Abs(half.z)));
            position = slot.LocalPointToSpace(in local, space);
            return;
        }

        var reference = FallbackPose.Target is { IsDestroyed: false } fallback ? fallback : slot;
        position = space.GlobalPointToLocal(reference.GlobalPosition);
        rotation = space.GlobalRotationToLocal(reference.GlobalRotation);
        isTracking = true;
    }
}
