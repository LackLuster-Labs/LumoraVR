// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using Godot;
using Lumora.Core.Components;
using Lumora.Core.Math;
using LumoraParticleSystem = Lumora.Core.Components.ParticleSystem;
using LumoraMeshProvider = Lumora.Core.Assets.MeshProvider;
using LumoraProceduralMesh = Lumora.Core.Components.Meshes.ProceduralMesh;

namespace Lumora.Godot.Hooks.Particles;

// one renderer component, one MultiMesh, one draw. buffer goes up once per sim step, or per head move only for what
// faces on the CPU or sorts by distance -xlinka
internal sealed class ParticleRendererDraw : IParticleDraw
{
    private static readonly Dictionary<int, Shader> Shaders = new();

    private static readonly StringName AlignMode = "align_mode";
    private static readonly StringName QuadShape = "quad_shape";
    private static readonly StringName UseTexture = "use_texture";
    private static readonly StringName ParticleTexture = "particle_texture";
    private static readonly StringName FlipbookSheet = "flipbook_sheet";
    private static readonly StringName EmissionParam = "emission";
    private static readonly StringName NearFade = "near_fade";
    private static readonly StringName SoftEdge = "soft_edge";
    private static readonly StringName FlipbookSpan = "flipbook_span";
    private static readonly StringName MinScreen = "min_screen";
    private static readonly StringName MaxScreen = "max_screen";

    private readonly MultiMeshInstance3D _instance;
    private readonly MultiMesh _multiMesh;
    private readonly ShaderMaterial _material = new();
    private readonly QuadMesh _quad = new() { Size = new Vector2(1f, 1f) };
    private SphereMesh? _ball;
    private readonly ParticleInstancePacker _packer = new();

    public ParticleRendererBase Renderer { get; }

    private readonly record struct Look(
        int Variant, int Align, int Shape, Texture2D? Texture, Material? Authored, Mesh? Mesh, Vector4 Sheet, int Span,
        float Emission, float NearFade, float SoftEdge, int Queue, bool Shadows, float MinScreen, float MaxScreen);

    private Look _look;
    private bool _lookApplied;
    private ParticleDrawSettings _packedSettings;
    private ParticleView _packedView;
    private int _packedRenderVersion = -1;
    private int _gpuCapacity;
    private Aabb _bounds;
    private bool _hasBounds;
    private LodVisibilityRange _range = LodVisibilityRange.Unbounded;
    private bool _rangeApplied;
    private Mesh? _radiusMesh;
    private float _meshRadius = 0.70710678f;
    private int _pushAttempts;

    // what the driver packs this frame, on a pool thread, then uploads on main
    private LumoraParticleSystem? _pendingSystem;
    private ParticleDrawSpace _pendingSpace;
    private int _pendingCount;
    // what the instance was last set to, reading it back from godot was a call per draw per frame
    private bool _shown;

    public ParticleRendererDraw(Node3D parent, ParticleRendererBase renderer)
    {
        Renderer = renderer;
        _multiMesh = new MultiMesh
        {
            TransformFormat = MultiMesh.TransformFormatEnum.Transform3D,
            UseColors = true,
            UseCustomData = true,
            Mesh = _quad,
        };
        _instance = new MultiMeshInstance3D
        {
            Name = "ParticleRenderer",
            Multimesh = _multiMesh,
            MaterialOverride = _material,
            CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
            Visible = false,
        };
        parent.AddChild(_instance);
    }

    public int UploadBytes => _packer.UploadBytes;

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
            if (_shown)
            {
                _shown = false;
                _instance.Visible = false;
            }
            return;
        }

        var settings = ApplyCurrentLook(system, in space, queue, index, true);

        bool repack = system.RenderVersion != _packedRenderVersion
                      || settings != _packedSettings
                      || (settings.NeedsView && !SameView(in view, in _packedView));
        if (repack && _pendingSystem == null)
        {
            _packedRenderVersion = system.RenderVersion;
            _packedSettings = settings;
            _packedView = view;
            _pendingSystem = system;
            _pendingSpace = space;
            ParticleDrawDriver.QueuePack(this);
        }

        if (!_shown)
        {
            _shown = true;
            _instance.Visible = true;
        }
    }

    public bool Prime(LumoraParticleSystem system, in ParticleDrawSpace space, int queue, int index)
    {
        var renderer = Renderer;
        if (!GodotObject.IsInstanceValid(_instance) || renderer.IsDestroyed || !renderer.Enabled.Value || renderer.Slot is not { IsActive: true })
            return true;
        // a mesh still loading is left to its own upload, priming never pushes another - xlinka
        if (renderer is ParticleMeshRenderer mesh && mesh.Mesh.Target != null && ResolveMesh(mesh, false) == null)
            return false;
        ApplyCurrentLook(system, in space, queue, index, false);
        return true;
    }

    private ParticleDrawSettings ApplyCurrentLook(LumoraParticleSystem system, in ParticleDrawSpace space, int queue, int index, bool push)
    {
        var renderer = Renderer;
        var texture = ResolveTexture(renderer);
        var authored = renderer.Material.Asset?.GodotMaterial as Material;
        var quadRenderer = renderer as ParticleQuadRenderer;
        var meshRenderer = renderer as ParticleMeshRenderer;
        Mesh drawn = meshRenderer != null ? ResolveMesh(meshRenderer, push) ?? Ball() : _quad;

        var settings = ParticleDrawSettings.For(system, renderer, authored != null, in space, meshRenderer != null ? MeshRadius(drawn) : 0.70710678f);
        ApplyLook(system, renderer, quadRenderer, meshRenderer, texture, authored, drawn, in settings, queue + renderer.OrderOffset.Value, index);
        return settings;
    }

    // pool thread, reads only the system's published columns and writes only this draw's packer
    internal void PackCpu()
    {
        var system = _pendingSystem;
        _pendingCount = 0;
        if (system == null)
            return;
        try
        {
            var source = ParticleRenderSource.From(system, in _packedSettings);
            _pendingCount = _packer.Pack(in source, in _packedSettings, in _pendingSpace, in _packedView);
        }
        catch (Exception ex)
        {
            _pendingCount = 0;
            _packedRenderVersion = -1;
            if (!_packFailureLogged)
            {
                _packFailureLogged = true;
                Lumora.Core.Logging.Logger.Error($"ParticleRendererDraw: packing failed: {ex}");
            }
        }
    }

    private static bool _packFailureLogged;

    // main, after every draw of the frame packed
    internal void Upload()
    {
        _pendingSystem = null;
        if (!GodotObject.IsInstanceValid(_instance))
            return;
        int packed = _pendingCount;
        if (packed == 0)
        {
            _multiMesh.VisibleInstanceCount = 0;
            return;
        }

        if (_gpuCapacity != _packer.Capacity)
        {
            _gpuCapacity = _packer.Capacity;
            _multiMesh.InstanceCount = _gpuCapacity;
        }

        // own bounds or godot walks every instance on every upload to make some, cheers godot -xlinka
        var min = _packer.BoundsMin;
        var max = _packer.BoundsMax;
        var bounds = new Aabb(new Vector3(min.x, min.y, min.z), new Vector3(max.x - min.x, max.y - min.y, max.z - min.z));
        if (!_hasBounds || !_bounds.Encloses(bounds) || _bounds.Volume > bounds.Volume * 8f)
        {
            _bounds = bounds.Grow(0.25f * MathF.Max(bounds.Size.X, MathF.Max(bounds.Size.Y, bounds.Size.Z)));
            _hasBounds = true;
            _multiMesh.CustomAabb = _bounds;
            _instance.CustomAabb = _bounds;
        }

        RenderingServer.MultimeshSetBuffer(_multiMesh.GetRid(),
            new ReadOnlySpan<float>(_packer.Buffer, 0, _gpuCapacity * ParticleInstancePacker.Stride));
        _multiMesh.VisibleInstanceCount = packed;
    }

    private void ApplyLook(LumoraParticleSystem system, ParticleRendererBase renderer, ParticleQuadRenderer? quad, ParticleMeshRenderer? mesh,
        Texture2D? texture, Material? authored, Mesh drawn, in ParticleDrawSettings settings, int queue, int index)
    {
        var variant = ParticleShaderVariant.For(settings.Shape, renderer.Blend.Value, renderer.Lit.Value, (quad?.SoftEdge.Value ?? 0f) > 0f,
            mesh?.DoubleSided.Value ?? false);
        bool sheet = texture != null && settings.UseFrames;
        var look = new Look(
            variant.Key,
            settings.ShaderAlignCode,
            (int)(quad?.Shape.Value ?? ParticleQuadShape.SoftDot),
            texture,
            authored,
            drawn,
            new Vector4(system.FlipbookColumns, system.FlipbookRows, system.FlipbookFrameCount, sheet ? 1f : 0f),
            system.FlipbookWrapSpan,
            renderer.Emission.Value,
            MathF.Max(0f, quad?.NearFade.Value ?? 0f),
            MathF.Max(0f, quad?.SoftEdge.Value ?? 0f),
            queue,
            renderer.CastShadows.Value,
            MathF.Max(0f, renderer.MinScreenSize.Value),
            MathF.Max(0f, renderer.MaxScreenSize.Value));
        if (_lookApplied && look == _look)
            return;

        bool meshChanged = !_lookApplied || !ReferenceEquals(look.Mesh, _look.Mesh);
        _look = look;
        _lookApplied = true;

        if (meshChanged)
        {
            _multiMesh.Mesh = drawn;
            _hasBounds = false;
        }

        _instance.MaterialOverride = authored ?? _material;
        _instance.CastShadow = look.Shadows ? GeometryInstance3D.ShadowCastingSetting.On : GeometryInstance3D.ShadowCastingSetting.Off;

        // render priority orders renderers of one system, the tiny offset keeps equal ones from trading places -xlinka
        _instance.SortingOffset = queue + index * 0.001f;
        if (authored != null)
            return;

        var shader = ShaderFor(in variant);
        if (!ReferenceEquals(_material.Shader, shader))
            _material.Shader = shader;
        _material.RenderPriority = System.Math.Clamp(queue, -128, 127);
        _material.SetShaderParameter(AlignMode, look.Align);
        _material.SetShaderParameter(QuadShape, look.Shape);
        _material.SetShaderParameter(UseTexture, texture != null);
        _material.SetShaderParameter(ParticleTexture, texture!);
        _material.SetShaderParameter(FlipbookSheet, look.Sheet);
        _material.SetShaderParameter(FlipbookSpan, (float)look.Span);
        _material.SetShaderParameter(EmissionParam, look.Emission);
        _material.SetShaderParameter(NearFade, look.NearFade);
        _material.SetShaderParameter(MinScreen, look.MinScreen);
        _material.SetShaderParameter(MaxScreen, look.MaxScreen);
        if (variant.Soft)
            _material.SetShaderParameter(SoftEdge, look.SoftEdge);
    }

    private static Texture2D? ResolveTexture(ParticleRendererBase renderer)
        => renderer.Texture.Target?.Asset?.Hook is IGodotTexture hook && hook.IsValid ? hook.GodotTexture2D : null;

    private Mesh? ResolveMesh(ParticleMeshRenderer renderer, bool push)
    {
        switch (renderer.Mesh.Target)
        {
            case LumoraProceduralMesh procedural when !procedural.IsDestroyed && procedural.Hook is MeshHook meshHook:
                return meshHook.GodotMesh;
            case LumoraMeshProvider provider when provider.Asset?.Hook is MeshAssetHook assetHook:
                // upload is fire and forget and can just miss ffs, so a few pushes, not one per frame
                if (push && !assetHook.IsValid && provider.Asset.MeshData != null && _pushAttempts < 3)
                {
                    _pushAttempts++;
                    assetHook.UploadMesh(provider.Asset.MeshData);
                }
                return assetHook.IsValid ? assetHook.GodotMesh : null;
        }
        return null;
    }

    // an empty mesh renderer draws balls, the built-in look at the size a renderer means, unit across
    private Mesh Ball() => _ball ??= new SphereMesh { Radius = 0.5f, Height = 1f, RadialSegments = 12, Rings = 6 };

    private float MeshRadius(Mesh mesh)
    {
        if (ReferenceEquals(mesh, _radiusMesh))
            return _meshRadius;
        _radiusMesh = mesh;
        var aabb = mesh.GetAabb();
        var a = aabb.Position;
        var b = aabb.End;
        float x = MathF.Max(MathF.Abs(a.X), MathF.Abs(b.X));
        float y = MathF.Max(MathF.Abs(a.Y), MathF.Abs(b.Y));
        float z = MathF.Max(MathF.Abs(a.Z), MathF.Abs(b.Z));
        _meshRadius = MathF.Max(0.01f, MathF.Sqrt(x * x + y * y + z * z));
        return _meshRadius;
    }

    private static bool SameView(in ParticleView a, in ParticleView b)
        => a.Valid == b.Valid && a.Position == b.Position && a.Right == b.Right && a.Up == b.Up && a.Back == b.Back;

    private static Shader ShaderFor(in ParticleShaderVariant variant)
    {
        int key = variant.Key;
        if (Shaders.TryGetValue(key, out var shader) && GodotObject.IsInstanceValid(shader))
            return shader;
        shader = new Shader { Code = ParticleShaderSource.Compose(in variant) };
        Shaders[key] = shader;
        return shader;
    }

    public void Dispose()
    {
        if (GodotObject.IsInstanceValid(_instance))
            _instance.QueueFree();
    }
}
