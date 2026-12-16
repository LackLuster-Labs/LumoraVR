// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;

namespace Lumora.Core.Components;

// a first guess at what a thing weighs, from how big it looks. most things are part hollow so its far lighter than water
public static class BodyMass
{
    private const float Density = 200f;

    public static float Guess(Slot? slot)
    {
        if (slot == null || slot.IsDestroyed || !SlotBoundsHelper.TryComputeLocalBounds(slot, out var bounds))
            return 1f;
        var scale = slot.GlobalScale;
        var size = bounds.Size;
        float volume = MathF.Abs(size.x * scale.x) * MathF.Abs(size.y * scale.y) * MathF.Abs(size.z * scale.z);
        // a flat sheet has no volume, count it as 5 mm thick
        float area = MathF.Max(MathF.Abs(size.x * size.y * scale.x * scale.y),
            MathF.Max(MathF.Abs(size.y * size.z * scale.y * scale.z), MathF.Abs(size.x * size.z * scale.x * scale.z)));
        volume = MathF.Max(volume, area * 0.005f);
        return float.IsFinite(volume) ? Round(System.Math.Clamp(volume * Density, 0.05f, 20000f)) : 1f;
    }

    // two figures, a guess shouldnt read like a measurement
    internal static float Round(float value)
    {
        if (!(value > 0f))
            return value;
        float step = MathF.Pow(10f, MathF.Floor(MathF.Log10(value)) - 1f);
        return MathF.Round(value / step) * step;
    }
}
