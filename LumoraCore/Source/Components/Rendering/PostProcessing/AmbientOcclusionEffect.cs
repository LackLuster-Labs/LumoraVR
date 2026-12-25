// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

namespace Lumora.Core.Components;

// the shading in corners and creases, only while the viewer has Ambient Occlusion turned on in settings. a world can
// make it stronger, weaker or gone, never turn it on for someone who has it off. never drawn on standalone headsets
[ComponentCategory("Rendering/Post Processing")]
public class AmbientOcclusionEffect : PostLookEffect
{
    // times the viewer's own strength, 0 is none in this world
    [Range(0f, 4f, "0.00")]
    public readonly Sync<float?> Intensity;

    // metres the shading reaches out from a crease, 1 when unset
    [Range(0.05f, 8f, "0.00")]
    public readonly Sync<float?> Radius;

    public AmbientOcclusionEffect()
    {
        Intensity = new Sync<float?>(this, null);
        Radius = new Sync<float?>(this, null);
    }

    public override void Contribute(PostLookLayer layer)
    {
        if (Intensity.Value is { } intensity)
            layer.OcclusionIntensity = intensity;
        if (Radius.Value is { } radius)
            layer.OcclusionRadius = radius;
    }
}
