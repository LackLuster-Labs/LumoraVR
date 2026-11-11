// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using Lumora.Core.Math;

namespace Lumora.Simulation.Particles.Modules;

public enum ParticleLightKind
{
    Point,

    // cone along Direction, SpotAngle either side of it
    Spot,
}

public enum ParticleLightAim
{
    // module's Direction, sim space
    Fixed,

    // along velocity, the module's Direction while the particle is still
    Velocity,

    // particle rotation applied to the module's Axis
    Facing,
}

public enum ParticleLightSelection
{
    EveryNth,

    // considers every particle, keeps the highest ranked
    Importance,
}

// the sim publishes a ranked, capped list of these every frame. the renderer picks which become real lights from Rank
// and Key without flickering
public readonly struct ParticleLightCandidate
{
    public readonly float3 Position;

    // tint only, intensity is separate so a renderer can scale one without the other
    public readonly colorHDR Color;

    public readonly float Intensity;

    public readonly float Range;

    // this frame's worth, higher wins. formula in ParticleLightsModule
    public readonly float Rank;

    // stable for the particles life and across compaction so a renderer can match last frames lights
    // from the birth seed, distinct in practice but not guaranteed unique so a match is a hint not an assert
    public readonly uint Key;

    public readonly ParticleLightKind Kind;

    // Spot only, unit length, sim space
    public readonly float3 Direction;

    // Spot only, degrees from axis to edge, the cone is twice this across
    public readonly float SpotAngle;

    public ParticleLightCandidate(in float3 position, in colorHDR color, float intensity, float range, float rank, uint key)
        : this(position, color, intensity, range, rank, key, ParticleLightKind.Point, float3.Down, 0f)
    {
    }

    public ParticleLightCandidate(in float3 position, in colorHDR color, float intensity, float range, float rank, uint key,
        ParticleLightKind kind, in float3 direction, float spotAngle)
    {
        Position = position;
        Color = color;
        Intensity = intensity;
        Range = range;
        Rank = rank;
        Key = key;
        Kind = kind;
        Direction = direction;
        SpotAngle = spotAngle;
    }
}

// Candidates are sorted by descending rank. Renderers must retain a lit Key until beaten by about 1.25x and ramp intensity over about 0.1 s to avoid flicker. - xlinka
public sealed class ParticleLightsModule : PositionModuleBase
{
    public const int CandidateLimit = 256;

    private ParticleLightCandidate[] _candidates = System.Array.Empty<ParticleLightCandidate>();
    private int _count;

    public int MaxLights = 16;

    // EveryNth stride, 1 considers every particle
    public int Stride = 8;

    public ParticleLightSelection Selection = ParticleLightSelection.EveryNth;

    public colorHDR BaseColor = colorHDR.White;
    public float BaseIntensity = 1f;
    public float BaseRange = 4f;

    public bool ColorFromParticle = true;

    // particle alpha folded into intensity so the light fades with the particle
    public bool IntensityFromAlpha = true;

    public bool RangeFromSize = true;
    public ParticleSizeAxis RangeAxis = ParticleSizeAxis.Average;

    // lifetime fractions where rank ramps up at birth and down before death
    public float RiseFraction = 0.1f;
    public float FallFraction = 0.25f;

    public ParticleLightKind Kind = ParticleLightKind.Point;
    public ParticleLightAim Aim = ParticleLightAim.Velocity;

    // Fixed aim, also the fallback for a still particle under Velocity
    public float3 Direction = float3.Down;

    // Facing aim, particle local axis the cone opens along
    public float3 Axis = float3.Forward;

    // degrees, axis to edge
    public float SpotAngle = 30f;

    public override ParticleSimPhase Phase => ParticleSimPhase.Output;

    public override bool AllowMultipleInstances => false;

    public override void SimulateChunk(int offset, int count, float deltaTime) { }

    // valid [0, CandidateCount), sorted by Rank descending
    public ParticleLightCandidate[] Candidates => _candidates;

    public int CandidateCount => _count;

    public override void PostprocessUpdate(float deltaTime)
    {
        int cap = System.Math.Clamp(MaxLights, 0, CandidateLimit);
        if (_candidates.Length < cap)
            _candidates = new ParticleLightCandidate[cap];
        _count = 0;
        if (cap == 0)
            return;

        int live = Simulation.ParticleCount;
        if (live == 0)
            return;

        int stride = Selection == ParticleLightSelection.EveryNth
            ? System.Math.Max(1, Stride)
            : 1;

        var positions = Simulation.RenderPositions;
        var colors = Simulation.RenderColors;
        var sizes = Simulation.RenderSizes;
        var progression = Simulation.NormalizedProgressions;
        var seeds = Simulation.StartingSeeds;

        float rise = System.Math.Clamp(RiseFraction, 0f, 1f);
        float fall = System.Math.Clamp(FallFraction, 0f, 1f);

        var kind = Kind;
        bool spot = kind == ParticleLightKind.Spot;
        float spotAngle = System.Math.Clamp(SpotAngle, 0f, 179f);
        var aim = Aim;
        var fixedDirection = Direction.Length > 1e-6f ? Direction.Normalized : float3.Down;
        var axis = Axis.Length > 1e-6f ? Axis.Normalized : float3.Forward;
        var velocities = PositionModule != null ? PositionModule.Velocities : default;
        var rotations = Simulation.RenderRotations;

        for (int i = 0; i < live; i += stride)
        {
            var particleColor = colors[i];

            float intensity = BaseIntensity;
            if (IntensityFromAlpha)
                intensity *= particleColor.a;
            if (!(intensity > 0f))
                continue;

            float range = BaseRange;
            if (RangeFromSize)
                range *= ParticleSizeAxisHelper.Resolve(sizes[i], RangeAxis);
            if (!(range > 0f))
                continue;

            var tint = BaseColor;
            if (ColorFromParticle)
            {
                tint.r *= particleColor.r;
                tint.g *= particleColor.g;
                tint.b *= particleColor.b;
            }

            float rank = intensity * AgeWeight(progression[i], rise, fall);
            if (!(rank > 0f))
                continue;

            var direction = float3.Down;
            if (spot)
            {
                direction = fixedDirection;
                if (aim == ParticleLightAim.Velocity && i < velocities.Length)
                {
                    var velocity = velocities[i];
                    float speed = velocity.Length;
                    if (speed > 1e-4f)
                        direction = velocity / speed;
                }
                else if (aim == ParticleLightAim.Facing)
                {
                    direction = (rotations[i] * axis).Normalized;
                }
            }

            Insert(new ParticleLightCandidate(positions[i], tint, intensity, range, rank, seeds[i], kind, direction,
                spot ? spotAngle : 0f), cap);
        }
    }

    // 0 at birth and death, 1 in the middle. smoothstepped at both ends so rank doesn't jump at the threshold
    private static float AgeWeight(float progression, float rise, float fall)
    {
        float t = System.Math.Clamp(progression, 0f, 1f);
        float weight = 1f;
        if (rise > 0f)
            weight *= ParticleMath.SmoothStep(0f, rise, t);
        if (fall > 0f)
            weight *= 1f - ParticleMath.SmoothStep(1f - fall, 1f, t);
        return weight;
    }

    // keeps rank descending order. a full list usually costs one compare against the weakest entry, no shifting
    private void Insert(in ParticleLightCandidate candidate, int cap)
    {
        if (_count == cap)
        {
            if (candidate.Rank <= _candidates[_count - 1].Rank)
                return;
        }
        else
        {
            _count++;
        }

        int i = _count - 1;
        while (i > 0 && _candidates[i - 1].Rank < candidate.Rank)
        {
            _candidates[i] = _candidates[i - 1];
            i--;
        }
        _candidates[i] = candidate;
    }

    public override void TrimParticles(int newCount)
    {
        if (newCount == 0)
            _count = 0;
    }
}
