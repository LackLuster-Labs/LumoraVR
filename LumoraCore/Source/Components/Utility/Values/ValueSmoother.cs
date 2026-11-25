// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using Lumora.Core.Math;
using Lumora.Core.Networking.Sync;

namespace Lumora.Core.Components.Utility;

// positive update order, has to run after the values producer or this lags a frame behind forever -xlinka
[ComponentCategory("Utility/Values")]
[DefaultUpdateOrder(100)]
[ComponentGenericTypes(
    typeof(float), typeof(double), typeof(int), typeof(long),
    typeof(float2), typeof(float3), typeof(float4), typeof(floatQ),
    typeof(color), typeof(colorHDR))]
public class ValueSmoother<T> : Component
{
    public readonly Sync<T> TargetValue;

    // higher is snappier, 0 holds still
    public readonly Sync<float> Speed;

    // a write to the smoothed field becomes the new target, so a slider, script or grab eases there instead of
    // snapping and getting pulled back
    public readonly Sync<bool> WriteBack;

    public readonly HoldingFieldDrive<T> Value;

    public static bool IsValidGenericType => DrivenValueTypes.SupportsBlend(typeof(T));

    public ValueSmoother()
    {
        TargetValue = new Sync<T>(this, SyncCoder.GetDefault<T>());
        Speed = new Sync<float>(this, 8f);
        WriteBack = new Sync<bool>(this, false);
        Value = new HoldingFieldDrive<T>(this) { LocalValueOnly = true };
        Value.Holds = () => WriteBack.Value;
        Value.SetupValueSetHook((_, value) => TargetValue.Value = value);
    }

    public override void OnUpdate(float delta)
    {
        var blend = ValueOps<T>.Blend;
        if (blend == null || !Value.IsLinkValid)
            return;

        float speed = Speed.Value;
        if (speed <= 0f || delta <= 0f)
            return;

        // read back from the driven field, a private copy goes stale on any other write and the smoother yanks it straight back
        float factor = 1f - MathF.Exp(-speed * delta);
        Value.SetValue(blend(Value.DrivenValue, TargetValue.Value, factor));
    }
}
