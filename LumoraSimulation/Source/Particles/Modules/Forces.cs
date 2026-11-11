// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using Lumora.Core.Math;

namespace Lumora.Simulation.Particles.Modules;

public enum ParticleForceMode
{
    // velocity += force * strength * dt
    Additive,

    // bends direction, keeps speed
    MaintainSpeed,

    // turns toward the force direction at a rate set by strength, keeps speed
    AlterDirection,

    OverrideVelocity,

    // keeps current speed, takes the force's direction
    OverrideDirection,
}

public static class ParticleForceHelper
{
    public static void Apply(ref float3 velocity, ParticleForceMode mode, in float3 force, float strength, float deltaTime)
    {
        switch (mode)
        {
            case ParticleForceMode.Additive:
                velocity += force * (strength * deltaTime);
                break;
            case ParticleForceMode.MaintainSpeed:
            {
                float speed = velocity.Length;
                var steered = velocity + force * (strength * deltaTime);
                float len = steered.Length;
                velocity = len > 1e-6f ? steered * (speed / len) : velocity;
                break;
            }
            case ParticleForceMode.AlterDirection:
            {
                float speed = velocity.Length;
                if (speed < 1e-6f)
                    break;
                float forceLen = force.Length;
                if (forceLen < 1e-6f)
                    break;
                float t = System.Math.Clamp(strength * deltaTime, 0f, 1f);
                var blended = velocity / speed + (force / forceLen - velocity / speed) * t;
                float len = blended.Length;
                velocity = len > 1e-6f ? blended * (speed / len) : velocity;
                break;
            }
            case ParticleForceMode.OverrideVelocity:
                velocity = force * strength;
                break;
            case ParticleForceMode.OverrideDirection:
            {
                float forceLen = force.Length;
                if (forceLen > 1e-6f)
                    velocity = force * (velocity.Length / forceLen);
                break;
            }
        }
    }

    // zero anything non-finite, one NaN velocity poisons a particle forever
    public static float3 FilterInvalid(in float3 v)
    {
        return new float3(
            float.IsFinite(v.x) ? v.x : 0f,
            float.IsFinite(v.y) ? v.y : 0f,
            float.IsFinite(v.z) ? v.z : 0f);
    }
}

// uniform force in sim space
public sealed class LinearForce : PositionModuleBase
{
    public float3 Force;
    public ParticleForceMode Mode = ParticleForceMode.Additive;
    public float Strength = 1f;

    public override ParticleSimPhase Phase => ParticleSimPhase.Force;

    public override void SimulateChunk(int offset, int count, float deltaTime)
    {
        if (PositionModule == null)
            return;
        var velocities = PositionModule.Velocities.Slice(offset, count);
        if (Mode == ParticleForceMode.Additive)
        {
            var step = Force * (Strength * deltaTime);
            for (int i = 0; i < count; i++)
                velocities[i] += step;
            return;
        }
        for (int i = 0; i < count; i++)
            ParticleForceHelper.Apply(ref velocities[i], Mode, in Force, Strength, deltaTime);
    }
}

// one signed magnitude along an axis. separate from LinearForce because one number is easier to drive
public sealed class GravityForce : PositionModuleBase
{
    public float3 Axis = float3.Up;
    public float Magnitude = -9.81f;

    public override ParticleSimPhase Phase => ParticleSimPhase.Force;

    public override void SimulateChunk(int offset, int count, float deltaTime)
    {
        if (PositionModule == null)
            return;
        var step = Axis * (Magnitude * deltaTime);
        if (step.LengthSquared < 1e-12f)
            return;
        var velocities = PositionModule.Velocities.Slice(offset, count);
        for (int i = 0; i < count; i++)
            velocities[i] += step;
    }
}

// per second fraction of current speed, clamped at zero so a long frame cant reverse a particle
public sealed class VelocityDrag : PositionModuleBase
{
    public float Drag = 1f;

    public override ParticleSimPhase Phase => ParticleSimPhase.Force;

    public override void SimulateChunk(int offset, int count, float deltaTime)
    {
        if (PositionModule == null)
            return;
        float keep = MathF.Max(0f, 1f - MathF.Max(0f, Drag) * deltaTime);
        var velocities = PositionModule.Velocities.Slice(offset, count);
        for (int i = 0; i < count; i++)
            velocities[i] *= keep;
    }
}

public sealed class AngularVelocityDrag : RotationModuleBase
{
    public float Drag = 1f;

    public override ParticleSimPhase Phase => ParticleSimPhase.Force;

    public override void SimulateChunk(int offset, int count, float deltaTime)
    {
        if (RotationModule == null)
            return;
        float keep = MathF.Max(0f, 1f - MathF.Max(0f, Drag) * deltaTime);
        var angular = RotationModule.AngularVelocities.Slice(offset, count);
        for (int i = 0; i < count; i++)
            angular[i] *= keep;
    }
}

// with angular drag it settles at a terminal spin rate
public sealed class ConstantAngularVelocityForce : RotationModuleBase
{
    // rad/s^2, per axis
    public float3 Force;

    public override ParticleSimPhase Phase => ParticleSimPhase.Force;

    public override void SimulateChunk(int offset, int count, float deltaTime)
    {
        if (RotationModule == null)
            return;
        var step = Force * deltaTime;
        var angular = RotationModule.AngularVelocities.Slice(offset, count);
        for (int i = 0; i < count; i++)
            angular[i] += step;
    }
}

public enum RadialForceMode
{
    // gravity like, violent as fuck up close, hence the distance clamps
    InverseSquared,
    InverseLinear,
    Squared,
    Linear,

    // same pull everywhere inside the clamp range
    Constant,
}

public abstract class RadialForceBase : PositionModuleBase
{
    public float Force = 1f;
    public RadialForceMode Mode = RadialForceMode.InverseSquared;
    public float MinDistance = 0.01f;
    public float MaxDistance = float.PositiveInfinity;
    public float MinForce = float.NegativeInfinity;
    public float MaxForce = float.PositiveInfinity;

    private float _minDistSqr;
    private float _maxDistSqr;
    private float _minDistInv;
    private float _maxDistInv;

    public override ParticleSimPhase Phase => ParticleSimPhase.Force;

    public override void PrepareUpdate(float deltaTime)
    {
        float min = MathF.Max(MinDistance, 1e-4f);
        _minDistSqr = min * min;
        _maxDistSqr = MaxDistance * MaxDistance;
        _minDistInv = 1f / min;
        _maxDistInv = MaxDistance > 0f ? 1f / MaxDistance : 0f;
    }

    // centre to particle, sim space
    protected abstract float3 GetOffset(int particleIndex);

    public override void SimulateChunk(int offset, int count, float deltaTime)
    {
        if (PositionModule == null)
            return;
        var velocities = PositionModule.Velocities.Slice(offset, count);
        float scaled = Force * deltaTime;

        for (int i = 0; i < count; i++)
        {
            var delta = GetOffset(offset + i);
            float sqrDistance = delta.LengthSquared;
            if (sqrDistance < 1e-12f)
                continue;
            float distance = MathF.Sqrt(sqrDistance);
            var direction = delta / distance;
            float invDistance = 1f / distance;

            float magnitude = Mode switch
            {
                RadialForceMode.InverseSquared => scaled / ParticleMath.Clamp(sqrDistance, _minDistSqr, _maxDistSqr),
                RadialForceMode.InverseLinear => scaled * ParticleMath.Clamp(invDistance, _maxDistInv, _minDistInv),
                RadialForceMode.Squared => scaled * ParticleMath.Clamp(sqrDistance, _minDistSqr, _maxDistSqr),
                RadialForceMode.Linear => scaled * ParticleMath.Clamp(distance, MinDistance, MaxDistance),
                RadialForceMode.Constant => scaled,
                _ => 0f,
            };
            magnitude = ParticleMath.Clamp(magnitude, MinForce, MaxForce);
            velocities[i] += ParticleForceHelper.FilterInvalid(direction * magnitude);
        }
    }
}

public sealed class RadialForce : RadialForceBase
{
    public float3 Center;

    protected override float3 GetOffset(int particleIndex)
        => Simulation.RenderPositions[particleIndex] - Center;
}

// pulls each particle back to where it was BORN, not a shared centre
public sealed class OriginRadialForce : RadialForceBase
{
    protected override float3 GetOffset(int particleIndex)
        => Simulation.StartingPositions[particleIndex] - Simulation.RenderPositions[particleIndex];
}

public sealed class AttractorForce : PositionModuleBase
{
    public float3 Center;
    public float Strength = 4f;

    // distance where the pull hits zero, 0 means no falloff
    public float Range;

    public override ParticleSimPhase Phase => ParticleSimPhase.Force;

    public override void SimulateChunk(int offset, int count, float deltaTime)
    {
        if (PositionModule == null)
            return;
        var positions = Simulation.RenderPositions.Slice(offset, count);
        var velocities = PositionModule.Velocities.Slice(offset, count);
        float strength = Strength * deltaTime;
        float range = Range;

        for (int i = 0; i < count; i++)
        {
            var delta = Center - positions[i];
            float distance = delta.Length;
            if (distance < 1e-4f)
                continue;
            float falloff = range > 0f ? MathF.Max(0f, 1f - distance / range) : 1f;
            velocities[i] += delta / distance * (strength * falloff);
        }
    }
}

public sealed class TurbulentForce : PositionModuleBase
{
    public ParticleForceMode Mode = ParticleForceMode.Additive;
    public float Strength = 1f;
    public float Frequency = 2f;
    public float ScrollSpeed = 0.6f;

    // scroll phase, seconds. advanced by ScrollSpeed each step, set it directly to sync two systems
    public float TimeOffset;

    private float _phase;

    public override ParticleSimPhase Phase => ParticleSimPhase.Force;

    public override void PrepareUpdate(float deltaTime)
    {
        TimeOffset += deltaTime * ScrollSpeed;
        _phase = TimeOffset;
    }

    public override void SimulateChunk(int offset, int count, float deltaTime)
    {
        if (PositionModule == null)
            return;
        var positions = Simulation.RenderPositions.Slice(offset, count);
        var velocities = PositionModule.Velocities.Slice(offset, count);
        float frequency = MathF.Max(Frequency, 1e-3f);
        float time = _phase;
        float strength = Strength * 0.5f;

        for (int i = 0; i < count; i++)
        {
            var p = positions[i] * frequency;
            var swirl = new float3(
                MathF.Sin(p.y + time * 1.7f) + MathF.Sin(p.z * 1.3f + time),
                MathF.Sin(p.z + time * 1.3f) + MathF.Sin(p.x * 1.7f + time),
                MathF.Sin(p.x + time) + MathF.Sin(p.y * 1.1f + time * 2.1f));
            ParticleForceHelper.Apply(ref velocities[i], Mode, in swirl, strength, deltaTime);
        }
    }
}
