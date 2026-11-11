// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;

namespace Lumora.Simulation.Particles.Modules;

public enum FlipbookLoopMode
{
    // plays once, holds the last frame
    Once,

    Loop,

    PingPong,
}

public enum FlipbookDrive
{
    // stretched over the particle's lifetime, finishes as it dies
    Lifetime,

    // fixed frame rate, ignores lifetime
    Rate,
}

public enum FlipbookLayout
{
    // every frame in reading order
    WholeSheet,

    // one row only, each row is its own sequence
    SingleRow,

    // one tile per particle picked at birth, no animation
    RandomTile,
}

public sealed class ParticleFlipbookModule : ParticleSimModule
{
    private readonly ParticleBuffer<float> _frames = new();
    private readonly ParticleBuffer<int> _startFrames = new();
    private readonly ParticleBuffer<int> _rows = new();

    private int _resolvedFrameCount = 1;
    private int _sequenceLength = 1;
    private int _usableRows = 1;
    private float _cycleFrames = 1f;

    public int Columns = 1;
    public int Rows = 1;

    // 0 uses the whole sheet, set it when the last row is partly empty
    public int FrameCount;

    // Rate drive only
    public float FramesPerSecond = 12f;

    // Lifetime drive only, loops through the sheet per particle life
    public float CycleCount = 1f;

    public int StartFrame;

    // random start frame so a burst doesn't animate in lockstep
    public bool RandomStartFrame;

    public FlipbookLoopMode LoopMode = FlipbookLoopMode.Loop;
    public FlipbookDrive Drive = FlipbookDrive.Lifetime;

    public FlipbookLayout Layout = FlipbookLayout.WholeSheet;

    // SingleRow, row played, 0 is the top. ignored with RandomRow
    public int Row;

    // SingleRow only, each particle plays a row picked at birth
    public bool RandomRow;

    public override ParticleSimPhase Phase => ParticleSimPhase.Appearance;

    public override bool AllowMultipleInstances => false;

    // runs first in the newborn pass so a start-frame initializer has a column to write into
    public override int InitPriority => -100;

    // frame position per particle, [0, FrameCount). floor is the frame drawn, the fraction blends to the NEXT frame,
    // wrap that index modulo FrameCount
    public Span<float> Frames => _frames.AsSpan();

    // per-particle sheet offset on top of the animation, initializers write here
    public Span<int> StartFrames => _startFrames.AsSpan();

    // backing array of Frames for a renderer that keeps it between calls. valid entries [0, ParticleCount)
    public float[] FrameArray => _frames.Array;

    // frames in play after reconciling Columns, Rows and FrameCount, never below 1
    public int ResolvedFrameCount => _resolvedFrameCount;

    public int ResolvedColumns => System.Math.Max(1, Columns);

    public int ResolvedRows => System.Math.Max(1, Rows);

    // span the blend partner wraps in, the tile after a spans last is its first. one row in SingleRow, the whole
    // sheet otherwise, so a looping row crossfades back to its own start -xlinka
    public int WrapSpan => Layout == FlipbookLayout.SingleRow ? ResolvedColumns : _resolvedFrameCount;

    public override void PrepareUpdate(float deltaTime)
    {
        int total = ResolvedColumns * ResolvedRows;
        _resolvedFrameCount = FrameCount > 0 ? System.Math.Min(FrameCount, total) : total;
        if (_resolvedFrameCount < 1)
            _resolvedFrameCount = 1;
        _usableRows = UsableRows(_resolvedFrameCount);
        _sequenceLength = Layout switch
        {
            FlipbookLayout.SingleRow => ResolvedColumns,
            FlipbookLayout.RandomTile => 1,
            _ => _resolvedFrameCount,
        };
        _cycleFrames = _sequenceLength * MathF.Max(CycleCount, 0f);
    }

    // full rows only, a row cut short by FrameCount plays tiles off the end of the sheet
    private int UsableRows(int frames) => System.Math.Max(1, System.Math.Min(ResolvedRows, frames / ResolvedColumns));

    public override void InitializeNewParticles(int index, int count)
    {
        _frames.IncreaseCount(count).Fill(0f);
        var starts = _startFrames.IncreaseCount(count);
        var rows = _rows.IncreaseCount(count);

        int total = ResolvedColumns * ResolvedRows;
        int frames = FrameCount > 0 ? System.Math.Min(FrameCount, total) : total;
        if (frames < 1)
            frames = 1;
        var random = Simulation.Random;

        // the start frame IS the tile here, so a start-frame initializer running after this narrows the pick
        if (Layout == FlipbookLayout.RandomTile)
        {
            rows.Fill(0);
            for (int i = 0; i < starts.Length; i++)
                starts[i] = random.Range(0, frames);
            return;
        }

        int sequence = frames;
        if (Layout == FlipbookLayout.SingleRow)
        {
            sequence = ResolvedColumns;
            int usable = UsableRows(frames);
            if (RandomRow)
            {
                for (int i = 0; i < rows.Length; i++)
                    rows[i] = random.Range(0, usable);
            }
            else
            {
                rows.Fill(System.Math.Clamp(Row, 0, usable - 1));
            }
        }
        else
        {
            rows.Fill(0);
        }

        if (!RandomStartFrame)
        {
            starts.Fill(StartFrame);
            return;
        }
        for (int i = 0; i < starts.Length; i++)
            starts[i] = StartFrame + random.Range(0, sequence);
    }

    public override void SimulateChunk(int offset, int count, float deltaTime)
    {
        var frames = _frames.Slice(offset, count);
        var starts = _startFrames.Slice(offset, count);

        if (Layout == FlipbookLayout.RandomTile)
        {
            int tiles = _resolvedFrameCount;
            for (int i = 0; i < count; i++)
            {
                int tile = starts[i] % tiles;
                frames[i] = tile < 0 ? tile + tiles : tile;
            }
            return;
        }

        int total = _sequenceLength;
        float totalF = total;
        bool singleRow = Layout == FlipbookLayout.SingleRow;
        var rows = singleRow ? _rows.Slice(offset, count) : default;
        int columns = ResolvedColumns;
        int lastRow = _usableRows - 1;

        if (Drive == FlipbookDrive.Lifetime)
        {
            var progression = Simulation.NormalizedProgressions.Slice(offset, count);
            for (int i = 0; i < count; i++)
            {
                float frame = Resolve(progression[i] * _cycleFrames, starts[i], total, totalF);
                frames[i] = singleRow ? System.Math.Min(rows[i], lastRow) * columns + frame : frame;
            }
            return;
        }

        var lifetimes = Simulation.CurrentLifetimes.Slice(offset, count);
        var starting = Simulation.StartingLifetimes.Slice(offset, count);
        float rate = MathF.Max(FramesPerSecond, 0f);
        for (int i = 0; i < count; i++)
        {
            float frame = Resolve((starting[i] - lifetimes[i]) * rate, starts[i], total, totalF);
            frames[i] = singleRow ? System.Math.Min(rows[i], lastRow) * columns + frame : frame;
        }
    }

    private float Resolve(float raw, int start, int total, float totalF)
    {
        if (raw < 0f)
            raw = 0f;

        float frame;
        switch (LoopMode)
        {
            case FlipbookLoopMode.Once:
                // stop exactly on the last frame, fraction is 0 there so the blend target wrapped to frame 0 adds
                // nothing
                // past it the sheet start flashes, ffs
                frame = MathF.Min(raw, totalF - 1f);
                break;
            case FlipbookLoopMode.PingPong:
                if (total <= 1)
                {
                    frame = 0f;
                    break;
                }
                float period = (total - 1) * 2f;
                float wrapped = raw - MathF.Floor(raw / period) * period;
                frame = wrapped <= total - 1 ? wrapped : period - wrapped;
                break;
            default:
                frame = raw - MathF.Floor(raw / totalF) * totalF;
                break;
        }

        if (start != 0)
        {
            frame += start;
            frame -= MathF.Floor(frame / totalF) * totalF;
        }

        // float error can land right on the count after that subtraction, bloody floats. clamp so consumers never see
        // an out of range frame
        if (frame >= totalF)
            frame = 0f;
        return frame < 0f ? 0f : frame;
    }

    public override void ParticlesRemoved(ReadOnlySpan<ParticleMove> moves, int newCount)
    {
        _frames.ApplyCompaction(moves, newCount);
        _startFrames.ApplyCompaction(moves, newCount);
        _rows.ApplyCompaction(moves, newCount);
    }

    public override void TrimParticles(int newCount)
    {
        _frames.TrimParticles(newCount);
        _startFrames.TrimParticles(newCount);
        _rows.TrimParticles(newCount);
    }
}

public sealed class FlipbookStartFrameInitializer : ParticleValueInitializer<int>
{
    public int MinFrame;
    public int MaxFrame = 1;

    private ParticleFlipbookModule? _flipbook;

    protected override Span<int> Buffer => _flipbook != null ? _flipbook.StartFrames : default;

    public override void ModulesUpdated()
    {
        base.ModulesUpdated();
        _flipbook = Simulation.TryGetModule<ParticleFlipbookModule>();
    }

    protected override void InitializeValues(Span<int> data)
    {
        var random = Simulation.Random;
        int min = MinFrame;
        int max = System.Math.Max(min, MaxFrame);
        for (int i = 0; i < data.Length; i++)
            data[i] = min == max ? min : random.Range(min, max + 1);
    }
}
