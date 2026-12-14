// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Lumora.Script;
using Lumora.Simulation.Particles;
using Lumora.Simulation.Particles.Modules;

namespace Lumora.Core.Components;

// lerps round the hue wheel, not through grey. hue in turns
[ComponentCategory("Rendering/Particles")]
public sealed class ParticleHsvBySpeed : ParticleModuleBase
{
    [Group("Speed")]
    [Quantity(typeof(SpeedKind))]
    public readonly Sync<float> MinSpeed = new();
    [Quantity(typeof(SpeedKind))]
    public readonly Sync<float> MaxSpeed = new();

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
        MinSpeed.Value = 0f;
        MaxSpeed.Value = 1f;
        MinHue.Value = 0.66f;
        MaxHue.Value = 1f;
        MinSaturation.Value = 1f;
        MaxSaturation.Value = 1f;
        MinValue.Value = 1f;
        MaxValue.Value = 1f;
        MinAlpha.Value = 1f;
        MaxAlpha.Value = 1f;
    }

    internal override ParticleSimModule CreateSimModule() => new HsvColorBySpeed();

    internal override void PushParameters(ParticleSimModule module)
    {
        var hsv = (HsvColorBySpeed)module;
        hsv.MinSpeed = MinSpeed.Value;
        hsv.MaxSpeed = MaxSpeed.Value;
        hsv.MinColor = new HsvaColor(MinHue.Value, MinSaturation.Value, MinValue.Value, MinAlpha.Value);
        hsv.MaxColor = new HsvaColor(MaxHue.Value, MaxSaturation.Value, MaxValue.Value, MaxAlpha.Value);
    }
}
