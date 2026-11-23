// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using Helio.UI;
using Lumora.Core.Assets;
using Lumora.Core.Components.Assets;
using Lumora.Core.Components.Import;
using Lumora.Core.Components.Meshes;
using Lumora.Core.Components.UI;
using Lumora.Core.Math;
using LumoraLogger = Lumora.Core.Logging.Logger;

namespace Lumora.Core.Components.Interaction;

[ComponentCategory("Interaction/Tools")]
public sealed class CameraLeaveOutTool : EquippableTool
{
    private const double FlashSeconds = 0.6;
    private const double NoticeSeconds = 2.5;
    private const float NoticeReach = 0.6f;
    // flash is feedback, not a full render, huge objects only flash their first parts
    private const int FlashPartLimit = 128;

    private static readonly colorHDR FlashTint = new(0.2f, 0.95f, 1f, 1f);

    private Slot? _marks;
    private OverlayUnlitMaterial? _flashMaterial;
    private readonly List<(Slot Source, Slot Copy)> _flash = new();
    private double _flashStart;
    private Slot? _noticeSlot;
    private TextRenderer? _notice;
    private double _noticeUntil;

    protected override colorHDR VisualTint => new(0.95f, 0.3f, 0.28f, 1f);

    public int FlashCount => _flash.Count;

    public string? NoticeText => _noticeSlot is { IsDestroyed: false, ActiveSelf.Value: true } ? _notice?.Text.Value : null;

    public override void OnInit()
    {
        base.OnInit();
        EquipName.Value = "Camera Leave-Out Tool";
    }

    protected override void BuildVisualExtras(Slot visual)
    {
        EnsureBead(visual, "Bead", float3.Up * 0.05f, 0.011f, FlashTint);
    }

    public override bool OnPrimaryPress()
    {
        // presses on a panel go to the panel
        if (ActiveTool?.Laser?.CurrentPointerTarget != null)
            return false;
        var camera = PhotoCamera.MineIn(World);
        if (camera == null)
        {
            Notice(ToolMenuLocale.NoCamera.Resolve());
            return true;
        }
        if (!TryGetAim(out var aim) || Pick(aim.HitSlot, camera) is not { } target)
            return false;
        if (!camera.LeftOut.Contains(target) && !Guarded(() => camera.LeftOut.Add(target)))
            return true;
        Flash(target);
        return true;
    }

    // nothing to put back, press falls through so the menu still opens in VR
    public override bool OnSecondaryPress()
    {
        if (ActiveTool?.Laser?.CurrentPointerTarget != null)
            return false;
        var camera = PhotoCamera.MineIn(World);
        if (camera == null || !TryGetAim(out var aim))
            return false;
        for (var slot = aim.HitSlot; slot != null; slot = slot.Parent)
        {
            if (!camera.LeftOut.Contains(slot))
                continue;
            var listed = slot;
            Guarded(() => camera.LeftOut.Remove(listed));
            return true;
        }
        return false;
    }

    public override void OnUpdate(float delta)
    {
        base.OnUpdate(delta);
        double now = World?.Time.TotalTime ?? 0.0;
        if (_flash.Count > 0)
        {
            double left = 1.0 - (now - _flashStart) / FlashSeconds;
            if (left <= 0.0)
                EndFlash();
            else
                UpdateFlash((float)left);
        }
        if (_noticeSlot is { IsDestroyed: false } notice && notice.ActiveSelf.Value && now > _noticeUntil)
            notice.ActiveSelf.Value = false;
    }

    public override void OnDestroy()
    {
        EndFlash();
        if (_marks is { IsDestroyed: false })
            _marks.Destroy();
        _marks = null;
        base.OnDestroy();
    }

    // list is shared, so walk up past local-only slots. never the world root or the camera itself
    private static Slot? Pick(Slot? hit, PhotoCamera camera)
    {
        if (hit == null || hit.IsDestroyed || ReferenceEquals(hit, camera.Slot) || hit.IsDescendantOf(camera.Slot))
            return null;
        var person = hit.ActiveUserRoot?.Slot;
        for (var current = hit; current != null && !current.IsRootSlot && !ReferenceEquals(current, person); current = current.Parent)
        {
            var grab = current.GetComponent<Grabbable>();
            bool marked = current.GetComponent<ObjectRoot>() != null || grab != null;
            if (marked && (person == null || grab is { IsGrabbed: true }))
                return Shared(current);
        }
        return Shared(person ?? hit);
    }

    private static Slot? Shared(Slot? slot)
    {
        while (slot != null && slot.IsLocalElement)
            slot = slot.Parent;
        return slot == null || slot.IsRootSlot ? null : slot;
    }

    // EYES-ONLY MARKS
    // one local slot for everything this tool draws, never sent, never saved, never filmed

    private Slot? Marks()
    {
        if (_marks is { IsDestroyed: false })
            return _marks;
        var root = World?.RootSlot;
        if (root == null)
            return null;
        _marks = root.AddLocalSlot("Leave-Out Marks");
        _marks.AttachComponent<RenderLayerOverride>().Layer.Value = RenderLayerOverride.EyesOnlyLayer;
        return _marks;
    }

    // every mesh under it redrawn in the flash colour, a box when there's no mesh to copy (skinned body, bare
    // collider), follows it and fades
    private void Flash(Slot target)
    {
        EndFlash();
        var marks = Marks();
        if (marks == null)
            return;
        if (_flashMaterial is not { IsDestroyed: false } material)
        {
            material = marks.AttachComponent<OverlayUnlitMaterial>();
            material.UseVertexColor.Value = false;
            _flashMaterial = material;
        }
        CopyMeshes(target, marks, material);
        if (_flash.Count == 0 && SlotBoundsHelper.TryComputeLocalBounds(target, out var bounds))
        {
            var copy = marks.AddLocalSlot("Flash");
            var box = copy.AddLocalSlot("Box");
            box.LocalPosition.Value = bounds.Center;
            var mesh = box.AttachComponent<BoxMesh>();
            mesh.Size.Value = bounds.Size;
            Draw(box, mesh, 1, material);
            _flash.Add((target, copy));
        }
        _flashStart = World?.Time.TotalTime ?? 0.0;
        UpdateFlash(1f);
    }

    private void CopyMeshes(Slot slot, Slot marks, OverlayUnlitMaterial material)
    {
        if (slot.IsDestroyed || !slot.IsActive || _flash.Count >= FlashPartLimit)
            return;
        foreach (var component in slot.Components)
        {
            if (_flash.Count >= FlashPartLimit)
                return;
            if (component is not MeshRenderer { IsDestroyed: false } renderer || !renderer.Enabled.Value || renderer.Mesh.Target == null)
                continue;
            var copy = marks.AddLocalSlot("Flash");
            Draw(copy, renderer.Mesh.Target, System.Math.Max(renderer.Materials.Count, 1), material);
            _flash.Add((slot, copy));
        }
        foreach (var child in slot.Children)
            CopyMeshes(child, marks, material);
        foreach (var child in slot.LocalChildren)
            CopyMeshes(child, marks, material);
    }

    private static void Draw(Slot slot, Component mesh, int surfaces, OverlayUnlitMaterial material)
    {
        var renderer = slot.AttachComponent<MeshRenderer>();
        renderer.Mesh.Target = mesh;
        for (int i = 0; i < surfaces; i++)
            renderer.Materials.Add(material);
        renderer.ShadowCastMode.Value = ShadowCastMode.Off;
    }

    private void UpdateFlash(float strength)
    {
        if (_flashMaterial is { IsDestroyed: false } material)
        {
            material.FrontTintColor.Value = new colorHDR(FlashTint.r * strength, FlashTint.g * strength, FlashTint.b * strength, strength);
            float behind = strength * 0.4f;
            material.BehindTintColor.Value = new colorHDR(FlashTint.r * behind, FlashTint.g * behind, FlashTint.b * behind, behind);
        }
        // marks slot sits at the world origin, so a copy's local pose = its source's world pose
        foreach (var (source, copy) in _flash)
        {
            if (source.IsDestroyed || copy.IsDestroyed)
                continue;
            copy.LocalPosition.Value = source.GlobalPosition;
            copy.LocalRotation.Value = source.GlobalRotation;
            copy.LocalScale.Value = source.GlobalScale;
        }
    }

    private void EndFlash()
    {
        foreach (var (_, copy) in _flash)
        {
            if (!copy.IsDestroyed)
                copy.Destroy();
        }
        _flash.Clear();
    }

    // local-only note by the pointer
    private void Notice(string text)
    {
        LumoraLogger.Log($"Camera Leave-Out Tool: {text}");
        var marks = Marks();
        if (marks == null)
            return;
        if (_noticeSlot is not { IsDestroyed: false } || _notice == null)
        {
            _noticeSlot = marks.AddLocalSlot("Notice");
            _notice = _noticeSlot.AttachComponent<TextRenderer>();
            var font = _noticeSlot.AttachComponent<FontProvider>();
            font.URL.Value = ImportDialog.ResolveFontUrl(World) ?? DashTheme.FontRegular;
            _notice.Font.Target = font;
            _notice.Size.Value = 0.018f;
            _notice.Color.Value = DashTheme.Warning;
            _notice.HorizontalAlign.Value = TextHorizontalAlignment.Center;
            _notice.OutlineThickness.Value = 2f;
            _notice.OutlineColor.Value = new colorHDR(0f, 0f, 0f, 1f);
        }
        var laser = ActiveTool?.Laser;
        var at = laser == null
            ? Tip
            : laser.RayOrigin + laser.RayDirection * MathF.Min(laser.CurrentHitSlot != null ? laser.CurrentHitDistance : NoticeReach, NoticeReach);
        _noticeSlot.LocalPosition.Value = at + float3.Up * 0.04f;
        // text reads along its +Z, so turn it about up toward the viewer
        if (World?.LocalUser?.Root?.HeadPosition is { } eye)
        {
            var toViewer = eye - at;
            toViewer.y = 0f;
            if (toViewer.LengthSquared > 1e-8f)
                _noticeSlot.LocalRotation.Value = floatQ.AxisAngleRad(float3.Up, MathF.Atan2(toViewer.x, toViewer.z));
        }
        _noticeSlot.ActiveSelf.Value = true;
        _notice.Text.Value = text;
        _noticeUntil = (World?.Time.TotalTime ?? 0.0) + NoticeSeconds;
    }
}
