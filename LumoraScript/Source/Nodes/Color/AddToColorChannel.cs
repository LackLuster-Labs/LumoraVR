// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Lumora.Core.Math;

namespace Lumora.Script;

// RGB adds to all three, hue/saturation/brightness are HSV. alpha kept unless its the channel
// result clamped, 0..1 on a color. on HDR rgb and brightness 0 and up, alpha 0..1. hue wraps
[Node("Color/Channels/Add To Channel", Description = "The color with the amount added to one part.",
    Keywords = "hue, shift hue, saturation, brightness, value, alpha, opacity, tint, red, green, blue")]
public sealed class AddToColorChannel : ValueNode
{
    [return: Port("color")]
    public static color Run(color value, ColorChannel channel, float amount)
        => ColorChannelEdit.Apply(value, channel, ColorChannelEdit.Op.Add, amount);

    [return: Port("color")]
    public static colorHDR Run(colorHDR value, ColorChannel channel, float amount)
        => ColorChannelEdit.Apply(value, channel, ColorChannelEdit.Op.Add, amount);
}
