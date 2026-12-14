// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Lumora.Core.Math;
using Lumora.Simulation.Particles;
using Lumora.Simulation.Particles.Modules;

namespace Lumora.Core.Components;

[ComponentCategory("Rendering/Particles")]
public sealed class ParticleSpawnWhileAlive : ParticleSpawnerBase
{
    // children per second per living particle
    public readonly Sync<float> Rate = new();

    public override void OnInit()
    {
        base.OnInit();
        Rate.Value = 10f;
    }

    internal override ParticleSimModule CreateSimModule()
        => new Lumora.Simulation.Particles.Modules.SpawnWhileAlive();

    internal override void PushParameters(ParticleSimModule module)
    {
        PushShared((SpawnModuleBase)module);
        ((Lumora.Simulation.Particles.Modules.SpawnWhileAlive)module).Rate = Rate.Value;
    }
}
