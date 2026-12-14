// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Lumora.Core.Math;
using Lumora.Simulation.Particles;

namespace Lumora.Core.Components;

[ComponentCategory("Rendering/Particles")]
public sealed class ParticlePivotBySpeed : ParticleModuleBase
{
    // shift per m/s of speed. forward by default, the axis a stretched billboard grows along
    [Group("Pivot")]
    public readonly Sync<float3> BaseOffset = new();

    [Group("Clamp")]
    public readonly Sync<float3> ClampMin = new();
    public readonly Sync<float3> ClampMax = new();

    public override void OnInit()
    {
        base.OnInit();
        BaseOffset.Value = float3.Forward;
        ClampMin.Value = new float3(float.NegativeInfinity, float.NegativeInfinity, float.NegativeInfinity);
        ClampMax.Value = new float3(float.PositiveInfinity, float.PositiveInfinity, float.PositiveInfinity);
    }

    internal override ParticleSimModule CreateSimModule() => new Simulation.Particles.Modules.PivotBySpeed();

    internal override void PushParameters(ParticleSimModule module)
    {
        var pivot = (Simulation.Particles.Modules.PivotBySpeed)module;
        pivot.BaseOffset = BaseOffset.Value;
        pivot.ClampMin = ClampMin.Value;
        pivot.ClampMax = ClampMax.Value;
    }
}
