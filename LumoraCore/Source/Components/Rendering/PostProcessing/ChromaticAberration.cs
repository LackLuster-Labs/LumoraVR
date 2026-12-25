// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

namespace Lumora.Core.Components;

// red and blue fringes pulling apart towards the edges of the view like a cheap lens, on desktop and in headsets, never
// on cameras. it copies the view to read it, so it costs a full screen copy each frame while it shows
[ComponentCategory("Rendering/Post Processing")]
public class ChromaticAberration : PostLookEffect
{
    // 0 none. at 1 red and blue each sit about 1.5% of the view off at its edges, outward and inward
    [Range(0f, 1f, "0.00")]
    public readonly Sync<float?> Intensity;

    public ChromaticAberration()
    {
        Intensity = new Sync<float?>(this, null);
    }

    public override void Contribute(PostLookLayer layer)
    {
        if (Intensity.Value is { } intensity)
            layer.Aberration = intensity;
    }
}
