// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using Lumora.Core.Math;

namespace Lumora.Core.Phos;

public class PhosMesh
{
    internal float3[] positions = Array.Empty<float3>();
    internal float3[] normals = Array.Empty<float3>();
    internal float4[] tangents = Array.Empty<float4>();
    internal color[] colors = Array.Empty<color>();
    internal PhosUVArray[] uvChannels = new PhosUVArray[4];
    internal PhosBoneBinding[] boneBindings = Array.Empty<PhosBoneBinding>();
    internal List<PhosBone> bones = new List<PhosBone>();
    // nothing writes a mesh's flags till it has them, so one empty set stands in for every mesh without
    private static readonly BitArray NoFlags = new(0);
    internal BitArray flags = NoFlags;

    internal int[] vertexIDs = Array.Empty<int>();
    private int _currentVertexID = 0;

    private float3[] _sparePositions = Array.Empty<float3>();
    private float3[] _spareNormals = Array.Empty<float3>();
    private float4[] _spareTangents = Array.Empty<float4>();
    private color[] _spareColors = Array.Empty<color>();
    private PhosBoneBinding[] _spareBoneBindings = Array.Empty<PhosBoneBinding>();
    private readonly float2[][] _spareUVs = { Array.Empty<float2>(), Array.Empty<float2>(), Array.Empty<float2>(), Array.Empty<float2>() };
    private readonly List<int[]> _spareIndices = new List<int[]>();
    private const int SpareIndexArrays = 4;

    // channel capacity, grown geometrically. kept apart from positions.Length so a channel that took back a big spare
    // doesn't drag the others up to its size
    private int _capacity;

    // bumped by every Clear. a cleared mesh can hand back the same array with other contents, so caches keyed on
    // array identity must key on this too
    public int ClearCount { get; private set; }

    public int VertexCount { get; private set; }

    // changes on every vertex removal
    internal int VerticesVersion { get; private set; } = -1;

    // needed for vertex and triangle removal
    public bool TrackRemovals { get; set; }

    public bool HasNormals { get; set; }

    public bool HasTangents { get; set; }

    public bool HasColors { get; set; }

    public bool HasBoneBindings { get; set; }

    public bool HasFlags { get; set; }

    // 0..4
    public int UVChannelCount { get; private set; }

    public bool HasUV0s
    {
        get => uvChannels[0].HasData;
        set => SetHasUV(0, value);
    }

    public bool HasUV1s
    {
        get => uvChannels[1].HasData;
        set => SetHasUV(1, value);
    }

    // live backing arrays, no copies. they run past VertexCount, only read up to it
    public float3[] RawPositions => positions;

    public float3[] RawNormals => normals;

    public float4[] RawTangents => tangents;

    public color[] RawColors => colors;

    public float2[] RawUV0s => uvChannels[0].uv2D ?? Array.Empty<float2>();

    public float2[] RawUV1s => uvChannels[1].uv2D ?? Array.Empty<float2>();

    public float2[] RawUV2s => uvChannels[2].uv2D ?? Array.Empty<float2>();

    public float2[] RawUV3s => uvChannels[3].uv2D ?? Array.Empty<float2>();

    public PhosBoneBinding[] RawBoneBindings => boneBindings;

    public List<PhosSubmesh> Submeshes { get; } = new List<PhosSubmesh>();

    public List<PhosBlendShape> BlendShapes { get; } = new List<PhosBlendShape>();

    public PhosMesh()
    {
    }

    public void IncreaseVertexCount(int count)
    {
        int oldCount = VertexCount;
        VertexCount += count;

        // emitters call this once per quad so grow geometrically. VertexCount stays exact, read up to it, never
        // array.Length -xlinka
        if (_capacity < VertexCount)
        {
            _capacity = System.Math.Max(VertexCount, System.Math.Max(_capacity * 2, 64));
        }
        int capacity = _capacity;

        EnsureArray(true, ref positions, capacity, float3.Zero, ref _sparePositions);
        EnsureArray(HasNormals, ref normals, capacity, float3.Zero, ref _spareNormals);
        EnsureArray(HasTangents, ref tangents, capacity, float4.Zero, ref _spareTangents);
        EnsureArray(HasColors, ref colors, capacity, color.White, ref _spareColors);
        EnsureArray(HasBoneBindings, ref boneBindings, capacity, new PhosBoneBinding(), ref _spareBoneBindings);

        for (int i = 0; i < UVChannelCount; i++)
        {
            if (uvChannels[i].uv2D != null)
                EnsureArray(true, ref uvChannels[i].uv2D!, capacity, float2.Zero, ref _spareUVs[i]);
        }

        if (HasFlags)
        {
            var newFlags = new BitArray(VertexCount);
            for (int i = 0; i < oldCount; i++)
                newFlags[i] = flags[i];
            flags = newFlags;
        }

        if (TrackRemovals)
        {
            EnsureArray(true, ref vertexIDs, VertexCount, 0);
            for (int i = oldCount; i < VertexCount; i++)
                vertexIDs[i] = _currentVertexID++;
        }
    }

    public PhosVertex GetVertex(int index)
    {
        if (index < 0 || index >= VertexCount)
            throw new ArgumentOutOfRangeException(nameof(index));

        return new PhosVertex(index, this);
    }

    public void RemoveVertices(int index, int count, bool updateSubmeshes = true)
    {
        if (count == 0) return;
        if (index < 0 || index >= VertexCount)
            throw new ArgumentOutOfRangeException(nameof(index));
        if (index + count > VertexCount)
            throw new ArgumentOutOfRangeException(nameof(count));

        if (updateSubmeshes)
        {
            foreach (var submesh in Submeshes)
                submesh.VerticesRemoved(index, count);
        }

        RemoveElements(positions, index, count, VertexCount, false, float3.Zero);
        RemoveElements(normals, index, count, VertexCount, false, float3.Zero);
        RemoveElements(tangents, index, count, VertexCount, false, float4.Zero);
        RemoveElements(colors, index, count, VertexCount, false, color.White);
        RemoveElements(boneBindings, index, count, VertexCount, false, new PhosBoneBinding());
        RemoveElements(vertexIDs, index, count, VertexCount, true, int.MaxValue);

        for (int i = 0; i < UVChannelCount; i++)
        {
            if (uvChannels[i].uv2D != null)
                RemoveElements(uvChannels[i].uv2D!, index, count, VertexCount, false, float2.Zero);
        }

        VertexCount -= count;
        VerticesVersion--;
    }

    public void RemoveVertices(Collections.PhosVertexCollection vertices)
    {
        if (vertices.Count == 0) return;

        // back to front so the remaining indices stay valid
        var sorted = vertices.OrderByDescending(v => v.Index).ToList();

        foreach (var vertex in sorted)
        {
            RemoveVertices(vertex.Index, 1, true);
        }
    }

    public void RemoveTriangles(Collections.PhosTriangleCollection triangles)
    {
        if (triangles.Count == 0) return;

        var bySubmesh = triangles.GroupBy(t => t.Submesh);

        foreach (var group in bySubmesh)
        {
            group.Key.Remove(new Collections.PhosTriangleCollection(group.ToList()));
        }
    }

    public void RemovePoints(Collections.PhosPointCollection points)
    {
        if (points.Count == 0) return;

        var bySubmesh = points.GroupBy(p => p.Submesh);

        foreach (var group in bySubmesh)
        {
            group.Key.Remove(new Collections.PhosPointCollection(group.ToList()));
        }
    }

    public void Clear()
    {
        ClearCount++;
        VertexCount = 0;
        _capacity = 0;
        Keep(ref _sparePositions, ref positions);
        Keep(ref _spareNormals, ref normals);
        Keep(ref _spareTangents, ref tangents);
        Keep(ref _spareColors, ref colors);
        Keep(ref _spareBoneBindings, ref boneBindings);
        // a fresh empty set on every clear was a young object hung on an old mesh, each one scanned by every young
        // collection after. a pack clears thousands of card meshes -xlinka
        flags = NoFlags;
        vertexIDs = Array.Empty<int>();

        // reset the Has* flags so the arrays get recreated
        HasNormals = false;
        HasTangents = false;
        HasColors = false;
        HasBoneBindings = false;
        HasFlags = false;
        UVChannelCount = 0;

        for (int i = 0; i < 4; i++)
        {
            if (uvChannels[i].uv2D is { } uv)
                Keep(ref _spareUVs[i], ref uv);
            uvChannels[i] = new PhosUVArray();
        }

        foreach (var submesh in Submeshes)
            KeepIndices(submesh.Release());
        Submeshes.Clear();
        BlendShapes.Clear();
        _blendShapeByName.Clear();
        _mappedBlendShapeCount = 0;
        bones.Clear();
    }

    public void SetHasUV(int channel, bool state)
    {
        if (channel < 0 || channel >= 4)
            throw new ArgumentOutOfRangeException(nameof(channel));

        if (state)
        {
            if (uvChannels[channel].uv2D == null)
            {
                uvChannels[channel].uv2D = Fresh(ref _spareUVs[channel], VertexCount, float2.Zero);
            }
            UVChannelCount = System.Math.Max(UVChannelCount, channel + 1);
        }
    }

    internal void CheckUV(int channel)
    {
        if (channel < 0 || channel >= 4)
            throw new ArgumentOutOfRangeException(nameof(channel));

        if (uvChannels[channel].uv2D == null)
            SetHasUV(channel, true);
    }

    // creates the channel when missing
    internal float2[] GetRawUVs(int channel)
    {
        CheckUV(channel);
        return uvChannels[channel].uv2D!;
    }

    public void SetUV(int channel, int vertexIndex, float2 uv)
    {
        CheckUV(channel);
        if (vertexIndex >= 0 && vertexIndex < VertexCount)
        {
            uvChannels[channel].uv2D![vertexIndex] = uv;
        }
    }

    // never creates the channel
    internal PhosUVArray TryGetRawUV_Array(int channel)
    {
        if (channel < 0 || channel >= 4)
            return new PhosUVArray();
        return uvChannels[channel];
    }

    internal void CheckNormals()
    {
        if (!HasNormals)
        {
            HasNormals = true;
            normals = Fresh(ref _spareNormals, VertexCount, float3.Zero);
        }
    }

    internal void CheckTangents()
    {
        if (!HasTangents)
        {
            HasTangents = true;
            tangents = Fresh(ref _spareTangents, VertexCount, float4.Zero);
        }
    }

    internal void CheckColors()
    {
        if (!HasColors)
        {
            HasColors = true;
            colors = Fresh(ref _spareColors, VertexCount, color.White);
        }
    }

    internal void CheckBoneBindings()
    {
        if (!HasBoneBindings)
        {
            HasBoneBindings = true;
            boneBindings = Fresh(ref _spareBoneBindings, VertexCount, new PhosBoneBinding());
        }
    }

    internal void CheckFlags()
    {
        if (!HasFlags)
        {
            HasFlags = true;
            flags = new BitArray(VertexCount);
        }
    }

    public int IndexOfSubmesh(PhosSubmesh submesh)
    {
        return Submeshes.IndexOf(submesh);
    }

    public int BoneCount => bones.Count;

    public PhosBone GetBone(int index) => bones[index];

    public int IndexOfBone(PhosBone bone) => bones.IndexOf(bone);

    public string GetBoneName(int index) => bones[index].Name;

    public float4x4 GetBoneBindPose(int index) => bones[index].BindPose;

    // BindPose starts as identity
    public PhosBone AddBone(string name = "Bone")
    {
        var bone = new PhosBone(name);
        bones.Add(bone);
        return bone;
    }

    // public wrapper over CheckBoneBindings for the asset path, sized to VertexCount -xlinka
    public void EnsureBoneBindings() => CheckBoneBindings();

    // deltas below this in every channel component cant be seen, facial sources ship hundreds of the bloody things per mesh
    public const float BlendShapeDeltaEpsilon = 0.001f;

    // list ORDER is the contract, renderers and drivers address shapes by index so dont fuck with it. the map is only
    // a lookup cache
    // callers append to the list directly so a count mismatch rebuilds the map -xlinka
    private readonly Dictionary<string, PhosBlendShape> _blendShapeByName = new Dictionary<string, PhosBlendShape>(StringComparer.Ordinal);
    private int _mappedBlendShapeCount = -1;

    // call after a rename or in-place replacement, count stays the same so neither can be detected
    public void InvalidateBlendShapeMap() => _mappedBlendShapeCount = -1;

    private Dictionary<string, PhosBlendShape> BlendShapeMap()
    {
        if (_mappedBlendShapeCount != BlendShapes.Count)
        {
            _blendShapeByName.Clear();
            for (int i = 0; i < BlendShapes.Count; i++)
            {
                var key = BlendShapes[i].Name ?? string.Empty;
                if (!_blendShapeByName.ContainsKey(key))
                    _blendShapeByName[key] = BlendShapes[i];
            }
            _mappedBlendShapeCount = BlendShapes.Count;
        }
        return _blendShapeByName;
    }

    // lookup without creating, GetBlendShape creates on a miss
    public bool TryGetBlendShape(string name, out PhosBlendShape shape)
        => BlendShapeMap().TryGetValue(name ?? string.Empty, out shape!);

    // frames come back unsized, the producer assigns packed delta arrays whole
    // use PhosBlendShapeFrame.Allocate when filling per vertex
    public PhosBlendShape AddBlendShape(string name, int frameCount = 1)
    {
        var shape = new PhosBlendShape(name, frameCount);
        BlendShapes.Add(shape);

        if (_mappedBlendShapeCount >= 0)
        {
            var key = shape.Name ?? string.Empty;
            if (!_blendShapeByName.ContainsKey(key))
                _blendShapeByName[key] = shape;
            _mappedBlendShapeCount = BlendShapes.Count;
        }
        return shape;
    }

    // creates the shape on a miss
    public PhosBlendShape GetBlendShape(string name)
    {
        if (TryGetBlendShape(name, out var existing))
            return existing;
        return AddBlendShape(name, 1);
    }

    public void CompactBlendShapes()
    {
        foreach (var shape in BlendShapes)
        {
            foreach (var frame in shape.Frames)
                frame.Compact();
        }
    }

    // reported indices are original positions ascending, a caller remaps animation tracks
    // epsilon is the callers since only it has the models scale. noise in metres is real motion in centimetres
    public int StripEmptyBlendShapes(List<int>? removedIndices = null, float epsilon = BlendShapeDeltaEpsilon)
    {
        int reportStart = removedIndices?.Count ?? 0;
        int removed = 0;

        // back to front, each removal only shifts entries already checked
        for (int i = BlendShapes.Count - 1; i >= 0; i--)
        {
            if (!IsBlendShapeEmpty(BlendShapes[i], epsilon))
                continue;

            BlendShapes.RemoveAt(i);
            removedIndices?.Add(i);
            removed++;
        }

        if (removed > 0)
        {
            // duplicate names make per-entry map removal ambiguous, the map is only a cache anyway
            InvalidateBlendShapeMap();
            removedIndices?.Reverse(reportStart, removedIndices.Count - reportStart);
        }
        return removed;
    }

    private static bool IsBlendShapeEmpty(PhosBlendShape shape, float epsilon)
    {
        var frames = shape?.Frames;
        if (frames == null)
            return true;

        for (int f = 0; f < frames.Length; f++)
        {
            var frame = frames[f];
            if (frame == null)
                continue;
            // normals and tangents are unit vectors whatever the models units so take the stricter threshold, a large
            // models positional epsilon cant swallow shading motion
            float directional = System.Math.Min(epsilon, BlendShapeDeltaEpsilon);
            if (AnyDeltaAboveEpsilon(frame.positions, epsilon)
                || AnyDeltaAboveEpsilon(frame.normals, directional)
                || AnyDeltaAboveEpsilon(frame.tangents, directional))
                return false;
        }
        return true;
    }

    private static bool AnyDeltaAboveEpsilon(float3[] deltas, float epsilon)
    {
        if (deltas == null)
            return false;

        for (int i = 0; i < deltas.Length; i++)
        {
            var d = deltas[i];
            if (System.Math.Abs(d.x) >= epsilon
                || System.Math.Abs(d.y) >= epsilon
                || System.Math.Abs(d.z) >= epsilon)
                return true;
        }
        return false;
    }

    public int BlendShapeCount => BlendShapes.Count;

    public int BlendShapeIndex(string name) => BlendShapes.FindIndex(bs => bs.Name == name);

    public bool HasBlendShape(string name) => BlendShapeMap().ContainsKey(name ?? string.Empty);

    public BoundingBox CalculateBoundingBox()
    {
        var bounds = new BoundingBox();
        bounds.MakeEmpty();

        for (int i = 0; i < VertexCount; i++)
            bounds.Encapsulate(positions[i]);

        return bounds;
    }

    internal void EnsureArray<T>(bool condition, ref T[] array, int size, T defaultValue)
    {
        if (!condition) return;

        if (array == null || array.Length < size)
        {
            int oldLength = array?.Length ?? 0;
            Array.Resize(ref array, size);

            for (int i = oldLength; i < size; i++)
                array[i] = defaultValue;
        }
    }

    // grows, taking the channel's spare back when it's big enough. existing contents stay put, the rest is default,
    // same as a resize
    internal void EnsureArray<T>(bool condition, ref T[] array, int size, T defaultValue, ref T[] spare)
    {
        if (!condition || array.Length >= size)
            return;
        if (spare.Length >= size)
        {
            int kept = array.Length;
            var reused = spare;
            spare = Array.Empty<T>();
            if (kept > 0)
                Array.Copy(array, reused, kept);
            Array.Fill(reused, defaultValue, kept, reused.Length - kept);
            array = reused;
            return;
        }
        EnsureArray(true, ref array, size, defaultValue);
    }

    // a channel switched on with this many vertices already there, all default, from its spare when its big enough
    private static T[] Fresh<T>(ref T[] spare, int size, T value)
    {
        if (size == 0)
            return Array.Empty<T>();
        if (spare.Length >= size)
        {
            var reused = spare;
            spare = Array.Empty<T>();
            Array.Fill(reused, value);
            return reused;
        }
        var made = new T[size];
        if (!EqualityComparer<T>.Default.Equals(value, default!))
            Array.Fill(made, value);
        return made;
    }

    private static void Keep<T>(ref T[] spare, ref T[] live)
    {
        if (live.Length > spare.Length)
            spare = live;
        live = Array.Empty<T>();
    }

    private void KeepIndices(int[] indices)
    {
        if (indices.Length == 0)
            return;
        _spareIndices.Add(indices);
        if (_spareIndices.Count <= SpareIndexArrays)
            return;
        int smallest = 0;
        for (int i = 1; i < _spareIndices.Count; i++)
        {
            if (_spareIndices[i].Length < _spareIndices[smallest].Length)
                smallest = i;
        }
        _spareIndices.RemoveAt(smallest);
    }

    // submesh index room, from the smallest spare that fits if any. zeroed past what it held, like a new array
    internal void EnsureIndices(ref int[] indices, int size)
    {
        if (indices.Length >= size)
            return;
        int best = -1;
        for (int i = 0; i < _spareIndices.Count; i++)
        {
            if (_spareIndices[i].Length >= size && (best < 0 || _spareIndices[i].Length < _spareIndices[best].Length))
                best = i;
        }
        if (best < 0)
        {
            EnsureArray(true, ref indices, size, 0);
            return;
        }
        var reused = _spareIndices[best];
        _spareIndices.RemoveAt(best);
        int kept = indices.Length;
        if (kept > 0)
            Array.Copy(indices, reused, kept);
        Array.Clear(reused, kept, reused.Length - kept);
        indices = reused;
    }

    internal void RemoveElements<T>(T[] array, int index, int count, int totalCount, bool clear, T clearValue)
    {
        if (array == null || array.Length == 0) return;

        if (index + count < totalCount)
        {
            Array.Copy(array, index + count, array, index, totalCount - index - count);
        }

        if (clear)
        {
            for (int i = totalCount - count; i < totalCount; i++)
                array[i] = clearValue;
        }
    }

    internal void RemoveElements(int[] array, Action<int, int> callback)
    {
        var toRemove = new List<(int index, int count)>();

        // Group consecutive indices
        Array.Sort(array);
        int startIndex = array[0];
        int count = 1;

        for (int i = 1; i < array.Length; i++)
        {
            if (array[i] == array[i - 1] + 1)
            {
                count++;
            }
            else
            {
                toRemove.Add((startIndex, count));
                startIndex = array[i];
                count = 1;
            }
        }
        toRemove.Add((startIndex, count));

        for (int i = toRemove.Count - 1; i >= 0; i--)
        {
            callback(toRemove[i].index, toRemove[i].count);
        }
    }
}
