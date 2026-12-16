// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using Lumora.Core.Assets;
using Lumora.Core.Components.Assets;
using Lumora.Core.Components.Import;
using Lumora.Core.Components.Meshes;
using Lumora.Core.Components.UI;
using Lumora.Core.Math;

namespace Lumora.Core.Components.Interaction;

// readout is a local slot minted in the local users byte so its writable under the Social/Event floor
[ComponentCategory("Interaction/Tools")]
public sealed class MeterTool : EquippableTool
{
    private const string ReadoutName = "Meter Readout";
    private const string FallbackFontPath = "res://Assets/Fonts/FiraCode/FiraCode-SemiBold.ttf";
    private const float PointRadius = 0.012f;
    private const float LineRadius = 0.004f;

    private static readonly colorHDR ReadoutTint = new(0.35f, 0.95f, 1f, 1f);

    private float3 _firstPoint;
    private bool _hasFirst;
    private Slot? _readout;
    private Slot? _bead;

    protected override colorHDR VisualTint => new(0.3f, 0.85f, 0.95f, 1f);

    public bool HasFirstPoint => _hasFirst;

    public Slot? Readout => _readout;

    public override void OnInit()
    {
        base.OnInit();
        EquipName.Value = "Meter Tool";
    }

    protected override void BuildVisualExtras(Slot visual)
    {
        _bead = EnsureBead(visual, "Bead", float3.Up * 0.05f, 0.011f, VisualTint);
    }

    // no EditingBlocked gate, nothing this tool writes is world content
    public override bool OnPrimaryPress()
    {
        if (!TryGetAim(out var aim))
            return false;

        if (!_hasFirst)
        {
            _firstPoint = aim.Point;
            _hasFirst = true;
            BuildReadout(aim.Point, aim.Point, single: true);
            SetBeadTint(_bead, new colorHDR(1f, 0.85f, 0.25f, 1f));
            return true;
        }

        _hasFirst = false;
        BuildReadout(_firstPoint, aim.Point, single: false);
        SetBeadTint(_bead, VisualTint);
        return true;
    }

    public override bool OnSecondaryPress()
    {
        if (!_hasFirst && _readout == null)
            return false;
        ClearReadout();
        return true;
    }

    public override void OnUnequipped()
    {
        base.OnUnequipped();
        ClearReadout();
    }

    public override void OnDestroy()
    {
        ClearReadout();
        base.OnDestroy();
    }

    public void ClearReadout()
    {
        _hasFirst = false;
        SetBeadTint(_bead, VisualTint);
        if (_readout != null && !_readout.IsDestroyed)
            _readout.Destroy();
        _readout = null;
    }

    private void BuildReadout(float3 a, float3 b, bool single)
    {
        var root = World?.RootSlot;
        if (root == null)
            return;

        if (_readout != null && !_readout.IsDestroyed)
            _readout.Destroy();
        _readout = null;

        // AddLocalSlot not AddSlot, never replicated, saved or duplicated. children and components of a local slot
        // are local too
        var readout = root.AddLocalSlot(ReadoutName);
        readout.Persistent.Value = false;
        _readout = readout;

        SpawnPoint(readout, "Point A", a);
        if (single)
            return;

        SpawnPoint(readout, "Point B", b);

        var lineSlot = readout.AddSlot("Line");
        lineSlot.GlobalPosition = float3.Zero;
        var segment = lineSlot.AttachComponent<SegmentMesh>();
        segment.Radius.Value = LineRadius;
        segment.Sides.Value = 6;
        segment.From.Value = lineSlot.GlobalPointToLocal(a);
        segment.To.Value = lineSlot.GlobalPointToLocal(b);
        var lineMaterial = lineSlot.AttachComponent<UnlitMaterial>();
        lineMaterial.BaseColor.Value = ReadoutTint;
        lineMaterial.UseVertexColor.Value = false;
        var lineRenderer = lineSlot.AttachComponent<MeshRenderer>();
        lineRenderer.Mesh.Target = segment;
        lineRenderer.Material.Target = lineMaterial;
        lineRenderer.ShadowCastMode.Value = ShadowCastMode.Off;

        BuildLabel(readout, (a + b) * 0.5f, float3.Distance(a, b));
    }

    private void SpawnPoint(Slot readout, string name, float3 position)
    {
        var slot = readout.AddSlot(name);
        slot.GlobalPosition = position;

        var mesh = slot.AttachComponent<SphereMesh>();
        mesh.Radius.Value = PointRadius;
        mesh.Segments.Value = 12;
        mesh.Rings.Value = 8;

        var material = slot.AttachComponent<UnlitMaterial>();
        material.BaseColor.Value = ReadoutTint;
        material.UseVertexColor.Value = false;

        var renderer = slot.AttachComponent<MeshRenderer>();
        renderer.Mesh.Target = mesh;
        renderer.Material.Target = material;
        renderer.ShadowCastMode.Value = ShadowCastMode.Off;
    }

    private void BuildLabel(Slot readout, float3 midpoint, float distance)
    {
        var slot = readout.AddSlot("Label");
        slot.GlobalPosition = midpoint + float3.Up * 0.06f;
        FaceViewer(slot);

        // Text with no font renders fuck all so the label brings its own provider
        // the dash registers a font URL at startup, anything without it (no dash, a template spawning this) uses the fallback
        var font = slot.AttachComponent<FontProvider>();
        font.URL.Value = ImportPanel.ResolveFontUrl(World) ?? new Uri(FallbackFontPath);

        var text = slot.AttachComponent<TextRenderer>();
        text.Text.Value = $"{distance:0.###} m";
        text.Size.Value = 0.06f;
        text.Color.Value = new color(0.92f, 0.99f, 1f, 1f);
        text.Font.Target = font;
        text.HorizontalAlign.Value = Helio.UI.TextHorizontalAlignment.Center;
        text.VerticalAlign.Value = Helio.UI.TextVerticalAlignment.Middle;
        text.OutlineColor.Value = new colorHDR(0f, 0f, 0f, 0.9f);
        text.OutlineThickness.Value = 1.05f;
    }

    // readable face is +Z, yaw = atan2(x, z) of the flattened viewer-ward vector
    // not LookRotation, that shit returns the INVERSE, label goes edge-on off-axis
    private void FaceViewer(Slot slot)
    {
        var eye = World?.LocalUser?.Root?.HeadPosition;
        if (eye == null)
            return;
        var toViewer = eye.Value - slot.GlobalPosition;
        toViewer.y = 0f;
        if (toViewer.LengthSquared <= 1e-6f)
            return;
        slot.GlobalRotation = floatQ.AxisAngleRad(float3.Up, MathF.Atan2(toViewer.x, toViewer.z));
    }

    public override void PopulateToolActions(ContextMenuPage page, ContextMenuContext context)
    {
        if (!_hasFirst && _readout == null)
            return;

        page.AddItem(new ContextMenuItem
        {
            Label = ToolMenuLocale.ClearMeasurement.Resolve(),
            Colour = RingColour.ClearMeasurement,
            IconPath = "close",
            FillColor = ClearFill,
            OnPressed = _ => { if (!IsDestroyed) ClearReadout(); },
        });
    }
}
