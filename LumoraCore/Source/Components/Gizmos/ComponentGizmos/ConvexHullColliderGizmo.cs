// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System.Collections.Generic;
using Lumora.Core.Math;

namespace Lumora.Core.Components.Gizmos;

// Extents come from hull geometry; there is no resizable extent field.
[ComponentCategory("Utility/Gizmos")]
[GizmoForComponent(typeof(ConvexHullCollider))]
public class ConvexHullColliderGizmo : ColliderGizmo<ConvexHullCollider>
{
    protected override bool ShapeFieldsVary => true;

    protected override void CollectExtentFields(ConvexHullCollider collider, List<IChangeable> fields)
    {
        // Points is a sync list and raises no change event, of course, so an edited hull redraws on the colliders
        // next change not the point -xlinka
        fields.Add(collider.Mesh);
        fields.Add(collider.MinPointDistance);
        if (collider.Mesh.Target is { IsDestroyed: false } mesh)
            fields.Add(mesh);
    }

    protected override void BuildWire(GizmoWireBuilder wire)
    {
        var collider = Collider;
        if (collider == null)
            return;
        var bounds = collider.GetLocalBounds();
        if (bounds.Min.x > bounds.Max.x || bounds.Min.y > bounds.Max.y || bounds.Min.z > bounds.Max.z)
            return;
        wire.Box(bounds);
    }
}
