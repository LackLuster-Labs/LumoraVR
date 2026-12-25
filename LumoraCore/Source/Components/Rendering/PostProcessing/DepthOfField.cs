// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

namespace Lumora.Core.Components;

// blur in front of and behind what is in focus. desktop view and cameras only: in a headset the eyes focus for
// themselves and a fixed focus is uncomfortable. never on standalone headsets. adding it turns it on, a zone fades
// it in - xlinka
[ComponentCategory("Rendering/Post Processing")]
public class DepthOfField : PostLookEffect
{
    // metres to the middle of what is sharp, 10 when unset
    [Range(0.1f, 100f, "0.0")]
    public readonly Sync<float?> FocusDistance;

    // metres of depth kept fully sharp round the focus, 0 when unset
    [Range(0f, 50f, "0.0")]
    public readonly Sync<float?> FocusRange;

    // metres past the sharp part the blur takes to reach full, 5 when unset
    [Range(0f, 50f, "0.0")]
    public readonly Sync<float?> Falloff;

    // how strong the full blur is, 0.1 when unset
    [Range(0f, 1f, "0.00")]
    public readonly Sync<float?> Amount;

    // blur what is nearer than the focus, off when unset
    public readonly Sync<bool?> NearBlur;

    // blur what is further than the focus, on when unset
    public readonly Sync<bool?> FarBlur;

    public DepthOfField()
    {
        FocusDistance = new Sync<float?>(this, null);
        FocusRange = new Sync<float?>(this, null);
        Falloff = new Sync<float?>(this, null);
        Amount = new Sync<float?>(this, null);
        NearBlur = new Sync<bool?>(this, null);
        FarBlur = new Sync<bool?>(this, null);
    }

    public override void Contribute(PostLookLayer layer)
    {
        layer.DepthOfField = 1f;
        if (FocusDistance.Value is { } focus)
            layer.FocusDistance = focus;
        if (FocusRange.Value is { } range)
            layer.FocusRange = range;
        if (Falloff.Value is { } falloff)
            layer.FocusFalloff = falloff;
        if (Amount.Value is { } amount)
            layer.BlurAmount = amount;
        if (NearBlur.Value is { } near)
            layer.NearBlur = near;
        if (FarBlur.Value is { } far)
            layer.FarBlur = far;
    }
}
