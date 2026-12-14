// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System.IO;
using Lumora.Core.Math;
using Lumora.Core.Networking.Sync;
using Lumora.Core.Persistence;

namespace Lumora.Core.Components.Utility;

// sorted at sample time, keeping the replicated stops ordered reorders the datamodel under concurrent editors, right
// mess
// no ColorGradient or FloatCurve, plain array keys, no sync members, no inspector edits or per-stop replication
[ComponentCategory("Utility/Values")]
[DefaultUpdateOrder(-100)]
[ComponentGenericTypes(
    typeof(float), typeof(double), typeof(int), typeof(long),
    typeof(float2), typeof(float3), typeof(float4), typeof(floatQ),
    typeof(color), typeof(colorHDR))]
public class ValueGradient<T> : Component
{
    // point a drive or a mapper at this
    [Range(0f, 1f, "0.00")]
    public readonly Sync<float> Progress;

    // off snaps to the stop at or before Progress
    public readonly Sync<bool> Interpolate;

    public readonly SyncList<GradientStop<T>> Stops;

    public readonly FieldDrive<T> Target;

    public static bool IsValidGenericType => DrivenValueTypes.SupportsBlend(typeof(T));

    private ChangeFollow? _follow;

    public ValueGradient()
    {
        Progress = new Sync<float>(this, 0f);
        Interpolate = new Sync<bool>(this, true);
        Stops = new SyncList<GradientStop<T>>();
        Target = new FieldDrive<T>(this) { LocalValueOnly = true };
    }

    public GradientStop<T> AddStop(float position, T value)
    {
        var stop = Stops.Add();
        stop.Position.Value = position;
        stop.Value.Value = value;
        return stop;
    }

    // type default when there are no stops
    public T Sample(float progress)
    {
        GradientStop<T>? before = null;
        GradientStop<T>? after = null;

        foreach (var stop in Stops.Elements)
        {
            float position = stop.Position.Value;
            if (position <= progress)
            {
                if (before == null || position > before.Position.Value)
                    before = stop;
            }
            else if (after == null || position < after.Position.Value)
            {
                after = stop;
            }
        }

        if (before == null && after == null)
            return SyncCoder.GetDefault<T>();
        if (before == null)
            return after!.Value.Value;
        if (after == null || !Interpolate.Value)
            return before.Value.Value;

        var blend = ValueOps<T>.Blend;
        if (blend == null)
            return before.Value.Value;

        float span = after.Position.Value - before.Position.Value;
        // two stops at the same position have no span, take the earlier one instead of dividing by zero
        if (span <= 0f)
            return before.Value.Value;
        return blend(before.Value.Value, after.Value.Value, (progress - before.Position.Value) / span);
    }

    public override void OnDestroy()
    {
        _follow?.Clear();
        base.OnDestroy();
    }

    public override void OnChanges()
    {
        base.OnChanges();
        var follow = _follow ??= new ChangeFollow(this);
        follow.Begin();
        follow.AddList(Stops);
        for (int i = 0; i < Stops.Count; i++)
        {
            var stop = Stops[i];
            follow.Add(stop?.Position);
            follow.Add(stop?.Value);
        }
        follow.Add(Target.Target);
        follow.End();

        if (Stops.Count == 0)
            return;
        follow.BeginQuiet();
        try
        {
            Target.SetValue(Sample(Progress.Value));
        }
        finally
        {
            follow.EndQuiet();
        }
    }
}
