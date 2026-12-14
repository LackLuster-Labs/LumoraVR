// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using Lumora.Core.Math;
using Lumora.Simulation.Particles;

namespace Lumora.Godot.Hooks.Particles;

// one frame of strands laid ring after ring, built inline or in chunks across the scheduler. every strands place is
// known before any is built so chunks never share an index and need no lock. the inputs only have to hold still till
// Build returns, which they do since the simulation steps on this thread before the hook pulls -xlinka
public sealed class StrandBatch<TSink> where TSink : struct, IStrandVertexSink
{
    private const int StrandsPerChunk = 16;
    private const int MaxChunks = 64;

    // below this a frame is cheaper built inline than handed out
    public const int ParallelRings = 3072;

    private int[] _first = System.Array.Empty<int>();
    private int[] _rings = System.Array.Empty<int>();
    private StrandGeometryBuilder[] _builders = System.Array.Empty<StrandGeometryBuilder>();
    private StrandBounds[] _chunkBounds = System.Array.Empty<StrandBounds>();
    private readonly Action<int> _chunkJob;

    private float3[] _positions = System.Array.Empty<float3>();
    private colorHDR[] _colors = System.Array.Empty<colorHDR>();
    private float[] _widths = System.Array.Empty<float>();
    private StrandRange[] _strands = System.Array.Empty<StrandRange>();
    private int _pointCount;
    private int _strandCount;
    private int _lastDrawn;
    private int _chunkCount;
    private StrandGeometryParams _parameters;
    private float3 _view;
    private TSink _sink;
    private float3 _lastVertex;

    public StrandBatch()
    {
        _chunkJob = RunChunk;
    }

    // rings the frame uses, seams included. 0 when nothing draws
    public int UsedRings { get; private set; }

    public int DrawnStrands { get; private set; }

    // last strands last plus vertex, everything past UsedRings folds onto it
    public float3 LastVertex => _lastVertex;

    public StrandBounds Bounds { get; private set; }

    public int Layout(StrandRange[] strands, int strandCount, int pointCount, int smoothing)
    {
        int count = System.Math.Clamp(strandCount, 0, strands.Length);
        if (_first.Length < count)
        {
            int size = System.Math.Max(count, _first.Length * 2);
            _first = new int[size];
            _rings = new int[size];
        }

        int steps = StrandGeometryBuilder.Steps(smoothing);
        int used = 0;
        int drawn = 0;
        _lastDrawn = -1;
        for (int s = 0; s < count; s++)
        {
            int rings = StrandGeometryBuilder.RingsOf(in strands[s], steps, pointCount);
            _rings[s] = rings;
            if (rings == 0)
            {
                _first[s] = -1;
                continue;
            }
            _first[s] = used;
            used += rings + 1;
            drawn++;
            _lastDrawn = s;
        }

        _strands = strands;
        _strandCount = count;
        _pointCount = pointCount;
        UsedRings = used;
        DrawnStrands = drawn;
        return used;
    }

    // after Layout, with the same strands. scheduler null builds inline
    public void Build(float3[] positions, colorHDR[] colors, float[] widths, in StrandGeometryParams parameters, in float3 view,
        ref TSink sink, IParticleJobScheduler? scheduler)
    {
        Bounds = StrandBounds.Empty;
        if (UsedRings == 0)
            return;

        _positions = positions;
        _colors = colors;
        _widths = widths;
        _parameters = parameters;
        _view = view;
        _sink = sink;

        int chunks = 1;
        if (scheduler != null && UsedRings >= ParallelRings && _strandCount > StrandsPerChunk)
            chunks = System.Math.Min(MaxChunks, (_strandCount + StrandsPerChunk - 1) / StrandsPerChunk);
        _chunkCount = chunks;
        EnsureChunks(chunks);

        try
        {
            if (chunks == 1)
                RunChunk(0);
            else
                scheduler!.Schedule(_chunkJob, chunks);
        }
        finally
        {
            _positions = System.Array.Empty<float3>();
            _colors = System.Array.Empty<colorHDR>();
            _widths = System.Array.Empty<float>();
            _sink = default;
        }

        var bounds = StrandBounds.Empty;
        for (int c = 0; c < chunks; c++)
            bounds.Add(in _chunkBounds[c]);
        Bounds = bounds;
    }

    // rings the last frame wrote past this ones end fold onto LastVertex, joined to it they draw nothing and past
    // them everything is folded already. returns the rings the upload has to cover
    public int FoldTail(ref TSink sink, int previousRings)
    {
        int end = System.Math.Max(previousRings, UsedRings);
        var last = _lastVertex;
        for (int v = UsedRings * 2; v < end * 2; v++)
            sink.Collapse(v, last);
        return end;
    }

    private void RunChunk(int chunk)
    {
        int per = (_strandCount + _chunkCount - 1) / _chunkCount;
        int start = chunk * per;
        int end = System.Math.Min(_strandCount, start + per);

        var builder = _builders[chunk];
        var positions = new ReadOnlySpan<float3>(_positions, 0, System.Math.Min(_pointCount, _positions.Length));
        var colors = new ReadOnlySpan<colorHDR>(_colors, 0, System.Math.Min(_pointCount, _colors.Length));
        var widths = new ReadOnlySpan<float>(_widths, 0, System.Math.Min(_pointCount, _widths.Length));
        var sink = _sink;
        var bounds = StrandBounds.Empty;

        for (int s = start; s < end; s++)
        {
            int first = _first[s];
            if (first < 0)
                continue;
            bool isLast = s == _lastDrawn;
            var last = builder.BuildStrand(positions, colors, widths, in _strands[s], in _parameters, in _view,
                first, _rings[s], first > 0, isLast, ref sink, ref bounds);
            if (isLast)
                _lastVertex = last;
        }

        _chunkBounds[chunk] = bounds;
    }

    private void EnsureChunks(int chunks)
    {
        if (_builders.Length < chunks)
        {
            int old = _builders.Length;
            System.Array.Resize(ref _builders, chunks);
            for (int i = old; i < chunks; i++)
                _builders[i] = new StrandGeometryBuilder();
            System.Array.Resize(ref _chunkBounds, chunks);
        }
    }
}
