// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Lumora.Core.Math;
using Lumora.Simulation.Particles;
using Lumora.Simulation.Particles.Modules;

namespace Lumora.Core.Components;

// runs once at trail allocation, multiplies into what the inheritance settings produced
[ComponentCategory("Rendering/Particles")]
public sealed class ParticleTrailWidthInitializer : ParticleModuleBase
{
    public readonly Sync<float> Width = new();

    public override void OnInit()
    {
        base.OnInit();
        Width.Value = 1f;
    }

    internal override ParticleSimModule CreateSimModule() => new TrailInitialWidth();

    internal override void PushParameters(ParticleSimModule module)
        => ((TrailInitialWidth)module).Width = Width.Value;
}
