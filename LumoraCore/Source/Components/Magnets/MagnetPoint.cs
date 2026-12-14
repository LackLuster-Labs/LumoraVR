// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using Lumora.Core.Math;

namespace Lumora.Core.Components.Magnets;

// surface guides (plane, sphere) UP is the normal. directional guides (line, ring) FORWARD along rail or radius -xlinka

[ComponentCategory("Interaction/Magnets")]
public class MagnetPoint : MagnetGuide
{
    public override bool Constrain(in float3 worldPosition, in floatQ worldRotation, out float3 position, out floatQ rotation)
    {
        var slot = Slot;
        if (slot == null || slot.IsDestroyed)
        {
            position = worldPosition;
            rotation = worldRotation;
            return false;
        }
        position = slot.GlobalPosition;
        rotation = slot.GlobalRotation;
        return true;
    }
}
