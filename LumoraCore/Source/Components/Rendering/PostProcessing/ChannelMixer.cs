// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Lumora.Core.Math;

namespace Lumora.Core.Components;

// each output channel made from the red, green and blue light coming in, (1, 0, 0) for Red leaves red as it was
[ComponentCategory("Rendering/Post Processing")]
public class ChannelMixer : PostLookEffect
{
    public readonly Sync<float3?> Red;
    public readonly Sync<float3?> Green;
    public readonly Sync<float3?> Blue;

    public ChannelMixer()
    {
        Red = new Sync<float3?>(this, null);
        Green = new Sync<float3?>(this, null);
        Blue = new Sync<float3?>(this, null);
    }

    public override void Contribute(PostLookLayer layer)
    {
        if (Red.Value is { } red)
            layer.MixRed = red;
        if (Green.Value is { } green)
            layer.MixGreen = green;
        if (Blue.Value is { } blue)
            layer.MixBlue = blue;
    }
}
