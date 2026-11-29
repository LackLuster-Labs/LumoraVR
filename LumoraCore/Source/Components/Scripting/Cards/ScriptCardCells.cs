// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using Lumora.Core.Math;

namespace Lumora.Core.Components.Scripting;

// Cell bounds are built from backing meshes in graph-frame space; ray/touch queries visit only intersecting cells.
internal sealed class ScriptCardCells
{
    // frame metres a cell spans
    private const float CellSize = 1.5f;

    private struct Cell
    {
        public float3 Min;
        public float3 Max;
        public int Start;
        public int Count;
    }

    private readonly List<Cell> _cells = new();
    private readonly List<ScriptGraphNode> _members = new();
    private readonly Dictionary<(int, int, int), int> _cellOf = new();
    private readonly List<int> _memberCell = new();
    private float3 _min, _max;

    public int Version { get; private set; } = -1;

    public bool IsEmpty => _cells.Count == 0;

    public void Build(IReadOnlyList<ScriptCardSlab> slabs, IReadOnlyList<ScriptGraphNode> nodes, int version)
    {
        Version = version;
        _cells.Clear();
        _members.Clear();
        _cellOf.Clear();
        _memberCell.Clear();
        _min = new float3(float.MaxValue, float.MaxValue, float.MaxValue);
        _max = new float3(float.MinValue, float.MinValue, float.MinValue);
        int count = System.Math.Min(slabs.Count, nodes.Count);
        for (int i = 0; i < count; i++)
        {
            var slab = slabs[i];
            float reach = slab.Size.Length * 0.5f + slab.CornerRadius;
            var low = slab.Center - new float3(reach, reach, reach);
            var high = slab.Center + new float3(reach, reach, reach);
            var key = Key(slab.Center);
            if (!_cellOf.TryGetValue(key, out int at))
            {
                _cellOf[key] = at = _cells.Count;
                _cells.Add(new Cell { Min = low, Max = high });
            }
            var cells = CollectionsMarshal.AsSpan(_cells);
            ref var cell = ref cells[at];
            cell.Min = Min(cell.Min, low);
            cell.Max = Max(cell.Max, high);
            cell.Count++;
            _min = Min(_min, low);
            _max = Max(_max, high);
            _memberCell.Add(at);
        }
        var spans = CollectionsMarshal.AsSpan(_cells);
        int start = 0;
        for (int c = 0; c < spans.Length; c++)
        {
            spans[c].Start = start;
            start += spans[c].Count;
            spans[c].Count = 0;
        }
        CollectionsMarshal.SetCount(_members, start);
        var members = CollectionsMarshal.AsSpan(_members);
        for (int i = 0; i < _memberCell.Count; i++)
        {
            ref var cell = ref spans[_memberCell[i]];
            members[cell.Start + cell.Count++] = nodes[i];
        }
        _cellOf.Clear();
        _memberCell.Clear();
    }

    // every node in a cell the ray from the origin out to the distance passes through, all in the frame's space, each
    // box grown by pad
    public void Gather(in float3 from, in float3 way, float distance, float pad, List<ScriptGraphNode> into)
    {
        if (_cells.Count == 0)
            return;
        var padding = new float3(pad, pad, pad);
        if (!Reaches(from, way, distance, _min - padding, _max + padding))
            return;
        var members = CollectionsMarshal.AsSpan(_members);
        foreach (var cell in _cells)
        {
            if (Reaches(from, way, distance, cell.Min - padding, cell.Max + padding))
                into.AddRange(members.Slice(cell.Start, cell.Count));
        }
    }

    private static (int, int, int) Key(in float3 at)
    {
        float x = MathF.Floor(at.x / CellSize), y = MathF.Floor(at.y / CellSize), z = MathF.Floor(at.z / CellSize);
        const float far = 1e9f;
        if (!(MathF.Abs(x) < far && MathF.Abs(y) < far && MathF.Abs(z) < far))
            return (int.MinValue, 0, 0);
        return ((int)x, (int)y, (int)z);
    }

    // a frame's vector keeps the world's distances along it
    private static bool Reaches(in float3 from, in float3 way, float distance, in float3 min, in float3 max)
    {
        float near = 0f;
        float far = distance;
        return Axis(from.x, way.x, min.x, max.x, ref near, ref far)
            && Axis(from.y, way.y, min.y, max.y, ref near, ref far)
            && Axis(from.z, way.z, min.z, max.z, ref near, ref far);
    }

    private static bool Axis(float from, float way, float min, float max, ref float near, ref float far)
    {
        if (MathF.Abs(way) < 1e-12f)
            return from >= min && from <= max;
        float inverse = 1f / way;
        float a = (min - from) * inverse;
        float b = (max - from) * inverse;
        if (a > b)
            (a, b) = (b, a);
        near = MathF.Max(near, a);
        far = MathF.Min(far, b);
        return near <= far;
    }

    private static float3 Min(in float3 a, in float3 b) => new(MathF.Min(a.x, b.x), MathF.Min(a.y, b.y), MathF.Min(a.z, b.z));

    private static float3 Max(in float3 a, in float3 b) => new(MathF.Max(a.x, b.x), MathF.Max(a.y, b.y), MathF.Max(a.z, b.z));
}
