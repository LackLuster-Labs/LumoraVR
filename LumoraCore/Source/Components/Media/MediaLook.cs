// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Lumora.Core.Assets;
using Lumora.Core.Components.Assets;
using Lumora.Core.Components.Meshes;
using Lumora.Core.Components.UI;
using Lumora.Core.Math;

namespace Lumora.Core.Components.Media;

internal static class MediaLook
{
    private static color Ink(int rgb, float a = 1f)
        => new color(((rgb >> 16) & 255) / 255f, ((rgb >> 8) & 255) / 255f, (rgb & 255) / 255f, 1f).ToLinear().WithAlpha(a);

    // two colours on purpose, so nobody turns it down for the whole room by accident
    public static readonly color Mine = Ink(0x4FD1B8);
    public static readonly color Room = Ink(0xF2B04A);

    public static readonly color Frame = Ink(0x1B1929);
    public static readonly color Dark = Ink(0x12111B);
    // looks like 85% over a bright picture, the blend is linear so it has to be this high
    public static readonly color Pill = Ink(0x14121F, 0.965f);
    public static readonly color Card = Ink(0x1A1926);
    public static readonly color CardRim = Ink(0x3B3950);
    public static readonly color Well = Ink(0x0B0A12);
    public static readonly color Rim = color.White.WithAlpha(0.035f);
    public static readonly color Seat = color.White.WithAlpha(0.018f);
    public static readonly color Text = Ink(0xF3F1FB);
    public static readonly color Dim = Ink(0xB5B1CC);
    public static readonly color Faint = Ink(0x7D7A99);
    public static readonly color Mark = Ink(0x5F5A80);
    public static readonly color Track = color.White.WithAlpha(0.085f);
    public static readonly color Loaded = color.White.WithAlpha(0.14f);
    public static readonly color Hover = color.White.WithAlpha(0.06f);

    // share of the pictures width
    public const float FrameShare = 3.5f / 1040f;
    public const float CornerShare = 14f / 1040f;

    // plain unlit quad, glass would copy the whole view for its blur - xlinka
    public static RoundedQuadMesh Edge(Slot slot, int segments = 8)
    {
        var mesh = slot.GetOrAttachComponent<RoundedQuadMesh>();
        mesh.CornerSegments.Value = segments;
        mesh.DoubleSided.Value = false;
        var material = slot.GetOrAttachComponent<UnlitMaterial>();
        material.BlendMode.Value = BlendMode.Opaque;
        material.Culling.Value = Culling.Back;
        material.BaseColor.Value = DashTheme.MeshTint(Frame);
        var renderer = slot.GetOrAttachComponent<MeshRenderer>();
        renderer.Mesh.Target = mesh;
        renderer.Material.Target = material;
        renderer.ShadowCastMode.Value = ShadowCastMode.Off;
        return mesh;
    }

    public static string Time(double seconds)
    {
        if (!double.IsFinite(seconds) || seconds < 0.0)
            return "0:00";
        int total = (int)seconds;
        int hours = total / 3600, minutes = total / 60 % 60;
        return hours > 0 ? $"{hours}:{minutes:00}:{total % 60:00}" : $"{minutes}:{total % 60:00}";
    }
}
