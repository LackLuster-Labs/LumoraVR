// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using Lumora.Core.Math;
using Lumora.Simulation.Particles;
using Lumora.Simulation.Particles.Modules;

namespace Lumora.Core.Components;

// initializers multiply the emitter's value, velocity ones override. angles in degrees here, radians in the
// simulation -xlinka
[ComponentCategory("Rendering/Particles")]
public sealed class ParticleLifetimeInitializer : ParticleModuleBase
{
    // multiplier on the emitted lifetime
    public readonly Sync<float> Lifetime = new();

    public override void OnInit()
    {
        base.OnInit();
        Lifetime.Value = 1f;
    }

    internal override ParticleSimModule CreateSimModule() => new LifetimeConstantInitializer();

    internal override void PushParameters(ParticleSimModule module)
        => ((LifetimeConstantInitializer)module).Lifetime = Lifetime.Value;
}
