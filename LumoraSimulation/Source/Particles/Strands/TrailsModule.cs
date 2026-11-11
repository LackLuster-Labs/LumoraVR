// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using Lumora.Core.Math;

namespace Lumora.Simulation.Particles.Modules;

public enum TrailInheritance
{
    // ignores the particle, only what the initializers gave it
    None,

    // sampled once at birth, kept as the particle fades or shrinks
    Birth,

    // sampled as each point is laid, the tail keeps the colour the particle had when it passed
    Continuous,

    // sampled every frame and written to every point, the whole trail changes together. one pass over the points per frame
    WholeTrail,
}

public enum StrandDistribution
{
    // independent draw per particle, right on average, clumpy at small counts
    Random,

    // deterministic every-Nth from an accumulator. even, same on every peer, doesn't touch the random stream
    Regular,
}

// fixed at birth before any point is laid, initializer modules multiply into this
public struct TrailStrandState
{
    public colorHDR BaseColor;
    public float BaseWidth;

    // multiplier on MaxPointAge for this trail
    public float AgeScale;

    // -1 once the particle died
    public int ParticleIndex;

    // seconds of death fade left, only meaningful once ParticleIndex is -1
    public float FadeRemaining;
}

public interface ITrailStrandInitializer
{
    void InitializeTrail(ParticleTrailsModule trails, int particleIndex, ref TrailStrandState state);
}

public sealed class ParticleTrailsModule : ParticleSimModule
{
    public const int TrailLimit = 4096;
    public const int PointLimit = 512;

    private readonly TrailPointStore _store = new();
    private readonly ParticleBuffer<int> _slotOf = new();
    private readonly List<ITrailStrandInitializer> _initializers = new();
    private SizeColorEnvelope? _envelope;

    private TrailStrandState[] _states = System.Array.Empty<TrailStrandState>();
    private int[] _active = System.Array.Empty<int>();
    private int[] _activeIndex = System.Array.Empty<int>();
    private int _activeCount;
    private int _configuredTrails;
    private int _configuredPoints;
    private float _distributionAccumulator;

    // which space the stored points are in right now, and this step's way into world space
    private bool _pointsInWorld;
    private float4x4 _toWorld = float4x4.Identity;
    private float _worldScale = 1f;

    // particles past this get no trail
    public int MaxTrails = 256;

    // ring size per trail, oldest point overwritten when full
    public int MaxPointsPerTrail = 48;

    // metres the tip must move from the last committed point before the next is committed
    public float MinVertexDistance = 0.02f;

    // seconds a point lives after being laid
    public float MaxPointAge = 0.6f;

    // fraction of particles that get a trail
    public float Ratio = 1f;

    public StrandDistribution Distribution = StrandDistribution.Random;

    // true cuts the trail when its particle dies, false lets it linger and fade
    public bool DieWithParticle;

    // seconds an orphaned trail takes to fade out. 0 skips the fade and the points age out on MaxPointAge
    public float DeathFadeTime = 0.25f;

    public TrailInheritance ColorInheritance = TrailInheritance.Continuous;
    public TrailInheritance WidthInheritance = TrailInheritance.Birth;
    public ParticleSizeAxis WidthAxis = ParticleSizeAxis.Average;

    // sampled 0 at the tip, the particle end, 1 at the oldest end
    public FloatCurve? WidthOverTrail;
    public ColorGradient? ColorOverTrail;

    public float WidthScale = 1f;
    public colorHDR ColorScale = colorHDR.White;

    public StrandUVMode UVMode = StrandUVMode.StretchAlongStrand;
    public StrandAlignment Alignment = StrandAlignment.CameraFacing;
    public float3 AlignmentUp = float3.Up;
    public float TileLength = 1f;

    // suggested smoothed vertices per control segment, the renderer can ignore it
    public int Smoothing = 4;

    // points laid in world space even while particles follow the systems slot so moving the system leaves drawn
    // trails where they are
    // the outputs InWorld flags which space a frame is in -xlinka
    public bool RecordInWorld;

    // true = width and colour from what the particle draws at
    // false = old save rule pre 11-18, bit for bit the particles starting size and colour read before its look
    // applies -xlinka
    public bool FollowDrawnLook;

    public override ParticleSimPhase Phase => ParticleSimPhase.Output;

    public override bool AllowMultipleInstances => false;

    // all work is in PostprocessUpdate, single threaded
    public override void SimulateChunk(int offset, int count, float deltaTime) { }

    public ParticleStrandOutput Output { get; } = new();

    public int TrailCount => _activeCount;

    public int TrailPointCapacity => _store.SlotCapacity * _store.PointsPerSlot;

    public int PointsIn(int activeIndex) => _store.CountOf(_active[activeIndex]);

    public override void ModulesUpdated()
    {
        base.ModulesUpdated();
        _initializers.Clear();
        _envelope = null;
        for (int i = 0; i < Simulation.ModuleCount; i++)
        {
            var module = Simulation.GetModule(i);
            if (module.IsActive && module is ITrailStrandInitializer initializer)
                _initializers.Add(initializer);
            if (module.IsActive && module is SizeColorEnvelope envelope)
                _envelope = envelope;
        }
    }

    // newborn size and colour for a trail, what itll draw at or the starting values on the old rule. starting size
    // alone is the 1 m placeholder on an unsized system
    public float3 BirthSizeOf(int particle)
        => FollowDrawnLook && _envelope != null ? _envelope.BaseSize(particle) : Simulation.StartingSizes[particle];

    private colorHDR BirthColorOf(int particle)
        => FollowDrawnLook && _envelope != null ? _envelope.BaseColor(particle) : Simulation.StartingColors[particle];

    public override void PrepareUpdate(float deltaTime)
    {
        _toWorld = Simulation.GlobalTransform;
        _worldScale = Simulation.SimulationScale;
        if (RecordInWorld != _pointsInWorld)
            MovePoints(RecordInWorld);

        int trails = System.Math.Clamp(MaxTrails, 1, TrailLimit);
        int points = System.Math.Clamp(MaxPointsPerTrail, 2, PointLimit);
        if (trails == _configuredTrails && points == _configuredPoints)
            return;

        // reshaping the slab drops every live trail. rings of different lengths cant be rehomed mid flight, points
        // from one trail end up in another, ffs -xlinka
        _configuredTrails = trails;
        _configuredPoints = points;
        _store.Configure(trails, points);
        _states = new TrailStrandState[trails];
        _active = new int[trails];
        _activeIndex = new int[trails];
        _activeIndex.AsSpan().Fill(-1);
        _activeCount = 0;
        _slotOf.AsSpan().Fill(-1);
    }

    public override void InitializeNewParticles(int index, int count)
        => _slotOf.IncreaseCount(count).Fill(-1);

    public override void NewParticlesInitialized(int index, int count)
    {
        if (_configuredTrails == 0)
            return;

        var slots = _slotOf.Array;
        for (int i = 0; i < count; i++)
        {
            if (_store.FreeSlots == 0)
                return;
            if (!PassesDistribution())
                continue;
            if (!_store.TryAllocate(out int slot))
                return;

            int particle = index + i;
            ref var state = ref _states[slot];
            state.BaseColor = ColorInheritance == TrailInheritance.Birth
                ? BirthColorOf(particle)
                : colorHDR.White;
            state.BaseWidth = WidthInheritance == TrailInheritance.Birth
                ? ParticleSizeAxisHelper.Resolve(BirthSizeOf(particle), WidthAxis)
                : 1f;
            state.AgeScale = 1f;
            state.FadeRemaining = 0f;
            state.ParticleIndex = particle;

            for (int k = 0; k < _initializers.Count; k++)
                _initializers[k].InitializeTrail(this, particle, ref state);

            slots[particle] = slot;
            AddActive(slot);

            ResolveAppearance(in state, particle, out var color, out float width);
            _store.Push(slot, TipOf(particle), color, width, Simulation.Time);
        }
    }

    // the particle's position and a width in the space the points are kept in
    private float3 TipOf(int particle)
    {
        var position = Simulation.RenderPositions[particle];
        return _pointsInWorld ? _toWorld.MultiplyPoint(position) : position;
    }

    private void MovePoints(bool toWorld)
    {
        var change = toWorld ? _toWorld : Simulation.WorldToSimulation;
        float widthScale = toWorld ? _worldScale : (_worldScale > 1e-12f ? 1f / _worldScale : 1f);
        for (int a = 0; a < _activeCount; a++)
        {
            int slot = _active[a];
            int count = _store.CountOf(slot);
            for (int i = 0; i < count; i++)
            {
                int raw = _store.RawIndex(slot, i);
                _store.Position(raw) = change.MultiplyPoint(_store.Position(raw));
                _store.Width(raw) *= widthScale;
            }
        }
        _pointsInWorld = toWorld;
    }

    // world-space points stay put, sim-space points follow it into the new space
    public override void RebaseParticles(in ParticleRebase rebase)
    {
        if (_pointsInWorld)
            return;
        for (int a = 0; a < _activeCount; a++)
        {
            int slot = _active[a];
            int count = _store.CountOf(slot);
            for (int i = 0; i < count; i++)
            {
                int raw = _store.RawIndex(slot, i);
                _store.Position(raw) = rebase.Point(_store.Position(raw));
            }
        }
    }

    public override void ParticlesDying(ReadOnlySpan<int> dyingIndexes)
    {
        var slots = _slotOf.Array;
        for (int i = 0; i < dyingIndexes.Length; i++)
        {
            int particle = dyingIndexes[i];
            int slot = slots[particle];
            if (slot < 0)
                continue;
            slots[particle] = -1;

            ref var state = ref _states[slot];
            state.ParticleIndex = -1;
            if (DieWithParticle || _store.CountOf(slot) < 2)
            {
                ReleaseTrail(slot);
                continue;
            }
            state.FadeRemaining = MathF.Max(DeathFadeTime, 0f);
        }
    }

    public override void ParticlesRemoved(ReadOnlySpan<ParticleMove> moves, int newCount)
    {
        _slotOf.ApplyCompaction(moves, newCount);
        var slots = _slotOf.Array;
        for (int i = 0; i < moves.Length; i++)
        {
            int slot = slots[moves[i].Dst];
            if (slot >= 0)
                _states[slot].ParticleIndex = moves[i].Dst;
        }
    }

    public override void TrimParticles(int newCount)
    {
        for (int a = _activeCount - 1; a >= 0; a--)
        {
            int slot = _active[a];
            ref var state = ref _states[slot];
            if (state.ParticleIndex < newCount)
                continue;
            state.ParticleIndex = -1;
            if (DieWithParticle || _store.CountOf(slot) < 2)
                ReleaseTrail(slot);
            else
                state.FadeRemaining = MathF.Max(DeathFadeTime, 0f);
        }
        _slotOf.TrimParticles(newCount);
        if (newCount < _slotOf.Capacity)
            _slotOf.AsSpan().Slice(newCount).Fill(-1);
    }

    public override void PostprocessUpdate(float deltaTime)
    {
        float now = Simulation.Time;
        float minDistance = _pointsInWorld ? MinVertexDistance * _worldScale : MinVertexDistance;
        float minDistanceSqr = minDistance * minDistance;
        float fadeTime = MathF.Max(DeathFadeTime, 0f);
        bool wholeTrail = ColorInheritance == TrailInheritance.WholeTrail
            || WidthInheritance == TrailInheritance.WholeTrail;

        for (int a = _activeCount - 1; a >= 0; a--)
        {
            int slot = _active[a];
            ref var state = ref _states[slot];
            int particle = state.ParticleIndex;

            if (particle >= 0)
            {
                AdvanceTip(slot, in state, particle, now, minDistanceSqr, wholeTrail);
            }
            else if (fadeTime > 0f)
            {
                state.FadeRemaining -= deltaTime;
                if (state.FadeRemaining <= 0f)
                {
                    ReleaseTrail(slot);
                    continue;
                }
            }

            ExpireTail(slot, now, MathF.Max(MaxPointAge * state.AgeScale, 1e-4f));

            if (particle < 0 && _store.CountOf(slot) < 2)
                ReleaseTrail(slot);
        }

        Publish(fadeTime);
    }

    private void AdvanceTip(int slot, in TrailStrandState state, int particle, float now, float minDistanceSqr, bool wholeTrail)
    {
        var position = TipOf(particle);
        ResolveAppearance(in state, particle, out var color, out float width);

        int count = _store.CountOf(slot);
        bool commit;
        if (count == 0)
        {
            commit = true;
        }
        else if (count == 1)
        {
            // one point cant be drawn so commit the second as soon as the particle moves at all, not one
            // MinVertexDistance later
            int first = _store.RawIndex(slot, 0);
            commit = (position - _store.Position(first)).LengthSquared > 0f;
            // laid at birth before the look applied so width and colour are the starting values, 1 m placeholder and
            // raw colour on an unsized untinted system
            // take what the particle draws at instead
            if (FollowDrawnLook)
            {
                _store.Width(first) = width;
                _store.Color(first) = color;
            }
        }
        else
        {
            // from the tip not the particles new position, that one commits a point a whole step short of
            // MinVertexDistance -xlinka
            commit = (_store.Position(_store.RawIndex(slot, 0)) - _store.Position(_store.RawIndex(slot, 1))).LengthSquared > minDistanceSqr;
        }

        if (commit)
        {
            _store.Push(slot, position, color, width, now);
        }
        else
        {
            int raw = _store.RawIndex(slot, 0);
            _store.Position(raw) = position;
            _store.Color(raw) = color;
            _store.Width(raw) = width;
            _store.Time(raw) = now;
        }

        if (!wholeTrail)
            return;

        int points = _store.CountOf(slot);
        for (int i = 1; i < points; i++)
        {
            int raw = _store.RawIndex(slot, i);
            if (ColorInheritance == TrailInheritance.WholeTrail)
                _store.Color(raw) = color;
            if (WidthInheritance == TrailInheritance.WholeTrail)
                _store.Width(raw) = width;
        }
    }

    private void ExpireTail(int slot, float now, float maxAge)
    {
        float cutoff = now - maxAge;
        while (_store.CountOf(slot) >= 2)
        {
            int count = _store.CountOf(slot);
            int oldest = _store.RawIndex(slot, count - 1);
            if (_store.Time(oldest) >= cutoff)
                return;

            int next = _store.RawIndex(slot, count - 2);
            float t1 = _store.Time(next);
            if (t1 <= cutoff)
            {
                _store.DropOldest(slot);
                continue;
            }

            // tail point expired but its neighbour hasnt, slide it along the segment onto the cutoff, dont drop the
            // segment or the tail flickers like shit
            float t0 = _store.Time(oldest);
            float span = t1 - t0;
            float u = span > 1e-6f ? System.Math.Clamp((cutoff - t0) / span, 0f, 1f) : 1f;
            _store.Position(oldest) = float3.Lerp(_store.Position(oldest), _store.Position(next), u);
            _store.Color(oldest) = colorHDR.Lerp(_store.Color(oldest), _store.Color(next), u);
            _store.Width(oldest) = _store.Width(oldest) + (_store.Width(next) - _store.Width(oldest)) * u;
            _store.Time(oldest) = cutoff;
            return;
        }

        if (_store.CountOf(slot) == 1 && _store.Time(_store.RawIndex(slot, 0)) < cutoff)
            _store.DropOldest(slot);
    }

    private void Publish(float fadeTime)
    {
        var output = Output;
        output.Begin();
        output.InWorld = _pointsInWorld;
        output.UVMode = UVMode;
        output.Alignment = Alignment;
        output.AlignmentUp = _pointsInWorld ? WorldDirection(AlignmentUp) : AlignmentUp;
        output.TileLength = MathF.Max(_pointsInWorld ? TileLength * _worldScale : TileLength, 1e-4f);
        output.Smoothing = System.Math.Clamp(Smoothing, 1, 32);

        var widthCurve = WidthOverTrail;
        var colorGradient = ColorOverTrail;
        bool hasWidthCurve = widthCurve != null && widthCurve.KeyCount > 0;
        bool hasColorGradient = colorGradient != null && colorGradient.KeyCount > 0;

        for (int a = 0; a < _activeCount; a++)
        {
            int slot = _active[a];
            int count = _store.CountOf(slot);
            if (count < 2)
                continue;

            ref var state = ref _states[slot];
            float fade = state.ParticleIndex < 0 && fadeTime > 0f
                ? System.Math.Clamp(state.FadeRemaining / fadeTime, 0f, 1f)
                : 1f;

            int start = output.PointCount;
            output.ReservePoints(count, out var positions, out var colors, out var widths);

            float inverse = 1f / (count - 1);
            float length = 0f;
            for (int i = 0; i < count; i++)
            {
                int raw = _store.RawIndex(slot, i);
                float t = i * inverse;
                var position = _store.Position(raw);
                positions[i] = position;

                var color = _store.Color(raw) * ColorScale;
                if (hasColorGradient)
                    color *= colorGradient!.Sample(t);
                color.a *= fade;
                colors[i] = color;

                float width = _store.Width(raw) * WidthScale;
                if (hasWidthCurve)
                    width *= widthCurve!.Sample(t);
                widths[i] = width;

                if (i > 0)
                    length += (position - positions[i - 1]).Length;
            }

            output.AddStrand(start, count, length);
        }

        output.Version++;
    }

    private float3 WorldDirection(in float3 direction)
    {
        var turned = _toWorld.MultiplyVector(direction);
        float length = turned.Length;
        return length > 1e-12f ? turned / length : direction;
    }

    private void ResolveAppearance(in TrailStrandState state, int particle, out colorHDR color, out float width)
    {
        color = state.BaseColor;
        width = state.BaseWidth;
        if (ColorInheritance is TrailInheritance.Continuous or TrailInheritance.WholeTrail)
            color *= Simulation.RenderColors[particle];
        if (WidthInheritance is TrailInheritance.Continuous or TrailInheritance.WholeTrail)
            width *= ParticleSizeAxisHelper.Resolve(Simulation.RenderSizes[particle], WidthAxis);
        if (_pointsInWorld)
            width *= _worldScale;
    }

    private bool PassesDistribution()
    {
        float ratio = Ratio;
        if (ratio >= 1f)
            return true;
        if (!(ratio > 0f))
            return false;
        if (Distribution == StrandDistribution.Regular)
        {
            _distributionAccumulator += ratio;
            if (_distributionAccumulator < 1f)
                return false;
            _distributionAccumulator -= 1f;
            return true;
        }
        return Simulation.Random.Value < ratio;
    }

    private void ReleaseTrail(int slot)
    {
        RemoveActive(slot);
        _store.Release(slot);
    }

    private void AddActive(int slot)
    {
        _activeIndex[slot] = _activeCount;
        _active[_activeCount++] = slot;
    }

    private void RemoveActive(int slot)
    {
        int position = _activeIndex[slot];
        if (position < 0)
            return;
        int last = --_activeCount;
        int moved = _active[last];
        _active[position] = moved;
        _activeIndex[moved] = position;
        _activeIndex[slot] = -1;
    }
}

public abstract class TrailStrandInitializer : ParticleSimModule, ITrailStrandInitializer
{
    public override ParticleSimPhase Phase => ParticleSimPhase.Initializer;

    public override void SimulateChunk(int offset, int count, float deltaTime) { }

    public abstract void InitializeTrail(ParticleTrailsModule trails, int particleIndex, ref TrailStrandState state);
}

public sealed class TrailWidthConstantInitializer : TrailStrandInitializer
{
    public float Width = 1f;

    public override void InitializeTrail(ParticleTrailsModule trails, int particleIndex, ref TrailStrandState state)
        => state.BaseWidth *= Width;
}

public sealed class TrailWidthRangeInitializer : TrailStrandInitializer
{
    public float MinWidth = 0.5f;
    public float MaxWidth = 1f;

    public override void InitializeTrail(ParticleTrailsModule trails, int particleIndex, ref TrailStrandState state)
        => state.BaseWidth *= Simulation.Random.Range(MinWidth, MaxWidth);
}

public sealed class TrailColorConstantInitializer : TrailStrandInitializer
{
    public colorHDR Color = colorHDR.White;

    public override void InitializeTrail(ParticleTrailsModule trails, int particleIndex, ref TrailStrandState state)
        => state.BaseColor *= Color;
}

public sealed class TrailColorRangeInitializer : TrailStrandInitializer
{
    public colorHDR MinColor = colorHDR.White;
    public colorHDR MaxColor = colorHDR.White;

    public override void InitializeTrail(ParticleTrailsModule trails, int particleIndex, ref TrailStrandState state)
        => state.BaseColor *= Simulation.Random.Range(MinColor, MaxColor);
}

// scales this trail's point lifetime against MaxPointAge
public sealed class TrailLifetimeConstantInitializer : TrailStrandInitializer
{
    public float Lifetime = 1f;

    public override void InitializeTrail(ParticleTrailsModule trails, int particleIndex, ref TrailStrandState state)
        => state.AgeScale *= Lifetime;
}

public sealed class TrailLifetimeRangeInitializer : TrailStrandInitializer
{
    public float MinLifetime = 0.5f;
    public float MaxLifetime = 1f;

    public override void InitializeTrail(ParticleTrailsModule trails, int particleIndex, ref TrailStrandState state)
        => state.AgeScale *= Simulation.Random.Range(MinLifetime, MaxLifetime);
}

// trail length follows particle size, mixed sizes get proportionate streaks
public sealed class TrailLifetimeFromSizeInitializer : TrailStrandInitializer
{
    public float ReferenceSize = 1f;
    public ParticleSizeAxis Axis = ParticleSizeAxis.Average;

    public override void InitializeTrail(ParticleTrailsModule trails, int particleIndex, ref TrailStrandState state)
    {
        float reference = ReferenceSize;
        if (!(MathF.Abs(reference) > 1e-6f))
            return;
        float size = ParticleSizeAxisHelper.Resolve(trails.BirthSizeOf(particleIndex), Axis);
        float scale = size / reference;
        if (float.IsNaN(scale) || float.IsInfinity(scale))
            return;
        state.AgeScale *= MathF.Max(0f, scale);
    }
}
