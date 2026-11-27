// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Lumora.Core.Math;
using Lumora.Simulation.Particles;
using Lumora.Simulation.Particles.Modules;

namespace Lumora.Core.Components;

[ComponentCategory("Rendering/Particles")]
public sealed class ParticleColorByDirection : ParticleModuleBase
{
    // sim space
    public readonly Sync<float3> ReferenceDirection = new();

    public readonly Sync<colorHDR> AlignedColor = new();
    public readonly Sync<colorHDR> OrthogonalColor = new();
    public readonly Sync<colorHDR> OppositeColor = new();

    public override void OnInit()
    {
        base.OnInit();
        ReferenceDirection.Value = float3.Forward;
        AlignedColor.Value = colorHDR.White;
        OrthogonalColor.Value = colorHDR.White;
        OppositeColor.Value = colorHDR.White;
    }

    internal override ParticleSimModule CreateSimModule() => new ColorByVelocityDirection();

    internal override void PushParameters(ParticleSimModule module)
    {
        var color = (ColorByVelocityDirection)module;
        color.ReferenceDirection = ReferenceDirection.Value;
        color.AlignedColor = AlignedColor.Value;
        color.OrthogonalColor = OrthogonalColor.Value;
        color.OppositeColor = OppositeColor.Value;
    }
}
