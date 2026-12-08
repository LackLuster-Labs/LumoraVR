// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Lumora.Core.Math;
using Lumora.Simulation.Particles;
using Lumora.Simulation.Particles.Modules;
using Lumora.Script;

namespace Lumora.Core.Components;

[ComponentCategory("Rendering/Particles")]
public sealed class ParticleSizeBySpeed : ParticleModuleBase
{
    [Group("Speed Range")]
    [Quantity(typeof(SpeedKind))]
    public readonly Sync<float> MinSpeed = new();
    [Quantity(typeof(SpeedKind))]
    public readonly Sync<float> MaxSpeed = new();

    [Group("Multiplier")]
    public readonly Sync<float> MinMultiplier = new();
    public readonly Sync<float> MaxMultiplier = new();

    // keys 0 at MinSpeed to 1 at MaxSpeed
    public readonly SyncFieldList<float> Times = new();

    // size multiplier per key, one per Times entry
    public readonly SyncFieldList<float> Values = new();

    [Group("Axes")]
    public readonly Sync<bool> ApplyX = new();
    public readonly Sync<bool> ApplyY = new();
    public readonly Sync<bool> ApplyZ = new();

    [Group("Size Limits")]
    [Quantity(typeof(DistanceKind))]
    [OldName("ResultClampMin")]
    public readonly Sync<float3> MinSize = new();
    [Quantity(typeof(DistanceKind))]
    [OldName("ResultClampMax")]
    public readonly Sync<float3> MaxSize = new();

    private readonly FloatCurve _curve = new();
    private int _lastRevision = -1;

    public override void OnInit()
    {
        base.OnInit();
        MaxSpeed.Value = 10f;
        MaxMultiplier.Value = 4f;
        ApplyX.Value = true;
        ApplyY.Value = true;
        ApplyZ.Value = true;
        MinSize.Value = float3.Zero;
        MaxSize.Value = new float3(float.PositiveInfinity, float.PositiveInfinity, float.PositiveInfinity);
    }

    internal override ParticleSimModule CreateSimModule() => new SizeMultiplierBySpeed();

    internal override void PushParameters(ParticleSimModule module)
    {
        var size = (SizeMultiplierBySpeed)module;
        size.MinSpeed = MinSpeed.Value;
        size.MaxSpeed = MaxSpeed.Value;
        size.MinMultiplier = MinMultiplier.Value;
        size.MaxMultiplier = MaxMultiplier.Value;
        size.ApplyX = ApplyX.Value;
        size.ApplyY = ApplyY.Value;
        size.ApplyZ = ApplyZ.Value;
        size.MinResult = MinSize.Value;
        size.MaxResult = MaxSize.Value;

        ParticleCurveHelper.Rebuild(Times, Values, _curve, ref _lastRevision);
        size.Curve = _curve;
    }
}
