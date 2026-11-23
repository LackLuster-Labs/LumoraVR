// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System.Collections.Generic;
using Lumora.Core.Math;
using Lumora.Core.Components.Avatar;

namespace Lumora.Core.Components.Gizmos;

[ComponentCategory("Utility/Gizmos")]
[GizmoForComponent(typeof(Seat))]
public class SeatGizmo : ComponentGizmo
{
    // teal, apart from the amber interaction chrome
    protected override color BaseTint => new(0.4f, 0.9f, 0.8f, 0.85f);

    // seat marker is a fixed size in the seat's own space, no shape fields
    protected override void CollectShapeFields(List<IChangeable> fields)
    {
    }

    protected override void BuildWire(GizmoWireBuilder wire)
    {
        if (TargetAs<Seat>() == null)
            return;

        // plane the occupant's hips land on, seat's own XZ
        var a = new float3(-PanHalf, 0f, -PanHalf);
        var b = new float3(PanHalf, 0f, -PanHalf);
        var c = new float3(PanHalf, 0f, PanHalf);
        var d = new float3(-PanHalf, 0f, PanHalf);
        wire.Line(a, b); wire.Line(b, c); wire.Line(c, d); wire.Line(d, a);
        wire.Line(a, c); wire.Line(b, d);

        wire.Line(float3.Zero, float3.Up * UpLength);
        wire.Arrow(float3.Zero, float3.Backward, FacingLength, FacingLength * 0.25f);
    }

    private const float PanHalf = 0.2f;
    private const float UpLength = 0.5f;
    private const float FacingLength = 0.35f;
}
