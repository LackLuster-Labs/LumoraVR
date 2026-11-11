// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using Lumora.Core.Math;

namespace Lumora.Simulation.Particles.Modules;

// a box placed in simulation space that holds a volume texture's texels. the box is the unit cube, -0.5 to 0.5 on each
// axis, moved into place by VolumeToSimulation -xlinka
public abstract class VolumeModuleBase : PositionModuleBase
{
    private float4x4 _volumeToSimulation = float4x4.Identity;
    private float4x4 _simulationToVolume = float4x4.Identity;
    private floatQ _turn = floatQ.Identity;

    public VolumeTexels? Volume;

    // Clamp reads nothing outside the box, Repeat tiles it through all space
    public ParticleImageWrap Wrap = ParticleImageWrap.Clamp;

    public VolumeFilter Filter = VolumeFilter.Trilinear;

    protected VolumeWrap SampleWrap => Wrap == ParticleImageWrap.Repeat ? VolumeWrap.Repeat : VolumeWrap.Clamp;

    public float4x4 VolumeToSimulation
    {
        get => _volumeToSimulation;
        set
        {
            _volumeToSimulation = value;
            var inverse = value.Inverse;
            _simulationToVolume = IsFinite(inverse) ? inverse : float4x4.Identity;
            value.Decompose(out _, out var turn, out _);
            _turn = turn.Normalized;
        }
    }

    protected float4x4 SimulationToVolume => _simulationToVolume;

    // just the boxs rotation for vectors read out of it, a 10 m box shouldnt make a force 10 times stronger
    protected floatQ Turn => _turn;

    // false outside the box when clamped. uvw is 0 to 1 across the box
    protected bool ToVolume(in float3 position, out float3 uvw)
    {
        var local = _simulationToVolume.MultiplyPoint(position);
        uvw = new float3(local.x + 0.5f, local.y + 0.5f, local.z + 0.5f);
        if (Wrap == ParticleImageWrap.Repeat)
            return true;
        return uvw.x >= 0f && uvw.x <= 1f && uvw.y >= 0f && uvw.y <= 1f && uvw.z >= 0f && uvw.z <= 1f;
    }

    private static bool IsFinite(in float4x4 m)
    {
        var p = m.MultiplyPoint(float3.One);
        return float.IsFinite(p.x) && float.IsFinite(p.y) && float.IsFinite(p.z);
    }
}

// texel rgb is direction and strength in the box's own axes
public sealed class VolumeForce : VolumeModuleBase
{
    // texels 0..1 map to -1..1 like a normal image stores them. off reads them raw for float images
    public bool Signed = true;

    public float Strength = 1f;
    public ParticleForceMode Mode = ParticleForceMode.Additive;

    public override ParticleSimPhase Phase => ParticleSimPhase.Force;

    public override void SimulateChunk(int offset, int count, float deltaTime)
    {
        var volume = Volume;
        if (volume == null || PositionModule == null)
            return;
        var positions = Simulation.RenderPositions.Slice(offset, count);
        var velocities = PositionModule.Velocities.Slice(offset, count);
        var turn = Turn;
        var wrap = SampleWrap;
        var filter = Filter;
        bool signed = Signed;
        float strength = Strength;
        var mode = Mode;
        for (int i = 0; i < count; i++)
        {
            if (!ToVolume(positions[i], out var uvw))
                continue;
            var texel = volume.Sample(uvw, filter, wrap);
            var force = signed
                ? new float3(texel.r * 2f - 1f, texel.g * 2f - 1f, texel.b * 2f - 1f)
                : new float3(texel.r, texel.g, texel.b);
            force = turn * force;
            ParticleForceHelper.Apply(ref velocities[i], mode, in force, strength, deltaTime);
        }
    }
}

public sealed class VolumeColor : VolumeModuleBase
{
    // Clamp only, tint outside the box
    public colorHDR OutsideColor = colorHDR.White;

    public override ParticleSimPhase Phase => ParticleSimPhase.Appearance;
    public override ParticleRenderChannel Consumes => ParticleRenderChannel.Color;
    public override ParticleRenderChannel Produces => ParticleRenderChannel.Color;
    public override ParticleLookRole LookRole => ParticleLookRole.Color;

    public override void SimulateChunk(int offset, int count, float deltaTime)
    {
        var source = SourceColors.Slice(offset, count);
        var target = Simulation.RenderColors.Slice(offset, count);
        var volume = Volume;
        if (volume == null)
        {
            if (source != target)
                source.CopyTo(target);
            return;
        }
        var positions = Simulation.RenderPositions.Slice(offset, count);
        var wrap = SampleWrap;
        var filter = Filter;
        var outside = OutsideColor;
        for (int i = 0; i < count; i++)
        {
            var tint = ToVolume(positions[i], out var uvw) ? volume.Sample(uvw, filter, wrap) : outside;
            target[i] = source[i] * tint;
        }
    }
}
