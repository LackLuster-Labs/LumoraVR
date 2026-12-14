// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Lumora.Core;
using Lumora.Core.Math;
using Lumora.Core.Physics;
using Lumora.Script;

namespace Lumora.Core.Components;

[ComponentCategory("Physics/Colliders")]
public class ConeCollider : Collider
{
    [Quantity(typeof(DistanceKind))]
    public readonly Sync<float> Height;
    [Quantity(typeof(DistanceKind))]
    public readonly Sync<float> Radius;

    public ConeCollider()
    {
        Height = new Sync<float>(this, 1f);
        Radius = new Sync<float>(this, 0.5f);
    }

    public override void OnAwake()
    {
        base.OnAwake();
        Height.OnChanged += _ => RunApplyChanges();
        Radius.OnChanged += _ => RunApplyChanges();
    }

    public override BoundingBox GetLocalBounds()
    {
        var half = new float3(Radius.Value, Height.Value * 0.5f, Radius.Value);
        return new BoundingBox(Offset.Value - half, Offset.Value + half);
    }
}
