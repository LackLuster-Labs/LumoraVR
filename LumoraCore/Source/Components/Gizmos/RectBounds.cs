// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using Helio.UI;
using Lumora.Core.Math;

namespace Lumora.Core.Components.Gizmos;

// a canvas element is drawn where its rect says, not where its slot sits, so its gizmo box, its rig and a move all go
// by the rect. the canvas plane is the canvas slots z=0, scroll offsets included - xlinka
public static class RectBounds
{
    // laid out on a canvas, the canvas slot itself counts too
    public static bool IsElement(Slot? slot, out RectTransform rect, out Canvas canvas)
    {
        rect = null!;
        canvas = null!;
        if (slot is not { IsDestroyed: false } || slot.GetComponent<RectTransform>() is not { IsDestroyed: false } found
            || found.Canvas is not { IsDestroyed: false } owner || owner.Slot is not { IsDestroyed: false })
            return false;
        rect = found;
        canvas = owner;
        return true;
    }

    // below the canvas slot, what the gizmo moves by its rect instead of its slot
    public static bool IsChild(Slot? slot, out RectTransform rect, out Canvas canvas)
        => IsElement(slot, out rect, out canvas) && !ReferenceEquals(canvas.Slot, slot);

    private static void Corners(RectTransform rect, Canvas canvas, Span<float3> into)
    {
        var area = rect.ArrangedRect;
        var shift = canvas.ScrollOffsetOf(rect.Slot);
        var min = area.Min + shift;
        var max = area.Max + shift;
        var plane = canvas.Slot;
        into[0] = plane.LocalPointToGlobal(canvas.CanvasToLocal(new float2(min.x, min.y)));
        into[1] = plane.LocalPointToGlobal(canvas.CanvasToLocal(new float2(max.x, min.y)));
        into[2] = plane.LocalPointToGlobal(canvas.CanvasToLocal(new float2(max.x, max.y)));
        into[3] = plane.LocalPointToGlobal(canvas.CanvasToLocal(new float2(min.x, max.y)));
    }

    // the rect as a flat box in the targets own space, for the gizmo outline
    public static bool TryLocalBounds(Slot target, out BoundingBox bounds)
    {
        bounds = default;
        if (!IsElement(target, out var rect, out var canvas))
            return false;
        Span<float3> corners = stackalloc float3[4];
        Corners(rect, canvas, corners);
        bounds = BoundingBox.Empty;
        for (int i = 0; i < 4; i++)
            bounds.Encapsulate(target.GlobalPointToLocal(corners[i]));
        return float.IsFinite(bounds.Min.x) && float.IsFinite(bounds.Max.x);
    }

    public static float3 Center(RectTransform rect, Canvas canvas)
    {
        Span<float3> corners = stackalloc float3[4];
        Corners(rect, canvas, corners);
        return (corners[0] + corners[2]) * 0.5f;
    }

    // a world move as canvas units, scale and facing taken off by the canvas slot
    public static float2 ToCanvas(Canvas canvas, in float3 worldDelta)
    {
        var local = canvas.Slot.GlobalVectorToLocal(worldDelta);
        return new float2(canvas.FaceBackward.Value ? -local.x : local.x, local.y) / canvas.SlotPerUnit;
    }

    // the deepest element under a ray on a canvas, null when the ray misses it
    public static Slot? ElementUnder(Canvas canvas, in float3 origin, in float3 direction)
        => canvas.TryResolveUISlot(origin, direction, out var slot, out _) ? slot : null;
}
