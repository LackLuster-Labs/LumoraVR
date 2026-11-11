// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using Lumora.Core.Math;

namespace Lumora.Simulation.Particles.Modules;

public enum RibbonTimeSplitMode
{
    // clock runs from the ribbon's first particle, cuts at a fixed cadence however fast particles arrive
    SinceRibbonStart,

    // clock resets on every particle, so only a GAP in emission cuts. a stuttering emitter gives separate streaks
    SinceLastParticle,
}

// poll for every joining particle cut or not, skip one and a counter or timestamp goes stale and shifts later cuts
public interface IRibbonSplitter
{
    bool ShouldSplit(ParticleRibbonsModule ribbons, int particleIndex);
}

public sealed class ParticleRibbonsModule : ParticleSimModule
{
    public const int RibbonLimit = 1024;
    public const int RibbonLengthLimit = 512;

    private struct RibbonMembership
    {
        public int RibbonId;
        public int Sequence;
    }

    private struct RibbonEntry
    {
        public int RibbonId;
        public int Sequence;
        public int Particle;
    }

    private readonly ParticleBuffer<RibbonMembership> _membership = new();
    private readonly List<IRibbonSplitter> _splitters = new();

    private RibbonEntry[] _entries = System.Array.Empty<RibbonEntry>();
    private float _distributionAccumulator;

    // one open ribbon per lane. one lane is the plain stream, same ids, cuts and order as without lanes
    private int[] _laneRibbon = { 0 };
    private int[] _laneLength = { 0 };
    private int[] _laneSequence = { 0 };
    private int _laneCount = 1;
    private int _nextLane;
    private int _lastLane;
    private int _newestRibbonId;

    public const int LaneLimit = 64;

    // particles get dealt round robin into this many ribbons side by side, 3 turns one spiralling stream into three
    // interleaved bands
    // a splitter cut closes every lane at once, MaxRibbonLength each lane on its own -xlinka
    public int Lanes = 1;

    // past this the OLDEST ribbons are dropped
    public int MaxRibbons = 64;

    // particles per ribbon, reaching it cuts like a splitter would
    public int MaxRibbonLength = 64;

    public float Ratio = 1f;
    public StrandDistribution Distribution = StrandDistribution.Random;

    public bool UseParticleColor = true;
    public bool UseParticleSize = true;
    public ParticleSizeAxis WidthAxis = ParticleSizeAxis.Average;

    // sampled 0 at the newest particle, 1 at the oldest
    public FloatCurve? WidthOverRibbon;
    public ColorGradient? ColorOverRibbon;

    public float WidthScale = 1f;
    public colorHDR ColorScale = colorHDR.White;

    public StrandUVMode UVMode = StrandUVMode.StretchAlongStrand;
    public StrandAlignment Alignment = StrandAlignment.CameraFacing;
    public float3 AlignmentUp = float3.Up;
    public float TileLength = 1f;
    public int Smoothing = 4;

    public override ParticleSimPhase Phase => ParticleSimPhase.Output;

    public override bool AllowMultipleInstances => false;

    public override void SimulateChunk(int offset, int count, float deltaTime) { }

    public ParticleStrandOutput Output { get; } = new();

    public int RibbonCount => Output.StrandCount;

    public int CurrentRibbonId => _laneRibbon[_lastLane];

    public int LaneCount => _laneCount;

    public override void ModulesUpdated()
    {
        base.ModulesUpdated();
        _splitters.Clear();
        for (int i = 0; i < Simulation.ModuleCount; i++)
        {
            var module = Simulation.GetModule(i);
            if (module.IsActive && module is IRibbonSplitter splitter)
                _splitters.Add(splitter);
        }
    }

    public override void InitializeNewParticles(int index, int count)
        => _membership.IncreaseCount(count).Fill(new RibbonMembership { RibbonId = -1 });

    public override void NewParticlesInitialized(int index, int count)
    {
        var membership = _membership.Array;
        int maxLength = System.Math.Clamp(MaxRibbonLength, 2, RibbonLengthLimit);
        SyncLanes();

        for (int i = 0; i < count; i++)
        {
            int particle = index + i;
            if (!PassesDistribution())
            {
                membership[particle].RibbonId = -1;
                continue;
            }

            bool split = false;
            for (int s = 0; s < _splitters.Count; s++)
            {
                if (_splitters[s].ShouldSplit(this, particle))
                    split = true;
            }

            // no cut before a ribbon's first particle, it'd leave an empty ribbon and shift every id by one
            if (split)
            {
                bool cut = false;
                for (int l = 0; l < _laneCount; l++)
                {
                    if (_laneLength[l] > 0)
                    {
                        OpenRibbon(l);
                        cut = true;
                    }
                }
                if (cut)
                    _nextLane = 0;
            }

            int lane = _nextLane;
            _nextLane = lane + 1 < _laneCount ? lane + 1 : 0;
            if (_laneLength[lane] >= maxLength)
                OpenRibbon(lane);

            membership[particle].RibbonId = _laneRibbon[lane];
            membership[particle].Sequence = _laneSequence[lane]++;
            _laneLength[lane]++;
            _lastLane = lane;
        }
    }

    private void OpenRibbon(int lane)
    {
        _laneRibbon[lane] = ++_newestRibbonId;
        _laneLength[lane] = 0;
        _laneSequence[lane] = 0;
    }

    // lane count changed live, every lane starts a fresh ribbon and the ones already drawn finish where they are
    private void SyncLanes()
    {
        int lanes = System.Math.Clamp(Lanes, 1, LaneLimit);
        if (lanes == _laneCount)
            return;
        _laneRibbon = new int[lanes];
        _laneLength = new int[lanes];
        _laneSequence = new int[lanes];
        _laneCount = lanes;
        for (int l = 0; l < lanes; l++)
            OpenRibbon(l);
        _nextLane = 0;
        _lastLane = 0;
    }

    public override void ParticlesRemoved(ReadOnlySpan<ParticleMove> moves, int newCount)
        => _membership.ApplyCompaction(moves, newCount);

    public override void TrimParticles(int newCount) => _membership.TrimParticles(newCount);

    public override void PostprocessUpdate(float deltaTime)
    {
        int live = Simulation.ParticleCount;
        if (_entries.Length < live)
            _entries = new RibbonEntry[System.Math.Max(live, _entries.Length * 2)];

        var membership = _membership.Array;
        int count = 0;
        for (int i = 0; i < live; i++)
        {
            if (membership[i].RibbonId < 0)
                continue;
            _entries[count].RibbonId = membership[i].RibbonId;
            _entries[count].Sequence = membership[i].Sequence;
            _entries[count].Particle = i;
            count++;
        }

        Sort(_entries, count);
        Publish(count);
    }

    private void Publish(int count)
    {
        var output = Output;
        output.Begin();
        output.UVMode = UVMode;
        output.Alignment = Alignment;
        output.AlignmentUp = AlignmentUp;
        output.TileLength = MathF.Max(TileLength, 1e-4f);
        output.Smoothing = System.Math.Clamp(Smoothing, 1, 32);
        output.Version++;

        if (count == 0)
            return;

        int maxRibbons = System.Math.Clamp(MaxRibbons, 1, RibbonLimit);
        int maxLength = System.Math.Clamp(MaxRibbonLength, 2, RibbonLengthLimit);

        // runs are in ascending ribbon id, newest at the end. count the drawable ones and skip from the front to drop the oldest
        int drawable = 0;
        for (int i = 0; i < count;)
        {
            int end = RunEnd(i, count);
            if (end - i >= 2)
                drawable++;
            i = end;
        }
        int skip = System.Math.Max(0, drawable - maxRibbons);

        var widthCurve = WidthOverRibbon;
        var colorGradient = ColorOverRibbon;
        bool hasWidthCurve = widthCurve != null && widthCurve.KeyCount > 0;
        bool hasColorGradient = colorGradient != null && colorGradient.KeyCount > 0;

        var renderPositions = Simulation.RenderPositions;
        var renderColors = Simulation.RenderColors;
        var renderSizes = Simulation.RenderSizes;

        for (int i = 0; i < count;)
        {
            int end = RunEnd(i, count);
            int length = end - i;
            if (length < 2)
            {
                i = end;
                continue;
            }
            if (skip > 0)
            {
                skip--;
                i = end;
                continue;
            }

            int points = System.Math.Min(length, maxLength);
            int start = output.PointCount;
            output.ReservePoints(points, out var positions, out var colors, out var widths);

            float inverse = 1f / (points - 1);
            float arc = 0f;
            for (int j = 0; j < points; j++)
            {
                int particle = _entries[i + j].Particle;
                float t = j * inverse;

                var position = renderPositions[particle];
                positions[j] = position;

                var color = ColorScale;
                if (UseParticleColor)
                    color *= renderColors[particle];
                if (hasColorGradient)
                    color *= colorGradient!.Sample(t);
                colors[j] = color;

                float width = WidthScale;
                if (UseParticleSize)
                    width *= ParticleSizeAxisHelper.Resolve(renderSizes[particle], WidthAxis);
                if (hasWidthCurve)
                    width *= widthCurve!.Sample(t);
                widths[j] = width;

                if (j > 0)
                    arc += (position - positions[j - 1]).Length;
            }

            output.AddStrand(start, points, arc);
            i = end;
        }
    }

    private int RunEnd(int start, int count)
    {
        int id = _entries[start].RibbonId;
        int i = start + 1;
        while (i < count && _entries[i].RibbonId == id)
            i++;
        return i;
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

    // heapsort not Array.Sort, in place, no recursion, no comparer, no bloody allocs on an every frame path -xlinka
    private static void Sort(RibbonEntry[] entries, int count)
    {
        for (int i = count / 2 - 1; i >= 0; i--)
            SiftDown(entries, i, count);
        for (int end = count - 1; end > 0; end--)
        {
            (entries[0], entries[end]) = (entries[end], entries[0]);
            SiftDown(entries, 0, end);
        }
    }

    private static void SiftDown(RibbonEntry[] entries, int root, int count)
    {
        while (true)
        {
            int child = root * 2 + 1;
            if (child >= count)
                return;
            if (child + 1 < count && Precedes(entries[child], entries[child + 1]))
                child++;
            if (!Precedes(entries[root], entries[child]))
                return;
            (entries[root], entries[child]) = (entries[child], entries[root]);
            root = child;
        }
    }

    // ribbon id ascending, then sequence DESCENDING, so point 0 of a published ribbon is its newest end, same as trails
    private static bool Precedes(in RibbonEntry a, in RibbonEntry b)
    {
        if (a.RibbonId != b.RibbonId)
            return a.RibbonId < b.RibbonId;
        return a.Sequence > b.Sequence;
    }
}

public abstract class RibbonSplitterModule : ParticleSimModule, IRibbonSplitter
{
    public override ParticleSimPhase Phase => ParticleSimPhase.Initializer;

    public override void SimulateChunk(int offset, int count, float deltaTime) { }

    public abstract bool ShouldSplit(ParticleRibbonsModule ribbons, int particleIndex);
}

// run length drawn per ribbon from the range, same min and max for fixed-length ribbons
public sealed class SequenceRibbonSplitter : RibbonSplitterModule
{
    public int MinCount = 5;
    public int MaxCount = 10;

    private int _remaining;

    public override bool ShouldSplit(ParticleRibbonsModule ribbons, int particleIndex)
    {
        if (_remaining > 0)
        {
            _remaining--;
            return false;
        }
        int min = System.Math.Max(1, MinCount);
        int max = System.Math.Max(min, MaxCount);
        int length = min == max ? min : Simulation.Random.Range(min, max + 1);
        _remaining = length - 1;
        return true;
    }
}

public sealed class TimeProximityRibbonSplitter : RibbonSplitterModule
{
    public float Interval = 0.25f;
    public RibbonTimeSplitMode Mode = RibbonTimeSplitMode.SinceRibbonStart;

    private float _lastTime = float.NegativeInfinity;

    public override bool ShouldSplit(ParticleRibbonsModule ribbons, int particleIndex)
    {
        float now = Simulation.Time;
        if (now - _lastTime >= Interval)
        {
            _lastTime = now;
            return true;
        }
        if (Mode == RibbonTimeSplitMode.SinceLastParticle)
            _lastTime = now;
        return false;
    }
}
