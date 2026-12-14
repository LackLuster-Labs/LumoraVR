// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using Lumora.Core.Math;

namespace Lumora.Core.Components.Gizmos;

// world metres, opts out of the scale mirror cos DistanceScale already folds in the groups scale and the LOD bias -xlinka
[ComponentCategory("Utility/Gizmos")]
[GizmoForComponent(typeof(LodGroup))]
public class LodGroupGizmo : ComponentGizmo
{
    private readonly List<ExtentHandle> _levelHandles = new();

    protected override bool ShapeUsesTargetScale => false;

    // levels come and go, each with its own distance field
    protected override bool ShapeFieldsVary => true;

    protected override color BaseTint => new(0.85f, 0.75f, 1f, 0.8f);

    protected override void CollectShapeFields(List<IChangeable> fields)
    {
        if (TargetAs<LodGroup>() is not { } group)
            return;
        // sync lists raise no change event or owner mark, ffs, so a level added or removed shows on the groups next change -xlinka
        fields.Add(group.CullBeyondLast);
        fields.Add(group.IgnoreScale);
        for (int i = 0; i < group.Levels.Count; i++)
        {
            if (group.Levels[i] is { } level)
                fields.Add(level.Distance);
        }
    }

    protected override void BuildWire(GizmoWireBuilder wire)
    {
        if (TargetAs<LodGroup>() is not { } group)
            return;

        int count = group.Levels.Count;
        for (int i = 0; i < count; i++)
        {
            var (_, end) = group.BandFor(i);
            if (end <= 0f)
                continue; // the last band runs for ever when nothing is culled beyond it

            wire.Tint = ShadeFor(i, count);
            wire.Circle(float3.Zero, float3.Up, end, RingSegments);
            // short riser at the pad's bearing so a ring lying in the floor is still findable when standing on it
            wire.Line(new float3(end, 0f, 0f), new float3(end, RiserHeight, 0f));
        }
        wire.Tint = BaseTint;
    }

    protected override void BuildHandles() => RebuildLevelHandles();

    protected override void LayoutHandles()
    {
        if (TargetAs<LodGroup>() is not { } group)
            return;

        RebuildLevelHandles();

        float scale = group.DistanceScale;
        int count = group.Levels.Count;
        for (int i = 0; i < _levelHandles.Count; i++)
        {
            var handle = _levelHandles[i];
            if (i >= count || group.Levels[i] is not { } level)
            {
                HideHandle(handle);
                continue;
            }

            // the pad drags the AUTHORED distance but sits at the scaled one, so hand movement divides by their ratio
            handle.FloatField.Target = level.Distance;
            handle.DistancePerUnit.Value = MathF.Max(scale, 1e-4f);
            PlaceHandle(handle, new float3(MathF.Max(0f, level.Distance.Value) * scale, RiserHeight, 0f));
        }
    }

    // pads built up to a fixed ceiling and shown per level, never created and destroyed as levels change
    // a slot rebuild mid-drag drops the drag and eight is more levels than anything sane authors
    private void RebuildLevelHandles()
    {
        if (TargetAs<LodGroup>() is not { } group)
            return;

        int wanted = System.Math.Min(group.Levels.Count, MaxLevelHandles);
        for (int i = _levelHandles.Count; i < wanted; i++)
        {
            var handle = AddHandle($"Level{i}", float3.Right, (IField<float>?)null, 1f,
                GizmoMaterialKind.Center, MinimumDistance);
            handle.ValueName.Value = "LOD Distance";
            _levelHandles.Add(handle);
        }
    }

    private static color ShadeFor(int index, int count)
    {
        float t = count <= 1 ? 0f : index / (float)(count - 1);
        return new color(0.95f - 0.35f * t, 0.8f - 0.2f * t, 1f, 0.85f - 0.25f * t);
    }

    private const int RingSegments = 48;
    private const float RiserHeight = 0.15f;
    private const float MinimumDistance = 0.01f;
    private const int MaxLevelHandles = 8;
}
