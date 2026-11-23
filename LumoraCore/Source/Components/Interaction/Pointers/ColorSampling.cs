// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Lumora.Core.Assets;
using Lumora.Core.Input;
using Lumora.Core.Math;

namespace Lumora.Core.Components;

public static class ColorSampling
{
    // parent walk limit for a colour lookup, a stray slot in a rig finds its owner
    // without climbing to a skybox material on the world root -xlinka
    private const int MaxParentWalk = 16;

    public static bool TrySampleSlot(Slot? hitSlot, out colorHDR color)
        => TrySampleSlot(hitSlot, out color, out _);

    public static bool TrySampleSlot(Slot? hitSlot, out colorHDR color, out bool textured)
    {
        var current = hitSlot;
        for (int depth = 0; current != null && depth < MaxParentWalk; depth++, current = current.Parent)
        {
            if (current.IsDestroyed)
            {
                break;
            }
            if (TrySampleRenderers(current, out color, out textured) || TrySampleComponents(current, out color, out textured))
            {
                return true;
            }
        }

        color = colorHDR.White;
        textured = false;
        return false;
    }

    // pixel the local view shows at that point
    // false with no sampler wired, no camera, a point off screen or behind the eye, or a refused readback
    public static bool TrySampleView(float3 worldPoint, out colorHDR color)
    {
        var sampler = Engine.Current?.InputInterface?.ViewColorSampler;
        if (sampler != null && sampler.TrySample(worldPoint, out color))
        {
            return true;
        }

        color = colorHDR.White;
        return false;
    }

    // textured material is usually white albedo so the screen read leads, flat colour is only the fallback -xlinka
    public static bool TrySample(Slot? hitSlot, float3 worldPoint, out colorHDR color)
    {
        bool hasFlat = TrySampleSlot(hitSlot, out var flat, out bool textured);
        if (hasFlat && !textured)
        {
            color = flat;
            return true;
        }
        if (TrySampleView(worldPoint, out color))
        {
            return true;
        }
        if (hasFlat)
        {
            color = flat;
            return true;
        }
        return false;
    }

    private static bool TrySampleRenderers(Slot slot, out colorHDR color, out bool textured)
    {
        foreach (var renderer in slot.GetComponents<MeshRenderer>())
        {
            if (!IsUsable(renderer))
            {
                continue;
            }
            // index the list, never touch MeshRenderer.Material, that accessor ADDS an empty slot-zero entry on an
            // empty list, ffs
            // and a sampler must not edit what it reads
            for (int i = 0; i < renderer.Materials.Count; i++)
            {
                if (TryProvider(renderer.Materials[i], out color, out textured))
                {
                    return true;
                }
            }
        }

        foreach (var skinned in slot.GetComponents<SkinnedMeshRenderer>())
        {
            if (IsUsable(skinned) && TryProvider(skinned.Material.Target, out color, out textured))
            {
                return true;
            }
        }

        color = colorHDR.White;
        textured = false;
        return false;
    }

    private static bool TrySampleComponents(Slot slot, out colorHDR color, out bool textured)
    {
        textured = false;
        foreach (var source in slot.GetComponentsImplementing<IPrimaryColorSource>())
        {
            if (source is Component component && !IsUsable(component))
            {
                continue;
            }
            if (source.TryGetPrimaryColor(out color))
            {
                return true;
            }
        }

        color = colorHDR.White;
        return false;
    }

    private static bool TryProvider(object? provider, out colorHDR color, out bool textured)
    {
        if (provider is IPrimaryColorSource source
            && (provider is not Component component || IsUsable(component))
            && source.TryGetPrimaryColor(out color))
        {
            textured = provider is Lumora.Core.Assets.MaterialProvider material && material.PrimaryColorIsTextured;
            return true;
        }

        color = colorHDR.White;
        textured = false;
        return false;
    }

    private static bool IsUsable(Component component)
        => !component.IsDestroyed && component.Enabled.Value;
}
