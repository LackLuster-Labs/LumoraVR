// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using Godot;
using Lumora.Core.Math;
using Lumora.Core.Phos;

namespace Lumora.Godot.Hooks;

internal sealed class SurfaceBlendShapes
{
    public readonly string[] Names;
    private readonly PhosBlendShapeFrame?[] _frames;
    private readonly float3[] _deltas;
    private readonly Vector3[]? _baseNormals;
    private readonly float[]? _baseTangents;
    private Vector3[]? _normals;
    private float[]? _tangents;

    public SurfaceBlendShapes(PhosMesh mesh, int[]? kept, Vector3[]? normals, float[]? tangents)
    {
        _baseNormals = normals;
        _baseTangents = tangents;
        _deltas = new float3[mesh.VertexCount];
        int count = kept?.Length ?? mesh.BlendShapeCount;
        Names = new string[count + (normals != null ? 1 : 0)];
        _frames = new PhosBlendShapeFrame?[Names.Length];
        for (int i = 0; i < count; i++)
        {
            var shape = mesh.BlendShapes[kept == null ? i : kept[i]];
            Names[i] = shape.Name;
            _frames[i] = shape.Frames.Length > 0 ? shape.Frames[0] : null;
        }
        if (normals != null)
            Names[count] = BlendShapeNormalKeeper.Name;
    }

    // the caller copies these before the next shape, null keeps the surface's base channel - xlinka
    public (Vector3[]? Normal, float[]? Tangent) Read(int shape, ReadOnlySpan<int> used, Vector3[] positions)
    {
        int count = used.IsEmpty ? _deltas.Length : used.Length;
        var frame = _frames[shape];
        if (frame == null)
        {
            Array.Clear(positions, 0, count);
            return default;
        }

        frame.CopyPositionsTo(_deltas);
        for (int k = 0; k < count; k++)
        {
            var d = _deltas[used.IsEmpty ? k : used[k]];
            positions[k] = new Vector3(d.x, d.y, d.z);
        }

        return (ReadNormals(frame, used, count), ReadTangents(frame, used, count));
    }

    private bool HasChanges(ReadOnlySpan<int> used)
    {
        if (used.IsEmpty)
            return _deltas.AsSpan().ContainsAnyExcept(float3.Zero);
        foreach (int i in used)
            if (_deltas[i] != float3.Zero)
                return true;
        return false;
    }

    private Vector3[]? ReadNormals(PhosBlendShapeFrame frame, ReadOnlySpan<int> used, int count)
    {
        if (_baseNormals == null || frame.NormalCount == 0)
            return null;
        Array.Clear(_deltas);
        frame.AddNormalsTo(_deltas, 1f);
        if (!HasChanges(used))
            return null;

        if (_normals?.Length != count)
            _normals = new Vector3[count];
        for (int k = 0; k < count; k++)
        {
            int i = used.IsEmpty ? k : used[k];
            _normals[k] = Direction(_baseNormals[i], _deltas[i]);
        }
        return _normals;
    }

    private float[]? ReadTangents(PhosBlendShapeFrame frame, ReadOnlySpan<int> used, int count)
    {
        if (_baseTangents == null || frame.TangentCount == 0)
            return null;
        Array.Clear(_deltas);
        frame.AddTangentsTo(_deltas, 1f);
        if (!HasChanges(used))
            return null;

        if (_tangents?.Length != count * 4)
            _tangents = new float[count * 4];
        for (int k = 0; k < count; k++)
        {
            int i = used.IsEmpty ? k : used[k];
            int at = i * 4;
            var t = Direction(new Vector3(_baseTangents[at], _baseTangents[at + 1], _baseTangents[at + 2]), _deltas[i]);
            _tangents[k * 4] = t.X;
            _tangents[k * 4 + 1] = t.Y;
            _tangents[k * 4 + 2] = t.Z;
            _tangents[k * 4 + 3] = _baseTangents[at + 3];
        }
        return _tangents;
    }

    internal static Vector3 Direction(Vector3 basis, float3 delta)
    {
        var target = basis + new Vector3(delta.x, delta.y, delta.z);
        float lengthSquared = target.LengthSquared();
        return lengthSquared > 1e-12f && float.IsFinite(lengthSquared) ? target : basis;
    }
}
