// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Lumora.Core.Assets;
using Lumora.Core.Math;

namespace Lumora.Core.Components.Interaction;

// each stroke owns its material so later brush edits and saving the stroke on its own dont change how it looks
public static class StrokeLook
{
    public static void Apply(Slot slot, MeshRenderer renderer, BrushTip tip, colorHDR colour)
    {
        switch (tip)
        {
            case BrushTip.Ribbon:
            case BrushTip.Fill:
                {
                    // flat things are seen from both sides, and lit as the side you are looking at
                    var material = slot.AttachComponent<LitTwoSidedMaterial>();
                    material.BaseColor.Value = colour;
                    material.Smoothness.Value = tip == BrushTip.Fill ? 0.3f : 0.45f;
                    material.Metallic.Value = 0f;
                    renderer.Materials.Add(material);
                    break;
                }
            case BrushTip.Confetti:
                {
                    // chips carry their own vertex colours, albedo stays white so they come through as is
                    var material = slot.AttachComponent<LitTwoSidedMaterial>();
                    material.BaseColor.Value = new colorHDR(1f, 1f, 1f, 1f);
                    material.VertexColors.Value = VertexColorTarget.Albedo;
                    material.Smoothness.Value = 0.7f;
                    material.Metallic.Value = 0.25f;
                    renderer.Materials.Add(material);
                    break;
                }
            case BrushTip.Neon:
                {
                    // white-hot core inside a soft glow of the colour. core goes past 1 so bloom picks it up
                    // glow is brightest face on and gone at the edges so it reads as light round a line, not a fat
                    // translucent tube
                    var core = slot.AttachComponent<UnlitMaterial>();
                    var hot = new colorHDR(
                        (colour.r * 0.65f + 0.35f) * 2.4f,
                        (colour.g * 0.65f + 0.35f) * 2.4f,
                        (colour.b * 0.65f + 0.35f) * 2.4f, 1f);
                    core.BaseColor.Value = hot;
                    core.UseVertexColor.Value = false;

                    var glow = slot.AttachComponent<UnlitFresnelMaterial>();
                    glow.FacingColor.Value = new colorHDR(colour.r * 1.1f, colour.g * 1.1f, colour.b * 1.1f, 1f);
                    glow.EdgeColor.Value = new colorHDR(0f, 0f, 0f, 0f);
                    glow.FresnelExponent.Value = 1.4f;
                    glow.BlendMode.Value = BlendMode.Additive;
                    glow.DepthWrite.Value = ZWrite.Off;
                    glow.UseVertexColor.Value = false;

                    renderer.Materials.Add(core);
                    renderer.Materials.Add(glow);
                    break;
                }
            case BrushTip.Spline:
                {
                    var material = slot.AttachComponent<LitMaterial>();
                    material.BaseColor.Value = colour;
                    material.Smoothness.Value = 0.8f;
                    material.Metallic.Value = 0.35f;
                    renderer.Materials.Add(material);
                    break;
                }
            default:
                {
                    var material = slot.AttachComponent<LitMaterial>();
                    material.BaseColor.Value = colour;
                    material.Smoothness.Value = 0.55f;
                    material.Metallic.Value = 0.05f;
                    renderer.Materials.Add(material);
                    break;
                }
        }
    }
}
