// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Lumora.Script;
using Lumora.Simulation.Particles;
using Lumora.Simulation.Particles.Modules;

namespace Lumora.Core.Components;

// ramp texture by speed, left edge at MinSpeed and below, right edge at MaxSpeed and above
[ComponentCategory("Rendering/Particles")]
public sealed class ParticleColorRampBySpeed : ParticleRampModuleBase
{
    [Quantity(typeof(SpeedKind))]
    public readonly Sync<float> MinSpeed = new();
    [Quantity(typeof(SpeedKind))]
    public readonly Sync<float> MaxSpeed = new();

    public override void OnInit()
    {
        base.OnInit();
        MinSpeed.Value = 0f;
        MaxSpeed.Value = 1f;
    }

    internal override ParticleSimModule CreateSimModule() => new ColorRampBySpeed();

    internal override void PushParameters(ParticleSimModule module)
    {
        var ramp = (ColorRampBySpeed)module;
        PushRamp(ramp);
        ramp.MinSpeed = MinSpeed.Value;
        ramp.MaxSpeed = MaxSpeed.Value;
    }
}
