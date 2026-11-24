// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Lumora.Core.Math;

namespace Lumora.Core.Components;

public interface IDynamicBoneCollider : IWorldElement
{
    // world space snapshot for the frame, false when disabled or the slot is gone
    // callers snapshot once per frame, the per-particle path must never reach back into the slot
    bool TryGetShape(out DynamicBoneColliderShape shape);

    // one-shot for non-batching callers, prefer TryGetShape + Resolve
    bool ResolveParticle(ref float3 worldPosition, float particleRadius)
        => TryGetShape(out var shape) && shape.Resolve(ref worldPosition, particleRadius);
}
