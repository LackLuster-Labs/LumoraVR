// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using Lumora.Core.Math;
using Lumora.Script;

namespace Lumora.Core.Components;

[ComponentCategory("Utility/Transforms")]
public class RingPointSource : Component, IPointSource
{
    [Quantity(typeof(DistanceKind))]
    public readonly Sync<float> Radius;
    [OldName("Shell")]
    public readonly Sync<bool> EdgeOnly;

    public RingPointSource()
    {
        Radius = new Sync<float>(this, 1f);
        EdgeOnly = new Sync<bool>(this, false);
    }

    public float3 GeneratePoint(Slot? space = null)
    {
        space ??= World.RootSlot;
        float angle = Random.Shared.NextSingle() * MathF.PI * 2f;
        // sqrt for uniform area density, shell pins to the rim
        float r = EdgeOnly.Value ? Radius.Value : MathF.Sqrt(Random.Shared.NextSingle()) * Radius.Value;
        var local = new float3(MathF.Cos(angle) * r, 0f, MathF.Sin(angle) * r);
        return Slot.LocalPointToSpace(local, space);
    }
}
