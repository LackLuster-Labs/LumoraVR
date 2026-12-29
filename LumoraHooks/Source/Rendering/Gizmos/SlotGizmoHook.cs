// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Lumora.Godot.Hooks;
using Godot;
using Lumora.Core;
using Lumora.Core.Components.Gizmos;
using Lumora.Godot.Helpers;

namespace Lumora.Godot.Hooks.Gizmos;

#nullable enable

[ImplementableHook(typeof(SlotGizmo))]
public sealed class SlotGizmoHook : ComponentHook<SlotGizmo>
{
    private StandardMaterial3D? _boundsMaterial;
    private MeshInstance3D? _boundsMesh;
    private ImmediateMesh? _boundsImmediateMesh;
    private Label3D? _nameLabel;

    private Node3D? _boundsParent;
    private Node3D? _labelParent;
    private int _drawnBoundsVersion = -1;

    // layers before KeepOffEyes hid it, restored exactly
    private uint? _boundsLayersBefore;
    private uint? _labelLayersBefore;

    // min box extent in the target's local units, an empty slot still needs an outline to aim at
    private const float MinExtent = 0.01f;

    private static readonly Color BoundsColor = new(0f, 1f, 1f, 0.9f);

    // faint while a handle is held so extent stays visible without drawing over whats being lined up
    private static readonly Color BoundsHeldColor = new(0f, 1f, 1f, 0.25f);

    // share of the largest half extent. right on the bounds a boxy objects edges fight the lines for depth
    private const float BoundsPad = 0.015f;

    public static IHook<SlotGizmo> Constructor()
    {
        return new SlotGizmoHook();
    }

    public override void Initialize()
    {
        base.Initialize();

        _boundsMaterial = CreateOverlayMaterial(BoundsColor);
        UpdateVisuals();
    }

    private static StandardMaterial3D CreateOverlayMaterial(Color color)
    {
        var mat = new StandardMaterial3D();
        mat.ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded;
        mat.Transparency = BaseMaterial3D.TransparencyEnum.Alpha;
        mat.AlbedoColor = color;
        mat.NoDepthTest = false;
        return mat;
    }

    public override void ApplyChanges()
    {
        UpdateVisuals();
    }

    private void UpdateVisuals()
    {
        var target = Owner.TargetSlot;
        if (target == null)
            return;

        // gizmo SLOT is the only transform writer, writing attachedNode here too fucks rotation on every slot flush
        bool visible = Owner.Active.Value && !Owner.IsFolded.Value;

        EnsureBoundsMesh();
        if (_boundsMesh != null && GodotObject.IsInstanceValid(_boundsMesh))
        {
            if (_drawnBoundsVersion != Owner.BoundsVersion)
            {
                _drawnBoundsVersion = Owner.BoundsVersion;
                DrawWireBounds();
            }
            _boundsMesh.Visible = visible;
            KeepOffEyes(_boundsMesh, Owner.InViewersHead, ref _boundsLayersBefore);
        }

        var boundsColor = Owner.IsInteracting ? BoundsHeldColor : BoundsColor;
        if (_boundsMaterial != null && _boundsMaterial.AlbedoColor != boundsColor)
            _boundsMaterial.AlbedoColor = boundsColor;

        EnsureNameLabel();
        if (_nameLabel != null && GodotObject.IsInstanceValid(_nameLabel))
        {
            _nameLabel.Text = target.Name.Value;
            _nameLabel.Visible = visible && !Owner.IsInteracting;
            KeepOffEyes(_nameLabel, Owner.InViewersHead && !Owner.StandsOff, ref _labelLayersBefore);
        }
    }

    // target inside the local users head means the eye cameras sit inside the box, so only mirrors and cameras draw it
    private static void KeepOffEyes(VisualInstance3D node, bool off, ref uint? before)
    {
        if (off)
        {
            if (before == null)
            {
                before = node.Layers;
                node.Layers = (uint)RenderHelper.LOCAL_HEAD_LAYER;
            }
            return;
        }
        if (before is { } layers)
        {
            node.Layers = layers;
            before = null;
        }
    }

    private void EnsureBoundsMesh()
    {
        var parent = Owner.BoundsRoot?.GetGeneratedNode3D(forceGenerate: true);
        if (parent == null || !GodotObject.IsInstanceValid(parent))
            return;

        if (_boundsMesh != null && GodotObject.IsInstanceValid(_boundsMesh) && ReferenceEquals(_boundsParent, parent))
            return;

        if (_boundsMesh != null && GodotObject.IsInstanceValid(_boundsMesh))
            _boundsMesh.QueueFree();

        _boundsImmediateMesh ??= new ImmediateMesh();
        _boundsMesh = new MeshInstance3D
        {
            Name = "BoundingBox",
            Mesh = _boundsImmediateMesh,
            MaterialOverride = _boundsMaterial,
        };
        _boundsParent = parent;
        parent.AddChild(_boundsMesh);
        _drawnBoundsVersion = -1;
        _boundsLayersBefore = null;
    }

    private void EnsureNameLabel()
    {
        var parent = Owner.LabelRoot?.GetGeneratedNode3D(forceGenerate: true);
        if (parent == null || !GodotObject.IsInstanceValid(parent))
            return;

        if (_nameLabel != null && GodotObject.IsInstanceValid(_nameLabel) && ReferenceEquals(_labelParent, parent))
            return;

        if (_nameLabel != null && GodotObject.IsInstanceValid(_nameLabel))
            _nameLabel.QueueFree();

        _nameLabel = new Label3D
        {
            Name = "NameLabel",
            Text = Owner.TargetSlot?.Name.Value ?? "Unknown",
            FontSize = 32,
            Billboard = BaseMaterial3D.BillboardModeEnum.Enabled,
            NoDepthTest = false,
            Modulate = new Color(1f, 1f, 1f, 1f),
            OutlineModulate = new Color(0.25f, 0f, 0.25f, 1f),
            OutlineSize = 4,
            PixelSize = 0.001f,
            // gap above the box, the label slot already sits on top of it
            Position = new Vector3(0f, 0.05f, 0f),
        };
        _labelParent = parent;
        parent.AddChild(_nameLabel);
        _labelLayersBefore = null;
    }

    private void DrawWireBounds()
    {
        if (_boundsImmediateMesh == null || _boundsMaterial == null)
            return;

        var box = Owner.LocalBounds;
        var min = new Vector3(box.Min.x, box.Min.y, box.Min.z);
        var max = new Vector3(box.Max.x, box.Max.y, box.Max.z);
        var center = (min + max) * 0.5f;
        var half = new Vector3(
            Mathf.Max((max.X - min.X) * 0.5f, MinExtent),
            Mathf.Max((max.Y - min.Y) * 0.5f, MinExtent),
            Mathf.Max((max.Z - min.Z) * 0.5f, MinExtent));
        float pad = Mathf.Max(half.X, Mathf.Max(half.Y, half.Z)) * BoundsPad;
        half += new Vector3(pad, pad, pad);

        _boundsImmediateMesh.ClearSurfaces();

        var p000 = center + new Vector3(-half.X, -half.Y, -half.Z);
        var p100 = center + new Vector3(half.X, -half.Y, -half.Z);
        var p010 = center + new Vector3(-half.X, half.Y, -half.Z);
        var p110 = center + new Vector3(half.X, half.Y, -half.Z);
        var p001 = center + new Vector3(-half.X, -half.Y, half.Z);
        var p101 = center + new Vector3(half.X, -half.Y, half.Z);
        var p011 = center + new Vector3(-half.X, half.Y, half.Z);
        var p111 = center + new Vector3(half.X, half.Y, half.Z);

        _boundsImmediateMesh.SurfaceBegin(Mesh.PrimitiveType.Lines, _boundsMaterial);

        // Bottom
        _boundsImmediateMesh.SurfaceAddVertex(p000); _boundsImmediateMesh.SurfaceAddVertex(p100);
        _boundsImmediateMesh.SurfaceAddVertex(p100); _boundsImmediateMesh.SurfaceAddVertex(p101);
        _boundsImmediateMesh.SurfaceAddVertex(p101); _boundsImmediateMesh.SurfaceAddVertex(p001);
        _boundsImmediateMesh.SurfaceAddVertex(p001); _boundsImmediateMesh.SurfaceAddVertex(p000);

        // Top
        _boundsImmediateMesh.SurfaceAddVertex(p010); _boundsImmediateMesh.SurfaceAddVertex(p110);
        _boundsImmediateMesh.SurfaceAddVertex(p110); _boundsImmediateMesh.SurfaceAddVertex(p111);
        _boundsImmediateMesh.SurfaceAddVertex(p111); _boundsImmediateMesh.SurfaceAddVertex(p011);
        _boundsImmediateMesh.SurfaceAddVertex(p011); _boundsImmediateMesh.SurfaceAddVertex(p010);

        // Vertical
        _boundsImmediateMesh.SurfaceAddVertex(p000); _boundsImmediateMesh.SurfaceAddVertex(p010);
        _boundsImmediateMesh.SurfaceAddVertex(p100); _boundsImmediateMesh.SurfaceAddVertex(p110);
        _boundsImmediateMesh.SurfaceAddVertex(p101); _boundsImmediateMesh.SurfaceAddVertex(p111);
        _boundsImmediateMesh.SurfaceAddVertex(p001); _boundsImmediateMesh.SurfaceAddVertex(p011);

        _boundsImmediateMesh.SurfaceEnd();
    }

    public override void Destroy(bool destroyingWorld)
    {
        if (!destroyingWorld)
        {
            if (_boundsMesh != null && GodotObject.IsInstanceValid(_boundsMesh))
                _boundsMesh.QueueFree();
            if (_nameLabel != null && GodotObject.IsInstanceValid(_nameLabel))
                _nameLabel.QueueFree();

            _boundsMaterial?.Dispose();
            _boundsImmediateMesh?.Dispose();
        }

        _boundsMesh = null;
        _nameLabel = null;
        _boundsParent = null;
        _labelParent = null;
        _boundsMaterial = null;
        _boundsImmediateMesh = null;

        base.Destroy(destroyingWorld);
    }
}
