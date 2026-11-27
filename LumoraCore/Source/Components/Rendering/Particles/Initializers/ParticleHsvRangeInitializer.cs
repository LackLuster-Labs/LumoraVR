// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Lumora.Simulation.Particles;
using Lumora.Simulation.Particles.Modules;

namespace Lumora.Core.Components;

// hue in turns, 0 and 1 red, 1/3 green, 2/3 blue, 0 to 1 = every hue
[ComponentCategory("Rendering/Particles")]
public sealed class ParticleHsvRangeInitializer : ParticleModuleBase
{
    [Group("Hue")]
    [Range(0f, 1f, "F3", soft: true)]
    public readonly Sync<float> MinHue = new();
    [Range(0f, 1f, "F3", soft: true)]
    public readonly Sync<float> MaxHue = new();

    [Group("Saturation")]
    [Range(0f, 1f)]
    public readonly Sync<float> MinSaturation = new();
    [Range(0f, 1f)]
    public readonly Sync<float> MaxSaturation = new();

    // past 1 is brighter than white, for glowing particles
    [Group("Value")]
    [Range(0f, 1f, "F2", soft: true)]
    public readonly Sync<float> MinValue = new();
    [Range(0f, 1f, "F2", soft: true)]
    public readonly Sync<float> MaxValue = new();

    [Group("Alpha")]
    [Range(0f, 1f)]
    public readonly Sync<float> MinAlpha = new();
    [Range(0f, 1f)]
    public readonly Sync<float> MaxAlpha = new();

    public override void OnInit()
    {
        base.OnInit();
        MinHue.Value = 0f;
        MaxHue.Value = 1f;
        MinSaturation.Value = 1f;
        MaxSaturation.Value = 1f;
        MinValue.Value = 1f;
        MaxValue.Value = 1f;
        MinAlpha.Value = 1f;
        MaxAlpha.Value = 1f;
    }

    internal override ParticleSimModule CreateSimModule() => new HsvColorRangeInitializer();

    internal override void PushParameters(ParticleSimModule module)
    {
        var hsv = (HsvColorRangeInitializer)module;
        hsv.Min = new HsvaColor(MinHue.Value, MinSaturation.Value, MinValue.Value, MinAlpha.Value);
        hsv.Max = new HsvaColor(MaxHue.Value, MaxSaturation.Value, MaxValue.Value, MaxAlpha.Value);
    }
}
