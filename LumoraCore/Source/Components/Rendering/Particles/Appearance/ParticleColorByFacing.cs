// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Lumora.Core.Math;
using Lumora.Simulation.Particles;
using Lumora.Simulation.Particles.Modules;

namespace Lumora.Core.Components;

// AlignedColor along the reference direction, OppositeColor against it, OrthogonalColor side on
// uses the rotation at the end of the step
[ComponentCategory("Rendering/Particles")]
public sealed class ParticleColorByFacing : ParticleModuleBase
{
    // particle-local axis that counts as its pointing direction
    public readonly Sync<float3> Axis = new();

    // sim space
    public readonly Sync<float3> ReferenceDirection = new();

    public readonly Sync<colorHDR> AlignedColor = new();
    public readonly Sync<colorHDR> OrthogonalColor = new();
    public readonly Sync<colorHDR> OppositeColor = new();

    public override void OnInit()
    {
        base.OnInit();
        Axis.Value = float3.Forward;
        ReferenceDirection.Value = float3.Forward;
        AlignedColor.Value = colorHDR.White;
        OrthogonalColor.Value = colorHDR.White;
        OppositeColor.Value = colorHDR.White;
    }

    internal override ParticleSimModule CreateSimModule() => new ColorByFacing();

    internal override void PushParameters(ParticleSimModule module)
    {
        var color = (ColorByFacing)module;
        color.Axis = Axis.Value;
        color.ReferenceDirection = ReferenceDirection.Value;
        color.AlignedColor = AlignedColor.Value;
        color.OrthogonalColor = OrthogonalColor.Value;
        color.OppositeColor = OppositeColor.Value;
    }
}
