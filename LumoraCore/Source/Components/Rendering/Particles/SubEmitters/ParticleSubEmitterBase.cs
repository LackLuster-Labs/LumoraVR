// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Lumora.Core.Math;
using Lumora.Simulation.Particles;
using Lumora.Simulation.Particles.Modules;

namespace Lumora.Core.Components;

[ComponentCategory("Rendering/Particles")]
public abstract class ParticleSubEmitterBase : ParticleModuleBase
{
    public readonly SyncRef<ParticleSystem> TargetSystem = new();

    // children per event, inclusive
    public readonly Sync<int> EmitMin = new();

    // children per event, exclusive
    public readonly Sync<int> EmitMax = new();

    public readonly Sync<bool> InheritOrientation = new();
    public readonly Sync<bool> InheritScale = new();
    public readonly Sync<bool> InheritColor = new();
    public readonly Sync<bool> InheritLifetime = new();

    public readonly Sync<SubEmissionDirectionMode> DirectionMode = new();

    // Forced and Orientation modes only
    public readonly Sync<float3> Direction = new();

    // blend toward a random direction, 1 = fully random
    public readonly Sync<float> RandomDirectionWeight = new();

    public override void OnInit()
    {
        base.OnInit();
        EmitMin.Value = 1;
        EmitMax.Value = 2;
        Direction.Value = float3.Up;
    }

    protected void PushShared(SubEmitterBase module)
    {
        module.EmitMin = EmitMin.Value;
        module.EmitMax = EmitMax.Value;

        // the target's sim exists only after its first update, until then this emits nothing, it never forces the
        // target to spin up
        module.SetTarget(TargetSystem.Target?.Simulation);

        var parameters = module.Parameters;
        parameters.InheritOrientation = InheritOrientation.Value;
        parameters.InheritScale = InheritScale.Value;
        parameters.InheritColor = InheritColor.Value;
        parameters.InheritLifetime = InheritLifetime.Value;
        parameters.DirectionMode = DirectionMode.Value;
        parameters.Direction = Direction.Value;
        parameters.RandomDirectionWeight = RandomDirectionWeight.Value;
    }
}
