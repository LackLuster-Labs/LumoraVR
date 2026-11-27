// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Lumora.Simulation.Particles;
using Lumora.Simulation.Particles.Modules;

namespace Lumora.Core.Components;

// ramp texture over life, left = birth, right = death, black = MinSize, white = MaxSize. PerAxis reads RGB as xyz
[ComponentCategory("Rendering/Particles")]
public sealed class ParticleSizeRampOverLifetime : ParticleRampModuleBase
{
    public readonly Sync<RampChannel> Channel = new();

    // multipliers on the incoming size
    public readonly Sync<float> MinSize = new();
    public readonly Sync<float> MaxSize = new();

    public override void OnInit()
    {
        base.OnInit();
        Channel.Value = RampChannel.Red;
        MinSize.Value = 0f;
        MaxSize.Value = 1f;
    }

    internal override ParticleSimModule CreateSimModule() => new SizeRampOverLifetime();

    internal override void PushParameters(ParticleSimModule module)
    {
        var ramp = (SizeRampOverLifetime)module;
        PushRamp(ramp);
        ramp.Channel = Channel.Value;
        ramp.MinSize = MinSize.Value;
        ramp.MaxSize = MaxSize.Value;
    }
}
