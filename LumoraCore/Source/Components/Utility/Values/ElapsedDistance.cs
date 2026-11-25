// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using Lumora.Core.Math;

namespace Lumora.Core.Components.Utility;

[ComponentCategory("Utility/Values")]
[DefaultUpdateOrder(50)]
public class ElapsedDistance : Component
{
    // in order, fewer than two = 0
    public readonly SyncRefList<Slot> Anchors;

    // measures in this slot's local space so it follows its scale, empty = global
    public readonly SyncRef<Slot> MeasureSpace;

    public readonly FieldDrive<float> Target;

    public ElapsedDistance()
    {
        Anchors = new SyncRefList<Slot>();
        MeasureSpace = new SyncRef<Slot>(this);
        Target = new FieldDrive<float>(this) { LocalValueOnly = true };
    }

    public float Distance
    {
        get
        {
            var space = MeasureSpace.Target;
            float total = 0f;
            bool hasPrevious = false;
            float3 previous = float3.Zero;

            foreach (var anchor in Anchors)
            {
                if (anchor == null || anchor.IsDestroyed)
                    continue;
                var point = anchor.GlobalPosition;
                if (space != null && !space.IsDestroyed)
                    point = space.GlobalPointToLocal(point);
                if (hasPrevious)
                    total += (point - previous).Length;
                previous = point;
                hasPrevious = true;
            }
            return total;
        }
    }

    public override void OnUpdate(float delta)
    {
        if (Target.IsLinkValid)
            Target.SetValue(Distance);
    }
}
