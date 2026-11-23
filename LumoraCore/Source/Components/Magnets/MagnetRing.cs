// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using Lumora.Core.Math;
using Lumora.Script;

namespace Lumora.Core.Components.Magnets;

[ComponentCategory("Interaction/Magnets")]
public class MagnetRing : MagnetGuide
{
    // in local space
    [Quantity(typeof(DistanceKind))]
    public readonly Sync<float> Radius;

    // in local space
    public readonly Sync<float3> Axis;

    public MagnetRing()
    {
        Radius = new Sync<float>(this, 0.5f);
        Axis = new Sync<float3>(this, float3.Up);
    }

    public override bool Constrain(in float3 worldPosition, in floatQ worldRotation, out float3 position, out floatQ rotation)
    {
        position = worldPosition;
        rotation = worldRotation;

        var slot = Slot;
        if (slot == null || slot.IsDestroyed)
            return false;

        var axis = Axis.Value;
        if (axis.LengthSquared < 1e-10f)
            return false;
        axis = axis.Normalized;

        var local = slot.GlobalPointToLocal(worldPosition);
        var radial = local - axis * float3.Dot(local, axis);
        if (radial.LengthSquared < 1e-10f)
            return false;

        var outward = radial.Normalized;
        position = slot.LocalPointToGlobal(outward * Radius.Value);
        rotation = slot.GlobalRotation * MagnetHelper.Facing(outward, axis);
        return true;
    }
}
