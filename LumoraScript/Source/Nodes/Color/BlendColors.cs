// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Lumora.Core.Math;

namespace Lumora.Script;

[Node("Color/Blend", Description = "Blends the source colour over the destination using the selected blending mode.",
    Keywords = "additive, screen, soft additive, multiply, layer, composite, over, alpha")]
public sealed class BlendColors : ValueNode
{
    [return: Port("color")]
    public static color Run(color source, color destination, ColorBlendMode mode = ColorBlendMode.Alpha)
    {
        var blended = Blend(new colorHDR(source.r, source.g, source.b, source.a),
            new colorHDR(destination.r, destination.g, destination.b, destination.a), mode);
        return new color(ColorModels.Unit(blended.r), ColorModels.Unit(blended.g), ColorModels.Unit(blended.b),
            ColorModels.Unit(blended.a));
    }

    [return: Port("color")]
    public static colorHDR Run(colorHDR source, colorHDR destination, ColorBlendMode mode = ColorBlendMode.Alpha)
        => Blend(source, destination, mode);

    private static colorHDR Blend(colorHDR s, colorHDR d, ColorBlendMode mode)
    {
        switch (mode)
        {
            case ColorBlendMode.Alpha:
                float over = ColorModels.Unit(s.a);
                float under = ColorModels.Unit(d.a) * (1f - over);
                float alpha = over + under;
                if (!(alpha > 0f))
                    return new colorHDR(d.r, d.g, d.b, 0f);
                return new colorHDR(Over(s.r, over, d.r, under) / alpha, Over(s.g, over, d.g, under) / alpha,
                    Over(s.b, over, d.b, under) / alpha, alpha);
            case ColorBlendMode.Additive:
                return new colorHDR(s.r + d.r, s.g + d.g, s.b + d.b, ColorModels.Unit(s.a + d.a));
            case ColorBlendMode.Screen:
                return new colorHDR(Screen(s.r, d.r), Screen(s.g, d.g), Screen(s.b, d.b), ColorModels.Unit(s.a + d.a));
            case ColorBlendMode.Multiply:
                return s * d;
            default:
                return d;
        }
    }

    // a side with no weight adds nothing, 0 * NaN or infinity would be NaN
    private static float Over(float s, float over, float d, float under)
        => (over > 0f ? s * over : 0f) + (under > 0f ? d * under : 0f);

    private static float Screen(float a, float b) => 1f - (1f - ColorModels.Unit(a)) * (1f - ColorModels.Unit(b));
}
