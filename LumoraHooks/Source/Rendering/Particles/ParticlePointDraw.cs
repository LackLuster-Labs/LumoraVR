// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using Godot;
using Lumora.Core.Components;
using Lumora.Core.Math;
using LumoraParticleSystem = Lumora.Core.Components.ParticleSystem;

namespace Lumora.Godot.Hooks.Particles;

// one point renderer component, one point surface made once per capacity then written in place. 12 bytes of position
// and 20 of colour, size and frame a particle, against 80 for an instanced quad -xlinka
internal sealed class ParticlePointDraw : IParticleDraw
{
    private static readonly Dictionary<ParticleBlendMode, Shader> Shaders = new();
    private static bool _layoutWarned;

    private static readonly StringName PointShape = "point_shape";
    private static readonly StringName Tint = "tint";
    private static readonly StringName UseTexture = "use_texture";
    private static readonly StringName ParticleTexture = "particle_texture";
    private static readonly StringName FlipbookSheet = "flipbook_sheet";
    private static readonly StringName FlipbookSpan = "flipbook_span";
    private static readonly StringName MinScreen = "min_screen";
    private static readonly StringName MaxScreen = "max_screen";

    private readonly MeshInstance3D _instance;
    private readonly ArrayMesh _mesh = new();
    private readonly ShaderMaterial _material = new();
    private readonly ParticlePointPacker _packer = new();
    private readonly global::Godot.Collections.Array _arrays = new();
    // the binding stands a fresh container in for each one a surface upload leaves out and holds none of them during
    // the native call, a collection then can free one under the engine. ours, kept alive past it like MeshLodCache
    // -xlinka
    private readonly global::Godot.Collections.Array<global::Godot.Collections.Array> _noShapes = new();
    private readonly global::Godot.Collections.Dictionary _noLods = new();

    private PointVertexLayout _layout = PointVertexLayout.Packed;
    private bool _inPlace;
    private bool _refused;
    private int _surfaceCapacity;
    private int _written;
    private bool _empty = true;

    private Vector3[] _positions = Array.Empty<Vector3>();
    private Color[] _colors = Array.Empty<Color>();
    private Vector2[] _uvs = Array.Empty<Vector2>();
    private Vector2[] _uvs2 = Array.Empty<Vector2>();

    private readonly record struct Look(
        ParticleBlendMode Blend, int Shape, Texture2D? Texture, Material? Authored, Vector4 Sheet, int Span, colorHDR Tint, float MinScreen, float MaxScreen,
        int Queue);

    private Look _look;
    private bool _lookApplied;
    private ParticleDrawSettings _packedSettings;
    private ParticleView _packedView;
    private int _packedRenderVersion = -1;
    private Aabb _bounds;
    private bool _hasBounds;
    private LodVisibilityRange _range = LodVisibilityRange.Unbounded;
    private bool _rangeApplied;

    public ParticleRendererBase Renderer { get; }

    public ParticlePointDraw(Node3D parent, ParticleRendererBase renderer)
    {
        Renderer = renderer;
        _arrays.Resize((int)Mesh.ArrayType.Max);
        _instance = new MeshInstance3D
        {
            Name = "ParticlePoints",
            Mesh = _mesh,
            MaterialOverride = _material,
            CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
            Visible = false,
        };
        parent.AddChild(_instance);
    }

    public void ApplyLodRange(in LodVisibilityRange range)
    {
        if (_rangeApplied && _range.Equals(range))
            return;
        _range = range;
        _rangeApplied = true;
        if (GodotObject.IsInstanceValid(_instance))
            range.ApplyTo(_instance);
    }

    public void Update(LumoraParticleSystem system, bool systemVisible, in ParticleDrawSpace space, in ParticleView view, int queue, int index)
    {
        if (!GodotObject.IsInstanceValid(_instance))
            return;

        var renderer = Renderer;
        bool visible = systemVisible && !renderer.IsDestroyed && renderer.Enabled.Value && (renderer.Slot?.IsActive ?? false);
        if (!visible)
        {
            if (_instance.Visible)
                _instance.Visible = false;
            return;
        }

        var settings = ApplyCurrentLook(system, queue, index);

        bool repack = system.RenderVersion != _packedRenderVersion
                      || settings != _packedSettings
                      || (settings.NeedsView && !SameView(in view, in _packedView));
        if (repack)
            Pack(system, in settings, in space, in view);

        bool show = !_empty;
        if (_instance.Visible != show)
            _instance.Visible = show;
    }

    public bool Prime(LumoraParticleSystem system, in ParticleDrawSpace space, int queue, int index)
    {
        var renderer = Renderer;
        if (GodotObject.IsInstanceValid(_instance) && !renderer.IsDestroyed && renderer.Enabled.Value && (renderer.Slot?.IsActive ?? false))
            ApplyCurrentLook(system, queue, index);
        return true;
    }

    private ParticleDrawSettings ApplyCurrentLook(LumoraParticleSystem system, int queue, int index)
    {
        var renderer = Renderer;
        var texture = renderer.Texture.Target?.Asset?.Hook is IGodotTexture hook && hook.IsValid ? hook.GodotTexture2D : null;
        var authored = renderer.Material.Asset?.GodotMaterial as Material;

        var settings = ParticleDrawSettings.Default;
        settings.SizeScale = renderer.SizeScale.Value;
        settings.Sort = renderer.Sort.Value;
        settings.UseFrames = renderer.UseFlipbook.Value && system.HasFlipbook;
        settings.FrameCount = system.FlipbookFrameCount;

        ApplyLook(system, renderer, texture, authored, in settings, queue + renderer.OrderOffset.Value, index);
        return settings;
    }

    private void Pack(LumoraParticleSystem system, in ParticleDrawSettings settings, in ParticleDrawSpace space, in ParticleView view)
    {
        _packedRenderVersion = system.RenderVersion;
        _packedSettings = settings;
        _packedView = view;

        var source = ParticleRenderSource.From(system, in settings);
        int count = source.Count;
        if (count == 0)
        {
            // hidden not cleared, whatever the surface still holds parks on the next pack that has points
            _empty = true;
            return;
        }

        _packer.Reserve(count, in _layout);
        if (!_refused && (!_inPlace || _surfaceCapacity != _packer.Capacity))
            MakeSurface(_packer.Capacity);

        _packer.Pack(in source, in settings, in space, in view, in _layout);

        if (_inPlace)
        {
            int end = _packer.ParkTail(_written, in _layout);
            var rid = _mesh.GetRid();
            RenderingServer.MeshSurfaceUpdateVertexRegion(rid, 0, 0,
                MemoryMarshal.AsBytes(new ReadOnlySpan<float>(_packer.Vertices, 0, count * PointVertexLayout.VertexWords)));
            RenderingServer.MeshSurfaceUpdateAttributeRegion(rid, 0, 0,
                MemoryMarshal.AsBytes(new ReadOnlySpan<uint>(_packer.Attributes, 0, end * _layout.AttributeWords)));
            _written = count;
        }
        else
        {
            UploadFull(count);
        }

        _empty = false;
        ApplyBounds();
    }

    // zeroed so every point is parked at size 0. first write follows straight away
    private void MakeSurface(int capacity)
    {
        _inPlace = false;
        _written = 0;
        _mesh.ClearSurfaces();
        _arrays[(int)Mesh.ArrayType.Vertex] = new Vector3[capacity];
        _arrays[(int)Mesh.ArrayType.Color] = new Color[capacity];
        _arrays[(int)Mesh.ArrayType.TexUV] = new Vector2[capacity];
        _arrays[(int)Mesh.ArrayType.TexUV2] = new Vector2[capacity];
        _mesh.AddSurfaceFromArrays(Mesh.PrimitiveType.Points, _arrays, _noShapes, _noLods);
        System.GC.KeepAlive(_noShapes);
        System.GC.KeepAlive(_noLods);
        for (int i = 0; i < (int)Mesh.ArrayType.Max; i++)
            _arrays[i] = default;

        var format = (RenderingServer.ArrayFormat)(long)_mesh.SurfaceGetFormat(0);
        int vertexStride = (int)RenderingServer.MeshSurfaceGetFormatVertexStride(format, capacity);
        int attributeStride = (int)RenderingServer.MeshSurfaceGetFormatAttributeStride(format, capacity);
        int positionOffset = (int)RenderingServer.MeshSurfaceGetFormatOffset(format, capacity, (int)RenderingServer.ArrayType.Vertex);
        int colorOffset = (int)RenderingServer.MeshSurfaceGetFormatOffset(format, capacity, (int)RenderingServer.ArrayType.Color);
        int uvOffset = (int)RenderingServer.MeshSurfaceGetFormatOffset(format, capacity, (int)RenderingServer.ArrayType.TexUV);
        int uv2Offset = (int)RenderingServer.MeshSurfaceGetFormatOffset(format, capacity, (int)RenderingServer.ArrayType.TexUV2);

        if (positionOffset != 0 || !PointVertexLayout.TryFrom(vertexStride, attributeStride, colorOffset, uvOffset, uv2Offset, out var layout))
        {
            _refused = true;
            if (!_layoutWarned)
            {
                _layoutWarned = true;
                Lumora.Core.Logging.Logger.Warn($"ParticlePointDraw: unexpected surface layout (vertex stride {vertexStride}, attribute "
                    + $"stride {attributeStride}, colour at {colorOffset}, uv at {uvOffset}, uv2 at {uv2Offset}); points rebuild their "
                    + "surface every frame instead");
            }
            return;
        }

        _layout = layout;
        _surfaceCapacity = capacity;
        _inPlace = true;
    }

    // the same points through the engine's own arrays, for a layout this cannot write in place
    private void UploadFull(int count)
    {
        int capacity = _packer.Capacity;
        if (_positions.Length != capacity)
        {
            _positions = new Vector3[capacity];
            _colors = new Color[capacity];
            _uvs = new Vector2[capacity];
            _uvs2 = new Vector2[capacity];
        }
        var vertices = _packer.Vertices;
        var attributes = _packer.Attributes;
        int words = _layout.AttributeWords;
        for (int k = 0; k < capacity; k++)
        {
            if (k >= count)
            {
                _uvs[k] = Vector2.Zero;
                continue;
            }
            int v = k * PointVertexLayout.VertexWords;
            _positions[k] = new Vector3(vertices[v], vertices[v + 1], vertices[v + 2]);
            int a = k * words;
            uint c = attributes[a + _layout.ColorWord];
            _colors[k] = new Color((c & 0xFF) / 255f, ((c >> 8) & 0xFF) / 255f, ((c >> 16) & 0xFF) / 255f, (c >> 24) / 255f);
            _uvs[k] = new Vector2(BitConverter.UInt32BitsToSingle(attributes[a + _layout.UVWord]), BitConverter.UInt32BitsToSingle(attributes[a + _layout.UVWord + 1]));
            _uvs2[k] = new Vector2(BitConverter.UInt32BitsToSingle(attributes[a + _layout.UV2Word]), 0f);
        }
        _mesh.ClearSurfaces();
        _arrays[(int)Mesh.ArrayType.Vertex] = _positions;
        _arrays[(int)Mesh.ArrayType.Color] = _colors;
        _arrays[(int)Mesh.ArrayType.TexUV] = _uvs;
        _arrays[(int)Mesh.ArrayType.TexUV2] = _uvs2;
        _mesh.AddSurfaceFromArrays(Mesh.PrimitiveType.Points, _arrays, _noShapes, _noLods);
        System.GC.KeepAlive(_arrays);
        System.GC.KeepAlive(_noShapes);
        System.GC.KeepAlive(_noLods);
    }

    // own bounds or godot walks every point on every bloody upload to make some. grown a quarter, kept till the
    // points leave it or shrink to an eighth
    private void ApplyBounds()
    {
        var min = _packer.BoundsMin;
        var max = _packer.BoundsMax;
        var bounds = new Aabb(new Vector3(min.x, min.y, min.z), new Vector3(max.x - min.x, max.y - min.y, max.z - min.z));
        if (_hasBounds && _bounds.Encloses(bounds) && !(_bounds.Volume > bounds.Volume * 8f + 1e-6f))
            return;
        _bounds = bounds.Grow(0.25f * MathF.Max(bounds.Size.X, MathF.Max(bounds.Size.Y, bounds.Size.Z)));
        _hasBounds = true;
        _instance.CustomAabb = _bounds;
    }

    private void ApplyLook(LumoraParticleSystem system, ParticleRendererBase renderer, Texture2D? texture, Material? authored,
        in ParticleDrawSettings settings, int queue, int index)
    {
        var points = renderer as ParticlePointRenderer;
        bool sheet = texture != null && settings.UseFrames;
        var look = new Look(
            renderer.Blend.Value,
            (int)(points?.Shape.Value ?? ParticlePointShape.SoftDot),
            texture,
            authored,
            new Vector4(system.FlipbookColumns, system.FlipbookRows, system.FlipbookFrameCount, sheet ? 1f : 0f),
            system.FlipbookWrapSpan,
            renderer.Tint.Value,
            MathF.Max(0f, renderer.MinScreenSize.Value),
            MathF.Max(0f, renderer.MaxScreenSize.Value),
            queue);
        if (_lookApplied && look == _look)
            return;
        _look = look;
        _lookApplied = true;

        _instance.MaterialOverride = authored ?? _material;
        _instance.SortingOffset = queue + index * 0.001f;
        if (authored != null)
            return;

        var shader = ShaderFor(look.Blend);
        if (!ReferenceEquals(_material.Shader, shader))
            _material.Shader = shader;
        _material.RenderPriority = System.Math.Clamp(queue, -128, 127);
        _material.SetShaderParameter(PointShape, look.Shape);
        _material.SetShaderParameter(Tint, new Vector4(look.Tint.r, look.Tint.g, look.Tint.b, look.Tint.a));
        _material.SetShaderParameter(UseTexture, texture != null);
        _material.SetShaderParameter(ParticleTexture, texture!);
        _material.SetShaderParameter(FlipbookSheet, look.Sheet);
        _material.SetShaderParameter(FlipbookSpan, (float)look.Span);
        _material.SetShaderParameter(MinScreen, look.MinScreen);
        _material.SetShaderParameter(MaxScreen, look.MaxScreen);
    }

    private static bool SameView(in ParticleView a, in ParticleView b)
        => a.Valid == b.Valid && a.Position == b.Position && a.Right == b.Right && a.Up == b.Up && a.Back == b.Back;

    private static Shader ShaderFor(ParticleBlendMode blend)
    {
        if (Shaders.TryGetValue(blend, out var shader) && GodotObject.IsInstanceValid(shader))
            return shader;
        shader = new Shader { Code = ParticleShaderSource.ComposePoints(blend) };
        Shaders[blend] = shader;
        return shader;
    }

    public void Dispose()
    {
        if (GodotObject.IsInstanceValid(_instance))
            _instance.QueueFree();
    }
}
