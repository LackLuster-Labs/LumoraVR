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

    [Group("Offset Limits")]
    [Quantity(typeof(DistanceKind))]
    [OldName("OffsetClampMin")]
    public readonly Sync<float3> MinOffset = new();
    [Quantity(typeof(DistanceKind))]
    [OldName("OffsetClampMax")]
    public readonly Sync<float3> MaxOffset = new();

    [Group("Size Limits")]
    [Quantity(typeof(DistanceKind))]
    [OldName("ResultClampMin")]
    public readonly Sync<float3> MinSize = new();
    [Quantity(typeof(DistanceKind))]
    [OldName("ResultClampMax")]
    public readonly Sync<float3> MaxSize = new();

    public override void OnInit()
    {
        base.OnInit();
        VelocityMultiplier.Value = float3.Zero;

        var negative = new float3(float.NegativeInfinity, float.NegativeInfinity, float.NegativeInfinity);
        var positive = new float3(float.PositiveInfinity, float.PositiveInfinity, float.PositiveInfinity);
        MinOffset.Value = negative;
        MaxOffset.Value = positive;
        MinSize.Value = float3.Zero;
        MaxSize.Value = positive;
    }

    internal override ParticleSimModule CreateSimModule() => new Simulation.Particles.Modules.SizeOffsetBySpeed();

    internal override void PushParameters(ParticleSimModule module)
    {
        var size = (Simulation.Particles.Modules.SizeOffsetBySpeed)module;
        size.VelocityMultiplier = VelocityMultiplier.Value;
        size.MinOffset = MinOffset.Value;
        size.MaxOffset = MaxOffset.Value;
        size.MinResult = MinSize.Value;
        size.MaxResult = MaxSize.Value;
    }
}
