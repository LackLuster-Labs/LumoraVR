// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using Lumora.Core.Math;

namespace Lumora.Simulation.Particles.Modules;

public sealed class ColorOverLifetimeStartEnd : ParticleSimModule
{
    public colorHDR StartColor = colorHDR.White;
    public colorHDR EndColor = colorHDR.Transparent;

    public override ParticleSimPhase Phase => ParticleSimPhase.Appearance;
    public override ParticleRenderChannel Consumes => ParticleRenderChannel.Color;
    public override ParticleRenderChannel Produces => ParticleRenderChannel.Color;
    public override ParticleLookRole LookRole => ParticleLookRole.Color;

    public override void SimulateChunk(int offset, int count, float deltaTime)
    {
        var source = SourceColors.Slice(offset, count);
        var target = Simulation.RenderColors.Slice(offset, count);
        var progression = Simulation.NormalizedProgressions.Slice(offset, count);
        for (int i = 0; i < count; i++)
            target[i] = source[i] * colorHDR.Lerp(StartColor, EndColor, progression[i]);
    }
}

public sealed class ColorOverLifetimeGradient : ParticleSimModule
{
    public ColorGradient? Gradient;

    public override ParticleSimPhase Phase => ParticleSimPhase.Appearance;
    public override ParticleRenderChannel Consumes => ParticleRenderChannel.Color;
    public override ParticleRenderChannel Produces => ParticleRenderChannel.Color;
    public override ParticleLookRole LookRole => ParticleLookRole.Color;

    public override void SimulateChunk(int offset, int count, float deltaTime)
    {
        var source = SourceColors.Slice(offset, count);
        var target = Simulation.RenderColors.Slice(offset, count);
        var gradient = Gradient;
        if (gradient == null || gradient.KeyCount == 0)
        {
            if (source != target)
                source.CopyTo(target);
            return;
        }
        var progression = Simulation.NormalizedProgressions.Slice(offset, count);
        for (int i = 0; i < count; i++)
            target[i] = source[i] * gradient.Sample(progression[i]);
    }
}

public sealed class AlphaOverLifetimeCurve : ParticleSimModule
{
    public FloatCurve? Curve;

    public override ParticleSimPhase Phase => ParticleSimPhase.Appearance;
    public override ParticleRenderChannel Consumes => ParticleRenderChannel.Color;
    public override ParticleRenderChannel Produces => ParticleRenderChannel.Color;
    public override ParticleLookRole LookRole => ParticleLookRole.Color;

    public override void SimulateChunk(int offset, int count, float deltaTime)
    {
        var source = SourceColors.Slice(offset, count);
        var target = Simulation.RenderColors.Slice(offset, count);
        var curve = Curve;
        if (curve == null || curve.KeyCount == 0)
        {
            if (source != target)
                source.CopyTo(target);
            return;
        }
        var progression = Simulation.NormalizedProgressions.Slice(offset, count);
        for (int i = 0; i < count; i++)
        {
            var c = source[i];
            c.a *= curve.Sample(progression[i]);
            target[i] = c;
        }
    }
}

public sealed class SizeOverLifetimeStartEnd : ParticleSimModule
{
    public float3 StartSize = float3.One;
    public float3 EndSize = float3.Zero;

    public override ParticleSimPhase Phase => ParticleSimPhase.Appearance;
    public override ParticleRenderChannel Consumes => ParticleRenderChannel.Size;
    public override ParticleRenderChannel Produces => ParticleRenderChannel.Size;
    public override ParticleLookRole LookRole => ParticleLookRole.SizeOverLife;

    public override void SimulateChunk(int offset, int count, float deltaTime)
    {
        var source = SourceSizes.Slice(offset, count);
        var target = Simulation.RenderSizes.Slice(offset, count);
        var progression = Simulation.NormalizedProgressions.Slice(offset, count);
        for (int i = 0; i < count; i++)
            target[i] = source[i] * float3.Lerp(StartSize, EndSize, progression[i]);
    }
}

public sealed class UniformSizeOverLifetimeStartEnd : ParticleSimModule
{
    public float StartSize = 1f;
    public float EndSize;

    public override ParticleSimPhase Phase => ParticleSimPhase.Appearance;
    public override ParticleRenderChannel Consumes => ParticleRenderChannel.Size;
    public override ParticleRenderChannel Produces => ParticleRenderChannel.Size;
    public override ParticleLookRole LookRole => ParticleLookRole.SizeOverLife;

    public override void SimulateChunk(int offset, int count, float deltaTime)
    {
        var source = SourceSizes.Slice(offset, count);
        var target = Simulation.RenderSizes.Slice(offset, count);
        var progression = Simulation.NormalizedProgressions.Slice(offset, count);
        for (int i = 0; i < count; i++)
        {
            float t = progression[i];
            target[i] = source[i] * (StartSize + (EndSize - StartSize) * t);
        }
    }
}

public sealed class SizeOverLifetimeCurve : ParticleSimModule
{
    public FloatCurve? Curve;

    public override ParticleSimPhase Phase => ParticleSimPhase.Appearance;
    public override ParticleRenderChannel Consumes => ParticleRenderChannel.Size;
    public override ParticleRenderChannel Produces => ParticleRenderChannel.Size;
    public override ParticleLookRole LookRole => ParticleLookRole.SizeOverLife;

    public override void SimulateChunk(int offset, int count, float deltaTime)
    {
        var source = SourceSizes.Slice(offset, count);
        var target = Simulation.RenderSizes.Slice(offset, count);
        var curve = Curve;
        if (curve == null || curve.KeyCount == 0)
        {
            if (source != target)
                source.CopyTo(target);
            return;
        }
        var progression = Simulation.NormalizedProgressions.Slice(offset, count);
        for (int i = 0; i < count; i++)
            target[i] = source[i] * curve.Sample(progression[i]);
    }
}

public sealed class ColorBySpeed : PositionModuleBase
{
    public float MinSpeed;
    public float MaxSpeed = 1f;
    public colorHDR MinColor = colorHDR.Black;
    public colorHDR MaxColor = colorHDR.White;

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
        for (int i = 0; i < count; i++)
        {
            float t = System.Math.Clamp((velocities[i].Length - MinSpeed) * inverseSpan, 0f, 1f);
            target[i] = source[i] * colorHDR.Lerp(MinColor, MaxColor, t);
        }
    }
}

public sealed class ColorByVelocityDirection : PositionModuleBase
{
    public float3 ReferenceDirection = float3.Forward;
    public colorHDR AlignedColor = colorHDR.White;
    public colorHDR OrthogonalColor = colorHDR.White;
    public colorHDR OppositeColor = colorHDR.White;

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
        var reference = ReferenceDirection.Normalized;
        for (int i = 0; i < count; i++)
        {
            var velocity = velocities[i];
            float speed = velocity.Length;
            float alignment = speed > 1e-6f ? float3.Dot(velocity / speed, reference) : 0f;
            var tint = alignment >= 0f
                ? colorHDR.Lerp(OrthogonalColor, AlignedColor, alignment)
                : colorHDR.Lerp(OrthogonalColor, OppositeColor, -alignment);
            target[i] = source[i] * tint;
        }
    }
}

// systems base look. hands each channel to whatever module takes it over, read from their LookRole every step
// so a module thats off or on an off slot gives its channel back straight away
public sealed class SizeColorEnvelope : ParticleSimModule
{
    // roles that retired the whole envelope in worlds saved before the per-channel look
    private const ParticleLookRole OldRetiring = ParticleLookRole.Color | ParticleLookRole.SizeOverLife
        | ParticleLookRole.SizeModifier | ParticleLookRole.Pivot;

    public float StartSize = 1f;
    public float EndSize = 1f;
    public colorHDR StartColor = colorHDR.White;
    public colorHDR EndColor = colorHDR.Transparent;

    // true = each module only takes its own channel, StartSize stays the base under every module, size modules only
    // replace EndSize and the birth/death shaping
    // false = old save rule, any look module kills the whole envelope except unsized particles get the systems size
    // not the 1 m placeholder -xlinka
    public bool Layered;

    private bool _shapeColor = true;
    private bool _scaleSize = true;
    private bool _shapeSize = true;
    private bool _unsetSizesOnly;

    // per-particle size spread, 0.22 = 0.78x to 1.22x
    public float SizeJitter = 0.22f;

    // fraction of lifetime spent fading in
    public float FadeIn = 0.16f;

    // lifetime fraction where the fade out starts
    public float FadeOutStart = 0.74f;

    // extra size at the peak of the birth overshoot, 0 disables the pop
    public float PopStrength = 0.48f;

    // lifetime fraction the overshoot covers
    public float PopDuration = 0.22f;

    public override ParticleSimPhase Phase => ParticleSimPhase.Appearance;
    public override ParticleRenderChannel Consumes => ParticleRenderChannel.Size | ParticleRenderChannel.Color;
    public override ParticleRenderChannel Produces => ParticleRenderChannel.Size | ParticleRenderChannel.Color;

    public override void PrepareUpdate(float deltaTime)
    {
        var roles = ParticleLookRole.None;
        var simulation = Simulation;
        for (int i = 0; i < simulation.ModuleCount; i++)
        {
            var module = simulation.GetModule(i);
            if (!ReferenceEquals(module, this) && module.IsActive)
                roles |= module.LookRole;
        }

        if (Layered)
        {
            _shapeColor = (roles & ParticleLookRole.Color) == 0;
            _scaleSize = true;
            _shapeSize = (roles & ParticleLookRole.SizeOverLife) == 0;
            _unsetSizesOnly = false;
            return;
        }

        bool retired = (roles & OldRetiring) != 0;
        _shapeColor = !retired;
        _scaleSize = !retired || (roles & ParticleLookRole.SizeOverLife) == 0;
        _shapeSize = true;
        _unsetSizesOnly = retired;
    }

    // size after fade in before life shaping, system size times jitter, same rule as the step
    // trails laid at birth take their width from this not the start size, which is the 1 m placeholder on unsized
    // particles -xlinka
    public float3 BaseSize(int particle)
    {
        var source = SourceSizes[particle];
        if (!_scaleSize)
            return source;
        if (_unsetSizesOnly && (source.x != 1f || source.y != 1f || source.z != 1f))
            return source;
        float jitter = (1f - SizeJitter) + ParticleMath.Seed01(Simulation.StartingSeeds[particle]) * (SizeJitter * 2f);
        return source * (StartSize * jitter);
    }

    // colour after fade in. system start tint over the particle colour while the envelope owns colour, else the
    // particles own colour for a colour module to take over
    public colorHDR BaseColor(int particle)
    {
        var source = SourceColors[particle];
        return _shapeColor ? source * StartColor : source;
    }

    // still writes both channels when it gives one up. it copies so the next module reads this frames birth value not
    // its own output from last frame
    public override void SimulateChunk(int offset, int count, float deltaTime)
    {
        var sourceSizes = SourceSizes.Slice(offset, count);
        var sourceColors = SourceColors.Slice(offset, count);
        var targetSizes = Simulation.RenderSizes.Slice(offset, count);
        var targetColors = Simulation.RenderColors.Slice(offset, count);

        bool shapeColor = _shapeColor;
        bool scaleSize = _scaleSize;
        bool shapeSize = _shapeSize;
        bool unsetOnly = _unsetSizesOnly;
        if (!scaleSize && sourceSizes != targetSizes)
            sourceSizes.CopyTo(targetSizes);
        if (!shapeColor && sourceColors != targetColors)
            sourceColors.CopyTo(targetColors);
        if (!scaleSize && !shapeColor)
            return;

        var progression = Simulation.NormalizedProgressions.Slice(offset, count);
        var seeds = Simulation.StartingSeeds.Slice(offset, count);

        float jitterBase = 1f - SizeJitter;
        float jitterSpan = SizeJitter * 2f;
        float popDuration = MathF.Max(PopDuration, 1e-4f);

        for (int i = 0; i < count; i++)
        {
            float t = System.Math.Clamp(progression[i], 0f, 1f);
            float birth = ParticleMath.SmoothStep(0f, FadeIn, t);
            float death = 1f - ParticleMath.SmoothStep(FadeOutStart, 1f, t);

            if (scaleSize)
            {
                var source = sourceSizes[i];
                if (unsetOnly && (source.x != 1f || source.y != 1f || source.z != 1f))
                {
                    targetSizes[i] = source;
                }
                else
                {
                    float jitter = jitterBase + ParticleMath.Seed01(seeds[i]) * jitterSpan;
                    float size;
                    if (shapeSize)
                    {
                        float pop = 1f + MathF.Sin(System.Math.Clamp(t / popDuration, 0f, 1f) * MathF.PI) * PopStrength;
                        size = (StartSize + (EndSize - StartSize) * t) * jitter * birth * death * pop;
                    }
                    else
                    {
                        size = StartSize * jitter;
                    }
                    targetSizes[i] = source * size;
                }
            }

            if (shapeColor)
            {
                var tint = colorHDR.Lerp(StartColor, EndColor, t);
                tint.a *= birth * death;
                targetColors[i] = sourceColors[i] * tint;
            }
        }
    }
}
