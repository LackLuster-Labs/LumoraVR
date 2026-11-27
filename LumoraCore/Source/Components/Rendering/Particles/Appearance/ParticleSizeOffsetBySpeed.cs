// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Lumora.Core.Math;
using Lumora.Simulation.Particles;
using Lumora.Script;

namespace Lumora.Core.Components;

[ComponentCategory("Rendering/Particles")]
public sealed class ParticleSizeOffsetBySpeed : ParticleModuleBase
{
    // metres of size per m/s of velocity, per axis
    [Group("Velocity")]
    public readonly Sync<float3> VelocityMultiplier = new();

    [Group("Offset Clamp")]
    [Quantity(typeof(DistanceKind))]
    public readonly Sync<float3> OffsetClampMin = new();
    [Quantity(typeof(DistanceKind))]
    public readonly Sync<float3> OffsetClampMax = new();

    [Group("Result Clamp")]
    [Quantity(typeof(DistanceKind))]
    public readonly Sync<float3> ResultClampMin = new();
    [Quantity(typeof(DistanceKind))]
    public readonly Sync<float3> ResultClampMax = new();

    public override void OnInit()
    {
        base.OnInit();
        VelocityMultiplier.Value = float3.Zero;

        var negative = new float3(float.NegativeInfinity, float.NegativeInfinity, float.NegativeInfinity);
        var positive = new float3(float.PositiveInfinity, float.PositiveInfinity, float.PositiveInfinity);
        OffsetClampMin.Value = negative;
        OffsetClampMax.Value = positive;
        ResultClampMin.Value = float3.Zero;
        ResultClampMax.Value = positive;
    }

    internal override ParticleSimModule CreateSimModule() => new Simulation.Particles.Modules.SizeOffsetByVelocity();

    internal override void PushParameters(ParticleSimModule module)
    {
        var size = (Simulation.Particles.Modules.SizeOffsetByVelocity)module;
        size.VelocityMultiplier = VelocityMultiplier.Value;
        size.OffsetClampMin = OffsetClampMin.Value;
        size.OffsetClampMax = OffsetClampMax.Value;
        size.ResultClampMin = ResultClampMin.Value;
        size.ResultClampMax = ResultClampMax.Value;
    }
}
