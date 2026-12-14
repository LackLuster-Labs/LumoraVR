// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Lumora.Core.Math;
using Lumora.Simulation.Particles;
using Lumora.Simulation.Particles.Modules;

namespace Lumora.Core.Components;

[ComponentCategory("Rendering/Particles")]
public sealed class ParticleVolumeColor : ParticleVolumeModuleBase
{
    // tint outside the box, white = untouched
    public readonly Sync<colorHDR> OutsideColor = new();

    public override void OnInit()
    {
        base.OnInit();
        OutsideColor.Value = colorHDR.White;
    }

    internal override ParticleSimModule CreateSimModule() => new VolumeColor();

    internal override void PushParameters(ParticleSimModule module)
    {
        var color = (VolumeColor)module;
        PushVolume(color);
        color.OutsideColor = OutsideColor.Value;
    }
}
