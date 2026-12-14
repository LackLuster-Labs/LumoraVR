// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Lumora.Core.Math;
using Lumora.Simulation.Particles;
using Lumora.Script;

namespace Lumora.Core.Components;

[ComponentCategory("Rendering/Particles")]
public sealed class ParticleSizeModifier : ParticleModuleBase
{
    [Group("Size")]
    public readonly Sync<float3> Multiplier = new();
    [Quantity(typeof(DistanceKind))]
    public readonly Sync<float3> Offset = new();

    [Group("Size Limits")]
    [Quantity(typeof(DistanceKind))]
    [OldName("SizeClampMin")]
    public readonly Sync<float3> MinSize = new();
    [Quantity(typeof(DistanceKind))]
    [OldName("SizeClampMax")]
    public readonly Sync<float3> MaxSize = new();

    public override void OnInit()
    {
        base.OnInit();
        Multiplier.Value = float3.One;
        Offset.Value = float3.Zero;
        MinSize.Value = float3.Zero;
        MaxSize.Value = new float3(float.PositiveInfinity, float.PositiveInfinity, float.PositiveInfinity);
    }

    internal override ParticleSimModule CreateSimModule() => new Simulation.Particles.Modules.SizeAdjust();

    internal override void PushParameters(ParticleSimModule module)
    {
        var size = (Simulation.Particles.Modules.SizeAdjust)module;
        size.Multiplier = Multiplier.Value;
        size.Offset = Offset.Value;
        size.MinClamp = MinSize.Value;
        size.MaxClamp = MaxSize.Value;
    }
}
