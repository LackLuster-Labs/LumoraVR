// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using Lumora.Core.Math;
using Lumora.Simulation.Particles;
using Lumora.Simulation.Particles.Modules;
using Lumora.Script;

namespace Lumora.Core.Components;

[ComponentCategory("Rendering/Particles")]
public sealed class ParticleSpeedRangeInitializer : ParticleModuleBase
{
    [Quantity(typeof(SpeedKind))]
    public readonly Sync<float> MinSpeed = new();
    [Quantity(typeof(SpeedKind))]
    public readonly Sync<float> MaxSpeed = new();

    public override void OnInit()
    {
        base.OnInit();
        MaxSpeed.Value = 1f;
    }

    internal override ParticleSimModule CreateSimModule() => new SpeedRangeInitializer();

    internal override void PushParameters(ParticleSimModule module)
    {
        var speed = (SpeedRangeInitializer)module;
        speed.MinSpeed = MinSpeed.Value;
        speed.MaxSpeed = MaxSpeed.Value;
    }
}
