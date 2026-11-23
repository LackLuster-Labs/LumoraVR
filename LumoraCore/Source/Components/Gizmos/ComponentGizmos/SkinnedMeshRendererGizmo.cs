// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System.Collections.Generic;
using Lumora.Core.Math;

namespace Lumora.Core.Components.Gizmos;

[ComponentCategory("Utility/Gizmos")]
[GizmoForComponent(typeof(SkinnedMeshRenderer))]
public class SkinnedMeshRendererGizmo : RendererBoundsGizmo
{
    protected override void CollectShapeFields(List<IChangeable> fields)
    {
        if (TargetAs<SkinnedMeshRenderer>() is { } renderer)
            fields.Add(renderer.MeshAsset);
    }
}
