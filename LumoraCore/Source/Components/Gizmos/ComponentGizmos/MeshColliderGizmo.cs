// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System.Collections.Generic;
using Lumora.Core.Math;

namespace Lumora.Core.Components.Gizmos;

// Extents come from mesh geometry; there is no resizable extent field.
[ComponentCategory("Utility/Gizmos")]
[GizmoForComponent(typeof(MeshCollider))]
public class MeshColliderGizmo : ColliderGizmo<MeshCollider>
{
    // the mesh ref can be repointed any time, bounds come from whatever it names
    protected override bool ShapeFieldsVary => true;

    protected override void CollectExtentFields(MeshCollider collider, List<IChangeable> fields)
    {
        fields.Add(collider.Mesh);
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
            return; // no mesh yet or an empty one, draw nothing not a box at the origin
        wire.Box(bounds);
    }
}
