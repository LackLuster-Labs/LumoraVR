// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Lumora.Core.Math;
using Lumora.Script;

namespace Lumora.Core.Components;

// lays the effect components on its own slot over the world's look where it reaches, whole inside, fading out over
// BlendDistance past its edge, times Weight. zones go on after the world's PostProcessing lowest Priority first, ties
// to the lower RefID. a PostProcessingEffect on the same slot only draws while the view is in reach - xlinka
[ComponentCategory("Rendering/Post Processing")]
public class PostProcessingZone : ImplementableComponent
{
    public readonly Sync<PostProcessingZoneShape> Shape;

    // Box, along the slot's own axes before its scale
    [Quantity(typeof(DistanceKind))]
    public readonly Sync<float3> Size;

    // Sphere, before the slot's largest scale
    [Quantity(typeof(DistanceKind))]
    public readonly Sync<float> Radius;

    [Quantity(typeof(DistanceKind))]
    public readonly Sync<float> BlendDistance;

    [Range(0f, 1f, "0.00")]
    public readonly Sync<float> Weight;

    public readonly Sync<int> Priority;

    public PostProcessingZone()
    {
        Shape = new Sync<PostProcessingZoneShape>(this, PostProcessingZoneShape.Box);
        Size = new Sync<float3>(this, float3.One);
        Radius = new Sync<float>(this, 0.5f);
        BlendDistance = new Sync<float>(this, 0f);
        Weight = new Sync<float>(this, 1f);
        Priority = new Sync<int>(this, 0);
    }

    public void Contribute(PostLookLayer layer) => PostLookResolver.CollectEffects(Slot, layer);
}
