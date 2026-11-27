// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Lumora.Script;
using Lumora.Simulation.Particles;
using Lumora.Simulation.Particles.Modules;

namespace Lumora.Core.Components;

// texel RGB pushes along the box's own xyz, so turning the slot turns the field
// nothing pushes outside the box unless Wrap repeats it
[ComponentCategory("Rendering/Particles")]
public sealed class ParticleVolumeForce : ParticleVolumeModuleBase
{
    [Quantity(typeof(AccelerationKind))]
    public readonly Sync<float> Strength = new();

    public readonly Sync<ParticleForceMode> Mode = new();

    // on = mid grey is no force, like an ordinary image stores a direction. off reads texels raw for half float volumes
    public readonly Sync<bool> Signed = new();

    public override void OnInit()
    {
        base.OnInit();
        Strength.Value = 1f;
        Mode.Value = ParticleForceMode.Additive;
        Signed.Value = true;
    }

    internal override ParticleSimModule CreateSimModule() => new VolumeForce();

    internal override void PushParameters(ParticleSimModule module)
    {
        var force = (VolumeForce)module;
        PushVolume(force);
        force.Strength = Strength.Value;
        force.Mode = Mode.Value;
        force.Signed = Signed.Value;
    }
}
