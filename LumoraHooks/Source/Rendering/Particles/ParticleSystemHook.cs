// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using Godot;
using Lumora.Core;
using Lumora.Core.Assets;
using Lumora.Core.Math;
using Lumora.Godot.Hooks.Particles;
using Lumora.Simulation.Particles;
using Lumora.Simulation.Particles.Modules;
using LumoraParticleSystem = Lumora.Core.Components.ParticleSystem;
using LumoraLogger = Lumora.Core.Logging.Logger;

namespace Lumora.Godot.Hooks;

[ImplementableHook(typeof(LumoraParticleSystem))]
public sealed partial class ParticleSystemHook : ComponentHook<LumoraParticleSystem>, ILodRangeTarget
{
    private const string ShaderPath = "res://Shaders/EngineParticle.gdshader";

    private static string ShaderPathFor(Lumora.Core.Assets.BlendMode mode) => mode switch
    {
        Lumora.Core.Assets.BlendMode.Additive => "res://Shaders/EngineParticle.gdshader",
        Lumora.Core.Assets.BlendMode.Multiply => "res://Shaders/EngineParticleMultiply.gdshader",
        _ => "res://Shaders/EngineParticleAlpha.gdshader",
    };

    private Lumora.Core.Assets.BlendMode _appliedBlendMode = (Lumora.Core.Assets.BlendMode)(-1);

    private void ApplyBlendMode()
    {
        var mode = Owner.BlendMode.Value;
        if (mode == _appliedBlendMode || _material == null)
            return;
        _appliedBlendMode = mode;

        string path = ShaderPathFor(mode);
        if (!ResourceLoader.Exists(path))
        {
            LumoraLogger.Warn($"ParticleSystemHook: particle shader not found at {path}");
            return;
        }

        var shader = GD.Load<Shader>(path);
        if (shader != null && _material.Shader != shader)
            _material.Shader = shader;   // uniform values persist across the swap
    }
    private const int InstanceStride = 16; // 12 transform + 4 color
    private const int SheetStride = 20;    // ...+ 4 custom data, carrying the flipbook frame

    private ParticleProcessNode _processNode = null!;
    private MultiMeshInstance3D _instance = null!;
    private MultiMesh _multiMesh = null!;
    private SphereMesh _particleMesh = null!;
    private QuadMesh _sheetMesh = null!;
    private ShaderMaterial _material = null!;
    private float[] _buffer = System.Array.Empty<float>();
    private int _capacity;
    private int _lastRenderVersion = -1;
    private bool _useSheet;

    private int _sheetColumns = -1;
    private int _sheetRows = -1;
    private int _sheetFrames = -1;
    private int _sheetSpan = -1;
    private Texture2D? _sheetTexture;
    private bool _sheetBillboard;

    // null while using the built-in meshes
    private Mesh? _authoredMesh;
    private bool _authoredMeshLogged;

    // same resolution as MeshRendererHookBase, a MeshProvider gives the ArrayMesh its asset hook built and a procedural
    // mesh gives its own. null while an asset is still decoding is not an error, this re-runs every pass - xlinka
    private int _meshWaitPasses;
    private bool _meshWaitLogged;

    private void ReportMeshWait()
    {
        if (_meshWaitLogged || Owner.ParticleMeshAsset.Target == null)
            return;
        if (++_meshWaitPasses < 240)
            return;

        _meshWaitLogged = true;
        var provider = Owner.ParticleMeshAsset.Target;
        var asset = Owner.ParticleMeshAsset.Asset;
        LumoraLogger.Warn(
            $"ParticleSystemHook '{Owner.Slot?.SlotName.Value}': mesh assigned but never arrived - "
            + $"provider={provider.GetType().Name} refCount={provider.AssetReferenceCount} "
            + $"available={provider.IsAssetAvailable} asset={(asset == null ? "null" : asset.LoadState.ToString())} "
            + $"hook={(asset?.Hook?.GetType().Name ?? "null")}");
    }

    private Mesh? ResolveParticleMesh()
    {
        // imported mesh first, its the ref that drives a decode so if ones set the author meant it
        if (Owner.ParticleMeshAsset.Asset?.Hook is MeshAssetHook assetHook && assetHook.IsValid)
            return assetHook.GodotMesh;

        // else a procedural mesh component and the ArrayMesh its own hook made, same as MeshRendererHookBase
        if (Owner.ParticleMesh.Target is Lumora.Core.Components.Meshes.ProceduralMesh procedural
            && !procedural.IsDestroyed
            && procedural.Hook is MeshHook meshHook)
        {
            WatchMeshSource(meshHook);
            return meshHook.GodotMesh;
        }

        WatchMeshSource(null);
        return null;
    }

    // identical procedural meshes share one godot mesh and a changed one can move to another, the particle mesh
    // follows on the next apply - xlinka
    private MeshHook? _meshSource;

    private void WatchMeshSource(MeshHook? source)
    {
        if (ReferenceEquals(_meshSource, source))
            return;
        if (_meshSource != null)
            _meshSource.MeshReplaced -= OnMeshSourceReplaced;
        _meshSource = source;
        if (source != null)
            source.MeshReplaced += OnMeshSourceReplaced;
    }

    private void OnMeshSourceReplaced()
    {
        if (Owner is { IsDestroyed: false })
            Owner.MarkChangeDirty();
    }

    // kept apart from the built-in shader so a system with no material of its own is untouched
    private Material? _authoredMaterial;

    private void ApplyAuthoredMaterial()
    {
        if (_instance == null || !GodotObject.IsInstanceValid(_instance))
            return;

        var authored = Owner.Material.Asset?.GodotMaterial as Material;
        if (ReferenceEquals(authored, _authoredMaterial))
            return;

        _authoredMaterial = authored;
        _instance.MaterialOverride = authored ?? _material;
    }

    private StrandSurface? _trails;
    private StrandSurface? _ribbons;

    // one per bound renderer component, in the system's order. while any exist the built-in draw stays hidden
    private readonly List<IParticleDraw> _draws = new();
    private int _drawSetVersion = -1;
    private bool _builtinHidden;

    private ParticleLightArbiter? _lights;
    private OmniLight3D?[] _lightNodes = System.Array.Empty<OmniLight3D?>();
    private SpotLight3D?[] _spotNodes = System.Array.Empty<SpotLight3D?>();

    // World space = _processNode lifted out of the slot onto the world root times the simulation scale. _worldNode, a
    // child of it, sits on the world root alone and strands recorded in world go there - xlinka
    private bool _worldPlaced;
    private Transform3D _placed;
    private Node3D? _worldNode;
    private Aabb _simBounds;
    private bool _hasSimBounds;

    public static IHook<LumoraParticleSystem> Constructor() => new ParticleSystemHook();

    public override void Initialize()
    {
        base.Initialize();

        _processNode = new ParticleProcessNode(this) { Name = "ParticleSystem" };
        attachedNode.AddChild(_processNode);

        _particleMesh = new SphereMesh
        {
            Radius = 1.0f,
            Height = 2.0f,
            RadialSegments = 8,
            Rings = 4
        };

        _material = new ShaderMaterial();
        if (ResourceLoader.Exists(ShaderPath))
            _material.Shader = GD.Load<Shader>(ShaderPath);
        else
            LumoraLogger.Warn($"ParticleSystemHook: Particle shader not found at {ShaderPath}");

        _multiMesh = new MultiMesh { Mesh = _particleMesh };
        _instance = new MultiMeshInstance3D
        {
            Name = "ParticleMultiMesh",
            Multimesh = _multiMesh,
            MaterialOverride = _material,
            CastShadow = GeometryInstance3D.ShadowCastingSetting.Off
        };
        _processNode.AddChild(_instance);

        ApplyChanges();
        ParticleDrawDriver.Add(this);
    }

    // godot would still process the system's own node, the driver pulls only these
    internal bool Pullable => _processNode != null && GodotObject.IsInstanceValid(_processNode) && _processNode.CanProcess();

    public override void ApplyChanges()
    {
        if (_multiMesh == null || _instance == null)
            return;

        var renderQueue = System.Math.Clamp(Owner.RenderQueue.Value, -100, 10000);
        _material.RenderPriority = System.Math.Clamp(renderQueue, -128, 127);
        _instance.SortingOffset = renderQueue;
        ShowBuiltin(Owner.RenderParticles.Value && Owner.Enabled.Value && (Owner.Slot?.IsActive ?? false)
                    && Owner.RendererCount == 0);
        ApplyBlendMode();
        ApplyAuthoredMaterial();
        _material.SetShaderParameter("emission_strength", Owner.EmissionStrength.Value);
        if (_worldPlaced)
            _hasSimBounds = false;
        else
            ApplyBounds();
        ApplyLodRange();
        ApplyLightFade();
    }

    // only stops drawing, ParticleSystem.IsBeyondViewDistance stops stepping at the same distance
    // both must measure the same number or a system fades back in on a frozen buffer, grim -xlinka
    private LodVisibilityRange _lodRange = LodVisibilityRange.Unbounded;

    public void SetLodVisibilityRange(in LodVisibilityRange range)
    {
        if (_lodRange.Equals(range))
            return;
        _lodRange = range;
        ApplyLodRange();
    }

    private void ApplyLodRange()
    {
        if (Owner == null || _instance == null || !GodotObject.IsInstanceValid(_instance))
            return;

        var range = EffectiveRange();
        range.ApplyTo(_instance);
        _trails?.ApplyLodRange(in range);
        _ribbons?.ApplyLodRange(in range);
        for (int i = 0; i < _draws.Count; i++)
            _draws[i].ApplyLodRange(in range);
    }

    private LodVisibilityRange EffectiveRange()
    {
        float distance = System.Math.Max(0f, Owner.MaxViewDistance.Value);
        var own = LodVisibilityRange.To(
            distance,
            distance > 0f ? LumoraParticleSystem.ViewDistanceFadeMargin : 0f);
        return LodVisibilityRange.Tightest(in _lodRange, in own);
    }

    private void ApplyBounds()
    {
        // generous custom AABB. particles sim engine-side in slot-local space, extents plus travel headroom stop
        // godot culling a system whose origin is off screen - xlinka
        var extents = Owner.EmitterExtents.Value;
        float height = System.Math.Max(Owner.InitialSpeed.Value * Owner.Lifetime.Value * 1.8f, 1f);
        float pad = System.Math.Max(System.Math.Max(extents.x, extents.z), 1f);
        _instance.CustomAabb = new Aabb(
            new Vector3(-pad, -height, -pad),
            new Vector3(pad * 2f, height * 2f, pad * 2f));
    }

    // world space, the node sits at the world origin so a box around the slot means nothing
    // uses the particles own bounds grown a quarter, kept till they leave it or shrink to an eighth - xlinka
    private void ApplySimulationBounds()
    {
        if (!Owner.TryGetSimulationBounds(out var min, out var max))
            return;
        var bounds = new Aabb(new Vector3(min.x, min.y, min.z), new Vector3(max.x - min.x, max.y - min.y, max.z - min.z));
        if (_hasSimBounds && _simBounds.Encloses(bounds) && !(_simBounds.Volume > bounds.Volume * 8f + 1e-6f))
            return;
        float largest = System.Math.Max(bounds.Size.X, System.Math.Max(bounds.Size.Y, bounds.Size.Z));
        float meshReach = _authoredMesh != null ? MeshReach(_authoredMesh) : 1f;
        _simBounds = bounds.Grow(0.25f * largest + 0.5f * meshReach);
        _hasSimBounds = true;
        _instance.CustomAabb = _simBounds;
    }

    private static float MeshReach(Mesh mesh)
    {
        var aabb = mesh.GetAabb();
        var a = aabb.Position;
        var b = aabb.End;
        float x = System.Math.Max(System.Math.Abs(a.X), System.Math.Abs(b.X));
        float y = System.Math.Max(System.Math.Abs(a.Y), System.Math.Abs(b.Y));
        float z = System.Math.Max(System.Math.Abs(a.Z), System.Math.Abs(b.Z));
        return System.Math.Max(1f, MathF.Sqrt(x * x + y * y + z * z));
    }

    // World space sits on a top level Node3D with the drawn world root transform and sim scale, keeping inherited
    // visibility, slot matrices can be a frame apart. System space stays at identity under the slot - xlinka
    private void ApplySpace()
    {
        if (!Owner.IsWorldSpace)
        {
            if (!_worldPlaced)
                return;
            _worldPlaced = false;
            _processNode.TopLevel = false;
            _processNode.Transform = Transform3D.Identity;
            _hasSimBounds = false;
            ApplyBounds();
            return;
        }

        var root = WorldRootTransform();
        float scale = Owner.SimulationScale;
        var placed = new Transform3D(root.Basis * Basis.FromScale(new Vector3(scale, scale, scale)), root.Origin);
        if (!_worldPlaced)
        {
            _worldPlaced = true;
            _processNode.TopLevel = true;
            _hasSimBounds = false;
        }
        else if (placed == _placed)
        {
            return;
        }
        _placed = placed;
        _processNode.GlobalTransform = placed;
    }

    private Transform3D WorldRootTransform()
    {
        var root = (Owner.World?.Hook as WorldHook)?.WorldRoot;
        return root != null && GodotObject.IsInstanceValid(root) ? ParticleDrawDriver.RootTransform(root) : Transform3D.Identity;
    }

    private Node3D WorldNode()
    {
        if (_worldNode == null || !GodotObject.IsInstanceValid(_worldNode))
        {
            _worldNode = new Node3D { Name = "ParticleWorld", TopLevel = true };
            _processNode.AddChild(_worldNode);
        }
        var root = WorldRootTransform();
        if (_worldNode.GlobalTransform != root)
            _worldNode.GlobalTransform = root;
        return _worldNode;
    }

    public override void Destroy(bool destroyingWorld)
    {
        ParticleDrawDriver.Remove(this);
        WatchMeshSource(null);
        if (!destroyingWorld)
        {
            _trails?.Dispose();
            _ribbons?.Dispose();
            for (int i = 0; i < _draws.Count; i++)
                _draws[i].Dispose();
            if (_processNode != null && GodotObject.IsInstanceValid(_processNode))
                _processNode.QueueFree();
        }
        _trails = null;
        _ribbons = null;
        _draws.Clear();
        _lights = null;
        _lightNodes = System.Array.Empty<OmniLight3D?>();
        _spotNodes = System.Array.Empty<SpotLight3D?>();
        _worldNode = null;
        base.Destroy(destroyingWorld);
    }

    internal void PullRender(float delta)
    {
        if (Owner == null || Owner.IsDestroyed || _multiMesh == null)
            return;

        ApplySpace();

        // visibility range only hides the mesh, a promoted light has no range and the simulation stops publishing out
        // here, so both get set separately - xlinka
        bool visible = Owner.RenderParticles.Value && Owner.Enabled.Value && (Owner.Slot?.IsActive ?? false) && !Owner.IsBeyondViewDistance();

        if (Owner.RendererCount > 0)
        {
            HideBuiltin();
            PullRenderers(visible);
        }
        else
        {
            if (_draws.Count > 0 || _builtinHidden)
                RestoreBuiltin();
            PullInstances();
        }
        PullStrands(visible);
        PullLights(delta, visible);
    }

    private void HideBuiltin()
    {
        _builtinHidden = true;
        ShowBuiltin(false);
    }

    // the built-in draw's visibility as last set, so a frame that changes nothing asks godot nothing
    private bool? _builtinShown;

    private void ShowBuiltin(bool show)
    {
        if (_builtinShown == show)
            return;
        _builtinShown = show;
        _instance.Visible = show;
    }

    // back to the built-in draw exactly as it was, same visibility rule as ApplyChanges, buffer rebuilt on the next pull
    private void RestoreBuiltin()
    {
        for (int i = 0; i < _draws.Count; i++)
            _draws[i].Dispose();
        _draws.Clear();
        _drawSetVersion = -1;
        _builtinHidden = false;
        _lastRenderVersion = -1;
        ShowBuiltin(Owner.RenderParticles.Value && Owner.Enabled.Value && (Owner.Slot?.IsActive ?? false));
    }

    // a world still loading in the background is never pulled, so every draw and its shader used to be made in the
    // frame it showed, all of them compiling on main at once. each renderer set gets its draws and looks here instead
    // while the join gate still holds the world - xlinka
    private int _primedSet = -1;
    private int _primeTries;

    internal void Prime()
    {
        if (Owner == null || Owner.IsDestroyed || _primedSet == Owner.RendererSetVersion || Owner.RendererCount == 0
            || !Owner.RenderParticles.Value || !Owner.Enabled.Value || Owner.Slot is not { IsActive: true }
            || _multiMesh == null || _processNode == null || !GodotObject.IsInstanceValid(_processNode) || !_processNode.IsInsideTree())
            return;
        SyncDraws();
        var space = DrawSpace();
        int queue = System.Math.Clamp(Owner.RenderQueue.Value, -100, 10000);
        bool done = true;
        for (int i = 0; i < _draws.Count; i++)
            done &= _draws[i].Prime(Owner, in space, queue, i);
        // a mesh that never arrives stops being waited for, the first pull sets it up as it always did - xlinka
        if (done || ++_primeTries > 600)
        {
            _primedSet = Owner.RendererSetVersion;
            _primeTries = 0;
        }
    }

    private ParticleDrawSpace DrawSpace()
    {
        var transform = _processNode.GlobalTransform;
        var basis = transform.Basis;
        return ParticleDrawSpace.From(
            new float3(basis.X.X, basis.X.Y, basis.X.Z),
            new float3(basis.Y.X, basis.Y.Y, basis.Y.Z),
            new float3(basis.Z.X, basis.Z.Y, basis.Z.Z),
            new float3(transform.Origin.X, transform.Origin.Y, transform.Origin.Z));
    }

    private void PullRenderers(bool visible)
    {
        SyncDraws();

        var space = DrawSpace();
        var view = CameraView();
        int queue = System.Math.Clamp(Owner.RenderQueue.Value, -100, 10000);

        for (int i = 0; i < _draws.Count; i++)
            _draws[i].Update(Owner, visible, in space, in view, queue, i);
    }

    private readonly List<IParticleDraw> _drawScratch = new();

    // only when a renderer joins or leaves, draws follow the systems order and a kept renderer keeps its draw
    private void SyncDraws()
    {
        if (_drawSetVersion == Owner.RendererSetVersion)
            return;
        _drawSetVersion = Owner.RendererSetVersion;

        var range = EffectiveRange();
        _drawScratch.Clear();
        for (int r = 0; r < Owner.RendererCount; r++)
        {
            var renderer = Owner.GetRenderer(r);
            IParticleDraw? draw = null;
            for (int i = 0; i < _draws.Count; i++)
            {
                if (ReferenceEquals(_draws[i].Renderer, renderer))
                {
                    draw = _draws[i];
                    _draws.RemoveAt(i);
                    break;
                }
            }
            if (draw == null)
            {
                draw = renderer is Lumora.Core.Components.ParticlePointRenderer
                    ? new ParticlePointDraw(_processNode, renderer)
                    : new ParticleRendererDraw(_processNode, renderer);
                draw.ApplyLodRange(in range);
            }
            _drawScratch.Add(draw);
        }

        for (int i = 0; i < _draws.Count; i++)
            _draws[i].Dispose();
        _draws.Clear();
        _draws.AddRange(_drawScratch);
        _drawScratch.Clear();
    }

    // world space, head centre in VR. the shader faces quads by the main camera so this has to agree with it
    // read once a frame for every system on the same view, see ParticleDrawDriver.ViewOf - xlinka
    private ParticleView CameraView()
    {
        if (_processNode == null || !GodotObject.IsInstanceValid(_processNode) || !_processNode.IsInsideTree())
            return ParticleView.None;
        return ParticleDrawDriver.ViewOf(_processNode.GetViewport());
    }

    internal static ParticleView ReadView(Viewport? viewport)
    {
        var camera = viewport?.GetCamera3D();
        if (camera == null || !GodotObject.IsInstanceValid(camera))
            return ParticleView.None;
        var t = camera.GlobalTransform;
        var b = t.Basis.Orthonormalized();
        return ParticleView.Looking(
            new float3(t.Origin.X, t.Origin.Y, t.Origin.Z),
            new float3(b.X.X, b.X.Y, b.X.Z),
            new float3(b.Y.X, b.Y.Y, b.Y.Z),
            new float3(b.Z.X, b.Z.Y, b.Z.Z));
    }

    private void PullInstances()
    {
        bool wantSheet = Owner.HasFlipbook;
        if (wantSheet != _useSheet)
        {
            // custom data changes the instance stride so rebuild the buffer and MultiMesh allocation, cant resize, cheers godot
            _useSheet = wantSheet;
            _capacity = 0;
            _lastRenderVersion = -1;
        }
        ApplySheet(wantSheet);

        if (Owner.RenderVersion == _lastRenderVersion)
            return;
        _lastRenderVersion = Owner.RenderVersion;

        var positions = Owner.RenderPositions;
        var sizes = Owner.RenderSizes;
        var colors = Owner.RenderColors;
        int count = Owner.ParticleCount;
        if (positions == null || count <= 0)
        {
            _multiMesh.VisibleInstanceCount = 0;
            return;
        }

        int stride = _useSheet ? SheetStride : InstanceStride;
        if (_capacity < count)
        {
            _capacity = count;
            _multiMesh.InstanceCount = 0;
            _multiMesh.TransformFormat = MultiMesh.TransformFormatEnum.Transform3D;
            _multiMesh.UseColors = true;
            _multiMesh.UseCustomData = _useSheet;
            _multiMesh.InstanceCount = _capacity;
            _buffer = new float[_capacity * stride];
        }

        if (Owner.HasRotations)
            WriteRotatedInstances(positions, sizes, colors, Owner.RenderRotations, count, stride);
        else
            WriteAxisAlignedInstances(positions, sizes, colors, count, stride);

        if (_useSheet)
            WriteSheetFrames(count, stride);

        for (int i = count; i < _capacity; i++)
            System.Array.Clear(_buffer, i * stride, stride);

        _multiMesh.Buffer = _buffer;
        _multiMesh.VisibleInstanceCount = count;
        if (_worldPlaced)
            ApplySimulationBounds();
    }

    private void WriteAxisAlignedInstances(float3[] positions, float3[] sizes, colorHDR[] colors, int count, int stride)
    {
        for (int i = 0; i < count; i++)
        {
            int o = i * stride;
            var p = positions[i];
            var s = sizes[i];
            // row-major 3x4, per-axis scale on the diagonal, position in the 4th column
            _buffer[o + 0] = s.x; _buffer[o + 1] = 0f; _buffer[o + 2] = 0f; _buffer[o + 3] = p.x;
            _buffer[o + 4] = 0f; _buffer[o + 5] = s.y; _buffer[o + 6] = 0f; _buffer[o + 7] = p.y;
            _buffer[o + 8] = 0f; _buffer[o + 9] = 0f; _buffer[o + 10] = s.z; _buffer[o + 11] = p.z;
            var c = colors[i];
            _buffer[o + 12] = c.r;
            _buffer[o + 13] = c.g;
            _buffer[o + 14] = c.b;
            _buffer[o + 15] = c.a;
        }
    }

    private void WriteRotatedInstances(float3[] positions, float3[] sizes, colorHDR[] colors, floatQ[] rotations, int count, int stride)
    {
        for (int i = 0; i < count; i++)
        {
            int o = i * stride;
            var p = positions[i];
            var s = sizes[i];
            var q = rotations[i];

            // basis columns straight from the quaternion, each scaled by its own axis size
            float xx = q.x * q.x, yy = q.y * q.y, zz = q.z * q.z;
            float xy = q.x * q.y, xz = q.x * q.z, yz = q.y * q.z;
            float wx = q.w * q.x, wy = q.w * q.y, wz = q.w * q.z;

            float m00 = (1f - 2f * (yy + zz)) * s.x;
            float m10 = (2f * (xy + wz)) * s.x;
            float m20 = (2f * (xz - wy)) * s.x;
            float m01 = (2f * (xy - wz)) * s.y;
            float m11 = (1f - 2f * (xx + zz)) * s.y;
            float m21 = (2f * (yz + wx)) * s.y;
            float m02 = (2f * (xz + wy)) * s.z;
            float m12 = (2f * (yz - wx)) * s.z;
            float m22 = (1f - 2f * (xx + yy)) * s.z;

            _buffer[o + 0] = m00; _buffer[o + 1] = m01; _buffer[o + 2] = m02; _buffer[o + 3] = p.x;
            _buffer[o + 4] = m10; _buffer[o + 5] = m11; _buffer[o + 6] = m12; _buffer[o + 7] = p.y;
            _buffer[o + 8] = m20; _buffer[o + 9] = m21; _buffer[o + 10] = m22; _buffer[o + 11] = p.z;
            var c = colors[i];
            _buffer[o + 12] = c.r;
            _buffer[o + 13] = c.g;
            _buffer[o + 14] = c.b;
            _buffer[o + 15] = c.a;
        }
    }

    private void WriteSheetFrames(int count, int stride)
    {
        var frames = Owner.RenderFrames;
        int frameCount = Owner.FlipbookFrameCount;
        int available = frames?.Length ?? 0;

        for (int i = 0; i < count; i++)
        {
            int o = i * stride;
            float frame = i < available ? frames![i] : 0f;
            _buffer[o + 16] = FlipbookAtlas.Pack(frame, frameCount);
            _buffer[o + 17] = 0f;
            _buffer[o + 18] = 0f;
            _buffer[o + 19] = 0f;
        }
    }

    private void ApplySheet(bool wantSheet)
    {
        int columns = wantSheet ? Owner.FlipbookColumns : 1;
        int rows = wantSheet ? Owner.FlipbookRows : 1;
        int frames = wantSheet ? Owner.FlipbookFrameCount : 1;
        int span = wantSheet ? Owner.FlipbookWrapSpan : 1;

        Texture2D? texture = null;
        if (Owner.Texture.Target?.Asset?.Hook is IGodotTexture hook && hook.IsValid)
            texture = hook.GodotTexture2D;

        var authoredMesh = ResolveParticleMesh();
        if (authoredMesh == null)
            ReportMeshWait();
        if (authoredMesh != null)
        {
            if (!ReferenceEquals(_authoredMesh, authoredMesh))
            {
                _authoredMesh = authoredMesh;
                _multiMesh.Mesh = authoredMesh;
                _sheetTexture = null;   // force the uniforms below to re-push for the new mesh

                if (!_authoredMeshLogged)
                {
                    _authoredMeshLogged = true;
                    // built-in meshes are 2 units across and the instance multiplies by particle size. authored
                    // meshes carry any size -xlinka
                    var aabb = authoredMesh.GetAabb();
                    var sizes = Owner.RenderSizes;
                    string firstSize = sizes != null && sizes.Length > 0
                        ? $"{sizes[0].x:F3},{sizes[0].y:F3},{sizes[0].z:F3}"
                        : "none yet";

                    // sim colour and whether the material reads it. white particles mean either the sim never got a
                    // colour or the material ignores it, opposite fixes -xlinka
                    var cols = Owner.RenderColors;
                    string firstColor = cols != null && cols.Length > 0
                        ? $"{cols[0].r:F2},{cols[0].g:F2},{cols[0].b:F2},{cols[0].a:F2}"
                        : "none yet";
                    string readsColor = "n/a";
                    if (Owner.Material.Asset?.GodotMaterial is ShaderMaterial shaderMat)
                    {
                        var flag = shaderMat.GetShaderParameter("use_vertex_color");
                        readsColor = flag.VariantType == Variant.Type.Nil ? "no such uniform" : flag.ToString();
                    }
                    LumoraLogger.Debug($"ParticleSystemHook '{Owner.Slot?.SlotName.Value}': drawing authored mesh "
                                   + $"({authoredMesh.GetSurfaceCount()} surface(s)) "
                                   + $"aabb={aabb.Size.X:F3}x{aabb.Size.Y:F3}x{aabb.Size.Z:F3} "
                                   + $"particleSize=({firstSize}) slotScale={Owner.Slot?.GlobalScale.x:F3} "
                                   + $"slotActive={Owner.Slot?.IsActive} visible={_instance?.Visible} "
                                   + $"color=({firstColor}) useVertexColor={readsColor} material="
                                   + $"{(Owner.Material.Asset?.GodotMaterial != null ? "authored" : "engine shader")}");
                }
            }
        }
        else if (_authoredMesh != null)
        {
            _authoredMesh = null;
            _sheetTexture = null;
        }

        bool useQuad = wantSheet || texture != null;
        bool billboard = useQuad && !Owner.HasRotations;

        if (columns == _sheetColumns && rows == _sheetRows && frames == _sheetFrames && span == _sheetSpan
            && ReferenceEquals(texture, _sheetTexture) && billboard == _sheetBillboard)
            return;

        _sheetColumns = columns;
        _sheetRows = rows;
        _sheetFrames = frames;
        _sheetSpan = span;
        _sheetTexture = texture;
        _sheetBillboard = billboard;

        if (_authoredMesh != null)
        {
            _multiMesh.Mesh = _authoredMesh;
        }
        else if (useQuad)
        {
            _sheetMesh ??= new QuadMesh { Size = new Vector2(2f, 2f) };
            _multiMesh.Mesh = _sheetMesh;
        }
        else
        {
            _multiMesh.Mesh = _particleMesh;
        }

        _material.SetShaderParameter("flipbook_texture", texture!);
        _material.SetShaderParameter("flipbook_sheet",
            new Vector4(columns, rows, frames, texture != null ? 1f : 0f));
        _material.SetShaderParameter("sheet_billboard", billboard);
        _material.SetShaderParameter("flipbook_span", (float)span);
    }

    private void PullStrands(bool visible)
    {
        var trails = Owner.TrailStrands;
        var ribbons = Owner.RibbonStrands;
        if (trails == null && ribbons == null && _trails == null && _ribbons == null)
            return;

        var trailsLook = Owner.TrailsLook;
        var ribbonsLook = Owner.RibbonsLook;
        UpdateStrand(ref _trails, trails, "ParticleTrails", visible,
            trailsLook?.Material.Asset?.GodotMaterial as Material, trailsLook?.BuildNormals.Value ?? false);
        UpdateStrand(ref _ribbons, ribbons, "ParticleRibbons", visible,
            ribbonsLook?.Material.Asset?.GodotMaterial as Material, ribbonsLook?.BuildNormals.Value ?? false);
    }

    // strands in simulation space ride _processNode with the particles, strands recorded in world sit on the world root
    private void UpdateStrand(ref StrandSurface? surface, ParticleStrandOutput? output, string name, bool visible,
        Material? authored, bool lighting)
    {
        if (output == null)
        {
            surface?.Dispose();
            surface = null;
            return;
        }

        Node3D parent = output.InWorld ? WorldNode() : _processNode;
        if (surface != null && !ReferenceEquals(surface.Parent, parent))
        {
            surface.Dispose();
            surface = null;
        }

        if (surface == null)
        {
            surface = new StrandSurface(parent, name);
            var range = EffectiveRange();
            surface.ApplyLodRange(in range);
        }

        surface.ApplyMaterial(Owner.EmissionStrength.Value, Owner.RenderQueue.Value, Owner.StrandTexture.Target);
        surface.ApplyAuthored(authored, lighting);
        surface.Visible = visible;
        if (!visible)
            return;

        var parameters = StrandGeometryParams.From(output);
        var view = ViewPosition(parent);
        surface.Rebuild(
            output.Positions,
            output.Colors,
            output.Widths,
            output.PointCount,
            output.Strands,
            output.StrandCount,
            in parameters,
            in view,
            output.Version);
    }

    // the camera in the strand node's own space
    private static float3 ViewPosition(Node3D node)
    {
        if (node == null || !GodotObject.IsInstanceValid(node) || !node.IsInsideTree())
            return float3.Zero;

        var camera = node.GetViewport()?.GetCamera3D();
        if (camera == null || !GodotObject.IsInstanceValid(camera))
            return float3.Zero;

        // scaled to zero to hide it, no inverse and nothing visible to face the camera
        var transform = node.GlobalTransform;
        if (transform.Basis.Determinant() == 0f)
            return float3.Zero;

        var local = transform.AffineInverse() * camera.GlobalPosition;
        return new float3(local.X, local.Y, local.Z);
    }

    private void PullLights(float delta, bool visible)
    {
        // as many as the system asks for, the module stops at its own limit
        int budget = Owner.MaxLightCandidates;
        if (budget <= 0 && _lights == null)
            return;

        _lights ??= new ParticleLightArbiter();
        _lights.Update(Owner.LightCandidates, Owner.LightCandidateCount, budget, delta, visible);
        ApplyLights();
    }

    // undo the sim parent scale on each light and scale its range instead, cause of course godot ignores node
    // scale when shading lights - xlinka
    private void ApplyLights()
    {
        var arbiter = _lights;
        if (arbiter == null || _processNode == null || !GodotObject.IsInstanceValid(_processNode))
            return;

        Node3D parent = _processNode;
        var frame = parent.GlobalTransform.Basis;
        var bx = new float3(frame.X.X, frame.X.Y, frame.X.Z);
        var by = new float3(frame.Y.X, frame.Y.Y, frame.Y.Z);
        var bz = new float3(frame.Z.X, frame.Z.Y, frame.Z.Z);

        if (_lightNodes.Length < arbiter.Capacity)
        {
            System.Array.Resize(ref _lightNodes, arbiter.Capacity);
            System.Array.Resize(ref _spotNodes, arbiter.Capacity);
        }

        for (int i = 0; i < arbiter.Capacity; i++)
        {
            bool lit = arbiter.IsLit(i);
            ref var light = ref arbiter.Lights[i];
            bool spot = lit && light.Kind == ParticleLightKind.Spot;
            float3 x = default, y = default, z = default;
            float rangeScale = 0f;
            if (lit && !ParticleLightArbiter.PlaceUnder(in bx, in by, in bz, spot, in light.Direction, out x, out y, out z, out rangeScale))
                lit = spot = false;
            var omni = _lightNodes[i];
            var cone = _spotNodes[i];
            if ((!lit || spot) && omni != null && GodotObject.IsInstanceValid(omni))
                omni.Visible = false;
            if ((!lit || !spot) && cone != null && GodotObject.IsInstanceValid(cone))
                cone.Visible = false;
            if (!lit)
                continue;

            var place = new Transform3D(
                new Basis(new Vector3(x.x, x.y, x.z), new Vector3(y.x, y.y, y.z), new Vector3(z.x, z.y, z.z)),
                new Vector3(light.Position.x, light.Position.y, light.Position.z));
            float range = System.Math.Max(0.01f, light.Range * rangeScale);
            Light3D node;
            if (spot)
            {
                if (cone == null || !GodotObject.IsInstanceValid(cone))
                {
                    cone = new SpotLight3D { Name = $"ParticleSpotLight{i}", ShadowEnabled = false };
                    ApplyLightFade(cone);
                    parent.AddChild(cone);
                    _spotNodes[i] = cone;
                }
                cone.Transform = place;
                cone.SpotRange = range;
                cone.SpotAngle = System.Math.Clamp(light.SpotAngle, 0f, 180f);
                node = cone;
            }
            else
            {
                if (omni == null || !GodotObject.IsInstanceValid(omni))
                {
                    omni = new OmniLight3D { Name = $"ParticleLight{i}", ShadowEnabled = false };
                    ApplyLightFade(omni);
                    parent.AddChild(omni);
                    _lightNodes[i] = omni;
                }
                omni.Transform = place;
                omni.OmniRange = range;
                node = omni;
            }

            node.LightColor = new Color(light.Color.r, light.Color.g, light.Color.b, 1f);
            node.LightEnergy = light.Intensity * light.Ramp;
            node.Visible = true;
        }
    }

    private void ApplyLightFade()
    {
        for (int i = 0; i < _lightNodes.Length; i++)
        {
            var node = _lightNodes[i];
            if (node != null && GodotObject.IsInstanceValid(node))
                ApplyLightFade(node);
        }
        for (int i = 0; i < _spotNodes.Length; i++)
        {
            var node = _spotNodes[i];
            if (node != null && GodotObject.IsInstanceValid(node))
                ApplyLightFade(node);
        }
    }

    private void ApplyLightFade(Light3D node)
    {
        float distance = System.Math.Max(0f, Owner.MaxViewDistance.Value);
        if (distance <= 0f)
        {
            node.DistanceFadeEnabled = false;
            return;
        }

        node.DistanceFadeEnabled = true;
        node.DistanceFadeBegin = System.Math.Max(0f, distance - LumoraParticleSystem.ViewDistanceFadeMargin);
        node.DistanceFadeLength = LumoraParticleSystem.ViewDistanceFadeMargin;
    }

    // visibility only propagates through Node3D ancestors, a plain Node leaves background world particles showing
    // ParticleDrawDriver pulls every system in one pass, this node only carries the draws - xlinka
    private sealed partial class ParticleProcessNode : Node3D
    {
        private readonly ParticleSystemHook _hook;
        public ParticleProcessNode(ParticleSystemHook hook) => _hook = hook;
        public ParticleProcessNode() => _hook = null!;
    }
}
