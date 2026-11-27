// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using Lumora.Core.Math;
using Lumora.Simulation.Particles;
using Lumora.Simulation.Particles.Modules;
using Lumora.Script;

namespace Lumora.Core.Components;

// fixed roll around the facing axis, degrees
[ComponentCategory("Rendering/Particles")]
public sealed class ParticleRotationInitializer : ParticleModuleBase
{
    [Quantity(typeof(AngleKind), "°", Stored = "deg")]
    public readonly Sync<float> Roll = new();

    internal override bool ProducesRotation => true;

    internal override ParticleSimModule CreateSimModule() => new RotationConstantInitializer();

    internal override void PushParameters(ParticleSimModule module)
        => ((RotationConstantInitializer)module).Roll = Roll.Value * (MathF.PI / 180f);
}
