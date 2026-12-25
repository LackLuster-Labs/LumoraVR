// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

namespace Lumora.Core.Components;

// warms or cools the light the way a camera's white balance does, baked into the look's colour table
[ComponentCategory("Rendering/Post Processing")]
public class WhiteBalance : PostLookEffect
{
    // minus is bluer, plus is warmer
    [Range(-100f, 100f, "0")]
    public readonly Sync<float?> Temperature;

    // minus is greener, plus is more magenta
    [Range(-100f, 100f, "0")]
    public readonly Sync<float?> Tint;

    public WhiteBalance()
    {
        Temperature = new Sync<float?>(this, null);
        Tint = new Sync<float?>(this, null);
    }

    public override void Contribute(PostLookLayer layer)
    {
        if (Temperature.Value is { } temperature)
            layer.Temperature = temperature;
        if (Tint.Value is { } tint)
            layer.Tint = tint;
    }
}
