// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

namespace Lumora.Core.Components.Avatar;

// a face driver with empty lists guesses its shapes by name, then writes the guess into its own lists and switches
// its exact flag on, so the inspector shows the mapping and an edit sticks. clear the lists and switch exact off to
// guess again -xlinka
internal static class FaceShapeFill
{
    // the drivers run on every machine for every avatar, only the wearers own machine writes. nobody wearing it, nobody
    // writes, same rule as the voice source pick
    public static bool Writes(UserRoot? wearer) => wearer is { IsDestroyed: false, IsLocalUserRoot: true };

    // a mesh whose asset hasnt landed has no shapes yet, filling then leaves its shapes out for good
    // a shapes-only mesh made in place carries its names with it
    public static bool ShapesIn(Slot? slot)
    {
        foreach (var renderer in OwnParts.Components<SkinnedMeshRenderer>(slot))
        {
            if (renderer.IsDestroyed || renderer.MeshAsset.Value.IsNull)
                continue;
            if (renderer.MeshAsset.Asset is not { MeshData: not null } asset)
                return false;
            if (asset.BlendShapeCount > 0 && renderer.BlendShapeCount == 0)
                return false;
        }
        return true;
    }

    // the lists find a shape by name, so it has to be the first shape of that name on a mesh every machine has.
    // anything else and the guess stays a guess
    public static bool Nameable(SkinnedMeshRenderer renderer, int index)
    {
        if (renderer == null || renderer.IsDestroyed || renderer.IsLocalElement)
            return false;
        var name = renderer.BlendShapeName(index);
        return !string.IsNullOrEmpty(name) && renderer.GetBlendShapeIndex(name) == index;
    }
}
