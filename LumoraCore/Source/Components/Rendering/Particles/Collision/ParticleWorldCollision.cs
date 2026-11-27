// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Lumora.Simulation.Particles;
using Lumora.Simulation.Particles.Modules;

namespace Lumora.Core.Components;

// Includes user capsules. One ray per particle per step reads a frame snapshot so steps can run off-thread; ParticleImpactSubEmitter can spawn particles on hits.
[ComponentCategory("Rendering/Particles")]
public sealed class ParticleWorldCollision : ParticleModuleBase
{
    // speed kept on a bounce, 0 sticks, 1 = full speed back
    [Range(0f, 1f)]
    public readonly Sync<float> Bounce = new();

    // share of total lifetime lost per hit, 1 dies on contact
    [Range(0f, 1f)]
    public readonly Sync<float> LifetimeLoss = new();

    public readonly Sync<bool> HitTriggers = new();

    // colliders on and under this slot don't count, e.g. the body the particles come off
    public readonly SyncRef<Slot> Ignore = new();

    private readonly ParticleWorldRaycaster _world = new();
    private ParticleSimulation? _wrappedFor;
    private ParticleSpaceRaycaster? _raycaster;

    public override void OnInit()
    {
        base.OnInit();
        Bounce.Value = 0.4f;
        LifetimeLoss.Value = 0f;
    }

    internal override ParticleSimModule CreateSimModule() => new ParticleCollisionModule();

    internal override void PushParameters(ParticleSimModule module)
    {
        var collision = (ParticleCollisionModule)module;
        if (!ReferenceEquals(_wrappedFor, module.Simulation))
        {
            _wrappedFor = module.Simulation;
            _raycaster = new ParticleSpaceRaycaster(module.Simulation, _world);
        }
        var world = World;
        if (world != null && !world.IsDestroyed)
            _world.Prepare(world, Ignore.Target);
        else
            _world.Clear();
        _world.HitTriggers = HitTriggers.Value;
        collision.Raycaster = _raycaster;
        collision.RaycasterIsThreadSafe = true;
        collision.BounceRatio = Bounce.Value;
        collision.LifetimeLossRatio = LifetimeLoss.Value;
    }
}
