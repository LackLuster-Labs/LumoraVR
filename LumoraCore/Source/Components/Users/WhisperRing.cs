// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Lumora.Core.Audio;
using Lumora.Core.Assets;
using Lumora.Core.Components.Meshes;
using Lumora.Core.Components.UI;
using Lumora.Core.Math;

namespace Lumora.Core.Components;

// the whisper range on the floor, same radius the host cuts at. local slots like the nameplate, built the first time
// someone whispers and only switched on and off after -xlinka
internal sealed class WhisperRing
{
    private const float LineHalf = 0.012f;
    private const float GlowBand = 0.11f;
    // off the floor so it never fights it
    private const float Lift = 0.01f;

    private Slot? _slot;

    public void Show(Slot userRoot, in float3 floor)
    {
        if (_slot == null || _slot.IsDestroyed)
            _slot = Build(userRoot);
        var slot = _slot;
        if (!slot.ActiveSelf.Value)
            slot.ActiveSelf.Value = true;

        // world size and level whatever the person's size or tilt
        var at = new float3(floor.x, floor.y + Lift, floor.z);
        if ((slot.GlobalPosition - at).LengthSquared > 1e-8f)
            slot.GlobalPosition = at;
        if (1f - System.MathF.Abs(floatQ.Dot(slot.GlobalRotation, floatQ.Identity)) > 1e-6f)
            slot.GlobalRotation = floatQ.Identity;
        if ((slot.GlobalScale - float3.One).LengthSquared > 1e-8f)
            slot.GlobalScale = float3.One;
    }

    public void Hide()
    {
        if (_slot is { IsDestroyed: false } slot && slot.ActiveSelf.Value)
            slot.ActiveSelf.Value = false;
    }

    private static Slot Build(Slot userRoot)
    {
        var slot = userRoot.AddLocalSlot("Whisper Ring");
        slot.Persistent.Value = false;
        var hue = DashTheme.MeshTint(DashTheme.IconBlue);

        // blended in linear light a saturated blue reads far stronger than its alpha, these land on the agreed look
        float radius = WhisperReach.Radius;
        Part(slot, "Fill", 0f, radius - LineHalf, Solid(slot, hue, 0.025f), 0);

        var ramp = slot.AttachComponent<GradientRampTexture>();
        ramp.From.Value = new color(hue.r, hue.g, hue.b, 0.11f);
        ramp.To.Value = new color(hue.r, hue.g, hue.b, 0f);
        ramp.Exponent.Value = 0.7f;
        var glow = slot.AttachComponent<UnlitMaterial>();
        glow.BaseColor.Value = new colorHDR(1f, 1f, 1f, 1f);
        glow.BaseTexture.Target = ramp;
        glow.BlendMode.Value = BlendMode.Alpha;
        Part(slot, "Glow", radius - GlowBand, radius - LineHalf, glow, 1);

        Part(slot, "Edge", radius - LineHalf, radius + LineHalf, Solid(slot, hue, 0.85f), 2);
        return slot;
    }

    private static UnlitMaterial Solid(Slot slot, in colorHDR hue, float alpha)
    {
        var material = slot.AttachComponent<UnlitMaterial>();
        material.BaseColor.Value = new colorHDR(hue.r, hue.g, hue.b, alpha);
        material.BlendMode.Value = BlendMode.Alpha;
        return material;
    }

    private static void Part(Slot parent, string name, float inner, float outer, UnlitMaterial material, int order)
    {
        var slot = parent.AddLocalSlot(name);
        slot.Persistent.Value = false;
        var mesh = slot.AttachComponent<RingMesh>();
        mesh.InnerRadius.Value = inner;
        mesh.OuterRadius.Value = outer;
        mesh.Height.Value = 0f;
        mesh.Segments.Value = 96;
        var renderer = slot.AttachComponent<MeshRenderer>();
        renderer.Mesh.Target = mesh;
        renderer.Material.Target = material;
        renderer.ShadowCastMode.Value = ShadowCastMode.Off;
        renderer.SortingOrder.Value = order;
    }
}
