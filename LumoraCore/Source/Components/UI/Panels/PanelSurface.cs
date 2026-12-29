// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using Helio.UI;
using Lumora.Core;
using Lumora.Core.Assets;
using Lumora.Core.Components.Assets;
using Lumora.Core.Components.Meshes;
using Lumora.Core.Math;

namespace Lumora.Core.Components.UI;

// drawn to a texture, an overlay canvas in the room gets sixteen priority values and overlaps sort by chance, ffs
// canvas grows from its top-left so a pointer point from before a resize hits the same spot after -xlinka
[ComponentCategory("Hidden")]
public sealed class PanelSurface : Component
{
    // canvas units to metres, rig and panel at scale 1
    public const float UnitMeters = 0.001f;
    private const float CaptureDistance = 1f;
    private const float RigSpacing = 25f;
    private const int MaxTextureSide = 4096;
    // pixels per metre, same as the dash capture, standalone headsets get half
    private static float PixelsPerMeter => Engine.IsStandaloneHeadset ? 720f : 1440f;
    // scale change from the sized-for scale before a new density is picked
    private const float DensityStep = 0.15f;
    private static readonly float3 RigOrigin = new(0f, 2000f, 0f);
    private static readonly HashSet<int> TakenRigs = new();
    private static readonly Dictionary<Slot, PanelSurface> ByCanvas = new();

    private readonly List<IAssetProvider<FontSet>> _fonts = new();
    private readonly List<int> _fontGenerations = new();
    private Slot? _rig;
    private Slot? _canvasSlot;
    private Canvas? _canvas;
    private RectTransform? _canvasRect;
    private RenderTextureProvider? _texture;
    private RoundedQuadMesh? _mesh;
    private MeshRenderer? _renderer;
    // a plain surface only
    private bool _plain;
    private MeshRenderer? _flat;
    private MeshRenderer? _bent;
    private float _bendWhenBent;
    private bool _isBent;
    private float _pixels = 1f;
    private float2? _coming;
    private bool _comingBent;
    private bool _redrawn;
    private bool _seen = true;
    private int _rigIndex = -1;
    private float2 _size;
    private float2 _topLeft;
    private float _density;
    private bool _shown = true;
    private bool _framed;

    public Slot? CanvasSlot => _canvasSlot is { IsDestroyed: false } slot ? slot : null;
    public Canvas? Canvas => _canvas is { IsDestroyed: false } canvas ? canvas : null;
    public RenderTextureProvider? Texture => _texture;
    public Slot? Rig => _rig;
    public float2 Size => _size;
    public float Density => _density;
    public bool Shown => _shown;
    public bool Seen => _seen;
    // curvature of the plate that is up, 0 = flat
    public float Bend => _isBent ? _bendWhenBent : 0f;
    // the size it has or the one it is on its way to
    public float2 NextSize => _coming ?? _size;
    public bool Changing => _coming.HasValue;
    // keeps the picture and the size it has and takes no pointer, for a panel on its way out
    public bool Hold { get; set; }
    // canvas units, false where the picture is empty and a beam goes through. null = solid all over
    public Func<float2, bool>? Covers { get; set; }
    // ResizeWhenDrawn got there, raised in the frame the new picture goes up
    public event Action? Resized;

    public static PanelSurface? Of(Slot? slot)
    {
        for (var s = slot; s != null; s = s.Parent)
        {
            if (s.GetComponent<Canvas>() == null)
                continue;
            return ByCanvas.TryGetValue(s, out var surface) && !surface.IsDestroyed ? surface : null;
        }
        return null;
    }

    // canvas units, y up, about the canvas slot origin
    public Rect CanvasRect => new(_topLeft.x, _topLeft.y - _size.y, _size.x, _size.y);

    public float2 Center => new(_topLeft.x + _size.x * 0.5f, _topLeft.y - _size.y * 0.5f);

    // plain = nothing drawn but the capture, which brings its own corners. it sits round its middle, can stand there bent,
    // and its owner says how many pixels a unit gets
    public static PanelSurface Create(Slot panel, float2 size, bool plain = false, float bend = 0f)
    {
        var slot = panel.AddSlot("Surface");
        var surface = slot.AttachComponent<PanelSurface>();
        surface._plain = plain;
        surface._bendWhenBent = bend;
        surface.Build(size);
        return surface;
    }

    // a glyph rasterized late only shows after one more render, same as the dash
    public void WatchFont(IAssetProvider<FontSet>? font)
    {
        if (font == null || _fonts.Contains(font))
            return;
        _fonts.Add(font);
        _fontGenerations.Add(-1);
    }

    private void Build(float2 size)
    {
        _size = new float2(MathF.Max(1f, size.x), MathF.Max(1f, size.y));
        _topLeft = new float2(-_size.x * 0.5f, _size.y * 0.5f);

        var holder = Templates.Userspace.LocalRoot;
        if (holder == null || holder.IsDestroyed || !ReferenceEquals(holder.World, World))
            holder = World.RootSlot;
        var rigs = holder.FindChild("Panel Rigs", recursive: false);
        if (rigs == null)
        {
            rigs = holder.AddSlot("Panel Rigs");
            rigs.Persistent.Value = false;
        }

        _rigIndex = 0;
        while (TakenRigs.Contains(_rigIndex))
            _rigIndex++;
        TakenRigs.Add(_rigIndex);

        _rig = rigs.AddSlot("Rig " + _rigIndex);
        _rig.Persistent.Value = false;
        _rig.GlobalPosition = RigOrigin + new float3(_rigIndex * RigSpacing, 0f, 0f);
        _rig.GlobalRotation = floatQ.Identity;
        _rig.AttachComponent<RenderLayerOverride>().Layer.Value = RenderLayerOverride.HiddenLayer;

        _canvasSlot = _rig.AddSlot("Canvas");
        _canvasSlot.LocalScale.Value = float3.One * UnitMeters;
        _canvasRect = _canvasSlot.AttachComponent<RectTransform>();
        _canvasRect.AnchorMin.Value = new float2(0.5f, 0.5f);
        _canvasRect.AnchorMax.Value = new float2(0.5f, 0.5f);
        _canvas = _canvasSlot.AttachComponent<Canvas>();
        _canvas.FollowTextScale = true;
        ByCanvas[_canvasSlot] = this;

        _density = PickDensity();
        _texture = _rig.AttachComponent<RenderTextureProvider>();
        // transparent clear, the detached panel's opaque backing fills it
        _texture.ClearColor.Value = color.Transparent;
        _texture.CullMask.Value = RenderLayerOverride.HiddenLayer;
        _texture.CameraRotation.Value = floatQ.Identity;

        // over the world like the dash, userspace is what the viewer sees wherever the room is
        var material = DashGlass.AttachComposite(Slot, _texture, UserspaceRenderBands.SurfaceQueue);
        material.ShaderPath.Value = _plain ? "res://Shaders/PanelPlain.gdshader" : "res://Shaders/PanelComposite.gdshader";
        if (_plain)
        {
            _flat = Plate("Flat", material, 0f);
            _bent = Plate("Bent", material, _bendWhenBent);
        }
        else
        {
            _mesh = Slot.AttachComponent<RoundedQuadMesh>();
            _mesh.CornerRadius.Value = DashTheme.RadiusPanel * UnitMeters;
            _renderer = Draw(Slot, _mesh, material);
        }

        Slot.AttachComponent<PanelSurfacePortal>();
        Slot.ActiveChanged += OnActiveChanged;
        Apply();
    }

    // a plain one is the menu, popped windows and the camera lie over it like they do over the dash
    private MeshRenderer Draw(Slot slot, ProceduralMesh mesh, CustomShaderMaterial material)
    {
        var renderer = slot.AttachComponent<MeshRenderer>();
        renderer.Mesh.Target = mesh;
        renderer.Material.Target = material;
        renderer.SortingOrder.Value = _plain ? UserspaceRenderBands.DashSurfaceSortingOrder : UserspaceRenderBands.PanelSortingOrder;
        renderer.ShadowCastMode.Value = ShadowCastMode.Off;
        return renderer;
    }

    // one by one metre, its slot is stretched to the panel. the mesh builds on another thread and lands a frame after a
    // slot does, so sized by the mesh a new size shows the new picture on the old shape first - xlinka
    private MeshRenderer Plate(string name, CustomShaderMaterial material, float bend)
    {
        var slot = Slot.AddSlot(name);
        var mesh = slot.AttachComponent<CurvedPlaneMesh>();
        mesh.Size.Value = float2.One;
        mesh.Curvature.Value = bend;
        mesh.Segments.Value = bend > 0f ? 32 : 2;
        var renderer = Draw(slot, mesh, material);
        renderer.Enabled.Value = false;
        return renderer;
    }

    private void DrawPlates()
    {
        if (!_plain)
            return;
        bool drawn = _shown && _seen;
        SetEnabled(_flat, drawn && !_isBent);
        SetEnabled(_bent, drawn && _isBent);
    }

    private static void SetEnabled(MeshRenderer? renderer, bool enabled)
    {
        if (renderer != null && !renderer.IsDestroyed && renderer.Enabled.Value != enabled)
            renderer.Enabled.Value = enabled;
    }

    // not drawn and not pointable, but its capture keeps up
    public void SetSeen(bool seen)
    {
        if (_seen == seen)
            return;
        _seen = seen;
        SetEnabled(_renderer, _shown && seen);
        DrawPlates();
        if (!seen)
        {
            _canvas?.ReleaseAllPointers();
            if (_plain && !Changing)
                RefreshDensity();
        }
    }

    // plain only. the canvas takes the size now, quad and picture follow in the frame it is really drawn at that size and the
    // old picture stays up till then. resize the lot at once and the panel stands there empty for a few bloody frames - xlinka
    public void ResizeWhenDrawn(float2 size, bool bent, float pixelsPerUnit)
    {
        size = new float2(MathF.Max(1f, MathF.Round(size.x)), MathF.Max(1f, MathF.Round(size.y)));
        _comingBent = bent;
        _pixels = pixelsPerUnit;
        if (size == _coming || _canvasRect == null)
            return;
        _coming = size;
        _redrawn = false;
        SettingsUI.SetOffsets(_canvasRect, size * -0.5f, size * 0.5f);
        _canvas?.MarkDirty();
    }

    private void FinishResize(Canvas canvas, float2 coming)
    {
        _redrawn |= canvas.ConsumeRenderRequested();
        if (!_redrawn || canvas.IsRebuildInProgress || MathF.Abs(canvas.DrawnSize.x - coming.x) > 0.5f || MathF.Abs(canvas.DrawnSize.y - coming.y) > 0.5f)
            return;
        _coming = null;
        _size = coming;
        _isBent = _comingBent;
        _topLeft = new float2(_size.x * -0.5f, _size.y * 0.5f);
        _density = PickDensity();
        Apply();
        Resized?.Invoke();
    }

    // plain only, texture pixels per canvas unit. another density is a new empty texture, and on a pc headset the eyes draw
    // before the capture fills it, so one on show keeps its pixels till it is out of sight - xlinka
    public void SetPixels(float perUnit)
    {
        _pixels = perUnit;
        if (_plain && !Changing && !_seen)
            RefreshDensity();
    }

    // panel put away, camera panel closed while it keeps streaming, turns the rig off too
    private void OnActiveChanged(Slot slot)
    {
        bool live = Slot.IsActive;
        if (_rig != null && !_rig.IsDestroyed && _rig.ActiveSelf.Value != live)
            _rig.ActiveSelf.Value = live;
        _texture?.Asset?.SetRenderEnabled(live && _shown);
        if (!live)
            _canvas?.ReleaseAllPointers();
        if (live)
        {
            _framed = false;
            _canvas?.MarkDirty();
        }
    }

    // resizes from the same top-left corner
    public void SetSize(float2 size)
    {
        size = new float2(MathF.Max(1f, MathF.Round(size.x)), MathF.Max(1f, MathF.Round(size.y)));
        if (size == _size)
            return;
        _size = size;
        float density = PickDensity();
        if (MathF.Abs(density - _density) > 0.01f)
            _density = density;
        Apply();
    }

    // a panel waiting to be restored to its place stays hidden and doesn't render
    public void SetShown(bool shown)
    {
        if (_shown == shown)
            return;
        _shown = shown;
        SetEnabled(_renderer, shown && _seen);
        DrawPlates();
        _texture?.Asset?.SetRenderEnabled(shown);
        if (!shown)
            _canvas?.ReleaseAllPointers();
        if (shown)
            _canvas?.MarkDirty();
    }

    private void Apply()
    {
        if (_canvasRect == null || _canvasSlot == null || _texture == null)
            return;
        SettingsUI.SetOffsets(_canvasRect, new float2(_topLeft.x, _topLeft.y - _size.y), new float2(_topLeft.x + _size.x, _topLeft.y));
        var center = Center;
        var meters = new float2(_size.x * UnitMeters, _size.y * UnitMeters);
        if (_mesh != null && _mesh.Size.Value != meters)
            _mesh.Size.Value = meters;
        if (_plain)
        {
            var stretch = new float3(meters.x, meters.y, meters.x);
            _flat!.Slot.LocalScale.Value = stretch;
            _bent!.Slot.LocalScale.Value = stretch;
            DrawPlates();
        }
        var position = new float3(center.x * UnitMeters, center.y * UnitMeters, 0f);
        if (Slot.LocalPosition.Value != position)
            Slot.LocalPosition.Value = position;

        int width = System.Math.Max(1, (int)MathF.Round(_size.x * _density));
        int height = System.Math.Max(1, (int)MathF.Round(_size.y * _density));
        if (_texture.Size.Value != new int2(width, height))
            _texture.Size.Value = new int2(width, height);
        if (_texture.OrthographicSize.Value != meters.y)
            _texture.OrthographicSize.Value = meters.y;
        var camera = _canvasSlot.LocalPointToGlobal(new float3(center.x, center.y, 0f)) + float3.Forward * CaptureDistance;
        if (_texture.CameraPosition.Value != camera)
            _texture.CameraPosition.Value = camera;
        _framed = false;
        if (!_plain)
        {
            _canvas?.MarkDirty();
            return;
        }
        // the canvas is already laid out at this size and the draw is asked for this frame
        _texture.ApplyNow();
    }

    // texture pixels per canvas unit, kept under the texture cap
    private float PickDensity()
    {
        float scale = MathF.Abs(Slot.GlobalScale.y);
        if (scale <= 0f || float.IsNaN(scale))
            scale = 1f;
        float density = _plain ? _pixels : PixelsPerMeter * UnitMeters * scale;
        float cap = MaxTextureSide / MathF.Max(1f, MathF.Max(_size.x, _size.y));
        if (_plain)
            return System.Math.Clamp(density, 0.5f, MathF.Max(0.5f, cap));
        return System.Math.Clamp(density, 1f, MathF.Max(1f, cap));
    }

    // resizes the texture to the panel's scale once the grab lets go
    public void RefreshDensity()
    {
        float density = PickDensity();
        if (_density > 0f && MathF.Abs(density - _density) / _density < (_plain ? 0.01f : DensityStep))
            return;
        _density = density;
        Apply();
    }

    public override void OnCommonUpdate()
    {
        base.OnCommonUpdate();
        var canvas = Canvas;
        var asset = _texture?.Asset;
        if (canvas == null || asset == null || !_shown || Hold)
            return;

        if (_coming is { } coming)
        {
            FinishResize(canvas, coming);
            if (Changing)
                return;
        }

        // one render when the texture first exists at its size, then one per finished rebuild
        if (!_framed)
        {
            _framed = true;
            asset.SetRenderEnabled(true);
            asset.RequestRender();
        }
        if (canvas.ConsumeRenderRequested())
            asset.RequestRender();

        for (int i = 0; i < _fonts.Count; i++)
        {
            int generation = _fonts[i].Asset?.CacheGeneration ?? 0;
            if (generation == _fontGenerations[i] || canvas.IsRebuildInProgress)
                continue;
            _fontGenerations[i] = generation;
            asset.RequestRender();
        }
    }

    // canvasPoint in canvas units. reach = beam distance to the quad, metres
    public void Point(UIInteractionSource source, int pointerId, in float2 canvasPoint, bool pressed, User? actor, float reach = 0f)
    {
        var canvas = Canvas;
        var slot = CanvasSlot;
        if (canvas == null || slot == null)
            return;
        var world = slot.LocalPointToGlobal(new float3(canvasPoint.x, canvasPoint.y, 0f));
        var forward = slot.Forward;
        canvas.UpdatePointer(source, pointerId, world + forward * RigReach(slot, reach), -forward, pressed, actor);
    }

    // reach as the same angle at the rig, hover hold and drag slop are angles at the pointers distance
    // the quad is scaled so a fixed reach gives a fixed unit count, under a millimetre on a wrist
    private float RigReach(Slot canvasSlot, float reach)
    {
        float quadUnit = UnitMeters * MathF.Abs(Slot.GlobalScale.y);
        float rigUnit = MathF.Abs(canvasSlot.GlobalScale.y);
        if (reach <= 0f || !float.IsFinite(reach) || quadUnit <= 1e-9f || rigUnit <= 1e-9f)
            return 0.5f;
        return MathF.Max(0.01f, reach * rigUnit / quadUnit);
    }

    public void ClearPoint(UIInteractionSource source, int pointerId, User? actor)
        => Canvas?.ClearPointer(source, pointerId, actor);

    // local = surface slot units on the quad, returns canvas units
    public float2 CanvasPointOf(in float2 local)
    {
        var center = Center;
        return new float2(center.x + local.x / UnitMeters, center.y + local.y / UnitMeters);
    }

    public override void OnDestroy()
    {
        if (Slot != null)
            Slot.ActiveChanged -= OnActiveChanged;
        if (_canvasSlot != null)
            ByCanvas.Remove(_canvasSlot);
        if (_rig != null && !_rig.IsDestroyed)
            _rig.Destroy();
        _rig = null;
        if (_rigIndex >= 0)
            TakenRigs.Remove(_rigIndex);
        _rigIndex = -1;
        base.OnDestroy();
    }
}
