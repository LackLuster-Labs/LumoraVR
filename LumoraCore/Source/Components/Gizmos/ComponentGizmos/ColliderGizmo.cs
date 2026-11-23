// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System.Collections.Generic;
using Lumora.Core.Math;

namespace Lumora.Core.Components.Gizmos;

// All collider shapes use Collider.Offset for their center.
public abstract class ColliderGizmo<T> : ComponentGizmo where T : Collider
{
    // collider green, reads apart from lights and cameras at a glance
    protected override color BaseTint => new(0.35f, 0.95f, 0.45f, 0.85f);

    protected T? Collider => TargetAs<T>();

    // target local space
    protected float3 Center => Collider?.Offset.Value ?? float3.Zero;

    protected override void CollectShapeFields(List<IChangeable> fields)
    {
        var collider = Collider;
        if (collider == null)
            return;
        fields.Add(collider.Offset);
        CollectExtentFields(collider, fields);
    }

    // shape-specific fields on top of the offset every collider has
    protected abstract void CollectExtentFields(T collider, List<IChangeable> fields);
}
