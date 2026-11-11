// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using Lumora.Core.Math;

namespace Lumora.Simulation.Particles.Modules;

public enum RampChannel
{
    Red,
    Green,
    Blue,
    Alpha,

    // mean of r, g, b
    Brightness,

    // red drives x, green y, blue z
    PerAxis,
}

// image read left to right as a ramp. u is the input, the row is fixed or picked per particle from its seed, so one
// image can stack several ramps and each particle sticks to one -xlinka
public abstract class RampModuleBase : PositionModuleBase
{
    public ParticleImage? Ramp;

    // v of the row read, 0 is the top
    public float Row = 0.5f;

    // each particle reads one row, picked by its seed
    public bool RandomRow;

    // salted so the row pick doesnt line up with the size jitter which reads the same seed
    protected static float RowOf(uint seed, int height)
    {
        int row = (int)(ParticleMath.Seed01(seed ^ 0x5BD1E995u) * height);
        if (row >= height)
            row = height - 1;
        return (row + 0.5f) / height;
    }
}

// left edge at birth, right edge at death
public sealed class ColorRampOverLifetime : RampModuleBase
{
    public override ParticleSimPhase Phase => ParticleSimPhase.Appearance;
    public override ParticleRenderChannel Consumes => ParticleRenderChannel.Color;
    public override ParticleRenderChannel Produces => ParticleRenderChannel.Color;
    public override ParticleLookRole LookRole => ParticleLookRole.Color;

    public override void SimulateChunk(int offset, int count, float deltaTime)
    {
        var source = SourceColors.Slice(offset, count);
        var target = Simulation.RenderColors.Slice(offset, count);
        var ramp = Ramp;
        if (ramp == null)
        {
            if (source != target)
                source.CopyTo(target);
            return;
        }
        var progression = Simulation.NormalizedProgressions.Slice(offset, count);
        bool random = RandomRow;
        float row = Row;
        var seeds = Simulation.StartingSeeds.Slice(offset, count);
        int height = ramp.Height;
        for (int i = 0; i < count; i++)
        {
            float v = random ? RowOf(seeds[i], height) : row;
            target[i] = source[i] * ramp.Sample(progression[i], v);
        }
    }
}

// left edge at MinSpeed and below, right edge at MaxSpeed and above
public sealed class ColorRampBySpeed : RampModuleBase
{
    public float MinSpeed;
    public float MaxSpeed = 1f;

    public override ParticleSimPhase Phase => ParticleSimPhase.Appearance;
    public override ParticleRenderChannel Consumes => ParticleRenderChannel.Color;
    public override ParticleRenderChannel Produces => ParticleRenderChannel.Color;
    public override ParticleLookRole LookRole => ParticleLookRole.Color;

    public override void SimulateChunk(int offset, int count, float deltaTime)
    {
        var source = SourceColors.Slice(offset, count);
        var target = Simulation.RenderColors.Slice(offset, count);
        var ramp = Ramp;
        if (ramp == null || PositionModule == null)
        {
            if (source != target)
                source.CopyTo(target);
            return;
        }
        var velocities = PositionModule.Velocities.Slice(offset, count);
        float span = MaxSpeed - MinSpeed;
        float inverseSpan = MathF.Abs(span) > 1e-6f ? 1f / span : 0f;
        bool random = RandomRow;
        float row = Row;
        var seeds = Simulation.StartingSeeds.Slice(offset, count);
        int height = ramp.Height;
        for (int i = 0; i < count; i++)
        {
            float u = (velocities[i].Length - MinSpeed) * inverseSpan;
            float v = random ? RowOf(seeds[i], height) : row;
            target[i] = source[i] * ramp.Sample(u, v);
        }
    }
}

// left edge at birth, right edge at death, black is MinSize, white MaxSize
public sealed class SizeRampOverLifetime : RampModuleBase
{
    public RampChannel Channel = RampChannel.Red;
    public float MinSize;
    public float MaxSize = 1f;

    public override ParticleSimPhase Phase => ParticleSimPhase.Appearance;
    public override ParticleRenderChannel Consumes => ParticleRenderChannel.Size;
    public override ParticleRenderChannel Produces => ParticleRenderChannel.Size;
    public override ParticleLookRole LookRole => ParticleLookRole.SizeOverLife;

    public override void SimulateChunk(int offset, int count, float deltaTime)
    {
        var source = SourceSizes.Slice(offset, count);
        var target = Simulation.RenderSizes.Slice(offset, count);
        var ramp = Ramp;
        if (ramp == null)
        {
            if (source != target)
                source.CopyTo(target);
            return;
        }
        var progression = Simulation.NormalizedProgressions.Slice(offset, count);
        bool random = RandomRow;
        float row = Row;
        var seeds = Simulation.StartingSeeds.Slice(offset, count);
        int height = ramp.Height;
        float min = MinSize;
        float span = MaxSize - MinSize;
        var channel = Channel;
        for (int i = 0; i < count; i++)
        {
            float v = random ? RowOf(seeds[i], height) : row;
            var texel = ramp.Sample(progression[i], v);
            if (channel == RampChannel.PerAxis)
            {
                target[i] = source[i] * new float3(min + span * texel.r, min + span * texel.g, min + span * texel.b);
                continue;
            }
            float value = channel switch
            {
                RampChannel.Green => texel.g,
                RampChannel.Blue => texel.b,
                RampChannel.Alpha => texel.a,
                RampChannel.Brightness => (texel.r + texel.g + texel.b) * (1f / 3f),
                _ => texel.r,
            };
            target[i] = source[i] * (min + span * value);
        }
    }
}
