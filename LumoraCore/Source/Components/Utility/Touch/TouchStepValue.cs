// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Lumora.Core.Components.Touch;
using Lumora.Core.Math;
using Lumora.Core.Networking.Sync;

namespace Lumora.Core.Components.Utility;

[ComponentCategory("Interaction/Touch")]
[ComponentGenericTypes(
    typeof(int), typeof(long), typeof(float), typeof(double),
    typeof(float2), typeof(float3), typeof(float4), typeof(floatQ),
    typeof(color), typeof(colorHDR))]
public class TouchStepValue<T> : TouchResponder
{
    public readonly SyncRef<IField<T>> TargetValue;

    // negative steps down
    public readonly Sync<T> Delta;

    public readonly Sync<T> Min;

    public readonly Sync<T> Max;

    public readonly Sync<bool> Wrap;

    public readonly Sync<bool> UseRange;

    public static bool IsValidGenericType => DrivenValueTypes.SupportsStep(typeof(T));

    public TouchStepValue()
    {
        TargetValue = new SyncRef<IField<T>>(this);
        Delta = new Sync<T>(this, SyncCoder.GetDefault<T>());
        Min = new Sync<T>(this, SyncCoder.GetDefault<T>());
        Max = new Sync<T>(this, SyncCoder.GetDefault<T>());
        Wrap = new Sync<bool>(this, false);
        UseRange = new Sync<bool>(this, false);
    }

    protected override void Fire(TouchContact contact, User? actor)
    {
        var target = TargetValue.Target;
        var step = ValueOps<T>.Step;
        if (target == null || !target.CanWrite || step == null)
            return;

        var value = step(target.Value, Delta.Value);

        if (UseRange.Value)
        {
            var limit = Wrap.Value ? ValueOps<T>.Wrap : ValueOps<T>.Clamp;
            if (limit != null)
                value = limit(value, Min.Value, Max.Value);
        }

        target.Value = value;
    }
}
