// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Lumora.Core.Math;

namespace Lumora.Core.Components.Utility;

public abstract class RangeMapBase : Component
{
    public readonly SyncRef<IField<float>> Source;

    public readonly Sync<float> SourceMin;

    public readonly Sync<float> SourceMax;

    public readonly Sync<bool> Clamp;

    protected RangeMapBase()
    {
        Source = new SyncRef<IField<float>>(this);
        SourceMin = new Sync<float>(this, 0f);
        SourceMax = new Sync<float>(this, 1f);
        Clamp = new Sync<bool>(this, true);
    }

    // 0 at SourceMin, 1 at SourceMax
    protected float Progress
    {
        get
        {
            var source = Source.Target;
            float value = source?.Value ?? 0f;
            float span = SourceMax.Value - SourceMin.Value;
            // zero-width range, sit at 0 instead of dividing by zero. a NaN target spreads into transforms and is a
            // fucking nightmare to trace back here
            float unit = span == 0f ? 0f : (value - SourceMin.Value) / span;
            return Clamp.Value ? LuminaMath.Clamp(unit, 0f, 1f) : unit;
        }
    }

    // reverse path when the output was written directly, the same position along the range goes into the source so
    // grabbing or sliding the output moves the input
    protected void WriteSource(float unit)
    {
        var source = Source.Target;
        if (source == null || !source.CanWrite || !float.IsFinite(unit))
            return;
        if (Clamp.Value)
            unit = LuminaMath.Clamp(unit, 0f, 1f);
        source.Value = SourceMin.Value + (SourceMax.Value - SourceMin.Value) * unit;
    }

    // 0 at min, 1 at max, projected onto the segment so a value off the line lands on the nearest point
    protected static float UnitAlong(float min, float max, float value)
    {
        float span = max - min;
        return span == 0f ? 0f : (value - min) / span;
    }

    protected static float UnitAlong(in float2 min, in float2 max, in float2 value)
    {
        var span = max - min;
        float length = span.x * span.x + span.y * span.y;
        var at = value - min;
        return length == 0f ? 0f : (at.x * span.x + at.y * span.y) / length;
    }

    protected static float UnitAlong(in float3 min, in float3 max, in float3 value)
    {
        var span = max - min;
        float length = span.x * span.x + span.y * span.y + span.z * span.z;
        var at = value - min;
        return length == 0f ? 0f : (at.x * span.x + at.y * span.y + at.z * span.z) / length;
    }

    protected static float UnitAlong(in float4 min, in float4 max, in float4 value)
    {
        var span = max - min;
        float length = span.x * span.x + span.y * span.y + span.z * span.z + span.w * span.w;
        var at = value - min;
        return length == 0f ? 0f : (at.x * span.x + at.y * span.y + at.z * span.z + at.w * span.w) / length;
    }
}
