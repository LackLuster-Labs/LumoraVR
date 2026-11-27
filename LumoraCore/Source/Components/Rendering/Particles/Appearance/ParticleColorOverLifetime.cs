// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Lumora.Core.Math;
using Lumora.Simulation.Particles;
using Lumora.Simulation.Particles.Modules;

namespace Lumora.Core.Components;

// takes the colour over from StartColor/EndColor, the systems own size stays, see SizeColorEnvelope
[ComponentCategory("Rendering/Particles")]
public sealed class ParticleColorOverLifetime : ParticleModuleBase
{
    public readonly Sync<colorHDR> StartColor = new();
    public readonly Sync<colorHDR> EndColor = new();

    public override void OnInit()
    {
        base.OnInit();
        StartColor.Value = colorHDR.White;
        EndColor.Value = colorHDR.Transparent;
    }

    internal override ParticleSimModule CreateSimModule() => new ColorOverLifetimeStartEnd();

    internal override void PushParameters(ParticleSimModule module)
    {
        var color = (ColorOverLifetimeStartEnd)module;
        color.StartColor = StartColor.Value;
        color.EndColor = EndColor.Value;
    }
}
