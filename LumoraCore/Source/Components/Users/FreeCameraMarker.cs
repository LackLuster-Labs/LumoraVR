// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using Lumora.Core.Assets;
using Lumora.Core.Components.Avatar;
using Lumora.Core.Components.Meshes;
using Lumora.Core.Components.UI;
using Lumora.Core.Math;

namespace Lumora.Core.Components;

// someones free camera for everyone else, a lens with their real nameplate on a stem and rings while the voice is
// there. local slots, built the first time the camera flies -xlinka
internal sealed class FreeCameraMarker
{
    private const float LensRadius = 0.06f;
    private const float StemFrom = 0.085f;
    private const float StemTo = 0.15f;
    private const float PlateGap = 0.008f;
    private const float PlateTextSize = 0.045f;
    // same reach as a worn plate's default
    private const float PlateViewDistance = 40f;

    private static readonly floatQ Upright = floatQ.AxisAngle(float3.Right, System.MathF.PI * 0.5f);

    private Slot? _slot;
    private Slot? _voiceRings;
    private Slot? _plate;
    private NameplateBody? _body;
    private NameplateLook _look;
    private bool _hasLook;
    private readonly List<NameplateBadge> _chips = new();

    public void Show(UserRoot root, User user, in float3 at, bool voiceHere, double now)
    {
        if (_slot == null || _slot.IsDestroyed)
        {
            _slot = Build(root.Slot, root.World);
            _hasLook = false;
        }
        var slot = _slot;
        if (!slot.ActiveSelf.Value)
            slot.ActiveSelf.Value = true;
        if ((slot.GlobalPosition - at).LengthSquared > 1e-8f)
            slot.GlobalPosition = at;
        if ((slot.GlobalScale - float3.One).LengthSquared > 1e-8f)
            slot.GlobalScale = float3.One;
        if (_voiceRings != null && _voiceRings.ActiveSelf.Value != voiceHere)
            _voiceRings.ActiveSelf.Value = voiceHere;

        if (_body == null)
            return;
        var look = LookOf(user);
        if (!_hasLook || !look.Equals(_look))
        {
            _look = look;
            _hasLook = true;
            _body.Apply(look);
            _chips.Clear();
            _chips.Add(NameplateBadge.Icon("freecam", "camera", DashTheme.TextDim, 2));
            _body.SetBadges(_chips);
        }
        _body.Update(now);
        SitOnStem();
    }

    // the plate's lowest point, panel or picture, sits just over the stem. both move when the name shapes
    private void SitOnStem()
    {
        if (_plate == null || _body == null)
            return;
        float bottom = MathF.Min(-_body.FaceSize.y * 0.5f, _body.PictureCentre.y - _body.PictureRadius);
        float y = StemTo + PlateGap - bottom;
        if (MathF.Abs(_plate.LocalPosition.Value.y - y) > 0.0005f)
            _plate.LocalPosition.Value = new float3(0f, y, 0f);
    }

    public void Hide()
    {
        if (_slot is { IsDestroyed: false } slot && slot.ActiveSelf.Value)
            slot.ActiveSelf.Value = false;
    }

    private static NameplateLook LookOf(User user)
        => NameplateLook.ForAccount(user.UserName.Value ?? string.Empty, user.AccountId.Value, user.NameColor.Value,
            user.IsGuest, user.IsStaff.Value, user.IsSupporter.Value, user.SupporterColor.Value, user.SupporterStyle.Value,
            string.Empty, user.PictureHash.Value, user.PictureMoves.Value, user.Titles.Value);

    private Slot Build(Slot userRoot, World world)
    {
        var slot = userRoot.AddLocalSlot("Free Camera Marker");
        slot.Persistent.Value = false;
        slot.AttachComponent<RenderLayerOverride>().Layer.Value = RenderLayerOverride.NameplateLayer;

        var facing = slot.AddLocalSlot("Facing");
        facing.Persistent.Value = false;
        facing.AttachComponent<FaceLocalUser>();

        var ink = DashTheme.MeshTint(DashTheme.Text);
        var accent = DashTheme.MeshTint(DashTheme.Accent);

        _voiceRings = facing.AddLocalSlot("Voice");
        _voiceRings.Persistent.Value = false;
        Disc(_voiceRings, "Halo", LensRadius * 1.9f, -0.002f, float2.Zero, accent, 0.10f, 0);
        Ring(_voiceRings, "Inner", LensRadius * 1.52f, LensRadius * 1.6f, accent, 0.55f, 1);
        Ring(_voiceRings, "Outer", LensRadius * 1.72f, LensRadius * 1.79f, accent, 0.30f, 1);
        _voiceRings.ActiveSelf.Value = false;

        Disc(facing, "Rim", LensRadius * 1.18f, 0f, float2.Zero, ink, 1f, 2);
        Disc(facing, "Lens", LensRadius, 0.001f, float2.Zero, Srgb(28, 26, 40), 1f, 3);
        Disc(facing, "Glass", LensRadius * 0.55f, 0.002f, float2.Zero, Srgb(70, 64, 130), 1f, 4);
        Disc(facing, "Glint", LensRadius * 0.16f, 0.003f, new float2(-LensRadius * 0.28f, LensRadius * 0.28f), Srgb(200, 196, 255), 1f, 5);

        var stem = facing.AddLocalSlot("Stem");
        stem.Persistent.Value = false;
        stem.LocalPosition.Value = new float3(0f, (StemFrom + StemTo) * 0.5f, 0f);
        var quad = stem.AttachComponent<QuadMesh>();
        quad.Size.Value = new float2(0.003f, StemTo - StemFrom);
        quad.DoubleSided.Value = true;
        Render(stem, quad, Solid(stem, ink, 0.45f), 2);

        var theme = NameplateTheme.For(world);
        if (theme != null)
        {
            var plate = facing.AddLocalSlot("Plate");
            plate.Persistent.Value = false;
            plate.LocalPosition.Value = new float3(0f, StemTo + PlateGap + PlateTextSize, 0f);
            _plate = plate;
            _body = new NameplateBody(plate, theme, PlateTextSize);
            _body.SetViewDistance(PlateViewDistance);
        }
        return slot;
    }

    private static colorHDR Srgb(int r, int g, int b) => new(r / 255f, g / 255f, b / 255f, 1f);

    private static UnlitMaterial Solid(Slot slot, in colorHDR hue, float alpha)
    {
        var material = slot.AttachComponent<UnlitMaterial>();
        material.BaseColor.Value = new colorHDR(hue.r, hue.g, hue.b, alpha);
        material.BlendMode.Value = alpha < 1f ? BlendMode.Alpha : BlendMode.Opaque;
        material.Culling.Value = Culling.None;
        return material;
    }

    private static void Disc(Slot parent, string name, float radius, float forward, float2 offset, in colorHDR hue, float alpha, int order)
    {
        var slot = parent.AddLocalSlot(name);
        slot.Persistent.Value = false;
        slot.LocalPosition.Value = new float3(offset.x, offset.y, forward);
        var mesh = slot.AttachComponent<CircleMesh>();
        mesh.Radius.Value = radius;
        mesh.Segments.Value = 40;
        Render(slot, mesh, Solid(slot, hue, alpha), order);
    }

    private static void Ring(Slot parent, string name, float inner, float outer, in colorHDR hue, float alpha, int order)
    {
        var slot = parent.AddLocalSlot(name);
        slot.Persistent.Value = false;
        slot.LocalRotation.Value = Upright;
        var mesh = slot.AttachComponent<RingMesh>();
        mesh.InnerRadius.Value = inner;
        mesh.OuterRadius.Value = outer;
        mesh.Height.Value = 0f;
        mesh.Segments.Value = 48;
        Render(slot, mesh, Solid(slot, hue, alpha), order);
    }

    private static void Render(Slot slot, ProceduralMesh mesh, UnlitMaterial material, int order)
    {
        var renderer = slot.AttachComponent<MeshRenderer>();
        renderer.Mesh.Target = mesh;
        renderer.Material.Target = material;
        renderer.ShadowCastMode.Value = ShadowCastMode.Off;
        renderer.SortingOrder.Value = order;
    }
}
