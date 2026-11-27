// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using Lumora.Core.Math;
using Lumora.Simulation.Particles;
using Lumora.Simulation.Particles.Modules;
using Lumora.Script;

namespace Lumora.Core.Components;

// direction comes from the emitter, this only sets the speed
[ComponentCategory("Rendering/Particles")]
public sealed class ParticleSpeedInitializer : ParticleModuleBase
{
    [Quantity(typeof(SpeedKind))]
    public readonly Sync<float> Speed = new();

    public override void OnInit()
    {
        base.OnInit();
        Speed.Value = 1f;
    }

    internal override ParticleSimModule CreateSimModule() => new SpeedConstantInitializer();

    internal override void PushParameters(ParticleSimModule module)
        => ((SpeedConstantInitializer)module).Speed = Speed.Value;
}
