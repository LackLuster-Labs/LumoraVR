// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Lumora.Core.Math;
using Lumora.Simulation.Particles;
using Lumora.Simulation.Particles.Modules;

namespace Lumora.Core.Components;

[ComponentCategory("Rendering/Particles")]
public sealed class ParticleAngularDrag : ParticleModuleBase
{
    // fraction of spin lost per second, 1 = all of it
    public readonly Sync<float> Drag = new();

    internal override bool RequiresRotationSimulation => true;

    public override void OnInit()
    {
        base.OnInit();
        Drag.Value = 1f;
    }

    internal override ParticleSimModule CreateSimModule() => new AngularVelocityDrag();

    internal override void PushParameters(ParticleSimModule module)
        => ((AngularVelocityDrag)module).Drag = Drag.Value;
}
