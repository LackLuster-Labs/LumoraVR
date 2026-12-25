// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

namespace Lumora.Core.Components;

// a moving speckle over the view like film stock, on desktop and in headsets, never on cameras. both eyes get the same
// speckle so it sits flat on the view
[ComponentCategory("Rendering/Post Processing")]
public class FilmGrain : PostLookEffect
{
    // 0 none, 1 heavy
    [Range(0f, 1f, "0.00")]
    public readonly Sync<float?> Intensity;

    // pixels across a speck, 1 when unset
    [Range(1f, 8f, "0.0")]
    public readonly Sync<float?> Size;

    // on, each colour speckles on its own. off, the speckle is grey
    public readonly Sync<bool?> Colored;

    public FilmGrain()
    {
        Intensity = new Sync<float?>(this, null);
        Size = new Sync<float?>(this, null);
        Colored = new Sync<bool?>(this, null);
    }

    public override void Contribute(PostLookLayer layer)
    {
        if (Intensity.Value is { } intensity)
            layer.GrainIntensity = intensity;
        if (Size.Value is { } size)
            layer.GrainSize = size;
        if (Colored.Value is { } colored)
            layer.GrainColored = colored;
    }
}
