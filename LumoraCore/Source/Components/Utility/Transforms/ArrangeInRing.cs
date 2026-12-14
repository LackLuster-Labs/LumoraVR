// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System.Collections.Generic;
using System.IO;
using Lumora.Core.Math;
using Lumora.Core.Networking.Sync;
using Lumora.Core.Persistence;
using Lumora.Script;

namespace Lumora.Core.Components.Utility;

[ComponentCategory("Utility/Transforms")]
public class ArrangeInRing : ChildLayoutBase
{
    private const float Deg2Rad = System.MathF.PI / 180f;

    public readonly Sync<float3> Axis;

    [Quantity(typeof(DistanceKind))]
    public readonly Sync<float> Radius;

    [Quantity(typeof(AngleKind), "°", Stored = "deg")]
    public readonly Sync<float> StartAngle;

    [Quantity(typeof(AngleKind), "°", Stored = "deg")]
    public readonly Sync<float> Arc;

    // last child lands on the arc end, not one step short. ignored on a full circle where first and last would overlap
    [OldName("FillWholeArc")]
    public readonly Sync<bool> SpreadOverArc;

    public readonly Sync<bool> DriveRotation;

    [Quantity(typeof(AngleKind), "°", Stored = "deg")]
    public readonly Sync<float> RotationOffset;

    public ArrangeInRing()
    {
        Axis = new Sync<float3>(this, float3.Up);
        Radius = new Sync<float>(this, 1f);
        StartAngle = new Sync<float>(this, 0f);
        Arc = new Sync<float>(this, 360f);
        SpreadOverArc = new Sync<bool>(this, false);
        DriveRotation = new Sync<bool>(this, false);
        RotationOffset = new Sync<float>(this, 0f);
    }

    public override void OnUpdate(float delta)
    {
        var items = OrderedItems;
        int count = items.Count;
        if (count == 0)
            return;

        var axis = Axis.Value;
        if (axis.LengthSquared <= 0f)
            axis = float3.Up;
        axis = axis.Normalized;

        var spoke = Orthogonal(axis) * Radius.Value;

        int steps = SpreadOverArc.Value && count > 1 ? count - 1 : count;
        float start = StartAngle.Value * Deg2Rad;
        float step = Arc.Value / steps * Deg2Rad;
        float rotationOffset = RotationOffset.Value * Deg2Rad;
        bool driveRotation = DriveRotation.Value;

        for (int i = 0; i < count; i++)
        {
            var item = items[i];
            float angle = start + step * i;
            var turn = floatQ.AxisAngleRad(axis, angle);

            if (item.Position.IsLinkValid)
                Push(item.Position, turn * spoke);

            var root = item.Root.Target;
            if (root == null || root.IsDestroyed)
                continue;

            if (driveRotation)
            {
                if (!ReferenceEquals(item.Rotation.Target, root.LocalRotation))
                    item.Rotation.DriveTarget(root.LocalRotation);
                if (item.Rotation.IsLinkValid)
                    Push(item.Rotation, floatQ.AxisAngleRad(axis, angle + rotationOffset));
            }
            else if (item.Rotation.HasTarget)
            {
                item.Rotation.ReleaseLink();
            }
        }
    }

    // any perpendicular works as the ring start, crossing with the least aligned world axis keeps the cross product
    // away from zero
    private static float3 Orthogonal(float3 axis)
    {
        var reference = System.Math.Abs(axis.y) < 0.9f ? float3.Up : float3.Forward;
        var ortho = float3.Cross(reference, axis);
        return ortho.LengthSquared > 0f ? ortho.Normalized : float3.Right;
    }
}
