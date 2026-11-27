// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Lumora.Core.Math;
using Lumora.Simulation.Particles;
using Lumora.Simulation.Particles.Modules;

namespace Lumora.Core.Components;

[ComponentCategory("Rendering/Particles")]
public sealed class ParticleOrientAtPoint : ParticleModuleBase
{
    // up axis, sim space
    public readonly Sync<float3> Up = new();

    internal override bool RequiresRotationSimulation => true;

    public override void OnInit()
    {
        base.OnInit();
        Up.Value = float3.Up;
    }

    internal override ParticleSimModule CreateSimModule() => new OrientAtPoint();

    internal override void PushParameters(ParticleSimModule module)
    {
        var orient = (OrientAtPoint)module;
        var target = System.Target;
        orient.TargetPoint = target != null ? target.WorldPointToSimulation(Slot.GlobalPosition) : float3.Zero;
        orient.Up = Up.Value;
    }
}
