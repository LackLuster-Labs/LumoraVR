// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Lumora.Simulation.Particles;
using Lumora.Simulation.Particles.Modules;

namespace Lumora.Core.Components;

// ramp texture over life, left edge at birth, right edge at death
[ComponentCategory("Rendering/Particles")]
public sealed class ParticleColorRampOverLifetime : ParticleRampModuleBase
{
    internal override ParticleSimModule CreateSimModule() => new ColorRampOverLifetime();

    internal override void PushParameters(ParticleSimModule module) => PushRamp((ColorRampOverLifetime)module);
}
