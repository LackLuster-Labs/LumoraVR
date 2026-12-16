// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Lumora.Core.Math;
using Lumora.Script;

namespace Lumora.Core.Components.Magnets;

// a flat area with edges like a notice board or a fridge door. items land flat on its +Z side with its rotation
[ComponentCategory("Interaction/Magnets")]
public class MagnetSheet : MagnetGuide
{
    [Quantity(typeof(DistanceKind))]
    public readonly Sync<float2> Size;

    public MagnetSheet()
    {
        Size = new Sync<float2>(this, float2.One);
    }

    public override bool Constrain(in float3 worldPosition, in floatQ worldRotation, out float3 position, out floatQ rotation)
    {
        position = worldPosition;
        rotation = worldRotation;
        var slot = Slot;
        if (slot == null || slot.IsDestroyed)
            return false;
        var local = slot.GlobalPointToLocal(worldPosition);
        var half = Size.Value * 0.5f;
        if (!(System.MathF.Abs(local.x) <= half.x) || !(System.MathF.Abs(local.y) <= half.y))
            return false;
        position = slot.LocalPointToGlobal(new float3(local.x, local.y, 0f));
        rotation = slot.GlobalRotation;
        return true;
    }
}
