// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using Lumora.Core.Math;

namespace Lumora.Simulation.Particles.Modules;

// hue is in turns and never wrapped before the blend, so 0 to 1 walks the whole wheel and 0.9 to 1.1 crosses red the
// short way. saturation 0 to 1, value past 1 is HDR -xlinka
public struct HsvaColor
{
    public float Hue;
    public float Saturation;
    public float Value;
    public float Alpha;

    public HsvaColor(float hue, float saturation, float value, float alpha = 1f)
    {
        Hue = hue;
        Saturation = saturation;
        Value = value;
        Alpha = alpha;
    }

    public static readonly HsvaColor White = new(0f, 0f, 1f, 1f);

    public static HsvaColor Lerp(in HsvaColor a, in HsvaColor b, float t) => new(
        a.Hue + (b.Hue - a.Hue) * t,
        a.Saturation + (b.Saturation - a.Saturation) * t,
        a.Value + (b.Value - a.Value) * t,
        a.Alpha + (b.Alpha - a.Alpha) * t);

    public colorHDR ToColor() => colorHDR.FromHSV(Hue, Saturation, Value, Alpha);
}

// multiplies the emitted colour by one drawn per particle, h, s, v and a each from its own range
public sealed class HsvColorRangeInitializer : ParticleValueInitializer<colorHDR>
{
    public HsvaColor Min = HsvaColor.White;
    public HsvaColor Max = HsvaColor.White;

    protected override Span<colorHDR> Buffer => Simulation.StartingColors;

    protected override void InitializeValues(Span<colorHDR> data)
    {
        var random = Simulation.Random;
        var min = Min;
        var max = Max;
        for (int i = 0; i < data.Length; i++)
        {
            var tint = colorHDR.FromHSV(
                random.Range(min.Hue, max.Hue),
                random.Range(min.Saturation, max.Saturation),
                random.Range(min.Value, max.Value),
                random.Range(min.Alpha, max.Alpha));
            data[i] *= tint;
        }
    }
}

public sealed class HsvColorOverLifetime : ParticleSimModule
{
    public HsvaColor Start = HsvaColor.White;
    public HsvaColor End = HsvaColor.White;

    public override ParticleSimPhase Phase => ParticleSimPhase.Appearance;
    public override ParticleRenderChannel Consumes => ParticleRenderChannel.Color;
    public override ParticleRenderChannel Produces => ParticleRenderChannel.Color;
    public override ParticleLookRole LookRole => ParticleLookRole.Color;

    public override void SimulateChunk(int offset, int count, float deltaTime)
    {
        var source = SourceColors.Slice(offset, count);
        var target = Simulation.RenderColors.Slice(offset, count);
        var progression = Simulation.NormalizedProgressions.Slice(offset, count);
        var start = Start;
        var end = End;
        for (int i = 0; i < count; i++)
        {
            float t = System.Math.Clamp(progression[i], 0f, 1f);
            target[i] = source[i] * HsvaColor.Lerp(start, end, t).ToColor();
        }
    }
}

public sealed class HsvColorBySpeed : PositionModuleBase
{
    public float MinSpeed;
    public float MaxSpeed = 1f;
    public HsvaColor MinColor = HsvaColor.White;
    public HsvaColor MaxColor = HsvaColor.White;

    public override ParticleSimPhase Phase => ParticleSimPhase.Appearance;
    public override ParticleRenderChannel Consumes => ParticleRenderChannel.Color;
    public override ParticleRenderChannel Produces => ParticleRenderChannel.Color;
    public override ParticleLookRole LookRole => ParticleLookRole.Color;

    public override void SimulateChunk(int offset, int count, float deltaTime)
    {
        var source = SourceColors.Slice(offset, count);
        var target = Simulation.RenderColors.Slice(offset, count);
        if (PositionModule == null)
        {
            if (source != target)
                source.CopyTo(target);
            return;
        }
        var velocities = PositionModule.Velocities.Slice(offset, count);
        float span = MaxSpeed - MinSpeed;
        float inverseSpan = MathF.Abs(span) > 1e-6f ? 1f / span : 0f;
        var min = MinColor;
        var max = MaxColor;
        for (int i = 0; i < count; i++)
        {
            float t = System.Math.Clamp((velocities[i].Length - MinSpeed) * inverseSpan, 0f, 1f);
            target[i] = source[i] * HsvaColor.Lerp(min, max, t).ToColor();
        }
    }
}
