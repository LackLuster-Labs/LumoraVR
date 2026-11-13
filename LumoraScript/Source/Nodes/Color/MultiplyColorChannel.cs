// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Lumora.Core.Math;

namespace Lumora.Script;

// RGB scales all three, hue/saturation/brightness are HSV. alpha kept unless its the channel
// result clamped, 0..1 on a color. on HDR rgb and brightness 0 and up, alpha 0..1. hue wraps
[Node("Color/Channels/Multiply Channel", Description = "The color with one part multiplied by the amount.",
    Keywords = "hue, shift hue, saturation, brightness, value, alpha, opacity, tint, red, green, blue")]
public sealed class MultiplyColorChannel : ValueNode
{
    [return: Port("color")]
    public static color Run(color value, ColorChannel channel, float amount = 1f)
        => ColorChannelEdit.Apply(value, channel, ColorChannelEdit.Op.Multiply, amount);

    [return: Port("color")]
    public static colorHDR Run(colorHDR value, ColorChannel channel, float amount = 1f)
        => ColorChannelEdit.Apply(value, channel, ColorChannelEdit.Op.Multiply, amount);
}
