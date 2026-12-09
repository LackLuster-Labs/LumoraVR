// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using Lumora.Core.Assets;
using Lumora.Core.Components.Assets;
using Lumora.Core.Components.Meshes;
using Lumora.Core.Components.UI;
using Lumora.Core.Math;
using Lumora.Core.Physics;

namespace Lumora.Core.Components.Audio;

[ComponentCategory("Audio")]
public sealed class AudioClipOrb : Component
{
    public const float Radius = 0.045f;

    private const float CoreRadius = 0.013f;
    private const float LabelSize = 0.016f;

    public IAssetProvider<AudioClip>? Clip => Slot?.GetComponent<StaticAudioClip>() is { IsDestroyed: false } clip ? clip : null;

    private Slot? _label;

    // label turns to the local viewer. beads get held up close to read, and a billboard on your own body faces where
    // you face
    // so a bead in hand would show you its back
    public override void OnUpdate(float delta)
    {
        base.OnUpdate(delta);
        var world = World;
        var head = world?.LocalUser?.Root?.HeadSlot;
        if (world == null || head == null || head.IsDestroyed || Slot == null)
            return;
        if (_label == null || _label.IsDestroyed)
            _label = Slot.FindChild("Label", recursive: false);
        var label = _label;
        if (label?.Parent == null || !Utility.UserFacing.TryLookRotation(label.GlobalPosition, head.GlobalPosition, float3.Up, yawOnly: true, out var facing))
            return;
        var local = label.Parent.GlobalRotation.Inverse * facing;
        float dot = floatQ.Dot(local, label.LocalRotation.Value);
        if (1f - MathF.Abs(dot) < 1e-6f)
            return;
        // per-machine rotation for the local viewer, nothing sent
        using var bypass = world.DataModelPermissions?.EnterSystemBypass();
        label.LocalRotation.SetValueSilently(local, change: true);
    }

    public static AudioClipOrb Build(Slot slot, Uri clip, string label)
    {
        var root = slot.GetComponent<ObjectRoot>() ?? slot.AttachComponent<ObjectRoot>();
        if (string.IsNullOrEmpty(root.ObjectName.Value))
            root.ObjectName.Value = label;

        var provider = slot.AttachComponent<StaticAudioClip>();
        provider.URL.Value = clip;

        // visuals live under a child slot so the clip is the only asset on the bead slot
        // dropping the bead on a mesh or material field gives them nothing
        var beadSlot = slot.AddSlot("Bead");
        var bead = beadSlot.AttachComponent<SphereMesh>();
        bead.Radius.Value = Radius;
        bead.Segments.Value = 32;
        bead.Rings.Value = 16;
        var glass = beadSlot.AttachComponent<UnlitFresnelMaterial>();
        var rim = DashTheme.MeshTint(DashTheme.IconTeal);
        glass.EdgeColor.Value = new colorHDR(rim.r, rim.g, rim.b, 0.95f);
        glass.FacingColor.Value = new colorHDR(rim.r, rim.g, rim.b, 0.08f);
        glass.BlendMode.Value = BlendMode.Alpha;
        var renderer = beadSlot.AttachComponent<MeshRenderer>();
        renderer.Mesh.Target = bead;
        renderer.Material.Target = glass;
        renderer.ShadowCastMode.Value = ShadowCastMode.Off;

        var collider = slot.AttachComponent<SphereCollider>();
        collider.Radius.Value = Radius;
        collider.Type.Value = ColliderType.Trigger;

        var grab = slot.AttachComponent<Grabbable>();
        grab.AllowGrab.Value = true;
        grab.Scalable.Value = true;

        var coreSlot = slot.AddSlot("Core");
        var core = coreSlot.AttachComponent<SphereMesh>();
        core.Radius.Value = CoreRadius;
        core.Segments.Value = 16;
        core.Rings.Value = 8;
        var glow = coreSlot.AttachComponent<UnlitMaterial>();
        glow.BaseColor.Value = DashTheme.MeshTint(DashTheme.IconTeal);
        var coreRenderer = coreSlot.AttachComponent<MeshRenderer>();
        coreRenderer.Mesh.Target = core;
        coreRenderer.Material.Target = glow;
        coreRenderer.ShadowCastMode.Value = ShadowCastMode.Off;

        var labelSlot = slot.AddSlot("Label");
        labelSlot.LocalPosition.Value = new float3(0f, -(Radius + LabelSize * 1.2f), 0f);
        // text with no font draws nothing, so the bead gets its own
        var font = labelSlot.AttachComponent<FontProvider>();
        font.URL.Value = DashTheme.FontSemibold;
        font.FallbackURLs.Add(DashTheme.FontRegular);
        var text = labelSlot.AttachComponent<TextRenderer>();
        text.Font.Target = font;
        text.OutlineColor.Value = new colorHDR(0f, 0f, 0f, 0.85f);
        text.OutlineThickness.Value = 2f;
        text.Text.Value = label;
        text.Size.Value = LabelSize;
        text.Color.Value = color.White;
        text.HorizontalAlign.Value = Helio.UI.TextHorizontalAlignment.Center;
        text.VerticalAlign.Value = Helio.UI.TextVerticalAlignment.Top;

        return slot.AttachComponent<AudioClipOrb>();
    }
}
