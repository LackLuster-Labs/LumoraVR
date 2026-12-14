// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Lumora.Core.Math;
using Lumora.Simulation.Particles;
using Lumora.Simulation.Particles.Modules;
using Lumora.Script;

namespace Lumora.Core.Components;

[ComponentCategory("Rendering/Particles")]
public sealed class ParticleColorBySpeed : ParticleModuleBase
{
    [Quantity(typeof(SpeedKind))]
    public readonly Sync<float> MinSpeed = new();
    [Quantity(typeof(SpeedKind))]
    public readonly Sync<float> MaxSpeed = new();
    public readonly Sync<colorHDR> MinColor = new();
    public readonly Sync<colorHDR> MaxColor = new();

    public override void OnInit()
    {
        base.OnInit();
        MaxSpeed.Value = 1f;
        MinColor.Value = colorHDR.Black;
        MaxColor.Value = colorHDR.White;
    }

    internal override ParticleSimModule CreateSimModule() => new ColorBySpeed();

    internal override void PushParameters(ParticleSimModule module)
    {
        var color = (ColorBySpeed)module;
        color.MinSpeed = MinSpeed.Value;
        color.MaxSpeed = MaxSpeed.Value;
        color.MinColor = MinColor.Value;
        color.MaxColor = MaxColor.Value;
    }
}
