// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Lumora.Core.Math;

namespace Lumora.Simulation.Particles.Modules;

public sealed class SizeModifier : PositionModuleBase
{
    public float3 Multiplier = float3.One;
    public float3 Offset = float3.Zero;

    public float3 SizeClampMin = float3.Zero;
    public float3 SizeClampMax = new float3(float.PositiveInfinity, float.PositiveInfinity, float.PositiveInfinity);

    public override ParticleSimPhase Phase => ParticleSimPhase.Appearance;
    public override ParticleRenderChannel Consumes => ParticleRenderChannel.Size;
    public override ParticleRenderChannel Produces => ParticleRenderChannel.Size;
    public override ParticleLookRole LookRole => ParticleLookRole.SizeModifier;

    public override void SimulateChunk(int offset, int count, float deltaTime)
    {
        var source = SourceSizes.Slice(offset, count);
        var target = Simulation.RenderSizes.Slice(offset, count);

        for (int i = 0; i < count; i++)
            target[i] = ParticleMath.Clamp(source[i] * Multiplier + Offset, SizeClampMin, SizeClampMax);
    }
}

public sealed class SizeOffsetByVelocity : PositionModuleBase
{
    public float3 VelocityMultiplier = float3.Zero;

    public float3 OffsetClampMin = new float3(float.NegativeInfinity, float.NegativeInfinity, float.NegativeInfinity);
    public float3 OffsetClampMax = new float3(float.PositiveInfinity, float.PositiveInfinity, float.PositiveInfinity);

    public float3 ResultClampMin = float3.Zero;
    public float3 ResultClampMax = new float3(float.PositiveInfinity, float.PositiveInfinity, float.PositiveInfinity);

    public override ParticleSimPhase Phase => ParticleSimPhase.Appearance;
    public override ParticleRenderChannel Consumes => ParticleRenderChannel.Size;
    public override ParticleRenderChannel Produces => ParticleRenderChannel.Size;
    public override ParticleLookRole LookRole => ParticleLookRole.SizeModifier;

    public override void SimulateChunk(int offset, int count, float deltaTime)
    {
        var source = SourceSizes.Slice(offset, count);
        var target = Simulation.RenderSizes.Slice(offset, count);

        // no position module, no velocities, so size passes straight through
        if (PositionModule == null)
        {
            if (source != target)
                source.CopyTo(target);
            return;
        }

        var velocities = PositionModule.Velocities.Slice(offset, count);

        for (int i = 0; i < count; i++)
        {
            // by speed not per axis of the velocity, a particle falling or moving left grows same as one rising
            var offsetBySpeed = ParticleMath.Clamp(VelocityMultiplier * velocities[i].Length, OffsetClampMin, OffsetClampMax);
            target[i] = ParticleMath.Clamp(source[i] + offsetBySpeed, ResultClampMin, ResultClampMax);
        }
    }
}
