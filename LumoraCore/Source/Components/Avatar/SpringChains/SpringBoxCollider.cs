// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Lumora.Core;
using Lumora.Core.Math;
using Lumora.Script;

namespace Lumora.Core.Components;

// resting and penetrating particles get pushed out through the nearest box face
[ComponentCategory("Physics/Spring Chains")]
public class SpringBoxCollider : Component, ISpringCollider
{
    [Quantity(typeof(DistanceKind))]
    public readonly Sync<float3> Size;
    [Quantity(typeof(DistanceKind))]
    public readonly Sync<float3> Offset;

    // keeps particles inside, for hair or fluff that must stay within the shape
    public readonly Sync<bool> Inside;

    public SpringBoxCollider()
    {
        Size = new Sync<float3>(this, new float3(0.5f, 0.5f, 0.5f));
        Offset = new Sync<float3>(this, float3.Zero);
        Inside = new Sync<bool>(this, false);
    }

    public bool TryGetShape(out SpringColliderShape shape)
    {
        if (!Enabled || Slot == null || Slot.IsDestroyed)
        {
            shape = default;
            return false;
        }

        var gs = Slot.GlobalScale;
        var size = Size.Value;
        var halfSize = new float3(
            System.MathF.Abs(size.x) * 0.5f,
            System.MathF.Abs(size.y) * 0.5f,
            System.MathF.Abs(size.z) * 0.5f);
        var invScale = new float3(
            1f / System.MathF.Max(System.MathF.Abs(gs.x), 1e-4f),
            1f / System.MathF.Max(System.MathF.Abs(gs.y), 1e-4f),
            1f / System.MathF.Max(System.MathF.Abs(gs.z), 1e-4f));

        shape = SpringColliderShape.FromBox(
            Slot.LocalToWorld, Slot.WorldToLocal, Offset.Value, in halfSize, in invScale);
        shape.Inside = Inside.Value;
        return true;
    }
}
