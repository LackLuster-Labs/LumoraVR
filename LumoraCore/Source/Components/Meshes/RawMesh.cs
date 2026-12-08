// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System.Collections.Generic;
using Helio.UI;
using Lumora.Core.Localization;
using Lumora.Core.Math;
using Lumora.Core.Phos;

namespace Lumora.Core.Components.Meshes;

// attribute lists align with Vertices and short lists use defaults
// triangles wind clockwise and invalid indices or non-finite vertices are skipped - xlinka
[ComponentCategory("Assets/Meshes")]
public class RawMesh : ProceduralMesh
{
    // local space
    public readonly SyncFieldList<float3> Vertices;

    // past its end ComputeNormals works them out from the triangles, else they face -Z
    public readonly SyncFieldList<float3> Normals;

    // xyz along rising U0, w 1 or -1 for the side the bitangent goes. past its end ComputeTangents works them out
    public readonly SyncFieldList<float4> Tangents;

    // white past its end, an empty list leaves the mesh without colours at all
    public readonly SyncFieldList<color> Colors;

    public readonly SyncFieldList<float2> UV0;
    public readonly SyncFieldList<float2> UV1;
    public readonly SyncFieldList<float2> UV2;
    public readonly SyncFieldList<float2> UV3;

    public readonly SyncFieldList<int> Triangles;

    [OldName("AutoNormals")]
    public readonly Sync<bool> ComputeNormals;

    [OldName("AutoTangents")]
    public readonly Sync<bool> ComputeTangents;

    // every triangle gets corners of its own facing its face, Normals is ignored then
    public readonly Sync<bool> FlatShading;

    [OldName("DualSided")]
    public readonly Sync<bool> DoubleSided;

    // what the last build left out
    public int OutOfRangeTriangles { get; private set; }
    public int LeftoverIndices { get; private set; }
    public int BrokenVertices { get; private set; }
    public int BrokenTriangles { get; private set; }

    private static readonly float3 DefaultNormal = float3.Backward;
    private static readonly float4 DefaultTangent = new(1f, 0f, 0f, -1f);

    private float3[] _positions = System.Array.Empty<float3>();
    private float3[] _normals = System.Array.Empty<float3>();
    private float4[] _tangents = System.Array.Empty<float4>();
    private color[] _colors = System.Array.Empty<color>();
    private readonly float2[][] _uvs = { System.Array.Empty<float2>(), System.Array.Empty<float2>(), System.Array.Empty<float2>(), System.Array.Empty<float2>() };
    private int[] _indices = System.Array.Empty<int>();
    private readonly int[] _uvCounts = new int[4];
    private int _vertexCount;
    private int _normalCount;
    private int _tangentCount;
    private int _colorCount;
    private int _indexCount;
    private bool _autoNormals;
    private bool _autoTangents;
    private bool _flatShading;
    private bool _dualSided;

    private bool[] _finite = System.Array.Empty<bool>();
    private int[] _kept = System.Array.Empty<int>();
    private PhosTriangleSubmesh? _submesh;
    private int _builtVertices = -1;
    private int _builtChannels = -1;

    private Text? _note;

    public RawMesh()
    {
        Vertices = new SyncFieldList<float3>(this);
        Normals = new SyncFieldList<float3>(this);
        Tangents = new SyncFieldList<float4>(this);
        Colors = new SyncFieldList<color>(this);
        UV0 = new SyncFieldList<float2>(this);
        UV1 = new SyncFieldList<float2>(this);
        UV2 = new SyncFieldList<float2>(this);
        UV3 = new SyncFieldList<float2>(this);
        Triangles = new SyncFieldList<int>(this);
        ComputeNormals = new Sync<bool>(this, true);
        ComputeTangents = new Sync<bool>(this, true);
        FlatShading = new Sync<bool>(this, false);
        DoubleSided = new Sync<bool>(this, false);
    }

    public override void OnAwake()
    {
        base.OnAwake();
        // each watch lives on through the list events it hangs off
        new MeshListWatch<float3>(Vertices, MeshChanged);
        new MeshListWatch<float3>(Normals, MeshChanged);
        new MeshListWatch<float4>(Tangents, MeshChanged);
        new MeshListWatch<color>(Colors, MeshChanged);
        new MeshListWatch<float2>(UV0, MeshChanged);
        new MeshListWatch<float2>(UV1, MeshChanged);
        new MeshListWatch<float2>(UV2, MeshChanged);
        new MeshListWatch<float2>(UV3, MeshChanged);
        new MeshListWatch<int>(Triangles, MeshChanged);
        SubscribeToChanges(ComputeNormals);
        SubscribeToChanges(ComputeTangents);
        SubscribeToChanges(FlatShading);
        SubscribeToChanges(DoubleSided);
        Regenerated += _ => RefreshNote();
    }

    protected override bool BuildsOffThread => true;

    protected override void PrepareAssetUpdateData()
    {
        _vertexCount = MeshListWatch<float3>.Copy(Vertices, ref _positions);
        _normalCount = MeshListWatch<float3>.Copy(Normals, ref _normals);
        _tangentCount = MeshListWatch<float4>.Copy(Tangents, ref _tangents);
        _colorCount = MeshListWatch<color>.Copy(Colors, ref _colors);
        _uvCounts[0] = MeshListWatch<float2>.Copy(UV0, ref _uvs[0]);
        _uvCounts[1] = MeshListWatch<float2>.Copy(UV1, ref _uvs[1]);
        _uvCounts[2] = MeshListWatch<float2>.Copy(UV2, ref _uvs[2]);
        _uvCounts[3] = MeshListWatch<float2>.Copy(UV3, ref _uvs[3]);
        _indexCount = MeshListWatch<int>.Copy(Triangles, ref _indices);
        _autoNormals = ComputeNormals.Value;
        _autoTangents = ComputeTangents.Value;
        _flatShading = FlatShading.Value;
        _dualSided = DoubleSided.Value;
    }

    protected override void UpdateMeshData(PhosMesh mesh)
    {
        int n = _vertexCount;
        if (_finite.Length < n)
            _finite = new bool[System.Math.Max(n, _finite.Length * 2)];
        int broken = 0;
        for (int i = 0; i < n; i++)
        {
            bool finite = Finite(_positions[i]);
            _finite[i] = finite;
            if (!finite)
            {
                _positions[i] = float3.Zero;
                broken++;
            }
        }

        int whole = _indexCount / 3;
        if (_kept.Length < whole * 3)
            _kept = new int[System.Math.Max(whole * 3, _kept.Length * 2)];
        int kept = 0, outside = 0, onBroken = 0;
        for (int t = 0; t < whole; t++)
        {
            int a = _indices[t * 3], b = _indices[t * 3 + 1], c = _indices[t * 3 + 2];
            if ((uint)a >= (uint)n || (uint)b >= (uint)n || (uint)c >= (uint)n)
            {
                outside++;
                continue;
            }
            if (!_finite[a] || !_finite[b] || !_finite[c])
            {
                onBroken++;
                continue;
            }
            _kept[kept * 3] = a;
            _kept[kept * 3 + 1] = b;
            _kept[kept * 3 + 2] = c;
            kept++;
        }
        OutOfRangeTriangles = outside;
        LeftoverIndices = _indexCount - whole * 3;
        BrokenVertices = broken;
        BrokenTriangles = onBroken;

        int side = _flatShading ? kept * 3 : n;
        int vertices = _dualSided ? side * 2 : side;
        int channels = (_colorCount > 0 ? 1 : 0) | (_uvCounts[1] > 0 ? 2 : 0) | (_uvCounts[2] > 0 ? 4 : 0) | (_uvCounts[3] > 0 ? 8 : 0);
        if (_submesh == null || vertices != _builtVertices || channels != _builtChannels)
        {
            // only a new vertex count or channel set starts over, the arrays come back from the mesh's spares
            mesh.Clear();
            mesh.HasNormals = true;
            mesh.HasTangents = true;
            mesh.HasColors = (channels & 1) != 0;
            mesh.SetHasUV(0, true);
            for (int channel = 1; channel < 4; channel++)
            {
                if ((channels & (1 << channel)) != 0)
                    mesh.SetHasUV(channel, true);
            }
            mesh.IncreaseVertexCount(vertices);
            _submesh = new PhosTriangleSubmesh(mesh);
            mesh.Submeshes.Add(_submesh);
            _builtVertices = vertices;
            _builtChannels = channels;
        }
        var submesh = _submesh;
        submesh.SetCount(_dualSided ? kept * 2 : kept);

        var positions = mesh.RawPositions;
        var normals = mesh.RawNormals;
        var tangents = mesh.RawTangents;
        var indices = submesh.RawIndices;
        if (_flatShading)
        {
            for (int t = 0; t < kept; t++)
            {
                int a = _kept[t * 3], b = _kept[t * 3 + 1], c = _kept[t * 3 + 2];
                float3 face = float3.Cross(_positions[c] - _positions[a], _positions[b] - _positions[a]);
                face = face.LengthSquared > 1e-24f && float.IsFinite(face.LengthSquared) ? face.Normalized : DefaultNormal;
                for (int k = 0; k < 3; k++)
                {
                    int v = t * 3 + k;
                    int source = _kept[v];
                    WriteVertex(mesh, v, source);
                    normals[v] = face;
                    indices[v] = v;
                }
            }
        }
        else
        {
            for (int v = 0; v < n; v++)
            {
                WriteVertex(mesh, v, v);
                normals[v] = v < _normalCount && Finite(_normals[v]) ? _normals[v] : DefaultNormal;
            }
            System.Array.Copy(_kept, indices, kept * 3);
            if (_autoNormals && _normalCount < n && kept > 0)
            {
                // the triangles decide every vertex they touch, then the given normals go back over the front
                PhosNormals.Recalculate(mesh, submesh, 0, kept);
                for (int v = 0, given = System.Math.Min(_normalCount, n); v < given; v++)
                {
                    if (Finite(_normals[v]))
                        normals[v] = _normals[v];
                }
            }
        }

        bool flatSource = _flatShading;
        for (int v = 0; v < side; v++)
        {
            int source = flatSource ? _kept[v] : v;
            tangents[v] = source < _tangentCount && Finite(_tangents[source]) ? _tangents[source] : DefaultTangent;
        }
        if (_autoTangents && kept > 0 && NeedsTangents(side, flatSource))
        {
            PhosNormals.Tangents(mesh, submesh, 0, kept, 0, side);
            for (int v = 0; v < side; v++)
            {
                int source = flatSource ? _kept[v] : v;
                if (source < _tangentCount && Finite(_tangents[source]))
                    tangents[v] = _tangents[source];
            }
        }

        if (_dualSided)
        {
            // the back is a copy turned round, a bitangent stays put in space so its sign flips with the normal
            var colors = mesh.RawColors;
            for (int v = 0; v < side; v++)
            {
                int back = side + v;
                positions[back] = positions[v];
                normals[back] = -normals[v];
                var tangent = tangents[v];
                tangents[back] = new float4(tangent.x, tangent.y, tangent.z, -tangent.w);
                if ((channels & 1) != 0)
                    colors[back] = colors[v];
                for (int channel = 0; channel < 4; channel++)
                {
                    if (channel == 0 || (channels & (1 << channel)) != 0)
                        mesh.SetUV(channel, back, UVAt(mesh, channel, v));
                }
            }
            int front = kept * 3;
            for (int i = 0; i < front; i += 3)
            {
                indices[front + i] = indices[i] + side;
                indices[front + i + 1] = indices[i + 2] + side;
                indices[front + i + 2] = indices[i + 1] + side;
            }
        }
    }

    private bool NeedsTangents(int side, bool flat)
    {
        if (!flat)
            return _tangentCount < side;
        for (int v = 0; v < side; v++)
        {
            if (_kept[v] >= _tangentCount)
                return true;
        }
        return false;
    }

    private static float2 UVAt(PhosMesh mesh, int channel, int vertex) => channel switch
    {
        0 => mesh.RawUV0s[vertex],
        1 => mesh.RawUV1s[vertex],
        2 => mesh.RawUV2s[vertex],
        _ => mesh.RawUV3s[vertex],
    };

    // position, colour and uvs of one source vertex, normals and tangents are the callers
    private void WriteVertex(PhosMesh mesh, int vertex, int source)
    {
        mesh.RawPositions[vertex] = _positions[source];
        if (_colorCount > 0)
            mesh.RawColors[vertex] = source < _colorCount ? _colors[source] : color.White;
        for (int channel = 0; channel < 4; channel++)
        {
            if (channel > 0 && _uvCounts[channel] == 0)
                continue;
            var uv = source < _uvCounts[channel] ? _uvs[channel][source] : float2.Zero;
            mesh.SetUV(channel, vertex, float.IsFinite(uv.x) && float.IsFinite(uv.y) ? uv : float2.Zero);
        }
    }

    private static bool Finite(float3 v) => float.IsFinite(v.x) && float.IsFinite(v.y) && float.IsFinite(v.z);

    private static bool Finite(float4 v) => float.IsFinite(v.x) && float.IsFinite(v.y) && float.IsFinite(v.z) && float.IsFinite(v.w);

    protected override void ClearMeshData()
    {
        _submesh = null;
        _builtVertices = -1;
        _builtChannels = -1;
    }

    public override void BuildInspectorBody(UIBuilder ui)
    {
        base.BuildInspectorBody(ui);
        _note = InspectorStats.AddRow(ui, "Inspector.RawMesh.Skipped".AsLocale("Skipped").Resolve(), DescribeSkips());
    }

    // the row follows the builds while its panel is open
    private void RefreshNote()
    {
        var note = _note;
        if (note == null)
            return;
        if (note.IsDestroyed)
        {
            _note = null;
            return;
        }
        string text = DescribeSkips();
        if (note.Content.Value != text)
            note.Content.Value = text;
    }

    public string DescribeSkips()
    {
        var parts = new List<string>(3);
        if (OutOfRangeTriangles > 0)
            parts.Add("Inspector.RawMesh.OutOfRange".AsLocale("{0} triangles with an index past the {1} vertices",
                OutOfRangeTriangles, _vertexCount).Resolve());
        if (LeftoverIndices > 0)
            parts.Add("Inspector.RawMesh.Leftover".AsLocale("{0} leftover indices, a triangle takes three", LeftoverIndices).Resolve());
        if (BrokenVertices > 0)
            parts.Add("Inspector.RawMesh.NotNumbers".AsLocale("{0} vertices that are not numbers, with {1} triangles on them",
                BrokenVertices, BrokenTriangles).Resolve());
        return parts.Count == 0 ? "Inspector.RawMesh.Nothing".AsLocale("nothing").Resolve() : string.Join("; ", parts);
    }
}
