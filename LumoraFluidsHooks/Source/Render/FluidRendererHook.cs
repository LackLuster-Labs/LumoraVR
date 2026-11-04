// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using Godot;
using Lumora.Core;
using Lumora.Core.Assets;
using Lumora.Core.Math;
using Lumora.Godot.Helpers;
using Lumora.Godot.Hooks;

namespace Lumora.Fluids.Hooks;

// godot never sees the compute writes so the bounds get set by hand
// custom AABB re-set at the moving-shadow rate under a shadow-casting light or spot and omni shadows go stale, of course -xlinka
[ImplementableHook(typeof(FluidRenderer))]
public sealed class FluidRendererHook : ComponentHook<FluidRenderer>, ILodRangeTarget
{
    // m
    public const float NearEyeRadius = 0.15f;
    // s between looks at a view-only renderer's ledger
    public const double LedgerCheckInterval = 0.25;

    private static readonly Dictionary<World, List<FluidRendererHook>> _byWorld = new();
    private static readonly List<FluidRendererHook> _viewOnly = new();
    private static bool _viewOnlyTicking;
    private static bool _watchingPath;
    private static FluidGpuPath _drawPath = FluidGpuPath.Pending;

    private MeshInstance3D? _node;
    // eyes-only twin, a raw instance of the same mesh, owned here and freed before the mesh
    private Rid _nearInstance;
    private bool _nearVisible;
    private Transform3D _nearTransform;
    private FluidSurfaceBuffers? _surfaces;
    private FluidSurfacePass? _pass;
    private FluidViewOnlyBlobs? _blobs;
    private FluidAirBubbles? _air;
    private bool _airCreationFailed;
    private bool _lastAirEnabled;
    private float _lastAirAmount = float.NaN;
    private ShaderMaterial? _edge;
    private ShaderMaterial? _nearEdge;
    private ShaderMaterial? _nearBulk;
    private ShaderMaterial? _blobMaterial;
    private global::Godot.Material? _bulk;
    private FluidMaterial? _edgeSource;
    private FluidGpuTier _tier;
    private LodVisibilityRange _lod = LodVisibilityRange.Unbounded;
    private Aabb _bounds = new(new Vector3(-1, -1, -1), new Vector3(2, 2, 2));
    private double _boundsSetAt = double.NegativeInfinity;
    private int _edgeRefresh;
    private uint _layers = RenderHelper.PUBLIC_LAYER;
    private bool _near;
    private readonly uint[] _hidden = new uint[8];
    private World? _world;
    private ulong _cellsHash;
    private double _cellsCheckedAt = double.NegativeInfinity;
    private bool _materialAsked;
    private int _automaticTriangles;
    private int _automaticFields;
    private int _automaticTubeVertices;
    private uint[]? _surfaceCounts;
    private bool _readingCounts;
    private bool _destroying;
    private int _countsFrame;
    private bool _capacityFailed;
    private bool _retryCapacity;

    public FluidSurfaceBuffers? Surfaces => _surfaces;

    public FluidSurfacePass? Pass => _pass;

    // view-only path blobs, written from the system's ledger cells
    public FluidViewOnlyBlobs? ViewOnlyBlobs => _blobs;

    public bool NearEye => _near;

    public MeshInstance3D? SurfaceNode => _node;

    // whether the eyes-only twin is drawn, and the bands it's on
    public bool NearEyeVisible => _nearVisible;

    public uint NearEyeLayers => (uint)RenderHelper.EYES_ONLY_LAYER;

    public Aabb Bounds => _bounds;

    public override void Initialize()
    {
        base.Initialize();
        FluidGodotStart.EnsureStarted();
        if (!_watchingPath)
        {
            _watchingPath = true;
            _drawPath = FluidGpu.DrawPath;
            RenderingServer.FramePreDraw += WatchDrawPath;
        }
        _world = Owner.World;
        if (_world != null)
        {
            if (!_byWorld.TryGetValue(_world, out var list))
                _byWorld[_world] = list = new List<FluidRendererHook>();
            list.Add(this);
        }
    }

    public static IReadOnlyList<FluidRendererHook> InWorld(World world)
        => _byWorld.TryGetValue(world, out var list) ? list : Array.Empty<FluidRendererHook>();

    private static FluidGpuTier CurrentTier() => FluidGpu.Current?.Tier ?? FluidGpuTier.None;

    // actual particle spacing on this machine's tier, the device sets it before every record
    // the system's own Spacing field is 0 unless set by hand
    private float Spacing()
    {
        var system = Owner.System.Target;
        var tier = _world != null ? FluidSpace.Find(_world)?.Tier ?? CurrentTier() : CurrentTier();
        float spacing = system != null && !system.IsDestroyed ? system.SpacingOn(tier) : 0f;
        return spacing > 0f && float.IsFinite(spacing) ? spacing : FluidSystem.DefaultSpacing;
    }

    // s of trail behind a fast particle, this world's frame time at least 1/90, so a stream laid a packet per frame
    // closes up at any frame rate. see FluidSurfacePass.TrailTime
    public const float TrailMinTime = 1f / 90f;
    public const float TrailMaxTime = 1f / 30f;

    private FluidSurfaceCapacity CapacityFor(FluidGpuTier tier)
    {
        var c = FluidSurfaceCapacity.For(tier);
        int budget = Owner.TriangleBudget.Value > 0 ? Owner.TriangleBudget.Value : Math.Max(c.BulkTriangles, _automaticTriangles);
        int sides = Owner.StrandSides.Value > 0 ? Owner.StrandSides.Value : c.TubeSides;
        float cell = Owner.CellScale.Value > 0f ? Owner.CellScale.Value : c.CellScale;
        int fields = Owner.SurfaceWorkLimit.Value > 0 ? Owner.SurfaceWorkLimit.Value : Math.Max(c.FieldSlots, _automaticFields);
        budget = Math.Clamp(budget, 64, int.MaxValue / 64);
        fields = Math.Clamp(fields, 1, int.MaxValue / (FluidSurfacePass.Cells * 16));
        sides = Math.Clamp(sides, 3, 64);
        int tubes = Math.Clamp(Math.Max(c.TubeVertices, _automaticTubeVertices), 1024, TubeVertexLimit());
        return new FluidSurfaceCapacity(budget, cell, sides, c.Strands, c.RadiusFloor, c.Spray, c.Smoothing, fields, c.TubeSegments, tubes);
    }

    // tail clears one quad per thread, so use the real dispatch and index-buffer address limits -xlinka
    private static int TubeVertexLimit()
    {
        var rd = RenderingServer.GetRenderingDevice();
        ulong groups = rd?.LimitGet(RenderingDevice.Limit.MaxComputeWorkgroupCountX) ?? 65535;
        long threads = (long)Math.Min(groups, (ulong)int.MaxValue) * FluidLayout.GroupSize;
        return (int)Math.Min(threads, FluidSurfaceCapacity.MaxTubeVertices);
    }

    private void Ensure()
    {
        var path = FluidGpu.DrawPath;
        if (path == FluidGpuPath.ViewOnly && _surfaces != null)
            DropSurfaces();
        else if (path == FluidGpuPath.Gpu && _blobs != null)
            DropBlobs();
        if (path == FluidGpuPath.Gpu && _surfaces == null)
        {
            var rd = RenderingServer.GetRenderingDevice();
            var kernels = rd != null ? FluidSurfaceKernels.For(rd, out string error) : null;
            if (rd == null || kernels == null)
                return;
            _tier = CurrentTier();
            var capacity = CapacityFor(_tier);
            _surfaces = new FluidSurfaceBuffers(capacity);
            if (!_surfaces.LayoutOk)
                Lumora.Core.Logging.Logger.Warn($"Fluids: surface layout differs from FluidMeshLayout: {_surfaces.LayoutProblems}");
            _pass = new FluidSurfacePass(rd, kernels, _surfaces, capacity);
            _node = new MeshInstance3D { Name = "FluidSurface" };
            attachedNode.AddChild(_node);
            _node.SetBase(_surfaces.Mesh);
            _node.CustomAabb = _bounds;
            var scenario = attachedNode.GetWorld3D()?.Scenario ?? default;
            if (scenario.IsValid)
            {
                _nearInstance = RenderingServer.InstanceCreate2(_surfaces.Mesh, scenario);
                RenderingServer.InstanceSetLayerMask(_nearInstance, (uint)RenderHelper.EYES_ONLY_LAYER);
                RenderingServer.InstanceSetCustomAabb(_nearInstance, _bounds);
                RenderingServer.InstanceSetVisible(_nearInstance, false);
            }
        }
        else if (path == FluidGpuPath.ViewOnly && _blobs == null)
        {
            var scenario = attachedNode.GetWorld3D()?.Scenario ?? default;
            if (!scenario.IsValid)
                return;
            _blobs = new FluidViewOnlyBlobs(2048, 0, scenario, FluidRenderLayers.For(Owner.Slot, Owner.World), 0);
            _cellsHash = 0;
            _cellsCheckedAt = double.NegativeInfinity;
            _viewOnly.Add(this);
            if (!_viewOnlyTicking)
            {
                _viewOnlyTicking = true;
                RenderingServer.FramePreDraw += ViewOnlyTick;
            }
        }
    }

    public override void ApplyChanges()
    {
        if (attachedNode == null)
            return;
        Ensure();
        if (_lastAirEnabled != Owner.AirBubbles.Value || !_lastAirAmount.Equals(Owner.AirAmount.Value))
        {
            _lastAirEnabled = Owner.AirBubbles.Value;
            _lastAirAmount = Owner.AirAmount.Value;
            _airCreationFailed = false;
            _air?.Retry();
        }
        _air?.ApplyEnabled(Owner.Enabled && Owner.AirBubbles.Value && float.IsFinite(Owner.AirAmount.Value) && Owner.AirAmount.Value > 0f);
        _retryCapacity |= _capacityFailed;
        _capacityFailed = false;
        EnsureCapacity();
        _layers = FluidRenderLayers.For(Owner.Slot, Owner.World);
        bool visible = Owner.Enabled;
        var source = MaterialSource();
        if (_node != null && _surfaces != null && _pass != null)
        {
            _node.Visible = visible;
            var shadows = source?.CastShadows.Value == true ? GeometryInstance3D.ShadowCastingSetting.On : GeometryInstance3D.ShadowCastingSetting.Off;
            _node.CastShadow = shadows;
            if (_nearInstance.IsValid)
                RenderingServer.InstanceGeometrySetCastShadowsSetting(_nearInstance, (RenderingServer.ShadowCastingSetting)(long)shadows);
            ApplyLayers();
            _pass.Spacing = Spacing();
            _pass.CellScale = Owner.CellScale.Value > 0f ? Owner.CellScale.Value : _pass.Capacity.CellScale;
            _pass.Smoothing = Owner.Smoothing.Value;
            _pass.Strands = Owner.Strands.Value;
            _pass.Spray = Owner.Spray.Value;
            ApplyMaterials(source);
            ApplyRange();
        }
        if (_blobs != null)
        {
            _blobs.SetLayers(_layers);
            _blobs.SetVisible(visible && attachedNode.IsVisibleInTree());
            // blobs always use the cheap blob look in the FluidMaterial colours, the bulk material reads vertex data
            // the blob mesh doesn't have
            _blobMaterial ??= new ShaderMaterial { Shader = GD.Load<Shader>(FluidMaterial.BlobShader) };
            CopyLookValues(source, _blobMaterial);
            _blobs.SetMaterials(_blobMaterial.GetRid(), default);
            _cellsCheckedAt = double.NegativeInfinity;
        }
    }

    // renderer's own material, else a FluidMaterial next to it or next to its system
    private FluidMaterial? MaterialSource()
    {
        if (Owner.Material.Target is FluidMaterial own)
            return own;
        return Owner.Slot?.GetComponent<FluidMaterial>() ?? Owner.System.Target?.Slot?.GetComponent<FluidMaterial>();
    }

    private void ApplyMaterials(FluidMaterial? source)
    {
        if (_surfaces == null)
            return;
        MaterialAsset? bulkAsset = Owner.Material.Target != null ? Owner.Material.Asset : source?.Asset;
        _bulk = bulkAsset?.GodotMaterial as global::Godot.Material;
        if (_bulk != null)
            _surfaces.SetMaterial(FluidSurfaceBuffers.Bulk, _bulk.GetRid());
        _edge ??= new ShaderMaterial { Shader = GD.Load<Shader>(FluidMaterial.EdgeShader) };
        _edgeSource = source;
        CopyEdgeValues();
        _surfaces.SetMaterial(FluidSurfaceBuffers.Tubes, _edge.GetRid());
        _surfaces.SetMaterial(FluidSurfaceBuffers.Spray, _edge.GetRid());
        BuildNearMaterials();
    }

    // a FluidMaterial edit doesn't reach this hook, so the values are recopied now and then
    private void CopyEdgeValues()
    {
        if (_edge == null)
            return;
        CopyLookValues(_edgeSource, _edge);
        if (_pass != null)
            _edge.SetShaderParameter("tube_sides", (float)_pass.Capacity.TubeSides);
        if (_nearEdge != null)
        {
            CopyUniforms(_edge, _nearEdge);
            _nearEdge.SetShaderParameter("near_eye_radius", NearEyeRadius);
        }
        if (_nearBulk != null && _bulk is ShaderMaterial bulk)
            CopyUniforms(bulk, _nearBulk);
    }

    // twin materials, edge with its cut on, bulk look from its Near file
    // a bulk material the module doesnt ship has no Near file so the twin uses it as is, no cut, nothing lost
    private void BuildNearMaterials()
    {
        if (!_nearInstance.IsValid || _surfaces == null)
            return;
        _nearEdge ??= new ShaderMaterial { Shader = _edge?.Shader };
        string? nearPath = _bulk is ShaderMaterial { Shader: { } shader } ? FluidMaterial.NearVariantOf(shader.ResourcePath) : null;
        if (nearPath == null)
            _nearBulk = null;
        else if (_nearBulk?.Shader?.ResourcePath != nearPath)
            _nearBulk = new ShaderMaterial { Shader = GD.Load<Shader>(nearPath) };
        CopyEdgeValues();
        var instance = _nearInstance;
        var bulkRid = _nearBulk?.GetRid() ?? _bulk?.GetRid() ?? default;
        RenderingServer.InstanceSetSurfaceOverrideMaterial(instance, FluidSurfaceBuffers.Bulk, bulkRid);
        RenderingServer.InstanceSetSurfaceOverrideMaterial(instance, FluidSurfaceBuffers.Tubes, _nearEdge.GetRid());
        RenderingServer.InstanceSetSurfaceOverrideMaterial(instance, FluidSurfaceBuffers.Spray, _nearEdge.GetRid());
    }

    // copies FluidMaterial values by uniform name into a material this hook built from a shipped look
    // liquid spray, strands and view-only blobs use the clear look, liquid 1
    private static void CopyLookValues(FluidMaterial? m, ShaderMaterial to)
    {
        if (m == null)
            return;
        var t = m.Tint.Value;
        var a = m.ShaderAbsorption();
        var e = m.Emission.Value;
        to.SetShaderParameter("tint", new Color(t.r, t.g, t.b, t.a));
        to.SetShaderParameter("absorption", new Vector4(a.x, a.y, a.z, a.w));
        to.SetShaderParameter("liquid", m.Look.Value == FluidLook.Liquid ? 1f : 0f);
        to.SetShaderParameter("colour_depth", m.Look.Value == FluidLook.Liquid ? 12f : 6f);
        to.SetShaderParameter("gloss", m.ShaderGloss());
        to.SetShaderParameter("clearcoat", m.Clearcoat.Value);
        to.SetShaderParameter("transmission", m.Transmission.Value);
        to.SetShaderParameter("foam", m.Foam.Value);
        to.SetShaderParameter("emission", new Color(e.r, e.g, e.b, e.a));
    }

    private static void CopyUniforms(ShaderMaterial from, ShaderMaterial to)
    {
        if (from.Shader == null)
            return;
        foreach (var entry in from.Shader.GetShaderUniformList())
        {
            var name = entry.AsGodotDictionary()["name"].AsStringName();
            to.SetShaderParameter(name, from.GetShaderParameter(name));
        }
    }

    // normal bands, or near the eyes the mesh goes on the local head band, every view but the eyes, and the twin on
    // the eyes-only band
    // only fluid on the public band gets the twin, a selective or private band keeps its own
    private void ApplyLayers()
    {
        if (_node == null)
            return;
        bool twin = _near && (_layers & RenderHelper.PUBLIC_LAYER) != 0;
        _node.Layers = twin ? (_layers & ~(uint)RenderHelper.PUBLIC_LAYER) | (uint)RenderHelper.LOCAL_HEAD_LAYER : _layers;
        bool visible = twin && Owner.Enabled && _node.IsVisibleInTree();
        if (_nearInstance.IsValid && visible != _nearVisible)
        {
            _nearVisible = visible;
            if (visible)
                PlaceTwin();
            RenderingServer.InstanceSetVisible(_nearInstance, visible);
        }
    }

    // twin follows the mesh node, only while drawn
    private void PlaceTwin()
    {
        if (_node == null || !_nearInstance.IsValid)
            return;
        var t = _node.GlobalTransform;
        if (t == _nearTransform)
            return;
        _nearTransform = t;
        RenderingServer.InstanceSetTransform(_nearInstance, t);
    }

    private void ApplyRange()
    {
        if (_node == null)
            return;
        float viewDistance = Owner.System.Target?.MaxViewDistance.Value ?? 0f;
        var effective = LodVisibilityRange.Tightest(in _lod, LodVisibilityRange.To(viewDistance, 0f));
        effective.ApplyTo(_node);
        if (_nearInstance.IsValid)
            RenderingServer.InstanceGeometrySetVisibilityRange(_nearInstance, effective.Begin, effective.End, effective.BeginMargin, effective.EndMargin, RenderingServer.VisibilityRangeFadeMode.Disabled);
    }

    public void SetLodVisibilityRange(in LodVisibilityRange range)
    {
        _lod = range;
        ApplyRange();
    }

    public bool TryGetLargestDimension(out float size)
    {
        var s = _bounds.Size;
        size = Math.Max(s.X, Math.Max(s.Y, s.Z));
        return size > 0f;
    }

    // renderer-local bounds, FluidSystem.Bounds when set, else read-back bounds grown by vmax x 4 frames + 0.25 m
    // while the surface moves a shadow-casting light needs the AABB re-set to redraw its shadow, daft as hell, done
    // at the user's moving-shadow rate never faster
    public void SetBounds(Aabb localBounds, bool moving)
    {
        if (_node == null)
            return;
        bool changed = localBounds != _bounds;
        _bounds = localBounds;
        double now = _world?.Time.TotalTime ?? 0.0;
        int rate = EngineSettings.MovingShadowRate;
        double interval = rate <= 0 ? 0.0 : 1.0 / rate;
        bool shadowDue = moving && _node.CastShadow != GeometryInstance3D.ShadowCastingSetting.Off && now - _boundsSetAt >= interval;
        if (changed || shadowDue)
        {
            _node.CustomAabb = _bounds;
            if (_nearInstance.IsValid)
                RenderingServer.InstanceSetCustomAabb(_nearInstance, _bounds);
            _boundsSetAt = now;
        }
    }

    private void HideOrigins(IReadOnlyList<uint>? words)
    {
        if (_pass == null)
            return;
        bool changed = false;
        for (int i = 0; i < _hidden.Length; i++)
        {
            uint word = words != null && i < words.Count ? words[i] : 0u;
            if (_hidden[i] != word)
            {
                _hidden[i] = word;
                _pass.HiddenOrigins[i] = word;
                changed = true;
            }
        }
        if (changed)
            _pass.MarkAllDirty();
    }

    private static Transform3D ToGodot(in float4x4 m)
        => new(new Basis(new Vector3(m.c0.x, m.c0.y, m.c0.z), new Vector3(m.c1.x, m.c1.y, m.c1.z), new Vector3(m.c2.x, m.c2.y, m.c2.z)),
            new Vector3(m.c3.x, m.c3.y, m.c3.z));

    // one frame of this renderer's surface. particle frame is the world for world systems, the container's frame for
    // container systems
    // the mesh lives in slot space
    public int Record(in FluidSurfaceSource source)
    {
        if (_pass == null || _node == null || !_node.IsInsideTree() || !Owner.Enabled)
            return 0;
        ReadCapacityDemand();
        EnsureCapacity();
        if (_capacityFailed)
            return 0;
        var local = source;
        local.ToLocal = _node.GlobalTransform.AffineInverse() * source.ToLocal;
        if (++_edgeRefresh >= 30)
        {
            _edgeRefresh = 0;
            CopyEdgeValues();
            AskForMaterialUpdate();
        }
        HideOrigins(source.HiddenOrigins);
        float frame = _world?.Time.Delta ?? (1f / 60f);
        _pass.TrailTime = Math.Clamp(float.IsFinite(frame) ? frame : 1f / 60f, TrailMinTime, TrailMaxTime);
        UpdateNearEye();
        if (_nearVisible)
            PlaceTwin();
        int dispatches = _pass.Record(local);
        if (_world != null && FluidSpace.Find(_world)?.Gpu is FluidDeviceWorld gpu)
        {
            if (_air == null && !_airCreationFailed && Owner.AirBubbles.Value && Owner.AirAmount.Value > 0f)
            {
                try { _air = new FluidAirBubbles(RenderingServer.GetRenderingDevice(), _node); }
                catch (Exception ex) { _airCreationFailed = true; Owner.AirStatus = "Air bubbles: " + ex.Message; }
            }
            if (_air != null)
            {
                dispatches += _air.Record(source, gpu.Solver, local.ToLocal, _bounds, _layers,
                    Owner.AirBubbles.Value, Owner.AirAmount.Value, Spacing());
                Owner.AirBubbleCount = _air.Count;
                Owner.AirAllocatedBytes = _air.AllocatedBytes;
                Owner.AirStatus = _air.Status;
                if (_air.Count > 0) FluidSpace.Find(_world)?.Wake();
            }
        }
        UpdateMeasurements();
        if (!_readingCounts && (_countsFrame++ % 15) == 0)
        {
            _readingCounts = true;
            int generation = _surfaces!.Generation;
            var callback = Callable.From<byte[]>(bytes =>
            {
                _readingCounts = false;
                if (!_destroying && _surfaces?.Generation == generation && bytes.Length >= FluidSurfacePass.CounterCount * 4)
                {
                    _surfaceCounts = MemoryMarshal.Cast<byte, uint>(bytes.AsSpan()).ToArray();
                    if (_surfaceCounts[9] > 0 || _surfaceCounts[10] > 0 || _surfaceCounts[20] > 0 || _surfaceCounts[21] > 0 || _surfaceCounts[19] > 0)
                        FluidSpace.Find(_world)?.Wake();
                }
            });
            RenderingServer.GetRenderingDevice().BufferGetDataAsync(_pass.Counters, callback, 0, FluidSurfacePass.CounterCount * 4);
        }
        return dispatches;
    }

    // surface work grows from its own counters, the small initial allocation isn't a permanent mesh limit -xlinka
    private void ReadCapacityDemand()
    {
        var counts = _surfaceCounts;
        _surfaceCounts = null;
        if (counts == null || _pass == null || _capacityFailed)
            return;
        bool meshFull = counts[9] > 0 || counts[20] > 0 || counts[21] > 0;
        bool fieldsFull = counts[10] > 0;
        bool tubesFull = counts[19] > 0;
        if (tubesFull)
            _automaticTubeVertices = (int)Math.Min(Math.Max(2L * _pass.Capacity.TubeVertices, Math.Max(counts[12], counts[14])), TubeVertexLimit());
        if (meshFull && Owner.TriangleBudget.Value <= 0)
            _automaticTriangles = (int)Math.Min(2L * _pass.Capacity.BulkTriangles, int.MaxValue / 64);
        if (fieldsFull && Owner.SurfaceWorkLimit.Value <= 0)
            _automaticFields = (int)Math.Min(Math.Max(2L * _pass.FieldCapacity, counts[6]), int.MaxValue / (FluidSurfacePass.Cells * 16));
        Owner.ResourceStatus = meshFull && Owner.TriangleBudget.Value > 0 ? "Triangle capacity reached; increase TriangleBudget"
            : fieldsFull && Owner.SurfaceWorkLimit.Value > 0 ? "Surface work limit reached; increase SurfaceWorkLimit"
            : tubesFull && _automaticTubeVertices <= _pass.Capacity.TubeVertices ? "Strand storage reached the graphics device address or dispatch limit"
            : meshFull || fieldsFull || tubesFull ? "Growing surface buffers" : string.Empty;
        if (meshFull || fieldsFull || tubesFull)
            FluidSpace.Find(_world)?.Wake();
    }

    private void UpdateMeasurements()
    {
        Owner.AllocatedBytes = (_surfaces?.AllocatedBytes ?? 0) + (_pass?.AllocatedBytes ?? 0) + (_air?.AllocatedBytes ?? 0);
        Owner.AllocatedTriangles = _pass?.Capacity.BulkTriangles ?? 0;
        Owner.SurfaceBricks = _pass?.FieldCapacity ?? 0;
    }

    private void EnsureCapacity()
    {
        if (_pass == null || _surfaces == null || _capacityFailed)
            return;
        var next = CapacityFor(CurrentTier());
        var current = _pass.Capacity;
        if (!_retryCapacity && CurrentTier() == _tier && next.BulkTriangles == current.BulkTriangles && next.TubeSides == current.TubeSides
            && next.FieldSlots == current.FieldSlots && next.TubeVertices == current.TubeVertices)
            return;
        // land the small diagnostic read before replacing the buffers it points at -xlinka
        if (_readingCounts)
            RenderingServer.GetRenderingDevice().BufferGetData(_pass.Counters, 0, 4);
        _surfaceCounts = null;
        _retryCapacity = false;
        try
        {
            Retier();
            UpdateMeasurements();
        }
        catch (Exception ex)
        {
            _capacityFailed = true;
            Owner.ResourceStatus = "Surface allocation failed: " + ex.Message;
            _node?.SetBase(default);
            if (_nearInstance.IsValid) RenderingServer.InstanceSetVisible(_nearInstance, false);
            Lumora.Core.Logging.Logger.Warn("Fluids: " + Owner.ResourceStatus);
        }
    }

    // near-eye twin on while the local head is inside the bounds cut, two cells + 5 cm slack so it doesnt flicker at
    // the edge
    // only the focused world's head counts
    private void UpdateNearEye()
    {
        if (_node == null || _pass == null)
            return;
        bool near = false;
        var head = _world?.LocalUser?.Root?.HeadSlot;
        if (head != null && _world!.Focus is World.WorldFocus.Focused or World.WorldFocus.Overlay && _node.IsVisibleInTree())
        {
            var p = head.GlobalPosition;
            var local = _node.GlobalTransform.AffineInverse() * new Vector3(p.x, p.y, p.z);
            var lo = _bounds.Position;
            var hi = _bounds.End;
            var q = new Vector3(Math.Clamp(local.X, lo.X, hi.X), Math.Clamp(local.Y, lo.Y, hi.Y), Math.Clamp(local.Z, lo.Z, hi.Z));
            float reach = NearEyeRadius + 2f * _pass.CellSize + (_near ? 0.05f : 0f);
            near = (q - local).Length() < reach;
        }
        if (near == _near)
            return;
        _near = near;
        ApplyLayers();
    }

    // a FluidMaterial that updated before this machine reported its renderer picked blind, ask it to update again
    private void AskForMaterialUpdate()
    {
        var source = MaterialSource();
        if (source == null || source.PickedForThisMachine || _materialAsked)
            return;
        _materialAsked = true;
        _world?.RunSynchronously(() =>
        {
            _materialAsked = false;
            if (!source.IsDestroyed)
                source.ForceUpdate();
        });
    }

    // tier change rebuilds the surfaces at the new capacity, everything re-extracts next frame
    private void Retier()
    {
        if (_surfaces == null || _pass == null)
            return;
        _tier = CurrentTier();
        var capacity = CapacityFor(_tier);
        _surfaces.Rebuild(capacity.BulkVertices, capacity.BulkQuads, capacity.TubeVertices, capacity.TubeQuads, capacity.SprayVertices, capacity.SprayQuads);
        if (!_surfaces.LayoutOk)
            throw new InvalidOperationException(_surfaces.LayoutProblems);
        _pass.Resize(capacity);
        _node?.SetBase(_surfaces.Mesh);
        CopyEdgeValues();
        BuildNearMaterials();
    }

    // THE VIEW-ONLY PATH
    // runs at FramePreDraw after every world update so cells arent being written, at 4 Hz, the host's write rate
    // blobs are raw instances in the shared scenario so slot visibility gets followed by hand
    private static void ViewOnlyTick()
    {
        for (int i = _viewOnly.Count - 1; i >= 0; i--)
        {
            var hook = _viewOnly[i];
            if (hook._blobs == null)
            {
                _viewOnly.RemoveAt(i);
                continue;
            }
            try
            {
                hook.ViewOnlyFrame();
            }
            catch (Exception ex)
            {
                Lumora.Core.Logging.Logger.Warn($"Fluids: view-only blobs failed: {ex.Message}");
                _viewOnly.RemoveAt(i);
            }
        }
    }

    private void ViewOnlyFrame()
    {
        if (_blobs == null || attachedNode == null || !GodotObject.IsInstanceValid(attachedNode))
            return;
        bool visible = Owner.Enabled && attachedNode.IsInsideTree() && attachedNode.IsVisibleInTree();
        _blobs.SetVisible(visible);
        if (!visible)
            return;
        _blobs.SetTransform(attachedNode.GlobalTransform);
        double now = _world?.Time.TotalTime ?? 0.0;
        if (now - _cellsCheckedAt < LedgerCheckInterval)
            return;
        _cellsCheckedAt = now;
        AskForMaterialUpdate();
        PullLedger();
    }

    // view-only pull, reads the ledger through the data side's members FluidSystem.Cells and CellTint,
    // FluidLedger.CellSizeOf, FluidCell, redraws if it changed since the last pull
    // main thread only. returns blobs drawn, -1 when nothing changed or nothing to draw into
    public int PullLedger()
    {
        var system = Owner.System.Target;
        if (_blobs == null || system == null || system.IsDestroyed)
            return -1;
        ulong hash = 1469598103934665603UL;
        var cells = system.Cells;
        var tints = system.CellTint;
        for (int i = 0; i < cells.Count; i++)
        {
            var c = cells[i];
            hash = (hash ^ (uint)c.x) * 1099511628211UL;
            hash = (hash ^ (uint)c.y) * 1099511628211UL;
            hash = (hash ^ (uint)c.z) * 1099511628211UL;
            hash = (hash ^ (uint)c.w) * 1099511628211UL;
            if (i < tints.Count)
                hash = (hash ^ (uint)tints[i]) * 1099511628211UL;
        }
        if (hash == _cellsHash)
            return -1;
        _cellsHash = hash;
        DrawCells(system);
        return _blobs.BlobCount;
    }

    private void DrawCells(FluidSystem system)
    {
        if (_blobs == null)
            return;
        float cellSize = FluidLedger.CellSizeOf(system);
        if (!(cellSize > 0f))
            return;
        var toLocal = attachedNode.GlobalTransform.AffineInverse() * ToGodot(system.Slot.LocalToWorld);
        var up = toLocal.Basis * Vector3.Up;
        double cellVolume = (double)cellSize * cellSize * cellSize;
        var cells = system.Cells;
        var tints = system.CellTint;
        _blobs.BeginBlobs();
        var min = new Vector3(float.MaxValue, float.MaxValue, float.MaxValue);
        var max = new Vector3(float.MinValue, float.MinValue, float.MinValue);
        for (int i = 0; i < cells.Count; i++)
        {
            var cell = cells[i];
            int fill = FluidCell.Fill(cell);
            if (fill == 0 || FluidCell.Anchor(cell) != FluidCell.NoAnchor || (FluidCell.Flags(cell) & FluidCell.FlagFading) != 0)
                continue;
            var c = FluidCell.Centre(cell, cellSize);
            var centre = toLocal * new Vector3(c.x, c.y, c.z);
            float volume = (float)(fill / (double)FluidCell.FillMax * cellVolume);
            int packed = i < tints.Count ? tints[i] : 0;
            var tint = packed != 0 ? Unpack((uint)packed) : ToColor(system.TintOf(FluidCell.Substance(cell)));
            float wetness = (FluidCell.Flags(cell) & FluidCell.FlagCuring) != 0 ? 0.3f : 1f;
            if (!_blobs.AddBlob(centre, volume, 0.4f, up, tint, wetness))
                break;
            float reach = cellSize;
            min = new Vector3(Math.Min(min.X, centre.X - reach), Math.Min(min.Y, centre.Y - reach), Math.Min(min.Z, centre.Z - reach));
            max = new Vector3(Math.Max(max.X, centre.X + reach), Math.Max(max.Y, centre.Y + reach), Math.Max(max.Z, centre.Z + reach));
        }
        if (_blobs.BlobCount > 0)
            _blobs.SetBounds(new Aabb(min, max - min));
        _blobs.CommitBlobs();
    }

    private static Color ToColor(in colorHDR c) => new(c.r, c.g, c.b, c.a);

    // RGBA8, r in the low byte
    private static Color Unpack(uint v)
        => new((v & 255) / 255f, ((v >> 8) & 255) / 255f, ((v >> 16) & 255) / 255f, ((v >> 24) & 255) / 255f);

    // quality pick can flip view only mid-session, every renderer then rebuilds the other way from its own world's update
    private static void WatchDrawPath()
    {
        var path = FluidGpu.DrawPath;
        if (path == _drawPath)
            return;
        _drawPath = path;
        foreach (var list in _byWorld.Values)
        {
            foreach (var hook in list)
                hook.AskForApply();
        }
    }

    private void AskForApply()
    {
        var world = _world;
        if (world == null || world.IsDestroyed)
            return;
        world.RunSynchronously(() =>
        {
            if (!Owner.IsDestroyed)
                Owner.MarkChangeDirty();
        });
    }

    // order is material refs drop, then the twin gets freed, then the node releases, then the mesh
    // bulk material belongs to its asset which a teardown may have already freed, an instance left on a freed
    // material gets read again when freed, ffs
    private void DropSurfaces()
    {
        _air?.Dispose();
        _air = null;
        Owner.AirBubbleCount = 0;
        Owner.AirAllocatedBytes = 0;
        Owner.AirStatus = string.Empty;
        if (_readingCounts && _pass != null)
            RenderingServer.GetRenderingDevice().BufferGetData(_pass.Counters, 0, 4);
        _readingCounts = false;
        _surfaceCounts = null;
        Owner.AllocatedBytes = 0;
        Owner.AllocatedTriangles = 0;
        Owner.SurfaceBricks = 0;
        _pass?.Dispose();
        _pass = null;
        if (_surfaces != null)
        {
            for (int i = 0; i < FluidSurfaceBuffers.SurfaceCount; i++)
                _surfaces.SetMaterial(i, default);
        }
        if (_nearInstance.IsValid)
        {
            for (int i = 0; i < FluidSurfaceBuffers.SurfaceCount; i++)
                RenderingServer.InstanceSetSurfaceOverrideMaterial(_nearInstance, i, default);
            RenderingServer.FreeRid(_nearInstance);
        }
        _nearInstance = default;
        _nearVisible = false;
        _near = false;
        if (_node != null && GodotObject.IsInstanceValid(_node))
        {
            _node.SetBase(default);
            _node.QueueFree();
        }
        _node = null;
        _surfaces?.Dispose();
        _surfaces = null;
        _capacityFailed = false;
        _retryCapacity = false;
    }

    private void DropBlobs()
    {
        _viewOnly.Remove(this);
        _blobs?.Dispose();
        _blobs = null;
    }

    public override void Destroy(bool destroyingWorld)
    {
        _destroying = true;
        if (_world != null && _byWorld.TryGetValue(_world, out var list))
        {
            list.Remove(this);
            if (list.Count == 0)
                _byWorld.Remove(_world);
        }
        DropSurfaces();
        DropBlobs();
        // released here while the renderer still exists, not by a finalizer later
        _edge?.Dispose();
        _edge = null;
        _nearEdge?.Dispose();
        _nearEdge = null;
        _nearBulk?.Dispose();
        _nearBulk = null;
        _blobMaterial?.Dispose();
        _blobMaterial = null;
        base.Destroy(destroyingWorld);
    }
}
