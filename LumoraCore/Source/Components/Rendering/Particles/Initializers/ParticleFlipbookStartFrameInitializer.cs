// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Lumora.Simulation.Particles;
using Lumora.Simulation.Particles.Modules;

namespace Lumora.Core.Components;

// random start frame from a range, overrides the flipbook's StartFrame for every particle it touches
[ComponentCategory("Rendering/Particles")]
public sealed class ParticleFlipbookStartFrameInitializer : ParticleModuleBase
{
    public readonly Sync<int> MinFrame = new();
    public readonly Sync<int> MaxFrame = new();

    public override void OnInit()
    {
        base.OnInit();
        MaxFrame.Value = 1;
    }

    internal override ParticleSimModule CreateSimModule() => new FlipbookStartFrameInitializer();

    internal override void PushParameters(ParticleSimModule module)
    {
        var start = (FlipbookStartFrameInitializer)module;
        start.MinFrame = MinFrame.Value;
        start.MaxFrame = MaxFrame.Value;
    }
}
