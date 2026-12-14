// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Lumora.Core;
using Lumora.Core.Math;
using Lumora.Core.Physics;
using Lumora.Script;
using LumoraLogger = Lumora.Core.Logging.Logger;

namespace Lumora.Core.Components;

[ComponentCategory("Physics/Colliders")]
public class CylinderCollider : Collider
{
    // SYNC FIELDS

    [Quantity(typeof(DistanceKind))]
    public readonly Sync<float> Radius;
    [Quantity(typeof(DistanceKind))]
    public readonly Sync<float> Height;

    // INITIALIZATION

    public CylinderCollider()
    {
        Radius = new Sync<float>(this, 1f);
        Height = new Sync<float>(this, 1f);
    }

    public override void OnAwake()
    {
        base.OnAwake();
        Radius.OnChanged += _ => RunApplyChanges();
        Height.OnChanged += _ => RunApplyChanges();
        LumoraLogger.Debug($"CylinderCollider: Initialized with Radius={Radius.Value}, Height={Height.Value}");
    }

    // ABSTRACT METHOD IMPLEMENTATIONS

    public override BoundingBox GetLocalBounds()
    {
        // Y is the cylinder axis, radius in X/Z, half Height in Y
        var extent = new float3(Radius.Value, Height.Value * 0.5f, Radius.Value);
        return new BoundingBox(Offset.Value - extent, Offset.Value + extent);
    }

    // upright on this slots Y, radius to the farthest vertex from the axis and height of the geometry
    [SyncMethod]
    public void FitToMesh()
    {
        if (!SlotBoundsHelper.TryFitUpright(Slot, out var centre, out var radius, out var height))
            return;
        Offset.Value = centre;
        Radius.Value = radius;
        Height.Value = height;
    }
}

