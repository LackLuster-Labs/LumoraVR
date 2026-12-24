// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Runtime.InteropServices;
using Godot;
using Lumora.Core.Assets;
using Lumora.Core.Math;
using Lumora.Simulation.Particles;

namespace Lumora.Godot.Hooks.Particles;

// Update vertex and attribute streams in place; ring connectivity keeps the index buffer fixed until capacity changes. Lit materials need full uploads for normals and tangents. - xlinka
internal sealed class StrandSurface : IDisposable
{
    private const string ShaderPath = "res://Shaders/EngineStrand.gdshader";

    // 256 rings = 512 vertices. small enough a short trail doesnt pay for thousands of dead vertices, big enough a
    // fountains strand count wobbling by a few doesnt cross it
    private const int RingBlock = 256;

    private static bool _layoutWarned;

    private readonly StrandBatch<PackedStrandSink> _packedBatch = new();
    private readonly StrandBatch<ArraySink> _arrayBatch = new();
    private readonly global::Godot.Collections.Array _arrays = new();
    // the binding stands a fresh container in for each one a surface upload leaves out and holds none of them during
    // the native call, a collection then can free one under the engine. ours, kept alive past it like MeshLodCache
    // -xlinka
    private readonly global::Godot.Collections.Array<global::Godot.Collections.Array> _noShapes = new();
    private readonly global::Godot.Collections.Dictionary _noLods = new();

    private ArrayMesh _mesh = null!;
    private MeshInstance3D _instance = null!;
    private ShaderMaterial _material = null!;

    // in place path, the surface on the GPU holds _ringCapacity rings in this layout
    private int _ringCapacity;
    private bool _inPlace;
    private bool _inPlaceRefused;
    private StrandVertexLayout _layout;
    private float[] _vertexData = System.Array.Empty<float>();
    private uint[] _attributeData = System.Array.Empty<uint>();

    // rings from 0 that may still hold a strand, everything past them is already folded
    private int _writtenRings;

    // full upload path, every frame a new surface
    private Vector3[] _positions = System.Array.Empty<Vector3>();
    private Color[] _colors = System.Array.Empty<Color>();
    private Vector2[] _uvs = System.Array.Empty<Vector2>();
    private int[] _indices = System.Array.Empty<int>();
    private Vector3[] _normals = System.Array.Empty<Vector3>();
    private float[] _tangents = System.Array.Empty<float>();
    private Vector3[] _alongU = System.Array.Empty<Vector3>();
    private Vector3[] _alongV = System.Array.Empty<Vector3>();

    private StrandRebuildGate _gate;
    private bool _hadGeometry;
    private bool _drawable;
    private bool _wantVisible;

    private Aabb _bounds;
    private bool _hasBounds;

    private float _appliedEmission = float.NaN;
    private int _appliedQueue = int.MinValue;
    private Texture2D? _appliedTexture;
    private bool _materialApplied;

    private Material? _authored;
    private bool _lighting;

    public StrandSurface(Node3D parent, string name)
    {
        Parent = parent;
        _material = new ShaderMaterial();
        if (ResourceLoader.Exists(ShaderPath))
            _material.Shader = GD.Load<Shader>(ShaderPath);
        else
            Lumora.Core.Logging.Logger.Warn($"StrandSurface: strand shader not found at {ShaderPath}");

        _mesh = new ArrayMesh();
        _instance = new MeshInstance3D
        {
            Name = name,
            Mesh = _mesh,
            CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
            Visible = false,
        };
        _arrays.Resize((int)Mesh.ArrayType.Max);
        parent.AddChild(_instance);
    }

    public MeshInstance3D Instance => _instance;

    public Node3D Parent { get; }

    // what the owner asked for. the instance also stays hidden while it has nothing to draw so an emptied surface
    // doesnt push a full buffer of folded vertices through the vertex shader
    public bool Visible
    {
        get => _instance != null && GodotObject.IsInstanceValid(_instance) && _instance.Visible;
        set
        {
            _wantVisible = value;
            ApplyVisible();
        }
    }

    private void ApplyVisible()
    {
        if (_instance == null || !GodotObject.IsInstanceValid(_instance))
            return;
        bool show = _wantVisible && _drawable;
        if (_instance.Visible != show)
            _instance.Visible = show;
    }

    public void ApplyMaterial(float emissionStrength, int renderQueue, IAssetProvider<TextureAsset>? texture)
    {
        if (_material == null)
            return;

        Texture2D? godotTexture = null;
        if (texture?.Asset?.Hook is IGodotTexture hook && hook.IsValid)
            godotTexture = hook.GodotTexture2D;

        if (_appliedEmission == emissionStrength && _appliedQueue == renderQueue
            && ReferenceEquals(_appliedTexture, godotTexture) && _materialApplied)
            return;

        _appliedEmission = emissionStrength;
        _appliedQueue = renderQueue;
        _appliedTexture = godotTexture;
        _materialApplied = true;

        _material.RenderPriority = System.Math.Clamp(renderQueue, -128, 127);
        _material.SetShaderParameter("emission_strength", emissionStrength);
        _material.SetShaderParameter("strand_texture", godotTexture!);
        _material.SetShaderParameter("use_texture", godotTexture != null);
    }

    // authored = the modules own material if it names one. lighting = whether the mesh carries what a lit material
    // shades with
    // a lighting change rebuilds, a material change only swaps the surface material
    public void ApplyAuthored(Material? authored, bool lighting)
    {
        if (lighting != _lighting)
        {
            _lighting = lighting;
            _gate.Reset();
            // in place surface has no normals or tangents to write so its remade on the next rebuild
            _ringCapacity = 0;
            _inPlace = false;
        }

        if (ReferenceEquals(authored, _authored))
            return;
        _authored = authored;
        if (_hadGeometry && _mesh != null && GodotObject.IsInstanceValid(_mesh) && _mesh.GetSurfaceCount() > 0)
            _mesh.SurfaceSetMaterial(0, SurfaceMaterial);
    }

    private Material SurfaceMaterial => _authored != null && GodotObject.IsInstanceValid(_authored) ? _authored : _material;

    public void ApplyLodRange(in LodVisibilityRange range) => range.ApplyTo(_instance);

    public void Invalidate()
    {
        _gate.Reset();
    }

    // false when the frame was skipped because nothing shaping the ribbon moved, the usual case for a
    // velocity-aligned strand on a quiet system
    // the arrays only have to hold still till this returns
    public bool Rebuild(
        float3[] positions,
        colorHDR[] colors,
        float[] widths,
        int pointCount,
        StrandRange[] strands,
        int strandCount,
        in StrandGeometryParams parameters,
        in float3 viewPosition,
        int version)
    {
        if (_mesh == null || !GodotObject.IsInstanceValid(_mesh))
            return false;

        bool cameraFacing = parameters.Alignment == StrandAlignment.CameraFacing;
        if (!_gate.ShouldRebuild(version, viewPosition, cameraFacing))
            return false;

        pointCount = System.Math.Min(pointCount, System.Math.Min(positions.Length, System.Math.Min(colors.Length, widths.Length)));
        bool inPlace = !_lighting && !_inPlaceRefused;
        int used = inPlace
            ? _packedBatch.Layout(strands, strandCount, pointCount, parameters.Smoothing)
            : _arrayBatch.Layout(strands, strandCount, pointCount, parameters.Smoothing);
        if (used == 0)
        {
            ClearGeometry();
            return true;
        }

        if (inPlace)
        {
            if (RebuildInPlace(positions, colors, widths, in parameters, in viewPosition, used))
                return true;
            used = _arrayBatch.Layout(strands, strandCount, pointCount, parameters.Smoothing);
        }

        RebuildFull(positions, colors, widths, in parameters, in viewPosition, used);
        return true;
    }

    private bool RebuildInPlace(float3[] positions, colorHDR[] colors, float[] widths, in StrandGeometryParams parameters,
        in float3 viewPosition, int used)
    {
        int capacity = CapacityFor(used, _ringCapacity);
        if (!_inPlace || capacity != _ringCapacity)
        {
            MakeSurface(capacity);
            if (!_inPlace)
                return false;
        }

        var sink = new PackedStrandSink(_vertexData, _attributeData, in _layout);
        _packedBatch.Build(positions, colors, widths, in parameters, in viewPosition, ref sink, ParallelJobScheduler.Instance);

        int end = _packedBatch.FoldTail(ref sink, _writtenRings);
        _writtenRings = used;

        var rid = _mesh.GetRid();
        RenderingServer.MeshSurfaceUpdateVertexRegion(rid, 0, 0,
            MemoryMarshal.AsBytes(new ReadOnlySpan<float>(_vertexData, 0, end * 2 * StrandVertexLayout.VertexWords)));
        RenderingServer.MeshSurfaceUpdateAttributeRegion(rid, 0, 0,
            MemoryMarshal.AsBytes(new ReadOnlySpan<uint>(_attributeData, 0, used * 2 * _layout.AttributeWords)));

        ApplyBounds(_packedBatch.Bounds);
        _drawable = true;
        ApplyVisible();
        return true;
    }

    // zeroed so every ring is folded onto the origin. first write follows straight away
    private void MakeSurface(int capacity)
    {
        _inPlace = false;
        _ringCapacity = 0;
        _writtenRings = 0;
        _mesh.ClearSurfaces();
        _hadGeometry = false;

        int vertices = capacity * 2;
        var indices = new int[StrandVertexLayout.IndexCount(capacity)];
        StrandVertexLayout.FillIndices(indices, capacity);
        _arrays[(int)Mesh.ArrayType.Vertex] = new Vector3[vertices];
        _arrays[(int)Mesh.ArrayType.Color] = new Color[vertices];
        _arrays[(int)Mesh.ArrayType.TexUV] = new Vector2[vertices];
        _arrays[(int)Mesh.ArrayType.Index] = indices;
        _arrays[(int)Mesh.ArrayType.Normal] = default;
        _arrays[(int)Mesh.ArrayType.Tangent] = default;
        _mesh.AddSurfaceFromArrays(Mesh.PrimitiveType.Triangles, _arrays, _noShapes, _noLods);
        System.GC.KeepAlive(_noShapes);
        System.GC.KeepAlive(_noLods);
        _mesh.SurfaceSetMaterial(0, SurfaceMaterial);
        ReleaseArrays();
        _hadGeometry = true;

        var format = (RenderingServer.ArrayFormat)(long)_mesh.SurfaceGetFormat(0);
        int vertexStride = (int)RenderingServer.MeshSurfaceGetFormatVertexStride(format, vertices);
        int attributeStride = (int)RenderingServer.MeshSurfaceGetFormatAttributeStride(format, vertices);
        int positionOffset = (int)RenderingServer.MeshSurfaceGetFormatOffset(format, vertices, (int)RenderingServer.ArrayType.Vertex);
        int colorOffset = (int)RenderingServer.MeshSurfaceGetFormatOffset(format, vertices, (int)RenderingServer.ArrayType.Color);
        int uvOffset = (int)RenderingServer.MeshSurfaceGetFormatOffset(format, vertices, (int)RenderingServer.ArrayType.TexUV);

        if (positionOffset != 0 || !StrandVertexLayout.TryFrom(vertexStride, attributeStride, colorOffset, uvOffset, out _layout))
        {
            _inPlaceRefused = true;
            if (!_layoutWarned)
            {
                _layoutWarned = true;
                Lumora.Core.Logging.Logger.Warn($"StrandSurface: unexpected surface layout (vertex stride {vertexStride}, attribute "
                    + $"stride {attributeStride}, position at {positionOffset}, colour at {colorOffset}, uv at {uvOffset}); "
                    + "strands rebuild their whole surface every frame instead");
            }
            return;
        }

        if (_vertexData.Length != vertices * StrandVertexLayout.VertexWords)
            _vertexData = new float[vertices * StrandVertexLayout.VertexWords];
        else
            System.Array.Clear(_vertexData);
        if (_attributeData.Length != vertices * _layout.AttributeWords)
            _attributeData = new uint[vertices * _layout.AttributeWords];
        _ringCapacity = capacity;
        _inPlace = true;
    }

    private void RebuildFull(float3[] positions, colorHDR[] colors, float[] widths, in StrandGeometryParams parameters,
        in float3 viewPosition, int used)
    {
        _inPlace = false;
        _ringCapacity = 0;
        EnsureBuffers(used);

        var sink = new ArraySink(_positions, _colors, _uvs);
        _arrayBatch.Build(positions, colors, widths, in parameters, in viewPosition, ref sink, ParallelJobScheduler.Instance);

        // tail of the block sits on the last vertex with no colour so the surface AABB stays honest and nothing draws
        var last = _arrayBatch.LastVertex;
        var lastPosition = new Vector3(last.x, last.y, last.z);
        for (int i = used * 2; i < _positions.Length; i++)
        {
            _positions[i] = lastPosition;
            _colors[i] = new Color(0f, 0f, 0f, 0f);
            _uvs[i] = Vector2.Zero;
        }

        _mesh.ClearSurfaces();
        _arrays[(int)Mesh.ArrayType.Vertex] = _positions;
        _arrays[(int)Mesh.ArrayType.Color] = _colors;
        _arrays[(int)Mesh.ArrayType.TexUV] = _uvs;
        _arrays[(int)Mesh.ArrayType.Index] = _indices;
        if (_lighting)
        {
            BuildLightingData();
            _arrays[(int)Mesh.ArrayType.Normal] = _normals;
            _arrays[(int)Mesh.ArrayType.Tangent] = _tangents;
        }
        else
        {
            _arrays[(int)Mesh.ArrayType.Normal] = default;
            _arrays[(int)Mesh.ArrayType.Tangent] = default;
        }
        _mesh.AddSurfaceFromArrays(Mesh.PrimitiveType.Triangles, _arrays, _noShapes, _noLods);
        System.GC.KeepAlive(_arrays);
        System.GC.KeepAlive(_noShapes);
        System.GC.KeepAlive(_noLods);
        _mesh.SurfaceSetMaterial(0, SurfaceMaterial);
        _hadGeometry = true;

        ApplyBounds(_arrayBatch.Bounds);
        _drawable = true;
        ApplyVisible();
    }

    // the Variant copies of the last upload are no use once the surface holds them
    private void ReleaseArrays()
    {
        for (int i = 0; i < (int)Mesh.ArrayType.Max; i++)
            _arrays[i] = default;
    }

    public void ClearGeometry()
    {
        if (!_hadGeometry)
            return;

        _drawable = false;
        ApplyVisible();

        // the in place surface stays, hidden, for the next strand. what it holds folds away on that write
        if (_inPlace)
            return;

        _hadGeometry = false;
        if (_mesh != null && GodotObject.IsInstanceValid(_mesh))
            _mesh.ClearSurfaces();
    }

    // own bounds from the vertices just written, grown a quarter and kept till the strands leave them or shrink to an
    // eighth, so godot never walks the bloody vertices for culling -xlinka
    private void ApplyBounds(in StrandBounds strandBounds)
    {
        if (!strandBounds.Any || _instance == null || !GodotObject.IsInstanceValid(_instance))
            return;
        var min = strandBounds.Min;
        var max = strandBounds.Max;
        var bounds = new Aabb(new Vector3(min.x, min.y, min.z), new Vector3(max.x - min.x, max.y - min.y, max.z - min.z));
        if (_hasBounds && _bounds.Encloses(bounds) && !(_bounds.Volume > bounds.Volume * 8f + 1e-6f))
            return;
        float grow = 0.25f * MathF.Max(bounds.Size.X, MathF.Max(bounds.Size.Y, bounds.Size.Z)) + 0.01f;
        _bounds = bounds.Grow(grow);
        _hasBounds = true;
        _instance.CustomAabb = _bounds;
    }

    private void BuildLightingData()
    {
        int vertices = _positions.Length;
        if (_normals.Length != vertices)
        {
            _normals = new Vector3[vertices];
            _alongU = new Vector3[vertices];
            _alongV = new Vector3[vertices];
            _tangents = new float[vertices * 4];
        }
        System.Array.Clear(_normals);
        System.Array.Clear(_alongU);
        System.Array.Clear(_alongV);

        for (int i = 0; i + 2 < _indices.Length; i += 3)
        {
            int a = _indices[i], b = _indices[i + 1], c = _indices[i + 2];
            if (a == b || b == c || a == c)
                continue;
            var pa = _positions[a];
            var pb = _positions[b];
            var pc = _positions[c];
            var face = (pa - pc).Cross(pa - pb);
            _normals[a] += face;
            _normals[b] += face;
            _normals[c] += face;

            var e1 = pb - pa;
            var e2 = pc - pa;
            var d1 = _uvs[b] - _uvs[a];
            var d2 = _uvs[c] - _uvs[a];
            float det = d1.X * d2.Y - d2.X * d1.Y;
            if (System.Math.Abs(det) < 1e-12f)
                continue;
            float r = 1f / det;
            var s = (e1 * d2.Y - e2 * d1.Y) * r;
            var t = (e2 * d1.X - e1 * d2.X) * r;
            _alongU[a] += s; _alongU[b] += s; _alongU[c] += s;
            _alongV[a] += t; _alongV[b] += t; _alongV[c] += t;
        }

        for (int v = 0; v < vertices; v++)
        {
            var n = _normals[v];
            n = n.LengthSquared() > 1e-20f ? n.Normalized() : Vector3.Up;
            _normals[v] = n;

            var s = _alongU[v] - n * n.Dot(_alongU[v]);
            if (s.LengthSquared() < 1e-20f)
                s = n.Cross(System.Math.Abs(n.Y) < 0.99f ? Vector3.Up : Vector3.Right);
            s = s.Normalized();
            float w = n.Cross(s).Dot(_alongV[v]) < 0f ? -1f : 1f;
            int o = v * 4;
            _tangents[o] = s.X;
            _tangents[o + 1] = s.Y;
            _tangents[o + 2] = s.Z;
            _tangents[o + 3] = w;
        }
    }

    // grow on demand, shrink only once the peak is well behind. resizing on every wobble is the allocation this
    // exists to avoid
    private static int CapacityFor(int rings, int current)
    {
        int want = RoundUp(rings, RingBlock);
        if (current >= rings && current <= want * 4)
            return current;
        return want;
    }

    private void EnsureBuffers(int rings)
    {
        int capacity = CapacityFor(rings, _positions.Length / 2);
        int vertices = capacity * 2;
        if (_positions.Length != vertices)
        {
            _positions = new Vector3[vertices];
            _colors = new Color[vertices];
            _uvs = new Vector2[vertices];
        }
        if (_indices.Length != StrandVertexLayout.IndexCount(capacity))
        {
            _indices = new int[StrandVertexLayout.IndexCount(capacity)];
            StrandVertexLayout.FillIndices(_indices, capacity);
        }
    }

    private static int RoundUp(int count, int block) => ((System.Math.Max(count, 1) + block - 1) / block) * block;

    public void Dispose()
    {
        if (_instance != null && GodotObject.IsInstanceValid(_instance))
            _instance.QueueFree();
        _mesh?.Dispose();
        _material?.Dispose();
        _instance = null!;
        _mesh = null!;
        _material = null!;
    }

    private readonly struct ArraySink : IStrandVertexSink
    {
        private readonly Vector3[] _positions;
        private readonly Color[] _colors;
        private readonly Vector2[] _uvs;

        public ArraySink(Vector3[] positions, Color[] colors, Vector2[] uvs)
        {
            _positions = positions;
            _colors = colors;
            _uvs = uvs;
        }

        public void Vertex(int index, in float3 position, in colorHDR color, float u, float v)
        {
            _positions[index] = new Vector3(position.x, position.y, position.z);
            _colors[index] = new Color(color.r, color.g, color.b, color.a);
            _uvs[index] = new Vector2(u, v);
        }

        public void Ring(int index, in float3 minus, in float3 plus, in colorHDR color, float u)
        {
            var c = new Color(color.r, color.g, color.b, color.a);
            _positions[index] = new Vector3(minus.x, minus.y, minus.z);
            _colors[index] = c;
            _uvs[index] = new Vector2(u, 0f);
            _positions[index + 1] = new Vector3(plus.x, plus.y, plus.z);
            _colors[index + 1] = c;
            _uvs[index + 1] = new Vector2(u, 1f);
        }

        public void Collapse(int index, in float3 position)
            => _positions[index] = new Vector3(position.x, position.y, position.z);
    }
}
