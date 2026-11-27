// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Lumora.Simulation.Particles;
using Lumora.Simulation.Particles.Modules;

namespace Lumora.Core.Components;

// needs ParticleWorldCollision on the same system to have anything to hit
[ComponentCategory("Rendering/Particles")]
public sealed class ParticleImpactSubEmitter : ParticleSubEmitterBase
{
    // Settings DirectionMode and Direction work like the other sub-emitters, read after the bounce
    public readonly Sync<ImpactSpawnDirection> HitDirection = new();

    public override void OnInit()
    {
        base.OnInit();
        HitDirection.Value = ImpactSpawnDirection.SurfaceNormal;
    }

    internal override ParticleSimModule CreateSimModule() => new ImpactSubEmitter();

    internal override void PushParameters(ParticleSimModule module)
    {
        var impact = (ImpactSubEmitter)module;
        PushShared(impact);
        impact.DirectionSource = HitDirection.Value;
    }
}
