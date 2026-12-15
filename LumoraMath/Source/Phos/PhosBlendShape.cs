// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using Lumora.Core.Math;

namespace Lumora.Core.Phos;

public class PhosBlendShape
{
    public string Name { get; set; } = "";

    public PhosBlendShapeFrame[] Frames { get; set; } = Array.Empty<PhosBlendShapeFrame>();

    public PhosBlendShape(string name, int frameCount = 1)
    {
        Name = name;
        // PhosBlendShapeFrame is a CLASS so `new PhosBlendShapeFrame[frameCount]` leaves every slot NULL
        // PhosMesh.GetBlendShape and PhosVertex write into Frames[i] with no null check, so instantiate each here or
        // enjoy your NRE -xlinka
        Frames = new PhosBlendShapeFrame[frameCount];
        for (int i = 0; i < frameCount; i++)
            Frames[i] = new PhosBlendShapeFrame();
    }
}

// Loaded frames store sparse deltas. Reading or writing whole channel arrays makes them dense; use the access methods for loaded meshes. - xlinka
public class PhosBlendShapeFrame
{
    private float3[] _positions = Array.Empty<float3>();
    private float3[] _normals = Array.Empty<float3>();
    private float3[] _tangents = Array.Empty<float3>();

    // while sparse, vertices with any delta ascending, each channels deltas in that order, plus the full lengths
    private int[]? _touched;
    private float3[]? _touchedPositions;
    private float3[]? _touchedNormals;
    private float3[]? _touchedTangents;
    private int _positionCount;
    private int _normalCount;
    private int _tangentCount;

    private bool _hasNormals;
    private bool _hasTangents;

    public float3[] positions
    {
        get
        {
            Expand();
            return _positions;
        }
        set
        {
            Expand();
            _positions = value;
        }
    }

    public float3[] normals
    {
        get
        {
            Expand();
            return _normals;
        }
        set
        {
            Expand();
            _normals = value;
        }
    }

    public float3[] tangents
    {
        get
        {
            Expand();
            return _tangents;
        }
        set
        {
            Expand();
            _tangents = value;
        }
    }

    public bool IsSparse => _touched != null;

    public int PositionCount => _touched != null ? _positionCount : _positions.Length;

    public int NormalCount => _touched != null ? _normalCount : _normals.Length;

    public int TangentCount => _touched != null ? _tangentCount : _tangents.Length;

    // writers assign arrays directly so a populated array proves the channel, the flag carries a prior declaration
    public bool HasNormals
    {
        get => _hasNormals || NormalCount > 0;
        set
        {
            _hasNormals = value;
            if (!value)
                normals = Array.Empty<float3>();
        }
    }

    public bool HasTangents
    {
        get => _hasTangents || TangentCount > 0;
        set
        {
            _hasTangents = value;
            if (!value)
                tangents = Array.Empty<float3>();
        }
    }

    public void Allocate(int vertexCount, bool withNormals, bool withTangents)
    {
        if (vertexCount < 0)
            vertexCount = 0;

        _touched = null;
        _positions = vertexCount > 0 ? new float3[vertexCount] : Array.Empty<float3>();
        _hasNormals = withNormals;
        _hasTangents = withTangents;
        _normals = withNormals && vertexCount > 0 ? new float3[vertexCount] : Array.Empty<float3>();
        _tangents = withTangents && vertexCount > 0 ? new float3[vertexCount] : Array.Empty<float3>();
    }

    public void EnsurePositions(int vertexCount)
    {
        Expand();
        if (_positions.Length < vertexCount)
            Array.Resize(ref _positions, vertexCount);
    }

    public void EnsureNormals(int vertexCount)
    {
        Expand();
        _hasNormals = true;
        if (_normals.Length < vertexCount)
            Array.Resize(ref _normals, vertexCount);
    }

    public void EnsureTangents(int vertexCount)
    {
        Expand();
        _hasTangents = true;
        if (_tangents.Length < vertexCount)
            Array.Resize(ref _tangents, vertexCount);
    }

    public void SetNormalDelta(int index, float3 delta)
    {
        // a frame reached through the mesh might be unsized since lookup doesnt pre-allocate, grow to fit, dont throw
        if (normals.Length <= index)
            EnsureNormals(System.Math.Max(positions.Length, index + 1));
        normals[index] = delta;
    }

    public void SetTangentDelta(int index, float3 delta)
    {
        if (tangents.Length <= index)
            EnsureTangents(System.Math.Max(positions.Length, index + 1));
        tangents[index] = delta;
    }

    // what Allocate, writing these deltas and Compact leave behind without the whole arrays in between, which are 270
    // MB of fucking garbage per load for one avatars face. false with nothing changed unless the vertices strictly
    // ascend like a sparse file writes them -xlinka
    public bool SetFromSparse(int vertexCount, int[] indices, float3[] positions, float3[]? normals, float3[]? tangents)
    {
        if (vertexCount <= 0 || indices.Length > vertexCount || positions.Length < indices.Length
            || (normals != null && normals.Length < indices.Length) || (tangents != null && tangents.Length < indices.Length))
            return false;
        int count = 0;
        for (int i = 0; i < indices.Length; i++)
        {
            if (indices[i] < 0 || indices[i] >= vertexCount || (i > 0 && indices[i] <= indices[i - 1]))
                return false;
            if (Moves(positions, i) || (normals != null && Moves(normals, i)) || (tangents != null && Moves(tangents, i)))
                count++;
        }

        int channels = 1 + (normals != null ? 1 : 0) + (tangents != null ? 1 : 0);
        _hasNormals = normals != null;
        _hasTangents = tangents != null;
        if (count * (4L + 12L * channels) >= 12L * vertexCount * channels)
        {
            _touched = null;
            _positions = new float3[vertexCount];
            _normals = normals != null ? new float3[vertexCount] : Array.Empty<float3>();
            _tangents = tangents != null ? new float3[vertexCount] : Array.Empty<float3>();
            for (int i = 0; i < indices.Length; i++)
            {
                _positions[indices[i]] = positions[i];
                if (normals != null)
                    _normals[indices[i]] = normals[i];
                if (tangents != null)
                    _tangents[indices[i]] = tangents[i];
            }
            return true;
        }

        var touched = new int[count];
        var p = new float3[count];
        var n = normals != null ? new float3[count] : null;
        var t = tangents != null ? new float3[count] : null;
        int at = 0;
        for (int i = 0; i < indices.Length; i++)
        {
            if (!Moves(positions, i) && !(normals != null && Moves(normals, i)) && !(tangents != null && Moves(tangents, i)))
                continue;
            touched[at] = indices[i];
            p[at] = positions[i];
            if (n != null)
                n[at] = normals![i];
            if (t != null)
                t[at] = tangents![i];
            at++;
        }
        _touchedPositions = p;
        _touchedNormals = n;
        _touchedTangents = t;
        _positionCount = vertexCount;
        _normalCount = normals != null ? vertexCount : 0;
        _tangentCount = tangents != null ? vertexCount : 0;
        _positions = Array.Empty<float3>();
        _normals = Array.Empty<float3>();
        _tangents = Array.Empty<float3>();
        _touched = touched;
        return true;
    }

    // no-op when sparse wouldn't be smaller
    public void Compact()
    {
        if (_touched != null)
            return;
        int length = System.Math.Max(_positions.Length, System.Math.Max(_normals.Length, _tangents.Length));
        if (length == 0)
            return;

        int count = 0;
        for (int v = 0; v < length; v++)
        {
            if (Moves(_positions, v) || Moves(_normals, v) || Moves(_tangents, v))
                count++;
        }
        int channels = (_positions.Length > 0 ? 1 : 0) + (_normals.Length > 0 ? 1 : 0) + (_tangents.Length > 0 ? 1 : 0);
        long dense = 12L * ((long)_positions.Length + _normals.Length + _tangents.Length);
        if (count * (4L + 12L * channels) >= dense)
            return;

        var touched = new int[count];
        var p = _positions.Length > 0 ? new float3[count] : null;
        var n = _normals.Length > 0 ? new float3[count] : null;
        var t = _tangents.Length > 0 ? new float3[count] : null;
        int at = 0;
        for (int v = 0; v < length; v++)
        {
            if (!Moves(_positions, v) && !Moves(_normals, v) && !Moves(_tangents, v))
                continue;
            touched[at] = v;
            if (p != null && v < _positions.Length)
                p[at] = _positions[v];
            if (n != null && v < _normals.Length)
                n[at] = _normals[v];
            if (t != null && v < _tangents.Length)
                t[at] = _tangents[v];
            at++;
        }

        _touchedPositions = p;
        _touchedNormals = n;
        _touchedTangents = t;
        _positionCount = _positions.Length;
        _normalCount = _normals.Length;
        _tangentCount = _tangents.Length;
        _touched = touched;
        _positions = Array.Empty<float3>();
        _normals = Array.Empty<float3>();
        _tangents = Array.Empty<float3>();
    }

    private static bool Moves(float3[] deltas, int vertex)
    {
        if (vertex >= deltas.Length)
            return false;
        ref readonly var d = ref deltas[vertex];
        return d.x != 0f || d.y != 0f || d.z != 0f;
    }

    private void Expand()
    {
        if (_touched == null)
            return;
        lock (this)
        {
            var touched = _touched;
            if (touched == null)
                return;
            _positions = Whole(_touchedPositions, touched, _positionCount);
            _normals = Whole(_touchedNormals, touched, _normalCount);
            _tangents = Whole(_touchedTangents, touched, _tangentCount);
            _touched = null;
        }
    }

    private static float3[] Whole(float3[]? sparse, int[] touched, int length)
    {
        if (sparse == null || length == 0)
            return Array.Empty<float3>();
        var whole = new float3[length];
        for (int i = 0; i < touched.Length; i++)
        {
            if (touched[i] < length)
                whole[touched[i]] = sparse[i];
        }
        return whole;
    }

    public void CopyPositionsTo(float3[] into)
    {
        Array.Clear(into);
        AddPositionsTo(into, 1f);
    }

    public void AddPositionsTo(float3[] into, float weight) => Add(into, _touchedPositions, _positions, weight);

    public void AddNormalsTo(float3[] into, float weight) => Add(into, _touchedNormals, _normals, weight);

    public void AddTangentsTo(float3[] into, float weight) => Add(into, _touchedTangents, _tangents, weight);

    private void Add(float3[] into, float3[]? sparse, float3[] dense, float weight)
    {
        var touched = _touched;
        if (touched != null)
        {
            if (sparse == null)
                return;
            for (int i = 0; i < touched.Length && i < sparse.Length; i++)
            {
                int v = touched[i];
                if (v < into.Length)
                    into[v] += sparse[i] * weight;
            }
            return;
        }
        int count = System.Math.Min(into.Length, dense.Length);
        for (int v = 0; v < count; v++)
            into[v] += dense[v] * weight;
    }

    public void AddTangentsTo(float4[] into, float weight)
    {
        var touched = _touched;
        var sparse = _touchedTangents;
        if (touched != null)
        {
            if (sparse == null)
                return;
            for (int i = 0; i < touched.Length && i < sparse.Length; i++)
            {
                int v = touched[i];
                if (v < into.Length)
                {
                    var d = sparse[i] * weight;
                    into[v] += new float4(d.x, d.y, d.z, 0f);
                }
            }
            return;
        }
        int count = System.Math.Min(into.Length, _tangents.Length);
        for (int v = 0; v < count; v++)
        {
            var d = _tangents[v] * weight;
            into[v] += new float4(d.x, d.y, d.z, 0f);
        }
    }

    public float3 PositionAt(int vertex) => At(vertex, _touchedPositions, _positions);

    public float3 NormalAt(int vertex) => At(vertex, _touchedNormals, _normals);

    private float3 At(int vertex, float3[]? sparse, float3[] dense)
    {
        var touched = _touched;
        if (touched != null)
        {
            if (sparse == null)
                return default;
            int found = Array.BinarySearch(touched, vertex);
            return found >= 0 && found < sparse.Length ? sparse[found] : default;
        }
        return vertex >= 0 && vertex < dense.Length ? dense[vertex] : default;
    }
}
