// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System.Collections.Generic;
using Lumora.Core.Math;

namespace Lumora.Core.Components.Gizmos;

public abstract class RendererBoundsGizmo : ComponentGizmo
{
    protected override color BaseTint => new(1f, 0.65f, 0.25f, 0.85f);

    // a renderer's mesh can be swapped, bounds come from whatever it names
    protected override bool ShapeFieldsVary => true;

    protected override void BuildWire(GizmoWireBuilder wire)
    {
        var target = TargetComponent;
        if (target == null)
            return;
        if (!SlotBoundsHelper.TryGetRendererLocalBounds(target, out var bounds))
            return; // mesh still loading or none assigned, nothing honest to draw
        wire.Box(bounds);
    }
}
