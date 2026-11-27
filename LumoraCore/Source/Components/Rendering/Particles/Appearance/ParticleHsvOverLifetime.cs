// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Lumora.Simulation.Particles;
using Lumora.Simulation.Particles.Modules;

namespace Lumora.Core.Components;

// lerps round the hue wheel not through grey. hue in turns, 0 to 1 sweeps every hue once, 0 to 2 twice
[ComponentCategory("Rendering/Particles")]
public sealed class ParticleHsvOverLifetime : ParticleModuleBase
{
    [Group("Hue")]
    [Range(0f, 1f, "F3", soft: true)]
    public readonly Sync<float> StartHue = new();
    [Range(0f, 1f, "F3", soft: true)]
    public readonly Sync<float> EndHue = new();

    [Group("Saturation")]
    [Range(0f, 1f)]
    public readonly Sync<float> StartSaturation = new();
    [Range(0f, 1f)]
    public readonly Sync<float> EndSaturation = new();

    [Group("Value")]
    [Range(0f, 1f, "F2", soft: true)]
    public readonly Sync<float> StartValue = new();
    [Range(0f, 1f, "F2", soft: true)]
    public readonly Sync<float> EndValue = new();

    [Group("Alpha")]
    [Range(0f, 1f)]
    public readonly Sync<float> StartAlpha = new();
    [Range(0f, 1f)]
    public readonly Sync<float> EndAlpha = new();

    public override void OnInit()
    {
        base.OnInit();
        StartHue.Value = 0f;
        EndHue.Value = 1f;
        StartSaturation.Value = 1f;
        EndSaturation.Value = 1f;
        StartValue.Value = 1f;
        EndValue.Value = 1f;
        StartAlpha.Value = 1f;
        EndAlpha.Value = 1f;
    }

    internal override ParticleSimModule CreateSimModule() => new HsvColorOverLifetime();

    internal override void PushParameters(ParticleSimModule module)
    {
        var hsv = (HsvColorOverLifetime)module;
        hsv.Start = new HsvaColor(StartHue.Value, StartSaturation.Value, StartValue.Value, StartAlpha.Value);
        hsv.End = new HsvaColor(EndHue.Value, EndSaturation.Value, EndValue.Value, EndAlpha.Value);
    }
}
