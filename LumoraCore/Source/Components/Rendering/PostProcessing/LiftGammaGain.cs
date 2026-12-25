// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Lumora.Core.Math;

namespace Lumora.Core.Components;

// shadows, midtones and highlights pushed per channel on the picture as shown. the colour moves each channel, alpha
// moves all three together. Lift lifts the darks, Gamma bends the middle, Gain scales the brights - xlinka
[ComponentCategory("Rendering/Post Processing")]
public class LiftGammaGain : PostLookEffect
{
    // black with alpha 0 leaves it
    public readonly Sync<colorHDR?> Lift;

    // white with alpha 0 leaves it
    public readonly Sync<colorHDR?> Gamma;

    // white with alpha 0 leaves it
    public readonly Sync<colorHDR?> Gain;

    public LiftGammaGain()
    {
        Lift = new Sync<colorHDR?>(this, null);
        Gamma = new Sync<colorHDR?>(this, null);
        Gain = new Sync<colorHDR?>(this, null);
    }

    public override void Contribute(PostLookLayer layer)
    {
        if (Lift.Value is { } lift)
        {
            layer.Lift = new float3(lift.r, lift.g, lift.b);
            layer.LiftOffset = lift.a;
        }
        if (Gamma.Value is { } gamma)
        {
            layer.Gamma = new float3(gamma.r, gamma.g, gamma.b);
            layer.GammaOffset = gamma.a;
        }
        if (Gain.Value is { } gain)
        {
            layer.Gain = new float3(gain.r, gain.g, gain.b);
            layer.GainOffset = gain.a;
        }
    }
}
